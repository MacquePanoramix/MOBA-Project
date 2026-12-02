# Ultimate Free MOBA — `v0.5.0` Release, Balance & Verification Report (`Section 32`)

> **Status & Authority Boundary:** Approved hero mechanics, attribute/curve families, zero universal attribute bonuses (`STR`/`AGI`/`INT` never grant passive HP/AS/Mana), and `QuickTesting_WoodlandLane` preservation are **Locked / Approved by Luís**. All numerical stat budgets, growth scales, cooldowns, Standard item cost scaling (`1.60x`), jungle gold/XP rates, tower scalings, AI utility weights, and timing thresholds below are **Provisional / Experimental** values awaiting designer playtest and approval. **`v0.5.0` is packaged locally only — NOT pushed to remote or published to GitHub Releases.**

---

## 1. Summary of the Implemented Milestone

`v0.5.0: Heroes, Intelligence & Battlefield Balance` completes Stages 0–8 on local `main`, transforming the prototype from a `4`-hero `v0.4.1` slice into a `6`-hero, `6v6` bot-capable, spectator-ready, telemetry-instrumented MOBA build while preserving `QuickTesting_WoodlandLane`, `WoodlandDuel.unity`, `MovementLab.unity`, and `BotBrainKind.LegacyV04`:

1. **Two New Playable Heroes:** **Hero 5 — All-Passive Hero** (resourceless melee stack/Awakening fighter) and **Hero 6 — Bomb Planter** (Mana-based delayed-bomb, chain-farming, `W` wall-corridor, `E` Item-HP provocation, and `R` unstoppable barricade-run specialist with `[F]` timing checks).
2. **Standard Ecosystem Rebalance:** Multi-hero ownership fixes across abilities/zones/orbs/illusions/monsters, separated Level `22` Standard natural stat growth profiles (`LaneBalanceProfile`), item-only Movement Speed diminishing returns (`curveK = 0.50`), tiered `T1→T2→T3→Barracks→T4→Core` defense chains with `1.65x` Catapult siege multiplier, spawn-time monster progression (`+1.5% HP/min`, `+1.0% dmg/min`), Standard `1.60x` item cost scaling with capstone floors (`1450g–2350g`), and `Safe`/`Adv` jungle calibration (`1.29x` 6-vs-4 cycle ratio).
3. **Decentralized Fair Fog-of-War Bot AI (`V050`):** 1-snapshot-per-tick shared `TeamPerceptionView` + decaying `BotMemory`, `BotTeamCommBus` peer pings, 6 hero-agnostic `BotRole` assignments (`TopSolo`, `MidSolo`, `BotCarry`, `Support`, `SafeJungle`, `AdvancedJungle`), 18-goal utility macro w/ hysteresis, predictive aiming/AoE centering, zero-alloc local danger dodging, predictive last-hitting, all 6 hero tactical modules, genuine AI `[F]` timing checks, and `Beginner..Expert` difficulty bands.
4. **Full `6v6`, Spectator Mode, `[F9]` AI Diagnostics & Headless Batch Simulator:** `SixVsSixMirrored`, `SixVsSixAsymmetricMirrored`, `SixVsSixCustom`, `SixVsSixSpectate`, `SwapTeamSides`, deterministic `MatchSeed`, 12-actor Unity Relay (`11` guests) / TCP fixes, Spectator FoW toggle (`Omniscient`/`BlueTeam`/`RedTeam`, zero Spectator→Bot leak), `Pause/Resume [Space]`, `Step +1`, `0.5x–8x` speed, `[Tab]` 12-hero Scoreboard, optional `[F9]` AI Diagnostics + world route lines, and reproducible `30 Hz` batch simulation exporting CSV/JSON.

---

## 2. Full Hero Specifications (Approved Design vs. Provisional Numbers)

