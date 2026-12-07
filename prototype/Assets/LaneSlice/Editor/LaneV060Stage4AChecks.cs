using System;
using System.Collections.Generic;
using UnityEngine;

namespace Moba.LaneSlice
{
    public static class LaneV060Stage4AChecks
    {
        private const float Dt = 1f / 30f;

        public static void Run()
        {
            CheckV2ModelArchitectureAndFoWPurity();
            CheckResidualSoftmaxLowTempConvergence();
            CheckTotalGoldEarnedInvariantAcrossPurchases();
            CheckLegacy399WeightLoadSafety();
            CheckCountergankAwarenessAndLookaheadHysteresis();
            Debug.Log("[LaneV060Stage4AChecks] All 5 Stage 4A AI architecture & behavioral reliability checks passed.");
        }

        private static void CheckV2ModelArchitectureAndFoWPurity()
        {
            Assert(BotLearnedValueModel.V2StratIn == 32 && BotLearnedValueModel.V2StratHid == 32 &&
                   BotLearnedValueModel.V2TacIn == 18 && BotLearnedValueModel.V2TacHid == 20 &&
                   BotLearnedValueModel.V2TotalWeightCount == 1655,
                "Unexpected v2 compatibility dimensions.");
            Assert(BotLearnedValueModel.StratIn == 48 && BotLearnedValueModel.StratHid == 64 &&
                   BotLearnedValueModel.StratHid2 == 48 && BotLearnedValueModel.StratOut == 6,
                "Unexpected v3 Strat dimensions.");
            Assert(BotLearnedValueModel.TacIn == 24 && BotLearnedValueModel.TacHid == 32 &&
                   BotLearnedValueModel.TacHid2 == 16 && BotLearnedValueModel.TacOut == 1,
                "Unexpected v3 Tac dimensions.");
            Assert(BotLearnedValueModel.TotalWeightCount == 7895,
                $"Expected 7895 v3 weights, got {BotLearnedValueModel.TotalWeightCount}");

            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            t.openingPrepSeconds = 0f;
            t.gateOpenSeconds = 0f;
            List<MatchRosterSlot> roster = LaneMatchPresets.BuildSixVsSixAsymmetricMirrored(BotDifficulty.Advanced, BotBrainKind.V060, allBots: true);

            var mA = new LaneMatch(roster, t) { MatchSeed = 9981 };
            var mB = new LaneMatch(roster, t) { MatchSeed = 9981 };
            for (int k = 0; k < 45; k++) { mA.Tick(Dt); mB.Tick(Dt); }

            // Mutate hidden enemies in mB (far inside Red base FoW)
            for (int id = 7; id <= 12; id++)
            {
                mB.TeleportHeroForTest(id, new Vector2(96f, -52f + id));
                mB.SetHeroHpForTest(id, 42f);
                mB.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Red, actorHeroId = id, kind = LaneOrderKind.DevGrantGold, param = 8888 });
            }
            mA.Tick(Dt);
            mB.Tick(Dt);

            TeamPerceptionView vA = TeamPerceptionView.Build(mA, mA.Snapshot(), LaneTeam.Blue);
            TeamPerceptionView vB = TeamPerceptionView.Build(mB, mB.Snapshot(), LaneTeam.Blue);
            HeroSnap sA = vA.Allies[0];
            HeroSnap sB = vB.Allies[0];

            BotPolicyParams bp = BotPolicyParams.CreateBakedV060();
            BotLearnedValueModel lm = BotLearnedValueModel.CreateZeroInitialized(42);
            lm.stratB3[0] = 0.25f;

            var f48A = new float[BotLearnedValueModel.StratIn];
            var f48B = new float[BotLearnedValueModel.StratIn];
            var d6A = new float[BotLearnedValueModel.StratOut];
            var d6B = new float[BotLearnedValueModel.StratOut];
            var hidS = new float[BotLearnedValueModel.StratHid];

