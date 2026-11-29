# v0.4.0 Implementation Plan & Requirements Tracker — The Battlefield & Pacing Update

> **Purpose:** Persistent engineering plan, baseline record, architectural roadmap, and full 83-section requirements traceability checklist for **v0.4.0: The Battlefield & Pacing Update**.
> **Status Separation Rule:** Approved design rules in the v0.4.0 specification are recorded as **Approved**, whereas derived initial timings, gold/XP tables, camp rewards, and experimental map dimensions remain **Provisional** until playtested and accepted by the designer.

---

## 1. Verified Pre-v0.4.0 Baseline (`9c22264`)

- **Repository HEAD:** `9c22264` (`docs(map): Battlefield V1 design checkpoint, geometry validator, silhouette renders & interactive viewer`). Untouched user files: `prototype/references/` and untracked `docs/map_design/Battlefield_V1_Review_Package.zip`.
- **Unity Environment:** `6000.6.0f1` (`prototype/ProjectSettings/ProjectVersion.txt`).
- **Pre-change Verification (`Moba.LaneSlice.LaneEditor.RunAllChecks`):** Executed in Unity batchmode (`553` lines read completely, exit code `0`, `Passed and read`) covering all 49 checks across `LaneMatchChecks` (`21`), `LaneResourceAndItemChecks` (`17`), `LanePerfAndUxChecks` (`5`), and `LaneNetChecks` (`6`).
- **Existing Playable Prototype Facts (`WoodlandLane` `v0.3.1`):**
  - Hero movement speeds & turn rates: **Miravel** `4.35 u/s` / `540°/s`, **Chain Laser Shooter** `4.00 u/s` / `560°/s`, **Ogre** `3.75 u/s` / `270°/s`, **Old Man Swordsman** `3.45 u/s` / `480°/s` (`UnitRadius = 0.48f`, `Accel = 26f`, `Decel = 32f`, slow cap `75%`).
  - Level & ability ranks: `maxLevel = 6`, `ultMinLevel = 4`, `XpThresholds = { 0, 180, 240, 320, 420, 540 }`, Q/W/E max `3` ranks, R max `2` ranks (`1` at L4–5, `2` at L6).
  - Economy & waves: `startingGold = 500`, `passiveGoldPerSecond = 2.0f`, `waveInterval = 26f`, `3` melee (`22g`, `44 XP`) + `1` ranged (`28g`, `54 XP`), `12u` unsplit XP radius, `heroKillGold = 210f` (no assist/shutdown), respawn `6.5 + 1.4*(lvl-1)`, no recall, single outer tower (`1350 HP`, `68 dmg`, no ramping) ends match.
  - Inventory & items: `MaxSlots = 6` (`HeroState.items[6]`), `44`-item recipe catalog (`21` approved components + `6` approved advanced items + `5` provisional starters `301–305` + `5` provisional Mana components + `7` provisional capstones).
  - Hardcoded 1v1 assumptions audited across `LaneMatch` (`HeroState[2]`, `TowerState[2]`, 4 `MovementCourse` graphs), `LaneMap` (`24f × 8.2f` corridor), `LaneMinionsAndTowers` (`X`-axis spawn, no unit collision/animations), `LaneBot` (`LaneTeam` keyed), `LaneWorld`/`LaneHud`/`LaneHeroSheet`/`LaneAbilityPreview` (6-slot grid, no wards, Level 6 / Rank `3/3/3/2` clamps), and `LaneNet` (`CreateAllocationAsync(1)`, single TCP/UTP client, 64 KB uncompressed JSON frame cap).

---

## 2. Stage Execution Sequence & Status

