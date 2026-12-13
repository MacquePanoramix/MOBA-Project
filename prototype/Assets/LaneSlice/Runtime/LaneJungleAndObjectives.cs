using System;
using System.Collections.Generic;
using Moba.MovementLab;
using UnityEngine;

namespace Moba.LaneSlice
{
    public sealed partial class LaneMatch
    {
        private enum MonsterSizeTier : byte
        {
            Small = 0,
            Medium = 1,
            LargeOrBuff = 2,
        }

        private sealed class CampState
        {
            public string campId;
            public string zone;
            public string archetypeStr;
            public Vector2 anchor;
            public float clearRadius;
            public bool isBuff;
            public MonsterArchetype primaryArchetype;
            public bool alive;
            public bool initialSpawnDone;
            public float respawnTimer;
            public readonly List<int> memberIds = new List<int>(4);
        }

        private sealed class MonsterState
        {
            public int id;
            public string campId;
            public string zone;
            public MonsterArchetype archetype;
            public MonsterSizeTier sizeTier;
            public bool isBuff;
            public bool isRiverWanderer;
            public string riverHalf = string.Empty;
            public Vector2 homePos;
            public Vector2 campAnchor;
            public MovementMotor motor;
            public float hp;
            public float maxHp;
            public float attackDamage;
            public float attackRange = 1.65f;
            public float attackCooldown;
            public bool attackWindingUp;
            public float attackWindupTimer;
            public float attackWindupDuration = 0.34f;
            public float attackRecoverTimer;
            public bool isRanged;
            public float moveSpeed = 2.0f;
            public float radius = 0.48f;
            public float goldReward;
            public float xpReward;

            public bool provoked;
            public bool returning;
            public int aggroHeroId;
            public int lastAttackerHeroId;
            public float aggroTimeout;

            // Telegraphed slam for HeavySolo / BuffGuardian
            public bool hasSlam;
            public float slamCooldown;
            public float slamWindupTimer;
            public float slamWindupDuration = 0.85f;
            public Vector2 slamCenter;
            public float slamRadius = 2.35f;
            public bool bombFarmExploded;

            // Per-hero Woodland Mastery ICD & Draconic Blade Heat
            public readonly Dictionary<int, float> woodlandMasteryIcdByHero = new Dictionary<int, float>();
            public readonly List<HeatEntry> heatEntries = new List<HeatEntry>();
        }

        private sealed class RiverShrineState
        {
            public int id;
            public LaneTeam team;
            public string half;
            public Vector2 pos;
            public float timeLeft;
            public float radius;
        }

        private sealed class MajorObjectiveState
        {
            public string id;
            public MajorObjectiveKind kind;
            public Vector2 pos;
            public float radius;
            public float initialSpawnTime;
            public float respawnSeconds;
            public MajorObjectivePhase phase = MajorObjectivePhase.WaitingInitialSpawn;
            public int monsterId;
            public float captureProgress; // [-1..+1]: + = Blue, - = Red
            public float secureTimer;
            public float abandonTimer;
            public float respawnTimer;
            public bool contested;
            public int controllingTeam = -1;
            public int lastClaimTeam = -1;
            public bool rewardGranted;
            public int upcomingBlessingId;
            public int lastBlessingId;
            public int spawnOrdinal;
            public bool blessingAnnounced;
        }

        private readonly List<CampState> jungleCamps = new List<CampState>();
        private readonly List<MonsterState> monsters = new List<MonsterState>();
        private readonly List<RiverShrineState> riverShrines = new List<RiverShrineState>();
        private readonly List<MajorObjectiveState> majorObjectives = new List<MajorObjectiveState>();

        private float blueSiegeBuffTimer;
        private float redSiegeBuffTimer;
        private readonly List<int> blueProsperityBlessings = new List<int>();
        private readonly List<int> redProsperityBlessings = new List<int>();
        private int blueSiegeBlessingId;
        private int redSiegeBlessingId;
        private TeamBlessingBonus blueBlessingBonus;
        private TeamBlessingBonus redBlessingBonus;

        private bool initialWanderersSpawned;
        private bool subsequentWandererScheduled;
        private float nextWandererTimer;
        private float nextWandererTimeAbs;
        private string nextWandererHalf = string.Empty;
        private bool wandererNoticeSent;
        private Vector2 northWandererAnchor = new Vector2(-1.8f, 11.5f);
        private Vector2 southWandererAnchor = new Vector2(1.8f, -11.5f);
        private int wandererRngState = 104729;

        private void RefreshTeamBlessingCache()
        {
            LaneObjectiveBlessings.AggregateTeamBlessings(blueProsperityBlessings, blueSiegeBlessingId, false, out blueBlessingBonus);
            LaneObjectiveBlessings.AggregateTeamBlessings(redProsperityBlessings, redSiegeBlessingId, false, out redBlessingBonus);
        }

        private TeamBlessingBonus GetTeamBlessingBonus(LaneTeam team)
        {
            return team == LaneTeam.Blue ? blueBlessingBonus : redBlessingBonus;
        }

        private void GetHeroBlessingBonus(HeroState h, out TeamBlessingBonus bonus)
        {
            if (h == null)
            {
                bonus = default;
                return;
            }
            bool resourceless = GetHeroResourceKind(h.heroId) == HeroResourceKind.None;
            List<int> pros = h.team == LaneTeam.Blue ? blueProsperityBlessings : redProsperityBlessings;
            int siegeId = h.team == LaneTeam.Blue ? blueSiegeBlessingId : redSiegeBlessingId;
            LaneObjectiveBlessings.AggregateTeamBlessings(pros, siegeId, resourceless, out bonus);
        }

        private void EnsureUpcomingBlessingRolled(MajorObjectiveState obj)
        {
            if (obj == null || obj.upcomingBlessingId != 0) return;
            if (obj.spawnOrdinal <= 0) obj.spawnOrdinal = 1;
            obj.upcomingBlessingId = LaneObjectiveBlessings.RollNextBlessingId(obj.kind, MatchSeed, obj.spawnOrdinal, obj.lastBlessingId);
        }

        private void TryAnnounceUpcomingBlessing(MajorObjectiveState obj)
        {
            if (obj == null || obj.blessingAnnounced) return;
            EnsureUpcomingBlessingRolled(obj);
            obj.blessingAnnounced = true;
            if (LaneObjectiveBlessings.TryGet(obj.upcomingBlessingId, out ObjectiveBlessingDef bDef))
            {
                PushEvent(LaneEventKind.ObjectiveBlessingAnnounced, LaneTeam.Blue, obj.pos, Vector2.up, obj.radius, obj.upcomingBlessingId, bDef.name);
            }
        }

