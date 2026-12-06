#!/usr/bin/env python3
"""
Ultimate Free MOBA — Battlefield V2 ("The Sylvan Meridian · Refined")
v0.4.0 Stage B Level Geometry Generator, Multi-Speed Dijkstra Validator (2.40 u/s primary),
SDF Wall-Thickness Classifier, Organic Woodland & Elevation Exporter, PNG/SVG Suite & Interactive HTML Viewer.

Coordinates in world units (1u ~= 1 hero diameter / ~100 League units):
  X in [-134, +134]  (268u canvas; 250u playable [-125,+125]; Blue = West [-x], Red = East [+x])
  Y in [-84,  +84]   (168u canvas; 140u home waist, ~108u center waist; Top = +y Solo, Bot = -y Duo)
Preserves all V1 files cleanly under docs/map_design/ and outputs V2 to docs/map_design/v2/
plus authoritative Unity data to prototype/Assets/LaneSlice/Resources/Maps/sylvan_meridian_v2.json.
"""

import heapq
import itertools
import json
import math
from pathlib import Path

import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt
from matplotlib.colors import ListedColormap
from matplotlib.patches import Circle, Polygon, Rectangle
import numpy as np
from PIL import Image, ImageDraw
from scipy import ndimage


# ---------------------------------------------------------------------------
# Constants & Calibrations
# ---------------------------------------------------------------------------
WORLD_X_MIN, WORLD_X_MAX = -134.0, 134.0
WORLD_Y_MIN, WORLD_Y_MAX = -84.0, 84.0
CELL_SIZE = 0.25   # 1072 x 672 analytical grid
NAV_STEP = 2       # 0.50u Dijkstra grid (536 x 336)

UNIT_RADIUS = 0.48
TREE_COLLISION_RADIUS = 0.56
TREE_VISUAL_RADIUS = 0.78
TOWER_COLLISION_RADIUS = 1.05
CORE_RADIUS = 2.60
BARRACK_RADIUS = 1.45

SPEED_PRESETS = {
    "slow_220": 2.20,
    "std_240": 2.40,     # Approved v0.4.0 Standard reference mean
    "block_267": 2.67,   # Blockout 01 / V5 comparison
    "delib_290": 2.90,   # Previous V1 proposal
    "proto_375": 3.75,   # Accelerated Quick Testing Ogre
}
PRIMARY_SPEED = 2.40
TRAILBLAZER_BONUS = 1.15  # +15% roaming speed benchmark for Sec. 9 testing

ROOT = Path(__file__).resolve().parents[2]
OUT_DIR = ROOT / "docs" / "map_design" / "v2"
RENDER_DIR = OUT_DIR / "renders"
UNITY_MAP_PATH = ROOT / "prototype" / "Assets" / "LaneSlice" / "Resources" / "Maps" / "sylvan_meridian_v2.json"
V1_GEOM_PATH = ROOT / "docs" / "map_design" / "battlefield_v1_geometry.json"
RUNTIME_ROUTES_PATH = OUT_DIR / "runtime_minion_routes.json"

COL_BG = "#11161b"
COL_GROUND = "#aab388"
COL_ROAD = "#e3d8b4"
COL_ROAD_CURB = "#998f6d"
COL_BASE_PLAZA = "#cfc7ab"
COL_GATE_PILLAR = "#8e99a4"
COL_WALL = "#1a1f26"
COL_RIVER = "#3489c9"
COL_BUSH = "#2ec955"
COL_BUSH_EDGE = "#136e2b"
COL_TREE = "#184f2b"
COL_TREE_CUT = "#d49a2a"
COL_TREE_EDGE = "#0b2614"
COL_BLUE = "#3988ff"
COL_RED = "#eb4b44"
COL_SAFE = "#42b561"
COL_ADV = "#e88b2c"
COL_OBJ = "#9c5ef5"


# ---------------------------------------------------------------------------
# Geometry Helpers
# ---------------------------------------------------------------------------
def catmull_rom_chain(pts, samples_per_seg=10, closed=False):
    pts = np.asarray(pts, dtype=np.float64)
    n = len(pts)
    if n < 2:
        return pts
    if closed:
        padded = np.vstack([pts[-1:], pts, pts[:2]])
        segs = n
    else:
        p0 = pts[0] + (pts[0] - pts[1])
        pn = pts[-1] + (pts[-1] - pts[-2])
        padded = np.vstack([p0[None, :], pts, pn[None, :]])
        segs = n - 1
    out = []
    for i in range(segs):
        a, b, c, d = padded[i], padded[i + 1], padded[i + 2], padded[i + 3]
        ts = np.linspace(0.0, 1.0, samples_per_seg, endpoint=(i == segs - 1 and not closed))
        for t in ts:
            t2, t3 = t * t, t * t * t
            pt = 0.5 * (
                (2.0 * b)
                + (-a + c) * t
                + (2.0 * a - 5.0 * b + 4.0 * c - d) * t2
                + (-a + 3.0 * b - 3.0 * c + d) * t3
            )
            out.append(pt)
    return np.round(np.asarray(out, dtype=np.float64), 2)


def chaikin_smooth(pts, iterations=2):
    arr = np.asarray(pts, dtype=np.float64)
    for _ in range(iterations):
        nxt = []
        n = len(arr)
        for i in range(n):
            p = arr[i]
            q = arr[(i + 1) % n]
            nxt.append(0.76 * p + 0.24 * q)
            nxt.append(0.24 * p + 0.76 * q)
        arr = np.asarray(nxt, dtype=np.float64)
    return np.round(arr, 2)


def ribbon_polygon(spine_spec, samples_per_seg=8, cap_pts=7):
    arr = np.asarray(spine_spec, dtype=np.float64)
    xy = arr[:, :2]
    hw = arr[:, 2]
    n = len(arr)
    p0 = xy[0] + (xy[0] - xy[1])
    pn = xy[-1] + (xy[-1] - xy[-2])
    pxy = np.vstack([p0[None, :], xy, pn[None, :]])
    h0 = max(0.45, 2.0 * hw[0] - hw[1])
    hn = max(0.45, 2.0 * hw[-1] - hw[-2])
    phw = np.concatenate([[h0], hw, [hn]])

    pts_c, w_c = [], []
    for i in range(n - 1):
        a, b, c, d = pxy[i], pxy[i + 1], pxy[i + 2], pxy[i + 3]
        ha, hb, hc, hd = phw[i], phw[i + 1], phw[i + 2], phw[i + 3]
        ts = np.linspace(0.0, 1.0, samples_per_seg, endpoint=(i == n - 2))
        for t in ts:
            t2, t3 = t * t, t * t * t
            pt = 0.5 * ((2 * b) + (-a + c) * t + (2 * a - 5 * b + 4 * c - d) * t2 + (-a + 3 * b - 3 * c + d) * t3)
            wt = 0.5 * ((2 * hb) + (-ha + hc) * t + (2 * ha - 5 * hb + 4 * hc - hd) * t2 + (-ha + 3 * hb - 3 * hc + hd) * t3)
            pts_c.append(pt)
            w_c.append(max(0.65, wt))
    pts_c = np.asarray(pts_c)
    w_c = np.asarray(w_c)

    tangents = np.gradient(pts_c, axis=0)
    norms = np.maximum(np.linalg.norm(tangents, axis=1, keepdims=True), 1e-6)
    tangents /= norms
    normals = np.column_stack([-tangents[:, 1], tangents[:, 0]])

    left = pts_c + normals * w_c[:, None]
    right = pts_c - normals * w_c[:, None]

    end_ang = math.atan2(normals[-1, 1], normals[-1, 0])
    cap_end = np.array([
        pts_c[-1] + w_c[-1] * np.array([math.cos(a), math.sin(a)])
        for a in np.linspace(end_ang, end_ang - math.pi, cap_pts)[1:-1]
    ])
    start_ang = math.atan2(-normals[0, 1], -normals[0, 0])
    cap_start = np.array([
        pts_c[0] + w_c[0] * np.array([math.cos(a), math.sin(a)])
        for a in np.linspace(start_ang, start_ang - math.pi, cap_pts)[1:-1]
    ])
    parts = [left]
    if len(cap_end):
        parts.append(cap_end)
    parts.append(right[::-1])
    if len(cap_start):
        parts.append(cap_start)
    return np.round(np.vstack(parts), 2)


def rock_mass(verts, smooth_iters=1):
    # smooth_iters=1 keeps crisp angular/stepped League rock silhouettes instead of circular blobs!
    return chaikin_smooth(verts, iterations=smooth_iters)


def mirror_x(verts):
    return np.round(np.array([[-p[0], p[1]] for p in reversed(verts)]), 2)


def rot180(verts):
    return np.round(np.array([[-p[0], -p[1]] for p in verts]), 2)


def poly_len(pts):
    pts = np.asarray(pts, dtype=np.float64)
    return float(np.sum(np.linalg.norm(np.diff(pts, axis=0), axis=1)))


