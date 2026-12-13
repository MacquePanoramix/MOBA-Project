using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Moba.LaneSlice;
using UnityEngine;

namespace MobaSimCli
{
    internal static class Program
    {
        private static readonly JsonSerializerOptions JsonPretty = new JsonSerializerOptions
        {
            IncludeFields = true,
            WriteIndented = true,
            NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        };

        private sealed class QaCheckpoint
        {
            public int completedCount;
            public int totalCount;
            public List<MatchSimResult> matches = new List<MatchSimResult>();
        }

        public static int Main(string[] args)
        {
            CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
            CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.InvariantCulture;

            PreloadSylvanMap();

            if (args.Length == 0)
            {
                PrintHelp();
                return 0;
            }

            string cmd = args[0].ToLowerInvariant();
            switch (cmd)
            {
                case "parity":
                    return CmdParity();
                case "parity-probe":
                    return CmdParityProbe();
                case "bench-throughput":
                    return CmdBenchThroughput(args);
                case "qa-batch":
                    return CmdQaBatch(args);
                case "replay-slice":
                    return CmdReplaySlice(args);
                case "train-scenarios":
                    return CmdTrainScenarios(args);
                case "arena-eval":
                    return CmdArenaEval(args);
                case "eval-shop-ab":
                    return CmdEvalShopAb(args);
                case "eval-teachers":
                    return CmdEvalTeachers(args);
                case "optimize-ai":
                    return CmdOptimizeAi(args);
                case "train-learned-policy":
                    return CmdTrainLearnedPolicy(args);
                case "verify-fow":
                    return CmdVerifyFoW();
                case "curriculum-run":
                    return CmdCurriculumRun(args);
                case "league-eval":
                    return CmdLeagueEval(args);
                case "league-cmaes":
                    return CmdLeagueCmaEs(args);
                case "distill-policy":
                    return CmdDistillPolicy(args);
                case "train-ppo":
                    return CmdTrainPpo(args);
                case "train-campaign":
                    return CmdTrainCampaign(args);
                case "audit-rl":
                    return CmdAuditRl();
                case "ablation-eval":
                    return CmdAblationEval(args);
                case "grand-campaign":
                    return CmdGrandCampaign(args);
                case "audit-v4":
                    return CmdAuditV4();
                case "screen-rewards":
                    return CmdScreenRewards(args);
                case "academy-campaign":
                    return CmdAcademyCampaign(args);
                case "adapt-patch":
                    return CmdAdaptPatch(args);
                default:
                    Console.Error.WriteLine($"Unknown subcommand: {args[0]}");
                    PrintHelp();
                    return 1;
            }
        }

        private static void PreloadSylvanMap()
        {
            string jsonPath = Resources.FindResourceJson(Path.Combine("Maps", "sylvan_meridian_v2.json"));
            if (jsonPath == null)
            {
                throw new FileNotFoundException("Could not locate prototype/Assets/LaneSlice/Resources/Maps/sylvan_meridian_v2.json");
            }
            LaneMapDefinition.SetCachedSylvanMeridianV2Json(File.ReadAllText(jsonPath));
        }

        private static void PrintHelp()
        {
            Console.WriteLine("MobaSimCli subcommands:");
            Console.WriteLine("  parity");
            Console.WriteLine("  bench-throughput --matches N --threads 1,4,8,12 [--brain v060|v050|legacy] [--max-mins 95]");
            Console.WriteLine("  qa-batch --matches N --threads T --preset asym|mirrored|mixed --brain v060|v050|legacy --diff advanced|expert --seed-start S [--policy p.json] [--learned m.json] --out <dir>");
            Console.WriteLine("  replay-slice --seed S --preset asym|mirrored|asymswap --brain v060|v050|legacy --diff advanced|expert --from-sec A --to-sec B --hero-id H --out <file>");
            Console.WriteLine("  train-scenarios --encounters N --threads T --brain v060|v050|legacy --diff beginner|intermediate|advanced|expert --seed-start S [--policy p.json] [--learned m.json] --out <dir>");
            Console.WriteLine("  arena-eval --blue v060|v050|legacy --red v050|legacy|v060 [--blue-diff D] [--red-diff D] [--blue-stage2-baseline] [--red-stage2-baseline] [--blue-adaptive-shop true|false] [--red-adaptive-shop true|false] [--blue-shop-explore true|false] [--red-shop-explore true|false] [--blue-teacher K] [--red-teacher K] --matches N --threads T --seed-start S --out <dir>");
            Console.WriteLine("  eval-shop-ab --matches N --threads T --seed-start S --out <dir>");
            Console.WriteLine("  eval-teachers --matches N --threads T --seed-start S --out <dir>");
            Console.WriteLine("  optimize-ai --generations G --pop P --mech-enc M --arena-matches A --threads T --seed-start S --out <dir>");
            Console.WriteLine("  train-learned-policy --base-policy p.json --iterations I --pairs K --mech-enc M --arena-matches A --threads T --seed-start S --out <dir>");
            Console.WriteLine("  verify-fow");
            Console.WriteLine("  curriculum-run [--policy p.json] [--learned m.json] --encounters E --matches M --threads T --seed-start S --out <dir>");
            Console.WriteLine("  league-eval [--extra-id ID] [--extra-policy p.json] [--extra-learned m.json] --rounds R --threads T --seed-start S --out <dir>");
            Console.WriteLine("  league-cmaes --generations G --pop P --mech-enc M --arena-matches A --threads T --seed-start S --out <dir>");
            Console.WriteLine("  distill-policy [--init-policy p.json] --matches N --epochs E --threads T --seed-start S --out <dir>");
            Console.WriteLine("  train-ppo [--init-policy p.json] [--init-learned m.json] --iterations I --rollouts R --eval-matches M --epochs E --threads T --seed-start S --out <dir>");
            Console.WriteLine("  train-campaign [--cma-gens G] [--cma-pop P] [--cma-matches C] [--distill-matches D] [--distill-epochs E] [--ppo-iters I] [--ppo-rollouts R] [--ppo-eval M] [--ppo-epochs K] [--gate-matches N] --threads T --seed-start S --out <dir>");
            Console.WriteLine("  audit-v4");
            Console.WriteLine("  screen-rewards [--policy p.json] [--learned m.json] [--threads T] [--smoke] --out <dir>");
            Console.WriteLine("  academy-campaign [--threads T] [--max-hours H] [--disk-cap-gb G] [--smoke] [--seed-policy p.json] [--seed-learned m.json] --out <dir>");
            Console.WriteLine("  adapt-patch [--model m.json] [--policy p.json] [--execute] [--threads T] --out <dir>");
        }

