using System.Collections.Generic;
using Moba.Duel;
using UnityEngine;

namespace Moba.LaneSlice
{
    public sealed partial class LaneWorld
    {
        private void BuildEnvironment(LaneMap map)
        {
            if (map != null && map.UsesGridNav && map.SylvanData != null)
            {
                BuildSylvanEnvironment(map);
                return;
            }

            var geo = new DuelGeometry();

            float hl = map.HalfLength;
            float hw = map.HalfWidth;
            Color darkFloor = new Color(0.16f, 0.22f, 0.15f);
            Color laneStone = new Color(0.30f, 0.32f, 0.27f);
            Color grassEdge = new Color(0.20f, 0.28f, 0.17f);

            // Base terrain quad
            geo.Quad(
                new Vector3(-hl - 3f, 0f, -hw - 3f),
                new Vector3(-hl - 3f, 0f, hw + 3f),
                new Vector3(hl + 3f, 0f, hw + 3f),
                new Vector3(hl + 3f, 0f, -hw - 3f),
                Vector3.up, darkFloor);

            // Central lane path
            geo.Quad(
                new Vector3(-hl, 0.01f, -3.5f),
                new Vector3(-hl, 0.01f, 3.5f),
                new Vector3(hl, 0.01f, 3.5f),
                new Vector3(hl, 0.01f, -3.5f),
                Vector3.up, laneStone);

            // Flank woodland turf strips
            geo.Quad(
                new Vector3(-hl, 0.005f, 3.5f),
                new Vector3(-hl, 0.005f, hw),
                new Vector3(hl, 0.005f, hw),
                new Vector3(hl, 0.005f, 3.5f),
                Vector3.up, grassEdge);
            geo.Quad(
                new Vector3(-hl, 0.005f, -hw),
                new Vector3(-hl, 0.005f, -3.5f),
                new Vector3(hl, 0.005f, -3.5f),
                new Vector3(hl, 0.005f, -hw),
                Vector3.up, grassEdge);

            // Midline glyph & river crossing marker
            geo.Oval(new Vector3(0f, 0.02f, 0f), new Vector3(1.65f, 0f, 1.65f), 20, new Color(0.42f, 0.45f, 0.36f));

            // Fountains (Blue left, Red right)
            AddFountain(geo, new Vector3(-21.2f, 0.03f, 0f), new Color(0.22f, 0.62f, 0.96f), new Color(0.45f, 0.85f, 1f));
            AddFountain(geo, new Vector3(21.2f, 0.03f, 0f), new Color(0.88f, 0.28f, 0.24f), new Color(1f, 0.56f, 0.48f));

            // Boundary low timber borders
            Color borderColor = new Color(0.24f, 0.19f, 0.14f);
            AddWallBar(geo, new Vector3(0f, 0f, hw + 0.35f), new Vector2(hl * 2f + 1.5f, 0.5f), 0.7f, borderColor);
            AddWallBar(geo, new Vector3(0f, 0f, -hw - 0.35f), new Vector2(hl * 2f + 1.5f, 0.5f), 0.7f, borderColor);
            AddWallBar(geo, new Vector3(-hl - 0.35f, 0f, 0f), new Vector2(0.5f, hw * 2f + 1.5f), 0.7f, borderColor);
            AddWallBar(geo, new Vector3(hl + 0.35f, 0f, 0f), new Vector2(0.5f, hw * 2f + 1.5f), 0.7f, borderColor);

            // Side grove pine trees matching LaneMap blockers
            for (int i = 0; i < map.Trees.Count; i++)
            {
                Vector2 t = map.Trees[i];
                AddPineTree(geo, new Vector3(t.x, 0f, t.y), (i % 3) * 0.15f);
            }

            Mesh envMesh = geo.Bake("LaneEnvMesh");
            ownedMeshes.Add(envMesh);
            envRootObj = new GameObject("LaneEnvironment");
            envRootObj.transform.SetParent(root, false);
            envRootObj.transform.localPosition = worldOffset;
            envRootObj.AddComponent<MeshFilter>().sharedMesh = envMesh;
            envRootObj.AddComponent<MeshRenderer>().sharedMaterial = vertexMat;
        }