        private void InitializeJungleAndRiver()
        {
            jungleCamps.Clear();
            monsters.Clear();
            riverShrines.Clear();
            majorObjectives.Clear();
            blueSiegeBuffTimer = 0f;
            redSiegeBuffTimer = 0f;
            blueProsperityBlessings.Clear();
            redProsperityBlessings.Clear();
            blueSiegeBlessingId = 0;
            redSiegeBlessingId = 0;
            blueBlessingBonus = default;
            redBlessingBonus = default;
            initialWanderersSpawned = false;
            subsequentWandererScheduled = false;
            nextWandererTimer = 0f;
            nextWandererTimeAbs = tuning.isStandardMode ? tuning.riverWandererFirstSpawn : 0f;
            nextWandererHalf = tuning.isStandardMode ? "North & South" : string.Empty;
            wandererNoticeSent = false;

            if (!tuning.isStandardMode || map.SylvanData == null) return;

            if (map.SylvanData.camps != null)
            {
                for (int i = 0; i < map.SylvanData.camps.Length; i++)
                {
                    CampSpecDto c = map.SylvanData.camps[i];
                    MonsterArchetype arch = ClassifyCampArchetype(c.archetype, out bool isBuff);
                    jungleCamps.Add(new CampState
                    {
                        campId = c.id ?? $"CAMP_{i}",
                        zone = c.zone ?? "Safe",
                        archetypeStr = c.archetype ?? string.Empty,
                        anchor = new Vector2(c.x, c.y),
                        clearRadius = c.clearRadius > 0.5f ? c.clearRadius : 4.2f,
                        isBuff = isBuff,
                        primaryArchetype = arch,
                        alive = false,
                        initialSpawnDone = false,
                        respawnTimer = 0f,
                    });
                }
            }

            if (map.SylvanData.objectives != null)
            {
                for (int i = 0; i < map.SylvanData.objectives.Length; i++)
                {
                    ObjectiveSpecDto o = map.SylvanData.objectives[i];
                    if (o.id == "RP_N") northWandererAnchor = new Vector2(o.x, o.y);
                    else if (o.id == "RP_S") southWandererAnchor = new Vector2(o.x, o.y);
                    else if (o.id == "O1" || o.id == "O2")
                    {
                        bool isSiege = o.id == "O1";
                        majorObjectives.Add(new MajorObjectiveState
                        {
                            id = o.id,
                            kind = isSiege ? MajorObjectiveKind.Siege : MajorObjectiveKind.Prosperity,
                            pos = new Vector2(o.x, o.y),
                            radius = o.radius > 1f ? o.radius : 7.5f,
                            initialSpawnTime = isSiege ? tuning.siegeInitialSpawnTime : tuning.prosperityInitialSpawnTime,
                            respawnSeconds = isSiege ? tuning.siegeRespawnTime : tuning.prosperityRespawnTime,
                            phase = MajorObjectivePhase.WaitingInitialSpawn,
                        });
                    }
                }
            }
        }

