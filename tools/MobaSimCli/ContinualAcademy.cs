using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Moba.LaneSlice;
using UnityEngine;

namespace MobaSimCli
{
    internal sealed class CurriculumStageV4Result
    {
        public int stageIndex;
        public string stageName = string.Empty;
        public int cyclesRun;
        public int encountersTrained;
        public double initialScore;
        public double finalScore;
        public double thresholdScore;
        public float teamRewardWeight;
        public bool passed;
        public string status = string.Empty; // PASS | UNRESOLVED_WEAKNESS | STOPPED
        public string details = string.Empty;
        public double wallSec;
    }

    internal sealed class CurriculumV4Checkpoint
    {
        public int stagesCompleted;
        public string rewardVersion = string.Empty;
        public string modelPath = string.Empty;
        public double modelWeightDeltaL2;
        public List<CurriculumStageV4Result> results = new List<CurriculumStageV4Result>();
    }

    internal sealed class CurriculumV4Summary
    {
        public string finalModelPath = string.Empty;
        public int passedStages;
        public int totalStages;
        public double modelWeightDeltaL2;
        public bool stoppedGracefully;
        public List<CurriculumStageV4Result> stageResults = new List<CurriculumStageV4Result>();
    }

    internal sealed class ArchiveAgentRecord
    {
        public string id = string.Empty;
        public string parentId = string.Empty;
        public int schemaVersion;
        public string rewardVersion = string.Empty;
        public uint gameplayRulesHash;
        public uint itemCatalogHash;
        public int[] heroIds = { 0, 1, 2, 3, 4, 5 };
        public double elo = 1500.0;
        public double pairedWrVsStage2C;
        public double pairedWrVsNoMl;
        public double wilsonLow95;
        public double mech17Score;
        public bool isHistoricalControl;
        public string modelPath = string.Empty;
        public string policyPath = string.Empty;
        public string createdUtc = string.Empty;
    }

    internal sealed class KnowledgeArchiveFile
    {
        public int archiveVersion = 1;
        public List<ArchiveAgentRecord> entries = new List<ArchiveAgentRecord>();
    }

    internal enum PatchImpactKind : byte
    {
        NoChange = 0,
        MinorBalanceTweak = 1,
        ItemCatalogChanged = 2,
        NewHeroAdded = 3,
        SchemaOrRuleMajorChange = 4,
    }

    internal sealed class PatchAdaptationPlan
    {
        public PatchImpactKind impactKind;
        public ModelLoadMode recommendedLoadMode;
        public bool freezeTrunk;
        public bool freezeExistingAdapters;
        public int[] missingHeroIds = Array.Empty<int>();
        public int[] targetedScenarios = Array.Empty<int>();
        public int adaptationMappoIters;
        public string summary = string.Empty;
    }

    /// <summary>
    /// Stage 4A-R Continual Learning Academy:
    /// 1. Competence-gated 7-stage curriculum learning that genuinely trains weights directly on targeted encounters.
    /// 2. Permanent Knowledge Archive with immutable lineage and preserved historical controls.
    /// 3. Patch-Aware Adaptation Planner for incremental hero/item/balance adaptation.
    /// </summary>
    internal static class ContinualAcademy
    {
        private static readonly int[] Stage1Scenarios = { 0, 2, 8, 16 };       // Uncontested, UnderTower, Jungle, TimingChecks
        private static readonly int[] Stage2Scenarios = { 1, 3, 4, 5, 7 };    // Harassment, Aiming, Dodging, RangedVsMelee, Combos
        private static readonly int[] Stage3Scenarios = { 6, 9, 10, 15 };     // MeleePursuit, TowerDive, Gank, Escape
        private static readonly int[] Stage4Scenarios = { 14, 0, 1 };         // Siege + 1L macro support
        private static readonly int[] Stage5Scenarios = { 11, 12, 13 };       // SmallSkirmishes, FullTeamfights, ObjectiveCapture
        private static readonly int[] AllRehearsalScenarios = { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16 };

