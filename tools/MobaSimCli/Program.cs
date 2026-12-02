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
            Console.WriteLine("  bench-throughput --matches N --threads 1,4,8,12 [--max-mins 95]");
            Console.WriteLine("  qa-batch --matches N --threads T --preset asym|mirrored|mixed --brain v050|legacy --diff advanced|expert --seed-start S --out <dir>");
            Console.WriteLine("  replay-slice --seed S --preset asym|mirrored|asymswap --brain v050|legacy --diff advanced|expert --from-sec A --to-sec B --hero-id H --out <file>");
            Console.WriteLine("  train-scenarios --encounters N --threads T --brain v050|legacy --diff expert --seed-start S --out <dir>");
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
                    label = $"bench_{i}",
                    seed = 8001 + i,
                    matchMode = MatchModeId.SylvanMeridian_6v6,
                    presetKind = (i & 1) == 0 ? RosterPresetKind.SixVsSixAsymmetricMirrored : RosterPresetKind.SixVsSixMirrored,
                    swapSides = (i % 4) >= 2,
                    referenceMoveSpeed = 2.40f,
                    difficulty = BotDifficulty.Advanced,
                    brainKind = BotBrainKind.V050,
                    personalityVariation = true,
                    maxMatchMinutes = maxMins,
                    enableAnomalyTracking = true,
                });
            }

            Console.WriteLine($"=== MobaSimCli Throughput Benchmark ({matches} full 6v6 Sylvan matches, maxMins={maxMins:0.0}) ===");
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
            string outDir = ParseStrArg(args, "--out", Path.Combine("prototype", "Artifacts", "mech_bench"));

            Directory.CreateDirectory(outDir);
            MechanicalBenchmarkReport rep = LaneMechanicalBenchmarks.RunAllScenarios(encounters, seedStart, brain, diff, threads);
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

        private static BotBrainKind ParseBrain(string s)
        {
            return s.ToLowerInvariant().StartsWith("leg") ? BotBrainKind.LegacyV04 : BotBrainKind.V050;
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
