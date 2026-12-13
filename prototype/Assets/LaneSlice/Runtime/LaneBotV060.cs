using System;
using System.Collections.Generic;
using UnityEngine;

namespace Moba.LaneSlice
{
    /// <summary>
    /// Stage 2 hybrid bot brain controller for BotBrainKind.V060.
    /// Integrates shared FoW team memory, opportunity-cost macro planning, curved polyline routing,
    /// anti-stuck/anti-loop recovery, short-horizon tactical lookahead, accurate predictive CS,
    /// upgraded 6-hero mechanical modules, and all-hero jungle clearing.
    /// Zero cheats: strictly consumes TeamPerceptionView + BotMemory + BotTeamCommBus.
    /// </summary>
    public sealed class LaneBotV060
    {
        private readonly LaneTeam team;
        private readonly int actorHeroId;
        private readonly BotRole role;
        private readonly BotDifficulty difficulty;
        private readonly BotPersonality personality;
        private readonly BotSkillProfile skill;
        private readonly BotTeamCommBus teamComms;
        private readonly BotMemory memory;
        private readonly BotDiagnosticState diagnostics;
        private readonly BotPolicyConfig policyConfig;
        private readonly LaneBotV060Macro macro = new LaneBotV060Macro();
        private readonly BotLookaheadScratch lookaheadScratch = new BotLookaheadScratch();
        private readonly int[] adaptiveBuildPlan = new int[LaneItems.MaxSlots];
        private readonly List<BotPingMessage> diagPingScratch = new List<BotPingMessage>(8);

        private int lastHandledTimingCheckId;
        private float macroAccum = 99f;
        private float decideAccum = 99f;
        private float comboStepAccum;
        private float wardCheckAccum;
        private float reactionDelayRemaining;
        private int lastThreatSignature;
        private bool hasLastMove;
        private Vector2 lastMoveSent;
        private bool hasLastAttackMove;
        private Vector2 lastAttackMoveSent;
        private BotGoalDecision currentDecision;
        private bool hasMacroDecision;
        private bool wasRecalling;
        private float recallInterruptRetreatTimer;

        // Stuck / nav-loop recovery detector
        private Vector2 stuckAnchorPos;
        private bool hasStuckAnchor;
        private float stuckAccum;
        private float detourHoldTimer;
        private Vector2 detourOverrideDest;
        private float miravelREmptyTimer;
        private float dodgeDebounceTimer;
        private float waitTimingStreakSec;
        private float waitTimingCooldownSec;
        private float bombSurviveHoldTimer;
        private float towerRetreatHoldTimer;
        private bool recordedCurrentDeath;
        private float detourSideSign = 1f;
        private Vector2 lastMoveDir;
        private bool hasLastMoveDir;
        private int navReversalCount;
        private float navReversalWindowTimer;
        private float navCommitHoldTimer;
        private float lastNonCombatMoveTime;
        private Vector2 navCommittedDest;
        private bool hasPendingPredSample;
        private int pendingPredEnemyId;
        private float pendingPredEnemyHp;
        private float pendingPredCheckTime;
        private float pendingPredExpectedDmg;
        private float predMaeAccum;
        private int predMaeCount;
        private bool hasShopPlan;
        private int lastShopEvalGold = -1;
        private float lastShopEvalTime = -999f;

        public LaneOrderKind LastOrderIssued { get; private set; }
        public bool LastTickSawVisibleEnemy { get; private set; }
        public int TimingChecksIssuedCount { get; private set; }

        public LaneBotV060(
            LaneTeam team,
            int actorHeroId,
            BotRole role,
            BotDifficulty difficulty,
            BotPersonality personality,
            BotSkillProfile skill,
            BotTeamCommBus teamComms,
            BotMemory memory,
            BotDiagnosticState diagnostics,
            BotPolicyConfig policyConfig)
        {
            this.team = team;
            this.actorHeroId = actorHeroId;
            this.role = role;
            this.difficulty = difficulty;
            this.personality = personality;
            this.skill = skill;
            this.teamComms = teamComms;
            this.memory = memory;
            this.diagnostics = diagnostics;
            this.policyConfig = policyConfig != null ? policyConfig : BotPolicyConfig.DefaultV060();
        }

        public void TickWithView(LaneMatch match, TeamPerceptionView view, float dt)
        {
            if (match == null || view == null || view.GameOver) return;
            HeroSnap self = view.FindAlly(actorHeroId);
            if (self == null) return;

            diagnostics.actorHeroId = self.id;
            diagnostics.heroId = self.heroId;
            diagnostics.lastDecisionTick = view.Tick;
            diagnostics.usedLearnedPolicy = policyConfig.enableLearnedModel && policyConfig.learnedModel != null;

            Vector2 selfPos = new Vector2(self.x, self.y);
            HeroSnap nearestLocalEnemy = FindNearestLocalVisibleEnemy(view, selfPos, 18.0f, out float nearestEnemyDist);
            LastTickSawVisibleEnemy = nearestLocalEnemy != null;

            // 1. Immediate [F] skill checks & L22 primary-max leveling
            TryRespondToTimingChecks(match, view, self);
            if (self.skillPoints > 0)
            {
                LaneAbilitySlot slot = LaneBotBuilds.SelectNextSkillToLevelV060(self, role, match.Tuning);
                if (slot != LaneAbilitySlot.None)
                {
                    match.EnqueueOrApplyOrder(new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.LevelAbility, param = (int)slot });
                }
            }

            bool inFountain = match.Map.IsInFountain(team, selfPos);
            recallInterruptRetreatTimer = Mathf.Max(0f, recallInterruptRetreatTimer - dt);
            if (self.phase == LanePhase.Dead || inFountain)
            {
                if (view.IsStandardMode && !match.Tuning.outerTowerEndsMatch)
                {
                    if (self.starterItemId == 0)
                    {
                        TryBuyStarter(match, view, self);
                    }
                    else
                    {
                        diagnostics.starterBoughtId = self.starterItemId;
                        diagnostics.starterPurchaseSuccess = true;
                        if (string.IsNullOrEmpty(diagnostics.starterSuitabilityReason))
                        {
                            LaneBotAdaptiveShop.SelectOpeningStarter(self.heroId, role, self, true, out string sReason);
                            diagnostics.starterSuitabilityReason = sReason;
                        }
                    }
                }
                if (!hasShopPlan || self.gold != lastShopEvalGold || (view.MatchTime - lastShopEvalTime) >= 1.5f)
                {
                    TryShopNextItem(match, view, self);
                }
            }

            if (self.phase == LanePhase.Dead)
            {
                if (!recordedCurrentDeath)
                {
                    recordedCurrentDeath = true;
                    memory.RecordOwnDeath(selfPos, view.MatchTime);
                }
                hasLastMove = false;
                hasLastAttackMove = false;
                hasStuckAnchor = false;
                stuckAccum = 0f;
                detourHoldTimer = 0f;
                wasRecalling = false;
                recallInterruptRetreatTimer = 0f;
                waitTimingStreakSec = 0f;
                waitTimingCooldownSec = 0f;
                bombSurviveHoldTimer = 0f;
                towerRetreatHoldTimer = 0f;
                hasLastMoveDir = false;
                navReversalCount = 0;
                navReversalWindowTimer = 0f;
                navCommitHoldTimer = 0f;
                return;
            }
            recordedCurrentDeath = false;

            if (wasRecalling && self.phase != LanePhase.Recalling && !inFountain)
            {
                recallInterruptRetreatTimer = 3.0f;
            }
            wasRecalling = self.phase == LanePhase.Recalling;

            if (self.phase == LanePhase.Recalling)
            {
                hasLastMove = false;
                hasLastAttackMove = false;
                if (LaneBotMechanics.HasImmediateRecallThreat(view, selfPos, nearestLocalEnemy, 6.8f))
                {
                    SendMoveIfNeeded(match, self, view.OwnFountainPos);
                }
                return;
            }

            // Ogre R channel feeds rapid Q/W combo queue with predicted intercept aim
            if (self.heroId == LaneHeroId.Ogre && self.phase == LanePhase.Channeling && self.activeSlot == LaneAbilitySlot.R)
            {
                comboStepAccum += dt;
                if (comboStepAccum >= 0.25f && self.rComboCount < match.Tuning.ogreRMaxStrikes && nearestLocalEnemy != null && nearestEnemyDist <= 5.2f)
                {
                    comboStepAccum = 0f;
                    Vector2 aim = LaneBotMechanics.PredictInterceptPoint(
                        match, memory, selfPos, nearestLocalEnemy, 0.30f, 0f, skill, self.id, view.Tick, out _);
                    LaneOrderKind pick = (self.rComboCount % 2 == 0) ? LaneOrderKind.CastQ : LaneOrderKind.CastW;
                    hasLastMove = false;
                    hasLastAttackMove = false;
                    LastOrderIssued = pick;
                    match.EnqueueOrApplyOrder(new LaneOrder { team = team, actorHeroId = self.id, kind = pick, point = aim });
                }
                return;
            }

            // 2. Shared FoW Memory + Adaptive Build Plan + Macro Planning (~2 Hz + instant emergency)
            if (difficulty == BotDifficulty.Beginner)
            {
                memory.Update(view, self, match.Map);
            }
            else
            {
                memory.UpdateWithSharedVision(view, self, match.Map, teamComms);
            }
            macroAccum += dt;
            float hpPct = self.maxHp > 0f ? self.hp / self.maxHp : 1f;
            float macroCadence = difficulty == BotDifficulty.Beginner
                ? 2.20f
                : (difficulty == BotDifficulty.Intermediate ? 0.95f : 0.45f);
            bool needQuickMacro = !hasMacroDecision || hpPct < 0.26f || (inFountain && macroAccum >= 0.18f);
            if (macroAccum >= macroCadence || needQuickMacro)
            {
                if (!hasShopPlan || (Mathf.Abs(self.gold - lastShopEvalGold) >= 350 && (view.MatchTime - lastShopEvalTime) >= 6.0f))
                {
                    LaneBotAdaptiveShop.EvaluateAndSelectShopPlan(
                        match, view, self, memory, role, personality, policyConfig,
                        adaptiveBuildPlan, out BotBuildArchetype arch, out _, out _, out string shopReason);
                    hasShopPlan = true;
                    lastShopEvalGold = self.gold;
                    lastShopEvalTime = view.MatchTime;
                    diagnostics.buildArchetype = arch;
                    diagnostics.nextTargetItemId = LaneBotBuilds.SelectNextTargetAdvancedItem(self, adaptiveBuildPlan);
                    diagnostics.lastShopChoiceReason = shopReason;
                    diagnostics.shopReevaluations++;
                }
                diagnostics.visibleEnemyCount = view.VisibleEnemies.Count;
                diagnostics.knownEnemyCount = memory.KnownActiveEnemyCount(view.MatchTime);
                diagnostics.trackedCampCount = memory.Camps.Count;
                diagnostics.activePingCount = teamComms != null ? teamComms.ActiveCount(view.MatchTime) : 0;

                float macroDt = hasMacroDecision ? macroAccum : dt;
                macroAccum = 0f;
                currentDecision = macro.Evaluate(
                    match, view, memory, teamComms, self, role, personality, policyConfig, adaptiveBuildPlan, macroDt, difficulty);
                hasMacroDecision = true;
                diagnostics.heroDecisionState = FormatHeroDecisionState(self);
                diagnostics.strategicSequencePlan = macro.StrategicSequencePlan;
                diagnostics.localThreatScore = LaneBotMechanics.EvaluateDangerAtPoint(
                    match, view, self, selfPos, FindNearestEnemyTower(view, selfPos));
                if (teamComms != null)
                {
                    teamComms.GetActivePings(view.MatchTime, diagPingScratch);
                    diagnostics.lastPingSummary = diagPingScratch.Count > 0
                        ? $"{diagPingScratch[diagPingScratch.Count - 1].kind}@{diagPingScratch[diagPingScratch.Count - 1].laneId}"
                        : string.Empty;
                }
            }

            diagnostics.currentGoal = macro.CurrentGoal;
            diagnostics.goalScore = macro.CurrentScore;
            diagnostics.goalCommitAge = macro.CommitAge;
            diagnostics.goalSwitchCount = macro.SwitchCount;
            diagnostics.goalTargetPos = macro.CurrentTargetPos;
            diagnostics.lastAbandonReason = macro.LastAbandonReason;
            diagnostics.topUtilitySummary = macro.TopUtilitySummary;
            diagnostics.selectedTargetId = currentDecision.targetId;
            if (self.speed < 0.15f && self.phase == LanePhase.Idle && view.BaseGatesOpen)
            {
                diagnostics.idleTimeSeconds += dt;
            }

            // Track navigation stall / oscillation recovery & dodge debounce
            if (detourHoldTimer > 0f) detourHoldTimer = Mathf.Max(0f, detourHoldTimer - dt);
            if (dodgeDebounceTimer > 0f) dodgeDebounceTimer = Mathf.Max(0f, dodgeDebounceTimer - dt);
            if (waitTimingCooldownSec > 0f) waitTimingCooldownSec = Mathf.Max(0f, waitTimingCooldownSec - dt);
            if (bombSurviveHoldTimer > 0f) bombSurviveHoldTimer = Mathf.Max(0f, bombSurviveHoldTimer - dt);
            if (towerRetreatHoldTimer > 0f) towerRetreatHoldTimer = Mathf.Max(0f, towerRetreatHoldTimer - dt);
            if (navReversalWindowTimer > 0f)
            {
                navReversalWindowTimer = Mathf.Max(0f, navReversalWindowTimer - dt);
                if (navReversalWindowTimer <= 0f) navReversalCount = 0;
            }
            if (navCommitHoldTimer > 0f) navCommitHoldTimer = Mathf.Max(0f, navCommitHoldTimer - dt);
            UpdateStuckDetector(selfPos, self, view, dt);

            if (hasPendingPredSample && view.MatchTime >= pendingPredCheckTime)
            {
                hasPendingPredSample = false;
                for (int i = 0; i < view.VisibleEnemies.Count; i++)
                {
                    HeroSnap pe = view.VisibleEnemies[i];
                    if (pe.id == pendingPredEnemyId && pe.phase != LanePhase.Dead)
                    {
                        float actualDrop = Mathf.Max(0f, pendingPredEnemyHp - pe.hp);
                        predMaeAccum += Mathf.Abs(pendingPredExpectedDmg - actualDrop);
                        predMaeCount++;
                        diagnostics.lookaheadPredSamples = predMaeCount;
                        diagnostics.lookaheadPredDamageMae = predMaeAccum / predMaeCount;
                        break;
                    }
                }
            }

            decideAccum += dt;
            wardCheckAccum += dt;
            UpdateLocalReactionTimer(view, self, selfPos, nearestLocalEnemy, dt);
            float interval = Mathf.Max(0.08f, skill.tacticalIntervalSec);
            if (decideAccum < interval) return;
            decideAccum = 0f;

            ExecuteV060Step(match, view, self, selfPos, inFountain, nearestLocalEnemy, nearestEnemyDist);
        }

        private void UpdateStuckDetector(Vector2 selfPos, HeroSnap self, TeamPerceptionView view, float dt)
        {
            // Only inspect movement stalls after waves/jungle settle AND when actually still far (>2.2u) from target!
            if (!view.BaseGatesOpen || view.MatchTime < 42f || self.phase != LanePhase.Idle ||
                (LastOrderIssued != LaneOrderKind.Move && LastOrderIssued != LaneOrderKind.AttackMove) ||
                !hasLastMove || Vector2.Distance(selfPos, lastMoveSent) <= 2.2f ||
                string.Equals(diagnostics.tacticalAction, "WaitForTiming", StringComparison.Ordinal) ||
                string.Equals(diagnostics.tacticalAction, "AllPassiveStackE", StringComparison.Ordinal))
            {
                hasStuckAnchor = false;
                stuckAccum = 0f;
                return;
            }
            if (!hasStuckAnchor)
            {
                stuckAnchorPos = selfPos;
                hasStuckAnchor = true;
                stuckAccum = 0f;
                return;
            }
            stuckAccum += dt;
            if (stuckAccum >= 1.80f)
            {
                float netMove = Vector2.Distance(selfPos, stuckAnchorPos);
                if (netMove < 0.45f)
                {
                    detourHoldTimer = 1.6f;
                    detourSideSign = ((personality.seed + self.id + view.Tick) & 1) == 0 ? 1f : -1f;
                    detourOverrideDest = Vector2.zero;
                }
                stuckAnchorPos = selfPos;
                stuckAccum = 0f;
            }
        }

