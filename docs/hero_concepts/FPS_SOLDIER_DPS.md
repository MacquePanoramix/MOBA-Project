# The Soldier — First-Person DPS
**Status:** Collaborative hero concept; core gameplay agreed, numerical balance and implementation not approved.  
**Captured:** January 1, 2027.  
**Working name:** The Soldier (FPS DPS). No roster number assigned.

## Design identity

First of a proposed original trio of first-person heroes inspired by the broad DPS / Tank / Support roles in hero shooters. This hero is a mobile sustained-damage skirmisher: an automatic rifle specialist using an integrated motorized grapple and directional propulsion harness. He builds combat momentum by actually fighting enemy heroes, then temporarily transforms into an overcharged combat state.

Gameplay should feel like a hero shooter inside the MOBA, not merely a conventional MOBA hero with a first-person camera. Reliable aim, sustained tracking, target prioritization, ammunition management, tactical movement and earned power spikes are his skill expression. He remains subject to ordinary MOBA positioning, progression, itemization, fog-of-war, collision, crowd-control and competitive fairness rules.

The proposed Tank and Support are separate future concepts, not part of this document. The previously designed Hero 16 — FPS is a different hero (a multi-weapon specialist), but the Soldier deliberately shares foundational first-person gunplay conventions.

## Controls and resource systems

| Input | Action |
| --- | --- |
| WASD | First-person directional movement |
| Mouse | Look/aim |
| Left click (hold) | Automatic rifle basic attack |
| Right click (hold/release) | Charged Root Shot |
| Shift | Directional Dash |
| Q (press/recast) | Momentum Grappling Hook / early release |
| E | Combat Transformation (ultimate) |
| R | Manual reload |
| Space | Jump |
| Ctrl | Crouch |

Manaless. Three gameplay resources: limited magazine ammunition with unlimited reserve, normal cooldowns on three regular abilities, and combat momentum for the ultimate. No separate conventional ultimate cooldown. No separate sprint ability (Shift is the dash). Controls are intended design defaults; remapping/accessibility and detailed input edge cases remain open.

## Left click — Automatic Rifle

- Dedicated automatic rifle, responsive medium-range sustained damage. Hold fire to shoot repeated rounds; no weapon switching required.
- Hitscan: validate an accurate shot immediately using the relevant aim, range, legal target and line-of-sight rules. Cosmetic tracers can communicate fire without changing hit timing.
- Fixed-size magazines and unlimited reserve ammunition; manual R reload. The magazine creates genuine offensive downtime. Reloading while repositioning is a desired interaction, subject to normal CC/animation rules.
- Aim-based headshots deal critical damage. Manageable recoil, limited randomness, damage falloff at range, and reasonable movement accuracy; do not make firing while moving excessively inaccurate. Exact crit/headshot stacking with item effects, falloff/range cap, recoil, magazine capacity, reload duration and fire cadence remain to be tuned.
- Shared conventions from Hero 16: attack damage scales bullet damage, attack speed scales fire frequency, Agility improves reload speed, magazine capacity is fixed. Crouching slows movement and improves aim; jumping reduces accuracy and should not become an unrestricted wall-crossing mechanic. Preserve hero-shooter feel rather than severe tactical-shooter movement penalties.
- Apply normal minion/monster/structure interactions as appropriate; headshot hit volumes, collision, attack tags and item/on-hit proc cadence need explicit implementation and balance review.

## Right click — Charged Root Shot

- Hold right-click to charge a special round; must reach full charge before it can fire. No variable root strength or partial-charge slow.
- Rifle fire is unavailable while charging or holding the charged shot. Soldier can move but is slowed.
- After full charge, he may hold it until he chooses to release right-click and fire.
- A travelling projectile (not hitscan), with a fixed root duration on successful hit. It must be possible for opponents to dodge it.
- A meaningful commitment: time spent charging means sacrificing sustained damage and mobility to create a CC opportunity.
- Exact charge time, projectile speed/range, damage, root duration, cooldown, early-release/cancel behavior, ammunition consumption and other interactions remain open.

## Shift — Directional Dash

- One quick directional dash per cooldown, using WASD direction (including lateral/backward dashes without requiring the player to turn the camera).
- A burst of propulsion from the character's mobility harness provides visual explanation and allows rapid micro-repositioning/dodging.
- No multiple-charge system. Ultimate cooldown acceleration will increase availability.
- Exact distance, speed, default direction when no movement input, ability overlaps, momentum interactions, collision and interruption rules remain open. No unapproved invulnerability or terrain bypass implied.

## Q — Momentum Grappling Hook

