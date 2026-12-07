using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Moba.LaneSlice;
using UnityEngine;

namespace MobaSimCli
{
    internal sealed class ArenaEvalStats
    {
        public string label = string.Empty;
        public string blueName = string.Empty;
        public string redName = string.Empty;
        public int matches;
        public int wins;
        public int losses;
        public int timeouts;
        public int winsAsBlue;
        public int winsAsRed;
        public double winRate;
        public double avgDurationMin;
        public double avgGoldDiff;
        public double avgKillDiff;
        public double avgObjDiff;
        public double avgStructDiff;
        public int totalAnomalies;
        public int criticalAnomalies;
        public int warningAnomalies;
        public int candHardCriticals;
        public int candTotalAnomalies;
        public int oppTotalAnomalies;
        public double candAnomPerMatchHour;
        public double winRateCiLow;
        public double winRateCiHigh;
        public double decisionChangePct;
        public bool passedCompetenceGates;
        public double wallSec;
        public double fitness;
        public double mechOverall;
    }

    internal sealed class OptCheckpointState
    {
        public int generationCompleted;
        public int totalGenerations;
        public float bestFitness;
        public float[] mean = Array.Empty<float>();
        public float[] sigma = Array.Empty<float>();
        public float[] bestParams = Array.Empty<float>();
        public List<float[]> archivePolicies = new List<float[]>();
    }

    internal sealed class LearnedCheckpointState
    {
        public int iterationCompleted;
        public int totalIterations;
        public float bestFitness;
        public float[] currentWeights = Array.Empty<float>();
        public float[] bestWeights = Array.Empty<float>();
        public float[] adamM = Array.Empty<float>();
        public float[] adamV = Array.Empty<float>();
    }

    /// <summary>
    /// Multi-core paired arena evaluator, Separable CMA-ES/NES 28-parameter macro/lookahead optimizer,
    /// and Antithetic OpenAI-ES + Adam neural value trainer for BotBrainKind.V060.
    /// Zero bot cheating: all policy weights exclusively modulate legal FoW-only evaluation.
    /// </summary>
    internal static class BotOptimizer
    {
        internal static readonly JsonSerializerOptions JsonPretty = new JsonSerializerOptions
        {
            IncludeFields = true,
            WriteIndented = true,
            NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        };

        private static readonly float[] ParamMin =
        {
            0.35f, -0.15f, -0.15f, 0.45f, 0.80f,
            0.45f,  0.25f,  0.35f, 0.35f, 0.55f,
            0.30f,  0.60f,  0.16f, 0.45f, 0.25f,
            0.40f,  0.40f,  0.002f, 0.06f, 1.20f,
            0.45f,  0.55f,  0.10f, 0.04f, 0.10f,
            1.05f,  0.72f,  0.42f,
        };

        private static readonly float[] ParamMax =
        {
            1.40f, 0.25f, 0.30f, 1.45f, 1.75f,
            1.45f, 1.05f, 1.35f, 1.30f, 1.65f,
            1.25f, 1.50f, 0.36f, 1.35f, 1.15f,
            1.35f, 1.60f, 0.030f, 0.30f, 5.00f,
            2.20f, 2.40f, 1.10f, 0.70f, 1.00f,
            1.75f, 1.18f, 0.82f,
        };

        private struct OpponentSpec
        {
            public string name;
            public BotBrainKind brain;
            public BotPolicyConfig policy;
        }

        public static BotPolicyParams LoadPolicyParams(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            var p = JsonSerializer.Deserialize<BotPolicyParams>(File.ReadAllText(path), JsonPretty);
            p?.Clamp();
            return p;
        }

        public static BotLearnedValueModel LoadLearnedModel(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            BotLearnedValueModel m = JsonSerializer.Deserialize<BotLearnedValueModel>(File.ReadAllText(path), JsonPretty);
            if (m != null && !m.IsArchitectureValid())
            {
                Console.Error.WriteLine($"[BotOptimizer] Warning: Ignoring incompatible/legacy learned model '{path}' (expected v{BotLearnedValueModel.CurrentSchemaVersion} {BotLearnedValueModel.TotalWeightCount} weights).");
                return null;
            }
            return m;
        }

        public static BotPolicyConfig BuildPolicyConfig(string policyPath, string learnedPath)
        {
            var cfg = BotPolicyConfig.DefaultV060();
            BotPolicyParams loadedP = LoadPolicyParams(policyPath);
            if (loadedP != null) cfg.parameters = loadedP;
            BotLearnedValueModel loadedM = LoadLearnedModel(learnedPath);
            if (loadedM != null)
            {
                cfg.learnedModel = loadedM;
                cfg.enableLearnedModel = true;
            }
            return cfg;
        }

