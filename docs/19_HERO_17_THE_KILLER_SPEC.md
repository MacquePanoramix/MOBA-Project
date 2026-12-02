# Hero 17: **The Killer** *(Temporary Working Name)* — Complete Conceptual Specification

*Status: Planned Hero 17 for future implementation — **do not implement yet.** Immediate development priority remains playtesting, polishing, and rebalancing `v0.5.0` before introducing additional heroes. All mechanics, controls, visibility/revelation rules, corpse/hook resolution rules, and attribute scaling curve families below are designer-approved intent from Luís. **All numerical values, timings, ranges, cooldowns, probabilities, and unspecified edge cases are Experimental / Provisional** and must undergo extensive comparative balance testing against the complete Standard hero, item, structure, minion, and jungle ecosystem. Zero changes to existing implemented heroes, active runtime systems, or `v0.5.0` balance.*

---

## 1. Core Design Philosophy, Identity & Resources

- Inspired by the survival-horror killer fantasy (Dead by Daylight–style pursuit, directional tension, territorial trapping, carrying fallen enemies, and permanent progression through hookings), implemented with an **original audio and visual identity** (never copying licensed Dead by Daylight characters or assets).
- **Perspective & Archetype:** First-person, **WASD-controlled** melee hero interacting naturally with all shared MOBA systems (attributes, items, ability leveling, gold/XP, Armor/MR/shields, crowd control, terrain, fog of war, objectives, and structures).
- **Attribute Philosophy Preserved:**
  - Zero automatic universal stat bonuses from `STR`, `AGI`, or `INT`.
  - Linear scaling and bounded diminishing scaling remain mechanically distinct.
  - Ability ranks improve meaningful mechanical aspects rather than merely reducing cooldowns.
  - Role-agnostic: do **not** artificially restrict him to a single lane or jungle role.
- **Resource Model:** **Resourceless** (no Mana). Limitations derive from cooldowns, preparation/windup animations, positioning, directional commitment, and establishing hook infrastructure.
- **Basic Attack Profile:** Relatively slow natural Attack Speed with heavy, threatening individual strikes; exact base stats must be determined through comparative Standard testing while preserving existing heroes and `QuickTesting_WoodlandLane`.

---

## 2. Controls *(First-Person FPS Movement + Twin-Stick Shooter Roguelike Bindings)*

Reuses Hero 16 (`FPS`) first-person movement and camera systems paired with Hero 15 (`Twin-Stick Shooter Roguelike`) ability bindings and established FPS movement rules (no sprinting; no arbitrary new vertical traversal). UI and ability descriptions must explicitly distinguish **conceptual `Q/W/E/R` ability slots** from their **actual input bindings**:

| Default Input | Action / Conceptual Slot | Carrying Victim Override |
| --- | --- | --- |
| `WASD` | First-person directional movement *(no sprint)* | Legal movement *(w/ carrying MS penalty)* |
| `Mouse` | First-person look and aim | Normal look and aim |
| `Space` | Fixed-height jump *(FPS rules)* | Legal movement |
| `Ctrl` | Crouch *(FPS rules)* | Legal movement |
| `Left click` | **Basic Attack — Machete** | **Disabled** *(ordinary offensive actions locked)* |
| `Right click` | **Conceptual `Q` — Hatchet Throw** | **Contextually attach victim to nearby available hook** |
| `Shift` | **Conceptual `W` — Bear Trap** | **Disabled** |
| `Q` | **Conceptual `E` — Relentless Charge** | **Disabled** |
| `E` | **Conceptual `R` — The Hook** *(construct / pick up)* | **Voluntarily drop victim** *(no R cooldown required)* |

---

## 3. Passive — **The Endless Hunt** *(Four Independent Components)*

