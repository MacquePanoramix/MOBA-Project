# Ultimate Free MOBA — `v0.6.0: Intelligence, Pacing & Refinement` Plan & Progress Ledger

> **Authority & Status Rule:** Approved mechanics, attribute/curve families, zero universal attribute bonuses (`STR`/`AGI`/`INT` never grant passive HP/AS/Mana), `QuickTesting_WoodlandLane`, `WoodlandDuel.unity`, `MovementLab.unity`, `BotBrainKind.LegacyV04`, and `docs/12_HERO_16_FPS_SPEC.md` / `docs/19_HERO_17_THE_KILLER_SPEC.md` preservation are **Locked / Approved by Luís**. All numerical timings, AI weights/policies, roguelike blessing values, economy curves, revised pacing targets, and provisional items/costs below are **Provisional / Experimental** parameters subject to automated harness testing and designer approval. Never promote provisional dials silently to Approved. **Hero 17 (The Killer) and other future hero concepts MUST NOT be implemented during `v0.6.0`.**

---

## 1. Stage 0 Repository, Hardware & Root-Cause Audit (`v0.5.0` / `00413b3`)

### 1.1 Hardware, Toolchain & `v0.5.0` Performance Baseline
- **Host Hardware & Toolchain:** `32` logical CPUs, `31.7 GB` total RAM (`9.3 GB` available at Stage 0 start, `70%` utilization), `3,294.6 GB` (`3.29 TB`) free on `D:`, `548.2 GB` free on `C:`, `.NET 9.0.308` & `.NET 10.0.400` SDKs, Python `3.12.10`.
- **`v0.5.0` Baseline (`53ccc9f` / `00413b3`):**
  - `Moba.LaneSlice.LaneEditor.RunAllChecks`: `EXIT_CODE=0`, `19/19` suites passing (`Stage 1–7` + UI/Net/Map checks).
  - `Moba.LaneSlice.LaneEditor.RunStage7BalanceSuite` (`97471e4`): `4/4` `SylvanMeridian_6v6` Core victories in `40.4–55.6m` (`Blue=2, Red=2`), running at `2.02–3.01 ms/tick` single-threaded inside Unity Editor Mono (`~0.25–0.40 matches/min`).
  - **Observed Bot Dysfunction in `v0.5.0`:** `All-Passive` BotCarry recorded `MaxIdle = 1454.1s` and `Awakenings = 0` across all 8 Stage 7 rows; designer spectator playtest (`37:49`, Blue `59` kills / `3` structures vs Red `18` kills / `11` structures, Red Core win) showed heroes hovering around Level 6 late into the match due to macro paralysis and pathing traps.

### 1.2 Nine Bot AI Failure Root Causes Identified (With Exact File/Line Citations)
1. **`TryStepOnOrb` Non-Owner Paralysis & Miravel Support Suppression ([`LaneBot.cs:546-550, 587-599, 1782-1801`](../prototype/Assets/LaneSlice/Runtime/LaneBot.cs) vs [`LaneMinionsAndTowers.cs:341-370`](../prototype/Assets/LaneSlice/Runtime/LaneMinionsAndTowers.cs)):** Allied teammates cannot pick up Miravel's orbs (`ownerHeroId` rule), yet `TryStepOnOrb` omits `o.ownerHeroId == self.id || o.ownerTeam != team`. It executes before windup preservation, dodging, and combat, causing `All-Passive` BotCarry to stand motionless on Miravel's orb for up to 11s per orb while Miravel Support shadows with `suppressLastHit = true`, paralyzing both heroes (`1454.1s` / `1061.9s` idle).
2. **Unbounded `FindNearestVisibleEnemy` ([`LaneBot.cs:193, 328-349, 578, 623-636, 669, 1728-1745`](../prototype/Assets/LaneSlice/Runtime/LaneBot.cs)):** Scans team-wide `VisibleEnemies` with no max radius, making `enemyVisible == true` nearly continuously across 6v6. Breaks macro travel, jungler transit, Ogre `EscortSiege`, and continually resets `UpdateReactionTimer` on cross-map enemy casts (blocking `DodgeMonsterSlam` and `DodgeDanger`).
3. **Curved Top/Bot Off-Wave Straight-Line `Lerp` & `Vector2.zero` Walkable Fallback ([`LaneBotMacro.cs:669-802, 916-937`](../prototype/Assets/LaneSlice/Runtime/LaneBotMacro.cs), [`LaneNavGrid.cs:386-396`](../prototype/Assets/LaneSlice/Runtime/LaneNavGrid.cs)):** Scans `VisibleEnemyMinions` within `13.0u`; when none are nearby, lerps straight across curved Top/Bot lanes into cliffs/walls 20–40u off-wave (0 CS, 0 XP).
4. **`All-Passive` `BotTacticalCmdKind.None` Freezes ([`LaneBotTactics.cs:695-727`](../prototype/Assets/LaneSlice/Runtime/LaneBotTactics.cs), [`LaneBot.cs:688-720`](../prototype/Assets/LaneSlice/Runtime/LaneBot.cs)):** `AllPassiveStackE` and `AllPassiveWaitAndStackE` return `BotTacticalCmdKind.None` with no `case None` handler; `AllPassiveWaitAndStackE` freezes up to `7.4u` away vs `1.90u` melee range; `Awakenings == 0` across all Stage 7 runs.
5. **`SafeJg` vs `AdvJg` `1.60x` Live Gap ([`LaneBotMacro.cs:356, 815`](../prototype/Assets/LaneSlice/Runtime/LaneBotMacro.cs), [`LaneBotPerception.cs:539-548`](../prototype/Assets/LaneSlice/Runtime/LaneBotPerception.cs), [`LaneBot.cs:859-896`](../prototype/Assets/LaneSlice/Runtime/LaneBot.cs)):** `SafeJg` scores camps higher (`0.88` vs `0.76`) and steals `Adv` camps starting Level 4 (`level < 4` guard), `BotCampMemory` is private/unshared, `AdvJg` is constantly pulled away by global Gank/Roam/Invade/pings, and `EngageMonster` casts zero abilities for 5 of 6 heroes.
6. **Hero Kit Execution Bugs ([`LaneBotTactics.cs`](../prototype/Assets/LaneSlice/Runtime/LaneBotTactics.cs), [`LaneBotBuilds.cs:275-289`](../prototype/Assets/LaneSlice/Runtime/LaneBotBuilds.cs)):** `BombPlanter` casts `Q` before planting (`810-815` before `840`), disengages early on 0-immediate-dmg basics, probes `aimDir` toward enemies for `W`, silently fails `R` when speed `< 0.45 * MS`, and loses `E` channel to macro overrides; `Ogre` knocks enemies to safety with `W`, casts `R` with 0 lead, walks onto creeps during CDs; `Miravel` locks 4.2s immobile `R` without danger cancel; `Swordsman` `isTwinSecondStrike` blocks `CastQ` during post-Hit-2 recover; `LaneBotBuilds.cs` levels `Q/W/E` evenly instead of prioritizing primary skills.
7. **Defense, Siege & Tactical Ordering Bugs ([`LaneBotMacro.cs:744, 957-984`](../prototype/Assets/LaneSlice/Runtime/LaneBotMacro.cs), [`LaneMatch.cs:679-760`](../prototype/Assets/LaneSlice/Runtime/LaneMatch.cs), [`LaneBot.cs:1803`](../prototype/Assets/LaneSlice/Runtime/LaneBot.cs), [`LaneBotMechanics.cs:937`](../prototype/Assets/LaneSlice/Runtime/LaneBotMechanics.cs)):** `FindThreatenedAlliedTower` returns the *first* tower in `view.Towers` (Top T1 inserted before Core, so T1 masks an exposed Core); Siege HP hysteresis ping-pongs (`65 HP` vs `85 HP`); `Ward`/`AttackWard`/`TryStepOnOrb` fire ahead of `ShouldPreserveActiveAnimation`/`TryFindBestDodgeMove`.
8. **Broken Predictive CS ([`LaneBotMechanics.cs:642, 785-808`](../prototype/Assets/LaneSlice/Runtime/LaneBotMechanics.cs)):** `EstimateIncomingAlliedDamage` sums *every* idle allied minion within `4.9u` regardless of target (3–4× overestimate) and omits remaining `Recover` timer and turn time.
9. **Dead Tactical Planner Flag ([`LaneBotDifficulty.cs:18`](../prototype/Assets/LaneSlice/Runtime/LaneBotDifficulty.cs)):** `useTacticalPlanner` is never read; only Ogre Q/E uses `ScoreTacticalAbility`; zero 1–3s multi-step lookahead exists.