        public static ArenaEvalStats RunPairedArenaEval(
            string label,
            BotBrainKind candBrain,
            BotDifficulty candDiff,
            BotPolicyConfig candPolicy,
            BotBrainKind oppBrain,
            BotDifficulty oppDiff,
            BotPolicyConfig oppPolicy,
            int matches,
            int threads,
            int seedStart,
            string outDir,
            float maxMatchMinutes = 90f)
        {
            int pairCount = Math.Max(1, (matches + 1) / 2);
            int totalMatches = pairCount * 2;
            var configs = new List<BatchSimConfig>(totalMatches);
            var candIsBlueList = new List<bool>(totalMatches);

            for (int k = 0; k < pairCount; k++)
            {
                RosterPresetKind pk = (k & 1) == 0
                    ? RosterPresetKind.SixVsSixAsymmetricMirrored
                    : RosterPresetKind.SixVsSixMirrored;
                int s = seedStart + k;

                configs.Add(new BatchSimConfig
                {
                    label = $"{label}_p{k}_A",
                    seed = s,
                    matchMode = MatchModeId.SylvanMeridian_6v6,
                    presetKind = pk,
                    swapSides = false,
                    referenceMoveSpeed = 2.40f,
                    difficulty = candDiff,
                    brainKind = candBrain,
                    redBrainOverride = oppBrain,
                    redDifficultyOverride = oppDiff,
                    bluePolicy = candPolicy,
                    redPolicy = oppPolicy,
                    personalityVariation = true,
                    maxMatchMinutes = maxMatchMinutes,
                    enableAnomalyTracking = true,
                });
                candIsBlueList.Add(true);

                configs.Add(new BatchSimConfig
                {
                    label = $"{label}_p{k}_B",
                    seed = s,
                    matchMode = MatchModeId.SylvanMeridian_6v6,
                    presetKind = pk,
                    swapSides = false,
                    referenceMoveSpeed = 2.40f,
                    difficulty = oppDiff,
                    brainKind = oppBrain,
                    redBrainOverride = candBrain,
                    redDifficultyOverride = candDiff,
                    bluePolicy = oppPolicy,
                    redPolicy = candPolicy,
                    personalityVariation = true,
                    maxMatchMinutes = maxMatchMinutes,
                    enableAnomalyTracking = true,
                });
                candIsBlueList.Add(false);
            }

            var sw = Stopwatch.StartNew();
            List<MatchSimResult> results = threads > 1
                ? LaneMatchSimulator.RunBatchParallel(configs, threads)
                : LaneMatchSimulator.RunBatch(configs);
            sw.Stop();

            ArenaEvalStats stats = AggregateArenaStats(
                label, $"{candBrain}({candDiff})", $"{oppBrain}({oppDiff})",
                results, candIsBlueList, sw.Elapsed.TotalSeconds);

            if (!string.IsNullOrEmpty(outDir))
            {
                Directory.CreateDirectory(outDir);
                LaneMatchSimulator.ExportCsv(
                    results,
                    Path.Combine(outDir, "arena_matches.csv"),
                    Path.Combine(outDir, "arena_heroes.csv"));
                File.WriteAllText(Path.Combine(outDir, "arena_stats.json"),
                    JsonSerializer.Serialize(stats, JsonPretty), new UTF8Encoding(false));

                string summary =
                    $"=== Paired Arena Eval: {stats.label} ===\n" +
                    $"BlueCandidate={stats.blueName} vs Opponent={stats.redName} | Matches={stats.matches} (Side-Swapped Pairs={pairCount})\n" +
                    $"Wall={stats.wallSec:0.00}s | WinRate={stats.winRate * 100.0:0.00}% (95%CI [{stats.winRateCiLow * 100.0:F1}%,{stats.winRateCiHigh * 100.0:F1}%]) (Wins={stats.wins} Losses={stats.losses} Timeouts={stats.timeouts})\n" +
                    $"SideBreakdown: AsBlue={stats.winsAsBlue}/{pairCount} AsRed={stats.winsAsRed}/{pairCount}\n" +
                    $"AvgDuration={stats.avgDurationMin:0.0}m | GoldDiff={stats.avgGoldDiff:+0;-0;0} | KillDiff={stats.avgKillDiff:+0.0;-0.0;0.0} | ObjDiff={stats.avgObjDiff:+0.0;-0.0;0.0} | StructDiff={stats.avgStructDiff:+0.0;-0.0;0.0}\n" +
                    $"Anomalies: Total={stats.totalAnomalies} CandTotal={stats.candTotalAnomalies} (Anom/h={stats.candAnomPerMatchHour:F1}) OppTotal={stats.oppTotalAnomalies} CandHardCrit={stats.candHardCriticals} | PassedGates={stats.passedCompetenceGates}\n";
                File.WriteAllText(Path.Combine(outDir, "arena_summary.txt"), summary, new UTF8Encoding(false));
                Console.WriteLine(summary);
            }

            return stats;
        }

