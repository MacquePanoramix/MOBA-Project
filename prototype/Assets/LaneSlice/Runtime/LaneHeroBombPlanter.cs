using System;
using System.Collections.Generic;
using Moba.MovementLab;
using UnityEngine;

namespace Moba.LaneSlice
{
    public sealed partial class LaneMatch
    {
        private sealed class BombState
        {
            public int id;
            public int planterHeroId;
            public LaneTeam planterTeam;
            public int carrierHeroId;
            public bool dropped;
            public Vector2 pos;
            public float timeLeft;
            public float maxDuration;
            public float basePhysicalDamage;
            public float radius;
            public float ampBonus;
        }

        private sealed class BarricadeState
        {
            public int id;
            public int ownerHeroId;
            public LaneTeam team;
            public Vector2 center;
            public Vector2 normal;  // Planter's forward run direction (perpendicular to barrier width)
            public Vector2 tangent; // Along barrier width
            public float halfWidth;
            public float halfThickness;
            public float timeLeft;
            public float maxDuration;
            public readonly HashSet<int> attemptedHeroIds = new HashSet<int>();
            public readonly HashSet<int> passedHeroIds = new HashSet<int>();
            public readonly HashSet<int> failedHeroIds = new HashSet<int>();

            public bool OverlapsPoint(Vector2 p, float pad)
            {
                Vector2 rel = p - center;
                float along = Mathf.Abs(Vector2.Dot(rel, tangent));
                float across = Mathf.Abs(Vector2.Dot(rel, normal));
                return along <= halfWidth + pad && across <= halfThickness + pad;
            }
        }

        private sealed class TimingCheckState
        {
            public int id;
            public int actorHeroId;
            public LaneTeam actorTeam;
            public TimingCheckKind kind;
            public int barricadeId;
            public float elapsed;
            public float duration;
            public float sweetStart;
            public float sweetEnd;
            public int streakAtStart;
        }

        private readonly struct FarmExplosionJob
        {
            public readonly int planterHeroId;
            public readonly LaneTeam planterTeam;
            public readonly Vector2 center;
            public readonly int sourceEntityId;

            public FarmExplosionJob(int planterHeroId, LaneTeam planterTeam, Vector2 center, int sourceEntityId)
            {
                this.planterHeroId = planterHeroId;
                this.planterTeam = planterTeam;
                this.center = center;
                this.sourceEntityId = sourceEntityId;
            }
        }

        private readonly List<BombState> bombs = new List<BombState>();
        private readonly List<BarricadeState> barricades = new List<BarricadeState>();
        private readonly List<TimingCheckState> activeTimingChecks = new List<TimingCheckState>();
        private readonly Queue<FarmExplosionJob> farmExplosionQueue = new Queue<FarmExplosionJob>();
        private bool drainingFarmExplosions;

        // ------------------------------------------------------------------
        // Basic Attacks, Delayed Bombs & Chain Farming Explosions
        // ------------------------------------------------------------------

        private void ResolveBombPlanterBasicAttack(HeroState h, Vector2 targetPos)
        {
            if (h == null || h.heroId != LaneHeroId.BombPlanter) return;

            h.basicSwingAlt = (h.basicSwingAlt + 1) & 1;
            float asMult = Mathf.Max(0.4f, h.attackSpeed);

            if (h.attackTargetKind == LaneTargetKind.Hero)
            {
                HeroState enemy = FindHeroById(h.attackTargetId);
                if (enemy != null && enemy.team != h.team && IsHostileHeroTargetable(enemy))
                {
                    // Approved mechanic: basic attacks vs enemy heroes deal 0 inherent immediate damage,
                    // trigger eligible on-hit items (without secondary procs planting extra bombs), and plant a Delayed Bomb.
                    h.lastCombatDealtHeroAge = 0f;
                    h.bushRevealTimer = Mathf.Max(h.bushRevealTimer, 2.0f);
                    enemy.lastHeroAttackerId = h.id;
                    enemy.lastHeroDamageAge = 0f;
                    enemy.bushRevealTimer = Mathf.Max(enemy.bushRevealTimer, 2.0f);
                    CancelRecall(enemy);
                    RecordEnemyHeroDamage(enemy, h.id, h.team);

                    if (tuning.isStandardMode)
                    {
                        AlertNearbyMinionsOnHeroAttack(h, enemy.team);
                    }

                    // On-hit items (Draconic Blade Heat, Banana Blade Crescent, etc.)
                    if (h.HasPassive(ItemPassiveFlags.DragonfireAndMoltenEdge) && enemy.hp > 0f)
                    {
                        AddOrRefreshHeat(enemy.heatEntries, h.id);
                        RecalcHeroStats(enemy, preserveHpRatio: true);
                    }
                    if (h.HasPassive(ItemPassiveFlags.CrescentStrike))
                    {
                        TriggerBananaCrescent(h, LaneTargetKind.Hero, enemy.id, enemy.motor.Position);
                    }

                    PlantDelayedBombOnHero(h, enemy);

                    h.phase = LanePhase.Recover;
                    h.phaseDuration = tuning.bombPlanterBasicRecover / asMult;
                    h.phaseTimer = h.phaseDuration;
                    return;
                }
            }

            // Illusions, minions, monsters, wards, and structures take normal immediate physical basic damage
            ApplyBasicStrikeToTarget(h, h.attackTargetKind, h.attackTargetId, h.attackDamage);

            h.phase = LanePhase.Recover;
            h.phaseDuration = tuning.bombPlanterBasicRecover / asMult;
            h.phaseTimer = h.phaseDuration;
        }

        private void PlantDelayedBombOnHero(HeroState planter, HeroState carrier)
        {
            if (planter == null || carrier == null || carrier.phase == LanePhase.Dead) return;

            float delay = Mathf.Max(0.25f, tuning.bombDelaySeconds);
            float baseDmg = tuning.bombDamageFormula.Evaluate(1, planter.attackDamage);
            float radius = tuning.bombRadiusFormula.Evaluate(1, planter.intelligence);

            bombs.Add(new BombState
            {
                id = AllocId(),
                planterHeroId = planter.id,
                planterTeam = planter.team,
                carrierHeroId = carrier.id,
                dropped = false,
                pos = carrier.motor.Position,
                timeLeft = delay,
                maxDuration = delay,
                basePhysicalDamage = baseDmg,
                radius = radius,
                ampBonus = 0f,
            });
            planter.bombsPlanted++;
            planter.telemetry.uniqueMechanicProcs++;

            PushEvent(LaneEventKind.BombPlant, planter.team, carrier.motor.Position, Vector2.up, radius * 0.45f, baseDmg, "BOMB PLANTED");
        }

        private void OnCarrierHeroDiedBombs(HeroState victim)
        {
            if (victim == null) return;
            for (int i = 0; i < bombs.Count; i++)
            {
                BombState b = bombs[i];
                if (!b.dropped && b.carrierHeroId == victim.id)
                {
                    b.dropped = true;
                    b.carrierHeroId = 0;
                    b.pos = victim.motor.Position;
                }
            }
        }

        private void DefuseBombsOwnedByPlanter(HeroState planter)
        {
            if (planter == null) return;
            int removed = 0;
            Vector2 lastPos = planter.motor.Position;
            for (int i = bombs.Count - 1; i >= 0; i--)
            {
                if (bombs[i].planterHeroId == planter.id)
                {
                    lastPos = bombs[i].pos;
                    bombs.RemoveAt(i);
                    removed++;
                }
            }
            if (removed > 0)
            {
                PushEvent(LaneEventKind.BombDefuse, planter.team, lastPos, Vector2.up, 1.4f, removed, $"DEFUSED x{removed}");
            }
        }

        private void TickBombs(float dt)
        {
            for (int i = bombs.Count - 1; i >= 0; i--)
            {
                if (i >= bombs.Count) continue;
                BombState b = bombs[i];

                HeroState planter = FindHeroById(b.planterHeroId);
                if (planter == null || planter.phase == LanePhase.Dead)
                {
                    bombs.RemoveAt(i);
                    continue;
                }

                if (!b.dropped)
                {
                    HeroState carrier = FindHeroById(b.carrierHeroId);
                    if (carrier == null || carrier.phase == LanePhase.Dead)
                    {
                        b.dropped = true;
                        b.carrierHeroId = 0;
                    }
                    else
                    {
                        b.pos = carrier.motor.Position;
                    }
                }

                b.timeLeft -= dt;
                if (b.timeLeft <= 0f)
                {
                    bombs.RemoveAt(i);
                    DetonateDelayedBomb(b, planter);
                }
            }
            DrainBombFarmingExplosions();
        }