### 1.3 Simulation Performance & Thread-Safety Findings (Stage 1 Infrastructure)
- **Zero UnityEngine Lifecycle Coupling in Pure Sim:** `29` Pure Simulation + Bot files in `prototype/Assets/LaneSlice/Runtime/` use only `Vector2`, `Mathf`, `Rect`, `KeyCode` (`LaneControls.cs`), `Resources.Load<TextAsset>` (`LaneMapDefinition.cs:219`), `JsonUtility` (`LaneMapDefinition.cs:224`, `LaneMatchSimulator.cs:470`), and `LaneScene.RosterPresetKind` (decoupled cleanly into `LaneTypes.cs`), enabling native `.NET 9` Release multi-core compilation against the exact same source files.
- **Four Concurrency Hazards Addressed in Stage 1:** (1) `LaneBot.SharedTickViewCache` lock (`LaneBot.cs`); (2) `LaneMapDefinition.cachedSylvanV2` lock + JSON injector (`LaneMapDefinition.cs`); (3) `LaneStandardMaps.cachedOneLane`/`cachedTwoLane` lock (`LaneStandardMaps.cs`); (4) `LaneMatchSimulator.RunBatch` `sharedMap` isolation — `LaneNavGrid` owns mutable per-match A* & dynamic obstacle arrays, so concurrent matches MUST each allocate `new LaneMap(...)` sharing only immutable `SylvanMapData`.
- **Zero-Behavior-Change Hot-Path Bottlenecks:** `LaneVisionAndFog.CanViewerSeeTarget` samples elevation before squared-distance reject; `LaneNavGrid.TryFindWallJump` scans all 56 walls without bounding-box reject; `new MovementTuning { ... }` allocates 11 objects per actor tick (`LaneHeroes.cs`, `LaneJungleAndObjectives.cs`, `LaneMinionsAndTowers.cs`).

### 1.4 Gameplay Mechanics, Terrain, Objectives, Team-Size & UI Findings (For Stages 3–4)
- **Six Recall Interruption Gaps (`Stage 3`):** (1) Minions passing `attackerHeroId = 0, BasicOrMinion` blocked by `LaneMatch.cs:2627` vs `LaneMinionsAndTowers.cs:917,1153`; (2) DoTs (`Draconic` Heat `LaneHeroes.cs:687`, `AllPassive W` `2541`) blocked by `!isDoT`; (3) Miravel negative regen (`LaneHeroes.cs:810-827`); (4) Ancient Vitality payout (`711-735`); (5) Bomb Planter basic plant (`LaneHeroBombPlanter.cs:97-133`); (6) `LaneOrderKind.Stop` (`LaneMatch.cs:1322-1339`), `ApplySilenceToHero`, and `TryStartRecall` while `bombWActive`.
- **Bomb Planter `[W]` Dynamic Return (`Stage 3`):** `StartBombWReturnJump` (`LaneHeroBombPlanter.cs:617-651`) unconditionally passes static `h.bombWOriginPos` into `FindSafeReturnSpot` (`LaneNavGrid.cs:677-713`).
- **Sylvan Meridian V2 Four Fused Safe-Jungle Cliff Pairs (`Stage 3`):** `gap = 0.040u`, `0` walkable cells (`scripts/map_design/build_battlefield_v2.py:282-301`, `sylvan_meridian_v2.json`): `[08] B_safe_s1N_elbow + [16] B_mid_t2_wall_N`, `[12] B_safe_s1S_hook + [18] B_mid_t2_wall_S`, `[09] R_safe_s1N_elbow + [17] R_mid_t2_wall_N`, `[13] R_safe_s1S_hook + [19] R_mid_t2_wall_S` (reduces `walls.Length` from `56` to `52`; update `LaneBattlefieldV2Checks.cs:24` in Stage 3).
- **Epic Monster Kill vs. Capture Rework (`Stage 3`):** `LaneJungleAndObjectives.cs:1059-1333` currently grants `0` Gold/XP on kill and awards all rewards on capture; `MajorObjectiveSnap` already auto-syncs fields via `JsonUtility`. Separate immediate kill Gold+XP (99% claim window) from territorial capture Blessing (pre-spawn seeded selection + public announcement across ~12–16 provisional Prosperity & ~12–16 provisional Siege blessings).
- **Intermediate Equal Team Sizes `1v1`–`6v6` (`Stage 3`):** Decouple from presets/maps across `LaneMatchPresets.cs`, `LaneScene.cs`, `LaneHud.cs`; expand `QuickTesting` `fountainRadius = 3.2f` (slots 3–5 spawn outside fountain); fix `RemotePickChanged`/`PeerConnected` slots, `StartHostRelay` room sizing, and `teamIdx` Human slot skip.
- **UI & Dynamic Scaling Presentation (`Stage 3`):** Lobby `700px` cap clips footer; Bottom Dock `126px` clips `Scalars`/status/Awakened `+`/Recall/5-char items/wards; Top Bar, Status Pills, Capture Bar vs Spectator Bar, RTS `8px` Dock overlap, Scoreboard slots 3–6, AI Diag vs Minimap, Shop/Hero Guide vs Dock, Recipe Tree 2nd-word clip; `LaneHud.cs:1864`/`2208` discards `ScalingRow.SummaryText`; QuickTesting reads stale `this.tuning`; Bomb Planter guide header missing; `"0.##"` rounds `0.0035`/`0.0040` to `0`.

