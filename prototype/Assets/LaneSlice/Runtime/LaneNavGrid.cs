using System;
using System.Collections.Generic;
using UnityEngine;

namespace Moba.LaneSlice
{
    /// <summary>
    /// Fast dynamic grid navigator for multi-lane, polygon-walled maps (Sylvan Meridian V2, Standard 1L/2L).
    /// Supports dynamic tree destruction & regrowth, polygon cliff checks, bilinear elevation sampling,
    /// walkable bush containment, and binary min-heap A* + string-pull smoothing.
    /// </summary>
    public sealed class LaneNavGrid
    {
        private readonly float xMin;
        private readonly float xMax;
        private readonly float yMin;
        private readonly float yMax;
        private readonly float cellSize;
        private readonly int w;
        private readonly int h;

        private readonly bool[] outsideFloor; // Points outside playable floor island polygon
        private readonly bool[] wallBlocked;  // Perimeter/interior cliffs only (inside floor)
        private readonly bool[] staticBlocked; // outsideFloor | wallBlocked
        private readonly bool[] dynamicBlocked; // staticBlocked | currently alive trees & dynamic towers
        private readonly int[] treeCellCounts;
        private readonly int[] structCellCounts;
        private readonly int[] baseStructCellCounts;

        private readonly ElevationGridDto elevGrid;
        private readonly List<Vector2[]> wallPolys = new List<Vector2[]>();
        private readonly List<Rect> wallPolyBounds = new List<Rect>();
        private readonly Vector2[] floorPoly;
        private readonly Vector2[] riverPoly;
        private readonly List<DynamicTreeState> trees = new List<DynamicTreeState>();
        private readonly List<DynamicBushState> bushes = new List<DynamicBushState>();
        private readonly List<(Vector2 pos, float radius, bool active)> structures = new List<(Vector2, float, bool)>();

        // Preallocated A* buffers (zero per-call heap allocations in normal paths)
        private readonly float[] gCost;
        private readonly int[] parentCell;
        private readonly int[] seenStamp;
        private readonly int[] closedStamp;
        private readonly List<int> heapIndices = new List<int>(512);
        private readonly List<float> heapPriorities = new List<float>(512);
        private int currentSearchStamp = 1;

        public IReadOnlyList<DynamicTreeState> Trees => trees;
        public IReadOnlyList<DynamicBushState> Bushes => bushes;
        public IReadOnlyList<Vector2[]> WallPolys => wallPolys;
        public Vector2[] FloorPoly => floorPoly;
        public Vector2[] RiverPoly => riverPoly;
        public float HalfLength => 0.5f * (xMax - xMin);
        public float HalfWidth => 0.5f * (yMax - yMin);

        public LaneNavGrid(SylvanMapData data, float navCellSize = 1.0f)
        {
            xMin = data.bounds.xMin;
            xMax = data.bounds.xMax;
            yMin = data.bounds.yMin;
            yMax = data.bounds.yMax;
            cellSize = navCellSize;
            w = Mathf.Max(8, Mathf.RoundToInt((xMax - xMin) / cellSize));
            h = Mathf.Max(8, Mathf.RoundToInt((yMax - yMin) / cellSize));

            int count = w * h;
            outsideFloor = new bool[count];
            wallBlocked = new bool[count];
            staticBlocked = new bool[count];
            dynamicBlocked = new bool[count];
            treeCellCounts = new int[count];
            structCellCounts = new int[count];
            baseStructCellCounts = new int[count];
            gCost = new float[count];
            parentCell = new int[count];
            seenStamp = new int[count];
            closedStamp = new int[count];

            elevGrid = data.elevationGrid;
            floorPoly = LaneMapDefinition.ToVectorArray(data.floorBoundary);
            riverPoly = LaneMapDefinition.ToVectorArray(data.river);

            if (data.walls != null)
            {
                for (int i = 0; i < data.walls.Length; i++)
                {
                    Vector2[] pts = LaneMapDefinition.ToVectorArray(data.walls[i].pts);
                    wallPolys.Add(pts);
                    wallPolyBounds.Add(ComputeBounds(pts));
                }
            }

            // Rasterize static floor boundary + interior cliffs with unit margin
            var floorRect = ComputeBounds(floorPoly);
            var wallRects = new Rect[wallPolys.Count];
            for (int i = 0; i < wallPolys.Count; i++) wallRects[i] = ComputeBounds(wallPolys[i]);

            for (int cy = 0; cy < h; cy++)
            {
                float wy = yMin + (cy + 0.5f) * cellSize;
                for (int cx = 0; cx < w; cx++)
                {
                    float wx = xMin + (cx + 0.5f) * cellSize;
                    var p = new Vector2(wx, wy);
                    int idx = cy * w + cx;

                    bool insideFloor = floorRect.Contains(p) && PointInPolygon(p, floorPoly);
                    if (!insideFloor)
                    {
                        outsideFloor[idx] = true;
                        staticBlocked[idx] = true;
                        dynamicBlocked[idx] = true;
                        continue;
                    }

                    bool hitWall = false;
                    for (int wi = 0; wi < wallPolys.Count; wi++)
                    {
                        if (wallRects[wi].Contains(p) && PointInPolygon(p, wallPolys[wi]))
                        {
                            hitWall = true;
                            break;
                        }
                    }
                    if (!hitWall)
                    {
                        // Small padding so A* respects UnitRadius ~0.48u cleanly near cliff corners
                        hitWall = IsNearWallEdge(p, wallRects, 0.36f);
                    }
                    wallBlocked[idx] = hitWall;
                    staticBlocked[idx] = hitWall;
                    dynamicBlocked[idx] = hitWall;
                }
            }

            // Register bushes
            if (data.bushes != null)
            {
                for (int i = 0; i < data.bushes.Length; i++)
                {
                    Vector2[] bp = LaneMapDefinition.ToVectorArray(data.bushes[i].pts);
                    bushes.Add(new DynamicBushState
                    {
                        id = i + 1,
                        tagId = data.bushes[i].id,
                        purpose = data.bushes[i].purpose,
                        polygon = bp,
                        bounds = ComputeBounds(bp),
                    });
                }
            }

            // Register dynamic trees & mark nav cells
            if (data.trees != null)
            {
                for (int i = 0; i < data.trees.Length; i++)
                {
                    TreeSpecDto td = data.trees[i];
                    var st = new DynamicTreeState
                    {
                        id = i + 1,
                        tagId = td.id,
                        pos = new Vector2(td.x, td.y),
                        collisionRadius = LaneMap.TreeRadius,
                        visualRadius = td.r > 0f ? td.r : 0.78f,
                        alive = true,
                        cuttableShortcut = td.cuttable,
                        role = td.role,
                    };
                    trees.Add(st);
                    UpdateDiskObstacle(treeCellCounts, st.pos, st.collisionRadius + 0.34f, +1);
                }
            }

            // Register base static cores/barracks footprints (permanently impassable core/barracks pedestals)
            if (data.bases != null)
            {
                for (int i = 0; i < data.bases.Length; i++)
                {
                    AddPermanentDisk(data.bases[i].core.ToVec2(), 2.55f);
                    if (data.bases[i].barracks != null)
                    {
                        for (int b = 0; b < data.bases[i].barracks.Length; b++)
                            AddPermanentDisk(data.bases[i].barracks[b].ToVec2(), 1.40f);
                    }
                }
            }
            Array.Copy(structCellCounts, baseStructCellCounts, structCellCounts.Length);
        }

