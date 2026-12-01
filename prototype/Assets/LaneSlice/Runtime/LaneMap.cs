using System;
using System.Collections.Generic;
using Moba.MovementLab;
using UnityEngine;

namespace Moba.LaneSlice
{
    /// <summary>
    /// Unified battlefield geometry and navigation adapter.
    /// Runs exact WoodlandLane MovementCourse visibility graphs in QuickTesting_WoodlandLane mode,
    /// and dynamic LaneNavGrid (irregular walls, elevation, bushes, destructible/regrowing trees) on Standard maps.
    /// </summary>
    public sealed class LaneMap
    {
        public const float TreeRadius = 0.56f;
        public const float UnitRadius = 0.48f;

        private readonly LaneTuning tuning;
        private readonly Vector2[] staticTrees;
        private MovementCourse courseAllStructures;
        private MovementCourse courseNoBlueTower;
        private MovementCourse courseNoRedTower;
        private MovementCourse courseNoTowers;

        private readonly SylvanMapData sylvanData;
        private readonly LaneNavGrid navGrid;
        private readonly List<Vector2> gridRouteScratch = new List<Vector2>(64);

        public float HalfLength => navGrid != null ? navGrid.HalfLength : tuning.laneHalfLength;
        public float HalfWidth => navGrid != null ? navGrid.HalfWidth : tuning.laneHalfWidth;
        public bool UsesGridNav => navGrid != null;
        public LaneNavGrid NavGrid => navGrid;
        public SylvanMapData SylvanData => sylvanData;
        public IReadOnlyList<Vector2> Trees => staticTrees;

        public LaneMap(LaneTuning tuning)
        {
            this.tuning = tuning;
            if (tuning.isStandardMode || tuning.matchMode == MatchModeId.SylvanMeridian_6v6)
            {
                sylvanData = LaneMapDefinition.LoadMapForMode(tuning.matchMode);
                navGrid = new LaneNavGrid(sylvanData, 1.0f);
                var dyn = navGrid.Trees;
                staticTrees = new Vector2[dyn.Count];
                for (int i = 0; i < dyn.Count; i++) staticTrees[i] = dyn[i].pos;
            }
            else
            {
                staticTrees = BuildSymmetricTrees();
                RebuildCourses();
            }
        }

        public LaneMap(SylvanMapData customData, LaneTuning tuning)
        {
            this.tuning = tuning ?? new LaneTuning();
            if (customData != null)
            {
                sylvanData = customData;
                navGrid = new LaneNavGrid(customData, 1.0f);
                var dyn = navGrid.Trees;
                staticTrees = new Vector2[dyn.Count];
                for (int i = 0; i < dyn.Count; i++) staticTrees[i] = dyn[i].pos;
            }
            else
            {
                staticTrees = BuildSymmetricTrees();
                RebuildCourses();
            }
        }

        public Vector2 FountainPos(LaneTeam team)
        {
            if (sylvanData != null && sylvanData.bases != null)
            {
                string want = team == LaneTeam.Blue ? "Blue" : "Red";
                for (int i = 0; i < sylvanData.bases.Length; i++)
                {
                    if (sylvanData.bases[i].team == want) return sylvanData.bases[i].fountain.ToVec2();
                }
            }
            return team == LaneTeam.Blue ? tuning.blueFountainPos : tuning.redFountainPos;
        }

        public Vector2 SpawnPos(LaneTeam team)
        {
            if (sylvanData != null && sylvanData.bases != null)
            {
                Vector2 f = FountainPos(team);
                return team == LaneTeam.Blue ? f + new Vector2(2.0f, 0f) : f - new Vector2(2.0f, 0f);
            }
            return team == LaneTeam.Blue ? tuning.blueSpawnPos : tuning.redSpawnPos;
        }

        public Vector2 TowerPos(LaneTeam team) =>
            team == LaneTeam.Blue ? tuning.blueTowerPos : tuning.redTowerPos;

        public bool IsInFountain(LaneTeam team, Vector2 pos)
        {
            return (pos - FountainPos(team)).sqrMagnitude <= tuning.fountainRadius * tuning.fountainRadius;
        }

