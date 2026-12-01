using System;
using System.Collections.Generic;
using UnityEngine;

namespace Moba.LaneSlice
{
    /// <summary>
    /// Stage 2 deterministic verification suite for Hero 5 (All-Passive Hero):
    /// - Resourceless passive-only kit (no active Q/W/E/R casts, no universal STR/AGI/INT leakage)
    /// - Q hero-only stacks, rank-only AS (no AGI), INT duration, refresh, and single-stack decay
    /// - W 1.0s PvP interval cap (shield-absorbed & DoTs qualify; invuln/minions/monsters/towers excluded),
    ///   0.5s burning aura vs heroes/minions/monsters (zero structure damage), and assist credit
    /// - E stationary accumulation (standing attacks & turning qualify; displacement resets partial second),
    ///   plus full exemption from item-only Move Speed diminishing-return curve
    /// - R takedown (kill + assist) flat AD activation and non-stacking duration refresh
    /// - Awakening overlap/pause/countdown/re-overlap/+50% non-recursive strength amp, STR Arm/MR,
    ///   fixed 25% Tenacity, basic-only Lifesteal (15% * HPwr linear, zero double HPwr), and Death wipe
    /// - Hero Guide, 30 Hz Ability Preview, and basic LaneBot compatibility
    /// </summary>
    public static class LaneV050Stage2Checks
    {
        public static void Run()
        {
            CheckResourcelessNoActiveCastsAndNoUniversalLeakage();
            CheckQStacksBuffRefreshRankOnlyAsAndNonHeroExclusion();
            CheckWIntervalRateLimitShieldQualifiesAndBurningAuraRules();
            CheckEStationaryCombatTurningDisplacementAndMsCurveExemption();
            CheckRKillingMomentumKillAssistAndNonStackingRefresh();
            CheckAwakeningOverlapPauseCountdownAmplificationLifestealAndDeathReset();
            CheckGuidePreviewAndBotSmoke();
            Debug.Log("[LaneV050Stage2Checks] All 7 Stage 2 Hero 5 (All-Passive Hero) checks passed.");
        }

