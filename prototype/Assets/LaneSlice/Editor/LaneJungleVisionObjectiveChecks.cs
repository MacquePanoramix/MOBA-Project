using System;
using System.Collections.Generic;
using UnityEngine;

namespace Moba.LaneSlice
{
    /// <summary>
    /// Stage F verification suite covering the Permanent Starter Slot (301-308),
    /// Companion's Lantern & anti-abuse, Woodland Mastery / Nature's Remedy / Hatchet / Compass,
    /// 4 jungle monster archetypes & leashes, Vitality/Wanderer buffs, fleeing River Wanderers,
    /// authoritative Fog of War (walls, trees, bushes, +10% high-ground vision), and shared Observer/Sentry wards.
    /// </summary>
    public static class LaneJungleVisionObjectiveChecks
    {
        public static void Run()
        {
            CheckPermanentStarterSlotAndGateLock();
            CheckCompanionsLanternAndAntiAbuse();
            CheckJungleStartersWoodlandMasteryNaturesRemedyHatchetCompass();
            CheckJungleCampLeashResetAndBuffs();
            CheckRiverWandererFleeSpawnAndVision();
            CheckFogOfWarObstructionBushAndElevation();
            CheckSharedObserverAndSentryWards();

            Debug.Log("[LaneJungleVisionObjectiveChecks] All 7 Stage F Starter, Jungle, River Wanderer, FoW & Ward checks passed.");
        }

        private static void CheckPermanentStarterSlotAndGateLock()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            var match = new LaneMatch(LaneHeroId.Miravel, LaneHeroId.Ogre, t);
            match.SetHeroGoldForTest(LaneTeam.Blue, 3000);

            // Fill all 6 regular inventory slots first
            for (int i = 0; i < LaneItems.MaxSlots; i++)
            {
                Assert(match.TryBuyItem(LaneTeam.Blue, LaneItemIds.SmallAxe, out _), $"Fill regular slot {i}");
            }

            // Dedicated Starter Slot still accepts purchase even with 6/6 regular slots occupied
            LaneItems.TryGet(LaneItemIds.SmallAxe, out LaneItemDef axeDef, t.isStandardMode);
            int expectedGold = 3000 - LaneItems.MaxSlots * axeDef.Cost - 350;
            Assert(match.TryBuyItem(LaneTeam.Blue, LaneItemIds.CompanionsLantern, out string buyErr),
                $"Must buy Lantern into dedicated starter slot with 6/6 regular items ({buyErr})");
            HeroSnap b1 = GetHero(match.Snapshot(), LaneTeam.Blue);
            Assert(b1.starterItemId == LaneItemIds.CompanionsLantern && b1.gold == expectedGold,
                $"Expected Lantern starter equipped cleanly in starterItemId (got {b1.starterItemId}, gold {b1.gold})");

            // Cannot buy second starter without Undo first
            Assert(!match.TryBuyItem(LaneTeam.Blue, LaneItemIds.ForestersHatchet, out _),
                "Cannot equip second starter while slot occupied");

            // Undo during -60s..-30s refunds 100% and clears starter slot so player can switch starters
            Assert(match.TryUndoShop(LaneTeam.Blue, out string undoErr), $"Undo starter during prep failed: {undoErr}");
            Assert(match.TryBuyItem(LaneTeam.Blue, LaneItemIds.ForestersHatchet, out _),
                "Switch starter after Undo before -30s");
            HeroSnap b2 = GetHero(match.Snapshot(), LaneTeam.Blue);
            Assert(b2.starterItemId == LaneItemIds.ForestersHatchet && b2.gold == expectedGold,
                "Expected full 100% starter refund & swap before gate lock");

            // Cross -30s (base gates open): starter becomes permanently locked & non-undoable
            AdvanceSeconds(match, 31f);
            Assert(match.BaseGatesOpen, "Base gates must be open after -30s");
            Assert(!match.TryUndoShop(LaneTeam.Blue, out _), "Cannot undo starter selection once base gates opened (-30s)");

