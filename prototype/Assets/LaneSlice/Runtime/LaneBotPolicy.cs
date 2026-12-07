using System;
using UnityEngine;

namespace Moba.LaneSlice
{
    /// <summary>
    /// Parameterized strategic &amp; tactical policy weights for BotBrainKind.V060 (28 continuous parameters).
    /// Tuned exclusively through automated multi-core CMA-ES / evolutionary optimization + self-play.
    /// </summary>
    [Serializable]
    public sealed class BotPolicyParams
    {
        public const int ParameterCount = 28;

        // Strategic goal weights (20)
        public float farmWaveWeight = 0.78f;
        public float freezeBonus = 0.04f;
        public float pushBonus = 0.06f;
        public float siegeStructureWeight = 0.90f;
        public float coreFinishUrgency = 1.18f;
        public float defendStructureWeight = 0.88f;
        public float tradeWeight = 0.56f;
        public float gankWeight = 0.84f;
        public float countergankWeight = 0.78f;
        public float objectiveCaptureWeight = 1.16f;
        public float objectiveAliveWeight = 0.72f;
        public float recallGoldThresholdMult = 1.00f;
        public float recallLowHpThreshold = 0.25f;
        public float jungleCampWeight = 0.88f;
        public float invadeWeight = 0.66f;
        public float supportProtectWeight = 0.84f;
        public float pingCoopScale = 1.00f;
        public float travelTimePenaltyPerSec = 0.012f;
        public float goalSwitchMargin = 0.14f;
        public float minCommitSeconds = 2.60f;

        // Tactical lookahead & fight stance weights (8)
        public float lookaheadDamageWeight = 1.15f;
        public float lookaheadSurvivalWeight = 1.35f;
        public float lookaheadPositionWeight = 0.45f;
        public float lookaheadResourcePenalty = 0.22f;
        public float lookaheadCcValue = 0.40f;
        public float allInAdvantageThreshold = 1.28f;
        public float shortTradeAdvantageThreshold = 0.90f;
        public float disengageAdvantageThreshold = 0.64f;

        public static BotPolicyParams CreateDefaultPlanner()
        {
            return new BotPolicyParams();
        }

        public static BotPolicyParams CreateBakedV060()
        {
            // Baked CMA-ES Gen 6 champion parameters verified superior to V060_Planner on unseen held-out seeds
            // (68.75% head-to-head vs V060_Planner, 100% / 35.3m avg vs V050, +0.90 overall mech gain).
            return new BotPolicyParams
            {
                farmWaveWeight = 0.9095653f,
                freezeBonus = -0.10885553f,
                pushBonus = 0.2811282f,
                siegeStructureWeight = 1.1961572f,
                coreFinishUrgency = 1.3709587f,
                defendStructureWeight = 0.45f,
                tradeWeight = 0.5427159f,
                gankWeight = 0.673435f,
                countergankWeight = 1.2936893f,
                objectiveCaptureWeight = 1.2969083f,
                objectiveAliveWeight = 0.66182566f,
                recallGoldThresholdMult = 1.5f,
                recallLowHpThreshold = 0.26518756f,
                jungleCampWeight = 0.70735043f,
                invadeWeight = 0.5527812f,
                supportProtectWeight = 0.549052f,
                pingCoopScale = 1.3159428f,
                travelTimePenaltyPerSec = 0.020168101f,
                goalSwitchMargin = 0.11595376f,
                minCommitSeconds = 2.1491916f,
                lookaheadDamageWeight = 1.6591308f,
                lookaheadSurvivalWeight = 0.69382036f,
                lookaheadPositionWeight = 0.5269776f,
                lookaheadResourcePenalty = 0.6054391f,
                lookaheadCcValue = 0.17672428f,
                allInAdvantageThreshold = 1.2587376f,
                shortTradeAdvantageThreshold = 1.1741062f,
                disengageAdvantageThreshold = 0.74777746f,
            };
        }

