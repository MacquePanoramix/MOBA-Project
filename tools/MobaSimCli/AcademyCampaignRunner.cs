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
    internal sealed class RewardScreeningArmResult
    {
        public string armName = string.Empty;
        public RewardFamilyId family;
        public float halfLifeSec;
        public float teamWeight;
        public string rewardTag = string.Empty;
        public double valWrVsStage2C;
        public double valWrVsNoMl;
        public double wilsonLow95;
        public double pairedPValue;
        public double avgGoldDiff;
        public double macroDecChgPct;
        public double tacFlipPct;
        public double compositeScore;
        public string bestModelPath = string.Empty;
    }

    internal sealed class AcademyHeldOutFinalistReport
    {
        public string name = string.Empty;
        public string modelPath = string.Empty;
        public string policyPath = string.Empty;
        public PairedEvalStats vsStage2C;
        public PairedEvalStats vsNoMl;
        public PairedEvalStats vsStage4ACfgB;
        public double mech17Score;
    }

    internal sealed class AcademyCampaignState
    {
        public int campaignSchemaVersion = 4;
        public string createdUtc = string.Empty;
        public double totalElapsedHours;
        public bool block0Done;
        public bool block1Done;
        public bool block2Done;
        public bool block3Done;
        public bool block4Done;

        public string selectedRewardName = "FamilyC_hl1200";
        public RewardFamilyId selectedFamily = RewardFamilyId.FamilyC_PotentialShaping;
        public float selectedHalfLifeSec = 1200f;
        public float selectedTeamWeight = 1.00f;
        public float selectedLearningRate = 0.00055f;
        public float selectedStratBlend = 0.72f;
        public float selectedTacBlend = 0.48f;
        public float selectedAdapterBlend = 0.35f;
        public string basePolicyPath = string.Empty;
        public string curriculumModelPath = string.Empty;
        public string distilledModelPath = string.Empty;
        public string bestMappoModelPath = string.Empty;

        public List<RewardScreeningArmResult> screeningArms = new List<RewardScreeningArmResult>();
        public List<string> mappoSeedModels = new List<string>();
        public List<AcademyHeldOutFinalistReport> finalistReports = new List<AcademyHeldOutFinalistReport>();
    }

    internal struct AcademyCampaignOptions
    {
        public int threads;
        public double maxHours;
        public double diskCapGb;
        public string outDir;
        public string seedPolicyPath;
        public string seedLearnedPath;
        public bool smoke;
    }

    /// <summary>
    /// Stage 4A-R Continual Learning Academy Autonomous Campaign Runner:
    /// isolated artifact root (v060_stage4a_r_academy), resumable across all 5 blocks,
    /// full hyperparameter carry-forward, strict SeedRegistry disjoint splits, paired statistics,
    /// competence curriculum -> knowledge-preserving distillation -> multi-seed V4 MAPPO -> Knowledge Archive.
    /// </summary>
    internal static class AcademyCampaignRunner
    {
        public static bool RunAllAuditsV4(out string fullReport)
        {
            var sb = new StringBuilder();
            bool okSeed = SeedRegistry.VerifyAllBandsDisjoint(out string seedRep);
            sb.AppendLine($"  [1/6] SeedRegistry Disjointness : {seedRep}");

            bool okRew = RewardSystemV4.RunRewardInvariantSelfTests(out string rewRep);
            sb.AppendLine($"  [2/6] RewardSystemV4 Invariants : {rewRep}");

            bool okFd = AcademyV4Trainer.RunFiniteDiffSelfAuditV4(out string fdRep);
            sb.AppendLine($"  [3/6] V4 Finite-Diff Gradients  : {fdRep}");

            bool okFow = AcademyV4Trainer.RunStrictFoWPurityAuditV4(out string fowRep);
            sb.AppendLine($"  [4/6] Strict FoW-v4 Purity      : {fowRep}");

            bool okPatch = PatchAdaptationPlanner.RunPatchPlannerSelfTests(out string patchRep);
            sb.AppendLine($"  [5/6] Patch Adaptation Planner  : {patchRep}");

            bool okV3Fow = RlPolicyTrainer.RunStrictFoWPurityAudit(out string v3FowRep);
            sb.AppendLine($"  [6/6] Legacy FoW-v3 Purity      : {v3FowRep}");

            bool allOk = okSeed && okRew && okFd && okFow && okPatch && okV3Fow;
            sb.AppendLine($"Overall V4 Academy Self-Audit: {(allOk ? "PASS" : "FAIL")}");
            fullReport = sb.ToString();
            return allOk;
        }

        public static List<RewardScreeningArmResult> RunRewardScreening(
            string basePolicyPath,
            string initLearnedPath,
            int threads,
            bool smoke,
            string outDir,
            string stopRootDir = "")
        {
            Directory.CreateDirectory(outDir);
            var arms = new List<(string name, RewardConfigV4 rew, float lr)>
            {
                ("ArmA_CorrectedLegacy", RewardConfigV4.CreateFamilyA(1200f), 0.00055f),
                ("ArmB_TerminalOnly_Undisc", RewardConfigV4.CreateFamilyB(0f), 0.00055f),
                ("ArmC_Potential_20m", RewardConfigV4.CreateFamilyC(1200f), 0.00055f),
                ("ArmD_TeamCurriculum_85_20m", RewardConfigV4.CreateFamilyD(0.85f, 1200f), 0.00055f),
            };
            if (!smoke)
            {
                arms.Add(("ArmC_Potential_5m", RewardConfigV4.CreateFamilyC(300f), 0.00055f));
                arms.Add(("ArmC_Potential_40m", RewardConfigV4.CreateFamilyC(2400f), 0.00055f));
            }

            // Build identical starting v4 checkpoint so every reward arm begins bit-for-bit identical
            string sharedStartPath = Path.Combine(outDir, "shared_screen_init_v4.json");
            if (!File.Exists(sharedStartPath))
            {
                BotLearnedValueModel initM = AcademyV4Trainer.LoadOrMigrateV4Model(
                    initLearnedPath, ModelLoadMode.CompatibleMigration, RewardConfigV4.CreateFamilyC(1200f), 0.72f, 0.48f, 0.35f, 505);
                File.WriteAllText(sharedStartPath, JsonSerializer.Serialize(initM, BotOptimizer.JsonPretty), new UTF8Encoding(false));
            }

            BotPolicyParams bp = !string.IsNullOrEmpty(basePolicyPath) && File.Exists(basePolicyPath)
                ? BotOptimizer.LoadPolicyParams(basePolicyPath)
                : BotPolicyParams.CreateBakedV060();
            BotPolicyConfig baseNoMl = BotPolicyConfig.DefaultV060();
            baseNoMl.parameters = bp.Clone();
            baseNoMl.enableLearnedModel = false;
            baseNoMl.learnedModel = null;

            int iters = smoke ? 1 : 8;
            int rollouts = smoke ? 4 : 32;
            int evalPairs = smoke ? 1 : 8;
            int[] commonSeeds2C = SeedRegistry.BuildDevEvalSeedArray(90, smoke ? 1 : 12);
            int[] commonSeedsNoMl = SeedRegistry.BuildDevEvalSeedArray(91, smoke ? 1 : 8);

            var results = new List<RewardScreeningArmResult>();
            for (int i = 0; i < arms.Count; i++)
            {
                if (AcademyV4Trainer.IsStopRequested(outDir, stopRootDir)) break;
                var arm = arms[i];
                string armDir = Path.Combine(outDir, arm.name);
                AcademyV4TrainResult tr = AcademyV4Trainer.RunMappoTrainingV4(new AcademyV4Options
                {
                    initPolicyPath = basePolicyPath,
                    initLearnedPath = sharedStartPath,
                    loadMode = ModelLoadMode.CompatibleMigration,
                    rewardConfig = arm.rew,
                    iterations = iters,
                    rolloutMatches = rollouts,
                    evalPairs = evalPairs,
                    epochs = smoke ? 2 : 4,
                    threads = threads,
                    rolloutArmOffset = i + 1,
                    devSeedGroup = 10 + i,
                    outDir = armDir,
                    stopRootDir = stopRootDir,
                    learningRate = arm.lr,
                    stratBlendScale = 0.72f,
                    tacBlendScale = 0.48f,
                    adapterBlendScale = 0.35f,
                    tempStart = 0.55f,
                    tempEnd = 0.16f,
                    entropyCoef = 0.018f,
                    diverseModes = true,
                    adaptiveEntropy = true,
                    targetNormEntropyStart = 0.65f,
                    targetNormEntropyEnd = 0.30f,
                    evalEvery = smoke ? 1 : 2,
                    checkpointEvery = 2,
                    stagnationPatience = 3,
                });

                BotPolicyConfig candCfg = BotPolicyConfig.DefaultV060();
                candCfg.parameters = bp.Clone();
                candCfg.learnedModel = BotOptimizer.LoadLearnedModel(tr.bestModelPath);
                candCfg.enableLearnedModel = candCfg.learnedModel != null;

                PairedEvalStats st2C = PairedStatsEvaluator.RunPairedEvaluation(
                    $"{arm.name}_Common2C", BotBrainKind.V060, BotDifficulty.Advanced, candCfg,
                    BotBrainKind.V060, BotDifficulty.Advanced, BotPolicyConfig.DefaultV060(),
                    commonSeeds2C, threads, "V060_Stage2C", 85f, measureFlips: true);

                PairedEvalStats stNoMl = PairedStatsEvaluator.RunPairedEvaluation(
                    $"{arm.name}_CommonNoML", BotBrainKind.V060, BotDifficulty.Advanced, candCfg,
                    BotBrainKind.V060, BotDifficulty.Advanced, baseNoMl,
                    commonSeedsNoMl, threads, "SameBaseNoML", 85f, measureFlips: false);

                double comp = 0.45 * st2C.winRate + 0.45 * stNoMl.winRate + 0.10 * st2C.wilsonLow95 + Math.Clamp(st2C.avgGoldDiff / 50000.0, -0.05, 0.05);
                results.Add(new RewardScreeningArmResult
                {
                    armName = arm.name,
                    family = arm.rew.family,
                    halfLifeSec = arm.rew.halfLifeSeconds,
                    teamWeight = arm.rew.teamRewardWeight,
                    rewardTag = arm.rew.RewardVersionTag,
                    valWrVsStage2C = st2C.winRate,
                    valWrVsNoMl = stNoMl.winRate,
                    wilsonLow95 = st2C.wilsonLow95,
                    pairedPValue = st2C.pairedPValue,
                    avgGoldDiff = st2C.avgGoldDiff,
                    macroDecChgPct = st2C.macroDecChgPct,
                    tacFlipPct = st2C.tacFlipPct,
                    compositeScore = comp,
                    bestModelPath = tr.bestModelPath,
                });
            }

            File.WriteAllText(Path.Combine(outDir, "reward_screening_results.json"),
                JsonSerializer.Serialize(results, BotOptimizer.JsonPretty), new UTF8Encoding(false));
            return results;
        }

        public static int RunAcademyCampaign(AcademyCampaignOptions opts)
        {
            if (string.IsNullOrEmpty(opts.outDir))
            {
                opts.outDir = Path.Combine("prototype", "Artifacts", "v060_stage4a_r_academy");
            }
            Directory.CreateDirectory(opts.outDir);
            string statePath = Path.Combine(opts.outDir, "academy_state.json");
            string progPath = Path.Combine(opts.outDir, "academy_progress.md");
            string sumPath = Path.Combine(opts.outDir, "academy_summary.txt");
            string archivePath = Path.Combine(opts.outDir, "knowledge_archive.json");

            AcademyCampaignState state = File.Exists(statePath)
                ? (JsonSerializer.Deserialize<AcademyCampaignState>(File.ReadAllText(statePath), BotOptimizer.JsonPretty) ?? new AcademyCampaignState())
                : new AcademyCampaignState
                {
                    createdUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"),
                    basePolicyPath = ResolveDefaultPolicyPath(opts.seedPolicyPath),
                };

            var sw = Stopwatch.StartNew();
            double priorHours = state.totalElapsedHours;

            void SaveProgress(string phaseStr, string detail)
            {
                state.totalElapsedHours = priorHours + sw.Elapsed.TotalHours;
                string tmp = statePath + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(state, BotOptimizer.JsonPretty), new UTF8Encoding(false));
                File.Move(tmp, statePath, overwrite: true);
                WriteProgressMd(progPath, state, opts, phaseStr, detail);
            }

            bool StopNow()
            {
                if (LeagueManager.IsStopRequested(opts.outDir))
                {
                    Console.WriteLine("[AcademyCampaign] STOP_REQUESTED detected. Preserving checkpoint cleanly.");
                    return true;
                }
                if (opts.maxHours > 0.0 && sw.Elapsed.TotalHours >= opts.maxHours)
                {
                    Console.WriteLine($"[AcademyCampaign] Max hours ({opts.maxHours:0.0}h) reached. Preserving checkpoint.");
                    return true;
                }
                return false;
            }

            // Ensure Knowledge Archive always registers preserved historical controls
            KnowledgeArchiveManager.LoadOrInitializeArchive(archivePath);

            // BLOCK 0: Self-Audits & Controlled Reward Screening
            if (!state.block0Done && !StopNow())
            {
                if (!RunAllAuditsV4(out string auditRep))
                {
                    Console.Error.WriteLine(auditRep);
                    return 2;
                }
                Console.WriteLine(auditRep);
                File.WriteAllText(Path.Combine(opts.outDir, "block0_audit_report.txt"), auditRep, new UTF8Encoding(false));

                state.screeningArms = RunRewardScreening(
                    state.basePolicyPath, opts.seedLearnedPath, opts.threads, opts.smoke,
                    Path.Combine(opts.outDir, "block0_reward_screening"), opts.outDir);

                if (!StopNow() && state.screeningArms.Count > 0)
                {
                    RewardScreeningArmResult bestArm = state.screeningArms.OrderByDescending(a => a.compositeScore).First();
                    state.selectedRewardName = bestArm.armName;
                    state.selectedFamily = bestArm.family;
                    state.selectedHalfLifeSec = bestArm.halfLifeSec;
                    state.selectedTeamWeight = bestArm.teamWeight;
                    state.block0Done = true;
                }
                SaveProgress("Block 0: Audit & Reward Screening", $"Selected={state.selectedRewardName}");
            }

            if (StopNow()) { SaveProgress("Stopped after Block 0", "Graceful stop."); return 0; }

            // BLOCK 1: Competence-Gated 7-Stage Curriculum Learning
            if (!state.block1Done && !StopNow())
            {
                CurriculumV4Summary curr = ContinualAcademy.RunCompetenceCurriculumV4(
                    state.basePolicyPath,
                    opts.seedLearnedPath,
                    ModelLoadMode.CompatibleMigration,
                    state.selectedHalfLifeSec,
                    trainEncPerScenario: opts.smoke ? 1 : 12,
                    evalEncPerScenario: opts.smoke ? 1 : 4,
                    evalPairs: opts.smoke ? 1 : 4,
                    maxCyclesPerStage: opts.smoke ? 1 : 4,
                    threads: opts.threads,
                    outDir: Path.Combine(opts.outDir, "block1_curriculum_v4"),
                    stopRootDir: opts.outDir,
                    maxHours: opts.maxHours);

                state.curriculumModelPath = curr.finalModelPath;
                if (!curr.stoppedGracefully) state.block1Done = true;
                SaveProgress("Block 1: Competence Curriculum V4", $"Passed={curr.passedStages}/{curr.totalStages} WeightDeltaL2={curr.modelWeightDeltaL2:0.0000}");
            }

            if (StopNow()) { SaveProgress("Stopped after Block 1", "Graceful stop."); return 0; }

            // BLOCK 2: Knowledge-Preserving Teacher Distillation (initializes strictly from curriculumModelPath!)
            if (!state.block2Done && !StopNow())
            {
                RewardConfigV4 distRew = new RewardConfigV4
                {
                    family = state.selectedFamily,
                    halfLifeSeconds = state.selectedHalfLifeSec,
                    gaeLambda = 0.95f,
                    teamRewardWeight = state.selectedTeamWeight,
                    potentialScale = 2.5f,
                    outcomeRewardScale = 4.0f,
                    wCoreStruct = 0.35f, wEconProg = 0.25f, wEpicBlessing = 0.15f, wReadiness = 0.15f, wLanePressure = 0.10f,
                };
                DistillResult dr = AcademyV4Trainer.DistillFromDemonstrationsV4(
                    state.basePolicyPath,
                    state.curriculumModelPath,
                    ModelLoadMode.CompatibleMigration,
                    distRew,
                    matchCount: opts.smoke ? 6 : 160,
                    epochs: opts.smoke ? 3 : 30,
                    threads: opts.threads,
                    seedStart: 5000,
                    outDir: Path.Combine(opts.outDir, "block2_distill_v4"));

                state.distilledModelPath = dr.bestModelPath;
                state.block2Done = true;
                SaveProgress("Block 2: Knowledge-Preserving Distillation", $"ValCE={dr.bestValCe:0.0000} ValAcc={dr.bestValAcc:0.0}% TacMSE={dr.bestValTacMse:0.0000}");
            }

            if (StopNow()) { SaveProgress("Stopped after Block 2", "Graceful stop."); return 0; }

            // BLOCK 3: Multi-Seed V4 MAPPO Training carrying forward ALL selected Block 0 hyperparameters
            if (!state.block3Done && !StopNow())
            {
                int seedCount = opts.smoke ? 1 : 3;
                RewardConfigV4 ppoRew = new RewardConfigV4
                {
                    family = state.selectedFamily,
                    halfLifeSeconds = state.selectedHalfLifeSec,
                    gaeLambda = 0.95f,
                    teamRewardWeight = state.selectedTeamWeight,
                    potentialScale = 2.5f,
                    outcomeRewardScale = 4.0f,
                    wCoreStruct = 0.35f, wEconProg = 0.25f, wEpicBlessing = 0.15f, wReadiness = 0.15f, wLanePressure = 0.10f,
                };

                double bestWrAcrossSeeds = -1.0;
                bool anyStopped = false;
                for (int si = state.mappoSeedModels.Count; si < seedCount; si++)
                {
                    if (StopNow()) { anyStopped = true; break; }
                    string seedDir = Path.Combine(opts.outDir, $"block3_mappo_v4_seed{si}");
                    AcademyV4TrainResult tr = AcademyV4Trainer.RunMappoTrainingV4(new AcademyV4Options
                    {
                        initPolicyPath = state.basePolicyPath,
                        initLearnedPath = state.distilledModelPath,
                        loadMode = ModelLoadMode.CompatibleMigration,
                        rewardConfig = ppoRew,
                        iterations = opts.smoke ? 1 : 40,
                        rolloutMatches = opts.smoke ? 4 : 48,
                        evalPairs = opts.smoke ? 1 : 12,
                        deepEvalEvery = opts.smoke ? 0 : 10,
                        deepEvalPairs = opts.smoke ? 1 : 25,
                        epochs = opts.smoke ? 2 : 4,
                        threads = opts.threads,
                        rolloutArmOffset = 20 + si * 5,
                        devSeedGroup = 30 + si,
                        outDir = seedDir,
                        stopRootDir = opts.outDir,
                        learningRate = state.selectedLearningRate,
                        stratBlendScale = state.selectedStratBlend,
                        tacBlendScale = state.selectedTacBlend,
                        adapterBlendScale = state.selectedAdapterBlend,
                        tempStart = 0.55f,
                        tempEnd = 0.14f,
                        entropyCoef = 0.018f,
                        diverseModes = true,
                        adaptiveEntropy = true,
                        targetNormEntropyStart = 0.65f,
                        targetNormEntropyEnd = 0.30f,
                        evalEvery = opts.smoke ? 1 : 4,
                        checkpointEvery = 5,
                        stagnationPatience = 3,
                        maxHours = opts.maxHours,
                    });

                    if (tr.stoppedGracefully) { anyStopped = true; break; }
                    state.mappoSeedModels.Add(tr.bestModelPath);
                    if (tr.bestValWinRate > bestWrAcrossSeeds || string.IsNullOrEmpty(state.bestMappoModelPath))
                    {
                        bestWrAcrossSeeds = tr.bestValWinRate;
                        state.bestMappoModelPath = tr.bestModelPath;
                    }
                    SaveProgress($"Block 3: MAPPO V4 Seed {si + 1}/{seedCount}", $"BestValWR={tr.bestValWinRate * 100.0:0.0}%");
                }
                if (!anyStopped && state.mappoSeedModels.Count >= seedCount) state.block3Done = true;
                SaveProgress("Block 3: Multi-Seed MAPPO V4", $"SeedsDone={state.mappoSeedModels.Count}/{seedCount}");
            }

            if (StopNow()) { SaveProgress("Stopped after Block 3", "Graceful stop."); return 0; }

            // BLOCK 4: Held-Out Paired Evaluation & Knowledge Archive Registration
            if (!state.block4Done && !StopNow())
            {
                BotPolicyParams bp = !string.IsNullOrEmpty(state.basePolicyPath) && File.Exists(state.basePolicyPath)
                    ? BotOptimizer.LoadPolicyParams(state.basePolicyPath)
                    : BotPolicyParams.CreateBakedV060();
                BotPolicyConfig noMlCfg = BotPolicyConfig.DefaultV060();
                noMlCfg.parameters = bp.Clone();
                noMlCfg.enableLearnedModel = false;

                BotPolicyConfig candCfg = BotPolicyConfig.DefaultV060();
                candCfg.parameters = bp.Clone();
                candCfg.learnedModel = BotOptimizer.LoadLearnedModel(state.bestMappoModelPath);
                candCfg.enableLearnedModel = candCfg.learnedModel != null;

                int[] heldSeeds = SeedRegistry.BuildHeldOutSeedArray(0, opts.smoke ? 1 : 30);
                PairedEvalStats vs2C = PairedStatsEvaluator.RunPairedEvaluation(
                    "AcademyV4_HeldOut_vs_Stage2C", BotBrainKind.V060, BotDifficulty.Advanced, candCfg,
                    BotBrainKind.V060, BotDifficulty.Advanced, BotPolicyConfig.DefaultV060(),
                    heldSeeds, opts.threads, "V060_Stage2C", 85f, measureFlips: true, trackAnomalies: !opts.smoke);

                PairedEvalStats vsNoMl = PairedStatsEvaluator.RunPairedEvaluation(
                    "AcademyV4_HeldOut_vs_NoML", BotBrainKind.V060, BotDifficulty.Advanced, candCfg,
                    BotBrainKind.V060, BotDifficulty.Advanced, noMlCfg,
                    heldSeeds, opts.threads, "SameBaseNoML", 85f, measureFlips: false);

                PairedEvalStats vsCfgB = null;
                string cfgBModel = Path.Combine("prototype", "Artifacts", "v060_stage4a_campaign", "phase3_ppo_b_cmaes_base", "best_ppo_model.json");
                string cfgBPol = Path.Combine("prototype", "Artifacts", "v060_stage4a_campaign", "phase1_league_cmaes", "best_league_params.json");
                if (File.Exists(cfgBModel))
                {
                    BotPolicyConfig cfgB = BotOptimizer.BuildPolicyConfig(File.Exists(cfgBPol) ? cfgBPol : string.Empty, cfgBModel);
                    vsCfgB = PairedStatsEvaluator.RunPairedEvaluation(
                        "AcademyV4_HeldOut_vs_Stage4ACfgB", BotBrainKind.V060, BotDifficulty.Advanced, candCfg,
                        BotBrainKind.V060, BotDifficulty.Advanced, cfgB,
                        heldSeeds, opts.threads, "Stage4A_ConfigB_v3", 85f, measureFlips: false);
                }

                MechanicalBenchmarkReport mechRep = LaneMechanicalBenchmarks.RunAllScenarios(
                    opts.smoke ? 1 : 3, SeedRegistry.GetHeldOutSeed(5, 0),
                    BotBrainKind.V060, BotDifficulty.Expert, opts.threads, candCfg, opts.smoke ? new[] { 0, 3, 11 } : null);

                var fin = new AcademyHeldOutFinalistReport
                {
                    name = $"AcademyV4_{state.selectedRewardName}",
                    modelPath = state.bestMappoModelPath,
                    policyPath = state.basePolicyPath,
                    vsStage2C = vs2C,
                    vsNoMl = vsNoMl,
                    vsStage4ACfgB = vsCfgB,
                    mech17Score = mechRep != null ? mechRep.overallCompositeScore : 0.0,
                };
                state.finalistReports.Clear();
                state.finalistReports.Add(fin);

                AiSchemaManifest liveSchema = AiSchemaManifest.CreateDefault();
                KnowledgeArchiveManager.RegisterEntry(archivePath, new ArchiveAgentRecord
                {
                    id = fin.name,
                    parentId = state.distilledModelPath,
                    schemaVersion = BotLearnedValueModel.V4SchemaVersion,
                    rewardVersion = new RewardConfigV4 { family = state.selectedFamily, halfLifeSeconds = state.selectedHalfLifeSec, teamRewardWeight = state.selectedTeamWeight }.RewardVersionTag,
                    gameplayRulesHash = liveSchema.gameplayRulesHash,
                    itemCatalogHash = liveSchema.itemCatalogHash,
                    pairedWrVsStage2C = vs2C.winRate,
                    pairedWrVsNoMl = vsNoMl.winRate,
                    wilsonLow95 = vs2C.wilsonLow95,
                    mech17Score = fin.mech17Score,
                    isHistoricalControl = false,
                    modelPath = state.bestMappoModelPath,
                    policyPath = state.basePolicyPath,
                    createdUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"),
                });

                state.block4Done = true;
                SaveProgress("Block 4: Held-Out Paired Eval & Archive",
                    $"vs2C={vs2C.winRate * 100.0:0.0}% (CI [{vs2C.wilsonLow95 * 100.0:0.0}..{vs2C.wilsonHigh95 * 100.0:0.0}] p={vs2C.pairedPValue:0.000}) vsNoML={vsNoMl.winRate * 100.0:0.0}%");
            }

            WriteFinalSummary(sumPath, state);
            Console.WriteLine(File.ReadAllText(sumPath));
            return 0;
        }

        private static string ResolveDefaultPolicyPath(string overridePath)
        {
            if (!string.IsNullOrEmpty(overridePath) && File.Exists(overridePath)) return overridePath;
            string p = Path.Combine("prototype", "Artifacts", "v060_stage4a_campaign", "phase1_league_cmaes", "best_league_params.json");
            return File.Exists(p) ? p : string.Empty;
        }

        private static void WriteProgressMd(string path, AcademyCampaignState s, AcademyCampaignOptions opts, string phase, string detail)
        {
            var sb = new StringBuilder();
            sb.AppendLine("# Stage 4A-R Continual Learning Academy Progress");
            sb.AppendLine();
            sb.AppendLine($"- **Mode**: {(opts.smoke ? "Smoke" : "Full")} | **Threads**: {opts.threads} | **Elapsed**: {s.totalElapsedHours:0.00}h");
            sb.AppendLine($"- **Current Phase**: {phase}");
            sb.AppendLine($"- **Detail**: {detail}");
            sb.AppendLine($"- **Selected Config**: `{s.selectedRewardName}` (`family={s.selectedFamily}`, `halfLife={s.selectedHalfLifeSec}s`, `tw={s.selectedTeamWeight:0.00}`)");
            sb.AppendLine();
            sb.AppendLine($"- Block 0 (Audits + Reward Screen): {(s.block0Done ? "DONE" : "PENDING")}");
            sb.AppendLine($"- Block 1 (Competence Curriculum V4): {(s.block1Done ? "DONE" : "PENDING")}");
            sb.AppendLine($"- Block 2 (Knowledge-Preserving Distill): {(s.block2Done ? "DONE" : "PENDING")}");
            sb.AppendLine($"- Block 3 (Multi-Seed MAPPO V4): {(s.block3Done ? "DONE" : "PENDING")}");
            sb.AppendLine($"- Block 4 (Held-Out Paired Eval + Archive): {(s.block4Done ? "DONE" : "PENDING")}");
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }

        private static void WriteFinalSummary(string path, AcademyCampaignState s)
        {
            var sb = new StringBuilder();
            sb.AppendLine("=== Stage 4A-R Continual Learning Academy Summary ===");
            sb.AppendLine($"Selected Config: {s.selectedRewardName} (family={s.selectedFamily}, halfLife={s.selectedHalfLifeSec}s, tw={s.selectedTeamWeight:0.00}, lr={s.selectedLearningRate})");
            foreach (RewardScreeningArmResult a in s.screeningArms)
            {
                sb.AppendLine($"  Screen {a.armName,-28} | vs2C={a.valWrVsStage2C * 100.0,5:0.0}% vsNoML={a.valWrVsNoMl * 100.0,5:0.0}% Low95={a.wilsonLow95 * 100.0,4:0.0}% p={a.pairedPValue:0.000} Gold={a.avgGoldDiff:+0;-0;0} MacChg={a.macroDecChgPct,4:0.0}% TacFlip={a.tacFlipPct,4:0.0}%");
            }
            foreach (AcademyHeldOutFinalistReport f in s.finalistReports)
            {
                sb.AppendLine($"Finalist {f.name}:");
                if (f.vsStage2C != null)
                {
                    sb.AppendLine($"  HeldOut vs V060_Stage2C : {f.vsStage2C.wins}W-{f.vsStage2C.losses}L ({f.vsStage2C.winRate * 100.0:0.0}% | Blue={f.vsStage2C.blueWinRate * 100.0:0.0}% Red={f.vsStage2C.redWinRate * 100.0:0.0}% | CI=[{f.vsStage2C.wilsonLow95 * 100.0:0.0}..{f.vsStage2C.wilsonHigh95 * 100.0:0.0}] | p={f.vsStage2C.pairedPValue:0.000} | 2-0={f.vsStage2C.sweeps20} 1-1={f.vsStage2C.splits11} 0-2={f.vsStage2C.swept02})");
                }
                if (f.vsNoMl != null)
                {
                    sb.AppendLine($"  HeldOut vs SameBaseNoML : {f.vsNoMl.wins}W-{f.vsNoMl.losses}L ({f.vsNoMl.winRate * 100.0:0.0}% | p={f.vsNoMl.pairedPValue:0.000} | Gold={f.vsNoMl.avgGoldDiff:+0;-0;0})");
                }
                if (f.vsStage4ACfgB != null)
                {
                    sb.AppendLine($"  HeldOut vs Stage4A_CfgB : {f.vsStage4ACfgB.wins}W-{f.vsStage4ACfgB.losses}L ({f.vsStage4ACfgB.winRate * 100.0:0.0}% | p={f.vsStage4ACfgB.pairedPValue:0.000})");
                }
                sb.AppendLine($"  Mech Score={f.mech17Score:0.00} | Model={f.modelPath}");
            }
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }
    }
}
