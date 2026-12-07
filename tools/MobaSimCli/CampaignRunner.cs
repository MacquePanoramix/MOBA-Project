using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using Moba.LaneSlice;

namespace MobaSimCli
{
    internal sealed class CampaignCandidateResult
    {
        public string name = string.Empty;
        public string policyPath = string.Empty;
        public string learnedPath = string.Empty;
        public double heldOutWinRate;
        public int heldOutWins;
        public int heldOutLosses;
        public int heldOutTimeouts;
        public double avgGoldDiff;
        public double avgStructDiff;
        public int totalAnomalies;
        public double mechComposite;
    }

    internal sealed class CampaignCheckpointState
    {
        public bool phase1CmaDone;
        public bool phase2DistillDone;
        public bool phase3PpoADone;
        public bool phase3PpoBDone;
        public bool phase4GateDone;
        public string leaguePolicyPath = string.Empty;
        public string distilledModelPath = string.Empty;
        public string ppoAModelPath = string.Empty;
        public string ppoBModelPath = string.Empty;
        public string championName = "V060_Stage2C";
        public double championWinRate;
        public double championGoldDiff;
        public List<CampaignCandidateResult> gateResults = new List<CampaignCandidateResult>();
    }

    internal struct CampaignOptions
    {
        public int cmaGens;
        public int cmaPop;
        public int cmaMatches;
        public int distillMatches;
        public int distillEpochs;
        public int ppoIters;
        public int ppoRollouts;
        public int ppoEval;
        public int ppoEpochs;
        public int gateMatches;
        public int threads;
        public int seedStart;
        public string outDir;
    }

