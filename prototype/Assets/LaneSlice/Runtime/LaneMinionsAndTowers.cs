using System.Collections.Generic;
using Moba.MovementLab;
using UnityEngine;

namespace Moba.LaneSlice
{
    public sealed partial class LaneMatch
    {
        private Dictionary<(string, LaneTeam), Vector2[]> cachedLaneWaypoints;

        private Vector2[] GetLaneWaypoints(string laneId, LaneTeam team)
        {
            if (map.SylvanData == null || map.SylvanData.lanes == null || map.SylvanData.lanes.Length == 0)
            {
                return null;
            }
            if (cachedLaneWaypoints == null)
            {
                cachedLaneWaypoints = new Dictionary<(string, LaneTeam), Vector2[]>();
            }
            var key = (laneId ?? "Mid", team);
            if (cachedLaneWaypoints.TryGetValue(key, out Vector2[] cached)) return cached;

            LanePolylineDto match = map.SylvanData.lanes[0];
            for (int i = 0; i < map.SylvanData.lanes.Length; i++)
            {
                if (string.Equals(map.SylvanData.lanes[i].name, laneId, System.StringComparison.OrdinalIgnoreCase))
                {
                    match = map.SylvanData.lanes[i];
                    break;
                }
            }
            if (match.pts == null || match.pts.Length < 2)
            {
                cachedLaneWaypoints[key] = null;
                return null;
            }

            var wps = new Vector2[match.pts.Length];
            for (int i = 0; i < match.pts.Length; i++) wps[i] = match.pts[i].ToVec2();
            Vector2 ownSpawn = map.SpawnPos(team);
            if (Vector2.Distance(wps[0], ownSpawn) > Vector2.Distance(wps[wps.Length - 1], ownSpawn))
            {
                System.Array.Reverse(wps);
            }
            cachedLaneWaypoints[key] = wps;
            return wps;
        }

        private void TickWaveSpawns(float dt)
        {
            if (tuning.isStandardMode && matchTime < 0f) return;
            nextWaveTimer -= dt;
            if (nextWaveTimer > 0f) return;

            nextWaveTimer = tuning.waveInterval;
            waveNumber++;
            SpawnWaveForTeam(LaneTeam.Blue);
            SpawnWaveForTeam(LaneTeam.Red);
        }