        private void BuildSylvanEnvironment(LaneMap map)
        {
            SylvanMapData data = map.SylvanData;
            envRootObj = new GameObject("SylvanEnvironment");
            envRootObj.transform.SetParent(root, false);
            envRootObj.transform.localPosition = worldOffset;

            // 1. Heightfield terrain mesh (2x decimated for crisp performance and 16-bit vertex safety)
            ElevationGridDto eg = data.elevationGrid;
            if (eg != null && eg.values != null && eg.w >= 4 && eg.h >= 4)
            {
                int step = 2;
                int cols = (eg.w + step - 1) / step;
                int rows = (eg.h + step - 1) / step;
                var verts = new Vector3[cols * rows];
                var norms = new Vector3[cols * rows];
                var colsArr = new Color[cols * rows];
                var tris = new int[(cols - 1) * (rows - 1) * 6];
                float xMin = data.bounds != null ? data.bounds.xMin : -125f;
                float xMax = data.bounds != null ? data.bounds.xMax : 125f;
                float yMin = data.bounds != null ? data.bounds.yMin : -70f;
                float yMax = data.bounds != null ? data.bounds.yMax : 70f;

                Color riverBedCol = new Color(0.10f, 0.24f, 0.31f);
                Color forestCol = new Color(0.17f, 0.25f, 0.16f);
                Color hillGrassCol = new Color(0.21f, 0.29f, 0.19f);
                Color blueStoneCol = new Color(0.24f, 0.30f, 0.38f);
                Color redStoneCol = new Color(0.36f, 0.26f, 0.27f);
                Color voidCol = new Color(0.08f, 0.10f, 0.09f);

                for (int r = 0; r < rows; r++)
                {
                    float vz = Mathf.Lerp(yMin, yMax, r / Mathf.Max(1f, rows - 1f));
                    for (int c = 0; c < cols; c++)
                    {
                        float vx = Mathf.Lerp(xMin, xMax, c / Mathf.Max(1f, cols - 1f));
                        float hVal = map.SampleElevation(new Vector2(vx, vz));
                        int idx = r * cols + c;
                        verts[idx] = new Vector3(vx, hVal, vz);
                        norms[idx] = Vector3.up;

                        Color vc;
                        if (hVal < -0.25f)
                        {
                            float t = Mathf.InverseLerp(-0.75f, -0.15f, hVal);
                            vc = Color.Lerp(riverBedCol, forestCol, t);
                        }
                        else if (hVal > 0.35f)
                        {
                            Color stone = vx < 0f ? blueStoneCol : redStoneCol;
                            float t = Mathf.InverseLerp(0.15f, 0.85f, hVal);
                            vc = Color.Lerp(hillGrassCol, stone, t);
                        }
                        else if (Mathf.Abs(vx) > map.HalfLength - 1f || Mathf.Abs(vz) > map.HalfWidth - 1f)
                        {
                            vc = voidCol;
                        }
                        else
                        {
                            vc = ((r + c) & 1) == 0 ? forestCol : hillGrassCol;
                        }
                        colsArr[idx] = vc;
                    }
                }

                int ti = 0;
                for (int r = 0; r < rows - 1; r++)
                {
                    for (int c = 0; c < cols - 1; c++)
                    {
                        int i0 = r * cols + c;
                        int i1 = (r + 1) * cols + c;
                        int i2 = (r + 1) * cols + (c + 1);
                        int i3 = r * cols + (c + 1);
                        tris[ti++] = i0; tris[ti++] = i1; tris[ti++] = i2;
                        tris[ti++] = i0; tris[ti++] = i2; tris[ti++] = i3;
                    }
                }

                var terrainMesh = new Mesh { name = "SylvanTerrainMesh" };
                terrainMesh.vertices = verts;
                terrainMesh.normals = norms;
                terrainMesh.colors = colsArr;
                terrainMesh.triangles = tris;
                terrainMesh.RecalculateNormals();
                terrainMesh.RecalculateBounds();
                ownedMeshes.Add(terrainMesh);

                var terrainObj = new GameObject("Terrain");
                terrainObj.transform.SetParent(envRootObj.transform, false);
                terrainObj.AddComponent<MeshFilter>().sharedMesh = terrainMesh;
                terrainObj.AddComponent<MeshRenderer>().sharedMaterial = vertexMat;
            }

            // 2. River water surface sitting cleanly inside sunken -0.75u river channel
            float waterY = (data.elevationConfig != null ? data.elevationConfig.riverElevation : -0.75f) + 0.36f;
            float rx = map.HalfLength + 2f;
            float rz = map.HalfWidth + 2f;
            var waterGeo = new DuelGeometry();
            Color waterCol = new Color(0.13f, 0.44f, 0.60f, 0.78f);
            waterGeo.Quad(
                new Vector3(-rx, waterY, -rz),
                new Vector3(-rx, waterY, rz),
                new Vector3(rx, waterY, rz),
                new Vector3(rx, waterY, -rz),
                Vector3.up, waterCol);
            Mesh waterMesh = waterGeo.Bake("SylvanRiverWater");
            ownedMeshes.Add(waterMesh);
            var waterMat = new Material(spritesDefaultShader);
            waterMat.color = new Color(1f, 1f, 1f, 0.78f);
            ownedMaterials.Add(waterMat);
            var waterObj = new GameObject("RiverWater");
            waterObj.transform.SetParent(envRootObj.transform, false);
            waterObj.AddComponent<MeshFilter>().sharedMesh = waterMesh;
            var waterMr = waterObj.AddComponent<MeshRenderer>();
            waterMr.sharedMaterial = waterMat;
            waterMr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            // 3. Static props mesh: Lane ribbons, extruded cliff walls, fountains, objective rims
            var propsGeo = new DuelGeometry();

            if (data.bases != null)
            {
                Color plazaCol = new Color(0.68f, 0.65f, 0.56f);
                for (int bi = 0; bi < data.bases.Length; bi++)
                {
                    BaseSpecDto b = data.bases[bi];
                    Vector2 c = b.core.ToVec2();
                    float cy = map.SampleElevation(c);
                    propsGeo.Oval(new Vector3(c.x, cy + 0.028f, c.y), new Vector3(19.0f, 0f, 19.0f), 28, plazaCol);
                }
            }

            if (data.lanes != null)
            {
                Color curbCol = new Color(0.52f, 0.49f, 0.39f);
                Color laneCol = new Color(0.76f, 0.71f, 0.56f);
                for (int li = 0; li < data.lanes.Length; li++)
                {
                    LanePolylineDto lp = data.lanes[li];
                    if (lp.pts == null || lp.pts.Length < 2) continue;
                    float halfW = lp.name == "Bot" ? 3.85f : 3.45f;
                    AddRibbon(propsGeo, lp.pts, halfW + 0.65f, map, curbCol, 0.025f);
                    AddRibbon(propsGeo, lp.pts, halfW, map, laneCol, 0.042f);
                }
            }

            if (data.gatePillars != null)
            {
                Color pillarBase = new Color(0.46f, 0.49f, 0.54f);
                Color pillarCap = new Color(0.70f, 0.68f, 0.60f);
                for (int gi = 0; gi < data.gatePillars.Length; gi++)
                {
                    GatePillarSpecDto gp = data.gatePillars[gi];
                    float gy = map.SampleElevation(new Vector2(gp.x, gp.y));
                    float rad = gp.r > 0.1f ? gp.r : 1.15f;
                    Vector3 basePos = new Vector3(gp.x, gy, gp.y);
                    propsGeo.Column(basePos, 2.75f, new Vector2(rad, rad), new Vector2(rad * 0.84f, rad * 0.84f), 8, pillarBase);
                    propsGeo.Column(basePos + new Vector3(0f, 2.75f, 0f), 0.38f, new Vector2(rad * 0.96f, rad * 0.96f), new Vector2(rad * 0.72f, rad * 0.72f), 8, pillarCap);
                }
            }

            if (data.walls != null)
            {
                Color outerRock = new Color(0.18f, 0.19f, 0.20f);
                Color jungleRock = new Color(0.28f, 0.27f, 0.25f);
                Color baseMasonry = new Color(0.35f, 0.36f, 0.39f);
                for (int wi = 0; wi < data.walls.Length; wi++)
                {
                    WallPolyDto wall = data.walls[wi];
                    if (wall.pts == null || wall.pts.Length < 3) continue;
                    bool isOuter = wall.tag == "outer_frame";
                    bool isBase = wall.tag == "base_wall";
                    Color col = isOuter ? outerRock : (isBase ? baseMasonry : jungleRock);
                    float h = isOuter ? 3.2f : (isBase ? 2.4f : 2.15f);
                    AddExtrudedPolygon(propsGeo, wall.pts, h, map, col);
                }
            }

            if (data.bases != null)
            {
                for (int bi = 0; bi < data.bases.Length; bi++)
                {
                    BaseSpecDto b = data.bases[bi];
                    Vector2 f = b.fountain.ToVec2();
                    float fy = map.SampleElevation(f);
                    bool isBlue = b.team == "Blue";
                    Color baseCol = isBlue ? new Color(0.22f, 0.62f, 0.96f) : new Color(0.88f, 0.28f, 0.24f);
                    Color glowCol = isBlue ? new Color(0.45f, 0.85f, 1f) : new Color(1f, 0.56f, 0.48f);
                    AddFountain(propsGeo, new Vector3(f.x, fy + 0.03f, f.y), baseCol, glowCol);
                }
            }

            if (data.objectives != null)
            {
                for (int oi = 0; oi < data.objectives.Length; oi++)
                {
                    ObjectiveSpecDto ob = data.objectives[oi];
                    float oy = map.SampleElevation(new Vector2(ob.x, ob.y));
                    Color ringCol = ob.id == "O1" ? new Color(0.55f, 0.36f, 0.22f) : new Color(0.24f, 0.52f, 0.38f);
                    propsGeo.Oval(new Vector3(ob.x, oy + 0.03f, ob.y), new Vector3(ob.radius, 0f, ob.radius), 24, ringCol * 0.65f);
                }
            }

            Mesh propsMesh = propsGeo.Bake("SylvanPropsMesh");
            ownedMeshes.Add(propsMesh);
            var propsObj = new GameObject("SylvanProps");
            propsObj.transform.SetParent(envRootObj.transform, false);
            propsObj.AddComponent<MeshFilter>().sharedMesh = propsMesh;
            propsObj.AddComponent<MeshRenderer>().sharedMaterial = vertexMat;

            // 4. Bushes (37 foliage patches rendered slightly translucent)
            if (map.NavGrid != null && map.NavGrid.Bushes.Count > 0)
            {
                var bushGeo = new DuelGeometry();
                Color bushCol = new Color(0.14f, 0.48f, 0.20f, 0.82f);
                IReadOnlyList<DynamicBushState> bushes = map.NavGrid.Bushes;
                for (int bi = 0; bi < bushes.Count; bi++)
                {
                    AddFlatPolygon(bushGeo, bushes[bi].polygon, map, bushCol, 0.09f);
                }
                Mesh bushMesh = bushGeo.Bake("SylvanBushesMesh");
                ownedMeshes.Add(bushMesh);
                var bushMat = new Material(spritesDefaultShader);
                bushMat.color = new Color(1f, 1f, 1f, 0.80f);
                ownedMaterials.Add(bushMat);
                var bushObj = new GameObject("SylvanBushes");
                bushObj.transform.SetParent(envRootObj.transform, false);
                bushObj.AddComponent<MeshFilter>().sharedMesh = bushMesh;
                var bushMr = bushObj.AddComponent<MeshRenderer>();
                bushMr.sharedMaterial = bushMat;
                bushMr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }

            // 5. Dynamic destructible & regrowing trees (244 trees sharing 2 GPU meshes)
            if (map.NavGrid != null && map.NavGrid.Trees.Count > 0)
            {
                EnsureSylvanTreeMeshes();
                IReadOnlyList<DynamicTreeState> trees = map.NavGrid.Trees;
                for (int i = 0; i < trees.Count; i++)
                {
                    DynamicTreeState tr = trees[i];
                    float ty = map.SampleElevation(tr.pos);
                    var goAlive = new GameObject($"Tree_{tr.id}");
                    goAlive.transform.SetParent(envRootObj.transform, false);
                    goAlive.transform.localPosition = new Vector3(tr.pos.x, ty, tr.pos.y);
                    float s = tr.visualRadius / 0.80f;
                    goAlive.transform.localScale = new Vector3(s, 0.9f + (i % 3) * 0.12f, s);
                    goAlive.AddComponent<MeshFilter>().sharedMesh = sylvanTreeAliveMesh;
                    goAlive.AddComponent<MeshRenderer>().sharedMaterial = vertexMat;

                    var goStump = new GameObject($"TreeStump_{tr.id}");
                    goStump.transform.SetParent(envRootObj.transform, false);
                    goStump.transform.localPosition = new Vector3(tr.pos.x, ty, tr.pos.y);
                    goStump.transform.localScale = new Vector3(s, 1f, s);
                    goStump.AddComponent<MeshFilter>().sharedMesh = sylvanTreeStumpMesh;
                    goStump.AddComponent<MeshRenderer>().sharedMaterial = vertexMat;
                    goStump.SetActive(!tr.alive);
                    goAlive.SetActive(tr.alive);

                    treeVisuals[tr.id] = new TreeVisual
                    {
                        aliveObj = goAlive,
                        stumpObj = goStump,
                    };
                }
            }
        }