        private void UpdateLocalReactionTimer(TeamPerceptionView view, HeroSnap self, Vector2 selfPos, HeroSnap nearestLocalEnemy, float dt)
        {
            int sig = 0;
            if (nearestLocalEnemy != null && Vector2.Distance(selfPos, new Vector2(nearestLocalEnemy.x, nearestLocalEnemy.y)) <= 16.0f)
            {
                sig = nearestLocalEnemy.id * 37 + (int)nearestLocalEnemy.activeSlot * 7 + (int)nearestLocalEnemy.phase;
            }
            for (int i = 0; i < view.VisibleMonsters.Count; i++)
            {
                MonsterSnap mon = view.VisibleMonsters[i];
                if (mon.slamWindup && (new Vector2(mon.x, mon.y) - selfPos).sqrMagnitude <= 81f)
                {
                    sig ^= 0x4001;
                    break;
                }
            }
            if (sig != 0 && sig != lastThreatSignature)
            {
                float sampled = LaneBotDifficulty.SampleReactionDelay(skill, personality.seed + self.id, view.Tick);
                reactionDelayRemaining = Mathf.Max(reactionDelayRemaining, sampled);
            }
            lastThreatSignature = sig;
            if (reactionDelayRemaining > 0f)
            {
                reactionDelayRemaining = Mathf.Max(0f, reactionDelayRemaining - dt);
            }
        }

        private void ExecuteV060Step(
            LaneMatch match, TeamPerceptionView view, HeroSnap self, Vector2 selfPos,
            bool inFountain, HeroSnap enemy, float enemyDist)
        {
            if (view.IsStandardMode && !view.BaseGatesOpen) return;

            // Recover immediately if displacement/unit-separation pushed hero onto unwalkable static edge.
            // Push strictly deeper into static-walkable space and issue Move directly (bypassing SendMoveIfNeeded stop radius).
            if (!self.bombWJumping && self.phase != LanePhase.BarricadeRun && self.phase != LanePhase.ExecuteDash &&
                match.Map.NavGrid != null && !match.Map.NavGrid.IsStaticWalkable(selfPos))
            {
                Vector2 recover = match.Map.NearestWalkable(selfPos, false, false);
                Vector2 retreatFallback = team == LaneTeam.Blue ? Vector2.left : Vector2.right;
                Vector2 outDir = (recover - selfPos).sqrMagnitude > 0.0001f
                    ? (recover - selfPos).normalized
                    : ((view.OwnFountainPos - selfPos).sqrMagnitude > 0.0001f ? (view.OwnFountainPos - selfPos).normalized : retreatFallback);
                Vector2 deep = recover + outDir * 1.6f;
                if (match.Map.NavGrid.IsStaticWalkable(deep))
                {
                    recover = deep;
                }
                lastMoveSent = recover;
                hasLastMove = true;
                hasLastAttackMove = false;
                LastOrderIssued = LaneOrderKind.Move;
                match.EnqueueOrApplyOrder(new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.Move, point = recover });
                return;
            }

            float hpPct = self.maxHp > 0f ? self.hp / self.maxHp : 1f;
            BotTowerView enemyTower = FindNearestEnemyTower(view, selfPos);
            HeroSnap nearestEnemy = enemy;
            float nearestEnemyDist = enemyDist;
            if (difficulty != BotDifficulty.Beginner)
            {
                HeroSnap combatEnemy = SelectBestCombatTarget(view, self, selfPos, enemyTower, hpPct, 16.0f, out float combatEnemyDist);
                if (combatEnemy != null)
                {
                    enemy = combatEnemy;
                    enemyDist = combatEnemyDist;
                }
            }
            bool enemyVisible = enemy != null;
            Vector2 enemyPos = enemyVisible ? new Vector2(enemy.x, enemy.y) : currentDecision.targetPos;
            bool allowTowerDive = false;
            if (enemyVisible)
            {
                float eHpPctDive = enemy.hp / Mathf.Max(1f, enemy.maxHp);
                bool hasTankMinion = enemyTower != null && enemyTower.alive &&
                    LaneBotMechanics.HasHealthyAlliedMinionUnderTower(view, new Vector2(enemyTower.x, enemyTower.y), enemyTower.attackRange, 140f);
                allowTowerDive = (hasTankMinion && (eHpPctDive < 0.30f || enemy.hp <= 220f) && hpPct > 0.48f && enemyDist <= 7.5f) ||
                                 (eHpPctDive < 0.22f && enemy.hp <= 170f && hpPct > 0.62f && enemyDist <= 5.2f);
            }

            // Miravel R channel: hold ONLY if useful/safe; cancel immediately if low HP, high danger, or no enemies near Sanctum!
            if (self.heroId == LaneHeroId.Miravel && self.phase == LanePhase.Channeling && self.activeSlot == LaneAbilitySlot.R)
            {
                bool dangerHigh = LaneBotMechanics.EvaluateDangerAtPoint(match, view, self, selfPos, enemyTower) >= 2.2f;
                bool empty = enemy == null || enemyDist > match.Tuning.luisRRadius + 2.5f;
                miravelREmptyTimer = empty ? miravelREmptyTimer + skill.tacticalIntervalSec : 0f;
                if (hpPct < 0.28f || dangerHigh || miravelREmptyTimer >= 0.9f)
                {
                    miravelREmptyTimer = 0f;
                    diagnostics.tacticalAction = "MiravelRCancelSafe";
                    SendMoveIfNeeded(match, self, view.OwnFountainPos);
                }
                return;
            }
            miravelREmptyTimer = 0f;

            if (currentDecision.goal == BotMacroGoalKind.Shop)
            {
                if (!inFountain) SendMoveIfNeeded(match, self, view.OwnFountainPos);
                return;
            }

