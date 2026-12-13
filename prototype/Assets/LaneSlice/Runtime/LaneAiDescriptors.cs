using System;
using UnityEngine;

namespace Moba.LaneSlice
{
    public enum AbilityTargetingKind : byte
    {
        PassiveOnly = 0,
        Self = 1,
        Unit = 2,
        GroundPoint = 3,
        Direction = 4,
        WallPhase = 5,
        Channel = 6,
        FirstPersonAim = 7,
        TrapOrHook = 8,
    }

    [Flags]
    public enum MechanicArchetypeFlags : uint
    {
        None = 0u,
        OwnerOrbs = 1u << 0,
        PassiveStacksAwakening = 1u << 1,
        DelayedBombs = 1u << 2,
        WallPhase = 1u << 3,
        ChainStacks = 1u << 4,
        TitanCombo = 1u << 5,
        TwinBlade = 1u << 6,
        FirstPersonOptic = 1u << 7,
        PursuitCarryHook = 1u << 8,
    }

    [Serializable]
    public struct AbilityAiDescriptor
    {
        public LaneAbilitySlot slot;
        public int rank;
        public float cooldownRemaining;
        public float cooldownMax;
        public float resourceCost;
        public float range;
        public float areaRadius;
        public float castWindup;
        public bool isReady;
        public bool isPassive;
        public bool appliesCc;
        public bool isMobility;
        public AbilityTargetingKind targetingKind;
    }

    [Serializable]
    public sealed class HeroAiDescriptor
    {
        public int schemaVersion = AiSchemaManifest.CurrentVersion;
        public int actorHeroId;
        public LaneHeroId heroId;
        public LaneTeam team;
        public int level;
        public bool isRanged;
        public bool isResourceless;
        public float basicRange;
        public float attackDamage;
        public float moveSpeed;
        public float armor;
        public float magicResist;
        public float strength;
        public float agility;
        public float intelligence;
        public float healPower;
        public float manaRatio;
        public MechanicArchetypeFlags archetypeFlags;
        public AbilityAiDescriptor[] abilities = new AbilityAiDescriptor[4];
        public float[] uniqueMechanicState = new float[8];
    }

    [Serializable]
    public struct ItemAiDescriptor
    {
        public int itemId;
        public int cost;
        public LaneItemCategory category;
        public bool isApproved;
        public int recipeDepth;
        public bool grantsHp;
        public bool grantsAd;
        public bool grantsAs;
        public bool grantsAh;
        public bool grantsResist;
        public bool grantsMs;
        public bool grantsManaOrRcr;
        public bool grantsAttr;
        public bool grantsHealPower;
        public ulong passiveFlags;
    }

    [Serializable]
    public sealed class AiSchemaManifest
    {
        public const int CurrentVersion = 4;

        public int schemaVersion = CurrentVersion;
        public int obsStratDim = 64;
        public int obsTacDim = 32;
        public int macroActionDim = 6;
        public int tacActionDim = 13;
        public int adapterInDim = 16;
        public int[] registeredHeroIds = { 0, 1, 2, 3, 4, 5 };
        public uint itemCatalogHash;
        public uint gameplayRulesHash;

        public static AiSchemaManifest CreateDefault(LaneTuning tuning = null)
        {
            return new AiSchemaManifest
            {
                itemCatalogHash = ComputeItemCatalogHash(),
                gameplayRulesHash = ComputeGameplayRulesHash(tuning),
            };
        }

        public static uint ComputeItemCatalogHash()
        {
            uint h = 2166136261u;
            LaneItemDef[] cat = LaneItems.Catalog;
            for (int i = 0; i < cat.Length; i++)
            {
                LaneItemDef d = cat[i];
                h = Mix(h, (uint)d.Id);
                h = Mix(h, (uint)d.Cost);
                h = Mix(h, (uint)d.Category);
                h = Mix(h, (uint)((ulong)d.PassiveFlags & 0xFFFFFFFFul));
                h = Mix(h, (uint)((ulong)d.PassiveFlags >> 32));
                h = Mix(h, (uint)Mathf.RoundToInt(d.AddMaxHp + d.AddAttackDamage * 10f + d.AddArmor * 5f + d.AddMagicResist * 5f));
                h = Mix(h, (uint)Mathf.RoundToInt(d.AddStrength * 3f + d.AddAgility * 3f + d.AddIntelligence * 3f));
            }
            return h;
        }

