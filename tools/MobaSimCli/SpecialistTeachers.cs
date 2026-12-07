using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using Moba.LaneSlice;

namespace MobaSimCli
{
    internal sealed class ShopComparisonArmSummary
    {
        public string label = string.Empty;
        public int matches;
        public int candWins;
        public int oppWins;
        public int timeouts;
        public double winRate;
        public double avgDurationMin;
        public double avgGoldDiff;
        public double candStarterBuyPct;
        public int candUniqueBuildCount;
        public int candAntiHealCount;
        public int candArmorCounterCount;
        public int candMrCounterCount;
        public Dictionary<string, int> candWinsByRole = new Dictionary<string, int>();
        public Dictionary<string, int> candGamesByHero = new Dictionary<string, int>();
        public Dictionary<string, int> candWinsByHero = new Dictionary<string, int>();
    }

    internal sealed class TeacherEvalEntry
    {
        public string profile = string.Empty;
        public double winRateVsV050;
        public double goldDiffVsV050;
        public double winRateVsStage2C;
        public double mechComposite;
    }

    internal static class SpecialistTeachers
    {
        public static int RunShopAbComparison(int matches, int seedStart, int threads, string outDir)
        {
            Directory.CreateDirectory(outDir);

            BotPolicyConfig fixedBase = BotPolicyConfig.DefaultV060();
            fixedBase.label = "CuratedFixedShop";
            fixedBase.enableAdaptiveShop = false;
            fixedBase.enableShopExploration = false;

            BotPolicyConfig adaptiveGreedy = BotPolicyConfig.DefaultV060();
            adaptiveGreedy.label = "AdaptiveGreedy";
            adaptiveGreedy.enableAdaptiveShop = true;
            adaptiveGreedy.enableShopExploration = false;

            BotPolicyConfig adaptiveExplore = BotPolicyConfig.DefaultV060();
            adaptiveExplore.label = "AdaptiveExplore";
            adaptiveExplore.enableAdaptiveShop = true;
            adaptiveExplore.enableShopExploration = true;

            ShopComparisonArmSummary armGreedy = RunShopPairArm(
                "AdaptiveGreedy_vs_CuratedFixed", adaptiveGreedy, fixedBase, matches, seedStart, threads);
            ShopComparisonArmSummary armExplore = RunShopPairArm(
                "AdaptiveExplore_vs_CuratedFixed", adaptiveExplore, fixedBase, matches, seedStart + 50, threads);

            var arms = new List<ShopComparisonArmSummary> { armGreedy, armExplore };
            File.WriteAllText(Path.Combine(outDir, "shop_ab_report.json"),
                JsonSerializer.Serialize(arms, BotOptimizer.JsonPretty), new UTF8Encoding(false));

            var sb = new StringBuilder();
            sb.AppendLine($"=== Adaptive Shop vs Curated Fixed Baseline ({matches} paired side-swapped matches per arm | threads={threads}) ===");
            foreach (ShopComparisonArmSummary arm in arms)
            {
                sb.AppendLine($"Arm={arm.label}: WinRate={arm.winRate * 100.0:0.00}% ({arm.candWins}W-{arm.oppWins}L, TO={arm.timeouts}) | AvgDur={arm.avgDurationMin:0.0}m | GoldDiff={arm.avgGoldDiff:+0;-0;0}");
                sb.AppendLine($"  StarterBuyRate={arm.candStarterBuyPct:0.0}% | UniqueBuilds={arm.candUniqueBuildCount} | AntiHeal(Blighted)={arm.candAntiHealCount} | Armor(Cowards)={arm.candArmorCounterCount} | MR(Chalice)={arm.candMrCounterCount}");
                foreach (var hk in arm.candGamesByHero)
                {
                    int hw = arm.candWinsByHero.TryGetValue(hk.Key, out int wv) ? wv : 0;
                    sb.AppendLine($"    Hero {hk.Key,-12}: {hw}/{hk.Value} ({100.0 * hw / Math.Max(1, hk.Value):0.0}%)");
                }
            }
            string summary = sb.ToString();
            File.WriteAllText(Path.Combine(outDir, "summary.txt"), summary, new UTF8Encoding(false));
            Console.WriteLine(summary);
            return 0;
        }