        private void SpawnWaveForTeam(LaneTeam team)
        {
            if (!tuning.isStandardMode || map.SylvanData == null || map.SylvanData.lanes == null || map.SylvanData.lanes.Length == 0)
            {
                Vector2 basePos = map.SpawnPos(team);
                float forward = team == LaneTeam.Blue ? 1f : -1f;
                float heading = team == LaneTeam.Blue ? 90f : 270f;

                for (int i = 0; i < tuning.meleeCreepsPerWave; i++)
                {
                    float zOff = (i - 1) * 0.9f;
                    Vector2 p = map.NearestWalkable(basePos + new Vector2(forward * 1.4f, zOff), BlueMainAlive(), RedMainAlive());
                    minions.Add(new MinionState
                    {
                        id = AllocId(),
                        team = team,
                        ranged = false,
                        kind = MinionKind.Melee,
                        laneId = "Mid",
                        motor = new MovementMotor(p, heading),
                        hp = tuning.minionMaxHpMelee,
                        maxHp = tuning.minionMaxHpMelee,
                    });
                }

                for (int i = 0; i < tuning.rangedCreepsPerWave; i++)
                {
                    float zOff = 0f;
                    Vector2 p = map.NearestWalkable(basePos + new Vector2(forward * 0.3f, zOff), BlueMainAlive(), RedMainAlive());
                    minions.Add(new MinionState
                    {
                        id = AllocId(),
                        team = team,
                        ranged = true,
                        kind = MinionKind.Ranged,
                        laneId = "Mid",
                        motor = new MovementMotor(p, heading),
                        hp = tuning.minionMaxHpRanged,
                        maxHp = tuning.minionMaxHpRanged,
                    });
                }
                return;
            }

            bool spawnCatapult = tuning.catapultEveryNWaves > 0 &&
                                 waveNumber >= tuning.catapultEveryNWaves &&
                                 (waveNumber % tuning.catapultEveryNWaves) == 0;

            for (int li = 0; li < map.SylvanData.lanes.Length; li++)
            {
                string laneName = map.SylvanData.lanes[li].name ?? "Mid";
                Vector2[] wps = GetLaneWaypoints(laneName, team);
                int raxWpIdx = 0;
                Vector2 spawnAnchor = map.SpawnPos(team);
                Vector2 fwdDir = team == LaneTeam.Blue ? Vector2.right : Vector2.left;
                if (wps != null && wps.Length >= 2)
                {
                    Vector2 raxPos = wps[0];
                    for (int tIdx = 0; tIdx < towers.Count; tIdx++)
                    {
                        if (towers[tIdx].team == team && towers[tIdx].structureKind == LaneStructureKind.Barracks && towers[tIdx].laneId == laneName)
                        {
                            raxPos = towers[tIdx].pos;
                            break;
                        }
                    }
                    float bestD = float.MaxValue;
                    for (int wIdx = 0; wIdx < wps.Length - 1; wIdx++)
                    {
                        float d = (wps[wIdx] - raxPos).sqrMagnitude;
                        if (d < bestD)
                        {
                            bestD = d;
                            raxWpIdx = wIdx;
                        }
                    }
                    int nextWp = Mathf.Min(wps.Length - 1, raxWpIdx + 1);
                    fwdDir = DirectionTo(wps[raxWpIdx], wps[nextWp], fwdDir);
                    spawnAnchor = wps[raxWpIdx] + fwdDir * 2.1f;
                }
                int initialWpIdx = (wps != null && wps.Length >= 2) ? Mathf.Min(wps.Length - 1, raxWpIdx + 1) : 1;
                Vector2 sideDir = new Vector2(-fwdDir.y, fwdDir.x);
                float heading = AngleDegrees(fwdDir);
                bool empowered = IsEnemyBarracksDownForLane(team, laneName);
                bool siegeEmpowered = GetSiegeBuffTimer(team) > 0f;
                float hpMult = (empowered ? tuning.barrackEmpoweredHpMult : 1f) * (siegeEmpowered ? tuning.siegeMinionHpMult : 1f);

                for (int i = 0; i < tuning.meleeCreepsPerWave; i++)
                {
                    float sideOff = (i - (tuning.meleeCreepsPerWave - 1) * 0.5f) * 0.95f;
                    Vector2 p = map.NearestWalkable(spawnAnchor + fwdDir * 1.4f + sideDir * sideOff, BlueMainAlive(), RedMainAlive());
                    float mHp = tuning.minionMaxHpMelee * hpMult;
                    minions.Add(new MinionState
                    {
                        id = AllocId(),
                        team = team,
                        ranged = false,
                        kind = MinionKind.Melee,
                        laneId = laneName,
                        waypointIndex = initialWpIdx,
                        empowered = empowered,
                        siegeEmpowered = siegeEmpowered,
                        motor = new MovementMotor(p, heading),
                        hp = mHp,
                        maxHp = mHp,
                    });
                }

                for (int i = 0; i < tuning.rangedCreepsPerWave; i++)
                {
                    float sideOff = (i - (tuning.rangedCreepsPerWave - 1) * 0.5f) * 1.05f;
                    Vector2 p = map.NearestWalkable(spawnAnchor - fwdDir * 0.6f + sideDir * sideOff, BlueMainAlive(), RedMainAlive());
                    float rHp = tuning.minionMaxHpRanged * hpMult;
                    minions.Add(new MinionState
                    {
                        id = AllocId(),
                        team = team,
                        ranged = true,
                        kind = MinionKind.Ranged,
                        laneId = laneName,
                        waypointIndex = initialWpIdx,
                        empowered = empowered,
                        siegeEmpowered = siegeEmpowered,
                        motor = new MovementMotor(p, heading),
                        hp = rHp,
                        maxHp = rHp,
                    });
                }

                if (spawnCatapult)
                {
                    Vector2 p = map.NearestWalkable(spawnAnchor - fwdDir * 1.6f, BlueMainAlive(), RedMainAlive());
                    float cHp = tuning.minionMaxHpCatapult * hpMult;
                    minions.Add(new MinionState
                    {
                        id = AllocId(),
                        team = team,
                        ranged = true,
                        kind = MinionKind.Catapult,
                        laneId = laneName,
                        waypointIndex = initialWpIdx,
                        empowered = empowered,
                        siegeEmpowered = siegeEmpowered,
                        motor = new MovementMotor(p, heading),
                        hp = cHp,
                        maxHp = cHp,
                    });
                }
            }
        }

        private void SpawnLuisOrb(HeroState luis)
        {
            int activeCount = 0;
            for (int i = 0; i < orbs.Count; i++)
            {
                if (orbs[i].ownerHeroId == luis.id) activeCount++;
            }
            if (activeCount >= 2) return;

            float towardCenter = luis.team == LaneTeam.Blue ? 3.2f : -3.2f;
            float zOffset = ((orbs.Count + tickCount) % 2 == 0) ? 1.4f : -1.4f;
            Vector2 spawnPos = map.NearestWalkable(
                new Vector2(Mathf.Clamp(luis.motor.Position.x + towardCenter, -9.5f, 9.5f), zOffset),
                BlueMainAlive(), RedMainAlive());

            orbs.Add(new OrbState
            {
                id = AllocId(),
                ownerTeam = luis.team,
                ownerHeroId = luis.id,
                pos = spawnPos,
                timeLeft = tuning.luisOrbDuration,
                duration = tuning.luisOrbDuration,
            });
            PushEvent(LaneEventKind.LuisOrbSpawn, luis.team, spawnPos, Vector2.up, tuning.luisOrbPickupRadius, 0f, string.Empty);
        }