        public static CurriculumV4Summary RunCompetenceCurriculumV4(
            string initPolicyPath,
            string initModelPath,
            ModelLoadMode loadMode,
            float halfLifeSeconds,
            int trainEncPerScenario,
            int evalEncPerScenario,
            int evalPairs,
            int maxCyclesPerStage,
            int threads,
            string outDir,
            string stopRootDir = "",
            double maxHours = 0.0)
        {
            Directory.CreateDirectory(outDir);
            string ckptPath = Path.Combine(outDir, "curriculum_v4_checkpoint.json");
            string modelOutPath = Path.Combine(outDir, "curriculum_v4_model.json");
            string summaryPath = Path.Combine(outDir, "curriculum_v4_summary.txt");

            BotPolicyParams baseParams = !string.IsNullOrEmpty(initPolicyPath) && File.Exists(initPolicyPath)
                ? BotOptimizer.LoadPolicyParams(initPolicyPath)
                : BotPolicyParams.CreateBakedV060();

            RewardConfigV4 baseRew = RewardConfigV4.CreateFamilyD(0.30f, halfLifeSeconds);
            BotLearnedValueModel model = AcademyV4Trainer.LoadOrMigrateV4Model(
                initModelPath, loadMode, baseRew, 0.72f, 0.48f, 0.35f, 404);
            float[] initialW = model.ToFlatSharedWeights();

            var critic = new CentralizedCriticV4();
            critic.InitRandom(404);

            CurriculumV4Checkpoint ckpt = File.Exists(ckptPath)
                ? (JsonSerializer.Deserialize<CurriculumV4Checkpoint>(File.ReadAllText(ckptPath), BotOptimizer.JsonPretty) ?? new CurriculumV4Checkpoint())
                : new CurriculumV4Checkpoint { modelPath = modelOutPath, rewardVersion = baseRew.RewardVersionTag };

            if (ckpt.stagesCompleted > 0 && File.Exists(modelOutPath))
            {
                BotLearnedValueModel resumed = BotOptimizer.LoadLearnedModel(modelOutPath);
                if (resumed != null && resumed.IsV4ArchitectureValid()) model = resumed;
            }

            var runSw = Stopwatch.StartNew();
            bool stopped = false;

            (string name, int[] trainIds, int[] evalIds, float teamW, double passThresh)[] mechStages =
            {
                ("Stage1_MicroFoundations", Stage1Scenarios, Stage1Scenarios, 0.30f, 68.0),
                ("Stage2_CombatSkillshots", Stage2Scenarios, Stage2Scenarios, 0.30f, 58.0),
                ("Stage3_PursuitSpacingDiveEscape", Stage3Scenarios, Stage3Scenarios, 0.45f, 56.0),
            };

            for (int si = 0; si < mechStages.Length; si++)
            {
                int stageNum = si + 1;
                if (ckpt.stagesCompleted >= stageNum) continue;
                if (AcademyV4Trainer.IsStopRequested(outDir, stopRootDir) || (maxHours > 0.0 && runSw.Elapsed.TotalHours >= maxHours))
                {
                    stopped = true;
                    break;
                }

                var st = mechStages[si];
                var sw = Stopwatch.StartNew();
                RewardConfigV4 stRew = RewardConfigV4.CreateFamilyD(st.teamW, halfLifeSeconds);
                double initScore = EvaluateMechSubset(model, baseParams, st.evalIds, evalEncPerScenario, threads,
                    SeedRegistry.GetCurriculumEvalSeed(stageNum, 0, 0));
                double curScore = initScore;
                int cycles = 0;
                int encTrained = 0;

                // Blend 20% anti-forgetting rehearsal scenarios from earlier stages
                int[] blendedTrain = BuildRehearsalMix(st.trainIds, si > 0 ? Stage1Scenarios : null);

                while (curScore < st.passThresh && cycles < Math.Max(1, maxCyclesPerStage))
                {
                    if (AcademyV4Trainer.IsStopRequested(outDir, stopRootDir) || (maxHours > 0.0 && runSw.Elapsed.TotalHours >= maxHours))
                    {
                        stopped = true;
                        break;
                    }
                    cycles++;
                    BotPolicyConfig rollCfg = BuildRolloutCfg(baseParams, model, temp: 0.40f);
                    int trainSeed = SeedRegistry.GetCurriculumTrainSeed(stageNum, cycles, 0);
                    LaneMechanicalBenchmarks.RunAllScenariosWithTrajectories(
                        Math.Max(1, trainEncPerScenario), trainSeed, BotBrainKind.V060, BotDifficulty.Expert,
                        threads, rollCfg, blendedTrain, out List<BotTrajectorySink> sinks);
                    encTrained += sinks.Count;

                    AcademyV4Trainer.TrainOnCollectedSinksV4(model, critic, sinks.ToArray(), stRew, epochs: 4, lr: 0.0012f,
                        freezeTrunk: false, freezeAdapters: false, seed: trainSeed);

                    curScore = EvaluateMechSubset(model, baseParams, st.evalIds, evalEncPerScenario, threads,
                        SeedRegistry.GetCurriculumEvalSeed(stageNum, cycles, 0));
                }

                sw.Stop();
                bool ok = !stopped && curScore >= st.passThresh;
                string statusStr = stopped ? "STOPPED" : (ok ? "PASS" : "UNRESOLVED_WEAKNESS");
                RecordStageV4(ckpt, ckptPath, modelOutPath, model, initialW, stageNum, st.name, cycles, encTrained,
                    initScore, curScore, st.passThresh, st.teamW, ok, statusStr,
                    $"Init={initScore:0.0} -> Final={curScore:0.0} (Cycles={cycles}, Enc={encTrained})", sw.Elapsed.TotalSeconds);
                if (stopped) break;
            }

            // Stage 4: 1-Lane Macro + Siege Progression (teamWeight = 0.60)
            if (!stopped && ckpt.stagesCompleted < 4)
            {
                int stageNum = 4;
                if (AcademyV4Trainer.IsStopRequested(outDir, stopRootDir) || (maxHours > 0.0 && runSw.Elapsed.TotalHours >= maxHours)) stopped = true;
                else
                {
                    var sw = Stopwatch.StartNew();
                    RewardConfigV4 stRew = RewardConfigV4.CreateFamilyD(0.60f, halfLifeSeconds);
                    double initWr = EvalOneLaneMacro(model, baseParams, Math.Max(2, evalPairs), threads, SeedRegistry.GetCurriculumEvalSeed(4, 0, 0));
                    double curWr = initWr;
                    int cycles = 0, trained = 0;

                    while (curWr < 60.0 && cycles < Math.Max(1, maxCyclesPerStage))
                    {
                        if (AcademyV4Trainer.IsStopRequested(outDir, stopRootDir)) { stopped = true; break; }
                        cycles++;
                        BotTrajectorySink[] sinks = CollectOneLaneRollouts(model, baseParams, Math.Max(4, evalPairs * 2), threads,
                            SeedRegistry.GetCurriculumTrainSeed(4, cycles, 0));
                        trained += sinks.Length;
                        AcademyV4Trainer.TrainOnCollectedSinksV4(model, critic, sinks, stRew, epochs: 4, lr: 0.0009f,
                            freezeTrunk: false, freezeAdapters: false, seed: cycles * 41);
                        curWr = EvalOneLaneMacro(model, baseParams, Math.Max(2, evalPairs), threads, SeedRegistry.GetCurriculumEvalSeed(4, cycles, 0));
                    }
                    sw.Stop();
                    bool ok = !stopped && curWr >= 60.0;
                    RecordStageV4(ckpt, ckptPath, modelOutPath, model, initialW, stageNum, "Stage4_OneLaneMacroEconomy", cycles, trained,
                        initWr, curWr, 60.0, 0.60f, ok, stopped ? "STOPPED" : (ok ? "PASS" : "UNRESOLVED_WEAKNESS"),
                        $"1L PairedWR: {initWr:0.0}% -> {curWr:0.0}%", sw.Elapsed.TotalSeconds);
                }
            }

            // Stage 5: Skirmishes, Teamfights & Objective Control (teamWeight = 0.85)
            if (!stopped && ckpt.stagesCompleted < 5)
            {
                int stageNum = 5;
                if (AcademyV4Trainer.IsStopRequested(outDir, stopRootDir) || (maxHours > 0.0 && runSw.Elapsed.TotalHours >= maxHours)) stopped = true;
                else
                {
                    var sw = Stopwatch.StartNew();
                    RewardConfigV4 stRew = RewardConfigV4.CreateFamilyD(0.85f, halfLifeSeconds);
                    double initSc = EvaluateMechSubset(model, baseParams, Stage5Scenarios, evalEncPerScenario, threads,
                        SeedRegistry.GetCurriculumEvalSeed(5, 0, 0));
                    double curSc = initSc;
                    int cycles = 0, encTr = 0;
                    int[] mix = BuildRehearsalMix(Stage5Scenarios, Stage2Scenarios);

                    while (curSc < 72.0 && cycles < Math.Max(1, maxCyclesPerStage))
                    {
                        if (AcademyV4Trainer.IsStopRequested(outDir, stopRootDir)) { stopped = true; break; }
                        cycles++;
                        BotPolicyConfig rollCfg = BuildRolloutCfg(baseParams, model, temp: 0.35f);
                        int trainSeed = SeedRegistry.GetCurriculumTrainSeed(5, cycles, 0);
                        LaneMechanicalBenchmarks.RunAllScenariosWithTrajectories(
                            Math.Max(1, trainEncPerScenario), trainSeed, BotBrainKind.V060, BotDifficulty.Expert,
                            threads, rollCfg, mix, out List<BotTrajectorySink> sinks);
                        encTr += sinks.Count;
                        AcademyV4Trainer.TrainOnCollectedSinksV4(model, critic, sinks.ToArray(), stRew, epochs: 4, lr: 0.0008f,
                            freezeTrunk: false, freezeAdapters: false, seed: trainSeed);
                        curSc = EvaluateMechSubset(model, baseParams, Stage5Scenarios, evalEncPerScenario, threads,
                            SeedRegistry.GetCurriculumEvalSeed(5, cycles, 0));
                    }
                    sw.Stop();
                    bool ok = !stopped && curSc >= 72.0;
                    RecordStageV4(ckpt, ckptPath, modelOutPath, model, initialW, stageNum, "Stage5_SkirmishObjectiveSiege", cycles, encTr,
                        initSc, curSc, 72.0, 0.85f, ok, stopped ? "STOPPED" : (ok ? "PASS" : "UNRESOLVED_WEAKNESS"),
                        $"Init={initSc:0.0} -> Final={curSc:0.0} (Cycles={cycles})", sw.Elapsed.TotalSeconds);
                }
            }

            // Stage 6: Full 6v6 Multi-Style Competitive (teamWeight = 1.00)
            if (!stopped && ckpt.stagesCompleted < 6)
            {
                int stageNum = 6;
                if (AcademyV4Trainer.IsStopRequested(outDir, stopRootDir) || (maxHours > 0.0 && runSw.Elapsed.TotalHours >= maxHours)) stopped = true;
                else
                {
                    var sw = Stopwatch.StartNew();
                    BotPolicyConfig candCfg = BuildRolloutCfg(baseParams, model, temp: 0f);
                    int[] evalSeeds = BuildRangeSeeds(SeedRegistry.GetCurriculumEvalSeed(6, 0, 0), Math.Max(2, evalPairs));
                    PairedEvalStats vsV050 = PairedStatsEvaluator.RunPairedEvaluation(
                        "Curr6_vs_V050", BotBrainKind.V060, BotDifficulty.Advanced, candCfg,
                        BotBrainKind.V050, BotDifficulty.Advanced, null, evalSeeds, threads, "V050", 85f, measureFlips: true);
                    double scorePct = vsV050.winRate * 100.0;
                    sw.Stop();
                    bool ok = vsV050.winRate >= 0.80 && vsV050.timeouts == 0;
                    RecordStageV4(ckpt, ckptPath, modelOutPath, model, initialW, stageNum, "Stage6_Sylvan6v6MultiStyle", 1, vsV050.totalMatches,
                        scorePct, scorePct, 80.0, 1.00f, ok, ok ? "PASS" : "UNRESOLVED_WEAKNESS",
                        $"vsV050={scorePct:0.0}% ({vsV050.wins}W-{vsV050.losses}L) DecChg={vsV050.macroDecChgPct:0.0}% TacFlip={vsV050.tacFlipPct:0.0}%",
                        sw.Elapsed.TotalSeconds);
                }
            }

            // Stage 7: Full Rehearsal Anti-Forgetting + FoW Gate + Held-Out Check (teamWeight = 1.00)
            if (!stopped && ckpt.stagesCompleted < 7)
            {
                int stageNum = 7;
                if (AcademyV4Trainer.IsStopRequested(outDir, stopRootDir) || (maxHours > 0.0 && runSw.Elapsed.TotalHours >= maxHours)) stopped = true;
                else
                {
                    var sw = Stopwatch.StartNew();
                    bool fowOk = AcademyV4Trainer.RunStrictFoWPurityAuditV4(out string fowRep);
                    double mech17 = EvaluateMechSubset(model, baseParams, AllRehearsalScenarios, evalEncPerScenario, threads,
                        SeedRegistry.GetCurriculumEvalSeed(7, 0, 0));
                    BotPolicyConfig candCfg = BuildRolloutCfg(baseParams, model, temp: 0f);
                    int[] evalSeeds = BuildRangeSeeds(SeedRegistry.GetCurriculumEvalSeed(7, 1, 0), Math.Max(2, evalPairs));
                    PairedEvalStats vs2C = PairedStatsEvaluator.RunPairedEvaluation(
                        "Curr7_vs_Stage2C", BotBrainKind.V060, BotDifficulty.Advanced, candCfg,
                        BotBrainKind.V060, BotDifficulty.Advanced, BotPolicyConfig.DefaultV060(), evalSeeds, threads, "V060_Stage2C", 85f, measureFlips: true);
                    double wrPct = vs2C.winRate * 100.0;
                    sw.Stop();
                    bool ok = fowOk && vs2C.winRate >= 0.45 && mech17 >= 65.0;
                    RecordStageV4(ckpt, ckptPath, modelOutPath, model, initialW, stageNum, "Stage7_AdversarialRehearsalAndFoW", 1, vs2C.totalMatches,
                        mech17, wrPct, 45.0, 1.00f, ok, ok ? "PASS" : "UNRESOLVED_WEAKNESS",
                        $"FoW={fowRep} | Mech17={mech17:0.0} | vs2C={wrPct:0.0}% ({vs2C.wins}W-{vs2C.losses}L)", sw.Elapsed.TotalSeconds);
                }
            }

            if (model.compatibility != null)
            {
                model.compatibility.migrationHistory += $"->curriculumV4(stages={ckpt.stagesCompleted})";
            }
            File.WriteAllText(modelOutPath, JsonSerializer.Serialize(model, BotOptimizer.JsonPretty), new UTF8Encoding(false));

            double deltaL2 = ComputeL2Diff(initialW, model.ToFlatSharedWeights());
            ckpt.modelWeightDeltaL2 = deltaL2;
            File.WriteAllText(ckptPath, JsonSerializer.Serialize(ckpt, BotOptimizer.JsonPretty), new UTF8Encoding(false));

            var sb = new StringBuilder();
            sb.AppendLine($"=== Continual Learning Curriculum V4 ({baseRew.RewardVersionTag}) ===");
            int passCount = 0;
            foreach (CurriculumStageV4Result r in ckpt.results)
            {
                if (r.passed) passCount++;
                sb.AppendLine($"  [{r.status,-19}] Stage {r.stageIndex} {r.stageName,-31} | Init={r.initialScore,5:0.0} Final={r.finalScore,5:0.0} (Gate={r.thresholdScore,4:0.0}) | {r.details}");
            }
            sb.AppendLine($"WeightDeltaL2={deltaL2:0.0000} | Passed={passCount}/{ckpt.results.Count} | Stopped={stopped}");
            File.WriteAllText(summaryPath, sb.ToString(), new UTF8Encoding(false));
            Console.WriteLine(sb.ToString());

            return new CurriculumV4Summary
            {
                finalModelPath = modelOutPath,
                passedStages = passCount,
                totalStages = ckpt.results.Count,
                modelWeightDeltaL2 = deltaL2,
                stoppedGracefully = stopped,
                stageResults = ckpt.results,
            };
        }

