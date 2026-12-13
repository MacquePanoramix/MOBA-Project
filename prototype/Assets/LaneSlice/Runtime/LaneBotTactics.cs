using System.Collections.Generic;
using UnityEngine;

namespace Moba.LaneSlice
{
    public enum BotTacticalCmdKind : byte
    {
        None = 0,
        Move = 1,
        AttackMove = 2,
        AttackOrder = 3, // deduplicated via SendAttackOrderIfNeeded
        NonMoveOrder = 4,
        PreserveWindup = 5,
    }

    public struct BotTacticalOutput
    {
        public BotTacticalCmdKind cmdKind;
        public LaneOrder order;
        public Vector2 moveDest;
        public BotFightStance stance;
        public string actionLabel;
        public bool isSkillshot;
        public bool preservedWindup;
    }

    /// <summary>
    /// Stage 5 fight selection, bounded 1-3s tactical scoring, and 6 specialized role-agnostic hero modules.
    /// Reads ONLY TeamPerceptionView, BotMemory, and LaneMap (zero omniscient state, zero per-tick allocations).
    /// </summary>
    public static class LaneBotTactics
    {
        public static float ComputePendingBombDamageOn(TeamPerceptionView view, int planterHeroId, HeroSnap enemy)
        {
            if (view == null || enemy == null) return 0f;
            float sum = 0f;
            float mit = 100f / (100f + Mathf.Max(0f, enemy.armor));
            var ePos = new Vector2(enemy.x, enemy.y);

            for (int i = 0; i < view.AlliedBombs.Count; i++)
            {
                BombSnap b = view.AlliedBombs[i];
                if (planterHeroId > 0 && b.planterHeroId != planterHeroId) continue;
                bool hitsTarget = (!b.dropped && b.carrierHeroId == enemy.id) ||
                                  (Vector2.Distance(new Vector2(b.x, b.y), ePos) <= b.radius);
                if (hitsTarget)
                {
                    float dmgMult = (1f - Mathf.Clamp01(enemy.damageReduction)) * Mathf.Max(0.1f, enemy.damageTakenMult);
                    sum += b.baseDamage * (1f + b.ampBonus) * mit * dmgMult;
                }
            }
            return sum;
        }

        public static BotFightStance EvaluateFightStance(
            TeamPerceptionView view,
            BotMemory memory,
            HeroSnap self,
            HeroSnap enemy,
            BotTowerView enemyTower,
            BotPersonality personality,
            out float advantageRatio)
        {
            advantageRatio = 1f;
            if (self == null) return BotFightStance.Disengage;
            if (enemy == null) return BotFightStance.PokeAndKite;

            var selfPos = new Vector2(self.x, self.y);
            var ePos = new Vector2(enemy.x, enemy.y);
            float hpPct = self.maxHp > 0f ? self.hp / self.maxHp : 1f;
            float eHpPct = enemy.maxHp > 0f ? enemy.hp / enemy.maxHp : 1f;

            // Effective HP + combat stats + active buffs (Awakening, stances, observed enemy R CD)
            float selfEhp = (self.hp + self.shieldHp) * (1f + 0.005f * (self.armor + self.magicResist));
            float enemyEhp = (enemy.hp + enemy.shieldHp) * (1f + 0.005f * (enemy.armor + enemy.magicResist));

            float selfPower = selfEhp * (1f + self.attackDamage * 0.007f + self.level * 0.06f);
            float enemyPower = enemyEhp * (1f + enemy.attackDamage * 0.007f + enemy.level * 0.06f);

            if (self.heroId == LaneHeroId.AllPassive)
            {
                if (self.passiveAwakened) selfPower *= 1.32f;
                else
                {
                    if (self.passiveQBuffTimer > 0f) selfPower *= 1.10f;
                    if (self.passiveWBuffTimer > 0f) selfPower *= 1.12f;
                    if (self.passiveRBuffTimer > 0f) selfPower *= 1.12f;
                }
            }
            if (enemy.heroId == LaneHeroId.AllPassive && enemy.passiveAwakened)
            {
                enemyPower *= 1.30f;
            }

            if (memory != null && memory.TryGetEnemy(enemy.id, out BotEnemyMemory em) &&
                em.inferredUltCooldownUntil > view.MatchTime)
            {
                enemyPower *= 0.86f;
            }

            // Local headcount + FoW missing-enemy uncertainty when deep past river
            int nearAllies = 0;
            for (int i = 0; i < view.Allies.Count; i++)
            {
                HeroSnap a = view.Allies[i];
                if (a.id != self.id && a.phase != LanePhase.Dead &&
                    Vector2.Distance(selfPos, new Vector2(a.x, a.y)) <= 13.5f)
                {
                    nearAllies++;
                }
            }
            int nearEnemies = 0;
            for (int i = 0; i < view.VisibleEnemies.Count; i++)
            {
                HeroSnap ve = view.VisibleEnemies[i];
                if (Vector2.Distance(selfPos, new Vector2(ve.x, ve.y)) <= 14.5f) nearEnemies++;
            }

            int unknownMissing = 0;
            if (memory != null && view.IsStandardMode)
            {
                bool onEnemyHalf = Vector2.Distance(selfPos, view.EnemyFountainPos) <
                                   Vector2.Distance(selfPos, view.OwnFountainPos);
                if (onEnemyHalf)
                {
                    foreach (BotEnemyMemory tracked in memory.AllTrackedEnemies)
                    {
                        if (tracked.alive && !tracked.currentlyVisible && tracked.ConfidenceAt(view.MatchTime) < 0.35f)
                        {
                            unknownMissing++;
                        }
                    }
                }
            }

            selfPower *= (1f + 0.34f * nearAllies);
            enemyPower *= (1f + 0.34f * Mathf.Max(0, nearEnemies - 1) + 0.14f * unknownMissing);

            if (self.heroId == LaneHeroId.BombPlanter)
            {
                float pendingBombDmg = ComputePendingBombDamageOn(view, self.id, enemy);
                if (pendingBombDmg >= enemy.hp * 0.92f)
                {
                    // Bombs already lethal: avoid unnecessary risk!
                    advantageRatio = 0.68f;
                    return BotFightStance.Disengage;
                }
                if (pendingBombDmg > enemy.hp * 0.45f)
                {
                    selfPower *= 1.18f;
                }
            }

            if (LaneBotMechanics.IsUnsafeTowerPoint(view, self.id, enemyTower, ePos) && eHpPct > 0.22f)
            {
                enemyPower *= 1.65f;
            }

            advantageRatio = Mathf.Clamp((selfPower / Mathf.Max(1f, enemyPower)) * personality.aggression, 0.30f, 2.50f);

            if (hpPct < 0.28f && eHpPct > 0.40f) return BotFightStance.Disengage;
            if (advantageRatio >= 1.32f || (eHpPct < 0.34f && hpPct > 0.36f)) return BotFightStance.AllInCommit;
            if (advantageRatio >= 0.92f || nearAllies > 0) return BotFightStance.ShortTrade;
            if (advantageRatio >= 0.65f) return BotFightStance.PokeAndKite;
            return BotFightStance.Disengage;
        }

