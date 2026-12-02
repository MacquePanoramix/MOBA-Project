using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace Moba.LaneSlice
{
    public sealed class BatchSimConfig
    {
        public string label = string.Empty;
        public int seed = 1001;
        public MatchModeId matchMode = MatchModeId.SylvanMeridian_6v6;
        public LaneScene.RosterPresetKind presetKind = LaneScene.RosterPresetKind.SixVsSixAsymmetricMirrored;
        public bool swapSides;
        public List<MatchRosterSlot> customRoster;
        public LaneBalanceProfile balanceProfile;
        public float referenceMoveSpeed = 2.40f;
        public BotDifficulty difficulty = BotDifficulty.Advanced;
        public BotBrainKind brainKind = BotBrainKind.V050;
        public bool personalityVariation = true;
        public float maxMatchMinutes = 90f;
        public int ticksPerStepBatch = 1; // 1 = 1x step cadence, 8 = 8x step cadence (must stay tick-identical)
    }

    [Serializable]
    public sealed class HeroSimResult
    {
        public int actorHeroId;
        public string team;
        public string heroName;
        public string role;
        public string difficulty;
        public string brainKind;
        public float personalityAggression;
        public float personalityRisk;
        public float personalityFarm;
        public float personalityCoop;
        public int level;
        public int kills;
        public int deaths;
        public int assists;
        public int creepScore;
        public int monsterKills;
        public int currentGold;
        public int totalGoldEarned;
        public float totalXpEarned;
        public string starterItem;
        public string completedItems;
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
        public int lastHitAttempts;
        public int dodgesAttempted;
        public int skillshotsCast;
        public int windupsPreserved;
        public int goalSwitchCount;
        public float idleTimeSeconds;
        public int botTimingChecksPassed;
        public int botTimingChecksTotal;
    }

    [Serializable]
    public sealed class MatchSimResult
    {
        public string label;
        public int seed;
        public string matchMode;
        public string presetKind;
        public bool swappedSides;
        public string balanceProfileId;
        public string difficulty;
        public string brainKind;
        public bool personalityVariation;
        public bool completedVictory;
        public int winnerTeam;
        public string winnerName;
        public float matchDurationSeconds;
        public int totalTicks;
        public double wallMs;
        public double msPerTick;
        public int blueKills;
        public int redKills;
        public int blueGoldTotal;
        public int redGoldTotal;
        public int blueTowersDestroyed;
        public int redTowersDestroyed;
        public int blueSiegeCaptures;
        public int redSiegeCaptures;
        public int blueProsperityCaptures;
        public int redProsperityCaptures;
        public HeroSimResult[] heroResults = Array.Empty<HeroSimResult>();
    }

    [Serializable]
    public sealed class BatchSimReport
    {
        public string generatedUtc;
        public int matchCount;
        public List<MatchSimResult> matches = new List<MatchSimResult>();
    }

    /// <summary>
    /// Deterministic headless 30 Hz match &amp; batch simulation runner using the exact production
    /// LaneMatch + LaneBot.TickBots loop, with full Section 28 metrics and CSV/JSON export.
    /// </summary>
    public static class LaneMatchSimulator
    {
        public const float FixedDt = 1f / 30f;

        public static List<MatchRosterSlot> BuildRoster(BatchSimConfig cfg)
        {
            List<MatchRosterSlot> roster;
            if (cfg.customRoster != null && cfg.customRoster.Count > 0)
            {
                roster = LaneMatchPresets.CloneRoster(cfg.customRoster);
            }
            else if (cfg.presetKind == LaneScene.RosterPresetKind.SixVsSixMirrored)
            {
                roster = LaneMatchPresets.BuildSixVsSixMirrored(cfg.difficulty, cfg.brainKind, allBots: true);
            }
            else if (cfg.presetKind == LaneScene.RosterPresetKind.OneVsOne)
            {
                roster = new List<MatchRosterSlot>
                {
                    new MatchRosterSlot { slotIndex = 0, heroActorId = 1, team = LaneTeam.Blue, heroId = LaneHeroId.Ogre, control = RosterControlKind.Bot, assignedRole = BotRole.MidSolo, botDifficulty = cfg.difficulty, brainKind = cfg.brainKind },
                    new MatchRosterSlot { slotIndex = 1, heroActorId = 2, team = LaneTeam.Red, heroId = LaneHeroId.Miravel, control = RosterControlKind.Bot, assignedRole = BotRole.MidSolo, botDifficulty = cfg.difficulty, brainKind = cfg.brainKind },
                };
            }
            else if (cfg.presetKind == LaneScene.RosterPresetKind.TwoVsTwo)
            {
                roster = new List<MatchRosterSlot>
                {
                    new MatchRosterSlot { slotIndex = 0, heroActorId = 1, team = LaneTeam.Blue, heroId = LaneHeroId.Ogre, control = RosterControlKind.Bot, assignedRole = BotRole.TopSolo, botDifficulty = cfg.difficulty, brainKind = cfg.brainKind },
                    new MatchRosterSlot { slotIndex = 1, heroActorId = 2, team = LaneTeam.Blue, heroId = LaneHeroId.Miravel, control = RosterControlKind.Bot, assignedRole = BotRole.BotCarry, botDifficulty = cfg.difficulty, brainKind = cfg.brainKind },
                    new MatchRosterSlot { slotIndex = 2, heroActorId = 3, team = LaneTeam.Red, heroId = LaneHeroId.Swordsman, control = RosterControlKind.Bot, assignedRole = BotRole.TopSolo, botDifficulty = cfg.difficulty, brainKind = cfg.brainKind },
                    new MatchRosterSlot { slotIndex = 3, heroActorId = 4, team = LaneTeam.Red, heroId = LaneHeroId.LaserShooter, control = RosterControlKind.Bot, assignedRole = BotRole.BotCarry, botDifficulty = cfg.difficulty, brainKind = cfg.brainKind },
                };
            }
            else
            {
                roster = LaneMatchPresets.BuildSixVsSixAsymmetricMirrored(cfg.difficulty, cfg.brainKind, allBots: true);
            }

            if (cfg.swapSides)
            {
                LaneMatchPresets.SwapTeamSides(roster);
            }
            for (int i = 0; i < roster.Count; i++)
            {
                roster[i].control = RosterControlKind.Bot;
                roster[i].peerId = -1;
                if (cfg.customRoster == null)
                {
                    roster[i].botDifficulty = cfg.difficulty;
                    roster[i].brainKind = cfg.brainKind;
                }
            }
            return roster;
        }

        public static MatchSimResult RunSingleMatch(BatchSimConfig cfg, LaneMap reusableMap = null, int maxTicksOverride = -1)
        {
            if (cfg == null) cfg = new BatchSimConfig();
            LaneTuning tuning = LaneRulesetPresets.Create(cfg.matchMode, cfg.referenceMoveSpeed);
            if (cfg.balanceProfile != null)
            {
                tuning.balanceProfile = cfg.balanceProfile;
            }
            List<MatchRosterSlot> roster = BuildRoster(cfg);
            var match = new LaneMatch(roster, tuning, reusableMap)
            {
                MatchSeed = cfg.seed,
            };

            var blueBus = new BotTeamCommBus(LaneTeam.Blue);
            var redBus = new BotTeamCommBus(LaneTeam.Red);
            var bots = new List<LaneBot>(roster.Count);
            var botById = new Dictionary<int, LaneBot>(roster.Count);

            int bIdx = 0, rIdx = 0;
            for (int i = 0; i < roster.Count; i++)
            {
                MatchRosterSlot sl = roster[i];
                int tIdx = sl.team == LaneTeam.Blue ? bIdx++ : rIdx++;
                BotRole role = sl.assignedRole != BotRole.Auto
                    ? sl.assignedRole
                    : BotRoleUtil.DefaultRoleForIndex(cfg.matchMode, tIdx);
                string lane = BotRoleUtil.PreferredLaneId(role, cfg.matchMode);
                BotTeamCommBus bus = sl.team == LaneTeam.Blue ? blueBus : redBus;
                int pSeed = unchecked(cfg.seed * 397 ^ (sl.heroActorId * 101 + 7));
                BotPersonality personality = BotPersonality.Create(pSeed, cfg.personalityVariation);
                var b = new LaneBot(sl.team, sl.heroActorId, role, sl.brainKind, sl.botDifficulty, personality, bus, lane);
                bots.Add(b);
                botById[sl.heroActorId] = b;
            }

            float maxMatchTimeSec = cfg.maxMatchMinutes * 60f;
            int maxTicksSafety = maxTicksOverride > 0
                ? maxTicksOverride
                : Mathf.CeilToInt((maxMatchTimeSec + tuning.openingPrepSeconds + 30f) * 30f);

            int batchSize = Mathf.Max(1, cfg.ticksPerStepBatch);
            var sw = Stopwatch.StartNew();
            while (!match.IsGameOver && match.MatchTime < maxMatchTimeSec && match.TickCount < maxTicksSafety)
            {
                for (int s = 0; s < batchSize && !match.IsGameOver && match.MatchTime < maxMatchTimeSec && match.TickCount < maxTicksSafety; s++)
                {
                    LaneBot.TickBots(match, bots, FixedDt);
                    match.Tick(FixedDt);
                }
            }
            sw.Stop();

            HeroMatchStats[] rawStats = match.CollectMatchStats();
            var heroResults = new HeroSimResult[rawStats.Length];
            int blueKills = 0, redKills = 0, blueGold = 0, redGold = 0;
            for (int i = 0; i < rawStats.Length; i++)
            {
                HeroMatchStats hs = rawStats[i];
                botById.TryGetValue(hs.actorHeroId, out LaneBot botRef);
                BotDiagnosticState d = botRef != null ? botRef.Diagnostics : null;
                BotPersonality p = botRef != null ? botRef.Personality : BotPersonality.Neutral;

                if (hs.team == LaneTeam.Blue) { blueKills += hs.kills; blueGold += hs.totalGoldEarned; }
                else { redKills += hs.kills; redGold += hs.totalGoldEarned; }

                string starterName = hs.starterItemId > 0 && LaneItems.TryGet(hs.starterItemId, out LaneItemDef sDef, tuning.isStandardMode)
                    ? sDef.Name
                    : "None";
                var completed = new List<string>();
                for (int k = 0; k < hs.completedItemIds.Length; k++)
                {
                    int iid = hs.completedItemIds[k];
                    if (iid > 0 && LaneItems.TryGet(iid, out LaneItemDef iDef, tuning.isStandardMode))
                    {
                        completed.Add(iDef.Name);
                    }
                }

                heroResults[i] = new HeroSimResult
                {
                    actorHeroId = hs.actorHeroId,
                    team = hs.team.ToString(),
                    heroName = LaneNames.ShortName(hs.heroId),
                    role = botRef != null ? BotRoleUtil.ShortLabel(botRef.Role) : "None",
                    difficulty = botRef != null ? botRef.Difficulty.ToString() : cfg.difficulty.ToString(),
                    brainKind = botRef != null ? botRef.BrainKind.ToString() : cfg.brainKind.ToString(),
                    personalityAggression = p.aggression,
                    personalityRisk = p.riskTolerance,
                    personalityFarm = p.farmingPreference,
                    personalityCoop = p.teamCooperation,
                    level = hs.level,
                    kills = hs.kills,
                    deaths = hs.deaths,
                    assists = hs.assists,
                    creepScore = hs.creepScore,
                    monsterKills = hs.monsterKills,
                    currentGold = hs.currentGold,
                    totalGoldEarned = hs.totalGoldEarned,
                    totalXpEarned = hs.totalXpEarned,
                    starterItem = starterName,
                    completedItems = completed.Count > 0 ? string.Join(";", completed) : "None",
                    damageDealtToHeroes = hs.damageDealtToHeroes,
                    damageDealtTotal = hs.damageDealtTotal,
                    damageReceived = hs.damageReceived,
                    healingDone = hs.healingDone,
                    towersDestroyed = hs.towersDestroyed,
                    objectivesCaptured = hs.objectivesCaptured,
                    castsQ = hs.castsQ,
                    castsW = hs.castsW,
                    castsE = hs.castsE,
                    castsR = hs.castsR,
                    timingChecksPassed = hs.timingChecksPassed,
                    timingChecksFailed = hs.timingChecksFailed,
                    allPassiveAwakenings = hs.allPassiveAwakenings,
                    bombsPlanted = hs.bombsPlanted,
                    bombsDetonated = hs.bombsDetonated,
                    lastHitAttempts = d != null ? d.lastHitAttempts : 0,
                    dodgesAttempted = d != null ? d.dodgesAttempted : 0,
                    skillshotsCast = d != null ? d.skillshotsCast : 0,
                    windupsPreserved = d != null ? d.windupsPreserved : 0,
                    goalSwitchCount = d != null ? d.goalSwitchCount : 0,
                    idleTimeSeconds = d != null ? d.idleTimeSeconds : 0f,
                    botTimingChecksPassed = d != null ? d.timingChecksPassed : 0,
                    botTimingChecksTotal = d != null ? d.timingChecksTotal : 0,
                };
            }

            double wallMs = sw.Elapsed.TotalMilliseconds;
            int ticks = Mathf.Max(1, match.TickCount);
            return new MatchSimResult
            {
                label = string.IsNullOrEmpty(cfg.label) ? $"{cfg.presetKind}_{cfg.seed}" : cfg.label,
                seed = cfg.seed,
                matchMode = cfg.matchMode.ToString(),
                presetKind = cfg.presetKind.ToString(),
                swappedSides = cfg.swapSides,
                balanceProfileId = tuning.balanceProfile != null ? tuning.balanceProfile.profileId : "legacy",
                difficulty = cfg.difficulty.ToString(),
                brainKind = cfg.brainKind.ToString(),
                personalityVariation = cfg.personalityVariation,
                completedVictory = match.IsGameOver,
                winnerTeam = match.WinnerTeam,
                winnerName = match.WinnerTeam == 0 ? "Blue" : (match.WinnerTeam == 1 ? "Red" : "Timeout"),
                matchDurationSeconds = match.MatchTime,
                totalTicks = match.TickCount,
                wallMs = wallMs,
                msPerTick = wallMs / ticks,
                blueKills = blueKills,
                redKills = redKills,
                blueGoldTotal = blueGold,
                redGoldTotal = redGold,
                blueTowersDestroyed = match.BlueTowersDestroyed,
                redTowersDestroyed = match.RedTowersDestroyed,
                blueSiegeCaptures = match.BlueSiegeCaptures,
                redSiegeCaptures = match.RedSiegeCaptures,
                blueProsperityCaptures = match.BlueProsperityCaptures,
                redProsperityCaptures = match.RedProsperityCaptures,
                heroResults = heroResults,
            };
        }

        public static List<MatchSimResult> RunBatch(IReadOnlyList<BatchSimConfig> configs)
        {
            var results = new List<MatchSimResult>(configs != null ? configs.Count : 0);
            if (configs == null || configs.Count == 0) return results;

            var mapCache = new Dictionary<MatchModeId, LaneMap>();
            for (int i = 0; i < configs.Count; i++)
            {
                BatchSimConfig cfg = configs[i];
                if (!mapCache.TryGetValue(cfg.matchMode, out LaneMap sharedMap))
                {
                    LaneTuning tmpT = LaneRulesetPresets.Create(cfg.matchMode, cfg.referenceMoveSpeed);
                    sharedMap = new LaneMap(tmpT);
                    mapCache[cfg.matchMode] = sharedMap;
                }
                results.Add(RunSingleMatch(cfg, sharedMap));
            }
            return results;
        }

        public static void ExportCsv(IReadOnlyList<MatchSimResult> results, string matchCsvPath, string heroCsvPath)
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            if (!string.IsNullOrEmpty(matchCsvPath))
            {
                EnsureParentDir(matchCsvPath);
                var sb = new StringBuilder();
                sb.AppendLine("label,seed,matchMode,presetKind,swappedSides,balanceProfileId,difficulty,brainKind,personalityVariation,completedVictory,winnerTeam,winnerName,matchDurationSeconds,totalTicks,wallMs,msPerTick,blueKills,redKills,blueGoldTotal,redGoldTotal,blueTowersDestroyed,redTowersDestroyed,blueSiegeCaptures,redSiegeCaptures,blueProsperityCaptures,redProsperityCaptures");
                for (int i = 0; i < results.Count; i++)
                {
                    MatchSimResult m = results[i];
                    sb.AppendLine(string.Join(",",
                        CsvEscape(m.label),
                        m.seed.ToString(inv),
                        CsvEscape(m.matchMode),
                        CsvEscape(m.presetKind),
                        m.swappedSides ? "true" : "false",
                        CsvEscape(m.balanceProfileId),
                        CsvEscape(m.difficulty),
                        CsvEscape(m.brainKind),
                        m.personalityVariation ? "true" : "false",
                        m.completedVictory ? "true" : "false",
                        m.winnerTeam.ToString(inv),
                        CsvEscape(m.winnerName),
                        m.matchDurationSeconds.ToString("0.00", inv),
                        m.totalTicks.ToString(inv),
                        m.wallMs.ToString("0.00", inv),
                        m.msPerTick.ToString("0.000", inv),
                        m.blueKills.ToString(inv),
                        m.redKills.ToString(inv),
                        m.blueGoldTotal.ToString(inv),
                        m.redGoldTotal.ToString(inv),
                        m.blueTowersDestroyed.ToString(inv),
                        m.redTowersDestroyed.ToString(inv),
                        m.blueSiegeCaptures.ToString(inv),
                        m.redSiegeCaptures.ToString(inv),
                        m.blueProsperityCaptures.ToString(inv),
                        m.redProsperityCaptures.ToString(inv)));
                }
                File.WriteAllText(matchCsvPath, sb.ToString(), new UTF8Encoding(false));
            }

            if (!string.IsNullOrEmpty(heroCsvPath))
            {
                EnsureParentDir(heroCsvPath);
                var hsb = new StringBuilder();
                hsb.AppendLine("matchLabel,seed,balanceProfileId,actorHeroId,team,heroName,role,difficulty,brainKind,level,kills,deaths,assists,creepScore,monsterKills,currentGold,totalGoldEarned,totalXpEarned,starterItem,completedItems,damageDealtToHeroes,damageDealtTotal,damageReceived,healingDone,towersDestroyed,objectivesCaptured,castsQ,castsW,castsE,castsR,timingChecksPassed,timingChecksFailed,allPassiveAwakenings,bombsPlanted,bombsDetonated,lastHitAttempts,dodgesAttempted,skillshotsCast,windupsPreserved,goalSwitchCount,idleTimeSeconds");
                for (int i = 0; i < results.Count; i++)
                {
                    MatchSimResult m = results[i];
                    if (m.heroResults == null) continue;
                    for (int hi = 0; hi < m.heroResults.Length; hi++)
                    {
                        HeroSimResult hr = m.heroResults[hi];
                        hsb.AppendLine(string.Join(",",
                            CsvEscape(m.label),
                            m.seed.ToString(inv),
                            CsvEscape(m.balanceProfileId),
                            hr.actorHeroId.ToString(inv),
                            CsvEscape(hr.team),
                            CsvEscape(hr.heroName),
                            CsvEscape(hr.role),
                            CsvEscape(hr.difficulty),
                            CsvEscape(hr.brainKind),
                            hr.level.ToString(inv),
                            hr.kills.ToString(inv),
                            hr.deaths.ToString(inv),
                            hr.assists.ToString(inv),
                            hr.creepScore.ToString(inv),
                            hr.monsterKills.ToString(inv),
                            hr.currentGold.ToString(inv),
                            hr.totalGoldEarned.ToString(inv),
                            hr.totalXpEarned.ToString("0.0", inv),
                            CsvEscape(hr.starterItem),
                            CsvEscape(hr.completedItems),
                            hr.damageDealtToHeroes.ToString("0.0", inv),
                            hr.damageDealtTotal.ToString("0.0", inv),
                            hr.damageReceived.ToString("0.0", inv),
                            hr.healingDone.ToString("0.0", inv),
                            hr.towersDestroyed.ToString(inv),
                            hr.objectivesCaptured.ToString(inv),
                            hr.castsQ.ToString(inv),
                            hr.castsW.ToString(inv),
                            hr.castsE.ToString(inv),
                            hr.castsR.ToString(inv),
                            hr.timingChecksPassed.ToString(inv),
                            hr.timingChecksFailed.ToString(inv),
                            hr.allPassiveAwakenings.ToString(inv),
                            hr.bombsPlanted.ToString(inv),
                            hr.bombsDetonated.ToString(inv),
                            hr.lastHitAttempts.ToString(inv),
                            hr.dodgesAttempted.ToString(inv),
                            hr.skillshotsCast.ToString(inv),
                            hr.windupsPreserved.ToString(inv),
                            hr.goalSwitchCount.ToString(inv),
                            hr.idleTimeSeconds.ToString("0.00", inv)));
                    }
                }
                File.WriteAllText(heroCsvPath, hsb.ToString(), new UTF8Encoding(false));
            }
        }

        public static void ExportJson(IReadOnlyList<MatchSimResult> results, string jsonPath)
        {
            if (string.IsNullOrEmpty(jsonPath)) return;
            EnsureParentDir(jsonPath);
            var report = new BatchSimReport
            {
                generatedUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                matchCount = results != null ? results.Count : 0,
            };
            if (results != null) report.matches.AddRange(results);
            File.WriteAllText(jsonPath, JsonUtility.ToJson(report, prettyPrint: true), new UTF8Encoding(false));
        }

        private static void EnsureParentDir(string path)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
        }

        private static string CsvEscape(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            if (s.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0)
            {
                return "\"" + s.Replace("\"", "\"\"") + "\"";
            }
            return s;
        }
    }
}