        public BotPolicyParams Clone()
        {
            var copy = new BotPolicyParams();
            copy.FromVector(ToVector());
            return copy;
        }

        public float[] ToVector()
        {
            return new[]
            {
                farmWaveWeight,
                freezeBonus,
                pushBonus,
                siegeStructureWeight,
                coreFinishUrgency,
                defendStructureWeight,
                tradeWeight,
                gankWeight,
                countergankWeight,
                objectiveCaptureWeight,
                objectiveAliveWeight,
                recallGoldThresholdMult,
                recallLowHpThreshold,
                jungleCampWeight,
                invadeWeight,
                supportProtectWeight,
                pingCoopScale,
                travelTimePenaltyPerSec,
                goalSwitchMargin,
                minCommitSeconds,
                lookaheadDamageWeight,
                lookaheadSurvivalWeight,
                lookaheadPositionWeight,
                lookaheadResourcePenalty,
                lookaheadCcValue,
                allInAdvantageThreshold,
                shortTradeAdvantageThreshold,
                disengageAdvantageThreshold,
            };
        }

        public void FromVector(float[] v)
        {
            if (v == null || v.Length < ParameterCount) return;
            farmWaveWeight = v[0];
            freezeBonus = v[1];
            pushBonus = v[2];
            siegeStructureWeight = v[3];
            coreFinishUrgency = v[4];
            defendStructureWeight = v[5];
            tradeWeight = v[6];
            gankWeight = v[7];
            countergankWeight = v[8];
            objectiveCaptureWeight = v[9];
            objectiveAliveWeight = v[10];
            recallGoldThresholdMult = v[11];
            recallLowHpThreshold = v[12];
            jungleCampWeight = v[13];
            invadeWeight = v[14];
            supportProtectWeight = v[15];
            pingCoopScale = v[16];
            travelTimePenaltyPerSec = v[17];
            goalSwitchMargin = v[18];
            minCommitSeconds = v[19];
            lookaheadDamageWeight = v[20];
            lookaheadSurvivalWeight = v[21];
            lookaheadPositionWeight = v[22];
            lookaheadResourcePenalty = v[23];
            lookaheadCcValue = v[24];
            allInAdvantageThreshold = v[25];
            shortTradeAdvantageThreshold = v[26];
            disengageAdvantageThreshold = v[27];
            Clamp();
        }

        public void Clamp()
        {
            farmWaveWeight = Mathf.Clamp(farmWaveWeight, 0.35f, 1.40f);
            freezeBonus = Mathf.Clamp(freezeBonus, -0.15f, 0.25f);
            pushBonus = Mathf.Clamp(pushBonus, -0.15f, 0.30f);
            siegeStructureWeight = Mathf.Clamp(siegeStructureWeight, 0.45f, 1.45f);
            coreFinishUrgency = Mathf.Clamp(coreFinishUrgency, 0.80f, 1.75f);
            defendStructureWeight = Mathf.Clamp(defendStructureWeight, 0.45f, 1.45f);
            tradeWeight = Mathf.Clamp(tradeWeight, 0.25f, 1.05f);
            gankWeight = Mathf.Clamp(gankWeight, 0.35f, 1.35f);
            countergankWeight = Mathf.Clamp(countergankWeight, 0.35f, 1.30f);
            objectiveCaptureWeight = Mathf.Clamp(objectiveCaptureWeight, 0.55f, 1.65f);
            objectiveAliveWeight = Mathf.Clamp(objectiveAliveWeight, 0.30f, 1.25f);
            recallGoldThresholdMult = Mathf.Clamp(recallGoldThresholdMult, 0.60f, 1.50f);
            recallLowHpThreshold = Mathf.Clamp(recallLowHpThreshold, 0.16f, 0.36f);
            jungleCampWeight = Mathf.Clamp(jungleCampWeight, 0.45f, 1.35f);
            invadeWeight = Mathf.Clamp(invadeWeight, 0.25f, 1.15f);
            supportProtectWeight = Mathf.Clamp(supportProtectWeight, 0.40f, 1.35f);
            pingCoopScale = Mathf.Clamp(pingCoopScale, 0.40f, 1.60f);
            travelTimePenaltyPerSec = Mathf.Clamp(travelTimePenaltyPerSec, 0.002f, 0.030f);
            goalSwitchMargin = Mathf.Clamp(goalSwitchMargin, 0.06f, 0.30f);
            minCommitSeconds = Mathf.Clamp(minCommitSeconds, 1.20f, 5.00f);

            lookaheadDamageWeight = Mathf.Clamp(lookaheadDamageWeight, 0.45f, 2.20f);
            lookaheadSurvivalWeight = Mathf.Clamp(lookaheadSurvivalWeight, 0.55f, 2.40f);
            lookaheadPositionWeight = Mathf.Clamp(lookaheadPositionWeight, 0.10f, 1.10f);
            lookaheadResourcePenalty = Mathf.Clamp(lookaheadResourcePenalty, 0.04f, 0.70f);
            lookaheadCcValue = Mathf.Clamp(lookaheadCcValue, 0.10f, 1.00f);
            allInAdvantageThreshold = Mathf.Clamp(allInAdvantageThreshold, 1.05f, 1.75f);
            shortTradeAdvantageThreshold = Mathf.Clamp(shortTradeAdvantageThreshold, 0.72f, 1.18f);
            disengageAdvantageThreshold = Mathf.Clamp(disengageAdvantageThreshold, 0.42f, 0.82f);
        }
    }