---

## 2. Approved Mechanics vs. Provisional Experimental Parameters

| Domain | Approved / Locked Rules (Never Silently Alter) | Provisional / Experimental Parameters (Tunables) |
|---|---|---|
| **Core Architecture & Heroes** | All `v0.5.0` hero mechanics (`Ogre`, `Miravel`, `OldManSwordsman`, `ChainLaser`, `AllPassiveHero`, `BombPlanter` except explicit Recall & `[W]` dynamic-return corrections), scaling curve families (**Linear**, **Bounded**, **Unbounded**, **Inverse Duration**, **Fixed**), zero universal `STR`/`AGI`/`INT` bonuses, L22 Standard / L6 QuickTesting gates, preserved `QuickTesting_WoodlandLane` & `MovementLab`/`WoodlandDuel`, `Hero 16` & `Hero 17` docs unimplemented. | Hero numerical coefficients, cooldowns, mana costs, item costs/stats/recipes (plus any justified provisional `v0.6.0` items), camp/wave/tower durability & rewards. |
| **Recall & Bomb Planter `[W]`** | Immediate Recall interruption on all enemy damage (incl. minions, DoTs, monsters, towers, negative regen, Bomb Planter basic plant, status procs), `Stop`, Silence, or illegal state; dynamic nearest safe original-side return spot on early `[W]` recast OR end-in-place at natural `[W]` expiry with independent wall-specific cooldown; fixed `[W]` duration independent of INT & rank (superseding earlier INT/rank duration scaling). | Interruption tolerance windows (`0s` / immediate), fixed `[W]` corridor duration (`4.0s` leading provisional candidate), `FindDynamicReturnSpot` sampling resolution, wall cooldown values. |
| **Sylvan Meridian V2 Terrain & 3D Bushes** | Preserved 3-lane topology, river, towers/barracks, cuttable trees, bushes, walls except merging the 4 fused `0.040u`-gap Safe Jungle cliff pairs (`56 → 52` wall polys), fixing malformed/submerged geometry/trees-in-lanes, and grounded low-poly 3D bushes matching authoritative vision bounds. | Merged polygon bevels, tree/bush relocations outside roads/walls/water, terrain/water/road/cliff mesh rebuilds. |
| **Epic Monsters & Roguelike Blessings** | Kill grants immediate Gold + XP to killer/nearby/team & opens `99%` territorial claim pit; Capture awards pre-announced randomly-selected Roguelike Blessing (`Prosperity` permanent combat buffs; `Siege` temporary pushing buffs). | Specific blessing catalog effects/values (~12–16 Prosperity + ~12–16 Siege), kill vs capture reward split, timer cadences. |
| **Match Pacing, Tower Plating, Catch-Up & Team Sizes** | Full equal-team support `1v1`..`6v6` across all lane counts & maps; L22 cap preserved; role economy goals; fair FoW-only AI (`LegacyV04` & `V050` preserved); `QuickTesting` numerical profile untouched; percentage-based `Woodland Mastery` on Jungle Starters. | `35–45m` Standard match duration target, configurable Tower Plating experiment (superseding no-plating rule for `v0.6.0` trial), Gentle Comeback XP catch-up trial, `0:30 / 0:45 / 1:00` first jungle camp spawn trial, Hero & item tuning + Bomb Planter detonation timer (`15/18/20/25/30s` w/ `20s` leading candidate), AI league/RL weights. |

---

## 3. Persistent Stage 0–6 Milestone Checklist (`Sections 40–46` + §45 Continuation Roadmap)