        private static int CmdParityProbe()
        {
            Console.WriteLine(LaneMatchSimulator.BuildParityProbeReport());
            return 0;
        }

        private static int CmdParity()
        {
            var configs = new List<BatchSimConfig>
            {
                new BatchSimConfig
                {
                    label = "parity_stage6_1lane_6101",
                    seed = 6101,
                    matchMode = MatchModeId.Standard_OneLane,
                    presetKind = RosterPresetKind.OneVsOne,
                    referenceMoveSpeed = 2.67f,
                    difficulty = BotDifficulty.Advanced,
                    brainKind = BotBrainKind.V050,
                    personalityVariation = true,
                    maxMatchMinutes = 75f,
                    enableAnomalyTracking = false,
                },
                new BatchSimConfig
                {
                    label = "parity_stage7_mirrored_5001",
                    seed = 5001,
                    matchMode = MatchModeId.SylvanMeridian_6v6,
                    presetKind = RosterPresetKind.SixVsSixMirrored,
                    referenceMoveSpeed = 2.40f,
                    difficulty = BotDifficulty.Advanced,
                    brainKind = BotBrainKind.V050,
                    personalityVariation = true,
                    maxMatchMinutes = 95f,
                    enableAnomalyTracking = false,
                },
                new BatchSimConfig
                {
                    label = "parity_stage7_asym_5002",
                    seed = 5002,
                    matchMode = MatchModeId.SylvanMeridian_6v6,
                    presetKind = RosterPresetKind.SixVsSixAsymmetricMirrored,
                    referenceMoveSpeed = 2.40f,
                    difficulty = BotDifficulty.Advanced,
                    brainKind = BotBrainKind.V050,
                    personalityVariation = true,
                    maxMatchMinutes = 95f,
                    enableAnomalyTracking = false,
                },
            };

            List<MatchSimResult> results = LaneMatchSimulator.RunBatch(configs);
            Console.WriteLine("=== MobaSimCli Unity Parity Report ===");
            foreach (MatchSimResult r in results)
            {
                Console.WriteLine(
                    $"{r.label}: Victory={r.completedVictory} Winner={r.winnerName} " +
                    $"Clock={r.matchDurationSeconds / 60f:0.0}m ({r.matchDurationSeconds:0.00}s) Ticks={r.totalTicks} " +
                    $"Kills={r.blueKills}v{r.redKills} Gold={r.blueGoldTotal}v{r.redGoldTotal} " +
                    $"Structs={r.blueTowersDestroyed}v{r.redTowersDestroyed} ms/tick={r.msPerTick:0.000}");
            }
            return 0;
        }

