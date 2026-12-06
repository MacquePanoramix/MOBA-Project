using System.Collections.Generic;
using UnityEngine;

namespace Moba.LaneSlice
{
    public struct BotGoalDecision
    {
        public BotMacroGoalKind goal;
        public float score;
        public Vector2 targetPos;
        public string laneId;
        public int targetId;
        public bool isEmergency;
    }

    /// <summary>
    /// Utility-AI macro decision engine with 6 hero-agnostic roles, decentralized team ping reactions,
    /// anti-oscillation goal commitment hysteresis, and emergency safety overrides.
    /// Operates strictly on filtered TeamPerceptionView + BotMemory (zero omniscient reads).
    /// </summary>
    public sealed class LaneBotMacro
    {
        private const float MinCommitmentSeconds = 3.0f;
        private const float SwitchMargin = 0.14f;

        private readonly List<BotPingMessage> pingScratch = new List<BotPingMessage>(16);

        public BotMacroGoalKind CurrentGoal { get; private set; } = BotMacroGoalKind.Farm;
        public float CurrentScore { get; private set; }
        public Vector2 CurrentTargetPos { get; private set; }
        public string CurrentLaneId { get; private set; } = "Mid";
        public int CurrentTargetId { get; private set; }
        public float CommitAge { get; private set; }
        public int SwitchCount { get; private set; }
        public string LastAbandonReason { get; private set; } = string.Empty;
        public string TopUtilitySummary { get; private set; } = string.Empty;

        private bool hasInitialGoal;

        public void Reset()
        {
            hasInitialGoal = false;
            CurrentGoal = BotMacroGoalKind.Farm;
            CurrentScore = 0f;
            CommitAge = 0f;
            SwitchCount = 0;
            LastAbandonReason = string.Empty;
            TopUtilitySummary = string.Empty;
        }

