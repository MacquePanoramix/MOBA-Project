using System;
using System.Collections.Generic;
using UnityEngine;

namespace Moba.LaneSlice
{
    public enum MapRegionKind
    {
        MainFloor = 0,
        BaseCitadel = 1,
        SafeJungle = 2,
        AdvJungle = 3,
        River = 4,
        LaneTop = 5,
        LaneMid = 6,
        LaneBot = 7,
        ObjectivePit = 8,
    }

    [Serializable]
    public struct Vec2Dto
    {
        public float x;
        public float y;
        public Vector2 ToVec2() => new Vector2(x, y);
    }

    [Serializable]
    public sealed class MapBoundsDto
    {
        public float xMin;
        public float xMax;
        public float yMin;
        public float yMax;
    }

    [Serializable]
    public sealed class ElevationConfigDto
    {
        public float riverElevation;
        public float mainElevation;
        public float baseElevation;
        public float baseRampXStart;
        public float baseRampXEnd;
        public float riverBankTransitionU;
    }

    [Serializable]
    public sealed class ElevationGridDto
    {
        public int w;
        public int h;
        public float cellSize;
        public float[] values;
    }

    [Serializable]
    public sealed class WallPolyDto
    {
        public string id;
        public string tag;
        public Vec2Dto[] pts;
    }

    [Serializable]
    public sealed class LanePolylineDto
    {
        public string name;
        public Vec2Dto[] pts;
    }

    [Serializable]
    public sealed class TowerSpecDto
    {
        public string id;
        public string team;
        public string lane;
        public string tier;
        public float x;
        public float y;
    }

    [Serializable]
    public sealed class GatePillarSpecDto
    {
        public string id;
        public string team;
        public string lane;
        public float x;
        public float y;
        public float r;
    }

    [Serializable]
    public sealed class BaseSpecDto
    {
        public string team;
        public Vec2Dto fountain;
        public Vec2Dto core;
        public Vec2Dto[] barracks;
        public float courtyardRadius;
    }

    [Serializable]
    public sealed class CampSpecDto
    {
        public string id;
        public string team;
        public string zone;
        public string quadrant;
        public string archetype;
        public float x;
        public float y;
        public float clearRadius;
    }

    [Serializable]
    public sealed class ObjectiveSpecDto
    {
        public string id;
        public string name;
        public float x;
        public float y;
        public float radius;
        public string opens;
        public int spawn_s;
        public int respawn_s;
    }

    [Serializable]
    public sealed class TreeSpecDto
    {
        public string id;
        public float x;
        public float y;
        public float r;
        public string role;
        public bool cuttable;
    }

    [Serializable]
    public sealed class BushPolyDto
    {
        public string id;
        public string purpose;
        public Vec2Dto[] pts;
    }

    [Serializable]
    public sealed class WallHopSpecDto
    {
        public string id;
        public string region;
        public Vec2Dto from;
        public Vec2Dto to;
    }

    [Serializable]
    public sealed class SylvanMapData
    {
        public string mapId;
        public string name;
        public MapBoundsDto bounds;
        public ElevationConfigDto elevationConfig;
        public ElevationGridDto elevationGrid;
        public Vec2Dto[] island;
        public Vec2Dto[] floorBoundary;
        public Vec2Dto[] river;
        public WallPolyDto[] walls;
        public LanePolylineDto[] lanes;
        public TowerSpecDto[] towers;
        public GatePillarSpecDto[] gatePillars;
        public BaseSpecDto[] bases;
        public CampSpecDto[] camps;
        public ObjectiveSpecDto[] objectives;
        public TreeSpecDto[] trees;
        public BushPolyDto[] bushes;
        public WallHopSpecDto[] wallHops;
    }

    public sealed class DynamicTreeState
    {
        public int id;
        public string tagId;
        public Vector2 pos;
        public float collisionRadius;
        public float visualRadius;
        public bool alive = true;
        public float regrowthTimer;
        public bool cuttableShortcut;
        public string role;
    }

    public sealed class DynamicBushState
    {
        public int id;
        public string tagId;
        public string purpose;
        public Vector2[] polygon;
        public Rect bounds;
    }

    public static class LaneMapDefinition
    {
        private static readonly object sylvanLoadLock = new object();
        private static SylvanMapData cachedSylvanV2;

        public static SylvanMapData LoadMapForMode(MatchModeId mode)
        {
            if (mode == MatchModeId.Standard_OneLane || mode == MatchModeId.Standard_TwoLane)
            {
                return LaneStandardMaps.GetOrBuild(mode);
            }
            return LoadSylvanMeridianV2();
        }

        public static void SetCachedSylvanMeridianV2Json(string json)
        {
            if (string.IsNullOrEmpty(json))
            {
                throw new ArgumentException("Sylvan Meridian V2 JSON must not be empty.", nameof(json));
            }
            lock (sylvanLoadLock)
            {
                SylvanMapData parsed = JsonUtility.FromJson<SylvanMapData>(json);
                if (parsed == null || parsed.walls == null || parsed.trees == null)
                {
                    throw new InvalidOperationException("Failed to deserialize Sylvan Meridian V2 JSON.");
                }
                cachedSylvanV2 = parsed;
            }
        }

        public static SylvanMapData LoadSylvanMeridianV2()
        {
            lock (sylvanLoadLock)
            {
                if (cachedSylvanV2 != null) return cachedSylvanV2;
                TextAsset txt = Resources.Load<TextAsset>("Maps/sylvan_meridian_v2");
                if (txt == null)
                {
                    throw new InvalidOperationException("Missing Resources/Maps/sylvan_meridian_v2.json! Run Stage B generator first.");
                }
                SylvanMapData parsed = JsonUtility.FromJson<SylvanMapData>(txt.text);
                if (parsed == null || parsed.walls == null || parsed.trees == null)
                {
                    throw new InvalidOperationException("Failed to deserialize Sylvan Meridian V2 JSON.");
                }
                cachedSylvanV2 = parsed;
                return cachedSylvanV2;
            }
        }

        public static Vector2[] ToVectorArray(Vec2Dto[] src)
        {
            if (src == null) return Array.Empty<Vector2>();
            var arr = new Vector2[src.Length];
            for (int i = 0; i < src.Length; i++) arr[i] = src[i].ToVec2();
            return arr;
        }
    }
}