| Hero | Approved Role / Resource / Core Identity | Provisional Numbers Summary (`QuickTesting` & `Standard`) |
|---|---|---|
| **1. Ogre** | **Resourceless** caster tank. No basic attacks; CC-immune during committed casts/recovery; STR scales Q outer width, W knockback, E radius, stuns, & R scale. | Base `720` HP (`+40`), `60` AD (`+5`), `16` Arm (`+1.85`), `12` MR (`+1.25`); Standard ` ApplyStandardProgressionCurves`: Q `5.6s`, W `5.2s`, E `7.4s` CD; Split `sqrt(1+0.022*AGI)` windup vs Global `EffAS` recover. |
| **2. Miravel (Hero Luís)** | **Mana** sustain/control support & aura caster (`HealPower` starts `100%`, `+10%`/takedown kill or assist). Negative enemy net regen inflicts lethal HP loss; `INT` scales aura/orb/R radii & `E` DPS; `W` decoy & `E` ward stealth-safe. | `320 + 32/lvl` Mana (`2.6 + 0.25/lvl` MP/s); `530` HP (`+34`), `48` AD (`+3.5`), `8` Arm (`+1.15`), `18` MR (`+1.30`); `Q` `8.0/7.4/6.8s × AH`, `R` `26/34` Mana/s continuous Sanctum (`Weightlessness` honored on zone reapply). |
| **3. Old Man Swordsman** | **Resourceless** asymmetric twin-blade skirmisher: Hit 1 light sabre procs `W` **Stance Temper** (separate per-stack INT timers); Hit 2 heavy greatsword procs `E` **Vital Draw** (`% Max HP` + `HealPower` heal, denied if interrupted); `Q` slow arc; `R` execute dash. | `615` HP (`+40`), `54` AD (`+4.0`), `14` Arm (`+1.65`), `14` MR (`+1.20`), `+3.0% AS/lvl`; Hit 1 `48% AD`, Hit 2 `76% AD`; `swordsmanDisplaceCancelsSecondHit = true`. |
| **4. Chain Laser Shooter** | **Mana** bouncing ranged carry. Unlimited-bounce basic chain (`INT` hop radius & stacks); `Q` pierce beam; `W` overlapping slow fields; `E` animated step-back + decoy + rank stun; `R` upfront-Mana overdrive beam (`0` Mana per proc). | `300 + 28/lvl` Mana (`2.2 + 0.22/lvl` MP/s); `480` HP (`+30`), `46` AD (`+3.5`), `8` Arm (`+1.05`), `10` MR (`+0.90`); Standard `ApplyStandardProgressionCurves`: `laserChainDecay = 0.58f`, `laserChainMinRatio = 0.18f`, `laserBasicRecover = 0.74f`, `laserRProcInterval = 0.50f`. |
| **5. All-Passive Hero** | **Resourceless** purely passive melee fighter (**zero active Q/W/E/R casts**). Independent Q/W/E threshold stacks w/ grace & single-stack decay + refresh; **Awakening** triggers & pauses while all 4 overlap (`+50%` non-recursive active strength amp, basic-only lifesteal, STR Arm/MR, Tenacity; countdown on drop; death clears all). | `640` HP (`+44`), `56` AD (`+4.2`), `15` Arm (`+1.70`), `14` MR (`+1.25`), `1.6` HP5 (`+0.34`), `+2.2% AS/lvl`, `3.70` QT / `2.28` Std MS. Grace `5.0s`, decay `1.5s`/stack. Q: `4` hero basics (`+35%+15%/r` AS); W: `3` PvP hits/1s (`28+12/r+0.45*INT` DPS @ `0.5s`, `0` struct dmg); E: `3` stationary secs (`0.82+0.14/r+0.80*AGI/(AGI+55)` ability MS exempt from item DR); R: takedown (`26+16/r+0.40*STR` AD); Awaken: `15%×HPwr` LS, `15+45*STR/(STR+60)` Arm/MR, `25%` Tenacity, `6.0+0.06*INT`s CDn. |
| **6. Bomb Planter** | **Mana** zone-control tech specialist (**`W` is completely FREE even at `0` Mana**). Basics vs heroes deal `0` immediate dmg & plant unlimited delayed physical bombs (`~30s` fixed fuse, drop on carrier death, planter death defuses all owned bombs); last-hit minions/monsters chain-explode (excl. Major Obj); `Q` mutual push-off; `W` generic polygon wall hop + edge corridor + return; `E` FoW-reveal channel scaled ONLY by **Bonus Item HP** adding bomb amp; `R` running-only unstoppable sprint w/ `[F]` barricade skill checks + enemy single crossing check. | `310 + 28/lvl` Mana (`2.4 + 0.22/lvl` MP/s); `510` HP (`+32`), `50` AD (`+3.6`), `10` Arm (`+1.15`), `11` MR (`+1.00`), `1.4` HP5 (`+0.24`), `+2.0% AS/lvl`, `2.85u` range, `2.44` Std MS. Fuse `30.0s` (`48+1.25*AD`, `2.60+2.40*INT/(INT+65)u`); Chain `28+0.72*AD`; `Q` `40+6/r` Mana, `8.5s` CD, `2.65u` range, `28+8/r+0.55*STR` dmg, `2.20+0.25/r+2.80*STR/(STR+65)u` / `1.90+0.22/r+2.50*AGI/(AGI+65)u` push; `W` `0` Mana, `12.0s` CD after return, `2.85u` corridor, `5.20+0.20/r+3.00*AGI/(AGI+65)u` cap, `4.5+0.45/r+0.055*INTs` dur; `E` `45+8/r` Mana, `14.0s` CD, `+14%+3%/r+0.0035*INT/s`, `2.20+0.25/r+0.0040*ItemHP` dur; `R` `95+15/r` Mana, `48.0s` CD, fixed `2.60s`, `3/4/5/6` `[F]` checks, `3.00+2.60*STR/(STR+65)u` width, `4.5+0.045*STR` × `+25%/streak`. |