        public BotGoalDecision Evaluate(
            LaneMatch match,
            TeamPerceptionView view,
            BotMemory memory,
            BotTeamCommBus comms,
            HeroSnap self,
            BotRole role,
            BotPersonality personality,
            int[] buildPlan,
            float dtSinceLastMacro)
        {
            if (hasInitialGoal)
            {
                CommitAge += Mathf.Max(0f, dtSinceLastMacro);
            }

            Vector2 selfPos = new Vector2(self.x, self.y);
            MatchModeId mode = match.Tuning.matchMode;
            string homeLane = BotRoleUtil.PreferredLaneId(role, mode);
            Vector2 homeLanePoint = GetLaneMidPoint(match, homeLane, view.Team);
            bool isJungler = BotRoleUtil.IsJungler(role);
            bool isSupport = role == BotRole.Support;
            float hpPct = self.maxHp > 0f ? self.hp / self.maxHp : 1f;
            float manaPct = (self.resourceKind == HeroResourceKind.Mana && self.maxMana > 0f)
                ? self.mana / self.maxMana
                : 1f;

            // Count local visible allies vs visible enemies & assess nearby allied towers
            int nearbyAllies = 0;
            HeroSnap woundedAlly = null;
            HeroSnap carryAlly = null;
            float bestCarryDist = float.MaxValue;
            for (int i = 0; i < view.Allies.Count; i++)
            {
                HeroSnap a = view.Allies[i];
                if (a.id == self.id || a.phase == LanePhase.Dead) continue;
                float d = Vector2.Distance(selfPos, new Vector2(a.x, a.y));
                if (d <= 14f) nearbyAllies++;
                float aHp = a.maxHp > 0f ? a.hp / a.maxHp : 1f;
                if (d <= 16f && aHp < 0.45f && (woundedAlly == null || aHp < woundedAlly.hp / Mathf.Max(1f, woundedAlly.maxHp)))
                {
                    woundedAlly = a;
                }
                if (!BotRoleUtil.IsJungler(role) && d < bestCarryDist && Vector2.Distance(new Vector2(a.x, a.y), homeLanePoint) < 35f)
                {
                    bestCarryDist = d;
                    carryAlly = a;
                }
            }

            int nearbyEnemies = 0;
            HeroSnap nearestEnemy = null;
            float nearestEnemyDist = float.MaxValue;
            for (int i = 0; i < view.VisibleEnemies.Count; i++)
            {
                HeroSnap e = view.VisibleEnemies[i];
                float d = Vector2.Distance(selfPos, new Vector2(e.x, e.y));
                if (d <= 14f) nearbyEnemies++;
                if (d < nearestEnemyDist)
                {
                    nearestEnemyDist = d;
                    nearestEnemy = e;
                }
            }

            BotTowerView nearestEnemyTower = FindNearestEnemyTower(view, selfPos);
            BotTowerView threatenedAlliedTower = FindThreatenedAlliedTower(view, out Vector2 towerThreatPos);
            bool towerAggroOnMe = nearestEnemyTower != null && nearestEnemyTower.visibleTargetId == self.id;

            // Emit decentralized team pings (rate-limited inside BotTeamCommBus)
            EmitDecentralizedPings(view, memory, comms, self, selfPos, homeLane, hpPct, manaPct, threatenedAlliedTower, towerThreatPos);

            if (comms != null)
            {
                comms.GetActivePings(view.MatchTime, pingScratch);
            }
            else
            {
                pingScratch.Clear();
            }

            // 1. Check immediate emergencies (always interrupt active commitments!)
            bool inFountain = match.Map.IsInFountain(view.Team, selfPos);
            bool needHealInFountain = inFountain && (hpPct < 0.85f || (self.resourceKind == HeroResourceKind.Mana && manaPct < 0.65f));
            bool nearEnemyTower = nearestEnemyTower != null && nearestEnemyTower.alive && nearestEnemyTower.attackRange > 0.1f &&
                                  Vector2.Distance(selfPos, new Vector2(nearestEnemyTower.x, nearestEnemyTower.y)) <= nearestEnemyTower.attackRange + 2.0f;
            bool lowSustainEmergency = hpPct < 0.24f ||
                                       (self.resourceKind == HeroResourceKind.Mana && self.maxMana > 0f && manaPct < 0.08f && hpPct < 0.65f);

            if (needHealInFountain)
            {
                return CommitResult(BotMacroGoalKind.Shop, 1.0f, view.OwnFountainPos, homeLane, 0, emergency: false, "FountainRecovery");
            }
            if (lowSustainEmergency)
            {
                BotMacroGoalKind safeKind = (!inFountain && view.IsStandardMode && !nearEnemyTower && !towerAggroOnMe &&
                                             (nearestEnemy == null || nearestEnemyDist > 10.5f))
                    ? BotMacroGoalKind.Recall
                    : BotMacroGoalKind.Retreat;
                return CommitResult(safeKind, 1.15f, view.OwnFountainPos, homeLane, 0, emergency: true, "Emergency:LowSustain");
            }
            if (towerAggroOnMe && nearestEnemyTower != null)
            {
                Vector2 tPos = new Vector2(nearestEnemyTower.x, nearestEnemyTower.y);
                Vector2 dirHome = (view.OwnFountainPos - tPos).sqrMagnitude > 0.01f
                    ? (view.OwnFountainPos - tPos).normalized
                    : (view.Team == LaneTeam.Blue ? Vector2.left : Vector2.right);
                Vector2 safeTowerStep = match.Map.ClampInsideLane(tPos + dirHome * (nearestEnemyTower.attackRange + 2.2f));
                return CommitResult(BotMacroGoalKind.Retreat, 1.05f, safeTowerStep, homeLane, 0, emergency: true, "Emergency:TowerAggro");
            }

            // 2. Score all strategic candidate goals via utility weights
            BotGoalDecision best = new BotGoalDecision
            {
                goal = BotMacroGoalKind.Farm,
                score = float.MinValue,
                targetPos = homeLanePoint,
                laneId = homeLane,
            };
            BotGoalDecision currentGoalLive = default;
            bool hasCurrentGoalLive = false;
            BotMacroGoalKind top1Kind = BotMacroGoalKind.Farm, top2Kind = BotMacroGoalKind.Farm, top3Kind = BotMacroGoalKind.Farm;
            float top1Score = float.MinValue, top2Score = float.MinValue, top3Score = float.MinValue;

            void Consider(BotMacroGoalKind kind, float score, Vector2 targetPos, string laneId = "", int targetId = 0, bool isEmergency = false)
            {
                if (score > top1Score)
                {
                    top3Kind = top2Kind; top3Score = top2Score;
                    top2Kind = top1Kind; top2Score = top1Score;
                    top1Kind = kind; top1Score = score;
                }
                else if (score > top2Score)
                {
                    top3Kind = top2Kind; top3Score = top2Score;
                    top2Kind = kind; top2Score = score;
                }
                else if (score > top3Score)
                {
                    top3Kind = kind; top3Score = score;
                }

                if (hasInitialGoal && kind == CurrentGoal && (!hasCurrentGoalLive || score > currentGoalLive.score))
                {
                    currentGoalLive = new BotGoalDecision
                    {
                        goal = kind,
                        score = score,
                        targetPos = targetPos,
                        laneId = laneId ?? homeLane,
                        targetId = targetId,
                        isEmergency = isEmergency,
                    };
                    hasCurrentGoalLive = true;
                }
                if (score > best.score)
                {
                    best = new BotGoalDecision
                    {
                        goal = kind,
                        score = score,
                        targetPos = targetPos,
                        laneId = laneId ?? homeLane,
                        targetId = targetId,
                        isEmergency = isEmergency,
                    };
                }
            }

            Consider(BotMacroGoalKind.Farm, 0.28f, homeLanePoint, homeLane);

            // Recall / Shop (allow healthy heroes holding a major gold bag to spend items instead of hoarding 8000g,
            // unless actively closing out a nearby vulnerable enemy Core or Barracks!)
            bool nearExposedCoreOrRax = false;
            for (int ti = 0; ti < view.Towers.Count; ti++)
            {
                BotTowerView st = view.Towers[ti];
                if (st.team == view.Team || !st.alive || st.invulnerable) continue;
                float sd = Vector2.Distance(selfPos, new Vector2(st.x, st.y));
                if ((st.structureKind == LaneStructureKind.Core && sd <= 45f) ||
                    (st.structureKind == LaneStructureKind.Barracks && sd <= 16f))
                {
                    nearExposedCoreOrRax = true;
                    break;
                }
            }
            bool allEnemiesDead = view.PublicEnemies.Count > 0;
            for (int ei = 0; ei < view.PublicEnemies.Count; ei++)
            {
                if (view.PublicEnemies[ei].alive)
                {
                    allEnemiesDead = false;
                    break;
                }
            }
            bool pushUnopposed = allEnemiesDead && hpPct >= 0.28f;

            bool meaningfulShop = LaneBotBuilds.HasMeaningfulShopTrip(self, buildPlan, view.IsStandardMode);
            bool hugeGoldBag = !pushUnopposed && !nearExposedCoreOrRax && meaningfulShop && self.gold >= (view.IsStandardMode ? 2400 : 1600) && nearestEnemyDist > 12f;
            bool bigGoldBag = !pushUnopposed && !nearExposedCoreOrRax && meaningfulShop && self.gold >= (view.IsStandardMode ? 1700 : 1150) && nearestEnemyDist > 12f;
            if (!inFountain && ((!pushUnopposed && hpPct < 0.40f) || hugeGoldBag || bigGoldBag || (!pushUnopposed && meaningfulShop && hpPct < 0.82f && nearestEnemyDist > 10f)))
            {
                float recallScore = hpPct < 0.36f
                    ? 0.92f
                    : (hugeGoldBag
                        ? 1.06f
                        : (bigGoldBag
                            ? 0.94f
                            : (meaningfulShop ? 0.62f * personality.farmingPreference : 0.12f)));
                BotMacroGoalKind shopOrRetreat = (view.IsStandardMode && !nearEnemyTower && !towerAggroOnMe &&
                                                 (nearestEnemy == null || nearestEnemyDist > 10f))
                    ? BotMacroGoalKind.Recall
                    : BotMacroGoalKind.Retreat;
                Consider(shopOrRetreat, recallScore, view.OwnFountainPos, homeLane);
            }

            // Protect Ally (especially strong for Support or nearby teammates)
            if (woundedAlly != null && (nearbyEnemies > 0 || isSupport))
            {
                Vector2 allyPos = new Vector2(woundedAlly.x, woundedAlly.y);
                float protScore = (isSupport ? 0.86f : 0.64f) * personality.teamCooperation;
                Consider(BotMacroGoalKind.ProtectAlly, protScore, allyPos, homeLane, woundedAlly.id);
            }

            // Contest Major Objectives (99% Capture or Spawned Alive)
            for (int oi = 0; oi < view.Objectives.Count; oi++)
            {
                BotObjectiveView obj = view.Objectives[oi];
                Vector2 objPos = new Vector2(obj.x, obj.y);
                float dist = Vector2.Distance(selfPos, objPos);
                if (obj.phase == MajorObjectivePhase.Capturing)
                {
                    float urgency = dist < 24f ? 1.18f : 0.88f;
                    urgency *= (role == BotRole.AdvancedJungle || isSupport || dist < 18f) ? 1.05f : 0.85f;
                    bool emergencyObj = dist < 16f && hpPct > 0.35f;
                    Consider(BotMacroGoalKind.ContestObjective, urgency * personality.teamCooperation, objPos, "Mid", 0, emergencyObj);
                }
                else if (obj.phase == MajorObjectivePhase.Alive && view.MatchTime >= 60f)
                {
                    float objScore = (dist < 28f ? 0.72f : 0.44f) * personality.teamCooperation;
                    if (nearbyAllies >= 2 || role == BotRole.AdvancedJungle) objScore += 0.15f;
                    if (view.Allies.Count <= 1) objScore *= 0.45f;
                    Consider(BotMacroGoalKind.ContestObjective, objScore, objPos, "Mid");
                }
            }

            // Defend threatened allied tower
            if (threatenedAlliedTower != null)
            {
                float distT = Vector2.Distance(selfPos, towerThreatPos);
                float defScore = (distT < 36f ? 0.84f : 0.56f) * (isJungler ? 0.78f : 1.0f);
                Consider(BotMacroGoalKind.Defend, defScore, towerThreatPos, threatenedAlliedTower.laneId, threatenedAlliedTower.id);
            }

            // Trade / Skirmish against visible enemy hero (distance- & tower-bounded)
            if (nearestEnemy != null && nearestEnemyDist <= 15f)
            {
                Vector2 enemyPos = new Vector2(nearestEnemy.x, nearestEnemy.y);
                float eHp = nearestEnemy.maxHp > 0f ? nearestEnemy.hp / nearestEnemy.maxHp : 1f;
                bool enemyBehindTower = nearestEnemyTower != null && nearestEnemyTower.alive &&
                    Vector2.Distance(enemyPos, view.EnemyFountainPos) <
                    Vector2.Distance(new Vector2(nearestEnemyTower.x, nearestEnemyTower.y), view.EnemyFountainPos) - 1.5f;
                bool allowDiveTrade = eHp < 0.18f && hpPct > 0.55f && nearestEnemyDist < 4.5f;

                if (!enemyBehindTower || allowDiveTrade)
                {
                    float powerRatio = EstimatePowerRatio(self, nearestEnemy, nearbyAllies, nearbyEnemies);
                    float distFactor = Mathf.Lerp(1.0f, 0.55f, Mathf.Clamp01((nearestEnemyDist - 4.5f) / 10.5f));
                    float tradeScore = 0.52f * powerRatio * distFactor * personality.aggression;
                    if (eHp < 0.35f) tradeScore += 0.25f * personality.riskTolerance;
                    if (isSupport && carryAlly != null && nearestEnemyDist < 9f)
                    {
                        tradeScore += 0.14f;
                    }
                    if (hpPct < 0.38f && eHp > 0.55f) tradeScore -= 0.28f;
                    Consider(BotMacroGoalKind.Trade, tradeScore, enemyPos, homeLane, nearestEnemy.id);
                }
            }

            // Role: Support shadows BotCarry / wards / roams
            if (isSupport)
            {
                if (carryAlly != null)
                {
                    Consider(BotMacroGoalKind.ProtectAlly, 0.74f * personality.teamCooperation,
                        new Vector2(carryAlly.x, carryAlly.y), homeLane, carryAlly.id);
                }

                if (view.IsStandardMode && self.wardCharges > 0 && hpPct > 0.45f)
                {
                    int nearbyEnemyMinionsForSup = 0;
                    for (int mi = 0; mi < view.VisibleEnemyMinions.Count; mi++)
                    {
                        MinionSnap em = view.VisibleEnemyMinions[mi];
                        if (Vector2.Distance(selfPos, new Vector2(em.x, em.y)) <= 13f)
                        {
                            nearbyEnemyMinionsForSup++;
                        }
                    }

                    Vector2 wardPt = FindSafeWardTarget(match, view, selfPos, homeLane);
                    if (Vector2.Distance(selfPos, wardPt) <= 22f)
                    {
                        float wardWeight = (carryAlly == null && nearbyEnemyMinionsForSup == 0) ? 0.72f : 0.58f;
                        Consider(BotMacroGoalKind.Ward, wardWeight * personality.exploration, wardPt, homeLane);
                    }
                }
            }

            // Role: Safe & Advanced Junglers route via BotCampMemory (works cleanly in FoW without cheating!)
            if (isJungler)
            {
                if (view.JungleUnlocked)
                {
                    BotCampMemory bestCamp = PickBestCamp(memory, selfPos, self.level, role, personality);
                    if (bestCamp != null)
                    {
                        float campScore = (role == BotRole.SafeJungle ? 0.88f : 0.76f) * personality.farmingPreference;
                        if (hpPct < 0.45f && bestCamp.isBuff) campScore -= 0.25f;
                        Consider(BotMacroGoalKind.Farm, campScore, bestCamp.anchor, role.ToString());
                    }

                    // River Wanderer when visible or timely for AdvJungle
                    if (role == BotRole.AdvancedJungle && view.VisibleMonsters.Count > 0)
                    {
                        for (int mi = 0; mi < view.VisibleMonsters.Count; mi++)
                        {
                            MonsterSnap mon = view.VisibleMonsters[mi];
                            if (mon.isRiverWanderer)
                            {
                                Consider(BotMacroGoalKind.Roam, 0.84f * personality.roamingPreference, new Vector2(mon.x, mon.y), "Mid", mon.id);
                            }
                        }
                    }

                    // Opportunistic Gank / Invade for AdvJungle (based purely on pings & observable overextended enemies)
                    if (role == BotRole.AdvancedJungle && hpPct >= 0.58f)
                    {
                        for (int i = 0; i < view.VisibleEnemies.Count; i++)
                        {
                            HeroSnap ve = view.VisibleEnemies[i];
                            Vector2 ePos = new Vector2(ve.x, ve.y);
                            if (IsEnemyOverextended(match, view.Team, ePos))
                            {
                                float d = Vector2.Distance(selfPos, ePos);
                                float gScore = (0.86f - Mathf.Clamp01(d / 130f) * 0.28f) * personality.aggression * personality.roamingPreference;
                                Consider(BotMacroGoalKind.Gank, gScore, ePos, homeLane, ve.id);
                            }
                        }

                        // Counter-jungle invasion when enemy junglers were last seen far away on opposite side
                        BotCampMemory invadeCamp = PickInvadeCamp(memory, selfPos);
                        if (invadeCamp != null && AllKnownEnemiesFarFrom(memory, invadeCamp.anchor, view.MatchTime, 45f))
                        {
                            Consider(BotMacroGoalKind.Invade, 0.68f * personality.riskTolerance * personality.exploration, invadeCamp.anchor, "Jungle");
                        }
                    }
                }
                else
                {
                    // Before 1:00 jungle unlock, guard river/nearest lane entrance safely
                    Vector2 preCamp = FindSafeWardTarget(match, view, selfPos, "Mid");
                    Consider(BotMacroGoalKind.Regroup, 0.52f, preCamp, "Mid");
                }

                // Junglers also help close out exposed non-shooting Barracks/Core when nearby and safe from shooting towers
                BotTowerView exposedStruct = FindPriorityEnemyStructure(view, selfPos, homeLane);
                if (exposedStruct != null && exposedStruct.alive && !exposedStruct.invulnerable && exposedStruct.attackRange <= 0.1f)
                {
                    var sp = new Vector2(exposedStruct.x, exposedStruct.y);
                    if (Vector2.Distance(selfPos, sp) <= 45f && !IsPointNearUntankedEnemyShootingTower(view, sp) && hpPct > 0.35f)
                    {
                        float sScore = (exposedStruct.structureKind == LaneStructureKind.Core ? 1.05f : 0.88f) * personality.aggression;
                        Consider(BotMacroGoalKind.Siege, sScore, sp, exposedStruct.laneId, exposedStruct.id);
                    }
                }
            }
            else
            {
                // Lane roles: Farm / Freeze / SlowPush / Push / Siege wave intelligence
                EvaluateLaneWaveGoals(match, view, self, role, personality, selfPos, homeLane, homeLanePoint, nearestEnemy, nearestEnemyTower, allEnemiesDead,
                    out BotMacroGoalKind waveGoal, out float waveScore, out Vector2 wavePos, out int waveTargetId);
                Consider(waveGoal, waveScore, wavePos, homeLane, waveTargetId);

                // Opportunistic Safe camp between waves mid-late if healthy and lane pushed
                if (view.JungleUnlocked && hpPct > 0.68f && self.level >= 5 && waveGoal == BotMacroGoalKind.Push)
                {
                    BotCampMemory sideCamp = PickBestCamp(memory, selfPos, self.level, BotRole.SafeJungle, personality);
                    if (sideCamp != null && Vector2.Distance(selfPos, sideCamp.anchor) <= 22f)
                    {
                        Consider(BotMacroGoalKind.Farm, 0.54f * personality.farmingPreference, sideCamp.anchor, homeLane);
                    }
                }
            }

            // Standard Ward placement (any healthy non-fountain hero with charge)
            if (view.IsStandardMode && !isSupport && self.wardCharges > 0 && hpPct > 0.55f &&
                Vector2.Distance(selfPos, view.OwnFountainPos) > 22f)
            {
                Vector2 wardPt = FindSafeWardTarget(match, view, selfPos, homeLane);
                if (Vector2.Distance(selfPos, wardPt) <= 22f)
                {
                    Consider(BotMacroGoalKind.Ward, 0.56f * personality.exploration, wardPt, homeLane);
                }
            }

            // Decentralized Ping Response (each bot independently weighs teammate pings)
            for (int pi = 0; pi < pingScratch.Count; pi++)
            {
                BotPingMessage p = pingScratch[pi];
                if (p.senderHeroId == self.id) continue;
                float dist = Vector2.Distance(selfPos, p.location);
                float distPenalty = Mathf.Clamp01(dist / 120f) * 0.35f;
                float coopWeight = personality.teamCooperation * p.confidence;

                switch (p.kind)
                {
                    case BotPingKind.DefendTower:
                        Consider(BotMacroGoalKind.Defend, (0.76f - distPenalty) * coopWeight, p.location, p.laneId, p.targetId);
                        break;
                    case BotPingKind.ContestObjective:
                        Consider(BotMacroGoalKind.ContestObjective, (0.86f - distPenalty) * coopWeight, p.location, "Mid", p.targetId);
                        break;
                    case BotPingKind.RequestGank:
                        if (isJungler || role == BotRole.MidSolo || isSupport)
                        {
                            Consider(BotMacroGoalKind.Gank, (0.80f - distPenalty) * coopWeight * personality.roamingPreference, p.location, p.laneId, p.targetId);
                        }
                        break;
                    case BotPingKind.NeedAssistance:
                    case BotPingKind.PreparingEngage:
                        Consider(p.kind == BotPingKind.NeedAssistance ? BotMacroGoalKind.Countergank : BotMacroGoalKind.Regroup,
                            (0.74f - distPenalty) * coopWeight, p.location, p.laneId, p.targetId);
                        break;
                }
            }

            // Format top-3 utility candidates for AI Diagnostics
            TopUtilitySummary = top2Score > float.MinValue * 0.5f
                ? (top3Score > float.MinValue * 0.5f
                    ? $"{top1Kind}:{top1Score:0.00} | {top2Kind}:{top2Score:0.00} | {top3Kind}:{top3Score:0.00}"
                    : $"{top1Kind}:{top1Score:0.00} | {top2Kind}:{top2Score:0.00}")
                : $"{top1Kind}:{top1Score:0.00}";

            // Apply live-score hysteresis switch margin so bots commit meaningfully and never lock into stale peaks
            if (hasInitialGoal && !best.isEmergency && best.goal != CurrentGoal && hasCurrentGoalLive)
            {
                float reqMargin = CommitAge < MinCommitmentSeconds ? SwitchMargin * 1.4f : SwitchMargin;
                if (best.score < currentGoalLive.score + reqMargin)
                {
                    CurrentScore = currentGoalLive.score;
                    CurrentTargetPos = currentGoalLive.targetPos;
                    CurrentLaneId = currentGoalLive.laneId;
                    CurrentTargetId = currentGoalLive.targetId;
                    return currentGoalLive;
                }
            }

            string switchReason = best.isEmergency
                ? $"Emergency:{best.goal}"
                : (!hasCurrentGoalLive
                    ? $"PrevUnavailable({CurrentGoal})"
                    : $"Outscored(+{(best.score - currentGoalLive.score):0.00} {best.goal}>{CurrentGoal})");
            return CommitResult(best.goal, best.score, best.targetPos, best.laneId, best.targetId, best.isEmergency, switchReason);
        }