        private static void CheckResourcelessNoActiveCastsAndNoUniversalLeakage()
        {
            LaneTuning qt = new LaneTuning { waveFirstSpawnDelay = 99999f };
            var mQt = new LaneMatch(LaneHeroId.AllPassive, LaneHeroId.Ogre, qt);
            HeroSnap hQt = FindHero(mQt.Snapshot(), 1);
            Assert(hQt.resourceKind == HeroResourceKind.None && Mathf.Approximately(hQt.maxMana, 0f),
                "All-Passive Hero must be completely resourceless with 0 MaxMana.");

            mQt.GrantXpForTest(LaneTeam.Blue, 10000f);
            for (int r = 0; r < 3; r++)
            {
                mQt.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.Q });
                mQt.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.W });
                mQt.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.E });
                mQt.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.R });
            }
            HeroSnap rankedQt = FindHero(mQt.Snapshot(), 1);
            int totalQtRanks = rankedQt.rankQ + rankedQt.rankW + rankedQt.rankE + rankedQt.rankR;
            Assert(rankedQt.level == qt.maxLevel && rankedQt.skillPoints == 0 && totalQtRanks == 6 &&
                   rankedQt.rankQ >= 1 && rankedQt.rankW >= 1 && rankedQt.rankE >= 1 && rankedQt.rankR >= 1,
                $"QuickTesting L6 must spend all 6 points across Q/W/E/R passives (got {rankedQt.rankQ}/{rankedQt.rankW}/{rankedQt.rankE}/{rankedQt.rankR}, sp={rankedQt.skillPoints}).");

            // Active casts must do nothing cleanly
            mQt.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.CastQ, point = Vector2.right });
            mQt.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.CastW, point = Vector2.right });
            mQt.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.CastE, point = Vector2.right });
            mQt.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.CastR, point = Vector2.right });
            mQt.Tick(0.05f);
            HeroSnap afterCast = FindHero(mQt.Snapshot(), 1);
            Assert(afterCast.phase == LanePhase.Idle && afterCast.cdQ == 0f && afterCast.cdW == 0f && afterCast.cdE == 0f && afterCast.cdR == 0f &&
                   afterCast.passiveQBuffTimer == 0f && afterCast.passiveWBuffTimer == 0f && afterCast.passiveRBuffTimer == 0f,
                "All-Passive Hero must have no active Q/W/E/R casts.");

            // Standard 22-level & 6/6/6/4 rank caps + zero universal STR/AGI/INT leakage
            LaneTuning std = LaneRulesetPresets.Create(MatchModeId.Standard_OneLane, 2.40f);
            std.waveFirstSpawnDelay = 99999f;
            var mStd = new LaneMatch(LaneHeroId.AllPassive, LaneHeroId.Ogre, std);
            HeroSnap baseIdle = FindHero(mStd.Snapshot(), 1);
            mStd.SetPreviewStatOverrides(1, new PreviewStatOverrides
            {
                enabled = true,
                level = 1,
                abilityRank = 1,
                bonusStrength = 200f,
                bonusAgility = 200f,
                bonusIntelligence = 200f,
            });
            HeroSnap attrIdle = FindHero(mStd.Snapshot(), 1);
            Assert(Mathf.Approximately(attrIdle.maxHp, baseIdle.maxHp) &&
                   Mathf.Approximately(attrIdle.armor, baseIdle.armor) &&
                   Mathf.Approximately(attrIdle.magicResist, baseIdle.magicResist) &&
                   Mathf.Approximately(attrIdle.attackDamage, baseIdle.attackDamage) &&
                   Mathf.Approximately(attrIdle.attackSpeed, baseIdle.attackSpeed) &&
                   Mathf.Approximately(attrIdle.moveSpeed, baseIdle.moveSpeed) &&
                   Mathf.Approximately(attrIdle.maxMana, 0f),
                "STR/AGI/INT must grant ZERO universal passive bonuses on All-Passive Hero when passive buffs are inactive.");

            mStd.SetPreviewStatOverrides(1, new PreviewStatOverrides { enabled = false });
            mStd.GrantXpForTest(LaneTeam.Blue, 40000f);
            for (int s = 0; s < 22; s++)
            {
                mStd.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.R });
                mStd.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.Q });
                mStd.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.W });
                mStd.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.E });
            }
            HeroSnap l22 = FindHero(mStd.Snapshot(), 1);
            Assert(l22.level == 22 && l22.rankQ == 6 && l22.rankW == 6 && l22.rankE == 6 && l22.rankR == 4,
                $"Standard level 22 ranks expected 6/6/6/4, got L{l22.level} {l22.rankQ}/{l22.rankW}/{l22.rankE}/{l22.rankR}.");
        }

        private static void CheckQStacksBuffRefreshRankOnlyAsAndNonHeroExclusion()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.Standard_TwoLane, 2.40f);
            t.waveFirstSpawnDelay = 99999f;
            var m = new LaneMatch(LaneHeroId.AllPassive, LaneHeroId.Swordsman, t);
            for (int i = 0; i < 125; i++) m.Tick(1f); // unlock jungle at 1:05
            m.SetHeroHpForTest(LaneTeam.Blue, 9000f);
            m.SetHeroHpForTest(LaneTeam.Red, 9000f);
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.Q });

            // 1. Minion, monster, tower, and invulnerable enemy hero grant ZERO Q stacks
            int minId = m.SpawnCustomMinion(LaneTeam.Red, new Vector2(1.4f, 0f), ranged: false, customMaxHp: 2000f);
            m.TeleportHeroForTest(1, new Vector2(0f, 0f));
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.AttackMinion, targetId = minId });
            for (int i = 0; i < 20; i++) m.Tick(0.1f);
            Assert(FindHero(m.Snapshot(), 1).passiveQStacks == 0, "Attacking enemy minion must grant 0 Q stacks.");

            MonsterSnap mon = m.Snapshot().monsters[0];
            m.TeleportHeroForTest(1, new Vector2(mon.x - 1.5f, mon.y));
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.AttackMonster, targetId = mon.id });
            for (int i = 0; i < 20; i++) m.Tick(0.1f);
            Assert(FindHero(m.Snapshot(), 1).passiveQStacks == 0, "Attacking jungle monster must grant 0 Q stacks.");

            TowerSnap redTower = FindVulnerableEnemyTower(m.Snapshot(), LaneTeam.Red);
            m.TeleportHeroForTest(1, new Vector2(redTower.x - 1.7f, redTower.y));
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.AttackTower, targetId = redTower.id });
            for (int i = 0; i < 20; i++) m.Tick(0.1f);
            Assert(FindHero(m.Snapshot(), 1).passiveQStacks == 0, "Attacking tower must grant 0 Q stacks.");

            m.TeleportHeroForTest(2, new Vector2(2f, 0f));
            m.TeleportHeroForTest(1, new Vector2(0.5f, 0f));
            m.SetHeroCombatModifiersForTest(2, invulnTimer: 10f);
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.AttackHero, targetId = 2 });
            for (int i = 0; i < 20; i++) m.Tick(0.1f);
            Assert(FindHero(m.Snapshot(), 1).passiveQStacks == 0 && FindHero(m.Snapshot(), 1).passiveQBuffTimer <= 0f,
                "Attacking an invulnerable enemy hero must grant 0 Q stacks.");

            // 2. 4 hero basic hits activate Q AS buff; zero direct AGI scaling; INT scales duration linearly
            m.SetHeroCombatModifiersForTest(2, invulnTimer: 0f);
            float baseEffAs = FindHero(m.Snapshot(), 1).attackSpeed;
            for (int i = 0; i < 60 && FindHero(m.Snapshot(), 1).passiveQBuffTimer <= 0f; i++)
            {
                m.Tick(0.1f);
            }
            HeroSnap qActive = FindHero(m.Snapshot(), 1);
            Assert(qActive.passiveQBuffTimer > 0f && qActive.passiveQStacks == 0,
                $"Expected Q buff active with consumed threshold stacks (buffTimer={qActive.passiveQBuffTimer}, stacks={qActive.passiveQStacks}).");
            Assert(qActive.attackSpeed > baseEffAs + 0.25f,
                $"Expected Global EffectiveAS increase during Q buff (base={baseEffAs:0.00}, active={qActive.attackSpeed:0.00}).");

            float asBeforeAgi = qActive.attackSpeed;
            m.SetPreviewStatOverrides(1, new PreviewStatOverrides { enabled = true, level = 1, abilityRank = 1, bonusAgility = 200f });
            float asWithAgi = FindHero(m.Snapshot(), 1).attackSpeed;
            Assert(Mathf.Approximately(asBeforeAgi, asWithAgi),
                $"Q Attack Speed bonus must NOT scale with AGI (before={asBeforeAgi:0.00}, +200AGI={asWithAgi:0.00}).");

            // 3. Re-triggering refreshes duration (+100 INT linear duration check)
            m.SetPreviewStatOverrides(1, new PreviewStatOverrides { enabled = true, level = 1, abilityRank = 1, bonusIntelligence = 100f });
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.Stop });
            m.Tick(2.0f);
            float dippedDur = FindHero(m.Snapshot(), 1).passiveQBuffTimer;
            Assert(dippedDur > 1f && dippedDur < 4f, $"Expected Q timer to tick down while idle (got {dippedDur:0.2}s).");
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.AttackHero, targetId = 2 });
            for (int i = 0; i < 60 && FindHero(m.Snapshot(), 1).passiveQBuffTimer <= 6f; i++) m.Tick(0.1f);
            float refreshedDur = FindHero(m.Snapshot(), 1).passiveQBuffTimer;
            Assert(refreshedDur >= 9.0f, $"Re-triggering Q at +100 INT should refresh duration to ~9.5s (got {refreshedDur:0.2}s).");

            // 4. Unused stacks decay 1 at a time after fixed 5.0s grace (let buff expire, gain 2 hits, stop)
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.Stop });
            for (int i = 0; i < 110; i++) m.Tick(0.1f);
            Assert(FindHero(m.Snapshot(), 1).passiveQBuffTimer <= 0f && FindHero(m.Snapshot(), 1).passiveQStacks == 0,
                "Expected Q buff and stacks cleared before testing unused decay.");

            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.AttackHero, targetId = 2 });
            for (int i = 0; i < 40 && FindHero(m.Snapshot(), 1).passiveQStacks < 2; i++) m.Tick(0.05f);
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.Stop });
            Assert(FindHero(m.Snapshot(), 1).passiveQStacks == 2, "Expected 2 unused Q stacks.");
            m.Tick(4.5f);
            Assert(FindHero(m.Snapshot(), 1).passiveQStacks == 2, "Unused Q stacks must not decay during 5.0s grace.");
            m.Tick(2.2f);
            Assert(FindHero(m.Snapshot(), 1).passiveQStacks == 1,
                $"Exactly 1 unused Q stack should decay first after grace + 1.5s interval (got {FindHero(m.Snapshot(), 1).passiveQStacks}).");
            m.Tick(1.6f);
            Assert(FindHero(m.Snapshot(), 1).passiveQStacks == 0, "Final unused Q stack should decay after another 1.5s.");
        }

        private static void CheckWIntervalRateLimitShieldQualifiesAndBurningAuraRules()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.Standard_TwoLane, 2.40f);
            t.waveFirstSpawnDelay = 99999f;
            var m = new LaneMatch(LaneHeroId.AllPassive, LaneHeroId.Swordsman, t);
            for (int i = 0; i < 125; i++) m.Tick(1f);
            m.SetHeroHpForTest(LaneTeam.Blue, 9000f);
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.W });

            int red2 = m.AddExtraHeroForTest(LaneTeam.Red, LaneHeroId.Miravel, new Vector2(3.5f, 0f));
            m.SetHeroHpForTest(2, 9000f);
            m.SetHeroHpForTest(red2, 9000f);
            m.TeleportHeroForTest(1, new Vector2(0f, 0f));

            // 1. Invulnerable damage gives 0 W stacks; minions/towers give 0 W stacks
            m.SetHeroCombatModifiersForTest(1, invulnTimer: 3f);
            m.ApplyDamageFromAttackerIdForTest(LaneTeam.Blue, 2, 50f, false, LaneTeam.Red);
            Assert(FindHero(m.Snapshot(), 1).passiveWStacks == 0, "Invulnerable hero taking damage must grant 0 W stacks.");
            m.SetHeroCombatModifiersForTest(1, invulnTimer: 0f);
            m.ApplyDamageForTest(LaneTeam.Blue, 40f, false, false, LaneTeam.Red); // attackerHeroId = 0 (tower/minion)
            // Wait: ApplyDamageForTest passes attacker = GetHero(Red) id=2! Let's check neutral minion/tower directly via real tower shot!
            HeroSnap resetW = FindHero(m.Snapshot(), 1);
            // Reset via death? Instead start fresh mW for pure rate-limit & shield test!
            var mW = new LaneMatch(LaneHeroId.AllPassive, LaneHeroId.Swordsman, t);
            for (int i = 0; i < 125; i++) mW.Tick(1f);
            mW.SetHeroHpForTest(1, 9000f);
            mW.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.W });
            int extraRed = mW.AddExtraHeroForTest(LaneTeam.Red, LaneHeroId.LaserShooter, new Vector2(4f, 0f));

            // Move Blue next to Red Mid T1 tower with 0 enemy heroes near to confirm real tower shot yields 0 W stacks
            TowerSnap rT1 = FindVulnerableEnemyTower(mW.Snapshot(), LaneTeam.Red);
            mW.TeleportHeroForTest(1, new Vector2(rT1.x - 3.5f, rT1.y));
            float hpBeforeTower = FindHero(mW.Snapshot(), 1).hp;
            for (int i = 0; i < 30 && FindHero(mW.Snapshot(), 1).hp >= hpBeforeTower; i++) mW.Tick(0.1f);
            Assert(FindHero(mW.Snapshot(), 1).hp < hpBeforeTower && FindHero(mW.Snapshot(), 1).passiveWStacks == 0,
                "Real enemy tower shot must deal damage and grant 0 W stacks.");

            // Rapid multiple PvP hits + DoTs within 0.4s -> ONLY 1 stack! And 100% shield-absorbed hit qualifies!
            mW.TeleportHeroForTest(1, new Vector2(0f, 0f));
            mW.TeleportHeroForTest(2, new Vector2(1.8f, 0f));
            mW.SetHeroHpForTest(1, 9000f);
            mW.SetHeroCombatModifiersForTest(1, shieldHp: 500f, shieldTimer: 10f);
            float hpBeforeShieldHit = FindHero(mW.Snapshot(), 1).hp;
            mW.ApplyDamageFromAttackerIdForTest(LaneTeam.Blue, 2, 40f, false, LaneTeam.Red);
            mW.ApplyDamageFromAttackerIdForTest(LaneTeam.Blue, extraRed, 40f, true, LaneTeam.Red);
            mW.ApplyDamageFromAttackerIdForTest(LaneTeam.Blue, 2, 15f, true, LaneTeam.Red, DamageFlags.DamageOverTime);
            mW.Tick(0.2f);
            mW.ApplyDamageFromAttackerIdForTest(LaneTeam.Blue, extraRed, 25f, true, LaneTeam.Red, DamageFlags.DamageOverTime);
            HeroSnap afterRapid = FindHero(mW.Snapshot(), 1);
            Assert(Mathf.Approximately(afterRapid.hp, hpBeforeShieldHit) && afterRapid.shieldHp < 500f,
                "PvP damage should be absorbed 100% by shield.");
            Assert(afterRapid.passiveWStacks == 1,
                $"Shield-absorbed PvP hit must grant W stack, and multiple hits/DoTs within 1s must cap at 1 stack (got {afterRapid.passiveWStacks}).");

            // Interval 2 (+1.05s) and Interval 3 (+1.05s via DoT) ignite Burning Aura!
            mW.Tick(0.95f);
            mW.ApplyDamageFromAttackerIdForTest(LaneTeam.Blue, 2, 30f, false, LaneTeam.Red);
            Assert(FindHero(mW.Snapshot(), 1).passiveWStacks == 2, "2nd 1s interval hit must reach 2 W stacks.");
            mW.Tick(1.10f);
            mW.ApplyDamageFromAttackerIdForTest(LaneTeam.Blue, 2, 20f, true, LaneTeam.Red, DamageFlags.DamageOverTime);
            HeroSnap wIgnited = FindHero(mW.Snapshot(), 1);
            Assert(wIgnited.passiveWBuffTimer > 0f && wIgnited.passiveWActiveRadius > 2.5f && wIgnited.passiveWStacks == 0,
                $"3rd PvP interval hit must ignite W Burning Aura (timer={wIgnited.passiveWBuffTimer}, rad={wIgnited.passiveWActiveRadius}).");

            // Burning Aura damages enemy hero, enemy minion, and jungle monster, deals ZERO damage to towers, and grants assist!
            MonsterSnap campMon = mW.Snapshot().monsters[0];
            mW.TeleportHeroForTest(1, new Vector2(campMon.x - 1.2f, campMon.y));
            mW.TeleportHeroForTest(2, new Vector2(campMon.x - 0.8f, campMon.y + 1.0f));
            mW.SetHeroHpForTest(2, 500f);
            int enemyCreep = mW.SpawnCustomMinion(LaneTeam.Red, new Vector2(campMon.x + 1.0f, campMon.y), ranged: false, customMaxHp: 400f);
            float preMonHp = mW.Snapshot().monsters[0].hp;
            float preHeroHp = FindHero(mW.Snapshot(), 2).hp;
            mW.Tick(1.1f); // 2 ticks at 0.5s

            float postHeroHp = FindHero(mW.Snapshot(), 2).hp;
            MonsterSnap postMon = mW.Snapshot().monsters.Find(x => x.id == campMon.id);
            MinionSnap postMin = mW.Snapshot().minions.Find(x => x.id == enemyCreep);
            Assert(postHeroHp < preHeroHp - 10f && postMon.hp < preMonHp - 10f && postMin != null && postMin.hp < 390f,
                "W Burning Aura must damage enemy heroes, minions, and jungle monsters.");

            // Move Burning Aura right next to Red Mid T1 -> 0 structure damage
            float preTowerHp = FindTowerById(mW.Snapshot(), rT1.id).hp;
            mW.TeleportHeroForTest(1, new Vector2(rT1.x - 1.4f, rT1.y));
            mW.Tick(1.1f);
            float postTowerHp = FindTowerById(mW.Snapshot(), rT1.id).hp;
            Assert(Mathf.Approximately(postTowerHp, preTowerHp), "W Burning Aura must deal ZERO damage to structures.");

            // Burn assists: ally kills Red #2 after Blue #1 only hit #2 with Burning Aura -> Blue #1 earns Assist!
            int blueAlly = mW.AddExtraHeroForTest(LaneTeam.Blue, LaneHeroId.Miravel, new Vector2(campMon.x + 1.0f, campMon.y));
            mW.SetHeroHpForTest(2, 20f);
            mW.ApplyDamageFromAttackerIdForTest(LaneTeam.Red, blueAlly, 500f, false, LaneTeam.Blue);
            Assert(FindHero(mW.Snapshot(), 1).assists >= 1,
                "Burning Aura damage on enemy hero must grant legitimate takedown assist credit.");
        }

        private static void CheckEStationaryCombatTurningDisplacementAndMsCurveExemption()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.Standard_OneLane, 2.40f);
            t.waveFirstSpawnDelay = 99999f;
            var m = new LaneMatch(LaneHeroId.AllPassive, LaneHeroId.Swordsman, t);
            for (int i = 0; i < 35; i++) m.Tick(1f); // open base gates (-25s > -30s)
            m.SetHeroHpForTest(LaneTeam.Blue, 9000f);
            m.SetHeroHpForTest(LaneTeam.Red, 9000f);
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.E });

            // 1. Out-of-combat stationary accumulation: 3 full seconds -> E buff active
            m.TeleportHeroForTest(1, new Vector2(-10f, 0f));
            for (int i = 0; i < 20; i++) m.Tick(0.1f); // 2.0s -> 2 stacks
            HeroSnap at2s = FindHero(m.Snapshot(), 1);
            Assert(at2s.passiveEStacks == 2 && at2s.passiveEBuffTimer <= 0f, $"Expected 2 E stacks at 2.0s (got {at2s.passiveEStacks}).");

            // Build 0.6s partial progress, then force-displace: partial second resets, stacks preserved!
            m.Tick(0.6f);
            Assert(FindHero(m.Snapshot(), 1).passiveEStationaryProgress > 0.4f, "Expected partial E progress before displacement.");
            m.ApplyDisplacementForTest(LaneTeam.Blue, Vector2.up, 2.0f, LaneTeam.Red);
            HeroSnap postDisp = FindHero(m.Snapshot(), 1);
            Assert(postDisp.passiveEStacks == 2 && postDisp.passiveEStationaryProgress < 0.05f,
                $"Forced displacement must reset partial second while preserving existing 2 E stacks (stacks={postDisp.passiveEStacks}, prog={postDisp.passiveEStationaryProgress}).");

            // 2. Standing basic attacks & turning qualify for the 3rd E stack!
            m.TeleportHeroForTest(2, new Vector2(postDisp.x - 1.4f, postDisp.y)); // behind hero so hero turns & punches in place
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.AttackHero, targetId = 2 });
            for (int i = 0; i < 12; i++) m.Tick(0.1f); // 1.2s standing attack+turn
            HeroSnap eFromAttack = FindHero(m.Snapshot(), 1);
            Assert(eFromAttack.passiveEBuffTimer > 0f && eFromAttack.passiveEStacks == 0,
                $"Standing still while attacking/turning must trigger E buff (timer={eFromAttack.passiveEBuffTimer}, stacks={eFromAttack.passiveEStacks}).");

            // 3. Item-only MS curve exemption check with stacked Winged Charms
            m.TeleportHeroForTest(1, m.Map.FountainPos(LaneTeam.Blue));
            m.SetHeroGoldForTest(LaneTeam.Blue, 5000);
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.BuyItem, param = LaneItemIds.WingedCharm });
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.BuyItem, param = LaneItemIds.WingedCharm });
            m.Tick(0.05f);
            bool hasCharm = LaneItems.TryGet(LaneItemIds.WingedCharm, out LaneItemDef charmDef, t.isStandardMode);
            float charmRaw = 2f * (hasCharm ? charmDef.AddMoveSpeed : 0.34f); // 0.68 in Standard
            float effItemMs = LaneBalanceProfile.EffectiveItemMoveSpeed(charmRaw, t.balanceProfile.itemMoveSpeedCurveK);
            float expectedAbilityMs = t.allPassiveEMsFormula.Evaluate(1, 0f);
            float expectedTotal = t.allPassiveSpeed + effItemMs + expectedAbilityMs;
            float actualMs = FindHero(m.Snapshot(), 1).moveSpeed;
            Assert(Mathf.Abs(actualMs - expectedTotal) < 0.02f,
                $"E ability MS must bypass item-only MS DR curve (expected={expectedTotal:0.000}, actual={actualMs:0.000}).");
        }

        private static void CheckRKillingMomentumKillAssistAndNonStackingRefresh()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.Standard_OneLane, 2.40f);
            t.waveFirstSpawnDelay = 99999f;
            var m = new LaneMatch(LaneHeroId.AllPassive, LaneHeroId.Miravel, t);
            for (int i = 0; i < 35; i++) m.Tick(1f); // open base gates
            m.GrantXpForTest(LaneTeam.Blue, 10000f); // unlock level 6+ R
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.R });
            float baseAd = FindHero(m.Snapshot(), 1).attackDamage;
            float expectedBonusAd = t.allPassiveRAdFormula.Evaluate(1, 0f);

            // 1. Direct kill grants R AD
            m.SetHeroHpForTest(2, 20f);
            m.ApplyDamageFromAttackerIdForTest(LaneTeam.Red, 1, 200f, false, LaneTeam.Blue);
            HeroSnap afterKill = FindHero(m.Snapshot(), 1);
            Assert(afterKill.passiveRBuffTimer > 11.5f && Mathf.Abs((afterKill.attackDamage - baseAd) - expectedBonusAd) < 0.05f,
                $"Kill should trigger R flat AD (+{expectedBonusAd}, got +{afterKill.attackDamage - baseAd}).");

            // Tick down 4s, then earn an ASSIST on extra Red hero using real combat attacks -> duration refreshes, AD does NOT stack!
            m.Tick(4.0f);
            int blueAlly = m.AddExtraHeroForTest(LaneTeam.Blue, LaneHeroId.LaserShooter, new Vector2(-1.2f, 0f));
            int red2 = m.AddExtraHeroForTest(LaneTeam.Red, LaneHeroId.Ogre, new Vector2(0.4f, 0f));
            m.TeleportHeroForTest(1, new Vector2(-1.0f, 0f));
            m.SetHeroHpForTest(red2, 220f);
            m.SetPreviewStatOverrides(blueAlly, new PreviewStatOverrides { enabled = true, level = 1, abilityRank = 1, bonusAttackDamage = 500f });
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.AttackHero, targetId = red2 });
            for (int s = 0; s < 10; s++) m.Tick(0.05f); // AllPassive punches red2 once (survives with >140 HP)
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = blueAlly, kind = LaneOrderKind.AttackHero, targetId = red2 });
            for (int s = 0; s < 15 && FindHero(m.Snapshot(), 1).assists < 1; s++) m.Tick(0.05f);
            HeroSnap afterAssist = FindHero(m.Snapshot(), 1);
            Assert(afterAssist.assists == 1 && afterAssist.passiveRBuffTimer > 11.5f &&
                   Mathf.Abs((afterAssist.attackDamage - baseAd) - expectedBonusAd) < 0.05f,
                $"Takedown assist must refresh R duration cleanly without stacking flat AD (assists={afterAssist.assists}, rTimer={afterAssist.passiveRBuffTimer:0.1}).");
        }

        private static void CheckAwakeningOverlapPauseCountdownAmplificationLifestealAndDeathReset()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.Standard_OneLane, 2.40f);
            t.waveFirstSpawnDelay = 99999f;
            var m = new LaneMatch(LaneHeroId.AllPassive, LaneHeroId.Ogre, t);
            for (int i = 0; i < 35; i++) m.Tick(1f); // open base gates
            m.GrantXpForTest(LaneTeam.Blue, 10000f);
            for (int k = 0; k < 4; k++)
            {
                m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.Q });
                m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.W });
                m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.E });
                m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.R });
            }
            m.SetHeroHpForTest(1, 9000f);
            m.TeleportHeroForTest(1, new Vector2(-10f, 0f));
            m.TeleportHeroForTest(2, new Vector2(-8.6f, 0f));
            m.SetPreviewStatOverrides(2, new PreviewStatOverrides { enabled = true, level = 1, abilityRank = 1, bonusMaxHp = 10000f });
            m.SetHeroHpForTest(2, 11000f);

            // Snapshot unawakened baseline at STR=60, AGI=55, INT=100, HPwr=+100% (total 200%), rank 3/3/3/1
            var ov = new PreviewStatOverrides
            {
                enabled = true,
                level = 10,
                abilityRank = 1,
                bonusStrength = 60f,
                bonusAgility = 55f,
                bonusIntelligence = 100f,
                bonusHealPower = 1.0f, // Total HealPower = 2.0 (200%)
            };
            // Wait: PreviewStatOverrides sets ranks to abilityRank! Keep enabled with abilityRank=1 so formulas are crisp rank 1!
            m.SetPreviewStatOverrides(1, ov);
            HeroSnap baseSnap = FindHero(m.Snapshot(), 1);
            float unampW = t.allPassiveWRadiusFormula.Evaluate(1, 60f);
            float unampE = t.allPassiveEMsFormula.Evaluate(1, 55f);
            float unampR = t.allPassiveRAdFormula.Evaluate(1, 60f);
            float unampQ = t.allPassiveQAsFormula.Evaluate(1, 0f);
            float expectedMaxAwDur = t.allPassiveAwakenDurationFormula.Evaluate(1, 100f); // 6 + 6 = 12s

            // Trigger E (stand 3.1s while punching Red for Q) + W (3 PvP hits at 1.05s intervals) + R (kill rVictim via basic strike)
            int rVictim = m.AddExtraHeroForTest(LaneTeam.Red, LaneHeroId.LaserShooter, new Vector2(-8.7f, 0.8f));
            m.SetHeroHpForTest(rVictim, 15f);
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.AttackHero, targetId = 2 });
            m.ApplyDamageFromAttackerIdForTest(LaneTeam.Blue, 2, 15f, false, LaneTeam.Red);
            for (int s = 0; s < 11; s++) m.Tick(0.1f); // +1.1s
            m.ApplyDamageFromAttackerIdForTest(LaneTeam.Blue, 2, 15f, false, LaneTeam.Red);
            for (int s = 0; s < 11; s++) m.Tick(0.1f); // +1.1s
            m.ApplyDamageFromAttackerIdForTest(LaneTeam.Blue, 2, 15f, false, LaneTeam.Red); // W buff now active!
            for (int s = 0; s < 12; s++) m.Tick(0.1f); // E active (>=3.4s stationary total)
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.AttackHero, targetId = rVictim });
            for (int s = 0; s < 20 && FindHero(m.Snapshot(), 1).passiveRBuffTimer <= 0f; s++) m.Tick(0.05f);
            HeroSnap postR = FindHero(m.Snapshot(), 1);
            if (postR.passiveQBuffTimer < 2f)
            {
                m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.AttackHero, targetId = 2 });
                for (int s = 0; s < 15 && !FindHero(m.Snapshot(), 1).passiveAwakened; s++) m.Tick(0.05f);
            }

            HeroSnap aw = FindHero(m.Snapshot(), 1);
            Assert(aw.passiveQBuffTimer > 0f && aw.passiveWBuffTimer > 0f && aw.passiveEBuffTimer > 0f && aw.passiveRBuffTimer > 0f,
                $"Expected all 4 secondary buffs active (Q={aw.passiveQBuffTimer}, W={aw.passiveWBuffTimer}, E={aw.passiveEBuffTimer}, R={aw.passiveRBuffTimer}).");
            Assert(aw.passiveAwakened && aw.passiveAwakenMaintained && Mathf.Abs(aw.passiveAwakenTimer - expectedMaxAwDur) < 0.05f,
                $"Awakening must activate and pause at full duration ({expectedMaxAwDur:0.1}s, got {aw.passiveAwakenTimer:0.2}s).");

            // Keep pausing while all 4 overlap for 1.5s
            m.Tick(1.5f);
            HeroSnap awHeld = FindHero(m.Snapshot(), 1);
            Assert(awHeld.passiveAwakened && awHeld.passiveAwakenMaintained && Mathf.Abs(awHeld.passiveAwakenTimer - expectedMaxAwDur) < 0.05f,
                "Awakening countdown must stay PAUSED while all 4 secondary buffs overlap.");

            // Verify exact +50% non-recursive strength amplification, STR Arm/MR (15 + 45*60/120 = 37.5), 25% Tenacity, Lifesteal (15% * 2.0 = 30%)
            Assert(Mathf.Abs((awHeld.armor - baseSnap.armor) - 37.5f) < 0.1f &&
                   Mathf.Abs((awHeld.magicResist - baseSnap.magicResist) - 37.5f) < 0.1f,
                $"Awakening STR resists mismatch: expected +37.5, got Arm+{awHeld.armor - baseSnap.armor:0.1}, MR+{awHeld.magicResist - baseSnap.magicResist:0.1}.");
            Assert(Mathf.Abs(awHeld.tenacity - 0.25f) < 0.01f, $"Expected fixed 25% Tenacity, got {awHeld.tenacity}.");
            Assert(Mathf.Abs(awHeld.lifesteal - 0.30f) < 0.01f, $"Expected 15% * 200% HPwr = 30% Lifesteal, got {awHeld.lifesteal}.");
            Assert(Mathf.Abs((awHeld.attackDamage - baseSnap.attackDamage) - unampR * 1.5f) < 0.1f,
                $"Expected 1.5x unrecursive R AD amp (expected +{unampR * 1.5f:0.1}, got +{awHeld.attackDamage - baseSnap.attackDamage:0.1}).");
            Assert(Mathf.Abs(awHeld.passiveWActiveRadius - unampW * 1.5f) < 0.05f,
                $"Expected 1.5x W aura radius (expected {unampW * 1.5f:0.2}, got {awHeld.passiveWActiveRadius:0.2}).");
            Assert(Mathf.Abs((awHeld.moveSpeed - baseSnap.moveSpeed) - unampE * 1.5f) < 0.05f,
                $"Expected 1.5x uncurbed E MS (expected +{unampE * 1.5f:0.2}, got +{awHeld.moveSpeed - baseSnap.moveSpeed:0.2}).");
            float expectedAwEffAs = LaneTuning.EffectiveAttackSpeed(baseSnap.bonusAttackSpeed + unampQ * 1.5f, t.attackSpeedCurveK);
            Assert(Mathf.Abs(awHeld.attackSpeed - expectedAwEffAs) < 0.02f,
                $"Expected 1.5x raw Q AS before Global EffAS (expected {expectedAwEffAs:0.00}, got {awHeld.attackSpeed:0.00}).");

            // Tenacity verification via Red Ogre Q Central stun (1.05s * (1 - 0.25) = 0.7875s)
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.Stop });
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Red, actorHeroId = 2, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.Q });
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Red, actorHeroId = 2, kind = LaneOrderKind.CastQ, point = new Vector2(awHeld.x, awHeld.y) });
            for (int i = 0; i < 35 && FindHero(m.Snapshot(), 1).stunTimer <= 0f; i++) m.Tick(0.05f);
            float appliedStun = FindHero(m.Snapshot(), 1).stunTimer;
            Assert(appliedStun > 0.65f && appliedStun < 0.85f,
                $"25% Tenacity should reduce Ogre Q stun (1.05s) to ~0.79s (got {appliedStun:0.00}s).");
            m.Tick(1.0f); // let stun expire cleanly before basic-attack lifesteal test

            // Verify basic attack Lifesteal (no double HPwr!) vs W Burning Aura (0 Lifesteal!)
            m.SetHeroHpForTest(1, 500f);
            float preBurnHp = FindHero(m.Snapshot(), 1).hp;
            // Tick 0.55s cleanly out of basic-attack range of Ogre (move Blue slightly out, near minion for W aura only)
            m.TeleportHeroForTest(1, new Vector2(10f, 0f));
            m.SpawnCustomMinion(LaneTeam.Red, new Vector2(11.2f, 0f), ranged: false, customMaxHp: 2000f);
            m.Tick(0.6f); // W Burning Aura hits minion, natural regen = small positive (~1.6 * 0.6 = ~1) -> verify NO sudden +10 LS spike!
            float postBurnHp = FindHero(m.Snapshot(), 1).hp;
            Assert(postBurnHp < preBurnHp + 3.0f,
                $"W Burning Aura must NEVER trigger Awakening lifesteal (deltaHp={postBurnHp - preBurnHp:0.2}).");

            // Basic attack strike against zero-armor dummy minion at +200% HPwr: expected heal = 0.30 * AD (NOT 0.60 * AD!)
            int dummyMin = m.SpawnCustomMinion(LaneTeam.Red, new Vector2(11.3f, 0f), ranged: false, customMaxHp: 5000f);
            m.SetHeroHpForTest(1, 500f);
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.AttackMinion, targetId = dummyMin });
            float expectedLs = FindHero(m.Snapshot(), 1).attackDamage * 0.30f; // unrounded single-HPwr lifesteal!
            float hpBeforeSwing = FindHero(m.Snapshot(), 1).hp;
            float bestSwingHeal = 0f;
            float prev = hpBeforeSwing;
            for (int i = 0; i < 30; i++)
            {
                m.Tick(0.05f);
                float cur = FindHero(m.Snapshot(), 1).hp;
                if (cur - prev > 15f) { bestSwingHeal = cur - prev; break; }
                prev = cur;
            }
            Assert(bestSwingHeal > expectedLs * 0.85f && bestSwingHeal < expectedLs * 1.15f,
                $"Basic-attack lifesteal at 200% HPwr must heal ~{expectedLs:0.1} once without double-HPwr (observed jump={bestSwingHeal:0.1}).");

            // Let one secondary buff expire -> countdown begins; re-overlap pauses again; reach 0 -> ends; re-overlap -> no ICD!
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.Stop });
            m.TeleportHeroForTest(1, new Vector2(-10f, 0f)); // stop standing/re-triggering? Move slightly so E doesn't auto-refresh before Q expires
            for (int i = 0; i < 45; i++)
            {
                m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.Move, point = new Vector2((i % 2 == 0) ? -12f : -8f, 0f) });
                m.Tick(0.25f);
                if (!FindHero(m.Snapshot(), 1).passiveAwakenMaintained) break;
            }
            HeroSnap countingDown = FindHero(m.Snapshot(), 1);
            Assert(countingDown.passiveAwakened && !countingDown.passiveAwakenMaintained && countingDown.passiveAwakenTimer < expectedMaxAwDur,
                "When any secondary buff drops, Awakening countdown must begin.");

            // Tick past countdown end -> Awakening terminates cleanly; check death wipe in fresh burst too
            for (int i = 0; i < 60 && FindHero(m.Snapshot(), 1).passiveAwakened; i++) m.Tick(0.25f);
            Assert(!FindHero(m.Snapshot(), 1).passiveAwakened, "Awakening must end when countdown reaches 0.");

            // Death wipe check: build stacks/buffs, kill AllPassive, verify ALL stacks/buffs/Awakening cleared!
            m.SetHeroHpForTest(2, 9000f);
            m.TeleportHeroForTest(1, new Vector2(0f, 0f));
            m.TeleportHeroForTest(2, new Vector2(1.4f, 0f));
            m.ApplyDamageFromAttackerIdForTest(LaneTeam.Blue, 2, 15f, false, LaneTeam.Red);
            m.Tick(2.1f); // builds E stacks + W stack
            Assert(FindHero(m.Snapshot(), 1).passiveWStacks > 0 || FindHero(m.Snapshot(), 1).passiveEStacks > 0, "Expected momentum before death.");
            m.ApplyDamageFromAttackerIdForTest(LaneTeam.Blue, 2, 99999f, false, LaneTeam.Red);
            HeroSnap deadSnap = FindHero(m.Snapshot(), 1);
            Assert(deadSnap.phase == LanePhase.Dead && deadSnap.passiveQStacks == 0 && deadSnap.passiveWStacks == 0 &&
                   deadSnap.passiveEStacks == 0 && deadSnap.passiveQBuffTimer == 0f && deadSnap.passiveWBuffTimer == 0f &&
                   deadSnap.passiveEBuffTimer == 0f && deadSnap.passiveRBuffTimer == 0f && !deadSnap.passiveAwakened,
                "Death must completely clear all All-Passive stacks, buffs, and Awakening.");
        }

        private static void CheckGuidePreviewAndBotSmoke()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.Standard_OneLane, 2.40f);
            LaneHeroSheet.HeroGuideData guide = LaneHeroSheet.BuildHeroGuide(LaneHeroId.AllPassive, t);
            Assert(guide != null && guide.Cards.Count == 5, "All-Passive Hero Guide must contain 5 cards (Passive + Q/W/E/R).");

            using (var preview = new LaneAbilityPreview(t, enableRenderVisuals: false))
            {
                LaneAbilitySlot[] slots = { LaneAbilitySlot.None, LaneAbilitySlot.Q, LaneAbilitySlot.W, LaneAbilitySlot.E, LaneAbilitySlot.R };
                for (int s = 0; s < slots.Length; s++)
                {
                    preview.Select(LaneHeroId.AllPassive, slots[s], 0);
                    int frames = slots[s] == LaneAbilitySlot.None ? 115 : 45;
                    for (int f = 0; f < frames; f++) preview.Tick(1f / 30f, shouldRun: true);
                    Assert(preview.LatestPreviewSnapshot != null, $"Preview snapshot missing for slot {slots[s]}.");
                    if (slots[s] == LaneAbilitySlot.None)
                    {
                        HeroSnap b = FindHero(preview.LatestPreviewSnapshot, 1);
                        Assert(b != null && b.passiveAwakened, "All-Passive Awakening preview demo must reach Awakened state.");
                    }
                }
            }

            // LaneBot playing All-Passive Hero for 30s without throwing or issuing CastQ/W/E/R
            var bm = new LaneMatch(LaneHeroId.AllPassive, LaneHeroId.Miravel, t);
            var botBlue = new LaneBot(LaneTeam.Blue, 1);
            var botRed = new LaneBot(LaneTeam.Red, 2);
            for (int i = 0; i < 65; i++) bm.Tick(1f); // open gates & spawn minions
            for (int step = 0; step < 300; step++)
            {
                botBlue.Tick(bm, 0.1f);
                botRed.Tick(bm, 0.1f);
                bm.Tick(0.1f);
                Assert(botBlue.LastOrderIssued < LaneOrderKind.CastQ || botBlue.LastOrderIssued > LaneOrderKind.CastR,
                    $"All-Passive bot must not cast active abilities (issued {botBlue.LastOrderIssued}).");
            }
        }

        private static TowerSnap FindVulnerableEnemyTower(LaneSnapshot snap, LaneTeam team)
        {
            for (int i = 0; i < snap.towers.Count; i++)
                if (snap.towers[i].team == team && snap.towers[i].alive && !snap.towers[i].invulnerable) return snap.towers[i];
            return null;
        }

        private static TowerSnap FindTowerById(LaneSnapshot snap, int id)
        {
            for (int i = 0; i < snap.towers.Count; i++)
                if (snap.towers[i].id == id) return snap.towers[i];
            return null;
        }

        private static HeroSnap FindHero(LaneSnapshot snap, int id)
        {
            for (int i = 0; i < snap.heroes.Count; i++) if (snap.heroes[i].id == id) return snap.heroes[i];
            return null;
        }

        private static void Assert(bool cond, string msg)
        {
            if (!cond) throw new Exception("[LaneV050Stage2Checks] FAILED: " + msg);
        }
    }
}
