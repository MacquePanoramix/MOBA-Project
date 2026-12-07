using System;
using System.Collections.Generic;
using UnityEngine;

namespace Moba.LaneSlice
{
    public struct PublicEnemyInfo
    {
        public int id;
        public LaneHeroId heroId;
        public bool alive;
        public float respawnTimer;
        public int kills;
        public int deaths;
    }

    public sealed class BotTowerView
    {
        public int id;
        public LaneTeam team;
        public LaneStructureKind structureKind;
        public string laneId;
        public int tier;
        public bool invulnerable;
        public int rampStacks;
        public float x;
        public float y;
        public float hp;
        public float maxHp;
        public bool alive;
        public float attackRange;
        public int visibleTargetKind;
        public int visibleTargetId;
        public float fireCooldown;
        public bool visibleAggroLockedOnHero;
        public int platesRemaining;
        public int maxPlates;
        public bool platesActive;
    }

    public sealed class BotObjectiveView
    {
        public string id;
        public MajorObjectiveKind kind;
        public float x;
        public float y;
        public float radius;
        public MajorObjectivePhase phase;
        public float captureProgress;
        public float secureProgress;
        public bool contested;
        public int controllingTeam = -1;
        public int lastClaimTeam = -1;
        public float respawnTimer;
        public float monsterHp;    // -1 when pit is inside FoW
        public float monsterMaxHp; // -1 when pit is inside FoW
        public bool pitVisible;
        public int upcomingBlessingId;
    }

    /// <summary>
    /// Strictly filtered Fog-of-War team view constructed once per tick from an authoritative snapshot.
    /// Holds zero reference to raw snapshots so hidden enemies, unwarded camps, and un-scouted boss HP cannot leak.
    /// </summary>
    public sealed class TeamPerceptionView
    {
        public LaneTeam Team { get; private set; }
        public int Tick { get; private set; }
        public float MatchTime { get; private set; }
        public float NextWaveIn { get; private set; }
        public int WaveNumber { get; private set; }
        public bool GameOver { get; private set; }
        public float ReferenceMoveSpeed { get; private set; }
        public bool IsStandardMode { get; private set; }
        public bool BaseGatesOpen { get; private set; }
        public bool JungleUnlocked { get; private set; }
        public float JungleFirstSpawnSeconds { get; private set; } = 60f;
        public float OwnSiegeBuffTimer { get; private set; }
        public float EnemySiegeBuffTimer { get; private set; }
        public int OwnProsperityBlessingCount { get; private set; }
        public int EnemyProsperityBlessingCount { get; private set; }
        public int OwnSiegeBlessingId { get; private set; }
        public int EnemySiegeBlessingId { get; private set; }
        public string NextWandererHalf { get; private set; }
        public float NextWandererTime { get; private set; }
        public Vector2 OwnFountainPos { get; private set; }
        public Vector2 EnemyFountainPos { get; private set; }

        public readonly List<HeroSnap> Allies = new List<HeroSnap>(6);
        public readonly List<HeroSnap> VisibleEnemies = new List<HeroSnap>(6);
        public readonly List<PublicEnemyInfo> PublicEnemies = new List<PublicEnemyInfo>(6);
        public readonly List<BotTowerView> Towers = new List<BotTowerView>(24);
        public readonly List<MinionSnap> AlliedMinions = new List<MinionSnap>(48);
        public readonly List<MinionSnap> VisibleEnemyMinions = new List<MinionSnap>(48);
        public readonly List<MonsterSnap> VisibleMonsters = new List<MonsterSnap>(24);
        public readonly List<WardSnap> AlliedWards = new List<WardSnap>(12);
        public readonly List<WardSnap> VisibleEnemyWards = new List<WardSnap>(12);
        public readonly List<IllusionSnap> VisibleIllusions = new List<IllusionSnap>(8);
        public readonly List<ProjectileSnap> VisibleProjectiles = new List<ProjectileSnap>(24);
        public readonly List<OrbSnap> VisibleOrbs = new List<OrbSnap>(12);
        public readonly List<ZoneSnap> VisibleZones = new List<ZoneSnap>(8);
        public readonly List<BombSnap> AlliedBombs = new List<BombSnap>(16);
        public readonly List<BombSnap> VisibleEnemyBombs = new List<BombSnap>(16);
        public readonly List<BarricadeSnap> AlliedBarricades = new List<BarricadeSnap>(12);
        public readonly List<BarricadeSnap> VisibleEnemyBarricades = new List<BarricadeSnap>(12);
        public readonly List<TimingCheckSnap> TeamTimingChecks = new List<TimingCheckSnap>(6);
        public readonly List<BotObjectiveView> Objectives = new List<BotObjectiveView>(4);
        public readonly List<RiverShrineSnap> RiverShrines = new List<RiverShrineSnap>(4);