        public static float ScoreTacticalAbility(
            float expectedDmg,
            float targetHp,
            float hitProbability,
            float ccValue,
            float survivalBonus,
            float manaCost,
            float selfMana,
            float selfMaxMana,
            float reserveMana)
        {
            float killBonus = expectedDmg * hitProbability >= targetHp * 0.92f ? 0.55f : 0f;
            float manaRatio = (selfMaxMana > 0f && manaCost > 0f) ? (manaCost / selfMaxMana) : 0f;
            float reservePenalty = (selfMana - manaCost < reserveMana && killBonus <= 0f) ? 0.48f : 0f;
            float dmgNorm = Mathf.Clamp01((expectedDmg * hitProbability) / Mathf.Max(120f, targetHp * 0.55f));
            return dmgNorm * 0.70f + ccValue * 0.35f + survivalBonus + killBonus - manaRatio * 0.45f - reservePenalty;
        }

        public static BotTacticalOutput ExecuteTacticalStep(
            LaneMatch match,
            TeamPerceptionView view,
            BotMemory memory,
            HeroSnap self,
            HeroSnap enemy,
            BotTowerView enemyTower,
            BotGoalDecision decision,
            BotSkillProfile skill,
            BotPersonality personality,
            bool suppressLastHits,
            Vector2 advanceFallback)
        {
            float advRatio = 1f;
            BotFightStance stance = enemy != null
                ? EvaluateFightStance(view, memory, self, enemy, enemyTower, personality, out advRatio)
                : BotFightStance.PokeAndKite;

            var selfPos = new Vector2(self.x, self.y);
            bool enemyVisible = enemy != null;
            Vector2 enemyPos = enemyVisible ? new Vector2(enemy.x, enemy.y) : advanceFallback;
            float enemyDist = enemyVisible ? Vector2.Distance(selfPos, enemyPos) : 99f;
            float hpPct = self.maxHp > 0f ? self.hp / self.maxHp : 1f;
            bool allowTowerDive = enemyVisible &&
                (enemy.hp / Mathf.Max(1f, enemy.maxHp)) < 0.18f &&
                hpPct > 0.55f &&
                enemyDist < 4.5f;

            // Predictive wave / CS decision (shared across kits when wave management applies)
            BotLastHitResult lastHit = LaneBotMechanics.EvaluatePredictiveLastHit(
                match, view, self, enemyTower, decision.goal, skill, suppressLastHits, maxScanRange: 7.4f);

            BotTacticalOutput output;
            switch (self.heroId)
            {
                case LaneHeroId.Ogre:
                    output = ExecuteOgre(match, view, memory, self, enemy, enemyTower, stance, skill, lastHit, allowTowerDive, advanceFallback);
                    break;
                case LaneHeroId.Miravel:
                    output = ExecuteMiravel(match, view, memory, self, enemy, enemyTower, stance, skill, lastHit, allowTowerDive, advanceFallback, suppressLastHits);
                    break;
                case LaneHeroId.Swordsman:
                    output = ExecuteSwordsman(match, view, memory, self, enemy, enemyTower, stance, skill, lastHit, allowTowerDive, advanceFallback, suppressLastHits);
                    break;
                case LaneHeroId.LaserShooter:
                    output = ExecuteLaserShooter(match, view, memory, self, enemy, enemyTower, stance, skill, lastHit, allowTowerDive, advanceFallback, suppressLastHits);
                    break;
                case LaneHeroId.AllPassive:
                    output = ExecuteAllPassive(match, view, memory, self, enemy, enemyTower, stance, skill, lastHit, allowTowerDive, advanceFallback, suppressLastHits);
                    break;
                case LaneHeroId.BombPlanter:
                    output = ExecuteBombPlanter(match, view, memory, self, enemy, enemyTower, stance, skill, lastHit, allowTowerDive, advanceFallback, suppressLastHits);
                    break;
                default:
                    output = MakeAttackMove(self.team, self.id, advanceFallback, stance, "Advance");
                    break;
            }

            output.stance = stance;
            return output;
        }