        private BotGoalDecision CommitResult(BotMacroGoalKind goal, float score, Vector2 targetPos, string laneId, int targetId, bool emergency, string abandonReason = "")
        {
            if (!hasInitialGoal || CurrentGoal != goal)
            {
                if (hasInitialGoal)
                {
                    SwitchCount++;
                    if (!string.IsNullOrEmpty(abandonReason)) LastAbandonReason = abandonReason;
                }
                CommitAge = 0f;
            }
            hasInitialGoal = true;
            CurrentGoal = goal;
            CurrentScore = score;
            CurrentTargetPos = targetPos;
            CurrentLaneId = laneId ?? "Mid";
            CurrentTargetId = targetId;
            return new BotGoalDecision
            {
                goal = goal,
                score = score,
                targetPos = targetPos,
                laneId = CurrentLaneId,
                targetId = targetId,
                isEmergency = emergency,
            };
        }

        private static void EmitDecentralizedPings(
            TeamPerceptionView view,
            BotMemory memory,
            BotTeamCommBus comms,
            HeroSnap self,
            Vector2 selfPos,
            string homeLane,
            float hpPct,
            float manaPct,
            BotTowerView threatenedTower,
            Vector2 towerThreatPos)
        {
            if (comms == null) return;
            float now = view.MatchTime;

            if (hpPct < 0.30f || (self.resourceKind == HeroResourceKind.Mana && self.maxMana > 0f && manaPct < 0.12f))
            {
                comms.TryEmitPing(self.id, hpPct < 0.25f ? BotPingKind.Retreating : BotPingKind.PreparingRecall,
                    selfPos, now, homeLane, 0, 1f);
            }

            if (threatenedTower != null)
            {
                comms.TryEmitPing(self.id, BotPingKind.DefendTower, towerThreatPos, now, threatenedTower.laneId, threatenedTower.id, 1f);
            }

            for (int i = 0; i < view.Objectives.Count; i++)
            {
                BotObjectiveView mo = view.Objectives[i];
                if (mo.phase == MajorObjectivePhase.Capturing || (mo.phase == MajorObjectivePhase.Alive && Vector2.Distance(selfPos, new Vector2(mo.x, mo.y)) < 26f))
                {
                    comms.TryEmitPing(self.id, BotPingKind.ContestObjective, new Vector2(mo.x, mo.y), now, "Mid", 0, 0.95f);
                }
            }

            // Emit EnemyMissing if a previously seen alive enemy vanished for >= 4.5s near this bot's area
            if (memory != null)
            {
                foreach (BotEnemyMemory em in memory.AllTrackedEnemies)
                {
                    if (!em.alive || em.currentlyVisible) continue;
                    float age = now - em.lastSeenTime;
                    if (age >= 4.5f && age <= 12f && now - em.lastMissingPingTime >= 10f &&
                        Vector2.Distance(selfPos, em.lastSeenPos) <= 28f)
                    {
                        em.lastMissingPingTime = now;
                        comms.TryEmitPing(self.id, BotPingKind.EnemyMissing, em.lastSeenPos, now, homeLane, em.enemyHeroId, em.ConfidenceAt(now));
                    }
                }
            }

            // Overextended visible enemy near lane -> request gank
            for (int i = 0; i < view.VisibleEnemies.Count; i++)
            {
                HeroSnap e = view.VisibleEnemies[i];
                Vector2 ePos = new Vector2(e.x, e.y);
                if (Vector2.Distance(selfPos, ePos) <= 18f && IsEnemyOverextended(null, view.Team, ePos, view.OwnFountainPos, view.EnemyFountainPos))
                {
                    comms.TryEmitPing(self.id, BotPingKind.RequestGank, ePos, now, homeLane, e.id, 0.9f);
                    break;
                }
            }
        }