# ---------------------------------------------------------------------------
# Battlefield V2 Authoring ("The Sylvan Meridian · Refined")
# ---------------------------------------------------------------------------
def build_world_spec():
    # 1. Outer Island & Interior Walkable Floor Boundary
    # Preserves 250u playable length, 140u home waist, ~108u center waist, with Bot slightly wider than Top.
    upper_island = [
        (-131.0, 0.0), (-129.0, 22.0), (-118.0, 46.0), (-97.0, 67.0),
        (-74.0, 77.5), (-50.0, 76.0), (-31.0, 65.5), (-14.0, 60.0),
        (0.0, 61.0), (14.0, 60.0), (31.0, 65.5), (50.0, 76.0),
        (74.0, 77.5), (97.0, 67.0), (118.0, 46.0), (129.0, 22.0), (131.0, 0.0),
    ]
    lower_island = [(x, -y) for x, y in reversed(upper_island[:-1])][1:]
    island_poly = catmull_rom_chain(upper_island + lower_island, samples_per_seg=8, closed=True)

    # Top corridor hugs Solo lane (~10.2u clear lane width), Bot corridor opens wider (~12.8u Duo lane).
    upper_floor = [
        (-125.0, 0.0), (-123.5, 14.5), (-113.5, 31.0), (-98.5, 48.0),
        (-84.5, 66.0), (-68.0, 69.0), (-50.5, 67.5), (-32.0, 56.5),
        (-16.5, 50.8), (-10.0, 54.0), (0.0, 55.2), (10.0, 54.0), (16.5, 50.8),
        (32.0, 56.5), (50.5, 67.5), (68.0, 69.0), (84.5, 66.0),
        (98.5, 48.0), (113.5, 31.0), (123.5, 14.5), (125.0, 0.0),
    ]
    lower_floor_raw = [(x, -y) for x, y in reversed(upper_floor[:-1])][1:]
    lower_floor = []
    for x, y in lower_floor_raw:
        if abs(x) <= 36:
            y -= 2.4  # Wider Bot Duo river arena & alcoves
        lower_floor.append((x, y))
    floor_poly = catmull_rom_chain(upper_floor + lower_floor, samples_per_seg=8, closed=True)

    # 2. Navigable River + Bank-Recessed Objective Bays (O1 East-North Bank, O2 West-South Bank)
    # Main river S-channel stays ~12-14u wide along x = cx(y) while clipping cleanly inside floorBoundary!
    river_ys = np.linspace(-53.8, 51.8, 64)
    river_left, river_right = [], []
    for y in river_ys:
        cx = 2.4 * math.sin(y / 19.0)
        hl = 6.2
        hr = 6.2
        if abs(y - 26.5) < 12.5:
            # O1 carved deeply into NE/East riverbank so river highway stays wide open on West!
            hr += 10.0 * (math.cos((y - 26.5) / 12.5 * (math.pi / 2.0)) ** 1.15)
            hl += 1.0 * math.cos((y - 26.5) / 12.5 * (math.pi / 2.0))
        elif abs(y + 26.5) < 12.5:
            # O2 carved deeply into SW/West riverbank (exact 180-deg rotational twin of O1!)
            hl += 10.0 * (math.cos((y + 26.5) / 12.5 * (math.pi / 2.0)) ** 1.15)
            hr += 1.0 * math.cos((y + 26.5) / 12.5 * (math.pi / 2.0))
        elif abs(y) < 7.5:
            hl += 0.9 * math.cos(y / 7.5 * (math.pi / 2.0))
            hr += 0.9 * math.cos(y / 7.5 * (math.pi / 2.0))
        river_left.append([cx - hl, y])
        river_right.append([cx + hr, y])
    river_poly = np.round(np.vstack([river_left, river_right[::-1]]), 2)

    # 3. Varied League-Inspired Hard Terrain Masses (NO repetitive rounded C-cups!)
    walls = []

    def add_poly_wall(wid, tag, pts):
        walls.append({"id": wid, "tag": tag, "pts": np.asarray(pts, dtype=np.float64).tolist()})

    def add_mirrored_mass(base_id, tag, blue_verts, smooth=1):
        p_b = rock_mass(blue_verts, smooth_iters=smooth)
        add_poly_wall(f"B_{base_id}", tag, p_b)
        add_poly_wall(f"R_{base_id}", tag, mirror_x(p_b))

    # 3A. Fortified Base Citadel Walls (Strong >= 6.6u masonry, clean Top/Mid/Bot gate openings)
    # Mid-to-Side Base Gate Bastions (stepped fortress walls aligning Top/Mid/Bot approaches cleanly)
    add_mirrored_mass("base_mid_bastion_N", "base_wall", [
        (-97.5, 5.8), (-89.2, 5.8), (-88.8, 16.0), (-95.8, 16.2), (-98.0, 11.2)
    ])
    add_mirrored_mass("base_mid_bastion_S", "base_wall", [
        (-97.5, -5.8), (-89.2, -5.8), (-88.8, -16.0), (-95.8, -16.2), (-98.0, -11.2)
    ])
    # Clear ~13.0u diagonal Top/Bot Base Gates along outer perimeter + ~7.0u Safe Jungle base sally-port (all walls >= 6.6u)
    add_mirrored_mass("base_wing_N", "base_wall", [
        (-96.8, 23.0), (-89.8, 23.0), (-89.0, 30.2), (-91.0, 35.4), (-96.4, 31.2)
    ])
    add_mirrored_mass("base_wing_S", "base_wall", [
        (-96.8, -23.0), (-89.8, -23.0), (-89.0, -30.2), (-91.0, -35.4), (-96.4, -31.2)
    ])

    # 3B. Safe Jungle Varied Camp Architecture (DISTINCT silhouettes for S1N vs S1S, S2, S3!)
    # S1N: Unified L-bastion merging the former mid_t2_wall_N seam + separate tactical outpost stone framing S1N clearing
    add_mirrored_mass("safe_s1N_mid_bastion", "safe_camp_wall", [
        (-83.8, 5.6), (-64.8, 6.0), (-63.4, 9.8), (-68.2, 14.6),
        (-79.2, 15.2), (-79.0, 25.6), (-84.0, 26.0), (-85.4, 15.5)
    ])
    add_mirrored_mass("safe_s1N_cap", "safe_camp_wall", [
        (-81.2, 32.0), (-71.2, 33.4), (-71.8, 29.4), (-80.2, 29.0)
    ])
    # S1S: Deliberately DIFFERENT from S1N — unified hooked mid-T2 bastion + detached southern rock island
    add_mirrored_mass("safe_s1S_mid_bastion", "safe_camp_wall", [
        (-83.8, -5.6), (-64.8, -6.0), (-63.4, -9.8), (-68.2, -14.6),
        (-79.5, -15.2), (-77.5, -22.5), (-81.2, -24.5), (-85.4, -16.2)
    ])
    add_mirrored_mass("safe_s1S_pillar", "safe_camp_wall", [
        (-84.5, -27.2), (-84.0, -33.5), (-73.2, -33.2), (-72.5, -28.8), (-80.2, -28.2)
    ])

    # S2 Canyon Bend (replaces uniform oval: stepped diagonal ridge separating S1, S2 & S3)
    add_mirrored_mass("safe_s2N_canyon", "safe_camp_wall", [
        (-70.5, 37.0), (-67.8, 43.0), (-60.2, 42.2), (-59.0, 36.2), (-63.8, 34.2)
    ])
    add_mirrored_mass("safe_s2S_canyon", "safe_camp_wall", [
        (-70.5, -37.0), (-67.8, -43.0), (-60.2, -42.2), (-59.0, -36.2), (-63.8, -34.2)
    ])

    # S3 Safe Outer Terraces (shields S3 deep inside Safe bowl cleanly inside Top/Bot lane curbs!)
    add_mirrored_mass("safe_s3N_terrace", "safe_camp_wall", [
        (-86.6, 41.2), (-82.2, 49.4), (-73.0, 53.8), (-67.4, 51.4),
        (-69.2, 48.2), (-76.0, 49.6), (-81.0, 45.0), (-82.2, 39.2)
    ])
    add_mirrored_mass("safe_s3S_terrace", "safe_camp_wall", [
        (-86.6, -41.2), (-82.2, -49.4), (-73.0, -53.8), (-67.4, -51.4),
        (-69.2, -48.2), (-76.0, -49.6), (-81.0, -45.0), (-82.2, -39.2)
    ])

    # 3C. GREAT SAFE-TO-ADVANCED MOUNTAIN RIDGE (Deep Separation per Sec. 9!)
    # Joins north/south woodland seals near y=±46..51 so Safe jungler must route via Mid Gate (y=±8.5),
    # Outer T2 Wing (|x|~80), or cut through dense ridge woods — creating real 2x gank separation at 2.40 u/s!
    ridge_n_hi = [
        (-56.6, 51.2), (-50.5, 51.6), (-46.6, 44.5), (-46.0, 30.0),
        (-52.8, 29.8), (-56.2, 38.8), (-57.2, 46.8)
    ]
    ridge_n_lo = [
        (-46.2, 24.8), (-45.8, 12.8), (-52.2, 9.8), (-57.6, 12.2),
        (-55.8, 21.5), (-51.5, 25.0)
    ]
    add_mirrored_mass("ridge_N_upper", "separation_ridge", ridge_n_hi)
    add_mirrored_mass("ridge_N_lower", "separation_ridge", ridge_n_lo)
    add_mirrored_mass("ridge_S_upper", "separation_ridge", [(x, -y) for x, y in ridge_n_hi])
    add_mirrored_mass("ridge_S_lower", "separation_ridge", [(x, -y) for x, y in ridge_n_lo])

    # 3D. ADVANCED JUNGLE — IRREGULAR WALL LANGUAGE + TOP SOLO vs BOT DUO DIFFERENCES!
    # Top Solo: Sturdy irregular bastion shoulder protecting Top Solo lane from blind dives + A1N L-shelf!
    add_mirrored_mass("top_solo_bastion", "lane_wall", [
        (-40.8, 43.2), (-23.0, 42.0), (-19.2, 38.2), (-25.5, 36.2), (-39.8, 37.8)
    ])
    # A1N Top Adv Wall: Stepped Diagonal Fortress Chevron (NOT a C-cup! Open South/West, hoppable NE rib)
    add_mirrored_mass("adv_a1N_chevron", "adv_camp_wall", [
        (-39.5, 32.8), (-28.8, 32.0), (-25.8, 25.5), (-27.8, 20.5),
        (-32.2, 21.8), (-31.0, 27.6), (-39.2, 29.2)
    ])
    # A1N-West small sightline pillar creating interesting micro-jukes between Ridge and A1N
    add_mirrored_mass("adv_a1N_stone", "adv_camp_wall", [
        (-40.5, 20.8), (-36.5, 20.5), (-36.2, 16.5), (-40.8, 17.0)
    ])

    # Bot Duo (Genuinely DISTINCT!): Wide outer floor (-2.4u lower rim) + Tri-Bush Spurs + Angled Bounce Wall + Crescent A1S!
    add_mirrored_mass("bot_angled_bounce", "lane_wall", [
        (-42.5, -36.0), (-33.8, -33.2), (-32.2, -38.6), (-40.6, -42.2)
    ])
    add_mirrored_mass("bot_tri_spur", "lane_wall", [
        (-25.6, -42.4), (-18.2, -40.4), (-16.6, -35.6), (-21.0, -34.8), (-25.8, -38.4)
    ])
    # A1S Bot Adv Wall: Asymmetric South-West Arc + detached A1S-A2S separator nib
    add_mirrored_mass("adv_a1S_arc", "adv_camp_wall", [
        (-39.5, -28.8), (-30.8, -28.5), (-28.2, -23.0), (-31.5, -18.8),
        (-34.8, -21.2), (-33.0, -24.8), (-39.2, -25.4)
    ])

    # Mid Flank L-Jaws: Asymmetric stepped cliffs framing Mid Plaza & River entrances (thick inner base -> 4.6-5.8u hop wing)
    add_mirrored_mass("mid_jaw_N", "lane_wall", [
        (-38.5, 5.5), (-20.2, 6.2), (-15.8, 12.6), (-18.8, 17.8),
        (-22.8, 16.5), (-24.4, 11.4), (-38.2, 10.6)
    ])
    add_mirrored_mass("mid_jaw_S", "lane_wall", [
        (-38.5, -5.5), (-20.2, -6.2), (-15.8, -12.6), (-18.8, -17.8),
        (-22.8, -16.5), (-24.4, -11.4), (-38.2, -10.6)
    ])

    # 3E. BANK-RECESSED MAJOR OBJECTIVE PITS (O1 NE Bank, O2 SW Bank — 180° Rotational Fairness!)
    # Pit rings curve around the bank (+7.5, +26.5) with thin ~3.4u hoppable backwall AND 3+ open entrances:
    # (1) Main SW river opening, (2) North River-side lip gap, (3) East/SE flank gate!
    o1_bank_back = rock_mass([
        (2.8, 35.8), (9.5, 36.6), (14.5, 32.0), (15.5, 25.2),
        (13.2, 18.8), (8.2, 17.0), (7.2, 20.2), (10.8, 22.0),
        (11.8, 26.8), (9.8, 31.8), (3.4, 32.4)
    ], smooth_iters=1)
    # Small outer-bank approach island just East/West of pit mouth creating clean vision/flank split
    o1_mouth_stone = rock_mass([
        (19.2, 31.5), (22.2, 31.0), (22.5, 25.8), (19.6, 25.0)
    ], smooth_iters=1)
    add_poly_wall("pit_O1_bank", "objective_pit", o1_bank_back)
    add_poly_wall("pit_O1_pillar", "objective_pit", o1_mouth_stone)
    add_poly_wall("pit_O2_bank", "objective_pit", rot180(o1_bank_back))
    add_poly_wall("pit_O2_pillar", "objective_pit", rot180(o1_mouth_stone))

    # 4. Lane Centerlines & 22 Aligned Defensive Towers (all Barracks & T1-T3 aligned cleanly to lane centerlines!)
    lanes = {
        "Mid": [
            (-112.5, 0.0), (-99.5, 0.0), (-92.0, 0.0), (-56.0, 0.0), (-21.5, 0.0),
            (0.0, 0.0), (21.5, 0.0), (56.0, 0.0), (92.0, 0.0), (99.5, 0.0), (112.5, 0.0),
        ],
        "Top": [
            (-112.5, 0.0), (-105.5, 22.0), (-101.0, 33.5), (-92.0, 43.0), (-84.0, 56.5), (-72.5, 61.5),
            (-55.0, 62.0), (-40.5, 51.0), (-34.5, 47.0), (0.0, 46.5),
            (34.5, 47.0), (40.5, 51.0), (55.0, 62.0), (72.5, 61.5),
            (84.0, 56.5), (92.0, 43.0), (101.0, 33.5), (105.5, 22.0), (112.5, 0.0),
        ],
        "Bot": [
            (-112.5, 0.0), (-105.5, -22.0), (-101.0, -33.5), (-92.0, -43.0), (-84.0, -56.5), (-72.5, -61.5),
            (-55.0, -62.5), (-40.5, -53.0), (-34.5, -49.0), (0.0, -49.5),
            (34.5, -49.0), (40.5, -53.0), (55.0, -62.5), (72.5, -61.5),
            (84.0, -56.5), (92.0, -43.0), (101.0, -33.5), (105.5, -22.0), (112.5, 0.0),
        ],
    }

    towers = [
        {"id": "B_Mid_T1", "team": "Blue", "lane": "Mid", "tier": "T1", "x": -21.5, "y": 0.0},
        {"id": "B_Mid_T2", "team": "Blue", "lane": "Mid", "tier": "T2", "x": -56.0, "y": 0.0},
        {"id": "B_Mid_T3", "team": "Blue", "lane": "Mid", "tier": "T3", "x": -92.0, "y": 0.0},
        {"id": "B_Top_T1", "team": "Blue", "lane": "Top", "tier": "T1", "x": -34.5, "y": 47.0},
        {"id": "B_Top_T2", "team": "Blue", "lane": "Top", "tier": "T2", "x": -72.5, "y": 61.5},
        {"id": "B_Top_T3", "team": "Blue", "lane": "Top", "tier": "T3", "x": -92.0, "y": 43.0},
        {"id": "B_Bot_T1", "team": "Blue", "lane": "Bot", "tier": "T1", "x": -34.5, "y": -49.0},
        {"id": "B_Bot_T2", "team": "Blue", "lane": "Bot", "tier": "T2", "x": -72.5, "y": -61.5},
        {"id": "B_Bot_T3", "team": "Blue", "lane": "Bot", "tier": "T3", "x": -92.0, "y": -43.0},
        {"id": "B_Core_T4_N", "team": "Blue", "lane": "Base", "tier": "Core", "x": -106.5, "y": 4.8},
        {"id": "B_Core_T4_S", "team": "Blue", "lane": "Base", "tier": "Core", "x": -106.5, "y": -4.8},
        {"id": "R_Mid_T1", "team": "Red", "lane": "Mid", "tier": "T1", "x": 21.5, "y": 0.0},
        {"id": "R_Mid_T2", "team": "Red", "lane": "Mid", "tier": "T2", "x": 56.0, "y": 0.0},
        {"id": "R_Mid_T3", "team": "Red", "lane": "Mid", "tier": "T3", "x": 92.0, "y": 0.0},
        {"id": "R_Top_T1", "team": "Red", "lane": "Top", "tier": "T1", "x": 34.5, "y": 47.0},
        {"id": "R_Top_T2", "team": "Red", "lane": "Top", "tier": "T2", "x": 72.5, "y": 61.5},
        {"id": "R_Top_T3", "team": "Red", "lane": "Top", "tier": "T3", "x": 92.0, "y": 43.0},
        {"id": "R_Bot_T1", "team": "Red", "lane": "Bot", "tier": "T1", "x": 34.5, "y": -49.0},
        {"id": "R_Bot_T2", "team": "Red", "lane": "Bot", "tier": "T2", "x": 72.5, "y": -61.5},
        {"id": "R_Bot_T3", "team": "Red", "lane": "Bot", "tier": "T3", "x": 92.0, "y": -43.0},
        {"id": "R_Core_T4_N", "team": "Red", "lane": "Base", "tier": "Core", "x": 106.5, "y": 4.8},
        {"id": "R_Core_T4_S", "team": "Red", "lane": "Base", "tier": "Core", "x": 106.5, "y": -4.8},
    ]

    bases = {
        "Blue": {
            "fountain": (-120.5, 0.0), "core": (-112.5, 0.0),
            "barracks": [(-101.0, 33.5), (-99.5, 0.0), (-101.0, -33.5)],
            "courtyardRadius": 17.5,
        },
        "Red": {
            "fountain": (120.5, 0.0), "core": (112.5, 0.0),
            "barracks": [(101.0, 33.5), (99.5, 0.0), (101.0, -33.5)],
            "courtyardRadius": 17.5,
        },
    }

    gate_pillars = []
    for side, sgn in [("Blue", -1.0), ("Red", 1.0)]:
        gate_pillars.extend([
            {"id": f"{side[0]}_TopGate_Out", "team": side, "lane": "Top", "x": round(sgn * 97.5, 2), "y": 47.2, "r": 1.2},
            {"id": f"{side[0]}_TopGate_In",  "team": side, "lane": "Top", "x": round(sgn * 90.8, 2), "y": 34.8, "r": 1.2},
            {"id": f"{side[0]}_MidGate_N",   "team": side, "lane": "Mid", "x": round(sgn * 92.8, 2), "y": 5.8,  "r": 1.2},
            {"id": f"{side[0]}_MidGate_S",   "team": side, "lane": "Mid", "x": round(sgn * 92.8, 2), "y": -5.8, "r": 1.2},
            {"id": f"{side[0]}_BotGate_In",  "team": side, "lane": "Bot", "x": round(sgn * 90.8, 2), "y": -34.8,"r": 1.2},
            {"id": f"{side[0]}_BotGate_Out", "team": side, "lane": "Bot", "x": round(sgn * 97.5, 2), "y": -47.2,"r": 1.2},
        ])

    # 5. All 20 Jungle Camps (6 Safe + 4 Adv per team) & 4 Neutral Objectives
    camps = []
    for side, sgn in [("Blue", -1.0), ("Red", 1.0)]:
        n_safe_buff = "Spirit of Vitality" if side == "Blue" else "Safe Heavy Trio"
        s_safe_buff = "Safe Heavy Trio" if side == "Blue" else "Spirit of Vitality"
        n_adv_buff = "Spirit of the Wanderer" if side == "Blue" else "Adv Skirmish Pack"
        s_adv_buff = "Adv Skirmish Pack" if side == "Blue" else "Spirit of the Wanderer"
        camps.extend([
            {"id": f"{side[0]}_S1N", "team": side, "zone": "Safe", "quadrant": "North", "archetype": n_safe_buff, "x": sgn * 74.0, "y": 21.5, "clearRadius": 4.2},
            {"id": f"{side[0]}_S2N", "team": side, "zone": "Safe", "quadrant": "North", "archetype": "Safe Mixed Pack", "x": sgn * 62.5, "y": 30.5, "clearRadius": 4.0},
            {"id": f"{side[0]}_S3N", "team": side, "zone": "Safe", "quadrant": "North", "archetype": "Safe Ancient Golems", "x": sgn * 75.5, "y": 44.5, "clearRadius": 4.2},
            {"id": f"{side[0]}_S1S", "team": side, "zone": "Safe", "quadrant": "South", "archetype": s_safe_buff, "x": sgn * 74.0, "y": -20.5, "clearRadius": 4.2},
            {"id": f"{side[0]}_S2S", "team": side, "zone": "Safe", "quadrant": "South", "archetype": "Safe Mixed Pack", "x": sgn * 62.5, "y": -30.5, "clearRadius": 4.0},
            {"id": f"{side[0]}_S3S", "team": side, "zone": "Safe", "quadrant": "South", "archetype": "Safe Ancient Golems", "x": sgn * 75.5, "y": -44.5, "clearRadius": 4.2},
            {"id": f"{side[0]}_A1N", "team": side, "zone": "Advanced", "quadrant": "North", "archetype": n_adv_buff, "x": sgn * 35.8, "y": 25.8, "clearRadius": 4.0},
            {"id": f"{side[0]}_A2N", "team": side, "zone": "Advanced", "quadrant": "North", "archetype": "Adv Solitary Sentinel", "x": sgn * 28.0, "y": 16.5, "clearRadius": 3.8},
            {"id": f"{side[0]}_A1S", "team": side, "zone": "Advanced", "quadrant": "South", "archetype": s_adv_buff, "x": sgn * 35.8, "y": -23.5, "clearRadius": 4.0},
            {"id": f"{side[0]}_A2S", "team": side, "zone": "Advanced", "quadrant": "South", "archetype": "Adv Solitary Sentinel", "x": sgn * 28.0, "y": -16.5, "clearRadius": 3.8},
        ])

    objectives = [
        {"id": "O1", "name": "North Siege Objective", "x": 7.5, "y": 26.5, "radius": 8.8, "opens": "West-SW River", "spawn_s": 1200, "respawn_s": 600},
        {"id": "O2", "name": "South Prosperity Objective", "x": -7.5, "y": -26.5, "radius": 8.8, "opens": "East-NE River", "spawn_s": 600, "respawn_s": 480},
        {"id": "RP_N", "name": "North River Wanderer", "x": -1.8, "y": 11.5, "radius": 3.2, "opens": "River Patrol", "spawn_s": 240, "respawn_s": 180},
        {"id": "RP_S", "name": "South River Wanderer", "x": 1.8, "y": -11.5, "radius": 3.2, "opens": "River Patrol", "spawn_s": 240, "respawn_s": 180},
    ]

    # 6. Organic Dota-Style Forests (~250+ individual trees: dense clusters, irregular fringes, juke trails, multi-spot cuts!)
    trees = []
    tid = 0

    def add_tree(x, y, role="woodland", cuttable=False, r=TREE_VISUAL_RADIUS):
        nonlocal tid
        tid += 1
        trees.append({"id": f"T{tid:03d}", "x": round(x, 2), "y": round(y, 2), "r": r, "role": role, "cuttable": cuttable})

    for side, sgn in [("Blue", -1.0), ("Red", 1.0)]:
        # (a) SEALED Great Ridge Cleft Trees (dense multi-layer cleft at |x|~47..51, y=±26..29 — >=1.0u off walls while sealing cleft!)
        for tx, ty, cut in [
            (49.0, 25.95, True), (49.0, 27.35, True), (49.0, 28.75, True),
            (47.6, 26.30, True), (47.6, 27.75, True), (47.6, 28.95, False), (50.5, 27.35, False),
        ]:
            add_tree(sgn * tx, ty, role="ridge_cleft_cut" if cut else "dense_thicket", cuttable=cut)
            add_tree(sgn * tx, -ty, role="ridge_cleft_cut" if cut else "dense_thicket", cuttable=cut)

        # (b) SEALED S3 Wing-to-Ridge Woodland (organic irregular staggered 2-row grove sealing S3 from instant Top/Bot lane shortcut!)
        # Leaves sparse navigable outer-lane edge while closing direct S3->Lane cut unless Tortuga eats through!
        wing_grove = [
            (66.2, 53.6, True), (65.4, 52.4, False), (64.2, 53.4, True), (62.8, 52.4, True), (61.4, 53.4, True),
            (60.0, 52.0, False), (58.6, 53.2, False), (58.8, 50.6, False),
            (65.2, 50.6, False), (63.6, 50.2, True), (61.8, 49.4, False), (59.8, 49.2, False),
        ]
        for tx, ty, cut in wing_grove:
            add_tree(sgn * tx, ty, role="wing_lane_cut" if cut else "dense_thicket", cuttable=cut)
            add_tree(sgn * tx, -ty, role="wing_lane_cut" if cut else "dense_thicket", cuttable=cut)

        # (c) TOP SOLO ORGANIC JUKE WOODLAND (clear of Top paved road/curb & clear of ridge_N_upper!)
        top_woodland = [
            # Inner dense pocket guarding Top lane corner near top_solo_bastion (cuttable emergent backdoor)
            (41.2, 44.5, False), (42.8, 45.2, False), (44.4, 46.2, True), (45.0, 47.2, True),
            # Outer north-wall staggered glade north of Top T1/T2 road (inside upper_floor, outside Top curb)
            (51.8, 66.2, False), (58.4, 67.6, False), (64.8, 67.4, True), (57.2, 67.4, False),
            (59.0, 67.8, False), (61.0, 67.6, True), (63.0, 67.4, False),
            # West shoulder pocket north of Top bend near (-44..48, 60..63)
            (46.2, 62.6, False), (48.0, 63.8, True), (49.8, 64.9, False),
        ]
        for tx, ty, cut in top_woodland:
            add_tree(sgn * tx, ty, role="top_juke_woodland", cuttable=cut)

        # (d) BOT DUO ASYMMETRIC SCATTERED COPSES (clear of Bot paved road/curb, inside widened lower_floor)
        bot_woodland = [
            # North-shoulder / inner jungle fringe clear of Bot road
            (46.0, -47.2, False), (44.2, -45.4, False), (42.6, -44.2, False),
            # South outer wall pocket clear south of Bot T2-to-T1 diagonal road
            (59.2, -67.6, True), (61.2, -67.8, False),
            (63.4, -67.6, False), (65.4, -67.2, False),
        ]
        for tx, ty, cut in bot_woodland:
            add_tree(sgn * tx, ty, role="bot_woodland", cuttable=cut)

        # (e) SAFE JUNGLE IRREGULAR GROVES & CONCEALMENT POCKETS (curving organically around corridors!)
        safe_groves_n = [
            # Base Courtyard Nook clusters behind Barracks along outer citadel shoulder (clear of Top/Bot paved gates)
            (114.6, 22.8, False), (116.2, 21.2, False), (113.0, 26.2, True), (111.5, 28.0, False),
            (115.6, 18.6, False), (117.2, 16.8, False), (114.2, 19.8, False),
            # Safe Mid-Base Elbow thickets (multi-spot cuttable back-alley through S1 flank, >=1.1u from base_mid_bastion!)
            (86.5, 11.8, False), (87.4, 10.6, False), (87.2, 13.4, True), (86.4, 15.0, False),
            # Safe S1-to-S2 interior woodland cluster
            (66.2, 23.8, False), (67.6, 25.5, True), (65.4, 26.4, False), (68.2, 27.6, False),
            # Safe Ridge-to-Mid pocket thicket (emergent cuttable shortcut from Mid T2 corridor into S2, clear of ridge_N_lower!)
            (59.4, 15.6, False), (60.6, 17.2, True), (59.0, 18.6, False), (60.8, 19.8, False),
            # S3 ridge shoulder flank (clear of Top/Bot bend)
            (83.8, 35.6, False), (85.4, 34.4, False), (83.2, 37.4, False), (85.0, 36.8, False),
        ]
        for tx, ty, cut in safe_groves_n:
            add_tree(sgn * tx, ty, role="safe_woodland", cuttable=cut)
            add_tree(sgn * tx, -ty, role="safe_woodland", cuttable=cut)

        # (f) ADVANCED JUNGLE IRREGULAR TREES (Organic vision breakers without choking corridors)
        adv_trees = [
            (20.6, 21.8, False), (22.4, 23.4, False), (23.6, 21.2, False),
            (41.8, 13.6, False), (43.2, 15.2, False), (42.5, 11.8, False),
            (20.6, -21.8, False), (22.4, -23.4, False), (23.6, -21.2, False),
            (41.8, -13.6, False), (43.2, -15.2, False), (42.5, -11.8, False),
        ]
        for tx, ty, cut in adv_trees:
            add_tree(sgn * tx, ty, role="adv_woodland", cuttable=cut)

    # Objective River Bank Woodland Clusters (180° rotational twin around O1 East / O2 West flanks)
    for tx, ty in [(-12.6, 35.2), (-14.4, 33.8), (-11.0, 36.8), (18.4, 18.2), (19.8, 19.6)]:
        add_tree(tx, ty, role="pit_woodland", cuttable=False)
        add_tree(-tx, -ty, role="pit_woodland", cuttable=False)

    # 7. Purposeful Varied Bushes (L-corners, extended side-lane trading strips, river guards, pit pockets; ZERO wall/tree/water overlaps!)
    bushes = []

    def add_bush(bid, purpose, spine):
        bushes.append({"id": bid, "purpose": purpose, "pts": ribbon_polygon(spine, samples_per_seg=8, cap_pts=8)})

    # 7A. Top Solo: Dry-Bank Split Trading Bushes (Bushes[0] keeps center+0.5 inside & center-6.0 outside/LOS!) + Top River Guard + Juke Pocket
    add_bush("top_lane_W", "lane_trading", [(-13.8, 49.0, 1.05), (-11.3, 49.8, 1.12), (-9.0, 50.4, 1.00)])
    add_bush("top_lane_E", "lane_trading", [(12.2, 49.8, 1.00), (14.4, 49.2, 1.10), (16.8, 48.6, 1.00)])
    for side, sgn in [("B", -1.0), ("R", 1.0)]:
        add_bush(f"{side}_top_riv_guard", "gank_guard", [(sgn * 18.5, 43.4, 1.0), (sgn * 21.8, 43.8, 1.1), (sgn * 25.0, 44.0, 1.0)])
        add_bush(f"{side}_top_wood_alcove", "lane_trading", [(sgn * 43.2, 50.5, 0.95), (sgn * 45.6, 51.4, 1.05)])

    # 7B. Bot Duo: Dry-Bank Curved Trading Bushes + Non-Self-Intersecting Tri-Bush + Corner Wrap
    add_bush("bot_lane_mid", "lane_trading", [(-16.2, -51.6, 0.88), (-14.0, -52.2, 0.94), (-11.8, -52.6, 0.88)])
    add_bush("bot_lane_W", "lane_trading", [(-26.6, -52.8, 0.95), (-23.6, -53.0, 1.02), (-20.6, -52.4, 0.95)])
    add_bush("bot_lane_E", "lane_trading", [(20.6, -52.4, 0.95), (23.6, -53.0, 1.02), (26.6, -52.8, 0.95)])
    for side, sgn in [("B", -1.0), ("R", 1.0)]:
        # Signature corner-wrapping Bot Tri-Bush L-chevron (gentle bend -> zero self-intersection, >=1.1u clear!)
        add_bush(f"{side}_bot_tribush", "gank_tribush", [(sgn * 28.0, -41.6, 0.95), (sgn * 30.6, -40.4, 1.02), (sgn * 33.4, -41.4, 0.95)])
        add_bush(f"{side}_bot_riv_mouth", "gank_tribush", [(sgn * 14.2, -45.0, 0.98), (sgn * 17.0, -43.8, 1.04), (sgn * 19.6, -43.6, 0.95)])

    # 7C. Mid River Pushed-Back Curved Brushes (shifted safely onto dry riverbanks > -0.35u)
    add_bush("B_mid_riv_N", "mid_river_pushed", [(-11.4, 10.0, 0.98), (-12.5, 12.8, 1.04), (-13.1, 15.8, 0.96)])
    add_bush("B_mid_riv_S", "mid_river_pushed", [(-13.4, -10.2, 0.88), (-14.2, -12.8, 0.94), (-14.8, -15.6, 0.88)])
    add_bush("R_mid_riv_N", "mid_river_pushed", [(13.4, 10.2, 0.88), (14.2, 12.8, 0.94), (14.8, 15.6, 0.88)])
    add_bush("R_mid_riv_S", "mid_river_pushed", [(11.4, -10.0, 0.98), (12.5, -12.8, 1.04), (13.1, -15.8, 0.96)])

    # 7D. Objective Bank Preparation & River Pixel Bushes (dry ground > -0.35u, zero wall overlap)
    add_bush("O1_riv_watch_W", "objective_vision", [(-10.5, 25.0, 1.05), (-10.2, 28.4, 1.1)])
    add_bush("O1_back_flank", "objective_vision", [(17.6, 36.8, 0.92), (20.2, 35.8, 0.98), (22.6, 34.4, 0.92)])
    add_bush("O2_riv_watch_E", "objective_vision", [(10.5, -25.0, 1.05), (10.2, -28.4, 1.1)])
    add_bush("O2_back_flank", "objective_vision", [(-24.8, -26.8, 0.92), (-24.6, -29.4, 0.96), (-23.8, -32.0, 0.92)])

    # 7E. Jungle Corner-Wrap Ambush & Safe Invade Watch Bushes
    for side, sgn in [("B", -1.0), ("R", 1.0)]:
        # Corner-wrapping L-bush in A1N northern gank corridor (zero wall overlap!)
        add_bush(f"{side}_adv_a1N_corridor", "jungle_ambush", [(sgn * 32.5, 34.2, 0.9), (sgn * 36.2, 34.4, 0.95), (sgn * 39.2, 35.2, 0.9)])
        add_bush(f"{side}_adv_a1S_corner", "jungle_ambush", [(sgn * 34.0, -31.6, 0.95), (sgn * 37.5, -32.2, 0.95)])
        add_bush(f"{side}_ridge_midgate_N", "jungle_ambush", [(sgn * 49.5, 7.2, 0.95), (sgn * 53.0, 6.8, 0.95)])
        add_bush(f"{side}_ridge_midgate_S", "jungle_ambush", [(sgn * 49.5, -7.2, 0.95), (sgn * 53.0, -6.8, 0.95)])
        add_bush(f"{side}_safe_s1N_mouth", "safe_invade_watch", [(sgn * 69.2, 18.0, 0.95), (sgn * 68.5, 21.2, 1.0)])
        add_bush(f"{side}_safe_s1S_mouth", "safe_invade_watch", [(sgn * 69.2, -18.0, 0.95), (sgn * 68.5, -21.2, 1.0)])
        add_bush(f"{side}_safe_s3N_watch", "safe_invade_watch", [(sgn * 68.0, 58.6, 0.95), (sgn * 71.5, 59.0, 0.95)])
        add_bush(f"{side}_safe_s3S_watch", "safe_invade_watch", [(sgn * 68.0, -58.6, 0.95), (sgn * 71.5, -59.0, 0.95)])

    # 8. Authored Bomb Planter Wall-Crossing Pairs (all verified within <= 6.2u standard hop budget, zero base thinning!)
    wall_hops = [
        {"id": "H_O1_backwall", "region": "O1 NE Pit Back-Wall", "from": (17.5, 29.0), "to": (8.5, 27.5)},
        {"id": "H_O1_north", "region": "O1 North Lip", "from": (7.2, 39.2), "to": (7.5, 29.5)},
        {"id": "H_O2_backwall", "region": "O2 SW Pit Back-Wall", "from": (-17.5, -29.0), "to": (-8.5, -27.5)},
        {"id": "H_O2_south", "region": "O2 South Lip", "from": (-7.2, -39.2), "to": (-7.5, -29.5)},
        {"id": "H_B_A1N_riv", "region": "Blue A1N Chevron Wall", "from": (-23.2, 26.0), "to": (-33.6, 26.2)},
        {"id": "H_B_A1S_riv", "region": "Blue A1S Arc Wall", "from": (-25.5, -23.0), "to": (-35.2, -23.5)},
        {"id": "H_B_MidN_tip", "region": "Blue Mid N Jaw Neck", "from": (-25.5, 13.8), "to": (-25.5, 3.2)},
        {"id": "H_B_MidS_tip", "region": "Blue Mid S Jaw Neck", "from": (-25.5, -13.8), "to": (-25.5, -3.2)},
        {"id": "H_B_S1N_back", "region": "Blue S1N Elbow Back-Wall", "from": (-87.8, 20.5), "to": (-76.5, 21.0)},
        {"id": "H_B_S3N_lane", "region": "Blue S3N Terrace -> Top T2", "from": (-75.2, 48.2), "to": (-75.5, 58.6)},
        {"id": "H_B_S3S_lane", "region": "Blue S3S Terrace -> Bot T2", "from": (-75.2, -48.2), "to": (-75.5, -58.6)},
        {"id": "H_B_Bot_Bounce", "region": "Blue Bot Angled Bounce Hop", "from": (-38.2, -32.2), "to": (-36.8, -44.2)},
        {"id": "H_R_A1N_riv", "region": "Red A1N Chevron Wall", "from": (23.2, 26.0), "to": (33.6, 26.2)},
        {"id": "H_R_A1S_riv", "region": "Red A1S Arc Wall", "from": (25.5, -23.0), "to": (35.2, -23.5)},
        {"id": "H_R_S1S_back", "region": "Red S1S Pillar Gap / Elbow", "from": (87.5, -16.0), "to": (76.2, -17.0)},
        {"id": "H_R_S3N_lane", "region": "Red S3N Terrace -> Top T2", "from": (75.2, 48.2), "to": (75.5, 58.6)},
        {"id": "H_R_MidN_tip", "region": "Red Mid N Jaw Neck", "from": (25.5, 13.8), "to": (25.5, 3.2)},
        {"id": "H_R_Bot_Bounce", "region": "Red Bot Angled Bounce Hop", "from": (38.2, -32.2), "to": (36.8, -44.2)},
    ]

    # 9. Elevation & Region Metadata (River -0.75u, Main Floor 0.00u, Elevated Bases +0.90u)
    elevation_spec = {
        "riverElevation": -0.75,
        "mainElevation": 0.0,
        "baseElevation": 0.90,
        "baseRampXStart": 88.0,
        "baseRampXEnd": 97.0,
        "riverBankTransitionU": 4.2,
    }

    return {
        "name": "The Sylvan Meridian V2 (v0.4.0 Refined 6v6 Battlefield)",
        "bounds": {"xMin": WORLD_X_MIN, "xMax": WORLD_X_MAX, "yMin": WORLD_Y_MIN, "yMax": WORLD_Y_MAX},
        "island": island_poly.tolist(),
        "floorBoundary": floor_poly.tolist(),
        "river": river_poly.tolist(),
        "walls": walls,
        "lanes": lanes,
        "towers": towers,
        "bases": bases,
        "gatePillars": gate_pillars,
        "camps": camps,
        "objectives": objectives,
        "trees": trees,
        "bushes": [{"id": b["id"], "purpose": b["purpose"], "pts": b["pts"].tolist()} for b in bushes],
        "wallHops": wall_hops,
        "elevation": elevation_spec,
    }


