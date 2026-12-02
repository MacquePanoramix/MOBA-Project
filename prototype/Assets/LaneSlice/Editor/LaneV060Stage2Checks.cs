using System;
using System.Collections.Generic;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Moba.LaneSlice
{
    /// <summary>
    /// Stage 2 Verification Suite (#21):
    /// 1) BotPolicyParams serialization, Clamp bounds &amp; BotLearnedValueModel zero-init / NaN guard
    /// 2) Shared FoW team camp observation sync without leaking hidden enemy hero positions
    /// 3) BotBrainKind.V060 live match execution: macro decisions, tactical lookahead &amp; adaptive target builds
    /// 4) Predictive last-hitting accuracy in UncontestedFarming scenario
    /// 5) Cognitive difficulty differentiation (Beginner ignores >24u objectives/pings; Adv == Exp; Int &lt; Adv)
    /// 6) Parallel determinism of V060 + backward compatibility of LegacyV04 and V050
    /// </summary>
    public static class LaneV060Stage2Checks
    {
        private const float Dt = 1f / 30f;

        public static void Run()
        {
            CheckBotPolicySerializationClampAndLearnedZeroInit();
            CheckSharedTeamVisionUpdatesWithoutCheating();
            CheckV060MacroLookaheadAndBuildsInLiveMatch();
            CheckPredictiveLastHitAccuracy();
            CheckBeginnerIntermediateCognitiveTierDifferentiation();
            CheckV060ParallelDeterminismAndLegacyCompatibility();
            Debug.Log("[LaneV060Stage2Checks] All 6 Stage 2 V060 AI, Policy, SharedVision & Determinism checks passed.");
        }

        private static void CheckBotPolicySerializationClampAndLearnedZeroInit()
        {
            BotPolicyConfig cfg = BotPolicyConfig.DefaultV060();
            Assert(cfg != null && cfg.label == "V060_Baked", "DefaultV060 label mismatch.");
            Assert(!cfg.enableLearnedModel, "DefaultV060 must keep enableLearnedModel=false when unvalidated head-to-head.");
            Assert(cfg.enableLookahead && cfg.parameters != null, "DefaultV060 must enable lookahead with parameters.");

            float[] v0 = cfg.parameters.ToVector();
            Assert(v0 != null && v0.Length == BotPolicyParams.ParameterCount,
                $"Expected {BotPolicyParams.ParameterCount} policy parameters.");

            string json = JsonUtility.ToJson(cfg.parameters);
            BotPolicyParams roundTrip = JsonUtility.FromJson<BotPolicyParams>(json);
            Assert(roundTrip != null, "JsonUtility round-trip returned null BotPolicyParams.");
            float[] v1 = roundTrip.ToVector();
            for (int i = 0; i < v0.Length; i++)
            {
                Assert(Mathf.Abs(v0[i] - v1[i]) <= 1e-4f,
                    $"Policy param index {i} drifted across JSON round-trip ({v0[i]:0.0000} vs {v1[i]:0.0000}).");
            }

            var extremeLow = new float[BotPolicyParams.ParameterCount];
            var extremeHigh = new float[BotPolicyParams.ParameterCount];
            for (int i = 0; i < BotPolicyParams.ParameterCount; i++)
            {
                extremeLow[i] = -999f;
                extremeHigh[i] = 999f;
            }

            BotPolicyParams clamped = BotPolicyParams.CreateDefaultPlanner();
            clamped.FromVector(extremeLow);
            Assert(clamped.farmWaveWeight >= 0.35f && clamped.recallLowHpThreshold >= 0.16f && clamped.disengageAdvantageThreshold >= 0.42f,
                "Lower clamp failed on extreme negative vector.");
            clamped.FromVector(extremeHigh);
            Assert(clamped.farmWaveWeight <= 1.40f && clamped.recallLowHpThreshold <= 0.36f && clamped.disengageAdvantageThreshold <= 0.82f,
                "Upper clamp failed on extreme positive vector.");

            BotLearnedValueModel lm = BotLearnedValueModel.CreateZeroInitialized(101);
            float[] w = lm.ToFlatWeights();
            Assert(w.Length == BotLearnedValueModel.TotalWeightCount,
                $"Expected {BotLearnedValueModel.TotalWeightCount} learned weights (got {w.Length}).");

            var outDelta6 = new float[BotLearnedValueModel.StratOut];
            var hid12 = new float[BotLearnedValueModel.StratHid];
            var hid10 = new float[BotLearnedValueModel.TacHid];
            lm.EvaluateStrategicDelta(new float[BotLearnedValueModel.StratIn], outDelta6, hid12);
            for (int i = 0; i < outDelta6.Length; i++)
            {
                Assert(Mathf.Abs(outDelta6[i]) <= 1e-5f, "Zero-init learned strategic output must start near zero.");
            }
            float tacVal = lm.EvaluateTacticalValue(new float[BotLearnedValueModel.TacIn], hid10);
            Assert(Mathf.Abs(tacVal) <= 1e-5f, "Zero-init learned tactical output must start near zero.");

            w[0] = float.NaN;
            w[1] = float.PositiveInfinity;
            lm.FromFlatWeights(w);
            Assert(!float.IsNaN(lm.stratW1[0]) && !float.IsInfinity(lm.stratW1[1]),
                "FromFlatWeights must sanitize NaN and Infinity weights.");
        }

        private static void CheckSharedTeamVisionUpdatesWithoutCheating()
        {
            LaneTuning tuning = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            List<MatchRosterSlot> roster = LaneMatchPresets.BuildSixVsSixAsymmetricMirrored(
                BotDifficulty.Advanced, BotBrainKind.V060, allBots: true);
            var match = new LaneMatch(roster, tuning) { MatchSeed = 9705 };
            LaneSnapshot snap = match.Snapshot();
            snap.matchTime = 95f;
            snap.jungleUnlocked = true;

            TeamPerceptionView view = TeamPerceptionView.Build(match, snap, LaneTeam.Blue);
            Assert(view.VisibleEnemies.Count == 0,
                $"Hidden Red enemies in Red fountain must never leak into Blue TeamPerceptionView (got {view.VisibleEnemies.Count}).");

            HeroSnap blueSelf = view.Allies[0];
            var comms = new BotTeamCommBus(LaneTeam.Blue);
            var memBeg = new BotMemory();
            var memAdv = new BotMemory();

            memBeg.Update(view, blueSelf, match.Map);
            memAdv.UpdateWithSharedVision(view, blueSelf, match.Map, comms);

            Assert(memBeg.KnownActiveEnemyCount(view.MatchTime) == 0 && memAdv.KnownActiveEnemyCount(view.MatchTime) == 0,
                "BotMemory must report 0 active known enemies when FoW hides all Red heroes.");
            Assert(memAdv.Camps.Count > 0, "Expected Sylvan camp memory entries.");

            string testCampId = memAdv.Camps[0].campId;
            comms.SharedMemory.ReportCampObservation(testCampId, alive: false, observedTime: 92f, estimatedRespawnTime: 242f);

            memBeg.Update(view, blueSelf, match.Map);
            memAdv.UpdateWithSharedVision(view, blueSelf, match.Map, comms);

            BotCampMemory advCamp = null;
            for (int i = 0; i < memAdv.Camps.Count; i++)
            {
                if (memAdv.Camps[i].campId == testCampId) { advCamp = memAdv.Camps[i]; break; }
            }
            Assert(advCamp != null && !advCamp.expectedAlive && advCamp.lastObservedTime >= 92f,
                "UpdateWithSharedVision must sync shared cleared-camp observation from team comms.");

            BotCampMemory begCamp = null;
            for (int i = 0; i < memBeg.Camps.Count; i++)
            {
                if (memBeg.Camps[i].campId == testCampId) { begCamp = memBeg.Camps[i]; break; }
            }
            Assert(begCamp != null && begCamp.expectedAlive,
                "Beginner Update must NOT pull shared team camp observations.");
        }

        private static void CheckV060MacroLookaheadAndBuildsInLiveMatch()
        {
            LaneTuning tuning = LaneRulesetPresets.Create(MatchModeId.QuickTesting_WoodlandLane, 2.40f);
            var roster = new List<MatchRosterSlot>
            {
                new MatchRosterSlot
                {
                    slotIndex = 0, heroActorId = 1, team = LaneTeam.Blue, heroId = LaneHeroId.Miravel,
                    control = RosterControlKind.Bot, assignedRole = BotRole.MidSolo,
                    botDifficulty = BotDifficulty.Advanced, brainKind = BotBrainKind.V060,
                },
                new MatchRosterSlot
                {
                    slotIndex = 1, heroActorId = 2, team = LaneTeam.Red, heroId = LaneHeroId.Swordsman,
                    control = RosterControlKind.Bot, assignedRole = BotRole.MidSolo,
                    botDifficulty = BotDifficulty.Advanced, brainKind = BotBrainKind.V060,
                },
            };
            var match = new LaneMatch(roster, tuning) { MatchSeed = 9701 };
            var blueBot = new LaneBot(LaneTeam.Blue, 1, BotRole.MidSolo, BotBrainKind.V060, BotDifficulty.Advanced,
                BotPersonality.Neutral, new BotTeamCommBus(LaneTeam.Blue), "Mid");
            var redBot = new LaneBot(LaneTeam.Red, 2, BotRole.MidSolo, BotBrainKind.V060, BotDifficulty.Advanced,
                BotPersonality.Neutral, new BotTeamCommBus(LaneTeam.Red), "Mid");
            var bots = new List<LaneBot> { blueBot, redBot };

            for (int tick = 0; tick < 750 && !match.IsGameOver; tick++)
            {
                LaneBot.TickBotsWithSnapshot(match, bots, Dt);
                match.Tick(Dt);
            }

            LaneSnapshot endSnap = match.Snapshot();
            for (int i = 0; i < endSnap.heroes.Count; i++)
            {
                HeroSnap h = endSnap.heroes[i];
                Assert(!float.IsNaN(h.x) && !float.IsNaN(h.y) && !float.IsInfinity(h.x) && !float.IsInfinity(h.y),
                    $"V060 live match produced non-finite hero position for {h.heroId}.");
            }

            Assert(blueBot.Diagnostics.brainKind == BotBrainKind.V060 && redBot.Diagnostics.brainKind == BotBrainKind.V060,
                "Expected BotBrainKind.V060 diagnostics.");
            Assert(blueBot.Diagnostics.nextTargetItemId > 0 && redBot.Diagnostics.nextTargetItemId > 0,
                "Expected V060 bots to maintain positive adaptive target item IDs.");
            Assert(!string.IsNullOrEmpty(blueBot.Diagnostics.topUtilitySummary),
                "Expected populated topUtilitySummary from V060 macro planner.");
            Assert(blueBot.Diagnostics.lookaheadEvaluations + redBot.Diagnostics.lookaheadEvaluations > 0,
                "Expected tactical lookahead evaluations during 25s QuickTesting 1v1 clash.");
        }

        private static void CheckPredictiveLastHitAccuracy()
        {
            MechanicalBenchmarkReport rep = LaneMechanicalBenchmarks.RunAllScenarios(
                encountersPerScenario: 3, baseSeed: 9702,
                BotBrainKind.V060, BotDifficulty.Expert, maxThreads: 1, policyOverride: null, scenarioFilter: new[] { 0 });
            Assert(rep != null && rep.scenarios.Count == 1, "Expected 1 filtered farming scenario result.");
            ScenarioSummary farm = rep.scenarios[0];
            Assert(farm.primaryScore >= 50f && farm.compositeScore >= 55f,
                $"Expected V060 predictive LastHitPct >= 50 and Composite >= 55 (got {farm.primaryScore:0.00} / {farm.compositeScore:0.00}).");
        }

        private static void CheckBeginnerIntermediateCognitiveTierDifferentiation()
        {
            LaneTuning tuning = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            List<MatchRosterSlot> roster = LaneMatchPresets.BuildSixVsSixAsymmetricMirrored(
                BotDifficulty.Advanced, BotBrainKind.V060, allBots: true);
            var match = new LaneMatch(roster, tuning) { MatchSeed = 9706 };

            Vector2 objPos = match.Map.NearestWalkable(new Vector2(0f, 11f), true, true);
            Vector2 selfPos = match.Map.NearestWalkable(new Vector2(0f, -15f), true, true);
            var snap = new LaneSnapshot
            {
                tick = 9000,
                matchTime = 300f,
                waveNumber = 6,
                isStandardMode = true,
                baseGatesOpen = true,
                jungleUnlocked = true,
                heroes = new List<HeroSnap>
                {
                    new HeroSnap
                    {
                        id = 1, team = LaneTeam.Blue, heroId = LaneHeroId.LaserShooter, level = 8,
                        x = selfPos.x, y = selfPos.y, hp = 950f, maxHp = 950f, mana = 400f, maxMana = 400f,
                        resourceKind = HeroResourceKind.Mana, phase = LanePhase.Idle,
                        moveSpeed = 2.4f, attackDamage = 80f, armor = 20f, magicResist = 20f,
                    },
                },
                minions = new List<MinionSnap>(),
                towers = new List<TowerSnap>(),
                majorObjectives = new List<MajorObjectiveSnap>
                {
                    new MajorObjectiveSnap
                    {
                        id = "Prosperity",
                        kind = MajorObjectiveKind.Prosperity,
                        x = objPos.x,
                        y = objPos.y,
                        radius = 6f,
                        phase = MajorObjectivePhase.Capturing,
                        pitVisibleToBlue = true,
                    },
                },
                riverShrines = new List<RiverShrineSnap>(),
            };

            TeamPerceptionView view = TeamPerceptionView.Build(match, snap, LaneTeam.Blue);
            HeroSnap self = view.Allies[0];
            var comms = new BotTeamCommBus(LaneTeam.Blue);
            comms.TryEmitPing(senderHeroId: 2, BotPingKind.ContestObjective, objPos, now: view.MatchTime, laneId: "Mid", confidence: 1f);

            var mem = new BotMemory();
            mem.UpdateWithSharedVision(view, self, match.Map, comms);
            var buildPlan = new int[LaneItems.MaxSlots];
            LaneBotBuilds.BuildAdaptivePlan(self.heroId, BotRole.MidSolo, self, mem, true, buildPlan, out _);

            BotGoalDecision beg = new LaneBotV060Macro().Evaluate(
                match, view, mem, comms, self, BotRole.MidSolo, BotPersonality.Neutral, BotPolicyConfig.DefaultV060(), buildPlan, 0.5f, BotDifficulty.Beginner);
            BotGoalDecision inter = new LaneBotV060Macro().Evaluate(
                match, view, mem, comms, self, BotRole.MidSolo, BotPersonality.Neutral, BotPolicyConfig.DefaultV060(), buildPlan, 0.5f, BotDifficulty.Intermediate);
            BotGoalDecision adv = new LaneBotV060Macro().Evaluate(
                match, view, mem, comms, self, BotRole.MidSolo, BotPersonality.Neutral, BotPolicyConfig.DefaultV060(), buildPlan, 0.5f, BotDifficulty.Advanced);
            BotGoalDecision exp = new LaneBotV060Macro().Evaluate(
                match, view, mem, comms, self, BotRole.MidSolo, BotPersonality.Neutral, BotPolicyConfig.DefaultV060(), buildPlan, 0.5f, BotDifficulty.Expert);

            Assert(adv.goal == BotMacroGoalKind.ContestObjective,
                $"Advanced must contest nearby capturing objective at 26u with team ping (got {adv.goal}:{adv.score:0.00}).");
            Assert(adv.goal == exp.goal && Mathf.Approximately(adv.score, exp.score),
                $"Advanced and Expert cognitive macro decisions must remain identical (got {adv.goal}:{adv.score:0.00} vs {exp.goal}:{exp.score:0.00}).");
            Assert(beg.goal != BotMacroGoalKind.ContestObjective,
                $"Beginner must ignore distant >24u objectives and pings (got {beg.goal}:{beg.score:0.00}).");
            Assert(inter.goal != BotMacroGoalKind.ContestObjective || inter.score < adv.score - 0.05f,
                $"Intermediate objective utility must stay strictly below Advanced (got {inter.goal}:{inter.score:0.00} vs {adv.goal}:{adv.score:0.00}).");
        }

        private static void CheckV060ParallelDeterminismAndLegacyCompatibility()
        {
            var c1 = new BatchSimConfig
            {
                label = "v060_par_1",
                seed = 9703,
                matchMode = MatchModeId.SylvanMeridian_6v6,
                presetKind = RosterPresetKind.SixVsSixAsymmetricMirrored,
                difficulty = BotDifficulty.Advanced,
                brainKind = BotBrainKind.V060,
                personalityVariation = true,
                maxMatchMinutes = 1.5f,
                enableAnomalyTracking = true,
            };
            var c2 = new BatchSimConfig
            {
                label = "v060_par_2",
                seed = 9703,
                matchMode = MatchModeId.SylvanMeridian_6v6,
                presetKind = RosterPresetKind.SixVsSixAsymmetricMirrored,
                difficulty = BotDifficulty.Advanced,
                brainKind = BotBrainKind.V060,
                personalityVariation = true,
                maxMatchMinutes = 1.5f,
                enableAnomalyTracking = true,
            };

            List<MatchSimResult> par = LaneMatchSimulator.RunBatchParallel(new[] { c1, c2 }, maxThreads: 2);
            Assert(par.Count == 2, "Expected 2 parallel V060 sim results.");
            Assert(par[0].totalTicks == par[1].totalTicks &&
                   par[0].blueGoldTotal == par[1].blueGoldTotal &&
                   par[0].redGoldTotal == par[1].redGoldTotal &&
                   par[0].blueKills == par[1].blueKills &&
                   par[0].redKills == par[1].redKills,
                "Parallel V060 matches with identical seed must match bit-identically.");

            MatchSimResult leg = LaneMatchSimulator.RunSingleMatch(new BatchSimConfig
            {
                label = "leg_compat",
                seed = 9704,
                matchMode = MatchModeId.SylvanMeridian_6v6,
                presetKind = RosterPresetKind.SixVsSixAsymmetricMirrored,
                difficulty = BotDifficulty.Advanced,
                brainKind = BotBrainKind.LegacyV04,
                maxMatchMinutes = 0.5f,
                enableAnomalyTracking = false,
            });
            MatchSimResult v50 = LaneMatchSimulator.RunSingleMatch(new BatchSimConfig
            {
                label = "v050_compat",
                seed = 9704,
                matchMode = MatchModeId.SylvanMeridian_6v6,
                presetKind = RosterPresetKind.SixVsSixAsymmetricMirrored,
                difficulty = BotDifficulty.Advanced,
                brainKind = BotBrainKind.V050,
                maxMatchMinutes = 0.5f,
                enableAnomalyTracking = false,
            });
            Assert(leg.totalTicks > 0 && leg.heroResults.Length == 12 && v50.totalTicks > 0 && v50.heroResults.Length == 12,
                "LegacyV04 and V050 backward-compatibility smokes failed.");
        }

        private static void Assert(bool cond, string msg)
        {
            if (!cond) throw new Exception("[LaneV060Stage2Checks] FAILED: " + msg);
        }
    }
}