        public static uint ComputeGameplayRulesHash(LaneTuning t)
        {
            if (t == null) t = new LaneTuning();
            uint h = 2166136261u;
            h = Mix(h, (uint)t.matchMode);
            h = Mix(h, (uint)t.maxLevel);
            h = Mix(h, (uint)t.maxBasicRank);
            h = Mix(h, (uint)t.maxUltRank);
            h = Mix(h, t.isStandardMode ? 1u : 0u);
            h = Mix(h, (uint)Mathf.RoundToInt(t.minionMeleeRange * 100f));
            h = Mix(h, (uint)Mathf.RoundToInt(t.bombWFixedDuration * 100f));
            h = Mix(h, (uint)Mathf.RoundToInt(t.bombDelaySeconds * 100f));
            h = Mix(h, (uint)Mathf.RoundToInt(t.jungleFirstSpawnSeconds * 10f));
            h = Mix(h, (uint)BotLearnedValueModel.CurrentSchemaVersion);
            return h;
        }

        public uint ComputeCompatibilityHash()
        {
            uint h = 2166136261u;
            h = Mix(h, (uint)schemaVersion);
            h = Mix(h, (uint)obsStratDim);
            h = Mix(h, (uint)obsTacDim);
            h = Mix(h, (uint)macroActionDim);
            h = Mix(h, (uint)tacActionDim);
            h = Mix(h, (uint)adapterInDim);
            h = Mix(h, itemCatalogHash);
            h = Mix(h, gameplayRulesHash);
            if (registeredHeroIds != null)
            {
                for (int i = 0; i < registeredHeroIds.Length; i++)
                {
                    h = Mix(h, (uint)(registeredHeroIds[i] + 17));
                }
            }
            return h;
        }

        private static uint Mix(uint h, uint v)
        {
            h ^= v;
            h *= 16777619u;
            return h;
        }
    }

    /// <summary>
    /// Versioned, strictly FoW-pure descriptor builders exposing standardized hero, ability,
    /// item, and unique-mechanic features for modular adapters and future hero concepts.
    /// </summary>
    public static class LaneAiDescriptors
    {
        public static HeroAiDescriptor BuildHeroDescriptor(LaneMatch match, TeamPerceptionView view, HeroSnap self)
        {
            var d = new HeroAiDescriptor();
            if (self == null) return d;

            LaneTuning t = match != null ? match.Tuning : new LaneTuning();
            d.actorHeroId = self.id;
            d.heroId = self.heroId;
            d.team = self.team;
            d.level = self.level;
            d.isRanged = self.heroId == LaneHeroId.Miravel || self.heroId == LaneHeroId.LaserShooter;
            d.isResourceless = self.resourceKind == HeroResourceKind.None;
            d.basicRange = GetBasicRange(self.heroId, t);
            d.attackDamage = self.attackDamage;
            d.moveSpeed = self.moveSpeed;
            d.armor = self.armor;
            d.magicResist = self.magicResist;
            d.strength = self.strength;
            d.agility = self.agility;
            d.intelligence = self.intelligence;
            d.healPower = self.healPower;
            d.manaRatio = (self.resourceKind == HeroResourceKind.Mana && self.maxMana > 0.1f)
                ? Mathf.Clamp01(self.mana / self.maxMana)
                : 1f;
            d.archetypeFlags = GetArchetypeFlags(self.heroId);

            PopulateAbilities(d, self, t);
            FillUniqueMechanicFeatures8(self, view, d.uniqueMechanicState);
            return d;
        }