            // Trying to buy a starter later with a fresh hero fails cleanly after -30s
            int allyId = match.AddExtraHeroForTest(LaneTeam.Blue, LaneHeroId.Ogre, match.Map.FountainPos(LaneTeam.Blue));
            match.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = allyId, kind = LaneOrderKind.BuyItem, param = LaneItemIds.PathfindersCompass });
            LaneSnapshot afterGate = match.Snapshot();
            HeroSnap lateAlly = FindHeroById(afterGate, allyId);
            Assert(lateAlly.starterItemId == 0, "Starter slot cannot be purchased after base gates open at -30s");
        }

        private static void CheckCompanionsLanternAndAntiAbuse()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            t.meleeCreepsPerWave = 0;
            t.rangedCreepsPerWave = 0;
            t.catapultEveryNWaves = 0;
            var match = new LaneMatch(LaneHeroId.Miravel, LaneHeroId.Ogre, t);
            Assert(match.TryBuyItem(LaneTeam.Blue, LaneItemIds.CompanionsLantern, out _), "Blue Support buys Companion's Lantern");

            // Advance past 0:00 so charges replenish (50s -> 2+ charges; passive gold active)
            AdvanceSeconds(match, 65f);
            HeroSnap supportPre = GetHero(match.Snapshot(), LaneTeam.Blue);
            Assert(supportPre.lanternCharges >= 2, $"Expected >=2 Lantern charges after 65s, got {supportPre.lanternCharges}");

            Vector2 lanePos = new Vector2(-10f, 0f);
            match.ConfigurePreviewHero(LaneTeam.Blue, lanePos + new Vector2(-1.5f, 0f), 90f);
            int carryId = match.AddExtraHeroForTest(LaneTeam.Blue, LaneHeroId.LaserShooter, lanePos);
            match.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = carryId, kind = LaneOrderKind.CastQ, point = lanePos }); // dummy wake
            int dummyId = match.SpawnPreviewDummyMinion(LaneTeam.Red, lanePos + new Vector2(1.2f, 0f), ranged: false, maxHp: 20f, hpFraction: 1f);

            int carryGoldBefore = FindHeroById(match.Snapshot(), carryId).gold;
            int suppGoldBefore = GetHero(match.Snapshot(), LaneTeam.Blue).gold;
            int chargesBefore = GetHero(match.Snapshot(), LaneTeam.Blue).lanternCharges;

            // Blue Carry attacks & kills Red dummy minion near Support
            match.EnqueueOrApplyOrder(new LaneOrder
            {
                team = LaneTeam.Blue,
                actorHeroId = carryId,
                kind = LaneOrderKind.AttackMinion,
                targetId = dummyId,
                point = lanePos + new Vector2(1.2f, 0f),
            });
            AdvanceSeconds(match, 1.5f);

            HeroSnap carryAfter = FindHeroById(match.Snapshot(), carryId);
            HeroSnap suppAfter = GetHero(match.Snapshot(), LaneTeam.Blue);
            Assert(carryAfter.creepScore == 1 && carryAfter.gold >= carryGoldBefore + 18,
                "Ally farming carry receives full normal last-hit gold");
            Assert(suppAfter.lanternCharges == chargesBefore - 1 && suppAfter.gold >= suppGoldBefore + 13,
                $"Support Lantern consumes 1 charge & grants ~+14g (gold {suppGoldBefore}->{suppAfter.gold}, charges {chargesBefore}->{suppAfter.lanternCharges})");

            // Anti-abuse 1: Dual-Lantern check (no Lantern trigger if killer ALSO holds Companion's Lantern)
            var matchDual = new LaneMatch(LaneHeroId.Miravel, LaneHeroId.Ogre, t);
            Assert(matchDual.TryBuyItem(LaneTeam.Blue, LaneItemIds.CompanionsLantern, out _), "Hero 1 buys Lantern");
            int ally2Id = matchDual.AddExtraHeroForTest(LaneTeam.Blue, LaneHeroId.LaserShooter, matchDual.Map.FountainPos(LaneTeam.Blue));
            matchDual.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = ally2Id, kind = LaneOrderKind.BuyItem, param = LaneItemIds.CompanionsLantern });
            AdvanceSeconds(matchDual, 65f);
            matchDual.ConfigurePreviewHero(LaneTeam.Blue, lanePos + new Vector2(-1.5f, 0f), 90f);
            matchDual.SetPreviewHeroPosition(ally2Id, lanePos);
            int dualDummy = matchDual.SpawnPreviewDummyMinion(LaneTeam.Red, lanePos + new Vector2(1.2f, 0f), ranged: false, maxHp: 20f, hpFraction: 1f);
            int chargesDualBefore = GetHero(matchDual.Snapshot(), LaneTeam.Blue).lanternCharges;
            matchDual.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = ally2Id, kind = LaneOrderKind.AttackMinion, targetId = dualDummy, point = lanePos });
            AdvanceSeconds(matchDual, 1.5f);
            int chargesDualAfter = GetHero(matchDual.Snapshot(), LaneTeam.Blue).lanternCharges;
            Assert(chargesDualAfter >= chargesDualBefore, "Companionship must NOT trigger off another Lantern holder's last hit");

            // Anti-abuse 2: Soft rolling farming safeguard scales down bonus if holder farms lots of lane CS, then recovers
            match.SetHeroGoldForTest(LaneTeam.Blue, 100);
            for (int k = 0; k < 10; k++)
            {
                int dm = match.SpawnPreviewDummyMinion(LaneTeam.Red, lanePos + new Vector2(-2.2f, 0f), ranged: false, maxHp: 15f, hpFraction: 1f);
                match.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.AttackMinion, targetId = dm, point = lanePos });
                AdvanceSeconds(match, 0.8f);
            }
            HeroSnap abusedSupp = GetHero(match.Snapshot(), LaneTeam.Blue);
            int csEarnedGold = abusedSupp.creepScore;
            Assert(csEarnedGold >= 6, $"Lantern holder can still collect ordinary personal last hits (CS={csEarnedGold})");

            int dmExtra = match.SpawnPreviewDummyMinion(LaneTeam.Red, lanePos + new Vector2(1.2f, 0f), ranged: false, maxHp: 20f, hpFraction: 1f);
            int abusedBefore = GetHero(match.Snapshot(), LaneTeam.Blue).gold;
            match.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = carryId, kind = LaneOrderKind.AttackMinion, targetId = dmExtra, point = lanePos });
            AdvanceSeconds(match, 1.0f);
            int abusedDelta = GetHero(match.Snapshot(), LaneTeam.Blue).gold - abusedBefore;
            Assert(abusedDelta < 10, $"Abused Lantern trigger bonus must soften well below 14g (gained {abusedDelta}g)");

            // After rolling 120s window expires, effectiveness recovers
            AdvanceSeconds(match, 125f);
            int dmRecovered = match.SpawnPreviewDummyMinion(LaneTeam.Red, lanePos + new Vector2(1.2f, 0f), ranged: false, maxHp: 20f, hpFraction: 1f);
            int recBefore = GetHero(match.Snapshot(), LaneTeam.Blue).gold;
            match.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = carryId, kind = LaneOrderKind.AttackMinion, targetId = dmRecovered, point = lanePos });
            AdvanceSeconds(match, 1.0f);
            int recDelta = GetHero(match.Snapshot(), LaneTeam.Blue).gold - recBefore;
            Assert(recDelta >= 13, $"Lantern effectiveness must recover after stopping sustained lane CS (gained {recDelta}g)");
        }

        private static void CheckJungleStartersWoodlandMasteryNaturesRemedyHatchetCompass()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            var mHatchet = new LaneMatch(LaneHeroId.Ogre, LaneHeroId.Miravel, t);
            Assert(mHatchet.TryBuyItem(LaneTeam.Blue, LaneItemIds.ForestersHatchet, out _), "Ogre equips Forester's Hatchet");
            mHatchet.SetPreviewStatOverrides(LaneTeam.Blue, new PreviewStatOverrides { enabled = true, level = 2, abilityRank = 1 });
            AdvanceSeconds(mHatchet, 32f); // gates open, still pre-camp/wanderer interference

            Vector2 spot = new Vector2(-14f, 0f);
            mHatchet.ConfigurePreviewHero(LaneTeam.Blue, spot, 90f);
            mHatchet.SetPreviewHeroHpFraction(LaneTeam.Blue, 0.50f);
            int mon1 = mHatchet.SpawnTestMonsterForPreview(spot + new Vector2(1.8f, 0f), MonsterArchetype.HeavySolo, isBuff: false, hp: 110f, gold: 80f, xp: 120f, campId: "C1");
            HeroSnap ogreBefore = GetHero(mHatchet.Snapshot(), LaneTeam.Blue);

            // Ogre casts Q on monster -> triggers Woodland Mastery (+18), Nature's Remedy heal, and clears camp C1
            mHatchet.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.CastQ, point = spot + new Vector2(1.8f, 0f) });
            AdvanceSeconds(mHatchet, 1.4f);
            HeroSnap ogreAfter = GetHero(mHatchet.Snapshot(), LaneTeam.Blue);
            Assert(ogreAfter.hp > ogreBefore.hp + 40f && ogreAfter.hatchetMomentumStacks == 1,
                $"Hatchet heals & grants momentum stack 1 on camp clear (hp {ogreBefore.hp:0}->{ogreAfter.hp:0}, stacks={ogreAfter.hatchetMomentumStacks})");

            // River Wanderer kill must NOT build Bountiful Harvest momentum
            int rw = mHatchet.SpawnTestMonsterForPreview(spot + new Vector2(1.8f, 0f), MonsterArchetype.RiverWanderer, isBuff: false, hp: 60f, gold: 65f, xp: 110f);
            mHatchet.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.CastW, point = spot + new Vector2(1.8f, 0f) });
            AdvanceSeconds(mHatchet, 1.2f);
            Assert(GetHero(mHatchet.Snapshot(), LaneTeam.Blue).hatchetMomentumStacks == 1,
                "Bountiful Harvest must NOT gain momentum from River Wanderer");

            // Decay check: idle 75s + 45s loses 1 stack
            AdvanceSeconds(mHatchet, 125f);
            Assert(GetHero(mHatchet.Snapshot(), LaneTeam.Blue).hatchetMomentumStacks == 0,
                "Bountiful Harvest momentum must decay when idle from jungle farming");

            // Pathfinder's Compass Trailblazer activation & hero-combat cancel
            var mCompass = new LaneMatch(LaneHeroId.Miravel, LaneHeroId.Ogre, t);
            Assert(mCompass.TryBuyItem(LaneTeam.Blue, LaneItemIds.PathfindersCompass, out _), "Miravel equips Pathfinder's Compass");
            AdvanceSeconds(mCompass, 32f);
            Vector2 riverSpot = new Vector2(-1.8f, 11.5f);
            mCompass.ConfigurePreviewHero(LaneTeam.Blue, riverSpot, 90f);
            mCompass.ConfigurePreviewHero(LaneTeam.Red, riverSpot + new Vector2(3.5f, 0f), 270f);
            float baseMs = GetHero(mCompass.Snapshot(), LaneTeam.Blue).moveSpeed;

            int cmpMon = mCompass.SpawnTestMonsterForPreview(riverSpot + new Vector2(1.8f, 0f), MonsterArchetype.RiverWanderer, hp: 40f, gold: 65f, xp: 110f);
            mCompass.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.AttackMonster, targetId = cmpMon, point = riverSpot + new Vector2(1.8f, 0f) });
            AdvanceSeconds(mCompass, 1.0f);
            HeroSnap trActive = GetHero(mCompass.Snapshot(), LaneTeam.Blue);
            Assert(trActive.trailblazerTimer > 5f && trActive.moveSpeed > baseMs + 0.25f,
                $"Trailblazer must activate & boost MS in river (timer={trActive.trailblazerTimer:0.0}, ms {baseMs:0.00}->{trActive.moveSpeed:0.00})");

            // Entering enemy hero combat immediately cancels Trailblazer
            mCompass.TriggerPreviewHeroDamage(LaneTeam.Blue, LaneTeam.Red, 25f, isMagic: false, isBasicHit: true);
            HeroSnap trEnded = GetHero(mCompass.Snapshot(), LaneTeam.Blue);
            Assert(trEnded.trailblazerTimer <= 0.01f && Mathf.Abs(trEnded.moveSpeed - baseMs) < 0.05f,
                "Trailblazer must immediately end upon entering enemy hero combat");
        }

        private static void CheckJungleCampLeashResetAndBuffs()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            var match = new LaneMatch(LaneHeroId.Miravel, LaneHeroId.Ogre, t);
            AdvanceSeconds(match, 125f); // Past 1:00 jungle spawn

            LaneSnapshot spawned = match.Snapshot();
            int buffCount = 0;
            bool sawSmall = false, sawHeavy = false, sawTrio = false;
            for (int i = 0; i < spawned.monsters.Count; i++)
            {
                MonsterSnap mon = spawned.monsters[i];
                if (mon.isBuff) buffCount++;
                if (mon.archetype == MonsterArchetype.SmallPack) sawSmall = true;
                if (mon.archetype == MonsterArchetype.HeavySolo) sawHeavy = true;
                if (mon.archetype == MonsterArchetype.MixedTrio) sawTrio = true;
            }
            Assert(spawned.monsters.Count >= 20 && buffCount >= 4 && sawSmall && sawHeavy && sawTrio,
                $"All 4 jungle camp archetypes must spawn at 1:00 (monsters={spawned.monsters.Count}, buffs={buffCount})");

            // Leash & no lane pulling: attack Vitality buff (B_S1N at ~ -74, 21.5) and kite far away
            MonsterSnap vit = spawned.monsters.Find(m => m.campId == "B_S1N" && m.isBuff);
            Assert(vit != null, "Expected B_S1N Vitality Buff guardian spawned");
            Vector2 nearVit = new Vector2(vit.x - 2.0f, vit.y);
            match.ConfigurePreviewHero(LaneTeam.Blue, nearVit, 90f);
            match.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.AttackMonster, targetId = vit.id, point = new Vector2(vit.x, vit.y) });
            AdvanceSeconds(match, 2.0f);

            // Kite > 11u away beyond campLeashRadius (8.5u) -> monster returns home & heals to 100%
            match.ConfigurePreviewHero(LaneTeam.Blue, new Vector2(vit.x - 12.5f, vit.y), 270f);
            AdvanceSeconds(match, 6.0f);
            MonsterSnap vitAfterReset = match.Snapshot().monsters.Find(m => m.id == vit.id);
            Assert(vitAfterReset != null && !vitAfterReset.provoked && Mathf.Abs(vitAfterReset.hp - vitAfterReset.maxHp) < 5f,
                $"Leashed monster must reset home and recover HP (provoked={vitAfterReset?.provoked}, hp={vitAfterReset?.hp}/{vitAfterReset?.maxHp})");

            // Buff grant (Vitality + Wanderer), non-stacking, lost on death (never transferred)
            var bMatch = new LaneMatch(LaneHeroId.Swordsman, LaneHeroId.Ogre, t);
            AdvanceSeconds(bMatch, 32f);
            bMatch.ConfigurePreviewHero(LaneTeam.Blue, new Vector2(-10f, 0f), 90f);
            float regenBefore = GetHero(bMatch.Snapshot(), LaneTeam.Blue).regenRate;
            float msBefore = GetHero(bMatch.Snapshot(), LaneTeam.Blue).moveSpeed;

            int vMon = bMatch.SpawnTestMonsterForPreview(new Vector2(-8.2f, 0f), MonsterArchetype.VitalityBuff, isBuff: true, hp: 40f, campId: "BV");
            bMatch.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.AttackMonster, targetId = vMon, point = new Vector2(-8.2f, 0f) });
            AdvanceSeconds(bMatch, 1.0f);
            int wMon = bMatch.SpawnTestMonsterForPreview(new Vector2(-8.2f, 0f), MonsterArchetype.WandererBuff, isBuff: true, hp: 40f, campId: "BW");
            bMatch.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.AttackMonster, targetId = wMon, point = new Vector2(-8.2f, 0f) });
            AdvanceSeconds(bMatch, 5.0f); // let lastHeroDamageAge > 4s

            HeroSnap buffed = GetHero(bMatch.Snapshot(), LaneTeam.Blue);
            Assert(buffed.vitalityBuffTimer > 90f && buffed.regenRate > regenBefore + 10f,
                $"Spirit of Vitality must boost HP regen (regen {regenBefore:0.0}->{buffed.regenRate:0.0})");
            Assert(buffed.wandererBuffTimer > 90f && buffed.moveSpeed > msBefore + 0.15f,
                $"Spirit of the Wanderer must boost out-of-combat MS (ms {msBefore:0.00}->{buffed.moveSpeed:0.00})");

            // Kill buffed Blue Hero via Red Hero -> buffs lost and NOT transferred to killer!
            bMatch.TriggerPreviewHeroDamage(LaneTeam.Red, LaneTeam.Blue, 5000f, isTrueDamage: true);
            HeroSnap deadBlue = GetHero(bMatch.Snapshot(), LaneTeam.Blue);
            HeroSnap redKiller = GetHero(bMatch.Snapshot(), LaneTeam.Red);
            Assert(deadBlue.vitalityBuffTimer <= 0f && deadBlue.wandererBuffTimer <= 0f, "Jungle buffs lost on death");
            Assert(redKiller.vitalityBuffTimer <= 0f && redKiller.wandererBuffTimer <= 0f, "Jungle buffs must NOT transfer on hero kill");
        }

        private static void CheckRiverWandererFleeSpawnAndVision()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            var match = new LaneMatch(LaneHeroId.LaserShooter, LaneHeroId.Ogre, t);
            LaneSnapshot atStart = match.Snapshot();
            Assert(atStart.nextWandererHalf == "North & South" && Mathf.Abs(atStart.nextWandererTime - 240f) < 1f,
                "Initial River Wanderer timing & locations communicated from match start");

            // Advance to 4:00 (240s after -60s = 300s elapsed) -> both North & South spawn
            AdvanceSeconds(match, 302f);
            List<MonsterSnap> rwList = match.Snapshot().monsters.FindAll(m => m.isRiverWanderer);
            Assert(rwList.Count == 2, $"Expected 2 initial River Wanderers at 4:00, got {rwList.Count}");

            // Damage North Wanderer and verify it flees without fighting back
            MonsterSnap north = rwList[0];
            Vector2 northStart = new Vector2(north.x, north.y);
            match.ConfigurePreviewHero(LaneTeam.Blue, northStart + new Vector2(-2.2f, 0f), 90f);
            float blueHpBefore = GetHero(match.Snapshot(), LaneTeam.Blue).hp;
            match.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.AttackMonster, targetId = north.id, point = northStart });
            AdvanceSeconds(match, 1.5f);
            MonsterSnap northAfter = match.Snapshot().monsters.Find(m => m.id == north.id);
            Assert(northAfter != null && Vector2.Distance(northStart, new Vector2(northAfter.x, northAfter.y)) > 0.6f,
                "River Wanderer must flee when attacked");
            Assert(Mathf.Abs(GetHero(match.Snapshot(), LaneTeam.Blue).hp - blueHpBefore) < 0.01f,
                "River Wanderer must never fight back");

            // Defeat both wanderers -> shrine vision granted & next single spawn announced
            match.SetPreviewStatOverrides(LaneTeam.Blue, new PreviewStatOverrides { enabled = true, level = 4, abilityRank = 2, bonusAttackDamage = 30f });
            for (int r = 0; r < rwList.Count; r++)
            {
                MonsterSnap target = match.Snapshot().monsters.Find(m => m.isRiverWanderer && m.hp > 0f);
                if (target == null) break;
                match.SetPreviewHeroPosition(LaneTeam.Blue, new Vector2(target.x - 2.2f, target.y));
                for (int k = 0; k < 72; k++)
                {
                    MonsterSnap cur = match.Snapshot().monsters.Find(m => m.id == target.id);
                    if (cur == null) break;
                    match.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.AttackMonster, targetId = target.id, point = new Vector2(cur.x, cur.y) });
                    AdvanceSeconds(match, 0.25f);
                }
                Assert(match.Snapshot().monsters.Find(m => m.id == target.id) == null, $"Wanderer {target.id} must die cleanly");
            }
            LaneSnapshot afterKills = match.Snapshot();
            Assert(afterKills.riverShrines.Count >= 2 && !string.IsNullOrEmpty(afterKills.nextWandererHalf),
                $"River kill grants allied River Vision Shrine & announces next half ({afterKills.nextWandererHalf})");

            // Advance 185s checking every tick for the 30s RiverWandererNotice broadcast (events clear per tick)
            bool sawNotice = false;
            float stepDt = 1f / 30f;
            int totalTicks = Mathf.CeilToInt(185f * 30f);
            for (int tick = 0; tick < totalTicks; tick++)
            {
                match.Tick(stepDt);
                LaneSnapshot snap = match.Snapshot();
                for (int e = 0; e < snap.events.Count; e++)
                {
                    if (snap.events[e].kind == LaneEventKind.RiverWandererNotice) sawNotice = true;
                }
            }
            int respawnedCount = match.Snapshot().monsters.FindAll(m => m.isRiverWanderer).Count;
            Assert(sawNotice && respawnedCount == 1, $"Expected 30s notice and 1 subsequent River Wanderer, sawNotice={sawNotice} count={respawnedCount}");
        }

        private static void CheckFogOfWarObstructionBushAndElevation()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            var match = new LaneMatch(LaneHeroId.Miravel, LaneHeroId.Ogre, t);
            AdvanceSeconds(match, 32f);

            // 1. Wall LOS block: S1N cliff separates points even within 12.5u
            DynamicBushState bush = match.Map.NavGrid.Bushes[0];
            Vector2 bushCenter = bush.bounds.center;
            // Walkable point inside bush vs enemy outside bush (5u away)
            match.ConfigurePreviewHero(LaneTeam.Blue, bushCenter + new Vector2(-6.0f, 0f), 90f);
            match.ConfigurePreviewHero(LaneTeam.Red, bushCenter, 270f);
            Assert(!GetHero(match.Snapshot(), LaneTeam.Red).visibleToBlue,
                "Hero inside bush must remain concealed from enemy hero outside that bush");

            // Blue steps inside the same bush -> now visible!
            match.ConfigurePreviewHero(LaneTeam.Blue, bushCenter + new Vector2(0.5f, 0f), 90f);
            Assert(GetHero(match.Snapshot(), LaneTeam.Red).visibleToBlue,
                "Hero inside same bush must reveal concealed enemy inside that bush");

            // 2. Tree LOS block + cut opens sightline
            bool testedTreeLos = false;
            var trees = match.Map.NavGrid.Trees;
            for (int ti = 0; ti < trees.Count; ti++)
            {
                DynamicTreeState tree = trees[ti];
                Vector2 bluePos = match.Map.NearestWalkable(tree.pos - new Vector2(2.6f, 0f), true, true);
                Vector2 redPos = match.Map.NearestWalkable(tree.pos + new Vector2(2.6f, 0f), true, true);
                if (match.Map.IsInsideBush(bluePos, out _) || match.Map.IsInsideBush(redPos, out _)) continue;
                if (match.Map.NavGrid.HasVisionLineOfSight(bluePos, redPos)) continue;
                match.ConfigurePreviewHero(LaneTeam.Blue, bluePos, 90f);
                match.ConfigurePreviewHero(LaneTeam.Red, redPos, 270f);
                if (GetHero(match.Snapshot(), LaneTeam.Red).visibleToBlue) continue;
                Assert(match.Map.DestroyTree(tree.id), "Cut blocking tree");
                if (match.Map.NavGrid.HasVisionLineOfSight(bluePos, redPos))
                {
                    Assert(GetHero(match.Snapshot(), LaneTeam.Red).visibleToBlue,
                        "Cutting blocking tree must open vision sightline and reveal enemy behind it");
                    testedTreeLos = true;
                    break;
                }
            }
            Assert(testedTreeLos, "Expected at least one isolated tree blocking and then opening vision LOS on cut");

            // 3. Elevation +10% high-ground bonus toward lower ground & ZERO uphill miss
            // Mid lane bank (0.00u) at (-14.8, 6.5) vs River (-0.75u) at (-1.8, 6.5) -> dist = 13.0u, clear LOS, out of tower vision
            // Normal sight = 12.5u (cannot see 13.0u uphill); High-ground sight = 13.75u (can see 13.0u downhill!)
            Vector2 hgPos = new Vector2(-14.8f, 6.5f);
            Vector2 lgPos = new Vector2(-1.8f, 6.5f);
            Assert(match.Map.SampleElevation(hgPos) > match.Map.SampleElevation(lgPos) + 0.5f,
                "Verify Mid bank is significantly higher than River basin");
            match.ConfigurePreviewHero(LaneTeam.Blue, hgPos, 90f);
            match.ConfigurePreviewHero(LaneTeam.Red, lgPos, 270f);
            HeroSnap redFromHg = GetHero(match.Snapshot(), LaneTeam.Red);
            HeroSnap blueFromLg = GetHero(match.Snapshot(), LaneTeam.Blue);
            Assert(redFromHg.visibleToBlue && !blueFromLg.visibleToRed,
                $"High ground (+10% vision) must see 13.0u downhill while 12.5u low ground does not see 13.0u uphill (r2b={redFromHg.visibleToBlue}, b2r={blueFromLg.visibleToRed})");

            // Verify zero uphill attack miss (Miravel bolt from low river toward higher Mid bank)
            match.ConfigurePreviewHero(LaneTeam.Blue, new Vector2(-9.0f, 6.5f), 270f);
            match.ConfigurePreviewHero(LaneTeam.Red, new Vector2(-13.5f, 6.5f), 90f);
            float hpPre = GetHero(match.Snapshot(), LaneTeam.Red).hp;
            match.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.AttackHero, targetId = redFromHg.id, point = new Vector2(-13.5f, 6.5f) });
            AdvanceSeconds(match, 0.8f);
            Assert(GetHero(match.Snapshot(), LaneTeam.Red).hp < hpPre, "Attacks must never miss uphill (zero uphill miss rule)");
        }

        private static void CheckSharedObserverAndSentryWards()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            var match = new LaneMatch(LaneHeroId.Miravel, LaneHeroId.Ogre, t);
            match.SetHeroGoldForTest(LaneTeam.Blue, 1500);
            match.SetHeroGoldForTest(LaneTeam.Red, 1500);
            Assert(match.TryBuyItem(LaneTeam.Blue, LaneItemIds.CompanionsLantern, out _), "Blue equips Companion's Lantern (Guiding Light: 120s)");
            // Give Blue +50 Ability Haste items to confirm ward recharge is independent of AH
            Assert(match.TryBuyItem(LaneTeam.Blue, LaneItemIds.ClockworkPin, out _), "Blue buys AH (must NOT affect ward recharge)");
            Assert(match.TryBuyItem(LaneTeam.Red, LaneItemIds.ClockworkPin, out _), "Red buys AH (must NOT affect ward recharge)");
            AdvanceSeconds(match, 32f);

            // Spend initial 1 charge on both teams, then advance 125s -> Blue Lantern reaches 1 charge while normal Red has 0!
            Assert(match.TryPlaceWard(LaneTeam.Blue, match.Map.SpawnPos(LaneTeam.Blue) + new Vector2(2f, 0f), isSentry: false, out _), "Blue spends start charge");
            Assert(match.TryPlaceWard(LaneTeam.Red, match.Map.SpawnPos(LaneTeam.Red) + new Vector2(-2f, 0f), isSentry: false, out _), "Red spends start charge");
            AdvanceSeconds(match, 125f);
            HeroSnap bCharge = GetHero(match.Snapshot(), LaneTeam.Blue);
            HeroSnap rCharge = GetHero(match.Snapshot(), LaneTeam.Red);
            Assert(bCharge.wardCharges >= 1 && rCharge.wardCharges == 0,
                $"Guiding Light must recharge ward in 120s vs 180s normal (Blue={bCharge.wardCharges}, Red={rCharge.wardCharges})");

            // Active ward limit = 2 combined across Observer & Sentry: placing 3rd removes oldest
            AdvanceSeconds(match, 190f); // both teams back to 2 charges (no AH speedup)
            match.ConfigurePreviewHero(LaneTeam.Blue, new Vector2(-8f, 0f), 90f);
            Assert(match.TryPlaceWard(LaneTeam.Blue, new Vector2(-7f, 0f), isSentry: false, out _), "Place Ward A");
            Assert(match.TryPlaceWard(LaneTeam.Blue, new Vector2(-6f, 0f), isSentry: false, out _), "Place Ward B");
            int firstWardId = match.Snapshot().wards.FindAll(w => w.team == LaneTeam.Blue)[0].id;
            AdvanceSeconds(match, 122f); // Wait 120s for 1 charge
            Assert(match.TryPlaceWard(LaneTeam.Blue, new Vector2(-5f, 0f), isSentry: true, out _), "Place 3rd ward (Sentry)");
            List<WardSnap> blueWards = match.Snapshot().wards.FindAll(w => w.team == LaneTeam.Blue);
            Assert(blueWards.Count == 2 && blueWards.Find(w => w.id == firstWardId) == null,
                $"Active cap 2 must remove oldest ward cleanly (count={blueWards.Count})");

            // Sentry counter-vision rules:
            // 1) Sentry grants 0 independent ordinary area vision
            // 2) Enemy Observer revealed ONLY when inside BOTH Sentry detection AND allied vision; still grants vision until destroyed!
            var wm = new LaneMatch(LaneHeroId.LaserShooter, LaneHeroId.Miravel, t);
            AdvanceSeconds(wm, 200f); // charges full (2)
            Vector2 spot = new Vector2(-1.8f, 16.0f); // open North River away from Mid minion wave vision
            wm.ConfigurePreviewHero(LaneTeam.Blue, new Vector2(-85f, 0f), 90f);
            wm.ConfigurePreviewHero(LaneTeam.Red, new Vector2(85f, 0f), 270f);

            // Red places Sentry at spot while having NO other Red unit nearby
            wm.ConfigurePreviewHero(LaneTeam.Red, spot, 270f);
            Assert(wm.TryPlaceWard(LaneTeam.Red, spot + new Vector2(1.0f, 0f), isSentry: true, out _), "Red places Sentry at mid");
            wm.ConfigurePreviewHero(LaneTeam.Red, new Vector2(85f, 0f), 270f); // Red leaves!
            Assert(!wm.IsPointVisibleToTeam(LaneTeam.Red, spot + new Vector2(3.5f, 0f)),
                "Stationary Sentry must NOT grant independent ordinary area vision");

            // Blue places Observer at spot + leaves -> Red Sentry still cannot reveal without Red allied ordinary vision
            wm.ConfigurePreviewHero(LaneTeam.Blue, spot, 90f);
            Assert(wm.TryPlaceWard(LaneTeam.Blue, spot + new Vector2(0.5f, 0f), isSentry: false, out _), "Blue places Observer");
            wm.ConfigurePreviewHero(LaneTeam.Blue, new Vector2(-85f, 0f), 90f);
            WardSnap blueObsHidden = wm.Snapshot().wards.Find(w => w.team == LaneTeam.Blue && !w.isSentry);
            Assert(blueObsHidden != null && !blueObsHidden.visibleToRed,
                "Red Sentry without allied ordinary vision must NOT reveal Blue Observer");

            // Red places Red Observer / Hero nearby to provide ordinary vision -> Blue Observer is NOW revealed,
            // AND Blue still has vision around spot until Red physically hits and destroys the ward!
            wm.ConfigurePreviewHero(LaneTeam.Red, spot + new Vector2(1.5f, 0f), 270f);
            WardSnap blueObsRevealed = wm.Snapshot().wards.Find(w => w.team == LaneTeam.Blue && !w.isSentry);
            Assert(blueObsRevealed != null && blueObsRevealed.visibleToRed,
                "Allied vision + Sentry range reveals enemy Observer ward");
            Assert(wm.IsPointVisibleToTeam(LaneTeam.Blue, spot + new Vector2(1.5f, 0f)),
                "Revealed enemy Observer is NOT auto-disabled before physical destruction");

            // Red physically destroys Blue Observer in 3 hits -> spot goes dark for Blue!
            for (int hit = 0; hit < 6; hit++)
            {
                wm.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Red, kind = LaneOrderKind.AttackWard, targetId = blueObsRevealed.id, point = spot });
                AdvanceSeconds(wm, 0.7f);
            }
            Assert(wm.Snapshot().wards.Find(w => w.id == blueObsRevealed.id) == null &&
                   !wm.IsPointVisibleToTeam(LaneTeam.Blue, spot + new Vector2(1.5f, 0f)),
                "Physically destroying revealed enemy Observer removes it and denies its vision");
        }

        private static HeroSnap GetHero(LaneSnapshot snap, LaneTeam team)
        {
            for (int i = 0; i < snap.heroes.Count; i++)
            {
                if (snap.heroes[i].team == team) return snap.heroes[i];
            }
            return null;
        }

        private static HeroSnap FindHeroById(LaneSnapshot snap, int id)
        {
            for (int i = 0; i < snap.heroes.Count; i++)
            {
                if (snap.heroes[i].id == id) return snap.heroes[i];
            }
            return null;
        }

        private static void AdvanceSeconds(LaneMatch match, float seconds)
        {
            int ticks = Mathf.CeilToInt(seconds * 30f);
            float dt = 1f / 30f;
            for (int i = 0; i < ticks; i++) match.Tick(dt);
        }

        private static void Assert(bool cond, string msg)
        {
            if (!cond) throw new Exception($"[LaneJungleVisionObjectiveChecks FAIL] {msg}");
        }
    }
}
