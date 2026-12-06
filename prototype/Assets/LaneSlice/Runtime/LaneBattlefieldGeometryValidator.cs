using System;
using System.Collections.Generic;
using UnityEngine;

namespace Moba.LaneSlice
{
    public sealed class BattlefieldGeometryReport
    {
        public readonly List<string> errors = new List<string>();
        public readonly List<string> warnings = new List<string>();
        public float minWallGapU = float.MaxValue;
        public float minWallToRoadU = float.MaxValue;
        public float minTreeToWallU = float.MaxValue;
        public float minBushElevation = float.MaxValue;
        public int riverVerticesOutsideFloor;
        public float elevationSymmetryDiff;
    }

    /// <summary>
    /// Pure-runtime geometric invariant validator for Sylvan Meridian V2 (and baseline non-Sylvan maps).
    /// Compiles identically in Unity and headless .NET 9 MobaSimCli.
    /// </summary>
    public static class LaneBattlefieldGeometryValidator
    {
        public static BattlefieldGeometryReport Validate(LaneMap map)
        {
            var report = new BattlefieldGeometryReport();
            if (map == null)
            {
                report.errors.Add("LaneMap is null.");
                return report;
            }

            if (!map.UsesGridNav || map.SylvanData == null)
            {
                if (map.HalfLength <= 1f || map.HalfWidth <= 1f)
                {
                    report.errors.Add($"Invalid non-Sylvan bounds: ({map.HalfLength}, {map.HalfWidth}).");
                }
                if (!map.IsWalkable(map.FountainPos(LaneTeam.Blue)) || !map.IsWalkable(map.FountainPos(LaneTeam.Red)))
                {
                    report.errors.Add("Fountain position is not walkable.");
                }
                return report;
            }

            SylvanMapData data = map.SylvanData;
            LaneNavGrid nav = map.NavGrid;
            if (nav == null || data.floorBoundary == null || data.floorBoundary.Length < 3)
            {
                report.errors.Add("Sylvan map is missing NavGrid or floorBoundary.");
                return report;
            }

            Vector2[] floorPts = LaneMapDefinition.ToVectorArray(data.floorBoundary);
            var wallPolys = new List<(string id, Vector2[] pts)>(data.walls != null ? data.walls.Length : 0);
            if (data.walls != null)
            {
                for (int i = 0; i < data.walls.Length; i++)
                {
                    WallPolyDto w = data.walls[i];
                    if (w?.pts == null || w.pts.Length < 3) continue;
                    wallPolys.Add((w.id ?? $"W{i}", LaneMapDefinition.ToVectorArray(w.pts)));
                }
            }

            // 1. Wall-to-wall minimum clearance >= 1.85u (prevents impassable pinches and seam collisions)
            for (int i = 0; i < wallPolys.Count; i++)
            {
                for (int j = i + 1; j < wallPolys.Count; j++)
                {
                    float d = PolyToPolyDist(wallPolys[i].pts, wallPolys[j].pts);
                    if (d < report.minWallGapU) report.minWallGapU = d;
                    if (d < 1.85f)
                    {
                        report.errors.Add($"Wall pinch/overlap: {wallPolys[i].id} <-> {wallPolys[j].id} gap={d:0.000}u (< 1.85u).");
                    }
                }
            }

            // 2. Walls must remain clear of paved lane curbs (Mid >= 4.05u, Top/Bot >= 4.45u)
            var lanePts = new List<(string name, Vector2[] pts, float curbHalfW)>();
            if (data.lanes != null)
            {
                for (int i = 0; i < data.lanes.Length; i++)
                {
                    LanePolylineDto ln = data.lanes[i];
                    if (ln?.pts == null || ln.pts.Length < 2) continue;
                    float hw = ln.name == "Mid" ? 3.45f : 3.85f;
                    float curb = hw + 0.65f;
                    lanePts.Add((ln.name, LaneMapDefinition.ToVectorArray(ln.pts), curb));
                }
            }

            for (int wi = 0; wi < wallPolys.Count; wi++)
            {
                Vector2[] wp = wallPolys[wi].pts;
                for (int li = 0; li < lanePts.Count; li++)
                {
                    float minD = float.MaxValue;
                    for (int vi = 0; vi < wp.Length; vi++)
                    {
                        float d = PolylineDist(wp[vi], lanePts[li].pts);
                        if (d < minD) minD = d;
                    }
                    if (minD < report.minWallToRoadU) report.minWallToRoadU = minD;
                    float minReq = lanePts[li].name == "Mid" ? 4.05f : 4.45f;
                    if (minD < minReq)
                    {
                        report.errors.Add($"Wall {wallPolys[wi].id} overlaps {lanePts[li].name} curb: minD={minD:0.000}u (< {minReq:0.00}u).");
                    }
                }
            }

            // 3. Trees: inside floorBoundary, >= 0.85u from walls, outside lane curb + visual radius (curb + 0.70u)
            if (data.trees != null)
            {
                for (int ti = 0; ti < data.trees.Length; ti++)
                {
                    TreeSpecDto tr = data.trees[ti];
                    Vector2 p = new Vector2(tr.x, tr.y);
                    if (!IsPointInPolygon(p, floorPts))
                    {
                        report.errors.Add($"Tree {tr.id} at {p} lies outside floorBoundary.");
                    }
                    for (int wi = 0; wi < wallPolys.Count; wi++)
                    {
                        if (IsPointInPolygon(p, wallPolys[wi].pts))
                        {
                            report.errors.Add($"Tree {tr.id} at {p} lies INSIDE wall {wallPolys[wi].id}.");
                            report.minTreeToWallU = 0f;
                        }
                        else
                        {
                            float d = PointToPolygonEdgeDist(p, wallPolys[wi].pts);
                            if (d < report.minTreeToWallU) report.minTreeToWallU = d;
                            if (d < 0.85f)
                            {
                                report.errors.Add($"Tree {tr.id} at {p} clips wall {wallPolys[wi].id}: {d:0.000}u (< 0.85u).");
                            }
                        }
                    }
                    for (int li = 0; li < lanePts.Count; li++)
                    {
                        float d = PolylineDist(p, lanePts[li].pts);
                        float req = lanePts[li].curbHalfW + 0.70f;
                        if (d < req)
                        {
                            report.errors.Add($"Tree {tr.id} at {p} encroaches on {lanePts[li].name} road/curb: {d:0.000}u (< {req:0.00}u).");
                        }
                    }
                }
            }

            // 4. Bushes: non-self-intersecting, inside floorBoundary, dry above waterY + 0.02u, >= 0.50u from walls
            float waterY = (data.elevationConfig != null ? data.elevationConfig.riverElevation : -0.75f) + 0.36f;
            if (data.bushes != null)
            {
                for (int bi = 0; bi < data.bushes.Length; bi++)
                {
                    BushPolyDto b = data.bushes[bi];
                    if (b?.pts == null || b.pts.Length < 3)
                    {
                        report.errors.Add($"Bush #{bi} is degenerate.");
                        continue;
                    }
                    Vector2[] bp = LaneMapDefinition.ToVectorArray(b.pts);
                    if (HasSelfIntersection(bp))
                    {
                        report.errors.Add($"Bush {b.id} has self-intersecting polygon edges.");
                    }
                    for (int vi = 0; vi < bp.Length; vi++)
                    {
                        if (!IsPointInPolygon(bp[vi], floorPts))
                        {
                            report.errors.Add($"Bush {b.id} vertex {bp[vi]} lies outside floorBoundary.");
                            break;
                        }
                        float ev = map.SampleElevation(bp[vi]);
                        if (ev < report.minBushElevation) report.minBushElevation = ev;
                        if (ev <= waterY + 0.02f)
                        {
                            report.errors.Add($"Bush {b.id} submerged near water: elev={ev:0.000} <= {waterY + 0.02f:0.000}.");
                            break;
                        }
                    }
                    for (int wi = 0; wi < wallPolys.Count; wi++)
                    {
                        float d = PolyToPolyDist(bp, wallPolys[wi].pts);
                        if (d < 0.50f)
                        {
                            report.errors.Add($"Bush {b.id} clips wall {wallPolys[wi].id}: {d:0.000}u (< 0.50u).");
                        }
                    }
                }
            }

            // 5. River vertices 100% inside floorBoundary
            if (data.river != null)
            {
                for (int i = 0; i < data.river.Length; i++)
                {
                    Vector2 rp = data.river[i].ToVec2();
                    if (!IsPointInPolygon(rp, floorPts))
                    {
                        report.riverVerticesOutsideFloor++;
                    }
                }
                if (report.riverVerticesOutsideFloor > 0)
                {
                    report.errors.Add($"River has {report.riverVerticesOutsideFloor} vertices outside floorBoundary.");
                }
            }

            // 6. Elevation symmetry between Blue (-x) and Red (+x) bases
            float d1 = Mathf.Abs(map.SampleElevation(new Vector2(-92f, 0f)) - map.SampleElevation(new Vector2(92f, 0f)));
            float d2 = Mathf.Abs(map.SampleElevation(new Vector2(-100f, 20f)) - map.SampleElevation(new Vector2(100f, 20f)));
            report.elevationSymmetryDiff = Mathf.Max(d1, d2);
            if (report.elevationSymmetryDiff > 0.02f)
            {
                report.errors.Add($"Elevation symmetry mismatch across bases: diff={report.elevationSymmetryDiff:0.000} (> 0.020).");
            }

            // 7. Landmark reachability from Blue and Red fountains on NavGrid
            var route = new List<Vector2>(64);
            Vector2 blueFtn = map.FountainPos(LaneTeam.Blue);
            Vector2 redFtn = map.FountainPos(LaneTeam.Red);
            if (data.towers != null)
            {
                for (int i = 0; i < data.towers.Length; i++)
                {
                    Vector2 p = new Vector2(data.towers[i].x, data.towers[i].y);
                    if (!nav.TryFindRoute(blueFtn, p, route))
                    {
                        report.errors.Add($"Tower {data.towers[i].id} unreachable from Blue fountain.");
                    }
                }
            }
            if (data.camps != null)
            {
                for (int i = 0; i < data.camps.Length; i++)
                {
                    Vector2 p = new Vector2(data.camps[i].x, data.camps[i].y);
                    if (!nav.TryFindRoute(blueFtn, p, route) || !nav.TryFindRoute(redFtn, p, route))
                    {
                        report.errors.Add($"Camp {data.camps[i].id} unreachable from one or both fountains.");
                    }
                }
            }
            if (data.objectives != null)
            {
                for (int i = 0; i < data.objectives.Length; i++)
                {
                    Vector2 p = new Vector2(data.objectives[i].x, data.objectives[i].y);
                    if (!nav.TryFindRoute(blueFtn, p, route) || !nav.TryFindRoute(redFtn, p, route))
                    {
                        report.errors.Add($"Objective {data.objectives[i].id} unreachable from one or both fountains.");
                    }
                }
            }

            return report;
        }

