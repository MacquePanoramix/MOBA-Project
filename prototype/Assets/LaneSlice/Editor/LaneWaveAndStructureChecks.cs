using System;
using System.Collections.Generic;
using UnityEngine;

namespace Moba.LaneSlice
{
    public static class LaneWaveAndStructureChecks
    {
        private const float Dt = 1f / 30f;

        public static void Run()
        {
            Check45sWavesAndCatapultCadence();
            CheckWaypointMarchingAcrossAllLanes();
            CheckSyncedMinionAndCatapultProjectiles();
            CheckPhysicalBodyBlocking();
            CheckHeroAttackMinionAggro();
            CheckEscalatingTowerShotsAndReset();
            CheckFullStructureChainAndCoreVictory();
            Debug.Log("[LaneWaveAndStructureChecks] All 7 Stage E Waves, Animated Minions, Body-Blocking & Structure Progression checks passed.");
        }

        private static void Check45sWavesAndCatapultCadence()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            var match = new LaneMatch(LaneHeroId.Ogre, LaneHeroId.Miravel, t);

            // Advance 60.5s (-60s -> +0.5s): Wave 1 across 3 lanes = 3*(3M+2R) = 15 Blue + 15 Red
            AdvanceSeconds(match, 60.5f);
            LaneSnapshot s1 = match.Snapshot();
            Assert(s1.waveNumber == 1, $"Expected Wave 1 at 0:00, got {s1.waveNumber}");
            Assert(CountMinions(s1, LaneTeam.Blue, null) == 15 && CountMinions(s1, LaneTeam.Red, null) == 15,
                $"Expected 15 Blue + 15 Red on Wave 1 across 3 lanes, got B={CountMinions(s1, LaneTeam.Blue, null)}, R={CountMinions(s1, LaneTeam.Red, null)}");
            Assert(CountMinions(s1, LaneTeam.Blue, MinionKind.Catapult) == 0, "No catapult on Wave 1");

            // Wave 4 (at 3 * 45 = 135s -> total +135.5s): +1 Catapult per lane -> 3 Blue + 3 Red catapults
            AdvanceSeconds(match, 135.0f);
            LaneSnapshot s4 = match.Snapshot();
            Assert(s4.waveNumber == 4, $"Expected Wave 4 after 135s (3x45s intervals), got {s4.waveNumber}");
            int blueCatas = CountMinions(s4, LaneTeam.Blue, MinionKind.Catapult);
            int redCatas = CountMinions(s4, LaneTeam.Red, MinionKind.Catapult);
            Assert(blueCatas == 3 && redCatas == 3, $"Expected 3 Blue & 3 Red catapults on Wave 4, got {blueCatas}/{redCatas}");
        }

        private static void CheckWaypointMarchingAcrossAllLanes()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            var match = new LaneMatch(LaneHeroId.Ogre, LaneHeroId.Miravel, t);
            AdvanceSeconds(match, 60.5f); // Wave 1 spawned
            LaneSnapshot start = match.Snapshot();

            var startPosByLane = new Dictionary<string, Vector2>();
            for (int i = 0; i < start.minions.Count; i++)
            {
                MinionSnap m = start.minions[i];
                if (m.team == LaneTeam.Blue && !startPosByLane.ContainsKey(m.laneId))
                {
                    startPosByLane[m.laneId] = new Vector2(m.x, m.y);
                }
            }
            Assert(startPosByLane.ContainsKey("Top") && startPosByLane.ContainsKey("Mid") && startPosByLane.ContainsKey("Bot"),
                "Blue waves must spawn in Top, Mid, and Bot lanes");

