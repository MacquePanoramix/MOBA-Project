using System.Collections.Generic;
using UnityEngine;

namespace Moba.LaneSlice
{
    public enum BotLastHitAction : byte
    {
        None = 0,
        AttackNow = 1,
        WaitForTiming = 2,
        PushWave = 3,
    }

    public struct BotLastHitResult
    {
        public BotLastHitAction action;
        public MinionSnap target;
        public Vector2 holdPos;
    }

    /// <summary>
    /// Stage 5 zero-allocation mechanical primitives: animation preservation, predictive aiming,
    /// multi-target AoE scoring, local danger evaluation & dodging, failed-barricade detouring,
    /// predictive last-hitting, ranged/melee kiting, and smart jungle execution.
    /// Operates strictly on TeamPerceptionView, BotMemory, and LaneMap (zero raw snapshot reads).
    /// </summary>
    public static class LaneBotMechanics
    {
        private static readonly Vector2[] SampleDirs8 =
        {
            new Vector2(1f, 0f),
            new Vector2(0.7071f, 0.7071f),
            new Vector2(0f, 1f),
            new Vector2(-0.7071f, 0.7071f),
            new Vector2(-1f, 0f),
            new Vector2(-0.7071f, -0.7071f),
            new Vector2(0f, -1f),
            new Vector2(0.7071f, -0.7071f),
        };

        public static bool ShouldPreserveActiveAnimation(HeroSnap self, BotSkillProfile skill, float hpPct, bool urgentDodge)
        {
            if (self == null) return false;

            // Swordsman Twin-Blade Hit 2 activates Vital Draw (% max HP heal): protect from self-cancellation
            if (self.heroId == LaneHeroId.Swordsman && self.isTwinSecondStrike && self.phase == LanePhase.Windup)
            {
                return hpPct >= 0.14f;
            }

            if (self.phase == LanePhase.Windup)
            {
                float progress = self.phaseDuration > 0.001f
                    ? 1f - Mathf.Clamp01(self.phaseTimer / self.phaseDuration)
                    : 0f;
                float protectThreshold = Mathf.Lerp(0.68f, 0.28f, skill.kitingDiscipline);
                if (urgentDodge && hpPct < 0.42f) return false;
                return progress >= protectThreshold;
            }

            if (self.phase == LanePhase.Casting && self.activeSlot != LaneAbilitySlot.None)
            {
                return true;
            }

            return false;
        }

        public static Vector2 PredictInterceptPoint(
            LaneMatch match,
            BotMemory memory,
            Vector2 shooterPos,
            HeroSnap target,
            float windupSec,
            float projectileSpeed,
            BotSkillProfile skill,
            int botSeed,
            int tick,
            out float hitProbability)
        {
            hitProbability = 0.75f;
            if (target == null) return shooterPos;

            Vector2 tPos = new Vector2(target.x, target.y);
            float dist = Vector2.Distance(shooterPos, tPos);
            Vector2 vel = EstimateTargetVelocity(memory, target);

            float travelTime = projectileSpeed > 0.01f ? dist / projectileSpeed : 0f;
            float tLead = Mathf.Clamp(windupSec + travelTime, 0f, 1.25f);
            Vector2 lead1 = tPos + vel * tLead;

            if (projectileSpeed > 0.01f)
            {
                float dist2 = Vector2.Distance(shooterPos, lead1);
                tLead = Mathf.Clamp(windupSec + dist2 / projectileSpeed, 0f, 1.25f);
            }

            // Scaled by legal prediction factor
            Vector2 predicted = tPos + vel * (tLead * skill.predictionFactor);

            // Clamp predicted aim into legal walkable terrain if velocity pointed into a wall
            if (match != null && match.Map != null && !match.Map.IsWalkable(predicted))
            {
                predicted = Vector2.Lerp(tPos, predicted, 0.4f);
                if (!match.Map.IsWalkable(predicted)) predicted = tPos;
            }

            // Deterministic angular jitter scaled by difficulty
            if (skill.aimJitterRad > 0.0005f)
            {
                Vector2 dir = predicted - shooterPos;
                float len = dir.magnitude;
                if (len > 0.1f)
                {
                    float ang = LaneBotDifficulty.DeterministicSignedFloat(botSeed, tick, target.id + 41) * skill.aimJitterRad;
                    float cos = Mathf.Cos(ang);
                    float sin = Mathf.Sin(ang);
                    dir = new Vector2(dir.x * cos - dir.y * sin, dir.x * sin + dir.y * cos);
                    predicted = shooterPos + dir;
                }
            }

            float spd = vel.magnitude;
            if (target.stunTimer > 0.15f)
            {
                hitProbability = 0.97f;
            }
            else
            {
                float escapeMargin = spd * tLead;
                hitProbability = Mathf.Clamp(0.92f - escapeMargin * 0.16f - dist * 0.025f, 0.15f, 0.96f);
            }
            return predicted;
        }

        public static Vector2 EstimateTargetVelocity(BotMemory memory, HeroSnap target)
        {
            if (target == null || target.stunTimer > 0.15f) return Vector2.zero;
            if (memory != null && memory.TryGetEnemy(target.id, out BotEnemyMemory em) &&
                em.currentlyVisible && em.lastSeenVel.sqrMagnitude > 0.01f)
            {
                float maxCap = Mathf.Max(1.5f, target.moveSpeed * 1.15f);
                return Vector2.ClampMagnitude(em.lastSeenVel, maxCap);
            }
            float rad = target.headingDeg * Mathf.Deg2Rad;
            return new Vector2(Mathf.Sin(rad), Mathf.Cos(rad)) * target.speed;
        }

