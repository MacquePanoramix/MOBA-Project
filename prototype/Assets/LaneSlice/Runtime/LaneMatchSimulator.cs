using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

namespace Moba.LaneSlice
{
    public sealed class BatchSimConfig
    {
        public string label = string.Empty;
        public int seed = 1001;
        public MatchModeId matchMode = MatchModeId.SylvanMeridian_6v6;
        public RosterPresetKind presetKind = RosterPresetKind.SixVsSixAsymmetricMirrored;
        public bool swapSides;
        public List<MatchRosterSlot> customRoster;
        public LaneBalanceProfile balanceProfile;
        public float referenceMoveSpeed = 2.40f;
        public BotDifficulty difficulty = BotDifficulty.Advanced;
        public BotBrainKind brainKind = BotBrainKind.V050;
        public BotBrainKind? redBrainOverride;
        public BotDifficulty? redDifficultyOverride;
        public BotPolicyConfig bluePolicy;
        public BotPolicyConfig redPolicy;
        public bool personalityVariation = true;
        public float maxMatchMinutes = 90f;
        public int ticksPerStepBatch = 1; // 1 = 1x step cadence, 8 = 8x step cadence (must stay tick-identical)
        public bool enableAnomalyTracking = true;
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
        public AnomalyRecord[] anomalies = Array.Empty<AnomalyRecord>();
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
    /// LaneMatch + LaneBot.TickBots loop, with full Section 28 metrics, thread-safe Parallel execution,
    /// autonomous anomaly detection, deterministic replay slicing, and CSV/JSON export.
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
            else if (cfg.presetKind == RosterPresetKind.SixVsSixMirrored)
            {
                roster = LaneMatchPresets.BuildSixVsSixMirrored(cfg.difficulty, cfg.brainKind, allBots: true);
            }
            else if (cfg.presetKind == RosterPresetKind.OneVsOne)
            {
                roster = LaneMatchPresets.BuildEqualTeamRoster(1, cfg.matchMode, cfg.difficulty, cfg.brainKind, allBots: true);
            }
            else if (cfg.presetKind == RosterPresetKind.TwoVsTwo)
            {
                roster = LaneMatchPresets.BuildEqualTeamRoster(2, cfg.matchMode, cfg.difficulty, cfg.brainKind, allBots: true);
            }
            else if (cfg.presetKind == RosterPresetKind.ThreeVsThree)
            {
                roster = LaneMatchPresets.BuildEqualTeamRoster(3, cfg.matchMode, cfg.difficulty, cfg.brainKind, allBots: true);
            }
            else if (cfg.presetKind == RosterPresetKind.FourVsFour)
            {
                roster = LaneMatchPresets.BuildEqualTeamRoster(4, cfg.matchMode, cfg.difficulty, cfg.brainKind, allBots: true);
            }
            else if (cfg.presetKind == RosterPresetKind.FiveVsFive)
            {
                roster = LaneMatchPresets.BuildEqualTeamRoster(5, cfg.matchMode, cfg.difficulty, cfg.brainKind, allBots: true);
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
                    bool useRedOverride = roster[i].team == LaneTeam.Red;
                    roster[i].botDifficulty = useRedOverride && cfg.redDifficultyOverride.HasValue
                        ? cfg.redDifficultyOverride.Value : cfg.difficulty;
                    roster[i].brainKind = useRedOverride && cfg.redBrainOverride.HasValue
                        ? cfg.redBrainOverride.Value : cfg.brainKind;
                }
            }
            return roster;
        }

        private static void SetupMatchAndBots(
            BatchSimConfig cfg,
            LaneMap reusableMap,
            out LaneTuning tuning,
            out LaneMatch match,
            out List<LaneBot> bots,
            out Dictionary<int, LaneBot> botById)
        {
            tuning = LaneRulesetPresets.Create(cfg.matchMode, cfg.referenceMoveSpeed);
            if (cfg.balanceProfile != null)
            {
                tuning.balanceProfile = cfg.balanceProfile;
            }
            List<MatchRosterSlot> roster = BuildRoster(cfg);
            match = new LaneMatch(roster, tuning, reusableMap)
            {
                MatchSeed = cfg.seed,
            };

            var blueBus = new BotTeamCommBus(LaneTeam.Blue);
            var redBus = new BotTeamCommBus(LaneTeam.Red);
            bots = new List<LaneBot>(roster.Count);
            botById = new Dictionary<int, LaneBot>(roster.Count);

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
                int pSeed = unchecked(cfg.seed * 397 ^ ((tIdx + 1) * 101 + (int)sl.heroId * 17 + 7));
                BotPersonality personality = BotPersonality.Create(pSeed, cfg.personalityVariation);
                BotPolicyConfig pol = sl.team == LaneTeam.Blue ? cfg.bluePolicy : cfg.redPolicy;
                var b = new LaneBot(sl.team, sl.heroActorId, role, sl.brainKind, sl.botDifficulty, personality, bus, lane, pol);
                bots.Add(b);
                botById[sl.heroActorId] = b;
            }
        }

        public static MatchSimResult RunSingleMatch(BatchSimConfig cfg, LaneMap reusableMap = null, int maxTicksOverride = -1)
        {
            if (cfg == null) cfg = new BatchSimConfig();
            SetupMatchAndBots(cfg, reusableMap, out LaneTuning tuning, out LaneMatch match, out List<LaneBot> bots, out Dictionary<int, LaneBot> botById);

            LaneMatchAnomalyTracker tracker = cfg.enableAnomalyTracking
                ? new LaneMatchAnomalyTracker(cfg.seed, tuning, match.Map)
                : null;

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
                    LaneSnapshot tickSnap = LaneBot.TickBotsWithSnapshot(match, bots, FixedDt);
                    if (tracker != null && tickSnap != null)
                    {
                        tracker.ObserveTick(tickSnap, bots, FixedDt);
                    }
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
            var result = new MatchSimResult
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

            BotTrajectorySink blueSink = cfg.bluePolicy?.GetTrajectorySink();
            BotTrajectorySink redSink = cfg.redPolicy?.GetTrajectorySink();
            LaneSnapshot finalSnap = (blueSink != null || redSink != null || tracker != null) ? match.Snapshot() : null;

            if (blueSink != null)
            {
                StampTerminalTrajectorySink(blueSink, cfg.seed, match, finalSnap, result);
            }
            if (redSink != null && !ReferenceEquals(redSink, blueSink))
            {
                StampTerminalTrajectorySink(redSink, cfg.seed, match, finalSnap, result);
            }

            if (tracker != null)
            {
                tracker.ObserveTick(finalSnap, bots, FixedDt);
                tracker.FinalizeMatch(result, finalSnap);
                if (tracker.Anomalies.Count > 0)
                {
                    var arr = new AnomalyRecord[tracker.Anomalies.Count];
                    for (int ai = 0; ai < tracker.Anomalies.Count; ai++) arr[ai] = tracker.Anomalies[ai];
                    result.anomalies = arr;
                }
            }

            return result;
        }

        internal static void StampTerminalTrajectorySink(
            BotTrajectorySink sink,
            int matchSeed,
            LaneMatch match,
            LaneSnapshot endSnap,
            MatchSimResult res)
        {
            if (sink == null || match == null || endSnap == null) return;
            sink.MatchSeed = matchSeed;
            sink.WinnerTeam = match.WinnerTeam;
            sink.CompletedVictory = match.IsGameOver;
            sink.MatchEndTime = match.MatchTime;
            sink.WasTruncated = res == null || !res.completedVictory;
            sink.TerminalPotentialState = LaneMatch.ComputePotentialState(endSnap, sink.TrackedTeam);
            sink.TerminalHeroStats.Clear();
            if (endSnap.heroes != null)
            {
                for (int i = 0; i < endSnap.heroes.Count; i++)
                {
                    HeroSnap hs = endSnap.heroes[i];
                    sink.TerminalHeroStats[hs.id] = hs.telemetry;
                }
            }
            sink.TerminalTeamKillsBlue = res != null ? res.blueKills : 0;
            sink.TerminalTeamKillsRed = res != null ? res.redKills : 0;
            sink.TerminalTeamGoldBlue = endSnap.blueTeamGold;
            sink.TerminalTeamGoldRed = endSnap.redTeamGold;
            sink.TerminalTeamXpBlue = endSnap.blueTeamXp;
            sink.TerminalTeamXpRed = endSnap.redTeamXp;
            sink.TerminalTeamObjBlue = match.BlueSiegeCaptures + match.BlueProsperityCaptures;
            sink.TerminalTeamObjRed = match.RedSiegeCaptures + match.RedProsperityCaptures;
            sink.TerminalTowersAliveBlue = endSnap.blueStructAlive;
            sink.TerminalTowersAliveRed = endSnap.redStructAlive;
        }

        public static List<MatchSimResult> RunBatch(IReadOnlyList<BatchSimConfig> configs)
        {
            var results = new List<MatchSimResult>(configs != null ? configs.Count : 0);
            if (configs == null || configs.Count == 0) return results;

            for (int i = 0; i < configs.Count; i++)
            {
                // Always isolate per-match LaneMap so mutable LaneNavGrid state never leaks across runs.
                results.Add(RunSingleMatch(configs[i], reusableMap: null));
            }
            return results;
        }

        public static List<MatchSimResult> RunBatchParallel(IReadOnlyList<BatchSimConfig> configs, int maxThreads)
        {
            if (configs == null || configs.Count == 0) return new List<MatchSimResult>();
            if (maxThreads <= 1 || configs.Count == 1) return RunBatch(configs);

            // Warm immutable map data once on the calling thread before spawning workers
            LaneMapDefinition.LoadMapForMode(configs[0].matchMode);
            var arr = new MatchSimResult[configs.Count];
            var opts = new ParallelOptions { MaxDegreeOfParallelism = Mathf.Clamp(maxThreads, 1, 24) };
            Parallel.For(0, configs.Count, opts, i =>
            {
                arr[i] = RunSingleMatch(configs[i], reusableMap: null);
            });
            return new List<MatchSimResult>(arr);
        }

        public static string ReplaySlice(BatchSimConfig cfg, float fromSec, float toSec, int focusHeroId = 0)
        {
            if (cfg == null) cfg = new BatchSimConfig();
            SetupMatchAndBots(cfg, null, out LaneTuning tuning, out LaneMatch match, out List<LaneBot> bots, out _);

            float maxMatchTimeSec = Mathf.Min(cfg.maxMatchMinutes * 60f, Mathf.Max(toSec + 1f, fromSec + 1f));
            int maxTicksSafety = Mathf.CeilToInt((maxMatchTimeSec + tuning.openingPrepSeconds + 30f) * 30f);

            CultureInfo inv = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            sb.AppendLine($"=== ReplaySlice seed={cfg.seed} preset={cfg.presetKind} brain={cfg.brainKind} diff={cfg.difficulty} range=[{fromSec:0.0}s..{toSec:0.0}s] focusHeroId={focusHeroId} ===");

            int batchSize = Mathf.Max(1, cfg.ticksPerStepBatch);
            int lastPrintedBucket = -1;
            while (!match.IsGameOver && match.MatchTime <= toSec && match.TickCount < maxTicksSafety)
            {
                for (int s = 0; s < batchSize && !match.IsGameOver && match.MatchTime <= toSec && match.TickCount < maxTicksSafety; s++)
                {
                    LaneSnapshot snap = LaneBot.TickBotsWithSnapshot(match, bots, FixedDt);
                    float t = match.MatchTime;
                    if (snap != null && t >= fromSec && t <= toSec)
                    {
                        int bucket = Mathf.FloorToInt(t * 2f); // 0.5s log resolution
                        if (bucket != lastPrintedBucket)
                        {
                            lastPrintedBucket = bucket;
                            for (int hi = 0; hi < snap.heroes.Count; hi++)
                            {
                                HeroSnap hs = snap.heroes[hi];
                                if (focusHeroId > 0 && hs.id != focusHeroId) continue;
                                LaneBot b = null;
                                for (int bi = 0; bi < bots.Count; bi++)
                                {
                                    if (bots[bi].ActorHeroId == hs.id) { b = bots[bi]; break; }
                                }
                                string goal = b != null && b.Diagnostics != null ? b.Diagnostics.currentGoal.ToString() : "-";
                                float gScore = b != null && b.Diagnostics != null ? b.Diagnostics.goalScore : 0f;
                                string tact = b != null && b.Diagnostics != null ? b.Diagnostics.tacticalAction : "-";
                                string order = b != null ? b.LastOrderIssued.ToString() : "-";
                                sb.AppendLine(
                                    $"t={t.ToString("0.00", inv)}s tick={snap.tick} H{hs.id}({hs.team}/{hs.heroId}) " +
                                    $"pos=({hs.x.ToString("0.0", inv)},{hs.y.ToString("0.0", inv)}) hp={hs.hp.ToString("0", inv)}/{hs.maxHp.ToString("0", inv)} " +
                                    $"L{hs.level} CS={hs.creepScore} g={hs.gold} phase={hs.phase} goal={goal}({gScore.ToString("0.00", inv)}) tact={tact} order={order}");
                            }
                        }
                    }
                    match.Tick(FixedDt);
                }
            }
            return sb.ToString();
        }

        public static string BuildParityProbeReport()
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            sb.AppendLine("[ParityProbe]");

            // 1. Check Standard_OneLane map + seed 6101 ticks
            var cfg1L = new BatchSimConfig
            {
                seed = 6101,
                matchMode = MatchModeId.Standard_OneLane,
                presetKind = RosterPresetKind.OneVsOne,
                referenceMoveSpeed = 2.67f,
                difficulty = BotDifficulty.Advanced,
                brainKind = BotBrainKind.V050,
                personalityVariation = true,
            };
            SetupMatchAndBots(cfg1L, null, out LaneTuning t1, out LaneMatch m1, out List<LaneBot> bots1, out _);
            SylvanMapData sd1 = m1.Map.SylvanData;
            int walk1 = CountSampledWalkable(m1.Map);
            sb.AppendLine($"Map1L: walls={sd1.walls.Length} trees={sd1.trees.Length} towers={sd1.towers.Length} camps={sd1.camps.Length} walkSample={walk1}");

            int[] ck1 = { 100, 1800, 2100, 3000, 6000 };
            int nextCk1 = 0;
            for (int tick = 1; tick <= 6000 && !m1.IsGameOver; tick++)
            {
                LaneBot.TickBots(m1, bots1, FixedDt);
                m1.Tick(FixedDt);
                if (nextCk1 < ck1.Length && tick == ck1[nextCk1])
                {
                    nextCk1++;
                    sb.AppendLine(FormatProbeTick("1L_6101", tick, m1.Snapshot(), inv));
                }
            }

            // 2. Check SylvanMeridian_6v6 map + seed 5001 ticks
            var cfg6 = new BatchSimConfig
            {
                seed = 5001,
                matchMode = MatchModeId.SylvanMeridian_6v6,
                presetKind = RosterPresetKind.SixVsSixMirrored,
                referenceMoveSpeed = 2.40f,
                difficulty = BotDifficulty.Advanced,
                brainKind = BotBrainKind.V050,
                personalityVariation = true,
            };
            SetupMatchAndBots(cfg6, null, out _, out LaneMatch m6, out List<LaneBot> bots6, out _);
            SylvanMapData sd6 = m6.Map.SylvanData;
            int walk6 = CountSampledWalkable(m6.Map);
            sb.AppendLine($"Map6v6: walls={sd6.walls.Length} trees={sd6.trees.Length} towers={sd6.towers.Length} camps={sd6.camps.Length} walkSample={walk6}");

            int[] ck6 = { 100, 1800, 2400 };
            int nextCk6 = 0;
            for (int tick = 1; tick <= 2400 && !m6.IsGameOver; tick++)
            {
                LaneBot.TickBots(m6, bots6, FixedDt);
                m6.Tick(FixedDt);
                if (nextCk6 < ck6.Length && tick == ck6[nextCk6])
                {
                    nextCk6++;
                    sb.AppendLine(FormatProbeTick("6v6_5001", tick, m6.Snapshot(), inv));
                }
            }

            return sb.ToString();
        }

        private static int CountSampledWalkable(LaneMap map)
        {
            int count = 0;
            float hx = map.HalfLength;
            float hy = map.HalfWidth;
            for (int ix = -10; ix <= 10; ix++)
            {
                float x = hx * (ix / 11f);
                for (int iy = -5; iy <= 5; iy++)
                {
                    float y = hy * (iy / 6f);
                    if (map.IsWalkable(new Vector2(x, y), true, true)) count++;
                }
            }
            return count;
        }

        private static string FormatProbeTick(string tag, int tick, LaneSnapshot s, CultureInfo inv)
        {
            HeroSnap hA = s.heroes.Count > 0 ? s.heroes[0] : new HeroSnap();
            HeroSnap hB = s.heroes.Count > 6 ? s.heroes[6] : (s.heroes.Count > 1 ? s.heroes[1] : new HeroSnap());
            float twHp = 0f;
            for (int i = 0; i < s.towers.Count; i++) twHp += s.towers[i].hp;
            return $"{tag}@t{tick}: T={s.matchTime.ToString("0.000", inv)} M={s.minions.Count} TwHp={twHp.ToString("0.0", inv)} | " +
                   $"H{hA.id}=({hA.x.ToString("0.0000", inv)},{hA.y.ToString("0.0000", inv)},hp={hA.hp.ToString("0.00", inv)},g={hA.gold},cs={hA.creepScore},L{hA.level},k={hA.kills}) | " +
                   $"H{hB.id}=({hB.x.ToString("0.0000", inv)},{hB.y.ToString("0.0000", inv)},hp={hB.hp.ToString("0.00", inv)},g={hB.gold},cs={hB.creepScore},L{hB.level},k={hB.kills})";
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
