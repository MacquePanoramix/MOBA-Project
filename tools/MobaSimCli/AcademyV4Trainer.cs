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
    /// 2-layer offline CTDE centralized critic for v4 (76 -> 64 -> 32 -> 1):
    /// 64 local FoW v4 features + 12 global training-only context features (NEVER exported to runtime model).
    /// </summary>
    internal sealed class CentralizedCriticV4
    {
        public const int FoWDim = BotLearnedValueModel.V4StratIn; // 64
        public const int CtxDim = 12;
        public const int InDim = FoWDim + CtxDim; // 76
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
            uint s = (uint)(seed * 9137 + 313);
            for (int i = 0; i < w1.Length; i++) w1[i] = NextSigned(ref s) * 0.10f;
            for (int i = 0; i < w2.Length; i++) w2[i] = NextSigned(ref s) * 0.12f;
        }

        public CentralizedCriticV4 Clone()
        {
            var c = new CentralizedCriticV4();
            c.CopyFrom(this);
            return c;
        }

        public void CopyFrom(CentralizedCriticV4 src)
        {
            if (src == null) return;
            Array.Copy(src.w1, w1, w1.Length);
            Array.Copy(src.b1, b1, b1.Length);
            Array.Copy(src.w2, w2, w2.Length);
            Array.Copy(src.b2, b2, b2.Length);
            Array.Copy(src.w3, w3, w3.Length);
            b3 = src.b3;
        }

        public float Forward(float[] f64, float[] ctx12, float[] hid1, float[] hid2)
        {
            return (float)ForwardDouble(f64, ctx12, hid1, hid2);
        }

        public double ForwardDouble(float[] f64, float[] ctx12, float[] hid1 = null, float[] hid2 = null)
        {
            Span<double> h1 = stackalloc double[Hid1Dim];
            Span<double> h2 = stackalloc double[Hid2Dim];
            int fLen = f64 != null ? Math.Min(FoWDim, f64.Length) : 0;
            for (int h = 0; h < Hid1Dim; h++)
            {
                double sum = b1[h];
                int row = h * InDim;
                for (int i = 0; i < fLen; i++) sum += (double)w1[row + i] * f64[i];
                if (ctx12 != null)
                {
                    int cn = Math.Min(CtxDim, ctx12.Length);
                    for (int i = 0; i < cn; i++) sum += (double)w1[row + FoWDim + i] * ctx12[i];
                }
                double a = sum > 4.0 ? 1.0 : (sum < -4.0 ? -1.0 : Math.Tanh(sum));
                h1[h] = a;
                if (hid1 != null && h < hid1.Length) hid1[h] = (float)a;
            }
            for (int h2Idx = 0; h2Idx < Hid2Dim; h2Idx++)
            {
                double sum = b2[h2Idx];
                int row = h2Idx * Hid1Dim;
                for (int h1Idx = 0; h1Idx < Hid1Dim; h1Idx++) sum += w2[row + h1Idx] * h1[h1Idx];
                double a = sum > 4.0 ? 1.0 : (sum < -4.0 ? -1.0 : Math.Tanh(sum));
                h2[h2Idx] = a;
                if (hid2 != null && h2Idx < hid2.Length) hid2[h2Idx] = (float)a;
            }
            double outVal = b3;
            for (int h2Idx = 0; h2Idx < Hid2Dim; h2Idx++) outVal += w3[h2Idx] * h2[h2Idx];
            return outVal;
        }

        public float[] ToFlat()
        {
            var f = new float[TotalParamCount];
            int idx = 0;
            Array.Copy(w1, 0, f, idx, w1.Length); idx += w1.Length;
            Array.Copy(b1, 0, f, idx, b1.Length); idx += b1.Length;
            Array.Copy(w2, 0, f, idx, w2.Length); idx += w2.Length;
            Array.Copy(b2, 0, f, idx, b2.Length); idx += b2.Length;
            Array.Copy(w3, 0, f, idx, w3.Length); idx += w3.Length;
            f[idx] = b3;
            return f;
        }

        public void FromFlat(float[] f)
        {
            if (f == null || f.Length != TotalParamCount) return;
            int idx = 0;
            Array.Copy(f, idx, w1, 0, w1.Length); idx += w1.Length;
            Array.Copy(f, idx, b1, 0, b1.Length); idx += b1.Length;
            Array.Copy(f, idx, w2, 0, w2.Length); idx += w2.Length;
            Array.Copy(f, idx, b2, 0, b2.Length); idx += b2.Length;
            Array.Copy(f, idx, w3, 0, w3.Length); idx += w3.Length;
            b3 = f[idx];
        }

        private static float NextSigned(ref uint s)
        {
            s ^= s << 13; s ^= s >> 17; s ^= s << 5;
            return ((s & 0xFFFFu) / 65535f) * 2f - 1f;
        }
    }

    internal struct AcademyV4Options
    {
        public AcademyV4Options() { }
        public string initPolicyPath;
        public string initLearnedPath;
        public ModelLoadMode loadMode;
        public RewardConfigV4 rewardConfig;
        public int iterations;
        public int rolloutMatches;
        public int evalPairs;
        public int deepEvalEvery;
        public int deepEvalPairs;
        public int epochs;
        public int threads;
        public int rolloutArmOffset;
        public int devSeedGroup;
        public string outDir;
        public string stopRootDir;
        public float learningRate;
        public float stratBlendScale;
        public float tacBlendScale;
        public float adapterBlendScale;
        public float tempStart;
        public float tempEnd;
        public float entropyCoef;
        public bool diverseModes;
        public bool adaptiveEntropy;
        public float targetNormEntropyStart;
        public float targetNormEntropyEnd;
        public int evalEvery;
        public int checkpointEvery;
        public int stagnationPatience;
        public bool freezeTrunk = false;
        public bool freezeAdapters = false;
        public double maxHours;
    }

    internal sealed class AdapterFlatBuffer
    {
        public int heroId;
        public float[] weights = new float[AcademyV4Trainer.AdapterWeightCount];
        public float[] adamM = new float[AcademyV4Trainer.AdapterWeightCount];
        public float[] adamV = new float[AcademyV4Trainer.AdapterWeightCount];

        public AdapterFlatBuffer Clone() => new AdapterFlatBuffer
        {
            heroId = heroId,
            weights = (float[])weights.Clone(),
            adamM = (float[])adamM.Clone(),
            adamV = (float[])adamV.Clone(),
        };
    }

    internal sealed class AcademyV4CheckpointState
    {
        public int iterationCompleted;
        public string rewardVersion = string.Empty;
        public uint gameplayRulesHash;
        public double bestValWinRate;
        public double bestValGoldDiff;
        public double bestCompositeScore = -999.0;
        public int bestIter;
        public int stagnantIters;
        public float currentLr;
        public float adaptiveEntropyCoef;
        public uint rngState;
        public float[] actorSharedWeights = Array.Empty<float>();
        public float[] bestActorSharedWeights = Array.Empty<float>();
        public float[] actorAdamM = Array.Empty<float>();
        public float[] actorAdamV = Array.Empty<float>();
        public List<AdapterFlatBuffer> adapters = new List<AdapterFlatBuffer>();
        public List<AdapterFlatBuffer> bestAdapters = new List<AdapterFlatBuffer>();
        public int adamStep;
        public float[] criticWeights = Array.Empty<float>();
        public float[] bestCriticWeights = Array.Empty<float>();
        public float[] criticAdamM = Array.Empty<float>();
        public float[] criticAdamV = Array.Empty<float>();
        public List<PpoTopKEntry> topK = new List<PpoTopKEntry>();
    }

    internal struct AcademyV4TrainResult
    {
        public string bestModelPath;
        public double bestValWinRate;
        public double bestValNoMlWinRate;
        public double bestValGoldDiff;
        public double bestWilsonLow95;
        public double bestPairedPValue;
        public int bestIter;
        public int iterationsCompleted;
        public double lastEntropy;
        public double lastNormEntropy;
        public double lastTacMse;
        public double lastKl;
        public double lastMacroDecChgPct;
        public double lastTacFlipPct;
        public bool stoppedGracefully;
    }

    /// <summary>
    /// Stage 4A-R Modular Continual-Learning Trainer for v4 (shared trunk + per-hero adapters):
    /// supports exact finite-diff audited backprop, FoW zero-cheat audit, elapsed-time discounted GAE
    /// with Reward Families A/B/C/D, outcome-free counterfactual tactical learning,
    /// knowledge-preserving distillation, direct curriculum trajectory training, and resumable MAPPO.
    /// </summary>
    internal static class AcademyV4Trainer
    {
        public const int StratSOff =
            BotLearnedValueModel.V4StratIn * BotLearnedValueModel.V4StratHid + BotLearnedValueModel.V4StratHid +
            BotLearnedValueModel.V4StratHid * BotLearnedValueModel.V4StratHid2 + BotLearnedValueModel.V4StratHid2 +
            BotLearnedValueModel.V4StratHid2 * BotLearnedValueModel.StratOut + BotLearnedValueModel.StratOut; // 7574

        public const int AdapterMacroWeightCount =
            BotLearnedValueModel.V4AdapterIn * BotLearnedValueModel.V4AdapterMacroHid +
            BotLearnedValueModel.V4AdapterMacroHid +
            BotLearnedValueModel.V4AdapterMacroHid * BotLearnedValueModel.StratOut +
            BotLearnedValueModel.StratOut; // 374

        public const int AdapterTacWeightCount =
            BotLearnedValueModel.V4AdapterIn * BotLearnedValueModel.V4AdapterTacHid +
            BotLearnedValueModel.V4AdapterTacHid +
            BotLearnedValueModel.V4AdapterTacHid * BotLearnedValueModel.V4TacOut +
            BotLearnedValueModel.V4TacOut; // 373

        public const int AdapterWeightCount = AdapterMacroWeightCount + AdapterTacWeightCount; // 747

        public static bool IsStopRequested(string outDir, string stopRootDir)
        {
            return LeagueManager.IsStopRequested(outDir) ||
                   (!string.IsNullOrEmpty(stopRootDir) && LeagueManager.IsStopRequested(stopRootDir));
        }

        public static float[] PackAdapter(HeroAdapterWeights a)
        {
            var f = new float[AdapterWeightCount];
            if (a == null || !a.IsValid()) return f;
            int idx = 0;
            Array.Copy(a.macroW1, 0, f, idx, a.macroW1.Length); idx += a.macroW1.Length;
            Array.Copy(a.macroB1, 0, f, idx, a.macroB1.Length); idx += a.macroB1.Length;
            Array.Copy(a.macroW2, 0, f, idx, a.macroW2.Length); idx += a.macroW2.Length;
            Array.Copy(a.macroB2, 0, f, idx, a.macroB2.Length); idx += a.macroB2.Length;
            Array.Copy(a.tacW1, 0, f, idx, a.tacW1.Length); idx += a.tacW1.Length;
            Array.Copy(a.tacB1, 0, f, idx, a.tacB1.Length); idx += a.tacB1.Length;
            Array.Copy(a.tacW2, 0, f, idx, a.tacW2.Length); idx += a.tacW2.Length;
            Array.Copy(a.tacB2, 0, f, idx, a.tacB2.Length);
            return f;
        }

        public static void UnpackAdapter(float[] f, HeroAdapterWeights a)
        {
            if (f == null || f.Length != AdapterWeightCount || a == null || !a.IsValid()) return;
            int idx = 0;
            Array.Copy(f, idx, a.macroW1, 0, a.macroW1.Length); idx += a.macroW1.Length;
            Array.Copy(f, idx, a.macroB1, 0, a.macroB1.Length); idx += a.macroB1.Length;
            Array.Copy(f, idx, a.macroW2, 0, a.macroW2.Length); idx += a.macroW2.Length;
            Array.Copy(f, idx, a.macroB2, 0, a.macroB2.Length); idx += a.macroB2.Length;
            Array.Copy(f, idx, a.tacW1, 0, a.tacW1.Length); idx += a.tacW1.Length;
            Array.Copy(f, idx, a.tacB1, 0, a.tacB1.Length); idx += a.tacB1.Length;
            Array.Copy(f, idx, a.tacW2, 0, a.tacW2.Length); idx += a.tacW2.Length;
            Array.Copy(f, idx, a.tacB2, 0, a.tacB2.Length);
        }

        public static void ApplyToModel(
            BotLearnedValueModel model,
            float[] sharedW,
            Dictionary<int, AdapterFlatBuffer> adapters,
            RewardConfigV4 rewCfg,
            LaneTuning tuning = null)
        {
            model.schemaVersion = BotLearnedValueModel.V4SchemaVersion;
            model.FromFlatSharedWeights(sharedW);
            if (adapters != null)
            {
                foreach (var kv in adapters)
                {
                    HeroAdapterWeights haw = model.EnsureHeroAdapter(kv.Key, 101 + kv.Key * 13);
                    UnpackAdapter(kv.Value.weights, haw);
                }
            }
            if (model.compatibility == null) model.compatibility = new ModelCompatibilityMetadata();
            model.compatibility.schemaVersion = BotLearnedValueModel.V4SchemaVersion;
            model.compatibility.rewardVersion = rewCfg.RewardVersionTag;
            model.compatibility.gameplayRulesHash = AiSchemaManifest.ComputeGameplayRulesHash(tuning);
            model.compatibility.itemCatalogHash = AiSchemaManifest.ComputeItemCatalogHash();
            model.compatibility.observationDim = BotLearnedValueModel.V4StratIn;
            model.compatibility.tacticalObservationDim = BotLearnedValueModel.V4TacIn;
            model.compatibility.macroActionDim = BotLearnedValueModel.StratOut;
            model.compatibility.tacActionDim = BotLearnedValueModel.V4TacOut;
        }

        public static BotLearnedValueModel LoadOrMigrateV4Model(
            string modelPath,
            ModelLoadMode loadMode,
            in RewardConfigV4 expectedRew,
            float defaultStratScale,
            float defaultTacScale,
            float defaultAdapterScale,
            int seed = 404,
            LaneTuning tuning = null)
        {
            if (string.IsNullOrEmpty(modelPath) || !File.Exists(modelPath))
            {
                BotLearnedValueModel fresh = BotLearnedValueModel.CreateZeroInitializedV4(seed, null, tuning);
                fresh.stratBlendScale = defaultStratScale;
                fresh.tacBlendScale = defaultTacScale;
                fresh.adapterBlendScale = defaultAdapterScale;
                fresh.compatibility.rewardVersion = expectedRew.RewardVersionTag;
                return fresh;
            }

            BotLearnedValueModel raw = BotOptimizer.LoadLearnedModel(modelPath);
            if (raw == null || !raw.IsArchitectureValid())
            {
                throw new InvalidDataException($"Corrupt or invalid model file at '{modelPath}'.");
            }

            var expectedMeta = new ModelCompatibilityMetadata
            {
                schemaVersion = BotLearnedValueModel.V4SchemaVersion,
                rewardVersion = expectedRew.RewardVersionTag,
                gameplayRulesHash = AiSchemaManifest.ComputeGameplayRulesHash(tuning),
                itemCatalogHash = AiSchemaManifest.ComputeItemCatalogHash(),
                observationDim = BotLearnedValueModel.V4StratIn,
            };

            if (!BotModelMigrator.ValidateCompatibility(raw, expectedMeta, loadMode, out string reason))
            {
                throw new InvalidOperationException($"Incompatible model load ({loadMode}): {reason}");
            }

            BotLearnedValueModel v4 = raw.IsV4ArchitectureValid()
                ? raw.Clone()
                : BotModelMigrator.MigrateToV4(raw, out _, null, expectedRew.RewardVersionTag, tuning);
            for (int h = 0; h < 6; h++) v4.EnsureHeroAdapter(h, 101 + h * 13);
            if (loadMode == ModelLoadMode.WarmStartPolicyOnly || loadMode == ModelLoadMode.CompatibleMigration)
            {
                v4.compatibility.rewardVersion = expectedRew.RewardVersionTag;
                v4.compatibility.gameplayRulesHash = AiSchemaManifest.ComputeGameplayRulesHash(tuning);
                v4.compatibility.itemCatalogHash = AiSchemaManifest.ComputeItemCatalogHash();
            }
            return v4;
        }

        // =========================================================================
        // 1. V4 Forward + Exact Backprop (Trunk + Hero Adapter)
        // =========================================================================

        public static double AccumulateMacroSupervisedGradV4(
            float[] sharedW, float[] adapterW,
            float stratScale, float adapterScale, float temp,
            float[] f64, float[] baseScores6, byte validMask, int targetBucket, float sampleWeight,
            float[] sharedGrad, float[] adapterGrad, out int predBucket)
        {
            const int In = BotLearnedValueModel.V4StratIn;
            const int H1 = BotLearnedValueModel.V4StratHid;
            const int H2 = BotLearnedValueModel.V4StratHid2;
            const int Out = BotLearnedValueModel.StratOut;
            int b1Off = In * H1;
            int w2Off = b1Off + H1;
            int b2Off = w2Off + H1 * H2;
            int w3Off = b2Off + H2;
            int b3Off = w3Off + H2 * Out;

            double scaleT = Mathf.Clamp(stratScale, 0f, 1.25f);
            double scaleA = Mathf.Clamp(adapterScale, 0f, 0.75f);
            double invT = 1.0 / Math.Max(0.05, temp);
            int fLen = f64 != null ? Math.Min(In, f64.Length) : 0;

            Span<double> h1Act = stackalloc double[H1];
            Span<double> h1Der = stackalloc double[H1];
            for (int h = 0; h < H1; h++)
            {
                double sum = sharedW[b1Off + h];
                int row = h * In;
                for (int i = 0; i < fLen; i++) sum += (double)sharedW[row + i] * f64[i];
                h1Act[h] = FastTanhWithDerivDouble(sum, out h1Der[h]);
            }

            Span<double> h2Act = stackalloc double[H2];
            Span<double> h2Der = stackalloc double[H2];
            for (int h2 = 0; h2 < H2; h2++)
            {
                double sum = sharedW[b2Off + h2];
                int row = w2Off + h2 * H1;
                for (int h1 = 0; h1 < H1; h1++) sum += sharedW[row + h1] * h1Act[h1];
                h2Act[h2] = FastTanhWithDerivDouble(sum, out h2Der[h2]);
            }

            bool hasAd = adapterW != null && adapterW.Length == AdapterWeightCount && f64 != null && f64.Length >= BotLearnedValueModel.V4StratIn;
            const int AIn = BotLearnedValueModel.V4AdapterIn;
            const int AHid = BotLearnedValueModel.V4AdapterMacroHid;
            const int BaseOff = BotLearnedValueModel.StratIn; // 48
            const int Ab1 = AIn * AHid;
            const int Aw2 = Ab1 + AHid;
            const int Ab2 = Aw2 + AHid * Out;
            Span<double> aHid = stackalloc double[AHid];
            Span<double> aHidDer = stackalloc double[AHid];
            if (hasAd)
            {
                for (int ah = 0; ah < AHid; ah++)
                {
                    double sum = adapterW[Ab1 + ah];
                    int row = ah * AIn;
                    for (int i = 0; i < AIn; i++) sum += (double)adapterW[row + i] * f64[BaseOff + i];
                    aHid[ah] = FastTanhWithDerivDouble(sum, out aHidDer[ah]);
                }
            }

            Span<double> outDerT = stackalloc double[Out];
            Span<double> outDerA = stackalloc double[Out];
            Span<double> logits = stackalloc double[Out];
            double maxL = double.NegativeInfinity;
            predBucket = targetBucket;
            for (int o = 0; o < Out; o++)
            {
                if (validMask != 0 && (validMask & (1 << o)) == 0) { logits[o] = -1e9; continue; }
                double zT = sharedW[b3Off + o];
                int rowT = w3Off + o * H2;
                for (int h2 = 0; h2 < H2; h2++) zT += sharedW[rowT + h2] * h2Act[h2];
                double delta = FastTanhWithDerivDouble(zT, out outDerT[o]) * scaleT;

                if (hasAd)
                {
                    double zA = adapterW[Ab2 + o];
                    int rowA = Aw2 + o * AHid;
                    for (int ah = 0; ah < AHid; ah++) zA += adapterW[rowA + ah] * aHid[ah];
                    delta += FastTanhWithDerivDouble(zA, out outDerA[o]) * scaleA;
                }

                double baseS = baseScores6 != null && o < baseScores6.Length ? baseScores6[o] : 0.0;
                logits[o] = (baseS + delta) * invT;
                if (logits[o] > maxL) { maxL = logits[o]; predBucket = o; }
            }

            double sumExp = 0.0;
            Span<double> probs = stackalloc double[Out];
            for (int o = 0; o < Out; o++)
            {
                if (validMask != 0 && (validMask & (1 << o)) == 0) { probs[o] = 0.0; continue; }
                probs[o] = Math.Exp(logits[o] - maxL);
                sumExp += probs[o];
            }
            for (int o = 0; o < Out; o++) probs[o] /= Math.Max(1e-12, sumExp);

            double unscaledCe = -Math.Log(Math.Max(1e-12, probs[targetBucket]));
            if (sampleWeight <= 0f) return unscaledCe;

            Span<double> dH2 = stackalloc double[H2];
            Span<double> dAHid = stackalloc double[AHid];
            for (int o = 0; o < Out; o++)
            {
                if (validMask != 0 && (validMask & (1 << o)) == 0) continue;
                double gLogit = (probs[o] - (o == targetBucket ? 1.0 : 0.0)) * invT * sampleWeight;
                if (sharedGrad != null)
                {
                    double gT = gLogit * scaleT * outDerT[o];
                    sharedGrad[b3Off + o] += (float)gT;
                    int rowT = w3Off + o * H2;
                    for (int h2 = 0; h2 < H2; h2++)
                    {
                        sharedGrad[rowT + h2] += (float)(gT * h2Act[h2]);
                        dH2[h2] += gT * sharedW[rowT + h2];
                    }
                }
                if (hasAd && adapterGrad != null)
                {
                    double gA = gLogit * scaleA * outDerA[o];
                    adapterGrad[Ab2 + o] += (float)gA;
                    int rowA = Aw2 + o * AHid;
                    for (int ah = 0; ah < AHid; ah++)
                    {
                        adapterGrad[rowA + ah] += (float)(gA * aHid[ah]);
                        dAHid[ah] += gA * adapterW[rowA + ah];
                    }
                }
            }

            if (sharedGrad != null) BackpropMacroTrunk(sharedW, sharedGrad, f64, fLen, h1Act, h1Der, h2Act, h2Der, dH2, b1Off, w2Off, b2Off);
            if (hasAd && adapterGrad != null)
            {
                for (int ah = 0; ah < AHid; ah++)
                {
                    double dah = dAHid[ah] * aHidDer[ah];
                    adapterGrad[Ab1 + ah] += (float)dah;
                    int row = ah * AIn;
                    for (int i = 0; i < AIn; i++) adapterGrad[row + i] += (float)(dah * f64[BaseOff + i]);
                }
            }
            return unscaledCe * sampleWeight;
        }

        public static double AccumulatePpoActorGradV4(
            float[] sharedW, float[] adapterW,
            float stratScale, float adapterScale, float temp,
            float[] f64, float[] baseScores6, byte validMask, int chosenBucket,
            float oldLogP, float adv, float entropyCoef, float batchInv,
            float[] sharedGrad, float[] adapterGrad,
            out float entropy, out float normEntropy, out double lossOut)
        {
            const int In = BotLearnedValueModel.V4StratIn;
            const int H1 = BotLearnedValueModel.V4StratHid;
            const int H2 = BotLearnedValueModel.V4StratHid2;
            const int Out = BotLearnedValueModel.StratOut;
            int b1Off = In * H1;
            int w2Off = b1Off + H1;
            int b2Off = w2Off + H1 * H2;
            int w3Off = b2Off + H2;
            int b3Off = w3Off + H2 * Out;

            double scaleT = Mathf.Clamp(stratScale, 0f, 1.25f);
            double scaleA = Mathf.Clamp(adapterScale, 0f, 0.75f);
            double invT = 1.0 / Math.Max(0.05, temp);
            int fLen = f64 != null ? Math.Min(In, f64.Length) : 0;

            Span<double> h1Act = stackalloc double[H1];
            Span<double> h1Der = stackalloc double[H1];
            for (int h = 0; h < H1; h++)
            {
                double sum = sharedW[b1Off + h];
                int row = h * In;
                for (int i = 0; i < fLen; i++) sum += (double)sharedW[row + i] * f64[i];
                h1Act[h] = FastTanhWithDerivDouble(sum, out h1Der[h]);
            }

            Span<double> h2Act = stackalloc double[H2];
            Span<double> h2Der = stackalloc double[H2];
            for (int h2 = 0; h2 < H2; h2++)
            {
                double sum = sharedW[b2Off + h2];
                int row = w2Off + h2 * H1;
                for (int h1 = 0; h1 < H1; h1++) sum += sharedW[row + h1] * h1Act[h1];
                h2Act[h2] = FastTanhWithDerivDouble(sum, out h2Der[h2]);
            }

            bool hasAd = adapterW != null && adapterW.Length == AdapterWeightCount && f64 != null && f64.Length >= BotLearnedValueModel.V4StratIn;
            const int AIn = BotLearnedValueModel.V4AdapterIn;
            const int AHid = BotLearnedValueModel.V4AdapterMacroHid;
            const int BaseOff = BotLearnedValueModel.StratIn;
            const int Ab1 = AIn * AHid;
            const int Aw2 = Ab1 + AHid;
            const int Ab2 = Aw2 + AHid * Out;
            Span<double> aHid = stackalloc double[AHid];
            Span<double> aHidDer = stackalloc double[AHid];
            if (hasAd)
            {
                for (int ah = 0; ah < AHid; ah++)
                {
                    double sum = adapterW[Ab1 + ah];
                    int row = ah * AIn;
                    for (int i = 0; i < AIn; i++) sum += (double)adapterW[row + i] * f64[BaseOff + i];
                    aHid[ah] = FastTanhWithDerivDouble(sum, out aHidDer[ah]);
                }
            }

            Span<double> outDerT = stackalloc double[Out];
            Span<double> outDerA = stackalloc double[Out];
            Span<double> logits = stackalloc double[Out];
            double maxL = double.NegativeInfinity;
            int validCount = 0;
            for (int o = 0; o < Out; o++)
            {
                if ((validMask & (1 << o)) == 0) { logits[o] = -1e9; continue; }
                validCount++;
                double zT = sharedW[b3Off + o];
                int rowT = w3Off + o * H2;
                for (int h2 = 0; h2 < H2; h2++) zT += sharedW[rowT + h2] * h2Act[h2];
                double delta = FastTanhWithDerivDouble(zT, out outDerT[o]) * scaleT;

                if (hasAd)
                {
                    double zA = adapterW[Ab2 + o];
                    int rowA = Aw2 + o * AHid;
                    for (int ah = 0; ah < AHid; ah++) zA += adapterW[rowA + ah] * aHid[ah];
                    delta += FastTanhWithDerivDouble(zA, out outDerA[o]) * scaleA;
                }

                double baseS = baseScores6 != null && o < baseScores6.Length ? baseScores6[o] : 0.0;
                logits[o] = (baseS + delta) * invT;
                if (logits[o] > maxL) maxL = logits[o];
            }

            double sumExp = 0.0;
            Span<double> probs = stackalloc double[Out];
            for (int o = 0; o < Out; o++)
            {
                if ((validMask & (1 << o)) == 0) { probs[o] = 0.0; continue; }
                probs[o] = Math.Exp(logits[o] - maxL);
                sumExp += probs[o];
            }
            for (int o = 0; o < Out; o++) probs[o] /= Math.Max(1e-12, sumExp);

            double pChosen = Math.Max(1e-12, probs[chosenBucket]);
            double newLogP = Math.Log(pChosen);
            double logRatio = Math.Clamp(newLogP - oldLogP, -4.0, 4.0);
            double ratio = Math.Exp(logRatio);

            const double ClipEps = 0.20;
            bool clipped;
            double surr;
            if (adv >= 0f)
            {
                double rClip = Math.Min(ratio, 1.0 + ClipEps);
                clipped = ratio > 1.0 + ClipEps;
                surr = rClip * adv;
            }
            else
            {
                double rClip = Math.Max(ratio, 1.0 - ClipEps);
                clipped = ratio < 1.0 - ClipEps;
                surr = rClip * adv;
            }

            double ent = 0.0;
            Span<double> logProbs = stackalloc double[Out];
            for (int o = 0; o < Out; o++)
            {
                if ((validMask & (1 << o)) == 0 || probs[o] <= 1e-15) continue;
                logProbs[o] = Math.Log(probs[o]);
                ent -= probs[o] * logProbs[o];
            }
            entropy = (float)ent;
            normEntropy = validCount > 1 ? (float)(ent / Math.Log(validCount)) : 0f;
            lossOut = -surr - (double)entropyCoef * ent;

            double coeffRatio = clipped ? 0.0 : ratio * adv;
            Span<double> dH2 = stackalloc double[H2];
            Span<double> dAHid = stackalloc double[AHid];
            for (int o = 0; o < Out; o++)
            {
                if ((validMask & (1 << o)) == 0) continue;
                double gSurrLogit = -coeffRatio * ((o == chosenBucket ? 1.0 : 0.0) - probs[o]);
                double gEntLogit = -(double)entropyCoef * (-probs[o] * (logProbs[o] + ent));
                double gLogit = (gSurrLogit + gEntLogit) * invT * batchInv;

                if (sharedGrad != null)
                {
                    double gT = gLogit * scaleT * outDerT[o];
                    sharedGrad[b3Off + o] += (float)gT;
                    int rowT = w3Off + o * H2;
                    for (int h2 = 0; h2 < H2; h2++)
                    {
                        sharedGrad[rowT + h2] += (float)(gT * h2Act[h2]);
                        dH2[h2] += gT * sharedW[rowT + h2];
                    }
                }
                if (hasAd && adapterGrad != null)
                {
                    double gA = gLogit * scaleA * outDerA[o];
                    adapterGrad[Ab2 + o] += (float)gA;
                    int rowA = Aw2 + o * AHid;
                    for (int ah = 0; ah < AHid; ah++)
                    {
                        adapterGrad[rowA + ah] += (float)(gA * aHid[ah]);
                        dAHid[ah] += gA * adapterW[rowA + ah];
                    }
                }
            }

            if (sharedGrad != null) BackpropMacroTrunk(sharedW, sharedGrad, f64, fLen, h1Act, h1Der, h2Act, h2Der, dH2, b1Off, w2Off, b2Off);
            if (hasAd && adapterGrad != null)
            {
                for (int ah = 0; ah < AHid; ah++)
                {
                    double dah = dAHid[ah] * aHidDer[ah];
                    adapterGrad[Ab1 + ah] += (float)dah;
                    int row = ah * AIn;
                    for (int i = 0; i < AIn; i++) adapterGrad[row + i] += (float)(dah * f64[BaseOff + i]);
                }
            }
            return oldLogP - newLogP;
        }

        private static void BackpropMacroTrunk(
            float[] sharedW, float[] sharedGrad, float[] f64, int fLen,
            Span<double> h1Act, Span<double> h1Der, Span<double> h2Act, Span<double> h2Der, Span<double> dH2,
            int b1Off, int w2Off, int b2Off)
        {
            const int In = BotLearnedValueModel.V4StratIn;
            const int H1 = BotLearnedValueModel.V4StratHid;
            const int H2 = BotLearnedValueModel.V4StratHid2;

            Span<double> dH1 = stackalloc double[H1];
            for (int h2 = 0; h2 < H2; h2++)
            {
                double dh2 = dH2[h2] * h2Der[h2];
                sharedGrad[b2Off + h2] += (float)dh2;
                int row = w2Off + h2 * H1;
                for (int h1 = 0; h1 < H1; h1++)
                {
                    sharedGrad[row + h1] += (float)(dh2 * h1Act[h1]);
                    dH1[h1] += dh2 * sharedW[row + h1];
                }
            }
            for (int h1 = 0; h1 < H1; h1++)
            {
                double dh1 = dH1[h1] * h1Der[h1];
                sharedGrad[b1Off + h1] += (float)dh1;
                int row = h1 * In;
                for (int i = 0; i < fLen; i++) sharedGrad[row + i] += (float)(dh1 * f64[i]);
            }
        }

        public static double AccumulateTacticalPlanGradV4(
            float[] sharedW, float[] adapterW,
            float tacScale, float adapterScale,
            float[] f32, int chosenPlanKind, float target, float sampleWeight,
            float[] sharedGrad, float[] adapterGrad)
        {
            if (chosenPlanKind < 0 || chosenPlanKind >= BotLearnedValueModel.V4TacOut || f32 == null) return 0.0;

            const int In = BotLearnedValueModel.V4TacIn; // 32
            const int H1 = BotLearnedValueModel.V4TacHid; // 32
            const int H2 = BotLearnedValueModel.V4TacHid2; // 24
            const int Out = BotLearnedValueModel.V4TacOut; // 13
            int b1Off = StratSOff + In * H1;
            int w2Off = b1Off + H1;
            int b2Off = w2Off + H1 * H2;
            int w3Off = b2Off + H2;
            int b3Off = w3Off + H2 * Out;

            double scaleT = Mathf.Clamp(tacScale, 0f, 0.90f);
            double scaleA = Mathf.Clamp(adapterScale, 0f, 0.65f);
            int fLen = Math.Min(In, f32.Length);

            Span<double> h1Act = stackalloc double[H1];
            Span<double> h1Der = stackalloc double[H1];
            for (int h = 0; h < H1; h++)
            {
                double sum = sharedW[b1Off + h];
                int row = StratSOff + h * In;
                for (int i = 0; i < fLen; i++) sum += (double)sharedW[row + i] * f32[i];
                h1Act[h] = FastTanhWithDerivDouble(sum, out h1Der[h]);
            }

            Span<double> h2Act = stackalloc double[H2];
            Span<double> h2Der = stackalloc double[H2];
            for (int h2 = 0; h2 < H2; h2++)
            {
                double sum = sharedW[b2Off + h2];
                int row = w2Off + h2 * H1;
                for (int h1 = 0; h1 < H1; h1++) sum += sharedW[row + h1] * h1Act[h1];
                h2Act[h2] = FastTanhWithDerivDouble(sum, out h2Der[h2]);
            }

            double zT = sharedW[b3Off + chosenPlanKind];
            int rowT = w3Off + chosenPlanKind * H2;
            for (int h2 = 0; h2 < H2; h2++) zT += sharedW[rowT + h2] * h2Act[h2];
            double pred = FastTanhWithDerivDouble(zT, out double outDerT) * scaleT;

            bool hasAd = adapterW != null && adapterW.Length == AdapterWeightCount && f32.Length >= BotLearnedValueModel.V4TacIn;
            const int TacAOff = AdapterMacroWeightCount;
            const int AIn = BotLearnedValueModel.V4AdapterIn; // 16
            const int AHid = BotLearnedValueModel.V4AdapterTacHid; // 12
            const int FeatOff = 16; // [16..31]
            int ab1 = TacAOff + AIn * AHid;
            int aw2 = ab1 + AHid;
            int ab2 = aw2 + AHid * Out;
            Span<double> aHid = stackalloc double[AHid];
            Span<double> aHidDer = stackalloc double[AHid];
            double outDerA = 0.0;
            if (hasAd)
            {
                for (int ah = 0; ah < AHid; ah++)
                {
                    double sum = adapterW[ab1 + ah];
                    int row = TacAOff + ah * AIn;
                    for (int i = 0; i < AIn; i++) sum += (double)adapterW[row + i] * f32[FeatOff + i];
                    aHid[ah] = FastTanhWithDerivDouble(sum, out aHidDer[ah]);
                }
                double zA = adapterW[ab2 + chosenPlanKind];
                int rowA = aw2 + chosenPlanKind * AHid;
                for (int ah = 0; ah < AHid; ah++) zA += adapterW[rowA + ah] * aHid[ah];
                pred += FastTanhWithDerivDouble(zA, out outDerA) * scaleA;
            }

            double errD = pred - (double)target;
            double unscaledLoss = 0.5 * errD * errD;
            if (sampleWeight <= 0f) return unscaledLoss;

            if (sharedGrad != null)
            {
                double dOutT = errD * outDerT * scaleT * sampleWeight;
                sharedGrad[b3Off + chosenPlanKind] += (float)dOutT;
                Span<double> dH1 = stackalloc double[H1];
                for (int h2 = 0; h2 < H2; h2++)
                {
                    sharedGrad[rowT + h2] += (float)(dOutT * h2Act[h2]);
                    double dh2 = dOutT * sharedW[rowT + h2] * h2Der[h2];
                    sharedGrad[b2Off + h2] += (float)dh2;
                    int row2 = w2Off + h2 * H1;
                    for (int h1 = 0; h1 < H1; h1++)
                    {
                        sharedGrad[row2 + h1] += (float)(dh2 * h1Act[h1]);
                        dH1[h1] += dh2 * sharedW[row2 + h1];
                    }
                }
                for (int h1 = 0; h1 < H1; h1++)
                {
                    double dh1 = dH1[h1] * h1Der[h1];
                    sharedGrad[b1Off + h1] += (float)dh1;
                    int row1 = StratSOff + h1 * In;
                    for (int i = 0; i < fLen; i++) sharedGrad[row1 + i] += (float)(dh1 * f32[i]);
                }
            }

            if (hasAd && adapterGrad != null)
            {
                double dOutA = errD * outDerA * scaleA * sampleWeight;
                adapterGrad[ab2 + chosenPlanKind] += (float)dOutA;
                int rowA = aw2 + chosenPlanKind * AHid;
                for (int ah = 0; ah < AHid; ah++)
                {
                    adapterGrad[rowA + ah] += (float)(dOutA * aHid[ah]);
                    double dah = dOutA * adapterW[rowA + ah] * aHidDer[ah];
                    adapterGrad[ab1 + ah] += (float)dah;
                    int r1 = TacAOff + ah * AIn;
                    for (int i = 0; i < AIn; i++) adapterGrad[r1 + i] += (float)(dah * f32[FeatOff + i]);
                }
            }

            return unscaledLoss * sampleWeight;
        }

        public static double AccumulateCriticV4Grad(float[] criticW, float[] f64, float[] ctx12, float retTarget, float batchInv, float[] grad)
        {
            const int FoWDim = CentralizedCriticV4.FoWDim;
            const int CtxDim = CentralizedCriticV4.CtxDim;
            const int In = CentralizedCriticV4.InDim;
            const int H1 = CentralizedCriticV4.Hid1Dim;
            const int H2 = CentralizedCriticV4.Hid2Dim;
            int b1Off = In * H1;
            int w2Off = b1Off + H1;
            int b2Off = w2Off + H1 * H2;
            int w3Off = b2Off + H2;
            int b3Off = w3Off + H2;
            int fLen = f64 != null ? Math.Min(FoWDim, f64.Length) : 0;
            int cn = ctx12 != null ? Math.Min(CtxDim, ctx12.Length) : 0;

            Span<double> h1Act = stackalloc double[H1];
            Span<double> h1Der = stackalloc double[H1];
            for (int h = 0; h < H1; h++)
            {
                double sum = criticW[b1Off + h];
                int row = h * In;
                for (int i = 0; i < fLen; i++) sum += (double)criticW[row + i] * f64[i];
                for (int i = 0; i < cn; i++) sum += (double)criticW[row + FoWDim + i] * ctx12[i];
                h1Act[h] = FastTanhWithDerivDouble(sum, out h1Der[h]);
            }

            Span<double> h2Act = stackalloc double[H2];
            Span<double> h2Der = stackalloc double[H2];
            for (int h2 = 0; h2 < H2; h2++)
            {
                double sum = criticW[b2Off + h2];
                int row = w2Off + h2 * H1;
                for (int h1 = 0; h1 < H1; h1++) sum += criticW[row + h1] * h1Act[h1];
                h2Act[h2] = FastTanhWithDerivDouble(sum, out h2Der[h2]);
            }

            double val = criticW[b3Off];
            for (int h2 = 0; h2 < H2; h2++) val += criticW[w3Off + h2] * h2Act[h2];
            double err = val - (double)retTarget;
            double dOut = err * batchInv;
            grad[b3Off] += (float)dOut;

            Span<double> dH1 = stackalloc double[H1];
            for (int h2 = 0; h2 < H2; h2++)
            {
                grad[w3Off + h2] += (float)(dOut * h2Act[h2]);
                double dh2 = dOut * criticW[w3Off + h2] * h2Der[h2];
                grad[b2Off + h2] += (float)dh2;
                int row2 = w2Off + h2 * H1;
                for (int h1 = 0; h1 < H1; h1++)
                {
                    grad[row2 + h1] += (float)(dh2 * h1Act[h1]);
                    dH1[h1] += dh2 * criticW[row2 + h1];
                }
            }
            for (int h1 = 0; h1 < H1; h1++)
            {
                double dh1 = dH1[h1] * h1Der[h1];
                grad[b1Off + h1] += (float)dh1;
                int row1 = h1 * In;
                for (int i = 0; i < fLen; i++) grad[row1 + i] += (float)(dh1 * f64[i]);
                for (int i = 0; i < cn; i++) grad[row1 + FoWDim + i] += (float)(dh1 * ctx12[i]);
            }
            return 0.5 * err * err;
        }

        // =========================================================================
        // 2. Audits (Finite-Difference Gradients & Strict FoW-v4 Purity)
        // =========================================================================

        public static bool RunFiniteDiffSelfAuditV4(out string report)
        {
            BotLearnedValueModel m4 = BotLearnedValueModel.CreateZeroInitializedV4(733);
            uint rng = 918273u;
            float NextW() { rng ^= rng << 13; rng ^= rng >> 17; rng ^= rng << 5; return (((rng & 0xFFFFu) / 65535f) * 2f - 1f) * 0.22f; }

            // Seed well-conditioned hidden/output weights so backprop gradients are above float32 ULP floor
            for (int i = 0; i < m4.stratW1.Length; i++) m4.stratW1[i] = NextW() * 1.5f;
            for (int i = 0; i < m4.stratW2.Length; i++) m4.stratW2[i] = NextW() * 2.0f;
            for (int i = 0; i < m4.stratW3.Length; i++) m4.stratW3[i] = NextW() * 2.5f;
            for (int i = 0; i < m4.tacW1.Length; i++) m4.tacW1[i] = NextW() * 1.5f;
            for (int i = 0; i < m4.tacW2.Length; i++) m4.tacW2[i] = NextW() * 2.5f;
            for (int i = 0; i < m4.tacW3.Length; i++) m4.tacW3[i] = NextW() * 2.5f;
            HeroAdapterWeights haw = m4.EnsureHeroAdapter(0, 733);
            for (int i = 0; i < haw.macroW1.Length; i++) haw.macroW1[i] = NextW() * 1.5f;
            for (int i = 0; i < haw.macroW2.Length; i++) haw.macroW2[i] = NextW() * 2.5f;
            for (int i = 0; i < haw.tacW1.Length; i++) haw.tacW1[i] = NextW() * 1.5f;
            for (int i = 0; i < haw.tacW2.Length; i++) haw.tacW2[i] = NextW() * 2.5f;

            float[] sw = m4.ToFlatSharedWeights();
            float[] aw = PackAdapter(haw);
            var f64 = new float[BotLearnedValueModel.V4StratIn];
            for (int i = 0; i < f64.Length; i++) f64[i] = Mathf.Sin(i * 0.37f) * 0.65f;
            var base6 = new float[] { 0.4f, 0.7f, 0.2f, -0.1f, 0.5f, 0.1f };

            const float Eps = 2e-4f;
            double maxRelErr = 0.0;
            string worstTag = string.Empty;

            void CheckErr(string tag, double anal, double num)
            {
                double denom = Math.Max(1e-4, Math.Abs(anal) + Math.Abs(num));
                double rel = Math.Abs(anal - num) / denom;
                if (rel > maxRelErr) { maxRelErr = rel; worstTag = $"{tag}(a={anal:0.000000},n={num:0.000000})"; }
            }

            // A) Macro Supervised (shared + adapter)
            var sg = new float[sw.Length];
            var ag = new float[aw.Length];
            AccumulateMacroSupervisedGradV4(sw, aw, 0.72f, 0.35f, 0.35f, f64, base6, 0b111111, 2, 1f, sg, ag, out _);
            int[] sharedChecks = { 0, 63, 4100, 7285, 7568 };
            foreach (int idx in sharedChecks)
            {
                float old = sw[idx];
                float wp = old + Eps, wm = old - Eps;
                double step = (double)wp - (double)wm;
                sw[idx] = wp; double lp = AccumulateMacroSupervisedGradV4(sw, aw, 0.72f, 0.35f, 0.35f, f64, base6, 0b111111, 2, 1f, null, null, out _);
                sw[idx] = wm; double lm = AccumulateMacroSupervisedGradV4(sw, aw, 0.72f, 0.35f, 0.35f, f64, base6, 0b111111, 2, 1f, null, null, out _);
                sw[idx] = old;
                CheckErr($"MacSupShared[{idx}]", sg[idx], (lp - lm) / step);
            }
            int[] adMacChecks = { 0, 260, 368 };
            foreach (int idx in adMacChecks)
            {
                float old = aw[idx];
                float wp = old + Eps, wm = old - Eps;
                double step = (double)wp - (double)wm;
                aw[idx] = wp; double lp = AccumulateMacroSupervisedGradV4(sw, aw, 0.72f, 0.35f, 0.35f, f64, base6, 0b111111, 2, 1f, null, null, out _);
                aw[idx] = wm; double lm = AccumulateMacroSupervisedGradV4(sw, aw, 0.72f, 0.35f, 0.35f, f64, base6, 0b111111, 2, 1f, null, null, out _);
                aw[idx] = old;
                CheckErr($"MacSupAdapter[{idx}]", ag[idx], (lp - lm) / step);
            }

            // B) PPO Clipped Actor (shared + adapter, genuinely inside unclipped trust region ratio ~1.05)
            Array.Clear(sg, 0, sg.Length);
            Array.Clear(ag, 0, ag.Length);
            float baseNewLogP = -(float)AccumulatePpoActorGradV4(sw, aw, 0.72f, 0.35f, 0.45f, f64, base6, 0b111111, 1, 0f, 0.65f, 0.02f, 1f, null, null, out _, out _, out _);
            float testOldLogP = baseNewLogP - 0.05f;
            AccumulatePpoActorGradV4(sw, aw, 0.72f, 0.35f, 0.45f, f64, base6, 0b111111, 1, testOldLogP, 0.65f, 0.02f, 1f, sg, ag, out _, out _, out _);
            foreach (int idx in sharedChecks)
            {
                float old = sw[idx];
                float wp = old + Eps, wm = old - Eps;
                double step = (double)wp - (double)wm;
                sw[idx] = wp; AccumulatePpoActorGradV4(sw, aw, 0.72f, 0.35f, 0.45f, f64, base6, 0b111111, 1, testOldLogP, 0.65f, 0.02f, 1f, null, null, out _, out _, out double lp);
                sw[idx] = wm; AccumulatePpoActorGradV4(sw, aw, 0.72f, 0.35f, 0.45f, f64, base6, 0b111111, 1, testOldLogP, 0.65f, 0.02f, 1f, null, null, out _, out _, out double lm);
                sw[idx] = old;
                CheckErr($"PpoShared[{idx}]", sg[idx], (lp - lm) / step);
            }
            foreach (int idx in adMacChecks)
            {
                float old = aw[idx];
                float wp = old + Eps, wm = old - Eps;
                double step = (double)wp - (double)wm;
                aw[idx] = wp; AccumulatePpoActorGradV4(sw, aw, 0.72f, 0.35f, 0.45f, f64, base6, 0b111111, 1, testOldLogP, 0.65f, 0.02f, 1f, null, null, out _, out _, out double lp);
                aw[idx] = wm; AccumulatePpoActorGradV4(sw, aw, 0.72f, 0.35f, 0.45f, f64, base6, 0b111111, 1, testOldLogP, 0.65f, 0.02f, 1f, null, null, out _, out _, out double lm);
                aw[idx] = old;
                CheckErr($"PpoAdapter[{idx}]", ag[idx], (lp - lm) / step);
            }

            // C) Tactical 13-Plan Action-Conditioned (shared + adapter)
            var f32 = new float[BotLearnedValueModel.V4TacIn];
            for (int i = 0; i < f32.Length; i++) f32[i] = Mathf.Cos(i * 0.43f) * 0.7f;
            Array.Clear(sg, 0, sg.Length);
            Array.Clear(ag, 0, ag.Length);
            AccumulateTacticalPlanGradV4(sw, aw, 0.48f, 0.35f, f32, 3, -0.35f, 1f, sg, ag);
            int[] tacChecks = { StratSOff + 3, StratSOff + 1025, StratSOff + 1850, sw.Length - 13 + 3 };
            foreach (int idx in tacChecks)
            {
                float old = sw[idx];
                float wp = old + Eps, wm = old - Eps;
                double step = (double)wp - (double)wm;
                sw[idx] = wp; double lp = AccumulateTacticalPlanGradV4(sw, aw, 0.48f, 0.35f, f32, 3, -0.35f, 1f, null, null);
                sw[idx] = wm; double lm = AccumulateTacticalPlanGradV4(sw, aw, 0.48f, 0.35f, f32, 3, -0.35f, 1f, null, null);
                sw[idx] = old;
                CheckErr($"TacShared[{idx}]", sg[idx], (lp - lm) / step);
            }
            int[] adTacChecks = { AdapterMacroWeightCount + 2, AdapterMacroWeightCount + 200, AdapterWeightCount - 13 + 3 };
            foreach (int idx in adTacChecks)
            {
                float old = aw[idx];
                float wp = old + Eps, wm = old - Eps;
                double step = (double)wp - (double)wm;
                aw[idx] = wp; double lp = AccumulateTacticalPlanGradV4(sw, aw, 0.48f, 0.35f, f32, 3, -0.35f, 1f, null, null);
                aw[idx] = wm; double lm = AccumulateTacticalPlanGradV4(sw, aw, 0.48f, 0.35f, f32, 3, -0.35f, 1f, null, null);
                aw[idx] = old;
                CheckErr($"TacAdapter[{idx}]", ag[idx], (lp - lm) / step);
            }

            // D) Critic V4
            var critic = new CentralizedCriticV4();
            critic.InitRandom(311);
            for (int i = 0; i < critic.w3.Length; i++) critic.w3[i] = NextW();
            float[] cw = critic.ToFlat();
            var cg = new float[cw.Length];
            var ctx12 = new float[12];
            for (int i = 0; i < 12; i++) ctx12[i] = (i - 5) * 0.1f;
            AccumulateCriticV4Grad(cw, f64, ctx12, 1.4f, 1f, cg);
            int[] critChecks = { 0, 75, cw.Length - 2, cw.Length - 1 };
            foreach (int idx in critChecks)
            {
                float old = cw[idx];
                float wp = old + Eps, wm = old - Eps;
                double step = (double)wp - (double)wm;
                cw[idx] = wp; critic.FromFlat(cw); double vp = critic.ForwardDouble(f64, ctx12); double lp = 0.5 * (vp - 1.4f) * (vp - 1.4f);
                cw[idx] = wm; critic.FromFlat(cw); double vm = critic.ForwardDouble(f64, ctx12); double lm = 0.5 * (vm - 1.4f) * (vm - 1.4f);
                cw[idx] = old;
                CheckErr($"CriticV4[{idx}]", cg[idx], (lp - lm) / step);
            }

            bool ok = maxRelErr < 1e-3;
            report = $"{(ok ? "PASS" : "FAIL")}(maxRelErr={maxRelErr:0.000000} at {worstTag})";
            return ok;
        }

        public static bool RunStrictFoWPurityAuditV4(out string report)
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

            BotLearnedValueModel m4 = BotLearnedValueModel.CreateZeroInitializedV4(99, new[] { 0, 1, 2, 3, 4, 5 }, t);
            for (int o = 0; o < m4.stratB3.Length; o++) m4.stratB3[o] = 0.2f * (o - 2);
            for (int o = 0; o < m4.tacB3.Length; o++) m4.tacB3[o] = 0.1f * (o - 6);
            HeroAdapterWeights haw = m4.EnsureHeroAdapter((int)viewA.Allies[0].heroId, 99);
            for (int o = 0; o < haw.macroB2.Length; o++) haw.macroB2[o] = 0.08f;
            for (int o = 0; o < haw.tacB2.Length; o++) haw.tacB2[o] = 0.05f;

            HeroSnap sA = viewA.Allies[0];
            HeroSnap sB = viewB.Allies[0];
            BotPolicyParams bp = BotPolicyParams.CreateBakedV060();

            var f64A = new float[BotLearnedValueModel.V4StratIn];
            var f64B = new float[BotLearnedValueModel.V4StratIn];
            LaneBotV060Macro.BuildStrategicFeatures(viewA, sA, new Vector2(sA.x, sA.y), Vector2.zero, 0, 0, null, null, bp, f64A, BotRole.MidSolo, false, 0f, BotMacroGoalKind.Farm, 0f, t);
            LaneBotV060Macro.BuildStrategicFeatures(viewB, sB, new Vector2(sB.x, sB.y), Vector2.zero, 0, 0, null, null, bp, f64B, BotRole.MidSolo, false, 0f, BotMacroGoalKind.Farm, 0f, t);
            for (int i = 0; i < f64A.Length; i++)
            {
                if (Math.Abs(f64A[i] - f64B[i]) > 1e-6f) { report = $"FAIL(f64[{i}] leaked hidden state)"; return false; }
            }

            var dA = new float[6];
            var dB = new float[6];
            var hA = new float[64];
            var hB = new float[64];
            m4.EvaluateStrategicDelta(f64A, dA, hA, (int)sA.heroId);
            m4.EvaluateStrategicDelta(f64B, dB, hB, (int)sB.heroId);
            for (int o = 0; o < 6; o++)
            {
                if (Math.Abs(dA[o] - dB[o]) > 1e-6f) { report = $"FAIL(v4_macro[{o}] leaked hidden state)"; return false; }
            }

            var t32A = new float[BotLearnedValueModel.V4TacIn];
            var t32B = new float[BotLearnedValueModel.V4TacIn];
            LaneBotLookahead.BuildTacticalFeatures(sA, sA, 5f, 0f, 1f, 0f, viewA.MatchTime, t32A, false, viewA);
            LaneBotLookahead.BuildTacticalFeatures(sB, sB, 5f, 0f, 1f, 0f, viewB.MatchTime, t32B, false, viewB);
            for (int i = 0; i < t32A.Length; i++)
            {
                if (Math.Abs(t32A[i] - t32B[i]) > 1e-6f) { report = $"FAIL(t32[{i}] leaked hidden state)"; return false; }
            }

            var pdA = new float[13];
            var pdB = new float[13];
            m4.EvaluateTacticalPlanDeltas(t32A, pdA, hA, (int)sA.heroId);
            m4.EvaluateTacticalPlanDeltas(t32B, pdB, hB, (int)sB.heroId);
            for (int o = 0; o < 13; o++)
            {
                if (Math.Abs(pdA[o] - pdB[o]) > 1e-6f) { report = $"FAIL(v4_tac[{o}] leaked hidden state)"; return false; }
            }

            report = "PASS(0 leaks across f64, d6_v4+adapter, t32, planDeltas13+adapter)";
            return true;
        }

        // =========================================================================
        // 3. Trajectory Dataset Builder & Direct Sink Trainer
        // =========================================================================

        internal struct TrajectoryDatasetV4
        {
            public List<BotMacroDecisionSample> macro;
            public List<float> advantages;
            public List<float> returns;
            public List<bool> isSpecialistTeacherSample;
            public List<BotTacticalDecisionSample> tac;
            public List<float> tacTargets;
            public int matchCount;
        }

        public static TrajectoryDatasetV4 BuildDatasetFromSinksV4(
            BotTrajectorySink[] sinks,
            bool[] candIsBlueFlags,
            bool[] specialistFlags,
            RewardConfigV4 rewCfg,
            CentralizedCriticV4 critic)
        {
            var allMacro = new List<BotMacroDecisionSample>(sinks != null ? sinks.Length * 96 : 64);
            var allAdv = new List<float>(allMacro.Capacity);
            var allRet = new List<float>(allMacro.Capacity);
            var allSpec = new List<bool>(allMacro.Capacity);
            var allTac = new List<BotTacticalDecisionSample>(allMacro.Capacity / 2);
            var allTacTgt = new List<float>(allMacro.Capacity / 2);

            float[] critH1 = new float[CentralizedCriticV4.Hid1Dim];
            float[] critH2 = new float[CentralizedCriticV4.Hid2Dim];

            if (sinks == null) return default;
            for (int mi = 0; mi < sinks.Length; mi++)
            {
                BotTrajectorySink sink = sinks[mi];
                if (sink == null) continue;
                bool candIsBlue = candIsBlueFlags != null && mi < candIsBlueFlags.Length ? candIsBlueFlags[mi] : (sink.TrackedTeam == LaneTeam.Blue);
                bool isSpec = specialistFlags != null && mi < specialistFlags.Length && specialistFlags[mi];

                float outcome = (!sink.CompletedVictory || sink.WinnerTeam < 0)
                    ? 0f
                    : (((sink.WinnerTeam == 0 && candIsBlue) || (sink.WinnerTeam == 1 && !candIsBlue))
                        ? rewCfg.outcomeRewardScale
                        : -rewCfg.outcomeRewardScale);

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
                    if (T == 0) continue;
                    var vals = new float[T];
                    var rews = new float[T];
                    var advs = new float[T];
                    var rets = new float[T];
                    for (int t = 0; t < T; t++)
                    {
                        vals[t] = critic != null ? critic.Forward(traj[t].features14, traj[t].teamCtx12 ?? traj[t].teamCtx6, critH1, critH2) : 0f;
                    }
                    float termCriticVal = 0f;
                    if (sink.WasTruncated && critic != null)
                    {
                        termCriticVal = critic.Forward(traj[T - 1].features14, traj[T - 1].teamCtx12 ?? traj[T - 1].teamCtx6, critH1, critH2);
                    }
                    RewardSystemV4.ComputeMacroTrajectoryRewardsAndGae(
                        traj, sink, kv.Key, outcome, rewCfg, vals, termCriticVal, rews, advs, rets);
                    for (int t = 0; t < T; t++)
                    {
                        allMacro.Add(traj[t]);
                        allAdv.Add(advs[t]);
                        allRet.Add(rets[t]);
                        allSpec.Add(isSpec);
                    }
                }

                RewardSystemV4.ComputeTacticalCounterfactualTargets(sink, allTac, allTacTgt);
            }

            return new TrajectoryDatasetV4
            {
                macro = allMacro,
                advantages = allAdv,
                returns = allRet,
                isSpecialistTeacherSample = allSpec,
                tac = allTac,
                tacTargets = allTacTgt,
                matchCount = sinks.Length,
            };
        }

        public static void TrainOnCollectedSinksV4(
            BotLearnedValueModel model,
            CentralizedCriticV4 critic,
            BotTrajectorySink[] sinks,
            RewardConfigV4 rewCfg,
            int epochs,
            float lr,
            bool freezeTrunk,
            bool freezeAdapters,
            int seed)
        {
            if (model == null || !model.IsV4ArchitectureValid() || sinks == null || sinks.Length == 0) return;

            var candBlue = new bool[sinks.Length];
            for (int i = 0; i < sinks.Length; i++) candBlue[i] = sinks[i] != null ? sinks[i].TrackedTeam == LaneTeam.Blue : true;
            TrajectoryDatasetV4 ds = BuildDatasetFromSinksV4(sinks, candBlue, null, rewCfg, critic);
            if (ds.macro.Count == 0 && ds.tac.Count == 0) return;

            float[] sharedW = model.ToFlatSharedWeights();
            var sharedM = new float[sharedW.Length];
            var sharedV = new float[sharedW.Length];
            var adapters = BuildAdapterMap(model);
            float[] criticW = critic != null ? critic.ToFlat() : null;
            var criticM = criticW != null ? new float[criticW.Length] : null;
            var criticV = criticW != null ? new float[criticW.Length] : null;
            int step = 0;
            uint rng = (uint)(seed * 997 + 17);

            float meanAdv = 0f;
            int sampledCount = 0;
            var sampledIdx = new List<int>(ds.macro.Count);
            for (int i = 0; i < ds.macro.Count; i++)
            {
                BotMacroDecisionSample s = ds.macro[i];
                if (s.sampledByPolicy && !s.isCommittedHold && s.validBucketMask != 0 && s.features14 != null && s.features14.Length >= BotLearnedValueModel.StratIn)
                {
                    sampledIdx.Add(i);
                    meanAdv += ds.advantages[i];
                    sampledCount++;
                }
            }
            if (sampledCount > 0) meanAdv /= sampledCount;
            float varAdv = 0f;
            for (int i = 0; i < sampledIdx.Count; i++)
            {
                float d = ds.advantages[sampledIdx[i]] - meanAdv;
                varAdv += d * d;
            }
            float stdAdv = (float)Math.Sqrt(Math.Max(1e-5, varAdv / Math.Max(1, sampledCount)));

            int[] orderSampled = sampledIdx.ToArray();
            int[] orderMacroAll = new int[ds.macro.Count];
            for (int i = 0; i < orderMacroAll.Length; i++) orderMacroAll[i] = i;
            int[] orderTac = new int[ds.tac.Count];
            for (int i = 0; i < orderTac.Length; i++) orderTac[i] = i;

            const int Batch = 128;
            for (int ep = 0; ep < Math.Max(1, epochs); ep++)
            {
                if (orderSampled.Length > 0)
                {
                    Shuffle(orderSampled, ref rng);
                    for (int b0 = 0; b0 < orderSampled.Length; b0 += Batch)
                    {
                        int b1 = Math.Min(orderSampled.Length, b0 + Batch);
                        float bInv = 1f / (b1 - b0);
                        float[] sg = freezeTrunk ? null : new float[sharedW.Length];
                        Dictionary<int, float[]> ag = freezeAdapters ? null : CreateAdapterGradDict(adapters);
                        for (int k = b0; k < b1; k++)
                        {
                            int si = orderSampled[k];
                            BotMacroDecisionSample s = ds.macro[si];
                            float normA = Mathf.Clamp((ds.advantages[si] - meanAdv) / stdAdv, -3.5f, 3.5f);
                            AdapterFlatBuffer ab = adapters.TryGetValue(s.heroId, out var foundA) ? foundA : null;
                            float[] aGrad = (ag != null && ab != null && ag.TryGetValue(s.heroId, out var fg)) ? fg : null;
                            AccumulatePpoActorGradV4(sharedW, ab?.weights, model.stratBlendScale, model.adapterBlendScale, 0.35f,
                                s.features14, s.baseBucketScores6, s.validBucketMask, s.chosenBucket, s.chosenLogProb,
                                normA, 0.02f, bInv, sg, aGrad, out _, out _, out _);
                        }
                        step++;
                        if (sg != null) AdamStep(sharedW, sg, sharedM, sharedV, step, lr, 1e-4f);
                        if (ag != null) StepAdapterDict(adapters, ag, step, lr * 1.15f, 1e-4f);
                    }
                }
                else if (orderMacroAll.Length > 0)
                {
                    // On non-exploration supervised curriculum encounters, reinforce highest-advantage moves cleanly
                    Shuffle(orderMacroAll, ref rng);
                    for (int b0 = 0; b0 < orderMacroAll.Length; b0 += Batch)
                    {
                        int b1 = Math.Min(orderMacroAll.Length, b0 + Batch);
                        float bInv = 1f / (b1 - b0);
                        float[] sg = freezeTrunk ? null : new float[sharedW.Length];
                        Dictionary<int, float[]> ag = freezeAdapters ? null : CreateAdapterGradDict(adapters);
                        for (int k = b0; k < b1; k++)
                        {
                            int si = orderMacroAll[k];
                            BotMacroDecisionSample s = ds.macro[si];
                            if (s.features14 == null || s.features14.Length < BotLearnedValueModel.StratIn || s.validBucketMask == 0 || s.isCommittedHold) continue;
                            float aw = Mathf.Clamp(Mathf.Exp(Mathf.Clamp(ds.returns[si] * 0.25f, -1.2f, 1.5f)), 0.35f, 2.5f);
                            AdapterFlatBuffer ab = adapters.TryGetValue(s.heroId, out var foundA) ? foundA : null;
                            float[] aGrad = (ag != null && ab != null && ag.TryGetValue(s.heroId, out var fg)) ? fg : null;
                            AccumulateMacroSupervisedGradV4(sharedW, ab?.weights, model.stratBlendScale, model.adapterBlendScale, 0.32f,
                                s.features14, s.baseBucketScores6, s.validBucketMask, s.chosenBucket, aw * bInv, sg, aGrad, out _);
                        }
                        step++;
                        if (sg != null) AdamStep(sharedW, sg, sharedM, sharedV, step, lr, 1e-4f);
                        if (ag != null) StepAdapterDict(adapters, ag, step, lr * 1.15f, 1e-4f);
                    }
                }

                if (orderTac.Length > 0)
                {
                    Shuffle(orderTac, ref rng);
                    for (int b0 = 0; b0 < orderTac.Length; b0 += Batch)
                    {
                        int b1 = Math.Min(orderTac.Length, b0 + Batch);
                        float bInv = 1f / (b1 - b0);
                        float[] sg = freezeTrunk ? null : new float[sharedW.Length];
                        Dictionary<int, float[]> ag = freezeAdapters ? null : CreateAdapterGradDict(adapters);
                        for (int k = b0; k < b1; k++)
                        {
                            int ti = orderTac[k];
                            BotTacticalDecisionSample ts = ds.tac[ti];
                            if (ts.features12 == null || ts.features12.Length < BotLearnedValueModel.TacIn) continue;
                            AdapterFlatBuffer ab = adapters.TryGetValue(ts.heroId, out var foundA) ? foundA : null;
                            float[] aGrad = (ag != null && ab != null && ag.TryGetValue(ts.heroId, out var fg)) ? fg : null;
                            AccumulateTacticalPlanGradV4(sharedW, ab?.weights, model.tacBlendScale, model.adapterBlendScale,
                                ts.features12, ts.chosenPlanKind, ds.tacTargets[ti], bInv, sg, aGrad);
                        }
                        step++;
                        if (sg != null) AdamStep(sharedW, sg, sharedM, sharedV, step, lr * 0.9f, 1e-4f);
                        if (ag != null) StepAdapterDict(adapters, ag, step, lr * 1.05f, 1e-4f);
                    }
                }

                if (critic != null && criticW != null && orderMacroAll.Length > 0)
                {
                    Shuffle(orderMacroAll, ref rng);
                    for (int b0 = 0; b0 < orderMacroAll.Length; b0 += Batch)
                    {
                        int b1 = Math.Min(orderMacroAll.Length, b0 + Batch);
                        float bInv = 1f / (b1 - b0);
                        var cg = new float[criticW.Length];
                        for (int k = b0; k < b1; k++)
                        {
                            int ci = orderMacroAll[k];
                            AccumulateCriticV4Grad(criticW, ds.macro[ci].features14, ds.macro[ci].teamCtx12 ?? ds.macro[ci].teamCtx6, ds.returns[ci], bInv, cg);
                        }
                        AdamStep(criticW, cg, criticM, criticV, step + ep + 1, lr * 1.4f, 1e-4f);
                    }
                }
            }

            if (critic != null && criticW != null) critic.FromFlat(criticW);
            ApplyToModel(model, sharedW, adapters, rewCfg);
        }

        // =========================================================================
        // 4. Knowledge-Preserving Teacher Distillation V4
        // =========================================================================

        public static DistillResult DistillFromDemonstrationsV4(
            string initPolicyPath,
            string initModelPath,
            ModelLoadMode loadMode,
            RewardConfigV4 rewCfg,
            int matchCount,
            int epochs,
            int threads,
            int seedStart,
            string outDir,
            TrajectoryDatasetV4? extraCurriculumData = null)
        {
            Directory.CreateDirectory(outDir);
            BotPolicyParams basePolicy = !string.IsNullOrEmpty(initPolicyPath) && File.Exists(initPolicyPath)
                ? BotOptimizer.LoadPolicyParams(initPolicyPath)
                : BotPolicyParams.CreateBakedV060();

            BotLearnedValueModel model = LoadOrMigrateV4Model(
                initModelPath, loadMode, rewCfg, 0.72f, 0.48f, 0.35f, 404);

            var teachers = new[]
            {
                BotPolicyConfig.CreateSpecialistTeacher(BotSpecialistKind.LaneFarmer),
                BotPolicyConfig.CreateSpecialistTeacher(BotSpecialistKind.MacroObjective),
                BotPolicyConfig.CreateSpecialistTeacher(BotSpecialistKind.TeamfightBrawler),
                BotPolicyConfig.CreateSpecialistTeacher(BotSpecialistKind.SplitPushSiege),
                BotPolicyConfig.CreateSpecialistTeacher(BotSpecialistKind.JungleTempo),
                BotPolicyConfig.CreateSpecialistTeacher(BotSpecialistKind.DefensiveCounter),
            };
            BotPolicyConfig generalCfg = BotPolicyConfig.DefaultV060();
            generalCfg.parameters = basePolicy.Clone();

            int trainMatchCount = Math.Max(4, (int)Math.Round(matchCount * 0.80));
            int valMatchCount = Math.Max(2, matchCount - trainMatchCount);

            TrajectoryDatasetV4 BuildSplit(int count, int seedBaseOffset)
            {
                var cfgs = new List<BatchSimConfig>(count);
                var sinks = new BotTrajectorySink[count];
                var candBlue = new bool[count];
                var specFlags = new bool[count];
                for (int i = 0; i < count; i++)
                {
                    bool useSpec = (i % 5) != 4;
                    BotPolicyConfig cand = (useSpec ? teachers[i % teachers.Length] : generalCfg).Clone();
                    candBlue[i] = (i & 1) == 0;
                    specFlags[i] = useSpec;
                    var sink = new BotTrajectorySink { TrackBothTeams = false, TrackedTeam = candBlue[i] ? LaneTeam.Blue : LaneTeam.Red };
                    sinks[i] = sink;
                    cand.SetTrajectorySink(sink);

                    BotPolicyConfig opp = (i % 3) == 0 ? BotPolicyConfig.CreateStage2Baseline() : BotPolicyConfig.DefaultV060();
                    BotBrainKind oppBrain = (i % 7) == 6 ? BotBrainKind.V050 : BotBrainKind.V060;
                    (MatchModeId mode, RosterPresetKind pk) = RlPolicyTrainer.PickDiverseArenaFormat(i);
                    int s = SeedRegistry.GetRolloutSeed(900, i, seedBaseOffset);

                    cfgs.Add(new BatchSimConfig
                    {
                        label = $"distillv4_{i}_{s}",
                        seed = s,
                        matchMode = mode,
                        presetKind = pk,
                        referenceMoveSpeed = 2.40f,
                        difficulty = BotDifficulty.Advanced,
                        brainKind = candBlue[i] ? BotBrainKind.V060 : oppBrain,
                        redBrainOverride = candBlue[i] ? oppBrain : BotBrainKind.V060,
                        redDifficultyOverride = BotDifficulty.Advanced,
                        bluePolicy = candBlue[i] ? cand : opp,
                        redPolicy = candBlue[i] ? opp : cand,
                        personalityVariation = true,
                        maxMatchMinutes = 70f,
                        enableAnomalyTracking = false,
                    });
                }
                if (threads > 1) LaneMatchSimulator.RunBatchParallel(cfgs, threads);
                else LaneMatchSimulator.RunBatch(cfgs);
                return BuildDatasetFromSinksV4(sinks, candBlue, specFlags, rewCfg, null);
            }

            var sw = Stopwatch.StartNew();
            TrajectoryDatasetV4 trainDs = BuildSplit(trainMatchCount, 0);
            TrajectoryDatasetV4 valDs = BuildSplit(valMatchCount, 1);
            if (extraCurriculumData.HasValue)
            {
                TrajectoryDatasetV4 ex = extraCurriculumData.Value;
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
            Console.WriteLine($"[Distill V4] Collected Train({trainDs.macro.Count} macro, {trainDs.tac.Count} tac) + Val({valDs.macro.Count} macro, {valDs.tac.Count} tac) in {sw.Elapsed.TotalSeconds:0.0}s.");

            float[] sharedW = model.ToFlatSharedWeights();
            float[] bestSharedW = (float[])sharedW.Clone();
            var sharedM = new float[sharedW.Length];
            var sharedV = new float[sharedW.Length];
            var adapters = BuildAdapterMap(model);
            var bestAdapters = CloneAdapterMap(adapters);

            int step = 0;
            const int Batch = 256;
            const float Lr = 0.0016f;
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
                float sc = isSpec ? 0.45f : 0.85f;
                for (int o = 0; o < 6 && o < s.baseBucketScores6.Length; o++) scratchBase6[o] = s.baseBucketScores6[o] * sc;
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
                    var sg = new float[sharedW.Length];
                    var ag = CreateAdapterGradDict(adapters);

                    for (int k = bStart; k < bEnd; k++)
                    {
                        int si = idx[k];
                        BotMacroDecisionSample s = trainDs.macro[si];
                        if (s.features14 == null || s.features14.Length < BotLearnedValueModel.StratIn || s.validBucketMask == 0 || s.isCommittedHold) continue;
                        bool isSpec = trainDs.isSpecialistTeacherSample != null && si < trainDs.isSpecialistTeacherSample.Count && trainDs.isSpecialistTeacherSample[si];
                        float ret = trainDs.returns[si];
                        float aw = Mathf.Clamp(Mathf.Exp(Mathf.Clamp(ret * 0.22f, -1.5f, 1.8f)), 0.30f, 3.0f);
                        float[] bs = PrepareBase(s, isSpec);
                        AdapterFlatBuffer ab = adapters.TryGetValue(s.heroId, out var fa) ? fa : null;
                        float[] aGrad = (ab != null && ag.TryGetValue(s.heroId, out var fg)) ? fg : null;
                        double ce = AccumulateMacroSupervisedGradV4(sharedW, ab?.weights, model.stratBlendScale, model.adapterBlendScale, DistillTemp,
                            s.features14, bs, s.validBucketMask, s.chosenBucket, aw / bLen, sg, aGrad, out int predB);
                        trainCeSum += ce * bLen;
                        trainW += aw;
                        trainTotal++;
                        if (predB == s.chosenBucket) trainCorrect++;
                    }
                    step++;
                    AdamStep(sharedW, sg, sharedM, sharedV, step, Lr, 1e-4f);
                    StepAdapterDict(adapters, ag, step, Lr * 1.1f, 1e-4f);
                }

                double trainTacSum = 0.0;
                int trainTacCnt = 0;
                for (int t0 = 0; t0 < trainDs.tac.Count; t0 += Batch)
                {
                    int t1 = Math.Min(trainDs.tac.Count, t0 + Batch);
                    int tLen = t1 - t0;
                    var sg = new float[sharedW.Length];
                    var ag = CreateAdapterGradDict(adapters);
                    for (int k = t0; k < t1; k++)
                    {
                        BotTacticalDecisionSample ts = trainDs.tac[k];
                        if (ts.features12 == null || ts.features12.Length < BotLearnedValueModel.TacIn) continue;
                        AdapterFlatBuffer ab = adapters.TryGetValue(ts.heroId, out var fa) ? fa : null;
                        float[] aGrad = (ab != null && ag.TryGetValue(ts.heroId, out var fg)) ? fg : null;
                        trainTacSum += AccumulateTacticalPlanGradV4(sharedW, ab?.weights, model.tacBlendScale, model.adapterBlendScale,
                            ts.features12, ts.chosenPlanKind, trainDs.tacTargets[k], 1f / tLen, sg, aGrad);
                        trainTacCnt++;
                    }
                    step++;
                    AdamStep(sharedW, sg, sharedM, sharedV, step, Lr * 0.85f, 1e-4f);
                    StepAdapterDict(adapters, ag, step, Lr, 1e-4f);
                }

                double valCeSum = 0.0;
                int valCorrect = 0, valTotal = 0;
                for (int k = 0; k < valDs.macro.Count; k++)
                {
                    BotMacroDecisionSample s = valDs.macro[k];
                    if (s.features14 == null || s.features14.Length < BotLearnedValueModel.StratIn || s.validBucketMask == 0 || s.isCommittedHold) continue;
                    bool isSpec = valDs.isSpecialistTeacherSample != null && k < valDs.isSpecialistTeacherSample.Count && valDs.isSpecialistTeacherSample[k];
                    float[] bs = PrepareBase(s, isSpec);
                    AdapterFlatBuffer ab = adapters.TryGetValue(s.heroId, out var fa) ? fa : null;
                    double ce = AccumulateMacroSupervisedGradV4(sharedW, ab?.weights, model.stratBlendScale, model.adapterBlendScale, DistillTemp,
                        s.features14, bs, s.validBucketMask, s.chosenBucket, 0f, null, null, out int predB);
                    valCeSum += ce;
                    valTotal++;
                    if (predB == s.chosenBucket) valCorrect++;
                }

                double valTacSum = 0.0;
                int valTacCnt = 0;
                for (int k = 0; k < valDs.tac.Count; k++)
                {
                    BotTacticalDecisionSample ts = valDs.tac[k];
                    if (ts.features12 == null || ts.features12.Length < BotLearnedValueModel.TacIn) continue;
                    AdapterFlatBuffer ab = adapters.TryGetValue(ts.heroId, out var fa) ? fa : null;
                    valTacSum += AccumulateTacticalPlanGradV4(sharedW, ab?.weights, model.tacBlendScale, model.adapterBlendScale,
                        ts.features12, ts.chosenPlanKind, valDs.tacTargets[k], 0f, null, null);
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
                    bestSharedW = (float[])sharedW.Clone();
                    bestAdapters = CloneAdapterMap(adapters);
                }

                sbLog.AppendLine($"{ep},{avgTrainCe:0.0000},{avgValCe:0.0000},{trainAcc:0.00},{valAcc:0.00},{avgTrainTac:0.0000},{avgValTac:0.0000},{eSw.Elapsed.TotalSeconds:0.0}");
            }

            File.WriteAllText(Path.Combine(outDir, "distill_v4_metrics.csv"), sbLog.ToString(), new UTF8Encoding(false));
            ApplyToModel(model, bestSharedW, bestAdapters, rewCfg);
            if (model.compatibility != null)
            {
                model.compatibility.migrationHistory += $"->distillV4(ep={bestEp})";
            }
            string bestPath = Path.Combine(outDir, "best_distilled_v4_model.json");
            File.WriteAllText(bestPath, JsonSerializer.Serialize(model, BotOptimizer.JsonPretty), new UTF8Encoding(false));

            return new DistillResult
            {
                bestModelPath = bestPath,
                bestValCe = bestValCe,
                bestValAcc = bestValAcc,
                bestValTacMse = bestValTac,
                bestEpoch = bestEp,
                trainSamples = trainDs.macro.Count,
                valSamples = valDs.macro.Count,
            };
        }

        // =========================================================================
        // 5. V4 Modular MAPPO / PPO Trainer with Full Hyperparameter & Compatibility Controls
        // =========================================================================

        public static AcademyV4TrainResult RunMappoTrainingV4(AcademyV4Options opts)
        {
            Directory.CreateDirectory(opts.outDir);
            string immDir = Path.Combine(opts.outDir, "checkpoints");
            string topKDir = Path.Combine(opts.outDir, "top_k");
            Directory.CreateDirectory(immDir);
            Directory.CreateDirectory(topKDir);

            string ckptPath = Path.Combine(opts.outDir, "ppo_v4_checkpoint.json");
            string logPath = Path.Combine(opts.outDir, "ppo_v4_metrics.csv");
            string bestPath = Path.Combine(opts.outDir, "best_ppo_v4_model.json");

            BotPolicyParams basePolicy = !string.IsNullOrEmpty(opts.initPolicyPath) && File.Exists(opts.initPolicyPath)
                ? BotOptimizer.LoadPolicyParams(opts.initPolicyPath)
                : BotPolicyParams.CreateBakedV060();

            BotPolicyConfig baseNoMlCfg = BotPolicyConfig.DefaultV060();
            baseNoMlCfg.parameters = basePolicy.Clone();
            baseNoMlCfg.learnedModel = null;
            baseNoMlCfg.enableLearnedModel = false;

            float sScale = opts.stratBlendScale > 0f ? opts.stratBlendScale : 0.72f;
            float tScale = opts.tacBlendScale > 0f ? opts.tacBlendScale : 0.48f;
            float aScale = opts.adapterBlendScale > 0f ? opts.adapterBlendScale : 0.35f;
            float baseLr = opts.learningRate > 0f ? opts.learningRate : 0.00055f;
            float tempStart = opts.tempStart > 0f ? opts.tempStart : 0.55f;
            float tempEnd = opts.tempEnd > 0f ? opts.tempEnd : 0.14f;
            float baseEntCoef = opts.entropyCoef > 0f ? opts.entropyCoef : 0.018f;
            float tNormStart = opts.targetNormEntropyStart > 0f ? opts.targetNormEntropyStart : 0.65f;
            float tNormEnd = opts.targetNormEntropyEnd > 0f ? opts.targetNormEntropyEnd : 0.30f;
            int evalEvery = Math.Max(1, opts.evalEvery);
            int ckptEvery = Math.Max(1, opts.checkpointEvery);
            int patience = Math.Max(2, opts.stagnationPatience);

            RewardConfigV4 rewCfg = opts.rewardConfig;
            if (rewCfg.outcomeRewardScale <= 0f) rewCfg = RewardConfigV4.CreateFamilyC(1200f);

            BotLearnedValueModel model = LoadOrMigrateV4Model(
                opts.initLearnedPath, opts.loadMode, rewCfg, sScale, tScale, aScale, 707);
            model.stratBlendScale = sScale;
            model.tacBlendScale = tScale;
            model.adapterBlendScale = aScale;

            float[] sharedW = model.ToFlatSharedWeights();
            float[] bestSharedW = (float[])sharedW.Clone();
            var sharedM = new float[sharedW.Length];
            var sharedV = new float[sharedW.Length];
            var adapters = BuildAdapterMap(model);
            var bestAdapters = CloneAdapterMap(adapters);

            var critic = new CentralizedCriticV4();
            critic.InitRandom(311);
            var bestCritic = critic.Clone();
            float[] criticW = critic.ToFlat();
            float[] criticM = new float[criticW.Length];
            float[] criticV = new float[criticW.Length];

            int startIter = 0;
            int adamStep = 0;
            int stagnantChecks = 0;
            double bestValWr = -1.0, bestValNoMl = -1.0, bestValGold = -99999.0, bestComposite = -999.0;
            double bestWilsonLow = 0.0, bestPairedP = 1.0;
            int bestIter = 0;
            float currentLr = baseLr;
            float adaptiveEntCoef = baseEntCoef;
            uint rng = 123456789u;
            var topKList = new List<PpoTopKEntry>();

            uint rulesHash = AiSchemaManifest.ComputeGameplayRulesHash(null);
            if (File.Exists(ckptPath))
            {
                AcademyV4CheckpointState ck = JsonSerializer.Deserialize<AcademyV4CheckpointState>(File.ReadAllText(ckptPath), BotOptimizer.JsonPretty);
                if (ck != null && ck.actorSharedWeights != null && ck.actorSharedWeights.Length == sharedW.Length)
                {
                    if (opts.loadMode == ModelLoadMode.ExactResume &&
                        (!string.Equals(ck.rewardVersion, rewCfg.RewardVersionTag, StringComparison.Ordinal) ||
                         (ck.gameplayRulesHash != 0u && ck.gameplayRulesHash != rulesHash)))
                    {
                        throw new InvalidOperationException(
                            $"ExactResume rejected mismatched checkpoint (ckptRew={ck.rewardVersion}, curRew={rewCfg.RewardVersionTag}, ckptHash={ck.gameplayRulesHash}, curHash={rulesHash}).");
                    }
                    startIter = ck.iterationCompleted;
                    bestValWr = ck.bestValWinRate;
                    bestValGold = ck.bestValGoldDiff;
                    bestComposite = ck.bestCompositeScore;
                    bestIter = ck.bestIter;
                    stagnantChecks = ck.stagnantIters;
                    currentLr = ck.currentLr > 0f ? ck.currentLr : baseLr;
                    adaptiveEntCoef = ck.adaptiveEntropyCoef > 0f ? ck.adaptiveEntropyCoef : baseEntCoef;
                    rng = ck.rngState != 0u ? ck.rngState : rng;
                    sharedW = ck.actorSharedWeights;
                    bestSharedW = ck.bestActorSharedWeights != null && ck.bestActorSharedWeights.Length == sharedW.Length ? ck.bestActorSharedWeights : (float[])sharedW.Clone();
                    if (ck.actorAdamM != null && ck.actorAdamM.Length == sharedW.Length) sharedM = ck.actorAdamM;
                    if (ck.actorAdamV != null && ck.actorAdamV.Length == sharedW.Length) sharedV = ck.actorAdamV;
                    if (ck.adapters != null && ck.adapters.Count > 0)
                    {
                        adapters.Clear();
                        foreach (AdapterFlatBuffer ab in ck.adapters) if (ab != null && ab.weights.Length == AdapterWeightCount) adapters[ab.heroId] = ab.Clone();
                    }
                    if (ck.bestAdapters != null && ck.bestAdapters.Count > 0)
                    {
                        bestAdapters.Clear();
                        foreach (AdapterFlatBuffer ab in ck.bestAdapters) if (ab != null && ab.weights.Length == AdapterWeightCount) bestAdapters[ab.heroId] = ab.Clone();
                    }
                    adamStep = ck.adamStep;
                    if (ck.criticWeights != null && ck.criticWeights.Length == criticW.Length)
                    {
                        criticW = ck.criticWeights;
                        critic.FromFlat(criticW);
                    }
                    if (ck.bestCriticWeights != null && ck.bestCriticWeights.Length == criticW.Length) bestCritic.FromFlat(ck.bestCriticWeights);
                    if (ck.criticAdamM != null && ck.criticAdamM.Length == criticW.Length) criticM = ck.criticAdamM;
                    if (ck.criticAdamV != null && ck.criticAdamV.Length == criticW.Length) criticV = ck.criticAdamV;
                    if (ck.topK != null) topKList = ck.topK;
                    Console.WriteLine($"[MAPPO V4] Resumed at iter {startIter}/{opts.iterations} (rew={rewCfg.RewardVersionTag}, bestValWR={bestValWr * 100.0:0.0}%, LR={currentLr:0.00000})");
                }
            }
            else
            {
                File.WriteAllText(logPath,
                    "iter,macro_samples,sampled_samples,tac_samples,mean_adv,approx_kl,entropy,norm_entropy,ent_coef,critic_ev,tac_mse,lr,val_wr_2c,val_wr_noml,blue_wr,red_wr,wilson_low95,paired_p,macro_dec_chg,tac_flip_pct,val_gold_diff,best_val_wr,wall_sec\n",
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
            double lastMacroChg = 0.0, lastTacFlip = 0.0, lastValNoMl = 0.0;
            bool stoppedGracefully = false;
            var runSw = Stopwatch.StartNew();

            for (int iter = startIter + 1; iter <= opts.iterations; iter++)
            {
                if (IsStopRequested(opts.outDir, opts.stopRootDir) || (opts.maxHours > 0.0 && runSw.Elapsed.TotalHours >= opts.maxHours))
                {
                    stoppedGracefully = true;
                    Console.WriteLine($"[MAPPO V4] Graceful stop before iter {iter}/{opts.iterations}; checkpoint preserved.");
                    break;
                }

                var sw = Stopwatch.StartNew();
                float frac = (iter - 1f) / Math.Max(1, opts.iterations - 1);
                float temp = Mathf.Lerp(tempStart, tempEnd, frac);
                float targetNormEnt = 0.5f * (tNormStart + tNormEnd) + 0.5f * (tNormStart - tNormEnd) * Mathf.Cos(Mathf.PI * frac);

                BotLearnedValueModel iterModel = model.Clone();
                ApplyToModel(iterModel, sharedW, adapters, rewCfg);
                BotPolicyConfig rollCfg = BotPolicyConfig.DefaultV060();
                rollCfg.parameters = basePolicy.Clone();
                rollCfg.learnedModel = iterModel;
                rollCfg.enableLearnedModel = true;
                rollCfg.ppoExplorationTemp = temp;

                BotLearnedValueModel bestModelSnap = model.Clone();
                ApplyToModel(bestModelSnap, bestSharedW, bestAdapters, rewCfg);
                BotPolicyConfig bestSelfCfg = BotPolicyConfig.DefaultV060();
                bestSelfCfg.parameters = basePolicy.Clone();
                bestSelfCfg.learnedModel = bestModelSnap;
                bestSelfCfg.enableLearnedModel = true;
                bestSelfCfg.ppoExplorationTemp = 0f;

                int rCount = Math.Max(2, opts.rolloutMatches);
                var cfgs = new List<BatchSimConfig>(rCount);
                var sinks = new BotTrajectorySink[rCount];
                var candBlue = new bool[rCount];
                for (int m = 0; m < rCount; m++)
                {
                    int modOpp = m % 10;
                    (BotBrainKind oBrain, BotPolicyConfig oCfg) oppEntry;
                    if (iter > 1 && modOpp < 3) oppEntry = (BotBrainKind.V060, bestSelfCfg);
                    else if (iter > 1 && modOpp == 9 && topKList.Count > 0)
                    {
                        BotLearnedValueModel tkModel = BotOptimizer.LoadLearnedModel(topKList[(m + iter) % topKList.Count].path);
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
                    else oppEntry = pfspOpps[m % pfspOpps.Length];

                    (MatchModeId mode, RosterPresetKind pk) = opts.diverseModes
                        ? RlPolicyTrainer.PickDiverseArenaFormat(m + iter)
                        : (MatchModeId.SylvanMeridian_6v6, (m & 1) == 0 ? RosterPresetKind.SixVsSixAsymmetricMirrored : RosterPresetKind.SixVsSixMirrored);

                    candBlue[m] = (m & 1) == 0;
                    var sink = new BotTrajectorySink { TrackBothTeams = false, TrackedTeam = candBlue[m] ? LaneTeam.Blue : LaneTeam.Red };
                    sinks[m] = sink;
                    BotPolicyConfig candClone = rollCfg.Clone();
                    candClone.SetTrajectorySink(sink);

                    int rSeed = SeedRegistry.GetRolloutSeed(iter, m, opts.rolloutArmOffset);
                    cfgs.Add(new BatchSimConfig
                    {
                        label = $"v4roll_it{iter}_m{m}",
                        seed = rSeed,
                        matchMode = mode,
                        presetKind = pk,
                        referenceMoveSpeed = 2.40f,
                        difficulty = BotDifficulty.Advanced,
                        brainKind = candBlue[m] ? BotBrainKind.V060 : oppEntry.Item1,
                        redBrainOverride = candBlue[m] ? oppEntry.Item1 : BotBrainKind.V060,
                        redDifficultyOverride = BotDifficulty.Advanced,
                        bluePolicy = candBlue[m] ? candClone : oppEntry.Item2,
                        redPolicy = candBlue[m] ? oppEntry.Item2 : candClone,
                        personalityVariation = true,
                        maxMatchMinutes = 70f,
                        enableAnomalyTracking = false,
                    });
                }

                if (opts.threads > 1) LaneMatchSimulator.RunBatchParallel(cfgs, opts.threads);
                else LaneMatchSimulator.RunBatch(cfgs);

                TrajectoryDatasetV4 ds = BuildDatasetFromSinksV4(sinks, candBlue, null, rewCfg, critic);
                int nTotal = ds.macro.Count;

                // Critic EV pre-update
                double retMean = 0.0, retVar = 0.0, errVar = 0.0;
                var ch1 = new float[CentralizedCriticV4.Hid1Dim];
                var ch2 = new float[CentralizedCriticV4.Hid2Dim];
                for (int i = 0; i < nTotal; i++) retMean += ds.returns[i];
                retMean /= Math.Max(1, nTotal);
                for (int i = 0; i < nTotal; i++)
                {
                    float pv = critic.Forward(ds.macro[i].features14, ds.macro[i].teamCtx12 ?? ds.macro[i].teamCtx6, ch1, ch2);
                    double dr = ds.returns[i] - retMean;
                    double de = ds.returns[i] - pv;
                    retVar += dr * dr;
                    errVar += de * de;
                }
                double criticEv = 1.0 - (errVar / Math.Max(1e-6, retVar));

                var sampledList = new List<int>(nTotal);
                double meanAdv = 0.0, varAdv = 0.0;
                for (int i = 0; i < nTotal; i++)
                {
                    BotMacroDecisionSample s = ds.macro[i];
                    if (s.sampledByPolicy && !s.isCommittedHold && s.validBucketMask != 0 &&
                        s.features14 != null && s.features14.Length >= BotLearnedValueModel.StratIn)
                    {
                        sampledList.Add(i);
                        meanAdv += ds.advantages[i];
                    }
                }
                int nS = sampledList.Count;
                meanAdv /= Math.Max(1, nS);
                for (int i = 0; i < nS; i++)
                {
                    double d = ds.advantages[sampledList[i]] - meanAdv;
                    varAdv += d * d;
                }
                float stdAdv = (float)Math.Sqrt(Math.Max(1e-5, varAdv / Math.Max(1, nS)));

                int[] orderSampled = sampledList.ToArray();
                int[] orderAll = new int[nTotal];
                for (int i = 0; i < nTotal; i++) orderAll[i] = i;

                const int Batch = 256;
                int pWorkers = Math.Max(1, Math.Min(opts.threads, 8));
                var sGradPool = new float[pWorkers][];
                var cGradPool = new float[pWorkers][];
                for (int wi = 0; wi < pWorkers; wi++)
                {
                    sGradPool[wi] = new float[sharedW.Length];
                    cGradPool[wi] = new float[criticW.Length];
                }
                var aGradPool = new Dictionary<int, float[]>[pWorkers];
                for (int wi = 0; wi < pWorkers; wi++) aGradPool[wi] = CreateAdapterGradDict(adapters);

                for (int ep = 0; ep < Math.Max(1, opts.epochs); ep++)
                {
                    Shuffle(orderSampled, ref rng);
                    Shuffle(orderAll, ref rng);
                    double epochKlSum = 0.0, epochEntSum = 0.0, epochNormEntSum = 0.0;
                    int epochCnt = 0;

                    for (int b0 = 0; b0 < orderSampled.Length; b0 += Batch)
                    {
                        int b1 = Math.Min(orderSampled.Length, b0 + Batch);
                        float bInv = 1f / (b1 - b0);
                        for (int wi = 0; wi < pWorkers; wi++)
                        {
                            Array.Clear(sGradPool[wi], 0, sharedW.Length);
                            foreach (var kv in aGradPool[wi]) Array.Clear(kv.Value, 0, kv.Value.Length);
                        }
                        var klPool = new double[pWorkers];
                        var entPool = new double[pWorkers];
                        var normPool = new double[pWorkers];
                        var cntPool = new int[pWorkers];

                        Parallel.For(0, pWorkers, wi =>
                        {
                            float[] sg = opts.freezeTrunk ? null : sGradPool[wi];
                            Dictionary<int, float[]> ag = opts.freezeAdapters ? null : aGradPool[wi];
                            for (int k = b0 + wi; k < b1; k += pWorkers)
                            {
                                int si = orderSampled[k];
                                BotMacroDecisionSample s = ds.macro[si];
                                float normA = Mathf.Clamp((float)((ds.advantages[si] - meanAdv) / stdAdv), -3.5f, 3.5f);
                                AdapterFlatBuffer ab = adapters.TryGetValue(s.heroId, out var fa) ? fa : null;
                                float[] aG = (ag != null && ab != null && ag.TryGetValue(s.heroId, out var fg)) ? fg : null;
                                double kl = AccumulatePpoActorGradV4(sharedW, ab?.weights, sScale, aScale, temp,
                                    s.features14, s.baseBucketScores6, s.validBucketMask, s.chosenBucket, s.chosenLogProb,
                                    normA, adaptiveEntCoef, bInv, sg, aG, out float ent, out float nEnt, out _);
                                klPool[wi] += kl;
                                entPool[wi] += ent;
                                normPool[wi] += nEnt;
                                cntPool[wi]++;
                            }
                        });

                        var totalSg = opts.freezeTrunk ? null : new float[sharedW.Length];
                        var totalAg = opts.freezeAdapters ? null : CreateAdapterGradDict(adapters);
                        for (int wi = 0; wi < pWorkers; wi++)
                        {
                            epochKlSum += klPool[wi];
                            epochEntSum += entPool[wi];
                            epochNormEntSum += normPool[wi];
                            epochCnt += cntPool[wi];
                            if (totalSg != null) for (int i = 0; i < sharedW.Length; i++) totalSg[i] += sGradPool[wi][i];
                            if (totalAg != null)
                            {
                                foreach (var kv in totalAg)
                                {
                                    float[] src = aGradPool[wi][kv.Key];
                                    for (int i = 0; i < kv.Value.Length; i++) kv.Value[i] += src[i];
                                }
                            }
                        }

                        adamStep++;
                        if (totalSg != null) AdamStep(sharedW, totalSg, sharedM, sharedV, adamStep, currentLr, 1e-4f);
                        if (totalAg != null) StepAdapterDict(adapters, totalAg, adamStep, currentLr * 1.15f, 1e-4f);
                    }

                    lastKl = epochCnt > 0 ? epochKlSum / epochCnt : 0.0;
                    lastEntropy = epochCnt > 0 ? epochEntSum / epochCnt : 0.0;
                    lastNormEntropy = epochCnt > 0 ? epochNormEntSum / epochCnt : 0.0;

                    for (int c0 = 0; c0 < orderAll.Length; c0 += Batch)
                    {
                        int c1 = Math.Min(orderAll.Length, c0 + Batch);
                        float bInv = 1f / (c1 - c0);
                        for (int wi = 0; wi < pWorkers; wi++) Array.Clear(cGradPool[wi], 0, criticW.Length);
                        Parallel.For(0, pWorkers, wi =>
                        {
                            float[] cg = cGradPool[wi];
                            for (int k = c0 + wi; k < c1; k += pWorkers)
                            {
                                int si = orderAll[k];
                                AccumulateCriticV4Grad(criticW, ds.macro[si].features14, ds.macro[si].teamCtx12 ?? ds.macro[si].teamCtx6, ds.returns[si], bInv, cg);
                            }
                        });
                        var totCg = new float[criticW.Length];
                        for (int wi = 0; wi < pWorkers; wi++) for (int i = 0; i < criticW.Length; i++) totCg[i] += cGradPool[wi][i];
                        AdamStep(criticW, totCg, criticM, criticV, adamStep + ep + 1, currentLr * 1.4f, 1e-4f);
                    }
                    critic.FromFlat(criticW);
                }

                // Action-conditioned 13-plan tactical learning (strictly outcome-free!)
                double tacMseSum = 0.0;
                int tacCnt = 0;
                for (int t0 = 0; t0 < ds.tac.Count; t0 += Batch)
                {
                    int t1 = Math.Min(ds.tac.Count, t0 + Batch);
                    float bInv = 1f / (t1 - t0);
                    var sg = opts.freezeTrunk ? null : new float[sharedW.Length];
                    var ag = opts.freezeAdapters ? null : CreateAdapterGradDict(adapters);
                    for (int k = t0; k < t1; k++)
                    {
                        BotTacticalDecisionSample ts = ds.tac[k];
                        if (ts.features12 == null || ts.features12.Length < BotLearnedValueModel.TacIn) continue;
                        AdapterFlatBuffer ab = adapters.TryGetValue(ts.heroId, out var fa) ? fa : null;
                        float[] aGrad = (ag != null && ab != null && ag.TryGetValue(ts.heroId, out var fg)) ? fg : null;
                        tacMseSum += AccumulateTacticalPlanGradV4(sharedW, ab?.weights, tScale, aScale,
                            ts.features12, ts.chosenPlanKind, ds.tacTargets[k], bInv, sg, aGrad);
                        tacCnt++;
                    }
                    adamStep++;
                    if (sg != null) AdamStep(sharedW, sg, sharedM, sharedV, adamStep, currentLr * 0.9f, 1e-4f);
                    if (ag != null) StepAdapterDict(adapters, ag, adamStep, currentLr * 1.05f, 1e-4f);
                }
                lastTacMse = tacCnt > 0 ? tacMseSum / tacCnt : 0.0;

                if (opts.adaptiveEntropy && lastNormEntropy > 0.0)
                {
                    if (lastNormEntropy < targetNormEnt * 0.85) adaptiveEntCoef = Mathf.Min(0.065f, adaptiveEntCoef * 1.12f);
                    else if (lastNormEntropy > targetNormEnt * 1.15) adaptiveEntCoef = Mathf.Max(0.004f, adaptiveEntCoef * 0.92f);
                }

                bool doDeepEval = opts.deepEvalEvery > 0 && (iter % opts.deepEvalEvery) == 0;
                bool doEval = doDeepEval || iter == 1 || iter == opts.iterations || (iter % evalEvery) == 0;
                double valWr2C = double.NaN, valWrNoMl = double.NaN, bWr = double.NaN, rWr = double.NaN, wLow = double.NaN, pVal = double.NaN, valGold = 0.0;

                if (doEval && opts.evalPairs > 0 && !IsStopRequested(opts.outDir, opts.stopRootDir))
                {
                    int pCnt = doDeepEval ? Math.Max(opts.evalPairs, opts.deepEvalPairs) : opts.evalPairs;
                    BotLearnedValueModel evalModel = model.Clone();
                    ApplyToModel(evalModel, sharedW, adapters, rewCfg);
                    BotPolicyConfig evalCfg = BotPolicyConfig.DefaultV060();
                    evalCfg.parameters = basePolicy.Clone();
                    evalCfg.learnedModel = evalModel;
                    evalCfg.enableLearnedModel = true;
                    evalCfg.ppoExplorationTemp = 0f;

                    int[] devSeeds2C = SeedRegistry.BuildDevEvalSeedArray(opts.devSeedGroup * 10 + 1, pCnt);
                    int[] devSeedsNoMl = SeedRegistry.BuildDevEvalSeedArray(opts.devSeedGroup * 10 + 2, Math.Max(2, pCnt / 2));

                    PairedEvalStats st2C = PairedStatsEvaluator.RunPairedEvaluation(
                        $"V4_it{iter}_vs_Stage2C", BotBrainKind.V060, BotDifficulty.Advanced, evalCfg,
                        BotBrainKind.V060, BotDifficulty.Advanced, BotPolicyConfig.DefaultV060(),
                        devSeeds2C, opts.threads, "V060_Stage2C", maxMatchMinutes: 85f, measureFlips: true);

                    PairedEvalStats stNoMl = PairedStatsEvaluator.RunPairedEvaluation(
                        $"V4_it{iter}_vs_NoML", BotBrainKind.V060, BotDifficulty.Advanced, evalCfg,
                        BotBrainKind.V060, BotDifficulty.Advanced, baseNoMlCfg,
                        devSeedsNoMl, opts.threads, "SameBaseNoML", maxMatchMinutes: 85f, measureFlips: false);

                    valWr2C = st2C.winRate;
                    valWrNoMl = stNoMl.winRate;
                    lastValNoMl = valWrNoMl;
                    bWr = st2C.blueWinRate;
                    rWr = st2C.redWinRate;
                    wLow = st2C.wilsonLow95;
                    pVal = st2C.pairedPValue;
                    lastMacroChg = st2C.macroDecChgPct;
                    lastTacFlip = st2C.tacFlipPct;
                    valGold = st2C.avgGoldDiff;

                    double composite = 0.50 * valWr2C + 0.50 * valWrNoMl + Math.Clamp(valGold / 50000.0, -0.05, 0.05);
                    if (composite > bestComposite || iter == 1)
                    {
                        bestComposite = composite;
                        bestValWr = valWr2C;
                        bestValNoMl = valWrNoMl;
                        bestValGold = valGold;
                        bestWilsonLow = wLow;
                        bestPairedP = pVal;
                        bestIter = iter;
                        stagnantChecks = 0;
                        bestSharedW = (float[])sharedW.Clone();
                        bestAdapters = CloneAdapterMap(adapters);
                        bestCritic = critic.Clone();
                        File.WriteAllText(bestPath, JsonSerializer.Serialize(evalModel, BotOptimizer.JsonPretty), new UTF8Encoding(false));
                    }
                    else
                    {
                        stagnantChecks++;
                        if (pCnt >= 8 && stagnantChecks >= patience)
                        {
                            sharedW = (float[])bestSharedW.Clone();
                            adapters = CloneAdapterMap(bestAdapters);
                            critic.CopyFrom(bestCritic);
                            criticW = critic.ToFlat();
                            Array.Clear(sharedM, 0, sharedM.Length);
                            Array.Clear(sharedV, 0, sharedV.Length);
                            foreach (var kv in adapters) { Array.Clear(kv.Value.adamM, 0, kv.Value.adamM.Length); Array.Clear(kv.Value.adamV, 0, kv.Value.adamV.Length); }
                            Array.Clear(criticM, 0, criticM.Length);
                            Array.Clear(criticV, 0, criticV.Length);
                            adamStep = 0;
                            currentLr = Mathf.Max(0.00010f, currentLr * 0.65f);
                            if (opts.adaptiveEntropy) adaptiveEntCoef = Mathf.Min(0.055f, adaptiveEntCoef * 1.25f);
                            stagnantChecks = 0;
                            Console.WriteLine($"[MAPPO V4 Stagnation Guard] Restored iter {bestIter} (shared+adapters+critic), reset Adam, LR->{currentLr:0.00000}");
                        }
                    }

                    string tkFile = Path.Combine(topKDir, $"iter_{iter:0000}.json");
                    if (topKList.Count < 3 || composite > topKList[topKList.Count - 1].compositeScore)
                    {
                        File.WriteAllText(tkFile, JsonSerializer.Serialize(evalModel, BotOptimizer.JsonPretty), new UTF8Encoding(false));
                        topKList.Add(new PpoTopKEntry
                        {
                            iter = iter,
                            valWrVsStage2C = valWr2C,
                            valWrVsNoMl = valWrNoMl,
                            compositeScore = composite,
                            valGoldDiff = valGold,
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

                if ((iter % ckptEvery) == 0 || iter == opts.iterations)
                {
                    BotLearnedValueModel imm = model.Clone();
                    ApplyToModel(imm, sharedW, adapters, rewCfg);
                    File.WriteAllText(Path.Combine(immDir, $"iter_{iter:0000}.json"),
                        JsonSerializer.Serialize(imm, BotOptimizer.JsonPretty), new UTF8Encoding(false));
                }

                sw.Stop();
                string wr2cStr = double.IsNaN(valWr2C) ? "NA" : $"{valWr2C * 100.0:0.0}%";
                string wrNoMlStr = double.IsNaN(valWrNoMl) ? "NA" : $"{valWrNoMl * 100.0:0.0}%";
                Console.WriteLine($"MAPPO V4 ({rewCfg.RewardVersionTag}) Iter {iter}/{opts.iterations} ({sw.Elapsed.TotalSeconds:0.0}s) | Samples={nS}/{nTotal} KL={lastKl:0.0000} NormH={lastNormEntropy:0.000} EV={criticEv:0.00} TacMSE={lastTacMse:0.0000} | Val2C={wr2cStr} ValNoML={wrNoMlStr} DecChg={lastMacroChg:0.0}% TacFlip={lastTacFlip:0.0}% | Best={bestValWr * 100.0:0.0}%@{bestIter}");

                File.AppendAllText(logPath,
                    $"{iter},{nTotal},{nS},{ds.tac.Count},{meanAdv:0.000},{lastKl:0.0000},{lastEntropy:0.000},{lastNormEntropy:0.000},{adaptiveEntCoef:0.0000},{criticEv:0.0000},{lastTacMse:0.0000},{currentLr:0.00000}," +
                    $"{(double.IsNaN(valWr2C) ? "" : $"{valWr2C:0.0000}")},{(double.IsNaN(valWrNoMl) ? "" : $"{valWrNoMl:0.0000}")},{(double.IsNaN(bWr) ? "" : $"{bWr:0.0000}")},{(double.IsNaN(rWr) ? "" : $"{rWr:0.0000}")},{(double.IsNaN(wLow) ? "" : $"{wLow:0.0000}")},{(double.IsNaN(pVal) ? "" : $"{pVal:0.0000}")}," +
                    $"{lastMacroChg:0.00},{lastTacFlip:0.00},{valGold:0.0},{bestValWr:0.0000},{sw.Elapsed.TotalSeconds:0.0}\n",
                    new UTF8Encoding(false));

                var ckOut = new AcademyV4CheckpointState
                {
                    iterationCompleted = iter,
                    rewardVersion = rewCfg.RewardVersionTag,
                    gameplayRulesHash = rulesHash,
                    bestValWinRate = bestValWr,
                    bestValGoldDiff = bestValGold,
                    bestCompositeScore = bestComposite,
                    bestIter = bestIter,
                    stagnantIters = stagnantChecks,
                    currentLr = currentLr,
                    adaptiveEntropyCoef = adaptiveEntCoef,
                    rngState = rng,
                    actorSharedWeights = sharedW,
                    bestActorSharedWeights = bestSharedW,
                    actorAdamM = sharedM,
                    actorAdamV = sharedV,
                    adapters = new List<AdapterFlatBuffer>(adapters.Values),
                    bestAdapters = new List<AdapterFlatBuffer>(bestAdapters.Values),
                    adamStep = adamStep,
                    criticWeights = criticW,
                    bestCriticWeights = bestCritic.ToFlat(),
                    criticAdamM = criticM,
                    criticAdamV = criticV,
                    topK = topKList,
                };
                string ckTmp = ckptPath + ".tmp";
                File.WriteAllText(ckTmp, JsonSerializer.Serialize(ckOut, BotOptimizer.JsonPretty), new UTF8Encoding(false));
                File.Move(ckTmp, ckptPath, overwrite: true);
            }

            if (!File.Exists(bestPath))
            {
                BotLearnedValueModel fallback = model.Clone();
                ApplyToModel(fallback, sharedW, adapters, rewCfg);
                File.WriteAllText(bestPath, JsonSerializer.Serialize(fallback, BotOptimizer.JsonPretty), new UTF8Encoding(false));
            }

            return new AcademyV4TrainResult
            {
                bestModelPath = bestPath,
                bestValWinRate = bestValWr,
                bestValNoMlWinRate = bestValNoMl >= 0.0 ? bestValNoMl : lastValNoMl,
                bestValGoldDiff = bestValGold,
                bestWilsonLow95 = bestWilsonLow,
                bestPairedPValue = bestPairedP,
                bestIter = bestIter,
                iterationsCompleted = opts.iterations,
                lastEntropy = lastEntropy,
                lastNormEntropy = lastNormEntropy,
                lastTacMse = lastTacMse,
                lastKl = lastKl,
                lastMacroDecChgPct = lastMacroChg,
                lastTacFlipPct = lastTacFlip,
                stoppedGracefully = stoppedGracefully,
            };
        }

        // =========================================================================
        // 6. Helpers & AdamW Optimizer
        // =========================================================================

        private static Dictionary<int, AdapterFlatBuffer> BuildAdapterMap(BotLearnedValueModel m)
        {
            var dict = new Dictionary<int, AdapterFlatBuffer>();
            if (m != null && m.heroAdapters != null)
            {
                foreach (HeroAdapterWeights haw in m.heroAdapters)
                {
                    if (haw == null || !haw.IsValid()) continue;
                    dict[haw.heroId] = new AdapterFlatBuffer { heroId = haw.heroId, weights = PackAdapter(haw) };
                }
            }
            return dict;
        }

        private static Dictionary<int, AdapterFlatBuffer> CloneAdapterMap(Dictionary<int, AdapterFlatBuffer> src)
        {
            var copy = new Dictionary<int, AdapterFlatBuffer>(src.Count);
            foreach (var kv in src) copy[kv.Key] = kv.Value.Clone();
            return copy;
        }

        private static Dictionary<int, float[]> CreateAdapterGradDict(Dictionary<int, AdapterFlatBuffer> adapters)
        {
            var d = new Dictionary<int, float[]>(adapters.Count);
            foreach (var kv in adapters) d[kv.Key] = new float[AdapterWeightCount];
            return d;
        }

        private static void StepAdapterDict(Dictionary<int, AdapterFlatBuffer> adapters, Dictionary<int, float[]> grads, int step, float lr, float wd)
        {
            foreach (var kv in grads)
            {
                if (!adapters.TryGetValue(kv.Key, out AdapterFlatBuffer ab)) continue;
                bool any = false;
                for (int i = 0; i < kv.Value.Length; i++) if (kv.Value[i] != 0f) { any = true; break; }
                if (any) AdamStep(ab.weights, kv.Value, ab.adamM, ab.adamV, step, lr, wd);
            }
        }

        private static double FastTanhWithDerivDouble(double x, out double deriv)
        {
            if (x > 4.0) { deriv = 0.0; return 1.0; }
            if (x < -4.0) { deriv = 0.0; return -1.0; }
            double y = Math.Tanh(x);
            deriv = 1.0 - y * y;
            return y;
        }

        private static void AdamStep(float[] w, float[] g, float[] m, float[] v, int step, float lr, float weightDecay)
        {
            const float Beta1 = 0.9f, Beta2 = 0.999f, Eps = 1e-8f;
            float b1Corr = 1f - Mathf.Pow(Beta1, step);
            float b2Corr = 1f - Mathf.Pow(Beta2, step);
            float gNormSq = 0f;
            for (int i = 0; i < g.Length; i++) gNormSq += g[i] * g[i];
            float gNorm = Mathf.Sqrt(gNormSq);
            float gScale = gNorm > 2.5f ? (2.5f / gNorm) : 1f;

            for (int i = 0; i < w.Length; i++)
            {
                float grad = g[i] * gScale + weightDecay * w[i];
                m[i] = Beta1 * m[i] + (1f - Beta1) * grad;
                v[i] = Beta2 * v[i] + (1f - Beta2) * grad * grad;
                float mHat = m[i] / Mathf.Max(1e-6f, b1Corr);
                float vHat = v[i] / Mathf.Max(1e-6f, b2Corr);
                w[i] = Mathf.Clamp(w[i] - lr * mHat / (Mathf.Sqrt(vHat) + Eps), -2.5f, 2.5f);
            }
        }

        private static void Shuffle(int[] arr, ref uint rng)
        {
            for (int i = arr.Length - 1; i > 0; i--)
            {
                rng ^= rng << 13; rng ^= rng >> 17; rng ^= rng << 5;
                int j = (int)(rng % (uint)(i + 1));
                int tmp = arr[i]; arr[i] = arr[j]; arr[j] = tmp;
            }
        }
    }
}
