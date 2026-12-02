using System;
using System.Collections.Generic;
using UnityEngine;

namespace Moba.LaneSlice
{
    /// <summary>
    /// Procedural real-scale generators for Standard_OneLane (196x64) and Standard_TwoLane (220x104)
    /// battlefields sharing SylvanMapData + LaneNavGrid elevation, vision, tree regrowth, and tower alignment rules.
    /// </summary>
    public static class LaneStandardMaps
    {
        private static readonly object stdMapLock = new object();
        private static SylvanMapData cachedOneLane;
        private static SylvanMapData cachedTwoLane;

        public static SylvanMapData GetOrBuild(MatchModeId mode)
        {
            lock (stdMapLock)
            {
                if (mode == MatchModeId.Standard_OneLane) return cachedOneLane ??= BuildStandardOneLane();
                if (mode == MatchModeId.Standard_TwoLane) return cachedTwoLane ??= BuildStandardTwoLane();
            }
            return LaneMapDefinition.LoadSylvanMeridianV2();
        }

        private static SylvanMapData BuildStandardOneLane()
        {
            const float xMin = -104f, xMax = 104f, yMin = -38f, yMax = 38f;
            const float playW = 98f, playH = 32f;

            Vec2Dto[] island = MakeRoundedOctagon(xMax - 1f, yMax - 1f, 8f);
            Vec2Dto[] floor = MakeRoundedOctagon(playW, playH, 7f);

            var riverPts = new List<Vec2Dto>();
            for (int i = 0; i <= 16; i++)
            {
                float y = Mathf.Lerp(-30f, 30f, i / 16f);
                float cx = 1.2f * Mathf.Sin(y / 12f);
                float hl = y < -15f ? 5.2f + 4.5f * Mathf.Cos((y + 23.5f) / 8.5f * 1.57f) : 5.2f;
                riverPts.Add(V(cx - Mathf.Max(5.2f, hl), y));
            }
            for (int i = 16; i >= 0; i--)
            {
                float y = Mathf.Lerp(-30f, 30f, i / 16f);
                float cx = 1.2f * Mathf.Sin(y / 12f);
                riverPts.Add(V(cx + 5.2f, y));
            }

            var walls = new List<WallPolyDto>();
            AddMirroredXWall(walls, "mid_bastion_N", "base_wall",
                new[] { V(-66f, 5.8f), V(-58.5f, 5.8f), V(-58.5f, 15.5f), V(-65.5f, 15.5f) });
            AddMirroredXWall(walls, "mid_bastion_S", "base_wall",
                new[] { V(-66f, -5.8f), V(-58.5f, -5.8f), V(-58.5f, -15.5f), V(-65.5f, -15.5f) });
            AddMirroredXWall(walls, "alcove_ridge_N", "safe_camp_wall",
                new[] { V(-46f, 11.5f), V(-24f, 11.5f), V(-22f, 15.0f), V(-44f, 15.0f) });
            AddMirroredXWall(walls, "alcove_ridge_S", "safe_camp_wall",
                new[] { V(-46f, -11.5f), V(-24f, -11.5f), V(-22f, -15.0f), V(-44f, -15.0f) });
            walls.Add(new WallPolyDto
            {
                id = "pit_O2_back",
                tag = "objective_pit",
                pts = new[] { V(-9.5f, -18.5f), V(-6.5f, -20.5f), V(-7.0f, -28.0f), V(-10.5f, -25.0f) },
            });

            var lanes = new[]
            {
                new LanePolylineDto
                {
                    name = "Mid",
                    pts = new[]
                    {
                        V(-82f, 0f), V(-69f, 0f), V(-62f, 0f), V(-44f, 0f), V(-20f, 0f),
                        V(0f, 0f), V(20f, 0f), V(44f, 0f), V(62f, 0f), V(69f, 0f), V(82f, 0f),
                    },
                },
            };

            var towers = new List<TowerSpecDto>();
            foreach (string side in new[] { "Blue", "Red" })
            {
                float sgn = side == "Blue" ? -1f : 1f;
                string p = side.Substring(0, 1);
                towers.Add(Tw($"{p}_Mid_T1", side, "Mid", "T1", sgn * 20f, 0f));
                towers.Add(Tw($"{p}_Mid_T2", side, "Mid", "T2", sgn * 44f, 0f));
                towers.Add(Tw($"{p}_Mid_T3", side, "Mid", "T3", sgn * 62f, 0f));
                towers.Add(Tw($"{p}_Core_T4_N", side, "Base", "Core", sgn * 76f, 4.2f));
                towers.Add(Tw($"{p}_Core_T4_S", side, "Base", "Core", sgn * 76f, -4.2f));
            }

            var pillars = new List<GatePillarSpecDto>();
            foreach (string side in new[] { "Blue", "Red" })
            {
                float sgn = side == "Blue" ? -1f : 1f;
                string p = side.Substring(0, 1);
                pillars.Add(Gp($"{p}_MidGate_N", side, "Mid", sgn * 63f, 5.8f, 1.15f));
                pillars.Add(Gp($"{p}_MidGate_S", side, "Mid", sgn * 63f, -5.8f, 1.15f));
            }

            var bases = new[]
            {
                new BaseSpecDto { team = "Blue", fountain = V(-90f, 0f), core = V(-82f, 0f), barracks = new[] { V(-69f, 0f) }, courtyardRadius = 15f },
                new BaseSpecDto { team = "Red", fountain = V(90f, 0f), core = V(82f, 0f), barracks = new[] { V(69f, 0f) }, courtyardRadius = 15f },
            };

            var camps = new[]
            {
                Camp("B_S1N", "Blue", "Safe", "North", "Spirit of Vitality", -34f, 20f, 4.0f),
                Camp("B_S1S", "Blue", "Safe", "South", "Safe Heavy Trio", -34f, -20f, 4.0f),
                Camp("R_S1N", "Red", "Safe", "North", "Safe Heavy Trio", 34f, 20f, 4.0f),
                Camp("R_S1S", "Red", "Safe", "South", "Spirit of Vitality", 34f, -20f, 4.0f),
            };

            var objectives = new[]
            {
                Obj("RP_N", "River Wanderer (North)", 0f, 16.5f, 3.0f, "4:00", 240, 180),
                Obj("RP_S", "River Wanderer (South)", 0f, -14.5f, 3.0f, "4:00", 240, 180),
                Obj("O2", "Prosperity", -1.5f, -23.5f, 7.2f, "10:00", 600, 480),
            };

            var bushes = new List<BushPolyDto>();
            AddMirroredXBushPair(bushes, "mid_riv", "mid_river_pushed", -9.5f, 8.2f, 1.1f);
            AddMirroredXBushPair(bushes, "alcove_watch", "jungle_ambush", -50f, 18f, 1.0f);
            AddMirroredXBushPair(bushes, "lane_side", "lane_trading", -14f, 7.2f, 0.95f);

            var trees = new List<TreeSpecDto>();
            int tid = 1;
            foreach (float sgn in new[] { -1f, 1f })
            {
                float[] xs = { 16f, 20f, 26f, 48f, 52f, 72f, 76f, 80f, 86f };
                for (int i = 0; i < xs.Length; i++)
                {
                    bool cut = i == 1 || i == 4;
                    trees.Add(Tr($"T{tid++:000}", sgn * xs[i], 26.5f - (i % 2) * 1.4f, "woodland", cut));
                    trees.Add(Tr($"T{tid++:000}", sgn * xs[i], -26.5f + (i % 2) * 1.4f, "woodland", cut));
                }
            }

            var elevCfg = new ElevationConfigDto
            {
                riverElevation = -0.75f,
                mainElevation = 0f,
                baseElevation = 0.90f,
                baseRampXStart = 66f,
                baseRampXEnd = 74f,
                riverBankTransitionU = 4.0f,
            };

            return new SylvanMapData
            {
                mapId = "standard_one_lane",
                name = "Standard One-Lane (196u x 64u)",
                bounds = new MapBoundsDto { xMin = xMin, xMax = xMax, yMin = yMin, yMax = yMax },
                elevationConfig = elevCfg,
                elevationGrid = BuildElevationGrid(xMin, xMax, yMin, yMax, 1.0f, elevCfg, 5.5f),
                island = island,
                floorBoundary = floor,
                river = riverPts.ToArray(),
                walls = walls.ToArray(),
                lanes = lanes,
                towers = towers.ToArray(),
                gatePillars = pillars.ToArray(),
                bases = bases,
                camps = camps,
                objectives = objectives,
                trees = trees.ToArray(),
                bushes = bushes.ToArray(),
                wallHops = Array.Empty<WallHopSpecDto>(),
            };
        }