        /// <summary>
        /// Zero-allocation extraction of the 16 standardized descriptor features appended at [48..63]
        /// in v4 strategic observations (strictly bounded and derived solely from FoW-legal HeroSnap + TeamPerceptionView).
        /// </summary>
        public static void FillDescriptorFeatures16(HeroSnap self, TeamPerceptionView view, LaneTuning t, float[] dst16, int offset = 0)
        {
            if (dst16 == null || offset + 16 > dst16.Length) return;
            if (self == null)
            {
                for (int i = 0; i < 16; i++) dst16[offset + i] = 0f;
                return;
            }
            if (t == null) t = new LaneTuning();

            float basicRange = GetBasicRange(self.heroId, t);
            bool isRanged = self.heroId == LaneHeroId.Miravel || self.heroId == LaneHeroId.LaserShooter;
            bool isResourceless = self.resourceKind == HeroResourceKind.None;
            bool isAllPassive = self.heroId == LaneHeroId.AllPassive;

            float qReady = (!isAllPassive && self.rankQ > 0 && self.cdQ <= 0.1f && (isResourceless || self.mana >= self.costQ)) ? 1f : 0f;
            float wReady = (!isAllPassive && self.rankW > 0 && self.cdW <= 0.1f && (isResourceless || self.mana >= self.costW)) ? 1f : 0f;
            float eReady = (!isAllPassive && self.rankE > 0 && self.cdE <= 0.1f && (isResourceless || self.mana >= self.costE)) ? 1f : 0f;
            float rReady = (!isAllPassive && self.rankR > 0 && self.cdR <= 0.1f && (isResourceless || self.mana >= self.costR)) ? 1f : 0f;

            float maxRankF = Mathf.Max(1f, t.maxBasicRank);
            float avgBasicRankFrac = (self.rankQ + self.rankW + self.rankE) / (3f * maxRankF);
            float ultRankFrac = self.rankR / Mathf.Max(1f, (float)t.maxUltRank);

            dst16[offset + 0] = isRanged ? 1f : 0f;
            dst16[offset + 1] = isResourceless ? 1f : 0f;
            dst16[offset + 2] = Mathf.Clamp01(basicRange / 10f);
            dst16[offset + 3] = 0.25f * (qReady + wReady + eReady + rReady);
            dst16[offset + 4] = Mathf.Clamp01(avgBasicRankFrac);
            dst16[offset + 5] = Mathf.Clamp01(ultRankFrac);
            dst16[offset + 6] = Mathf.Clamp01((self.strength + self.agility + self.intelligence) / 240f);
            dst16[offset + 7] = Mathf.Clamp01(self.moveSpeed / 5.5f);

            FillUniqueMechanicFeatures8(self, view, dst16, offset + 8);
        }

        public static void FillDescriptorFeatures16(HeroAiDescriptor desc, float[] dst16, int offset = 0)
        {
            if (desc == null || dst16 == null || offset + 16 > dst16.Length) return;
            float readySum = 0f;
            float rankSum = 0f;
            for (int i = 0; i < 4 && desc.abilities != null && i < desc.abilities.Length; i++)
            {
                if (desc.abilities[i].isReady) readySum += 1f;
                if (i < 3) rankSum += desc.abilities[i].rank;
            }
            float rRank = desc.abilities != null && desc.abilities.Length >= 4 ? desc.abilities[3].rank : 0f;

            dst16[offset + 0] = desc.isRanged ? 1f : 0f;
            dst16[offset + 1] = desc.isResourceless ? 1f : 0f;
            dst16[offset + 2] = Mathf.Clamp01(desc.basicRange / 10f);
            dst16[offset + 3] = readySum * 0.25f;
            dst16[offset + 4] = Mathf.Clamp01(rankSum / 18f);
            dst16[offset + 5] = Mathf.Clamp01(rRank / 4f);
            dst16[offset + 6] = Mathf.Clamp01((desc.strength + desc.agility + desc.intelligence) / 240f);
            dst16[offset + 7] = Mathf.Clamp01(desc.moveSpeed / 5.5f);
            for (int i = 0; i < 8; i++)
            {
                dst16[offset + 8 + i] = desc.uniqueMechanicState != null && i < desc.uniqueMechanicState.Length
                    ? desc.uniqueMechanicState[i]
                    : 0f;
            }
        }

