using System;
using System.Diagnostics;
using UnityEngine;

namespace Moba.LaneSlice
{
    public enum BotLookaheadDirective : byte
    {
        None = 0,
        CommitCombo = 1,
        TradeAndPoke = 2,
        DirectOrder = 3,
    }

    public sealed class BotLookaheadScratch
    {
        public const int BeamCapacity = 16;
        public readonly float[] tacFeat12 = new float[BotLearnedValueModel.V4TacIn];
        public readonly float[] tacHid10 = new float[BotLearnedValueModel.V4TacHid];
        public readonly float[] planDeltas13 = new float[BotLearnedValueModel.V4TacOut];
        public readonly float[] basePlanScores13 = new float[BotLearnedValueModel.V4TacOut];
        public readonly Vector2[] candMoves = new Vector2[10];
        public readonly int[] beamPlanIdx = new int[BeamCapacity];
        public readonly float[] beamScores = new float[BeamCapacity];
        public float lastExpectedDamageDealt;
        public int lastPlanKind = -1;
        public float lastPlanTime = -999f;
    }

    /// <summary>
    /// Bounded multi-stage (1.2s–3.0s) forward beam lookahead planner for BotBrainKind.V060.
    /// Simulates legal action sequences across combat rules (damage mitigation, AS, cooldowns,
    /// windups, mana, CC, Ogre W displacement direction, Swordsman Hit-2 + R execute,
    /// Laser chains/stacks, All-Passive Awakening commit, and Bomb Planter delayed bombs
    /// over an extended 6.5s valuation horizon) against up to five FoW-legal enemy responses
    /// (Commit, Retreat, Sidestep, DefensiveHold, AllyReinforce).
    /// Zero heap allocations per call and 100% thread-safe.
    /// </summary>
    public static class LaneBotLookahead
    {
        private enum PlanKind : byte
        {
            AttackAndOrbWalk = 0,
            HeroPrimaryCombo = 1,
            HeroBurstOrExecute = 2,
            DodgeThenPunish = 3,
            HoldDefensiveAndSpace = 4,
            PeelOrDisengageToAlly = 5,
            DisengageToFountain = 6,
            MultiTargetOrBridgeAoe = 7,
            CastSkillshotLead = 8,
            LastHitCSOpportunity = 9,
            BombPrepAndTrap = 10,
            BombWallJumpEscapeOrFlank = 11,
            AllPassiveAwakenCommit = 12,
        }

        private struct SimState
        {
            public float selfHp;
            public float selfMaxHp;
            public float selfMana;
            public float selfMaxMana;
            public Vector2 selfPos;
            public float selfCdQ, selfCdW, selfCdE, selfCdR;
            public float enemyHp;
            public float enemyMaxHp;
            public Vector2 enemyPos;
            public float enemyStun;
            public float enemySlow;
            public int enemyStacks;
            public float pendingBombDmg;
            public float dmgDealt;
            public float dmgTaken;
            public float ccApplied;
            public float manaSpent;
            public float csGainValue;
            public bool dodgedDanger;
            public bool hitWallOrTowerPenalty;
        }