        private static SylvanMapData BuildStandardTwoLane()
        {
            const float xMin = -116f, xMax = 116f, yMin = -58f, yMax = 58f;
            const float playW = 110f, playH = 52f;

            Vec2Dto[] island = MakeRoundedOctagon(xMax - 1f, yMax - 1f, 12f);
            Vec2Dto[] floor = MakeRoundedOctagon(playW, playH, 11f);

            var riverPts = new List<Vec2Dto>();
            for (int i = 0; i <= 20; i++)
            {
                float y = Mathf.Lerp(-49f, 49f, i / 20f);
                float cx = 1.6f * Mathf.Sin(y / 16f);
                float hl = 6.0f + (Mathf.Abs(y + 11.5f) < 8f ? 5.5f * Mathf.Cos((y + 11.5f) / 8f * 1.57f) : 0f);
                riverPts.Add(V(cx - hl, y));
            }
            for (int i = 20; i >= 0; i--)
            {
                float y = Mathf.Lerp(-49f, 49f, i / 20f);
                float cx = 1.6f * Mathf.Sin(y / 16f);
                float hr = 6.0f + (Mathf.Abs(y - 11.5f) < 8f ? 5.5f * Mathf.Cos((y - 11.5f) / 8f * 1.57f) : 0f);
                riverPts.Add(V(cx + hr, y));
            }

            var walls = new List<WallPolyDto>();
            // Monumental central divider & wing bastions framing clean Top & Bot base entrances
            AddMirroredXWall(walls, "base_center_bastion", "base_wall",
                new[] { V(-79f, -11.5f), V(-70f, -11.5f), V(-69f, 11.5f), V(-79f, 11.5f) });
            AddMirroredXWall(walls, "safe_bowl_wall_N", "safe_camp_wall",
                new[] { V(-60f, 19f), V(-38f, 19f), V(-36f, 24f), V(-58f, 24f) });
            AddMirroredXWall(walls, "safe_bowl_wall_S", "safe_camp_wall",
                new[] { V(-60f, -19f), V(-38f, -19f), V(-36f, -24f), V(-58f, -24f) });
            AddMirroredXWall(walls, "adv_ridge_N", "adv_camp_wall",
                new[] { V(-32f, 5.5f), V(-15f, 5.5f), V(-16f, 10.5f), V(-31f, 10.5f) });
            AddMirroredXWall(walls, "adv_ridge_S", "adv_camp_wall",
                new[] { V(-32f, -5.5f), V(-15f, -5.5f), V(-16f, -10.5f), V(-31f, -10.5f) });

            var lanes = new[]
            {
                new LanePolylineDto
                {
                    name = "Top",
                    pts = new[]
                    {
                        V(-94f, 0f), V(-87f, 13f), V(-81f, 22f), V(-74f, 28f), V(-66f, 38f), V(-56f, 38f),
                        V(-28f, 31f), V(0f, 31f), V(28f, 31f), V(56f, 38f), V(66f, 38f), V(74f, 28f),
                        V(81f, 22f), V(87f, 13f), V(94f, 0f),
                    },
                },
                new LanePolylineDto
                {
                    name = "Bot",
                    pts = new[]
                    {
                        V(-94f, 0f), V(-87f, -13f), V(-81f, -22f), V(-74f, -28f), V(-66f, -38f), V(-56f, -38f),
                        V(-28f, -31f), V(0f, -31f), V(28f, -31f), V(56f, -38f), V(66f, -38f), V(74f, -28f),
                        V(81f, -22f), V(87f, -13f), V(94f, 0f),
                    },
                },
            };

            var towers = new List<TowerSpecDto>();
            foreach (string side in new[] { "Blue", "Red" })
            {
                float sgn = side == "Blue" ? -1f : 1f;
                string p = side.Substring(0, 1);
                towers.Add(Tw($"{p}_Top_T1", side, "Top", "T1", sgn * 28f, 31f));
                towers.Add(Tw($"{p}_Top_T2", side, "Top", "T2", sgn * 56f, 38f));
                towers.Add(Tw($"{p}_Top_T3", side, "Top", "T3", sgn * 74f, 28f));
                towers.Add(Tw($"{p}_Bot_T1", side, "Bot", "T1", sgn * 28f, -31f));
                towers.Add(Tw($"{p}_Bot_T2", side, "Bot", "T2", sgn * 56f, -38f));
                towers.Add(Tw($"{p}_Bot_T3", side, "Bot", "T3", sgn * 74f, -28f));
                towers.Add(Tw($"{p}_Core_T4_N", side, "Base", "Core", sgn * 88f, 4.5f));
                towers.Add(Tw($"{p}_Core_T4_S", side, "Base", "Core", sgn * 88f, -4.5f));
            }

            var pillars = new List<GatePillarSpecDto>();
            foreach (string side in new[] { "Blue", "Red" })
            {
                float sgn = side == "Blue" ? -1f : 1f;
                string p = side.Substring(0, 1);
                pillars.Add(Gp($"{p}_TopGate_In", side, "Top", sgn * 72f, 20.5f, 1.2f));
                pillars.Add(Gp($"{p}_TopGate_Out", side, "Top", sgn * 77f, 34.5f, 1.2f));
                pillars.Add(Gp($"{p}_BotGate_In", side, "Bot", sgn * 72f, -20.5f, 1.2f));
                pillars.Add(Gp($"{p}_BotGate_Out", side, "Bot", sgn * 77f, -34.5f, 1.2f));
            }

            var bases = new[]
            {
                new BaseSpecDto { team = "Blue", fountain = V(-102f, 0f), core = V(-94f, 0f), barracks = new[] { V(-81f, 22f), V(-81f, -22f) }, courtyardRadius = 17f },
                new BaseSpecDto { team = "Red", fountain = V(102f, 0f), core = V(94f, 0f), barracks = new[] { V(81f, 22f), V(81f, -22f) }, courtyardRadius = 17f },
            };

            var camps = new[]
            {
                Camp("B_S1N", "Blue", "Safe", "North", "Spirit of Vitality", -48f, 13.5f, 4.0f),
                Camp("B_S1S", "Blue", "Safe", "South", "Safe Heavy Trio", -48f, -13.5f, 4.0f),
                Camp("B_A1N", "Blue", "Advanced", "North", "Spirit of the Wanderer", -24f, 14.0f, 3.8f),
                Camp("B_A1S", "Blue", "Advanced", "South", "Adv Solitary Sentinel", -24f, -14.0f, 3.8f),
                Camp("R_S1N", "Red", "Safe", "North", "Safe Heavy Trio", 48f, 13.5f, 4.0f),
                Camp("R_S1S", "Red", "Safe", "South", "Spirit of Vitality", 48f, -13.5f, 4.0f),
                Camp("R_A1N", "Red", "Advanced", "North", "Adv Solitary Sentinel", 24f, 14.0f, 3.8f),
                Camp("R_A1S", "Red", "Advanced", "South", "Spirit of the Wanderer", 24f, -14.0f, 3.8f),
            };

            var objectives = new[]
            {
                Obj("RP_N", "River Wanderer (North)", 0f, 21f, 3.0f, "4:00", 240, 180),
                Obj("RP_S", "River Wanderer (South)", 0f, -21f, 3.0f, "4:00", 240, 180),
                Obj("O1", "Siege", 6.0f, 11.5f, 6.8f, "20:00", 1200, 600),
                Obj("O2", "Prosperity", -6.0f, -11.5f, 6.8f, "10:00", 600, 480),
            };

            var bushes = new List<BushPolyDto>();
            AddMirroredXBushPair(bushes, "lane_trad", "lane_trading", -12f, 36.2f, 1.05f);
            AddMirroredXBushPair(bushes, "riv_guard", "gank_guard", -14f, 22.0f, 1.0f);
            AddMirroredXBushPair(bushes, "mid_bowl", "jungle_ambush", -38f, 0f, 1.0f);
            AddMirroredXBushPair(bushes, "safe_mouth", "safe_invade_watch", -64f, 15.5f, 0.95f);

            var trees = new List<TreeSpecDto>();
            int tid = 1;
            foreach (float sgn in new[] { -1f, 1f })
            {
                Vec2Dto[] pts =
                {
                    V(40f, 42f), V(42f, 43f), V(44f, 41.5f),
                    V(52f, 28f), V(54f, 29f), V(50f, 27f),
                    V(34f, 18f), V(36f, 19.5f), V(32f, 17.5f),
                    V(18f, 20f), V(20f, 21f), V(16f, 22f),
                    V(65f, 7f), V(65f, 9f), V(66f, 5f),
                    V(94f, 17f), V(96f, 15.5f), V(92f, 19f),
                };
                for (int i = 0; i < pts.Length; i++)
                {
                    bool cut = (i % 4) == 1;
                    trees.Add(Tr($"T{tid++:000}", sgn * pts[i].x, pts[i].y, "woodland", cut));
                    if (Mathf.Abs(pts[i].y) > 0.5f)
                        trees.Add(Tr($"T{tid++:000}", sgn * pts[i].x, -pts[i].y, "woodland", cut));
                }
            }

            var elevCfg = new ElevationConfigDto
            {
                riverElevation = -0.75f,
                mainElevation = 0f,
                baseElevation = 0.90f,
                baseRampXStart = 75f,
                baseRampXEnd = 84f,
                riverBankTransitionU = 4.0f,
            };

            return new SylvanMapData
            {
                mapId = "standard_two_lane",
                name = "Standard Two-Lane (220u x 104u)",
                bounds = new MapBoundsDto { xMin = xMin, xMax = xMax, yMin = yMin, yMax = yMax },
                elevationConfig = elevCfg,
                elevationGrid = BuildElevationGrid(xMin, xMax, yMin, yMax, 1.0f, elevCfg, 6.0f),
                island = island,
                floorBoundary = floor,
                river = riverPts.ToArray(),
                walls = walls.ToArray(),
                lanes = lanes,
                towers = towers.ToArray(),
                gatePillars = pillars.ToArray(),
                bases = bases,
                camps = camps,
                objectives = objectives,
                trees = trees.ToArray(),
                bushes = bushes.ToArray(),
                wallHops = Array.Empty<WallHopSpecDto>(),
            };
        }