    /// <summary>
    /// Assistant-independent, atomically checkpointed Stage 4A training campaign orchestrator.
    /// Chains League CMA-ES -> Residual AWR Distillation -> Multi-Config CTDE MAPPO/PPO
    /// -> Strict Unseen Held-Out Gate (vs V060_Stage2C + Mech17 + FoW Zero-Cheat Audit).
    /// </summary>
    internal static class CampaignRunner
    {
        public static int RunCampaign(CampaignOptions opts)
        {
            Directory.CreateDirectory(opts.outDir);
            string ckptPath = Path.Combine(opts.outDir, "campaign_state.json");
            string progPath = Path.Combine(opts.outDir, "campaign_progress.md");
            string summaryPath = Path.Combine(opts.outDir, "campaign_summary.txt");

            CampaignCheckpointState state = LoadState(ckptPath);
            string cmaDir = Path.Combine(opts.outDir, "phase1_league_cmaes");
            string distillDir = Path.Combine(opts.outDir, "phase2_distill_v2");
            string ppoADir = Path.Combine(opts.outDir, "phase3_ppo_a_stage2c_base");
            string ppoBDir = Path.Combine(opts.outDir, "phase3_ppo_b_cmaes_base");
            string gateDir = Path.Combine(opts.outDir, "phase4_heldout_gates");

            var totalSw = Stopwatch.StartNew();
            WriteProgressMarkdown(progPath, state, "Running", "Initializing Stage 4A autonomous campaign...");

            // Strict FoW audit upfront
            if (!RlPolicyTrainer.RunStrictFoWPurityAudit(out string fowRep))
            {
                Console.Error.WriteLine($"[Campaign] Aborting: Strict FoW purity check failed: {fowRep}");
                return 1;
            }
            Console.WriteLine($"[Campaign] Pre-flight FoW audit: {fowRep}");

            // Phase 1: League CMA-ES (28 strategic/lookahead parameters)
            if (!state.phase1CmaDone)
            {
                WriteProgressMarkdown(progPath, state, "Phase 1/4: League CMA-ES", $"gens={opts.cmaGens} pop={opts.cmaPop} arenaMatches={opts.cmaMatches}");
                LeagueManager.RunLeagueCmaEs(opts.cmaGens, opts.cmaPop, 4, opts.cmaMatches, opts.threads, opts.seedStart + 1000, cmaDir);
                string candPath = Path.Combine(cmaDir, "best_league_params.json");
                state.leaguePolicyPath = File.Exists(candPath) ? candPath : string.Empty;
                state.phase1CmaDone = true;
                SaveStateAtomic(ckptPath, state);
            }

            // Phase 2: Residual AWR Policy Distillation (32-dim Macro + 18-dim Tactical)
            if (!state.phase2DistillDone)
            {
                WriteProgressMarkdown(progPath, state, "Phase 2/4: Residual AWR Distillation", $"matches={opts.distillMatches} epochs={opts.distillEpochs}");
                RlPolicyTrainer.RunDistillPolicy(opts.distillMatches, opts.distillEpochs, opts.threads, opts.seedStart + 10000, distillDir, state.leaguePolicyPath);
                string distPath = Path.Combine(distillDir, "distilled_learned_model.json");
                state.distilledModelPath = File.Exists(distPath) ? distPath : string.Empty;
                state.phase2DistillDone = true;
                SaveStateAtomic(ckptPath, state);
            }

            // Phase 3A: CTDE MAPPO/PPO Config A (Stage 2C policy params + Distilled v2 actor init)
            if (!state.phase3PpoADone)
            {
                WriteProgressMarkdown(progPath, state, "Phase 3A/4: MAPPO/PPO Config A", $"iters={opts.ppoIters} rollouts={opts.ppoRollouts} lr=0.00075 blend=0.35");
                PpoTrainResult resA = RlPolicyTrainer.RunTrainPpoWithResult(new PpoTrainOptions
                {
                    initPolicyPath = string.Empty,
                    initLearnedPath = state.distilledModelPath,
                    iterations = opts.ppoIters,
                    rolloutMatches = opts.ppoRollouts,
                    evalMatches = opts.ppoEval,
                    epochs = opts.ppoEpochs,
                    threads = opts.threads,
                    seedStart = opts.seedStart + 20000,
                    outDir = ppoADir,
                    learningRate = 0.00075f,
                    stratBlendScale = 0.35f,
                    tacBlendScale = 0.38f,
                    tempStart = 0.24f,
                    tempEnd = 0.10f,
                    entropyCoef = 0.012f,
                    diverseModes = true,
                });
                state.ppoAModelPath = File.Exists(resA.bestModelPath) ? resA.bestModelPath : string.Empty;
                state.phase3PpoADone = true;
                SaveStateAtomic(ckptPath, state);
            }

            // Phase 3B: CTDE MAPPO/PPO Config B (League CMA-ES policy params + higher blend/lower LR)
            if (!state.phase3PpoBDone)
            {
                WriteProgressMarkdown(progPath, state, "Phase 3B/4: MAPPO/PPO Config B", $"iters={opts.ppoIters} rollouts={opts.ppoRollouts} lr=0.00055 blend=0.42");
                PpoTrainResult resB = RlPolicyTrainer.RunTrainPpoWithResult(new PpoTrainOptions
                {
                    initPolicyPath = state.leaguePolicyPath,
                    initLearnedPath = state.distilledModelPath,
                    iterations = opts.ppoIters,
                    rolloutMatches = opts.ppoRollouts,
                    evalMatches = opts.ppoEval,
                    epochs = opts.ppoEpochs,
                    threads = opts.threads,
                    seedStart = opts.seedStart + 35000,
                    outDir = ppoBDir,
                    learningRate = 0.00055f,
                    stratBlendScale = 0.42f,
                    tacBlendScale = 0.42f,
                    tempStart = 0.22f,
                    tempEnd = 0.09f,
                    entropyCoef = 0.014f,
                    diverseModes = true,
                });
                state.ppoBModelPath = File.Exists(resB.bestModelPath) ? resB.bestModelPath : string.Empty;
                state.phase3PpoBDone = true;
                SaveStateAtomic(ckptPath, state);
            }

            // Phase 4: Strict Independent Held-Out Gates vs V060_Stage2C
            if (!state.phase4GateDone)
            {
                Directory.CreateDirectory(gateDir);
                state.gateResults.Clear();
                WriteProgressMarkdown(progPath, state, "Phase 4/4: Independent Held-Out Gates", $"matches={opts.gateMatches} side-swapped pairs vs V060_Stage2C");

                var candidates = new List<(string name, string pol, string lrn)>();
                if (!string.IsNullOrEmpty(state.leaguePolicyPath) && File.Exists(state.leaguePolicyPath))
                    candidates.Add(("League_CMAES", state.leaguePolicyPath, string.Empty));
                if (!string.IsNullOrEmpty(state.distilledModelPath) && File.Exists(state.distilledModelPath))
                    candidates.Add(("Distilled_v2", string.Empty, state.distilledModelPath));
                if (!string.IsNullOrEmpty(state.ppoAModelPath) && File.Exists(state.ppoAModelPath))
                    candidates.Add(("MAPPO_v2_ConfigA", string.Empty, state.ppoAModelPath));
                if (!string.IsNullOrEmpty(state.ppoBModelPath) && File.Exists(state.ppoBModelPath))
                    candidates.Add(("CMAES_plus_MAPPO_ConfigB", state.leaguePolicyPath, state.ppoBModelPath));

                BotPolicyConfig baseline = BotPolicyConfig.DefaultV060();
                double bestScore = -999.0;
                for (int i = 0; i < candidates.Count; i++)
                {
                    var c = candidates[i];
                    BotPolicyConfig cfg = BotOptimizer.BuildPolicyConfig(c.pol, c.lrn);
                    cfg.label = c.name;
                    string cGateDir = Path.Combine(gateDir, c.name);

                    ArenaEvalStats st = BotOptimizer.RunPairedArenaEval(
                        c.name + "_vs_Stage2C",
                        BotBrainKind.V060, BotDifficulty.Advanced, cfg,
                        BotBrainKind.V060, BotDifficulty.Advanced, baseline,
                        opts.gateMatches, opts.threads, opts.seedStart + 80000 + i * 200, cGateDir);

                    MechanicalBenchmarkReport mech = LaneMechanicalBenchmarks.RunAllScenarios(
                        6, opts.seedStart + 90000 + i * 50, BotBrainKind.V060, BotDifficulty.Expert, opts.threads, cfg, null);

                    var cr = new CampaignCandidateResult
                    {
                        name = c.name,
                        policyPath = c.pol,
                        learnedPath = c.lrn,
                        heldOutWinRate = st.winRate,
                        heldOutWins = st.wins,
                        heldOutLosses = st.losses,
                        heldOutTimeouts = st.timeouts,
                        avgGoldDiff = st.avgGoldDiff,
                        avgStructDiff = st.avgStructDiff,
                        totalAnomalies = st.totalAnomalies,
                        mechComposite = mech.overallCompositeScore,
                    };
                    state.gateResults.Add(cr);

                    double rankScore = st.winRate * 100.0 + Math.Clamp(st.avgGoldDiff / 1000.0, -5.0, 5.0);
                    if (st.winRate >= 0.56 && rankScore > bestScore)
                    {
                        bestScore = rankScore;
                        state.championName = c.name;
                        state.championWinRate = st.winRate;
                        state.championGoldDiff = st.avgGoldDiff;
                    }
                }

                state.phase4GateDone = true;
                SaveStateAtomic(ckptPath, state);
            }

            totalSw.Stop();
            bool verifiedFow = RlPolicyTrainer.RunStrictFoWPurityAudit(out string finalFowRep);
            var sb = new StringBuilder();
            sb.AppendLine($"=== Stage 4A Autonomous Training Campaign Summary ({totalSw.Elapsed.TotalSeconds:0.0}s) ===");
            sb.AppendLine($"FoW Zero-Cheat Audit: {(verifiedFow ? "PASS" : "FAIL")} | {finalFowRep}");
            sb.AppendLine($"Recommended Default: {state.championName} (HeldOutWR={state.championWinRate * 100.0:0.00}%, GoldDiff={state.championGoldDiff:+0;-0;0})");
            for (int i = 0; i < state.gateResults.Count; i++)
            {
                CampaignCandidateResult g = state.gateResults[i];
                sb.AppendLine($"  {g.name,-26} | WR={g.heldOutWinRate * 100.0,5:0.0}% ({g.heldOutWins}W-{g.heldOutLosses}L-{g.heldOutTimeouts}T) | Gold={g.avgGoldDiff,+6:+0;-0;0} | Struct={g.avgStructDiff,+5:+0.0;-0.0;0.0} | Mech17={g.mechComposite,5:0.00} | Anom={g.totalAnomalies}");
            }
            string sumText = sb.ToString();
            File.WriteAllText(summaryPath, sumText, new UTF8Encoding(false));
            WriteProgressMarkdown(progPath, state, "Complete", $"Finished in {totalSw.Elapsed.TotalSeconds:0.0}s | FoW={finalFowRep}");
            Console.WriteLine(sumText);
            return verifiedFow ? 0 : 1;
        }

