using System;
using System.Collections.Generic;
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

    [Serializable]
    public sealed class HeroAdapterWeights
    {
        public int heroId;
        public float[] macroW1 = new float[BotLearnedValueModel.V4AdapterIn * BotLearnedValueModel.V4AdapterMacroHid];
        public float[] macroB1 = new float[BotLearnedValueModel.V4AdapterMacroHid];
        public float[] macroW2 = new float[BotLearnedValueModel.V4AdapterMacroHid * BotLearnedValueModel.StratOut];
        public float[] macroB2 = new float[BotLearnedValueModel.StratOut];

        public float[] tacW1 = new float[BotLearnedValueModel.V4AdapterIn * BotLearnedValueModel.V4AdapterTacHid];
        public float[] tacB1 = new float[BotLearnedValueModel.V4AdapterTacHid];
        public float[] tacW2 = new float[BotLearnedValueModel.V4AdapterTacHid * BotLearnedValueModel.V4TacOut];
        public float[] tacB2 = new float[BotLearnedValueModel.V4TacOut];

        public static HeroAdapterWeights CreateZeroOutput(int heroId, int seed = 101)
        {
            var a = new HeroAdapterWeights { heroId = heroId };
            uint s = (uint)((seed + heroId * 37 + 1) * 747796405 + 2891336453);
            for (int i = 0; i < a.macroW1.Length; i++) a.macroW1[i] = NextSigned(ref s) * 0.14f;
            for (int i = 0; i < a.tacW1.Length; i++) a.tacW1[i] = NextSigned(ref s) * 0.15f;
            return a;
        }

        public HeroAdapterWeights Clone()
        {
            var c = new HeroAdapterWeights { heroId = heroId };
            if (macroW1 != null) Array.Copy(macroW1, c.macroW1, Math.Min(macroW1.Length, c.macroW1.Length));
            if (macroB1 != null) Array.Copy(macroB1, c.macroB1, Math.Min(macroB1.Length, c.macroB1.Length));
            if (macroW2 != null) Array.Copy(macroW2, c.macroW2, Math.Min(macroW2.Length, c.macroW2.Length));
            if (macroB2 != null) Array.Copy(macroB2, c.macroB2, Math.Min(macroB2.Length, c.macroB2.Length));
            if (tacW1 != null) Array.Copy(tacW1, c.tacW1, Math.Min(tacW1.Length, c.tacW1.Length));
            if (tacB1 != null) Array.Copy(tacB1, c.tacB1, Math.Min(tacB1.Length, c.tacB1.Length));
            if (tacW2 != null) Array.Copy(tacW2, c.tacW2, Math.Min(tacW2.Length, c.tacW2.Length));
            if (tacB2 != null) Array.Copy(tacB2, c.tacB2, Math.Min(tacB2.Length, c.tacB2.Length));
            return c;
        }

        public bool IsValid() =>
            macroW1 != null && macroW1.Length == BotLearnedValueModel.V4AdapterIn * BotLearnedValueModel.V4AdapterMacroHid &&
            macroB1 != null && macroB1.Length == BotLearnedValueModel.V4AdapterMacroHid &&
            macroW2 != null && macroW2.Length == BotLearnedValueModel.V4AdapterMacroHid * BotLearnedValueModel.StratOut &&
            macroB2 != null && macroB2.Length == BotLearnedValueModel.StratOut &&
            tacW1 != null && tacW1.Length == BotLearnedValueModel.V4AdapterIn * BotLearnedValueModel.V4AdapterTacHid &&
            tacB1 != null && tacB1.Length == BotLearnedValueModel.V4AdapterTacHid &&
            tacW2 != null && tacW2.Length == BotLearnedValueModel.V4AdapterTacHid * BotLearnedValueModel.V4TacOut &&
            tacB2 != null && tacB2.Length == BotLearnedValueModel.V4TacOut;

        private static float NextSigned(ref uint s)
        {
            s ^= s << 13; s ^= s >> 17; s ^= s << 5;
            return ((s & 0xFFFFu) / 65535f) * 2f - 1f;
        }
    }

    [Serializable]
    public sealed class ModelCompatibilityMetadata
    {
        public int schemaVersion = BotLearnedValueModel.V4SchemaVersion;
        public string rewardVersion = "v4r_default";
        public uint gameplayRulesHash;
        public uint itemCatalogHash;
        public int[] heroIds = { 0, 1, 2, 3, 4, 5 };
        public int observationDim = BotLearnedValueModel.V4StratIn;
        public int tacticalObservationDim = BotLearnedValueModel.V4TacIn;
        public int macroActionDim = BotLearnedValueModel.StratOut;
        public int tacActionDim = BotLearnedValueModel.V4TacOut;
        public string migrationHistory = string.Empty;

        public ModelCompatibilityMetadata Clone() => new ModelCompatibilityMetadata
        {
            schemaVersion = schemaVersion,
            rewardVersion = rewardVersion ?? string.Empty,
            gameplayRulesHash = gameplayRulesHash,
            itemCatalogHash = itemCatalogHash,
            heroIds = heroIds != null ? (int[])heroIds.Clone() : Array.Empty<int>(),
            observationDim = observationDim,
            tacticalObservationDim = tacticalObservationDim,
            macroActionDim = macroActionDim,
            tacActionDim = tacActionDim,
            migrationHistory = migrationHistory ?? string.Empty,
        };
    }

    /// <summary>
    /// FoW-only multi-version neural residual value evaluator supporting:
    /// - v2 legacy checkpoints (32->32->6 + 18->20->1 = 1655 weights),
    /// - v3 hero-conditioned checkpoints (48->64->48->6 + 24->32->16->1 = 7895 weights),
    /// - v4 continual-learning modular trunk + hero adapters (64->64->48->6 + 32->32->24->13 = 9747 shared + adapters).
    /// Operates zero-allocation in inference and enforces strict zero-cheat FoW inputs.
    /// </summary>
    [Serializable]
    public sealed class BotLearnedValueModel
    {
        public const int CurrentSchemaVersion = 3;
        public const int V2SchemaVersion = 2;
        public const int V4SchemaVersion = 4;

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

        public const int V4StratIn = 64;
        public const int V4StratHid = 64;
        public const int V4StratHid2 = 48;
        public const int V4TacIn = 32;
        public const int V4TacHid = 32;
        public const int V4TacHid2 = 24;
        public const int V4TacOut = 13; // 13 PlanKinds
        public const int V4AdapterIn = 16;
        public const int V4AdapterMacroHid = 16;
        public const int V4AdapterTacHid = 12;
        public const int V4SharedWeightCount =
            V4StratIn * V4StratHid + V4StratHid + V4StratHid * V4StratHid2 + V4StratHid2 + V4StratHid2 * StratOut + StratOut +
            V4TacIn * V4TacHid + V4TacHid + V4TacHid * V4TacHid2 + V4TacHid2 + V4TacHid2 * V4TacOut + V4TacOut; // 9747

        public int schemaVersion = CurrentSchemaVersion;
        public float stratBlendScale = 0.72f;
        public float tacBlendScale = 0.48f;
        public float adapterBlendScale = 0.35f;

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

        public List<HeroAdapterWeights> heroAdapters = new List<HeroAdapterWeights>();
        public ModelCompatibilityMetadata compatibility = new ModelCompatibilityMetadata();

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

        public bool IsV4ArchitectureValid() =>
            schemaVersion == V4SchemaVersion &&
            stratW1 != null && stratW1.Length == V4StratIn * V4StratHid &&
            stratB1 != null && stratB1.Length == V4StratHid &&
            stratW2 != null && stratW2.Length == V4StratHid * V4StratHid2 &&
            stratB2 != null && stratB2.Length == V4StratHid2 &&
            stratW3 != null && stratW3.Length == V4StratHid2 * StratOut &&
            stratB3 != null && stratB3.Length == StratOut &&
            tacW1 != null && tacW1.Length == V4TacIn * V4TacHid &&
            tacB1 != null && tacB1.Length == V4TacHid &&
            tacW2 != null && tacW2.Length == V4TacHid * V4TacHid2 &&
            tacB2 != null && tacB2.Length == V4TacHid2 &&
            tacW3 != null && tacW3.Length == V4TacHid2 * V4TacOut &&
            tacB3 != null && tacB3.Length == V4TacOut;

        public bool IsArchitectureValid() => IsV4ArchitectureValid() || IsV3ArchitectureValid() || IsV2ArchitectureValid();

        public HeroAdapterWeights FindHeroAdapter(int heroId)
        {
            if (heroId < 0 || heroAdapters == null) return null;
            for (int i = 0; i < heroAdapters.Count; i++)
            {
                if (heroAdapters[i] != null && heroAdapters[i].heroId == heroId) return heroAdapters[i];
            }
            return null;
        }

        public HeroAdapterWeights EnsureHeroAdapter(int heroId, int seed = 101)
        {
            HeroAdapterWeights existing = FindHeroAdapter(heroId);
            if (existing != null && existing.IsValid()) return existing;
            if (heroAdapters == null) heroAdapters = new List<HeroAdapterWeights>();
            if (existing != null) heroAdapters.Remove(existing);
            HeroAdapterWeights created = HeroAdapterWeights.CreateZeroOutput(heroId, seed);
            heroAdapters.Add(created);
            return created;
        }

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

        public static BotLearnedValueModel CreateZeroInitializedV4(int seed = 101, int[] heroIds = null, LaneTuning tuning = null)
        {
            int[] ids = heroIds ?? new[] { 0, 1, 2, 3, 4, 5 };
            var m = new BotLearnedValueModel
            {
                schemaVersion = V4SchemaVersion,
                stratBlendScale = 0.72f,
                tacBlendScale = 0.48f,
                adapterBlendScale = 0.35f,
                stratW1 = new float[V4StratIn * V4StratHid],
                stratB1 = new float[V4StratHid],
                stratW2 = new float[V4StratHid * V4StratHid2],
                stratB2 = new float[V4StratHid2],
                stratW3 = new float[V4StratHid2 * StratOut],
                stratB3 = new float[StratOut],
                tacW1 = new float[V4TacIn * V4TacHid],
                tacB1 = new float[V4TacHid],
                tacW2 = new float[V4TacHid * V4TacHid2],
                tacB2 = new float[V4TacHid2],
                tacW3 = new float[V4TacHid2 * V4TacOut],
                tacB3 = new float[V4TacOut],
                heroAdapters = new List<HeroAdapterWeights>(ids.Length),
                compatibility = new ModelCompatibilityMetadata
                {
                    schemaVersion = V4SchemaVersion,
                    rewardVersion = "v4r_default",
                    gameplayRulesHash = AiSchemaManifest.ComputeGameplayRulesHash(tuning),
                    itemCatalogHash = AiSchemaManifest.ComputeItemCatalogHash(),
                    heroIds = (int[])ids.Clone(),
                    observationDim = V4StratIn,
                    tacticalObservationDim = V4TacIn,
                    macroActionDim = StratOut,
                    tacActionDim = V4TacOut,
                    migrationHistory = "init_v4",
                },
            };
            uint s = (uint)(seed * 747796405 + 2891336453);
            for (int i = 0; i < m.stratW1.Length; i++) m.stratW1[i] = NextSigned(ref s) * 0.12f;
            for (int i = 0; i < m.stratW2.Length; i++) m.stratW2[i] = NextSigned(ref s) * 0.14f;
            for (int i = 0; i < m.tacW1.Length; i++) m.tacW1[i] = NextSigned(ref s) * 0.14f;
            for (int i = 0; i < m.tacW2.Length; i++) m.tacW2[i] = NextSigned(ref s) * 0.16f;
            for (int hi = 0; hi < ids.Length; hi++) m.EnsureHeroAdapter(ids[hi], seed + hi * 13);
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
            BotLearnedValueModel copy;
            if (schemaVersion == V2SchemaVersion)
                copy = CreateZeroInitializedV2(1);
            else if (schemaVersion == V4SchemaVersion)
                copy = CreateZeroInitializedV4(1);
            else
                copy = new BotLearnedValueModel();

            copy.schemaVersion = schemaVersion;
            copy.stratBlendScale = stratBlendScale;
            copy.tacBlendScale = tacBlendScale;
            copy.adapterBlendScale = adapterBlendScale;
            copy.FromFlatSharedWeights(ToFlatSharedWeights());
            copy.heroAdapters = new List<HeroAdapterWeights>(heroAdapters != null ? heroAdapters.Count : 0);
            if (heroAdapters != null)
            {
                for (int i = 0; i < heroAdapters.Count; i++)
                {
                    if (heroAdapters[i] != null) copy.heroAdapters.Add(heroAdapters[i].Clone());
                }
            }
            copy.compatibility = compatibility != null ? compatibility.Clone() : new ModelCompatibilityMetadata();
            return copy;
        }

        public float[] ToFlatWeights() => ToFlatSharedWeights();

        public float[] ToFlatSharedWeights()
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
            if (IsV4ArchitectureValid())
            {
                var w4 = new float[V4SharedWeightCount];
                int idx4 = 0;
                CopyInto(stratW1, w4, ref idx4);
                CopyInto(stratB1, w4, ref idx4);
                CopyInto(stratW2, w4, ref idx4);
                CopyInto(stratB2, w4, ref idx4);
                CopyInto(stratW3, w4, ref idx4);
                CopyInto(stratB3, w4, ref idx4);
                CopyInto(tacW1, w4, ref idx4);
                CopyInto(tacB1, w4, ref idx4);
                CopyInto(tacW2, w4, ref idx4);
                CopyInto(tacB2, w4, ref idx4);
                CopyInto(tacW3, w4, ref idx4);
                CopyInto(tacB3, w4, ref idx4);
                return w4;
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

        public void FromFlatWeights(float[] w) => FromFlatSharedWeights(w);

        public void FromFlatSharedWeights(float[] w)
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
                return;
            }
            if (w.Length == V4SharedWeightCount && IsV4ArchitectureValid())
            {
                int idx4 = 0;
                CopyFrom(w, stratW1, ref idx4);
                CopyFrom(w, stratB1, ref idx4);
                CopyFrom(w, stratW2, ref idx4);
                CopyFrom(w, stratB2, ref idx4);
                CopyFrom(w, stratW3, ref idx4);
                CopyFrom(w, stratB3, ref idx4);
                CopyFrom(w, tacW1, ref idx4);
                CopyFrom(w, tacB1, ref idx4);
                CopyFrom(w, tacW2, ref idx4);
                CopyFrom(w, tacB2, ref idx4);
                CopyFrom(w, tacW3, ref idx4);
                CopyFrom(w, tacB3, ref idx4);
            }
        }

        public void EvaluateStrategicDelta(float[] f, float[] outDelta6, float[] hidScratch, int heroId = -1)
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
            if (IsV3ArchitectureValid())
            {
                if (f.Length < StratIn || hidScratch.Length < StratHid) return;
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
                return;
            }
            if (!IsV4ArchitectureValid() || f.Length < V4StratIn || hidScratch.Length < V4StratHid) return;
            for (int h = 0; h < V4StratHid; h++)
            {
                float sum = stratB1[h];
                int row = h * V4StratIn;
                for (int i = 0; i < V4StratIn; i++) sum += stratW1[row + i] * f[i];
                hidScratch[h] = FastTanh(sum);
            }
            Span<float> hid2V4 = stackalloc float[V4StratHid2];
            for (int h2 = 0; h2 < V4StratHid2; h2++)
            {
                float sum = stratB2[h2];
                int row = h2 * V4StratHid;
                for (int h1 = 0; h1 < V4StratHid; h1++) sum += stratW2[row + h1] * hidScratch[h1];
                hid2V4[h2] = FastTanh(sum);
            }
            float scaleV4 = Mathf.Clamp(stratBlendScale, 0f, 1.25f);
            for (int o = 0; o < StratOut; o++)
            {
                float sum = stratB3[o];
                int row = o * V4StratHid2;
                for (int h2 = 0; h2 < V4StratHid2; h2++) sum += stratW3[row + h2] * hid2V4[h2];
                outDelta6[o] = FastTanh(sum) * scaleV4;
            }

            HeroAdapterWeights adapter = FindHeroAdapter(heroId);
            if (adapter != null && adapter.IsValid() && f.Length >= V4StratIn)
            {
                Span<float> aHid = stackalloc float[V4AdapterMacroHid];
                const int BaseOff = StratIn; // [48..63] = 16 descriptor + mechanic channels
                for (int ah = 0; ah < V4AdapterMacroHid; ah++)
                {
                    float sum = adapter.macroB1[ah];
                    int row = ah * V4AdapterIn;
                    for (int i = 0; i < V4AdapterIn; i++) sum += adapter.macroW1[row + i] * f[BaseOff + i];
                    aHid[ah] = FastTanh(sum);
                }
                float aScale = Mathf.Clamp(adapterBlendScale, 0f, 0.75f);
                for (int o = 0; o < StratOut; o++)
                {
                    float sum = adapter.macroB2[o];
                    int row = o * V4AdapterMacroHid;
                    for (int ah = 0; ah < V4AdapterMacroHid; ah++) sum += adapter.macroW2[row + ah] * aHid[ah];
                    outDelta6[o] += FastTanh(sum) * aScale;
                }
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
            if (IsV3ArchitectureValid())
            {
                if (f.Length < TacIn || hidScratch.Length < TacHid) return 0f;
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
            if (IsV4ArchitectureValid())
            {
                Span<float> planDeltas = stackalloc float[V4TacOut];
                EvaluateTacticalPlanDeltas(f, planDeltas, hidScratch, -1);
                return planDeltas[0];
            }
            return 0f;
        }

        public void EvaluateTacticalPlanDeltas(float[] f, Span<float> outPlanDeltas13, float[] hidScratch, int heroId = -1)
        {
            if (outPlanDeltas13.Length < V4TacOut) return;
            for (int i = 0; i < V4TacOut; i++) outPlanDeltas13[i] = 0f;
            if (f == null || hidScratch == null) return;

            if (IsV4ArchitectureValid())
            {
                if (f.Length < V4TacIn || hidScratch.Length < V4TacHid) return;
                for (int h = 0; h < V4TacHid; h++)
                {
                    float sum = tacB1[h];
                    int row = h * V4TacIn;
                    for (int i = 0; i < V4TacIn; i++) sum += tacW1[row + i] * f[i];
                    hidScratch[h] = FastTanh(sum);
                }
                Span<float> hid2 = stackalloc float[V4TacHid2];
                for (int h2 = 0; h2 < V4TacHid2; h2++)
                {
                    float sum = tacB2[h2];
                    int row = h2 * V4TacHid;
                    for (int h1 = 0; h1 < V4TacHid; h1++) sum += tacW2[row + h1] * hidScratch[h1];
                    hid2[h2] = FastTanh(sum);
                }
                float scale = Mathf.Clamp(tacBlendScale, 0f, 0.90f);
                for (int o = 0; o < V4TacOut; o++)
                {
                    float sum = tacB3[o];
                    int row = o * V4TacHid2;
                    for (int h2 = 0; h2 < V4TacHid2; h2++) sum += tacW3[row + h2] * hid2[h2];
                    outPlanDeltas13[o] = FastTanh(sum) * scale;
                }

                HeroAdapterWeights adapter = FindHeroAdapter(heroId);
                if (adapter != null && adapter.IsValid() && f.Length >= V4TacIn)
                {
                    Span<float> aHid = stackalloc float[V4AdapterTacHid];
                    const int TacAdapterOff = 16; // [16..31] = status, nearEnemyTower, 6 hero 1-hot, 8 mechanic channels
                    for (int ah = 0; ah < V4AdapterTacHid; ah++)
                    {
                        float sum = adapter.tacB1[ah];
                        int row = ah * V4AdapterIn;
                        for (int i = 0; i < V4AdapterIn; i++) sum += adapter.tacW1[row + i] * f[TacAdapterOff + i];
                        aHid[ah] = FastTanh(sum);
                    }
                    float aScale = Mathf.Clamp(adapterBlendScale, 0f, 0.65f);
                    for (int o = 0; o < V4TacOut; o++)
                    {
                        float sum = adapter.tacB2[o];
                        int row = o * V4AdapterTacHid;
                        for (int ah = 0; ah < V4AdapterTacHid; ah++) sum += adapter.tacW2[row + ah] * aHid[ah];
                        outPlanDeltas13[o] += FastTanh(sum) * aScale;
                    }
                }
                return;
            }

            float scalarBias = EvaluateTacticalValue(f, hidScratch);
            // Match legacy Lookahead offensive/defensive polarity for v2/v3 models
            outPlanDeltas13[0] = scalarBias;       // CommitAllIn
            outPlanDeltas13[1] = scalarBias;       // ShortTrade
            outPlanDeltas13[2] = scalarBias;       // UseCombo
            outPlanDeltas13[3] = scalarBias;       // PursueTarget
            outPlanDeltas13[4] = -0.5f * scalarBias; // Disengage
            outPlanDeltas13[5] = -0.5f * scalarBias; // BaitCooldowns
            outPlanDeltas13[7] = scalarBias;       // ProtectAlly
            outPlanDeltas13[9] = -0.5f * scalarBias; // Retreat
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

    [Serializable]
    public struct BotPotentialStateSnapshot
    {
        public float coreStructAdv;
        public float econProgAdv;
        public float epicBlessingAdv;
        public float combatReadinessAdv;
        public float lanePressureAdv;

        public float blueCoreHpPct;
        public float redCoreHpPct;
        public int teamGoldDiff;
        public float teamXpDiff;
        public int teamKillsDiff;
        public int teamStructDiff;
    }

    public sealed class BotMacroDecisionSample
    {
        public float matchTime;
        public int actorHeroId;
        public int heroId;
        public LaneTeam team;
        public BotRole role;
        public float[] features14; // length 48 (v3) or 64 (v4)
        public float[] teamCtx6;
        public float[] teamCtx12;
        public float[] baseBucketScores6;
        public byte validBucketMask;
        public int chosenBucket;
        public float chosenLogProb;
        public bool sampledByPolicy;
        public bool isCommittedHold;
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

        // Stage 4A-R Cumulative & Relative Telemetry + Potential State + Curriculum Tags
        public BotPotentialStateSnapshot potentialState;
        public int selfKills;
        public int selfAssists;
        public float selfHealingEff;
        public float selfShieldAbsorbed;
        public float selfDamageMitigated;
        public float selfCcSeconds;
        public int selfWardsAction;
        public float selfHeroDmgEff;
        public float selfMonsterDmgEff;
        public float selfMinionDmgEff;
        public int teamDeaths;
        public int enemyKills;
        public int enemyTotalGold;
        public float enemyTotalXp;
        public int enemyObjectives;
        public int scenarioId = -1;
        public int encounterIndex;
        public float encounterScore;
    }

    public sealed class BotTacticalDecisionSample
    {
        public float matchTime;
        public int actorHeroId;
        public int heroId;
        public LaneTeam team;
        public float[] features12; // length 24 (v3) or 32 (v4)
        public float selfHpPct;
        public float enemyHpPct;
        public int enemyActorId;
        public float predScore;
        public float expectedDmg;

        // Stage 4A-R Action-Conditioned & Local Combat Telemetry + Curriculum Tags
        public int chosenPlanKind = -1;
        public int legalPlanMask;
        public float[] basePlanScores13;
        public float selfHeroDmgEff;
        public float selfDmgTakenEff;
        public int selfKills;
        public int selfAssists;
        public int selfDeaths;
        public float selfCcSeconds;
        public float selfHealAndShield;
        public float allyNearbyMinHpPct = 1f;
        public bool selfAlive = true;
        public bool enemyAlive = true;
        public int scenarioId = -1;
        public int encounterIndex;
        public float encounterScore;
    }

    public sealed class BotTrajectorySink
    {
        public int MatchSeed;
        public LaneTeam TrackedTeam = LaneTeam.Blue;
        public bool TrackBothTeams;
        public int WinnerTeam = -1;
        public bool CompletedVictory;

        // Stage 4A-R Terminal Transition & Curriculum Metadata
        public float MatchEndTime;
        public bool WasTruncated;
        public int ScenarioId = -1;
        public int EncounterIndex;
        public float EncounterScore;
        public BotPotentialStateSnapshot TerminalPotentialState;
        public readonly System.Collections.Generic.Dictionary<int, HeroTelemetryStats> TerminalHeroStats =
            new System.Collections.Generic.Dictionary<int, HeroTelemetryStats>();
        public int TerminalTeamKillsBlue;
        public int TerminalTeamKillsRed;
        public int TerminalTeamGoldBlue;
        public int TerminalTeamGoldRed;
        public float TerminalTeamXpBlue;
        public float TerminalTeamXpRed;
        public int TerminalTeamObjBlue;
        public int TerminalTeamObjRed;
        public int TerminalTowersAliveBlue;
        public int TerminalTowersAliveRed;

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
            MatchEndTime = 0f;
            WasTruncated = false;
            TerminalPotentialState = default;
            TerminalHeroStats.Clear();
            TerminalTeamKillsBlue = 0;
            TerminalTeamKillsRed = 0;
            TerminalTeamGoldBlue = 0;
            TerminalTeamGoldRed = 0;
            TerminalTeamXpBlue = 0f;
            TerminalTeamXpRed = 0f;
            TerminalTeamObjBlue = 0;
            TerminalTeamObjRed = 0;
            TerminalTowersAliveBlue = 0;
            TerminalTowersAliveRed = 0;
            MacroSamples.Clear();
            TacticalSamples.Clear();
        }
    }
}