# ---------------------------------------------------------------------------
# Rasterization, Elevation Field & Computational Geometry / Dijkstra Engine
# ---------------------------------------------------------------------------
def world_to_px(x, y):
    return (x - WORLD_X_MIN) / CELL_SIZE, (WORLD_Y_MAX - y) / CELL_SIZE


def rasterize_polygon(mask_w, mask_h, poly):
    img = Image.new("L", (mask_w, mask_h), 0)
    draw = ImageDraw.Draw(img)
    pts = [world_to_px(p[0], p[1]) for p in poly]
    draw.polygon(pts, fill=255)
    return np.asarray(img) > 0


def build_grid_masks(spec):
    w = int(round((WORLD_X_MAX - WORLD_X_MIN) / CELL_SIZE))
    h = int(round((WORLD_Y_MAX - WORLD_Y_MIN) / CELL_SIZE))

    island_mask = rasterize_polygon(w, h, spec["island"])
    floor_mask = rasterize_polygon(w, h, spec["floorBoundary"]) & island_mask
    perimeter_wall_mask = island_mask & (~floor_mask)
    river_mask = rasterize_polygon(w, h, spec["river"]) & floor_mask

    interior_wall_mask = np.zeros((h, w), dtype=bool)
    for wall in spec["walls"]:
        interior_wall_mask |= rasterize_polygon(w, h, wall["pts"])
    interior_wall_mask &= floor_mask
    wall_mask = perimeter_wall_mask | interior_wall_mask

    bush_mask = np.zeros((h, w), dtype=bool)
    for bush in spec["bushes"]:
        bush_mask |= rasterize_polygon(w, h, bush["pts"])
    bush_mask &= floor_mask

    yy, xx = np.mgrid[0:h, 0:w]
    wx = WORLD_X_MIN + (xx + 0.5) * CELL_SIZE
    wy = WORLD_Y_MAX - (yy + 0.5) * CELL_SIZE

    struct_mask = np.zeros((h, w), dtype=bool)
    for t in spec["towers"]:
        struct_mask |= ((wx - t["x"]) ** 2 + (wy - t["y"]) ** 2) <= TOWER_COLLISION_RADIUS ** 2
    for b in spec["bases"].values():
        cx, cy = b["core"]
        struct_mask |= ((wx - cx) ** 2 + (wy - cy) ** 2) <= CORE_RADIUS ** 2
        for bx, by in b["barracks"]:
            struct_mask |= ((wx - bx) ** 2 + (wy - by) ** 2) <= BARRACK_RADIUS ** 2

    tree_mask_all = np.zeros((h, w), dtype=bool)
    tree_mask_noncut = np.zeros((h, w), dtype=bool)
    for tr in spec["trees"]:
        m = ((wx - tr["x"]) ** 2 + (wy - tr["y"]) ** 2) <= TREE_COLLISION_RADIUS ** 2
        tree_mask_all |= m
        if not tr["cuttable"]:
            tree_mask_noncut |= m

    blocked_all = (~island_mask) | wall_mask | tree_mask_all | struct_mask
    blocked_cut = (~island_mask) | wall_mask | tree_mask_noncut | struct_mask
    walkable_raw = ~blocked_all

    dist_all = ndimage.distance_transform_edt(~blocked_all) * CELL_SIZE
    dist_cut = ndimage.distance_transform_edt(~blocked_cut) * CELL_SIZE
    nav_all = dist_all >= UNIT_RADIUS
    nav_cut = dist_cut >= UNIT_RADIUS

    not_interior_wall = (~interior_wall_mask) & island_mask
    wall_half_thick = ndimage.distance_transform_edt(~not_interior_wall) * CELL_SIZE

    # Continuous physical elevation field: River = -0.75u, Main Floor = 0.00u, Elevated Citadels = +0.90u
    elev_cfg = spec["elevation"]
    abs_x = np.abs(wx)
    r_dist = ndimage.distance_transform_edt(~river_mask) * CELL_SIZE
    river_factor = np.clip(1.0 - r_dist / elev_cfg["riverBankTransitionU"], 0.0, 1.0)
    # Smooth step for riverbanks and base ramps
    river_smooth = river_factor * river_factor * (3.0 - 2.0 * river_factor)
    base_t = np.clip((abs_x - elev_cfg["baseRampXStart"]) / (elev_cfg["baseRampXEnd"] - elev_cfg["baseRampXStart"]), 0.0, 1.0)
    base_smooth = base_t * base_t * (3.0 - 2.0 * base_t)
    elevation = elev_cfg["riverElevation"] * river_smooth + elev_cfg["baseElevation"] * base_smooth

    return {
        "w": w, "h": h, "wx": wx, "wy": wy,
        "island": island_mask, "floor": floor_mask,
        "perimeter_wall": perimeter_wall_mask, "interior_wall": interior_wall_mask,
        "river": river_mask, "wall": wall_mask, "bush": bush_mask, "struct": struct_mask,
        "trees_all": tree_mask_all, "trees_noncut": tree_mask_noncut,
        "walkable_raw": walkable_raw,
        "dist_all": dist_all, "dist_cut": dist_cut,
        "nav_all": nav_all, "nav_cut": nav_cut,
        "wall_half_thick": wall_half_thick,
        "elevation": elevation,
    }