        private void DetonateDelayedBomb(BombState b, HeroState planter)
        {
            if (b == null || planter == null || planter.phase == LanePhase.Dead) return;

            float totalDamage = Mathf.Max(0f, b.basePhysicalDamage * (1f + Mathf.Max(0f, b.ampBonus)));
            float r = Mathf.Max(0.5f, b.radius);
            float rSq = r * r;
            Vector2 center = b.pos;

            for (int hi = 0; hi < heroes.Count; hi++)
            {
                HeroState enemy = heroes[hi];
                if (enemy.team == b.planterTeam || enemy.phase == LanePhase.Dead || enemy.phase == LanePhase.ExecuteDash) continue;
                if ((enemy.motor.Position - center).sqrMagnitude <= rSq + 0.25f)
                {
                    DealDamageToHero(enemy, totalDamage, isMagic: false, isTrueDamage: false,
                        planter.id, planter.team, triggerMiravelWard: true, flags: DamageFlags.None);
                }
            }

            for (int ii = 0; ii < illusions.Count; ii++)
            {
                IllusionState ill = illusions[ii];
                if (ill.team != b.planterTeam && ill.hp > 0f && (ill.motor.Position - center).sqrMagnitude <= rSq + 0.25f)
                {
                    DealDamageToIllusion(ill, totalDamage, isMagic: false, planter.id, planter.team);
                }
            }

            for (int mi = minions.Count - 1; mi >= 0; mi--)
            {
                if (mi >= minions.Count) continue;
                MinionState m = minions[mi];
                if (m.team != b.planterTeam && m.hp > 0f && (m.motor.Position - center).sqrMagnitude <= rSq + 0.20f)
                {
                    DealDamageToMinion(m, totalDamage, isMagic: false, planter.id, planter.team, isOnHit: false);
                }
            }

            for (int mni = monsters.Count - 1; mni >= 0; mni--)
            {
                if (mni >= monsters.Count) continue;
                MonsterState mon = monsters[mni];
                if (mon.hp > 0f && (mon.motor.Position - center).sqrMagnitude <= (r + mon.radius) * (r + mon.radius))
                {
                    DealDamageToMonster(mon, totalDamage, isMagic: false, planter.id, isAoe: true, isOnHit: false);
                }
            }

            planter.bombsDetonated++;
            planter.telemetry.uniqueMechanicProcs++;
            PushEvent(LaneEventKind.BombDetonate, planter.team, center, Vector2.up, r, totalDamage, $"BOOM! {Mathf.RoundToInt(totalDamage)}");
        }

        private void EnqueueBombFarmingExplosion(HeroState planter, Vector2 center, int sourceEntityId)
        {
            if (planter == null || planter.heroId != LaneHeroId.BombPlanter) return;
            farmExplosionQueue.Enqueue(new FarmExplosionJob(planter.id, planter.team, center, sourceEntityId));
            DrainBombFarmingExplosions();
        }

        private void DrainBombFarmingExplosions()
        {
            if (drainingFarmExplosions) return;
            drainingFarmExplosions = true;
            try
            {
                int safety = 0;
                while (farmExplosionQueue.Count > 0 && safety++ < 256)
            {
                FarmExplosionJob job = farmExplosionQueue.Dequeue();
                HeroState planter = FindHeroById(job.planterHeroId);
                if (planter == null) continue;

                float dmg = tuning.bombFarmDamageFormula.Evaluate(1, planter.attackDamage);
                float r = tuning.bombFarmRadiusFormula.Evaluate(1, planter.intelligence);
                float rSq = r * r;
                Vector2 center = job.center;

                for (int hi = 0; hi < heroes.Count; hi++)
                {
                    HeroState enemy = heroes[hi];
                    if (enemy.team == job.planterTeam || enemy.phase == LanePhase.Dead || enemy.phase == LanePhase.ExecuteDash) continue;
                    if ((enemy.motor.Position - center).sqrMagnitude <= rSq + 0.25f)
                    {
                        DealDamageToHero(enemy, dmg, isMagic: false, isTrueDamage: false,
                            planter.id, job.planterTeam, triggerMiravelWard: true, flags: DamageFlags.None);
                    }
                }

                for (int ii = 0; ii < illusions.Count; ii++)
                {
                    IllusionState ill = illusions[ii];
                    if (ill.team != job.planterTeam && ill.hp > 0f && (ill.motor.Position - center).sqrMagnitude <= rSq + 0.25f)
                    {
                        DealDamageToIllusion(ill, dmg, isMagic: false, planter.id, job.planterTeam);
                    }
                }

                for (int mi = minions.Count - 1; mi >= 0; mi--)
                {
                    if (mi >= minions.Count) continue;
                    MinionState m = minions[mi];
                    if (m.id == job.sourceEntityId || m.team == job.planterTeam || m.hp <= 0f) continue;
                    if ((m.motor.Position - center).sqrMagnitude <= rSq + 0.20f)
                    {
                        DealDamageToMinion(m, dmg, isMagic: false, planter.id, job.planterTeam, isOnHit: false);
                    }
                }

                for (int mni = monsters.Count - 1; mni >= 0; mni--)
                {
                    if (mni >= monsters.Count) continue;
                    MonsterState mon = monsters[mni];
                    if (mon.id == job.sourceEntityId || mon.hp <= 0f) continue;
                    if ((mon.motor.Position - center).sqrMagnitude <= (r + mon.radius) * (r + mon.radius))
                    {
                        DealDamageToMonster(mon, dmg, isMagic: false, planter.id, isAoe: true, isOnHit: false);
                    }
                }

                // Structures never take Farming Explosion damage
                PushEvent(LaneEventKind.BombFarmExplosion, job.planterTeam, center, Vector2.up, r, dmg, "FARM BOOM");
                }
            }
            finally
            {
                drainingFarmExplosions = false;
            }
        }

        // ------------------------------------------------------------------
        // Q — Mutual Displacement
        // ------------------------------------------------------------------