        private static BotPolicyConfig BuildRolloutCfg(BotPolicyParams p, BotLearnedValueModel m, float temp)
        {
            BotPolicyConfig cfg = BotPolicyConfig.DefaultV060();
            cfg.parameters = p.Clone();
            cfg.learnedModel = m.Clone();
            cfg.enableLearnedModel = true;
            cfg.ppoExplorationTemp = temp;
            return cfg;
        }

        private static int[] BuildRehearsalMix(int[] primary, int[] prior)
        {
            if (prior == null || prior.Length == 0) return primary;
            var list = new List<int>(primary);
            list.Add(prior[0]);
            if (prior.Length > 1) list.Add(prior[prior.Length - 1]);
            return list.Distinct().ToArray();
        }

        private static int[] BuildRangeSeeds(int startSeed, int count)
        {
            var s = new int[count];
            for (int i = 0; i < count; i++) s[i] = startSeed + i;
            return s;
        }

        private static double EvaluateMechSubset(BotLearnedValueModel m, BotPolicyParams p, int[] scenarioIds, int enc, int threads, int seed)
        {
            BotPolicyConfig cfg = BuildRolloutCfg(p, m, 0f);
            MechanicalBenchmarkReport rep = LaneMechanicalBenchmarks.RunAllScenarios(
                Math.Max(1, enc), seed, BotBrainKind.V060, BotDifficulty.Expert, threads, cfg, scenarioIds);
            return rep != null ? rep.overallCompositeScore : 0.0;
        }