        private static float EstimatePowerRatio(HeroSnap self, HeroSnap enemy, int nearbyAllies, int nearbyEnemies)
        {
            float selfPower = (self.hp * 0.8f + self.maxHp * 0.2f) * (1f + self.attackDamage * 0.008f + self.level * 0.09f) * (1f + 0.35f * nearbyAllies);
            float enemyPower = (enemy.hp * 0.8f + enemy.maxHp * 0.2f) * (1f + enemy.attackDamage * 0.008f + enemy.level * 0.09f) * (1f + 0.35f * Mathf.Max(0, nearbyEnemies - 1));
            return Mathf.Clamp(selfPower / Mathf.Max(1f, enemyPower), 0.35f, 1.85f);
        }

        private static BotTowerView FindPriorityEnemyStructure(TeamPerceptionView view, Vector2 selfPos, string homeLane)
        {
            BotTowerView enemyCore = null;
            BotTowerView bestHomeLane = null;
            float bestHomeDist = float.MaxValue;
            BotTowerView bestAny = null;
            float bestAnyDist = float.MaxValue;
            bool anyEnemyBarracksDown = false;

            for (int i = 0; i < view.Towers.Count; i++)
            {
                BotTowerView t = view.Towers[i];
                if (t.team == view.Team) continue;
                if (t.structureKind == LaneStructureKind.Barracks && !t.alive) anyEnemyBarracksDown = true;
                if (!t.alive || t.invulnerable) continue;

                float d = Vector2.Distance(selfPos, new Vector2(t.x, t.y));
                if (t.structureKind == LaneStructureKind.Core)
                {
                    enemyCore = t;
                }
                if (!string.IsNullOrEmpty(homeLane) &&
                    string.Equals(t.laneId, homeLane, System.StringComparison.OrdinalIgnoreCase) &&
                    d < bestHomeDist)
                {
                    bestHomeDist = d;
                    bestHomeLane = t;
                }
                if (d < bestAnyDist)
                {
                    bestAnyDist = d;
                    bestAny = t;
                }
            }

            if (enemyCore != null && (Vector2.Distance(selfPos, new Vector2(enemyCore.x, enemyCore.y)) <= 55f || anyEnemyBarracksDown || view.MatchTime >= 600f))
            {
                return enemyCore;
            }
            return bestHomeLane ?? bestAny;
        }