        // -------------------------------------------------------------------------
        // 1. OGRE MODULE
        // -------------------------------------------------------------------------
        private static BotTacticalOutput ExecuteOgre(
            LaneMatch match, TeamPerceptionView view, BotMemory memory, HeroSnap self, HeroSnap enemy,
            BotTowerView enemyTower, BotFightStance stance, BotSkillProfile skill, BotLastHitResult lastHit,
            bool allowTowerDive, Vector2 advanceTarget)
        {
            var selfPos = new Vector2(self.x, self.y);
            bool enemyVisible = enemy != null;
            Vector2 enemyPos = enemyVisible ? new Vector2(enemy.x, enemy.y) : advanceTarget;
            float enemyDist = enemyVisible ? Vector2.Distance(selfPos, enemyPos) : 99f;
            bool enemyUnderUnsafeTower = !allowTowerDive && LaneBotMechanics.IsUnsafeTowerPoint(view, self.id, enemyTower, enemyPos);
            float windSpd = Mathf.Max(0.5f, self.ogreWindupSpeed);

            if (enemyVisible && !enemyUnderUnsafeTower)
            {
                // R combo commitment on favorable fights or low-HP targets
                if (self.rankR >= 1 && self.cdR <= 0f && enemyDist <= 3.7f &&
                    (stance == BotFightStance.AllInCommit || enemy.hp / Mathf.Max(1f, enemy.maxHp) < 0.72f))
                {
                    Vector2 predR = LaneBotMechanics.PredictInterceptPoint(
                        match, memory, selfPos, enemy, match.Tuning.ogreRFastWindup / windSpd, 0f, skill, self.id, view.Tick, out _);
                    return MakeCast(self.team, self.id, LaneOrderKind.CastR, predR, BotFightStance.AllInCommit, "OgreRCommit", true);
                }

                // E AoE stomp
                float eCastRange = self.ogreERadius > 0.5f ? self.ogreERadius - 0.15f : 2.15f;
                if (self.rankE >= 1 && self.cdE <= 0f && enemyDist <= Mathf.Max(1.8f, eCastRange))
                {
                    float eDmg = match.Tuning.ogreEDamageFormula.Evaluate(self.rankE, self.attackDamage);
                    float eVal = ScoreTacticalAbility(eDmg, enemy.hp, 0.90f, 0.85f, 0.10f, 0f, 0f, 0f, 0f);
                    if (eVal >= 0.35f || stance == BotFightStance.AllInCommit)
                    {
                        return MakeCast(self.team, self.id, LaneOrderKind.CastE, enemyPos, stance, "OgreEStomp", true);
                    }
                }

                // W directional knockback: peel away if disengaging or knock back toward allied tower when aggressive!
                if (self.rankW >= 1 && self.cdW <= 0f && enemyDist <= 2.95f)
                {
                    Vector2 aimW = LaneBotMechanics.PredictInterceptPoint(
                        match, memory, selfPos, enemy, match.Tuning.ogreWWindup / windSpd, 0f, skill, self.id, view.Tick, out float pW);
                    if (pW >= 0.45f || stance == BotFightStance.Disengage)
                    {
                        return MakeCast(self.team, self.id, LaneOrderKind.CastW, aimW, stance, "OgreWSweep", true);
                    }
                }

                // Q slow predictive slam: skip wasting long windup near max range on fast fleeing enemy if hitProb < 0.34
                if (self.rankQ >= 1 && self.cdQ <= 0f && enemyDist <= 4.45f)
                {
                    float qWind = match.Tuning.ogreQWindup / windSpd;
                    Vector2 aimQ = LaneBotMechanics.PredictInterceptPoint(
                        match, memory, selfPos, enemy, qWind, 0f, skill, self.id, view.Tick, out float hitP);
                    if (view.VisibleEnemies.Count >= 2)
                    {
                        Vector2 multiQ = LaneBotMechanics.FindBestAoePoint(selfPos, 4.4f, 1.35f, view.VisibleEnemies, view.VisibleEnemyMinions, false, out int hits);
                        if (hits >= 2) { aimQ = multiQ; hitP = Mathf.Max(hitP, 0.72f); }
                    }
                    float qDmg = match.Tuning.ogreQDamageFormula.Evaluate(self.rankQ, self.attackDamage);
                    float qScore = ScoreTacticalAbility(qDmg, enemy.hp, hitP, 0.75f, 0f, 0f, 0f, 0f, 0f);
                    if (hitP >= 0.34f && qScore >= 0.35f)
                    {
                        return MakeCast(self.team, self.id, LaneOrderKind.CastQ, aimQ, stance, "OgreQSlam", true);
                    }
                }
            }

            // Predictive minion wave abilities (attack or wait cleanly)
            if (lastHit.action == BotLastHitAction.AttackNow && lastHit.target != null)
            {
                var mPos = new Vector2(lastHit.target.x, lastHit.target.y);
                float d = Vector2.Distance(selfPos, mPos);
                if (d <= 2.3f && self.rankE >= 1 && self.cdE <= 0f)
                {
                    return MakeCast(self.team, self.id, LaneOrderKind.CastE, mPos, stance, "OgreWaveE", false);
                }
                if (d <= 2.6f && self.rankW >= 1 && self.cdW <= 0f)
                {
                    return MakeCast(self.team, self.id, LaneOrderKind.CastW, mPos, stance, "OgreWaveW", true);
                }
                if (d <= 4.2f && self.rankQ >= 1 && self.cdQ <= 0f)
                {
                    return MakeCast(self.team, self.id, LaneOrderKind.CastQ, mPos, stance, "OgreWaveQ", true);
                }
                return MakeMove(self.team, self.id, ClampSafe(match, view, self, enemyTower, selfPos, mPos, allowTowerDive), stance, "OgreApproachCS");
            }

            if (lastHit.action == BotLastHitAction.WaitForTiming && (!enemyVisible || enemyDist > 5.5f))
            {
                return MakeMove(self.team, self.id, ClampSafe(match, view, self, enemyTower, selfPos, lastHit.holdPos, allowTowerDive), stance, "OgreWaitCS");
            }

            if (lastHit.action == BotLastHitAction.PushWave && lastHit.target != null)
            {
                var mPos = new Vector2(lastHit.target.x, lastHit.target.y);
                float d = Vector2.Distance(selfPos, mPos);
                if (d <= 2.3f && self.rankE >= 1 && self.cdE <= 0f)
                {
                    return MakeCast(self.team, self.id, LaneOrderKind.CastE, mPos, stance, "OgrePushE", false);
                }
                if (d <= 2.5f && self.rankW >= 1 && self.cdW <= 0f)
                {
                    return MakeCast(self.team, self.id, LaneOrderKind.CastW, mPos, stance, "OgrePushW", true);
                }
                if (d <= 4.0f && self.rankQ >= 1 && self.cdQ <= 0f)
                {
                    Vector2 multi = LaneBotMechanics.FindBestAoePoint(selfPos, 4.0f, 2.0f, null, view.VisibleEnemyMinions, true, out int hits);
                    return MakeCast(self.team, self.id, LaneOrderKind.CastQ, hits >= 2 ? multi : mPos, stance, "OgrePushQ", true);
                }
            }

            Vector2 skirmishSpot = (enemyVisible && !enemyUnderUnsafeTower && stance != BotFightStance.Disengage)
                ? LaneBotMechanics.ComputeOptimalSpacingPos(match, view, memory, self, enemy, enemyTower, 2.5f, isRanged: false, allowTowerDive)
                : advanceTarget;
            skirmishSpot = ClampSafe(match, view, self, enemyTower, selfPos, skirmishSpot, allowTowerDive);
            return MakeMove(self.team, self.id, skirmishSpot, stance, "OgrePosition");
        }

