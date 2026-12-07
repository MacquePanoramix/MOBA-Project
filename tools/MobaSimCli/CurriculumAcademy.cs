using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using Moba.LaneSlice;

namespace MobaSimCli
{
    internal sealed class CurriculumStageResult
    {
        public int stageIndex;
        public string stageName = string.Empty;
        public string description = string.Empty;
        public double primaryScore;
        public double baselineScore;
        public bool passed;
        public string details = string.Empty;
        public double wallSec;
    }

    internal sealed class CurriculumCheckpoint
    {
        public int stagesCompleted;
        public string candidateLabel = string.Empty;
        public List<CurriculumStageResult> results = new List<CurriculumStageResult>();
    }

    /// <summary>
    /// Stage 2D 7-Stage Progressive Curriculum Academy:
    /// progresses bots cleanly from micro fundamentals (1-4), 1-lane macro/economy (5),
    /// full 6v6 multi-style matchups (6), to held-out adversarial validation + FoW purity gate (7).
    /// Resumable via curriculum_checkpoint.json.
    /// </summary>
    internal static class CurriculumAcademy
    {
        private static readonly string[] Stage1Scenarios =
        {
            "01_UncontestedFarming",
            "03_FarmingUnderTower",
            "09_JungleClearing",
            "17_HeroTimingChecks",
        };

        private static readonly string[] Stage2Scenarios =
        {
            "02_FarmingUnderHarassment",
            "04_MovingTargetAiming",
            "05_ProjectileTelegraphDodging",
            "06_RangedVsMeleeSpacing",
            "08_HeroSpecificCombos",
        };

        private static readonly string[] Stage3Scenarios =
        {
            "07_MeleePursuit",
            "10_TowerDiving",
            "11_GankingAndCounterganking",
            "16_EscapingUnfavorable",
        };

        private static readonly string[] Stage4Scenarios =
        {
            "12_SmallSkirmishes",
            "13_FullTeamfights",
            "14_ObjectiveCapture",
            "15_DefendingAndSieging",
        };

