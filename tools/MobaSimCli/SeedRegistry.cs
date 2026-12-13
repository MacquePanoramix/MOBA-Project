using System;
using System.Collections.Generic;
using System.Diagnostics;
using Moba.LaneSlice;

namespace MobaSimCli
{
    /// <summary>
    /// Enforces strictly disjoint, non-overlapping random seed partitions across all
    /// training, curriculum, validation, league, and held-out final evaluation phases.
    /// </summary>
    internal static class SeedRegistry
    {
        public const int RolloutBase = 100_000;
        public const int RolloutSpan = 400_000;          // [100_000 .. 499_999]

        public const int CurriculumTrainBase = 500_000;
        public const int CurriculumTrainSpan = 200_000;  // [500_000 .. 699_999]

        public const int CurriculumEvalBase = 700_000;
        public const int CurriculumEvalSpan = 100_000;   // [700_000 .. 799_999]

        public const int DevValidationBase = 800_000;
        public const int DevValidationSpan = 100_000;    // [800_000 .. 899_999]

        public const int LeagueBase = 900_000;
        public const int LeagueSpan = 50_000;            // [900_000 .. 949_999]

        public const int HeldOutFinalBase = 950_000;
        public const int HeldOutFinalSpan = 50_000;      // [950_000 .. 999_999]

        public static int GetRolloutSeed(int iteration, int matchIndex, int trainArmOffset = 0)
        {
            long raw = (long)trainArmOffset * 10_000L + (long)iteration * 200L + matchIndex;
            return WrapInBand(RolloutBase, RolloutSpan, raw);
        }

        public static int GetCurriculumTrainSeed(int stageIndex, int cycleIndex, int seedOffset = 0)
        {
            long raw = (long)stageIndex * 5_000L + (long)cycleIndex * 500L + seedOffset;
            return WrapInBand(CurriculumTrainBase, CurriculumTrainSpan, raw);
        }

        public static int GetCurriculumEvalSeed(int stageIndex, int cycleIndex, int seedOffset = 0)
        {
            long raw = (long)stageIndex * 5_000L + (long)cycleIndex * 500L + seedOffset;
            return WrapInBand(CurriculumEvalBase, CurriculumEvalSpan, raw);
        }

        public static int GetDevEvalSeed(int groupIndex, int pairIndex)
        {
            long raw = (long)groupIndex * 1_000L + pairIndex;
            return WrapInBand(DevValidationBase, DevValidationSpan, raw);
        }

        public static int GetLeagueSeed(int roundIndex, int pairIndex)
        {
            long raw = (long)roundIndex * 1_000L + pairIndex;
            return WrapInBand(LeagueBase, LeagueSpan, raw);
        }

        public static int GetHeldOutSeed(int groupIndex, int pairIndex)
        {
            long raw = (long)groupIndex * 1_000L + pairIndex;
            return WrapInBand(HeldOutFinalBase, HeldOutFinalSpan, raw);
        }

        public static int[] BuildDevEvalSeedArray(int groupIndex, int pairCount)
        {
            var seeds = new int[Math.Max(1, pairCount)];
            for (int i = 0; i < seeds.Length; i++) seeds[i] = GetDevEvalSeed(groupIndex, i);
            return seeds;
        }

        public static int[] BuildHeldOutSeedArray(int groupIndex, int pairCount)
        {
            var seeds = new int[Math.Max(1, pairCount)];
            for (int i = 0; i < seeds.Length; i++) seeds[i] = GetHeldOutSeed(groupIndex, i);
            return seeds;
        }

        private static int WrapInBand(int baseVal, int span, long offset)
        {
            long m = ((offset % span) + span) % span;
            return baseVal + (int)m;
        }

