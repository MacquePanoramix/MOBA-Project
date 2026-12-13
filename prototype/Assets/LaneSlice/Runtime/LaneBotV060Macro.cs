using System;
using System.Collections.Generic;
using UnityEngine;

namespace Moba.LaneSlice
{
    /// <summary>
    /// Stage 2 opportunity-cost strategic planner for BotBrainKind.V060.
    /// Fixes Top/Bot curved navigation, Core-first structure defense, SafeJg/AdvJg camp zoning,
    /// pre-60s active jungle prep, shared team FoW camp/claim coordination, and optional learned strategic value deltas.
    /// </summary>
    public sealed class LaneBotV060Macro
    {
        private readonly List<BotPingMessage> pingScratch = new List<BotPingMessage>(16);
        private readonly float[] stratFeatures14 = new float[BotLearnedValueModel.V4StratIn];
        private readonly float[] stratHid12 = new float[BotLearnedValueModel.V4StratHid];
        private readonly float[] stratDelta6 = new float[BotLearnedValueModel.StratOut];
        private readonly float[] bucketBaseScore6 = new float[BotLearnedValueModel.StratOut];
        private readonly BotGoalDecision[] bucketBestGoal6 = new BotGoalDecision[BotLearnedValueModel.StratOut];
        private readonly bool[] bucketHasGoal6 = new bool[BotLearnedValueModel.StratOut];

        public BotMacroGoalKind CurrentGoal { get; private set; } = BotMacroGoalKind.Farm;
        public float CurrentScore { get; private set; }
        public Vector2 CurrentTargetPos { get; private set; }
        public string CurrentLaneId { get; private set; } = "Mid";
        public int CurrentTargetId { get; private set; }
        public float CommitAge { get; private set; }
        public int SwitchCount { get; private set; }
        public string LastAbandonReason { get; private set; } = string.Empty;
        public string TopUtilitySummary { get; private set; } = string.Empty;
        public string StrategicSequencePlan { get; private set; } = string.Empty;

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
            StrategicSequencePlan = string.Empty;
        }

