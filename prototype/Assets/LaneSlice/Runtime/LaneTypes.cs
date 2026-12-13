using System;
using System.Collections.Generic;
using UnityEngine;

namespace Moba.LaneSlice
{
    public enum LaneTeam : byte
    {
        Blue = 0,
        Red = 1,
    }

    public enum LaneHeroId : byte
    {
        Ogre = 0,
        Miravel = 1,
        Swordsman = 2,
        LaserShooter = 3,
        AllPassive = 4,
        BombPlanter = 5,
    }

    public enum LaneOrderKind : byte
    {
        None = 0,
        Stop = 1,
        Move = 2,
        AttackMove = 3,
        AttackHero = 4,
        AttackMinion = 5,
        AttackTower = 6,
        CastQ = 7,
        CastW = 8,
        CastE = 9,
        CastR = 10,
        LevelAbility = 11,
        BuyItem = 12,
        SellItem = 13,
        BuyItemSmart = 14,
        DestroyTree = 15,
        RegrowTrees = 16,
        SetSpeedPreset = 17,
        Recall = 18,
        UndoShop = 19,
        PlaceObserverWard = 20,
        PlaceSentryWard = 21,
        AttackMonster = 22,
        AttackWard = 23,
        DevGrantGold = 24,
        DevGrantXp = 25,
        DevResetCooldowns = 26,
        DevSpawnWave = 27,
        DevSpawnObjective = 28,
        TimingCheck = 29,
    }

    public enum LaneStructureKind : byte
    {
        OuterTower = 0,
        InnerTower = 1,
        BaseTower = 2,
        Barracks = 3,
        CoreTower = 4,
        Core = 5,
    }

    public enum LanePhase : byte
    {
        Idle = 0,
        Windup = 1,
        Recover = 2,
        Casting = 3,
        Channeling = 4,
        ComboSeq = 5,
        ExecuteDash = 6,
        Dead = 7,
        Recalling = 8,
        BarricadeRun = 9,
    }

    public enum LaneAbilitySlot : byte
    {
        None = 0,
        Q = 1,
        W = 2,
        E = 3,
        R = 4,
    }

    public enum LaneProjKind : byte
    {
        LuisBolt = 0,
        MinionBolt = 1,
        TowerShell = 2,
        CatapultBoulder = 3,
        MonsterBolt = 5,
    }

    public enum MinionKind : byte
    {
        Melee = 0,
        Ranged = 1,
        Catapult = 2,
    }

    public enum LaneEventKind : byte
    {
        None = 0,
        AttackMoveRing = 1,
        LuisBasicShot = 2,
        SwordsmanSlash = 3,
        OgreSlam = 4,
        OgreSweep = 5,
        OgreStomp = 6,
        OgreStrike = 7,
        LuisOrbSpawn = 8,
        LuisOrbPulse = 9,
        LuisOrbDeny = 10,
        LuisIllusionCast = 11,
        LuisCurseProc = 12,
        SwordsmanQSlash = 13,
        SwordsmanWHeal = 14,
        SwordsmanEProc = 15,
        SwordsmanRSlash = 16,
        TowerShot = 17,
        MinionShot = 18,
        LevelUp = 19,
        Purchase = 20,
        KillBanner = 21,
        CcBlocked = 22,
        TowerAggro = 23,
        LaserChain = 24,
        LaserBeam = 25,
        LaserShock = 26,
        LaserDecoy = 27,
        LaserGoldBonus = 28,
        OgreQShockwave = 29,
        InsufficientMana = 30,
        BananaCrescent = 31,
        RecallComplete = 32,
        FountainLaser = 33,
        WardPlaced = 34,
        WardDestroyed = 35,
        MonsterSlain = 36,
        RiverWandererNotice = 37,
        MajorObjectiveSpawned = 38,
        MajorObjectiveKilled = 39,
        MajorObjectiveCaptured = 40,
        PassiveBuffActivate = 41,
        PassiveBurnPulse = 42,
        PassiveAwakening = 43,
        AllPassiveBasicPunch = 44,
        BombPlant = 45,
        BombDetonate = 46,
        BombDefuse = 47,
        BombFarmExplosion = 48,
        BombQPush = 49,
        BombWJump = 50,
        BarricadePlaced = 51,
        TimingCheckResult = 52,
        MinionMeleeStrike = 53,
        RecallInterrupted = 54,
        ObjectiveBlessingAnnounced = 55,
        ObjectiveBlessingClaimed = 56,
        TowerPlateBroken = 57,
    }

    public enum TimingCheckKind : byte
    {
        PlanterBarricade = 0,
        EnemyCrossBarricade = 1,
    }

    public enum HeroResourceKind : byte
    {
        None = 0,
        Mana = 1,
    }

    public enum ResourceCostMode : byte
    {
        None = 0,
        Flat = 1,
        PercentMax = 2,
        PercentCurrent = 3,
        ContinuousPerSecond = 4,
    }

    [Serializable]
    public struct AbilityResourceSpec
    {
        public HeroResourceKind ResourceKind;
        public ResourceCostMode Mode;
        public float BaseCost;
        public float PerRankCost;
        public bool UsesCostReduction;

        public AbilityResourceSpec(
            HeroResourceKind resourceKind,
            ResourceCostMode mode,
            float baseCost,
            float perRankCost = 0f,
            bool usesCostReduction = true)
        {
            ResourceKind = resourceKind;
            Mode = mode;
            BaseCost = baseCost;
            PerRankCost = perRankCost;
            UsesCostReduction = usesCostReduction;
        }

        public float EvaluateRawCost(int rank, float maxResource, float currentResource)
        {
            if (ResourceKind == HeroResourceKind.None || Mode == ResourceCostMode.None) return 0f;
            float ranked = Mathf.Max(0f, BaseCost + PerRankCost * Mathf.Max(0, rank - 1));
            switch (Mode)
            {
                case ResourceCostMode.Flat:
                case ResourceCostMode.ContinuousPerSecond:
                    return ranked;
                case ResourceCostMode.PercentMax:
                    return Mathf.Max(0f, maxResource) * ranked;
                case ResourceCostMode.PercentCurrent:
                    return Mathf.Max(0f, currentResource) * ranked;
                default:
                    return 0f;
            }
        }

        public float EvaluateEffectiveCost(int rank, float maxResource, float currentResource, float rcrFraction)
        {
            float raw = EvaluateRawCost(rank, maxResource, currentResource);
            if (raw <= 0f) return 0f;
            float mult = UsesCostReduction ? (1f - Mathf.Clamp(rcrFraction, 0f, 0.99f)) : 1f;
            return raw * mult;
        }
    }

    public enum LaneTargetKind : byte
    {
        None = 0,
        Hero = 1,
        Minion = 2,
        Tower = 3,
        Monster = 4,
        Ward = 5,
    }

    public enum ScalingCurve : byte
    {
        Linear = 0,
        Diminishing = 1,
        UnboundedSqrt = 2,
    }

    [Flags]
    public enum DamageFlags : byte
    {
        None = 0,
        BasicOrMinion = 1 << 0,
        OnHit = 1 << 1,
        DamageOverTime = 1 << 2,
        DeferredPayout = 1 << 3,
    }

    public enum HealSourceKind : byte
    {
        AbilityOrItem = 0,
        NaturalRegen = 1,
        Fountain = 2,
        LingeringRestoration = 3,
    }

    /// <summary>
    /// Configurable per-property scaling formula supporting linear growth, bounded hyperbolic
    /// diminishing returns, or unbounded square-root diminishing returns.
    /// Used independently by abilities and item passives on conventional stats or Str/Agi/Int.
    /// </summary>
    [Serializable]
    public struct StatFormula
    {
        public float baseValue;
        public float perRank;
        public ScalingCurve curve;
        public float coeffOrMaxBonus;
        public float halfPoint;
        public float minValue;
        public float maxValue;

        public StatFormula(
            float baseValue,
            float perRank,
            ScalingCurve curve,
            float coeffOrMaxBonus,
            float halfPoint = 0f,
            float minValue = 0f,
            float maxValue = 0f)
        {
            this.baseValue = baseValue;
            this.perRank = perRank;
            this.curve = curve;
            this.coeffOrMaxBonus = coeffOrMaxBonus;
            this.halfPoint = halfPoint;
            this.minValue = minValue;
            this.maxValue = maxValue;
        }