            LaneBotV060Macro.BuildStrategicFeatures(vA, sA, new Vector2(sA.x, sA.y), vA.OwnFountainPos, 0, 0, null, null, bp, f48A, BotRole.BotCarry, true, 0.5f);
            LaneBotV060Macro.BuildStrategicFeatures(vB, sB, new Vector2(sB.x, sB.y), vB.OwnFountainPos, 0, 0, null, null, bp, f48B, BotRole.BotCarry, true, 0.5f);
            lm.EvaluateStrategicDelta(f48A, d6A, hidS);
            lm.EvaluateStrategicDelta(f48B, d6B, hidS);

            for (int i = 0; i < BotLearnedValueModel.StratIn; i++)
            {
                Assert(BitConverter.SingleToInt32Bits(f48A[i]) == BitConverter.SingleToInt32Bits(f48B[i]),
                    $"FoW leak in 48-dim strategic feature[{i}].");
            }
            Assert(f48A[16] == 1f && f48A[24] == 1f, "Expected role one-hot & shop readiness features in [14..31].");

            var f24A = new float[BotLearnedValueModel.TacIn];
            var f24B = new float[BotLearnedValueModel.TacIn];
            var hidT = new float[BotLearnedValueModel.TacHid];
            LaneBotLookahead.BuildTacticalFeatures(sA, sA, 5f, 0f, 1f, 0f, vA.MatchTime, f24A, nearEnemyTower: false);
            LaneBotLookahead.BuildTacticalFeatures(sB, sB, 5f, 0f, 1f, 0f, vB.MatchTime, f24B, nearEnemyTower: false);
            for (int i = 0; i < BotLearnedValueModel.TacIn; i++)
            {
                Assert(BitConverter.SingleToInt32Bits(f24A[i]) == BitConverter.SingleToInt32Bits(f24B[i]),
                    $"FoW leak in 24-dim tactical feature[{i}].");
            }
            Assert(BitConverter.SingleToInt32Bits(lm.EvaluateTacticalValue(f24A, hidT)) ==
                   BitConverter.SingleToInt32Bits(lm.EvaluateTacticalValue(f24B, hidT)),
                "FoW leak in v3 tactical evaluation.");

