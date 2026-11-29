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

            ApplyReferenceMoveSpeed(t, referenceMoveSpeed);
            return t;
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