        public float EvaluateBonusAt(float statValue)
        {
            float s = Mathf.Max(0f, statValue);
            switch (curve)
            {
                case ScalingCurve.Linear:
                    return coeffOrMaxBonus * s;
                case ScalingCurve.UnboundedSqrt:
                    return (s > 0f && halfPoint > 0f)
                        ? coeffOrMaxBonus * (Mathf.Sqrt(1f + halfPoint * s) - 1f)
                        : 0f;
                default: // ScalingCurve.Diminishing (Bounded Hyperbolic)
                    return (s > 0f && halfPoint > 0f)
                        ? coeffOrMaxBonus * (s / (s + halfPoint))
                        : 0f;
            }
        }

        public float Evaluate(int rank, float statValue)
        {
            float baseTotal = baseValue + perRank * Mathf.Max(0, rank - 1);
            float result = baseTotal + EvaluateBonusAt(statValue);
            if (result < minValue) result = minValue;
            return result;
        }

        public string CurveLabel()
        {
            switch (curve)
            {
                case ScalingCurve.Linear: return "Linear";
                case ScalingCurve.UnboundedSqrt: return "Unbounded diminishing";
                default: return "Bounded diminishing";
            }
        }
    }

    public static class LaneNames
    {
        public static string ShortName(LaneHeroId hero)
        {
            switch (hero)
            {
                case LaneHeroId.Ogre: return "Ogre";
                case LaneHeroId.Miravel: return "Miravel";
                case LaneHeroId.Swordsman: return "Swordsman";
                case LaneHeroId.LaserShooter: return "Laser";
                case LaneHeroId.AllPassive: return "All-Passive";
                case LaneHeroId.BombPlanter: return "Bomber";
                default: return hero.ToString();
            }
        }

        public static string DisplayName(LaneHeroId hero)
        {
            switch (hero)
            {
                case LaneHeroId.Ogre: return "Ogre";
                case LaneHeroId.Miravel: return "Miravel (Hero Luís)";
                case LaneHeroId.Swordsman: return "Old Man Swordsman";
                case LaneHeroId.LaserShooter: return "Chain Laser Shooter";
                case LaneHeroId.AllPassive: return "All-Passive Hero";
                case LaneHeroId.BombPlanter: return "Bomb Planter";
                default: return hero.ToString();
            }
        }

        public static string RoleSummary(LaneHeroId hero)
        {
            switch (hero)
            {
                case LaneHeroId.Ogre:
                    return "No basics • CC-immune casts • AGI=Windup (sqrt), AS=Recovery • Q Dual-Zone Slam • W Sqrt Knockback • R Size+Combos";
                case LaneHeroId.Miravel:
                    return "Ranged staff • HealPower=Aura/Orbs/R Amp, INT=Radii/Curse • Negative-Regen Aura • W Decoy • R Sanctum";
                case LaneHeroId.Swordsman:
                    return "Twin-Blade (Light 1st->W Resist Stacks, Heavy 2nd->E %HP Heal) • Q Slow Arc • R Execute Dash";
                case LaneHeroId.LaserShooter:
                    return "Ranged Laser • Unlimited Bounces + Stacks • Q INT-Speed Beam • W Bounded/Sqrt Overlapping Slow • E Step-Back Decoy • R Moving Beam";
                case LaneHeroId.AllPassive:
                    return "Resourceless Melee Fighter • 4 Passive Buffs → Awakened State";
                case LaneHeroId.BombPlanter:
                    return "Mana Tech • 30s Delayed Bombs & Chain Farm • Q Mutual Push • W Free Wall Hop • E Item-HP Provoke • R Barricades";
                default:
                    return string.Empty;
            }
        }
    }

    // Item definitions, catalog, and duplicate-aware recipe resolution live in LaneItems.cs.

    /// <summary>
    /// Editable prototype combat, wave, tower, and multi-dimensional scaling placeholders.
    /// Str/Agi/Int confer zero inherent bonuses; only properties referencing them via StatFormula scale.
    /// </summary>
    [Serializable]
    public sealed class LaneTuning
    {
        public float tickHz = 30f;

        // Match Ruleset & Standard v0.4.0 Dials (defaults preserve accelerated Quick Testing WoodlandLane)
        public MatchModeId matchMode = MatchModeId.QuickTesting_WoodlandLane;
        public bool isStandardMode = false;
        public bool outerTowerEndsMatch = true;
        public float referenceMoveSpeed = 3.8875f;
        public int maxBasicRank = 3;
        public int maxUltRank = 2;
        public float motorAcceleration = 26f;
        public float motorDeceleration = 32f;
        public float elevationVisionBonus = 0.10f;
        public float treeRegrowthSeconds = 300f;
        public float fountainHealPctPerSec = 0.10f;
        public float fountainManaPctPerSec = 0.15f;
        public float fountainDepartureBonusRatio = 0.35f;
        public float fountainDepartureDuration = 7.0f;
        public float fountainDepartureCooldown = 20.0f;
        public float recallChannelSeconds = 10f;
        public float openingPrepSeconds = 60f;
        public float gateOpenSeconds = 30f;

        // Lane geometry
        public float laneHalfLength = 24f;
        public float laneHalfWidth = 8.2f;
        public float fountainRadius = 3.2f;
        public Vector2 blueFountainPos = new Vector2(-21.2f, 0f);
        public Vector2 redFountainPos = new Vector2(21.2f, 0f);
        public Vector2 blueSpawnPos = new Vector2(-19.8f, 0f);
        public Vector2 redSpawnPos = new Vector2(19.8f, 0f);
        public Vector2 blueTowerPos = new Vector2(-11.2f, 0f);
        public Vector2 redTowerPos = new Vector2(11.2f, 0f);

        // Combat & Attack-Move ergonomics
        public float basicMotionBuffer = 1.15f;
        public float attackMoveScanRadius = 4.5f;

        // Waves, towers, leveling, shop
        public int maxLevel = 6;
        public int ultMinLevel = 4;
        public int startingGold = 500;
        public float passiveGoldPerSecond = 2.0f;
        public float waveFirstSpawnDelay = 2.5f;
        public float waveInterval = 26f;
        public int meleeCreepsPerWave = 3;
        public int rangedCreepsPerWave = 1;
        public float minionMaxHpMelee = 240f;
        public float minionMaxHpRanged = 155f;
        public float minionSpeed = 2.6f;
        public float minionMeleeDamage = 14f;
        public float minionRangedDamage = 18f;
        public float minionMeleeRange = 1.35f;
        public float minionRangedRange = 4.6f;
        public float minionGoldMelee = 22f;
        public float minionGoldRanged = 28f;
        public float minionXpMelee = 44f;
        public float minionXpRanged = 54f;
        public float minionXpRadius = 12.0f;

        public float towerMaxHp = 1350f;
        public float towerRadius = 1.05f;
        public float towerAttackRange = 6.9f;
        public float towerAttackDamage = 68f;
        public float towerAttackInterval = 1.15f;
        public float towerProjectileSpeed = 14f;
        public float towerArmor = 18f;

        public float fountainHealPerSec = 42f;
        public float heroKillGold = 210f;
        public float heroKillXp = 175f;
        public float baseRespawnSeconds = 6.5f;
        public float respawnPerLevelSeconds = 1.4f;

        // Hero base mobility (designer tuned)
        public float ogreSpeed = 3.75f;
        public float ogreTurnRate = 270f;
        public float luisSpeed = 4.35f;
        public float luisTurnRate = 540f;
        public float swordsmanSpeed = 3.45f;
        public float swordsmanTurnRate = 480f;

        // Global Attack Speed (v0.2.8 unbounded diminishing returns: EffectiveAS = sqrt(1 + k * BonusAS))
        public float attackSpeedCurveK = 2.4f;

        public static float EffectiveAttackSpeed(float bonusAs, float curveK)
        {
            return Mathf.Sqrt(1f + Mathf.Max(0f, curveK) * Mathf.Max(0f, bonusAs));
        }

        // Ogre Base Timings & v0.2.8 Scaling (AD=Dmg, AGI=Windup Speed [sqrt], AS=Recovery Speed [sqrt], STR=Outer Q/Stun/KB/E Radius/R Size)
        public float ogreQWindup = 0.88f;
        public float ogreQRecover = 0.36f;
        public float ogreQRange = 4.7f;
        public float ogreQWidth = 0.95f;
        public float ogreQOuterDamageRatio = 0.55f;
        public float ogreQCooldown = 6.8f;

        public float ogreWWindup = 0.72f;
        public float ogreWRecover = 0.30f;
        public float ogreWRange = 3.0f;
        public float ogreWArcCos = 0.15f;
        public float ogreWCooldown = 6.2f;

        public float ogreEWindup = 0.62f;
        public float ogreERecover = 0.32f;
        public float ogreERadius = 2.35f;
        public float ogreECooldown = 8.5f;

