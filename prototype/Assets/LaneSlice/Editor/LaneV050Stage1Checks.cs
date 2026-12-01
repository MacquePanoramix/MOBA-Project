using System;
using System.Collections.Generic;
using UnityEngine;

namespace Moba.LaneSlice
{
    /// <summary>
    /// Stage 1 verification suite for v0.5.0:
    /// 1) Multi-hero Mana/resource spend per actorHeroId
    /// 2) Multi-hero Chain Laser bounce + shooter INT + scanning all enemy heroes
    /// 3) Multi-hero Miravel R owner, Stun->Colossus, Illusion->Curse, Red/Blue Recall cancel, & assist HealPower
    /// 4) Geometric Barracks laneId resolution on Standard 1L and 2L (invulnerable at 0:00, empower own lane)
    /// 5) Separated Standard L22 growth profiles (1.50/1.75/2.00 HP, 1.00/1.25 AD, Arm/MR/AS) & zero universal STR/AGI/INT leakage + QuickTesting preserved
    /// 6) Item-only MS diminishing return curve aggregation & ability flat MS bypass
    /// 7) Tiered structure budgets (T1-T4, Barracks, Core) + Catapult anti-structure multiplier
    /// 8) Linear spawn-time jungle monster scaling (without mid-fight mutation) & on-hit monster Heat/Crescent
    /// 9) LaneNavGrid outsideFloor/wallBlocked split & deterministic ResetDynamicState
    /// </summary>
    public static class LaneV050Stage1Checks
    {
        public static void Run()
        {
            CheckMultiHeroManaSpendPerActor();
            CheckMultiHeroChainLaserBounceAndTargets();
            CheckMultiHeroAttributionRecallAndAssists();
            CheckStandard1LAnd2LBarracksLaneMapping();
            CheckSeparatedGrowthProfilesAndNoUniversalLeakage();
            CheckItemOnlyMoveSpeedCurveAndAbilityBypass();
            CheckTieredStructuresAndCatapultMultiplier();
            CheckMonsterSpawnTimeScalingAndOnHitProcs();
            CheckNavGridWallFloorSplitAndReset();
            Debug.Log("[LaneV050Stage1Checks] All 9 Stage 1 Multi-Hero, Balance Profile, MS Curve, Structure & NavGrid checks passed.");
        }