        public static int RunCurriculum(
            BotPolicyConfig candPolicy,
            int encPerScenario,
            int arenaMatchesPerPair,
            int threads,
            int seedStart,
            string outDir)
        {
            Directory.CreateDirectory(outDir);
            string ckptPath = Path.Combine(outDir, "curriculum_checkpoint.json");
            string summaryPath = Path.Combine(outDir, "curriculum_summary.txt");

            BotPolicyConfig cand = candPolicy != null ? candPolicy.Clone() : BotPolicyConfig.DefaultV060();
            cand.ppoExplorationTemp = 0f;
            BotPolicyConfig v060Stage2 = BotPolicyConfig.CreateStage2Baseline();
            BotPolicyConfig v060Stage2C = BotPolicyConfig.DefaultV060();

            CurriculumCheckpoint ckpt = File.Exists(ckptPath)
                ? (JsonSerializer.Deserialize<CurriculumCheckpoint>(File.ReadAllText(ckptPath), BotOptimizer.JsonPretty) ?? new CurriculumCheckpoint())
                : new CurriculumCheckpoint { candidateLabel = cand.label };

            int startStage = ckpt.stagesCompleted;
            if (startStage > 0)
            {
                Console.WriteLine($"Resuming 7-stage curriculum academy at stage {startStage + 1}/7...");
            }

            MechanicalBenchmarkReport candMech = null;
            MechanicalBenchmarkReport baseMech = null;
            double mechQuarterSec = 0.0;
            if (startStage < 4)
            {
                var swMech = Stopwatch.StartNew();
                candMech = LaneMechanicalBenchmarks.RunAllScenarios(encPerScenario, seedStart + 100, BotBrainKind.V060, BotDifficulty.Expert, threads, cand, null);
                baseMech = LaneMechanicalBenchmarks.RunAllScenarios(encPerScenario, seedStart + 100, BotBrainKind.V050, BotDifficulty.Expert, threads, null, null);
                swMech.Stop();
                mechQuarterSec = swMech.Elapsed.TotalSeconds * 0.25;
            }

            if (startStage < 1)
            {
                double candAvg = EvalMechSubset(Stage1Scenarios, candMech, out string candBreak);
                double baseAvg = EvalMechSubset(Stage1Scenarios, baseMech, out _);
                RecordStage(ckpt, ckptPath, 1, "Stage1_MicroFoundations", "Uncontested farming, under-tower farming, jungle kiting & timing checks",
                    candAvg, baseAvg, candAvg >= 72.0 && candAvg >= baseAvg - 2.0, candBreak, mechQuarterSec);
            }

            if (startStage < 2)
            {
                double candAvg = EvalMechSubset(Stage2Scenarios, candMech, out string candBreak);
                double baseAvg = EvalMechSubset(Stage2Scenarios, baseMech, out _);
                RecordStage(ckpt, ckptPath, 2, "Stage2_CombatSkillshots", "Harassment farming, moving aiming, dodging, ability order & combos",
                    candAvg, baseAvg, candAvg >= 60.0 && candAvg >= baseAvg - 2.0, candBreak, mechQuarterSec);
            }

            if (startStage < 3)
            {
                double candAvg = EvalMechSubset(Stage3Scenarios, candMech, out string candBreak);
                double baseAvg = EvalMechSubset(Stage3Scenarios, baseMech, out _);
                RecordStage(ckpt, ckptPath, 3, "Stage3_PursuitSpacingDiveEscape", "Melee gap-closing, kiting, tower diving & escape",
                    candAvg, baseAvg, candAvg >= 58.0 && candAvg >= baseAvg - 2.0, candBreak, mechQuarterSec);
            }

            if (startStage < 4)
            {
                double candAvg = EvalMechSubset(Stage4Scenarios, candMech, out string candBreak);
                double baseAvg = EvalMechSubset(Stage4Scenarios, baseMech, out _);
                RecordStage(ckpt, ckptPath, 4, "Stage4_SkirmishObjectiveSiege", "Small skirmishes, 6v6 fights, pit contesting & defending/sieging",
                    candAvg, baseAvg, candAvg >= 80.0 && candAvg >= baseAvg - 2.0, candBreak, mechQuarterSec);
            }

            if (startStage < 5)
            {
                var sw = Stopwatch.StartNew();
                int matches = Math.Max(4, arenaMatchesPerPair);
                var cfgs = new List<BatchSimConfig>();
                var isBlue = new List<bool>();
                BuildStandardOneLanePairs(cfgs, isBlue, cand, null, BotBrainKind.V050, matches / 2, seedStart + 500, RosterPresetKind.OneVsOne);
                BuildStandardOneLanePairs(cfgs, isBlue, cand, v060Stage2, BotBrainKind.V060, matches / 2, seedStart + 550, RosterPresetKind.TwoVsTwo);
                List<MatchSimResult> res = threads > 1 ? LaneMatchSimulator.RunBatchParallel(cfgs, threads) : LaneMatchSimulator.RunBatch(cfgs);
                ComputeWinRate(res, isBlue, out double wr, out int w, out int l, out int to, out double avgGoldDiff);
                sw.Stop();
                RecordStage(ckpt, ckptPath, 5, "Stage5_OneLaneMacroEconomy", "Standard_OneLane 1v1 vs V050 + 2v2 vs V060_Stage2",
                    wr * 100.0, 50.0, wr >= 0.70 && to == 0, $"{w}W-{l}L TO={to} AvgGoldDiff={avgGoldDiff:+0;-0;0}", sw.Elapsed.TotalSeconds);
            }

            if (startStage < 6)
            {
                var sw = Stopwatch.StartNew();
                int m = Math.Max(4, arenaMatchesPerPair);
                ArenaEvalStats vsV050 = BotOptimizer.RunPairedArenaEval("Curr6_vs_V050", BotBrainKind.V060, BotDifficulty.Advanced, cand,
                    BotBrainKind.V050, BotDifficulty.Advanced, null, m, threads, seedStart + 600, string.Empty);
                ArenaEvalStats vsStage2 = BotOptimizer.RunPairedArenaEval("Curr6_vs_Stage2", BotBrainKind.V060, BotDifficulty.Advanced, cand,
                    BotBrainKind.V060, BotDifficulty.Advanced, v060Stage2, m, threads, seedStart + 640, string.Empty);
                ArenaEvalStats vsJungle = BotOptimizer.RunPairedArenaEval("Curr6_vs_TeacherJungle", BotBrainKind.V060, BotDifficulty.Advanced, cand,
                    BotBrainKind.V060, BotDifficulty.Advanced, BotPolicyConfig.CreateSpecialistTeacher(BotSpecialistKind.JungleTempo), m, threads, seedStart + 680, string.Empty);
                sw.Stop();
                double avgWr = (vsV050.winRate + vsStage2.winRate + vsJungle.winRate) / 3.0;
                int totalTo = vsV050.timeouts + vsStage2.timeouts + vsJungle.timeouts;
                RecordStage(ckpt, ckptPath, 6, "Stage6_Sylvan6v6MultiStyle", "Paired 6v6 vs V050, V060_Stage2, and Teacher_JungleTempo",
                    avgWr * 100.0, 50.0, vsV050.winRate >= 0.85 && vsStage2.winRate >= 0.65 && avgWr >= 0.65 && totalTo == 0,
                    $"vsV050={vsV050.winRate * 100.0:0.0}% vsStage2={vsStage2.winRate * 100.0:0.0}% vsJungle={vsJungle.winRate * 100.0:0.0}% TO={totalTo}", sw.Elapsed.TotalSeconds);
            }

            if (startStage < 7)
            {
                var sw = Stopwatch.StartNew();
                bool fowOk = RlPolicyTrainer.RunStrictFoWPurityAudit(out string fowReport);
                int m = Math.Max(6, arenaMatchesPerPair);
                ArenaEvalStats vsStage2C = BotOptimizer.RunPairedArenaEval("Curr7_HeldOut_vs_Stage2C", BotBrainKind.V060, BotDifficulty.Advanced, cand,
                    BotBrainKind.V060, BotDifficulty.Advanced, v060Stage2C, m, threads, seedStart + 700, string.Empty);
                sw.Stop();
                RecordStage(ckpt, ckptPath, 7, "Stage7_AdversarialHeldOutAndFoW", "Unseen held-out 6v6 vs V060_Stage2C + FoW Zero-Cheat Gate",
                    vsStage2C.winRate * 100.0, 50.0, fowOk && vsStage2C.winRate >= 0.50 && vsStage2C.timeouts == 0,
                    $"FoW={fowReport} | vsStage2C={vsStage2C.wins}W-{vsStage2C.losses}L ({vsStage2C.winRate * 100.0:0.0}%, Gold {vsStage2C.avgGoldDiff:+0;-0;0}, TO={vsStage2C.timeouts})", sw.Elapsed.TotalSeconds);
            }

            var sb = new StringBuilder();
            sb.AppendLine($"=== 7-Stage Progressive Curriculum Academy Summary ({cand.label}) ===");
            int passedCount = 0;
            foreach (CurriculumStageResult r in ckpt.results)
            {
                if (r.passed) passedCount++;
                sb.AppendLine($"  [{(r.passed ? "PASS" : "FAIL")}] Stage {r.stageIndex} {r.stageName,-30} | Score={r.primaryScore,6:0.00} (Ref={r.baselineScore,5:0.00}) | {r.wallSec,5:0.0}s | {r.details}");
            }
            sb.AppendLine($"Overall Passed: {passedCount}/{ckpt.results.Count}");
            string summary = sb.ToString();
            File.WriteAllText(summaryPath, summary, new UTF8Encoding(false));
            Console.WriteLine(summary);
            return passedCount == ckpt.results.Count ? 0 : 1;
        }