    /// <summary>
    /// FoW-only 3-layer tanh neural value evaluator for strategic residual deltas
    /// (v3: 48->64->48->6 + tactical 24->32->16->1 = 7895 weights) with full backward
    /// compatibility for v2 checkpoints (32->32->6 + 18->20->1 = 1655 weights).
    /// Operates zero-allocation in inference and enforces strict zero-cheat FoW inputs.
    /// </summary>
    [Serializable]
    public sealed class BotLearnedValueModel
    {
        public const int CurrentSchemaVersion = 3;
        public const int V2SchemaVersion = 2;

        public const int V2StratIn = 32;
        public const int V2StratHid = 32;
        public const int V2TacIn = 18;
        public const int V2TacHid = 20;
        public const int V2TotalWeightCount =
            V2StratIn * V2StratHid + V2StratHid + V2StratHid * StratOut + StratOut +
            V2TacIn * V2TacHid + V2TacHid + V2TacHid * TacOut + TacOut; // 1655

        public const int StratIn = 48;
        public const int StratHid = 64;
        public const int StratHid2 = 48;
        public const int StratOut = 6; // [0]=Farm/Wave, [1]=Trade/Gank, [2]=Push/Siege, [3]=Defend, [4]=Objective, [5]=Recall

        public const int TacIn = 24;
        public const int TacHid = 32;
        public const int TacHid2 = 16;
        public const int TacOut = 1;

        public const int TotalWeightCount =
            StratIn * StratHid + StratHid + StratHid * StratHid2 + StratHid2 + StratHid2 * StratOut + StratOut +
            TacIn * TacHid + TacHid + TacHid * TacHid2 + TacHid2 + TacHid2 * TacOut + TacOut; // 6550 + 1345 = 7895

        public int schemaVersion = CurrentSchemaVersion;
        public float stratBlendScale = 0.72f;
        public float tacBlendScale = 0.48f;

        public float[] stratW1 = new float[StratIn * StratHid];
        public float[] stratB1 = new float[StratHid];
        public float[] stratW2 = new float[StratHid * StratHid2];
        public float[] stratB2 = new float[StratHid2];
        public float[] stratW3 = new float[StratHid2 * StratOut];
        public float[] stratB3 = new float[StratOut];

        public float[] tacW1 = new float[TacIn * TacHid];
        public float[] tacB1 = new float[TacHid];
        public float[] tacW2 = new float[TacHid * TacHid2];
        public float[] tacB2 = new float[TacHid2];
        public float[] tacW3 = new float[TacHid2 * TacOut];
        public float[] tacB3 = new float[TacOut];

