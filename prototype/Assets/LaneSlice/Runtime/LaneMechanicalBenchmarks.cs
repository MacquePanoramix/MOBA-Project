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
    public enum MechanicalScenarioId : byte
    {
        UncontestedFarming = 0,
        FarmingUnderHarassment = 1,
        FarmingUnderTower = 2,
        MovingTargetAiming = 3,
        ProjectileAndTelegraphDodging = 4,
        RangedVsMeleeSpacing = 5,
        MeleePursuit = 6,
        HeroSpecificCombos = 7,
        JungleClearing = 8,
        TowerDiving = 9,
        GankingAndCounterganking = 10,
        SmallSkirmishes = 11,
        FullTeamfights = 12,
        ObjectiveCapture = 13,
        DefendingAndSieging = 14,
        EscapingUnfavorable = 15,
        HeroTimingChecks = 16,
    }

    [Serializable]
    public sealed class ScenarioSummary
    {
        public int id;
        public string name = string.Empty;
        public int encounters;
        public float primaryScore;
        public string primaryLabel = string.Empty;
        public float secondaryScore;
        public string secondaryLabel = string.Empty;
        public float tertiaryScore;
        public string tertiaryLabel = string.Empty;
        public float compositeScore; // Normalized [0..100] skill indicator
        public double elapsedMs;
    }

    [Serializable]
    public sealed class MechanicalBenchmarkReport
    {
        public string generatedUtc = string.Empty;
        public string brainKind = string.Empty;
        public string difficulty = string.Empty;
        public int baseSeed;
        public int encountersPerScenario;
        public double totalWallMs;
        public float overallCompositeScore;
        public List<ScenarioSummary> scenarios = new List<ScenarioSummary>(17);
    }

    /// <summary>
    /// Deterministic, thread-safe suite of 17 randomized micro- and meso-mechanical benchmarks
    /// evaluating farming, spacing, aiming, dodging, all 6 hero kits, jungling, diving, ganking,
    /// teamfighting, objective capture, core defense/siege, escaping, and Bomb Planter [F] timing checks.
    /// </summary>
    public static class LaneMechanicalBenchmarks
    {
        private const float Dt = 1f / 30f;

        private struct EncounterSample
        {
            public float v1;
            public float v2;
            public float v3;
            public float composite;
        }

        private static readonly LaneHeroId[] AllHeroes =
        {
            LaneHeroId.Ogre,
            LaneHeroId.Miravel,
            LaneHeroId.Swordsman,
            LaneHeroId.LaserShooter,
            LaneHeroId.AllPassive,
            LaneHeroId.BombPlanter,
        };

        private static readonly LaneHeroId[] RangedHeroes =
        {
            LaneHeroId.Miravel,
            LaneHeroId.LaserShooter,
            LaneHeroId.BombPlanter,
        };

        private static readonly LaneHeroId[] MeleeHeroes =
        {
            LaneHeroId.Ogre,
            LaneHeroId.Swordsman,
            LaneHeroId.AllPassive,
        };

        public static string GetScenarioName(MechanicalScenarioId id)
        {
            switch (id)
            {
                case MechanicalScenarioId.UncontestedFarming: return "01_UncontestedFarming";
                case MechanicalScenarioId.FarmingUnderHarassment: return "02_FarmingUnderHarassment";
                case MechanicalScenarioId.FarmingUnderTower: return "03_FarmingUnderTower";
                case MechanicalScenarioId.MovingTargetAiming: return "04_MovingTargetAiming";
                case MechanicalScenarioId.ProjectileAndTelegraphDodging: return "05_ProjectileTelegraphDodging";
                case MechanicalScenarioId.RangedVsMeleeSpacing: return "06_RangedVsMeleeSpacing";
                case MechanicalScenarioId.MeleePursuit: return "07_MeleePursuit";
                case MechanicalScenarioId.HeroSpecificCombos: return "08_HeroSpecificCombos";
                case MechanicalScenarioId.JungleClearing: return "09_JungleClearing";
                case MechanicalScenarioId.TowerDiving: return "10_TowerDiving";
                case MechanicalScenarioId.GankingAndCounterganking: return "11_GankingAndCounterganking";
                case MechanicalScenarioId.SmallSkirmishes: return "12_SmallSkirmishes";
                case MechanicalScenarioId.FullTeamfights: return "13_FullTeamfights";
                case MechanicalScenarioId.ObjectiveCapture: return "14_ObjectiveCapture";
                case MechanicalScenarioId.DefendingAndSieging: return "15_DefendingAndSieging";
                case MechanicalScenarioId.EscapingUnfavorable: return "16_EscapingUnfavorable";
                case MechanicalScenarioId.HeroTimingChecks: return "17_HeroTimingChecks";
                default: return id.ToString();
            }
        }

        public static MechanicalBenchmarkReport RunAllScenarios(
            int encountersPerScenario,
            int baseSeed,
            BotBrainKind brain,
            BotDifficulty diff,
            int maxThreads = 1)
        {
            return RunAllScenarios(encountersPerScenario, baseSeed, brain, diff, maxThreads, null, null);
        }

        [ThreadStatic]
        private static LaneMatch activeEncounterMatch;

        public static MechanicalBenchmarkReport RunAllScenarios(
            int encountersPerScenario,
            int baseSeed,
            BotBrainKind brain,
            BotDifficulty diff,
            int maxThreads,
            BotPolicyConfig policyOverride,
            int[] scenarioFilter)
        {
            return RunAllScenariosCore(
                encountersPerScenario, baseSeed, brain, diff, maxThreads, policyOverride, scenarioFilter,
                collectTrajectories: false, out _);
        }

        public static MechanicalBenchmarkReport RunAllScenariosWithTrajectories(
            int encountersPerScenario,
            int baseSeed,
            BotBrainKind brain,
            BotDifficulty diff,
            int maxThreads,
            BotPolicyConfig basePolicy,
            int[] scenarioFilter,
            out List<BotTrajectorySink> collectedSinks)
        {
            return RunAllScenariosCore(
                encountersPerScenario, baseSeed, brain, diff, maxThreads, basePolicy, scenarioFilter,
                collectTrajectories: true, out collectedSinks);
        }

        private static MechanicalBenchmarkReport RunAllScenariosCore(
            int encountersPerScenario,
            int baseSeed,
            BotBrainKind brain,
            BotDifficulty diff,
            int maxThreads,
            BotPolicyConfig policyOverride,
            int[] scenarioFilter,
            bool collectTrajectories,
            out List<BotTrajectorySink> collectedSinks)
        {
            collectedSinks = collectTrajectories ? new List<BotTrajectorySink>() : null;
            int enc = Mathf.Max(1, encountersPerScenario);
            var report = new MechanicalBenchmarkReport
            {
                generatedUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                brainKind = brain.ToString(),
                difficulty = diff.ToString(),
                baseSeed = baseSeed,
                encountersPerScenario = enc,
            };

            // Warm shared immutable map data before any multi-threaded execution
            LaneMapDefinition.LoadMapForMode(MatchModeId.Standard_OneLane);
            LaneMapDefinition.LoadMapForMode(MatchModeId.SylvanMeridian_6v6);

            const int TotalScenarios = 17;
            int[] activeIds;
            if (scenarioFilter != null && scenarioFilter.Length > 0)
            {
                activeIds = scenarioFilter;
            }
            else
            {
                activeIds = new int[TotalScenarios];
                for (int i = 0; i < TotalScenarios; i++) activeIds[i] = i;
            }
            int activeCount = activeIds.Length;
            var totalSw = Stopwatch.StartNew();
            var summaries = new ScenarioSummary[activeCount];

            int totalJobs = activeCount * enc;
            var samples = new EncounterSample[totalJobs];
            var scenarioMs = new long[activeCount];
            BotTrajectorySink[] jobSinks = collectTrajectories ? new BotTrajectorySink[totalJobs] : null;

            void ExecuteJob(int job)
            {
                int localIdx = job / enc;
                int eIdx = job % enc;
                int sIdx = activeIds[localIdx];
                BotPolicyConfig encPolicy = policyOverride;
                BotTrajectorySink encSink = null;
                if (collectTrajectories)
                {
                    encPolicy = policyOverride != null ? policyOverride.Clone() : BotPolicyConfig.DefaultV060();
                    int encounterSeed = unchecked(baseSeed * 19349663 ^ (sIdx + 1) * 73856093 ^ (eIdx + 1) * 83492791);
                    encSink = new BotTrajectorySink
                    {
                        MatchSeed = encounterSeed,
                        TrackedTeam = LaneTeam.Blue,
                        TrackBothTeams = false,
                        ScenarioId = sIdx,
                        EncounterIndex = eIdx,
                    };
                    encPolicy.SetTrajectorySink(encSink);
                }

                var jobSw = Stopwatch.StartNew();
                try
                {
                    activeEncounterMatch = null;
                    EncounterSample smp = RunSingleEncounter((MechanicalScenarioId)sIdx, eIdx, baseSeed, brain, diff, encPolicy);
                    samples[job] = smp;
                    if (collectTrajectories && encSink != null)
                    {
                        FinalizeEncounterTrajectorySink(encSink, activeEncounterMatch, sIdx, eIdx, smp);
                        jobSinks[job] = encSink;
                    }
                }
                finally
                {
                    activeEncounterMatch = null;
                }
                jobSw.Stop();
                if (maxThreads > 1)
                {
                    System.Threading.Interlocked.Add(ref scenarioMs[localIdx], jobSw.ElapsedTicks);
                }
                else
                {
                    scenarioMs[localIdx] += jobSw.ElapsedTicks;
                }
            }

            // Execute all encounters cleanly (each encounter clones policy and owns an isolated sink)
            if (maxThreads > 1)
            {
                var opts = new ParallelOptions { MaxDegreeOfParallelism = Mathf.Clamp(maxThreads, 1, 24) };
                Parallel.For(0, totalJobs, opts, ExecuteJob);
            }
            else
            {
                for (int job = 0; job < totalJobs; job++)
                {
                    ExecuteJob(job);
                }
            }

            if (collectTrajectories && jobSinks != null)
            {
                collectedSinks = new List<BotTrajectorySink>(totalJobs);
                for (int job = 0; job < totalJobs; job++)
                {
                    if (jobSinks[job] != null) collectedSinks.Add(jobSinks[job]);
                }
            }

            double ticksToMs = 1000.0 / Stopwatch.Frequency;
            float compSum = 0f;
            for (int localIdx = 0; localIdx < activeCount; localIdx++)
            {
                int sIdx = activeIds[localIdx];
                var sid = (MechanicalScenarioId)sIdx;
                float sum1 = 0f, sum2 = 0f, sum3 = 0f, sumC = 0f;
                for (int eIdx = 0; eIdx < enc; eIdx++)
                {
                    EncounterSample smp = samples[localIdx * enc + eIdx];
                    sum1 += smp.v1;
                    sum2 += smp.v2;
                    sum3 += smp.v3;
                    sumC += smp.composite;
                }
                GetMetricLabels(sid, out string l1, out string l2, out string l3);
                float compAvg = sumC / enc;
                compSum += compAvg;
                summaries[localIdx] = new ScenarioSummary
                {
                    id = sIdx + 1,
                    name = GetScenarioName(sid),
                    encounters = enc,
                    primaryScore = sum1 / enc,
                    primaryLabel = l1,
                    secondaryScore = sum2 / enc,
                    secondaryLabel = l2,
                    tertiaryScore = sum3 / enc,
                    tertiaryLabel = l3,
                    compositeScore = compAvg,
                    elapsedMs = scenarioMs[localIdx] * ticksToMs,
                };
            }

            totalSw.Stop();
            report.totalWallMs = totalSw.Elapsed.TotalMilliseconds;
            report.overallCompositeScore = compSum / Mathf.Max(1, activeCount);
            report.scenarios.AddRange(summaries);
            return report;
        }

        private static void FinalizeEncounterTrajectorySink(
            BotTrajectorySink sink,
            LaneMatch encMatch,
            int scenarioId,
            int encounterIndex,
            EncounterSample smp)
        {
            if (sink == null) return;
            sink.ScenarioId = scenarioId;
            sink.EncounterIndex = encounterIndex;
            sink.EncounterScore = smp.composite;
            sink.CompletedVictory = smp.composite >= 50f;
            sink.WinnerTeam = smp.composite >= 50f ? 0 : 1;

            if (encMatch != null)
            {
                LaneSnapshot endSnap = encMatch.Snapshot();
                HeroMatchStats[] endStats = encMatch.CollectMatchStats();
                int bK = 0, rK = 0;
                for (int i = 0; i < endStats.Length; i++)
                {
                    if (endStats[i].team == LaneTeam.Blue) bK += endStats[i].kills;
                    else rK += endStats[i].kills;
                }
                var pseudoRes = new MatchSimResult
                {
                    completedVictory = smp.composite >= 50f,
                    blueKills = bK,
                    redKills = rK,
                };
                LaneMatchSimulator.StampTerminalTrajectorySink(sink, sink.MatchSeed, encMatch, endSnap, pseudoRes);
                sink.CompletedVictory = smp.composite >= 50f;
                sink.WinnerTeam = smp.composite >= 50f ? 0 : 1;
            }

            for (int i = 0; i < sink.MacroSamples.Count; i++)
            {
                BotMacroDecisionSample ms = sink.MacroSamples[i];
                ms.scenarioId = scenarioId;
                ms.encounterIndex = encounterIndex;
                ms.encounterScore = smp.composite;
            }
            for (int i = 0; i < sink.TacticalSamples.Count; i++)
            {
                BotTacticalDecisionSample ts = sink.TacticalSamples[i];
                ts.scenarioId = scenarioId;
                ts.encounterIndex = encounterIndex;
                ts.encounterScore = smp.composite;
            }
        }

        private static void GetMetricLabels(MechanicalScenarioId id, out string l1, out string l2, out string l3)
        {
            switch (id)
            {
                case MechanicalScenarioId.UncontestedFarming:
                    l1 = "LastHitPct"; l2 = "XpAttained"; l3 = "LastHitAttempts"; return;
                case MechanicalScenarioId.FarmingUnderHarassment:
                    l1 = "LastHitPct"; l2 = "SurvivalPct"; l3 = "DmgRatio"; return;
                case MechanicalScenarioId.FarmingUnderTower:
                    l1 = "LastHitPct"; l2 = "AvoidableTowerDmg"; l3 = "SurvivalPct"; return;
                case MechanicalScenarioId.MovingTargetAiming:
                    l1 = "HitRatePct"; l2 = "DmgDealt"; l3 = "Attempts"; return;
                case MechanicalScenarioId.ProjectileAndTelegraphDodging:
                    l1 = "AvoidancePct"; l2 = "DmgTaken"; l3 = "UnnecDodges"; return;
                case MechanicalScenarioId.RangedVsMeleeSpacing:
                    l1 = "MeanSpacing"; l2 = "DmgTaken"; l3 = "DmgDealt"; return;
                case MechanicalScenarioId.MeleePursuit:
                    l1 = "GapCloseSec"; l2 = "DmgDealt"; l3 = "TakedownPct"; return;
                case MechanicalScenarioId.HeroSpecificCombos:
                    l1 = "ComboSuccessPct"; l2 = "AbilityCastsAvg"; l3 = "MechanicPct"; return;
                case MechanicalScenarioId.JungleClearing:
                    l1 = "ClearTimeSec"; l2 = "EndHpPct"; l3 = "DodgesCount"; return;
                case MechanicalScenarioId.TowerDiving:
                    l1 = "KillAndSurvivePct"; l2 = "KillPct"; l3 = "SuicideDivePct"; return;
                case MechanicalScenarioId.GankingAndCounterganking:
                    l1 = "TakedownPct"; l2 = "AllySavedPct"; l3 = "DmgDealt"; return;
                case MechanicalScenarioId.SmallSkirmishes:
                    l1 = "SkirmishWinPct"; l2 = "SurvivalPct"; l3 = "DmgDealt"; return;
                case MechanicalScenarioId.FullTeamfights:
                    l1 = "TeamfightWinPct"; l2 = "BlueKills"; l3 = "DmgEfficiency"; return;
                case MechanicalScenarioId.ObjectiveCapture:
                    l1 = "CaptureOrDmgPct"; l2 = "ContestSurvivalPct"; l3 = "HeroDmg"; return;
                case MechanicalScenarioId.DefendingAndSieging:
                    l1 = "StructSuccessPct"; l2 = "SurvivalPct"; l3 = "StructDmgOrSaves"; return;
                case MechanicalScenarioId.EscapingUnfavorable:
                    l1 = "EscapeSurvivalPct"; l2 = "DistanceToBaseSaved"; l3 = "HpEndPct"; return;
                case MechanicalScenarioId.HeroTimingChecks:
                    l1 = "TimingPassPct"; l2 = "ChecksPassed"; l3 = "ChecksTotal"; return;
                default:
                    l1 = "V1"; l2 = "V2"; l3 = "V3"; return;
            }
        }

        private static EncounterSample RunSingleEncounter(
            MechanicalScenarioId id,
            int encounterIndex,
            int baseSeed,
            BotBrainKind brain,
            BotDifficulty diff,
            BotPolicyConfig policy)
        {
            uint rng = (uint)(baseSeed * 19349663 ^ ((int)id + 1) * 73856093 ^ (encounterIndex + 1) * 83492791);
            if (rng == 0) rng = 2463534242u;

            switch (id)
            {
                case MechanicalScenarioId.UncontestedFarming:
                    return RunUncontestedFarming(ref rng, encounterIndex, brain, diff, policy);
                case MechanicalScenarioId.FarmingUnderHarassment:
                    return RunFarmingUnderHarassment(ref rng, encounterIndex, brain, diff, policy);
                case MechanicalScenarioId.FarmingUnderTower:
                    return RunFarmingUnderTower(ref rng, encounterIndex, brain, diff, policy);
                case MechanicalScenarioId.MovingTargetAiming:
                    return RunMovingTargetAiming(ref rng, encounterIndex, brain, diff, policy);
                case MechanicalScenarioId.ProjectileAndTelegraphDodging:
                    return RunProjectileAndTelegraphDodging(ref rng, encounterIndex, brain, diff, policy);
                case MechanicalScenarioId.RangedVsMeleeSpacing:
                    return RunRangedVsMeleeSpacing(ref rng, encounterIndex, brain, diff, policy);
                case MechanicalScenarioId.MeleePursuit:
                    return RunMeleePursuit(ref rng, encounterIndex, brain, diff, policy);
                case MechanicalScenarioId.HeroSpecificCombos:
                    return RunHeroSpecificCombos(ref rng, encounterIndex, brain, diff, policy);
                case MechanicalScenarioId.JungleClearing:
                    return RunJungleClearing(ref rng, encounterIndex, brain, diff, policy);
                case MechanicalScenarioId.TowerDiving:
                    return RunTowerDiving(ref rng, encounterIndex, brain, diff, policy);
                case MechanicalScenarioId.GankingAndCounterganking:
                    return RunGankingAndCounterganking(ref rng, encounterIndex, brain, diff, policy);
                case MechanicalScenarioId.SmallSkirmishes:
                    return RunSmallSkirmishes(ref rng, encounterIndex, brain, diff, policy);
                case MechanicalScenarioId.FullTeamfights:
                    return RunFullTeamfights(ref rng, encounterIndex, brain, diff, policy);
                case MechanicalScenarioId.ObjectiveCapture:
                    return RunObjectiveCapture(ref rng, encounterIndex, brain, diff, policy);
                case MechanicalScenarioId.DefendingAndSieging:
                    return RunDefendingAndSieging(ref rng, encounterIndex, brain, diff, policy);
                case MechanicalScenarioId.EscapingUnfavorable:
                    return RunEscapingUnfavorable(ref rng, encounterIndex, brain, diff, policy);
                case MechanicalScenarioId.HeroTimingChecks:
                    return RunHeroTimingChecks(ref rng, encounterIndex, brain, diff, policy);
                default:
                    return default;
            }
        }

        // 1. Uncontested wave farming
        private static EncounterSample RunUncontestedFarming(ref uint rng, int idx, BotBrainKind brain, BotDifficulty diff, BotPolicyConfig policy)
        {
            LaneTuning t = CreateFastOneLaneTuning();
            t.passiveGoldPerSecond = 0f;
            LaneHeroId hero = AllHeroes[(idx + (int)NextRange(ref rng, 0, 6)) % AllHeroes.Length];
            var m = new LaneMatch(hero, LaneHeroId.Ogre, t);
            int level = NextRange(ref rng, 1, 4);
            GrantLevelAndStarter(m, LaneTeam.Blue, 1, level, hero);
            m.TeleportHeroForTest(1, new Vector2(-11f + NextFloat(ref rng, -2f, 2f), NextFloat(ref rng, -1.5f, 1.5f)));
            m.TeleportHeroForTest(2, m.Map.FountainPos(LaneTeam.Red));

            var blueBot = new LaneBot(LaneTeam.Blue, 1, BotRole.MidSolo, brain, diff, BotPersonality.Create((int)rng, false), null, null, policy);
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.DevSpawnWave });
            LastHitAuditCounters audit = StepAndAuditFarmingWave(m, 1650, new[] { blueBot }, blueBot, 1);

            HeroMatchStats hs = FindStat(m.CollectMatchStats(), 1);
            float csPct = audit.availableCs > 0 ? Mathf.Clamp(audit.successfulCs / (float)audit.availableCs * 100f, 0f, 100f) : 0f;
            float oppCapture = audit.totalEnemyDied > 0 ? Mathf.Clamp01(audit.availableCs / (float)audit.totalEnemyDied) : 0f;
            float comp = csPct * 0.65f + oppCapture * 15f + Mathf.Clamp01(hs.totalXpEarned / 250f) * 20f;
            return new EncounterSample
            {
                v1 = csPct,
                v2 = hs.totalXpEarned,
                v3 = blueBot.Diagnostics.lastHitAttempts,
                composite = comp,
            };
        }

        // 2. Farming under lane harassment
        private static EncounterSample RunFarmingUnderHarassment(ref uint rng, int idx, BotBrainKind brain, BotDifficulty diff, BotPolicyConfig policy)
        {
            LaneTuning t = CreateFastOneLaneTuning();
            t.passiveGoldPerSecond = 0f;
            LaneHeroId hBlue = AllHeroes[(idx + (int)NextRange(ref rng, 0, 6)) % AllHeroes.Length];
            LaneHeroId hRed = AllHeroes[(idx + 2 + (int)NextRange(ref rng, 0, 4)) % AllHeroes.Length];
            var m = new LaneMatch(hBlue, hRed, t);
            GrantLevelAndStarter(m, LaneTeam.Blue, 1, 3, hBlue);
            GrantLevelAndStarter(m, LaneTeam.Red, 2, 3, hRed);
            m.TeleportHeroForTest(1, new Vector2(-9f, NextFloat(ref rng, -1.5f, 1.5f)));
            m.TeleportHeroForTest(2, new Vector2(9f, NextFloat(ref rng, -1.5f, 1.5f)));

            var bBlue = new LaneBot(LaneTeam.Blue, 1, BotRole.MidSolo, brain, diff, BotPersonality.Create((int)rng, true), null, null, policy);
            var bRed = new LaneBot(LaneTeam.Red, 2, BotRole.MidSolo, BotBrainKind.V050, BotDifficulty.Advanced, BotPersonality.Neutral);
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.DevSpawnWave });
            LastHitAuditCounters audit = StepAndAuditFarmingWave(m, 1650, new[] { bBlue, bRed }, bBlue, 1);

            HeroMatchStats hs = FindStat(m.CollectMatchStats(), 1);
            float csPct = audit.availableCs > 0 ? Mathf.Clamp(audit.successfulCs / (float)audit.availableCs * 100f, 0f, 100f) : 0f;
            float surv = hs.deaths == 0 ? 100f : 0f;
            float ratio = hs.damageDealtToHeroes / Mathf.Max(20f, hs.damageReceived);
            float comp = csPct * 0.55f + surv * 0.30f + Mathf.Clamp01(ratio) * 15f;
            return new EncounterSample { v1 = csPct, v2 = surv, v3 = ratio, composite = comp };
        }

        // 3. Farming near enemy/allied tower range
        private static EncounterSample RunFarmingUnderTower(ref uint rng, int idx, BotBrainKind brain, BotDifficulty diff, BotPolicyConfig policy)
        {
            LaneTuning t = CreateFastOneLaneTuning();
            t.passiveGoldPerSecond = 0f;
            LaneHeroId hBlue = AllHeroes[idx % AllHeroes.Length];
            var m = new LaneMatch(hBlue, LaneHeroId.Ogre, t);
            GrantLevelAndStarter(m, LaneTeam.Blue, 1, 4, hBlue);
            TowerSnap redOuter = FindFirstAliveTower(m.Snapshot(), LaneTeam.Red, LaneStructureKind.OuterTower);
            Vector2 twPos = redOuter != null ? new Vector2(redOuter.x, redOuter.y) : new Vector2(20f, 0f);
            m.TeleportHeroForTest(1, twPos + new Vector2(-10f, NextFloat(ref rng, -2f, 2f)));
            m.TeleportHeroForTest(2, m.Map.FountainPos(LaneTeam.Red));

            // Spawn enemy minions just outside tower range + allied tank minions inside tower range
            for (int k = 0; k < 4; k++)
            {
                m.SpawnCustomMinion(LaneTeam.Red, twPos + new Vector2(-6.8f - k * 0.7f, (k - 1.5f) * 0.7f), k >= 2, 160f);
                m.SpawnCustomMinion(LaneTeam.Blue, twPos + new Vector2(-4.5f, (k - 1.5f) * 0.8f), false, 520f);
            }

            var bBlue = new LaneBot(LaneTeam.Blue, 1, BotRole.MidSolo, brain, diff, BotPersonality.Neutral, null, null, policy);
            LastHitAuditCounters audit = StepAndAuditFarmingWave(m, 900, new[] { bBlue }, bBlue, 1);

            HeroMatchStats hs = FindStat(m.CollectMatchStats(), 1);
            float csPct = audit.availableCs > 0 ? Mathf.Clamp(audit.successfulCs / (float)audit.availableCs * 100f, 0f, 100f) : 0f;
            float dmgTaken = hs.damageReceived;
            float surv = hs.deaths == 0 ? 100f : 0f;
            float comp = csPct * 0.50f + surv * 0.35f + Mathf.Clamp01(1f - dmgTaken / 500f) * 15f;
            return new EncounterSample { v1 = csPct, v2 = dmgTaken, v3 = surv, composite = comp };
        }

        // 4. Skillshot & moving target aiming (tracks real aimed-cast impacts vs misses!)
        private static EncounterSample RunMovingTargetAiming(ref uint rng, int idx, BotBrainKind brain, BotDifficulty diff, BotPolicyConfig policy)
        {
            LaneTuning t = CreateFastOneLaneTuning();
            LaneHeroId[] skillshotHeroes = { LaneHeroId.Ogre, LaneHeroId.LaserShooter, LaneHeroId.Miravel, LaneHeroId.BombPlanter };
            LaneHeroId hBlue = skillshotHeroes[idx % skillshotHeroes.Length];
            var m = new LaneMatch(hBlue, LaneHeroId.Swordsman, t);
            GrantLevelAndStarter(m, LaneTeam.Blue, 1, 7, hBlue);
            LevelUpAllSkills(m, LaneTeam.Blue, 1, hBlue);

            float dirSign = (idx & 1) == 0 ? 1f : -1f;
            m.TeleportHeroForTest(1, new Vector2(-2.2f, 0f));
            m.TeleportHeroForTest(2, new Vector2(1.4f, -4f * dirSign));
            var bBlue = new LaneBot(LaneTeam.Blue, 1, BotRole.MidSolo, brain, diff, BotPersonality.Neutral, null, null, policy);

            int prevAimedCasts = 0;
            bool windowOpen = false;
            int windowEndTick = 0;
            float windowStartRedHp = 0f;
            int prevRedBombs = 0;
            int validAttempts = 0;
            int successfulImpacts = 0;

            for (int tick = 0; tick < 540 && !m.IsGameOver; tick++) // 18s
            {
                if (tick % 90 < 45)
                {
                    m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Red, actorHeroId = 2, kind = LaneOrderKind.Move, point = new Vector2(1.6f, 7f * dirSign) });
                }
                else
                {
                    m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Red, actorHeroId = 2, kind = LaneOrderKind.Move, point = new Vector2(2.6f, -7f * dirSign) });
                }
                LaneBot.TickBots(m, new[] { bBlue }, Dt);
                m.Tick(Dt);
                activeEncounterMatch = m;

                LaneSnapshot snap = m.Snapshot();
                HeroSnap redH = FindSnapHero(snap, 2);
                int redBombsNow = CountBombsOnHero(snap, 2);
                if (tick % 3 == 0 || windowOpen)
                {
                    HeroMatchStats curBlue = FindStat(m.CollectMatchStats(), 1);
                    int aimedNow = curBlue.castsQ + curBlue.castsW + curBlue.castsE + curBlue.castsR;
                    if (aimedNow > prevAimedCasts)
                    {
                        if (windowOpen && redH != null)
                        {
                            // Close prior pending check conservatively
                            if (windowStartRedHp - redH.hp >= 15f || redH.stunTimer > 0.05f || redH.slowTimer > 0.05f || redBombsNow > prevRedBombs)
                            {
                                successfulImpacts++;
                            }
                        }
                        int delta = aimedNow - prevAimedCasts;
                        validAttempts += delta;
                        prevAimedCasts = aimedNow;
                        windowOpen = true;
                        windowEndTick = tick + 36;
                        windowStartRedHp = redH != null ? redH.hp : 0f;
                        prevRedBombs = redBombsNow;
                    }
                    else if (windowOpen && redH != null)
                    {
                        bool landed = redH.phase == LanePhase.Dead ||
                            windowStartRedHp - redH.hp >= 15f ||
                            redH.stunTimer > 0.05f || redH.slowTimer > 0.05f || redBombsNow > prevRedBombs;
                        if (landed)
                        {
                            successfulImpacts++;
                            windowOpen = false;
                        }
                        else if (tick >= windowEndTick)
                        {
                            windowOpen = false;
                        }
                    }
                }
            }

            HeroMatchStats hs = FindStat(m.CollectMatchStats(), 1);
            float dmg = hs.damageDealtToHeroes;
            float hitRatePct = validAttempts > 0 ? Mathf.Clamp(successfulImpacts / (float)validAttempts * 100f, 0f, 100f) : 0f;
            float comp = hitRatePct * 0.55f + Mathf.Clamp01(dmg / 450f) * 35f + Mathf.Clamp01(validAttempts / 3f) * 10f;
            return new EncounterSample { v1 = hitRatePct, v2 = dmg, v3 = validAttempts, composite = comp };
        }

        // 5. Projectile and telegraph dodging (tracks true avoidance vs unnecessary dodge churn!)
        private static EncounterSample RunProjectileAndTelegraphDodging(ref uint rng, int idx, BotBrainKind brain, BotDifficulty diff, BotPolicyConfig policy)
        {
            LaneTuning t = CreateFastOneLaneTuning();
            LaneHeroId hBlue = AllHeroes[idx % AllHeroes.Length];
            var m = new LaneMatch(hBlue, LaneHeroId.Ogre, t);
            GrantLevelAndStarter(m, LaneTeam.Blue, 1, 5, hBlue);
            GrantLevelAndStarter(m, LaneTeam.Red, 2, 7, LaneHeroId.Ogre);
            LevelUpAllSkills(m, LaneTeam.Red, 2, LaneHeroId.Ogre);

            m.TeleportHeroForTest(1, new Vector2(-1.6f, NextFloat(ref rng, -1f, 1f)));
            m.TeleportHeroForTest(2, new Vector2(1.6f, NextFloat(ref rng, -1f, 1f)));
            var bBlue = new LaneBot(LaneTeam.Blue, 1, BotRole.MidSolo, brain, diff, BotPersonality.Neutral, null, null, policy);
            var bRed = new LaneBot(LaneTeam.Red, 2, BotRole.MidSolo, BotBrainKind.V050, BotDifficulty.Expert, BotPersonality.Neutral);

            int threatsEncountered = 0;
            int successfulAvoidances = 0;
            int unnecessaryDodges = 0;
            bool threatActive = false;
            int threatStartTick = 0;
            int threatEndTick = 0;
            float prevBlueHp = 9999f;
            bool threatHitDetected = false;
            int prevDodgesAttempted = 0;

            for (int tick = 0; tick < 480 && !m.IsGameOver; tick++) // 16s
            {
                if (tick % 120 == 15)
                {
                    LaneSnapshot snapPre = m.Snapshot();
                    HeroSnap bhPre = FindSnapHero(snapPre, 1);
                    HeroSnap rhPre = FindSnapHero(snapPre, 2);
                    if (bhPre != null)
                    {
                        m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Red, actorHeroId = 2, kind = LaneOrderKind.CastQ, point = new Vector2(bhPre.x, bhPre.y) });
                        if (rhPre == null || Vector2.Distance(new Vector2(bhPre.x, bhPre.y), new Vector2(rhPre.x, rhPre.y)) <= 6.5f)
                        {
                            threatsEncountered++;
                            threatActive = true;
                            threatStartTick = tick;
                            threatEndTick = tick + 42;
                            prevBlueHp = bhPre.hp;
                            threatHitDetected = false;
                        }
                    }
                }
                LaneBot.TickBots(m, new[] { bBlue, bRed }, Dt);
                m.Tick(Dt);
                activeEncounterMatch = m;

                LaneSnapshot snapPost = m.Snapshot();
                HeroSnap bh = FindSnapHero(snapPost, 1);
                HeroSnap rh = FindSnapHero(snapPost, 2);
                int curDodges = bBlue.Diagnostics.dodgesAttempted;
                if (curDodges > prevDodgesAttempted)
                {
                    bool legitimateThreat = threatActive || (rh != null && (rh.phase == LanePhase.Windup || rh.phase == LanePhase.Casting));
                    if (!legitimateThreat) unnecessaryDodges += (curDodges - prevDodgesAttempted);
                    prevDodgesAttempted = curDodges;
                }
                if (threatActive && bh != null)
                {
                    if (tick >= threatStartTick + 10 && (prevBlueHp - bh.hp >= 35f || bh.stunTimer > 0.1f))
                    {
                        threatHitDetected = true;
                    }
                    prevBlueHp = Mathf.Max(prevBlueHp, bh.hp);
                    if (tick >= threatEndTick)
                    {
                        if (!threatHitDetected && bh.phase != LanePhase.Dead) successfulAvoidances++;
                        threatActive = false;
                    }
                }
            }

            HeroMatchStats hs = FindStat(m.CollectMatchStats(), 1);
            float surv = hs.deaths == 0 ? 100f : 0f;
            float avoidancePct = threatsEncountered > 0 ? Mathf.Clamp(successfulAvoidances / (float)threatsEncountered * 100f, 0f, 100f) : 100f;
            float comp = Mathf.Clamp(avoidancePct * 0.50f + surv * 0.30f + Mathf.Clamp01(1f - hs.damageReceived / 600f) * 20f - Mathf.Min(15f, unnecessaryDodges * 1.5f), 0f, 100f);
            return new EncounterSample { v1 = avoidancePct, v2 = hs.damageReceived, v3 = unnecessaryDodges, composite = comp };
        }

        // 6. Ranged vs Melee spacing
        private static EncounterSample RunRangedVsMeleeSpacing(ref uint rng, int idx, BotBrainKind brain, BotDifficulty diff, BotPolicyConfig policy)
        {
            LaneTuning t = CreateFastOneLaneTuning();
            LaneHeroId hBlue = RangedHeroes[idx % RangedHeroes.Length];
            LaneHeroId hRed = MeleeHeroes[idx % MeleeHeroes.Length];
            var m = new LaneMatch(hBlue, hRed, t);
            GrantLevelAndStarter(m, LaneTeam.Blue, 1, 5, hBlue);
            GrantLevelAndStarter(m, LaneTeam.Red, 2, 5, hRed);
            LevelUpAllSkills(m, LaneTeam.Blue, 1, hBlue);

            m.TeleportHeroForTest(1, new Vector2(-2.2f, 0f));
            m.TeleportHeroForTest(2, new Vector2(1.4f, 0f));
            var bBlue = new LaneBot(LaneTeam.Blue, 1, BotRole.BotCarry, brain, diff, BotPersonality.Neutral, null, null, policy);
            var bRed = new LaneBot(LaneTeam.Red, 2, BotRole.TopSolo, BotBrainKind.V050, BotDifficulty.Advanced, BotPersonality.Neutral);

            float spacingSum = 0f;
            int spacingSamples = 0;
            for (int tick = 0; tick < 540 && !m.IsGameOver; tick++)
            {
                LaneBot.TickBots(m, new[] { bBlue, bRed }, Dt);
                m.Tick(Dt);
                activeEncounterMatch = m;
                if (tick % 10 == 0)
                {
                    LaneSnapshot snap = m.Snapshot();
                    HeroSnap a = FindSnapHero(snap, 1);
                    HeroSnap b = FindSnapHero(snap, 2);
                    if (a != null && b != null && a.phase != LanePhase.Dead && b.phase != LanePhase.Dead)
                    {
                        spacingSum += Vector2.Distance(new Vector2(a.x, a.y), new Vector2(b.x, b.y));
                        spacingSamples++;
                    }
                }
            }

            HeroMatchStats hs = FindStat(m.CollectMatchStats(), 1);
            float meanDist = spacingSamples > 0 ? spacingSum / spacingSamples : 0f;
            float spacingQuality = Mathf.Clamp01(meanDist / 4.2f) * 45f;
            float comp = spacingQuality + Mathf.Clamp01(hs.damageDealtToHeroes / 400f) * 35f + (hs.deaths == 0 ? 20f : 0f);
            return new EncounterSample { v1 = meanDist, v2 = hs.damageReceived, v3 = hs.damageDealtToHeroes, composite = comp };
        }

        // 7. Melee pursuit (physically achievable closing vs evasive ranged target outside enemy tower)
        private static EncounterSample RunMeleePursuit(ref uint rng, int idx, BotBrainKind brain, BotDifficulty diff, BotPolicyConfig policy)
        {
            LaneTuning t = CreateFastOneLaneTuning();
            LaneHeroId hBlue = MeleeHeroes[idx % MeleeHeroes.Length];
            LaneHeroId hRed = RangedHeroes[idx % RangedHeroes.Length];
            var m = new LaneMatch(hBlue, hRed, t);
            GrantLevelAndStarter(m, LaneTeam.Blue, 1, 6, hBlue);
            GrantLevelAndStarter(m, LaneTeam.Red, 2, 4, hRed);
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.DevGrantGold, param = 2600 });
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.BuyItemSmart, param = LaneItemIds.MomentumGreaves });
            LevelUpAllSkills(m, LaneTeam.Blue, 1, hBlue);

            m.TeleportHeroForTest(1, new Vector2(-3.0f, 0f));
            m.TeleportHeroForTest(2, new Vector2(0.4f, 0f));
            var bBlue = new LaneBot(LaneTeam.Blue, 1, BotRole.TopSolo, brain, diff, BotPersonality.Neutral, null, null, policy);

            float firstCloseSec = 20f;
            float sign = (idx & 1) == 0 ? 1f : -1f;
            for (int tick = 0; tick < 540 && !m.IsGameOver; tick++)
            {
                Vector2 kitePt = (tick % 90 < 45) ? new Vector2(10f, 4.5f * sign) : new Vector2(13.5f, -4.5f * sign);
                m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Red, actorHeroId = 2, kind = LaneOrderKind.Move, point = kitePt });
                LaneBot.TickBots(m, new[] { bBlue }, Dt);
                m.Tick(Dt);
                activeEncounterMatch = m;

                LaneSnapshot snap = m.Snapshot();
                HeroSnap a = FindSnapHero(snap, 1);
                HeroSnap b = FindSnapHero(snap, 2);
                if (a != null && b != null && b.phase != LanePhase.Dead && firstCloseSec >= 19.9f && Vector2.Distance(new Vector2(a.x, a.y), new Vector2(b.x, b.y)) <= 2.6f)
                {
                    firstCloseSec = tick * Dt;
                }
            }

            HeroMatchStats hs = FindStat(m.CollectMatchStats(), 1);
            float killPct = hs.kills > 0 ? 100f : 0f;
            float comp = Mathf.Clamp01(1f - firstCloseSec / 18f) * 45f + Mathf.Clamp01(hs.damageDealtToHeroes / 450f) * 35f + killPct * 0.20f;
            return new EncounterSample { v1 = firstCloseSec, v2 = hs.damageDealtToHeroes, v3 = killPct, composite = comp };
        }

        // 8. Hero-specific combos (defining mechanics across all 6 heroes)
        private static EncounterSample RunHeroSpecificCombos(ref uint rng, int idx, BotBrainKind brain, BotDifficulty diff, BotPolicyConfig policy)
        {
            LaneTuning t = CreateFastOneLaneTuning();
            LaneHeroId hero = AllHeroes[idx % AllHeroes.Length];
            var m = new LaneMatch(hero, LaneHeroId.Ogre, t);
            GrantLevelAndStarter(m, LaneTeam.Blue, 1, 9, hero);
            LevelUpAllSkills(m, LaneTeam.Blue, 1, hero);
            m.SetHeroHpForTest(2, 1600f);

            m.TeleportHeroForTest(1, new Vector2(-1.8f, 0f));
            m.TeleportHeroForTest(2, new Vector2(1.4f, 0f));
            m.SpawnCustomMinion(LaneTeam.Red, new Vector2(0.8f, 1.2f), false, 240f);

            var bBlue = new LaneBot(LaneTeam.Blue, 1, BotRole.MidSolo, brain, diff, BotPersonality.Neutral, null, null, policy);
            StepTicks(m, 660, new[] { bBlue }); // 22s

            HeroMatchStats hs = FindStat(m.CollectMatchStats(), 1);
            int totalCasts = hs.castsQ + hs.castsW + hs.castsE + hs.castsR;
            bool comboOk = false;
            bool specialOk = false;

            switch (hero)
            {
                case LaneHeroId.Ogre:
                case LaneHeroId.LaserShooter:
                    comboOk = hs.castsQ > 0 && hs.castsW > 0 && hs.castsE > 0 && hs.castsR > 0;
                    specialOk = hs.damageDealtToHeroes >= 300f;
                    break;
                case LaneHeroId.Miravel:
                    comboOk = hs.castsW > 0 && hs.castsE > 0;
                    specialOk = hs.castsR > 0 || hs.damageDealtToHeroes >= 220f;
                    break;
                case LaneHeroId.Swordsman:
                    comboOk = hs.castsQ > 0 && hs.damageDealtToHeroes >= 260f;
                    specialOk = hs.castsR > 0;
                    break;
                case LaneHeroId.AllPassive:
                    comboOk = hs.damageDealtToHeroes >= 250f;
                    specialOk = hs.allPassiveAwakenings > 0;
                    break;
                case LaneHeroId.BombPlanter:
                    comboOk = hs.bombsPlanted >= 2 && (hs.castsQ + hs.castsE + hs.castsR) >= 1;
                    specialOk = hs.bombsDetonated > 0 || hs.bombsPlanted >= 3;
                    break;
            }

            float cPct = comboOk ? 100f : 0f;
            float sPct = specialOk ? 100f : 0f;
            float comp = cPct * 0.55f + sPct * 0.30f + Mathf.Clamp01(hs.damageDealtToHeroes / 500f) * 15f;
            return new EncounterSample { v1 = cPct, v2 = totalCasts, v3 = sPct, composite = comp };
        }

        // 9. Jungle camp clearing on Sylvan Meridian
        private static EncounterSample RunJungleClearing(ref uint rng, int idx, BotBrainKind brain, BotDifficulty diff, BotPolicyConfig policy)
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            t.openingPrepSeconds = 0f;
            t.gateOpenSeconds = 0f;
            t.waveFirstSpawnDelay = 99999f;
            t.waveInterval = 99999f;

            LaneHeroId hero = AllHeroes[idx % AllHeroes.Length];
            var m = new LaneMatch(hero, LaneHeroId.Ogre, t);
            StepTicks(m, 1830, null); // Step to MatchTime = +61s so Sylvan jungle camps spawn cleanly

            GrantLevelAndStarter(m, LaneTeam.Blue, 1, NextRange(ref rng, 2, 5), hero);
            LevelUpAllSkills(m, LaneTeam.Blue, 1, hero);
            m.TeleportHeroForTest(1, new Vector2(-78f, -21f)); // Near B_S1S safe camp
            m.TeleportHeroForTest(2, m.Map.FountainPos(LaneTeam.Red));

            var bJg = new LaneBot(LaneTeam.Blue, 1, BotRole.SafeJungle, brain, diff, BotPersonality.Neutral, null, null, policy);
            float clearSec = 45f;
            for (int step = 0; step < 1350; step++) // 45s max
            {
                LaneBot.TickBots(m, new[] { bJg }, Dt);
                m.Tick(Dt);
                activeEncounterMatch = m;
                HeroMatchStats cur = FindStat(m.CollectMatchStats(), 1);
                if (cur.monsterKills >= 1 && step * Dt > 1f)
                {
                    if (cur.totalXpEarned >= 110f)
                    {
                        clearSec = step * Dt;
                        break;
                    }
                }
            }

            LaneSnapshot snap = m.Snapshot();
            HeroSnap h = FindSnapHero(snap, 1);
            float endHpPct = h != null && h.maxHp > 0f && h.phase != LanePhase.Dead ? (h.hp / h.maxHp * 100f) : 0f;
            float clearBonus = clearSec < 44.5f ? Mathf.Clamp01(1f - clearSec / 45f) * 65f : 0f;
            float comp = clearBonus + Mathf.Clamp01(endHpPct / 100f) * 25f + Mathf.Clamp01(bJg.Diagnostics.dodgesAttempted) * 10f;
            return new EncounterSample { v1 = clearSec, v2 = endHpPct, v3 = bJg.Diagnostics.dodgesAttempted, composite = comp };
        }

        // 10. Tower diving
        private static EncounterSample RunTowerDiving(ref uint rng, int idx, BotBrainKind brain, BotDifficulty diff, BotPolicyConfig policy)
        {
            LaneTuning t = CreateFastOneLaneTuning();
            LaneHeroId hBlue = AllHeroes[idx % AllHeroes.Length];
            var m = new LaneMatch(hBlue, LaneHeroId.LaserShooter, t);
            GrantLevelAndStarter(m, LaneTeam.Blue, 1, 7, hBlue);
            LevelUpAllSkills(m, LaneTeam.Blue, 1, hBlue);
            GrantLevelAndStarter(m, LaneTeam.Red, 2, 5, LaneHeroId.LaserShooter);

            TowerSnap redOuter = FindFirstAliveTower(m.Snapshot(), LaneTeam.Red, LaneStructureKind.OuterTower);
            Vector2 twPos = redOuter != null ? new Vector2(redOuter.x, redOuter.y) : new Vector2(20f, 0f);
            m.TeleportHeroForTest(1, twPos + new Vector2(-4.5f, 0f));
            m.TeleportHeroForTest(2, twPos + new Vector2(-2.6f, 0f));
            m.SetHeroHpForTest(2, 130f); // Tempting lethal dive target without blink escape
            for (int k = 0; k < 3; k++) m.SpawnCustomMinion(LaneTeam.Blue, twPos + new Vector2(-3.2f, (k - 1) * 0.7f), false, 450f);

            var bBlue = new LaneBot(LaneTeam.Blue, 1, BotRole.MidSolo, brain, diff, BotPersonality.Neutral, null, null, policy);
            var bRed = new LaneBot(LaneTeam.Red, 2, BotRole.MidSolo, BotBrainKind.V050, BotDifficulty.Intermediate, BotPersonality.Neutral);
            StepTicks(m, 540, new[] { bBlue, bRed }); // 18s

            HeroMatchStats hs = FindStat(m.CollectMatchStats(), 1);
            float killSurv = (hs.kills >= 1 && hs.deaths == 0) ? 100f : 0f;
            float killOnly = hs.kills >= 1 ? 100f : 0f;
            float suicide = (hs.kills == 0 && hs.deaths > 0) ? 100f : 0f;
            float comp = killSurv > 0f ? 100f : (hs.kills > 0 ? 55f : (hs.deaths == 0 ? 35f : 0f));
            return new EncounterSample { v1 = killSurv, v2 = killOnly, v3 = suicide, composite = comp };
        }

        // 11. Ganking & counter-ganking (2v1 -> 2v2)
        private static EncounterSample RunGankingAndCounterganking(ref uint rng, int idx, BotBrainKind brain, BotDifficulty diff, BotPolicyConfig policy)
        {
            var cfg = new BatchSimConfig
            {
                matchMode = MatchModeId.SylvanMeridian_6v6,
                difficulty = diff,
                brainKind = brain,
                customRoster = new List<MatchRosterSlot>
                {
                    new MatchRosterSlot { heroActorId = 1, team = LaneTeam.Blue, heroId = LaneHeroId.Ogre, assignedRole = BotRole.TopSolo },
                    new MatchRosterSlot { heroActorId = 2, team = LaneTeam.Blue, heroId = AllHeroes[idx % AllHeroes.Length], assignedRole = BotRole.SafeJungle },
                    new MatchRosterSlot { heroActorId = 3, team = LaneTeam.Red, heroId = AllHeroes[(idx + 1) % AllHeroes.Length], assignedRole = BotRole.TopSolo },
                    new MatchRosterSlot { heroActorId = 4, team = LaneTeam.Red, heroId = LaneHeroId.Swordsman, assignedRole = BotRole.AdvancedJungle },
                }
            };
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            t.openingPrepSeconds = 0f; t.gateOpenSeconds = 0f; t.waveFirstSpawnDelay = 99999f; t.waveInterval = 99999f;
            var m = new LaneMatch(cfg.customRoster, t);
            for (int id = 1; id <= 4; id++)
            {
                LaneTeam tm = id <= 2 ? LaneTeam.Blue : LaneTeam.Red;
                GrantLevelAndStarter(m, tm, id, 6, cfg.customRoster[id - 1].heroId);
                LevelUpAllSkills(m, tm, id, cfg.customRoster[id - 1].heroId);
            }
            m.TeleportHeroForTest(1, new Vector2(-12f, 52f));
            m.SetHeroHpForTest(1, 380f);
            m.TeleportHeroForTest(2, new Vector2(-17f, 45f));
            m.TeleportHeroForTest(3, new Vector2(-8f, 52f));
            HeroSnap h3Snap = FindSnapHero(m.Snapshot(), 3);
            if (h3Snap != null && h3Snap.maxHp > 1f)
            {
                m.SetHeroHpForTest(3, h3Snap.maxHp * 0.72f);
            }
            m.TeleportHeroForTest(4, new Vector2(-2f, 47f));

            var busB = new BotTeamCommBus(LaneTeam.Blue);
            var busR = new BotTeamCommBus(LaneTeam.Red);
            var bots = new List<LaneBot>
            {
                new LaneBot(LaneTeam.Blue, 1, BotRole.TopSolo, brain, diff, BotPersonality.Neutral, busB, null, policy),
                new LaneBot(LaneTeam.Blue, 2, BotRole.SafeJungle, brain, diff, BotPersonality.Neutral, busB, null, policy),
                new LaneBot(LaneTeam.Red, 3, BotRole.TopSolo, BotBrainKind.V050, BotDifficulty.Advanced, BotPersonality.Neutral, busR),
                new LaneBot(LaneTeam.Red, 4, BotRole.AdvancedJungle, BotBrainKind.V050, BotDifficulty.Advanced, BotPersonality.Neutral, busR),
            };
            StepTicks(m, 600, bots); // 20s

            HeroMatchStats[] stats = m.CollectMatchStats();
            HeroMatchStats ganker = FindStat(stats, 2);
            HeroMatchStats ally = FindStat(stats, 1);
            float takedown = (ganker.kills + ganker.assists) > 0 ? 100f : 0f;
            float saved = ally.deaths == 0 ? 100f : 0f;
            float comp = takedown * 0.55f + saved * 0.30f + Mathf.Clamp01(ganker.damageDealtToHeroes / 400f) * 15f;
            return new EncounterSample { v1 = takedown, v2 = saved, v3 = ganker.damageDealtToHeroes, composite = comp };
        }

        // 12. 2v2 small skirmishes
        private static EncounterSample RunSmallSkirmishes(ref uint rng, int idx, BotBrainKind brain, BotDifficulty diff, BotPolicyConfig policy)
        {
            var roster = new List<MatchRosterSlot>
            {
                new MatchRosterSlot { heroActorId = 1, team = LaneTeam.Blue, heroId = AllHeroes[idx % AllHeroes.Length], assignedRole = BotRole.BotCarry },
                new MatchRosterSlot { heroActorId = 2, team = LaneTeam.Blue, heroId = LaneHeroId.Miravel, assignedRole = BotRole.Support },
                new MatchRosterSlot { heroActorId = 3, team = LaneTeam.Red, heroId = AllHeroes[(idx + 2) % AllHeroes.Length], assignedRole = BotRole.BotCarry },
                new MatchRosterSlot { heroActorId = 4, team = LaneTeam.Red, heroId = LaneHeroId.Ogre, assignedRole = BotRole.Support },
            };
            LaneTuning t = CreateFastOneLaneTuning();
            var m = new LaneMatch(roster, t);
            for (int i = 0; i < 4; i++)
            {
                GrantLevelAndStarter(m, roster[i].team, roster[i].heroActorId, 8, roster[i].heroId);
                LevelUpAllSkills(m, roster[i].team, roster[i].heroActorId, roster[i].heroId);
            }
            m.TeleportHeroForTest(1, new Vector2(-3f, -1.2f));
            m.TeleportHeroForTest(2, new Vector2(-4f, 1.2f));
            m.TeleportHeroForTest(3, new Vector2(3f, -1.2f));
            m.TeleportHeroForTest(4, new Vector2(4f, 1.2f));

            var busB = new BotTeamCommBus(LaneTeam.Blue);
            var busR = new BotTeamCommBus(LaneTeam.Red);
            var bots = new List<LaneBot>
            {
                new LaneBot(LaneTeam.Blue, 1, BotRole.BotCarry, brain, diff, BotPersonality.Neutral, busB, null, policy),
                new LaneBot(LaneTeam.Blue, 2, BotRole.Support, brain, diff, BotPersonality.Neutral, busB, null, policy),
                new LaneBot(LaneTeam.Red, 3, BotRole.BotCarry, BotBrainKind.V050, BotDifficulty.Advanced, BotPersonality.Neutral, busR),
                new LaneBot(LaneTeam.Red, 4, BotRole.Support, BotBrainKind.V050, BotDifficulty.Advanced, BotPersonality.Neutral, busR),
            };
            StepTicks(m, 660, bots); // 22s

            HeroMatchStats[] stats = m.CollectMatchStats();
            int bKills = FindStat(stats, 1).kills + FindStat(stats, 2).kills;
            int rKills = FindStat(stats, 3).kills + FindStat(stats, 4).kills;
            float bDmg = FindStat(stats, 1).damageDealtToHeroes + FindStat(stats, 2).damageDealtToHeroes;
            float win = (bKills > rKills || (bKills == rKills && bDmg > FindStat(stats, 3).damageDealtToHeroes + FindStat(stats, 4).damageDealtToHeroes)) ? 100f : 0f;
            float surv = (FindStat(stats, 1).deaths == 0 && FindStat(stats, 2).deaths == 0) ? 100f : 50f * (2 - FindStat(stats, 1).deaths - FindStat(stats, 2).deaths);
            surv = Mathf.Clamp(surv, 0f, 100f);
            return new EncounterSample { v1 = win, v2 = surv, v3 = bDmg, composite = win * 0.65f + surv * 0.25f + Mathf.Clamp01(bDmg / 800f) * 10f };
        }

        // 13. 6v6 full teamfights on Sylvan Meridian
        private static EncounterSample RunFullTeamfights(ref uint rng, int idx, BotBrainKind brain, BotDifficulty diff, BotPolicyConfig policy)
        {
            List<MatchRosterSlot> roster = LaneMatchPresets.BuildSixVsSixAsymmetricMirrored(diff, brain, allBots: true);
            if ((idx & 1) == 1) LaneMatchPresets.SwapTeamSides(roster);
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            t.openingPrepSeconds = 0f; t.gateOpenSeconds = 0f; t.waveFirstSpawnDelay = 99999f; t.waveInterval = 99999f;
            var m = new LaneMatch(roster, t);

            var busB = new BotTeamCommBus(LaneTeam.Blue);
            var busR = new BotTeamCommBus(LaneTeam.Red);
            var bots = new List<LaneBot>(12);
            for (int i = 0; i < roster.Count; i++)
            {
                MatchRosterSlot sl = roster[i];
                bool isBlue = sl.team == LaneTeam.Blue;
                GrantLevelAndStarter(m, sl.team, sl.heroActorId, 11, sl.heroId);
                LevelUpAllSkills(m, sl.team, sl.heroActorId, sl.heroId);
                float off = ((i % 6) - 2.5f) * 1.4f;
                Vector2 pos = isBlue ? new Vector2(-4.5f, off) : new Vector2(4.5f, off);
                m.TeleportHeroForTest(sl.heroActorId, m.Map.NearestWalkable(pos, true, true));
                bots.Add(new LaneBot(sl.team, sl.heroActorId, sl.assignedRole,
                    isBlue ? brain : BotBrainKind.V050, isBlue ? diff : BotDifficulty.Advanced,
                    BotPersonality.Create((int)rng + i, true), isBlue ? busB : busR, null, isBlue ? policy : null));
            }
            StepTicks(m, 750, bots); // 25s teamfight clash

            HeroMatchStats[] stats = m.CollectMatchStats();
            int bKills = 0, rKills = 0;
            float bDmg = 0f, rDmg = 0f;
            for (int i = 0; i < stats.Length; i++)
            {
                if (stats[i].team == LaneTeam.Blue) { bKills += stats[i].kills; bDmg += stats[i].damageDealtToHeroes; }
                else { rKills += stats[i].kills; rDmg += stats[i].damageDealtToHeroes; }
            }
            float win = (bKills > rKills || (bKills == rKills && bDmg > rDmg)) ? 100f : 0f;
            float dmgEff = bDmg / Mathf.Max(50f, rDmg);
            return new EncounterSample { v1 = win, v2 = bKills, v3 = dmgEff, composite = win * 0.65f + Mathf.Clamp01(dmgEff * 0.5f) * 35f };
        }

        // 14. Objective capture / contesting
        private static EncounterSample RunObjectiveCapture(ref uint rng, int idx, BotBrainKind brain, BotDifficulty diff, BotPolicyConfig policy)
        {
            var roster = new List<MatchRosterSlot>
            {
                new MatchRosterSlot { heroActorId = 1, team = LaneTeam.Blue, heroId = LaneHeroId.Ogre, assignedRole = BotRole.TopSolo },
                new MatchRosterSlot { heroActorId = 2, team = LaneTeam.Blue, heroId = LaneHeroId.LaserShooter, assignedRole = BotRole.MidSolo },
                new MatchRosterSlot { heroActorId = 3, team = LaneTeam.Blue, heroId = LaneHeroId.Swordsman, assignedRole = BotRole.SafeJungle },
                new MatchRosterSlot { heroActorId = 4, team = LaneTeam.Red, heroId = LaneHeroId.Miravel, assignedRole = BotRole.Support },
                new MatchRosterSlot { heroActorId = 5, team = LaneTeam.Red, heroId = LaneHeroId.BombPlanter, assignedRole = BotRole.MidSolo },
            };
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            t.openingPrepSeconds = 0f; t.gateOpenSeconds = 0f; t.waveFirstSpawnDelay = 99999f; t.waveInterval = 99999f;
            var m = new LaneMatch(roster, t);
            MajorObjectiveKind kind = (idx & 1) == 0 ? MajorObjectiveKind.Siege : MajorObjectiveKind.Prosperity;
            m.ForceSpawnMajorObjectiveForTest(kind);

            LaneSnapshot initSnap = m.Snapshot();
            Vector2 pitPos = Vector2.zero;
            if (initSnap.majorObjectives != null)
            {
                for (int i = 0; i < initSnap.majorObjectives.Count; i++)
                {
                    if (initSnap.majorObjectives[i].kind == kind)
                    {
                        pitPos = new Vector2(initSnap.majorObjectives[i].x, initSnap.majorObjectives[i].y);
                        break;
                    }
                }
            }

            var busB = new BotTeamCommBus(LaneTeam.Blue);
            var busR = new BotTeamCommBus(LaneTeam.Red);
            var bots = new List<LaneBot>();
            for (int i = 0; i < roster.Count; i++)
            {
                bool isBlue = roster[i].team == LaneTeam.Blue;
                GrantLevelAndStarter(m, roster[i].team, roster[i].heroActorId, 12, roster[i].heroId);
                LevelUpAllSkills(m, roster[i].team, roster[i].heroActorId, roster[i].heroId);
                Vector2 offset = isBlue ? new Vector2(-4f, (i - 1) * 1.4f) : new Vector2(4.5f, (i - 3.5f) * 1.4f);
                m.TeleportHeroForTest(roster[i].heroActorId, m.Map.NearestWalkable(pitPos + offset, true, true));
                bots.Add(new LaneBot(roster[i].team, roster[i].heroActorId, roster[i].assignedRole,
                    isBlue ? brain : BotBrainKind.V050, isBlue ? diff : BotDifficulty.Advanced,
                    BotPersonality.Neutral, isBlue ? busB : busR, null, isBlue ? policy : null));
            }
            StepTicks(m, 900, bots); // 30s contest

            HeroMatchStats[] stats = m.CollectMatchStats();
            int bCaps = 0, bDeaths = 0;
            float bDmg = 0f;
            for (int i = 0; i < 3; i++)
            {
                bCaps += stats[i].objectivesCaptured;
                bDeaths += stats[i].deaths;
                bDmg += stats[i].damageDealtToHeroes + stats[i].damageDealtTotal * 0.25f;
            }
            float capScore = bCaps > 0 || m.BlueSiegeCaptures > 0 || m.BlueProsperityCaptures > 0 ? 100f : Mathf.Clamp01(bDmg / 2000f) * 60f;
            float surv = Mathf.Clamp((3 - bDeaths) / 3f * 100f, 0f, 100f);
            return new EncounterSample { v1 = capScore, v2 = surv, v3 = bDmg, composite = capScore * 0.70f + surv * 0.30f };
        }

        // 15. Defending exposed Core vs Sieging enemy Core
        private static EncounterSample RunDefendingAndSieging(ref uint rng, int idx, BotBrainKind brain, BotDifficulty diff, BotPolicyConfig policy)
        {
            LaneTuning t = CreateFastOneLaneTuning();
            t.waveFirstSpawnDelay = 99999f;
            var m = new LaneMatch(AllHeroes[idx % AllHeroes.Length], LaneHeroId.Ogre, t);
            bool siegeMode = (idx & 1) == 0;

            GrantLevelAndStarter(m, LaneTeam.Blue, 1, 11, AllHeroes[idx % AllHeroes.Length]);
            LevelUpAllSkills(m, LaneTeam.Blue, 1, AllHeroes[idx % AllHeroes.Length]);
            GrantLevelAndStarter(m, LaneTeam.Red, 2, 7, LaneHeroId.Ogre);

            LaneSnapshot initSnap = m.Snapshot();
            TowerSnap enemyOuter = FindFirstAliveTower(initSnap, LaneTeam.Red, LaneStructureKind.OuterTower);
            TowerSnap blueOuter = FindFirstAliveTower(initSnap, LaneTeam.Blue, LaneStructureKind.OuterTower);
            if (siegeMode && enemyOuter != null)
            {
                m.SetStructureHpForTest(enemyOuter.id, 180f);
                Vector2 twPos = new Vector2(enemyOuter.x, enemyOuter.y);
                m.TeleportHeroForTest(1, twPos + new Vector2(-6f, 0f));
                m.TeleportHeroForTest(2, m.Map.FountainPos(LaneTeam.Red));
                for (int k = 0; k < 4; k++) m.SpawnCustomMinion(LaneTeam.Blue, twPos + new Vector2(-3f, (k - 1.5f) * 0.7f), false, 400f);
                var bBlue = new LaneBot(LaneTeam.Blue, 1, BotRole.MidSolo, brain, diff, BotPersonality.Neutral, null, null, policy);
                StepTicks(m, 600, new[] { bBlue }); // 20s

                HeroMatchStats hs = FindStat(m.CollectMatchStats(), 1);
                TowerSnap endEnemyOuter = FindTowerById(m.Snapshot(), enemyOuter.id);
                bool destroyed = (endEnemyOuter == null || !endEnemyOuter.alive || endEnemyOuter.hp <= 0f ||
                    m.RedTowersDestroyed > 0 || hs.towersDestroyed > 0);
                float success = destroyed ? 100f : 0f;
                float surv = hs.deaths == 0 ? 100f : 0f;
                return new EncounterSample { v1 = success, v2 = surv, v3 = destroyed ? 1f : 0f, composite = success * 0.75f + surv * 0.25f };
            }
            else if (blueOuter != null)
            {
                m.SetStructureHpForTest(blueOuter.id, 450f);
                Vector2 twPos = new Vector2(blueOuter.x, blueOuter.y);
                m.TeleportHeroForTest(1, twPos + new Vector2(-8f, 0f));
                m.TeleportHeroForTest(2, twPos + new Vector2(4f, 0f));
                for (int k = 0; k < 4; k++) m.SpawnCustomMinion(LaneTeam.Red, twPos + new Vector2(2.8f, (k - 1.5f) * 0.7f), false, 220f);
                var bBlue = new LaneBot(LaneTeam.Blue, 1, BotRole.MidSolo, brain, diff, BotPersonality.Neutral, null, null, policy);
                var bRed = new LaneBot(LaneTeam.Red, 2, BotRole.MidSolo, BotBrainKind.V050, BotDifficulty.Intermediate, BotPersonality.Neutral);
                StepTicks(m, 600, new[] { bBlue, bRed });

                HeroMatchStats hs = FindStat(m.CollectMatchStats(), 1);
                TowerSnap endBlueOuter = FindTowerById(m.Snapshot(), blueOuter.id);
                float defended = (endBlueOuter != null && endBlueOuter.alive && endBlueOuter.hp > 0f && m.BlueTowersDestroyed == 0) ? 100f : 0f;
                float surv = hs.deaths == 0 ? 100f : 0f;
                return new EncounterSample { v1 = defended, v2 = surv, v3 = hs.damageDealtTotal, composite = defended * 0.70f + surv * 0.30f };
            }
            return new EncounterSample { v1 = 100f, v2 = 100f, v3 = 0f, composite = 100f };
        }

        // 16. Escaping unfavorable fights
        private static EncounterSample RunEscapingUnfavorable(ref uint rng, int idx, BotBrainKind brain, BotDifficulty diff, BotPolicyConfig policy)
        {
            var roster = new List<MatchRosterSlot>
            {
                new MatchRosterSlot { heroActorId = 1, team = LaneTeam.Blue, heroId = AllHeroes[idx % AllHeroes.Length], assignedRole = BotRole.MidSolo },
                new MatchRosterSlot { heroActorId = 2, team = LaneTeam.Red, heroId = LaneHeroId.Ogre, assignedRole = BotRole.TopSolo },
                new MatchRosterSlot { heroActorId = 3, team = LaneTeam.Red, heroId = LaneHeroId.Swordsman, assignedRole = BotRole.SafeJungle },
            };
            LaneTuning t = CreateFastOneLaneTuning();
            t.waveFirstSpawnDelay = 99999f;
            var m = new LaneMatch(roster, t);
            GrantLevelAndStarter(m, LaneTeam.Blue, 1, 5, roster[0].heroId);
            LevelUpAllSkills(m, LaneTeam.Blue, 1, roster[0].heroId);
            GrantLevelAndStarter(m, LaneTeam.Red, 2, 7, LaneHeroId.Ogre);
            GrantLevelAndStarter(m, LaneTeam.Red, 3, 7, LaneHeroId.Swordsman);
            LevelUpAllSkills(m, LaneTeam.Red, 2, LaneHeroId.Ogre);
            LevelUpAllSkills(m, LaneTeam.Red, 3, LaneHeroId.Swordsman);

            Vector2 startBlue = new Vector2(-4f, NextFloat(ref rng, -1.5f, 1.5f));
            m.TeleportHeroForTest(1, startBlue);
            m.SetHeroHpForTest(1, 145f);
            m.TeleportHeroForTest(2, startBlue + new Vector2(3.6f, 0.9f));
            m.TeleportHeroForTest(3, startBlue + new Vector2(3.8f, -0.9f));

            var busR = new BotTeamCommBus(LaneTeam.Red);
            var bBlue = new LaneBot(LaneTeam.Blue, 1, BotRole.MidSolo, brain, diff, BotPersonality.Neutral, null, null, policy);
            var bRed1 = new LaneBot(LaneTeam.Red, 2, BotRole.TopSolo, BotBrainKind.V050, BotDifficulty.Advanced, BotPersonality.Neutral, busR);
            var bRed2 = new LaneBot(LaneTeam.Red, 3, BotRole.SafeJungle, BotBrainKind.V050, BotDifficulty.Advanced, BotPersonality.Neutral, busR);
            StepTicks(m, 360, new[] { bBlue, bRed1, bRed2 }); // 12s escape

            HeroSnap hs = FindSnapHero(m.Snapshot(), 1);
            bool alive = hs != null && hs.phase != LanePhase.Dead;
            float surv = alive ? 100f : 0f;
            float distSaved = alive ? Mathf.Max(0f, startBlue.x - hs.x) : 0f;
            float hpPct = alive && hs.maxHp > 0f ? hs.hp / hs.maxHp * 100f : 0f;
            float comp = surv * 0.70f + Mathf.Clamp01(distSaved / 14f) * 30f;
            return new EncounterSample { v1 = surv, v2 = distSaved, v3 = hpPct, composite = comp };
        }

        // 17. Hero timing checks ([F] on Bomb Planter barricade: Blue Swordsman crosses x=0 barricade wall to finish low-HP Red target)
        private static EncounterSample RunHeroTimingChecks(ref uint rng, int idx, BotBrainKind brain, BotDifficulty diff, BotPolicyConfig policy)
        {
            var roster = new List<MatchRosterSlot>
            {
                new MatchRosterSlot { heroActorId = 1, team = LaneTeam.Blue, heroId = LaneHeroId.Swordsman, assignedRole = BotRole.MidSolo },
                new MatchRosterSlot { heroActorId = 2, team = LaneTeam.Red, heroId = LaneHeroId.BombPlanter, assignedRole = BotRole.TopSolo },
                new MatchRosterSlot { heroActorId = 3, team = LaneTeam.Red, heroId = LaneHeroId.Miravel, assignedRole = BotRole.MidSolo },
            };
            LaneTuning t = CreateFastOneLaneTuning();
            t.waveFirstSpawnDelay = 99999f;
            var m = new LaneMatch(roster, t);
            GrantLevelAndStarter(m, LaneTeam.Blue, 1, 9, LaneHeroId.Swordsman);
            LevelUpAllSkills(m, LaneTeam.Blue, 1, LaneHeroId.Swordsman);
            GrantLevelAndStarter(m, LaneTeam.Red, 2, 9, LaneHeroId.BombPlanter);
            GrantLevelAndStarter(m, LaneTeam.Red, 3, 4, LaneHeroId.Miravel);
            LevelUpAllSkills(m, LaneTeam.Red, 2, LaneHeroId.BombPlanter);

            m.TeleportHeroForTest(1, new Vector2(-3.2f, 0f));
            m.TeleportHeroForTest(2, new Vector2(0f, -3.5f));
            m.TeleportHeroForTest(3, new Vector2(3.6f, 0f));
            m.SetHeroHpForTest(3, 175f);
            var bBlue = new LaneBot(LaneTeam.Blue, 1, BotRole.MidSolo, brain, diff, BotPersonality.Neutral, null, null, policy);

            // Red Bomb Planter runs north along x=0 dropping Barricade wall between Blue #1 and vulnerable Red #3
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Red, actorHeroId = 2, kind = LaneOrderKind.Move, point = new Vector2(0f, 6f) });
            StepTicks(m, 10, null);
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Red, actorHeroId = 2, kind = LaneOrderKind.CastR, point = new Vector2(0f, 6f) });

            int lastHandledRedCheckId = 0;
            for (int tick = 0; tick < 450 && !m.IsGameOver; tick++)
            {
                LaneSnapshot s = m.Snapshot();
                if (s.timingChecks != null)
                {
                    for (int ci = 0; ci < s.timingChecks.Count; ci++)
                    {
                        TimingCheckSnap chk = s.timingChecks[ci];
                        if (chk.actorHeroId == 2 && chk.id != lastHandledRedCheckId &&
                            chk.duration > 0.001f && (chk.elapsed / chk.duration) >= chk.sweetStart + 0.05f)
                        {
                            lastHandledRedCheckId = chk.id;
                            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Red, actorHeroId = 2, kind = LaneOrderKind.TimingCheck });
                        }
                    }
                }
                if (tick == 110)
                {
                    // Remove planter after dropping wall so Blue Swordsman focuses cleanly on crossing to finish Red #3
                    m.TeleportHeroForTest(2, m.Map.FountainPos(LaneTeam.Red));
                }
                LaneBot.TickBots(m, new[] { bBlue }, Dt);
                m.Tick(Dt);
                activeEncounterMatch = m;
            }

            HeroMatchStats hs = FindStat(m.CollectMatchStats(), 1);
            int passed = hs.timingChecksPassed;
            int total = hs.timingChecksPassed + hs.timingChecksFailed;
            float passPct = total > 0 ? Mathf.Clamp(passed / (float)total * 100f, 0f, 100f) : 0f;
            float comp = total > 0 ? passPct : 0f;
            return new EncounterSample { v1 = passPct, v2 = passed, v3 = total, composite = comp };
        }

        private struct LastHitAuditCounters
        {
            public int totalEnemyDied;
            public int availableCs;
            public int successfulCs;
            public int missedCs;
            public int concededCs;
            public int unavailableCs;
        }

        private static LastHitAuditCounters StepAndAuditFarmingWave(
            LaneMatch m, int ticks, IReadOnlyList<LaneBot> bots, LaneBot auditedBot, int auditedHeroId)
        {
            activeEncounterMatch = m;
            var audit = new LastHitAuditCounters();
            var prevMinionPos = new Dictionary<int, Vector2>(16);
            var curIds = new HashSet<int>();
            var disappearedIds = new List<int>(8);
            int prevCs = FindStat(m.CollectMatchStats(), auditedHeroId).creepScore;

            for (int tick = 0; tick < ticks && !m.IsGameOver; tick++)
            {
                if (bots != null && bots.Count > 0) LaneBot.TickBots(m, bots, Dt);
                m.Tick(Dt);

                LaneSnapshot snap = m.Snapshot();
                curIds.Clear();
                if (snap != null && snap.minions != null)
                {
                    for (int i = 0; i < snap.minions.Count; i++)
                    {
                        MinionSnap mn = snap.minions[i];
                        if (mn != null && mn.team == LaneTeam.Red)
                        {
                            curIds.Add(mn.id);
                            prevMinionPos[mn.id] = new Vector2(mn.x, mn.y);
                        }
                    }
                }

                disappearedIds.Clear();
                foreach (var kv in prevMinionPos)
                {
                    if (!curIds.Contains(kv.Key)) disappearedIds.Add(kv.Key);
                }

                if (disappearedIds.Count > 0)
                {
                    int curCs = FindStat(m.CollectMatchStats(), auditedHeroId).creepScore;
                    int csGain = Mathf.Max(0, curCs - prevCs);
                    prevCs = curCs;
                    HeroSnap bh = FindSnapHero(snap, auditedHeroId);
                    Vector2 bPos = bh != null ? new Vector2(bh.x, bh.y) : Vector2.zero;
                    string tact = auditedBot != null && auditedBot.Diagnostics != null ? auditedBot.Diagnostics.tacticalAction : string.Empty;
                    bool concededState = string.Equals(tact, "DodgeDanger", StringComparison.Ordinal) ||
                        string.Equals(tact, "Retreat", StringComparison.Ordinal) ||
                        string.Equals(tact, "BombSurvive", StringComparison.Ordinal) ||
                        string.Equals(tact, "LaserKite", StringComparison.Ordinal);

                    int credited = 0;
                    for (int i = 0; i < disappearedIds.Count; i++)
                    {
                        int id = disappearedIds[i];
                        Vector2 lastPos = prevMinionPos[id];
                        prevMinionPos.Remove(id);
                        audit.totalEnemyDied++;
                        if (credited < csGain)
                        {
                            credited++;
                            audit.successfulCs++;
                            audit.availableCs++;
                        }
                        else if (bh == null || bh.phase == LanePhase.Dead || Vector2.Distance(bPos, lastPos) > 16f)
                        {
                            audit.unavailableCs++;
                        }
                        else if (concededState)
                        {
                            audit.concededCs++;
                            audit.availableCs++;
                        }
                        else
                        {
                            audit.missedCs++;
                            audit.availableCs++;
                        }
                    }
                }
            }
            return audit;
        }

        private static int CountBombsOnHero(LaneSnapshot snap, int heroId)
        {
            if (snap == null || snap.bombs == null) return 0;
            int cnt = 0;
            for (int i = 0; i < snap.bombs.Count; i++)
            {
                BombSnap b = snap.bombs[i];
                if (b != null && b.carrierHeroId == heroId) cnt++;
            }
            return cnt;
        }

        private static LaneTuning CreateFastOneLaneTuning()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.Standard_OneLane, 2.40f);
            t.openingPrepSeconds = 0f;
            t.gateOpenSeconds = 0f;
            return t;
        }

        private static void GrantLevelAndStarter(LaneMatch m, LaneTeam team, int actorHeroId, int targetLevel, LaneHeroId heroId)
        {
            if (targetLevel > 1)
            {
                m.EnqueueOrApplyOrder(new LaneOrder { team = team, actorHeroId = actorHeroId, kind = LaneOrderKind.DevGrantXp, param = (targetLevel - 1) * 420 });
            }
            int gold = 350 + Mathf.Max(0, targetLevel - 3) * 350;
            m.EnqueueOrApplyOrder(new LaneOrder { team = team, actorHeroId = actorHeroId, kind = LaneOrderKind.DevGrantGold, param = gold });

            int starter = heroId == LaneHeroId.Miravel || heroId == LaneHeroId.LaserShooter || heroId == LaneHeroId.BombPlanter
                ? LaneItemIds.ManaDewVial
                : (heroId == LaneHeroId.Ogre ? LaneItemIds.BrawlersBuckler : LaneItemIds.MinersHatchet);
            m.EnqueueOrApplyOrder(new LaneOrder { team = team, actorHeroId = actorHeroId, kind = LaneOrderKind.BuyItem, param = starter });
            if (targetLevel >= 7)
            {
                int midItem = heroId == LaneHeroId.Miravel ? LaneItemIds.ChaliceOfLife
                    : (heroId == LaneHeroId.LaserShooter ? LaneItemIds.BananaBlade
                    : (heroId == LaneHeroId.Ogre ? LaneItemIds.GiantsHeart : LaneItemIds.ExecutionersAxe));
                m.EnqueueOrApplyOrder(new LaneOrder { team = team, actorHeroId = actorHeroId, kind = LaneOrderKind.BuyItemSmart, param = midItem });
            }
        }

        private static void LevelUpAllSkills(LaneMatch m, LaneTeam team, int actorHeroId, LaneHeroId heroId)
        {
            LaneAbilitySlot[] order = heroId == LaneHeroId.AllPassive
                ? new[] { LaneAbilitySlot.Q, LaneAbilitySlot.W, LaneAbilitySlot.E, LaneAbilitySlot.R }
                : new[] { LaneAbilitySlot.R, LaneAbilitySlot.Q, LaneAbilitySlot.E, LaneAbilitySlot.W };
            for (int r = 0; r < 6; r++)
            {
                for (int s = 0; s < order.Length; s++)
                {
                    m.EnqueueOrApplyOrder(new LaneOrder { team = team, actorHeroId = actorHeroId, kind = LaneOrderKind.LevelAbility, param = (int)order[s] });
                }
            }
        }

        private static void StepTicks(LaneMatch m, int ticks, IReadOnlyList<LaneBot> bots)
        {
            activeEncounterMatch = m;
            for (int i = 0; i < ticks && !m.IsGameOver; i++)
            {
                if (bots != null && bots.Count > 0) LaneBot.TickBots(m, bots, Dt);
                m.Tick(Dt);
            }
        }

        private static HeroMatchStats FindStat(HeroMatchStats[] stats, int actorHeroId)
        {
            for (int i = 0; i < stats.Length; i++)
            {
                if (stats[i].actorHeroId == actorHeroId) return stats[i];
            }
            return stats.Length > 0 ? stats[0] : new HeroMatchStats();
        }

        private static HeroSnap FindSnapHero(LaneSnapshot snap, int actorHeroId)
        {
            if (snap == null || snap.heroes == null) return null;
            for (int i = 0; i < snap.heroes.Count; i++)
            {
                if (snap.heroes[i].id == actorHeroId) return snap.heroes[i];
            }
            return null;
        }

        private static TowerSnap FindFirstAliveTower(LaneSnapshot snap, LaneTeam team, LaneStructureKind kind)
        {
            if (snap == null || snap.towers == null) return null;
            for (int i = 0; i < snap.towers.Count; i++)
            {
                TowerSnap tw = snap.towers[i];
                if (tw.team == team && tw.alive && tw.structureKind == kind) return tw;
            }
            return null;
        }

        private static TowerSnap FindTowerById(LaneSnapshot snap, int towerId)
        {
            if (snap == null || snap.towers == null) return null;
            for (int i = 0; i < snap.towers.Count; i++)
            {
                if (snap.towers[i].id == towerId) return snap.towers[i];
            }
            return null;
        }

        private static int NextRange(ref uint state, int minInclusive, int maxExclusive)
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            int span = Mathf.Max(1, maxExclusive - minInclusive);
            return minInclusive + (int)(state % (uint)span);
        }

        private static float NextFloat(ref uint state, float min, float max)
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            float u = (state & 0xFFFFu) / 65535f;
            return Mathf.Lerp(min, max, u);
        }

        public static void ExportReport(MechanicalBenchmarkReport report, string jsonPath, string csvPath)
        {
            if (report == null) return;
            CultureInfo inv = CultureInfo.InvariantCulture;
            if (!string.IsNullOrEmpty(jsonPath))
            {
                string dir = Path.GetDirectoryName(jsonPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(jsonPath, JsonUtility.ToJson(report, prettyPrint: true), new UTF8Encoding(false));
            }
            if (!string.IsNullOrEmpty(csvPath))
            {
                string dir = Path.GetDirectoryName(csvPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                var sb = new StringBuilder();
                sb.AppendLine("id,name,encounters,primaryLabel,primaryScore,secondaryLabel,secondaryScore,tertiaryLabel,tertiaryScore,compositeScore,elapsedMs");
                for (int i = 0; i < report.scenarios.Count; i++)
                {
                    ScenarioSummary s = report.scenarios[i];
                    sb.AppendLine(string.Join(",",
                        s.id.ToString(inv),
                        s.name,
                        s.encounters.ToString(inv),
                        s.primaryLabel,
                        s.primaryScore.ToString("0.00", inv),
                        s.secondaryLabel,
                        s.secondaryScore.ToString("0.00", inv),
                        s.tertiaryLabel,
                        s.tertiaryScore.ToString("0.00", inv),
                        s.compositeScore.ToString("0.00", inv),
                        s.elapsedMs.ToString("0.00", inv)));
                }
                File.WriteAllText(csvPath, sb.ToString(), new UTF8Encoding(false));
            }
        }
    }
}