        private static ElevationGridDto BuildElevationGrid(
            float xMin, float xMax, float yMin, float yMax, float cellSize, ElevationConfigDto cfg, float riverHalfW)
        {
            int w = Mathf.RoundToInt((xMax - xMin) / cellSize);
            int h = Mathf.RoundToInt((yMax - yMin) / cellSize);
            var vals = new float[w * h];
            for (int r = 0; r < h; r++)
            {
                float wy = yMax - (r + 0.5f) * cellSize;
                for (int c = 0; c < w; c++)
                {
                    float wx = xMin + (c + 0.5f) * cellSize;
                    float ax = Mathf.Abs(wx);
                    float rDist = Mathf.Max(0f, Mathf.Abs(wx) - riverHalfW);
                    float rFac = Mathf.Clamp01(1f - rDist / Mathf.Max(0.5f, cfg.riverBankTransitionU));
                    float bFac = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((ax - cfg.baseRampXStart) / Mathf.Max(1f, cfg.baseRampXEnd - cfg.baseRampXStart)));
                    _ = wy;
                    vals[r * w + c] = cfg.mainElevation + cfg.riverElevation * rFac + cfg.baseElevation * bFac;
                }
            }
            return new ElevationGridDto { w = w, h = h, cellSize = cellSize, values = vals };
        }