        private static CampaignCheckpointState LoadState(string path)
        {
            if (!File.Exists(path)) return new CampaignCheckpointState();
            return JsonSerializer.Deserialize<CampaignCheckpointState>(File.ReadAllText(path), BotOptimizer.JsonPretty)
                   ?? new CampaignCheckpointState();
        }

        private static void SaveStateAtomic(string path, CampaignCheckpointState state)
        {
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(state, BotOptimizer.JsonPretty), new UTF8Encoding(false));
            File.Move(tmp, path, overwrite: true);
        }

        private static void WriteProgressMarkdown(string path, CampaignCheckpointState st, string phase, string note)
        {
            var sb = new StringBuilder();
            sb.AppendLine("# Stage 4A Autonomous AI Training Progress");
            sb.AppendLine();
            sb.AppendLine($"- **Status:** {phase} ({DateTime.UtcNow:yyyy-MM-dd HH:mm:ss} UTC)");
            sb.AppendLine($"- **Note:** {note}");
            sb.AppendLine($"- **Checkpoints:** P1_CMA={(st.phase1CmaDone ? "DONE" : "pending")} | P2_Distill={(st.phase2DistillDone ? "DONE" : "pending")} | P3A_PPO={(st.phase3PpoADone ? "DONE" : "pending")} | P3B_PPO={(st.phase3PpoBDone ? "DONE" : "pending")} | P4_Gates={(st.phase4GateDone ? "DONE" : "pending")}");
            sb.AppendLine($"- **Default / Champion:** `{st.championName}` (WR={st.championWinRate * 100.0:0.00}%, Gold={st.championGoldDiff:+0;-0;0})");
            if (st.gateResults.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("| Candidate | Held-Out WR | W-L-T | Avg Gold Diff | Avg Struct Diff | Mech17 | Anomalies |");
                sb.AppendLine("|---|---:|---:|---:|---:|---:|---:|");
                for (int i = 0; i < st.gateResults.Count; i++)
                {
                    CampaignCandidateResult g = st.gateResults[i];
                    sb.AppendLine($"| `{g.name}` | {g.heldOutWinRate * 100.0:0.0}% | {g.heldOutWins}-{g.heldOutLosses}-{g.heldOutTimeouts} | {g.avgGoldDiff:+0;-0;0} | {g.avgStructDiff:+0.0;-0.0;0.0} | {g.mechComposite:0.00} | {g.totalAnomalies} |");
                }
            }
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
            File.Move(tmp, path, overwrite: true);
        }
    }
}