        public static bool VerifyAllBandsDisjoint(out string report)
        {
            var bands = new (string name, int start, int span)[]
            {
                ("Rollout", RolloutBase, RolloutSpan),
                ("CurriculumTrain", CurriculumTrainBase, CurriculumTrainSpan),
                ("CurriculumEval", CurriculumEvalBase, CurriculumEvalSpan),
                ("DevValidation", DevValidationBase, DevValidationSpan),
                ("League", LeagueBase, LeagueSpan),
                ("HeldOutFinal", HeldOutFinalBase, HeldOutFinalSpan),
            };

            for (int i = 0; i < bands.Length; i++)
            {
                int a0 = bands[i].start;
                int a1 = a0 + bands[i].span - 1;
                for (int j = i + 1; j < bands.Length; j++)
                {
                    int b0 = bands[j].start;
                    int b1 = b0 + bands[j].span - 1;
                    bool overlap = a0 <= b1 && b0 <= a1;
                    if (overlap)
                    {
                        report = $"FAIL(Overlap between {bands[i].name}[{a0}..{a1}] and {bands[j].name}[{b0}..{b1}])";
                        return false;
                    }
                }
            }

            // Spot-check generator bounds across large offsets
            for (int k = 0; k < 50; k++)
            {
                int r = GetRolloutSeed(k * 37, k, k);
                int ct = GetCurriculumTrainSeed(k, k, k * 17);
                int ce = GetCurriculumEvalSeed(k, k, k * 17);
                int dv = GetDevEvalSeed(k, k * 19);
                int lg = GetLeagueSeed(k, k * 13);
                int ho = GetHeldOutSeed(k, k * 11);

                if (r < RolloutBase || r >= RolloutBase + RolloutSpan ||
                    ct < CurriculumTrainBase || ct >= CurriculumTrainBase + CurriculumTrainSpan ||
                    ce < CurriculumEvalBase || ce >= CurriculumEvalBase + CurriculumEvalSpan ||
                    dv < DevValidationBase || dv >= DevValidationBase + DevValidationSpan ||
                    lg < LeagueBase || lg >= LeagueBase + LeagueSpan ||
                    ho < HeldOutFinalBase || ho >= HeldOutFinalBase + HeldOutFinalSpan)
                {
                    report = $"FAIL(Out-of-band seed generated at sample {k})";
                    return false;
                }
            }

            report = $"PASS(6 disjoint bands covering [{RolloutBase}..{HeldOutFinalBase + HeldOutFinalSpan - 1}])";
            return true;
        }
    }

    internal sealed class PairedEvalStats
    {
        public string label = string.Empty;
        public string oppLabel = string.Empty;
        public int pairCount;
        public int totalMatches;
        public int wins;
        public int losses;
        public int timeouts;
        public double winRate;
        public double blueWinRate;
        public double redWinRate;
        public double sideBiasDelta;
        public int sweeps20;
        public int splits11;
        public int swept02;
        public double wilsonLow95;
        public double wilsonHigh95;
        public double pairedPValue = 1.0;
        public double avgGoldDiff;
        public double avgDurationSec;
        public double macroDecChgPct;
        public double tacFlipPct;
        public int anomalyCount;
        public int criticalAnomalies;
        public double wallSec;
    }

