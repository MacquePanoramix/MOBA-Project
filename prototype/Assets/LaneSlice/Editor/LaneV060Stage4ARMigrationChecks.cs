using System;
using System.Collections.Generic;
using UnityEngine;

namespace Moba.LaneSlice
{
    public static class LaneV060Stage4ARMigrationChecks
    {
        public static void Run()
        {
            CheckDescriptorsAndStrictFoWPurity();
            CheckV3ToV4EquivalenceAndHeroAdapterZeroDisruption();
            CheckCompatibilityValidation();
            CheckMultiThreadedCurriculumTrajectories();
            Debug.Log("[LaneV060Stage4ARMigrationChecks] All 4 Stage 4A-R descriptor, v4 modular migration & multi-thread checks passed.");
        }

        private static void CheckDescriptorsAndStrictFoWPurity()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            t.openingPrepSeconds = 0f;
            var m = new LaneMatch(LaneHeroId.Ogre, LaneHeroId.Miravel, t);
            LaneSnapshot snap = m.Snapshot();

            LaneHeroId[] allHeroes =
            {
                LaneHeroId.Ogre, LaneHeroId.Miravel, LaneHeroId.Swordsman,
                LaneHeroId.LaserShooter, LaneHeroId.AllPassive, LaneHeroId.BombPlanter,
            };
            for (int hi = 0; hi < allHeroes.Length; hi++)
            {
                var hSnap = new HeroSnap
                {
                    id = 10 + hi,
                    heroId = allHeroes[hi],
                    team = LaneTeam.Blue,
                    level = 6,
                    hp = 700f,
                    maxHp = 1000f,
                    mana = 250f,
                    maxMana = 500f,
                    attackDamage = 85f,
                    moveSpeed = 3.2f,
                    rankQ = 2, rankW = 2, rankE = 1, rankR = 1,
                    cdQ = 0f, cdW = 3f, cdE = 0f, cdR = 10f,
                    costQ = 40f, costW = 50f, costE = 60f, costR = 100f,
                };
                TeamPerceptionView view = TeamPerceptionView.Build(m, snap, LaneTeam.Blue);
                HeroAiDescriptor hd = LaneAiDescriptors.BuildHeroDescriptor(m, view, hSnap);
                Assert(hd.schemaVersion == AiSchemaManifest.CurrentVersion && hd.abilities.Length == 4 && hd.uniqueMechanicState.Length == 8,
                    $"Invalid descriptor built for {allHeroes[hi]}.");

                // FoW purity: mutating hidden enemies on snap (visibleToBlue == false) must NOT affect FillDescriptorFeatures16 or FillUniqueMechanicFeatures8
                var d16A = new float[16];
                var d16B = new float[16];
                var u8A = new float[8];
                var u8B = new float[8];
                LaneAiDescriptors.FillDescriptorFeatures16(hSnap, view, t, d16A, 0);
                LaneAiDescriptors.FillUniqueMechanicFeatures8(hSnap, view, u8A, 0);

                snap.heroes[1].x += 5f;
                snap.heroes[1].hp = 50f;
                snap.heroes[1].visibleToBlue = false;
                TeamPerceptionView viewAfterHidden = TeamPerceptionView.Build(m, snap, LaneTeam.Blue);
                LaneAiDescriptors.FillDescriptorFeatures16(hSnap, viewAfterHidden, t, d16B, 0);
                LaneAiDescriptors.FillUniqueMechanicFeatures8(hSnap, viewAfterHidden, u8B, 0);
                for (int k = 0; k < 16; k++)
                {
                    Assert(Mathf.Approximately(d16A[k], d16B[k]), $"FillDescriptorFeatures16 FoW mismatch at [{k}].");
                }
                for (int k = 0; k < 8; k++)
                {
                    Assert(Mathf.Approximately(u8A[k], u8B[k]), $"FillUniqueMechanicFeatures8 FoW mismatch at [{k}].");
                }
            }