        private void EnsureSylvanTreeMeshes()
        {
            if (sylvanTreeAliveMesh == null)
            {
                var geo = new DuelGeometry();
                AddPineTree(geo, Vector3.zero, 0.05f);
                sylvanTreeAliveMesh = geo.Bake("SylvanTreeAlive");
                ownedMeshes.Add(sylvanTreeAliveMesh);
            }
            if (sylvanTreeStumpMesh == null)
            {
                var sGeo = new DuelGeometry();
                sGeo.Column(Vector3.zero, 0.30f, new Vector2(0.28f, 0.28f), new Vector2(0.24f, 0.24f), 6, new Color(0.36f, 0.24f, 0.15f));
                sylvanTreeStumpMesh = sGeo.Bake("SylvanTreeStump");
                ownedMeshes.Add(sylvanTreeStumpMesh);
            }
        }

        private static void AddRibbon(DuelGeometry geo, Vec2Dto[] pts, float halfWidth, LaneMap map, Color col, float yLift)
        {
            for (int i = 0; i < pts.Length - 1; i++)
            {
                Vector2 a = pts[i].ToVec2();
                Vector2 b = pts[i + 1].ToVec2();
                Vector2 dir = b - a;
                float len = dir.magnitude;
                if (len < 0.05f) continue;
                Vector2 perp = new Vector2(-dir.y, dir.x) / len * halfWidth;

                Vector2 aL = a + perp;
                Vector2 aR = a - perp;
                Vector2 bR = b - perp;
                Vector2 bL = b + perp;

                float yaL = map.SampleElevation(aL) + yLift;
                float yaR = map.SampleElevation(aR) + yLift;
                float ybR = map.SampleElevation(bR) + yLift;
                float ybL = map.SampleElevation(bL) + yLift;

                geo.Quad(
                    new Vector3(aL.x, yaL, aL.y),
                    new Vector3(bL.x, ybL, bL.y),
                    new Vector3(bR.x, ybR, bR.y),
                    new Vector3(aR.x, yaR, aR.y),
                    Vector3.up, col);
            }
        }