        public static Vector2 FindBestAoePoint(
            Vector2 shooterPos,
            float maxRange,
            float aoeRadius,
            IReadOnlyList<HeroSnap> enemies,
            IReadOnlyList<MinionSnap> minions,
            bool includeMinions,
            out int expectedHits)
        {
            Vector2 bestPt = shooterPos;
            float bestScore = -1f;
            expectedHits = 0;

            int enemyCount = enemies != null ? enemies.Count : 0;
            for (int i = 0; i < enemyCount; i++)
            {
                HeroSnap e = enemies[i];
                var cand = new Vector2(e.x, e.y);
                if (Vector2.Distance(shooterPos, cand) <= maxRange + 0.25f)
                {
                    EvaluateAoeCandidate(cand, aoeRadius, enemies, minions, includeMinions, ref bestPt, ref bestScore, ref expectedHits);
                }

                for (int j = i + 1; j < enemyCount; j++)
                {
                    Vector2 mid = (cand + new Vector2(enemies[j].x, enemies[j].y)) * 0.5f;
                    if (Vector2.Distance(shooterPos, mid) <= maxRange + 0.25f)
                    {
                        EvaluateAoeCandidate(mid, aoeRadius, enemies, minions, includeMinions, ref bestPt, ref bestScore, ref expectedHits);
                    }
                }
            }

            if (includeMinions && minions != null)
            {
                int step = minions.Count > 12 ? 2 : 1;
                for (int i = 0; i < minions.Count; i += step)
                {
                    var cand = new Vector2(minions[i].x, minions[i].y);
                    if (Vector2.Distance(shooterPos, cand) <= maxRange + 0.25f)
                    {
                        EvaluateAoeCandidate(cand, aoeRadius, enemies, minions, true, ref bestPt, ref bestScore, ref expectedHits);
                    }
                }
            }

            return bestPt;
        }

        private static void EvaluateAoeCandidate(
            Vector2 cand,
            float aoeRadius,
            IReadOnlyList<HeroSnap> enemies,
            IReadOnlyList<MinionSnap> minions,
            bool includeMinions,
            ref Vector2 bestPt,
            ref float bestScore,
            ref int bestHits)
        {
            float rSq = aoeRadius * aoeRadius;
            int hits = 0;
            float score = 0f;
            if (enemies != null)
            {
                for (int i = 0; i < enemies.Count; i++)
                {
                    var p = new Vector2(enemies[i].x, enemies[i].y);
                    if ((p - cand).sqrMagnitude <= rSq)
                    {
                        hits++;
                        score += 3.0f;
                    }
                }
            }
            if (includeMinions && minions != null)
            {
                for (int i = 0; i < minions.Count; i++)
                {
                    var p = new Vector2(minions[i].x, minions[i].y);
                    if ((p - cand).sqrMagnitude <= rSq)
                    {
                        hits++;
                        score += minions[i].hp < 100f ? 1.25f : 0.7f;
                    }
                }
            }
            if (score > bestScore)
            {
                bestScore = score;
                bestPt = cand;
                bestHits = hits;
            }
        }

        public static bool HasNearbyLocalThreats(TeamPerceptionView view, Vector2 selfPos, float radius = 14.5f)
        {
            float rSq = radius * radius;
            for (int i = 0; i < view.VisibleEnemies.Count; i++)
            {
                HeroSnap e = view.VisibleEnemies[i];
                if ((new Vector2(e.x, e.y) - selfPos).sqrMagnitude <= rSq) return true;
            }
            for (int i = 0; i < view.VisibleProjectiles.Count; i++)
            {
                ProjectileSnap p = view.VisibleProjectiles[i];
                if (p.team != view.Team && (new Vector2(p.x, p.y) - selfPos).sqrMagnitude <= rSq) return true;
            }
            for (int i = 0; i < view.VisibleEnemyBombs.Count; i++)
            {
                BombSnap b = view.VisibleEnemyBombs[i];
                if ((new Vector2(b.x, b.y) - selfPos).sqrMagnitude <= rSq) return true;
            }
            for (int i = 0; i < view.VisibleZones.Count; i++)
            {
                ZoneSnap z = view.VisibleZones[i];
                if (z.team != view.Team && (new Vector2(z.x, z.y) - selfPos).sqrMagnitude <= rSq) return true;
            }
            for (int i = 0; i < view.VisibleMonsters.Count; i++)
            {
                MonsterSnap m = view.VisibleMonsters[i];
                if (m.slamWindup && (new Vector2(m.slamX, m.slamY) - selfPos).sqrMagnitude <= rSq) return true;
            }
            return false;
        }