def downsample_nav(m):
    s = (
        m[0::NAV_STEP, 0::NAV_STEP].astype(np.uint8)
        + m[0::NAV_STEP, 1::NAV_STEP].astype(np.uint8)
        + m[1::NAV_STEP, 0::NAV_STEP].astype(np.uint8)
        + m[1::NAV_STEP, 1::NAV_STEP].astype(np.uint8)
    )
    return s >= 2


def world_to_nav(x, y, nav_shape):
    nh, nw = nav_shape
    nx = int(round((x - WORLD_X_MIN) / (CELL_SIZE * NAV_STEP) - 0.5))
    ny = int(round((WORLD_Y_MAX - y) / (CELL_SIZE * NAV_STEP) - 0.5))
    return max(0, min(nw - 1, nx)), max(0, min(nh - 1, ny))


def nav_to_world(nx, ny):
    return float(WORLD_X_MIN + (nx + 0.5) * CELL_SIZE * NAV_STEP), float(WORLD_Y_MAX - (ny + 0.5) * CELL_SIZE * NAV_STEP)


def snap_nav(nav_grid, pt):
    nx, ny = world_to_nav(pt[0], pt[1], nav_grid.shape)
    if nav_grid[ny, nx]:
        return nx, ny
    nh, nw = nav_grid.shape
    for r in range(1, 20):
        best, best_d = None, 1e9
        for dy in range(-r, r + 1):
            for dx in range(-r, r + 1):
                if abs(dx) != r and abs(dy) != r:
                    continue
                x2, y2 = nx + dx, ny + dy
                if 0 <= x2 < nw and 0 <= y2 < nh and nav_grid[y2, x2]:
                    d = dx * dx + dy * dy
                    if d < best_d:
                        best_d = d
                        best = (x2, y2)
        if best is not None:
            return best
    raise RuntimeError(f"Point {pt} has no nearby navigable ground!")


def dijkstra_field(nav_grid, src_pt):
    nh, nw = nav_grid.shape
    sx, sy = snap_nav(nav_grid, src_pt)
    step_u = CELL_SIZE * NAV_STEP
    diag_u = step_u * math.sqrt(2.0)
    dist = np.full((nh, nw), np.inf, dtype=np.float64)
    parent_x = np.full((nh, nw), -1, dtype=np.int16)
    parent_y = np.full((nh, nw), -1, dtype=np.int16)
    dist[sy, sx] = 0.0
    pq = [(0.0, sx, sy)]
    nbrs = [
        (1, 0, step_u), (-1, 0, step_u), (0, 1, step_u), (0, -1, step_u),
        (1, 1, diag_u), (1, -1, diag_u), (-1, 1, diag_u), (-1, -1, diag_u),
    ]
    while pq:
        d, x, y = heapq.heappop(pq)
        if d > dist[y, x]:
            continue
        for dx, dy, cost in nbrs:
            x2, y2 = x + dx, y + dy
            if 0 <= x2 < nw and 0 <= y2 < nh and nav_grid[y2, x2]:
                nd = d + cost
                if nd < dist[y2, x2]:
                    dist[y2, x2] = nd
                    parent_x[y2, x2] = x
                    parent_y[y2, x2] = y
                    heapq.heappush(pq, (nd, x2, y2))
    return dist, parent_x, parent_y, (sx, sy)


def extract_path(nav_grid, field_tuple, dst_pt):
    dist, px, py, src = field_tuple
    tx, ty = snap_nav(nav_grid, dst_pt)
    d = float(dist[ty, tx])
    pts = []
    cx, cy = tx, ty
    while cx >= 0 and cy >= 0:
        pts.append(nav_to_world(cx, cy))
        if (cx, cy) == src:
            break
        nx, ny = int(px[cy, cx]), int(py[cy, cx])
        if nx < 0:
            break
        cx, cy = nx, ny
    pts.reverse()
    return d, pts


def tsp_tour(pts, dist_fn):
    n = len(pts)
    dmat = [[dist_fn(i, j) for j in range(n)] for i in range(n)]
    best, best_order = 1e18, None
    for perm in itertools.permutations(range(1, n)):
        order = (0,) + perm
        cost = sum(dmat[order[k]][order[k + 1]] for k in range(n - 1)) + dmat[order[-1]][order[0]]
        if cost < best:
            best, best_order = cost, order
    return best, [pts[i] for i in best_order] + [pts[best_order[0]]]