        public float ogreRChannelDuration = 2.0f;
        public float ogreRDamageReduction = 0.65f;
        public float ogreRScaleBonus = 1.22f;
        public int ogreRMaxStrikes = 4;
        public float ogreRLungeDistance = 1.35f;
        public float ogreRFastWindup = 0.36f;
        public float ogreRFinalWindup = 0.62f;
        public float ogreRStrikeFollowthrough = 0.10f;
        public float ogreRPostComboRecover = 0.28f;
        public float ogreRFinalCritMultiplier = 1.85f;
        public float ogreRCooldown = 28f;

        // v0.2.8 Split Ogre Animation Speed Formulas + Dual-Zone Q / Sqrt W / STR E & R Size
        public StatFormula ogreWindupSpeedFormula = new StatFormula(1.0f, 0f, ScalingCurve.UnboundedSqrt, 1.0f, 0.022f, 1.0f, 0f);
        public StatFormula ogreQDamageFormula = new StatFormula(55f, 18f, ScalingCurve.Linear, 1.35f);
        public StatFormula ogreQStunFormula = new StatFormula(1.05f, 0.15f, ScalingCurve.Diminishing, 0.85f, 50f, 0.5f, 0f);
        public StatFormula ogreQOuterWidthFormula = new StatFormula(0.65f, 0.10f, ScalingCurve.Diminishing, 1.45f, 55f, 0.20f, 0f);
        public StatFormula ogreWDamageFormula = new StatFormula(40f, 15f, ScalingCurve.Linear, 1.05f);
        public StatFormula ogreWKnockbackFormula = new StatFormula(2.4f, 0.25f, ScalingCurve.UnboundedSqrt, 2.8f, 0.04f, 1.0f, 0f);
        public StatFormula ogreEDamageFormula = new StatFormula(48f, 16f, ScalingCurve.Linear, 1.15f);
        public StatFormula ogreEStunFormula = new StatFormula(0.95f, 0.12f, ScalingCurve.Diminishing, 0.65f, 50f, 0.5f, 0f);
        public StatFormula ogreERadiusFormula = new StatFormula(2.35f, 0f, ScalingCurve.Diminishing, 1.55f, 55f, 1.2f, 0f);
        public StatFormula ogreRScaleFormula = new StatFormula(1.22f, 0.06f, ScalingCurve.Diminishing, 0.52f, 65f, 1.0f, 0f);

        // Open question policy flags (05_OPEN_QUESTIONS)
        public bool ogreImmuneDuringRecovery = true;
        public bool ogreRStacksCursePerStrike = false;
        public bool swordsmanDisplaceCancelsSecondHit = true;

        // Hero Luis (Miravel) Provisional Timings & Formulas (HealPower = Life/Drain/R Amp, INT = Aura/Orb/R Radii & Curse)
        public float luisBasicRange = 6.2f;
        public float luisBasicWindup = 0.26f;
        public float luisBasicRecover = 0.52f;
        public float luisBasicProjSpeed = 16.5f;

        public float luisAuraRadius = 7.2f;
        public StatFormula luisAuraRadiusFormula = new StatFormula(7.2f, 0f, ScalingCurve.Diminishing, 4.2f, 60f, 3.0f, 0f);
        public float luisAllyAuraRegenBase = 2.2f;
        public float luisEnemyAuraRegenPenaltyBase = 2.6f;
        public float luisTakedownHealPowerGain = 0.10f;

        public float luisOrbInterval = 8.0f;
        public float luisOrbDuration = 11.0f;
        public float luisOrbPickupRadius = 1.55f;
        public float luisOrbPulseRadius = 3.8f;
        public StatFormula luisOrbPulseRadiusFormula = new StatFormula(3.8f, 0f, ScalingCurve.Diminishing, 2.4f, 60f, 2.0f, 0f);

        public float luisWDuration = 3.2f;
        public float luisWIllusionDuration = 4.5f;
        public float luisWCooldown = 10.5f;

        public float luisEWardDuration = 4.5f;
        public float luisECurseBaseDuration = 4.2f;
        public float luisECurseBonusDuration = 1.2f;
        public float luisECooldown = 8.5f;

        public float luisRRange = 5.0f;
        public float luisRChannelDuration = 4.2f;
        public float luisRRadius = 4.2f;
        public StatFormula luisRRadiusFormula = new StatFormula(4.2f, 0f, ScalingCurve.Diminishing, 2.6f, 60f, 2.5f, 0f);
        public float luisRMaxSlow = 0.52f;
        public float luisRCooldown = 26f;

        public StatFormula luisOrbHealFormula = new StatFormula(68f, 20f, ScalingCurve.Linear, 0f);
        public StatFormula luisOrbDamageFormula = new StatFormula(62f, 18f, ScalingCurve.Linear, 0f);
        public StatFormula luisCurseDpsFormula = new StatFormula(22f, 8f, ScalingCurve.Linear, 0.65f);
        // Input to R HealAmp & Vuln is BONUS HealPower (healPower - 1.0) so 100% baseline matches rank base
        public StatFormula luisRHealAmpFormula = new StatFormula(0.25f, 0.05f, ScalingCurve.Diminishing, 0.45f, 0.80f, 0f, 0f);
        public StatFormula luisRVulnFormula = new StatFormula(0.28f, 0.06f, ScalingCurve.Diminishing, 0.42f, 0.80f, 0f, 0f);

        // Old Man Swordsman Provisional Timings & Formulas (W = Stance Temper on 1st Hit, E = Vital Draw on 2nd Hit)
        public float swordsmanBasicRange = 2.35f;
        public float swordsmanHit1Windup = 0.20f;
        public StatFormula swordsmanHit2DelayFormula = new StatFormula(0.40f, 0f, ScalingCurve.Diminishing, -0.14f, 45f, 0.24f, 0f);
        public float swordsmanBasicRecover = 0.46f;
        public float swordsmanHit1AdRatio = 0.48f;
        public float swordsmanHit2AdRatio = 0.76f;

        public StatFormula swordsmanQWindupFormula = new StatFormula(0.30f, 0f, ScalingCurve.Diminishing, -0.15f, 45f, 0.14f, 0f);
        public float swordsmanQRecover = 0.24f; // Fixed recovery — NOT reduced by AGI
        public float swordsmanQRange = 3.5f;
        public float swordsmanQArcCos = 0.35f;
        public float swordsmanQSlow = 0.40f;
        public float swordsmanQSlowDuration = 2.1f;
        public float swordsmanQCooldown = 5.5f;

        // New W: Stance Temper (activated by 1st Light Strike)
        public float swordsmanWStackGain = 8f;
        public float swordsmanWStackShred = 8f;
        public int swordsmanWMaxStacks = 6;
        public StatFormula swordsmanWBuffDurationFormula = new StatFormula(6.5f, 0f, ScalingCurve.Linear, 0.08f, 0f, 2f, 0f);
        public StatFormula swordsmanWDebuffDurationFormula = new StatFormula(6.5f, 0f, ScalingCurve.Linear, 0.08f, 0f, 2f, 0f);

        // New E: Vital Draw (activated by 2nd Heavy Strike)
        public float swordsmanEHealShare = 0.55f;
        public StatFormula swordsmanEPercentHpFormula = new StatFormula(0.045f, 0.014f, ScalingCurve.Diminishing, 0.065f, 60f, 0f, 0f);

        // R: Finishing Cross
        public StatFormula swordsmanRLookbackFormula = new StatFormula(10.0f, 0f, ScalingCurve.Linear, 0.16f, 0f, 3f, 0f);
        public float swordsmanRRange = 7.5f;
        public StatFormula swordsmanRDashSpeedFormula = new StatFormula(16.0f, 0f, ScalingCurve.Linear, 0.16f, 0f, 6f, 0f);
        public StatFormula swordsmanRExecuteFormula = new StatFormula(0.20f, 0.04f, ScalingCurve.Diminishing, 0.25f, 70f, 0.10f, 0f);
        public float swordsmanRCooldown = 22f;

        public StatFormula swordsmanQDamageFormula = new StatFormula(45f, 20f, ScalingCurve.Linear, 0.90f);
        public StatFormula swordsmanRDamageFormula = new StatFormula(95f, 40f, ScalingCurve.Linear, 1.35f);