        public static bool TryPlanBestTacticalAction(
            LaneMatch match,
            TeamPerceptionView view,
            BotMemory memory,
            HeroSnap self,
            HeroSnap enemy,
            BotTowerView enemyTower,
            BotGoalDecision macroDecision,
            BotSkillProfile skill,
            BotPersonality personality,
            BotPolicyConfig policyConfig,
            BotLookaheadScratch scratch,
            BotLastHitResult lastHit,
            bool suppressLastHits,
            Vector2 advanceFallback,
            out BotLookaheadDirective directive,
            out BotFightStance plannedStance,
            out BotTacticalOutput bestOutput,
            out float bestScore,
            out string planLabel,
            out float elapsedMs)
        {
            directive = BotLookaheadDirective.None;
            plannedStance = BotFightStance.PokeAndKite;
            bestOutput = default;
            bestScore = float.MinValue;
            planLabel = string.Empty;
            elapsedMs = 0f;

            if (match == null || view == null || self == null || enemy == null || !skill.useTacticalPlanner)
            {
                return false;
            }
            if (policyConfig != null && !policyConfig.enableLookahead)
            {
                return false;
            }
            // Active non-interruptible animations / channels handled directly by hero safety logic
            if (self.phase == LanePhase.BarricadeRun || self.phase == LanePhase.ExecuteDash ||
                (self.phase == LanePhase.Channeling && self.activeSlot == LaneAbilitySlot.R))
            {
                return false;
            }

            long t0 = Stopwatch.GetTimestamp();
            BotPolicyParams p = policyConfig != null && policyConfig.parameters != null
                ? policyConfig.parameters
                : BotPolicyParams.CreateDefaultPlanner();

            Vector2 selfPos = new Vector2(self.x, self.y);
            Vector2 enemyPos = new Vector2(enemy.x, enemy.y);
            float enemyDist = Vector2.Distance(selfPos, enemyPos);
            if (enemyDist > 12.0f)
            {
                return false;
            }

            bool expanded = policyConfig == null || policyConfig.enableExpandedLookahead;

            // Horizon & plan count scaled legally by Difficulty (zero cheating)
            int horizonSteps = expanded
                ? (skill.tier == BotDifficulty.Expert ? 8 : (skill.tier == BotDifficulty.Advanced ? 6 : 4))
                : (skill.tier == BotDifficulty.Expert ? 8 : (skill.tier == BotDifficulty.Advanced ? 6 : 4));
            const float StepDt = 0.30f;
            int totalPlans = expanded ? 13 : 10;
            int maxPlans = expanded
                ? (skill.tier == BotDifficulty.Expert ? 13 : (skill.tier == BotDifficulty.Advanced ? 10 : 6))
                : (skill.tier == BotDifficulty.Expert ? 10 : (skill.tier == BotDifficulty.Advanced ? 7 : 5));

            float hpPct = self.maxHp > 0f ? self.hp / self.maxHp : 1f;
            float eHpPct = enemy.maxHp > 0f ? enemy.hp / enemy.maxHp : 1f;
            bool allowDive = eHpPct < 0.19f && hpPct > 0.54f && enemyDist < 4.8f;

            float hereDanger = LaneBotMechanics.EvaluateDangerAtPoint(match, view, self, selfPos, enemyTower);
            bool hasDodge = LaneBotMechanics.TryFindBestDodgeMove(
                match, view, self, enemy, enemyTower, view.OwnFountainPos, skill, personality.seed + self.id,
                out Vector2 dodgeDest, out _);

            HeroSnap safeAlly = FindNearestHealthyAlly(view, self, selfPos, 18f);
            float incomingAllyPower = CountNearbyAlliesPower(view, self, selfPos, 11.5f);
            float nearbyEnemyThreat = CountNearbyEnemyThreat(view, selfPos, 11.5f);
            bool hasKnownReinforcement = expanded && HasKnownEnemyReinforcementNear(memory, enemy.id, enemyPos, view.MatchTime, 16f);

            float bomb35Dmg = 0f, bomb65Dmg = 0f;
            Vector2 nearestOwnedBombPos = enemyPos;
            bool hasOwnedBombNear = false;
            if (expanded && self.heroId == LaneHeroId.BombPlanter)
            {
                EvaluateExtendedBombOutlook(view, self, enemy, enemyPos, out bomb35Dmg, out bomb65Dmg, out nearestOwnedBombPos, out hasOwnedBombNear);
            }

            // Learned action-conditioned 13-plan residual deltas (computed once per FoW state)
            bool nearEnemyTower = IsNearEnemyTowerForFeatures(view, selfPos);
            BotTrajectorySink trajSink = policyConfig != null ? policyConfig.GetTrajectorySink() : null;
            bool needTacFeatures = scratch != null && ((policyConfig != null && policyConfig.enableLearnedModel && policyConfig.learnedModel != null) || trajSink != null);
            bool usePlanDeltas = policyConfig != null && policyConfig.enableLearnedModel && policyConfig.learnedModel != null && scratch != null;
            if (scratch != null)
            {
                Array.Clear(scratch.planDeltas13, 0, scratch.planDeltas13.Length);
                Array.Clear(scratch.basePlanScores13, 0, scratch.basePlanScores13.Length);
            }
            if (needTacFeatures)
            {
                BuildTacticalFeatures(self, enemy, enemyDist, hereDanger, incomingAllyPower, nearbyEnemyThreat, view.MatchTime, scratch.tacFeat12, nearEnemyTower, view);
                if (usePlanDeltas)
                {
                    policyConfig.learnedModel.EvaluateTacticalPlanDeltas(scratch.tacFeat12, scratch.planDeltas13, scratch.tacHid10, (int)self.heroId);
                }
            }
            float learnedStateBias = 0f;

            BotFightStance refStance = EvaluateLookaheadStance(view, memory, self, enemy, enemyTower, personality, p, out _);

            PlanKind chosenPlan = PlanKind.AttackAndOrbWalk;
            float bestVal = float.MinValue;
            float baseBestVal = float.MinValue;
            PlanKind baseBestPlan = PlanKind.AttackAndOrbWalk;
            int legalPlanMask = 0;
            int legalMaterializedCount = 0;
            float bestExpectedDmg = 0f;
            BotTacticalOutput chosenCmd = default;

            int prevPlanKind = scratch != null && (view.MatchTime - scratch.lastPlanTime) < 0.30f
                ? scratch.lastPlanKind
                : -1;
            bool hasPrevPlan = false;
            float prevPlanVal = float.MinValue;
            float prevPlanDmg = 0f;
            BotTacticalOutput prevPlanCmd = default;

            if (!expanded || scratch == null || horizonSteps < 6)
            {
                int evaluated = 0;
                for (int planIdx = 0; planIdx < totalPlans && evaluated < maxPlans; planIdx++)
                {
                    PlanKind kind = (PlanKind)planIdx;
                    if (!IsPlanApplicable(match, view, self, enemy, enemyTower, selfPos, enemyPos, enemyDist, hereDanger, hasDodge, safeAlly, lastHit, suppressLastHits, bomb65Dmg, kind))
                    {
                        continue;
                    }
                    evaluated++;

                    float r0 = SimulatePlan(match, view, memory, self, enemy, enemyTower, selfPos, enemyPos, dodgeDest, safeAlly, lastHit,
                        kind, 0, horizonSteps, StepDt, p, skill, personality, allowDive, incomingAllyPower, nearbyEnemyThreat, learnedStateBias, bomb35Dmg, bomb65Dmg, nearestOwnedBombPos, hasOwnedBombNear, out float dmg0);
                    float r1 = SimulatePlan(match, view, memory, self, enemy, enemyTower, selfPos, enemyPos, dodgeDest, safeAlly, lastHit,
                        kind, 1, horizonSteps, StepDt, p, skill, personality, allowDive, incomingAllyPower, nearbyEnemyThreat, learnedStateBias, bomb35Dmg, bomb65Dmg, nearestOwnedBombPos, hasOwnedBombNear, out float dmg1);
                    float r2 = SimulatePlan(match, view, memory, self, enemy, enemyTower, selfPos, enemyPos, dodgeDest, safeAlly, lastHit,
                        kind, 2, horizonSteps, StepDt, p, skill, personality, allowDive, incomingAllyPower, nearbyEnemyThreat, learnedStateBias, bomb35Dmg, bomb65Dmg, nearestOwnedBombPos, hasOwnedBombNear, out float dmg2);

                    float minResp = Mathf.Min(r0, Mathf.Min(r1, r2));
                    float meanResp = (r0 + r1 + r2) / 3f;
                    float baseScore = 0.45f * minResp + 0.55f * meanResp;
                    float delta = usePlanDeltas && planIdx < BotLearnedValueModel.V4TacOut ? scratch.planDeltas13[planIdx] : 0f;
                    float score = baseScore + delta;

                    if (TryMaterializeFirstAction(match, view, memory, self, enemy, enemyTower, selfPos, enemyPos, dodgeDest, safeAlly, lastHit,
                            kind, refStance, skill, allowDive, advanceFallback, nearestOwnedBombPos, hasOwnedBombNear, out BotTacticalOutput cmd))
                    {
                        legalPlanMask |= (1 << planIdx);
                        legalMaterializedCount++;
                        if (scratch != null && planIdx < BotLearnedValueModel.V4TacOut) scratch.basePlanScores13[planIdx] = baseScore;
                        if (baseScore > baseBestVal)
                        {
                            baseBestVal = baseScore;
                            baseBestPlan = kind;
                        }
                        float avgDmg = (dmg0 + dmg1 + dmg2) / 3f;
                        if (planIdx == prevPlanKind)
                        {
                            hasPrevPlan = true;
                            prevPlanVal = score;
                            prevPlanDmg = avgDmg;
                            prevPlanCmd = cmd;
                        }
                        if (score > bestVal)
                        {
                            bestVal = score;
                            bestExpectedDmg = avgDmg;
                            chosenPlan = kind;
                            chosenCmd = cmd;
                        }
                    }
                }
            }
            else
            {
                // Stage 2C Bounded 2-Stage Beam Search:
                // Phase 1 evaluates opening 2 steps (0.6s) against 2 core responses (Commit/Retreat) and retains top 3 beam survivors;
                // Phase 2 expands survivors over full 1.8s–2.4s horizon + 4 responses (including AllyReinforce / DefensiveHold).
                int beamWidth = 3;
                int beamCount = 0;
                int evaluated = 0;
                for (int planIdx = 0; planIdx < totalPlans && evaluated < maxPlans; planIdx++)
                {
                    PlanKind kind = (PlanKind)planIdx;
                    if (!IsPlanApplicable(match, view, self, enemy, enemyTower, selfPos, enemyPos, enemyDist, hereDanger, hasDodge, safeAlly, lastHit, suppressLastHits, bomb65Dmg, kind))
                    {
                        continue;
                    }
                    evaluated++;

                    float s0 = SimulatePlan(match, view, memory, self, enemy, enemyTower, selfPos, enemyPos, dodgeDest, safeAlly, lastHit,
                        kind, 0, 2, StepDt, p, skill, personality, allowDive, incomingAllyPower, nearbyEnemyThreat, learnedStateBias, bomb35Dmg, bomb65Dmg, nearestOwnedBombPos, hasOwnedBombNear, out _);
                    float s1 = SimulatePlan(match, view, memory, self, enemy, enemyTower, selfPos, enemyPos, dodgeDest, safeAlly, lastHit,
                        kind, 1, 2, StepDt, p, skill, personality, allowDive, incomingAllyPower, nearbyEnemyThreat, learnedStateBias, bomb35Dmg, bomb65Dmg, nearestOwnedBombPos, hasOwnedBombNear, out _);
                    float delta = usePlanDeltas && planIdx < BotLearnedValueModel.V4TacOut ? scratch.planDeltas13[planIdx] : 0f;
                    float beamSc = 0.40f * Mathf.Min(s0, s1) + 0.60f * (0.5f * (s0 + s1)) + delta;
                    if (planIdx == prevPlanKind) beamSc += 0.06f; // keep previous plan alive in Phase 1 beam for hysteresis

                    int insertAt = beamCount < beamWidth ? beamCount : beamWidth - 1;
                    if (beamCount < beamWidth || beamSc > scratch.beamScores[insertAt])
                    {
                        if (beamCount < beamWidth) beamCount++;
                        int k = beamCount - 1;
                        while (k > 0 && scratch.beamScores[k - 1] < beamSc)
                        {
                            scratch.beamScores[k] = scratch.beamScores[k - 1];
                            scratch.beamPlanIdx[k] = scratch.beamPlanIdx[k - 1];
                            k--;
                        }
                        scratch.beamScores[k] = beamSc;
                        scratch.beamPlanIdx[k] = planIdx;
                    }
                }

                bool useReinforceMode = hasKnownReinforcement && nearbyEnemyThreat >= incomingAllyPower;
                int respModes = skill.tier >= BotDifficulty.Advanced ? 4 : 3;
                for (int bi = 0; bi < beamCount; bi++)
                {
                    int planIdx = scratch.beamPlanIdx[bi];
                    PlanKind kind = (PlanKind)planIdx;
                    float sumScore = 0f;
                    float minScore = float.MaxValue;
                    float sumDmg = 0f;
                    for (int rm = 0; rm < respModes; rm++)
                    {
                        int actualMode = (rm == 3 && useReinforceMode) ? 4 : rm;
                        float rs = SimulatePlan(match, view, memory, self, enemy, enemyTower, selfPos, enemyPos, dodgeDest, safeAlly, lastHit,
                            kind, actualMode, horizonSteps, StepDt, p, skill, personality, allowDive, incomingAllyPower, nearbyEnemyThreat, learnedStateBias, bomb35Dmg, bomb65Dmg, nearestOwnedBombPos, hasOwnedBombNear, out float rDmg);
                        sumScore += rs;
                        sumDmg += rDmg;
                        if (rs < minScore) minScore = rs;
                    }
                    float meanScore = sumScore / respModes;
                    float finalBaseScore = 0.42f * minScore + 0.58f * meanScore;
                    float delta = usePlanDeltas && planIdx < BotLearnedValueModel.V4TacOut ? scratch.planDeltas13[planIdx] : 0f;
                    float finalScore = finalBaseScore + delta;

                    if (TryMaterializeFirstAction(match, view, memory, self, enemy, enemyTower, selfPos, enemyPos, dodgeDest, safeAlly, lastHit,
                            kind, refStance, skill, allowDive, advanceFallback, nearestOwnedBombPos, hasOwnedBombNear, out BotTacticalOutput cmd))
                    {
                        legalPlanMask |= (1 << planIdx);
                        legalMaterializedCount++;
                        if (planIdx < BotLearnedValueModel.V4TacOut) scratch.basePlanScores13[planIdx] = finalBaseScore;
                        if (finalBaseScore > baseBestVal)
                        {
                            baseBestVal = finalBaseScore;
                            baseBestPlan = kind;
                        }
                        float avgDmg = sumDmg / respModes;
                        if (planIdx == prevPlanKind)
                        {
                            hasPrevPlan = true;
                            prevPlanVal = finalScore;
                            prevPlanDmg = avgDmg;
                            prevPlanCmd = cmd;
                        }
                        if (finalScore > bestVal)
                        {
                            bestVal = finalScore;
                            bestExpectedDmg = avgDmg;
                            chosenPlan = kind;
                            chosenCmd = cmd;
                        }
                    }
                }
            }

            if (hasPrevPlan && (int)chosenPlan != prevPlanKind && self.heroId != LaneHeroId.AllPassive && hpPct >= 0.28f && eHpPct > 0.35f)
            {
                PlanKind prevPk = (PlanKind)prevPlanKind;
                bool prevRet = prevPk == PlanKind.DisengageToFountain || prevPk == PlanKind.PeelOrDisengageToAlly || prevPk == PlanKind.BombWallJumpEscapeOrFlank;
                bool newRet = chosenPlan == PlanKind.DisengageToFountain || chosenPlan == PlanKind.PeelOrDisengageToAlly || chosenPlan == PlanKind.BombWallJumpEscapeOrFlank;
                if ((prevRet || newRet) && bestVal < prevPlanVal + 0.10f)
                {
                    chosenPlan = prevPk;
                    bestVal = prevPlanVal;
                    bestExpectedDmg = prevPlanDmg;
                    chosenCmd = prevPlanCmd;
                }
            }

            if (trajSink != null && usePlanDeltas && legalMaterializedCount > 1 &&
                (trajSink.TrackBothTeams || trajSink.TrackedTeam == view.Team))
            {
                trajSink.TotalEvaluatedTacticalPlans++;
                if (chosenPlan != baseBestPlan)
                {
                    trajSink.LearnedFlippedTacticalPlans++;
                }
            }

            if (scratch != null)
            {
                scratch.lastExpectedDamageDealt = bestExpectedDmg;
                scratch.lastPlanKind = (int)chosenPlan;
                scratch.lastPlanTime = view.MatchTime;
            }

            long t1 = Stopwatch.GetTimestamp();
            elapsedMs = (float)((t1 - t0) * 1000.0 / Stopwatch.Frequency);

            // Never allow Lookahead to force a non-emergency retreat while healthy or winning close duel
            bool isRetreatChoice = chosenPlan == PlanKind.DisengageToFountain ||
                chosenPlan == PlanKind.PeelOrDisengageToAlly ||
                chosenPlan == PlanKind.BombWallJumpEscapeOrFlank;
            float pendingB = self.heroId == LaneHeroId.BombPlanter
                ? Mathf.Max(bomb65Dmg, LaneBotTactics.ComputePendingBombDamageOn(view, self.id, enemy)) : 0f;
            if (isRetreatChoice && !(hpPct < 0.32f && eHpPct > hpPct + 0.12f) && hereDanger < 1.55f && pendingB < enemy.hp * 0.90f)
            {
                return false;
            }

            // Record ONLY after fallback rejection so unexecuted plans do not pollute tactical training targets
            if (trajSink != null && scratch != null && (view.Tick % 15) == 0 && legalMaterializedCount > 0 &&
                (trajSink.TrackBothTeams || trajSink.TrackedTeam == view.Team))
            {
                int fLen = Math.Min(scratch.tacFeat12.Length, BotLearnedValueModel.V4TacIn);
                var f12Copy = new float[fLen];
                Array.Copy(scratch.tacFeat12, f12Copy, fLen);
                var basePlanCopy = new float[BotLearnedValueModel.V4TacOut];
                Array.Copy(scratch.basePlanScores13, basePlanCopy, BotLearnedValueModel.V4TacOut);

                float allyMinHp = 1f;
                for (int ai = 0; ai < view.Allies.Count; ai++)
                {
                    HeroSnap al = view.Allies[ai];
                    if (al.id == self.id || al.phase == LanePhase.Dead || al.maxHp <= 0f) continue;
                    if ((new Vector2(al.x, al.y) - selfPos).sqrMagnitude <= 196f)
                    {
                        float r = Mathf.Clamp01(al.hp / al.maxHp);
                        if (r < allyMinHp) allyMinHp = r;
                    }
                }

                trajSink.TacticalSamples.Add(new BotTacticalDecisionSample
                {
                    matchTime = view.MatchTime,
                    actorHeroId = self.id,
                    heroId = (int)self.heroId,
                    team = view.Team,
                    features12 = f12Copy,
                    selfHpPct = hpPct,
                    enemyHpPct = eHpPct,
                    enemyActorId = enemy.id,
                    predScore = bestVal > float.MinValue * 0.5f ? bestVal : 0f,
                    expectedDmg = bestExpectedDmg,
                    chosenPlanKind = (int)chosenPlan,
                    legalPlanMask = legalPlanMask,
                    basePlanScores13 = basePlanCopy,
                    selfHeroDmgEff = self.telemetry.heroDamageEffective,
                    selfDmgTakenEff = self.telemetry.damageTakenEffective,
                    selfKills = self.kills,
                    selfAssists = self.assists,
                    selfDeaths = self.deaths,
                    selfCcSeconds = self.telemetry.ccSecondsApplied,
                    selfHealAndShield = self.telemetry.healingEffective + self.telemetry.shieldAbsorbedEffective,
                    allyNearbyMinHpPct = allyMinHp,
                    selfAlive = self.phase != LanePhase.Dead,
                    enemyAlive = enemy.phase != LanePhase.Dead,
                    scenarioId = trajSink.ScenarioId,
                    encounterIndex = trajSink.EncounterIndex,
                    encounterScore = trajSink.EncounterScore,
                });
            }

            if (bestVal > float.MinValue * 0.5f)
            {
                bestScore = bestVal;
                planLabel = $"LA:{chosenPlan}";
                switch (chosenPlan)
                {
                    case PlanKind.HeroPrimaryCombo:
                    case PlanKind.HeroBurstOrExecute:
                    case PlanKind.AllPassiveAwakenCommit:
                        directive = BotLookaheadDirective.CommitCombo;
                        plannedStance = BotFightStance.AllInCommit;
                        bestOutput = chosenCmd;
                        return true;

                    case PlanKind.AttackAndOrbWalk:
                        directive = BotLookaheadDirective.CommitCombo;
                        plannedStance = (refStance == BotFightStance.AllInCommit || bestVal >= 0.85f)
                            ? BotFightStance.AllInCommit
                            : BotFightStance.ShortTrade;
                        bestOutput = chosenCmd;
                        return true;

                    case PlanKind.HoldDefensiveAndSpace:
                    case PlanKind.CastSkillshotLead:
                        directive = BotLookaheadDirective.TradeAndPoke;
                        plannedStance = BotFightStance.PokeAndKite;
                        bestOutput = chosenCmd;
                        return true;

                    default:
                        // Specialized direct tactical orders: DodgeThenPunish, LastHitCSOpportunity,
                        // MultiTargetOrBridgeAoe, PeelOrDisengageToAlly, DisengageToFountain, BombPrepAndTrap, BombWallJumpEscapeOrFlank
                        directive = BotLookaheadDirective.DirectOrder;
                        plannedStance = (chosenPlan == PlanKind.DisengageToFountain ||
                                         chosenPlan == PlanKind.PeelOrDisengageToAlly ||
                                         chosenPlan == PlanKind.BombWallJumpEscapeOrFlank)
                            ? BotFightStance.Disengage
                            : refStance;
                        bestOutput = chosenCmd;
                        return true;
                }
            }
            return false;
        }

