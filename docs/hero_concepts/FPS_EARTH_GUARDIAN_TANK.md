# The Earth Guardian — First-Person Tank
**Status:** Collaborative hero concept; core gameplay agreed, numerical balance and implementation not approved.  
**Captured:** January 2, 2027.  
**Working name:** The Earth Guardian (FPS Tank). No roster number assigned.

## Identity

Second original first-person hero in the prospective DPS / Tank / Support trio inspired by broad hero-shooter roles. Guardian-style frontline tank: instead of simply surviving damage, he protects his team by displacing enemies, intercepting projectiles with physical terrain, repositioning and controlling space. His gameplay should feel like a first-person hero shooter within the MOBA, retaining ordinary MOBA progression, itemization, combat rules and Fog of War.

Visual direction is an enormously strong earth-manipulating humanoid, possibly an ancient stone guardian with disproportionately large arms/fists. He raises earth physically with his hands rather than using a conventional carried weapon or distant targeted magic. Exact appearance, species, name and lore are not finalized. Do not copy existing heroes' visual designs.

Distinct from the Troll (hunting, mace sweeps, personal survival): the Guardian has focused punches, team-proximity defenses and battlefield protection. The Soldier is a separate first-person sustained-DPS concept.

## Controls and resource system

| Input | Action |
| --- | --- |
| WASD | First-person directional movement |
| Mouse | Look/aim |
| Left click | Focused Heavy Punches / basic attack |
| Right click (hold/release) | Variable-charge Colossal Punch |
| Shift | Mighty Leap |
| Q | Earth Barrier |
| E | Earthquake (ultimate) |

Manaless. Uses health and conventional cooldowns for regular abilities and ultimate; no magazine/ammo or combat momentum meter. Shared FPS control conventions and normal MOBA stat progression/itemization apply where relevant. Exact ancillary controls, jump/crouch behavior, melee aiming, movement and accessibility settings remain open.

## Innate passive — Protective Instinct

- Gains bonus armor and magic resistance for each nearby allied hero.
- Bonus decreases/disappears as allies move out of the relevant range; the Guardian retains natural durability to function independently in other positions.
- Encourages protecting and standing alongside teammates, consistent with the Guardian identity.
- Radius, per-ally bonuses, cap, transition behavior, eligible ally count and special cases (such as the Troll & Hunter shared body) remain open.
- No additional unapproved passive sustain, immunity or damage buff.

## Left click — Focused Heavy Punches

- First-person melee basic attacks with his huge fists, visually alternating punches as a suggested animation direction.
- A focused, short-range strike that hits the first eligible enemy directly in front of the fist; not a broad sweeping area attack or every-few-attacks combo.
- Deliberate, weighty impact distinct from the Troll's sweeping mace attack.
- Attack cadence, reach, precise hit detection, animation, scaling, and eligible units/structures remain open.

## Right click — Colossal Punch

- Hold right-click to charge a more powerful punch. Movement is slowed while charging.
- Variable charge: release early for a weaker punch with shorter knockback, or charge fully for maximum damage and knockback.
- On successful impact, knock the enemy back in the punch direction.
- Designed for flexible defensive peel (quick shorter push) and deliberate displacement (full charge).
- Exact damage/knockback curve, minimum/maximum charge and hold rules, hit count/area, normal attack interaction, cooldown start and duration, CC interruption and terrain collision remain undecided.
- No unapproved extra stun, wall-splat damage or immunity.

## Shift — Mighty Leap

- The Guardian crouches and launches his body through the air using enormous physical strength, enabling repositioning, initiating or getting near threatened allies.
- Landing deals a small amount of area damage to communicate physical weight. No added slow, knock-up or other crowd control from the landing.
- Exact input/aim mechanics, distance, height/trajectory, landing radius, damage, cooldown, collision and terrain-crossing permissions remain open. No unrestricted wall crossing or flight is implied.

## Q — Earth Barrier

- Physically raise a wide section of earth directly in front of the Guardian with his hands. Wall orientation is perpendicular to his facing direction; not a freely targeted distant wall.
- Creates actual temporary solid terrain. Blocks projectiles and movement equally for both allied and enemy teams.
- Indestructible for its limited duration; no separate barrier health pool. Enemies and allies must reposition, move around it or wait for it to disappear. Can be used to protect teammates, separate formations and obstruct narrow pathways, but poor placement can obstruct one's own team.
- Exact dimensions, placement offset, rise animation/time, duration, cooldown, early removal (if any), placement validation, safe resolution of overlapping entities, navigation/terrain collision, Fog of War/vision and special projectile/ability interactions remain open.
- Implementation must never create illegal positions, permanent traps, unintended map access or simulation deadlocks. Preserve intended map topology and symmetric behavior under both team sides. Movement obstruction and projectile interception must be authoritative and visually clear.
- No general damage immunity is implied; only effects actually blocked by the physical barrier.

## E — Earthquake (ultimate)

On activation, the Guardian remains stationary and automatically performs three ground slams in a predetermined sequence with escalating intensity. All three have the same gameplay area/radius, centered on the Guardian; the area does not expand.

1. First slam (Tremor): area damage and slow.
2. Second slam (Quake): greater area damage and stronger slow.
3. Final slam (Cataclysm): strongest damage, launches affected enemies into the air and stuns them.

- Visually each successive slam is more powerful: arms rise higher before each impact, stronger shockwaves, dust and ground effects. Visual escalation must not misleadingly communicate a bigger gameplay area.
- No movement between or during slams; the Guardian is committed to initial positioning. Not three separately recast or indefinitely delayable abilities.
- Hard crowd control, such as a stun or knock-up, interrupts the sequence and cancels remaining slams. No unstoppability or automatic tenacity granted by the ultimate. Align exact interruption conditions with game rules; death naturally ends the sequence.
- Conventional ultimate cooldown. Exact damage, slow strength/duration/stacking, knock-up/stun duration and overlap, windup/interval timings, area radius, cooldown, cancellation behavior, aim/camera, and other ability interactions remain open.
- Counterplay: escape the known area, interrupt the Guardian or avoid the initial positioning; allied assistance can help him complete the sequence.

## Playstyle and open design/testing

- Protective loop: stay near teammates to benefit from Protective Instinct; leap to threaten or intercept; use charged punches to peel/displace; raise earth to block incoming projectiles or separate combatants; carefully choose a position before committing to the escalating ultimate.
- Potential vulnerabilities: ranged opponents when wall is unavailable, turndown of proximity defenses when isolated, punishable charging/ultimate commitment, and own-team obstruction from poor wall placement.
- Intended role is the broad hero-shooter tank/guardian identity, not a mandatory MOBA lane. Test legal role assignments and item builds without hardcoding his position.
- Future balance needs: defensive passive scaling in large 6v6 fights, combined wall obstruction and displacement, meaningful opportunity to escape/interrupt the third slam, damage/CC and cooldown tuning, terrain and elevation integration, network/simulator parity, readable first-person cues, accessibility and bot handling of temporary walls.
- All ability names are working names. No numerical values, final art, source implementation, roster change, game balance change, default AI change or training campaign modifications are authorized by this concept document.
