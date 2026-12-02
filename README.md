# Ultimate Free MOBA *(Provisional Name)*

A standalone, slower-paced, hero-based MOBA concept inspired by early Dota 2 movement/trees and League of Legends' skillshot-heavy combat and more passive-focused itemization (`MOBA Project` is the repository folder name; `Woodland Lane` is the current 1v1 prototype battlefield).

The playable prototype in [`prototype/`](prototype/) uses Unity `6000.6.0f1` for movement trials (`MovementLab`), `WoodlandDuel`, and the multi-mode MOBA slice (`WoodlandLane`, **`v0.5.0: Heroes, Intelligence & Battlefield Balance`** — local package pending designer playtest & release approval) featuring:
- Four selectable battlefield modes: preserved **`Quick Testing`** (`WoodlandLane` 1v1 sandbox), **`Standard 1-Lane`** (`196u × 64u`), **`Standard 2-Lane`** (`220u × 104u`), and playable **`Sylvan Meridian V2 (6v6)`** (`250u × 140u` hourglass map with `56` sculpted cliffs, `244` individually colliding/regrowing trees, `37` walkable bushes, 3-tier elevation with `+10%` high-ground vision and zero uphill misses, and paved lane highways).
- Six playable heroes (**Ogre**, **Miravel**, **Old Man Swordsman**, **Chain Laser Shooter**, **All-Passive Hero**, and **Bomb Planter**), Standard Level `22` (`6/6/6/4` rank gates) separated natural stat growth profiles, item-only Movement Speed diminishing returns, tiered `T1→T2→T3→Barracks→T4→Core` defense chains & `1.65x` Catapult siege bonus, match-time monster scaling, Standard item cost scaling, shared Resource/Mana system, and the `47`-entry shop/recipe catalog (`44` core items + `3` mode starters `306–308`).
- Full `6v6` Mirrored / Asymmetric Mirrored / Custom / Spectate lobby presets, decentralized Fog-of-War multi-layer bot AI (`Beginner`..`Expert`, legacy baseline preserved), Spectator Mode (`Omniscient`/`Blue FoW`/`Red FoW`, pause/step/0.5x–8x speed, `[Tab]` 12-hero Scoreboard), `[F9]` AI Diagnostics overlay, multi-peer Unity Relay or Direct TCP (`512 KB` GZip codec), `30 Hz` Hero Guide & `Item Compendium (44)`, and static-manifest Windows auto-updater.

## Start here

1. Read the [working agreement](AGENTS.md) and [current state](docs/CURRENT_STATE.md).
2. Read the [`v0.5.0` release & balance report](docs/18_V050_RELEASE_AND_BALANCE_REPORT.md), [`v0.5.0` plan ledger](docs/17_V050_HEROES_AI_BALANCE_PLAN.md), and [battlefield V2 design](docs/15_BATTLEFIELD_DESIGN_V2.md).
3. Before planning further hero or gameplay changes, read the [game vision](docs/00_GAME_VISION.md), [core systems](docs/01_CORE_SYSTEMS.md), [hero concepts](docs/02_HERO_DESIGNS.md), and [items, resource & UX guide](docs/11_ITEMS_AND_RESOURCES.md).
4. For independent design or code review boundaries, read the [implementation review guide](docs/09_IMPLEMENTATION_REVIEW_GUIDE.md).
5. For release packaging and static-manifest hosting, read the [release and updater guide](docs/10_RELEASE_AND_UPDATER.md).
6. Open [`prototype`](prototype/) in Unity Hub and use the [lab guide](prototype/README.md) to run `WoodlandLane`, `WoodlandDuel`, or `MovementLab`.

## Project records

- [Engine and architecture](docs/03_ENGINE_AND_ARCHITECTURE.md) captures the earlier engine proposal and longer-term technical ideas.
- [Roadmap](docs/04_ROADMAP.md) defines the playable milestones.
- [Open questions](docs/05_OPEN_QUESTIONS.md) tracks unresolved design and production choices.
- The [original starter prompt](docs/06_FIRST_CODEX_TASK.md) and [conversation handoff](docs/07_CONVERSATION_HANDOFF.md) preserve the project's history.

Luís owns the game's design and accepts or revises the feel after playtesting. The hero concepts describe his intended mechanics, with balance values, visual direction, and team size still open.