        public BotGoalDecision Evaluate(
            LaneMatch match,
            TeamPerceptionView view,
            BotMemory memory,
            BotTeamCommBus comms,
            HeroSnap self,
            BotRole role,
            BotPersonality personality,
            BotPolicyConfig policyConfig,
            int[] buildPlan,
            float dtSinceLastMacro,
            BotDifficulty tier = BotDifficulty.Advanced)
        {
            if (hasInitialGoal)
            {
                CommitAge += Mathf.Max(0f, dtSinceLastMacro);
            }

            BotPolicyParams p = policyConfig != null && policyConfig.parameters != null
                ? policyConfig.parameters
                : BotPolicyParams.CreateDefaultPlanner();

            bool isBeginner = tier == BotDifficulty.Beginner;
            bool isIntermediate = tier == BotDifficulty.Intermediate;
            float objMult = isBeginner ? 0.45f : (isIntermediate ? 0.72f : 1.0f);
            float gankMult = isBeginner ? 0.40f : (isIntermediate ? 0.70f : 1.0f);
            float siegeMult = isBeginner ? 0.68f : (isIntermediate ? 0.85f : 1.0f);
            float coopPingMult = isBeginner ? 0f : (isIntermediate ? 0.55f : 1.0f);
            float goldMult = isBeginner ? 1.30f : 1.0f;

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

            // 1. Local FoW assessment (allies & visible enemies bounded locally)
            int nearbyAllies = 0;
            HeroSnap woundedAlly = null;
            HeroSnap carryAlly = null;
            float bestCarryDist = float.MaxValue;
            for (int i = 0; i < view.Allies.Count; i++)
            {
                HeroSnap a = view.Allies[i];
                if (a.id == self.id || a.phase == LanePhase.Dead) continue;
                Vector2 ap = new Vector2(a.x, a.y);
                float d = Vector2.Distance(selfPos, ap);
                if (d <= 14.5f) nearbyAllies++;
                float aHp = a.maxHp > 0f ? a.hp / a.maxHp : 1f;
                if (d <= 18f && aHp < 0.45f && (woundedAlly == null || aHp < woundedAlly.hp / Mathf.Max(1f, woundedAlly.maxHp)))
                {
                    woundedAlly = a;
                }
                if (!isJungler && a.level > 0 && d < bestCarryDist && Vector2.Distance(ap, homeLanePoint) < 42f)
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
                if (d <= 14.5f) nearbyEnemies++;
                if (d < nearestEnemyDist)
                {
                    nearestEnemyDist = d;
                    nearestEnemy = e;
                }
            }

            BotTowerView nearestEnemyTower = FindNearestEnemyTower(view, selfPos);
            BotTowerView threatenedStruct = FindBestThreatenedAlliedStructure(match, view, selfPos, out Vector2 structThreatPos, out bool coreExposedUnderAttack);
            bool towerAggroOnMe = nearestEnemyTower != null && nearestEnemyTower.visibleTargetId == self.id;

            EmitDecentralizedPings(view, memory, comms, self, selfPos, homeLane, hpPct, manaPct, threatenedStruct, structThreatPos);

            if (comms != null && !isBeginner) comms.GetActivePings(view.MatchTime, pingScratch);
            else pingScratch.Clear();

            // 2. Emergencies (always interrupt existing commitments)
            bool inFountain = match.Map.IsInFountain(view.Team, selfPos);
            bool needHealInFountain = inFountain && (hpPct < 0.86f || (self.resourceKind == HeroResourceKind.Mana && manaPct < 0.68f));
            bool nearEnemyTower = nearestEnemyTower != null && nearestEnemyTower.alive && nearestEnemyTower.attackRange > 0.1f &&
                                  Vector2.Distance(selfPos, new Vector2(nearestEnemyTower.x, nearestEnemyTower.y)) <= nearestEnemyTower.attackRange + 2.0f;
            bool activeCloseKill = nearestEnemy != null && nearestEnemyDist <= 5.5f &&
                (nearestEnemy.hp / Mathf.Max(1f, nearestEnemy.maxHp)) <= hpPct * 0.85f;
            bool lowSustainEmergency = (hpPct < p.recallLowHpThreshold && !(activeCloseKill && hpPct >= 0.14f)) ||
                                       (self.resourceKind == HeroResourceKind.Mana && self.maxMana > 0f && manaPct < 0.08f && hpPct < 0.65f);

            if (needHealInFountain)
            {
                return CommitResult(BotMacroGoalKind.Shop, 1.0f, view.OwnFountainPos, homeLane, 0, emergency: false, "FountainRecovery");
            }
            if (lowSustainEmergency)
            {
                bool safeToRecall = !inFountain && view.IsStandardMode && !nearEnemyTower && !towerAggroOnMe &&
                                    (nearestEnemy == null || nearestEnemyDist > 10.5f) &&
                                    !IsMonsterClose(view, selfPos, 6.0f);
                return CommitResult(safeToRecall ? BotMacroGoalKind.Recall : BotMacroGoalKind.Retreat,
                    1.20f, view.OwnFountainPos, homeLane, 0, emergency: true, "Emergency:LowSustain");
            }
            if (towerAggroOnMe && nearestEnemyTower != null)
            {
                Vector2 tPos = new Vector2(nearestEnemyTower.x, nearestEnemyTower.y);
                Vector2 dirHome = (view.OwnFountainPos - tPos).sqrMagnitude > 0.01f
                    ? (view.OwnFountainPos - tPos).normalized
                    : (view.Team == LaneTeam.Blue ? Vector2.left : Vector2.right);
                Vector2 safeStep = match.Map.ClampInsideLane(tPos + dirHome * (nearestEnemyTower.attackRange + 2.4f));
                return CommitResult(BotMacroGoalKind.Retreat, 1.12f, safeStep, homeLane, 0, emergency: true, "Emergency:TowerAggro");
            }
            if (coreExposedUnderAttack && threatenedStruct != null)
            {
                float dCore = Vector2.Distance(selfPos, structThreatPos);
                if (dCore > 46f && view.IsStandardMode && !inFountain && !nearEnemyTower &&
                    (nearestEnemy == null || nearestEnemyDist > 10f) && !IsMonsterClose(view, selfPos, 6f))
                {
                    return CommitResult(BotMacroGoalKind.Recall, 1.28f, view.OwnFountainPos, "Mid", threatenedStruct.id, emergency: true, "Emergency:RecallDefendCore");
                }
                return CommitResult(BotMacroGoalKind.Defend, 1.26f, structThreatPos, "Mid", threatenedStruct.id, emergency: true, "Emergency:DefendExposedCore");
            }

            // 3. Evaluate optional bounded learned strategic delta (zero-cheat FoW features)
            Array.Clear(stratDelta6, 0, stratDelta6.Length);
            Array.Clear(bucketHasGoal6, 0, bucketHasGoal6.Length);
            Array.Clear(bucketBaseScore6, 0, bucketBaseScore6.Length);

            int nextBuy = LaneBotBuilds.SelectNextPurchaseItemIdV060(self, buildPlan, view.IsStandardMode, out bool completesItem);
            bool meaningfulShop = nextBuy > 0 && LaneBotBuilds.HasMeaningfulShopTripV060(self, buildPlan, view.IsStandardMode);
            float maxPingConf = 0f;
            for (int pi = 0; pi < pingScratch.Count; pi++)
            {
                if (pingScratch[pi].senderHeroId != self.id && pingScratch[pi].confidence > maxPingConf)
                {
                    maxPingConf = pingScratch[pi].confidence;
                }
            }

            BotTrajectorySink trajSink = policyConfig != null ? policyConfig.GetTrajectorySink() : null;
            bool needFeatures = policyConfig != null && ((policyConfig.enableLearnedModel && policyConfig.learnedModel != null) || trajSink != null);
            if (needFeatures)
            {
                BuildStrategicFeatures(view, self, selfPos, homeLanePoint, nearbyAllies, nearbyEnemies, nearestEnemy, threatenedStruct, p, stratFeatures14, role, meaningfulShop, maxPingConf, CurrentGoal, CommitAge, match != null ? match.Tuning : null);
                if (policyConfig.enableLearnedModel && policyConfig.learnedModel != null)
                {
                    policyConfig.learnedModel.EvaluateStrategicDelta(stratFeatures14, stratDelta6, stratHid12, (int)self.heroId);
                }
            }

            // 4. Candidate Scoring (Opportunity Cost + Stage 2C Hierarchical Sequence Bonuses)
            int hugeThreshold = Mathf.RoundToInt((view.IsStandardMode ? 2250 : 1550) * p.recallGoldThresholdMult * goldMult);
            int bigThreshold = Mathf.RoundToInt((view.IsStandardMode ? 1550 : 1050) * p.recallGoldThresholdMult * goldMult);
            BotStrategicBonuses seqBonuses = LaneBotStrategicPlanner.EvaluateSequenceBonuses(
                match, view, memory, comms, self, role, threatenedStruct, structThreatPos,
                homeLane, homeLanePoint, nearbyAllies, nearbyEnemies,
                meaningfulShop && self.gold >= bigThreshold, selfPos, policyConfig);
            StrategicSequencePlan = seqBonuses.sequenceLabel;

            float moveSpd = Mathf.Max(1.8f, self.moveSpeed);
            BotGoalDecision best = new BotGoalDecision { goal = BotMacroGoalKind.Farm, score = float.MinValue, targetPos = homeLanePoint, laneId = homeLane };
            BotGoalDecision currentGoalLive = default;
            bool hasCurrentGoalLive = false;
            BotMacroGoalKind top1Kind = BotMacroGoalKind.Farm, top2Kind = BotMacroGoalKind.Farm, top3Kind = BotMacroGoalKind.Farm;
            float top1Score = float.MinValue, top2Score = float.MinValue, top3Score = float.MinValue;

            void Consider(BotMacroGoalKind kind, float rawScore, Vector2 dest, string laneId = "", int targetId = 0, bool isEmergency = false, float travelScale = 1f)
            {
                float adjRaw = rawScore;
                switch (kind)
                {
                    case BotMacroGoalKind.Farm: adjRaw += seqBonuses.farmBonus; break;
                    case BotMacroGoalKind.Push: adjRaw += seqBonuses.pushBonus; break;
                    case BotMacroGoalKind.Siege: adjRaw += seqBonuses.siegeBonus; break;
                    case BotMacroGoalKind.Defend: adjRaw = Mathf.Max(adjRaw + seqBonuses.defendBonus, seqBonuses.defendFloor); break;
                    case BotMacroGoalKind.Trade: adjRaw += seqBonuses.tradeBonus; break;
                    case BotMacroGoalKind.Gank: adjRaw += seqBonuses.gankBonus; break;
                    case BotMacroGoalKind.Roam: adjRaw += seqBonuses.roamBonus; break;
                    case BotMacroGoalKind.Invade: adjRaw += seqBonuses.invadeBonus; break;
                    case BotMacroGoalKind.ContestObjective: adjRaw += seqBonuses.objectiveContestBonus; break;
                    case BotMacroGoalKind.Recall: adjRaw += seqBonuses.recallBonus; break;
                }
                float travelDist = Vector2.Distance(selfPos, dest);
                float travelCost = (travelDist / moveSpd) * p.travelTimePenaltyPerSec * travelScale;
                float baseScore = adjRaw - travelCost;
                float learnedAdj = GetLearnedDeltaForGoal(kind, stratDelta6);
                float score = baseScore + learnedAdj;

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

                var candDec = new BotGoalDecision
                {
                    goal = kind,
                    score = score,
                    targetPos = dest,
                    laneId = string.IsNullOrEmpty(laneId) ? homeLane : laneId,
                    targetId = targetId,
                    isEmergency = isEmergency,
                };

                int bucket = MapGoalToBucket(kind);
                if (!bucketHasGoal6[bucket] || score > bucketBestGoal6[bucket].score)
                {
                    bucketBestGoal6[bucket] = candDec;
                    bucketBaseScore6[bucket] = baseScore;
                    bucketHasGoal6[bucket] = true;
                }

                if (hasInitialGoal && kind == CurrentGoal && (!hasCurrentGoalLive || score > currentGoalLive.score))
                {
                    currentGoalLive = candDec;
                    hasCurrentGoalLive = true;
                }
                if (score > best.score)
                {
                    best = candDec;
                }
            }

            Consider(BotMacroGoalKind.Farm, 0.30f, ComputeCurvedLanePoint(match, homeLane, selfPos, homeLanePoint), homeLane);

            // Recall / Shop (NEVER recall unless SelectNextPurchaseItemIdV060 returns a valid item OR low HP!)
            bool nearExposedCoreOrRax = false;
            for (int ti = 0; ti < view.Towers.Count; ti++)
            {
                BotTowerView st = view.Towers[ti];
                if (st.team == view.Team || !st.alive || st.invulnerable) continue;
                float sd = Vector2.Distance(selfPos, new Vector2(st.x, st.y));
                if ((st.structureKind == LaneStructureKind.Core && sd <= 50f) ||
                    (st.structureKind == LaneStructureKind.Barracks && sd <= 18f))
                {
                    nearExposedCoreOrRax = true;
                    break;
                }
            }

            bool hugeGoldBag = (!nearExposedCoreOrRax || self.gold >= 2800) && meaningfulShop && self.gold >= hugeThreshold && nearestEnemyDist > 11f;
            bool bigGoldBag = !nearExposedCoreOrRax && meaningfulShop && (self.gold >= bigThreshold || completesItem) && nearestEnemyDist > 11f;
            bool safeHpRecallCond = hpPct < 0.38f &&
                (nearestEnemy == null || nearestEnemyDist > 7.5f ||
                 (hpPct < 0.24f && (nearestEnemy.hp / Mathf.Max(1f, nearestEnemy.maxHp)) > hpPct + 0.15f));
            if (!inFountain && (safeHpRecallCond || hugeGoldBag || bigGoldBag || (meaningfulShop && hpPct < 0.78f && nearestEnemyDist > 10f)))
            {
                float rScore = hpPct < 0.36f
                    ? 0.94f
                    : (hugeGoldBag ? 1.08f : (bigGoldBag ? 0.95f : 0.64f * personality.farmingPreference));
                bool safeRecall = view.IsStandardMode && !nearEnemyTower && !towerAggroOnMe &&
                                  (nearestEnemy == null || nearestEnemyDist > 10f) && !IsMonsterClose(view, selfPos, 5.5f);
                Consider(safeRecall ? BotMacroGoalKind.Recall : BotMacroGoalKind.Retreat, rScore, view.OwnFountainPos, homeLane, 0, false, travelScale: 0.1f);
            }

            // Protect Ally (boost sharply when an injured teammate is actively being attacked nearby!)
            if (woundedAlly != null && (nearbyEnemies > 0 || isSupport))
            {
                Vector2 ap = new Vector2(woundedAlly.x, woundedAlly.y);
                float prot = nearbyEnemies > 0
                    ? Mathf.Max(0.88f, p.supportProtectWeight + 0.08f) * personality.teamCooperation
                    : (isSupport ? p.supportProtectWeight + 0.04f : p.supportProtectWeight * 0.78f) * personality.teamCooperation;
                Consider(BotMacroGoalKind.ProtectAlly, prot, ap, homeLane, woundedAlly.id, travelScale: 0.45f);
            }

            // Contest Major Objectives (Prosperity & Siege, aware of Stage 3A pre-announced blessings)
            for (int oi = 0; oi < view.Objectives.Count; oi++)
            {
                BotObjectiveView obj = view.Objectives[oi];
                Vector2 objPos = new Vector2(obj.x, obj.y);
                float dist = Vector2.Distance(selfPos, objPos);
                if (isBeginner && dist > 24f) continue;
                float blessingMod = 1.0f;
                if (obj.upcomingBlessingId > 0)
                {
                    if (obj.kind == MajorObjectiveKind.Prosperity && view.MatchTime < 1200f) blessingMod = 1.08f;
                    else if (obj.kind == MajorObjectiveKind.Siege && view.MatchTime >= 600f) blessingMod = 1.09f;
                }
                if (obj.phase == MajorObjectivePhase.Capturing)
                {
                    float urg = p.objectiveCaptureWeight * (dist < 28f ? 1.06f : 0.85f) * blessingMod;
                    if (role == BotRole.AdvancedJungle || isSupport || dist < 18f) urg *= 1.06f;
                    Consider(BotMacroGoalKind.ContestObjective, urg * personality.teamCooperation * objMult, objPos, "Mid", 0, dist < 16f && hpPct > 0.35f, travelScale: 0.55f);
                }
                else if (obj.phase == MajorObjectivePhase.Alive && view.MatchTime >= 240f)
                {
                    float objScore = p.objectiveAliveWeight * (dist < 32f ? 1.04f : 0.72f) * blessingMod * personality.teamCooperation * objMult;
                    if (nearbyAllies >= 2 || role == BotRole.AdvancedJungle) objScore += 0.16f * objMult;
                    Consider(BotMacroGoalKind.ContestObjective, objScore, objPos, "Mid", 0, false, travelScale: 0.65f);
                }
            }

            // Defend threatened structure (Core > CoreTower > Barracks > Inner > Outer; keep early laners from pulling cross-map for minor Outer damage)
            if (threatenedStruct != null)
            {
                bool skipCrossLaneEarlyOuter = !isJungler && !isSupport && self.level < 8 && view.MatchTime < 720f &&
                    threatenedStruct.structureKind == LaneStructureKind.OuterTower &&
                    !string.Equals(threatenedStruct.laneId, homeLane, StringComparison.OrdinalIgnoreCase);
                if (!skipCrossLaneEarlyOuter)
                {
                    bool criticalOuter = threatenedStruct.structureKind == LaneStructureKind.OuterTower &&
                                         threatenedStruct.hp < threatenedStruct.maxHp * 0.50f;
                    float kindMult = threatenedStruct.structureKind == LaneStructureKind.Core ? 1.32f
                        : (threatenedStruct.structureKind == LaneStructureKind.CoreTower || threatenedStruct.structureKind == LaneStructureKind.Barracks ? 1.15f
                        : (criticalOuter ? 1.12f
                        : (threatenedStruct.structureKind == LaneStructureKind.InnerTower ? 1.04f : 0.94f)));
                    float defScore = p.defendStructureWeight * kindMult * (isJungler ? 0.82f : 1.02f);
                    int claimant = comms != null ? comms.SharedMemory.GetActiveClaimant($"Def:{threatenedStruct.id}", view.MatchTime) : 0;
                    if (claimant != 0 && claimant != self.id && threatenedStruct.structureKind != LaneStructureKind.Core &&
                        Vector2.Distance(selfPos, structThreatPos) > 22f)
                    {
                        defScore -= 0.18f;
                    }
                    Consider(BotMacroGoalKind.Defend, defScore, structThreatPos, threatenedStruct.laneId, threatenedStruct.id, travelScale: 0.35f);
                }
            }

            // Local Trade (bounded strictly so early-game sidelaners do not walk across the whole map!)
            if (nearestEnemy != null && nearestEnemyDist <= 12.5f)
            {
                Vector2 enemyPos = new Vector2(nearestEnemy.x, nearestEnemy.y);
                float eHp = nearestEnemy.maxHp > 0f ? nearestEnemy.hp / nearestEnemy.maxHp : 1f;
                bool enemyBehindTower = nearestEnemyTower != null && nearestEnemyTower.alive &&
                    Vector2.Distance(enemyPos, view.EnemyFountainPos) <
                    Vector2.Distance(new Vector2(nearestEnemyTower.x, nearestEnemyTower.y), view.EnemyFountainPos) - 1.5f;
                bool allowDiveTrade = eHp < 0.18f && hpPct > 0.55f && nearestEnemyDist < 4.5f;
                bool laneBoundOk = isJungler || isSupport || view.MatchTime >= 720f ||
                                   DistanceToLanePolyline(match, homeLane, enemyPos) <= 22f || nearExposedCoreOrRax;

                if ((!enemyBehindTower || allowDiveTrade) && laneBoundOk)
                {
                    float powerRatio = EstimatePowerRatio(self, nearestEnemy, nearbyAllies, nearbyEnemies);
                    float distFactor = Mathf.Lerp(1.0f, 0.58f, Mathf.Clamp01((nearestEnemyDist - 4.0f) / 8.5f));
                    float tScore = p.tradeWeight * powerRatio * distFactor * personality.aggression;
                    if (eHp < 0.34f) tScore += 0.24f * personality.riskTolerance;
                    if (isSupport && carryAlly != null && nearestEnemyDist < 8.5f) tScore += 0.12f;
                    if (hpPct < 0.36f && eHp > 0.55f) tScore -= 0.30f;
                    Consider(BotMacroGoalKind.Trade, tScore, enemyPos, homeLane, nearestEnemy.id, travelScale: 0.3f);
                }
            }

            // Support role
            if (isSupport)
            {
                if (carryAlly != null)
                {
                    Vector2 cPos = new Vector2(carryAlly.x, carryAlly.y);
                    Vector2 retreatFallback = view.Team == LaneTeam.Blue ? Vector2.left : Vector2.right;
                    Vector2 toFountain = (view.OwnFountainPos - cPos).sqrMagnitude > 0.01f
                        ? (view.OwnFountainPos - cPos).normalized : retreatFallback;
                    Vector2 orbitPt = match.Map.ClampInsideLane(cPos + toFountain * 2.8f);
                    Consider(BotMacroGoalKind.ProtectAlly, p.supportProtectWeight * personality.teamCooperation,
                        orbitPt, homeLane, carryAlly.id, travelScale: 0.4f);
                }
                if (view.IsStandardMode && self.wardCharges > 0 && hpPct > 0.45f)
                {
                    Vector2 wardPt = FindSafeWardTarget(match, view, selfPos, homeLane);
                    if (Vector2.Distance(selfPos, wardPt) <= 20f)
                    {
                        float wardWeight = carryAlly == null ? 0.72f : 0.58f;
                        Consider(BotMacroGoalKind.Ward, wardWeight * personality.exploration, wardPt, homeLane);
                    }
                }
            }

            // Jungler role: Countergank urgent allied skirmishes at any match time + SafeJg/AdvJg zoning + Ganks + Invades
            if (isJungler)
            {
                if (woundedAlly != null && hpPct >= 0.42f && view.VisibleEnemies.Count > 0)
                {
                    Vector2 allyPos = new Vector2(woundedAlly.x, woundedAlly.y);
                    HeroSnap gankThreat = null;
                    float bestThreatD = float.MaxValue;
                    for (int i = 0; i < view.VisibleEnemies.Count; i++)
                    {
                        HeroSnap ve = view.VisibleEnemies[i];
                        Vector2 ePos = new Vector2(ve.x, ve.y);
                        float dAlly = Vector2.Distance(allyPos, ePos);
                        float dSelf = Vector2.Distance(selfPos, ePos);
                        if (dAlly <= 16.0f && dSelf / moveSpd <= 11.0f && dSelf < bestThreatD)
                        {
                            bestThreatD = dSelf;
                            gankThreat = ve;
                        }
                    }
                    if (gankThreat != null)
                    {
                        Vector2 threatPos = new Vector2(gankThreat.x, gankThreat.y);
                        float cgScore = Mathf.Max(0.95f, p.countergankWeight) * personality.teamCooperation * gankMult;
                        Consider(BotMacroGoalKind.Countergank, cgScore, threatPos, homeLane, gankThreat.id, isEmergency: bestThreatD <= 14.0f, travelScale: 0.35f);
                    }
                }

                if (view.JungleUnlocked)
                {
                    BotCampMemory bestCamp = PickBestCampV060(memory, comms, self.id, selfPos, self.level, role, view.MatchTime);
                    if (bestCamp != null)
                    {
                        float campScore = p.jungleCampWeight * personality.farmingPreference;
                        if (hpPct < 0.45f && bestCamp.isBuff) campScore -= 0.26f;
                        Consider(BotMacroGoalKind.Farm, campScore, bestCamp.anchor, role.ToString());
                    }
                    else
                    {
                        BotCampMemory soonCamp = PickSoonestRespawningCamp(memory, role, selfPos, view.MatchTime, 16f);
                        if (soonCamp != null)
                        {
                            Consider(BotMacroGoalKind.Farm, 0.48f * personality.farmingPreference, soonCamp.anchor, role.ToString(), travelScale: 0.35f);
                        }
                        else if (EvaluateJunglerLaneAssist(match, view, selfPos, out BotMacroGoalKind jgLaneGoal, out string jgLaneId, out Vector2 jgLanePos))
                        {
                            Consider(jgLaneGoal, 0.52f * personality.farmingPreference, jgLanePos, jgLaneId, travelScale: 0.40f);
                        }
                        else
                        {
                            BotCampMemory roamCamp = PickInvadeCamp(memory, selfPos);
                            Vector2 roamPt = roamCamp != null ? roamCamp.anchor : FindPreCampLookout(match, view, role, 1);
                            Consider(BotMacroGoalKind.Roam, 0.42f * personality.exploration, roamPt, "Jungle", travelScale: 0.45f);
                        }
                    }

                    if (role == BotRole.AdvancedJungle && view.VisibleMonsters.Count > 0)
                    {
                        for (int mi = 0; mi < view.VisibleMonsters.Count; mi++)
                        {
                            MonsterSnap mon = view.VisibleMonsters[mi];
                            if (mon.isRiverWanderer)
                            {
                                Consider(BotMacroGoalKind.Roam, p.gankWeight * personality.roamingPreference * gankMult,
                                    new Vector2(mon.x, mon.y), "Mid", mon.id, travelScale: 0.5f);
                            }
                        }
                    }

                    if (role == BotRole.AdvancedJungle && hpPct >= 0.56f)
                    {
                        for (int i = 0; i < view.VisibleEnemies.Count; i++)
                        {
                            HeroSnap ve = view.VisibleEnemies[i];
                            Vector2 ePos = new Vector2(ve.x, ve.y);
                            if (IsEnemyOverextended(view, ePos) && Vector2.Distance(selfPos, ePos) / moveSpd <= 14f)
                            {
                                Consider(BotMacroGoalKind.Gank, p.gankWeight * personality.aggression * personality.roamingPreference * gankMult,
                                    ePos, homeLane, ve.id, travelScale: 0.85f);
                            }
                        }

                        BotCampMemory invadeCamp = PickInvadeCamp(memory, selfPos);
                        if (invadeCamp != null && AllKnownEnemiesFarFrom(memory, invadeCamp.anchor, view.MatchTime, 42f))
                        {
                            Consider(BotMacroGoalKind.Invade, p.invadeWeight * personality.riskTolerance * personality.exploration * gankMult,
                                invadeCamp.anchor, "Jungle", travelScale: 0.7f);
                        }
                    }
                }
                else
                {
                    // Pre-60s 3-phase jungle patrol & camp staging so junglers actively guard & never trigger 25s stationary idle:
                    // Phase 0 (<16s): guard river-side choke; Phase 1 (16..38s): patrol opposite approach (>=16u apart); Phase 2 (>=38s): stage at starting camp
                    Vector2 preTarget;
                    if (view.MatchTime >= 38f)
                    {
                        BotCampMemory firstCamp = FindStartingCamp(memory, role, view.OwnFountainPos);
                        preTarget = firstCamp != null ? firstCamp.anchor : FindPreCampLookout(match, view, role, 2);
                    }
                    else if (view.MatchTime >= 16f)
                    {
                        preTarget = FindPreCampLookout(match, view, role, 1);
                    }
                    else
                    {
                        preTarget = FindPreCampLookout(match, view, role, 0);
                    }
                    Consider(BotMacroGoalKind.Regroup, 0.50f, preTarget, "Mid", travelScale: 0.25f);
                }

                // Close out exposed Barracks / Core if safe from towers
                BotTowerView exposedStruct = FindPriorityEnemyStructure(view, selfPos, homeLane);
                if (exposedStruct != null && exposedStruct.alive && !exposedStruct.invulnerable && exposedStruct.attackRange <= 0.1f)
                {
                    Vector2 sp = new Vector2(exposedStruct.x, exposedStruct.y);
                    if (Vector2.Distance(selfPos, sp) <= 50f && !IsPointNearUntankedEnemyShootingTower(view, sp) && hpPct > 0.35f)
                    {
                        float sScore = (exposedStruct.structureKind == LaneStructureKind.Core ? p.coreFinishUrgency : p.siegeStructureWeight) * personality.aggression * siegeMult;
                        Consider(BotMacroGoalKind.Siege, sScore, sp, exposedStruct.laneId, exposedStruct.id, travelScale: 0.45f);
                    }
                }
            }
            else
            {
                // Laning roles: curved lane wave evaluation & Siege (low travel penalty returning to own lane!)
                EvaluateLaneWaveGoalsV060(match, view, self, role, personality, p, selfPos, homeLane, homeLanePoint, nearestEnemy, nearestEnemyTower,
                    out BotMacroGoalKind waveGoal, out float waveScore, out Vector2 wavePos, out int waveTargetId);
                if (waveGoal == BotMacroGoalKind.Siege || (isBeginner && waveGoal == BotMacroGoalKind.Push))
                {
                    waveScore *= siegeMult;
                }
                Consider(waveGoal, waveScore, wavePos, homeLane, waveTargetId, travelScale: 0.15f);

                if (view.JungleUnlocked && hpPct > 0.72f && self.level >= 6 && waveGoal == BotMacroGoalKind.Push)
                {
                    BotCampMemory sideCamp = PickBestCampV060(memory, comms, self.id, selfPos, self.level, BotRole.SafeJungle, view.MatchTime);
                    if (sideCamp != null && Vector2.Distance(selfPos, sideCamp.anchor) <= 18f)
                    {
                        Consider(BotMacroGoalKind.Farm, 0.56f * personality.farmingPreference, sideCamp.anchor, homeLane);
                    }
                }
            }

            // Standard Ward placement
            if (view.IsStandardMode && !isSupport && self.wardCharges > 0 && hpPct > 0.55f &&
                Vector2.Distance(selfPos, view.OwnFountainPos) > 22f)
            {
                Vector2 wardPt = FindSafeWardTarget(match, view, selfPos, homeLane);
                if (Vector2.Distance(selfPos, wardPt) <= 18f)
                {
                    Consider(BotMacroGoalKind.Ward, 0.54f * personality.exploration, wardPt, homeLane);
                }
            }

            // Decentralized Ping Responses (strictly travel-cost bounded so top/bot don't sprint cross-map for minor pings)
            for (int pi = 0; pi < pingScratch.Count; pi++)
            {
                BotPingMessage pm = pingScratch[pi];
                if (pm.senderHeroId == self.id) continue;
                float dist = Vector2.Distance(selfPos, pm.location);
                float coopWeight = personality.teamCooperation * pm.confidence * p.pingCoopScale * coopPingMult;

                switch (pm.kind)
                {
                    case BotPingKind.DefendTower:
                        if (!isJungler && !isSupport && self.level < 8 && view.MatchTime < 720f &&
                            !string.Equals(pm.laneId, homeLane, StringComparison.OrdinalIgnoreCase))
                        {
                            break;
                        }
                        Consider(BotMacroGoalKind.Defend, p.defendStructureWeight * 0.92f * coopWeight, pm.location, pm.laneId, pm.targetId, travelScale: 0.75f);
                        break;
                    case BotPingKind.ContestObjective:
                        Consider(BotMacroGoalKind.ContestObjective, p.objectiveCaptureWeight * 0.76f * coopWeight, pm.location, "Mid", pm.targetId, travelScale: 0.75f);
                        break;
                    case BotPingKind.RequestGank:
                        if ((isJungler || role == BotRole.MidSolo || isSupport) && dist <= 52f)
                        {
                            Consider(BotMacroGoalKind.Gank, p.gankWeight * 0.92f * coopWeight * personality.roamingPreference, pm.location, pm.laneId, pm.targetId, travelScale: 0.85f);
                        }
                        break;
                    case BotPingKind.NeedAssistance:
                    case BotPingKind.PreparingEngage:
                        if (dist <= 36f || view.MatchTime >= 900f)
                        {
                            Consider(pm.kind == BotPingKind.NeedAssistance ? BotMacroGoalKind.Countergank : BotMacroGoalKind.Regroup,
                                p.countergankWeight * coopWeight, pm.location, pm.laneId, pm.targetId, travelScale: 0.85f);
                        }
                        break;
                }
            }

            TopUtilitySummary = top2Score > float.MinValue * 0.5f
                ? (top3Score > float.MinValue * 0.5f
                    ? $"{top1Kind}:{top1Score:0.00} | {top2Kind}:{top2Score:0.00} | {top3Kind}:{top3Score:0.00}"
                    : $"{top1Kind}:{top1Score:0.00} | {top2Kind}:{top2Score:0.00}")
                : $"{top1Kind}:{top1Score:0.00}";

            byte validBucketMask = 0;
            int validBucketCount = 0;
            int baseBestBucket = MapGoalToBucket(best.goal);
            int learnedBestBucket = baseBestBucket;
            float maxBaseBucket = float.MinValue;
            float maxLearnedBucket = float.MinValue;
            for (int b = 0; b < BotLearnedValueModel.StratOut; b++)
            {
                if (bucketHasGoal6[b])
                {
                    validBucketMask |= (byte)(1 << b);
                    validBucketCount++;
                    if (bucketBaseScore6[b] > maxBaseBucket)
                    {
                        maxBaseBucket = bucketBaseScore6[b];
                        baseBestBucket = b;
                    }
                    float totalB = bucketBaseScore6[b] + stratDelta6[b];
                    if (totalB > maxLearnedBucket)
                    {
                        maxLearnedBucket = totalB;
                        learnedBestBucket = b;
                    }
                }
            }

            if (trajSink != null && policyConfig != null && policyConfig.enableLearnedModel && policyConfig.learnedModel != null &&
                !best.isEmergency && validBucketCount > 1 &&
                (trajSink.TrackBothTeams || trajSink.TrackedTeam == view.Team))
            {
                trajSink.TotalEvaluatedMacroDecisions++;
                if (learnedBestBucket != baseBestBucket)
                {
                    trajSink.LearnedFlippedMacroDecisions++;
                }
            }

            float chosenLogProb = 0f;
            bool sampledByPolicy = false;
            if (policyConfig != null && policyConfig.ppoExplorationTemp > 0f &&
                policyConfig.enableLearnedModel && policyConfig.learnedModel != null &&
                !best.isEmergency && validBucketCount > 1)
            {
                sampledByPolicy = true;
                float temp = Mathf.Max(0.05f, policyConfig.ppoExplorationTemp);
                float maxLogit = float.MinValue;
                for (int b = 0; b < BotLearnedValueModel.StratOut; b++)
                {
                    if (!bucketHasGoal6[b]) continue;
                    float logit = (bucketBaseScore6[b] + stratDelta6[b]) / temp;
                    if (logit > maxLogit) maxLogit = logit;
                }
                float sumExp = 0f;
                for (int b = 0; b < BotLearnedValueModel.StratOut; b++)
                {
                    if (!bucketHasGoal6[b]) continue;
                    sumExp += Mathf.Exp((bucketBaseScore6[b] + stratDelta6[b]) / temp - maxLogit);
                }
                uint h = unchecked((uint)((match != null ? match.MatchSeed : 1) * 747796405 + self.id * 2654435761u + view.Tick * 2246822519u));
                h ^= h >> 13;
                h *= 1274126177u;
                h ^= h >> 16;
                float u = (h & 0xFFFFu) / 65536f;
                float cdf = 0f;
                int picked = MapGoalToBucket(best.goal);
                float pickedProb = 1f;
                for (int b = 0; b < BotLearnedValueModel.StratOut; b++)
                {
                    if (!bucketHasGoal6[b]) continue;
                    float pB = Mathf.Exp((bucketBaseScore6[b] + stratDelta6[b]) / temp - maxLogit) / Mathf.Max(1e-6f, sumExp);
                    cdf += pB;
                    if (u <= cdf)
                    {
                        picked = b;
                        pickedProb = pB;
                        break;
                    }
                    picked = b;
                    pickedProb = pB;
                }
                best = bucketBestGoal6[picked];
                chosenLogProb = Mathf.Log(Mathf.Max(1e-6f, pickedProb));
            }

            // Persist commitment unless outscored by margin or goal target disappeared
            if (hasInitialGoal && !best.isEmergency && best.goal != CurrentGoal && hasCurrentGoalLive)
            {
                float reqMargin = CommitAge < p.minCommitSeconds ? p.goalSwitchMargin * 1.45f : p.goalSwitchMargin;
                if (best.score < currentGoalLive.score + reqMargin)
                {
                    CurrentScore = currentGoalLive.score;
                    CurrentTargetPos = currentGoalLive.targetPos;
                    CurrentLaneId = currentGoalLive.laneId;
                    CurrentTargetId = currentGoalLive.targetId;
                    SetSoftTeamClaim(comms, currentGoalLive, self.id, view.MatchTime);
                    if (trajSink != null)
                    {
                        RecordMacroTrajectorySample(trajSink, match, view, self, role, stratFeatures14, bucketBaseScore6, validBucketMask, MapGoalToBucket(currentGoalLive.goal), 0f, false, baseBestBucket, isCommittedHold: true);
                    }
                    return currentGoalLive;
                }
            }

            string switchReason = best.isEmergency
                ? $"Emergency:{best.goal}"
                : (!hasCurrentGoalLive
                    ? $"PrevUnavailable({CurrentGoal})"
                    : $"Outscored(+{(best.score - currentGoalLive.score):0.00} {best.goal}>{CurrentGoal})");
            BotGoalDecision finalDec = CommitResult(best.goal, best.score, best.targetPos, best.laneId, best.targetId, best.isEmergency, switchReason);
            SetSoftTeamClaim(comms, finalDec, self.id, view.MatchTime);
            if (trajSink != null)
            {
                RecordMacroTrajectorySample(trajSink, match, view, self, role, stratFeatures14, bucketBaseScore6, validBucketMask, MapGoalToBucket(finalDec.goal), chosenLogProb, sampledByPolicy, baseBestBucket);
            }
            return finalDec;
        }

