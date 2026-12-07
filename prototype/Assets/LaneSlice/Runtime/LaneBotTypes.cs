using System;
using UnityEngine;

namespace Moba.LaneSlice
{
    public enum BotRole : byte
    {
        Auto = 0,
        TopSolo = 1,
        MidSolo = 2,
        BotCarry = 3,
        Support = 4,
        SafeJungle = 5,
        AdvancedJungle = 6,
    }

    public enum BotBrainKind : byte
    {
        V050 = 0,
        LegacyV04 = 1,
        V060 = 2,
    }

    public enum BotDifficulty : byte
    {
        Beginner = 0,
        Intermediate = 1,
        Advanced = 2,
        Expert = 3,
    }

    public enum BotMacroGoalKind : byte
    {
        Farm = 0,
        Trade = 1,
        Push = 2,
        Freeze = 3,
        SlowPush = 4,
        Defend = 5,
        Gank = 6,
        Countergank = 7,
        Roam = 8,
        Ward = 9,
        Shop = 10,
        Recall = 11,
        Invade = 12,
        ProtectAlly = 13,
        ContestObjective = 14,
        Siege = 15,
        Retreat = 16,
        Regroup = 17,
    }

    public enum BotPingKind : byte
    {
        ApproachingLane = 0,
        RequestGank = 1,
        PreparingEngage = 2,
        Retreating = 3,
        EnemyMissing = 4,
        DefendTower = 5,
        PushWave = 6,
        ContestObjective = 7,
        RequestVision = 8,
        NeedAssistance = 9,
        PreparingRecall = 10,
    }

    public enum BotBuildArchetype : byte
    {
        BruiserTank = 0,
        AdSkirmisher = 1,
        IntAmpCaster = 2,
        SupportUtility = 3,
        SustainDuelist = 4,
        BombSpecialist = 5,
    }

    public enum BotFightStance : byte
    {
        Disengage = 0,
        PokeAndKite = 1,
        ShortTrade = 2,
        AllInCommit = 3,
    }

    public enum BotSpecialistKind : byte
    {
        None = 0,
        LaneFarmer = 1,
        MacroObjective = 2,
        TeamfightBrawler = 3,
        SplitPushSiege = 4,
        JungleTempo = 5,
        DefensiveCounter = 6,
    }

    [Serializable]
    public struct BotPersonality
    {
        public int seed;
        public bool variationEnabled;
        public float aggression;        // [0.5 .. 1.5]
        public float riskTolerance;     // [0.5 .. 1.5]
        public float farmingPreference; // [0.5 .. 1.5]
        public float teamCooperation;   // [0.5 .. 1.5]
        public float exploration;       // [0.5 .. 1.5]
        public float roamingPreference; // [0.5 .. 1.5]

        public static BotPersonality Neutral => new BotPersonality
        {
            seed = 0,
            variationEnabled = false,
            aggression = 1f,
            riskTolerance = 1f,
            farmingPreference = 1f,
            teamCooperation = 1f,
            exploration = 1f,
            roamingPreference = 1f,
        };

        public static BotPersonality Create(int seed, bool enableVariation)
        {
            if (!enableVariation)
            {
                BotPersonality neutral = Neutral;
                neutral.seed = seed;
                return neutral;
            }

            uint s = (uint)(seed * 747796405 + 2891336453);
            return new BotPersonality
            {
                seed = seed,
                variationEnabled = true,
                aggression = NextFactor(ref s),
                riskTolerance = NextFactor(ref s),
                farmingPreference = NextFactor(ref s),
                teamCooperation = NextFactor(ref s),
                exploration = NextFactor(ref s),
                roamingPreference = NextFactor(ref s),
            };
        }