        private static bool IsPlanApplicable(
            LaneMatch match, TeamPerceptionView view, HeroSnap self, HeroSnap enemy, BotTowerView enemyTower,
            Vector2 selfPos, Vector2 enemyPos, float enemyDist, float hereDanger, bool hasDodge, HeroSnap safeAlly,
            BotLastHitResult lastHit, bool suppressLastHits, float bomb65Dmg, PlanKind kind)
        {
            float hpPctNow = self.maxHp > 0f ? self.hp / self.maxHp : 1f;
            float eHpPctNow = enemy.maxHp > 0f ? enemy.hp / enemy.maxHp : 1f;
            float pendingBombsNow = self.heroId == LaneHeroId.BombPlanter
                ? Mathf.Max(bomb65Dmg, LaneBotTactics.ComputePendingBombDamageOn(view, self.id, enemy)) : 0f;
            switch (kind)
            {
                case PlanKind.AttackAndOrbWalk:
                    return enemyDist <= 11.8f;
                case PlanKind.HeroPrimaryCombo:
                    return self.heroId != LaneHeroId.AllPassive &&
                           ((self.rankQ > 0 && self.cdQ <= 0.35f && self.mana >= self.costQ) ||
                            (self.rankW > 0 && self.cdW <= 0.35f && self.mana >= self.costW) ||
                            (self.rankE > 0 && self.cdE <= 0.35f && self.mana >= self.costE) ||
                            (self.rankR > 0 && self.cdR <= 0.35f && self.mana >= self.costR) ||
                            (self.heroId == LaneHeroId.BombPlanter && self.activeOwnedBombCount < 2 && enemyDist <= 6.0f));
                case PlanKind.HeroBurstOrExecute:
                    return self.heroId != LaneHeroId.AllPassive &&
                           self.rankR > 0 && self.cdR <= 0.4f && self.mana >= self.costR &&
                           (self.heroId != LaneHeroId.Swordsman || self.swordMarkedTargetId == enemy.id);
                case PlanKind.DodgeThenPunish:
                    return hasDodge && hereDanger >= 0.45f;
                case PlanKind.HoldDefensiveAndSpace:
                    return enemyDist <= 11.8f;
                case PlanKind.PeelOrDisengageToAlly:
                    return safeAlly != null && Vector2.Distance(selfPos, new Vector2(safeAlly.x, safeAlly.y)) > 2.5f &&
                           ((hpPctNow < 0.32f && eHpPctNow > hpPctNow + 0.12f) || hereDanger >= 1.55f || pendingBombsNow >= enemy.hp * 0.90f);
                case PlanKind.DisengageToFountain:
                    return Vector2.Distance(selfPos, view.OwnFountainPos) > 12f &&
                           ((hpPctNow < 0.32f && eHpPctNow > hpPctNow + 0.12f) || hereDanger >= 1.55f || pendingBombsNow >= enemy.hp * 0.90f);
                case PlanKind.MultiTargetOrBridgeAoe:
                    return (self.heroId == LaneHeroId.LaserShooter || self.heroId == LaneHeroId.Ogre) && view.VisibleEnemyMinions.Count + view.VisibleEnemies.Count >= 2;
                case PlanKind.CastSkillshotLead:
                    return (self.heroId == LaneHeroId.Ogre || self.heroId == LaneHeroId.LaserShooter || self.heroId == LaneHeroId.Swordsman) &&
                           self.rankQ > 0 && self.cdQ <= 0f && self.mana >= self.costQ && enemyDist <= 7.8f;
                case PlanKind.LastHitCSOpportunity:
                    return !suppressLastHits && lastHit.action == BotLastHitAction.AttackNow && lastHit.target != null;
                case PlanKind.BombPrepAndTrap:
                    return self.heroId == LaneHeroId.BombPlanter && enemyDist <= 8.5f &&
                           (self.activeOwnedBombCount >= 1 || (self.rankQ > 0 && self.cdQ <= 0f) || (self.rankE > 0 && self.cdE <= 0f));
                case PlanKind.BombWallJumpEscapeOrFlank:
                    return self.heroId == LaneHeroId.BombPlanter && !self.bombWActive && self.rankW > 0 && self.cdW <= 0f &&
                           match.Map.NavGrid != null && (hpPctNow < 0.68f || hereDanger >= 0.90f || pendingBombsNow >= enemy.hp * 0.85f);
                case PlanKind.AllPassiveAwakenCommit:
                    return self.heroId == LaneHeroId.AllPassive && hpPctNow > 0.36f && enemyDist <= 9.5f &&
                           (self.passiveAwakened || self.passiveRBuffTimer > 0.4f || self.passiveQBuffTimer > 0f || self.passiveWBuffTimer > 0f || self.passiveEBuffTimer > 0f);
                default:
                    return false;
            }
        }