            // Item descriptors
            int firstItemId = LaneItems.Catalog[0].Id;
            ItemAiDescriptor basicItem = LaneAiDescriptors.BuildItemDescriptor(firstItemId, isStandardMode: true);
            Assert(basicItem.itemId == firstItemId && basicItem.cost >= 0, $"Expected valid ItemAiDescriptor for item {firstItemId}.");
        }

        private static void CheckV3ToV4EquivalenceAndHeroAdapterZeroDisruption()
        {
            BotLearnedValueModel m3 = BotLearnedValueModel.CreateZeroInitialized(555);
            // Inject non-zero output weights to make equivalence test non-trivial!
            for (int i = 0; i < m3.stratW3.Length; i++) m3.stratW3[i] = ((i % 7) - 3) * 0.04f;
            for (int o = 0; o < m3.stratB3.Length; o++) m3.stratB3[o] = (o - 2.5f) * 0.05f;
            for (int i = 0; i < m3.tacW3.Length; i++) m3.tacW3[i] = ((i % 5) - 2) * 0.06f;
            m3.tacB3[0] = 0.08f;

            BotLearnedValueModel m4 = BotModelMigrator.MigrateToV4(m3, out string log, new[] { 0, 1, 2, 3, 4, 5 });
            Assert(m4 != null && m4.IsV4ArchitectureValid() && m4.ToFlatWeights().Length == BotLearnedValueModel.V4SharedWeightCount,
                $"v3->v4 migration failed: {log}");

            var s64 = new float[BotLearnedValueModel.V4StratIn];
            for (int i = 0; i < BotLearnedValueModel.StratIn; i++) s64[i] = Mathf.Sin(i * 0.37f) * 0.6f;
            var t32 = new float[BotLearnedValueModel.V4TacIn];
            for (int i = 0; i < BotLearnedValueModel.TacIn; i++) t32[i] = Mathf.Cos(i * 0.41f) * 0.5f;

            var d3 = new float[BotLearnedValueModel.StratOut];
            var d4 = new float[BotLearnedValueModel.StratOut];
            var hid3 = new float[BotLearnedValueModel.StratHid];
            var hid4 = new float[BotLearnedValueModel.V4StratHid];

            for (int hero = 0; hero < 6; hero++)
            {
                m3.EvaluateStrategicDelta(s64, d3, hid3, hero);
                m4.EvaluateStrategicDelta(s64, d4, hid4, hero);
                for (int b = 0; b < BotLearnedValueModel.StratOut; b++)
                {
                    float diff = Mathf.Abs(d3[b] - d4[b]);
                    Assert(diff < 1e-5f, $"v3->v4 macro mismatch hero={hero} bucket={b}: v3={d3[b]:0.000000}, v4={d4[b]:0.000000}");
                }
            }

            float v3Scalar = m3.EvaluateTacticalValue(t32, hid3);
            var planDeltas = new float[BotLearnedValueModel.V4TacOut];
            m4.EvaluateTacticalPlanDeltas(t32, planDeltas, hid4, 0);
            int[] offNeutralPlans = { 0, 1, 2, 3, 7 };
            for (int i = 0; i < offNeutralPlans.Length; i++)
            {
                int pk = offNeutralPlans[i];
                Assert(Mathf.Abs(planDeltas[pk] - v3Scalar) < 1e-5f,
                    $"v3->v4 tactical plan[{pk}] mismatch: {planDeltas[pk]:0.000000} vs {v3Scalar:0.000000}");
            }
            int[] defPlans = { 4, 5, 9 };
            for (int i = 0; i < defPlans.Length; i++)
            {
                int pk = defPlans[i];
                Assert(planDeltas[pk] * v3Scalar <= 1e-6f, $"Expected opposite/defensive sign for plan[{pk}].");
            }

            // Adding a synthetic 7th hero adapter (heroId=6) causes ZERO disruption to heroes 0..5
            BotLearnedValueModel m4Plus = BotModelMigrator.AddHeroAdapter(m4, newHeroId: 6, seed: 909);
            Assert(m4Plus.FindHeroAdapter(6) != null, "Expected new HeroAdapterWeights for hero 6.");
            for (int i = 0; i < s64.Length; i++) s64[i] = Mathf.Sin(i * 0.23f) * 0.7f;
            for (int i = 0; i < t32.Length; i++) t32[i] = Mathf.Cos(i * 0.29f) * 0.7f;
            var pdA = new float[BotLearnedValueModel.V4TacOut];
            var pdB = new float[BotLearnedValueModel.V4TacOut];
            for (int hero = 0; hero < 6; hero++)
            {
                m4.EvaluateStrategicDelta(s64, d3, hid4, hero);
                m4Plus.EvaluateStrategicDelta(s64, d4, hid4, hero);
                for (int b = 0; b < 6; b++) Assert(Mathf.Approximately(d3[b], d4[b]), $"Hero {hero} macro disrupted by adding hero 6.");

                m4.EvaluateTacticalPlanDeltas(t32, pdA, hid4, hero);
                m4Plus.EvaluateTacticalPlanDeltas(t32, pdB, hid4, hero);
                for (int p = 0; p < 13; p++) Assert(Mathf.Approximately(pdA[p], pdB[p]), $"Hero {hero} tac disrupted by adding hero 6.");
            }
        }