        private static bool IsPointNearUntankedEnemyShootingTower(TeamPerceptionView view, Vector2 pt)
        {
            for (int i = 0; i < view.Towers.Count; i++)
            {
                BotTowerView t = view.Towers[i];
                if (t.team == view.Team || !t.alive || t.attackRange <= 0.1f) continue;
                var tp = new Vector2(t.x, t.y);
                if (Vector2.Distance(pt, tp) > t.attackRange + 1.4f) continue;

                int tankingMinions = 0;
                for (int m = 0; m < view.AlliedMinions.Count; m++)
                {
                    MinionSnap ms = view.AlliedMinions[m];
                    if (ms.hp > 55f && Vector2.Distance(new Vector2(ms.x, ms.y), tp) <= t.attackRange + 0.6f)
                    {
                        tankingMinions++;
                    }
                }
                if (tankingMinions < 1) return true;
            }
            return false;
        }

        private static void EvaluateLaneWaveGoals(
            LaneMatch match,
            TeamPerceptionView view,
            HeroSnap self,
            BotRole role,
            BotPersonality personality,
            Vector2 selfPos,
            string laneId,
            Vector2 homeLanePoint,
            HeroSnap nearestEnemy,
            BotTowerView nearestEnemyTower,
            bool allEnemiesDead,
            out BotMacroGoalKind goal,
            out float score,
            out Vector2 targetPos,
            out int targetId)
        {
            targetId = 0;
            int ownMinionsNear = 0;
            int enemyMinionsNear = 0;
            Vector2 avgEnemyMinion = Vector2.zero;
            Vector2 furthestAlliedMinion = Vector2.zero;
            float bestAllyDistFromOwnFountain = -1f;
            float hpPct = self.maxHp > 0f ? self.hp / self.maxHp : 1f;

            for (int i = 0; i < view.AlliedMinions.Count; i++)
            {
                MinionSnap m = view.AlliedMinions[i];
                Vector2 mp = new Vector2(m.x, m.y);
                if (Vector2.Distance(selfPos, mp) <= 12f) ownMinionsNear++;
                if (string.Equals(m.laneId, laneId, System.StringComparison.OrdinalIgnoreCase))
                {
                    float dF = Vector2.Distance(mp, view.OwnFountainPos);
                    if (dF > bestAllyDistFromOwnFountain)
                    {
                        bestAllyDistFromOwnFountain = dF;
                        furthestAlliedMinion = mp;
                    }
                }
            }
            for (int i = 0; i < view.VisibleEnemyMinions.Count; i++)
            {
                MinionSnap m = view.VisibleEnemyMinions[i];
                var p = new Vector2(m.x, m.y);
                if (Vector2.Distance(selfPos, p) <= 13f)
                {
                    enemyMinionsNear++;
                    avgEnemyMinion += p;
                }
            }

            BotTowerView targetStruct = FindPriorityEnemyStructure(view, selfPos, laneId) ?? nearestEnemyTower;
            if (targetStruct != null && targetStruct.alive && !targetStruct.invulnerable)
            {
                var tPos = new Vector2(targetStruct.x, targetStruct.y);
                float distToStruct = Vector2.Distance(selfPos, tPos);
                bool isNonShooting = targetStruct.attackRange <= 0.1f;
                if (isNonShooting)
                {
                    if ((distToStruct <= 32f || enemyMinionsNear == 0) &&
                        !IsPointNearUntankedEnemyShootingTower(view, tPos) && hpPct > 0.35f)
                    {
                        goal = BotMacroGoalKind.Siege;
                        score = (targetStruct.structureKind == LaneStructureKind.Core ? 1.05f : 0.90f) * personality.aggression;
                        targetPos = tPos;
                        targetId = targetStruct.id;
                        return;
                    }
                }
                else if (distToStruct <= targetStruct.attackRange + 8.5f &&
                         (enemyMinionsNear == 0 || view.MatchTime >= 420f || self.level >= 7 || targetStruct.hp < targetStruct.maxHp * 0.45f))
                {
                    int tankingMinions = 0;
                    for (int i = 0; i < view.AlliedMinions.Count; i++)
                    {
                        MinionSnap m = view.AlliedMinions[i];
                        if (m.hp > 65f && Vector2.Distance(new Vector2(m.x, m.y), tPos) <= targetStruct.attackRange)
                        {
                            tankingMinions++;
                        }
                    }
                    if ((tankingMinions >= 2 || (tankingMinions >= 1 && self.level >= 10 && hpPct > 0.65f)) && hpPct > 0.55f)
                    {
                        goal = BotMacroGoalKind.Siege;
                        score = 0.80f * personality.aggression;
                        targetPos = tPos;
                        targetId = targetStruct.id;
                        return;
                    }
                }
            }

            if (enemyMinionsNear > 0)
            {
                Vector2 cluster = avgEnemyMinion / enemyMinionsNear;
                if (allEnemiesDead || (view.Allies.Count <= 1 && view.MatchTime >= 600f && nearestEnemy == null))
                {
                    goal = BotMacroGoalKind.Push;
                    score = 0.82f * personality.aggression;
                    targetPos = cluster;
                    return;
                }
                if (ownMinionsNear >= enemyMinionsNear + 2 && nearestEnemy == null)
                {
                    goal = BotMacroGoalKind.Push;
                    score = 0.72f * personality.farmingPreference;
                    targetPos = cluster;
                    return;
                }
                if (enemyMinionsNear > ownMinionsNear + 1)
                {
                    goal = BotMacroGoalKind.Freeze;
                    score = 0.74f * personality.farmingPreference;
                    targetPos = cluster;
                    return;
                }
                goal = BotMacroGoalKind.Farm;
                score = 0.75f * personality.farmingPreference;
                targetPos = cluster;
                return;
            }

            bool latePush = allEnemiesDead || view.MatchTime >= 750f || self.level >= 10;
            if (latePush && targetStruct != null && targetStruct.alive && !targetStruct.invulnerable)
            {
                Vector2 structPos = new Vector2(targetStruct.x, targetStruct.y);
                Vector2 pushDest = bestAllyDistFromOwnFountain > Vector2.Distance(homeLanePoint, view.OwnFountainPos)
                    ? Vector2.Lerp(furthestAlliedMinion, structPos, 0.35f)
                    : Vector2.Lerp(homeLanePoint, structPos, 0.65f);
                goal = BotMacroGoalKind.Push;
                score = (allEnemiesDead ? 0.86f : 0.68f) * personality.aggression;
                targetPos = pushDest;
                targetId = targetStruct.id;
                return;
            }

            goal = BotMacroGoalKind.Farm;
            score = 0.60f * personality.farmingPreference;
            targetPos = (view.MatchTime >= 300f && bestAllyDistFromOwnFountain > Vector2.Distance(homeLanePoint, view.OwnFountainPos) + 12f)
                ? Vector2.Lerp(homeLanePoint, furthestAlliedMinion, 0.65f)
                : homeLanePoint;
        }