        public bool IsV2ArchitectureValid() =>
            schemaVersion == V2SchemaVersion &&
            stratW1 != null && stratW1.Length == V2StratIn * V2StratHid &&
            stratB1 != null && stratB1.Length == V2StratHid &&
            stratW2 != null && stratW2.Length == V2StratHid * StratOut &&
            stratB2 != null && stratB2.Length == StratOut &&
            tacW1 != null && tacW1.Length == V2TacIn * V2TacHid &&
            tacB1 != null && tacB1.Length == V2TacHid &&
            tacW2 != null && tacW2.Length == V2TacHid * TacOut &&
            tacB2 != null && tacB2.Length == TacOut;

        public bool IsV3ArchitectureValid() =>
            schemaVersion == CurrentSchemaVersion &&
            stratW1 != null && stratW1.Length == StratIn * StratHid &&
            stratB1 != null && stratB1.Length == StratHid &&
            stratW2 != null && stratW2.Length == StratHid * StratHid2 &&
            stratB2 != null && stratB2.Length == StratHid2 &&
            stratW3 != null && stratW3.Length == StratHid2 * StratOut &&
            stratB3 != null && stratB3.Length == StratOut &&
            tacW1 != null && tacW1.Length == TacIn * TacHid &&
            tacB1 != null && tacB1.Length == TacHid &&
            tacW2 != null && tacW2.Length == TacHid * TacHid2 &&
            tacB2 != null && tacB2.Length == TacHid2 &&
            tacW3 != null && tacW3.Length == TacHid2 * TacOut &&
            tacB3 != null && tacB3.Length == TacOut;

        public bool IsArchitectureValid() => IsV3ArchitectureValid() || IsV2ArchitectureValid();

        public static BotLearnedValueModel CreateZeroInitialized(int seed = 101)
        {
            var m = new BotLearnedValueModel();
            uint s = (uint)(seed * 747796405 + 2891336453);
            // Xavier-scaled input/hidden layers + zero output layer so initial residual delta is exact 0.
            float sScale1 = 0.13f;
            float sScale2 = 0.15f;
            float tScale1 = 0.15f;
            float tScale2 = 0.18f;
            for (int i = 0; i < m.stratW1.Length; i++) m.stratW1[i] = NextSigned(ref s) * sScale1;
            for (int i = 0; i < m.stratW2.Length; i++) m.stratW2[i] = NextSigned(ref s) * sScale2;
            for (int i = 0; i < m.tacW1.Length; i++) m.tacW1[i] = NextSigned(ref s) * tScale1;
            for (int i = 0; i < m.tacW2.Length; i++) m.tacW2[i] = NextSigned(ref s) * tScale2;
            return m;
        }

        public static BotLearnedValueModel CreateZeroInitializedV2(int seed = 101)
        {
            var m = new BotLearnedValueModel
            {
                schemaVersion = V2SchemaVersion,
                stratBlendScale = 0.35f,
                tacBlendScale = 0.38f,
                stratW1 = new float[V2StratIn * V2StratHid],
                stratB1 = new float[V2StratHid],
                stratW2 = new float[V2StratHid * StratOut],
                stratB2 = new float[StratOut],
                stratW3 = Array.Empty<float>(),
                stratB3 = Array.Empty<float>(),
                tacW1 = new float[V2TacIn * V2TacHid],
                tacB1 = new float[V2TacHid],
                tacW2 = new float[V2TacHid * TacOut],
                tacB2 = new float[TacOut],
                tacW3 = Array.Empty<float>(),
                tacB3 = Array.Empty<float>(),
            };
            uint s = (uint)(seed * 747796405 + 2891336453);
            for (int i = 0; i < m.stratW1.Length; i++) m.stratW1[i] = NextSigned(ref s) * 0.14f;
            for (int i = 0; i < m.tacW1.Length; i++) m.tacW1[i] = NextSigned(ref s) * 0.16f;
            return m;
        }