        private static void CheckCompatibilityValidation()
        {
            BotLearnedValueModel m4 = BotLearnedValueModel.CreateZeroInitializedV4(101);
            ModelCompatibilityMetadata good = m4.compatibility.Clone();
            Assert(BotModelMigrator.ValidateCompatibility(m4, good, ModelLoadMode.ExactResume, out string okReason),
                $"Expected ExactResume to succeed: {okReason}");

            ModelCompatibilityMetadata badReward = good.Clone();
            badReward.rewardVersion = "v4r_different";
            Assert(!BotModelMigrator.ValidateCompatibility(m4, badReward, ModelLoadMode.ExactResume, out _),
                "ExactResume should reject mismatched rewardVersion.");

            BotLearnedValueModel m3 = BotLearnedValueModel.CreateZeroInitialized(101);
            Assert(!BotModelMigrator.ValidateCompatibility(m3, good, ModelLoadMode.ExactResume, out _),
                "ExactResume should reject schemaVersion v3 against v4.");
            Assert(BotModelMigrator.ValidateCompatibility(m3, good, ModelLoadMode.CompatibleMigration, out _),
                "CompatibleMigration should allow v3 -> v4 upgrade.");
        }

        private static void CheckMultiThreadedCurriculumTrajectories()
        {
            BotPolicyConfig pol = BotPolicyConfig.DefaultV060();
            int[] filter = { 0, 3, 5, 11 };
            MechanicalBenchmarkReport rep = LaneMechanicalBenchmarks.RunAllScenariosWithTrajectories(
                encountersPerScenario: 1,
                baseSeed: 4040,
                brain: BotBrainKind.V060,
                diff: BotDifficulty.Expert,
                maxThreads: 2,
                basePolicy: pol,
                scenarioFilter: filter,
                out List<BotTrajectorySink> sinks);

            Assert(rep != null && sinks != null && sinks.Count == 4,
                $"Expected 4 collected curriculum sinks, got {sinks?.Count ?? -1}.");
            for (int i = 0; i < sinks.Count; i++)
            {
                BotTrajectorySink s = sinks[i];
                Assert(s.ScenarioId == filter[i] && s.MatchEndTime > 0f && s.TerminalHeroStats.Count > 0,
                    $"Sink[{i}] invalid metadata: scenario={s.ScenarioId}, endTime={s.MatchEndTime}, stats={s.TerminalHeroStats.Count}");
                for (int k = 0; k < s.MacroSamples.Count; k++)
                {
                    BotMacroDecisionSample ms = s.MacroSamples[k];
                    Assert(ms.scenarioId == filter[i] && !float.IsNaN(ms.features14[0]),
                        $"Invalid MacroSample tag/feature on sink[{i}].");
                }
            }
        }

        private static void Assert(bool cond, string msg)
        {
            if (!cond) throw new Exception("[LaneV060Stage4ARMigrationChecks] " + msg);
        }
    }
}