        private static int CmdBenchThroughput(string[] args)
        {
            int matches = ParseIntArg(args, "--matches", 12);
            string threadsStr = ParseStrArg(args, "--threads", "1,4,8,12");
            BotBrainKind brain = ParseBrain(ParseStrArg(args, "--brain", "v050"));
            float maxMins = ParseFloatArg(args, "--max-mins", 95f);

            string[] parts = threadsStr.Split(',', StringSplitOptions.RemoveEmptyEntries);
            var threadCounts = new List<int>();
            foreach (string p in parts)
            {
                if (int.TryParse(p.Trim(), out int t)) threadCounts.Add(Math.Max(1, Math.Min(24, t)));
            }
            if (threadCounts.Count == 0) threadCounts.Add(1);

            var configs = new List<BatchSimConfig>(matches);
            for (int i = 0; i < matches; i++)
            {
                configs.Add(new BatchSimConfig
                {
                    label = $"bench_{brain}_{i}",
                    seed = 8001 + i,
                    matchMode = MatchModeId.SylvanMeridian_6v6,
                    presetKind = (i & 1) == 0 ? RosterPresetKind.SixVsSixAsymmetricMirrored : RosterPresetKind.SixVsSixMirrored,
                    swapSides = (i % 4) >= 2,
                    referenceMoveSpeed = 2.40f,
                    difficulty = BotDifficulty.Advanced,
                    brainKind = brain,
                    personalityVariation = true,
                    maxMatchMinutes = maxMins,
                    enableAnomalyTracking = true,
                });
            }

            Console.WriteLine($"=== MobaSimCli Throughput Benchmark ({matches} full 6v6 Sylvan matches | Brain={brain} maxMins={maxMins:0.0}) ===");
            double singleThreadWallSec = 0;
            foreach (int t in threadCounts)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                var sw = Stopwatch.StartNew();
                List<MatchSimResult> res = t <= 1
                    ? LaneMatchSimulator.RunBatch(configs)
                    : LaneMatchSimulator.RunBatchParallel(configs, t);
                sw.Stop();

                long totalTicks = 0;
                int wins = 0;
                foreach (MatchSimResult r in res)
                {
                    totalTicks += r.totalTicks;
                    if (r.completedVictory) wins++;
                }
                double wallSec = sw.Elapsed.TotalSeconds;
                if (t == 1 || singleThreadWallSec <= 0) singleThreadWallSec = wallSec;
                double msPerSimTickWall = sw.Elapsed.TotalMilliseconds / Math.Max(1, totalTicks);
                double matchesPerMin = matches / Math.Max(0.0001, wallSec / 60.0);
                double speedupVs1T = singleThreadWallSec / Math.Max(0.0001, wallSec);
                double speedupVsMono = 2.50 / Math.Max(0.0001, msPerSimTickWall);
                double peakMb = Process.GetCurrentProcess().PeakWorkingSet64 / (1024.0 * 1024.0);

                Console.WriteLine(
                    $"Threads={t,2} | Wall={wallSec:0.00}s | Ticks={totalTicks} | EffectiveWallMs/Tick={msPerSimTickWall:0.000} | " +
                    $"Speed={matchesPerMin:0.0} matches/min | SpeedupVs1T={speedupVs1T:0.00}x | SpeedupVsUnityMono={speedupVsMono:0.0}x | " +
                    $"Victories={wins}/{matches} | PeakRAM={peakMb:0.0} MB");
            }
            return 0;
        }