        private static void SetSoftTeamClaim(BotTeamCommBus comms, BotGoalDecision dec, int heroId, float now)
        {
            if (comms == null) return;
            if (dec.goal == BotMacroGoalKind.Defend && dec.targetId > 0)
            {
                comms.SharedMemory.SetClaim($"Def:{dec.targetId}", heroId, now, 5.0f);
            }
            else if (dec.goal == BotMacroGoalKind.Farm && (string.Equals(dec.laneId, "SafeJungle", StringComparison.Ordinal) ||
                     string.Equals(dec.laneId, "AdvancedJungle", StringComparison.Ordinal)))
            {
                comms.SharedMemory.SetClaim($"Jg:{Mathf.RoundToInt(dec.targetPos.x)}_{Mathf.RoundToInt(dec.targetPos.y)}", heroId, now, 5.0f);
            }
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

        public static Vector2 ComputeCurvedLanePoint(LaneMatch match, string laneId, Vector2 fromPos, Vector2 targetPos)
        {
            if (match == null || match.Map == null || match.Map.SylvanData == null ||
                match.Map.SylvanData.lanes == null || match.Map.SylvanData.lanes.Length == 0)
            {
                return targetPos;
            }

            LanePolylineDto chosen = FindLanePolyline(match.Map.SylvanData, laneId);
            if (chosen == null || chosen.pts == null || chosen.pts.Length < 2) return targetPos;

            float distToTarget = Vector2.Distance(fromPos, targetPos);
            if (distToTarget <= 15f) return targetPos;

            int selfIdx = FindNearestPolylineIdx(chosen.pts, fromPos);
            int dstIdx = FindNearestPolylineIdx(chosen.pts, targetPos);
            if (selfIdx == dstIdx) return targetPos;

            int dir = dstIdx > selfIdx ? 1 : -1;
            int stepIdx = selfIdx;
            float accumDist = 0f;
            while (stepIdx != dstIdx && accumDist < 16f)
            {
                int nextIdx = stepIdx + dir;
                accumDist += Vector2.Distance(chosen.pts[stepIdx].ToVec2(), chosen.pts[nextIdx].ToVec2());
                stepIdx = nextIdx;
            }
            Vector2 wp = chosen.pts[stepIdx].ToVec2();
            return (match.Map.NavGrid != null ? match.Map.NavGrid.IsStaticWalkable(wp) : match.Map.IsWalkable(wp))
                ? wp
                : match.Map.NearestWalkable(wp, false, false);
        }

        private static LanePolylineDto FindLanePolyline(SylvanMapData sd, string laneId)
        {
            if (sd == null || sd.lanes == null || sd.lanes.Length == 0) return null;
            for (int i = 0; i < sd.lanes.Length; i++)
            {
                if (string.Equals(sd.lanes[i].name, laneId, StringComparison.OrdinalIgnoreCase))
                {
                    return sd.lanes[i];
                }
            }
            return sd.lanes[0];
        }

        private static int FindNearestPolylineIdx(Vec2Dto[] pts, Vector2 pos)
        {
            int bestIdx = 0;
            float bestSq = float.MaxValue;
            for (int i = 0; i < pts.Length; i++)
            {
                float sq = (pts[i].ToVec2() - pos).sqrMagnitude;
                if (sq < bestSq)
                {
                    bestSq = sq;
                    bestIdx = i;
                }
            }
            return bestIdx;
        }

        private static float DistanceToLanePolyline(LaneMatch match, string laneId, Vector2 pos)
        {
            if (match == null || match.Map == null || match.Map.SylvanData == null) return 0f;
            LanePolylineDto poly = FindLanePolyline(match.Map.SylvanData, laneId);
            if (poly == null || poly.pts == null || poly.pts.Length == 0) return 0f;
            float best = float.MaxValue;
            for (int i = 0; i < poly.pts.Length; i++)
            {
                float d = Vector2.Distance(pos, poly.pts[i].ToVec2());
                if (d < best) best = d;
            }
            return best;
        }

        private static void EvaluateLaneWaveGoalsV060(
            LaneMatch match,
            TeamPerceptionView view,
            HeroSnap self,
            BotRole role,
            BotPersonality personality,
            BotPolicyParams p,
            Vector2 selfPos,
            string laneId,
            Vector2 homeLanePoint,
            HeroSnap nearestEnemy,
            BotTowerView nearestEnemyTower,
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
                if (Vector2.Distance(selfPos, mp) <= 13f) ownMinionsNear++;
                if (string.Equals(m.laneId, laneId, StringComparison.OrdinalIgnoreCase))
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
                Vector2 mp = new Vector2(m.x, m.y);
                if (Vector2.Distance(selfPos, mp) <= 14.5f)
                {
                    enemyMinionsNear++;
                    avgEnemyMinion += mp;
                }
            }

            BotTowerView targetStruct = FindPriorityEnemyStructure(view, selfPos, laneId) ?? nearestEnemyTower;
            if (targetStruct != null && targetStruct.alive && !targetStruct.invulnerable)
            {
                Vector2 tPos = new Vector2(targetStruct.x, targetStruct.y);
                float distToStruct = Vector2.Distance(selfPos, tPos);
                bool isNonShooting = targetStruct.attackRange <= 0.1f;
                if (isNonShooting)
                {
                    if ((distToStruct <= 38f || enemyMinionsNear == 0) &&
                        !IsPointNearUntankedEnemyShootingTower(view, tPos) && hpPct > 0.34f)
                    {
                        goal = BotMacroGoalKind.Siege;
                        score = (targetStruct.structureKind == LaneStructureKind.Core ? p.coreFinishUrgency : p.siegeStructureWeight) * personality.aggression;
                        targetPos = ComputeCurvedLanePoint(match, laneId, selfPos, tPos);
                        targetId = targetStruct.id;
                        return;
                    }
                }
                else if (distToStruct <= targetStruct.attackRange + 9.0f &&
                         (enemyMinionsNear == 0 || view.MatchTime >= 360f || self.level >= 6 || targetStruct.hp < targetStruct.maxHp * 0.50f))
                {
                    // Matches execution threshold cleanly (140f)!
                    int tankingMinions = 0;
                    for (int i = 0; i < view.AlliedMinions.Count; i++)
                    {
                        MinionSnap m = view.AlliedMinions[i];
                        if (m.hp > 140f && Vector2.Distance(new Vector2(m.x, m.y), tPos) <= targetStruct.attackRange - 0.15f)
                        {
                            tankingMinions++;
                        }
                    }
                    if ((tankingMinions >= 2 || (tankingMinions >= 1 && self.level >= 9 && hpPct > 0.62f)) && hpPct > 0.52f)
                    {
                        float plateBonus = (targetStruct.platesActive && targetStruct.platesRemaining > 0 && view.MatchTime < 840f) ? 0.14f : 0f;
                        goal = BotMacroGoalKind.Siege;
                        score = p.siegeStructureWeight * 0.92f * personality.aggression + plateBonus;
                        targetPos = tPos;
                        targetId = targetStruct.id;
                        return;
                    }
                }
            }

            if (enemyMinionsNear > 0)
            {
                Vector2 cluster = avgEnemyMinion / enemyMinionsNear;
                if (ownMinionsNear >= enemyMinionsNear + 2 && (nearestEnemy == null || Vector2.Distance(selfPos, new Vector2(nearestEnemy.x, nearestEnemy.y)) > 11f))
                {
                    goal = BotMacroGoalKind.Push;
                    score = (p.farmWaveWeight + p.pushBonus) * personality.farmingPreference;
                    targetPos = cluster;
                    return;
                }
                if (enemyMinionsNear > ownMinionsNear + 1)
                {
                    goal = BotMacroGoalKind.Freeze;
                    score = (p.farmWaveWeight + p.freezeBonus) * personality.farmingPreference;
                    targetPos = cluster;
                    return;
                }
                goal = BotMacroGoalKind.Farm;
                score = p.farmWaveWeight * personality.farmingPreference;
                targetPos = cluster;
                return;
            }

            // Follow curved lane polyline along wave progression cleanly
            Vector2 desiredDest = homeLanePoint;
            bool latePush = view.MatchTime >= 660f || self.level >= 9;
            if (latePush && targetStruct != null && targetStruct.alive && !targetStruct.invulnerable)
            {
                Vector2 structPos = new Vector2(targetStruct.x, targetStruct.y);
                bool canAdvancePastMid = bestAllyDistFromOwnFountain > Vector2.Distance(homeLanePoint, view.OwnFountainPos);
                Vector2 rawPushDest = canAdvancePastMid
                    ? furthestAlliedMinion
                    : (!IsPointNearUntankedEnemyShootingTower(view, structPos) ? structPos : homeLanePoint);
                if (IsPointNearUntankedEnemyShootingTower(view, rawPushDest) &&
                    nearestEnemyTower != null && nearestEnemyTower.alive && nearestEnemyTower.attackRange > 0.1f)
                {
                    Vector2 tPos = new Vector2(nearestEnemyTower.x, nearestEnemyTower.y);
                    Vector2 retreatFallback = view.Team == LaneTeam.Blue ? Vector2.left : Vector2.right;
                    Vector2 dirHome = (view.OwnFountainPos - tPos).sqrMagnitude > 0.01f
                        ? (view.OwnFountainPos - tPos).normalized
                        : retreatFallback;
                    rawPushDest = match.Map.ClampInsideLane(tPos + dirHome * (nearestEnemyTower.attackRange + 2.6f));
                }
                desiredDest = rawPushDest;
                goal = BotMacroGoalKind.Push;
                score = p.farmWaveWeight * 0.90f * personality.aggression;
                targetPos = ComputeCurvedLanePoint(match, laneId, selfPos, desiredDest);
                targetId = targetStruct.id;
                return;
            }

            float selfDistFountain = Vector2.Distance(selfPos, view.OwnFountainPos);
            float midDistFountain = Vector2.Distance(homeLanePoint, view.OwnFountainPos);
            if (view.WaveNumber == 0 && view.MatchTime < 18f && selfDistFountain < midDistFountain * 0.72f)
            {
                // Guard outer lane curve cleanly before wave 1 arrives (never pull backward!)
                desiredDest = ComputeCurvedLanePoint(match, laneId, view.OwnFountainPos, Vector2.Lerp(view.OwnFountainPos, homeLanePoint, 0.68f));
            }
            else if (bestAllyDistFromOwnFountain > 0f && (view.WaveNumber >= 1 || view.MatchTime >= 20f))
            {
                Vector2 retreatFallback = view.Team == LaneTeam.Blue ? Vector2.left : Vector2.right;
                Vector2 dirBack = (view.OwnFountainPos - furthestAlliedMinion).sqrMagnitude > 0.01f
                    ? (view.OwnFountainPos - furthestAlliedMinion).normalized
                    : retreatFallback;
                Vector2 followPos = match.Map.ClampInsideLane(furthestAlliedMinion + dirBack * 2.4f);
                if (!IsPointNearUntankedEnemyShootingTower(view, followPos))
                {
                    desiredDest = followPos;
                }
                else if (nearestEnemyTower != null && nearestEnemyTower.alive && nearestEnemyTower.attackRange > 0.1f)
                {
                    Vector2 tPos = new Vector2(nearestEnemyTower.x, nearestEnemyTower.y);
                    Vector2 dirHome = (view.OwnFountainPos - tPos).sqrMagnitude > 0.01f ? (view.OwnFountainPos - tPos).normalized : dirBack;
                    desiredDest = match.Map.ClampInsideLane(tPos + dirHome * (nearestEnemyTower.attackRange + 2.6f));
                }
            }
            goal = BotMacroGoalKind.Farm;
            score = p.farmWaveWeight * 0.85f * personality.farmingPreference;
            targetPos = ComputeCurvedLanePoint(match, laneId, selfPos, desiredDest);
        }

