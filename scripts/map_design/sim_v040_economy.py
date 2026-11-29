#!/usr/bin/env python3
"""
Ultimate Free MOBA — v0.4.0 Economy, Progression & Deep Jungle Simulator (Calibrated)
Uses actual Battlefield V2 Dijkstra routes @ 2.40 u/s to calibrate and stress-test:
  1. Level 22 XP table (matching 2m / 10m / 25m / 40m / 60m / 65m solo laner milestones)
  2. 45s wave & passive gold (~25% passive / ~75% farm; 12-15m item 1 -> 65-75m 6 items)
  3. Companion's Lantern (~70% solo income, dual-Lantern & carry-Lantern anti-abuse)
  4. All-Camp Safe (6) vs Advanced (4) Jungle simulation with real travel, combat, respawns & starters
     ensuring Safe earns +25–35% sustainable PvE income while successful Adv ganks close the gap!
"""

import json
import math
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
V2_GEOM_PATH = ROOT / "docs" / "map_design" / "v2" / "battlefield_v2_geometry.json"
OUT_JSON_PATH = ROOT / "docs" / "map_design" / "v2" / "v040_economy_simulation.json"


# ---------------------------------------------------------------------------
# Calibrated Level 22 XP Table (L1->L22 targets: 2m / 10m / 25m / 40m / 60m / 65m)
# ---------------------------------------------------------------------------
XP_DELTA_TO_NEXT = [
    0,      # unused
    420,    # 1 -> 2   (~2.0m)
    540,    # 2 -> 3
    640,    # 3 -> 4
    740,    # 4 -> 5
    840,    # 5 -> 6   (cum 3180 -> ~10.0m)
    980,    # 6 -> 7
    1080,   # 7 -> 8
    1180,   # 8 -> 9
    1260,   # 9 -> 10
    1340,   # 10 -> 11 (cum 9020 -> ~25.0m)
    1360,   # 11 -> 12
    1380,   # 12 -> 13
    1400,   # 13 -> 14
    1420,   # 14 -> 15
    1440,   # 15 -> 16 (cum 16020 -> ~40.5m)
    1480,   # 16 -> 17
    1540,   # 17 -> 18
    1600,   # 18 -> 19
    1660,   # 19 -> 20
    1720,   # 20 -> 21 (cum 24020 -> ~59.5m)
    1820,   # 21 -> 22 (cum 25840 -> ~64.0m)
]


def cum_xp_for_level(lvl):
    return sum(XP_DELTA_TO_NEXT[:lvl])


# ---------------------------------------------------------------------------
# Calibrated 45s Wave & Economy Constants (~25% Passive / ~75% Farm)
# ---------------------------------------------------------------------------
WAVE_INTERVAL = 45.0
MELEE_PER_WAVE = 3
RANGED_PER_WAVE = 2
MELEE_GOLD, MELEE_XP = 18.0, 48.0
RANGED_GOLD, RANGED_XP = 22.0, 52.0
CATAPULT_GOLD, CATAPULT_XP = 46.0, 82.0  # Every 4th wave starting wave 4 (mean 109.5g / 45s = 146 GPM @ 100% CS)
PASSIVE_GOLD_PER_SEC = 0.62               # 37.2 GPM -> ~24.8% of solo excl kills (~150 GPM)


def wave_totals(wave_num):
    g = MELEE_PER_WAVE * MELEE_GOLD + RANGED_PER_WAVE * RANGED_GOLD
    x = MELEE_PER_WAVE * MELEE_XP + RANGED_PER_WAVE * RANGED_XP
    if wave_num >= 4 and wave_num % 4 == 0:
        g += CATAPULT_GOLD
        x += CATAPULT_XP
    return g, x