        public HeroSnap FindAlly(int heroActorId)
        {
            for (int i = 0; i < Allies.Count; i++)
            {
                if (Allies[i].id == heroActorId) return Allies[i];
            }
            return Allies.Count > 0 ? Allies[0] : null;
        }

        public bool IsEnemyHeroVisible(int heroId)
        {
            for (int i = 0; i < VisibleEnemies.Count; i++)
            {
                if (VisibleEnemies[i].id == heroId) return true;
            }
            return false;
        }

        public static TeamPerceptionView Build(LaneMatch match, LaneSnapshot snap, LaneTeam team)
        {
            var view = new TeamPerceptionView();
            if (snap == null) return view;

            view.Team = team;
            view.Tick = snap.tick;
            view.MatchTime = snap.matchTime;
            view.NextWaveIn = snap.nextWaveIn;
            view.WaveNumber = snap.waveNumber;
            view.GameOver = snap.gameOver;
            view.ReferenceMoveSpeed = snap.referenceMoveSpeed;
            view.IsStandardMode = snap.isStandardMode;
            view.BaseGatesOpen = snap.baseGatesOpen;
            view.JungleUnlocked = snap.jungleUnlocked;
            view.JungleFirstSpawnSeconds = snap.jungleFirstSpawnSeconds > 0f ? snap.jungleFirstSpawnSeconds : 60f;
            view.OwnSiegeBuffTimer = team == LaneTeam.Blue ? snap.blueSiegeBuffTimer : snap.redSiegeBuffTimer;
            view.EnemySiegeBuffTimer = team == LaneTeam.Blue ? snap.redSiegeBuffTimer : snap.blueSiegeBuffTimer;
            view.OwnProsperityBlessingCount = team == LaneTeam.Blue
                ? (snap.blueProsperityBlessings != null ? snap.blueProsperityBlessings.Length : 0)
                : (snap.redProsperityBlessings != null ? snap.redProsperityBlessings.Length : 0);
            view.EnemyProsperityBlessingCount = team == LaneTeam.Blue
                ? (snap.redProsperityBlessings != null ? snap.redProsperityBlessings.Length : 0)
                : (snap.blueProsperityBlessings != null ? snap.blueProsperityBlessings.Length : 0);
            view.OwnSiegeBlessingId = team == LaneTeam.Blue ? snap.blueSiegeBlessingId : snap.redSiegeBlessingId;
            view.EnemySiegeBlessingId = team == LaneTeam.Blue ? snap.redSiegeBlessingId : snap.blueSiegeBlessingId;
            view.NextWandererHalf = snap.nextWandererHalf ?? string.Empty;
            view.NextWandererTime = snap.nextWandererTime;
            if (match != null && match.Map != null)
            {
                LaneTeam enemyTeam = team == LaneTeam.Blue ? LaneTeam.Red : LaneTeam.Blue;
                view.OwnFountainPos = match.Map.FountainPos(team);
                view.EnemyFountainPos = match.Map.FountainPos(enemyTeam);
            }

            bool isBlue = team == LaneTeam.Blue;
            bool std = snap.isStandardMode;

            for (int i = 0; i < snap.heroes.Count; i++)
            {
                HeroSnap h = snap.heroes[i];
                if (h.team == team)
                {
                    view.Allies.Add(h);
                }
                else
                {
                    view.PublicEnemies.Add(new PublicEnemyInfo
                    {
                        id = h.id,
                        heroId = h.heroId,
                        alive = h.phase != LanePhase.Dead,
                        respawnTimer = h.respawnTimer,
                        kills = h.kills,
                        deaths = h.deaths,
                    });

                    bool vis = !std || (isBlue ? h.visibleToBlue : h.visibleToRed);
                    if (h.phase != LanePhase.Dead && vis)
                    {
                        view.VisibleEnemies.Add(h);
                    }
                }
            }

            for (int i = 0; i < snap.minions.Count; i++)
            {
                MinionSnap m = snap.minions[i];
                if (m.hp <= 0f) continue;
                if (m.team == team)
                {
                    view.AlliedMinions.Add(m);
                }
                else if (!std || (isBlue ? m.visibleToBlue : m.visibleToRed))
                {
                    view.VisibleEnemyMinions.Add(m);
                }
            }

            for (int i = 0; i < snap.monsters.Count; i++)
            {
                MonsterSnap mon = snap.monsters[i];
                if (mon.hp <= 0f) continue;
                if (!std || (isBlue ? mon.visibleToBlue : mon.visibleToRed))
                {
                    view.VisibleMonsters.Add(mon);
                }
            }

            for (int i = 0; i < snap.wards.Count; i++)
            {
                WardSnap w = snap.wards[i];
                if (w.hp <= 0) continue;
                if (w.team == team)
                {
                    view.AlliedWards.Add(w);
                }
                else if (!std || (isBlue ? w.visibleToBlue : w.visibleToRed))
                {
                    view.VisibleEnemyWards.Add(w);
                }
            }

            for (int i = 0; i < snap.illusions.Count; i++)
            {
                IllusionSnap ill = snap.illusions[i];
                if (ill.hp <= 0f) continue;
                if (!std || ill.team == team || (isBlue ? ill.visibleToBlue : ill.visibleToRed))
                {
                    view.VisibleIllusions.Add(ill);
                }
            }

            for (int i = 0; i < snap.projectiles.Count; i++)
            {
                ProjectileSnap p = snap.projectiles[i];
                if (!std || p.team == team || (isBlue ? p.visibleToBlue : p.visibleToRed))
                {
                    view.VisibleProjectiles.Add(p);
                }
            }

            for (int i = 0; i < snap.orbs.Count; i++)
            {
                OrbSnap o = snap.orbs[i];
                if (!std || o.ownerTeam == team || (isBlue ? o.visibleToBlue : o.visibleToRed))
                {
                    view.VisibleOrbs.Add(o);
                }
            }

            for (int i = 0; i < snap.zones.Count; i++)
            {
                ZoneSnap z = snap.zones[i];
                if (!std || z.team == team || (isBlue ? z.visibleToBlue : z.visibleToRed))
                {
                    view.VisibleZones.Add(z);
                }
            }

            if (snap.bombs != null)
            {
                for (int i = 0; i < snap.bombs.Count; i++)
                {
                    BombSnap b = snap.bombs[i];
                    if (b.planterTeam == team)
                    {
                        view.AlliedBombs.Add(b);
                    }
                    else if (!std || (isBlue ? b.visibleToBlue : b.visibleToRed))
                    {
                        view.VisibleEnemyBombs.Add(b);
                    }
                }
            }

            if (snap.barricades != null)
            {
                for (int i = 0; i < snap.barricades.Count; i++)
                {
                    BarricadeSnap bar = snap.barricades[i];
                    if (bar.team == team)
                    {
                        view.AlliedBarricades.Add(bar);
                    }
                    else if (!std || (isBlue ? bar.visibleToBlue : bar.visibleToRed))
                    {
                        view.VisibleEnemyBarricades.Add(bar);
                    }
                }
            }

            if (snap.timingChecks != null)
            {
                for (int i = 0; i < snap.timingChecks.Count; i++)
                {
                    if (snap.timingChecks[i].actorTeam == team)
                    {
                        view.TeamTimingChecks.Add(snap.timingChecks[i]);
                    }
                }
            }

            if (snap.towers != null)
            {
                for (int i = 0; i < snap.towers.Count; i++)
                {
                    TowerSnap t = snap.towers[i];
                    bool ownOrSafeTarget = t.team == team || !std || t.targetId <= 0 ||
                        (t.targetKind == (int)LaneTargetKind.Hero && view.FindAlly(t.targetId) != null);
                    view.Towers.Add(new BotTowerView
                    {
                        id = t.id,
                        team = t.team,
                        structureKind = t.structureKind,
                        laneId = t.laneId,
                        tier = t.tier,
                        invulnerable = t.invulnerable,
                        rampStacks = t.rampStacks,
                        x = t.x,
                        y = t.y,
                        hp = t.hp,
                        maxHp = t.maxHp,
                        alive = t.alive,
                        attackRange = t.attackRange,
                        visibleTargetKind = ownOrSafeTarget ? t.targetKind : (int)LaneTargetKind.None,
                        visibleTargetId = ownOrSafeTarget ? t.targetId : 0,
                        fireCooldown = t.fireCooldown,
                        visibleAggroLockedOnHero = ownOrSafeTarget && t.aggroLockedOnHero,
                        platesRemaining = t.platesRemaining,
                        maxPlates = t.maxPlates,
                        platesActive = t.platesActive,
                    });
                }
            }

            if (snap.majorObjectives != null)
            {
                for (int i = 0; i < snap.majorObjectives.Count; i++)
                {
                    MajorObjectiveSnap mo = snap.majorObjectives[i];
                    bool pitVis = !std || (isBlue ? mo.pitVisibleToBlue : mo.pitVisibleToRed);
                    view.Objectives.Add(new BotObjectiveView
                    {
                        id = mo.id,
                        kind = mo.kind,
                        x = mo.x,
                        y = mo.y,
                        radius = mo.radius,
                        phase = mo.phase,
                        captureProgress = mo.captureProgress,
                        secureProgress = mo.secureProgress,
                        contested = pitVis && mo.contested,
                        controllingTeam = mo.controllingTeam,
                        lastClaimTeam = mo.lastClaimTeam,
                        respawnTimer = mo.respawnTimer,
                        monsterHp = pitVis ? mo.monsterHp : -1f,
                        monsterMaxHp = pitVis ? mo.monsterMaxHp : -1f,
                        pitVisible = pitVis,
                        upcomingBlessingId = mo.upcomingBlessingId,
                    });
                }
            }

            if (snap.riverShrines != null)
            {
                for (int i = 0; i < snap.riverShrines.Count; i++)
                {
                    view.RiverShrines.Add(snap.riverShrines[i]);
                }
            }

            return view;
        }
    }