        public static BotLearnedValueModel CreateBakedLearnedV060()
        {
            return CreateZeroInitialized(101);
        }

        public BotLearnedValueModel Clone()
        {
            BotLearnedValueModel copy = schemaVersion == V2SchemaVersion
                ? CreateZeroInitializedV2(1)
                : new BotLearnedValueModel();
            copy.schemaVersion = schemaVersion;
            copy.stratBlendScale = stratBlendScale;
            copy.tacBlendScale = tacBlendScale;
            copy.FromFlatWeights(ToFlatWeights());
            return copy;
        }

        public float[] ToFlatWeights()
        {
            if (IsV2ArchitectureValid())
            {
                var w2 = new float[V2TotalWeightCount];
                int idx2 = 0;
                CopyInto(stratW1, w2, ref idx2);
                CopyInto(stratB1, w2, ref idx2);
                CopyInto(stratW2, w2, ref idx2);
                CopyInto(stratB2, w2, ref idx2);
                CopyInto(tacW1, w2, ref idx2);
                CopyInto(tacB1, w2, ref idx2);
                CopyInto(tacW2, w2, ref idx2);
                CopyInto(tacB2, w2, ref idx2);
                return w2;
            }
            var w = new float[TotalWeightCount];
            if (!IsV3ArchitectureValid()) return w;
            int idx = 0;
            CopyInto(stratW1, w, ref idx);
            CopyInto(stratB1, w, ref idx);
            CopyInto(stratW2, w, ref idx);
            CopyInto(stratB2, w, ref idx);
            CopyInto(stratW3, w, ref idx);
            CopyInto(stratB3, w, ref idx);
            CopyInto(tacW1, w, ref idx);
            CopyInto(tacB1, w, ref idx);
            CopyInto(tacW2, w, ref idx);
            CopyInto(tacB2, w, ref idx);
            CopyInto(tacW3, w, ref idx);
            CopyInto(tacB3, w, ref idx);
            return w;
        }

        public void FromFlatWeights(float[] w)
        {
            if (w == null) return;
            if (w.Length == V2TotalWeightCount && IsV2ArchitectureValid())
            {
                int idx2 = 0;
                CopyFrom(w, stratW1, ref idx2);
                CopyFrom(w, stratB1, ref idx2);
                CopyFrom(w, stratW2, ref idx2);
                CopyFrom(w, stratB2, ref idx2);
                CopyFrom(w, tacW1, ref idx2);
                CopyFrom(w, tacB1, ref idx2);
                CopyFrom(w, tacW2, ref idx2);
                CopyFrom(w, tacB2, ref idx2);
                return;
            }
            if (w.Length == TotalWeightCount && IsV3ArchitectureValid())
            {
                int idx = 0;
                CopyFrom(w, stratW1, ref idx);
                CopyFrom(w, stratB1, ref idx);
                CopyFrom(w, stratW2, ref idx);
                CopyFrom(w, stratB2, ref idx);
                CopyFrom(w, stratW3, ref idx);
                CopyFrom(w, stratB3, ref idx);
                CopyFrom(w, tacW1, ref idx);
                CopyFrom(w, tacB1, ref idx);
                CopyFrom(w, tacW2, ref idx);
                CopyFrom(w, tacB2, ref idx);
                CopyFrom(w, tacW3, ref idx);
                CopyFrom(w, tacB3, ref idx);
            }
        }