---

## 3. Final Provisional Hero & Ability Natural Progression (`std_v050_exp_default`, `HPx=1.75`)

Observed verbatim from [`prototype/Artifacts/balance_report_v050_stage7.txt`](../prototype/Artifacts/balance_report_v050_stage7.txt):

| Hero | L1 (HP / AD / Arm / MR / pEHP / Mana) | L11 (HP / AD / Arm / MR / AS / pEHP / Mana) | L22 (HP / AD / Arm / MR / AS / pEHP / mEHP / Mana) |
|---|---|---|---|
| **Ogre** | `720 / 60 / 16 / 12 / 835 / 0` | `1560 / 110 / 35 / 25 / 1.11x / 2098 / 0` | `2484 / 165 / 55 / 38 / 1.23x / 3846 / 3434 / 0` |
| **Miravel** | `530 / 48 / 8 / 18 / 572 / 320` | `1125 / 83 / 20 / 31 / 1.17x / 1344 / 560` | `1780 / 122 / 32 / 45 / 1.33x / 2352 / 2586 / 824` |
| **Swordsman** | `615 / 54 / 14 / 14 / 701 / 0` | `1315 / 94 / 31 / 26 / 1.26x / 1716 / 0` | `2085 / 138 / 49 / 39 / 1.50x / 3099 / 2902 / 0` |
| **Laser** | `480 / 46 / 8 / 10 / 518 / 300` | `1005 / 81 / 19 / 19 / 1.24x / 1191 / 510` | `1583 / 120 / 30 / 29 / 1.45x / 2058 / 2040 / 741` |
| **All-Passive** | `640 / 56 / 15 / 14 / 736 / 0` | `1410 / 98 / 32 / 27 / 1.24x / 1861 / 0` | `2257 / 144 / 51 / 40 / 1.45x / 3401 / 3165 / 0` |
| **Bomber** | `510 / 50 / 10 / 11 / 561 / 310` | `1070 / 86 / 22 / 21 / 1.22x / 1300 / 520` | `1686 / 126 / 34 / 32 / 1.42x / 2262 / 2226 / 751` |

- **`Giant's Heart` L22 Ogre Indirect Scaling Audit:** `std_v050_hp150` (`MaxHP=2882, AD=251.5, Defer=36.9%`) → `std_v050_exp_default` (`MaxHP=3134, AD=259.0, Defer=37.6%`) → `std_v050_hp200_ad125` (`MaxHP=3386, AD=292.8, Defer=38.2%`). Zero unapproved attribute leakage.

---

## 4. Balance Tables Comparing Stage 6 Before vs. Stage 7 After Values