        public static int CmdRunOptimizeAi(
            int generations,
            int popSize,
            int mechEnc,
            int arenaMatchesPerCandidate,
            int threads,
            int seedStart,
            string outDir)
        {
            Directory.CreateDirectory(outDir);
            string ckptPath = Path.Combine(outDir, "opt_checkpoint.json");
            string bestPath = Path.Combine(outDir, "best_policy_params.json");
            string logPath = Path.Combine(outDir, "optimization_log.csv");

            const int Dim = BotPolicyParams.ParameterCount;
            float[] initMean = Normalize(BotPolicyParams.CreateDefaultPlanner().ToVector());
            float[] mean = (float[])initMean.Clone();
            float[] sigma = new float[Dim];
            for (int d = 0; d < Dim; d++) sigma[d] = 0.14f;

            float[] bestVec = BotPolicyParams.CreateDefaultPlanner().ToVector();
            float bestFitness = float.MinValue;
            int startGen = 0;

            var archive = new List<OpponentSpec>
            {
                new OpponentSpec { name = "V050", brain = BotBrainKind.V050, policy = null },
                new OpponentSpec { name = "V060_Planner", brain = BotBrainKind.V060, policy = BotPolicyConfig.DefaultV060() },
            };

            if (File.Exists(ckptPath))
            {
                var ck = JsonSerializer.Deserialize<OptCheckpointState>(File.ReadAllText(ckptPath), JsonPretty);
                if (ck != null && ck.mean != null && ck.mean.Length == Dim && ck.sigma != null && ck.sigma.Length == Dim)
                {
                    startGen = ck.generationCompleted;
                    mean = ck.mean;
                    sigma = ck.sigma;
                    bestFitness = ck.bestFitness;
                    if (ck.bestParams != null && ck.bestParams.Length == Dim) bestVec = ck.bestParams;
                    if (ck.archivePolicies != null)
                    {
                        for (int a = 0; a < ck.archivePolicies.Count && archive.Count < 4; a++)
                        {
                            var ap = new BotPolicyParams();
                            ap.FromVector(ck.archivePolicies[a]);
                            archive.Add(new OpponentSpec
                            {
                                name = $"Champ_{a + 1}",
                                brain = BotBrainKind.V060,
                                policy = new BotPolicyConfig { parameters = ap, enableLookahead = true, enableLearnedModel = false },
                            });
                        }
                    }
                    Console.WriteLine($"Resuming CMA-ES optimization from gen {startGen}/{generations} (bestFitness={bestFitness:0.0000})");
                }
            }
            else
            {
                File.WriteAllText(logPath,
                    "gen,best_gen_fit,global_best_fit,best_arena_wr,best_mech_score,best_avg_dur_m,best_anomalies_per_match,wall_sec\n",
                    new UTF8Encoding(false));
            }

            // Evaluate seed planner baseline at gen 0 if starting fresh
            if (startGen == 0)
            {
                var seedCfg = BotPolicyConfig.DefaultV060();
                ArenaEvalStats baseEval = EvaluatePopulationBatch(
                    new List<BotPolicyConfig> { seedCfg }, archive, Math.Max(4, arenaMatchesPerCandidate),
                    mechEnc, threads, seedStart, out double _)[0];
                bestFitness = (float)baseEval.fitness;
                Console.WriteLine($"CMA-ES Gen 0 (Planner Baseline): Fitness={bestFitness:0.0000} | ArenaWR={baseEval.winRate * 100.0:0.0}% | Mech={baseEval.mechOverall:0.00} | Anom/Match={baseEval.totalAnomalies / (double)Math.Max(1, baseEval.matches):0.0}");
                File.AppendAllText(logPath,
                    $"0,{bestFitness:0.0000},{bestFitness:0.0000},{baseEval.winRate:0.0000},{baseEval.mechOverall:0.00},{baseEval.avgDurationMin:0.00},{baseEval.totalAnomalies / (double)Math.Max(1, baseEval.matches):0.00},{baseEval.wallSec:0.0}\n",
                    new UTF8Encoding(false));
                File.WriteAllText(bestPath, JsonSerializer.Serialize(BotPolicyParams.CreateDefaultPlanner(), JsonPretty), new UTF8Encoding(false));
            }

            float[] weights = BuildLogRankWeights(popSize);
            uint rng = (uint)(seedStart * 9781 + 1337 + startGen * 313);

            for (int gen = startGen + 1; gen <= generations; gen++)
            {
                var genSw = Stopwatch.StartNew();
                var candNorms = new List<float[]>(popSize);
                var candConfigs = new List<BotPolicyConfig>(popSize);

                for (int i = 0; i < popSize; i++)
                {
                    float[] x = new float[Dim];
                    if (i == 0)
                    {
                        float[] bestNorm = Normalize(bestVec);
                        for (int d = 0; d < Dim; d++) x[d] = Mathf.Clamp01(0.6f * mean[d] + 0.4f * bestNorm[d] + NextGaussian(ref rng) * sigma[d] * 0.5f);
                    }
                    else
                    {
                        for (int d = 0; d < Dim; d++) x[d] = Mathf.Clamp01(mean[d] + NextGaussian(ref rng) * sigma[d]);
                    }
                    candNorms.Add(x);
                    var p = new BotPolicyParams();
                    p.FromVector(Denormalize(x));
                    candConfigs.Add(new BotPolicyConfig { parameters = p, enableLookahead = true, enableLearnedModel = false });
                }

                List<ArenaEvalStats> popStats = EvaluatePopulationBatch(
                    candConfigs, archive, Math.Max(2, arenaMatchesPerCandidate),
                    mechEnc, threads, seedStart + gen * 100, out double mechWallSec);

                int[] order = Enumerable.Range(0, popSize)
                    .OrderByDescending(i => popStats[i].fitness)
                    .ToArray();

                // Update mean & diagonal covariance (Separable CMA-ES / NES)
                float[] newMean = new float[Dim];
                float[] newSigmaSq = new float[Dim];
                for (int r = 0; r < popSize; r++)
                {
                    int idx = order[r];
                    float w = weights[r];
                    float[] x = candNorms[idx];
                    for (int d = 0; d < Dim; d++)
                    {
                        newMean[d] += w * x[d];
                        float diff = x[d] - mean[d];
                        newSigmaSq[d] += w * diff * diff;
                    }
                }
                for (int d = 0; d < Dim; d++)
                {
                    mean[d] = Mathf.Clamp01(newMean[d]);
                    float empStd = Mathf.Sqrt(Mathf.Max(0.0001f, newSigmaSq[d]));
                    sigma[d] = Mathf.Clamp(0.70f * sigma[d] + 0.30f * empStd * 1.15f, 0.03f, 0.28f);
                }

                int topIdx = order[0];
                ArenaEvalStats topSt = popStats[topIdx];
                if ((float)topSt.fitness > bestFitness)
                {
                    bestFitness = (float)topSt.fitness;
                    bestVec = Denormalize(candNorms[topIdx]);
                    var bestParamsObj = new BotPolicyParams();
                    bestParamsObj.FromVector(bestVec);
                    File.WriteAllText(bestPath, JsonSerializer.Serialize(bestParamsObj, JsonPretty), new UTF8Encoding(false));

                    if (archive.Count < 4)
                    {
                        archive.Add(new OpponentSpec
                        {
                            name = $"Champ_g{gen}",
                            brain = BotBrainKind.V060,
                            policy = new BotPolicyConfig { parameters = bestParamsObj.Clone(), enableLookahead = true, enableLearnedModel = false },
                        });
                    }
                    else
                    {
                        archive[3] = new OpponentSpec
                        {
                            name = $"Champ_g{gen}",
                            brain = BotBrainKind.V060,
                            policy = new BotPolicyConfig { parameters = bestParamsObj.Clone(), enableLookahead = true, enableLearnedModel = false },
                        };
                    }
                }

                genSw.Stop();
                double anomPerMatch = topSt.totalAnomalies / (double)Math.Max(1, topSt.matches);
                Console.WriteLine(
                    $"CMA-ES Gen {gen}/{generations} ({genSw.Elapsed.TotalSeconds:0.0}s) | TopFit={topSt.fitness:0.0000} GlobalBest={bestFitness:0.0000} | " +
                    $"ArenaWR={topSt.winRate * 100.0:0.0}% Mech={topSt.mechOverall:0.00} AvgDur={topSt.avgDurationMin:0.0}m Anom/M={anomPerMatch:0.0}");

                File.AppendAllText(logPath,
                    $"{gen},{topSt.fitness:0.0000},{bestFitness:0.0000},{topSt.winRate:0.0000},{topSt.mechOverall:0.00},{topSt.avgDurationMin:0.00},{anomPerMatch:0.00},{genSw.Elapsed.TotalSeconds:0.0}\n",
                    new UTF8Encoding(false));

                var ckOut = new OptCheckpointState
                {
                    generationCompleted = gen,
                    totalGenerations = generations,
                    bestFitness = bestFitness,
                    mean = mean,
                    sigma = sigma,
                    bestParams = bestVec,
                    archivePolicies = archive.Skip(2).Select(a => a.policy.parameters.ToVector()).ToList(),
                };
                File.WriteAllText(ckptPath, JsonSerializer.Serialize(ckOut, JsonPretty), new UTF8Encoding(false));
            }

            Console.WriteLine($"CMA-ES complete. Best policy saved -> {bestPath}");
            return 0;
        }

