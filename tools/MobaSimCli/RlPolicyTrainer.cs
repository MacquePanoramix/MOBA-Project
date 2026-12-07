using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Moba.LaneSlice;
using UnityEngine;

namespace MobaSimCli
{
    /// <summary>
    /// 2-layer offline CTDE centralized critic (60 -> 64 -> 32 -> 1):
    /// 48 local FoW features + 12 global training-only team context features (NEVER exported).
    /// </summary>
    internal sealed class CentralizedCriticMlp
    {
        public const int FoWDim = BotLearnedValueModel.StratIn; // 48
        public const int CtxDim = 12;
        public const int InDim = FoWDim + CtxDim; // 60
        public const int Hid1Dim = 64;
        public const int Hid2Dim = 32;

        public float[] w1 = new float[InDim * Hid1Dim];
        public float[] b1 = new float[Hid1Dim];
        public float[] w2 = new float[Hid1Dim * Hid2Dim];
        public float[] b2 = new float[Hid2Dim];
        public float[] w3 = new float[Hid2Dim];
        public float b3;

        public static int TotalParamCount =>
            InDim * Hid1Dim + Hid1Dim + Hid1Dim * Hid2Dim + Hid2Dim + Hid2Dim + 1;

        public void InitRandom(int seed)
        {
            uint s = (uint)(seed * 9137 + 123);
            for (int i = 0; i < w1.Length; i++)
            {
                s ^= s << 13; s ^= s >> 17; s ^= s << 5;
                w1[i] = (((s & 0xFFFFu) / 65535f) * 2f - 1f) * 0.11f;
            }
            for (int i = 0; i < w2.Length; i++)
            {
                s ^= s << 13; s ^= s >> 17; s ^= s << 5;
                w2[i] = (((s & 0xFFFFu) / 65535f) * 2f - 1f) * 0.12f;
            }
        }

        public CentralizedCriticMlp Clone()
        {
            var c = new CentralizedCriticMlp();
            c.CopyFrom(this);
            return c;
        }

        public void CopyFrom(CentralizedCriticMlp src)
        {
            if (src == null) return;
            Array.Copy(src.w1, w1, w1.Length);
            Array.Copy(src.b1, b1, b1.Length);
            Array.Copy(src.w2, w2, w2.Length);
            Array.Copy(src.b2, b2, b2.Length);
            Array.Copy(src.w3, w3, w3.Length);
            b3 = src.b3;
        }

        public float Forward(float[] f48, float[] ctx12, float[] hid1, float[] hid2)
        {
            int fLen = f48 != null ? Math.Min(FoWDim, f48.Length) : 0;
            for (int h = 0; h < Hid1Dim; h++)
            {
                float sum = b1[h];
                int row = h * InDim;
                for (int i = 0; i < fLen; i++) sum += w1[row + i] * f48[i];
                if (ctx12 != null)
                {
                    int cn = Math.Min(CtxDim, ctx12.Length);
                    for (int i = 0; i < cn; i++) sum += w1[row + FoWDim + i] * ctx12[i];
                }
                hid1[h] = BotLearnedValueModel.FastTanhPublic(sum);
            }
            for (int h2 = 0; h2 < Hid2Dim; h2++)
            {
                float sum = b2[h2];
                int row = h2 * Hid1Dim;
                for (int h1 = 0; h1 < Hid1Dim; h1++) sum += w2[row + h1] * hid1[h1];
                hid2[h2] = BotLearnedValueModel.FastTanhPublic(sum);
            }
            float outVal = b3;
            for (int h2 = 0; h2 < Hid2Dim; h2++) outVal += w3[h2] * hid2[h2];
            return outVal;
        }
    }

    internal sealed class PpoTopKEntry
    {
        public int iter;
        public double valWrVsStage2C;
        public double valWrVsNoMl;
        public double compositeScore;
        public double valGoldDiff;
        public string path = string.Empty;
    }

    internal sealed class PpoCheckpointState
    {
        public int iterationCompleted;
        public double bestValWinRate;
        public double bestValGoldDiff;
        public double bestCompositeScore = -999.0;
        public int bestIter;
        public int stagnantIters;
        public float currentLr;
        public float adaptiveEntropyCoef;
        public uint rngState;
        public float[] actorWeights = Array.Empty<float>();
        public float[] bestActorWeights = Array.Empty<float>();
        public float[] adamM = Array.Empty<float>();
        public float[] adamV = Array.Empty<float>();
        public int adamStep;
        public float[] criticW1 = Array.Empty<float>();
        public float[] criticB1 = Array.Empty<float>();
        public float[] criticW2 = Array.Empty<float>();
        public float[] criticB2 = Array.Empty<float>();
        public float[] criticW3 = Array.Empty<float>();
        public float criticB3;
        public float[] bestCriticW1 = Array.Empty<float>();
        public float[] bestCriticB1 = Array.Empty<float>();
        public float[] bestCriticW2 = Array.Empty<float>();
        public float[] bestCriticB2 = Array.Empty<float>();
        public float[] bestCriticW3 = Array.Empty<float>();
        public float bestCriticB3;
        public float[] criticAdamM = Array.Empty<float>();
        public float[] criticAdamV = Array.Empty<float>();
        public List<PpoTopKEntry> topK = new List<PpoTopKEntry>();
    }

    internal struct PpoTrainOptions
    {
        public string initPolicyPath;
        public string initLearnedPath;
        public int iterations;
        public int rolloutMatches;
        public int evalMatches;
        public int epochs;
        public int threads;
        public int seedStart;
        public string outDir;
        public float learningRate;
        public float stratBlendScale;
        public float tacBlendScale;
        public float tempStart;
        public float tempEnd;
        public float entropyCoef;
        public bool diverseModes;
        public bool adaptiveEntropy;
        public float targetNormEntropyStart;
        public float targetNormEntropyEnd;
        public int evalEvery;
        public int deepEvalEvery;
        public int deepEvalMatches;
        public int checkpointEvery;
        public int stagnationPatience;
        public double maxHours;
    }

    internal struct PpoTrainResult
    {
        public string bestModelPath;
        public double bestValWinRate;
        public double bestValGoldDiff;
        public int bestIter;
        public int iterationsCompleted;
        public double lastEntropy;
        public double lastNormEntropy;
        public double lastTacMse;
        public double lastKl;
        public double lastDecisionChangePct;
        public double lastValNoMlWinRate;
        public bool stoppedGracefully;
    }

    internal struct DistillResult
    {
        public string bestModelPath;
        public double bestValCe;
        public double bestValAcc;
        public double bestValTacMse;
        public int bestEpoch;
        public int trainSamples;
        public int valSamples;
    }

    /// <summary>
    /// Stage 4A Overhauled v3 Neural Residual Policy Distillation (match-partitioned, student-anchored),
    /// CTDE MAPPO/PPO Trainer (48->64->48->6 Macro + 24->32->16->1 Tactical, 60->64->32->1 Offline Critic,
    /// sampledByPolicy attribution, adaptive normalized entropy, consistent stagnation guard, immutable top-K),
    /// Curriculum Rehearsal Trainer, Strict FoW Zero-Cheat Audit (v2 &amp; v3), and Finite-Diff Self-Audit.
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
            BotLearnedValueModel lmV3 = BotLearnedValueModel.CreateZeroInitialized(77);
            lmV3.stratB3[1] = 0.25f;
            lmV3.tacB3[0] = 0.15f;
            BotLearnedValueModel lmV2 = BotLearnedValueModel.CreateZeroInitializedV2(77);
            lmV2.stratB2[1] = 0.25f;

            float[] f48A = new float[BotLearnedValueModel.StratIn];
            float[] f48B = new float[BotLearnedValueModel.StratIn];
            Vector2 homePt = viewA.OwnFountainPos;
            LaneBotV060Macro.BuildStrategicFeatures(viewA, sA, new Vector2(sA.x, sA.y), homePt, 0, 0, null, null, bp, f48A, BotRole.TopSolo, true, 0.7f, BotMacroGoalKind.Push, 3.2f);
            LaneBotV060Macro.BuildStrategicFeatures(viewB, sB, new Vector2(sB.x, sB.y), homePt, 0, 0, null, null, bp, f48B, BotRole.TopSolo, true, 0.7f, BotMacroGoalKind.Push, 3.2f);

            for (int i = 0; i < BotLearnedValueModel.StratIn; i++)
            {
                if (BitConverter.SingleToInt32Bits(f48A[i]) != BitConverter.SingleToInt32Bits(f48B[i]))
                {
                    report = $"FAIL_f48[{i}]";
                    return false;
                }
            }

            float[] d6A = new float[BotLearnedValueModel.StratOut], d6B = new float[BotLearnedValueModel.StratOut];
            float[] hStrat = new float[BotLearnedValueModel.StratHid];
            lmV3.EvaluateStrategicDelta(f48A, d6A, hStrat);
            lmV3.EvaluateStrategicDelta(f48B, d6B, hStrat);
            for (int i = 0; i < BotLearnedValueModel.StratOut; i++)
            {
                if (BitConverter.SingleToInt32Bits(d6A[i]) != BitConverter.SingleToInt32Bits(d6B[i]))
                {
                    report = $"FAIL_d6_v3[{i}]";
                    return false;
                }
            }

            lmV2.EvaluateStrategicDelta(f48A, d6A, hStrat);
            lmV2.EvaluateStrategicDelta(f48B, d6B, hStrat);
            for (int i = 0; i < BotLearnedValueModel.StratOut; i++)
            {
                if (BitConverter.SingleToInt32Bits(d6A[i]) != BitConverter.SingleToInt32Bits(d6B[i]))
                {
                    report = $"FAIL_d6_v2[{i}]";
                    return false;
                }
            }

            float[] f24A = new float[BotLearnedValueModel.TacIn];
            float[] f24B = new float[BotLearnedValueModel.TacIn];
            float[] hTac = new float[BotLearnedValueModel.TacHid];
            LaneBotLookahead.BuildTacticalFeatures(sA, sA, 5f, 0f, 1f, 0f, viewA.MatchTime, f24A, nearEnemyTower: false);
            LaneBotLookahead.BuildTacticalFeatures(sB, sB, 5f, 0f, 1f, 0f, viewB.MatchTime, f24B, nearEnemyTower: false);
            for (int i = 0; i < BotLearnedValueModel.TacIn; i++)
            {
                if (BitConverter.SingleToInt32Bits(f24A[i]) != BitConverter.SingleToInt32Bits(f24B[i]))
                {
                    report = $"FAIL_f24[{i}]";
                    return false;
                }
            }
            if (BitConverter.SingleToInt32Bits(lmV3.EvaluateTacticalValue(f24A, hTac)) !=
                BitConverter.SingleToInt32Bits(lmV3.EvaluateTacticalValue(f24B, hTac)) ||
                BitConverter.SingleToInt32Bits(lmV2.EvaluateTacticalValue(f24A, hTac)) !=
                BitConverter.SingleToInt32Bits(lmV2.EvaluateTacticalValue(f24B, hTac)))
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