        /// <summary>
        /// Normalized [0..1] / [-1..1] FoW-pure unique-mechanic channels [0..7] reused by
        /// v4 macro [56..63], v4 tactical [24..31], and per-hero lightweight adapters.
        /// </summary>
        public static void FillUniqueMechanicFeatures8(HeroSnap self, TeamPerceptionView view, float[] dst8, int offset = 0)
        {
            if (dst8 == null || offset + 8 > dst8.Length) return;
            for (int i = 0; i < 8; i++) dst8[offset + i] = 0f;
            if (self == null) return;

            // Channel [0]: primary hero mechanic gauge (stacks, bombs, combo count, orb/aura)
            // Channel [1]: secondary timer / charge readiness
            // Channel [2]: active buff / wall-phase / Awakening / combo channeling flag
            // Channel [3]: CC / shield / defense readiness (Tenacity / shieldHp / damageReduction)
            // Channel [4]: visible allied orbs / traps / decoys / illusions count within FoW
            // Channel [5]: visible planted bombs on FoW enemies near self
            // Channel [6]: offensive status on nearest visible enemy (curse/heat/shred/mark/laser)
            // Channel [7]: resource sustain buffer (HealPower above 1.0 or Mana reserve)

            switch (self.heroId)
            {
                case LaneHeroId.Ogre:
                    dst8[offset + 0] = Mathf.Clamp01(self.rComboCount / 4f);
                    dst8[offset + 1] = self.phase == LanePhase.ComboSeq ? 1f : 0f;
                    dst8[offset + 2] = self.damageReduction > 0.05f ? 1f : 0f;
                    break;
                case LaneHeroId.Miravel:
                    dst8[offset + 0] = Mathf.Clamp01((self.miravelLifeAura + self.miravelDrainAura) / 40f);
                    dst8[offset + 1] = 1f - Mathf.Clamp01(self.orbCooldown / 8f);
                    dst8[offset + 2] = (self.phase == LanePhase.Channeling && self.activeSlot == LaneAbilitySlot.R) ? 1f : 0f;
                    break;
                case LaneHeroId.Swordsman:
                    dst8[offset + 0] = Mathf.Clamp01(self.swordStacks / 6f);
                    dst8[offset + 1] = self.isTwinSecondStrike ? 1f : 0f;
                    dst8[offset + 2] = self.swordMarkedTargetId > 0 ? Mathf.Clamp01(self.swordMarkedTimer / 10f) : 0f;
                    break;
                case LaneHeroId.LaserShooter:
                    dst8[offset + 0] = Mathf.Clamp01(self.laserStacks / 8f);
                    dst8[offset + 1] = self.laserBeamRange > 0.1f ? Mathf.Clamp01(self.laserBeamRange / 14f) : 0f;
                    dst8[offset + 2] = (self.phase == LanePhase.Channeling && self.activeSlot == LaneAbilitySlot.R) ? 1f : 0f;
                    break;
                case LaneHeroId.AllPassive:
                    int activeBuffs = (self.passiveQBuffTimer > 0f ? 1 : 0) +
                                      (self.passiveWBuffTimer > 0f ? 1 : 0) +
                                      (self.passiveEBuffTimer > 0f ? 1 : 0) +
                                      (self.passiveRBuffTimer > 0f ? 1 : 0);
                    dst8[offset + 0] = activeBuffs * 0.25f;
                    dst8[offset + 1] = Mathf.Clamp01((self.passiveQStacks + self.passiveWStacks + self.passiveEStacks) / 10f);
                    dst8[offset + 2] = self.passiveAwakened ? (self.passiveAwakenMaintained ? 1f : 0.6f) : 0f;
                    break;
                case LaneHeroId.BombPlanter:
                    dst8[offset + 0] = Mathf.Clamp01(self.activeOwnedBombCount / 6f);
                    dst8[offset + 1] = Mathf.Clamp01(self.bombWTimeLeft / 4f);
                    dst8[offset + 2] = self.bombWActive ? 1f : (self.phase == LanePhase.BarricadeRun ? 0.7f : 0f);
                    break;
            }

            dst8[offset + 3] = Mathf.Clamp01((self.shieldHp / Mathf.Max(1f, self.maxHp)) * 2f + self.damageReduction + self.tenacity * 0.5f);

            int ownOrbsOrIllusions = 0;
            int nearbyHostileThreat = 0;
            float maxEnemyStatus = 0f;
            if (view != null)
            {
                for (int i = 0; i < view.VisibleOrbs.Count; i++)
                {
                    if (view.VisibleOrbs[i].ownerHeroId == self.id) ownOrbsOrIllusions++;
                }
                for (int i = 0; i < view.VisibleEnemies.Count; i++)
                {
                    HeroSnap e = view.VisibleEnemies[i];
                    float dSq = (e.x - self.x) * (e.x - self.x) + (e.y - self.y) * (e.y - self.y);
                    if (dSq <= 225f)
                    {
                        float st = Mathf.Clamp01((e.curseStacks + e.heatStacks + e.laserStacks) / 6f);
                        if (st > maxEnemyStatus) maxEnemyStatus = st;
                        if (e.activeOwnedBombCount > 0) nearbyHostileThreat++;
                    }
                }
                if (self.heroId == LaneHeroId.BombPlanter)
                {
                    for (int bi = 0; bi < view.AlliedBombs.Count; bi++)
                    {
                        if (view.AlliedBombs[bi].planterHeroId == self.id) nearbyHostileThreat++;
                    }
                }
            }
            dst8[offset + 4] = Mathf.Clamp01(ownOrbsOrIllusions / 3f);
            dst8[offset + 5] = Mathf.Clamp01(nearbyHostileThreat / 4f);
            dst8[offset + 6] = maxEnemyStatus;
            dst8[offset + 7] = self.resourceKind == HeroResourceKind.Mana && self.maxMana > 0.1f
                ? Mathf.Clamp01(self.mana / self.maxMana)
                : Mathf.Clamp01((self.healPower - 0.8f) * 0.5f + self.lifesteal);
        }

