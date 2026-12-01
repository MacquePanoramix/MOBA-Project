using System.Collections.Generic;
using UnityEngine;

namespace Moba.LaneSlice
{
    /// <summary>
    /// Full-lane sparring bot supporting Ogre, Miravel (Hero Luis), Old Man Swordsman, and Chain Laser Shooter:
    /// levels skills, purchases starter items at fountain, respects tower aggro, contests orbs,
    /// and executes each kit's signature combos.
    /// </summary>
    public sealed class LaneBot
    {
        private static readonly int[] OgreBuild = { LaneItemIds.BrawlersBuckler, LaneItemIds.ColossusPauldron, LaneItemIds.GiantsHeart, LaneItemIds.ExecutionersAxe };
        private static readonly int[] MiravelBuild = { LaneItemIds.ManaDewVial, LaneItemIds.TidecallerChalice, LaneItemIds.ChaliceOfLife, LaneItemIds.CowardsShield };
        private static readonly int[] SwordsmanBuild = { LaneItemIds.MinersHatchet, LaneItemIds.DraconicBlade, LaneItemIds.ExecutionersAxe, LaneItemIds.BlightedThorn };
        private static readonly int[] LaserBuild = { LaneItemIds.ManaDewVial, LaneItemIds.BananaBlade, LaneItemIds.AstralReservoir, LaneItemIds.ExecutionersAxe };
        private static readonly int[] AllPassiveBuild = { LaneItemIds.BrawlersBuckler, LaneItemIds.DraconicBlade, LaneItemIds.GiantsHeart, LaneItemIds.ChaliceOfLife };
        private static readonly int[] BombPlanterBuild = { LaneItemIds.ManaDewVial, LaneItemIds.DraconicBlade, LaneItemIds.GiantsHeart, LaneItemIds.ExecutionersAxe };

        private readonly LaneTeam team;
        private readonly int actorHeroId;
        private readonly string assignedLane;
        private int lastHandledTimingCheckId;
        public int TimingChecksIssuedCount { get; private set; }
        private float decideAccum;
        private float comboStepAccum;
        private float wardCheckAccum;
        private bool retreatingToFountain;
        private bool hasLastMove;
        private Vector2 lastMoveSent;
        private bool hasLastAttackMove;
        private Vector2 lastAttackMoveSent;

        public int ActorHeroId => actorHeroId;
        public LaneTeam Team => team;
        public string AssignedLane => assignedLane;
        public bool LastTickSawVisibleEnemy { get; private set; }
        public LaneOrderKind LastOrderIssued { get; private set; }

        public LaneBot(LaneTeam team) : this(team, 0, null) { }

        public LaneBot(LaneTeam team, int actorHeroId) : this(team, actorHeroId, null) { }

        public LaneBot(LaneTeam team, int actorHeroId, string assignedLane)
        {
            this.team = team;
            this.actorHeroId = actorHeroId;
            this.assignedLane = assignedLane;
        }

        public void Tick(LaneMatch match, float dt)
        {
            if (match == null || match.IsGameOver) return;

            LaneSnapshot snap = match.Snapshot();
            HeroSnap self = ResolveSelfHero(snap);
            if (self == null) return;

            HeroSnap enemy = FindNearestVisibleEnemyHero(snap, self);
            LastTickSawVisibleEnemy = enemy != null;

            // Respond to active timing checks at full 30 Hz via genuine TimingCheck orders (never bypasses)
            TryRespondToTimingChecks(match, snap, self);

            // Level abilities promptly (respects Level 6 / Level 22 6/6/6/4 gates automatically)
            if (self.skillPoints > 0)
            {
                TrySkillUp(match, self);
            }

            // Buy starter & regular items whenever Dead or inside Fountain
            bool inFountain = match.Map.IsInFountain(team, new Vector2(self.x, self.y));
            if (self.phase == LanePhase.Dead || inFountain)
            {
                if (snap.isStandardMode && self.starterItemId == 0 && !match.Tuning.outerTowerEndsMatch)
                {
                    TryBuyStandardStarter(match, self);
                }
                TryShopNextItem(match, self);
            }

            if (self.phase == LanePhase.Dead || self.phase == LanePhase.Recalling)
            {
                hasLastMove = false;
                hasLastAttackMove = false;
                return;
            }

            // Ogre R channel feeds rapid Q/W combo queue only against visible targets
            if (self.heroId == LaneHeroId.Ogre && self.phase == LanePhase.Channeling && self.activeSlot == LaneAbilitySlot.R)
            {
                comboStepAccum += dt;
                if (comboStepAccum >= 0.28f && self.rComboCount < match.Tuning.ogreRMaxStrikes && enemy != null)
                {
                    comboStepAccum = 0f;
                    Vector2 aim = new Vector2(enemy.x, enemy.y);
                    LaneOrderKind pick = (self.rComboCount % 2 == 0) ? LaneOrderKind.CastQ : LaneOrderKind.CastW;
                    hasLastMove = false;
                    hasLastAttackMove = false;
                    LastOrderIssued = pick;
                    match.EnqueueOrApplyOrder(new LaneOrder { team = team, actorHeroId = self.id, kind = pick, point = aim });
                }
                return;
            }

            decideAccum += dt;
            wardCheckAccum += dt;
            if (decideAccum < 0.24f) return;
            decideAccum = 0f;

            Vector2 selfPos = new Vector2(self.x, self.y);
            bool enemyVisible = enemy != null;
            Vector2 enemyPos = enemyVisible ? new Vector2(enemy.x, enemy.y) : GetDefaultAdvancePoint(match, snap, selfPos);
            Vector2 ownFountain = match.Map.FountainPos(team);
            float hpPct = self.maxHp > 0f ? self.hp / self.maxHp : 1f;

            if (retreatingToFountain)
            {
                bool manaSafe = self.resourceKind != HeroResourceKind.Mana || self.maxMana <= 0f || (self.mana / self.maxMana) >= 0.45f;
                if (inFountain && hpPct >= 0.82f && manaSafe)
                {
                    retreatingToFountain = false;
                }
                else
                {
                    if (snap.isStandardMode && !inFountain && self.phase == LanePhase.Idle &&
                        (!enemyVisible || Vector2.Distance(selfPos, enemyPos) > 9.5f))
                    {
                        SendNonMoveOrder(match, new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.Recall });
                        return;
                    }
                    SendMoveIfNeeded(match, self, ownFountain);
                    return;
                }
            }
            else if (hpPct < 0.24f || (self.resourceKind == HeroResourceKind.Mana && self.maxMana > 0f && self.mana < 28f && hpPct < 0.70f))
            {
                retreatingToFountain = true;
                if (snap.isStandardMode && !inFountain && self.phase == LanePhase.Idle &&
                    (!enemyVisible || Vector2.Distance(selfPos, enemyPos) > 9.5f))
                {
                    SendNonMoveOrder(match, new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.Recall });
                    return;
                }
                SendMoveIfNeeded(match, self, ownFountain);
                return;
            }

            // Opening gate hold in Standard mode
            if (snap.isStandardMode && !snap.baseGatesOpen) return;

