using System.Collections.Generic;

namespace Moba.LaneSlice
{
    /// <summary>
    /// Canonical match roster builders and side-swap / cloning utilities for 1v1..6v6 matches.
    /// Separates hero selection from strategic role assignment (TopSolo, MidSolo, BotCarry, Support, SafeJungle, AdvancedJungle).
    /// </summary>
    public static class LaneMatchPresets
    {
        public static readonly BotRole[] SixVsSixRoleOrder =
        {
            BotRole.TopSolo,
            BotRole.MidSolo,
            BotRole.BotCarry,
            BotRole.Support,
            BotRole.SafeJungle,
            BotRole.AdvancedJungle,
        };

        public static List<MatchRosterSlot> BuildSixVsSixMirrored(
            BotDifficulty diff = BotDifficulty.Advanced,
            BotBrainKind brain = BotBrainKind.V050,
            bool allBots = false)
        {
            LaneHeroId[] heroes =
            {
                LaneHeroId.Ogre,
                LaneHeroId.LaserShooter,
                LaneHeroId.AllPassive,
                LaneHeroId.Miravel,
                LaneHeroId.Swordsman,
                LaneHeroId.BombPlanter,
            };

            var list = new List<MatchRosterSlot>(12);
            for (int i = 0; i < 6; i++)
            {
                bool isHostHuman = !allBots && i == 0;
                list.Add(new MatchRosterSlot
                {
                    slotIndex = i,
                    heroActorId = i + 1,
                    peerId = isHostHuman ? 0 : -1,
                    team = LaneTeam.Blue,
                    heroId = heroes[i],
                    control = isHostHuman ? RosterControlKind.Human : RosterControlKind.Bot,
                    displayName = isHostHuman ? "Player 1" : $"Blue {BotRoleUtil.ShortLabel(SixVsSixRoleOrder[i])}",
                    assignedRole = SixVsSixRoleOrder[i],
                    botDifficulty = diff,
                    brainKind = brain,
                });
            }
            for (int i = 0; i < 6; i++)
            {
                list.Add(new MatchRosterSlot
                {
                    slotIndex = 6 + i,
                    heroActorId = 7 + i,
                    peerId = -1,
                    team = LaneTeam.Red,
                    heroId = heroes[i],
                    control = RosterControlKind.Bot,
                    displayName = $"Red {BotRoleUtil.ShortLabel(SixVsSixRoleOrder[i])}",
                    assignedRole = SixVsSixRoleOrder[i],
                    botDifficulty = diff,
                    brainKind = brain,
                });
            }
            return list;
        }

        public static List<MatchRosterSlot> BuildSixVsSixAsymmetricMirrored(
            BotDifficulty diff = BotDifficulty.Advanced,
            BotBrainKind brain = BotBrainKind.V050,
            bool allBots = false)
        {
            LaneHeroId[] blueHeroes =
            {
                LaneHeroId.Ogre,         // Top
                LaneHeroId.LaserShooter, // Mid
                LaneHeroId.AllPassive,   // Bottom carry
                LaneHeroId.Miravel,      // Support
                LaneHeroId.Swordsman,    // Safe Jungle
                LaneHeroId.BombPlanter,  // Advanced Jungle
            };
            LaneHeroId[] redHeroes =
            {
                LaneHeroId.Swordsman,    // Top
                LaneHeroId.Miravel,      // Mid
                LaneHeroId.LaserShooter, // Bottom carry
                LaneHeroId.BombPlanter,  // Support
                LaneHeroId.AllPassive,   // Safe Jungle
                LaneHeroId.Ogre,         // Advanced Jungle
            };

            var list = new List<MatchRosterSlot>(12);
            for (int i = 0; i < 6; i++)
            {
                bool isHostHuman = !allBots && i == 0;
                list.Add(new MatchRosterSlot
                {
                    slotIndex = i,
                    heroActorId = i + 1,
                    peerId = isHostHuman ? 0 : -1,
                    team = LaneTeam.Blue,
                    heroId = blueHeroes[i],
                    control = isHostHuman ? RosterControlKind.Human : RosterControlKind.Bot,
                    displayName = isHostHuman ? "Player 1" : $"Blue {BotRoleUtil.ShortLabel(SixVsSixRoleOrder[i])}",
                    assignedRole = SixVsSixRoleOrder[i],
                    botDifficulty = diff,
                    brainKind = brain,
                });
            }
            for (int i = 0; i < 6; i++)
            {
                list.Add(new MatchRosterSlot
                {
                    slotIndex = 6 + i,
                    heroActorId = 7 + i,
                    peerId = -1,
                    team = LaneTeam.Red,
                    heroId = redHeroes[i],
                    control = RosterControlKind.Bot,
                    displayName = $"Red {BotRoleUtil.ShortLabel(SixVsSixRoleOrder[i])}",
                    assignedRole = SixVsSixRoleOrder[i],
                    botDifficulty = diff,
                    brainKind = brain,
                });
            }
            return list;
        }