        private static BotCampMemory PickBestCampV060(
            BotMemory memory, BotTeamCommBus comms, int selfHeroId, Vector2 selfPos, int level, BotRole role, float now)
        {
            if (memory == null) return null;
            IReadOnlyList<BotCampMemory> camps = memory.Camps;
            bool isSafeRole = role == BotRole.SafeJungle;

            // Phase A: Strict role zone match first (SafeJg -> Safe camps; AdvJg -> Adv camps)
            BotCampMemory bestStrict = null;
            float bestStrictU = float.MinValue;
            BotCampMemory bestFallback = null;
            float bestFallbackU = float.MinValue;

            for (int i = 0; i < camps.Count; i++)
            {
                BotCampMemory c = camps[i];
                if (!c.expectedAlive || !c.isOwnSide) continue;
                if (c.isBuff && level < 3) continue;

                bool isSafeZone = string.Equals(c.zone, "Safe", StringComparison.OrdinalIgnoreCase);
                string claimKey = $"Jg:{Mathf.RoundToInt(c.anchor.x)}_{Mathf.RoundToInt(c.anchor.y)}";
                int claimant = comms != null ? comms.SharedMemory.GetActiveClaimant(claimKey, now) : 0;
                float claimPenalty = (claimant != 0 && claimant != selfHeroId) ? 0.55f : 0f;

                float dist = Vector2.Distance(selfPos, c.anchor);
                float u = (c.isBuff ? 1.25f : 1.0f) - dist * 0.016f - claimPenalty;
                if (isSafeZone == isSafeRole)
                {
                    if (u > bestStrictU)
                    {
                        bestStrictU = u;
                        bestStrict = c;
                    }
                }
                else
                {
                    float fallbackU = u - 0.24f;
                    if (fallbackU > bestFallbackU)
                    {
                        bestFallbackU = fallbackU;
                        bestFallback = c;
                    }
                }
            }
            return bestStrict ?? bestFallback;
        }