# ---------------------------------------------------------------------------
# Full Quantitative Audit: All-10-Camp Separation @ 2.40 u/s + Parity + Hops
# ---------------------------------------------------------------------------
def validate_and_measure(spec, masks):
    island_px = int(masks["island"].sum())
    floor_px = int(masks["floor"].sum())
    walk_px = int(masks["walkable_raw"].sum())
    wall_px = int(masks["wall"].sum())
    int_wall_px = int(masks["interior_wall"].sum())
    tree_px = int((masks["trees_all"] & ~masks["wall"] & masks["island"]).sum())
    river_walk_px = int((masks["river"] & masks["walkable_raw"]).sum())
    bush_walk_px = int((masks["bush"] & masks["walkable_raw"]).sum())

    labeled, n_comp = ndimage.label(masks["nav_all"], structure=np.ones((3, 3), dtype=int))
    comp_sizes = np.bincount(labeled.ravel())[1:]
    main_comp = int(np.argmax(comp_sizes)) + 1 if n_comp > 0 else 0
    isolated_px = int(comp_sizes.sum() - comp_sizes[main_comp - 1]) if n_comp > 1 else 0

    nav_all = downsample_nav(masks["nav_all"])
    nav_cut = downsample_nav(masks["nav_cut"])

    bush_warnings = []
    for b in spec["bushes"]:
        bm = rasterize_polygon(masks["w"], masks["h"], b["pts"])
        tot = int(bm.sum())
        bad = int((bm & (masks["wall"] | masks["trees_all"] | masks["struct"])).sum())
        if bad > 0:
            bush_warnings.append((b["id"], bad, tot))

    tree_warnings = []
    for tr in spec["trees"]:
        for c in spec["camps"]:
            if math.hypot(tr["x"] - c["x"], tr["y"] - c["y"]) < 3.4:
                tree_warnings.append((tr["id"], "near_camp", c["id"]))
        for tw in spec["towers"]:
            if math.hypot(tr["x"] - tw["x"], tr["y"] - tw["y"]) < 2.8:
                tree_warnings.append((tr["id"], "near_tower", tw["id"]))

    field_cache = {}
    field_cut_cache = {}

    def get_field(_unused_key, pt, cut=False):
        cache = field_cut_cache if cut else field_cache
        grid = nav_cut if cut else nav_all
        ckey = (round(float(pt[0]), 3), round(float(pt[1]), 3))
        if ckey not in cache:
            cache[ckey] = dijkstra_field(grid, pt)
        return cache[ckey]

    bf = spec["bases"]["Blue"]["fountain"]
    bf_field = get_field("B_Fountain", bf)
    unreachable = []
    for tw in spec["towers"]:
        d, _ = extract_path(nav_all, bf_field, (tw["x"], tw["y"]))
        if not math.isfinite(d):
            unreachable.append(tw["id"])
    for c in spec["camps"]:
        d, _ = extract_path(nav_all, bf_field, (c["x"], c["y"]))
        if not math.isfinite(d):
            unreachable.append(c["id"])
    for o in spec["objectives"]:
        d, _ = extract_path(nav_all, bf_field, (o["x"], o["y"]))
        if not math.isfinite(d):
            unreachable.append(o["id"])

    sample_paths = {}

    def record_route(name, p1, p2, cut=False):
        grid = nav_cut if cut else nav_all
        f = get_field(f"{p1}", p1, cut=cut)
        d, pts = extract_path(grid, f, p2)
        sample_paths[name] = {
            "dist_u": round(d, 2),
            "t_240": round(d / PRIMARY_SPEED, 1),
            "t_267": round(d / 2.67, 1),
            "t_375": round(d / 3.75, 1),
            "pts": [[round(p[0], 2), round(p[1], 2)] for p in pts[::2]] + ([[round(pts[-1][0], 2), round(pts[-1][1], 2)]] if pts else []),
        }
        return d

    lane_metrics = {}
    for lname, pts in spec["lanes"].items():
        total_len = poly_len(pts)
        t1_b = next(t for t in spec["towers"] if t["team"] == "Blue" and t["lane"] == lname and t["tier"] == "T1")
        t1_r = next(t for t in spec["towers"] if t["team"] == "Red" and t["lane"] == lname and t["tier"] == "T1")
        t1_d = record_route(f"lane_{lname}_T1_to_T1", (t1_b["x"] + 1.6, t1_b["y"]), (t1_r["x"] - 1.6, t1_r["y"]))
        lane_metrics[lname] = {
            "centerline_u": round(total_len, 1),
            "t1_to_t1_u": round(t1_d, 1),
            "t1_to_t1_s_240": round(t1_d / PRIMARY_SPEED, 1),
            "t1_to_t1_s_290": round(t1_d / 2.90, 1),
            "t1_to_t1_s_375": round(t1_d / 3.75, 1),
        }

    fountain_routes = {}
    for team in ["Blue", "Red"]:
        fp = spec["bases"][team]["fountain"]
        sgn = -1.0 if team == "Blue" else 1.0
        tc = team[0]
        m1 = next(t for t in spec["towers"] if t["id"] == f"{tc}_Mid_T1")
        t1 = next(t for t in spec["towers"] if t["id"] == f"{tc}_Top_T1")
        b1 = next(t for t in spec["towers"] if t["id"] == f"{tc}_Bot_T1")
        fountain_routes[f"{team}_Fountain_to_Mid_T1"] = record_route(f"{team}_to_MidT1", fp, (m1["x"] + sgn * 1.6, m1["y"]))
        fountain_routes[f"{team}_Fountain_to_Mid_Clash"] = record_route(f"{team}_to_MidClash", fp, (0.0, 0.0))
        fountain_routes[f"{team}_Fountain_to_Top_T1"] = record_route(f"{team}_to_TopT1", fp, (t1["x"] + sgn * 1.6, t1["y"]))
        fountain_routes[f"{team}_Fountain_to_Top_Clash"] = record_route(f"{team}_to_TopClash", fp, (0.0, 46.5))
        fountain_routes[f"{team}_Fountain_to_Bot_T1"] = record_route(f"{team}_to_BotT1", fp, (b1["x"] + sgn * 1.6, b1["y"]))
        fountain_routes[f"{team}_Fountain_to_Bot_Clash"] = record_route(f"{team}_to_BotClash", fp, (0.0, -49.5))

    rotations = {
        "Mid_to_Top": record_route("rot_Mid_to_Top", (0.0, 0.0), (0.0, 46.5)),
        "Mid_to_Bot": record_route("rot_Mid_to_Bot", (0.0, 0.0), (0.0, -49.5)),
        "Top_to_Bot_river": record_route("rot_Top_to_Bot", (0.0, 46.5), (0.0, -49.5)),
        "Mid_to_O1": record_route("rot_Mid_to_O1", (0.0, 0.0), (7.5, 26.5)),
        "Mid_to_O2": record_route("rot_Mid_to_O2", (0.0, 0.0), (-7.5, -26.5)),
    }

    camp_by_id = {c["id"]: (c["x"], c["y"]) for c in spec["camps"]}
    jungle_metrics = {}
    all_camp_matrix = {}

    targets_std = {
        "TopClash": (0.0, 46.5),
        "MidClash": (0.0, 0.0),
        "BotClash": (0.0, -49.5),
        "O1": (7.5, 26.5),
        "O2": (-7.5, -26.5),
        "RiverN": (-1.8, 11.5),
        "RiverS": (1.8, -11.5),
    }

    for team in ["Blue", "Red"]:
        tc = team[0]
        sgn = -1.0 if team == "Blue" else 1.0
        safe_nodes = [camp_by_id[f"{tc}_{k}"] for k in ["S1N", "S2N", "S3N", "S3S", "S2S", "S1S"]]
        adv_nodes = [camp_by_id[f"{tc}_{k}"] for k in ["A1N", "A2N", "A2S", "A1S"]]
        safe_d, safe_order = tsp_tour(safe_nodes, lambda i, j: extract_path(nav_all, get_field(f"{tc}_safe_{i}", safe_nodes[i]), safe_nodes[j])[0])
        adv_d, adv_order = tsp_tour(adv_nodes, lambda i, j: extract_path(nav_all, get_field(f"{tc}_adv_{i}", adv_nodes[i]), adv_nodes[j])[0])

        safe_poly, adv_poly = [], []
        for k in range(len(safe_order) - 1):
            _, seg = extract_path(nav_all, get_field(f"sseg_{tc}_{k}", safe_order[k]), safe_order[k + 1])
            safe_poly.extend(seg[::2])
        for k in range(len(adv_order) - 1):
            _, seg = extract_path(nav_all, get_field(f"aseg_{tc}_{k}", adv_order[k]), adv_order[k + 1])
            adv_poly.extend(seg[::2])
        sample_paths[f"{team}_Safe_Tour"] = {"dist_u": round(safe_d, 1), "pts": [[round(p[0], 2), round(p[1], 2)] for p in safe_poly]}
        sample_paths[f"{team}_Adv_Tour"] = {"dist_u": round(adv_d, 1), "pts": [[round(p[0], 2), round(p[1], 2)] for p in adv_poly]}

        # Full all-10-camp matrix (Sec. 9: baseline + tree-cut + Trailblazer +15% time at 2.40 u/s)
        # Reuses symmetric 7-target Dijkstra fields (14 runs total across both teams instead of 40!)
        for ck in ["S1N", "S2N", "S3N", "S1S", "S2S", "S3S", "A1N", "A2N", "A2S", "A1S"]:
            cid = f"{tc}_{ck}"
            cxy = camp_by_id[cid]
            cx, cy = snap_nav(nav_all, cxy)
            cx_c, cy_c = snap_nav(nav_cut, cxy)
            row = {}
            for tk, tpt in targets_std.items():
                f_n = get_field(tk, tpt, cut=False)
                f_c = get_field(tk, tpt, cut=True)
                dn = float(f_n[0][cy, cx])
                dc = float(f_c[0][cy_c, cx_c])
                row[tk] = {
                    "u": round(dn, 1),
                    "s_240": round(dn / PRIMARY_SPEED, 1),
                    "cut_u": round(dc, 1),
                    "cut_s_240": round(dc / PRIMARY_SPEED, 1),
                    "tb_s_240": round(dn / (PRIMARY_SPEED * TRAILBLAZER_BONUS), 1),
                }
            # Fastest lane gank distance & time
            min_lane = min(row["TopClash"]["u"], row["MidClash"]["u"], row["BotClash"]["u"])
            min_lane_cut = min(row["TopClash"]["cut_u"], row["MidClash"]["cut_u"], row["BotClash"]["cut_u"])
            row["fastest_lane_u"] = round(min_lane, 1)
            row["fastest_lane_s_240"] = round(min_lane / PRIMARY_SPEED, 1)
            row["fastest_lane_cut_u"] = round(min_lane_cut, 1)
            row["fastest_lane_cut_s_240"] = round(min_lane_cut / PRIMARY_SPEED, 1)
            all_camp_matrix[cid] = row

        # Record representative visual routes
        s2a_ground = record_route(f"{team}_S2N_to_A1N_ground", camp_by_id[f"{tc}_S2N"], camp_by_id[f"{tc}_A1N"], cut=False)
        s2a_treecut = record_route(f"{team}_S2N_to_A1N_treecut", camp_by_id[f"{tc}_S2N"], camp_by_id[f"{tc}_A1N"], cut=True)
        s3_lane_ground = record_route(f"{team}_S3N_to_TopLane_ground", camp_by_id[f"{tc}_S3N"], (sgn * 54.0, 62.0), cut=False)
        s3_lane_treecut = record_route(f"{team}_S3N_to_TopLane_treecut", camp_by_id[f"{tc}_S3N"], (sgn * 54.0, 62.0), cut=True)
        record_route(f"{team}_Adv_gank_Top", camp_by_id[f"{tc}_A1N"], (0.0, 46.5))
        record_route(f"{team}_Adv_gank_Mid", camp_by_id[f"{tc}_A2N"], (0.0, 0.0))
        record_route(f"{team}_Adv_gank_Bot", camp_by_id[f"{tc}_A1S"], (0.0, -49.5))
        record_route(f"{team}_Safe_gank_Best", camp_by_id[f"{tc}_S1N"], (0.0, 0.0))

        safe_gank_min = min(all_camp_matrix[f"{tc}_{k}"]["fastest_lane_u"] for k in ["S1N", "S2N", "S3N", "S1S", "S2S", "S3S"])
        adv_gank_min = min(all_camp_matrix[f"{tc}_{k}"]["fastest_lane_u"] for k in ["A1N", "A2N", "A1S", "A2S"])
        safe_mean_lane = sum(all_camp_matrix[f"{tc}_{k}"]["fastest_lane_u"] for k in ["S1N", "S2N", "S3N", "S1S", "S2S", "S3S"]) / 6.0
        adv_mean_lane = sum(all_camp_matrix[f"{tc}_{k}"]["fastest_lane_u"] for k in ["A1N", "A2N", "A1S", "A2S"]) / 4.0

        jungle_metrics[team] = {
            "safe_closed_tour_u": round(safe_d, 1),
            "safe_closed_tour_s_240": round(safe_d / PRIMARY_SPEED, 1),
            "adv_closed_tour_u": round(adv_d, 1),
            "adv_closed_tour_s_240": round(adv_d / PRIMARY_SPEED, 1),
            "s2_to_a1_ground_u": round(s2a_ground, 1),
            "s2_to_a1_treecut_u": round(s2a_treecut, 1),
            "s3_to_lane_ground_u": round(s3_lane_ground, 1),
            "s3_to_lane_treecut_u": round(s3_lane_treecut, 1),
            "safe_min_gank_u": round(safe_gank_min, 1),
            "adv_min_gank_u": round(adv_gank_min, 1),
            "safe_mean_gank_u": round(safe_mean_lane, 1),
            "adv_mean_gank_u": round(adv_mean_lane, 1),
            "safe_vs_adv_gank_ratio": round(safe_mean_lane / max(1e-6, adv_mean_lane), 2),
        }

    hop_results = []
    for hspec in spec["wallHops"]:
        p1, p2 = hspec["from"], hspec["to"]
        ts = np.linspace(0.0, 1.0, 90)
        xs = p1[0] + ts * (p2[0] - p1[0])
        ys = p1[1] + ts * (p2[1] - p1[1])
        pxs = np.clip(np.round((xs - WORLD_X_MIN) / CELL_SIZE).astype(int), 0, masks["w"] - 1)
        pys = np.clip(np.round((WORLD_Y_MAX - ys) / CELL_SIZE).astype(int), 0, masks["h"] - 1)
        in_wall = masks["wall"][pys, pxs]
        wall_cross_u = float(in_wall.sum()) / len(ts) * math.hypot(p2[0] - p1[0], p2[1] - p1[1])
        start_clear = float(masks["dist_all"][pys[0], pxs[0]])
        end_clear = float(masks["dist_all"][pys[-1], pxs[-1]])
        walk_d, _ = extract_path(nav_all, get_field(f"hop_{hspec['id']}", p1), p2)
        direct_d = math.hypot(p2[0] - p1[0], p2[1] - p1[1])
        hop_results.append({
            "id": hspec["id"], "region": hspec["region"],
            "from": list(p1), "to": list(p2),
            "wall_thickness_u": round(wall_cross_u, 2),
            "direct_hop_u": round(direct_d, 2),
            "walk_detour_u": round(walk_d, 1),
            "saved_u": round(walk_d - direct_d, 1),
            "start_clr_u": round(start_clear, 2),
            "end_clr_u": round(end_clear, 2),
        })

    parity_checks = {}
    for k in ["Fountain_to_Mid_T1", "Fountain_to_Mid_Clash", "Fountain_to_Top_T1", "Fountain_to_Top_Clash", "Fountain_to_Bot_T1", "Fountain_to_Bot_Clash"]:
        db, dr = fountain_routes[f"Blue_{k}"], fountain_routes[f"Red_{k}"]
        parity_checks[k] = {"blue_u": round(db, 1), "red_u": round(dr, 1), "diff_pct": round(abs(db - dr) / max(1e-6, 0.5 * (db + dr)) * 100.0, 2)}
    for jk in ["safe_closed_tour_u", "adv_closed_tour_u", "safe_mean_gank_u", "adv_mean_gank_u"]:
        db, dr = jungle_metrics["Blue"][jk], jungle_metrics["Red"][jk]
        parity_checks[jk] = {"blue_u": round(db, 1), "red_u": round(dr, 1), "diff_pct": round(abs(db - dr) / max(1e-6, 0.5 * (db + dr)) * 100.0, 2)}

    return {
        "dimensions_u": {"playable_length_x": 250.0, "max_width_home_y": 140.0, "central_waist_y": 108.0, "canvas": [268.0, 168.0]},
        "primary_speed_u_s": PRIMARY_SPEED,
        "speed_presets": SPEED_PRESETS,
        "area_breakdown_pct": {
            "walkable_of_floor": round(100.0 * walk_px / floor_px, 1),
            "interior_walls_of_floor": round(100.0 * int_wall_px / floor_px, 1),
            "walkable_of_island": round(100.0 * walk_px / island_px, 1),
            "hard_walls_of_island": round(100.0 * wall_px / island_px, 1),
            "trees_outside_walls": round(100.0 * tree_px / floor_px, 1),
            "river_of_floor": round(100.0 * river_walk_px / floor_px, 1),
            "bush_of_floor": round(100.0 * bush_walk_px / floor_px, 1),
        },
        "counts": {
            "towers": len(spec["towers"]),
            "camps": len(spec["camps"]),
            "objectives": len(spec["objectives"]),
            "trees": len(spec["trees"]),
            "cuttable_shortcut_trees": sum(1 for t in spec["trees"] if t["cuttable"]),
            "bushes": len(spec["bushes"]),
            "wall_masses": len(spec["walls"]),
            "verified_wall_hops": len(hop_results),
        },
        "connectivity": {
            "nav_components": n_comp,
            "isolated_nav_pixels": isolated_px,
            "unreachable_landmarks": unreachable,
            "bush_wall_or_tree_overlaps": bush_warnings,
            "tree_camp_or_tower_warnings": tree_warnings,
        },
        "lanes": lane_metrics,
        "fountain_travel_u": {k: round(v, 1) for k, v in fountain_routes.items()},
        "rotations_u": {k: round(v, 1) for k, v in rotations.items()},
        "jungle_by_team": jungle_metrics,
        "all_camp_matrix": all_camp_matrix,
        "parity_checks": parity_checks,
        "wall_hops": hop_results,
        "sample_paths": sample_paths,
    }


# ---------------------------------------------------------------------------
# SVG Export, High-DPI Diagnostic Renders (01-08) & Interactive HTML Viewer
# ---------------------------------------------------------------------------
def export_svg(spec, path):
    w, h = 268, 168
    parts = [
        f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="-134 -84 {w} {h}" width="{w * 5}" height="{h * 5}">',
        '<defs><style>.lbl{font-family:system-ui,sans-serif;font-weight:700;fill:#f3eedb;text-anchor:middle}</style></defs>',
        '<rect x="-134" y="-84" width="268" height="168" fill="#10151a"/>',
        '<g transform="scale(1,-1)">',
    ]
    def pts_str(pts):
        return " ".join(f"{p[0]:.2f},{p[1]:.2f}" for p in pts)

    parts.append(f'<polygon points="{pts_str(spec["island"])}" fill="{COL_WALL}" stroke="#2f3842" stroke-width="0.6"/>')
    parts.append('<clipPath id="floorClip"><polygon points="' + pts_str(spec["floorBoundary"]) + '"/></clipPath>')
    parts.append(f'<polygon points="{pts_str(spec["floorBoundary"])}" fill="{COL_GROUND}" stroke="#12161b" stroke-width="0.4"/>')
    parts.append('<g clip-path="url(#floorClip)">')
    for side, b in spec.get("bases", {}).items():
        cx, cy = b["core"]
        parts.append(f'<circle cx="{cx}" cy="{cy}" r="19.0" fill="{COL_BASE_PLAZA}" opacity="0.92" stroke="{COL_ROAD_CURB}" stroke-width="0.4"/>')
    for lname, pts in spec.get("lanes", {}).items():
        w_curb = 8.4 if lname == "Bot" else 7.6
        w_road = 7.0 if lname == "Bot" else 6.2
        parts.append(f'<polyline points="{pts_str(pts)}" fill="none" stroke="{COL_ROAD_CURB}" stroke-width="{w_curb}" stroke-linecap="round" stroke-linejoin="round" opacity="0.55"/>')
        parts.append(f'<polyline points="{pts_str(pts)}" fill="none" stroke="{COL_ROAD}" stroke-width="{w_road}" stroke-linecap="round" stroke-linejoin="round"/>')
    parts.append(f'<polygon points="{pts_str(spec["river"])}" fill="{COL_RIVER}" opacity="0.86"/>')
    for b in spec["bushes"]:
        parts.append(f'<polygon points="{pts_str(b["pts"])}" fill="{COL_BUSH}" stroke="{COL_BUSH_EDGE}" stroke-width="0.24"/>')
    for wall in spec["walls"]:
        parts.append(f'<polygon points="{pts_str(wall["pts"])}" fill="{COL_WALL}"/>')
    parts.append('</g>')
    for tr in spec["trees"]:
        c = COL_TREE_CUT if tr["cuttable"] else COL_TREE
        parts.append(f'<circle cx="{tr["x"]}" cy="{tr["y"]}" r="{tr["r"]}" fill="{c}" stroke="{COL_TREE_EDGE}" stroke-width="0.18"/>')
    for side, b in spec["bases"].items():
        col = COL_BLUE if side == "Blue" else COL_RED
        fx, fy = b["fountain"]
        cx, cy = b["core"]
        parts.append(f'<circle cx="{fx}" cy="{fy}" r="4.6" fill="{col}" opacity="0.35" stroke="#fff" stroke-width="0.3"/>')
        parts.append(f'<circle cx="{cx}" cy="{cy}" r="2.4" fill="{col}" stroke="#fff" stroke-width="0.4"/>')
        for bx, by in b["barracks"]:
            parts.append(f'<circle cx="{bx}" cy="{by}" r="1.25" fill="{col}" stroke="#fff" stroke-width="0.25"/>')
    for tw in spec["towers"]:
        col = COL_BLUE if tw["team"] == "Blue" else COL_RED
        parts.append(f'<circle cx="{tw["x"]}" cy="{tw["y"]}" r="1.15" fill="{col}" stroke="#fff" stroke-width="0.28"/>')
    for c in spec["camps"]:
        col = COL_SAFE if c["zone"] == "Safe" else COL_ADV
        parts.append(f'<circle cx="{c["x"]}" cy="{c["y"]}" r="1.35" fill="{col}" stroke="#111" stroke-width="0.25"/>')
    for o in spec["objectives"]:
        r = 2.4 if o["id"].startswith("O") else 1.4
        parts.append(f'<circle cx="{o["x"]}" cy="{o["y"]}" r="{r}" fill="{COL_OBJ}" stroke="#fff" stroke-width="0.3"/>')
    parts.append('</g></svg>')
    Path(path).write_text("\n".join(parts), encoding="utf-8")


def setup_fig(xlim=(WORLD_X_MIN, WORLD_X_MAX), ylim=(WORLD_Y_MIN, WORLD_Y_MAX), figsize=(16.0, 10.0), dpi=130):
    fig, ax = plt.subplots(figsize=figsize, dpi=dpi)
    fig.patch.set_facecolor(COL_BG)
    ax.set_facecolor(COL_BG)
    ax.set_xlim(xlim)
    ax.set_ylim(ylim)
    ax.set_aspect("equal")
    ax.axis("off")
    plt.subplots_adjust(left=0.015, right=0.985, top=0.92, bottom=0.02)
    return fig, ax


def draw_lane_roads(ax, spec, floor_patch=None):
    # Base Citadel paved courtyards + three unmistakable paved lane highways + stone gate pillars
    for side, b in spec.get("bases", {}).items():
        cx, cy = b["core"]
        plaza = Circle((cx, cy), 19.0, facecolor=COL_BASE_PLAZA, edgecolor=COL_ROAD_CURB, linewidth=1.2, alpha=0.92, zorder=1.35)
        ax.add_patch(plaza)
        if floor_patch is not None:
            plaza.set_clip_path(floor_patch)
    for lname, pts in spec.get("lanes", {}).items():
        if len(pts) < 2:
            continue
        arr = np.asarray(pts, dtype=np.float64)
        w_curb = 9.8 if lname == "Bot" else 9.0
        w_road = 8.0 if lname == "Bot" else 7.2
        l1 = ax.plot(arr[:, 0], arr[:, 1], color=COL_ROAD_CURB, linewidth=w_curb * 2.15, solid_capstyle="round", solid_joinstyle="round", alpha=0.55, zorder=1.45)[0]
        l2 = ax.plot(arr[:, 0], arr[:, 1], color=COL_ROAD, linewidth=w_road * 2.15, solid_capstyle="round", solid_joinstyle="round", alpha=0.95, zorder=1.5)[0]
        if floor_patch is not None:
            l1.set_clip_path(floor_patch)
            l2.set_clip_path(floor_patch)
    for gp in spec.get("gatePillars", []):
        ax.add_patch(Circle((gp["x"], gp["y"]), gp.get("r", 1.15), facecolor=COL_GATE_PILLAR, edgecolor="#14181d", linewidth=1.0, zorder=4.4))