        public static int CmdRunTrainLearnedPolicy(
            string basePolicyPath,
            int iterations,
            int pairs,
            int mechEnc,
            int arenaMatchesPerCand,
            int threads,
            int seedStart,
            string outDir)
        {
            Directory.CreateDirectory(outDir);
            string ckptPath = Path.Combine(outDir, "learned_checkpoint.json");
            string bestPath = Path.Combine(outDir, "best_learned_model.json");
            string logPath = Path.Combine(outDir, "learned_log.csv");

            BotPolicyParams baseParams = LoadPolicyParams(basePolicyPath) ?? BotPolicyParams.CreateDefaultPlanner();
            const int WDim = BotLearnedValueModel.TotalWeightCount;

            float[] w = BotLearnedValueModel.CreateZeroInitialized(101).ToFlatWeights();
            float[] bestW = (float[])w.Clone();
            float bestFitness = float.MinValue;
            float[] adamM = new float[WDim];
            float[] adamV = new float[WDim];
            int startIter = 0;

            var archive = new List<OpponentSpec>
            {
                new OpponentSpec { name = "V050", brain = BotBrainKind.V050, policy = null },
                new OpponentSpec
                {
                    name = "V060_Optimized",
                    brain = BotBrainKind.V060,
                    policy = new BotPolicyConfig { parameters = baseParams.Clone(), enableLookahead = true, enableLearnedModel = false },
                },
            };

            if (File.Exists(ckptPath))
            {
                var ck = JsonSerializer.Deserialize<LearnedCheckpointState>(File.ReadAllText(ckptPath), JsonPretty);
                if (ck != null && ck.currentWeights != null && ck.currentWeights.Length == WDim)
                {
                    startIter = ck.iterationCompleted;
                    w = ck.currentWeights;
                    bestW = ck.bestWeights != null && ck.bestWeights.Length == WDim ? ck.bestWeights : (float[])w.Clone();
                    bestFitness = ck.bestFitness;
                    if (ck.adamM != null && ck.adamM.Length == WDim) adamM = ck.adamM;
                    if (ck.adamV != null && ck.adamV.Length == WDim) adamV = ck.adamV;
                    Console.WriteLine($"Resuming Learned ES from iter {startIter}/{iterations} (bestFit={bestFitness:0.0000})");
                }
            }
            else
            {
                File.WriteAllText(logPath,
                    "iter,mean_fit,best_iter_fit,global_best_fit,best_arena_wr,best_mech_score,wall_sec\n",
                    new UTF8Encoding(false));
            }

            if (startIter == 0)
            {
                var m0 = new BotLearnedValueModel();
                m0.FromFlatWeights(w);
                var baseCfg = new BotPolicyConfig { parameters = baseParams.Clone(), enableLookahead = true, enableLearnedModel = true, learnedModel = m0 };
                ArenaEvalStats b0 = EvaluatePopulationBatch(
                    new List<BotPolicyConfig> { baseCfg }, archive, Math.Max(2, arenaMatchesPerCand),
                    mechEnc, threads, seedStart, out _)[0];
                bestFitness = (float)b0.fitness;
                File.WriteAllText(bestPath, JsonSerializer.Serialize(m0, JsonPretty), new UTF8Encoding(false));
                File.AppendAllText(logPath,
                    $"0,{bestFitness:0.0000},{bestFitness:0.0000},{bestFitness:0.0000},{b0.winRate:0.0000},{b0.mechOverall:0.00},{b0.wallSec:0.0}\n",
                    new UTF8Encoding(false));
                Console.WriteLine($"Learned ES Iter 0 (Zero-Out Baseline): Fit={bestFitness:0.0000} | ArenaWR={b0.winRate * 100.0:0.0}% | Mech={b0.mechOverall:0.00}");
            }

            const float Sigma = 0.045f;
            const float Lr = 0.015f;
            const float Beta1 = 0.9f;
            const float Beta2 = 0.999f;
            const float EpsAdam = 1e-8f;
            const float WeightDecay = 1e-4f;
            uint rng = (uint)(seedStart * 4999 + 771 + startIter * 97);

            for (int iter = startIter + 1; iter <= iterations; iter++)
            {
                var sw = Stopwatch.StartNew();
                var epsList = new List<float[]>(pairs);
                var cands = new List<BotPolicyConfig>(pairs * 2);
                var candWeights = new List<float[]>(pairs * 2);

                for (int k = 0; k < pairs; k++)
                {
                    float[] eps = new float[WDim];
                    for (int d = 0; d < WDim; d++) eps[d] = NextGaussian(ref rng);
                    epsList.Add(eps);

                    for (int sign = 0; sign < 2; sign++)
                    {
                        float s = sign == 0 ? 1f : -1f;
                        float[] cw = new float[WDim];
                        for (int d = 0; d < WDim; d++) cw[d] = Mathf.Clamp(w[d] + s * Sigma * eps[d], -2.5f, 2.5f);
                        candWeights.Add(cw);
                        var lm = new BotLearnedValueModel();
                        lm.FromFlatWeights(cw);
                        cands.Add(new BotPolicyConfig
                        {
                            parameters = baseParams.Clone(),
                            enableLookahead = true,
                            enableLearnedModel = true,
                            learnedModel = lm,
                        });
                    }
                }

                // Common random seeds across entire iteration -> strongly variance-reduced antithetic diffs
                List<ArenaEvalStats> stats = EvaluatePopulationBatch(
                    cands, archive, Math.Max(2, arenaMatchesPerCand),
                    mechEnc, threads, seedStart + iter * 50, out _);

                float[] diffs = new float[pairs];
                double sumFit = 0.0;
                double maxFit = double.MinValue;
                int maxIdx = 0;
                for (int k = 0; k < pairs; k++)
                {
                    float fp = (float)stats[2 * k].fitness;
                    float fm = (float)stats[2 * k + 1].fitness;
                    diffs[k] = fp - fm;
                    sumFit += fp + fm;
                    if (fp > maxFit) { maxFit = fp; maxIdx = 2 * k; }
                    if (fm > maxFit) { maxFit = fm; maxIdx = 2 * k + 1; }
                }

                // Standardize antithetic differences for clean Adam step scaling
                double meanDiff = diffs.Average();
                double varDiff = 0.0;
                for (int k = 0; k < pairs; k++) varDiff += (diffs[k] - meanDiff) * (diffs[k] - meanDiff);
                float stdDiff = (float)Math.Sqrt(Math.Max(1e-6, varDiff / Math.Max(1, pairs)));

                float[] grad = new float[WDim];
                for (int k = 0; k < pairs; k++)
                {
                    float normAdv = diffs[k] / Mathf.Max(0.005f, stdDiff);
                    float[] eps = epsList[k];
                    for (int d = 0; d < WDim; d++) grad[d] += normAdv * eps[d];
                }
                float invPairs = 1f / Math.Max(1, pairs);
                float b1Corr = 1f - Mathf.Pow(Beta1, iter);
                float b2Corr = 1f - Mathf.Pow(Beta2, iter);

                for (int d = 0; d < WDim; d++)
                {
                    float g = grad[d] * invPairs - WeightDecay * w[d];
                    adamM[d] = Beta1 * adamM[d] + (1f - Beta1) * g;
                    adamV[d] = Beta2 * adamV[d] + (1f - Beta2) * g * g;
                    float mHat = adamM[d] / b1Corr;
                    float vHat = adamV[d] / b2Corr;
                    w[d] = Mathf.Clamp(w[d] + Lr * mHat / (Mathf.Sqrt(vHat) + EpsAdam), -2.5f, 2.5f);
                }

                ArenaEvalStats topSt = stats[maxIdx];
                if ((float)topSt.fitness > bestFitness)
                {
                    bestFitness = (float)topSt.fitness;
                    bestW = (float[])candWeights[maxIdx].Clone();
                    var bm = new BotLearnedValueModel();
                    bm.FromFlatWeights(bestW);
                    File.WriteAllText(bestPath, JsonSerializer.Serialize(bm, JsonPretty), new UTF8Encoding(false));
                }

                sw.Stop();
                double meanIterFit = sumFit / Math.Max(1, pairs * 2);
                Console.WriteLine(
                    $"Learned ES Iter {iter}/{iterations} ({sw.Elapsed.TotalSeconds:0.0}s) | MeanFit={meanIterFit:0.0000} IterBest={topSt.fitness:0.0000} GlobalBest={bestFitness:0.0000} | " +
                    $"ArenaWR={topSt.winRate * 100.0:0.0}% Mech={topSt.mechOverall:0.00}");

                File.AppendAllText(logPath,
                    $"{iter},{meanIterFit:0.0000},{topSt.fitness:0.0000},{bestFitness:0.0000},{topSt.winRate:0.0000},{topSt.mechOverall:0.00},{sw.Elapsed.TotalSeconds:0.0}\n",
                    new UTF8Encoding(false));

                var ckOut = new LearnedCheckpointState
                {
                    iterationCompleted = iter,
                    totalIterations = iterations,
                    bestFitness = bestFitness,
                    currentWeights = w,
                    bestWeights = bestW,
                    adamM = adamM,
                    adamV = adamV,
                };
                File.WriteAllText(ckptPath, JsonSerializer.Serialize(ckOut, JsonPretty), new UTF8Encoding(false));
            }

            Console.WriteLine($"Antithetic ES learned policy complete -> {bestPath}");
            return 0;
        }

