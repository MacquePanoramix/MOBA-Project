using System;
using System.Collections.Generic;
using UnityEngine;

namespace Moba.LaneSlice
{
    public static class LaneV060Stage2DChecks
    {
        private const float Dt = 1f / 30f;

        public static void Run()
        {
            CheckStrictFoWZeroCheatPurity();
            CheckTrajectoryRecordingAndNullZeroOverhead();
            CheckLearnedModelBoundsSerializationAndParallelDeterminism();
            CheckPolicyProfilesAndDifficultyLadderIntegrity();
            Debug.Log("[LaneV060Stage2DChecks] All 4 Stage 2D Automated Learning, Curriculum, League & FoW checks passed.");
        }

        private static void CheckStrictFoWZeroCheatPurity()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            t.openingPrepSeconds = 0f;
            t.gateOpenSeconds = 0f;
            List<MatchRosterSlot> roster = LaneMatchPresets.BuildSixVsSixAsymmetricMirrored(BotDifficulty.Advanced, BotBrainKind.V060, allBots: true);

            var mA = new LaneMatch(roster, t) { MatchSeed = 9981 };
            var mB = new LaneMatch(roster, t) { MatchSeed = 9981 };
            for (int k = 0; k < 45; k++) { mA.Tick(Dt); mB.Tick(Dt); }