        private static int CmdQaBatch(string[] args)
        {
            int matches = ParseIntArg(args, "--matches", 24);
            int threads = ParseIntArg(args, "--threads", 12);
            string presetMode = ParseStrArg(args, "--preset", "mixed").ToLowerInvariant();
            BotBrainKind brain = ParseBrain(ParseStrArg(args, "--brain", "v050"));
            BotDifficulty diff = ParseDiff(ParseStrArg(args, "--diff", "advanced"));
            int seedStart = ParseIntArg(args, "--seed-start", 6001);
            float maxMins = ParseFloatArg(args, "--max-mins", 95f);
            string policyPath = ParseStrArg(args, "--policy", string.Empty);
            string learnedPath = ParseStrArg(args, "--learned", string.Empty);
            BotPolicyConfig customPolicy = !string.IsNullOrEmpty(policyPath) || !string.IsNullOrEmpty(learnedPath)
                ? BotOptimizer.BuildPolicyConfig(policyPath, learnedPath)
                : null;
            string outDir = ParseStrArg(args, "--out", Path.Combine("prototype", "Artifacts", "qa_batch"));

            Directory.CreateDirectory(outDir);
            string ckptPath = Path.Combine(outDir, "checkpoint.json");

            var ckpt = File.Exists(ckptPath)
                ? (JsonSerializer.Deserialize<QaCheckpoint>(File.ReadAllText(ckptPath), JsonPretty) ?? new QaCheckpoint())
                : new QaCheckpoint { totalCount = matches };
            ckpt.totalCount = matches;

            int already = Math.Min(ckpt.completedCount, ckpt.matches.Count);
            if (already > 0)
            {
                Console.WriteLine($"Resuming qa-batch from checkpoint: {already}/{matches} matches already done.");
            }

            var allConfigs = new List<BatchSimConfig>(matches);
            for (int i = 0; i < matches; i++)
            {
                RosterPresetKind pk = presetMode == "mirrored"
                    ? RosterPresetKind.SixVsSixMirrored
                    : (presetMode == "asym"
                        ? RosterPresetKind.SixVsSixAsymmetricMirrored
                        : ((i & 1) == 0 ? RosterPresetKind.SixVsSixAsymmetricMirrored : RosterPresetKind.SixVsSixMirrored));
                bool swap = presetMode == "mixed" ? (i % 4) >= 2 : (i % 2 == 1);
                allConfigs.Add(new BatchSimConfig
                {
                    label = $"qa_{brain}_{diff}_{i + 1}_{seedStart + i}",
                    seed = seedStart + i,
                    matchMode = MatchModeId.SylvanMeridian_6v6,
                    presetKind = pk,
                    swapSides = swap,
                    referenceMoveSpeed = 2.40f,
                    difficulty = diff,
                    brainKind = brain,
                    bluePolicy = customPolicy,
                    redPolicy = customPolicy,
                    personalityVariation = true,
                    maxMatchMinutes = maxMins,
                    enableAnomalyTracking = true,
                });
            }

            int chunkSize = Math.Max(threads, 12);
            var sw = Stopwatch.StartNew();
            for (int start = already; start < matches; start += chunkSize)
            {
                int count = Math.Min(chunkSize, matches - start);
                var slice = allConfigs.GetRange(start, count);
                List<MatchSimResult> chunkRes = LaneMatchSimulator.RunBatchParallel(slice, threads);
                ckpt.matches.AddRange(chunkRes);
                ckpt.completedCount = ckpt.matches.Count;
                File.WriteAllText(ckptPath, JsonSerializer.Serialize(ckpt, JsonPretty), new UTF8Encoding(false));
                Console.WriteLine($"Completed chunk {ckpt.completedCount}/{matches} ({sw.Elapsed.TotalSeconds:0.0}s)...");
            }
            sw.Stop();

            LaneMatchSimulator.ExportCsv(
                ckpt.matches,
                Path.Combine(outDir, "matches.csv"),
                Path.Combine(outDir, "heroes.csv"));

            var allAnomalies = new List<AnomalyRecord>();
            var countsByKind = new Dictionary<AnomalyKind, int>();
            int blueWins = 0, redWins = 0, timeouts = 0;
            double sumDurMin = 0.0;
            foreach (MatchSimResult m in ckpt.matches)
            {
                if (m.completedVictory)
                {
                    if (m.winnerTeam == 0) blueWins++;
                    else if (m.winnerTeam == 1) redWins++;
                }
                else timeouts++;
                sumDurMin += m.matchDurationSeconds / 60.0;

                if (m.anomalies != null)
                {
                    foreach (AnomalyRecord a in m.anomalies)
                    {
                        allAnomalies.Add(a);
                        countsByKind[a.kind] = countsByKind.TryGetValue(a.kind, out int c) ? c + 1 : 1;
                    }
                }
            }

            File.WriteAllText(Path.Combine(outDir, "anomalies.json"),
                JsonSerializer.Serialize(allAnomalies, JsonPretty), new UTF8Encoding(false));

            double peakMb = Process.GetCurrentProcess().PeakWorkingSet64 / (1024.0 * 1024.0);
            var sb = new StringBuilder();
            sb.AppendLine($"=== QA Batch Summary ({matches} matches | Brain={brain} Diff={diff} Threads={threads}) ===");
            sb.AppendLine($"WallTime={sw.Elapsed.TotalSeconds:0.00}s | PeakRAM={peakMb:0.0} MB");
            sb.AppendLine($"Results: Blue={blueWins} Red={redWins} Timeouts={timeouts} AvgDur={sumDurMin / Math.Max(1, ckpt.matches.Count):0.0}m");
            sb.AppendLine($"TotalAnomalies={allAnomalies.Count}");
            foreach (var kv in countsByKind)
            {
                sb.AppendLine($"  {kv.Key}: {kv.Value}");
            }
            string summary = sb.ToString();
            File.WriteAllText(Path.Combine(outDir, "summary.txt"), summary, new UTF8Encoding(false));
            Console.WriteLine(summary);
            return 0;
        }