### 3.1 Directional Visibility *(Top-Down Observers)*
- Changes how **enemy top-down characters** perceive The Killer without altering ordinary vision for any other unit.
- Against The Killer specifically, a top-down enemy hero sees him only when **both** hold:
  1. Normal personal vision requirements (vision range and terrain/tree/smoke occlusion).
  2. The Killer is inside that observing character's **physical forward-facing field of view** *(NOT the top-down player camera orientation)*.
- **Angle & Scope:** Fixed directional angle (*experimental initial investigation: ~`120–150°`*). Strictly **personal** — never automatically shared with teammates (if Hero A faces The Killer and sees him while Hero B faces away, only Hero A sees him).
- **Exclusions:** Enemy **first-person heroes** (`FPS`, mirrored Killers) retain their normal FPS vision without the extra top-down directional restriction; friendly heroes use ordinary allied visibility.

### 3.2 Non-Hero Directional Vision
- Non-hero enemy units — **lane minions**, **jungle monsters**, **summons**, and **defensive structures** — are also subject to directional visibility and must face The Killer to detect him through their personal vision.
- Their personal detection does **not** automatically reveal him to teammates or allies.
- Stationary structures must receive explicit, testable initial facing, turning behavior, and aggro interaction rules rather than keeping omnidirectional Killer detection.

### 3.3 Invisibility Detection *(Team Vision Sharing Enabler)*
- Conventional invisibility detection (e.g., Sentry Wards / true sight) does **NOT** independently reveal The Killer.
- Instead, invisibility detection enables **shared team vision**: when The Killer is inside valid invisibility-detection coverage **and** at least one eligible allied unit legitimately sees him via directional visibility, his position becomes shared with that observing team.
- Detection coverage alone is insufficient if zero eligible allied units face him; ordinary Observer Wards do not bypass the directional restriction. Preserve existing detection range and ordinary visibility rules.

### 3.4 Melee Revelation
- Dealing melee damage to an enemy hero via **Machete** basic attacks or **`E` (Relentless Charge)** temporarily reveals The Killer **personally to that specific victim** (*experimental duration: `2.0s`*, refreshing on qualifying melee hits) so the victim can retaliate even if facing away.
- **`Q` Hatchets** and **`W` Bear Traps** do **not** trigger melee revelation.
- This temporary personal reveal does **not** satisfy the directional-observation prerequisite for invisibility-detection team vision sharing.

### 3.5 Visibility Implementation & Audit Requirements
- Audit visibility independently across: world rendering, minimap markers, health bars, target selection, attack orders, bot perception, spectator perspectives (`Omniscient` vs `Blue`/`Red` FoW), and multiplayer network replication.
- Never leak hidden Killer coordinates to ordinary client UI or gameplay decision systems.
- Players must be able to legitimately turn their hero/unit toward suspected direction to discover him.
- Untargeted AoEs/skillshots still hit an unseen Killer normally; document any unresolved targeting edge cases rather than silently making him untargetable or invulnerable.

### 3.6 Aura Reading
- Permanently senses nearby enemy heroes through walls and fog of war, rendering silhouettes in The Killer's first-person view.
- Detects in `360°` around him *(requires turning the first-person camera toward a silhouette to look at it)*; reveals **position and movement only** (never hidden HP, items, or combat info).
- Strictly personal (never auto-shared with teammates); zero cost, zero cooldown, infinite passive uptime; **zero hook-stack scaling**.
- **Scaling:** Detection radius = **Base + Bounded diminishing `Intelligence`**.

### 3.7 Pursuit Damage Reduction
- Active whenever **at least one living enemy hero** is within a **fixed activation range** and **fixed forward-facing cone** (*experimental cone investigation: ~`90°`*; minions, monsters, summons, structures, and dead heroes do **not** qualify).
- While active, applies damage reduction against incoming damage from **all directions and all sources** per standard damage resolution (Killer need not face the specific attacker).
- **Carrying override:** Remains **continuously active** while carrying a victim regardless of facing direction or nearby enemy heroes; normal activation conditions resume upon dropping/attaching.
- **Scaling & Synergy:**
  - Damage reduction = **Base + Bounded diminishing `Hook Stacks`** (*experimental curve: `15% + 30% × H / (H + 20)`*, where `H` = permanent hook stacks).
  - Range & cone angle are fixed. Test interaction with HP, Armor, MR, and other mitigation effects to prevent accidental near-immunity.