    public sealed class BotEnemyMemory
    {
        public int enemyHeroId;
        public LaneHeroId heroType;
        public bool alive = true;
        public bool currentlyVisible;
        public Vector2 lastSeenPos;
        public Vector2 lastSeenVel;
        public float lastSeenTime = -999f;
        public float lastSeenHp;
        public float lastSeenMaxHp = 500f;
        public float lastSeenMana;
        public float lastSeenMaxMana;
        public int lastSeenLevel = 1;
        public readonly int[] lastSeenItems = new int[LaneItems.MaxSlots];
        public float lastMissingPingTime = -999f;
        public float inferredUltCooldownUntil = -999f;
        public float observedPhysicalScore;
        public float observedMagicScore;
        public float observedHealScore;

        public float ConfidenceAt(float now)
        {
            if (!alive) return 0f;
            if (currentlyVisible) return 1f;
            if (lastSeenTime < -100f) return 0f;
            float age = Mathf.Max(0f, now - lastSeenTime);
            return Mathf.Exp(-age / 12f);
        }
    }

    public sealed class BotCampMemory
    {
        public string campId;
        public string zone;
        public string archetype;
        public bool isOwnSide;
        public bool isBuff;
        public Vector2 anchor;
        public bool expectedAlive = true;
        public float lastObservedTime = -999f;
        public float estimatedRespawnTime;
    }