        private static List<ArenaEvalStats> EvaluatePopulationBatch(
            List<BotPolicyConfig> cands,
            List<OpponentSpec> archive,
            int arenaMatchesPerCand,
            int mechEnc,
            int threads,
            int seedBase,
            out double mechWallSec)
        {
            int pairCount = Math.Max(1, (arenaMatchesPerCand + 1) / 2);
            int matchesPerCand = pairCount * 2;
            var allArenaConfigs = new List<BatchSimConfig>(cands.Count * matchesPerCand);
            var cfgOwnerCand = new List<int>(cands.Count * matchesPerCand);
            var cfgCandIsBlue = new List<bool>(cands.Count * matchesPerCand);

            for (int ci = 0; ci < cands.Count; ci++)
            {
                BotPolicyConfig candPol = cands[ci];
                for (int p = 0; p < pairCount; p++)
                {
                    OpponentSpec opp = archive[p % archive.Count];
                    RosterPresetKind pk = (p & 1) == 0
                        ? RosterPresetKind.SixVsSixAsymmetricMirrored
                        : RosterPresetKind.SixVsSixMirrored;
                    int s = seedBase + p;

                    allArenaConfigs.Add(new BatchSimConfig
                    {
                        label = $"c{ci}_p{p}_A",
                        seed = s,
                        matchMode = MatchModeId.SylvanMeridian_6v6,
                        presetKind = pk,
                        swapSides = false,
                        referenceMoveSpeed = 2.40f,
                        difficulty = BotDifficulty.Advanced,
                        brainKind = BotBrainKind.V060,
                        redBrainOverride = opp.brain,
                        redDifficultyOverride = BotDifficulty.Advanced,
                        bluePolicy = candPol,
                        redPolicy = opp.policy,
                        personalityVariation = true,
                        maxMatchMinutes = 80f,
                        enableAnomalyTracking = true,
                    });
                    cfgOwnerCand.Add(ci);
                    cfgCandIsBlue.Add(true);

                    allArenaConfigs.Add(new BatchSimConfig
                    {
                        label = $"c{ci}_p{p}_B",
                        seed = s,
                        matchMode = MatchModeId.SylvanMeridian_6v6,
                        presetKind = pk,
                        swapSides = false,
                        referenceMoveSpeed = 2.40f,
                        difficulty = BotDifficulty.Advanced,
                        brainKind = opp.brain,
                        redBrainOverride = BotBrainKind.V060,
                        redDifficultyOverride = BotDifficulty.Advanced,
                        bluePolicy = opp.policy,
                        redPolicy = candPol,
                        personalityVariation = true,
                        maxMatchMinutes = 80f,
                        enableAnomalyTracking = true,
                    });
                    cfgOwnerCand.Add(ci);
                    cfgCandIsBlue.Add(false);
                }
            }

            var swA = Stopwatch.StartNew();
            List<MatchSimResult> arenaResults = LaneMatchSimulator.RunBatchParallel(allArenaConfigs, threads);
            swA.Stop();

            var perCandRes = new List<MatchSimResult>[cands.Count];
            var perCandSide = new List<bool>[cands.Count];
            for (int ci = 0; ci < cands.Count; ci++)
            {
                perCandRes[ci] = new List<MatchSimResult>(matchesPerCand);
                perCandSide[ci] = new List<bool>(matchesPerCand);
            }
            for (int m = 0; m < arenaResults.Count; m++)
            {
                int ci = cfgOwnerCand[m];
                perCandRes[ci].Add(arenaResults[m]);
                perCandSide[ci].Add(cfgCandIsBlue[m]);
            }

            var swM = Stopwatch.StartNew();
            var finalStats = new List<ArenaEvalStats>(cands.Count);
            for (int ci = 0; ci < cands.Count; ci++)
            {
                ArenaEvalStats st = AggregateArenaStats(
                    $"cand_{ci}", "V060", "Archive",
                    perCandRes[ci], perCandSide[ci], swA.Elapsed.TotalSeconds / Math.Max(1, cands.Count));

                MechanicalBenchmarkReport mechRep = LaneMechanicalBenchmarks.RunAllScenarios(
                    Math.Max(4, mechEnc), seedBase + 500, BotBrainKind.V060, BotDifficulty.Expert, threads, cands[ci], null);
                st.mechOverall = mechRep.overallCompositeScore;

                double finishRate = (st.wins + st.losses) / (double)Math.Max(1, st.matches);
                double structQuality = Math.Clamp(0.5 + st.avgStructDiff / 16.0, 0.0, 1.0);
                double macroQuality = 0.50 * finishRate + 0.50 * structQuality;
                double critPerMatch = st.criticalAnomalies / (double)Math.Max(1, st.matches);
                double warnPerMatch = st.warningAnomalies / (double)Math.Max(1, st.matches);
                double critPenalty = 0.25 * critPerMatch;
                double warnPenalty = 0.12 * Math.Min(2.0, warnPerMatch / 12.0);
                st.passedCompetenceGates = st.criticalAnomalies == 0 && st.timeouts == 0;

                st.fitness = 0.50 * st.winRate
                           + 0.25 * (st.mechOverall / 100.0)
                           + 0.15 * macroQuality
                           - critPenalty
                           - warnPenalty;
                finalStats.Add(st);
            }
            swM.Stop();
            mechWallSec = swM.Elapsed.TotalSeconds;
            return finalStats;
        }