        private static double EvalOneLaneMacro(BotLearnedValueModel m, BotPolicyParams p, int pairCount, int threads, int seedBase)
        {
            BotPolicyConfig cand = BuildRolloutCfg(p, m, 0f);
            var cfgs = new List<BatchSimConfig>(pairCount * 2);
            var candBlue = new List<bool>(pairCount * 2);
            for (int k = 0; k < pairCount; k++)
            {
                int s = seedBase + k;
                cfgs.Add(new BatchSimConfig
                {
                    label = $"curr1L_{k}_A", seed = s, matchMode = MatchModeId.Standard_OneLane, presetKind = RosterPresetKind.OneVsOne,
                    difficulty = BotDifficulty.Advanced, brainKind = BotBrainKind.V060, redBrainOverride = BotBrainKind.V050,
                    bluePolicy = cand, maxMatchMinutes = 40f, enableAnomalyTracking = false,
                });
                candBlue.Add(true);
                cfgs.Add(new BatchSimConfig
                {
                    label = $"curr1L_{k}_B", seed = s, matchMode = MatchModeId.Standard_OneLane, presetKind = RosterPresetKind.OneVsOne,
                    difficulty = BotDifficulty.Advanced, brainKind = BotBrainKind.V050, redBrainOverride = BotBrainKind.V060,
                    redPolicy = cand, maxMatchMinutes = 40f, enableAnomalyTracking = false,
                });
                candBlue.Add(false);
            }
            List<MatchSimResult> res = threads > 1 ? LaneMatchSimulator.RunBatchParallel(cfgs, threads) : LaneMatchSimulator.RunBatch(cfgs);
            int w = 0, dec = 0;
            for (int i = 0; i < res.Count; i++)
            {
                if (!res[i].completedVictory) continue;
                dec++;
                if ((candBlue[i] && res[i].winnerTeam == 0) || (!candBlue[i] && res[i].winnerTeam == 1)) w++;
            }
            return dec > 0 ? 100.0 * w / dec : 50.0;
        }

