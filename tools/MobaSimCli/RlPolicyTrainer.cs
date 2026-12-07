using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using Moba.LaneSlice;
using UnityEngine;

namespace MobaSimCli
{
    internal sealed class CentralizedCriticMlp
    {
        public const int InDim = 20; // 14 local FoW + 6 centralized offline teamCtx6 (NEVER exported to runtime!)
        public const int HidDim = 24;
        public float[] w1 = new float[InDim * HidDim];
        public float[] b1 = new float[HidDim];
        public float[] w2 = new float[HidDim];
        public float b2;

        public void InitRandom(int seed)
        {
            uint s = (uint)(seed * 9137 + 123);
            for (int i = 0; i < w1.Length; i++)
            {
                s ^= s << 13; s ^= s >> 17; s ^= s << 5;
                w1[i] = (((s & 0xFFFFu) / 65535f) * 2f - 1f) * 0.15f;
            }
        }

        public float Forward(float[] f14, float[] ctx6, float[] hidScratch24)
        {
            for (int h = 0; h < HidDim; h++)
            {
                float sum = b1[h];
                int row = h * InDim;
                for (int i = 0; i < 14; i++) sum += w1[row + i] * f14[i];
                for (int i = 0; i < 6; i++) sum += w1[row + 14 + i] * ctx6[i];
                hidScratch24[h] = BotLearnedValueModel.FastTanhPublic(sum);
            }
            float outVal = b2;
            for (int h = 0; h < HidDim; h++) outVal += w2[h] * hidScratch24[h];
            return outVal;
        }
    }

    internal sealed class PpoCheckpointState
    {
        public int iterationCompleted;
        public double bestValWinRate;
        public float[] actorWeights = Array.Empty<float>();
        public float[] bestActorWeights = Array.Empty<float>();
        public float[] criticW1 = Array.Empty<float>();
        public float[] criticB1 = Array.Empty<float>();
        public float[] criticW2 = Array.Empty<float>();
        public float criticB2;
    }

    /// <summary>
    /// Stage 2D genuine Neural Policy Distillation (AWR from Specialist Teachers)
    /// and CTDE MAPPO / Clipped PPO Trainer + Strict FoW Zero-Cheat Verification Audit.
    /// </summary>
    internal static class RlPolicyTrainer
    {
        public static bool RunStrictFoWPurityAudit(out string report)
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            t.openingPrepSeconds = 0f;
            t.gateOpenSeconds = 0f;
            List<MatchRosterSlot> roster = LaneMatchPresets.BuildSixVsSixAsymmetricMirrored(BotDifficulty.Advanced, BotBrainKind.V060, allBots: true);

            var mA = new LaneMatch(roster, t) { MatchSeed = 9981 };
            var mB = new LaneMatch(roster, t) { MatchSeed = 9981 };
            for (int k = 0; k < 45; k++) { mA.Tick(1f / 30f); mB.Tick(1f / 30f); }