        private static BotCampMemory PickSoonestRespawningCamp(
            BotMemory memory, BotRole role, Vector2 selfPos, float now, float maxWaitSec)
        {
            if (memory == null) return null;
            bool isSafeRole = role == BotRole.SafeJungle;
            BotCampMemory best = null;
            float bestEta = float.MaxValue;
            IReadOnlyList<BotCampMemory> camps = memory.Camps;
            for (int i = 0; i < camps.Count; i++)
            {
                BotCampMemory c = camps[i];
                if (!c.isOwnSide || c.expectedAlive) continue;
                bool isSafeZone = string.Equals(c.zone, "Safe", StringComparison.OrdinalIgnoreCase);
                if (isSafeZone != isSafeRole) continue;
                float eta = c.estimatedRespawnTime - now;
                if (eta > maxWaitSec) continue;
                float weighted = Mathf.Max(0f, eta) + Vector2.Distance(selfPos, c.anchor) * 0.12f;
                if (weighted < bestEta)
                {
                    bestEta = weighted;
                    best = c;
                }
            }
            return best;
        }

        private static bool EvaluateJunglerLaneAssist(
            LaneMatch match, TeamPerceptionView view, Vector2 selfPos,
            out BotMacroGoalKind assistGoal, out string assistLane, out Vector2 assistPos)
        {
            assistGoal = BotMacroGoalKind.Farm;
            assistLane = "Mid";
            assistPos = Vector2.zero;

            Vector2 bestPos = Vector2.zero;
            string bestLane = "Mid";
            BotMacroGoalKind bestGoal = BotMacroGoalKind.Farm;
            float bestDist = float.MaxValue;

            for (int i = 0; i < view.VisibleEnemyMinions.Count; i++)
            {
                MinionSnap em = view.VisibleEnemyMinions[i];
                Vector2 mp = new Vector2(em.x, em.y);
                float d = Vector2.Distance(selfPos, mp);
                if (d > 65f) continue;
                int alliesNear = 0;
                for (int a = 0; a < view.Allies.Count; a++)
                {
                    HeroSnap ah = view.Allies[a];
                    if (ah.phase != LanePhase.Dead && Vector2.Distance(new Vector2(ah.x, ah.y), mp) <= 16f) alliesNear++;
                }
                if (alliesNear <= 1 && d < bestDist)
                {
                    bestDist = d;
                    bestPos = mp;
                    bestLane = string.IsNullOrEmpty(em.laneId) ? "Mid" : em.laneId;
                    bestGoal = BotMacroGoalKind.Farm;
                }
            }

            if (bestDist >= float.MaxValue)
            {
                for (int i = 0; i < view.AlliedMinions.Count; i++)
                {
                    MinionSnap am = view.AlliedMinions[i];
                    Vector2 mp = new Vector2(am.x, am.y);
                    float d = Vector2.Distance(selfPos, mp);
                    if (d > 65f) continue;
                    int alliesNear = 0;
                    for (int a = 0; a < view.Allies.Count; a++)
                    {
                        HeroSnap ah = view.Allies[a];
                        if (ah.phase != LanePhase.Dead && Vector2.Distance(new Vector2(ah.x, ah.y), mp) <= 16f) alliesNear++;
                    }
                    if (alliesNear == 0 && d < bestDist)
                    {
                        bestDist = d;
                        bestPos = mp;
                        bestLane = string.IsNullOrEmpty(am.laneId) ? "Mid" : am.laneId;
                        bestGoal = BotMacroGoalKind.Push;
                    }
                }
            }

            if (bestDist < float.MaxValue)
            {
                assistGoal = bestGoal;
                assistLane = bestLane;
                assistPos = ComputeCurvedLanePoint(match, bestLane, selfPos, bestPos);
                return true;
            }
            return false;
        }