        public void ResetDynamicState()
        {
            structures.Clear();
            Array.Copy(baseStructCellCounts, structCellCounts, structCellCounts.Length);
            Array.Clear(treeCellCounts, 0, treeCellCounts.Length);
            for (int i = 0; i < trees.Count; i++)
            {
                DynamicTreeState tr = trees[i];
                tr.alive = true;
                tr.regrowthTimer = 0f;
                UpdateDiskObstacle(treeCellCounts, tr.pos, tr.collisionRadius + 0.34f, +1);
            }
            for (int i = 0; i < dynamicBlocked.Length; i++)
            {
                dynamicBlocked[i] = staticBlocked[i] || treeCellCounts[i] > 0 || structCellCounts[i] > 0;
            }
        }

        private void AddPermanentDisk(Vector2 center, float radius)
        {
            UpdateDiskObstacle(structCellCounts, center, radius + 0.34f, +1);
        }

        public int RegisterDynamicStructure(Vector2 pos, float radius)
        {
            int id = structures.Count;
            structures.Add((pos, radius, true));
            UpdateDiskObstacle(structCellCounts, pos, radius + 0.34f, +1);
            return id;
        }

        public void SetDynamicStructureActive(int structureNavId, bool active)
        {
            if (structureNavId < 0 || structureNavId >= structures.Count) return;
            var cur = structures[structureNavId];
            if (cur.active == active) return;
            structures[structureNavId] = (cur.pos, cur.radius, active);
            UpdateDiskObstacle(structCellCounts, cur.pos, cur.radius + 0.34f, active ? +1 : -1);
        }

        public bool DestroyTree(int treeId, float regrowthDuration)
        {
            for (int i = 0; i < trees.Count; i++)
            {
                DynamicTreeState tr = trees[i];
                if (tr.id != treeId || !tr.alive) continue;
                tr.alive = false;
                tr.regrowthTimer = Mathf.Max(1f, regrowthDuration);
                UpdateDiskObstacle(treeCellCounts, tr.pos, tr.collisionRadius + 0.34f, -1);
                return true;
            }
            return false;
        }

        public void TickTrees(float dt, Func<Vector2, float, bool> isAreaOccupiedByLivingUnit)
        {
            for (int i = 0; i < trees.Count; i++)
            {
                DynamicTreeState tr = trees[i];
                if (tr.alive) continue;
                tr.regrowthTimer -= dt;
                if (tr.regrowthTimer > 0f) continue;

                // Sec. 13: Delay regrowth cleanly whenever a living hero/minion/monster overlaps collision footprint
                if (isAreaOccupiedByLivingUnit != null && isAreaOccupiedByLivingUnit(tr.pos, tr.collisionRadius + LaneMap.UnitRadius + 0.1f))
                {
                    tr.regrowthTimer = 0.5f;
                    continue;
                }

                tr.alive = true;
                tr.regrowthTimer = 0f;
                UpdateDiskObstacle(treeCellCounts, tr.pos, tr.collisionRadius + 0.34f, +1);
            }
        }

        private void UpdateDiskObstacle(int[] counts, Vector2 center, float radius, int delta)
        {
            int x0 = Mathf.Max(0, Mathf.FloorToInt((center.x - radius - xMin) / cellSize));
            int x1 = Mathf.Min(w - 1, Mathf.CeilToInt((center.x + radius - xMin) / cellSize));
            int y0 = Mathf.Max(0, Mathf.FloorToInt((center.y - radius - yMin) / cellSize));
            int y1 = Mathf.Min(h - 1, Mathf.CeilToInt((center.y + radius - yMin) / cellSize));
            float rSq = radius * radius;
            for (int cy = y0; cy <= y1; cy++)
            {
                float wy = yMin + (cy + 0.5f) * cellSize;
                for (int cx = x0; cx <= x1; cx++)
                {
                    float wx = xMin + (cx + 0.5f) * cellSize;
                    float dx = wx - center.x;
                    float dy = wy - center.y;
                    if (dx * dx + dy * dy <= rSq)
                    {
                        int idx = cy * w + cx;
                        counts[idx] = Mathf.Max(0, counts[idx] + delta);
                        dynamicBlocked[idx] = staticBlocked[idx] || treeCellCounts[idx] > 0 || structCellCounts[idx] > 0;
                    }
                }
            }
        }

