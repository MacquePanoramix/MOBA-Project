using System.Collections.Generic;
using UnityEngine;

namespace Moba.LaneSlice
{
    /// <summary>
    /// Modular FoW-respecting bot controller supporting V050 multi-layer AI (TeamPerceptionView,
    /// BotMemory, decentralized BotTeamCommBus pings, 6-role utility/hysteresis macro, adaptive
    /// Standard/QuickTesting builds & L22 6/6/6/4 leveling) plus preserved LegacyV04 baseline.
    /// </summary>
    public sealed class LaneBot
    {
        private static readonly int[] OgreLegacyBuild = { LaneItemIds.BrawlersBuckler, LaneItemIds.ColossusPauldron, LaneItemIds.GiantsHeart, LaneItemIds.ExecutionersAxe };
        private static readonly int[] MiravelLegacyBuild = { LaneItemIds.ManaDewVial, LaneItemIds.TidecallerChalice, LaneItemIds.ChaliceOfLife, LaneItemIds.CowardsShield };
        private static readonly int[] SwordsmanLegacyBuild = { LaneItemIds.MinersHatchet, LaneItemIds.DraconicBlade, LaneItemIds.ExecutionersAxe, LaneItemIds.BlightedThorn };
        private static readonly int[] LaserLegacyBuild = { LaneItemIds.ManaDewVial, LaneItemIds.BananaBlade, LaneItemIds.AstralReservoir, LaneItemIds.ExecutionersAxe };
        private static readonly int[] AllPassiveLegacyBuild = { LaneItemIds.BrawlersBuckler, LaneItemIds.DraconicBlade, LaneItemIds.GiantsHeart, LaneItemIds.ChaliceOfLife };
        private static readonly int[] BombPlanterLegacyBuild = { LaneItemIds.ManaDewVial, LaneItemIds.DraconicBlade, LaneItemIds.GiantsHeart, LaneItemIds.ExecutionersAxe };

        // Shared per-TickBots scratch buffers to avoid allocations in 12-bot simulation
        private static readonly object SharedTickViewLock = new object();
        private static readonly Dictionary<LaneMatch, (int tick, TeamPerceptionView blue, TeamPerceptionView red)> SharedTickViewCache =
            new Dictionary<LaneMatch, (int tick, TeamPerceptionView blue, TeamPerceptionView red)>();

        private readonly LaneTeam team;
        private readonly int actorHeroId;
        private readonly string assignedLane;
        private readonly BotRole role;
        private readonly BotBrainKind brainKind;
        private readonly BotDifficulty difficulty;
        private readonly BotPersonality personality;
        private readonly BotSkillProfile skill;
        private readonly BotTeamCommBus teamComms;
        private readonly BotMemory memory = new BotMemory();
        private readonly LaneBotMacro macro = new LaneBotMacro();
        private readonly BotDiagnosticState diagnostics = new BotDiagnosticState();
        private readonly LaneBotV060 v060Controller;
        private readonly int[] adaptiveBuildPlan = new int[LaneItems.MaxSlots];

        private int lastHandledTimingCheckId;
        private float macroAccum = 99f;
        private float decideAccum = 99f;
        private float comboStepAccum;
        private float wardCheckAccum;
        private float reactionDelayRemaining;
        private int lastThreatSignature;
        private bool retreatingToFountain;
        private bool wasRecalling;
        private float recallInterruptRetreatTimer;
        private bool hasLastMove;
        private Vector2 lastMoveSent;
        private bool hasLastAttackMove;
        private Vector2 lastAttackMoveSent;
        private BotGoalDecision currentDecision;
        private bool hasMacroDecision;
        private readonly List<BotPingMessage> diagPingScratch = new List<BotPingMessage>(8);

        public int ActorHeroId => actorHeroId;
        public LaneTeam Team => team;
        public string AssignedLane => assignedLane;
        public BotRole Role => role;
        public BotBrainKind BrainKind => brainKind;
        public BotDifficulty Difficulty => difficulty;
        public BotPersonality Personality => personality;
        public BotMemory Memory => memory;
        public BotDiagnosticState Diagnostics => diagnostics;
        public BotTeamCommBus TeamComms => teamComms;

        public int TimingChecksIssuedCount { get; private set; }
        public bool LastTickSawVisibleEnemy { get; private set; }
        public LaneOrderKind LastOrderIssued { get; private set; }
        public int SnapshotBuildCount { get; private set; }

        public LaneBot(LaneTeam team) : this(team, 0, null) { }

        public LaneBot(LaneTeam team, int actorHeroId) : this(team, actorHeroId, null) { }

        public LaneBot(LaneTeam team, int actorHeroId, string assignedLane)
            : this(
                team,
                actorHeroId,
                BotRoleUtil.FromLaneString(assignedLane) != BotRole.Auto
                    ? BotRoleUtil.FromLaneString(assignedLane)
                    : BotRole.MidSolo,
                BotBrainKind.V050,
                BotDifficulty.Advanced,
                BotPersonality.Neutral,
                teamComms: null,
                explicitAssignedLane: assignedLane)
        {
        }

        public LaneBot(
            LaneTeam team,
            int actorHeroId,
            BotRole role,
            BotBrainKind brainKind = BotBrainKind.V050,
            BotDifficulty difficulty = BotDifficulty.Advanced,
            BotPersonality? personality = null,
            BotTeamCommBus teamComms = null,
            string explicitAssignedLane = null,
            BotPolicyConfig policyConfig = null)
        {
            this.team = team;
            this.actorHeroId = actorHeroId;
            this.role = role == BotRole.Auto ? BotRole.MidSolo : role;
            this.assignedLane = !string.IsNullOrEmpty(explicitAssignedLane)
                ? explicitAssignedLane
                : BotRoleUtil.ShortLabel(this.role);
            this.brainKind = brainKind;
            this.difficulty = difficulty;
            this.personality = personality ?? BotPersonality.Neutral;
            this.skill = LaneBotDifficulty.GetProfile(this.difficulty);
            this.teamComms = teamComms;

            diagnostics.actorHeroId = actorHeroId;
            diagnostics.team = team;
            diagnostics.role = this.role;
            diagnostics.brainKind = this.brainKind;
            diagnostics.difficulty = this.difficulty;

            if (this.brainKind == BotBrainKind.V060)
            {
                v060Controller = new LaneBotV060(
                    this.team, this.actorHeroId, this.role, this.difficulty,
                    this.personality, this.skill, this.teamComms, this.memory,
                    this.diagnostics, policyConfig);
            }
        }

        /// <summary>
        /// Ticks a group of bots on the same match using ONE shared LaneSnapshot and at most one
        /// Blue + one Red TeamPerceptionView per simulation tick (eliminates 12x duplicate snapshots).
        /// </summary>
        public static void TickBots(LaneMatch match, IReadOnlyList<LaneBot> bots, float dt)
        {
            TickBotsWithSnapshot(match, bots, dt);
        }

        public static LaneSnapshot TickBotsWithSnapshot(LaneMatch match, IReadOnlyList<LaneBot> bots, float dt)
        {
            if (match == null || match.IsGameOver) return null;

            LaneSnapshot snap = match.Snapshot();
            if (bots == null || bots.Count == 0) return snap;

            TeamPerceptionView blueView = null;
            TeamPerceptionView redView = null;

            for (int i = 0; i < bots.Count; i++)
            {
                LaneBot b = bots[i];
                if (b == null) continue;
                TeamPerceptionView view;
                if (b.team == LaneTeam.Blue)
                {
                    if (blueView == null) blueView = TeamPerceptionView.Build(match, snap, LaneTeam.Blue);
                    view = blueView;
                }
                else
                {
                    if (redView == null) redView = TeamPerceptionView.Build(match, snap, LaneTeam.Red);
                    view = redView;
                }
                b.TickWithView(match, view, dt);
            }
            return snap;
        }

        public void Tick(LaneMatch match, float dt)
        {
            if (match == null || match.IsGameOver) return;

            int tick = match.TickCount;
            TeamPerceptionView view = null;
            lock (SharedTickViewLock)
            {
                if (SharedTickViewCache.TryGetValue(match, out var cached) && cached.tick == tick)
                {
                    view = team == LaneTeam.Blue ? cached.blue : cached.red;
                }
                if (view == null)
                {
                    LaneSnapshot snap = match.Snapshot();
                    SnapshotBuildCount++;
                    view = TeamPerceptionView.Build(match, snap, team);
                    if (cached.tick == tick)
                    {
                        if (team == LaneTeam.Blue) cached.blue = view;
                        else cached.red = view;
                        SharedTickViewCache[match] = cached;
                    }
                    else
                    {
                        SharedTickViewCache[match] = (
                            tick,
                            team == LaneTeam.Blue ? view : null,
                            team == LaneTeam.Red ? view : null);
                    }
                }
            }

            TickWithView(match, view, dt);
        }