            AdvanceSeconds(match, 18.0f);
            LaneSnapshot moved = match.Snapshot();
            int movedLanes = 0;
            foreach (var kv in startPosByLane)
            {
                for (int i = 0; i < moved.minions.Count; i++)
                {
                    MinionSnap m = moved.minions[i];
                    if (m.team == LaneTeam.Blue && m.laneId == kv.Key)
                    {
                        float dist = Vector2.Distance(kv.Value, new Vector2(m.x, m.y));
                        if (dist > 8.0f)
                        {
                            movedLanes++;
                            break;
                        }
                    }
                }
            }
            Assert(movedLanes == 3, $"All 3 lane waves must march >8u in 18s, movedLanes={movedLanes}");
        }

        private static void CheckSyncedMinionAndCatapultProjectiles()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            var match = new LaneMatch(LaneHeroId.Ogre, LaneHeroId.Miravel, t);
            AdvanceSeconds(match, 32f); // Still pre-wave (< 0:00), zero interference

            // Spawn active Blue ranged minion facing Red target dummy minion 3.6u away
            Vector2 bluePos = new Vector2(-12f, 0f);
            Vector2 redPos = new Vector2(-8.2f, 0f);
            int shooterId = match.SpawnCustomMinion(LaneTeam.Blue, bluePos, ranged: true, customMaxHp: 400f);
            int dummyId = match.SpawnPreviewDummyMinion(LaneTeam.Red, redPos, ranged: false, maxHp: 400f, hpFraction: 1f);

            bool sawWindup = false;
            bool sawBoltInAirNoHit = false;
            bool sawImpact = false;
            for (int tick = 0; tick < 90; tick++)
            {
                match.Tick(Dt);
                LaneSnapshot s = match.Snapshot();
                MinionSnap shooter = FindMinion(s, shooterId);
                MinionSnap dummy = FindMinion(s, dummyId);
                if (shooter != null && shooter.windingUp)
                {
                    sawWindup = true;
                    AssertClose(dummy.hp, 400f, "Damage must not apply during windup before projectile launch");
                }
                if (s.projectiles.Count > 0 && dummy != null && Mathf.Abs(dummy.hp - 400f) < 0.01f)
                {
                    sawBoltInAirNoHit = true;
                }
                if (dummy != null && dummy.hp < 400f)
                {
                    sawImpact = true;
                    break;
                }
            }
            Assert(sawWindup && sawBoltInAirNoHit && sawImpact,
                $"Ranged minion attack must windup -> emit projectile -> hit on impact (windup={sawWindup}, inAir={sawBoltInAirNoHit}, hit={sawImpact})");
        }

        private static void CheckPhysicalBodyBlocking()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            var match = new LaneMatch(LaneHeroId.Ogre, LaneHeroId.Miravel, t);
            AdvanceSeconds(match, 35f);

            Vector2 center = new Vector2(-30f, 0f);
            match.ConfigurePreviewHero(LaneTeam.Blue, center, 90f);
            int minionId = match.SpawnCustomMinion(LaneTeam.Red, center + new Vector2(0.05f, 0f), ranged: false, customMaxHp: 400f);

            for (int k = 0; k < 6; k++) match.Tick(Dt);

            LaneSnapshot s = match.Snapshot();
            HeroSnap h = GetHero(s, LaneTeam.Blue);
            MinionSnap m = FindMinion(s, minionId);
            float sep = Vector2.Distance(new Vector2(h.x, h.y), new Vector2(m.x, m.y));
            Assert(sep >= 0.72f, $"Physical body-blocking must separate overlapping hero & minion >=0.72u, got {sep:0.000}");
            Assert(match.Map.IsWalkable(new Vector2(h.x, h.y)) && match.Map.IsWalkable(new Vector2(m.x, m.y)),
                "Separated units must remain on walkable terrain");
        }

        private static void CheckHeroAttackMinionAggro()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            var match = new LaneMatch(LaneHeroId.Miravel, LaneHeroId.Ogre, t);
            AdvanceSeconds(match, 35f);

            Vector2 spot = new Vector2(-30f, 0f);
            match.ConfigurePreviewHero(LaneTeam.Blue, spot, 90f);
            match.ConfigurePreviewHero(LaneTeam.Red, spot + new Vector2(4.0f, 0f), 270f);
            // Red minion + Blue minion fighting nearby; Blue Hero strikes Red Hero -> Red minion switches aggro to Blue Hero!
            int redMinion = match.SpawnCustomMinion(LaneTeam.Red, spot + new Vector2(1.8f, 0.5f), ranged: false, customMaxHp: 600f);
            match.SpawnPreviewDummyMinion(LaneTeam.Blue, spot + new Vector2(3.0f, 0.5f), ranged: false, maxHp: 600f);

            // Step 1: Blue Hero hits Red Hero directly
            match.TriggerPreviewHeroDamage(LaneTeam.Blue, LaneTeam.Red, 40f, isMagic: false, isBasicHit: true);
            HeroSnap blueBefore = GetHero(match.Snapshot(), LaneTeam.Blue);
            float hpStart = blueBefore.hp;
            AdvanceSeconds(match, 1.5f);
            HeroSnap blueAfter = GetHero(match.Snapshot(), LaneTeam.Blue);
            Assert(blueAfter.hp < hpStart, $"Red minion within 6.2u must aggro & damage attacking Blue Hero (hp {hpStart:0.0} -> {blueAfter.hp:0.0})");
        }

        private static void CheckEscalatingTowerShotsAndReset()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            var match = new LaneMatch(LaneHeroId.Ogre, LaneHeroId.Miravel, t);
            AdvanceSeconds(match, 35f);

            // Give Blue huge HP so Ogre survives 5 escalating Red Mid T1 shots cleanly
            match.SetPreviewStatOverrides(LaneTeam.Blue, new PreviewStatOverrides { enabled = true, level = 1, abilityRank = 1, bonusMaxHp = 5000f });
            match.SetPreviewHeroHpFraction(LaneTeam.Blue, 1f);

            TowerSnap redMidT1 = FindStructure(match.Snapshot(), LaneTeam.Red, LaneStructureKind.OuterTower, "Mid");
            Assert(redMidT1 != null && !redMidT1.invulnerable, "Red Mid T1 must start vulnerable");
            match.ConfigurePreviewHero(LaneTeam.Blue, new Vector2(redMidT1.x - 4.0f, redMidT1.y), 90f);

            var hitDamages = new List<float>();
            float prevHp = GetHero(match.Snapshot(), LaneTeam.Blue).hp;
            for (int tick = 0; tick < 300 && hitDamages.Count < 4; tick++)
            {
                match.Tick(Dt);
                float curHp = GetHero(match.Snapshot(), LaneTeam.Blue).hp;
                float diff = prevHp - curHp;
                if (diff > 5f)
                {
                    hitDamages.Add(diff);
                    prevHp = curHp;
                }
                else
                {
                    // Account for tiny natural HP regen between shots
                    prevHp = curHp;
                }
            }
            Assert(hitDamages.Count >= 4, $"Expected at least 4 tower hits in 10s, got {hitDamages.Count}");
            Assert(hitDamages[1] > hitDamages[0] * 1.15f && hitDamages[2] > hitDamages[1] * 1.10f && hitDamages[3] > hitDamages[2] * 1.08f,
                $"Tower hits must ramp monotonically (got {hitDamages[0]:0.0}, {hitDamages[1]:0.0}, {hitDamages[2]:0.0}, {hitDamages[3]:0.0})");

            // Drop a Blue minion into tower range (tower loses hero target after reset OR wait for reset) & step hero out then back -> resets to base hit!
            match.ConfigurePreviewHero(LaneTeam.Blue, Vector2.zero, 90f);
            AdvanceSeconds(match, 4.5f);
            TowerSnap afterReset = FindStructure(match.Snapshot(), LaneTeam.Red, LaneStructureKind.OuterTower, "Mid");
            Assert(afterReset.rampStacks == 0, $"Tower rampStacks must reset to 0 after timeout/target drop, got {afterReset.rampStacks}");
        }

        private static void CheckFullStructureChainAndCoreVictory()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            var match = new LaneMatch(LaneHeroId.Ogre, LaneHeroId.Miravel, t);
            LaneSnapshot s0 = match.Snapshot();

            TowerSnap rMidT1 = FindStructure(s0, LaneTeam.Red, LaneStructureKind.OuterTower, "Mid");
            TowerSnap rMidT2 = FindStructure(s0, LaneTeam.Red, LaneStructureKind.InnerTower, "Mid");
            TowerSnap rMidT3 = FindStructure(s0, LaneTeam.Red, LaneStructureKind.BaseTower, "Mid");
            TowerSnap rMidRax = FindStructure(s0, LaneTeam.Red, LaneStructureKind.Barracks, "Mid");
            TowerSnap rCore = FindStructure(s0, LaneTeam.Red, LaneStructureKind.Core, "Base");
            var rT4s = new List<TowerSnap>();
            for (int i = 0; i < s0.towers.Count; i++)
            {
                if (s0.towers[i].team == LaneTeam.Red && s0.towers[i].structureKind == LaneStructureKind.CoreTower) rT4s.Add(s0.towers[i]);
            }
            Assert(rMidT1 != null && rMidT2 != null && rMidT3 != null && rMidRax != null && rCore != null && rT4s.Count == 2,
                "Expected full Red Mid T1/T2/T3/Rax + 2 CoreTowers + Core");

            Assert(!rMidT1.invulnerable && rMidT2.invulnerable && rMidT3.invulnerable && rMidRax.invulnerable &&
                   rT4s[0].invulnerable && rT4s[1].invulnerable && rCore.invulnerable,
                "Only T1 may start vulnerable; T2, T3, Rax, T4, Core must all start invulnerable");

            // Invulnerable T2 takes 0 damage
            float t2StartHp = rMidT2.hp;
            match.TriggerPreviewStructureDamage(rMidT2.id, 9999f, LaneTeam.Blue);
            AssertClose(FindStructureById(match.Snapshot(), rMidT2.id).hp, t2StartHp, "Invulnerable T2 must take 0 damage");

            // Step-by-step chain: T1 -> T2 -> T3 -> Mid Barracks -> T4s -> Core
            match.TriggerPreviewStructureDamage(rMidT1.id, 100000f, LaneTeam.Blue);
            Assert(!FindStructureById(match.Snapshot(), rMidT2.id).invulnerable && FindStructureById(match.Snapshot(), rMidT3.id).invulnerable,
                "Destroying T1 unlocks T2 while T3 remains locked");

            match.TriggerPreviewStructureDamage(rMidT2.id, 100000f, LaneTeam.Blue);
            Assert(!FindStructureById(match.Snapshot(), rMidT3.id).invulnerable && FindStructureById(match.Snapshot(), rMidRax.id).invulnerable,
                "Destroying T2 unlocks T3 while Barracks remains locked");

            match.TriggerPreviewStructureDamage(rMidT3.id, 100000f, LaneTeam.Blue);
            Assert(!FindStructureById(match.Snapshot(), rMidRax.id).invulnerable, "Destroying T3 unlocks same-lane Barracks");

            // Destroy Mid Barracks -> T4s unlock + Blue Mid waves become empowered!
            match.TriggerPreviewStructureDamage(rMidRax.id, 100000f, LaneTeam.Blue);
            LaneSnapshot afterRax = match.Snapshot();
            Assert(!FindStructureById(afterRax, rT4s[0].id).invulnerable && !FindStructureById(afterRax, rT4s[1].id).invulnerable,
                "Destroying Barracks must unlock Core T4 towers");
            Assert(FindStructureById(afterRax, rCore.id).invulnerable, "Core must remain invulnerable while both T4 towers stand");

            // Advance past 0:00 so Wave 1 spawns -> check Blue Mid empowered vs Blue Top normal!
            AdvanceSeconds(match, 61.0f);
            LaneSnapshot waveAfterRax = match.Snapshot();
            bool sawEmpoweredMid = false;
            bool sawNormalTop = false;
            for (int i = 0; i < waveAfterRax.minions.Count; i++)
            {
                MinionSnap m = waveAfterRax.minions[i];
                if (m.team != LaneTeam.Blue) continue;
                if (m.laneId == "Mid" && m.empowered) sawEmpoweredMid = true;
                if (m.laneId == "Top" && !m.empowered) sawNormalTop = true;
            }
            Assert(sawEmpoweredMid && sawNormalTop, "Destroying Red Mid Barracks must empower Blue Mid creeps without empowering Top");

            // Destroying 1 T4 keeps Core invulnerable; destroying both unlocks Core; destroying Core ends match!
            match.TriggerPreviewStructureDamage(rT4s[0].id, 100000f, LaneTeam.Blue);
            Assert(FindStructureById(match.Snapshot(), rCore.id).invulnerable, "Core stays locked while second T4 stands");

            match.TriggerPreviewStructureDamage(rT4s[1].id, 100000f, LaneTeam.Blue);
            Assert(!FindStructureById(match.Snapshot(), rCore.id).invulnerable, "Destroying both T4 towers unlocks Core");

            match.TriggerPreviewStructureDamage(rCore.id, 100000f, LaneTeam.Blue);
            LaneSnapshot end = match.Snapshot();
            Assert(end.gameOver && end.winnerTeam == (int)LaneTeam.Blue, "Destroying enemy Core must end match with Blue Victory");
        }

        private static void AdvanceSeconds(LaneMatch match, float seconds)
        {
            int ticks = Mathf.CeilToInt(seconds / Dt);
            for (int i = 0; i < ticks; i++) match.Tick(Dt);
        }

        private static int CountMinions(LaneSnapshot s, LaneTeam team, MinionKind? kind)
        {
            int n = 0;
            for (int i = 0; i < s.minions.Count; i++)
            {
                if (s.minions[i].team != team) continue;
                if (kind.HasValue && s.minions[i].kind != kind.Value) continue;
                n++;
            }
            return n;
        }

        private static HeroSnap GetHero(LaneSnapshot snap, LaneTeam team)
        {
            for (int i = 0; i < snap.heroes.Count; i++) if (snap.heroes[i].team == team) return snap.heroes[i];
            throw new Exception($"Missing hero {team}");
        }

        private static MinionSnap FindMinion(LaneSnapshot snap, int id)
        {
            for (int i = 0; i < snap.minions.Count; i++) if (snap.minions[i].id == id) return snap.minions[i];
            return null;
        }

        private static TowerSnap FindStructure(LaneSnapshot snap, LaneTeam team, LaneStructureKind kind, string laneId)
        {
            for (int i = 0; i < snap.towers.Count; i++)
            {
                TowerSnap tw = snap.towers[i];
                if (tw.team == team && tw.structureKind == kind && string.Equals(tw.laneId, laneId, StringComparison.OrdinalIgnoreCase)) return tw;
            }
            return null;
        }

        private static TowerSnap FindStructureById(LaneSnapshot snap, int id)
        {
            for (int i = 0; i < snap.towers.Count; i++) if (snap.towers[i].id == id) return snap.towers[i];
            return null;
        }

        private static void AssertClose(float actual, float expected, string msg, float tol = 0.05f)
        {
            if (Mathf.Abs(actual - expected) > tol) throw new Exception($"{msg} (expected {expected:0.00}, got {actual:0.00})");
        }

        private static void Assert(bool cond, string msg)
        {
            if (!cond) throw new Exception($"[LaneWaveAndStructureChecks FAIL] {msg}");
        }
    }
}