        public float SampleElevation(Vector2 pos)
        {
            if (elevGrid == null || elevGrid.values == null || elevGrid.w <= 1 || elevGrid.h <= 1)
                return 0f;

            float gx = (pos.x - xMin) / elevGrid.cellSize - 0.5f;
            float gy = (yMax - pos.y) / elevGrid.cellSize - 0.5f; // Top-down image row 0 at yMax
            int x0 = Mathf.Clamp(Mathf.FloorToInt(gx), 0, elevGrid.w - 2);
            int y0 = Mathf.Clamp(Mathf.FloorToInt(gy), 0, elevGrid.h - 2);
            float fx = Mathf.Clamp01(gx - x0);
            float fy = Mathf.Clamp01(gy - y0);

            float v00 = elevGrid.values[y0 * elevGrid.w + x0];
            float v10 = elevGrid.values[y0 * elevGrid.w + x0 + 1];
            float v01 = elevGrid.values[(y0 + 1) * elevGrid.w + x0];
            float v11 = elevGrid.values[(y0 + 1) * elevGrid.w + x0 + 1];
            return Mathf.Lerp(Mathf.Lerp(v00, v10, fx), Mathf.Lerp(v01, v11, fx), fy);
        }

        public bool IsInsideBush(Vector2 pos, out int bushId)
        {
            for (int i = 0; i < bushes.Count; i++)
            {
                DynamicBushState b = bushes[i];
                if (b.bounds.Contains(pos) && PointInPolygon(pos, b.polygon))
                {
                    bushId = b.id;
                    return true;
                }
            }
            bushId = 0;
            return false;
        }

        public bool IsInRiver(Vector2 pos) => riverPoly != null && riverPoly.Length >= 3 && PointInPolygon(pos, riverPoly);

        public bool IsInsideFloor(Vector2 pos)
        {
            if (pos.x < xMin + 0.5f || pos.x > xMax - 0.5f || pos.y < yMin + 0.5f || pos.y > yMax - 0.5f)
                return false;
            int cx = Mathf.Clamp(Mathf.FloorToInt((pos.x - xMin) / cellSize), 0, w - 1);
            int cy = Mathf.Clamp(Mathf.FloorToInt((pos.y - yMin) / cellSize), 0, h - 1);
            return !outsideFloor[cy * w + cx];
        }

        public bool IsWallCell(Vector2 pos)
        {
            if (pos.x < xMin + 0.5f || pos.x > xMax - 0.5f || pos.y < yMin + 0.5f || pos.y > yMax - 0.5f)
                return false;
            int cx = Mathf.Clamp(Mathf.FloorToInt((pos.x - xMin) / cellSize), 0, w - 1);
            int cy = Mathf.Clamp(Mathf.FloorToInt((pos.y - yMin) / cellSize), 0, h - 1);
            return wallBlocked[cy * w + cx];
        }

        public bool IsBlockedByTerrainOrTree(Vector2 pos)
        {
            int cx = Mathf.Clamp(Mathf.FloorToInt((pos.x - xMin) / cellSize), 0, w - 1);
            int cy = Mathf.Clamp(Mathf.FloorToInt((pos.y - yMin) / cellSize), 0, h - 1);
            return dynamicBlocked[cy * w + cx];
        }

        private bool IsCellBlocked(int idx, Vector2 worldPos, bool ignoreWallsAndTrees, Func<Vector2, bool> extraBlocked)
        {
            bool blocked = ignoreWallsAndTrees
                ? (outsideFloor[idx] || structCellCounts[idx] > 0)
                : dynamicBlocked[idx];
            if (blocked) return true;
            return extraBlocked != null && extraBlocked(worldPos);
        }

        public bool IsWalkable(Vector2 pos) => IsWalkable(pos, false, null);

        public bool IsStaticWalkable(Vector2 pos)
        {
            if (pos.x < xMin + 0.5f || pos.x > xMax - 0.5f || pos.y < yMin + 0.5f || pos.y > yMax - 0.5f)
                return false;
            int cx = Mathf.Clamp(Mathf.FloorToInt((pos.x - xMin) / cellSize), 0, w - 1);
            int cy = Mathf.Clamp(Mathf.FloorToInt((pos.y - yMin) / cellSize), 0, h - 1);
            return !staticBlocked[cy * w + cx];
        }

        public bool IsWalkable(Vector2 pos, bool ignoreWallsAndTrees, Func<Vector2, bool> extraBlocked)
        {
            if (pos.x < xMin + 0.5f || pos.x > xMax - 0.5f || pos.y < yMin + 0.5f || pos.y > yMax - 0.5f)
                return false;
            int cx = Mathf.Clamp(Mathf.FloorToInt((pos.x - xMin) / cellSize), 0, w - 1);
            int cy = Mathf.Clamp(Mathf.FloorToInt((pos.y - yMin) / cellSize), 0, h - 1);
            return !IsCellBlocked(cy * w + cx, pos, ignoreWallsAndTrees, extraBlocked);
        }

        public Vector2 ClampInsideBounds(Vector2 pos, float margin = 0.55f)
        {
            return new Vector2(
                Mathf.Clamp(pos.x, xMin + margin, xMax - margin),
                Mathf.Clamp(pos.y, yMin + margin, yMax - margin));
        }

        public Vector2 NearestWalkable(Vector2 pos) => NearestWalkable(pos, false, null);