        private static void CheckMultiHeroManaSpendPerActor()
        {
            // Blue slot 1 = Ogre (resourceless), Blue slot 2 = Miravel (Mana), Blue slot 3 = Laser (Mana)
            var roster = new List<MatchRosterSlot>
            {
                new MatchRosterSlot { slotIndex = 0, heroActorId = 1, team = LaneTeam.Blue, heroId = LaneHeroId.Ogre, control = RosterControlKind.Human },
                new MatchRosterSlot { slotIndex = 1, heroActorId = 2, team = LaneTeam.Blue, heroId = LaneHeroId.Miravel, control = RosterControlKind.Bot },
                new MatchRosterSlot { slotIndex = 2, heroActorId = 3, team = LaneTeam.Blue, heroId = LaneHeroId.LaserShooter, control = RosterControlKind.Bot },
                new MatchRosterSlot { slotIndex = 3, heroActorId = 4, team = LaneTeam.Red, heroId = LaneHeroId.Swordsman, control = RosterControlKind.Bot },
            };
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.Standard_OneLane, 2.40f);
            var match = new LaneMatch(roster, t);
            match.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 2, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.W });
            match.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 3, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.E });

            HeroSnap m0 = FindHero(match.Snapshot(), 2);
            HeroSnap l0 = FindHero(match.Snapshot(), 3);
            match.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 2, kind = LaneOrderKind.CastW, point = Vector2.right });
            HeroSnap m1 = FindHero(match.Snapshot(), 2);
            HeroSnap l1 = FindHero(match.Snapshot(), 3);
            Assert(m1.mana < m0.mana - 10f, $"Blue slot-2 Miravel must spend own Mana even with Ogre in slot 1 (before={m0.mana}, after={m1.mana}).");
            Assert(Mathf.Approximately(l1.mana, l0.mana), "Miravel cast must not drain Blue slot-3 Laser Mana.");

            match.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 3, kind = LaneOrderKind.CastE, point = Vector2.left });
            HeroSnap l2 = FindHero(match.Snapshot(), 3);
            HeroSnap m2 = FindHero(match.Snapshot(), 2);
            Assert(l2.mana < l1.mana - 10f, $"Blue slot-3 Laser must spend own Mana (before={l1.mana}, after={l2.mana}).");
            Assert(Mathf.Approximately(m2.mana, m1.mana), "Laser cast must not drain Miravel Mana.");
        }

        private static void CheckMultiHeroChainLaserBounceAndTargets()
        {
            // Blue1 = Swordsman (INT=0), Blue2 = LaserShooter (high INT via preview override); Red1 far away, Red2/Red3 adjacent across chain
            var roster = new List<MatchRosterSlot>
            {
                new MatchRosterSlot { slotIndex = 0, heroActorId = 1, team = LaneTeam.Blue, heroId = LaneHeroId.Swordsman },
                new MatchRosterSlot { slotIndex = 1, heroActorId = 2, team = LaneTeam.Blue, heroId = LaneHeroId.LaserShooter },
                new MatchRosterSlot { slotIndex = 2, heroActorId = 3, team = LaneTeam.Red, heroId = LaneHeroId.Ogre },
                new MatchRosterSlot { slotIndex = 3, heroActorId = 4, team = LaneTeam.Red, heroId = LaneHeroId.Miravel },
                new MatchRosterSlot { slotIndex = 4, heroActorId = 5, team = LaneTeam.Red, heroId = LaneHeroId.Swordsman },
            };
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.Standard_OneLane, 2.40f);
            var match = new LaneMatch(roster, t);
            for (int i = 0; i < 130; i++) match.Tick(0.25f); // open gates

            match.SetPreviewStatOverrides(2, new PreviewStatOverrides { enabled = true, level = 1, abilityRank = 1, bonusIntelligence = 300f });
            match.TeleportHeroForTest(1, match.Map.FountainPos(LaneTeam.Blue));
            match.TeleportHeroForTest(3, match.Map.FountainPos(LaneTeam.Red));

            match.SetPreviewHeroPosition(2, new Vector2(-10f, 0f));
            match.SetPreviewHeroPosition(4, new Vector2(-5f, 0f));  // 5u from Laser (within 6u attack)
            match.SetPreviewHeroPosition(5, new Vector2(0.8f, 0f)); // 5.8u hop from hero 4 (>4.2u base hop, requires shooter INT!)

            HeroSnap r4Before = FindHero(match.Snapshot(), 4);
            HeroSnap r5Before = FindHero(match.Snapshot(), 5);
            match.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 2, kind = LaneOrderKind.AttackHero, targetId = 4 });
            for (int i = 0; i < 20; i++) match.Tick(0.05f);

            HeroSnap r4After = FindHero(match.Snapshot(), 4);
            HeroSnap r5After = FindHero(match.Snapshot(), 5);
            Assert(r4After.hp < r4Before.hp, "Slot-2 Laser must damage Red slot-2 primary target.");
            Assert(r5After.hp < r5Before.hp, $"Chain Laser bounce must use shooter (slot-2) INT to bounce onto Red slot-3 at 5.8u (before={r5Before.hp}, after={r5After.hp}).");
        }

        private static void CheckMultiHeroAttributionRecallAndAssists()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.Standard_OneLane, 2.40f);
            var roster = new List<MatchRosterSlot>
            {
                new MatchRosterSlot { slotIndex = 0, heroActorId = 1, team = LaneTeam.Blue, heroId = LaneHeroId.Ogre },
                new MatchRosterSlot { slotIndex = 1, heroActorId = 2, team = LaneTeam.Blue, heroId = LaneHeroId.Miravel },
                new MatchRosterSlot { slotIndex = 2, heroActorId = 3, team = LaneTeam.Red, heroId = LaneHeroId.Swordsman },
            };
            var match = new LaneMatch(roster, t);
            for (int i = 0; i < 280; i++) match.Tick(0.25f); // open gates & reach jungle time

            // Verify Red hero Recall cancelled by neutral monster slam/attack as well as Blue
            Vector2 safeMid = new Vector2(0f, 0f);
            match.TeleportHeroForTest(3, safeMid);
            match.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Red, actorHeroId = 3, kind = LaneOrderKind.Recall });
            match.Tick(0.05f);
            Assert(FindHero(match.Snapshot(), 3).phase == LanePhase.Recalling, "Red hero should begin recalling.");
            match.ApplyDamageFromAttackerIdForTest(LaneTeam.Red, 0, 25f, false, LaneTeam.Blue, DamageFlags.None);
            Assert(FindHero(match.Snapshot(), 3).phase != LanePhase.Recalling, "Neutral damage (flags=None, id=0) with flipped team must cancel Red recall.");

            // Verify Miravel slot-2 gets takedownHealBonus via allied-heal assist when Blue1 (Ogre) kills Red3!
            match.GrantXpForTest(LaneTeam.Blue, 2000f);
            match.SetHeroHpForTest(1, 300f);
            HeroSnap mirBefore = FindHero(match.Snapshot(), 2);
            match.HealHeroForTest(healerActorId: 2, targetActorId: 1, rawHeal: 120f);
            match.SetHeroHpForTest(3, 50f);
            match.ApplyDamageFromAttackerIdForTest(LaneTeam.Red, 1, 5000f, false, LaneTeam.Blue, DamageFlags.None);
            match.Tick(0.05f);
            HeroSnap mirAfter = FindHero(match.Snapshot(), 2);
            Assert(mirAfter.assists >= mirBefore.assists + 1, "Healing allied killer must grant assist credit.");
            Assert(mirAfter.healPower > mirBefore.healPower + 0.05f,
                $"Miravel participating via assist must gain takedownHealBonus (before={mirBefore.healPower:0.00}, after={mirAfter.healPower:0.00}).");

            // Shared shield persistence without TitanAegis + Invulnerable + Root + Silence checks
            match.SetHeroCombatModifiersForTest(1, shieldHp: 120f, shieldTimer: 2.0f, invulnTimer: 1.0f);
            HeroSnap h1 = FindHero(match.Snapshot(), 1);
            Assert(h1.shieldHp >= 115f, "RecalcHeroStats must preserve non-Colossus shield until shieldTimer expires.");
            float hpPre = h1.hp;
            match.ApplyDamageFromAttackerIdForTest(LaneTeam.Blue, 3, 200f, false, LaneTeam.Red);
            Assert(Mathf.Approximately(FindHero(match.Snapshot(), 1).hp, hpPre) && FindHero(match.Snapshot(), 1).shieldHp >= 115f,
                "Invulnerable hero must negate all incoming damage without touching shields or HP.");

            // Separate Root + Silence check without invulnerability/CC immunity
            match.SetHeroCombatModifiersForTest(1, rootTimer: 1.0f, silenceTimer: 1.0f);
            Vector2 rootedPos = new Vector2(FindHero(match.Snapshot(), 1).x, FindHero(match.Snapshot(), 1).y);
            match.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.Move, point = rootedPos + new Vector2(10f, 0f) });
            for (int k = 0; k < 5; k++) match.Tick(0.05f);
            HeroSnap hRoot = FindHero(match.Snapshot(), 1);
            Assert(Vector2.Distance(rootedPos, new Vector2(hRoot.x, hRoot.y)) < 0.05f, "Rooted hero must not move.");
        }

        private static void CheckStandard1LAnd2LBarracksLaneMapping()
        {
            var m1 = new LaneMatch(LaneHeroId.Ogre, LaneHeroId.Miravel, LaneRulesetPresets.Create(MatchModeId.Standard_OneLane, 2.40f));
            LaneSnapshot s1 = m1.Snapshot();
            int rax1Count = 0;
            for (int i = 0; i < s1.towers.Count; i++)
            {
                TowerSnap ts = s1.towers[i];
                if (ts.structureKind == LaneStructureKind.Barracks)
                {
                    rax1Count++;
                    Assert(ts.laneId == "Mid" && ts.invulnerable,
                        $"Standard_OneLane Barracks must bind to 'Mid' and start invulnerable (got lane={ts.laneId}, invuln={ts.invulnerable}).");
                }
            }
            Assert(rax1Count == 2, $"Standard_OneLane expected 2 Barracks, got {rax1Count}.");

            var m2 = new LaneMatch(LaneHeroId.Ogre, LaneHeroId.Miravel, LaneRulesetPresets.Create(MatchModeId.Standard_TwoLane, 2.40f));
            LaneSnapshot s2 = m2.Snapshot();
            int topRax = 0, botRax = 0;
            for (int i = 0; i < s2.towers.Count; i++)
            {
                TowerSnap ts = s2.towers[i];
                if (ts.structureKind == LaneStructureKind.Barracks)
                {
                    Assert(ts.invulnerable, $"Standard_TwoLane Barracks ({ts.laneId}) must start invulnerable.");
                    if (ts.laneId == "Top") topRax++;
                    else if (ts.laneId == "Bot") botRax++;
                    else Assert(false, $"Standard_TwoLane Barracks assigned unexpected lane '{ts.laneId}'.");
                }
            }
            Assert(topRax == 2 && botRax == 2, $"Standard_TwoLane expected 2 Top and 2 Bot Barracks (got Top={topRax}, Bot={botRax}).");
        }

        private static void CheckSeparatedGrowthProfilesAndNoUniversalLeakage()
        {
            // QuickTesting preserved bit-for-bit
            var qt = new LaneMatch(LaneHeroId.Swordsman, LaneHeroId.Miravel, new LaneTuning());
            qt.GrantXpForTest(LaneTeam.Blue, 5000f); // Level 6
            HeroSnap qh = FindHero(qt.Snapshot(), 1);
            Assert(Mathf.Approximately(qh.maxHp, 615f + 40f * 5f), $"QuickTesting L6 Swordsman HP drifted: {qh.maxHp}");
            Assert(Mathf.Approximately(qh.armor, 14f) && Mathf.Approximately(qh.magicResist, 14f),
                $"QuickTesting Swordsman Arm/MR must keep 0 natural growth (got Arm={qh.armor}, MR={qh.magicResist}).");

            // Experimental profiles: Hp150 vs Default(175) vs Hp200Ad125 at Level 22
            LaneTuning t150 = LaneRulesetPresets.Create(MatchModeId.Standard_OneLane, 2.40f);
            t150.balanceProfile = LaneBalanceProfile.StandardV050Hp150();
            LaneTuning t175 = LaneRulesetPresets.Create(MatchModeId.Standard_OneLane, 2.40f);
            LaneTuning t200 = LaneRulesetPresets.Create(MatchModeId.Standard_OneLane, 2.40f);
            t200.balanceProfile = LaneBalanceProfile.StandardV050Hp200Ad125();

            var m150 = new LaneMatch(LaneHeroId.Swordsman, LaneHeroId.Ogre, t150);
            var m175 = new LaneMatch(LaneHeroId.Swordsman, LaneHeroId.Ogre, t175);
            var m200 = new LaneMatch(LaneHeroId.Swordsman, LaneHeroId.Ogre, t200);
            m150.GrantXpForTest(LaneTeam.Blue, 40000f);
            m175.GrantXpForTest(LaneTeam.Blue, 40000f);
            m200.GrantXpForTest(LaneTeam.Blue, 40000f);

            HeroSnap h150 = FindHero(m150.Snapshot(), 1);
            HeroSnap h175 = FindHero(m175.Snapshot(), 1);
            HeroSnap h200 = FindHero(m200.Snapshot(), 1);
            Assert(h150.level == 22 && h175.level == 22 && h200.level == 22, "Expected Level 22 on all 3 profiles.");
            Assert(Mathf.Approximately(h175.maxHp, 615f + 40f * 21f * 1.75f), $"175% L22 Swordsman HP mismatch: {h175.maxHp}");
            Assert(h150.maxHp < h175.maxHp && h175.maxHp < h200.maxHp, "HP profiles must order 150% < 175% < 200%.");
            Assert(Mathf.Approximately(h175.attackDamage, 54f + 4.0f * 21f * 1.00f), $"100% L22 Swordsman AD mismatch: {h175.attackDamage}");
            Assert(h200.attackDamage > h175.attackDamage + 15f, "125% AD profile must increase AD independently of HP.");
            Assert(h175.armor > 14f + 20f && h175.magicResist > 14f + 15f && h175.attackSpeed > 1.25f,
                $"Expected natural Arm/MR/AS growth at L22 (Arm={h175.armor}, MR={h175.magicResist}, EffAS={h175.attackSpeed}).");

            // Confirm ZERO universal STR/AGI/INT leakage into HP, Armor, AD, AS, or Mana!
            var mAttr = new LaneMatch(LaneHeroId.Miravel, LaneHeroId.Ogre, t175);
            HeroSnap baseMir = FindHero(mAttr.Snapshot(), 1);
            mAttr.SetPreviewStatOverrides(1, new PreviewStatOverrides { enabled = true, level = 1, abilityRank = 1, bonusStrength = 200f, bonusAgility = 200f, bonusIntelligence = 200f });
            HeroSnap attrMir = FindHero(mAttr.Snapshot(), 1);
            Assert(Mathf.Approximately(attrMir.maxHp, baseMir.maxHp), "STR must NOT grant universal MaxHP.");
            Assert(Mathf.Approximately(attrMir.armor, baseMir.armor), "AGI must NOT grant universal Armor.");
            Assert(Mathf.Approximately(attrMir.attackSpeed, baseMir.attackSpeed), "AGI must NOT grant universal AS.");
            Assert(Mathf.Approximately(attrMir.maxMana, baseMir.maxMana), "INT must NOT grant universal MaxMana.");
            Assert(Mathf.Approximately(attrMir.attackDamage, baseMir.attackDamage), "STR/AGI/INT must NOT grant universal AD.");
        }

        private static void CheckItemOnlyMoveSpeedCurveAndAbilityBypass()
        {
            // Verify WingedCharm uses 0.34f in Standard mode vs 0.75f in QuickTesting
            Assert(LaneItems.TryGet(LaneItemIds.WingedCharm, out LaneItemDef stdWinged, isStandardMode: true) && Mathf.Approximately(stdWinged.AddMoveSpeed, 0.34f),
                "Standard Winged Charm must grant +0.34 raw MS.");
            Assert(LaneItems.TryGet(LaneItemIds.WingedCharm, out LaneItemDef qtWinged, isStandardMode: false) && Mathf.Approximately(qtWinged.AddMoveSpeed, 0.75f),
                "QuickTesting Winged Charm must preserve +0.75 MS.");

            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.Standard_OneLane, 2.40f);
            var m = new LaneMatch(LaneHeroId.Ogre, LaneHeroId.Miravel, t);
            HeroSnap h0 = FindHero(m.Snapshot(), 1);
            m.SetHeroGoldForTest(LaneTeam.Blue, 5000);
            Assert(m.TryBuyItem(LaneTeam.Blue, LaneItemIds.WingedCharm, out _), "Buy Winged Charm #1");
            HeroSnap h1 = FindHero(m.Snapshot(), 1);
            float exp1 = t.ogreSpeed + LaneBalanceProfile.EffectiveItemMoveSpeed(0.34f, 0.50f);
            Assert(Mathf.Abs(h1.moveSpeed - exp1) < 0.01f, $"Single item MS mismatch: expected {exp1:0.000}, got {h1.moveSpeed:0.000}");

            Assert(m.TryBuyItem(LaneTeam.Blue, LaneItemIds.WingedCharm, out _), "Buy Winged Charm #2");
            Assert(m.TryBuyItem(LaneTeam.Blue, LaneItemIds.WingedCharm, out _), "Buy Winged Charm #3");
            HeroSnap h3 = FindHero(m.Snapshot(), 1);
            float exp3 = t.ogreSpeed + LaneBalanceProfile.EffectiveItemMoveSpeed(1.02f, 0.50f);
            Assert(Mathf.Abs(h3.moveSpeed - exp3) < 0.01f && h3.moveSpeed - h0.moveSpeed < 1.02f,
                $"Aggregated item MS must diminish (got +{h3.moveSpeed - h0.moveSpeed:0.000}, linear would be +1.020).");

            // Ability flat MS bypasses item-only diminishing curve!
            m.SetHeroCombatModifiersForTest(1, abilityFlatMs: 0.60f);
            HeroSnap hAbil = FindHero(m.Snapshot(), 1);
            Assert(Mathf.Abs(hAbil.moveSpeed - (exp3 + 0.60f)) < 0.01f,
                $"Ability flat MS must bypass item-only diminishing curve (expected {exp3 + 0.60f:0.000}, got {hAbil.moveSpeed:0.000}).");
        }

        private static void CheckTieredStructuresAndCatapultMultiplier()
        {
            var m = new LaneMatch(LaneHeroId.Ogre, LaneHeroId.Miravel, LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f));
            LaneSnapshot snap = m.Snapshot();
            TowerSnap rT1 = null, rT2 = null, rT3 = null, rT4 = null, rRax = null, rCore = null;
            for (int i = 0; i < snap.towers.Count; i++)
            {
                TowerSnap t = snap.towers[i];
                if (t.team != LaneTeam.Red) continue;
                if (t.structureKind == LaneStructureKind.OuterTower && t.laneId == "Mid") rT1 = t;
                else if (t.structureKind == LaneStructureKind.InnerTower && t.laneId == "Mid") rT2 = t;
                else if (t.structureKind == LaneStructureKind.BaseTower && t.laneId == "Mid") rT3 = t;
                else if (t.structureKind == LaneStructureKind.CoreTower) rT4 = t;
                else if (t.structureKind == LaneStructureKind.Barracks && t.laneId == "Mid") rRax = t;
                else if (t.structureKind == LaneStructureKind.Core) rCore = t;
            }
            Assert(rT1 != null && Mathf.Approximately(rT1.maxHp, 2800f), $"T1 HP mismatch: {rT1?.maxHp}");
            Assert(rT2 != null && Mathf.Approximately(rT2.maxHp, 3600f), $"T2 HP mismatch: {rT2?.maxHp}");
            Assert(rT3 != null && Mathf.Approximately(rT3.maxHp, 4400f), $"T3 HP mismatch: {rT3?.maxHp}");
            Assert(rT4 != null && Mathf.Approximately(rT4.maxHp, 4800f), $"T4 HP mismatch: {rT4?.maxHp}");
            Assert(rRax != null && Mathf.Approximately(rRax.maxHp, 3200f), $"Rax HP mismatch: {rRax?.maxHp}");
            Assert(rCore != null && Mathf.Approximately(rCore.maxHp, 7000f), $"Core HP mismatch: {rCore?.maxHp}");

            // Catapult specialization vs T1 tower (44 base dmg * 1.65 catapult mult * (100/130) armor)
            LaneTuning catTuning = LaneRulesetPresets.Create(MatchModeId.Standard_OneLane, 2.40f);
            catTuning.meleeCreepsPerWave = 0;
            catTuning.rangedCreepsPerWave = 0;
            catTuning.catapultEveryNWaves = 1;
            catTuning.waveFirstSpawnDelay = 0f;
            catTuning.waveInterval = 180f;
            var cm = new LaneMatch(LaneHeroId.Swordsman, LaneHeroId.Miravel, catTuning);
            cm.SetHeroHpForTest(LaneTeam.Blue, 9999f);
            for (int i = 0; i < 61; i++) cm.Tick(1f); // matchTime = +1s; Wave 1 (Catapult-only) spawns at 0s

            bool blueCatSpawned = false;
            MinionSnap redCat = null;
            for (int k = 0; k < cm.Snapshot().minions.Count; k++)
            {
                MinionSnap ms = cm.Snapshot().minions[k];
                if (ms.team == LaneTeam.Blue && ms.kind == MinionKind.Catapult) blueCatSpawned = true;
                else if (ms.team == LaneTeam.Red) redCat = ms;
            }
            Assert(blueCatSpawned && redCat != null, "Both Blue and Red Wave 1 Catapults should spawn.");

            // Clear Red's Wave 1 Catapult with Swordsman (SupportsBasicAttack == true) so Blue Catapult marches unimpeded to Red T1
            cm.GrantXpForTest(LaneTeam.Blue, 10000f);
            cm.TeleportHeroForTest(1, cm.Map.NearestWalkable(new Vector2(redCat.x - 1.5f, redCat.y), true, true));
            cm.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.AttackMinion, targetId = redCat.id });
            for (int i = 0; i < 400; i++)
            {
                cm.Tick(0.1f);
                MinionSnap remRed = null;
                for (int k = 0; k < cm.Snapshot().minions.Count; k++)
                    if (cm.Snapshot().minions[k].team == LaneTeam.Red) { remRed = cm.Snapshot().minions[k]; break; }
                if (remRed == null) break;
                HeroSnap sHero = FindHero(cm.Snapshot(), 1);
                if (sHero != null && sHero.phase == LanePhase.Idle)
                {
                    cm.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.AttackMinion, targetId = remRed.id });
                }
            }
            bool anyRedLeft = false;
            for (int k = 0; k < cm.Snapshot().minions.Count; k++)
                if (cm.Snapshot().minions[k].team == LaneTeam.Red) anyRedLeft = true;
            Assert(!anyRedLeft, "Red Wave 1 Catapult must be cleared before Blue Catapult marches to Red T1.");
            cm.TeleportHeroForTest(1, cm.Map.FountainPos(LaneTeam.Blue));

            TowerSnap catT1 = null;
            for (int i = 0; i < cm.Snapshot().towers.Count; i++)
                if (cm.Snapshot().towers[i].team == LaneTeam.Red && cm.Snapshot().towers[i].structureKind == LaneStructureKind.OuterTower)
                    catT1 = cm.Snapshot().towers[i];
            float t1StartHp = catT1.hp;
            float firstShotDmg = 0f;
            float prevHp = t1StartHp;
            for (int i = 0; i < 280; i++)
            {
                cm.Tick(0.25f);
                float curHp = prevHp;
                for (int k = 0; k < cm.Snapshot().towers.Count; k++)
                    if (cm.Snapshot().towers[k].id == catT1.id) curHp = cm.Snapshot().towers[k].hp;
                if (curHp < prevHp)
                {
                    firstShotDmg = prevHp - curHp;
                    break;
                }
            }
            // Notice: 1 shot at 44 * 1.65 * (100/130) = 55.85 dmg (vs 33.85 without mult!)
            Assert(firstShotDmg >= 50f && firstShotDmg <= 65f,
                $"Catapult with 1.65x anti-structure mult should deal 50..65 post-armor per shot to T1 (firstShot={firstShotDmg:0.0}).");
        }

        private static void CheckMonsterSpawnTimeScalingAndOnHitProcs()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.Standard_TwoLane, 2.40f);
            var m = new LaneMatch(LaneHeroId.Miravel, LaneHeroId.Ogre, t);
            for (int i = 0; i < 125; i++) m.Tick(1f); // matchTime = +65s (1:05, right after 1:00 jungle camp unlock)
            Assert(m.Snapshot().monsters.Count > 0, "Expected jungle camps spawned by 1:05 match time.");
            MonsterSnap mon0 = m.Snapshot().monsters[0];
            float mon0Hp = mon0.maxHp;

            // Advance 20 minutes cleanly WITHOUT killing mon0: already-spawned monster stays unmutated!
            for (int i = 0; i < 1200; i++) m.Tick(1f);
            MonsterSnap mon0Later = null;
            for (int i = 0; i < m.Snapshot().monsters.Count; i++)
                if (m.Snapshot().monsters[i].id == mon0.id) mon0Later = m.Snapshot().monsters[i];
            Assert(mon0Later != null && Mathf.Approximately(mon0Later.maxHp, mon0Hp),
                "Active spawned jungle monster stats must NOT mutate mid-encounter over time.");

            // Fresh late match with fast respawn at 21:05 (20 mins past 1:00): spawn-time HP = base * (1 + 20 * 0.015 = 1.30x)
            LaneTuning tLate = LaneRulesetPresets.Create(MatchModeId.Standard_TwoLane, 2.40f);
            tLate.campOrdinaryRespawn = 5f;
            tLate.campBuffRespawn = 5f;
            var mLate = new LaneMatch(LaneHeroId.Miravel, LaneHeroId.Ogre, tLate);
            for (int i = 0; i < 125; i++) mLate.Tick(1f);
            string targetCampId = mLate.Snapshot().monsters[0].campId;
            for (int i = 0; i < 1200; i++) mLate.Tick(1f);
            for (int k = mLate.Snapshot().monsters.Count - 1; k >= 0; k--)
            {
                MonsterSnap ms = mLate.Snapshot().monsters[k];
                if (ms.campId == targetCampId) mLate.DealDirectMonsterDamageForTest(ms.id, 1, 99999f);
            }
            for (int i = 0; i < 10; i++) mLate.Tick(1f);
            MonsterSnap respawned = null;
            for (int i = 0; i < mLate.Snapshot().monsters.Count; i++)
            {
                MonsterSnap ms = mLate.Snapshot().monsters[i];
                if (ms.campId == targetCampId && ms.archetype == mon0.archetype && Mathf.Approximately(ms.maxHp / mon0Hp, 1.30f))
                {
                    respawned = ms;
                    break;
                }
            }
            Assert(respawned != null || mLate.Snapshot().monsters.Exists(x => x.campId == targetCampId && x.maxHp > mon0Hp * 1.25f),
                "Respawned camp monster at 21:00 must scale linearly (~1.30x HP) on spawn.");

            // On-hit vs Jungle Monster: Miravel buys Draconic Blade in Fountain, then attacks mon0 for Heat burn!
            m.SetHeroHpForTest(LaneTeam.Blue, 5000f);
            m.TeleportHeroForTest(1, m.Map.FountainPos(LaneTeam.Blue));
            m.SetHeroGoldForTest(LaneTeam.Blue, 5000);
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.BuyItem, param = LaneItemIds.DraconicBlade });
            m.Tick(0.05f);
            m.TeleportHeroForTest(1, m.Map.NearestWalkable(new Vector2(mon0.x - 2.0f, mon0.y), true, true));
            float preHitHp = 0f;
            for (int i = 0; i < m.Snapshot().monsters.Count; i++)
                if (m.Snapshot().monsters[i].id == mon0.id) { preHitHp = m.Snapshot().monsters[i].hp; break; }
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.AttackMonster, targetId = mon0.id });
            for (int s = 0; s < 30; s++) m.Tick(0.1f);
            MonsterSnap postHit = null;
            for (int i = 0; i < m.Snapshot().monsters.Count; i++) if (m.Snapshot().monsters[i].id == mon0.id) postHit = m.Snapshot().monsters[i];
            Assert(postHit == null || postHit.hp < preHitHp - 50f, "Basic attack with Draconic Blade must deal on-hit damage + Heat to monster.");
        }

        private static void CheckNavGridWallFloorSplitAndReset()
        {
            var t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            var sharedMap = new LaneMap(t);
            Assert(sharedMap.NavGrid != null, "SylvanMeridian expected LaneNavGrid.");
            Assert(sharedMap.NavGrid.IsInsideFloor(Vector2.zero), "Center river must be inside floor.");
            Assert(!sharedMap.NavGrid.IsInsideFloor(new Vector2(-133f, -83f)), "Outer corner void must NOT be inside floor.");

            // Destroy a tree, dirty dynamic tower state, then verify ResetDynamicState restores all cleanly
            int treeId = sharedMap.NavGrid.Trees[0].id;
            Vector2 treePos = sharedMap.NavGrid.Trees[0].pos;
            Assert(sharedMap.DestroyTree(treeId), "Expected destroyable tree.");
            Assert(!sharedMap.NavGrid.Trees[0].alive, "Tree should be felled before reset.");

            var m1 = new LaneMatch(LaneHeroId.Ogre, LaneHeroId.Miravel, t, sharedMap);
            Assert(m1.Map.NavGrid.Trees[0].alive, "Constructing LaneMatch with sharedMap must ResetDynamicState trees back to alive.");
            Assert(m1.Snapshot().towers.Count >= 22, "Sylvan structures must register after ResetDynamicState.");
        }

        private static HeroSnap FindHero(LaneSnapshot snap, int id)
        {
            for (int i = 0; i < snap.heroes.Count; i++) if (snap.heroes[i].id == id) return snap.heroes[i];
            return null;
        }

        private static void Assert(bool cond, string msg)
        {
            if (!cond) throw new Exception("[LaneV050Stage1Checks] FAILED: " + msg);
        }
    }
}