| Stage | Scope | Target Deliverable / Verification | Status |
|---|---|---|---|
| **Stage A** | Baseline audit, research benchmarks & persistent tracker | Baseline `RunAllChecks` passed (`9c22264`); `docs/14_V040_BATTLEFIELD_AND_PACING_PLAN.md` | **Done (`89c3aee`)** |
| **Stage B** | Battlefield V2 terrain refinement + `2.40 u/s` jungle & economy sim | `build_battlefield_v2.py`, `sim_v040_economy.py`, `docs/15_BATTLEFIELD_DESIGN_V2.md`, V2 PNGs + `sylvan_meridian_v2.json` | **Done (`69f0321`)** |
| **Stage C** | Generalized N-actor/map architecture, Unity `Sylvan Meridian V2` greybox, elevation, tree regrowth, `2.40 u/s` recalibration | `LaneRuleset`, `LaneMapDefinition`, `LaneNavGrid`, Unity `SylvanMeridianV2` playable exploration & `RunAllChecks` | **Done (`0d3c6de`)** |
| **Stage D** | Standard Level 22 (`6/6/6/4` ranks), derived XP & `100/65/45/35/28/24%` share, Gold/TTK economy, Respawn (`10–75s`), `10s` Recall, Fountain, Shop Undo, `-60/-30/0/1:00` Clock | `RunAllChecks` + `LaneStandardPacingChecks` | **Done (`62/62` checks passed)** |
| **Stage E** | `45s` Waves (`3M + 2R`, Catapult every 4th), Animated Minions (`MinionRig`) & synced projectiles, body-blocking, aggro, Tower ramping & `T1→T2→T3→Rax→T4→Core` progression | `RunAllChecks` + `LaneWaveAndStructureChecks` | **Done (`69/69` checks passed)** |
| **Stage F** | Permanent Starter Slot (`301–308`: Lantern, Hatchet, Compass + anti-abuse), 4 Monster archetypes, Vitality/Wanderer Buffs, River Wanderers, Fog of War (`+10%` HG vision), Observer & Sentry Wards | `LaneJungleVisionObjectiveChecks` | **Done (`76/76` checks passed)** |
| **Stage F.5** | Clear Top/Mid/Bot base entrances, continuous paved lane roads, aligned structures (`T1–T3` & Barracks), open jungle-lane links & `09_runtime_minion_routes.png` overlay | `build_battlefield_v2.py` + `ExportRuntimeMinionRoutes` + `RunAllChecks` | **Done (`76/76` checks passed)** |
| **Stage G** | Major Neutral Objectives (**Siege** North `20:00`, **Prosperity** South `10:00`) + 99% Killer Claim & Binary Hero Contest Capture State Machine | All 13 Section 76 capture test cases in Unity | **Done (`89/89` checks passed)** |
| **Stage H** | Standard 1-Lane & Standard 2-Lane battlefields, Flexible Rosters (`1v1/2v2/HvB/BvB/Mixed/Spectate`), Multi-Peer `TcpLaneLink` & `RelayLaneLink` (`512 KB` GZip codec) | `LaneMultiPeerNetChecks` + Quick Testing preservation | **Done (`95/95` checks passed)** |
| **Stage I** | FoW-respecting Hero-Specific Bots (lane/wave/combo/shop/jungle/ward/capture), Spectator Mode & Developer Controls (`[F9]`) | Automated BvB runs + Dev panel verification | **Done (`99/99` checks passed)** |
| **Stage J** | Deep Economy & Combat Stress Audits, `RunBalanceExperiments`, `RunPreviewPerfBench`, `BuildWindows`, 1v1 & 2v2 Smoke Tests, `v0.4.0` Release & Docs | Full Unity logs read + Section 83 Final Report | **Done (`docs/16_V040_RELEASE_REPORT.md`)** |

---

## 3. MOBA Design & Economy Research Notes (Stage A)

- **League of Legends (`Season 14 / Riot API` baseline):** `30s` wave cadence (`1:05` first wave), `1.9 g/s` (~114 GPM) passive gold, `120s` ordinary camp respawn, **Rift Scuttler** spawns dual at `2:55` (peaceful wander `155 MS`, flees at `255 MS`, unit collision radius `50`), then single random river half every `2:30` announced beforehand; **Dragon** `5:00 / 5m`; **Baron** `20:00 / 6m`. Champion collision radius ~`55–65` units (`1 Teemo ≈ 100 units`).
- **Dota 2 (`6.88` classic movement/economy reference):** Deliberate animations/turn rates, `30s` waves (`4 melee + 1 ranged + siege every 7th`), ~`46 GPM` passive gold, individual tree collision + juke routes + fog obstruction, stationary Sentry wards requiring allied vision to reveal & physical destruction of enemy Observer wards, long strategic windows (`40–70+ min` games possible).
- **Translation to Ultimate Free MOBA (`v0.4.0`):**
  - Combines deliberate **`2.40 u/s`** map traversal and `45s` macro waves (`3 melee + 2 ranged + catapult every 4th wave = every 3:00`) with League-responsive ability combat, zero uphill misses (`+10%` configurable high-ground vision bonus only), zero Dota gold loss/denying, free shared-charge Observer+Sentry vision, and original `6v6` Safe (`6` camps) vs. Advanced (`4` camps) jungle separation plus `99%` hero-contested objective capture.

---

## 4. Full 83-Section Requirements Traceability Matrix