        public float SampleElevation(Vector2 pos) => navGrid != null ? navGrid.SampleElevation(pos) : 0f;

        public bool IsInsideBush(Vector2 pos, out int bushId)
        {
            if (navGrid != null) return navGrid.IsInsideBush(pos, out bushId);
            bushId = 0;
            return false;
        }

        public bool IsInRiver(Vector2 pos) => navGrid != null && navGrid.IsInRiver(pos);

        public MovementCourse CourseFor(bool blueTowerAlive, bool redTowerAlive)
        {
            if (navGrid != null) return null;
            if (blueTowerAlive && redTowerAlive) return courseAllStructures;
            if (!blueTowerAlive && redTowerAlive) return courseNoBlueTower;
            if (blueTowerAlive && !redTowerAlive) return courseNoRedTower;
            return courseNoTowers;
        }

        public Vector2 ClampInsideLane(Vector2 point, float margin = 0.55f)
        {
            if (navGrid != null) return navGrid.ClampInsideBounds(point, margin);
            float maxX = Mathf.Max(1f, tuning.laneHalfLength - margin);
            float maxZ = Mathf.Max(1f, tuning.laneHalfWidth - margin);
            return new Vector2(
                Mathf.Clamp(point.x, -maxX, maxX),
                Mathf.Clamp(point.y, -maxZ, maxZ));
        }

        public bool IsWalkable(Vector2 point, bool blueTowerAlive = true, bool redTowerAlive = true)
            => IsWalkable(point, blueTowerAlive, redTowerAlive, null);

        public bool IsWalkable(Vector2 point, bool blueTowerAlive, bool redTowerAlive, Func<Vector2, bool> extraBlocked)
        {
            if (navGrid != null) return navGrid.IsWalkable(point, false, extraBlocked);
            if (!CourseFor(blueTowerAlive, redTowerAlive).IsWalkable(point)) return false;
            return extraBlocked == null || !extraBlocked(point);
        }

        public Vector2 NearestWalkable(Vector2 point, bool blueTowerAlive = true, bool redTowerAlive = true)
            => NearestWalkable(point, blueTowerAlive, redTowerAlive, null);

        public Vector2 NearestWalkable(Vector2 point, bool blueTowerAlive, bool redTowerAlive, Func<Vector2, bool> extraBlocked)
        {
            if (navGrid != null) return navGrid.NearestWalkable(point, false, extraBlocked);

            Vector2 clamped = ClampInsideLane(point);
            if (IsWalkable(clamped, blueTowerAlive, redTowerAlive, extraBlocked)) return clamped;

            for (int rStep = 1; rStep <= 10; rStep++)
            {
                float r = rStep * 0.42f;
                for (int i = 0; i < 16; i++)
                {
                    float rad = i * Mathf.PI * 2f / 16f;
                    Vector2 candidate = ClampInsideLane(clamped + new Vector2(Mathf.Cos(rad) * r, Mathf.Sin(rad) * r));
                    if (IsWalkable(candidate, blueTowerAlive, redTowerAlive, extraBlocked)) return candidate;
                }
            }
            return Vector2.zero;
        }

        public Vector2 PushOut(Vector2 start, Vector2 delta, bool blueTowerAlive = true, bool redTowerAlive = true)
            => PushOut(start, delta, blueTowerAlive, redTowerAlive, null);

        public Vector2 PushOut(Vector2 start, Vector2 delta, bool blueTowerAlive, bool redTowerAlive, Func<Vector2, bool> extraBlocked)
        {
            if (navGrid != null) return navGrid.PushOut(start, delta, false, extraBlocked);

            float dist = delta.magnitude;
            if (dist < 0.0001f) return start;
            int steps = Mathf.Clamp(Mathf.CeilToInt(dist / 0.25f), 1, 160);
            Vector2 step = delta / steps;
            Vector2 cur = start;

            for (int i = 0; i < steps; i++)
            {
                Vector2 next = ClampInsideLane(cur + step);
                if (IsWalkable(next, blueTowerAlive, redTowerAlive, extraBlocked))
                {
                    cur = next;
                }
                else
                {
                    Vector2 tryX = ClampInsideLane(new Vector2(next.x, cur.y));
                    if (IsWalkable(tryX, blueTowerAlive, redTowerAlive, extraBlocked))
                    {
                        cur = tryX;
                        continue;
                    }
                    Vector2 tryY = ClampInsideLane(new Vector2(cur.x, next.y));
                    if (IsWalkable(tryY, blueTowerAlive, redTowerAlive, extraBlocked))
                    {
                        cur = tryY;
                        continue;
                    }
                    break;
                }
            }
            return cur;
        }

