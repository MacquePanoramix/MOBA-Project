using System.Collections.Generic;
using UnityEngine;

namespace Moba.LaneSlice
{
    public sealed partial class LaneMatch
    {
        private sealed class WardState
        {
            public int id;
            public int ownerHeroId;
            public LaneTeam team;
            public bool isSentry;
            public Vector2 pos;
            public float timeLeft;
            public float maxDuration;
            public int hp;
            public int maxHp;
        }

        private readonly List<WardState> wards = new List<WardState>();

        public bool TryPlaceWard(LaneTeam team, Vector2 targetPoint, bool isSentry, out string reason) =>
            TryPlaceWard(GetHero(team), targetPoint, isSentry, out reason);

        private bool TryPlaceWard(HeroState h, Vector2 targetPoint, bool isSentry, out string reason)
        {
            if (gameOver || h == null || h.phase == LanePhase.Dead)
            {
                reason = "Hero cannot place wards while dead.";
                return false;
            }
            if (h.wardCharges < 1)
            {
                reason = "No ward charges available.";
                return false;
            }

            Vector2 offset = targetPoint - h.motor.Position;
            if (offset.magnitude > tuning.wardPlacementRange)
            {
                targetPoint = h.motor.Position + offset.normalized * tuning.wardPlacementRange;
            }
            Vector2 safePos = map.NearestWalkable(targetPoint, BlueMainAlive(), RedMainAlive());

            // Enforce active ward cap (e.g. 2 combined per hero): placing a 3rd replaces that hero's oldest ward
            int activeOwned = 0;
            WardState oldest = null;
            for (int i = 0; i < wards.Count; i++)
            {
                if (wards[i].ownerHeroId != h.id) continue;
                activeOwned++;
                if (oldest == null) oldest = wards[i];
            }
            if (activeOwned >= tuning.wardMaxActivePerHero && oldest != null)
            {
                wards.Remove(oldest);
            }

            float dur = isSentry ? tuning.sentryWardDuration : tuning.observerWardDuration;
            h.wardCharges -= 1;
            var w = new WardState
            {
                id = AllocId(),
                ownerHeroId = h.id,
                team = h.team,
                isSentry = isSentry,
                pos = safePos,
                timeLeft = dur,
                maxDuration = dur,
                hp = Mathf.Max(1, tuning.wardHitsToKill),
                maxHp = Mathf.Max(1, tuning.wardHitsToKill),
            };
            wards.Add(w);
            h.telemetry.wardsPlaced++;
            PushEvent(LaneEventKind.WardPlaced, h.team, safePos, Vector2.up, 1.0f, 0f, isSentry ? "Sentry Ward" : "Observer Ward");
            reason = isSentry ? "Placed Sentry Ward." : "Placed Observer Ward.";
            return true;
        }

        private void TickWardsAndVision(float dt)
        {
            for (int i = wards.Count - 1; i >= 0; i--)
            {
                wards[i].timeLeft -= dt;
                if (wards[i].timeLeft <= 0f || wards[i].hp <= 0)
                {
                    wards.RemoveAt(i);
                }
            }
        }

        private int CountActiveWards(int heroId)
        {
            int count = 0;
            for (int i = 0; i < wards.Count; i++)
            {
                if (wards[i].ownerHeroId == heroId) count++;
            }
            return count;
        }

        private WardState FindWardById(int wardId)
        {
            for (int i = 0; i < wards.Count; i++)
            {
                if (wards[i].id == wardId) return wards[i];
            }
            return null;
        }

        private void DamageWard(WardState w, HeroState attacker)
        {
            if (w == null || w.hp <= 0) return;
            w.hp -= 1;
            if (w.hp <= 0)
            {
                wards.Remove(w);
                if (attacker != null && attacker.team != w.team)
                {
                    attacker.telemetry.wardsDestroyed++;
                }
                PushEvent(LaneEventKind.WardDestroyed, attacker != null ? attacker.team : LaneTeam.Blue, w.pos, Vector2.up, 1.0f, 0f, "Ward Destroyed");
            }
        }