| Stage | Scope | Status | Verification & Notes |
|---|---|---|---|
| **Stage 0** | Deep codebase/AI/mechanics/terrain/UI/hardware audit, persistent `v0.6.0` milestone ledger | **Complete (`5f67305`)** | Zero runtime edits; hardware/root-cause audit complete (`32` CPUs, `.NET 9.0.308`); committed locally. |
| **Stage 1** | Thread-safe decoupling, `.NET 9` multi-core CLI runner (`MobaSimCli`), hot-path speedups, `LaneAnomalyDetector` (`18` kinds + replay slice), `17` `LaneMechanicalBenchmarks`, Unity Suite #20, `v0.5.0` baselines | **Complete (`70b28f1`)** | `RunAllChecks` `20/20` (`EXIT_CODE=0`, Unity Mono `~3x` faster `0.523`/`0.558 ms/tick`); `.NET 9` `12`-thread `19.7 matches/min` (`0.042 ms/tick`, `139.3 MB` Peak RAM); `1,700`-encounter `V050` (`63.04`) vs `LegacyV04` (`54.93`) & `24`-match QA (`1,039` anomalies) recorded below. |
| **Stage 2** | Initial `BotBrainKind.V060` AI: 9 root-cause fixes, fair FoW shared camp memory, strategic planner, 1–3s tactical lookahead, 6 hero modules, 28-param CMA-ES, zero-cheat difficulty ladder, Suite #21 | **Complete (`36ad9cf`)** | `21/21` Unity `RunAllChecks` (`v060_stage2_checks.log`, `EXIT_CODE=0`); held-out `24-0` vs `LegacyV04` & `24-0` vs `V050`; `100×17` mech `74.01` vs `V050 70.70`; remaining weaknesses: `847` QA anomalies & `07_MeleePursuit 20/100` trigger Stage 2B–2D overhaul below. |
| **Stage 2B** | Foundational reliability (**2B-1:** minion crowd movement & melee reach/hit validation, §40 terrain merge `56→52`, malformed 3D surfaces & 3D bushes, geometry validator, `V060` Recall safety & predictive last-hit `Stop`/`WaitForTiming` fixes, Suite #22; **2B-2:** whole-battlefield entity QA, real anomaly root-cause fixes, valid `LaneMechanicalBenchmarks`, weak/regressed skill fixes incl. adaptive builds baseline) | **Stage 2B-1 Complete; Stage 2B-2 Next** | Stage 2B-1 verified `22/22` Unity `RunAllChecks`, `0` terrain anomalies in 12-match `qa-batch`, and `.NET 9` `parity` (`6101`/`5001`/`5002` `Victory=True`); preserves uncommitted Stage 3A partial Recall/`FindDynamicReturnSpot` work cleanly in tree. |
| **Stage 2C** | Advanced deterministic AI: hierarchical/multi-horizon strategic planning, adaptive shop policy (replaces fixed lists w/ curated comparison baseline), expanded tactical lookahead (MCTS/beam & extended Bomb Planter horizon), hero-specific mastery & offline specialist teachers | **Pending** | Evaluated strictly against held-out paired/side-swapped matches vs `LegacyV04`, `V050`, and Stage 2 `V060`. |
| **Stage 2D** | Automated learning & league infrastructure: 7-stage progressive curriculum academy, expanded CMA-ES + league self-play archive (Elo/styles), policy distillation & genuine RL (MAPPO/PPO via local CPU/GPU pipeline), resumable CLI runners & strict non-cheating FoW validation | **Pending** | Learned components enabled only when beating tuned deterministic baseline on held-out seeds; zero human/omni leaks. |
| **Stage 3** | Remaining gameplay & UI changes: finish Recall/Bomb Planter `[W]` (fixed `4s`, natural end-in-place, per-wall CD), Bomb Planter basic-attack anim & All-Passive low-poly warrior model, Epic Monster Kill-vs-Blessing (~24–32 blessings), `1v1..6v6`, Pathfinder's Compass starter fix & percentage Woodland Mastery, experimental Tower Plating + Comeback XP trials, full Lobby/HUD/dynamic-scaling UI overhaul | **Partial (Recall/`FindDynamicReturnSpot` in tree)** | Verified via unit suites, multi-resolution renders (`1280×720`..`2560×1440` + ultrawide), UI layout checks, and `0:30/0:45/1:00` camp-spawn trials. |
| **Stage 4** | Integrated AI & ecosystem rebalancing: `35–45m` Standard pacing, all 6 heroes/ability-by-ability/items, Bomb Planter fuse (`15/18/20/25/30s` w/ `20s` candidate), jungle starters, plating/catch-up/blessings controlled sweeps, AI retraining vs updated rules | **Pending** | Fixed-rules vs fixed-AI alternating experiments across `100s–1,000s` matches. |
| **Stage 5** | Large-scale held-out `.NET 9` validation (`1,000–5,000+` matches across team sizes, presets, roles, extreme builds) & autonomous anomaly sweep | **Pending** | Target near-zero anomalies, balanced side/hero win rates, `35–45m` pacing stability, zero `QuickTesting` regressions. |
| **Stage 6** | Unity parity checks, visual/UI/model/attack renders, TCP loopback smoke, Section 47 comprehensive final report, local Windows build, release ZIP/manifest (**NO remote push/publish without approval**) | **Pending** | Held locally for Luís's playtest and approval. |

---

## 4. Stage 1 Verification, `.NET 9` Throughput & Quantitative `v0.5.0` Baselines (`2026-12-02`)

### 4.1 Unity Editor Verification & Hot-Path Speedup (`RunAllChecks` `20/20`)
- **`Moba.LaneSlice.LaneEditor.RunAllChecks` (`prototype/Artifacts/v060_stage1_checks.log`, `EXIT_CODE=0`, `passed and read`):** All **20** suites passed including **Suite #20 (`LaneV060Stage1Checks`)** covering 8 synthetic anomaly detector trust checks (healthy pass + `NaN`, 28s idle, 125s gold hoarding, 48s unused skill points, 2u nav loop, OOB terrain, ignored exposed Core), concurrent `Parallel.For` 2-thread 900-tick Sylvan 6v6 bit-determinism, and 17-scenario mechanical benchmark determinism.
- **Stage 1A Zero-Behavior-Change Hot-Path Speedup inside Unity Mono:**
  - `Stage 4` 12-bot 240s benchmark: **`1.613 → 0.523 ms/tick`** (`~3.1x` faster).
  - `Stage 5` 12-bot 240s benchmark: **`1.669 → 0.558 ms/tick`** (`~3.0x` faster).

### 4.2 `.NET 9` Parity Probe & Cross-Process Determinism (`MobaSimCli`)
- **Cross-Process & Multi-Thread Determinism:** Separate `.NET 9` runs of `MobaSimCli parity` (`6101`, `5001`, `5002`) matched bit-for-bit across runs; all `48/48` matches across `1`, `4`, `8`, and `12` threads in `bench-throughput` produced identically **`876,097`** total ticks.
- **Unity vs. `.NET 9` `[ParityProbe]` Checkpoints:**
  - Geometry & Walkability: `Map1L` (`walls=9 trees=36 towers=10 camps=4 walkSample=213`) & `Map6v6` (`walls=56 trees=244 towers=22 camps=20 walkSample=115`) matched identically.
  - Early-Tick Equivalence (`seed=6101` `Standard_OneLane`): Matched Unity to 4 decimal places (`0.0000u`) through tick `3000` (`T=39.999s`, `H1=(-5.2240,1.3322,hp=182.72)`, `H2=(1.8586,0.3818,hp=595.00,cs=2)`); `Sylvan 5001` matched within `0.0001u–0.0020u` at `t1800–t2400`. Late multi-thousand-tick closed-loop divergence stems strictly from Mono SSE2 vs. `.NET 9` RyuJIT `libm` ULP differences across trig/exp calls.

### 4.3 Multi-Core Throughput Scaling (`12` Full 6v6 Sylvan Meridian Matches)

| Threads | Wall Time (s) | Total Ticks | Effective Wall ms/Tick | Throughput | Speedup vs 1T | Speedup vs Unity Mono (`2.5 ms/tick`) | Peak RAM |
|---:|---:|---:|---:|---:|---:|---:|---:|
| `1` | `248.89s` | `876,097` | `0.284` | `2.9 matches/min` | `1.00x` | `8.8x` | `65.4 MB` |
| `4` | `82.88s` | `876,097` | `0.095` | `8.7 matches/min` | `3.00x` | `26.4x` | `86.3 MB` |
| `8` | `44.37s` | `876,097` | `0.051` | `16.2 matches/min` | `5.61x` | `49.4x` | `124.8 MB` |
| `12` | `36.47s` | `876,097` | `0.042` | `19.7 matches/min` | `6.82x` | `60.1x` | `139.3 MB` |

### 4.4 17-Scenario Mechanical Baselines (`100` Encounters × `17` = `1,700` per Brain, `Expert`, `seed=7001`, `12` Threads)
- `V050` finished in `4201.0 ms` (`PeakRAM = 163.9 MB`, **`Overall = 63.04 / 100`**); `LegacyV04` finished in `3770.3 ms` (`PeakRAM = 175.9 MB`, **`Overall = 54.93 / 100`**).

| Scenario | `V050` Primary / Key Metrics | `V050` Comp | `LegacyV04` Primary / Key Metrics | `LegacyV04` Comp |
|---|---|---:|---|---:|
| `01_UncontestedFarming` | `LastHit=27.60%`, `Xp=471.24`, `Attempts=38.80` | `37.35` | `LastHit=40.20%`, `Xp=521.80` | `48.54` |
| `02_FarmingUnderHarassment` | `LastHit=14.20%`, `Surv=75.00%`, `DmgRatio=1.53` | `40.85` | `LastHit=29.00%`, `Surv=60.00%`, `DmgRatio=1.00` | `44.27` |
| `03_FarmingUnderTower` | `LastHit=86.00%`, `TowerDmg=3.40`, `Surv=100%` | `92.90` | `LastHit=68.50%`, `TowerDmg=0.00`, `Surv=100%` | `84.25` |
| `04_MovingTargetAiming` | `CastRate=2.75`, `Dmg=485.13` | `71.62` | `CastRate=3.75`, `Dmg=513.28` | `78.01` |
| `05_ProjectileTelegraphDodging` | `Dodges=24.88`, `DmgTaken=507.13`, `Surv=100%` | `85.66` | `Dodges=0.00`, `DmgTaken=817.74`, `Surv=62%` | `21.87` |
| `06_RangedVsMeleeSpacing` | `MeanDist=7.35`, `Taken=108.01`, `Dealt=456.89` | `89.21` | `MeanDist=4.90`, `Taken=556.38`, `Dealt=551.20` | `89.21` |
| `07_MeleePursuit` | `GapClose=20.00s`, `Dmg=0.00`, `Kill=0%` | `0.00` | `GapClose=20.00s`, `Dmg=0.00`, `Kill=0%` | `0.00` |
| `08_HeroSpecificCombos` | `Combo=67.00%`, `Casts=2.21`, `Mech=84.00%` | `74.65` | `Combo=33.00%`, `Casts=1.87`, `Mech=84.00%` | `55.95` |
| `09_JungleClearing` | `Clear=3.60s`, `EndHp=93.91%` | `83.27` | `Clear=4.13s`, `EndHp=91.21%` | `81.84` |
| `10_TowerDiving` | `Kill&Surv=34.00%`, `Suicide=0.00%` | `57.10` | `Kill&Surv=17.00%`, `Suicide=0.00%` | `46.05` |
| `11_GankingAndCounterganking` | `Takedown=16.00%`, `AllySaved=67.00%` | `41.62` | `Takedown=0.00%`, `AllySaved=50.00%` | `17.55` |
| `12_SmallSkirmishes` | `Win=100.00%`, `Surv=100.00%` | `100.00` | `Win=51.00%`, `Surv=83.50%` | `64.03` |
| `13_FullTeamfights` | `Win=64.00%`, `Kills=2.07`, `DmgEff=2.13` | `65.88` | `Win=71.00%`, `Kills=3.34`, `DmgEff=2.23` | `70.81` |
| `14_ObjectiveCapture` | `CapOrDmg=80.00%`, `Surv=100%` | `86.00` | `CapOrDmg=80.00%`, `Surv=100%` | `86.00` |
| `15_DefendingAndSieging` | `Success=50.00%`, `Surv=100%` | `62.50` | `Success=50.00%`, `Surv=100%` | `62.50` |
| `16_EscapingUnfavorable` | `Surv=83.00%`, `DistSaved=14.98u` | `83.00` | `Surv=83.00%`, `DistSaved=14.38u` | `83.00` |
| `17_HeroTimingChecks` | `Pass=0.00%`, `ChecksTotal=0.00` | `0.00` | `Pass=0.00%`, `ChecksTotal=0.00` | `0.00` |

### 4.5 24-Match Autonomous QA Anomaly Baseline (`V050` `Advanced`, `mixed` 6v6, `seed=6001..6024`, `12` Threads)
- **Run summary:** `WallTime = 113.36s`, `PeakRAM = 248.1 MB`, `Blue = 17 / Red = 7 / Timeouts = 0`, `AvgDur = 40.0m`.
- **Total Anomalies Detected: `1,039`** (`RepeatedFailedMoveOrders: 288`, `ProlongedUnexplainedIdle: 286`, `NavigationLoop: 167`, `LowLevelLateMatch: 149`, `RepeatedIdenticalDeaths: 44`, `IgnoredThreatenedStructure: 41`, `UnusedHeroMechanic: 30`, `IllegalTerrainPosition: 13`, `UnspentGoldHoarding: 10`, `IgnoredExposedCore: 5`, `UnusedAbilities: 5`, `FailedPurchaseLoop: 1`).
- **Deterministic Replay Slice Verified (`v060_stage1_sample_replay_slice.txt`):** `seed=6001` Hero `1` (`Ogre TopSolo`) flagged `LowLevelLateMatch` at `1200.0s` (`L5, CS=10`); replay trace `[1175..1205s]` directly showed `TopSolo` Ogre pulled across Mid river (`(-8.5,5.4) → (36.0,-0.3)`) by `goal=Trade(0.92..1.21)`.


---

## 5. Stage 2 Verification — `BotBrainKind.V060`, CMA-ES Optimization & Competence Evidence (`2026-12-02`)

### 5.1 Architecture & Root-Cause Fixes Implemented (`Zero Cheats / Strictly FoW`)
- **All `9` Stage 0 Bot Root Causes Resolved ([`LaneBotV060.cs`](../prototype/Assets/LaneSlice/Runtime/LaneBotV060.cs), [`LaneBotV060Macro.cs`](../prototype/Assets/LaneSlice/Runtime/LaneBotV060Macro.cs), [`LaneBotLookahead.cs`](../prototype/Assets/LaneSlice/Runtime/LaneBotLookahead.cs), [`LaneBotPolicy.cs`](../prototype/Assets/LaneSlice/Runtime/LaneBotPolicy.cs), [`LaneBotComms.cs`](../prototype/Assets/LaneSlice/Runtime/LaneBotComms.cs), [`LaneBotPerception.cs`](../prototype/Assets/LaneSlice/Runtime/LaneBotPerception.cs), [`LaneBotBuilds.cs`](../prototype/Assets/LaneSlice/Runtime/LaneBotBuilds.cs), [`LaneNavGrid.cs`](../prototype/Assets/LaneSlice/Runtime/LaneNavGrid.cs), [`LaneBot.cs`](../prototype/Assets/LaneSlice/Runtime/LaneBot.cs), [`LaneMatchSimulator.cs`](../prototype/Assets/LaneSlice/Runtime/LaneMatchSimulator.cs)):**
  - Strict FoW-legal `BotTeamSharedMemory` camp observations & soft claims via `UpdateWithSharedVision`; distance-bounded enemy queries & `SelectBestCombatTarget`; curved polyline lane routing (`ComputeCurvedLanePoint`) & expanded `NearestWalkable` search rings (`15..30`) with safe walkable origin fallback; anti-stuck / anti-loop A* recovery; `AttackMove`/`Move` arrival/stall guards.
  - Hierarchical `LaneBotLookahead` (`None`, `CommitCombo`, `TradeAndPoke`, `DirectOrder`) with 1vN focus-split & allied follow-up DPS math; accurate predictive last-hitting (`EstimateAccurateMinionIncoming` + `recoverRemaining` + `hitWindow`); upgraded 6-hero modules (All-Passive, Bomb Planter, Ogre, Miravel, Swordsman, Chain Laser) + all-hero Ogre/jungle kiting; 6th-item completion hoarding eliminated (`SelectNextPurchaseItemIdV060`).
  - Zero-cheat cognitive difficulty scaling (`Beginner` and `Intermediate` only: `2.20s` / `0.95s` macro cadence, local-only memory & `>24u` objective ignore on `Beginner`, `38f` / `18f` last-hit tolerances, reduced ping/gank/objective weights), leaving `Advanced` and `Expert` decisions bit-identical on macro utility.
- **QA Anomaly Detector Alignment (`LaneAnomalyDetector.cs`) & 12-Match Apples-to-Apples Reference (`seed=7101..7112`, `Advanced`, `mixed`):** Fixed false-positive combat-window counting (`Recover` phase + active attack `Windup`/`Recover`, `RepeatedFailedMoveOrders` gated on idle non-combat moves, `FailedPurchaseLoop` gated on `!fullBuild`). Re-running both brains under the fixed detector reduced total 12-match anomalies from **`518` (`V050` ref)** (`IllegalTerrainPosition=4`, `IgnoredExposedCore=6`, `UnspentGoldHoarding=5`, `UnusedHeroMechanic=16`, `IgnoredThreatenedStructure=21`, `LowLevelLateMatch=85`, `ProlongedUnexplainedIdle=135`, `RepeatedFailedMoveOrders=144`) to **`417` (`V060` pre-opt)** with **`0`** `IllegalTerrainPosition`, **`0`** `IgnoredExposedCore`, **`0`** `UnspentGoldHoarding`, **`0`** `FailedPurchaseLoop`, **`0`** `UnusedAbilities`, **`0`** `NonFinishingMatch`, `UnusedHeroMechanic=3`, `IgnoredThreatenedStructure=8`, `LowLevelLateMatch=52`.

### 5.2 Multi-Core Optimization, Self-Play & 5-Way Held-Out Generalization (`seeds 9101..9299`)
- **Automated Training (`MobaSimCli` `optimize-ai` & `train-learned-policy`):**
  - Separable CMA-ES over `28` `BotPolicyParams` (`6` gens × `6` pop, `seed=20001`): fitness `0.5899 → 0.7444` (`100%` archive win rate, `Mech=76.63`, `AvgDur=38.3m`, `34.0` anom/match).
  - Antithetic OpenAI-ES + Adam over `399`-weight FoW-only `BotLearnedValueModel` (`5` iters × `5` pairs, `seed=30001`): fitness `0.7363 → 0.7474` (`100%` archive win rate, `Mech=75.53`).

| Configuration | `50×17` Mech (`seed=9251`, `Expert`) | `16`-Match vs `V050` (`seed=9101`, `Adv`) | Head-to-Head Held-Out Test | Adoption Decision |
|---|---:|---|---|---|
| `V060_Planner` (un-tuned) | `72.73` | `16-0 (100%, 46.2m, +3764g, +9.4K, +1.2 Obj, +7.2 Struct)` | Baseline | Superseded |
| `V060_Optimized` (CMA-ES Gen 6) | **`73.63`** | **`16-0 (100%, 35.3m, +7021g, +9.5K, +4.1 Obj, +8.5 Struct)`** | vs `Planner` (`seed=9151`): **`11-5 (68.75%, Blue 8/8, Red 3/8, +2230g, +5.1 Obj, +4.3 Struct)`** | **Baked verbatim (`CreateBakedV060`)** |
| `V060_Learned` (Antithetic ES) | `73.57` | `16-0 (100%, 36.3m, +7567g, +13.5K, +4.0 Obj, +9.4 Struct)` | vs `Optimized` (`seed=9201`): **`7-9 (43.75%, Blue 6/8, Red 1/8, -26g, -1.8 Struct)`** | **Kept `enableLearnedModel = false`** |

### 5.3 Competence Gates & Zero-Cheat 4-Tier Difficulty Ladder (`passed and read`)
- **Held-Out 24-Match Competence Gates (`Advanced`, Side-Swapped 6v6):**
  - `V060` vs `LegacyV04` (`seed=9301`): **`24-0 (100.00%, Blue 12/12, Red 12/12, AvgDur=33.4m, GoldDiff=+22059, KillDiff=+65.1, ObjDiff=+4.7, StructDiff=+10.8)`** (`>= 80%` gate PASSED).
  - `V060` vs `V050` (`seed=9351`): **`24-0 (100.00%, Blue 12/12, Red 12/12, AvgDur=36.1m, GoldDiff=+7370, KillDiff=+12.2, ObjDiff=+4.0, StructDiff=+9.1)`** (`>= 75%` gate PASSED).
- **Strictly Monotonic 4-Tier Difficulty Ladder:**
  - `50×17` Mech (`seed=9401`, `V060`): **`Beginner = 67.80`** (`Wall=4361.2ms`) < **`Intermediate = 68.85`** (`Wall=4252.3ms`) < **`Advanced = 72.58`** < **`Expert = 74.51`**.
  - `12`-Match Paired 6v6 Arena:
    - `Expert` vs `Advanced` (`seed=9411`): **`7-5 (58.33%, Blue 4/6, Red 3/6, AvgDur=56.6m, GoldDiff=+1065, KillDiff=+5.9, ObjDiff=+0.3, StructDiff=+1.4)`**.
    - `Advanced` vs `Intermediate` (`seed=9421`): **`8-4 (66.67%, Blue 4/6, Red 4/6, AvgDur=51.2m, GoldDiff=+8297, KillDiff=+19.2, ObjDiff=+4.8, StructDiff=+2.4)`**.
    - `Intermediate` vs `Beginner` (`seed=9431`): **`11-1 (91.67%, Blue 6/6, Red 5/6, AvgDur=53.0m, GoldDiff=+8911, KillDiff=+11.9, ObjDiff=+6.3, StructDiff=+6.8)`**.

### 5.4 Held-Out `100×17 = 1,700`-Encounter Mechanical Benchmarks (`seed=9501`, `Expert`, `12` Threads)
- `LegacyV04`: `Wall=5664.9ms`, `PeakRAM=246.6 MB`, **`OverallComposite = 63.08/100`**.
- `V050`: `Wall=6229.6ms`, `PeakRAM=178.3 MB`, **`OverallComposite = 70.70/100`**.
- `V060`: `Wall=6833.3ms`, `PeakRAM=195.1 MB`, **`OverallComposite = 74.01/100`** (`+10.93` vs `LegacyV04`, `+3.31` vs `V050`).

| Scenario | `LegacyV04` Comp | `V050` Comp | `V060` Key Metrics | `V060` Comp |
|---|---:|---:|---|---:|
| `01_UncontestedFarming` | `74.04` | `60.19` | `LastHit=77.60%, Xp=694.84, Attempts=90.13` | **`81.96`** |
| `02_FarmingUnderHarassment` | `48.68` | `39.77` | `LastHit=37.60%, Surv=72.00%, DmgRatio=3.63` | **`51.12`** |
| `03_FarmingUnderTower` | `84.00` | `93.15` | `LastHit=79.50%, TowerDmg=9.96, Surv=100%` | `89.45` |
| `04_MovingTargetAiming` | `78.01` | `71.62` | `CastRate=3.00, Dmg=484.01, Casts=1.50` | `73.81` |
| `05_ProjectileTelegraphDodging` | `20.75` | `83.65` | `Dodges=33.42, DmgTaken=615.13, Surv=92%` | `80.40` |
| `06_RangedVsMeleeSpacing` | `89.21` | `89.21` | `MeanDist=5.79, Taken=284.91, Dealt=519.00` | `89.21` |
| `07_MeleePursuit` | `20.00` | `20.00` | `GapClose=14.08s, Dmg=88.16` | `20.00` |
| `08_HeroSpecificCombos` | `55.95` | `74.65` | `Combo=67.00%, Casts=1.87, Mech=84.00%` | **`74.65`** |
| `09_JungleClearing` | `81.79` | `83.23` | `Clear=3.91s, EndHp=93.77%, Dodges=1.43` | **`88.90`** |
| `10_TowerDiving` | `46.05` | `57.10` | `Kill&Surv=34.00%, Suicide=0.00%` | `57.10` |
| `11_GankingAndCounterganking` | `17.55` | `41.62` | `Takedown=17.00%, AllySaved=49.00%, Dmg=529.44` | `34.14` |
| `12_SmallSkirmishes` | `64.03` | `100.00` | `Win=84.00%, Surv=91.50%, Dmg=2177.62` | `87.48` |
| `13_FullTeamfights` | `60.79` | `56.21` | `Win=86.00%, Kills=3.56, DmgEff=3.63` | **`84.46`** |
| `14_ObjectiveCapture` | `86.00` | `86.00` | `CapOrDmg=100.00%, Surv=100%, HeroDmg=4020.77` | **`100.00`** |
| `15_DefendingAndSieging` | `62.50` | `62.50` | `Success=50.00%, Surv=100%, Struct/Saves=559.38` | `62.50` |
| `16_EscapingUnfavorable` | `83.00` | `83.00` | `Surv=83.00%, DistSaved=15.14u, HpEnd=20.19%` | `83.00` |
| `17_HeroTimingChecks` | `100.00` | `100.00` | `Pass=100.00%, Checks=4.00/2.00` | `100.00` |

### 5.5 24-Match Held-Out QA Sweep, `V060` Throughput & Unity Suite #21 (`21/21`)
- **24-Match Held-Out QA Sweep (`seed=9601..9624`, `V060 Advanced`, `mixed`, `12` Threads):** `WallTime=95.84s`, `PeakRAM=234.9 MB`, **`Blue=15 Red=9 Timeouts=0`**, `AvgDur=54.4m`, `TotalAnomalies=847`: **`0`** `UnusedAbilities`, **`0`** `NonFinishingMatch`, **`0`** `IgnoredExposedCore`, **`0`** `UnspentGoldHoarding`, **`0`** `FailedPurchaseLoop`, `IllegalTerrainPosition=2` (BombPlanter `[W]` / top cliff edge on Sylvan V2 — targeted directly in Stage 3), `UnusedHeroMechanic=13`, `IgnoredThreatenedStructure=32`, `RepeatedIdenticalDeaths=38`, `LowLevelLateMatch=93`, `NavigationLoop=191`, `ProlongedUnexplainedIdle=237`, `RepeatedFailedMoveOrders=241`.
- **`V060` Throughput (`bench-throughput --matches 12 --threads 1,12 --brain v060`):**
  - `1T`: `Wall=284.35s`, `1,067,625` ticks, `0.266 ms/tick`, `2.5 matches/min`, `9.4x` vs Unity Mono, `12/12` Victories, `71.1 MB` Peak RAM.
  - `12T`: `Wall=39.84s`, `1,067,625` ticks, **`0.037 ms/tick`**, **`18.1 matches/min`**, `7.14x` vs `1T`, **`67.0x` vs Unity Mono**, `12/12` Victories, `163.2 MB` Peak RAM.
- **Unity Batchmode Verification (`prototype/Artifacts/v060_stage2_checks.log`, `EXIT_CODE=0`, `passed and read`):** All **`21/21`** suites passed including Suite #21 [`LaneV060Stage2Checks.cs`](../prototype/Assets/LaneSlice/Editor/LaneV060Stage2Checks.cs) (`BotPolicyParams` serialization & `Clamp`, zero-init `BotLearnedValueModel`, FoW-legal `BotTeamSharedMemory`, live `QuickTesting` lookahead & adaptive builds, `01_UncontestedFarming` predictive CS `>=50%`/`>=55`, cognitive tier differentiation, `V060` parallel determinism, `LegacyV04`/`V050` compatibility) and tightened terrain-collision `BarricadeRun` verification in [`LaneV050Stage3Checks.cs`](../prototype/Assets/LaneSlice/Editor/LaneV050Stage3Checks.cs).

---

## 6. Stage 2B-1 Verification — Foundational Battlefield Reliability (`2026-12-06`)

### 6.1 Implemented Changes (`Sylvan Meridian V2`, Minion Crowds/Melee Reach, Validator & Farming/Recall Reliability)
- **Battlefield V2 Terrain, Elevation & Geometry Validator ([`scripts/map_design/build_battlefield_v2.py`](../scripts/map_design/build_battlefield_v2.py), [`sylvan_meridian_v2.json`](../prototype/Assets/LaneSlice/Resources/Maps/sylvan_meridian_v2.json), [`LaneBattlefieldGeometryValidator.cs`](../prototype/Assets/LaneSlice/Runtime/LaneBattlefieldGeometryValidator.cs)):** Merged the `4` `0.040u`-gap Safe Jungle cliff pairs (`56 → 52` walls), enforced exact Blue/Red elevation symmetry, repaired road/wall/river/tree/bush geometry (`0` wall pinches, `0` road overlaps, `0/244` flagged trees, `0` bush warnings/self-intersections, `0/128` out-of-floor river verts), updated [`DuelGeometry.cs`](../prototype/Assets/Duel/Runtime/DuelGeometry.cs), [`LaneWorld.cs`](../prototype/Assets/LaneSlice/Runtime/LaneWorld.cs), and [`LaneWorld.Field.cs`](../prototype/Assets/LaneSlice/Runtime/LaneWorld.Field.cs) to rebuild 3D surfaces and lit low-poly 3D bushes & cuttable autumn trees matching vision parity, and updated [`LaneBattlefieldV2Checks.cs`](../prototype/Assets/LaneSlice/Editor/LaneBattlefieldV2Checks.cs) (`walls.Length == 52`) + [`LaneJungleVisionObjectiveChecks.cs`](../prototype/Assets/LaneSlice/Editor/LaneJungleVisionObjectiveChecks.cs).
- **Minion Crowd Movement, `SpawnCustomMinion` & Provisional Standard Melee Reach ([`LaneMinionsAndTowers.cs`](../prototype/Assets/LaneSlice/Runtime/LaneMinionsAndTowers.cs), [`LaneMatch.cs`](../prototype/Assets/LaneSlice/Runtime/LaneMatch.cs), [`LaneRuleset.cs`](../prototype/Assets/LaneSlice/Runtime/LaneRuleset.cs), [`LaneBotMechanics.cs`](../prototype/Assets/LaneSlice/Runtime/LaneBotMechanics.cs)):** Set Standard-only provisional `minionMeleeRange = 0.92f` (keeping `QuickTesting_WoodlandLane` untouched), updated `EstimateIncomingAlliedDamage` to use `tuning.minionMeleeRange + 0.56f`, and initialized `kind`, `laneId = "Mid"`, `flankSign`, and closest `waypointIndex` in `SpawnCustomMinion`.
- **Recall Safety, Predictive Last-Hitting `WaitForTiming`/`Stop` & Macro Wave Closing ([`LaneBotMechanics.cs`](../prototype/Assets/LaneSlice/Runtime/LaneBotMechanics.cs), [`LaneBot.cs`](../prototype/Assets/LaneSlice/Runtime/LaneBot.cs), [`LaneBotMacro.cs`](../prototype/Assets/LaneSlice/Runtime/LaneBotMacro.cs), [`LaneBotV060.cs`](../prototype/Assets/LaneSlice/Runtime/LaneBotV060.cs)):** Added `IsSafeToChannelRecall`, `HasImmediateRecallThreat`, and post-interrupt `recallInterruptRetreatTimer`; gated non-emergency Recall when `allEnemiesDead`/`pushUnopposed` and pushed unopposed waves; fixed `SendMoveIfNeeded` to issue `Stop` when `attackTargetKind != None || isAttackMoving` so `WaitForTiming` does not auto-fire through `Recover`, split confirmed vs. speculative wave damage in `EstimateAccurateMinionIncoming`, and targeted highest-HP minions (`> 2.15× AD`) for `PushWave`. Preserved uncommitted Stage 3A partial Recall-interruption / Bomb Planter `[W]` `FindDynamicReturnSpot` foundation edits cleanly in the tree.

### 6.2 Verification Results (`compiled → tested on a rig`, `passed and read`)
- **Unity `6000.6.0f1` Batchmode (`Moba.LaneSlice.LaneEditor.RunAllChecks`, [`prototype/Artifacts/v060_stage2b1_checks.log`](../prototype/Artifacts/v060_stage2b1_checks.log), `EXIT_CODE=0`, `passed and read`):** All **`22/22`** suites passed cleanly, including Suite #10 `LaneBotAndDevToolChecks` (`4/4`), Suite #18 `LaneV050Stage6Checks` (`6/6`, Natural `Standard_OneLane` Core Victory in `60.1m`), Suite #20 `LaneV060Stage1Checks` (`3/3` + `[ParityProbe]` `Map6v6 walls=52 trees=244 towers=22 camps=20 walkSample=125`), Suite #21 `LaneV060Stage2Checks` (`6/6`), and new Suite #22 [`LaneV060Stage2B1Checks.cs`](../prototype/Assets/LaneSlice/Editor/LaneV060Stage2B1Checks.cs) (`4/4` Stage 2B-1 Battlefield, 3D Bush & Minion Combat checks).
- **`.NET 9` `MobaSimCli` Parity (`dotnet build` `0 Error(s)` + `parity`):** All 3 parity seeds finished with `Victory=True`:
  - `parity_stage6_1lane_6101`: `Victory=True Winner=Blue Clock=63.3m (3796.28s) Ticks=115522 Kills=11v2 Gold=8335v7531 Structs=7v2 ms/tick=0.033`.
  - `parity_stage7_mirrored_5001`: `Victory=True Winner=Blue Clock=55.7m (3340.16s) Ticks=101885 Kills=46v44 Gold=56659v55128 Structs=11v8 ms/tick=0.221`.
  - `parity_stage7_asym_5002`: `Victory=True Winner=Red Clock=36.4m (2181.41s) Ticks=67241 Kills=35v21 Gold=39640v31756 Structs=6v8 ms/tick=0.337`.
- **`.NET 9` Mechanical Farming Verification (`train-scenarios --encounters 3 --seed-start 9702 --brain v060 --diff expert --threads 1`):** `OverallComposite=74.91/100`; `01_UncontestedFarming LastHitPct=66.67 XpAttained=528.00 LastHitAttempts=21.33 Comp=73.28`, `02_FarmingUnderHarassment LastHitPct=60.00 Surv=100.00 Comp=73.57`, `03_FarmingUnderTower LastHitPct=83.33 Surv=100.00 Comp=90.90`.
- **`.NET 9` 12-Match QA Batch (`qa-batch --matches 12 --threads 12 --preset mixed --brain v060 --diff advanced --seed-start 9601`, [`summary.txt`](../prototype/Artifacts/v060_stage2b1_qa_final3/summary.txt), `passed and read`):** `WallTime=36.54s`, `PeakRAM=222.1 MB`, **`Blue=6 Red=6 Timeouts=0 AvgDur=57.3m`**, `TotalAnomalies=439` (`NavigationLoop=100`, `RepeatedFailedMoveOrders=128`, `ProlongedUnexplainedIdle=141`, `LowLevelLateMatch=52`, `IgnoredThreatenedStructure=10`, `RepeatedIdenticalDeaths=4`, `UnusedHeroMechanic=4`, **`IllegalTerrainPosition=0`**).
- **Hygiene Scans:** Unity `.meta`/GUID check reported `MISSING_META=0 DUPLICATE_GUIDS=0 TOTAL_METAS=88`; personal-path scan reported `PERSONAL_PATH_HITS=0`.