        private bool TryCastBombPlanterQ(HeroState h, Vector2 cursorPoint)
        {
            if (h == null || h.rankQ <= 0 || h.cdQ > 0f) return false;

            LaneTargetKind bestKind = LaneTargetKind.None;
            int bestId = 0;
            Vector2 bestPos = Vector2.zero;
            float bestScore = float.MaxValue;
            Vector2 selfPos = h.motor.Position;
            float castRange = tuning.bombQCastRange;

            // Prioritize hostile heroes/illusions nearest cursor (then nearest hero to caster); otherwise nearest minion/monster
            for (int hi = 0; hi < heroes.Count; hi++)
            {
                HeroState enemy = heroes[hi];
                if (enemy.team == h.team || !IsHostileHeroTargetable(enemy)) continue;
                if (tuning.isStandardMode && !IsHeroVisibleToTeam(enemy, h.team)) continue;
                float dSelf = Vector2.Distance(selfPos, enemy.motor.Position);
                if (dSelf > castRange + 0.52f) continue;
                float score = Vector2.Distance(cursorPoint, enemy.motor.Position) + dSelf * 0.15f;
                if (score < bestScore)
                {
                    bestScore = score;
                    bestKind = LaneTargetKind.Hero;
                    bestId = enemy.id;
                    bestPos = enemy.motor.Position;
                }
            }

            if (bestKind == LaneTargetKind.None)
            {
                for (int ii = 0; ii < illusions.Count; ii++)
                {
                    IllusionState ill = illusions[ii];
                    if (ill.team == h.team || ill.hp <= 0f) continue;
                    float rad = ill.isLaserDecoy ? ill.decoyRadius : 0.50f;
                    float dSelf = Vector2.Distance(selfPos, ill.motor.Position);
                    if (dSelf > castRange + rad) continue;
                    float score = Vector2.Distance(cursorPoint, ill.motor.Position) + dSelf * 0.15f;
                    if (score < bestScore)
                    {
                        bestScore = score;
                        bestKind = LaneTargetKind.Hero;
                        bestId = ill.id;
                        bestPos = ill.motor.Position;
                    }
                }
            }

            if (bestKind == LaneTargetKind.None)
            {
                for (int mi = 0; mi < minions.Count; mi++)
                {
                    MinionState m = minions[mi];
                    if (m.team == h.team || m.hp <= 0f) continue;
                    float dSelf = Vector2.Distance(selfPos, m.motor.Position);
                    if (dSelf > castRange + 0.36f) continue;
                    float score = Vector2.Distance(cursorPoint, m.motor.Position) + dSelf * 0.25f;
                    if (score < bestScore)
                    {
                        bestScore = score;
                        bestKind = LaneTargetKind.Minion;
                        bestId = m.id;
                        bestPos = m.motor.Position;
                    }
                }

                for (int mni = 0; mni < monsters.Count; mni++)
                {
                    MonsterState mon = monsters[mni];
                    if (mon.hp <= 0f) continue;
                    float dSelf = Vector2.Distance(selfPos, mon.motor.Position);
                    if (dSelf > castRange + mon.radius) continue;
                    float score = Vector2.Distance(cursorPoint, mon.motor.Position) + dSelf * 0.25f;
                    if (score < bestScore)
                    {
                        bestScore = score;
                        bestKind = LaneTargetKind.Monster;
                        bestId = mon.id;
                        bestPos = mon.motor.Position;
                    }
                }
            }

            if (bestKind == LaneTargetKind.None) return false;
            if (!TryConsumeHeroAbilityResource(h, LaneAbilitySlot.Q)) return false;

            h.cdQ = ApplyRankedCdr(h, tuning.bombQCooldown, 0.65f, h.rankQ);
            h.maxCdQ = h.cdQ;
            RecordAbilityCast(h, LaneAbilitySlot.Q);
            OnHeroCastAbilityForCurse(h, false);

            Vector2 dir = DirectionTo(selfPos, bestPos, h.aimDir);
            h.aimDir = dir;
            float dmg = tuning.bombQDamageFormula.Evaluate(h.rankQ, h.strength);
            float enemyPush = tuning.bombQEnemyPushFormula.Evaluate(h.rankQ, h.strength);
            float selfPush = tuning.bombQSelfPushFormula.Evaluate(h.rankQ, h.agility);

            // Damage + knock back enemy
            ApplyMagicOrPhysicalToTarget(h, bestKind, bestId, dmg, isMagic: false, isBasicAttack: false);
            if (bestKind == LaneTargetKind.Hero)
            {
                HeroState enemy = FindHeroById(bestId);
                if (enemy != null && enemy.phase != LanePhase.Dead)
                {
                    ApplyDisplacementToHero(enemy, dir, enemyPush, h.id);
                }
                else
                {
                    for (int ii = 0; ii < illusions.Count; ii++)
                    {
                        if (illusions[ii].id == bestId && illusions[ii].hp > 0f && !illusions[ii].isLaserDecoy)
                        {
                            Vector2 movedIll = map.PushOut(illusions[ii].motor.Position, dir * enemyPush, BlueMainAlive(), RedMainAlive());
                            illusions[ii].motor.SetPositionPreserveSpeed(movedIll);
                            break;
                        }
                    }
                }
            }
            else if (bestKind == LaneTargetKind.Minion)
            {
                for (int mi = 0; mi < minions.Count; mi++)
                {
                    if (minions[mi].id == bestId && minions[mi].hp > 0f)
                    {
                        Vector2 movedMin = map.PushOut(minions[mi].motor.Position, dir * enemyPush, BlueMainAlive(), RedMainAlive(),
                            GetTeamBarricadeBlocker(minions[mi].team));
                        minions[mi].motor.SetPositionPreserveSpeed(movedMin);
                        break;
                    }
                }
            }
            else if (bestKind == LaneTargetKind.Monster)
            {
                MonsterState mon = FindMonsterById(bestId);
                if (mon != null && mon.hp > 0f)
                {
                    Vector2 movedMon = map.PushOut(mon.motor.Position, dir * (enemyPush * 0.75f), BlueMainAlive(), RedMainAlive());
                    mon.motor.SetPositionPreserveSpeed(movedMon);
                }
            }

            // Self-propel in opposite direction (blocked by Root and clamped safely by terrain, barricades, & W corridor)
            if (h.rootTimer <= 0f || IsCcImmune(h))
            {
                Func<Vector2, bool> extra = GetHeroExtraBlockedPredicate(h);
                Vector2 selfMoved = map.PushOut(h.motor.Position, -dir * selfPush, BlueMainAlive(), RedMainAlive(), extra);
                h.motor = new MovementMotor(selfMoved, AngleDegrees(dir));
                h.prevMotorPos = selfMoved;
            }

            h.phase = LanePhase.Recover;
            h.activeSlot = LaneAbilitySlot.Q;
            h.phaseDuration = 0.16f;
            h.phaseTimer = h.phaseDuration;
            PushEvent(LaneEventKind.BombQPush, h.team, bestPos, dir, 1.3f, dmg, "PUSH!");
            DrainBombFarmingExplosions();
            return true;
        }

        // ------------------------------------------------------------------
        // W — Free Temporary Wall Traversal & Restricted Corridor
        // ------------------------------------------------------------------

        private static float GetBombWallCooldown(HeroState h, int wallIndex)
        {
            if (h == null || wallIndex < 0) return 0f;
            for (int i = 0; i < h.bombWWallCdIds.Length; i++)
            {
                if (h.bombWWallCdIds[i] == wallIndex) return Mathf.Max(0f, h.bombWWallCdTimers[i]);
            }
            return 0f;
        }

        private static int GetHeroSnapWallIndex(HeroState h, out float wallCd)
        {
            wallCd = 0f;
            if (h == null || h.heroId != LaneHeroId.BombPlanter) return -1;
            if (h.bombWActive && h.bombWWallIndex >= 0) return h.bombWWallIndex;
            int bestIdx = -1;
            float bestCd = 0f;
            for (int i = 0; i < h.bombWWallCdIds.Length; i++)
            {
                if (h.bombWWallCdIds[i] >= 0 && h.bombWWallCdTimers[i] > bestCd)
                {
                    bestCd = h.bombWWallCdTimers[i];
                    bestIdx = h.bombWWallCdIds[i];
                }
            }
            wallCd = bestCd;
            return bestIdx;
        }

        private static void SetBombWallCooldown(HeroState h, int wallIndex, float seconds)
        {
            if (h == null || wallIndex < 0 || seconds <= 0f) return;
            int freeSlot = -1;
            int minSlot = 0;
            for (int i = 0; i < h.bombWWallCdIds.Length; i++)
            {
                if (h.bombWWallCdIds[i] == wallIndex)
                {
                    h.bombWWallCdTimers[i] = Mathf.Max(h.bombWWallCdTimers[i], seconds);
                    return;
                }
                if (h.bombWWallCdIds[i] < 0 && freeSlot < 0) freeSlot = i;
                if (h.bombWWallCdTimers[i] < h.bombWWallCdTimers[minSlot]) minSlot = i;
            }
            int idx = freeSlot >= 0 ? freeSlot : minSlot;
            h.bombWWallCdIds[idx] = wallIndex;
            h.bombWWallCdTimers[idx] = seconds;
        }

        private void UpdateBombPlanterWHazardPreview(HeroState h)
        {
            if (h == null || h.heroId != LaneHeroId.BombPlanter) return;
            if (h.phase == LanePhase.Dead || h.rankW <= 0 || h.cdW > 0f || h.bombWActive || h.bombWJumping || map.NavGrid == null)
            {
                h.bombWCanJump = false;
                h.bombWPreviewLandPos = Vector2.zero;
                return;
            }
            float maxThick = tuning.bombWMaxThicknessFormula.Evaluate(h.rankW, h.agility);
            if (map.NavGrid.TryFindWallJump(h.motor.Position, h.aimDir, tuning.bombWApproachRange, maxThick,
                    tuning.bombWCorridorWidth, GetBarricadeOnlyBlocker(h), out LaneNavGrid.WallJumpPlan plan) &&
                GetBombWallCooldown(h, plan.wallPolyIndex) <= 0f)
            {
                h.bombWCanJump = true;
                h.bombWPreviewLandPos = plan.landingPos;
            }
            else
            {
                h.bombWCanJump = false;
                h.bombWPreviewLandPos = Vector2.zero;
            }
        }