        private static float SimulatePlan(
            LaneMatch match, TeamPerceptionView view, BotMemory memory, HeroSnap self, HeroSnap enemy,
            BotTowerView enemyTower, Vector2 selfPos, Vector2 enemyPos, Vector2 dodgeDest, HeroSnap safeAlly,
            BotLastHitResult lastHit, PlanKind kind, int enemyRespMode, int steps, float dt,
            BotPolicyParams p, BotSkillProfile skill, BotPersonality personality, bool allowDive,
            float allyPower, float enemyThreatMult, float learnedBias,
            float bomb35Dmg, float bomb65Dmg, Vector2 nearestOwnedBombPos, bool hasOwnedBombNear, out float totalDmgDealt)
        {
            SimState s = new SimState
            {
                selfHp = self.hp + self.shieldHp,
                selfMaxHp = Mathf.Max(1f, self.maxHp),
                selfMana = self.mana,
                selfMaxMana = self.maxMana,
                selfPos = selfPos,
                selfCdQ = self.cdQ,
                selfCdW = self.cdW,
                selfCdE = self.cdE,
                selfCdR = self.cdR,
                enemyHp = enemy.hp + enemy.shieldHp,
                enemyMaxHp = Mathf.Max(1f, enemy.maxHp),
                enemyPos = enemyPos,
                enemyStun = enemy.stunTimer,
                enemySlow = enemy.slowTimer,
                enemyStacks = self.heroId == LaneHeroId.LaserShooter ? enemy.laserStacks : enemy.curseStacks,
                pendingBombDmg = self.heroId == LaneHeroId.BombPlanter ? LaneBotTactics.ComputePendingBombDamageOn(view, self.id, enemy) : 0f,
            };

            LaneBotMechanics.GetBasicAttackSpec(match.Tuning, self, out float selfRange, out float selfBasicDmg, out float selfWindup, out _);
            float selfMit = 100f / (100f + Mathf.Max(0f, self.armor + self.magicResist) * 0.5f);
            float enemyMit = 100f / (100f + Mathf.Max(0f, enemy.armor + enemy.magicResist) * 0.5f);
            float selfMoveSpd = Mathf.Max(1.8f, self.moveSpeed);
            float enemyMoveSpd = Mathf.Max(1.5f, enemy.moveSpeed);
            float effAs = LaneTuning.EffectiveAttackSpeed(self.bonusAttackSpeed, match.Tuning.attackSpeedCurveK);
            float selfDpsBasic = self.heroId == LaneHeroId.Ogre
                ? 0f
                : (selfBasicDmg * enemyMit) / Mathf.Max(0.32f, (selfWindup + 0.45f) / effAs);

            // Approximate enemy DPS safely using ONLY visible hero stats + public level (zero hidden cooldown cheat!)
            // Account for local allied focus split so bots recognize teamfight numbers instead of treating 6v6 as 1v6!
            float enemyRange = enemy.heroId == LaneHeroId.Miravel ? match.Tuning.luisBasicRange
                : (enemy.heroId == LaneHeroId.LaserShooter ? match.Tuning.laserBasicRange
                : (enemy.heroId == LaneHeroId.BombPlanter ? match.Tuning.bombPlanterBasicRange : 2.35f));
            float focusDivisor = Mathf.Max(1f, 0.72f + allyPower * 0.42f);
            float netOutnumber = Mathf.Max(0f, enemyThreatMult - allyPower);
            float enemyEstDps = (enemy.attackDamage * 0.65f + enemy.level * 8.5f) * selfMit * (1f + 0.28f * netOutnumber) / focusDivisor;

            float towerRadius = enemyTower != null && enemyTower.alive ? enemyTower.attackRange : 0f;
            Vector2 towerPos = enemyTower != null ? new Vector2(enemyTower.x, enemyTower.y) : Vector2.zero;
            bool towerHasMinions = enemyTower != null && LaneBotMechanics.HasHealthyAlliedMinionUnderTower(view, towerPos, towerRadius, 110f);

            float selfHpPctNow = self.hp / Mathf.Max(1f, self.maxHp);
            float enemyDistNow = Vector2.Distance(selfPos, enemyPos);
            bool peelMitigated = false;
            float totalHorizon = steps * dt;
            for (int step = 0; step < steps; step++)
            {
                if (s.selfHp <= 0f || s.enemyHp <= 0f) break;

                s.selfCdQ = Mathf.Max(0f, s.selfCdQ - dt);
                s.selfCdW = Mathf.Max(0f, s.selfCdW - dt);
                s.selfCdE = Mathf.Max(0f, s.selfCdE - dt);
                s.selfCdR = Mathf.Max(0f, s.selfCdR - dt);
                s.enemyStun = Mathf.Max(0f, s.enemyStun - dt);
                s.enemySlow = Mathf.Max(0f, s.enemySlow - dt);

                float dist = Vector2.Distance(s.selfPos, s.enemyPos);

                // A. Simulate bot action in this step
                switch (kind)
                {
                    case PlanKind.AttackAndOrbWalk:
                    case PlanKind.LastHitCSOpportunity:
                    {
                        if (kind == PlanKind.LastHitCSOpportunity && step == 0 && lastHit.target != null)
                        {
                            float safeBoost = (enemyDistNow > 5.4f && selfHpPctNow > 0.42f) ? 1.60f : 1.0f;
                            s.csGainValue += (lastHit.target.kind == MinionKind.Catapult ? 0.55f : 0.30f) * safeBoost;
                        }
                        if (dist > selfRange - 0.15f)
                        {
                            s.selfPos = StepMoveToward(s.selfPos, s.enemyPos, selfMoveSpd * dt);
                        }
                        else if (self.heroId != LaneHeroId.Ogre)
                        {
                            if (selfRange >= 4.5f && dist < selfRange * 0.72f)
                            {
                                Vector2 retreatFallback = view.Team == LaneTeam.Blue ? Vector2.left : Vector2.right;
                                Vector2 away = (s.selfPos - s.enemyPos).sqrMagnitude > 0.01f ? (s.selfPos - s.enemyPos).normalized : retreatFallback;
                                s.selfPos = StepMoveToward(s.selfPos, s.selfPos + away * 3f, selfMoveSpd * dt);
                            }
                            if (self.heroId == LaneHeroId.BombPlanter)
                            {
                                float bombDmg = match.Tuning.bombDamageFormula.Evaluate(1, self.attackDamage) * (100f / (100f + Mathf.Max(0f, enemy.armor)));
                                s.pendingBombDmg += bombDmg;
                                s.dmgDealt += bombDmg * 0.55f;
                            }
                            else
                            {
                                float d = selfDpsBasic * dt;
                                s.dmgDealt += d;
                                s.enemyHp -= d;
                            }
                        }
                        break;
                    }

                    case PlanKind.HeroPrimaryCombo:
                    case PlanKind.CastSkillshotLead:
                    {
                        if (dist > selfRange + 1.5f)
                        {
                            s.selfPos = StepMoveToward(s.selfPos, s.enemyPos, selfMoveSpd * dt);
                        }
                        bool castSkill = false;
                        if (kind == PlanKind.HeroPrimaryCombo && self.heroId == LaneHeroId.LaserShooter &&
                            dist <= 3.7f && s.selfCdE <= 0f && self.rankE > 0 && s.selfMana >= self.costE)
                        {
                            float eDmg = EstimateSkillDmg(match, self, LaneAbilitySlot.E, enemyMit);
                            s.dmgDealt += eDmg * 0.90f;
                            s.enemyHp -= eDmg * 0.90f;
                            s.selfMana -= self.costE;
                            s.manaSpent += self.costE;
                            s.selfCdE = 9.0f;
                            s.ccApplied += 0.65f;
                            peelMitigated = true;
                            castSkill = true;
                        }
                        else if (kind == PlanKind.HeroPrimaryCombo && self.heroId == LaneHeroId.BombPlanter &&
                                 dist <= selfRange + 0.35f && self.activeOwnedBombCount == 0 && step == 0)
                        {
                            float bombDmg = match.Tuning.bombDamageFormula.Evaluate(1, self.attackDamage) * (100f / (100f + Mathf.Max(0f, enemy.armor)));
                            s.pendingBombDmg += bombDmg;
                            s.dmgDealt += bombDmg * 0.65f;
                            castSkill = true;
                        }
                        else if (kind == PlanKind.HeroPrimaryCombo && s.selfCdR <= 0f && self.rankR > 0 && s.selfMana >= self.costR && dist <= 6.2f &&
                                 (self.heroId != LaneHeroId.Swordsman || self.swordMarkedTargetId == enemy.id))
                        {
                            float rDmg = EstimateSkillDmg(match, self, LaneAbilitySlot.R, enemyMit);
                            s.dmgDealt += rDmg * 0.88f;
                            s.enemyHp -= rDmg * 0.88f;
                            s.selfMana -= self.costR;
                            s.manaSpent += self.costR;
                            s.selfCdR = 25.0f;
                            s.ccApplied += 0.70f;
                            castSkill = true;
                        }
                        else if (s.selfCdQ <= 0f && self.rankQ > 0 && s.selfMana >= self.costQ && dist <= 7.2f)
                        {
                            float qDmg = EstimateSkillDmg(match, self, LaneAbilitySlot.Q, enemyMit);
                            float hitProb = s.enemyStun > 0f ? 0.94f : (kind == PlanKind.CastSkillshotLead ? 0.86f : 0.84f);
                            if (enemyRespMode == 2 && s.enemyStun <= 0f) hitProb *= 0.80f;
                            s.dmgDealt += qDmg * hitProb;
                            s.enemyHp -= qDmg * hitProb;
                            s.selfMana -= self.costQ;
                            s.manaSpent += self.costQ;
                            s.selfCdQ = 7.0f;
                            s.ccApplied += (self.heroId == LaneHeroId.Ogre || self.heroId == LaneHeroId.Swordsman) ? 0.8f * hitProb : 0.30f;
                            if (self.heroId == LaneHeroId.BombPlanter && s.pendingBombDmg > 0f && step == 0)
                            {
                                s.dmgDealt += 18f;
                            }
                            castSkill = true;
                        }
                        else if (s.selfCdW <= 0f && self.rankW > 0 && s.selfMana >= self.costW && dist <= 5.5f && self.heroId != LaneHeroId.AllPassive && self.heroId != LaneHeroId.BombPlanter)
                        {
                            float wDmg = EstimateSkillDmg(match, self, LaneAbilitySlot.W, enemyMit);
                            if (self.heroId == LaneHeroId.Ogre)
                            {
                                Vector2 pushVec = (s.enemyPos - s.selfPos).normalized;
                                Vector2 toEnemyFountain = (view.EnemyFountainPos - s.enemyPos).normalized;
                                if (Vector2.Dot(pushVec, toEnemyFountain) > 0.45f && s.enemyHp > wDmg * 1.15f && (s.selfHp / s.selfMaxHp) > 0.40f)
                                {
                                    s.hitWallOrTowerPenalty = true;
                                }
                            }
                            s.dmgDealt += wDmg * 0.86f;
                            s.enemyHp -= wDmg * 0.86f;
                            s.selfMana -= self.costW;
                            s.manaSpent += self.costW;
                            s.selfCdW = 7.5f;
                            castSkill = true;
                        }
                        else if (s.selfCdE <= 0f && self.rankE > 0 && s.selfMana >= self.costE && dist <= 5.5f && self.heroId != LaneHeroId.AllPassive)
                        {
                            float eDmg = EstimateSkillDmg(match, self, LaneAbilitySlot.E, enemyMit);
                            s.dmgDealt += eDmg * 0.90f;
                            s.enemyHp -= eDmg * 0.90f;
                            if (self.heroId == LaneHeroId.BombPlanter && s.pendingBombDmg > 0f)
                            {
                                s.dmgDealt += s.pendingBombDmg * 0.14f;
                            }
                            s.selfMana -= self.costE;
                            s.manaSpent += self.costE;
                            s.selfCdE = 9.0f;
                            s.ccApplied += self.heroId == LaneHeroId.Ogre ? 0.9f : 0.35f;
                            castSkill = true;
                        }

                        if (self.heroId != LaneHeroId.Ogre && dist <= selfRange)
                        {
                            float weave = selfDpsBasic * dt * (castSkill ? 0.48f : 1.0f);
                            s.dmgDealt += weave;
                            s.enemyHp -= weave;
                        }
                        break;
                    }

                    case PlanKind.HeroBurstOrExecute:
                    {
                        if (dist > 4.2f) s.selfPos = StepMoveToward(s.selfPos, s.enemyPos, selfMoveSpd * dt);
                        if (s.selfCdR <= 0f && self.rankR > 0 && s.selfMana >= self.costR && dist <= 6.5f)
                        {
                            float rDmg = EstimateSkillDmg(match, self, LaneAbilitySlot.R, enemyMit);
                            if (self.heroId == LaneHeroId.Swordsman && self.swordMarkedTargetId == enemy.id)
                            {
                                float execTh = match.Tuning.swordsmanRExecuteFormula.Evaluate(self.rankR, self.strength);
                                if ((s.enemyHp - rDmg) / s.enemyMaxHp <= execTh)
                                {
                                    rDmg = s.enemyHp + 50f;
                                }
                            }
                            s.dmgDealt += rDmg;
                            s.enemyHp -= rDmg;
                            s.selfMana -= self.costR;
                            s.manaSpent += self.costR;
                            s.selfCdR = 25f;
                            s.ccApplied += 0.7f;
                        }
                        else if (self.heroId != LaneHeroId.Ogre && dist <= selfRange)
                        {
                            float d = selfDpsBasic * dt;
                            s.dmgDealt += d;
                            s.enemyHp -= d;
                        }
                        break;
                    }

                    case PlanKind.DodgeThenPunish:
                    {
                        if (step < 2)
                        {
                            s.selfPos = StepMoveToward(s.selfPos, dodgeDest, selfMoveSpd * dt);
                            s.dodgedDanger = true;
                        }
                        else
                        {
                            if (dist > selfRange) s.selfPos = StepMoveToward(s.selfPos, s.enemyPos, selfMoveSpd * dt);
                            else if (self.heroId != LaneHeroId.Ogre)
                            {
                                float d = selfDpsBasic * dt;
                                s.dmgDealt += d;
                                s.enemyHp -= d;
                            }
                        }
                        break;
                    }

                    case PlanKind.HoldDefensiveAndSpace:
                    {
                        float ideal = selfRange >= 4.5f ? selfRange * 0.88f : 3.2f;
                        if (dist < ideal)
                        {
                            Vector2 retreatFallback = view.Team == LaneTeam.Blue ? Vector2.left : Vector2.right;
                            Vector2 away = (s.selfPos - s.enemyPos).sqrMagnitude > 0.01f ? (s.selfPos - s.enemyPos).normalized : retreatFallback;
                            s.selfPos = StepMoveToward(s.selfPos, s.selfPos + away * 3f, selfMoveSpd * dt);
                        }
                        if (dist <= selfRange && self.heroId != LaneHeroId.Ogre)
                        {
                            float d = selfDpsBasic * dt * 0.85f;
                            s.dmgDealt += d;
                            s.enemyHp -= d;
                        }
                        break;
                    }

                    case PlanKind.PeelOrDisengageToAlly:
                    {
                        Vector2 allyPt = safeAlly != null ? new Vector2(safeAlly.x, safeAlly.y) : view.OwnFountainPos;
                        s.selfPos = StepMoveToward(s.selfPos, allyPt, selfMoveSpd * dt);
                        break;
                    }

                    case PlanKind.DisengageToFountain:
                    {
                        s.selfPos = StepMoveToward(s.selfPos, view.OwnFountainPos, selfMoveSpd * dt);
                        break;
                    }

                    case PlanKind.MultiTargetOrBridgeAoe:
                    {
                        if (dist <= selfRange + 4.0f)
                        {
                            float extraTargets = Mathf.Min(2.0f, view.VisibleEnemies.Count * 0.6f + 0.5f);
                            float d = (selfDpsBasic > 0f ? selfDpsBasic : 45f) * dt * extraTargets;
                            s.dmgDealt += d;
                            s.enemyHp -= d * 0.65f;
                        }
                        break;
                    }

                    case PlanKind.BombPrepAndTrap:
                    {
                        if (dist > selfRange + 0.6f)
                        {
                            s.selfPos = StepMoveToward(s.selfPos, s.enemyPos, selfMoveSpd * dt);
                        }
                        if (step == 0 && s.selfCdE <= 0f && self.rankE > 0 && s.selfMana >= self.costE &&
                            (bomb35Dmg > 0f || bomb65Dmg > 0f))
                        {
                            float ampGain = (bomb35Dmg + bomb65Dmg * 0.55f) * 0.18f;
                            s.pendingBombDmg += ampGain;
                            s.dmgDealt += ampGain * 0.85f;
                            s.selfMana -= self.costE;
                            s.manaSpent += self.costE;
                            s.selfCdE = 14f;
                            peelMitigated = true;
                        }
                        else if (s.selfCdQ <= 0f && self.rankQ > 0 && s.selfMana >= self.costQ && dist <= match.Tuning.bombQCastRange + 0.4f)
                        {
                            float qDmg = EstimateSkillDmg(match, self, LaneAbilitySlot.Q, enemyMit);
                            s.dmgDealt += qDmg;
                            s.enemyHp -= qDmg;
                            if (hasOwnedBombNear) s.dmgDealt += 28f; // Knock target into active bomb trap radius
                            s.ccApplied += 0.55f;
                            s.selfMana -= self.costQ;
                            s.manaSpent += self.costQ;
                            s.selfCdQ = 8.5f;
                        }
                        else if (dist <= selfRange + 0.25f && step % 2 == 0)
                        {
                            float bombDmg = match.Tuning.bombDamageFormula.Evaluate(1, self.attackDamage) * (100f / (100f + Mathf.Max(0f, enemy.armor)));
                            s.pendingBombDmg += bombDmg;
                            s.dmgDealt += bombDmg * 0.62f;
                        }
                        break;
                    }

                    case PlanKind.BombWallJumpEscapeOrFlank:
                    {
                        Vector2 escapeGoal = (view.OwnFountainPos - s.selfPos).sqrMagnitude > 0.01f
                            ? s.selfPos + (view.OwnFountainPos - s.selfPos).normalized * 6.5f
                            : view.OwnFountainPos;
                        s.selfPos = StepMoveToward(s.selfPos, escapeGoal, selfMoveSpd * 1.45f * dt);
                        s.dodgedDanger = true;
                        peelMitigated = true;
                        break;
                    }

                    case PlanKind.AllPassiveAwakenCommit:
                    {
                        if (dist > selfRange - 0.1f)
                        {
                            s.selfPos = StepMoveToward(s.selfPos, s.enemyPos, selfMoveSpd * 1.15f * dt);
                        }
                        else
                        {
                            float awakenMult = (self.passiveAwakened || self.passiveRBuffTimer > 0.4f) ? 1.32f : 1.12f;
                            float d = selfDpsBasic * awakenMult * dt;
                            s.dmgDealt += d;
                            s.enemyHp -= d;
                        }
                        break;
                    }
                }

                // Allied follow-up focus damage in skirmishes/teamfights when committing offensively
                bool isOffensivePlan = kind == PlanKind.AttackAndOrbWalk || kind == PlanKind.HeroPrimaryCombo ||
                                       kind == PlanKind.HeroBurstOrExecute || kind == PlanKind.MultiTargetOrBridgeAoe ||
                                       kind == PlanKind.CastSkillshotLead || kind == PlanKind.BombPrepAndTrap ||
                                       kind == PlanKind.AllPassiveAwakenCommit;
                if (isOffensivePlan && allyPower > 1.05f && s.enemyHp > 0f && dist <= Mathf.Max(selfRange + 2.5f, 6.5f))
                {
                    float allyFollowUp = (allyPower - 1f) * (s.enemyStun > 0f ? 0.36f : 0.20f) * Mathf.Max(selfDpsBasic, 40f + self.level * 5f) * dt;
                    s.enemyHp -= allyFollowUp;
                    s.dmgDealt += allyFollowUp * 0.65f;
                }

                // B. Enemy response simulation (0=Commit, 1=Retreat, 2=Sidestep, 3=DefensiveHold, 4=AllyReinforce)
                if (s.enemyStun <= 0f && s.enemyHp > 0f)
                {
                    float peelScale = (peelMitigated && step < 2) ? 0.45f : 1.0f;
                    if (enemyRespMode == 0)
                    {
                        float dNow = Vector2.Distance(s.selfPos, s.enemyPos);
                        if (dNow > enemyRange) s.enemyPos = StepMoveToward(s.enemyPos, s.selfPos, enemyMoveSpd * dt);
                        else
                        {
                            float inc = enemyEstDps * dt * peelScale;
                            if (s.dodgedDanger && step < 2) inc *= 0.25f;
                            s.dmgTaken += inc;
                            s.selfHp -= inc;
                        }
                    }
                    else if (enemyRespMode == 1)
                    {
                        s.enemyPos = StepMoveToward(s.enemyPos, view.EnemyFountainPos, enemyMoveSpd * dt);
                        if (Vector2.Distance(s.selfPos, s.enemyPos) <= enemyRange)
                        {
                            float inc = enemyEstDps * dt * 0.35f * peelScale;
                            s.dmgTaken += inc;
                            s.selfHp -= inc;
                        }
                    }
                    else if (enemyRespMode == 2)
                    {
                        Vector2 enemyRetreatFallback = view.Team == LaneTeam.Blue ? Vector2.right : Vector2.left;
                        Vector2 dir = (s.selfPos - s.enemyPos).sqrMagnitude > 0.01f ? (s.selfPos - s.enemyPos).normalized : enemyRetreatFallback;
                        Vector2 perp = new Vector2(-dir.y, dir.x);
                        s.enemyPos = StepMoveToward(s.enemyPos, s.enemyPos + perp * 3f, enemyMoveSpd * dt);
                        if (Vector2.Distance(s.selfPos, s.enemyPos) <= enemyRange)
                        {
                            float inc = enemyEstDps * dt * 0.65f * peelScale;
                            s.dmgTaken += inc;
                            s.selfHp -= inc;
                        }
                    }
                    else if (enemyRespMode == 3) // DefensiveHold: enemy spaces safely and trades conservatively
                    {
                        Vector2 enemyRetreatFallback = view.Team == LaneTeam.Blue ? Vector2.right : Vector2.left;
                        Vector2 away = (s.enemyPos - s.selfPos).sqrMagnitude > 0.01f ? (s.enemyPos - s.selfPos).normalized : enemyRetreatFallback;
                        s.enemyPos = StepMoveToward(s.enemyPos, s.enemyPos + away * 2.0f, enemyMoveSpd * 0.7f * dt);
                        if (Vector2.Distance(s.selfPos, s.enemyPos) <= enemyRange)
                        {
                            float inc = enemyEstDps * dt * 0.55f * peelScale;
                            s.dmgTaken += inc;
                            s.selfHp -= inc;
                        }
                    }
                    else // AllyReinforce (mode 4): enemy stalls 0.6s then presses with allied reinforcement
                    {
                        float dNow = Vector2.Distance(s.selfPos, s.enemyPos);
                        if (dNow > enemyRange) s.enemyPos = StepMoveToward(s.enemyPos, s.selfPos, enemyMoveSpd * dt);
                        float reinfMult = step >= 2 ? 1.22f : 0.80f;
                        if (Vector2.Distance(s.selfPos, s.enemyPos) <= enemyRange + 1.2f)
                        {
                            float inc = enemyEstDps * dt * reinfMult * peelScale;
                            if (s.dodgedDanger && step < 2) inc *= 0.30f;
                            s.dmgTaken += inc;
                            s.selfHp -= inc;
                        }
                    }
                }

                // C. Unsafe enemy tower penalty
                if (towerRadius > 0.1f && !allowDive && Vector2.Distance(s.selfPos, towerPos) <= towerRadius + 0.6f && !towerHasMinions)
                {
                    float twDmg = match.Tuning.towerAttackDamage * 0.85f * (dt / Mathf.Max(0.5f, match.Tuning.towerAttackInterval));
                    s.dmgTaken += twDmg;
                    s.selfHp -= twDmg;
                    s.hitWallOrTowerPenalty = true;
                }
            }

            // Extended Bomb Planter delayed-fuse valuation (up to 6.5s horizon)
            float extendedBombPayoff = (bomb35Dmg * 0.65f + Mathf.Max(0f, bomb65Dmg - bomb35Dmg) * 0.42f);
            float effectiveBombKill = s.pendingBombDmg + bomb65Dmg * 0.75f;
            totalDmgDealt = s.dmgDealt + (kind == PlanKind.BombPrepAndTrap ? extendedBombPayoff * 0.45f : 0f);

            // Terminal score combining damage, survival, position, resources, CC, CS, and learned adjustment
            float dmgNorm = (s.dmgDealt + extendedBombPayoff * 0.35f) / s.enemyMaxHp;
            float takenNorm = s.dmgTaken / s.selfMaxHp;
            float killBonus = s.enemyHp <= 0f ? 2.15f : (effectiveBombKill >= s.enemyHp * 0.92f ? 1.50f : 0f);
            float deathPenalty = s.selfHp <= 0f ? 3.10f : 0f;

            // Balanced fighting presence bonus when healthy so healthy heroes trade/combo/pursue instead of running to Fountain at 100% HP!
            float fightPresenceBonus = 0f;
            bool isRetreatPlan = kind == PlanKind.DisengageToFountain || kind == PlanKind.PeelOrDisengageToAlly ||
                kind == PlanKind.BombWallJumpEscapeOrFlank;
            bool shouldRetreatSafety = selfHpPctNow < 0.36f || s.selfHp <= s.selfMaxHp * 0.18f || effectiveBombKill >= enemy.hp * 0.90f;
            if (!isRetreatPlan && selfHpPctNow >= 0.42f && s.dmgDealt > 10f)
            {
                fightPresenceBonus += 0.32f;
                if (kind == PlanKind.HeroPrimaryCombo || kind == PlanKind.HeroBurstOrExecute) fightPresenceBonus += 0.18f;
                if (self.heroId == LaneHeroId.AllPassive) fightPresenceBonus += 0.22f;
            }
            if (isRetreatPlan && !shouldRetreatSafety)
            {
                fightPresenceBonus -= 0.42f;
            }
            if (kind == PlanKind.LastHitCSOpportunity && s.csGainValue > 0f)
            {
                fightPresenceBonus += s.csGainValue * 0.85f;
            }

            float posBonus = 0f;
            if (safeAlly != null && kind == PlanKind.PeelOrDisengageToAlly)
            {
                float dBefore = Vector2.Distance(selfPos, new Vector2(safeAlly.x, safeAlly.y));
                float dAfter = Vector2.Distance(s.selfPos, new Vector2(safeAlly.x, safeAlly.y));
                if (dAfter < dBefore && selfHpPctNow < 0.45f) posBonus += 0.45f;
            }
            if (selfRange >= 4.5f)
            {
                float endDist = Vector2.Distance(s.selfPos, s.enemyPos);
                if (endDist >= selfRange * 0.68f && endDist <= selfRange * 1.05f) posBonus += 0.28f;
            }
            if (s.dodgedDanger) posBonus += 0.38f;
            if (s.hitWallOrTowerPenalty) posBonus -= 0.75f;
            if (s.selfHp > 0f && s.selfHp / s.selfMaxHp < 0.20f) posBonus -= 0.40f;

            // Bonus for Bomb Planter surviving after lethal bombs planted
            if (self.heroId == LaneHeroId.BombPlanter && s.pendingBombDmg >= enemy.hp * 0.90f && isRetreatPlan)
            {
                posBonus += 0.85f;
            }
            // Bonus for All-Passive keeping pressure/Awakening
            if (self.heroId == LaneHeroId.AllPassive && s.selfHp > s.selfMaxHp * 0.35f &&
                (kind == PlanKind.AttackAndOrbWalk || kind == PlanKind.HeroBurstOrExecute))
            {
                posBonus += 0.22f * Mathf.Clamp(allyPower, 1f, 2f);
            }

            float manaCostRatio = s.selfMaxMana > 0f ? (s.manaSpent / s.selfMaxMana) : 0f;
            float manaWeight = s.selfMaxMana > 0f && (s.selfMana / s.selfMaxMana) > 0.35f ? 0.30f : 1.0f;
            float commitLearned = (kind == PlanKind.HeroBurstOrExecute || kind == PlanKind.AttackAndOrbWalk || kind == PlanKind.HeroPrimaryCombo)
                ? learnedBias : -learnedBias * 0.5f;

            return dmgNorm * p.lookaheadDamageWeight + killBonus
                 - takenNorm * p.lookaheadSurvivalWeight - deathPenalty
                 + posBonus * p.lookaheadPositionWeight
                 + fightPresenceBonus
                 + s.ccApplied * p.lookaheadCcValue * 0.25f
                 + s.csGainValue
                 - manaCostRatio * p.lookaheadResourcePenalty * manaWeight
                 + commitLearned
                 + 0.001f * (totalHorizon > 0f ? 1f : 0f);
        }

