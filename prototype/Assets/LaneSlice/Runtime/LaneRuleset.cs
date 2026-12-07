using System;
using UnityEngine;

namespace Moba.LaneSlice
{
    public enum MatchModeId
    {
        QuickTesting_WoodlandLane = 0,
        Standard_OneLane = 1,
        Standard_TwoLane = 2,
        SylvanMeridian_6v6 = 3,
    }

    /// <summary>
    /// Preserves the accelerated WoodlandLane Quick Testing baseline (new LaneTuning()) while providing
    /// calibrated Standard rulesets centered around the approved 2.40 u/s reference movement speed.
    /// </summary>
    public static class LaneRulesetPresets
    {
        public const float QuickTestingMeanSpeed = 3.8875f; // Mean of 4.35, 4.00, 3.75, 3.45
        public const float StandardReferenceSpeed = 2.40f;

        public static readonly float[] StandardSpeedPresets = { 2.20f, 2.40f, 2.67f, 2.90f, 3.75f };

        public static readonly float[] QuickXpThresholds = { 0f, 180f, 240f, 320f, 420f, 540f };

        // Verified 25,840 cumulative XP curve calibrated via sim_v040_economy.py (L2@2.1m .. L22@69.6m)
        public static readonly float[] StandardXpThresholds =
        {
            0f,
            420f, 540f, 640f, 740f, 840f,
            980f, 1080f, 1180f, 1260f, 1340f,
            1360f, 1380f, 1400f, 1420f, 1440f,
            1480f, 1540f, 1600f, 1660f, 1720f,
            1820f
        };

        // Shared proximity XP per hero for 1..6 allied heroes in range (Sec. 20)
        public static readonly float[] StandardXpShareMultipliers = { 1.00f, 0.65f, 0.45f, 0.35f, 0.28f, 0.24f };

        public static float GetXpToNext(int level, LaneTuning tuning)
        {
            if (tuning != null && tuning.isStandardMode)
            {
                return level >= 1 && level < StandardXpThresholds.Length ? StandardXpThresholds[level] : 0f;
            }
            return level >= 1 && level < QuickXpThresholds.Length ? QuickXpThresholds[level] : 0f;
        }

        public static float ComputeRespawnSeconds(int level, LaneTuning tuning)
        {
            if (tuning == null || !tuning.isStandardMode)
            {
                float b = tuning != null ? tuning.baseRespawnSeconds : 6.5f;
                float p = tuning != null ? tuning.respawnPerLevelSeconds : 1.4f;
                return b + Mathf.Max(0, level - 1) * p;
            }

            // Piecewise-linear across approved anchors: L1=10s, L6=20s, L11=35s, L16=50s, L22=75s
            int lv = Mathf.Clamp(level, 1, 22);
            if (lv <= 6) return Mathf.Lerp(10f, 20f, (lv - 1) / 5f);
            if (lv <= 11) return Mathf.Lerp(20f, 35f, (lv - 6) / 5f);
            if (lv <= 16) return Mathf.Lerp(35f, 50f, (lv - 11) / 5f);
            return Mathf.Lerp(50f, 75f, (lv - 16) / 6f);
        }

        public static int MaxAllowedAbilityRank(LaneAbilitySlot slot, int heroLevel, LaneTuning tuning)
        {
            if (tuning == null || !tuning.isStandardMode)
            {
                int ultMin = tuning != null ? tuning.ultMinLevel : 4;
                int maxLvl = tuning != null ? tuning.maxLevel : 6;
                int maxB = tuning != null ? tuning.maxBasicRank : 3;
                if (slot == LaneAbilitySlot.R)
                {
                    if (heroLevel < ultMin) return 0;
                    return heroLevel >= maxLvl ? 2 : 1;
                }
                return slot == LaneAbilitySlot.None ? 0 : maxB;
            }

            if (slot == LaneAbilitySlot.R)
            {
                if (heroLevel < 6) return 0;
                return Mathf.Min(tuning.maxUltRank, 1 + (heroLevel - 6) / 5); // Unlocks at 6, 11, 16, 21
            }
            if (slot == LaneAbilitySlot.Q || slot == LaneAbilitySlot.W || slot == LaneAbilitySlot.E)
            {
                return Mathf.Clamp((heroLevel + 1) / 2, 1, tuning.maxBasicRank); // Unlocks at 1, 3, 5, 7, 9, 11
            }
            return 0;
        }

