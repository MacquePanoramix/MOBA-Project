using System;
using UnityEngine;

namespace Moba.LaneSlice
{
    public struct BotStrategicBonuses
    {
        public float farmBonus;
        public float pushBonus;
        public float siegeBonus;
        public float defendBonus;
        public float defendFloor;
        public float tradeBonus;
        public float gankBonus;
        public float roamBonus;
        public float invadeBonus;
        public float objectiveContestBonus;
        public float recallBonus;
        public bool needXpRecovery;
        public string sequenceLabel;
    }

    /// <summary>
    /// Stage 2C Decentralized Multi-Horizon Strategic Planner for BotBrainKind.V060.
    /// Evaluates sequenced multi-step macro plans (CrashWaveThenRotate, ObjectivePrepAndCrossMapTrade,
    /// XpRecoveryPlan, HomeTowerDefenseUrgency, and DangerZoneCaution) using strictly FoW-legal inputs.
    /// Zero centralized team commander state.
    /// </summary>
    public static class LaneBotStrategicPlanner
    {
        public static BotStrategicBonuses EvaluateSequenceBonuses(
            LaneMatch match,
            TeamPerceptionView view,
            BotMemory memory,
            BotTeamCommBus comms,
            HeroSnap self,
            BotRole role,
            BotTowerView threatenedStruct,
            Vector2 structThreatPos,
            string homeLane,
            Vector2 homeLanePoint,
            int nearbyAllies,
            int nearbyEnemies,
            bool wantBigRecall,
            Vector2 selfPos,
            BotPolicyConfig policyConfig)
        {
            var b = new BotStrategicBonuses { sequenceLabel = "Standard" };
            if (match == null || view == null || self == null) return b;
            if (policyConfig != null && !policyConfig.enableHierarchicalMacro) return b;

            bool isJungler = BotRoleUtil.IsJungler(role);
            bool isSupport = role == BotRole.Support;
            BotSpecialistKind spec = policyConfig != null ? policyConfig.specialistProfile : BotSpecialistKind.None;

            // 1. XpRecoveryPlan (reduces LowLevelLateMatch across Support / BotCarry / AdvJg / TopSolo without pulling off active Capturing objectives)
            int expectedLvl = Mathf.Clamp(1 + Mathf.FloorToInt(view.MatchTime / 108f), 1, 22);
            if (self.level + 2 <= expectedLvl && view.MatchTime >= 240f)
            {
                b.needXpRecovery = true;
                b.farmBonus += 0.30f;
                b.roamBonus -= 0.24f;
                b.invadeBonus -= 0.26f;
                b.sequenceLabel = "XpRecovery";
            }

            // 2. CrashWaveThenRotate (fast push nearby lane wave before rotating to objective / big recall)
            int localEnemyMinions = 0;
            for (int i = 0; i < view.VisibleEnemyMinions.Count; i++)
            {
                Vector2 mp = new Vector2(view.VisibleEnemyMinions[i].x, view.VisibleEnemyMinions[i].y);
                if ((mp - selfPos).sqrMagnitude <= 196f) localEnemyMinions++; // 14u
            }
            bool objUpcomingOrActive = false;
            Vector2 nearestObjPos = Vector2.zero;
            float nearestObjDist = float.MaxValue;
            bool objCapturing = false;
            bool objCapturingNear = false;
            bool farFromPitWithEnemyStruct = false;
            for (int oi = 0; oi < view.Objectives.Count; oi++)
            {
                BotObjectiveView mo = view.Objectives[oi];
                Vector2 op = new Vector2(mo.x, mo.y);
                float d = Vector2.Distance(selfPos, op);
                if (mo.phase == MajorObjectivePhase.Capturing || mo.phase == MajorObjectivePhase.Alive || mo.respawnTimer <= 25f)
                {
                    objUpcomingOrActive = true;
                    if (d < nearestObjDist)
                    {
                        nearestObjDist = d;
                        nearestObjPos = op;
                        objCapturing = mo.phase == MajorObjectivePhase.Capturing;
                        objCapturingNear = objCapturing && d <= 44f;
                    }
                }
            }

            if (objUpcomingOrActive && nearestObjDist > 52f && !isJungler && !isSupport)
            {
                for (int ti = 0; ti < view.Towers.Count; ti++)
                {
                    BotTowerView tw = view.Towers[ti];
                    if (tw.team != view.Team && tw.alive && !tw.invulnerable &&
                        tw.structureKind != LaneStructureKind.OuterTower &&
                        Vector2.Distance(selfPos, new Vector2(tw.x, tw.y)) <= 22f)
                    {
                        farFromPitWithEnemyStruct = true;
                        break;
                    }
                }
            }

            if (!isJungler && localEnemyMinions >= 1 && localEnemyMinions <= 6 && !objCapturingNear &&
                (wantBigRecall || (objUpcomingOrActive && nearestObjDist > 22f && nearestObjDist < 52f)))
            {
                b.pushBonus += 0.20f;
                if (wantBigRecall) b.recallBonus -= 0.14f;
                b.sequenceLabel = wantBigRecall ? "CrashWaveThenRecall" : "CrashWaveThenRotate";
            }

            // 3. ObjectivePrepAndCrossMapTrade (stage/contest strongly when near/capturing; cross-map only when already sieging Inner/Rax/Core far away)
            if (objUpcomingOrActive)
            {
                if (farFromPitWithEnemyStruct)
                {
                    b.objectiveContestBonus -= 0.18f;
                    b.pushBonus += 0.24f;
                    b.siegeBonus += 0.24f;
                    b.sequenceLabel = "TradeObjForTower";
                }
                else if (nearestObjDist <= 48f || isJungler || isSupport || role == BotRole.MidSolo)
                {
                    b.objectiveContestBonus += objCapturing ? 0.24f : 0.16f;
                    if (string.Equals(b.sequenceLabel, "Standard", StringComparison.Ordinal))
                    {
                        b.sequenceLabel = objCapturing ? "ContestPit" : "StageObjective";
                    }
                }
            }

            // 4. HomeTowerDefenseUrgency (eliminates IgnoredThreatenedStructure while not abandoning nearby active Capturing objective for high-HP Outer)
            if (threatenedStruct != null)
            {
                bool sameHomeLane = string.Equals(threatenedStruct.laneId, homeLane, StringComparison.OrdinalIgnoreCase);
                float dStruct = Vector2.Distance(selfPos, structThreatPos);
                int defClaimant = comms != null ? comms.SharedMemory.GetActiveClaimant($"Def:{threatenedStruct.id}", view.MatchTime) : 0;
                bool freeToClaim = defClaimant == 0 || defClaimant == self.id;
                float hpRatio = threatenedStruct.maxHp > 0f ? threatenedStruct.hp / threatenedStruct.maxHp : 1f;
                bool urgentThresh = threatenedStruct.structureKind == LaneStructureKind.OuterTower ? (hpRatio < 0.65f) : (hpRatio < 0.85f);
                bool suppressOuterForCap = objCapturing && nearestObjDist <= 36f &&
                    threatenedStruct.structureKind == LaneStructureKind.OuterTower && hpRatio > 0.35f;

                if (!suppressOuterForCap &&
                    ((sameHomeLane && !isJungler && (urgentThresh || dStruct <= 38f)) ||
                     (threatenedStruct.structureKind != LaneStructureKind.OuterTower && dStruct <= 42f && freeToClaim && urgentThresh)))
                {
                    float minFloor = threatenedStruct.structureKind == LaneStructureKind.OuterTower ? 0.98f : 1.18f;
                    b.defendFloor = Mathf.Max(b.defendFloor, minFloor);
                    b.defendBonus += 0.20f;
                    if (hpRatio < 0.45f) b.sequenceLabel = "UrgentHomeDefend";
                }
            }

            // 5. DangerZoneCaution (prevents RepeatedIdenticalDeaths by solo heroes without throwing objective pits)
            if (memory != null)
            {
                int deathsHome = memory.CountRecentDeathsNear(homeLanePoint, view.MatchTime, 16f, 180f);
                int deathsSelf = memory.CountRecentDeathsNear(selfPos, view.MatchTime, 15f, 180f);
                int deathsObj = objUpcomingOrActive ? memory.CountRecentDeathsNear(nearestObjPos, view.MatchTime, 16f, 180f) : 0;
                if (deathsSelf >= 2 && nearbyAllies <= nearbyEnemies)
                {
                    b.tradeBonus -= 0.32f;
                    b.invadeBonus -= 0.34f;
                    b.gankBonus -= 0.22f;
                    b.sequenceLabel = "AvoidDangerZone";
                }
                else if (deathsHome >= 2 && nearbyAllies == 0)
                {
                    b.tradeBonus -= 0.20f;
                }
                if (deathsObj >= 2 && nearbyAllies <= 1 && !objCapturing)
                {
                    b.objectiveContestBonus -= 0.08f;
                }
            }

            // Specialist Teacher sequence biases
            switch (spec)
            {
                case BotSpecialistKind.LaneFarmer:
                    b.farmBonus += 0.16f;
                    b.pushBonus += 0.08f;
                    break;
                case BotSpecialistKind.MacroObjective:
                    b.objectiveContestBonus += 0.18f;
                    break;
                case BotSpecialistKind.SplitPushSiege:
                    b.pushBonus += 0.18f;
                    b.siegeBonus += 0.18f;
                    b.objectiveContestBonus -= 0.10f;
                    break;
                case BotSpecialistKind.DefensiveCounter:
                    b.defendBonus += 0.18f;
                    break;
            }

            return b;
        }
    }
}