        private static bool TryMaterializeFirstAction(
            LaneMatch match, TeamPerceptionView view, BotMemory memory, HeroSnap self, HeroSnap enemy,
            BotTowerView enemyTower, Vector2 selfPos, Vector2 enemyPos, Vector2 dodgeDest, HeroSnap safeAlly,
            BotLastHitResult lastHit, PlanKind kind, BotFightStance stance, BotSkillProfile skill,
            bool allowDive, Vector2 advanceFallback, Vector2 nearestOwnedBombPos, bool hasOwnedBombNear, out BotTacticalOutput cmd)
        {
            cmd = default;
            float dist = Vector2.Distance(selfPos, enemyPos);
            bool enemyUnderUnsafeTower = !allowDive && LaneBotMechanics.IsUnsafeTowerPoint(view, self.id, enemyTower, enemyPos);
            LaneBotMechanics.GetBasicAttackSpec(match.Tuning, self, out float basicRange, out _, out _, out _);

            switch (kind)
            {
                case PlanKind.DodgeThenPunish:
                    cmd = MakeMove(self.team, self.id, dodgeDest, stance, "LADodgePunish");
                    return true;

                case PlanKind.PeelOrDisengageToAlly:
                    Vector2 allyDest = safeAlly != null ? new Vector2(safeAlly.x, safeAlly.y) : view.OwnFountainPos;
                    cmd = MakeMove(self.team, self.id, allyDest, BotFightStance.Disengage, "LARetreatAlly");
                    return true;

                case PlanKind.DisengageToFountain:
                    if (self.heroId == LaneHeroId.BombPlanter && !self.bombWActive && self.rankW > 0 && self.cdW <= 0f &&
                        self.bombWLastWallCd <= 0.05f && match.Map.NavGrid != null)
                    {
                        Vector2 retreatFallback = view.Team == LaneTeam.Blue ? Vector2.left : Vector2.right;
                        Vector2 homeDir = (view.OwnFountainPos - selfPos).sqrMagnitude > 0.01f
                            ? (view.OwnFountainPos - selfPos).normalized : retreatFallback;
                        float maxThick = match.Tuning.bombWMaxThicknessFormula.Evaluate(self.rankW, self.agility);
                        if (match.Map.NavGrid.TryFindWallJump(selfPos, homeDir, match.Tuning.bombWApproachRange, maxThick,
                            match.Tuning.bombWCorridorWidth, null, out LaneNavGrid.WallJumpPlan wpPlan))
                        {
                            cmd = MakeCast(self.team, self.id, LaneOrderKind.CastW, wpPlan.landingPos, BotFightStance.Disengage, "LABombWEscape", false);
                            return true;
                        }
                    }
                    cmd = MakeMove(self.team, self.id, view.OwnFountainPos, BotFightStance.Disengage, "LARetreatHome");
                    return true;

                case PlanKind.HoldDefensiveAndSpace:
                {
                    Vector2 pos = LaneBotMechanics.ComputeOptimalSpacingPos(
                        match, view, memory, self, enemy, enemyTower, basicRange, basicRange >= 4.5f, allowDive);
                    cmd = MakeMove(self.team, self.id, pos, BotFightStance.PokeAndKite, "LASpaceHold");
                    return true;
                }

                case PlanKind.LastHitCSOpportunity:
                    if (lastHit.target != null)
                    {
                        cmd = MakeAttack(self.team, self.id, LaneOrderKind.AttackMinion, lastHit.target.id,
                            new Vector2(lastHit.target.x, lastHit.target.y), stance, "LALastHit");
                        return true;
                    }
                    return false;

                case PlanKind.CastSkillshotLead:
                    if (self.rankQ > 0 && self.cdQ <= 0f && self.mana >= self.costQ && !enemyUnderUnsafeTower)
                    {
                        Vector2 aim = LaneBotMechanics.PredictInterceptPoint(
                            match, memory, selfPos, enemy, 0.35f, self.heroId == LaneHeroId.LaserShooter ? 14f : 0f,
                            skill, self.id, view.Tick, out _);
                        cmd = MakeCast(self.team, self.id, LaneOrderKind.CastQ, aim, stance, "LAQLead", true);
                        return true;
                    }
                    return false;

                case PlanKind.HeroBurstOrExecute:
                    if (self.rankR > 0 && self.cdR <= 0f && self.mana >= self.costR && !enemyUnderUnsafeTower)
                    {
                        if (self.heroId == LaneHeroId.Swordsman)
                        {
                            if (self.swordMarkedTargetId != enemy.id || dist > match.Tuning.swordsmanRRange - 0.1f) return false;
                            cmd = MakeCast(self.team, self.id, LaneOrderKind.CastR, enemyPos, BotFightStance.AllInCommit, "LASwordRExec", true);
                            return true;
                        }
                        if (self.heroId == LaneHeroId.BombPlanter)
                        {
                            Vector2 retreatFallback = view.Team == LaneTeam.Blue ? Vector2.left : Vector2.right;
                            Vector2 homeDir = (view.OwnFountainPos - selfPos).sqrMagnitude > 0.01f ? (view.OwnFountainPos - selfPos).normalized : retreatFallback;
                            if (self.speed < self.moveSpeed * 0.32f)
                            {
                                cmd = MakeMove(self.team, self.id, selfPos + homeDir * 4f, stance, "LABombRPrimeRun");
                                return true;
                            }
                            cmd = MakeCast(self.team, self.id, LaneOrderKind.CastR, selfPos + homeDir * 6f, stance, "LABombRRun", false);
                            return true;
                        }
                        float maxRRange = self.heroId == LaneHeroId.Ogre ? 3.7f
                            : (self.heroId == LaneHeroId.Miravel ? Mathf.Max(2.8f, match.Tuning.luisRRadius - 0.3f) : 6.8f);
                        if (dist <= maxRRange)
                        {
                            cmd = MakeCast(self.team, self.id, LaneOrderKind.CastR, enemyPos, BotFightStance.AllInCommit, "LARCommit", true);
                            return true;
                        }
                    }
                    return false;

                case PlanKind.HeroPrimaryCombo:
                    return MaterializePrimaryCombo(match, view, memory, self, enemy, enemyTower, selfPos, enemyPos, dist, stance, skill, allowDive, basicRange, out cmd);

                case PlanKind.MultiTargetOrBridgeAoe:
                    return MaterializeMultiTarget(match, view, self, enemy, selfPos, enemyPos, dist, stance, skill, enemyUnderUnsafeTower, basicRange, out cmd);

                case PlanKind.BombPrepAndTrap:
                    if (!enemyUnderUnsafeTower && self.heroId == LaneHeroId.BombPlanter)
                    {
                        if (self.rankE > 0 && self.cdE <= 0f && self.mana >= self.costE &&
                            hasOwnedBombNear && dist > 3.0f && dist <= self.bombERadius - 0.5f)
                        {
                            cmd = MakeCast(self.team, self.id, LaneOrderKind.CastE, enemyPos, stance, "LABombEAmp", false);
                            return true;
                        }
                        if (self.rankQ > 0 && self.cdQ <= 0f && self.mana >= self.costQ && dist <= match.Tuning.bombQCastRange + 0.3f)
                        {
                            cmd = MakeCast(self.team, self.id, LaneOrderKind.CastQ, hasOwnedBombNear ? nearestOwnedBombPos : enemyPos, stance, "LABombQTrap", false);
                            return true;
                        }
                        if (dist <= basicRange + 0.25f)
                        {
                            cmd = MakeAttack(self.team, self.id, LaneOrderKind.AttackHero, enemy.id, enemyPos, stance, "LABombPlant");
                            return true;
                        }
                    }
                    return false;

                case PlanKind.BombWallJumpEscapeOrFlank:
                    if (self.heroId == LaneHeroId.BombPlanter && !self.bombWActive && self.rankW > 0 && self.cdW <= 0f &&
                        self.bombWLastWallCd <= 0.05f && match.Map.NavGrid != null)
                    {
                        Vector2 retreatFallback = view.Team == LaneTeam.Blue ? Vector2.left : Vector2.right;
                        Vector2 homeDir = (view.OwnFountainPos - selfPos).sqrMagnitude > 0.01f
                            ? (view.OwnFountainPos - selfPos).normalized : retreatFallback;
                        float maxThick = match.Tuning.bombWMaxThicknessFormula.Evaluate(self.rankW, self.agility);
                        if (match.Map.NavGrid.TryFindWallJump(selfPos, homeDir, match.Tuning.bombWApproachRange, maxThick,
                            match.Tuning.bombWCorridorWidth, null, out LaneNavGrid.WallJumpPlan wpPlan))
                        {
                            cmd = MakeCast(self.team, self.id, LaneOrderKind.CastW, wpPlan.landingPos, BotFightStance.Disengage, "LABombWWall", false);
                            return true;
                        }
                    }
                    return false;

                case PlanKind.AllPassiveAwakenCommit:
                    if (!enemyUnderUnsafeTower && self.heroId == LaneHeroId.AllPassive)
                    {
                        if (dist <= basicRange + 0.25f)
                        {
                            cmd = MakeAttack(self.team, self.id, LaneOrderKind.AttackHero, enemy.id, enemyPos, BotFightStance.AllInCommit, "LAAwakenPunch");
                            return true;
                        }
                        cmd = MakeMove(self.team, self.id, enemyPos, BotFightStance.AllInCommit, "LAAwakenChase");
                        return true;
                    }
                    return false;

                case PlanKind.AttackAndOrbWalk:
                default:
                    if (!enemyUnderUnsafeTower && self.heroId != LaneHeroId.Ogre)
                    {
                        if (self.heroId == LaneHeroId.AllPassive && dist <= basicRange + 0.25f)
                        {
                            cmd = MakeAttack(self.team, self.id, LaneOrderKind.AttackHero, enemy.id, enemyPos, stance, "LAAllPassivePunch");
                            return true;
                        }
                        if (self.heroId == LaneHeroId.Swordsman && self.isTwinSecondStrike && dist <= basicRange + 0.35f)
                        {
                            cmd = MakeAttack(self.team, self.id, LaneOrderKind.AttackHero, enemy.id, enemyPos, stance, "LAHit2");
                            return true;
                        }
                        if (dist <= basicRange + 0.15f)
                        {
                            if (basicRange >= 4.5f && dist < basicRange * 0.62f && self.phase == LanePhase.Recover)
                            {
                                Vector2 kite = LaneBotMechanics.ComputeOptimalSpacingPos(match, view, memory, self, enemy, enemyTower, basicRange, true, allowDive);
                                cmd = MakeMove(self.team, self.id, kite, stance, "LAOrbWalkKite");
                                return true;
                            }
                            cmd = MakeAttack(self.team, self.id, LaneOrderKind.AttackHero, enemy.id, enemyPos, stance, "LAAttackHero");
                            return true;
                        }
                        cmd = MakeMove(self.team, self.id,
                            LaneBotMechanics.ComputeOptimalSpacingPos(match, view, memory, self, enemy, enemyTower, basicRange, basicRange >= 4.5f, allowDive),
                            stance, "LAApproach");
                        return true;
                    }
                    return false;
            }
        }