        public void TickWithView(LaneMatch match, TeamPerceptionView view, float dt)
        {
            if (match == null || view == null || view.GameOver) return;

            if (brainKind == BotBrainKind.V060 && v060Controller != null)
            {
                v060Controller.TickWithView(match, view, dt);
                LastOrderIssued = v060Controller.LastOrderIssued;
                LastTickSawVisibleEnemy = v060Controller.LastTickSawVisibleEnemy;
                TimingChecksIssuedCount = v060Controller.TimingChecksIssuedCount;
                return;
            }

            HeroSnap self = view.FindAlly(actorHeroId);
            if (self == null) return;

            diagnostics.actorHeroId = self.id;
            diagnostics.heroId = self.heroId;
            diagnostics.lastDecisionTick = view.Tick;

            HeroSnap nearestEnemy = FindNearestVisibleEnemy(view, self);
            LastTickSawVisibleEnemy = nearestEnemy != null;

            // Layer 7 (30 Hz): Immediate skill checks, skill leveling & fountain shopping
            TryRespondToTimingChecks(match, view, self);

            if (self.skillPoints > 0)
            {
                if (brainKind == BotBrainKind.LegacyV04)
                {
                    TrySkillUpLegacy(match, self);
                }
                else
                {
                    LaneAbilitySlot slot = LaneBotBuilds.SelectNextSkillToLevel(self, role, match.Tuning);
                    if (slot != LaneAbilitySlot.None)
                    {
                        match.EnqueueOrApplyOrder(new LaneOrder
                        {
                            team = team,
                            actorHeroId = self.id,
                            kind = LaneOrderKind.LevelAbility,
                            param = (int)slot,
                        });
                    }
                }
            }

            Vector2 selfPos = new Vector2(self.x, self.y);
            bool inFountain = match.Map.IsInFountain(team, selfPos);
            recallInterruptRetreatTimer = Mathf.Max(0f, recallInterruptRetreatTimer - dt);
            if (self.phase == LanePhase.Dead || inFountain)
            {
                if (view.IsStandardMode && self.starterItemId == 0 && !match.Tuning.outerTowerEndsMatch)
                {
                    TryBuyStarter(match, view, self);
                }
                TryShopNextItem(match, view, self);
            }

            if (self.phase == LanePhase.Dead)
            {
                hasLastMove = false;
                hasLastAttackMove = false;
                wasRecalling = false;
                recallInterruptRetreatTimer = 0f;
                return;
            }

            if (wasRecalling && self.phase != LanePhase.Recalling && !inFountain)
            {
                recallInterruptRetreatTimer = 3.0f;
            }
            wasRecalling = self.phase == LanePhase.Recalling;

            if (self.phase == LanePhase.Recalling)
            {
                hasLastMove = false;
                hasLastAttackMove = false;
                if ((brainKind == BotBrainKind.V050 || brainKind == BotBrainKind.LegacyV04) &&
                    LaneBotMechanics.HasImmediateRecallThreat(view, selfPos, nearestEnemy, 6.5f))
                {
                    // Cancel unsafe Recall under immediate visible threat
                    SendMoveIfNeeded(match, self, view.OwnFountainPos);
                }
                return;
            }

            // Ogre R channel feeds rapid Q/W combo queue only against visible targets
            if (self.heroId == LaneHeroId.Ogre && self.phase == LanePhase.Channeling && self.activeSlot == LaneAbilitySlot.R)
            {
                comboStepAccum += dt;
                if (comboStepAccum >= 0.28f && self.rComboCount < match.Tuning.ogreRMaxStrikes && nearestEnemy != null)
                {
                    comboStepAccum = 0f;
                    Vector2 aim = new Vector2(nearestEnemy.x, nearestEnemy.y);
                    LaneOrderKind pick = (self.rComboCount % 2 == 0) ? LaneOrderKind.CastQ : LaneOrderKind.CastW;
                    hasLastMove = false;
                    hasLastAttackMove = false;
                    LastOrderIssued = pick;
                    match.EnqueueOrApplyOrder(new LaneOrder { team = team, actorHeroId = self.id, kind = pick, point = aim });
                }
                return;
            }

            if (brainKind == BotBrainKind.LegacyV04)
            {
                TickLegacyV04(match, view, self, selfPos, inFountain, nearestEnemy, dt);
                return;
            }

            // Layer 1 & 2 & 3 (~2 Hz Macro + ~5 Hz Action cadence + instant emergency override)
            memory.Update(view, self, match.Map);
            LaneBotBuilds.BuildAdaptivePlan(self.heroId, role, self, memory, view.IsStandardMode, adaptiveBuildPlan, out BotBuildArchetype arch);
            diagnostics.buildArchetype = arch;
            diagnostics.nextTargetItemId = LaneBotBuilds.SelectNextTargetAdvancedItem(self, adaptiveBuildPlan);
            diagnostics.visibleEnemyCount = view.VisibleEnemies.Count;
            diagnostics.knownEnemyCount = memory.KnownActiveEnemyCount(view.MatchTime);
            diagnostics.trackedCampCount = memory.Camps.Count;
            diagnostics.activePingCount = teamComms != null ? teamComms.ActiveCount(view.MatchTime) : 0;

            macroAccum += dt;
            float hpPct = self.maxHp > 0f ? self.hp / self.maxHp : 1f;
            bool needQuickMacro = !hasMacroDecision || hpPct < 0.26f || (inFountain && macroAccum >= 0.20f);
            if (macroAccum >= 0.50f || needQuickMacro)
            {
                float macroDt = hasMacroDecision ? macroAccum : dt;
                macroAccum = 0f;
                currentDecision = macro.Evaluate(match, view, memory, teamComms, self, role, personality, adaptiveBuildPlan, macroDt);
                hasMacroDecision = true;
                diagnostics.heroDecisionState = FormatHeroDecisionState(self);
                diagnostics.localThreatScore = LaneBotMechanics.EvaluateDangerAtPoint(match, view, self, selfPos, FindNearestEnemyTower(view, selfPos));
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

            decideAccum += dt;
            wardCheckAccum += dt;
            UpdateReactionTimer(view, self, nearestEnemy, dt);
            float interval = Mathf.Max(0.08f, skill.tacticalIntervalSec);
            if (decideAccum < interval) return;
            decideAccum = 0f;

            ExecuteV050Decision(match, view, self, selfPos, inFountain, nearestEnemy);
        }

        private void UpdateReactionTimer(TeamPerceptionView view, HeroSnap self, HeroSnap nearestEnemy, float dt)
        {
            int sig = 0;
            if (nearestEnemy != null)
            {
                sig = nearestEnemy.id * 37 + (int)nearestEnemy.activeSlot * 7 + (int)nearestEnemy.phase;
            }
            for (int i = 0; i < view.VisibleMonsters.Count; i++)
            {
                if (view.VisibleMonsters[i].slamWindup) { sig ^= 0x4001; break; }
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

        private void ExecuteV050Decision(
            LaneMatch match,
            TeamPerceptionView view,
            HeroSnap self,
            Vector2 selfPos,
            bool inFountain,
            HeroSnap enemy)
        {
            if (view.IsStandardMode && !view.BaseGatesOpen) return;

            if (self.heroId == LaneHeroId.Miravel && self.phase == LanePhase.Channeling && self.activeSlot == LaneAbilitySlot.R)
            {
                return;
            }

            BotTowerView enemyTower = FindNearestEnemyTower(view, selfPos);
            float hpPct = self.maxHp > 0f ? self.hp / self.maxHp : 1f;
            bool enemyVisible = enemy != null;
            Vector2 enemyPos = enemyVisible ? new Vector2(enemy.x, enemy.y) : currentDecision.targetPos;
            float enemyDist = enemyVisible ? Vector2.Distance(selfPos, enemyPos) : 99f;
            bool allowTowerDive = enemyVisible &&
                (enemy.hp / Mathf.Max(1f, enemy.maxHp)) < 0.18f &&
                hpPct > 0.55f &&
                enemyDist < 4.5f;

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
                SendMoveIfNeeded(match, self, view.OwnFountainPos);
                return;
            }

            if (currentDecision.goal == BotMacroGoalKind.Retreat)
            {
                diagnostics.tacticalAction = "Retreat";
                Vector2 retreatTarget = currentDecision.targetPos.sqrMagnitude > 0.01f
                    ? currentDecision.targetPos
                    : view.OwnFountainPos;
                SendMoveIfNeeded(match, self, retreatTarget);
                return;
            }

            // Immediate unsafe-tower step-out guard
            if (enemyTower != null && enemyTower.alive && enemyTower.attackRange > 0.1f && !allowTowerDive)
            {
                Vector2 tPos = new Vector2(enemyTower.x, enemyTower.y);
                float distToTower = Vector2.Distance(selfPos, tPos);
                bool towerTargetingMe = enemyTower.visibleTargetId == self.id;
                bool unsafeInside = distToTower <= enemyTower.attackRange + 0.9f &&
                    !HasHealthyFriendlyMinionUnderTower(view, tPos, enemyTower.attackRange);
                if (towerTargetingMe || unsafeInside)
                {
                    Vector2 dirHome = (view.OwnFountainPos - tPos).sqrMagnitude > 0.01f
                        ? (view.OwnFountainPos - tPos).normalized
                        : (team == LaneTeam.Blue ? Vector2.left : Vector2.right);
                    Vector2 safeSpot = tPos + dirHome * (enemyTower.attackRange + 2.2f);
                    SendMoveIfNeeded(match, self, match.Map.ClampInsideLane(safeSpot));
                    return;
                }
            }

            if (currentDecision.goal == BotMacroGoalKind.Ward && view.IsStandardMode && self.wardCharges > 0)
            {
                float dWard = Vector2.Distance(selfPos, currentDecision.targetPos);
                if (dWard <= 8.5f)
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
                SendMoveIfNeeded(match, self, currentDecision.targetPos);
                return;
            }

            // Opportunistic 1-tick warding while pushing forward in Standard modes
            if (wardCheckAccum >= 2.5f && view.IsStandardMode && self.wardCharges > 0 && hpPct >= 0.50f &&
                Vector2.Distance(selfPos, view.OwnFountainPos) > 22f && (!enemyVisible || enemyDist > 6.5f))
            {
                wardCheckAccum = 0f;
                bool wantSentry = self.wardCharges >= 2 && view.VisibleEnemyWards.Count == 0;
                Vector2 wardTarget = selfPos;
                if (match.Map.SylvanData != null && match.Map.SylvanData.bushes != null && match.Map.SylvanData.bushes.Length > 0)
                {
                    float bestB = 99f;
                    for (int bi = 0; bi < match.Map.SylvanData.bushes.Length; bi++)
                    {
                        BushPolyDto bp = match.Map.SylvanData.bushes[bi];
                        if (bp.pts == null || bp.pts.Length == 0) continue;
                        Vector2 c = Vector2.zero;
                        for (int p = 0; p < bp.pts.Length; p++) c += bp.pts[p].ToVec2();
                        c /= bp.pts.Length;
                        float d = Vector2.Distance(selfPos, c);
                        if (d <= 8.5f && d < bestB)
                        {
                            bestB = d;
                            wardTarget = c;
                        }
                    }
                }
                if (Vector2.Distance(selfPos, wardTarget) < 0.25f)
                {
                    Vector2 fDir = (view.EnemyFountainPos - view.OwnFountainPos).sqrMagnitude > 0.01f
                        ? (view.EnemyFountainPos - view.OwnFountainPos).normalized
                        : (team == LaneTeam.Blue ? Vector2.right : Vector2.left);
                    wardTarget = selfPos + fDir * 3.0f;
                }
                if (!IsUnsafeTowerZone(view, self, enemyTower, wardTarget))
                {
                    SendNonMoveOrder(match, new LaneOrder
                    {
                        team = team,
                        actorHeroId = self.id,
                        kind = wantSentry ? LaneOrderKind.PlaceSentryWard : LaneOrderKind.PlaceObserverWard,
                        point = wardTarget,
                    });
                    return;
                }
            }

            // Counter-ward visible enemy wards opportunistically
            if (view.VisibleEnemyWards.Count > 0 && self.heroId != LaneHeroId.Ogre)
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

            if (currentDecision.goal == BotMacroGoalKind.ContestObjective)
            {
                float dObj = Vector2.Distance(selfPos, currentDecision.targetPos);
                if (dObj > 3.2f)
                {
                    SendMoveIfNeeded(match, self, currentDecision.targetPos);
                    return;
                }
                if (view.VisibleMonsters.Count > 0)
                {
                    MonsterSnap mon = FindClosestVisibleMonster(view, selfPos, 10f);
                    if (mon != null)
                    {
                        EngageMonster(match, self, mon);
                        return;
                    }
                }
                if (!enemyVisible || enemyDist > 6.5f)
                {
                    if (dObj > 1.2f)
                    {
                        SendMoveIfNeeded(match, self, currentDecision.targetPos);
                    }
                    return;
                }
            }

            // Pick up Miravel healing orbs safely nearby
            if (TryStepOnOrb(view, self, selfPos, enemyTower, out Vector2 orbPos))
            {
                SendMoveIfNeeded(match, self, orbPos);
                return;
            }

            // Jungle farm / invade using BotCampMemory anchors + visible monsters + Stage 5 slam avoidance
            if (BotRoleUtil.IsJungler(role) &&
                (currentDecision.goal == BotMacroGoalKind.Farm ||
                 currentDecision.goal == BotMacroGoalKind.Invade ||
                 currentDecision.goal == BotMacroGoalKind.Roam))
            {
                if (reactionDelayRemaining <= 0f &&
                    LaneBotMechanics.HasNearbySlamTelegraph(view, selfPos, out Vector2 slamEscape) &&
                    LaneBotDifficulty.DeterministicUnitFloat(personality.seed + self.id, view.Tick / 3, 29) <= skill.dodgeConsistency)
                {
                    Vector2 safeSlamStep = match.Map.ClampInsideLane(slamEscape);
                    if (match.Map.IsWalkable(safeSlamStep))
                    {
                        diagnostics.dodgesAttempted++;
                        diagnostics.tacticalAction = "DodgeMonsterSlam";
                        SendMoveIfNeeded(match, self, safeSlamStep);
                        return;
                    }
                }
                MonsterSnap nearMon = LaneBotMechanics.SelectBestJungleTarget(view, self, selfPos, 14f);
                if (nearMon != null)
                {
                    diagnostics.tacticalAction = "JungleClear";
                    EngageMonster(match, self, nearMon);
                    return;
                }
                if (enemy == null && Vector2.Distance(selfPos, currentDecision.targetPos) > 2.2f)
                {
                    SendMoveIfNeeded(match, self, currentDecision.targetPos);
                    return;
                }
            }

            // Support farm etiquette: avoid stealing carry's minion kills while carry is nearby
            bool suppressLastHit = false;
            if (role == BotRole.Support)
            {
                for (int i = 0; i < view.Allies.Count; i++)
                {
                    HeroSnap a = view.Allies[i];
                    if (a.id == self.id || a.phase == LanePhase.Dead) continue;
                    if (Vector2.Distance(selfPos, new Vector2(a.x, a.y)) <= 8.5f)
                    {
                        suppressLastHit = true;
                        break;
                    }
                }
            }

            // Stage 5: Legitimate windup & Swordsman Hit-2 preservation
            if (LaneBotMechanics.ShouldPreserveActiveAnimation(self, skill, hpPct, urgentDodge: false))
            {
                diagnostics.windupsPreserved++;
                diagnostics.tacticalAction = "PreserveWindup";
                return;
            }

            // Stage 5: Local danger evaluation & intelligent dodging (respects legal reaction delay & trade-offs)
            if (reactionDelayRemaining <= 0f &&
                LaneBotMechanics.TryFindBestDodgeMove(
                    match, view, self, enemy, enemyTower, view.OwnFountainPos, skill,
                    personality.seed + self.id, out Vector2 dodgeDest, out _) &&
                !LaneBotMechanics.ShouldPreserveActiveAnimation(self, skill, hpPct, urgentDodge: true))
            {
                diagnostics.dodgesAttempted++;
                diagnostics.tacticalAction = "DodgeDanger";
                SendMoveIfNeeded(match, self, dodgeDest);
                return;
            }

            // Gank / Defend / Protect / Regroup travel when objective is distant and no visible enemy is right here
            if (!enemyVisible &&
                (currentDecision.goal == BotMacroGoalKind.Gank ||
                 currentDecision.goal == BotMacroGoalKind.Countergank ||
                 currentDecision.goal == BotMacroGoalKind.Defend ||
                 currentDecision.goal == BotMacroGoalKind.ProtectAlly ||
                 currentDecision.goal == BotMacroGoalKind.Regroup) &&
                Vector2.Distance(selfPos, currentDecision.targetPos) > 7.5f)
            {
                Vector2 movePt = LaneBotMechanics.TryComputeBarricadeDetour(match, view, self.id, selfPos, currentDecision.targetPos, out Vector2 detourTravel)
                    ? detourTravel
                    : currentDecision.targetPos;
                SendMoveIfNeeded(match, self, movePt);
                return;
            }

            // Siege tower / Barracks / Core push when vulnerable and safe from untanked shooting towers
            if (currentDecision.goal == BotMacroGoalKind.Siege)
            {
                BotTowerView siegeTarget = FindStructureById(view, currentDecision.targetId);
                if (siegeTarget == null || !siegeTarget.alive || siegeTarget.invulnerable)
                {
                    siegeTarget = enemyTower != null && enemyTower.alive && !enemyTower.invulnerable ? enemyTower : null;
                }
                if (siegeTarget != null)
                {
                    var tPos = new Vector2(siegeTarget.x, siegeTarget.y);
                    bool isNonShooting = siegeTarget.attackRange <= 0.1f;
                    float attackApproachRange = isNonShooting ? 12.0f : 6.8f;
                    float distToStruct = Vector2.Distance(selfPos, tPos);
                    if (!IsAnyEnemyShootingTowerUnsafe(view, self, tPos) &&
                        distToStruct <= attackApproachRange &&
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
                    if (isNonShooting && self.heroId == LaneHeroId.Ogre && !IsAnyEnemyShootingTowerUnsafe(view, self, tPos) && distToStruct > 4.5f && !enemyVisible)
                    {
                        diagnostics.tacticalAction = $"EscortSiege_{siegeTarget.structureKind}";
                        SendMoveIfNeeded(match, self, tPos);
                        return;
                    }
                }
            }

            Vector2 advanceFallback = currentDecision.targetPos.sqrMagnitude > 0.01f
                ? currentDecision.targetPos
                : GetRoleAdvancePoint(match, view, role, selfPos);

            BotTacticalOutput tac = LaneBotTactics.ExecuteTacticalStep(
                match, view, memory, self, enemy, enemyTower, currentDecision, skill, personality, suppressLastHit, advanceFallback);
            diagnostics.fightStance = tac.stance;
            diagnostics.tacticalAction = tac.actionLabel ?? string.Empty;
            if (tac.isSkillshot) diagnostics.skillshotsCast++;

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
                        ? detour
                        : tac.moveDest;
                    SendMoveIfNeeded(match, self, dest);
                    break;
                }
                case BotTacticalCmdKind.AttackMove:
                {
                    Vector2 dest = LaneBotMechanics.TryComputeBarricadeDetour(match, view, self.id, selfPos, tac.moveDest, out Vector2 detour)
                        ? detour
                        : tac.moveDest;
                    if (detour != tac.moveDest && LaneBotMechanics.IsPointNearFailedEnemyBarricade(view, self.id, selfPos, 1.4f))
                    {
                        SendMoveIfNeeded(match, self, detour);
                    }
                    else
                    {
                        SendAttackMoveIfNeeded(match, self, dest);
                    }
                    break;
                }
            }
        }

        private void TickLegacyV04(
            LaneMatch match,
            TeamPerceptionView view,
            HeroSnap self,
            Vector2 selfPos,
            bool inFountain,
            HeroSnap enemy,
            float dt)
        {
            decideAccum += dt;
            wardCheckAccum += dt;
            if (decideAccum < 0.24f) return;
            decideAccum = 0f;

            bool enemyVisible = enemy != null;
            Vector2 advancePoint = GetRoleAdvancePoint(match, view, role, selfPos);
            Vector2 enemyPos = enemyVisible ? new Vector2(enemy.x, enemy.y) : advancePoint;
            Vector2 ownFountain = view.OwnFountainPos;
            float hpPct = self.maxHp > 0f ? self.hp / self.maxHp : 1f;

            if (retreatingToFountain)
            {
                bool manaSafe = self.resourceKind != HeroResourceKind.Mana || self.maxMana <= 0f || (self.mana / self.maxMana) >= 0.45f;
                if (inFountain && hpPct >= 0.82f && manaSafe)
                {
                    retreatingToFountain = false;
                }
                else
                {
                    BotTowerView legTower = FindNearestEnemyTower(view, selfPos);
                    float legEnemyDist = enemyVisible ? Vector2.Distance(selfPos, enemyPos) : 99f;
                    if (view.IsStandardMode && !inFountain && recallInterruptRetreatTimer <= 0f &&
                        LaneBotMechanics.IsSafeToChannelRecall(view, self, selfPos, legTower, enemyVisible, legEnemyDist))
                    {
                        SendNonMoveOrder(match, new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.Recall });
                        return;
                    }
                    SendMoveIfNeeded(match, self, ownFountain);
                    return;
                }
            }
            else if (hpPct < 0.24f || (self.resourceKind == HeroResourceKind.Mana && self.maxMana > 0f && self.mana < 28f && hpPct < 0.70f))
            {
                retreatingToFountain = true;
                BotTowerView legTower = FindNearestEnemyTower(view, selfPos);
                float legEnemyDist = enemyVisible ? Vector2.Distance(selfPos, enemyPos) : 99f;
                if (view.IsStandardMode && !inFountain && recallInterruptRetreatTimer <= 0f &&
                    LaneBotMechanics.IsSafeToChannelRecall(view, self, selfPos, legTower, enemyVisible, legEnemyDist))
                {
                    SendNonMoveOrder(match, new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.Recall });
                    return;
                }
                SendMoveIfNeeded(match, self, ownFountain);
                return;
            }

