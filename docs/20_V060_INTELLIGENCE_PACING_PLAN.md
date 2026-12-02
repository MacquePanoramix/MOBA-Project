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
| **Recall & Bomb Planter `[W]`** | Immediate Recall interruption on all enemy damage (incl. minions, DoTs, negative regen, Bomb Planter basic plant, status procs), `Stop`, Silence, or illegal state; dynamic nearest safe original-side return spot for Bomb Planter `[W]`. | Interruption tolerance windows (0s / immediate), search sampling resolution inside `FindSafeReturnSpot`. |
| **Sylvan Meridian V2 Terrain** | Preserved 3-lane topology, river, towers/barracks, cuttable trees, bushes, walls except merging the 4 fused `0.040u`-gap Safe Jungle cliff pairs (`56 → 52` wall polys). | Merged polygon vertex smoothing / bevel tolerance. |
| **Epic Monsters & Roguelike Blessings** | Kill grants immediate Gold + XP to killer/nearby/team & opens `99%` territorial claim pit; Capture awards pre-announced randomly-selected Roguelike Blessing (`Prosperity` permanent combat buffs; `Siege` temporary pushing buffs). | Specific blessing catalog effects/values (~12–16 Prosperity + ~12–16 Siege), kill vs capture reward split, timer cadences. |
| **Match Pacing & Team Sizes** | Full equal-team support `1v1`..`6v6` across all lane counts & maps; L22 cap preserved; role economy goals; fair FoW-only AI (`LegacyV04` preserved alongside upgraded `v0.6.0` AI). | `35–45m` Standard match duration target, `6–9m..38–45m` item milestones, role gold/XP multipliers, AI utility/CMA-ES weights & learned tactical policy tables. |

---

## 3. Persistent Stage 0–6 Milestone Checklist (`Sections 40–46`)

| Stage | Scope | Status | Verification & Notes |
|---|---|---|---|
| **Stage 0** | Deep codebase/AI/mechanics/terrain/UI/hardware audit, persistent `v0.6.0` milestone ledger | **Complete (`5f67305`)** | Zero runtime edits; hardware/root-cause audit complete (`32` CPUs, `.NET 9.0.308`); committed locally. |
| **Stage 1** | Thread-safe decoupling, `.NET 9` multi-core CLI runner (`MobaSimCli`), hot-path speedups, `LaneAnomalyDetector` (`18` kinds + replay slice), `17` `LaneMechanicalBenchmarks`, Unity Suite #20, `v0.5.0` baselines | **Complete** | `RunAllChecks` `20/20` (`EXIT_CODE=0`, Unity Mono `~3x` faster `0.523`/`0.558 ms/tick`); `.NET 9` `12`-thread `19.7 matches/min` (`0.042 ms/tick`, `139.3 MB` Peak RAM); `1,700`-encounter `V050` (`63.04`) vs `LegacyV04` (`54.93`) & `24`-match QA (`1,039` anomalies) recorded below. |
| **Stage 2** | Bot root-cause fixes, fair FoW shared camp memory, strategic planner, 1–3s tactical lookahead, 6 upgraded hero modules, CMA-ES/Evolutionary + Self-Play + Learned Policy evaluation | **Pending** | Evaluated via `MobaSimCli` across 17 mechanical scenarios, QA anomaly batch (`0` critical unexplained idle/bugs), and decisive wins vs `LegacyV04` & `v0.5.0`. |
| **Stage 3** | Recall interruption fixes, Bomb Planter `[W]` dynamic return, merge 4 Safe Jungle cliff pairs (`56→52`), Epic Monster Kill-vs-Blessing rework (~24–32 blessings), `1v1..6v6` decoupling, full Lobby/HUD/dynamic-scaling UI overhaul | **Pending** | Verified across unit suites, headless simulation invariants, and multi-resolution headless/GPU screenshots (`1024×600` to `2560×1440` & ultrawide). |
| **Stage 4** | Revised Standard pacing (`35–45m`), role economy & camp/wave/tower tuning, full 6-hero & item rebalance (automated parameter search) | **Pending** | Tested across multi-seed role-swapped 6v6 & alternate team-size batches. |
| **Stage 5** | Large-scale held-out `.NET 9` simulation validation (`1,000+` matches across presets, team sizes, matchups) & autonomous anomaly sweep | **Pending** | Target near-zero anomalies, balanced side/hero win rates, `35–45m` pacing stability, zero `QuickTesting` regressions. |
| **Stage 6** | Final Windows build, visual/UI multi-res check, TCP loopback smoke, local release ZIP/manifest (`NO remote push/publish`), Section 47 30-item report | **Pending** | Held locally for Luís's playtest and approval. |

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