def draw_base_silhouette(ax, spec, show_markers=True, wall_thick_mode=False, masks=None, zone_tint=False, elev_mode=False, paved_roads=True):
    ax.add_patch(Polygon(spec["island"], facecolor="#323842" if wall_thick_mode else COL_WALL, edgecolor="#2c333c", linewidth=2.0, zorder=0.8))
    floor_patch = Polygon(spec["floorBoundary"], facecolor=COL_GROUND if paved_roads else "#d6cca9", edgecolor="#14181d", linewidth=1.2, zorder=1)
    ax.add_patch(floor_patch)
    if paved_roads:
        draw_lane_roads(ax, spec, floor_patch=floor_patch)

    if elev_mode and masks is not None:
        el = np.where(masks["floor"], masks["elevation"], np.nan)
        ax.imshow(el, extent=[WORLD_X_MIN, WORLD_X_MAX, WORLD_Y_MIN, WORLD_Y_MAX], cmap="terrain", vmin=-0.95, vmax=1.05, alpha=0.58, origin="upper", zorder=1.15)
    elif zone_tint:
        rects = [
            Rectangle((-92, -80), 42, 160, facecolor="#45a85f", alpha=0.14, zorder=1.2),
            Rectangle((-50, -80), 42, 160, facecolor="#e89430", alpha=0.14, zorder=1.2),
            Rectangle((50, -80), 42, 160, facecolor="#45a85f", alpha=0.14, zorder=1.2),
            Rectangle((8, -80), 42, 160, facecolor="#e89430", alpha=0.14, zorder=1.2),
        ]
        for r in rects:
            ax.add_patch(r)
            r.set_clip_path(floor_patch)

    rv = Polygon(spec["river"], facecolor=COL_RIVER, edgecolor="#2474ab", linewidth=1.1, alpha=0.82 if elev_mode else 0.86, zorder=2)
    ax.add_patch(rv)
    rv.set_clip_path(floor_patch)

    for b in spec["bushes"]:
        bp = Polygon(b["pts"], facecolor=COL_BUSH, edgecolor=COL_BUSH_EDGE, linewidth=0.9, zorder=3)
        ax.add_patch(bp)
        bp.set_clip_path(floor_patch)

    if wall_thick_mode and masks is not None:
        thick_u = masks["wall_half_thick"] * 2.0
        cat = np.zeros((masks["h"], masks["w"]), dtype=np.uint8)
        iw = masks["interior_wall"]
        cat[iw & (thick_u <= 3.8)] = 1
        cat[iw & (thick_u > 3.8) & (thick_u <= 6.2)] = 2
        cat[iw & (thick_u > 6.2)] = 3
        cmap = ListedColormap([(0, 0, 0, 0), "#3d8ce0", "#e69c35", "#323842"])
        ax.imshow(cat, extent=[WORLD_X_MIN, WORLD_X_MAX, WORLD_Y_MIN, WORLD_Y_MAX], cmap=cmap, vmin=0, vmax=3, interpolation="nearest", origin="upper", zorder=4)
        ax.contour(masks["interior_wall"].astype(np.float32), levels=[0.5], colors="#0f1216", linewidths=0.85, origin="upper",
                   extent=[WORLD_X_MIN, WORLD_X_MAX, WORLD_Y_MIN, WORLD_Y_MAX], zorder=4.2)
    else:
        for w in spec["walls"]:
            wp = Polygon(w["pts"], facecolor=COL_WALL, edgecolor="none" if masks is not None else "#0f1216", linewidth=0.7, zorder=4)
            ax.add_patch(wp)
            wp.set_clip_path(floor_patch)
        if masks is not None:
            ax.contour(masks["interior_wall"].astype(np.float32), levels=[0.5], colors="#0f1216", linewidths=0.85, origin="upper",
                       extent=[WORLD_X_MIN, WORLD_X_MAX, WORLD_Y_MIN, WORLD_Y_MAX], zorder=4.2)

    for tr in spec["trees"]:
        fc = COL_TREE_CUT if (wall_thick_mode and tr["cuttable"]) else COL_TREE
        ec = "#ffe08a" if (wall_thick_mode and tr["cuttable"]) else COL_TREE_EDGE
        lw = 1.1 if (wall_thick_mode and tr["cuttable"]) else 0.7
        ax.add_patch(Circle((tr["x"], tr["y"]), tr["r"], facecolor=fc, edgecolor=ec, linewidth=lw, zorder=5))

    if show_markers:
        for side, b in spec["bases"].items():
            col = COL_BLUE if side == "Blue" else COL_RED
            fx, fy = b["fountain"]
            cx, cy = b["core"]
            ax.add_patch(Circle((fx, fy), 5.0, facecolor=col, edgecolor="#ffffff", linewidth=1.3, alpha=0.35, zorder=6))
            ax.add_patch(Circle((fx, fy), 2.2, facecolor=col, edgecolor="#ffffff", linewidth=1.2, zorder=7))
            ax.add_patch(Circle((cx, cy), 2.6, facecolor=col, edgecolor="#ffffff", linewidth=1.8, zorder=7))
            for bx, by in b["barracks"]:
                ax.add_patch(Circle((bx, by), 1.35, facecolor=col, edgecolor="#ffffff", linewidth=1.1, zorder=7))
        for tw in spec["towers"]:
            col = COL_BLUE if tw["team"] == "Blue" else COL_RED
            sz = 1.25 if tw["tier"] != "Core" else 1.05
            ax.add_patch(Circle((tw["x"], tw["y"]), sz, facecolor=col, edgecolor="#ffffff", linewidth=1.1, zorder=8))
        for c in spec["camps"]:
            col = COL_SAFE if c["zone"] == "Safe" else COL_ADV
            r = 1.65 if "Spirit" in c["archetype"] else 1.25
            ax.add_patch(Circle((c["x"], c["y"]), r, facecolor=col, edgecolor="#14181d", linewidth=1.1, zorder=8))
        for o in spec["objectives"]:
            r = 2.6 if o["id"].startswith("O") else 1.55
            ax.add_patch(Circle((o["x"], o["y"]), r, facecolor=COL_OBJ, edgecolor="#ffffff", linewidth=1.4, zorder=8))


def add_title_and_scale(fig, ax, title, subtitle):
    fig.text(0.02, 0.968, title, color="#f0ead6", fontsize=15, fontweight="bold")
    fig.text(0.02, 0.942, subtitle, color="#b4bdba", fontsize=10)
    x0, y0 = -126.0, -79.0
    ax.plot([x0, x0 + 20.0], [y0, y0], color="#f0ead6", linewidth=2.5, zorder=15)
    ax.plot([x0, x0], [y0 - 1.2, y0 + 1.2], color="#f0ead6", linewidth=2.0, zorder=15)
    ax.plot([x0 + 20.0, x0 + 20.0], [y0 - 1.2, y0 + 1.2], color="#f0ead6", linewidth=2.0, zorder=15)
    ax.text(x0 + 10.0, y0 + 2.0, "20u (~2,000 League units)", color="#f0ead6", fontsize=9, ha="center", zorder=15)


def render_all_pngs(spec, masks, metrics):
    RENDER_DIR.mkdir(parents=True, exist_ok=True)

    # 01 Unlabeled Silhouette Overview
    fig, ax = setup_fig()
    draw_base_silhouette(ax, spec, show_markers=True, masks=masks)
    add_title_and_scale(fig, ax, "01 · Battlefield V2 (The Sylvan Meridian) — Unlabeled Silhouette Overview",
                        "Varied League Cliffs | Organic Dota Woodlands | Bank-Recessed O1/O2 Pits | Elevated Fortified Citadels")
    fig.savefig(RENDER_DIR / "01_silhouette_unlabeled.png", dpi=130, facecolor=COL_BG)
    plt.close(fig)

    # 02 Annotated Landmarks + Elevation Overview
    fig, ax = setup_fig()
    draw_base_silhouette(ax, spec, show_markers=True, masks=masks, elev_mode=True)
    add_title_and_scale(fig, ax, "02 · Annotated Landmarks, Elevation Hierarchy & Bank-Recessed Objectives",
                        f"250u×140u | Mid T1–T1: {metrics['lanes']['Mid']['t1_to_t1_u']}u ({metrics['lanes']['Mid']['t1_to_t1_s_240']}s @ 2.40u/s) | Top/Bot: {metrics['lanes']['Top']['t1_to_t1_u']}u | River -0.75u / Base +0.90u")
    for txt, xy in [
        ("BLUE CITADEL (+0.90u)", (-111, 29)), ("RED CITADEL (+0.90u)", (111, 29)),
        ("BLUE SAFE JUNGLE (6)", (-73, 72.0)), ("RED SAFE JUNGLE (6)", (73, 72.0)),
        ("BLUE ADV (4)", (-32, 57.5)), ("RED ADV (4)", (32, 57.5)),
        ("TOP SOLO · ~10.2u Corridor + Woodland Maze", (0, 63.0)),
        ("BOT DUO · ~12.8u Corridor + Tri-Bush", (0, -64.5)),
        (f"MID LANE ({metrics['lanes']['Mid']['t1_to_t1_u']}u T1–T1)", (-39, 3.8)),
        ("RIVER (-0.75u · Continuous Rotation)", (0, -4.5)),
    ]:
        ax.text(xy[0], xy[1], txt, color="#f4efe0", fontsize=8.3, fontweight="bold", ha="center",
                bbox=dict(boxstyle="round,pad=0.22", facecolor="#14181d", edgecolor="#4f5c66", alpha=0.88), zorder=16)
    for c in spec["camps"]:
        lbl = c["id"].split("_")[1]
        ax.text(c["x"], c["y"] - 3.3, lbl, color="#f5eedc", fontsize=7.5, fontweight="bold", ha="center",
                bbox=dict(boxstyle="round,pad=0.14", facecolor="#14181d", edgecolor="none", alpha=0.8), zorder=16)
    for o in spec["objectives"]:
        ax.text(o["x"], o["y"] + (5.2 if o["id"].startswith("O") else 3.2), o["id"], color="#e7d9ff", fontsize=8.5, fontweight="bold", ha="center",
                bbox=dict(boxstyle="round,pad=0.18", facecolor="#2b1e42", edgecolor="#b28df0", alpha=0.92), zorder=16)
    fig.savefig(RENDER_DIR / "02_annotated_landmarks.png", dpi=130, facecolor=COL_BG)
    plt.close(fig)

    # 03 Computed Dijkstra Paths @ 2.40 u/s
    fig, ax = setup_fig()
    draw_base_silhouette(ax, spec, show_markers=True, masks=masks)
    jb = metrics["jungle_by_team"]["Blue"]
    add_title_and_scale(fig, ax, "03 · Computed Dijkstra Routes, Continuous River Rotations & Shortcuts (@ 2.40 u/s)",
                        f"S2N->A1N ground={jb['s2_to_a1_ground_u']}u ({round(jb['s2_to_a1_ground_u']/2.4,1)}s) vs cut={jb['s2_to_a1_treecut_u']}u ({round(jb['s2_to_a1_treecut_u']/2.4,1)}s) | S3N->Lane={jb['s3_to_lane_ground_u']}u vs cut={jb['s3_to_lane_treecut_u']}u")
    route_styles = [
        ("rot_Mid_to_Top", "#ffd859", 2.5, "-", "Mid↔Top River"),
        ("rot_Mid_to_Bot", "#ffd859", 2.5, "-", "Mid↔Bot River"),
        ("Blue_S2N_to_A1N_ground", "#ff6d59", 2.4, "-", "S2→A1 Ground (Detour)"),
        ("Blue_S2N_to_A1N_treecut", "#57f287", 2.2, "--", "S2→A1 Ridge Tree-Cut"),
        ("Blue_S3N_to_TopLane_ground", "#ff9e59", 2.0, ":", "S3→Top Ground"),
        ("Blue_S3N_to_TopLane_treecut", "#99ff99", 2.2, "--", "S3→Top Tree-Cut"),
        ("Blue_Adv_gank_Top", "#4fd8ff", 2.2, "-", "Adv Gank Top"),
        ("Blue_Adv_gank_Mid", "#4fd8ff", 2.2, "-", "Adv Gank Mid"),
        ("Blue_Adv_gank_Bot", "#4fd8ff", 2.2, "-", "Adv Gank Bot"),
        ("Blue_Safe_gank_Best", "#ff8fe6", 2.0, "-.", "Safe Gank Mid"),
        ("Red_to_MidClash", "#f76d82", 2.0, "-.", "Red Fountain→Mid"),
    ]
    for rkey, col, lw, ls, lbl in route_styles:
        pinfo = metrics["sample_paths"][rkey]
        pts = np.asarray(pinfo["pts"])
        if len(pts) >= 2:
            ax.plot(pts[:, 0], pts[:, 1], color=col, linewidth=lw, linestyle=ls, label=f"{lbl} ({pinfo['dist_u']:.1f}u / {pinfo['t_240']:.1f}s)", zorder=14)
    ax.legend(loc="lower right", fontsize=7.8, facecolor="#14181d", edgecolor="#4f5c66", labelcolor="#f0ead6", framealpha=0.92)
    fig.savefig(RENDER_DIR / "03_movement_pathing.png", dpi=130, facecolor=COL_BG)
    plt.close(fig)

    # 04 Jungle Zoning, All-10-Camp Separation @ 2.40 u/s
    fig, ax = setup_fig()
    draw_base_silhouette(ax, spec, show_markers=True, masks=masks, zone_tint=True)
    add_title_and_scale(fig, ax, "04 · Safe (6) vs. Advanced (4) Jungle Zoning & All-Camp Gank Separation (@ 2.40 u/s)",
                        f"Safe Loop: {jb['safe_closed_tour_u']}u ({jb['safe_closed_tour_s_240']}s) | Adv Loop: {jb['adv_closed_tour_u']}u ({jb['adv_closed_tour_s_240']}s) | Mean Lane Reach: Safe {jb['safe_mean_gank_u']}u vs Adv {jb['adv_mean_gank_u']}u ({jb['safe_vs_adv_gank_ratio']}×)")
    for c in spec["camps"]:
        col = "#68eb86" if c["zone"] == "Safe" else "#ffb54d"
        ax.add_patch(Circle((c["x"], c["y"]), c["clearRadius"], facecolor="none", edgecolor=col, linestyle="--", linewidth=1.2, alpha=0.85, zorder=12))
        if c["team"] == "Blue":
            s_lane = metrics["all_camp_matrix"][c["id"]]["fastest_lane_s_240"]
            ax.text(c["x"], c["y"] - 3.6, f"{s_lane:.0f}s", color="#fff3cf" if c["zone"] == "Safe" else "#ffd99c", fontsize=7.2, fontweight="bold", ha="center",
                    bbox=dict(boxstyle="round,pad=0.12", facecolor="#14181d", edgecolor="none", alpha=0.82), zorder=16)
    for k, col in [("Blue_Safe_Tour", "#68eb86"), ("Blue_Adv_Tour", "#ffb54d"), ("Red_Safe_Tour", "#68eb86"), ("Red_Adv_Tour", "#ffb54d")]:
        pts = np.asarray(metrics["sample_paths"][k]["pts"])
        if len(pts) >= 2:
            ax.plot(pts[:, 0], pts[:, 1], color=col, linewidth=2.2, alpha=0.9, zorder=13)
    for gx, gy, lbl in [(-44.0, 9.2, "Mid Gate N"), (-53.5, 27.0, "Ridge Cleft"), (-64.5, 56.5, "Wing Wood Seal"), (-44.0, -9.2, "Mid Gate S")]:
        ax.text(gx, gy, lbl, color="#fff2c2", fontsize=7.5, ha="center",
                bbox=dict(boxstyle="round,pad=0.16", facecolor="#1e262b", edgecolor="#8ca696", alpha=0.92), zorder=16)
    fig.savefig(RENDER_DIR / "04_jungle_zoning_camps.png", dpi=130, facecolor=COL_BG)
    plt.close(fig)

    # 05 SDF Wall Thickness, Bomb Planter Hops & Cuttable Trees
    fig, ax = setup_fig()
    draw_base_silhouette(ax, spec, show_markers=True, wall_thick_mode=True, masks=masks)
    add_title_and_scale(fig, ax, "05 · Local Wall Thickness (SDF), Bomb Planter Hops (<=6.2u) & Cuttable Trees",
                        "Blue<=3.8u | Amber=3.8–6.2u | Charcoal>6.2u (incl. un-thinned >=6.6u Base Masonry) | Gold Trees=Multi-Spot Cuttable Woods")
    for h in metrics["wall_hops"]:
        p1, p2 = h["from"], h["to"]
        ax.annotate("", xy=p2, xytext=p1, arrowprops=dict(arrowstyle="-|>", color="#ffeb59", lw=2.0, mutation_scale=13), zorder=15)
        mx, my = 0.5 * (p1[0] + p2[0]), 0.5 * (p1[1] + p2[1])
        ax.text(mx, my + 1.8, f"-{h['saved_u']:.0f}u", color="#ffeb59", fontsize=7.2, fontweight="bold", ha="center",
                bbox=dict(boxstyle="round,pad=0.12", facecolor="#14181d", edgecolor="none", alpha=0.82), zorder=16)
    fig.savefig(RENDER_DIR / "05_wall_crossing_trees.png", dpi=130, facecolor=COL_BG)
    plt.close(fig)

    # 06 Varied Bush Taxonomy & Mid Sightlines
    fig, ax = setup_fig()
    draw_base_silhouette(ax, spec, show_markers=False, masks=masks)
    n_ov = len(metrics["connectivity"]["bush_wall_or_tree_overlaps"])
    add_title_and_scale(fig, ax, "06 · Purpose-Driven Bush Taxonomy, Vision Chokes & Mid Sightline Audit",
                        f"All {metrics['counts']['bushes']} varied walkable bushes ({metrics['area_breakdown_pct']['bush_of_floor']}% floor, {n_ov} overlaps) + FPS Mid lane sightline")
    p_cols = {
        "lane_trading": ("#36e668", "Extended Lane Trading Strips"),
        "gank_tribush": ("#ff69b4", "Bot Corner-Wrap Tri-Bush & Mouth"),
        "gank_guard": ("#ff9c42", "Top Solo River Guard"),
        "mid_river_pushed": ("#45e8e0", "Mid Pushed River Curve"),
        "objective_vision": ("#c17eff", "Bank-Recessed O1/O2 Vision"),
        "jungle_ambush": ("#ffe44d", "Jungle L-Corner & Gate Ambush"),
        "safe_invade_watch": ("#96ff59", "Safe Invade Early-Watch"),
    }
    seen_p = set()
    for b in spec["bushes"]:
        c, lbl = p_cols.get(b["purpose"], ("#36e668", b["purpose"]))
        ax.add_patch(Polygon(b["pts"], facecolor=c, edgecolor="#0d1f12", linewidth=1.1, label=(lbl if lbl not in seen_p else None), zorder=12))
        seen_p.add(lbl)
    ax.plot([-92.5, 92.5], [0.0, 0.0], color="#ff5959", linestyle="--", linewidth=1.6, alpha=0.85, label="FPS Long Mid Sightline (Blocked Outside Lane)", zorder=13)
    ax.legend(loc="lower right", fontsize=8, facecolor="#14181d", edgecolor="#4f5c66", labelcolor="#f0ead6", framealpha=0.92, ncol=2)
    fig.savefig(RENDER_DIR / "06_vision_bushes.png", dpi=130, facecolor=COL_BG)
    plt.close(fig)

    # 07 Enlarged Key Gameplay Locations
    fig, axes = plt.subplots(2, 2, figsize=(16.0, 10.6), dpi=130)
    fig.patch.set_facecolor(COL_BG)
    panels = [
        ("A · Continuous Mid River, Pushed Brushes & River Patrol", (-36, 36), (-22, 22)),
        ("B · Top Solo Woodland Juke Maze, A1N Chevron & Bank-Recessed O1", (-58, 26), (16, 68)),
        ("C · Bot Duo Extended Trading Strips, Tri-Bush & Bank-Recessed O2", (-52, 26), (-68, -16)),
        ("D · Blue Safe Mountain Ridge, Organic Groves & Elevated Base (+0.90u)", (-124, -30), (-58, 62)),
    ]
    for ax, (ptitle, xl, yl) in zip(axes.ravel(), panels):
        ax.set_facecolor(COL_BG)
        draw_base_silhouette(ax, spec, show_markers=True, wall_thick_mode=False, masks=masks)
        for h in metrics["wall_hops"]:
            ax.annotate("", xy=h["to"], xytext=h["from"], arrowprops=dict(arrowstyle="-|>", color="#ffeb59", lw=1.6, mutation_scale=11), zorder=14)
        ax.set_xlim(xl); ax.set_ylim(yl); ax.set_aspect("equal")
        ax.set_title(ptitle, color="#f0ead6", fontsize=10.5, fontweight="bold", pad=6)
        ax.tick_params(colors="#7c878d", labelsize=7.5)
        for sp in ax.spines.values():
            sp.set_edgecolor("#46525c")
    plt.tight_layout(rect=[0, 0, 1, 0.96])
    fig.suptitle("07 · Enlarged V2 Key Locations (Continuous River · Top Woodland & NE O1 · Bot Duo & SW O2 · Safe Ridge & Elevated Base)",
                 color="#f0ead6", fontsize=13.0, fontweight="bold", y=0.985)
    fig.savefig(RENDER_DIR / "07_zoomed_key_locations.png", dpi=130, facecolor=COL_BG)
    plt.close(fig)

    # 08 Side-by-Side V1 vs V2 Comparison (Sec. 72)
    if V1_GEOM_PATH.exists():
        v1_data = json.loads(V1_GEOM_PATH.read_text(encoding="utf-8"))
        v1_spec = v1_data["spec"]
        fig, axes = plt.subplots(1, 2, figsize=(16.8, 7.6), dpi=130)
        fig.patch.set_facecolor(COL_BG)
        for ax, sp, is_v1, title in [
            (axes[0], v1_spec, True, "Battlefield V1 (Pass 4) — Centered O1/O2 · C-Cups · Fence Trees"),
            (axes[1], spec, False, "Battlefield V2 (v0.4.0) — Distinct Base Gates · Paved Lane Roads · Bank-Recessed O1/O2"),
        ]:
            ax.set_facecolor(COL_BG)
            ax.set_xlim(-134, 134); ax.set_ylim(-84, 84); ax.set_aspect("equal"); ax.axis("off")
            draw_base_silhouette(ax, sp, show_markers=True, masks=None, paved_roads=not is_v1)
            ax.set_title(title, color="#f0ead6", fontsize=11.5, fontweight="bold", pad=8)
        plt.tight_layout(rect=[0, 0.04, 1, 0.93])
        fig.suptitle("08 · Battlefield V1 vs. Battlefield V2 Visual & Structural Comparison", color="#f0ead6", fontsize=14, fontweight="bold", y=0.97)
        fig.text(0.5, 0.015,
                 f"V2 upgrades: Bank-recessed O1/O2 open 12u river highway | Safe mean gank {jb['safe_mean_gank_u']}u ({round(jb['safe_mean_gank_u']/2.4,1)}s) vs Adv {jb['adv_mean_gank_u']}u ({round(jb['adv_mean_gank_u']/2.4,1)}s) @ 2.40 u/s | Trees {len(spec['trees'])} vs V1 {len(v1_spec['trees'])}",
                 color="#b7c4cf", fontsize=9.8, ha="center")
        fig.savefig(RENDER_DIR / "08_v1_vs_v2_comparison.png", dpi=130, facecolor=COL_BG)
        plt.close(fig)

    render_runtime_minion_routes_overlay(spec, masks)