| Spec Sections | Requirement Summary | Stage | Primary Implementation & Verification Target |
|---|---|---|---|
| **1–2** | Mission continuity, deliberate strategy + responsive combat, un-locked 6-role identity | A–J | `AGENTS.md`, `LaneRuleset.cs`, preservation of `WoodlandLane` (`QuickTesting`) |
| **3–14** | Battlefield V2 refinements: varied walls (keep `6.58u` base wall), organic trees (individual collision, multi-spot cuts, `5m` regrowth if clear), varied bushes, bank-recessed `O1/O2` pits, Top vs Bot depth, all-10-camp Safe/Adv separation @ `2.40 u/s`, elevated fortified bases, `+10%` HG vision, V1 preserved + V2 deliverables + Unity greybox | B, C | `scripts/map_design/build_battlefield_v2.py`, `docs/map_design/v2/`, `docs/15_BATTLEFIELD_DESIGN_V2.md`, `sylvan_meridian_v2.json`, `LaneNavGrid.cs`, `LaneWorld.Field.cs` |
| **15–17** | `2.40 u/s` mean movement reference (`Miravel 2.69`, `Laser 2.47`, `Ogre 2.32`, `Swordsman 2.13`), presets (`2.20 / 2.40 / 2.67 / 2.90 / 3.75`), selective physics recalibration, combat TTK targets (`3-5s` / `8-15s` / `20-35s` / `25-45s`), preserve curves & zero universal stat bonuses | C, D, J | `LaneTypes.cs`, `LaneHeroes.cs`, `LaneHeroLaser.cs`, `LaneBalanceHarness.cs` |
| **18–21** | Max Level `22`, every level grants `1` pt, `Q/W/E` `6` ranks (`1,3,5,7,9,11`), `R` `4` ranks (`6,11,16,21`), XP curve (`L2@2m .. L22@65m`), shared XP `100/65/45/35/28/24%`, UI/preview/bot adaptation | D | `LaneMatch.cs`, `LaneTypes.cs`, `LaneHeroes.cs`, `LaneHeroSheet.cs`, `LaneHud.cs`, `LaneAbilityPreview.cs`, `LaneBot.cs` |
| **22–28** | Start gold ≈ 1 starter, 6-item progression (`12-15m`..`65-75m`), `~25%` passive gold from `0:00`, kill/assist/shutdown/diminishing bounties, Respawn `10/20/35/50/75s` (no buyback/gold loss), Free `10s` Recall, Fountain `10% HP/s` + `15% Mana/s` + laser, Fountain departure speed boost | C, D | `LaneMatch.cs`, `LaneItems.cs`, `LaneHeroes.cs`, `LaneMinionsAndTowers.cs`, `LaneHud.cs` |
| **29–34** | `45s` waves (`3M + 2R`, `+1 Catapult` wave 4+ every 4th), `0:00` first spawn, `10-15s`/`20-25s` clear, animated melee/ranged/catapult + synced projectiles, body-blocking & hero-attack aggro, `T1→T2→T3→Barracks→T4→Core` chain, empowering minions, escalating tower hits (no plating/regen/invuln button) | E | `LaneMinionsAndTowers.cs`, `LaneWorld.Heroes.cs`, `LaneWorld.cs`, `LaneMatch.cs` |
| **35–40** | Permanent dedicated Starter Slot (`6` regular + `1` starter + wards), `-60s` buy / `-30s` gate lock (no sell/exchange/upgrade), revised `301–305` + `306 Companion's Lantern` (`~70%` solo income, shared charge pool, Guiding Flame/Light, soft anti-abuse) + shared `Woodland Mastery`/`Nature's Remedy` + `307 Forester's Hatchet` (`Bountiful Harvest` momentum + lane safeguard) + `308 Pathfinder's Compass` (`Trailblazer` + safeguard) | F | `LaneItems.cs`, `LaneTypes.cs`, `LaneMatch.cs`, `LaneItemIcons.cs`, `LaneHud.Shop.cs`, `LaneHud.cs`, `LaneHud.Encyclopedia.cs` |
| **41–45** | Safe (`+25–35%` sustainable PvE gold/XP) vs Adv impact distinction, deep camp-combat & route simulation, 4 monster types with leashes/telegraphs (no stacking/lane pulling), `Spirit of Vitality` & `Spirit of the Wanderer` buffs (`1:00` spawn, `2:30` ord, `5:00` buff, `4:00/3:00` Wanderer) | B, F, J | `sim_v040_economy.py`, `LaneJungleAndObjectives.cs`, `LaneBalanceHarness.cs` |
| **46–48** | **River Wanderer** (fleeing, river vision, `4:00` both -> `3:00` random + `30s` callout), **Siege** (`20:00/10m` wave buff) & **Prosperity** (`10:00/8m` team gold/XP), **99% Capture State Machine** (0 killer bounty, binary hero contest, ~`18s` reversal, `2s` final lock, respawn after resolution) | F, G | `LaneJungleAndObjectives.cs`, `LaneMatch.cs`, `LaneWorld.cs`, `LaneHud.cs` |
| **49–52** | Authoritative Team **Fog of War** (walls, trees, bushes, `+10%` elevated sight, 0 miss), Free **Observer** (`180s` dur, `180s/120s` CD) & stationary **Sentry** (`120s` dur, detects in allied vision) sharing `2` charges & `2` active limit (independent of AH) | F | `LaneVisionAndFog.cs`, `LaneWorld.cs`, `LaneHud.cs`, `LaneControls.cs` |
| **53–55** | 6 regular slots + duplicate stat stacking + unique named passives, no potions, Base-only shop (browse/plan anywhere, `70%` sell, `100%` undo stack before leave/use, preserve smart-buy/recipe tree/Compendium), `-60s / -30s / 0:00 / 1:00` opening sequence | D, F | `LaneMatch.cs`, `LaneItems.cs`, `LaneHud.Shop.cs`, `LaneHud.cs` |
| **56–60** | Preserve `Quick Testing` (`WoodlandLane`); add real-scale **Standard 1-Lane**, **Standard 2-Lane**, & playable **Sylvan Meridian V2** (`Explore`); support `1v1`, `HvB`, `BvB`, `2v2`, `Mixed`, `Spectate` | C, H, I | `LaneMapDefinition.cs`, `LaneRuleset.cs`, `LaneScene.cs`, `LaneHud.cs` |
| **61–64** | N-actor `LaneMatch`, `actorHeroId` orders, multi-peer `TcpLaneLink` & `RelayLaneLink` (`CreateAllocationAsync`), `512 KB` GZip codec, authoritative validation, split config, 12-hero perf budget | C, H, J | `LaneMatch.cs`, `LaneNet.cs`, `LaneTypes.cs`, `LanePerfBench.cs` |
| **65–77** | Hero-specific FoW-respecting Bots (`LaneBot`), Dev Tools `[F9]`, and comprehensive test suites covering map geometry, TTK, 65-min economy + anti-abuse, waves, 13 capture scenarios, FoW/wards, 2v2 net, and Quick Testing regression | C–J | `LaneBot.cs`, `LaneHud.Dev.cs`, `LaneEditor.cs`, `Lane*Checks.cs`, `LaneBalanceHarness.cs` |
| **78–83** | Stage A–J execution, living docs, Unity builds (`v0.4.0`), updater preservation, Section 83 Final Report | A–J | `CURRENT_STATE.md`, `14_V040_*`, `15_BATTLEFIELD_DESIGN_V2.md`, `WoodlandLane-Windows.zip` |