        public Vector2 NearestWalkable(Vector2 pos, bool ignoreWallsAndTrees, Func<Vector2, bool> extraBlocked)
        {
            Vector2 c = ClampInsideBounds(pos);
            if (IsWalkable(c, ignoreWallsAndTrees, extraBlocked)) return c;
            for (int ring = 1; ring <= 14; ring++)
            {
                float r = ring * 0.65f;
                for (int i = 0; i < 16; i++)
                {
                    float ang = i * Mathf.PI * 2f / 16f;
                    Vector2 cand = ClampInsideBounds(c + new Vector2(Mathf.Cos(ang) * r, Mathf.Sin(ang) * r));
                    if (IsWalkable(cand, ignoreWallsAndTrees, extraBlocked)) return cand;
                }
            }
            for (int ring = 15; ring <= 30; ring++)
            {
                float r = ring * 0.85f;
                for (int i = 0; i < 16; i++)
                {
                    float ang = i * Mathf.PI * 2f / 16f;
                    Vector2 cand = ClampInsideBounds(c + new Vector2(Mathf.Cos(ang) * r, Mathf.Sin(ang) * r));
                    if (IsWalkable(cand, ignoreWallsAndTrees, extraBlocked)) return cand;
                }
            }
            return IsWalkable(Vector2.zero, ignoreWallsAndTrees, extraBlocked) ? Vector2.zero : c;
        }

        public Vector2 PushOut(Vector2 start, Vector2 delta) => PushOut(start, delta, false, null);

        public Vector2 PushOut(Vector2 start, Vector2 delta, bool ignoreWallsAndTrees, Func<Vector2, bool> extraBlocked)
        {
            float dist = delta.magnitude;
            if (dist < 0.0001f) return start;
            int steps = Mathf.Clamp(Mathf.CeilToInt(dist / 0.30f), 1, 160);
            Vector2 step = delta / steps;
            Vector2 cur = start;
            for (int i = 0; i < steps; i++)
            {
                Vector2 next = ClampInsideBounds(cur + step);
                if (IsWalkable(next, ignoreWallsAndTrees, extraBlocked))
                {
                    cur = next;
                    continue;
                }
                Vector2 tryX = ClampInsideBounds(new Vector2(next.x, cur.y));
                if (IsWalkable(tryX, ignoreWallsAndTrees, extraBlocked)) { cur = tryX; continue; }
                Vector2 tryY = ClampInsideBounds(new Vector2(cur.x, next.y));
                if (IsWalkable(tryY, ignoreWallsAndTrees, extraBlocked)) { cur = tryY; continue; }
                break;
            }
            return cur;
        }

        public bool HasLineOfSight(Vector2 a, Vector2 b) => HasLineOfSight(a, b, false, null);

        public bool HasLineOfSight(Vector2 a, Vector2 b, bool ignoreWallsAndTrees, Func<Vector2, bool> extraBlocked)
        {
            Vector2 d = b - a;
            float dist = d.magnitude;
            if (dist <= 0.1f) return IsWalkable(b, ignoreWallsAndTrees, extraBlocked);
            int samples = Mathf.CeilToInt(dist / (cellSize * 0.55f));
            for (int i = 1; i < samples; i++)
            {
                float t = (float)i / samples;
                if (!IsWalkable(a + d * t, ignoreWallsAndTrees, extraBlocked)) return false;
            }
            return true;
        }

        public bool IsVisionBlocked(Vector2 pos)
        {
            if (pos.x < xMin + 0.5f || pos.x > xMax - 0.5f || pos.y < yMin + 0.5f || pos.y > yMax - 0.5f)
                return true;
            int cx = Mathf.Clamp(Mathf.FloorToInt((pos.x - xMin) / cellSize), 0, w - 1);
            int cy = Mathf.Clamp(Mathf.FloorToInt((pos.y - yMin) / cellSize), 0, h - 1);
            int idx = cy * w + cx;
            return staticBlocked[idx] || treeCellCounts[idx] > 0;
        }

        public bool HasVisionLineOfSight(Vector2 a, Vector2 b)
        {
            Vector2 d = b - a;
            float dist = d.magnitude;
            if (dist <= 0.15f) return true;
            int samples = Mathf.CeilToInt(dist / (cellSize * 0.50f));
            for (int i = 1; i < samples; i++)
            {
                float t = (float)i / samples;
                if (IsVisionBlocked(a + d * t)) return false;
            }
            return true;
        }

        public struct WallJumpPlan
        {
            public int wallPolyIndex;
            public Vector2 originPos;
            public Vector2 entryEdgePos;
            public Vector2 landingPos;
            public Vector2 oppositeEdgePos;
            public Vector2 jumpDir;
            public float measuredThickness;
        }

        public int WallPolygonCount => wallPolys.Count;

        public bool IsInsideWallPolygon(int wallPolyIndex, Vector2 p)
        {
            if (wallPolyIndex < 0 || wallPolyIndex >= wallPolys.Count) return false;
            if (!wallPolyBounds[wallPolyIndex].Contains(p)) return false;
            return PointInPolygon(p, wallPolys[wallPolyIndex]);
        }

        public Vector2 ClosestPointOnWallPolygon(int wallPolyIndex, Vector2 p, out float dist)
        {
            dist = float.MaxValue;
            if (wallPolyIndex < 0 || wallPolyIndex >= wallPolys.Count) return p;
            Vector2[] wp = wallPolys[wallPolyIndex];
            if (wp == null || wp.Length == 0) return p;
            Vector2 best = wp[0];
            float bestSq = float.MaxValue;
            for (int k = 0; k < wp.Length; k++)
            {
                Vector2 a = wp[k];
                Vector2 b = wp[(k + 1) % wp.Length];
                Vector2 ab = b - a;
                float l2 = ab.sqrMagnitude;
                float t = l2 > 1e-6f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / l2) : 0f;
                Vector2 proj = a + t * ab;
                float dSq = (p - proj).sqrMagnitude;
                if (dSq < bestSq)
                {
                    bestSq = dSq;
                    best = proj;
                }
            }
            dist = Mathf.Sqrt(bestSq);
            return best;
        }