def render_runtime_minion_routes_overlay(spec, masks):
    fig, ax = setup_fig()
    draw_base_silhouette(ax, spec, show_markers=True, masks=masks, paved_roads=True)
    live = RUNTIME_ROUTES_PATH.exists()
    sub = "Actual Unity 30Hz Simulation Minion Trajectories from Barracks Spawn + All Towers & Barracks" if live else "Planned Lane Centerlines (Run Unity ExportRuntimeMinionRoutes to overlay live 30Hz trajectories)"
    add_title_and_scale(fig, ax, "09 · Runtime Minion Routes, Base Gates & Defensive Structure Alignment", sub)

    if live:
        data = json.loads(RUNTIME_ROUTES_PATH.read_text(encoding="utf-8"))
        routes = data.get("routes", [])
        cols = {"Blue": "#4fd8ff", "Red": "#ff7380"}
        styles = {"Top": "-", "Mid": "--", "Bot": "-."}
        seen = set()
        for r in routes:
            pts = np.asarray([[p["x"], p["y"]] for p in r.get("pts", [])], dtype=np.float64)
            if len(pts) < 2:
                continue
            lbl = f"{r['team']} {r['lane']} Minion Route"
            ax.plot(pts[:, 0], pts[:, 1], color=cols.get(r["team"], "#ffe375"),
                    linestyle=styles.get(r["lane"], "-"), linewidth=2.2, alpha=0.92,
                    label=lbl if lbl not in seen else None, zorder=15)
            seen.add(lbl)
            ax.scatter([pts[0, 0]], [pts[0, 1]], color=cols.get(r["team"], "#fff"), s=36, marker="^", edgecolor="#111", zorder=16)
    else:
        for lname, pts in spec["lanes"].items():
            arr = np.asarray(pts, dtype=np.float64)
            ax.plot(arr[:, 0], arr[:, 1], color="#ffe375", linewidth=2.0, linestyle="--", label=f"{lname} Centerline", zorder=15)

    ax.legend(loc="lower right", fontsize=8, facecolor="#14181d", edgecolor="#4f5c66", labelcolor="#f0ead6", framealpha=0.94, ncol=2)
    fig.savefig(RENDER_DIR / "09_runtime_minion_routes.png", dpi=130, facecolor=COL_BG)
    plt.close(fig)