        private static ShopComparisonArmSummary RunShopPairArm(
            string label, BotPolicyConfig candPolicy, BotPolicyConfig oppPolicy, int matches, int seedStart, int threads)
        {
            int pairCount = Math.Max(1, (matches + 1) / 2);
            var configs = new List<BatchSimConfig>(pairCount * 2);
            var candIsBlue = new List<bool>(pairCount * 2);

            for (int k = 0; k < pairCount; k++)
            {
                RosterPresetKind pk = (k & 1) == 0 ? RosterPresetKind.SixVsSixAsymmetricMirrored : RosterPresetKind.SixVsSixMirrored;
                int seed = seedStart + k;
                configs.Add(new BatchSimConfig
                {
                    label = $"{label}_p{k}_A",
                    seed = seed,
                    matchMode = MatchModeId.SylvanMeridian_6v6,
                    presetKind = pk,
                    referenceMoveSpeed = 2.40f,
                    difficulty = BotDifficulty.Advanced,
                    brainKind = BotBrainKind.V060,
                    redBrainOverride = BotBrainKind.V060,
                    redDifficultyOverride = BotDifficulty.Advanced,
                    bluePolicy = candPolicy,
                    redPolicy = oppPolicy,
                    personalityVariation = true,
                    maxMatchMinutes = 90f,
                    enableAnomalyTracking = false,
                });
                candIsBlue.Add(true);

                configs.Add(new BatchSimConfig
                {
                    label = $"{label}_p{k}_B",
                    seed = seed,
                    matchMode = MatchModeId.SylvanMeridian_6v6,
                    presetKind = pk,
                    referenceMoveSpeed = 2.40f,
                    difficulty = BotDifficulty.Advanced,
                    brainKind = BotBrainKind.V060,
                    redBrainOverride = BotBrainKind.V060,
                    redDifficultyOverride = BotDifficulty.Advanced,
                    bluePolicy = oppPolicy,
                    redPolicy = candPolicy,
                    personalityVariation = true,
                    maxMatchMinutes = 90f,
                    enableAnomalyTracking = false,
                });
                candIsBlue.Add(false);
            }

            List<MatchSimResult> results = threads > 1
                ? LaneMatchSimulator.RunBatchParallel(configs, threads)
                : LaneMatchSimulator.RunBatch(configs);

            var arm = new ShopComparisonArmSummary { label = label, matches = results.Count };
            var uniqueBuilds = new HashSet<string>(StringComparer.Ordinal);
            int totalCandHeroes = 0;
            int totalCandStarters = 0;
            double sumDur = 0;
            double sumGoldDiff = 0;

            for (int i = 0; i < results.Count; i++)
            {
                MatchSimResult m = results[i];
                bool cb = candIsBlue[i];
                bool won = m.completedVictory &&
                    ((cb && m.winnerTeam == (int)LaneTeam.Blue) || (!cb && m.winnerTeam == (int)LaneTeam.Red));
                if (!m.completedVictory) arm.timeouts++;
                else if (won) arm.candWins++;
                else arm.oppWins++;

                sumDur += m.matchDurationSeconds / 60.0;
                sumGoldDiff += cb ? (m.blueGoldTotal - m.redGoldTotal) : (m.redGoldTotal - m.blueGoldTotal);

                string candTeamStr = cb ? "Blue" : "Red";
                if (m.heroResults != null)
                {
                    foreach (HeroSimResult hr in m.heroResults)
                    {
                        if (!string.Equals(hr.team, candTeamStr, StringComparison.OrdinalIgnoreCase)) continue;
                        totalCandHeroes++;
                        if (!string.IsNullOrEmpty(hr.starterItem) && !string.Equals(hr.starterItem, "None", StringComparison.OrdinalIgnoreCase))
                        {
                            totalCandStarters++;
                        }
                        if (!string.IsNullOrEmpty(hr.completedItems))
                        {
                            uniqueBuilds.Add($"{hr.heroName}:{hr.completedItems}");
                            if (hr.completedItems.Contains("Blighted Thorn", StringComparison.OrdinalIgnoreCase)) arm.candAntiHealCount++;
                            if (hr.completedItems.Contains("Coward", StringComparison.OrdinalIgnoreCase)) arm.candArmorCounterCount++;
                            if (hr.completedItems.Contains("Chalice of Life", StringComparison.OrdinalIgnoreCase)) arm.candMrCounterCount++;
                        }
                        arm.candGamesByHero[hr.heroName] = arm.candGamesByHero.TryGetValue(hr.heroName, out int cg) ? cg + 1 : 1;
                        if (won)
                        {
                            arm.candWinsByHero[hr.heroName] = arm.candWinsByHero.TryGetValue(hr.heroName, out int cw) ? cw + 1 : 1;
                            arm.candWinsByRole[hr.role] = arm.candWinsByRole.TryGetValue(hr.role, out int rw) ? rw + 1 : 1;
                        }
                    }
                }
            }

            arm.winRate = (double)arm.candWins / Math.Max(1, arm.candWins + arm.oppWins);
            arm.avgDurationMin = sumDur / Math.Max(1, results.Count);
            arm.avgGoldDiff = sumGoldDiff / Math.Max(1, results.Count);
            arm.candStarterBuyPct = totalCandHeroes > 0 ? 100.0 * totalCandStarters / totalCandHeroes : 0.0;
            arm.candUniqueBuildCount = uniqueBuilds.Count;
            return arm;
        }