            // Miravel R channel stays still unless threatened right on top
            if (self.heroId == LaneHeroId.Miravel && self.phase == LanePhase.Channeling && self.activeSlot == LaneAbilitySlot.R)
            {
                return;
            }

            TowerSnap enemyTower = FindNearestEnemyTower(snap, selfPos, team == LaneTeam.Blue ? LaneTeam.Red : LaneTeam.Blue);
            float enemyDist = enemyVisible ? Vector2.Distance(selfPos, enemyPos) : 99f;
            bool enemyIsOneShotDive = enemyVisible &&
                (enemy.hp / Mathf.Max(1f, enemy.maxHp)) < 0.18f &&
                hpPct > 0.55f &&
                enemyDist < 4.5f;

            // Tower safety guard: pull back if targeted by enemy tower or standing inside it without healthy wave cover
            if (enemyTower != null && enemyTower.alive && !enemyIsOneShotDive)
            {
                Vector2 tPos = new Vector2(enemyTower.x, enemyTower.y);
                float distToTower = Vector2.Distance(selfPos, tPos);
                bool towerTargetingMe = enemyTower.targetId == self.id;
                bool unsafeInside = distToTower <= enemyTower.attackRange + 0.9f &&
                    !HasHealthyFriendlyMinionUnderTower(snap, tPos, enemyTower.attackRange);
                if (towerTargetingMe || unsafeInside)
                {
                    Vector2 dirHome = (ownFountain - tPos).sqrMagnitude > 0.01f
                        ? (ownFountain - tPos).normalized
                        : (team == LaneTeam.Blue ? Vector2.left : Vector2.right);
                    Vector2 safeSpot = tPos + dirHome * (enemyTower.attackRange + 2.2f);
                    SendMoveIfNeeded(match, self, match.Map.ClampInsideLane(safeSpot));
                    return;
                }
            }

            // Pick up own orb or deny enemy orb if safely reachable
            if (TryStepOnOrb(snap, self, selfPos, enemyTower, out Vector2 orbPos))
            {
                SendMoveIfNeeded(match, self, orbPos);
                return;
            }

            // Standard mode: Warding, Counter-Warding, 99% Major Objective Contests & Jungle/River Wanderer
            if (snap.isStandardMode && TickStandardMacroDecision(match, snap, self, selfPos, hpPct, enemyVisible, enemyDist))
            {
                return;
            }

