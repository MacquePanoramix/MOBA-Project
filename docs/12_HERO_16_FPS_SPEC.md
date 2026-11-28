# Hero 16: **FPS** *(Provisional Name)* — Complete Conceptual Specification

*Status: Planned Hero 16 for future implementation — **do not implement yet.** Conceptual mechanics, loadout structure, resource model, friendly-fire/on-hit policies, and qualitative scaling relationships below reflect designer-approved intent from Luís. **All numerical parameters and marked implementation questions remain provisional/undecided.** Zero changes to existing implemented heroes (`v0.3.1`), active runtime systems, or current balance.*

---

## 1. Core Design Philosophy

- **FPS** introduces traditional first-person shooter gameplay directly into the shared MOBA battlefield, replacing the conventional top-down hero perspective with a genuine first-person camera and shooter mechanics.
- The hero must still interact naturally with every shared MOBA system:
  - **Attributes** (Strength, Agility, Intelligence — keeping **zero** inherent universal bonuses).
  - **Items** (the full shared catalogue and passives).
  - **Ability progression** (conventional skill rank-ups).
  - **Gold and experience.**
  - **Damage mitigation** (Armor, Magic Resist, Shields, etc.).
  - **Crowd control.**
  - **Terrain** (walls, trees, obstacles).
  - **Fog of war.**
  - **Objectives** (towers, lane structures, etc.).
  - **Team combat.**
- Preserves the game's core identity of deliberate movement, meaningful positioning, diverse item builds, and mechanically distinct heroes.
- Supports multiple build and tactical identities depending on pre-match loadout and itemization: **mobile gunslinger**, **precision marksman**, **heavy weapons specialist**, **tactical specialist**, **demolition expert**, and **close-range fighter**.

---

## 2. Pre-Match Loadout Selection (`64` Combinations)

After selecting **FPS** during hero select and before the match begins, the player permanently selects:

1. **Ability 2 — Tactical Equipment:** `1` of `4` options (`Explosive Grenade`, `Smoke Grenade`, `C4`, `Flashbang`).
2. **Ability 3 — Primary Weapon:** `1` of `4` options (`Assault Rifle`, `Shotgun`, `Submachine Gun`, `Marksman Rifle`).
3. **Ability 4 — Heavy Arsenal (Ultimate):** `1` of `4` options (`Sniper Rifle`, `Bazooka`, `Heavy Machine Gun`, `Flamethrower`).

- **Total loadout space:** `4 × 4 × 4 = 64` possible combinations.
- **Permanent commitment:** Chosen pre-match loadout locks for the entire match and **cannot be changed** at the fountain or anywhere else once the match begins.
- **Public scoreboard transparency:** Both **allies and enemies** must be able to inspect FPS's selected loadout on the scoreboard once the match begins.
- **Underlying kit always included:** The **Default Handgun** and **Knife** are always part of the hero's base kit and require no loadout selection.

---

## 3. Controls *(Defaults — Customizable via Keybindings)*

| Default Input | Function |
| --- | --- |
| `WASD` | Movement |
| `Mouse` | First-person camera and aiming |
| `Left-click` | Fire weapon or use selected tactical equipment |
| `Right-click` | **Knife** while holding default handgun; **Aim Down Sights (ADS)** while holding a specialized firearm |
| `1` | Return to default handgun |
| `2` | Tactical equipment |
| `3` | Primary weapon |
| `4` | Heavy weapon / ultimate |
| `R` | Reload default handgun |
| `Spacebar` | Jump |
| `Ctrl` | Crouch |