        private static Vec2Dto[] MakeRoundedOctagon(float hx, float hy, float cut)
        {
            return new[]
            {
                V(-hx + cut, hy), V(hx - cut, hy), V(hx, hy - cut), V(hx, -hy + cut),
                V(hx - cut, -hy), V(-hx + cut, -hy), V(-hx, -hy + cut), V(-hx, hy - cut),
            };
        }

        private static void AddMirroredXWall(List<WallPolyDto> dst, string id, string tag, Vec2Dto[] bluePts)
        {
            dst.Add(new WallPolyDto { id = $"B_{id}", tag = tag, pts = bluePts });
            var red = new Vec2Dto[bluePts.Length];
            for (int i = 0; i < bluePts.Length; i++) red[i] = V(-bluePts[bluePts.Length - 1 - i].x, bluePts[bluePts.Length - 1 - i].y);
            dst.Add(new WallPolyDto { id = $"R_{id}", tag = tag, pts = red });
        }

        private static void AddMirroredXBushPair(List<BushPolyDto> dst, string baseId, string purpose, float x, float y, float r)
        {
            foreach (float sgn in new[] { -1f, 1f })
            {
                string side = sgn < 0f ? "B" : "R";
                dst.Add(new BushPolyDto { id = $"{side}_{baseId}_N", purpose = purpose, pts = MakeCapsule(sgn * x, y, 2.2f, r) });
                if (Mathf.Abs(y) > 0.5f)
                    dst.Add(new BushPolyDto { id = $"{side}_{baseId}_S", purpose = purpose, pts = MakeCapsule(sgn * x, -y, 2.2f, r) });
            }
        }

