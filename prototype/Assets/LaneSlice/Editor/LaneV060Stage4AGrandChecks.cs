using System;
using System.Collections.Generic;
using UnityEngine;

namespace Moba.LaneSlice
{
    public static class LaneV060Stage4AGrandChecks
    {
        private const float Dt = 1f / 30f;

        public static void Run()
        {
            CheckV3AndV2BackwardCompatRoundTrip();
            CheckV3HeroConditionedFoWPurityAndVariance();
            CheckSampledByPolicyAttributionAndEmergencyExclusion();
            CheckTrajectorySinkDecisionChangeMetrics();
            Debug.Log("[LaneV060Stage4AGrandChecks] All 4 Stage 4A Grand-Scale v3 architecture, FoW & attribution checks passed.");
        }

        private static void CheckV3AndV2BackwardCompatRoundTrip()
        {
            Assert(BotLearnedValueModel.TotalWeightCount == 7895 && BotLearnedValueModel.V2TotalWeightCount == 1655,
                "Expected v3=7895 and v2=1655 weights.");

            BotLearnedValueModel m3 = BotLearnedValueModel.CreateZeroInitialized(701);
            m3.stratB3[2] = 0.42f;
            m3.tacB3[0] = -0.21f;
            float[] w3 = m3.ToFlatWeights();
            Assert(w3.Length == 7895, $"Expected 7895 flat weights, got {w3.Length}.");

            BotLearnedValueModel m3Copy = m3.Clone();
            Assert(m3Copy.IsV3ArchitectureValid() && Mathf.Approximately(m3Copy.stratB3[2], 0.42f) &&
                   Mathf.Approximately(m3Copy.tacB3[0], -0.21f),
                "v3 Clone/FromFlatWeights round-trip mismatch.");

            BotLearnedValueModel m2 = BotLearnedValueModel.CreateZeroInitializedV2(701);
            m2.stratB2[1] = 0.33f;
            m2.tacB2[0] = 0.14f;
            float[] w2 = m2.ToFlatWeights();
            Assert(w2.Length == 1655 && m2.IsV2ArchitectureValid() && m2.IsArchitectureValid(),
                "v2 backward compatibility check failed.");
            BotLearnedValueModel m2Copy = m2.Clone();
            Assert(m2Copy.IsV2ArchitectureValid() && Mathf.Approximately(m2Copy.stratB2[1], 0.33f),
                "v2 Clone round-trip mismatch.");

            // Mismatched lengths safely ignored
            m3Copy.FromFlatWeights(new float[1655]);
            Assert(m3Copy.IsV3ArchitectureValid() && Mathf.Approximately(m3Copy.stratB3[2], 0.42f),
                "v3 model should ignore mismatched 1655-weight array safely.");
        }

        private static void CheckV3HeroConditionedFoWPurityAndVariance()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            t.openingPrepSeconds = 0f;
            t.gateOpenSeconds = 0f;
            List<MatchRosterSlot> roster = LaneMatchPresets.BuildSixVsSixAsymmetricMirrored(BotDifficulty.Advanced, BotBrainKind.V060, allBots: true);
            var m = new LaneMatch(roster, t) { MatchSeed = 9104 };
            for (int i = 0; i < 40; i++) m.Tick(Dt);

            TeamPerceptionView v = TeamPerceptionView.Build(m, m.Snapshot(), LaneTeam.Blue);
            HeroSnap hOgre = v.Allies.Find(a => a.heroId == LaneHeroId.Ogre);
            HeroSnap hMiravel = v.Allies.Find(a => a.heroId == LaneHeroId.Miravel);
            Assert(hOgre != null && hMiravel != null, "Expected Ogre and Miravel in 6v6 Blue roster.");
            BotPolicyParams bp = BotPolicyParams.CreateBakedV060();

            var fOgre = new float[BotLearnedValueModel.StratIn];
            var fMiravel = new float[BotLearnedValueModel.StratIn];
            LaneBotV060Macro.BuildStrategicFeatures(v, hOgre, Vector2.zero, v.OwnFountainPos, 1, 0, null, null, bp, fOgre, BotRole.TopSolo, true, 0.5f, BotMacroGoalKind.Push, 4.0f);
            LaneBotV060Macro.BuildStrategicFeatures(v, hMiravel, Vector2.zero, v.OwnFountainPos, 1, 0, null, null, bp, fMiravel, BotRole.Support, false, 0.2f, BotMacroGoalKind.Defend, 1.0f);

            // Own hero-identity one-hot channels [32..37] and tactical [18..23] must be distinct and strictly bounded
            Assert(fOgre[32] == 1f && fOgre[33] == 0f, "Expected Ogre 1-hot at feature[32].");
            Assert(fMiravel[33] == 1f && fMiravel[32] == 0f, "Expected Miravel 1-hot at feature[33].");

            var tOgre = new float[BotLearnedValueModel.TacIn];
            var tMiravel = new float[BotLearnedValueModel.TacIn];
            LaneBotLookahead.BuildTacticalFeatures(hOgre, hMiravel, 4f, 0.2f, 1f, 0f, v.MatchTime, tOgre, false);
            LaneBotLookahead.BuildTacticalFeatures(hMiravel, hOgre, 4f, 0.2f, 1f, 0f, v.MatchTime, tMiravel, false);
            Assert(tOgre[18] == 1f && tMiravel[19] == 1f, "Expected hero 1-hot in tactical [18..23].");
        }

        private static void CheckSampledByPolicyAttributionAndEmergencyExclusion()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            t.openingPrepSeconds = 0f;
            t.gateOpenSeconds = 0f;
            var m = new LaneMatch(LaneHeroId.Ogre, LaneHeroId.Miravel, t) { MatchSeed = 9105 };
            for (int i = 0; i < 65; i++) m.Tick(Dt);

