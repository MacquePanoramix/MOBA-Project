#!/usr/bin/env python3
"""
Ultimate Free MOBA — Battlefield V1 ("The Sylvan Meridian")
Authoritative 6v6 level geometry generator, computational geometry / Dijkstra validator,
League-silhouette-grade PNG/SVG exporter, and standalone interactive HTML viewer builder.

Coordinates in world units (1u ~= 1 hero diameter / ~100 League units):
  X in [-134, +134]  (268u width; Blue = West [-x], Red = East [+x])
  Y in [-84,  +84]   (168u height; Top = +y Solo, Bot = -y Duo)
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
# Constants & Scale Configuration
# ---------------------------------------------------------------------------
WORLD_X_MIN, WORLD_X_MAX = -134.0, 134.0
WORLD_Y_MIN, WORLD_Y_MAX = -84.0, 84.0
CELL_SIZE = 0.25  # 0.25u/px -> 1072 x 672 analytical grid
NAV_STEP = 2      # 0.50u Dijkstra grid

UNIT_RADIUS = 0.48
TREE_COLLISION_RADIUS = 0.56
TREE_VISUAL_RADIUS = 0.78
TOWER_COLLISION_RADIUS = 1.05
CORE_RADIUS = 2.60
BARRACK_RADIUS = 1.45

SPEED_PROTOTYPE = 3.75   # WoodlandLane Ogre baseline
SPEED_DELIBERATE = 2.90  # Full-game deliberate 6v6 evaluation speed
SPEED_BLOCKOUT = 2.67    # Blockout 01 / V5 comparison baseline

ROOT = Path(__file__).resolve().parents[2]
OUT_DIR = ROOT / "docs" / "map_design"
RENDER_DIR = OUT_DIR / "renders"


# ---------------------------------------------------------------------------
# Geometry Helpers (Catmull-Rom, Chaikin corner rounding, organic rock masses)
# ---------------------------------------------------------------------------
def catmull_rom_chain(pts, samples_per_seg=12, closed=False):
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


def ribbon_polygon(spine_spec, samples_per_seg=10, cap_pts=8):
    arr = np.asarray(spine_spec, dtype=np.float64)
    xy = arr[:, :2]
    hw = arr[:, 2]
    n = len(arr)
    p0 = xy[0] + (xy[0] - xy[1])
    pn = xy[-1] + (xy[-1] - xy[-2])
    pxy = np.vstack([p0[None, :], xy, pn[None, :]])
    h0 = max(0.5, 2.0 * hw[0] - hw[1])
    hn = max(0.5, 2.0 * hw[-1] - hw[-2])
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
            w_c.append(max(0.7, wt))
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


def rock_mass(verts, smooth_iters=2):
    return chaikin_smooth(verts, iterations=smooth_iters)


def mirror_x(verts):
    return np.round(np.array([[-p[0], p[1]] for p in reversed(verts)]), 2)


def rot180(verts):
    return np.round(np.array([[-p[0], -p[1]] for p in verts]), 2)


def poly_len(pts):
    pts = np.asarray(pts, dtype=np.float64)
    return float(np.sum(np.linalg.norm(np.diff(pts, axis=0), axis=1)))


# ---------------------------------------------------------------------------
# Battlefield Geometry Authoring ("The Sylvan Meridian" V1 — Pass 3)
# ---------------------------------------------------------------------------
def build_world_spec():
    # 1. Outer Island Silhouette & Exact Interior Walkable Floor Boundary
    upper_island = [
        (-131.0, 0.0), (-129.0, 22.0), (-118.0, 46.0), (-97.0, 67.0),
        (-74.0, 77.5), (-50.0, 76.0), (-31.0, 66.0), (-14.0, 60.5),
        (0.0, 61.5), (14.0, 60.5), (31.0, 66.0), (50.0, 76.0),
        (74.0, 77.5), (97.0, 67.0), (118.0, 46.0), (129.0, 22.0), (131.0, 0.0),
    ]
    lower_island = [(x, -y) for x, y in reversed(upper_island[:-1])][1:]
    island_poly = catmull_rom_chain(upper_island + lower_island, samples_per_seg=8, closed=True)

    # Sculpted Floor Boundary hugs Top/Bot T2 corners cleanly and frames North/South Alcoves + Citadel Base!
    upper_floor = [
        (-125.0, 0.0), (-123.5, 14.5), (-113.5, 31.0), (-98.5, 48.0),
        (-84.5, 66.5), (-68.0, 69.5), (-50.5, 68.0), (-32.0, 57.5),
        (-17.0, 51.5), (-10.5, 54.8), (0.0, 56.2), (10.5, 54.8), (17.0, 51.5),
        (32.0, 57.5), (50.5, 68.0), (68.0, 69.5), (84.5, 66.5),
        (98.5, 48.0), (113.5, 31.0), (123.5, 14.5), (125.0, 0.0),
    ]
    lower_floor_raw = [(x, -y) for x, y in reversed(upper_floor[:-1])][1:]
    lower_floor = []
    for x, y in lower_floor_raw:
        if abs(x) <= 22:
            y -= 1.8
        lower_floor.append((x, y))
    floor_poly = catmull_rom_chain(upper_floor + lower_floor, samples_per_seg=8, closed=True)

    # 2. River Geometry (Navigable S-curve estuary + O1/O2 basins, 13-16u channels)
    river_ys = np.linspace(-59.0, 59.0, 48)
    river_left, river_right = [], []
    for y in river_ys:
        cx = 2.6 * math.sin(y / 19.0)
        hw = 6.8
        if abs(y - 24.5) < 12.5:
            hw += 4.8 * (math.cos((y - 24.5) / 12.5 * (math.pi / 2.0)) ** 1.3)
        elif abs(y + 24.5) < 12.5:
            hw += 4.6 * (math.cos((y + 24.5) / 12.5 * (math.pi / 2.0)) ** 1.3)
        elif abs(y) < 7.0:
            hw += 1.0 * math.cos(y / 7.0 * (math.pi / 2.0))
        river_left.append([cx - hw, y])
        river_right.append([cx + hw, y])
    river_poly = np.round(np.vstack([river_left, river_right[::-1]]), 2)

    # 3. Sculpted Charcoal Interior Rock Masses (~33-36% solid sculpted cliffs framing clear League-style corridors!)
    walls = []

    def add_poly_wall(wid, tag, pts):
        walls.append({"id": wid, "tag": tag, "pts": np.asarray(pts, dtype=np.float64).tolist()})

    def add_mirrored_mass(base_id, tag, blue_verts, do_mirror_x=True):
        p_b = rock_mass(blue_verts, smooth_iters=2)
        add_poly_wall(f"B_{base_id}", tag, p_b)
        if do_mirror_x:
            add_poly_wall(f"R_{base_id}", tag, mirror_x(p_b))

    # 3A. Base Citadel Ramparts (bold sculpted bastions around Mid/Top/Bot gates + courtyard corner shoulders)
    add_mirrored_mass("base_rampart_N", "base_wall", [
        (-97.5, 5.2), (-90.0, 5.8), (-89.2, 18.8), (-96.5, 19.5), (-99.0, 12.5)
    ])
    add_mirrored_mass("base_rampart_S", "base_wall", [
        (-97.5, -5.2), (-90.0, -5.8), (-89.2, -18.8), (-96.5, -19.5), (-99.0, -12.5)
    ])
    add_mirrored_mass("base_wing_N", "base_wall", [
        (-94.0, 30.2), (-90.2, 31.8), (-94.2, 42.6), (-99.6, 44.0), (-101.2, 40.4), (-96.8, 34.0)
    ])
    add_mirrored_mass("base_wing_S", "base_wall", [
        (-94.0, -30.2), (-90.2, -31.8), (-94.2, -42.6), (-99.6, -44.0), (-101.2, -40.4), (-96.8, -34.0)
    ])

    # 3B. Safe Jungle Sculpted Plateaus (sculpted interconnecting rooms around S1, S2, S3 & Mid T2 corridor)
    # Safe S1 Buff C-Anvil: wraps S1 with a 2.9u thin back-wall facing Base + sturdy rock shoulders
    s1n_anvil = [
        (-69.5, 11.2), (-84.5, 10.5), (-86.8, 16.0), (-86.2, 30.2),
        (-77.5, 34.5), (-70.8, 31.8), (-72.0, 27.5), (-79.5, 27.8),
        (-82.5, 21.0), (-80.2, 14.8), (-69.5, 15.2)
    ]
    add_mirrored_mass("safe_s1N_anvil", "safe_camp_wall", s1n_anvil)
    add_mirrored_mass("safe_s1S_anvil", "safe_camp_wall", [(x, -y) for x, y in s1n_anvil])

    # Mid-Base Elbow Block: substantial rock buttress framing Mid T2 corridor cleanly without choking Mid
    mid_base_n = [
        (-83.5, 5.8), (-65.0, 6.2), (-63.5, 11.8), (-74.5, 12.2), (-82.5, 10.0)
    ]
    add_mirrored_mass("mid_base_block_N", "lane_wall", mid_base_n)
    add_mirrored_mass("mid_base_block_S", "lane_wall", [(x, -y) for x, y in mid_base_n])

    # Safe S2 Rock Massif: broad sculpted boomerang dividing S1, S2 & S3 clearings into distinct corridors
    s2n_mass = [
        (-70.0, 36.2), (-66.2, 43.8), (-55.0, 44.5), (-53.5, 37.5), (-61.0, 34.2)
    ]
    add_mirrored_mass("safe_s2N_mass", "safe_camp_wall", s2n_mass)
    add_mirrored_mass("safe_s2S_mass", "safe_camp_wall", [(x, -y) for x, y in s2n_mass])

    # Safe S3 Wing Shoulder: wraps outer Safe corner behind Top/Bot T2 (`3.1u` hop neck at x=-74, ending cleanly at tree seam x=-64!)
    s3n_wing = [
        (-87.0, 39.0), (-84.5, 50.5), (-75.0, 56.5), (-64.8, 55.5),
        (-65.0, 51.8), (-74.2, 52.2), (-80.5, 45.5), (-81.5, 38.5)
    ]
    add_mirrored_mass("safe_s3N_wing", "safe_camp_wall", s3n_wing)
    add_mirrored_mass("safe_s3S_wing", "safe_camp_wall", [(x, -y) for x, y in s3n_wing])

    # 3C. GREAT SAFE-TO-ADVANCED MOUNTAIN RIDGE (chunky irregular massif with real 4.2u tree-plugged cleft at y=27!)
    ridge_n_hi = [
        (-56.2, 47.5), (-48.5, 48.2), (-44.2, 41.2), (-44.5, 29.2),
        (-50.5, 29.0), (-54.8, 36.2), (-56.8, 42.5)
    ]
    ridge_n_lo = [
        (-44.8, 25.0), (-44.2, 13.5), (-50.5, 9.5), (-56.8, 12.2),
        (-54.5, 21.8), (-50.2, 25.2)
    ]
    add_mirrored_mass("ridge_N_upper", "separation_ridge", ridge_n_hi)
    add_mirrored_mass("ridge_N_lower", "separation_ridge", ridge_n_lo)
    add_mirrored_mass("ridge_S_upper", "separation_ridge", [(x, -y) for x, y in ridge_n_hi])
    add_mirrored_mass("ridge_S_lower", "separation_ridge", [(x, -y) for x, y in ridge_n_lo])

    # 3D. ADVANCED JUNGLE MASSES (Top Solo vs Bot Duo genuine structural difference!)
    # Top Solo Safety Bastion: thick irregular rocky shoulder protecting Top laner from blind river dives
    # Kept cleanly >= 3.6u above Adv A1N Cup so the Northern gank corridor and ambush bush sit unobstructed!
    top_bastion = [
        (-40.2, 42.4), (-21.0, 41.2), (-17.8, 37.8), (-26.5, 36.4), (-40.2, 37.6)
    ]
    add_mirrored_mass("top_safety_bastion", "lane_wall", top_bastion)

    # Top Adv A1N Buff Cup: sculpted C-cliff wrapping A1N (thin 2.9u river-side lip + thicker NW shoulder)
    adv_a1n_cup = [
        (-38.8, 33.4), (-29.8, 32.8), (-26.8, 26.5), (-29.8, 19.8),
        (-37.2, 19.2), (-38.2, 23.0), (-32.4, 23.8), (-31.8, 28.8), (-38.8, 29.8)
    ]
    add_mirrored_mass("adv_a1N_cup", "adv_camp_wall", adv_a1n_cup)

    # Mid Flank Cliffs (Season 14 Summoner's Rift curved L-boot: thick inner Mid wall tapering to a 3.2u hop wing at river)
    mid_flank_n = [
        (-38.0, 5.8), (-19.8, 6.0), (-15.8, 12.2), (-18.2, 17.5),
        (-22.5, 16.5), (-24.5, 11.4), (-37.5, 10.6)
    ]
    add_mirrored_mass("mid_flank_N", "lane_wall", mid_flank_n)

    # Bot Duo (DISTINCT!): shorter angled bounce-cliff + split Tri-Bush river spur framing 3-way gank diamond
    bot_bounce = [
        (-41.8, -36.2), (-33.5, -33.6), (-31.8, -38.8), (-40.2, -41.8)
    ]
    add_mirrored_mass("bot_angled_bounce", "lane_wall", bot_bounce)

    bot_tri_spur = [
        (-25.2, -40.5), (-18.2, -38.8), (-16.2, -32.8), (-21.2, -31.2), (-25.2, -36.5)
    ]
    add_mirrored_mass("bot_tri_spur", "lane_wall", bot_tri_spur)

    adv_a1s_cup = [
        (-38.8, -30.6), (-29.8, -30.0), (-27.0, -23.5), (-30.0, -17.8),
        (-37.4, -17.4), (-38.2, -21.2), (-32.6, -22.0), (-32.0, -26.5), (-38.8, -27.2)
    ]
    add_mirrored_mass("adv_a1S_cup", "adv_camp_wall", adv_a1s_cup)

    mid_flank_s = [(x, -y) for x, y in mid_flank_n]
    add_mirrored_mass("mid_flank_S", "lane_wall", mid_flank_s)

    # 3E. OBJECTIVE PITS & DIVIDER ISLANDS (Strict 180-deg Rotational Symmetry!)
    o1_pit_verts = [
        (7.5, 30.8), (4.5, 35.4), (-3.8, 35.6), (-8.8, 31.2), (-10.4, 24.5),
        (-8.2, 17.5), (-1.5, 14.2), (3.0, 14.8), (2.2, 18.0), (-2.5, 18.8),
        (-6.2, 22.0), (-6.8, 26.8), (-3.0, 31.2), (3.5, 31.5)
    ]
    o1_isl_verts = [(8.8, 25.5), (12.8, 25.0), (13.8, 19.2), (9.8, 13.8), (6.5, 15.2), (8.8, 20.5)]
    o1_pit = rock_mass(o1_pit_verts, smooth_iters=2)
    o1_isl = rock_mass(o1_isl_verts, smooth_iters=2)
    add_poly_wall("pit_O1_wall", "objective_pit", o1_pit)
    add_poly_wall("pit_O1_island", "objective_pit", o1_isl)
    add_poly_wall("pit_O2_wall", "objective_pit", rot180(o1_pit))
    add_poly_wall("pit_O2_island", "objective_pit", rot180(o1_isl))

    # 4. Lane Centerlines & 22 Defensive Towers
    lanes = {
        "Mid": [
            (-109.5, 0.0), (-93.0, 0.0), (-56.0, 0.0), (-21.5, 0.0),
            (0.0, 0.0), (21.5, 0.0), (56.0, 0.0), (93.0, 0.0), (109.5, 0.0),
        ],
        "Top": [
            (-109.5, 0.0), (-93.0, 24.5), (-85.5, 48.0), (-73.5, 62.0),
            (-55.0, 61.5), (-40.5, 51.0), (-34.5, 46.5), (0.0, 45.5),
            (34.5, 46.5), (40.5, 51.0), (55.0, 61.5), (73.5, 62.0),
            (85.5, 48.0), (93.0, 24.5), (109.5, 0.0),
        ],
        "Bot": [
            (-109.5, 0.0), (-93.0, -24.5), (-85.5, -48.0), (-73.5, -62.0),
            (-55.0, -62.5), (-40.5, -52.5), (-34.5, -48.0), (0.0, -48.5),
            (34.5, -48.0), (40.5, -52.5), (55.0, -62.5), (73.5, -62.0),
            (85.5, -48.0), (93.0, -24.5), (109.5, 0.0),
        ],
    }

    towers = [
        {"id": "B_Mid_T1", "team": "Blue", "lane": "Mid", "tier": "T1", "x": -21.5, "y": 0.0},
        {"id": "B_Mid_T2", "team": "Blue", "lane": "Mid", "tier": "T2", "x": -56.0, "y": 0.0},
        {"id": "B_Mid_T3", "team": "Blue", "lane": "Mid", "tier": "T3", "x": -93.0, "y": 0.0},
        {"id": "B_Top_T1", "team": "Blue", "lane": "Top", "tier": "T1", "x": -34.5, "y": 46.5},
        {"id": "B_Top_T2", "team": "Blue", "lane": "Top", "tier": "T2", "x": -73.5, "y": 62.0},
        {"id": "B_Top_T3", "team": "Blue", "lane": "Top", "tier": "T3", "x": -93.0, "y": 24.5},
        {"id": "B_Bot_T1", "team": "Blue", "lane": "Bot", "tier": "T1", "x": -34.5, "y": -48.0},
        {"id": "B_Bot_T2", "team": "Blue", "lane": "Bot", "tier": "T2", "x": -73.5, "y": -62.0},
        {"id": "B_Bot_T3", "team": "Blue", "lane": "Bot", "tier": "T3", "x": -93.0, "y": -24.5},
        {"id": "B_Core_T4_N", "team": "Blue", "lane": "Base", "tier": "Core", "x": -104.5, "y": 5.0},
        {"id": "B_Core_T4_S", "team": "Blue", "lane": "Base", "tier": "Core", "x": -104.5, "y": -5.0},
        {"id": "R_Mid_T1", "team": "Red", "lane": "Mid", "tier": "T1", "x": 21.5, "y": 0.0},
        {"id": "R_Mid_T2", "team": "Red", "lane": "Mid", "tier": "T2", "x": 56.0, "y": 0.0},
        {"id": "R_Mid_T3", "team": "Red", "lane": "Mid", "tier": "T3", "x": 93.0, "y": 0.0},
        {"id": "R_Top_T1", "team": "Red", "lane": "Top", "tier": "T1", "x": 34.5, "y": 46.5},
        {"id": "R_Top_T2", "team": "Red", "lane": "Top", "tier": "T2", "x": 73.5, "y": 62.0},
        {"id": "R_Top_T3", "team": "Red", "lane": "Top", "tier": "T3", "x": 93.0, "y": 24.5},
        {"id": "R_Bot_T1", "team": "Red", "lane": "Bot", "tier": "T1", "x": 34.5, "y": -48.0},
        {"id": "R_Bot_T2", "team": "Red", "lane": "Bot", "tier": "T2", "x": 73.5, "y": -62.0},
        {"id": "R_Bot_T3", "team": "Red", "lane": "Bot", "tier": "T3", "x": 93.0, "y": -24.5},
        {"id": "R_Core_T4_N", "team": "Red", "lane": "Base", "tier": "Core", "x": 104.5, "y": 5.0},
        {"id": "R_Core_T4_S", "team": "Red", "lane": "Base", "tier": "Core", "x": 104.5, "y": -5.0},
    ]

    bases = {
        "Blue": {"fountain": (-119.0, 0.0), "core": (-109.5, 0.0), "barracks": [(-98.0, 21.5), (-98.5, 0.0), (-98.0, -21.5)]},
        "Red": {"fountain": (119.0, 0.0), "core": (109.5, 0.0), "barracks": [(98.0, 21.5), (98.5, 0.0), (98.0, -21.5)]},
    }

    # 5. Camps & Objectives
    camps = []
    for side, sgn in [("Blue", -1.0), ("Red", 1.0)]:
        n_safe = "Safe Hearth Buff" if side == "Blue" else "Safe Brawn Buff"
        s_safe = "Safe Brawn Buff" if side == "Blue" else "Safe Hearth Buff"
        n_adv = "Adv Storm Buff" if side == "Blue" else "Adv Ember Buff"
        s_adv = "Adv Ember Buff" if side == "Blue" else "Adv Storm Buff"
        camps.extend([
            {"id": f"{side[0]}_S1N", "team": side, "zone": "Safe", "quadrant": "North", "archetype": n_safe, "x": sgn * 74.5, "y": 21.0, "clearRadius": 4.2},
            {"id": f"{side[0]}_S2N", "team": side, "zone": "Safe", "quadrant": "North", "archetype": "Safe Trio Camp", "x": sgn * 59.5, "y": 30.0, "clearRadius": 4.0},
            {"id": f"{side[0]}_S3N", "team": side, "zone": "Safe", "quadrant": "North", "archetype": "Safe Ancient Golems", "x": sgn * 72.0, "y": 46.5, "clearRadius": 4.2},
            {"id": f"{side[0]}_S1S", "team": side, "zone": "Safe", "quadrant": "South", "archetype": s_safe, "x": sgn * 74.5, "y": -21.0, "clearRadius": 4.2},
            {"id": f"{side[0]}_S2S", "team": side, "zone": "Safe", "quadrant": "South", "archetype": "Safe Trio Camp", "x": sgn * 59.5, "y": -30.0, "clearRadius": 4.0},
            {"id": f"{side[0]}_S3S", "team": side, "zone": "Safe", "quadrant": "South", "archetype": "Safe Ancient Golems", "x": sgn * 72.0, "y": -46.5, "clearRadius": 4.2},
            {"id": f"{side[0]}_A1N", "team": side, "zone": "Advanced", "quadrant": "North", "archetype": n_adv, "x": sgn * 36.2, "y": 26.5, "clearRadius": 4.0},
            {"id": f"{side[0]}_A2N", "team": side, "zone": "Advanced", "quadrant": "North", "archetype": "Adv Skirmish Pack", "x": sgn * 27.5, "y": 17.5, "clearRadius": 3.8},
            {"id": f"{side[0]}_A1S", "team": side, "zone": "Advanced", "quadrant": "South", "archetype": s_adv, "x": sgn * 36.2, "y": -24.5, "clearRadius": 4.0},
            {"id": f"{side[0]}_A2S", "team": side, "zone": "Advanced", "quadrant": "South", "archetype": "Adv Skirmish Pack", "x": sgn * 27.5, "y": -16.8, "clearRadius": 3.8},
        ])

    objectives = [
        {"id": "O1", "name": "North Siege Pit (Late Major)", "x": 1.5, "y": 24.5, "radius": 9.2, "opens": "SouthEast"},
        {"id": "O2", "name": "South Tempo Pit (Early/Mid Major)", "x": -1.5, "y": -24.5, "radius": 8.6, "opens": "NorthWest"},
        {"id": "RP_N", "name": "North River Patrol", "x": -3.2, "y": 10.0, "radius": 3.2, "opens": "River"},
        {"id": "RP_S", "name": "South River Patrol", "x": 3.2, "y": -10.0, "radius": 3.2, "opens": "River"},
    ]

    # 6. Individual Dota-Style Trees (~220 trees forming GENUINE sealed tree shortcuts + walkable juke loops!)
    trees = []
    tid = 0

    def add_tree(x, y, role="structural", cuttable=False, r=TREE_VISUAL_RADIUS):
        nonlocal tid
        tid += 1
        trees.append({"id": f"T{tid:03d}", "x": round(x, 2), "y": round(y, 2), "r": r, "role": role, "cuttable": cuttable})

    for side, sgn in [("Blue", -1.0), ("Red", 1.0)]:
        # (a) SEALED Safe-to-Advanced Ridge Cleft (4 snug trees bridging the 4.2u cleft between ridge_upper y=29.1 and ridge_lower y=25.1 -> IMPASSABLE until cut!)
        for ty in [25.6, 26.7, 27.8, 28.8]:
            add_tree(sgn * 47.4, ty, role="ridge_cleft_cut", cuttable=True)
            add_tree(sgn * 47.4, -ty, role="ridge_cleft_cut", cuttable=True)

        # (b) SEALED Safe Wing S3-to-Lane Seam (bridges S3 wing rock x=-65.2 to Ridge-North rock x=-55.8 -> solid tree fence with 2 central cuttable shortcut trees!)
        # From (-65.2, 53.5) down-right to (-55.8, 48.0), spacing <= 1.7u so hero radius 0.48u CANNOT pass until cut!
        seam_n = [
            (63.8, 53.2, False), (62.2, 52.4, True), (60.6, 51.6, True),
            (59.0, 50.6, False), (57.4, 49.4, False), (55.8, 48.4, False),
        ]
        for tx, ty, cut in seam_n:
            add_tree(sgn * tx, ty, role="wing_lane_cut" if cut else "safe_forest", cuttable=cut)
            add_tree(sgn * tx, -ty, role="wing_lane_cut" if cut else "safe_forest", cuttable=cut)

        # (c) TOP SOLO LANE DOTA RETREAT JUKE LOOP (curls between x=39..55, y=43..59 creating a real behind-trees escape trail with 1 cuttable shortcut!)
        top_loop = [
            (40.8, 43.8, False), (42.6, 44.5, False), (44.4, 45.4, False),
            (46.2, 46.5, True),   # Cuttable link to Outer Top Gate!
            (47.2, 53.6, False), (49.2, 54.8, False), (51.2, 55.6, False), (53.2, 56.2, False),
            (55.4, 54.4, False), (57.2, 53.6, False),
        ]
        for tx, ty, cut in top_loop:
            add_tree(sgn * tx, ty, role="top_juke_grove", cuttable=cut)

        # (d) SAFE JUNGLE NATURAL FOREST CLUSTERS (cleanly spaced >= 2.2u from walls/bushes for jukes & aesthetics)
        safe_forest_n = [
            # Base Courtyard Nook Trees (soften base side pockets cleanly)
            (103.8, 29.8), (105.6, 28.4), (107.6, 27.0), (110.2, 22.8), (112.0, 21.0),
            # Mid-Base Elbow Outer Corner Grove
            (86.2, 11.4), (88.0, 10.2), (87.8, 13.0),
            # S1 Back-lip Flank Grove
            (87.2, 31.2), (89.0, 32.8), (86.4, 34.2),
            # S1-S2 Interior Pocket Copse
            (65.2, 25.0), (66.8, 26.8), (64.4, 27.2),
            # Ridge Base-Side Elbow Grove
            (58.0, 15.2), (59.8, 16.5), (56.8, 17.5),
            # S3 Outer Wing Grove
            (86.8, 46.8), (88.8, 48.2), (86.2, 49.4),
        ]
        for tx, ty in safe_forest_n:
            add_tree(sgn * tx, ty, role="safe_forest")
            add_tree(sgn * tx, -ty, role="safe_forest")

        # (e) ADVANCED SIGHTLINE BREAKERS & BOT GROVE
        adv_copses = [
            (20.5, 22.2), (22.2, 23.8), (23.4, 21.6),
            (41.8, 13.8), (43.2, 15.4),
            (20.5, -22.2), (22.2, -23.8), (23.4, -21.6),
            (41.8, -13.8), (43.2, -15.4),
            # Bot outer forest (lighter open feel than Top juke maze)
            (48.8, -56.2), (51.0, -57.2), (53.4, -56.6),
        ]
        for tx, ty in adv_copses:
            add_tree(sgn * tx, ty, role="adv_copse")

    for tx, ty in [(-12.6, 34.6), (-14.4, 33.4), (-11.2, 36.2)]:
        add_tree(tx, ty, role="pit_flank_copse")
        add_tree(-tx, -ty, role="pit_flank_copse")

    # 7. Purposeful Walkable Bushes (EVERY SINGLE ONE verified 0 overlap with walls or trees!)
    bushes = []

    def add_bush(bid, purpose, spine):
        bushes.append({"id": bid, "purpose": purpose, "pts": ribbon_polygon(spine, samples_per_seg=8, cap_pts=8)})

    # 7A. Top Solo Outer 3-Segment Trading Bushes + River Guard + Juke Pocket
    add_bush("top_lane_mid", "lane_trading", [(-2.4, 52.8, 1.05), (0.0, 53.3, 1.15), (2.4, 52.8, 1.05)])
    add_bush("top_lane_W", "lane_trading", [(-12.2, 50.6, 1.05), (-9.0, 51.4, 1.05), (-6.2, 51.8, 1.05)])
    add_bush("top_lane_E", "lane_trading", [(6.2, 51.8, 1.05), (9.0, 51.4, 1.05), (12.2, 50.6, 1.05)])
    for side, sgn in [("B", -1.0), ("R", 1.0)]:
        add_bush(f"{side}_top_riv_guard", "gank_guard", [(sgn * 18.0, 43.3, 0.95), (sgn * 21.0, 43.4, 1.0), (sgn * 24.0, 43.4, 0.95)])
        add_bush(f"{side}_top_juke_pocket", "lane_trading", [(sgn * 42.5, 49.6, 0.95), (sgn * 44.6, 50.4, 0.95)])

    # 7B. Bot Duo Outer 3-Segment Bushes + Tri-Bush Hub + River Mouth Bushes
    add_bush("bot_lane_mid", "lane_trading", [(-2.6, -54.5, 1.05), (0.0, -55.0, 1.15), (2.6, -54.5, 1.05)])
    add_bush("bot_lane_W", "lane_trading", [(-13.2, -52.2, 1.05), (-9.8, -53.0, 1.05), (-6.5, -53.4, 1.05)])
    add_bush("bot_lane_E", "lane_trading", [(6.5, -53.4, 1.05), (9.8, -53.0, 1.05), (13.2, -52.2, 1.05)])
    for side, sgn in [("B", -1.0), ("R", 1.0)]:
        add_bush(f"{side}_bot_tribush", "gank_tribush", [(sgn * 26.5, -40.2, 1.15), (sgn * 28.8, -39.4, 1.25), (sgn * 31.0, -40.8, 1.1)])
        add_bush(f"{side}_bot_riv_mouth", "gank_tribush", [(sgn * 15.8, -42.5, 1.05), (sgn * 18.0, -41.2, 1.05)])

    # 7C. Mid River Pushed-Back Brushes
    for side, sgn in [("B", -1.0), ("R", 1.0)]:
        add_bush(f"{side}_mid_riv_N", "mid_river_pushed", [(sgn * 12.2, 10.6, 1.15), (sgn * 13.6, 13.0, 1.15), (sgn * 14.3, 15.6, 1.05)])
        add_bush(f"{side}_mid_riv_S", "mid_river_pushed", [(sgn * 12.2, -10.6, 1.15), (sgn * 13.6, -13.0, 1.15), (sgn * 14.3, -15.6, 1.05)])

    # 7D. Objective Vision & River Pixel Bushes
    add_bush("O1_pixel_NW", "objective_vision", [(-12.2, 26.8, 1.05), (-11.8, 29.5, 1.0)])
    add_bush("O1_island_lip", "objective_vision", [(15.8, 24.5, 1.05), (15.5, 27.2, 1.0)])
    add_bush("O2_pixel_SE", "objective_vision", [(12.2, -26.8, 1.05), (11.8, -29.5, 1.0)])
    add_bush("O2_island_lip", "objective_vision", [(-15.8, -24.5, 1.05), (-15.5, -27.2, 1.0)])

    # 7E. Jungle Ambush & Entrance Watch Bushes (0 wall/tree overlap!)
    for side, sgn in [("B", -1.0), ("R", 1.0)]:
        add_bush(f"{side}_adv_a1N_corner", "jungle_ambush", [(sgn * 34.0, 34.5, 0.88), (sgn * 36.8, 34.8, 0.86)])
        add_bush(f"{side}_adv_a1S_corner", "jungle_ambush", [(sgn * 34.0, -32.2, 1.0), (sgn * 36.8, -32.8, 0.95)])
        add_bush(f"{side}_ridge_midgate_N", "jungle_ambush", [(sgn * 48.2, 7.6, 0.95), (sgn * 51.2, 7.2, 0.95)])
        add_bush(f"{side}_ridge_midgate_S", "jungle_ambush", [(sgn * 48.2, -7.6, 0.95), (sgn * 51.2, -7.2, 0.95)])
        add_bush(f"{side}_safe_s1N_mouth", "safe_invade_watch", [(sgn * 67.5, 18.0, 1.0), (sgn * 67.0, 20.6, 0.95)])
        add_bush(f"{side}_safe_s1S_mouth", "safe_invade_watch", [(sgn * 67.5, -18.0, 1.0), (sgn * 67.0, -20.6, 0.95)])
        # Placed just outside S3 wing gate watching Top/Bot approaches with zero tree intersection:
        add_bush(f"{side}_safe_s3N_watch", "safe_invade_watch", [(sgn * 66.5, 57.5, 0.95), (sgn * 69.2, 57.8, 0.95)])
        add_bush(f"{side}_safe_s3S_watch", "safe_invade_watch", [(sgn * 66.5, -57.5, 0.95), (sgn * 69.2, -57.8, 0.95)])

    # 8. Authored Bomb Planter Wall-Crossing Pairs (all start & land cleanly >= 1.2u outside walls!)
    wall_hops = [
        {"id": "H_O1_backwall", "region": "O1 Pit NW Back-Wall", "from": (-12.5, 25.5), "to": (-4.0, 25.0)},
        {"id": "H_O1_island", "region": "O1 Divider Island", "from": (16.5, 20.0), "to": (6.5, 20.0)},
        {"id": "H_O2_backwall", "region": "O2 Pit SE Back-Wall", "from": (12.5, -25.5), "to": (4.0, -25.0)},
        {"id": "H_O2_island", "region": "O2 Divider Island", "from": (-16.5, -20.0), "to": (-6.5, -20.0)},
        {"id": "H_B_A1N_riv", "region": "Blue A1N Buff Wall", "from": (-24.8, 26.5), "to": (-34.2, 26.8)},
        {"id": "H_B_A1S_riv", "region": "Blue A1S Buff Wall", "from": (-24.8, -23.5), "to": (-34.2, -24.2)},
        {"id": "H_B_MidN_tip", "region": "Blue Mid N Flank Neck", "from": (-25.5, 13.8), "to": (-25.5, 3.5)},
        {"id": "H_B_MidS_tip", "region": "Blue Mid S Flank Neck", "from": (-25.5, -13.8), "to": (-25.5, -3.5)},
        {"id": "H_B_S1N_back", "region": "Blue S1N Buff Back-Wall", "from": (-88.8, 20.5), "to": (-77.2, 21.0)},
        {"id": "H_B_S3N_lane", "region": "Blue S3N Wing -> Top T2", "from": (-73.5, 48.8), "to": (-74.5, 58.2)},
        {"id": "H_B_S3S_lane", "region": "Blue S3S Wing -> Bot T2", "from": (-73.5, -48.8), "to": (-74.5, -58.2)},
        {"id": "H_B_Bot_Tri", "region": "Blue Bot Angled Bounce Hop", "from": (-38.0, -32.8), "to": (-36.5, -43.5)},
        {"id": "H_B_BaseTop", "region": "Blue Base Top Sally Hop", "from": (-91.5, 39.2), "to": (-102.2, 36.8)},
        {"id": "H_R_A1N_riv", "region": "Red A1N Buff Wall", "from": (24.8, 26.5), "to": (34.2, 26.8)},
        {"id": "H_R_A1S_riv", "region": "Red A1S Buff Wall", "from": (24.8, -23.5), "to": (34.2, -24.2)},
        {"id": "H_R_S1S_back", "region": "Red S1S Buff Back-Wall", "from": (88.8, -20.5), "to": (77.2, -21.0)},
        {"id": "H_R_S3N_lane", "region": "Red S3N Wing -> Top T2", "from": (73.5, 48.8), "to": (74.5, 58.2)},
        {"id": "H_R_MidN_tip", "region": "Red Mid N Flank Neck", "from": (25.5, 13.8), "to": (25.5, 3.5)},
    ]

    return {
        "name": "The Sylvan Meridian (Battlefield Design V1)",
        "bounds": {"xMin": WORLD_X_MIN, "xMax": WORLD_X_MAX, "yMin": WORLD_Y_MIN, "yMax": WORLD_Y_MAX},
        "island": island_poly.tolist(),
        "floorBoundary": floor_poly.tolist(),
        "river": river_poly.tolist(),
        "walls": walls,
        "lanes": lanes,
        "towers": towers,
        "bases": bases,
        "camps": camps,
        "objectives": objectives,
        "trees": trees,
        "bushes": [{"id": b["id"], "purpose": b["purpose"], "pts": b["pts"].tolist()} for b in bushes],
        "wallHops": wall_hops,
    }


# ---------------------------------------------------------------------------
# Rasterization & Computational Geometry / Dijkstra Engine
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
    }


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
# Full Quantitative Audit & Benchmark Computation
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

    def downsample_nav(m):
        s = (
            m[0::NAV_STEP, 0::NAV_STEP].astype(np.uint8)
            + m[0::NAV_STEP, 1::NAV_STEP].astype(np.uint8)
            + m[1::NAV_STEP, 0::NAV_STEP].astype(np.uint8)
            + m[1::NAV_STEP, 1::NAV_STEP].astype(np.uint8)
        )
        return s >= 2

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

    def get_field(key, pt, cut=False):
        cache = field_cut_cache if cut else field_cache
        grid = nav_cut if cut else nav_all
        if key not in cache:
            cache[key] = dijkstra_field(grid, pt)
        return cache[key]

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
            "t_proto": round(d / SPEED_PROTOTYPE, 1),
            "t_delib": round(d / SPEED_DELIBERATE, 1),
            "t_block": round(d / SPEED_BLOCKOUT, 1),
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
            "t1_to_t1_s_proto": round(t1_d / SPEED_PROTOTYPE, 1),
            "t1_to_t1_s_delib": round(t1_d / SPEED_DELIBERATE, 1),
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
        fountain_routes[f"{team}_Fountain_to_Top_Clash"] = record_route(f"{team}_to_TopClash", fp, (0.0, 45.5))
        fountain_routes[f"{team}_Fountain_to_Bot_T1"] = record_route(f"{team}_to_BotT1", fp, (b1["x"] + sgn * 1.6, b1["y"]))
        fountain_routes[f"{team}_Fountain_to_Bot_Clash"] = record_route(f"{team}_to_BotClash", fp, (0.0, -48.0))

    rotations = {
        "Mid_to_Top": record_route("rot_Mid_to_Top", (0.0, 0.0), (0.0, 45.5)),
        "Mid_to_Bot": record_route("rot_Mid_to_Bot", (0.0, 0.0), (0.0, -48.0)),
        "Top_to_Bot_river": record_route("rot_Top_to_Bot", (0.0, 45.5), (0.0, -48.0)),
    }

    camp_by_id = {c["id"]: (c["x"], c["y"]) for c in spec["camps"]}
    jungle_metrics = {}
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

        # Check genuine Tortuga tree-cut route savings!
        s2a_ground = record_route(f"{team}_S2N_to_A1N_ground", camp_by_id[f"{tc}_S2N"], camp_by_id[f"{tc}_A1N"], cut=False)
        s2a_treecut = record_route(f"{team}_S2N_to_A1N_treecut", camp_by_id[f"{tc}_S2N"], camp_by_id[f"{tc}_A1N"], cut=True)
        # Wing seam test: from S3N camp to Top Lane T2/T1 mid-outer edge (sgn*62, 60.5)
        s3_lane_ground = record_route(f"{team}_S3N_to_TopLane_ground", camp_by_id[f"{tc}_S3N"], (sgn * 62.0, 60.5), cut=False)
        s3_lane_treecut = record_route(f"{team}_S3N_to_TopLane_treecut", camp_by_id[f"{tc}_S3N"], (sgn * 62.0, 60.5), cut=True)

        safe_gank_top = min(
            record_route(f"{team}_SafeN_gank_Top", camp_by_id[f"{tc}_S3N"], (0.0, 45.5)),
            record_route(f"{team}_SafeS2N_gank_Top", camp_by_id[f"{tc}_S2N"], (0.0, 45.5)),
        )
        safe_gank_mid = record_route(f"{team}_Safe_gank_Mid", camp_by_id[f"{tc}_S2N"], (0.0, 0.0))
        safe_gank_bot = min(
            record_route(f"{team}_SafeS_gank_Bot", camp_by_id[f"{tc}_S3S"], (0.0, -48.0)),
            record_route(f"{team}_SafeS2S_gank_Bot", camp_by_id[f"{tc}_S2S"], (0.0, -48.0)),
        )
        adv_gank_top = record_route(f"{team}_Adv_gank_Top", camp_by_id[f"{tc}_A1N"], (0.0, 45.5))
        adv_gank_mid = record_route(f"{team}_Adv_gank_Mid", camp_by_id[f"{tc}_A2N"], (0.0, 0.0))
        adv_gank_bot = record_route(f"{team}_Adv_gank_Bot", camp_by_id[f"{tc}_A1S"], (0.0, -48.0))
        adv_to_o1 = record_route(f"{team}_Adv_to_O1", camp_by_id[f"{tc}_A1N"], (1.5, 24.5))
        adv_to_o2 = record_route(f"{team}_Adv_to_O2", camp_by_id[f"{tc}_A1S"], (-1.5, -24.5))
        safe_to_o1 = record_route(f"{team}_Safe_to_O1", camp_by_id[f"{tc}_S2N"], (1.5, 24.5))
        safe_to_o2 = record_route(f"{team}_Safe_to_O2", camp_by_id[f"{tc}_S2S"], (-1.5, -24.5))

        jungle_metrics[team] = {
            "safe_closed_tour_u": round(safe_d, 1),
            "adv_closed_tour_u": round(adv_d, 1),
            "s2_to_a1_ground_u": round(s2a_ground, 1),
            "s2_to_a1_treecut_u": round(s2a_treecut, 1),
            "s3_to_lane_ground_u": round(s3_lane_ground, 1),
            "s3_to_lane_treecut_u": round(s3_lane_treecut, 1),
            "safe_gank_top_u": round(safe_gank_top, 1),
            "safe_gank_mid_u": round(safe_gank_mid, 1),
            "safe_gank_bot_u": round(safe_gank_bot, 1),
            "adv_gank_top_u": round(adv_gank_top, 1),
            "adv_gank_mid_u": round(adv_gank_mid, 1),
            "adv_gank_bot_u": round(adv_gank_bot, 1),
            "adv_to_o1_u": round(adv_to_o1, 1),
            "adv_to_o2_u": round(adv_to_o2, 1),
            "safe_to_o1_u": round(safe_to_o1, 1),
            "safe_to_o2_u": round(safe_to_o2, 1),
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
    for jk in ["safe_closed_tour_u", "adv_closed_tour_u", "adv_gank_top_u", "adv_gank_mid_u", "adv_gank_bot_u"]:
        db, dr = jungle_metrics["Blue"][jk], jungle_metrics["Red"][jk]
        parity_checks[jk] = {"blue_u": round(db, 1), "red_u": round(dr, 1), "diff_pct": round(abs(db - dr) / max(1e-6, 0.5 * (db + dr)) * 100.0, 2)}

    return {
        "dimensions_u": {"playable_length_x": 250.0, "max_width_home_y": 140.0, "central_waist_y": 108.0, "canvas": [268.0, 168.0]},
        "area_breakdown_pct": {
            "walkable_of_floor": round(100.0 * walk_px / floor_px, 1),
            "interior_walls_of_floor": round(100.0 * int_wall_px / floor_px, 1),
            "walkable_of_island": round(100.0 * walk_px / island_px, 1),
            "hard_walls_of_island": round(100.0 * wall_px / island_px, 1),
            "trees_outside_walls": round(100.0 * tree_px / floor_px, 1),
            "river_of_floor": round(100.0 * river_walk_px / floor_px, 1),
            "bush_of_floor": round(100.0 * bush_walk_px / floor_px, 1),
        },
        "connectivity": {
            "nav_components": n_comp,
            "isolated_nav_pixels": isolated_px,
            "unreachable_landmarks": unreachable,
            "bush_wall_or_tree_overlaps": bush_warnings,
            "tree_camp_or_tower_warnings": tree_warnings,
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
        "lanes": lane_metrics,
        "fountain_travel_u": {k: round(v, 1) for k, v in fountain_routes.items()},
        "rotations_u": {k: round(v, 1) for k, v in rotations.items()},
        "jungle_by_team": jungle_metrics,
        "wall_hops": hop_results,
        "parity_checks": parity_checks,
        "sample_paths": sample_paths,
        "speeds_u_per_s": {"prototype": SPEED_PROTOTYPE, "deliberate": SPEED_DELIBERATE, "blockout_ref": SPEED_BLOCKOUT},
    }


# ---------------------------------------------------------------------------
# SVG Silhouette Exporter
# ---------------------------------------------------------------------------
def export_svg(spec, path):
    vb_w, vb_h = 1340, 840
    scale = 5.0

    def sx(x): return round((x - WORLD_X_MIN) * scale, 1)
    def sy(y): return round((WORLD_Y_MAX - y) * scale, 1)
    def poly_str(pts): return " ".join(f"{sx(p[0])},{sy(p[1])}" for p in pts)

    lines = [
        f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {vb_w} {vb_h}" width="{vb_w}" height="{vb_h}">',
        f'<rect width="{vb_w}" height="{vb_h}" fill="#14181d"/>',
        f'<polygon points="{poly_str(spec["island"])}" fill="#1c2026"/>',
        f'<polygon points="{poly_str(spec["floorBoundary"])}" fill="#d6ceb0"/>',
        f'<defs><clipPath id="floorClip"><polygon points="{poly_str(spec["floorBoundary"])}"/></clipPath></defs>',
        '<g clip-path="url(#floorClip)">',
        f'<polygon points="{poly_str(spec["river"])}" fill="#3494d6" opacity="0.86"/>',
    ]
    for b in spec["bushes"]:
        lines.append(f'<polygon points="{poly_str(b["pts"])}" fill="#36cf54" stroke="#1f7a32" stroke-width="0.9"/>')
    for w in spec["walls"]:
        lines.append(f'<polygon points="{poly_str(w["pts"])}" fill="#1c2026"/>')
    for tr in spec["trees"]:
        r = tr["r"] * scale
        col = "#c9892e" if tr["cuttable"] else "#1c5c32"
        lines.append(f'<circle cx="{sx(tr["x"])}" cy="{sy(tr["y"])}" r="{r:.1f}" fill="{col}" stroke="#0f371d" stroke-width="1"/>')
    for tw in spec["towers"]:
        col = "#2c7ef2" if tw["team"] == "Blue" else "#e34a3e"
        lines.append(f'<circle cx="{sx(tw["x"])}" cy="{sy(tw["y"])}" r="6" fill="{col}" stroke="#fff" stroke-width="1.5"/>')
    for c in spec["camps"]:
        col = "#4ab565" if c["zone"] == "Safe" else "#e69435"
        lines.append(f'<circle cx="{sx(c["x"])}" cy="{sy(c["y"])}" r="6.5" fill="{col}" stroke="#14181d" stroke-width="1.5"/>')
    for o in spec["objectives"]:
        lines.append(f'<circle cx="{sx(o["x"])}" cy="{sy(o["y"])}" r="{9.5 if o["id"].startswith("O") else 6}" fill="#945de6" stroke="#fff" stroke-width="1.5"/>')
    lines.append("</g></svg>")
    Path(path).write_text("\n".join(lines), encoding="utf-8")


# ---------------------------------------------------------------------------
# High-Resolution PNG Renders
# ---------------------------------------------------------------------------
COL_BG = "#14181d"
COL_GROUND = "#d6ceb0"
COL_RIVER = "#3494d6"
COL_WALL = "#1c2026"
COL_TREE = "#1c5c32"
COL_TREE_EDGE = "#0f371d"
COL_TREE_CUT = "#c9892e"
COL_BUSH = "#36cf54"
COL_BUSH_EDGE = "#1f7a32"
COL_BLUE = "#2c7ef2"
COL_RED = "#e34a3e"
COL_SAFE = "#4ab565"
COL_ADV = "#e69435"
COL_OBJ = "#945de6"


def setup_fig(xlim=(WORLD_X_MIN, WORLD_X_MAX), ylim=(WORLD_Y_MIN, WORLD_Y_MAX), figsize=(16.0, 10.0), dpi=130):
    fig, ax = plt.subplots(figsize=figsize, dpi=dpi)
    fig.patch.set_facecolor(COL_BG)
    ax.set_facecolor(COL_BG)
    ax.set_xlim(xlim)
    ax.set_ylim(ylim)
    ax.set_aspect("equal")
    ax.axis("off")
    plt.subplots_adjust(0.01, 0.01, 0.99, 0.95)
    return fig, ax


def draw_base_silhouette(ax, spec, show_markers=True, wall_thick_mode=False, masks=None, zone_tint=False):
    ax.add_patch(Polygon(spec["island"], facecolor="#323842" if wall_thick_mode else COL_WALL, edgecolor="#2c333c", linewidth=2.0, zorder=0.8))
    floor_patch = Polygon(spec["floorBoundary"], facecolor=COL_GROUND, edgecolor="#14181d", linewidth=1.2, zorder=1)
    ax.add_patch(floor_patch)

    if zone_tint:
        rects = [
            Rectangle((-92, -80), 42, 160, facecolor="#45a85f", alpha=0.14, zorder=1.2),
            Rectangle((-50, -80), 42, 160, facecolor="#e89430", alpha=0.14, zorder=1.2),
            Rectangle((50, -80), 42, 160, facecolor="#45a85f", alpha=0.14, zorder=1.2),
            Rectangle((8, -80), 42, 160, facecolor="#e89430", alpha=0.14, zorder=1.2),
        ]
        for r in rects:
            ax.add_patch(r)
            r.set_clip_path(floor_patch)

    rv = Polygon(spec["river"], facecolor=COL_RIVER, edgecolor="#2474ab", linewidth=1.1, alpha=0.86, zorder=2)
    ax.add_patch(rv)
    rv.set_clip_path(floor_patch)

    for b in spec["bushes"]:
        bp = Polygon(b["pts"], facecolor=COL_BUSH, edgecolor=COL_BUSH_EDGE, linewidth=0.9, zorder=3)
        ax.add_patch(bp)
        bp.set_clip_path(floor_patch)

    if wall_thick_mode and masks is not None:
        # Exact per-pixel SDF wall thickness heatmap inside interior walls!
        # 2 * wall_half_thick = local thickness in world units: <= 3.7u Blue (Thin), 3.7-6.2u Amber (Med), >6.2u Charcoal (Thick)
        thick_u = masks["wall_half_thick"] * 2.0
        cat = np.zeros((masks["h"], masks["w"]), dtype=np.uint8)
        iw = masks["interior_wall"]
        cat[iw & (thick_u <= 3.8)] = 1
        cat[iw & (thick_u > 3.8) & (thick_u <= 6.2)] = 2
        cat[iw & (thick_u > 6.2)] = 3
        cmap = ListedColormap([(0, 0, 0, 0), "#3d8ce0", "#e69c35", "#323842"])
        ax.imshow(cat, extent=[WORLD_X_MIN, WORLD_X_MAX, WORLD_Y_MIN, WORLD_Y_MAX], cmap=cmap, vmin=0, vmax=3, interpolation="nearest", zorder=4)
        ax.contour(masks["interior_wall"].astype(np.float32), levels=[0.5], colors="#0f1216", linewidths=0.9, origin="upper",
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
            r = 1.65 if "Buff" in c["archetype"] else 1.25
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

    fig, ax = setup_fig()
    draw_base_silhouette(ax, spec, show_markers=True, masks=masks)
    add_title_and_scale(fig, ax, "01 · Battlefield V1 — Unlabeled Silhouette Overview",
                        "Warm Ground = Walkable | Charcoal = Solid Cliffs | Dark Green = Individual Trees | Bright Green = Bushes | Blue = Navigable River")
    fig.savefig(RENDER_DIR / "01_silhouette_unlabeled.png", dpi=130, facecolor=COL_BG)
    plt.close(fig)

    fig, ax = setup_fig()
    draw_base_silhouette(ax, spec, show_markers=True, masks=masks)
    add_title_and_scale(fig, ax, "02 · Annotated Regions, Lanes, Camps & Objectives",
                        f"Playable 250u × 140u | Mid T1–T1: {metrics['lanes']['Mid']['t1_to_t1_u']}u | Top/Bot T1–T1: {metrics['lanes']['Top']['t1_to_t1_u']}u / {metrics['lanes']['Bot']['t1_to_t1_u']}u | Floor Walkable: {metrics['area_breakdown_pct']['walkable_of_floor']}%")
    for txt, xy in [
        ("BLUE CITADEL", (-112, 26)), ("RED CITADEL", (112, 26)),
        ("BLUE SAFE JUNGLE (6)", (-73, 71.5)), ("RED SAFE JUNGLE (6)", (73, 71.5)),
        ("BLUE ADV (4)", (-32, 57.0)), ("RED ADV (4)", (32, 57.0)),
        ("TOP SOLO · Enclosed Mouth + Tree Loop", (0, 62.8)),
        ("BOT DUO LANE · Tri-Bush + Bounce Wall", (0, -64.5)),
        (f"MID LANE ({metrics['lanes']['Mid']['t1_to_t1_u']}u T1–T1)", (-39, 3.8)),
    ]:
        ax.text(xy[0], xy[1], txt, color="#f4efe0", fontsize=8.5, fontweight="bold", ha="center",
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

    fig, ax = setup_fig()
    draw_base_silhouette(ax, spec, show_markers=True, masks=masks)
    add_title_and_scale(fig, ax, "03 · Computed Dijkstra Routes, Rotations & Jungle Handoff",
                        f"S2N->A1N ground={metrics['jungle_by_team']['Blue']['s2_to_a1_ground_u']}u vs tree-cut={metrics['jungle_by_team']['Blue']['s2_to_a1_treecut_u']}u | S3N->Lane ground={metrics['jungle_by_team']['Blue']['s3_to_lane_ground_u']}u vs cut={metrics['jungle_by_team']['Blue']['s3_to_lane_treecut_u']}u")
    route_styles = [
        ("rot_Mid_to_Top", "#ffd859", 2.4, "-", "Mid↔Top"),
        ("rot_Mid_to_Bot", "#ffd859", 2.4, "-", "Mid↔Bot"),
        ("Blue_S2N_to_A1N_ground", "#ff6d59", 2.4, "-", "S2→A1 Ground (Detour)"),
        ("Blue_S2N_to_A1N_treecut", "#57f287", 2.2, "--", "S2→A1 Tortuga Tree-Cut"),
        ("Blue_S3N_to_TopLane_ground", "#ff9e59", 2.0, ":", "S3→Top Lane Ground"),
        ("Blue_S3N_to_TopLane_treecut", "#99ff99", 2.2, "--", "S3→Top Lane Tree-Cut"),
        ("Blue_Adv_gank_Top", "#4fd8ff", 2.2, "-", "Adv Gank Top"),
        ("Blue_Adv_gank_Mid", "#4fd8ff", 2.2, "-", "Adv Gank Mid"),
        ("Blue_Adv_gank_Bot", "#4fd8ff", 2.2, "-", "Adv Gank Bot"),
        ("Red_to_MidClash", "#f76d82", 2.0, "-.", "Red Fountain→Mid"),
    ]
    for rkey, col, lw, ls, lbl in route_styles:
        pts = np.asarray(metrics["sample_paths"][rkey]["pts"])
        if len(pts) >= 2:
            ax.plot(pts[:, 0], pts[:, 1], color=col, linewidth=lw, linestyle=ls, label=f"{lbl} ({metrics['sample_paths'][rkey]['dist_u']}u)", zorder=14)
    ax.legend(loc="lower right", fontsize=8, facecolor="#14181d", edgecolor="#4f5c66", labelcolor="#f0ead6", framealpha=0.92)
    fig.savefig(RENDER_DIR / "03_movement_pathing.png", dpi=130, facecolor=COL_BG)
    plt.close(fig)

    fig, ax = setup_fig()
    draw_base_silhouette(ax, spec, show_markers=True, masks=masks, zone_tint=True)
    add_title_and_scale(fig, ax, "04 · Safe vs. Advanced Jungle Zoning, Camp Clearings & Closed Loops",
                        f"Blue Safe 6-Camp Loop: {metrics['jungle_by_team']['Blue']['safe_closed_tour_u']}u | Blue Adv 4-Camp Loop: {metrics['jungle_by_team']['Blue']['adv_closed_tour_u']}u | Separated by Mountain Ridge + Gates")
    for c in spec["camps"]:
        col = "#68eb86" if c["zone"] == "Safe" else "#ffb54d"
        ax.add_patch(Circle((c["x"], c["y"]), c["clearRadius"], facecolor="none", edgecolor=col, linestyle="--", linewidth=1.3, alpha=0.85, zorder=12))
    for k, col in [("Blue_Safe_Tour", "#68eb86"), ("Blue_Adv_Tour", "#ffb54d"), ("Red_Safe_Tour", "#68eb86"), ("Red_Adv_Tour", "#ffb54d")]:
        pts = np.asarray(metrics["sample_paths"][k]["pts"])
        if len(pts) >= 2:
            ax.plot(pts[:, 0], pts[:, 1], color=col, linewidth=2.2, alpha=0.9, zorder=13)
    for gx, gy, lbl in [(-43.0, 52.5, "Outer Top Gate"), (-42.0, 8.8, "Mid Gate N"), (-52.8, 27.0, "Tree Cleft"), (-43.0, -52.5, "Outer Bot Gate")]:
        ax.text(gx, gy, lbl, color="#fff2c2", fontsize=7.5, ha="center",
                bbox=dict(boxstyle="round,pad=0.16", facecolor="#1e262b", edgecolor="#8ca696", alpha=0.92), zorder=16)
    fig.savefig(RENDER_DIR / "04_jungle_zoning_camps.png", dpi=130, facecolor=COL_BG)
    plt.close(fig)

    fig, ax = setup_fig()
    draw_base_silhouette(ax, spec, show_markers=True, wall_thick_mode=True, masks=masks)
    add_title_and_scale(fig, ax, "05 · Local Wall Thickness (SDF), Bomb Planter Hops & Slow Tortuga Tree Cuts",
                        "Blue=Thin (<=3.8u) | Amber=Med (3.8-6.2u) | Dark Grey=Thick Ridge (>6.2u) | Gold Trees=Sealed Destructible Shortcut Seams")
    for h in metrics["wall_hops"]:
        p1, p2 = h["from"], h["to"]
        ax.annotate("", xy=p2, xytext=p1, arrowprops=dict(arrowstyle="-|>", color="#ffeb59", lw=2.0, mutation_scale=13), zorder=15)
        mx, my = 0.5 * (p1[0] + p2[0]), 0.5 * (p1[1] + p2[1])
        ax.text(mx, my + 1.8, f"-{h['saved_u']:.0f}u", color="#ffeb59", fontsize=7.2, fontweight="bold", ha="center",
                bbox=dict(boxstyle="round,pad=0.12", facecolor="#14181d", edgecolor="none", alpha=0.82), zorder=16)
    fig.savefig(RENDER_DIR / "05_wall_crossing_trees.png", dpi=130, facecolor=COL_BG)
    plt.close(fig)

    fig, ax = setup_fig()
    draw_base_silhouette(ax, spec, show_markers=False, masks=masks)
    n_ov = len(metrics["connectivity"]["bush_wall_or_tree_overlaps"])
    add_title_and_scale(fig, ax, "06 · Walkable Bush Taxonomy, Choke Vision & Mid Sightline Audit",
                        f"All {metrics['counts']['bushes']} walkable bushes categorized by tactical role ({n_ov} wall/tree overlaps) + Mid Sniper sightline blocked outside lane")
    p_cols = {
        "lane_trading": ("#36e668", "Lane Trading / Alcove"),
        "gank_tribush": ("#ff69b4", "Bot Tri-Bush & River Mouth"),
        "gank_guard": ("#ff9c42", "Top River Guard"),
        "mid_river_pushed": ("#45e8e0", "Mid Pushed-Back River Brush"),
        "objective_vision": ("#c17eff", "Objective / River Pixel Bush"),
        "jungle_ambush": ("#ffe44d", "Jungle Corner Ambush / Gate"),
        "safe_invade_watch": ("#96ff59", "Safe Invade Watch"),
    }
    seen_p = set()
    for b in spec["bushes"]:
        c, lbl = p_cols.get(b["purpose"], ("#36e668", b["purpose"]))
        ax.add_patch(Polygon(b["pts"], facecolor=c, edgecolor="#0d1f12", linewidth=1.1, label=(lbl if lbl not in seen_p else None), zorder=12))
        seen_p.add(lbl)
    ax.plot([-93.0, 93.0], [0.0, 0.0], color="#ff5959", linestyle="--", linewidth=1.6, alpha=0.85, label="FPS Scope Long Mid Sightline (Blocked Outside Lane)", zorder=13)
    ax.legend(loc="lower right", fontsize=8, facecolor="#14181d", edgecolor="#4f5c66", labelcolor="#f0ead6", framealpha=0.92, ncol=2)
    fig.savefig(RENDER_DIR / "06_vision_bushes.png", dpi=130, facecolor=COL_BG)
    plt.close(fig)

    fig, axes = plt.subplots(2, 2, figsize=(16.0, 10.6), dpi=130)
    fig.patch.set_facecolor(COL_BG)
    panels = [
        ("A · Mid Lane, Pushed River Bushes & Patrol Shelves", (-36, 36), (-22, 22)),
        ("B · Top Solo Lane, Tree Juke Maze & North O1 Pit", (-64, 22), (14, 68)),
        ("C · Bot Duo Lane, Tri-Bush Fork, Bounce Wall & South O2 Pit", (-52, 28), (-68, -14)),
        ("D · Blue Safe-to-Advanced Mountain Ridge & Base Citadel", (-122, -26), (-56, 62)),
    ]
    for ax, (ptitle, xl, yl) in zip(axes.ravel(), panels):
        ax.set_facecolor(COL_BG)
        draw_base_silhouette(ax, spec, show_markers=True, wall_thick_mode=False, masks=masks)
        for h in metrics["wall_hops"]:
            ax.annotate("", xy=h["to"], xytext=h["from"], arrowprops=dict(arrowstyle="-|>", color="#ffeb59", lw=1.6, mutation_scale=11), zorder=14)
        ax.set_xlim(xl); ax.set_ylim(yl); ax.set_aspect("equal")
        ax.set_title(ptitle, color="#f0ead6", fontsize=11, fontweight="bold", pad=6)
        ax.tick_params(colors="#7c878d", labelsize=7.5)
        for sp in ax.spines.values():
            sp.set_edgecolor("#46525c")
    plt.tight_layout(rect=[0, 0, 1, 0.96])
    fig.suptitle("07 · Enlarged Key Gameplay Locations (Mid Plaza · Top Tree Loop & O1 · Bot Tri-Bush & O2 · Safe Mountain Ridge)",
                 color="#f0ead6", fontsize=13.5, fontweight="bold", y=0.985)
    fig.savefig(RENDER_DIR / "07_zoomed_key_locations.png", dpi=130, facecolor=COL_BG)
    plt.close(fig)


def build_html_viewer(spec, metrics, out_path):
    payload = json.dumps({"spec": spec, "metrics": metrics}, separators=(",", ":"))
    html = f"""<!doctype html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<title>The Sylvan Meridian — Battlefield V1 Interactive Viewer</title>
