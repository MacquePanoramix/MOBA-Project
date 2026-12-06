using System;
using System.Collections.Generic;
using UnityEngine;

namespace Moba.LaneSlice
{
    public static class LaneBattlefieldV2Checks
    {
        public static void Run()
        {
            CheckSylvanMapJsonAndMetrics();
            CheckElevationHierarchy();
            CheckNavGridCrossMapAndCampRouting();
            CheckTreeDestructionAndDelayedRegrowth();
            CheckSpeedPresetsAndFountainDeparture();
            CheckBushContainmentAndStructureInit();
            Debug.Log("[LaneBattlefieldV2Checks] All 6 Stage C Battlefield V2 & Navigation checks passed.");
        }

        private static void CheckSylvanMapJsonAndMetrics()
        {
            SylvanMapData data = LaneMapDefinition.LoadSylvanMeridianV2();
            Assert(data != null, "sylvan_meridian_v2.json must load cleanly from Resources/Maps");
            Assert(data.walls != null && data.walls.Length == 52, $"Expected 52 wall polygons, got {data.walls?.Length ?? 0}");
            Assert(data.trees != null && data.trees.Length == 244, $"Expected 244 trees, got {data.trees?.Length ?? 0}");
            Assert(data.bushes != null && data.bushes.Length == 37, $"Expected 37 bushes, got {data.bushes?.Length ?? 0}");
            Assert(data.lanes != null && data.lanes.Length == 3, $"Expected 3 lanes, got {data.lanes?.Length ?? 0}");
            Assert(data.bases != null && data.bases.Length == 2, $"Expected 2 bases, got {data.bases?.Length ?? 0}");
            Assert(data.camps != null && data.camps.Length == 20, $"Expected 20 jungle camps (10 per team), got {data.camps?.Length ?? 0}");
            Assert(data.objectives != null && data.objectives.Length == 4, $"Expected 4 objectives (O1, O2, RP_N, RP_S), got {data.objectives?.Length ?? 0}");
            Assert(data.towers != null && data.towers.Length == 22, $"Expected 22 lane/core towers, got {data.towers?.Length ?? 0}");

            int cuttable = 0;
            for (int i = 0; i < data.trees.Length; i++)
            {
                if (data.trees[i].cuttable) cuttable++;
            }
            Assert(cuttable >= 40, $"Expected >=40 cuttable shortcut trees, got {cuttable}");
        }

        private static void CheckElevationHierarchy()
        {
            LaneTuning tuning = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            var map = new LaneMap(tuning);
            Assert(map.UsesGridNav, "SylvanMeridian_6v6 map must enable dynamic LaneNavGrid");
            BattlefieldGeometryReport geoReport = LaneBattlefieldGeometryValidator.Validate(map);
            Assert(geoReport.errors.Count == 0,
                $"Battlefield geometry validator reported {geoReport.errors.Count} errors: {string.Join("; ", geoReport.errors)}");

            Vector2 blueFtn = map.FountainPos(LaneTeam.Blue);
            Vector2 redFtn = map.FountainPos(LaneTeam.Red);
            float elevBlue = map.SampleElevation(blueFtn);
            float elevRed = map.SampleElevation(redFtn);
            float elevFloorLeft = map.SampleElevation(new Vector2(-30f, 0f));
            float elevFloorRight = map.SampleElevation(new Vector2(30f, 0f));
            float elevRiverCenter = map.SampleElevation(Vector2.zero);
            float elevRiverNorth = map.SampleElevation(new Vector2(-1.8f, 11.5f));
            float elevRiverSouth = map.SampleElevation(new Vector2(1.8f, -11.5f));

            Assert(elevBlue > 0.75f, $"Blue fountain must sit on elevated base (+0.90u), got {elevBlue:0.000}");
            Assert(elevRed > 0.75f, $"Red fountain must sit on elevated base (+0.90u), got {elevRed:0.000}");
            Assert(Mathf.Abs(elevFloorLeft) < 0.15f && Mathf.Abs(elevFloorRight) < 0.15f,
                $"Mid lane main floor probes (-30,0)/(30,0) must sit near 0.00u, got {elevFloorLeft:0.000}/{elevFloorRight:0.000}");
            Assert(elevRiverCenter < -0.50f && elevRiverNorth < -0.50f && elevRiverSouth < -0.50f,
                $"Continuous river channel (0,0 / RP_N / RP_S) must dip below -0.50u, got {elevRiverCenter:0.000} / {elevRiverNorth:0.000} / {elevRiverSouth:0.000}");
        }