        public static float EvaluateDangerAtPoint(
            LaneMatch match,
            TeamPerceptionView view,
            HeroSnap self,
            Vector2 pt,
            BotTowerView enemyTower)
        {
            if (view == null || self == null) return 0f;
            float danger = 0f;

            // 1. Visible enemy heroes' telegraphed windups & active AoE (Ogre Q/W/E/R, Laser Q/R, Swordsman Q, AllPassive W burn)
            for (int i = 0; i < view.VisibleEnemies.Count; i++)
            {
                HeroSnap e = view.VisibleEnemies[i];
                var ePos = new Vector2(e.x, e.y);
                float dist = Vector2.Distance(pt, ePos);

                if (e.phase == LanePhase.Windup || e.phase == LanePhase.Casting || e.phase == LanePhase.Channeling)
                {
                    Vector2 aimDir = new Vector2(e.aimDirX, e.aimDirY);
                    if (aimDir.sqrMagnitude < 0.01f)
                    {
                        float r = e.headingDeg * Mathf.Deg2Rad;
                        aimDir = new Vector2(Mathf.Sin(r), Mathf.Cos(r));
                    }
                    else
                    {
                        aimDir.Normalize();
                    }

                    if (e.heroId == LaneHeroId.Ogre)
                    {
                        if (e.activeSlot == LaneAbilitySlot.Q || e.activeSlot == LaneAbilitySlot.W || e.activeSlot == LaneAbilitySlot.R)
                        {
                            float len = e.activeSlot == LaneAbilitySlot.Q ? 5.2f : 3.6f;
                            float halfW = e.activeSlot == LaneAbilitySlot.Q ? Mathf.Max(1.35f, e.ogreQOuterHalfWidth + 0.45f) : 1.9f;
                            if (DistanceToSegment(pt, ePos, ePos + aimDir * len) <= halfW)
                            {
                                danger += 2.35f;
                            }
                        }
                        if (e.activeSlot == LaneAbilitySlot.E && dist <= Mathf.Max(2.5f, e.ogreERadius + 0.55f))
                        {
                            danger += 2.25f;
                        }
                    }
                    else if (e.heroId == LaneHeroId.LaserShooter &&
                             (e.activeSlot == LaneAbilitySlot.Q || e.activeSlot == LaneAbilitySlot.R))
                    {
                        float beamLen = e.laserBeamRange > 1f ? e.laserBeamRange : 8.2f;
                        if (DistanceToSegment(pt, ePos, ePos + aimDir * beamLen) <= 1.25f)
                        {
                            danger += e.activeSlot == LaneAbilitySlot.R ? 2.4f : 1.95f;
                        }
                    }
                    else if (e.heroId == LaneHeroId.Swordsman && e.activeSlot == LaneAbilitySlot.Q)
                    {
                        if (dist <= 3.9f && Vector2.Dot((pt - ePos).normalized, aimDir) >= 0.1f)
                        {
                            danger += 1.65f;
                        }
                    }
                }

                // Enemy All-Passive Hero active W magic burning aura & Awakening threat awareness
                if (e.heroId == LaneHeroId.AllPassive && (e.passiveWBuffTimer > 0.25f || e.passiveAwakened))
                {
                    float burnRad = e.passiveWActiveRadius > 0.5f ? e.passiveWActiveRadius + 0.6f : 3.5f;
                    if (dist <= burnRad)
                    {
                        danger += e.passiveAwakened ? 1.85f : 1.05f;
                    }
                    else if (e.passiveAwakened && dist <= 4.6f)
                    {
                        danger += 0.90f;
                    }
                }
            }

            // 2. Visible enemy projectiles heading near candidate point
            for (int i = 0; i < view.VisibleProjectiles.Count; i++)
            {
                ProjectileSnap p = view.VisibleProjectiles[i];
                if (p.team == view.Team) continue;
                var pPos = new Vector2(p.x, p.y);
                var pTarget = new Vector2(p.targetX, p.targetY);
                if (DistanceToSegment(pt, pPos, pTarget) <= 1.05f)
                {
                    danger += p.kind == LaneProjKind.TowerShell ? 2.2f : 0.95f;
                }
            }

            // 3. Enemy Zones (e.g., Miravel R Sanctum)
            for (int i = 0; i < view.VisibleZones.Count; i++)
            {
                ZoneSnap z = view.VisibleZones[i];
                if (z.team == view.Team) continue;
                if (Vector2.Distance(pt, new Vector2(z.x, z.y)) <= z.radius + 0.4f)
                {
                    danger += 1.50f;
                }
            }

            // 4. Imminent Enemy Bomb Planter bombs (dropped or soon-to-detonate)
            for (int i = 0; i < view.VisibleEnemyBombs.Count; i++)
            {
                BombSnap b = view.VisibleEnemyBombs[i];
                if (b.carrierHeroId == self.id) continue; // carried bomb moves with self
                if (b.timeLeft <= 3.2f)
                {
                    float dBomb = Vector2.Distance(pt, new Vector2(b.x, b.y));
                    if (dBomb <= b.radius + 0.65f)
                    {
                        danger += Mathf.Lerp(2.7f, 1.15f, Mathf.Clamp01(b.timeLeft / 3.2f));
                    }
                }
            }

            // 5. Monster telegraphed slams (HeavySolo / Buff / Major Objectives)
            for (int i = 0; i < view.VisibleMonsters.Count; i++)
            {
                MonsterSnap mon = view.VisibleMonsters[i];
                if (!mon.slamWindup) continue;
                if (Vector2.Distance(pt, new Vector2(mon.slamX, mon.slamY)) <= mon.slamRadius + 0.65f)
                {
                    danger += 2.15f;
                }
            }

            // 6. Untanked alive enemy tower range
            if (enemyTower != null && enemyTower.alive && enemyTower.attackRange > 0.1f)
            {
                var tPos = new Vector2(enemyTower.x, enemyTower.y);
                if (Vector2.Distance(pt, tPos) <= enemyTower.attackRange + 0.9f)
                {
                    if (enemyTower.visibleTargetId == self.id ||
                        !HasHealthyAlliedMinionUnderTower(view, tPos, enemyTower.attackRange))
                    {
                        danger += 4.0f;
                    }
                }
            }

            // 7. Failed enemy barricades blocking pathing
            if (IsPointNearFailedEnemyBarricade(view, self.id, pt, 0.85f))
            {
                danger += 2.5f;
            }

            return danger;
        }