            // Also verify backward-compatible v2 evaluation
            BotLearnedValueModel lmV2 = BotLearnedValueModel.CreateZeroInitializedV2(42);
            lmV2.stratB2[0] = 0.25f;
            lmV2.EvaluateStrategicDelta(f48A, d6A, hidS);
            Assert(lmV2.IsV2ArchitectureValid() && d6A[0] > 0f, "Expected legacy v2 compatibility check to pass.");
        }

        private static void CheckResidualSoftmaxLowTempConvergence()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            t.openingPrepSeconds = 0f;
            t.gateOpenSeconds = 0f;
            List<MatchRosterSlot> roster = LaneMatchPresets.BuildSixVsSixAsymmetricMirrored(BotDifficulty.Advanced, BotBrainKind.V060, allBots: true);
            var m = new LaneMatch(roster, t) { MatchSeed = 5102 };
            for (int i = 0; i < 60; i++) m.Tick(Dt);

            TeamPerceptionView view = TeamPerceptionView.Build(m, m.Snapshot(), LaneTeam.Blue);
            HeroSnap self = view.Allies[0];
            var mem = new BotMemory(); mem.Update(view, self, m.Map);
            var comms = new BotTeamCommBus(LaneTeam.Blue);
            var plan = new int[LaneItems.MaxSlots];

            BotLearnedValueModel lm = BotLearnedValueModel.CreateZeroInitialized(99);
            lm.stratBlendScale = 0.35f;
            lm.stratB3[0] = 0.8f;

            BotPolicyConfig detCfg = BotPolicyConfig.DefaultV060();
            detCfg.learnedModel = lm;
            detCfg.enableLearnedModel = true;
            detCfg.ppoExplorationTemp = 0f;

            BotPolicyConfig softCfg = detCfg.Clone();
            softCfg.ppoExplorationTemp = 0.005f;
            var sink = new BotTrajectorySink { TrackBothTeams = false, TrackedTeam = LaneTeam.Blue };
            softCfg.SetTrajectorySink(sink);

            var macroDet = new LaneBotV060Macro();
            var macroSoft = new LaneBotV060Macro();
            BotGoalDecision decDet = macroDet.Evaluate(m, view, mem, comms, self, BotRole.TopSolo, BotPersonality.Neutral, detCfg, plan, 0.45f, BotDifficulty.Advanced);
            BotGoalDecision decSoft = macroSoft.Evaluate(m, view, mem, comms, self, BotRole.TopSolo, BotPersonality.Neutral, softCfg, plan, 0.45f, BotDifficulty.Advanced);

            Assert(decDet.goal == decSoft.goal,
                $"Residual softmax at very low temperature ({decSoft.goal}) must match greedy argmax ({decDet.goal}).");
            Assert(sink.MacroSamples.Count == 1 && sink.MacroSamples[0].baseBucketScores6 != null &&
                   sink.MacroSamples[0].baseBucketScores6.Length == 6 &&
                   sink.MacroSamples[0].teamCtx12 != null && sink.MacroSamples[0].teamCtx12.Length == 12,
                "Trajectory sample must record 6 residual base bucket scores & 12 teamCtx features.");
        }

        private static void CheckTotalGoldEarnedInvariantAcrossPurchases()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            t.openingPrepSeconds = 0f;
            t.gateOpenSeconds = 0f;
            var m = new LaneMatch(LaneHeroId.Ogre, LaneHeroId.Miravel, t) { MatchSeed = 5103 };
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.DevGrantGold, param = 1200 });
            m.Tick(Dt);

            TeamPerceptionView vBefore = TeamPerceptionView.Build(m, m.Snapshot(), LaneTeam.Blue);
            HeroSnap hBefore = vBefore.Allies[0];
            var sink = new BotTrajectorySink { TrackBothTeams = false, TrackedTeam = LaneTeam.Blue };
            BotPolicyConfig cfg = BotPolicyConfig.DefaultV060();
            cfg.SetTrajectorySink(sink);
            var mem = new BotMemory(); mem.Update(vBefore, hBefore, m.Map);
            var comms = new BotTeamCommBus(LaneTeam.Blue);
            var macro = new LaneBotV060Macro();
            var plan = new int[LaneItems.MaxSlots];

            macro.Evaluate(m, vBefore, mem, comms, hBefore, BotRole.MidSolo, BotPersonality.Neutral, cfg, plan, 0.45f);
            int totalBefore = sink.MacroSamples[sink.MacroSamples.Count - 1].selfTotalGold;

            // Purchase a standard component (350g) -> liquid gold drops, totalGoldEarned must NOT drop
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.BuyItem, param = LaneItemIds.ShortSword });
            m.Tick(Dt);
            TeamPerceptionView vAfter = TeamPerceptionView.Build(m, m.Snapshot(), LaneTeam.Blue);
            HeroSnap hAfter = vAfter.Allies[0];
            macro.Evaluate(m, vAfter, mem, comms, hAfter, BotRole.MidSolo, BotPersonality.Neutral, cfg, plan, 0.45f);
            int totalAfter = sink.MacroSamples[sink.MacroSamples.Count - 1].selfTotalGold;

            Assert(hAfter.gold < hBefore.gold && totalAfter >= totalBefore,
                $"selfTotalGold dropped across BuyItem ({totalBefore} -> {totalAfter}) while liquid gold dropped ({hBefore.gold} -> {hAfter.gold}).");
        }

        private static void CheckLegacy399WeightLoadSafety()
        {
            BotLearnedValueModel m = BotLearnedValueModel.CreateZeroInitialized(17);
            float originalWeight = m.stratW1[0];
            var legacyFlat = new float[399];
            for (int i = 0; i < legacyFlat.Length; i++) legacyFlat[i] = 1.25f;

            m.FromFlatWeights(legacyFlat);
            Assert(Mathf.Approximately(m.stratW1[0], originalWeight) && m.IsArchitectureValid(),
                "FromFlatWeights must safely ignore short legacy 399-weight vectors without corrupting v2 buffers.");
        }

        private static void CheckCountergankAwarenessAndLookaheadHysteresis()
        {
            // Run a deterministic encounter of 11_GankingAndCounterganking + verify lookahead scratch state updates
            var roster = new List<MatchRosterSlot>
            {
                new MatchRosterSlot { heroActorId = 1, team = LaneTeam.Blue, heroId = LaneHeroId.Ogre, assignedRole = BotRole.TopSolo },
                new MatchRosterSlot { heroActorId = 2, team = LaneTeam.Blue, heroId = LaneHeroId.Swordsman, assignedRole = BotRole.SafeJungle },
                new MatchRosterSlot { heroActorId = 3, team = LaneTeam.Red, heroId = LaneHeroId.Miravel, assignedRole = BotRole.TopSolo },
                new MatchRosterSlot { heroActorId = 4, team = LaneTeam.Red, heroId = LaneHeroId.Swordsman, assignedRole = BotRole.AdvancedJungle },
            };
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            t.openingPrepSeconds = 0f; t.gateOpenSeconds = 0f; t.waveFirstSpawnDelay = 99999f; t.waveInterval = 99999f;
            var m = new LaneMatch(roster, t) { MatchSeed = 5105 };
            m.GrantXpForTest(LaneTeam.Blue, 3200f);
            m.GrantXpForTest(LaneTeam.Red, 3200f);
            m.TeleportHeroForTest(1, new Vector2(-12f, 52f));
            m.SetHeroHpForTest(1, 360f);
            m.TeleportHeroForTest(2, new Vector2(-17f, 45f));
            m.TeleportHeroForTest(3, new Vector2(-8f, 52f));
            m.TeleportHeroForTest(4, new Vector2(-2f, 47f));
            m.Tick(Dt);

            TeamPerceptionView vBlue = TeamPerceptionView.Build(m, m.Snapshot(), LaneTeam.Blue);
            HeroSnap safeJg = vBlue.FindAlly(2);
            var mem = new BotMemory(); mem.Update(vBlue, safeJg, m.Map);
            var comms = new BotTeamCommBus(LaneTeam.Blue);
            var macro = new LaneBotV060Macro();
            var plan = new int[LaneItems.MaxSlots];

            BotGoalDecision jgDec = macro.Evaluate(
                m, vBlue, mem, comms, safeJg, BotRole.SafeJungle, BotPersonality.Neutral,
                BotPolicyConfig.DefaultV060(), plan, 0.45f, BotDifficulty.Expert);

            Assert(jgDec.goal == BotMacroGoalKind.Countergank || jgDec.goal == BotMacroGoalKind.ProtectAlly || jgDec.goal == BotMacroGoalKind.Trade,
                $"Expected SafeJungle to respond immediately to threatened allied lane skirmish (got {jgDec.goal}).");

            var scratch = new BotLookaheadScratch();
            HeroSnap enemy = vBlue.VisibleEnemies.Count > 0 ? vBlue.VisibleEnemies[0] : null;
            Assert(enemy != null, "Expected visible Red hero in Countergank scenario.");
            bool ok = LaneBotLookahead.TryPlanBestTacticalAction(
                m, vBlue, mem, safeJg, enemy, null, jgDec, LaneBotDifficulty.GetProfile(BotDifficulty.Expert),
                BotPersonality.Neutral, BotPolicyConfig.DefaultV060(), scratch, default, false, new Vector2(-8f, 52f),
                out _, out _, out _, out _, out _, out _);
            Assert(ok && scratch.lastPlanKind >= 0 && scratch.lastPlanTime >= 0f,
                "Expected Lookahead to record lastPlanKind & lastPlanTime for oscillation hysteresis.");
        }

        private static void Assert(bool cond, string msg)
        {
            if (!cond) throw new Exception("[LaneV060Stage4AChecks] FAILED: " + msg);
        }
    }
}