        private static BotCampMemory FindStartingCamp(BotMemory memory, BotRole role, Vector2 ownFountain)
        {
            if (memory == null) return null;
            bool wantSafe = role == BotRole.SafeJungle;
            BotCampMemory best = null;
            float bestDist = float.MaxValue;
            IReadOnlyList<BotCampMemory> camps = memory.Camps;
            for (int i = 0; i < camps.Count; i++)
            {
                BotCampMemory c = camps[i];
                if (!c.isOwnSide || c.isBuff) continue;
                bool isSafe = string.Equals(c.zone, "Safe", StringComparison.OrdinalIgnoreCase);
                if (isSafe != wantSafe) continue;
                float d = Vector2.Distance(ownFountain, c.anchor);
                if (d < bestDist)
                {
                    bestDist = d;
                    best = c;
                }
            }
            return best;
        }

        private static Vector2 FindPreCampLookout(LaneMatch match, TeamPerceptionView view, BotRole role, int phaseIdx)
        {
            Vector2 ownFountain = view.OwnFountainPos;
            Vector2 advanceFallback = view.Team == LaneTeam.Blue ? Vector2.right : Vector2.left;
            Vector2 dirHome = (view.EnemyFountainPos - ownFountain).sqrMagnitude > 0.01f
                ? (view.EnemyFountainPos - ownFountain).normalized
                : advanceFallback;
            Vector2 perp = new Vector2(-dirHome.y, dirHome.x);
            float sideSign = role == BotRole.SafeJungle ? -1f : 1f;
            float along = phaseIdx == 0 ? 0.36f : (phaseIdx == 1 ? 0.48f : 0.56f);
            float lat = phaseIdx == 0 ? 10f : (phaseIdx == 1 ? 24f : 18f);
            Vector2 raw = Vector2.Lerp(ownFountain, Vector2.zero, along) + perp * (sideSign * lat);
            return match != null && match.Map != null ? match.Map.NearestWalkable(raw, false, false) : raw;
        }