        public bool TryFindRoute(Vector2 start, Vector2 dest, bool blueTowerAlive, bool redTowerAlive, List<Vector2> route)
            => TryFindRoute(start, dest, blueTowerAlive, redTowerAlive, route, null);

        public bool TryFindRoute(Vector2 start, Vector2 dest, bool blueTowerAlive, bool redTowerAlive, List<Vector2> route, Func<Vector2, bool> extraBlocked)
        {
            if (navGrid != null) return navGrid.TryFindRoute(start, dest, route, false, extraBlocked);
            Vector2 safeStart = NearestWalkable(start, blueTowerAlive, redTowerAlive, extraBlocked);
            Vector2 safeDest = NearestWalkable(dest, blueTowerAlive, redTowerAlive, extraBlocked);
            return CourseFor(blueTowerAlive, redTowerAlive).TryFindRoute(safeStart, safeDest, route);
        }

        public bool SetMotorDestination(MovementMotor motor, Vector2 dest, bool blueTowerAlive = true, bool redTowerAlive = true)
            => SetMotorDestination(motor, dest, blueTowerAlive, redTowerAlive, null);

        public bool SetMotorDestination(MovementMotor motor, Vector2 dest, bool blueTowerAlive, bool redTowerAlive, Func<Vector2, bool> extraBlocked)
        {
            if (motor == null) return false;
            if (navGrid != null)
            {
                if (!navGrid.TryFindRoute(motor.Position, dest, gridRouteScratch, false, extraBlocked)) return false;
                if (gridRouteScratch.Count >= 2 && (gridRouteScratch[0] - motor.Position).sqrMagnitude <= 0.04f)
                {
                    gridRouteScratch.RemoveAt(0);
                }
                return motor.TrySetRoute(gridRouteScratch, gridRouteScratch[gridRouteScratch.Count - 1]);
            }
            if (extraBlocked != null && TryBuildCourseRouteAroundExtra(motor.Position, dest, blueTowerAlive, redTowerAlive, extraBlocked, gridRouteScratch))
            {
                return motor.TrySetRoute(gridRouteScratch, gridRouteScratch[gridRouteScratch.Count - 1]);
            }
            return motor.TrySetDestination(CourseFor(blueTowerAlive, redTowerAlive), dest);
        }

        private bool TryBuildCourseRouteAroundExtra(Vector2 start, Vector2 dest, bool blueTowerAlive, bool redTowerAlive, Func<Vector2, bool> extraBlocked, List<Vector2> outRoute)
        {
            outRoute.Clear();
            MovementCourse course = CourseFor(blueTowerAlive, redTowerAlive);
            if (!extraBlocked(start) && !extraBlocked(dest))
            {
                bool directBlocked = false;
                Vector2 delta = dest - start;
                float len = delta.magnitude;
                int samples = Mathf.Max(2, Mathf.CeilToInt(len / 0.45f));
                for (int i = 1; i < samples; i++)
                {
                    if (extraBlocked(start + delta * (i / (float)samples)))
                    {
                        directBlocked = true;
                        break;
                    }
                }
                if (!directBlocked) return false;
            }

            Vector2 dir = (dest - start).sqrMagnitude > 0.0001f ? (dest - start).normalized : Vector2.right;
            Vector2 perp = new Vector2(-dir.y, dir.x);
            Vector2 mid = (start + dest) * 0.5f;
            float bestScore = float.MaxValue;
            Vector2 bestWp = Vector2.zero;
            bool foundWp = false;

            for (int side = -1; side <= 1; side += 2)
            {
                for (float off = 1.6f; off <= 8.5f; off += 1.2f)
                {
                    Vector2 cand = ClampInsideLane(mid + perp * (side * off));
                    if (!IsWalkable(cand, blueTowerAlive, redTowerAlive, extraBlocked)) continue;
                    bool seg1 = course.IsWalkable(start) && !SegmentHitsExtra(start, cand, extraBlocked);
                    bool seg2 = !SegmentHitsExtra(cand, dest, extraBlocked);
                    if (seg1 && seg2)
                    {
                        float score = Vector2.Distance(start, cand) + Vector2.Distance(cand, dest);
                        if (score < bestScore)
                        {
                            bestScore = score;
                            bestWp = cand;
                            foundWp = true;
                        }
                    }
                }
            }
            if (!foundWp) return false;
            outRoute.Add(bestWp);
            outRoute.Add(NearestWalkable(dest, blueTowerAlive, redTowerAlive, extraBlocked));
            return true;
        }