        private static double EvalMechSubset(string[] names, MechanicalBenchmarkReport rep, out string breakdown)
        {
            double sum = 0.0;
            int cnt = 0;
            var parts = new List<string>(names.Length);
            if (rep != null && rep.scenarios != null)
            {
                foreach (string nm in names)
                {
                    foreach (ScenarioSummary s in rep.scenarios)
                    {
                        if (string.Equals(s.name, nm, StringComparison.Ordinal))
                        {
                            sum += s.compositeScore;
                            cnt++;
                            parts.Add($"{nm.Substring(0, 2)}={s.compositeScore:0.0}");
                            break;
                        }
                    }
                }
            }
            breakdown = string.Join(" ", parts);
            return cnt > 0 ? sum / cnt : 0.0;
        }

        private static void BuildStandardOneLanePairs(
            List<BatchSimConfig> cfgs, List<bool> candIsBlue,
            BotPolicyConfig cand, BotPolicyConfig opp, BotBrainKind oppBrain,
            int pairs, int seedBase, RosterPresetKind preset)
        {
            for (int k = 0; k < pairs; k++)
            {
                int seed = seedBase + k;
                cfgs.Add(new BatchSimConfig
                {
                    label = $"c5_{k}_A",
                    seed = seed,
                    matchMode = MatchModeId.Standard_OneLane,
                    presetKind = preset,
                    referenceMoveSpeed = 2.40f,
                    difficulty = BotDifficulty.Advanced,
                    brainKind = BotBrainKind.V060,
                    redBrainOverride = oppBrain,
                    redDifficultyOverride = BotDifficulty.Advanced,
                    bluePolicy = cand,
                    redPolicy = opp,
                    personalityVariation = true,
                    maxMatchMinutes = 75f,
                    enableAnomalyTracking = false,
                });
                candIsBlue.Add(true);

                cfgs.Add(new BatchSimConfig
                {
                    label = $"c5_{k}_B",
                    seed = seed,
                    matchMode = MatchModeId.Standard_OneLane,
                    presetKind = preset,
                    referenceMoveSpeed = 2.40f,
                    difficulty = BotDifficulty.Advanced,
                    brainKind = oppBrain,
                    redBrainOverride = BotBrainKind.V060,
                    redDifficultyOverride = BotDifficulty.Advanced,
                    bluePolicy = opp,
                    redPolicy = cand,
                    personalityVariation = true,
                    maxMatchMinutes = 75f,
                    enableAnomalyTracking = false,
                });
                candIsBlue.Add(false);
            }
        }