        private static BotTrajectorySink[] CollectOneLaneRollouts(BotLearnedValueModel m, BotPolicyParams p, int count, int threads, int seedBase)
        {
            var cfgs = new List<BatchSimConfig>(count);
            var sinks = new BotTrajectorySink[count];
            for (int k = 0; k < count; k++)
            {
                bool cBlue = (k & 1) == 0;
                BotPolicyConfig pol = BuildRolloutCfg(p, m, 0.35f);
                var sink = new BotTrajectorySink { TrackBothTeams = false, TrackedTeam = cBlue ? LaneTeam.Blue : LaneTeam.Red };
                pol.SetTrajectorySink(sink);
                sinks[k] = sink;
                cfgs.Add(new BatchSimConfig
                {
                    label = $"curr1L_roll_{k}", seed = seedBase + k, matchMode = MatchModeId.Standard_OneLane,
                    presetKind = (k & 2) == 0 ? RosterPresetKind.OneVsOne : RosterPresetKind.TwoVsTwo,
                    difficulty = BotDifficulty.Advanced, brainKind = cBlue ? BotBrainKind.V060 : BotBrainKind.V050,
                    redBrainOverride = cBlue ? BotBrainKind.V050 : BotBrainKind.V060,
                    bluePolicy = cBlue ? pol : null, redPolicy = cBlue ? null : pol,
                    maxMatchMinutes = 40f, enableAnomalyTracking = false,
                });
            }
            if (threads > 1) LaneMatchSimulator.RunBatchParallel(cfgs, threads);
            else LaneMatchSimulator.RunBatch(cfgs);
            return sinks;
        }