    public sealed class BotMemory
    {
        private struct DeathRecord
        {
            public Vector2 pos;
            public float time;
        }

        private readonly Dictionary<int, BotEnemyMemory> enemies = new Dictionary<int, BotEnemyMemory>();
        private readonly List<BotCampMemory> camps = new List<BotCampMemory>();
        private readonly DeathRecord[] recentOwnDeaths = new DeathRecord[8];
        private int deathRingHead;
        private int deathRingCount;
        private bool campsInitialized;

        public IReadOnlyList<BotCampMemory> Camps => camps;

        private float lastKnownJungleFirstSpawnSec = 60f;

        public void EnsureCampsInitialized(LaneMap map, LaneTeam ownTeam, float firstSpawnSec = 60f)
        {
            if (firstSpawnSec > 0f) lastKnownJungleFirstSpawnSec = firstSpawnSec;
            if (campsInitialized || map == null) return;
            campsInitialized = true;
            if (map.SylvanData == null || map.SylvanData.camps == null) return;

            string ownTag = ownTeam == LaneTeam.Blue ? "Blue" : "Red";
            for (int i = 0; i < map.SylvanData.camps.Length; i++)
            {
                CampSpecDto c = map.SylvanData.camps[i];
                bool isBuff = !string.IsNullOrEmpty(c.archetype) &&
                              (c.archetype.IndexOf("Spirit", StringComparison.OrdinalIgnoreCase) >= 0 ||
                               c.archetype.IndexOf("Vitality", StringComparison.OrdinalIgnoreCase) >= 0 ||
                               c.archetype.IndexOf("Wanderer", StringComparison.OrdinalIgnoreCase) >= 0);
                camps.Add(new BotCampMemory
                {
                    campId = c.id,
                    zone = c.zone ?? string.Empty,
                    archetype = c.archetype ?? string.Empty,
                    isOwnSide = string.Equals(c.team, ownTag, StringComparison.OrdinalIgnoreCase),
                    isBuff = isBuff,
                    anchor = new Vector2(c.x, c.y),
                    expectedAlive = true,
                    estimatedRespawnTime = lastKnownJungleFirstSpawnSec,
                });
            }
        }