        public bool TryFindWallJump(
            Vector2 heroPos,
            Vector2 aimDir,
            float approachMaxDist,
            float maxWallThickness,
            float corridorWidth,
            Func<Vector2, bool> extraBlocked,
            out WallJumpPlan plan)
        {
            plan = default;
            if (wallPolys.Count == 0 || maxWallThickness <= 0.1f) return false;

            Vector2 normAim = aimDir.sqrMagnitude > 0.0001f ? aimDir.normalized : Vector2.right;

            // Gather all wall polygons within approach range of hero
            int aimHitWi = -1;
            float aimHitDist = float.MaxValue;
            int nearestWi = -1;
            float nearestEdgeDist = approachMaxDist + 0.001f;

            for (int wi = 0; wi < wallPolys.Count; wi++)
            {
                Rect wb = wallPolyBounds[wi];
                float pad = approachMaxDist + 0.5f;
                if (heroPos.x < wb.xMin - pad || heroPos.x > wb.xMax + pad ||
                    heroPos.y < wb.yMin - pad || heroPos.y > wb.yMax + pad)
                {
                    continue;
                }
                ClosestPointOnWallPolygon(wi, heroPos, out float edgeDist);
                if (edgeDist > approachMaxDist) continue;
                if (edgeDist < nearestEdgeDist)
                {
                    nearestEdgeDist = edgeDist;
                    nearestWi = wi;
                }

                float rayMax = approachMaxDist + 1.5f;
                for (float d = 0.15f; d <= rayMax; d += 0.20f)
                {
                    Vector2 rp = heroPos + normAim * d;
                    if (IsInsideWallPolygon(wi, rp) && d < aimHitDist)
                    {
                        aimHitDist = d;
                        aimHitWi = wi;
                        break;
                    }
                }
            }

            if (aimHitWi >= 0 && TryProbeWallJumpAlongDir(aimHitWi, heroPos, normAim, approachMaxDist, maxWallThickness, corridorWidth, extraBlocked, out plan))
            {
                return true;
            }
            if (nearestWi >= 0)
            {
                Vector2 edgePt = ClosestPointOnWallPolygon(nearestWi, heroPos, out _);
                Vector2 inwardDir = (edgePt - heroPos).sqrMagnitude > 0.0004f ? (edgePt - heroPos).normalized : normAim;
                if (TryProbeWallJumpAlongDir(nearestWi, heroPos, inwardDir, approachMaxDist, maxWallThickness, corridorWidth, extraBlocked, out plan))
                {
                    return true;
                }
                if (aimHitWi != nearestWi && TryProbeWallJumpAlongDir(nearestWi, heroPos, normAim, approachMaxDist, maxWallThickness, corridorWidth, extraBlocked, out plan))
                {
                    return true;
                }
            }
            return false;
        }

        private bool TryProbeWallJumpAlongDir(
            int wi,
            Vector2 heroPos,
            Vector2 dir,
            float approachMaxDist,
            float maxWallThickness,
            float corridorWidth,
            Func<Vector2, bool> extraBlocked,
            out WallJumpPlan plan)
        {
            plan = default;
            if (dir.sqrMagnitude < 0.0001f) return false;
            dir.Normalize();

            const float step = 0.15f;
            float maxMarch = approachMaxDist + maxWallThickness + 3.2f;
            bool enteredWall = false;
            bool exitedWall = false;
            float wallEntryDist = 0f;
            float wallExitDist = 0f;
            Vector2 entryPt = ClosestPointOnWallPolygon(wi, heroPos, out _);

            for (float d = step; d <= maxMarch; d += step)
            {
                Vector2 p = heroPos + dir * d;
                if (!IsInsideFloor(p)) return false;

                bool insideTarget = IsInsideWallPolygon(wi, p);
                for (int owi = 0; owi < wallPolys.Count; owi++)
                {
                    if (owi != wi && IsInsideWallPolygon(owi, p))
                    {
                        return false;
                    }
                }

                if (!enteredWall)
                {
                    if (d > approachMaxDist + 1.25f) return false;
                    if (insideTarget)
                    {
                        enteredWall = true;
                        wallEntryDist = d;
                        wallExitDist = d;
                        entryPt = ClosestPointOnWallPolygon(wi, p, out _);
                    }
                    continue;
                }

                if (!exitedWall)
                {
                    if (insideTarget)
                    {
                        wallExitDist = d;
                        if (wallExitDist - wallEntryDist > maxWallThickness + step) return false;
                    }
                    else
                    {
                        exitedWall = true;
                        float thickness = Mathf.Max(step, wallExitDist - wallEntryDist);
                        if (thickness > maxWallThickness) return false;
                    }
                }

                if (exitedWall)
                {
                    if (insideTarget) return false;
                    Vector2 oppEdge = ClosestPointOnWallPolygon(wi, p, out float edgeDist);
                    if (edgeDist > corridorWidth) return false;
                    if (IsWalkable(p, false, extraBlocked) && HasLandingClearance(p, extraBlocked))
                    {
                        Vector2 safeOrigin = IsWalkable(heroPos, false, extraBlocked)
                            ? heroPos
                            : NearestWalkable(heroPos, false, extraBlocked);
                        plan = new WallJumpPlan
                        {
                            wallPolyIndex = wi,
                            originPos = safeOrigin,
                            entryEdgePos = entryPt,
                            landingPos = p,
                            oppositeEdgePos = oppEdge,
                            jumpDir = dir,
                            measuredThickness = Mathf.Max(step, wallExitDist - wallEntryDist),
                        };
                        return true;
                    }
                }
            }
            return false;
        }

        private bool HasLandingClearance(Vector2 p, Func<Vector2, bool> extraBlocked)
        {
            for (int i = 0; i < 4; i++)
            {
                float ang = i * Mathf.PI * 0.5f;
                Vector2 probe = p + new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * 0.40f;
                if (IsWalkable(probe, false, extraBlocked)) return true;
            }
            return false;
        }