        private void TickOrbs(float dt)
        {
            for (int i = orbs.Count - 1; i >= 0; i--)
            {
                OrbState o = orbs[i];
                o.timeLeft -= dt;
                if (o.timeLeft <= 0f)
                {
                    orbs.RemoveAt(i);
                    continue;
                }

                HeroState owner = GetHero(o.ownerTeam);
                HeroState enemy = GetEnemyHero(o.ownerTeam);

                bool ownerTouched = owner.phase != LanePhase.Dead &&
                    Vector2.Distance(owner.motor.Position, o.pos) <= tuning.luisOrbPickupRadius;
                bool enemyTouched = enemy.phase != LanePhase.Dead &&
                    Vector2.Distance(enemy.motor.Position, o.pos) <= tuning.luisOrbPickupRadius;

                if (ownerTouched && (!enemyTouched ||
                    Vector2.Distance(owner.motor.Position, o.pos) <= Vector2.Distance(enemy.motor.Position, o.pos)))
                {
                    TriggerLuisOrbPulse(owner, o);
                    orbs.RemoveAt(i);
                }
                else if (enemyTouched)
                {
                    PushEvent(LaneEventKind.LuisOrbDeny, enemy.team, o.pos, Vector2.up, 1.0f, 0f, "DENIED");
                    orbs.RemoveAt(i);
                }
            }
        }

        private void TriggerLuisOrbPulse(HeroState luis, OrbState orb)
        {
            int rankQ = Mathf.Max(1, luis.rankQ);
            float rawHeal = tuning.luisOrbHealFormula.Evaluate(rankQ, 0f) * luis.healPower;
            float dmg = tuning.luisOrbDamageFormula.Evaluate(rankQ, 0f) * luis.healPower;
            float r = tuning.luisOrbPulseRadiusFormula.Evaluate(rankQ, luis.intelligence);

            if (luis.phase != LanePhase.Dead && Vector2.Distance(luis.motor.Position, orb.pos) <= r + 0.5f)
            {
                HealHero(luis, rawHeal);
            }
            for (int i = 0; i < minions.Count; i++)
            {
                MinionState m = minions[i];
                if (m.hp <= 0f || Vector2.Distance(m.motor.Position, orb.pos) > r + 0.35f) continue;
                if (m.team == luis.team)
                {
                    m.hp = Mathf.Min(m.maxHp, m.hp + rawHeal * 0.65f * m.healReceivedMult);
                }
                else
                {
                    DealDamageToMinion(m, dmg, true, luis.id, luis.team);
                }
            }
            HeroState enemy = GetEnemyHero(luis.team);
            if (enemy.phase != LanePhase.Dead && Vector2.Distance(enemy.motor.Position, orb.pos) <= r + 0.5f)
            {
                DealDamageToHero(enemy, dmg, true, false, luis.id, luis.team);
            }
            for (int i = 0; i < illusions.Count; i++)
            {
                if (illusions[i].team != luis.team && Vector2.Distance(illusions[i].motor.Position, orb.pos) <= r + 0.45f)
                {
                    DealDamageToIllusion(illusions[i], dmg, true, luis.id, luis.team);
                }
            }

            PushEvent(LaneEventKind.LuisOrbPulse, luis.team, orb.pos, Vector2.up, r, rawHeal, $"+{Mathf.RoundToInt(rawHeal)}");
        }

        private void TickZones(float dt)
        {
            for (int i = zones.Count - 1; i >= 0; i--)
            {
                ZoneState z = zones[i];
                z.elapsed += dt;
                if (z.elapsed >= z.duration)
                {
                    zones.RemoveAt(i);
                }
            }
        }

        private void ReapplyActiveZonesOnHero(HeroState h)
        {
            for (int i = 0; i < zones.Count; i++)
            {
                ZoneState z = zones[i];
                if (Vector2.Distance(h.motor.Position, z.pos) > z.radius + 0.4f) continue;

                HeroState owner = GetHero(z.team);
                float bonusHealPower = Mathf.Max(0f, owner.healPower - 1.0f);
                float intensity = Mathf.Clamp01(z.elapsed / Mathf.Max(0.25f, z.duration));
                if (h.team == z.team)
                {
                    float maxHealAmp = tuning.luisRHealAmpFormula.Evaluate(z.rankR, bonusHealPower);
                    h.healReceivedMult = Mathf.Max(h.healReceivedMult, 1f + maxHealAmp * intensity);
                }
                else
                {
                    float maxVuln = tuning.luisRVulnFormula.Evaluate(z.rankR, bonusHealPower);
                    h.damageTakenMult = Mathf.Max(h.damageTakenMult, 1f + maxVuln * intensity);
                    if (!IsCcImmune(h))
                    {
                        float slow = (tuning.luisRMaxSlow + 0.06f * Mathf.Max(0, z.rankR - 1)) * intensity;
                        h.slowAmount = Mathf.Max(h.slowAmount, slow);
                        h.slowTimer = Mathf.Max(h.slowTimer, 0.15f);
                    }
                }
            }
        }

        private void TickIllusions(float dt)
        {
            for (int i = illusions.Count - 1; i >= 0; i--)
            {
                IllusionState ill = illusions[i];
                ill.timeLeft -= dt;
                if (ill.timeLeft <= 0f || ill.hp <= 0f)
                {
                    illusions.RemoveAt(i);
                    continue;
                }
                if (ill.laserStackTimer > 0f)
                {
                    ill.laserStackTimer -= dt;
                    if (ill.laserStackTimer <= 0f) ill.laserStacks = 0;
                }

                if (!ill.isLaserDecoy)
                {
                    if (ill.motor.IsMoving && Vector2.Distance(ill.motor.Position, ill.dest) > 0.12f)
                    {
                        ill.motor.Tick(dt, new MovementTuning
                        {
                            MaxSpeed = Mathf.Max(0.8f, ill.moveSpeed > 0f ? ill.moveSpeed : tuning.luisSpeed),
                            Acceleration = 26f,
                            Deceleration = 32f,
                            TurnRate = tuning.luisTurnRate,
                            TurnSlowdownAngle = 90f,
                        });
                        if (!ill.motor.IsMoving || Vector2.Distance(ill.motor.Position, ill.dest) <= 0.12f)
                        {
                            ill.motor.Stop();
                        }
                    }
                    else if (ill.motor.Speed > 0f || ill.motor.IsMoving)
                    {
                        ill.motor.Stop();
                    }
                }
            }
        }

