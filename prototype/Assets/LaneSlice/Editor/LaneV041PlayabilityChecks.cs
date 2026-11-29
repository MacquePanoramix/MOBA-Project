using System;
using System.Collections.Generic;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Moba.LaneSlice
{
    public static class LaneV041PlayabilityChecks
    {
        public static void Run()
        {
            CheckCameraUnlockedDefaultsBoundsAndPanning();
            CheckMiravelOrbSpawningAcrossSylvanMeridian();
            CheckStandardMinionDurabilityAndGrowth();
            CheckMonsterAttackSyncProjectilesAndWandererFlee();
            CheckStarter350StandardVsQuickTesting();

            Debug.Log("[LaneV041PlayabilityChecks] All 5 v0.4.1 Playability checks (Camera/Minimap, Miravel Orbs, Minion Progression, Monster Readability & 350g Starters) passed.");
        }

        private static void CheckCameraUnlockedDefaultsBoundsAndPanning()
        {
            var sylvanTuning = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            var sylvanMap = new LaneMap(sylvanTuning);
            var quickTuning = new LaneTuning();
            var quickMap = new LaneMap(quickTuning);

            var sylvanWorld = new LaneWorld(sylvanMap, Vector3.zero, buildEnvironment: false, enableAudio: false);
            var quickWorld = new LaneWorld(quickMap, Vector3.zero, buildEnvironment: false, enableAudio: false);
            try
            {
                Assert(!sylvanWorld.CameraLocked, "Conventional heroes/Sylvan Meridian camera must start unlocked by default.");
                sylvanWorld.GetCameraBounds(out float sMaxX, out float sMaxZ);
                quickWorld.GetCameraBounds(out float qMaxX, out float qMaxZ);
                Assert(sMaxX > 130f && sMaxZ > 80f, $"Sylvan camera bounds too small: maxX={sMaxX}, maxZ={sMaxZ}");
                Assert(qMaxX < 40f && qMaxZ < 20f, $"QuickTesting camera bounds should stay compact: maxX={qMaxX}, maxZ={qMaxZ}");

                sylvanWorld.CenterCameraOnHero(new HeroSnap { x = 0f, y = 0f });
                sylvanWorld.ApplyCameraPanInput(new Vector2(0f, 1f), 0.6f); // Top
                Assert(sylvanWorld.CamFocus.z > 20f, $"Expected smooth upward (+Z) pan toward Top lane, got Z={sylvanWorld.CamFocus.z:0.0}");
                sylvanWorld.ApplyCameraPanInput(new Vector2(0f, -1f), 1.4f); // Bot
                Assert(sylvanWorld.CamFocus.z < -20f, $"Expected smooth downward (-Z) pan toward Bot lane, got Z={sylvanWorld.CamFocus.z:0.0}");
                sylvanWorld.ApplyCameraPanInput(new Vector2(1f, 0f), 1.0f); // Right
                Assert(sylvanWorld.CamFocus.x > 25f, $"Expected smooth right (+X) pan, got X={sylvanWorld.CamFocus.x:0.0}");
                sylvanWorld.ApplyCameraPanInput(new Vector2(-1f, 0f), 2.0f); // Left
                Assert(sylvanWorld.CamFocus.x < -25f, $"Expected smooth left (-X) pan, got X={sylvanWorld.CamFocus.x:0.0}");

                sylvanWorld.CenterCameraAt(new Vector2(999f, -999f));
                Assert(Mathf.Approximately(sylvanWorld.CamFocus.x, sMaxX) && Mathf.Approximately(sylvanWorld.CamFocus.z, -sMaxZ),
                    "Camera must clamp smoothly to exact active battlefield boundaries.");
            }
            finally
            {
                sylvanWorld.Dispose();
                quickWorld.Dispose();
            }
        }

        private static void CheckMiravelOrbSpawningAcrossSylvanMeridian()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            var match = new LaneMatch(LaneHeroId.Miravel, LaneHeroId.Ogre, t);
            for (int i = 0; i < 280; i++) match.Tick(0.25f); // open gates

            match.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.Q });
            match.Tick(0.1f);

            Vector2[] testSpots =
            {
                new Vector2(-28f, 52f),  // Top lane far beyond legacy [-9.5, 9.5]
                new Vector2(36f, -52f),  // Bot lane far beyond legacy [-9.5, 9.5]
                new Vector2(-72f, 18f),  // Blue Safe Jungle clearing
                new Vector2(2f, 4f),     // Mid river
            };

            var routeScratch = new List<Vector2>();
            for (int idx = 0; idx < testSpots.Length; idx++)
            {
                match.SetHeroHpForTest(LaneTeam.Blue, 9999f);
                match.TeleportHeroForTest(2, match.Map.FountainPos(LaneTeam.Red));

                // Drain active orbs if any before testing the new region
                for (int d = 0; d < 60 && match.Snapshot().orbs.Count > 0; d++)
                {
                    match.SetHeroHpForTest(LaneTeam.Blue, 9999f);
                    match.Tick(0.25f);
                }

                Vector2 spot = match.Map.NearestWalkable(testSpots[idx]);
                match.TeleportHeroForTest(1, spot);

                Vector2 orbPos = Vector2.zero;
                bool spawnedHere = false;
                for (int w = 0; w < 50 && !spawnedHere; w++)
                {
                    match.SetHeroHpForTest(LaneTeam.Blue, 9999f);
                    match.TeleportHeroForTest(2, match.Map.FountainPos(LaneTeam.Red));
                    match.Tick(0.25f);
                    LaneSnapshot s = match.Snapshot();
                    for (int e = 0; e < s.events.Count; e++)
                    {
                        if (s.events[e].kind == LaneEventKind.LuisOrbSpawn)
                        {
                            orbPos = new Vector2(s.events[e].x, s.events[e].y);
                            spawnedHere = true;
                            break;
                        }
                    }
                }
                Assert(spawnedHere, $"Miravel Q failed to spawn an orb at Sylvan spot {spot}");
                Assert(Vector2.Distance(spot, orbPos) <= 4.9f, $"Miravel orb spawned too far from hero at {spot} -> {orbPos} (dist={Vector2.Distance(spot, orbPos):0.00}u)");
                Assert(match.Map.IsWalkable(orbPos), $"Miravel orb spawned on non-walkable terrain at {orbPos}");
                Assert(match.Map.NavGrid.TryFindRoute(spot, orbPos, routeScratch), $"Miravel orb at {orbPos} has no NavGrid path from {spot}");
                float pathLen = 0f;
                for (int r = 1; r < routeScratch.Count; r++) pathLen += Vector2.Distance(routeScratch[r - 1], routeScratch[r]);
                Assert(pathLen <= 7.6f, $"Miravel orb path length too long/across obstacle ({pathLen:0.00}u) at {spot}");
            }
        }

        private static void CheckStandardMinionDurabilityAndGrowth()
        {
            // Quick Testing preserved at legacy 240 / 155 with 0 growth
            var qt = new LaneTuning();
            var quickMatch = new LaneMatch(LaneHeroId.Swordsman, LaneHeroId.Ogre, qt);
            for (int i = 0; i < 16; i++) quickMatch.Tick(0.25f);
            LaneSnapshot qSnap = quickMatch.Snapshot();
            Assert(qSnap.minions.Count >= 2, "QuickTesting wave failed to spawn.");
            foreach (MinionSnap m in qSnap.minions)
            {
                float exp = m.kind == MinionKind.Ranged ? 155f : 240f;
                Assert(Mathf.Approximately(m.maxHp, exp), $"QuickTesting {m.kind} minion HP drifted to {m.maxHp} (expected {exp}).");
            }

            // Standard mode initial durability & time-based growth
            LaneTuning std = LaneRulesetPresets.Create(MatchModeId.Standard_OneLane, 2.40f);
            var match = new LaneMatch(LaneHeroId.Swordsman, LaneHeroId.Ogre, std);
            for (int i = 0; i < 320; i++) match.Tick(0.25f); // open gates + advance ~20s so Wave 1 approaches mid
            LaneSnapshot w1Snap = match.Snapshot();
            MinionSnap m0 = FindMinion(w1Snap, MinionKind.Melee);
            MinionSnap r0 = FindMinion(w1Snap, MinionKind.Ranged);
            Assert(m0 != null && r0 != null, "Standard Wave 1 missing melee or ranged minions.");
            Assert(m0.maxHp >= 415f && r0.maxHp >= 265f, $"Standard starting minion HP too low: Melee={m0.maxHp}, Ranged={r0.maxHp}");

            // Active wave clearing time sanity check (Swordsman with 350g Miner's Hatchet should clear Wave 1 in ~6-28s)
            var wave1RedIds = new HashSet<int>();
            MinionSnap firstRed = null;
            foreach (MinionSnap m in w1Snap.minions)
            {
                if (m.team == LaneTeam.Red)
                {
                    wave1RedIds.Add(m.id);
                    if (firstRed == null) firstRed = m;
                }
            }
            Assert(wave1RedIds.Count >= 4 && firstRed != null, $"Expected Red Wave 1 minions, found {wave1RedIds.Count}");

            match.TeleportHeroForTest(2, match.Map.FountainPos(LaneTeam.Red));
            match.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.BuyItem, param = LaneItemIds.MinersHatchet });
            match.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.Q });
            match.TeleportHeroForTest(1, match.Map.NearestWalkable(new Vector2(firstRed.x - 1.5f, firstRed.y - 1.5f)));
            float elapsedClear = 0f;
            int remainingWave1 = wave1RedIds.Count;
            int lastTargetId = -1;
            int step = 0;
            MinionSnap lastRemainingTarget = null;
            while (elapsedClear < 40f && remainingWave1 > 0)
            {
                MinionSnap target = null;
                LaneSnapshot curSnap = match.Snapshot();
                remainingWave1 = 0;
                foreach (MinionSnap m in curSnap.minions)
                {
                    if (wave1RedIds.Contains(m.id))
                    {
                        remainingWave1++;
                        if (target == null) target = m;
                    }
                }
                lastRemainingTarget = target;
                if (remainingWave1 == 0) break;
                match.SetHeroHpForTest(LaneTeam.Blue, 9999f);
                match.TeleportHeroForTest(2, match.Map.FountainPos(LaneTeam.Red));
                HeroSnap hSnap = FindHero(curSnap, 1);
                if (target != null)
                {
                    if (hSnap != null && hSnap.cdQ <= 0.01f)
                        match.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.CastQ, point = new Vector2(target.x, target.y) });
                    if (target.id != lastTargetId || (step % 4) == 0)
                    {
                        match.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.AttackMinion, targetId = target.id, point = new Vector2(target.x, target.y) });
                        lastTargetId = target.id;
                    }
                }
                match.Tick(0.25f);
                elapsedClear += 0.25f;
                step++;
            }
            HeroSnap hEnd = FindHero(match.Snapshot(), 1);
            Assert(remainingWave1 == 0 && elapsedClear >= 6.0f && elapsedClear <= 32.0f,
                $"Standard wave active clear fell outside intended pacing band: clearSec={elapsedClear:0.0}s, remaining={remainingWave1}, starter={hEnd?.starterItemId}, lastHp={lastRemainingTarget?.hp}/{lastRemainingTarget?.maxHp}");

            // 20-minute & 50-minute progression verification (isolated match with waveInterval=99999 so gameOver cannot trigger before 50m)
            LaneTuning stdScale = LaneRulesetPresets.Create(MatchModeId.Standard_OneLane, 2.40f);
            stdScale.waveInterval = 99999f;
            var scaleMatch = new LaneMatch(LaneHeroId.Swordsman, LaneHeroId.Ogre, stdScale);
            for (int i = 0; i < 65; i++) scaleMatch.Tick(1.0f); // past opening gates (~0:05)
            for (int i = 0; i < 1200; i++) scaleMatch.Tick(1.0f); // jump ~20m forward
            scaleMatch.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.DevSpawnWave });
            scaleMatch.Tick(0.1f);
            LaneSnapshot midSnap = scaleMatch.Snapshot();
            MinionSnap mMid = FindLastMinion(midSnap, MinionKind.Melee);
            Assert(mMid != null && mMid.maxHp > m0.maxHp + 200f, $"Midgame (~20m) melee HP must scale noticeably (start={m0.maxHp}, 20m={mMid?.maxHp}).");

            for (int i = 0; i < 1800; i++) scaleMatch.Tick(1.0f); // jump +30m (~50m total)
            scaleMatch.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.DevSpawnWave });
            scaleMatch.Tick(0.1f);
            LaneSnapshot lateSnap = scaleMatch.Snapshot();
            MinionSnap mLate = FindLastMinion(lateSnap, MinionKind.Melee);
            Assert(mLate != null && mLate.maxHp > mMid.maxHp + 300f, $"Lategame (~50m) melee HP must continue scaling (20m={mMid.maxHp}, 50m={mLate?.maxHp}).");
        }

        private static void CheckMonsterAttackSyncProjectilesAndWandererFlee()
        {
            // MixedTrio on Standard_TwoLane contains both Melee alpha and Ranged Spitters; RiverWanderer spawns at 4:00
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.Standard_TwoLane, 2.40f);
            var match = new LaneMatch(LaneHeroId.Ogre, LaneHeroId.Miravel, t);
            for (int i = 0; i < 130; i++) match.Tick(1.0f); // past 1:00 camps (matchTime ~70s)

            LaneSnapshot snap = match.Snapshot();
            MonsterSnap meleeMon = null;
            MonsterSnap rangedMon = null;
            for (int i = 0; i < snap.monsters.Count; i++)
            {
                MonsterSnap m = snap.monsters[i];
                if (!m.isRanged && (m.isBuff || m.archetype == MonsterArchetype.HeavySolo || m.archetype == MonsterArchetype.MixedTrio) && meleeMon == null)
                    meleeMon = m;
                if (m.isRanged && rangedMon == null)
                    rangedMon = m;
            }
            Assert(meleeMon != null && rangedMon != null, "Expected both melee and ranged jungle monsters on Standard_TwoLane.");

            // Test 1: Melee monster starts windup before instant damage & delivers damage after windup finishes
            match.TeleportHeroForTest(1, new Vector2(meleeMon.x - 1.2f, meleeMon.y));
            float hpBefore = FindHero(match.Snapshot(), 1).hp;
            match.DealDirectMonsterDamageForTest(meleeMon.id, 1, 15f);
            match.Tick(0.05f);
            MonsterSnap monAfterFirstTick = FindMonster(match.Snapshot(), meleeMon.id);
            float hpImmediately = FindHero(match.Snapshot(), 1).hp;
            Assert(monAfterFirstTick.attacking || monAfterFirstTick.slamWindup, "Monster must enter visible windup/slam state on attack start.");
            Assert(hpBefore - hpImmediately < 1f, "Monster must not apply attack damage instantaneously before windup animation completes.");

            for (int s = 0; s < 30; s++) match.Tick(0.05f);
            float hpAfterHit = FindHero(match.Snapshot(), 1).hp;
            Assert(hpAfterHit < hpBefore - 5f, "Monster attack windup must synchronize and deal actual damage upon completion.");

            // Test 2: Ranged monster emits MonsterBolt projectile toward target hero
            match.SetHeroHpForTest(LaneTeam.Blue, 9999f);
            Vector2 rangedPos = new Vector2(rangedMon.x, rangedMon.y);
            Vector2 rangedApproach = rangedPos;
            float bestApproachDist = 0f;
            for (int deg = 0; deg < 360; deg += 45)
            {
                float rad = deg * Mathf.Deg2Rad;
                Vector2 cand = match.Map.NearestWalkable(rangedPos + new Vector2(Mathf.Cos(rad), Mathf.Sin(rad)) * 3.1f);
                float d = Vector2.Distance(rangedPos, cand);
                if (d >= 2.0f && d <= 3.5f && d > bestApproachDist)
                {
                    bestApproachDist = d;
                    rangedApproach = cand;
                }
            }
            match.TeleportHeroForTest(1, rangedApproach);
            match.DealDirectMonsterDamageForTest(rangedMon.id, 1, 10f);
            bool sawMonsterBolt = false;
            MonsterSnap lastRSnap = null;
            for (int s = 0; s < 35; s++)
            {
                match.Tick(0.05f);
                LaneSnapshot pSnap = match.Snapshot();
                lastRSnap = FindMonster(pSnap, rangedMon.id);
                for (int p = 0; p < pSnap.projectiles.Count; p++)
                {
                    if (pSnap.projectiles[p].kind == LaneProjKind.MonsterBolt) sawMonsterBolt = true;
                }
            }
            Assert(sawMonsterBolt, $"Ranged jungle monster must spawn visible LaneProjKind.MonsterBolt projectile (approachDist={bestApproachDist:0.00}, provoked={lastRSnap?.provoked}, attacking={lastRSnap?.attacking}, hp={lastRSnap?.hp}).");

            // Test 3: River Wanderer flees when provoked without attacking
            match.TeleportHeroForTest(1, match.Map.FountainPos(LaneTeam.Blue));
            for (int i = 0; i < 190; i++) match.Tick(1.0f); // reach >4:00 (240s)
            MonsterSnap wanderer = null;
            LaneSnapshot wSnap0 = match.Snapshot();
            for (int i = 0; i < wSnap0.monsters.Count; i++)
            {
                if (wSnap0.monsters[i].isRiverWanderer) { wanderer = wSnap0.monsters[i]; break; }
            }
            Assert(wanderer != null, "River Wanderer failed to spawn at 4:00.");
            Vector2 wStart = new Vector2(wanderer.x, wanderer.y);
            match.TeleportHeroForTest(1, new Vector2(wanderer.x - 1.4f, wanderer.y));
            float heroHpW0 = FindHero(match.Snapshot(), 1).hp;
            match.DealDirectMonsterDamageForTest(wanderer.id, 1, 20f);
            for (int s = 0; s < 40; s++)
            {
                match.Tick(0.05f);
                MonsterSnap curW = FindMonster(match.Snapshot(), wanderer.id);
                Assert(!curW.attacking && !curW.slamWindup, "River Wanderer must never enter attack or slam state.");
            }
            MonsterSnap curWEnd = FindMonster(match.Snapshot(), wanderer.id);
            Assert(Vector2.Distance(wStart, new Vector2(curWEnd.x, curWEnd.y)) > 1.2f && curWEnd.provoked,
                "Provoked River Wanderer must visibly flee.");
            Assert(FindHero(match.Snapshot(), 1).hp >= heroHpW0 - 0.1f, "River Wanderer must deal zero retaliatory damage.");
        }

        private static void CheckStarter350StandardVsQuickTesting()
        {
            int[] allStarters =
            {
                LaneItemIds.WoodlandSalve, LaneItemIds.MinersHatchet, LaneItemIds.BrawlersBuckler,
                LaneItemIds.ManaDewVial, LaneItemIds.VitalityVest,
                LaneItemIds.CompanionsLantern, LaneItemIds.ForestersHatchet, LaneItemIds.PathfindersCompass,
            };

            for (int i = 0; i < allStarters.Length; i++)
            {
                Assert(LaneItems.TryGet(allStarters[i], out LaneItemDef stdDef, isStandardMode: true) && stdDef.Cost == 350,
                    $"Standard starter {allStarters[i]} must cost 350g (got {stdDef.Cost}g).");
            }

            Assert(LaneItems.TryGet(LaneItemIds.WoodlandSalve, out LaneItemDef qSalve, isStandardMode: false) && qSalve.Cost == 180,
                "QuickTesting Woodland Salve must keep 180g price.");
            Assert(LaneItems.TryGet(LaneItemIds.VitalityVest, out LaneItemDef qVest, isStandardMode: false) && qVest.Cost == 250,
                "QuickTesting Vitality Vest must keep 250g price.");

            // Verify Standard purchase deducts 350g, grants upgraded HP/AD, and fills starter slot
            LaneTuning std = LaneRulesetPresets.Create(MatchModeId.Standard_OneLane, 2.40f);
            var stdMatch = new LaneMatch(LaneHeroId.Swordsman, LaneHeroId.Miravel, std);
            HeroSnap h0 = FindHero(stdMatch.Snapshot(), 1);
            Assert(h0.gold == 350, $"Standard starting gold should be 350g (got {h0.gold}g).");
            Assert(stdMatch.TryBuyItem(LaneTeam.Blue, LaneItemIds.MinersHatchet, out string msg),
                $"Standard hero should afford 350g Miner's Hatchet: {msg}");
            HeroSnap h1 = FindHero(stdMatch.Snapshot(), 1);
            Assert(h1.gold == 0 && h1.starterItemId == LaneItemIds.MinersHatchet && h1.attackDamage >= h0.attackDamage + 18f,
                "Standard 350g Miner's Hatchet must deduct 350g, equip Starter Slot, and grant +18 AD.");

            AutoPurchasePlan stdSalvePlan = LaneItems.ResolveAutoPurchase(LaneItemIds.WoodlandSalve, new int[6], 350, isStandardMode: true);
            Assert(stdSalvePlan.ValidItem && stdSalvePlan.InitialRemainingCost == 350 && stdSalvePlan.TotalGoldSpent == 350,
                $"Standard ResolveAutoPurchase for WoodlandSalve must show 350g (got init={stdSalvePlan.InitialRemainingCost}, spent={stdSalvePlan.TotalGoldSpent}).");
            RecipeTreeNode stdSalveTree = LaneItems.BuildRecipeTree(LaneItemIds.WoodlandSalve, new int[6], 350, isStandardMode: true);
            Assert(stdSalveTree != null && stdSalveTree.Item.Cost == 350 && stdSalveTree.DirectRemainingCost == 350,
                $"Standard BuildRecipeTree for WoodlandSalve must show 350g (got cost={stdSalveTree?.Item.Cost}, rem={stdSalveTree?.DirectRemainingCost}).");
        }

        private static HeroSnap FindHero(LaneSnapshot snap, int id)
        {
            for (int i = 0; i < snap.heroes.Count; i++) if (snap.heroes[i].id == id) return snap.heroes[i];
            return null;
        }

        private static MonsterSnap FindMonster(LaneSnapshot snap, int id)
        {
            for (int i = 0; i < snap.monsters.Count; i++) if (snap.monsters[i].id == id) return snap.monsters[i];
            return null;
        }

        private static MinionSnap FindMinion(LaneSnapshot snap, MinionKind kind)
        {
            for (int i = 0; i < snap.minions.Count; i++) if (snap.minions[i].kind == kind) return snap.minions[i];
            return null;
        }

        private static MinionSnap FindLastMinion(LaneSnapshot snap, MinionKind kind)
        {
            for (int i = snap.minions.Count - 1; i >= 0; i--) if (snap.minions[i].kind == kind) return snap.minions[i];
            return null;
        }

        private static int CountTeamMinions(LaneSnapshot snap, LaneTeam team)
        {
            int c = 0;
            for (int i = 0; i < snap.minions.Count; i++) if (snap.minions[i].team == team) c++;
            return c;
        }

        private static void Assert(bool cond, string msg)
        {
            if (!cond) throw new Exception("[LaneV041PlayabilityChecks] FAILED: " + msg);
        }
    }
}