        private void TryCastBombPlanterW(HeroState h, Vector2 cursorPoint)
        {
            if (h == null || h.heroId != LaneHeroId.BombPlanter || h.rankW <= 0) return;
            // Completely free (0 Mana) both entering AND returning; block overlapping jumps
            if (h.bombWJumping) return;

            if (h.bombWActive)
            {
                StartBombWReturnJump(h);
                return;
            }

            if (h.cdW > 0f || map.NavGrid == null) return;
            if (h.rootTimer > 0f && !IsCcImmune(h)) return;

            Vector2 dir = DirectionTo(h.motor.Position, cursorPoint, h.aimDir);
            float maxThick = tuning.bombWMaxThicknessFormula.Evaluate(h.rankW, h.agility);
            if (!map.NavGrid.TryFindWallJump(h.motor.Position, dir, tuning.bombWApproachRange, maxThick,
                    tuning.bombWCorridorWidth, GetBarricadeOnlyBlocker(h), out LaneNavGrid.WallJumpPlan plan))
            {
                PushEvent(LaneEventKind.BombWJump, h.team, h.motor.Position, dir, 0.9f, 0f, "NO WALL");
                return;
            }
            if (GetBombWallCooldown(h, plan.wallPolyIndex) > 0f)
            {
                PushEvent(LaneEventKind.BombWJump, h.team, h.motor.Position, dir, 0.9f, 0f, "WALL CD");
                return;
            }

            float jumpSpeed = Mathf.Max(2f, tuning.bombWJumpSpeedFormula.Evaluate(h.rankW, h.agility));
            float dist = Vector2.Distance(h.motor.Position, plan.landingPos);
            float jumpDur = Mathf.Clamp(dist / jumpSpeed, 0.14f, 0.65f);

            ClearAttackAndRoute(h);
            h.aimDir = plan.jumpDir;
            h.motor = new MovementMotor(h.motor.Position, AngleDegrees(h.aimDir));
            h.bombWJumping = true;
            h.bombWReturning = false;
            h.bombWWallIndex = plan.wallPolyIndex;
            h.bombWOriginPos = plan.originPos;
            h.bombWLandingPos = plan.landingPos;
            h.bombWInitialJumpDir = plan.jumpDir;
            h.bombWJumpStartPos = h.motor.Position;
            h.bombWJumpEndPos = plan.landingPos;
            h.bombWMaxDuration = Mathf.Max(0.5f, tuning.bombWFixedDuration);
            h.bombWTimeLeft = h.bombWMaxDuration;
            h.bombWCanJump = false;

            h.phase = LanePhase.Casting;
            h.activeSlot = LaneAbilitySlot.W;
            h.phaseDuration = jumpDur;
            h.phaseTimer = jumpDur;
            RecordAbilityCast(h, LaneAbilitySlot.W);
            OnHeroCastAbilityForCurse(h, false);
            PushEvent(LaneEventKind.BombWJump, h.team, h.motor.Position, plan.jumpDir, 1.2f, 0f, "WALL HOP");
        }

        private void StartBombWReturnJump(HeroState h)
        {
            if (h == null || !h.bombWActive || h.bombWJumping) return;

            if (h.phase == LanePhase.BarricadeRun)
            {
                EndBombPlanterBarricadeRun(h, cancelled: true);
            }
            else if (h.phase == LanePhase.Channeling)
            {
                InterruptChannel(h);
            }

            Vector2 initDir = h.bombWInitialJumpDir.sqrMagnitude > 0.001f ? h.bombWInitialJumpDir : (h.bombWLandingPos - h.bombWOriginPos).normalized;
            float maxThick = tuning.bombWMaxThicknessFormula.Evaluate(Mathf.Max(1, h.rankW), h.agility);
            Vector2 safeReturn = map.NavGrid != null
                ? map.NavGrid.FindDynamicReturnSpot(h.bombWWallIndex, h.motor.Position, h.bombWOriginPos, initDir, maxThick, GetBarricadeOnlyBlocker(h))
                : map.NearestWalkable(h.bombWOriginPos, BlueMainAlive(), RedMainAlive());

            float jumpSpeed = Mathf.Max(2f, tuning.bombWJumpSpeedFormula.Evaluate(Mathf.Max(1, h.rankW), h.agility));
            float dist = Vector2.Distance(h.motor.Position, safeReturn);
            float jumpDur = Mathf.Clamp(dist / jumpSpeed, 0.14f, 0.65f);
            Vector2 dir = DirectionTo(h.motor.Position, safeReturn, -h.aimDir);

            ClearAttackAndRoute(h);
            h.aimDir = dir;
            h.motor = new MovementMotor(h.motor.Position, AngleDegrees(h.aimDir));
            h.bombWJumping = true;
            h.bombWReturning = true;
            h.bombWJumpStartPos = h.motor.Position;
            h.bombWJumpEndPos = safeReturn;
            h.phase = LanePhase.Casting;
            h.activeSlot = LaneAbilitySlot.W;
            h.phaseDuration = jumpDur;
            h.phaseTimer = jumpDur;
            PushEvent(LaneEventKind.BombWJump, h.team, h.motor.Position, dir, 1.2f, 0f, "RETURN HOP");
        }

        private void TickBombWJumpCasting(HeroState h, float dt)
        {
            h.phaseTimer -= dt;
            float progress = h.phaseDuration > 0.001f ? 1f - Mathf.Clamp01(h.phaseTimer / h.phaseDuration) : 1f;
            Vector2 nextPos = Vector2.Lerp(h.bombWJumpStartPos, h.bombWJumpEndPos, progress);
            h.motor.SetPositionPreserveSpeed(nextPos);
            h.prevMotorPos = nextPos;

            if (h.phaseTimer > 0f) return;

            h.motor.SetPositionPreserveSpeed(h.bombWJumpEndPos);
            h.prevMotorPos = h.bombWJumpEndPos;
            h.bombWJumping = false;
            h.phase = LanePhase.Idle;
            h.activeSlot = LaneAbilitySlot.None;

            if (!h.bombWReturning)
            {
                h.bombWActive = true;
            }
            else
            {
                int wIdx = h.bombWWallIndex;
                h.bombWActive = false;
                h.bombWReturning = false;
                h.bombWWallIndex = -1;
                h.bombWTimeLeft = 0f;
                h.bombWMaxDuration = 0f;
                h.cdW = ApplyRankedCdr(h, tuning.bombWCooldown, 0.90f, Mathf.Max(1, h.rankW));
                h.maxCdW = h.cdW;
                SetBombWallCooldown(h, wIdx, tuning.bombWPerWallCooldown);
            }
        }

        private void TickBombPlanterW(HeroState h, float dt)
        {
            if (h == null || h.heroId != LaneHeroId.BombPlanter) return;
            for (int i = 0; i < h.bombWWallCdIds.Length; i++)
            {
                if (h.bombWWallCdIds[i] >= 0)
                {
                    h.bombWWallCdTimers[i] -= dt;
                    if (h.bombWWallCdTimers[i] <= 0f)
                    {
                        h.bombWWallCdIds[i] = -1;
                        h.bombWWallCdTimers[i] = 0f;
                    }
                }
            }
            if (h.phase == LanePhase.Dead) return;

            if (h.bombWActive && !h.bombWJumping)
            {
                EnforceBombWCorridor(h);
                h.bombWTimeLeft = Mathf.Max(0f, h.bombWTimeLeft - dt);
                if (h.bombWTimeLeft <= 0f)
                {
                    // Approved Stage 3 rule: natural [W] expiry ends cleanly in-place without snapping back
                    int wIdx = h.bombWWallIndex;
                    h.bombWActive = false;
                    h.bombWReturning = false;
                    h.bombWWallIndex = -1;
                    h.bombWTimeLeft = 0f;
                    h.bombWMaxDuration = 0f;
                    h.cdW = ApplyRankedCdr(h, tuning.bombWCooldown, 0.90f, Mathf.Max(1, h.rankW));
                    h.maxCdW = h.cdW;
                    SetBombWallCooldown(h, wIdx, tuning.bombWPerWallCooldown);
                }
            }

            UpdateBombPlanterWHazardPreview(h);
        }

        private bool IsPointInsideBombWCorridor(HeroState h, Vector2 p)
        {
            if (h == null || !h.bombWActive || h.bombWReturning || map.NavGrid == null || h.bombWWallIndex < 0) return true;
            if (map.NavGrid.IsInsideWallPolygon(h.bombWWallIndex, p)) return false;
            map.NavGrid.ClosestPointOnWallPolygon(h.bombWWallIndex, p, out float edgeDist);
            if (edgeDist > tuning.bombWCorridorWidth + 0.12f) return false;
            if (Vector2.Distance(p, h.bombWLandingPos) > tuning.bombWMaxCorridorReach) return false;
            return true;
        }