        private static bool SegmentHitsExtra(Vector2 a, Vector2 b, Func<Vector2, bool> extraBlocked)
        {
            Vector2 d = b - a;
            int n = Mathf.Max(2, Mathf.CeilToInt(d.magnitude / 0.40f));
            for (int i = 1; i < n; i++)
            {
                if (extraBlocked(a + d * (i / (float)n))) return true;
            }
            return false;
        }

        public DynamicTreeState FindNearestAliveTree(Vector2 pos, float maxDist)
        {
            if (navGrid == null) return null;
            DynamicTreeState best = null;
            float bestSq = maxDist * maxDist;
            IReadOnlyList<DynamicTreeState> list = navGrid.Trees;
            for (int i = 0; i < list.Count; i++)
            {
                DynamicTreeState tr = list[i];
                if (!tr.alive) continue;
                float dSq = (tr.pos - pos).sqrMagnitude;
                if (dSq < bestSq)
                {
                    bestSq = dSq;
                    best = tr;
                }
            }
            return best;
        }

        public bool DestroyTree(int treeId) => navGrid != null && navGrid.DestroyTree(treeId, tuning.treeRegrowthSeconds);

        public void TickTrees(float dt, Func<Vector2, float, bool> isOccupiedFn)
        {
            if (navGrid != null) navGrid.TickTrees(dt, isOccupiedFn);
        }

        private void RebuildCourses()
        {
            courseAllStructures = BuildCourse(includeBlueTower: true, includeRedTower: true);
            courseNoBlueTower = BuildCourse(includeBlueTower: false, includeRedTower: true);
            courseNoRedTower = BuildCourse(includeBlueTower: true, includeRedTower: false);
            courseNoTowers = BuildCourse(includeBlueTower: false, includeRedTower: false);
        }

        private MovementCourse BuildCourse(bool includeBlueTower, bool includeRedTower)
        {
            var blockers = new List<Vector2>(staticTrees.Length + 6);
            blockers.AddRange(staticTrees);
            if (includeBlueTower) blockers.Add(tuning.blueTowerPos);
            if (includeRedTower) blockers.Add(tuning.redTowerPos);
            return new MovementCourse(tuning.laneHalfLength, tuning.laneHalfWidth, blockers.ToArray(), TreeRadius, UnitRadius);
        }

        private static Vector2[] BuildSymmetricTrees()
        {
            var pairs = new List<Vector2>();
            AddMirror(pairs, new Vector2(5.2f, 5.4f));
            AddMirror(pairs, new Vector2(6.5f, 6.2f));
            AddMirror(pairs, new Vector2(14.5f, 5.6f));
            AddMirror(pairs, new Vector2(15.7f, 6.4f));
            AddMirror(pairs, new Vector2(5.2f, -5.4f));
            AddMirror(pairs, new Vector2(6.5f, -6.2f));
            AddMirror(pairs, new Vector2(14.5f, -5.6f));
            AddMirror(pairs, new Vector2(15.7f, -6.4f));
            pairs.Add(new Vector2(0f, 5.1f));
            pairs.Add(new Vector2(0f, -5.1f));
            return pairs.ToArray();
        }

        private static void AddMirror(List<Vector2> list, Vector2 pos)
        {
            list.Add(pos);
            list.Add(new Vector2(-pos.x, pos.y));
        }
    }
}