        // Item Passives — Approved custom items & specialized components + retained provisional starters/utility
        public float kindredAuraRadius = 7.5f;
        public float cowardShieldMemorySeconds = 5.0f;
        public float cowardShieldMinSpeedRatio = 0.45f;
        public float cowardShieldRetreatDot = 0.45f;
        public float cowardShieldPursuitDot = -0.25f;
        public float cowardShieldCommitDelay = 0.15f;
        public float cowardShieldBuildupSeconds = 1.55f;
        public float cowardShieldGraceSeconds = 0.75f;
        public float cowardShieldMinGraceStreak = 0.40f;
        public float cowardShieldStopDecaySeconds = 1.90f;
        public float cowardShieldPursuitDecaySeconds = 0.85f;
        public StatFormula cowardShieldResistFormula = new StatFormula(20f, 0f, ScalingCurve.Linear, 0.85f, 0f, 0f, 0f);
        public float minerHatchetBonusDmg = 18f;
        public float woodlandSalveRegen = 4.5f;
        public float woodlandSalveOutOfCombat = 5.0f;
        public float brawlerBucklerBlock = 6f;
        public float grievousHealReduction = 0.35f;
        public float grievousDuration = 3.5f;
        public StatFormula momentumGreavesFormula = new StatFormula(0.45f, 0f, ScalingCurve.Diminishing, 0.65f, 45f, 0f, 0f);
        public StatFormula colossusShieldFormula = new StatFormula(65f, 0f, ScalingCurve.Linear, 2.00f, 0f, 0f, 0f);

        // New Approved Component & Advanced Item Passives (Provisional numbers, approved curves)
        public float bloodstoneMaxAmp = 0.14f;
        public StatFormula finalJudgmentFormula = new StatFormula(0.24f, 0f, ScalingCurve.Diminishing, 0.28f, 65f, 0f, 0f);
        public float lingeringRestorationShare = 0.28f;
        public float lingeringRestorationDuration = 3.5f;
        public StatFormula fountainOfLifeFormula = new StatFormula(0.28f, 0f, ScalingCurve.Diminishing, 0.55f, 0.65f, 0f, 0f);
        public int adaptiveScalesMaxStacks = 6;
        public float adaptiveScalesStackHalfPoint = 3.0f;
        public float adaptiveScalesHoldDuration = 3.5f;
        public float adaptiveScalesDecayStep = 1.2f;
        public StatFormula adaptiveScalesMaxResistFormula = new StatFormula(20f, 0f, ScalingCurve.Diminishing, 35f, 65f, 0f, 0f);
        public float primordialVitalityMaxRegen = 12.0f;
        public int draconicHeatMaxStacks = 8;
        public float draconicHeatHalfPoint = 4.0f;
        public float draconicHeatHoldDuration = 3.5f;
        public float draconicHeatDecayStep = 1.0f;
        public StatFormula dragonfireDpsFormula = new StatFormula(18f, 0f, ScalingCurve.Linear, 0.55f, 0f, 0f, 0f);
        public StatFormula moltenEdgeShredFormula = new StatFormula(14f, 0f, ScalingCurve.Diminishing, 26f, 65f, 0f, 0f);
        public StatFormula ancientVitalityDeferFractionFormula = new StatFormula(0.16f, 0f, ScalingCurve.Diminishing, 0.34f, 1800f, 0f, 0.70f);
        public StatFormula ancientVitalityDurationFormula = new StatFormula(2.4f, 0f, ScalingCurve.Diminishing, 2.6f, 80f, 0.5f, 0f);
        public float giantsMightAdPerMaxHp = 0.030f;
        public StatFormula immovableMountainFormula = new StatFormula(0f, 0f, ScalingCurve.Diminishing, 0.65f, 70f, 0f, 0.90f);
        public StatFormula bananaCrescentCoeffFormula = new StatFormula(0.28f, 0f, ScalingCurve.Diminishing, 0.52f, 70f, 0f, 0f);
        public StatFormula bananaCrescentRadiusFormula = new StatFormula(2.30f, 0f, ScalingCurve.Diminishing, 1.75f, 75f, 1.4f, 0f);
        public StatFormula slipperyTricksterBonusFormula = new StatFormula(0.70f, 0f, ScalingCurve.Diminishing, 1.80f, 60f, 0f, 0f);
        public float slipperyTricksterDuration = 2.2f;
        public float slipperyTricksterCooldown = 14.0f;
        public float firstStrikeInactivitySeconds = 3.0f;
        public StatFormula firstStrikeReductionFormula = new StatFormula(0.22f, 0f, ScalingCurve.Diminishing, 0.43f, 60f, 0f, 0.75f);
        public float firstStrikeMinRawWindup = 0.08f;
        public float firstStrikeMinFinalWindup = 0.065f;
        public float weightlessnessSlowReduction = 0.25f;

        // Chain Laser Shooter Provisional Timings & Formulas (v0.2.8 INT Q speed & W radius & R duration; W sqrt overlap slow; Animated E step)
        public float laserSpeed = 4.00f;
        public float laserTurnRate = 560f;
        public float laserBasicRange = 6.0f;
        public float laserBasicWindup = 0.22f;
        public float laserBasicRecover = 0.66f;
        public StatFormula laserChainRadiusFormula = new StatFormula(4.2f, 0f, ScalingCurve.Diminishing, 3.2f, 60f, 2.0f, 0f);
        public float laserChainDecay = 0.70f;
        public float laserChainMinRatio = 0.25f;
        public float laserStackDuration = 6.0f;
        public float laserStackHalfPoint = 8.0f;
        public StatFormula laserStackMaxAmpFormula = new StatFormula(0.45f, 0f, ScalingCurve.Diminishing, 0.45f, 60f, 0f, 0f);

        public float laserQStartRange = 1.2f;
        public float laserQMaxRange = 8.2f;
        public float laserQHalfWidth = 0.58f;
        public float laserQDuration = 0.88f;
        public float laserQCooldown = 7.2f;
        public float laserQMultiKillBonusGold = 12f;
        public bool laserQTracksCursor = false; // Open question 05_OPEN_QUESTIONS
        public StatFormula laserQDamageFormula = new StatFormula(44f, 18f, ScalingCurve.Linear, 1.05f);
        public StatFormula laserQSpeedFormula = new StatFormula(1.0f, 0f, ScalingCurve.UnboundedSqrt, 1.0f, 0.024f, 1.0f, 0f);

        public float laserWCastRange = 7.8f;
        public StatFormula laserWShockRadiusFormula = new StatFormula(2.40f, 0f, ScalingCurve.Diminishing, 1.85f, 60f, 1.0f, 0f);
        public float laserWSlowBase = 0.20f;
        public float laserWSlowPerRank = 0.04f;
        public float laserWSlowMaxCap = 0.82f;
        public float laserWSlowOverlapHalfPoint = 3.0f;
        public float laserWSlowDuration = 1.15f;
        public float laserWSlowDurSqrtK = 1.0f;
        public float laserWCooldown = 7.5f;
        public bool laserWConsumesStacks = false; // Open question 05_OPEN_QUESTIONS
        public StatFormula laserWDamageFormula = new StatFormula(30f, 12f, ScalingCurve.Linear, 0.70f);

        public float laserEStepBack = 1.65f;
        public StatFormula laserEStepDurationFormula = new StatFormula(0.38f, 0f, ScalingCurve.Diminishing, -0.20f, 50f, 0.18f, 0f);
        public float laserEDecoyDuration = 4.5f;
        public float laserEDecoyHp = 120f;
        public float laserEDecoyRadius = 0.62f;
        public float laserECooldown = 11.0f;
        public StatFormula laserEDecoyDamageFormula = new StatFormula(34f, 14f, ScalingCurve.Linear, 0.65f);
        public StatFormula laserEStunFormula = new StatFormula(0.65f, 0.15f, ScalingCurve.Linear, 0f, 0f, 0.35f, 0f);

        public float laserRWindup = 0.50f;
        public StatFormula laserRDurationFormula = new StatFormula(2.4f, 0.30f, ScalingCurve.Diminishing, 2.0f, 65f, 1.0f, 0f);
        public float laserRRange = 8.0f;
        public float laserRHalfWidth = 0.72f;
        public float laserRProcInterval = 0.42f;
        public float laserRProcDamageScale = 0.62f;
        public float laserRCooldown = 28f;
        public bool laserRTracksCursor = false; // Open question 05_OPEN_QUESTIONS
        public StatFormula laserRMoveRatioFormula = new StatFormula(0.78f, 0f, ScalingCurve.Diminishing, 0.22f, 50f, 0.5f, 0f);

        // Shared Hero Resource System (Stage C / v0.2.12 — Provisional values calibrated with Mana items)
        public StatFormula resourceCostReductionFormula = new StatFormula(0f, 0f, ScalingCurve.Diminishing, 0.65f, 65f, 0f, 0.65f);
        public float fountainManaPerSec = 48f;