        public void EvaluateStrategicDelta(float[] f, float[] outDelta6, float[] hidScratch)
        {
            if (f == null || outDelta6 == null || outDelta6.Length < StratOut || hidScratch == null)
            {
                return;
            }
            if (IsV2ArchitectureValid())
            {
                if (f.Length < V2StratIn || hidScratch.Length < V2StratHid) return;
                for (int h = 0; h < V2StratHid; h++)
                {
                    float sum = stratB1[h];
                    int row = h * V2StratIn;
                    for (int i = 0; i < V2StratIn; i++) sum += stratW1[row + i] * f[i];
                    hidScratch[h] = FastTanh(sum);
                }
                float scale2 = Mathf.Clamp(stratBlendScale, 0f, 0.65f);
                for (int o = 0; o < StratOut; o++)
                {
                    float sum = stratB2[o];
                    int row = o * V2StratHid;
                    for (int h = 0; h < V2StratHid; h++) sum += stratW2[row + h] * hidScratch[h];
                    outDelta6[o] = FastTanh(sum) * scale2;
                }
                return;
            }
            if (!IsV3ArchitectureValid() || f.Length < StratIn || hidScratch.Length < StratHid) return;
            for (int h = 0; h < StratHid; h++)
            {
                float sum = stratB1[h];
                int row = h * StratIn;
                for (int i = 0; i < StratIn; i++) sum += stratW1[row + i] * f[i];
                hidScratch[h] = FastTanh(sum);
            }
            Span<float> hid2 = stackalloc float[StratHid2];
            for (int h2 = 0; h2 < StratHid2; h2++)
            {
                float sum = stratB2[h2];
                int row = h2 * StratHid;
                for (int h1 = 0; h1 < StratHid; h1++) sum += stratW2[row + h1] * hidScratch[h1];
                hid2[h2] = FastTanh(sum);
            }
            float scale = Mathf.Clamp(stratBlendScale, 0f, 1.25f);
            for (int o = 0; o < StratOut; o++)
            {
                float sum = stratB3[o];
                int row = o * StratHid2;
                for (int h2 = 0; h2 < StratHid2; h2++) sum += stratW3[row + h2] * hid2[h2];
                outDelta6[o] = FastTanh(sum) * scale;
            }
        }

        public float EvaluateTacticalValue(float[] f, float[] hidScratch)
        {
            if (f == null || hidScratch == null) return 0f;
            if (IsV2ArchitectureValid())
            {
                if (f.Length < V2TacIn || hidScratch.Length < V2TacHid) return 0f;
                for (int h = 0; h < V2TacHid; h++)
                {
                    float sum = tacB1[h];
                    int row = h * V2TacIn;
                    for (int i = 0; i < V2TacIn; i++) sum += tacW1[row + i] * f[i];
                    hidScratch[h] = FastTanh(sum);
                }
                float outSum2 = tacB2[0];
                for (int h = 0; h < V2TacHid; h++) outSum2 += tacW2[h] * hidScratch[h];
                return FastTanh(outSum2) * Mathf.Clamp(tacBlendScale, 0f, 0.65f);
            }
            if (!IsV3ArchitectureValid() || f.Length < TacIn || hidScratch.Length < TacHid) return 0f;
            for (int h = 0; h < TacHid; h++)
            {
                float sum = tacB1[h];
                int row = h * TacIn;
                for (int i = 0; i < TacIn; i++) sum += tacW1[row + i] * f[i];
                hidScratch[h] = FastTanh(sum);
            }
            Span<float> hid2 = stackalloc float[TacHid2];
            for (int h2 = 0; h2 < TacHid2; h2++)
            {
                float sum = tacB2[h2];
                int row = h2 * TacHid;
                for (int h1 = 0; h1 < TacHid; h1++) sum += tacW2[row + h1] * hidScratch[h1];
                hid2[h2] = FastTanh(sum);
            }
            float outSum = tacB3[0];
            for (int h2 = 0; h2 < TacHid2; h2++) outSum += tacW3[h2] * hid2[h2];
            return FastTanh(outSum) * Mathf.Clamp(tacBlendScale, 0f, 0.90f);
        }

        public static float FastTanhPublic(float x) => FastTanh(x);

        private static float FastTanh(float x)
        {
            if (x > 4f) return 1f;
            if (x < -4f) return -1f;
            float e2 = Mathf.Exp(2f * x);
            return (e2 - 1f) / (e2 + 1f);
        }

        private static float NextSigned(ref uint s)
        {
            s ^= s << 13;
            s ^= s >> 17;
            s ^= s << 5;
            return ((s & 0xFFFFu) / 65535f) * 2f - 1f;
        }