        // -------------------------------------------------------------------------
        // 2. MIRAVEL MODULE
        // -------------------------------------------------------------------------
        private static BotTacticalOutput ExecuteMiravel(
            LaneMatch match, TeamPerceptionView view, BotMemory memory, HeroSnap self, HeroSnap enemy,
            BotTowerView enemyTower, BotFightStance stance, BotSkillProfile skill, BotLastHitResult lastHit,
            bool allowTowerDive, Vector2 advanceTarget, bool suppressLastHits)
        {
            var selfPos = new Vector2(self.x, self.y);
            bool enemyVisible = enemy != null;
            Vector2 enemyPos = enemyVisible ? new Vector2(enemy.x, enemy.y) : advanceTarget;
            float enemyDist = enemyVisible ? Vector2.Distance(selfPos, enemyPos) : 99f;
            float hpPct = self.maxHp > 0f ? self.hp / self.maxHp : 1f;
            float rReserve = self.rankR >= 1 && self.cdR <= 0f ? Mathf.Min(self.costR * 1.4f, 45f) : 0f;

            // E ward on engaged enemy or when protecting an ally in skirmish
            if (enemyVisible && enemyDist <= 5.4f && self.rankE >= 1 && self.cdE <= 0f &&
                self.mana >= self.costE + (stance == BotFightStance.AllInCommit ? 0f : rReserve * 0.5f))
            {
                return MakeCast(self.team, self.id, LaneOrderKind.CastE, selfPos, stance, "MiravelEWard", false);
            }

            // Defensive W decoy juke when close threat & wounded
            if (enemyVisible && enemyDist <= 3.3f && (hpPct < 0.65f || stance == BotFightStance.Disengage) &&
                self.rankW >= 1 && self.cdW <= 0f && self.mana >= self.costW)
            {
                Vector2 retreatFallback = view.Team == LaneTeam.Blue ? Vector2.left : Vector2.right;
                Vector2 retreatDir = (view.OwnFountainPos - selfPos).sqrMagnitude > 0.01f
                    ? (view.OwnFountainPos - selfPos).normalized
                    : retreatFallback;
                return MakeCast(self.team, self.id, LaneOrderKind.CastW, selfPos + retreatDir * 2.5f, stance, "MiravelWDecoy", false);
            }

            // R Sanctum: cast when mana healthy, safe from untanked tower, and target inside aura/fight
            if (enemyVisible && enemyDist <= 4.7f && self.rankR >= 1 && self.cdR <= 0f &&
                (stance == BotFightStance.AllInCommit || (enemy.hp / Mathf.Max(1f, enemy.maxHp) < 0.78f && view.Allies.Count >= 1)) &&
                self.mana >= Mathf.Max(38f, self.costR * 1.5f) &&
                !LaneBotMechanics.IsUnsafeTowerPoint(view, self.id, enemyTower, selfPos))
            {
                return MakeCast(self.team, self.id, LaneOrderKind.CastR, enemyPos, stance, "MiravelRSanctum", false);
            }

            // Orb walk / ranged kiting if enemy dives too close (< 70% basic range)
            float range = match.Tuning.luisBasicRange;
            if (enemyVisible && enemyDist < range * 0.62f && (self.phase == LanePhase.Recover || self.phase == LanePhase.Idle))
            {
                Vector2 kitePos = LaneBotMechanics.ComputeOptimalSpacingPos(match, view, memory, self, enemy, enemyTower, range, isRanged: true, allowTowerDive);
                return MakeMove(self.team, self.id, kitePos, stance, "MiravelKite");
            }

            // Predictive CS
            if (lastHit.action == BotLastHitAction.AttackNow && lastHit.target != null)
            {
                return MakeAttack(self.team, self.id, LaneOrderKind.AttackMinion, lastHit.target.id,
                    new Vector2(lastHit.target.x, lastHit.target.y), stance, "MiravelLastHit");
            }

            // Harass hero safely while holding wave timing
            bool canSafelyPoke = enemyVisible && (allowTowerDive || !LaneBotMechanics.IsUnsafeTowerPoint(view, self.id, enemyTower, selfPos));
            if (canSafelyPoke && enemyDist <= range &&
                (enemyTower == null || !enemyTower.alive ||
                 Vector2.Distance(enemyPos, new Vector2(enemyTower.x, enemyTower.y)) > enemyTower.attackRange + 0.5f ||
                 allowTowerDive))
            {
                return MakeAttack(self.team, self.id, LaneOrderKind.AttackHero, enemy.id, enemyPos, stance, "MiravelPokeHero");
            }

            if (lastHit.action == BotLastHitAction.WaitForTiming)
            {
                return MakeMove(self.team, self.id, ClampSafe(match, view, self, enemyTower, selfPos, lastHit.holdPos, allowTowerDive), stance, "MiravelWaitCS");
            }

            if (lastHit.action == BotLastHitAction.PushWave && lastHit.target != null && !suppressLastHits)
            {
                return MakeAttack(self.team, self.id, LaneOrderKind.AttackMinion, lastHit.target.id,
                    new Vector2(lastHit.target.x, lastHit.target.y), stance, "MiravelPushCS");
            }

            // Aura positioning around carry/team or lane center
            Vector2 advance = (enemyVisible && enemyDist < 9f && !LaneBotMechanics.IsUnsafeTowerPoint(view, self.id, enemyTower, enemyPos) &&
                               stance != BotFightStance.Disengage)
                ? LaneBotMechanics.ComputeOptimalSpacingPos(match, view, memory, self, enemy, enemyTower, range, isRanged: true, allowTowerDive)
                : advanceTarget;
            advance = ClampSafe(match, view, self, enemyTower, selfPos, advance, allowTowerDive);
            return suppressLastHits
                ? MakeMove(self.team, self.id, advance, stance, "MiravelAuraShadow")
                : MakeAttackMove(self.team, self.id, advance, stance, "MiravelAdvance");
        }

        // -------------------------------------------------------------------------
        // 3. OLD MAN SWORDSMAN MODULE
        // -------------------------------------------------------------------------
        private static BotTacticalOutput ExecuteSwordsman(
            LaneMatch match, TeamPerceptionView view, BotMemory memory, HeroSnap self, HeroSnap enemy,
            BotTowerView enemyTower, BotFightStance stance, BotSkillProfile skill, BotLastHitResult lastHit,
            bool allowTowerDive, Vector2 advanceTarget, bool suppressLastHits)
        {
            var selfPos = new Vector2(self.x, self.y);
            bool enemyVisible = enemy != null;
            Vector2 enemyPos = enemyVisible ? new Vector2(enemy.x, enemy.y) : advanceTarget;
            float enemyDist = enemyVisible ? Vector2.Distance(selfPos, enemyPos) : 99f;

            // Legitimate R Execute threshold calculation matching LaneMatch (20%/24% + STR curve)
            if (self.rankR >= 1 && self.cdR <= 0f && self.swordMarkedTargetId > 0 && enemyVisible &&
                enemy.id == self.swordMarkedTargetId && enemyDist <= match.Tuning.swordsmanRRange - 0.2f)
            {
                float execRatio = match.Tuning.swordsmanRExecuteFormula.Evaluate(self.rankR, self.strength);
                float enemyHpPct = enemy.hp / Mathf.Max(1f, enemy.maxHp);
                if (enemyHpPct <= execRatio + 0.02f)
                {
                    return MakeCast(self.team, self.id, LaneOrderKind.CastR, enemyPos, BotFightStance.AllInCommit, "SwordsmanRExecute", true);
                }
            }

            bool enemyUnderUnsafeTower = !allowTowerDive && LaneBotMechanics.IsUnsafeTowerPoint(view, self.id, enemyTower, enemyPos);

            // Preserve Hit 2 (Vital Draw heal) once in basic range before casting Q!
            if (self.isTwinSecondStrike && enemyVisible && enemyDist <= match.Tuning.swordsmanBasicRange + 0.35f && !enemyUnderUnsafeTower)
            {
                return MakeAttack(self.team, self.id, LaneOrderKind.AttackHero, enemy.id, enemyPos, stance, "SwordsmanHit2");
            }

            // Predictive Q slash
            if (enemyVisible && !enemyUnderUnsafeTower && enemyDist <= match.Tuning.swordsmanQRange - 0.1f &&
                self.rankQ >= 1 && self.cdQ <= 0f && (stance != BotFightStance.Disengage || enemyDist < 2.6f))
            {
                float qWind = match.Tuning.swordsmanQWindupFormula.Evaluate(1, self.agility);
                Vector2 aimQ = LaneBotMechanics.PredictInterceptPoint(match, memory, selfPos, enemy, qWind, 0f, skill, self.id, view.Tick, out float hitP);
                if (hitP >= 0.38f)
                {
                    return MakeCast(self.team, self.id, LaneOrderKind.CastQ, aimQ, stance, "SwordsmanQArc", true);
                }
            }

            // Predictive last-hitting (maintain Twin-Blade Stance momentum without dropping CS!)
            if (lastHit.action == BotLastHitAction.AttackNow && lastHit.target != null)
            {
                var mPos = new Vector2(lastHit.target.x, lastHit.target.y);
                if (Vector2.Distance(selfPos, mPos) <= 3.2f && self.rankQ >= 1 && self.cdQ <= 0f &&
                    CountNearbyEnemyMinions(view, mPos, 2.2f) >= 2 && lastHit.target.hp < 85f)
                {
                    return MakeCast(self.team, self.id, LaneOrderKind.CastQ, mPos, stance, "SwordsmanQCS", true);
                }
                return MakeAttack(self.team, self.id, LaneOrderKind.AttackMinion, lastHit.target.id, mPos, stance, "SwordsmanLastHit");
            }

            // Duel hero
            if (enemyVisible && !enemyUnderUnsafeTower && enemyDist <= 4.9f && stance != BotFightStance.Disengage)
            {
                return MakeAttack(self.team, self.id, LaneOrderKind.AttackHero, enemy.id, enemyPos, stance, "SwordsmanDuel");
            }

            if (lastHit.action == BotLastHitAction.WaitForTiming)
            {
                return MakeMove(self.team, self.id, ClampSafe(match, view, self, enemyTower, selfPos, lastHit.holdPos, allowTowerDive), stance, "SwordsmanWaitCS");
            }

            if (lastHit.action == BotLastHitAction.PushWave && lastHit.target != null && !suppressLastHits)
            {
                return MakeAttack(self.team, self.id, LaneOrderKind.AttackMinion, lastHit.target.id,
                    new Vector2(lastHit.target.x, lastHit.target.y), stance, "SwordsmanPushCS");
            }

            Vector2 advance = (enemyVisible && !enemyUnderUnsafeTower && enemyDist < 9.5f && stance != BotFightStance.Disengage)
                ? LaneBotMechanics.ComputeOptimalSpacingPos(match, view, memory, self, enemy, enemyTower, match.Tuning.swordsmanBasicRange, isRanged: false, allowTowerDive)
                : advanceTarget;
            advance = ClampSafe(match, view, self, enemyTower, selfPos, advance, allowTowerDive);
            return suppressLastHits
                ? MakeMove(self.team, self.id, advance, stance, "SwordsmanMove")
                : MakeAttackMove(self.team, self.id, advance, stance, "SwordsmanAdvance");
        }