        private static Vec2Dto[] MakeCapsule(float cx, float cy, float hx, float hy) =>
            new[] { V(cx - hx, cy), V(cx - hx * 0.5f, cy + hy), V(cx + hx * 0.5f, cy + hy), V(cx + hx, cy), V(cx + hx * 0.5f, cy - hy), V(cx - hx * 0.5f, cy - hy) };

        private static Vec2Dto V(float x, float y) => new Vec2Dto { x = x, y = y };
        private static TowerSpecDto Tw(string id, string team, string lane, string tier, float x, float y) =>
            new TowerSpecDto { id = id, team = team, lane = lane, tier = tier, x = x, y = y };
        private static GatePillarSpecDto Gp(string id, string team, string lane, float x, float y, float r) =>
            new GatePillarSpecDto { id = id, team = team, lane = lane, x = x, y = y, r = r };
        private static CampSpecDto Camp(string id, string team, string zone, string q, string arch, float x, float y, float cr) =>
            new CampSpecDto { id = id, team = team, zone = zone, quadrant = q, archetype = arch, x = x, y = y, clearRadius = cr };
        private static ObjectiveSpecDto Obj(string id, string name, float x, float y, float r, string op, int sp, int resp) =>
            new ObjectiveSpecDto { id = id, name = name, x = x, y = y, radius = r, opens = op, spawn_s = sp, respawn_s = resp };
        private static TreeSpecDto Tr(string id, float x, float y, string role, bool cut) =>
            new TreeSpecDto { id = id, x = x, y = y, r = 0.78f, role = role, cuttable = cut };
    }
}
