# The Twilight Support — First-Person Support
**Status:** Collaborative hero concept; core gameplay agreed, numerical balance and implementation not approved.  
**Working name:** The Twilight Support. No roster number assigned.

## Identity

Third original first-person hero in the prospective DPS / Tank / Support trio inspired by broad hero-shooter roles. A light-and-darkness support whose power arises from empowering allied units rather than directly dealing conventional basic-attack damage. Precision healing, mana management, target prioritization, preparation and team coordination create a network of temporary blessings. These blessings enable health drain from cursed enemies, movement toward allies and defensive shielding.

The Support is intentionally dependent on allied units and does not receive automatic personal blessings for healing others. His visual direction is contrasting light and dark magical orbs, potentially golden light and violet darkness, which intertwine during Eclipse. Exact appearance, species, lore, names (except Eclipse as agreed working ultimate name) and final art are open.

## Controls and resource system

| Input | Action |
| --- | --- |
| WASD | First-person directional movement |
| Mouse | Look/aim |
| Left click (hold) | Repeatable healing Light Orb |
| Right click | Dark Orb (regular ability; repeatable attack during Eclipse) |
| Shift | Blessed Glide |
| Q | Protective Blessing |
| E | Eclipse (ultimate) |

Uses mana, including a cost per Light Orb basic attack. Holding left-click repeats the attack until released or insufficient mana. Other abilities use mana and cooldowns, subject to Eclipse's behavior. No dedicated magazine/ammunition system was agreed. Mana, mana-regeneration, cooldown and relevant MOBA item/stat scaling must be balanced later. Detailed attack-speed, scaling and input interactions remain open.

## Innate passive — Blessed

- Each successful healing Light Orb hit on an allied unit grants one blessed stack, even at full health; no actual health restoration is required to apply it.
- Repeated applications add stacks and refresh the duration of the entire accumulated blessing. When its duration expires, the accumulated mark/stacks disappear.
- Eligible allies include allied heroes, minions and summoned units; exact special-case unit eligibility remains to be specified.
- At least one stack enables the ally to drain health from a cursed enemy within range and makes them an eligible Blessed Glide destination. More stacks do not increase that unit's drain rate.
- Protective Blessing consumes all stacks on its selected ally and creates a shield whose strength grows with stack count with diminishing returns.
- The Support does not automatically grant themselves a blessing or self-healing for healing other allies, and cannot directly hit themselves with their own Light Orbs. Other external allied effects and possible duplicate-hero edge cases remain open.
- Exact duration, maximum stack count (if any), stack/shield function, dispel/removal and other healing-source interactions remain open.

## Left click — Light Orb

- A fast-moving light projectile, aimed manually in first person, which heals the first eligible allied unit it physically hits and applies one blessed stack.
- Can be held for repeated basic attacks; each orb costs mana. Applies blessings even to a full-health ally.
- Passes through enemy units without harming them; does not provide direct offensive basic-attack damage.
- Solid terrain, including the Earth Guardian's temporary Earth Barrier, blocks the projectile.
- Exact fire interval, projectile speed/range/size, mana cost, heal amount and item/stat scaling remain open.

## Right click — Dark Orb

- A slower travelling dark projectile aimed at an enemy unit. Passes through allied units and applies a temporary curse to the first eligible enemy it hits; solid terrain blocks it.
- Each nearby blessed allied unit independently drains health from each cursed enemy within that ally's drain range. This deals damage to the cursed target and restores health to the allied draining unit, subject to normal health and damage rules.
- Ally's own maximum health does not inherently increase the drain rate. All allied hero sources use the same base drain rate; minion/summoned non-hero sources have reduced drain rates. Further scaling/numerical values remain open.
- Additional blessed stacks do not increase an individual unit's drain rate. Repeated Dark Orb hits on the same enemy refresh the curse duration rather than stacking its strength.
- Multiple enemies can be cursed concurrently. Each blessed ally can drain every nearby cursed enemy independently; damage is additive per eligible source-target relationship. For that ally, healing from multiple simultaneous cursed enemies has diminishing returns, not the damage. This is the agreed initial design, subject to playtesting and potential later simplification; no specific formula or numerical values are approved. Preserve actual damage/heal accounting and avoid unintended multiplication from duplicate ticks.
- This is not a direct-damage basic attack outside Eclipse. The orb enables offensive pressure through prepared allies. Exact direct-hit damage (if any), curse duration, mana cost, cooldown, drain frequency/range, eligible enemy types and full-health drain/overheal/kill attribution rules remain open. No unapproved extra root/slow/CC.