        public static ItemAiDescriptor BuildItemDescriptor(int itemId, bool isStandardMode)
        {
            if (!LaneItems.TryGet(itemId, out LaneItemDef def, isStandardMode))
            {
                return default;
            }
            return new ItemAiDescriptor
            {
                itemId = def.Id,
                cost = def.Cost,
                category = def.Category,
                isApproved = def.IsApproved,
                recipeDepth = def.HasRecipe ? (def.IsAdvancedOrCapstone ? 2 : 1) : 0,
                grantsHp = def.AddMaxHp > 0f || def.AddRegen > 0f,
                grantsAd = def.AddAttackDamage > 0f,
                grantsAs = def.AddAttackSpeed > 0f,
                grantsAh = def.AddAbilityHaste > 0f,
                grantsResist = def.AddArmor > 0f || def.AddMagicResist > 0f,
                grantsMs = def.AddMoveSpeed > 0f,
                grantsManaOrRcr = def.AddMaxMana > 0f || def.AddManaRegen > 0f || def.AddPercentManaRegen > 0f || def.AddResourceCostReduction > 0f,
                grantsAttr = def.AddStrength > 0f || def.AddAgility > 0f || def.AddIntelligence > 0f,
                grantsHealPower = def.AddHealPower > 0f || def.AddAlliedAuraRegen > 0f,
                passiveFlags = (ulong)def.PassiveFlags,
            };
        }

        public static float GetBasicRange(LaneHeroId heroId, LaneTuning t)
        {
            if (t == null) t = new LaneTuning();
            switch (heroId)
            {
                case LaneHeroId.Miravel: return t.luisBasicRange;
                case LaneHeroId.Swordsman: return t.swordsmanBasicRange;
                case LaneHeroId.LaserShooter: return t.laserBasicRange;
                case LaneHeroId.AllPassive: return t.allPassiveBasicRange;
                case LaneHeroId.BombPlanter: return t.bombPlanterBasicRange;
                default: return 2.2f;
            }
        }

        public static MechanicArchetypeFlags GetArchetypeFlags(LaneHeroId heroId)
        {
            switch (heroId)
            {
                case LaneHeroId.Ogre: return MechanicArchetypeFlags.TitanCombo;
                case LaneHeroId.Miravel: return MechanicArchetypeFlags.OwnerOrbs;
                case LaneHeroId.Swordsman: return MechanicArchetypeFlags.TwinBlade;
                case LaneHeroId.LaserShooter: return MechanicArchetypeFlags.ChainStacks;
                case LaneHeroId.AllPassive: return MechanicArchetypeFlags.PassiveStacksAwakening;
                case LaneHeroId.BombPlanter: return MechanicArchetypeFlags.DelayedBombs | MechanicArchetypeFlags.WallPhase;
                default: return MechanicArchetypeFlags.None;
            }
        }