        // -------------------------------------------------------------------------
        // 4. CHAIN LASER SHOOTER MODULE
        // -------------------------------------------------------------------------
        private static BotTacticalOutput ExecuteLaserShooter(
            LaneMatch match, TeamPerceptionView view, BotMemory memory, HeroSnap self, HeroSnap enemy,
            BotTowerView enemyTower, BotFightStance stance, BotSkillProfile skill, BotLastHitResult lastHit,
            bool allowTowerDive, Vector2 advanceTarget, bool suppressLastHits)
        {
            var selfPos = new Vector2(self.x, self.y);
            bool enemyVisible = enemy != null;
            Vector2 enemyPos = enemyVisible ? new Vector2(enemy.x, enemy.y) : advanceTarget;
            float enemyDist = enemyVisible ? Vector2.Distance(selfPos, enemyPos) : 99f;
            bool enemyUnderUnsafeTower = !allowTowerDive && LaneBotMechanics.IsUnsafeTowerPoint(view, self.id, enemyTower, enemyPos);

            // R moving beam optimal spacing (stay between 5.0u and 6.8u while sweeping beam over target)
            if (self.phase == LanePhase.Channeling && self.activeSlot == LaneAbilitySlot.R)
            {
                if (enemyVisible)
                {
                    Vector2 aimSpot = LaneBotMechanics.ComputeOptimalSpacingPos(match, view, memory, self, enemy, enemyTower, 6.2f, isRanged: true, allowTowerDive);
                    return MakeMove(self.team, self.id, aimSpot, stance, "LaserRKite");
                }
                return new BotTacticalOutput { cmdKind = BotTacticalCmdKind.None, actionLabel = "LaserRHold" };
            }

            // E decoy step-back against diving close threat
            if (enemyVisible && enemyDist <= 3.7f && self.rankE >= 1 && self.cdE <= 0f && self.mana >= self.costE)
            {
                return MakeCast(self.team, self.id, LaneOrderKind.CastE, enemyPos, stance, "LaserEDecoyPeel", true);
            }

            // R beam commit on good fight or multi-enemy cluster
            if (enemyVisible && !enemyUnderUnsafeTower && enemyDist <= 6.8f && self.rankR >= 1 && self.cdR <= 0f &&
                self.mana >= self.costR && (stance == BotFightStance.AllInCommit || view.VisibleEnemies.Count >= 2 || enemy.hp / Mathf.Max(1f, enemy.maxHp) < 0.65f))
            {
                Vector2 aimR = LaneBotMechanics.PredictInterceptPoint(match, memory, selfPos, enemy, match.Tuning.laserRWindup, 0f, skill, self.id, view.Tick, out _);
                return MakeCast(self.team, self.id, LaneOrderKind.CastR, aimR, stance, "LaserRBeam", true);
            }

            // Stack-aware W shock
            if (self.rankW >= 1 && self.cdW <= 0f && self.mana >= self.costW)
            {
                float shockRange = match.Tuning.laserWCastRange - 0.3f;
                int minDesiredStacks = skill.tier == BotDifficulty.Expert ? 2 : 1;
                bool heroStacked = enemyVisible && enemy.laserStacks >= minDesiredStacks && enemyDist <= shockRange;
                if ((heroStacked && (enemy.hp / Mathf.Max(1f, enemy.maxHp) < 0.85f || stance != BotFightStance.Disengage)) ||
                    (!suppressLastHits && CountStackedEnemyMinions(view, selfPos, shockRange) >= 3))
                {
                    return MakeCast(self.team, self.id, LaneOrderKind.CastW, enemyVisible ? enemyPos : selfPos, stance, "LaserWShock", false);
                }
            }

            // Q beam with E Mana reserve
            float eReserve = (self.rankE >= 1 && self.cdE <= 0f) ? self.costE : 0f;
            if (self.rankQ >= 1 && self.cdQ <= 0f && self.mana >= self.costQ + eReserve)
            {
                if (enemyVisible && !enemyUnderUnsafeTower && enemyDist <= match.Tuning.laserQMaxRange - 0.4f)
                {
                    float qWind = match.Tuning.laserQDuration / Mathf.Max(1f, match.Tuning.laserQSpeedFormula.Evaluate(1, self.intelligence)) * 0.45f;
                    Vector2 aimQ = LaneBotMechanics.PredictInterceptPoint(match, memory, selfPos, enemy, qWind, 14f, skill, self.id, view.Tick, out float hitP);
                    if (hitP >= 0.36f)
                    {
                        return MakeCast(self.team, self.id, LaneOrderKind.CastQ, aimQ, stance, "LaserQLine", true);
                    }
                }
                if (!suppressLastHits)
                {
                    Vector2 multiQ = LaneBotMechanics.FindBestAoePoint(selfPos, match.Tuning.laserQMaxRange - 0.5f, 1.3f,
                        view.VisibleEnemies, view.VisibleEnemyMinions, true, out int hits);
                    if (hits >= 3)
                    {
                        return MakeCast(self.team, self.id, LaneOrderKind.CastQ, multiQ, stance, "LaserQClear", true);
                    }
                }
            }

            // Kite back if close and Recovering
            float basicRange = match.Tuning.laserBasicRange;
            if (enemyVisible && enemyDist < basicRange * 0.65f && !enemyUnderUnsafeTower && self.phase == LanePhase.Recover)
            {
                return MakeMove(self.team, self.id,
                    LaneBotMechanics.ComputeOptimalSpacingPos(match, view, memory, self, enemy, enemyTower, basicRange, isRanged: true, allowTowerDive),
                    stance, "LaserKite");
            }

            // Predictive CS
            if (lastHit.action == BotLastHitAction.AttackNow && lastHit.target != null)
            {
                return MakeAttack(self.team, self.id, LaneOrderKind.AttackMinion, lastHit.target.id,
                    new Vector2(lastHit.target.x, lastHit.target.y), stance, "LaserLastHit");
            }

            // Chain geometry exploit: bounce Chain Laser off a bridge minion onto an out-of-range enemy hero!
            if (enemyVisible && enemyDist > basicRange && enemyDist <= basicRange + 5.2f)
            {
                float hopRange = match.Tuning.laserChainRadiusFormula.Evaluate(1, self.intelligence);
                MinionSnap bridgeMinion = FindBridgeMinionForChain(view, selfPos, enemyPos, basicRange, hopRange);
                if (bridgeMinion != null)
                {
                    return MakeAttack(self.team, self.id, LaneOrderKind.AttackMinion, bridgeMinion.id,
                        new Vector2(bridgeMinion.x, bridgeMinion.y), stance, "LaserChainBounce");
                }
            }

            // Direct basic poke
            bool canPoke = enemyVisible && (allowTowerDive || !LaneBotMechanics.IsUnsafeTowerPoint(view, self.id, enemyTower, selfPos));
            if (canPoke && enemyDist <= basicRange &&
                (enemyTower == null || !enemyTower.alive ||
                 Vector2.Distance(enemyPos, new Vector2(enemyTower.x, enemyTower.y)) > enemyTower.attackRange + 0.5f ||
                 allowTowerDive))
            {
                return MakeAttack(self.team, self.id, LaneOrderKind.AttackHero, enemy.id, enemyPos, stance, "LaserBasicPoke");
            }

            if (lastHit.action == BotLastHitAction.WaitForTiming)
            {
                return MakeMove(self.team, self.id, ClampSafe(match, view, self, enemyTower, selfPos, lastHit.holdPos, allowTowerDive), stance, "LaserWaitCS");
            }

            if (lastHit.action == BotLastHitAction.PushWave && lastHit.target != null && !suppressLastHits)
            {
                return MakeAttack(self.team, self.id, LaneOrderKind.AttackMinion, lastHit.target.id,
                    new Vector2(lastHit.target.x, lastHit.target.y), stance, "LaserPushCS");
            }

            Vector2 advance = (enemyVisible && enemyDist < 9.5f && !enemyUnderUnsafeTower && stance != BotFightStance.Disengage)
                ? LaneBotMechanics.ComputeOptimalSpacingPos(match, view, memory, self, enemy, enemyTower, basicRange, isRanged: true, allowTowerDive)
                : advanceTarget;
            advance = ClampSafe(match, view, self, enemyTower, selfPos, advance, allowTowerDive);
            return suppressLastHits
                ? MakeMove(self.team, self.id, advance, stance, "LaserMove")
                : MakeAttackMove(self.team, self.id, advance, stance, "LaserAdvance");
        }