        private static BotCampMemory PickInvadeCamp(BotMemory memory, Vector2 selfPos)
        {
            if (memory == null) return null;
            BotCampMemory best = null;
            float bestDist = float.MaxValue;
            IReadOnlyList<BotCampMemory> camps = memory.Camps;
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
                if (!em.alive || em.ConfidenceAt(now) < 0.25f) continue;
                countSeen++;
                if (Vector2.Distance(em.lastSeenPos, pt) < minDistance) return false;
            }
            return countSeen > 0;
        }

        private static bool IsEnemyOverextended(TeamPerceptionView view, Vector2 enemyPos)
        {
            float dOwn = Vector2.Distance(enemyPos, view.OwnFountainPos);
            float dEnemy = Vector2.Distance(enemyPos, view.EnemyFountainPos);
            return dOwn + 12f < dEnemy;
        }

        private static bool IsMonsterClose(TeamPerceptionView view, Vector2 selfPos, float rad)
        {
            float rSq = rad * rad;
            for (int i = 0; i < view.VisibleMonsters.Count; i++)
            {
                MonsterSnap mon = view.VisibleMonsters[i];
                if (mon.hp > 0f && (new Vector2(mon.x, mon.y) - selfPos).sqrMagnitude <= rSq) return true;
            }
            return false;
        }

        private static Vector2 FindSafeWardTarget(LaneMatch match, TeamPerceptionView view, Vector2 selfPos, string laneId)
        {
            if (match != null && match.Map != null && match.Map.SylvanData != null &&
                match.Map.SylvanData.bushes != null && match.Map.SylvanData.bushes.Length > 0)
            {
                Vector2 best = selfPos;
                float bestScore = float.MaxValue;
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
                    float sc = Vector2.Distance(selfPos, c) + Vector2.Distance(c, Vector2.zero) * 0.28f;
                    if (sc < bestScore)
                    {
                        bestScore = sc;
                        best = c;
                    }
                }
                if (bestScore < float.MaxValue) return best;
            }
            return selfPos + (view.EnemyFountainPos - view.OwnFountainPos).normalized * 3.5f;
        }

        private static Vector2 GetLaneMidPoint(LaneMatch match, string laneId, LaneTeam team)
        {
            if (match != null && match.Map != null && match.Map.SylvanData != null)
            {
                LanePolylineDto chosen = FindLanePolyline(match.Map.SylvanData, laneId);
                if (chosen != null && chosen.pts != null && chosen.pts.Length > 0)
                {
                    Vector2 mp = chosen.pts[chosen.pts.Length / 2].ToVec2();
                    if (match.Map.NavGrid != null && !match.Map.NavGrid.IsStaticWalkable(mp))
                    {
                        return match.Map.NearestWalkable(mp, false, false);
                    }
                    return mp;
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
                if (t.structureKind == LaneStructureKind.Core) enemyCore = t;
                if (!string.IsNullOrEmpty(homeLane) &&
                    string.Equals(t.laneId, homeLane, StringComparison.OrdinalIgnoreCase) &&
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

            if (enemyCore != null && (Vector2.Distance(selfPos, new Vector2(enemyCore.x, enemyCore.y)) <= 58f || anyEnemyBarracksDown || view.MatchTime >= 540f))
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
                Vector2 tp = new Vector2(t.x, t.y);
                if (Vector2.Distance(pt, tp) > t.attackRange + 1.4f) continue;
                int tankingMinions = 0;
                for (int m = 0; m < view.AlliedMinions.Count; m++)
                {
                    MinionSnap ms = view.AlliedMinions[m];
                    if (ms.hp > 140f && Vector2.Distance(new Vector2(ms.x, ms.y), tp) <= t.attackRange + 0.5f) tankingMinions++;
                }
                if (tankingMinions < 1) return true;
            }
            return false;
        }

        private static BotTowerView FindBestThreatenedAlliedStructure(
            LaneMatch match, TeamPerceptionView view, Vector2 selfPos, out Vector2 towerPos, out bool coreExposedUnderAttack)
        {
            towerPos = Vector2.zero;
            coreExposedUnderAttack = false;
            BotTowerView best = null;
            float bestPri = float.MinValue;
            Vector2 bestStandPos = Vector2.zero;

            for (int i = 0; i < view.Towers.Count; i++)
            {
                BotTowerView t = view.Towers[i];
                if (t.team != view.Team || !t.alive || t.invulnerable) continue;
                Vector2 tp = new Vector2(t.x, t.y);
                float guardRad = t.attackRange > 0.1f ? t.attackRange + 3.5f : 11.5f;

                int enemyHeroesNear = 0;
                int enemyMinionsNear = 0;
                Vector2 closestAttacker = Vector2.zero;
                float closestAttackerD = float.MaxValue;
                for (int e = 0; e < view.VisibleEnemies.Count; e++)
                {
                    Vector2 ep = new Vector2(view.VisibleEnemies[e].x, view.VisibleEnemies[e].y);
                    float d = Vector2.Distance(tp, ep);
                    if (d <= guardRad + 2.5f)
                    {
                        enemyHeroesNear++;
                        if (d < closestAttackerD) { closestAttackerD = d; closestAttacker = ep; }
                    }
                }
                for (int m = 0; m < view.VisibleEnemyMinions.Count; m++)
                {
                    Vector2 mp = new Vector2(view.VisibleEnemyMinions[m].x, view.VisibleEnemyMinions[m].y);
                    float d = Vector2.Distance(tp, mp);
                    if (d <= guardRad)
                    {
                        enemyMinionsNear++;
                        if (d < closestAttackerD) { closestAttackerD = d; closestAttacker = mp; }
                    }
                }
                bool damaged = t.hp < t.maxHp * 0.99f;
                int hostileScore = enemyHeroesNear * 3 + enemyMinionsNear;
                if (hostileScore == 0) continue;
                if (!damaged && enemyHeroesNear == 0 && enemyMinionsNear < 2) continue;

                float basePri = t.structureKind == LaneStructureKind.Core ? 100f
                    : (t.structureKind == LaneStructureKind.CoreTower ? 65f
                    : (t.structureKind == LaneStructureKind.Barracks ? 55f
                    : (t.structureKind == LaneStructureKind.InnerTower ? 35f : 22f)));
                if (t.structureKind == LaneStructureKind.Core && t.hp < t.maxHp * 0.98f)
                {
                    coreExposedUnderAttack = true;
                }
                float pri = basePri + hostileScore * 2.5f - Vector2.Distance(selfPos, tp) * 0.18f;
                if (pri > bestPri)
                {
                    bestPri = pri;
                    best = t;
                    Vector2 advanceFallback = view.Team == LaneTeam.Blue ? Vector2.right : Vector2.left;
                    Vector2 frontDir = (closestAttackerD < float.MaxValue && (closestAttacker - tp).sqrMagnitude > 0.04f)
                        ? (closestAttacker - tp).normalized
                        : ((view.EnemyFountainPos - tp).sqrMagnitude > 0.01f ? (view.EnemyFountainPos - tp).normalized : advanceFallback);
                    Vector2 rawStand = tp + frontDir * (t.attackRange > 0.1f ? 3.2f : 2.6f);
                    if (closestAttackerD < float.MaxValue && closestAttackerD <= 4.5f)
                    {
                        rawStand = Vector2.Lerp(rawStand, closestAttacker, 0.35f);
                    }
                    bestStandPos = match != null && match.Map != null
                        ? match.Map.NearestWalkable(match.Map.ClampInsideLane(rawStand), false, false)
                        : rawStand;
                }
            }
            towerPos = bestStandPos;
            return best;
        }

        private static float EstimatePowerRatio(HeroSnap self, HeroSnap enemy, int nearbyAllies, int nearbyEnemies)
        {
            float selfPower = (self.hp * 0.8f + self.maxHp * 0.2f + self.shieldHp) * (1f + self.attackDamage * 0.008f + self.level * 0.09f) * (1f + 0.34f * nearbyAllies);
            float enemyPower = (enemy.hp * 0.8f + enemy.maxHp * 0.2f + enemy.shieldHp) * (1f + enemy.attackDamage * 0.008f + enemy.level * 0.09f) * (1f + 0.34f * Mathf.Max(0, nearbyEnemies - 1));
            return Mathf.Clamp(selfPower / Mathf.Max(1f, enemyPower), 0.35f, 1.90f);
        }

        private static void EmitDecentralizedPings(
            TeamPerceptionView view, BotMemory memory, BotTeamCommBus comms, HeroSnap self, Vector2 selfPos,
            string homeLane, float hpPct, float manaPct, BotTowerView threatenedStruct, Vector2 towerThreatPos)
        {
            if (comms == null) return;
            float now = view.MatchTime;

            if (hpPct < 0.30f || (self.resourceKind == HeroResourceKind.Mana && self.maxMana > 0f && manaPct < 0.12f))
            {
                comms.TryEmitPing(self.id, hpPct < 0.25f ? BotPingKind.Retreating : BotPingKind.PreparingRecall,
                    selfPos, now, homeLane, 0, 1f);
            }
            if (threatenedStruct != null)
            {
                comms.TryEmitPing(self.id, BotPingKind.DefendTower, towerThreatPos, now, threatenedStruct.laneId, threatenedStruct.id, 1f);
            }
            for (int i = 0; i < view.Objectives.Count; i++)
            {
                BotObjectiveView mo = view.Objectives[i];
                if (mo.phase == MajorObjectivePhase.Capturing || (mo.phase == MajorObjectivePhase.Alive && Vector2.Distance(selfPos, new Vector2(mo.x, mo.y)) < 26f))
                {
                    comms.TryEmitPing(self.id, BotPingKind.ContestObjective, new Vector2(mo.x, mo.y), now, "Mid", 0, 0.95f);
                }
            }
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
            for (int i = 0; i < view.VisibleEnemies.Count; i++)
            {
                HeroSnap e = view.VisibleEnemies[i];
                Vector2 ePos = new Vector2(e.x, e.y);
                if (Vector2.Distance(selfPos, ePos) <= 18f && IsEnemyOverextended(view, ePos))
                {
                    comms.TryEmitPing(self.id, BotPingKind.RequestGank, ePos, now, homeLane, e.id, 0.9f);
                    break;
                }
            }
        }

        public static void BuildStrategicFeatures(
            TeamPerceptionView view, HeroSnap self, Vector2 selfPos, Vector2 homeLanePoint,
            int nearbyAllies, int nearbyEnemies, HeroSnap nearestEnemy, BotTowerView threatenedStruct,
            BotPolicyParams p, float[] out48,
            BotRole role = BotRole.TopSolo, bool meaningfulShopReady = false, float maxPingConf = 0f,
            BotMacroGoalKind currentGoal = BotMacroGoalKind.Farm, float commitAge = 0f, LaneTuning tuning = null)
        {
            out48[0] = self.maxHp > 0f ? (self.hp / self.maxHp) * 2f - 1f : 0f;
            out48[1] = (self.resourceKind == HeroResourceKind.Mana && self.maxMana > 0f) ? (self.mana / self.maxMana) * 2f - 1f : 0.5f;
            out48[2] = Mathf.Clamp01(self.level / 22f) * 2f - 1f;
            out48[3] = Mathf.Clamp01(self.gold / 3000f) * 2f - 1f;
            out48[4] = Mathf.Clamp01(view.MatchTime / 2400f) * 2f - 1f;
            out48[5] = Mathf.Clamp01(nearbyAllies / 3f);
            out48[6] = Mathf.Clamp01(nearbyEnemies / 3f);
            out48[7] = nearestEnemy != null ? (EstimatePowerRatio(self, nearestEnemy, nearbyAllies, nearbyEnemies) - 1f) : 0f;
            int enemyMins = 0, allyMins = 0;
            for (int i = 0; i < view.VisibleEnemyMinions.Count; i++)
            {
                if ((new Vector2(view.VisibleEnemyMinions[i].x, view.VisibleEnemyMinions[i].y) - selfPos).sqrMagnitude <= 196f) enemyMins++;
            }
            for (int i = 0; i < view.AlliedMinions.Count; i++)
            {
                if ((new Vector2(view.AlliedMinions[i].x, view.AlliedMinions[i].y) - selfPos).sqrMagnitude <= 196f) allyMins++;
            }
            out48[8] = Mathf.Clamp01(enemyMins / 8f);
            out48[9] = Mathf.Clamp01(allyMins / 8f);
            out48[10] = Mathf.Clamp01(Vector2.Distance(selfPos, homeLanePoint) / 80f);
            float objUrg = 0f;
            float nearestObjDist = 200f;
            for (int i = 0; i < view.Objectives.Count; i++)
            {
                BotObjectiveView mo = view.Objectives[i];
                if (mo.phase == MajorObjectivePhase.Capturing) objUrg = 1f;
                else if (mo.phase == MajorObjectivePhase.Alive && objUrg < 0.5f) objUrg = 0.5f;
                float od = Vector2.Distance(selfPos, new Vector2(mo.x, mo.y));
                if ((mo.phase == MajorObjectivePhase.Alive || mo.phase == MajorObjectivePhase.Capturing) && od < nearestObjDist)
                {
                    nearestObjDist = od;
                }
            }
            out48[11] = objUrg;
            out48[12] = threatenedStruct != null ? (threatenedStruct.structureKind == LaneStructureKind.Core ? 1f : 0.6f) : 0f;
            out48[13] = view.JungleUnlocked ? 1f : -1f;

            if (out48.Length >= BotLearnedValueModel.V2StratIn)
            {
                // [14..19] Role 1-hot
                out48[14] = role == BotRole.TopSolo ? 1f : 0f;
                out48[15] = role == BotRole.MidSolo ? 1f : 0f;
                out48[16] = role == BotRole.BotCarry ? 1f : 0f;
                out48[17] = role == BotRole.Support ? 1f : 0f;
                out48[18] = role == BotRole.SafeJungle ? 1f : 0f;
                out48[19] = role == BotRole.AdvancedJungle ? 1f : 0f;

                // [20..25] Hero kit & personal economy (strictly FoW/self)
                bool isRanged = self.heroId == LaneHeroId.Miravel ||
                                self.heroId == LaneHeroId.LaserShooter ||
                                self.heroId == LaneHeroId.BombPlanter;
                out48[20] = isRanged ? 1f : -1f;
                out48[21] = self.resourceKind == HeroResourceKind.None ? 1f : -1f;
                out48[22] = (self.rankR > 0 && self.cdR <= 0.1f) ? 1f : -1f;
                float expGold = Mathf.Max(500f, 350f + Mathf.Max(0f, view.MatchTime) * 4.2f);
                float totalG = self.totalGoldEarned > 0 ? self.totalGoldEarned : self.gold;
                out48[23] = Mathf.Clamp((totalG / expGold) - 1f, -1f, 1.5f);
                out48[24] = meaningfulShopReady ? 1f : -1f;

                int aliveAllies = 0;
                for (int i = 0; i < view.Allies.Count; i++)
                {
                    if (view.Allies[i].phase != LanePhase.Dead) aliveAllies++;
                }
                out48[25] = view.Allies.Count > 0 ? ((float)aliveAllies / view.Allies.Count) * 2f - 1f : 0f;

                // [26..31] Macro structure, Stage 3 plating/blessings & comms state
                int allyTowers = 0, enemyTowers = 0;
                bool coreOrRaxExp = false;
                for (int i = 0; i < view.Towers.Count; i++)
                {
                    BotTowerView tw = view.Towers[i];
                    if (!tw.alive) continue;
                    if (tw.team == view.Team) allyTowers++;
                    else
                    {
                        enemyTowers++;
                        if (!tw.invulnerable && (tw.structureKind == LaneStructureKind.Core || tw.structureKind == LaneStructureKind.Barracks))
                        {
                            coreOrRaxExp = true;
                        }
                    }
                }
                out48[26] = Mathf.Clamp((allyTowers - enemyTowers) / 11f, -1f, 1f);
                out48[27] = coreOrRaxExp ? 1f : -1f;
                float ownBl = view.OwnProsperityBlessingCount + (view.OwnSiegeBuffTimer > 0f ? 1f : 0f);
                float enemyBl = view.EnemyProsperityBlessingCount + (view.EnemySiegeBuffTimer > 0f ? 1f : 0f);
                out48[28] = Mathf.Clamp((ownBl - enemyBl) / 4f, -1f, 1f);
                out48[29] = Mathf.Clamp01(1f - nearestObjDist / 160f) * 2f - 1f;
                out48[30] = (view.IsStandardMode && view.MatchTime < 840f) ? 1f : -1f;
                out48[31] = Mathf.Clamp01(maxPingConf) * 2f - 1f;
            }

            if (out48.Length >= BotLearnedValueModel.StratIn)
            {
                // [32..37] Hero identity 1-hot (strictly own hero id)
                out48[32] = self.heroId == LaneHeroId.Ogre ? 1f : 0f;
                out48[33] = self.heroId == LaneHeroId.Miravel ? 1f : 0f;
                out48[34] = self.heroId == LaneHeroId.Swordsman ? 1f : 0f;
                out48[35] = self.heroId == LaneHeroId.LaserShooter ? 1f : 0f;
                out48[36] = self.heroId == LaneHeroId.AllPassive ? 1f : 0f;
                out48[37] = self.heroId == LaneHeroId.BombPlanter ? 1f : 0f;

                // [38..47] Own defensive, goal commitment, combat stats & basic ability readiness (100% FoW-safe)
                out48[38] = Mathf.Clamp01(self.deaths / 10f) * 2f - 1f;
                out48[39] = Mathf.Clamp01(view.VisibleEnemies.Count / Math.Max(1f, view.Allies.Count)) * 2f - 1f;
                out48[40] = (MapGoalToBucket(currentGoal) / 5f) * 2f - 1f;
                out48[41] = Mathf.Clamp01(commitAge / 15f) * 2f - 1f;
                out48[42] = Mathf.Clamp01(self.armor / 180f) * 2f - 1f;
                out48[43] = Mathf.Clamp01(self.attackDamage / 250f) * 2f - 1f;
                out48[44] = (self.rankQ > 0 && self.cdQ <= 0.1f) ? 1f : -1f;
                out48[45] = (self.rankW > 0 && self.cdW <= 0.1f) ? 1f : -1f;
                out48[46] = (self.rankE > 0 && self.cdE <= 0.1f) ? 1f : -1f;
                out48[47] = self.maxHp > 0f ? Mathf.Clamp01(self.shieldHp / (self.maxHp * 0.35f)) * 2f - 1f : -1f;
            }
            if (out48.Length >= BotLearnedValueModel.V4StratIn)
            {
                LaneAiDescriptors.FillDescriptorFeatures16(self, view, tuning, out48, BotLearnedValueModel.StratIn);
            }
        }

        public static int MapGoalToBucket(BotMacroGoalKind kind)
        {
            switch (kind)
            {
                case BotMacroGoalKind.Farm:
                case BotMacroGoalKind.Freeze:
                case BotMacroGoalKind.SlowPush:
                    return 0;
                case BotMacroGoalKind.Trade:
                case BotMacroGoalKind.Gank:
                case BotMacroGoalKind.Countergank:
                case BotMacroGoalKind.Roam:
                case BotMacroGoalKind.Invade:
                    return 1;
                case BotMacroGoalKind.Push:
                case BotMacroGoalKind.Siege:
                    return 2;
                case BotMacroGoalKind.Defend:
                case BotMacroGoalKind.ProtectAlly:
                case BotMacroGoalKind.Regroup:
                    return 3;
                case BotMacroGoalKind.ContestObjective:
                    return 4;
                default:
                    return 5;
            }
        }

        private static void RecordMacroTrajectorySample(
            BotTrajectorySink sink, LaneMatch match, TeamPerceptionView view, HeroSnap self, BotRole role,
            float[] stratFeatures14, float[] baseScores6, byte validMask, int chosenBucket, float chosenLogProb,
            bool sampledByPolicy, int baseBestBucket, bool isCommittedHold = false)
        {
            if (sink == null || (!sink.TrackBothTeams && sink.TrackedTeam != view.Team)) return;

            int allyKills = 0, allyDeaths = 0, allyGold = 0, allyTotalGold = 0, allyAlive = 0, allyLevels = 0;
            for (int i = 0; i < view.Allies.Count; i++)
            {
                HeroSnap a = view.Allies[i];
                allyKills += a.kills;
                allyDeaths += a.deaths;
                allyGold += a.gold;
                allyTotalGold += a.totalGoldEarned > 0 ? a.totalGoldEarned : a.gold;
                allyLevels += a.level;
                if (a.phase != LanePhase.Dead) allyAlive++;
            }

            int allyTowers = 0, enemyTowers = 0;
            for (int i = 0; i < view.Towers.Count; i++)
            {
                BotTowerView tw = view.Towers[i];
                if (!tw.alive) continue;
                if (tw.team == view.Team) allyTowers++;
                else enemyTowers++;
            }

            int teamObjs = view.Team == LaneTeam.Blue
                ? (match != null ? match.BlueProsperityCaptures + match.BlueSiegeCaptures : 0)
                : (match != null ? match.RedProsperityCaptures + match.RedSiegeCaptures : 0);

            int featLen = Math.Min(stratFeatures14.Length, BotLearnedValueModel.V4StratIn);
            var f14Copy = new float[featLen];
            Array.Copy(stratFeatures14, f14Copy, featLen);

            var baseCopy = new float[BotLearnedValueModel.StratOut];
            if (baseScores6 != null)
            {
                Array.Copy(baseScores6, baseCopy, Math.Min(baseScores6.Length, BotLearnedValueModel.StratOut));
            }

            var ctx6 = new float[6];
            ctx6[0] = Mathf.Clamp((allyTotalGold - 3000f) / 12000f, -1f, 2f);
            ctx6[1] = Mathf.Clamp((allyKills - view.Allies.Count * 2f) / 20f, -1f, 2f);
            ctx6[2] = (allyTowers - enemyTowers) / 11f;
            ctx6[3] = Mathf.Clamp01(teamObjs / 4f);
            ctx6[4] = Mathf.Clamp01(allyAlive / 6f);
            ctx6[5] = Mathf.Clamp01(view.MatchTime / 2700f);

            var ctx12 = new float[12];
            for (int i = 0; i < 6; i++) ctx12[i] = ctx6[i];
            int selfTotalG = self.totalGoldEarned > 0 ? self.totalGoldEarned : self.gold;
            float selfStructDmgTrue = self.telemetry.TotalStructureDamage;
            ctx12[6] = Mathf.Clamp01(allyLevels / Mathf.Max(1f, view.Allies.Count * 22f));
            ctx12[7] = Mathf.Clamp((selfTotalG - 500f) / 10000f, -0.5f, 2f);
            ctx12[8] = Mathf.Clamp01(self.creepScore / 200f);
            ctx12[9] = Mathf.Clamp01(self.damageDealtToHeroes / 25000f);
            ctx12[10] = Mathf.Clamp01(selfStructDmgTrue / 12000f);
            ctx12[11] = Mathf.Clamp((view.OwnProsperityBlessingCount - view.EnemyProsperityBlessingCount) / 3f, -1f, 1f);

            int enemyKills = 0, enemyTotalGold = 0, enemyObjectives = 0;
            float enemyTotalXp = 0f;
            BotPotentialStateSnapshot potState = default;
            if (match != null)
            {
                potState = match.ComputePotentialState(view.Team);
                LaneTeam enemyTeam = view.Team == LaneTeam.Blue ? LaneTeam.Red : LaneTeam.Blue;
                match.FillTeamTelemetryTotals(enemyTeam, out enemyKills, out _, out enemyTotalGold, out enemyTotalXp, out enemyObjectives);
            }

            sink.MacroSamples.Add(new BotMacroDecisionSample
            {
                matchTime = view.MatchTime,
                actorHeroId = self.id,
                heroId = (int)self.heroId,
                team = view.Team,
                role = role,
                features14 = f14Copy,
                teamCtx6 = ctx6,
                teamCtx12 = ctx12,
                baseBucketScores6 = baseCopy,
                validBucketMask = validMask,
                chosenBucket = chosenBucket,
                chosenLogProb = chosenLogProb,
                sampledByPolicy = sampledByPolicy,
                isCommittedHold = isCommittedHold,
                baseBestBucket = baseBestBucket,
                teamGold = allyGold,
                teamTotalGold = allyTotalGold,
                selfTotalGold = selfTotalG,
                selfCs = self.creepScore,
                selfHeroDmg = self.damageDealtToHeroes,
                selfStructDmg = selfStructDmgTrue,
                teamKills = allyKills,
                ownDeaths = self.deaths,
                enemyTowersAlive = enemyTowers,
                allyTowersAlive = allyTowers,
                teamObjectives = teamObjs,
                selfXp = self.totalXpEarned,
                potentialState = potState,
                selfKills = self.kills,
                selfAssists = self.assists,
                selfHealingEff = self.telemetry.healingEffective,
                selfShieldAbsorbed = self.telemetry.shieldAbsorbedEffective,
                selfDamageMitigated = self.telemetry.damageMitigated,
                selfCcSeconds = self.telemetry.ccSecondsApplied,
                selfWardsAction = self.telemetry.wardsPlaced + self.telemetry.wardsDestroyed,
                selfHeroDmgEff = self.telemetry.heroDamageEffective,
                selfMonsterDmgEff = self.telemetry.monsterDamageEffective,
                selfMinionDmgEff = self.telemetry.minionDamageEffective,
                teamDeaths = allyDeaths,
                enemyKills = enemyKills,
                enemyTotalGold = enemyTotalGold,
                enemyTotalXp = enemyTotalXp,
                enemyObjectives = enemyObjectives,
                scenarioId = sink.ScenarioId,
                encounterIndex = sink.EncounterIndex,
                encounterScore = sink.EncounterScore,
            });
        }

        private static float GetLearnedDeltaForGoal(BotMacroGoalKind kind, float[] d6)
        {
            switch (kind)
            {
                case BotMacroGoalKind.Farm:
                case BotMacroGoalKind.Freeze:
                case BotMacroGoalKind.SlowPush:
                    return d6[0];
                case BotMacroGoalKind.Trade:
                case BotMacroGoalKind.Gank:
                case BotMacroGoalKind.Countergank:
                case BotMacroGoalKind.Roam:
                case BotMacroGoalKind.Invade:
                    return d6[1];
                case BotMacroGoalKind.Push:
                case BotMacroGoalKind.Siege:
                    return d6[2];
                case BotMacroGoalKind.Defend:
                case BotMacroGoalKind.ProtectAlly:
                case BotMacroGoalKind.Regroup:
                    return d6[3];
                case BotMacroGoalKind.ContestObjective:
                    return d6[4];
                case BotMacroGoalKind.Recall:
                case BotMacroGoalKind.Retreat:
                case BotMacroGoalKind.Shop:
                    return d6[5];
                default:
                    return 0f;
            }
        }
    }
}