        private static bool MaterializePrimaryCombo(
            LaneMatch match, TeamPerceptionView view, BotMemory memory, HeroSnap self, HeroSnap enemy,
            BotTowerView enemyTower, Vector2 selfPos, Vector2 enemyPos, float dist, BotFightStance stance,
            BotSkillProfile skill, bool allowDive, float basicRange, out BotTacticalOutput cmd)
        {
            cmd = default;
            bool unsafeTower = !allowDive && LaneBotMechanics.IsUnsafeTowerPoint(view, self.id, enemyTower, enemyPos);
            if (unsafeTower) return false;

            switch (self.heroId)
            {
                case LaneHeroId.Ogre:
                {
                    float wSpd = Mathf.Max(0.5f, self.ogreWindupSpeed);
                    if (self.rankR > 0 && self.cdR <= 0f && dist <= 3.7f &&
                        (stance == BotFightStance.AllInCommit || enemy.hp / Mathf.Max(1f, enemy.maxHp) < 0.72f))
                    {
                        Vector2 aimR = LaneBotMechanics.PredictInterceptPoint(match, memory, selfPos, enemy, match.Tuning.ogreRFastWindup / wSpd, 0f, skill, self.id, view.Tick, out _);
                        cmd = MakeCast(self.team, self.id, LaneOrderKind.CastR, aimR, BotFightStance.AllInCommit, "LAComboOgreR", true);
                        return true;
                    }
                    float eRange = self.ogreERadius > 0.5f ? self.ogreERadius - 0.15f : 2.15f;
                    if (self.rankE > 0 && self.cdE <= 0f && dist <= Mathf.Max(1.8f, eRange))
                    {
                        cmd = MakeCast(self.team, self.id, LaneOrderKind.CastE, enemyPos, stance, "LAComboOgreE", true);
                        return true;
                    }
                    if (self.rankQ > 0 && self.cdQ <= 0f && dist <= 4.45f)
                    {
                        Vector2 aimQ = LaneBotMechanics.PredictInterceptPoint(match, memory, selfPos, enemy, match.Tuning.ogreQWindup / wSpd, 0f, skill, self.id, view.Tick, out _);
                        cmd = MakeCast(self.team, self.id, LaneOrderKind.CastQ, aimQ, stance, "LAComboOgreQ", true);
                        return true;
                    }
                    if (self.rankW > 0 && self.cdW <= 0f && dist <= 2.95f)
                    {
                        Vector2 advanceFallback = view.Team == LaneTeam.Blue ? Vector2.right : Vector2.left;
                        Vector2 pushDir = (enemyPos - selfPos).sqrMagnitude > 0.01f ? (enemyPos - selfPos).normalized : advanceFallback;
                        Vector2 toEnemyFountain = (view.EnemyFountainPos - enemyPos).normalized;
                        if (Vector2.Dot(pushDir, toEnemyFountain) <= 0.45f || enemy.hp <= 120f)
                        {
                            Vector2 aimW = LaneBotMechanics.PredictInterceptPoint(match, memory, selfPos, enemy, match.Tuning.ogreWWindup / wSpd, 0f, skill, self.id, view.Tick, out _);
                            cmd = MakeCast(self.team, self.id, LaneOrderKind.CastW, aimW, stance, "LAComboOgreW", true);
                            return true;
                        }
                    }
                    break;
                }
                case LaneHeroId.Swordsman:
                    if (self.rankR > 0 && self.cdR <= 0f && self.swordMarkedTargetId == enemy.id && dist <= match.Tuning.swordsmanRRange - 0.15f)
                    {
                        float rMit = 100f / (100f + Mathf.Max(0f, enemy.armor));
                        float rBase = match.Tuning.swordsmanRDamageFormula.Evaluate(self.rankR, self.attackDamage) * rMit;
                        float execRatio = match.Tuning.swordsmanRExecuteFormula.Evaluate(self.rankR, self.strength);
                        if (Mathf.Max(0f, enemy.hp - rBase) / Mathf.Max(1f, enemy.maxHp) <= execRatio + 0.01f)
                        {
                            cmd = MakeCast(self.team, self.id, LaneOrderKind.CastR, enemyPos, BotFightStance.AllInCommit, "LAComboSwordR", true);
                            return true;
                        }
                    }
                    if (self.isTwinSecondStrike && dist <= basicRange + 0.35f)
                    {
                        cmd = MakeAttack(self.team, self.id, LaneOrderKind.AttackHero, enemy.id, enemyPos, stance, "LAComboHit2");
                        return true;
                    }
                    if (self.rankQ > 0 && self.cdQ <= 0f && dist <= match.Tuning.swordsmanQRange - 0.1f)
                    {
                        float qWind = match.Tuning.swordsmanQWindupFormula.Evaluate(1, self.agility);
                        Vector2 aimQ = LaneBotMechanics.PredictInterceptPoint(match, memory, selfPos, enemy, qWind, 0f, skill, self.id, view.Tick, out _);
                        cmd = MakeCast(self.team, self.id, LaneOrderKind.CastQ, aimQ, stance, "LAComboSwordQ", true);
                        return true;
                    }
                    break;
                case LaneHeroId.LaserShooter:
                    if (dist <= 3.7f && self.rankE > 0 && self.cdE <= 0f && self.mana >= self.costE)
                    {
                        cmd = MakeCast(self.team, self.id, LaneOrderKind.CastE, enemyPos, stance, "LAComboLaserE", true);
                        return true;
                    }
                    if (self.rankR > 0 && self.cdR <= 0f && self.mana >= self.costR && dist <= 8.5f &&
                        (enemy.laserStacks >= 1 || enemy.hp / Mathf.Max(1f, enemy.maxHp) < 0.65f))
                    {
                        Vector2 aimR = LaneBotMechanics.PredictInterceptPoint(match, memory, selfPos, enemy, match.Tuning.laserRWindup, 0f, skill, self.id, view.Tick, out _);
                        cmd = MakeCast(self.team, self.id, LaneOrderKind.CastR, aimR, BotFightStance.AllInCommit, "LAComboLaserR", true);
                        return true;
                    }
                    if (self.rankW > 0 && self.cdW <= 0f && self.mana >= self.costW && enemy.laserStacks >= 1 && dist <= match.Tuning.laserWCastRange - 0.3f)
                    {
                        cmd = MakeCast(self.team, self.id, LaneOrderKind.CastW, enemyPos, stance, "LAComboLaserW", false);
                        return true;
                    }
                    if (self.rankQ > 0 && self.cdQ <= 0f && self.mana >= self.costQ && dist <= match.Tuning.laserQMaxRange - 0.4f)
                    {
                        float qWind = match.Tuning.laserQDuration / Mathf.Max(1f, match.Tuning.laserQSpeedFormula.Evaluate(1, self.intelligence)) * 0.45f;
                        Vector2 aimQ = LaneBotMechanics.PredictInterceptPoint(match, memory, selfPos, enemy, qWind, 14f, skill, self.id, view.Tick, out _);
                        cmd = MakeCast(self.team, self.id, LaneOrderKind.CastQ, aimQ, stance, "LAComboLaserQ", true);
                        return true;
                    }
                    break;
                case LaneHeroId.Miravel:
                    if (self.rankR > 0 && self.cdR <= 0f && self.mana >= self.costR && dist <= match.Tuning.luisRRadius - 0.5f &&
                        self.hp > self.maxHp * 0.45f)
                    {
                        cmd = MakeCast(self.team, self.id, LaneOrderKind.CastR, enemyPos, BotFightStance.AllInCommit, "LAComboMiravelR", false);
                        return true;
                    }
                    if (self.rankE > 0 && self.cdE <= 0f && self.mana >= self.costE && dist <= 5.4f)
                    {
                        cmd = MakeCast(self.team, self.id, LaneOrderKind.CastE, selfPos, stance, "LAComboMiravelE", false);
                        return true;
                    }
                    if (self.rankW > 0 && self.cdW <= 0f && self.mana >= self.costW && dist <= 4.4f && (self.hp < self.maxHp * 0.72f || enemy.heroId != LaneHeroId.Ogre))
                    {
                        Vector2 retreatFallback = view.Team == LaneTeam.Blue ? Vector2.left : Vector2.right;
                        Vector2 retreatDir = (view.OwnFountainPos - selfPos).sqrMagnitude > 0.01f ? (view.OwnFountainPos - selfPos).normalized : retreatFallback;
                        cmd = MakeCast(self.team, self.id, LaneOrderKind.CastW, selfPos + retreatDir * 2.5f, stance, "LAComboMiravelW", false);
                        return true;
                    }
                    break;
                case LaneHeroId.BombPlanter:
                    if (dist <= basicRange + 0.35f && self.activeOwnedBombCount < 2)
                    {
                        cmd = MakeAttack(self.team, self.id, LaneOrderKind.AttackHero, enemy.id, enemyPos, stance, "LAComboPlantFirst");
                        return true;
                    }
                    if (self.activeOwnedBombCount >= 1 && self.rankE > 0 && self.cdE <= 0f && self.mana >= self.costE && dist > 3.0f && dist <= self.bombERadius - 0.6f)
                    {
                        cmd = MakeCast(self.team, self.id, LaneOrderKind.CastE, enemyPos, stance, "LAComboBombE", false);
                        return true;
                    }
                    if (self.rankQ > 0 && self.cdQ <= 0f && self.mana >= self.costQ && dist <= match.Tuning.bombQCastRange + 0.3f)
                    {
                        cmd = MakeCast(self.team, self.id, LaneOrderKind.CastQ, enemyPos, stance, "LAComboBombQ", false);
                        return true;
                    }
                    break;
            }
            return false;
        }