        private static BotCampMemory PickBestCamp(BotMemory memory, Vector2 selfPos, int level, BotRole role, BotPersonality personality)
        {
            if (memory == null) return null;
            IReadOnlyList<BotCampMemory> camps = memory.Camps;
            BotCampMemory best = null;
            float bestUtility = float.MinValue;
            for (int i = 0; i < camps.Count; i++)
            {
                BotCampMemory c = camps[i];
                if (!c.expectedAlive || !c.isOwnSide) continue;
                bool isSafeZone = string.Equals(c.zone, "Safe", System.StringComparison.OrdinalIgnoreCase);
                if (role == BotRole.SafeJungle && !isSafeZone && level < 4) continue;
                if (c.isBuff && level < 3) continue;

                float dist = Vector2.Distance(selfPos, c.anchor);
                float u = (c.isBuff ? 1.25f : 1.0f) + (isSafeZone == (role == BotRole.SafeJungle) ? 0.35f : 0f) - dist * 0.015f;
                if (u > bestUtility)
                {
                    bestUtility = u;
                    best = c;
                }
            }
            return best;
        }

        private static BotCampMemory PickInvadeCamp(BotMemory memory, Vector2 selfPos)
        {
            if (memory == null) return null;
            IReadOnlyList<BotCampMemory> camps = memory.Camps;
            BotCampMemory best = null;
            float bestDist = float.MaxValue;
            for (int i = 0; i < camps.Count; i++)
            {
                BotCampMemory c = camps[i];
                if (!c.expectedAlive || c.isOwnSide) continue;
                float d = Vector2.Distance(selfPos, c.anchor);
                if (d < bestDist)
                {
                    bestDist = d;
                    best = c;
                }
            }
            return best;
        }