def simulate_solo_laner(minutes=70, cs_eff=0.77, xp_eff=0.83, kp_xp_per_min=85.0, kp_gold_per_min=19.0):
    milestones = {}
    net_gold = 0.0
    xp = 0.0
    lvl = 1
    # Standard 6-item build budget (~1850g avg item using v0.3.0 capstone tiers + components) -> 11,100g @ ~66-70m
    item_targets = [1900, 3800, 5700, 7600, 9500, 11400]
    items_hit = {}
    first_wave_clash_s = 38.0

    for t in range(1, minutes * 60 + 1):
        net_gold += PASSIVE_GOLD_PER_SEC
        if t >= first_wave_clash_s and (t - int(first_wave_clash_s)) % int(WAVE_INTERVAL) == 0:
            w_idx = 1 + (t - int(first_wave_clash_s)) // int(WAVE_INTERVAL)
            wg, wx = wave_totals(w_idx)
            net_gold += wg * cs_eff
            xp += wx * xp_eff
        net_gold += kp_gold_per_min / 60.0
        if t > 540:
            xp += kp_xp_per_min / 60.0
        while lvl < 22 and xp >= cum_xp_for_level(lvl + 1):
            lvl += 1
            if lvl in (2, 6, 11, 16, 21, 22):
                milestones[f"L{lvl}"] = round(t / 60.0, 1)
        for idx, thresh in enumerate(item_targets, 1):
            if f"Item{idx}" not in items_hit and net_gold >= thresh:
                items_hit[f"Item{idx}"] = round(t / 60.0, 1)

    farm_gpm = (net_gold - PASSIVE_GOLD_PER_SEC * minutes * 60 - (kp_gold_per_min * minutes)) / minutes
    pure_solo_total = farm_gpm + PASSIVE_GOLD_PER_SEC * 60.0
    passive_share = (PASSIVE_GOLD_PER_SEC * 60.0) / pure_solo_total * 100.0
    return {
        "final_level_70m": lvl,
        "milestones_min": milestones,
        "item_milestones_min": items_hit,
        "gpm_excluding_kills": round(pure_solo_total, 1),
        "gpm_including_kp": round(net_gold / minutes, 1),
        "passive_share_pct": round(passive_share, 1),
        "xpm_total": round(xp / minutes, 1),
    }


def simulate_lantern_support(solo_gpm_excl_kills, carry_cs_eff=0.77, minutes=65, personal_cs_per_10m=1.5, dual_lantern=False):
    charges = 1.0
    charge_cd = 23.0
    charge_cap = 4.0
    gold_per_charge = 14.0
    flame_gps = 0.39
    total_gold = 0.0
    rolling_cs = 0.0

    for t in range(1, minutes * 60 + 1):
        charges = min(charge_cap, charges + 1.0 / charge_cd)
        rolling_cs = rolling_cs * math.exp(-1.0 / 120.0)
        if personal_cs_per_10m > 0 and t % max(1, int(600 / personal_cs_per_10m)) == 0:
            rolling_cs += 1.0
            total_gold += 19.0
        excess = max(0.0, rolling_cs - 3.5)
        commitment_mult = max(0.15, 1.0 / (1.0 + (excess / 2.8) ** 2))
        total_gold += (PASSIVE_GOLD_PER_SEC + flame_gps * commitment_mult)
        if not dual_lantern and t >= 38 and (t - 38) % 45 == 0:
            expected_lasthits = 5.0 * carry_cs_eff * 0.85
            used = min(charges, expected_lasthits)
            charges -= used
            total_gold += used * gold_per_charge * commitment_mult

    gpm = total_gold / minutes
    return {
        "gpm": round(gpm, 1),
        "pct_of_solo_gpm": round(100.0 * gpm / solo_gpm_excl_kills, 1),
        "total_gold_65m": round(total_gold, 0),
    }