        // Miravel (Mana): Passive & auto-Q = 0 Mana; W/E rank flat; R continuous/s independent of INT
        public float miravelBaseMana = 320f;
        public float miravelManaPerLevel = 32f;
        public float miravelBaseManaRegen = 2.6f;
        public float miravelManaRegenPerLevel = 0.25f;
        public float miravelWManaBase = 55f;
        public float miravelWManaPerRank = 10f;
        public float miravelEManaBase = 45f;
        public float miravelEManaPerRank = 10f;
        public float miravelRManaPerSecBase = 26f;
        public float miravelRManaPerSecPerRank = 8f;
        public float miravelRMinStartFraction = 0.25f;

        // Chain Laser (Mana): Passive basics = 0 Mana; Q high rank flat; W lower rank flat; E low constant flat; R substantial constant upfront
        public float laserBaseMana = 300f;
        public float laserManaPerLevel = 28f;
        public float laserBaseManaRegen = 2.2f;
        public float laserManaRegenPerLevel = 0.22f;
        public float laserQManaBase = 65f;
        public float laserQManaPerRank = 13f;
        public float laserWManaBase = 45f;
        public float laserWManaPerRank = 7f;
        public float laserEManaFlat = 35f;
        public float laserRManaUpfront = 110f;

        // Provisional Mana item passives (Stage F / v0.3.0)
        public float manaDewOutOfCombat = 5.0f;
        public float manaDewOutOfCombatRegen = 1.5f;
        public float wellspringPctManaRegen = 0.004f;
        public float astralSurgePctManaRegen = 0.007f;
        public float tidecallerMaxMissingManaRegen = 6.0f;
        public float frugalFocusRefundRatio = 0.12f;

        // Stage D: Standard Progression, Bounties, Fountain Laser & Opening Gate Tuning (QuickTesting stays at 1.0x growth)
        public float levelStatGrowthScale = 1.0f;
        public float cooldownPerRankScale = 1.0f;
        public int baseKillGold = 210;
        public float assistPoolRatio = 0.50f;
        public float assistWindowSeconds = 12.0f;
        public int shutdownStepGold = 75;
        public int shutdownMaxBonus = 450;
        public float fountainLaserDps = 880f;
        public float baseGateClampRadius = 35.0f;

        // Stage E: Catapults, Ramping Towers, Barracks Empowerment & Physical Unit Body-Blocking
        public float minionMaxHpCatapult = 560f;
        public float minionCatapultDamage = 38f;
        public float minionCatapultRange = 5.4f;
        public float minionGoldCatapult = 46f;
        public float minionXpCatapult = 82f;
        public int catapultEveryNWaves = 4;
        public float towerRampPerHit = 0.25f;
        public int towerRampMaxStacks = 4;
        public float towerRampResetSeconds = 4.0f;
        public float barrackEmpoweredHpMult = 1.45f;
        public float barrackEmpoweredDmgMult = 1.40f;
        public float unitSeparationRadiusHero = 0.50f;
        public float unitSeparationRadiusMinion = 0.38f;
        public float unitSeparationRadiusCatapult = 0.50f;
        public float minionMeleeHpPerMin = 0f;
        public float minionRangedHpPerMin = 0f;
        public float minionCatapultHpPerMin = 0f;
        public float minionMeleeDmgPerMin = 0f;
        public float minionRangedDmgPerMin = 0f;
        public float minionCatapultDmgPerMin = 0f;

        // Stage F: Dedicated Starter Slot, Starters (306-308), Jungle Camps/Buffs, River Wanderer, FoW & Shared Wards
        public int lanternMaxCharges = 4;
        public float lanternChargeSeconds = 23.0f;
        public float lanternTriggerGold = 14.0f;
        public float lanternTriggerRadius = 11.5f;
        public float lanternGuidingFlameGps = 0.39f;
        public float lanternSoftCsWindow = 120.0f;
        public float lanternSoftCsGrace = 3.5f;

        public float woodlandMasteryFlatDmg = 18.0f;
        public float woodlandMasteryPctMaxHp = 0.035f;
        public float woodlandMasteryMinDmg = 12.0f;
        public float woodlandMasteryMaxDmg = 85.0f;
        public float woodlandMasteryIcd = 0.65f;
        public float trailblazerAdvBonus = 0.10f;
        public float naturesRemedyOmnivamp = 0.12f;
        public float naturesRemedyAoeScale = 0.65f;
        public float hatchetMomentumStep = 0.05f;
        public int hatchetMomentumMax = 4;
        public float hatchetDecayDelay = 75.0f;
        public float hatchetDecayInterval = 45.0f;
        public float hatchetLaneCsGrace = 5.0f;
        public float trailblazerDuration = 18.0f;
        public float trailblazerSpeedBonus = 0.15f;

        public float campOrdinaryRespawn = 150.0f;
        public float campBuffRespawn = 300.0f;
        public float jungleFirstSpawnSeconds = 60.0f;
        public float campLeashRadius = 8.5f;
        public float buffDurationSeconds = 120.0f;
        public float vitalityBuffFlatRegen = 8.0f;
        public float vitalityBuffPctMaxHpRegen = 0.012f;
        public float wandererBuffSpeedBonus = 0.10f;
        public float riverWandererFirstSpawn = 240.0f;
        public float riverWandererRespawn = 180.0f;
        public float riverWandererNoticeLead = 30.0f;
        public float riverShrineDuration = 90.0f;
        public float riverShrineVisionRadius = 11.5f;

        public float heroVisionRadius = 12.5f;
        public float minionVisionRadius = 8.0f;
        public float structureVisionRadius = 12.0f;
        public float observerWardDuration = 180.0f;
        public float observerWardVisionRadius = 11.0f;
        public float sentryWardDuration = 120.0f;
        public float sentryWardDetectRadius = 9.5f;
        public int wardMaxCharges = 2;
        public int wardMaxActivePerHero = 2;
        public float wardChargeNormalSeconds = 180.0f;
        public float wardChargeLanternSeconds = 120.0f;
        public float wardPlacementRange = 6.5f;

        // v0.5.0 Configurable Standard Ecosystem Balance Profile (QuickTesting defaults to legacy)
        public LaneBalanceProfile balanceProfile = LaneBalanceProfile.QuickTestingLegacy();
        public int matchSeed = 1001;
        public int wardHitsToKill = 3;

        // Stage G: Major Neutral Objectives (Prosperity & Siege) Provisional Tuning
        public float prosperityInitialSpawnTime = 600.0f;
        public float prosperityRespawnTime = 480.0f;
        public float siegeInitialSpawnTime = 1200.0f;
        public float siegeRespawnTime = 600.0f;
        public float objectiveCaptureClaim = 0.99f;
        public float objectiveFinalSecureSeconds = 2.0f;
        public float objectiveReversalSeconds = 18.0f;
        public float objectiveAbandonTimeout = 180.0f;
        public float prosperityTeamGold = 400.0f;
        public float prosperityTeamXp = 480.0f;
        public float siegeKillGold = 300.0f;
        public float siegeKillXp = 360.0f;
        public float siegeBuffDuration = 180.0f;
        public float siegeMinionHpMult = 1.45f;
        public float siegeMinionDmgMult = 1.35f;
        public float siegeMinionSpeedMult = 1.15f;
        public float siegeMinionStructMult = 1.25f;

        // Hero 5: All-Passive Hero (Provisional Experimental Values — zero AGI scaling on Q AS; ability MS exempt from item DR curve)
        public float allPassiveSpeed = 3.70f;
        public float allPassiveTurnRate = 540f;
        public float allPassiveBasicRange = 1.90f;
        public float allPassiveBasicWindup = 0.24f;
        public float allPassiveBasicRecover = 0.56f;
        public float allPassiveStackGraceSeconds = 5.0f;
        public float allPassiveStackDecayInterval = 1.5f;

        public int allPassiveQThreshold = 4;
        public StatFormula allPassiveQAsFormula = new StatFormula(0.35f, 0.15f, ScalingCurve.Linear, 0f, 0f);
        public StatFormula allPassiveQDurationFormula = new StatFormula(5.5f, 0f, ScalingCurve.Linear, 0.04f, 0f);

        public int allPassiveWThreshold = 3;
        public float allPassiveWStackInterval = 1.0f;
        public float allPassiveWTickInterval = 0.5f;
        public StatFormula allPassiveWDpsFormula = new StatFormula(28f, 12f, ScalingCurve.Linear, 0.45f, 0f);
        public StatFormula allPassiveWRadiusFormula = new StatFormula(2.80f, 0f, ScalingCurve.Diminishing, 1.80f, 65f);
        public StatFormula allPassiveWDurationFormula = new StatFormula(6.0f, 0f, ScalingCurve.Linear, 0.045f, 0f);

