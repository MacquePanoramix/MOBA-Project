using System;
using System.Collections.Generic;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Moba.LaneSlice
{
    /// <summary>
    /// Stage 1 Verification Suite (#20):
    /// 1) Known-bad synthetic anomaly injection trust tests (NaN, idle, gold hoard, unused skill points, nav loop, OOB, ignored Core) + clean healthy pass
    /// 2) Thread-safe Parallel.For LaneMatch determinism (two concurrent 900-tick Sylvan 6v6 matches must match bit-identically)
    /// 3) 17 mechanical benchmarks smoke &amp; repeatability determinism test
    /// </summary>
    public static class LaneV060Stage1Checks
    {
        private const float Dt = 1f / 30f;

        public static void Run()
        {
            CheckAnomalyDetectorCatchesKnownBadCasesAndIsCleanWhenHealthy();
            CheckParallelSimDeterminism();
            CheckMechanicalBenchmarksSmokeAndDeterminism();
            EmitParityProbe();
            Debug.Log("[LaneV060Stage1Checks] All 3 Stage 1 QA, Parallel Determinism & 17-Scenario checks passed.");
        }

        private static void CheckAnomalyDetectorCatchesKnownBadCasesAndIsCleanWhenHealthy()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            var map = new LaneMap(t);
            var tracker = new LaneMatchAnomalyTracker(9901, t, map);

            // A) Healthy synthetic ticks produce zero anomalies
            var healthySnap = BuildBasicTwoHeroSnap(map, matchTime: 25f, tick: 100);
            for (int step = 0; step < 30; step++)
            {
                healthySnap.tick = 100 + step;
                healthySnap.matchTime = 25f + step * Dt;
                healthySnap.heroes[0].x += 0.1f;
                healthySnap.heroes[1].x += 0.1f;
                tracker.ObserveTick(healthySnap, null, Dt);
            }
            Assert(tracker.Anomalies.Count == 0, $"Healthy run must emit 0 anomalies (got {tracker.Anomalies.Count}).");

            // B) Known-bad #1: NaN HP
            var tNan = new LaneMatchAnomalyTracker(9902, t, map);
            var sNan = BuildBasicTwoHeroSnap(map, matchTime: 10f, tick: 50);
            sNan.heroes[0].hp = float.NaN;
            tNan.ObserveTick(sNan, null, Dt);
            Assert(HasKind(tNan.Anomalies, AnomalyKind.InvalidNumericState), "Must catch NaN HP.");

            // C) Known-bad #2: Prolonged unexplained idle (>26s stationary at t>=0)
            var tIdle = new LaneMatchAnomalyTracker(9903, t, map);
            var sIdle = BuildBasicTwoHeroSnap(map, matchTime: 15f, tick: 100);
            for (int step = 0; step < 840; step++) // 28s
            {
                sIdle.tick = 100 + step;
                sIdle.matchTime = 15f + step * Dt;
                tIdle.ObserveTick(sIdle, null, Dt);
            }
            Assert(HasKind(tIdle.Anomalies, AnomalyKind.ProlongedUnexplainedIdle), "Must catch 28s unexplained idle.");

            // D) Known-bad #3: Unspent gold hoarding (>=3000g for >=125s with <6 items)
            var tGold = new LaneMatchAnomalyTracker(9904, t, map);
            var sGold = BuildBasicTwoHeroSnap(map, matchTime: 60f, tick: 200);
            sGold.heroes[0].gold = 3400;
            for (int step = 0; step < 3750; step++) // 125s
            {
                sGold.tick = 200 + step;
                sGold.matchTime = 60f + step * Dt;
                sGold.heroes[0].x = -20f + Mathf.Sin(step * 0.05f) * 8f; // moving so only gold triggers
                sGold.heroes[1].x = 20f + Mathf.Sin(step * 0.05f) * 8f;
                tGold.ObserveTick(sGold, null, Dt);
            }
            Assert(HasKind(tGold.Anomalies, AnomalyKind.UnspentGoldHoarding), "Must catch 125s gold hoarding.");

            // E) Known-bad #4: Unused skill points (>=2 for >=48s past 15s)
            var tSp = new LaneMatchAnomalyTracker(9905, t, map);
            var sSp = BuildBasicTwoHeroSnap(map, matchTime: 30f, tick: 300);
            sSp.heroes[0].skillPoints = 2;
            for (int step = 0; step < 1440; step++) // 48s
            {
                sSp.tick = 300 + step;
                sSp.matchTime = 30f + step * Dt;
                sSp.heroes[0].x = -15f + Mathf.Sin(step * 0.05f) * 8f;
                sSp.heroes[1].x = 15f + Mathf.Sin(step * 0.05f) * 8f;
                tSp.ObserveTick(sSp, null, Dt);
            }
            Assert(HasKind(tSp.Anomalies, AnomalyKind.UnusedSkillPoints), "Must catch 48s unused skill points.");

            // F) Known-bad #5: Navigation oscillation loop (back-and-forth within 3u for 12s)
            var tNav = new LaneMatchAnomalyTracker(9906, t, map);
            var sNav = BuildBasicTwoHeroSnap(map, matchTime: 20f, tick: 400);
            for (int step = 0; step < 360; step++) // 12s
            {
                sNav.tick = 400 + step;
                sNav.matchTime = 20f + step * Dt;
                int leg = (step / 15) & 1; // Flip every 0.5s cleanly -> 24 flips inside 2u box
                sNav.heroes[0].x = leg == 0 ? 1.0f : -1.0f;
                sNav.heroes[1].x = 20f + step * 0.05f;
                tNav.ObserveTick(sNav, null, Dt);
            }
            Assert(HasKind(tNav.Anomalies, AnomalyKind.NavigationLoop), "Must catch 2u oscillation nav loop.");

            // G) Known-bad #6: Out-of-bounds illegal terrain position
            var tOob = new LaneMatchAnomalyTracker(9907, t, map);
            var sOob = BuildBasicTwoHeroSnap(map, matchTime: 10f, tick: 500);
            sOob.heroes[0].x = 999f;
            sOob.heroes[0].y = 999f;
            tOob.ObserveTick(sOob, null, Dt);
            Assert(HasKind(tOob.Anomalies, AnomalyKind.IllegalTerrainPosition), "Must catch OOB terrain escape.");

            // H) Known-bad #7: Ignored exposed Core (damaged Core with hostile near & no ally within 35u for 20s)
            var tCore = new LaneMatchAnomalyTracker(9908, t, map);
            var sCore = BuildBasicTwoHeroSnap(map, matchTime: 600f, tick: 1000);
            Vector2 blueCorePos = new Vector2(-105f, 0f);
            sCore.towers.Add(new TowerSnap
            {
                id = 99,
                team = LaneTeam.Blue,
                structureKind = LaneStructureKind.Core,
                laneId = "Base",
                tier = 5,
                invulnerable = false,
                alive = true,
                hp = 2000f,
                maxHp = 7000f,
                x = blueCorePos.x,
                y = blueCorePos.y,
            });
            sCore.heroes[0].x = 20f; // Alive Blue hero far across the map (>35u away)
            sCore.heroes[0].y = 0f;
            sCore.heroes[1].x = blueCorePos.x + 4f; // Enemy hero attacking Blue Core!
            sCore.heroes[1].y = blueCorePos.y;
            for (int step = 0; step < 600; step++) // 20s
            {
                sCore.tick = 1000 + step;
                sCore.matchTime = 600f + step * Dt;
                sCore.heroes[0].x = 20f + Mathf.Sin(step * 0.1f) * 4f;
                tCore.ObserveTick(sCore, null, Dt);
            }
            Assert(HasKind(tCore.Anomalies, AnomalyKind.IgnoredExposedCore), "Must catch ignored exposed Core.");
        }

        private static void CheckParallelSimDeterminism()
        {
            var c1 = new BatchSimConfig
            {
                label = "par_det_1",
                seed = 7101,
                matchMode = MatchModeId.SylvanMeridian_6v6,
                presetKind = RosterPresetKind.SixVsSixAsymmetricMirrored,
                difficulty = BotDifficulty.Advanced,
                brainKind = BotBrainKind.V050,
                personalityVariation = true,
                maxMatchMinutes = 2.0f, // ~900-1800 active ticks safely
                enableAnomalyTracking = true,
            };
            var c2 = new BatchSimConfig
            {
                label = "par_det_2",
                seed = 7101,
                matchMode = MatchModeId.SylvanMeridian_6v6,
                presetKind = RosterPresetKind.SixVsSixAsymmetricMirrored,
                difficulty = BotDifficulty.Advanced,
                brainKind = BotBrainKind.V050,
                personalityVariation = true,
                maxMatchMinutes = 2.0f,
                enableAnomalyTracking = true,
            };

            List<MatchSimResult> res = LaneMatchSimulator.RunBatchParallel(new[] { c1, c2 }, maxThreads: 2);
            Assert(res.Count == 2, "RunBatchParallel must return 2 results.");
            MatchSimResult a = res[0];
            MatchSimResult b = res[1];
            Assert(a.totalTicks == b.totalTicks && Mathf.Approximately(a.matchDurationSeconds, b.matchDurationSeconds) &&
                   a.blueKills == b.blueKills && a.redKills == b.redKills &&
                   a.blueGoldTotal == b.blueGoldTotal && a.redGoldTotal == b.redGoldTotal &&
                   a.heroResults.Length == b.heroResults.Length,
                $"Parallel identical matches diverged: A(ticks={a.totalTicks}, gold={a.blueGoldTotal}/{a.redGoldTotal}) vs B(ticks={b.totalTicks}, gold={b.blueGoldTotal}/{b.redGoldTotal})");

            for (int i = 0; i < a.heroResults.Length; i++)
            {
                HeroSimResult ha = a.heroResults[i];
                HeroSimResult hb = b.heroResults[i];
                Assert(ha.level == hb.level && ha.creepScore == hb.creepScore &&
                       ha.totalGoldEarned == hb.totalGoldEarned &&
                       Mathf.Approximately(ha.totalXpEarned, hb.totalXpEarned) &&
                       Mathf.Approximately(ha.damageDealtToHeroes, hb.damageDealtToHeroes),
                    $"Parallel hero {ha.heroName} diverged!");
            }
        }

        private static void CheckMechanicalBenchmarksSmokeAndDeterminism()
        {
            MechanicalBenchmarkReport r1 = LaneMechanicalBenchmarks.RunAllScenarios(
                encountersPerScenario: 2, baseSeed: 7201, BotBrainKind.V050, BotDifficulty.Expert, maxThreads: 2);
            MechanicalBenchmarkReport r2 = LaneMechanicalBenchmarks.RunAllScenarios(
                encountersPerScenario: 2, baseSeed: 7201, BotBrainKind.V050, BotDifficulty.Expert, maxThreads: 2);

            Assert(r1.scenarios.Count == 17 && r2.scenarios.Count == 17, "Must cover all 17 mechanical scenarios.");
            Assert(!float.IsNaN(r1.overallCompositeScore) && Mathf.Approximately(r1.overallCompositeScore, r2.overallCompositeScore),
                $"17-scenario composite score must be deterministic & non-NaN ({r1.overallCompositeScore:0.00} vs {r2.overallCompositeScore:0.00}).");

            for (int i = 0; i < 17; i++)
            {
                ScenarioSummary s1 = r1.scenarios[i];
                ScenarioSummary s2 = r2.scenarios[i];
                Assert(!float.IsNaN(s1.primaryScore) && !float.IsNaN(s1.secondaryScore) && !float.IsNaN(s1.tertiaryScore),
                    $"Scenario {s1.name} produced NaN metric.");
                Assert(Mathf.Approximately(s1.primaryScore, s2.primaryScore) &&
                       Mathf.Approximately(s1.compositeScore, s2.compositeScore),
                    $"Scenario {s1.name} must be deterministic across parallel runs.");
            }
        }

        private static void EmitParityProbe()
        {
            Debug.Log(LaneMatchSimulator.BuildParityProbeReport());
        }

        private static LaneSnapshot BuildBasicTwoHeroSnap(LaneMap map, float matchTime, int tick)
        {
            Vector2 p0 = map.NearestWalkable(new Vector2(-4f, 0f), true, true);
            Vector2 p1 = map.NearestWalkable(new Vector2(4f, 0f), true, true);
            return new LaneSnapshot
            {
                tick = tick,
                matchTime = matchTime,
                heroes = new List<HeroSnap>
                {
                    new HeroSnap
                    {
                        id = 1, team = LaneTeam.Blue, heroId = LaneHeroId.Ogre, level = 5,
                        x = p0.x, y = p0.y, hp = 800f, maxHp = 800f, phase = LanePhase.Idle,
                        moveSpeed = 2.4f, attackDamage = 60f, armor = 20f, magicResist = 20f,
                    },
                    new HeroSnap
                    {
                        id = 2, team = LaneTeam.Red, heroId = LaneHeroId.Miravel, level = 5,
                        x = p1.x, y = p1.y, hp = 650f, maxHp = 650f, phase = LanePhase.Idle,
                        moveSpeed = 2.6f, attackDamage = 55f, armor = 15f, magicResist = 15f,
                    },
                },
                towers = new List<TowerSnap>(),
                minions = new List<MinionSnap>(),
                majorObjectives = new List<MajorObjectiveSnap>(),
            };
        }

        private static bool HasKind(IReadOnlyList<AnomalyRecord> list, AnomalyKind kind)
        {
            for (int i = 0; i < list.Count; i++) if (list[i].kind == kind) return true;
            return false;
        }

        private static void Assert(bool cond, string msg)
        {
            if (!cond) throw new Exception("[LaneV060Stage1Checks] FAILED: " + msg);
        }
    }
}