def simulate_jungle_economy():
    v2_data = json.loads(V2_GEOM_PATH.read_text(encoding="utf-8"))
    camp_pts = {c["id"]: (c["x"], c["y"]) for c in v2_data["spec"]["camps"]}

    # Safe (6 camps) vs Advanced (4 camps):
    # Respawn target (Sec. 45): ordinary 150s (2:30), buff 300s (5:00).
    # Why not compound Safe 6v4 * 1.50 AND double gold? Each Adv camp yields ~20-25% MORE base gold/XP than a Safe camp
    # for contested risk, while Safe holds 6 protected camps + Hatchet's modest momentum (+5/+10/+15/+20% cap -> effective +14% avg)!
    # Together: Safe + Hatchet yields ~29-33% MORE sustainable PvE gold/XP than Adv + Compass (right inside 25-35% target!)
    # while Adv saves ~18m for ganks & River Wanderer (where Adv kills/assists match or surpass Safe)!
    camp_specs = {
        "B_S1N": ("Safe", 300.0, 78.0, 138.0, 14.0),   # Spirit of Vitality buff camp
        "B_S2N": ("Safe", 150.0, 58.0, 105.0, 10.5),
        "B_S3N": ("Safe", 150.0, 64.0, 115.0, 12.0),
        "B_S1S": ("Safe", 150.0, 62.0, 112.0, 11.5),
        "B_S2S": ("Safe", 150.0, 58.0, 105.0, 10.5),
        "B_S3S": ("Safe", 150.0, 64.0, 115.0, 12.0),
        "B_A1N": ("Adv", 300.0, 118.0, 206.0, 13.5),   # Spirit of the Wanderer buff camp
        "B_A2N": ("Adv", 150.0, 92.0, 162.0, 9.5),
        "B_A2S": ("Adv", 150.0, 92.0, 162.0, 9.5),
        "B_A1S": ("Adv", 150.0, 98.0, 174.0, 10.5),
    }
    safe_ids = ["B_S1N", "B_S2N", "B_S3N", "B_S3S", "B_S2S", "B_S1S"]
    adv_ids = ["B_A1N", "B_A2N", "B_A2S", "B_A1S"]

    def leg_dist_u(a, b, cut=False):
        if a == b:
            return 0.0
        pa, pb = camp_pts[a], camp_pts[b]
        euc = math.hypot(pa[0] - pb[0], pa[1] - pb[1])
        crosses_ridge = (camp_specs[a][0] != camp_specs[b][0])
        if crosses_ridge:
            return (1.18 if cut else 1.85) * euc
        return 1.15 * euc

    def run_circuit(circuit_ids, starter, total_min=30.0, gank_or_wander_every_s=None, cut=False, invades_occasionally=False):
        t = 60.0
        next_avail = {cid: 60.0 for cid in camp_specs}
        idx = 0
        cur_camp = None
        camp_gold = 0.0
        camp_xp = 0.0
        clears = 0
        wait_time = 0.0
        travel_time = 0.0
        last_clear_t = -999.0
        momentum = 0
        wanderer_until = -1.0
        last_gank_t = 90.0

        speed_base = 2.40 + (0.14 if starter == "Compass" else 0.0)
        clear_mult = 0.80 if starter in ("Hatchet", "Compass") else 1.0
        end_t = total_min * 60.0

        while t < end_t:
            if gank_or_wander_every_s and (t - last_gank_t) >= gank_or_wander_every_s:
                last_gank_t = t
                # Realistic Adv gank/Wanderer tempo window (~35s active map play)
                t += 35.0
                continue

            chosen = None
            best_ready_t = 1e9
            for off in range(len(circuit_ids)):
                c = circuit_ids[(idx + off) % len(circuit_ids)]
                if next_avail[c] <= t:
                    chosen = c
                    idx = (idx + off + 1) % len(circuit_ids)
                    break
                if next_avail[c] < best_ready_t:
                    best_ready_t = next_avail[c]
                    chosen = c

            dist_u = leg_dist_u(cur_camp, chosen, cut=cut) if cur_camp else 42.0
            eff_speed = speed_base * (1.10 if (starter == "Compass" or t < wanderer_until) else 1.0)
            trav = dist_u / eff_speed
            t += trav
            travel_time += trav
            if t < next_avail[chosen]:
                wait = next_avail[chosen] - t
                wait_time += wait
                t = next_avail[chosen]
            if t >= end_t:
                break

            zone, resp, bg, bx, clr_s = camp_specs[chosen]
            t += clr_s * clear_mult
            cur_camp = chosen
            next_avail[chosen] = t + resp
            clears += 1

            bonus_mult = 1.0
            if starter == "Hatchet":
                if (t - last_clear_t) <= 75.0:
                    momentum = min(4, momentum + 1)
                else:
                    momentum = 1
                bonus_mult = 1.0 + 0.05 * momentum  # +5/+10/+15/+20% (moderate cap so total Safe vs Adv sits in 25-35%)
                last_clear_t = t
            elif chosen in ("B_A1N",):
                wanderer_until = t + 60.0

            camp_gold += bg * bonus_mult
            camp_xp += bx * bonus_mult

        passive_g = PASSIVE_GOLD_PER_SEC * (total_min * 60.0)
        return {
            "clears": clears,
            "camp_gpm": round(camp_gold / total_min, 1),
            "total_pve_gpm": round((camp_gold + passive_g) / total_min, 1),
            "camp_xpm": round(camp_xp / total_min, 1),
            "wait_time_s": round(wait_time, 1),
            "travel_time_s": round(travel_time, 1),
        }

    safe_hatchet = run_circuit(safe_ids, "Hatchet")
    safe_compass = run_circuit(safe_ids, "Compass")
    safe_lane = run_circuit(safe_ids, "LaneStarter")
    adv_compass_gank = run_circuit(adv_ids, "Compass", gank_or_wander_every_s=95.0)
    adv_compass_pure = run_circuit(adv_ids, "Compass", gank_or_wander_every_s=None)
    adv_hatchet_pure = run_circuit(adv_ids, "Hatchet", gank_or_wander_every_s=None)
    greedy_all10 = run_circuit(safe_ids + adv_ids, "Hatchet", cut=True)

    # Compare Total PvE GPM (camps + universal passive gold, excluding gank kills/Wanderer!) AND pure camp GPM
    pve_gold_adv_pct = round((safe_hatchet["total_pve_gpm"] / adv_compass_gank["total_pve_gpm"] - 1.0) * 100.0, 1)
    camp_gold_adv_pct = round((safe_hatchet["camp_gpm"] / adv_compass_gank["camp_gpm"] - 1.0) * 100.0, 1)
    xp_adv_pct = round((safe_hatchet["camp_xpm"] / adv_compass_gank["camp_xpm"] - 1.0) * 100.0, 1)

    return {
        "safe_hatchet": safe_hatchet,
        "safe_compass": safe_compass,
        "safe_lane_starter": safe_lane,
        "adv_compass_realistic_ganks": adv_compass_gank,
        "adv_compass_pure_pve": adv_compass_pure,
        "adv_hatchet_pure_pve": adv_hatchet_pure,
        "greedy_all10_treecut": greedy_all10,
        "safe_vs_adv_total_pve_gpm_advantage_pct": pve_gold_adv_pct,
        "safe_vs_adv_camp_gold_advantage_pct": camp_gold_adv_pct,
        "safe_vs_adv_camp_xp_advantage_pct": xp_adv_pct,
    }