---

## 5. Approved vs. Provisional vs. Open Boundaries

- **Approved Rules (Do Not Alter):** `2.40 u/s` mean movement calibration reference; Level 22 max (`+1 pt`/lvl, Q/W/E 6 ranks @ 1/3/5/7/9/11, R 4 ranks @ 6/11/16/21); XP sharing `100/65/45/35/28/24%`; Respawn `10/20/35/50/75s` (no buyback/gold loss); `10s` free Recall; `10% HP/s` + `15% Mana/s` Fountain; `45s` waves (`3M + 2R + Catapult every 4th`); `T1→T2→T3→Barracks→T4→Core` without plating; permanent Starter Slot locking at `-30s` + Lantern/Hatchet/Compass designs; no Dota stacking/pulling; River Wanderer fleeing + river vision; Siege & Prosperity non-stacking rewards + 3-phase `99%` binary hero capture; free shared-charge Observer + stationary Sentry wards; zero uphill misses; `-60/-30/0:00/1:00` clock; existing hero scaling curve families & zero universal attribute bonuses.
- **Provisional Numerical Parameters:** Individual hero speed offsets (`2.69/2.47/2.32/2.13`), HP/damage/gold/XP numbers tuned to hit target match lengths (`60–80+ min`) and combat TTKs (`3–5s`, `8–15s`, `20–35s`, `25–45s`), Lantern charge count/cooldowns, Hatchet/Compass momentum caps, `5m` tree regrowth duration, `+10%` high-ground sight bonus, and exact camp timings.
- **Open Playtesting Items:** Objective creature identities/names, exact elevation vision feel in live camera playtesting, and future Stage 6v6 network stress beyond 2v2 real-process verification.