        private static bool HasSelfIntersection(Vector2[] pts)
        {
            int n = pts.Length;
            for (int i = 0; i < n; i++)
            {
                Vector2 a = pts[i];
                Vector2 b = pts[(i + 1) % n];
                for (int j = i + 2; j < n; j++)
                {
                    if (i == 0 && j == n - 1) continue;
                    Vector2 c = pts[j];
                    Vector2 d = pts[(j + 1) % n];
                    if (SegmentsIntersectProper(a, b, c, d)) return true;
                }
            }
            return false;
        }

        private static bool SegmentsIntersectProper(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
        {
            float c1 = Cross(b - a, c - a);
            float c2 = Cross(b - a, d - a);
            float c3 = Cross(d - c, a - c);
            float c4 = Cross(d - c, b - c);
            return ((c1 > 1e-5f && c2 < -1e-5f) || (c1 < -1e-5f && c2 > 1e-5f))
                && ((c3 > 1e-5f && c4 < -1e-5f) || (c3 < -1e-5f && c4 > 1e-5f));
        }

        private static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;

        private static float PolyToPolyDist(Vector2[] a, Vector2[] b)
        {
            for (int i = 0; i < b.Length; i++)
            {
                if (IsPointInPolygon(b[i], a)) return 0f;
            }
            for (int i = 0; i < a.Length; i++)
            {
                if (IsPointInPolygon(a[i], b)) return 0f;
            }
            float best = float.MaxValue;
            for (int i = 0; i < a.Length; i++)
            {
                float d = PointToPolygonEdgeDist(a[i], b);
                if (d < best) best = d;
            }
            for (int i = 0; i < b.Length; i++)
            {
                float d = PointToPolygonEdgeDist(b[i], a);
                if (d < best) best = d;
            }
            return best;
        }

        private static float PolylineDist(Vector2 p, Vector2[] pts)
        {
            float bestSq = float.MaxValue;
            for (int i = 0; i < pts.Length - 1; i++)
            {
                float dSq = SegmentDistSq(p, pts[i], pts[i + 1]);
                if (dSq < bestSq) bestSq = dSq;
            }
            return Mathf.Sqrt(bestSq);
        }

        private static float PointToPolygonEdgeDist(Vector2 p, Vector2[] poly)
        {
            float bestSq = float.MaxValue;
            int n = poly.Length;
            for (int i = 0; i < n; i++)
            {
                float dSq = SegmentDistSq(p, poly[i], poly[(i + 1) % n]);
                if (dSq < bestSq) bestSq = dSq;
            }
            return Mathf.Sqrt(bestSq);
        }

        private static float SegmentDistSq(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float l2 = ab.sqrMagnitude;
            float t = l2 > 1e-6f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / l2) : 0f;
            return (p - (a + t * ab)).sqrMagnitude;
        }

        private static bool IsPointInPolygon(Vector2 p, Vector2[] poly)
        {
            bool inside = false;
            int n = poly.Length;
            for (int i = 0, j = n - 1; i < n; j = i++)
            {
                Vector2 a = poly[i];
                Vector2 b = poly[j];
                if (((a.y > p.y) != (b.y > p.y)) &&
                    (p.x < (b.x - a.x) * (p.y - a.y) / ((b.y - a.y) != 0f ? (b.y - a.y) : 1e-6f) + a.x))
                {
                    inside = !inside;
                }
            }
            return inside;
        }
    }
}