        internal static bool IsHardCriticalBug(AnomalyKind kind)
        {
            switch (kind)
            {
                case AnomalyKind.InvalidNumericState:
                case AnomalyKind.IllegalTerrainPosition:
                case AnomalyKind.BrokenDamageAttribution:
                case AnomalyKind.FailedObjectiveResolution:
                case AnomalyKind.NonFinishingMatch:
                case AnomalyKind.InvalidMinionOrMonsterState:
                case AnomalyKind.InvalidProjectileBehavior:
                case AnomalyKind.InvalidStructureTargeting:
                case AnomalyKind.InvalidSummonOrObstacleState:
                case AnomalyKind.UnexpectedEntityAccumulation:
                case AnomalyKind.UnusedAbilities:
                    return true;
                default:
                    return false;
            }
        }

        internal static void ComputeWilson95Ci(double wins, int total, out double low, out double high)
        {
            if (total <= 0) { low = 0.0; high = 1.0; return; }
            const double z = 1.95996398454;
            double n = total;
            double p = Math.Clamp(wins / n, 0.0, 1.0);
            double denom = 1.0 + z * z / n;
            double center = (p + z * z / (2.0 * n)) / denom;
            double half = (z * Math.Sqrt((p * (1.0 - p) + z * z / (4.0 * n)) / n)) / denom;
            low = Math.Max(0.0, center - half);
            high = Math.Min(1.0, center + half);
        }