        public static int RunTeacherEvaluation(int matches, int seedStart, int threads, string outDir)
        {
            Directory.CreateDirectory(outDir);
            BotPolicyConfig generalStage2C = BotPolicyConfig.DefaultV060();
            var teachers = new[]
            {
                BotSpecialistKind.LaneFarmer,
                BotSpecialistKind.MacroObjective,
                BotSpecialistKind.TeamfightBrawler,
                BotSpecialistKind.SplitPushSiege,
                BotSpecialistKind.JungleTempo,
                BotSpecialistKind.DefensiveCounter,
            };

            var entries = new List<TeacherEvalEntry>(teachers.Length);
            var sb = new StringBuilder();
            sb.AppendLine($"=== Offline Specialist Teacher Evaluation ({matches} matches/pair | threads={threads}) ===");

            for (int i = 0; i < teachers.Length; i++)
            {
                BotSpecialistKind kind = teachers[i];
                BotPolicyConfig cfg = BotPolicyConfig.CreateSpecialistTeacher(kind);
                File.WriteAllText(Path.Combine(outDir, $"teacher_{kind}.json"),
                    JsonSerializer.Serialize(cfg, BotOptimizer.JsonPretty), new UTF8Encoding(false));

                ArenaEvalStats vsV050 = BotOptimizer.RunPairedArenaEval(
                    $"{kind}_vs_V050", BotBrainKind.V060, BotDifficulty.Advanced, cfg,
                    BotBrainKind.V050, BotDifficulty.Advanced, null, matches, threads, seedStart + i * 20, string.Empty);

                ArenaEvalStats vsGeneral = BotOptimizer.RunPairedArenaEval(
                    $"{kind}_vs_Stage2C", BotBrainKind.V060, BotDifficulty.Advanced, cfg,
                    BotBrainKind.V060, BotDifficulty.Advanced, generalStage2C, matches, threads, seedStart + 200 + i * 20, string.Empty);

                MechanicalBenchmarkReport mech = LaneMechanicalBenchmarks.RunAllScenarios(
                    encountersPerScenario: 6, baseSeed: seedStart + 400 + i * 20, BotBrainKind.V060, BotDifficulty.Expert, threads, cfg, null);

                var entry = new TeacherEvalEntry
                {
                    profile = kind.ToString(),
                    winRateVsV050 = vsV050.winRate,
                    goldDiffVsV050 = vsV050.avgGoldDiff,
                    winRateVsStage2C = vsGeneral.winRate,
                    mechComposite = mech.overallCompositeScore,
                };
                entries.Add(entry);
                sb.AppendLine($"  {entry.profile,-18} | vsV050={entry.winRateVsV050 * 100.0,6:0.00}% (Gold {entry.goldDiffVsV050:+0;-0;0}) | vsStage2C={entry.winRateVsStage2C * 100.0,6:0.00}% | 6x17 Mech={entry.mechComposite,5:0.00}");
            }

            File.WriteAllText(Path.Combine(outDir, "teachers_report.json"),
                JsonSerializer.Serialize(entries, BotOptimizer.JsonPretty), new UTF8Encoding(false));
            string summary = sb.ToString();
            File.WriteAllText(Path.Combine(outDir, "summary.txt"), summary, new UTF8Encoding(false));
            Console.WriteLine(summary);
            return 0;
        }
    }
}