        public void Update(TeamPerceptionView view, HeroSnap self, LaneMap map)
        {
            if (view == null || self == null) return;
            EnsureCampsInitialized(map, view.Team, view.JungleFirstSpawnSeconds);
            float firstSpawn = view.JungleFirstSpawnSeconds > 0f ? view.JungleFirstSpawnSeconds : lastKnownJungleFirstSpawnSec;
            float now = view.MatchTime;

            // Update public scoreboard death/alive state (never exposes hidden coords/items/hp!)
            for (int i = 0; i < view.PublicEnemies.Count; i++)
            {
                PublicEnemyInfo pub = view.PublicEnemies[i];
                if (!enemies.TryGetValue(pub.id, out BotEnemyMemory mem))
                {
                    mem = new BotEnemyMemory { enemyHeroId = pub.id, heroType = pub.heroId };
                    enemies[pub.id] = mem;
                }
                mem.heroType = pub.heroId;
                mem.alive = pub.alive;
                mem.currentlyVisible = false;
                if (!pub.alive)
                {
                    mem.lastSeenVel = Vector2.zero;
                }
            }

            // Update detailed memory ONLY for currently visible enemies
            for (int i = 0; i < view.VisibleEnemies.Count; i++)
            {
                HeroSnap e = view.VisibleEnemies[i];
                if (!enemies.TryGetValue(e.id, out BotEnemyMemory mem))
                {
                    mem = new BotEnemyMemory { enemyHeroId = e.id, heroType = e.heroId };
                    enemies[e.id] = mem;
                }
                Vector2 curPos = new Vector2(e.x, e.y);
                float dtObs = now - mem.lastSeenTime;
                if (mem.lastSeenTime > -100f && dtObs > 0.02f && dtObs <= 1.25f)
                {
                    mem.lastSeenVel = (curPos - mem.lastSeenPos) / dtObs;
                }
                else
                {
                    float rad = e.headingDeg * Mathf.Deg2Rad;
                    mem.lastSeenVel = new Vector2(Mathf.Sin(rad), Mathf.Cos(rad)) * e.speed;
                }

                mem.currentlyVisible = true;
                mem.alive = e.phase != LanePhase.Dead;
                mem.lastSeenPos = curPos;
                mem.lastSeenTime = now;
                mem.lastSeenHp = e.hp;
                mem.lastSeenMaxHp = e.maxHp;
                mem.lastSeenMana = e.mana;
                mem.lastSeenMaxMana = e.maxMana;
                mem.lastSeenLevel = e.level;
                if (e.items != null)
                {
                    Array.Copy(e.items, mem.lastSeenItems, Mathf.Min(e.items.Length, mem.lastSeenItems.Length));
                    RecomputeObservedThreats(mem);
                }

                // Infer enemy R usage only if observed casting/channeling/BarricadeRun R
                if ((e.phase == LanePhase.Channeling || e.phase == LanePhase.Casting ||
                     e.phase == LanePhase.ComboSeq || e.phase == LanePhase.BarricadeRun) &&
                    e.activeSlot == LaneAbilitySlot.R)
                {
                    mem.inferredUltCooldownUntil = Mathf.Max(mem.inferredUltCooldownUntil, now + 35f);
                }
            }

            // Update camp expectations from local observation near camp anchors + timers
            Vector2 selfPos = new Vector2(self.x, self.y);
            for (int ci = 0; ci < camps.Count; ci++)
            {
                BotCampMemory camp = camps[ci];
                if (!view.JungleUnlocked)
                {
                    camp.expectedAlive = false;
                    camp.estimatedRespawnTime = firstSpawn;
                    continue;
                }

                bool hasVisibleAlive = false;
                for (int mi = 0; mi < view.VisibleMonsters.Count; mi++)
                {
                    if (string.Equals(view.VisibleMonsters[mi].campId, camp.campId, StringComparison.Ordinal))
                    {
                        hasVisibleAlive = true;
                        break;
                    }
                }

                if (hasVisibleAlive)
                {
                    camp.expectedAlive = true;
                    camp.lastObservedTime = now;
                    camp.estimatedRespawnTime = now;
                }
                else if (Vector2.Distance(selfPos, camp.anchor) <= 6.2f)
                {
                    if (camp.expectedAlive || camp.lastObservedTime < firstSpawn)
                    {
                        float respawn = camp.isBuff ? 300f : 150f;
                        camp.estimatedRespawnTime = now + respawn;
                    }
                    camp.expectedAlive = false;
                    camp.lastObservedTime = now;
                }
                else if (!camp.expectedAlive && now >= camp.estimatedRespawnTime)
                {
                    camp.expectedAlive = true;
                }
            }
        }

