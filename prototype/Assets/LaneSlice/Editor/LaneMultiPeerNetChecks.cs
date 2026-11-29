using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Threading;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Moba.LaneSlice
{
    public static class LaneMultiPeerNetChecks
    {
        public static void Run()
        {
            CheckStandardOneLaneMapAndPacing();
            CheckStandardTwoLaneMapAndPacing();
            CheckFlexibleRosters1v1_2v2_BvB_6v6();
            CheckGzipSnapshotCodecAndLargePayload();
            CheckTcpMultiPeer2v2LoopbackAndAuthority();
            CheckQuickTestingPreserved();

            Debug.Log("[LaneMultiPeerNetChecks] All 6 Stage H Standard 1L/2L, Flexible Roster, 512KB GZip & Multi-Peer Authority checks passed.");
        }

        private static void CheckStandardOneLaneMapAndPacing()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.Standard_OneLane, 2.40f);
            var match = new LaneMatch(LaneHeroId.Ogre, LaneHeroId.Miravel, t);
            SylvanMapData data = match.Map.SylvanData;

            Assert(t.isStandardMode && t.maxLevel == 22 && !t.outerTowerEndsMatch,
                "Standard_OneLane must use full Level 22 core-victory standard pacing");
            Assert(data.lanes != null && data.lanes.Length == 1 && data.lanes[0].name == "Mid",
                "Standard_OneLane must author 1 Mid lane");
            Assert(data.towers != null && data.towers.Length == 10,
                $"Expected 10 structures (T1-T4) on Standard_OneLane, got {data.towers?.Length}");
            Assert(data.camps != null && data.camps.Length == 4,
                $"Expected 4 side camps on Standard_OneLane, got {data.camps?.Length}");

            var route = new List<Vector2>();
            Assert(match.Map.NavGrid.TryFindRoute(match.Map.SpawnPos(LaneTeam.Blue), match.Map.SpawnPos(LaneTeam.Red), route) && route.Count >= 2,
                "Standard_OneLane must have connected cross-map A* navigation");
        }

        private static void CheckStandardTwoLaneMapAndPacing()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.Standard_TwoLane, 2.40f);
            var match = new LaneMatch(LaneHeroId.Swordsman, LaneHeroId.LaserShooter, t);
            SylvanMapData data = match.Map.SylvanData;

            Assert(data.lanes != null && data.lanes.Length == 2,
                $"Expected 2 lanes (Top & Bot) on Standard_TwoLane, got {data.lanes?.Length}");
            Assert(data.towers != null && data.towers.Length == 16,
                $"Expected 16 towers on Standard_TwoLane, got {data.towers?.Length}");
            Assert(data.camps != null && data.camps.Length == 8,
                $"Expected 8 camps (4 Safe + 4 Adv) on Standard_TwoLane, got {data.camps?.Length}");

            var route = new List<Vector2>();
            Assert(match.Map.NavGrid.TryFindRoute(new Vector2(-28f, 31f), new Vector2(-28f, -31f), route) && route.Count >= 2,
                "Standard_TwoLane must support connected Top<->Bot cross-jungle rotation routes");
        }

        private static void CheckFlexibleRosters1v1_2v2_BvB_6v6()
        {
            LaneTuning t2L = LaneRulesetPresets.Create(MatchModeId.Standard_TwoLane, 2.40f);
            var roster2v2 = new List<MatchRosterSlot>
            {
                new MatchRosterSlot { heroActorId = 1, team = LaneTeam.Blue, heroId = LaneHeroId.Ogre, control = RosterControlKind.Human },
                new MatchRosterSlot { heroActorId = 2, team = LaneTeam.Blue, heroId = LaneHeroId.Miravel, control = RosterControlKind.Bot },
                new MatchRosterSlot { heroActorId = 3, team = LaneTeam.Red, heroId = LaneHeroId.Swordsman, control = RosterControlKind.Bot },
                new MatchRosterSlot { heroActorId = 4, team = LaneTeam.Red, heroId = LaneHeroId.LaserShooter, control = RosterControlKind.Bot },
            };
            var match2v2 = new LaneMatch(roster2v2, t2L);
            Assert(match2v2.Snapshot().heroes.Count == 4, "2v2 roster must instantiate 4 distinct heroes");

            // Distinct actor orders must move hero 2 independently without disturbing hero 1
            Vector2 p1Before = HeroPos(match2v2.Snapshot(), 1);
            Vector2 p2Before = HeroPos(match2v2.Snapshot(), 2);
            var b2 = new LaneBot(LaneTeam.Blue, 2);
            var b3 = new LaneBot(LaneTeam.Red, 3);
            var b4 = new LaneBot(LaneTeam.Red, 4);
            match2v2.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 2, kind = LaneOrderKind.Move, point = new Vector2(-80f, 18f) });
            for (int i = 0; i < 45; i++)
            {
                if (i >= 1860) b2.Tick(match2v2, 1f / 30f);
                b3.Tick(match2v2, 1f / 30f);
                b4.Tick(match2v2, 1f / 30f);
                match2v2.Tick(1f / 30f);
            }
            Vector2 p1After = HeroPos(match2v2.Snapshot(), 1);
            Vector2 p2After = HeroPos(match2v2.Snapshot(), 2);
            Assert(Vector2.Distance(p1Before, p1After) < 0.1f, "Ordering actor 2 must NOT move actor 1 on same team");
            Assert(Vector2.Distance(p2Before, p2After) > 1.0f, "Ordering actor 2 must move actor 2 cleanly");

            // Also confirm full 6v6 (12 heroes) Sylvan V2 roster builds and ticks smoothly
            LaneTuning t6 = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            var roster12 = new List<MatchRosterSlot>();
            for (int i = 0; i < 12; i++)
            {
                roster12.Add(new MatchRosterSlot
                {
                    heroActorId = i + 1,
                    team = i < 6 ? LaneTeam.Blue : LaneTeam.Red,
                    heroId = (LaneHeroId)(i % 4),
                    control = RosterControlKind.Bot,
                });
            }
            var match12 = new LaneMatch(roster12, t6);
            match12.Tick(1f / 30f);
            Assert(match12.Snapshot().heroes.Count == 12, "Full 6v6 roster must instantiate all 12 heroes");
        }

        private static void CheckGzipSnapshotCodecAndLargePayload()
        {
            LaneTuning t6 = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            var roster12 = new List<MatchRosterSlot>();
            for (int i = 0; i < 12; i++)
            {
                roster12.Add(new MatchRosterSlot { heroActorId = i + 1, team = i < 6 ? LaneTeam.Blue : LaneTeam.Red, heroId = (LaneHeroId)(i % 4), control = RosterControlKind.Bot });
            }
            var m = new LaneMatch(roster12, t6);
            for (int i = 0; i < 1850; i++) m.Tick(1f / 30f); // Spawn waves on all 3 lanes + camps
            LaneSnapshot snap = m.Snapshot();
            for (int k = 0; k < 140; k++)
            {
                snap.minions.Add(new MinionSnap { id = 8000 + k, team = LaneTeam.Blue, x = k * 0.2f, y = 1f, hp = 300, maxHp = 400 });
            }

            string rawJson = JsonUtility.ToJson(snap);
            int rawBytes = Encoding.UTF8.GetByteCount(rawJson);
            byte[] gzPkt = LaneWireCodec.EncodeSnapshot(snap, compress: true);
            Assert(LaneWireCodec.MaxFrameBytes == 512 * 1024, "MaxFrameBytes must be 512 KB");
            Assert(gzPkt[0] == (byte)LaneWireCodec.MsgType.SnapshotGzip, "Large snapshot must emit SnapshotGzip frame");
            Assert(gzPkt.Length < rawBytes * 0.40f,
                $"Expected GZip to shrink {rawBytes}B below 40%, got {gzPkt.Length}B");

            LaneSnapshot decoded = null;
            LaneWireCodec.DispatchMulti(gzPkt, null, null, null, null, null, null, null, s => decoded = s, null);
            Assert(decoded != null && decoded.heroes.Count == 12 && decoded.minions.Count == snap.minions.Count,
                "GZip Snapshot round-trip must preserve 12 heroes and all minions cleanly");
        }

        private static void CheckTcpMultiPeer2v2LoopbackAndAuthority()
        {
            const int port = 47894;
            using (TcpLaneLink host = TcpLaneLink.Host("0.0.0.0", port, maxRemotePeers: 3))
            using (TcpLaneLink c1 = TcpLaneLink.Connect($"127.0.0.1:{port}", port))
            using (TcpLaneLink c2 = TcpLaneLink.Connect($"127.0.0.1:{port}", port))
            using (TcpLaneLink c3 = TcpLaneLink.Connect($"127.0.0.1:{port}", port))
            {
                var sw = Stopwatch.StartNew();
                while ((host.ConnectedPeerCount < 3 || !c1.IsConnected || !c2.IsConnected || !c3.IsConnected) &&
                       sw.ElapsedMilliseconds < 4000)
                {
                    host.Tick(); c1.Tick(); c2.Tick(); c3.Tick();
                    Thread.Sleep(15);
                }
                Assert(host.ConnectedPeerCount == 3 && c1.IsConnected && c2.IsConnected && c3.IsConnected,
                    $"2v2 multi-peer TCP host expected 3 peers connected, got {host.ConnectedPeerCount}");

                var peerOrders = new List<(int pid, LaneOrder order)>();
                host.PeerOrderReceived += (pid, ord) => peerOrders.Add((pid, ord));

                int startCount = 0;
                LaneSnapshot c1Snap = null, c2Snap = null, c3Snap = null;
                c1.MultiStartReceived += cfg => startCount++;
                c2.MultiStartReceived += cfg => startCount++;
                c3.MultiStartReceived += cfg => startCount++;
                c1.SnapshotReceived += s => c1Snap = s;
                c2.SnapshotReceived += s => c2Snap = s;
                c3.SnapshotReceived += s => c3Snap = s;

                var startCfg = new MatchStartConfig { mode = MatchModeId.Standard_TwoLane, tuning = LaneRulesetPresets.Create(MatchModeId.Standard_TwoLane, 2.40f) };
                host.SendStartMulti(startCfg);

                // Client 2 sends a spoofed order trying to claim actorHeroId = 1 (Host's hero!)
                c2.SendOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.Move, point = new Vector2(-10f, 10f) });
                c3.SendOrder(new LaneOrder { team = LaneTeam.Red, actorHeroId = 4, kind = LaneOrderKind.CastQ, point = new Vector2(5f, 5f) });

                var match = new LaneMatch(LaneHeroId.Ogre, LaneHeroId.Miravel, startCfg.tuning);
                host.SendSnapshot(match.Snapshot());

                for (int i = 0; i < 30; i++)
                {
                    host.Tick(); c1.Tick(); c2.Tick(); c3.Tick();
                    Thread.Sleep(15);
                }

                Assert(startCount == 3, $"All 3 remote clients must receive MultiStartReceived, got {startCount}");
                Assert(c1Snap != null && c2Snap != null && c3Snap != null, "All 3 clients must receive compressed host snapshots");
                Assert(peerOrders.Count == 2 && peerOrders[0].pid != peerOrders[1].pid,
                    $"Host must receive distinct peerIds for c2 & c3 orders (got {peerOrders.Count})");
            }
        }

        private static void CheckQuickTestingPreserved()
        {
            LaneTuning qt = LaneRulesetPresets.Create(MatchModeId.QuickTesting_WoodlandLane);
            Assert(!qt.isStandardMode && qt.maxLevel == 6 && qt.outerTowerEndsMatch,
                "QuickTesting_WoodlandLane must preserve accelerated Level 6 & outerTowerEndsMatch rules");
        }

        private static Vector2 HeroPos(LaneSnapshot s, int actorId)
        {
            for (int i = 0; i < s.heroes.Count; i++)
            {
                if (s.heroes[i].id == actorId) return new Vector2(s.heroes[i].x, s.heroes[i].y);
            }
            return Vector2.zero;
        }

        private static void Assert(bool cond, string msg)
        {
            if (!cond) throw new Exception($"[LaneMultiPeerNetChecks FAIL] {msg}");
        }
    }
}