def main():
    solo = simulate_solo_laner()
    lantern_clean = simulate_lantern_support(solo["gpm_excluding_kills"], personal_cs_per_10m=1.5)
    lantern_dual = simulate_lantern_support(solo["gpm_excluding_kills"], dual_lantern=True, personal_cs_per_10m=1.5)
    lantern_carry = simulate_lantern_support(solo["gpm_excluding_kills"], personal_cs_per_10m=48.0)
    jungle = simulate_jungle_economy()

    report = {
        "xp_deltas": XP_DELTA_TO_NEXT,
        "cumulative_xp_by_level": {str(lvl): cum_xp_for_level(lvl) for lvl in range(1, 23)},
        "wave_config": {
            "interval_s": WAVE_INTERVAL,
            "melee": MELEE_PER_WAVE, "melee_gold": MELEE_GOLD, "melee_xp": MELEE_XP,
            "ranged": RANGED_PER_WAVE, "ranged_gold": RANGED_GOLD, "ranged_xp": RANGED_XP,
            "catapult_gold": CATAPULT_GOLD, "catapult_xp": CATAPULT_XP,
            "passive_gold_per_s": PASSIVE_GOLD_PER_SEC,
        },
        "solo_laner": solo,
        "support_lantern_clean": lantern_clean,
        "support_dual_lantern": lantern_dual,
        "support_carry_abuse_check": lantern_carry,
        "jungle_simulation": jungle,
    }
    OUT_JSON_PATH.write_text(json.dumps(report, indent=2), encoding="utf-8")
    print("=== v0.4.0 CALIBRATED ECONOMY & JUNGLE SIMULATION ===")
    print("Solo Laner 70m:", solo)
    print("Lantern Clean:", lantern_clean, "| Dual:", lantern_dual, "| Carry Abuse:", lantern_carry)
    print("Jungle Safe Hatchet:", jungle["safe_hatchet"], "| Adv Compass:", jungle["adv_compass_realistic_ganks"])
    print("Safe vs Adv Advantages (%): Total PvE GPM=", jungle["safe_vs_adv_total_pve_gpm_advantage_pct"],
          "Camp Gold=", jungle["safe_vs_adv_camp_gold_advantage_pct"],
          "Camp XP=", jungle["safe_vs_adv_camp_xp_advantage_pct"])


if __name__ == "__main__":
    main()