        public static LaneTuning Create(MatchModeId mode, float referenceMoveSpeed = StandardReferenceSpeed)
        {
            var t = new LaneTuning();
            t.matchMode = mode;
            if (mode == MatchModeId.QuickTesting_WoodlandLane)
            {
                t.isStandardMode = false;
                t.referenceMoveSpeed = QuickTestingMeanSpeed;
                return t;
            }

            t.isStandardMode = true;
            t.outerTowerEndsMatch = false;

            // Level 22 & Ability Rank 6/6/6/4 gates (Stages D expands economy & combat tables further)
            t.maxLevel = 22;
            t.ultMinLevel = 6;
            t.maxBasicRank = 6;
            t.maxUltRank = 4;

            // Opening phase & recall / fountain rules (Sec. 26-28, 55)
            t.openingPrepSeconds = 60f;
            t.gateOpenSeconds = 30f;
            t.waveFirstSpawnDelay = 0f;
            t.waveInterval = 45f;
            t.meleeCreepsPerWave = 3;
            t.rangedCreepsPerWave = 2;
            t.catapultEveryNWaves = 4;
            t.minionMaxHpMelee = 420f;
            t.minionMaxHpRanged = 270f;
            t.minionMaxHpCatapult = 820f;
            t.minionMeleeDamage = 16f;
            t.minionRangedDamage = 24f;
            t.minionCatapultDamage = 44f;
            t.minionMeleeRange = 0.92f;
            t.minionMeleeHpPerMin = 15.0f;
            t.minionRangedHpPerMin = 9.0f;
            t.minionCatapultHpPerMin = 28.0f;
            t.minionMeleeDmgPerMin = 0.65f;
            t.minionRangedDmgPerMin = 1.00f;
            t.minionCatapultDmgPerMin = 1.60f;
            t.woodlandSalveRegen = 6.5f;
            t.minerHatchetBonusDmg = 26f;
            t.brawlerBucklerBlock = 10f;
            t.manaDewOutOfCombatRegen = 2.6f;
            t.towerRampPerHit = 0.25f;
            t.towerRampMaxStacks = 4;
            t.towerRampResetSeconds = 4.0f;

            t.startingGold = 350;
            t.passiveGoldPerSecond = 0.62f;
            t.minionGoldMelee = 18f;
            t.minionGoldRanged = 22f;
            t.minionXpMelee = 48f;
            t.minionXpRanged = 52f;
            t.minionXpRadius = 14.0f;

            t.recallChannelSeconds = 10f;
            t.fountainHealPctPerSec = 0.10f;
            t.fountainManaPctPerSec = 0.15f;
            t.fountainDepartureBonusRatio = 0.35f;
            t.fountainDepartureDuration = 7.0f;
            t.fountainDepartureCooldown = 20.0f;

            t.treeRegrowthSeconds = 300f;
            t.elevationVisionBonus = 0.10f;

            // Scale mode-specific bounds preview defaults cleanly
            if (mode == MatchModeId.SylvanMeridian_6v6)
            {
                t.laneHalfLength = 134f;
                t.laneHalfWidth = 84f;
                t.fountainRadius = 5.2f;
                t.blueFountainPos = new Vector2(-120.5f, 0f);
                t.redFountainPos = new Vector2(120.5f, 0f);
                t.blueSpawnPos = new Vector2(-118.5f, 0f);
                t.redSpawnPos = new Vector2(118.5f, 0f);
                t.blueTowerPos = new Vector2(-21.5f, 0f);
                t.redTowerPos = new Vector2(21.5f, 0f);
            }
            else if (mode == MatchModeId.Standard_OneLane)
            {
                t.laneHalfLength = 104f;
                t.laneHalfWidth = 38f;
                t.fountainRadius = 4.8f;
                t.blueFountainPos = new Vector2(-90f, 0f);
                t.redFountainPos = new Vector2(90f, 0f);
                t.blueSpawnPos = new Vector2(-88f, 0f);
                t.redSpawnPos = new Vector2(88f, 0f);
                t.blueTowerPos = new Vector2(-20f, 0f);
                t.redTowerPos = new Vector2(20f, 0f);
            }
            else if (mode == MatchModeId.Standard_TwoLane)
            {
                t.laneHalfLength = 116f;
                t.laneHalfWidth = 58f;
                t.fountainRadius = 5.0f;
                t.blueFountainPos = new Vector2(-102f, 0f);
                t.redFountainPos = new Vector2(102f, 0f);
                t.blueSpawnPos = new Vector2(-100f, 0f);
                t.redSpawnPos = new Vector2(100f, 0f);
                t.blueTowerPos = new Vector2(-28f, 31f);
                t.redTowerPos = new Vector2(28f, 31f);
            }

            ApplyReferenceMoveSpeed(t, referenceMoveSpeed);
            ApplyStandardProgressionCurves(t);
            t.balanceProfile = LaneBalanceProfile.StandardV050Default();
            t.jungleFirstSpawnSeconds = t.balanceProfile.jungleFirstSpawnSeconds;
            return t;
        }