        public void UpdateWithSharedVision(TeamPerceptionView view, HeroSnap self, LaneMap map, BotTeamCommBus comms)
        {
            Update(view, self, map);
            if (view == null || self == null || comms == null) return;

            float now = view.MatchTime;
            BotTeamSharedMemory shared = comms.SharedMemory;

            // Update camp visibility across ALL living allied heroes and allied wards (shared FoW vision)
            if (view.JungleUnlocked)
            {
                for (int ci = 0; ci < camps.Count; ci++)
                {
                    BotCampMemory camp = camps[ci];
                    bool hasVisibleAlive = false;
                    for (int mi = 0; mi < view.VisibleMonsters.Count; mi++)
                    {
                        if (string.Equals(view.VisibleMonsters[mi].campId, camp.campId, StringComparison.Ordinal))
                        {
                            hasVisibleAlive = true;
                            break;
                        }
                    }

                    if (!hasVisibleAlive)
                    {
                        bool alliedEyeNear = false;
                        for (int ai = 0; ai < view.Allies.Count; ai++)
                        {
                            HeroSnap a = view.Allies[ai];
                            if (a.phase != LanePhase.Dead &&
                                (new Vector2(a.x, a.y) - camp.anchor).sqrMagnitude <= 38.44f) // 6.2^2
                            {
                                alliedEyeNear = true;
                                break;
                            }
                        }
                        if (!alliedEyeNear)
                        {
                            for (int wi = 0; wi < view.AlliedWards.Count; wi++)
                            {
                                WardSnap w = view.AlliedWards[wi];
                                if ((new Vector2(w.x, w.y) - camp.anchor).sqrMagnitude <= 49.0f) // 7.0^2
                                {
                                    alliedEyeNear = true;
                                    break;
                                }
                            }
                        }

                        if (alliedEyeNear)
                        {
                            if (camp.expectedAlive || camp.lastObservedTime < 60f)
                            {
                                float respawn = camp.isBuff ? 300f : 150f;
                                camp.estimatedRespawnTime = now + respawn;
                            }
                            camp.expectedAlive = false;
                            camp.lastObservedTime = now;
                        }
                    }

                    if (Mathf.Abs(camp.lastObservedTime - now) < 0.05f)
                    {
                        shared.ReportCampObservation(camp.campId, camp.expectedAlive, camp.lastObservedTime, camp.estimatedRespawnTime);
                    }
                    else if (shared.TryGetCampObservation(camp.campId, out BotTeamCampRecord rec) &&
                             rec.lastObservedTime > camp.lastObservedTime)
                    {
                        camp.expectedAlive = rec.expectedAlive;
                        camp.lastObservedTime = rec.lastObservedTime;
                        camp.estimatedRespawnTime = rec.estimatedRespawnTime;
                        if (!camp.expectedAlive && now >= camp.estimatedRespawnTime)
                        {
                            camp.expectedAlive = true;
                        }
                    }
                }
            }
        }