## Shift — Blessed Glide

- Aim at a nearby blessed allied unit and glide/jump/fly toward that unit; eligible destinations include blessed heroes, minions and summoned units.
- The blessing acts as a mobility destination; no self-targeting. Exact trajectory and visual presentation, range, arrival position, target motion/death/mark expiry mid-flight, cooldown, mana, movement/ability collision and whether the mark is consumed (not agreed) remain open.
- Preserve legal terrain collision, Fog of War, valid landing and normal counterplay. Do not silently introduce invulnerability, unrestricted flight or arbitrary map bypass.
- Intended to reward maintaining a network of blessed allies and make isolation a meaningful vulnerability.

## Q — Protective Blessing

- Target a blessed ally and consume all of that ally's blessed stacks.
- Grant a temporary shield whose strength depends on the number of stacks consumed, with diminishing returns as stack count increases.
- Consuming the mark removes that ally's drain and Blessed Glide eligibility until a new blessing is applied. This is a deliberate trade-off between emergency protection and keeping the network active.
- Rewards both spreading Light Orbs over many units (more drain sources and mobility destinations) and concentrating them on one vulnerable ally for a stronger shield.
- Exact target input/aim/range, shield amount and duration, mana cost, cooldown, maximum shield, and interactions with existing shields/CC remain open.

## E — Eclipse (ultimate)

Temporary transformation representing the alignment and unification of light and darkness.

- Greatly increased mana regeneration and greatly accelerated regular ability cooldowns.
- Left-click and right-click both become repeatable basic attacks for the duration. They share the same attack timer, so using both inputs does not double attack frequency.
- Left-click fires a three-projectile volley: one central Light Orb, accompanied by two Dark Orbs, one on each side.
- Right-click fires the inverse three-projectile volley: one central Dark Orb, accompanied by two Light Orbs, one on each side.
- Light and dark projectiles retain their corresponding targeting/interaction rules, healing/blessing and curse behavior. Curse reapplications refresh duration rather than multiply strength. Individual Light Orb hits can apply stacks under normal blessing rules.
- Multiple curses can coexist as above, with independent damage and diminishing returns on multi-target healing. The transformation should be a spectacular but bounded teamfight power window, not a permanent resource or attack exploit.
- Exact duration, ultimate cooldown and cost, mana cost per volley, side-orb angles/trajectories and travel speeds, attack cadence, cooldown acceleration semantics, ability overlap/interruption and transition rules remain open.
- Visual direction: bright golden light and deep violet darkness intertwine or orbit the transformed character; exact design is provisional.

## Playstyle and future verification

- Prepare allied heroes and waves with Light Orbs; choose between spreading blessings for collective drain/mobility and building stacks on a key ally for shielding; land a Dark Orb on an enemy near prepared allies; reposition through the blessing network; spend stacks to protect an endangered ally; transform into Eclipse during a decisive engagement.
- Potential strengths: coordinated teamfights, precise targeted sustain, temporary shields, wave-based lane pressure, conditional mobility, and enemy curses that enable allied offensive sustain.
- Intended weaknesses: isolation, low mana, missed or intercepted/terrain-blocked projectiles, absent/expired/consumed blessings, insufficient nearby allies, and correctly positioned opponents. No automatic self-blessing or conventional direct-damage primary attack.
- Important balance concern: the number of eligible blessed allies multiplied by the number of cursed enemies can grow sharply (especially with waves/summons and Eclipse). Preserve the agreed independent damage initially, with reduced non-hero contribution and diminishing multi-target healing; measure pair counts, damage, effective healing, excess healing, and wave/large fight behavior before changing any approved rules. Do not treat illustrative percentages from discussion as balance values.
- Keep item build and lane/role flexibility. Test hero and non-hero interactions, wave manipulation, objectives, last-hit attribution and ability to operate when isolated; do not hardcode a mandatory position.
- Future engineering/tests: first-person aim/projectile collisions, blessing stack lifetime, attribution, curse refresh and distinct-target tracking, resource/attack-timer parity, shield consumption, glide legality, Fog of War, state-machine/network/simulator parity, visual readability and AI training support.
- All numerical balance is pending. This is a concept only; no source code, game balance, hero roster, default AI, or bot-training campaign changes are authorized.