            switch (self.heroId)
            {
                case LaneHeroId.Ogre:
                    TickOgre(match, snap, self, enemy, enemyTower, ownFountain, selfPos, enemyPos, enemyVisible, enemyDist, enemyIsOneShotDive);
                    break;
                case LaneHeroId.Miravel:
                    TickMiravel(match, snap, self, enemy, enemyTower, ownFountain, selfPos, enemyPos, enemyVisible, enemyDist, enemyIsOneShotDive);
                    break;
                case LaneHeroId.Swordsman:
                    TickSwordsman(match, snap, self, enemy, enemyTower, ownFountain, selfPos, enemyPos, enemyVisible, enemyDist, enemyIsOneShotDive);
                    break;
                case LaneHeroId.LaserShooter:
                    TickLaserShooter(match, snap, self, enemy, enemyTower, ownFountain, selfPos, enemyPos, enemyVisible, enemyDist, enemyIsOneShotDive);
                    break;
                case LaneHeroId.AllPassive:
                    TickAllPassive(match, snap, self, enemy, enemyTower, ownFountain, selfPos, enemyPos, enemyVisible, enemyDist, enemyIsOneShotDive);
                    break;
                case LaneHeroId.BombPlanter:
                    TickBombPlanter(match, snap, self, enemy, enemyTower, ownFountain, selfPos, enemyPos, enemyVisible, enemyDist, enemyIsOneShotDive);
                    break;
            }
        }

        private void TryRespondToTimingChecks(LaneMatch match, LaneSnapshot snap, HeroSnap self)
        {
            if (self.phase == LanePhase.Dead || snap.timingChecks == null || snap.timingChecks.Count == 0) return;
            for (int i = 0; i < snap.timingChecks.Count; i++)
            {
                TimingCheckSnap chk = snap.timingChecks[i];
                if (chk.actorHeroId != self.id || chk.id == lastHandledTimingCheckId) continue;

                // Deterministic per-(check, hero) reaction: ~75% succeed inside sweet zone, ~25% react slightly early/miss
                uint hash = (uint)(chk.id * 73856093 ^ self.id * 19349663);
                float roll = (hash % 100u) / 100f;
                float norm = chk.duration > 0.001f ? chk.elapsed / chk.duration : 0f;
                float targetNorm = roll < 0.75f
                    ? Mathf.Lerp(chk.sweetStart + 0.06f, chk.sweetEnd - 0.04f, ((hash >> 8) % 100u) / 100f)
                    : Mathf.Max(0.18f, chk.sweetStart - 0.12f);

                if (norm >= targetNorm)
                {
                    lastHandledTimingCheckId = chk.id;
                    TimingChecksIssuedCount++;
                    LastOrderIssued = LaneOrderKind.TimingCheck;
                    match.EnqueueOrApplyOrder(new LaneOrder
                    {
                        team = team,
                        actorHeroId = self.id,
                        kind = LaneOrderKind.TimingCheck,
                    });
                }
                break;
            }
        }

        private void SendMoveIfNeeded(LaneMatch match, HeroSnap self, Vector2 destination)
        {
            if (self.speed > 0.5f && hasLastMove && Vector2.Distance(lastMoveSent, destination) < 0.6f)
            {
                return;
            }
            lastMoveSent = destination;
            hasLastMove = true;
            hasLastAttackMove = false;
            LastOrderIssued = LaneOrderKind.Move;
            match.EnqueueOrApplyOrder(new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.Move, point = destination });
        }

        private void SendNonMoveOrder(LaneMatch match, LaneOrder order)
        {
            hasLastMove = false;
            hasLastAttackMove = false;
            if (order.actorHeroId <= 0 && actorHeroId > 0) order.actorHeroId = actorHeroId;
            LastOrderIssued = order.kind;
            match.EnqueueOrApplyOrder(order);
        }

        private void SendAttackOrderIfNeeded(LaneMatch match, HeroSnap self, LaneOrder order)
        {
            LaneTargetKind expected = order.kind == LaneOrderKind.AttackHero
                ? LaneTargetKind.Hero
                : (order.kind == LaneOrderKind.AttackMinion ? LaneTargetKind.Minion : LaneTargetKind.Tower);
            if (self.attackTargetKind == (int)expected &&
                self.attackTargetId == order.targetId &&
                (self.phase == LanePhase.Windup || self.phase == LanePhase.Recover || self.phase == LanePhase.Idle))
            {
                hasLastMove = false;
                hasLastAttackMove = false;
                return;
            }
            SendNonMoveOrder(match, order);
        }

        private void SendAttackMoveIfNeeded(LaneMatch match, HeroSnap self, Vector2 destination)
        {
            if (self.isAttackMoving &&
                (self.phase == LanePhase.Windup ||
                 self.phase == LanePhase.Recover ||
                 (hasLastAttackMove && Vector2.Distance(lastAttackMoveSent, destination) < 1.0f)))
            {
                return;
            }
            hasLastMove = false;
            hasLastAttackMove = true;
            lastAttackMoveSent = destination;
            LastOrderIssued = LaneOrderKind.AttackMove;
            match.EnqueueOrApplyOrder(new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.AttackMove, point = destination });
        }

        private void TickOgre(LaneMatch match, LaneSnapshot snap, HeroSnap self, HeroSnap enemy, TowerSnap enemyTower, Vector2 ownFountain,
            Vector2 selfPos, Vector2 enemyPos, bool enemyVisible, float enemyDist, bool allowTowerDive)
        {
            bool enemyUnderUnsafeTower = !allowTowerDive && IsUnsafeTowerZone(snap, self, enemyTower, enemyPos);

            if (enemyVisible && !enemyUnderUnsafeTower && enemyDist <= 3.6f && self.rankR >= 1 && self.cdR <= 0f && enemy.hp / enemy.maxHp < 0.78f)
            {
                SendNonMoveOrder(match, new LaneOrder { team = team, kind = LaneOrderKind.CastR, point = enemyPos });
                return;
            }
            float eCastRange = self.ogreERadius > 0.5f ? self.ogreERadius - 0.15f : 2.15f;
            if (enemyVisible && !enemyUnderUnsafeTower && enemyDist <= Mathf.Max(1.8f, eCastRange) && self.rankE >= 1 && self.cdE <= 0f)
            {
                SendNonMoveOrder(match, new LaneOrder { team = team, kind = LaneOrderKind.CastE, point = enemyPos });
                return;
            }
            if (enemyVisible && !enemyUnderUnsafeTower && enemyDist <= 2.85f && self.rankW >= 1 && self.cdW <= 0f)
            {
                SendNonMoveOrder(match, new LaneOrder { team = team, kind = LaneOrderKind.CastW, point = enemyPos });
                return;
            }
            if (enemyVisible && enemyDist <= 4.35f && self.rankQ >= 1 && self.cdQ <= 0f)
            {
                SendNonMoveOrder(match, new LaneOrder { team = team, kind = LaneOrderKind.CastQ, point = enemyPos });
                return;
            }

            // Otherwise use Q/E to clear waves or position safely ahead of friendly wave
            MinionSnap waveTarget = FindClosestEnemyMinion(snap, selfPos);
            if (waveTarget != null)
            {
                Vector2 mPos = new Vector2(waveTarget.x, waveTarget.y);
                float d = Vector2.Distance(selfPos, mPos);
                if (!IsUnsafeTowerZone(snap, self, enemyTower, mPos))
                {
                    if (d <= 2.5f && self.rankW >= 1 && self.cdW <= 0f)
                    {
                        SendNonMoveOrder(match, new LaneOrder { team = team, kind = LaneOrderKind.CastW, point = mPos });
                        return;
                    }
                    if (d <= 4.0f && self.rankQ >= 1 && self.cdQ <= 0f && CountNearbyEnemyMinions(snap, mPos, 2.2f) >= 2)
                    {
                        SendNonMoveOrder(match, new LaneOrder { team = team, kind = LaneOrderKind.CastQ, point = mPos });
                        return;
                    }
                }
                if (enemyVisible && !enemyUnderUnsafeTower && enemyDist < 7.5f)
                {
                    SendMoveIfNeeded(match, self, enemyPos);
                    return;
                }
            }

            Vector2 skirmishSpot = (enemyVisible && !enemyUnderUnsafeTower) ? enemyPos : GetDefaultAdvancePoint(match, snap, selfPos);
            skirmishSpot = ClampSafeOutsideEnemyTower(snap, self, enemyTower, ownFountain, skirmishSpot, allowTowerDive);
            SendMoveIfNeeded(match, self, skirmishSpot);
        }

        private void TickMiravel(LaneMatch match, LaneSnapshot snap, HeroSnap self, HeroSnap enemy, TowerSnap enemyTower, Vector2 ownFountain,
            Vector2 selfPos, Vector2 enemyPos, bool enemyVisible, float enemyDist, bool allowTowerDive)
        {
            if (enemyVisible && enemyDist <= 5.2f && self.rankE >= 1 && self.cdE <= 0f && self.mana >= self.costE)
            {
                SendNonMoveOrder(match, new LaneOrder { team = team, kind = LaneOrderKind.CastE, point = selfPos });
            }

            if (enemyVisible && enemyDist <= 3.1f && self.hp / self.maxHp < 0.65f && self.rankW >= 1 && self.cdW <= 0f && self.mana >= self.costW)
            {
                SendNonMoveOrder(match, new LaneOrder { team = team, kind = LaneOrderKind.CastW, point = enemyPos });
                return;
            }

            if (enemyVisible && enemyDist <= 4.6f && self.rankR >= 1 && self.cdR <= 0f && enemy.hp / enemy.maxHp < 0.80f &&
                self.mana >= Mathf.Max(30f, self.costR * 1.1f) &&
                !IsUnsafeTowerZone(snap, self, enemyTower, selfPos))
            {
                SendNonMoveOrder(match, new LaneOrder { team = team, kind = LaneOrderKind.CastR, point = enemyPos });
                return;
            }

            // Kite close enemies while biasing retreat toward own fountain
            if (enemyVisible && enemyDist < 2.9f)
            {
                Vector2 away = (selfPos - enemyPos).sqrMagnitude > 0.01f
                    ? (selfPos - enemyPos).normalized
                    : (ownFountain - selfPos).normalized;
                Vector2 toHome = (ownFountain - selfPos).sqrMagnitude > 0.01f
                    ? (ownFountain - selfPos).normalized
                    : away;
                Vector2 kiteDir = (away * 0.65f + toHome * 0.35f).normalized;
                SendMoveIfNeeded(match, self, match.Map.ClampInsideLane(selfPos + kiteDir * 3.2f));
                return;
            }

            MinionSnap lowMinion = FindLowestEnemyMinion(snap, selfPos, 6.2f);
            if (lowMinion != null)
            {
                Vector2 mPos = new Vector2(lowMinion.x, lowMinion.y);
                if (!IsUnsafeTowerZone(snap, self, enemyTower, mPos) ||
                    Vector2.Distance(selfPos, mPos) <= match.Tuning.luisBasicRange - 0.3f)
                {
                    SendAttackOrderIfNeeded(match, self, new LaneOrder
                    {
                        team = team,
                        kind = LaneOrderKind.AttackMinion,
                        targetId = lowMinion.id,
                        point = mPos,
                    });
                    return;
                }
            }

            bool canSafelyPokeEnemy = enemyVisible &&
                (allowTowerDive || !IsUnsafeTowerZone(snap, self, enemyTower, selfPos));
            if (canSafelyPokeEnemy && enemyDist <= 6.2f)
            {
                // Avoid auto-attacking enemy hero inside enemy tower unless healthy wave covers
                if (enemyTower == null || !enemyTower.alive ||
                    Vector2.Distance(enemyPos, new Vector2(enemyTower.x, enemyTower.y)) > enemyTower.attackRange + 0.5f ||
                    allowTowerDive)
                {
                    SendAttackOrderIfNeeded(match, self, new LaneOrder
                    {
                        team = team,
                        kind = LaneOrderKind.AttackHero,
                        targetId = enemy.id,
                        point = enemyPos,
                    });
                    return;
                }
            }

            Vector2 advance = (enemyVisible && enemyDist < 9f && !IsUnsafeTowerZone(snap, self, enemyTower, enemyPos))
                ? enemyPos
                : GetDefaultAdvancePoint(match, snap, selfPos);
            advance = ClampSafeOutsideEnemyTower(snap, self, enemyTower, ownFountain, advance, allowTowerDive);
            SendAttackMoveIfNeeded(match, self, advance);
        }

        private void TickSwordsman(LaneMatch match, LaneSnapshot snap, HeroSnap self, HeroSnap enemy, TowerSnap enemyTower, Vector2 ownFountain,
            Vector2 selfPos, Vector2 enemyPos, bool enemyVisible, float enemyDist, bool allowTowerDive)
        {
            // Finish R execute target if marked and in range and low
            if (self.rankR >= 1 && self.cdR <= 0f && self.swordMarkedTargetId > 0)
            {
                if (enemyVisible && enemy.id == self.swordMarkedTargetId && enemyDist <= 7.2f && enemy.hp / enemy.maxHp <= 0.34f)
                {
                    SendNonMoveOrder(match, new LaneOrder { team = team, kind = LaneOrderKind.CastR, point = enemyPos });
                    return;
                }
            }

            bool enemyUnderUnsafeTower = !allowTowerDive && IsUnsafeTowerZone(snap, self, enemyTower, enemyPos);

            if (enemyVisible && !enemyUnderUnsafeTower && enemyDist <= 3.3f && self.rankQ >= 1 && self.cdQ <= 0f)
            {
                SendNonMoveOrder(match, new LaneOrder { team = team, kind = LaneOrderKind.CastQ, point = enemyPos });
                return;
            }

            if (!enemyVisible || enemyUnderUnsafeTower || enemyDist > 3.2f)
            {
                MinionSnap lowMinion = FindLowestEnemyMinion(snap, selfPos, 5.2f);
                if (lowMinion != null)
                {
                    Vector2 mPos = new Vector2(lowMinion.x, lowMinion.y);
                    if (!IsUnsafeTowerZone(snap, self, enemyTower, mPos))
                    {
                        if (Vector2.Distance(selfPos, mPos) <= 3.2f &&
                            self.rankQ >= 1 &&
                            self.cdQ <= 0f &&
                            CountNearbyEnemyMinions(snap, mPos, 2.2f) >= 2)
                        {
                            SendNonMoveOrder(match, new LaneOrder { team = team, kind = LaneOrderKind.CastQ, point = mPos });
                            return;
                        }
                        SendAttackOrderIfNeeded(match, self, new LaneOrder
                        {
                            team = team,
                            kind = LaneOrderKind.AttackMinion,
                            targetId = lowMinion.id,
                            point = mPos,
                        });
                        return;
                    }
                }
            }

            if (enemyVisible && !enemyUnderUnsafeTower && enemyDist <= 4.8f)
            {
                SendAttackOrderIfNeeded(match, self, new LaneOrder
                {
                    team = team,
                    kind = LaneOrderKind.AttackHero,
                    targetId = enemy.id,
                    point = enemyPos,
                });
                return;
            }

            Vector2 advance = (enemyVisible && !enemyUnderUnsafeTower && enemyDist < 9.5f)
                ? enemyPos
                : GetDefaultAdvancePoint(match, snap, selfPos);
            advance = ClampSafeOutsideEnemyTower(snap, self, enemyTower, ownFountain, advance, allowTowerDive);
            SendAttackMoveIfNeeded(match, self, advance);
        }

        private void TickAllPassive(LaneMatch match, LaneSnapshot snap, HeroSnap self, HeroSnap enemy, TowerSnap enemyTower, Vector2 ownFountain,
            Vector2 selfPos, Vector2 enemyPos, bool enemyVisible, float enemyDist, bool allowTowerDive)
        {
            bool enemyUnderUnsafeTower = !allowTowerDive && IsUnsafeTowerZone(snap, self, enemyTower, enemyPos);

            if (!enemyVisible || enemyUnderUnsafeTower || enemyDist > 3.2f)
            {
                MinionSnap lowMinion = FindLowestEnemyMinion(snap, selfPos, 5.2f);
                if (lowMinion != null)
                {
                    Vector2 mPos = new Vector2(lowMinion.x, lowMinion.y);
                    if (!IsUnsafeTowerZone(snap, self, enemyTower, mPos))
                    {
                        SendAttackOrderIfNeeded(match, self, new LaneOrder
                        {
                            team = team,
                            actorHeroId = self.id,
                            kind = LaneOrderKind.AttackMinion,
                            targetId = lowMinion.id,
                            point = mPos,
                        });
                        return;
                    }
                }
            }

            if (enemyVisible && !enemyUnderUnsafeTower && enemyDist <= 5.2f)
            {
                SendAttackOrderIfNeeded(match, self, new LaneOrder
                {
                    team = team,
                    actorHeroId = self.id,
                    kind = LaneOrderKind.AttackHero,
                    targetId = enemy.id,
                    point = enemyPos,
                });
                return;
            }

            Vector2 advance = (enemyVisible && !enemyUnderUnsafeTower && enemyDist < 9.5f)
                ? enemyPos
                : GetDefaultAdvancePoint(match, snap, selfPos);
            advance = ClampSafeOutsideEnemyTower(snap, self, enemyTower, ownFountain, advance, allowTowerDive);
            SendAttackMoveIfNeeded(match, self, advance);
        }

        private void TickLaserShooter(LaneMatch match, LaneSnapshot snap, HeroSnap self, HeroSnap enemy, TowerSnap enemyTower, Vector2 ownFountain,
            Vector2 selfPos, Vector2 enemyPos, bool enemyVisible, float enemyDist, bool allowTowerDive)
        {
            bool enemyUnderUnsafeTower = !allowTowerDive && IsUnsafeTowerZone(snap, self, enemyTower, enemyPos);

            if (self.phase == LanePhase.Channeling && self.activeSlot == LaneAbilitySlot.R)
            {
                if (enemyVisible)
                {
                    Vector2 dirFromEnemy = (selfPos - enemyPos).sqrMagnitude > 0.01f
                        ? (selfPos - enemyPos).normalized
                        : (ownFountain - selfPos).normalized;
                    Vector2 aimSpot = enemyPos + dirFromEnemy * 5.2f;
                    aimSpot = ClampSafeOutsideEnemyTower(snap, self, enemyTower, ownFountain, aimSpot, allowTowerDive);
                    SendMoveIfNeeded(match, self, aimSpot);
                }
                return;
            }

            if (enemyVisible && !enemyUnderUnsafeTower && enemyDist <= 3.6f && self.rankE >= 1 && self.cdE <= 0f && self.mana >= self.costE)
            {
                SendNonMoveOrder(match, new LaneOrder { team = team, kind = LaneOrderKind.CastE, point = enemyPos });
                return;
            }

            if (enemyVisible && !enemyUnderUnsafeTower && enemyDist <= 6.8f && self.rankR >= 1 && self.cdR <= 0f && self.mana >= self.costR)
            {
                SendNonMoveOrder(match, new LaneOrder { team = team, kind = LaneOrderKind.CastR, point = enemyPos });
                return;
            }

            if (self.rankW >= 1 && self.cdW <= 0f && self.mana >= self.costW)
            {
                float shockRange = match.Tuning.laserWCastRange - 0.3f;
                bool heroStacked = enemyVisible && enemy.laserStacks >= 1 && enemyDist <= shockRange;
                if (heroStacked || CountStackedEnemyMinions(snap, selfPos, shockRange) >= 2)
                {
                    SendNonMoveOrder(match, new LaneOrder { team = team, kind = LaneOrderKind.CastW, point = enemyVisible ? enemyPos : selfPos });
                    return;
                }
            }

            float eReserve = (self.rankE >= 1 && self.cdE <= 0f) ? self.costE : 0f;
            if (self.rankQ >= 1 && self.cdQ <= 0f && self.mana >= self.costQ + eReserve)
            {
                if (enemyVisible && !enemyUnderUnsafeTower && enemyDist <= match.Tuning.laserQMaxRange - 0.4f)
                {
                    SendNonMoveOrder(match, new LaneOrder { team = team, kind = LaneOrderKind.CastQ, point = enemyPos });
                    return;
                }
                MinionSnap qMinion = FindLowestEnemyMinion(snap, selfPos, match.Tuning.laserQMaxRange - 0.6f);
                if (qMinion != null)
                {
                    Vector2 qPos = new Vector2(qMinion.x, qMinion.y);
                    if (!IsUnsafeTowerZone(snap, self, enemyTower, qPos) && CountNearbyEnemyMinions(snap, qPos, 2.5f) >= 2)
                    {
                        SendNonMoveOrder(match, new LaneOrder { team = team, kind = LaneOrderKind.CastQ, point = qPos });
                        return;
                    }
                }
            }

            if (enemyVisible && enemyDist < 3.3f && !enemyUnderUnsafeTower)
            {
                Vector2 stepBack = (selfPos - enemyPos).sqrMagnitude > 0.01f
                    ? selfPos + (selfPos - enemyPos).normalized * 2.4f
                    : ownFountain;
                stepBack = ClampSafeOutsideEnemyTower(snap, self, enemyTower, ownFountain, stepBack, allowTowerDive);
                if (Vector2.Distance(stepBack, selfPos) > 0.6f)
                {
                    SendMoveIfNeeded(match, self, stepBack);
                    return;
                }
            }

            MinionSnap lowMinion = FindLowestEnemyMinion(snap, selfPos, 6.4f);
            if (lowMinion != null)
            {
                Vector2 mPos = new Vector2(lowMinion.x, lowMinion.y);
                if (!IsUnsafeTowerZone(snap, self, enemyTower, mPos) ||
                    Vector2.Distance(selfPos, mPos) <= match.Tuning.laserBasicRange - 0.3f)
                {
                    SendAttackOrderIfNeeded(match, self, new LaneOrder
                    {
                        team = team,
                        kind = LaneOrderKind.AttackMinion,
                        targetId = lowMinion.id,
                        point = mPos,
                    });
                    return;
                }
            }

            bool canPoke = enemyVisible && (allowTowerDive || !IsUnsafeTowerZone(snap, self, enemyTower, selfPos));
            if (canPoke && enemyDist <= match.Tuning.laserBasicRange &&
                (enemyTower == null || !enemyTower.alive ||
                 Vector2.Distance(enemyPos, new Vector2(enemyTower.x, enemyTower.y)) > enemyTower.attackRange + 0.5f ||
                 allowTowerDive))
            {
                SendAttackOrderIfNeeded(match, self, new LaneOrder
                {
                    team = team,
                    kind = LaneOrderKind.AttackHero,
                    targetId = enemy.id,
                    point = enemyPos,
                });
                return;
            }

            Vector2 advance = (enemyVisible && enemyDist < 9.5f && !IsUnsafeTowerZone(snap, self, enemyTower, enemyPos))
                ? enemyPos
                : GetDefaultAdvancePoint(match, snap, selfPos);
            advance = ClampSafeOutsideEnemyTower(snap, self, enemyTower, ownFountain, advance, allowTowerDive);
            SendAttackMoveIfNeeded(match, self, advance);
        }

        private void TickBombPlanter(LaneMatch match, LaneSnapshot snap, HeroSnap self, HeroSnap enemy, TowerSnap enemyTower, Vector2 ownFountain,
            Vector2 selfPos, Vector2 enemyPos, bool enemyVisible, float enemyDist, bool allowTowerDive)
        {
            if (self.phase == LanePhase.BarricadeRun) return;
            if (self.phase == LanePhase.Channeling && self.activeSlot == LaneAbilitySlot.E)
            {
                if (enemyVisible && enemyDist <= 2.3f)
                {
                    SendMoveIfNeeded(match, self, ownFountain);
                }
                return;
            }

            if (self.bombWActive && self.bombWTimeLeft <= 0.75f)
            {
                SendNonMoveOrder(match, new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.CastW, point = ownFountain });
                return;
            }

            bool enemyUnderUnsafeTower = !allowTowerDive && IsUnsafeTowerZone(snap, self, enemyTower, enemyPos);

            // Q mutual push-off if adjacent enemy closes in
            if (enemyVisible && enemyDist <= match.Tuning.bombQCastRange + 0.35f && self.rankQ >= 1 && self.cdQ <= 0f && self.mana >= self.costQ)
            {
                SendNonMoveOrder(match, new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.CastQ, point = enemyPos });
                return;
            }

            // E Provocation channel when bombs are attached to visible enemy in range and not in immediate danger
            if (enemyVisible && self.rankE >= 1 && self.cdE <= 0f && self.mana >= self.costE &&
                self.activeOwnedBombCount > 0 && enemyDist > 3.2f && enemyDist <= self.bombERadius - 0.8f &&
                self.hp > self.maxHp * 0.40f)
            {
                SendNonMoveOrder(match, new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.CastE, point = enemyPos });
                return;
            }

            // R Barricade Run while actively moving away/toward skirmish
            if (enemyVisible && self.rankR >= 1 && self.cdR <= 0f && self.mana >= self.costR &&
                self.speed >= self.moveSpeed * 0.45f && enemyDist <= 4.5f && self.hp < self.maxHp * 0.65f)
            {
                SendNonMoveOrder(match, new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.CastR, point = ownFountain });
                return;
            }

            // Farm last-hits first for Farming Explosion chain reactions
            MinionSnap lowMinion = FindLowestEnemyMinion(snap, selfPos, 5.5f);
            if (lowMinion != null && (lowMinion.hp <= self.attackDamage * 1.35f || !enemyVisible))
            {
                Vector2 mPos = new Vector2(lowMinion.x, lowMinion.y);
                if (!IsUnsafeTowerZone(snap, self, enemyTower, mPos))
                {
                    SendAttackOrderIfNeeded(match, self, new LaneOrder
                    {
                        team = team,
                        actorHeroId = self.id,
                        kind = LaneOrderKind.AttackMinion,
                        targetId = lowMinion.id,
                        point = mPos,
                    });
                    return;
                }
            }

            // Plant bombs on enemy hero with basic attacks
            if (enemyVisible && !enemyUnderUnsafeTower && enemyDist <= 4.8f)
            {
                SendAttackOrderIfNeeded(match, self, new LaneOrder
                {
                    team = team,
                    actorHeroId = self.id,
                    kind = LaneOrderKind.AttackHero,
                    targetId = enemy.id,
                    point = enemyPos,
                });
                return;
            }

            Vector2 advance = (enemyVisible && !enemyUnderUnsafeTower && enemyDist < 8.5f)
                ? enemyPos
                : GetDefaultAdvancePoint(match, snap, selfPos);
            advance = ClampSafeOutsideEnemyTower(snap, self, enemyTower, ownFountain, advance, allowTowerDive);
            SendAttackMoveIfNeeded(match, self, advance);
        }

        private int CountStackedEnemyMinions(LaneSnapshot snap, Vector2 center, float radius)
        {
            float rSq = radius * radius;
            int count = 0;
            for (int i = 0; i < snap.minions.Count; i++)
            {
                MinionSnap m = snap.minions[i];
                if (m.team != team && m.hp > 0f && m.laserStacks > 0 && (new Vector2(m.x, m.y) - center).sqrMagnitude <= rSq)
                {
                    count++;
                }
            }
            return count;
        }

        private void TrySkillUp(LaneMatch match, HeroSnap self)
        {
            if (self.level >= match.Tuning.ultMinLevel)
            {
                int maxR = self.level >= match.Tuning.maxLevel ? 2 : 1;
                if (self.rankR < maxR)
                {
                    match.EnqueueOrApplyOrder(new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.R });
                    return;
                }
            }

            LaneAbilitySlot[] prio;
            if (self.heroId == LaneHeroId.Ogre)
            {
                prio = new[] { LaneAbilitySlot.Q, LaneAbilitySlot.W, LaneAbilitySlot.E };
            }
            else if (self.heroId == LaneHeroId.Miravel)
            {
                prio = new[] { LaneAbilitySlot.Q, LaneAbilitySlot.E, LaneAbilitySlot.W };
            }
            else
            {
                prio = new[] { LaneAbilitySlot.Q, LaneAbilitySlot.W, LaneAbilitySlot.E };
            }

            // Put 1 rank into each basic skill first, then scale smoothly up to maxBasicRank (3 or 6) while grabbing R at ult gates
            int maxBasicCap = match != null && match.Tuning != null ? match.Tuning.maxBasicRank : 3;
            for (int cap = 1; cap <= maxBasicCap; cap++)
            {
                for (int i = 0; i < prio.Length; i++)
                {
                    int allowed = match != null
                        ? LaneRulesetPresets.MaxAllowedAbilityRank(prio[i], self.level, match.Tuning)
                        : cap;
                    int cur = prio[i] == LaneAbilitySlot.Q ? self.rankQ : (prio[i] == LaneAbilitySlot.W ? self.rankW : self.rankE);
                    if (cur < Mathf.Min(cap, allowed))
                    {
                        match.EnqueueOrApplyOrder(new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.LevelAbility, param = (int)prio[i] });
                        return;
                    }
                }
            }
        }

        private void TryShopNextItem(LaneMatch match, HeroSnap self)
        {
            int[] order = self.heroId == LaneHeroId.Ogre ? OgreBuild
                : (self.heroId == LaneHeroId.Miravel ? MiravelBuild
                : (self.heroId == LaneHeroId.Swordsman ? SwordsmanBuild
                : (self.heroId == LaneHeroId.AllPassive ? AllPassiveBuild
                : (self.heroId == LaneHeroId.BombPlanter ? BombPlanterBuild : LaserBuild))));

            int nextPurchaseId = SelectNextBotPurchaseId(order, self.items, self.gold);
            if (nextPurchaseId > 0)
            {
                match.EnqueueOrApplyOrder(new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.BuyItem, param = nextPurchaseId });
            }
        }

        public static int SelectNextBotPurchaseId(int[] order, int[] inventory, int currentGold)
        {
            if (order == null || order.Length == 0 || inventory == null) return 0;

            int[] remaining = new int[inventory.Length];
            for (int s = 0; s < inventory.Length; s++)
            {
                remaining[s] = LaneItems.MigrateItemId(inventory[s]);
            }

            for (int i = 0; i < order.Length; i++)
            {
                int targetId = LaneItems.MigrateItemId(order[i]);
                if (targetId <= 0) continue;

                int completedSlot = -1;
                for (int s = 0; s < remaining.Length; s++)
                {
                    if (remaining[s] == targetId)
                    {
                        completedSlot = s;
                        break;
                    }
                }
                if (completedSlot >= 0)
                {
                    remaining[completedSlot] = -1;
                    continue;
                }

                // Target is not yet completed: buy full item/combine if affordable first.
                PurchasePlan directPlan = LaneItems.ResolvePurchase(targetId, inventory, currentGold);
                if (directPlan.CanPurchase)
                {
                    return targetId;
                }

                // Otherwise step through missing recipe components, preferring completed sub-recipes (shallower depth) before deeper leaves.
                var treeWorking = new int[remaining.Length];
                for (int s = 0; s < remaining.Length; s++) treeWorking[s] = remaining[s];

                var candidates = new List<(int itemId, int depth)>();
                int maxDepth = CollectMissingRecipeCandidates(targetId, treeWorking, 1, candidates);
                for (int d = 1; d <= maxDepth; d++)
                {
                    for (int c = 0; c < candidates.Count; c++)
                    {
                        if (candidates[c].depth != d) continue;
                        PurchasePlan subPlan = LaneItems.ResolvePurchase(candidates[c].itemId, inventory, currentGold);
                        if (subPlan.CanPurchase)
                        {
                            return candidates[c].itemId;
                        }
                    }
                }

                // Wait for more gold rather than skipping ahead in the build path.
                break;
            }
            return 0;
        }

        private static int CollectMissingRecipeCandidates(
            int targetId,
            int[] workingInventory,
            int depth,
            List<(int itemId, int depth)> candidates)
        {
            if (!LaneItems.TryGet(targetId, out LaneItemDef def) || def.Recipe == null || def.Recipe.Length == 0)
            {
                return depth - 1;
            }

            int maxDepth = depth;
            for (int r = 0; r < def.Recipe.Length; r++)
            {
                RecipeIngredient req = def.Recipe[r];
                for (int q = 0; q < req.Quantity; q++)
                {
                    int directSlot = -1;
                    for (int s = 0; s < workingInventory.Length; s++)
                    {
                        if (workingInventory[s] == req.ItemId)
                        {
                            directSlot = s;
                            break;
                        }
                    }

                    if (directSlot >= 0)
                    {
                        workingInventory[directSlot] = -1;
                    }
                    else
                    {
                        candidates.Add((req.ItemId, depth));
                        int subDepth = CollectMissingRecipeCandidates(req.ItemId, workingInventory, depth + 1, candidates);
                        if (subDepth > maxDepth) maxDepth = subDepth;
                    }
                }
            }
            return maxDepth;
        }

        private bool TryStepOnOrb(LaneSnapshot snap, HeroSnap self, Vector2 selfPos, TowerSnap enemyTower, out Vector2 orbPos)
        {
            float best = 4.6f;
            orbPos = Vector2.zero;
            bool found = false;

            for (int i = 0; i < snap.orbs.Count; i++)
            {
                OrbSnap o = snap.orbs[i];
                Vector2 p = new Vector2(o.x, o.y);
                if (IsUnsafeTowerZone(snap, self, enemyTower, p)) continue;
                float d = Vector2.Distance(selfPos, p);
                if (d < best)
                {
                    best = d;
                    orbPos = p;
                    found = true;
                }
            }
            return found;
        }

        private void TryBuyStandardStarter(LaneMatch match, HeroSnap self)
        {
            int starterId = LaneItemIds.BrawlersBuckler;
            if (string.Equals(assignedLane, "Jungle", System.StringComparison.OrdinalIgnoreCase))
            {
                starterId = LaneItemIds.ForestersHatchet;
            }
            else if (self.heroId == LaneHeroId.Miravel)
            {
                starterId = LaneItemIds.CompanionsLantern;
            }
            else if (self.heroId == LaneHeroId.Swordsman)
            {
                starterId = LaneItemIds.MinersHatchet;
            }
            else if (self.heroId == LaneHeroId.LaserShooter || self.heroId == LaneHeroId.BombPlanter)
            {
                starterId = LaneItemIds.ManaDewVial;
            }
            match.EnqueueOrApplyOrder(new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.BuyItem, param = starterId });
        }

        private bool TickStandardMacroDecision(
            LaneMatch match, LaneSnapshot snap, HeroSnap self, Vector2 selfPos, float hpPct, bool enemyVisible, float enemyDist)
        {
            // 1. Contest active 99% major objective captures within roaming distance
            if (snap.majorObjectives != null && hpPct >= 0.42f && (!enemyVisible || enemyDist > 5.5f))
            {
                for (int i = 0; i < snap.majorObjectives.Count; i++)
                {
                    MajorObjectiveSnap mo = snap.majorObjectives[i];
                    if (mo.phase != MajorObjectivePhase.Capturing) continue;
                    bool needsOurPresence = mo.contested || mo.controllingTeam != (int)team;
                    Vector2 pitPos = new Vector2(mo.x, mo.y);
                    float d = Vector2.Distance(selfPos, pitPos);
                    if (needsOurPresence && d <= 44f)
                    {
                        SendMoveIfNeeded(match, self, pitPos);
                        return true;
                    }
                }
            }

            // 2. Counter-ward visible enemy Observer/Sentry wards cleanly
            if (HeroControlCatalog.ForHero(self.heroId).SupportsBasicAttack && snap.wards != null)
            {
                for (int i = 0; i < snap.wards.Count; i++)
                {
                    WardSnap w = snap.wards[i];
                    if (w.team == team || w.hp <= 0) continue;
                    bool vis = team == LaneTeam.Blue ? w.visibleToBlue : w.visibleToRed;
                    if (!vis) continue;
                    var wp = new Vector2(w.x, w.y);
                    if (Vector2.Distance(selfPos, wp) <= 6.8f)
                    {
                        SendNonMoveOrder(match, new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.AttackWard, targetId = w.id, point = wp });
                        return true;
                    }
                }
            }

            // 3. Drop shared Observer/Sentry wards along forward bushes or active objectives
            if (wardCheckAccum >= 8.0f && self.wardCharges > 0 && self.phase == LanePhase.Idle && (!enemyVisible || enemyDist > 7.5f))
            {
                wardCheckAccum = 0f;
                Vector2 wardTarget = selfPos;
                bool wantSentry = false;
                if (snap.majorObjectives != null)
                {
                    for (int i = 0; i < snap.majorObjectives.Count; i++)
                    {
                        var mo = snap.majorObjectives[i];
                        var mp = new Vector2(mo.x, mo.y);
                        if (mo.phase == MajorObjectivePhase.Alive && Vector2.Distance(selfPos, mp) <= 9.5f)
                        {
                            wardTarget = selfPos + (mp - selfPos).normalized * Mathf.Min(match.Tuning.wardPlacementRange - 0.5f, Vector2.Distance(selfPos, mp));
                            wantSentry = true;
                            break;
                        }
                    }
                }
                if (wardTarget == selfPos && Vector2.Distance(selfPos, match.Map.FountainPos(team)) > 28f)
                {
                    wardTarget = selfPos + (team == LaneTeam.Blue ? Vector2.right : Vector2.left) * 3.0f;
                }
                if (Vector2.Distance(selfPos, match.Map.FountainPos(team)) > 26f)
                {
                    SendNonMoveOrder(match, new LaneOrder
                    {
                        team = team,
                        actorHeroId = self.id,
                        kind = wantSentry ? LaneOrderKind.PlaceSentryWard : LaneOrderKind.PlaceObserverWard,
                        point = wardTarget,
                    });
                    return true;
                }
            }

            // 4. Jungle / River Wanderer clearing for Junglers or between wave downtime
            bool isJungler = string.Equals(assignedLane, "Jungle", System.StringComparison.OrdinalIgnoreCase);
            bool hasLaneMinionClose = FindClosestEnemyMinion(snap, selfPos) != null;
            if ((isJungler || (!hasLaneMinionClose && !enemyVisible)) && hpPct >= 0.52f && snap.monsters != null)
            {
                MonsterSnap bestMon = null;
                float bestDist = isJungler ? 65f : 18f;
                for (int i = 0; i < snap.monsters.Count; i++)
                {
                    MonsterSnap mon = snap.monsters[i];
                    if (mon.hp <= 0f) continue;
                    bool vis = team == LaneTeam.Blue ? mon.visibleToBlue : mon.visibleToRed;
                    if (!vis) continue;
                    float d = Vector2.Distance(selfPos, new Vector2(mon.x, mon.y));
                    if (d < bestDist)
                    {
                        bestDist = d;
                        bestMon = mon;
                    }
                }
                if (bestMon != null)
                {
                    var mPos = new Vector2(bestMon.x, bestMon.y);
                    if (self.heroId == LaneHeroId.Ogre)
                    {
                        if (bestDist <= 4.0f && self.rankQ >= 1 && self.cdQ <= 0f)
                        {
                            SendNonMoveOrder(match, new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.CastQ, point = mPos });
                            return true;
                        }
                        SendMoveIfNeeded(match, self, mPos);
                        return true;
                    }
                    SendNonMoveOrder(match, new LaneOrder { team = team, actorHeroId = self.id, kind = LaneOrderKind.AttackMonster, targetId = bestMon.id, point = mPos });
                    return true;
                }
            }

            return false;
        }

        private Vector2 GetDefaultAdvancePoint(LaneMatch match, LaneSnapshot snap, Vector2 selfPos)
        {
            if (snap.isStandardMode && match.Map.SylvanData != null && match.Map.SylvanData.lanes != null && match.Map.SylvanData.lanes.Length > 0)
            {
                string targetLane = assignedLane;
                LanePolylineDto chosen = match.Map.SylvanData.lanes[0];
                if (!string.IsNullOrEmpty(targetLane))
                {
                    for (int i = 0; i < match.Map.SylvanData.lanes.Length; i++)
                    {
                        if (string.Equals(match.Map.SylvanData.lanes[i].name, targetLane, System.StringComparison.OrdinalIgnoreCase))
                        {
                            chosen = match.Map.SylvanData.lanes[i];
                            break;
                        }
                    }
                }
                if (chosen.pts != null && chosen.pts.Length > 0)
                {
                    int midIdx = chosen.pts.Length / 2;
                    return chosen.pts[midIdx].ToVec2();
                }
            }
            return MidLaneBias(team);
        }

        private static bool IsHeroVisibleToTeam(LaneSnapshot snap, LaneTeam viewerTeam, HeroSnap h)
        {
            if (h == null || h.phase == LanePhase.Dead) return false;
            if (h.team == viewerTeam) return true;
            if (h.invisible) return false;
            return !snap.isStandardMode || (viewerTeam == LaneTeam.Blue ? h.visibleToBlue : h.visibleToRed);
        }

        private HeroSnap ResolveSelfHero(LaneSnapshot snap)
        {
            if (snap == null) return null;
            if (actorHeroId > 0)
            {
                for (int i = 0; i < snap.heroes.Count; i++)
                {
                    if (snap.heroes[i].id == actorHeroId) return snap.heroes[i];
                }
            }
            return FindHero(snap, team);
        }

        private static HeroSnap FindNearestVisibleEnemyHero(LaneSnapshot snap, HeroSnap self)
        {
            if (snap == null || self == null) return null;
            var selfPos = new Vector2(self.x, self.y);
            HeroSnap best = null;
            float bestDist = float.MaxValue;
            for (int i = 0; i < snap.heroes.Count; i++)
            {
                HeroSnap h = snap.heroes[i];
                if (h.team == self.team || !IsHeroVisibleToTeam(snap, self.team, h)) continue;
                float d = Vector2.Distance(selfPos, new Vector2(h.x, h.y));
                if (d < bestDist)
                {
                    bestDist = d;
                    best = h;
                }
            }
            return best;
        }

        private static TowerSnap FindNearestEnemyTower(LaneSnapshot snap, Vector2 from, LaneTeam enemyTeam)
        {
            TowerSnap best = null;
            float bestD = float.MaxValue;
            for (int i = 0; i < snap.towers.Count; i++)
            {
                TowerSnap t = snap.towers[i];
                if (t.team != enemyTeam || !t.alive) continue;
                float d = Vector2.Distance(from, new Vector2(t.x, t.y));
                if (d < bestD)
                {
                    bestD = d;
                    best = t;
                }
            }
            return best;
        }

        private static HeroSnap FindHero(LaneSnapshot snap, LaneTeam t)
        {
            for (int i = 0; i < snap.heroes.Count; i++)
            {
                if (snap.heroes[i].team == t) return snap.heroes[i];
            }
            return null;
        }

        private static TowerSnap FindTower(LaneSnapshot snap, LaneTeam t)
        {
            for (int i = 0; i < snap.towers.Count; i++)
            {
                if (snap.towers[i].team == t) return snap.towers[i];
            }
            return null;
        }

        private bool HasHealthyFriendlyMinionUnderTower(LaneSnapshot snap, Vector2 towerPos, float range, float minHp = 85f)
        {
            for (int i = 0; i < snap.minions.Count; i++)
            {
                MinionSnap m = snap.minions[i];
                if (m.team != team || m.hp <= minHp) continue;
                if (Vector2.Distance(new Vector2(m.x, m.y), towerPos) <= range - 0.35f) return true;
            }
            return false;
        }

        private bool IsUnsafeTowerZone(LaneSnapshot snap, HeroSnap self, TowerSnap enemyTower, Vector2 pos)
        {
            if (enemyTower == null || !enemyTower.alive) return false;
            Vector2 tPos = new Vector2(enemyTower.x, enemyTower.y);
            if (Vector2.Distance(pos, tPos) > enemyTower.attackRange + 0.9f) return false;
            if (enemyTower.targetId == self.id) return true;
            return !HasHealthyFriendlyMinionUnderTower(snap, tPos, enemyTower.attackRange);
        }

        private Vector2 ClampSafeOutsideEnemyTower(LaneSnapshot snap, HeroSnap self, TowerSnap enemyTower,
            Vector2 ownFountain, Vector2 desired, bool allowTowerDive)
        {
            if (allowTowerDive || !IsUnsafeTowerZone(snap, self, enemyTower, desired))
            {
                return desired;
            }
            Vector2 tPos = new Vector2(enemyTower.x, enemyTower.y);
            Vector2 dirHome = (ownFountain - tPos).sqrMagnitude > 0.01f
                ? (ownFountain - tPos).normalized
                : (team == LaneTeam.Blue ? Vector2.left : Vector2.right);
            return tPos + dirHome * (enemyTower.attackRange + 1.4f);
        }

        private MinionSnap FindClosestEnemyMinion(LaneSnapshot snap, Vector2 from)
        {
            MinionSnap best = null;
            float bestD = float.MaxValue;
            for (int i = 0; i < snap.minions.Count; i++)
            {
                MinionSnap m = snap.minions[i];
                if (m.team == team || m.hp <= 0f) continue;
                float d = Vector2.Distance(from, new Vector2(m.x, m.y));
                if (d < bestD)
                {
                    bestD = d;
                    best = m;
                }
            }
            return best;
        }

        private MinionSnap FindLowestEnemyMinion(LaneSnapshot snap, Vector2 from, float maxRange)
        {
            MinionSnap best = null;
            float bestHp = float.MaxValue;
            for (int i = 0; i < snap.minions.Count; i++)
            {
                MinionSnap m = snap.minions[i];
                if (m.team == team || m.hp <= 0f) continue;
                if (Vector2.Distance(from, new Vector2(m.x, m.y)) > maxRange) continue;
                if (m.hp < bestHp)
                {
                    bestHp = m.hp;
                    best = m;
                }
            }
            return best;
        }

        private int CountNearbyEnemyMinions(LaneSnapshot snap, Vector2 center, float radius)
        {
            int count = 0;
            for (int i = 0; i < snap.minions.Count; i++)
            {
                MinionSnap m = snap.minions[i];
                if (m.team == team || m.hp <= 0f) continue;
                if (Vector2.Distance(center, new Vector2(m.x, m.y)) <= radius) count++;
            }
            return count;
        }

        private static Vector2 MidLaneBias(LaneTeam team) =>
            team == LaneTeam.Blue ? new Vector2(-1.5f, 0f) : new Vector2(1.5f, 0f);
    }
}