        public Vector2 FindSafeReturnSpot(
            int wallPolyIndex,
            Vector2 preferredOrigin,
            Vector2 currentAcrossPos,
            Func<Vector2, bool> extraBlocked)
        {
            Vector2 c = ClampInsideBounds(preferredOrigin);
            if (IsWalkable(c, false, extraBlocked) && !IsInsideWallPolygon(wallPolyIndex, c))
            {
                return c;
            }
            Vector2 origSideDir = (c - currentAcrossPos).sqrMagnitude > 0.0001f
                ? (c - currentAcrossPos).normalized
                : Vector2.zero;

            for (int pass = 0; pass < 2; pass++)
            {
                for (int ring = 1; ring <= 12; ring++)
                {
                    float r = ring * 0.55f;
                    for (int i = 0; i < 20; i++)
                    {
                        float ang = i * Mathf.PI * 2f / 20f;
                        Vector2 cand = ClampInsideBounds(c + new Vector2(Mathf.Cos(ang) * r, Mathf.Sin(ang) * r));
                        if (IsInsideWallPolygon(wallPolyIndex, cand)) continue;
                        if (pass == 0 && origSideDir.sqrMagnitude > 0.1f &&
                            Vector2.Distance(cand, currentAcrossPos) < 1.2f &&
                            Vector2.Dot(cand - c, origSideDir) < -0.25f)
                        {
                            continue;
                        }
                        if (IsWalkable(cand, false, extraBlocked)) return cand;
                    }
                }
            }
            return NearestWalkable(c, false, extraBlocked);
        }

        public Vector2 FindDynamicReturnSpot(
            int wallPolyIndex,
            Vector2 currentAcrossPos,
            Vector2 fallbackOriginPos,
            Vector2 initialJumpDir,
            float maxWallThickness,
            Func<Vector2, bool> extraBlocked)
        {
            if (wallPolyIndex < 0 || wallPolyIndex >= wallPolys.Count)
            {
                return NearestWalkable(fallbackOriginPos, false, extraBlocked);
            }

            Vector2 wallEdgePt = ClosestPointOnWallPolygon(wallPolyIndex, currentAcrossPos, out float edgeDist);
            Vector2 revInit = initialJumpDir.sqrMagnitude > 0.0001f ? -initialJumpDir.normalized : Vector2.left;
            Vector2 localDir = (wallEdgePt - currentAcrossPos).sqrMagnitude > 0.0001f
                ? (wallEdgePt - currentAcrossPos).normalized
                : revInit;

            float[] angleOffsets = { 0f, 12f, -12f, 24f, -24f, 36f, -36f, 48f, -48f, 60f, -60f };
            bool hasObstructedExit = false;
            Vector2 bestObstructedExit = Vector2.zero;

            for (int pass = 0; pass < 2; pass++)
            {
                int dirCount = pass == 0 ? angleOffsets.Length : 1;
                for (int ai = 0; ai < dirCount; ai++)
                {
                    Vector2 dir;
                    if (pass == 0)
                    {
                        float rad = angleOffsets[ai] * Mathf.Deg2Rad;
                        float cs = Mathf.Cos(rad);
                        float sn = Mathf.Sin(rad);
                        dir = new Vector2(localDir.x * cs - localDir.y * sn, localDir.x * sn + localDir.y * cs).normalized;
                    }
                    else
                    {
                        float dot = Mathf.Clamp(Vector2.Dot(localDir, revInit), -1f, 1f);
                        float angDeg = Mathf.Acos(dot) * Mathf.Rad2Deg;
                        if (angDeg <= 10f) continue;
                        dir = revInit;
                    }

                    if (TryProbeDynamicReturnRay(
                        wallPolyIndex, currentAcrossPos, dir, edgeDist, maxWallThickness, extraBlocked,
                        out Vector2 landSpot, out bool foundObstructed, out Vector2 exitEdge))
                    {
                        return landSpot;
                    }

                    if (!hasObstructedExit && foundObstructed)
                    {
                        hasObstructedExit = true;
                        bestObstructedExit = exitEdge;
                    }
                }
            }

            // Obstructed landing around wall exit: pick nearest walkable point that crosses the wall
            if (hasObstructedExit)
            {
                for (int ring = 1; ring <= 8; ring++)
                {
                    float r = ring * 0.50f;
                    for (int i = 0; i < 20; i++)
                    {
                        float ang = i * Mathf.PI * 2f / 20f;
                        Vector2 cand = ClampInsideBounds(bestObstructedExit + new Vector2(Mathf.Cos(ang) * r, Mathf.Sin(ang) * r));
                        if (IsInsideWallPolygon(wallPolyIndex, cand)) continue;
                        if (!IsWalkable(cand, false, extraBlocked) || !HasLandingClearance(cand, extraBlocked)) continue;
                        if (SegmentCrossesWallPolygon(wallPolyIndex, currentAcrossPos, cand)) return cand;
                    }
                }
            }

            // Corner/curved-tip fallback: interpolate along chord toward fallback origin and try perpendicular/return rays
            for (int s = 1; s <= 3; s++)
            {
                float frac = s * 0.25f;
                Vector2 shifted = Vector2.Lerp(currentAcrossPos, fallbackOriginPos, frac);
                Vector2 shiftDir = (fallbackOriginPos - shifted).sqrMagnitude > 0.01f
                    ? (fallbackOriginPos - shifted).normalized
                    : revInit;
                if (TryProbeDynamicReturnRay(
                    wallPolyIndex, shifted, shiftDir, edgeDist + 2.0f, maxWallThickness, extraBlocked,
                    out Vector2 slideSpot, out _, out _))
                {
                    return slideSpot;
                }
            }

            return FindSafeReturnSpot(wallPolyIndex, fallbackOriginPos, currentAcrossPos, extraBlocked);
        }