        public static bool TryFindBestDodgeMove(
            LaneMatch match,
            TeamPerceptionView view,
            HeroSnap self,
            HeroSnap nearestEnemy,
            BotTowerView enemyTower,
            Vector2 anchorPos,
            BotSkillProfile skill,
            int botSeed,
            out Vector2 dodgeDest,
            out float currentDanger)
        {
            dodgeDest = Vector2.zero;
            currentDanger = 0f;
            if (match == null || view == null || self == null) return false;

            var selfPos = new Vector2(self.x, self.y);
            if (!HasNearbyLocalThreats(view, selfPos, 14.5f)) return false;

            currentDanger = EvaluateDangerAtPoint(match, view, self, selfPos, enemyTower);
            if (currentDanger < skill.dodgeThreshold) return false;

            float hpPct = self.maxHp > 0f ? self.hp / self.maxHp : 1f;

            // Intelligent trade-off: don't blindly dodge low-tier damage when securing a kill OR generating All-Passive W momentum
            if (currentDanger < 1.35f)
            {
                if (nearestEnemy != null && nearestEnemy.hp / Mathf.Max(1f, nearestEnemy.maxHp) < 0.22f && hpPct > 0.40f)
                {
                    return false;
                }
                if (self.heroId == LaneHeroId.AllPassive && self.passiveWStacks < 3 && self.passiveWBuffTimer <= 0.1f && hpPct > 0.58f)
                {
                    return false;
                }
            }

            // Consistency roll gated by legal difficulty tier
            float consRoll = LaneBotDifficulty.DeterministicUnitFloat(botSeed, view.Tick / 4, 83);
            if (consRoll > skill.dodgeConsistency) return false;

            float bestScore = float.MinValue;
            float bestCandidateDanger = currentDanger;
            Vector2 bestPos = selfPos;

            float[] radii = { 2.3f, 3.4f };
            for (int r = 0; r < radii.Length; r++)
            {
                float rad = radii[r];
                for (int d = 0; d < SampleDirs8.Length; d++)
                {
                    Vector2 cand = match.Map.ClampInsideLane(selfPos + SampleDirs8[d] * rad);
                    if (!match.Map.IsWalkable(cand)) continue;
                    if (view.IsStandardMode && !IsOutsideEnemyBaseGate(match, view, cand)) continue;

                    float candDanger = EvaluateDangerAtPoint(match, view, self, cand, enemyTower);
                    if (candDanger >= currentDanger - 0.35f) continue;

                    float anchorBias = -Vector2.Distance(cand, anchorPos) * 0.045f;
                    float candScore = (currentDanger - candDanger) + anchorBias;
                    if (candScore > bestScore)
                    {
                        bestScore = candScore;
                        bestCandidateDanger = candDanger;
                        bestPos = cand;
                    }
                }
            }

            if (bestCandidateDanger < currentDanger - 0.35f)
            {
                dodgeDest = bestPos;
                return true;
            }
            return false;
        }

        public static bool IsPointNearFailedEnemyBarricade(TeamPerceptionView view, int selfHeroId, Vector2 pt, float margin)
        {
            if (view == null) return false;
            for (int i = 0; i < view.VisibleEnemyBarricades.Count; i++)
            {
                BarricadeSnap bar = view.VisibleEnemyBarricades[i];
                if (bar.timeLeft <= 0f || !ContainsInt(bar.failedHeroIds, selfHeroId)) continue;
                var center = new Vector2(bar.x, bar.y);
                var tangent = new Vector2(-bar.dirY, bar.dirX).normalized;
                Vector2 a = center - tangent * bar.halfWidth;
                Vector2 b = center + tangent * bar.halfWidth;
                if (DistanceToSegment(pt, a, b) <= bar.halfThickness + margin) return true;
            }
            return false;
        }

        public static bool TryComputeBarricadeDetour(
            LaneMatch match,
            TeamPerceptionView view,
            int selfHeroId,
            Vector2 selfPos,
            Vector2 destination,
            out Vector2 detourPt)
        {
            detourPt = destination;
            if (match == null || view == null) return false;

            for (int i = 0; i < view.VisibleEnemyBarricades.Count; i++)
            {
                BarricadeSnap bar = view.VisibleEnemyBarricades[i];
                if (bar.timeLeft <= 0f || !ContainsInt(bar.failedHeroIds, selfHeroId)) continue;

                var center = new Vector2(bar.x, bar.y);
                var tangent = new Vector2(-bar.dirY, bar.dirX).normalized;
                Vector2 a = center - tangent * (bar.halfWidth + 1.05f);
                Vector2 b = center + tangent * (bar.halfWidth + 1.05f);

                if (DistanceToSegment(selfPos, center - tangent * bar.halfWidth, center + tangent * bar.halfWidth) <= bar.halfThickness + 1.3f ||
                    SegmentsIntersect(selfPos, destination, center - tangent * bar.halfWidth, center + tangent * bar.halfWidth))
                {
                    bool aValid = match.Map.IsWalkable(a);
                    bool bValid = match.Map.IsWalkable(b);
                    if (aValid && bValid)
                    {
                        detourPt = (Vector2.Distance(selfPos, a) + Vector2.Distance(a, destination)) <=
                                   (Vector2.Distance(selfPos, b) + Vector2.Distance(b, destination))
                            ? a : b;
                        return true;
                    }
                    if (aValid) { detourPt = a; return true; }
                    if (bValid) { detourPt = b; return true; }
                }
            }
            return false;
        }