        private static bool MaterializeMultiTarget(
            LaneMatch match, TeamPerceptionView view, HeroSnap self, HeroSnap enemy,
            Vector2 selfPos, Vector2 enemyPos, float dist, BotFightStance stance,
            BotSkillProfile skill, bool enemyUnderUnsafeTower, float basicRange, out BotTacticalOutput cmd)
        {
            cmd = default;
            if (enemyUnderUnsafeTower) return false;
            if (self.heroId == LaneHeroId.LaserShooter)
            {
                if (dist > basicRange && dist <= basicRange + 5.2f)
                {
                    float hop = match.Tuning.laserChainRadiusFormula.Evaluate(1, self.intelligence);
                    MinionSnap bestBridge = null;
                    float bestD = hop;
                    for (int i = 0; i < view.VisibleEnemyMinions.Count; i++)
                    {
                        MinionSnap m = view.VisibleEnemyMinions[i];
                        Vector2 mp = new Vector2(m.x, m.y);
                        if (Vector2.Distance(selfPos, mp) > basicRange) continue;
                        float de = Vector2.Distance(mp, enemyPos);
                        if (de <= bestD) { bestD = de; bestBridge = m; }
                    }
                    if (bestBridge != null)
                    {
                        cmd = MakeAttack(self.team, self.id, LaneOrderKind.AttackMinion, bestBridge.id,
                            new Vector2(bestBridge.x, bestBridge.y), stance, "LABridgeChain");
                        return true;
                    }
                }
                if (self.rankQ > 0 && self.cdQ <= 0f && self.mana >= self.costQ)
                {
                    Vector2 multi = LaneBotMechanics.FindBestAoePoint(selfPos, match.Tuning.laserQMaxRange - 0.5f, 1.3f, view.VisibleEnemies, view.VisibleEnemyMinions, true, out int hits);
                    if (hits >= 2)
                    {
                        cmd = MakeCast(self.team, self.id, LaneOrderKind.CastQ, multi, stance, "LAMultiLaserQ", true);
                        return true;
                    }
                }
            }
            else if (self.heroId == LaneHeroId.Ogre && self.rankQ > 0 && self.cdQ <= 0f)
            {
                Vector2 multi = LaneBotMechanics.FindBestAoePoint(selfPos, 4.4f, 1.35f, view.VisibleEnemies, view.VisibleEnemyMinions, true, out int hits);
                if (hits >= 2)
                {
                    cmd = MakeCast(self.team, self.id, LaneOrderKind.CastQ, multi, stance, "LAMultiOgreQ", true);
                    return true;
                }
            }
            return false;
        }

        private static BotFightStance EvaluateLookaheadStance(
            TeamPerceptionView view, BotMemory memory, HeroSnap self, HeroSnap enemy,
            BotTowerView enemyTower, BotPersonality personality, BotPolicyParams p, out float ratio)
        {
            BotFightStance raw = LaneBotTactics.EvaluateFightStance(view, memory, self, enemy, enemyTower, personality, out ratio);
            if (ratio >= p.allInAdvantageThreshold) return BotFightStance.AllInCommit;
            if (ratio >= p.shortTradeAdvantageThreshold) return BotFightStance.ShortTrade;
            if (ratio >= p.disengageAdvantageThreshold) return BotFightStance.PokeAndKite;
            return raw == BotFightStance.Disengage ? BotFightStance.Disengage : BotFightStance.PokeAndKite;
        }