        private static void AddFlatPolygon(DuelGeometry geo, Vector2[] pts, LaneMap map, Color col, float yLift)
        {
            if (pts == null || pts.Length < 3) return;
            var tris = EarClipTriangulate(pts);
            for (int i = 0; i < tris.Count; i += 3)
            {
                Vector2 p0 = pts[tris[i]];
                Vector2 p1 = pts[tris[i + 1]];
                Vector2 p2 = pts[tris[i + 2]];
                geo.Face(
                    new Vector3(p0.x, map.SampleElevation(p0) + yLift, p0.y),
                    new Vector3(p1.x, map.SampleElevation(p1) + yLift, p1.y),
                    new Vector3(p2.x, map.SampleElevation(p2) + yLift, p2.y),
                    Vector3.up, col);
            }
        }

        private static void AddExtrudedPolygon(DuelGeometry geo, Vec2Dto[] pts, float height, LaneMap map, Color col)
        {
            if (pts == null || pts.Length < 3) return;
            var pts2D = new Vector2[pts.Length];
            float signedArea = 0f;
            float baseSum = 0f;
            for (int i = 0; i < pts.Length; i++)
            {
                Vector2 p = pts[i].ToVec2();
                pts2D[i] = p;
                baseSum += map.SampleElevation(p);
            }
            for (int i = 0; i < pts2D.Length; i++)
            {
                Vector2 a = pts2D[i];
                Vector2 b = pts2D[(i + 1) % pts2D.Length];
                signedArea += a.x * b.y - b.x * a.y;
            }
            bool ccw = signedArea >= 0f;
            float baseY = Mathf.Max(-0.1f, baseSum / pts.Length);
            float topY = baseY + height;
            Color topCol = col * 1.12f;

            for (int i = 0; i < pts2D.Length; i++)
            {
                Vector2 p0 = pts2D[i];
                Vector2 p1 = pts2D[(i + 1) % pts2D.Length];
                Vector3 b0 = new Vector3(p0.x, baseY - 0.55f, p0.y);
                Vector3 b1 = new Vector3(p1.x, baseY - 0.55f, p1.y);
                Vector3 t0 = new Vector3(p0.x, topY, p0.y);
                Vector3 t1 = new Vector3(p1.x, topY, p1.y);

                Vector2 d = p1 - p0;
                Vector2 out2D = ccw ? new Vector2(d.y, -d.x) : new Vector2(-d.y, d.x);
                Vector3 outN = new Vector3(out2D.x, 0f, out2D.y);
                if (outN.sqrMagnitude > 0.0001f) outN.Normalize();
                else outN = Vector3.forward;
                geo.Quad(b0, b1, t1, t0, outN, col);
            }

            var tris = EarClipTriangulate(pts2D);
            for (int i = 0; i < tris.Count; i += 3)
            {
                Vector2 p0 = pts2D[tris[i]];
                Vector2 p1 = pts2D[tris[i + 1]];
                Vector2 p2 = pts2D[tris[i + 2]];
                geo.Face(
                    new Vector3(p0.x, topY, p0.y),
                    new Vector3(p1.x, topY, p1.y),
                    new Vector3(p2.x, topY, p2.y),
                    Vector3.up, topCol);
            }
        }