        public bool TryGetEnemy(int heroId, out BotEnemyMemory mem) => enemies.TryGetValue(heroId, out mem);

        public IEnumerable<BotEnemyMemory> AllTrackedEnemies => enemies.Values;

        public int KnownActiveEnemyCount(float now, float minConfidence = 0.25f)
        {
            int c = 0;
            foreach (var kv in enemies)
            {
                if (kv.Value.alive && kv.Value.ConfidenceAt(now) >= minConfidence) c++;
            }
            return c;
        }

        public void RecordOwnDeath(Vector2 pos, float now)
        {
            recentOwnDeaths[deathRingHead] = new DeathRecord { pos = pos, time = now };
            deathRingHead = (deathRingHead + 1) % recentOwnDeaths.Length;
            if (deathRingCount < recentOwnDeaths.Length) deathRingCount++;
        }

        public int CountRecentDeathsNear(Vector2 pos, float now, float radius = 14f, float windowSec = 180f)
        {
            if (deathRingCount == 0) return 0;
            float rSq = radius * radius;
            int count = 0;
            for (int i = 0; i < deathRingCount; i++)
            {
                DeathRecord rec = recentOwnDeaths[i];
                if (now - rec.time > windowSec || rec.time > now) continue;
                if ((rec.pos - pos).sqrMagnitude <= rSq) count++;
            }
            return count;
        }

        public int CountObservedEnemiesWithHealing()
        {
            int count = 0;
            foreach (var kv in enemies)
            {
                BotEnemyMemory m = kv.Value;
                if (m.lastSeenTime < -100f) continue;
                if (m.observedHealScore >= 1.0f) count++;
            }
            return count;
        }