        internal static double MeasureDecisionChangePct(
            BotPolicyConfig candWithMl, BotPolicyConfig oppCfg, BotBrainKind oppBrain,
            int probeMatches, int threads, int seedStart)
        {
            if (candWithMl == null || !candWithMl.enableLearnedModel || candWithMl.learnedModel == null) return 0.0;
            int count = Math.Max(2, probeMatches);
            var sinks = new BotTrajectorySink[count];
            var cfgs = new List<BatchSimConfig>(count);
            for (int k = 0; k < count; k++)
            {
                bool candIsBlue = (k & 1) == 0;
                var sink = new BotTrajectorySink { TrackBothTeams = false, TrackedTeam = candIsBlue ? LaneTeam.Blue : LaneTeam.Red };
                sinks[k] = sink;
                BotPolicyConfig pol = candWithMl.Clone();
                pol.ppoExplorationTemp = 0f;
                pol.SetTrajectorySink(sink);
                cfgs.Add(new BatchSimConfig
                {
                    label = $"dchg_{k}",
                    seed = seedStart + k,
                    matchMode = MatchModeId.SylvanMeridian_6v6,
                    presetKind = (k & 2) == 0 ? RosterPresetKind.SixVsSixAsymmetricMirrored : RosterPresetKind.SixVsSixMirrored,
                    referenceMoveSpeed = 2.40f,
                    difficulty = BotDifficulty.Advanced,
                    brainKind = candIsBlue ? BotBrainKind.V060 : oppBrain,
                    redBrainOverride = candIsBlue ? oppBrain : BotBrainKind.V060,
                    redDifficultyOverride = BotDifficulty.Advanced,
                    bluePolicy = candIsBlue ? pol : oppCfg,
                    redPolicy = candIsBlue ? oppCfg : pol,
                    personalityVariation = true,
                    maxMatchMinutes = 25f,
                    enableAnomalyTracking = false,
                });
            }
            if (threads > 1) LaneMatchSimulator.RunBatchParallel(cfgs, threads);
            else LaneMatchSimulator.RunBatch(cfgs);

            long totalEval = 0, flipped = 0;
            for (int k = 0; k < sinks.Length; k++)
            {
                totalEval += sinks[k].TotalEvaluatedMacroDecisions;
                flipped += sinks[k].LearnedFlippedMacroDecisions;
            }
            return totalEval > 0 ? (100.0 * flipped / totalEval) : 0.0;
        }

        internal static ArenaEvalStats AggregateArenaStats(
            string label,
            string blueName,
            string redName,
            List<MatchSimResult> results,
            List<bool> candIsBlue,
            double wallSec)
        {
            int wins = 0, losses = 0, timeouts = 0, winsBlue = 0, winsRed = 0;
            double sumDur = 0.0, sumGoldDiff = 0.0, sumKillDiff = 0.0, sumObjDiff = 0.0, sumStructDiff = 0.0;
            int totalAnom = 0, critAnom = 0, candHardCrit = 0, candTotalAnom = 0, oppTotalAnom = 0;

            for (int i = 0; i < results.Count; i++)
            {
                MatchSimResult m = results[i];
                bool cBlue = candIsBlue[i];
                string candTeamStr = cBlue ? "Blue" : "Red";
                sumDur += m.matchDurationSeconds / 60.0;

                int cGold = cBlue ? m.blueGoldTotal : m.redGoldTotal;
                int oGold = cBlue ? m.redGoldTotal : m.blueGoldTotal;
                int cKills = cBlue ? m.blueKills : m.redKills;
                int oKills = cBlue ? m.redKills : m.blueKills;
                int cObj = cBlue ? (m.blueSiegeCaptures + m.blueProsperityCaptures) : (m.redSiegeCaptures + m.redProsperityCaptures);
                int oObj = cBlue ? (m.redSiegeCaptures + m.redProsperityCaptures) : (m.blueSiegeCaptures + m.blueProsperityCaptures);
                int cStruct = cBlue ? m.blueTowersDestroyed : m.redTowersDestroyed;
                int oStruct = cBlue ? m.redTowersDestroyed : m.blueTowersDestroyed;

                sumGoldDiff += (cGold - oGold);
                sumKillDiff += (cKills - oKills);
                sumObjDiff += (cObj - oObj);
                sumStructDiff += (cStruct - oStruct);

                if (m.completedVictory)
                {
                    bool won = (cBlue && m.winnerTeam == 0) || (!cBlue && m.winnerTeam == 1);
                    if (won)
                    {
                        wins++;
                        if (cBlue) winsBlue++; else winsRed++;
                    }
                    else
                    {
                        losses++;
                    }
                }
                else
                {
                    timeouts++;
                }

                if (m.anomalies != null && m.anomalies.Length > 0)
                {
                    Dictionary<int, string> actorTeam = null;
                    if (m.heroResults != null && m.heroResults.Length > 0)
                    {
                        actorTeam = new Dictionary<int, string>(m.heroResults.Length);
                        for (int h = 0; h < m.heroResults.Length; h++)
                        {
                            actorTeam[m.heroResults[h].actorHeroId] = m.heroResults[h].team ?? string.Empty;
                        }
                    }

                    totalAnom += m.anomalies.Length;
                    for (int a = 0; a < m.anomalies.Length; a++)
                    {
                        AnomalyRecord rec = m.anomalies[a];
                        if (rec.severity == AnomalySeverity.Critical) critAnom++;

                        bool attrCand = false;
                        bool attrOpp = false;
                        if (rec.heroActorId > 0 && actorTeam != null && actorTeam.TryGetValue(rec.heroActorId, out string tStr))
                        {
                            if (string.Equals(tStr, candTeamStr, StringComparison.OrdinalIgnoreCase)) attrCand = true;
                            else if (!string.IsNullOrEmpty(tStr)) attrOpp = true;
                        }
                        else
                        {
                            // Global match-level anomalies count once toward match integrity
                            attrCand = true;
                        }

                        if (attrCand)
                        {
                            candTotalAnom++;
                            if (IsHardCriticalBug(rec.kind)) candHardCrit++;
                        }
                        else if (attrOpp)
                        {
                            oppTotalAnom++;
                        }
                    }
                }
            }

            int n = Math.Max(1, results.Count);
            double wr = (wins + 0.5 * timeouts) / n;
            double avgDur = sumDur / n;
            double totalHours = Math.Max(0.01, sumDur / 60.0);
            ComputeWilson95Ci(wins + 0.5 * timeouts, results.Count, out double ciLow, out double ciHigh);

            return new ArenaEvalStats
            {
                label = label,
                blueName = blueName,
                redName = redName,
                matches = results.Count,
                wins = wins,
                losses = losses,
                timeouts = timeouts,
                winsAsBlue = winsBlue,
                winsAsRed = winsRed,
                winRate = wr,
                avgDurationMin = avgDur,
                avgGoldDiff = sumGoldDiff / n,
                avgKillDiff = sumKillDiff / n,
                avgObjDiff = sumObjDiff / n,
                avgStructDiff = sumStructDiff / n,
                totalAnomalies = totalAnom,
                criticalAnomalies = critAnom,
                warningAnomalies = Math.Max(0, totalAnom - critAnom),
                candHardCriticals = candHardCrit,
                candTotalAnomalies = candTotalAnom,
                oppTotalAnomalies = oppTotalAnom,
                candAnomPerMatchHour = candTotalAnom / totalHours,
                winRateCiLow = ciLow,
                winRateCiHigh = ciHigh,
                passedCompetenceGates = timeouts == 0 && candHardCrit == 0 && avgDur <= 70.0,
                wallSec = wallSec,
            };
        }