        // -------------------------------------------------------------------------
        // 5. ALL-PASSIVE HERO MODULE (zero active Q/W/E/R casts)
        // -------------------------------------------------------------------------
        private static BotTacticalOutput ExecuteAllPassive(
            LaneMatch match, TeamPerceptionView view, BotMemory memory, HeroSnap self, HeroSnap enemy,
            BotTowerView enemyTower, BotFightStance stance, BotSkillProfile skill, BotLastHitResult lastHit,
            bool allowTowerDive, Vector2 advanceTarget, bool suppressLastHits)
        {
            var selfPos = new Vector2(self.x, self.y);
            bool enemyVisible = enemy != null;
            Vector2 enemyPos = enemyVisible ? new Vector2(enemy.x, enemy.y) : advanceTarget;
            float enemyDist = enemyVisible ? Vector2.Distance(selfPos, enemyPos) : 99f;
            float hpPct = self.maxHp > 0f ? self.hp / self.maxHp : 1f;
            bool enemyUnderUnsafeTower = !allowTowerDive && LaneBotMechanics.IsUnsafeTowerPoint(view, self.id, enemyTower, enemyPos);

            // Predictive CS first so momentum doesn't starve farm
            if (lastHit.action == BotLastHitAction.AttackNow && lastHit.target != null)
            {
                return MakeAttack(self.team, self.id, LaneOrderKind.AttackMinion, lastHit.target.id,
                    new Vector2(lastHit.target.x, lastHit.target.y), stance, "AllPassiveLastHit");
            }

            // Prepare E stationary stacks safely in lane only once E is skilled and an enemy is nearby
            if (self.rankE >= 1 && enemyVisible && self.passiveEStacks < 3 && self.passiveEBuffTimer <= 0.1f && hpPct > 0.55f &&
                self.phase == LanePhase.Idle && enemyDist > 6.5f && enemyDist <= 14.0f && lastHit.action != BotLastHitAction.AttackNow &&
                !LaneBotMechanics.IsUnsafeTowerPoint(view, self.id, enemyTower, selfPos))
            {
                return new BotTacticalOutput
                {
                    cmdKind = BotTacticalCmdKind.None,
                    stance = stance,
                    actionLabel = "AllPassiveStackE",
                };
            }

            // Aggressive takedown / Awakening extension: pursue when favorable or awakened with Q+W+R
            bool pushAwakening = self.passiveAwakened || (self.passiveQBuffTimer > 0f && self.passiveEBuffTimer > 0f);
            float engageDist = pushAwakening ? 7.2f : 5.2f;
            if (enemyVisible && !enemyUnderUnsafeTower && enemyDist <= engageDist &&
                (stance != BotFightStance.Disengage || (self.passiveAwakened && hpPct > 0.35f)))
            {
                return MakeAttack(self.team, self.id, LaneOrderKind.AttackHero, enemy.id, enemyPos, stance,
                    self.passiveAwakened ? "AllPassiveAwakenFight" : "AllPassivePunch");
            }

            if (lastHit.action == BotLastHitAction.WaitForTiming)
            {
                // Standing still in place while waiting builds E stacks automatically!
                return new BotTacticalOutput
                {
                    cmdKind = BotTacticalCmdKind.None,
                    stance = stance,
                    actionLabel = "AllPassiveWaitAndStackE",
                };
            }

            if (lastHit.action == BotLastHitAction.PushWave && lastHit.target != null && !suppressLastHits)
            {
                return MakeAttack(self.team, self.id, LaneOrderKind.AttackMinion, lastHit.target.id,
                    new Vector2(lastHit.target.x, lastHit.target.y), stance, "AllPassivePushCS");
            }

            Vector2 advance = (enemyVisible && !enemyUnderUnsafeTower && enemyDist < 9.5f && stance != BotFightStance.Disengage)
                ? LaneBotMechanics.ComputeOptimalSpacingPos(match, view, memory, self, enemy, enemyTower, match.Tuning.allPassiveBasicRange, isRanged: false, allowTowerDive)
                : advanceTarget;
            advance = ClampSafe(match, view, self, enemyTower, selfPos, advance, allowTowerDive);
            return suppressLastHits
                ? MakeMove(self.team, self.id, advance, stance, "AllPassiveMove")
                : MakeAttackMove(self.team, self.id, advance, stance, "AllPassiveAdvance");
        }