        private static MonsterArchetype ClassifyCampArchetype(string arch, out bool isBuff)
        {
            isBuff = false;
            if (string.IsNullOrEmpty(arch)) return MonsterArchetype.SmallPack;
            if (arch.IndexOf("Vitality", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                isBuff = true;
                return MonsterArchetype.VitalityBuff;
            }
            if (arch.IndexOf("Wanderer", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                isBuff = true;
                return MonsterArchetype.WandererBuff;
            }
            if (arch.IndexOf("Golem", StringComparison.OrdinalIgnoreCase) >= 0 ||
                arch.IndexOf("Sentinel", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return MonsterArchetype.HeavySolo;
            }
            if (arch.IndexOf("Heavy Trio", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return MonsterArchetype.MixedTrio;
            }
            return MonsterArchetype.SmallPack;
        }

        private void TickJungleAndRiver(float dt)
        {
            if (tuning.isStandardMode && matchTime >= tuning.jungleFirstSpawnSeconds)
            {
                for (int i = 0; i < jungleCamps.Count; i++)
                {
                    CampState camp = jungleCamps[i];
                    if (!camp.initialSpawnDone)
                    {
                        camp.initialSpawnDone = true;
                        SpawnCampMonsters(camp);
                        continue;
                    }
                    if (!camp.alive && camp.respawnTimer > 0f)
                    {
                        camp.respawnTimer -= dt;
                        if (camp.respawnTimer <= 0f)
                        {
                            camp.respawnTimer = 0f;
                            SpawnCampMonsters(camp);
                        }
                    }
                }
            }

            TickRiverWandererSpawns(dt);
            TickRiverShrines(dt);
            TickMonsters(dt);
            TickMajorObjectives(dt);
        }

        private void SpawnCampMonsters(CampState camp)
        {
            camp.memberIds.Clear();
            camp.alive = true;

            bool isSafe = string.Equals(camp.zone, "Safe", StringComparison.OrdinalIgnoreCase);
            float baseGold = isSafe ? 74f : 86f;
            float baseXp = isSafe ? 132f : 154f;

            if (camp.primaryArchetype == MonsterArchetype.VitalityBuff || camp.primaryArchetype == MonsterArchetype.WandererBuff)
            {
                SpawnMonsterInternal(camp, camp.primaryArchetype, MonsterSizeTier.LargeOrBuff, true, camp.anchor,
                    hp: 860f, dmg: 38f, range: 1.75f, speed: 1.95f, radius: 0.62f,
                    gold: baseGold * 0.70f, xp: baseXp * 0.70f, hasSlam: true);
                SpawnMonsterInternal(camp, MonsterArchetype.SmallPack, MonsterSizeTier.Small, false, camp.anchor + new Vector2(-1.4f, 0.9f),
                    hp: 240f, dmg: 14f, range: 1.45f, speed: 2.15f, radius: 0.36f,
                    gold: baseGold * 0.15f, xp: baseXp * 0.15f, hasSlam: false);
                SpawnMonsterInternal(camp, MonsterArchetype.SmallPack, MonsterSizeTier.Small, false, camp.anchor + new Vector2(1.4f, -0.9f),
                    hp: 240f, dmg: 14f, range: 1.45f, speed: 2.15f, radius: 0.36f,
                    gold: baseGold * 0.15f, xp: baseXp * 0.15f, hasSlam: false);
            }
            else if (camp.primaryArchetype == MonsterArchetype.HeavySolo)
            {
                SpawnMonsterInternal(camp, MonsterArchetype.HeavySolo, MonsterSizeTier.LargeOrBuff, false, camp.anchor,
                    hp: 740f, dmg: 34f, range: 1.75f, speed: 1.85f, radius: 0.60f,
                    gold: baseGold, xp: baseXp, hasSlam: true);
            }
            else if (camp.primaryArchetype == MonsterArchetype.MixedTrio)
            {
                SpawnMonsterInternal(camp, MonsterArchetype.MixedTrio, MonsterSizeTier.Medium, false, camp.anchor,
                    hp: 460f, dmg: 26f, range: 1.65f, speed: 2.0f, radius: 0.50f,
                    gold: baseGold * 0.52f, xp: baseXp * 0.52f, hasSlam: false);
                SpawnMonsterInternal(camp, MonsterArchetype.SmallPack, MonsterSizeTier.Small, false, camp.anchor + new Vector2(-1.3f, 0.8f),
                    hp: 220f, dmg: 15f, range: 3.1f, speed: 2.15f, radius: 0.36f,
                    gold: baseGold * 0.24f, xp: baseXp * 0.24f, hasSlam: false);
                SpawnMonsterInternal(camp, MonsterArchetype.SmallPack, MonsterSizeTier.Small, false, camp.anchor + new Vector2(1.3f, -0.8f),
                    hp: 220f, dmg: 15f, range: 3.1f, speed: 2.15f, radius: 0.36f,
                    gold: baseGold * 0.24f, xp: baseXp * 0.24f, hasSlam: false);
            }
            else // SmallPack (3 swift skirmishers)
            {
                Vector2[] offs = { new Vector2(0f, 1.0f), new Vector2(-1.1f, -0.7f), new Vector2(1.1f, -0.7f) };
                for (int i = 0; i < offs.Length; i++)
                {
                    SpawnMonsterInternal(camp, MonsterArchetype.SmallPack, MonsterSizeTier.Small, false, camp.anchor + offs[i],
                        hp: 260f, dmg: 16f, range: 1.50f, speed: 2.25f, radius: 0.38f,
                        gold: baseGold / 3f, xp: baseXp / 3f, hasSlam: false);
                }
            }
        }

        private MonsterState SpawnMonsterInternal(
            CampState camp,
            MonsterArchetype archetype,
            MonsterSizeTier sizeTier,
            bool isBuff,
            Vector2 rawPos,
            float hp,
            float dmg,
            float range,
            float speed,
            float radius,
            float gold,
            float xp,
            bool hasSlam)
        {
            LaneBalanceProfile bp = tuning.balanceProfile;
            if (bp != null && bp.useMonsterTimeScaling)
            {
                float minsStart = archetype == MonsterArchetype.RiverWanderer ? tuning.riverWandererFirstSpawn : 60f;
                float elapsedMins = Mathf.Max(0f, (matchTime - minsStart) / 60f);
                if (elapsedMins > 0f)
                {
                    float hpMult = 1f + (archetype == MonsterArchetype.RiverWanderer ? bp.wandererHpGrowthPerMin : bp.monsterHpGrowthPerMin) * elapsedMins;
                    hp *= hpMult;
                    dmg *= 1f + bp.monsterDmgGrowthPerMin * elapsedMins;
                    if (bp.monsterRewardGrowthPerMin > 0f)
                    {
                        float rewMult = 1f + bp.monsterRewardGrowthPerMin * elapsedMins;
                        gold *= rewMult;
                        xp *= rewMult;
                    }
                }
            }

            Vector2 p = map.NearestWalkable(rawPos, BlueMainAlive(), RedMainAlive());
            var m = new MonsterState
            {
                id = AllocId(),
                campId = camp != null ? camp.campId : string.Empty,
                zone = camp != null ? camp.zone : "River",
                archetype = archetype,
                sizeTier = sizeTier,
                isBuff = isBuff,
                isRiverWanderer = archetype == MonsterArchetype.RiverWanderer,
                homePos = p,
                campAnchor = camp != null ? camp.anchor : p,
                motor = new MovementMotor(p, 180f),
                hp = hp,
                maxHp = hp,
                attackDamage = dmg,
                attackRange = range,
                isRanged = range > 2.4f,
                attackWindupDuration = range > 2.4f ? 0.30f : 0.34f,
                moveSpeed = speed,
                radius = radius,
                goldReward = gold,
                xpReward = xp,
                hasSlam = hasSlam,
                slamCooldown = 4.0f,
            };
            monsters.Add(m);
            camp?.memberIds.Add(m.id);
            return m;
        }

        private void TickRiverWandererSpawns(float dt)
        {
            if (!tuning.isStandardMode) return;
            if (!initialWanderersSpawned)
            {
                nextWandererHalf = "North & South";
                nextWandererTimeAbs = tuning.riverWandererFirstSpawn;
                if (matchTime >= tuning.riverWandererFirstSpawn)
                {
                    initialWanderersSpawned = true;
                    SpawnRiverWanderer("North", northWandererAnchor);
                    SpawnRiverWanderer("South", southWandererAnchor);
                    nextWandererHalf = string.Empty;
                    nextWandererTimeAbs = 0f;
                }
                return;
            }

            int activeWanderers = CountLivingRiverWanderers();
            if (activeWanderers > 0) return; // Zero uncontrolled accumulation if an initial creature lingers

            if (!subsequentWandererScheduled)
            {
                TryScheduleNextRiverWanderer();
                return;
            }

            nextWandererTimer -= dt;
            if (!wandererNoticeSent && nextWandererTimer <= tuning.riverWandererNoticeLead)
            {
                wandererNoticeSent = true;
                Vector2 spot = nextWandererHalf == "North" ? northWandererAnchor : southWandererAnchor;
                PushEvent(LaneEventKind.RiverWandererNotice, LaneTeam.Blue, spot, Vector2.up, 2.0f, nextWandererTimer,
                    $"River Wanderer spawns {nextWandererHalf} in {Mathf.CeilToInt(Mathf.Max(1f, nextWandererTimer))}s");
            }
            if (nextWandererTimer <= 0f)
            {
                subsequentWandererScheduled = false;
                string half = string.IsNullOrEmpty(nextWandererHalf) ? "North" : nextWandererHalf;
                Vector2 anchor = half == "North" ? northWandererAnchor : southWandererAnchor;
                SpawnRiverWanderer(half, anchor);
                nextWandererHalf = string.Empty;
                nextWandererTimeAbs = 0f;
            }
        }

        private void SpawnRiverWanderer(string half, Vector2 anchor)
        {
            MonsterState w = SpawnMonsterInternal(
                camp: null,
                archetype: MonsterArchetype.RiverWanderer,
                sizeTier: MonsterSizeTier.LargeOrBuff,
                isBuff: false,
                rawPos: anchor,
                hp: 420f,
                dmg: 0f,
                range: 0f,
                speed: 1.65f,
                radius: 0.48f,
                gold: 65f,
                xp: 110f,
                hasSlam: false);
            w.riverHalf = half;
            w.campAnchor = anchor;
        }

        private void TryScheduleNextRiverWanderer()
        {
            if (!tuning.isStandardMode || !initialWanderersSpawned || subsequentWandererScheduled) return;
            if (CountLivingRiverWanderers() > 0) return;
            subsequentWandererScheduled = true;
            nextWandererTimer = tuning.riverWandererRespawn;
            nextWandererTimeAbs = matchTime + nextWandererTimer;
            wandererNoticeSent = false;
            wandererRngState = unchecked(wandererRngState * 1103515245 + 12345);
            nextWandererHalf = ((wandererRngState >> 16) & 1) == 0 ? "North" : "South";
        }

        private int CountLivingRiverWanderers()
        {
            int count = 0;
            for (int i = 0; i < monsters.Count; i++)
            {
                if (monsters[i].isRiverWanderer && monsters[i].hp > 0f) count++;
            }
            return count;
        }

        private void TickRiverShrines(float dt)
        {
            for (int i = riverShrines.Count - 1; i >= 0; i--)
            {
                riverShrines[i].timeLeft -= dt;
                if (riverShrines[i].timeLeft <= 0f) riverShrines.RemoveAt(i);
            }
        }

        private void TickMonsters(float dt)
        {
            for (int i = monsters.Count - 1; i >= 0; i--)
            {
                MonsterState m = monsters[i];
                if (m.hp <= 0f)
                {
                    monsters.RemoveAt(i);
                    continue;
                }

                if (m.attackCooldown > 0f) m.attackCooldown = Mathf.Max(0f, m.attackCooldown - dt);
                if (m.slamCooldown > 0f) m.slamCooldown = Mathf.Max(0f, m.slamCooldown - dt);
                if (m.attackRecoverTimer > 0f) m.attackRecoverTimer = Mathf.Max(0f, m.attackRecoverTimer - dt);

                if (m.heatEntries.Count > 0)
                {
                    float hpHalf = Mathf.Max(0.1f, tuning.draconicHeatHalfPoint);
                    for (int hIdx = m.heatEntries.Count - 1; hIdx >= 0; hIdx--)
                    {
                        HeatEntry he = m.heatEntries[hIdx];
                        if (he.stacks <= 0)
                        {
                            m.heatEntries.RemoveAt(hIdx);
                            continue;
                        }
                        he.dotAccum += dt;
                        while (he.dotAccum >= 0.5f && m.hp > 0f)
                        {
                            he.dotAccum -= 0.5f;
                            HeroState owner = FindHeroById(he.ownerHeroId);
                            float intel = owner != null ? owner.intelligence : 0f;
                            float dps = tuning.dragonfireDpsFormula.Evaluate(1, intel);
                            float stackFactor = he.stacks / (he.stacks + hpHalf);
                            DealDamageToMonster(m, dps * 0.5f * stackFactor, isMagic: true, he.ownerHeroId, isAoe: false, isOnHit: false);
                        }
                        if (m.hp <= 0f) break;

                        if (he.holdTimer > 0f)
                        {
                            he.holdTimer -= dt;
                        }
                        else
                        {
                            he.decayAccum += dt;
                            if (he.decayAccum >= tuning.draconicHeatDecayStep)
                            {
                                he.decayAccum -= tuning.draconicHeatDecayStep;
                                he.stacks--;
                                if (he.stacks <= 0) m.heatEntries.RemoveAt(hIdx);
                            }
                        }
                    }
                    if (m.hp <= 0f)
                    {
                        monsters.RemoveAt(i);
                        continue;
                    }
                }

                if (m.isRiverWanderer)
                {
                    TickRiverWanderer(m, dt);
                    continue;
                }

                if (m.slamWindupTimer > 0f)
                {
                    m.attackWindingUp = false;
                    m.motor.Stop();
                    m.slamWindupTimer -= dt;
                    if (m.slamWindupTimer <= 0f)
                    {
                        ExecuteMonsterSlam(m);
                        m.attackRecoverTimer = 0.32f;
                    }
                    continue;
                }

                if (m.attackWindingUp)
                {
                    m.motor.Stop();
                    HeroState windupTarget = FindHeroById(m.aggroHeroId);
                    if (windupTarget != null && windupTarget.phase != LanePhase.Dead)
                    {
                        m.motor.TurnToward(windupTarget.motor.Position, ResetMoveTuning(turnRate: 480f), dt);
                    }
                    m.attackWindupTimer -= dt;
                    if (m.attackWindupTimer <= 0f)
                    {
                        m.attackWindingUp = false;
                        m.attackRecoverTimer = 0.28f;
                        m.attackCooldown = m.isRanged ? 1.25f : 1.15f;
                        if (windupTarget != null && windupTarget.phase != LanePhase.Dead)
                        {
                            if (m.isRanged)
                            {
                                projectiles.Add(new ProjectileState
                                {
                                    id = AllocId(),
                                    team = windupTarget.team == LaneTeam.Blue ? LaneTeam.Red : LaneTeam.Blue,
                                    kind = LaneProjKind.MonsterBolt,
                                    sourceHeroId = 0,
                                    pos = m.motor.Position,
                                    speed = 10.5f,
                                    damage = m.attackDamage,
                                    isMagic = false,
                                    targetKind = LaneTargetKind.Hero,
                                    targetId = windupTarget.id,
                                    lastKnownTarget = windupTarget.motor.Position,
                                });
                            }
                            else
                            {
                                DealDamageToHero(windupTarget, m.attackDamage, isMagic: false, isTrueDamage: false,
                                    attackerHeroId: 0,
                                    attackerTeam: windupTarget.team == LaneTeam.Blue ? LaneTeam.Red : LaneTeam.Blue,
                                    triggerMiravelWard: false, flags: DamageFlags.None);
                            }
                        }
                    }
                    continue;
                }

                if (m.returning)
                {
                    m.hp = Mathf.Min(m.maxHp, m.hp + m.maxHp * 0.25f * dt);
                    if (Vector2.Distance(m.motor.Position, m.homePos) <= 0.45f)
                    {
                        m.motor.SetPositionPreserveSpeed(m.homePos);
                        m.motor.Stop();
                        m.returning = false;
                        m.provoked = false;
                        m.aggroHeroId = 0;
                        m.hp = m.maxHp;
                    }
                    else
                    {
                        if (!m.motor.IsMoving || Vector2.Distance(m.motor.Destination, m.homePos) > 0.5f)
                        {
                            map.SetMotorDestination(m.motor, m.homePos, BlueMainAlive(), RedMainAlive());
                        }
                        m.motor.Tick(dt, ResetMoveTuning(
                            m.moveSpeed * 1.45f,
                            18f,
                            24f,
                            480f,
                            90f));
                    }
                    continue;
                }

                if (!m.provoked)
                {
                    m.motor.Stop();
                    continue;
                }

                m.aggroTimeout -= dt;
                HeroState target = FindHeroById(m.aggroHeroId);
                bool invalidTarget = target == null || target.phase == LanePhase.Dead || m.aggroTimeout <= 0f;
                float distFromAnchor = Vector2.Distance(m.motor.Position, m.campAnchor);
                float targetDistFromAnchor = target != null ? Vector2.Distance(target.motor.Position, m.campAnchor) : 999f;

                float leashRadius = (m.archetype == MonsterArchetype.MajorSiege || m.archetype == MonsterArchetype.MajorProsperity)
                    ? 9.5f
                    : tuning.campLeashRadius;

                // Hard leash & no Dota lane-pulling: reset if monster or hero exceeds leash radius
                if (invalidTarget || distFromAnchor > leashRadius || targetDistFromAnchor > leashRadius + 1.2f)
                {
                    m.returning = true;
                    m.provoked = false;
                    m.aggroHeroId = 0;
                    m.slamWindupTimer = 0f;
                    m.attackWindingUp = false;
                    m.attackRecoverTimer = 0f;
                    continue;
                }

                float dToTarget = Vector2.Distance(m.motor.Position, target.motor.Position);
                if (dToTarget <= m.attackRange + LaneMap.UnitRadius + 0.15f)
                {
                    m.motor.Stop();
                    m.motor.TurnToward(target.motor.Position, ResetMoveTuning(turnRate: 420f), dt);
                    if (m.attackRecoverTimer > 0f) continue;

                    if (m.hasSlam && m.slamCooldown <= 0f)
                    {
                        m.slamCenter = target.motor.Position;
                        m.slamWindupTimer = m.slamWindupDuration;
                        m.slamCooldown = 6.5f;
                    }
                    else if (m.attackCooldown <= 0f)
                    {
                        m.attackWindingUp = true;
                        m.attackWindupTimer = m.attackWindupDuration;
                    }
                }
                else
                {
                    Vector2 safeChase = map.NearestWalkable(target.motor.Position, BlueMainAlive(), RedMainAlive());
                    if (Vector2.Distance(safeChase, m.campAnchor) > leashRadius)
                    {
                        safeChase = map.NearestWalkable(
                            m.campAnchor + (safeChase - m.campAnchor).normalized * (leashRadius - 0.5f),
                            BlueMainAlive(), RedMainAlive());
                    }
                    if (!m.motor.IsMoving || Vector2.Distance(m.motor.Destination, safeChase) > 0.6f)
                    {
                        map.SetMotorDestination(m.motor, safeChase, BlueMainAlive(), RedMainAlive());
                    }
                    m.motor.Tick(dt, ResetMoveTuning(
                        m.moveSpeed,
                        14f,
                        18f,
                        420f,
                        85f));
                }
            }
        }

        private void ExecuteMonsterSlam(MonsterState m)
        {
            float dmg = m.attackDamage * 1.65f;
            for (int i = 0; i < heroes.Count; i++)
            {
                HeroState h = heroes[i];
                if (h.phase == LanePhase.Dead) continue;
                if (Vector2.Distance(h.motor.Position, m.slamCenter) <= m.slamRadius)
                {
                    DealDamageToHero(h, dmg, isMagic: false, isTrueDamage: false,
                        attackerHeroId: 0,
                        attackerTeam: h.team == LaneTeam.Blue ? LaneTeam.Red : LaneTeam.Blue,
                        triggerMiravelWard: false, flags: DamageFlags.None);
                }
            }
        }

        private void TickRiverWanderer(MonsterState m, float dt)
        {
            if (m.provoked && m.aggroTimeout > 0f)
            {
                m.aggroTimeout -= dt;
                HeroState chaser = FindHeroById(m.lastAttackerHeroId);
                Vector2 awayDir = chaser != null
                    ? DirectionTo(chaser.motor.Position, m.motor.Position, Vector2.right)
                    : DirectionTo(m.campAnchor, m.motor.Position, Vector2.right);
                Vector2 desired = m.homePos + Vector2.ClampMagnitude((m.motor.Position + awayDir * 4.5f) - m.homePos, 11.5f);
                Vector2 fleeDest = map.NearestWalkable(desired, BlueMainAlive(), RedMainAlive());
                if (!m.motor.IsMoving || Vector2.Distance(m.motor.Destination, fleeDest) > 1.0f)
                {
                    map.SetMotorDestination(m.motor, fleeDest, BlueMainAlive(), RedMainAlive());
                }
                m.motor.Tick(dt, ResetMoveTuning(
                    m.moveSpeed,
                    16f,
                    20f,
                    480f,
                    80f));
                return;
            }

            // Peaceful wander inside own river half around anchor
            m.provoked = false;
            float phase = (matchTime * 0.55f + m.id * 1.7f);
            Vector2 patrol = map.NearestWalkable(m.homePos + new Vector2(Mathf.Cos(phase) * 3.8f, Mathf.Sin(phase) * 5.2f),
                BlueMainAlive(), RedMainAlive());
            if (!m.motor.IsMoving && Vector2.Distance(m.motor.Position, patrol) > 0.6f)
            {
                map.SetMotorDestination(m.motor, patrol, BlueMainAlive(), RedMainAlive());
            }
            m.motor.Tick(dt, ResetMoveTuning(
                m.moveSpeed * 0.65f,
                10f,
                14f,
                320f,
                85f));
        }

        private void DealDamageToMonster(MonsterState m, float rawDamage, bool isMagic, int attackerHeroId, bool isAoe = false, bool isOnHit = false)
        {
            if (m == null || m.hp <= 0f || rawDamage <= 0f) return;

            HeroState attacker = FindHeroById(attackerHeroId);
            float bonusFlat = 0f;
            if (attacker != null && attacker.HasPassive(ItemPassiveFlags.WoodlandMastery))
            {
                if (!m.woodlandMasteryIcdByHero.TryGetValue(attacker.id, out float lastTs) ||
                    matchTime - lastTs >= tuning.woodlandMasteryIcd)
                {
                    bonusFlat = Mathf.Clamp(m.maxHp * tuning.woodlandMasteryPctMaxHp,
                        tuning.woodlandMasteryMinDmg, tuning.woodlandMasteryMaxDmg);
                    m.woodlandMasteryIcdByHero[attacker.id] = matchTime;
                }
            }

            float pveMult = attacker != null ? (1f + GetTeamBlessingBonus(attacker.team).pveDmgBonus) : 1f;
            float moltenShred = ComputeTotalHeatShred(m.heatEntries);
            float baseRes = (m.isRiverWanderer ? 5f : 12f) - moltenShred;
            float mitigated = (rawDamage * pveMult + bonusFlat) * ResistanceFactor(baseRes);
            float actualDmg = Mathf.Min(m.hp, Mathf.Max(0f, mitigated));
            m.hp = Mathf.Max(0f, m.hp - actualDmg);
            if (attacker != null && actualDmg > 0f)
            {
                attacker.damageDealtTotal += actualDmg;
                attacker.telemetry.monsterDamageEffective += actualDmg;
            }

            if (attacker != null && attacker.phase != LanePhase.Dead)
            {
                m.provoked = true;
                m.returning = false;
                m.lastAttackerHeroId = attacker.id;
                m.aggroHeroId = attacker.id;
                m.aggroTimeout = m.isRiverWanderer ? 4.5f : 6.0f;

                if (attacker.HasPassive(ItemPassiveFlags.NaturesRemedy) && actualDmg > 0f)
                {
                    float vamp = actualDmg * tuning.naturesRemedyOmnivamp * (isAoe ? tuning.naturesRemedyAoeScale : 1f);
                    if (vamp > 0.05f) HealHero(attacker, vamp, HealSourceKind.AbilityOrItem);
                }

                if (isOnHit)
                {
                    if (!isMagic && attacker.lifesteal > 0f && actualDmg > 0f)
                    {
                        float lsHeal = actualDmg * attacker.lifesteal;
                        if (lsHeal > 0.05f) HealHero(attacker, lsHeal, HealSourceKind.AbilityOrItem, applyHealPower: false);
                    }
                    if (m.hp > 0f && attacker.HasPassive(ItemPassiveFlags.DragonfireAndMoltenEdge))
                    {
                        AddOrRefreshHeat(m.heatEntries, attacker.id);
                    }
                    if (m.hp > 0f && attacker.HasPassive(ItemPassiveFlags.CrescentStrike))
                    {
                        TriggerBananaCrescent(attacker, LaneTargetKind.Monster, m.id, m.motor.Position);
                    }
                }
            }

            if (m.hp <= 0f)
            {
                OnMonsterKilled(m, attacker);
            }
        }

        private void OnMonsterKilled(MonsterState m, HeroState killer)
        {
            if (m.archetype == MonsterArchetype.MajorSiege || m.archetype == MonsterArchetype.MajorProsperity)
            {
                HeroState resolvedKiller = killer ?? FindHeroById(m.lastAttackerHeroId);
                if (resolvedKiller != null) resolvedKiller.telemetry.epicMonsterKills++;
                LaneTeam claimTeam = resolvedKiller != null ? resolvedKiller.team : LaneTeam.Blue;
                OnMajorObjectiveMonsterKilled(m, claimTeam);
                return;
            }

            // Ordinary / Buff / River Wanderer monsters killed by Bomb Planter trigger Farming Explosions
            if (killer != null && killer.heroId == LaneHeroId.BombPlanter && !m.bombFarmExploded)
            {
                m.bombFarmExploded = true;
                EnqueueBombFarmingExplosion(killer, m.motor.Position, m.id);
            }

            if (killer != null && killer.phase != LanePhase.Dead)
            {
                if (killer.HasPassive(ItemPassiveFlags.NaturesRemedy))
                {
                    float killHeal = m.sizeTier == MonsterSizeTier.LargeOrBuff
                        ? 80f
                        : (m.sizeTier == MonsterSizeTier.Medium ? 45f : 22f);
                    HealHero(killer, killHeal, HealSourceKind.AbilityOrItem);
                }

                float gold = m.goldReward;
                float xp = m.xpReward;
                float farmGoldMult = 1f + GetTeamBlessingBonus(killer.team).farmGoldBonus;
                killer.monsterKills++;

                if (m.isRiverWanderer)
                {
                    if (killer.HasPassive(ItemPassiveFlags.Trailblazer))
                    {
                        gold *= 1f + tuning.trailblazerAdvBonus;
                        xp *= 1f + tuning.trailblazerAdvBonus;
                        killer.trailblazerTimer = tuning.trailblazerDuration;
                        RecalcHeroStats(killer, preserveHpRatio: true);
                    }
                    gold *= farmGoldMult;
                    AddGold(killer, gold);
                    GrantHeroXp(killer, xp);
                    riverShrines.Add(new RiverShrineState
                    {
                        id = AllocId(),
                        team = killer.team,
                        half = m.riverHalf,
                        pos = m.homePos,
                        timeLeft = tuning.riverShrineDuration,
                        radius = tuning.riverShrineVisionRadius,
                    });
                    PushEvent(LaneEventKind.MonsterSlain, killer.team, m.motor.Position, Vector2.up, 1.4f, gold, "River Wanderer");
                    TryScheduleNextRiverWanderer();
                    return;
                }

                // Ordinary / Buff Camp reward: Forester's Hatchet Bountiful Harvest vs Pathfinder +10% Adv Camp Bonus
                if (killer.HasPassive(ItemPassiveFlags.BountifulHarvest))
                {
                    float bonusMult = 1f + killer.hatchetMomentumStacks * tuning.hatchetMomentumStep * ComputeHatchetLaneSafeguard(killer);
                    gold *= bonusMult;
                    xp *= bonusMult;
                }
                else if (killer.HasPassive(ItemPassiveFlags.Trailblazer) &&
                    !string.IsNullOrEmpty(m.zone) &&
                    m.zone.StartsWith("Adv", StringComparison.OrdinalIgnoreCase))
                {
                    float advMult = 1f + tuning.trailblazerAdvBonus;
                    gold *= advMult;
                    xp *= advMult;
                }

                gold *= farmGoldMult;
                AddGold(killer, gold);
                GrantHeroXp(killer, xp);

                if (m.isBuff)
                {
                    if (m.archetype == MonsterArchetype.VitalityBuff) killer.vitalityBuffTimer = tuning.buffDurationSeconds;
                    else if (m.archetype == MonsterArchetype.WandererBuff) killer.wandererBuffTimer = tuning.buffDurationSeconds;
                    RecalcHeroStats(killer, preserveHpRatio: true);
                }
            }

            if (m.isRiverWanderer)
            {
                TryScheduleNextRiverWanderer();
                return;
            }

            // Check if entire camp is now cleared
            CampState camp = FindCampById(m.campId);
            if (camp != null)
            {
                bool anyAlive = false;
                for (int i = 0; i < camp.memberIds.Count; i++)
                {
                    int memberId = camp.memberIds[i];
                    if (memberId == m.id) continue;
                    MonsterState sibling = FindMonsterById(memberId);
                    if (sibling != null && sibling.hp > 0f)
                    {
                        anyAlive = true;
                        break;
                    }
                }
                if (!anyAlive)
                {
                    camp.alive = false;
                    camp.respawnTimer = camp.isBuff ? tuning.campBuffRespawn : tuning.campOrdinaryRespawn;

                    if (killer != null && killer.phase != LanePhase.Dead)
                    {
                        if (killer.HasPassive(ItemPassiveFlags.BountifulHarvest))
                        {
                            killer.hatchetMomentumStacks = Mathf.Min(tuning.hatchetMomentumMax, killer.hatchetMomentumStacks + 1);
                            killer.hatchetLastCampClearTime = matchTime;
                            killer.hatchetDecayAccum = 0f;
                        }
                        if (killer.HasPassive(ItemPassiveFlags.Trailblazer))
                        {
                            killer.trailblazerTimer = tuning.trailblazerDuration;
                            RecalcHeroStats(killer, preserveHpRatio: true);
                        }
                    }
                }
            }

            if (killer != null)
            {
                PushEvent(LaneEventKind.MonsterSlain, killer.team, m.motor.Position, Vector2.up, 1.2f, m.goldReward, m.campId);
            }
        }

        private MonsterState FindMonsterById(int id)
        {
            for (int i = 0; i < monsters.Count; i++)
            {
                if (monsters[i].id == id) return monsters[i];
            }
            return null;
        }

        private CampState FindCampById(string campId)
        {
            for (int i = 0; i < jungleCamps.Count; i++)
            {
                if (jungleCamps[i].campId == campId) return jungleCamps[i];
            }
            return null;
        }

        private float ComputeLanternSoftAbuseMult(HeroState h)
        {
            if (h == null) return 1f;
            PruneRecentLaneCs(h);
            float recentCs = h.recentPersonalLaneCsTimes.Count;
            if (recentCs <= tuning.lanternSoftCsGrace) return 1f;
            return Mathf.Max(0.15f, Mathf.Exp(-0.45f * (recentCs - tuning.lanternSoftCsGrace)));
        }

        private float ComputeHatchetLaneSafeguard(HeroState h)
        {
            if (h == null) return 1f;
            PruneRecentLaneCs(h);
            float recentCs = h.recentPersonalLaneCsTimes.Count;
            if (recentCs <= tuning.hatchetLaneCsGrace) return 1f;
            return Mathf.Max(0.20f, Mathf.Exp(-0.40f * (recentCs - tuning.hatchetLaneCsGrace)));
        }

        private void PruneRecentLaneCs(HeroState h)
        {
            if (h == null) return;
            float cutoff = matchTime - tuning.lanternSoftCsWindow;
            for (int i = h.recentPersonalLaneCsTimes.Count - 1; i >= 0; i--)
            {
                if (h.recentPersonalLaneCsTimes[i] < cutoff)
                {
                    h.recentPersonalLaneCsTimes.RemoveAt(i);
                }
            }
        }

        private void TryTriggerAlliedCompanionsLantern(HeroState killerHero, Vector2 deathPos)
        {
            if (killerHero == null || killerHero.HasPassive(ItemPassiveFlags.Companionship)) return;

            float radSq = tuning.lanternTriggerRadius * tuning.lanternTriggerRadius;
            for (int i = 0; i < heroes.Count; i++)
            {
                HeroState ally = heroes[i];
                if (ally.team != killerHero.team || ally.id == killerHero.id || ally.phase == LanePhase.Dead) continue;
                if (!ally.HasPassive(ItemPassiveFlags.Companionship)) continue;
                if (ally.lanternCharges < 1) continue;
                if ((ally.motor.Position - deathPos).sqrMagnitude > radSq) continue;

                ally.lanternCharges -= 1;
                float mult = ComputeLanternSoftAbuseMult(ally);
                AddGold(ally, tuning.lanternTriggerGold * mult);
            }
        }

        public int SpawnTestMonsterForPreview(
            Vector2 pos,
            MonsterArchetype archetype = MonsterArchetype.HeavySolo,
            bool isBuff = false,
            float hp = 600f,
            float gold = 75f,
            float xp = 120f,
            string campId = "TEST_CAMP",
            bool clearCampWithSingleMember = true)
        {
            CampState camp = null;
            if (archetype != MonsterArchetype.RiverWanderer)
            {
                camp = FindCampById(campId);
                if (camp == null)
                {
                    camp = new CampState
                    {
                        campId = campId,
                        zone = "Safe",
                        archetypeStr = archetype.ToString(),
                        anchor = pos,
                        clearRadius = 4.2f,
                        isBuff = isBuff,
                        primaryArchetype = archetype,
                        alive = true,
                        initialSpawnDone = true,
                    };
                    jungleCamps.Add(camp);
                }
                else if (clearCampWithSingleMember)
                {
                    camp.memberIds.Clear();
                    camp.alive = true;
                }
            }

            MonsterState m = SpawnMonsterInternal(
                camp,
                archetype,
                archetype == MonsterArchetype.SmallPack ? MonsterSizeTier.Small : MonsterSizeTier.LargeOrBuff,
                isBuff,
                pos,
                hp,
                dmg: archetype == MonsterArchetype.RiverWanderer ? 0f : 26f,
                range: 1.65f,
                speed: 2.0f,
                radius: 0.50f,
                gold: gold,
                xp: xp,
                hasSlam: false);
            return m.id;
        }

        public float GetSiegeBuffTimer(LaneTeam team) =>
            team == LaneTeam.Blue ? blueSiegeBuffTimer : redSiegeBuffTimer;

        private void OnMajorObjectiveMonsterKilled(MonsterState m, LaneTeam claimTeam)
        {
            for (int i = 0; i < majorObjectives.Count; i++)
            {
                MajorObjectiveState obj = majorObjectives[i];
                if (obj.phase != MajorObjectivePhase.Alive || obj.monsterId != m.id) continue;

                EnsureUpcomingBlessingRolled(obj);
                // Stage 3 Kill-vs-Capture separation:
                // 1) Monster Kill immediately awards teamwide Gold + XP to claimTeam.
                // 2) Pit transitions to 99% Capture state so either team can win the announced Blessing.
                float killGold = obj.kind == MajorObjectiveKind.Siege ? tuning.siegeKillGold : tuning.prosperityTeamGold;
                float killXp = obj.kind == MajorObjectiveKind.Siege ? tuning.siegeKillXp : tuning.prosperityTeamXp;
                for (int hi = 0; hi < heroes.Count; hi++)
                {
                    if (heroes[hi].team != claimTeam) continue;
                    AddGold(heroes[hi], killGold);
                    GrantHeroXp(heroes[hi], killXp);
                }

                obj.phase = MajorObjectivePhase.Capturing;
                obj.monsterId = 0;
                obj.lastClaimTeam = (int)claimTeam;
                obj.captureProgress = claimTeam == LaneTeam.Blue ? tuning.objectiveCaptureClaim : -tuning.objectiveCaptureClaim;
                obj.secureTimer = 0f;
                obj.abandonTimer = 0f;
                obj.contested = false;
                obj.rewardGranted = false;
                obj.controllingTeam = -1;

                string label = obj.kind == MajorObjectiveKind.Siege ? "Siege" : "Prosperity";
                string bName = LaneObjectiveBlessings.TryGet(obj.upcomingBlessingId, out ObjectiveBlessingDef bDef)
                    ? bDef.name
                    : "Blessing";
                PushEvent(LaneEventKind.MajorObjectiveKilled, claimTeam, obj.pos, Vector2.up, obj.radius, obj.captureProgress, $"{label} Slain (+{Mathf.RoundToInt(killGold)}g)");
                bannerText = $"{claimTeam} Slew {label} (+{Mathf.RoundToInt(killGold)}g/{Mathf.RoundToInt(killXp)} XP) — Capture Pit for {bName}!";
                bannerTimer = 3.5f;
                break;
            }
        }

        private void SpawnMajorObjectiveMonster(MajorObjectiveState obj)
        {
            EnsureUpcomingBlessingRolled(obj);
            TryAnnounceUpcomingBlessing(obj);
            float mins = Mathf.Max(0f, matchTime / 60f);
            bool isSiege = obj.kind == MajorObjectiveKind.Siege;
            float hp = isSiege ? (4200f + 120f * mins) : (2600f + 80f * mins);
            float dmg = isSiege ? 82f : 58f;
            LaneBalanceProfile bp = tuning.balanceProfile;
            if (bp != null && bp.useMonsterTimeScaling)
            {
                float objMins = Mathf.Max(0f, (matchTime - 600f) / 60f);
                dmg *= 1f + bp.majorObjDmgGrowthPerMin * objMins;
            }
            float rad = isSiege ? 1.15f : 1.05f;
            Vector2 safe = map.NearestWalkable(obj.pos, BlueMainAlive(), RedMainAlive());

            var m = new MonsterState
            {
                id = AllocId(),
                campId = obj.id,
                zone = "Objective",
                archetype = isSiege ? MonsterArchetype.MajorSiege : MonsterArchetype.MajorProsperity,
                sizeTier = MonsterSizeTier.LargeOrBuff,
                isBuff = false,
                isRiverWanderer = false,
                campAnchor = safe,
                homePos = safe,
                motor = new MovementMotor(safe, isSiege ? 225f : 45f),
                hp = hp,
                maxHp = hp,
                attackDamage = dmg,
                attackRange = 2.15f,
                moveSpeed = 1.95f,
                radius = rad,
                goldReward = 0f,
                xpReward = 0f,
                hasSlam = true,
                slamRadius = 3.4f,
                slamCooldown = 4.5f,
            };
            monsters.Add(m);
            obj.phase = MajorObjectivePhase.Alive;
            obj.monsterId = m.id;
            obj.captureProgress = 0f;
            obj.secureTimer = 0f;
            obj.abandonTimer = 0f;
            obj.respawnTimer = 0f;
            obj.contested = false;
            obj.controllingTeam = -1;
            obj.lastClaimTeam = -1;
            obj.rewardGranted = false;

            string label = isSiege ? "Siege" : "Prosperity";
            PushEvent(LaneEventKind.MajorObjectiveSpawned, LaneTeam.Blue, obj.pos, Vector2.up, obj.radius, obj.upcomingBlessingId, label);
        }

        private void TickMajorObjectives(float dt)
        {
            if (blueSiegeBuffTimer > 0f)
            {
                blueSiegeBuffTimer = Mathf.Max(0f, blueSiegeBuffTimer - dt);
                if (blueSiegeBuffTimer <= 0f) ClearSiegeMinionBuff(LaneTeam.Blue);
            }
            if (redSiegeBuffTimer > 0f)
            {
                redSiegeBuffTimer = Mathf.Max(0f, redSiegeBuffTimer - dt);
                if (redSiegeBuffTimer <= 0f) ClearSiegeMinionBuff(LaneTeam.Red);
            }

            if (!tuning.isStandardMode) return;

            for (int i = 0; i < majorObjectives.Count; i++)
            {
                MajorObjectiveState obj = majorObjectives[i];
                EnsureUpcomingBlessingRolled(obj);
                if (obj.phase == MajorObjectivePhase.WaitingInitialSpawn)
                {
                    if (!obj.blessingAnnounced && matchTime >= obj.initialSpawnTime - 45f)
                    {
                        TryAnnounceUpcomingBlessing(obj);
                    }
                    if (matchTime >= obj.initialSpawnTime)
                    {
                        SpawnMajorObjectiveMonster(obj);
                    }
                    continue;
                }

                if (obj.phase == MajorObjectivePhase.Respawning)
                {
                    obj.respawnTimer -= dt;
                    if (!obj.blessingAnnounced && obj.respawnTimer <= 45f)
                    {
                        TryAnnounceUpcomingBlessing(obj);
                    }
                    if (obj.respawnTimer <= 0f)
                    {
                        obj.respawnTimer = 0f;
                        SpawnMajorObjectiveMonster(obj);
                    }
                    continue;
                }

                if (obj.phase != MajorObjectivePhase.Capturing) continue;

                // Only living player-controlled or bot heroes inside the capture ring count (no minions, decoys, wards, dead heroes)
                int blueCount = 0;
                int redCount = 0;
                float rSq = obj.radius * obj.radius;
                for (int hi = 0; hi < heroes.Count; hi++)
                {
                    HeroState h = heroes[hi];
                    if (h.phase == LanePhase.Dead || h.hp <= 0f || h.respawnTimer > 0f) continue;
                    if ((h.motor.Position - obj.pos).sqrMagnitude <= rSq)
                    {
                        if (h.team == LaneTeam.Blue) blueCount++;
                        else redCount++;
                    }
                }

                if (blueCount > 0 && redCount > 0)
                {
                    // Approved binary contesting: 1vN still freezes progress completely and resets final secure
                    obj.contested = true;
                    obj.controllingTeam = -1;
                    obj.secureTimer = 0f;
                }
                else if (blueCount == 0 && redCount == 0)
                {
                    obj.contested = false;
                    obj.controllingTeam = -1;
                    obj.secureTimer = 0f;
                    obj.abandonTimer += dt;
                    if (obj.abandonTimer >= tuning.objectiveAbandonTimeout)
                    {
                        obj.phase = MajorObjectivePhase.Respawning;
                        obj.respawnTimer = obj.respawnSeconds;
                        obj.captureProgress = 0f;
                        obj.spawnOrdinal++;
                        obj.lastBlessingId = obj.upcomingBlessingId;
                        obj.upcomingBlessingId = LaneObjectiveBlessings.RollNextBlessingId(obj.kind, MatchSeed, obj.spawnOrdinal, obj.lastBlessingId);
                        obj.blessingAnnounced = false;
                    }
                }
                else
                {
                    obj.contested = false;
                    obj.abandonTimer = 0f;
                    LaneTeam ctrl = blueCount > 0 ? LaneTeam.Blue : LaneTeam.Red;
                    obj.controllingTeam = (int)ctrl;

                    float targetClaim = tuning.objectiveCaptureClaim;
                    float rate = (2f * targetClaim) / Mathf.Max(1f, tuning.objectiveReversalSeconds);

                    if (ctrl == LaneTeam.Blue)
                    {
                        if (obj.captureProgress < targetClaim - 0.0001f)
                        {
                            obj.captureProgress = Mathf.Min(targetClaim, obj.captureProgress + rate * dt);
                            obj.secureTimer = 0f;
                        }
                        else
                        {
                            obj.captureProgress = targetClaim;
                            obj.secureTimer += dt;
                            if (obj.secureTimer >= tuning.objectiveFinalSecureSeconds)
                            {
                                CompleteMajorObjectiveCapture(obj, LaneTeam.Blue);
                            }
                        }
                    }
                    else
                    {
                        if (obj.captureProgress > -targetClaim + 0.0001f)
                        {
                            obj.captureProgress = Mathf.Max(-targetClaim, obj.captureProgress - rate * dt);
                            obj.secureTimer = 0f;
                        }
                        else
                        {
                            obj.captureProgress = -targetClaim;
                            obj.secureTimer += dt;
                            if (obj.secureTimer >= tuning.objectiveFinalSecureSeconds)
                            {
                                CompleteMajorObjectiveCapture(obj, LaneTeam.Red);
                            }
                        }
                    }
                }
            }
        }

        private void CompleteMajorObjectiveCapture(MajorObjectiveState obj, LaneTeam winner)
        {
            if (obj.phase != MajorObjectivePhase.Capturing || obj.rewardGranted) return;

            EnsureUpcomingBlessingRolled(obj);
            int blessingId = obj.upcomingBlessingId;
            bool hasDef = LaneObjectiveBlessings.TryGet(blessingId, out ObjectiveBlessingDef bDef);
            string bName = hasDef ? bDef.name : "Blessing";
            string bDesc = hasDef ? bDef.shortDesc : string.Empty;

            obj.rewardGranted = true;
            obj.phase = MajorObjectivePhase.Respawning;
            obj.respawnTimer = obj.respawnSeconds;
            obj.captureProgress = winner == LaneTeam.Blue ? 1f : -1f;
            obj.secureTimer = 0f;
            obj.contested = false;
            obj.controllingTeam = (int)winner;

            if (obj.kind == MajorObjectiveKind.Prosperity)
            {
                if (winner == LaneTeam.Blue)
                {
                    BlueProsperityCaptures++;
                    if (blessingId > 0) blueProsperityBlessings.Add(blessingId);
                }
                else
                {
                    RedProsperityCaptures++;
                    if (blessingId > 0) redProsperityBlessings.Add(blessingId);
                }
                RefreshTeamBlessingCache();
                for (int i = 0; i < heroes.Count; i++)
                {
                    if (heroes[i].team != winner) continue;
                    heroes[i].objectivesCaptured++;
                    heroes[i].telemetry.epicMonsterCaptures++;
                    RecalcHeroStats(heroes[i], preserveHpRatio: true);
                }
                bannerText = $"{winner} Captured PROSPERITY BLESSING: {bName} ({bDesc})!";
            }
            else
            {
                if (winner == LaneTeam.Blue)
                {
                    BlueSiegeCaptures++;
                    blueSiegeBuffTimer = tuning.siegeBuffDuration;
                    blueSiegeBlessingId = blessingId;
                }
                else
                {
                    RedSiegeCaptures++;
                    redSiegeBuffTimer = tuning.siegeBuffDuration;
                    redSiegeBlessingId = blessingId;
                }
                RefreshTeamBlessingCache();
                TeamBlessingBonus siegeBless = GetTeamBlessingBonus(winner);
                float siegeHpScale = tuning.siegeMinionHpMult * (1f + siegeBless.minionHpBonus);
                for (int i = 0; i < heroes.Count; i++)
                {
                    if (heroes[i].team != winner) continue;
                    heroes[i].objectivesCaptured++;
                    heroes[i].telemetry.epicMonsterCaptures++;
                    RecalcHeroStats(heroes[i], preserveHpRatio: true);
                }

                for (int i = 0; i < minions.Count; i++)
                {
                    MinionState ms = minions[i];
                    if (ms.team == winner && ms.hp > 0f && !ms.siegeEmpowered)
                    {
                        ms.siegeEmpowered = true;
                        ms.maxHp *= siegeHpScale;
                        ms.hp *= siegeHpScale;
                    }
                }
                bannerText = $"{winner} Captured SIEGE BLESSING: {bName} ({bDesc}, {Mathf.RoundToInt(tuning.siegeBuffDuration)}s)!";
            }

            // Prepare next respawn's pre-announced blessing
            obj.spawnOrdinal++;
            obj.lastBlessingId = blessingId;
            obj.upcomingBlessingId = LaneObjectiveBlessings.RollNextBlessingId(obj.kind, MatchSeed, obj.spawnOrdinal, obj.lastBlessingId);
            obj.blessingAnnounced = false;

            bannerTimer = 4.2f;
            PushEvent(LaneEventKind.ObjectiveBlessingClaimed, winner, obj.pos, Vector2.up, obj.radius, blessingId, bName);
            PushEvent(LaneEventKind.MajorObjectiveCaptured, winner, obj.pos, Vector2.up, obj.radius,
                obj.kind == MajorObjectiveKind.Siege ? 1f : 0f, bName);
        }

        private void ClearSiegeMinionBuff(LaneTeam team)
        {
            if (team == LaneTeam.Blue) blueSiegeBlessingId = 0;
            else redSiegeBlessingId = 0;
            RefreshTeamBlessingCache();
            for (int i = 0; i < heroes.Count; i++)
            {
                if (heroes[i].team == team)
                {
                    RecalcHeroStats(heroes[i], preserveHpRatio: true);
                }
            }
            for (int i = 0; i < minions.Count; i++)
            {
                MinionState ms = minions[i];
                if (ms.team == team && ms.siegeEmpowered)
                {
                    ms.siegeEmpowered = false;
                }
            }
        }

        private void PopulateMajorObjectiveSnapshots(List<MajorObjectiveSnap> dst)
        {
            dst.Clear();
            for (int i = 0; i < majorObjectives.Count; i++)
            {
                MajorObjectiveState obj = majorObjectives[i];
                EnsureUpcomingBlessingRolled(obj);
                LaneObjectiveBlessings.TryGet(obj.upcomingBlessingId, out ObjectiveBlessingDef bDef);
                MonsterState boss = obj.monsterId > 0 ? FindMonsterById(obj.monsterId) : null;
                dst.Add(new MajorObjectiveSnap
                {
                    id = obj.id,
                    kind = obj.kind,
                    x = obj.pos.x,
                    y = obj.pos.y,
                    radius = obj.radius,
                    phase = obj.phase,
                    captureProgress = obj.captureProgress,
                    secureProgress = tuning.objectiveFinalSecureSeconds > 0.01f
                        ? Mathf.Clamp01(obj.secureTimer / tuning.objectiveFinalSecureSeconds)
                        : 1f,
                    contested = obj.contested,
                    controllingTeam = obj.controllingTeam,
                    lastClaimTeam = obj.lastClaimTeam,
                    respawnTimer = Mathf.Max(0f, obj.respawnTimer),
                    monsterId = obj.monsterId,
                    monsterHp = boss != null ? boss.hp : 0f,
                    monsterMaxHp = boss != null ? boss.maxHp : 0f,
                    upcomingBlessingId = obj.upcomingBlessingId,
                    upcomingBlessingName = bDef.name ?? string.Empty,
                    upcomingBlessingShortDesc = bDef.shortDesc ?? string.Empty,
                    pitVisibleToBlue = !tuning.isStandardMode || IsPointVisibleToTeam(LaneTeam.Blue, obj.pos, false, -1, false),
                    pitVisibleToRed = !tuning.isStandardMode || IsPointVisibleToTeam(LaneTeam.Red, obj.pos, false, -1, false),
                });
            }
        }

        public int ForceSpawnMajorObjectiveForTest(MajorObjectiveKind kind)
        {
            for (int i = 0; i < majorObjectives.Count; i++)
            {
                MajorObjectiveState obj = majorObjectives[i];
                if (obj.kind != kind) continue;
                if (obj.monsterId > 0)
                {
                    monsters.RemoveAll(m => m.id == obj.monsterId);
                    obj.monsterId = 0;
                }
                SpawnMajorObjectiveMonster(obj);
                return obj.monsterId;
            }
            return 0;
        }

        public void DealDirectMonsterDamageForTest(int monsterId, int attackerHeroId, float damage)
        {
            MonsterState m = FindMonsterById(monsterId);
            if (m != null) DealDamageToMonster(m, damage, isMagic: false, attackerHeroId: attackerHeroId);
        }

        public void TeleportHeroForTest(int heroId, Vector2 pos)
        {
            HeroState h = FindHeroById(heroId);
            if (h == null) return;
            Vector2 safe = map.NearestWalkable(pos, BlueMainAlive(), RedMainAlive());
            h.motor = new MovementMotor(safe, h.motor.HeadingDegrees);
            h.prevMotorPos = safe;
            h.motor.Stop();
        }

        public void KillHeroForTest(int heroId)
        {
            HeroState h = FindHeroById(heroId);
            if (h != null && h.phase != LanePhase.Dead)
            {
                h.hp = 0f;
                h.phase = LanePhase.Dead;
                h.respawnTimer = 25f;
                h.motor.Stop();
            }
        }
    }
}