            if (view.IsStandardMode && !view.BaseGatesOpen) return;

            if (self.heroId == LaneHeroId.Miravel && self.phase == LanePhase.Channeling && self.activeSlot == LaneAbilitySlot.R)
            {
                return;
            }

            BotTowerView enemyTower = FindNearestEnemyTower(view, selfPos);
            float enemyDist = enemyVisible ? Vector2.Distance(selfPos, enemyPos) : 99f;
            bool enemyIsOneShotDive = enemyVisible &&
                (enemy.hp / Mathf.Max(1f, enemy.maxHp)) < 0.18f &&
                hpPct > 0.55f &&
                enemyDist < 4.5f;

            if (enemyTower != null && enemyTower.alive && enemyTower.attackRange > 0.1f && !enemyIsOneShotDive)
            {
                Vector2 tPos = new Vector2(enemyTower.x, enemyTower.y);
                float distToTower = Vector2.Distance(selfPos, tPos);
                bool towerTargetingMe = enemyTower.visibleTargetId == self.id;
                bool unsafeInside = distToTower <= enemyTower.attackRange + 0.9f &&
                    !HasHealthyFriendlyMinionUnderTower(view, tPos, enemyTower.attackRange);
                if (towerTargetingMe || unsafeInside)
                {
                    Vector2 dirHome = (ownFountain - tPos).sqrMagnitude > 0.01f
                        ? (ownFountain - tPos).normalized
                        : (team == LaneTeam.Blue ? Vector2.left : Vector2.right);
                    Vector2 safeSpot = tPos + dirHome * (enemyTower.attackRange + 2.2f);
                    SendMoveIfNeeded(match, self, match.Map.ClampInsideLane(safeSpot));
                    return;
                }
            }

