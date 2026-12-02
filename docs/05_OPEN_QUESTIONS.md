# Open Questions — Designer Has Not Yet Decided

## Design

- Is 6v6 the intended main mode, an optional mode, or future expansion of a 5v5 core?
- For 6v6, is the sixth slot unassigned/flex or formally a top support/second jungler?
- Should bushes exist separately from trees? If yes, what distinct vision rule applies?
- How wide should the range of movement feel be across units and heroes? Which differences should come from turning, speed, acceleration, or braking?
- How much commitment should a basic attack require before and after contact? Which timing and interruption rules should vary across units?
- How destructive and persistent is the forest system (tree regrowth, path opening)?
- What match length and map travel times are intended?
- How should gold/XP be distributed to supports and secondary junglers?
- How are CC durations, tenacity, diminishing returns and cleansing balanced?
- How should the three attributes relate thematically to certain mechanics, while keeping zero inherent bonuses?

## Hero rules & v0.2.8–v0.3.0 Open Policies

- **Part 13 Item & Resource Technical Defaults (`v0.3.0`, see [`docs/11_ITEMS_AND_RESOURCES.md`](11_ITEMS_AND_RESOURCES.md#L6-part-13-conservative-technical-decisions-open-for-designer-review)):**
  - Unique named passive normalization vs. duplicate item stacking (`Final Judgment` supersedes `Wounded Strike`; `Astral Surge` supersedes `Wellspring`).
  - `Lingering Restoration` excluded from triggering itself and from `Fountain of Life` amplification.
  - `Ancient Vitality` shield-first order, unmitigated non-deferred even payout, sale/out-of-combat persistence, death reset, and original-attacker attribution.
  - Shared per-attacker `Heat` (`Dragonfire` + flat `Molten Edge` shred vs. percentage shred) and per-attacker `Adaptive Scales` (excluding DoTs).
  - `First Strike` windup-start consumption & 30 Hz discrete tick quantization around `0.065s–0.100s` floor vs. preserving approved global AS curve.
  - `Weightlessness` multiplicative `-25%` slow-strength reduction preserving full durations, plus exact slow-stacking interaction order.
  - **Forgotten Hourglass:** Intentionally **shelved** (legacy ID `19` retired) until Luís finalizes its fantasy & Borrowed Time identity.
  - **Provisional `17` Shop Items & Mana Economy Numbers:** All item costs, stat budgets, `304/311–315/401–407` provisional items, and Miravel/Laser Mana pools, regen, and RCR curve parameters (`0.65 × RCR / (RCR + 65)`) remain open for collaborative review and human playtest tuning.
- **Kindred Censer (formerly Charm) aura scope & stacking:** `v0.2.8` detached Kindred Censer from Miravel and gave it a universal allied regen aura on any hero (`7.5u` provisional radius, `+2.2 × HealPower HP/s` in `v0.3.0` recipe), scaling with holder HealPower. Exact aura radius, whether allied aura sources stack when held by multiple heroes, and whether holder self-regen also includes it remain open.
- **Miravel negative natural regeneration:** `v0.2.8` fixes Miravel's passive so enemy HP/s can drop below `0` and kill targets (crediting Miravel with kill/gold/XP/takedown HealPower), bypassing Grievous Wounds/resistances/shields/`[E]` Ward provisionally as natural negative regeneration. Exact classification (natural regen loss vs. heal-reduction/DoT interaction and whether shields or MR absorb negative regen) remains open.
- **Ogre animation CC immunity & `[R]`:** `ogreImmuneDuringRecovery` defaults `true` in `v0.2.8` (`ogreImmuneDuringRecovery` toggle in `LaneTuning`): does CC immunity end immediately at impact or extend into recovery (`BaseRecover / EffectiveAS`)? Also open: max `[R]` queue length beyond provisional `4`, incomplete-sequence rules, and `[E]` Ward stacking per strike (`ogreRStacksCursePerStrike = false`).
- **Old Man Swordsman `[W]`/`[E]`/`[R]`:** `swordsmanDisplaceCancelsSecondHit` defaults `true` (interrupting Strike 2 via displacement or cancel denies `[E]` Vital Draw healing). Open: whether `[R]` Finishing Cross should also allow resetting cooldown on minion kills (in addition to hero kills) or remain hero-kill reset only; exact resistance rules for `[W]` Stance Temper; and whether `[R]` execute threshold checks before or after slash damage.
- **Chain Laser Shooter (`LaneTuning` flags):** `laserQTracksCursor` (`false`), `laserWConsumesStacks` (`false`), and `laserRTracksCursor` (`false`) remain open toggles alongside exact chain bounce distance (`4.2u` provisional base), bounce floor (`25%`), and stack duration (`6.0s`) / half-point (`8`).
- Tortuga shell: damage distribution/mitigation order; shell HP pool; Pet Owner persistence in shell-less form.
- Chibi: how corpses, death timers, revived form duration and hero abilities interact.
- Four-Form: 0-shot behavior, multicast self-knockback, ally dash consent, order selection rules.
- All-Passive: whether standing still while attacking qualifies for E and what constitutes a W damage-second.
- Miravel (Luís): orb exact spawn position logic, orb ally/enemy priority, curse stacking rules across multiple applications, `[E]` illusion protection edge cases, and interrupt rules on `[R]`.
- Airplane Fighter: how tightly can it turn, where does parking trigger, and which heroes' attacks or ground areas can hit it in flight? The continued straight flight during a stun or root is established.
- Bomb Planter: multi-bomb stacking/timers; whether planter death defuses planted bombs immediately or only blocks explosion; hard-taunt vs. reveal-channel semantics for E; W wall-vs-tree rules; enemy R skill-check presentation.
- Automatron Bot 3000: engineer map presence and XP linkage; individual Automatron auto-buy vs. engineer purchasing; death/bounty rules; region/objective controls and tiered passive pools.
- Multiple Phases Raid Boss Hero: fountain/death reset with no healing or regen; burst-damage clamping at 20% phase thresholds; exact Q/W/E multi-part combo shapes; R arena wall vs. blinks and whether 1% true damage/sec also affects the Raid Boss.
- Kobold King: Q/W/E kobold respawn cadence vs. spawn-on-cooldown; proximity stat-scaling radius/curve; Sling Kobold RNG vs. PRD stun chance; R succession camera/control handoff, summon-slot reset, and whether the dead old king leaves a corpse or vanishes cleanly. (Note: required multi-unit RTS selection/control architecture is established via `LaneControls` / `LaneRtsSelection`.)
- Mr. Random: modular ability-generation grammar and compatibility rules (preventing broken/recursive loops); relative weights of randomness vs. internal kit synergy vs. lane affinity across the 6 positions (`Top`, `Mid`, `Bot Carry`, `Support`, `Safe Jungle`, `Advanced Jungle`); power-budget constraints; loading-screen vs. match-start reveal timing; opponent/ally inspection UI; dynamic tooltip and VFX/telegraph synthesis.
- Twin-Stick Shooter Roguelike: 3 vs. 4 level-up options per level; whether pools are handcrafted modules, procedural, or hybrid; whether upgrades can modify basic `LMB` projectile shooting itself; minimum level gates or upgrade limits vs. unrestricted rush to 4th Ultimate slot; rarity distribution curves; exact rules for the 4th-slot (`E`) Ultimate transformation bonus; non-obstructive in-combat selection UI and kit inspection for opponents/allies.
- FPS (Hero 16, see [`docs/12_HERO_16_FPS_SPEC.md`](12_HERO_16_FPS_SPEC.md)): all base stats, weapon damage/AD coefficients, magazine/fuel capacities (except fixed `1`-bullet Sniper and `1`-rocket Bazooka), fire rates, reload/equip/availability/CD timings, spread/recoil/falloff/headshot multipliers, movement/jump/crouch parameters, attribute scaling constants, HMG spin-up curve, Flamethrower lingering burn formula & self-exposure inside flame volume, C4 durability/discoverability/detonation constraints, incomplete-equip interruption rules, hitscan vs. projectile simulation, non-humanoid head/body hitboxes, Sniper scope interactions with Smoke/stealth/blindness, friendly-fire kill/gold credit & future public-MP anti-griefing rules, exact item passive triggers (`First Strike`, `Crescent Strike`, `Dragonfire`, etc.), and `ControlContext` mapping resolving `Ctrl` Crouch vs. `Ctrl+<key>` Skill-Up, `1..4` weapons vs. Optional RTS control groups, `Spacebar` Jump vs. Center Camera, and `S` backpedal vs. Stop.
- The Killer (Hero 17, temporary working name, see [`docs/19_HERO_17_THE_KILLER_SPEC.md`](19_HERO_17_THE_KILLER_SPEC.md)): all base stats, attack speed/reach, directional FOV cone angle (`120–150°` exp.), stationary tower & creep facing/turning/aggro handoff rules, Melee Revelation duration (`2.0s` exp.), Pursuit DR range/cone (`~90°` exp.) & hook-stack curve (`15% + 30%×H/(H+20)` exp.), experimental hook-stack linear bonuses (`+5`/`+4`/`+2`/`+10`), `Q` charge speed/MS penalty, `W` trap overlap/re-root & check window (`~1s` vs `~3s`), `E` windup/distance/width, `R` shared cooldown (`90/75/60/45s` exp.), carrying MS penalty & escape chance (`min(100%, 10%+4%/s)` exp.), rescue window (`15s` / `~5` checks every `~3s` exp.), R rank extensions/gold (`+5..20s`, `50..125g` exp.), hook armor/MR & exhaustion (`90s` exp.), shared corpse arbitration with Chibi Necromancer, and unseen targeting/order edge cases.

## `v0.4.0` Battlefield, Pacing & Objectives Open Playtest Questions

- **Battlefield V2 (`sylvan_meridian_v2.json`) & Standard 1L/2L Scales:** All polygon shapes (`56`), tree positions (`244`, `64` cuttable, `300s` regrowth), bush coordinates (`37`), and `Standard_OneLane` / `Standard_TwoLane` dimensions remain provisional until human playtesting evaluates lane rotation feel, Top Solo vs. Bot Duo asymmetry, and high-ground `+10%` sight feel in the live 3D camera.
- **Major Objective Creatures (`O1` Siege, `O2` Prosperity, River Wanderer):** Creature visual themes/names, exact `99%` binary capture duration dials (`~18.0s` full reversal, `2.0s` uncontested final secure), respawn windows (`20:00 / 10m` Siege, `10:00 / 8m` Prosperity, `4:00 / 3m` Wanderer), and derived Level 22 gold/XP tables remain provisional pending real multi-player match pacing feedback.
- **Permanent Starter Slot (`301–308`):** `-30s` lock timing, Companion's Lantern soft CS-abuse curve, and Forester's Hatchet / Pathfinder's Compass Safe-vs-Advanced jungle reward deltas remain open for live balance tuning.

## `v0.5.0` Open Design & Balance Decisions (Pending Playtest)

- **6v6 Match Clock vs. `60–80m` Standard Target:** Stage 7 headless 6v6 matches (`RunStage7BalanceSuite`) all completed naturally to Core victory in `40.4–55.6m` (`Blue=2, Red=2`) with `Safe/Adv` cycle economy at `1.29x` (`1.60x` live 6v6). Does Luís want to tune late structures / wave spawns upward slightly toward `60–80m`, or keep the current `40–56m` pace?
- **Standard Item Cost Scaling & Support Gold:** Stage 7 introduced a Standard-only `1.60x` item cost scale (preserving `350g` starters and rounding capstones to `10g`, with provisional capstone floors `1450g–2350g`, e.g. `The Giant's Heart` `3360g`). Should Support vs. Solo Gold ratio (`0.98x` observed vs `~0.70x` target) be adjusted via `Companion's Lantern` or kill-assist gold splits?
- **All-Passive BotCarry (`AsymSwap` `1454s` Idle) & Hero Balance Outliers:** In Stage 7 `6v6` tests, `Laser` averaged `26.4` kills (`Lv 15.1`) while `Ogre` averaged `4.9` kills (`Lv 9.4`) and `All-Passive` idled `248–322s` in three seeds (`1454s` in `AsymSwap`). Should AI early-game farm priority or Standard hero progression curves be tuned further before adding later heroes?
- **Bomb Planter (Hero 6) Provisional Decisions:** Confirm `30.0s` fixed bomb delay, `KeyCode.F` default `TimingCheck` binding (`3/4/5/6` opportunities across Ranks 1–4), grounded/dropped bomb retention vs. planter-death global defusal, free `W` wall-hop cooldown starting after return, and `E` duration scaling strictly with Bonus Item HP.
- **Hero 5 & Hero 6 Final Display Names:** Provisional labels `"All-Passive Hero"` and `"Bomb Planter"` (`"Bomber"`) await official hero names.
- **Minor UI Polish Queue (`v0.5.0+`):** Shop recipe-tree sub-node names on narrow cards truncate slightly (`Titanston...`), and 1-slot tooltip text in compact windowed resolutions could benefit from a slight layout pass during future HUD refinement.

## Practical

- Unreal Engine vs other candidate engines: recommended UE5, but first check machine specs and installed tooling.
- Art direction and use of placeholders.
- Official game name: **`Ultimate Free MOBA`** is now the provisional game name (`Woodland Lane` remains the current prototype battlefield / internal development name; `MOBA Project` is only the root repository folder name).
- Version control hosting and multiplayer test infrastructure.
