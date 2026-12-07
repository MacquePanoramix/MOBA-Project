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
    internal sealed class LeagueAgentEntry
    {
        public string id = string.Empty;
        public string styleTag = "Balanced";
        public double elo = 1500.0;
        public int games;
        public int wins;
        public int losses;
        public int draws;
        public string brainKind = "V060";
        public string policyJsonPath = string.Empty;
        public string learnedJsonPath = string.Empty;
        public string specialistKind = "None";
        public bool isStage2Baseline;
        public bool isTrainable;

        public BotPolicyConfig BuildConfig(out BotBrainKind kind, out BotDifficulty diff)
        {
            diff = BotDifficulty.Advanced;
            if (!Enum.TryParse(brainKind, true, out kind)) kind = BotBrainKind.V060;
            if (kind != BotBrainKind.V060) return null;

            BotPolicyConfig cfg = isStage2Baseline
                ? BotPolicyConfig.CreateStage2Baseline()
                : BotPolicyConfig.DefaultV060();

            if (Enum.TryParse(specialistKind, true, out BotSpecialistKind sk) && sk != BotSpecialistKind.None)
            {
                cfg = BotPolicyConfig.CreateSpecialistTeacher(sk);
            }
            if (!string.IsNullOrEmpty(policyJsonPath) && File.Exists(policyJsonPath))
            {
                BotPolicyParams lp = BotOptimizer.LoadPolicyParams(policyJsonPath);
                if (lp != null) cfg.parameters = lp;
            }
            if (!string.IsNullOrEmpty(learnedJsonPath) && File.Exists(learnedJsonPath))
            {
                BotLearnedValueModel lm = BotOptimizer.LoadLearnedModel(learnedJsonPath);
                if (lm != null)
                {
                    cfg.learnedModel = lm;
                    cfg.enableLearnedModel = true;
                }
            }
            cfg.label = id;
            cfg.ppoExplorationTemp = 0f;
            return cfg;
        }
    }

    internal sealed class LeagueArchiveState
    {
        public int totalMatchesPlayed;
        public List<LeagueAgentEntry> agents = new List<LeagueAgentEntry>();
        public Dictionary<string, int> pairWins = new Dictionary<string, int>();
        public Dictionary<string, int> pairGames = new Dictionary<string, int>();
    }

    internal sealed class LeagueCmaCheckpoint
    {
        public int generationCompleted;
        public int totalGenerations;
        public float bestFitness;
        public float[] mean = Array.Empty<float>();
        public float[] sigma = Array.Empty<float>();
        public float[] bestParams = Array.Empty<float>();
        public List<float[]> leagueChampions = new List<float[]>();
    }

    /// <summary>
    /// Stage 2D Multi-Style League Self-Play Archive + Prioritized Fictitious Self-Play (PFSP)
    /// and League-backed 28-parameter Separable CMA-ES Optimizer.
    /// </summary>
    internal static class LeagueManager
    {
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

        public static LeagueArchiveState LoadOrCreateDefaultLeague(string archivePath, string extraPolicyPath, string extraLearnedPath, string extraId)
        {
            LeagueArchiveState state = File.Exists(archivePath)
                ? (JsonSerializer.Deserialize<LeagueArchiveState>(File.ReadAllText(archivePath), BotOptimizer.JsonPretty) ?? new LeagueArchiveState())
                : new LeagueArchiveState();

            EnsureAgent(state, "LegacyV04", "Baseline_V04", 1000.0, "LegacyV04", BotSpecialistKind.None, false);
            EnsureAgent(state, "V050", "Baseline_V050", 1200.0, "V050", BotSpecialistKind.None, false);
            EnsureAgent(state, "V060_Stage2", "Baseline_Stage2", 1400.0, "V060", BotSpecialistKind.None, true);
            EnsureAgent(state, "V060_Stage2C", "Generalist_Stage2C", 1550.0, "V060", BotSpecialistKind.None, false);
            EnsureAgent(state, "Teacher_LaneFarmer", "FarmScaler", 1500.0, "V060", BotSpecialistKind.LaneFarmer, false);
            EnsureAgent(state, "Teacher_MacroObjective", "ObjectiveControl", 1500.0, "V060", BotSpecialistKind.MacroObjective, false);
            EnsureAgent(state, "Teacher_TeamfightBrawler", "AggressiveSkirmish", 1500.0, "V060", BotSpecialistKind.TeamfightBrawler, false);
            EnsureAgent(state, "Teacher_SplitPushSiege", "SplitPushSiege", 1500.0, "V060", BotSpecialistKind.SplitPushSiege, false);
            EnsureAgent(state, "Teacher_JungleTempo", "JungleTempo", 1500.0, "V060", BotSpecialistKind.JungleTempo, false);
            EnsureAgent(state, "Teacher_DefensiveCounter", "DefensiveCounter", 1500.0, "V060", BotSpecialistKind.DefensiveCounter, false);

            if (!string.IsNullOrEmpty(extraPolicyPath) || !string.IsNullOrEmpty(extraLearnedPath))
            {
                string id = string.IsNullOrEmpty(extraId) ? "Stage2D_Candidate" : extraId;
                LeagueAgentEntry existing = state.agents.Find(a => string.Equals(a.id, id, StringComparison.Ordinal));
                if (existing == null)
                {
                    existing = new LeagueAgentEntry { id = id, styleTag = "TrainedStage2D", elo = 1550.0, isTrainable = true };
                    state.agents.Add(existing);
                }
                existing.policyJsonPath = extraPolicyPath ?? string.Empty;
                existing.learnedJsonPath = extraLearnedPath ?? string.Empty;
            }
            return state;
        }

        private static void EnsureAgent(LeagueArchiveState state, string id, string style, double initElo, string brain, BotSpecialistKind sk, bool stage2Base)
        {
            if (state.agents.Exists(a => string.Equals(a.id, id, StringComparison.Ordinal))) return;
            state.agents.Add(new LeagueAgentEntry
            {
                id = id,
                styleTag = style,
                elo = initElo,
                brainKind = brain,
                specialistKind = sk.ToString(),
                isStage2Baseline = stage2Base,
            });
        }

        public static List<LeagueAgentEntry> SelectPfspOpponents(LeagueArchiveState archive, string subjectId, int count, ref uint rng)
        {
            var pool = archive.agents.Where(a => !string.Equals(a.id, subjectId, StringComparison.Ordinal) &&
                !string.Equals(a.id, "LegacyV04", StringComparison.Ordinal)).ToList();
            if (pool.Count == 0) return new List<LeagueAgentEntry>();

            var weights = new double[pool.Count];
            double totalW = 0.0;
            for (int i = 0; i < pool.Count; i++)
            {
                string key = $"{subjectId}__vs__{pool[i].id}";
                int g = archive.pairGames.TryGetValue(key, out int pg) ? pg : 0;
                int w = archive.pairWins.TryGetValue(key, out int pw) ? pw : 0;
                double wr = g > 0 ? (double)w / g : (pool[i].id == "V050" ? 0.90 : 0.48);
                // Prioritized Fictitious Self-Play: higher weight on opponents that beat or challenge us
                double pwf = Math.Pow(Math.Max(0.05, 1.0 - wr), 1.5) + 0.12;
                weights[i] = pwf;
                totalW += pwf;
            }

            var picked = new List<LeagueAgentEntry>(count);
            for (int c = 0; c < count; c++)
            {
                rng ^= rng << 13; rng ^= rng >> 17; rng ^= rng << 5;
                double r = ((rng & 0x00FFFFFFu) / 16777216.0) * totalW;
                double acc = 0.0;
                LeagueAgentEntry sel = pool[pool.Count - 1];
                for (int i = 0; i < pool.Count; i++)
                {
                    acc += weights[i];
                    if (r <= acc) { sel = pool[i]; break; }
                }
                picked.Add(sel);
            }
            return picked;
        }

        public static int RunLeagueEval(
            int rounds, int threads, int seedStart, string outDir,
            string extraPolicyPath, string extraLearnedPath, string extraId)
        {
            Directory.CreateDirectory(outDir);
            string archivePath = Path.Combine(outDir, "league_archive.json");
            LeagueArchiveState state = LoadOrCreateDefaultLeague(archivePath, extraPolicyPath, extraLearnedPath, extraId);

            var cfgs = new List<BatchSimConfig>();
            var pairBlueIdx = new List<int>();
            var pairRedIdx = new List<int>();
            uint rng = (uint)(seedStart * 6133 + 17);

            int n = state.agents.Count;
            // Round-robin focusing active V060 contenders against diverse styles + V050/Stage2 baselines
            for (int r = 0; r < rounds; r++)
            {
                for (int i = 0; i < n; i++)
                {
                    LeagueAgentEntry a = state.agents[i];
                    if (string.Equals(a.id, "LegacyV04", StringComparison.Ordinal)) continue;
                    // Focus candidate / Stage2C / specialists vs PFSP partner
                    List<LeagueAgentEntry> opps = SelectPfspOpponents(state, a.id, 1, ref rng);
                    if (opps.Count == 0) continue;
                    LeagueAgentEntry b = opps[0];
                    int bi = state.agents.IndexOf(b);

                    BotPolicyConfig aPol = a.BuildConfig(out BotBrainKind aBrain, out BotDifficulty aDiff);
                    BotPolicyConfig bPol = b.BuildConfig(out BotBrainKind bBrain, out BotDifficulty bDiff);

                    RosterPresetKind pk = ((r + i) & 1) == 0
                        ? RosterPresetKind.SixVsSixAsymmetricMirrored
                        : RosterPresetKind.SixVsSixMirrored;
                    int s = seedStart + r * 100 + i;

                    cfgs.Add(new BatchSimConfig
                    {
                        label = $"lg_{a.id}_vs_{b.id}_A",
                        seed = s,
                        matchMode = MatchModeId.SylvanMeridian_6v6,
                        presetKind = pk,
                        referenceMoveSpeed = 2.40f,
                        difficulty = aDiff,
                        brainKind = aBrain,
                        redBrainOverride = bBrain,
                        redDifficultyOverride = bDiff,
                        bluePolicy = aPol,
                        redPolicy = bPol,
                        personalityVariation = true,
                        maxMatchMinutes = 75f,
                        enableAnomalyTracking = false,
                    });
                    pairBlueIdx.Add(i);
                    pairRedIdx.Add(bi);

                    cfgs.Add(new BatchSimConfig
                    {
                        label = $"lg_{a.id}_vs_{b.id}_B",
                        seed = s,
                        matchMode = MatchModeId.SylvanMeridian_6v6,
                        presetKind = pk,
                        referenceMoveSpeed = 2.40f,
                        difficulty = bDiff,
                        brainKind = bBrain,
                        redBrainOverride = aBrain,
                        redDifficultyOverride = aDiff,
                        bluePolicy = bPol,
                        redPolicy = aPol,
                        personalityVariation = true,
                        maxMatchMinutes = 75f,
                        enableAnomalyTracking = false,
                    });
                    pairBlueIdx.Add(bi);
                    pairRedIdx.Add(i);
                }
            }

            var sw = Stopwatch.StartNew();
            List<MatchSimResult> results = threads > 1 ? LaneMatchSimulator.RunBatchParallel(cfgs, threads) : LaneMatchSimulator.RunBatch(cfgs);
            sw.Stop();

            for (int m = 0; m < results.Count; m++)
            {
                MatchSimResult res = results[m];
                LeagueAgentEntry blue = state.agents[pairBlueIdx[m]];
                LeagueAgentEntry red = state.agents[pairRedIdx[m]];

                double actualBlue = !res.completedVictory || res.winnerTeam < 0 ? 0.5 : (res.winnerTeam == 0 ? 1.0 : 0.0);
                double expectedBlue = 1.0 / (1.0 + Math.Pow(10.0, (red.elo - blue.elo) / 400.0));
                const double K = 24.0;
                double delta = K * (actualBlue - expectedBlue);
                blue.elo += delta;
                red.elo -= delta;

                blue.games++; red.games++;
                if (actualBlue > 0.75) { blue.wins++; red.losses++; RecordPair(state, blue.id, red.id, 1); RecordPair(state, red.id, blue.id, 0); }
                else if (actualBlue < 0.25) { red.wins++; blue.losses++; RecordPair(state, blue.id, red.id, 0); RecordPair(state, red.id, blue.id, 1); }
                else { blue.draws++; red.draws++; }
                state.totalMatchesPlayed++;
            }

            File.WriteAllText(archivePath, JsonSerializer.Serialize(state, BotOptimizer.JsonPretty), new UTF8Encoding(false));

            var ordered = state.agents.OrderByDescending(a => a.elo).ToList();
            var csv = new StringBuilder("rank,id,style,elo,games,wins,losses,draws,winrate\n");
            var sb = new StringBuilder();
            sb.AppendLine($"=== Multi-Style League Standings ({results.Count} new matches, total={state.totalMatchesPlayed}, wall={sw.Elapsed.TotalSeconds:0.0}s) ===");
            for (int r = 0; r < ordered.Count; r++)
            {
                LeagueAgentEntry e = ordered[r];
                double wr = e.games > 0 ? 100.0 * e.wins / e.games : 0.0;
                sb.AppendLine($"  #{r + 1,2} {e.id,-26} [{e.styleTag,-18}] Elo={e.elo,6:0.0} | {e.wins}W-{e.losses}L-{e.draws}D ({wr,5:0.0}%)");
                csv.AppendLine($"{r + 1},{e.id},{e.styleTag},{e.elo:0.0},{e.games},{e.wins},{e.losses},{e.draws},{wr:0.0}");
            }
            string summary = sb.ToString();
            File.WriteAllText(Path.Combine(outDir, "league_standings.csv"), csv.ToString(), new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(outDir, "league_summary.txt"), summary, new UTF8Encoding(false));
            Console.WriteLine(summary);
            return 0;
        }

        private static void RecordPair(LeagueArchiveState st, string sub, string opp, int win)
        {
            string k = $"{sub}__vs__{opp}";
            st.pairGames[k] = st.pairGames.TryGetValue(k, out int g) ? g + 1 : 1;
            st.pairWins[k] = st.pairWins.TryGetValue(k, out int w) ? w + win : win;
        }

        public static int RunLeagueCmaEs(
            int generations, int popSize, int mechEnc, int arenaMatchesPerCand, int threads, int seedStart, string outDir)
        {
            Directory.CreateDirectory(outDir);
            string ckptPath = Path.Combine(outDir, "league_cmaes_checkpoint.json");
            string bestPath = Path.Combine(outDir, "best_league_params.json");
            string logPath = Path.Combine(outDir, "league_cmaes_log.csv");

            const int Dim = BotPolicyParams.ParameterCount;
            BotPolicyParams stage2CSeed = BotPolicyParams.CreateBakedV060();
            float[] mean = Normalize(stage2CSeed.ToVector());
            float[] sigma = new float[Dim];
            for (int d = 0; d < Dim; d++) sigma[d] = 0.09f;

            float[] bestVec = stage2CSeed.ToVector();
            float bestFitness = float.MinValue;
            int startGen = 0;

            var opponents = new List<(string name, BotBrainKind brain, BotPolicyConfig cfg)>
            {
                ("V060_Stage2C", BotBrainKind.V060, BotPolicyConfig.DefaultV060()),
                ("Teacher_JungleTempo", BotBrainKind.V060, BotPolicyConfig.CreateSpecialistTeacher(BotSpecialistKind.JungleTempo)),
                ("Teacher_TeamfightBrawler", BotBrainKind.V060, BotPolicyConfig.CreateSpecialistTeacher(BotSpecialistKind.TeamfightBrawler)),
                ("Teacher_SplitPushSiege", BotBrainKind.V060, BotPolicyConfig.CreateSpecialistTeacher(BotSpecialistKind.SplitPushSiege)),
                ("V050", BotBrainKind.V050, null),
            };

            if (File.Exists(ckptPath))
            {
                var ck = JsonSerializer.Deserialize<LeagueCmaCheckpoint>(File.ReadAllText(ckptPath), BotOptimizer.JsonPretty);
                if (ck != null && ck.mean != null && ck.mean.Length == Dim && ck.sigma != null && ck.sigma.Length == Dim)
                {
                    startGen = ck.generationCompleted;
                    mean = ck.mean;
                    sigma = ck.sigma;
                    bestFitness = ck.bestFitness;
                    if (ck.bestParams != null && ck.bestParams.Length == Dim) bestVec = ck.bestParams;
                    if (ck.leagueChampions != null)
                    {
                        for (int i = 0; i < ck.leagueChampions.Count && i < 2; i++)
                        {
                            var cp = new BotPolicyParams();
                            cp.FromVector(ck.leagueChampions[i]);
                            BotPolicyConfig cCfg = BotPolicyConfig.DefaultV060();
                            cCfg.parameters = cp;
                            opponents.Add(($"Champ_{i + 1}", BotBrainKind.V060, cCfg));
                        }
                    }
                    Console.WriteLine($"Resuming League CMA-ES from gen {startGen}/{generations} (bestFit={bestFitness:0.0000})");
                }
            }
            else
            {
                File.WriteAllText(logPath, "gen,top_fit,best_fit,arena_wr,mech_score,avg_dur_m,anom_per_m,wall_sec\n", new UTF8Encoding(false));
            }

            if (startGen == 0)
            {
                BotPolicyConfig sCfg = BotPolicyConfig.DefaultV060();
                ArenaEvalStats b0 = EvaluateLeaguePopulation(new List<BotPolicyConfig> { sCfg }, opponents, Math.Max(4, arenaMatchesPerCand), mechEnc, threads, seedStart)[0];
                bestFitness = (float)b0.fitness;
                File.WriteAllText(bestPath, JsonSerializer.Serialize(stage2CSeed, BotOptimizer.JsonPretty), new UTF8Encoding(false));
                File.AppendAllText(logPath, $"0,{bestFitness:0.0000},{bestFitness:0.0000},{b0.winRate:0.0000},{b0.mechOverall:0.00},{b0.avgDurationMin:0.00},{b0.totalAnomalies / (double)Math.Max(1, b0.matches):0.00},{b0.wallSec:0.0}\n", new UTF8Encoding(false));
                Console.WriteLine($"League CMA-ES Gen 0 (Stage 2C Seed): Fit={bestFitness:0.0000} | LeagueWR={b0.winRate * 100.0:0.0}% Mech={b0.mechOverall:0.00}");
            }

            float[] weights = BuildLogRankWeights(popSize);
            uint rng = (uint)(seedStart * 8191 + 421 + startGen * 179);

            for (int gen = startGen + 1; gen <= generations; gen++)
            {
                if (IsStopRequested(outDir))
                {
                    Console.WriteLine($"[League CMA-ES] Graceful STOP_REQUESTED detected before Gen {gen}/{generations}; preserving checkpoint.");
                    break;
                }
                var sw = Stopwatch.StartNew();
                var candNorms = new List<float[]>(popSize);
                var candCfgs = new List<BotPolicyConfig>(popSize);

                for (int i = 0; i < popSize; i++)
                {
                    float[] x = new float[Dim];
                    if (i == 0)
                    {
                        float[] bn = Normalize(bestVec);
                        for (int d = 0; d < Dim; d++) x[d] = Mathf.Clamp01(0.65f * mean[d] + 0.35f * bn[d] + NextGaussian(ref rng) * sigma[d] * 0.45f);
                    }
                    else
                    {
                        for (int d = 0; d < Dim; d++) x[d] = Mathf.Clamp01(mean[d] + NextGaussian(ref rng) * sigma[d]);
                    }
                    candNorms.Add(x);
                    var p = new BotPolicyParams();
                    p.FromVector(Denormalize(x));
                    BotPolicyConfig cc = BotPolicyConfig.DefaultV060();
                    cc.parameters = p;
                    candCfgs.Add(cc);
                }

                List<ArenaEvalStats> popStats = EvaluateLeaguePopulation(candCfgs, opponents, Math.Max(4, arenaMatchesPerCand), mechEnc, threads, seedStart + gen * 100);
                int[] order = Enumerable.Range(0, popSize).OrderByDescending(i => popStats[i].fitness).ToArray();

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
                    sigma[d] = Mathf.Clamp(0.70f * sigma[d] + 0.30f * empStd * 1.12f, 0.02f, 0.22f);
                }

                ArenaEvalStats topSt = popStats[order[0]];
                if ((float)topSt.fitness > bestFitness)
                {
                    bestFitness = (float)topSt.fitness;
                    bestVec = Denormalize(candNorms[order[0]]);
                    var bp = new BotPolicyParams();
                    bp.FromVector(bestVec);
                    File.WriteAllText(bestPath, JsonSerializer.Serialize(bp, BotOptimizer.JsonPretty), new UTF8Encoding(false));
                    BotPolicyConfig ch = BotPolicyConfig.DefaultV060();
                    ch.parameters = bp.Clone();
                    if (opponents.Count < 7) opponents.Add(($"Champ_g{gen}", BotBrainKind.V060, ch));
                    else opponents[6] = ($"Champ_g{gen}", BotBrainKind.V060, ch);
                }

                sw.Stop();
                double anomM = topSt.totalAnomalies / (double)Math.Max(1, topSt.matches);
                Console.WriteLine($"League CMA-ES Gen {gen}/{generations} ({sw.Elapsed.TotalSeconds:0.0}s) | TopFit={topSt.fitness:0.0000} Best={bestFitness:0.0000} | WR={topSt.winRate * 100.0:0.0}% Mech={topSt.mechOverall:0.00}");
                File.AppendAllText(logPath, $"{gen},{topSt.fitness:0.0000},{bestFitness:0.0000},{topSt.winRate:0.0000},{topSt.mechOverall:0.00},{topSt.avgDurationMin:0.00},{anomM:0.00},{sw.Elapsed.TotalSeconds:0.0}\n", new UTF8Encoding(false));

                var ckOut = new LeagueCmaCheckpoint
                {
                    generationCompleted = gen,
                    totalGenerations = generations,
                    bestFitness = bestFitness,
                    mean = mean,
                    sigma = sigma,
                    bestParams = bestVec,
                    leagueChampions = opponents.Skip(5).Select(o => o.cfg.parameters.ToVector()).ToList(),
                };
                File.WriteAllText(ckptPath, JsonSerializer.Serialize(ckOut, BotOptimizer.JsonPretty), new UTF8Encoding(false));
            }
            return 0;
        }

        private static List<ArenaEvalStats> EvaluateLeaguePopulation(
            List<BotPolicyConfig> cands, List<(string name, BotBrainKind brain, BotPolicyConfig cfg)> opps,
            int arenaMatchesPerCand, int mechEnc, int threads, int seedBase)
        {
            int pairCount = Math.Max(2, (arenaMatchesPerCand + 1) / 2);
            int matchesPerCand = pairCount * 2;
            var allCfgs = new List<BatchSimConfig>(cands.Count * matchesPerCand);
            var owners = new List<int>(cands.Count * matchesPerCand);
            var isBlue = new List<bool>(cands.Count * matchesPerCand);

            for (int ci = 0; ci < cands.Count; ci++)
            {
                BotPolicyConfig cPol = cands[ci];
                for (int p = 0; p < pairCount; p++)
                {
                    var opp = opps[p % opps.Count];
                    RosterPresetKind pk = (p & 1) == 0 ? RosterPresetKind.SixVsSixAsymmetricMirrored : RosterPresetKind.SixVsSixMirrored;
                    int s = seedBase + p;

                    allCfgs.Add(new BatchSimConfig
                    {
                        label = $"lc{ci}_p{p}_A", seed = s, matchMode = MatchModeId.SylvanMeridian_6v6, presetKind = pk,
                        referenceMoveSpeed = 2.40f, difficulty = BotDifficulty.Advanced, brainKind = BotBrainKind.V060,
                        redBrainOverride = opp.brain, redDifficultyOverride = BotDifficulty.Advanced,
                        bluePolicy = cPol, redPolicy = opp.cfg, personalityVariation = true, maxMatchMinutes = 75f, enableAnomalyTracking = true,
                    });
                    owners.Add(ci); isBlue.Add(true);

                    allCfgs.Add(new BatchSimConfig
                    {
                        label = $"lc{ci}_p{p}_B", seed = s, matchMode = MatchModeId.SylvanMeridian_6v6, presetKind = pk,
                        referenceMoveSpeed = 2.40f, difficulty = BotDifficulty.Advanced, brainKind = opp.brain,
                        redBrainOverride = BotBrainKind.V060, redDifficultyOverride = BotDifficulty.Advanced,
                        bluePolicy = opp.cfg, redPolicy = cPol, personalityVariation = true, maxMatchMinutes = 75f, enableAnomalyTracking = true,
                    });
                    owners.Add(ci); isBlue.Add(false);
                }
            }

            var sw = Stopwatch.StartNew();
            List<MatchSimResult> results = threads > 1 ? LaneMatchSimulator.RunBatchParallel(allCfgs, threads) : LaneMatchSimulator.RunBatch(allCfgs);
            sw.Stop();

            var resPer = new List<MatchSimResult>[cands.Count];
            var sidePer = new List<bool>[cands.Count];
            for (int ci = 0; ci < cands.Count; ci++) { resPer[ci] = new List<MatchSimResult>(matchesPerCand); sidePer[ci] = new List<bool>(matchesPerCand); }
            for (int i = 0; i < results.Count; i++) { resPer[owners[i]].Add(results[i]); sidePer[owners[i]].Add(isBlue[i]); }

            var outStats = new List<ArenaEvalStats>(cands.Count);
            for (int ci = 0; ci < cands.Count; ci++)
            {
                ArenaEvalStats st = BotOptimizer.AggregateArenaStats($"lg_{ci}", "V060", "League", resPer[ci], sidePer[ci], sw.Elapsed.TotalSeconds / Math.Max(1, cands.Count));
                MechanicalBenchmarkReport mr = LaneMechanicalBenchmarks.RunAllScenarios(Math.Max(4, mechEnc), seedBase + 500, BotBrainKind.V060, BotDifficulty.Expert, threads, cands[ci], null);
                st.mechOverall = mr.overallCompositeScore;
                double candHardPerM = st.candHardCriticals / (double)Math.Max(1, st.matches);
                double candAnomPerM = st.candTotalAnomalies / (double)Math.Max(1, st.matches);
                double mechFloorPen = st.mechOverall < 78.5 ? 0.08 * (78.5 - st.mechOverall) : 0.0;
                st.passedCompetenceGates = st.candHardCriticals == 0 && st.timeouts == 0 && st.avgDurationMin <= 70.0;
                st.fitness = 0.50 * st.winRate
                           + 0.25 * (st.mechOverall / 100.0)
                           + 0.15 * Math.Clamp(0.5 + st.avgStructDiff / 16.0, 0.0, 1.0)
                           - 0.50 * candHardPerM
                           - 0.10 * Math.Min(2.0, candAnomPerM / 8.0)
                           - mechFloorPen;
                outStats.Add(st);
            }
            return outStats;
        }

        internal static bool IsStopRequested(string outDir)
        {
            if (string.IsNullOrEmpty(outDir)) return false;
            try
            {
                if (File.Exists(Path.Combine(outDir, "STOP_REQUESTED"))) return true;
                DirectoryInfo parent = Directory.GetParent(Path.GetFullPath(outDir));
                while (parent != null)
                {
                    if (File.Exists(Path.Combine(parent.FullName, "STOP_REQUESTED"))) return true;
                    if (string.Equals(parent.Name, "Artifacts", StringComparison.OrdinalIgnoreCase)) break;
                    parent = parent.Parent;
                }
            }
            catch { }
            return false;
        }

        private static float[] Normalize(float[] raw)
        {
            float[] norm = new float[BotPolicyParams.ParameterCount];
            for (int d = 0; d < norm.Length; d++) norm[d] = Mathf.Clamp01((raw[d] - ParamMin[d]) / Mathf.Max(1e-5f, ParamMax[d] - ParamMin[d]));
            return norm;
        }

        private static float[] Denormalize(float[] norm)
        {
            float[] raw = new float[BotPolicyParams.ParameterCount];
            for (int d = 0; d < raw.Length; d++) raw[d] = Mathf.Lerp(ParamMin[d], ParamMax[d], Mathf.Clamp01(norm[d]));
            return raw;
        }

        private static float[] BuildLogRankWeights(int pop)
        {
            int mu = Math.Max(2, pop / 2);
            float[] raw = new float[pop];
            double sum = 0.0;
            for (int i = 0; i < mu && i < pop; i++) { raw[i] = (float)(Math.Log(mu + 0.5) - Math.Log(i + 1.0)); sum += raw[i]; }
            for (int i = 0; i < pop; i++) raw[i] = (float)(raw[i] / Math.Max(1e-6, sum));
            return raw;
        }

        private static float NextGaussian(ref uint s)
        {
            s ^= s << 13; s ^= s >> 17; s ^= s << 5;
            double u1 = Math.Max(1e-6, (s & 0x00FFFFFFu) / 16777216.0);
            s ^= s << 13; s ^= s >> 17; s ^= s << 5;
            double u2 = (s & 0x00FFFFFFu) / 16777216.0;
            return (float)(Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2));
        }
    }
}