### 3.8 Permanent Hook Progression
- Grants **`+1` permanent hook stack (`H`)** upon each successful hooking resolution.
- **Rules:** Uncapped; persists through death; never lost if placed hooks are destroyed; awarded atomically only after hooking succeeds.
- **Benefits:** Increases **Machete**, **`Q`**, **`W`**, and **`E`** physical damage via **Uncapped Linear** scaling, and increases **Pursuit Damage Reduction** via **Bounded diminishing** scaling.
- **Exclusions:** **`R`** receives **zero** direct hook-stack scaling; never scale hook durability, death-timer rescue penalties, skill-check difficulty, aura range, or CC durations with permanent stacks.

---

## 4. Basic Attack — **Machete** *(`Left click`)*

- **Action:** Slow, weighty first-person directional melee swing aimed via crosshair/camera rather than click-to-target, with readable preparation and recovery animations.
- **Single-Target:** Strikes **only the first eligible enemy** hit inside its swing volume (**not** a cleave); hits structures where permitted; triggers standard basic-attack & on-hit item interactions. Damage type: **Physical**.
- **Scaling:**
  - Damage = **AD + Linear `Hook Stacks`** *(experimental: `+5` physical dmg/stack)*.
  - Swing frequency = **Existing Global Attack Speed** (`EffectiveAS = sqrt(1 + k × BonusAS)`).
  - Reach = **Fixed**.
  - Swing width = **Bounded diminishing `Strength`**.

---

## 5. `Q` — **Hatchet Throw** *(`Right click`)*

- **Action:** Hold `RMB` to wind up/prepare a hatchet (can move at reduced MS; full charge can be held until released), release to hurl toward the first-person crosshair.
- **Effect:** Deals **Physical** damage and **Slows** the first eligible enemy unit struck; collides reliably with terrain. Charging increases projectile speed up to a fixed cap (charging does **not** increase damage or slow %).
- **Rank Progression:** Increases base damage and base slow %, reduces cooldown; attribute coefficients and hook-stack damage remain rank-independent. Test slow % × slow duration to avoid excessive pursuit lockdown.
- **Scaling:**
  - Physical damage: **Rank base + Linear `AD` + Linear `Hook Stacks`** *(experimental: `+4`/stack)*.
  - Slow strength: **Rank base + Bounded diminishing `Strength`**.
  - Slow duration: **Linear `Strength`**.
  - Projectile speed: **Bounded diminishing `Agility`** combined with charge progress.
  - Preparation speed: **Bounded diminishing `Agility`**.
  - Maximum projectile range: **Fixed**.
  - Cooldown: **Ability rank & Ability Haste**.

---

## 6. `W` — **Bear Trap** *(`Shift`)*