            if (currentDecision.goal == BotMacroGoalKind.Recall)
            {
                if (!inFountain && recallInterruptRetreatTimer <= 0f &&
                    LaneBotMechanics.IsSafeToChannelRecall(view, self, selfPos, enemyTower, enemyVisible, enemyDist))
                {
                    SendNonMoveOrder(match, new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.Recall });
                    return;
                }
                SendMoveWithRecovery(match, self, selfPos, view.OwnFountainPos);
                return;
            }

            if (currentDecision.goal == BotMacroGoalKind.Retreat)
            {
                diagnostics.tacticalAction = "Retreat";
                Vector2 retreatTarget = currentDecision.targetPos.sqrMagnitude > 0.01f ? currentDecision.targetPos : view.OwnFountainPos;
                SendMoveWithRecovery(match, self, selfPos, retreatTarget);
                return;
            }

            // Immediate unsafe tower step-out guard
            if (enemyTower != null && enemyTower.alive && enemyTower.attackRange > 0.1f && !allowTowerDive)
            {
                Vector2 tPos = new Vector2(enemyTower.x, enemyTower.y);
                float distToTower = Vector2.Distance(selfPos, tPos);
                bool towerTargetingMe = enemyTower.visibleTargetId == self.id;
                bool unsafeInside = distToTower <= enemyTower.attackRange + 0.9f &&
                    !LaneBotMechanics.HasHealthyAlliedMinionUnderTower(view, tPos, enemyTower.attackRange, 140f);
                if (towerTargetingMe || unsafeInside)
                {
                    towerRetreatHoldTimer = 1.2f;
                    Vector2 dirHome = (view.OwnFountainPos - tPos).sqrMagnitude > 0.01f
                        ? (view.OwnFountainPos - tPos).normalized
                        : (team == LaneTeam.Blue ? Vector2.left : Vector2.right);
                    Vector2 safeSpot = match.Map.ClampInsideLane(tPos + dirHome * (enemyTower.attackRange + 2.6f));
                    SendMoveWithRecovery(match, self, selfPos, safeSpot);
                    return;
                }
            }

            // Preserve active windup / Hit-2 FIRST (before dodging/orb-picking/warding!)
            if (LaneBotMechanics.ShouldPreserveActiveAnimation(self, skill, hpPct, urgentDodge: false))
            {
                diagnostics.windupsPreserved++;
                diagnostics.tacticalAction = "PreserveWindup";
                return;
            }

            // Evaluate local dodging BEFORE non-combat errands (ward/orb), with micro-oscillation debounce + static-walkable guard
            float hereDangerNow = LaneBotMechanics.EvaluateDangerAtPoint(match, view, self, selfPos, enemyTower);
            bool holdingPassiveE = string.Equals(diagnostics.tacticalAction, "AllPassiveStackE", StringComparison.Ordinal);
            int activePassiveBuffs = self.heroId == LaneHeroId.AllPassive
                ? ((self.passiveQBuffTimer > 0f ? 1 : 0) + (self.passiveWBuffTimer > 0f ? 1 : 0) +
                   (self.passiveEBuffTimer > 0f ? 1 : 0) + (self.passiveRBuffTimer > 0f ? 1 : 0))
                : 0;
            bool allPassiveCommitAwaken = self.heroId == LaneHeroId.AllPassive && hpPct > 0.36f &&
                (self.passiveAwakened || (self.passiveRBuffTimer > 0.4f && activePassiveBuffs >= 2) || activePassiveBuffs >= 3);
            if (reactionDelayRemaining <= 0f &&
                (!holdingPassiveE || hereDangerNow >= 1.60f) &&
                (!allPassiveCommitAwaken || hereDangerNow >= 1.95f) &&
                (dodgeDebounceTimer <= 0f || hereDangerNow >= 1.85f) &&
                LaneBotMechanics.TryFindBestDodgeMove(
                    match, view, self, enemy, enemyTower, view.OwnFountainPos, skill,
                    personality.seed + self.id, out Vector2 dodgeDest, out float dodgeGain) &&
                (dodgeGain >= 0.35f || hereDangerNow >= 1.85f) &&
                !LaneBotMechanics.ShouldPreserveActiveAnimation(self, skill, hpPct, urgentDodge: true))
            {
                if (match.Map.NavGrid != null && !match.Map.NavGrid.IsStaticWalkable(dodgeDest))
                {
                    dodgeDest = match.Map.NearestWalkable(dodgeDest, false, false);
                }
                if (Vector2.Distance(selfPos, dodgeDest) >= 1.1f)
                {
                    dodgeDebounceTimer = 0.65f;
                    diagnostics.dodgesAttempted++;
                    diagnostics.tacticalAction = "DodgeDanger";
                    SendMoveWithRecovery(match, self, selfPos, dodgeDest);
                    return;
                }
            }

            // Bomb carrier anti-clumping spread rule: if carrying enemy delayed bomb near detonation, step away from allies!
            if (TryFindEnemyCarriedBombEscape(view, self, selfPos, out Vector2 bombSpreadDest))
            {
                diagnostics.tacticalAction = "SpreadCarriedBomb";
                SendMoveWithRecovery(match, self, selfPos, match.Map.ClampInsideLane(bombSpreadDest));
                return;
            }

            // Contest Objective
            if (currentDecision.goal == BotMacroGoalKind.ContestObjective)
            {
                float dObj = Vector2.Distance(selfPos, currentDecision.targetPos);
                if (dObj > 3.5f)
                {
                    SendMoveWithRecovery(match, self, selfPos, currentDecision.targetPos);
                    return;
                }
                MonsterSnap objMon = FindClosestVisibleMonster(view, selfPos, 10f);
                if (objMon != null && (!enemyVisible || enemyDist > 5.0f))
                {
                    EngageMonsterV060(match, view, self, selfPos, objMon);
                    return;
                }
                if (!enemyVisible || enemyDist > 6.5f)
                {
                    if (dObj > 1.2f)
                    {
                        SendMoveWithRecovery(match, self, selfPos, currentDecision.targetPos);
                    }
                    else if (self.speed > 0.12f || LastOrderIssued == LaneOrderKind.Move || LastOrderIssued == LaneOrderKind.AttackMove)
                    {
                        diagnostics.tacticalAction = "ContestObjectiveHold";
                        SendNonMoveOrder(match, new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.Stop });
                    }
                    return;
                }
            }

            // Safe Own-Orb / Enemy-Orb-Denial pickup ONLY (Fixes Root Cause #1: allies never stand paralyzed on friendly orbs!)
            if (TryStepOnOrbV060(view, self, selfPos, enemyTower, enemyVisible, enemyDist, hpPct, out Vector2 orbPos))
            {
                SendMoveWithRecovery(match, self, selfPos, orbPos);
                return;
            }

            // Ward goal & safe opportunistic warding
            if (currentDecision.goal == BotMacroGoalKind.Ward && view.IsStandardMode && self.wardCharges > 0)
            {
                float dWard = Vector2.Distance(selfPos, currentDecision.targetPos);
                if (dWard <= 7.5f)
                {
                    wardCheckAccum = 0f;
                    bool wantSentry = self.wardCharges >= 2 && view.VisibleEnemyWards.Count == 0;
                    SendNonMoveOrder(match, new LaneOrder
                    {
                        team = team,
                        actorHeroId = self.id,
                        kind = wantSentry ? LaneOrderKind.PlaceSentryWard : LaneOrderKind.PlaceObserverWard,
                        point = currentDecision.targetPos,
                    });
                    return;
                }
                SendMoveWithRecovery(match, self, selfPos, currentDecision.targetPos);
                return;
            }

            if (wardCheckAccum >= 3.0f && view.IsStandardMode && self.wardCharges > 0 && hpPct >= 0.55f &&
                Vector2.Distance(selfPos, view.OwnFountainPos) > 22f && (!enemyVisible || enemyDist > 7.5f))
            {
                wardCheckAccum = 0f;
                Vector2 bushPt = FindNearbyUnwardedBush(match, view, selfPos);
                if (Vector2.Distance(selfPos, bushPt) <= 6.2f && !IsUnsafeTowerZone(view, self, enemyTower, bushPt))
                {
                    bool wantSentry = self.wardCharges >= 2 && view.VisibleEnemyWards.Count == 0;
                    SendNonMoveOrder(match, new LaneOrder
                    {
                        team = team,
                        actorHeroId = self.id,
                        kind = wantSentry ? LaneOrderKind.PlaceSentryWard : LaneOrderKind.PlaceObserverWard,
                        point = bushPt,
                    });
                    return;
                }
            }

            // Counter-ward when not under hero pressure
            if (view.VisibleEnemyWards.Count > 0 && self.heroId != LaneHeroId.Ogre && (!enemyVisible || enemyDist > 6.5f))
            {
                WardSnap ew = view.VisibleEnemyWards[0];
                if (Vector2.Distance(selfPos, new Vector2(ew.x, ew.y)) <= 6.2f)
                {
                    SendAttackOrderIfNeeded(match, self, new LaneOrder
                    {
                        team = team,
                        actorHeroId = self.id,
                        kind = LaneOrderKind.AttackWard,
                        targetId = ew.id,
                        point = new Vector2(ew.x, ew.y),
                    });
                    return;
                }
            }

            // Jungler farm / invade / pre-60s patrol (never ignore close visible enemy fighters or lane-assist goals!)
            MonsterSnap nearMon = BotRoleUtil.IsJungler(role)
                ? LaneBotMechanics.SelectBestJungleTarget(view, self, selfPos, 14f)
                : null;
            bool activeJungleGoal = nearMon != null ||
                string.Equals(currentDecision.laneId, "SafeJungle", StringComparison.Ordinal) ||
                string.Equals(currentDecision.laneId, "AdvancedJungle", StringComparison.Ordinal) ||
                string.Equals(currentDecision.laneId, "Jungle", StringComparison.Ordinal) ||
                currentDecision.goal == BotMacroGoalKind.Regroup;
            if (BotRoleUtil.IsJungler(role) &&
                (!enemyVisible || enemyDist > 13.0f) &&
                activeJungleGoal &&
                (currentDecision.goal == BotMacroGoalKind.Farm ||
                 currentDecision.goal == BotMacroGoalKind.Invade ||
                 currentDecision.goal == BotMacroGoalKind.Roam ||
                 currentDecision.goal == BotMacroGoalKind.Regroup))
            {
                if (reactionDelayRemaining <= 0f &&
                    LaneBotMechanics.HasNearbySlamTelegraph(view, selfPos, out Vector2 slamEscape) &&
                    LaneBotDifficulty.DeterministicUnitFloat(personality.seed + self.id, view.Tick / 3, 29) <= skill.dodgeConsistency)
                {
                    Vector2 safeSlam = match.Map.ClampInsideLane(slamEscape);
                    if (match.Map.IsWalkable(safeSlam))
                    {
                        diagnostics.dodgesAttempted++;
                        diagnostics.tacticalAction = "DodgeMonsterSlam";
                        SendMoveWithRecovery(match, self, selfPos, safeSlam);
                        return;
                    }
                }

                if (nearMon != null)
                {
                    if (self.heroId == LaneHeroId.AllPassive && self.rankE >= 1 && !self.passiveAwakened &&
                        self.passiveWBuffTimer > 1.2f && self.passiveEBuffTimer <= 0.1f && self.passiveEStacks < 3 &&
                        hpPct > 0.45f && Vector2.Distance(selfPos, new Vector2(nearMon.x, nearMon.y)) > 2.6f)
                    {
                        diagnostics.tacticalAction = "AllPassiveStackE";
                        SendNonMoveOrder(match, new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.Stop });
                        return;
                    }
                    diagnostics.tacticalAction = "JungleClearV060";
                    EngageMonsterV060(match, view, self, selfPos, nearMon);
                    return;
                }
                if (!enemyVisible && Vector2.Distance(selfPos, currentDecision.targetPos) > 1.8f)
                {
                    SendMoveWithRecovery(match, self, selfPos, currentDecision.targetPos);
                    return;
                }
                if (!enemyVisible)
                {
                    if (self.speed > 0.15f || LastOrderIssued == LaneOrderKind.Move || LastOrderIssued == LaneOrderKind.AttackMove)
                    {
                        SendNonMoveOrder(match, new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.Stop });
                    }
                    return;
                }
            }

            // Support ProtectAlly comfortable hold when guarding near carry without local enemy pressure
            if (currentDecision.goal == BotMacroGoalKind.ProtectAlly && !enemyVisible &&
                Vector2.Distance(selfPos, currentDecision.targetPos) <= 3.2f)
            {
                diagnostics.tacticalAction = "ProtectAllyHold";
                if (self.speed > 0.15f || LastOrderIssued == LaneOrderKind.Move || LastOrderIssued == LaneOrderKind.AttackMove)
                {
                    SendNonMoveOrder(match, new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.Stop });
                }
                return;
            }

            // Macro travel (curved route when far from goal & no local enemy here)
            if (!enemyVisible &&
                (currentDecision.goal == BotMacroGoalKind.Gank ||
                 currentDecision.goal == BotMacroGoalKind.Countergank ||
                 currentDecision.goal == BotMacroGoalKind.Defend ||
                 currentDecision.goal == BotMacroGoalKind.ProtectAlly ||
                 currentDecision.goal == BotMacroGoalKind.Regroup) &&
                Vector2.Distance(selfPos, currentDecision.targetPos) > 7.5f)
            {
                Vector2 wp = LaneBotV060Macro.ComputeCurvedLanePoint(match, currentDecision.laneId, selfPos, currentDecision.targetPos);
                Vector2 movePt = LaneBotMechanics.TryComputeBarricadeDetour(match, view, self.id, selfPos, wp, out Vector2 detourTravel)
                    ? detourTravel : wp;
                SendMoveWithRecovery(match, self, selfPos, movePt);
                return;
            }

            // Siege structures cleanly (matches Macro 65 HP tanking threshold!)
            if (currentDecision.goal == BotMacroGoalKind.Siege)
            {
                BotTowerView siegeTarget = FindStructureById(view, currentDecision.targetId);
                if (siegeTarget == null || !siegeTarget.alive || siegeTarget.invulnerable)
                {
                    siegeTarget = enemyTower != null && enemyTower.alive && !enemyTower.invulnerable ? enemyTower : null;
                }
                if (siegeTarget != null)
                {
                    Vector2 tPos = new Vector2(siegeTarget.x, siegeTarget.y);
                    bool isNonShooting = siegeTarget.attackRange <= 0.1f;
                    float approachRange = isNonShooting ? 12.0f : 6.8f;
                    float distToStruct = Vector2.Distance(selfPos, tPos);
                    if (!IsAnyEnemyShootingTowerUnsafe(view, self, tPos) &&
                        distToStruct <= approachRange &&
                        (isNonShooting || !enemyVisible || enemyDist > 5.5f) &&
                        self.heroId != LaneHeroId.Ogre)
                    {
                        diagnostics.selectedTargetId = siegeTarget.id;
                        diagnostics.tacticalAction = $"Siege_{siegeTarget.structureKind}";
                        SendAttackOrderIfNeeded(match, self, new LaneOrder
                        {
                            team = team,
                            actorHeroId = self.id,
                            kind = LaneOrderKind.AttackTower,
                            targetId = siegeTarget.id,
                            point = tPos,
                        });
                        return;
                    }
                    if (self.heroId == LaneHeroId.Ogre && !IsAnyEnemyShootingTowerUnsafe(view, self, tPos) &&
                        (isNonShooting || !enemyVisible || enemyDist > 4.5f))
                    {
                        if (distToStruct > 3.2f)
                        {
                            SendMoveWithRecovery(match, self, selfPos, tPos);
                            return;
                        }
                        if (self.rankE >= 1 && self.cdE <= 0f)
                        {
                            diagnostics.tacticalAction = "OgreSiegeE";
                            SendNonMoveOrder(match, new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.CastE, point = tPos });
                            return;
                        }
                        if (self.rankW >= 1 && self.cdW <= 0f)
                        {
                            diagnostics.tacticalAction = "OgreSiegeW";
                            SendNonMoveOrder(match, new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.CastW, point = tPos });
                            return;
                        }
                        if (self.rankQ >= 1 && self.cdQ <= 0f)
                        {
                            diagnostics.tacticalAction = "OgreSiegeQ";
                            SendNonMoveOrder(match, new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.CastQ, point = tPos });
                            return;
                        }
                    }
                }
            }

            // Active Defend wave-clear: immediately clear enemy minions besieging an allied structure
            if (currentDecision.goal == BotMacroGoalKind.Defend && (!enemyVisible || enemyDist > 5.0f))
            {
                MinionSnap siegeMinion = null;
                float bestMinD = float.MaxValue;
                for (int i = 0; i < view.VisibleEnemyMinions.Count; i++)
                {
                    MinionSnap em = view.VisibleEnemyMinions[i];
                    Vector2 mp = new Vector2(em.x, em.y);
                    if (Vector2.Distance(mp, currentDecision.targetPos) <= 10.5f)
                    {
                        float ds = Vector2.Distance(selfPos, mp);
                        if (ds < bestMinD)
                        {
                            bestMinD = ds;
                            siegeMinion = em;
                        }
                    }
                }
                if (siegeMinion != null)
                {
                    Vector2 mp = new Vector2(siegeMinion.x, siegeMinion.y);
                    diagnostics.tacticalAction = "DefendWaveClear";
                    if (self.heroId == LaneHeroId.Ogre)
                    {
                        if (bestMinD <= 2.4f && self.rankE >= 1 && self.cdE <= 0f)
                        {
                            SendNonMoveOrder(match, new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.CastE, point = mp });
                            return;
                        }
                        if (bestMinD <= 4.3f && self.rankQ >= 1 && self.cdQ <= 0f)
                        {
                            SendNonMoveOrder(match, new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.CastQ, point = mp });
                            return;
                        }
                        SendMoveWithRecovery(match, self, selfPos, mp);
                        return;
                    }
                    SendAttackOrderIfNeeded(match, self, new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.AttackMinion, targetId = siegeMinion.id, point = mp });
                    return;
                }
            }

            // Smart Support last-hit etiquette
            bool suppressLastHits = false;
            if (role == BotRole.Support)
            {
                for (int i = 0; i < view.Allies.Count; i++)
                {
                    HeroSnap a = view.Allies[i];
                    if (a.id == self.id || a.phase == LanePhase.Dead || a.phase == LanePhase.Recalling) continue;
                    if (Vector2.Distance(selfPos, new Vector2(a.x, a.y)) <= 7.2f)
                    {
                        suppressLastHits = true;
                        break;
                    }
                }
            }

            // Predictive last-hit scan (accurate targeting + attack recover delay!)
            bool enemyContested = enemyVisible && nearestEnemyDist <= 9.5f;
            BotLastHitResult lastHit = EvaluatePredictiveLastHitV060(
                match, view, self, enemyTower, currentDecision.goal, suppressLastHits, enemyContested, 7.6f, skill);
            if (lastHit.action == BotLastHitAction.WaitForTiming)
            {
                waitTimingStreakSec += Mathf.Max(0.08f, skill.tacticalIntervalSec);
                if (waitTimingStreakSec >= 2.6f)
                {
                    waitTimingStreakSec = 0f;
                    waitTimingCooldownSec = 1.2f;
                    lastHit.action = BotLastHitAction.None;
                }
            }
            else
            {
                waitTimingStreakSec = 0f;
            }

            Vector2 advanceFallback = currentDecision.targetPos.sqrMagnitude > 0.01f
                ? currentDecision.targetPos
                : LaneBotV060Macro.ComputeCurvedLanePoint(match, BotRoleUtil.PreferredLaneId(role, match.Tuning.matchMode), selfPos, view.EnemyFountainPos);

            // Short-horizon Tactical Lookahead when an enemy hero is present locally in fight/skirmish distance
            BotTacticalOutput tac = default;
            bool usedDirectLookahead = false;
            BotFightStance? stanceOverride = null;
            bool apCommitAwaken = self.heroId == LaneHeroId.AllPassive && hpPct > 0.34f &&
                (self.passiveAwakened || (self.passiveRBuffTimer > 0.4f && activePassiveBuffs >= 2) || activePassiveBuffs >= 3);
            bool gankAssistGoal = currentDecision.goal == BotMacroGoalKind.Countergank ||
                                  currentDecision.goal == BotMacroGoalKind.Gank ||
                                  currentDecision.goal == BotMacroGoalKind.ProtectAlly;
            bool runLookahead = enemyVisible && !apCommitAwaken &&
                (enemyDist <= (gankAssistGoal ? 13.5f : 9.2f) || (enemyDist <= 11.8f && (hpPct < 0.72f || enemy.hp < enemy.maxHp * 0.72f)));
            if (runLookahead &&
                LaneBotLookahead.TryPlanBestTacticalAction(
                    match, view, memory, self, enemy, enemyTower, currentDecision, skill, personality,
                    policyConfig, lookaheadScratch, lastHit, suppressLastHits, advanceFallback,
                    out BotLookaheadDirective laDirective, out BotFightStance laStance,
                    out BotTacticalOutput laCmd, out float laScore, out string laLabel, out float laMs))
            {
                diagnostics.lookaheadEvaluations++;
                diagnostics.lookaheadTotalMs += laMs;
                diagnostics.lookaheadBestPlan = laLabel;
                diagnostics.lookaheadBestScore = laScore;
                if (!hasPendingPredSample && lookaheadScratch != null && laScore > -10f)
                {
                    hasPendingPredSample = true;
                    pendingPredEnemyId = enemy.id;
                    pendingPredEnemyHp = enemy.hp;
                    pendingPredCheckTime = view.MatchTime + 1.2f;
                    pendingPredExpectedDmg = lookaheadScratch.lastExpectedDamageDealt;
                }
                if (laDirective == BotLookaheadDirective.DirectOrder)
                {
                    tac = laCmd;
                    usedDirectLookahead = true;
                }
                else if (laDirective == BotLookaheadDirective.CommitCombo || laDirective == BotLookaheadDirective.TradeAndPoke)
                {
                    stanceOverride = laStance;
                }
            }

            if (!usedDirectLookahead)
            {
                tac = ExecuteKitStepV060(
                    match, view, self, selfPos, enemy, enemyTower, enemyDist, allowTowerDive, lastHit, suppressLastHits, advanceFallback, stanceOverride);
            }

            diagnostics.tacticalAction = tac.actionLabel ?? string.Empty;
            if (tac.isSkillshot) diagnostics.skillshotsCast++;

            DispatchTacticalOutput(match, view, self, selfPos, tac);
        }

        private void DispatchTacticalOutput(LaneMatch match, TeamPerceptionView view, HeroSnap self, Vector2 selfPos, BotTacticalOutput tac)
        {
            switch (tac.cmdKind)
            {
                case BotTacticalCmdKind.NonMoveOrder:
                    SendNonMoveOrder(match, tac.order);
                    break;
                case BotTacticalCmdKind.AttackOrder:
                    if (tac.order.kind == LaneOrderKind.AttackMinion) diagnostics.lastHitAttempts++;
                    SendAttackOrderIfNeeded(match, self, tac.order);
                    break;
                case BotTacticalCmdKind.Move:
                {
                    Vector2 dest = LaneBotMechanics.TryComputeBarricadeDetour(match, view, self.id, selfPos, tac.moveDest, out Vector2 detour)
                        ? detour : tac.moveDest;
                    SendMoveWithRecovery(match, self, selfPos, dest);
                    break;
                }
                case BotTacticalCmdKind.AttackMove:
                {
                    Vector2 dest = LaneBotMechanics.TryComputeBarricadeDetour(match, view, self.id, selfPos, tac.moveDest, out Vector2 detour)
                        ? detour : tac.moveDest;
                    if (detour != tac.moveDest && LaneBotMechanics.IsPointNearFailedEnemyBarricade(view, self.id, selfPos, 1.4f))
                    {
                        SendMoveWithRecovery(match, self, selfPos, detour);
                    }
                    else
                    {
                        if (match.Map != null && (match.Map.NavGrid != null ? !match.Map.NavGrid.IsStaticWalkable(dest) : !match.Map.IsWalkable(dest)))
                        {
                            dest = match.Map.NearestWalkable(dest, false, false);
                        }
                        SendAttackMoveIfNeeded(match, view, self, dest);
                    }
                    break;
                }
            }
        }

        // -------------------------------------------------------------------------
        // All-6-Hero Upgraded Mechanical Modules (Standalone + Lookahead Fallback)
        // -------------------------------------------------------------------------
        private BotTacticalOutput ExecuteKitStepV060(
            LaneMatch match, TeamPerceptionView view, HeroSnap self, Vector2 selfPos, HeroSnap enemy,
            BotTowerView enemyTower, float enemyDist, bool allowDive, BotLastHitResult lastHit,
            bool suppressLastHits, Vector2 advanceFallback, BotFightStance? stanceOverride = null)
        {
            bool enemyVisible = enemy != null;
            Vector2 enemyPos = enemyVisible ? new Vector2(enemy.x, enemy.y) : advanceFallback;
            bool enemyUnderUnsafeTower = !allowDive && LaneBotMechanics.IsUnsafeTowerPoint(view, self.id, enemyTower, enemyPos);
            float hpPct = self.maxHp > 0f ? self.hp / self.maxHp : 1f;
            BotFightStance stance = stanceOverride.HasValue
                ? stanceOverride.Value
                : (enemyVisible
                    ? LaneBotTactics.EvaluateFightStance(view, memory, self, enemy, enemyTower, personality, out _)
                    : BotFightStance.PokeAndKite);

            switch (self.heroId)
            {
                case LaneHeroId.Ogre:
                    return ExecuteOgreV060(match, view, self, selfPos, enemy, enemyPos, enemyVisible, enemyDist, enemyTower, enemyUnderUnsafeTower, stance, lastHit, allowDive, advanceFallback);
                case LaneHeroId.Miravel:
                    return ExecuteMiravelV060(match, view, self, selfPos, enemy, enemyPos, enemyVisible, enemyDist, enemyTower, hpPct, stance, lastHit, allowDive, suppressLastHits, advanceFallback);
                case LaneHeroId.Swordsman:
                    return ExecuteSwordsmanV060(match, view, self, selfPos, enemy, enemyPos, enemyVisible, enemyDist, enemyTower, enemyUnderUnsafeTower, stance, lastHit, allowDive, suppressLastHits, advanceFallback);
                case LaneHeroId.LaserShooter:
                    return ExecuteLaserV060(match, view, self, selfPos, enemy, enemyPos, enemyVisible, enemyDist, enemyTower, enemyUnderUnsafeTower, stance, lastHit, allowDive, suppressLastHits, advanceFallback);
                case LaneHeroId.AllPassive:
                    return ExecuteAllPassiveV060(match, view, self, selfPos, enemy, enemyPos, enemyVisible, enemyDist, enemyTower, enemyUnderUnsafeTower, hpPct, stance, lastHit, allowDive, suppressLastHits, advanceFallback);
                case LaneHeroId.BombPlanter:
                    return ExecuteBombPlanterV060(match, view, self, selfPos, enemy, enemyPos, enemyVisible, enemyDist, enemyTower, enemyUnderUnsafeTower, hpPct, stance, lastHit, allowDive, suppressLastHits, advanceFallback);
                default:
                    return MakeAttackMove(advanceFallback, stance, "Advance");
            }
        }

        private BotTacticalOutput ExecuteOgreV060(
            LaneMatch match, TeamPerceptionView view, HeroSnap self, Vector2 selfPos, HeroSnap enemy, Vector2 enemyPos,
            bool enemyVisible, float enemyDist, BotTowerView enemyTower, bool enemyUnderUnsafeTower, BotFightStance stance,
            BotLastHitResult lastHit, bool allowDive, Vector2 advanceFallback)
        {
            float windSpd = Mathf.Max(0.5f, self.ogreWindupSpeed);
            if (enemyVisible && !enemyUnderUnsafeTower)
            {
                if (self.rankR >= 1 && self.cdR <= 0f && enemyDist <= 3.7f &&
                    (enemy.stunTimer > 0.1f || enemy.slowTimer > 0.1f || enemyDist <= 2.7f ||
                     (stance == BotFightStance.AllInCommit && enemy.hp / Mathf.Max(1f, enemy.maxHp) < 0.72f)))
                {
                    Vector2 predR = LaneBotMechanics.PredictInterceptPoint(
                        match, memory, selfPos, enemy, match.Tuning.ogreRFastWindup / windSpd, 0f, skill, self.id, view.Tick, out _);
                    return MakeCast(LaneOrderKind.CastR, predR, BotFightStance.AllInCommit, "OgreRCommit", true);
                }

                float eCastRange = self.ogreERadius > 0.5f ? self.ogreERadius - 0.15f : 2.15f;
                if (self.rankE >= 1 && self.cdE <= 0f && enemyDist <= Mathf.Max(1.8f, eCastRange))
                {
                    return MakeCast(LaneOrderKind.CastE, enemyPos, stance, "OgreEStomp", true);
                }

                if (self.rankW >= 1 && self.cdW <= 0f && enemyDist <= 2.95f)
                {
                    Vector2 aimW = LaneBotMechanics.PredictInterceptPoint(
                        match, memory, selfPos, enemy, match.Tuning.ogreWWindup / windSpd, 0f, skill, self.id, view.Tick, out float pW);
                    Vector2 advanceFallbackDir = team == LaneTeam.Blue ? Vector2.right : Vector2.left;
                    Vector2 pushDir = (enemyPos - selfPos).sqrMagnitude > 0.01f ? (enemyPos - selfPos).normalized : advanceFallbackDir;
                    Vector2 toEnemyFountain = (view.EnemyFountainPos - enemyPos).normalized;
                    bool pushesAwayToSafety = Vector2.Dot(pushDir, toEnemyFountain) > 0.45f &&
                                              enemy.hp > match.Tuning.ogreWDamageFormula.Evaluate(self.rankW, self.attackDamage) * 1.1f;
                    if (pW >= 0.42f && (!pushesAwayToSafety || stance == BotFightStance.Disengage))
                    {
                        return MakeCast(LaneOrderKind.CastW, aimW, stance, "OgreWDir", true);
                    }
                }

                if (self.rankQ >= 1 && self.cdQ <= 0f && enemyDist <= 4.45f)
                {
                    Vector2 eVelQ = memory != null && memory.TryGetEnemy(enemy.id, out BotEnemyMemory emQ) ? emQ.lastSeenVel : Vector2.zero;
                    Vector2 advanceFallbackDir = team == LaneTeam.Blue ? Vector2.right : Vector2.left;
                    Vector2 toE = enemyDist > 0.01f ? (enemyPos - selfPos) / enemyDist : advanceFallbackDir;
                    bool sprintingAwayOutOfWindup = enemyDist > 3.1f && Vector2.Dot(eVelQ, toE) > 1.2f;
                    if (!sprintingAwayOutOfWindup)
                    {
                        Vector2 aimQ = LaneBotMechanics.PredictInterceptPoint(
                            match, memory, selfPos, enemy, match.Tuning.ogreQWindup / windSpd, 0f, skill, self.id, view.Tick, out float hitP);
                        if (view.VisibleEnemies.Count >= 2)
                        {
                            Vector2 multiQ = LaneBotMechanics.FindBestAoePoint(selfPos, 4.4f, 1.35f, view.VisibleEnemies, view.VisibleEnemyMinions, false, out int hits);
                            if (hits >= 2) { aimQ = multiQ; hitP = Mathf.Max(hitP, 0.72f); }
                        }
                        if (hitP >= 0.34f) return MakeCast(LaneOrderKind.CastQ, aimQ, stance, "OgreQSlam", true);
                    }
                }
            }

            // Wave farming with Ogre abilities
            if (lastHit.action == BotLastHitAction.AttackNow && lastHit.target != null)
            {
                Vector2 mPos = new Vector2(lastHit.target.x, lastHit.target.y);
                float d = Vector2.Distance(selfPos, mPos);
                if (d <= 2.3f && self.rankE >= 1 && self.cdE <= 0f) return MakeCast(LaneOrderKind.CastE, mPos, stance, "OgreWaveE", false);
                if (d <= 2.6f && self.rankW >= 1 && self.cdW <= 0f) return MakeCast(LaneOrderKind.CastW, mPos, stance, "OgreWaveW", true);
                if (d <= 4.3f && self.rankQ >= 1 && self.cdQ <= 0f) return MakeCast(LaneOrderKind.CastQ, mPos, stance, "OgreWaveQ", true);
                return MakeMove(ClampSafe(match, view, self, enemyTower, selfPos, mPos, allowDive), stance, "OgreMoveCS");
            }
            if (lastHit.action == BotLastHitAction.WaitForTiming && (!enemyVisible || enemyDist > 5.5f))
            {
                return MakeMove(ClampSafe(match, view, self, enemyTower, selfPos, lastHit.holdPos, allowDive), stance, "WaitForTiming");
            }
            if (lastHit.action == BotLastHitAction.PushWave && lastHit.target != null)
            {
                Vector2 mPos = new Vector2(lastHit.target.x, lastHit.target.y);
                float d = Vector2.Distance(selfPos, mPos);
                if (d <= 2.3f && self.rankE >= 1 && self.cdE <= 0f) return MakeCast(LaneOrderKind.CastE, mPos, stance, "OgrePushE", false);
                if (d <= 2.5f && self.rankW >= 1 && self.cdW <= 0f) return MakeCast(LaneOrderKind.CastW, mPos, stance, "OgrePushW", true);
                if (d <= 4.1f && self.rankQ >= 1 && self.cdQ <= 0f)
                {
                    Vector2 multi = LaneBotMechanics.FindBestAoePoint(selfPos, 4.1f, 2.0f, null, view.VisibleEnemyMinions, true, out int hits);
                    return MakeCast(LaneOrderKind.CastQ, hits >= 2 ? multi : mPos, stance, "OgrePushQ", true);
                }
                return MakeMove(ClampSafe(match, view, self, enemyTower, selfPos, mPos, allowDive), stance, "OgrePushApproach");
            }

            if (enemyVisible && !enemyUnderUnsafeTower && stance != BotFightStance.Disengage && enemyDist <= 10.5f)
            {
                Vector2 chasePt = ComputeChasePoint(match, view, memory, self, enemyTower, selfPos, enemy, enemyPos, allowDive);
                return MakeMove(chasePt, stance, "OgrePursuit");
            }
            return MakeMove(ClampSafe(match, view, self, enemyTower, selfPos, advanceFallback, allowDive), stance, "OgrePos");
        }

        private BotTacticalOutput ExecuteMiravelV060(
            LaneMatch match, TeamPerceptionView view, HeroSnap self, Vector2 selfPos, HeroSnap enemy, Vector2 enemyPos,
            bool enemyVisible, float enemyDist, BotTowerView enemyTower, float hpPct, BotFightStance stance,
            BotLastHitResult lastHit, bool allowDive, bool suppressLastHits, Vector2 advanceFallback)
        {
            float range = match.Tuning.luisBasicRange;
            float rReserve = self.rankR >= 1 && self.cdR <= 0f ? Mathf.Min(self.costR * 1.4f, 45f) : 0f;

            if (enemyVisible && enemyDist <= 5.8f && self.rankE >= 1 && self.cdE <= 0f &&
                self.mana >= self.costE + (stance == BotFightStance.AllInCommit ? 0f : rReserve * 0.4f))
            {
                return MakeCast(LaneOrderKind.CastE, selfPos, stance, "MiravelEWard", false);
            }
            if (enemyVisible && enemyDist <= 4.2f && (hpPct < 0.88f || stance == BotFightStance.Disengage || enemy.hp > enemy.maxHp * 0.45f) &&
                self.rankW >= 1 && self.cdW <= 0f && self.mana >= self.costW)
            {
                Vector2 retreatFallback = team == LaneTeam.Blue ? Vector2.left : Vector2.right;
                Vector2 retreatDir = (view.OwnFountainPos - selfPos).sqrMagnitude > 0.01f ? (view.OwnFountainPos - selfPos).normalized : retreatFallback;
                return MakeCast(LaneOrderKind.CastW, selfPos + retreatDir * 2.5f, stance, "MiravelWDecoy", false);
            }
            if (enemyVisible && enemyDist <= 4.8f && self.rankR >= 1 && self.cdR <= 0f &&
                (stance == BotFightStance.AllInCommit || view.VisibleEnemies.Count >= 2 || enemy.hp / Mathf.Max(1f, enemy.maxHp) < 0.85f) &&
                self.mana >= Mathf.Max(30f, self.costR * 1.2f) &&
                !LaneBotMechanics.IsUnsafeTowerPoint(view, self.id, enemyTower, selfPos))
            {
                Vector2 sanctumPos = enemyPos;
                float bestHurtPct = 0.65f;
                for (int i = 0; i < view.Allies.Count; i++)
                {
                    HeroSnap al = view.Allies[i];
                    if (al.id == self.id || al.phase == LanePhase.Dead) continue;
                    float aHp = al.maxHp > 0f ? al.hp / al.maxHp : 1f;
                    Vector2 ap = new Vector2(al.x, al.y);
                    if (aHp < bestHurtPct && Vector2.Distance(ap, enemyPos) <= 5.5f && Vector2.Distance(ap, selfPos) <= 6.0f)
                    {
                        bestHurtPct = aHp;
                        Vector2 mid = (enemyPos + ap) * 0.5f;
                        Vector2 dMid = mid - selfPos;
                        float maxR = Mathf.Max(2.0f, match.Tuning.luisRRadius - 0.3f);
                        sanctumPos = dMid.magnitude > maxR ? selfPos + dMid.normalized * maxR : mid;
                    }
                }
                return MakeCast(LaneOrderKind.CastR, sanctumPos, stance, "MiravelRSanctum", false);
            }
            if (enemyVisible && enemyDist < 3.6f && enemyDist < range * 0.62f && (self.phase == LanePhase.Recover || self.phase == LanePhase.Idle))
            {
                Vector2 kitePos = LaneBotMechanics.ComputeOptimalSpacingPos(match, view, memory, self, enemy, enemyTower, range, true, allowDive);
                if (Vector2.Distance(selfPos, kitePos) >= 1.2f)
                {
                    return MakeMove(kitePos, stance, "MiravelKite");
                }
            }
            if (lastHit.action == BotLastHitAction.AttackNow && lastHit.target != null)
            {
                return MakeAttack(LaneOrderKind.AttackMinion, lastHit.target.id, new Vector2(lastHit.target.x, lastHit.target.y), stance, "MiravelLastHit");
            }
            bool canSafelyPoke = enemyVisible && (allowDive || !LaneBotMechanics.IsUnsafeTowerPoint(view, self.id, enemyTower, selfPos));
            if (canSafelyPoke && enemyDist <= range && (allowDive || !IsPointInsideEnemyTower(enemyTower, enemyPos)))
            {
                return MakeAttack(LaneOrderKind.AttackHero, enemy.id, enemyPos, stance, "MiravelPoke");
            }
            if (lastHit.action == BotLastHitAction.WaitForTiming)
            {
                return MakeMove(ClampSafe(match, view, self, enemyTower, selfPos, lastHit.holdPos, allowDive), stance, "WaitForTiming");
            }
            if (lastHit.action == BotLastHitAction.PushWave && lastHit.target != null && !suppressLastHits)
            {
                return MakeAttack(LaneOrderKind.AttackMinion, lastHit.target.id, new Vector2(lastHit.target.x, lastHit.target.y), stance, "MiravelPushCS");
            }
            Vector2 adv = (enemyVisible && enemyDist < 9f && !LaneBotMechanics.IsUnsafeTowerPoint(view, self.id, enemyTower, enemyPos) && stance != BotFightStance.Disengage)
                ? LaneBotMechanics.ComputeOptimalSpacingPos(match, view, memory, self, enemy, enemyTower, range, true, allowDive)
                : advanceFallback;
            adv = ClampSafe(match, view, self, enemyTower, selfPos, adv, allowDive);
            return suppressLastHits ? MakeMove(adv, stance, "MiravelAura") : MakeAttackMove(adv, stance, "MiravelAdv");
        }

        private BotTacticalOutput ExecuteSwordsmanV060(
            LaneMatch match, TeamPerceptionView view, HeroSnap self, Vector2 selfPos, HeroSnap enemy, Vector2 enemyPos,
            bool enemyVisible, float enemyDist, BotTowerView enemyTower, bool enemyUnderUnsafeTower, BotFightStance stance,
            BotLastHitResult lastHit, bool allowDive, bool suppressLastHits, Vector2 advanceFallback)
        {
            // Post-damage R Execute calculation: R base dmg (Armor-mitigated) + Execute threshold!
            if (self.rankR >= 1 && self.cdR <= 0f && self.swordMarkedTargetId > 0 && enemyVisible &&
                enemy.id == self.swordMarkedTargetId && enemyDist <= match.Tuning.swordsmanRRange - 0.15f)
            {
                float rMit = 100f / (100f + Mathf.Max(0f, enemy.armor));
                float rBaseDmg = match.Tuning.swordsmanRDamageFormula.Evaluate(self.rankR, self.attackDamage) * rMit;
                float execRatio = match.Tuning.swordsmanRExecuteFormula.Evaluate(self.rankR, self.strength);
                float postHitHpPct = Mathf.Max(0f, enemy.hp - rBaseDmg) / Mathf.Max(1f, enemy.maxHp);
                if (postHitHpPct <= execRatio + 0.01f)
                {
                    return MakeCast(LaneOrderKind.CastR, enemyPos, BotFightStance.AllInCommit, "SwordsmanRExec", true);
                }
            }

            // Preserve Hit-2 Vital Draw in melee range before casting Q
            if (self.isTwinSecondStrike && enemyVisible && enemyDist <= match.Tuning.swordsmanBasicRange + 0.35f && !enemyUnderUnsafeTower)
            {
                return MakeAttack(LaneOrderKind.AttackHero, enemy.id, enemyPos, stance, "SwordsmanHit2");
            }

            if (enemyVisible && !enemyUnderUnsafeTower && enemyDist <= match.Tuning.swordsmanQRange - 0.1f &&
                self.rankQ >= 1 && self.cdQ <= 0f && (stance != BotFightStance.Disengage || enemyDist < 2.6f))
            {
                Vector2 eVelQ = memory != null && memory.TryGetEnemy(enemy.id, out BotEnemyMemory emQ) ? emQ.lastSeenVel : Vector2.zero;
                Vector2 advanceFallbackDir = team == LaneTeam.Blue ? Vector2.right : Vector2.left;
                Vector2 toE = enemyDist > 0.01f ? (enemyPos - selfPos) / enemyDist : advanceFallbackDir;
                bool fleeingOut = Vector2.Dot(eVelQ, toE) > 1.0f;
                if (!fleeingOut || enemyDist <= match.Tuning.swordsmanQRange - 0.55f)
                {
                    float qWind = match.Tuning.swordsmanQWindupFormula.Evaluate(1, self.agility);
                    Vector2 aimQ = LaneBotMechanics.PredictInterceptPoint(match, memory, selfPos, enemy, qWind, 0f, skill, self.id, view.Tick, out float hitP);
                    if (hitP >= 0.36f) return MakeCast(LaneOrderKind.CastQ, aimQ, stance, "SwordsmanQ", true);
                }
            }

            if (lastHit.action == BotLastHitAction.AttackNow && lastHit.target != null)
            {
                Vector2 mPos = new Vector2(lastHit.target.x, lastHit.target.y);
                if (Vector2.Distance(selfPos, mPos) <= 3.2f && self.rankQ >= 1 && self.cdQ <= 0f &&
                    CountNearbyEnemyMinions(view, mPos, 2.2f) >= 2 && lastHit.target.hp < 90f)
                {
                    return MakeCast(LaneOrderKind.CastQ, mPos, stance, "SwordsmanQCS", true);
                }
                return MakeAttack(LaneOrderKind.AttackMinion, lastHit.target.id, mPos, stance, "SwordsmanLastHit");
            }

            if (enemyVisible && !enemyUnderUnsafeTower && enemyDist <= 9.5f && stance != BotFightStance.Disengage)
            {
                Vector2 chasePt = ComputeChasePoint(match, view, memory, self, enemyTower, selfPos, enemy, enemyPos, allowDive);
                return MakeAttack(LaneOrderKind.AttackHero, enemy.id, chasePt, stance, "SwordsmanPursuit");
            }
            if (lastHit.action == BotLastHitAction.WaitForTiming)
            {
                return MakeMove(ClampSafe(match, view, self, enemyTower, selfPos, lastHit.holdPos, allowDive), stance, "WaitForTiming");
            }
            if (lastHit.action == BotLastHitAction.PushWave && lastHit.target != null && !suppressLastHits)
            {
                return MakeAttack(LaneOrderKind.AttackMinion, lastHit.target.id, new Vector2(lastHit.target.x, lastHit.target.y), stance, "SwordsmanPushCS");
            }

            Vector2 adv = (enemyVisible && !enemyUnderUnsafeTower && enemyDist < 9.5f && stance != BotFightStance.Disengage)
                ? LaneBotMechanics.ComputeOptimalSpacingPos(match, view, memory, self, enemy, enemyTower, match.Tuning.swordsmanBasicRange, false, allowDive)
                : advanceFallback;
            adv = ClampSafe(match, view, self, enemyTower, selfPos, adv, allowDive);
            return suppressLastHits ? MakeMove(adv, stance, "SwordsmanMove") : MakeAttackMove(adv, stance, "SwordsmanAdv");
        }

        private BotTacticalOutput ExecuteLaserV060(
            LaneMatch match, TeamPerceptionView view, HeroSnap self, Vector2 selfPos, HeroSnap enemy, Vector2 enemyPos,
            bool enemyVisible, float enemyDist, BotTowerView enemyTower, bool enemyUnderUnsafeTower, BotFightStance stance,
            BotLastHitResult lastHit, bool allowDive, bool suppressLastHits, Vector2 advanceFallback)
        {
            if (self.phase == LanePhase.Channeling && self.activeSlot == LaneAbilitySlot.R)
            {
                if (enemyVisible)
                {
                    Vector2 aimSpot = LaneBotMechanics.ComputeOptimalSpacingPos(match, view, memory, self, enemy, enemyTower, 6.2f, true, allowDive);
                    return MakeMove(aimSpot, stance, "LaserRKite");
                }
                return MakeCast(LaneOrderKind.Stop, selfPos, stance, "LaserRHold", false);
            }

            if (enemyVisible && enemyDist <= 3.7f && self.rankE >= 1 && self.cdE <= 0f && self.mana >= self.costE)
            {
                return MakeCast(LaneOrderKind.CastE, enemyPos, stance, "LaserEPeel", true);
            }
            if (enemyVisible && !enemyUnderUnsafeTower && enemyDist <= 6.8f && self.rankR >= 1 && self.cdR <= 0f &&
                self.mana >= self.costR && (stance == BotFightStance.AllInCommit || view.VisibleEnemies.Count >= 2 || enemy.hp / Mathf.Max(1f, enemy.maxHp) < 0.68f))
            {
                Vector2 aimR = LaneBotMechanics.PredictInterceptPoint(match, memory, selfPos, enemy, match.Tuning.laserRWindup, 0f, skill, self.id, view.Tick, out _);
                return MakeCast(LaneOrderKind.CastR, aimR, stance, "LaserRBeam", true);
            }
            if (self.rankW >= 1 && self.cdW <= 0f && self.mana >= self.costW)
            {
                float shockRange = match.Tuning.laserWCastRange - 0.3f;
                bool heroStacked = enemyVisible && enemy.laserStacks >= 1 && enemyDist <= shockRange;
                bool lethalFinish = enemyVisible && enemy.laserStacks >= 1 && enemy.hp < 140f && enemyDist <= shockRange;
                if (heroStacked || lethalFinish || (!suppressLastHits && CountStackedEnemyMinions(view, selfPos, shockRange) >= 3))
                {
                    return MakeCast(LaneOrderKind.CastW, enemyVisible ? enemyPos : selfPos, stance, "LaserWShock", false);
                }
            }
            float eReserve = (self.rankE >= 1 && self.cdE <= 0f) ? self.costE : 0f;
            if (self.rankQ >= 1 && self.cdQ <= 0f && self.mana >= self.costQ + eReserve)
            {
                if (enemyVisible && !enemyUnderUnsafeTower && enemyDist <= match.Tuning.laserQMaxRange - 0.4f)
                {
                    float qWind = match.Tuning.laserQDuration / Mathf.Max(1f, match.Tuning.laserQSpeedFormula.Evaluate(1, self.intelligence)) * 0.45f;
                    Vector2 aimQ = LaneBotMechanics.PredictInterceptPoint(match, memory, selfPos, enemy, qWind, 14f, skill, self.id, view.Tick, out float hitP);
                    if (hitP >= 0.36f) return MakeCast(LaneOrderKind.CastQ, aimQ, stance, "LaserQ", true);
                }
                if (!suppressLastHits)
                {
                    Vector2 multiQ = LaneBotMechanics.FindBestAoePoint(selfPos, match.Tuning.laserQMaxRange - 0.5f, 1.3f,
                        view.VisibleEnemies, view.VisibleEnemyMinions, true, out int hits);
                    if (hits >= 3) return MakeCast(LaneOrderKind.CastQ, multiQ, stance, "LaserQClear", true);
                }
            }

            float basicRange = match.Tuning.laserBasicRange;
            if (enemyVisible && enemyDist < 3.6f && enemyDist < basicRange * 0.65f && !enemyUnderUnsafeTower && self.phase == LanePhase.Recover)
            {
                Vector2 kitePos = LaneBotMechanics.ComputeOptimalSpacingPos(match, view, memory, self, enemy, enemyTower, basicRange, true, allowDive);
                if (Vector2.Distance(selfPos, kitePos) >= 1.2f)
                {
                    return MakeMove(kitePos, stance, "LaserKite");
                }
            }
            if (lastHit.action == BotLastHitAction.AttackNow && lastHit.target != null)
            {
                return MakeAttack(LaneOrderKind.AttackMinion, lastHit.target.id, new Vector2(lastHit.target.x, lastHit.target.y), stance, "LaserLastHit");
            }
            if (enemyVisible && enemyDist > basicRange && enemyDist <= basicRange + 5.2f)
            {
                float hopRange = match.Tuning.laserChainRadiusFormula.Evaluate(1, self.intelligence);
                MinionSnap bridge = FindBridgeMinionForChain(view, selfPos, enemyPos, basicRange, hopRange);
                if (bridge != null) return MakeAttack(LaneOrderKind.AttackMinion, bridge.id, new Vector2(bridge.x, bridge.y), stance, "LaserChainBounce");
            }
            bool canPoke = enemyVisible && (allowDive || !LaneBotMechanics.IsUnsafeTowerPoint(view, self.id, enemyTower, selfPos));
            if (canPoke && enemyDist <= basicRange && (allowDive || !IsPointInsideEnemyTower(enemyTower, enemyPos)))
            {
                return MakeAttack(LaneOrderKind.AttackHero, enemy.id, enemyPos, stance, "LaserPoke");
            }
            if (lastHit.action == BotLastHitAction.WaitForTiming)
            {
                return MakeMove(ClampSafe(match, view, self, enemyTower, selfPos, lastHit.holdPos, allowDive), stance, "WaitForTiming");
            }
            if (lastHit.action == BotLastHitAction.PushWave && lastHit.target != null && !suppressLastHits)
            {
                return MakeAttack(LaneOrderKind.AttackMinion, lastHit.target.id, new Vector2(lastHit.target.x, lastHit.target.y), stance, "LaserPushCS");
            }
            Vector2 adv = (enemyVisible && enemyDist < 9.5f && !enemyUnderUnsafeTower && stance != BotFightStance.Disengage)
                ? LaneBotMechanics.ComputeOptimalSpacingPos(match, view, memory, self, enemy, enemyTower, basicRange, true, allowDive)
                : advanceFallback;
            adv = ClampSafe(match, view, self, enemyTower, selfPos, adv, allowDive);
            return suppressLastHits ? MakeMove(adv, stance, "LaserMove") : MakeAttackMove(adv, stance, "LaserAdv");
        }

        private BotTacticalOutput ExecuteAllPassiveV060(
            LaneMatch match, TeamPerceptionView view, HeroSnap self, Vector2 selfPos, HeroSnap enemy, Vector2 enemyPos,
            bool enemyVisible, float enemyDist, BotTowerView enemyTower, bool enemyUnderUnsafeTower, float hpPct,
            BotFightStance stance, BotLastHitResult lastHit, bool allowDive, bool suppressLastHits, Vector2 advanceFallback)
        {
            // Never return frozen None; actively farm CS (standing basic hits naturally stack E!) or fight!
            if (lastHit.action == BotLastHitAction.AttackNow && lastHit.target != null)
            {
                return MakeAttack(LaneOrderKind.AttackMinion, lastHit.target.id, new Vector2(lastHit.target.x, lastHit.target.y), stance, "AllPassiveLastHit");
            }

            // Bounded intentional Stop pre-stack for E stacks when safe -> feeds Awakening reliably without idling!
            if (self.rankE >= 1 && !self.passiveAwakened && self.passiveEBuffTimer <= 0.65f && self.passiveEStacks < 3 &&
                hpPct > 0.34f && !IsUnsafeTowerZone(view, self, enemyTower, selfPos) &&
                !(enemyVisible && enemyDist <= 4.5f) &&
                (self.passiveWBuffTimer > 0.45f || self.passiveQBuffTimer > 0.45f || self.passiveRBuffTimer > 0.45f ||
                 (enemyVisible && enemyDist > 4.5f && enemyDist <= 18.0f) ||
                 (view.VisibleEnemyMinions.Count == 0 && self.phase == LanePhase.Idle)))
            {
                return MakeCast(LaneOrderKind.Stop, selfPos, stance, "AllPassiveStackE", false);
            }

            bool pushAwakening = self.passiveAwakened || (self.passiveQBuffTimer > 0f && self.passiveEBuffTimer > 0f);
            float engageDist = pushAwakening ? 9.5f : 7.5f;
            if (enemyVisible && !enemyUnderUnsafeTower && enemyDist <= engageDist &&
                (stance != BotFightStance.Disengage || (self.passiveAwakened && hpPct > 0.35f)))
            {
                Vector2 chasePt = ComputeChasePoint(match, view, memory, self, enemyTower, selfPos, enemy, enemyPos, allowDive);
                return MakeAttack(LaneOrderKind.AttackHero, enemy.id, chasePt, stance,
                    self.passiveAwakened ? "AllPassiveAwaken" : "AllPassivePunch");
            }

            if (lastHit.action == BotLastHitAction.WaitForTiming)
            {
                // Hold position cleanly via Stop so standing builds E stacks while waiting for next last-hit!
                return MakeCast(LaneOrderKind.Stop, selfPos, stance, "WaitForTiming", false);
            }
            if (lastHit.action == BotLastHitAction.PushWave && lastHit.target != null && !suppressLastHits)
            {
                return MakeAttack(LaneOrderKind.AttackMinion, lastHit.target.id, new Vector2(lastHit.target.x, lastHit.target.y), stance, "AllPassivePushCS");
            }

            Vector2 adv = (enemyVisible && !enemyUnderUnsafeTower && enemyDist < 9.5f && stance != BotFightStance.Disengage)
                ? LaneBotMechanics.ComputeOptimalSpacingPos(match, view, memory, self, enemy, enemyTower, match.Tuning.allPassiveBasicRange, false, allowDive)
                : advanceFallback;
            adv = ClampSafe(match, view, self, enemyTower, selfPos, adv, allowDive);
            return suppressLastHits ? MakeMove(adv, stance, "AllPassiveMove") : MakeAttackMove(adv, stance, "AllPassiveAdv");
        }

        private BotTacticalOutput ExecuteBombPlanterV060(
            LaneMatch match, TeamPerceptionView view, HeroSnap self, Vector2 selfPos, HeroSnap enemy, Vector2 enemyPos,
            bool enemyVisible, float enemyDist, BotTowerView enemyTower, bool enemyUnderUnsafeTower, float hpPct,
            BotFightStance stance, BotLastHitResult lastHit, bool allowDive, bool suppressLastHits, Vector2 advanceFallback)
        {
            if (self.phase == LanePhase.BarricadeRun)
            {
                return new BotTacticalOutput { cmdKind = BotTacticalCmdKind.None, stance = stance, actionLabel = "BombRRunning" };
            }

            // Protect active E Provocation channel while owned bombs are being amplified safely
            if (self.phase == LanePhase.Channeling && self.activeSlot == LaneAbilitySlot.E)
            {
                if ((enemyVisible && enemyDist <= 2.4f) || hpPct < 0.32f)
                {
                    return MakeMove(view.OwnFountainPos, BotFightStance.Disengage, "BombCancelESafe");
                }
                return new BotTacticalOutput { cmdKind = BotTacticalCmdKind.None, stance = stance, actionLabel = "BombEChannel" };
            }

            if (self.bombWActive && ((enemyVisible && enemyDist < 2.2f && hpPct < 0.55f) || (self.bombWTimeLeft <= 0.45f && hpPct < 0.45f && enemyVisible)))
            {
                return MakeCast(LaneOrderKind.CastW, view.OwnFountainPos, stance, "BombWReturn", false);
            }

            // Survive-until-detonation rule (with hysteresis hold to prevent 2s BombSurvive <-> BombAdv oscillation)
            float pendingOnEnemy = enemyVisible ? LaneBotTactics.ComputePendingBombDamageOn(view, self.id, enemy) : 0f;
            bool bombsLethal = enemyVisible && pendingOnEnemy >= enemy.hp * 0.90f;
            if (bombSurviveHoldTimer > 0f && (!enemyVisible || hpPct < 0.72f))
            {
                return MakeMove(match.Map.ClampInsideLane(selfPos + (view.OwnFountainPos - selfPos).normalized * 4.5f), BotFightStance.Disengage, "BombSurvive");
            }
            if (enemyVisible && (bombsLethal || (stance == BotFightStance.Disengage && (self.activeOwnedBombCount >= 1 || hpPct < 0.42f))))
            {
                bombSurviveHoldTimer = 2.4f;
                if (enemyDist <= match.Tuning.bombQCastRange + 0.3f && self.rankQ >= 1 && self.cdQ <= 0f && self.mana >= self.costQ)
                {
                    return MakeCast(LaneOrderKind.CastQ, enemyPos, BotFightStance.Disengage, "BombQPeel", false);
                }
                if (!self.bombWActive && self.rankW >= 1 && self.cdW <= 0f && self.bombWLastWallCd <= 0.05f && match.Map.NavGrid != null && hpPct < 0.68f)
                {
                    Vector2 retreatFallback = team == LaneTeam.Blue ? Vector2.left : Vector2.right;
                    Vector2 homeDir = (view.OwnFountainPos - selfPos).sqrMagnitude > 0.01f ? (view.OwnFountainPos - selfPos).normalized : retreatFallback;
                    float maxThick = match.Tuning.bombWMaxThicknessFormula.Evaluate(self.rankW, self.agility);
                    if (match.Map.NavGrid.TryFindWallJump(selfPos, homeDir, match.Tuning.bombWApproachRange, maxThick,
                        match.Tuning.bombWCorridorWidth, null, out LaneNavGrid.WallJumpPlan wpPlan))
                    {
                        return MakeCast(LaneOrderKind.CastW, wpPlan.landingPos, BotFightStance.Disengage, "BombWWallEscape", false);
                    }
                }
                if (self.rankR >= 1 && self.cdR <= 0f && self.mana >= self.costR && hpPct < 0.62f && enemyDist <= 6.0f)
                {
                    Vector2 retreatFallback = team == LaneTeam.Blue ? Vector2.left : Vector2.right;
                    Vector2 homeDir = (view.OwnFountainPos - selfPos).sqrMagnitude > 0.01f ? (view.OwnFountainPos - selfPos).normalized : retreatFallback;
                    if (self.speed < self.moveSpeed * 0.32f)
                    {
                        return MakeMove(match.Map.ClampInsideLane(selfPos + homeDir * 4.5f), BotFightStance.Disengage, "BombRStartRun");
                    }
                    return MakeCast(LaneOrderKind.CastR, selfPos + homeDir * 6f, BotFightStance.Disengage, "BombREscape", false);
                }
                return MakeMove(match.Map.ClampInsideLane(selfPos + (view.OwnFountainPos - selfPos).normalized * 4.5f), BotFightStance.Disengage, "BombSurvive");
            }

            // Plant delayed bomb via basic attack BEFORE using Q push unless already has >=1 bomb or Q kills/peels!
            if (enemyVisible && !enemyUnderUnsafeTower && enemyDist <= match.Tuning.bombPlanterBasicRange + 0.35f &&
                self.activeOwnedBombCount == 0 && enemyDist > 1.85f)
            {
                return MakeAttack(LaneOrderKind.AttackHero, enemy.id, enemyPos, stance, "BombPlantFirst");
            }

            // Channel E Provocation when owned bombs (urgent <= 4.2s or carried) are in range & safe
            int bombsInE = CountCarriedBombsInRange(view, self.id, selfPos, Mathf.Max(4.5f, self.bombERadius));
            bool urgentOwnedBombInE = false;
            for (int bi = 0; bi < view.AlliedBombs.Count; bi++)
            {
                BombSnap bm = view.AlliedBombs[bi];
                if (bm.planterHeroId == self.id && bm.timeLeft <= 4.2f &&
                    Vector2.Distance(selfPos, new Vector2(bm.x, bm.y)) <= Mathf.Max(4.5f, self.bombERadius))
                {
                    urgentOwnedBombInE = true;
                    break;
                }
            }
            if (enemyVisible && self.rankE >= 1 && self.cdE <= 0f && self.mana >= self.costE &&
                (bombsInE >= 1 || urgentOwnedBombInE) && enemyDist > 3.2f && enemyDist <= self.bombERadius - 0.6f && hpPct > 0.45f)
            {
                return MakeCast(LaneOrderKind.CastE, enemyPos, stance, "BombEAmp", false);
            }

            // Multi-hero skirmish Barricade R zone control
            if (enemyVisible && view.VisibleEnemies.Count >= 2 && self.rankR >= 1 && self.cdR <= 0f &&
                self.mana >= self.costR && hpPct > 0.40f && enemyDist <= 6.5f)
            {
                Vector2 retreatFallback = team == LaneTeam.Blue ? Vector2.left : Vector2.right;
                Vector2 sideDir = (view.OwnFountainPos - selfPos).sqrMagnitude > 0.01f ? (view.OwnFountainPos - selfPos).normalized : retreatFallback;
                if (self.speed >= self.moveSpeed * 0.32f)
                {
                    return MakeCast(LaneOrderKind.CastR, selfPos + sideDir * 5.5f, stance, "BombRZoneRun", false);
                }
            }

            if (enemyVisible && !enemyUnderUnsafeTower && enemyDist <= match.Tuning.bombQCastRange + 0.3f &&
                self.rankQ >= 1 && self.cdQ <= 0f && self.mana >= self.costQ && (self.activeOwnedBombCount >= 1 || enemyDist <= 2.1f))
            {
                return MakeCast(LaneOrderKind.CastQ, enemyPos, stance, "BombQPush", false);
            }

            if (lastHit.action == BotLastHitAction.AttackNow && lastHit.target != null)
            {
                return MakeAttack(LaneOrderKind.AttackMinion, lastHit.target.id, new Vector2(lastHit.target.x, lastHit.target.y), stance, "BombChainFarm");
            }

            if (enemyVisible && !enemyUnderUnsafeTower && enemyDist <= 5.2f && hpPct > 0.36f)
            {
                return MakeAttack(LaneOrderKind.AttackHero, enemy.id, enemyPos, stance, "BombPlantBasic");
            }
            if (lastHit.action == BotLastHitAction.WaitForTiming)
            {
                return MakeMove(ClampSafe(match, view, self, enemyTower, selfPos, lastHit.holdPos, allowDive), stance, "WaitForTiming");
            }
            if (lastHit.action == BotLastHitAction.PushWave && lastHit.target != null && !suppressLastHits)
            {
                return MakeAttack(LaneOrderKind.AttackMinion, lastHit.target.id, new Vector2(lastHit.target.x, lastHit.target.y), stance, "BombPushCS");
            }

            Vector2 adv = (enemyVisible && !enemyUnderUnsafeTower && enemyDist < 8.5f)
                ? LaneBotMechanics.ComputeOptimalSpacingPos(match, view, memory, self, enemy, enemyTower, match.Tuning.bombPlanterBasicRange, false, allowDive)
                : advanceFallback;
            adv = ClampSafe(match, view, self, enemyTower, selfPos, adv, allowDive);
            return suppressLastHits ? MakeMove(adv, stance, "BombMove") : MakeAttackMove(adv, stance, "BombAdv");
        }

        // -------------------------------------------------------------------------
        // Accurate Last-Hitting & Full-Kit Jungle Clear
        // -------------------------------------------------------------------------
        private BotLastHitResult EvaluatePredictiveLastHitV060(
            LaneMatch match, TeamPerceptionView view, HeroSnap self, BotTowerView enemyTower,
            BotMacroGoalKind goal, bool suppressLastHits, bool enemyContested, float maxScanRange,
            BotSkillProfile skill)
        {
            var res = new BotLastHitResult { action = BotLastHitAction.None };
            if (suppressLastHits || view == null || self == null || match == null) return res;

            Vector2 selfPos = new Vector2(self.x, self.y);
            LaneBotMechanics.GetBasicAttackSpec(match.Tuning, self, out float basicRange, out float basicDmg, out float windupSec, out float projSpeed);
            if (self.heroId == LaneHeroId.BombPlanter)
            {
                // Farming Explosions deal chain AoE on kill; include normal basic attack damage cleanly
            }
            float recoverRemaining = self.phase == LanePhase.Recover ? Mathf.Max(0f, self.phaseTimer) : 0f;

            bool hasAlliedSupport = HasAlliedSupportNearWave(view, selfPos, 11.5f);
            bool holdWave = goal == BotMacroGoalKind.Freeze || goal == BotMacroGoalKind.Farm;
            bool wantPush = goal == BotMacroGoalKind.Push || goal == BotMacroGoalKind.SlowPush || goal == BotMacroGoalKind.Siege;

            MinionSnap bestKillable = null;
            float bestPri = float.MinValue;
            MinionSnap bestWaitMinion = null;
            float bestWaitHp = float.MaxValue;
            MinionSnap bestPushTarget = null;
            float bestPushHp = float.MinValue;
            MinionSnap bestFallbackPrep = null;
            float bestFallbackHp = float.MaxValue;
            bool waitTiming = false;
            bool anyIncomingOnWave = false;
            bool canSwingSoon = recoverRemaining <= 0.14f;
            float luisBoltDmg = self.heroId == LaneHeroId.Miravel ? self.attackDamage : 46f;

            for (int i = 0; i < view.VisibleEnemyMinions.Count; i++)
            {
                MinionSnap m = view.VisibleEnemyMinions[i];
                Vector2 mPos = new Vector2(m.x, m.y);
                float dist = Vector2.Distance(selfPos, mPos);
                if (dist > maxScanRange) continue;
                Vector2 standPos = dist <= basicRange - 0.15f
                    ? selfPos
                    : mPos + (selfPos - mPos).normalized * Mathf.Max(0.8f, basicRange - 0.25f);
                if (IsUnsafeTowerZone(view, self, enemyTower, mPos) || IsUnsafeTowerZone(view, self, enemyTower, standPos))
                {
                    continue;
                }

                float approachSec = Mathf.Max(0f, dist - basicRange) / Mathf.Max(1.2f, self.moveSpeed);
                float travelSec = projSpeed > 0.01f ? Mathf.Min(dist, basicRange) / projSpeed : 0f;
                float impactDelay = recoverRemaining + windupSec + travelSec + approachSec;

                EstimateAccurateMinionIncoming(view, match.Tuning, m, impactDelay, luisBoltDmg, out float confirmedIncoming, out float speculativeWaveChip);
                bool hasIncoming = confirmedIncoming > 0.5f || speculativeWaveChip > 0.5f;
                if (hasIncoming) anyIncomingOnWave = true;
                float confirmedHp = m.hp - confirmedIncoming;
                float projectedHp = m.hp - confirmedIncoming - speculativeWaveChip;

                if (confirmedHp <= -4f)
                {
                    continue;
                }

                float hitWindow = skill.tier == BotDifficulty.Beginner
                    ? 38f
                    : (skill.tier == BotDifficulty.Intermediate
                        ? 12f
                        : (confirmedIncoming > 0.5f ? 3.5f : 1.0f));
                if (canSwingSoon && confirmedHp <= basicDmg + hitWindow)
                {
                    float kindWeight = m.kind == MinionKind.Catapult ? 130f : (m.ranged ? 48f : 32f);
                    // Bomb Planter Farming Explosion bonus when clustered minions will chain-die!
                    float clusterBonus = self.heroId == LaneHeroId.BombPlanter ? CountNearbyEnemyMinions(view, mPos, 2.4f) * 14f : 0f;
                    float pri = kindWeight + clusterBonus - Mathf.Max(0f, confirmedHp) * 0.25f - dist * 1.4f;
                    if (pri > bestPri)
                    {
                        bestPri = pri;
                        bestKillable = m;
                    }
                    continue;
                }

                bool needWait = (!canSwingSoon && confirmedHp <= basicDmg + 12f) ||
                    (m.hp > basicDmg && hasIncoming && projectedHp <= basicDmg * 1.85f);
                if (needWait)
                {
                    waitTiming = true;
                    if (m.hp < bestWaitHp)
                    {
                        bestWaitHp = m.hp;
                        bestWaitMinion = m;
                    }
                }

                if (m.hp > basicDmg * 2.15f && m.hp > bestPushHp)
                {
                    bestPushHp = m.hp;
                    bestPushTarget = m;
                }

                if (m.hp < bestFallbackHp)
                {
                    bestFallbackHp = m.hp;
                    bestFallbackPrep = m;
                }
            }

            if (bestKillable != null)
            {
                res.action = BotLastHitAction.AttackNow;
                res.target = bestKillable;
                return res;
            }
            if (waitTiming && waitTimingCooldownSec <= 0f && skill.tier != BotDifficulty.Beginner)
            {
                res.action = BotLastHitAction.WaitForTiming;
                Vector2 spot = selfPos;
                if (bestWaitMinion != null)
                {
                    Vector2 pPos = new Vector2(bestWaitMinion.x, bestWaitMinion.y);
                    float dPrep = Vector2.Distance(selfPos, pPos);
                    if (dPrep > basicRange - 0.2f)
                    {
                        Vector2 dirToSelf = (selfPos - pPos).sqrMagnitude > 0.01f ? (selfPos - pPos).normalized : (view.OwnFountainPos - pPos).normalized;
                        spot = pPos + dirToSelf * Mathf.Max(1.6f, basicRange - 0.35f);
                    }
                }
                res.holdPos = match.Map.ClampInsideLane(spot);
                return res;
            }
            if (bestPushTarget != null && (wantPush || (!enemyContested && !holdWave)))
            {
                res.action = BotLastHitAction.PushWave;
                res.target = bestPushTarget;
                return res;
            }
            if (bestFallbackPrep != null && wantPush && !anyIncomingOnWave)
            {
                res.action = BotLastHitAction.PushWave;
                res.target = bestFallbackPrep;
            }
            return res;
        }

        private static void EstimateAccurateMinionIncoming(
            TeamPerceptionView view, LaneTuning tuning, MinionSnap target, float windowSec, float luisBoltDmg,
            out float confirmedIncoming, out float speculativeWaveChip)
        {
            confirmedIncoming = 0f;
            speculativeWaveChip = 0f;
            Vector2 tPos = new Vector2(target.x, target.y);

            for (int i = 0; i < view.VisibleProjectiles.Count; i++)
            {
                ProjectileSnap p = view.VisibleProjectiles[i];
                if (p.team != view.Team) continue;
                if (Vector2.Distance(new Vector2(p.targetX, p.targetY), tPos) <= 0.80f)
                {
                    float pDmg = 0f;
                    float pSpeed = 11.5f;
                    switch (p.kind)
                    {
                        case LaneProjKind.CatapultBoulder: pDmg = tuning.minionCatapultDamage; pSpeed = 9.5f; break;
                        case LaneProjKind.MinionBolt: pDmg = tuning.minionRangedDamage; pSpeed = 11.5f; break;
                        case LaneProjKind.TowerShell: pDmg = tuning.towerAttackDamage * 0.9f; pSpeed = tuning.towerProjectileSpeed; break;
                        case LaneProjKind.LuisBolt: pDmg = luisBoltDmg; pSpeed = tuning.luisBasicProjSpeed; break;
                    }
                    if (pDmg > 0f)
                    {
                        float projArrival = Vector2.Distance(new Vector2(p.x, p.y), tPos) / Mathf.Max(1f, pSpeed);
                        if (projArrival <= windowSec + 0.04f)
                        {
                            confirmedIncoming += pDmg;
                        }
                        else if (projArrival <= windowSec + 0.25f)
                        {
                            speculativeWaveChip += pDmg * 0.65f;
                        }
                    }
                }
            }

            for (int i = 0; i < view.Towers.Count; i++)
            {
                BotTowerView t = view.Towers[i];
                if (t.team != view.Team || !t.alive) continue;
                if (t.visibleTargetKind == (int)LaneTargetKind.Minion && t.visibleTargetId == target.id &&
                    t.fireCooldown <= windowSec + 0.04f)
                {
                    confirmedIncoming += tuning.towerAttackDamage * 0.9f;
                }
            }

            // Only count allied minions for whom THIS minion is the closest target inside reach!
            for (int i = 0; i < view.AlliedMinions.Count; i++)
            {
                MinionSnap am = view.AlliedMinions[i];
                Vector2 amPos = new Vector2(am.x, am.y);
                float reach = am.kind == MinionKind.Catapult
                    ? (tuning.minionCatapultRange + 0.69f)
                    : (am.ranged ? (tuning.minionRangedRange + 0.69f) : (tuning.minionMeleeRange + 0.56f));
                float dToTarget = Vector2.Distance(amPos, tPos);
                if (dToTarget > reach) continue;

                // Check if another enemy minion is noticeably closer to am than target
                bool closerOther = false;
                for (int j = 0; j < view.VisibleEnemyMinions.Count; j++)
                {
                    MinionSnap em = view.VisibleEnemyMinions[j];
                    if (em.id == target.id) continue;
                    if (Vector2.Distance(amPos, new Vector2(em.x, em.y)) + 0.45f < dToTarget)
                    {
                        closerOther = true;
                        break;
                    }
                }
                if (closerOther) continue;

                float dmg = am.kind == MinionKind.Catapult ? tuning.minionCatapultDamage
                    : (am.ranged ? tuning.minionRangedDamage : tuning.minionMeleeDamage);
                if (am.empowered) dmg *= tuning.barrackEmpoweredDmgMult;
                float windTotal = am.kind == MinionKind.Catapult ? 0.36f : 0.25f;
                float projFlight = am.kind == MinionKind.Catapult
                    ? (dToTarget / 9.5f)
                    : (am.ranged ? (dToTarget / 11.5f) : 0f);
                if (am.windingUp)
                {
                    float remTime = (1f - Mathf.Clamp01(am.attackWindupProgress)) * windTotal + projFlight;
                    if (remTime <= windowSec + 0.03f) confirmedIncoming += dmg * 0.98f;
                    else if (remTime <= windowSec + 0.22f) speculativeWaveChip += dmg * 0.65f;
                }
                else if (dToTarget <= reach - 0.18f && windowSec > projFlight + windTotal * 0.6f)
                {
                    float cycle = am.kind == MinionKind.Catapult ? 1.80f : 1.00f;
                    speculativeWaveChip += dmg * 0.55f * Mathf.Clamp01(windowSec / cycle);
                }
            }
        }

        private void EngageMonsterV060(LaneMatch match, TeamPerceptionView view, HeroSnap self, Vector2 selfPos, MonsterSnap mon)
        {
            Vector2 mPos = new Vector2(mon.x, mon.y);
            float dist = Vector2.Distance(selfPos, mPos);
            bool manaComfortable = self.resourceKind != HeroResourceKind.Mana || self.maxMana <= 0f || self.mana >= self.maxMana * 0.32f;

            switch (self.heroId)
            {
                case LaneHeroId.Ogre:
                    if (dist > 2.65f) { SendMoveWithRecovery(match, self, selfPos, mPos); return; }
                    if (dist <= 3.6f && self.rankQ >= 1 && self.cdQ <= 0f) { SendNonMoveOrder(match, new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.CastQ, point = mPos }); return; }
                    if (dist <= 2.8f && self.rankW >= 1 && self.cdW <= 0f) { SendNonMoveOrder(match, new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.CastW, point = mPos }); return; }
                    if (dist <= 2.3f && self.rankE >= 1 && self.cdE <= 0f) { SendNonMoveOrder(match, new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.CastE, point = mPos }); return; }
                    Vector2 retreatFallback = team == LaneTeam.Blue ? Vector2.left : Vector2.right;
                    Vector2 awayMon = (selfPos - mPos).sqrMagnitude > 0.01f ? (selfPos - mPos).normalized : retreatFallback;
                    Vector2 perpMon = new Vector2(-awayMon.y, awayMon.x);
                    SendMoveWithRecovery(match, self, selfPos, mPos + (awayMon * 1.4f + perpMon * 1.0f));
                    return;

                case LaneHeroId.Swordsman:
                    if (!self.isTwinSecondStrike && dist <= 3.2f && self.rankQ >= 1 && self.cdQ <= 0f)
                    {
                        SendNonMoveOrder(match, new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.CastQ, point = mPos });
                        return;
                    }
                    break;

                case LaneHeroId.LaserShooter:
                    if (manaComfortable)
                    {
                        if (dist <= 7.0f && self.rankQ >= 1 && self.cdQ <= 0f && self.mana >= self.costQ)
                        {
                            SendNonMoveOrder(match, new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.CastQ, point = mPos });
                            return;
                        }
                        if (dist <= 7.0f && self.rankW >= 1 && self.cdW <= 0f && self.mana >= self.costW && mon.hp < mon.maxHp * 0.75f)
                        {
                            SendNonMoveOrder(match, new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.CastW, point = mPos });
                            return;
                        }
                    }
                    break;

                case LaneHeroId.Miravel:
                    if (manaComfortable && self.hp < self.maxHp * 0.75f && dist <= 4.5f && self.rankW >= 1 && self.cdW <= 0f && self.mana >= self.costW)
                    {
                        SendNonMoveOrder(match, new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.CastW, point = mPos });
                        return;
                    }
                    break;

                case LaneHeroId.BombPlanter:
                    if (manaComfortable && dist <= 2.4f && self.rankQ >= 1 && self.cdQ <= 0f && self.mana >= self.costQ && mon.hp > 90f)
                    {
                        SendNonMoveOrder(match, new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.CastQ, point = mPos });
                        return;
                    }
                    break;
            }

            SendAttackOrderIfNeeded(match, self, new LaneOrder
            {
                team = team,
                actorHeroId = self.id,
                kind = LaneOrderKind.AttackMonster,
                targetId = mon.id,
                point = mPos,
            });
        }

        // -------------------------------------------------------------------------
        // Helpers & Order Deduplication
        // -------------------------------------------------------------------------
        private static HeroSnap FindNearestLocalVisibleEnemy(TeamPerceptionView view, Vector2 selfPos, float maxDist, out float bestDist)
        {
            HeroSnap best = null;
            bestDist = maxDist;
            float maxSq = maxDist * maxDist;
            for (int i = 0; i < view.VisibleEnemies.Count; i++)
            {
                HeroSnap e = view.VisibleEnemies[i];
                float sq = (new Vector2(e.x, e.y) - selfPos).sqrMagnitude;
                if (sq <= maxSq)
                {
                    float d = Mathf.Sqrt(sq);
                    if (d < bestDist)
                    {
                        bestDist = d;
                        best = e;
                    }
                }
            }
            return best;
        }

        private static HeroSnap SelectBestCombatTarget(
            TeamPerceptionView view, HeroSnap self, Vector2 selfPos, BotTowerView enemyTower,
            float hpPct, float maxDist, out float bestDist)
        {
            HeroSnap best = null;
            bestDist = maxDist;
            float bestScore = float.MinValue;
            float maxSq = maxDist * maxDist;
            for (int i = 0; i < view.VisibleEnemies.Count; i++)
            {
                HeroSnap e = view.VisibleEnemies[i];
                Vector2 ePos = new Vector2(e.x, e.y);
                float sq = (ePos - selfPos).sqrMagnitude;
                if (sq > maxSq) continue;
                float d = Mathf.Sqrt(sq);
                float eHpPct = e.maxHp > 0f ? e.hp / e.maxHp : 1f;
                bool nearInjuredAlly = false;
                for (int a = 0; a < view.Allies.Count; a++)
                {
                    HeroSnap ah = view.Allies[a];
                    if (ah.id == self.id || ah.phase == LanePhase.Dead) continue;
                    if (ah.maxHp > 0f && ah.hp / ah.maxHp < 0.55f &&
                        Vector2.Distance(ePos, new Vector2(ah.x, ah.y)) <= 5.5f)
                    {
                        nearInjuredAlly = true;
                        break;
                    }
                }
                float score = (1.45f - eHpPct) * 2.6f
                    + (eHpPct < 0.28f ? 1.8f : 0f)
                    + (eHpPct < 0.60f ? 0.75f : 0f)
                    + (e.hp < 260f ? 1.2f : 0f)
                    + (nearInjuredAlly ? 1.6f : 0f)
                    + (self.heroId == LaneHeroId.Swordsman && self.swordMarkedTargetId == e.id ? 1.4f : 0f)
                    + (self.heroId == LaneHeroId.LaserShooter ? e.laserStacks * 0.45f : 0f)
                    + ((e.heroId == LaneHeroId.LaserShooter || e.heroId == LaneHeroId.Miravel || e.heroId == LaneHeroId.BombPlanter) ? 0.45f : 0f)
                    - d * 0.22f;
                bool underUnsafeTower = LaneBotMechanics.IsUnsafeTowerPoint(view, self.id, enemyTower, ePos) &&
                    !(eHpPct < 0.20f && hpPct > 0.52f && d < 5.2f);
                if (underUnsafeTower) score -= 4.0f;
                if (score > bestScore)
                {
                    bestScore = score;
                    best = e;
                    bestDist = d;
                }
            }
            return best;
        }

        private bool TryStepOnOrbV060(
            TeamPerceptionView view, HeroSnap self, Vector2 selfPos, BotTowerView enemyTower,
            bool enemyVisible, float enemyDist, float hpPct, out Vector2 orbPos)
        {
            orbPos = Vector2.zero;
            float best = 4.5f;
            bool found = false;
            for (int i = 0; i < view.VisibleOrbs.Count; i++)
            {
                OrbSnap o = view.VisibleOrbs[i];
                bool isOwnHealOrb = o.ownerHeroId == self.id && hpPct < 0.90f;
                bool isSafeEnemyDeny = o.ownerTeam != view.Team && (!enemyVisible || enemyDist > 6.5f);
                if (!isOwnHealOrb && !isSafeEnemyDeny) continue;

                Vector2 p = new Vector2(o.x, o.y);
                if (IsUnsafeTowerZone(view, self, enemyTower, p)) continue;
                float d = Vector2.Distance(selfPos, p);
                if (d < best)
                {
                    best = d;
                    orbPos = p;
                    found = true;
                }
            }
            return found;
        }

        private bool TryFindEnemyCarriedBombEscape(TeamPerceptionView view, HeroSnap self, Vector2 selfPos, out Vector2 escapePos)
        {
            escapePos = selfPos;
            bool carryingImminent = false;
            for (int i = 0; i < view.VisibleEnemyBombs.Count; i++)
            {
                BombSnap b = view.VisibleEnemyBombs[i];
                if (!b.dropped && b.carrierHeroId == self.id && b.timeLeft <= 2.3f)
                {
                    carryingImminent = true;
                    break;
                }
            }
            if (!carryingImminent) return false;

            Vector2 cluster = Vector2.zero;
            int closeAllies = 0;
            for (int i = 0; i < view.Allies.Count; i++)
            {
                HeroSnap a = view.Allies[i];
                if (a.id == self.id || a.phase == LanePhase.Dead) continue;
                Vector2 ap = new Vector2(a.x, a.y);
                if (Vector2.Distance(selfPos, ap) <= 3.6f)
                {
                    cluster += ap;
                    closeAllies++;
                }
            }
            if (closeAllies == 0) return false;
            cluster /= closeAllies;
            Vector2 advanceFallback = team == LaneTeam.Blue ? Vector2.right : Vector2.left;
            Vector2 away = (selfPos - cluster).sqrMagnitude > 0.01f ? (selfPos - cluster).normalized : advanceFallback;
            escapePos = selfPos + away * 3.8f;
            return true;
        }

        private void SendMoveWithRecovery(LaneMatch match, HeroSnap self, Vector2 selfPos, Vector2 destination)
        {
            Vector2 target = destination;
            if (detourHoldTimer > 0f)
            {
                if (detourOverrideDest.sqrMagnitude < 0.01f || (detourOverrideDest - selfPos).sqrMagnitude < 1.5f)
                {
                    detourOverrideDest = ComputeSideDetour(match, selfPos, destination, detourSideSign, team);
                }
                target = detourOverrideDest;
            }
            else if (match.Map != null && (match.Map.NavGrid != null ? !match.Map.NavGrid.IsStaticWalkable(target) : !match.Map.IsWalkable(target)))
            {
                target = match.Map.NearestWalkable(target, false, false);
            }
            SendMoveIfNeeded(match, self, target);
        }

        private static Vector2 ComputeSideDetour(LaneMatch match, Vector2 selfPos, Vector2 dest, float sideSign, LaneTeam team = LaneTeam.Blue)
        {
            Vector2 advanceFallback = team == LaneTeam.Blue ? Vector2.right : Vector2.left;
            Vector2 dir = (dest - selfPos).sqrMagnitude > 0.01f ? (dest - selfPos).normalized : advanceFallback;
            Vector2 perp = new Vector2(-dir.y, dir.x);
            float sign = sideSign >= 0f ? 1f : -1f;
            Vector2[] candidates =
            {
                selfPos + (dir * 0.6f + perp * sign * 0.8f).normalized * 4.5f,
                selfPos + (dir * 0.6f - perp * sign * 0.8f).normalized * 4.5f,
                selfPos + perp * (sign * 4.5f),
                selfPos - perp * (sign * 4.5f),
            };
            for (int i = 0; i < candidates.Length; i++)
            {
                if (match.Map != null && match.Map.IsWalkable(candidates[i])) return candidates[i];
            }
            return match.Map != null ? match.Map.NearestWalkable(selfPos + dir * 2.5f, false, false) : dest;
        }

        private void TryRespondToTimingChecks(LaneMatch match, TeamPerceptionView view, HeroSnap self)
        {
            if (self.phase == LanePhase.Dead || view.TeamTimingChecks.Count == 0) return;
            for (int i = 0; i < view.TeamTimingChecks.Count; i++)
            {
                TimingCheckSnap chk = view.TeamTimingChecks[i];
                if (chk.actorHeroId != self.id || chk.id == lastHandledTimingCheckId) continue;

                uint hash = (uint)(chk.id * 73856093 ^ self.id * 19349663 ^ personality.seed * 83492791);
                float roll = (hash % 100u) / 100f;
                float norm = chk.duration > 0.001f ? chk.elapsed / chk.duration : 0f;
                float targetNorm = roll < skill.timingCheckPassRate
                    ? Mathf.Lerp(chk.sweetStart + 0.05f, chk.sweetEnd - 0.04f, ((hash >> 8) % 100u) / 100f)
                    : Mathf.Max(0.16f, chk.sweetStart - 0.14f);

                if (norm >= targetNorm)
                {
                    lastHandledTimingCheckId = chk.id;
                    TimingChecksIssuedCount++;
                    diagnostics.timingChecksTotal++;
                    if (norm >= chk.sweetStart && norm <= chk.sweetEnd) diagnostics.timingChecksPassed++;
                    LastOrderIssued = LaneOrderKind.TimingCheck;
                    match.EnqueueOrApplyOrder(new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.TimingCheck });
                }
                break;
            }
        }

        private void TryBuyStarter(LaneMatch match, TeamPerceptionView view, HeroSnap self)
        {
            int starterId = LaneBotAdaptiveShop.SelectOpeningStarter(self.heroId, role, self, view.IsStandardMode, out string reason);
            diagnostics.starterSuitabilityReason = reason;
            if (starterId <= 0) return;
            PurchasePlan p = LaneItems.ResolvePurchase(starterId, self.items, self.gold, view.IsStandardMode);
            if (p.CanPurchase)
            {
                diagnostics.starterBoughtId = starterId;
                diagnostics.starterPurchaseSuccess = true;
                match.EnqueueOrApplyOrder(new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.BuyItem, param = starterId });
            }
        }

        private void TryShopNextItem(LaneMatch match, TeamPerceptionView view, HeroSnap self)
        {
            LaneBotAdaptiveShop.EvaluateAndSelectShopPlan(
                match, view, self, memory, role, personality, policyConfig,
                adaptiveBuildPlan, out BotBuildArchetype arch, out int nextPurchaseId, out _, out string shopReason);
            hasShopPlan = true;
            lastShopEvalGold = self.gold;
            lastShopEvalTime = view.MatchTime;
            diagnostics.buildArchetype = arch;
            diagnostics.nextTargetItemId = LaneBotBuilds.SelectNextTargetAdvancedItem(self, adaptiveBuildPlan);
            diagnostics.lastShopChoiceReason = shopReason;
            diagnostics.shopReevaluations++;
            if (nextPurchaseId > 0)
            {
                match.EnqueueOrApplyOrder(new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.BuyItem, param = nextPurchaseId });
            }
        }

        private void SendMoveIfNeeded(LaneMatch match, HeroSnap self, Vector2 destination)
        {
            if (self.phase == LanePhase.Windup) return;
            Vector2 pos = new Vector2(self.x, self.y);
            bool urgentMove = string.Equals(diagnostics.tacticalAction, "DodgeDanger", StringComparison.Ordinal) ||
                string.Equals(diagnostics.tacticalAction, "LADodgePunish", StringComparison.Ordinal) ||
                string.Equals(diagnostics.tacticalAction, "SpreadCarriedBomb", StringComparison.Ordinal) ||
                towerRetreatHoldTimer > 0f || recallInterruptRetreatTimer > 0f || currentDecision.isEmergency;

            // Support ProtectAlly deadband: hold position cleanly near carry instead of micro-step ping-pong
            if (!urgentMove && currentDecision.goal == BotMacroGoalKind.ProtectAlly && !LastTickSawVisibleEnemy &&
                diagnostics.localThreatScore < 0.65f && Vector2.Distance(pos, currentDecision.targetPos) <= 3.6f)
            {
                if (LastOrderIssued == LaneOrderKind.Move || LastOrderIssued == LaneOrderKind.AttackMove || self.speed > 0.2f)
                {
                    SendNonMoveOrder(match, new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.Stop });
                }
                return;
            }

            if (!urgentMove && navCommitHoldTimer > 0f && !LastTickSawVisibleEnemy &&
                currentDecision.goal != BotMacroGoalKind.Retreat && currentDecision.goal != BotMacroGoalKind.Recall &&
                Vector2.Distance(pos, navCommittedDest) > 1.2f)
            {
                destination = navCommittedDest;
            }

            float dToDest = Vector2.Distance(pos, destination);
            bool staticWalkable = match.Map == null || match.Map.NavGrid == null || match.Map.NavGrid.IsStaticWalkable(pos);
            if ((dToDest <= 0.65f || (dToDest <= 2.2f && self.speed < 0.08f && self.phase == LanePhase.Idle)) && staticWalkable)
            {
                if (LastOrderIssued == LaneOrderKind.Move || LastOrderIssued == LaneOrderKind.AttackMove ||
                    self.speed > 0.2f || self.attackTargetKind != (int)LaneTargetKind.None || self.isAttackMoving)
                {
                    SendNonMoveOrder(match, new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.Stop });
                }
                return;
            }
            if (!urgentMove && !LastTickSawVisibleEnemy && hasLastMove &&
                (match.MatchTime - lastNonCombatMoveTime) < 0.45f && Vector2.Distance(lastMoveSent, destination) < 1.15f)
            {
                return;
            }
            if (self.speed > 0.5f && hasLastMove && Vector2.Distance(lastMoveSent, destination) < 0.55f) return;

            if (!urgentMove && !LastTickSawVisibleEnemy && dToDest > 0.4f)
            {
                Vector2 dir = (destination - pos).normalized;
                if (hasLastMoveDir && Vector2.Dot(dir, lastMoveDir) < -0.55f)
                {
                    navReversalCount++;
                    navReversalWindowTimer = 5.0f;
                    if (navReversalCount >= 3)
                    {
                        navReversalCount = 0;
                        navCommitHoldTimer = 1.6f;
                        navCommittedDest = currentDecision.targetPos.sqrMagnitude > 0.01f ? currentDecision.targetPos : destination;
                    }
                }
                lastMoveDir = dir;
                hasLastMoveDir = true;
                lastNonCombatMoveTime = match.MatchTime;
            }

            lastMoveSent = destination;
            hasLastMove = true;
            hasLastAttackMove = false;
            LastOrderIssued = LaneOrderKind.Move;
            match.EnqueueOrApplyOrder(new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.Move, point = destination });
        }

        private void SendNonMoveOrder(LaneMatch match, LaneOrder order)
        {
            hasLastMove = false;
            hasLastAttackMove = false;
            if (order.actorHeroId <= 0 && actorHeroId > 0) order.actorHeroId = actorHeroId;
            LastOrderIssued = order.kind;
            match.EnqueueOrApplyOrder(order);
        }

        private void SendAttackOrderIfNeeded(LaneMatch match, HeroSnap self, LaneOrder order)
        {
            LaneTargetKind expected = order.kind == LaneOrderKind.AttackHero ? LaneTargetKind.Hero
                : (order.kind == LaneOrderKind.AttackMinion ? LaneTargetKind.Minion
                : (order.kind == LaneOrderKind.AttackMonster ? LaneTargetKind.Monster
                : (order.kind == LaneOrderKind.AttackWard ? LaneTargetKind.Ward : LaneTargetKind.Tower)));
            if (self.attackTargetKind == (int)expected && self.attackTargetId == order.targetId &&
                (self.phase == LanePhase.Windup || self.phase == LanePhase.Recover || self.phase == LanePhase.Idle))
            {
                hasLastMove = false;
                hasLastAttackMove = false;
                return;
            }
            SendNonMoveOrder(match, order);
        }

        private void SendAttackMoveIfNeeded(LaneMatch match, TeamPerceptionView view, HeroSnap self, Vector2 destination)
        {
            if (self.phase == LanePhase.Windup) return;
            Vector2 pos = new Vector2(self.x, self.y);
            bool staticWalkable = match.Map == null || match.Map.NavGrid == null || match.Map.NavGrid.IsStaticWalkable(pos);
            float distToDest = Vector2.Distance(pos, destination);

            // Prevent tower-edge AttackMove ping-pong: if safely hovering right outside an untanked enemy tower and destination pushes inside, hold outside cleanly
            BotTowerView nearestTw = FindNearestEnemyTower(view, pos);
            bool towerEdgeHold = false;
            if (nearestTw != null && nearestTw.alive && nearestTw.attackRange > 0.1f && staticWalkable && self.phase == LanePhase.Idle)
            {
                Vector2 twPos = new Vector2(nearestTw.x, nearestTw.y);
                float dSelfTw = Vector2.Distance(pos, twPos);
                float dDestTw = Vector2.Distance(destination, twPos);
                if (towerRetreatHoldTimer > 0f ||
                    (dSelfTw > nearestTw.attackRange + 0.8f && dSelfTw <= nearestTw.attackRange + 3.6f &&
                     dDestTw <= nearestTw.attackRange + 2.4f && IsUnsafeTowerZone(view, self, nearestTw, destination)))
                {
                    towerEdgeHold = true;
                }
            }

            if ((towerEdgeHold || distToDest <= 0.75f || (distToDest <= 2.2f && self.speed < 0.08f)) &&
                self.phase == LanePhase.Idle && staticWalkable)
            {
                if (!HasSafeAttackTargetInRange(match, view, self, pos, nearestTw))
                {
                    if (self.speed > 0.15f || self.isAttackMoving || LastOrderIssued == LaneOrderKind.AttackMove || LastOrderIssued == LaneOrderKind.Move)
                    {
                        SendNonMoveOrder(match, new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.Stop });
                    }
                    return;
                }
            }
            if (self.isAttackMoving &&
                (self.phase == LanePhase.Windup || self.phase == LanePhase.Recover ||
                 (hasLastAttackMove && Vector2.Distance(lastAttackMoveSent, destination) < 1.0f)))
            {
                return;
            }
            hasLastMove = false;
            hasLastAttackMove = true;
            lastAttackMoveSent = destination;
            LastOrderIssued = LaneOrderKind.AttackMove;
            match.EnqueueOrApplyOrder(new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.AttackMove, point = destination });
        }

        private bool HasSafeAttackTargetInRange(LaneMatch match, TeamPerceptionView view, HeroSnap self, Vector2 pos, BotTowerView nearestTw)
        {
            LaneBotMechanics.GetBasicAttackSpec(match.Tuning, self, out float basicRange, out _, out _, out _);
            float checkR = basicRange + 1.5f;
            float checkSq = checkR * checkR;
            for (int i = 0; i < view.VisibleEnemies.Count; i++)
            {
                Vector2 ep = new Vector2(view.VisibleEnemies[i].x, view.VisibleEnemies[i].y);
                if ((ep - pos).sqrMagnitude <= checkSq && !IsUnsafeTowerZone(view, self, nearestTw, ep))
                {
                    return true;
                }
            }
            for (int i = 0; i < view.VisibleEnemyMinions.Count; i++)
            {
                Vector2 mp = new Vector2(view.VisibleEnemyMinions[i].x, view.VisibleEnemyMinions[i].y);
                if ((mp - pos).sqrMagnitude <= checkSq && !IsUnsafeTowerZone(view, self, nearestTw, mp))
                {
                    return true;
                }
            }
            return false;
        }

        private BotTacticalOutput MakeCast(LaneOrderKind kind, Vector2 pt, BotFightStance stance, string label, bool skillshot)
        {
            return new BotTacticalOutput { cmdKind = BotTacticalCmdKind.NonMoveOrder, order = new LaneOrder { team = team, actorHeroId = actorHeroId, kind = kind, point = pt }, stance = stance, actionLabel = label, isSkillshot = skillshot };
        }

        private BotTacticalOutput MakeAttack(LaneOrderKind kind, int targetId, Vector2 pt, BotFightStance stance, string label)
        {
            return new BotTacticalOutput { cmdKind = BotTacticalCmdKind.AttackOrder, order = new LaneOrder { team = team, actorHeroId = actorHeroId, kind = kind, targetId = targetId, point = pt }, stance = stance, actionLabel = label };
        }

        private BotTacticalOutput MakeMove(Vector2 dest, BotFightStance stance, string label)
        {
            return new BotTacticalOutput { cmdKind = BotTacticalCmdKind.Move, moveDest = dest, stance = stance, actionLabel = label };
        }

        private BotTacticalOutput MakeAttackMove(Vector2 dest, BotFightStance stance, string label)
        {
            return new BotTacticalOutput { cmdKind = BotTacticalCmdKind.AttackMove, moveDest = dest, stance = stance, actionLabel = label };
        }

        private static bool HasAlliedSupportNearWave(TeamPerceptionView view, Vector2 center, float radius)
        {
            float rSq = radius * radius;
            for (int i = 0; i < view.AlliedMinions.Count; i++)
            {
                if ((new Vector2(view.AlliedMinions[i].x, view.AlliedMinions[i].y) - center).sqrMagnitude <= rSq) return true;
            }
            for (int i = 0; i < view.Towers.Count; i++)
            {
                BotTowerView t = view.Towers[i];
                if (t.team == view.Team && t.alive && t.attackRange > 0.1f &&
                    (new Vector2(t.x, t.y) - center).sqrMagnitude <= (t.attackRange + 3f) * (t.attackRange + 3f))
                {
                    return true;
                }
            }
            return false;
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
                if (d < bestD) { bestD = d; best = t; }
            }
            return best;
        }

        private static BotTowerView FindStructureById(TeamPerceptionView view, int structureId)
        {
            if (view == null || structureId <= 0) return null;
            for (int i = 0; i < view.Towers.Count; i++)
            {
                if (view.Towers[i].id == structureId) return view.Towers[i];
            }
            return null;
        }

        private bool IsAnyEnemyShootingTowerUnsafe(TeamPerceptionView view, HeroSnap self, Vector2 pos)
        {
            for (int i = 0; i < view.Towers.Count; i++)
            {
                BotTowerView t = view.Towers[i];
                if (t.team != view.Team && t.alive && t.attackRange > 0.1f && IsUnsafeTowerZone(view, self, t, pos)) return true;
            }
            return false;
        }

        private static bool IsUnsafeTowerZone(TeamPerceptionView view, HeroSnap self, BotTowerView enemyTower, Vector2 pos)
        {
            if (enemyTower == null || !enemyTower.alive || enemyTower.attackRange <= 0.1f) return false;
            Vector2 tPos = new Vector2(enemyTower.x, enemyTower.y);
            if (Vector2.Distance(pos, tPos) > enemyTower.attackRange + 0.9f) return false;
            if (enemyTower.visibleTargetId == self.id) return true;
            return !LaneBotMechanics.HasHealthyAlliedMinionUnderTower(view, tPos, enemyTower.attackRange, 140f);
        }

        private static bool IsPointInsideEnemyTower(BotTowerView tw, Vector2 pos)
        {
            return tw != null && tw.alive && tw.attackRange > 0.1f &&
                   Vector2.Distance(pos, new Vector2(tw.x, tw.y)) <= tw.attackRange + 0.5f;
        }

        private static Vector2 ComputeChasePoint(
            LaneMatch match, TeamPerceptionView view, BotMemory memory, HeroSnap self, BotTowerView enemyTower,
            Vector2 selfPos, HeroSnap enemy, Vector2 enemyPos, bool allowDive)
        {
            Vector2 vel = memory != null && enemy != null && memory.TryGetEnemy(enemy.id, out BotEnemyMemory em)
                ? em.lastSeenVel
                : Vector2.zero;
            return ClampSafe(match, view, self, enemyTower, selfPos, enemyPos + vel * 0.58f, allowDive);
        }

        private static Vector2 ClampSafe(LaneMatch match, TeamPerceptionView view, HeroSnap self, BotTowerView enemyTower, Vector2 selfPos, Vector2 desired, bool allowDive)
        {
            if (allowDive || enemyTower == null || !enemyTower.alive || enemyTower.attackRange <= 0.1f) return desired;
            bool unsafePt = IsUnsafeTowerZone(view, self, enemyTower, desired);
            if (!unsafePt) return desired;
            Vector2 tPos = new Vector2(enemyTower.x, enemyTower.y);
            Vector2 retreatFallback = view.Team == LaneTeam.Blue ? Vector2.left : Vector2.right;
            Vector2 dirHome = (view.OwnFountainPos - tPos).sqrMagnitude > 0.01f ? (view.OwnFountainPos - tPos).normalized : retreatFallback;
            return match.Map.ClampInsideLane(tPos + dirHome * (enemyTower.attackRange + 2.6f));
        }

        private static Vector2 FindNearbyUnwardedBush(LaneMatch match, TeamPerceptionView view, Vector2 selfPos)
        {
            Vector2 missSentinel = selfPos + (view != null && view.Team == LaneTeam.Red ? Vector2.left : Vector2.right) * 100f;
            if (match.Map.SylvanData == null || match.Map.SylvanData.bushes == null) return missSentinel;
            float best = 99f;
            Vector2 bestPos = missSentinel;
            for (int bi = 0; bi < match.Map.SylvanData.bushes.Length; bi++)
            {
                BushPolyDto bp = match.Map.SylvanData.bushes[bi];
                if (bp.pts == null || bp.pts.Length == 0) continue;
                Vector2 c = Vector2.zero;
                for (int k = 0; k < bp.pts.Length; k++) c += bp.pts[k].ToVec2();
                c /= bp.pts.Length;
                bool warded = false;
                for (int w = 0; w < view.AlliedWards.Count; w++)
                {
                    if (Vector2.Distance(c, new Vector2(view.AlliedWards[w].x, view.AlliedWards[w].y)) <= 10f) { warded = true; break; }
                }
                if (warded) continue;
                float d = Vector2.Distance(selfPos, c);
                if (d < best) { best = d; bestPos = c; }
            }
            return bestPos;
        }

        private static MonsterSnap FindClosestVisibleMonster(TeamPerceptionView view, Vector2 from, float maxRange)
        {
            MonsterSnap best = null;
            float bestD = maxRange;
            for (int i = 0; i < view.VisibleMonsters.Count; i++)
            {
                MonsterSnap mon = view.VisibleMonsters[i];
                float d = Vector2.Distance(from, new Vector2(mon.x, mon.y));
                if (d < bestD) { bestD = d; best = mon; }
            }
            return best;
        }

        private static MinionSnap FindBridgeMinionForChain(TeamPerceptionView view, Vector2 selfPos, Vector2 enemyPos, float basicRange, float hopRange)
        {
            MinionSnap best = null;
            float bestD = hopRange;
            for (int i = 0; i < view.VisibleEnemyMinions.Count; i++)
            {
                MinionSnap m = view.VisibleEnemyMinions[i];
                Vector2 mPos = new Vector2(m.x, m.y);
                if (Vector2.Distance(selfPos, mPos) > basicRange) continue;
                float dE = Vector2.Distance(mPos, enemyPos);
                if (dE <= bestD) { bestD = dE; best = m; }
            }
            return best;
        }

        private static int CountNearbyEnemyMinions(TeamPerceptionView view, Vector2 center, float radius)
        {
            int c = 0;
            float rSq = radius * radius;
            for (int i = 0; i < view.VisibleEnemyMinions.Count; i++)
            {
                if ((new Vector2(view.VisibleEnemyMinions[i].x, view.VisibleEnemyMinions[i].y) - center).sqrMagnitude <= rSq) c++;
            }
            return c;
        }

        private static int CountStackedEnemyMinions(TeamPerceptionView view, Vector2 center, float radius)
        {
            int c = 0;
            float rSq = radius * radius;
            for (int i = 0; i < view.VisibleEnemyMinions.Count; i++)
            {
                MinionSnap m = view.VisibleEnemyMinions[i];
                if (m.laserStacks > 0 && (new Vector2(m.x, m.y) - center).sqrMagnitude <= rSq) c++;
            }
            return c;
        }

        private static int CountCarriedBombsInRange(TeamPerceptionView view, int planterId, Vector2 selfPos, float radius)
        {
            int c = 0;
            float rSq = radius * radius;
            for (int i = 0; i < view.AlliedBombs.Count; i++)
            {
                BombSnap b = view.AlliedBombs[i];
                if (b.planterHeroId == planterId && !b.dropped && (new Vector2(b.x, b.y) - selfPos).sqrMagnitude <= rSq) c++;
            }
            return c;
        }

        private static string FormatHeroDecisionState(HeroSnap self)
        {
            switch (self.heroId)
            {
                case LaneHeroId.Ogre: return $"RCombo={self.rComboCount} Wind={self.ogreWindupSpeed:0.00}x";
                case LaneHeroId.Miravel: return $"OrbsCD={self.orbCooldown:0.0}s Ward={self.wardTimer:0.0}s";
                case LaneHeroId.Swordsman: return $"W={self.swordStacks} Mark={self.swordMarkedTargetId}";
                case LaneHeroId.LaserShooter: return $"Q={self.cdQ:0.0} W={self.cdW:0.0} E={self.cdE:0.0} R={self.cdR:0.0}";
                case LaneHeroId.AllPassive: return self.passiveAwakened ? "AWAKENED" : $"Q{self.passiveQStacks} W{self.passiveWStacks} E{self.passiveEStacks}";
                case LaneHeroId.BombPlanter: return $"Bombs={self.activeOwnedBombCount} W={self.bombWActive} E={self.cdE:0.0}";
                default: return string.Empty;
            }
        }
    }
}