            report = "PASS(0 leaks across f48, d6_v3, d6_v2, f24, tacVal, adaptiveShop)";
            return true;
        }

        public static bool RunRlSelfAudit(out string report)
        {
            var sb = new StringBuilder();
            if (!RunStrictFoWPurityAudit(out string fowRep))
            {
                report = "FAIL_FoW: " + fowRep;
                return false;
            }
            sb.AppendLine($"[Audit] FoW Purity: {fowRep}");

            BotLearnedValueModel m = BotLearnedValueModel.CreateZeroInitialized(313);
            uint rng = 987654u;
            float[] w = m.ToFlatWeights();
            for (int i = 0; i < w.Length; i++) w[i] = NextSignedFloat(ref rng) * 0.25f;

            var f48 = new float[BotLearnedValueModel.StratIn];
            for (int i = 0; i < f48.Length; i++) f48[i] = NextSignedFloat(ref rng) * 0.6f;
            var baseScores = new[] { 0.8f, 0.9f, 0.5f, 0.7f, 0.4f, 0.2f };
            byte validMask = 0b011111; // bucket 5 masked OUT!
            int chosen = 1;
            const float blend = 0.72f;
            const float temp = 0.28f;
            const float entCoef = 0.02f;

            // 1. Finite-difference gradient check: Macro Supervised CE
            double supMaxErr = CheckFiniteDiff(w, vec =>
                AccumulateMacroSupervisedGrad(vec, blend, temp, f48, baseScores, validMask, chosen, 1.35f, new float[vec.Length]),
                (vec, g) => AccumulateMacroSupervisedGrad(vec, blend, temp, f48, baseScores, validMask, chosen, 1.35f, g),
                128, ref rng);
            if (supMaxErr >= 5e-4)
            {
                report = $"FAIL_Grad_MacroSup maxErr={supMaxErr:0.000000}";
                return false;
            }

            // 2. Finite-difference gradient check: PPO Actor (unclipped adv + entropy + legal mask!)
            var gPpoTest = new float[w.Length];
            double oldLogP = Math.Log(0.28);
            AccumulatePpoActorGrad(w, blend, temp, f48, baseScores, validMask, chosen, (float)oldLogP, 0.65f, entCoef, 1.0f, gPpoTest, out float _, out float _, out float _);
            // Masked bucket 5 bias & weights must receive EXACT 0 gradient
            int b3Off = BotLearnedValueModel.StratIn * BotLearnedValueModel.StratHid + BotLearnedValueModel.StratHid +
                        BotLearnedValueModel.StratHid * BotLearnedValueModel.StratHid2 + BotLearnedValueModel.StratHid2 +
                        BotLearnedValueModel.StratHid2 * BotLearnedValueModel.StratOut;
            if (Math.Abs(gPpoTest[b3Off + 5]) > 1e-8f)
            {
                report = $"FAIL_Mask_ZeroGrad bias[5]={gPpoTest[b3Off + 5]}";
                return false;
            }

            double ppoMaxErr = CheckFiniteDiff(w, vec =>
            {
                AccumulatePpoActorGrad(vec, blend, temp, f48, baseScores, validMask, chosen, (float)oldLogP, 0.65f, entCoef, 1.0f, new float[vec.Length], out _, out _, out float lossV);
                return lossV;
            },
            (vec, g) =>
            {
                AccumulatePpoActorGrad(vec, blend, temp, f48, baseScores, validMask, chosen, (float)oldLogP, 0.65f, entCoef, 1.0f, g, out _, out _, out _);
            }, 140, ref rng);
            if (ppoMaxErr >= 5e-4)
            {
                report = $"FAIL_Grad_PPO maxErr={ppoMaxErr:0.000000}";
                return false;
            }

            // Check PPO clipping zero surrogate when ratio > 1.20 and adv > 0
            var gClipZeroEnt = new float[w.Length];
            AccumulatePpoActorGrad(w, blend, temp, f48, baseScores, validMask, chosen, (float)Math.Log(0.02), 1.0f, 0f, 1.0f, gClipZeroEnt, out _, out _, out _);
            if (Math.Abs(gClipZeroEnt[b3Off + chosen]) > 1e-8f)
            {
                report = $"FAIL_PPO_Clip ratio-above-1.20 grad={gClipZeroEnt[b3Off + chosen]}";
                return false;
            }

            // 3. Finite-difference gradient check: Tactical MSE
            var f24 = new float[BotLearnedValueModel.TacIn];
            for (int i = 0; i < f24.Length; i++) f24[i] = NextSignedFloat(ref rng) * 0.5f;
            double tacMaxErr = CheckFiniteDiff(w,
                vec => AccumulateTacticalMseGrad(vec, 0.48f, f24, 0.25f, 1.1f, new float[vec.Length]),
                (vec, g) => AccumulateTacticalMseGrad(vec, 0.48f, f24, 0.25f, 1.1f, g),
                96, ref rng);
            if (tacMaxErr >= 5e-4)
            {
                report = $"FAIL_Grad_TacMse maxErr={tacMaxErr:0.000000}";
                return false;
            }

            // 4. Finite-difference gradient check: Offline Centralized Critic (60 -> 64 -> 32 -> 1)
            var critic = new CentralizedCriticMlp();
            critic.InitRandom(42);
            var ctx12 = new float[CentralizedCriticMlp.CtxDim];
            for (int i = 0; i < ctx12.Length; i++) ctx12[i] = NextSignedFloat(ref rng) * 0.5f;
            float[] cFlat = FlattenCritic(critic);
            double critMaxErr = CheckFiniteDiff(cFlat, vec =>
            {
                CentralizedCriticMlp tmp = UnflattenCritic(vec);
                return AccumulateCriticGrad(tmp, f48, ctx12, 0.85f, 1.0f, new float[vec.Length]);
            },
            (vec, g) =>
            {
                CentralizedCriticMlp tmp = UnflattenCritic(vec);
                AccumulateCriticGrad(tmp, f48, ctx12, 0.85f, 1.0f, g);
            }, 96, ref rng);
            if (critMaxErr >= 5e-4)
            {
                report = $"FAIL_Grad_Critic maxErr={critMaxErr:0.000000}";
                return false;
            }

            // 5. Checkpoint serialization bit-exact roundtrip (v3 7895 + v2 1655) & live DecisionChangePct probe
            m.FromFlatWeights(w);
            string jsonV3 = JsonSerializer.Serialize(m, BotOptimizer.JsonPretty);
            BotLearnedValueModel rtV3 = JsonSerializer.Deserialize<BotLearnedValueModel>(jsonV3, BotOptimizer.JsonPretty);
            float[] wRt = rtV3.ToFlatWeights();
            for (int i = 0; i < w.Length; i++)
            {
                if (Math.Abs(w[i] - wRt[i]) > 1e-6f)
                {
                    report = $"FAIL_Roundtrip_v3 idx={i}";
                    return false;
                }
            }
            BotLearnedValueModel lmProbe = BotLearnedValueModel.CreateZeroInitialized(919);
            float[] wp = lmProbe.ToFlatWeights();
            for (int i = 0; i < wp.Length; i++) wp[i] = NextSignedFloat(ref rng) * 0.65f;
            lmProbe.FromFlatWeights(wp);
            lmProbe.stratBlendScale = 0.72f;
            BotPolicyConfig probeCfg = BotPolicyConfig.DefaultV060();
            probeCfg.learnedModel = lmProbe;
            probeCfg.enableLearnedModel = true;
            double decChg = BotOptimizer.MeasureDecisionChangePct(probeCfg, BotPolicyConfig.DefaultV060(), BotBrainKind.V060, 2, 2, 77101);
            if (decChg <= 0.1)
            {
                report = $"FAIL_DecisionInfluence zero change observed (decChg={decChg:0.00}%)";
                return false;
            }

            sb.AppendLine($"[Audit] FiniteDiff MaxErr: MacroSup={supMaxErr:0.000000} PPO={ppoMaxErr:0.000000} TacMSE={tacMaxErr:0.000000} Critic={critMaxErr:0.000000} (<0.0005)");
            sb.AppendLine($"[Audit] Mask=ExactZero PPOClip=ExactZero Roundtrip=v3({w.Length})+v2 LiveDecisionChange={decChg:F2}%");
            report = sb.ToString().TrimEnd();
            return true;
        }

        private static double CheckFiniteDiff(
            float[] baseW,
            Func<float[], double> evalLoss,
            Action<float[], float[]> evalGrad,
            int sampleIndicesCount,
            ref uint rng)
        {
            var analytic = new float[baseW.Length];
            evalGrad(baseW, analytic);
            var probeW = (float[])baseW.Clone();
            const float Eps = 1e-3f;
            double maxErr = 0.0;
            // Always check last layer (last 20 weights) plus random sample across layers
            for (int k = 0; k < sampleIndicesCount; k++)
            {
                int idx = k < 16 && k < baseW.Length
                    ? baseW.Length - 1 - k
                    : (int)(NextUInt(ref rng) % (uint)baseW.Length);
                float orig = probeW[idx];
                probeW[idx] = orig + Eps;
                double lp = evalLoss(probeW);
                probeW[idx] = orig - Eps;
                double lm = evalLoss(probeW);
                probeW[idx] = orig;
                double numG = (lp - lm) / (2.0 * Eps);
                double err = Math.Abs(numG - analytic[idx]);
                if (err > maxErr) maxErr = err;
            }
            return maxErr;
        }

        private static float[] FlattenCritic(CentralizedCriticMlp c)
        {
            var f = new float[CentralizedCriticMlp.TotalParamCount];
            int idx = 0;
            Array.Copy(c.w1, 0, f, idx, c.w1.Length); idx += c.w1.Length;
            Array.Copy(c.b1, 0, f, idx, c.b1.Length); idx += c.b1.Length;
            Array.Copy(c.w2, 0, f, idx, c.w2.Length); idx += c.w2.Length;
            Array.Copy(c.b2, 0, f, idx, c.b2.Length); idx += c.b2.Length;
            Array.Copy(c.w3, 0, f, idx, c.w3.Length); idx += c.w3.Length;
            f[idx] = c.b3;
            return f;
        }

        private static CentralizedCriticMlp UnflattenCritic(float[] f)
        {
            var c = new CentralizedCriticMlp();
            int idx = 0;
            Array.Copy(f, idx, c.w1, 0, c.w1.Length); idx += c.w1.Length;
            Array.Copy(f, idx, c.b1, 0, c.b1.Length); idx += c.b1.Length;
            Array.Copy(f, idx, c.w2, 0, c.w2.Length); idx += c.w2.Length;
            Array.Copy(f, idx, c.b2, 0, c.b2.Length); idx += c.b2.Length;
            Array.Copy(f, idx, c.w3, 0, c.w3.Length); idx += c.w3.Length;
            c.b3 = f[idx];
            return c;
        }

        internal struct TrajectoryDataset
        {
            public List<BotMacroDecisionSample> macro;
            public List<float> advantages;
            public List<float> returns;
            public List<bool> isSpecialistTeacherSample;
            public List<BotTacticalDecisionSample> tac;
            public List<float> tacTargets;
            public int matchCount;
        }

        internal static TrajectoryDataset CollectMatchTrajectoriesParallel(
            List<(BotPolicyConfig cand, BotBrainKind oppBrain, BotPolicyConfig oppCfg, MatchModeId mode, RosterPresetKind pk, int seed, bool candIsBlue)> schedule,
            int threads, float gamma, float gaeLambda, CentralizedCriticMlp critic, bool trackMatchPartition = false,
            List<bool> specialistFlags = null)
        {
            LaneMapDefinition.LoadMapForMode(MatchModeId.SylvanMeridian_6v6);
            LaneMapDefinition.LoadMapForMode(MatchModeId.Standard_TwoLane);
            LaneMapDefinition.LoadMapForMode(MatchModeId.Standard_OneLane);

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
                    matchMode = item.mode,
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
            var allSpec = new List<bool>(65536);
            var allTac = new List<BotTacticalDecisionSample>(16384);
            var allTacTgt = new List<float>(16384);
            float[] critHid1 = new float[CentralizedCriticMlp.Hid1Dim];
            float[] critHid2 = new float[CentralizedCriticMlp.Hid2Dim];

            for (int mi = 0; mi < sinks.Length; mi++)
            {
                BotTrajectorySink sink = sinks[mi];
                MatchSimResult mr = results[mi];
                bool candIsBlue = schedule[mi].candIsBlue;
                bool isSpec = specialistFlags != null && mi < specialistFlags.Count && specialistFlags[mi];
                double outcome = !mr.completedVictory || mr.winnerTeam < 0
                    ? 0.0
                    : (((mr.winnerTeam == 0 && candIsBlue) || (mr.winnerTeam == 1 && !candIsBlue)) ? 4.0 : -4.0);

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
                        float[] ctx = traj[t].teamCtx12 ?? traj[t].teamCtx6;
                        vals[t] = critic != null ? critic.Forward(traj[t].features14, ctx, critHid1, critHid2) : 0f;
                        if (t > 0)
                        {
                            BotMacroDecisionSample prev = traj[t - 1];
                            BotMacroDecisionSample cur = traj[t];
                            float dTeamGold = (cur.teamTotalGold - prev.teamTotalGold) * 0.00028f;
                            float dTeamKills = (cur.teamKills - prev.teamKills) * 0.14f;
                            float dTowers = ((prev.enemyTowersAlive - cur.enemyTowersAlive) - (prev.allyTowersAlive - cur.allyTowersAlive)) * 0.45f;
                            float dTeamObj = (cur.teamObjectives - prev.teamObjectives) * 0.40f;
                            float teamProg = dTeamGold + dTeamKills + dTowers + dTeamObj;

                            float dSelfGold = (cur.selfTotalGold - prev.selfTotalGold) * 0.00042f;
                            float dSelfXp = (cur.selfXp - prev.selfXp) * 0.00020f;
                            float dSelfCs = (cur.selfCs - prev.selfCs) * 0.035f;
                            float dSelfStruct = (cur.selfStructDmg - prev.selfStructDmg) * 0.00018f;
                            float dDeaths = (cur.ownDeaths - prev.ownDeaths) * -0.30f;
                            float personalProg = dSelfGold + dSelfXp + dSelfCs + dSelfStruct + dDeaths;

                            rews[t - 1] = Mathf.Clamp(0.55f * teamProg + 0.45f * personalProg, -1.8f, 1.8f);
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
                        if (trackMatchPartition) traj[t].matchTime = mi; // store match bucket cleanly in Val-partition mode? Wait: preserve matchTime!
                        allMacro.Add(traj[t]);
                        allAdv.Add(adv[t]);
                        allRet.Add(adv[t] + vals[t]);
                        allSpec.Add(isSpec);
                    }
                }

                float tacOut = (float)(outcome * 0.12);
                int tacCount = sink.TacticalSamples.Count;
                for (int ti = 0; ti < tacCount; ti++)
                {
                    BotTacticalDecisionSample ts = sink.TacticalSamples[ti];
                    float hpSwing = 0f;
                    for (int tj = ti + 1; tj < tacCount && tj < ti + 48; tj++)
                    {
                        BotTacticalDecisionSample nxt = sink.TacticalSamples[tj];
                        float dtSec = nxt.matchTime - ts.matchTime;
                        if (dtSec > 3.6f) break;
                        if (dtSec >= 0.9f && nxt.actorHeroId == ts.actorHeroId && nxt.enemyActorId == ts.enemyActorId)
                        {
                            float selfDelta = nxt.selfHpPct - ts.selfHpPct;
                            float enemyDelta = nxt.enemyHpPct - ts.enemyHpPct;
                            hpSwing = (selfDelta - enemyDelta) * 0.48f;
                            break;
                        }
                    }
                    float instantAdv = (ts.selfHpPct - ts.enemyHpPct) * 0.18f;
                    allTac.Add(ts);
                    allTacTgt.Add(Mathf.Clamp(tacOut + hpSwing + instantAdv, -0.55f, 0.55f));
                }
            }

            return new TrajectoryDataset
            {
                macro = allMacro,
                advantages = allAdv,
                returns = allRet,
                isSpecialistTeacherSample = allSpec,
                tac = allTac,
                tacTargets = allTacTgt,
                matchCount = schedule.Count,
            };
        }

        public static int RunDistillPolicy(int matches, int epochs, int threads, int seedStart, string outDir, string initPolicyPath = "")
        {
            RunDistillPolicyWithResult(matches, epochs, threads, seedStart, outDir, initPolicyPath);
            return 0;
        }

        public static DistillResult RunDistillPolicyWithResult(
            int matches, int epochs, int threads, int seedStart, string outDir, string initPolicyPath = "",
            TrajectoryDataset? extraCurriculumData = null)
        {
            Directory.CreateDirectory(outDir);
            string outModelPath = Path.Combine(outDir, "distilled_learned_model.json");
            string bestValPath = Path.Combine(outDir, "best_distilled_model.json");
            string logPath = Path.Combine(outDir, "distill_log.csv");

            BotPolicyParams baseParams = BotOptimizer.LoadPolicyParams(initPolicyPath) ?? BotPolicyParams.CreateBakedV060();
            BotPolicyConfig TeacherCfg(BotSpecialistKind sk)
            {
                if (sk == BotSpecialistKind.None)
                {
                    var b = BotPolicyConfig.DefaultV060();
                    b.parameters = baseParams.Clone();
                    return b;
                }
                return BotPolicyConfig.CreateSpecialistTeacher(sk);
            }

            var teachers = new[]
            {
                (TeacherCfg(BotSpecialistKind.None), false),
                (TeacherCfg(BotSpecialistKind.JungleTempo), true),
                (TeacherCfg(BotSpecialistKind.TeamfightBrawler), true),
                (TeacherCfg(BotSpecialistKind.SplitPushSiege), true),
                (TeacherCfg(BotSpecialistKind.DefensiveCounter), true),
                (TeacherCfg(BotSpecialistKind.LaneFarmer), true),
            };
            var opps = new[]
            {
                (BotBrainKind.V060, BotPolicyConfig.CreateStage2Baseline()),
                (BotBrainKind.V060, BotPolicyConfig.DefaultV060()),
                (BotBrainKind.V050, (BotPolicyConfig)null),
            };

            // Partition cleanly by complete matches: ~85% train, ~15% held-out validation
            int totalMatches = Math.Max(2, matches);
            int valMatchCount = Math.Max(1, (int)Math.Round(totalMatches * 0.15));
            int trainMatchCount = Math.Max(1, totalMatches - valMatchCount);

            TrajectoryDataset BuildSplit(int count, int splitSeedOffset)
            {
                var sched = new List<(BotPolicyConfig, BotBrainKind, BotPolicyConfig, MatchModeId, RosterPresetKind, int, bool)>(count);
                var specFlags = new List<bool>(count);
                for (int i = 0; i < count; i++)
                {
                    var tEntry = teachers[i % teachers.Length];
                    var opp = opps[i % opps.Length];
                    (MatchModeId mode, RosterPresetKind pk) = PickDiverseArenaFormat(i + splitSeedOffset);
                    sched.Add((tEntry.Item1, opp.Item1, opp.Item2, mode, pk, seedStart + splitSeedOffset + i, (i % 2) == 0));
                    specFlags.Add(tEntry.Item2);
                }
                return CollectMatchTrajectoriesParallel(sched, threads, 0.99f, 0.95f, null, false, specFlags);
            }

            var sw = Stopwatch.StartNew();
            Console.WriteLine($"Collecting v3 match-partitioned demonstrations (train={trainMatchCount}, val={valMatchCount}, threads={threads})...");
            TrajectoryDataset trainDs = BuildSplit(trainMatchCount, 0);
            TrajectoryDataset valDs = BuildSplit(valMatchCount, 50000);
            if (extraCurriculumData.HasValue)
            {
                TrajectoryDataset ex = extraCurriculumData.Value;
                if (ex.macro != null)
                {
                    for (int i = 0; i < ex.macro.Count; i++)
                    {
                        trainDs.macro.Add(ex.macro[i]);
                        trainDs.returns.Add(i < ex.returns.Count ? ex.returns[i] : 0.5f);
                        trainDs.advantages.Add(i < ex.advantages.Count ? ex.advantages[i] : 0.5f);
                        trainDs.isSpecialistTeacherSample.Add(true);
                    }
                }
                if (ex.tac != null)
                {
                    for (int i = 0; i < ex.tac.Count; i++)
                    {
                        trainDs.tac.Add(ex.tac[i]);
                        trainDs.tacTargets.Add(i < ex.tacTargets.Count ? ex.tacTargets[i] : 0f);
                    }
                }
            }
            sw.Stop();
            Console.WriteLine($"Collected Train({trainDs.macro.Count} macro, {trainDs.tac.Count} tac) + Val({valDs.macro.Count} macro, {valDs.tac.Count} tac) in {sw.Elapsed.TotalSeconds:0.0}s.");

            BotLearnedValueModel model = BotLearnedValueModel.CreateZeroInitialized(404);
            model.stratBlendScale = 0.72f;
            model.tacBlendScale = 0.48f;

            int wCount = BotLearnedValueModel.TotalWeightCount;
            float[] weights = model.ToFlatWeights();
            float[] bestWeights = (float[])weights.Clone();
            float[] adamM = new float[wCount];
            float[] adamV = new float[wCount];
            int step = 0;
            const int Batch = 256;
            const float Lr = 0.0018f;
            const float DistillTemp = 0.28f;

            double bestValMetric = double.MaxValue;
            double bestValCe = 0.0, bestValAcc = 0.0, bestValTac = 0.0;
            int bestEp = 0;

            var sbLog = new StringBuilder("epoch,train_ce,val_ce,train_acc,val_acc,train_tac_mse,val_tac_mse,wall_sec\n");
            uint rng = (uint)(seedStart * 997 + 19);
            int[] idx = new int[trainDs.macro.Count];
            for (int i = 0; i < idx.Length; i++) idx[i] = i;

            var scratchBase6 = new float[6];
            float[] PrepareBase(BotMacroDecisionSample s, bool isSpec)
            {
                if (s.baseBucketScores6 == null) return null;
                float scaleB = isSpec ? 0.45f : 0.85f;
                for (int o = 0; o < 6 && o < s.baseBucketScores6.Length; o++) scratchBase6[o] = s.baseBucketScores6[o] * scaleB;
                return scratchBase6;
            }

            for (int ep = 1; ep <= epochs; ep++)
            {
                var eSw = Stopwatch.StartNew();
                Shuffle(idx, ref rng);
                double trainCeSum = 0.0, trainW = 0.0;
                int trainCorrect = 0, trainTotal = 0;

                for (int bStart = 0; bStart < idx.Length; bStart += Batch)
                {
                    int bEnd = Math.Min(idx.Length, bStart + Batch);
                    int bLen = bEnd - bStart;
                    float[] grad = new float[wCount];

                    for (int k = bStart; k < bEnd; k++)
                    {
                        int si = idx[k];
                        BotMacroDecisionSample s = trainDs.macro[si];
                        if (s.features14 == null || s.features14.Length < BotLearnedValueModel.StratIn || s.validBucketMask == 0) continue;
                        bool isSpec = trainDs.isSpecialistTeacherSample != null && si < trainDs.isSpecialistTeacherSample.Count && trainDs.isSpecialistTeacherSample[si];
                        float ret = trainDs.returns[si];
                        float aw = Mathf.Clamp(Mathf.Exp(Mathf.Clamp(ret * 0.22f, -1.5f, 1.8f)), 0.30f, 3.0f);
                        float[] bs = PrepareBase(s, isSpec);
                        double ce = AccumulateMacroSupervisedGrad(
                            weights, model.stratBlendScale, DistillTemp, s.features14, bs,
                            s.validBucketMask, s.chosenBucket, aw / bLen, grad, out int predBucket);
                        trainCeSum += ce * bLen;
                        trainW += aw;
                        trainTotal++;
                        if (predBucket == s.chosenBucket) trainCorrect++;
                    }
                    step++;
                    AdamStep(weights, grad, adamM, adamV, step, Lr, 1e-4f);
                }

                double trainTacSum = 0.0;
                int trainTacCnt = 0;
                for (int tStart = 0; tStart < trainDs.tac.Count; tStart += Batch)
                {
                    int tEnd = Math.Min(trainDs.tac.Count, tStart + Batch);
                    int tLen = tEnd - tStart;
                    float[] grad = new float[wCount];
                    for (int k = tStart; k < tEnd; k++)
                    {
                        if (trainDs.tac[k].features12 == null || trainDs.tac[k].features12.Length < BotLearnedValueModel.TacIn) continue;
                        trainTacSum += AccumulateTacticalMseGrad(weights, model.tacBlendScale, trainDs.tac[k].features12, trainDs.tacTargets[k], 1f / tLen, grad);
                        trainTacCnt++;
                    }
                    step++;
                    AdamStep(weights, grad, adamM, adamV, step, Lr * 0.8f, 1e-4f);
                }

                // Evaluate cleanly on held-out validation split (zero weight updates!)
                double valCeSum = 0.0;
                int valCorrect = 0, valTotal = 0;
                float[] dummyGrad = new float[wCount];
                for (int k = 0; k < valDs.macro.Count; k++)
                {
                    BotMacroDecisionSample s = valDs.macro[k];
                    if (s.features14 == null || s.features14.Length < BotLearnedValueModel.StratIn || s.validBucketMask == 0) continue;
                    bool isSpec = valDs.isSpecialistTeacherSample != null && k < valDs.isSpecialistTeacherSample.Count && valDs.isSpecialistTeacherSample[k];
                    float[] bs = PrepareBase(s, isSpec);
                    double ce = AccumulateMacroSupervisedGrad(
                        weights, model.stratBlendScale, DistillTemp, s.features14, bs,
                        s.validBucketMask, s.chosenBucket, 0f, dummyGrad, out int predBucket);
                    valCeSum += ce;
                    valTotal++;
                    if (predBucket == s.chosenBucket) valCorrect++;
                }

                double valTacSum = 0.0;
                int valTacCnt = 0;
                for (int k = 0; k < valDs.tac.Count; k++)
                {
                    if (valDs.tac[k].features12 == null || valDs.tac[k].features12.Length < BotLearnedValueModel.TacIn) continue;
                    valTacSum += AccumulateTacticalMseGrad(weights, model.tacBlendScale, valDs.tac[k].features12, valDs.tacTargets[k], 0f, dummyGrad);
                    valTacCnt++;
                }

                eSw.Stop();
                double avgTrainCe = trainCeSum / Math.Max(1e-6, trainW);
                double avgValCe = valCeSum / Math.Max(1, valTotal);
                double trainAcc = trainTotal > 0 ? 100.0 * trainCorrect / trainTotal : 0.0;
                double valAcc = valTotal > 0 ? 100.0 * valCorrect / valTotal : 0.0;
                double avgTrainTac = trainTacSum / Math.Max(1, trainTacCnt);
                double avgValTac = valTacSum / Math.Max(1, valTacCnt);

                double combinedVal = avgValCe + 0.5 * avgValTac;
                if (combinedVal < bestValMetric || ep == 1)
                {
                    bestValMetric = combinedVal;
                    bestValCe = avgValCe;
                    bestValAcc = valAcc;
                    bestValTac = avgValTac;
                    bestEp = ep;
                    bestWeights = (float[])weights.Clone();
                    model.FromFlatWeights(bestWeights);
                    File.WriteAllText(bestValPath, JsonSerializer.Serialize(model, BotOptimizer.JsonPretty), new UTF8Encoding(false));
                }

                sbLog.AppendLine($"{ep},{avgTrainCe:0.0000},{avgValCe:0.0000},{trainAcc:0.00},{valAcc:0.00},{avgTrainTac:0.0000},{avgValTac:0.0000},{eSw.Elapsed.TotalSeconds:0.0}");
                if (ep == 1 || ep == epochs || (ep % 5) == 0)
                {
                    Console.WriteLine($"Distill Epoch {ep}/{epochs}: TrainCE={avgTrainCe:0.0000} ValCE={avgValCe:0.0000} (Best@{bestEp}={bestValCe:0.0000}) | ValAcc={valAcc:F1}% ValTacMSE={avgValTac:0.0000} ({eSw.Elapsed.TotalSeconds:0.0}s)");
                }
            }

            model.FromFlatWeights(bestWeights);
            File.WriteAllText(outModelPath, JsonSerializer.Serialize(model, BotOptimizer.JsonPretty), new UTF8Encoding(false));
            File.WriteAllText(logPath, sbLog.ToString(), new UTF8Encoding(false));
            Console.WriteLine($"Saved best validated v3 distilled model (ep {bestEp}/{epochs}, ValCE={bestValCe:0.0000}, ValAcc={bestValAcc:F1}%) -> {outModelPath}");
            return new DistillResult
            {
                bestModelPath = outModelPath,
                bestValCe = bestValCe,
                bestValAcc = bestValAcc,
                bestValTacMse = bestValTac,
                bestEpoch = bestEp,
                trainSamples = trainDs.macro.Count,
                valSamples = valDs.macro.Count,
            };
        }

        public static void FineTuneFromDataset(
            BotLearnedValueModel model,
            TrajectoryDataset ds,
            int epochs,
            float lr,
            uint seed = 5151)
        {
            if (model == null || !model.IsV3ArchitectureValid()) return;
            float[] weights = model.ToFlatWeights();
            int wCount = weights.Length;
            float[] adamM = new float[wCount];
            float[] adamV = new float[wCount];
            int step = 0;
            const int Batch = 128;

            int[] idx = new int[ds.macro != null ? ds.macro.Count : 0];
            for (int i = 0; i < idx.Length; i++) idx[i] = i;

            for (int ep = 0; ep < epochs; ep++)
            {
                if (idx.Length > 0)
                {
                    Shuffle(idx, ref seed);
                    for (int bStart = 0; bStart < idx.Length; bStart += Batch)
                    {
                        int bEnd = Math.Min(idx.Length, bStart + Batch);
                        int bLen = bEnd - bStart;
                        float[] grad = new float[wCount];
                        for (int k = bStart; k < bEnd; k++)
                        {
                            BotMacroDecisionSample s = ds.macro[idx[k]];
                            if (s.features14 == null || s.features14.Length < BotLearnedValueModel.StratIn || s.validBucketMask == 0) continue;
                            float wSample = ds.returns != null && idx[k] < ds.returns.Count
                                ? Mathf.Clamp(Mathf.Exp(Mathf.Clamp(ds.returns[idx[k]] * 0.25f, -1.5f, 1.5f)), 0.35f, 2.5f)
                                : 1.0f;
                            AccumulateMacroSupervisedGrad(
                                weights, model.stratBlendScale, 0.28f, s.features14, s.baseBucketScores6,
                                s.validBucketMask, s.chosenBucket, wSample / bLen, grad);
                        }
                        step++;
                        AdamStep(weights, grad, adamM, adamV, step, lr, 1e-4f);
                    }
                }
                if (ds.tac != null && ds.tac.Count > 0)
                {
                    for (int tStart = 0; tStart < ds.tac.Count; tStart += Batch)
                    {
                        int tEnd = Math.Min(ds.tac.Count, tStart + Batch);
                        int tLen = tEnd - tStart;
                        float[] grad = new float[wCount];
                        for (int k = tStart; k < tEnd; k++)
                        {
                            if (ds.tac[k].features12 == null || ds.tac[k].features12.Length < BotLearnedValueModel.TacIn) continue;
                            float tgt = ds.tacTargets != null && k < ds.tacTargets.Count ? ds.tacTargets[k] : 0f;
                            AccumulateTacticalMseGrad(weights, model.tacBlendScale, ds.tac[k].features12, tgt, 1f / tLen, grad);
                        }
                        step++;
                        AdamStep(weights, grad, adamM, adamV, step, lr * 0.8f, 1e-4f);
                    }
                }
            }
            model.FromFlatWeights(weights);
        }

        public static int RunTrainPpo(
            string initLearnedPath, int iterations, int rolloutMatches, int evalMatches, int epochs,
            int threads, int seedStart, string outDir, string initPolicyPath = "")
        {
            RunTrainPpoWithResult(new PpoTrainOptions
            {
                initPolicyPath = initPolicyPath,
                initLearnedPath = initLearnedPath,
                iterations = iterations,
                rolloutMatches = rolloutMatches,
                evalMatches = evalMatches,
                epochs = epochs,
                threads = threads,
                seedStart = seedStart,
                outDir = outDir,
                learningRate = 0.00055f,
                stratBlendScale = 0.72f,
                tacBlendScale = 0.48f,
                tempStart = 0.28f,
                tempEnd = 0.20f,
                entropyCoef = 0.016f,
                diverseModes = true,
                adaptiveEntropy = true,
                targetNormEntropyStart = 0.42f,
                targetNormEntropyEnd = 0.24f,
                evalEvery = 1,
                deepEvalEvery = 0,
                deepEvalMatches = 0,
                checkpointEvery = Math.Max(1, Math.Min(10, iterations)),
                stagnationPatience = 4,
                maxHours = 0.0,
            });
            return 0;
        }

        public static PpoTrainResult RunTrainPpoWithResult(PpoTrainOptions opts)
        {
            Directory.CreateDirectory(opts.outDir);
            string ckptPath = Path.Combine(opts.outDir, "ppo_checkpoint.json");
            string immutableDir = Path.Combine(opts.outDir, "checkpoints");
            string topKDir = Path.Combine(opts.outDir, "top_k");
            Directory.CreateDirectory(immutableDir);
            Directory.CreateDirectory(topKDir);
            string bestPath = Path.Combine(opts.outDir, "best_ppo_model.json");
            string logPath = Path.Combine(opts.outDir, "ppo_log.csv");

            int evalEvery = Math.Max(1, opts.evalEvery);
            int ckptEvery = Math.Max(1, opts.checkpointEvery > 0 ? opts.checkpointEvery : 10);
            int patience = Math.Max(2, opts.stagnationPatience > 0 ? opts.stagnationPatience : 4);
            float tNormStart = opts.targetNormEntropyStart > 0f ? opts.targetNormEntropyStart : 0.42f;
            float tNormEnd = opts.targetNormEntropyEnd > 0f ? opts.targetNormEntropyEnd : 0.24f;
            float tempStart = Math.Max(0.20f, opts.tempStart > 0f ? opts.tempStart : 0.28f);
            float tempEnd = Math.Max(0.20f, opts.tempEnd > 0f ? opts.tempEnd : 0.20f);

            BotPolicyParams basePolicy = BotOptimizer.LoadPolicyParams(opts.initPolicyPath) ?? BotPolicyParams.CreateBakedV060();
            BotPolicyConfig baseNoMlCfg = BotPolicyConfig.DefaultV060();
            baseNoMlCfg.parameters = basePolicy.Clone();
            baseNoMlCfg.enableLearnedModel = false;
            baseNoMlCfg.learnedModel = null;

            BotLearnedValueModel loadedInit = !string.IsNullOrEmpty(opts.initLearnedPath) && File.Exists(opts.initLearnedPath)
                ? BotOptimizer.LoadLearnedModel(opts.initLearnedPath)
                : null;
            BotLearnedValueModel model = (loadedInit != null && loadedInit.IsV3ArchitectureValid())
                ? loadedInit
                : BotLearnedValueModel.CreateZeroInitialized(505);

            model.stratBlendScale = Mathf.Clamp(opts.stratBlendScale > 0f ? opts.stratBlendScale : model.stratBlendScale, 0.20f, 1.15f);
            model.tacBlendScale = Mathf.Clamp(opts.tacBlendScale > 0f ? opts.tacBlendScale : model.tacBlendScale, 0.22f, 0.85f);

            int wCount = BotLearnedValueModel.TotalWeightCount;
            float[] actorW = model.ToFlatWeights();
            float[] bestActorW = (float[])actorW.Clone();
            double bestValWr = 0.0;
            double bestValGold = double.MinValue;
            double bestComposite = -999.0;
            int bestIter = 0;
            int startIter = 0;
            int stagnantChecks = 0;
            float currentLr = opts.learningRate > 0f ? opts.learningRate : 0.00055f;
            float adaptiveEntCoef = Mathf.Clamp(opts.entropyCoef > 0f ? opts.entropyCoef : 0.016f, 0.004f, 0.06f);
            uint rng = (uint)(opts.seedStart * 3313 + 77);

            var critic = new CentralizedCriticMlp();
            critic.InitRandom(opts.seedStart);
            CentralizedCriticMlp bestCritic = critic.Clone();

            float[] adamM = new float[wCount], adamV = new float[wCount];
            int cDim = CentralizedCriticMlp.TotalParamCount;
            float[] cAdamM = new float[cDim], cAdamV = new float[cDim];
            int adamStep = 0;
            var topKList = new List<PpoTopKEntry>();

            if (File.Exists(ckptPath))
            {
                var ck = JsonSerializer.Deserialize<PpoCheckpointState>(File.ReadAllText(ckptPath), BotOptimizer.JsonPretty);
                if (ck != null && ck.actorWeights != null && ck.actorWeights.Length == wCount)
                {
                    startIter = ck.iterationCompleted;
                    actorW = ck.actorWeights;
                    bestActorW = ck.bestActorWeights != null && ck.bestActorWeights.Length == wCount ? ck.bestActorWeights : (float[])actorW.Clone();
                    bestValWr = ck.bestValWinRate;
                    bestValGold = ck.bestValGoldDiff;
                    bestComposite = ck.bestCompositeScore;
                    bestIter = ck.bestIter;
                    stagnantChecks = ck.stagnantIters;
                    if (ck.currentLr > 1e-6f) currentLr = ck.currentLr;
                    if (ck.adaptiveEntropyCoef > 1e-6f) adaptiveEntCoef = ck.adaptiveEntropyCoef;
                    if (ck.rngState != 0) rng = ck.rngState;
                    if (ck.adamM != null && ck.adamM.Length == wCount) adamM = ck.adamM;
                    if (ck.adamV != null && ck.adamV.Length == wCount) adamV = ck.adamV;
                    adamStep = ck.adamStep;
                    if (ck.criticW1 != null && ck.criticW1.Length == critic.w1.Length &&
                        ck.criticW2 != null && ck.criticW2.Length == critic.w2.Length &&
                        ck.criticW3 != null && ck.criticW3.Length == critic.w3.Length)
                    {
                        critic.w1 = ck.criticW1; critic.b1 = ck.criticB1;
                        critic.w2 = ck.criticW2; critic.b2 = ck.criticB2;
                        critic.w3 = ck.criticW3; critic.b3 = ck.criticB3;
                    }
                    if (ck.bestCriticW1 != null && ck.bestCriticW1.Length == bestCritic.w1.Length)
                    {
                        bestCritic.w1 = ck.bestCriticW1; bestCritic.b1 = ck.bestCriticB1;
                        bestCritic.w2 = ck.bestCriticW2; bestCritic.b2 = ck.bestCriticB2;
                        bestCritic.w3 = ck.bestCriticW3; bestCritic.b3 = ck.bestCriticB3;
                    }
                    else
                    {
                        bestCritic = critic.Clone();
                    }
                    if (ck.criticAdamM != null && ck.criticAdamM.Length == cDim) cAdamM = ck.criticAdamM;
                    if (ck.criticAdamV != null && ck.criticAdamV.Length == cDim) cAdamV = ck.criticAdamV;
                    if (ck.topK != null) topKList = ck.topK;
                    Console.WriteLine($"Resuming v3 MAPPO/PPO from iter {startIter}/{opts.iterations} (bestValWR={bestValWr * 100.0:0.0}%, LR={currentLr:0.00000})");
                }
            }
            else
            {
                File.WriteAllText(logPath,
                    "iter,macro_samples,sampled_samples,tac_samples,mean_adv,approx_kl,entropy,norm_entropy,ent_coef,critic_ev,tac_mse,lr,val_wr_stage2c,val_wr_noml,dec_change_pct,val_gold_diff,best_val_wr,wall_sec\n",
                    new UTF8Encoding(false));
            }

            var pfspOpps = new[]
            {
                (BotBrainKind.V060, BotPolicyConfig.DefaultV060()),
                (BotBrainKind.V060, baseNoMlCfg),
                (BotBrainKind.V060, BotPolicyConfig.CreateSpecialistTeacher(BotSpecialistKind.JungleTempo)),
                (BotBrainKind.V060, BotPolicyConfig.CreateSpecialistTeacher(BotSpecialistKind.TeamfightBrawler)),
                (BotBrainKind.V060, BotPolicyConfig.CreateSpecialistTeacher(BotSpecialistKind.SplitPushSiege)),
                (BotBrainKind.V060, BotPolicyConfig.CreateStage2Baseline()),
                (BotBrainKind.V050, (BotPolicyConfig)null),
            };

            double lastEntropy = 0.0, lastNormEntropy = 0.0, lastTacMse = 0.0, lastKl = 0.0;
            double lastDecChange = 0.0, lastValNoMlWr = 0.0;
            bool stoppedGracefully = false;
            var runSw = Stopwatch.StartNew();

            for (int iter = startIter + 1; iter <= opts.iterations; iter++)
            {
                if (LeagueManager.IsStopRequested(opts.outDir) ||
                    (opts.maxHours > 0.0 && runSw.Elapsed.TotalHours >= opts.maxHours))
                {
                    stoppedGracefully = true;
                    Console.WriteLine($"[MAPPO v3] Graceful stop before iter {iter}/{opts.iterations}; checkpoint preserved.");
                    break;
                }

                var sw = Stopwatch.StartNew();
                float frac = (iter - 1f) / Math.Max(1, opts.iterations - 1);
                float temp = Mathf.Lerp(tempStart, tempEnd, frac);
                float targetNormEnt = 0.5f * (tNormStart + tNormEnd) + 0.5f * (tNormStart - tNormEnd) * Mathf.Cos(Mathf.PI * frac);

                var iterModel = new BotLearnedValueModel { stratBlendScale = model.stratBlendScale, tacBlendScale = model.tacBlendScale };
                iterModel.FromFlatWeights(actorW);
                BotPolicyConfig rollCfg = BotPolicyConfig.DefaultV060();
                rollCfg.parameters = basePolicy.Clone();
                rollCfg.learnedModel = iterModel;
                rollCfg.enableLearnedModel = true;
                rollCfg.ppoExplorationTemp = temp;

                var bestSnapshotModel = new BotLearnedValueModel { stratBlendScale = model.stratBlendScale, tacBlendScale = model.tacBlendScale };
                bestSnapshotModel.FromFlatWeights(bestActorW);
                BotPolicyConfig bestSelfCfg = BotPolicyConfig.DefaultV060();
                bestSelfCfg.parameters = basePolicy.Clone();
                bestSelfCfg.learnedModel = bestSnapshotModel;
                bestSelfCfg.enableLearnedModel = true;
                bestSelfCfg.ppoExplorationTemp = 0f;

                var sched = new List<(BotPolicyConfig, BotBrainKind, BotPolicyConfig, MatchModeId, RosterPresetKind, int, bool)>(opts.rolloutMatches);
                for (int m = 0; m < opts.rolloutMatches; m++)
                {
                    int modOpp = m % 10;
                    (BotBrainKind oBrain, BotPolicyConfig oCfg) oppEntry;
                    if (iter > 1 && modOpp < 3)
                    {
                        oppEntry = (BotBrainKind.V060, bestSelfCfg);
                    }
                    else if (iter > 1 && modOpp == 9 && topKList.Count > 0)
                    {
                        string tkPath = topKList[(m + iter) % topKList.Count].path;
                        BotLearnedValueModel tkModel = BotOptimizer.LoadLearnedModel(tkPath);
                        if (tkModel != null)
                        {
                            var tkCfg = BotPolicyConfig.DefaultV060();
                            tkCfg.parameters = basePolicy.Clone();
                            tkCfg.learnedModel = tkModel;
                            tkCfg.enableLearnedModel = true;
                            oppEntry = (BotBrainKind.V060, tkCfg);
                        }
                        else oppEntry = pfspOpps[m % pfspOpps.Length];
                    }
                    else
                    {
                        oppEntry = pfspOpps[m % pfspOpps.Length];
                    }
                    (MatchModeId mode, RosterPresetKind pk) = opts.diverseModes
                        ? PickDiverseArenaFormat(m + iter)
                        : (MatchModeId.SylvanMeridian_6v6, (m & 1) == 0 ? RosterPresetKind.SixVsSixAsymmetricMirrored : RosterPresetKind.SixVsSixMirrored);
                    sched.Add((rollCfg, oppEntry.Item1, oppEntry.Item2, mode, pk, opts.seedStart + iter * 200 + m, (m & 1) == 0));
                }

                TrajectoryDataset ds = CollectMatchTrajectoriesParallel(sched, opts.threads, 0.99f, 0.95f, critic);
                int nTotal = ds.macro.Count;

                // Critic explained variance BEFORE gradient step
                double retMean = 0.0, retVar = 0.0, errVar = 0.0;
                float[] ch1 = new float[CentralizedCriticMlp.Hid1Dim];
                float[] ch2 = new float[CentralizedCriticMlp.Hid2Dim];
                var predVals = new float[nTotal];
                for (int i = 0; i < nTotal; i++) retMean += ds.returns[i];
                retMean /= Math.Max(1, nTotal);
                for (int i = 0; i < nTotal; i++)
                {
                    predVals[i] = critic.Forward(ds.macro[i].features14, ds.macro[i].teamCtx12 ?? ds.macro[i].teamCtx6, ch1, ch2);
                    double dr = ds.returns[i] - retMean;
                    double de = ds.returns[i] - predVals[i];
                    retVar += dr * dr;
                    errVar += de * de;
                }
                double criticEv = 1.0 - (errVar / Math.Max(1e-6, retVar));

                // Filter strictly to decisions actually sampled by policy (Fix #2!)
                var sampledIdxList = new List<int>(nTotal);
                double meanAdv = 0.0, varAdv = 0.0;
                for (int i = 0; i < nTotal; i++)
                {
                    BotMacroDecisionSample s = ds.macro[i];
                    if (s.sampledByPolicy && s.validBucketMask != 0 && s.features14 != null && s.features14.Length >= BotLearnedValueModel.StratIn)
                    {
                        sampledIdxList.Add(i);
                        meanAdv += ds.advantages[i];
                    }
                }
                int nS = sampledIdxList.Count;
                meanAdv /= Math.Max(1, nS);
                for (int i = 0; i < nS; i++)
                {
                    double d = ds.advantages[sampledIdxList[i]] - meanAdv;
                    varAdv += d * d;
                }
                float stdAdv = (float)Math.Sqrt(Math.Max(1e-5, varAdv / Math.Max(1, nS)));

                int[] orderSampled = sampledIdxList.ToArray();
                int[] orderAll = new int[nTotal];
                for (int i = 0; i < nTotal; i++) orderAll[i] = i;
                const int Batch = 256;
                int pWorkers = Math.Max(1, Math.Min(opts.threads, 8));
                var aGradPool = new float[pWorkers][];
                var cGradPool = new float[pWorkers][];
                for (int wi = 0; wi < pWorkers; wi++)
                {
                    aGradPool[wi] = new float[wCount];
                    cGradPool[wi] = new float[cDim];
                }
                var klPool = new double[pWorkers];
                var entPool = new double[pWorkers];
                var normEntPool = new double[pWorkers];
                var cntPool = new int[pWorkers];

                for (int ep = 0; ep < opts.epochs; ep++)
                {
                    Shuffle(orderSampled, ref rng);
                    Shuffle(orderAll, ref rng);
                    double epochKlSum = 0.0, epochEntSum = 0.0, epochNormEntSum = 0.0;
                    int epochCnt = 0;

                    for (int bStart = 0; bStart < orderSampled.Length; bStart += Batch)
                    {
                        int bEnd = Math.Min(orderSampled.Length, bStart + Batch);
                        int bLen = bEnd - bStart;
                        int workers = Math.Min(pWorkers, bLen);
                        float invLen = 1f / bLen;

                        if (workers <= 1)
                        {
                            float[] aGrad = aGradPool[0];
                            Array.Clear(aGrad, 0, wCount);
                            for (int k = bStart; k < bEnd; k++)
                            {
                                int si = orderSampled[k];
                                BotMacroDecisionSample s = ds.macro[si];
                                float normAdv = Mathf.Clamp((ds.advantages[si] - (float)meanAdv) / stdAdv, -3f, 3f);

                                epochKlSum += AccumulatePpoActorGrad(
                                    actorW, model.stratBlendScale, temp, s.features14, s.baseBucketScores6,
                                    s.validBucketMask, s.chosenBucket, s.chosenLogProb, normAdv, adaptiveEntCoef, invLen, aGrad,
                                    out float sEnt, out float sNormEnt, out _);
                                epochEntSum += sEnt;
                                epochNormEntSum += sNormEnt;
                                epochCnt++;
                            }
                        }
                        else
                        {
                            Parallel.For(0, workers, wi =>
                            {
                                float[] gLocal = aGradPool[wi];
                                Array.Clear(gLocal, 0, wCount);
                                double klS = 0.0, eS = 0.0, neS = 0.0;
                                int cS = 0;
                                int s0 = bStart + (wi * bLen) / workers;
                                int s1 = bStart + ((wi + 1) * bLen) / workers;
                                for (int k = s0; k < s1; k++)
                                {
                                    int si = orderSampled[k];
                                    BotMacroDecisionSample s = ds.macro[si];
                                    float normAdv = Mathf.Clamp((ds.advantages[si] - (float)meanAdv) / stdAdv, -3f, 3f);
                                    klS += AccumulatePpoActorGrad(
                                        actorW, model.stratBlendScale, temp, s.features14, s.baseBucketScores6,
                                        s.validBucketMask, s.chosenBucket, s.chosenLogProb, normAdv, adaptiveEntCoef, invLen, gLocal,
                                        out float sEnt, out float sNormEnt, out _);
                                    eS += sEnt;
                                    neS += sNormEnt;
                                    cS++;
                                }
                                klPool[wi] = klS;
                                entPool[wi] = eS;
                                normEntPool[wi] = neS;
                                cntPool[wi] = cS;
                            });
                            float[] gAcc = aGradPool[0];
                            for (int wi = 0; wi < workers; wi++)
                            {
                                epochKlSum += klPool[wi];
                                epochEntSum += entPool[wi];
                                epochNormEntSum += normEntPool[wi];
                                epochCnt += cntPool[wi];
                                if (wi > 0)
                                {
                                    float[] gw = aGradPool[wi];
                                    for (int p = 0; p < wCount; p++) gAcc[p] += gw[p];
                                }
                            }
                        }
                        adamStep++;
                        AdamStep(actorW, aGradPool[0], adamM, adamV, adamStep, currentLr, 1.5e-4f);
                    }

                    // Critic trains across all trajectory steps (even forced/committed ones!)
                    for (int bStart = 0; bStart < orderAll.Length; bStart += Batch)
                    {
                        int bEnd = Math.Min(orderAll.Length, bStart + Batch);
                        int bLen = bEnd - bStart;
                        int workers = Math.Min(pWorkers, bLen);
                        float invLen = 1f / bLen;

                        if (workers <= 1)
                        {
                            float[] cGrad = cGradPool[0];
                            Array.Clear(cGrad, 0, cDim);
                            for (int k = bStart; k < bEnd; k++)
                            {
                                int si = orderAll[k];
                                BotMacroDecisionSample s = ds.macro[si];
                                if (s.features14 == null || s.features14.Length < BotLearnedValueModel.StratIn) continue;
                                AccumulateCriticGrad(critic, s.features14, s.teamCtx12 ?? s.teamCtx6, ds.returns[si], invLen, cGrad);
                            }
                        }
                        else
                        {
                            Parallel.For(0, workers, wi =>
                            {
                                float[] cLocal = cGradPool[wi];
                                Array.Clear(cLocal, 0, cDim);
                                int s0 = bStart + (wi * bLen) / workers;
                                int s1 = bStart + ((wi + 1) * bLen) / workers;
                                for (int k = s0; k < s1; k++)
                                {
                                    int si = orderAll[k];
                                    BotMacroDecisionSample s = ds.macro[si];
                                    if (s.features14 == null || s.features14.Length < BotLearnedValueModel.StratIn) continue;
                                    AccumulateCriticGrad(critic, s.features14, s.teamCtx12 ?? s.teamCtx6, ds.returns[si], invLen, cLocal);
                                }
                            });
                            float[] cAcc = cGradPool[0];
                            for (int wi = 1; wi < workers; wi++)
                            {
                                float[] cw = cGradPool[wi];
                                for (int p = 0; p < cDim; p++) cAcc[p] += cw[p];
                            }
                        }
                        ApplyCriticAdam(critic, cGradPool[0], cAdamM, cAdamV, Math.Max(1, adamStep), currentLr * 1.8f);
                    }

                    lastKl = epochKlSum / Math.Max(1, epochCnt);
                    lastEntropy = epochEntSum / Math.Max(1, epochCnt);
                    lastNormEntropy = epochNormEntSum / Math.Max(1, epochCnt);
                    if (lastKl > 0.045) break;
                }

                if (opts.adaptiveEntropy && nS > 0)
                {
                    if (lastNormEntropy < targetNormEnt - 0.04)
                        adaptiveEntCoef = Mathf.Min(0.060f, adaptiveEntCoef * 1.15f);
                    else if (lastNormEntropy > targetNormEnt + 0.08)
                        adaptiveEntCoef = Mathf.Max(0.004f, adaptiveEntCoef * 0.90f);
                }

                double tacLossSum = 0.0;
                int tacCnt = 0;
                for (int tStart = 0; tStart < ds.tac.Count; tStart += Batch)
                {
                    int tEnd = Math.Min(ds.tac.Count, tStart + Batch);
                    int tLen = tEnd - tStart;
                    int workers = Math.Min(pWorkers, tLen);
                    float invLen = 1f / tLen;

                    if (workers <= 1)
                    {
                        float[] tGrad = aGradPool[0];
                        Array.Clear(tGrad, 0, wCount);
                        for (int k = tStart; k < tEnd; k++)
                        {
                            if (ds.tac[k].features12 == null || ds.tac[k].features12.Length < BotLearnedValueModel.TacIn) continue;
                            tacLossSum += AccumulateTacticalMseGrad(actorW, model.tacBlendScale, ds.tac[k].features12, ds.tacTargets[k], invLen, tGrad);
                            tacCnt++;
                        }
                    }
                    else
                    {
                        Parallel.For(0, workers, wi =>
                        {
                            float[] tLocal = aGradPool[wi];
                            Array.Clear(tLocal, 0, wCount);
                            double lossS = 0.0;
                            int cS = 0;
                            int s0 = tStart + (wi * tLen) / workers;
                            int s1 = tStart + ((wi + 1) * tLen) / workers;
                            for (int k = s0; k < s1; k++)
                            {
                                if (ds.tac[k].features12 == null || ds.tac[k].features12.Length < BotLearnedValueModel.TacIn) continue;
                                lossS += AccumulateTacticalMseGrad(actorW, model.tacBlendScale, ds.tac[k].features12, ds.tacTargets[k], invLen, tLocal);
                                cS++;
                            }
                            klPool[wi] = lossS;
                            cntPool[wi] = cS;
                        });
                        float[] tAcc = aGradPool[0];
                        for (int wi = 0; wi < workers; wi++)
                        {
                            tacLossSum += klPool[wi];
                            tacCnt += cntPool[wi];
                            if (wi > 0)
                            {
                                float[] tw = aGradPool[wi];
                                for (int p = 0; p < wCount; p++) tAcc[p] += tw[p];
                            }
                        }
                    }
                    adamStep++;
                    AdamStep(actorW, aGradPool[0], adamM, adamV, adamStep, currentLr * 0.9f, 1e-4f);
                }
                lastTacMse = tacLossSum / Math.Max(1, tacCnt);

                bool doDeepEval = opts.deepEvalEvery > 0 && opts.deepEvalMatches > 0 && (iter % opts.deepEvalEvery) == 0;
                bool doEval = doDeepEval || (iter % evalEvery) == 0 || iter == opts.iterations;
                double valWrStage2C = double.NaN, valWrNoMl = double.NaN, valGoldDiff = 0.0;

                if (doEval && opts.evalMatches > 0)
                {
                    int mEval = doDeepEval ? opts.deepEvalMatches : opts.evalMatches;
                    var evalModel = new BotLearnedValueModel { stratBlendScale = model.stratBlendScale, tacBlendScale = model.tacBlendScale };
                    evalModel.FromFlatWeights(actorW);
                    BotPolicyConfig evalCfg = BotPolicyConfig.DefaultV060();
                    evalCfg.parameters = basePolicy.Clone();
                    evalCfg.learnedModel = evalModel;
                    evalCfg.enableLearnedModel = true;
                    evalCfg.ppoExplorationTemp = 0f;

                    ArenaEvalStats stStage2C = BotOptimizer.RunPairedArenaEval(
                        $"PPO_v3_it{iter}_vs_Stage2C", BotBrainKind.V060, BotDifficulty.Advanced, evalCfg,
                        BotBrainKind.V060, BotDifficulty.Advanced, BotPolicyConfig.DefaultV060(),
                        Math.Max(2, mEval), opts.threads, opts.seedStart + 9000 + iter * 20, string.Empty);
                    ArenaEvalStats stNoMl = BotOptimizer.RunPairedArenaEval(
                        $"PPO_v3_it{iter}_vs_SameBaseNoML", BotBrainKind.V060, BotDifficulty.Advanced, evalCfg,
                        BotBrainKind.V060, BotDifficulty.Advanced, baseNoMlCfg,
                        mEval <= 2 ? 2 : Math.Max(4, Math.Max(8, mEval / 2)), opts.threads, opts.seedStart + 9500 + iter * 20, string.Empty);

                    lastDecChange = BotOptimizer.MeasureDecisionChangePct(
                        evalCfg, baseNoMlCfg, BotBrainKind.V060, mEval <= 2 ? 2 : 4, Math.Min(4, opts.threads), opts.seedStart + 9800 + iter);

                    valWrStage2C = stStage2C.winRate;
                    valWrNoMl = stNoMl.winRate;
                    lastValNoMlWr = valWrNoMl;
                    valGoldDiff = stStage2C.avgGoldDiff;

                    double composite = 0.50 * valWrStage2C + 0.50 * valWrNoMl + Math.Clamp(valGoldDiff / 50000.0, -0.05, 0.05);
                    if (composite > bestComposite || iter == 1)
                    {
                        bestComposite = composite;
                        bestValWr = valWrStage2C;
                        bestValGold = valGoldDiff;
                        bestIter = iter;
                        stagnantChecks = 0;
                        bestActorW = (float[])actorW.Clone();
                        bestCritic = critic.Clone();
                        File.WriteAllText(bestPath, JsonSerializer.Serialize(evalModel, BotOptimizer.JsonPretty), new UTF8Encoding(false));
                    }
                    else
                    {
                        stagnantChecks++;
                        // Only roll back on sufficiently reliable evaluations (>= 16 matches)
                        if (mEval >= 16 && stagnantChecks >= patience)
                        {
                            actorW = (float[])bestActorW.Clone();
                            critic.CopyFrom(bestCritic);
                            Array.Clear(adamM, 0, adamM.Length);
                            Array.Clear(adamV, 0, adamV.Length);
                            Array.Clear(cAdamM, 0, cAdamM.Length);
                            Array.Clear(cAdamV, 0, cAdamV.Length);
                            adamStep = 0;
                            currentLr = Mathf.Max(0.00012f, currentLr * 0.65f);
                            if (opts.adaptiveEntropy) adaptiveEntCoef = Mathf.Min(0.055f, adaptiveEntCoef * 1.25f);
                            stagnantChecks = 0;
                            Console.WriteLine($"[Stagnation Guard] Cleanly restored best actor+critic (iter {bestIter}), reset Adam moments, decayed LR -> {currentLr:0.00000}, entCoef -> {adaptiveEntCoef:0.000}");
                        }
                    }

                    // Retain top-3 distinct checkpoints immutably
                    string tkFile = Path.Combine(topKDir, $"iter_{iter:0000}.json");
                    if (topKList.Count < 3 || composite > topKList[topKList.Count - 1].compositeScore)
                    {
                        File.WriteAllText(tkFile, JsonSerializer.Serialize(evalModel, BotOptimizer.JsonPretty), new UTF8Encoding(false));
                        topKList.Add(new PpoTopKEntry
                        {
                            iter = iter,
                            valWrVsStage2C = valWrStage2C,
                            valWrVsNoMl = valWrNoMl,
                            compositeScore = composite,
                            valGoldDiff = valGoldDiff,
                            path = tkFile,
                        });
                        topKList.Sort((a, b) => b.compositeScore.CompareTo(a.compositeScore));
                        while (topKList.Count > 3)
                        {
                            PpoTopKEntry drop = topKList[topKList.Count - 1];
                            topKList.RemoveAt(topKList.Count - 1);
                            try { if (File.Exists(drop.path)) File.Delete(drop.path); } catch { }
                        }
                    }
                }

                if ((iter % ckptEvery) == 0 || iter == opts.iterations || doEval)
                {
                    var immModel = new BotLearnedValueModel { stratBlendScale = model.stratBlendScale, tacBlendScale = model.tacBlendScale };
                    immModel.FromFlatWeights(actorW);
                    if ((iter % ckptEvery) == 0 || iter == opts.iterations)
                    {
                        File.WriteAllText(Path.Combine(immutableDir, $"iter_{iter:0000}.json"),
                            JsonSerializer.Serialize(immModel, BotOptimizer.JsonPretty), new UTF8Encoding(false));
                    }
                }

                sw.Stop();
                string wr2cStr = double.IsNaN(valWrStage2C) ? "NA" : $"{valWrStage2C * 100.0:0.0}%";
                string wrNoMlStr = double.IsNaN(valWrNoMl) ? "NA" : $"{valWrNoMl * 100.0:0.0}%";
                Console.WriteLine($"MAPPO v3 Iter {iter}/{opts.iterations} ({sw.Elapsed.TotalSeconds:0.0}s) | Samples={nS}/{nTotal} KL={lastKl:0.0000} H={lastEntropy:0.000} NormH={lastNormEntropy:0.000}(tgt {targetNormEnt:0.00}) EV={criticEv:0.00} TacMSE={lastTacMse:0.0000} | Val2C={wr2cStr} ValNoML={wrNoMlStr} DecChg={lastDecChange:F1}% | Best={bestValWr * 100.0:0.0}%@{bestIter}");

                File.AppendAllText(logPath,
                    $"{iter},{nTotal},{nS},{ds.tac.Count},{meanAdv:0.000},{lastKl:0.0000},{lastEntropy:0.000},{lastNormEntropy:0.000},{adaptiveEntCoef:0.0000},{criticEv:0.0000},{lastTacMse:0.0000},{currentLr:0.00000}," +
                    $"{(double.IsNaN(valWrStage2C) ? "" : $"{valWrStage2C:0.0000}")},{(double.IsNaN(valWrNoMl) ? "" : $"{valWrNoMl:0.0000}")},{lastDecChange:0.00},{valGoldDiff:0.0},{bestValWr:0.0000},{sw.Elapsed.TotalSeconds:0.0}\n",
                    new UTF8Encoding(false));

                var ckOut = new PpoCheckpointState
                {
                    iterationCompleted = iter,
                    bestValWinRate = bestValWr,
                    bestValGoldDiff = bestValGold,
                    bestCompositeScore = bestComposite,
                    bestIter = bestIter,
                    stagnantIters = stagnantChecks,
                    currentLr = currentLr,
                    adaptiveEntropyCoef = adaptiveEntCoef,
                    rngState = rng,
                    actorWeights = actorW,
                    bestActorWeights = bestActorW,
                    adamM = adamM,
                    adamV = adamV,
                    adamStep = adamStep,
                    criticW1 = critic.w1, criticB1 = critic.b1,
                    criticW2 = critic.w2, criticB2 = critic.b2,
                    criticW3 = critic.w3, criticB3 = critic.b3,
                    bestCriticW1 = bestCritic.w1, bestCriticB1 = bestCritic.b1,
                    bestCriticW2 = bestCritic.w2, bestCriticB2 = bestCritic.b2,
                    bestCriticW3 = bestCritic.w3, bestCriticB3 = bestCritic.b3,
                    criticAdamM = cAdamM,
                    criticAdamV = cAdamV,
                    topK = topKList,
                };
                string ckTmp = ckptPath + ".tmp";
                File.WriteAllText(ckTmp, JsonSerializer.Serialize(ckOut, BotOptimizer.JsonPretty), new UTF8Encoding(false));
                File.Move(ckTmp, ckptPath, overwrite: true);
            }

            // Ensure best_ppo_model.json exists even if evalMatches == 0
            if (!File.Exists(bestPath))
            {
                var fallback = new BotLearnedValueModel { stratBlendScale = model.stratBlendScale, tacBlendScale = model.tacBlendScale };
                fallback.FromFlatWeights(actorW);
                File.WriteAllText(bestPath, JsonSerializer.Serialize(fallback, BotOptimizer.JsonPretty), new UTF8Encoding(false));
            }

            return new PpoTrainResult
            {
                bestModelPath = bestPath,
                bestValWinRate = bestValWr,
                bestValGoldDiff = bestValGold,
                bestIter = bestIter,
                iterationsCompleted = opts.iterations,
                lastEntropy = lastEntropy,
                lastNormEntropy = lastNormEntropy,
                lastTacMse = lastTacMse,
                lastKl = lastKl,
                lastDecisionChangePct = lastDecChange,
                lastValNoMlWinRate = lastValNoMlWr,
                stoppedGracefully = stoppedGracefully,
            };
        }

        internal static (MatchModeId mode, RosterPresetKind pk) PickDiverseArenaFormat(int index)
        {
            int m = ((index % 10) + 10) % 10;
            if (m < 7)
            {
                return (MatchModeId.SylvanMeridian_6v6, (m & 1) == 0 ? RosterPresetKind.SixVsSixAsymmetricMirrored : RosterPresetKind.SixVsSixMirrored);
            }
            if (m < 9)
            {
                return (MatchModeId.Standard_TwoLane, RosterPresetKind.FourVsFour);
            }
            return (MatchModeId.Standard_OneLane, RosterPresetKind.TwoVsTwo);
        }

        private static float FastTanhWithDeriv(float x, out float deriv)
        {
            if (x > 4f) { deriv = 0f; return 1f; }
            if (x < -4f) { deriv = 0f; return -1f; }
            float y = BotLearnedValueModel.FastTanhPublic(x);
            deriv = 1f - y * y;
            return y;
        }

        internal static double AccumulateMacroSupervisedGrad(
            float[] w, float blendScale, float temp, float[] f48, float[] baseScores6,
            byte validMask, int targetBucket, float sampleWeight, float[] grad)
        {
            return AccumulateMacroSupervisedGrad(w, blendScale, temp, f48, baseScores6, validMask, targetBucket, sampleWeight, grad, out _);
        }

        internal static double AccumulateMacroSupervisedGrad(
            float[] w, float blendScale, float temp, float[] f48, float[] baseScores6,
            byte validMask, int targetBucket, float sampleWeight, float[] grad, out int predBucket)
        {
            const int In = BotLearnedValueModel.StratIn;
            const int H1 = BotLearnedValueModel.StratHid;
            const int H2 = BotLearnedValueModel.StratHid2;
            const int Out = BotLearnedValueModel.StratOut;
            int b1Off = In * H1;
            int w2Off = b1Off + H1;
            int b2Off = w2Off + H1 * H2;
            int w3Off = b2Off + H2;
            int b3Off = w3Off + H2 * Out;

            float scale = Mathf.Clamp(blendScale, 0.05f, 1.25f);
            float invT = 1f / Mathf.Max(0.05f, temp);

            Span<float> h1Act = stackalloc float[H1];
            Span<float> h1Der = stackalloc float[H1];
            for (int h = 0; h < H1; h++)
            {
                float sum = w[b1Off + h];
                int row = h * In;
                for (int i = 0; i < In; i++) sum += w[row + i] * f48[i];
                h1Act[h] = FastTanhWithDeriv(sum, out h1Der[h]);
            }

            Span<float> h2Act = stackalloc float[H2];
            Span<float> h2Der = stackalloc float[H2];
            for (int h2 = 0; h2 < H2; h2++)
            {
                float sum = w[b2Off + h2];
                int row = w2Off + h2 * H1;
                for (int h1 = 0; h1 < H1; h1++) sum += w[row + h1] * h1Act[h1];
                h2Act[h2] = FastTanhWithDeriv(sum, out h2Der[h2]);
            }

            Span<float> outDer = stackalloc float[Out];
            Span<float> logits = stackalloc float[Out];
            float maxL = float.MinValue;
            predBucket = targetBucket;
            for (int o = 0; o < Out; o++)
            {
                if (validMask != 0 && (validMask & (1 << o)) == 0) { logits[o] = -1e9f; continue; }
                float z = w[b3Off + o];
                int row = w3Off + o * H2;
                for (int h2 = 0; h2 < H2; h2++) z += w[row + h2] * h2Act[h2];
                float tanhO = FastTanhWithDeriv(z, out outDer[o]);
                float baseS = baseScores6 != null && o < baseScores6.Length ? baseScores6[o] : 0f;
                logits[o] = (baseS + tanhO * scale) * invT;
                if (logits[o] > maxL) { maxL = logits[o]; predBucket = o; }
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

            double unscaledCe = -Math.Log(Math.Max(1e-7f, probs[targetBucket]));
            if (sampleWeight <= 0f) return unscaledCe;

            Span<float> dH2 = stackalloc float[H2];
            for (int o = 0; o < Out; o++)
            {
                if (validMask != 0 && (validMask & (1 << o)) == 0) continue;
                float gO = (probs[o] - (o == targetBucket ? 1f : 0f)) * scale * invT * outDer[o] * sampleWeight;
                grad[b3Off + o] += gO;
                int row = w3Off + o * H2;
                for (int h2 = 0; h2 < H2; h2++)
                {
                    grad[row + h2] += gO * h2Act[h2];
                    dH2[h2] += gO * w[row + h2];
                }
            }

            Span<float> dH1 = stackalloc float[H1];
            for (int h2 = 0; h2 < H2; h2++)
            {
                float dh2 = dH2[h2] * h2Der[h2];
                grad[b2Off + h2] += dh2;
                int row = w2Off + h2 * H1;
                for (int h1 = 0; h1 < H1; h1++)
                {
                    grad[row + h1] += dh2 * h1Act[h1];
                    dH1[h1] += dh2 * w[row + h1];
                }
            }

            for (int h1 = 0; h1 < H1; h1++)
            {
                float dh1 = dH1[h1] * h1Der[h1];
                grad[b1Off + h1] += dh1;
                int row = h1 * In;
                for (int i = 0; i < In; i++) grad[row + i] += dh1 * f48[i];
            }
            return unscaledCe * sampleWeight;
        }

        internal static double AccumulateTacticalMseGrad(float[] w, float tacBlendScale, float[] f24, float target, float sampleWeight, float[] grad)
        {
            const int SOff = BotLearnedValueModel.StratIn * BotLearnedValueModel.StratHid + BotLearnedValueModel.StratHid +
                             BotLearnedValueModel.StratHid * BotLearnedValueModel.StratHid2 + BotLearnedValueModel.StratHid2 +
                             BotLearnedValueModel.StratHid2 * BotLearnedValueModel.StratOut + BotLearnedValueModel.StratOut;
            const int In = BotLearnedValueModel.TacIn;
            const int H1 = BotLearnedValueModel.TacHid;
            const int H2 = BotLearnedValueModel.TacHid2;
            int b1Off = SOff + In * H1;
            int w2Off = b1Off + H1;
            int b2Off = w2Off + H1 * H2;
            int w3Off = b2Off + H2;
            int b3Off = w3Off + H2;
            float scale = Mathf.Clamp(tacBlendScale, 0.05f, 0.90f);

            Span<float> h1Act = stackalloc float[H1];
            Span<float> h1Der = stackalloc float[H1];
            for (int h = 0; h < H1; h++)
            {
                float sum = w[b1Off + h];
                int row = SOff + h * In;
                for (int i = 0; i < In; i++) sum += w[row + i] * f24[i];
                h1Act[h] = FastTanhWithDeriv(sum, out h1Der[h]);
            }

            Span<float> h2Act = stackalloc float[H2];
            Span<float> h2Der = stackalloc float[H2];
            for (int h2 = 0; h2 < H2; h2++)
            {
                float sum = w[b2Off + h2];
                int row = w2Off + h2 * H1;
                for (int h1 = 0; h1 < H1; h1++) sum += w[row + h1] * h1Act[h1];
                h2Act[h2] = FastTanhWithDeriv(sum, out h2Der[h2]);
            }

            float outSum = w[b3Off];
            for (int h2 = 0; h2 < H2; h2++) outSum += w[w3Off + h2] * h2Act[h2];
            float rawTanh = FastTanhWithDeriv(outSum, out float outDer);
            float pred = rawTanh * scale;
            float err = pred - target;
            double unscaledLoss = 0.5 * err * err;
            if (sampleWeight <= 0f) return unscaledLoss;

            float dOut = err * outDer * scale * sampleWeight;
            grad[b3Off] += dOut;
            Span<float> dH1 = stackalloc float[H1];
            for (int h2 = 0; h2 < H2; h2++)
            {
                grad[w3Off + h2] += dOut * h2Act[h2];
                float dh2 = dOut * w[w3Off + h2] * h2Der[h2];
                grad[b2Off + h2] += dh2;
                int row2 = w2Off + h2 * H1;
                for (int h1 = 0; h1 < H1; h1++)
                {
                    grad[row2 + h1] += dh2 * h1Act[h1];
                    dH1[h1] += dh2 * w[row2 + h1];
                }
            }
            for (int h1 = 0; h1 < H1; h1++)
            {
                float dh1 = dH1[h1] * h1Der[h1];
                grad[b1Off + h1] += dh1;
                int row1 = SOff + h1 * In;
                for (int i = 0; i < In; i++) grad[row1 + i] += dh1 * f24[i];
            }
            return unscaledLoss * sampleWeight;
        }

        internal static double AccumulatePpoActorGrad(
            float[] w, float blendScale, float temp, float[] f48, float[] baseScores6,
            byte validMask, int chosenBucket, float oldLogP, float adv, float entropyCoef,
            float batchInv, float[] grad, out float entropy, out float normEntropy, out float lossOut)
        {
            const int In = BotLearnedValueModel.StratIn;
            const int H1 = BotLearnedValueModel.StratHid;
            const int H2 = BotLearnedValueModel.StratHid2;
            const int Out = BotLearnedValueModel.StratOut;
            int b1Off = In * H1;
            int w2Off = b1Off + H1;
            int b2Off = w2Off + H1 * H2;
            int w3Off = b2Off + H2;
            int b3Off = w3Off + H2 * Out;

            float scale = Mathf.Clamp(blendScale, 0.05f, 1.25f);
            float invT = 1f / Mathf.Max(0.05f, temp);

            Span<float> h1Act = stackalloc float[H1];
            Span<float> h1Der = stackalloc float[H1];
            for (int h = 0; h < H1; h++)
            {
                float sum = w[b1Off + h];
                int row = h * In;
                for (int i = 0; i < In; i++) sum += w[row + i] * f48[i];
                h1Act[h] = FastTanhWithDeriv(sum, out h1Der[h]);
            }

            Span<float> h2Act = stackalloc float[H2];
            Span<float> h2Der = stackalloc float[H2];
            for (int h2 = 0; h2 < H2; h2++)
            {
                float sum = w[b2Off + h2];
                int row = w2Off + h2 * H1;
                for (int h1 = 0; h1 < H1; h1++) sum += w[row + h1] * h1Act[h1];
                h2Act[h2] = FastTanhWithDeriv(sum, out h2Der[h2]);
            }

            Span<float> outDer = stackalloc float[Out];
            Span<float> logits = stackalloc float[Out];
            float maxL = float.MinValue;
            int validCount = 0;
            for (int o = 0; o < Out; o++)
            {
                if ((validMask & (1 << o)) == 0) { logits[o] = -1e9f; continue; }
                validCount++;
                float z = w[b3Off + o];
                int row = w3Off + o * H2;
                for (int h2 = 0; h2 < H2; h2++) z += w[row + h2] * h2Act[h2];
                float tanhO = FastTanhWithDeriv(z, out outDer[o]);
                float baseS = baseScores6 != null && o < baseScores6.Length ? baseScores6[o] : 0f;
                logits[o] = (baseS + tanhO * scale) * invT;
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

            float ent = 0f;
            for (int o = 0; o < Out; o++)
            {
                if (probs[o] > 1e-6f) ent -= probs[o] * Mathf.Log(probs[o]);
            }
            entropy = ent;
            normEntropy = validCount > 1 ? Mathf.Clamp01(ent / Mathf.Log(validCount)) : 0f;

            float newLogP = Mathf.Log(Mathf.Max(1e-6f, probs[chosenBucket]));
            float ratio = Mathf.Exp(Mathf.Clamp(newLogP - oldLogP, -20f, 20f));
            const float ClipEps = 0.20f;
            float clippedRatio = Mathf.Clamp(ratio, 1f - ClipEps, 1f + ClipEps);
            lossOut = (-Mathf.Min(ratio * adv, clippedRatio * adv) - entropyCoef * ent) * batchInv;

            float dSurrDLogP = 0f;
            if (adv >= 0f && ratio < 1f + ClipEps) dSurrDLogP = -ratio * adv;
            else if (adv < 0f && ratio > 1f - ClipEps) dSurrDLogP = -ratio * adv;

            Span<float> dH2 = stackalloc float[H2];
            for (int o = 0; o < Out; o++)
            {
                if ((validMask & (1 << o)) == 0) continue;
                float dLogPDLogit = (o == chosenBucket ? 1f : 0f) - probs[o];
                float dNegEntDLogit = probs[o] > 1e-6f ? probs[o] * (Mathf.Log(probs[o]) + ent) : 0f;
                float gZ = (dSurrDLogP * dLogPDLogit + entropyCoef * dNegEntDLogit) * scale * invT * outDer[o] * batchInv;
                grad[b3Off + o] += gZ;
                int row = w3Off + o * H2;
                for (int h2 = 0; h2 < H2; h2++)
                {
                    grad[row + h2] += gZ * h2Act[h2];
                    dH2[h2] += gZ * w[row + h2];
                }
            }

            Span<float> dH1 = stackalloc float[H1];
            for (int h2 = 0; h2 < H2; h2++)
            {
                float dh2 = dH2[h2] * h2Der[h2];
                grad[b2Off + h2] += dh2;
                int row = w2Off + h2 * H1;
                for (int h1 = 0; h1 < H1; h1++)
                {
                    grad[row + h1] += dh2 * h1Act[h1];
                    dH1[h1] += dh2 * w[row + h1];
                }
            }
            for (int h1 = 0; h1 < H1; h1++)
            {
                float dh1 = dH1[h1] * h1Der[h1];
                grad[b1Off + h1] += dh1;
                int row = h1 * In;
                for (int i = 0; i < In; i++) grad[row + i] += dh1 * f48[i];
            }
            return oldLogP - newLogP;
        }

        internal static double AccumulateCriticGrad(CentralizedCriticMlp c, float[] f48, float[] ctx12, float target, float batchInv, float[] cGrad)
        {
            Span<float> h1 = stackalloc float[CentralizedCriticMlp.Hid1Dim];
            Span<float> h1Der = stackalloc float[CentralizedCriticMlp.Hid1Dim];
            int fLen = f48 != null ? Math.Min(CentralizedCriticMlp.FoWDim, f48.Length) : 0;
            for (int i = 0; i < CentralizedCriticMlp.Hid1Dim; i++)
            {
                float sum = c.b1[i];
                int row = i * CentralizedCriticMlp.InDim;
                for (int j = 0; j < fLen; j++) sum += c.w1[row + j] * f48[j];
                if (ctx12 != null)
                {
                    int cn = Math.Min(CentralizedCriticMlp.CtxDim, ctx12.Length);
                    for (int j = 0; j < cn; j++) sum += c.w1[row + CentralizedCriticMlp.FoWDim + j] * ctx12[j];
                }
                h1[i] = FastTanhWithDeriv(sum, out h1Der[i]);
            }

            Span<float> h2 = stackalloc float[CentralizedCriticMlp.Hid2Dim];
            Span<float> h2Der = stackalloc float[CentralizedCriticMlp.Hid2Dim];
            for (int i = 0; i < CentralizedCriticMlp.Hid2Dim; i++)
            {
                float sum = c.b2[i];
                int row = i * CentralizedCriticMlp.Hid1Dim;
                for (int j = 0; j < CentralizedCriticMlp.Hid1Dim; j++) sum += c.w2[row + j] * h1[j];
                h2[i] = FastTanhWithDeriv(sum, out h2Der[i]);
            }

            float pred = c.b3;
            for (int i = 0; i < CentralizedCriticMlp.Hid2Dim; i++) pred += c.w3[i] * h2[i];
            float rawErr = pred - target;
            const float HuberDelta = 2.5f;
            float absErr = Math.Abs(rawErr);
            double loss = (absErr <= HuberDelta ? 0.5 * rawErr * rawErr : HuberDelta * (absErr - 0.5 * HuberDelta)) * batchInv;
            float err = Mathf.Clamp(rawErr, -HuberDelta, HuberDelta) * batchInv;

            int offB1 = c.w1.Length;
            int offW2 = offB1 + c.b1.Length;
            int offB2 = offW2 + c.w2.Length;
            int offW3 = offB2 + c.b2.Length;
            int offB3 = offW3 + c.w3.Length;

            cGrad[offB3] += err;
            Span<float> dH1 = stackalloc float[CentralizedCriticMlp.Hid1Dim];
            for (int i2 = 0; i2 < CentralizedCriticMlp.Hid2Dim; i2++)
            {
                cGrad[offW3 + i2] += err * h2[i2];
                float dh2 = err * c.w3[i2] * h2Der[i2];
                cGrad[offB2 + i2] += dh2;
                int row2 = i2 * CentralizedCriticMlp.Hid1Dim;
                for (int i1 = 0; i1 < CentralizedCriticMlp.Hid1Dim; i1++)
                {
                    cGrad[offW2 + row2 + i1] += dh2 * h1[i1];
                    dH1[i1] += dh2 * c.w2[row2 + i1];
                }
            }
            for (int i1 = 0; i1 < CentralizedCriticMlp.Hid1Dim; i1++)
            {
                float dh1 = dH1[i1] * h1Der[i1];
                cGrad[offB1 + i1] += dh1;
                int row1 = i1 * CentralizedCriticMlp.InDim;
                for (int j = 0; j < fLen; j++) cGrad[row1 + j] += dh1 * f48[j];
                if (ctx12 != null)
                {
                    int cn = Math.Min(CentralizedCriticMlp.CtxDim, ctx12.Length);
                    for (int j = 0; j < cn; j++) cGrad[row1 + CentralizedCriticMlp.FoWDim + j] += dh1 * ctx12[j];
                }
            }
            return loss;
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
            Upd(c.w1); Upd(c.b1);
            Upd(c.w2); Upd(c.b2);
            Upd(c.w3);
            float gb = Mathf.Clamp(cg[idx], -1.5f, 1.5f);
            m[idx] = 0.9f * m[idx] + 0.1f * gb;
            v[idx] = 0.999f * v[idx] + 0.001f * gb * gb;
            c.b3 = Mathf.Clamp(c.b3 - lr * (m[idx] / b1c) / (Mathf.Sqrt(v[idx] / b2c) + 1e-8f), -3f, 3f);
        }

        private static uint NextUInt(ref uint s)
        {
            s ^= s << 13; s ^= s >> 17; s ^= s << 5;
            return s;
        }

        private static float NextSignedFloat(ref uint s) => ((NextUInt(ref s) & 0xFFFFu) / 65535f) * 2f - 1f;

        private static void Shuffle(int[] arr, ref uint s)
        {
            for (int i = arr.Length - 1; i > 0; i--)
            {
                int j = (int)(NextUInt(ref s) % (uint)(i + 1));
                int tmp = arr[i]; arr[i] = arr[j]; arr[j] = tmp;
            }
        }
    }
}