<style>
  * {{ box-sizing: border-box; }}
  body {{ margin: 0; background: #10151a; color: #e8e4d4; font: 14px/1.45 system-ui, -apple-system, sans-serif; display: grid; grid-template-columns: 325px 1fr; height: 100vh; overflow: hidden; }}
  aside {{ background: #161d24; border-right: 1px solid #2b3742; padding: 14px 16px; overflow-y: auto; display: flex; flex-direction: column; gap: 12px; }}
  h1 {{ margin: 0; font-size: 18px; color: #f5edd6; }}
  .sub {{ font-size: 12px; color: #9aa7b2; margin-top: 2px; }}
  h2 {{ margin: 6px 0 4px; font-size: 12px; text-transform: uppercase; letter-spacing: .06em; color: #b7c4cf; border-bottom: 1px solid #26313b; padding-bottom: 3px; }}
  .layers {{ display: grid; grid-template-columns: 1fr; gap: 4px; }}
  label {{ display: flex; align-items: center; gap: 7px; font-size: 13px; cursor: pointer; }}
  .btns {{ display: flex; flex-wrap: wrap; gap: 6px; }}
  button {{ background: #222d37; color: #eae4d2; border: 1px solid #3c4d5c; border-radius: 6px; padding: 5px 9px; font-size: 12px; cursor: pointer; }}
  button:hover {{ background: #2d3c4a; border-color: #d6c289; }}
  button.active {{ background: #d6c289; color: #161d24; font-weight: 600; }}
  #stage {{ position: relative; background: #0d1116; overflow: hidden; cursor: grab; }}
  #stage.panning {{ cursor: grabbing; }}
  svg {{ width: 100%; height: 100%; display: block; }}
  #hud {{ position: absolute; right: 12px; top: 12px; background: rgba(16,22,28,.9); border: 1px solid #3a4a58; border-radius: 8px; padding: 8px 12px; font-size: 12px; max-width: 310px; pointer-events: none; }}
  .stat {{ display: flex; justify-content: space-between; font-size: 12px; color: #c7d1d9; padding: 2px 0; }}
  .stat b {{ color: #f2e5ba; }}
</style>
</head>
<body>
<aside>
  <div>
    <h1>The Sylvan Meridian · V1</h1>
    <div class="sub">6v6 Battlefield Design Review · Authoritative Coords (1u ≈ 100 LoL u)</div>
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
      <button id="exportPng">Export PNG</button>
    </div>
  </div>
  <div>
    <h2>Verified Metrics (Dijkstra @ 2.90 / 3.75 u/s)</h2>
    <div id="metricsBox"></div>
  </div>
</aside>
<main id="stage">
  <svg id="mapSvg" xmlns="http://www.w3.org/2000/svg" viewBox="-134 -84 268 168"></svg>
  <div id="hud">Hover elements for details · Scroll to zoom · Drag to pan</div>
</main>
<script>
const DATA = {payload};
const spec = DATA.spec, metrics = DATA.metrics;
const svg = document.getElementById('mapSvg');
const stage = document.getElementById('stage');
const hud = document.getElementById('hud');

const LAYERS = [
  ['zones', 'Jungle Zones (Safe vs Adv)', false],
  ['river', 'Navigable River', true],
  ['lanes', 'Lane Centerlines & Widths', true],
  ['bushes', 'Walkable Bushes', true],
  ['walls', 'Charcoal Hard Walls', true],
  ['trees', 'Individual Trees (Amber=Cuttable)', true],
  ['structures', 'Towers, Barracks, Cores & Fountains', true],
  ['camps', '20 Jungle Camps & 4 Objectives', true],
  ['routes', 'Dijkstra Routes & Safe/Adv Tours', false],
  ['hops', 'Wall-Crossing Opportunities', true],
  ['sightlines', 'FPS Mid Sightline', false],
  ['grid', '20u World Grid', false],
];

const state = Object.fromEntries(LAYERS.map(([k,_,d]) => [k, d]));
const layerList = document.getElementById('layerList');
LAYERS.forEach(([k, label, def]) => {{
  const lb = document.createElement('label');
  const cb = document.createElement('input');
  cb.type = 'checkbox'; cb.checked = def;
  cb.onchange = () => {{ state[k] = cb.checked; document.getElementById('L_'+k).style.display = cb.checked ? 'inline' : 'none'; }};
  lb.append(cb, document.createTextNode(label));
  layerList.appendChild(lb);
}});

function el(tag, attrs={{}}) {{
  const e = document.createElementNS('http://www.w3.org/2000/svg', tag);
  for (const [k,v] of Object.entries(attrs)) e.setAttribute(k, v);
  return e;
}}
function ptsStr(pts) {{ return pts.map(p => `${{p[0]}},${{-p[1]}}`).join(' '); }}

function render() {{
  svg.innerHTML = '';
  const groups = {{}};
  svg.appendChild(el('rect', {{x:-134, y:-84, width:268, height:168, fill:'#14181d'}}));
  svg.appendChild(el('polygon', {{points: ptsStr(spec.island), fill:'#1c2026'}}));
  svg.appendChild(el('polygon', {{points: ptsStr(spec.floorBoundary), fill:'#d6ceb0', stroke:'#14181d', 'stroke-width':0.5}}));
  const defs = el('defs');
  const cp = el('clipPath', {{id:'fc'}});
  cp.appendChild(el('polygon', {{points: ptsStr(spec.floorBoundary)}}));
  defs.appendChild(cp); svg.appendChild(defs);
  const clipRoot = el('g', {{'clip-path':'url(#fc)'}});
  svg.appendChild(clipRoot);
  for (const [k] of LAYERS) {{
    const g = el('g', {{id:'L_'+k, style:`display:${{state[k]?'inline':'none'}}`}});
    clipRoot.appendChild(g); groups[k] = g;
  }}

  [[-92,'#45a85f'],[-50,'#e89430'],[50,'#45a85f'],[8,'#e89430']].forEach(([x,c]) => {{
    groups.zones.appendChild(el('rect', {{x, y:-76, width:42, height:152, fill:c, opacity:0.15}}));
  }});

  const rv = el('polygon', {{points: ptsStr(spec.river), fill:'#3494d6', opacity:0.86}});
  rv.dataset.info = 'Navigable River (13-16u channels + O1/O2 objective basins)';
  groups.river.appendChild(rv);

  for (const [ln, pts] of Object.entries(spec.lanes)) {{
    const pl = el('polyline', {{points: ptsStr(pts), fill:'none', stroke:'#f7eed0', 'stroke-width':ln==='Bot'?11.8:10.5, 'stroke-linecap':'round', 'stroke-linejoin':'round', opacity:0.25}});
    const cl = el('polyline', {{points: ptsStr(pts), fill:'none', stroke:'#fff8dc', 'stroke-width':0.55, 'stroke-dasharray':'2 2', opacity:0.8}});
    pl.dataset.info = `${{ln}} Lane (T1-T1: ${{metrics.lanes[ln].t1_to_t1_u}}u | Total: ${{metrics.lanes[ln].centerline_u}}u)`;
    groups.lanes.append(pl, cl);
  }}

  for (const b of spec.bushes) {{
    const bp = el('polygon', {{points: ptsStr(b.pts), fill:'#36cf54', stroke:'#1f7a32', 'stroke-width':0.25}});
    bp.dataset.info = `Bush ${{b.id}} (${{b.purpose}})`;
    groups.bushes.appendChild(bp);
  }}

  for (const w of spec.walls) {{
    const wp = el('polygon', {{points: ptsStr(w.pts), fill:'#1c2026', stroke:'#0c0e12', 'stroke-width':0.2}});
    wp.dataset.info = `Wall ${{w.id}} [${{w.tag}}]`;
    groups.walls.appendChild(wp);
  }}

  for (const t of spec.trees) {{
    const tc = el('circle', {{cx:t.x, cy:-t.y, r:t.r, fill:t.cuttable?'#c9892e':'#1c5c32', stroke:t.cuttable?'#ffe08a':'#0f371d', 'stroke-width':0.22}});
    tc.dataset.info = `Tree ${{t.id}} (${{t.role}}${{t.cuttable?' · Cuttable Shortcut':''}})`;
    groups.trees.appendChild(tc);
  }}

  for (const [side, b] of Object.entries(spec.bases)) {{
    const col = side==='Blue'?'#2c7ef2':'#e34a3e';
    groups.structures.appendChild(el('circle', {{cx:b.fountain[0], cy:-b.fountain[1], r:5.0, fill:col, opacity:0.28, stroke:'#fff', 'stroke-width':0.3}}));
    groups.structures.appendChild(el('circle', {{cx:b.core[0], cy:-b.core[1], r:2.6, fill:col, stroke:'#fff', 'stroke-width':0.4}}));
    for (const bx of b.barracks) groups.structures.appendChild(el('circle', {{cx:bx[0], cy:-bx[1], r:1.35, fill:col, stroke:'#fff', 'stroke-width':0.25}}));
  }}
  for (const tw of spec.towers) {{
    const tc = el('circle', {{cx:tw.x, cy:-tw.y, r:1.25, fill:tw.team==='Blue'?'#2c7ef2':'#e34a3e', stroke:'#fff', 'stroke-width':0.3}});
    tc.dataset.info = `${{tw.id}} (${{tw.team}} ${{tw.lane}} ${{tw.tier}})`;
    groups.structures.appendChild(tc);
  }}

  for (const c of spec.camps) {{
    const cc = el('circle', {{cx:c.x, cy:-c.y, r:1.6, fill:c.zone==='Safe'?'#4ab565':'#e69435', stroke:'#14181d', 'stroke-width':0.35}});
    cc.dataset.info = `${{c.id}} · ${{c.zone}} · ${{c.archetype}}`;
    groups.camps.appendChild(cc);
  }}
  for (const o of spec.objectives) {{
    const oc = el('circle', {{cx:o.x, cy:-o.y, r:o.id.startsWith('O')?2.6:1.5, fill:'#945de6', stroke:'#fff', 'stroke-width':0.4}});
    oc.dataset.info = `${{o.id}}: ${{o.name}} (Opens ${{o.opens}})`;
    groups.camps.appendChild(oc);
  }}

  const rmap = {{
    'rot_Mid_to_Top':'#ffd859','rot_Mid_to_Bot':'#ffd859',
    'Blue_S2N_to_A1N_ground':'#ff6d59','Blue_S2N_to_A1N_treecut':'#57f287',
    'Blue_S3N_to_TopLane_ground':'#ff9e59','Blue_S3N_to_TopLane_treecut':'#99ff99',
    'Blue_Safe_Tour':'#68eb86','Blue_Adv_Tour':'#ffb54d',
    'Red_Safe_Tour':'#68eb86','Red_Adv_Tour':'#ffb54d',
    'Blue_Adv_gank_Mid':'#4fd8ff','Blue_Adv_gank_Top':'#4fd8ff','Blue_Adv_gank_Bot':'#4fd8ff'
  }};
  for (const [k,col] of Object.entries(rmap)) {{
    const sp = metrics.sample_paths[k];
    if (!sp) continue;
    const pl = el('polyline', {{points: ptsStr(sp.pts), fill:'none', stroke:col, 'stroke-width':0.65, opacity:0.9}});
    pl.dataset.info = `Route ${{k}}: ${{sp.dist_u}}u`;
    groups.routes.appendChild(pl);
  }}

  for (const h of metrics.wall_hops) {{
    const ln = el('line', {{x1:h.from[0], y1:-h.from[1], x2:h.to[0], y2:-h.to[1], stroke:'#ffeb59', 'stroke-width':0.6}});
    ln.dataset.info = `Wall Hop ${{h.region}}: ${{h.wall_thickness_u}}u wall, saves ${{h.saved_u}}u walk`;
    groups.hops.appendChild(ln);
    groups.hops.appendChild(el('circle', {{cx:h.to[0], cy:-h.to[1], r:0.7, fill:'#ffeb59'}}));
  }}

  groups.sightlines.appendChild(el('line', {{x1:-93, y1:0, x2:93, y2:0, stroke:'#ff5959', 'stroke-width':0.6, 'stroke-dasharray':'2 1.5'}}));
  for (let gx = -120; gx <= 120; gx += 20) groups.grid.appendChild(el('line', {{x1:gx, y1:-84, x2:gx, y2:84, stroke:'#fff', 'stroke-width':0.15, opacity:0.25}}));
  for (let gy = -80; gy <= 80; gy += 20) groups.grid.appendChild(el('line', {{x1:-134, y1:gy, x2:134, y2:gy, stroke:'#fff', 'stroke-width':0.15, opacity:0.25}}));

  const rg = el('g', {{id:'L_ruler'}});
  svg.appendChild(rg);
}}
render();

let vb = {{x:-134, y:-84, w:268, h:168}};
function setVB(x,y,w,h) {{ vb={{x,y,w,h}}; svg.setAttribute('viewBox', `${{x}} ${{y}} ${{w}} ${{h}}`); }}
const PRESETS = [
  ['Full Map', -134, -84, 268, 168],
  ['Mid & River', -36, -24, 72, 48],
  ['Top Solo + O1', -64, -68, 86, 54],
  ['Bot Duo + O2', -52, 14, 80, 54],
  ['Blue Safe Ridge', -124, -64, 96, 128],
];
const pdiv = document.getElementById('presets');
PRESETS.forEach(([name,x,y,w,h], idx) => {{
  const b = document.createElement('button'); b.textContent = name;
  if (idx===0) b.className='active';
  b.onclick = () => {{
    pdiv.querySelectorAll('button').forEach(x=>x.classList.remove('active'));
    b.classList.add('active'); setVB(x,y,w,h);
  }};
  pdiv.appendChild(b);
}});

function clientToWorld(cx, cy) {{
  const r = svg.getBoundingClientRect();
  return [vb.x + (cx - r.left) / r.width * vb.w, -(vb.y + (cy - r.top) / r.height * vb.h)];
}}

let panning=false, panStart=[0,0], vbStart=null, rulerMode=false, rulerPts=[];
stage.addEventListener('wheel', e => {{
  e.preventDefault();
  const f = e.deltaY > 0 ? 1.14 : 0.88;
  const r = svg.getBoundingClientRect();
  const mx = (e.clientX - r.left) / r.width, my = (e.clientY - r.top) / r.height;
  const nw = Math.max(24, Math.min(340, vb.w * f)), nh = nw * (168/268);
  setVB(vb.x + (vb.w - nw)*mx, vb.y + (vb.h - nh)*my, nw, nh);
}}, {{passive:false}});

stage.addEventListener('mousedown', e => {{
  if (rulerMode) {{
    const pt = clientToWorld(e.clientX, e.clientY);
    rulerPts.push(pt);
    if (rulerPts.length > 2) rulerPts = [pt];
    const rg = document.getElementById('L_ruler'); rg.innerHTML = '';
    for (const p of rulerPts) rg.appendChild(el('circle', {{cx:p[0], cy:-p[1], r:0.9, fill:'#ff59f7'}}));
    if (rulerPts.length === 2) {{
      rg.appendChild(el('line', {{x1:rulerPts[0][0], y1:-rulerPts[0][1], x2:rulerPts[1][0], y2:-rulerPts[1][1], stroke:'#ff59f7', 'stroke-width':0.7}}));
      const d = Math.hypot(rulerPts[1][0]-rulerPts[0][0], rulerPts[1][1]-rulerPts[0][1]);
      hud.innerHTML = `<b>Euclidean Distance:</b> ${{d.toFixed(2)}}u<br>At 2.90 u/s: ${{(d/2.90).toFixed(1)}}s · At 3.75 u/s: ${{(d/3.75).toFixed(1)}}s`;
    }}
    return;
  }}
  panning=true; panStart=[e.clientX, e.clientY]; vbStart={{...vb}}; stage.classList.add('panning');
}});
window.addEventListener('mousemove', e => {{
  if (panning) {{
    const r = svg.getBoundingClientRect();
    setVB(vbStart.x - (e.clientX-panStart[0])/r.width*vbStart.w, vbStart.y - (e.clientY-panStart[1])/r.height*vbStart.h, vbStart.w, vbStart.h);
  }} else if (!rulerMode || rulerPts.length < 2) {{
    const [wx, wy] = clientToWorld(e.clientX, e.clientY);
    const info = e.target && e.target.dataset && e.target.dataset.info ? e.target.dataset.info + '<br>' : '';
    hud.innerHTML = `${{info}}Coords: (${{wx.toFixed(1)}}, ${{wy.toFixed(1)}})`;
  }}
}});
window.addEventListener('mouseup', () => {{ panning=false; stage.classList.remove('panning'); }});
document.getElementById('rulerBtn').onclick = e => {{ rulerMode=!rulerMode; e.target.classList.toggle('active', rulerMode); }};
document.getElementById('clearRuler').onclick = () => {{ rulerPts=[]; document.getElementById('L_ruler').innerHTML=''; }};

document.getElementById('exportSvg').onclick = () => {{
  const blob = new Blob([svg.outerHTML], {{type:'image/svg+xml'}});
  const a = document.createElement('a'); a.href = URL.createObjectURL(blob); a.download = 'battlefield_v1.svg'; a.click();
}};
document.getElementById('exportPng').onclick = () => {{
  const img = new Image();
  const s = new XMLSerializer().serializeToString(svg);
  img.onload = () => {{
    const c = document.createElement('canvas'); c.width=1920; c.height=1204;
    c.getContext('2d').drawImage(img, 0, 0, c.width, c.height);
    const a = document.createElement('a'); a.href = c.toDataURL('image/png'); a.download = 'battlefield_v1.png'; a.click();
  }};
  img.src = 'data:image/svg+xml;base64,' + btoa(unescape(encodeURIComponent(s)));
}};

const mbox = document.getElementById('metricsBox');
const rows = [
  ['Walkable Floor %', `${{metrics.area_breakdown_pct.walkable_of_floor}}% (${{metrics.area_breakdown_pct.interior_walls_of_floor}}% cliffs)`],
  ['Mid T1–T1 / Side T1–T1', `${{metrics.lanes.Mid.t1_to_t1_u}}u / ${{metrics.lanes.Top.t1_to_t1_u}}u`],
  ['Safe S2→A1 (Ground / Cut)', `${{metrics.jungle_by_team.Blue.s2_to_a1_ground_u}}u / ${{metrics.jungle_by_team.Blue.s2_to_a1_treecut_u}}u`],
  ['Safe S3→Top (Ground / Cut)', `${{metrics.jungle_by_team.Blue.s3_to_lane_ground_u}}u / ${{metrics.jungle_by_team.Blue.s3_to_lane_treecut_u}}u`],
  ['Safe / Adv Closed Loop', `${{metrics.jungle_by_team.Blue.safe_closed_tour_u}}u / ${{metrics.jungle_by_team.Blue.adv_closed_tour_u}}u`],
  ['Adv Gank Mid / Safe Mid', `${{metrics.jungle_by_team.Blue.adv_gank_mid_u}}u / ${{metrics.jungle_by_team.Blue.safe_gank_mid_u}}u`],
  ['Verified Wall Hops / Trees', `${{metrics.counts.verified_wall_hops}} hops · ${{metrics.counts.trees}} trees`],
];
rows.forEach(([k,v]) => {{
  const d = document.createElement('div'); d.className='stat'; d.innerHTML=`<span>${{k}}</span><b>${{v}}</b>`; mbox.appendChild(d);
}});
</script>
</body>
</html>"""
    Path(out_path).write_text(html, encoding="utf-8")


def main():
    OUT_DIR.mkdir(parents=True, exist_ok=True)
    RENDER_DIR.mkdir(parents=True, exist_ok=True)

    spec = build_world_spec()
    masks = build_grid_masks(spec)
    metrics = validate_and_measure(spec, masks)

    (OUT_DIR / "battlefield_v1_geometry.json").write_text(json.dumps({"spec": spec, "metrics": metrics}, indent=2), encoding="utf-8")
    export_svg(spec, OUT_DIR / "battlefield_v1_silhouette.svg")
    render_all_pngs(spec, masks, metrics)
    build_html_viewer(spec, metrics, OUT_DIR / "battlefield_v1_viewer.html")

    print("=== BATTLEFIELD V1 PASS 4 AUDIT ===")
    print("Areas:", metrics["area_breakdown_pct"])
    print("Counts:", metrics["counts"])
    print("Connectivity:", metrics["connectivity"])
    print("Lanes:", metrics["lanes"])
    print("Fountain travel (u):", metrics["fountain_travel_u"])
    print("Rotations (u):", metrics["rotations_u"])
    print("Jungle Blue:", metrics["jungle_by_team"]["Blue"])
    print("Jungle Red :", metrics["jungle_by_team"]["Red"])
    print("Parity (% diff):", metrics["parity_checks"])
    print("Wall Hops:", metrics["wall_hops"])


if __name__ == "__main__":
    main()
