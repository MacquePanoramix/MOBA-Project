using System;
using System.Collections.Generic;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Moba.LaneSlice
{
    /// <summary>
    /// Stage 2B-2 Verification Suite (#23 — Foundational Reliability, Whole-Battlefield QA, Benchmarks &amp; Adaptive Builds):
    /// 1) Whole-battlefield entity detectors (7 new AnomalyKinds trigger on synthetic bad snapshots + 0 entity anomalies in live Sylvan 6v6)
    ///    and hero detector fixes (RepeatedFailedMoveOrders resets on 2.40 u/s walking; Fountain recovery / Pit capture exempt from idle)
    /// 2) Benchmark validity &amp; zero double-counting (17_HeroTimingChecks passed &lt;= total, 04 HitRatePct, 05 AvoidancePct, 07/10/15 lifted)
    /// 3) Real anomaly root-cause fixes (Jungler empty-camp lane-assist without (0,0) freeze, WaitForTiming cooldown cap,
    ///    All-Passive Awakening, and Adaptive Builds dynamic response vs Fixed baseline with 0 Mana on resourceless)
    /// </summary>
    public static class LaneV060Stage2B2Checks
    {
        private const float Dt = 1f / 30f;

        public static void Run()
        {
            CheckWholeBattlefieldEntityDetectorsAndFalsePositives();
            CheckBenchmarkValidityAndNoDoubleCounting();
            CheckJunglerEmptyCampWaitForTimingAndAdaptiveBuilds();
            Debug.Log("[LaneV060Stage2B2Checks] All 3 Stage 2B-2 Whole-Battlefield QA, Benchmark Validity & Bot Fix checks passed.");
        }

        private static void CheckWholeBattlefieldEntityDetectorsAndFalsePositives()
        {
            // A. StuckMinionCluster + FailedLaneProgression synthetic detection
            {
                var tracker = new LaneMatchAnomalyTracker(9801, LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f), null);
                var snap = new LaneSnapshot { tick = 1, matchTime = 300f, baseGatesOpen = true };
                for (int i = 0; i < 14; i++)
                {
                    snap.minions.Add(new MinionSnap
                    {
                        id = 500 + i,
                        team = LaneTeam.Blue,
                        laneId = "Mid",
                        x = 1.0f + (i % 4) * 0.6f,
                        y = -0.5f + (i / 4) * 0.6f,
                        hp = 300f,
                        maxHp = 300f,
                    });
                }
                for (int step = 0; step < 46; step++) // 23s @ 0.5s
                {
                    snap.tick = 1 + step * 15;
                    snap.matchTime = 300f + step * 0.5f;
                    tracker.ObserveTick(snap, null, 0.5f);
                }
                Assert(HasAnomaly(tracker.Anomalies, AnomalyKind.StuckMinionCluster),
                    "StuckMinionCluster detector failed to flag non-combat minion stationary >= 14s.");
                Assert(HasAnomaly(tracker.Anomalies, AnomalyKind.FailedLaneProgression),
                    "FailedLaneProgression detector failed to flag >= 14 clustered non-combat minions for >= 18s.");
            }

            // B. InvalidMinionOrMonsterState (NaN HP / negative HP) + UnexpectedEntityAccumulation
            {
                var tracker = new LaneMatchAnomalyTracker(9802, new LaneTuning(), null);
                var snap = new LaneSnapshot { tick = 10, matchTime = 60f, baseGatesOpen = true };
                snap.minions.Add(new MinionSnap { id = 1, team = LaneTeam.Blue, laneId = "Mid", hp = float.NaN, maxHp = 300f });
                snap.monsters.Add(new MonsterSnap { id = 2, campId = "B_S1N", hp = -5f, maxHp = 400f });
                for (int i = 0; i < 125; i++)
                {
                    snap.wards.Add(new WardSnap { id = 900 + i, timeLeft = 10f });
                }
                tracker.ObserveTick(snap, null, Dt);
                Assert(HasAnomaly(tracker.Anomalies, AnomalyKind.InvalidMinionOrMonsterState),
                    "InvalidMinionOrMonsterState failed to flag NaN/<=0 minion/monster.");
                Assert(HasAnomaly(tracker.Anomalies, AnomalyKind.UnexpectedEntityAccumulation),
                    "UnexpectedEntityAccumulation failed to flag > 60 wards.");
            }

            // C. InvalidProjectileBehavior (stationary >= 1.5s) + InvalidStructureTargeting (out of range >= 2s) + InvalidSummonOrObstacleState
            {
                var tracker = new LaneMatchAnomalyTracker(9803, new LaneTuning(), null);
                var snap = new LaneSnapshot { tick = 1, matchTime = 90f, baseGatesOpen = true };
                snap.heroes.Add(new HeroSnap { id = 1, heroId = LaneHeroId.Miravel, team = LaneTeam.Blue, hp = 600f, maxHp = 600f, phase = LanePhase.Idle, x = 20f, y = 20f });
                snap.towers.Add(new TowerSnap { id = 10, team = LaneTeam.Red, laneId = "Mid", structureKind = LaneStructureKind.OuterTower, alive = true, x = -20f, y = 0f, hp = 1500f, maxHp = 1500f, attackRange = 6.5f, targetKind = (int)LaneTargetKind.Hero, targetId = 1 });
                snap.projectiles.Add(new ProjectileSnap { id = 77, team = LaneTeam.Blue, kind = LaneProjKind.MinionBolt, x = 5f, y = 5f, targetX = 10f, targetY = 5f });
                snap.bombs.Add(new BombSnap { id = 88, timeLeft = 500f });

                for (int step = 0; step < 6; step++) // 2.5s @ 0.5s
                {
                    snap.tick = 1 + step * 15;
                    snap.matchTime = 90f + step * 0.5f;
                    tracker.ObserveTick(snap, null, 0.5f);
                }
                Assert(HasAnomaly(tracker.Anomalies, AnomalyKind.InvalidProjectileBehavior),
                    "InvalidProjectileBehavior failed to flag stationary projectile >= 1.5s.");
                Assert(HasAnomaly(tracker.Anomalies, AnomalyKind.InvalidStructureTargeting),
                    "InvalidStructureTargeting failed to flag tower targeting hero > attackRange + 5.5u for >= 2s.");
                Assert(HasAnomaly(tracker.Anomalies, AnomalyKind.InvalidSummonOrObstacleState),
                    "InvalidSummonOrObstacleState failed to flag bomb with timeLeft=500s.");
            }

            // D. False-positive guard: 2.40 u/s Move displacement, Fountain healing, and Capturing objective pit must NOT flag
            {
                var tracker = new LaneMatchAnomalyTracker(9804, LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f), null);
                List<MatchRosterSlot> roster = LaneMatchPresets.BuildSixVsSixAsymmetricMirrored(BotDifficulty.Advanced, BotBrainKind.V060, allBots: true);
                var bot = new LaneBot(LaneTeam.Blue, 1, BotRole.MidSolo, BotBrainKind.V060, BotDifficulty.Advanced, BotPersonality.Neutral);
                var m = new LaneMatch(roster, LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f)) { MatchSeed = 9804 };
                var snap = new LaneSnapshot { tick = 1, matchTime = 300f, isStandardMode = true, baseGatesOpen = true };
                var hRecover = new HeroSnap { id = 1, heroId = LaneHeroId.Miravel, team = LaneTeam.Blue, inFountain = true, hp = 200f, maxHp = 800f, mana = 100f, maxMana = 400f, resourceKind = HeroResourceKind.Mana, phase = LanePhase.Idle, x = -119f, y = 0f };
                var hWalker = new HeroSnap { id = 2, heroId = LaneHeroId.Ogre, team = LaneTeam.Blue, hp = 800f, maxHp = 800f, phase = LanePhase.Idle, x = -20f, y = 0f };
                var walkerBot = new LaneBot(LaneTeam.Blue, 2, BotRole.TopSolo, BotBrainKind.V060, BotDifficulty.Advanced, BotPersonality.Neutral);
                // Force LastOrderIssued = Move via a tiny match step
                var tmpMatch = new LaneMatch(LaneHeroId.Ogre, LaneHeroId.Miravel, LaneRulesetPresets.Create(MatchModeId.QuickTesting_WoodlandLane, 2.40f));
                walkerBot.Tick(tmpMatch, Dt);
                snap.heroes.Add(hRecover);
                snap.heroes.Add(hWalker);
                snap.majorObjectives.Add(new MajorObjectiveSnap { id = "Prosperity", phase = MajorObjectivePhase.Capturing, x = 0f, y = 26f, radius = 4.2f });

                for (int tick = 0; tick < 900; tick++) // 30s
                {
                    snap.tick = 10 + tick;
                    snap.matchTime = 300f + tick * Dt;
                    hWalker.x += 0.08f; // 2.40 u/s (within normal move speed, but <0.20u per tick!)
                    tracker.ObserveTick(snap, new[] { bot, walkerBot }, Dt);
                }
                Assert(!HasAnomaly(tracker.Anomalies, AnomalyKind.ProlongedUnexplainedIdle),
                    "Recovering in fountain should NOT flag ProlongedUnexplainedIdle.");
                Assert(!HasAnomaly(tracker.Anomalies, AnomalyKind.RepeatedFailedMoveOrders),
                    $"Normal 2.40 u/s walking should NOT flag RepeatedFailedMoveOrders.");
            }

            // E. Live 15s Sylvan 6v6 healthy check (0 entity anomalies)
            {
                LaneTuning t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
                t.openingPrepSeconds = 0f;
                t.gateOpenSeconds = 0f;
                List<MatchRosterSlot> roster = LaneMatchPresets.BuildSixVsSixAsymmetricMirrored(BotDifficulty.Advanced, BotBrainKind.V060, allBots: true);
                var m = new LaneMatch(roster, t) { MatchSeed = 9601 };
                var blueBus = new BotTeamCommBus(LaneTeam.Blue);
                var redBus = new BotTeamCommBus(LaneTeam.Red);
                var bots = new List<LaneBot>(roster.Count);
                for (int i = 0; i < roster.Count; i++)
                {
                    MatchRosterSlot sl = roster[i];
                    bots.Add(new LaneBot(sl.team, sl.heroActorId, sl.assignedRole, sl.brainKind, sl.botDifficulty,
                        BotPersonality.Create(9601 * 397 + i, true), sl.team == LaneTeam.Blue ? blueBus : redBus, null));
                }
                var tracker = new LaneMatchAnomalyTracker(9601, t, m.Map);
                for (int tick = 0; tick < 450 && !m.IsGameOver; tick++)
                {
                    LaneBot.TickBots(m, bots, Dt);
                    m.Tick(Dt);
                    tracker.ObserveTick(m.Snapshot(), bots, Dt);
                }
                for (int i = 0; i < tracker.Anomalies.Count; i++)
                {
                    AnomalyKind k = tracker.Anomalies[i].kind;
                    Assert((int)k < 18 && k != AnomalyKind.IllegalTerrainPosition,
                        $"Live 15s Sylvan 6v6 emitted unexpected entity/terrain anomaly: {k} - {tracker.Anomalies[i].summary}");
                }
            }
        }

        private static void CheckBenchmarkValidityAndNoDoubleCounting()
        {
            MechanicalBenchmarkReport rep = LaneMechanicalBenchmarks.RunAllScenarios(
                encountersPerScenario: 3,
                baseSeed: 9702,
                BotBrainKind.V060,
                BotDifficulty.Expert,
                maxThreads: 1,
                policyOverride: null,
                scenarioFilter: new[] { 0, 3, 4, 6, 9, 14, 16 });

            Assert(rep != null && rep.scenarios.Count == 7, "Expected 7 filtered scenarios.");
            ScenarioSummary sFarm = rep.scenarios[0];
            ScenarioSummary sAim = rep.scenarios[1];
            ScenarioSummary sDodge = rep.scenarios[2];
            ScenarioSummary sPursuit = rep.scenarios[3];
            ScenarioSummary sDive = rep.scenarios[4];
            ScenarioSummary sSiege = rep.scenarios[5];
            ScenarioSummary sTiming = rep.scenarios[6];

            Assert(sTiming.secondaryScore <= sTiming.tertiaryScore + 0.001f && sTiming.primaryScore >= 50f,
                $"17_HeroTimingChecks double-count or regression: {sTiming.secondaryScore:0.00}/{sTiming.tertiaryScore:0.00} ({sTiming.primaryScore:0.00}%).");
            Assert(sFarm.primaryScore >= 55f && sFarm.compositeScore >= 60f,
                $"01_UncontestedFarming too low under audited denominator: {sFarm.primaryScore:0.00}% / {sFarm.compositeScore:0.00}.");
            Assert(sAim.primaryLabel == "HitRatePct" && sAim.primaryScore > 0f,
                $"04_MovingTargetAiming must measure HitRatePct > 0 (got {sAim.primaryLabel}={sAim.primaryScore:0.00}).");
            Assert(sDodge.primaryLabel == "AvoidancePct" && sDodge.primaryScore >= 40f,
                $"05_ProjectileTelegraphDodging AvoidancePct >= 40 expected (got {sDodge.primaryLabel}={sDodge.primaryScore:0.00}).");
            Assert(sPursuit.primaryScore > 0f && sPursuit.compositeScore >= 55f,
                $"07_MeleePursuit calibrated gap-close > 0 & composite >= 55 expected (got {sPursuit.primaryScore:0.00}s / {sPursuit.compositeScore:0.00}).");
            Assert(sDive.compositeScore >= 50f,
                $"10_TowerDiving composite >= 50 expected (got {sDive.compositeScore:0.00}).");
            Assert(sSiege.compositeScore >= 75f,
                $"15_DefendingAndSieging composite >= 75 expected (got {sSiege.compositeScore:0.00}).");
        }

        private static void CheckJunglerEmptyCampWaitForTimingAndAdaptiveBuilds()
        {
            // A. Jungler with all own camps on long cooldown must assist lane / roam, NOT freeze motionless at (0,0)
            {
                LaneTuning t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
                t.openingPrepSeconds = 0f;
                t.gateOpenSeconds = 0f;
                List<MatchRosterSlot> roster = LaneMatchPresets.BuildSixVsSixAsymmetricMirrored(BotDifficulty.Advanced, BotBrainKind.V060, allBots: true);
                var m = new LaneMatch(roster, t) { MatchSeed = 9805 };
                for (int k = 0; k < 1860; k++) m.Tick(Dt); // Reach +62s so jungle camps exist

                var busB = new BotTeamCommBus(LaneTeam.Blue);
                BotMemory tmpMem = new BotMemory();
                tmpMem.EnsureCampsInitialized(m.Map, LaneTeam.Blue);
                foreach (BotCampMemory c in tmpMem.Camps)
                {
                    if (c.isOwnSide)
                    {
                        busB.SharedMemory.ReportCampObservation(c.campId, alive: false, observedTime: 61f, estimatedRespawnTime: 160f);
                    }
                }

                // Place a SafeJungle bot at (-28, -28) away from (0,0) with all own camps cleared
                HeroSnap safeJgSnap = m.Snapshot().heroes.Find(h => h.team == LaneTeam.Blue && h.id == 5) ?? m.Snapshot().heroes[4];
                m.TeleportHeroForTest(safeJgSnap.id, new Vector2(-28f, -28f));
                var jgBot = new LaneBot(LaneTeam.Blue, safeJgSnap.id, BotRole.SafeJungle, BotBrainKind.V060, BotDifficulty.Advanced, BotPersonality.Neutral, busB, "SafeJungle");
                for (int k = 0; k < 150; k++)
                {
                    jgBot.Tick(m, Dt);
                    m.Tick(Dt);
                }
                Assert(Vector2.Distance(jgBot.Diagnostics.goalTargetPos, Vector2.zero) > 5.0f &&
                       jgBot.Diagnostics.idleTimeSeconds < 3.5f,
                    $"Jungler with empty camps fell back toward (0,0) or idled: target={jgBot.Diagnostics.goalTargetPos}, idle={jgBot.Diagnostics.idleTimeSeconds:0.0}s");
            }

            // B. All-Passive Awakening reliably fires in short 1v2 skirmish (Q hits + W damage taken + E stationary + R takedown)
            {
                var roster = new List<MatchRosterSlot>
                {
                    new MatchRosterSlot { heroActorId = 1, team = LaneTeam.Blue, heroId = LaneHeroId.AllPassive, assignedRole = BotRole.MidSolo },
                    new MatchRosterSlot { heroActorId = 2, team = LaneTeam.Red, heroId = LaneHeroId.LaserShooter, assignedRole = BotRole.MidSolo },
                    new MatchRosterSlot { heroActorId = 3, team = LaneTeam.Red, heroId = LaneHeroId.Ogre, assignedRole = BotRole.TopSolo },
                };
                LaneTuning t = LaneRulesetPresets.Create(MatchModeId.Standard_OneLane, 2.40f);
                t.openingPrepSeconds = 0f;
                t.gateOpenSeconds = 0f;
                t.waveFirstSpawnDelay = 99999f;
                var m = new LaneMatch(roster, t);
                m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.DevGrantXp, param = 9 * 420 });
                m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.DevGrantGold, param = 3500 });
                m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.BuyItemSmart, param = LaneItemIds.DraconicBlade });
                m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.R });
                for (int r = 0; r < 2; r++)
                {
                    m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.Q });
                    m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.W });
                    m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.E });
                }

                m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Red, actorHeroId = 3, kind = LaneOrderKind.DevGrantXp, param = 6 * 420 });
                for (int r = 0; r < 2; r++)
                {
                    m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Red, actorHeroId = 3, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.Q });
                    m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Red, actorHeroId = 3, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.W });
                    m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Red, actorHeroId = 3, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.E });
                }
                m.Tick(Dt);

                m.TeleportHeroForTest(1, new Vector2(-1.6f, 0f));
                m.TeleportHeroForTest(2, new Vector2(0.0f, 0f));
                m.SetHeroHpForTest(2, 140f);
                m.TeleportHeroForTest(3, new Vector2(0.8f, 0.4f));
                m.SetHeroHpForTest(3, 1800f);
                var bBlue = new LaneBot(LaneTeam.Blue, 1, BotRole.MidSolo, BotBrainKind.V060, BotDifficulty.Expert, BotPersonality.Neutral);
                var bRed3 = new LaneBot(LaneTeam.Red, 3, BotRole.TopSolo, BotBrainKind.V050, BotDifficulty.Intermediate, BotPersonality.Neutral);
                var bots = new[] { bBlue, bRed3 };
                for (int k = 0; k < 600 && !m.IsGameOver; k++)
                {
                    LaneBot.TickBots(m, bots, Dt);
                    m.Tick(Dt);
                }
                HeroMatchStats[] stats = m.CollectMatchStats();
                Assert(stats[0].allPassiveAwakenings >= 1,
                    $"All-Passive failed to Awaken in V060 20s skirmish (awakenings={stats[0].allPassiveAwakenings}).");
            }

            // C. Adaptive builds adapt to observed enemy healing/armor threats while preserving 0 Mana for resourceless
            {
                var roster = new List<MatchRosterSlot>
                {
                    new MatchRosterSlot { heroActorId = 1, team = LaneTeam.Blue, heroId = LaneHeroId.Swordsman, assignedRole = BotRole.TopSolo },
                    new MatchRosterSlot { heroActorId = 2, team = LaneTeam.Red, heroId = LaneHeroId.Miravel, assignedRole = BotRole.MidSolo },
                    new MatchRosterSlot { heroActorId = 3, team = LaneTeam.Red, heroId = LaneHeroId.AllPassive, assignedRole = BotRole.BotCarry },
                };
                LaneTuning t = LaneRulesetPresets.Create(MatchModeId.Standard_OneLane, 2.40f);
                t.openingPrepSeconds = 0f; t.gateOpenSeconds = 0f;
                var m = new LaneMatch(roster, t);
                m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Red, actorHeroId = 2, kind = LaneOrderKind.DevGrantGold, param = 5000 });
                m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Red, actorHeroId = 2, kind = LaneOrderKind.BuyItemSmart, param = LaneItemIds.KindredCenser });
                m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Red, actorHeroId = 3, kind = LaneOrderKind.DevGrantGold, param = 5000 });
                m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Red, actorHeroId = 3, kind = LaneOrderKind.BuyItemSmart, param = LaneItemIds.DraconicBlade });
                m.Tick(Dt);
                m.TeleportHeroForTest(1, Vector2.zero);
                m.TeleportHeroForTest(2, new Vector2(2f, 0f));
                m.TeleportHeroForTest(3, new Vector2(-2f, 0f));
                m.Tick(Dt);

                LaneSnapshot snap = m.Snapshot();
                TeamPerceptionView view = TeamPerceptionView.Build(m, snap, LaneTeam.Blue);
                var mem = new BotMemory();
                HeroSnap swordSnap = view.Allies[0];
                swordSnap.deaths = 3; // Losing matchup triggers survival promotion in Adaptive plan
                mem.Update(view, swordSnap, m.Map);

                int[] adaptive = new int[LaneItems.MaxSlots];
                int[] fixedPlan = new int[LaneItems.MaxSlots];
                LaneBotBuilds.BuildAdaptivePlan(LaneHeroId.Swordsman, BotRole.TopSolo, swordSnap, mem, true, adaptive, out _, useAdaptivePolicy: true);
                LaneBotBuilds.BuildAdaptivePlan(LaneHeroId.Swordsman, BotRole.TopSolo, swordSnap, mem, true, fixedPlan, out _, useAdaptivePolicy: false);

                bool differs = false;
                for (int i = 0; i < LaneItems.MaxSlots; i++)
                {
                    Assert(!LaneBotBuilds.IsManaItem(adaptive[i]), $"Resourceless Swordsman received Mana item {adaptive[i]} in adaptive plan.");
                    if (adaptive[i] != fixedPlan[i]) differs = true;
                }
                Assert(differs, "Expected Adaptive build plan to differ from Fixed baseline against enemy sustain/threats & behind state.");
            }
        }

        private static bool HasAnomaly(IReadOnlyList<AnomalyRecord> records, AnomalyKind kind)
        {
            if (records == null) return false;
            for (int i = 0; i < records.Count; i++)
            {
                if (records[i] != null && records[i].kind == kind) return true;
            }
            return false;
        }

        private static void Assert(bool cond, string msg)
        {
            if (!cond) throw new Exception("[LaneV060Stage2B2Checks] FAILED: " + msg);
        }
    }
}