        public bool IsPointVisibleToTeam(
            LaneTeam viewerTeam,
            Vector2 targetPos,
            bool targetInBush = false,
            int targetBushId = 0,
            bool targetRevealed = false)
        {
            if (!tuning.isStandardMode || map.NavGrid == null) return true;

            float targetElev = map.SampleElevation(targetPos);

            // 1. Living allied heroes
            for (int i = 0; i < heroes.Count; i++)
            {
                HeroState h = heroes[i];
                if (h.team != viewerTeam || h.phase == LanePhase.Dead) continue;
                if (CanViewerSeeTarget(h.motor.Position, tuning.heroVisionRadius, targetPos, targetElev, targetInBush, targetBushId, targetRevealed))
                {
                    return true;
                }
            }

            // 2. Living allied minions
            for (int i = 0; i < minions.Count; i++)
            {
                MinionState m = minions[i];
                if (m.team != viewerTeam || m.hp <= 0f) continue;
                if (CanViewerSeeTarget(m.motor.Position, tuning.minionVisionRadius, targetPos, targetElev, targetInBush, targetBushId, targetRevealed))
                {
                    return true;
                }
            }

            // 3. Living allied structures
            for (int i = 0; i < towers.Count; i++)
            {
                TowerState tw = towers[i];
                if (tw.team != viewerTeam || !tw.alive) continue;
                if (CanViewerSeeTarget(tw.pos, tuning.structureVisionRadius, targetPos, targetElev, targetInBush, targetBushId, targetRevealed))
                {
                    return true;
                }
            }

            // 4. Allied Observer wards (Sentry wards intentionally grant 0 independent area vision!)
            for (int i = 0; i < wards.Count; i++)
            {
                WardState w = wards[i];
                if (w.team != viewerTeam || w.isSentry || w.hp <= 0) continue;
                if (CanViewerSeeTarget(w.pos, tuning.observerWardVisionRadius, targetPos, targetElev, targetInBush, targetBushId, targetRevealed))
                {
                    return true;
                }
            }

            // 5. Allied River Vision Shrines (from defeating River Wanderer)
            for (int i = 0; i < riverShrines.Count; i++)
            {
                RiverShrineState s = riverShrines[i];
                if (s.team != viewerTeam) continue;
                if (CanViewerSeeTarget(s.pos, s.radius, targetPos, targetElev, targetInBush, targetBushId, targetRevealed))
                {
                    return true;
                }
            }

            return false;
        }

        private bool CanViewerSeeTarget(
            Vector2 viewerPos,
            float baseRadius,
            Vector2 targetPos,
            float targetElev,
            bool targetInBush,
            int targetBushId,
            bool targetRevealed)
        {
            float dx = targetPos.x - viewerPos.x;
            float dy = targetPos.y - viewerPos.y;
            float maxR = baseRadius * (1f + Mathf.Max(0f, tuning.elevationVisionBonus));
            float distSq = dx * dx + dy * dy;
            if (distSq > maxR * maxR) return false;

            float viewerElev = map.SampleElevation(viewerPos);
            float radius = viewerElev - targetElev >= 0.25f
                ? baseRadius * (1f + tuning.elevationVisionBonus)
                : baseRadius;

            if (distSq > radius * radius) return false;
            if (!map.NavGrid.HasVisionLineOfSight(viewerPos, targetPos)) return false;

            if (targetInBush && !targetRevealed)
            {
                if (!map.IsInsideBush(viewerPos, out int viewerBushId) || viewerBushId != targetBushId)
                {
                    return false;
                }
            }
            return true;
        }

        public bool IsPointUnderTrueSight(LaneTeam viewerTeam, Vector2 targetPos)
        {
            if (!tuning.isStandardMode) return true;
            bool inBush = map.IsInsideBush(targetPos, out int bushId);

            // Stationary Sentry requires EXISTING allied ordinary vision at that point!
            if (!IsPointVisibleToTeam(viewerTeam, targetPos, inBush, bushId, targetRevealed: false))
            {
                return false;
            }

            float detSq = tuning.sentryWardDetectRadius * tuning.sentryWardDetectRadius;
            for (int i = 0; i < wards.Count; i++)
            {
                WardState w = wards[i];
                if (w.team != viewerTeam || !w.isSentry || w.hp <= 0) continue;
                if ((targetPos - w.pos).sqrMagnitude <= detSq &&
                    (map.NavGrid == null || map.NavGrid.HasVisionLineOfSight(w.pos, targetPos)))
                {
                    return true;
                }
            }
            return false;
        }

        private bool IsHeroVisibleToTeam(HeroState target, LaneTeam viewerTeam)
        {
            if (target == null) return false;
            if (target.team == viewerTeam || !tuning.isStandardMode) return true;
            if (target.phase == LanePhase.Dead) return false;
            if (target.invisible && !IsPointUnderTrueSight(viewerTeam, target.motor.Position)) return false;

            // Approved mechanic: Bomb Planter E (Provocation) reveals his position to nearby enemies through ordinary FoW
            if (target.heroId == LaneHeroId.BombPlanter && target.phase == LanePhase.Channeling && target.activeSlot == LaneAbilitySlot.E)
            {
                float provokeRad = tuning.bombERadiusFormula.Evaluate(Mathf.Max(1, target.rankE), target.intelligence) + 2.5f;
                float rSq = provokeRad * provokeRad;
                for (int i = 0; i < heroes.Count; i++)
                {
                    HeroState viewer = heroes[i];
                    if (viewer.team == viewerTeam && viewer.phase != LanePhase.Dead &&
                        (viewer.motor.Position - target.motor.Position).sqrMagnitude <= rSq)
                    {
                        return true;
                    }
                }
            }

            bool inBush = map.IsInsideBush(target.motor.Position, out int bushId);
            bool revealed = target.bushRevealTimer > 0f;
            return IsPointVisibleToTeam(viewerTeam, target.motor.Position, inBush, bushId, revealed);
        }

        private bool IsWardVisibleToTeam(WardState w, LaneTeam viewerTeam)
        {
            if (w == null) return false;
            if (w.team == viewerTeam || !tuning.isStandardMode) return true;
            return IsPointUnderTrueSight(viewerTeam, w.pos);
        }
    }
}