        private void TickMinions(float dt)
        {
            for (int i = minions.Count - 1; i >= 0; i--)
            {
                MinionState m = minions[i];
                if (m.hp <= 0f)
                {
                    minions.RemoveAt(i);
                    continue;
                }

                if (m.stunTimer > 0f) m.stunTimer = Mathf.Max(0f, m.stunTimer - dt);
                if (m.slowTimer > 0f)
                {
                    m.laserSlowElapsed += dt;
                    m.slowTimer = Mathf.Max(0f, m.slowTimer - dt);
                    if (m.slowTimer <= 0f)
                    {
                        m.slowAmount = 0f;
                        m.laserSlowOverlapCount = 0;
                        m.laserSlowElapsed = 0f;
                    }
                }
                else if (m.laserSlowOverlapCount > 0)
                {
                    m.laserSlowOverlapCount = 0;
                    m.laserSlowElapsed = 0f;
                }
                if (m.swordShredTimer > 0f)
                {
                    m.swordShredTimer -= dt;
                    if (m.swordShredTimer <= 0f) m.swordShredStacks = 0;
                }
                if (m.laserStackTimer > 0f)
                {
                    m.laserStackTimer -= dt;
                    if (m.laserStackTimer <= 0f) m.laserStacks = 0;
                }

                // Draconic Blade Shared Heat DoT & single-stack decay on minions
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
                            DealDamageToMinion(m, dps * 0.5f * stackFactor, isMagic: true, he.ownerHeroId,
                                owner != null ? owner.team : (m.team == LaneTeam.Blue ? LaneTeam.Red : LaneTeam.Blue), isOnHit: false);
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
                    if (m.hp <= 0f) continue;
                }

                m.damageTakenMult = 1f;
                m.healReceivedMult = 1f;
                for (int z = 0; z < zones.Count; z++)
                {
                    if (Vector2.Distance(m.motor.Position, zones[z].pos) <= zones[z].radius + 0.3f)
                    {
                        HeroState zOwner = GetHero(zones[z].team);
                        float bonusHp = Mathf.Max(0f, zOwner.healPower - 1.0f);
                        float t = Mathf.Clamp01(zones[z].elapsed / Mathf.Max(0.25f, zones[z].duration));
                        if (zones[z].team == m.team)
                        {
                            float maxHealAmp = tuning.luisRHealAmpFormula.Evaluate(zones[z].rankR, bonusHp);
                            m.healReceivedMult = Mathf.Max(m.healReceivedMult, 1f + maxHealAmp * t);
                        }
                        else
                        {
                            float vuln = tuning.luisRVulnFormula.Evaluate(zones[z].rankR, bonusHp);
                            m.damageTakenMult = Mathf.Max(m.damageTakenMult, 1f + vuln * t);
                            m.slowAmount = Mathf.Max(m.slowAmount, tuning.luisRMaxSlow * t);
                            m.slowTimer = Mathf.Max(m.slowTimer, 0.15f);
                        }
                    }
                }

                m.attackCooldown = Mathf.Max(0f, m.attackCooldown - dt);
                if (m.heroAggroTimer > 0f)
                {
                    m.heroAggroTimer = Mathf.Max(0f, m.heroAggroTimer - dt);
                    if (m.heroAggroTimer <= 0f) m.forcedHeroTargetId = 0;
                }
                if (m.stunTimer > 0f || m.isPreviewDummy)
                {
                    m.windingUp = false;
                    m.motor.Stop();
                    continue;
                }

                if (auditPassiveMinionMarch)
                {
                    m.targetKind = LaneTargetKind.None;
                    m.targetId = 0;
                    m.windingUp = false;
                }
                else
                {
                    AcquireMinionTarget(m);
                }
                float range = m.kind == MinionKind.Catapult
                    ? tuning.minionCatapultRange
                    : (m.ranged ? tuning.minionRangedRange : tuning.minionMeleeRange);

                if (m.targetKind != LaneTargetKind.None &&
                    IsValidHostileTarget(m.team, m.targetKind, m.targetId, out Vector2 tPos, out float tRad))
                {
                    float dist = Vector2.Distance(m.motor.Position, tPos);
                    if (dist <= range + tRad + 0.15f)
                    {
                        m.motor.Stop();
                        m.motor.TurnToward(tPos, new MovementTuning { TurnRate = 360f }, dt);

                        if (m.windingUp)
                        {
                            m.attackWindup -= dt;
                            if (m.attackWindup <= 0f)
                            {
                                m.windingUp = false;
                                m.attackCooldown = m.kind == MinionKind.Catapult ? 1.80f : (m.ranged ? 1.05f : 0.95f);
                                FireMinionAttack(m, tPos);
                            }
                        }
                        else if (m.attackCooldown <= 0f)
                        {
                            m.windingUp = true;
                            m.attackWindup = m.kind == MinionKind.Catapult ? 0.36f : 0.25f;
                        }
                        continue;
                    }
                }
                else if (!tuning.isStandardMode || map.SylvanData == null)
                {
                    tPos = m.team == LaneTeam.Blue ? map.TowerPos(LaneTeam.Red) : map.TowerPos(LaneTeam.Blue);
                    if (!GetEnemyTower(m.team).alive)
                    {
                        tPos = map.FountainPos(m.team == LaneTeam.Blue ? LaneTeam.Red : LaneTeam.Blue);
                    }
                }
                else
                {
                    Vector2[] wps = GetLaneWaypoints(m.laneId, m.team);
                    if (wps != null && wps.Length > 0)
                    {
                        while (m.waypointIndex < wps.Length - 1 &&
                               Vector2.Distance(m.motor.Position, wps[m.waypointIndex]) <= 4.2f)
                        {
                            m.waypointIndex++;
                        }
                        tPos = wps[Mathf.Clamp(m.waypointIndex, 0, wps.Length - 1)];
                    }
                    else
                    {
                        TowerState nearestStruct = FindNearestEnemyStructure(m.team, m.motor.Position, float.MaxValue, onlyVulnerable: true);
                        tPos = nearestStruct != null ? nearestStruct.pos : map.FountainPos(m.team == LaneTeam.Blue ? LaneTeam.Red : LaneTeam.Blue);
                    }
                }

                m.windingUp = false;
                Vector2 dest = map.NearestWalkable(tPos, BlueMainAlive(), RedMainAlive());
                if (!m.motor.IsMoving || Vector2.Distance(m.motor.Destination, dest) > 1.0f)
                {
                    map.SetMotorDestination(m.motor, dest, BlueMainAlive(), RedMainAlive());
                }

                float speed = tuning.minionSpeed * (m.kind == MinionKind.Catapult ? 0.94f : 1f) *
                    (m.siegeEmpowered ? tuning.siegeMinionSpeedMult : 1f) * (1f - Mathf.Clamp(m.slowAmount, 0f, 0.7f));
                m.motor.Tick(dt, new MovementTuning
                {
                    MaxSpeed = speed,
                    Acceleration = 10f,
                    Deceleration = 14f,
                    TurnRate = 360f,
                    TurnSlowdownAngle = 85f,
                });
            }
        }