| Metric / Scenario | Stage 6 (`f976fd8`) Baseline | Stage 7 (`97471e4`, Identical Sim in `v0.5.0`) | Target / Assessment |
|---|---|---|---|
| **6v6 Match Outcomes** | `3/3` (`Blue=2, Red=1`), `43.4–52.6m` | `4/4` (**`Blue=2, Red=2`**), `40.4–55.6m` | Symmetric side parity achieved; slightly faster than `60–80m` full-match target (open for Luís). |
| **Healthy `SafeJungle` Hoarding** | `5001` Blue `Swordsman` hoarded `8792g` (`0` items) | **`8/8 SafeJg`** bought `4–6` full items (zero hoarding) | Resolved via `1700g`/`2400g` recall overrides + `monsterClear`. |
| **All-Passive `BotCarry` Idle** | `1391.9s / 2628.5s / 3091.3s` (`Lv1 CS=0` on `Asym`/`AsymSwap`) | `Lv 7–11, CS 50–87`, idle `248–322s` (`1454.1s` in `AsymSwap`) | Resolved `rankE==0` block; `AsymSwap` idle remains tracked in Sec. 12. |
| **Bomb Planter MaxIdle & Bombs** | `MaxIdle 1442.8s` | `MaxIdle 408.4s`, `31.3 / 26.8` avg planted / detonated | Fixed premature disengage & plant range (`<=5.2u`). |
| **`MidSolo` Laser Kills / Avg** | `68 / 60 / 33` peak snowballs (`Lv22`) | **`26.4`** avg kills (`Lv 15.1`), `10,451g` avg | Controlled without removing identity. |
| **Jungle `Safe/Adv` Economy** | `1.62x` cycle / `1.83x` live 6v6 | **`1.29x`** cycle (`444g/792xp` vs `344g/616xp`) / `1.60x` live | Cycle hits `25–35%` Sec. 11 target cleanly. |
| **Tower Scaling (`towerDamagePerMin`)** | Stage 6 provisional (`0.0f` rate) | **`1.0f` / min** (`T1 90→150`, `T3 180→240`, `T4 220→280` @ `60m`) | Prevents late-game trivial dives. |
| **Bomb Planter Base/Dmg (Provisional)** | `450` HP `+28`, `7` Arm, `9` MR, `2.25u`, `38+1.15*AD` | **`510` HP `+32`**, **`10` Arm**, **`11` MR**, **`2.85u`**, **`48+1.25*AD`** | Survives early skirmishes and plants smoothly. |

**Deterministic TTK & Bomb Extremes Matrix (`balance_report_v050_stage7.txt`):**
- `Assassin_vs_Fragile` `[L6]`: `17.4s` RedKill (`B_AD=118 R_HP=743`) | `Assassin_vs_Fragile_L16`: Survived `45s`.
- `BalancedDuel_L11`: **`9.3s`** RedKill (within `8–15s` target) | `BalancedDuel_Mages_L11`: `5.3s` BlueKill.
- `Fighter_vs_Tank_L16`: `37.3s` RedKill | `Fighter_vs_Tank_L22`: **`29.8s`** BlueKill (within `20–35s` target).
- `Extreme_6xGiants_Ogre_vs_6xDraconic_Sword`: Survived `45s` | `Extreme_6xBanana_Laser_vs_6xGiants_Ogre`: `15.3s` BlueKill.
- `Bomb_HighAS_Banana`: `AD=238 AS=2.38x INT=136 -> BombDmg=345 Rad=4.22u E_Dur=2.75s` | `Bomb_HighAD_ExecAxe`: `BombDmg=485 R_Bar=9.54s` | `Bomb_HighItemHP_GiantsHeart`: `ItemHP=2600 -> E_Dur=13.15s R_Bar=17.10s`.

---

## 5. Item Recalibration Results