            for (int id = 7; id <= 12; id++)
            {
                mB.TeleportHeroForTest(id, new Vector2(96f, -52f + id));
                mB.SetHeroHpForTest(id, 42f);
                mB.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Red, actorHeroId = id, kind = LaneOrderKind.DevGrantGold, param = 9999 });
                mB.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Red, actorHeroId = id, kind = LaneOrderKind.DevGrantXp, param = 4500 });
            }
            mB.Tick(Dt);
            mA.Tick(Dt);

            TeamPerceptionView viewA = TeamPerceptionView.Build(mA, mA.Snapshot(), LaneTeam.Blue);
            TeamPerceptionView viewB = TeamPerceptionView.Build(mB, mB.Snapshot(), LaneTeam.Blue);
            Assert(viewA.VisibleEnemies.Count == 0 && viewB.VisibleEnemies.Count == 0,
                "Expected Red enemies out of Blue FoW at test tick 46.");

            HeroSnap sA = viewA.Allies[0];
            HeroSnap sB = viewB.Allies[0];
            BotPolicyParams bp = BotPolicyParams.CreateBakedV060();
            BotLearnedValueModel lm = BotLearnedValueModel.CreateZeroInitialized(77);
            float[] f14A = new float[BotLearnedValueModel.StratIn];
            float[] f14B = new float[BotLearnedValueModel.StratIn];
            Vector2 homePt = viewA.OwnFountainPos;

            LaneBotV060Macro.BuildStrategicFeatures(viewA, sA, new Vector2(sA.x, sA.y), homePt, 0, 0, null, null, bp, f14A);
            LaneBotV060Macro.BuildStrategicFeatures(viewB, sB, new Vector2(sB.x, sB.y), homePt, 0, 0, null, null, bp, f14B);

            float[] d6A = new float[BotLearnedValueModel.StratOut];
            float[] d6B = new float[BotLearnedValueModel.StratOut];
            float[] hStrat = new float[BotLearnedValueModel.StratHid];
            lm.EvaluateStrategicDelta(f14A, d6A, hStrat);
            lm.EvaluateStrategicDelta(f14B, d6B, hStrat);

            for (int i = 0; i < BotLearnedValueModel.StratIn; i++)
            {
                Assert(BitConverter.SingleToInt32Bits(f14A[i]) == BitConverter.SingleToInt32Bits(f14B[i]),
                    $"Strict FoW purity violation on strategic feature[{i}].");
            }
            for (int i = 0; i < BotLearnedValueModel.StratOut; i++)
            {
                Assert(BitConverter.SingleToInt32Bits(d6A[i]) == BitConverter.SingleToInt32Bits(d6B[i]),
                    $"Strict FoW purity violation on strategic output[{i}].");
            }

            float[] f12A = new float[BotLearnedValueModel.TacIn];
            float[] f12B = new float[BotLearnedValueModel.TacIn];
            float[] hTac = new float[BotLearnedValueModel.TacHid];
            LaneBotLookahead.BuildTacticalFeatures(sA, sA, 5f, 0f, 1f, 0f, viewA.MatchTime, f12A);
            LaneBotLookahead.BuildTacticalFeatures(sB, sB, 5f, 0f, 1f, 0f, viewB.MatchTime, f12B);
            for (int i = 0; i < BotLearnedValueModel.TacIn; i++)
            {
                Assert(BitConverter.SingleToInt32Bits(f12A[i]) == BitConverter.SingleToInt32Bits(f12B[i]),
                    $"Strict FoW purity violation on tactical feature[{i}].");
            }
            Assert(BitConverter.SingleToInt32Bits(lm.EvaluateTacticalValue(f12A, hTac)) ==
                   BitConverter.SingleToInt32Bits(lm.EvaluateTacticalValue(f12B, hTac)),
                "Strict FoW purity violation on tactical output.");
        }

        private static void CheckTrajectoryRecordingAndNullZeroOverhead()
        {
            var sink = new BotTrajectorySink { TrackBothTeams = false, TrackedTeam = LaneTeam.Blue };
            BotPolicyConfig cfgWithSink = BotPolicyConfig.DefaultV060();
            cfgWithSink.SetTrajectorySink(sink);

            var simWithSink = new BatchSimConfig
            {
                label = "traj_sink_on",
                seed = 4401,
                matchMode = MatchModeId.SylvanMeridian_6v6,
                presetKind = RosterPresetKind.SixVsSixAsymmetricMirrored,
                referenceMoveSpeed = 2.40f,
                difficulty = BotDifficulty.Advanced,
                brainKind = BotBrainKind.V060,
                bluePolicy = cfgWithSink,
                redPolicy = BotPolicyConfig.DefaultV060(),
                maxMatchMinutes = 2f,
                enableAnomalyTracking = false,
            };
            MatchSimResult res = LaneMatchSimulator.RunSingleMatch(simWithSink);
            Assert(res.totalTicks > 100 && sink.MacroSamples.Count >= 10,
                $"Expected BotTrajectorySink to record macro decision samples (got {sink.MacroSamples.Count}).");

            for (int i = 0; i < Math.Min(32, sink.MacroSamples.Count); i++)
            {
                BotMacroDecisionSample s = sink.MacroSamples[i];
                Assert(s.team == LaneTeam.Blue && s.chosenBucket >= 0 && s.chosenBucket < 6 && s.validBucketMask != 0,
                    $"Invalid recorded macro sample bucket/team ({s.team}, b={s.chosenBucket}, mask={s.validBucketMask}).");
                for (int f = 0; f < s.features14.Length; f++)
                {
                    Assert(!float.IsNaN(s.features14[f]) && !float.IsInfinity(s.features14[f]),
                        $"NaN/Inf in recorded FoW feature[{f}].");
                }
            }

            BotPolicyConfig cfgNoSink = BotPolicyConfig.DefaultV060();
            Assert(cfgNoSink.GetTrajectorySink() == null && cfgNoSink.Clone().GetTrajectorySink() == null,
                "Default BotPolicyConfig should have null trajectorySink.");
        }

        private static void CheckLearnedModelBoundsSerializationAndParallelDeterminism()
        {
            BotLearnedValueModel m = BotLearnedValueModel.CreateZeroInitialized(303);
            m.stratBlendScale = 0.25f;
            m.tacBlendScale = 0.30f;
            float[] flat = m.ToFlatWeights();
            Assert(flat.Length == BotLearnedValueModel.TotalWeightCount,
                $"Unexpected TotalWeightCount {flat.Length}.");

            flat[0] = float.NaN;
            flat[flat.Length - 1] = 999f;
            var m2 = new BotLearnedValueModel { stratBlendScale = m.stratBlendScale, tacBlendScale = m.tacBlendScale };
            m2.FromFlatWeights(flat);
            float[] rt = m2.ToFlatWeights();
            Assert(rt[0] == 0f && rt[rt.Length - 1] <= 3f,
                "FromFlatWeights failed to sanitize NaN or clamp extreme weight.");

            var pol = BotPolicyConfig.DefaultV060();
            pol.learnedModel = m2;
            pol.enableLearnedModel = true;
            var simCfg = new BatchSimConfig
            {
                label = "learned_2t_det",
                seed = 4402,
                matchMode = MatchModeId.SylvanMeridian_6v6,
                presetKind = RosterPresetKind.SixVsSixAsymmetricMirrored,
                referenceMoveSpeed = 2.40f,
                difficulty = BotDifficulty.Advanced,
                brainKind = BotBrainKind.V060,
                bluePolicy = pol,
                redPolicy = pol.Clone(),
                personalityVariation = true,
                maxMatchMinutes = 2f,
                enableAnomalyTracking = false,
            };
            List<MatchSimResult> det = LaneMatchSimulator.RunBatchParallel(new[] { simCfg, simCfg }, maxThreads: 2);
            Assert(det.Count == 2 && det[0].totalTicks == det[1].totalTicks &&
                   det[0].blueGoldTotal == det[1].blueGoldTotal && det[0].redGoldTotal == det[1].redGoldTotal,
                "Learned-model 2-thread parallel run diverged between identical seeds!");
        }

        private static void CheckPolicyProfilesAndDifficultyLadderIntegrity()
        {
            BotPolicyConfig defV6 = BotPolicyConfig.DefaultV060();
            BotPolicyConfig stg2 = BotPolicyConfig.CreateStage2Baseline();
            Assert(defV6.enableAdaptiveShop && defV6.enableHierarchicalMacro && defV6.enableExpandedLookahead,
                "DefaultV060 must keep Stage 2C enhancements enabled.");
            Assert(!stg2.enableAdaptiveShop && !stg2.enableHierarchicalMacro && !stg2.enableExpandedLookahead,
                "CreateStage2Baseline must preserve Stage 2 comparison flags.");

            var seenLabels = new HashSet<string>();
            foreach (BotSpecialistKind sk in Enum.GetValues(typeof(BotSpecialistKind)))
            {
                if (sk == BotSpecialistKind.None) continue;
                BotPolicyConfig t = BotPolicyConfig.CreateSpecialistTeacher(sk);
                Assert(t != null && seenLabels.Add(t.label), $"Duplicate/null specialist teacher {sk}.");
            }

            BotSkillProfile beg = LaneBotDifficulty.GetProfile(BotDifficulty.Beginner);
            BotSkillProfile inter = LaneBotDifficulty.GetProfile(BotDifficulty.Intermediate);
            BotSkillProfile adv = LaneBotDifficulty.GetProfile(BotDifficulty.Advanced);
            BotSkillProfile exp = LaneBotDifficulty.GetProfile(BotDifficulty.Expert);
            Assert(beg.reactionDelayMinSec > exp.reactionDelayMaxSec &&
                   beg.predictionFactor < inter.predictionFactor &&
                   inter.predictionFactor < adv.predictionFactor &&
                   adv.predictionFactor < exp.predictionFactor,
                "Zero-cheat 4-tier difficulty ladder profiles must remain strictly monotonic.");
        }

        private static void Assert(bool cond, string msg)
        {
            if (!cond) throw new Exception("[LaneV060Stage2DChecks] FAILED: " + msg);
        }
    }
}
