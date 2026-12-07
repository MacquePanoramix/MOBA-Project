using System;
using UnityEngine;

namespace Moba.LaneSlice
{
    /// <summary>
    /// Configurable experimental balance profile (Stage 1 of v0.5.0).
    /// Keeps approved hero/item mechanics & curve types invariant while isolating
    /// provisional per-stat growth scales, item-only Move Speed diminishing returns,
    /// tiered structure budgets, catapult anti-structure power, and monster time scaling.
    /// Zero universal STR/AGI/INT bonuses are ever applied here.
    /// </summary>
    [Serializable]
    public sealed class LaneBalanceProfile
    {
        public string profileId = "quick_legacy";

        // 1. Separated Standard per-level natural stat growth (relative to each hero's raw per-level rate)
        public bool useSeparatedStandardGrowth;
        public float hpGrowthScale = 1.0f;
        public float adGrowthScale = 1.0f;
        public float armorGrowthScale = 1.0f;
        public float mrGrowthScale = 1.0f;
        public float hpRegenGrowthScale = 1.0f;
        public float asGrowthScale = 1.0f;
        public float manaGrowthScale = 1.0f;
        public float manaRegenGrowthScale = 1.0f;

        // 2. Item-only Movement Speed diminishing returns (excludes innate speed & ability-generated speed)
        public bool useItemMoveSpeedDiminishing;
        public float itemMoveSpeedCurveK = 0.50f;
        public bool useStandardItemMoveSpeedOverrides;
        public StatFormula standardSlipperyTricksterFormula = new StatFormula(0.35f, 0f, ScalingCurve.Diminishing, 0.85f, 60f, 0f, 0f);
        public StatFormula standardMomentumGreavesFormula = new StatFormula(0.22f, 0f, ScalingCurve.Diminishing, 0.35f, 45f, 0f, 0f);

        // 3. Tiered structure budgets & catapult specialization
        public bool useTieredStructures;
        public float t1Hp = 2800f;
        public float t1Damage = 90f;
        public float t1Armor = 30f;
        public float t2Hp = 3600f;
        public float t2Damage = 135f;
        public float t2Armor = 40f;
        public float t3Hp = 4400f;
        public float t3Damage = 180f;
        public float t3Armor = 50f;
        public float t4Hp = 4800f;
        public float t4Damage = 220f;
        public float t4Armor = 60f;
        public float barracksHp = 3200f;
        public float barracksArmor = 45f;
        public float coreHp = 7000f;
        public float coreArmor = 55f;
        public float towerDamagePerMin;
        public float catapultStructureDamageMult = 1.0f;

        // 4. Linear spawn-time jungle monster & objective scaling (applied only on spawn)
        public bool useMonsterTimeScaling;
        public float monsterHpGrowthPerMin = 0.015f;
        public float monsterDmgGrowthPerMin = 0.010f;
        public float monsterRewardGrowthPerMin;
        public float wandererHpGrowthPerMin = 0.015f;
        public float majorObjDmgGrowthPerMin = 0.010f;

        // 5. v0.6.0 Stage 3 Provisional Experimental Trials (explicitly OFF in QuickTestingLegacy)
        public bool enableTowerPlating;
        public int towerPlateCount = 5;
        public float towerPlateGold = 125f;
        public float towerPlateFallTimeSec = 840f;
        public float towerPlateBulwarkArmorPerMissing = 22f;
        public float towerPlateNearbyArmorPerExtraHero = 20f;
        public bool enableComebackXp;
        public int comebackXpLevelGapMin = 2;
        public float comebackXpPerLevelBonus = 0.10f;
        public float comebackXpMaxBonus = 0.35f;
        public float jungleFirstSpawnSeconds = 60.0f;

        /// <summary>
        /// Approved item-only diminishing return curve:
        /// Effective = 2k * (sqrt(1 + rawItemBonus / k) - 1).
        /// Applied strictly to aggregated item flat+passive MS, never to innate hero MS or ability MS.
        /// </summary>
        public static float EffectiveItemMoveSpeed(float rawItemBonus, float curveK)
        {
            if (rawItemBonus <= 0f) return 0f;
            if (curveK <= 0.0001f) return rawItemBonus;
            return 2f * curveK * (Mathf.Sqrt(1f + rawItemBonus / curveK) - 1f);
        }