- **Catalog Integrity:** `47` total items (`21` Approved Components + `6` Approved Advanced + `5` Provisional Starters `301–305` + `3` Mode Starters `306–308` + `5` Provisional Components + `7` Provisional Capstones), **`negativeCombineCount = 0`**, `QuickTesting` costs preserved identically (`IronDagger=260g`, `GiantsHeart=2100g`, `301–305=180–250g`).
- **Standard-Only Scaling (`StandardItemCostScale = 1.60f`, non-starters rounded to `10g`):**
  - Starters `301–308`: `350g` | Approved Capstones: **Kindred** capped at `KindredCenser 1450g` (`+` **Blighted Thorn `1650g`**, **Chalice of Life `1890g`**, **The Coward's Shield `1920g`**, **Momentum Greaves `1950g`**, **Tidecaller Chalice `2050g`**, **Astral Reservoir `2150g`**, **Economist's Tome `2150g`**, **Colossus Pauldron `2350g`**, **Executioner's Axe `2480g`**, **Banana Blade `2960g`**, **Draconic Blade `3120g`**, **The Giant's Heart `3360g`**).
- **Role 6-Item Budgets:** Support `12,850g` (`Miravel`), MidSolo `13,150g` (`Laser`), SafeJungle `14,720g` (`All-Passive`), TopSolo `15,420g` (`Ogre`), AdvancedJungle `15,590g` (`Bomber`), BotCarry `15,760g` (`Swordsman`).
- **Item-Only Movement Speed Diminishing Returns (`curveK = 0.50`):** Raw `0.34→0.296`, `0.42→0.356`, `0.76→0.587`, `1.14→0.811`, `1.90→1.191`. Ability MS (`All-Passive [E]`) bypasses item DR cleanly.

---

## 6. Minion, Monster, Objective & Structure Balance Results

- **Structures (`T1→T2→T3→Rax→T4→Core`):** `T1 2800 HP / 30 Arm / 90 dmg` (`150` @ `60m`), `T2 3600 / 40 / 135`, `T3 4400 / 50 / 180` (`240` @ `60m`), `T4 4800 / 60 / 220` (`280` @ `60m`), `Barracks 3200 / 45`, `Core 7000 / 55`, `CatapultMult = 1.65x`, `TowerSnap.attackRange = 0f` on Barracks/Core (`guardRadius = 7.5f` preserved).
- **Active Wave Clear (`balance_report_v050_stage7.txt`):** `L1` `40.0s` (all 6) → `L6` (`Ogre 10.7s, Swordsman 12.9s, Laser 9.1s, All-Passive 20.2s`) → `L11` (`Ogre 7.1s, Swordsman 10.5s, Laser 6.3s, All-Passive 15.2s`).
- **Jungle (`Safe` vs `Adv`):** `6` Safe camps (`74g/132xp` base → **`444g / 792xp`** cycle, `14` monsters / `5280` total HP) vs `4` Adv camps (`86g/154xp` base → **`344g / 616xp`** cycle, `8` monsters / `3600` total HP) = **`1.29x`** cycle ratio (`+1.5% HP/min`, `+1.0% dmg/min`).
- **Objectives (`SylvanMeridian_6v6`):** Siege (`North 20:00 / 10:00`) & Prosperity (`South 10:00 / 8:00`) `99%` binary captures & River Wanderers (`4:00 / 3:00`) operate reliably across full `6v6` matches without FoW leaks.

---

## 7. AI Architecture Overview (`LaneBot*`)

1. **Perception & Memory (`LaneBotPerception.cs`):** Single `match.Snapshot()` per tick builds a strict per-team `TeamPerceptionView` honoring FoW & True Sight, paired with decaying `BotMemory` (`exp(-age/12f)`) and static camp coordinates (zero omniscience, zero cooldown/HP peeking).
2. **Decentralized Comms (`LaneBotComms.cs`):** Per-team `BotTeamCommBus` broadcasts bounded tactical pings (`4.0s` spam cooldown, `3.5s / 8u` spatial dedup, `10.0s` TTL) without a central hive-mind coordinator.
3. **Role-Agnostic Macro Utility (`LaneBotMacro.cs`, `LaneBotBuilds.cs`):** 6 roles (`TopSolo`, `MidSolo`, `BotCarry`, `Support`, `SafeJungle`, `AdvancedJungle`) assignable to any of the 6 heroes; 18 goals scored with `3.0s` commitment hysteresis & `+0.14` live switch margin, healthy-jungler recall gates (`1700g`/`2400g`), `monsterClear` & exposed-structure guards, Support last-hit etiquette, and adaptive Standard shop item paths.
4. **Mechanics & Hero Tactics (`LaneBotMechanics.cs`, `LaneBotTactics.cs`, `LaneBotDifficulty.cs`):** Velocity lead aiming, multi-unit AoE centering, zero-alloc local danger dodging, windup & Swordsman Hit-2 preservation, predictive last-hitting, `[F]` timing checks (`0.40..0.92` pass probability), failed-barricade endpoint detours, and all 6 hero-specific modules under `Beginner..Expert` human-like reaction profiles (`LegacyV04` preserved alongside).