        private void EnforceBombWCorridor(HeroState h)
        {
            if (h == null || !h.bombWActive || h.bombWJumping || h.bombWReturning || map.NavGrid == null || h.bombWWallIndex < 0) return;
            Vector2 p = h.motor.Position;
            if (IsPointInsideBombWCorridor(h, p) && map.NavGrid.IsWalkable(p)) return;

            Vector2 clamped = ClampPointIntoBombWCorridor(h, p);
            h.motor.SetPositionPreserveSpeed(clamped);
            h.prevMotorPos = clamped;
        }

        private Vector2 ClampPointIntoBombWCorridor(HeroState h, Vector2 p)
        {
            Vector2 cand = p;
            Vector2 deltaReach = cand - h.bombWLandingPos;
            if (deltaReach.magnitude > tuning.bombWMaxCorridorReach)
            {
                cand = h.bombWLandingPos + deltaReach.normalized * (tuning.bombWMaxCorridorReach - 0.15f);
            }

            Vector2 edgePt = map.NavGrid.ClosestPointOnWallPolygon(h.bombWWallIndex, cand, out float dist);
            if (dist > tuning.bombWCorridorWidth)
            {
                Vector2 dir = (cand - edgePt).sqrMagnitude > 0.0001f ? (cand - edgePt).normalized : DirectionTo(h.bombWOriginPos, h.bombWLandingPos, Vector2.right);
                cand = edgePt + dir * (tuning.bombWCorridorWidth - 0.15f);
            }

            if (map.NavGrid.IsWalkable(cand) && IsPointInsideBombWCorridor(h, cand)) return cand;

            Vector2 found = map.NavGrid.NearestWalkable(cand, false, q => !IsPointInsideBombWCorridor(h, q));
            return IsPointInsideBombWCorridor(h, found) ? found : h.bombWLandingPos;
        }

        private void ClearBombPlanterStateOnDeath(HeroState h)
        {
            if (h == null) return;
            h.bombWActive = false;
            h.bombWJumping = false;
            h.bombWReturning = false;
            h.bombWWallIndex = -1;
            h.bombWTimeLeft = 0f;
            h.bombWMaxDuration = 0f;
            h.bombWCanJump = false;
            h.bombRStreak = 0;
            h.bombRChecksSpawned = 0;
            h.bombRTotalChecks = 0;
            h.bombRNextCheckTimer = 0f;
        }

        // ------------------------------------------------------------------
        // E — Provocation (Stationary Channel, FoW Reveal, Item-HP Duration)
        // ------------------------------------------------------------------

        private void TryCastBombPlanterE(HeroState h)
        {
            if (h == null || h.heroId != LaneHeroId.BombPlanter || h.rankE <= 0 || h.cdE > 0f) return;
            if (!TryConsumeHeroAbilityResource(h, LaneAbilitySlot.E)) return;

            ClearAttackAndRoute(h);
            h.cdE = ApplyRankedCdr(h, tuning.bombECooldown, 0.80f, h.rankE);
            h.maxCdE = h.cdE;
            h.phase = LanePhase.Channeling;
            h.activeSlot = LaneAbilitySlot.E;
            // Approved scaling: max channel duration scales linearly with bonus Health from items ONLY
            h.phaseDuration = tuning.bombEMaxDurationFormula.Evaluate(h.rankE, h.itemBonusHp);
            h.phaseTimer = h.phaseDuration;
            RecordAbilityCast(h, LaneAbilitySlot.E);
            OnHeroCastAbilityForCurse(h, false);
        }

        private void TickBombPlanterEChannel(HeroState h, float dt)
        {
            float ampPerSec = tuning.bombEAmpPerSecFormula.Evaluate(Mathf.Max(1, h.rankE), h.intelligence);
            float rad = tuning.bombERadiusFormula.Evaluate(Mathf.Max(1, h.rankE), h.intelligence);
            float radSq = rad * rad;
            Vector2 center = h.motor.Position;

            for (int i = 0; i < bombs.Count; i++)
            {
                BombState b = bombs[i];
                if (b.planterHeroId != h.id || b.dropped) continue;
                HeroState carrier = FindHeroById(b.carrierHeroId);
                if (carrier == null || carrier.phase == LanePhase.Dead) continue;
                if ((carrier.motor.Position - center).sqrMagnitude <= radSq)
                {
                    // Additive amplification survives interruption/channel end; never exponential or on dropped bombs
                    b.ampBonus += ampPerSec * dt;
                }
            }

            h.phaseTimer -= dt;
            if (h.phaseTimer <= 0f)
            {
                h.phase = LanePhase.Idle;
                h.activeSlot = LaneAbilitySlot.None;
                h.phaseTimer = 0f;
                h.phaseDuration = 0f;
            }
        }

        // ------------------------------------------------------------------
        // R — Barricade Run, Per-Actor Barricades & Fast Timing Checks
        // ------------------------------------------------------------------

        private void TryCastBombPlanterR(HeroState h, Vector2 cursorPoint)
        {
            if (h == null || h.heroId != LaneHeroId.BombPlanter || h.rankR <= 0) return;

            if (h.phase == LanePhase.BarricadeRun)
            {
                EndBombPlanterBarricadeRun(h, cancelled: true);
                return;
            }

            if (h.cdR > 0f) return;

            // Can only be activated while actively running!
            float minRunSpeed = Mathf.Max(0.30f, h.moveSpeed * 0.25f);
            bool isRunning = h.motor.IsMoving && h.motor.Speed >= minRunSpeed && (h.rootTimer <= 0f || IsCcImmune(h));
            if (!isRunning)
            {
                PushEvent(LaneEventKind.CcBlocked, h.team, h.motor.Position, Vector2.up, 0.9f, 0f, "MUST BE RUNNING");
                return;
            }

            if (!TryConsumeHeroAbilityResource(h, LaneAbilitySlot.R)) return;

            Vector2 headingVec = new Vector2(Mathf.Sin(h.motor.HeadingDegrees * Mathf.Deg2Rad), Mathf.Cos(h.motor.HeadingDegrees * Mathf.Deg2Rad));
            Vector2 moveTarget = (h.motor.NextWaypointIndex < h.motor.Route.Count)
                ? h.motor.Route[h.motor.NextWaypointIndex]
                : h.motor.Destination;
            Vector2 runDir = DirectionTo(h.motor.Position, moveTarget, headingVec);
            h.bombRDir = runDir.normalized;
            h.aimDir = h.bombRDir;
            ClearAttackIntent(h);
            h.motor.Stop();
            h.motor = new MovementMotor(h.motor.Position, AngleDegrees(h.bombRDir));

            h.cdR = ApplyRankedCdr(h, tuning.bombRCooldown, 4.0f, h.rankR);
            h.maxCdR = h.cdR;
            h.phase = LanePhase.BarricadeRun;
            h.activeSlot = LaneAbilitySlot.R;
            h.unstoppableActive = true;
            h.phaseDuration = tuning.bombRRunDuration;
            h.phaseTimer = tuning.bombRRunDuration;

            int totalChecks = Mathf.Clamp(2 + h.rankR, 3, 6);
            h.bombRTotalChecks = totalChecks;
            h.bombRChecksSpawned = 0;
            h.bombRStreak = 0;
            h.bombRCheckInterval = (tuning.bombRRunDuration - 0.14f) / totalChecks;
            h.bombRCheckDuration = Mathf.Clamp(h.bombRCheckInterval * 0.88f, 0.36f, 0.56f);
            h.bombRNextCheckTimer = 0.06f;

            RecordAbilityCast(h, LaneAbilitySlot.R);
            OnHeroCastAbilityForCurse(h, false);
        }

        private void EndBombPlanterBarricadeRun(HeroState h, bool cancelled)
        {
            if (h == null || h.phase != LanePhase.BarricadeRun) return;
            h.unstoppableActive = false;
            h.phase = LanePhase.Idle;
            h.activeSlot = LaneAbilitySlot.None;
            h.phaseTimer = 0f;
            h.phaseDuration = 0f;
            h.bombRStreak = 0;
            h.motor.Stop();
            CancelActiveTimingChecksForActor(h.id, TimingCheckKind.PlanterBarricade);
            if (cancelled)
            {
                PushEvent(LaneEventKind.TimingCheckResult, h.team, h.motor.Position, Vector2.up, 0.9f, 0f, "RUN CANCELLED");
            }
        }