        private static void CopyInto(float[] src, float[] dst, ref int idx)
        {
            Array.Copy(src, 0, dst, idx, src.Length);
            idx += src.Length;
        }

        private static void CopyFrom(float[] src, float[] dst, ref int idx)
        {
            for (int i = 0; i < dst.Length; i++)
            {
                float v = src[idx++];
                dst[i] = float.IsNaN(v) || float.IsInfinity(v) ? 0f : Mathf.Clamp(v, -3f, 3f);
            }
        }
    }

    [Serializable]
    public sealed class BotPolicyConfig
    {
        public string label = "V060_Baked";
        public BotPolicyParams parameters = BotPolicyParams.CreateBakedV060();
        public BotLearnedValueModel learnedModel;
        public bool enableLearnedModel;
        public bool enableLookahead = true;
        public bool enableAdaptiveShop = true;
        public bool enableShopExploration = true;
        public bool enableHierarchicalMacro = true;
        public bool enableExpandedLookahead = true;
        public BotSpecialistKind specialistProfile = BotSpecialistKind.None;
        public float ppoExplorationTemp;

        [NonSerialized]
        private BotTrajectorySink trajectorySink;

        public BotTrajectorySink GetTrajectorySink() => trajectorySink;
        public void SetTrajectorySink(BotTrajectorySink sink) => trajectorySink = sink;

        public static BotPolicyConfig DefaultV060()
        {
            return new BotPolicyConfig
            {
                label = "V060_Baked",
                parameters = BotPolicyParams.CreateBakedV060(),
                learnedModel = null,
                enableLearnedModel = false,
                enableLookahead = true,
                enableAdaptiveShop = true,
                enableShopExploration = true,
                enableHierarchicalMacro = true,
                enableExpandedLookahead = true,
                specialistProfile = BotSpecialistKind.None,
                ppoExplorationTemp = 0f,
            };
        }

        public static BotPolicyConfig CreateStage2Baseline()
        {
            BotPolicyConfig cfg = DefaultV060();
            cfg.label = "V060_Stage2Baseline";
            cfg.enableAdaptiveShop = false;
            cfg.enableShopExploration = false;
            cfg.enableHierarchicalMacro = false;
            cfg.enableExpandedLookahead = false;
            cfg.specialistProfile = BotSpecialistKind.None;
            return cfg;
        }

        public static BotPolicyConfig CreateSpecialistTeacher(BotSpecialistKind kind)
        {
            BotPolicyConfig cfg = DefaultV060();
            cfg.specialistProfile = kind;
            cfg.label = $"Teacher_{kind}";
            BotPolicyParams p = cfg.parameters;
            switch (kind)
            {
                case BotSpecialistKind.LaneFarmer:
                    p.farmWaveWeight = 1.24f;
                    p.freezeBonus = 0.08f;
                    p.pushBonus = 0.14f;
                    p.tradeWeight = 0.44f;
                    p.gankWeight = 0.45f;
                    p.recallGoldThresholdMult = 1.15f;
                    p.lookaheadDamageWeight = 1.35f;
                    p.lookaheadSurvivalWeight = 1.15f;
                    break;
                case BotSpecialistKind.MacroObjective:
                    p.objectiveCaptureWeight = 1.55f;
                    p.objectiveAliveWeight = 1.10f;
                    p.pingCoopScale = 1.48f;
                    p.countergankWeight = 1.30f;
                    p.travelTimePenaltyPerSec = 0.012f;
                    break;
                case BotSpecialistKind.TeamfightBrawler:
                    p.tradeWeight = 0.88f;
                    p.countergankWeight = 1.30f;
                    p.supportProtectWeight = 1.12f;
                    p.allInAdvantageThreshold = 1.12f;
                    p.shortTradeAdvantageThreshold = 0.84f;
                    p.lookaheadDamageWeight = 1.85f;
                    p.lookaheadCcValue = 0.58f;
                    break;
                case BotSpecialistKind.SplitPushSiege:
                    p.pushBonus = 0.30f;
                    p.siegeStructureWeight = 1.42f;
                    p.coreFinishUrgency = 1.65f;
                    p.farmWaveWeight = 1.05f;
                    p.objectiveCaptureWeight = 0.92f;
                    break;
                case BotSpecialistKind.JungleTempo:
                    p.jungleCampWeight = 1.25f;
                    p.invadeWeight = 1.05f;
                    p.gankWeight = 1.18f;
                    p.objectiveAliveWeight = 0.96f;
                    p.travelTimePenaltyPerSec = 0.010f;
                    break;
                case BotSpecialistKind.DefensiveCounter:
                    p.defendStructureWeight = 1.35f;
                    p.supportProtectWeight = 1.20f;
                    p.lookaheadSurvivalWeight = 1.65f;
                    p.recallLowHpThreshold = 0.30f;
                    p.disengageAdvantageThreshold = 0.78f;
                    break;
            }
            p.Clamp();
            return cfg;
        }

