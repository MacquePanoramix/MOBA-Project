using UnityEngine;

namespace Moba.LaneSlice
{
    public struct BotSkillProfile
    {
        public BotDifficulty tier;
        public float reactionDelayMinSec;
        public float reactionDelayMaxSec;
        public float tacticalIntervalSec;
        public float predictionFactor;
        public float aimJitterRad;
        public float dodgeThreshold;
        public float dodgeConsistency;
        public float lastHitToleranceHp;
        public float kitingDiscipline;
        public float timingCheckPassRate;
        public bool useTacticalPlanner;
    }

    /// <summary>
    /// Legal difficulty profiles and deterministic PRNG utilities.
    /// Difficulty scales ONLY reaction latency, prediction fidelity, aim error, dodging,
    /// attack timing, and genuine [F] skill-check accuracy — never stats, CDs, or vision.
    /// </summary>
    public static class LaneBotDifficulty
    {
        public static BotSkillProfile GetProfile(BotDifficulty difficulty)
        {
            switch (difficulty)
            {
                case BotDifficulty.Beginner:
                    return new BotSkillProfile
                    {
                        tier = BotDifficulty.Beginner,
                        reactionDelayMinSec = 0.40f,
                        reactionDelayMaxSec = 0.65f,
                        tacticalIntervalSec = 0.36f,
                        predictionFactor = 0.25f,
                        aimJitterRad = 0.24f,
                        dodgeThreshold = 2.20f,
                        dodgeConsistency = 0.35f,
                        lastHitToleranceHp = 55f,
                        kitingDiscipline = 0.30f,
                        timingCheckPassRate = 0.40f,
                        useTacticalPlanner = false,
                    };

                case BotDifficulty.Intermediate:
                    return new BotSkillProfile
                    {
                        tier = BotDifficulty.Intermediate,
                        reactionDelayMinSec = 0.25f,
                        reactionDelayMaxSec = 0.40f,
                        tacticalIntervalSec = 0.24f,
                        predictionFactor = 0.58f,
                        aimJitterRad = 0.12f,
                        dodgeThreshold = 1.35f,
                        dodgeConsistency = 0.65f,
                        lastHitToleranceHp = 26f,
                        kitingDiscipline = 0.62f,
                        timingCheckPassRate = 0.62f,
                        useTacticalPlanner = true,
                    };

                case BotDifficulty.Expert:
                    return new BotSkillProfile
                    {
                        tier = BotDifficulty.Expert,
                        reactionDelayMinSec = 0.10f,
                        reactionDelayMaxSec = 0.18f,
                        tacticalIntervalSec = 0.10f,
                        predictionFactor = 0.98f,
                        aimJitterRad = 0.012f,
                        dodgeThreshold = 0.55f,
                        dodgeConsistency = 0.97f,
                        lastHitToleranceHp = 3f,
                        kitingDiscipline = 0.97f,
                        timingCheckPassRate = 0.92f,
                        useTacticalPlanner = true,
                    };

                case BotDifficulty.Advanced:
                default:
                    return new BotSkillProfile
                    {
                        tier = BotDifficulty.Advanced,
                        reactionDelayMinSec = 0.15f,
                        reactionDelayMaxSec = 0.25f,
                        tacticalIntervalSec = 0.16f,
                        predictionFactor = 0.85f,
                        aimJitterRad = 0.045f,
                        dodgeThreshold = 0.85f,
                        dodgeConsistency = 0.88f,
                        lastHitToleranceHp = 10f,
                        kitingDiscipline = 0.86f,
                        timingCheckPassRate = 0.80f,
                        useTacticalPlanner = true,
                    };
            }
        }

        public static float SampleReactionDelay(BotSkillProfile skill, int botSeed, int tick)
        {
            float u = DeterministicUnitFloat(botSeed, tick, 17);
            return Mathf.Lerp(skill.reactionDelayMinSec, skill.reactionDelayMaxSec, u);
        }

        public static float DeterministicUnitFloat(int seed, int tick, int salt)
        {
            uint h = (uint)(seed * 747796405) ^ (uint)(tick * 2891336453) ^ (uint)(salt * 277803737);
            h ^= h >> 16;
            h *= 2246822519u;
            h ^= h >> 13;
            h *= 3266489917u;
            h ^= h >> 16;
            return (h & 0x00FFFFFFu) / 16777215f;
        }

        public static float DeterministicSignedFloat(int seed, int tick, int salt)
        {
            return DeterministicUnitFloat(seed, tick, salt) * 2f - 1f;
        }
    }
}