        private void AlertNearbyMinionsOnHeroAttack(HeroState attacker, LaneTeam victimTeam)
        {
            for (int i = 0; i < minions.Count; i++)
            {
                MinionState m = minions[i];
                if (m.team != victimTeam || m.hp <= 0f || m.isPreviewDummy) continue;
                if ((m.motor.Position - attacker.motor.Position).sqrMagnitude <= 6.2f * 6.2f)
                {
                    m.forcedHeroTargetId = attacker.id;
                    m.heroAggroTimer = 2.5f;
                }
            }
        }

        private void ResolveUnitBodyBlocking()
        {
            if (!tuning.isStandardMode) return;
            float heroR = tuning.unitSeparationRadiusHero;
            float creepR = tuning.unitSeparationRadiusMinion;
            float cataR = tuning.unitSeparationRadiusCatapult;

            for (int iter = 0; iter < 2; iter++)
            {
                // Hero vs Minion (heroes have 1.8x mass so creeps yield gently while hero blocks pathing)
                for (int hi = 0; hi < heroes.Count; hi++)
                {
                    HeroState h = heroes[hi];
                    if (h.phase == LanePhase.Dead || h.phase == LanePhase.ExecuteDash) continue;
                    Vector2 hp = h.motor.Position;
                    for (int mi = 0; mi < minions.Count; mi++)
                    {
                        MinionState m = minions[mi];
                        if (m.hp <= 0f) continue;
                        float rM = m.kind == MinionKind.Catapult ? cataR : creepR;
                        float minDist = heroR + rM;
                        Vector2 mp = m.motor.Position;
                        Vector2 delta = mp - hp;
                        float dSq = delta.sqrMagnitude;
                        if (dSq >= minDist * minDist) continue;
                        float d = Mathf.Sqrt(Mathf.Max(0.0001f, dSq));
                        Vector2 n = d > 0.001f ? delta / d : Vector2.right;
                        float overlap = minDist - d;
                        Vector2 nextH = hp - n * (overlap * 0.35f);
                        Vector2 nextM = mp + n * (overlap * 0.65f);
                        if (map.IsWalkable(nextH, BlueMainAlive(), RedMainAlive()))
                        {
                            h.motor.SetPositionPreserveSpeed(nextH);
                            hp = nextH;
                        }
                        if (map.IsWalkable(nextM, BlueMainAlive(), RedMainAlive()))
                        {
                            m.motor.SetPositionPreserveSpeed(nextM);
                        }
                    }
                }

                // Minion vs Minion soft-firm separation
                for (int i = 0; i < minions.Count; i++)
                {
                    MinionState a = minions[i];
                    if (a.hp <= 0f) continue;
                    float rA = a.kind == MinionKind.Catapult ? cataR : creepR;
                    Vector2 pA = a.motor.Position;
                    for (int j = i + 1; j < minions.Count; j++)
                    {
                        MinionState b = minions[j];
                        if (b.hp <= 0f) continue;
                        float rB = b.kind == MinionKind.Catapult ? cataR : creepR;
                        float minDist = rA + rB;
                        Vector2 pB = b.motor.Position;
                        Vector2 delta = pB - pA;
                        float dSq = delta.sqrMagnitude;
                        if (dSq >= minDist * minDist) continue;
                        float d = Mathf.Sqrt(Mathf.Max(0.0001f, dSq));
                        Vector2 n = d > 0.001f ? delta / d : Vector2.right;
                        float push = (minDist - d) * 0.5f;
                        Vector2 nextA = pA - n * push;
                        Vector2 nextB = pB + n * push;
                        if (map.IsWalkable(nextA, BlueMainAlive(), RedMainAlive()))
                        {
                            a.motor.SetPositionPreserveSpeed(nextA);
                            pA = nextA;
                        }
                        if (map.IsWalkable(nextB, BlueMainAlive(), RedMainAlive()))
                        {
                            b.motor.SetPositionPreserveSpeed(nextB);
                        }
                    }
                }
            }
        }