        private static void PopulateAbilities(HeroAiDescriptor d, HeroSnap s, LaneTuning t)
        {
            bool isAllPassive = s.heroId == LaneHeroId.AllPassive;
            bool resFree = s.resourceKind == HeroResourceKind.None;

            d.abilities[0] = new AbilityAiDescriptor
            {
                slot = LaneAbilitySlot.Q,
                rank = s.rankQ,
                cooldownRemaining = s.cdQ,
                cooldownMax = s.maxCdQ,
                resourceCost = s.costQ,
                range = s.heroId == LaneHeroId.Ogre ? t.ogreQRange : (s.heroId == LaneHeroId.LaserShooter ? t.laserQMaxRange : (s.heroId == LaneHeroId.Swordsman ? t.swordsmanQRange : (s.heroId == LaneHeroId.BombPlanter ? t.bombQCastRange : 0f))),
                isPassive = isAllPassive || s.heroId == LaneHeroId.Miravel,
                isReady = !isAllPassive && s.rankQ > 0 && s.cdQ <= 0.1f && (resFree || s.mana >= s.costQ),
                appliesCc = s.heroId == LaneHeroId.Ogre || s.heroId == LaneHeroId.Swordsman || s.heroId == LaneHeroId.BombPlanter,
                isMobility = s.heroId == LaneHeroId.BombPlanter,
                targetingKind = isAllPassive ? AbilityTargetingKind.PassiveOnly : (s.heroId == LaneHeroId.BombPlanter ? AbilityTargetingKind.Unit : AbilityTargetingKind.Direction),
            };
            d.abilities[1] = new AbilityAiDescriptor
            {
                slot = LaneAbilitySlot.W,
                rank = s.rankW,
                cooldownRemaining = s.cdW,
                cooldownMax = s.maxCdW,
                resourceCost = s.costW,
                range = s.heroId == LaneHeroId.BombPlanter ? t.bombWMaxCorridorReach : (s.heroId == LaneHeroId.Ogre ? 3.5f : 6.0f),
                areaRadius = s.heroId == LaneHeroId.AllPassive ? s.passiveWActiveRadius : 2.5f,
                isPassive = isAllPassive || s.heroId == LaneHeroId.Swordsman,
                isReady = !isAllPassive && s.rankW > 0 && s.cdW <= 0.1f && (resFree || s.mana >= s.costW),
                appliesCc = s.heroId == LaneHeroId.Ogre || s.heroId == LaneHeroId.LaserShooter,
                isMobility = s.heroId == LaneHeroId.BombPlanter,
                targetingKind = isAllPassive ? AbilityTargetingKind.PassiveOnly : (s.heroId == LaneHeroId.BombPlanter ? AbilityTargetingKind.WallPhase : AbilityTargetingKind.Self),
            };
            d.abilities[2] = new AbilityAiDescriptor
            {
                slot = LaneAbilitySlot.E,
                rank = s.rankE,
                cooldownRemaining = s.cdE,
                cooldownMax = s.maxCdE,
                resourceCost = s.costE,
                range = s.heroId == LaneHeroId.Ogre ? 3.0f : (s.heroId == LaneHeroId.Miravel ? t.luisRRange : (s.heroId == LaneHeroId.LaserShooter ? t.laserEStepBack : 2.0f)),
                areaRadius = s.heroId == LaneHeroId.BombPlanter ? s.bombERadius : 2.5f,
                isPassive = isAllPassive || s.heroId == LaneHeroId.Swordsman,
                isReady = !isAllPassive && s.rankE > 0 && s.cdE <= 0.1f && (resFree || s.mana >= s.costE),
                appliesCc = s.heroId == LaneHeroId.Ogre || s.heroId == LaneHeroId.LaserShooter,
                isMobility = s.heroId == LaneHeroId.LaserShooter,
                targetingKind = isAllPassive ? AbilityTargetingKind.PassiveOnly : (s.heroId == LaneHeroId.Miravel ? AbilityTargetingKind.Unit : AbilityTargetingKind.Self),
            };
            d.abilities[3] = new AbilityAiDescriptor
            {
                slot = LaneAbilitySlot.R,
                rank = s.rankR,
                cooldownRemaining = s.cdR,
                cooldownMax = s.maxCdR,
                resourceCost = s.costR,
                range = s.heroId == LaneHeroId.Swordsman ? t.swordsmanRRange : (s.heroId == LaneHeroId.LaserShooter ? t.laserRRange : 6.0f),
                isPassive = isAllPassive,
                isReady = !isAllPassive && s.rankR > 0 && s.cdR <= 0.1f && (resFree || s.mana >= s.costR),
                appliesCc = s.heroId == LaneHeroId.Miravel,
                isMobility = s.heroId == LaneHeroId.Swordsman || s.heroId == LaneHeroId.BombPlanter,
                targetingKind = isAllPassive ? AbilityTargetingKind.PassiveOnly : (s.heroId == LaneHeroId.Miravel || s.heroId == LaneHeroId.Ogre || s.heroId == LaneHeroId.LaserShooter ? AbilityTargetingKind.Channel : AbilityTargetingKind.Direction),
            };
        }
    }
}