---

## 8. Quantitative Old-vs-New Bot Benchmarks (Final Binary `v050_stage8_checks.log`)

- **Stage 4 6v6 (`240s` / `+3:00`, 12 actors):** `V050`: **`1.613 ms/tick`** | `Starters=12/12` | `TotalCS=20` | `TotalXP=5397` | `ActiveHeroes=12/12` | `ExtraSnaps=0` vs. `LegacyV04`: `1.704 ms/tick` | `Starters=12/12` | `TotalCS=17` | `TotalXP=4573`.
- **Stage 5 55s Wave Last-Hitting:** `V050 Expert`: **`CS=10 (WaitTicks=168, LastHitCmds=146)`** vs. `LegacyV04`: `CS=9`.
- **Stage 5 `Expert-vs-Advanced` (`240s`, `+3:00`):** `1.798 ms/tick | CS=19 | XP=2428 | Active=11/12 | Dodges=188 | Skillshots=33 | Windups=526 | ExtraSnaps=0 || JungleSafeClear=19.0s | 3Seed_1v1 CS=12_vs_2`.

---

## 9. Full 6v6 Match Results (`RunStage7BalanceSuite`, `97471e4`, Identical Simulation Code)

| Batch Match | Winner | Duration (Ticks, ms/t) | Kills (B vs R) | Structs (B vs R) | Obj (`Siege`, `Prosp`) |
|---|---|---|---|---|---|
| `7_6v6_Mirrored_5001` | **Blue** | `47.8m` (`87,792`t, `2.020 ms/t`) | `71 vs 25` | `13 vs 3` | `Siege 2v0`, `Prosp 2v2` |
| `7_6v6_Asym_5002` | **Red** | `55.6m` (`101,784`t, `2.120 ms/t`) | `81 vs 39` | `7 vs 15` | `Siege 1v1`, `Prosp 2v2` |
| `7_6v6_AsymSwap_5002` | **Blue** | `47.5m` (`87,302`t, `3.005 ms/t`) | `20 vs 87` | `11 vs 6` | `Siege 1v0`, `Prosp 2v1` |
| `7_6v6_Mirrored_5003` | **Red** | `40.4m` (`74,418`t, `2.521 ms/t`) | `16 vs 70` | `2 vs 13` | `Siege 0v2`, `Prosp 0v3` |

**Per-Hero Averages (`n=8` per hero):** `Ogre` `L9.4, 4.9/12.1/7.0, CS 34.4, 5205g`; `Laser` `L15.1, 26.4/10.6/4.5, CS 134.5, 10451g`; `All-Passive` `L10.8, 0.9/7.4/4.8, CS 51.6, Mon 58.8, 6800g, MaxIdle 1454.1s`; `Miravel` `L11.3, 10.9/13.9/7.9, CS 47.1, 7820g`; `Swordsman` `L14.4, 5.9/4.0/0.3, Mon 124.9, 10354g`; `Bomber` `L10.6, 2.3/10.3/4.0, Mon 76.4, 7230g, BombsP/D 31.3/26.8`.
**Per-Role Gold (`Support/SoloGold = 0.98x`, `SafeJg/AdvJgGold = 1.60x`):** `TopSolo 5801g`, `MidSolo 9957g`, `BotCarry 5738g`, `Support 7741g`, `SafeJg 11448g`, `AdvJg 7174g`.

---

## 10. Performance & Networking Results