            // Mutate hidden enemies in mB (enemies sit inside enemy fountain >100u away, far outside Blue FoW!)
            for (int id = 7; id <= 12; id++)
            {
                mB.TeleportHeroForTest(id, new Vector2(96f, -52f + id));
                mB.SetHeroHpForTest(id, 42f);
                mB.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Red, actorHeroId = id, kind = LaneOrderKind.DevGrantGold, param = 9999 });
                mB.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Red, actorHeroId = id, kind = LaneOrderKind.DevGrantXp, param = 4500 });
            }
            mB.Tick(1f / 30f);
            mA.Tick(1f / 30f);

            TeamPerceptionView viewA = TeamPerceptionView.Build(mA, mA.Snapshot(), LaneTeam.Blue);
            TeamPerceptionView viewB = TeamPerceptionView.Build(mB, mB.Snapshot(), LaneTeam.Blue);

            if (viewA.VisibleEnemies.Count != 0 || viewB.VisibleEnemies.Count != 0)
            {
                report = $"SetupError(visA={viewA.VisibleEnemies.Count}, visB={viewB.VisibleEnemies.Count})";
                return false;
            }

            HeroSnap sA = viewA.Allies[0];
            HeroSnap sB = viewB.Allies[0];
            var memA = new BotMemory(); memA.Update(viewA, sA, mA.Map);
            var memB = new BotMemory(); memB.Update(viewB, sB, mB.Map);
            BotPolicyParams bp = BotPolicyParams.CreateBakedV060();
            BotLearnedValueModel lm = BotLearnedValueModel.CreateZeroInitialized(77);

            float[] f14A = new float[BotLearnedValueModel.StratIn];
            float[] f14B = new float[BotLearnedValueModel.StratIn];
            Vector2 homePt = viewA.OwnFountainPos;
            LaneBotV060Macro.BuildStrategicFeatures(viewA, sA, new Vector2(sA.x, sA.y), homePt, 0, 0, null, null, bp, f14A);
            LaneBotV060Macro.BuildStrategicFeatures(viewB, sB, new Vector2(sB.x, sB.y), homePt, 0, 0, null, null, bp, f14B);

            float[] d6A = new float[6], d6B = new float[6], h12 = new float[12];
            lm.EvaluateStrategicDelta(f14A, d6A, h12);
            lm.EvaluateStrategicDelta(f14B, d6B, h12);

            for (int i = 0; i < 14; i++)
            {
                if (BitConverter.SingleToInt32Bits(f14A[i]) != BitConverter.SingleToInt32Bits(f14B[i]))
                {
                    report = $"FAIL_f14[{i}]";
                    return false;
                }
            }
            for (int i = 0; i < 6; i++)
            {
                if (BitConverter.SingleToInt32Bits(d6A[i]) != BitConverter.SingleToInt32Bits(d6B[i]))
                {
                    report = $"FAIL_delta6[{i}]";
                    return false;
                }
            }

            float[] f12A = new float[12], f12B = new float[12], h10 = new float[10];
            LaneBotLookahead.BuildTacticalFeatures(sA, sA, 5f, 0f, 1f, 0f, viewA.MatchTime, f12A);
            LaneBotLookahead.BuildTacticalFeatures(sB, sB, 5f, 0f, 1f, 0f, viewB.MatchTime, f12B);
            for (int i = 0; i < 12; i++)
            {
                if (BitConverter.SingleToInt32Bits(f12A[i]) != BitConverter.SingleToInt32Bits(f12B[i]))
                {
                    report = $"FAIL_f12[{i}]";
                    return false;
                }
            }
            float tvA = lm.EvaluateTacticalValue(f12A, h10);
            float tvB = lm.EvaluateTacticalValue(f12B, h10);
            if (BitConverter.SingleToInt32Bits(tvA) != BitConverter.SingleToInt32Bits(tvB))
            {
                report = "FAIL_tacVal";
                return false;
            }

            int[] planA = new int[LaneItems.MaxSlots], planB = new int[LaneItems.MaxSlots];
            LaneBotAdaptiveShop.EvaluateAndSelectShopPlan(mA, viewA, sA, memA, BotRole.TopSolo, BotPersonality.Create(11, true),
                BotPolicyConfig.DefaultV060(), planA, out _, out int buyA, out _, out string rA);
            LaneBotAdaptiveShop.EvaluateAndSelectShopPlan(mB, viewB, sB, memB, BotRole.TopSolo, BotPersonality.Create(11, true),
                BotPolicyConfig.DefaultV060(), planB, out _, out int buyB, out _, out string rB);
            if (buyA != buyB || !string.Equals(rA, rB, StringComparison.Ordinal))
            {
                report = $"FAIL_shop({buyA}/{rA} vs {buyB}/{rB})";
                return false;
            }

            report = "PASS(0 leaks across f14, d6, f12, tacVal, adaptiveShop)";
            return true;
        }

        private struct TrajectoryDataset
        {
            public List<BotMacroDecisionSample> macro;
            public List<float> advantages;
            public List<float> returns;
            public List<BotTacticalDecisionSample> tac;
            public List<float> tacTargets;
        }

        private static TrajectoryDataset CollectMatchTrajectoriesParallel(
            List<(BotPolicyConfig cand, BotBrainKind oppBrain, BotPolicyConfig oppCfg, RosterPresetKind pk, int seed, bool candIsBlue)> schedule,
            int threads, float gamma, float gaeLambda, CentralizedCriticMlp critic)
        {
            var sinks = new BotTrajectorySink[schedule.Count];
            var cfgs = new List<BatchSimConfig>(schedule.Count);
            for (int i = 0; i < schedule.Count; i++)
            {
                var item = schedule[i];
                var sink = new BotTrajectorySink { TrackBothTeams = false, TrackedTeam = item.candIsBlue ? LaneTeam.Blue : LaneTeam.Red };
                sinks[i] = sink;
                BotPolicyConfig candClone = item.cand.Clone();
                candClone.SetTrajectorySink(sink);

                cfgs.Add(new BatchSimConfig
                {
                    label = $"traj_{i}_{item.seed}",
                    seed = item.seed,
                    matchMode = MatchModeId.SylvanMeridian_6v6,
                    presetKind = item.pk,
                    referenceMoveSpeed = 2.40f,
                    difficulty = BotDifficulty.Advanced,
                    brainKind = item.candIsBlue ? BotBrainKind.V060 : item.oppBrain,
                    redBrainOverride = item.candIsBlue ? item.oppBrain : BotBrainKind.V060,
                    redDifficultyOverride = BotDifficulty.Advanced,
                    bluePolicy = item.candIsBlue ? candClone : item.oppCfg,
                    redPolicy = item.candIsBlue ? item.oppCfg : candClone,
                    personalityVariation = true,
                    maxMatchMinutes = 70f,
                    enableAnomalyTracking = false,
                });
            }

            List<MatchSimResult> results = threads > 1 ? LaneMatchSimulator.RunBatchParallel(cfgs, threads) : LaneMatchSimulator.RunBatch(cfgs);

            var allMacro = new List<BotMacroDecisionSample>(65536);
            var allAdv = new List<float>(65536);
            var allRet = new List<float>(65536);
            var allTac = new List<BotTacticalDecisionSample>(16384);
            var allTacTgt = new List<float>(16384);
            float[] critHid = new float[CentralizedCriticMlp.HidDim];

            for (int mi = 0; mi < sinks.Length; mi++)
            {
                BotTrajectorySink sink = sinks[mi];
                MatchSimResult mr = results[mi];
                bool candIsBlue = schedule[mi].candIsBlue;
                double outcome = !mr.completedVictory || mr.winnerTeam < 0
                    ? 0.0
                    : (((mr.winnerTeam == 0 && candIsBlue) || (mr.winnerTeam == 1 && !candIsBlue)) ? 3.0 : -3.0);

                // Group per actor for GAE along true per-agent temporal sequence
                var byHero = new Dictionary<int, List<BotMacroDecisionSample>>();
                for (int si = 0; si < sink.MacroSamples.Count; si++)
                {
                    BotMacroDecisionSample s = sink.MacroSamples[si];
                    if (!byHero.TryGetValue(s.actorHeroId, out List<BotMacroDecisionSample> list))
                    {
                        list = new List<BotMacroDecisionSample>(256);
                        byHero[s.actorHeroId] = list;
                    }
                    list.Add(s);
                }

                foreach (var kv in byHero)
                {
                    List<BotMacroDecisionSample> traj = kv.Value;
                    int T = traj.Count;
                    if (T < 2) continue;
                    var vals = new float[T];
                    var rews = new float[T];
                    for (int t = 0; t < T; t++)
                    {
                        vals[t] = critic != null ? critic.Forward(traj[t].features14, traj[t].teamCtx6, critHid) : 0f;
                        if (t > 0)
                        {
                            BotMacroDecisionSample prev = traj[t - 1];
                            BotMacroDecisionSample cur = traj[t];
                            float dGold = (cur.teamGold - prev.teamGold) * 0.0004f;
                            float dKills = (cur.teamKills - prev.teamKills) * 0.14f;
                            float dDeaths = (cur.ownDeaths - prev.ownDeaths) * -0.22f;
                            float dTowers = ((prev.enemyTowersAlive - cur.enemyTowersAlive) - (prev.allyTowersAlive - cur.allyTowersAlive)) * 0.45f;
                            float dObj = (cur.teamObjectives - prev.teamObjectives) * 0.40f;
                            rews[t - 1] = Mathf.Clamp(dGold + dKills + dDeaths + dTowers + dObj, -1.5f, 1.5f);
                        }
                    }
                    rews[T - 1] = (float)outcome;

                    var adv = new float[T];
                    float gae = 0f;
                    for (int t = T - 1; t >= 0; t--)
                    {
                        float nextVal = (t + 1 < T) ? vals[t + 1] : 0f;
                        float delta = rews[t] + gamma * nextVal - vals[t];
                        gae = delta + gamma * gaeLambda * gae;
                        adv[t] = gae;
                    }
                    for (int t = 0; t < T; t++)
                    {
                        allMacro.Add(traj[t]);
                        allAdv.Add(adv[t]);
                        allRet.Add(adv[t] + vals[t]);
                    }
                }

                float tacOut = (float)(outcome * 0.18);
                for (int ti = 0; ti < sink.TacticalSamples.Count; ti++)
                {
                    allTac.Add(sink.TacticalSamples[ti]);
                    allTacTgt.Add(Mathf.Clamp(tacOut + (sink.TacticalSamples[ti].selfHpPct - sink.TacticalSamples[ti].enemyHpPct) * 0.25f, -0.55f, 0.55f));
                }
            }

            return new TrajectoryDataset
            {
                macro = allMacro,
                advantages = allAdv,
                returns = allRet,
                tac = allTac,
                tacTargets = allTacTgt,
            };
        }

        public static int RunDistillPolicy(int matches, int epochs, int threads, int seedStart, string outDir)
        {
            Directory.CreateDirectory(outDir);
            string outModelPath = Path.Combine(outDir, "distilled_learned_model.json");
            string logPath = Path.Combine(outDir, "distill_log.csv");

            var teachers = new[]
            {
                BotPolicyConfig.DefaultV060(),
                BotPolicyConfig.CreateSpecialistTeacher(BotSpecialistKind.JungleTempo),
                BotPolicyConfig.CreateSpecialistTeacher(BotSpecialistKind.TeamfightBrawler),
                BotPolicyConfig.CreateSpecialistTeacher(BotSpecialistKind.SplitPushSiege),
                BotPolicyConfig.CreateSpecialistTeacher(BotSpecialistKind.DefensiveCounter),
                BotPolicyConfig.CreateSpecialistTeacher(BotSpecialistKind.LaneFarmer),
            };
            var opps = new[]
            {
                (BotBrainKind.V060, BotPolicyConfig.CreateStage2Baseline()),
                (BotBrainKind.V050, (BotPolicyConfig)null),
            };

            var sched = new List<(BotPolicyConfig, BotBrainKind, BotPolicyConfig, RosterPresetKind, int, bool)>(matches);
            for (int i = 0; i < matches; i++)
            {
                var tCfg = teachers[i % teachers.Length];
                var opp = opps[i % opps.Length];
                var pk = (i & 1) == 0 ? RosterPresetKind.SixVsSixAsymmetricMirrored : RosterPresetKind.SixVsSixMirrored;
                sched.Add((tCfg, opp.Item1, opp.Item2, pk, seedStart + i, (i % 2) == 0));
            }

            var sw = Stopwatch.StartNew();
            Console.WriteLine($"Collecting Advantage-Weighted teacher demonstrations ({matches} full 6v6 matches, threads={threads})...");
            TrajectoryDataset ds = CollectMatchTrajectoriesParallel(sched, threads, 0.99f, 0.95f, null);
            sw.Stop();
            Console.WriteLine($"Collected {ds.macro.Count} macro samples & {ds.tac.Count} tactical samples in {sw.Elapsed.TotalSeconds:0.0}s.");

            BotLearnedValueModel model = BotLearnedValueModel.CreateZeroInitialized(404);
            model.stratBlendScale = 0.22f;
            model.tacBlendScale = 0.28f;

            int wCount = BotLearnedValueModel.TotalWeightCount;
            float[] weights = model.ToFlatWeights();
            float[] adamM = new float[wCount];
            float[] adamV = new float[wCount];
            int step = 0;
            const int Batch = 256;
            const float Lr = 0.0022f;

            var sbLog = new StringBuilder("epoch,macro_ce_loss,tac_mse_loss,wall_sec\n");
            uint rng = (uint)(seedStart * 997 + 19);
            int[] idx = new int[ds.macro.Count];
            for (int i = 0; i < idx.Length; i++) idx[i] = i;

            for (int ep = 1; ep <= epochs; ep++)
            {
                var eSw = Stopwatch.StartNew();
                Shuffle(idx, ref rng);
                double totalCe = 0.0;
                int ceCount = 0;

                for (int bStart = 0; bStart < idx.Length; bStart += Batch)
                {
                    int bEnd = Math.Min(idx.Length, bStart + Batch);
                    int bLen = bEnd - bStart;
                    float[] grad = new float[wCount];

                    for (int k = bStart; k < bEnd; k++)
                    {
                        int si = idx[k];
                        BotMacroDecisionSample s = ds.macro[si];
                        float ret = ds.returns[si];
                        float aw = Mathf.Clamp(Mathf.Exp(Mathf.Clamp(ret * 0.22f, -2f, 2f)), 0.25f, 3.0f);
                        totalCe += AccumulateMacroSupervisedGrad(weights, s.features14, s.validBucketMask, s.chosenBucket, aw / bLen, grad);
                        ceCount++;
                    }
                    step++;
                    AdamStep(weights, grad, adamM, adamV, step, Lr, 1e-4f);
                }

                // Tactical MSE distillation pass
                double totalTac = 0.0;
                int tacBatches = 0;
                for (int tStart = 0; tStart < ds.tac.Count; tStart += Batch)
                {
                    int tEnd = Math.Min(ds.tac.Count, tStart + Batch);
                    int tLen = tEnd - tStart;
                    float[] grad = new float[wCount];
                    for (int k = tStart; k < tEnd; k++)
                    {
                        totalTac += AccumulateTacticalMseGrad(weights, ds.tac[k].features12, ds.tacTargets[k], 1f / tLen, grad);
                    }
                    step++;
                    AdamStep(weights, grad, adamM, adamV, step, Lr * 0.8f, 1e-4f);
                    tacBatches += tLen;
                }

                eSw.Stop();
                double avgCe = totalCe / Math.Max(1, ceCount);
                double avgTac = totalTac / Math.Max(1, tacBatches);
                sbLog.AppendLine($"{ep},{avgCe:0.0000},{avgTac:0.0000},{eSw.Elapsed.TotalSeconds:0.0}");
                Console.WriteLine($"Distill Epoch {ep}/{epochs}: MacroCE={avgCe:0.0000} TacMSE={avgTac:0.0000} ({eSw.Elapsed.TotalSeconds:0.0}s)");
            }

            model.FromFlatWeights(weights);
            File.WriteAllText(outModelPath, JsonSerializer.Serialize(model, BotOptimizer.JsonPretty), new UTF8Encoding(false));
            File.WriteAllText(logPath, sbLog.ToString(), new UTF8Encoding(false));
            Console.WriteLine($"Saved distilled model -> {outModelPath}");
            return 0;
        }

        public static int RunTrainPpo(
            string initLearnedPath, int iterations, int rolloutMatches, int evalMatches, int epochs,
            int threads, int seedStart, string outDir)
        {
            Directory.CreateDirectory(outDir);
            string ckptPath = Path.Combine(outDir, "ppo_checkpoint.json");
            string bestPath = Path.Combine(outDir, "best_ppo_model.json");
            string logPath = Path.Combine(outDir, "ppo_log.csv");

            BotLearnedValueModel model = !string.IsNullOrEmpty(initLearnedPath) && File.Exists(initLearnedPath)
                ? BotOptimizer.LoadLearnedModel(initLearnedPath)
                : BotLearnedValueModel.CreateZeroInitialized(505);
            model.stratBlendScale = Mathf.Clamp(model.stratBlendScale, 0.16f, 0.28f);
            model.tacBlendScale = Mathf.Clamp(model.tacBlendScale, 0.20f, 0.34f);

            int wCount = BotLearnedValueModel.TotalWeightCount;
            float[] actorW = model.ToFlatWeights();
            float[] bestActorW = (float[])actorW.Clone();
            double bestValWr = 0.0;
            int startIter = 0;

            var critic = new CentralizedCriticMlp();
            critic.InitRandom(seedStart);

            if (File.Exists(ckptPath))
            {
                var ck = JsonSerializer.Deserialize<PpoCheckpointState>(File.ReadAllText(ckptPath), BotOptimizer.JsonPretty);
                if (ck != null && ck.actorWeights != null && ck.actorWeights.Length == wCount)
                {
                    startIter = ck.iterationCompleted;
                    actorW = ck.actorWeights;
                    bestActorW = ck.bestActorWeights != null && ck.bestActorWeights.Length == wCount ? ck.bestActorWeights : (float[])actorW.Clone();
                    bestValWr = ck.bestValWinRate;
                    if (ck.criticW1 != null && ck.criticW1.Length == critic.w1.Length)
                    {
                        critic.w1 = ck.criticW1; critic.b1 = ck.criticB1; critic.w2 = ck.criticW2; critic.b2 = ck.criticB2;
                    }
                    Console.WriteLine($"Resuming MAPPO/PPO from iter {startIter}/{iterations} (bestValWR={bestValWr * 100.0:0.0}%)");
                }
            }
            else
            {
                File.WriteAllText(logPath, "iter,samples,mean_adv,approx_kl,val_wr_vs_stage2c,val_gold_diff,best_val_wr,wall_sec\n", new UTF8Encoding(false));
            }

            float[] adamM = new float[wCount], adamV = new float[wCount];
            int cDim = critic.w1.Length + critic.b1.Length + critic.w2.Length + 1;
            float[] cAdamM = new float[cDim], cAdamV = new float[cDim];
            int adamStep = Math.Max(0, startIter * 20);
            uint rng = (uint)(seedStart * 3313 + 77 + startIter * 53);

            var pfspOpps = new[]
            {
                (BotBrainKind.V060, BotPolicyConfig.DefaultV060()),
                (BotBrainKind.V060, BotPolicyConfig.CreateSpecialistTeacher(BotSpecialistKind.JungleTempo)),
                (BotBrainKind.V060, BotPolicyConfig.CreateSpecialistTeacher(BotSpecialistKind.TeamfightBrawler)),
                (BotBrainKind.V050, (BotPolicyConfig)null),
            };

            for (int iter = startIter + 1; iter <= iterations; iter++)
            {
                var sw = Stopwatch.StartNew();
                float temp = Mathf.Lerp(0.22f, 0.11f, (iter - 1f) / Math.Max(1, iterations - 1));

                var iterModel = new BotLearnedValueModel { stratBlendScale = model.stratBlendScale, tacBlendScale = model.tacBlendScale };
                iterModel.FromFlatWeights(actorW);
                BotPolicyConfig rollCfg = BotPolicyConfig.DefaultV060();
                rollCfg.learnedModel = iterModel;
                rollCfg.enableLearnedModel = true;
                rollCfg.ppoExplorationTemp = temp;

                var sched = new List<(BotPolicyConfig, BotBrainKind, BotPolicyConfig, RosterPresetKind, int, bool)>(rolloutMatches);
                for (int m = 0; m < rolloutMatches; m++)
                {
                    var opp = pfspOpps[m % pfspOpps.Length];
                    RosterPresetKind pk = (m & 1) == 0 ? RosterPresetKind.SixVsSixAsymmetricMirrored : RosterPresetKind.SixVsSixMirrored;
                    sched.Add((rollCfg, opp.Item1, opp.Item2, pk, seedStart + iter * 200 + m, (m & 1) == 0));
                }

                TrajectoryDataset ds = CollectMatchTrajectoriesParallel(sched, threads, 0.99f, 0.95f, critic);
                int nS = ds.macro.Count;
                double meanAdv = 0.0, varAdv = 0.0;
                for (int i = 0; i < nS; i++) meanAdv += ds.advantages[i];
                meanAdv /= Math.Max(1, nS);
                for (int i = 0; i < nS; i++) { double d = ds.advantages[i] - meanAdv; varAdv += d * d; }
                float stdAdv = (float)Math.Sqrt(Math.Max(1e-5, varAdv / Math.Max(1, nS)));

                int[] order = new int[nS];
                for (int i = 0; i < nS; i++) order[i] = i;
                double lastKl = 0.0;
                const int Batch = 256;

                for (int ep = 0; ep < epochs; ep++)
                {
                    Shuffle(order, ref rng);
                    double epochKlSum = 0.0;
                    int epochCnt = 0;

                    for (int bStart = 0; bStart < nS; bStart += Batch)
                    {
                        int bEnd = Math.Min(nS, bStart + Batch);
                        int bLen = bEnd - bStart;
                        float[] aGrad = new float[wCount];
                        float[] cGrad = new float[cDim];

                        for (int k = bStart; k < bEnd; k++)
                        {
                            int si = order[k];
                            BotMacroDecisionSample s = ds.macro[si];
                            if (s.validBucketMask == 0) continue;
                            float normAdv = Mathf.Clamp((ds.advantages[si] - (float)meanAdv) / stdAdv, -3f, 3f);

                            epochKlSum += AccumulatePpoActorGrad(actorW, model.stratBlendScale, temp, s.features14, s.validBucketMask,
                                s.chosenBucket, s.chosenLogProb, normAdv, 1f / bLen, aGrad);
                            epochCnt++;
                            AccumulateCriticGrad(critic, s.features14, s.teamCtx6, ds.returns[si], 1f / bLen, cGrad);
                        }
                        adamStep++;
                        AdamStep(actorW, aGrad, adamM, adamV, adamStep, 0.0008f, 2e-4f);
                        ApplyCriticAdam(critic, cGrad, cAdamM, cAdamV, adamStep, 0.0015f);
                    }
                    lastKl = epochKlSum / Math.Max(1, epochCnt);
                    if (lastKl > 0.035) break;
                }

                // Deterministic validation vs Stage 2C baseline (exploration OFF!)
                var evalModel = new BotLearnedValueModel { stratBlendScale = model.stratBlendScale, tacBlendScale = model.tacBlendScale };
                evalModel.FromFlatWeights(actorW);
                BotPolicyConfig evalCfg = BotPolicyConfig.DefaultV060();
                evalCfg.learnedModel = evalModel;
                evalCfg.enableLearnedModel = true;
                evalCfg.ppoExplorationTemp = 0f;

                ArenaEvalStats valSt = BotOptimizer.RunPairedArenaEval($"PPO_it{iter}_vs_Stage2C", BotBrainKind.V060, BotDifficulty.Advanced, evalCfg,
                    BotBrainKind.V060, BotDifficulty.Advanced, BotPolicyConfig.DefaultV060(), Math.Max(4, evalMatches), threads, seedStart + 9000 + iter * 20, string.Empty);

                if (valSt.winRate >= bestValWr || iter == 1)
                {
                    bestValWr = Math.Max(bestValWr, valSt.winRate);
                    bestActorW = (float[])actorW.Clone();
                    File.WriteAllText(bestPath, JsonSerializer.Serialize(evalModel, BotOptimizer.JsonPretty), new UTF8Encoding(false));
                }

                sw.Stop();
                Console.WriteLine($"MAPPO Iter {iter}/{iterations} ({sw.Elapsed.TotalSeconds:0.0}s) | Samples={nS} KL={lastKl:0.0000} | ValWR={valSt.winRate * 100.0:0.0}% ({valSt.wins}W-{valSt.losses}L, Gold {valSt.avgGoldDiff:+0;-0;0}) | Best={bestValWr * 100.0:0.0}%");
                File.AppendAllText(logPath, $"{iter},{nS},{meanAdv:0.000},{lastKl:0.0000},{valSt.winRate:0.0000},{valSt.avgGoldDiff:0.0},{bestValWr:0.0000},{sw.Elapsed.TotalSeconds:0.0}\n", new UTF8Encoding(false));

                var ckOut = new PpoCheckpointState
                {
                    iterationCompleted = iter,
                    bestValWinRate = bestValWr,
                    actorWeights = actorW,
                    bestActorWeights = bestActorW,
                    criticW1 = critic.w1, criticB1 = critic.b1, criticW2 = critic.w2, criticB2 = critic.b2,
                };
                File.WriteAllText(ckptPath, JsonSerializer.Serialize(ckOut, BotOptimizer.JsonPretty), new UTF8Encoding(false));
            }
            return 0;
        }

        private static double AccumulateMacroSupervisedGrad(
            float[] w, float[] f14, byte validMask, int targetBucket, float scaleWeight, float[] grad)
        {
            // Layout: stratW1[14*12], stratB1[12], stratW2[12*6], stratB2[6]
            const int In = 14, Hid = 12, Out = 6;
            Span<float> hAct = stackalloc float[Hid];
            int b1Off = In * Hid;
            int w2Off = b1Off + Hid;
            int b2Off = w2Off + Hid * Out;

            for (int h = 0; h < Hid; h++)
            {
                float sum = w[b1Off + h];
                int row = h * In;
                for (int i = 0; i < In; i++) sum += w[row + i] * f14[i];
                hAct[h] = BotLearnedValueModel.FastTanhPublic(sum);
            }

            Span<float> logits = stackalloc float[Out];
            float maxL = float.MinValue;
            for (int o = 0; o < Out; o++)
            {
                if (validMask != 0 && (validMask & (1 << o)) == 0) { logits[o] = -1e9f; continue; }
                float sum = w[b2Off + o];
                int row = w2Off + o * Hid;
                for (int h = 0; h < Hid; h++) sum += w[row + h] * hAct[h];
                logits[o] = sum;
                if (sum > maxL) maxL = sum;
            }
            float sumExp = 0f;
            Span<float> probs = stackalloc float[Out];
            for (int o = 0; o < Out; o++)
            {
                if (validMask != 0 && (validMask & (1 << o)) == 0) { probs[o] = 0f; continue; }
                probs[o] = Mathf.Exp(logits[o] - maxL);
                sumExp += probs[o];
            }
            for (int o = 0; o < Out; o++) probs[o] /= Math.Max(1e-7f, sumExp);

            double loss = -Math.Log(Math.Max(1e-7f, probs[targetBucket])) * scaleWeight;
            Span<float> dLogit = stackalloc float[Out];
            Span<float> dHid = stackalloc float[Hid];
            for (int o = 0; o < Out; o++)
            {
                if (validMask != 0 && (validMask & (1 << o)) == 0) continue;
                float gO = (probs[o] - (o == targetBucket ? 1f : 0f)) * scaleWeight;
                dLogit[o] = gO;
                grad[b2Off + o] += gO;
                int row = w2Off + o * Hid;
                for (int h = 0; h < Hid; h++)
                {
                    grad[row + h] += gO * hAct[h];
                    dHid[h] += gO * w[row + h];
                }
            }
            for (int h = 0; h < Hid; h++)
            {
                float dPre = dHid[h] * (1f - hAct[h] * hAct[h]);
                grad[b1Off + h] += dPre;
                int row = h * In;
                for (int i = 0; i < In; i++) grad[row + i] += dPre * f14[i];
            }
            return loss;
        }

        private static double AccumulateTacticalMseGrad(float[] w, float[] f12, float target, float scaleWeight, float[] grad)
        {
            const int SOff = 14 * 12 + 12 + 12 * 6 + 6;
            const int In = 12, Hid = 10;
            int b1Off = SOff + In * Hid;
            int w2Off = b1Off + Hid;
            int b2Off = w2Off + Hid;

            Span<float> hAct = stackalloc float[Hid];
            for (int h = 0; h < Hid; h++)
            {
                float sum = w[b1Off + h];
                int row = SOff + h * In;
                for (int i = 0; i < In; i++) sum += w[row + i] * f12[i];
                hAct[h] = BotLearnedValueModel.FastTanhPublic(sum);
            }
            float outSum = w[b2Off];
            for (int h = 0; h < Hid; h++) outSum += w[w2Off + h] * hAct[h];
            float pred = BotLearnedValueModel.FastTanhPublic(outSum) * 0.28f;
            float err = pred - target;
            float dOut = err * (1f - pred * pred) * 0.28f * scaleWeight;

            grad[b2Off] += dOut;
            for (int h = 0; h < Hid; h++)
            {
                float dh = dOut * w[w2Off + h] * (1f - hAct[h] * hAct[h]);
                grad[w2Off + h] += dOut * hAct[h];
                grad[b1Off + h] += dh;
                int row = SOff + h * In;
                for (int i = 0; i < In; i++) grad[row + i] += dh * f12[i];
            }
            return 0.5 * err * err * scaleWeight;
        }

        private static double AccumulatePpoActorGrad(
            float[] w, float blendScale, float temp, float[] f14, byte validMask, int chosenBucket, float oldLogP, float adv, float batchInv, float[] grad)
        {
            // Actor outputs outDelta[o] = FastTanh(z[o]) * blendScale; policy logits = outDelta[o] / temp
            const int In = 14, Hid = 12, Out = 6;
            int b1Off = In * Hid;
            int w2Off = b1Off + Hid;
            int b2Off = w2Off + Hid * Out;
            float scale = Mathf.Clamp(blendScale, 0.05f, 0.40f);
            float invT = 1f / Mathf.Max(0.05f, temp);

            Span<float> hAct = stackalloc float[Hid];
            for (int h = 0; h < Hid; h++)
            {
                float sum = w[b1Off + h];
                int row = h * In;
                for (int i = 0; i < In; i++) sum += w[row + i] * f14[i];
                hAct[h] = BotLearnedValueModel.FastTanhPublic(sum);
            }

            Span<float> tanhO = stackalloc float[Out];
            Span<float> logits = stackalloc float[Out];
            float maxL = float.MinValue;
            for (int o = 0; o < Out; o++)
            {
                if ((validMask & (1 << o)) == 0) { logits[o] = -1e9f; continue; }
                float z = w[b2Off + o];
                int row = w2Off + o * Hid;
                for (int h = 0; h < Hid; h++) z += w[row + h] * hAct[h];
                tanhO[o] = BotLearnedValueModel.FastTanhPublic(z);
                logits[o] = tanhO[o] * scale * invT;
                if (logits[o] > maxL) maxL = logits[o];
            }

            float sumExp = 0f;
            Span<float> probs = stackalloc float[Out];
            for (int o = 0; o < Out; o++)
            {
                if ((validMask & (1 << o)) == 0) { probs[o] = 0f; continue; }
                probs[o] = Mathf.Exp(logits[o] - maxL);
                sumExp += probs[o];
            }
            for (int o = 0; o < Out; o++) probs[o] /= Math.Max(1e-7f, sumExp);

            float newLogP = Mathf.Log(Mathf.Max(1e-6f, probs[chosenBucket]));
            float ratio = Mathf.Clamp(Mathf.Exp(newLogP - oldLogP), 0.1f, 4.0f);
            const float ClipEps = 0.20f;
            float dSurrDLogP = 0f;
            if (adv >= 0f && ratio < 1f + ClipEps) dSurrDLogP = -ratio * adv;
            else if (adv < 0f && ratio > 1f - ClipEps) dSurrDLogP = -ratio * adv;

            Span<float> dHid = stackalloc float[Hid];
            for (int o = 0; o < Out; o++)
            {
                if ((validMask & (1 << o)) == 0) continue;
                float dLogPDLogit = (o == chosenBucket ? 1f : 0f) - probs[o];
                float dLogitDz = scale * invT * (1f - tanhO[o] * tanhO[o]);
                float gZ = dSurrDLogP * dLogPDLogit * dLogitDz * batchInv;
                grad[b2Off + o] += gZ;
                int row = w2Off + o * Hid;
                for (int h = 0; h < Hid; h++)
                {
                    grad[row + h] += gZ * hAct[h];
                    dHid[h] += gZ * w[row + h];
                }
            }
            for (int h = 0; h < Hid; h++)
            {
                float dh = dHid[h] * (1f - hAct[h] * hAct[h]);
                grad[b1Off + h] += dh;
                int row = h * In;
                for (int i = 0; i < In; i++) grad[row + i] += dh * f14[i];
            }
            return oldLogP - newLogP;
        }

        private static void AccumulateCriticGrad(CentralizedCriticMlp c, float[] f14, float[] ctx6, float target, float batchInv, float[] cGrad)
        {
            float[] hid = new float[CentralizedCriticMlp.HidDim];
            float pred = c.Forward(f14, ctx6, hid);
            float err = Mathf.Clamp(pred - target, -2f, 2f) * batchInv;
            int b1Off = c.w1.Length;
            int w2Off = b1Off + c.b1.Length;
            int b2Off = w2Off + c.w2.Length;
            cGrad[b2Off] += err;
            for (int h = 0; h < CentralizedCriticMlp.HidDim; h++)
            {
                cGrad[w2Off + h] += err * hid[h];
                float dh = err * c.w2[h] * (1f - hid[h] * hid[h]);
                cGrad[b1Off + h] += dh;
                int row = h * CentralizedCriticMlp.InDim;
                for (int i = 0; i < 14; i++) cGrad[row + i] += dh * f14[i];
                for (int i = 0; i < 6; i++) cGrad[row + 14 + i] += dh * ctx6[i];
            }
        }

        private static void AdamStep(float[] w, float[] g, float[] m, float[] v, int step, float lr, float wd)
        {
            float b1c = 1f - Mathf.Pow(0.9f, step);
            float b2c = 1f - Mathf.Pow(0.999f, step);
            for (int i = 0; i < w.Length; i++)
            {
                float gi = Mathf.Clamp(g[i] + wd * w[i], -1.5f, 1.5f);
                m[i] = 0.9f * m[i] + 0.1f * gi;
                v[i] = 0.999f * v[i] + 0.001f * gi * gi;
                w[i] = Mathf.Clamp(w[i] - lr * (m[i] / b1c) / (Mathf.Sqrt(v[i] / b2c) + 1e-8f), -2.5f, 2.5f);
            }
        }

        private static void ApplyCriticAdam(CentralizedCriticMlp c, float[] cg, float[] m, float[] v, int step, float lr)
        {
            float b1c = 1f - Mathf.Pow(0.9f, step);
            float b2c = 1f - Mathf.Pow(0.999f, step);
            int idx = 0;
            void Upd(float[] arr)
            {
                for (int i = 0; i < arr.Length; i++, idx++)
                {
                    float g = Mathf.Clamp(cg[idx], -1.5f, 1.5f);
                    m[idx] = 0.9f * m[idx] + 0.1f * g;
                    v[idx] = 0.999f * v[idx] + 0.001f * g * g;
                    arr[i] = Mathf.Clamp(arr[i] - lr * (m[idx] / b1c) / (Mathf.Sqrt(v[idx] / b2c) + 1e-8f), -3f, 3f);
                }
            }
            Upd(c.w1); Upd(c.b1); Upd(c.w2);
            float gb = Mathf.Clamp(cg[idx], -1.5f, 1.5f);
            m[idx] = 0.9f * m[idx] + 0.1f * gb;
            v[idx] = 0.999f * v[idx] + 0.001f * gb * gb;
            c.b2 = Mathf.Clamp(c.b2 - lr * (m[idx] / b1c) / (Mathf.Sqrt(v[idx] / b2c) + 1e-8f), -3f, 3f);
        }

        private static void Shuffle(int[] arr, ref uint s)
        {
            for (int i = arr.Length - 1; i > 0; i--)
            {
                s ^= s << 13; s ^= s >> 17; s ^= s << 5;
                int j = (int)(s % (uint)(i + 1));
                int tmp = arr[i]; arr[i] = arr[j]; arr[j] = tmp;
            }
        }
    }
}