        public void AggregateObservedEnemyItems(out int enemyArmorItems, out int enemyMrItems, out int enemyHealItems, out int enemyBurstThreats)
        {
            enemyArmorItems = 0;
            enemyMrItems = 0;
            enemyHealItems = 0;
            enemyBurstThreats = 0;
            foreach (var kv in enemies)
            {
                BotEnemyMemory m = kv.Value;
                if (m.lastSeenTime < -100f) continue;
                if (m.heroType == LaneHeroId.Miravel || m.heroType == LaneHeroId.AllPassive) enemyHealItems++;
                if (m.heroType == LaneHeroId.BombPlanter || m.heroType == LaneHeroId.LaserShooter || m.heroType == LaneHeroId.Swordsman) enemyBurstThreats++;
                for (int i = 0; i < m.lastSeenItems.Length; i++)
                {
                    int id = LaneItems.MigrateItemId(m.lastSeenItems[i]);
                    if (id <= 0 || !LaneItems.TryGet(id, out LaneItemDef def)) continue;
                    if (def.AddArmor >= 12f) enemyArmorItems++;
                    if (def.AddMagicResist >= 12f) enemyMrItems++;
                    if (def.AddHealPower > 0.01f || def.AddRegen >= 2.5f ||
                        (def.PassiveFlags & (ItemPassiveFlags.AncientVitality | ItemPassiveFlags.FountainOfLife | ItemPassiveFlags.LingeringRestoration)) != 0)
                    {
                        enemyHealItems++;
                    }
                    if (def.AddAttackDamage >= 25f || def.AddIntelligence >= 25f || def.AddStrength >= 25f) enemyBurstThreats++;
                }
            }
        }

        public void AggregateObservedEnemyThreats(out float physical, out float magic, out float healing, out float maxObservedHp)
        {
            physical = 0f;
            magic = 0f;
            healing = 0f;
            maxObservedHp = 700f;
            foreach (var kv in enemies)
            {
                BotEnemyMemory m = kv.Value;
                if (m.lastSeenTime < -100f) continue;
                physical += m.observedPhysicalScore;
                magic += m.observedMagicScore;
                healing += m.observedHealScore;
                if (m.lastSeenMaxHp > maxObservedHp) maxObservedHp = m.lastSeenMaxHp;
            }
        }

        private static void RecomputeObservedThreats(BotEnemyMemory mem)
        {
            float phys = (mem.heroType == LaneHeroId.Swordsman || mem.heroType == LaneHeroId.AllPassive || mem.heroType == LaneHeroId.BombPlanter) ? 1.2f : 0.4f;
            float mag = (mem.heroType == LaneHeroId.Miravel || mem.heroType == LaneHeroId.LaserShooter || mem.heroType == LaneHeroId.Ogre) ? 1.2f : 0.3f;
            float heal = (mem.heroType == LaneHeroId.Miravel || mem.heroType == LaneHeroId.Swordsman || mem.heroType == LaneHeroId.AllPassive) ? 1.1f : 0.2f;

            for (int i = 0; i < mem.lastSeenItems.Length; i++)
            {
                int id = LaneItems.MigrateItemId(mem.lastSeenItems[i]);
                if (id <= 0 || !LaneItems.TryGet(id, out LaneItemDef def)) continue;
                phys += def.AddAttackDamage * 0.025f + def.AddAttackSpeed * 1.5f;
                mag += def.AddIntelligence * 0.025f;
                heal += def.AddHealPower * 2.5f + def.AddRegen * 0.15f;
                if ((def.PassiveFlags & (ItemPassiveFlags.AncientVitality | ItemPassiveFlags.FountainOfLife | ItemPassiveFlags.LingeringRestoration)) != 0)
                {
                    heal += 0.9f;
                }
            }

            mem.observedPhysicalScore = phys;
            mem.observedMagicScore = mag;
            mem.observedHealScore = heal;
        }
    }
}