            if (TryStepOnOrb(view, self, selfPos, enemyTower, out Vector2 orbPos))
            {
                SendMoveIfNeeded(match, self, orbPos);
                return;
            }

            if (view.IsStandardMode && TickStandardMacroLegacy(match, view, self, selfPos, hpPct, enemyVisible, enemyDist))
            {
                return;
            }

            DispatchHeroKit(match, view, self, enemy, enemyTower, ownFountain, selfPos, enemyPos, enemyVisible, enemyDist, enemyIsOneShotDive, advancePoint, suppressLastHits: false);
        }

        private void DispatchHeroKit(
            LaneMatch match,
            TeamPerceptionView view,
            HeroSnap self,
            HeroSnap enemy,
            BotTowerView enemyTower,
            Vector2 ownFountain,
            Vector2 selfPos,
            Vector2 enemyPos,
            bool enemyVisible,
            float enemyDist,
            bool allowTowerDive,
            Vector2 advanceTarget,
            bool suppressLastHits)
        {
            switch (self.heroId)
            {
                case LaneHeroId.Ogre:
                    TickOgre(match, view, self, enemy, enemyTower, ownFountain, selfPos, enemyPos, enemyVisible, enemyDist, allowTowerDive, advanceTarget);
                    break;
                case LaneHeroId.Miravel:
                    TickMiravel(match, view, self, enemy, enemyTower, ownFountain, selfPos, enemyPos, enemyVisible, enemyDist, allowTowerDive, advanceTarget, suppressLastHits);
                    break;
                case LaneHeroId.Swordsman:
                    TickSwordsman(match, view, self, enemy, enemyTower, ownFountain, selfPos, enemyPos, enemyVisible, enemyDist, allowTowerDive, advanceTarget, suppressLastHits);
                    break;
                case LaneHeroId.LaserShooter:
                    TickLaserShooter(match, view, self, enemy, enemyTower, ownFountain, selfPos, enemyPos, enemyVisible, enemyDist, allowTowerDive, advanceTarget, suppressLastHits);
                    break;
                case LaneHeroId.AllPassive:
                    TickAllPassive(match, view, self, enemy, enemyTower, ownFountain, selfPos, enemyPos, enemyVisible, enemyDist, allowTowerDive, advanceTarget, suppressLastHits);
                    break;
                case LaneHeroId.BombPlanter:
                    TickBombPlanter(match, view, self, enemy, enemyTower, ownFountain, selfPos, enemyPos, enemyVisible, enemyDist, allowTowerDive, advanceTarget, suppressLastHits);
                    break;
            }
        }