        private static void CheckNavGridCrossMapAndCampRouting()
        {
            LaneTuning tuning = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            var map = new LaneMap(tuning);
            LaneNavGrid grid = map.NavGrid;

            var route = new List<Vector2>();
            Vector2 blueSpawn = map.SpawnPos(LaneTeam.Blue);
            Vector2 redSpawn = map.SpawnPos(LaneTeam.Red);
            Assert(grid.TryFindRoute(blueSpawn, redSpawn, route) && route.Count >= 2,
                $"Expected valid Blue->Red cross-map A* route ({blueSpawn} -> {redSpawn})");

            // Find Safe Blue North camp (S2N) & Adv Blue North camp (A1N) or generic Blue camps
            Vector2 s2n = Vector2.zero;
            Vector2 a1n = Vector2.zero;
            foreach (CampSpecDto c in map.SylvanData.camps)
            {
                if (c.id.Contains("S2N") || (c.team == "Blue" && c.zone == "Safe" && c.y > 0f)) s2n = new Vector2(c.x, c.y);
                if (c.id.Contains("A1N") || (c.team == "Blue" && c.zone == "Advanced" && c.y > 0f)) a1n = new Vector2(c.x, c.y);
            }
            Assert(s2n != Vector2.zero && a1n != Vector2.zero, "Could not locate Blue Safe/Adv camps for routing check");

            var campRoute = new List<Vector2>();
            Assert(grid.TryFindRoute(s2n, a1n, campRoute) && campRoute.Count >= 2,
                $"Expected valid S2N -> A1N route ({s2n} -> {a1n})");
        }

        private static void CheckTreeDestructionAndDelayedRegrowth()
        {
            LaneTuning tuning = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            var match = new LaneMatch(LaneHeroId.Ogre, LaneHeroId.Miravel, tuning);
            LaneMap map = match.Map;

            DynamicTreeState cutTree = null;
            IReadOnlyList<DynamicTreeState> trees = map.NavGrid.Trees;
            for (int i = 0; i < trees.Count; i++)
            {
                if (trees[i].cuttableShortcut)
                {
                    cutTree = trees[i];
                    break;
                }
            }
            Assert(cutTree != null, "Expected at least one cuttableShortcut tree in Sylvan V2");

            bool destroyed = map.DestroyTree(cutTree.id);
            Assert(destroyed && !cutTree.alive, "DestroyTree must mark tree dead immediately");
            Assert(map.IsWalkable(cutTree.pos), $"Destroyed tree footprint at {cutTree.pos} must become immediately walkable");

            // Move Blue hero right onto the stump and advance 305s -> regrowth must stay blocked while occupied!
            match.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.Move, point = cutTree.pos });
            // Place Blue directly near stump via internal snapshot check? No, let's check using NavGrid TickTrees directly for determinism AND match snapshot!
            // Advance 301s while occupied (simulated occupancy = true)
            map.TickTrees(160f, (pos, rad) => Vector2.Distance(pos, cutTree.pos) < rad);
            map.TickTrees(160f, (pos, rad) => Vector2.Distance(pos, cutTree.pos) < rad);
            Assert(!cutTree.alive, "Tree must NOT regrow while a hero/unit occupies its footprint after 300s");

            // Vacate footprint -> regrowth finishes cleanly (occupied trees defer by 0.5s)
            map.TickTrees(0.6f, (pos, rad) => false);
            Assert(cutTree.alive, "Tree must regrow once 300s timer expired and footprint is vacated");
            Assert(!map.IsWalkable(cutTree.pos), "Regrown tree center must block movement again");