        private static bool AllKnownEnemiesFarFrom(BotMemory memory, Vector2 pt, float now, float minDistance)
        {
            if (memory == null) return false;
            int countSeen = 0;
            foreach (BotEnemyMemory em in memory.AllTrackedEnemies)
            {
                if (!em.alive) continue;
                if (em.ConfidenceAt(now) < 0.25f) continue;
                countSeen++;
                if (Vector2.Distance(em.lastSeenPos, pt) < minDistance) return false;
            }
            return countSeen > 0;
        }

        private static bool IsEnemyOverextended(LaneMatch match, LaneTeam ownTeam, Vector2 enemyPos)
        {
            if (match == null) return false;
            LaneTeam enemyTeam = ownTeam == LaneTeam.Blue ? LaneTeam.Red : LaneTeam.Blue;
            return IsEnemyOverextended(match, ownTeam, enemyPos, match.Map.FountainPos(ownTeam), match.Map.FountainPos(enemyTeam));
        }

        private static bool IsEnemyOverextended(LaneMatch match, LaneTeam ownTeam, Vector2 enemyPos, Vector2 ownFountain, Vector2 enemyFountain)
        {
            float dOwn = Vector2.Distance(enemyPos, ownFountain);
            float dEnemy = Vector2.Distance(enemyPos, enemyFountain);
            return dOwn + 14f < dEnemy;
        }