        private static void ScaleFormulaPerRank(ref StatFormula f, float factor)
        {
            f = new StatFormula(f.baseValue, f.perRank * factor, f.curve, f.coeffOrMaxBonus, f.halfPoint, f.minValue, f.maxValue);
        }

        /// <summary>
        /// Adapts per-level stat growth & 6/4 ability rank steps for Level 22 while preserving Rank 1 bases,
        /// approved scaling curve types, and zero universal attribute bonuses.
        /// </summary>
        public static void ApplyStandardProgressionCurves(LaneTuning t)
        {
            if (t == null || !t.isStandardMode) return;

            t.levelStatGrowthScale = 0.34f;
            t.cooldownPerRankScale = 0.45f;
            t.baseKillGold = 260;
            t.assistPoolRatio = 0.50f;
            t.assistWindowSeconds = 12.0f;
            t.shutdownStepGold = 75;
            t.shutdownMaxBonus = 450;
            t.fountainLaserDps = 880f;
            t.baseGateClampRadius = 35.0f;

            const float basicRankScale = 0.44f;
            const float ultRankScale = 0.45f;

            // Ogre
            ScaleFormulaPerRank(ref t.ogreQDamageFormula, basicRankScale);
            ScaleFormulaPerRank(ref t.ogreQStunFormula, basicRankScale);
            ScaleFormulaPerRank(ref t.ogreQOuterWidthFormula, basicRankScale);
            ScaleFormulaPerRank(ref t.ogreWDamageFormula, basicRankScale);
            ScaleFormulaPerRank(ref t.ogreWKnockbackFormula, basicRankScale);
            ScaleFormulaPerRank(ref t.ogreEDamageFormula, basicRankScale);
            ScaleFormulaPerRank(ref t.ogreEStunFormula, basicRankScale);
            ScaleFormulaPerRank(ref t.ogreRScaleFormula, ultRankScale);

            // Miravel (Luis)
            ScaleFormulaPerRank(ref t.luisOrbHealFormula, basicRankScale);
            ScaleFormulaPerRank(ref t.luisOrbDamageFormula, basicRankScale);
            ScaleFormulaPerRank(ref t.luisCurseDpsFormula, basicRankScale);
            ScaleFormulaPerRank(ref t.luisRHealAmpFormula, ultRankScale);
            ScaleFormulaPerRank(ref t.luisRVulnFormula, ultRankScale);

            // Old Man Swordsman
            ScaleFormulaPerRank(ref t.swordsmanQDamageFormula, basicRankScale);
            ScaleFormulaPerRank(ref t.swordsmanWBuffDurationFormula, basicRankScale);
            ScaleFormulaPerRank(ref t.swordsmanWDebuffDurationFormula, basicRankScale);
            ScaleFormulaPerRank(ref t.swordsmanEPercentHpFormula, basicRankScale);
            ScaleFormulaPerRank(ref t.swordsmanRDamageFormula, ultRankScale);
            ScaleFormulaPerRank(ref t.swordsmanRExecuteFormula, ultRankScale);
            ScaleFormulaPerRank(ref t.swordsmanRLookbackFormula, ultRankScale);

            // Chain Laser Shooter
            ScaleFormulaPerRank(ref t.laserQDamageFormula, basicRankScale);
            ScaleFormulaPerRank(ref t.laserWDamageFormula, basicRankScale);
            ScaleFormulaPerRank(ref t.laserEDecoyDamageFormula, basicRankScale);
            ScaleFormulaPerRank(ref t.laserEStunFormula, basicRankScale);
            ScaleFormulaPerRank(ref t.laserRDurationFormula, ultRankScale);
            ScaleFormulaPerRank(ref t.allPassiveQAsFormula, basicRankScale);
            ScaleFormulaPerRank(ref t.allPassiveWDpsFormula, basicRankScale);
            ScaleFormulaPerRank(ref t.allPassiveEMsFormula, basicRankScale);
            ScaleFormulaPerRank(ref t.allPassiveRAdFormula, ultRankScale);
            ScaleFormulaPerRank(ref t.bombQDamageFormula, basicRankScale);
            ScaleFormulaPerRank(ref t.bombQEnemyPushFormula, basicRankScale);
            ScaleFormulaPerRank(ref t.bombQSelfPushFormula, basicRankScale);
            ScaleFormulaPerRank(ref t.bombWMaxThicknessFormula, basicRankScale);
            ScaleFormulaPerRank(ref t.bombWJumpSpeedFormula, basicRankScale);
            ScaleFormulaPerRank(ref t.bombWDurationFormula, basicRankScale);
            ScaleFormulaPerRank(ref t.bombEAmpPerSecFormula, basicRankScale);
            ScaleFormulaPerRank(ref t.bombERadiusFormula, basicRankScale);
            ScaleFormulaPerRank(ref t.bombEMaxDurationFormula, basicRankScale);
            t.bombQManaPerRank *= basicRankScale;
            t.bombEManaPerRank *= basicRankScale;
            t.bombRManaPerRank *= ultRankScale;
            t.laserWSlowPerRank *= basicRankScale;
            t.miravelWManaPerRank *= basicRankScale;
            t.miravelEManaPerRank *= basicRankScale;
            t.miravelRManaPerSecPerRank *= ultRankScale;
            t.laserQManaPerRank *= basicRankScale;
            t.laserWManaPerRank *= basicRankScale;
            t.laserChainDecay = 0.58f;
            t.laserChainMinRatio = 0.18f;
            t.laserBasicRecover = 0.74f;
            t.laserRProcInterval = 0.50f;
            t.ogreQCooldown = 5.6f;
            t.ogreWCooldown = 5.2f;
            t.ogreECooldown = 7.4f;
        }