        private void TickBombPlanterBarricadeRun(HeroState h, float dt)
        {
            if (h == null || h.phase != LanePhase.BarricadeRun) return;

            h.unstoppableActive = true;
            float rushMult = (h.fountainRushTimer > 0f && tuning.fountainDepartureDuration > 0.01f)
                ? (1f + tuning.fountainDepartureBonusRatio * (h.fountainRushTimer / tuning.fountainDepartureDuration))
                : 1f;
            float runSpeed = Mathf.Max(1.0f, h.moveSpeed * rushMult);
            Vector2 delta = h.bombRDir * (runSpeed * dt);
            Vector2 nextPos = h.motor.Position + delta;

            if (!map.IsWalkable(nextPos, BlueMainAlive(), RedMainAlive(), GetHeroExtraBlockedPredicate(h)))
            {
                EndBombPlanterBarricadeRun(h, cancelled: false);
                return;
            }

            h.motor.SetPositionPreserveSpeed(nextPos);
            h.aimDir = h.bombRDir;

            if (h.bombRChecksSpawned < h.bombRTotalChecks)
            {
                h.bombRNextCheckTimer -= dt;
                if (h.bombRNextCheckTimer <= 0f)
                {
                    for (int c = 0; c < activeTimingChecks.Count; c++)
                    {
                        if (activeTimingChecks[c].actorHeroId == h.id && activeTimingChecks[c].kind == TimingCheckKind.PlanterBarricade)
                        {
                            h.bombRStreak = 0;
                            break;
                        }
                    }
                    CancelActiveTimingChecksForActor(h.id, TimingCheckKind.PlanterBarricade);
                    SpawnTimingCheck(h.id, h.team, TimingCheckKind.PlanterBarricade, 0,
                        h.bombRCheckDuration, tuning.bombRCheckSweetStart, tuning.bombRCheckSweetEnd, h.bombRStreak);
                    h.bombRChecksSpawned++;
                    h.bombRNextCheckTimer += h.bombRCheckInterval;
                }
            }

            h.phaseTimer -= dt;
            if (h.phaseTimer <= 0f)
            {
                EndBombPlanterBarricadeRun(h, cancelled: false);
            }
        }

        private void SpawnTimingCheck(
            int actorHeroId,
            LaneTeam actorTeam,
            TimingCheckKind kind,
            int barricadeId,
            float duration,
            float sweetStart,
            float sweetEnd,
            int streakCount)
        {
            activeTimingChecks.Add(new TimingCheckState
            {
                id = AllocId(),
                actorHeroId = actorHeroId,
                actorTeam = actorTeam,
                kind = kind,
                barricadeId = barricadeId,
                elapsed = 0f,
                duration = Mathf.Clamp(duration, 0.35f, 0.65f),
                sweetStart = Mathf.Clamp01(sweetStart),
                sweetEnd = Mathf.Clamp01(sweetEnd),
                streakAtStart = streakCount,
            });
        }

        private void CancelActiveTimingChecksForActor(int actorHeroId, TimingCheckKind? filterKind = null)
        {
            for (int i = activeTimingChecks.Count - 1; i >= 0; i--)
            {
                if (activeTimingChecks[i].actorHeroId == actorHeroId &&
                    (!filterKind.HasValue || activeTimingChecks[i].kind == filterKind.Value))
                {
                    activeTimingChecks.RemoveAt(i);
                }
            }
        }

        private void ProcessTimingCheckOrder(HeroState actor)
        {
            if (actor == null || actor.phase == LanePhase.Dead) return;
            for (int i = 0; i < activeTimingChecks.Count; i++)
            {
                TimingCheckState chk = activeTimingChecks[i];
                if (chk.actorHeroId != actor.id) continue;

                float norm = chk.duration > 0.001f ? Mathf.Clamp01(chk.elapsed / chk.duration) : 0f;
                bool success = norm >= chk.sweetStart && norm <= chk.sweetEnd;
                activeTimingChecks.RemoveAt(i);
                ResolveTimingCheckOutcome(actor, chk, success);
                return;
            }
        }

        private void ResolveTimingCheckOutcome(HeroState actor, TimingCheckState chk, bool success)
        {
            if (actor != null)
            {
                if (success)
                {
                    actor.timingChecksPassed++;
                    actor.telemetry.uniqueMechanicProcs++;
                }
                else actor.timingChecksFailed++;
            }
            if (chk.kind == TimingCheckKind.PlanterBarricade)
            {
                if (actor != null && actor.phase == LanePhase.BarricadeRun && success)
                {
                    actor.bombRStreak++;
                    SpawnValidatedBarricade(actor);
                    PushEvent(LaneEventKind.TimingCheckResult, actor.team, actor.motor.Position, Vector2.up, 1.1f, 1f,
                        $"BARRICADE! x{actor.bombRStreak}");
                }
                else
                {
                    if (actor != null) actor.bombRStreak = 0;
                    if (actor != null)
                    {
                        PushEvent(LaneEventKind.TimingCheckResult, actor.team, actor.motor.Position, Vector2.up, 0.9f, 0f, "MISS");
                    }
                }
                return;
            }

            // Enemy crossing a barricade
            BarricadeState bar = FindBarricadeById(chk.barricadeId);
            if (bar == null) return;
            bar.attemptedHeroIds.Add(chk.actorHeroId);
            if (success)
            {
                bar.passedHeroIds.Add(chk.actorHeroId);
                if (actor != null)
                {
                    PushEvent(LaneEventKind.TimingCheckResult, actor.team, actor.motor.Position, Vector2.up, 1.0f, 1f, "VAULTED!");
                }
            }
            else
            {
                bar.failedHeroIds.Add(chk.actorHeroId);
                if (actor != null)
                {
                    if (actor.motor.IsMoving)
                    {
                        Vector2 dest = actor.motor.Destination;
                        TryRouteHero(actor, dest);
                    }
                    PushEvent(LaneEventKind.TimingCheckResult, actor.team, actor.motor.Position, Vector2.up, 1.0f, 0f, "BLOCKED!");
                }
            }
        }

        private void SpawnValidatedBarricade(HeroState planter)
        {
            Vector2 normDir = planter.bombRDir.sqrMagnitude > 0.0001f ? planter.bombRDir.normalized : Vector2.right;
            Vector2 tangDir = new Vector2(-normDir.y, normDir.x);
            Vector2 candCenter = map.ClampInsideLane(planter.motor.Position - normDir * 1.15f);

            // Prevent trapping inside fountain or non-floor void
            if (map.IsInFountain(LaneTeam.Blue, candCenter) || map.IsInFountain(LaneTeam.Red, candCenter))
            {
                return;
            }
            if (map.NavGrid != null && !map.NavGrid.IsInsideFloor(candCenter))
            {
                return;
            }

            float halfW = tuning.bombRBarricadeWidthFormula.Evaluate(Mathf.Max(1, planter.rankR), planter.strength) * 0.5f;
            float baseLife = tuning.bombRBarricadeLifespanFormula.Evaluate(Mathf.Max(1, planter.rankR), planter.strength);
            float streakMult = 1f + Mathf.Max(0, planter.bombRStreak - 1) * tuning.bombRStreakLifespanBonus;
            float life = baseLife * streakMult;

            var bar = new BarricadeState
            {
                id = AllocId(),
                ownerHeroId = planter.id,
                team = planter.team,
                center = candCenter,
                normal = normDir,
                tangent = tangDir,
                halfWidth = halfW,
                halfThickness = tuning.bombBarricadeHalfThickness,
                timeLeft = life,
                maxDuration = life,
            };
            barricades.Add(bar);

            // Gently push overlapping enemy units off the barrier centerline so no unit becomes permanently wedged inside
            for (int hi = 0; hi < heroes.Count; hi++)
            {
                HeroState other = heroes[hi];
                if (other.team == bar.team || other.phase == LanePhase.Dead) continue;
                if (bar.OverlapsPoint(other.motor.Position, 0.30f))
                {
                    float sideSign = Vector2.Dot(other.motor.Position - bar.center, bar.normal) >= 0f ? 1f : -1f;
                    Vector2 push = bar.normal * (sideSign * (bar.halfThickness + 0.55f));
                    Vector2 nudged = map.PushOut(other.motor.Position, push, BlueMainAlive(), RedMainAlive(), GetHeroExtraBlockedPredicate(other));
                    other.motor.SetPositionPreserveSpeed(nudged);
                }
            }

            PushEvent(LaneEventKind.BarricadePlaced, planter.team, candCenter, normDir, halfW, life, string.Empty);
        }