            const float dt = 1f / 30f;
            // Also verify match OrderKind.DestroyTree & RegrowTrees end-to-end
            match.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.DestroyTree, targetId = cutTree.id });
            match.Tick(dt);
            LaneSnapshot snap = match.Snapshot();
            Assert(snap.destroyedTreeIds.Contains(cutTree.id), "Destroyed tree ID must replicate in LaneSnapshot");

            match.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.RegrowTrees });
            match.Tick(dt);
            snap = match.Snapshot();
            Assert(!snap.destroyedTreeIds.Contains(cutTree.id), "RegrowTrees order must restore trees cleanly");
        }

        private static void CheckSpeedPresetsAndFountainDeparture()
        {
            var expected = new Dictionary<LaneHeroId, float>
            {
                { LaneHeroId.Miravel, 2.69f },
                { LaneHeroId.LaserShooter, 2.47f },
                { LaneHeroId.Ogre, 2.32f },
                { LaneHeroId.Swordsman, 2.13f },
            };

            foreach (var kv in expected)
            {
                LaneTuning t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
                var m = new LaneMatch(kv.Key, LaneHeroId.Miravel, t);
                HeroSnap hs = GetHero(m.Snapshot(), LaneTeam.Blue);
                AssertClose(hs.moveSpeed, kv.Value, $"Hero {kv.Key} base MS at 2.40 u/s preset");
            }

            // Test live SetSpeedPreset order
            const float dt = 1f / 30f;
            LaneTuning tPreset = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            var match = new LaneMatch(LaneHeroId.Ogre, LaneHeroId.Miravel, tPreset);
            HeroSnap hBefore = GetHero(match.Snapshot(), LaneTeam.Blue);
            AssertClose(hBefore.moveSpeed, 2.32f, "Ogre starts at 2.32 u/s on 2.40 preset");

            match.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.SetSpeedPreset, param = 375 });
            match.Tick(dt);
            HeroSnap hFast = GetHero(match.Snapshot(), LaneTeam.Blue);
            Assert(hFast.moveSpeed > 3.55f, $"Preset 3.75 u/s should proportionally boost Ogre (~3.63), got {hFast.moveSpeed:0.00}");

            // Return to 2.40 preset and test Fountain Departure rush & combat cancel
            Assert(match.TryLevelAbility(LaneTeam.Blue, LaneAbilitySlot.Q), "Must rank Q at Level 1 so ability cast can cancel Fountain Departure rush");
            match.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.SetSpeedPreset, param = 240 });
            match.Tick(dt);

            Vector2 ftn = match.Map.FountainPos(LaneTeam.Blue);
            // Move far enough clear of the 5.2u fountain radius & Blue Core so actual velocity accelerates through rush bonus
            Vector2 outTarget = ftn + new Vector2(16.0f, 12.0f);
            match.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.Move, point = outTarget });

            bool sawRush = false;
            float peakRushSpeed = 0f;
            for (int i = 0; i < 200; i++)
            {
                match.Tick(dt);
                HeroSnap h = GetHero(match.Snapshot(), LaneTeam.Blue);
                if (h.fountainRushTimer > 0.1f)
                {
                    sawRush = true;
                    peakRushSpeed = Mathf.Max(peakRushSpeed, h.speed);
                    if (peakRushSpeed > 2.80f) break;
                }
            }
            Assert(sawRush, "Leaving fountain must activate Fountain Departure rush bonus");
            Assert(peakRushSpeed > 2.80f, $"Fountain Departure rush must accelerate actual speed beyond base 2.32, got {peakRushSpeed:0.00}");

            // Casting Q must immediately cancel Fountain Departure rush
            match.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.CastQ, point = outTarget + Vector2.right * 2f });
            match.Tick(dt);
            HeroSnap hAfterCast = GetHero(match.Snapshot(), LaneTeam.Blue);
            Assert(hAfterCast.fountainRushTimer <= 0.01f, $"Casting ability must cancel Fountain Departure rush, left {hAfterCast.fountainRushTimer:0.00}s");
        }

        private static void CheckBushContainmentAndStructureInit()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            var match = new LaneMatch(LaneHeroId.Ogre, LaneHeroId.Miravel, t);
            LaneSnapshot snap = match.Snapshot();

            Assert(snap.towers.Count >= 22, $"Sylvan V2 should instantiate all lane towers, barracks, and cores, got {snap.towers.Count}");
            bool hasBlueCore = false, hasRedCore = false, hasRax = false;
            for (int i = 0; i < snap.towers.Count; i++)
            {
                TowerSnap tw = snap.towers[i];
                if (tw.structureKind == LaneStructureKind.Core && tw.team == LaneTeam.Blue) hasBlueCore = true;
                if (tw.structureKind == LaneStructureKind.Core && tw.team == LaneTeam.Red) hasRedCore = true;
                if (tw.structureKind == LaneStructureKind.Barracks) hasRax = true;
            }
            Assert(hasBlueCore && hasRedCore && hasRax, "Sylvan V2 snapshot must expose Blue Core, Red Core, and Barracks");

            // Verify NavGrid bush detection around centroid of first bush
            DynamicBushState b0 = match.Map.NavGrid.Bushes[0];
            Vector2 bc = Vector2.zero;
            for (int i = 0; i < b0.polygon.Length; i++) bc += b0.polygon[i];
            bc /= b0.polygon.Length;
            Assert(match.Map.IsInsideBush(bc, out int bushId) && bushId == b0.id,
                $"Bush centroid {bc} must register inside bush #{b0.id}");

            CheckTowerAndBarracksLaneAlignment(match.Map.SylvanData);
        }

        private static void CheckTowerAndBarracksLaneAlignment(SylvanMapData data)
        {
            Assert(data.gatePillars != null && data.gatePillars.Length == 12,
                $"Expected 12 base gate pillars across 6 gates, got {data.gatePillars?.Length ?? 0}");

            var lanePts = new Dictionary<string, Vector2[]>();
            for (int i = 0; i < data.lanes.Length; i++)
            {
                lanePts[data.lanes[i].name] = LaneMapDefinition.ToVectorArray(data.lanes[i].pts);
            }

            // Every T1/T2/T3 tower (lane != Base) must align cleanly (<= 1.0u) with its lane polyline
            for (int i = 0; i < data.towers.Length; i++)
            {
                TowerSpecDto tw = data.towers[i];
                if (tw.lane == "Base") continue;
                Assert(lanePts.TryGetValue(tw.lane, out Vector2[] pts), $"Unknown lane {tw.lane} for tower {tw.id}");
                float d = MinDistToPolyline(new Vector2(tw.x, tw.y), pts);
                Assert(d <= 1.0f, $"Tower {tw.id} at ({tw.x},{tw.y}) deviates {d:0.00}u from {tw.lane} centerline (max 1.0u)");
            }

            // Every Barracks (Top/Mid/Bot order per team) must lie cleanly (<= 1.0u) on its lane road
            string[] laneNames = { "Top", "Mid", "Bot" };
            for (int b = 0; b < data.bases.Length; b++)
            {
                BaseSpecDto bs = data.bases[b];
                for (int r = 0; r < bs.barracks.Length && r < laneNames.Length; r++)
                {
                    float d = MinDistToPolyline(bs.barracks[r].ToVec2(), lanePts[laneNames[r]]);
                    Assert(d <= 1.0f, $"{bs.team} {laneNames[r]} Barracks deviates {d:0.00}u from lane centerline (max 1.0u)");
                }
            }
        }

        private static float MinDistToPolyline(Vector2 p, Vector2[] pts)
        {
            float bestSq = float.MaxValue;
            for (int i = 0; i < pts.Length - 1; i++)
            {
                Vector2 a = pts[i], b = pts[i + 1], ab = b - a;
                float l2 = ab.sqrMagnitude;
                float t = l2 > 1e-6f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / l2) : 0f;
                float sq = (p - (a + t * ab)).sqrMagnitude;
                if (sq < bestSq) bestSq = sq;
            }
            return Mathf.Sqrt(bestSq);
        }

        private static HeroSnap GetHero(LaneSnapshot snap, LaneTeam team)
        {
            for (int i = 0; i < snap.heroes.Count; i++)
            {
                if (snap.heroes[i].team == team) return snap.heroes[i];
            }
            throw new Exception($"Missing hero for team {team}");
        }

        private static void AssertClose(float actual, float expected, string msg, float tol = 0.05f)
        {
            if (Mathf.Abs(actual - expected) > tol)
            {
                throw new Exception($"{msg} (expected {expected:0.000}, got {actual:0.000})");
            }
        }

        private static void Assert(bool cond, string msg)
        {
            if (!cond) throw new Exception($"[LaneBattlefieldV2Checks FAIL] {msg}");
        }
    }
}