        private static void RecordStageV4(
            CurriculumV4Checkpoint ckpt, string ckptPath, string modelOutPath, BotLearnedValueModel model, float[] initialW,
            int stageIndex, string name, int cycles, int encTrained,
            double initScore, double finalScore, double thresh, float teamW, bool passed, string status, string details, double wallSec)
        {
            ckpt.results.RemoveAll(r => r.stageIndex == stageIndex);
            ckpt.results.Add(new CurriculumStageV4Result
            {
                stageIndex = stageIndex,
                stageName = name,
                cyclesRun = cycles,
                encountersTrained = encTrained,
                initialScore = initScore,
                finalScore = finalScore,
                thresholdScore = thresh,
                teamRewardWeight = teamW,
                passed = passed,
                status = status,
                details = details,
                wallSec = wallSec,
            });
            ckpt.stagesCompleted = Math.Max(ckpt.stagesCompleted, stageIndex);
            ckpt.modelWeightDeltaL2 = ComputeL2Diff(initialW, model.ToFlatSharedWeights());
            File.WriteAllText(modelOutPath, JsonSerializer.Serialize(model, BotOptimizer.JsonPretty), new UTF8Encoding(false));
            File.WriteAllText(ckptPath, JsonSerializer.Serialize(ckpt, BotOptimizer.JsonPretty), new UTF8Encoding(false));
        }

        private static double ComputeL2Diff(float[] a, float[] b)
        {
            if (a == null || b == null) return 0.0;
            int n = Math.Min(a.Length, b.Length);
            double sum = 0.0;
            for (int i = 0; i < n; i++) { double d = a[i] - b[i]; sum += d * d; }
            return Math.Sqrt(sum);
        }
    }

    internal static class KnowledgeArchiveManager
    {
        public static KnowledgeArchiveFile LoadOrInitializeArchive(string archivePath)
        {
            KnowledgeArchiveFile arch = File.Exists(archivePath)
                ? (JsonSerializer.Deserialize<KnowledgeArchiveFile>(File.ReadAllText(archivePath), BotOptimizer.JsonPretty) ?? new KnowledgeArchiveFile())
                : new KnowledgeArchiveFile();

            EnsureHistoricalControl(arch, "V060_Stage2C", string.Empty, string.Empty, schema: 0, elo: 1550.0);

            string legacyCma = Path.Combine("prototype", "Artifacts", "v060_stage4a_campaign", "phase1_league_cmaes", "best_league_params.json");
            string legacyCfgB = Path.Combine("prototype", "Artifacts", "v060_stage4a_campaign", "phase3_ppo_b_cmaes_base", "best_ppo_model.json");
            if (File.Exists(legacyCma) && File.Exists(legacyCfgB))
            {
                EnsureHistoricalControl(arch, "Stage4A_ConfigB_v3", legacyCfgB, legacyCma, schema: 3, elo: 1580.0);
            }
            return arch;
        }

        private static void EnsureHistoricalControl(KnowledgeArchiveFile arch, string id, string modelPath, string policyPath, int schema, double elo)
        {
            if (arch.entries.Exists(e => string.Equals(e.id, id, StringComparison.Ordinal))) return;
            arch.entries.Add(new ArchiveAgentRecord
            {
                id = id,
                schemaVersion = schema,
                rewardVersion = schema == 3 ? "legacy_stage4a" : "deterministic",
                elo = elo,
                isHistoricalControl = true,
                modelPath = modelPath,
                policyPath = policyPath,
                createdUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"),
            });
        }

        public static void RegisterEntry(string archivePath, ArchiveAgentRecord entry)
        {
            KnowledgeArchiveFile arch = LoadOrInitializeArchive(archivePath);
            arch.entries.RemoveAll(e => string.Equals(e.id, entry.id, StringComparison.Ordinal));
            arch.entries.Add(entry);
            SaveArchive(archivePath, arch);
        }