        private static Vector2 FindSafeWardTarget(LaneMatch match, TeamPerceptionView view, Vector2 selfPos, string laneId)
        {
            if (match != null && match.Map != null && match.Map.SylvanData != null && match.Map.SylvanData.bushes != null &&
                match.Map.SylvanData.bushes.Length > 0)
            {
                Vector2 best = selfPos;
                float bestScore = float.MaxValue;
                Vector2 riverMid = Vector2.zero;
                for (int i = 0; i < match.Map.SylvanData.bushes.Length; i++)
                {
                    BushPolyDto bp = match.Map.SylvanData.bushes[i];
                    if (bp.pts == null || bp.pts.Length == 0) continue;
                    Vector2 c = Vector2.zero;
                    for (int k = 0; k < bp.pts.Length; k++) c += bp.pts[k].ToVec2();
                    c /= bp.pts.Length;

                    bool alreadyWarded = false;
                    for (int w = 0; w < view.AlliedWards.Count; w++)
                    {
                        if (Vector2.Distance(c, new Vector2(view.AlliedWards[w].x, view.AlliedWards[w].y)) <= 10f)
                        {
                            alreadyWarded = true;
                            break;
                        }
                    }
                    if (alreadyWarded) continue;
                    float sc = Vector2.Distance(selfPos, c) + Vector2.Distance(c, riverMid) * 0.3f;
                    if (sc < bestScore)
                    {
                        bestScore = sc;
                        best = c;
                    }
                }
                if (bestScore < float.MaxValue) return best;
            }
            Vector2 fDir = (view.EnemyFountainPos - view.OwnFountainPos).normalized;
            return selfPos + fDir * 3.5f;
        }

        private static Vector2 GetLaneMidPoint(LaneMatch match, string laneId, LaneTeam team)
        {
            if (match != null && match.Map != null && match.Map.SylvanData != null &&
                match.Map.SylvanData.lanes != null && match.Map.SylvanData.lanes.Length > 0)
            {
                LanePolylineDto chosen = match.Map.SylvanData.lanes[0];
                for (int i = 0; i < match.Map.SylvanData.lanes.Length; i++)
                {
                    if (string.Equals(match.Map.SylvanData.lanes[i].name, laneId, System.StringComparison.OrdinalIgnoreCase))
                    {
                        chosen = match.Map.SylvanData.lanes[i];
                        break;
                    }
                }
                if (chosen.pts != null && chosen.pts.Length > 0)
                {
                    int idx = chosen.pts.Length / 2;
                    return chosen.pts[idx].ToVec2();
                }
            }
            return team == LaneTeam.Blue ? new Vector2(-1.5f, 0f) : new Vector2(1.5f, 0f);
        }

        private static BotTowerView FindNearestEnemyTower(TeamPerceptionView view, Vector2 from)
        {
            BotTowerView best = null;
            float bestD = float.MaxValue;
            for (int i = 0; i < view.Towers.Count; i++)
            {
                BotTowerView t = view.Towers[i];
                if (t.team == view.Team || !t.alive || t.attackRange <= 0.1f) continue;
                float d = Vector2.Distance(from, new Vector2(t.x, t.y));
                if (d < bestD)
                {
                    bestD = d;
                    best = t;
                }
            }
            return best;
        }

        private static BotTowerView FindThreatenedAlliedTower(TeamPerceptionView view, out Vector2 towerPos)
        {
            towerPos = Vector2.zero;
            for (int i = 0; i < view.Towers.Count; i++)
            {
                BotTowerView t = view.Towers[i];
                if (t.team != view.Team || !t.alive) continue;
                var tp = new Vector2(t.x, t.y);
                float guardRadius = t.attackRange > 0.1f ? t.attackRange : 7.5f;
                for (int e = 0; e < view.VisibleEnemies.Count; e++)
                {
                    if (Vector2.Distance(tp, new Vector2(view.VisibleEnemies[e].x, view.VisibleEnemies[e].y)) <= guardRadius + 3.5f)
                    {
                        towerPos = tp;
                        return t;
                    }
                }
                for (int m = 0; m < view.VisibleEnemyMinions.Count; m++)
                {
                    if (Vector2.Distance(tp, new Vector2(view.VisibleEnemyMinions[m].x, view.VisibleEnemyMinions[m].y)) <= guardRadius + 2.5f)
                    {
                        towerPos = tp;
                        return t;
                    }
                }
            }
            return null;
        }
    }
}