        private bool TryProbeDynamicReturnRay(
            int wallPolyIndex,
            Vector2 startPos,
            Vector2 dir,
            float edgeDist,
            float maxWallThickness,
            Func<Vector2, bool> extraBlocked,
            out Vector2 landingSpot,
            out bool foundObstructedExit,
            out Vector2 obstructedExitPt)
        {
            landingSpot = Vector2.zero;
            foundObstructedExit = false;
            obstructedExitPt = Vector2.zero;

            const float step = 0.15f;
            float maxMarch = Mathf.Max(6.0f, edgeDist + maxWallThickness + 4.5f);
            bool enteredWall = false;
            bool exitedWall = false;
            float wallEntryDist = 0f;

            for (float d = step; d <= maxMarch; d += step)
            {
                Vector2 p = startPos + dir * d;
                if (!IsInsideFloor(p)) return false;

                bool insideTarget = IsInsideWallPolygon(wallPolyIndex, p);
                for (int owi = 0; owi < wallPolys.Count; owi++)
                {
                    if (owi != wallPolyIndex && IsInsideWallPolygon(owi, p))
                    {
                        return false;
                    }
                }

                if (!enteredWall)
                {
                    if (d > Mathf.Max(4.2f, edgeDist + 2.0f)) return false;
                    if (insideTarget)
                    {
                        enteredWall = true;
                        wallEntryDist = d;
                    }
                    continue;
                }

                if (!exitedWall)
                {
                    if (insideTarget)
                    {
                        if (d - wallEntryDist > maxWallThickness + step) return false;
                    }
                    else
                    {
                        exitedWall = true;
                        if (!foundObstructedExit)
                        {
                            foundObstructedExit = true;
                            obstructedExitPt = p;
                        }
                    }
                }

                if (exitedWall)
                {
                    if (insideTarget) return false;
                    if (IsWalkable(p, false, extraBlocked) && HasLandingClearance(p, extraBlocked))
                    {
                        landingSpot = p;
                        return true;
                    }
                }
            }

            return false;
        }

        private bool SegmentCrossesWallPolygon(int wallPolyIndex, Vector2 a, Vector2 b)
        {
            Vector2 d = b - a;
            int samples = Mathf.Clamp(Mathf.CeilToInt(d.magnitude / 0.25f), 4, 48);
            for (int i = 1; i < samples; i++)
            {
                Vector2 pt = a + d * (i / (float)samples);
                if (IsInsideWallPolygon(wallPolyIndex, pt)) return true;
            }
            return false;
        }

        public bool IsWallSegmentCrossable(Vector2 from, Vector2 to, float maxWallThickness, out float wallThicknessU)
        {
            int samples = 64;
            int wallHits = 0;
            for (int i = 0; i <= samples; i++)
            {
                float t = (float)i / samples;
                Vector2 p = Vector2.Lerp(from, to, t);
                int cx = Mathf.Clamp(Mathf.FloorToInt((p.x - xMin) / cellSize), 0, w - 1);
                int cy = Mathf.Clamp(Mathf.FloorToInt((p.y - yMin) / cellSize), 0, h - 1);
                if (staticBlocked[cy * w + cx]) wallHits++;
            }
            wallThicknessU = Vector2.Distance(from, to) * (wallHits / (float)(samples + 1));
            return IsWalkable(from) && IsWalkable(to) && wallThicknessU <= maxWallThickness;
        }

        public bool TryFindRoute(Vector2 start, Vector2 dest, List<Vector2> outRoute)
            => TryFindRoute(start, dest, outRoute, false, null);

        public bool TryFindRoute(Vector2 start, Vector2 dest, List<Vector2> outRoute, bool ignoreWallsAndTrees, Func<Vector2, bool> extraBlocked)
        {
            outRoute.Clear();
            Vector2 sPos = NearestWalkable(start, ignoreWallsAndTrees, extraBlocked);
            Vector2 dPos = NearestWalkable(dest, ignoreWallsAndTrees, extraBlocked);

            if (HasLineOfSight(sPos, dPos, ignoreWallsAndTrees, extraBlocked))
            {
                outRoute.Add(sPos);
                outRoute.Add(dPos);
                return true;
            }

            int sx = Mathf.Clamp(Mathf.FloorToInt((sPos.x - xMin) / cellSize), 0, w - 1);
            int sy = Mathf.Clamp(Mathf.FloorToInt((sPos.y - yMin) / cellSize), 0, h - 1);
            int dx = Mathf.Clamp(Mathf.FloorToInt((dPos.x - xMin) / cellSize), 0, w - 1);
            int dy = Mathf.Clamp(Mathf.FloorToInt((dPos.y - yMin) / cellSize), 0, h - 1);
            int startIdx = sy * w + sx;
            int goalIdx = dy * w + dx;

            currentSearchStamp++;
            if (currentSearchStamp > 1000000)
            {
                Array.Clear(seenStamp, 0, seenStamp.Length);
                Array.Clear(closedStamp, 0, closedStamp.Length);
                currentSearchStamp = 1;
            }

            heapIndices.Clear();
            heapPriorities.Clear();
            seenStamp[startIdx] = currentSearchStamp;
            gCost[startIdx] = 0f;
            parentCell[startIdx] = -1;
            HeapPush(startIdx, Heuristic(sx, sy, dx, dy));

            bool found = false;
            int expanded = 0;
            const int maxExpansions = 32000;

            while (heapIndices.Count > 0 && expanded++ < maxExpansions)
            {
                int cur = HeapPop();
                if (cur == goalIdx) { found = true; break; }
                if (closedStamp[cur] == currentSearchStamp) continue;
                closedStamp[cur] = currentSearchStamp;

                int cx = cur % w;
                int cy = cur / w;
                float cg = gCost[cur];

                for (int oy = -1; oy <= 1; oy++)
                {
                    int ny = cy + oy;
                    if (ny < 0 || ny >= h) continue;
                    for (int ox = -1; ox <= 1; ox++)
                    {
                        if (ox == 0 && oy == 0) continue;
                        int nx = cx + ox;
                        if (nx < 0 || nx >= w) continue;
                        int nIdx = ny * w + nx;
                        if (closedStamp[nIdx] == currentSearchStamp) continue;
                        Vector2 nPos = new Vector2(xMin + (nx + 0.5f) * cellSize, yMin + (ny + 0.5f) * cellSize);
                        if (IsCellBlocked(nIdx, nPos, ignoreWallsAndTrees, extraBlocked)) continue;
                        if (ox != 0 && oy != 0)
                        {
                            Vector2 cPos1 = new Vector2(xMin + (nx + 0.5f) * cellSize, yMin + (cy + 0.5f) * cellSize);
                            Vector2 cPos2 = new Vector2(xMin + (cx + 0.5f) * cellSize, yMin + (ny + 0.5f) * cellSize);
                            if (IsCellBlocked(cy * w + nx, cPos1, ignoreWallsAndTrees, extraBlocked) ||
                                IsCellBlocked(ny * w + cx, cPos2, ignoreWallsAndTrees, extraBlocked))
                                continue;
                        }

                        float stepCost = (ox != 0 && oy != 0) ? 1.4142135f * cellSize : cellSize;
                        float ng = cg + stepCost;
                        if (seenStamp[nIdx] != currentSearchStamp || ng < gCost[nIdx])
                        {
                            seenStamp[nIdx] = currentSearchStamp;
                            gCost[nIdx] = ng;
                            parentCell[nIdx] = cur;
                            HeapPush(nIdx, ng + Heuristic(nx, ny, dx, dy));
                        }
                    }
                }
            }

            if (!found) return false;

            // Backtrack + Line-of-sight string pull smoothing
            var raw = new List<Vector2>(64);
            int trace = goalIdx;
            while (trace >= 0)
            {
                int tx = trace % w;
                int ty = trace / w;
                raw.Add(new Vector2(xMin + (tx + 0.5f) * cellSize, yMin + (ty + 0.5f) * cellSize));
                trace = parentCell[trace];
            }
            raw.Reverse();
            raw[0] = sPos;
            raw[raw.Count - 1] = dPos;

            outRoute.Add(raw[0]);
            int anchor = 0;
            while (anchor < raw.Count - 1)
            {
                int farthest = anchor + 1;
                for (int cand = raw.Count - 1; cand > anchor + 1; cand--)
                {
                    if (HasLineOfSight(raw[anchor], raw[cand], ignoreWallsAndTrees, extraBlocked))
                    {
                        farthest = cand;
                        break;
                    }
                }
                outRoute.Add(raw[farthest]);
                anchor = farthest;
            }
            return true;
        }