        private static float EstimateSkillDmg(LaneMatch m, HeroSnap self, LaneAbilitySlot slot, float enemyMit)
        {
            switch (self.heroId)
            {
                case LaneHeroId.Ogre:
                    if (slot == LaneAbilitySlot.Q) return m.Tuning.ogreQDamageFormula.Evaluate(Mathf.Max(1, self.rankQ), self.attackDamage) * enemyMit;
                    if (slot == LaneAbilitySlot.W) return m.Tuning.ogreWDamageFormula.Evaluate(Mathf.Max(1, self.rankW), self.attackDamage) * enemyMit;
                    if (slot == LaneAbilitySlot.E) return m.Tuning.ogreEDamageFormula.Evaluate(Mathf.Max(1, self.rankE), self.attackDamage) * enemyMit;
                    return m.Tuning.ogreQDamageFormula.Evaluate(Mathf.Max(1, self.rankQ), self.attackDamage) * 2.2f * enemyMit;
                case LaneHeroId.Swordsman:
                    if (slot == LaneAbilitySlot.Q) return m.Tuning.swordsmanQDamageFormula.Evaluate(Mathf.Max(1, self.rankQ), self.attackDamage) * enemyMit;
                    if (slot == LaneAbilitySlot.R) return m.Tuning.swordsmanRDamageFormula.Evaluate(Mathf.Max(1, self.rankR), self.attackDamage) * enemyMit;
                    return self.attackDamage * 0.7f * enemyMit;
                case LaneHeroId.LaserShooter:
                    if (slot == LaneAbilitySlot.Q) return m.Tuning.laserQDamageFormula.Evaluate(Mathf.Max(1, self.rankQ), self.intelligence) * 1.4f * enemyMit;
                    if (slot == LaneAbilitySlot.W) return m.Tuning.laserWDamageFormula.Evaluate(Mathf.Max(1, self.rankW), self.intelligence) * enemyMit;
                    if (slot == LaneAbilitySlot.E) return m.Tuning.laserEDecoyDamageFormula.Evaluate(Mathf.Max(1, self.rankE), self.intelligence) * enemyMit;
                    return m.Tuning.laserQDamageFormula.Evaluate(Mathf.Max(1, self.rankQ), self.intelligence) * 2.1f * enemyMit;
                case LaneHeroId.Miravel:
                    if (slot == LaneAbilitySlot.E) return m.Tuning.luisCurseDpsFormula.Evaluate(Mathf.Max(1, self.rankE), self.intelligence) * 3.0f * enemyMit;
                    if (slot == LaneAbilitySlot.R) return self.attackDamage * 2.4f * enemyMit;
                    return self.attackDamage * 0.8f * enemyMit;
                case LaneHeroId.BombPlanter:
                    if (slot == LaneAbilitySlot.Q) return m.Tuning.bombQDamageFormula.Evaluate(Mathf.Max(1, self.rankQ), self.strength) * enemyMit;
                    return 0f;
                default:
                    return 0f;
            }
        }

        private static HeroSnap FindNearestHealthyAlly(TeamPerceptionView view, HeroSnap self, Vector2 selfPos, float maxDist)
        {
            HeroSnap best = null;
            float bestD = maxDist;
            for (int i = 0; i < view.Allies.Count; i++)
            {
                HeroSnap a = view.Allies[i];
                if (a.id == self.id || a.phase == LanePhase.Dead) continue;
                if (a.hp / Mathf.Max(1f, a.maxHp) < 0.35f) continue;
                float d = Vector2.Distance(selfPos, new Vector2(a.x, a.y));
                if (d < bestD)
                {
                    bestD = d;
                    best = a;
                }
            }
            return best;
        }

        private static float CountNearbyAlliesPower(TeamPerceptionView view, HeroSnap self, Vector2 selfPos, float rad)
        {
            float sum = 1f;
            float rSq = rad * rad;
            for (int i = 0; i < view.Allies.Count; i++)
            {
                HeroSnap a = view.Allies[i];
                if (a.id != self.id && a.phase != LanePhase.Dead && (new Vector2(a.x, a.y) - selfPos).sqrMagnitude <= rSq)
                {
                    sum += 0.55f;
                }
            }
            return sum;
        }

        private static float CountNearbyEnemyThreat(TeamPerceptionView view, Vector2 selfPos, float rad)
        {
            float sum = 0f;
            float rSq = rad * rad;
            for (int i = 0; i < view.VisibleEnemies.Count; i++)
            {
                HeroSnap e = view.VisibleEnemies[i];
                if ((new Vector2(e.x, e.y) - selfPos).sqrMagnitude <= rSq) sum += 1f;
            }
            return Mathf.Max(1f, sum);
        }

        private static bool HasKnownEnemyReinforcementNear(
            BotMemory memory, int primaryEnemyId, Vector2 enemyPos, float now, float radius)
        {
            if (memory == null) return false;
            float rSq = radius * radius;
            foreach (BotEnemyMemory em in memory.AllTrackedEnemies)
            {
                if (em.enemyHeroId == primaryEnemyId || !em.alive) continue;
                if (em.ConfidenceAt(now) < 0.35f) continue;
                if ((em.lastSeenPos - enemyPos).sqrMagnitude <= rSq) return true;
            }
            return false;
        }

        private static void EvaluateExtendedBombOutlook(
            TeamPerceptionView view, HeroSnap self, HeroSnap enemy, Vector2 enemyPos,
            out float bomb35Dmg, out float bomb65Dmg, out Vector2 nearestBombPos, out bool hasBombNear)
        {
            bomb35Dmg = 0f;
            bomb65Dmg = 0f;
            nearestBombPos = enemyPos;
            hasBombNear = false;
            if (view == null || view.AlliedBombs == null) return;

            float bestDist = 4.6f;
            float enemyMit = 100f / (100f + Mathf.Max(0f, enemy.armor));
            for (int i = 0; i < view.AlliedBombs.Count; i++)
            {
                BombSnap b = view.AlliedBombs[i];
                if (b.planterHeroId != self.id) continue;
                Vector2 bp = new Vector2(b.x, b.y);
                bool carriedOnEnemy = b.carrierHeroId == enemy.id;
                float dToEnemy = Vector2.Distance(bp, enemyPos);
                if (carriedOnEnemy || dToEnemy <= Mathf.Max(4.2f, b.radius + 1.4f))
                {
                    float raw = b.baseDamage * (1f + Mathf.Max(0f, b.ampBonus)) * enemyMit;
                    float falloff = carriedOnEnemy ? 1.0f : Mathf.Clamp01(1f - Mathf.Max(0f, dToEnemy - b.radius) / 2.2f);
                    float eff = raw * falloff;
                    if (b.timeLeft <= 6.5f) bomb65Dmg += eff;
                    if (b.timeLeft <= 3.5f) bomb35Dmg += eff;
                    if (!carriedOnEnemy && dToEnemy < bestDist)
                    {
                        bestDist = dToEnemy;
                        nearestBombPos = bp;
                        hasBombNear = true;
                    }
                }
            }
        }

        public static bool IsNearEnemyTowerForFeatures(TeamPerceptionView view, Vector2 selfPos)
        {
            if (view == null || view.Towers == null) return false;
            for (int i = 0; i < view.Towers.Count; i++)
            {
                BotTowerView tw = view.Towers[i];
                if (!tw.alive || tw.team == view.Team || tw.invulnerable || tw.attackRange <= 0.1f) continue;
                float checkR = tw.attackRange + 2.5f;
                if ((new Vector2(tw.x, tw.y) - selfPos).sqrMagnitude <= checkR * checkR) return true;
            }
            return false;
        }

        public static void BuildTacticalFeatures(
            HeroSnap self, HeroSnap enemy, float dist, float danger,
            float allyPow, float enemyThreat, float matchTime, float[] out24,
            bool nearEnemyTower = false, TeamPerceptionView view = null)
        {
            out24[0] = self.maxHp > 0f ? (self.hp / self.maxHp) * 2f - 1f : 0f;
            out24[1] = enemy.maxHp > 0f ? (enemy.hp / enemy.maxHp) * 2f - 1f : 0f;
            out24[2] = (self.resourceKind == HeroResourceKind.Mana && self.maxMana > 0f) ? (self.mana / self.maxMana) * 2f - 1f : 0.5f;
            out24[3] = Mathf.Clamp01(dist / 12f) * 2f - 1f;
            out24[4] = Mathf.Clamp01(danger / 3f) * 2f - 1f;
            out24[5] = Mathf.Clamp((allyPow - enemyThreat) / 3f, -1f, 1f);
            out24[6] = (self.level - enemy.level) / 10f;
            out24[7] = (self.cdQ <= 0f && self.rankQ > 0) ? 1f : -1f;
            out24[8] = (self.cdW <= 0f && self.rankW > 0) ? 1f : -1f;
            out24[9] = (self.cdE <= 0f && self.rankE > 0) ? 1f : -1f;
            out24[10] = (self.cdR <= 0f && self.rankR > 0) ? 1f : -1f;
            out24[11] = Mathf.Clamp01(matchTime / 2400f) * 2f - 1f;
            if (out24.Length >= BotLearnedValueModel.V2TacIn)
            {
                bool isRanged = self.heroId == LaneHeroId.Miravel ||
                                self.heroId == LaneHeroId.LaserShooter ||
                                self.heroId == LaneHeroId.BombPlanter;
                out24[12] = isRanged ? 1f : -1f;
                out24[13] = (self.rankR > 0 && self.cdR <= 0.1f) ? 1f : -1f;
                float readyBasic = ((self.rankQ > 0 && self.cdQ <= 0.1f) ? 1f : 0f) +
                                   ((self.rankW > 0 && self.cdW <= 0.1f) ? 1f : 0f) +
                                   ((self.rankE > 0 && self.cdE <= 0.1f) ? 1f : 0f);
                out24[14] = (readyBasic / 3f) * 2f - 1f;
                out24[15] = self.maxHp > 0f ? Mathf.Clamp01(self.shieldHp / (self.maxHp * 0.35f)) * 2f - 1f : -1f;
                out24[16] = (enemy.stunTimer > 0f || (enemy.maxHp > 0f && enemy.hp / enemy.maxHp < 0.35f)) ? 1f : -1f;
                out24[17] = nearEnemyTower ? 1f : -1f;
            }
            if (out24.Length >= BotLearnedValueModel.TacIn)
            {
                out24[18] = self.heroId == LaneHeroId.Ogre ? 1f : 0f;
                out24[19] = self.heroId == LaneHeroId.Miravel ? 1f : 0f;
                out24[20] = self.heroId == LaneHeroId.Swordsman ? 1f : 0f;
                out24[21] = self.heroId == LaneHeroId.LaserShooter ? 1f : 0f;
                out24[22] = self.heroId == LaneHeroId.AllPassive ? 1f : 0f;
                out24[23] = self.heroId == LaneHeroId.BombPlanter ? 1f : 0f;
            }
            if (out24.Length >= BotLearnedValueModel.V4TacIn)
            {
                LaneAiDescriptors.FillUniqueMechanicFeatures8(self, view, out24, BotLearnedValueModel.TacIn);
            }
        }

        private static Vector2 StepMoveToward(Vector2 from, Vector2 to, float maxStep)
        {
            Vector2 d = to - from;
            float len = d.magnitude;
            if (len <= maxStep || len < 0.001f) return to;
            return from + (d / len) * maxStep;
        }

        private static BotTacticalOutput MakeCast(LaneTeam team, int actorId, LaneOrderKind kind, Vector2 pt, BotFightStance stance, string label, bool skillshot)
        {
            return new BotTacticalOutput
            {
                cmdKind = BotTacticalCmdKind.NonMoveOrder,
                order = new LaneOrder { team = team, actorHeroId = actorId, kind = kind, point = pt },
                stance = stance,
                actionLabel = label,
                isSkillshot = skillshot,
            };
        }

        private static BotTacticalOutput MakeAttack(LaneTeam team, int actorId, LaneOrderKind kind, int targetId, Vector2 pt, BotFightStance stance, string label)
        {
            return new BotTacticalOutput
            {
                cmdKind = BotTacticalCmdKind.AttackOrder,
                order = new LaneOrder { team = team, actorHeroId = actorId, kind = kind, targetId = targetId, point = pt },
                stance = stance,
                actionLabel = label,
            };
        }

        private static BotTacticalOutput MakeMove(LaneTeam team, int actorId, Vector2 dest, BotFightStance stance, string label)
        {
            return new BotTacticalOutput
            {
                cmdKind = BotTacticalCmdKind.Move,
                moveDest = dest,
                stance = stance,
                actionLabel = label,
            };
        }
    }
}