        public static void GetBasicAttackSpec(LaneTuning tuning, HeroSnap self, out float range, out float damage, out float windupSec, out float projSpeed)
        {
            float effAs = LaneTuning.EffectiveAttackSpeed(self.bonusAttackSpeed, tuning.attackSpeedCurveK);
            switch (self.heroId)
            {
                case LaneHeroId.Miravel:
                    range = tuning.luisBasicRange;
                    damage = self.attackDamage;
                    windupSec = tuning.luisBasicWindup / effAs;
                    projSpeed = tuning.luisBasicProjSpeed;
                    break;
                case LaneHeroId.LaserShooter:
                    range = tuning.laserBasicRange;
                    damage = self.attackDamage;
                    windupSec = tuning.laserBasicWindup / effAs;
                    projSpeed = 0f;
                    break;
                case LaneHeroId.Swordsman:
                    range = tuning.swordsmanBasicRange;
                    damage = self.attackDamage * (self.isTwinSecondStrike ? tuning.swordsmanHit2AdRatio : tuning.swordsmanHit1AdRatio);
                    float rawWind = self.isTwinSecondStrike
                        ? tuning.swordsmanHit2DelayFormula.Evaluate(1, self.agility)
                        : tuning.swordsmanHit1Windup;
                    windupSec = rawWind / effAs;
                    projSpeed = 0f;
                    break;
                case LaneHeroId.AllPassive:
                    range = tuning.allPassiveBasicRange;
                    damage = self.attackDamage;
                    windupSec = tuning.allPassiveBasicWindup / effAs;
                    projSpeed = 0f;
                    break;
                case LaneHeroId.BombPlanter:
                    range = tuning.bombPlanterBasicRange;
                    damage = self.attackDamage;
                    windupSec = tuning.bombPlanterBasicWindup / effAs;
                    projSpeed = 0f;
                    break;
                default: // Ogre has no basic attacks
                    range = 3.8f;
                    damage = tuning.ogreQDamageFormula.Evaluate(Mathf.Max(1, self.rankQ), self.attackDamage);
                    windupSec = tuning.ogreQWindup / Mathf.Max(0.5f, self.ogreWindupSpeed);
                    projSpeed = 0f;
                    break;
            }
            if (HasMinersHatchet(self))
            {
                damage += tuning.minerHatchetBonusDmg;
            }
        }

        public static BotLastHitResult EvaluatePredictiveLastHit(
            LaneMatch match,
            TeamPerceptionView view,
            HeroSnap self,
            BotTowerView enemyTower,
            BotMacroGoalKind goal,
            BotSkillProfile skill,
            bool suppressLastHits,
            float maxScanRange)
        {
            var res = new BotLastHitResult { action = BotLastHitAction.None };
            if (suppressLastHits || view == null || self == null || match == null) return res;

            var selfPos = new Vector2(self.x, self.y);
            GetBasicAttackSpec(match.Tuning, self, out float basicRange, out float basicDmg, out float windupSec, out float projSpeed);

            bool hasAlliedDamageSupport = HasAlliedSupportNearWave(view, selfPos, 11f);
            bool waveManagementHold = goal == BotMacroGoalKind.Freeze || (goal == BotMacroGoalKind.Farm && hasAlliedDamageSupport);
            bool wantPush = goal == BotMacroGoalKind.Push || goal == BotMacroGoalKind.SlowPush || goal == BotMacroGoalKind.Siege;

            MinionSnap bestKillable = null;
            float bestKillPriority = float.MinValue;
            MinionSnap bestPrep = null;
            float bestPrepHp = float.MaxValue;
            bool waitForTiming = false;

            for (int i = 0; i < view.VisibleEnemyMinions.Count; i++)
            {
                MinionSnap m = view.VisibleEnemyMinions[i];
                var mPos = new Vector2(m.x, m.y);
                float dist = Vector2.Distance(selfPos, mPos);
                if (dist > maxScanRange) continue;
                if (IsUnsafeTowerPoint(view, self.id, enemyTower, mPos) && dist > basicRange - 0.25f) continue;

                float approachTime = Mathf.Max(0f, dist - basicRange) / Mathf.Max(1.2f, self.moveSpeed);
                float travelTime = projSpeed > 0.01f ? Mathf.Min(dist, basicRange) / projSpeed : 0f;
                float impactDelay = windupSec + travelTime + approachTime;

                EstimateIncomingAlliedDamage(view, match.Tuning, m, impactDelay,
                    out float confirmedProjAndTower, out float estimatedWaveChip);
                float confirmedHp = m.hp - confirmedProjAndTower;
                float projectedHp = m.hp - confirmedProjAndTower - estimatedWaveChip;

                // Guaranteed dead from in-flight projectiles or tower shots BEFORE our hit can land
                if (confirmedHp <= -6f)
                {
                    if (wantPush && dist <= basicRange + 2.5f && bestPrep == null)
                    {
                        bestPrep = m;
                    }
                    continue;
                }

                // Killable when our attack lands (accounting for in-flight hits + wave chip during windup/flight)
                if (projectedHp <= basicDmg + skill.lastHitToleranceHp)
                {
                    float kindWeight = m.kind == MinionKind.Catapult ? 120f : (m.ranged ? 45f : 30f);
                    float priority = kindWeight - Mathf.Max(0f, projectedHp) * 0.25f - dist * 1.5f;
                    if (priority > bestKillPriority)
                    {
                        bestKillPriority = priority;
                        bestKillable = m;
                    }
                    continue;
                }

                // Under Farm/Freeze with allied damage nearby: hold fire in the dead zone just above 1-hit kill so we don't set minions up for allied minion steals
                float holdCeiling = basicDmg * 1.95f + skill.lastHitToleranceHp;
                if (waveManagementHold && (confirmedProjAndTower > 0f || estimatedWaveChip > 2f) &&
                    projectedHp <= holdCeiling && m.hp > basicDmg)
                {
                    waitForTiming = true;
                }

                if (m.hp < bestPrepHp)
                {
                    bestPrepHp = m.hp;
                    bestPrep = m;
                }
            }

            if (bestKillable != null)
            {
                res.action = BotLastHitAction.AttackNow;
                res.target = bestKillable;
                return res;
            }

            if (waitForTiming && !wantPush)
            {
                res.action = BotLastHitAction.WaitForTiming;
                Vector2 spot = selfPos;
                if (bestPrep != null)
                {
                    var pPos = new Vector2(bestPrep.x, bestPrep.y);
                    float distPrep = Vector2.Distance(selfPos, pPos);
                    if (distPrep > basicRange - 0.15f)
                    {
                        // Walk smoothly to just inside basic attack range, NEVER walking backward out of range
                        Vector2 dirToSelf = (selfPos - pPos).sqrMagnitude > 0.01f
                            ? (selfPos - pPos).normalized
                            : (view.OwnFountainPos - pPos).normalized;
                        spot = pPos + dirToSelf * Mathf.Max(1.6f, basicRange - 0.35f);
                    }
                }
                res.holdPos = match.Map.ClampInsideLane(spot);
                return res;
            }

            if (bestPrep != null && (wantPush || !hasAlliedDamageSupport || bestPrep.hp > basicDmg * 2.15f))
            {
                res.action = BotLastHitAction.PushWave;
                res.target = bestPrep;
            }

            return res;
        }