### Input Behavior Rules
- **Hold-to-fire:** Holding `Left-click` repeatedly fires an equipped firearm at its permitted firing frequency, including semiautomatic-style firearms. Players must **not** have to click rapidly to benefit from Attack Speed investments.
- **Voluntary unequip toggle:** Pressing the hotkey of an already equipped temporary weapon unequips it and returns the player to the handgun (e.g., pressing `3` equips the Primary Weapon; pressing `3` again unequips it back to the handgun). Pressing `1` also returns to the handgun.
- **C4 detonation override:** Placed C4 overrides the normal hotkey behavior on `2` — pressing `2` while a charge is placed remotely detonates it (see [Ability 2 Option C — C4](#option-c--c4)).
- **Handgun-exclusive Knife:** The Knife is only accessible while holding the default handgun.

---

## 4. First-Person Camera & Movement

### Camera
- Mouse aiming responds immediately (**zero** conventional MOBA turning-speed restriction on camera rotation).
- Mouse sensitivity is customizable.
- Retains the shared MOBA **movement acceleration and deceleration** systems.

### Directional Movement
- **Forward movement:** Normal Movement Speed.
- **Sideways (strafe) movement:** Normal Movement Speed.
- **Backward movement:** **Fixed** Movement Speed penalty (does **not** scale with attributes).
- **Diagonal movement normalization *(suggested technical safeguard)*:** Combined directional inputs (`W+A`, `W+D`, etc.) should be normalized so diagonal strafing does not grant unintended speed advantages; treated as a technical safeguard rather than an independently balanced mechanic.

### Jumping
- Primarily a first-person movement and presentation mechanic with a **fixed jump height independent of attributes**.
- Can traverse appropriately small terrain obstacles, but **cannot jump over trees or large walls**.
- Shooting while airborne incurs a **substantial accuracy penalty**.
- Conventional MOBA basic attacks and ground-based abilities continue interacting with FPS normally; **jumping must not become a general-purpose method of evading conventional MOBA abilities**.
- FPS-specific projectiles and physical hitboxes respect vertical position.

### Crouching
- Reduces Movement Speed.
- Improves weapon accuracy.
- Lowers the first-person camera and lowers the relevant FPS-specific physical hitbox, allowing cover behind suitable smaller obstacles.
- Does **not** alter the hero's conventional MOBA targeting or ability interactions.

### Sprinting
- **None.** FPS relies strictly on the shared Movement Speed stat.

### Future Multi-Hero Compatibility
- Jumping, crouching, and vertical hitbox interactions should be designed so future additional first-person heroes share clean physical interactions with FPS, **without** forcing conventional top-down MOBA heroes to adopt FPS collision and aiming rules.

---

## 5. Resource System

- **FPS is manaless** (`HeroResourceKind.None` conceptually — **Mana** and **Resource Cost Reduction** provide **zero** direct resource-management benefit).
- Do **not** introduce a secondary bar/resource such as Energy.
- Natural combat resources governing FPS are:
  1. Handgun ammunition.
  2. Temporary weapon ammunition.
  3. Flamethrower fuel.
  4. Temporary weapon availability durations.
  5. Reloading and equipping actions.
  6. Individual ability cooldowns.

---

## 6. General Weapon System

### Magazine & Fuel Capacity
- Every firearm has a **fixed magazine capacity** that never scales with attributes, item stats, or ability rank.
- The Flamethrower's fuel capacity is likewise **fixed** and never scales with stats, Attack Speed, or rank.

### Default Handgun
- Always available whenever no temporary weapon is equipped.
- Properties: limited magazine capacity, **unlimited reserve ammunition**, manual reloading (`R`), weapon-specific firing frequency, recoil, movement accuracy penalties, distance damage falloff, and guaranteed critical damage on headshots.
- Part of the **Passive** rather than an independently leveled active ability; scales naturally with **Attack Damage** growth and itemization.

### Handgun Ammo Preservation
- Switching to a temporary weapon **preserves** the handgun's remaining ammunition; switching back to the handgun does **not** replenish it.

### Reloading
- **Handgun only** (temporary weapons cannot be reloaded).
- Reload duration reduces with **Agility** via **Bounded diminishing returns** (never reduced by Ability Haste).
- **Safe actions (do NOT interrupt):** moving, jumping, crouching.
- **Interrupting actions:** using the Knife, switching weapons, or crowd control that prevents actions.
- Ammunition refills **only upon completion**; interrupted reloads must **restart from the beginning**.

### Temporary Firearms (Ability 3 & Ability 4)
- Each has a fixed magazine/fuel capacity, fixed availability duration, individual ability cooldown, and weapon-specific equipping duration. Cannot be reloaded.
- Enters cooldown when any of the following occur:
  1. Magazine ammunition or Flamethrower fuel reaches zero.
  2. Availability duration expires.
  3. Player voluntarily unequips the weapon.
  4. Player switches to another weapon.
  5. Hero dies while the weapon is active.
- **Unused remaining ammunition is forfeited** when entering cooldown.
- Ending an active temporary weapon returns the hero to the handgun (unless directly switching to another selected weapon).

### Equipping & Transition Rules
- Switching weapons plays a weapon-specific equipping animation (heavier weapons may have longer base equipping durations).
- **Agility** reduces equipping duration via **Bounded diminishing returns** (Ability Haste has no effect).
- Firing is unavailable during the equip transition.
- A temporary weapon's availability timer begins **only once it is fully equipped** — **never** deduct equipping duration from availability duration.

### Availability Timers & Crowd Control
- Once equipped, temporary weapon availability timers **keep counting down during crowd control**. CC does not directly drain ammo, though sustained CC can waste part or all of the availability window.

---

## 7. Shared Firearm Combat Mechanics

- **Damage:** Linear scaling with **Attack Damage** (weapon-specific base values and AD coefficients are provisional).
- **Firing Frequency:** Uses the shared **Global Attack Speed curve** (`EffectiveAttackSpeed = sqrt(1 + k × BonusAttackSpeed)` — *Unbounded diminishing returns → Inverse duration*; no unrelated AS formula). Single-shot weapons (such as the Sniper Rifle) do not need an additional firing-frequency effect.
- **Headshots & Critical Strikes:**
  - Body shots deal normal weapon damage; headshots deal guaranteed critical damage using **fixed, weapon-specific multipliers**.
  - **Zero random critical strikes:** conventional firearm attacks never randomly critically strike; critical damage comes strictly from actual aim/hit location.
  - Appropriate head/body hitbox definitions for non-humanoid MOBA heroes remain an implementation task.
- **Movement Accuracy:** Weapons are generally most accurate while stationary (precise weapons strongly reward standing still; mobile weapons like the SMG retain relatively good moving accuracy).
  - **Agility** reduces movement accuracy penalties via **Bounded diminishing returns**, **never completely removing** the penalty.
  - Stationary accuracy does **not** scale with Agility.
  - Shooting while airborne adds a substantial accuracy penalty.
- **Recoil:** Repeated fire builds weapon-specific recoil; **Strength** reduces recoil via **Bounded diminishing returns** without ever eliminating it completely.
- **Aiming Down Sights (ADS):**
  - Hold `Right-click` while holding a specialized firearm to narrow field of view, improve accuracy, reduce Movement Speed, and show weapon-specific sights/animation.
  - Zoom, accuracy gain, and ADS movement penalty are weapon-specific; the ADS movement penalty is **fixed and independent of attributes** (distinct from the Heavy Machine Gun's Strength-scaled equipped Movement Speed penalty).
  - On the default handgun, `Right-click` instead activates the **Knife**.
- **Distance Damage Falloff:** Weapon-specific and **independent of attributes**. The **Sniper Rifle** is the explicit exception with **zero damage falloff over distance**.
- **Projectile & Terrain Obstruction:**
  - **Ordinary bullets:** stop on the **first enemy unit** hit (enemy minions can shield enemy heroes), pass harmlessly through **allied units** (allowing cooperation with allied frontline heroes), and are blocked by physical terrain.
  - **Sniper bullets:** **pierce enemy units** (can strike multiple enemies in one shot), pass harmlessly through **allied units**, and remain blocked by physical terrain.
  - Hitscan vs. physical projectile simulation per weapon is deferred to implementation as long as these approved behaviors hold.

---

## 8. Ability Kit Details

### Passive — First-Person Combat

Establishes FPS's first-person perspective, default handgun (`Physical` damage), FPS directional movement/jump/crouch rules, ammunition management, headshot aim-crits (zero random crit), fixed handgun magazine capacity, and shared weapon handling.

| Stat / Attribute | Scaled Property | Approved Scaling Curve | Notes |
| --- | --- | --- | --- |
| Attack Damage | Handgun bullet damage | **Linear** | — |
| Attack Speed | Handgun firing frequency | **Existing Global AS Curve** (`sqrt`, Unbounded) | Works continuously while holding `LMB` |
| Agility | Handgun reload duration reduction | **Bounded diminishing returns** | Never reduces stationary accuracy or mag size |
| Agility | Movement accuracy penalty reduction | **Bounded diminishing returns** | Never completely removes penalty |
| Strength | Firearm recoil reduction | **Bounded diminishing returns** | Never completely eliminates recoil |

---

### Ability 1 — Knife (`Right-click` with Handgun)

Short-range, conventional FPS-style melee slash available **only while holding the default handgun**.

- **Mechanics:**
  - Deals **Physical** damage and **always critically strikes** when it connects (fixed critical multiplier).
  - Costs **zero Mana** and **zero ammo**; **fixed melee range**; low cooldown (does **not** scale with Ability Haste or independently with Agility).
  - Immediately **interrupts** an active handgun reload (restarting reload progress cleanly when next triggered).
  - Triggers applicable **basic attack and on-hit item effects**.
- **Handgun interaction:** Handgun and Knife share a brief **action lockout** (provisional duration) preventing simultaneous firing and stabbing, while preserving **independent attack cooldowns** so players can alternate between shooting and knifing without resetting the other's timer.
- **Rank progression:** Higher ranks increase Knife damage and reduce its base cooldown; critical multiplier and melee range remain fixed.

| Stat / Attribute | Scaled Property | Approved Scaling Curve | Explicit Exclusions |
| --- | --- | --- | --- |
| Attack Damage | Knife damage | **Linear** | Critical multiplier & range remain fixed |
| Attack Speed | Knife attack cooldown reduction | **Existing Global AS Curve** (`sqrt`, Unbounded) | Ability Haste & Agility do **not** reduce Knife CD |

---

### Ability 2 — Tactical Equipment (`2`)

Pre-match selection (`1` of `4`). Activating `2` equips the chosen device with `1` charge inside a limited availability window. Ordinarily enters cooldown when used, when availability expires, when switching away, or on death while held unused (**C4** follows persistent placement rules below).

#### Option A — Explosive Grenade
- Throwable **Physical** area explosive with **full friendly fire** (damages enemies, allies, and FPS self).
- Explosion damage decreases smoothly toward the outer radius; normal damage mitigation applies per victim.
- **Approved scaling:** **Attack Damage** → explosion damage (**Linear**); **Intelligence** → explosion radius (**Bounded diminishing returns**).

#### Option B — Smoke Grenade
- Deploys a temporary tactical vision-obstructing smoke cloud (non-damaging tactical utility).
- Obstructs vision for **everyone, including allies**: units inside cannot see outside, and units outside cannot see into or through the smoke.
- Interacts with both conventional MOBA team visibility and first-person vision; does **not** physically block projectiles or abilities.
- **Approved scaling:** **Intelligence** → smoke radius (**Bounded diminishing returns**); **Intelligence** → smoke duration (**Linear**).

#### Option C — C4
- Persistent remote explosive lifecycle:
  1. Press `2` to equip C4, place it on the ground, then return to the handgun.
  2. Press `2` again at any time (even after weapon switches) to **remotely detonate** it — overriding ordinary equip/unequip behavior while a charge is placed.
- **Persistence rules:** Only **`1`** placed C4 may exist at a time; persists indefinitely until detonated or discovered & destroyed by enemies. Cooldown begins on **detonation or destruction**, **not** on placement.
- **Death / Fountain rules:** Survives FPS's death and can be detonated after respawning, **cannot** be detonated while dead, and is unaffected by fountain ammo refills.
- **Explosion & scaling:** **Physical** damage, **full friendly fire & self-damage**, edge distance falloff. **Attack Damage** → damage (**Linear**); **Intelligence** → explosion radius (**Bounded diminishing returns**).
- *Provisional / undecided:* C4 health/durability, enemy detection/discoverability mechanics, and any placement/detonation range or cast restrictions.

#### Option D — Flashbang
- Throwable tactical device emitting a blinding flash blocked by physical obstacles.
- Characters facing the flash suffer the strongest blind; characters facing away suffer a considerably weaker effect.
- Affects **allies, enemies, and FPS self** (`Full tactical self/ally exposure`).
- For conventional MOBA heroes, blindness temporarily strips personal vision **and** prevents access to allied vision, while still allowing movement and ability casts (blindness is **not** a stun or silence).
- **Approved scaling:** **Intelligence** → flash radius (**Bounded diminishing returns**); **Intelligence** → blindness duration (**Bounded diminishing returns**).

---

### Ability 3 — Primary Weapon (`3`)

Pre-match selection (`1` of `4`). All four follow shared temporary firearm rules: `1` magazine per activation (no reload), fixed availability duration, weapon-specific ADS/recoil/headshot multiplier/move accuracy penalty/falloff, **Physical** damage, and applicable on-hit triggers.

#### Option A — Assault Rifle
- Versatile medium-range sustained firearm with balanced handling across standard combat distances and moderate falloff at extended range.

#### Option B — Shotgun
- High-burst close-range firearm firing **multiple pellets simultaneously**, with substantial distance damage falloff.
- **Per-pellet resolution:** Each pellet independently misses, deals normal body damage, or deals fixed-multiplier headshot critical damage.
- **Pellet spread rule:** Inherent pellet spread is **fixed and independent of attributes** (Agility reduces only the additional spread penalty from movement, never removing base pellet spread).
- **On-hit safeguard:** On-hit effects trigger at most **once per target per shot**, never once per pellet.

#### Option C — Submachine Gun
- Mobile rapid-fire weapon with high firing cadence, relatively strong accuracy while moving, high close-range sustained output, and significant falloff over distance.

#### Option D — Marksman Rifle
- Deliberate longer-range precision weapon rewarding stationary positioning and accurate aim, with stricter mobility accuracy penalties than the SMG and **without** the Sniper Rifle's extended fog-of-war scope vision.

---

### Ability 4 — Heavy Arsenal / Ultimate (`4`)

Pre-match selection (`1` of `4`).

#### Option A — Sniper Rifle
- Extreme-range, **single-shot (`1` bullet)** precision weapon with very high shot damage, high fixed headshot multiplier, **zero damage falloff over distance**, **enemy piercing**, terrain obstruction, and immediate cooldown entry upon firing.
- **Private Extended Scope Vision *(Explicit FoW Exception)*:**
  - While zoomed through the scope, FPS sees along unobstructed lines of sight far beyond ordinary team vision (potentially across the map), still obstructed by trees, buildings, and terrain.
  - **Strictly private:** Enemies seen exclusively via the scope are **not** revealed to teammates or added to allied minimaps. Unscoped first-person view follows normal team fog of war.
- **Scope Sway:** Aiming reticle sways gently even when standing still; **Strength** reduces sway via **Bounded diminishing returns** without ever completely removing it.
- **Approved scaling:** **Attack Damage** → shot damage (**Linear**); **Strength** → scope sway & recoil (**Bounded diminishing returns**); **Agility** → equip time & movement accuracy penalty (**Bounded diminishing returns**); **Attack Speed** needs no separate fire-rate effect (`1` shot only).

#### Option B — Bazooka
- **Single-shot (`1` visible travelling rocket)** explosive weapon dealing high **Physical** AoE damage with outer-edge falloff, **full friendly fire & self-damage**, giving opponents a visible projectile window to dodge, entering cooldown immediately on fire.
- **Approved scaling:** **Attack Damage** → explosion damage (**Linear**); **Intelligence** → explosion radius (**Bounded diminishing returns**).

#### Option C — Heavy Machine Gun
- Heavy sustained-fire weapon with a large fixed magazine, high sustained **Physical** damage, gradual spin-up toward maximum fire rate, noticeable equipped MS penalty, and weapon-specific recoil & ADS.

| Stat / Attribute | Scaled Property | Approved Scaling Curve | Explicit Constraint |
| --- | --- | --- | --- |
| Attack Damage | Bullet damage | **Linear** | — |
| Attack Speed | Maximum firing frequency | **Existing Global AS Curve** (`sqrt`, Unbounded) | Works alongside spin-up |
| Strength | Recoil reduction | **Bounded diminishing returns** | Never zero |
| Strength | Equipped Movement Speed penalty reduction | **Bounded diminishing returns** | Never completely removed; distinct from fixed ADS MS penalty |

#### Option D — Flamethrower
- Continuous close-range cone/area weapon: holding `Left-click` emits flames while draining a **fixed fuel pool continuously** (`No reload/refill during activation`).
- Deals **Magical** damage (both direct flame damage and brief lingering burns on targets leaving the flames), with **full friendly fire** on both direct flames and lingering burns.

| Stat / Attribute | Scaled Property | Approved Scaling Curve | Explicit Constraint |
| --- | --- | --- | --- |
| Attack Damage | Direct flame damage | **Linear** | — |
| Attack Speed | **Both** fuel consumption rate **and** direct damage tick frequency | **Existing Global AS Curve** (`sqrt`, Unbounded) | Accelerates drain proportionally — never grants extra/unlimited fuel |
| Intelligence | Flame area | **Bounded diminishing returns** | — |
| Intelligence | Lingering burn duration | **Bounded diminishing returns** | — |

- *Provisional / undecided:* Lingering burn damage formula, refresh rules, tick cadence, and whether/how FPS can enter or take self-damage from its own flame volume.

---

## 9. Complete Attribute, Stat & Progression Summary

### Attributes *(Zero Intrinsic Universal Bonuses)*
- **Strength (Physical weapon control & heavy gear handling):**
  - Firearm recoil reduction (*Bounded diminishing*).
  - Sniper scope sway reduction (*Bounded diminishing*).
  - Heavy Machine Gun equipped MS penalty reduction (*Bounded diminishing*, never complete; separate from fixed ADS MS penalty).
- **Agility (Dexterity & mobile gunplay):**
  - Handgun reload duration reduction (*Bounded diminishing*).
  - Weapon equipping duration reduction (*Bounded diminishing*).
  - Movement accuracy penalty reduction (*Bounded diminishing*, never complete).
  - *Exclusions:* Does **not** raise magazine capacity, stationary accuracy, Knife cooldown, or base pellet spread.
- **Intelligence (Tactical & special equipment mastery):**
  - Explosive Grenade radius (*Bounded diminishing*).
  - Smoke Grenade radius (*Bounded diminishing*) and Smoke duration (**Linear**).
  - C4 explosion radius (*Bounded diminishing*).
  - Flashbang radius & blindness duration (*Bounded diminishing*).
  - Bazooka explosion radius (*Bounded diminishing*).
  - Flamethrower flame area & lingering burn duration (*Bounded diminishing*).
  - *Exclusions:* Does **not** universally boost bullet damage, magazine size, or ordinary gunplay.

### Conventional Shared Stats
- **Attack Damage:** Linear damage scaling on all applicable firearms, Knife, explosives, and direct Flamethrower damage.
- **Attack Speed (`EffectiveAS = sqrt(1 + k × BonusAS)`):** Scales handgun fire rate, Primary firearm fire rates, Heavy Machine Gun max fire rate, Knife cooldown, and Flamethrower fuel drain + direct tick cadence. *(Sniper single shot needs no extra fire-rate mechanic.)*
- **Ability Haste (`Base × 100 / (100 + AH)`):** Reduces Ability `2` (Tactical Equipment), Ability `3` (Primary Weapon), and Ability `4` (Heavy Arsenal) cooldowns. **Does NOT reduce** Knife cooldown, temporary weapon availability durations, magazine/fuel capacities, handgun reload duration, or weapon equip duration.
- **Health, Armor, Magic Resist, Health Regen, Movement Speed, Heal Power, etc.:** Retain standard MOBA behavior. (**Mana** & **RCR** grant **zero** resource-management benefit.)

### Ability Progression Rules
- **Rank-ups may improve:** Weapon/device base damage, tactical equipment effectiveness (e.g., Smoke duration rather than damage), and base Ability `1`/`2`/`3`/`4` cooldowns (specific numbers provisional).
- **Fixed regardless of rank:** Magazine capacities, Flamethrower fuel capacity, temporary weapon availability durations, Knife melee range, and Knife fixed critical multiplier.

---

## 10. Damage Types, Friendly Fire & On-Hit Matrix

| Weapon / Effect | Damage Type | Friendly Fire (Allies + Self) | Eligible for On-Hit Effects |
| --- | --- | --- | --- |
| **Handgun** | Physical | No *(bullets pass through allies)* | **Yes** |
| **Knife** | Physical *(guaranteed fixed crit)* | No | **Yes** *(also triggers basic-attack effects)* |
| **Explosive Grenade** | Physical *(edge falloff)* | **Full FF & Self-Damage** | No *(ability damage)* |
| **Smoke Grenade** | Non-damaging *(vision obstruct)* | **Yes** *(obstructs all vision)* | No |
| **C4** | Physical *(edge falloff)* | **Full FF & Self-Damage** | No *(ability damage)* |
| **Flashbang** | Non-damaging *(blind)* | **Yes** *(blinds allies, enemies, self)* | No |
| **Assault Rifle** | Physical | No | **Yes** |
| **Shotgun** | Physical | No | **Yes — at most `1x` per target per shot** *(not per pellet)* |
| **Submachine Gun** | Physical | No | **Yes** |
| **Marksman Rifle** | Physical | No | **Yes** |
| **Sniper Rifle** | Physical *(piercing enemies)* | No | **Yes** |
| **Bazooka** | Physical *(edge falloff)* | **Full FF & Self-Damage** | No *(ability damage)* |
| **Heavy Machine Gun** | Physical | No | **Yes** |
| **Flamethrower** | **Magical** *(direct + lingering burn)* | **Full FF** *(direct & burn; self-volume TBD)* | No *(ability damage)* |

- **Friendly fire philosophy:** Intentionally harsh and skill-defining — never silently diluted just to make the hero forgiving. Future public-multiplayer anti-griefing safeguards remain a separate policy issue.
- **Item compatibility:** Preserve compatibility across the 44-item catalogue (`Banana Blade`, `Executioner's Axe`, `Draconic Blade`, etc.) while preventing Shotgun pellets or secondary item procs from causing recursive/multiplied on-hit loops.

---

## 11. Death, Respawning, Fountain & HUD Telemetry

### Match State Transitions
- **Upon Death:** Active temporary weapon unequips and enters normal cooldown; all cooldowns keep ticking while dead; placed C4 remains on the battlefield but cannot be detonated while dead.
- **Upon Respawn:** Handgun starts with a full magazine; existing temporary weapon cooldowns persist accurately; surviving C4 becomes remotely detonable again.
- **Fountain:** Automatically refills Handgun magazine; does **not** refill temporary weapon magazines/fuel, reset cooldowns, or affect placed C4.

### HUD & Minimap Requirements *(Required Information — Visual Design Not Finalized)*
- Retains a standard MOBA minimap displaying normal allied vision, pings, objectives, and FPS position/facing. Enemies spotted *solely* through Sniper scope extended vision must **not** appear on the minimap or leak to teammates unless independently seen via normal team vision.
- First-person HUD must clearly communicate: current equipped weapon, remaining ammo or fuel, reload progress, temporary weapon availability countdown, Ability `2`/`3`/`4` (& Knife) cooldowns, selected permanent loadout, placed C4 status, and aiming/recoil/spread handling feedback.

---

## 12. Balance Philosophy

FPS is intentionally asymmetric compared to top-down MOBA heroes and should be tuned through playtesting rather than homogenized away:
- **Intended Strengths:** Precision manual aiming, fixed-multiplier headshot crits, independent strafe/aim axes, `64`-combo pre-match adaptability, specialized tactical utility, and unique angle/vision tools.
- **Intended Constraints:** Narrowed surrounding awareness, limited magazines & fuel, reload/equip downtime windows, movement & airborne inaccuracy, fixed backward movement penalty, finite temporary weapon windows (drained by CC), friendly-fire hazards, and enemy-minion/terrain bullet obstruction.

---

## 13. Provisional / Undecided Implementation & Balancing Questions

All conceptual mechanics above are approved, while **all exact numbers and the following questions remain open for future development**:
1. Base hero stats, stat growth per level, and all weapon damage / AD coefficients.
2. Exact magazine capacities, Flamethrower fuel capacity (`Sniper` = `1` bullet and `Bazooka` = `1` rocket fixed), firing frequencies, reload durations, equip durations, availability durations, and Ability `1`–`4` base cooldowns.
3. Weapon-specific recoil curves, stationary/moving/airborne spread values, ADS zoom/accuracy/MS penalties, backward & crouch MS penalties, jump height/arc, and fixed headshot multipliers / distance falloff curves.
4. Attribute scaling coefficients and bounded half-saturation constants across Strength, Agility, and Intelligence.
5. Heavy Machine Gun spin-up ramp behavior and Flamethrower lingering burn damage, refresh, tick cadence, and self-exposure inside the flame volume.
6. C4 durability/HP, enemy discovery/sweep rules, placement range, and any post-respawn/range detonation constraints; plus incomplete weapon-equip interruption & cooldown rules.
7. Hitscan vs. simulated projectiles per firearm, vertical collision/hitbox standards for non-humanoid MOBA heroes, minions, towers, and future additional FPS heroes.
8. Exact Sniper extended scope interactions with Smoke clouds, stealth/invisibility (e.g., Miravel `[W]`), and Flashbang blindness.
9. Friendly-fire kill/assist credit, gold/XP bounty behavior on ally/self kills, and future public-matchmaking anti-griefing policies.
10. Exact firearm & Knife interactions with the existing 44-item catalogue passives (e.g., how `First Strike`, `Crescent Strike`, `Dragonfire`/`Molten Edge`, and `Wounded Strike`/`Final Judgment` trigger on bullets, Shotgun single-proc rules, Sniper pierces, or Knife strikes).
11. **Input & Settings Integration (`LaneControls` / `LaneSettings` cross-reference):** FPS uses `WASD`, `1..4`, `Ctrl`, and `Spacebar` — intersecting globally mapped `Ctrl+<key>` (Ability Level-Up), `1..4` (Optional RTS Control Groups), `Spacebar` (Center Camera), and `S` (backward walk vs. MOBA Stop command). When eventually implemented, FPS should live in its own mutually exclusive `ControlContext` (similar to `TwinStick` / `FlightSteering` in [docs/03_ENGINE_AND_ARCHITECTURE.md](03_ENGINE_AND_ARCHITECTURE.md)) with dedicated non-conflicting bindings for Level-Up, Center Camera, and Weapon/Stop actions.
