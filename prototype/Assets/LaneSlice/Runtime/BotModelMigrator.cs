using System;
using System.Collections.Generic;
using UnityEngine;

namespace Moba.LaneSlice
{
    public enum ModelLoadMode : byte
    {
        ExactResume = 0,
        CompatibleMigration = 1,
        WarmStartPolicyOnly = 2,
        PartialModuleRetrain = 3,
        FullRetrain = 4,
    }

    /// <summary>
    /// Explicit lifecycle validation and weight-preserving migration across
    /// schema versions (v2 -> v3 -> v4), observation expansions, and new hero adapters.
    /// Rejects incompatible checkpoints cleanly under ExactResume mode.
    /// </summary>
    public static class BotModelMigrator
    {
        public static bool ValidateCompatibility(
            BotLearnedValueModel model,
            ModelCompatibilityMetadata expected,
            ModelLoadMode mode,
            out string reason)
        {
            if (model == null || !model.IsArchitectureValid())
            {
                reason = "Model weights or schema arrays failed structural validation.";
                return false;
            }
            if (mode == ModelLoadMode.FullRetrain || mode == ModelLoadMode.WarmStartPolicyOnly)
            {
                reason = $"Permitted under {mode}.";
                return true;
            }
            if (expected == null)
            {
                reason = "No expected compatibility metadata supplied.";
                return true;
            }

            ModelCompatibilityMetadata actual = model.compatibility;
            if (mode == ModelLoadMode.ExactResume)
            {
                if (model.schemaVersion != expected.schemaVersion)
                {
                    reason = $"ExactResume rejected: schemaVersion mismatch (model={model.schemaVersion}, expected={expected.schemaVersion}).";
                    return false;
                }
                string actualRew = actual != null ? actual.rewardVersion : string.Empty;
                if (!string.IsNullOrEmpty(expected.rewardVersion) && !string.Equals(actualRew, expected.rewardVersion, StringComparison.Ordinal))
                {
                    reason = $"ExactResume rejected: rewardVersion mismatch (model='{actualRew}', expected='{expected.rewardVersion}').";
                    return false;
                }
                if (expected.gameplayRulesHash != 0u && actual != null && actual.gameplayRulesHash != 0u &&
                    actual.gameplayRulesHash != expected.gameplayRulesHash)
                {
                    reason = $"ExactResume rejected: gameplayRulesHash mismatch (model={actual.gameplayRulesHash}, expected={expected.gameplayRulesHash}).";
                    return false;
                }
                if (expected.observationDim > 0 && actual != null && actual.observationDim > 0 &&
                    actual.observationDim != expected.observationDim)
                {
                    reason = $"ExactResume rejected: observationDim mismatch (model={actual.observationDim}, expected={expected.observationDim}).";
                    return false;
                }
                reason = "ExactResume compatibility verified.";
                return true;
            }

            // CompatibleMigration / PartialModuleRetrain permit schema upgrade paths (v2/v3 -> v4) or rule adaptation
            if (model.schemaVersion > expected.schemaVersion)
            {
                reason = $"Downgrade from schema v{model.schemaVersion} to v{expected.schemaVersion} is unsupported.";
                return false;
            }
            reason = $"Compatible under {mode} (from v{model.schemaVersion} to v{expected.schemaVersion}).";
            return true;
        }

        public static BotLearnedValueModel MigrateToV3(BotLearnedValueModel src, out string log)
        {
            if (src == null || !src.IsArchitectureValid())
            {
                log = "Invalid source model; created zero-initialized v3 model.";
                return BotLearnedValueModel.CreateZeroInitialized(101);
            }
            if (src.IsV3ArchitectureValid())
            {
                log = "Already v3; cloned intact.";
                return src.Clone();
            }
            if (src.IsV2ArchitectureValid())
            {
                // Cleanly map v2 32->32->6 + 18->20->1 into v3 48->64->48->6 + 24->32->16->1 via near-identity hidden2 projection
                var dst = new BotLearnedValueModel
                {
                    schemaVersion = BotLearnedValueModel.CurrentSchemaVersion,
                    stratBlendScale = src.stratBlendScale,
                    tacBlendScale = src.tacBlendScale,
                };
                for (int h = 0; h < BotLearnedValueModel.V2StratHid; h++)
                {
                    dst.stratB1[h] = src.stratB1[h];
                    for (int i = 0; i < BotLearnedValueModel.V2StratIn; i++)
                    {
                        dst.stratW1[h * BotLearnedValueModel.StratIn + i] = src.stratW1[h * BotLearnedValueModel.V2StratIn + i];
                    }
                    // Diagonal passthrough into hidden2[0..31]
                    dst.stratW2[h * BotLearnedValueModel.StratHid + h] = 1.0f;
                }
                for (int o = 0; o < BotLearnedValueModel.StratOut; o++)
                {
                    dst.stratB3[o] = src.stratB3 != null && o < src.stratB3.Length ? src.stratB3[o] : src.stratB2[o];
                    for (int h = 0; h < BotLearnedValueModel.V2StratHid; h++)
                    {
                        dst.stratW3[o * BotLearnedValueModel.StratHid2 + h] = src.stratW2[o * BotLearnedValueModel.V2StratHid + h];
                    }
                }
                for (int h = 0; h < BotLearnedValueModel.V2TacHid; h++)
                {
                    dst.tacB1[h] = src.tacB1[h];
                    for (int i = 0; i < BotLearnedValueModel.V2TacIn; i++)
                    {
                        dst.tacW1[h * BotLearnedValueModel.TacIn + i] = src.tacW1[h * BotLearnedValueModel.V2TacIn + i];
                    }
                }
                for (int h2 = 0; h2 < BotLearnedValueModel.TacHid2; h2++)
                {
                    dst.tacW2[h2 * BotLearnedValueModel.TacHid + h2] = 1.0f;
                    dst.tacW3[h2] = src.tacW2[h2];
                }
                dst.tacB3[0] = src.tacB2[0];
                log = "Migrated v2 (1655) -> v3 (7895).";
                return dst;
            }
            log = "Unsupported source schema; created zero-initialized v3 model.";
            return BotLearnedValueModel.CreateZeroInitialized(101);
        }