        private static float NextFactor(ref uint state)
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            float u = (state & 0xFFFFu) / 65535f;
            return Mathf.Lerp(0.75f, 1.25f, u);
        }
    }

    public static class BotRoleUtil
    {
        public static BotRole FromLaneString(string lane)
        {
            if (string.IsNullOrEmpty(lane)) return BotRole.Auto;
            if (string.Equals(lane, "Top", StringComparison.OrdinalIgnoreCase)) return BotRole.TopSolo;
            if (string.Equals(lane, "Mid", StringComparison.OrdinalIgnoreCase)) return BotRole.MidSolo;
            if (string.Equals(lane, "Bot", StringComparison.OrdinalIgnoreCase)) return BotRole.BotCarry;
            if (string.Equals(lane, "Support", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(lane, "Supp", StringComparison.OrdinalIgnoreCase))
            {
                return BotRole.Support;
            }
            if (string.Equals(lane, "SafeJungle", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(lane, "Jungle", StringComparison.OrdinalIgnoreCase))
            {
                return BotRole.SafeJungle;
            }
            if (string.Equals(lane, "AdvJungle", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(lane, "AdvancedJungle", StringComparison.OrdinalIgnoreCase))
            {
                return BotRole.AdvancedJungle;
            }
            return BotRole.Auto;
        }

        public static BotRole DefaultRoleForIndex(MatchModeId mode, int teamSlotIndex, int teamSize = 6)
        {
            if (mode == MatchModeId.QuickTesting_WoodlandLane || mode == MatchModeId.Standard_OneLane)
            {
                return BotRole.MidSolo;
            }
            if (mode == MatchModeId.Standard_TwoLane)
            {
                if (teamSize <= 1) return BotRole.TopSolo;
                switch (teamSlotIndex % 3)
                {
                    case 0: return BotRole.TopSolo;
                    case 1: return BotRole.BotCarry;
                    default: return BotRole.SafeJungle;
                }
            }
            // Equal 1v1..6v6 role progression on 3-lane Sylvan Meridian
            switch (Mathf.Clamp(teamSize, 1, 6))
            {
                case 1:
                    return BotRole.MidSolo;
                case 2:
                    return (teamSlotIndex % 2 == 0) ? BotRole.TopSolo : BotRole.BotCarry;
                case 3:
                    switch (teamSlotIndex % 3)
                    {
                        case 0: return BotRole.TopSolo;
                        case 1: return BotRole.MidSolo;
                        default: return BotRole.BotCarry;
                    }
                case 4:
                    switch (teamSlotIndex % 4)
                    {
                        case 0: return BotRole.TopSolo;
                        case 1: return BotRole.MidSolo;
                        case 2: return BotRole.BotCarry;
                        default: return BotRole.SafeJungle;
                    }
                case 5:
                    switch (teamSlotIndex % 5)
                    {
                        case 0: return BotRole.TopSolo;
                        case 1: return BotRole.MidSolo;
                        case 2: return BotRole.BotCarry;
                        case 3: return BotRole.Support;
                        default: return BotRole.SafeJungle;
                    }
                default:
                    switch (teamSlotIndex % 6)
                    {
                        case 0: return BotRole.TopSolo;
                        case 1: return BotRole.MidSolo;
                        case 2: return BotRole.BotCarry;
                        case 3: return BotRole.Support;
                        case 4: return BotRole.SafeJungle;
                        default: return BotRole.AdvancedJungle;
                    }
            }
        }

        public static string PreferredLaneId(BotRole role, MatchModeId mode)
        {
            if (mode == MatchModeId.QuickTesting_WoodlandLane || mode == MatchModeId.Standard_OneLane)
            {
                return "Mid";
            }
            if (mode == MatchModeId.Standard_TwoLane)
            {
                if (role == BotRole.TopSolo) return "Top";
                return "Bot";
            }
            switch (role)
            {
                case BotRole.TopSolo: return "Top";
                case BotRole.BotCarry:
                case BotRole.Support: return "Bot";
                default: return "Mid";
            }
        }

        public static string ShortLabel(BotRole role)
        {
            switch (role)
            {
                case BotRole.TopSolo: return "TopSolo";
                case BotRole.MidSolo: return "MidSolo";
                case BotRole.BotCarry: return "BotCarry";
                case BotRole.Support: return "Support";
                case BotRole.SafeJungle: return "SafeJg";
                case BotRole.AdvancedJungle: return "AdvJg";
                default: return "Auto";
            }
        }

        public static bool IsJungler(BotRole role) => role == BotRole.SafeJungle || role == BotRole.AdvancedJungle;
    }

    public sealed class BotDiagnosticState
    {
        public int actorHeroId;
        public LaneTeam team;
        public LaneHeroId heroId;
        public BotRole role;
        public BotBrainKind brainKind;
        public BotDifficulty difficulty;
        public BotMacroGoalKind currentGoal = BotMacroGoalKind.Farm;
        public float goalScore;
        public float goalCommitAge;
        public int goalSwitchCount;
        public Vector2 goalTargetPos;
        public BotBuildArchetype buildArchetype;
        public int nextTargetItemId;
        public int visibleEnemyCount;
        public int knownEnemyCount;
        public int activePingCount;
        public string lastPingSummary = string.Empty;
        public int trackedCampCount;
        public float idleTimeSeconds;
        public int lastDecisionTick;
        public int lastHitAttempts;
        public int dodgesAttempted;
        public BotFightStance fightStance;
        public string tacticalAction = string.Empty;
        public int skillshotsCast;
        public int windupsPreserved;
        public int timingChecksPassed;
        public int timingChecksTotal;
        public string lastAbandonReason = string.Empty;
        public string topUtilitySummary = string.Empty;
        public int selectedTargetId;
        public float localThreatScore;
        public string heroDecisionState = string.Empty;
        public int lookaheadEvaluations;
        public float lookaheadTotalMs;
        public string lookaheadBestPlan = string.Empty;
        public float lookaheadBestScore;
        public bool usedLearnedPolicy;
        public int starterBoughtId;
        public bool starterPurchaseSuccess;
        public string starterSuitabilityReason = string.Empty;
        public string lastShopChoiceReason = string.Empty;
        public int shopReevaluations;
        public string strategicSequencePlan = string.Empty;
        public int lookaheadPredSamples;
        public float lookaheadPredDamageMae;
    }
}