        private static void ComputeWinRate(List<MatchSimResult> res, List<bool> isBlue, out double wr, out int wins, out int losses, out int to, out double avgGoldDiff)
        {
            wins = 0; losses = 0; to = 0;
            double gSum = 0.0;
            for (int i = 0; i < res.Count; i++)
            {
                MatchSimResult r = res[i];
                bool cb = isBlue[i];
                int gDiff = cb ? (r.blueGoldTotal - r.redGoldTotal) : (r.redGoldTotal - r.blueGoldTotal);
                gSum += gDiff;
                if (!r.completedVictory || r.winnerTeam < 0) to++;
                else if ((r.winnerTeam == 0 && cb) || (r.winnerTeam == 1 && !cb)) wins++;
                else losses++;
            }
            int dec = wins + losses;
            wr = dec > 0 ? (double)wins / dec : 0.0;
            avgGoldDiff = res.Count > 0 ? gSum / res.Count : 0.0;
        }

        private static void RecordStage(
            CurriculumCheckpoint ckpt, string ckptPath, int idx, string name, string desc,
            double score, double baseScore, bool passed, string details, double wallSec)
        {
            var entry = new CurriculumStageResult
            {
                stageIndex = idx,
                stageName = name,
                description = desc,
                primaryScore = score,
                baselineScore = baseScore,
                passed = passed,
                details = details,
                wallSec = wallSec,
            };
            ckpt.results.RemoveAll(r => r.stageIndex == idx);
            ckpt.results.Add(entry);
            ckpt.stagesCompleted = Math.Max(ckpt.stagesCompleted, idx);
            File.WriteAllText(ckptPath, JsonSerializer.Serialize(ckpt, BotOptimizer.JsonPretty), new UTF8Encoding(false));
            Console.WriteLine($"[{(passed ? "PASS" : "FAIL")}] Stage {idx} {name}: Score={score:0.00} (Ref={baseScore:0.00}) ({wallSec:0.0}s) | {details}");
        }
    }
}