- **Action:** Places a visible (never inherently invisible) mechanical ground trap after a placement animation. No max trap count cap (naturally limited by lifetime, placement speed, and cooldown).
- **Effect:** An eligible enemy stepping onto a trap takes secondary **Physical** damage and becomes **Rooted** (root is the primary purpose), triggering a **fixed-difficulty timing skill check** (reusing Bomb Planter's timing-check infrastructure):
  - **Pass check:** Early escape (*experimental unscaled ref: ~`1.0s` rooted*).
  - **Fail check:** Full root duration (*experimental unscaled ref: ~`3.0s` rooted*), subject to ordinary CC/tenacity rules.
- **Rank Progression:** Increases base damage and base root duration; reduces cooldown. Edge cases (trap eligibility, overlapping traps, repeated rooting, activation consumption, placement rules, CC interactions) to be explicitly tested and documented as provisional where unspecified.
- **Scaling:**
  - Physical damage: **Rank base + Linear `AD` + Linear `Hook Stacks`** *(experimental: `+2`/stack)*.
  - Root duration: **Rank base + Bounded diminishing `Strength`**.
  - Trap lifetime: **Linear `Intelligence`**.
  - Placement speed: **Bounded diminishing `Agility`**.
  - Trap size & skill-check difficulty: **Fixed**.
  - Cooldown: **Ability rank & Ability Haste**.

---

## 7. `E` — **Relentless Charge** *(`Q`)*

- **Action:** Substantial **stationary fixed-duration windup** allowing free first-person look/aiming and remaining **interruptible** (**not** unstoppable — hard CC interrupts it). Launches forward in a **locked straight line** until striking the first eligible enemy unit (**devastating Physical hit** + ends charge), colliding with impassable terrain (ends charge), or reaching maximum range (short miss recovery).
- **Counterplay & Synergy:** Telegraphed windup cannot be removed by stacking attributes; rewards pairing with `Q` slow or `W` root.
- **Scaling:**
  - Physical damage: **Rank base + Linear `AD` + Linear `Hook Stacks`** *(experimental: `+10`/stack)*.
  - Charge speed: **Bounded diminishing `Agility`**.
  - Maximum charge distance, windup duration, collision width: **Fixed**.
  - Cooldown: **Ability rank & Ability Haste**.

---

## 8. `R` — **The Hook** *(`E`, Unlocks at Level 6)*

Ultimate manages four phases — **Constructing Hooks**, **Collecting/Carrying Fallen Enemies**, **Attaching Victims**, and **Resolving Hookings/Rescues**. **Hook construction and corpse pickup share one cooldown**; `R` gains zero direct scaling from permanent hook stacks.

### 8.1 Hook Construction
- Builds a permanent (until destroyed), single-occupant, non-blocking destructible hook at a valid nearby position (unlimited active hooks).
- **Scaling:** Hook Health = **Linear `Strength`**; Construction speed = **Bounded diminishing `Agility`**; Placement range = **Fixed**; Armor & MR = **Fixed independent structure stats**; Cooldown = **Rank & Ability Haste**.

### 8.2 Placement Rules & Hook Properties
- **Allowed:** Lanes, allied/enemy jungles, river, bushes, objective areas, allied/enemy bases.
- **Forbidden:** Inside fountains, walls, or trees, overlapping other structures, or invalid terrain; prevent nav exploits & invalid overlaps.
- **Properties:** Small visual/target footprint (does **not** obstruct movement), provides **no vision**, does **not** attack, follows ordinary fog-of-war rules, can be destroyed by **enemy heroes**, ignored by ordinary minions/jungle monsters, and **persists through The Killer's death**.

### 8.3 Eligible Fallen Enemies
- Any enemy hero takedown involving The Killer (**kill OR assist**) leaves an eligible corpse at the death spot **provided `R` is unlocked AND ≥`1` existing hook exists at takedown time**.
- Bodies remain pickable while `R` is on cooldown and vanish when the owner's respawn finishes; integrate cleanly with Chibi Necromancer corpse logic without duplicating bodies or rewards.

### 8.4 Collecting & Carrying a Victim
- Press `E` (`R` binding) near an eligible body when shared `R` CD is ready to pick up (**Bounded diminishing `Agility`** animation speed).
- **During carry:** Legal movement applies a carry MS penalty reduced (never unbounded) by **Bounded diminishing `Strength`**; basics & offensive casts disabled; **Pursuit DR continuously active**; hero takes damage normally; respawn timer keeps ticking (`0` ends carry and respawns victim).
- **Drops:** Hard CC, Killer's death, or pressing `E` again voluntarily (**requires zero CD**) drops the body on the ground, preserving both the corpse and its **cumulative carrying escape progress** for future pickup before respawn.

### 8.5 Carrying Escape Checks
- While carried, the dead victim receives periodic **fixed-difficulty/frequency** timing checks.
- Passing rolls an escape chance increasing with cumulative seconds carried *(experimental: `min(100%, 10% + 4%/s carried)`)* — never reset by dropping/re-picking; failing never escapes. Passing destroys the corpse (victim waits out remaining normal death timer).

### 8.6 Attaching & Rescue Window
- While carrying near an unoccupied, non-exhausted hook, **contextual `Right click`** attaches the victim, restores Killer controls, adds a **fixed initial death-timer extension equal to the max rescue window** *(experimental: `15s`)*, and begins the rescue phase (Killer may leave).
- **During Rescue Window** *(experimental: `15s` window, `~3s` check interval, `~5` forgiving checks)*: failing any check **immediately** resolves hooking success; passing prevents premature resolution without freeing victim; expiring the window succeeds automatically; **allied heroes destroying the occupied hook rescue the victim** (corpse removed, initial extension kept, zero extra penalty/gold/hook stack).

### 8.7 Successful Hooking, Exhaustion & Rank Table
- Upon success (**atomic**, max `1` per death, `0` XP, victim loses `0` gold): applies additional death-timer extension, awards bonus gold, awards **`+1` permanent hook stack**, removes corpse, and **exhausts that hook** *(experimental: `90s`, independent of shared `R` CD, remains hero-destructible)*.

| R Rank | Shared R Cooldown *(w/ AH)* | Initial Death Extension *(Fixed)* | Rescue Window | Success Extra Extension | Success Gold | Hook Stack |
| :---: | :---: | :---: | :---: | :---: | :---: | :---: |
| **1** | `90s` *(Exp.)* | `15s` *(Exp.)* | `15s` *(Exp.)* | `+5s` *(Exp.)* | `+50g` *(Exp.)* | `+1` |
| **2** | `75s` *(Exp.)* | `15s` *(Exp.)* | `15s` *(Exp.)* | `+10s` *(Exp.)* | `+75g` *(Exp.)* | `+1` |
| **3** | `60s` *(Exp.)* | `15s` *(Exp.)* | `15s` *(Exp.)* | `+15s` *(Exp.)* | `+100g` *(Exp.)* | `+1` |
| **4** | `45s` *(Exp.)* | `15s` *(Exp.)* | `15s` *(Exp.)* | `+20s` *(Exp.)* | `+125g` *(Exp.)* | `+1` |

- Voluntary dropping, attaching, resolution, escape, interruption, or hook destruction never refund or add extra shared `R` cooldown.

### 8.8 Corpse Resolution Summary
| Event | Corpse & Outcome |
| --- | --- |
| Voluntary drop / Hard CC / Killer death | Body remains on ground w/ preserved escape progress |
| Carrying escape check succeeds / Victim respawns | Body disappears; victim waits normal respawn (or spawns immediately if at `0s`) |
| Allies destroy occupied hook | Body disappears; initial death extension kept; no extra penalty/gold/stack |
| Rescue check fails or window expires | Body disappears; additional extension + bonus gold + `+1` stack + hook exhaustion |

---

## 9. Scaling Summary & Experimental Reference Tables

### 9.1 Experimental Hook-Stack Reference *(Illustrative Only)*
| Mechanic | Per-Stack (`H`) Scaling *(Experimental)* | Curve Type |
| --- | --- | --- |
| **Machete (`LMB`)** | `+5` physical damage / stack | Uncapped Linear |
| **Hatchet Throw (`Q` / `RMB`)** | `+4` physical damage / stack | Uncapped Linear |
| **Bear Trap (`W` / `Shift`)** | `+2` physical damage / stack | Uncapped Linear |
| **Relentless Charge (`E` / `Q`)** | `+10` physical damage / stack | Uncapped Linear |
| **Pursuit Damage Reduction** | `15% + 30% × H / (H + 20)` | Bounded Diminishing |

### 9.2 Complete Attribute Scaling Matrix *(Approved Relationships Only)*
| Attribute / Stat | What It Scales | Curve Family |
| --- | --- | --- |
| **`AD` / Attack Speed** | Physical dmg (`Machete`, `Q`, `W`, `E`); `Machete` swing frequency | **Linear** (`AD`); **Global `EffAS` `sqrt`** (`AS`) |
| **`STR`** | `Machete` swing width; `Q` slow %; `W` root dur; Carrying MS mitigation; `Q` slow dur; `R` Hook HP | **Bounded diminishing** (width, `Q` slow %, `W` root, carry MS); **Linear** (`Q` slow dur, Hook HP) |
| **`AGI`** | `Q` prep & projectile speed; `W` place speed; `E` charge speed; `R` hook build & body pickup speed | **Bounded diminishing** |
| **`INT`** | Endless Hunt Aura radius; `W` Trap lifetime | **Bounded diminishing** (Aura radius); **Linear** (`W` trap lifetime) |
| **`Ability Haste`** | Ability cooldowns (`Q`, `W`, `E`, shared `R`) | **Inverse** (`Base × 100 / (100 + AH)`) |

---

## 10. Audio, Visual, UI, Bot AI & Verification Requirements *(Future Milestone)*

- **Spatial Audio & Visuals:** Distinct heavy footsteps and `Q`/`W`/`E`/`R` preparation/action sounds audible within nearby range **even outside directional vision**, with **NO permanent artificial terror-radius soundtrack/warning**. Readable 1st-person and 3rd-person animations across all states.
- **UI & Feedback:** HUD displays hook stacks (`H`), Pursuit DR state, hatchet charge bar, active trap & hook map states (empty / occupied / exhausted timer), eligible corpses, carry progress, victim rescue timer & death penalty deltas, ally rescue prompts, and personal-visibility-compliant indicators reusing existing skill-check gauges.
- **Bot Intelligence:** Full `V050` zero-cheat AI integration understanding first-person aiming, directional FOV & aura silhouettes, Pursuit DR, trap/hook placement vs combat utility, carry route/drop safety, plus enemy bot counterplay (turning toward audio cues, true-sight team sharing, dodging windups/traps, interrupt/rescue decisions, timing checks).
- **Planned Balance & Technical Validation:** Evaluate across `STR` brute, `AGI` pursuer, `INT` hunter, `AD` dealer, durable carrier, and hybrid/6-duplicate builds; test mirrored multiple Killers, per-actor trap/hook/corpse/stack ownership, atomic rescue-vs-timer race prevention, directional structure/minion vision, networking, and Spectator FoW before promoting any experimental numbers.

---

## 11. Open Experimental & Implementation Questions *(Pending Future Milestone)*

- Exact base stats, slow-attack windup/recover timings, and `Machete`/`Q`/`W`/`E` coefficients vs `v0.5.0+` Standard ecosystem.
- Exact directional FOV cone angle (`120–150°` experimental), Pursuit DR cone (`~90°` experimental) & `15% + 30%×H/(H+20)` curve, and Melee Revelation duration (`2.0s` experimental).
- Stationary tower & minion turning/initial-facing/aggro handoff rules vs directional Killer visibility.
- `Q` preparation MS penalty, max charge time, and slow % × slow duration chase caps.
- `W` trap overlapping/chain-root suppression, friendly-trap visual clarity, and exact timing-check sweet spot (`1s` pass vs `3s` fail).
- Carrying escape formula (`min(100%, 10%+4%/s)`), hook rescue window (`15s` / `5` × `3s` checks), hook armor/MR/HP, and exhaustion (`90s`) vs late-game respawn timers (`R4 +20s` + `15s`).
- Interaction details for untargetable/unseen Killer target orders & Chibi Necromancer shared corpse ownership.