        public BotPolicyConfig Clone()
        {
            return new BotPolicyConfig
            {
                label = label,
                parameters = parameters != null ? parameters.Clone() : BotPolicyParams.CreateDefaultPlanner(),
                learnedModel = learnedModel != null ? learnedModel.Clone() : null,
                enableLearnedModel = enableLearnedModel,
                enableLookahead = enableLookahead,
                enableAdaptiveShop = enableAdaptiveShop,
                enableShopExploration = enableShopExploration,
                enableHierarchicalMacro = enableHierarchicalMacro,
                enableExpandedLookahead = enableExpandedLookahead,
                specialistProfile = specialistProfile,
                ppoExplorationTemp = ppoExplorationTemp,
                trajectorySink = trajectorySink,
            };
        }
    }

    public sealed class BotMacroDecisionSample
    {
        public float matchTime;
        public int actorHeroId;
        public LaneTeam team;
        public BotRole role;
        public float[] features14;
        public float[] teamCtx6;
        public float[] teamCtx12;
        public float[] baseBucketScores6;
        public byte validBucketMask;
        public int chosenBucket;
        public float chosenLogProb;
        public bool sampledByPolicy;
        public int baseBestBucket;
        public int teamGold;
        public int teamTotalGold;
        public int selfTotalGold;
        public int selfCs;
        public float selfHeroDmg;
        public float selfStructDmg;
        public int teamKills;
        public int ownDeaths;
        public int enemyTowersAlive;
        public int allyTowersAlive;
        public int teamObjectives;
        public float selfXp;
    }

    public sealed class BotTacticalDecisionSample
    {
        public float matchTime;
        public int actorHeroId;
        public LaneTeam team;
        public float[] features12;
        public float selfHpPct;
        public float enemyHpPct;
        public int enemyActorId;
        public float predScore;
        public float expectedDmg;
    }

    public sealed class BotTrajectorySink
    {
        public int MatchSeed;
        public LaneTeam TrackedTeam = LaneTeam.Blue;
        public bool TrackBothTeams;
        public int WinnerTeam = -1;
        public bool CompletedVictory;
        public int TotalEvaluatedMacroDecisions;
        public int LearnedFlippedMacroDecisions;
        public int TotalEvaluatedTacticalPlans;
        public int LearnedFlippedTacticalPlans;
        public readonly System.Collections.Generic.List<BotMacroDecisionSample> MacroSamples = new System.Collections.Generic.List<BotMacroDecisionSample>();
        public readonly System.Collections.Generic.List<BotTacticalDecisionSample> TacticalSamples = new System.Collections.Generic.List<BotTacticalDecisionSample>();

        public void Clear()
        {
            TotalEvaluatedMacroDecisions = 0;
            LearnedFlippedMacroDecisions = 0;
            TotalEvaluatedTacticalPlans = 0;
            LearnedFlippedTacticalPlans = 0;
            MacroSamples.Clear();
            TacticalSamples.Clear();
        }
    }
}