        private static int CmdReplaySlice(string[] args)
        {
            int seed = ParseIntArg(args, "--seed", 6001);
            string pStr = ParseStrArg(args, "--preset", "asym").ToLowerInvariant();
            BotBrainKind brain = ParseBrain(ParseStrArg(args, "--brain", "v050"));
            BotDifficulty diff = ParseDiff(ParseStrArg(args, "--diff", "advanced"));
            float fromSec = ParseFloatArg(args, "--from-sec", 0f);
            float toSec = ParseFloatArg(args, "--to-sec", 30f);
            int heroId = ParseIntArg(args, "--hero-id", 0);
            string outPath = ParseStrArg(args, "--out", string.Empty);

            bool swap = pStr == "asymswap";
            RosterPresetKind pk = pStr == "mirrored" ? RosterPresetKind.SixVsSixMirrored : RosterPresetKind.SixVsSixAsymmetricMirrored;
            var cfg = new BatchSimConfig
            {
                seed = seed,
                matchMode = MatchModeId.SylvanMeridian_6v6,
                presetKind = pk,
                swapSides = swap,
                brainKind = brain,
                difficulty = diff,
                personalityVariation = true,
            };

            string sliceText = LaneMatchSimulator.ReplaySlice(cfg, fromSec, toSec, heroId);
            if (!string.IsNullOrEmpty(outPath))
            {
                string dir = Path.GetDirectoryName(outPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(outPath, sliceText, new UTF8Encoding(false));
                Console.WriteLine($"Wrote replay slice ({sliceText.Length} chars) -> {outPath}");
            }
            else
            {
                Console.WriteLine(sliceText);
            }
            return 0;
        }

        private static int CmdTrainScenarios(string[] args)
        {
            int encounters = ParseIntArg(args, "--encounters", 100);
            int threads = ParseIntArg(args, "--threads", 12);
            BotBrainKind brain = ParseBrain(ParseStrArg(args, "--brain", "v050"));
            BotDifficulty diff = ParseDiff(ParseStrArg(args, "--diff", "expert"));
            int seedStart = ParseIntArg(args, "--seed-start", 7001);
            string policyPath = ParseStrArg(args, "--policy", string.Empty);
            string learnedPath = ParseStrArg(args, "--learned", string.Empty);
            BotPolicyConfig customPolicy = !string.IsNullOrEmpty(policyPath) || !string.IsNullOrEmpty(learnedPath)
                ? BotOptimizer.BuildPolicyConfig(policyPath, learnedPath)
                : null;
            string outDir = ParseStrArg(args, "--out", Path.Combine("prototype", "Artifacts", "mech_bench"));

            Directory.CreateDirectory(outDir);
            MechanicalBenchmarkReport rep = LaneMechanicalBenchmarks.RunAllScenarios(encounters, seedStart, brain, diff, threads, customPolicy, null);
            string jsonPath = Path.Combine(outDir, "mech_report.json");
            string csvPath = Path.Combine(outDir, "mech_summary.csv");
            LaneMechanicalBenchmarks.ExportReport(rep, jsonPath, csvPath);

            double peakMb = Process.GetCurrentProcess().PeakWorkingSet64 / (1024.0 * 1024.0);
            Console.WriteLine($"=== 17 Mechanical Scenarios ({encounters}x17={encounters * 17} encounters | Brain={brain} Diff={diff} Threads={threads}) ===");
            Console.WriteLine($"Wall={rep.totalWallMs:0.0}ms | OverallComposite={rep.overallCompositeScore:0.00}/100 | PeakRAM={peakMb:0.0} MB");
            foreach (ScenarioSummary s in rep.scenarios)
            {
                Console.WriteLine($"  {s.name,-34} | {s.primaryLabel}={s.primaryScore,6:0.00} | {s.secondaryLabel}={s.secondaryScore,7:0.00} | {s.tertiaryLabel}={s.tertiaryScore,6:0.00} | Comp={s.compositeScore,5:0.00}");
            }
            return 0;
        }

        private static int CmdArenaEval(string[] args)
        {
            BotBrainKind blueBrain = ParseBrain(ParseStrArg(args, "--blue", "v060"));
            BotBrainKind redBrain = ParseBrain(ParseStrArg(args, "--red", "v050"));
            BotDifficulty blueDiff = ParseDiff(ParseStrArg(args, "--blue-diff", "advanced"));
            BotDifficulty redDiff = ParseDiff(ParseStrArg(args, "--red-diff", "advanced"));
            string bluePolicyPath = ParseStrArg(args, "--blue-policy", string.Empty);
            string redPolicyPath = ParseStrArg(args, "--red-policy", string.Empty);
            string blueLearnedPath = ParseStrArg(args, "--blue-learned", string.Empty);
            string redLearnedPath = ParseStrArg(args, "--red-learned", string.Empty);
            int matches = ParseIntArg(args, "--matches", 16);
            int threads = ParseIntArg(args, "--threads", 12);
            int seedStart = ParseIntArg(args, "--seed-start", 9101);
            float maxMins = ParseFloatArg(args, "--max-mins", 90f);
            string outDir = ParseStrArg(args, "--out", Path.Combine("prototype", "Artifacts", "arena_eval"));

            BotPolicyConfig bluePol = BuildArenaSidePolicy(args, blueBrain, "--blue", bluePolicyPath, blueLearnedPath);
            BotPolicyConfig redPol = BuildArenaSidePolicy(args, redBrain, "--red", redPolicyPath, redLearnedPath);

            BotOptimizer.RunPairedArenaEval(
                $"{blueBrain}_vs_{redBrain}", blueBrain, blueDiff, bluePol, redBrain, redDiff, redPol,
                matches, threads, seedStart, outDir, maxMins);
            return 0;
        }

        private static BotPolicyConfig BuildArenaSidePolicy(
            string[] args, BotBrainKind brain, string prefix, string policyPath, string learnedPath)
        {
            if (brain != BotBrainKind.V060 && string.IsNullOrEmpty(policyPath) && string.IsNullOrEmpty(learnedPath))
            {
                return null;
            }
            BotPolicyConfig cfg = (!string.IsNullOrEmpty(policyPath) || !string.IsNullOrEmpty(learnedPath))
                ? BotOptimizer.BuildPolicyConfig(policyPath, learnedPath)
                : (HasFlag(args, $"{prefix}-stage2-baseline") ? BotPolicyConfig.CreateStage2Baseline() : BotPolicyConfig.DefaultV060());

            string teacherStr = ParseStrArg(args, $"{prefix}-teacher", string.Empty);
            if (!string.IsNullOrEmpty(teacherStr) && Enum.TryParse(teacherStr, true, out BotSpecialistKind sk) && sk != BotSpecialistKind.None)
            {
                cfg = BotPolicyConfig.CreateSpecialistTeacher(sk);
            }
            string adShop = ParseStrArg(args, $"{prefix}-adaptive-shop", string.Empty);
            if (!string.IsNullOrEmpty(adShop) && bool.TryParse(adShop, out bool adVal)) cfg.enableAdaptiveShop = adVal;
            string expShop = ParseStrArg(args, $"{prefix}-shop-explore", string.Empty);
            if (!string.IsNullOrEmpty(expShop) && bool.TryParse(expShop, out bool expVal)) cfg.enableShopExploration = expVal;
            return cfg;
        }

        private static bool HasFlag(string[] args, string flag)
        {
            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private static int CmdEvalShopAb(string[] args)
        {
            int matches = ParseIntArg(args, "--matches", 12);
            int threads = ParseIntArg(args, "--threads", 8);
            int seedStart = ParseIntArg(args, "--seed-start", 9901);
            string outDir = ParseStrArg(args, "--out", Path.Combine("prototype", "Artifacts", "v060_stage2c_shop_ab"));
            return SpecialistTeachers.RunShopAbComparison(matches, seedStart, threads, outDir);
        }

        private static int CmdEvalTeachers(string[] args)
        {
            int matches = ParseIntArg(args, "--matches", 6);
            int threads = ParseIntArg(args, "--threads", 8);
            int seedStart = ParseIntArg(args, "--seed-start", 9961);
            string outDir = ParseStrArg(args, "--out", Path.Combine("prototype", "Artifacts", "v060_stage2c_teachers"));
            return SpecialistTeachers.RunTeacherEvaluation(matches, seedStart, threads, outDir);
        }

        private static int CmdOptimizeAi(string[] args)
        {
            int gens = ParseIntArg(args, "--generations", 6);
            int pop = ParseIntArg(args, "--pop", 6);
            int mechEnc = ParseIntArg(args, "--mech-enc", 10);
            int arenaMatches = ParseIntArg(args, "--arena-matches", 4);
            int threads = ParseIntArg(args, "--threads", 12);
            int seedStart = ParseIntArg(args, "--seed-start", 20001);
            string outDir = ParseStrArg(args, "--out", Path.Combine("prototype", "Artifacts", "v060_stage2_opt"));
            return BotOptimizer.CmdRunOptimizeAi(gens, pop, mechEnc, arenaMatches, threads, seedStart, outDir);
        }

        private static int CmdTrainLearnedPolicy(string[] args)
        {
            string basePolicy = ParseStrArg(args, "--base-policy", string.Empty);
            int iters = ParseIntArg(args, "--iterations", 5);
            int pairs = ParseIntArg(args, "--pairs", 5);
            int mechEnc = ParseIntArg(args, "--mech-enc", 10);
            int arenaMatches = ParseIntArg(args, "--arena-matches", 2);
            int threads = ParseIntArg(args, "--threads", 12);
            int seedStart = ParseIntArg(args, "--seed-start", 30001);
            string outDir = ParseStrArg(args, "--out", Path.Combine("prototype", "Artifacts", "v060_stage2_learned"));
            return BotOptimizer.CmdRunTrainLearnedPolicy(basePolicy, iters, pairs, mechEnc, arenaMatches, threads, seedStart, outDir);
        }

        private static int CmdVerifyFoW()
        {
            bool ok = RlPolicyTrainer.RunStrictFoWPurityAudit(out string rep);
            Console.WriteLine($"Strict FoW Zero-Cheat Audit: {(ok ? "PASS" : "FAIL")} | {rep}");
            return ok ? 0 : 1;
        }

        private static int CmdCurriculumRun(string[] args)
        {
            string policyPath = ParseStrArg(args, "--policy", string.Empty);
            string learnedPath = ParseStrArg(args, "--learned", string.Empty);
            BotPolicyConfig cfg = (!string.IsNullOrEmpty(policyPath) || !string.IsNullOrEmpty(learnedPath))
                ? BotOptimizer.BuildPolicyConfig(policyPath, learnedPath)
                : BotPolicyConfig.DefaultV060();
            int enc = ParseIntArg(args, "--encounters", 8);
            int matches = ParseIntArg(args, "--matches", 6);
            int threads = ParseIntArg(args, "--threads", 8);
            int seedStart = ParseIntArg(args, "--seed-start", 40001);
            string outDir = ParseStrArg(args, "--out", Path.Combine("prototype", "Artifacts", "v060_stage2d_curriculum"));
            return CurriculumAcademy.RunCurriculum(cfg, enc, matches, threads, seedStart, outDir);
        }

        private static int CmdLeagueEval(string[] args)
        {
            int rounds = ParseIntArg(args, "--rounds", 2);
            int threads = ParseIntArg(args, "--threads", 8);
            int seedStart = ParseIntArg(args, "--seed-start", 41001);
            string outDir = ParseStrArg(args, "--out", Path.Combine("prototype", "Artifacts", "v060_stage2d_league"));
            string extraId = ParseStrArg(args, "--extra-id", string.Empty);
            string extraPol = ParseStrArg(args, "--extra-policy", string.Empty);
            string extraLearned = ParseStrArg(args, "--extra-learned", string.Empty);
            return LeagueManager.RunLeagueEval(rounds, threads, seedStart, outDir, extraPol, extraLearned, extraId);
        }

        private static int CmdLeagueCmaEs(string[] args)
        {
            int gens = ParseIntArg(args, "--generations", 4);
            int pop = ParseIntArg(args, "--pop", 6);
            int mechEnc = ParseIntArg(args, "--mech-enc", 6);
            int arenaMatches = ParseIntArg(args, "--arena-matches", 6);
            int threads = ParseIntArg(args, "--threads", 8);
            int seedStart = ParseIntArg(args, "--seed-start", 42001);
            string outDir = ParseStrArg(args, "--out", Path.Combine("prototype", "Artifacts", "v060_stage2d_league_cmaes"));
            return LeagueManager.RunLeagueCmaEs(gens, pop, mechEnc, arenaMatches, threads, seedStart, outDir);
        }

        private static int CmdDistillPolicy(string[] args)
        {
            string initPolicy = ParseStrArg(args, "--init-policy", string.Empty);
            int matches = ParseIntArg(args, "--matches", 6);
            int epochs = ParseIntArg(args, "--epochs", 16);
            int threads = ParseIntArg(args, "--threads", 8);
            int seedStart = ParseIntArg(args, "--seed-start", 43001);
            string outDir = ParseStrArg(args, "--out", Path.Combine("prototype", "Artifacts", "v060_stage2d_distill"));
            return RlPolicyTrainer.RunDistillPolicy(matches, epochs, threads, seedStart, outDir, initPolicy);
        }

        private static int CmdTrainPpo(string[] args)
        {
            string initPolicy = ParseStrArg(args, "--init-policy", string.Empty);
            string initLearned = ParseStrArg(args, "--init-learned", string.Empty);
            int iters = ParseIntArg(args, "--iterations", 4);
            int rollouts = ParseIntArg(args, "--rollouts", 8);
            int evalMatches = ParseIntArg(args, "--eval-matches", 4);
            int epochs = ParseIntArg(args, "--epochs", 4);
            int threads = ParseIntArg(args, "--threads", 8);
            int seedStart = ParseIntArg(args, "--seed-start", 44001);
            string outDir = ParseStrArg(args, "--out", Path.Combine("prototype", "Artifacts", "v060_stage2d_ppo"));
            return RlPolicyTrainer.RunTrainPpo(initLearned, iters, rollouts, evalMatches, epochs, threads, seedStart, outDir, initPolicy);
        }

        private static int CmdTrainCampaign(string[] args)
        {
            var opts = new CampaignOptions
            {
                cmaGens = ParseIntArg(args, "--cma-gens", 6),
                cmaPop = ParseIntArg(args, "--cma-pop", 10),
                cmaMatches = ParseIntArg(args, "--cma-matches", 8),
                distillMatches = ParseIntArg(args, "--distill-matches", 16),
                distillEpochs = ParseIntArg(args, "--distill-epochs", 30),
                ppoIters = ParseIntArg(args, "--ppo-iters", 10),
                ppoRollouts = ParseIntArg(args, "--ppo-rollouts", 12),
                ppoEval = ParseIntArg(args, "--ppo-eval", 8),
                ppoEpochs = ParseIntArg(args, "--ppo-epochs", 6),
                gateMatches = ParseIntArg(args, "--gate-matches", 24),
                threads = ParseIntArg(args, "--threads", 12),
                seedStart = ParseIntArg(args, "--seed-start", 50001),
                outDir = ParseStrArg(args, "--out", Path.Combine("prototype", "Artifacts", "v060_stage4a_campaign")),
            };
            return CampaignRunner.RunCampaign(opts);
        }

        private static int CmdAuditRl()
        {
            bool ok = RlPolicyTrainer.RunRlSelfAudit(out string rep);
            Console.WriteLine($"RL Self-Audit: {(ok ? "PASS" : "FAIL")}\n{rep}");
            return ok ? 0 : 1;
        }

        private static int CmdAblationEval(string[] args)
        {
            string label = ParseStrArg(args, "--label", "Stage4A_Ablation");
            string polPath = ParseStrArg(args, "--policy", string.Empty);
            string lrnPath = ParseStrArg(args, "--learned", string.Empty);
            int matches = ParseIntArg(args, "--matches", 100);
            int threads = ParseIntArg(args, "--threads", 24);
            int seedStart = ParseIntArg(args, "--seed-start", 190001);
            string outDir = ParseStrArg(args, "--out", Path.Combine("prototype", "Artifacts", "v060_stage4a_ablation"));

            BotPolicyConfig candWithMl = BotOptimizer.BuildPolicyConfig(polPath, lrnPath);
            candWithMl.label = label;
            BotPolicyConfig candNoMl = BotOptimizer.BuildPolicyConfig(polPath, string.Empty);
            candNoMl.label = label + "_NoML";
            return BotOptimizer.RunControlledAblationEval(
                label, candWithMl, candNoMl, BotPolicyConfig.DefaultV060(),
                matches, threads, seedStart, outDir);
        }

        private static int CmdGrandCampaign(string[] args)
        {
            var opts = new GrandCampaignOptions
            {
                threads = ParseIntArg(args, "--threads", 24),
                seedStart = ParseIntArg(args, "--seed-start", 200001),
                maxHours = ParseFloatArg(args, "--max-hours", 168f),
                diskCapGb = ParseFloatArg(args, "--disk-cap-gb", 40f),
                outDir = ParseStrArg(args, "--out", Path.Combine("prototype", "Artifacts", "v060_stage4a_grand")),
                seedPolicyPath = ParseStrArg(args, "--seed-policy", string.Empty),
                seedLearnedPath = ParseStrArg(args, "--seed-learned", string.Empty),
                smoke = HasFlag(args, "--smoke"),
            };
            return GrandCampaignRunner.RunGrandCampaign(opts);
        }

        private static int CmdAuditV4()
        {
            Console.WriteLine("=== Stage 4A-R Continual Learning Academy V4 Audit ===");
            bool ok = AcademyCampaignRunner.RunAllAuditsV4(out string report);
            Console.WriteLine(report);
            return ok ? 0 : 1;
        }

        private static int CmdScreenRewards(string[] args)
        {
            int threads = ParseIntArg(args, "--threads", 8);
            bool smoke = HasFlag(args, "--smoke");
            string pol = ParseStrArg(args, "--policy", string.Empty);
            string lrn = ParseStrArg(args, "--learned", string.Empty);
            string outDir = ParseStrArg(args, "--out", Path.Combine("prototype", "Artifacts", "v060_stage4a_r_reward_screen"));
            var res = AcademyCampaignRunner.RunRewardScreening(pol, lrn, threads, smoke, outDir);
            foreach (RewardScreeningArmResult a in res)
            {
                Console.WriteLine($"  {a.armName,-28} | vs2C={a.valWrVsStage2C * 100.0:0.0}% vsNoML={a.valWrVsNoMl * 100.0:0.0}% Low95={a.wilsonLow95 * 100.0:0.0}% p={a.pairedPValue:0.000} Gold={a.avgGoldDiff:+0;-0;0} Comp={a.compositeScore:0.000}");
            }
            return res.Count > 0 ? 0 : 1;
        }

        private static int CmdAcademyCampaign(string[] args)
        {
            var opts = new AcademyCampaignOptions
            {
                threads = ParseIntArg(args, "--threads", 8),
                maxHours = ParseFloatArg(args, "--max-hours", 72f),
                diskCapGb = ParseFloatArg(args, "--disk-cap-gb", 40f),
                outDir = ParseStrArg(args, "--out", Path.Combine("prototype", "Artifacts", "v060_stage4a_r_academy")),
                seedPolicyPath = ParseStrArg(args, "--seed-policy", string.Empty),
                seedLearnedPath = ParseStrArg(args, "--seed-learned", string.Empty),
                smoke = HasFlag(args, "--smoke"),
            };
            return AcademyCampaignRunner.RunAcademyCampaign(opts);
        }

        private static int CmdAdaptPatch(string[] args)
        {
            string modelPath = ParseStrArg(args, "--model", string.Empty);
            string polPath = ParseStrArg(args, "--policy", string.Empty);
            string outDir = ParseStrArg(args, "--out", Path.Combine("prototype", "Artifacts", "v060_stage4a_r_patch_adapt"));
            bool exec = HasFlag(args, "--execute");
            int threads = ParseIntArg(args, "--threads", 4);
            return PatchAdaptationPlanner.RunPatchAdaptation(modelPath, polPath, outDir, exec, threads);
        }

        private static BotBrainKind ParseBrain(string s)
        {
            string l = (s ?? string.Empty).ToLowerInvariant();
            if (l.StartsWith("leg")) return BotBrainKind.LegacyV04;
            if (l.Contains("060") || l == "v6" || l == "v0.6.0") return BotBrainKind.V060;
            return BotBrainKind.V050;
        }

        private static BotDifficulty ParseDiff(string s)
        {
            switch (s.ToLowerInvariant())
            {
                case "beginner": return BotDifficulty.Beginner;
                case "intermediate": return BotDifficulty.Intermediate;
                case "expert": return BotDifficulty.Expert;
                default: return BotDifficulty.Advanced;
            }
        }

        private static string ParseStrArg(string[] args, string flag, string defVal)
        {
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
            }
            return defVal;
        }

        private static int ParseIntArg(string[] args, string flag, int defVal)
        {
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase) && int.TryParse(args[i + 1], out int v)) return v;
            }
            return defVal;
        }

        private static float ParseFloatArg(string[] args, string flag, float defVal)
        {
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase) &&
                    float.TryParse(args[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out float v)) return v;
            }
            return defVal;
        }
    }
}