        public static int RunControlledAblationEval(
            string label,
            BotPolicyConfig candWithMl,
            BotPolicyConfig candNoMl,
            BotPolicyConfig baselineStage2C,
            int matches,
            int threads,
            int seedStart,
            string outDir)
        {
            Directory.CreateDirectory(outDir);
            BotPolicyConfig mlCfg = candWithMl.Clone();
            mlCfg.ppoExplorationTemp = 0f;
            BotPolicyConfig noMlCfg = candNoMl.Clone();
            noMlCfg.enableLearnedModel = false;
            noMlCfg.learnedModel = null;
            noMlCfg.ppoExplorationTemp = 0f;
            BotPolicyConfig baseCfg = baselineStage2C.Clone();
            baseCfg.ppoExplorationTemp = 0f;

            double decChangePct = MeasureDecisionChangePct(mlCfg, noMlCfg, BotBrainKind.V060, Math.Min(8, matches), threads, seedStart + 900);

            ArenaEvalStats mlVsNoMl = RunPairedArenaEval(
                $"{label}_ML_vs_NoML", BotBrainKind.V060, BotDifficulty.Advanced, mlCfg,
                BotBrainKind.V060, BotDifficulty.Advanced, noMlCfg,
                matches, threads, seedStart, Path.Combine(outDir, "arm_ml_vs_noml"));
            mlVsNoMl.decisionChangePct = decChangePct;

            ArenaEvalStats mlVsStage2C = RunPairedArenaEval(
                $"{label}_ML_vs_Stage2C", BotBrainKind.V060, BotDifficulty.Advanced, mlCfg,
                BotBrainKind.V060, BotDifficulty.Advanced, baseCfg,
                matches, threads, seedStart + 1000, Path.Combine(outDir, "arm_ml_vs_stage2c"));
            mlVsStage2C.decisionChangePct = decChangePct;

            ArenaEvalStats noMlVsStage2C = RunPairedArenaEval(
                $"{label}_NoML_vs_Stage2C", BotBrainKind.V060, BotDifficulty.Advanced, noMlCfg,
                BotBrainKind.V060, BotDifficulty.Advanced, baseCfg,
                matches, threads, seedStart + 2000, Path.Combine(outDir, "arm_noml_vs_stage2c"));

            var report = new { label, decisionChangePct = decChangePct, mlVsNoMl, mlVsStage2C, noMlVsStage2C };
            File.WriteAllText(Path.Combine(outDir, "ablation_report.json"), JsonSerializer.Serialize(report, JsonPretty), new UTF8Encoding(false));

            string fmt(string arm, ArenaEvalStats s) =>
                $"  {arm,-26} | WR={s.winRate * 100.0,5:F1}% (95%CI [{s.winRateCiLow * 100.0:F1}%,{s.winRateCiHigh * 100.0:F1}%]) | {s.wins}W-{s.losses}L-{s.timeouts}T (B={s.winsAsBlue} R={s.winsAsRed}) | Gold={s.avgGoldDiff:+0;-0;0} Struct={s.avgStructDiff:+0.0;-0.0;0.0} Dur={s.avgDurationMin:0.0}m | CandHardCrit={s.candHardCriticals} CandAnom/h={s.candAnomPerMatchHour:F1} OppAnom={s.oppTotalAnomalies} Gate={s.passedCompetenceGates}";

            string summary =
                $"=== Controlled ML Ablation Evaluation: {label} (N={matches}/arm, DecChange={decChangePct:F2}%) ===\n" +
                fmt("ML vs SameBase_NoML", mlVsNoMl) + "\n" +
                fmt("ML vs Stage2C", mlVsStage2C) + "\n" +
                fmt("SameBase_NoML vs Stage2C", noMlVsStage2C) + "\n";

            File.WriteAllText(Path.Combine(outDir, "ablation_summary.txt"), summary, new UTF8Encoding(false));
            Console.WriteLine(summary);
            return 0;
        }

        private static float[] Normalize(float[] raw)
        {
            float[] norm = new float[BotPolicyParams.ParameterCount];
            for (int d = 0; d < norm.Length; d++)
            {
                float span = Mathf.Max(1e-5f, ParamMax[d] - ParamMin[d]);
                norm[d] = Mathf.Clamp01((raw[d] - ParamMin[d]) / span);
            }
            return norm;
        }

        private static float[] Denormalize(float[] norm)
        {
            float[] raw = new float[BotPolicyParams.ParameterCount];
            for (int d = 0; d < raw.Length; d++)
            {
                raw[d] = Mathf.Lerp(ParamMin[d], ParamMax[d], Mathf.Clamp01(norm[d]));
            }
            return raw;
        }

        private static float[] BuildLogRankWeights(int pop)
        {
            int mu = Math.Max(2, pop / 2);
            float[] raw = new float[pop];
            double sum = 0.0;
            for (int i = 0; i < pop; i++)
            {
                if (i < mu)
                {
                    raw[i] = (float)(Math.Log(mu + 0.5) - Math.Log(i + 1.0));
                    sum += raw[i];
                }
            }
            for (int i = 0; i < pop; i++) raw[i] = (float)(raw[i] / Math.Max(1e-6, sum));
            return raw;
        }

        private static float NextGaussian(ref uint s)
        {
            double u1 = Math.Max(1e-6, NextUnit(ref s));
            double u2 = NextUnit(ref s);
            return (float)(Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2));
        }

        private static double NextUnit(ref uint s)
        {
            s ^= s << 13;
            s ^= s >> 17;
            s ^= s << 5;
            return (s & 0x00FFFFFFu) / 16777216.0;
        }
    }
}