        // -------------------------------------------------------------------------
        // 6. BOMB PLANTER MODULE
        // -------------------------------------------------------------------------
        private static BotTacticalOutput ExecuteBombPlanter(
            LaneMatch match, TeamPerceptionView view, BotMemory memory, HeroSnap self, HeroSnap enemy,
            BotTowerView enemyTower, BotFightStance stance, BotSkillProfile skill, BotLastHitResult lastHit,
            bool allowTowerDive, Vector2 advanceTarget, bool suppressLastHits)
        {
            if (self.phase == LanePhase.BarricadeRun)
            {
                return new BotTacticalOutput { cmdKind = BotTacticalCmdKind.None, stance = stance, actionLabel = "BombRRunning" };
            }

            var selfPos = new Vector2(self.x, self.y);
            bool enemyVisible = enemy != null;
            Vector2 enemyPos = enemyVisible ? new Vector2(enemy.x, enemy.y) : advanceTarget;
            float enemyDist = enemyVisible ? Vector2.Distance(selfPos, enemyPos) : 99f;
            float hpPct = self.maxHp > 0f ? self.hp / self.maxHp : 1f;

            // If channeling E: cancel if immediate close melee danger OR HP drops critically (survive to detonate bombs!)
            if (self.phase == LanePhase.Channeling && self.activeSlot == LaneAbilitySlot.E)
            {
                if ((enemyVisible && enemyDist <= 2.6f) || hpPct < 0.35f)
                {
                    return MakeMove(self.team, self.id, view.OwnFountainPos, BotFightStance.Disengage, "BombCancelESafe");
                }
                return new BotTacticalOutput { cmdKind = BotTacticalCmdKind.None, stance = stance, actionLabel = "BombEChannel" };
            }

            // Inside W wall-hop corridor: dynamically recast to retreat when threatened, or let fixed 4s expire when safe/winning!
            if (self.bombWActive && ((enemyVisible && enemyDist < 2.2f && hpPct < 0.55f) || (self.bombWTimeLeft <= 0.45f && hpPct < 0.45f && enemyVisible)))
            {
                return MakeCast(self.team, self.id, LaneOrderKind.CastW, view.OwnFountainPos, stance, "BombWReturn", false);
            }

            bool enemyUnderUnsafeTower = !allowTowerDive && LaneBotMechanics.IsUnsafeTowerPoint(view, self.id, enemyTower, enemyPos);

            // Survive rule: when planted bombs already deal lethal damage or threat is active, disengage once bombs are planted (or critical HP)
            if (enemyVisible && ((stance == BotFightStance.Disengage && (self.activeOwnedBombCount >= 1 || hpPct < 0.42f)) || (self.activeOwnedBombCount >= 3 && hpPct < 0.58f)))
            {
                if (enemyDist <= match.Tuning.bombQCastRange + 0.3f && self.rankQ >= 1 && self.cdQ <= 0f && self.mana >= self.costQ)
                {
                    return MakeCast(self.team, self.id, LaneOrderKind.CastQ, enemyPos, BotFightStance.Disengage, "BombQPeel", false);
                }

                // Legal FREE W wall hop to escape danger if wall jump is available & not on per-wall CD
                if (!self.bombWActive && self.rankW >= 1 && self.cdW <= 0f && self.bombWCanJump && self.bombWLastWallCd <= 0.05f && hpPct < 0.65f)
                {
                    return MakeCast(self.team, self.id, LaneOrderKind.CastW, view.OwnFountainPos, BotFightStance.Disengage, "BombWEscapeHop", false);
                }

                // Walkable R Barricade Run escape along clear home corridor (blocks pursuers without hitting walls!)
                if (self.rankR >= 1 && self.cdR <= 0f && self.mana >= self.costR && hpPct < 0.60f && enemyDist <= 5.5f)
                {
                    Vector2 retreatFallback = view.Team == LaneTeam.Blue ? Vector2.left : Vector2.right;
                    Vector2 homeDir = (view.OwnFountainPos - selfPos).sqrMagnitude > 0.01f
                        ? (view.OwnFountainPos - selfPos).normalized : retreatFallback;
                    if (self.speed >= self.moveSpeed * 0.45f && IsCorridorClearForRun(match.Map, selfPos, homeDir, 6.5f))
                    {
                        return MakeCast(self.team, self.id, LaneOrderKind.CastR, selfPos + homeDir * 6.5f, BotFightStance.Disengage, "BombREscapeRun", false);
                    }
                }

                Vector2 retreatStep = selfPos + (view.OwnFountainPos - selfPos).normalized * 4.5f;
                return MakeMove(self.team, self.id, match.Map.ClampInsideLane(retreatStep), BotFightStance.Disengage, "BombSurviveBombs");
            }

            // Aggressive Q self-push + knockback
            if (enemyVisible && !enemyUnderUnsafeTower && enemyDist <= match.Tuning.bombQCastRange + 0.35f &&
                self.rankQ >= 1 && self.cdQ <= 0f && self.mana >= self.costQ)
            {
                return MakeCast(self.team, self.id, LaneOrderKind.CastQ, enemyPos, stance, "BombQEngage", false);
            }

            // Channel E only when own bombs actually threaten the enemy at safe distance
            int bombsInERange = CountCarriedBombsInRange(view, self.id, selfPos, Mathf.Max(4.5f, self.bombERadius));
            if (enemyVisible && self.rankE >= 1 && self.cdE <= 0f && self.mana >= self.costE &&
                bombsInERange >= 1 && enemyDist > 3.4f && enemyDist <= self.bombERadius - 0.6f && hpPct > 0.48f)
            {
                return MakeCast(self.team, self.id, LaneOrderKind.CastE, enemyPos, stance, "BombEAmpChannel", false);
            }

            // Plant / trigger Farming Explosion chain on last-hits!
            if (lastHit.action == BotLastHitAction.AttackNow && lastHit.target != null)
            {
                return MakeAttack(self.team, self.id, LaneOrderKind.AttackMinion, lastHit.target.id,
                    new Vector2(lastHit.target.x, lastHit.target.y), stance, "BombChainFarm");
            }

            // Plant delayed bombs via basic attack on heroes when safe, or Q mutual knockback if already planted
            if (enemyVisible && !enemyUnderUnsafeTower && enemyDist <= 5.2f && hpPct > 0.36f)
            {
                if (self.activeOwnedBombCount >= 1 && enemyDist <= match.Tuning.bombQCastRange + 0.35f &&
                    self.rankQ >= 1 && self.cdQ <= 0f && self.mana >= self.costQ)
                {
                    return MakeCast(self.team, self.id, LaneOrderKind.CastQ, enemyPos, stance, "BombQAfterPlant", false);
                }
                return MakeAttack(self.team, self.id, LaneOrderKind.AttackHero, enemy.id, enemyPos, stance, "BombPlantBasic");
            }

            if (lastHit.action == BotLastHitAction.WaitForTiming)
            {
                return MakeMove(self.team, self.id, ClampSafe(match, view, self, enemyTower, selfPos, lastHit.holdPos, allowTowerDive), stance, "BombWaitCS");
            }

            if (lastHit.action == BotLastHitAction.PushWave && lastHit.target != null && !suppressLastHits)
            {
                return MakeAttack(self.team, self.id, LaneOrderKind.AttackMinion, lastHit.target.id,
                    new Vector2(lastHit.target.x, lastHit.target.y), stance, "BombPushCS");
            }

            Vector2 advance = (enemyVisible && !enemyUnderUnsafeTower && enemyDist < 8.5f)
                ? LaneBotMechanics.ComputeOptimalSpacingPos(match, view, memory, self, enemy, enemyTower, match.Tuning.bombPlanterBasicRange, isRanged: false, allowTowerDive)
                : advanceTarget;
            advance = ClampSafe(match, view, self, enemyTower, selfPos, advance, allowTowerDive);
            return suppressLastHits
                ? MakeMove(self.team, self.id, advance, stance, "BombMove")
                : MakeAttackMove(self.team, self.id, advance, stance, "BombAdvance");
        }