        private static bool HasAlliedSupportNearWave(TeamPerceptionView view, Vector2 center, float radius)
        {
            float rSq = radius * radius;
            for (int i = 0; i < view.AlliedMinions.Count; i++)
            {
                MinionSnap am = view.AlliedMinions[i];
                if ((new Vector2(am.x, am.y) - center).sqrMagnitude <= rSq) return true;
            }
            for (int i = 0; i < view.Towers.Count; i++)
            {
                BotTowerView t = view.Towers[i];
                if (t.team == view.Team && t.alive && t.attackRange > 0.1f && (new Vector2(t.x, t.y) - center).sqrMagnitude <= (t.attackRange + 3f) * (t.attackRange + 3f))
                {
                    return true;
                }
            }
            return false;
        }

        private static void EstimateIncomingAlliedDamage(
            TeamPerceptionView view,
            LaneTuning tuning,
            MinionSnap target,
            float windowSec,
            out float confirmedProjAndTower,
            out float estimatedWaveChip)
        {
            confirmedProjAndTower = 0f;
            estimatedWaveChip = 0f;
            var tPos = new Vector2(target.x, target.y);

            // In-flight allied projectiles targeting this minion
            for (int i = 0; i < view.VisibleProjectiles.Count; i++)
            {
                ProjectileSnap p = view.VisibleProjectiles[i];
                if (p.team != view.Team) continue;
                if (Vector2.Distance(new Vector2(p.targetX, p.targetY), tPos) <= 0.85f)
                {
                    switch (p.kind)
                    {
                        case LaneProjKind.CatapultBoulder: confirmedProjAndTower += tuning.minionCatapultDamage; break;
                        case LaneProjKind.MinionBolt: confirmedProjAndTower += tuning.minionRangedDamage; break;
                        case LaneProjKind.TowerShell: confirmedProjAndTower += tuning.towerAttackDamage * 0.9f; break;
                        case LaneProjKind.LuisBolt: confirmedProjAndTower += 46f; break;
                    }
                }
            }

            // Allied towers locked onto this minion whose next shot fires during window
            for (int i = 0; i < view.Towers.Count; i++)
            {
                BotTowerView t = view.Towers[i];
                if (t.team != view.Team || !t.alive) continue;
                if (t.visibleTargetKind == (int)LaneTargetKind.Minion && t.visibleTargetId == target.id &&
                    t.fireCooldown <= windowSec + 0.08f)
                {
                    confirmedProjAndTower += tuning.towerAttackDamage * 0.9f;
                }
            }

            // Allied minions in reach chipping target over impactDelay
            int nearbyMinionCount = 0;
            for (int i = 0; i < view.AlliedMinions.Count; i++)
            {
                MinionSnap am = view.AlliedMinions[i];
                float reach = am.kind == MinionKind.Catapult
                    ? (tuning.minionCatapultRange + 0.69f)
                    : (am.ranged ? (tuning.minionRangedRange + 0.69f) : (tuning.minionMeleeRange + 0.56f));
                if (Vector2.Distance(new Vector2(am.x, am.y), tPos) > reach) continue;
                float dmg = am.kind == MinionKind.Catapult
                    ? tuning.minionCatapultDamage
                    : (am.ranged ? tuning.minionRangedDamage : tuning.minionMeleeDamage);
                if (am.empowered) dmg *= tuning.barrackEmpoweredDmgMult;

                if (am.windingUp && am.attackWindupProgress >= 0.40f)
                {
                    estimatedWaveChip += dmg * 0.85f;
                }
                else
                {
                    nearbyMinionCount++;
                }
            }
            if (nearbyMinionCount > 0)
            {
                estimatedWaveChip += Mathf.Min(nearbyMinionCount, 4) * 11f * Mathf.Clamp(windowSec, 0.1f, 0.75f);
            }
        }