    /// <summary>
    /// Runs strictly side-balanced Blue/Red paired matches across disjoint seed sets,
    /// computing Wilson 95% intervals, two-sided exact binomial sign p-values on non-tied
    /// seed pairs, side-bias diagnostics, and runtime learned-decision flip rates.
    /// </summary>
    internal static class PairedStatsEvaluator
    {
        public static PairedEvalStats RunPairedEvaluation(
            string label,
            BotBrainKind candBrain,
            BotDifficulty candDiff,
            BotPolicyConfig candPolicy,
            BotBrainKind oppBrain,
            BotDifficulty oppDiff,
            BotPolicyConfig oppPolicy,
            int[] pairSeeds,
            int threads,
            string oppLabel = "",
            float maxMatchMinutes = 90f,
            bool measureFlips = true,
            bool trackAnomalies = false)
        {
            if (pairSeeds == null || pairSeeds.Length == 0)
            {
                pairSeeds = SeedRegistry.BuildDevEvalSeedArray(0, 4);
            }

            int pairCount = pairSeeds.Length;
            int totalMatches = pairCount * 2;
            var configs = new List<BatchSimConfig>(totalMatches);
            var candIsBlue = new List<bool>(totalMatches);
            bool trackFlips = measureFlips && candPolicy != null && candPolicy.enableLearnedModel && candPolicy.learnedModel != null;
            var candSinks = trackFlips ? new BotTrajectorySink[totalMatches] : null;

            for (int k = 0; k < pairCount; k++)
            {
                RosterPresetKind pk = (k & 1) == 0
                    ? RosterPresetKind.SixVsSixAsymmetricMirrored
                    : RosterPresetKind.SixVsSixMirrored;
                int s = pairSeeds[k];

                BotPolicyConfig candBlue = candPolicy != null ? candPolicy.Clone() : null;
                if (candBlue != null) candBlue.ppoExplorationTemp = 0f;
                if (trackFlips && candBlue != null)
                {
                    var sb = new BotTrajectorySink { TrackBothTeams = false, TrackedTeam = LaneTeam.Blue };
                    candBlue.SetTrajectorySink(sb);
                    candSinks[k * 2] = sb;
                }

                BotPolicyConfig oppRed = oppPolicy != null ? oppPolicy.Clone() : null;
                if (oppRed != null) oppRed.ppoExplorationTemp = 0f;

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
                    bluePolicy = candBlue,
                    redPolicy = oppRed,
                    personalityVariation = true,
                    maxMatchMinutes = maxMatchMinutes,
                    enableAnomalyTracking = trackAnomalies,
                });
                candIsBlue.Add(true);

                BotPolicyConfig candRed = candPolicy != null ? candPolicy.Clone() : null;
                if (candRed != null) candRed.ppoExplorationTemp = 0f;
                if (trackFlips && candRed != null)
                {
                    var sr = new BotTrajectorySink { TrackBothTeams = false, TrackedTeam = LaneTeam.Red };
                    candRed.SetTrajectorySink(sr);
                    candSinks[k * 2 + 1] = sr;
                }