        private void AcquireMinionTarget(MinionState m)
        {
            float aggroRadius = 6.2f;
            float bestDistSq = aggroRadius * aggroRadius;
            m.targetKind = LaneTargetKind.None;
            m.targetId = 0;

            if (m.heroAggroTimer > 0f && m.forcedHeroTargetId > 0)
            {
                HeroState forcedHero = FindHeroById(m.forcedHeroTargetId);
                if (forcedHero != null && forcedHero.team != m.team && IsHostileHeroTargetable(forcedHero) &&
                    (forcedHero.motor.Position - m.motor.Position).sqrMagnitude <= 7.5f * 7.5f)
                {
                    m.targetKind = LaneTargetKind.Hero;
                    m.targetId = forcedHero.id;
                    return;
                }
            }

            // Priority 1: nearest enemy minion
            for (int i = 0; i < minions.Count; i++)
            {
                MinionState other = minions[i];
                if (other.team == m.team || other.hp <= 0f) continue;
                float dSq = (other.motor.Position - m.motor.Position).sqrMagnitude;
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    m.targetKind = LaneTargetKind.Minion;
                    m.targetId = other.id;
                }
            }
            if (m.targetKind != LaneTargetKind.None) return;

            // Priority 2: active enemy illusion or enemy hero (creeps never target Chain Laser decoys)
            for (int i = 0; i < illusions.Count; i++)
            {
                IllusionState ill = illusions[i];
                if (ill.team == m.team || ill.hp <= 0f || ill.isLaserDecoy) continue;
                float dSq = (ill.motor.Position - m.motor.Position).sqrMagnitude;
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    m.targetKind = LaneTargetKind.Hero;
                    m.targetId = ill.id;
                }
            }
            for (int hi = 0; hi < heroes.Count; hi++)
            {
                HeroState enemy = heroes[hi];
                if (enemy.team == m.team || !IsHostileHeroTargetable(enemy)) continue;
                float dSq = (enemy.motor.Position - m.motor.Position).sqrMagnitude;
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    m.targetKind = LaneTargetKind.Hero;
                    m.targetId = enemy.id;
                }
            }
            if (m.targetKind != LaneTargetKind.None) return;

            // Priority 3: nearest vulnerable enemy structure
            TowerState tower = FindNearestEnemyStructure(m.team, m.motor.Position, aggroRadius + 3.0f, onlyVulnerable: true);
            if (tower != null && tower.alive)
            {
                m.targetKind = LaneTargetKind.Tower;
                m.targetId = tower.id;
            }
        }

        private void FireMinionAttack(MinionState m, Vector2 tPos)
        {
            float baseDmg = m.kind == MinionKind.Catapult
                ? tuning.minionCatapultDamage
                : (m.ranged ? tuning.minionRangedDamage : tuning.minionMeleeDamage);
            float structMult = (m.siegeEmpowered && m.targetKind == LaneTargetKind.Tower) ? tuning.siegeMinionStructMult : 1f;
            float dmg = baseDmg * (m.empowered ? tuning.barrackEmpoweredDmgMult : 1f) *
                (m.siegeEmpowered ? tuning.siegeMinionDmgMult : 1f) * structMult;
            if (m.ranged || m.kind == MinionKind.Catapult)
            {
                LaneProjKind projKind = m.kind == MinionKind.Catapult ? LaneProjKind.CatapultBoulder : LaneProjKind.MinionBolt;
                float projSpeed = m.kind == MinionKind.Catapult ? 9.5f : 11.5f;
                projectiles.Add(new ProjectileState
                {
                    id = AllocId(),
                    team = m.team,
                    kind = projKind,
                    sourceHeroId = 0,
                    sourceMinionId = m.id,
                    pos = m.motor.Position,
                    speed = projSpeed,
                    damage = dmg,
                    isMagic = false,
                    targetKind = m.targetKind,
                    targetId = m.targetId,
                    lastKnownTarget = tPos,
                });
                PushEvent(LaneEventKind.MinionShot, m.team, m.motor.Position, DirectionTo(m.motor.Position, tPos, Vector2.right),
                    m.kind == MinionKind.Catapult ? 0.65f : 0.4f, dmg, string.Empty);
                return;
            }

            if (m.targetKind == LaneTargetKind.Hero)
            {
                HeroState enemy = FindHeroById(m.targetId);
                if (enemy != null && enemy.team != m.team) DealDamageToHero(enemy, dmg, false, false, 0, m.team, flags: DamageFlags.BasicOrMinion);
                else
                {
                    for (int i = 0; i < illusions.Count; i++)
                    {
                        if (illusions[i].id == m.targetId) DealDamageToIllusion(illusions[i], dmg, false, 0, m.team);
                    }
                }
            }
            else if (m.targetKind == LaneTargetKind.Minion)
            {
                for (int i = 0; i < minions.Count; i++)
                {
                    if (minions[i].id == m.targetId)
                    {
                        DealDamageToMinion(minions[i], dmg, false, 0, m.team);
                        break;
                    }
                }
            }
            else if (m.targetKind == LaneTargetKind.Tower)
            {
                TowerState tower = FindTowerById(m.targetId);
                if (tower != null && tower.alive && tower.team != m.team) DealDamageToTower(tower, dmg, 0, m.team);
            }
        }

        private void TickTowers(float dt)
        {
            for (int i = 0; i < towers.Count; i++)
            {
                TowerState t = towers[i];
                if (!t.alive || t.structureKind == LaneStructureKind.Barracks || t.structureKind == LaneStructureKind.Core) continue;

                t.fireCooldown = Mathf.Max(0f, t.fireCooldown - dt);
                if (t.rampResetTimer > 0f)
                {
                    t.rampResetTimer = Mathf.Max(0f, t.rampResetTimer - dt);
                    if (t.rampResetTimer <= 0f)
                    {
                        t.rampStacks = 0;
                        t.lastHeroTargetId = 0;
                    }
                }

                if (!IsValidHostileTarget(t.team, t.targetKind, t.targetId, out Vector2 tPos, out _) ||
                    Vector2.Distance(t.pos, tPos) > tuning.towerAttackRange)
                {
                    t.aggroLockedOnHero = false;
                    AcquireTowerTarget(t);
                    if (t.targetKind != LaneTargetKind.Hero || t.targetId != t.lastHeroTargetId)
                    {
                        t.rampStacks = 0;
                        t.lastHeroTargetId = t.targetKind == LaneTargetKind.Hero ? t.targetId : 0;
                    }
                }

                if (t.targetKind != LaneTargetKind.None && t.fireCooldown <= 0f &&
                    IsValidHostileTarget(t.team, t.targetKind, t.targetId, out tPos, out _))
                {
                    t.fireCooldown = tuning.towerAttackInterval;
                    float shotDmg = tuning.towerAttackDamage;
                    if (t.targetKind == LaneTargetKind.Hero)
                    {
                        if (t.lastHeroTargetId != t.targetId)
                        {
                            t.rampStacks = 0;
                            t.lastHeroTargetId = t.targetId;
                        }
                        if (tuning.isStandardMode)
                        {
                            shotDmg *= 1f + tuning.towerRampPerHit * t.rampStacks;
                            t.rampStacks = Mathf.Min(tuning.towerRampMaxStacks, t.rampStacks + 1);
                            t.rampResetTimer = tuning.towerRampResetSeconds;
                        }
                    }
                    else
                    {
                        t.rampStacks = 0;
                        t.lastHeroTargetId = 0;
                    }

                    projectiles.Add(new ProjectileState
                    {
                        id = AllocId(),
                        team = t.team,
                        kind = LaneProjKind.TowerShell,
                        sourceHeroId = 0,
                        pos = t.pos,
                        speed = tuning.towerProjectileSpeed,
                        damage = shotDmg,
                        isMagic = false,
                        targetKind = t.targetKind,
                        targetId = t.targetId,
                        lastKnownTarget = tPos,
                    });
                    PushEvent(LaneEventKind.TowerShot, t.team, t.pos, DirectionTo(t.pos, tPos, Vector2.right), 0.7f, shotDmg, string.Empty);
                }
            }
        }

        private void AcquireTowerTarget(TowerState t)
        {
            float rangeSq = tuning.towerAttackRange * tuning.towerAttackRange;
            t.targetKind = LaneTargetKind.None;
            t.targetId = 0;

            // Classic lane rule: tower targets enemy minions inside range first!
            float bestMinionSq = rangeSq;
            for (int i = 0; i < minions.Count; i++)
            {
                MinionState m = minions[i];
                if (m.team == t.team || m.hp <= 0f) continue;
                float dSq = (m.motor.Position - t.pos).sqrMagnitude;
                if (dSq <= bestMinionSq)
                {
                    bestMinionSq = dSq;
                    t.targetKind = LaneTargetKind.Minion;
                    t.targetId = m.id;
                }
            }
            if (t.targetKind != LaneTargetKind.None) return;

            for (int i = 0; i < illusions.Count; i++)
            {
                IllusionState ill = illusions[i];
                if (ill.team == t.team || ill.hp <= 0f || ill.isLaserDecoy) continue;
                if ((ill.motor.Position - t.pos).sqrMagnitude <= rangeSq)
                {
                    t.targetKind = LaneTargetKind.Hero;
                    t.targetId = ill.id;
                    return;
                }
            }

            float bestHeroSq = rangeSq;
            for (int hi = 0; hi < heroes.Count; hi++)
            {
                HeroState enemy = heroes[hi];
                if (enemy.team == t.team || !IsHostileHeroTargetable(enemy)) continue;
                float dSq = (enemy.motor.Position - t.pos).sqrMagnitude;
                if (dSq <= bestHeroSq)
                {
                    bestHeroSq = dSq;
                    t.targetKind = LaneTargetKind.Hero;
                    t.targetId = enemy.id;
                }
            }
        }

        private void TickProjectiles(float dt)
        {
            for (int i = projectiles.Count - 1; i >= 0; i--)
            {
                ProjectileState p = projectiles[i];
                if (!IsValidHostileTarget(p.team, p.targetKind, p.targetId, out Vector2 tPos, out float tRad))
                {
                    projectiles.RemoveAt(i);
                    continue;
                }

                p.lastKnownTarget = tPos;
                Vector2 delta = tPos - p.pos;
                float dist = delta.magnitude;
                float step = p.speed * dt;
                bool arrives = dist <= step + tRad * 0.45f;
                Vector2 nextPos = arrives ? tPos : p.pos + delta.normalized * step;

                if (p.kind != LaneProjKind.TowerShell)
                {
                    bool blockedByDecoy = false;
                    for (int j = 0; j < illusions.Count; j++)
                    {
                        IllusionState ill = illusions[j];
                        if (!ill.isLaserDecoy || ill.team == p.team || ill.hp <= 0f) continue;
                        float hitR = ill.decoyRadius + 0.25f;
                        if (DistPointToSegmentSq(ill.motor.Position, p.pos, nextPos) <= hitR * hitR)
                        {
                            DealDamageToIllusion(ill, p.damage, p.isMagic, p.sourceHeroId, p.team, p.sourceMinionId);
                            projectiles.RemoveAt(i);
                            blockedByDecoy = true;
                            break;
                        }
                    }
                    if (blockedByDecoy) continue;
                }

                if (arrives)
                {
                    DeliverProjectileHit(p);
                    projectiles.RemoveAt(i);
                    continue;
                }

                p.pos = nextPos;
            }
        }

        private static float DistPointToSegmentSq(Vector2 pt, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float lenSq = ab.sqrMagnitude;
            if (lenSq < 0.00001f) return (pt - a).sqrMagnitude;
            float t = Mathf.Clamp01(Vector2.Dot(pt - a, ab) / lenSq);
            Vector2 proj = a + ab * t;
            return (pt - proj).sqrMagnitude;
        }

        private void DeliverProjectileHit(ProjectileState p)
        {
            if (p.targetKind == LaneTargetKind.Hero)
            {
                HeroState enemy = FindHeroById(p.targetId) ?? GetEnemyHero(p.team);
                if (enemy != null && enemy.id == p.targetId)
                {
                    DamageFlags heroFlags = DamageFlags.None;
                    if (p.kind == LaneProjKind.LuisBolt) heroFlags = DamageFlags.BasicOrMinion | DamageFlags.OnHit;
                    else if (p.kind == LaneProjKind.MinionBolt || p.kind == LaneProjKind.CatapultBoulder) heroFlags = DamageFlags.BasicOrMinion;
                    DealDamageToHero(enemy, p.damage, p.isMagic, false, p.sourceHeroId, p.team, flags: heroFlags);
                    return;
                }
                for (int i = 0; i < illusions.Count; i++)
                {
                    if (illusions[i].id == p.targetId)
                    {
                        DealDamageToIllusion(illusions[i], p.damage, p.isMagic, p.sourceHeroId, p.team);
                        return;
                    }
                }
            }
            else if (p.targetKind == LaneTargetKind.Minion)
            {
                for (int i = 0; i < minions.Count; i++)
                {
                    if (minions[i].id == p.targetId)
                    {
                        DealDamageToMinion(minions[i], p.damage, p.isMagic, p.sourceHeroId, p.team, isOnHit: p.kind == LaneProjKind.LuisBolt);
                        return;
                    }
                }
            }
            else if (p.targetKind == LaneTargetKind.Tower)
            {
                TowerState tower = FindTowerById(p.targetId) ?? GetEnemyTower(p.team);
                if (tower != null && tower.id == p.targetId)
                {
                    DealDamageToTower(tower, p.damage, p.sourceHeroId, p.team);
                }
            }
            else if (p.targetKind == LaneTargetKind.Monster)
            {
                MonsterState m = FindMonsterById(p.targetId);
                if (m != null && m.hp > 0f)
                {
                    DealDamageToMonster(m, p.damage, p.isMagic, p.sourceHeroId);
                }
            }
            else if (p.targetKind == LaneTargetKind.Ward)
            {
                WardState w = FindWardById(p.targetId);
                if (w != null && w.team != p.team && w.hp > 0)
                {
                    DamageWard(w, FindHeroById(p.sourceHeroId));
                }
            }
        }
    }
}