        private static int CountCarriedBombsInRange(TeamPerceptionView view, int planterId, Vector2 selfPos, float radius)
        {
            int c = 0;
            float rSq = radius * radius;
            for (int i = 0; i < view.AlliedBombs.Count; i++)
            {
                BombSnap b = view.AlliedBombs[i];
                if (b.planterHeroId == planterId && !b.dropped &&
                    (new Vector2(b.x, b.y) - selfPos).sqrMagnitude <= rSq)
                {
                    c++;
                }
            }
            return c;
        }

        private static bool IsCorridorClearForRun(LaneMap map, Vector2 start, Vector2 dir, float dist)
        {
            if (map == null || dir.sqrMagnitude < 0.01f) return false;
            Vector2 n = dir.normalized;
            for (int s = 1; s <= 6; s++)
            {
                Vector2 p = start + n * (dist * (s / 6f));
                if (!map.IsWalkable(p)) return false;
            }
            return true;
        }

        private static MinionSnap FindBridgeMinionForChain(TeamPerceptionView view, Vector2 selfPos, Vector2 enemyPos, float basicRange, float hopRange)
        {
            MinionSnap best = null;
            float bestDistToEnemy = hopRange;
            for (int i = 0; i < view.VisibleEnemyMinions.Count; i++)
            {
                MinionSnap m = view.VisibleEnemyMinions[i];
                var mPos = new Vector2(m.x, m.y);
                if (Vector2.Distance(selfPos, mPos) > basicRange) continue;
                float dEnemy = Vector2.Distance(mPos, enemyPos);
                if (dEnemy <= bestDistToEnemy)
                {
                    bestDistToEnemy = dEnemy;
                    best = m;
                }
            }
            return best;
        }

        private static int CountNearbyEnemyMinions(TeamPerceptionView view, Vector2 center, float radius)
        {
            int count = 0;
            float rSq = radius * radius;
            for (int i = 0; i < view.VisibleEnemyMinions.Count; i++)
            {
                MinionSnap m = view.VisibleEnemyMinions[i];
                if ((new Vector2(m.x, m.y) - center).sqrMagnitude <= rSq) count++;
            }
            return count;
        }

        private static int CountStackedEnemyMinions(TeamPerceptionView view, Vector2 center, float radius)
        {
            int count = 0;
            float rSq = radius * radius;
            for (int i = 0; i < view.VisibleEnemyMinions.Count; i++)
            {
                MinionSnap m = view.VisibleEnemyMinions[i];
                if (m.laserStacks > 0 && (new Vector2(m.x, m.y) - center).sqrMagnitude <= rSq) count++;
            }
            return count;
        }

        private static Vector2 ClampSafe(
            LaneMatch match, TeamPerceptionView view, HeroSnap self, BotTowerView enemyTower,
            Vector2 selfPos, Vector2 desired, bool allowTowerDive)
        {
            if (allowTowerDive || enemyTower == null || !enemyTower.alive || enemyTower.attackRange <= 0.1f) return desired;
            bool unsafePt = LaneBotMechanics.IsUnsafeTowerPoint(view, self.id, enemyTower, desired);
            var tPos = new Vector2(enemyTower.x, enemyTower.y);
            bool segCrosses = false;
            if (!unsafePt && !LaneBotMechanics.HasHealthyAlliedMinionUnderTower(view, tPos, enemyTower.attackRange))
            {
                Vector2 seg = desired - selfPos;
                float segLenSq = seg.sqrMagnitude;
                if (segLenSq > 0.01f)
                {
                    float u = Mathf.Clamp(Vector2.Dot(tPos - selfPos, seg) / segLenSq, 0.05f, 1f);
                    if (Vector2.Distance(selfPos + seg * u, tPos) <= enemyTower.attackRange + 0.9f) segCrosses = true;
                }
            }
            if (!unsafePt && !segCrosses) return desired;
            Vector2 retreatFallback = view.Team == LaneTeam.Blue ? Vector2.left : Vector2.right;
            Vector2 dirHome = (view.OwnFountainPos - tPos).sqrMagnitude > 0.01f ? (view.OwnFountainPos - tPos).normalized : retreatFallback;
            return match.Map.ClampInsideLane(tPos + dirHome * (enemyTower.attackRange + 1.4f));
        }

        private static BotTacticalOutput MakeCast(LaneTeam team, int actorId, LaneOrderKind kind, Vector2 pt, BotFightStance stance, string label, bool skillshot)
        {
            return new BotTacticalOutput
            {
                cmdKind = BotTacticalCmdKind.NonMoveOrder,
                order = new LaneOrder { team = team, actorHeroId = actorId, kind = kind, point = pt },
                stance = stance,
                actionLabel = label,
                isSkillshot = skillshot,
            };
        }

        private static BotTacticalOutput MakeAttack(LaneTeam team, int actorId, LaneOrderKind kind, int targetId, Vector2 pt, BotFightStance stance, string label)
        {
            return new BotTacticalOutput
            {
                cmdKind = BotTacticalCmdKind.AttackOrder,
                order = new LaneOrder { team = team, actorHeroId = actorId, kind = kind, targetId = targetId, point = pt },
                stance = stance,
                actionLabel = label,
            };
        }

        private static BotTacticalOutput MakeMove(LaneTeam team, int actorId, Vector2 dest, BotFightStance stance, string label)
        {
            return new BotTacticalOutput
            {
                cmdKind = BotTacticalCmdKind.Move,
                moveDest = dest,
                stance = stance,
                actionLabel = label,
            };
        }

        private static BotTacticalOutput MakeAttackMove(LaneTeam team, int actorId, Vector2 dest, BotFightStance stance, string label)
        {
            return new BotTacticalOutput
            {
                cmdKind = BotTacticalCmdKind.AttackMove,
                moveDest = dest,
                stance = stance,
                actionLabel = label,
            };
        }
    }
}