def build_html_viewer(spec, metrics, out_path):
    payload = json.dumps({"spec": spec, "metrics": metrics}, separators=(",", ":"))
    html = f"""<!doctype html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<title>The Sylvan Meridian V2 — Battlefield V2 Interactive Viewer (2.40 u/s)</title>
<style>
  * {{ box-sizing: border-box; }}
  body {{ margin: 0; background: #10151a; color: #e8e4d4; font: 13.5px/1.45 system-ui, -apple-system, sans-serif; display: grid; grid-template-columns: 340px 1fr; height: 100vh; overflow: hidden; }}
  aside {{ background: #161d24; border-right: 1px solid #2b3742; padding: 14px 16px; overflow-y: auto; display: flex; flex-direction: column; gap: 11px; }}
  h1 {{ margin: 0; font-size: 17px; color: #f5edd6; }}
  .sub {{ font-size: 12px; color: #9aa7b2; margin-top: 2px; }}
  h2 {{ margin: 6px 0 4px; font-size: 11.5px; text-transform: uppercase; letter-spacing: .06em; color: #b7c4cf; border-bottom: 1px solid #26313b; padding-bottom: 3px; }}
  .layers {{ display: grid; grid-template-columns: 1fr; gap: 4px; }}
  label {{ display: flex; align-items: center; gap: 7px; font-size: 12.5px; cursor: pointer; }}
  .btns {{ display: flex; flex-wrap: wrap; gap: 6px; }}
  button {{ background: #222d37; color: #eae4d2; border: 1px solid #3c4d5c; border-radius: 6px; padding: 5px 9px; font-size: 12px; cursor: pointer; }}
  button:hover {{ background: #2d3c4a; border-color: #d6c289; }}
  #stage {{ position: relative; background: #0d1116; overflow: hidden; cursor: grab; }}
  #stage.panning {{ cursor: grabbing; }}
  svg {{ width: 100%; height: 100%; display: block; }}
  #hud {{ position: absolute; right: 12px; top: 12px; background: rgba(16,22,28,.9); border: 1px solid #3a4a58; border-radius: 8px; padding: 8px 12px; font-size: 12px; max-width: 340px; pointer-events: none; }}
  .stat {{ display: flex; justify-content: space-between; font-size: 12px; color: #c7d1d9; padding: 2px 0; }}
  .stat b {{ color: #f2e5ba; }}
</style>
</head>
<body>
<aside>
  <div>
    <h1>The Sylvan Meridian · V2</h1>
    <div class="sub">v0.4.0 Refined 6v6 Battlefield · Calibrated @ 2.40 u/s</div>
  </div>
  <div>
    <h2>Zoom Presets</h2>
    <div class="btns" id="presets"></div>
  </div>
  <div>
    <h2>Layers</h2>
    <div class="layers" id="layerList"></div>
  </div>
  <div>
    <h2>Ruler &amp; Export</h2>
    <div class="btns">
      <button id="rulerBtn">Measure Distance (Click 2 Pts)</button>
      <button id="clearRuler">Clear Ruler</button>
      <button id="exportSvg">Export SVG</button>
    </div>
  </div>
  <div>
    <h2>Verified V2 Metrics (@ 2.40 u/s)</h2>
    <div id="metricsBox"></div>
  </div>
</aside>
<main id="stage">
  <svg id="mapSvg" xmlns="http://www.w3.org/2000/svg" viewBox="-134 -84 268 168"></svg>
  <div id="hud">Hover elements · Scroll to zoom · Drag to pan</div>
</main>
<script>
const DATA = {payload};
const spec = DATA.spec, metrics = DATA.metrics;
const svg = document.getElementById('mapSvg');
const stage = document.getElementById('stage');
const hud = document.getElementById('hud');

const LAYERS = [
  ['elevation', 'Elevation Plateaus & Sunken River', true],
  ['zones', 'Safe vs Adv Jungle Shading', false],
  ['roads', 'Paved Lane Highways & Base Gates', true],
  ['river', 'Navigable River & Pit Bays', true],
  ['lanes', 'Lane Centerlines', true],
  ['bushes', 'Purpose-Driven Bushes', true],
  ['walls', 'Varied Hard Cliffs', true],
  ['trees', 'Organic Trees (Gold = Cuttable)', true],
  ['structures', 'Towers, Barracks, Cores & Fountains', true],
  ['camps', '20 Jungle Camps & 4 Objectives', true],
  ['routes', 'Dijkstra Routes & Safe/Adv Tours', false],
  ['hops', 'Wall-Crossing Pairs', true],
  ['grid', '20u World Grid', false],
];

const state = Object.fromEntries(LAYERS.map(([k,_,d]) => [k, d]));
const layerList = document.getElementById('layerList');
LAYERS.forEach(([k, label, def]) => {{
  const lb = document.createElement('label');
  const cb = document.createElement('input');
  cb.type = 'checkbox'; cb.checked = def;
  cb.onchange = () => {{ state[k] = cb.checked; document.getElementById('L_'+k).style.display = cb.checked ? 'inline' : 'none'; }};
  lb.append(cb, label);
  layerList.append(lb);
}});

function el(tag, attrs={{}}, parent=null) {{
  const n = document.createElementNS('http://www.w3.org/2000/svg', tag);
  for (const [k,v] of Object.entries(attrs)) n.setAttribute(k, v);
  if (parent) parent.appendChild(n);
  return n;
}}
function ptsStr(pts) {{ return pts.map(p => p[0].toFixed(2)+','+p[1].toFixed(2)).join(' '); }}

const root = el('g', {{transform: 'scale(1,-1)'}}, svg);
el('polygon', {{points: ptsStr(spec.island), fill: '#1a1f26', stroke: '#323c47', 'stroke-width': 0.7}}, root);
const defs = el('defs', {{}}, svg);
const cp = el('clipPath', {{id: 'fClip'}}, defs);
el('polygon', {{points: ptsStr(spec.floorBoundary)}}, cp);
el('polygon', {{points: ptsStr(spec.floorBoundary), fill: '#aab388', stroke: '#101418', 'stroke-width': 0.5}}, root);

const g = {{}};
for (const [k] of LAYERS) {{
  g[k] = el('g', {{id: 'L_'+k, 'clip-path': ['walls','river','roads','zones','elevation','bushes'].includes(k) ? 'url(#fClip)' : null}}, root);
  if (!state[k]) g[k].style.display = 'none';
}}

// Elevation visual overlays: +0.90u Bases + -0.75u River rim
el('rect', {{x: -130, y: -80, width: 38, height: 160, fill: '#b89f6b', opacity: 0.34}}, g.elevation);
el('rect', {{x: 92, y: -80, width: 38, height: 160, fill: '#b89f6b', opacity: 0.34}}, g.elevation);
el('polygon', {{points: ptsStr(spec.river), fill: '#2872aa', opacity: 0.28}}, g.elevation);

// Zones
[[-90,'#42b561',42],[-48,'#e88b2c',40],[8,'#e88b2c',40],[48,'#42b561',42]].forEach(([x,c,w])=>
  el('rect', {{x, y:-80, width:w, height:160, fill:c, opacity:0.16}}, g.zones));

el('polygon', {{points: ptsStr(spec.river), fill: '#3489c9', opacity: 0.86}}, g.river);

Object.values(spec.bases).forEach(b =>
  el('circle', {{cx:b.core[0], cy:b.core[1], r:19.0, fill:'#cfc7ab', stroke:'#998f6d', 'stroke-width':0.4, opacity:0.92}}, g.roads));
for (const [name, pts] of Object.entries(spec.lanes)) {{
  const wc = name === 'Bot' ? 8.4 : 7.6, wr = name === 'Bot' ? 7.0 : 6.2;
  el('polyline', {{points: ptsStr(pts), fill:'none', stroke:'#998f6d', 'stroke-width': wc, 'stroke-linecap':'round', 'stroke-linejoin':'round', opacity:0.55}}, g.roads);
  el('polyline', {{points: ptsStr(pts), fill:'none', stroke:'#e3d8b4', 'stroke-width': wr, 'stroke-linecap':'round', 'stroke-linejoin':'round'}}, g.roads);
}}
(spec.gatePillars || []).forEach(gp =>
  el('circle', {{cx:gp.x, cy:gp.y, r:gp.r || 1.15, fill:'#8e99a4', stroke:'#14181d', 'stroke-width':0.35}}, g.structures));

for (const [name, pts] of Object.entries(spec.lanes)) {{
  el('polyline', {{points: ptsStr(pts), fill:'none', stroke:'#f3ecd2', 'stroke-width': 0.9, 'stroke-dasharray':'2.2,1.6', opacity:0.5}}, g.lanes);
}}
spec.bushes.forEach(b => {{
  const p = el('polygon', {{points: ptsStr(b.pts), fill:'#2ec955', stroke:'#136e2b', 'stroke-width':0.28}}, g.bushes);
  p.onmouseenter = () => hud.textContent = `Bush ${{b.id}} (${{b.purpose}})`;
}});
spec.walls.forEach(w => {{
  const p = el('polygon', {{points: ptsStr(w.pts), fill:'#1a1f26'}}, g.walls);
  p.onmouseenter = () => hud.textContent = `Cliff ${{w.id}} (${{w.tag}})`;
}});
spec.trees.forEach(tr => {{
  const p = el('circle', {{cx:tr.x, cy:tr.y, r:tr.r, fill: tr.cuttable ? '#d49a2a' : '#184f2b', stroke:'#0b2614', 'stroke-width':0.2}}, g.trees);
  p.onmouseenter = () => hud.textContent = `Tree ${{tr.id}} | Role: ${{tr.role}} | Cuttable: ${{tr.cuttable}}`;
}});

Object.entries(spec.bases).forEach(([side, b]) => {{
  const col = side === 'Blue' ? '#3988ff' : '#eb4b44';
  el('circle', {{cx:b.fountain[0], cy:b.fountain[1], r:5.0, fill:col, opacity:0.35, stroke:'#fff', 'stroke-width':0.35}}, g.structures);
  el('circle', {{cx:b.core[0], cy:b.core[1], r:2.6, fill:col, stroke:'#fff', 'stroke-width':0.45}}, g.structures);
  b.barracks.forEach(([bx,by]) => el('circle', {{cx:bx, cy:by, r:1.35, fill:col, stroke:'#fff', 'stroke-width':0.3}}, g.structures));
}});
spec.towers.forEach(tw => {{
  const col = tw.team === 'Blue' ? '#3988ff' : '#eb4b44';
  const c = el('circle', {{cx:tw.x, cy:tw.y, r:1.25, fill:col, stroke:'#fff', 'stroke-width':0.35}}, g.structures);
  c.onmouseenter = () => hud.textContent = `${{tw.id}} (${{tw.lane}} ${{tw.tier}})`;
}});
spec.camps.forEach(cm => {{
  const col = cm.zone === 'Safe' ? '#42b561' : '#e88b2c';
  const c = el('circle', {{cx:cm.x, cy:cm.y, r:1.45, fill:col, stroke:'#111', 'stroke-width':0.3}}, g.camps);
  const info = metrics.all_camp_matrix[cm.id];
  c.onmouseenter = () => hud.textContent = `${{cm.id}} (${{cm.zone}}: ${{cm.archetype}}) · Fastest lane ${{info.fastest_lane_u}}u (${{info.fastest_lane_s_240}}s @2.40)`;
}});
spec.objectives.forEach(o => {{
  const c = el('circle', {{cx:o.x, cy:o.y, r: o.id.startsWith('O') ? 2.6 : 1.55, fill:'#9c5ef5', stroke:'#fff', 'stroke-width':0.4}}, g.camps);
  c.onmouseenter = () => hud.textContent = `${{o.id}}: ${{o.name}} · Spawn ${{o.spawn_s/60}}m / Respawn ${{o.respawn_s/60}}m`;
}});
metrics.wall_hops.forEach(h => {{
  const l = el('line', {{x1:h.from[0], y1:h.from[1], x2:h.to[0], y2:h.to[1], stroke:'#ffeb59', 'stroke-width':0.55}}, g.hops);
  l.onmouseenter = () => hud.textContent = `${{h.region}}: wall ${{h.wall_thickness_u}}u | hop ${{h.direct_hop_u}}u vs walk ${{h.walk_detour_u}}u (saves ${{h.saved_u}}u)`;
}});
for (const [k, col] of [['Blue_Safe_Tour','#68eb86'],['Blue_Adv_Tour','#ffb54d'],['Blue_S2N_to_A1N_ground','#ff6d59'],['Blue_S2N_to_A1N_treecut','#57f287']]) {{
  if (metrics.sample_paths[k]) el('polyline', {{points: ptsStr(metrics.sample_paths[k].pts), fill:'none', stroke:col, 'stroke-width':0.65}}, g.routes);
}}
for (let gx = -120; gx <= 120; gx += 20) el('line', {{x1:gx, y1:-84, x2:gx, y2:84, stroke:'#fff', opacity:0.12, 'stroke-width':0.2}}, g.grid);
for (let gy = -80; gy <= 80; gy += 20) el('line', {{x1:-134, y1:gy, x2:134, y2:gy, stroke:'#fff', opacity:0.12, 'stroke-width':0.2}}, g.grid);

const rulerG = el('g', {{}}, root);
let vb = {{x:-134, y:-84, w:268, h:168}};
function setVB() {{ svg.setAttribute('viewBox', `${{vb.x}} ${{vb.y}} ${{vb.w}} ${{vb.h}}`); }}
[['Full',-134,-84,268,168], ['Mid & Pits',-45,-40,90,80], ['Top Solo & O1',-55,15,90,56], ['Bot Duo & O2',-55,-69,90,54], ['Blue Base & Safe',-126,-55,80,110]]
.forEach(([lbl,x,y,w,h]) => {{
  const b = document.createElement('button'); b.textContent = lbl;
  b.onclick = () => {{ vb = {{x,y,w,h}}; setVB(); }};
  document.getElementById('presets').append(b);
}});

let rulerMode = false, ptsR = [];
const rulerBtn = document.getElementById('rulerBtn');
rulerBtn.onclick = () => {{ rulerMode = !rulerMode; rulerBtn.classList.toggle('active', rulerMode); ptsR = []; }};
document.getElementById('clearRuler').onclick = () => {{ ptsR = []; rulerG.innerHTML = ''; }};
document.getElementById('exportSvg').onclick = () => {{
  const blob = new Blob([svg.outerHTML], {{type:'image/svg+xml'}});
  const a = document.createElement('a'); a.href = URL.createObjectURL(blob); a.download = 'sylvan_meridian_v2.svg'; a.click();
}};

function clientToWorld(e) {{
  const r = svg.getBoundingClientRect();
  const wx = vb.x + ((e.clientX - r.left) / r.width) * vb.w;
  const wy = -(vb.y + ((e.clientY - r.top) / r.height) * vb.h);
  return [wx, wy];
}}
let pan = null;
stage.onmousedown = (e) => {{
  if (rulerMode) {{
    const [wx, wy] = clientToWorld(e);
    ptsR.push([wx, wy]);
    if (ptsR.length === 2) {{
      const [a, b] = ptsR; const d = Math.hypot(a[0]-b[0], a[1]-b[1]);
      el('line', {{x1:a[0], y1:a[1], x2:b[0], y2:b[1], stroke:'#ffeb59', 'stroke-width':0.6}}, rulerG);
      hud.textContent = `Ruler: ${{d.toFixed(1)}}u | 2.40u/s: ${{(d/2.40).toFixed(1)}}s | 3.75u/s: ${{(d/3.75).toFixed(1)}}s`;
      ptsR = [];
    }}
    return;
  }}
  pan = {{sx:e.clientX, sy:e.clientY, vb:{{...vb}}}}; stage.classList.add('panning');
}};
window.onmousemove = (e) => {{
  if (!pan) return;
  const r = svg.getBoundingClientRect();
  vb.x = pan.vb.x - ((e.clientX - pan.sx) / r.width) * pan.vb.w;
  vb.y = pan.vb.y - ((e.clientY - pan.sy) / r.height) * pan.vb.h;
  setVB();
}};
window.onmouseup = () => {{ pan = null; stage.classList.remove('panning'); }};
stage.onwheel = (e) => {{
  e.preventDefault();
  const f = e.deltaY > 0 ? 1.12 : 0.89;
  const r = svg.getBoundingClientRect();
  const mx = (e.clientX - r.left) / r.width, my = (e.clientY - r.top) / r.height;
  const nw = Math.max(25, Math.min(340, vb.w * f)), nh = nw * (168 / 268);
  vb.x += (vb.w - nw) * mx; vb.y += (vb.h - nh) * my; vb.w = nw; vb.h = nh;
  setVB();
}};

const jb = metrics.jungle_by_team.Blue;
const mRows = [
  ['Playable Footprint', '250u × 140u (waist 108u)'],
  ['Island Walkable / Cliffs', `${{metrics.area_breakdown_pct.walkable_of_island}}% / ${{metrics.area_breakdown_pct.hard_walls_of_island}}%`],
  ['Mid T1–T1', `${{metrics.lanes.Mid.t1_to_t1_u}}u (${{metrics.lanes.Mid.t1_to_t1_s_240}}s @2.40)`],
  ['Top / Bot T1–T1', `${{metrics.lanes.Top.t1_to_t1_u}}u / ${{metrics.lanes.Bot.t1_to_t1_u}}u (${{metrics.lanes.Top.t1_to_t1_s_240}}s)`],
  ['Mid↔Top / Bot River', `${{metrics.rotations_u.Mid_to_Top}}u / ${{metrics.rotations_u.Mid_to_Bot}}u`],
  ['Safe / Adv Loop', `${{jb.safe_closed_tour_u}}u (${{jb.safe_closed_tour_s_240}}s) / ${{jb.adv_closed_tour_u}}u (${{jb.adv_closed_tour_s_240}}s)`],
  ['Mean Gank (Safe vs Adv)', `${{jb.safe_mean_gank_u}}u vs ${{jb.adv_mean_gank_u}}u (${{jb.safe_vs_adv_gank_ratio}}×)`],
  ['S2→A1 Cut Savings', `${{jb.s2_to_a1_ground_u}}u → ${{jb.s2_to_a1_treecut_u}}u`],
  ['Trees / Bushes / Hops', `${{metrics.counts.trees}} (${{metrics.counts.cuttable_shortcut_trees}} cut) / ${{metrics.counts.bushes}} / ${{metrics.counts.verified_wall_hops}}`],
];
document.getElementById('metricsBox').innerHTML = mRows.map(([k,v]) => `<div class="stat"><span>${{k}}</span><b>${{v}}</b></div>`).join('');
</script>
</body>
</html>"""
    Path(out_path).write_text(html, encoding="utf-8")


def export_unity_map_json(spec, masks, metrics, out_path):
    """Export clean Unity JsonUtility-native JSON (no nested lists or Dictionary keys) with elevationGrid."""
    out_path.parent.mkdir(parents=True, exist_ok=True)
    elev_step = 4  # 1.0u sample grid -> 268 x 168 array (4x4 block mean preserves exact +-X symmetry)
    elev_full = masks["elevation"]
    h_full, w_full = elev_full.shape
    h_e, w_e = h_full // elev_step, w_full // elev_step
    elev_sub = np.round(
        elev_full[:h_e * elev_step, :w_e * elev_step].reshape(h_e, elev_step, w_e, elev_step).mean(axis=(1, 3)),
        3,
    )

    def v2(pt):
        return {"x": round(float(pt[0]), 2), "y": round(float(pt[1]), 2)}

    def v2_list(pts):
        return [v2(p) for p in pts]

    unity_payload = {
        "mapId": "sylvan_meridian_v2",
        "name": spec["name"],
        "bounds": spec["bounds"],
        "elevationConfig": spec["elevation"],
        "elevationGrid": {
            "w": int(w_e),
            "h": int(h_e),
            "cellSize": CELL_SIZE * elev_step,
            "values": [float(v) for v in elev_sub.ravel()],
        },
        "island": v2_list(spec["island"]),
        "floorBoundary": v2_list(spec["floorBoundary"]),
        "river": v2_list(spec["river"]),
        "walls": [{"id": w["id"], "tag": w["tag"], "pts": v2_list(w["pts"])} for w in spec["walls"]],
        "lanes": [{"name": k, "pts": v2_list(pts)} for k, pts in spec["lanes"].items()],
        "towers": spec["towers"],
        "gatePillars": spec.get("gatePillars", []),
        "bases": [
            {
                "team": team,
                "fountain": v2(b["fountain"]),
                "core": v2(b["core"]),
                "barracks": v2_list(b["barracks"]),
                "courtyardRadius": float(b["courtyardRadius"]),
            }
            for team, b in spec["bases"].items()
        ],
        "camps": spec["camps"],
        "objectives": spec["objectives"],
        "trees": spec["trees"],
        "bushes": [{"id": b["id"], "purpose": b["purpose"], "pts": v2_list(b["pts"])} for b in spec["bushes"]],
        "wallHops": [
            {"id": h["id"], "region": h["region"], "from": v2(h["from"]), "to": v2(h["to"])}
            for h in spec["wallHops"]
        ],
        "auditSummary": {
            "primarySpeed": metrics["primary_speed_u_s"],
            "safeMeanGankU": metrics["jungle_by_team"]["Blue"]["safe_mean_gank_u"],
            "advMeanGankU": metrics["jungle_by_team"]["Blue"]["adv_mean_gank_u"],
            "midT1ToT1U": metrics["lanes"]["Mid"]["t1_to_t1_u"],
        },
    }
    out_path.write_text(json.dumps(unity_payload, separators=(",", ":")), encoding="utf-8")


def main():
    OUT_DIR.mkdir(parents=True, exist_ok=True)
    RENDER_DIR.mkdir(parents=True, exist_ok=True)

    spec = build_world_spec()
    masks = build_grid_masks(spec)
    metrics = validate_and_measure(spec, masks)

    # Strict geometric integrity guards (Stage 2B-1)
    assert metrics["counts"]["wall_masses"] == 52, f"Expected 52 wall_masses, got {metrics['counts']['wall_masses']}"
    assert metrics["counts"]["trees"] == 244, f"Expected 244 trees, got {metrics['counts']['trees']}"
    assert metrics["counts"]["bushes"] == 37, f"Expected 37 bushes, got {metrics['counts']['bushes']}"
    assert metrics["connectivity"]["isolated_nav_pixels"] == 0, f"Isolated nav pixels: {metrics['connectivity']['isolated_nav_pixels']}"
    assert len(metrics["connectivity"]["unreachable_landmarks"]) == 0, f"Unreachable landmarks: {metrics['connectivity']['unreachable_landmarks']}"
    assert len(metrics["connectivity"]["bush_wall_or_tree_overlaps"]) == 0, f"Bush overlaps: {metrics['connectivity']['bush_wall_or_tree_overlaps']}"
    assert len(metrics["connectivity"]["tree_camp_or_tower_warnings"]) == 0, f"Tree warnings: {metrics['connectivity']['tree_camp_or_tower_warnings']}"
    assert metrics["jungle_by_team"]["Blue"]["safe_vs_adv_gank_ratio"] >= 1.98, f"Safe/Adv gank ratio dropped: {metrics['jungle_by_team']['Blue']['safe_vs_adv_gank_ratio']}"

    (OUT_DIR / "battlefield_v2_geometry.json").write_text(json.dumps({"spec": spec, "metrics": metrics}, indent=2), encoding="utf-8")
    export_unity_map_json(spec, masks, metrics, UNITY_MAP_PATH)
    export_svg(spec, OUT_DIR / "battlefield_v2_silhouette.svg")
    render_all_pngs(spec, masks, metrics)
    build_html_viewer(spec, metrics, OUT_DIR / "battlefield_v2_viewer.html")

    print("=== BATTLEFIELD V2 PASS 2 AUDIT (@ 2.40 u/s) ===")
    print("Areas:", metrics["area_breakdown_pct"])
    print("Counts:", metrics["counts"])
    print("Connectivity:", metrics["connectivity"])
    print("Lanes:", metrics["lanes"])
    print("Rotations (u):", metrics["rotations_u"])
    print("Jungle Blue:", metrics["jungle_by_team"]["Blue"])
    print("Jungle Red :", metrics["jungle_by_team"]["Red"])
    print("Parity (% diff):", metrics["parity_checks"])
    print("All-10 Blue Camp Fastest Gank (u / s@2.40 / cut_s / tb_s):",
          {k: (v["fastest_lane_u"], v["fastest_lane_s_240"], v["fastest_lane_cut_s_240"])
           for k, v in metrics["all_camp_matrix"].items() if k.startswith("B_")})
    print("Wall Hops min start_clr/end_clr/max thick:",
          min(h["start_clr_u"] for h in metrics["wall_hops"]),
          min(h["end_clr_u"] for h in metrics["wall_hops"]),
          max(h["wall_thickness_u"] for h in metrics["wall_hops"]))


if __name__ == "__main__":
    main()