- **Checks on Final Code (`v0.5.0`):** `Moba.LaneSlice.LaneEditor.RunAllChecks` (`v050_stage8_checks.log`, `EXIT_CODE=0`) — all **19** suites passed (`BuildVersion == v0.5.0`, zero Spectator leak, `StartHostRelay` `11`-guest room size, `Standard_OneLane` victory in `34.1m`).
- **Pre-UI-Polish Editor Runs (unchanged simulation/balance/cache code):** `MovementLabChecks.Run` (`v050_stage8_movement_checks.log`, `EXIT_CODE=0`), `DuelEditor.RunAllChecks` (`v050_stage8_duel_checks.log`, `EXIT_CODE=0`), `RunBalanceExperiments` (`v050_stage8_balance.log`, `EXIT_CODE=0`), `RunPreviewPerfBench` (`v050_stage8_perf_editor.log`, `EXIT_CODE=0`, `3_GuideOpen_DemosON Avg=0.269ms`, `Mesh+=0, Mat+=0, Gen0=0`).
- **Windowed `1280×720` D3D12 GPU Perf (`RTX 4060 Laptop GPU`, `Ultra`, `perf_windowed_v050.txt`, `EXIT_CODE=0`, zero exceptions, pre-UI-polish):** `1_Lobby_GuideClosed 301.4 FPS (3.32ms)`, `2_Lobby_GuideOpen_DemosOFF 300.1 FPS`, `3_Lobby_GuideOpen_DemosON 240.8 FPS (4.15ms, Mesh+=0 Mat+=0)`, `4_Match_GuideClosed 300.8 FPS`, `5_Match_GuideOpen_DemosON 255.2 FPS (Mesh+=0 Mat+=1)`, `6_Compendium_DemosON 245.3 FPS (Mesh+=0 Mat+=0)`, `7_Compendium_OpenCloseCycle 286.0 FPS (Mesh+=0 Mat+=0)`, **`8_Sylvan6v6_Spectator_Live 299.1 FPS (3.34ms, UpdateAvg=0.09ms, OnGuiAvg=1.51ms, Mesh+=0 Mat+=0)`**.
- **Final-Binary TCP Loopback Smoke Test (`smoke_host_v050.log` `145` lines, `smoke_guest_v050.log` `163` lines, `HOST_EXIT=0 GUEST_EXIT=0`, zero exceptions):** `All-Passive` Host started (`Lane match started (Host, peers=1, mode=QuickTesting_WoodlandLane).`) and `Bomb Planter` Guest synced (`Lane match received (Guest, actor=2).`).

---

## 11. Representative Gameplay Screenshots (`1280×720` D3D12 Showcase)

Eight deterministic screenshots were captured from the final rebuilt `WoodlandLane.exe` (`-v050Shots`, `v050_stage8_shots_player.log`, `EXIT_CODE=0`) under [`prototype/Artifacts/v050_shots/`](../prototype/Artifacts/v050_shots/) and visually inspected:
1. `01_lobby_6v6_asymmetric.png`: 6-hero cards + `6v6 Asym` Blue/Red roster table & controls.
2. `02_hero_guide_allpassive.png`: All-Passive Guide + live `30 Hz` Burning Aura preview (`6.0s CDn`).
3. `03_hero_guide_bombplanter.png`: Bomb Planter Guide + `30 Hz` `W` wall-corridor preview (`2.60u`, `CD 8.5s`).
4. `04_allpassive_awakening_gameplay.png`: Awakened State active (`AWAKENED STATE: ALL 4 PASSIVES OVERLAP`), golden Awakening ring + Burning Aura + HUD `AMP 5,4s / 2,8s / 3,9s / 12,0s`.
5. `05_bombplanter_bombs_barricade_f_check.png`: `[BOMB x2]` on Ogre, tall glowing barricade, and active centered `BARRICADE [F] (Streak 1)` timing gauge.
6. `06_spectator_6v6_teamfight_scoreboard.png`: Sylvan Meridian 6v6 Spectator bar + `[Tab]` 12-hero Match Scoreboard (`BLUE 1 Kills (2988g) vs RED 0 Kills (2547g)`).
7. `07_spectator_f9_ai_diagnostics.png`: Blue FoW Spectator view + non-overlapping `[F9]` Dev bar & `AI DIAGNOSTICS [F9]` panel (`Bot #2 Blue Laser`, `Goal: Farm (0,52) Age:34,7s`, `Agg 1,06`).
8. `08_standard_shop_v050_costs.png`: Fountain Shop displaying Stage 7 Standard prices (`The Giant's Heart 3360g`, full interactive recipe tree).