                BotPolicyConfig oppBlue = oppPolicy != null ? oppPolicy.Clone() : null;
                if (oppBlue != null) oppBlue.ppoExplorationTemp = 0f;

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
                    bluePolicy = oppBlue,
                    redPolicy = candRed,
                    personalityVariation = true,
                    maxMatchMinutes = maxMatchMinutes,
                    enableAnomalyTracking = trackAnomalies,
                });
                candIsBlue.Add(false);
            }

            var sw = Stopwatch.StartNew();
            List<MatchSimResult> results = threads > 1
                ? LaneMatchSimulator.RunBatchParallel(configs, threads)
                : LaneMatchSimulator.RunBatch(configs);
            sw.Stop();

            int wins = 0, losses = 0, timeouts = 0;
            int blueGames = 0, blueWins = 0, redGames = 0, redWins = 0;
            int sweeps20 = 0, splits11 = 0, swept02 = 0;
            double sumGoldDiff = 0.0, sumDur = 0.0;
            int totalAnom = 0, critAnom = 0;

            for (int k = 0; k < pairCount; k++)
            {
                int pairCandWins = 0;
                for (int leg = 0; leg < 2; leg++)
                {
                    int idx = k * 2 + leg;
                    MatchSimResult r = results[idx];
                    bool cBlue = candIsBlue[idx];
                    bool cWin = r.completedVictory && ((cBlue && r.winnerTeam == 0) || (!cBlue && r.winnerTeam == 1));
                    bool oWin = r.completedVictory && ((cBlue && r.winnerTeam == 1) || (!cBlue && r.winnerTeam == 0));

                    if (cBlue) { blueGames++; if (cWin) blueWins++; }
                    else { redGames++; if (cWin) redWins++; }

                    if (!r.completedVictory) timeouts++;
                    else if (cWin) { wins++; pairCandWins++; }
                    else if (oWin) losses++;

                    sumGoldDiff += cBlue ? (r.blueGoldTotal - r.redGoldTotal) : (r.redGoldTotal - r.blueGoldTotal);
                    sumDur += r.matchDurationSeconds;

                    if (r.anomalies != null)
                    {
                        totalAnom += r.anomalies.Length;
                        for (int ai = 0; ai < r.anomalies.Length; ai++)
                        {
                            if (r.anomalies[ai].severity == AnomalySeverity.Critical) critAnom++;
                        }
                    }
                }
                if (pairCandWins == 2) sweeps20++;
                else if (pairCandWins == 1) splits11++;
                else swept02++;
            }

            int decided = wins + losses;
            double wr = decided > 0 ? (double)wins / decided : 0.0;
            double bWr = blueGames > 0 ? (double)blueWins / blueGames : 0.0;
            double rWr = redGames > 0 ? (double)redWins / redGames : 0.0;

            ComputeWilson95(wins, Math.Max(1, decided), out double wLow, out double wHigh);
            double pVal = ComputeTwoSidedBinomialSignTest(sweeps20, swept02);

            long macroEval = 0, macroFlip = 0, tacEval = 0, tacFlip = 0;
            if (candSinks != null)
            {
                for (int i = 0; i < candSinks.Length; i++)
                {
                    if (candSinks[i] == null) continue;
                    macroEval += candSinks[i].TotalEvaluatedMacroDecisions;
                    macroFlip += candSinks[i].LearnedFlippedMacroDecisions;
                    tacEval += candSinks[i].TotalEvaluatedTacticalPlans;
                    tacFlip += candSinks[i].LearnedFlippedTacticalPlans;
                }
            }

            return new PairedEvalStats
            {
                label = label,
                oppLabel = string.IsNullOrEmpty(oppLabel) ? oppBrain.ToString() : oppLabel,
                pairCount = pairCount,
                totalMatches = totalMatches,
                wins = wins,
                losses = losses,
                timeouts = timeouts,
                winRate = wr,
                blueWinRate = bWr,
                redWinRate = rWr,
                sideBiasDelta = bWr - rWr,
                sweeps20 = sweeps20,
                splits11 = splits11,
                swept02 = swept02,
                wilsonLow95 = wLow,
                wilsonHigh95 = wHigh,
                pairedPValue = pVal,
                avgGoldDiff = sumGoldDiff / Math.Max(1, totalMatches),
                avgDurationSec = sumDur / Math.Max(1, totalMatches),
                macroDecChgPct = macroEval > 0 ? (100.0 * macroFlip / macroEval) : 0.0,
                tacFlipPct = tacEval > 0 ? (100.0 * tacFlip / tacEval) : 0.0,
                anomalyCount = totalAnom,
                criticalAnomalies = critAnom,
                wallSec = sw.Elapsed.TotalSeconds,
            };
        }

        public static double ComputeTwoSidedBinomialSignTest(int winsA, int winsB)
        {
            int n = winsA + winsB;
            if (n <= 0) return 1.0;
            int k = Math.Min(winsA, winsB);
            double oneSided = 0.0;
            double comb = Math.Pow(0.5, n);
            oneSided += comb;
            for (int i = 1; i <= k; i++)
            {
                comb *= (double)(n - i + 1) / i;
                oneSided += comb;
            }
            return Math.Min(1.0, 2.0 * oneSided);
        }

        public static void ComputeWilson95(int wins, int total, out double low, out double high)
        {
            if (total <= 0) { low = 0.0; high = 1.0; return; }
            const double z = 1.959963984540054;
            double z2 = z * z;
            double p = Math.Clamp((double)wins / total, 0.0, 1.0);
            double denom = 1.0 + z2 / total;
            double center = p + z2 / (2.0 * total);
            double margin = z * Math.Sqrt((p * (1.0 - p) + z2 / (4.0 * total)) / total);
            low = Math.Max(0.0, (center - margin) / denom);
            high = Math.Min(1.0, (center + margin) / denom);
        }
    }
}