        /// <summary>
        /// Scales roster hero speeds proportionally around 2.40 u/s (Miravel 2.69, Laser 2.47, Ogre 2.32, Swordsman 2.13)
        /// and applies selective movement-dependent recalibration while keeping ability cadence & hitboxes responsive.
        /// </summary>
        public static void ApplyReferenceMoveSpeed(LaneTuning t, float refSpeed)
        {
            if (t == null) return;
            float clamped = Mathf.Clamp(refSpeed, 1.4f, 6.0f);
            t.referenceMoveSpeed = clamped;
            float ratio = clamped / StandardReferenceSpeed;

            // Proportional roster speeds matching Quick Testing mean (3.8875 u/s) scaled to Standard 2.40 u/s:
            // Miravel 4.35 -> 2.69, Laser 4.00 -> 2.47, Ogre 3.75 -> 2.32, Swordsman 3.45 -> 2.13
            t.luisSpeed = (float)Math.Round(2.69f * ratio, 2);
            t.laserSpeed = (float)Math.Round(2.47f * ratio, 2);
            t.ogreSpeed = (float)Math.Round(2.32f * ratio, 2);
            t.swordsmanSpeed = (float)Math.Round(2.13f * ratio, 2);
            t.allPassiveSpeed = (float)Math.Round(2.28f * ratio, 2);
            t.bombPlanterSpeed = (float)Math.Round(2.44f * ratio, 2);
            float msScaleFromQt = clamped / QuickTestingMeanSpeed;
            t.allPassiveEMsFormula = new StatFormula(
                0.82f * msScaleFromQt,
                0.14f * msScaleFromQt * (t.isStandardMode ? 0.44f : 1f),
                ScalingCurve.Diminishing,
                0.80f * msScaleFromQt,
                55f);

            // Selective movement-dependent mechanics (Sec. 16):
            // - Motor accel/decel adjust proportionally so stopping distance stays snappy (~0.10-0.12s to peak/stop)
            // - Basic projectile speed calibrates modestly slower for honest side-stepping without sluggish feel
            // - Minion travel adjusts cleanly for 45s macro spacing; skillshot shapes & ability cast responsiveness stay sharp
            float accelScale = Mathf.Clamp(ratio * (2.40f / 3.8875f), 0.55f, 1.35f);
            t.motorAcceleration = 26f * Mathf.Lerp(1f, accelScale, 0.55f); // ~20.5 u/s^2 at 2.40
            t.motorDeceleration = 32f * Mathf.Lerp(1f, accelScale, 0.55f); // ~25.2 u/s^2 at 2.40
            t.luisBasicProjSpeed = 16.5f * Mathf.Clamp(0.82f * ratio, 0.65f, 1.25f); // ~13.5 u/s at 2.40
            t.minionSpeed = 2.15f * ratio;
        }
    }
}