        public static LaneBalanceProfile QuickTestingLegacy()
        {
            return new LaneBalanceProfile
            {
                profileId = "quick_legacy",
                useSeparatedStandardGrowth = false,
                useItemMoveSpeedDiminishing = false,
                useStandardItemMoveSpeedOverrides = false,
                useTieredStructures = false,
                catapultStructureDamageMult = 1.0f,
                useMonsterTimeScaling = false,
                enableTowerPlating = false,
                enableComebackXp = false,
                jungleFirstSpawnSeconds = 60.0f,
            };
        }

        public static LaneBalanceProfile StandardV041Legacy()
        {
            return new LaneBalanceProfile
            {
                profileId = "std_v041_legacy",
                useSeparatedStandardGrowth = false,
                useItemMoveSpeedDiminishing = false,
                useStandardItemMoveSpeedOverrides = false,
                useTieredStructures = false,
                catapultStructureDamageMult = 1.0f,
                useMonsterTimeScaling = false,
                enableTowerPlating = false,
                enableComebackXp = false,
                jungleFirstSpawnSeconds = 60.0f,
            };
        }

        public static LaneBalanceProfile StandardV050Default()
        {
            return new LaneBalanceProfile
            {
                profileId = "std_v050_exp_default",
                useSeparatedStandardGrowth = true,
                hpGrowthScale = 1.75f,
                adGrowthScale = 1.00f,
                armorGrowthScale = 1.00f,
                mrGrowthScale = 1.00f,
                hpRegenGrowthScale = 1.00f,
                asGrowthScale = 1.00f,
                manaGrowthScale = 0.75f,
                manaRegenGrowthScale = 0.65f,
                useItemMoveSpeedDiminishing = true,
                itemMoveSpeedCurveK = 0.50f,
                useStandardItemMoveSpeedOverrides = true,
                useTieredStructures = true,
                t1Hp = 2800f,
                t1Damage = 90f,
                t1Armor = 30f,
                t2Hp = 3600f,
                t2Damage = 135f,
                t2Armor = 40f,
                t3Hp = 4400f,
                t3Damage = 180f,
                t3Armor = 50f,
                t4Hp = 4800f,
                t4Damage = 220f,
                t4Armor = 60f,
                barracksHp = 3200f,
                barracksArmor = 45f,
                coreHp = 7000f,
                coreArmor = 55f,
                towerDamagePerMin = 1.0f,
                catapultStructureDamageMult = 1.65f,
                useMonsterTimeScaling = true,
                monsterHpGrowthPerMin = 0.015f,
                monsterDmgGrowthPerMin = 0.010f,
                monsterRewardGrowthPerMin = 0f,
                wandererHpGrowthPerMin = 0.015f,
                majorObjDmgGrowthPerMin = 0.010f,
                enableTowerPlating = true,
                towerPlateCount = 5,
                towerPlateGold = 125f,
                towerPlateFallTimeSec = 840f,
                towerPlateBulwarkArmorPerMissing = 22f,
                towerPlateNearbyArmorPerExtraHero = 20f,
                enableComebackXp = true,
                comebackXpLevelGapMin = 2,
                comebackXpPerLevelBonus = 0.10f,
                comebackXpMaxBonus = 0.35f,
                jungleFirstSpawnSeconds = 60.0f,
            };
        }

        public static LaneBalanceProfile StandardV050Hp150()
        {
            LaneBalanceProfile p = StandardV050Default();
            p.profileId = "std_v050_hp150";
            p.hpGrowthScale = 1.50f;
            return p;
        }

        public static LaneBalanceProfile StandardV050Hp200Ad125()
        {
            LaneBalanceProfile p = StandardV050Default();
            p.profileId = "std_v050_hp200_ad125";
            p.hpGrowthScale = 2.00f;
            p.adGrowthScale = 1.25f;
            return p;
        }
    }
}