        /// <summary>
        /// Migrates a v2 or v3 model to v4 modular continual-learning architecture.
        /// For v3 -> v4, zero-pads the 16 new strategic & 8 new tactical inputs and initializes
        /// zero-output hero adapters so macro outputs are bit-for-bit identical (maxDiff < 1e-6)
        /// and offensive tactical plan outputs match v3 identically.
        /// </summary>
        public static BotLearnedValueModel MigrateToV4(
            BotLearnedValueModel src,
            out string log,
            int[] targetHeroIds = null,
            string rewardVersion = "v4r_default",
            LaneTuning tuning = null)
        {
            int[] heroIds = targetHeroIds ?? new[] { 0, 1, 2, 3, 4, 5 };
            if (src == null || !src.IsArchitectureValid())
            {
                log = "Invalid source; initialized fresh v4.";
                BotLearnedValueModel fresh = BotLearnedValueModel.CreateZeroInitializedV4(101, heroIds, tuning);
                fresh.compatibility.rewardVersion = rewardVersion;
                return fresh;
            }

            if (src.IsV4ArchitectureValid())
            {
                BotLearnedValueModel copy = src.Clone();
                for (int i = 0; i < heroIds.Length; i++) copy.EnsureHeroAdapter(heroIds[i], 101 + i * 13);
                copy.compatibility.heroIds = (int[])heroIds.Clone();
                if (!string.IsNullOrEmpty(rewardVersion)) copy.compatibility.rewardVersion = rewardVersion;
                log = "Already v4; cloned and ensured hero adapters.";
                return copy;
            }

            BotLearnedValueModel v3Src = src.IsV3ArchitectureValid() ? src : MigrateToV3(src, out _);

            var dst = new BotLearnedValueModel
            {
                schemaVersion = BotLearnedValueModel.V4SchemaVersion,
                stratBlendScale = v3Src.stratBlendScale,
                tacBlendScale = v3Src.tacBlendScale,
                adapterBlendScale = 0.35f,
                stratW1 = new float[BotLearnedValueModel.V4StratIn * BotLearnedValueModel.V4StratHid],
                stratB1 = new float[BotLearnedValueModel.V4StratHid],
                stratW2 = new float[BotLearnedValueModel.V4StratHid * BotLearnedValueModel.V4StratHid2],
                stratB2 = new float[BotLearnedValueModel.V4StratHid2],
                stratW3 = new float[BotLearnedValueModel.V4StratHid2 * BotLearnedValueModel.StratOut],
                stratB3 = new float[BotLearnedValueModel.StratOut],
                tacW1 = new float[BotLearnedValueModel.V4TacIn * BotLearnedValueModel.V4TacHid],
                tacB1 = new float[BotLearnedValueModel.V4TacHid],
                tacW2 = new float[BotLearnedValueModel.V4TacHid * BotLearnedValueModel.V4TacHid2],
                tacB2 = new float[BotLearnedValueModel.V4TacHid2],
                tacW3 = new float[BotLearnedValueModel.V4TacHid2 * BotLearnedValueModel.V4TacOut],
                tacB3 = new float[BotLearnedValueModel.V4TacOut],
                heroAdapters = new List<HeroAdapterWeights>(heroIds.Length),
            };

            // Lossless macro trunk projection (48->64->48->6 into 64->64->48->6)
            for (int h = 0; h < BotLearnedValueModel.StratHid; h++)
            {
                dst.stratB1[h] = v3Src.stratB1[h];
                int srcRow = h * BotLearnedValueModel.StratIn;
                int dstRow = h * BotLearnedValueModel.V4StratIn;
                for (int i = 0; i < BotLearnedValueModel.StratIn; i++)
                {
                    dst.stratW1[dstRow + i] = v3Src.stratW1[srcRow + i];
                }
            }
            Array.Copy(v3Src.stratW2, dst.stratW2, Math.Min(v3Src.stratW2.Length, dst.stratW2.Length));
            Array.Copy(v3Src.stratB2, dst.stratB2, Math.Min(v3Src.stratB2.Length, dst.stratB2.Length));
            Array.Copy(v3Src.stratW3, dst.stratW3, Math.Min(v3Src.stratW3.Length, dst.stratW3.Length));
            Array.Copy(v3Src.stratB3, dst.stratB3, Math.Min(v3Src.stratB3.Length, dst.stratB3.Length));

            // Lossless tactical trunk projection (24->32->16->1 into 32->32->24->13)
            for (int h = 0; h < BotLearnedValueModel.TacHid; h++)
            {
                dst.tacB1[h] = v3Src.tacB1[h];
                int srcRow = h * BotLearnedValueModel.TacIn;
                int dstRow = h * BotLearnedValueModel.V4TacIn;
                for (int i = 0; i < BotLearnedValueModel.TacIn; i++)
                {
                    dst.tacW1[dstRow + i] = v3Src.tacW1[srcRow + i];
                }
            }
            for (int h2 = 0; h2 < BotLearnedValueModel.TacHid2; h2++)
            {
                dst.tacB2[h2] = v3Src.tacB2[h2];
                int srcRow = h2 * BotLearnedValueModel.TacHid;
                int dstRow = h2 * BotLearnedValueModel.V4TacHid;
                for (int h1 = 0; h1 < BotLearnedValueModel.TacHid; h1++)
                {
                    dst.tacW2[dstRow + h1] = v3Src.tacW2[srcRow + h1];
                }
            }
            for (int p = 0; p < BotLearnedValueModel.V4TacOut; p++)
            {
                float mult = (p == 0 || p == 1 || p == 2 || p == 3 || p == 7)
                    ? 1f
                    : ((p == 4 || p == 5 || p == 9) ? -0.5f : 0f);
                dst.tacB3[p] = v3Src.tacB3[0] * mult;
                int dstRow = p * BotLearnedValueModel.V4TacHid2;
                for (int h2 = 0; h2 < BotLearnedValueModel.TacHid2; h2++)
                {
                    dst.tacW3[dstRow + h2] = v3Src.tacW3[h2] * mult;
                }
            }

            for (int i = 0; i < heroIds.Length; i++)
            {
                dst.EnsureHeroAdapter(heroIds[i], 101 + i * 13);
            }

            string prevHist = src.compatibility != null ? src.compatibility.migrationHistory : $"v{src.schemaVersion}";
            dst.compatibility = new ModelCompatibilityMetadata
            {
                schemaVersion = BotLearnedValueModel.V4SchemaVersion,
                rewardVersion = rewardVersion ?? "v4r_default",
                gameplayRulesHash = AiSchemaManifest.ComputeGameplayRulesHash(tuning),
                itemCatalogHash = AiSchemaManifest.ComputeItemCatalogHash(),
                heroIds = (int[])heroIds.Clone(),
                observationDim = BotLearnedValueModel.V4StratIn,
                tacticalObservationDim = BotLearnedValueModel.V4TacIn,
                macroActionDim = BotLearnedValueModel.StratOut,
                tacActionDim = BotLearnedValueModel.V4TacOut,
                migrationHistory = string.IsNullOrEmpty(prevHist) ? $"v{src.schemaVersion}->v4" : prevHist + $"->v4",
            };

            log = $"Migrated v{src.schemaVersion} -> v4 (shared=9747, adapters={dst.heroAdapters.Count}) with zero-disruption initialization.";
            return dst;
        }

        public static BotLearnedValueModel AddHeroAdapter(BotLearnedValueModel model, int newHeroId, int seed = 307)
        {
            if (model == null) return null;
            BotLearnedValueModel m = model.IsV4ArchitectureValid()
                ? model.Clone()
                : MigrateToV4(model, out _, null, "v4r_default", null);
            m.EnsureHeroAdapter(newHeroId, seed);
            if (m.compatibility != null)
            {
                var ids = new List<int>(m.compatibility.heroIds ?? Array.Empty<int>());
                if (!ids.Contains(newHeroId)) ids.Add(newHeroId);
                m.compatibility.heroIds = ids.ToArray();
                m.compatibility.migrationHistory += $"+hero({newHeroId})";
            }
            return m;
        }

        /// <summary>
        /// Zero-pads newly appended strategic observation channels in-place when StratIn grows cleanly.
        /// </summary>
        public static float[] ExpandObservationFeatures(float[] oldObs, int targetLen)
        {
            var expanded = new float[targetLen];
            if (oldObs != null)
            {
                Array.Copy(oldObs, 0, expanded, 0, Math.Min(oldObs.Length, targetLen));
            }
            return expanded;
        }
    }
}