        private static List<int> EarClipTriangulate(Vector2[] pts)
        {
            int n = pts.Length;
            var result = new List<int>(Mathf.Max(3, (n - 2) * 3));
            if (n < 3) return result;
            var idx = new List<int>(n);
            float area = 0f;
            for (int i = 0; i < n; i++)
            {
                Vector2 a = pts[i];
                Vector2 b = pts[(i + 1) % n];
                area += a.x * b.y - b.x * a.y;
            }
            if (area >= 0f) for (int i = 0; i < n; i++) idx.Add(i);
            else for (int i = n - 1; i >= 0; i--) idx.Add(i);

            int guard = n * n;
            int iCur = 0;
            while (idx.Count > 3 && guard-- > 0)
            {
                int m = idx.Count;
                int prev = idx[(iCur + m - 1) % m];
                int curr = idx[iCur % m];
                int next = idx[(iCur + 1) % m];
                Vector2 a = pts[prev];
                Vector2 b = pts[curr];
                Vector2 c = pts[next];
                if (Cross2D(b - a, c - a) > 1e-5f && !ContainsAnyPoint(pts, idx, prev, curr, next))
                {
                    result.Add(prev); result.Add(curr); result.Add(next);
                    idx.RemoveAt(iCur % m);
                    iCur = 0;
                }
                else
                {
                    iCur = (iCur + 1) % m;
                }
            }
            if (idx.Count == 3)
            {
                result.Add(idx[0]); result.Add(idx[1]); result.Add(idx[2]);
            }
            return result;
        }