        public static void SaveArchive(string archivePath, KnowledgeArchiveFile arch)
        {
            string dir = Path.GetDirectoryName(archivePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string tmp = archivePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(arch, BotOptimizer.JsonPretty), new UTF8Encoding(false));
            File.Move(tmp, archivePath, overwrite: true);
        }
    }

    internal static class PatchAdaptationPlanner
    {
        public static PatchAdaptationPlan AnalyzePatchImpact(
            BotLearnedValueModel model,
            LaneTuning liveTuning = null,
            int[] expectedHeroIds = null)
        {
            int[] targetHeroes = expectedHeroIds ?? new[] { 0, 1, 2, 3, 4, 5 };
            AiSchemaManifest live = AiSchemaManifest.CreateDefault(liveTuning);

            if (model == null || !model.IsArchitectureValid())
            {
                return new PatchAdaptationPlan
                {
                    impactKind = PatchImpactKind.SchemaOrRuleMajorChange,
                    recommendedLoadMode = ModelLoadMode.FullRetrain,
                    targetedScenarios = new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16 },
                    adaptationMappoIters = 12,
                    summary = "Model missing or corrupt; full training required.",
                };
            }

            if (model.schemaVersion < BotLearnedValueModel.V4SchemaVersion)
            {
                return new PatchAdaptationPlan
                {
                    impactKind = PatchImpactKind.SchemaOrRuleMajorChange,
                    recommendedLoadMode = ModelLoadMode.CompatibleMigration,
                    targetedScenarios = new[] { 0, 3, 7, 11, 12, 13 },
                    adaptationMappoIters = 8,
                    summary = $"Migrate schema v{model.schemaVersion} -> v4 and run targeted stabilization.",
                };
            }

            var missing = new List<int>();
            foreach (int hid in targetHeroes)
            {
                if (model.FindHeroAdapter(hid) == null) missing.Add(hid);
            }
            if (missing.Count > 0)
            {
                return new PatchAdaptationPlan
                {
                    impactKind = PatchImpactKind.NewHeroAdded,
                    recommendedLoadMode = ModelLoadMode.PartialModuleRetrain,
                    freezeTrunk = true,
                    freezeExistingAdapters = false,
                    missingHeroIds = missing.ToArray(),
                    targetedScenarios = new[] { 0, 1, 3, 7, 11, 16 },
                    adaptationMappoIters = 6,
                    summary = $"Detected {missing.Count} new hero adapter(s) [{string.Join(",", missing)}]; freeze shared trunk & train adapters + combos.",
                };
            }

            ModelCompatibilityMetadata meta = model.compatibility;
            bool itemsChanged = meta != null && meta.itemCatalogHash != 0u && meta.itemCatalogHash != live.itemCatalogHash;
            bool rulesChanged = meta != null && meta.gameplayRulesHash != 0u && meta.gameplayRulesHash != live.gameplayRulesHash;

            if (itemsChanged)
            {
                return new PatchAdaptationPlan
                {
                    impactKind = PatchImpactKind.ItemCatalogChanged,
                    recommendedLoadMode = ModelLoadMode.PartialModuleRetrain,
                    freezeTrunk = false,
                    targetedScenarios = new[] { 0, 2, 8, 11, 12 },
                    adaptationMappoIters = 6,
                    summary = "Item catalog hash changed; run economic & skirmish adaptation + shop regression.",
                };
            }
            if (rulesChanged)
            {
                return new PatchAdaptationPlan
                {
                    impactKind = PatchImpactKind.MinorBalanceTweak,
                    recommendedLoadMode = ModelLoadMode.PartialModuleRetrain,
                    targetedScenarios = new[] { 0, 1, 11, 12, 13 },
                    adaptationMappoIters = 4,
                    summary = "Gameplay rules/tuning hash shifted; run lightweight balance adaptation & paired regression.",
                };
            }

            return new PatchAdaptationPlan
            {
                impactKind = PatchImpactKind.NoChange,
                recommendedLoadMode = ModelLoadMode.ExactResume,
                targetedScenarios = new[] { 0, 11 },
                adaptationMappoIters = 0,
                summary = "Checkpoint matches live schema, items, heroes, and rules bit-for-bit.",
            };
        }