        private BarricadeState FindBarricadeById(int id)
        {
            for (int i = 0; i < barricades.Count; i++)
            {
                if (barricades[i].id == id) return barricades[i];
            }
            return null;
        }

        private void TickTimingChecksAndBarricades(float dt)
        {
            // Tick barricades independently (they persist even after Bomb Planter dies!)
            for (int i = barricades.Count - 1; i >= 0; i--)
            {
                barricades[i].timeLeft -= dt;
                if (barricades[i].timeLeft <= 0f)
                {
                    int expiredId = barricades[i].id;
                    barricades.RemoveAt(i);
                    for (int c = activeTimingChecks.Count - 1; c >= 0; c--)
                    {
                        if (activeTimingChecks[c].barricadeId == expiredId)
                        {
                            activeTimingChecks.RemoveAt(c);
                        }
                    }
                }
            }

            // Advance active timing checks & time out missed checks
            for (int i = activeTimingChecks.Count - 1; i >= 0; i--)
            {
                TimingCheckState chk = activeTimingChecks[i];
                chk.elapsed += dt;
                if (chk.elapsed >= chk.duration)
                {
                    activeTimingChecks.RemoveAt(i);
                    HeroState actor = FindHeroById(chk.actorHeroId);
                    ResolveTimingCheckOutcome(actor, chk, success: false);
                }
            }

            // Trigger speed-adaptive EnemyCrossBarricade checks early enough so passing requires zero stop
            if (barricades.Count == 0) return;

            for (int hi = 0; hi < heroes.Count; hi++)
            {
                HeroState e = heroes[hi];
                if (e.phase == LanePhase.Dead) continue;

                bool alreadyHasCheck = false;
                for (int c = 0; c < activeTimingChecks.Count; c++)
                {
                    if (activeTimingChecks[c].actorHeroId == e.id)
                    {
                        alreadyHasCheck = true;
                        break;
                    }
                }
                if (alreadyHasCheck) continue;

                float approachSpeed = Mathf.Max(1.0f, e.motor.Speed > 0.2f ? e.motor.Speed : e.moveSpeed);
                float checkDur = Mathf.Clamp(tuning.bombBarricadeCrossCheckDuration, 0.35f, 0.65f);
                float triggerPerpDist = Mathf.Max(2.15f, approachSpeed * (checkDur * 1.05f) + tuning.bombBarricadeHalfThickness + 0.65f);

                for (int bi = 0; bi < barricades.Count; bi++)
                {
                    BarricadeState b = barricades[bi];
                    if (e.team == b.team || b.attemptedHeroIds.Contains(e.id)) continue;

                    Vector2 rel = e.motor.Position - b.center;
                    float along = Mathf.Abs(Vector2.Dot(rel, b.tangent));
                    if (along > b.halfWidth + 0.90f) continue;

                    float signedPerp = Vector2.Dot(rel, b.normal);
                    float perp = Mathf.Abs(signedPerp);
                    if (perp > triggerPerpDist) continue;

                    bool movingToward = false;
                    if (e.motor.IsMoving)
                    {
                        Vector2 moveDir = DirectionTo(e.motor.Position, e.motor.Destination, Vector2.zero);
                        Vector2 towardBarDir = (b.center - e.motor.Position).normalized;
                        float perpDir = Vector2.Dot(moveDir, b.normal) * (signedPerp >= 0f ? -1f : 1f);
                        movingToward = perpDir > 0.12f || Vector2.Dot(moveDir, towardBarDir) > 0.25f;
                    }
                    if (!movingToward && perp > b.halfThickness + 0.95f) continue;

                    b.attemptedHeroIds.Add(e.id);
                    SpawnTimingCheck(e.id, e.team, TimingCheckKind.EnemyCrossBarricade, b.id,
                        checkDur, tuning.bombBarricadeCrossSweetStart, tuning.bombBarricadeCrossSweetEnd, 0);
                    break;
                }
            }
        }

        // ------------------------------------------------------------------
        // Team-Aware & Individual-Aware Collision / Nav Predicates
        // ------------------------------------------------------------------