        public static Vector2 ComputeOptimalSpacingPos(
            LaneMatch match,
            TeamPerceptionView view,
            BotMemory memory,
            HeroSnap self,
            HeroSnap enemy,
            BotTowerView enemyTower,
            float preferredRange,
            bool isRanged,
            bool allowTowerDive)
        {
            var selfPos = new Vector2(self.x, self.y);
            var ePos = new Vector2(enemy.x, enemy.y);
            Vector2 ownFountain = view.OwnFountainPos;
            Vector2 enemyVel = EstimateTargetVelocity(memory, enemy);

            Vector2 desired;
            if (isRanged)
            {
                float dist = Vector2.Distance(selfPos, ePos);
                float minSafe = preferredRange * 0.72f;
                float maxIdeal = preferredRange * 0.93f;
                Vector2 away = (selfPos - ePos).sqrMagnitude > 0.01f
                    ? (selfPos - ePos).normalized
                    : (ownFountain - selfPos).normalized;
                Vector2 toHome = (ownFountain - selfPos).sqrMagnitude > 0.01f
                    ? (ownFountain - selfPos).normalized
                    : away;

                if (dist < minSafe)
                {
                    Vector2 kiteDir = (away * 0.72f + toHome * 0.28f).normalized;
                    desired = selfPos + kiteDir * Mathf.Max(2.2f, maxIdeal - dist + 0.8f);
                }
                else if (dist > preferredRange)
                {
                    desired = ePos + away * (preferredRange * 0.85f);
                }
                else
                {
                    // Orbwalk perpendicular/away between swings with explicit team-symmetric strafe orientation
                    float teamStrafeSign = view.Team == LaneTeam.Blue ? 1f : -1f;
                    Vector2 perp = new Vector2(-away.y, away.x) * teamStrafeSign;
                    desired = selfPos + (away * 0.5f + perp * 0.4f + toHome * 0.25f).normalized * 2.2f;
                }
            }
            else
            {
                // Melee pursuit intercepts predicted escape path when moving away
                desired = ePos + enemyVel * 0.40f;
            }

            desired = match.Map.ClampInsideLane(desired);
            if (!allowTowerDive && IsUnsafeTowerPoint(view, self.id, enemyTower, desired))
            {
                var tPos = new Vector2(enemyTower.x, enemyTower.y);
                Vector2 retreatFallback = view.Team == LaneTeam.Blue ? Vector2.left : Vector2.right;
                Vector2 dirHome = (ownFountain - tPos).sqrMagnitude > 0.01f ? (ownFountain - tPos).normalized : retreatFallback;
                desired = match.Map.ClampInsideLane(tPos + dirHome * (enemyTower.attackRange + 1.4f));
            }
            return desired;
        }

        public static MonsterSnap SelectBestJungleTarget(TeamPerceptionView view, HeroSnap self, Vector2 selfPos, float maxRange)
        {
            if (view == null || self == null) return null;
            MonsterSnap best = null;
            float bestScore = float.MinValue;
            bool isBombPlanter = self.heroId == LaneHeroId.BombPlanter;

            for (int i = 0; i < view.VisibleMonsters.Count; i++)
            {
                MonsterSnap mon = view.VisibleMonsters[i];
                var mPos = new Vector2(mon.x, mon.y);
                float dist = Vector2.Distance(selfPos, mPos);
                if (dist > maxRange) continue;

                // Prefer clearing small/ranged/low-HP adds first (reduces incoming camp DPS fast & triggers Bomb Planter chains!)
                float lowHpPct = mon.maxHp > 0f ? (1f - mon.hp / mon.maxHp) : 0f;
                float score = lowHpPct * 40f - dist * 1.4f;
                if (mon.isRanged) score += 16f;
                if (mon.archetype == MonsterArchetype.SmallPack) score += 12f;
                if (isBombPlanter && mon.hp < 220f) score += 22f;
                if (mon.slamWindup && dist <= mon.slamRadius + 0.5f) score -= 10f;

                if (score > bestScore)
                {
                    bestScore = score;
                    best = mon;
                }
            }
            return best;
        }

        public static bool HasNearbySlamTelegraph(TeamPerceptionView view, Vector2 selfPos, out Vector2 slamEscapeDest)
        {
            slamEscapeDest = selfPos;
            if (view == null) return false;
            for (int i = 0; i < view.VisibleMonsters.Count; i++)
            {
                MonsterSnap mon = view.VisibleMonsters[i];
                if (!mon.slamWindup) continue;
                var slamPos = new Vector2(mon.slamX, mon.slamY);
                float safeDist = mon.slamRadius + 0.85f;
                if (Vector2.Distance(selfPos, slamPos) <= safeDist)
                {
                    Vector2 away = (selfPos - slamPos).sqrMagnitude > 0.01f
                        ? (selfPos - slamPos).normalized
                        : (view.OwnFountainPos - slamPos).normalized;
                    slamEscapeDest = slamPos + away * (safeDist + 0.7f);
                    return true;
                }
            }
            return false;
        }

        public static bool HasMinersHatchet(HeroSnap self)
        {
            if (self == null) return false;
            if (self.starterItemId == LaneItemIds.MinersHatchet) return true;
            if (self.items == null) return false;
            for (int i = 0; i < self.items.Length; i++)
            {
                if (self.items[i] == LaneItemIds.MinersHatchet) return true;
            }
            return false;
        }

        public static bool HasHealthyAlliedMinionUnderTower(TeamPerceptionView view, Vector2 towerPos, float range, float minHp = 85f)
        {
            for (int i = 0; i < view.AlliedMinions.Count; i++)
            {
                MinionSnap m = view.AlliedMinions[i];
                if (m.hp <= minHp) continue;
                if (Vector2.Distance(new Vector2(m.x, m.y), towerPos) <= range - 0.35f) return true;
            }
            return false;
        }