- Aim at valid visible terrain within range and press Q to attach a motorized cable. The hook applies an actual pulling force toward the anchor, accelerating the Soldier rather than teleporting him or prescribing an arbitrary path.
- Retain limited directional movement while attached: grounded motion is supported by footwork; small directional thrusters generate gradual lateral acceleration while airborne. Existing velocity plus pull and propulsion create the resulting trajectory. Camera aim remains under the player's control.
- Press Q again to release early. Release removes the pulling force; it does not automatically rotate or redirect velocity. The Soldier retains his instantaneous momentum, then gravity/friction/normal gradual steering affect subsequent movement. A dash may provide an active redirection impulse. Straight-in movement remains straight if no lateral movement occurs.
- The player can use it simply as a direct pull or master angle, lateral steering and release timing for advanced repositioning. Preserve aiming while moving; precise firing/reloading/charging interaction and airborne accuracy tuning remain open.
- Limited physical wall crossing approved: an appropriately placed visible elevated anchor can pull the Soldier upward, allowing him to clear selected lower obstacles and land on valid terrain. His whole collision body must actually clear the obstacle; no phasing through walls, arbitrary teleportation, or extensive unrestricted flight. Taller impassable terrain and map boundaries remain barriers. If no suitable anchor/clearance exists, the wall cannot be crossed.
- True first-person vertical movement with camera following actual body, recognizable anchor surfaces and an aim indicator are desired. Implementation must preserve existing map strategy, collision geometry, landing validity and Fog of War; any required vertical geometry or simulator extension requires future approval/testing.
- Exact range, anchor types, pull strength, steering acceleration, velocity cap, gravity/friction, cable lifetime, release/cancel/blocked-path rules and cooldown remain open.

## Innate passive — Combat Momentum

- Only damage dealt to enemy heroes builds combat momentum; farming minions or monsters does not charge it.
- Meter begins to decay after a period outside combat, rather than retaining a fully banked ultimate indefinitely between fights.
- At full momentum, E becomes castable. No additional unrelated innate combat passive.
- Activating the transformation consumes the meter. No momentum accumulation while transformed; once transformation ends, accumulation can immediately begin again.
- No separate ultimate cooldown. In a sufficiently long, successful fight, multiple transformations are possible if the Soldier repeatedly earns the required charge.
- Exact effective-damage accounting, decay delay/rate, threshold and adjustment for late-game stat/item growth, death/reset and edge cases remain open. Avoid farming/exploit loops and assess damage-trigger rules before final numbers.

## E — Combat Transformation (ultimate)

- Activated at full Combat Momentum. Temporary visibly overcharged state granting increased damage, mobility (including movement speed as envisioned) and greatly reduced regular ability cooldowns.
- The rifle and mobility harness visibly transform/overcharge together; preserve manual aim and skill expression.
- Can rapidly pursue, reposition and apply pressure; no extra lifesteal, immunity, automatic aim or other unapproved effect.
- Exact duration, damage/mobility bonuses, cooldown acceleration semantics, whether existing cooldowns are affected, and regular ability caps remain open. Consider crowd-control chain and mobility counterplay. Cannot accumulate momentum during transformation.

## Visual identity

Technologically enhanced soldier with automatic rifle and integrated powered mobility harness: visible cable tension, grounded footwork and body lean, subtle directional propulsion for airborne steering, strong propulsion bursts for dash, and visibly overcharged equipment during ultimate. This is an equipment/visual direction, not a finalized character appearance, name, lore or visual asset.

## Playstyle, counterplay and open work

- Desired loop: engage -> deal sustained hero damage -> reposition/dodge and root at opportune moments -> unlock and spend momentum -> exploit a temporary combat spike -> rebuild only after it ends.
- Strengths: sustained DPS, skillful movement and angle changes, pursuit, ranged pressure and extended encounters. Likely vulnerabilities: burst damage, hard CC, opponents disengaging until momentum decays, limited magazine downtime, root-shot telegraph/commitment, mistimed mobility, and inability to ignore impassable terrain.
- Test multiple legal lane/role assignments; do not hardcode a mandatory position. Compare ranged carry, solo laning and jungling where appropriate. Numerical power and role suitability are not yet established.
- Shared gunplay accessibility, hitboxes and aim across different hero shapes, reload/dash/grapple/charge state machines, networking, visual camera motion, bot and simulation parity, legal action masks, terrain/vertical navigation, headshot balance and cooldown/momentum scaling require further specification and tests.
- No source code, existing hero balance, active AI, game rules or training campaign changes are authorized by this concept document. Preserve all existing training results and design documents. This is a draft for later review and implementation.
