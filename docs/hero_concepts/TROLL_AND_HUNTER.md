# The Troll & The Hunter
**Status:** Collaborative design draft (concept only; not implemented or balance-approved).  
**Captured:** December 30, 2026.  
**Working name:** The Troll & The Hunter.

## Shared innate hero passive — The Duo (working name)

The unique innate passive of the hero is the two-player arrangement itself: the Troll and the Hunter are permanently paired with the shared-body, two-slot, two-inventory and independent-control rules below. The Troll's missing-health regeneration and infinite health scaling are a **separate passive ability occupying one of the Troll's regular ability slots**, not the shared innate hero passive. The Hunter has Q/W/E/R active abilities and no additional separate combat passive.

## Core identity and team composition

Two players cooperate as a single independently moving hero body. The large Troll carries a permanent little caravan-like platform on his back, inhabited by a small humanoid Hunter with a hunting rifle. The Hunter never dismounts. The Troll controls their physical locomotion; the Hunter uses normal MOBA aiming and ability controls to attack and support from the platform.

The duo occupies **two player/hero slots** in the game's 6v6 format. A team drafting them has six players but only five independently moving hero bodies. Their concentrated combat strength trades off against independent map presence, split-pushing and simultaneous objective coverage. They are to be balanced as a two-slot pick, not as one ordinary hero plus a free extra player.

## Shared body and individual progression

- One shared health bar. The Troll is the physical body receiving incoming damage; the Hunter is not separately targetable or killable. Both die and respawn together.
- Each player earns fully separate gold under normal last-hit, kill/assist and other applicable economy rules; do not duplicate farm income. Each has their own inventory and can choose their own build.
- Both inventories contribute fully to shared health, armor, magic resistance and health regeneration; movement-speed bonuses contribute to the Troll's movement. Offensive stats (e.g. attack damage, attack speed, ability power, cooldown reduction) apply individually to the relevant player's kit. Exact rules for special item effects, other stats, and unique passives remain open.
- No arbitrary 50% penalty to Hunter defensive stats. Balance concentrated resources using base stats, stat growth, ability scaling and actual two-slot playtests rather than prohibiting unconventional builds.
- Potential builds include durable Troll + marksman Hunter, offensive Troll + utility Hunter, double durability, and double damage.
- Both players have their own experience, levels, and ability progression. Apply normal proximity/shared XP rules as for two allied heroes present in the same location; do not grant both full solo experience. The Troll's level determines the body's natural defensive stat growth, while the Hunter's level determines the Hunter's own individual offensive and ability growth.
- When the shared body dies, both players receive one death and the enemy receives two hero kills and both respective gold bounties. Keep separate kill/death/assist statistics. Detailed edge-case attribution follows normal game rules where applicable and must be designed/tested.
- Remaining crowd-control edge cases, resource rules beyond sprint stamina, and item proc handling still need design decisions.

## Crowd control and separate perception

| Effect on the shared body | Troll | Hunter |
| --- | --- | --- |
| Slow | Movement slowed | Can attack and cast normally |
| Root | Cannot move | Can attack and cast normally |
| Stun | Disabled | Disabled |
| Knock-up | Disabled | Disabled |
| Enemy-inflicted blindness | Affected | Affected |
| Troll's own ultimate visual blur | Affected | Unaffected |

Use the game's normal blindness semantics, adapted to each player's control scheme as necessary. The principle is **shared vulnerability, separate perception**: the Hunter remains able to see clearly and guide the Troll during the frenzy, but cannot bypass normal enemy-inflicted blindness simply by occupying the platform. Tenacity applies to shared debuffs according to the game's normal rules. Other crowd-control categories and interruption edge cases remain open.

## Troll

**Fantasy:** A huge melee troll carrying a mace or similar heavy weapon. His power comes from timing physical defenses, sweeping attacks, resilience, speed bursts and an overwhelming hunting frenzy.

**Controls:** First-person WASD movement and mouse-controlled camera. Left click and right click are directly mapped to combat; Shift is sprint.

### Left click — Basic attack
A large, slow, sweeping area-of-effect melee swing with the heavy weapon.

### Right click — Parry
A cooldown-based active parry blocks one basic attack or physical-damage ability when timed correctly. If the source/attacker is sufficiently close when parried, briefly stun them. Timing window, exact valid damage types, and duration are to be tuned.