        public static bool IsUnsafeTowerPoint(TeamPerceptionView view, int selfHeroId, BotTowerView enemyTower, Vector2 pos)
        {
            if (enemyTower == null || !enemyTower.alive || enemyTower.attackRange <= 0.1f) return false;
            var tPos = new Vector2(enemyTower.x, enemyTower.y);
            if (Vector2.Distance(pos, tPos) > enemyTower.attackRange + 0.9f) return false;
            if (enemyTower.visibleTargetId == selfHeroId) return true;
            return !HasHealthyAlliedMinionUnderTower(view, tPos, enemyTower.attackRange);
        }

        public static bool IsSafeToChannelRecall(
            TeamPerceptionView view,
            HeroSnap self,
            Vector2 selfPos,
            BotTowerView enemyTower,
            bool enemyVisible,
            float enemyDist)
        {
            if (view == null || self == null || self.phase != LanePhase.Idle ||
                self.stunTimer > 0f || self.bombWActive || self.bombWJumping)
            {
                return false;
            }
            if (self.curseTimer > 0f || self.heatTimer > 0f || self.deferredDamageTotal > 0.5f)
            {
                return false;
            }
            if (enemyVisible && enemyDist <= 9.5f) return false;
            if (enemyTower != null && enemyTower.alive &&
                Vector2.Distance(selfPos, new Vector2(enemyTower.x, enemyTower.y)) <= enemyTower.attackRange + 1.8f)
            {
                return false;
            }
            for (int mi = 0; mi < view.VisibleMonsters.Count; mi++)
            {
                MonsterSnap mon = view.VisibleMonsters[mi];
                if (mon.hp > 0f && Vector2.Distance(selfPos, new Vector2(mon.x, mon.y)) <= 6.0f)
                {
                    return false;
                }
            }
            for (int i = 0; i < view.VisibleEnemyMinions.Count; i++)
            {
                MinionSnap em = view.VisibleEnemyMinions[i];
                if (Vector2.Distance(selfPos, new Vector2(em.x, em.y)) <= 7.8f)
                {
                    return false;
                }
            }
            for (int i = 0; i < view.VisibleProjectiles.Count; i++)
            {
                ProjectileSnap p = view.VisibleProjectiles[i];
                if (p.team == view.Team) continue;
                if (Vector2.Distance(selfPos, new Vector2(p.targetX, p.targetY)) <= 1.4f)
                {
                    return false;
                }
            }
            for (int i = 0; i < view.VisibleEnemyBombs.Count; i++)
            {
                BombSnap b = view.VisibleEnemyBombs[i];
                if (b.timeLeft > 10.5f) continue;
                if (!b.dropped && b.carrierHeroId == self.id) return false;
                if (b.dropped && Vector2.Distance(selfPos, new Vector2(b.x, b.y)) <= b.radius + 0.6f) return false;
            }
            return true;
        }

        public static bool HasImmediateRecallThreat(
            TeamPerceptionView view,
            Vector2 selfPos,
            HeroSnap nearestEnemy,
            float heroThreatDist)
        {
            if (nearestEnemy != null && Vector2.Distance(selfPos, new Vector2(nearestEnemy.x, nearestEnemy.y)) < heroThreatDist)
            {
                return true;
            }
            if (view == null) return false;
            for (int i = 0; i < view.VisibleEnemyMinions.Count; i++)
            {
                MinionSnap em = view.VisibleEnemyMinions[i];
                if (Vector2.Distance(selfPos, new Vector2(em.x, em.y)) <= 5.0f) return true;
            }
            for (int i = 0; i < view.VisibleMonsters.Count; i++)
            {
                MonsterSnap mon = view.VisibleMonsters[i];
                if (mon.hp > 0f && Vector2.Distance(selfPos, new Vector2(mon.x, mon.y)) <= 4.5f) return true;
            }
            return false;
        }

        private static bool IsOutsideEnemyBaseGate(LaneMatch match, TeamPerceptionView view, Vector2 pt)
        {
            if (match == null || !view.IsStandardMode) return true;
            float r = match.Tuning != null ? match.Tuning.baseGateClampRadius : 35f;
            return Vector2.Distance(pt, view.EnemyFountainPos) > r - 2f;
        }

        private static bool ContainsInt(int[] arr, int val)
        {
            if (arr == null) return false;
            for (int i = 0; i < arr.Length; i++)
            {
                if (arr[i] == val) return true;
            }
            return false;
        }

        public static float DistanceToSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float lenSq = ab.sqrMagnitude;
            if (lenSq < 0.0001f) return Vector2.Distance(p, a);
            float u = Mathf.Clamp01(Vector2.Dot(p - a, ab) / lenSq);
            return Vector2.Distance(p, a + ab * u);
        }

        private static bool SegmentsIntersect(Vector2 p1, Vector2 p2, Vector2 q1, Vector2 q2)
        {
            float d1 = Cross(q2 - q1, p1 - q1);
            float d2 = Cross(q2 - q1, p2 - q1);
            float d3 = Cross(p2 - p1, q1 - p1);
            float d4 = Cross(p2 - p1, q2 - p1);
            return ((d1 > 0f && d2 < 0f) || (d1 < 0f && d2 > 0f)) &&
                   ((d3 > 0f && d4 < 0f) || (d3 < 0f && d4 > 0f));
        }

        private static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;
    }
}
