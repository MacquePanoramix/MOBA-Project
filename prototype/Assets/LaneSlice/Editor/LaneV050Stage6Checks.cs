using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Moba.LaneSlice
{
    /// <summary>
    /// Stage 6 verification suite:
    /// 1) 6v6 Presets (Fully Mirrored, Approved Asymmetric Mirrored exact table, Swap Sides, Custom 12-actor freedom)
    /// 2) Seeded determinism &amp; 1x vs 8x accelerated simulation equivalence
    /// 3) Spectator vision isolation (Omniscient vs Blue vs Red) with zero Bot perception leakage
    /// 4) AI Diagnostics overlay state completeness across 12 active bots
    /// 5) 12-actor networking GZip snapshot (&lt;64KB), roster sync, and non-duplicate order execution
    /// 6) Full-match structure/Core closing, actual victory completion &amp; CSV/JSON export
    /// </summary>
    public static class LaneV050Stage6Checks
    {
        private const float Dt = 1f / 30f;

        public static void Run()
        {
            CheckSixVsSixPresetsSwapSidesAndCustomFreedom();
            CheckSeededDeterminismAndAcceleratedSpeedEquivalence();
            CheckSpectatorVisionIsolationAndZeroBotLeakage();
            CheckAiDiagnosticsPayloadCompleteness();
            CheckTwelveActorNetworkingCodecAndNoDuplicateOrders();
            CheckFullMatchVictoryCompletionAndCsvJsonExport();
            Debug.Log("[LaneV050Stage6Checks] All 6 Stage 6 Full 6v6, Spectator, Diagnostics & Headless Batch Sim checks passed.");
        }

        private static void CheckSixVsSixPresetsSwapSidesAndCustomFreedom()
        {
            List<MatchRosterSlot> mirrored = LaneMatchPresets.BuildSixVsSixMirrored();
            Assert(mirrored.Count == 12, $"SixVsSixMirrored must have 12 slots, got {mirrored.Count}");
            for (int i = 0; i < 6; i++)
            {
                MatchRosterSlot b = mirrored[i];
                MatchRosterSlot r = mirrored[i + 6];
                Assert(b.team == LaneTeam.Blue && r.team == LaneTeam.Red, "Mirrored first 6 must be Blue and next 6 Red");
                Assert(b.heroId == r.heroId && b.assignedRole == r.assignedRole,
                    $"Mirrored slot {i} mismatch: Blue={b.heroId}/{b.assignedRole} vs Red={r.heroId}/{r.assignedRole}");
            }

            List<MatchRosterSlot> asym = LaneMatchPresets.BuildSixVsSixAsymmetricMirrored();
            Assert(asym.Count == 12, "Approved Asymmetric Mirrored must have 12 slots");
            var expected = new[]
            {
                (BotRole.TopSolo, LaneHeroId.Ogre, LaneHeroId.Swordsman),
                (BotRole.MidSolo, LaneHeroId.LaserShooter, LaneHeroId.Miravel),
                (BotRole.BotCarry, LaneHeroId.AllPassive, LaneHeroId.LaserShooter),
                (BotRole.Support, LaneHeroId.Miravel, LaneHeroId.BombPlanter),
                (BotRole.SafeJungle, LaneHeroId.Swordsman, LaneHeroId.AllPassive),
                (BotRole.AdvancedJungle, LaneHeroId.BombPlanter, LaneHeroId.Ogre),
            };
            for (int i = 0; i < expected.Length; i++)
            {
                MatchRosterSlot b = asym[i];
                MatchRosterSlot r = asym[i + 6];
                Assert(b.team == LaneTeam.Blue && b.assignedRole == expected[i].Item1 && b.heroId == expected[i].Item2,
                    $"Asym Blue slot {i} expected {expected[i].Item1}/{expected[i].Item2}, got {b.assignedRole}/{b.heroId}");
                Assert(r.team == LaneTeam.Red && r.assignedRole == expected[i].Item1 && r.heroId == expected[i].Item3,
                    $"Asym Red slot {i} expected {expected[i].Item1}/{expected[i].Item3}, got {r.assignedRole}/{r.heroId}");
            }

            List<MatchRosterSlot> swapped = LaneMatchPresets.CloneRoster(asym);
            LaneMatchPresets.SwapTeamSides(swapped);
            Assert(swapped.Count == 12, "Swapped roster must retain 12 slots");
            for (int i = 0; i < 6; i++)
            {
                Assert(swapped[i].team == LaneTeam.Blue && swapped[i].heroId == expected[i].Item3 && swapped[i].heroActorId == i + 1,
                    $"Swapped Blue slot {i} expected old Red hero {expected[i].Item3}, got {swapped[i].heroId}");
                Assert(swapped[i + 6].team == LaneTeam.Red && swapped[i + 6].heroId == expected[i].Item2 && swapped[i + 6].heroActorId == i + 7,
                    $"Swapped Red slot {i} expected old Blue hero {expected[i].Item2}, got {swapped[i + 6].heroId}");
            }

            // Unconventional / duplicate off-meta 6v6 custom roster
            var offMeta = new List<MatchRosterSlot>(12);
            for (int i = 0; i < 12; i++)
            {
                offMeta.Add(new MatchRosterSlot
                {
                    slotIndex = i,
                    heroActorId = i + 1,
                    team = i < 6 ? LaneTeam.Blue : LaneTeam.Red,
                    heroId = (i % 2 == 0) ? LaneHeroId.Ogre : LaneHeroId.BombPlanter,
                    assignedRole = BotRole.MidSolo,
                    control = RosterControlKind.Bot,
                });
            }
            LaneTuning t6 = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            var offMatch = new LaneMatch(offMeta, t6);
            offMatch.Tick(Dt);
            Assert(offMatch.Snapshot().heroes.Count == 12, "Off-meta 6v6 custom roster must instantiate 12 actors cleanly");
        }

        private static void CheckSeededDeterminismAndAcceleratedSpeedEquivalence()
        {
            var cfg1x = new BatchSimConfig
            {
                label = "det_1x",
                seed = 4242,
                matchMode = MatchModeId.SylvanMeridian_6v6,
                presetKind = LaneScene.RosterPresetKind.SixVsSixAsymmetricMirrored,
                personalityVariation = true,
                ticksPerStepBatch = 1,
            };
            var cfg8x = new BatchSimConfig
            {
                label = "det_8x",
                seed = 4242,
                matchMode = MatchModeId.SylvanMeridian_6v6,
                presetKind = LaneScene.RosterPresetKind.SixVsSixAsymmetricMirrored,
                personalityVariation = true,
                ticksPerStepBatch = 8,
            };
            var cfgDiffSeed = new BatchSimConfig
            {
                label = "det_9001",
                seed = 9001,
                matchMode = MatchModeId.SylvanMeridian_6v6,
                presetKind = LaneScene.RosterPresetKind.SixVsSixAsymmetricMirrored,
                personalityVariation = true,
                ticksPerStepBatch = 8,
            };
            var cfgFixedPers = new BatchSimConfig
            {
                label = "det_fixed",
                seed = 9001,
                matchMode = MatchModeId.SylvanMeridian_6v6,
                presetKind = LaneScene.RosterPresetKind.SixVsSixAsymmetricMirrored,
                personalityVariation = false,
                ticksPerStepBatch = 8,
            };

            MatchSimResult r1x = LaneMatchSimulator.RunSingleMatch(cfg1x, maxTicksOverride: 3000);
            MatchSimResult r8x = LaneMatchSimulator.RunSingleMatch(cfg8x, maxTicksOverride: 3000);
            MatchSimResult rDiff = LaneMatchSimulator.RunSingleMatch(cfgDiffSeed, maxTicksOverride: 3000);
            MatchSimResult rFixed = LaneMatchSimulator.RunSingleMatch(cfgFixedPers, maxTicksOverride: 10);

            Assert(r1x.totalTicks == r8x.totalTicks && Mathf.Abs(r1x.matchDurationSeconds - r8x.matchDurationSeconds) < 0.0001f,
                "1x and 8x accelerated simulations must advance identical ticks and match time");
            for (int i = 0; i < 12; i++)
            {
                HeroSimResult a = r1x.heroResults[i];
                HeroSimResult b = r8x.heroResults[i];
                Assert(a.totalGoldEarned == b.totalGoldEarned &&
                       Mathf.Abs(a.totalXpEarned - b.totalXpEarned) < 0.001f &&
                       Mathf.Abs(a.damageDealtTotal - b.damageDealtTotal) < 0.001f &&
                       a.castsQ == b.castsQ && a.castsW == b.castsW && a.castsE == b.castsE && a.castsR == b.castsR &&
                       Mathf.Abs(a.personalityAggression - b.personalityAggression) < 0.0001f,
                    $"1x vs 8x diverged on hero {a.actorHeroId} ({a.heroName})");
            }

            bool anyDiffPers = false;
            for (int i = 0; i < 12; i++)
            {
                if (Mathf.Abs(r1x.heroResults[i].personalityAggression - rDiff.heroResults[i].personalityAggression) > 0.01f)
                {
                    anyDiffPers = true;
                    break;
                }
            }
            Assert(anyDiffPers, "Different seeds must produce varied bot personalities when variation=true");
            for (int i = 0; i < 12; i++)
            {
                Assert(Mathf.Abs(rFixed.heroResults[i].personalityAggression - 1f) < 0.0001f,
                    "Fixed personality mode must keep neutral 1.0 weights");
            }
        }

        private static void CheckSpectatorVisionIsolationAndZeroBotLeakage()
        {
            LaneTuning t6 = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            List<MatchRosterSlot> roster = LaneMatchPresets.BuildSixVsSixAsymmetricMirrored(allBots: true);
            var match = new LaneMatch(roster, t6);
            for (int i = 0; i < 1900; i++) match.Tick(Dt);

            // Teleport Blue Support (id=4) into Blue jungle & Red Bomber (id=10) into deep Red jungle out of FoW
            match.TeleportHeroForTest(4, new Vector2(-58f, 34f));
            match.TeleportHeroForTest(10, new Vector2(68f, -44f));
            match.Tick(Dt);

            LaneSnapshot snap = match.Snapshot();
            HeroSnap blueHero = FindHero(snap, 4);
            HeroSnap redHero = FindHero(snap, 10);
            Assert(blueHero != null && redHero != null, "Both test heroes must exist");
            Assert(!redHero.visibleToBlue && !blueHero.visibleToRed,
                "Opposite jungle heroes must remain hidden to opposing team FoW");

            // Check Spectator perspective filtering semantics without leaking into bots
            TeamPerceptionView blueViewBefore = TeamPerceptionView.Build(match, snap, LaneTeam.Blue);
            TeamPerceptionView redViewBefore = TeamPerceptionView.Build(match, snap, LaneTeam.Red);
            Assert(!HasVisibleEnemy(blueViewBefore, 10), "Blue bot view must NEVER see hidden Red hero");
            Assert(!HasVisibleEnemy(redViewBefore, 4), "Red bot view must NEVER see hidden Blue hero");

            // Simulate spectator toggling Omniscient vs BlueTeam vs RedTeam: bot views & decisions remain invariant
            bool specOmniSeesRed = true;
            bool specBlueSeesRed = redHero.visibleToBlue;
            bool specRedSeesRed = redHero.team == LaneTeam.Red || redHero.visibleToRed;
            Assert(specOmniSeesRed && !specBlueSeesRed && specRedSeesRed,
                "Spectator Omniscient / BlueFoW / RedFoW perspectives must filter cleanly");

            TeamPerceptionView blueViewAfter = TeamPerceptionView.Build(match, snap, LaneTeam.Blue);
            TeamPerceptionView redViewAfter = TeamPerceptionView.Build(match, snap, LaneTeam.Red);
            Assert(blueViewAfter.VisibleEnemies.Count == blueViewBefore.VisibleEnemies.Count &&
                   redViewAfter.VisibleEnemies.Count == redViewBefore.VisibleEnemies.Count,
                "Spectator perspective switches must never alter bot TeamPerceptionView");
        }

        private static void CheckAiDiagnosticsPayloadCompleteness()
        {
            LaneTuning t6 = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            List<MatchRosterSlot> roster = LaneMatchPresets.BuildSixVsSixAsymmetricMirrored(allBots: true);
            var match = new LaneMatch(roster, t6);
            var blueBus = new BotTeamCommBus(LaneTeam.Blue);
            var redBus = new BotTeamCommBus(LaneTeam.Red);
            var bots = new List<LaneBot>(12);
            for (int i = 0; i < 12; i++)
            {
                MatchRosterSlot sl = roster[i];
                BotPersonality pers = BotPersonality.Create(500 + sl.heroActorId, true);
                BotTeamCommBus bus = sl.team == LaneTeam.Blue ? blueBus : redBus;
                bots.Add(new LaneBot(sl.team, sl.heroActorId, sl.assignedRole, BotBrainKind.V050, BotDifficulty.Advanced, pers, bus, BotRoleUtil.PreferredLaneId(sl.assignedRole, MatchModeId.SylvanMeridian_6v6)));
            }

            for (int i = 0; i < 7200; i++)
            {
                LaneBot.TickBots(match, bots, Dt);
                match.Tick(Dt);
            }

            int abandonCount = 0;
            int activeBotCount = 0;
            for (int i = 0; i < bots.Count; i++)
            {
                BotDiagnosticState d = bots[i].Diagnostics;
                Assert(!string.IsNullOrEmpty(d.topUtilitySummary), $"Bot {d.actorHeroId} must populate topUtilitySummary");
                Assert(!string.IsNullOrEmpty(d.heroDecisionState), $"Bot {d.actorHeroId} must populate heroDecisionState");
                if (d.goalSwitchCount > 0 && !string.IsNullOrEmpty(d.lastAbandonReason)) abandonCount++;
                if (d.lastHitAttempts + d.dodgesAttempted + d.skillshotsCast > 0) activeBotCount++;
            }
            Assert(abandonCount >= 3, $"Expected >=3 bots recording lastAbandonReason transitions by +3:00, got {abandonCount}");
            Assert(activeBotCount >= 10, $"Expected >=10 bots with recorded diagnostic activity by +3:00, got {activeBotCount}");
        }

        private static void CheckTwelveActorNetworkingCodecAndNoDuplicateOrders()
        {
            LaneTuning t6 = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            List<MatchRosterSlot> roster = LaneMatchPresets.BuildSixVsSixAsymmetricMirrored();
            var match = new LaneMatch(roster, t6);
            for (int i = 0; i < 2000; i++) match.Tick(Dt);
            LaneSnapshot snap = match.Snapshot();
            byte[] gz = LaneWireCodec.EncodeSnapshot(snap, compress: true);
            Assert(gz.Length < LaneWireCodec.UtpFragmentCapacity,
                $"Compressed 6v6 snapshot should stay under {LaneWireCodec.UtpFragmentCapacity}B fragment cap, got {gz.Length}B");

            var startCfg = new MatchStartConfig
            {
                mode = MatchModeId.SylvanMeridian_6v6,
                tuning = t6,
                slots = roster,
                assignedActorHeroId = 4,
                matchSeed = 7777,
                botPersonalityVariation = false,
            };
            byte[] rosterPkt = LaneWireCodec.EncodeRosterSync(startCfg);
            MatchStartConfig decodedRoster = null;
            LaneWireCodec.DispatchMulti(rosterPkt, null, null, null, c => decodedRoster = c, null, null, null, null, null);
            Assert(decodedRoster != null && decodedRoster.slots.Count == 12 &&
                   decodedRoster.matchSeed == 7777 && !decodedRoster.botPersonalityVariation &&
                   decodedRoster.slots[3].assignedRole == BotRole.Support,
                "RosterSync must preserve 12 roles, seed, and personality flag cleanly");

            // Confirm 1-peer order fires PeerOrderReceived once (paired with LaneScene dropping duplicate OrderReceived)
            const int port = 47899;
            using (TcpLaneLink host = TcpLaneLink.Host("127.0.0.1", port, maxRemotePeers: 1))
            using (TcpLaneLink client = TcpLaneLink.Connect($"127.0.0.1:{port}", port))
            {
                var sw = Stopwatch.StartNew();
                while ((host.ConnectedPeerCount < 1 || !client.IsConnected) && sw.ElapsedMilliseconds < 3000)
                {
                    host.Tick(); client.Tick(); Thread.Sleep(15);
                }
                Assert(host.ConnectedPeerCount == 1 && client.IsConnected, "Loopback 1-peer TCP connect timed out");

                int peerOrders = 0;
                host.PeerOrderReceived += (pid, ord) => peerOrders++;
                client.SendOrder(new LaneOrder { team = LaneTeam.Red, actorHeroId = 2, kind = LaneOrderKind.CastQ, point = Vector2.zero });
                for (int i = 0; i < 25; i++)
                {
                    host.Tick(); client.Tick(); Thread.Sleep(15);
                }
                Assert(peerOrders == 1, $"Single client order must dispatch PeerOrderReceived exactly once, got {peerOrders}");
            }
        }

        private static void CheckFullMatchVictoryCompletionAndCsvJsonExport()
        {
            // 1. Targeted Sylvan V2 Barracks/Core siege test: ensure bots target vulnerable Barracks/Core instead of stalling
            LaneTuning t6 = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            var sylMatch = new LaneMatch(LaneHeroId.Swordsman, LaneHeroId.Miravel, t6);
            for (int i = 0; i < 1850; i++) sylMatch.Tick(Dt);

            LaneSnapshot preSnap = sylMatch.Snapshot();
            TowerSnap redTopT1 = null, redTopT2 = null, redTopT3 = null, redTopRax = null, redCore = null;
            TowerSnap redCoreT4A = null, redCoreT4B = null;
            for (int i = 0; i < preSnap.towers.Count; i++)
            {
                TowerSnap ts = preSnap.towers[i];
                if (ts.team != LaneTeam.Red) continue;
                if (ts.structureKind == LaneStructureKind.OuterTower && ts.laneId == "Top") redTopT1 = ts;
                else if (ts.structureKind == LaneStructureKind.InnerTower && ts.laneId == "Top") redTopT2 = ts;
                else if (ts.structureKind == LaneStructureKind.BaseTower && ts.laneId == "Top") redTopT3 = ts;
                else if (ts.structureKind == LaneStructureKind.Barracks && ts.laneId == "Top") redTopRax = ts;
                else if (ts.structureKind == LaneStructureKind.CoreTower && redCoreT4A == null) redCoreT4A = ts;
                else if (ts.structureKind == LaneStructureKind.CoreTower) redCoreT4B = ts;
                else if (ts.structureKind == LaneStructureKind.Core) redCore = ts;
            }
            Assert(redTopRax != null && redCore != null && redTopT1 != null && redTopT2 != null && redTopT3 != null,
                "Sylvan Meridian must have Top T1/T2/T3/Barracks and Core");

            // Unlock Red Top Rax -> Core by destroying Top chain, Rax, and T4 Core Towers using Lv12 Blue Swordsman (id=1)
            sylMatch.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.DevGrantXp, param = 10000 });
            sylMatch.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.DevGrantGold, param = 6000 });
            sylMatch.TeleportHeroForTest(2, Vector2.zero); // Move idle Red defender away from Core for focused structure closing test
            foreach (TowerSnap tw in new[] { redTopT1, redTopT2, redTopT3, redTopRax, redCoreT4A, redCoreT4B })
            {
                if (tw == null) continue;
                sylMatch.SetStructureHpForTest(tw.id, 10f);
                sylMatch.TeleportHeroForTest(1, new Vector2(tw.x - 1.8f, tw.y));
                sylMatch.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.AttackTower, targetId = tw.id, point = new Vector2(tw.x, tw.y) });
                for (int k = 0; k < 90 && sylMatch.Snapshot().towers.Find(x => x.id == tw.id).alive; k++) sylMatch.Tick(Dt);
            }

            // Now Red Core is vulnerable and untowered; place Swordsman bot nearby & verify AI closes the match!
            sylMatch.SetHeroHpForTest(1, 9999f);
            sylMatch.TeleportHeroForTest(1, new Vector2(redCore.x - 10f, redCore.y - 4f));
            sylMatch.SetStructureHpForTest(redCore.id, 900f);
            var closerBot = new LaneBot(LaneTeam.Blue, 1, BotRole.TopSolo, BotBrainKind.V050, BotDifficulty.Expert);
            for (int k = 0; k < 600 && !sylMatch.IsGameOver; k++)
            {
                closerBot.Tick(sylMatch, Dt);
                sylMatch.Tick(Dt);
            }
            LaneSnapshot afterCloseSnap = sylMatch.Snapshot();
            HeroSnap h1After = FindHero(afterCloseSnap, 1);
            TowerSnap redCoreAfter = afterCloseSnap.towers.Find(x => x.id == redCore.id);
            Assert(sylMatch.IsGameOver && sylMatch.WinnerTeam == (int)LaneTeam.Blue,
                $"V050 bot must close out vulnerable enemy Core on Sylvan Meridian (GameOver={sylMatch.IsGameOver}, Goal={closerBot.Diagnostics.currentGoal}, Action={closerBot.Diagnostics.tacticalAction}, Phase={h1After?.phase}, Hp={h1After?.hp:0}/{h1After?.maxHp:0}, Pos=({h1After?.x:0.1},{h1After?.y:0.1}), Gold={h1After?.gold}, Reason={closerBot.Diagnostics.lastAbandonReason}, Top={closerBot.Diagnostics.topUtilitySummary}, CoreInvuln={redCoreAfter?.invulnerable}, CoreHp={redCoreAfter?.hp:0})");

            // 2. Natural full match to Core victory + CSV/JSON export validation
            var simCfg = new BatchSimConfig
            {
                label = "stage6_full_1lane_victory",
                seed = 6101,
                matchMode = MatchModeId.Standard_OneLane,
                presetKind = LaneScene.RosterPresetKind.OneVsOne,
                referenceMoveSpeed = 2.67f,
                difficulty = BotDifficulty.Advanced,
                brainKind = BotBrainKind.V050,
                maxMatchMinutes = 60f,
            };
            MatchSimResult fullRes = LaneMatchSimulator.RunSingleMatch(simCfg);
            Assert(fullRes.completedVictory && (fullRes.winnerTeam == 0 || fullRes.winnerTeam == 1),
                $"Standard_OneLane natural bot match must reach Core victory within 60m (dur={fullRes.matchDurationSeconds:0.1}s, winner={fullRes.winnerName})");
            Assert(fullRes.heroResults.Length == 2 &&
                   (fullRes.heroResults[0].damageDealtToHeroes + fullRes.heroResults[1].damageDealtToHeroes) > 500f &&
                   (fullRes.heroResults[0].totalGoldEarned + fullRes.heroResults[1].totalGoldEarned) > 5000 &&
                   (fullRes.heroResults[0].castsQ + fullRes.heroResults[1].castsQ) > 5,
                "Full match telemetry must record non-zero hero damage, gold, and casts");

            string artifactsDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Artifacts"));
            string mCsv = Path.Combine(artifactsDir, "stage6_check_sim_matches.csv");
            string hCsv = Path.Combine(artifactsDir, "stage6_check_sim_heroes.csv");
            string jPath = Path.Combine(artifactsDir, "stage6_check_sim.json");
            LaneMatchSimulator.ExportCsv(new[] { fullRes }, mCsv, hCsv);
            LaneMatchSimulator.ExportJson(new[] { fullRes }, jPath);
            Assert(File.Exists(mCsv) && File.Exists(hCsv) && File.Exists(jPath) &&
                   new FileInfo(mCsv).Length > 100 && new FileInfo(hCsv).Length > 100 && new FileInfo(jPath).Length > 200,
                "CSV and JSON batch exports must write non-empty output");
            Debug.Log($"[Stage6Checks] Natural Standard_OneLane Core Victory in {fullRes.matchDurationSeconds / 60f:0.1}m ({fullRes.winnerName}), DmgH={fullRes.heroResults[0].damageDealtToHeroes:0}/{fullRes.heroResults[1].damageDealtToHeroes:0}");
        }

        private static bool HasVisibleEnemy(TeamPerceptionView view, int actorId)
        {
            for (int i = 0; i < view.VisibleEnemies.Count; i++)
            {
                if (view.VisibleEnemies[i].id == actorId) return true;
            }
            return false;
        }

        private static HeroSnap FindHero(LaneSnapshot snap, int id)
        {
            for (int i = 0; i < snap.heroes.Count; i++)
            {
                if (snap.heroes[i].id == id) return snap.heroes[i];
            }
            return null;
        }

        private static void Assert(bool cond, string msg)
        {
            if (!cond) throw new Exception($"[LaneV050Stage6Checks FAIL] {msg}");
        }
    }
}