### Shift — Sprint
Traditional first-person sprint using a stamina capacity that is depleted while sprinting. Recovery begins only after a period without using sprint. Drain, delay, recharge and speed values are undecided.

### Regular passive ability slot — Survival Instinct (working name)
1. Health regeneration increases as health becomes lower.
2. Permanent, uncapped maximum-health scaling from enemy takedowns involving either the Troll or the Hunter. The health benefits their shared body. Count the same enemy takedown only once even if both participated (agreed anti-double-counting rule).

### Ultimate — Hunting Instinct (working name)
For a limited duration, the Troll enters an overwhelming hunting frenzy:
- Greatly increased damage, attack speed and tenacity.
- Increased sprint stamina capacity and recharge rate.
- Heavy first-person visual blur, which intensifies when turning the camera, making it difficult for the Troll to track enemies.
- The visual disadvantage is part of the actual player experience, not a simple stat penalty. Preserve normal information fairness and consider readable/accessibility-conscious presentation without removing the meaningful drawback.
- Values and duration remain undecided; the Hunter retains a clear independent view and can guide the Troll.

## Hunter

**Fantasy:** A small humanoid hunter who lives/fights on the Troll's caravan platform. Uses a hunting rifle with an integrated fishing-hook launcher. Standard MOBA controls rather than first-person movement controls. Remains on the platform at all times.

### Basic attack
Ranged rifle basic attacks of modest range, not an unusually long-range marksman.

### Q — Fishing Hook (working name)
- Aim a narrow/small landing area within cast range, launching a hook along a lobbed parabolic trajectory from the rifle.
- If an enemy is hit, the hook links/tethers them to the Hunter. While linked, the enemy is slowed.
- The link breaks if they move beyond a sufficiently generous break range.
- The Hunter may recast Q once to pull the linked enemy a limited distance toward the Hunter's current position.
- Landing area, attachment duration, recast window and pull amount remain to be tuned.

### W — Hunter's Snare
- Throw a hunting trap onto the ground at a chosen location within range.
- An enemy stepping on it is briefly rooted, then slowed for a short duration after breaking free. The root does not inherently prevent attacks or casting.
- A rope snare tightening around the legs is a suggested visual direction. Chosen instead of a conventional bear trap to distinguish the kit from the existing Killer hero.
- Potential synergy: pull a hooked enemy onto a previously placed snare.
- Arm time, lifetime, visibility, maximum active count, exact durations and target eligibility remain undecided.

### E — Energizing Ration
- Throw a Troll food ration to a ground point at a fixed throw distance; the Hunter chooses the direction.
- If the Troll walks over it, he gains a temporary shield and restores part of his sprint stamina.
- If an enemy walks over it first, it is destroyed.
- This encourages the Hunter to anticipate the Troll's route, sustaining a pursuit or helping a retreat.
- Shield strength, stamina restored, pickup radius, lifetime and cooldown remain undecided.

### R — The Killing Shot (working name)
- Select an enemy hero within a moderate, not extremely long range.
- Charge a very powerful, critical rifle shot for a considerable duration.
- While charging, the Hunter cannot basic attack or use other abilities. The Troll remains free to move and fight, maintaining pursuit/position.
- If the selected target leaves range during charging, cancel and put the ability on cooldown.
- On successful charge, fire a devastating aimed projectile toward the target; another enemy hero may intercept it, providing team counterplay.
- Exact charge duration, damage/critical interaction, range, interruption/visibility rules and cooldown remain undecided.

## Design goals and open questions

- Both players should have meaningful agency, with complementary mechanics rather than the Hunter being a passive passenger.
- Coordination examples: hook into snare; ration thrown ahead of a running Troll; keep a target in range while the Hunter charges R; coordinate pursuit while the Troll's ultimate blurs his view.
- Preserve counterplay: opponents can contest ration pickups, escape tether/ultimate range, intercept the shot, punish poor parry timing and exploit the duo's reduced map presence.
- Resolve remaining crowd-control categories and interruption edge cases; independent vision/aiming and Fog of War; remaining XP, level and kill-attribution edge cases; movement and item-effect edge cases; support for mixed human/bot control and eventual AI training at a later stage.
- All ability names are working names; no numerical balance values finalized. This document captures design intent and clearly marked suggestions, not implementation authorization.
- Do not modify the active Academy training workflow, default AI, hero roster, game balance, or existing source code as part of this concept-only draft.
