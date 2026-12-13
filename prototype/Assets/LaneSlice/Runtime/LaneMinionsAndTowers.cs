using System;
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
                    float zOff = (i - (tuning.meleeCreepsPerWave - 1) * 0.5f) * 0.9f;
                    Vector2 p = map.NearestWalkable(basePos + new Vector2(forward * 1.4f, zOff), BlueMainAlive(), RedMainAlive());
                    int mId = AllocId();
                    minions.Add(new MinionState
                    {
                        id = mId,
                        team = team,
                        ranged = false,
                        kind = MinionKind.Melee,
                        laneId = "Mid",
                        flankSign = (mId & 1) == 0 ? 1f : -1f,
                        motor = new MovementMotor(p, heading),
                        hp = tuning.minionMaxHpMelee,
                        maxHp = tuning.minionMaxHpMelee,
                    });
                }

                for (int i = 0; i < tuning.rangedCreepsPerWave; i++)
                {
                    float zOff = (i - (tuning.rangedCreepsPerWave - 1) * 0.5f) * 0.95f;
                    Vector2 p = map.NearestWalkable(basePos + new Vector2(forward * 0.3f, zOff), BlueMainAlive(), RedMainAlive());
                    int mId = AllocId();
                    minions.Add(new MinionState
                    {
                        id = mId,
                        team = team,
                        ranged = true,
                        kind = MinionKind.Ranged,
                        laneId = "Mid",
                        flankSign = (mId & 1) == 0 ? 1f : -1f,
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
                    spawnAnchor = wps[raxWpIdx] + fwdDir * 3.1f;
                }
                int initialWpIdx = (wps != null && wps.Length >= 2) ? Mathf.Min(wps.Length - 1, raxWpIdx + 1) : 1;
                Vector2 sideDir = new Vector2(-fwdDir.y, fwdDir.x);
                float heading = AngleDegrees(fwdDir);
                bool empowered = IsEnemyBarracksDownForLane(team, laneName);
                bool siegeEmpowered = GetSiegeBuffTimer(team) > 0f;
                TeamBlessingBonus teamBless = GetTeamBlessingBonus(team);
                float elapsedMins = Mathf.Max(0f, matchTime / 60f);
                float baseMeleeHp = tuning.minionMaxHpMelee + tuning.minionMeleeHpPerMin * elapsedMins;
                float baseRangedHp = tuning.minionMaxHpRanged + tuning.minionRangedHpPerMin * elapsedMins;
                float baseCatapultHp = tuning.minionMaxHpCatapult + tuning.minionCatapultHpPerMin * elapsedMins;
                float baseMeleeDmg = tuning.minionMeleeDamage + tuning.minionMeleeDmgPerMin * elapsedMins;
                float baseRangedDmg = tuning.minionRangedDamage + tuning.minionRangedDmgPerMin * elapsedMins;
                float baseCatapultDmg = tuning.minionCatapultDamage + tuning.minionCatapultDmgPerMin * elapsedMins;
                float hpMult = (empowered ? tuning.barrackEmpoweredHpMult : 1f) *
                    (siegeEmpowered ? tuning.siegeMinionHpMult * (1f + teamBless.minionHpBonus) : 1f);

                for (int i = 0; i < tuning.meleeCreepsPerWave; i++)
                {
                    float sideOff = (i - (tuning.meleeCreepsPerWave - 1) * 0.5f) * 0.95f;
                    Vector2 p = map.NearestWalkable(spawnAnchor + fwdDir * 1.1f + sideDir * sideOff, BlueMainAlive(), RedMainAlive());
                    float mHp = baseMeleeHp * hpMult;
                    int mId = AllocId();
                    minions.Add(new MinionState
                    {
                        id = mId,
                        team = team,
                        ranged = false,
                        kind = MinionKind.Melee,
                        laneId = laneName,
                        waypointIndex = initialWpIdx,
                        empowered = empowered,
                        siegeEmpowered = siegeEmpowered,
                        flankSign = (mId & 1) == 0 ? 1f : -1f,
                        motor = new MovementMotor(p, heading),
                        hp = mHp,
                        maxHp = mHp,
                        attackDamage = baseMeleeDmg,
                    });
                }

                for (int i = 0; i < tuning.rangedCreepsPerWave; i++)
                {
                    float sideOff = (i - (tuning.rangedCreepsPerWave - 1) * 0.5f) * 1.05f;
                    Vector2 p = map.NearestWalkable(spawnAnchor - fwdDir * 0.3f + sideDir * sideOff, BlueMainAlive(), RedMainAlive());
                    float rHp = baseRangedHp * hpMult;
                    int mId = AllocId();
                    minions.Add(new MinionState
                    {
                        id = mId,
                        team = team,
                        ranged = true,
                        kind = MinionKind.Ranged,
                        laneId = laneName,
                        waypointIndex = initialWpIdx,
                        empowered = empowered,
                        siegeEmpowered = siegeEmpowered,
                        flankSign = (mId & 1) == 0 ? 1f : -1f,
                        motor = new MovementMotor(p, heading),
                        hp = rHp,
                        maxHp = rHp,
                        attackDamage = baseRangedDmg,
                    });
                }

                if (spawnCatapult)
                {
                    Vector2 p = map.NearestWalkable(spawnAnchor - fwdDir * 1.2f, BlueMainAlive(), RedMainAlive());
                    float cHp = baseCatapultHp * hpMult;
                    int mId = AllocId();
                    minions.Add(new MinionState
                    {
                        id = mId,
                        team = team,
                        ranged = true,
                        kind = MinionKind.Catapult,
                        laneId = laneName,
                        waypointIndex = initialWpIdx,
                        empowered = empowered,
                        siegeEmpowered = siegeEmpowered,
                        flankSign = (mId & 1) == 0 ? 1f : -1f,
                        motor = new MovementMotor(p, heading),
                        hp = cHp,
                        maxHp = cHp,
                        attackDamage = baseCatapultDmg,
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

            bool blueAlive = BlueMainAlive();
            bool redAlive = RedMainAlive();
            Vector2 luisPos = luis.motor.Position;

            // Orient orb forward relative to Miravel's nearby visible opponent, current facing, or center
            Vector2 fwd = luis.aimDir.sqrMagnitude > 0.01f
                ? luis.aimDir.normalized
                : new Vector2(Mathf.Sin(luis.motor.HeadingDegrees * Mathf.Deg2Rad), Mathf.Cos(luis.motor.HeadingDegrees * Mathf.Deg2Rad));
            if (fwd.sqrMagnitude < 0.01f) fwd = luis.team == LaneTeam.Blue ? Vector2.right : Vector2.left;

            HeroState nearestEnemy = null;
            float bestEnemySq = 16f * 16f;
            for (int i = 0; i < heroes.Count; i++)
            {
                HeroState other = heroes[i];
                if (other.team == luis.team || other.phase == LanePhase.Dead) continue;
                bool vis = !tuning.isStandardMode || IsHeroVisibleToTeam(other, luis.team);
                if (!vis) continue;
                float dSq = (other.motor.Position - luisPos).sqrMagnitude;
                if (dSq < bestEnemySq)
                {
                    bestEnemySq = dSq;
                    nearestEnemy = other;
                }
            }
            if (nearestEnemy != null)
            {
                fwd = DirectionTo(luisPos, nearestEnemy.motor.Position, fwd);
            }
            else if (luisPos.sqrMagnitude > 4f && luis.motor.Speed < 0.2f)
            {
                fwd = DirectionTo(luisPos, Vector2.zero, fwd);
            }

            Vector2 side = new Vector2(-fwd.y, fwd.x);
            float lateralSign = ((orbs.Count + tickCount) % 2 == 0) ? 1f : -1f;
            Vector2 spawnPos = luisPos;
            bool foundReachable = false;
            var routeScratch = new List<Vector2>();

            bool TryOrbCandidate(Vector2 raw, out Vector2 resolved)
            {
                resolved = map.ClampInsideLane(raw, 0.7f);
                if (!map.IsWalkable(resolved, blueAlive, redAlive)) return false;
                if (Vector2.Distance(luisPos, resolved) > 4.8f) return false;
                if (map.NavGrid != null)
                {
                    if (!map.NavGrid.TryFindRoute(luisPos, resolved, routeScratch)) return false;
                    float pathLen = 0f;
                    for (int k = 1; k < routeScratch.Count; k++)
                    {
                        pathLen += Vector2.Distance(routeScratch[k - 1], routeScratch[k]);
                    }
                    if (pathLen > 7.5f) return false;
                }
                return true;
            }

            Vector2[] candidates =
            {
                luisPos + fwd * 2.9f + side * (1.35f * lateralSign),
                luisPos + fwd * 2.9f - side * (1.35f * lateralSign),
                luisPos + fwd * 2.5f,
                luisPos + fwd * 1.9f + side * (1.55f * lateralSign),
                luisPos + side * (2.2f * lateralSign),
                luisPos - side * (2.2f * lateralSign),
                luisPos + fwd * 1.35f,
                luisPos - fwd * 1.65f,
            };

            for (int c = 0; c < candidates.Length; c++)
            {
                if (TryOrbCandidate(candidates[c], out Vector2 valid))
                {
                    spawnPos = valid;
                    foundReachable = true;
                    break;
                }
            }
            if (!foundReachable)
            {
                spawnPos = map.NearestWalkable(luisPos, blueAlive, redAlive);
            }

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

                HeroState owner = FindHeroById(o.ownerHeroId) ?? GetHero(o.ownerTeam);
                bool ownerTouched = owner != null && owner.phase != LanePhase.Dead &&
                    Vector2.Distance(owner.motor.Position, o.pos) <= tuning.luisOrbPickupRadius;
                float ownerDist = ownerTouched ? Vector2.Distance(owner.motor.Position, o.pos) : float.MaxValue;

                HeroState closestEnemy = null;
                float enemyDist = float.MaxValue;
                for (int hi = 0; hi < heroes.Count; hi++)
                {
                    HeroState candidate = heroes[hi];
                    if (candidate.team == o.ownerTeam || candidate.phase == LanePhase.Dead) continue;
                    float d = Vector2.Distance(candidate.motor.Position, o.pos);
                    if (d <= tuning.luisOrbPickupRadius && d < enemyDist)
                    {
                        enemyDist = d;
                        closestEnemy = candidate;
                    }
                }
                bool enemyTouched = closestEnemy != null;

                if (ownerTouched && (!enemyTouched || ownerDist <= enemyDist))
                {
                    TriggerLuisOrbPulse(owner, o);
                    orbs.RemoveAt(i);
                }
                else if (enemyTouched)
                {
                    closestEnemy.telemetry.uniqueMechanicProcs++;
                    PushEvent(LaneEventKind.LuisOrbDeny, closestEnemy.team, o.pos, Vector2.up, 1.0f, 0f, "DENIED");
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

            for (int hi = 0; hi < heroes.Count; hi++)
            {
                HeroState other = heroes[hi];
                if (other.phase == LanePhase.Dead || Vector2.Distance(other.motor.Position, orb.pos) > r + 0.5f) continue;
                if (other.team == luis.team)
                {
                    HealHero(other, rawHeal, HealSourceKind.AbilityOrItem, applyHealPower: true, sourceHeroId: luis.id);
                }
                else
                {
                    DealDamageToHero(other, dmg, true, false, luis.id, luis.team);
                }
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
            for (int i = 0; i < illusions.Count; i++)
            {
                if (illusions[i].team != luis.team && Vector2.Distance(illusions[i].motor.Position, orb.pos) <= r + 0.45f)
                {
                    DealDamageToIllusion(illusions[i], dmg, true, luis.id, luis.team);
                }
            }

            luis.telemetry.uniqueMechanicProcs++;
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

                HeroState owner = FindHeroById(z.ownerHeroId) ?? GetHero(z.team);
                float bonusHealPower = owner != null ? Mathf.Max(0f, owner.healPower - 1.0f) : 0f;
                float intensity = Mathf.Clamp01(z.elapsed / Mathf.Max(0.25f, z.duration));
                if (h.team == z.team)
                {
                    float maxHealAmp = tuning.luisRHealAmpFormula.Evaluate(z.rankR, bonusHealPower);
                    h.healReceivedMult = Mathf.Max(h.healReceivedMult, 1f + maxHealAmp * intensity);
                    if (owner != null && owner.id != h.id) RecordAlliedHelper(h, owner.id);
                }
                else
                {
                    float maxVuln = tuning.luisRVulnFormula.Evaluate(z.rankR, bonusHealPower);
                    h.damageTakenMult = Mathf.Max(h.damageTakenMult, 1f + maxVuln * intensity);
                    if (owner != null) RecordEnemyAssistTouch(h, owner.id);
                    if (!IsCcImmune(h))
                    {
                        float ultRankScale = tuning.isStandardMode ? 0.45f : 1f;
                        float rawSlow = (tuning.luisRMaxSlow + 0.06f * ultRankScale * Mathf.Max(0, z.rankR - 1)) * intensity;
                        float slow = AdjustSlowForWeightlessness(h, rawSlow);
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
                        ill.motor.Tick(dt, ResetMoveTuning(
                            Mathf.Max(0.8f, ill.moveSpeed > 0f ? ill.moveSpeed : tuning.luisSpeed),
                            26f,
                            32f,
                            tuning.luisTurnRate,
                            90f));
                        ResolveBarricadeCollisionForIllusion(ill);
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
                        HeroState zOwner = FindHeroById(zones[z].ownerHeroId) ?? GetHero(zones[z].team);
                        float bonusHp = zOwner != null ? Mathf.Max(0f, zOwner.healPower - 1.0f) : 0f;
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

                Func<Vector2, bool> minionBarBlock = GetTeamBarricadeBlocker(m.team);
                float range = m.kind == MinionKind.Catapult
                    ? tuning.minionCatapultRange
                    : (m.ranged ? tuning.minionRangedRange : tuning.minionMeleeRange);

                if (auditPassiveMinionMarch)
                {
                    m.targetKind = LaneTargetKind.None;
                    m.targetId = 0;
                    m.windingUp = false;
                    m.windupTargetKind = LaneTargetKind.None;
                    m.windupTargetId = 0;
                }
                else if (m.windingUp)
                {
                    // Lock the active target during windup and validate reach strictly on completion (no zero-windup target swaps!)
                    if (m.windupTargetKind != LaneTargetKind.None &&
                        IsValidHostileTarget(m.team, m.windupTargetKind, m.windupTargetId, out Vector2 wtPos, out float wtRad))
                    {
                        float hitReach = GetMinionHitReach(m, range, wtRad);
                        float wDist = Vector2.Distance(m.motor.Position, wtPos);
                        if (wDist > hitReach)
                        {
                            CancelMinionWindup(m);
                        }
                        else
                        {
                            m.targetKind = m.windupTargetKind;
                            m.targetId = m.windupTargetId;
                            m.motor.Stop();
                            m.motor.TurnToward(wtPos, ResetMoveTuning(turnRate: 360f), dt);
                            m.attackWindup -= dt;
                            if (m.attackWindup <= 0f)
                            {
                                CancelMinionWindup(m);
                                m.attackCooldown = m.kind == MinionKind.Catapult ? 1.80f : (m.ranged ? 1.05f : 0.95f);
                                m.attackSeq++;
                                FireMinionAttack(m, wtPos);
                            }
                            m.stallTimer = 0f;
                            m.hasStallAnchor = false;
                            continue;
                        }
                    }
                    else
                    {
                        CancelMinionWindup(m);
                    }
                }

                if (!auditPassiveMinionMarch)
                {
                    bool congestedRetarget = m.stallTimer >= 0.45f;
                    AcquireMinionTarget(m, congestedRetarget);
                }

                bool hasTarget = false;
                Vector2 tPos = Vector2.zero;
                float tRad = 0f;
                if (m.targetKind != LaneTargetKind.None &&
                    IsValidHostileTarget(m.team, m.targetKind, m.targetId, out tPos, out tRad))
                {
                    hasTarget = true;
                    float startReach = GetMinionStartReach(m, range, tRad);
                    float dist = Vector2.Distance(m.motor.Position, tPos);
                    if (dist <= startReach)
                    {
                        m.motor.Stop();
                        m.motor.TurnToward(tPos, ResetMoveTuning(turnRate: 360f), dt);
                        m.stallTimer = 0f;
                        m.hasStallAnchor = false;
                        if (m.attackCooldown <= 0f)
                        {
                            m.windingUp = true;
                            m.windupTargetKind = m.targetKind;
                            m.windupTargetId = m.targetId;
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
                        AdvanceMinionWaypoint(m, wps);
                        tPos = wps[Mathf.Clamp(m.waypointIndex, 0, wps.Length - 1)];
                    }
                    else
                    {
                        TowerState nearestStruct = FindNearestEnemyStructure(m.team, m.motor.Position, float.MaxValue, onlyVulnerable: true);
                        tPos = nearestStruct != null ? nearestStruct.pos : map.FountainPos(m.team == LaneTeam.Blue ? LaneTeam.Red : LaneTeam.Blue);
                    }
                }

                CancelMinionWindup(m);
                Vector2 dest = (hasTarget && tuning.isStandardMode)
                    ? ComputeMinionApproachDest(m, tPos, tRad, range, minionBarBlock)
                    : map.NearestWalkable(tPos, BlueMainAlive(), RedMainAlive(), minionBarBlock);

                bool stalledReroute = m.stallTimer >= 0.45f;
                if (!m.motor.IsMoving || Vector2.Distance(m.motor.Destination, dest) > 0.90f || stalledReroute)
                {
                    map.SetMotorDestination(m.motor, dest, BlueMainAlive(), RedMainAlive(), minionBarBlock);
                    if (stalledReroute)
                    {
                        m.stallTimer = 0f;
                        m.stallAnchor = m.motor.Position;
                    }
                }

                if (!m.hasStallAnchor)
                {
                    m.stallAnchor = m.motor.Position;
                    m.hasStallAnchor = true;
                }
                m.stallTimer += dt;
                if (Vector2.Distance(m.motor.Position, m.stallAnchor) >= 0.40f)
                {
                    m.stallTimer = 0f;
                    m.stallAnchor = m.motor.Position;
                }

                TeamBlessingBonus msBless = GetTeamBlessingBonus(m.team);
                float speed = tuning.minionSpeed * (m.kind == MinionKind.Catapult ? 0.94f : 1f) *
                    (m.siegeEmpowered ? tuning.siegeMinionSpeedMult * (1f + msBless.minionMsBonus) : 1f) *
                    (1f - Mathf.Clamp(m.slowAmount, 0f, 0.7f));
                Vector2 beforeTickPos = m.motor.Position;
                m.motor.Tick(dt, ResetMoveTuning(
                    speed,
                    10f,
                    14f,
                    360f,
                    85f));
                if (tuning.isStandardMode)
                {
                    ApplyMinionLocalAvoidance(m, beforeTickPos, dest, speed, dt, minionBarBlock);
                }
                ResolveBarricadeCollisionForMinion(m);
            }
        }

        private static float GetMinionEffectiveRange(MinionState m, float baseRange)
        {
            if (!m.ranged && m.kind != MinionKind.Catapult && m.targetKind == LaneTargetKind.Tower)
            {
                // Structures occupy a 1.0u grid-rasterized blocked disk (+0.34u pad), so keep a safe melee strike margin on towers/core.
                return Mathf.Max(baseRange, 1.40f);
            }
            return baseRange;
        }

        private static float GetMinionStartReach(MinionState m, float baseRange, float targetRadius)
        {
            float eff = GetMinionEffectiveRange(m, baseRange);
            return (m.ranged || m.kind == MinionKind.Catapult) ? (eff + targetRadius + 0.15f) : (eff + targetRadius);
        }

        private static float GetMinionHitReach(MinionState m, float baseRange, float targetRadius)
        {
            float eff = GetMinionEffectiveRange(m, baseRange);
            return (m.ranged || m.kind == MinionKind.Catapult) ? (eff + targetRadius + 0.35f) : (eff + targetRadius + 0.22f);
        }

        private static void CancelMinionWindup(MinionState m)
        {
            m.windingUp = false;
            m.attackWindup = 0f;
            m.windupTargetKind = LaneTargetKind.None;
            m.windupTargetId = 0;
        }

        private static void AdvanceMinionWaypoint(MinionState m, Vector2[] wps)
        {
            while (m.waypointIndex < wps.Length - 1)
            {
                Vector2 wp = wps[m.waypointIndex];
                if (Vector2.Distance(m.motor.Position, wp) <= 4.5f)
                {
                    m.waypointIndex++;
                    continue;
                }
                Vector2 nextWp = wps[m.waypointIndex + 1];
                Vector2 seg = nextWp - wp;
                float segLen = seg.magnitude;
                if (segLen > 0.5f)
                {
                    Vector2 dir = seg / segLen;
                    float along = Vector2.Dot(m.motor.Position - wp, dir);
                    Vector2 proj = wp + dir * Mathf.Clamp(along, 0f, segLen);
                    float perpDist = Vector2.Distance(m.motor.Position, proj);
                    if (along > 1.5f && perpDist <= 14.0f)
                    {
                        m.waypointIndex++;
                        continue;
                    }
                }
                break;
            }
        }

        private Vector2 ComputeMinionApproachDest(MinionState m, Vector2 tPos, float tRad, float baseRange, Func<Vector2, bool> minionBarBlock)
        {
            float effRange = GetMinionEffectiveRange(m, baseRange);
            float ringRad = Mathf.Max(0.75f, tRad + (m.ranged || m.kind == MinionKind.Catapult ? effRange * 0.78f : effRange * 0.65f));
            Vector2 away = (m.motor.Position - tPos).sqrMagnitude > 0.0001f
                ? (m.motor.Position - tPos).normalized
                : (m.team == LaneTeam.Blue ? Vector2.left : Vector2.right);

            float[] degOffsets = { 0f, 28f, -28f, 56f, -56f, 84f, -84f, 112f, -112f };
            Vector2 defaultRaw = tPos + away * ringRad;
            Vector2 bestSlot = (minionBarBlock != null && minionBarBlock(defaultRaw))
                ? map.NearestWalkable(tPos, BlueMainAlive(), RedMainAlive(), minionBarBlock)
                : map.NearestWalkable(defaultRaw, BlueMainAlive(), RedMainAlive(), minionBarBlock);
            int bestNeighbors = int.MaxValue;

            for (int i = 0; i < degOffsets.Length; i++)
            {
                float ang = degOffsets[i] * m.flankSign * Mathf.Deg2Rad;
                float cs = Mathf.Cos(ang);
                float sn = Mathf.Sin(ang);
                Vector2 dir = new Vector2(away.x * cs - away.y * sn, away.x * sn + away.y * cs);
                Vector2 rawSlot = tPos + dir * ringRad;
                if (minionBarBlock != null && minionBarBlock(rawSlot)) continue;
                Vector2 cand = map.NearestWalkable(rawSlot, BlueMainAlive(), RedMainAlive(), minionBarBlock);
                if (Vector2.Distance(cand, rawSlot) > 1.1f) continue;

                int crowded = 0;
                for (int j = 0; j < minions.Count; j++)
                {
                    MinionState o = minions[j];
                    if (o.id == m.id || o.team != m.team || o.hp <= 0f) continue;
                    if ((o.motor.Position - cand).sqrMagnitude <= 0.62f * 0.62f) crowded++;
                }
                if (crowded == 0) return cand;
                if (crowded < bestNeighbors)
                {
                    bestNeighbors = crowded;
                    bestSlot = cand;
                }
            }
            return bestSlot;
        }

        private void ApplyMinionLocalAvoidance(MinionState m, Vector2 beforeTickPos, Vector2 dest, float speed, float dt, Func<Vector2, bool> minionBarBlock)
        {
            Vector2 cur = m.motor.Position;
            Vector2 fwd = (dest - cur).sqrMagnitude > 0.0004f
                ? (dest - cur).normalized
                : (cur - beforeTickPos).sqrMagnitude > 0.0001f ? (cur - beforeTickPos).normalized : Vector2.right;

            Vector2 steerSide = Vector2.zero;
            int blockersAhead = 0;
            Vector2 perp = new Vector2(-fwd.y, fwd.x);
            for (int j = 0; j < minions.Count; j++)
            {
                MinionState o = minions[j];
                if (o.id == m.id || o.hp <= 0f) continue;
                Vector2 rel = o.motor.Position - cur;
                float dSq = rel.sqrMagnitude;
                if (dSq > 1.65f * 1.65f || dSq < 0.0001f) continue;
                float d = Mathf.Sqrt(dSq);
                float fwdDot = Vector2.Dot(rel / d, fwd);
                if (fwdDot <= 0.25f) continue;
                blockersAhead++;
                float sideDot = Vector2.Dot(rel, perp);
                float pushDir = Mathf.Abs(sideDot) > 0.08f ? -Mathf.Sign(sideDot) : m.flankSign;
                float weight = (1.65f - d) / 1.65f;
                steerSide += perp * (pushDir * weight);
            }
            for (int hi = 0; hi < heroes.Count; hi++)
            {
                HeroState h = heroes[hi];
                if (h.phase == LanePhase.Dead) continue;
                Vector2 rel = h.motor.Position - cur;
                float dSq = rel.sqrMagnitude;
                if (dSq > 1.80f * 1.80f || dSq < 0.0001f) continue;
                float d = Mathf.Sqrt(dSq);
                float fwdDot = Vector2.Dot(rel / d, fwd);
                if (fwdDot <= 0.25f) continue;
                blockersAhead++;
                float sideDot = Vector2.Dot(rel, perp);
                float pushDir = Mathf.Abs(sideDot) > 0.08f ? -Mathf.Sign(sideDot) : m.flankSign;
                steerSide += perp * (pushDir * ((1.80f - d) / 1.80f));
            }

            if (blockersAhead > 0 && steerSide.sqrMagnitude > 0.001f)
            {
                float avoidDt = Mathf.Min(dt, 0.08f);
                float steerScale = m.stallTimer >= 0.45f ? 0.85f : 0.45f;
                Vector2 cand = cur + steerSide.normalized * (speed * steerScale * avoidDt);
                if (map.IsWalkable(cand, BlueMainAlive(), RedMainAlive(), minionBarBlock))
                {
                    m.motor.SetPositionPreserveSpeed(cand);
                    cur = cand;
                }
            }

            if (!map.IsWalkable(cur, BlueMainAlive(), RedMainAlive(), minionBarBlock))
            {
                Vector2 slid = map.PushOut(beforeTickPos, cur - beforeTickPos, BlueMainAlive(), RedMainAlive(), minionBarBlock);
                Vector2 safe = map.IsWalkable(slid, BlueMainAlive(), RedMainAlive(), minionBarBlock)
                    ? slid
                    : map.NearestWalkable(cur, BlueMainAlive(), RedMainAlive(), minionBarBlock);
                m.motor.SetPositionPreserveSpeed(safe);
                map.SetMotorDestination(m.motor, dest, BlueMainAlive(), RedMainAlive(), minionBarBlock);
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
            Func<Vector2, bool> blueBarBlock = GetTeamBarricadeBlocker(LaneTeam.Blue);
            Func<Vector2, bool> redBarBlock = GetTeamBarricadeBlocker(LaneTeam.Red);

            for (int iter = 0; iter < 2; iter++)
            {
                // Hero vs Minion (heroes have 1.8x mass so creeps yield gently while hero blocks pathing)
                for (int hi = 0; hi < heroes.Count; hi++)
                {
                    HeroState h = heroes[hi];
                    if (h.phase == LanePhase.Dead || h.phase == LanePhase.ExecuteDash) continue;
                    Func<Vector2, bool> hBarBlock = (h.heroId == LaneHeroId.BombPlanter && h.bombWActive)
                        ? null
                        : (h.team == LaneTeam.Blue ? blueBarBlock : redBarBlock);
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
                        if ((h.heroId != LaneHeroId.BombPlanter || !h.bombWActive) &&
                            map.IsWalkable(nextH, BlueMainAlive(), RedMainAlive(), hBarBlock))
                        {
                            h.motor.SetPositionPreserveSpeed(nextH);
                            hp = nextH;
                        }
                        Func<Vector2, bool> mBarBlock = m.team == LaneTeam.Blue ? blueBarBlock : redBarBlock;
                        if (map.IsWalkable(nextM, BlueMainAlive(), RedMainAlive(), mBarBlock))
                        {
                            m.motor.SetPositionPreserveSpeed(nextM);
                        }
                    }
                }

                // Minion vs Minion firm separation with subtle deterministic tangential slip
                for (int i = 0; i < minions.Count; i++)
                {
                    MinionState a = minions[i];
                    if (a.hp <= 0f) continue;
                    float rA = a.kind == MinionKind.Catapult ? cataR : creepR;
                    Func<Vector2, bool> aBarBlock = a.team == LaneTeam.Blue ? blueBarBlock : redBarBlock;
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
                        Vector2 slipPerp = new Vector2(-n.y, n.x) * (0.20f * (a.id < b.id ? 1f : -1f));
                        Vector2 pushDir = (n + slipPerp).normalized;
                        Vector2 nextA = pA - pushDir * push;
                        Vector2 nextB = pB + pushDir * push;
                        if (map.IsWalkable(nextA, BlueMainAlive(), RedMainAlive(), aBarBlock))
                        {
                            a.motor.SetPositionPreserveSpeed(nextA);
                            pA = nextA;
                        }
                        Func<Vector2, bool> bBarBlock = b.team == LaneTeam.Blue ? blueBarBlock : redBarBlock;
                        if (map.IsWalkable(nextB, BlueMainAlive(), RedMainAlive(), bBarBlock))
                        {
                            b.motor.SetPositionPreserveSpeed(nextB);
                        }
                    }
                }
            }
        }

        private void AcquireMinionTarget(MinionState m, bool preferUncongested = false)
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

            // Priority 1: nearest enemy minion (when melee minion is congested, prefer less-crowded enemy minion)
            float bestScore = float.MaxValue;
            for (int i = 0; i < minions.Count; i++)
            {
                MinionState other = minions[i];
                if (other.team == m.team || other.hp <= 0f) continue;
                float dSq = (other.motor.Position - m.motor.Position).sqrMagnitude;
                if (dSq >= bestDistSq) continue;
                float score = dSq;
                if (preferUncongested && !m.ranged && m.kind != MinionKind.Catapult)
                {
                    int adjacentAllies = 0;
                    for (int ai = 0; ai < minions.Count; ai++)
                    {
                        MinionState ally = minions[ai];
                        if (ally.id == m.id || ally.team != m.team || ally.hp <= 0f || ally.ranged) continue;
                        if ((ally.motor.Position - other.motor.Position).sqrMagnitude <= 1.45f * 1.45f) adjacentAllies++;
                    }
                    score += adjacentAllies * 2.2f;
                }
                if (score < bestScore)
                {
                    bestScore = score;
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
            if (m.targetKind == LaneTargetKind.None ||
                !IsValidHostileTarget(m.team, m.targetKind, m.targetId, out Vector2 livePos, out float liveRad))
            {
                return;
            }
            tPos = livePos;
            float baseRange = m.kind == MinionKind.Catapult
                ? tuning.minionCatapultRange
                : (m.ranged ? tuning.minionRangedRange : tuning.minionMeleeRange);
            float hitReach = GetMinionHitReach(m, baseRange, liveRad);
            if (!m.ranged && m.kind != MinionKind.Catapult && Vector2.Distance(m.motor.Position, livePos) > hitReach)
            {
                return;
            }

            float fallbackDmg = m.kind == MinionKind.Catapult
                ? tuning.minionCatapultDamage
                : (m.ranged ? tuning.minionRangedDamage : tuning.minionMeleeDamage);
            float baseDmg = m.attackDamage > 0f ? m.attackDamage : fallbackDmg;
            TeamBlessingBonus minionBless = GetTeamBlessingBonus(m.team);
            float catapultMult = (m.kind == MinionKind.Catapult && m.targetKind == LaneTargetKind.Tower && tuning.balanceProfile != null)
                ? tuning.balanceProfile.catapultStructureDamageMult
                : 1f;
            float structMult = ((m.siegeEmpowered && m.targetKind == LaneTargetKind.Tower)
                ? tuning.siegeMinionStructMult * (1f + minionBless.minionStructBonus)
                : 1f) * catapultMult;
            float dmg = baseDmg * (m.empowered ? tuning.barrackEmpoweredDmgMult : 1f) *
                (m.siegeEmpowered ? tuning.siegeMinionDmgMult * (1f + minionBless.minionDmgBonus) : 1f) * structMult;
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

            Vector2 contactPt = Vector2.Lerp(m.motor.Position, tPos, 0.72f);
            PushEvent(LaneEventKind.MinionMeleeStrike, m.team, contactPt, DirectionTo(m.motor.Position, tPos, Vector2.right),
                0.35f, dmg, string.Empty);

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
            LaneBalanceProfile bp = tuning.balanceProfile;
            bool platesShouldFall = bp != null && bp.enableTowerPlating && matchTime >= bp.towerPlateFallTimeSec;
            for (int i = 0; i < towers.Count; i++)
            {
                TowerState t = towers[i];
                if (!t.alive || t.structureKind == LaneStructureKind.Barracks || t.structureKind == LaneStructureKind.Core) continue;
                if (platesShouldFall && t.platesActive)
                {
                    t.platesActive = false;
                    t.platesRemaining = 0;
                }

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

                float towerRange = t.attackRange > 0f ? t.attackRange : tuning.towerAttackRange;
                if (!IsValidHostileTarget(t.team, t.targetKind, t.targetId, out Vector2 tPos, out _) ||
                    Vector2.Distance(t.pos, tPos) > towerRange)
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
                    t.fireCooldown = t.attackInterval > 0f ? t.attackInterval : tuning.towerAttackInterval;
                    float shotDmg = t.attackDamage > 0f ? t.attackDamage : tuning.towerAttackDamage;
                    if (tuning.balanceProfile != null && tuning.balanceProfile.towerDamagePerMin > 0f)
                    {
                        shotDmg += tuning.balanceProfile.towerDamagePerMin * Mathf.Max(0f, matchTime / 60f);
                    }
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
            float towerRange = t.attackRange > 0f ? t.attackRange : tuning.towerAttackRange;
            float rangeSq = towerRange * towerRange;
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
                Vector2 tPos;
                float tRad;
                if (p.kind == LaneProjKind.MonsterBolt)
                {
                    HeroState monsterTarget = FindHeroById(p.targetId);
                    if (monsterTarget == null || monsterTarget.phase == LanePhase.Dead || monsterTarget.phase == LanePhase.ExecuteDash)
                    {
                        projectiles.RemoveAt(i);
                        continue;
                    }
                    tPos = monsterTarget.motor.Position;
                    tRad = 0.52f;
                }
                else if (!IsValidHostileTarget(p.team, p.targetKind, p.targetId, out tPos, out tRad))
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
                    bool triggerMiravel = p.kind != LaneProjKind.MonsterBolt;
                    DealDamageToHero(enemy, p.damage, p.isMagic, false, p.sourceHeroId, p.team, triggerMiravelWard: triggerMiravel, flags: heroFlags);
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
                    DealDamageToMonster(m, p.damage, p.isMagic, p.sourceHeroId, isAoe: false, isOnHit: p.kind == LaneProjKind.LuisBolt);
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