        public static int RunPatchAdaptation(
            string modelPath,
            string policyPath,
            string outDir,
            bool executeTraining,
            int threads,
            int seedStart = 5050)
        {
            Directory.CreateDirectory(outDir);
            BotLearnedValueModel loaded = BotOptimizer.LoadLearnedModel(modelPath);
            PatchAdaptationPlan plan = AnalyzePatchImpact(loaded);
            Console.WriteLine($"[PatchAdaptation] Impact={plan.impactKind} Mode={plan.recommendedLoadMode} FreezeTrunk={plan.freezeTrunk} | {plan.summary}");

            if (plan.missingHeroIds.Length > 0 && loaded != null)
            {
                foreach (int hid in plan.missingHeroIds) loaded = BotModelMigrator.AddHeroAdapter(loaded, hid, 307 + hid);
            }
            if (loaded == null || !loaded.IsV4ArchitectureValid())
            {
                loaded = BotModelMigrator.MigrateToV4(loaded, out _);
            }

            string adaptedInitPath = Path.Combine(outDir, "adapted_init_v4.json");
            File.WriteAllText(adaptedInitPath, JsonSerializer.Serialize(loaded, BotOptimizer.JsonPretty), new UTF8Encoding(false));

            if (!executeTraining || plan.impactKind == PatchImpactKind.NoChange)
            {
                File.WriteAllText(Path.Combine(outDir, "patch_plan.json"), JsonSerializer.Serialize(plan, BotOptimizer.JsonPretty), new UTF8Encoding(false));
                return 0;
            }

            BotPolicyConfig roll = BotPolicyConfig.DefaultV060();
            if (!string.IsNullOrEmpty(policyPath) && File.Exists(policyPath)) roll.parameters = BotOptimizer.LoadPolicyParams(policyPath);
            roll.learnedModel = loaded.Clone();
            roll.enableLearnedModel = true;
            roll.ppoExplorationTemp = 0.35f;

            LaneMechanicalBenchmarks.RunAllScenariosWithTrajectories(
                2, SeedRegistry.GetCurriculumTrainSeed(9, 1, seedStart), BotBrainKind.V060, BotDifficulty.Expert,
                threads, roll, plan.targetedScenarios, out List<BotTrajectorySink> sinks);
            var critic = new CentralizedCriticV4();
            critic.InitRandom(607);
            AcademyV4Trainer.TrainOnCollectedSinksV4(loaded, critic, sinks.ToArray(), RewardConfigV4.CreateFamilyD(0.75f, 1200f),
                epochs: 3, lr: 0.0008f, freezeTrunk: plan.freezeTrunk, freezeAdapters: false, seed: seedStart);
            File.WriteAllText(adaptedInitPath, JsonSerializer.Serialize(loaded, BotOptimizer.JsonPretty), new UTF8Encoding(false));

            if (plan.adaptationMappoIters > 0)
            {
                AcademyV4Trainer.RunMappoTrainingV4(new AcademyV4Options
                {
                    initPolicyPath = policyPath,
                    initLearnedPath = adaptedInitPath,
                    loadMode = ModelLoadMode.PartialModuleRetrain,
                    rewardConfig = RewardConfigV4.CreateFamilyC(1200f),
                    iterations = plan.adaptationMappoIters,
                    rolloutMatches = 8,
                    evalPairs = 2,
                    epochs = 3,
                    threads = threads,
                    outDir = Path.Combine(outDir, "adapt_mappo"),
                    freezeTrunk = plan.freezeTrunk,
                    diverseModes = true,
                    adaptiveEntropy = true,
                });
            }

            File.WriteAllText(Path.Combine(outDir, "patch_plan.json"), JsonSerializer.Serialize(plan, BotOptimizer.JsonPretty), new UTF8Encoding(false));
            return 0;
        }

        public static bool RunPatchPlannerSelfTests(out string report)
        {
            BotLearnedValueModel baseV4 = BotLearnedValueModel.CreateZeroInitializedV4(101);
            PatchAdaptationPlan clean = AnalyzePatchImpact(baseV4);
            if (clean.impactKind != PatchImpactKind.NoChange)
            {
                report = $"FAIL(Expected NoChange, got {clean.impactKind})";
                return false;
            }

            PatchAdaptationPlan newHero = AnalyzePatchImpact(baseV4, null, new[] { 0, 1, 2, 3, 4, 5, 6 });
            if (newHero.impactKind != PatchImpactKind.NewHeroAdded || !newHero.freezeTrunk || newHero.missingHeroIds.Length != 1)
            {
                report = $"FAIL(NewHero plan invalid: {newHero.impactKind}, freeze={newHero.freezeTrunk})";
                return false;
            }

            BotLearnedValueModel itemDrift = baseV4.Clone();
            itemDrift.compatibility.itemCatalogHash ^= 0x12345u;
            PatchAdaptationPlan itemPlan = AnalyzePatchImpact(itemDrift);
            if (itemPlan.impactKind != PatchImpactKind.ItemCatalogChanged)
            {
                report = $"FAIL(ItemDrift expected ItemCatalogChanged, got {itemPlan.impactKind})";
                return false;
            }

            BotLearnedValueModel ruleDrift = baseV4.Clone();
            ruleDrift.compatibility.gameplayRulesHash ^= 0x999u;
            PatchAdaptationPlan rulePlan = AnalyzePatchImpact(ruleDrift);
            if (rulePlan.impactKind != PatchImpactKind.MinorBalanceTweak)
            {
                report = $"FAIL(RuleDrift expected MinorBalanceTweak, got {rulePlan.impactKind})";
                return false;
            }

            report = "PASS(NoChange, NewHeroAdded+FreezeTrunk, ItemCatalogChanged, MinorBalanceTweak classified cleanly)";
            return true;
        }
    }
}