        private void EngageMonster(LaneMatch match, HeroSnap self, MonsterSnap mon)
        {
            var mPos = new Vector2(mon.x, mon.y);
            float dist = Vector2.Distance(new Vector2(self.x, self.y), mPos);
            if (self.heroId == LaneHeroId.Ogre)
            {
                if (dist > 2.65f)
                {
                    SendMoveIfNeeded(match, self, mPos);
                    return;
                }
                if (dist <= 3.6f && self.rankQ >= 1 && self.cdQ <= 0f)
                {
                    SendNonMoveOrder(match, new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.CastQ, point = mPos });
                    return;
                }
                if (dist <= 2.8f && self.rankW >= 1 && self.cdW <= 0f)
                {
                    SendNonMoveOrder(match, new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.CastW, point = mPos });
                    return;
                }
                if (dist <= 2.3f && self.rankE >= 1 && self.cdE <= 0f)
                {
                    SendNonMoveOrder(match, new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.CastE, point = mPos });
                    return;
                }
                SendMoveIfNeeded(match, self, mPos);
                return;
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

        private void TryRespondToTimingChecks(LaneMatch match, TeamPerceptionView view, HeroSnap self)
        {
            if (self.phase == LanePhase.Dead || view.TeamTimingChecks.Count == 0) return;
            for (int i = 0; i < view.TeamTimingChecks.Count; i++)
            {
                TimingCheckSnap chk = view.TeamTimingChecks[i];
                if (chk.actorHeroId != self.id || chk.id == lastHandledTimingCheckId) continue;

                uint hash = (uint)(chk.id * 73856093 ^ self.id * 19349663 ^ personality.seed * 83492791);
                float roll = (hash % 100u) / 100f;
                float passRate = brainKind == BotBrainKind.V050 ? skill.timingCheckPassRate : 0.75f;
                float norm = chk.duration > 0.001f ? chk.elapsed / chk.duration : 0f;
                float targetNorm = roll < passRate
                    ? Mathf.Lerp(chk.sweetStart + 0.05f, chk.sweetEnd - 0.04f, ((hash >> 8) % 100u) / 100f)
                    : Mathf.Max(0.16f, chk.sweetStart - 0.14f);

                if (norm >= targetNorm)
                {
                    lastHandledTimingCheckId = chk.id;
                    TimingChecksIssuedCount++;
                    diagnostics.timingChecksTotal++;
                    if (norm >= chk.sweetStart && norm <= chk.sweetEnd) diagnostics.timingChecksPassed++;
                    LastOrderIssued = LaneOrderKind.TimingCheck;
                    match.EnqueueOrApplyOrder(new LaneOrder
                    {
                        team = team,
                        actorHeroId = self.id,
                        kind = LaneOrderKind.TimingCheck,
                    });
                }
                break;
            }
        }

        private void SendMoveIfNeeded(LaneMatch match, HeroSnap self, Vector2 destination)
        {
            if (self.speed > 0.5f && hasLastMove && Vector2.Distance(lastMoveSent, destination) < 0.6f)
            {
                return;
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
            LaneTargetKind expected = order.kind == LaneOrderKind.AttackHero
                ? LaneTargetKind.Hero
                : (order.kind == LaneOrderKind.AttackMinion ? LaneTargetKind.Minion
                : (order.kind == LaneOrderKind.AttackMonster ? LaneTargetKind.Monster
                : (order.kind == LaneOrderKind.AttackWard ? LaneTargetKind.Ward : LaneTargetKind.Tower)));
            if (self.attackTargetKind == (int)expected &&
                self.attackTargetId == order.targetId &&
                (self.phase == LanePhase.Windup || self.phase == LanePhase.Recover || self.phase == LanePhase.Idle))
            {
                hasLastMove = false;
                hasLastAttackMove = false;
                return;
            }
            SendNonMoveOrder(match, order);
        }

        private void SendAttackMoveIfNeeded(LaneMatch match, HeroSnap self, Vector2 destination)
        {
            if (self.isAttackMoving &&
                (self.phase == LanePhase.Windup ||
                 self.phase == LanePhase.Recover ||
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

        private void TickOgre(LaneMatch match, TeamPerceptionView view, HeroSnap self, HeroSnap enemy, BotTowerView enemyTower, Vector2 ownFountain,
            Vector2 selfPos, Vector2 enemyPos, bool enemyVisible, float enemyDist, bool allowTowerDive, Vector2 advanceTarget)
        {
            bool enemyUnderUnsafeTower = !allowTowerDive && IsUnsafeTowerZone(view, self, enemyTower, enemyPos);

            if (enemyVisible && !enemyUnderUnsafeTower && enemyDist <= 3.6f && self.rankR >= 1 && self.cdR <= 0f && enemy.hp / enemy.maxHp < 0.78f)
            {
                SendNonMoveOrder(match, new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.CastR, point = enemyPos });
                return;
            }
            float eCastRange = self.ogreERadius > 0.5f ? self.ogreERadius - 0.15f : 2.15f;
            if (enemyVisible && !enemyUnderUnsafeTower && enemyDist <= Mathf.Max(1.8f, eCastRange) && self.rankE >= 1 && self.cdE <= 0f)
            {
                SendNonMoveOrder(match, new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.CastE, point = enemyPos });
                return;
            }
            if (enemyVisible && !enemyUnderUnsafeTower && enemyDist <= 2.85f && self.rankW >= 1 && self.cdW <= 0f)
            {
                SendNonMoveOrder(match, new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.CastW, point = enemyPos });
                return;
            }
            if (enemyVisible && enemyDist <= 4.35f && self.rankQ >= 1 && self.cdQ <= 0f)
            {
                SendNonMoveOrder(match, new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.CastQ, point = enemyPos });
                return;
            }

            MinionSnap waveTarget = FindClosestEnemyMinion(view, selfPos);
            if (waveTarget != null)
            {
                Vector2 mPos = new Vector2(waveTarget.x, waveTarget.y);
                float d = Vector2.Distance(selfPos, mPos);
                if (!IsUnsafeTowerZone(view, self, enemyTower, mPos))
                {
                    if (d <= 2.5f && self.rankW >= 1 && self.cdW <= 0f)
                    {
                        SendNonMoveOrder(match, new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.CastW, point = mPos });
                        return;
                    }
                    if (d <= 4.0f && self.rankQ >= 1 && self.cdQ <= 0f && CountNearbyEnemyMinions(view, mPos, 2.2f) >= 2)
                    {
                        SendNonMoveOrder(match, new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.CastQ, point = mPos });
                        return;
                    }
                }
                if (enemyVisible && !enemyUnderUnsafeTower && enemyDist < 7.5f)
                {
                    SendMoveIfNeeded(match, self, enemyPos);
                    return;
                }
            }

            Vector2 skirmishSpot = (enemyVisible && !enemyUnderUnsafeTower) ? enemyPos : advanceTarget;
            skirmishSpot = ClampSafeOutsideEnemyTower(view, self, enemyTower, ownFountain, selfPos, skirmishSpot, allowTowerDive);
            SendMoveIfNeeded(match, self, skirmishSpot);
        }

        private void TickMiravel(LaneMatch match, TeamPerceptionView view, HeroSnap self, HeroSnap enemy, BotTowerView enemyTower, Vector2 ownFountain,
            Vector2 selfPos, Vector2 enemyPos, bool enemyVisible, float enemyDist, bool allowTowerDive, Vector2 advanceTarget, bool suppressLastHits)
        {
            if (enemyVisible && enemyDist <= 5.2f && self.rankE >= 1 && self.cdE <= 0f && self.mana >= self.costE)
            {
                SendNonMoveOrder(match, new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.CastE, point = selfPos });
            }

            if (enemyVisible && enemyDist <= 3.1f && self.hp / self.maxHp < 0.65f && self.rankW >= 1 && self.cdW <= 0f && self.mana >= self.costW)
            {
                SendNonMoveOrder(match, new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.CastW, point = enemyPos });
                return;
            }

            if (enemyVisible && enemyDist <= 4.6f && self.rankR >= 1 && self.cdR <= 0f && enemy.hp / enemy.maxHp < 0.80f &&
                self.mana >= Mathf.Max(30f, self.costR * 1.1f) &&
                !IsUnsafeTowerZone(view, self, enemyTower, selfPos))
            {
                SendNonMoveOrder(match, new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.CastR, point = enemyPos });
                return;
            }

            if (enemyVisible && enemyDist < 2.9f)
            {
                Vector2 away = (selfPos - enemyPos).sqrMagnitude > 0.01f ? (selfPos - enemyPos).normalized : (ownFountain - selfPos).normalized;
                Vector2 toHome = (ownFountain - selfPos).sqrMagnitude > 0.01f ? (ownFountain - selfPos).normalized : away;
                Vector2 kiteDir = (away * 0.65f + toHome * 0.35f).normalized;
                SendMoveIfNeeded(match, self, match.Map.ClampInsideLane(selfPos + kiteDir * 3.2f));
                return;
            }

            if (!suppressLastHits)
            {
                MinionSnap lowMinion = FindLowestEnemyMinion(view, selfPos, 6.2f);
                if (lowMinion != null)
                {
                    Vector2 mPos = new Vector2(lowMinion.x, lowMinion.y);
                    if (!IsUnsafeTowerZone(view, self, enemyTower, mPos) ||
                        Vector2.Distance(selfPos, mPos) <= match.Tuning.luisBasicRange - 0.3f)
                    {
                        SendAttackOrderIfNeeded(match, self, new LaneOrder
                        {
                            team = team,
                            actorHeroId = self.id,
                            kind = LaneOrderKind.AttackMinion,
                            targetId = lowMinion.id,
                            point = mPos,
                        });
                        return;
                    }
                }
            }

            bool canSafelyPokeEnemy = enemyVisible && (allowTowerDive || !IsUnsafeTowerZone(view, self, enemyTower, selfPos));
            if (canSafelyPokeEnemy && enemyDist <= 6.2f)
            {
                if (enemyTower == null || !enemyTower.alive ||
                    Vector2.Distance(enemyPos, new Vector2(enemyTower.x, enemyTower.y)) > enemyTower.attackRange + 0.5f ||
                    allowTowerDive)
                {
                    SendAttackOrderIfNeeded(match, self, new LaneOrder
                    {
                        team = team,
                        actorHeroId = self.id,
                        kind = LaneOrderKind.AttackHero,
                        targetId = enemy.id,
                        point = enemyPos,
                    });
                    return;
                }
            }

            Vector2 advance = (enemyVisible && enemyDist < 9f && !IsUnsafeTowerZone(view, self, enemyTower, enemyPos))
                ? enemyPos
                : advanceTarget;
            advance = ClampSafeOutsideEnemyTower(view, self, enemyTower, ownFountain, selfPos, advance, allowTowerDive);
            if (suppressLastHits)
            {
                SendMoveIfNeeded(match, self, advance);
            }
            else
            {
                SendAttackMoveIfNeeded(match, self, advance);
            }
        }

        private void TickSwordsman(LaneMatch match, TeamPerceptionView view, HeroSnap self, HeroSnap enemy, BotTowerView enemyTower, Vector2 ownFountain,
            Vector2 selfPos, Vector2 enemyPos, bool enemyVisible, float enemyDist, bool allowTowerDive, Vector2 advanceTarget, bool suppressLastHits)
        {
            if (self.rankR >= 1 && self.cdR <= 0f && self.swordMarkedTargetId > 0)
            {
                if (enemyVisible && enemy.id == self.swordMarkedTargetId && enemyDist <= 7.2f && enemy.hp / enemy.maxHp <= 0.34f)
                {
                    SendNonMoveOrder(match, new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.CastR, point = enemyPos });
                    return;
                }
            }

            bool enemyUnderUnsafeTower = !allowTowerDive && IsUnsafeTowerZone(view, self, enemyTower, enemyPos);

            if (enemyVisible && !enemyUnderUnsafeTower && enemyDist <= 3.3f && self.rankQ >= 1 && self.cdQ <= 0f)
            {
                SendNonMoveOrder(match, new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.CastQ, point = enemyPos });
                return;
            }

            if (!suppressLastHits && (!enemyVisible || enemyUnderUnsafeTower || enemyDist > 3.2f))
            {
                MinionSnap lowMinion = FindLowestEnemyMinion(view, selfPos, 5.2f);
                if (lowMinion != null)
                {
                    Vector2 mPos = new Vector2(lowMinion.x, lowMinion.y);
                    if (!IsUnsafeTowerZone(view, self, enemyTower, mPos))
                    {
                        if (Vector2.Distance(selfPos, mPos) <= 3.2f && self.rankQ >= 1 && self.cdQ <= 0f &&
                            CountNearbyEnemyMinions(view, mPos, 2.2f) >= 2)
                        {
                            SendNonMoveOrder(match, new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.CastQ, point = mPos });
                            return;
                        }
                        SendAttackOrderIfNeeded(match, self, new LaneOrder
                        {
                            team = team,
                            actorHeroId = self.id,
                            kind = LaneOrderKind.AttackMinion,
                            targetId = lowMinion.id,
                            point = mPos,
                        });
                        return;
                    }
                }
            }

            if (enemyVisible && !enemyUnderUnsafeTower && enemyDist <= 4.8f)
            {
                SendAttackOrderIfNeeded(match, self, new LaneOrder
                {
                    team = team,
                    actorHeroId = self.id,
                    kind = LaneOrderKind.AttackHero,
                    targetId = enemy.id,
                    point = enemyPos,
                });
                return;
            }

            Vector2 advance = (enemyVisible && !enemyUnderUnsafeTower && enemyDist < 9.5f) ? enemyPos : advanceTarget;
            advance = ClampSafeOutsideEnemyTower(view, self, enemyTower, ownFountain, selfPos, advance, allowTowerDive);
            if (suppressLastHits) SendMoveIfNeeded(match, self, advance);
            else SendAttackMoveIfNeeded(match, self, advance);
        }

        private void TickAllPassive(LaneMatch match, TeamPerceptionView view, HeroSnap self, HeroSnap enemy, BotTowerView enemyTower, Vector2 ownFountain,
            Vector2 selfPos, Vector2 enemyPos, bool enemyVisible, float enemyDist, bool allowTowerDive, Vector2 advanceTarget, bool suppressLastHits)
        {
            bool enemyUnderUnsafeTower = !allowTowerDive && IsUnsafeTowerZone(view, self, enemyTower, enemyPos);

            if (!suppressLastHits && (!enemyVisible || enemyUnderUnsafeTower || enemyDist > 3.2f))
            {
                MinionSnap lowMinion = FindLowestEnemyMinion(view, selfPos, 5.2f);
                if (lowMinion != null)
                {
                    Vector2 mPos = new Vector2(lowMinion.x, lowMinion.y);
                    if (!IsUnsafeTowerZone(view, self, enemyTower, mPos))
                    {
                        SendAttackOrderIfNeeded(match, self, new LaneOrder
                        {
                            team = team,
                            actorHeroId = self.id,
                            kind = LaneOrderKind.AttackMinion,
                            targetId = lowMinion.id,
                            point = mPos,
                        });
                        return;
                    }
                }
            }

            if (enemyVisible && !enemyUnderUnsafeTower && enemyDist <= 5.2f)
            {
                SendAttackOrderIfNeeded(match, self, new LaneOrder
                {
                    team = team,
                    actorHeroId = self.id,
                    kind = LaneOrderKind.AttackHero,
                    targetId = enemy.id,
                    point = enemyPos,
                });
                return;
            }

            Vector2 advance = (enemyVisible && !enemyUnderUnsafeTower && enemyDist < 9.5f) ? enemyPos : advanceTarget;
            advance = ClampSafeOutsideEnemyTower(view, self, enemyTower, ownFountain, selfPos, advance, allowTowerDive);
            if (suppressLastHits) SendMoveIfNeeded(match, self, advance);
            else SendAttackMoveIfNeeded(match, self, advance);
        }

        private void TickLaserShooter(LaneMatch match, TeamPerceptionView view, HeroSnap self, HeroSnap enemy, BotTowerView enemyTower, Vector2 ownFountain,
            Vector2 selfPos, Vector2 enemyPos, bool enemyVisible, float enemyDist, bool allowTowerDive, Vector2 advanceTarget, bool suppressLastHits)
        {
            bool enemyUnderUnsafeTower = !allowTowerDive && IsUnsafeTowerZone(view, self, enemyTower, enemyPos);

            if (self.phase == LanePhase.Channeling && self.activeSlot == LaneAbilitySlot.R)
            {
                if (enemyVisible)
                {
                    Vector2 dirFromEnemy = (selfPos - enemyPos).sqrMagnitude > 0.01f
                        ? (selfPos - enemyPos).normalized
                        : (ownFountain - selfPos).normalized;
                    Vector2 aimSpot = ClampSafeOutsideEnemyTower(view, self, enemyTower, ownFountain, selfPos, enemyPos + dirFromEnemy * 5.2f, allowTowerDive);
                    SendMoveIfNeeded(match, self, aimSpot);
                }
                return;
            }

            if (enemyVisible && !enemyUnderUnsafeTower && enemyDist <= 3.6f && self.rankE >= 1 && self.cdE <= 0f && self.mana >= self.costE)
            {
                SendNonMoveOrder(match, new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.CastE, point = enemyPos });
                return;
            }

            if (enemyVisible && !enemyUnderUnsafeTower && enemyDist <= 6.8f && self.rankR >= 1 && self.cdR <= 0f && self.mana >= self.costR)
            {
                SendNonMoveOrder(match, new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.CastR, point = enemyPos });
                return;
            }

            if (self.rankW >= 1 && self.cdW <= 0f && self.mana >= self.costW)
            {
                float shockRange = match.Tuning.laserWCastRange - 0.3f;
                bool heroStacked = enemyVisible && enemy.laserStacks >= 1 && enemyDist <= shockRange;
                if (heroStacked || (!suppressLastHits && CountStackedEnemyMinions(view, selfPos, shockRange) >= 2))
                {
                    SendNonMoveOrder(match, new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.CastW, point = enemyVisible ? enemyPos : selfPos });
                    return;
                }
            }

            float eReserve = (self.rankE >= 1 && self.cdE <= 0f) ? self.costE : 0f;
            if (self.rankQ >= 1 && self.cdQ <= 0f && self.mana >= self.costQ + eReserve)
            {
                if (enemyVisible && !enemyUnderUnsafeTower && enemyDist <= match.Tuning.laserQMaxRange - 0.4f)
                {
                    SendNonMoveOrder(match, new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.CastQ, point = enemyPos });
                    return;
                }
                if (!suppressLastHits)
                {
                    MinionSnap qMinion = FindLowestEnemyMinion(view, selfPos, match.Tuning.laserQMaxRange - 0.6f);
                    if (qMinion != null)
                    {
                        Vector2 qPos = new Vector2(qMinion.x, qMinion.y);
                        if (!IsUnsafeTowerZone(view, self, enemyTower, qPos) && CountNearbyEnemyMinions(view, qPos, 2.5f) >= 2)
                        {
                            SendNonMoveOrder(match, new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.CastQ, point = qPos });
                            return;
                        }
                    }
                }
            }

            if (enemyVisible && enemyDist < 3.3f && !enemyUnderUnsafeTower)
            {
                Vector2 stepBack = (selfPos - enemyPos).sqrMagnitude > 0.01f
                    ? selfPos + (selfPos - enemyPos).normalized * 2.4f
                    : ownFountain;
                stepBack = ClampSafeOutsideEnemyTower(view, self, enemyTower, ownFountain, selfPos, stepBack, allowTowerDive);
                if (Vector2.Distance(stepBack, selfPos) > 0.6f)
                {
                    SendMoveIfNeeded(match, self, stepBack);
                    return;
                }
            }

            if (!suppressLastHits)
            {
                MinionSnap lowMinion = FindLowestEnemyMinion(view, selfPos, 6.4f);
                if (lowMinion != null)
                {
                    Vector2 mPos = new Vector2(lowMinion.x, lowMinion.y);
                    if (!IsUnsafeTowerZone(view, self, enemyTower, mPos) ||
                        Vector2.Distance(selfPos, mPos) <= match.Tuning.laserBasicRange - 0.3f)
                    {
                        SendAttackOrderIfNeeded(match, self, new LaneOrder
                        {
                            team = team,
                            actorHeroId = self.id,
                            kind = LaneOrderKind.AttackMinion,
                            targetId = lowMinion.id,
                            point = mPos,
                        });
                        return;
                    }
                }
            }

            bool canPoke = enemyVisible && (allowTowerDive || !IsUnsafeTowerZone(view, self, enemyTower, selfPos));
            if (canPoke && enemyDist <= match.Tuning.laserBasicRange &&
                (enemyTower == null || !enemyTower.alive ||
                 Vector2.Distance(enemyPos, new Vector2(enemyTower.x, enemyTower.y)) > enemyTower.attackRange + 0.5f ||
                 allowTowerDive))
            {
                SendAttackOrderIfNeeded(match, self, new LaneOrder
                {
                    team = team,
                    actorHeroId = self.id,
                    kind = LaneOrderKind.AttackHero,
                    targetId = enemy.id,
                    point = enemyPos,
                });
                return;
            }

            Vector2 advance = (enemyVisible && enemyDist < 9.5f && !IsUnsafeTowerZone(view, self, enemyTower, enemyPos))
                ? enemyPos
                : advanceTarget;
            advance = ClampSafeOutsideEnemyTower(view, self, enemyTower, ownFountain, selfPos, advance, allowTowerDive);
            if (suppressLastHits) SendMoveIfNeeded(match, self, advance);
            else SendAttackMoveIfNeeded(match, self, advance);
        }

        private void TickBombPlanter(LaneMatch match, TeamPerceptionView view, HeroSnap self, HeroSnap enemy, BotTowerView enemyTower, Vector2 ownFountain,
            Vector2 selfPos, Vector2 enemyPos, bool enemyVisible, float enemyDist, bool allowTowerDive, Vector2 advanceTarget, bool suppressLastHits)
        {
            if (self.phase == LanePhase.BarricadeRun) return;
            if (self.phase == LanePhase.Channeling && self.activeSlot == LaneAbilitySlot.E)
            {
                if (enemyVisible && enemyDist <= 2.3f)
                {
                    SendMoveIfNeeded(match, self, ownFountain);
                }
                return;
            }

            if (self.bombWActive && self.bombWTimeLeft <= 0.75f)
            {
                SendNonMoveOrder(match, new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.CastW, point = ownFountain });
                return;
            }

            bool enemyUnderUnsafeTower = !allowTowerDive && IsUnsafeTowerZone(view, self, enemyTower, enemyPos);

            if (enemyVisible && enemyDist <= match.Tuning.bombQCastRange + 0.35f && self.rankQ >= 1 && self.cdQ <= 0f && self.mana >= self.costQ)
            {
                SendNonMoveOrder(match, new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.CastQ, point = enemyPos });
                return;
            }

            if (enemyVisible && self.rankE >= 1 && self.cdE <= 0f && self.mana >= self.costE &&
                self.activeOwnedBombCount > 0 && enemyDist > 3.2f && enemyDist <= self.bombERadius - 0.8f &&
                self.hp > self.maxHp * 0.40f)
            {
                SendNonMoveOrder(match, new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.CastE, point = enemyPos });
                return;
            }

            if (enemyVisible && self.rankR >= 1 && self.cdR <= 0f && self.mana >= self.costR &&
                self.speed >= self.moveSpeed * 0.45f && enemyDist <= 4.5f && self.hp < self.maxHp * 0.65f)
            {
                SendNonMoveOrder(match, new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.CastR, point = ownFountain });
                return;
            }

            if (!suppressLastHits)
            {
                MinionSnap lowMinion = FindLowestEnemyMinion(view, selfPos, 5.5f);
                if (lowMinion != null && (lowMinion.hp <= self.attackDamage * 1.35f || !enemyVisible))
                {
                    Vector2 mPos = new Vector2(lowMinion.x, lowMinion.y);
                    if (!IsUnsafeTowerZone(view, self, enemyTower, mPos))
                    {
                        SendAttackOrderIfNeeded(match, self, new LaneOrder
                        {
                            team = team,
                            actorHeroId = self.id,
                            kind = LaneOrderKind.AttackMinion,
                            targetId = lowMinion.id,
                            point = mPos,
                        });
                        return;
                    }
                }
            }

            if (enemyVisible && !enemyUnderUnsafeTower && enemyDist <= 4.8f)
            {
                SendAttackOrderIfNeeded(match, self, new LaneOrder
                {
                    team = team,
                    actorHeroId = self.id,
                    kind = LaneOrderKind.AttackHero,
                    targetId = enemy.id,
                    point = enemyPos,
                });
                return;
            }

            Vector2 advance = (enemyVisible && !enemyUnderUnsafeTower && enemyDist < 8.5f) ? enemyPos : advanceTarget;
            advance = ClampSafeOutsideEnemyTower(view, self, enemyTower, ownFountain, selfPos, advance, allowTowerDive);
            if (suppressLastHits) SendMoveIfNeeded(match, self, advance);
            else SendAttackMoveIfNeeded(match, self, advance);
        }

        private bool TickStandardMacroLegacy(LaneMatch match, TeamPerceptionView view, HeroSnap self, Vector2 selfPos, float hpPct, bool enemyVisible, float enemyDist)
        {
            if (view.VisibleEnemyWards.Count > 0 && self.heroId != LaneHeroId.Ogre)
            {
                WardSnap ew = view.VisibleEnemyWards[0];
                if (Vector2.Distance(selfPos, new Vector2(ew.x, ew.y)) <= 6.2f)
                {
                    SendNonMoveOrder(match, new LaneOrder
                    {
                        team = team,
                        actorHeroId = self.id,
                        kind = LaneOrderKind.AttackWard,
                        targetId = ew.id,
                        point = new Vector2(ew.x, ew.y),
                    });
                    return true;
                }
            }

            if (view.Objectives.Count > 0 && hpPct >= 0.45f)
            {
                for (int i = 0; i < view.Objectives.Count; i++)
                {
                    BotObjectiveView mo = view.Objectives[i];
                    if (mo.phase != MajorObjectivePhase.Capturing) continue;
                    var oPos = new Vector2(mo.x, mo.y);
                    float dist = Vector2.Distance(selfPos, oPos);
                    if (dist <= 26f || (role == BotRole.SafeJungle || role == BotRole.AdvancedJungle))
                    {
                        SendMoveIfNeeded(match, self, oPos);
                        return true;
                    }
                }
            }

            if (wardCheckAccum >= 2.5f && self.wardCharges > 0 && hpPct >= 0.50f)
            {
                wardCheckAccum = 0f;
                bool wantSentry = self.wardCharges >= 2 && view.VisibleEnemyWards.Count == 0;
                Vector2 wardTarget = selfPos;
                if (match.Map.SylvanData != null && match.Map.SylvanData.bushes != null && match.Map.SylvanData.bushes.Length > 0)
                {
                    float bestB = 99f;
                    for (int bi = 0; bi < match.Map.SylvanData.bushes.Length; bi++)
                    {
                        BushPolyDto bp = match.Map.SylvanData.bushes[bi];
                        if (bp.pts == null || bp.pts.Length == 0) continue;
                        Vector2 c = Vector2.zero;
                        for (int p = 0; p < bp.pts.Length; p++) c += bp.pts[p].ToVec2();
                        c /= bp.pts.Length;
                        float d = Vector2.Distance(selfPos, c);
                        if (d <= 8.5f && d < bestB)
                        {
                            bestB = d;
                            wardTarget = c;
                        }
                    }
                }
                if (Vector2.Distance(selfPos, wardTarget) < 0.25f)
                {
                    wardTarget = selfPos + (team == LaneTeam.Blue ? Vector2.right : Vector2.left) * 3.0f;
                }
                if (Vector2.Distance(selfPos, view.OwnFountainPos) > 26f)
                {
                    SendNonMoveOrder(match, new LaneOrder
                    {
                        team = team,
                        actorHeroId = self.id,
                        kind = wantSentry ? LaneOrderKind.PlaceSentryWard : LaneOrderKind.PlaceObserverWard,
                        point = wardTarget,
                    });
                    return true;
                }
            }

            bool isJungler = BotRoleUtil.IsJungler(role);
            bool hasLaneMinionClose = FindClosestEnemyMinion(view, selfPos) != null;
            if ((isJungler || (!hasLaneMinionClose && !enemyVisible)) && hpPct >= 0.52f && view.VisibleMonsters.Count > 0)
            {
                MonsterSnap mon = FindClosestVisibleMonster(view, selfPos, isJungler ? 65f : 18f);
                if (mon != null)
                {
                    EngageMonster(match, self, mon);
                    return true;
                }
            }

            return false;
        }

        private void TrySkillUpLegacy(LaneMatch match, HeroSnap self)
        {
            if (self.level >= match.Tuning.ultMinLevel)
            {
                int maxR = self.level >= match.Tuning.maxLevel ? 2 : 1;
                if (self.rankR < maxR)
                {
                    match.EnqueueOrApplyOrder(new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.R });
                    return;
                }
            }

            LaneAbilitySlot[] prio = self.heroId == LaneHeroId.Miravel
                ? new[] { LaneAbilitySlot.Q, LaneAbilitySlot.E, LaneAbilitySlot.W }
                : new[] { LaneAbilitySlot.Q, LaneAbilitySlot.W, LaneAbilitySlot.E };

            int maxBasicCap = match.Tuning != null ? match.Tuning.maxBasicRank : 3;
            for (int cap = 1; cap <= maxBasicCap; cap++)
            {
                for (int i = 0; i < prio.Length; i++)
                {
                    int allowed = LaneRulesetPresets.MaxAllowedAbilityRank(prio[i], self.level, match.Tuning);
                    int cur = prio[i] == LaneAbilitySlot.Q ? self.rankQ : (prio[i] == LaneAbilitySlot.W ? self.rankW : self.rankE);
                    if (cur < Mathf.Min(cap, allowed))
                    {
                        match.EnqueueOrApplyOrder(new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.LevelAbility, param = (int)prio[i] });
                        return;
                    }
                }
            }
        }

        private void TryBuyStarter(LaneMatch match, TeamPerceptionView view, HeroSnap self)
        {
            int starterId = brainKind == BotBrainKind.V050
                ? LaneBotBuilds.SelectStarterItem(self.heroId, role, view.IsStandardMode)
                : SelectLegacyStarter(self.heroId);
            if (starterId <= 0) return;
            PurchasePlan p = LaneItems.ResolvePurchase(starterId, self.items, self.gold, view.IsStandardMode);
            if (p.CanPurchase)
            {
                match.EnqueueOrApplyOrder(new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.BuyItem, param = starterId });
            }
        }

        private int SelectLegacyStarter(LaneHeroId heroId)
        {
            if (string.Equals(assignedLane, "Support", System.StringComparison.OrdinalIgnoreCase)) return LaneItemIds.CompanionsLantern;
            if (string.Equals(assignedLane, "Jungle", System.StringComparison.OrdinalIgnoreCase)) return LaneItemIds.ForestersHatchet;
            if (heroId == LaneHeroId.Miravel || heroId == LaneHeroId.LaserShooter || heroId == LaneHeroId.BombPlanter) return LaneItemIds.ManaDewVial;
            if (heroId == LaneHeroId.Swordsman) return LaneItemIds.MinersHatchet;
            return LaneItemIds.BrawlersBuckler;
        }

        private void TryShopNextItem(LaneMatch match, TeamPerceptionView view, HeroSnap self)
        {
            int nextPurchaseId;
            if (brainKind == BotBrainKind.V050)
            {
                LaneBotBuilds.BuildAdaptivePlan(self.heroId, role, self, memory, view.IsStandardMode, adaptiveBuildPlan, out _);
                nextPurchaseId = LaneBotBuilds.SelectNextPurchaseItemId(self, adaptiveBuildPlan, view.IsStandardMode, out _);
            }
            else
            {
                int[] order = self.heroId == LaneHeroId.Ogre ? OgreLegacyBuild
                    : (self.heroId == LaneHeroId.Miravel ? MiravelLegacyBuild
                    : (self.heroId == LaneHeroId.Swordsman ? SwordsmanLegacyBuild
                    : (self.heroId == LaneHeroId.AllPassive ? AllPassiveLegacyBuild
                    : (self.heroId == LaneHeroId.BombPlanter ? BombPlanterLegacyBuild : LaserLegacyBuild))));
                nextPurchaseId = SelectNextBotPurchaseId(order, self.items, self.gold, view.IsStandardMode);
            }

            if (nextPurchaseId > 0)
            {
                match.EnqueueOrApplyOrder(new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.BuyItem, param = nextPurchaseId });
            }
        }

        public static int SelectNextBotPurchaseId(int[] order, int[] inventory, int currentGold, bool isStandardMode = false)
        {
            if (order == null || order.Length == 0 || inventory == null) return 0;

            int[] remaining = new int[inventory.Length];
            for (int s = 0; s < inventory.Length; s++)
            {
                remaining[s] = LaneItems.MigrateItemId(inventory[s]);
            }

            for (int i = 0; i < order.Length; i++)
            {
                int targetId = LaneItems.MigrateItemId(order[i]);
                if (targetId <= 0) continue;

                int completedSlot = -1;
                for (int s = 0; s < remaining.Length; s++)
                {
                    if (remaining[s] == targetId)
                    {
                        completedSlot = s;
                        break;
                    }
                }
                if (completedSlot >= 0)
                {
                    remaining[completedSlot] = -1;
                    continue;
                }

                PurchasePlan directPlan = LaneItems.ResolvePurchase(targetId, inventory, currentGold, isStandardMode);
                if (directPlan.CanPurchase) return targetId;

                var treeWorking = new int[remaining.Length];
                for (int s = 0; s < remaining.Length; s++) treeWorking[s] = remaining[s];

                var candidates = new List<(int itemId, int depth)>();
                int maxDepth = CollectMissingRecipeCandidates(targetId, treeWorking, 1, candidates, isStandardMode);
                for (int d = 1; d <= maxDepth; d++)
                {
                    for (int c = 0; c < candidates.Count; c++)
                    {
                        if (candidates[c].depth != d) continue;
                        PurchasePlan subPlan = LaneItems.ResolvePurchase(candidates[c].itemId, inventory, currentGold, isStandardMode);
                        if (subPlan.CanPurchase) return candidates[c].itemId;
                    }
                }
                break;
            }
            return 0;
        }

        private static int CollectMissingRecipeCandidates(int targetId, int[] workingInventory, int depth, List<(int itemId, int depth)> candidates, bool isStandardMode = false)
        {
            if (!LaneItems.TryGet(targetId, out LaneItemDef def, isStandardMode) || def.Recipe == null || def.Recipe.Length == 0)
            {
                return depth - 1;
            }

            int maxDepth = depth;
            for (int r = 0; r < def.Recipe.Length; r++)
            {
                RecipeIngredient req = def.Recipe[r];
                for (int q = 0; q < req.Quantity; q++)
                {
                    int directSlot = -1;
                    for (int s = 0; s < workingInventory.Length; s++)
                    {
                        if (workingInventory[s] == req.ItemId)
                        {
                            directSlot = s;
                            break;
                        }
                    }

                    if (directSlot >= 0)
                    {
                        workingInventory[directSlot] = -1;
                    }
                    else
                    {
                        candidates.Add((req.ItemId, depth));
                        int subDepth = CollectMissingRecipeCandidates(req.ItemId, workingInventory, depth + 1, candidates, isStandardMode);
                        if (subDepth > maxDepth) maxDepth = subDepth;
                    }
                }
            }
            return maxDepth;
        }

        private Vector2 GetRoleAdvancePoint(LaneMatch match, TeamPerceptionView view, BotRole botRole, Vector2 selfPos)
        {
            if (view.IsStandardMode && match.Map.SylvanData != null && match.Map.SylvanData.lanes != null && match.Map.SylvanData.lanes.Length > 0)
            {
                string targetLane = BotRoleUtil.PreferredLaneId(botRole, match.Tuning.matchMode);
                LanePolylineDto chosen = match.Map.SylvanData.lanes[0];
                for (int i = 0; i < match.Map.SylvanData.lanes.Length; i++)
                {
                    if (string.Equals(match.Map.SylvanData.lanes[i].name, targetLane, System.StringComparison.OrdinalIgnoreCase))
                    {
                        chosen = match.Map.SylvanData.lanes[i];
                        break;
                    }
                }
                if (chosen.pts != null && chosen.pts.Length > 0)
                {
                    return chosen.pts[chosen.pts.Length / 2].ToVec2();
                }
            }
            return team == LaneTeam.Blue ? new Vector2(-1.5f, 0f) : new Vector2(1.5f, 0f);
        }

        private static HeroSnap FindNearestVisibleEnemy(TeamPerceptionView view, HeroSnap self)
        {
            if (view == null || self == null) return null;
            var selfPos = new Vector2(self.x, self.y);
            HeroSnap best = null;
            float bestDist = float.MaxValue;
            for (int i = 0; i < view.VisibleEnemies.Count; i++)
            {
                HeroSnap h = view.VisibleEnemies[i];
                float d = Vector2.Distance(selfPos, new Vector2(h.x, h.y));
                if (d < bestDist)
                {
                    bestDist = d;
                    best = h;
                }
            }
            return best;
        }

        private static MonsterSnap FindClosestVisibleMonster(TeamPerceptionView view, Vector2 from, float maxRange)
        {
            MonsterSnap best = null;
            float bestD = maxRange;
            for (int i = 0; i < view.VisibleMonsters.Count; i++)
            {
                MonsterSnap mon = view.VisibleMonsters[i];
                float d = Vector2.Distance(from, new Vector2(mon.x, mon.y));
                if (d < bestD)
                {
                    bestD = d;
                    best = mon;
                }
            }
            return best;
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

        private bool TryStepOnOrb(TeamPerceptionView view, HeroSnap self, Vector2 selfPos, BotTowerView enemyTower, out Vector2 orbPos)
        {
            float best = 4.6f;
            orbPos = Vector2.zero;
            bool found = false;
            for (int i = 0; i < view.VisibleOrbs.Count; i++)
            {
                OrbSnap o = view.VisibleOrbs[i];
                var p = new Vector2(o.x, o.y);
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

        private bool HasHealthyFriendlyMinionUnderTower(TeamPerceptionView view, Vector2 towerPos, float range, float minHp = 85f)
        {
            for (int i = 0; i < view.AlliedMinions.Count; i++)
            {
                MinionSnap m = view.AlliedMinions[i];
                if (m.hp <= minHp) continue;
                if (Vector2.Distance(new Vector2(m.x, m.y), towerPos) <= range - 0.35f) return true;
            }
            return false;
        }

        private static string FormatHeroDecisionState(HeroSnap self)
        {
            if (self == null) return string.Empty;
            switch (self.heroId)
            {
                case LaneHeroId.Ogre:
                    return $"RCombo={self.rComboCount} Wind={self.ogreWindupSpeed:0.00}x Rec={self.ogreRecoverSpeed:0.00}x";
                case LaneHeroId.Miravel:
                    return $"OrbsCD={self.orbCooldown:0.0}s Ward={self.wardTimer:0.0}s Invis={self.invisible}";
                case LaneHeroId.Swordsman:
                    return $"W={self.swordStacks} Mark={self.swordMarkedTargetId}({self.swordMarkedTimer:0.0}s)";
                case LaneHeroId.LaserShooter:
                    return $"Q={self.cdQ:0.0}s W={self.cdW:0.0}s E={self.cdE:0.0}s R={self.cdR:0.0}s";
                case LaneHeroId.AllPassive:
                    return self.passiveAwakened
                        ? $"AWAKENED ({(self.passiveAwakenMaintained ? "Maint" : $"{self.passiveAwakenTimer:0.0}s")})"
                        : $"Q{self.passiveQStacks} W{self.passiveWStacks} E{self.passiveEStacks} ({self.passiveEStationaryProgress:0.0})";
                case LaneHeroId.BombPlanter:
                    return $"Bombs={self.activeOwnedBombCount} W={self.bombWActive} E={self.cdE:0.0}s RStrk={self.bombRStreak}";
                default:
                    return string.Empty;
            }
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
            if (view == null) return false;
            for (int i = 0; i < view.Towers.Count; i++)
            {
                BotTowerView t = view.Towers[i];
                if (t.team == view.Team || !t.alive || t.attackRange <= 0.1f) continue;
                if (IsUnsafeTowerZone(view, self, t, pos)) return true;
            }
            return false;
        }

        private bool IsUnsafeTowerZone(TeamPerceptionView view, HeroSnap self, BotTowerView enemyTower, Vector2 pos)
        {
            if (enemyTower == null || !enemyTower.alive || enemyTower.attackRange <= 0.1f) return false;
            var tPos = new Vector2(enemyTower.x, enemyTower.y);
            if (Vector2.Distance(pos, tPos) > enemyTower.attackRange + 0.9f) return false;
            if (enemyTower.visibleTargetId == self.id) return true;
            return !HasHealthyFriendlyMinionUnderTower(view, tPos, enemyTower.attackRange);
        }

        private Vector2 ClampSafeOutsideEnemyTower(
            TeamPerceptionView view,
            HeroSnap self,
            BotTowerView enemyTower,
            Vector2 ownFountain,
            Vector2 selfPos,
            Vector2 desired,
            bool allowTowerDive)
        {
            if (allowTowerDive || enemyTower == null || !enemyTower.alive) return desired;
            bool unsafeEndpoint = IsUnsafeTowerZone(view, self, enemyTower, desired);
            var tPos = new Vector2(enemyTower.x, enemyTower.y);
            bool segmentCrossesUnsafe = false;
            if (!unsafeEndpoint && !HasHealthyFriendlyMinionUnderTower(view, tPos, enemyTower.attackRange))
            {
                Vector2 seg = desired - selfPos;
                float segLenSq = seg.sqrMagnitude;
                if (segLenSq > 0.01f)
                {
                    float u = Mathf.Clamp(Vector2.Dot(tPos - selfPos, seg) / segLenSq, 0.05f, 1f);
                    Vector2 closestPt = selfPos + seg * u;
                    if (Vector2.Distance(closestPt, tPos) <= enemyTower.attackRange + 0.9f)
                    {
                        segmentCrossesUnsafe = true;
                    }
                }
            }
            if (!unsafeEndpoint && !segmentCrossesUnsafe) return desired;
            Vector2 dirHome = (ownFountain - tPos).sqrMagnitude > 0.01f
                ? (ownFountain - tPos).normalized
                : (team == LaneTeam.Blue ? Vector2.left : Vector2.right);
            return tPos + dirHome * (enemyTower.attackRange + 1.4f);
        }

        private static MinionSnap FindClosestEnemyMinion(TeamPerceptionView view, Vector2 from)
        {
            MinionSnap best = null;
            float bestD = float.MaxValue;
            for (int i = 0; i < view.VisibleEnemyMinions.Count; i++)
            {
                MinionSnap m = view.VisibleEnemyMinions[i];
                float d = Vector2.Distance(from, new Vector2(m.x, m.y));
                if (d < bestD)
                {
                    bestD = d;
                    best = m;
                }
            }
            return best;
        }

        private static MinionSnap FindLowestEnemyMinion(TeamPerceptionView view, Vector2 from, float maxRange)
        {
            MinionSnap best = null;
            float bestHp = float.MaxValue;
            for (int i = 0; i < view.VisibleEnemyMinions.Count; i++)
            {
                MinionSnap m = view.VisibleEnemyMinions[i];
                if (Vector2.Distance(from, new Vector2(m.x, m.y)) > maxRange) continue;
                if (m.hp < bestHp)
                {
                    bestHp = m.hp;
                    best = m;
                }
            }
            return best;
        }

        private static int CountNearbyEnemyMinions(TeamPerceptionView view, Vector2 center, float radius)
        {
            int count = 0;
            for (int i = 0; i < view.VisibleEnemyMinions.Count; i++)
            {
                MinionSnap m = view.VisibleEnemyMinions[i];
                if (Vector2.Distance(center, new Vector2(m.x, m.y)) <= radius) count++;
            }
            return count;
        }

        private static int CountStackedEnemyMinions(TeamPerceptionView view, Vector2 center, float radius)
        {
            float rSq = radius * radius;
            int count = 0;
            for (int i = 0; i < view.VisibleEnemyMinions.Count; i++)
            {
                MinionSnap m = view.VisibleEnemyMinions[i];
                if (m.laserStacks > 0 && (new Vector2(m.x, m.y) - center).sqrMagnitude <= rSq) count++;
            }
            return count;
        }
    }
}