        private float Heuristic(int x0, int y0, int x1, int y1)
        {
            float dx = Mathf.Abs(x1 - x0);
            float dy = Mathf.Abs(y1 - y0);
            return cellSize * (Mathf.Max(dx, dy) + 0.4142135f * Mathf.Min(dx, dy));
        }

        private void HeapPush(int idx, float prio)
        {
            heapIndices.Add(idx);
            heapPriorities.Add(prio);
            int c = heapIndices.Count - 1;
            while (c > 0)
            {
                int p = (c - 1) >> 1;
                if (heapPriorities[c] >= heapPriorities[p]) break;
                (heapIndices[c], heapIndices[p]) = (heapIndices[p], heapIndices[c]);
                (heapPriorities[c], heapPriorities[p]) = (heapPriorities[p], heapPriorities[c]);
                c = p;
            }
        }

        private int HeapPop()
        {
            int top = heapIndices[0];
            int last = heapIndices.Count - 1;
            heapIndices[0] = heapIndices[last];
            heapPriorities[0] = heapPriorities[last];
            heapIndices.RemoveAt(last);
            heapPriorities.RemoveAt(last);
            int c = 0;
            while (true)
            {
                int l = c * 2 + 1;
                if (l >= heapIndices.Count) break;
                int r = l + 1;
                int s = (r < heapIndices.Count && heapPriorities[r] < heapPriorities[l]) ? r : l;
                if (heapPriorities[c] <= heapPriorities[s]) break;
                (heapIndices[c], heapIndices[s]) = (heapIndices[s], heapIndices[c]);
                (heapPriorities[c], heapPriorities[s]) = (heapPriorities[s], heapPriorities[c]);
                c = s;
            }
            return top;
        }

        private static Rect ComputeBounds(Vector2[] poly)
        {
            if (poly == null || poly.Length == 0) return new Rect();
            float minX = poly[0].x, maxX = poly[0].x, minY = poly[0].y, maxY = poly[0].y;
            for (int i = 1; i < poly.Length; i++)
            {
                if (poly[i].x < minX) minX = poly[i].x;
                if (poly[i].x > maxX) maxX = poly[i].x;
                if (poly[i].y < minY) minY = poly[i].y;
                if (poly[i].y > maxY) maxY = poly[i].y;
            }
            return Rect.MinMaxRect(minX - 1.5f, minY - 1.5f, maxX + 1.5f, maxY + 1.5f);
        }

        private bool IsNearWallEdge(Vector2 p, Rect[] rects, float pad)
        {
            for (int wi = 0; wi < wallPolys.Count; wi++)
            {
                if (!rects[wi].Contains(p)) continue;
                Vector2[] wp = wallPolys[wi];
                for (int k = 0; k < wp.Length; k++)
                {
                    Vector2 a = wp[k];
                    Vector2 b = wp[(k + 1) % wp.Length];
                    if (DistPointToSegSq(p, a, b) <= pad * pad) return true;
                }
            }
            return false;
        }

        private static float DistPointToSegSq(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float l2 = ab.sqrMagnitude;
            if (l2 < 1e-6f) return (p - a).sqrMagnitude;
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / l2);
            Vector2 proj = a + t * ab;
            return (p - proj).sqrMagnitude;
        }

        public static bool PointInPolygon(Vector2 p, Vector2[] poly)
        {
            bool inside = false;
            int n = poly.Length;
            for (int i = 0, j = n - 1; i < n; j = i++)
            {
                Vector2 a = poly[i];
                Vector2 b = poly[j];
                if (((a.y > p.y) != (b.y > p.y)) && (p.x < (b.x - a.x) * (p.y - a.y) / ((b.y - a.y) + 1e-9f) + a.x))
                    inside = !inside;
            }
            return inside;
        }
    }
}
