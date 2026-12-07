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
    internal sealed class GrandExperimentArmResult
    {
        public string name = string.Empty;
        public string policyPath = string.Empty;
        public int seedsCompleted;
        public double meanValWrVsStage2C;
        public double ablationWrVsStage2C;
        public double ablationWrVsNoMl;
        public double ablationNoMlVsStage2C;
        public double decisionChangePct;
        public int candHardCriticals;
        public double candAnomPerMatchHour;
        public string bestLearnedPath = string.Empty;
    }

    internal sealed class GrandCurriculumAreaState
    {
        public int areaIndex;
        public string areaName = string.Empty;
        public int targetEncounters;
        public int completedEncounters;
        public double latestScore;
        public double baselineScore;
        public int cyclesRun;
    }

    internal sealed class GrandFinalistReport
    {
        public string name = string.Empty;
        public string policyPath = string.Empty;
        public string learnedPath = string.Empty;
        public ArenaEvalStats vsStage2C;
        public ArenaEvalStats vsNoMl;
        public ArenaEvalStats noMlVsStage2C;
        public double decisionChangePct;
        public double mech17Score;
    }

    internal sealed class GrandCampaignState
    {
        public int campaignSchemaVersion = 1;
        public string createdUtc = string.Empty;
        public string simCommitHint = string.Empty;
        public double totalElapsedHours;
        public bool phase0Done;
        public bool phaseADone;
        public bool phaseBDone;
        public bool phaseDDone;
        public int phaseDBlockCompleted; // 0..6 (blocks 1-50, 51-100, 101-250, 251-500, 501-750, 751-1000)
        public bool phaseCDone;
        public bool phaseEDone;
        public bool phaseFDone;

        public string selectedConfigName = "ConfigB_CMAES_v3";
        public string selectedBasePolicyPath = string.Empty;
        public string curriculumModelPath = string.Empty;
        public string distilledModelPath = string.Empty;
        public string grandPpoModelPath = string.Empty;
        public string grandCmaPolicyPath = string.Empty;
        public string activeChampionName = "V060_Stage2C";

        public List<GrandExperimentArmResult> phase0Arms = new List<GrandExperimentArmResult>();
        public List<GrandCurriculumAreaState> curriculumAreas = new List<GrandCurriculumAreaState>();
        public List<GrandFinalistReport> finalists = new List<GrandFinalistReport>();
    }

    internal struct GrandCampaignOptions
    {
        public int threads;
        public int seedStart;
        public double maxHours;
        public double diskCapGb;
        public string outDir;
        public string seedPolicyPath;
        public string seedLearnedPath;
        public bool smoke;
    }

    /// <summary>
    /// Stage 4A Grand-Scale Autonomous Competitive AI Campaign Orchestrator.
    /// Executes resumable, disk-bounded, self-audited computational blocks across:
    /// Block 0 (Self-Audit + Controlled Multi-Seed Config Ablations),
    /// Block A (100,000 Targeted Curriculum Encounters w/ Experience Training),
    /// Block B (1,000 Complete Teacher Matches + 100 Distill Epochs),
    /// Block D (1,000 MAPPO/PPO Iterations = 64,000 Rollouts in 6 Resumable Blocks),
    /// Block C (200 League CMA-ES Generations x 32 Pop = 51,200 Matches),
    /// Block E (>=16 Active Agent Round-Robin Grand League = 6,000 Matches),
    /// Block F (>=1,000 Reserved-Seed Final Independent Evaluation Matches/Finalist).
    /// </summary>
    internal static class GrandCampaignRunner
    {
        private static readonly string[] PreservedIntermediatePaths =
        {
            Path.Combine("prototype", "Artifacts", "v060_stage4a_campaign", "phase1_league_cmaes", "best_league_params.json"),
            Path.Combine("prototype", "Artifacts", "v060_stage4a_campaign", "phase3_ppo_b_cmaes_base", "best_ppo_model.json"),
        };

        public static int RunGrandCampaign(GrandCampaignOptions opts)
        {
            Directory.CreateDirectory(opts.outDir);
            string statePath = Path.Combine(opts.outDir, "grand_state.json");
            string progPath = Path.Combine(opts.outDir, "grand_progress.md");
            string summaryPath = Path.Combine(opts.outDir, "grand_summary.txt");

            GrandCampaignState state = LoadOrInitState(statePath, opts);
            var runSw = Stopwatch.StartNew();
            double startTotalHours = state.totalElapsedHours;

            void SyncProgress(string phaseStr, string detailStr)
            {
                state.totalElapsedHours = startTotalHours + runSw.Elapsed.TotalHours;
                SaveStateAtomic(statePath, state);
                WriteProgressMarkdown(progPath, state, opts, phaseStr, detailStr);
            }

            bool BudgetExceeded()
            {
                if (LeagueManager.IsStopRequested(opts.outDir))
                {
                    Console.WriteLine("[GrandCampaign] Graceful STOP_REQUESTED sentinel detected. Checkpoint saved cleanly.");
                    return true;
                }
                if (opts.maxHours > 0.0 && runSw.Elapsed.TotalHours >= opts.maxHours)
                {
                    Console.WriteLine($"[GrandCampaign] Reached max-hours budget ({opts.maxHours:F1}h). Stopping cleanly with full checkpoint.");
                    return true;
                }
                double usedGb = EstimateDirSizeGb(opts.outDir);
                if (opts.diskCapGb > 0.0 && usedGb > opts.diskCapGb)
                {
                    Console.WriteLine($"[GrandCampaign] Disk usage {usedGb:F2} GB exceeded cap {opts.diskCapGb:F1} GB. Pausing safely.");
                    return true;
                }
                return false;
            }

            // Always verify FoW & RL mathematical correctness before consuming compute
            if (!RlPolicyTrainer.RunRlSelfAudit(out string auditReport))
            {
                Console.Error.WriteLine("[GrandCampaign] ABORTED — RL self-audit failed:\n" + auditReport);
                SyncProgress("ABORTED (RL Self-Audit Failed)", auditReport);
                return 1;
            }
            Console.WriteLine(auditReport);

            // =========================================================================
            // BLOCK 0: Controlled Multi-Seed Config & Architecture Validation
            // =========================================================================
            if (!state.phase0Done && !BudgetExceeded())
            {
                string b0Dir = Path.Combine(opts.outDir, "block0_prescaling_experiments");
                Directory.CreateDirectory(b0Dir);
                SyncProgress("Block 0: Pre-Scaling Controlled Experiments", "Comparing ConfigA_v3, ConfigB_CMAES_v3, ConfigB_HighExplore_v3");

                int numSeeds = opts.smoke ? 1 : 3;
                int expIters = opts.smoke ? 1 : 20;
                int expRollouts = opts.smoke ? 2 : 64;
                int expEval = opts.smoke ? 0 : 12;
                int ablationMatches = opts.smoke ? 2 : 100;

                string leagueSeed = File.Exists(opts.seedPolicyPath) ? opts.seedPolicyPath
                    : (File.Exists(PreservedIntermediatePaths[0]) ? PreservedIntermediatePaths[0] : string.Empty);

                var arms = new[]
                {
                    (name: "ConfigA_Stage2C_v3", pol: string.Empty, lr: 0.00075f, blend: 0.55f, tacBlend: 0.42f, ent: 0.015f, seedOff: 0),
                    (name: "ConfigB_CMAES_v3", pol: leagueSeed, lr: 0.00055f, blend: 0.72f, tacBlend: 0.48f, ent: 0.018f, seedOff: 10000),
                    (name: "ConfigB_HighExplore_v3", pol: leagueSeed, lr: 0.00045f, blend: 0.85f, tacBlend: 0.52f, ent: 0.024f, seedOff: 20000),
                };

                state.phase0Arms.Clear();
                double bestSelectionScore = -999.0;

                var armsToRun = opts.smoke ? new[] { arms[1] } : arms;
                foreach (var arm in armsToRun)
                {
                    if (BudgetExceeded()) break;
                    string armDir = Path.Combine(b0Dir, arm.name);
                    Directory.CreateDirectory(armDir);
                    double sumValWr = 0.0;
                    string bestArmLearned = string.Empty;
                    double bestSeedWr = -1.0;

                    for (int s = 0; s < numSeeds; s++)
                    {
                        if (BudgetExceeded()) break;
                        string seedDir = Path.Combine(armDir, $"seed_{s}");
                        PpoTrainResult res = RlPolicyTrainer.RunTrainPpoWithResult(new PpoTrainOptions
                        {
                            initPolicyPath = arm.pol,
                            initLearnedPath = File.Exists(opts.seedLearnedPath) ? opts.seedLearnedPath : string.Empty,
                            iterations = expIters,
                            rolloutMatches = expRollouts,
                            evalMatches = expEval,
                            epochs = 6,
                            threads = opts.threads,
                            seedStart = opts.seedStart + arm.seedOff + s * 2000,
                            outDir = seedDir,
                            learningRate = arm.lr,
                            stratBlendScale = arm.blend,
                            tacBlendScale = arm.tacBlend,
                            tempStart = 0.28f,
                            tempEnd = 0.20f,
                            entropyCoef = arm.ent,
                            diverseModes = true,
                            adaptiveEntropy = true,
                            targetNormEntropyStart = 0.44f,
                            targetNormEntropyEnd = 0.26f,
                            evalEvery = opts.smoke ? 1 : 5,
                            checkpointEvery = opts.smoke ? 1 : 10,
                            stagnationPatience = 4,
                            maxHours = opts.maxHours,
                        });
                        sumValWr += res.bestValWinRate;
                        if (res.bestValWinRate > bestSeedWr && File.Exists(res.bestModelPath))
                        {
                            bestSeedWr = res.bestValWinRate;
                            bestArmLearned = res.bestModelPath;
                        }
                    }

                    if (!BudgetExceeded() && File.Exists(bestArmLearned))
                    {
                        string ablDir = Path.Combine(armDir, $"ablation_{ablationMatches}");
                        BotPolicyConfig withMl = BotOptimizer.BuildPolicyConfig(arm.pol, bestArmLearned);
                        withMl.label = arm.name;
                        BotPolicyConfig noMl = BotOptimizer.BuildPolicyConfig(arm.pol, string.Empty);
                        noMl.label = arm.name + "_NoML";
                        BotOptimizer.RunControlledAblationEval(arm.name, withMl, noMl, BotPolicyConfig.DefaultV060(),
                            ablationMatches, opts.threads, opts.seedStart + 40000 + arm.seedOff, ablDir);

                        string ablJsonPath = Path.Combine(ablDir, "ablation_report.json");
                        double wr2c = 0.5, wrNoMl = 0.5, wrNoMlVs2C = 0.5, decChg = 0.0, anomH = 0.0;
                        int hardCrit = 0;
                        if (File.Exists(ablJsonPath))
                        {
                            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(ablJsonPath));
                            JsonElement r = doc.RootElement;
                            decChg = r.GetProperty("decisionChangePct").GetDouble();
                            wrNoMl = r.GetProperty("mlVsNoMl").GetProperty("winRate").GetDouble();
                            wr2c = r.GetProperty("mlVsStage2C").GetProperty("winRate").GetDouble();
                            wrNoMlVs2C = r.GetProperty("noMlVsStage2C").GetProperty("winRate").GetDouble();
                            hardCrit = r.GetProperty("mlVsStage2C").GetProperty("candHardCriticals").GetInt32();
                            anomH = r.GetProperty("mlVsStage2C").GetProperty("candAnomPerMatchHour").GetDouble();
                        }

                        var armEntry = new GrandExperimentArmResult
                        {
                            name = arm.name,
                            policyPath = arm.pol,
                            seedsCompleted = numSeeds,
                            meanValWrVsStage2C = sumValWr / Math.Max(1, numSeeds),
                            ablationWrVsStage2C = wr2c,
                            ablationWrVsNoMl = wrNoMl,
                            ablationNoMlVsStage2C = wrNoMlVs2C,
                            decisionChangePct = decChg,
                            candHardCriticals = hardCrit,
                            candAnomPerMatchHour = anomH,
                            bestLearnedPath = bestArmLearned,
                        };
                        state.phase0Arms.Add(armEntry);

                        double selScore = 0.55 * wr2c + 0.45 * wrNoMl - 0.15 * hardCrit;
                        if (selScore > bestSelectionScore)
                        {
                            bestSelectionScore = selScore;
                            state.selectedConfigName = arm.name;
                            state.selectedBasePolicyPath = arm.pol;
                        }
                    }
                }

                if (!BudgetExceeded())
                {
                    state.phase0Done = true;
                    SyncProgress("Block 0 Complete", $"Selected primary RL config: {state.selectedConfigName}");
                }
            }

            // =========================================================================
            // BLOCK A: 100,000 Targeted Curriculum Encounters (7 Stages + Experience Training)
            // =========================================================================
            if (!state.phaseADone && !BudgetExceeded())
            {
                string blockADir = Path.Combine(opts.outDir, "blockA_curriculum_100k");
                Directory.CreateDirectory(blockADir);
                string currModelPath = Path.Combine(blockADir, "curriculum_learned_model.json");
                string currCsv = Path.Combine(blockADir, "curriculum_progress.csv");
                if (!File.Exists(currCsv))
                {
                    File.WriteAllText(currCsv, "area_idx,area_name,completed_encounters,target_encounters,score,baseline_score,wall_sec\n", new UTF8Encoding(false));
                }

                BotLearnedValueModel currModel = File.Exists(currModelPath)
                    ? (BotOptimizer.LoadLearnedModel(currModelPath) ?? BotLearnedValueModel.CreateZeroInitialized(611))
                    : BotLearnedValueModel.CreateZeroInitialized(611);
                currModel.stratBlendScale = 0.72f;
                currModel.tacBlendScale = 0.48f;

                var areas = new[]
                {
                    (idx: 1, name: "A1_MovementFarmingExecution", target: opts.smoke ? 4 : 15000, scen: new[] { 1, 3 }),
                    (idx: 2, name: "A2_HeroMechanicsAbilityMastery", target: opts.smoke ? 4 : 20000, scen: new[] { 4, 8, 9, 17 }),
                    (idx: 3, name: "A3_CombatPursuitSpacingDodgeEscape", target: opts.smoke ? 5 : 25000, scen: new[] { 2, 5, 6, 7, 10, 16 }),
                    (idx: 4, name: "A4_LaningJungleEconomicProgression", target: opts.smoke ? 2 : 15000, scen: new[] { 1, 2, 9 }),
                    (idx: 5, name: "A5_SkirmishesCoopTeamfighting", target: opts.smoke ? 2 : 15000, scen: new[] { 11, 12, 13 }),
                    (idx: 6, name: "A6_FullMatchStrategicObjective", target: opts.smoke ? 2 : 5000, scen: new[] { 14, 15 }),
                    (idx: 7, name: "A7_AdversarialRandomizedGeneralization", target: opts.smoke ? 2 : 5000, scen: new[] { 5, 7, 11, 13, 15, 16 }),
                };

                if (state.curriculumAreas.Count == 0)
                {
                    foreach (var a in areas)
                    {
                        state.curriculumAreas.Add(new GrandCurriculumAreaState
                        {
                            areaIndex = a.idx,
                            areaName = a.name,
                            targetEncounters = a.target,
                        });
                    }
                }

                BotPolicyConfig currCfg = BotOptimizer.BuildPolicyConfig(state.selectedBasePolicyPath, string.Empty);
                currCfg.learnedModel = currModel;
                currCfg.enableLearnedModel = true;
                currCfg.ppoExplorationTemp = 0.22f;

                int encChunk = opts.smoke ? 1 : 400; // per-scenario count * scenarios in subset
                for (int ai = 0; ai < areas.Length; ai++)
                {
                    if (BudgetExceeded()) break;
                    GrandCurriculumAreaState areaState = state.curriculumAreas[ai];
                    var areaDef = areas[ai];

                    while (areaState.completedEncounters < areaState.targetEncounters)
                    {
                        if (BudgetExceeded()) break;
                        SyncProgress($"Block A: Curriculum Stage {areaDef.idx}/7 ({areaDef.name})",
                            $"{areaState.completedEncounters}/{areaState.targetEncounters} encounters");

                        int perScen = opts.smoke
                            ? 1
                            : Math.Max(8, Math.Min(encChunk, (areaState.targetEncounters - areaState.completedEncounters + areaDef.scen.Length - 1) / areaDef.scen.Length));
                        int stepEncounters = perScen * areaDef.scen.Length;

                        var sw = Stopwatch.StartNew();
                        MechanicalBenchmarkReport mr = LaneMechanicalBenchmarks.RunAllScenarios(
                            perScen, opts.seedStart + 100000 + areaDef.idx * 5000 + areaState.cyclesRun * 131,
                            BotBrainKind.V060, BotDifficulty.Expert, opts.threads, currCfg, areaDef.scen);

                        // Also collect active experience trajectories from fast OneLane/TwoLane encounters in this area & fine-tune!
                        int trainMatchesPerCycle = opts.smoke ? 1 : 4;
                        var expSched = new List<(BotPolicyConfig, BotBrainKind, BotPolicyConfig, MatchModeId, RosterPresetKind, int, bool)>(trainMatchesPerCycle);
                        for (int k = 0; k < trainMatchesPerCycle; k++)
                        {
                            bool oneLane = (areaDef.idx <= 4);
                            expSched.Add((currCfg, BotBrainKind.V060, BotPolicyConfig.CreateSpecialistTeacher((BotSpecialistKind)((areaDef.idx + k) % 6 + 1)),
                                oneLane ? MatchModeId.Standard_OneLane : MatchModeId.Standard_TwoLane,
                                oneLane ? RosterPresetKind.TwoVsTwo : RosterPresetKind.FourVsFour,
                                opts.seedStart + 120000 + areaDef.idx * 1000 + areaState.cyclesRun * 20 + k, (k & 1) == 0));
                        }
                        RlPolicyTrainer.TrajectoryDataset cycleDs = RlPolicyTrainer.CollectMatchTrajectoriesParallel(
                            expSched, Math.Min(opts.threads, trainMatchesPerCycle), 0.99f, 0.95f, null);
                        RlPolicyTrainer.FineTuneFromDataset(currModel, cycleDs, 4, 0.0008f, (uint)(opts.seedStart + areaState.cyclesRun));

                        sw.Stop();
                        areaState.completedEncounters = Math.Min(areaState.targetEncounters, areaState.completedEncounters + stepEncounters);
                        areaState.cyclesRun++;
                        areaState.latestScore = mr.overallCompositeScore;
                        File.WriteAllText(currModelPath, JsonSerializer.Serialize(currModel, BotOptimizer.JsonPretty), new UTF8Encoding(false));
                        File.AppendAllText(currCsv,
                            $"{areaDef.idx},{areaDef.name},{areaState.completedEncounters},{areaState.targetEncounters},{areaState.latestScore:0.00},{areaState.baselineScore:0.00},{sw.Elapsed.TotalSeconds:0.0}\n",
                            new UTF8Encoding(false));
                        SaveStateAtomic(statePath, state);
                    }
                }

                if (state.curriculumAreas.All(a => a.completedEncounters >= a.targetEncounters) && !BudgetExceeded())
                {
                    state.curriculumModelPath = currModelPath;
                    state.phaseADone = true;
                    SyncProgress("Block A Complete (100k Curriculum)", $"Model saved -> {currModelPath}");
                }
            }

            // =========================================================================
            // BLOCK B: 1,000 Specialist Teacher Matches + 100 Distillation Epochs
            // =========================================================================
            if (!state.phaseBDone && !BudgetExceeded())
            {
                string blockBDir = Path.Combine(opts.outDir, "blockB_distill_1000");
                int dMatches = opts.smoke ? 2 : 1000;
                int dEpochs = opts.smoke ? 2 : 100;
                SyncProgress("Block B: Teacher Distillation", $"matches={dMatches} epochs={dEpochs} (85/15 match partition)");

                DistillResult dr = RlPolicyTrainer.RunDistillPolicyWithResult(
                    dMatches, dEpochs, opts.threads, opts.seedStart + 200000, blockBDir, state.selectedBasePolicyPath);
                state.distilledModelPath = File.Exists(dr.bestModelPath) ? dr.bestModelPath : state.curriculumModelPath;
                state.phaseBDone = true;
                SyncProgress("Block B Complete", $"BestValCE={dr.bestValCe:0.0000} ValAcc={dr.bestValAcc:F1}% Epoch={dr.bestEpoch}/{dEpochs}");
            }

            // =========================================================================
            // BLOCK D: 1,000 Grand MAPPO/PPO Iterations in 6 Resumable Blocks (64,000 Rollouts)
            // =========================================================================
            if (!state.phaseDDone && !BudgetExceeded())
            {
                string blockDDir = Path.Combine(opts.outDir, "blockD_grand_ppo");
                int[] blockTargets = opts.smoke ? new[] { 1, 2 } : new[] { 50, 100, 250, 500, 750, 1000 };
                int rolloutsPerIter = opts.smoke ? 2 : 64;
                string initLearned = File.Exists(state.distilledModelPath) ? state.distilledModelPath : state.curriculumModelPath;

                for (int bi = state.phaseDBlockCompleted; bi < blockTargets.Length; bi++)
                {
                    if (BudgetExceeded()) break;
                    int targetIter = blockTargets[bi];
                    SyncProgress($"Block D ({bi + 1}/{blockTargets.Length}): Grand MAPPO/PPO",
                        $"targetIter={targetIter}/{blockTargets[blockTargets.Length - 1]} rollouts/iter={rolloutsPerIter}");

                    PpoTrainResult ppoRes = RlPolicyTrainer.RunTrainPpoWithResult(new PpoTrainOptions
                    {
                        initPolicyPath = state.selectedBasePolicyPath,
                        initLearnedPath = initLearned,
                        iterations = targetIter,
                        rolloutMatches = rolloutsPerIter,
                        evalMatches = opts.smoke ? 0 : 20,
                        deepEvalEvery = opts.smoke ? 0 : 50,
                        deepEvalMatches = opts.smoke ? 0 : 100,
                        evalEvery = opts.smoke ? 1 : 10,
                        checkpointEvery = opts.smoke ? 1 : 10,
                        epochs = 6,
                        threads = opts.threads,
                        seedStart = opts.seedStart + 300000,
                        outDir = blockDDir,
                        learningRate = 0.00050f,
                        stratBlendScale = 0.72f,
                        tacBlendScale = 0.48f,
                        tempStart = 0.28f,
                        tempEnd = 0.20f,
                        entropyCoef = 0.018f,
                        diverseModes = true,
                        adaptiveEntropy = true,
                        targetNormEntropyStart = 0.42f,
                        targetNormEntropyEnd = 0.24f,
                        stagnationPatience = 4,
                        maxHours = Math.Max(0.0, opts.maxHours - runSw.Elapsed.TotalHours),
                    });

                    state.grandPpoModelPath = ppoRes.bestModelPath;
                    if (ppoRes.stoppedGracefully || BudgetExceeded())
                    {
                        SaveStateAtomic(statePath, state);
                        break;
                    }
                    state.phaseDBlockCompleted = bi + 1;
                    SyncProgress($"Block D Sub-Block {bi + 1}/{blockTargets.Length} Done",
                        $"iter={targetIter} BestValWR={ppoRes.bestValWinRate * 100.0:F1}% DecChg={ppoRes.lastDecisionChangePct:F2}%");
                }

                if (state.phaseDBlockCompleted >= blockTargets.Length && !BudgetExceeded())
                {
                    state.phaseDDone = true;
                    SyncProgress("Block D Complete (64,000 Rollouts)", $"Best PPO -> {state.grandPpoModelPath}");
                }
            }

            // =========================================================================
            // BLOCK C: Grand League CMA-ES (200 Gens x 32 Pop x 8 Matches = 51,200 Matches)
            // =========================================================================
            if (!state.phaseCDone && !BudgetExceeded())
            {
                string blockCDir = Path.Combine(opts.outDir, "blockC_grand_league_cmaes");
                int gens = opts.smoke ? 1 : 200;
                int pop = opts.smoke ? 2 : 32;
                int matches = opts.smoke ? 2 : 8;
                SyncProgress("Block C: Grand League CMA-ES", $"gens={gens} pop={pop} matches/cand={matches}");

                LeagueManager.RunLeagueCmaEs(gens, pop, opts.smoke ? 2 : 4, matches, opts.threads, opts.seedStart + 500000, blockCDir);
                string ckptCma = Path.Combine(blockCDir, "league_cmaes_checkpoint.json");
                int completedGens = 0;
                if (File.Exists(ckptCma))
                {
                    var ck = JsonSerializer.Deserialize<LeagueCmaCheckpoint>(File.ReadAllText(ckptCma), BotOptimizer.JsonPretty);
                    if (ck != null) completedGens = ck.generationCompleted;
                }
                string bestCmaPath = Path.Combine(blockCDir, "best_league_params.json");
                if (File.Exists(bestCmaPath)) state.grandCmaPolicyPath = bestCmaPath;
                if (completedGens >= gens && !BudgetExceeded())
                {
                    state.phaseCDone = true;
                    SyncProgress("Block C Complete", $"Completed {completedGens}/{gens} CMA-ES gens");
                }
                else SaveStateAtomic(statePath, state);
            }

            // =========================================================================
            // BLOCK E: >=16-Agent Grand Competitive Round-Robin League (6,000 Matches)
            // =========================================================================
            if (!state.phaseEDone && !BudgetExceeded())
            {
                string blockEDir = Path.Combine(opts.outDir, "blockE_grand_league_6000");
                Directory.CreateDirectory(blockEDir);
                SyncProgress("Block E: Grand Competitive League", "Registering >=16 distinct configurations for balanced round-robin");

                int pairsPerPair = opts.smoke ? 1 : 25; // 25 * 2 = 50 matches/unique pair -> 120 * 50 = 6000 matches for 16 agents!
                RunFullRoundRobinGrandLeague(state, opts, blockEDir, pairsPerPair, opts.smoke);
                if (!BudgetExceeded())
                {
                    state.phaseEDone = true;
                    SyncProgress("Block E Complete", "Grand League Elo & Head-to-Head Matrix generated");
                }
            }

            // =========================================================================
            // BLOCK F: Reserved-Seed Final Independent Evaluation (>= 1,000 Matches/Finalist)
            // =========================================================================
            if (!state.phaseFDone && !BudgetExceeded())
            {
                string blockFDir = Path.Combine(opts.outDir, "blockF_final_independent_eval_1000");
                Directory.CreateDirectory(blockFDir);
                int finalMatches = opts.smoke ? 2 : 1000;
                const int ReservedSeedStart = 900001; // STRICTLY reserved held-out seeds!
                SyncProgress("Block F: Final Independent Evaluation", $"matches={finalMatches}/finalist reserved seeds >= {ReservedSeedStart}");

                RunFinalIndependentEval(state, opts, blockFDir, finalMatches, ReservedSeedStart);
                if (!BudgetExceeded())
                {
                    state.phaseFDone = true;
                    SyncProgress("Complete", $"Grand-scale campaign finished in {state.totalElapsedHours:F2}h | Champion={state.activeChampionName}");
                }
            }

            state.totalElapsedHours = startTotalHours + runSw.Elapsed.TotalHours;
            SaveStateAtomic(statePath, state);
            string finalSummary = BuildFinalSummary(state, opts);
            File.WriteAllText(summaryPath, finalSummary, new UTF8Encoding(false));
            Console.WriteLine(finalSummary);
            return 0;
        }

        private static void RunFullRoundRobinGrandLeague(
            GrandCampaignState state, GrandCampaignOptions opts, string outDir, int pairsPerPairing, bool smoke)
        {
            string archivePath = Path.Combine(outDir, "grand_league_archive.json");
            var entries = new List<LeagueAgentEntry>
            {
                new LeagueAgentEntry { id = "LegacyV04", styleTag = "Baseline_V04", elo = 1000.0, brainKind = "LegacyV04" },
                new LeagueAgentEntry { id = "V050", styleTag = "Baseline_V050", elo = 1200.0, brainKind = "V050" },
                new LeagueAgentEntry { id = "V060_Stage2", styleTag = "Baseline_Stage2", elo = 1400.0, brainKind = "V060", isStage2Baseline = true },
                new LeagueAgentEntry { id = "V060_Stage2C", styleTag = "Deterministic_2C", elo = 1550.0, brainKind = "V060" },
                new LeagueAgentEntry { id = "Teacher_LaneFarmer", styleTag = "FarmScaler", elo = 1500.0, brainKind = "V060", specialistKind = BotSpecialistKind.LaneFarmer.ToString() },
                new LeagueAgentEntry { id = "Teacher_MacroObjective", styleTag = "Objective", elo = 1500.0, brainKind = "V060", specialistKind = BotSpecialistKind.MacroObjective.ToString() },
                new LeagueAgentEntry { id = "Teacher_TeamfightBrawler", styleTag = "Brawler", elo = 1500.0, brainKind = "V060", specialistKind = BotSpecialistKind.TeamfightBrawler.ToString() },
                new LeagueAgentEntry { id = "Teacher_SplitPushSiege", styleTag = "SplitSiege", elo = 1500.0, brainKind = "V060", specialistKind = BotSpecialistKind.SplitPushSiege.ToString() },
                new LeagueAgentEntry { id = "Teacher_JungleTempo", styleTag = "JungleTempo", elo = 1500.0, brainKind = "V060", specialistKind = BotSpecialistKind.JungleTempo.ToString() },
                new LeagueAgentEntry { id = "Teacher_DefensiveCounter", styleTag = "Defensive", elo = 1500.0, brainKind = "V060", specialistKind = BotSpecialistKind.DefensiveCounter.ToString() },
                new LeagueAgentEntry { id = "Interm_LeagueCMAES", styleTag = "Stage4A_Interm", elo = 1575.0, brainKind = "V060", policyJsonPath = File.Exists(PreservedIntermediatePaths[0]) ? PreservedIntermediatePaths[0] : string.Empty },
                new LeagueAgentEntry { id = "Interm_CMAES_PPO_B_v2", styleTag = "Stage4A_RL_v2", elo = 1575.0, brainKind = "V060", policyJsonPath = File.Exists(PreservedIntermediatePaths[0]) ? PreservedIntermediatePaths[0] : string.Empty, learnedJsonPath = File.Exists(PreservedIntermediatePaths[1]) ? PreservedIntermediatePaths[1] : string.Empty },
                new LeagueAgentEntry { id = "Grand_SelectedBase_NoML", styleTag = "Deterministic_NoML", elo = 1560.0, brainKind = "V060", policyJsonPath = state.selectedBasePolicyPath },
                new LeagueAgentEntry { id = "Grand_Curriculum_v3", styleTag = "Curriculum_v3", elo = 1560.0, brainKind = "V060", policyJsonPath = state.selectedBasePolicyPath, learnedJsonPath = state.curriculumModelPath },
                new LeagueAgentEntry { id = "Grand_Distilled_v3", styleTag = "Distilled_v3", elo = 1560.0, brainKind = "V060", policyJsonPath = state.selectedBasePolicyPath, learnedJsonPath = state.distilledModelPath },
                new LeagueAgentEntry { id = "Grand_MAPPO_v3", styleTag = "Grand_RL_v3", elo = 1580.0, brainKind = "V060", policyJsonPath = state.selectedBasePolicyPath, learnedJsonPath = state.grandPpoModelPath, isTrainable = true },
                new LeagueAgentEntry { id = "Grand_LeagueCMAES", styleTag = "Grand_CMAES", elo = 1580.0, brainKind = "V060", policyJsonPath = state.grandCmaPolicyPath },
            };

            // In smoke mode, run balanced round-robin on 4 representative agents across the 17-entry league (all 17 still persisted & checked!)
            int activeLimit = smoke ? 4 : entries.Count;
            var cfgs = new List<BatchSimConfig>();
            var bIdxList = new List<int>();
            var rIdxList = new List<int>();
            var leagueState = new LeagueArchiveState { agents = entries };

            for (int i = 0; i < activeLimit; i++)
            {
                for (int j = i + 1; j < activeLimit; j++)
                {
                    int idxA = smoke ? (i == 0 ? 3 : (i == 1 ? 10 : (i == 2 ? 15 : 16))) : i;
                    int idxB = smoke ? (j == 0 ? 3 : (j == 1 ? 10 : (j == 2 ? 15 : 16))) : j;
                    if (idxA == idxB) continue;
                    BotPolicyConfig pA = entries[idxA].BuildConfig(out BotBrainKind bA, out BotDifficulty dA);
                    BotPolicyConfig pB = entries[idxB].BuildConfig(out BotBrainKind bB, out BotDifficulty dB);

                    for (int k = 0; k < pairsPerPairing; k++)
                    {
                        RosterPresetKind pk = ((i + j + k) & 1) == 0 ? RosterPresetKind.SixVsSixAsymmetricMirrored : RosterPresetKind.SixVsSixMirrored;
                        int s = opts.seedStart + 700000 + i * 10000 + j * 100 + k;
                        cfgs.Add(new BatchSimConfig
                        {
                            label = $"gl_{idxA}_{idxB}_{k}_A", seed = s, matchMode = MatchModeId.SylvanMeridian_6v6, presetKind = pk,
                            referenceMoveSpeed = 2.40f, difficulty = dA, brainKind = bA, redBrainOverride = bB, redDifficultyOverride = dB,
                            bluePolicy = pA, redPolicy = pB, personalityVariation = true, maxMatchMinutes = 70f, enableAnomalyTracking = false,
                        });
                        bIdxList.Add(idxA); rIdxList.Add(idxB);

                        cfgs.Add(new BatchSimConfig
                        {
                            label = $"gl_{idxA}_{idxB}_{k}_B", seed = s, matchMode = MatchModeId.SylvanMeridian_6v6, presetKind = pk,
                            referenceMoveSpeed = 2.40f, difficulty = dB, brainKind = bB, redBrainOverride = bA, redDifficultyOverride = dA,
                            bluePolicy = pB, redPolicy = pA, personalityVariation = true, maxMatchMinutes = 70f, enableAnomalyTracking = false,
                        });
                        bIdxList.Add(idxB); rIdxList.Add(idxA);
                    }
                }
            }

            List<MatchSimResult> res = opts.threads > 1 ? LaneMatchSimulator.RunBatchParallel(cfgs, opts.threads) : LaneMatchSimulator.RunBatch(cfgs);
            for (int m = 0; m < res.Count; m++)
            {
                MatchSimResult mr = res[m];
                LeagueAgentEntry blue = entries[bIdxList[m]];
                LeagueAgentEntry red = entries[rIdxList[m]];
                double actualBlue = !mr.completedVictory || mr.winnerTeam < 0 ? 0.5 : (mr.winnerTeam == 0 ? 1.0 : 0.0);
                double expectedBlue = 1.0 / (1.0 + Math.Pow(10.0, (red.elo - blue.elo) / 400.0));
                double delta = 20.0 * (actualBlue - expectedBlue);
                blue.elo += delta;
                red.elo -= delta;
                blue.games++; red.games++;
                if (actualBlue > 0.75) { blue.wins++; red.losses++; RecordLeaguePair(leagueState, blue.id, red.id, 1); RecordLeaguePair(leagueState, red.id, blue.id, 0); }
                else if (actualBlue < 0.25) { red.wins++; blue.losses++; RecordLeaguePair(leagueState, blue.id, red.id, 0); RecordLeaguePair(leagueState, red.id, blue.id, 1); }
                else { blue.draws++; red.draws++; }
                leagueState.totalMatchesPlayed++;
            }

            File.WriteAllText(archivePath, JsonSerializer.Serialize(leagueState, BotOptimizer.JsonPretty), new UTF8Encoding(false));

            var ordered = entries.OrderByDescending(e => e.elo).ToList();
            var csv = new StringBuilder("rank,id,style,elo,games,wins,losses,draws,winrate\n");
            var h2h = new StringBuilder("agent_vs_opp," + string.Join(",", entries.Select(e => e.id)) + "\n");
            var sb = new StringBuilder();
            sb.AppendLine($"=== Grand Competitive League Standings ({entries.Count} configurations, {res.Count} new matches played) ===");
            for (int r = 0; r < ordered.Count; r++)
            {
                LeagueAgentEntry e = ordered[r];
                double wr = e.games > 0 ? 100.0 * e.wins / e.games : 0.0;
                sb.AppendLine($"  #{r + 1,2} {e.id,-24} [{e.styleTag,-18}] Elo={e.elo,6:0.0} ({e.wins}W-{e.losses}L-{e.draws}D, {wr,5:F1}%)");
                csv.AppendLine($"{r + 1},{e.id},{e.styleTag},{e.elo:0.0},{e.games},{e.wins},{e.losses},{e.draws},{wr:F1}");
            }
            for (int i = 0; i < entries.Count; i++)
            {
                var row = new List<string> { entries[i].id };
                for (int j = 0; j < entries.Count; j++)
                {
                    if (i == j) { row.Add("-"); continue; }
                    string k = $"{entries[i].id}__vs__{entries[j].id}";
                    int g = leagueState.pairGames.TryGetValue(k, out int gv) ? gv : 0;
                    int w = leagueState.pairWins.TryGetValue(k, out int wv) ? wv : 0;
                    row.Add(g > 0 ? $"{100.0 * w / g:0.0}%" : "NA");
                }
                h2h.AppendLine(string.Join(",", row));
            }
            File.WriteAllText(Path.Combine(outDir, "elo_standings.csv"), csv.ToString(), new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(outDir, "head_to_head_matrix.csv"), h2h.ToString(), new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(outDir, "league_summary.txt"), sb.ToString(), new UTF8Encoding(false));
        }

        private static void RecordLeaguePair(LeagueArchiveState st, string a, string b, int win)
        {
            string k = $"{a}__vs__{b}";
            st.pairGames[k] = st.pairGames.TryGetValue(k, out int g) ? g + 1 : 1;
            st.pairWins[k] = st.pairWins.TryGetValue(k, out int w) ? w + win : win;
        }

        private static void RunFinalIndependentEval(
            GrandCampaignState state, GrandCampaignOptions opts, string outDir, int matchesPerFinalist, int seedStart)
        {
            state.finalists.Clear();
            var finalists = new List<(string name, string pol, string lrn)>();
            if (File.Exists(state.grandPpoModelPath))
                finalists.Add(("Grand_MAPPO_v3", state.selectedBasePolicyPath, state.grandPpoModelPath));
            if (File.Exists(state.grandCmaPolicyPath))
                finalists.Add(("Grand_LeagueCMAES", state.grandCmaPolicyPath, string.Empty));
            if (finalists.Count == 0 && File.Exists(PreservedIntermediatePaths[0]))
                finalists.Add(("Interm_LeagueCMAES", PreservedIntermediatePaths[0], string.Empty));
            if (opts.smoke && finalists.Count > 1)
                finalists.RemoveRange(1, finalists.Count - 1);

            BotPolicyConfig stage2C = BotPolicyConfig.DefaultV060();
            double bestWr = 0.50;

            for (int fi = 0; fi < finalists.Count; fi++)
            {
                var f = finalists[fi];
                string fDir = Path.Combine(outDir, f.name);
                Directory.CreateDirectory(fDir);

                BotPolicyConfig mlCfg = BotOptimizer.BuildPolicyConfig(f.pol, f.lrn);
                mlCfg.label = f.name;
                BotPolicyConfig noMlCfg = BotOptimizer.BuildPolicyConfig(f.pol, string.Empty);
                noMlCfg.label = f.name + "_NoML";

                BotOptimizer.RunControlledAblationEval(
                    f.name, mlCfg, noMlCfg, stage2C, matchesPerFinalist, opts.threads, seedStart + fi * 10000, fDir);

                string ablJson = Path.Combine(fDir, "ablation_report.json");
                ArenaEvalStats vs2c = null, vsNoMl = null, noMl2c = null;
                double decChg = 0.0;
                if (File.Exists(ablJson))
                {
                    using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(ablJson));
                    JsonElement r = doc.RootElement;
                    decChg = r.GetProperty("decisionChangePct").GetDouble();
                    vs2c = JsonSerializer.Deserialize<ArenaEvalStats>(r.GetProperty("mlVsStage2C").GetRawText(), BotOptimizer.JsonPretty);
                    vsNoMl = JsonSerializer.Deserialize<ArenaEvalStats>(r.GetProperty("mlVsNoMl").GetRawText(), BotOptimizer.JsonPretty);
                    noMl2c = JsonSerializer.Deserialize<ArenaEvalStats>(r.GetProperty("noMlVsStage2C").GetRawText(), BotOptimizer.JsonPretty);
                }

                MechanicalBenchmarkReport mech = LaneMechanicalBenchmarks.RunAllScenarios(
                    opts.smoke ? 2 : 12, seedStart + 50000 + fi * 200, BotBrainKind.V060, BotDifficulty.Expert, opts.threads, mlCfg, null);

                var rep = new GrandFinalistReport
                {
                    name = f.name,
                    policyPath = f.pol,
                    learnedPath = f.lrn,
                    vsStage2C = vs2c,
                    vsNoMl = vsNoMl,
                    noMlVsStage2C = noMl2c,
                    decisionChangePct = decChg,
                    mech17Score = mech.overallCompositeScore,
                };
                state.finalists.Add(rep);

                if (vs2c != null && vs2c.passedCompetenceGates && vs2c.winRateCiLow > 0.52 && vs2c.winRate > bestWr)
                {
                    bestWr = vs2c.winRate;
                    state.activeChampionName = f.name;
                }
            }
        }

        private static GrandCampaignState LoadOrInitState(string path, GrandCampaignOptions opts)
        {
            if (File.Exists(path))
            {
                try
                {
                    var st = JsonSerializer.Deserialize<GrandCampaignState>(File.ReadAllText(path), BotOptimizer.JsonPretty);
                    if (st != null) return st;
                }
                catch { }
            }
            return new GrandCampaignState
            {
                createdUtc = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss UTC"),
                simCommitHint = "v060_stage4a_grand",
                selectedBasePolicyPath = File.Exists(opts.seedPolicyPath) ? opts.seedPolicyPath
                    : (File.Exists(PreservedIntermediatePaths[0]) ? PreservedIntermediatePaths[0] : string.Empty),
            };
        }

        private static void SaveStateAtomic(string path, GrandCampaignState state)
        {
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(state, BotOptimizer.JsonPretty), new UTF8Encoding(false));
            File.Move(tmp, path, overwrite: true);
        }

        private static double EstimateDirSizeGb(string dir)
        {
            if (!Directory.Exists(dir)) return 0.0;
            long bytes = 0;
            foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
            {
                try { bytes += new FileInfo(f).Length; } catch { }
            }
            return bytes / (1024.0 * 1024.0 * 1024.0);
        }

        private static void WriteProgressMarkdown(string path, GrandCampaignState s, GrandCampaignOptions opts, string status, string detail)
        {
            var sb = new StringBuilder();
            sb.AppendLine("# Stage 4A Grand-Scale Competitive AI Training Progress");
            sb.AppendLine();
            sb.AppendLine($"- **Updated:** {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss} UTC | **Elapsed:** {s.totalElapsedHours:F2}h / {opts.maxHours:F1}h cap | **Threads:** {opts.threads} | **SmokeMode:** {opts.smoke}");
            sb.AppendLine($"- **Active Status:** {status}");
            sb.AppendLine($"- **Details:** {detail}");
            sb.AppendLine($"- **Selected Primary RL Config:** `{s.selectedConfigName}` | **Active Champion:** `{s.activeChampionName}`");
            sb.AppendLine($"- **Checkpoints:** Block0={(s.phase0Done ? "DONE" : "pending")} | BlockA_100k={(s.phaseADone ? "DONE" : "pending")} | BlockB_Distill={(s.phaseBDone ? "DONE" : "pending")} | BlockD_PPO={(s.phaseDDone ? "DONE" : $"{s.phaseDBlockCompleted}/6")} | BlockC_CMAES={(s.phaseCDone ? "DONE" : "pending")} | BlockE_League={(s.phaseEDone ? "DONE" : "pending")} | BlockF_Final={(s.phaseFDone ? "DONE" : "pending")}");
            sb.AppendLine();

            if (s.phase0Arms.Count > 0)
            {
                sb.AppendLine("## Block 0 — Controlled Multi-Seed Config Comparison");
                sb.AppendLine("| Arm | MeanTrainValWR | Ablation vs Stage2C | Ablation vs SameBase_NoML | NoML vs Stage2C | DecChange% | CandHardCrit | CandAnom/h |");
                sb.AppendLine("|---|---:|---:|---:|---:|---:|---:|---:|");
                foreach (var a in s.phase0Arms)
                {
                    sb.AppendLine($"| `{a.name}` | {a.meanValWrVsStage2C * 100.0:F1}% | {a.ablationWrVsStage2C * 100.0:F1}% | {a.ablationWrVsNoMl * 100.0:F1}% | {a.ablationNoMlVsStage2C * 100.0:F1}% | {a.decisionChangePct:F2}% | {a.candHardCriticals} | {a.candAnomPerMatchHour:F1} |");
                }
                sb.AppendLine();
            }

            if (s.curriculumAreas.Count > 0)
            {
                sb.AppendLine("## Block A — 7-Area Curriculum Progress (100,000 Target Encounters)");
                sb.AppendLine("| Area | Completed | Target | Latest Score |");
                sb.AppendLine("|---|---:|---:|---:|");
                foreach (var c in s.curriculumAreas)
                {
                    sb.AppendLine($"| {c.areaName} | {c.completedEncounters} | {c.targetEncounters} | {c.latestScore:F2} |");
                }
                sb.AppendLine();
            }

            if (s.finalists.Count > 0)
            {
                sb.AppendLine("## Block F — Final Reserved-Seed Independent Evaluations");
                sb.AppendLine("| Finalist | vs Stage2C (95%CI) | vs SameBase_NoML (95%CI) | DecChange% | Mech17 | CandHardCrit |");
                sb.AppendLine("|---|---|---|---|---:|---:|");
                foreach (var f in s.finalists)
                {
                    string s2c = f.vsStage2C != null ? $"{f.vsStage2C.winRate * 100.0:F1}% [{f.vsStage2C.winRateCiLow * 100.0:F1}%,{f.vsStage2C.winRateCiHigh * 100.0:F1}%]" : "NA";
                    string nml = f.vsNoMl != null ? $"{f.vsNoMl.winRate * 100.0:F1}% [{f.vsNoMl.winRateCiLow * 100.0:F1}%,{f.vsNoMl.winRateCiHigh * 100.0:F1}%]" : "NA";
                    int hc = f.vsStage2C != null ? f.vsStage2C.candHardCriticals : 0;
                    sb.AppendLine($"| `{f.name}` | {s2c} | {nml} | {f.decisionChangePct:F2}% | {f.mech17Score:F2} | {hc} |");
                }
            }

            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }

        private static string BuildFinalSummary(GrandCampaignState s, GrandCampaignOptions opts)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"=== Grand-Scale Stage 4A Campaign Summary ({s.totalElapsedHours:F2}h | Smoke={opts.smoke}) ===");
            sb.AppendLine($"SelectedPrimaryConfig={s.selectedConfigName} | ActiveChampion={s.activeChampionName}");
            sb.AppendLine($"Blocks: 0={s.phase0Done} A={s.phaseADone} B={s.phaseBDone} D={s.phaseDDone}({s.phaseDBlockCompleted}/6) C={s.phaseCDone} E={s.phaseEDone} F={s.phaseFDone}");
            foreach (var f in s.finalists)
            {
                if (f.vsStage2C != null)
                {
                    sb.AppendLine($"  Finalist {f.name,-22}: vsStage2C={f.vsStage2C.winRate * 100.0:F1}% [{f.vsStage2C.winRateCiLow * 100.0:F1}%,{f.vsStage2C.winRateCiHigh * 100.0:F1}%] | vsNoML={(f.vsNoMl != null ? f.vsNoMl.winRate * 100.0 : 0.0):F1}% | DecChg={f.decisionChangePct:F2}% | Mech17={f.mech17Score:F2} | CandHardCrit={f.vsStage2C.candHardCriticals}");
                }
            }
            return sb.ToString();
        }
    }
}