        public int allPassiveEThreshold = 3;
        public float allPassiveEStackInterval = 1.0f;
        public StatFormula allPassiveEMsFormula = new StatFormula(0.82f, 0.14f, ScalingCurve.Diminishing, 0.80f, 55f);
        public StatFormula allPassiveEDurationFormula = new StatFormula(6.5f, 0f, ScalingCurve.Linear, 0.05f, 0f);

        public StatFormula allPassiveRAdFormula = new StatFormula(26f, 16f, ScalingCurve.Linear, 0.40f, 0f);
        public StatFormula allPassiveRDurationFormula = new StatFormula(12.0f, 0f, ScalingCurve.Linear, 0.08f, 0f);

        public float allPassiveAwakenLifestealBase = 0.15f;
        public StatFormula allPassiveAwakenResistFormula = new StatFormula(15f, 0f, ScalingCurve.Diminishing, 45f, 60f);
        public float allPassiveAwakenTenacity = 0.25f;
        public float allPassiveAwakenAmp = 0.50f;
        public StatFormula allPassiveAwakenDurationFormula = new StatFormula(6.0f, 0f, ScalingCurve.Linear, 0.06f, 0f);

        // Hero 6: Bomb Planter (Provisional / Experimental Values; approved scaling curve families only)
        public float bombPlanterSpeed = 3.95f;
        public float bombPlanterTurnRate = 560f;
        public float bombPlanterBasicRange = 2.85f;
        public float bombPlanterBasicWindup = 0.22f;
        public float bombPlanterBasicRecover = 0.58f;

        public float bombPlanterBaseMana = 310f;
        public float bombPlanterManaPerLevel = 28f;
        public float bombPlanterBaseManaRegen = 2.4f;
        public float bombPlanterManaRegenPerLevel = 0.22f;
        public float bombQManaBase = 40f;
        public float bombQManaPerRank = 6f;
        public float bombEManaBase = 45f;
        public float bombEManaPerRank = 8f;
        public float bombRManaBase = 95f;
        public float bombRManaPerRank = 15f;

        public float bombDelaySeconds = 30.0f;
        public StatFormula bombDamageFormula = new StatFormula(48f, 0f, ScalingCurve.Linear, 1.25f);
        public StatFormula bombRadiusFormula = new StatFormula(2.60f, 0f, ScalingCurve.Diminishing, 2.40f, 65f);
        public StatFormula bombFarmDamageFormula = new StatFormula(28f, 0f, ScalingCurve.Linear, 0.72f);
        public StatFormula bombFarmRadiusFormula = new StatFormula(2.45f, 0f, ScalingCurve.Diminishing, 2.05f, 65f);

        public float bombQCastRange = 2.65f;
        public float bombQCooldown = 8.5f;
        public StatFormula bombQDamageFormula = new StatFormula(28f, 8f, ScalingCurve.Linear, 0.55f);
        public StatFormula bombQEnemyPushFormula = new StatFormula(2.20f, 0.25f, ScalingCurve.Diminishing, 2.80f, 65f);
        public StatFormula bombQSelfPushFormula = new StatFormula(1.90f, 0.22f, ScalingCurve.Diminishing, 2.50f, 65f);

        public float bombWApproachRange = 2.45f;
        public float bombWCorridorWidth = 2.85f;
        public float bombWMaxCorridorReach = 14.0f;
        public float bombWCooldown = 12.0f;
        public float bombWFixedDuration = 4.0f;
        public float bombWPerWallCooldown = 14.0f;
        public StatFormula bombWMaxThicknessFormula = new StatFormula(5.20f, 0.20f, ScalingCurve.Diminishing, 3.00f, 65f);
        public StatFormula bombWJumpSpeedFormula = new StatFormula(11.5f, 0.50f, ScalingCurve.Diminishing, 14.5f, 60f);
        public StatFormula bombWDurationFormula = new StatFormula(4.0f, 0f, ScalingCurve.Linear, 0f);

        public float bombECooldown = 14.0f;
        public StatFormula bombEAmpPerSecFormula = new StatFormula(0.14f, 0.03f, ScalingCurve.Linear, 0.0035f);
        public StatFormula bombERadiusFormula = new StatFormula(8.5f, 0.40f, ScalingCurve.Diminishing, 6.5f, 70f);
        public StatFormula bombEMaxDurationFormula = new StatFormula(2.20f, 0.25f, ScalingCurve.Linear, 0.0040f);

        public float bombRRunDuration = 2.60f;
        public float bombRCooldown = 48.0f;
        public StatFormula bombRBarricadeWidthFormula = new StatFormula(3.00f, 0f, ScalingCurve.Diminishing, 2.60f, 65f);
        public StatFormula bombRBarricadeLifespanFormula = new StatFormula(4.5f, 0f, ScalingCurve.Linear, 0.045f);
        public float bombRStreakLifespanBonus = 0.25f;
        public float bombRCheckSweetStart = 0.50f;
        public float bombRCheckSweetEnd = 0.84f;
        public float bombBarricadeCrossCheckDuration = 0.48f;
        public float bombBarricadeCrossSweetStart = 0.44f;
        public float bombBarricadeCrossSweetEnd = 0.86f;
        public float bombBarricadeHalfThickness = 0.42f;
    }

    [Serializable]
    public struct LaneOrder
    {
        public int tick;
        public LaneTeam team;
        public int actorHeroId;
        public LaneOrderKind kind;
        public Vector2 point;
        public int targetId;
        public int param;
        public int[] unitIds;
    }

    /// <summary>
    /// Isolated local-only stat override payload used exclusively inside the interactive
    /// Hero Guide preview sandbox. Never transmitted over networking or applied to real matches.
    /// </summary>
    [Serializable]
    public struct PreviewStatOverrides
    {
        public bool enabled;
        public int level;
        public int abilityRank;
        public float bonusStrength;
        public float bonusAgility;
        public float bonusIntelligence;
        public float bonusAttackDamage;
        public float bonusAttackSpeed;
        public float bonusAbilityHaste;
        public float bonusHealPower;
        public float bonusMaxHp;
        public float bonusMaxMana;
        public float bonusManaRegen;
        public float bonusPercentManaRegen;
        public float bonusResourceCostReduction;
    }

    [Serializable]
    public sealed class LaneQueuedStrikeSnap
    {
        public int slot;
        public float dirX;
        public float dirY;
    }

    [Serializable]
    public struct HeroTelemetryStats
    {
        public float totalXpEarned;
        public int totalGoldEarned;

        public float heroDamageEffective;
        public float minionDamageEffective;
        public float monsterDamageEffective;

        public float structureDamageOuter;
        public float structureDamageInner;
        public float structureDamageBarracks;
        public float structureDamageCoreTower;
        public float structureDamageCore;

        public int kills;
        public int deaths;
        public int assists;

        public float healingEffective;
        public float overhealAmount;

        public float shieldGranted;
        public float shieldAbsorbedEffective;

        public float damageMitigated;
        public float damageTakenEffective;

        public float ccSecondsApplied;
        public int ccInstancesApplied;

        public int wardsPlaced;
        public int wardsDestroyed;

        public int epicMonsterKills;
        public int epicMonsterCaptures;

        public float lanePressureScore;
        public float manaSpent;
        public int abilitiesCast;
        public int uniqueMechanicProcs;

        public float TotalStructureDamage =>
            structureDamageOuter +
            structureDamageInner +
            structureDamageBarracks +
            structureDamageCoreTower +
            structureDamageCore;
    }

    [Serializable]
    public sealed class HeroSnap
    {
        public int id;
        public LaneTeam team;
        public LaneHeroId heroId;
        public int level;
        public float xp;
        public float xpToNext;
        public int skillPoints;
        public int gold;
        public int kills;
        public int deaths;
        public int creepScore;

        public float x;
        public float y;
        public float headingDeg;
        public float speed;
        public float radius;
        public float hp;
        public float maxHp;
        public float respawnTimer;
        public bool invisible;
        public bool ccImmune;

        // Conventional stats vs Independent scaling attributes
        public float attackDamage;
        public float attackSpeed;
        public float abilityHaste;
        public float cooldownReduction;
        public float armor;
        public float magicResist;
        public float regenRate;
        public float healPower;
        public float moveSpeed;
        public float damageReduction;
        public float cowardShieldBonus;
        public float ogreAnimSpeed;
        public float strength;
        public float agility;
        public float intelligence;
        public float scale = 1f;