        private bool IsHeroBlockedByAnyBarricade(HeroState h, Vector2 p, float pad)
        {
            if (h == null || barricades.Count == 0) return false;
            for (int i = 0; i < barricades.Count; i++)
            {
                BarricadeState b = barricades[i];
                if (b.team == h.team) continue;
                if (b.passedHeroIds.Contains(h.id)) continue;
                if (b.failedHeroIds.Contains(h.id))
                {
                    if (b.OverlapsPoint(p, pad)) return true;
                }
                else
                {
                    // Prevent walking completely across an unresolved barricade before completing the timing check
                    Vector2 rel = p - b.center;
                    float along = Mathf.Abs(Vector2.Dot(rel, b.tangent));
                    float across = Mathf.Abs(Vector2.Dot(rel, b.normal));
                    if (along <= b.halfWidth + pad && across <= b.halfThickness + 0.22f)
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private Func<Vector2, bool> GetBarricadeOnlyBlocker(HeroState h)
        {
            if (h == null || barricades.Count == 0) return null;
            bool anyEnemyBar = false;
            for (int i = 0; i < barricades.Count; i++)
            {
                if (barricades[i].team != h.team && !barricades[i].passedHeroIds.Contains(h.id))
                {
                    anyEnemyBar = true;
                    break;
                }
            }
            if (!anyEnemyBar) return null;
            return p => IsHeroBlockedByAnyBarricade(h, p, 0.34f);
        }

        private Func<Vector2, bool> GetHeroExtraBlockedPredicate(HeroState h)
        {
            if (h == null) return null;
            bool inW = h.heroId == LaneHeroId.BombPlanter && h.bombWActive && !h.bombWReturning && map.NavGrid != null;
            Func<Vector2, bool> barBlock = GetBarricadeOnlyBlocker(h);
            if (!inW) return barBlock;
            if (barBlock == null) return p => !IsPointInsideBombWCorridor(h, p);
            return p => !IsPointInsideBombWCorridor(h, p) || barBlock(p);
        }

        private Func<Vector2, bool> GetTeamBarricadeBlocker(LaneTeam unitTeam)
        {
            if (barricades.Count == 0) return null;
            bool anyEnemyBar = false;
            for (int i = 0; i < barricades.Count; i++)
            {
                if (barricades[i].team != unitTeam) { anyEnemyBar = true; break; }
            }
            if (!anyEnemyBar) return null;
            return p =>
            {
                for (int i = 0; i < barricades.Count; i++)
                {
                    BarricadeState b = barricades[i];
                    if (b.team != unitTeam && b.OverlapsPoint(p, 0.32f)) return true;
                }
                return false;
            };
        }

        private void ResolveBarricadeCollisionForHero(HeroState h)
        {
            if (h == null || h.phase == LanePhase.Dead || barricades.Count == 0) return;
            for (int i = 0; i < barricades.Count; i++)
            {
                BarricadeState b = barricades[i];
                if (b.team == h.team || b.passedHeroIds.Contains(h.id)) continue;

                Vector2 rel = h.motor.Position - b.center;
                float along = Vector2.Dot(rel, b.tangent);
                float signedPerp = Vector2.Dot(rel, b.normal);
                float pad = b.failedHeroIds.Contains(h.id) ? 0.36f : 0.24f;
                if (Mathf.Abs(along) <= b.halfWidth + 0.32f && Mathf.Abs(signedPerp) <= b.halfThickness + pad)
                {
                    float pushSign = signedPerp >= 0f ? 1f : -1f;
                    Vector2 corrected = b.center + b.tangent * along + b.normal * (pushSign * (b.halfThickness + pad + 0.06f));
                    Vector2 safe = map.NearestWalkable(corrected, BlueMainAlive(), RedMainAlive());
                    h.motor.SetPositionPreserveSpeed(safe);
                    h.prevMotorPos = safe;
                }
            }
        }

        private void ResolveBarricadeCollisionForMinion(MinionState m)
        {
            if (m == null || m.hp <= 0f || barricades.Count == 0) return;
            Func<Vector2, bool> minionBarBlock = GetTeamBarricadeBlocker(m.team);
            for (int i = 0; i < barricades.Count; i++)
            {
                BarricadeState b = barricades[i];
                if (b.team == m.team) continue;
                Vector2 rel = m.motor.Position - b.center;
                float along = Vector2.Dot(rel, b.tangent);
                float signedPerp = Vector2.Dot(rel, b.normal);
                if (Mathf.Abs(along) <= b.halfWidth + 0.30f && Mathf.Abs(signedPerp) <= b.halfThickness + 0.32f)
                {
                    float pushSign = signedPerp >= 0f ? 1f : -1f;
                    Vector2 corrected = b.center + b.tangent * along + b.normal * (pushSign * (b.halfThickness + 0.40f));
                    Vector2 safe = map.NearestWalkable(corrected, BlueMainAlive(), RedMainAlive(), minionBarBlock);
                    m.motor.SetPositionPreserveSpeed(safe);
                }
            }
        }

        private void ResolveBarricadeCollisionForIllusion(IllusionState ill)
        {
            if (ill == null || ill.hp <= 0f || barricades.Count == 0) return;
            for (int i = 0; i < barricades.Count; i++)
            {
                BarricadeState b = barricades[i];
                if (b.team == ill.team) continue;
                Vector2 rel = ill.motor.Position - b.center;
                float along = Vector2.Dot(rel, b.tangent);
                float signedPerp = Vector2.Dot(rel, b.normal);
                if (Mathf.Abs(along) <= b.halfWidth + 0.30f && Mathf.Abs(signedPerp) <= b.halfThickness + 0.32f)
                {
                    float pushSign = signedPerp >= 0f ? 1f : -1f;
                    Vector2 corrected = b.center + b.tangent * along + b.normal * (pushSign * (b.halfThickness + 0.38f));
                    Vector2 safe = map.NearestWalkable(corrected, BlueMainAlive(), RedMainAlive());
                    ill.motor.SetPositionPreserveSpeed(safe);
                }
            }
        }

        // ------------------------------------------------------------------
        // Bomb Planter Test Helpers (Pure State Queries)
        // ------------------------------------------------------------------

        public int GetActiveBombCountForCarrierForTest(int carrierHeroId)
        {
            int c = 0;
            for (int i = 0; i < bombs.Count; i++)
            {
                if (!bombs[i].dropped && bombs[i].carrierHeroId == carrierHeroId) c++;
            }
            return c;
        }

        public int GetActiveBombCountOwnedByPlanterForTest(int planterHeroId)
        {
            int c = 0;
            for (int i = 0; i < bombs.Count; i++)
            {
                if (bombs[i].planterHeroId == planterHeroId) c++;
            }
            return c;
        }

        public int GetDroppedBombCountForTest()
        {
            int c = 0;
            for (int i = 0; i < bombs.Count; i++)
            {
                if (bombs[i].dropped) c++;
            }
            return c;
        }

        public int GetActiveBarricadeCountForTest() => barricades.Count;

        public bool HasActiveTimingCheckForTest(int actorHeroId, out TimingCheckKind kind, out float normProgress, out float sweetStart, out float sweetEnd, out float duration)
        {
            for (int i = 0; i < activeTimingChecks.Count; i++)
            {
                TimingCheckState chk = activeTimingChecks[i];
                if (chk.actorHeroId == actorHeroId)
                {
                    kind = chk.kind;
                    normProgress = chk.duration > 0.001f ? chk.elapsed / chk.duration : 0f;
                    sweetStart = chk.sweetStart;
                    sweetEnd = chk.sweetEnd;
                    duration = chk.duration;
                    return true;
                }
            }
            kind = default;
            normProgress = 0f;
            sweetStart = 0f;
            sweetEnd = 0f;
            duration = 0f;
            return false;
        }

        public bool IsPointInsideBombWCorridorForTest(int actorHeroId, Vector2 pos)
        {
            HeroState h = FindHeroById(actorHeroId);
            return IsPointInsideBombWCorridor(h, pos);
        }

        private int CountBombsOwnedBy(int planterHeroId)
        {
            int c = 0;
            for (int i = 0; i < bombs.Count; i++)
            {
                if (bombs[i].planterHeroId == planterHeroId) c++;
            }
            return c;
        }

        private Vector2 GetBombWNearestEdge(HeroState h)
        {
            if (h == null || !h.bombWActive || map.NavGrid == null || h.bombWWallIndex < 0)
            {
                return Vector2.zero;
            }
            return map.NavGrid.ClosestPointOnWallPolygon(h.bombWWallIndex, h.motor.Position, out _);
        }

        private void PopulateBombPlanterSnapshots(LaneSnapshot snap)
        {
            for (int i = 0; i < bombs.Count; i++)
            {
                BombState b = bombs[i];
                bool visBlue = true;
                bool visRed = true;
                if (tuning.isStandardMode)
                {
                    if (!b.dropped)
                    {
                        HeroState carrier = FindHeroById(b.carrierHeroId);
                        visBlue = carrier != null && IsHeroVisibleToTeam(carrier, LaneTeam.Blue);
                        visRed = carrier != null && IsHeroVisibleToTeam(carrier, LaneTeam.Red);
                    }
                    else
                    {
                        bool inBush = map.IsInsideBush(b.pos, out int bushId);
                        visBlue = b.planterTeam == LaneTeam.Blue || IsPointVisibleToTeam(LaneTeam.Blue, b.pos, inBush, bushId, false);
                        visRed = b.planterTeam == LaneTeam.Red || IsPointVisibleToTeam(LaneTeam.Red, b.pos, inBush, bushId, false);
                    }
                }
                snap.bombs.Add(new BombSnap
                {
                    id = b.id,
                    planterHeroId = b.planterHeroId,
                    planterTeam = b.planterTeam,
                    carrierHeroId = b.carrierHeroId,
                    dropped = b.dropped,
                    x = b.pos.x,
                    y = b.pos.y,
                    timeLeft = Mathf.Max(0f, b.timeLeft),
                    maxDuration = Mathf.Max(0.1f, b.maxDuration),
                    radius = b.radius,
                    baseDamage = b.basePhysicalDamage,
                    ampBonus = b.ampBonus,
                    visibleToBlue = visBlue,
                    visibleToRed = visRed,
                });
            }

            for (int i = 0; i < barricades.Count; i++)
            {
                BarricadeState bar = barricades[i];
                int[] passed = null;
                if (bar.passedHeroIds.Count > 0)
                {
                    passed = new int[bar.passedHeroIds.Count];
                    bar.passedHeroIds.CopyTo(passed);
                }
                int[] failed = null;
                if (bar.failedHeroIds.Count > 0)
                {
                    failed = new int[bar.failedHeroIds.Count];
                    bar.failedHeroIds.CopyTo(failed);
                }
                bool barVisBlue = !tuning.isStandardMode || bar.team == LaneTeam.Blue ||
                    IsPointVisibleToTeam(LaneTeam.Blue, bar.center, map.IsInsideBush(bar.center, out int bb), bb, false);
                bool barVisRed = !tuning.isStandardMode || bar.team == LaneTeam.Red ||
                    IsPointVisibleToTeam(LaneTeam.Red, bar.center, map.IsInsideBush(bar.center, out int br), br, false);
                snap.barricades.Add(new BarricadeSnap
                {
                    id = bar.id,
                    ownerHeroId = bar.ownerHeroId,
                    team = bar.team,
                    x = bar.center.x,
                    y = bar.center.y,
                    dirX = bar.normal.x,
                    dirY = bar.normal.y,
                    halfWidth = bar.halfWidth,
                    halfThickness = bar.halfThickness,
                    timeLeft = Mathf.Max(0f, bar.timeLeft),
                    maxDuration = Mathf.Max(0.1f, bar.maxDuration),
                    passedHeroIds = passed,
                    failedHeroIds = failed,
                    visibleToBlue = barVisBlue,
                    visibleToRed = barVisRed,
                });
            }

            for (int i = 0; i < activeTimingChecks.Count; i++)
            {
                TimingCheckState chk = activeTimingChecks[i];
                snap.timingChecks.Add(new TimingCheckSnap
                {
                    id = chk.id,
                    actorHeroId = chk.actorHeroId,
                    actorTeam = chk.actorTeam,
                    kind = chk.kind,
                    barricadeId = chk.barricadeId,
                    elapsed = chk.elapsed,
                    duration = chk.duration,
                    sweetStart = chk.sweetStart,
                    sweetEnd = chk.sweetEnd,
                    streakCount = chk.streakAtStart,
                });
            }
        }
    }
}