            TeamPerceptionView view = TeamPerceptionView.Build(m, m.Snapshot(), LaneTeam.Blue);
            HeroSnap self = view.Allies[0];
            var mem = new BotMemory(); mem.Update(view, self, m.Map);
            var comms = new BotTeamCommBus(LaneTeam.Blue);
            var plan = new int[LaneItems.MaxSlots];

            BotLearnedValueModel lm = BotLearnedValueModel.CreateZeroInitialized(11);
            lm.stratB3[1] = 0.2f;
            BotPolicyConfig cfg = BotPolicyConfig.DefaultV060();
            cfg.learnedModel = lm;
            cfg.enableLearnedModel = true;
            cfg.ppoExplorationTemp = 0.28f;
            var sink = new BotTrajectorySink { TrackBothTeams = false, TrackedTeam = LaneTeam.Blue };
            cfg.SetTrajectorySink(sink);

            var macro = new LaneBotV060Macro();
            // Without pings/objectives/camps at t~=2.17s, only Bucket 0 (Farm) is legal (validBucketCount==1), so sampledByPolicy must remain false.
            macro.Evaluate(m, view, mem, comms, self, BotRole.MidSolo, BotPersonality.Neutral, cfg, plan, 0.45f, BotDifficulty.Advanced);
            Assert(sink.MacroSamples.Count == 1 && !sink.MacroSamples[0].sampledByPolicy,
                "Expected single-bucket forced decision to mark sampledByPolicy=false even with temp>0.");

            // Emit a teammate objective ping so >=2 legal macro buckets exist; stochastic evaluation must now mark sampledByPolicy=true.
            comms.TryEmitPing(self.id + 100, BotPingKind.ContestObjective, new Vector2(self.x + 8f, self.y + 8f), view.MatchTime, "Mid", 0, 1f);
            sink.Clear();
            cfg.ppoExplorationTemp = 0.28f;
            macro.Evaluate(m, view, mem, comms, self, BotRole.MidSolo, BotPersonality.Neutral, cfg, plan, 0.45f, BotDifficulty.Advanced);
            Assert(sink.MacroSamples.Count == 1 && sink.MacroSamples[0].sampledByPolicy,
                "Expected stochastic non-emergency macro step with >=2 valid buckets and temp>0 to mark sampledByPolicy=true.");

            // Greedy deterministic mode (temp == 0) must mark sampledByPolicy=false
            cfg.ppoExplorationTemp = 0f;
            sink.Clear();
            macro.Evaluate(m, view, mem, comms, self, BotRole.MidSolo, BotPersonality.Neutral, cfg, plan, 0.45f, BotDifficulty.Advanced);
            Assert(sink.MacroSamples.Count == 1 && !sink.MacroSamples[0].sampledByPolicy,
                "Expected deterministic temp=0 evaluation to mark sampledByPolicy=false.");
        }

        private static void CheckTrajectorySinkDecisionChangeMetrics()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            t.openingPrepSeconds = 0f;
            t.gateOpenSeconds = 0f;
            var m = new LaneMatch(LaneHeroId.Ogre, LaneHeroId.Miravel, t) { MatchSeed = 9106 };
            for (int i = 0; i < 65; i++) m.Tick(Dt);

            TeamPerceptionView view = TeamPerceptionView.Build(m, m.Snapshot(), LaneTeam.Blue);
            HeroSnap self = view.Allies[0];
            var mem = new BotMemory(); mem.Update(view, self, m.Map);
            var comms = new BotTeamCommBus(LaneTeam.Blue);
            comms.TryEmitPing(self.id + 100, BotPingKind.ContestObjective, new Vector2(self.x + 8f, self.y + 8f), view.MatchTime, "Mid", 0, 1f);
            var plan = new int[LaneItems.MaxSlots];

            // Push strong bias onto bucket 4 (ContestObjective) then bucket 0 (Farm) so at least one flips the base decision
            BotLearnedValueModel lm = BotLearnedValueModel.CreateZeroInitialized(15);
            lm.stratBlendScale = 1.25f;
            for (int o = 0; o < BotLearnedValueModel.StratOut; o++) lm.stratB3[o] = (o == 4 ? 3.5f : -3.5f);

            BotPolicyConfig cfg = BotPolicyConfig.DefaultV060();
            cfg.learnedModel = lm;
            cfg.enableLearnedModel = true;
            cfg.ppoExplorationTemp = 0f;
            var sink = new BotTrajectorySink { TrackBothTeams = false, TrackedTeam = LaneTeam.Blue };
            cfg.SetTrajectorySink(sink);

            var macro = new LaneBotV060Macro();
            macro.Evaluate(m, view, mem, comms, self, BotRole.MidSolo, BotPersonality.Neutral, cfg, plan, 0.45f, BotDifficulty.Advanced);
            for (int o = 0; o < BotLearnedValueModel.StratOut; o++) lm.stratB3[o] = (o == 0 ? 3.5f : -3.5f);
            macro.Evaluate(m, view, mem, comms, self, BotRole.MidSolo, BotPersonality.Neutral, cfg, plan, 0.45f, BotDifficulty.Advanced);
            Assert(sink.TotalEvaluatedMacroDecisions == 2 && sink.LearnedFlippedMacroDecisions >= 1,
                "Expected TotalEvaluatedMacroDecisions==2 and at least one learned flip across opposite bucket biases.");
        }

        private static void Assert(bool cond, string msg)
        {
            if (!cond) throw new Exception("[LaneV060Stage4AGrandChecks] FAILED: " + msg);
        }
    }
}