        public static List<MatchRosterSlot> BuildEqualTeamRoster(
            int teamSize,
            MatchModeId mode = MatchModeId.SylvanMeridian_6v6,
            BotDifficulty diff = BotDifficulty.Advanced,
            BotBrainKind brain = BotBrainKind.V050,
            bool allBots = false,
            LaneHeroId hostHero = LaneHeroId.Ogre,
            LaneHeroId rivalHero = LaneHeroId.Miravel,
            bool mirrored = false)
        {
            int n = teamSize < 1 ? 1 : (teamSize > 6 ? 6 : teamSize);
            LaneHeroId[] defaultBlue =
            {
                LaneHeroId.Ogre,
                LaneHeroId.LaserShooter,
                LaneHeroId.AllPassive,
                LaneHeroId.Miravel,
                LaneHeroId.Swordsman,
                LaneHeroId.BombPlanter,
            };
            LaneHeroId[] asymRed =
            {
                LaneHeroId.Swordsman,
                LaneHeroId.Miravel,
                LaneHeroId.LaserShooter,
                LaneHeroId.BombPlanter,
                LaneHeroId.AllPassive,
                LaneHeroId.Ogre,
            };

            var list = new List<MatchRosterSlot>(n * 2);
            for (int i = 0; i < n; i++)
            {
                bool isHostHuman = !allBots && i == 0;
                BotRole role = BotRoleUtil.DefaultRoleForIndex(mode, i, n);
                LaneHeroId hero = isHostHuman ? hostHero : defaultBlue[i % defaultBlue.Length];
                if (allBots && i == 0) hero = defaultBlue[0];
                list.Add(new MatchRosterSlot
                {
                    slotIndex = i,
                    heroActorId = i + 1,
                    peerId = isHostHuman ? 0 : -1,
                    team = LaneTeam.Blue,
                    heroId = hero,
                    control = isHostHuman ? RosterControlKind.Human : RosterControlKind.Bot,
                    displayName = isHostHuman ? "Player 1" : $"Blue {BotRoleUtil.ShortLabel(role)}",
                    assignedRole = role,
                    botDifficulty = diff,
                    brainKind = brain,
                });
            }
            for (int i = 0; i < n; i++)
            {
                BotRole role = BotRoleUtil.DefaultRoleForIndex(mode, i, n);
                LaneHeroId hero = n == 1
                    ? rivalHero
                    : (mirrored ? defaultBlue[i % defaultBlue.Length] : asymRed[i % asymRed.Length]);
                list.Add(new MatchRosterSlot
                {
                    slotIndex = n + i,
                    heroActorId = n + 1 + i,
                    peerId = -1,
                    team = LaneTeam.Red,
                    heroId = hero,
                    control = RosterControlKind.Bot,
                    displayName = $"Red {BotRoleUtil.ShortLabel(role)}",
                    assignedRole = role,
                    botDifficulty = diff,
                    brainKind = brain,
                });
            }
            return list;
        }

        public static void SwapTeamSides(List<MatchRosterSlot> roster)
        {
            if (roster == null || roster.Count == 0) return;
            for (int i = 0; i < roster.Count; i++)
            {
                MatchRosterSlot sl = roster[i];
                sl.team = sl.team == LaneTeam.Blue ? LaneTeam.Red : LaneTeam.Blue;
                if (sl.control == RosterControlKind.Bot)
                {
                    sl.displayName = $"{sl.team} {BotRoleUtil.ShortLabel(sl.assignedRole)}";
                }
            }

            var ordered = new List<MatchRosterSlot>(roster.Count);
            for (int i = 0; i < roster.Count; i++)
            {
                if (roster[i].team == LaneTeam.Blue) ordered.Add(roster[i]);
            }
            for (int i = 0; i < roster.Count; i++)
            {
                if (roster[i].team == LaneTeam.Red) ordered.Add(roster[i]);
            }
            roster.Clear();
            for (int i = 0; i < ordered.Count; i++)
            {
                ordered[i].slotIndex = i;
                ordered[i].heroActorId = i + 1;
                roster.Add(ordered[i]);
            }
        }

        public static List<MatchRosterSlot> CloneRoster(IReadOnlyList<MatchRosterSlot> src)
        {
            var copy = new List<MatchRosterSlot>(src != null ? src.Count : 0);
            if (src == null) return copy;
            for (int i = 0; i < src.Count; i++)
            {
                MatchRosterSlot s = src[i];
                if (s == null) continue;
                copy.Add(new MatchRosterSlot
                {
                    slotIndex = s.slotIndex,
                    heroActorId = s.heroActorId,
                    peerId = s.peerId,
                    team = s.team,
                    heroId = s.heroId,
                    control = s.control,
                    displayName = s.displayName,
                    assignedRole = s.assignedRole,
                    botDifficulty = s.botDifficulty,
                    brainKind = s.brainKind,
                });
            }
            return copy;
        }
    }
}