        private static float Cross2D(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;

        private static bool ContainsAnyPoint(Vector2[] pts, List<int> idx, int ia, int ib, int ic)
        {
            Vector2 a = pts[ia], b = pts[ib], c = pts[ic];
            for (int k = 0; k < idx.Count; k++)
            {
                int id = idx[k];
                if (id == ia || id == ib || id == ic) continue;
                Vector2 p = pts[id];
                float c1 = Cross2D(b - a, p - a);
                float c2 = Cross2D(c - b, p - b);
                float c3 = Cross2D(a - c, p - c);
                if (c1 >= -1e-5f && c2 >= -1e-5f && c3 >= -1e-5f) return true;
            }
            return false;
        }

        private void BuildPreviewFloor()
        {
            var geo = new DuelGeometry();
            Color baseFloor = new Color(0.11f, 0.14f, 0.16f);
            Color centerPad = new Color(0.17f, 0.21f, 0.23f);
            geo.Quad(
                new Vector3(-11f, 0f, -7f),
                new Vector3(-11f, 0f, 7f),
                new Vector3(11f, 0f, 7f),
                new Vector3(11f, 0f, -7f),
                Vector3.up, baseFloor);
            geo.Quad(
                new Vector3(-9f, 0.01f, -5.2f),
                new Vector3(-9f, 0.01f, 5.2f),
                new Vector3(9f, 0.01f, 5.2f),
                new Vector3(9f, 0.01f, -5.2f),
                Vector3.up, centerPad);

            Mesh floorMesh = geo.Bake("LanePreviewFloorMesh");
            ownedMeshes.Add(floorMesh);
            var floorObj = new GameObject("PreviewFloor");
            floorObj.transform.SetParent(root, false);
            floorObj.transform.localPosition = worldOffset;
            floorObj.AddComponent<MeshFilter>().sharedMesh = floorMesh;
            var floorMr = floorObj.AddComponent<MeshRenderer>();
            floorMr.sharedMaterial = vertexMat;
            floorMr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            floorMr.receiveShadows = false;

            foreach (float rad in new[] { 2f, 4f, 6f })
            {
                GameObject r = CreateUnlitMesh($"PreviewRange_{rad}", ringMesh, new Color(0.32f, 0.44f, 0.54f, 0.28f));
                r.transform.position = worldOffset + new Vector3(0f, 0.02f, 0f);
                r.transform.localScale = new Vector3(rad, 1f, rad);
            }
        }

        private void BuildTowers(LaneMap map)
        {
            if (map == null || map.UsesGridNav) return;
            BuildSingleTower(10, LaneTeam.Blue, map.TowerPos(LaneTeam.Blue), new Color(0.28f, 0.65f, 0.98f));
            BuildSingleTower(11, LaneTeam.Red, map.TowerPos(LaneTeam.Red), new Color(0.95f, 0.34f, 0.28f));
        }

        private void BuildSingleStructure(int id, LaneTeam team, LaneStructureKind kind, Vector2 pos)
        {
            Color teamColor = team == LaneTeam.Blue ? new Color(0.28f, 0.65f, 0.98f) : new Color(0.95f, 0.34f, 0.28f);
            BuildSingleTower(id, team, pos, teamColor, kind);
        }

        private void BuildSingleTower(int id, LaneTeam team, Vector2 pos, Color teamColor, LaneStructureKind kind = LaneStructureKind.OuterTower)
        {
            var aliveGeo = new DuelGeometry();
            Color stone = new Color(0.45f, 0.46f, 0.48f);
            float scale = kind == LaneStructureKind.Core ? 1.55f : (kind == LaneStructureKind.Barracks ? 1.18f : 1.0f);
            if (kind == LaneStructureKind.Barracks)
            {
                aliveGeo.Column(Vector3.zero, 1.35f, new Vector2(1.45f, 1.45f), new Vector2(1.22f, 1.22f), 4, stone);
                aliveGeo.Column(new Vector3(0f, 1.35f, 0f), 0.45f, new Vector2(1.25f, 1.25f), new Vector2(0.85f, 0.85f), 4, teamColor);
            }
            else
            {
                aliveGeo.Column(Vector3.zero, 0.55f * scale, new Vector2(1.05f, 1.05f) * scale, new Vector2(0.85f, 0.85f) * scale, 8, stone);
                aliveGeo.Column(new Vector3(0f, 0.55f * scale, 0f), 2.15f * scale, new Vector2(0.72f, 0.72f) * scale, new Vector2(0.56f, 0.56f) * scale, 8, stone);
                aliveGeo.Column(new Vector3(0f, 2.70f * scale, 0f), 0.35f * scale, new Vector2(0.82f, 0.82f) * scale, new Vector2(0.65f, 0.65f) * scale, 8, teamColor);
            }

            Mesh aliveMesh = aliveGeo.Bake($"TowerAlive_{team}_{id}");
            ownedMeshes.Add(aliveMesh);
            var aliveObj = new GameObject($"Structure_{kind}_{team}_{id}");
            aliveObj.transform.SetParent(root, false);
            aliveObj.transform.position = ToWorld(pos.x, pos.y);
            aliveObj.AddComponent<MeshFilter>().sharedMesh = aliveMesh;
            aliveObj.AddComponent<MeshRenderer>().sharedMaterial = vertexMat;

            var cryGeo = new DuelGeometry();
            cryGeo.Column(new Vector3(0f, -0.35f, 0f), 0.70f * scale, new Vector2(0.32f, 0.32f) * scale, new Vector2(0.05f, 0.05f) * scale, 6, teamColor * 1.15f);
            Mesh cryMesh = cryGeo.Bake($"TowerCrystal_{team}_{id}");
            ownedMeshes.Add(cryMesh);
            var crystalObj = new GameObject("Crystal");
            crystalObj.transform.SetParent(aliveObj.transform, false);
            crystalObj.transform.localPosition = new Vector3(0f, kind == LaneStructureKind.Barracks ? 2.2f : 3.45f * scale, 0f);
            crystalObj.AddComponent<MeshFilter>().sharedMesh = cryMesh;
            crystalObj.AddComponent<MeshRenderer>().sharedMaterial = vertexMat;

            var ruinGeo = new DuelGeometry();
            ruinGeo.Column(Vector3.zero, 0.32f, new Vector2(1.05f, 1.05f) * scale, new Vector2(0.75f, 0.75f) * scale, 8, new Color(0.28f, 0.27f, 0.27f));
            Mesh ruinMesh = ruinGeo.Bake($"TowerRuin_{team}_{id}");
            ownedMeshes.Add(ruinMesh);
            var ruinObj = new GameObject($"TowerRuin_{team}_{id}");
            ruinObj.transform.SetParent(root, false);
            ruinObj.transform.position = ToWorld(pos.x, pos.y);
            ruinObj.AddComponent<MeshFilter>().sharedMesh = ruinMesh;
            ruinObj.AddComponent<MeshRenderer>().sharedMaterial = vertexMat;
            ruinObj.SetActive(false);

            var lr = aliveObj.AddComponent<LineRenderer>();
            lr.positionCount = 2;
            lr.startWidth = 0.09f;
            lr.endWidth = 0.04f;
            var mat = new Material(spritesDefaultShader);
            ownedMaterials.Add(mat);
            mat.color = teamColor;
            lr.sharedMaterial = mat;
            lr.enabled = false;

            towerVisuals[id] = new TowerVisual
            {
                aliveObj = aliveObj,
                ruinObj = ruinObj,
                crystal = crystalObj.transform,
                aggroBeam = lr,
                aggroBeamMat = mat,
                normalBeamColor = teamColor,
            };
        }

        private static void AddFountain(DuelGeometry geo, Vector3 center, Color baseCol, Color glowCol)
        {
            geo.Column(center, 0.14f, new Vector2(3.15f, 3.15f), new Vector2(2.95f, 2.95f), 20, baseCol * 0.45f);
            geo.Oval(center + Vector3.up * 0.15f, new Vector3(2.4f, 0f, 2.4f), 18, glowCol);
            geo.Column(center + new Vector3(baseCol.b > baseCol.r ? -1.8f : 1.8f, 0.14f, 0f), 1.9f, new Vector2(0.45f, 0.45f), new Vector2(0.25f, 0.25f), 8, glowCol);
        }

        private static void AddWallBar(DuelGeometry geo, Vector3 center, Vector2 size, float height, Color col)
        {
            float hx = size.x * 0.5f;
            float hz = size.y * 0.5f;
            Vector3 b0 = center + new Vector3(-hx, 0f, -hz);
            Vector3 b1 = center + new Vector3(-hx, 0f, hz);
            Vector3 b2 = center + new Vector3(hx, 0f, hz);
            Vector3 b3 = center + new Vector3(hx, 0f, -hz);
            Vector3 t0 = b0 + Vector3.up * height;
            Vector3 t1 = b1 + Vector3.up * height;
            Vector3 t2 = b2 + Vector3.up * height;
            Vector3 t3 = b3 + Vector3.up * height;

            geo.Quad(t0, t1, t2, t3, Vector3.up, col * 1.1f);
            geo.Quad(b0, b1, t1, t0, Vector3.left, col);
            geo.Quad(b1, b2, t2, t1, Vector3.forward, col);
            geo.Quad(b2, b3, t3, t2, Vector3.right, col);
            geo.Quad(b3, b0, t0, t3, Vector3.back, col);
        }

        private static void AddPineTree(DuelGeometry geo, Vector3 center, float scaleOffset)
        {
            Color trunk = new Color(0.32f, 0.22f, 0.14f);
            Color needle1 = new Color(0.16f, 0.38f, 0.20f);
            Color needle2 = new Color(0.20f, 0.46f, 0.24f);
            float h = 1f + scaleOffset;
            geo.Column(center, 0.9f * h, new Vector2(0.22f, 0.22f), new Vector2(0.16f, 0.16f), 6, trunk);
            geo.Column(center + Vector3.up * (0.85f * h), 1.1f * h, new Vector2(0.86f, 0.86f), new Vector2(0.25f, 0.25f), 7, needle1);
            geo.Column(center + Vector3.up * (1.75f * h), 0.95f * h, new Vector2(0.62f, 0.62f), new Vector2(0.06f, 0.06f), 7, needle2);
        }
    }
}