        public LanePhase phase;
        public LaneAbilitySlot activeSlot;
        public float phaseTimer;
        public float phaseDuration;
        public float aimDirX;
        public float aimDirY;
        public float castTargetX;
        public float castTargetY;

        public int rankQ;
        public int rankW;
        public int rankE;
        public int rankR;
        public float cdQ;
        public float cdW;
        public float cdE;
        public float cdR;
        public float maxCdQ;
        public float maxCdW;
        public float maxCdE;
        public float maxCdR;

        public float stunTimer;
        public float slowTimer;
        public float slowAmount;
        public float damageTakenMult = 1f;
        public float healReceivedMult = 1f;
        public float curseTimer;
        public int curseStacks;
        public float wardTimer;
        public float orbCooldown;
        public float swordResistDelta;
        public int swordStacks;
        public float swordStackTimer;
        public int swordMarkedTargetId;
        public float swordMarkedTimer;
        public int attackTargetKind;
        public int attackTargetId;
        public bool isAttackMoving;
        public int rComboCount;
        public List<LaneQueuedStrikeSnap> rQueue = new List<LaneQueuedStrikeSnap>();
        public int[] items = new int[LaneItems.MaxSlots];

        // Status, shield & procedural animation hints
        public float miravelDrainAura;
        public float miravelLifeAura;
        public float miravelAuraRadius;
        public float netRegenRate;
        public float shieldHp;
        public float shieldTimer;
        public float grievousTimer;
        public float momentumBonus;
        public float colossusCd;
        public float deferredDamageTotal;
        public int heatStacks;
        public float heatTimer;
        public int adaptiveScalesStacks;
        public float adaptiveScalesBonus;
        public bool firstStrikeReady;
        public float firstStrikeIdle;
        public float slipperyBonus;
        public float slipperyCd;
        public int rStrikeIndex;
        public bool rStrikeIsFinal;
        public int basicSwingAlt;
        public bool isTwinSecondStrike;
        public int laserStacks;
        public float laserStackTimer;
        public float laserBeamRange;

        // v0.2.8 Scaling telemetry & UI/telegraph hints
        public float bonusAttackSpeed;
        public float ogreWindupSpeed;
        public float ogreRecoverSpeed;
        public float ogreQCentralHalfWidth;
        public float ogreQOuterHalfWidth;
        public float ogreWRange;
        public float ogreERadius;
        public float cowardShieldFactor;
        public byte cowardShieldState; // 0=Idle, 1=Building, 2=Active, 3=Grace, 4=Decaying
        public float laserStepProgress;

        // Stage C Shared Hero Resource telemetry
        public HeroResourceKind resourceKind;
        public float mana;
        public float maxMana;
        public float manaRegen;
        public float netManaRegen;
        public float rcrStat;
        public float rcrPct;
        public float costQ;
        public float costW;
        public float costE;
        public float costR;
        public ResourceCostMode costModeR;
        public float elevation;
        public float fountainRushTimer;
        public bool inBush;

        // Stage D Progression, Recall & Shop Undo telemetry
        public int assists;
        public int killStreak;
        public float totalXpEarned;
        public int totalGoldEarned;
        public int monsterKills;
        public float damageDealtToHeroes;
        public float damageDealtTotal;
        public float damageReceived;
        public float healingDone;
        public int towersDestroyed;
        public int objectivesCaptured;
        public float recallProgress;
        public bool inFountain;
        public bool canUndoShop;
        public int undoStackCount;

        // Stage F Starter Slot, Buffs, Vision & Shared Wards
        public int starterItemId;
        public int lanternCharges;
        public float lanternChargeTimer;
        public int hatchetMomentumStacks;
        public float trailblazerTimer;
        public float vitalityBuffTimer;
        public float wandererBuffTimer;
        public int wardCharges;
        public float wardChargeTimer;
        public int activeWardCount;
        public bool visibleToBlue = true;
        public bool visibleToRed = true;

        // v0.5.0 Stage 2 Hero 5 (All-Passive Hero) & Shared Defense Telemetry
        public int passiveQStacks;
        public int passiveWStacks;
        public int passiveEStacks;
        public float passiveQBuffTimer;
        public float passiveWBuffTimer;
        public float passiveEBuffTimer;
        public float passiveRBuffTimer;
        public float passiveWActiveRadius;
        public float passiveEStationaryProgress;
        public bool passiveAwakened;
        public bool passiveAwakenMaintained;
        public float passiveAwakenTimer;
        public float passiveAwakenMaxDuration;
        public float lifesteal;
        public float tenacity;

        // v0.5.0 Stage 3 Hero 6 (Bomb Planter) Telemetry
        public float itemBonusHp;
        public int activeOwnedBombCount;
        public bool bombWActive;
        public bool bombWJumping;
        public float bombWTimeLeft;
        public float bombWMaxDuration;
        public bool bombWCanJump;
        public float bombWPreviewLandX;
        public float bombWPreviewLandY;
        public float bombWOriginX;
        public float bombWOriginY;
        public float bombWEdgeX;
        public float bombWEdgeY;
        public float bombERadius;
        public int bombRStreak;
        public int bombWLastWallIndex = -1;
        public float bombWLastWallCd;

        // Stage 4A-R Cumulative Event-Based Telemetry
        public HeroTelemetryStats telemetry;
    }

    [Serializable]
    public sealed class TowerSnap
    {
        public int id;
        public LaneTeam team;
        public LaneStructureKind structureKind;
        public string laneId;
        public int tier = 1;
        public bool invulnerable;
        public int rampStacks;
        public int platesRemaining;
        public int maxPlates;
        public bool platesActive;
        public float x;
        public float y;
        public float hp;
        public float maxHp;
        public bool alive;
        public float attackRange;
        public int targetKind;
        public int targetId;
        public float fireCooldown;
        public bool aggroLockedOnHero;
    }

    [Serializable]
    public sealed class MinionSnap
    {
        public int id;
        public LaneTeam team;
        public bool ranged;
        public MinionKind kind;
        public bool empowered;
        public bool siegeEmpowered;
        public bool windingUp;
        public float attackWindupProgress;
        public int attackSeq;
        public float speed;
        public string laneId;
        public float x;
        public float y;
        public float headingDeg;
        public float hp;
        public float maxHp;
        public float slowTimer;
        public float stunTimer;
        public int laserStacks;
        public bool visibleToBlue = true;
        public bool visibleToRed = true;
    }

    public enum MonsterArchetype : byte
    {
        SmallPack = 0,
        HeavySolo = 1,
        MixedTrio = 2,
        VitalityBuff = 3,
        WandererBuff = 4,
        RiverWanderer = 5,
        MajorSiege = 6,
        MajorProsperity = 7,
    }

    public enum MajorObjectiveKind : byte
    {
        Siege = 0,
        Prosperity = 1,
    }

    public enum MajorObjectivePhase : byte
    {
        WaitingInitialSpawn = 0,
        Alive = 1,
        Capturing = 2,
        Respawning = 3,
    }

    [Serializable]
    public sealed class MajorObjectiveSnap
    {
        public string id;
        public MajorObjectiveKind kind;
        public float x;
        public float y;
        public float radius;
        public MajorObjectivePhase phase;
        public float captureProgress; // [-1..+1]: + = Blue, - = Red
        public float secureProgress;  // [0..1]
        public bool contested;
        public int controllingTeam = -1;
        public int lastClaimTeam = -1;
        public float respawnTimer;
        public int monsterId;
        public float monsterHp;
        public float monsterMaxHp;
        public int upcomingBlessingId;
        public string upcomingBlessingName = string.Empty;
        public string upcomingBlessingShortDesc = string.Empty;
        public bool pitVisibleToBlue = true;
        public bool pitVisibleToRed = true;
    }

    [Serializable]
    public sealed class MonsterSnap
    {
        public int id;
        public string campId;
        public string zone;
        public MonsterArchetype archetype;
        public bool isBuff;
        public bool isRiverWanderer;
        public bool provoked;
        public bool returning;
        public bool slamWindup;
        public float slamProgress;
        public float speed;
        public bool attacking;
        public float attackProgress;
        public bool recovering;
        public bool isRanged;
        public float slamX;
        public float slamY;
        public float slamRadius;
        public float x;
        public float y;
        public float headingDeg;
        public float hp;
        public float maxHp;
        public bool visibleToBlue = true;
        public bool visibleToRed = true;
    }