*(Visual inspection caught `:0.1`/`:0.2` C# format bugs and `[F9]` Dev Bar / `SpectatorBar` overlap on the first capture pass; both were fixed cleanly, re-built, and re-verified visually.)*

---

## 12. Known Issues & Outstanding Design Decisions

- **Open balance/design questions (see [`docs/05_OPEN_QUESTIONS.md`](05_OPEN_QUESTIONS.md)):** `40.4–55.6m` 6v6 match clock vs `60–80m` preference, `All-Passive` BotCarry `AsymSwap` (`1454.1s` idle) priority, `Support/SoloGold` (`0.98x` vs `~0.70x` target), Bomb Planter `30s` fuse / `[F]` default / `E` Item-HP-only scaling, and final Hero 5 & 6 names.
- **Minor UI/perf notes:** Shop recipe sub-node labels truncate slightly on narrow cards (`Titanston...`), `5_Match_GuideOpen_DemosON` shows `Mat+=1` from live FX projectiles, and `30 Hz` fixed-tick quantization affects extreme `+500%..+1200% AS`.
- **Not run:** Live GitHub Release `v0.5.0` publication, live Actions `Publish Static Update Manifest` execution, live Unity Cloud Relay multiplayer, live auto-updater file swap, and human playtest by Luís.

---

## 13. Instructions for Designer Playtesting

1. **Run Locally:** Launch [`prototype/Builds/WindowsLane/WoodlandLane.exe`](../prototype/Builds/WindowsLane/WoodlandLane.exe) (or extract `prototype/Builds/WoodlandLane-Windows.zip` cleanly into a folder).
2. **Test the Two New Heroes (`1v1` or `6v6`):**
   - Pick **All-Passive Hero** (right-click enemy heroes for `Q` AS, take `1s`-spaced PvP hits for `W` Burning Aura, pause `3s` for `E` MS, get a kill/assist for `R` AD → overlap all 4 to trigger **Awakening**).
   - Pick **Bomb Planter** (`RMB` attaches `30s` bombs; last-hit minions/monsters for chain explosions; `[Q]` mutual push-off; `[W]` free wall hop across Sylvan rock polygons; `[E]` channel amplified by Bonus Item HP; `[R]` sprint + press **`[F]`** inside the green zone for multi-barricade streaks).
3. **Test Full `6v6`, Spectator & `[F9]` Diagnostics:** Select `Sylvan V2 (6v6)` + **`6v6 Asym`** or **`6v6 Spectate`**. Use **`Omniscient` / `Blue FoW` / `Red FoW`**, **`Pause [Space]`**, **`Step +1`**, **`0.5x–8x`**, **`[Tab]`** Scoreboard, and **`[F9]`** AI Diagnostics.
4. **Online Co-op:** Use **Host Relay Room** (copy/paste 6-character code) or **Host TCP (`0.0.0.0:47777`)**.

---

## 14. Windows Build & Package Information (`Local Only — Not Published`)

- **Executable:** `prototype/Builds/WindowsLane/WoodlandLane.exe` (`95.2 MB`, `version.txt == v0.5.0`, includes updated `HOW_TO_PLAY.txt` & `updater_config.json`).
- **Release ZIP:** `prototype/Builds/WoodlandLane-Windows.zip` — **`37,185,865` bytes (`35.46 MB`)**, `189` entries, `testzip` clean.
- **SHA-256:** `8ddaeff76710b7e8ed0437cccc95333ec7c1f028cdd2015c3d61e52566c85d7a`
- **Local Manifest:** `prototype/Builds/latest.json` (`schemaVersion: 1`, `version: "v0.5.0"`, `publishedAtUtc: "2026-12-02T17:06:53Z"`).
- **Remote Status:** **NOT pushed** (`main` commits & `v0.5.0` artifacts remain local pending Luís's approval).