    [Serializable]
    public sealed class WardSnap
    {
        public int id;
        public LaneTeam team;
        public int ownerHeroId;
        public bool isSentry;
        public float x;
        public float y;
        public int hp;
        public int maxHp;
        public float timeLeft;
        public float maxDuration;
        public bool visibleToBlue = true;
        public bool visibleToRed = true;
    }

    [Serializable]
    public sealed class RiverShrineSnap
    {
        public int id;
        public LaneTeam team;
        public string half;
        public float x;
        public float y;
        public float timeLeft;
        public float radius;
    }

    [Serializable]
    public sealed class IllusionSnap
    {
        public int id;
        public int ownerHeroId;
        public LaneTeam team;
        public float x;
        public float y;
        public float headingDeg;
        public float speed;
        public float hp;
        public float maxHp;
        public float timeLeft;
        public bool isLaserDecoy;
        public bool controllable;
        public float decoyRadius;
        public int laserStacks;
        public bool visibleToBlue = true;
        public bool visibleToRed = true;
    }

    [Serializable]
    public sealed class ProjectileSnap
    {
        public int id;
        public int ownerHeroId;
        public LaneTeam team;
        public LaneProjKind kind;
        public float x;
        public float y;
        public float targetX;
        public float targetY;
        public bool visibleToBlue = true;
        public bool visibleToRed = true;
    }

    [Serializable]
    public sealed class OrbSnap
    {
        public int id;
        public int ownerHeroId;
        public LaneTeam ownerTeam;
        public float x;
        public float y;
        public float timeLeft;
        public float duration;
        public bool visibleToBlue = true;
        public bool visibleToRed = true;
    }

    [Serializable]
    public sealed class ZoneSnap
    {
        public int ownerHeroId;
        public LaneTeam team;
        public float x;
        public float y;
        public float radius;
        public float intensity;
        public float timeLeft;
        public bool visibleToBlue = true;
        public bool visibleToRed = true;
    }

    [Serializable]
    public sealed class VisualEventSnap
    {
        public int id;
        public LaneEventKind kind;
        public LaneTeam team;
        public float x;
        public float y;
        public float dirX;
        public float dirY;
        public float radius;
        public float value;
        public string label;
    }

    [Serializable]
    public sealed class LaserBeamSnap
    {
        public LaneTeam team;
        public float x0;
        public float y0;
        public float x1;
        public float y1;
        public float width;
        public bool isUlt;
    }

    [Serializable]
    public sealed class BombSnap
    {
        public int id;
        public int planterHeroId;
        public LaneTeam planterTeam;
        public int carrierHeroId;
        public bool dropped;
        public float x;
        public float y;
        public float timeLeft;
        public float maxDuration;
        public float radius;
        public float baseDamage;
        public float ampBonus;
        public bool visibleToBlue = true;
        public bool visibleToRed = true;
    }

    [Serializable]
    public sealed class BarricadeSnap
    {
        public int id;
        public int ownerHeroId;
        public LaneTeam team;
        public float x;
        public float y;
        public float dirX;
        public float dirY;
        public float halfWidth;
        public float halfThickness;
        public float timeLeft;
        public float maxDuration;
        public int[] passedHeroIds;
        public int[] failedHeroIds;
        public bool visibleToBlue = true;
        public bool visibleToRed = true;
    }

    [Serializable]
    public sealed class TimingCheckSnap
    {
        public int id;
        public int actorHeroId;
        public LaneTeam actorTeam;
        public TimingCheckKind kind;
        public int barricadeId;
        public float elapsed;
        public float duration;
        public float sweetStart;
        public float sweetEnd;
        public int streakCount;
    }

    [Serializable]
    public sealed class LaneSnapshot
    {
        public int tick;
        public float matchTime;
        public float nextWaveIn;
        public int waveNumber;
        public bool gameOver;
        public int winnerTeam = -1;
        public string banner;

        public List<HeroSnap> heroes = new List<HeroSnap>();
        public List<TowerSnap> towers = new List<TowerSnap>();
        public List<MinionSnap> minions = new List<MinionSnap>();
        public List<IllusionSnap> illusions = new List<IllusionSnap>();
        public List<ProjectileSnap> projectiles = new List<ProjectileSnap>();
        public List<OrbSnap> orbs = new List<OrbSnap>();
        public List<ZoneSnap> zones = new List<ZoneSnap>();
        public List<VisualEventSnap> events = new List<VisualEventSnap>();
        public List<LaserBeamSnap> beams = new List<LaserBeamSnap>();
        public List<int> destroyedTreeIds = new List<int>();
        public List<MonsterSnap> monsters = new List<MonsterSnap>();
        public List<WardSnap> wards = new List<WardSnap>();
        public List<RiverShrineSnap> riverShrines = new List<RiverShrineSnap>();
        public List<MajorObjectiveSnap> majorObjectives = new List<MajorObjectiveSnap>();
        public List<BombSnap> bombs = new List<BombSnap>();
        public List<BarricadeSnap> barricades = new List<BarricadeSnap>();
        public List<TimingCheckSnap> timingChecks = new List<TimingCheckSnap>();
        public float blueSiegeBuffTimer;
        public float redSiegeBuffTimer;
        public int[] blueProsperityBlessings = Array.Empty<int>();
        public int[] redProsperityBlessings = Array.Empty<int>();
        public int blueSiegeBlessingId;
        public int redSiegeBlessingId;
        public string nextWandererHalf = string.Empty;
        public float nextWandererTime;
        public float referenceMoveSpeed = 3.8875f;
        public bool isStandardMode;
        public bool baseGatesOpen = true;
        public bool jungleUnlocked = true;
        public float jungleFirstSpawnSeconds = 60.0f;

        // Stage 4A-R Team Potential Telemetry
        public float blueCoreHpPct = 1f;
        public float redCoreHpPct = 1f;
        public float blueStructHpPctSum;
        public float redStructHpPctSum;
        public int blueStructAlive;
        public int redStructAlive;
        public int blueTeamGold;
        public int redTeamGold;
        public float blueTeamXp;
        public float redTeamXp;
        public int blueEpicCount;
        public int redEpicCount;
        public int blueBlessingCount;
        public int redBlessingCount;
        public float blueReadiness;
        public float redReadiness;
        public float lanePressureAvg;
    }

    public enum RosterControlKind : byte
    {
        Human = 0,
        Bot = 1,
    }

    public enum SpectatorVisionMode : byte
    {
        Omniscient = 0,
        BlueTeam = 1,
        RedTeam = 2,
    }

    public enum RosterPresetKind
    {
        OneVsOne = 0,
        TwoVsTwo = 1,
        BotVsBotSpectate = 2,
        Custom = 3,
        SixVsSixMirrored = 4,
        SixVsSixAsymmetricMirrored = 5,
        SixVsSixCustom = 6,
        SixVsSixSpectate = 7,
        ThreeVsThree = 8,
        FourVsFour = 9,
        FiveVsFive = 10,
    }

    [Serializable]
    public sealed class MatchRosterSlot
    {
        public int slotIndex;
        public int heroActorId;
        public int peerId = -1; // 0 = Host local, >=1 = Remote peer, -1 = AI Bot
        public LaneTeam team;
        public LaneHeroId heroId;
        public RosterControlKind control;
        public string displayName;
        public BotRole assignedRole = BotRole.Auto;
        public BotDifficulty botDifficulty = BotDifficulty.Advanced;
        public BotBrainKind brainKind = BotBrainKind.V050;
    }

    [Serializable]
    public sealed class MatchStartConfig
    {
        public MatchModeId mode;
        public LaneTuning tuning;
        public List<MatchRosterSlot> slots = new List<MatchRosterSlot>();
        public int assignedActorHeroId;
        public int matchSeed = 1001;
        public bool botPersonalityVariation = true;
    }

    [Serializable]
    public sealed class HeroMatchStats
    {
        public int actorHeroId;
        public LaneTeam team;
        public LaneHeroId heroId;
        public int level;
        public int kills;
        public int deaths;
        public int assists;
        public int creepScore;
        public int monsterKills;
        public int currentGold;
        public int totalGoldEarned;
        public float totalXpEarned;
        public int starterItemId;
        public int[] completedItemIds = new int[LaneItems.MaxSlots];
        public float damageDealtToHeroes;
        public float damageDealtTotal;
        public float damageReceived;
        public float healingDone;
        public int towersDestroyed;
        public int objectivesCaptured;
        public int castsQ;
        public int castsW;
        public int castsE;
        public int castsR;
        public int timingChecksPassed;
        public int timingChecksFailed;
        public int allPassiveAwakenings;
        public int bombsPlanted;
        public int bombsDetonated;
        public HeroTelemetryStats telemetry;
    }
}
