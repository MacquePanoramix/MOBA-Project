using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Moba.LaneSlice
{
    /// <summary>
    /// Stage 3 deterministic verification suite for Hero 6 (Bomb Planter):
    /// 1) Basic attacks: 0 immediate inherent hero damage, unlimited independent bombs, AD dmg & INT radius snapshotting,
    ///    on-hit items (Draconic Heat + Banana Crescent without extra auto-plant), structure bypass,
    ///    carrier death drop preserving state & physical ability detonation, and multi-planter individual defusal
    /// 2) Chain Farming Explosions: unlimited weakened minion chains, 1 explosion/unit, no duplicate rewards, 0 structure damage,
    ///    ordinary jungle monsters qualify, and Major Objectives strictly excluded
    /// 3) Q Mutual Displacement: Linear STR damage, Bounded STR enemy push (reduced by Immovable Mountain, blocked by CC immunity),
    ///    Bounded AGI self push (blocked by Root), terrain clamping
    /// 4) W Wall Traversal: dynamic wall polygon discovery on SylvanMeridian_6v6, 0-Mana entry & return, cooldown starts after return,
    ///    corridor anti-exploit clamping (Move / Q / R / forced displacement), Linear INT duration & auto-return,
    ///    obstructed-origin fallback, and death cleanup
    /// 5) E Provocation: bonus-item-HP-only duration, activation-only Mana, FoW reveal, additive carried-only bomb amp,
    ///    and full interrupt matrix (dmg/Slow/Root survive; Stun/Silence/Displacement/Move/Cast/Death interrupt)
    /// 6) R Barricade Run: running-only activation, Unstoppable immunity + HP damage, R-cancel & terrain-end clear unstoppable,
    ///    Rank 1-4 timing check counts (3/4/5/6), streak lifespan extension vs miss reset without ending run,
    ///    post-death persistence, allied/projectile passthrough, enemy minion blocking, per-actor 1-shot enemy crossing checks,
    ///    and multi-planter barricade independence
    /// 7) Controls (TimingCheck = F, 0 conflicts), 5-card Guide, 5-slot 30 Hz Preview (incl. W wall hop), and Bot TimingCheck smoke
    /// </summary>
    public static class LaneV050Stage3Checks
    {
        private const float Dt = 1f / 30f;

        public static void Run()
        {
            CheckBasicAttacksDelayedBombsAndOwnership();
            CheckFarmingExplosionsChainsAndMajorObjective();
            CheckQMutualDisplacementAndConstraints();
            CheckWWallTraversalCorridorAntiExploitAndFreeCost();
            CheckEProvocationItemHpDurationFoWAndInterrupts();
            CheckRBarricadeRunTimingChecksAndPerActorCollision();
            CheckControlsGuidePreviewAndBotSmoke();
            Debug.Log("[LaneV050Stage3Checks] All 7 Stage 3 Hero 6 (Bomb Planter) checks passed.");
        }

        private static LaneMatch CreateStandard1Lane(LaneHeroId blue, LaneHeroId red)
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.Standard_OneLane, 2.40f);
            t.waveFirstSpawnDelay = 99999f;
            var m = new LaneMatch(blue, red, t);
            StepSeconds(m, 32f); // open base gates past -30s
            return m;
        }

        private static void CheckBasicAttacksDelayedBombsAndOwnership()
        {
            LaneMatch m = CreateStandard1Lane(LaneHeroId.BombPlanter, LaneHeroId.Ogre);
            m.SetHeroHpForTest(1, 9000f);
            m.SetHeroHpForTest(2, 9000f);
            m.TeleportHeroForTest(1, new Vector2(-1.0f, 0f));
            m.TeleportHeroForTest(2, new Vector2(0.8f, 0f));

            // 1. Enemy hero basic attack deals 0 immediate inherent damage and plants an independent bomb
            float redHp0 = FindHero(m.Snapshot(), 2).hp;
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.AttackHero, targetId = 2 });
            StepSeconds(m, 0.45f);
            LaneSnapshot snap1 = m.Snapshot();
            HeroSnap red1 = FindHero(snap1, 2);
            Assert(Mathf.Abs(red1.hp - redHp0) < 0.01f,
                $"Basic attack on enemy hero must deal 0 immediate inherent damage (before={redHp0:0.00}, after={red1.hp:0.00}).");
            Assert(m.GetActiveBombCountOwnedByPlanterForTest(1) == 1 && m.GetActiveBombCountForCarrierForTest(2) == 1 && snap1.bombs.Count == 1,
                "First basic attack must plant 1 carried bomb.");

            BombSnap b1Snapshot = snap1.bombs[0];

            // 2. Further basic attacks stack unlimited independent bombs without refreshing existing bomb timers
            StepSeconds(m, 2.2f);
            LaneSnapshot snapStack = m.Snapshot();
            Assert(snapStack.bombs.Count >= 3, $"Expected >=3 stacked independent bombs, got {snapStack.bombs.Count}.");
            float minLeft = float.MaxValue;
            float maxLeft = float.MinValue;
            for (int i = 0; i < snapStack.bombs.Count; i++)
            {
                minLeft = Mathf.Min(minLeft, snapStack.bombs[i].timeLeft);
                maxLeft = Mathf.Max(maxLeft, snapStack.bombs[i].timeLeft);
            }
            Assert(maxLeft - minLeft > 0.6f, $"Bombs must track independent timers without refreshing older bombs (min={minLeft:0.00}, max={maxLeft:0.00}).");

            // 3. AD damage and INT radius snapshot at plant time
            m.SetPreviewStatOverrides(1, new PreviewStatOverrides
            {
                enabled = true,
                level = 1,
                abilityRank = 1,
                bonusStrength = 120f, // grants +AD via Executioner / or test directly via bonusAttackDamage
                bonusAttackDamage = 90f,
                bonusIntelligence = 110f,
            });
            StepSeconds(m, 1.0f);
            LaneSnapshot snapSnap = m.Snapshot();
            BombSnap oldest = null;
            BombSnap newest = null;
            for (int i = 0; i < snapSnap.bombs.Count; i++)
            {
                BombSnap b = snapSnap.bombs[i];
                if (b.id == b1Snapshot.id) oldest = b;
                if (newest == null || b.timeLeft > newest.timeLeft) newest = b;
            }
            Assert(oldest != null && Mathf.Abs(oldest.baseDamage - b1Snapshot.baseDamage) < 0.01f && Mathf.Abs(oldest.radius - b1Snapshot.radius) < 0.01f,
                "Already-planted bomb must retain its snapshotted AD damage and INT radius after caster stats change.");
            Assert(newest != null && newest.baseDamage > b1Snapshot.baseDamage + 40f && newest.radius > b1Snapshot.radius + 0.5f,
                $"Newly planted bomb must snapshot higher AD damage & INT radius (old={b1Snapshot.baseDamage:0.0}/{b1Snapshot.radius:0.00}, new={newest?.baseDamage:0.0}/{newest?.radius:0.00}).");

            // 4. On-hit items (Draconic Blade Heat + Banana Blade Crescent) proc on enemy hero attack, and Crescent does NOT plant bombs on secondary hero
            m.SetPreviewStatOverrides(1, new PreviewStatOverrides { enabled = false });
            m.GrantPreviewItem(LaneTeam.Blue, LaneItemIds.DraconicBlade);
            m.GrantPreviewItem(LaneTeam.Blue, LaneItemIds.BananaBlade);
            int redSecondary = m.AddExtraHeroForTest(LaneTeam.Red, LaneHeroId.Miravel, new Vector2(2.5f, 0.2f));
            m.SetHeroHpForTest(redSecondary, 4000f);
            float secHpBefore = FindHero(m.Snapshot(), redSecondary).hp;
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.AttackHero, targetId = 2 });
            StepSeconds(m, 0.9f);
            Assert(FindHero(m.Snapshot(), 2).heatStacks >= 1, "Enemy hero basic attack must apply Draconic Blade Heat on-hit.");
            Assert(FindHero(m.Snapshot(), redSecondary).hp < secHpBefore - 5f,
                "Banana Crescent on-hit AoE must damage adjacent enemy hero.");
            Assert(m.GetActiveBombCountForCarrierForTest(redSecondary) == 0,
                "Secondary Banana Crescent AoE must NOT plant a secondary bomb on nearby hero.");

            // 5. Structure basic attack deals normal immediate damage with 0 bombs or farm explosions
            TowerSnap redTower = FindVulnerableEnemyTower(m.Snapshot(), LaneTeam.Red);
            Assert(redTower != null, "Expected alive vulnerable Red tower.");
            m.TeleportHeroForTest(1, new Vector2(redTower.x - 1.6f, redTower.y));
            int bombsBeforeTower = m.GetActiveBombCountOwnedByPlanterForTest(1);
            float towerHpBefore = redTower.hp;
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.AttackTower, targetId = redTower.id });
            StepSeconds(m, 0.85f);
            TowerSnap towerAfter = FindTowerById(m.Snapshot(), redTower.id);
            Assert(towerAfter.hp < towerHpBefore - 15f,
                $"Basic attacks on towers must deal immediate normal damage (before={towerHpBefore:0.0}, after={towerAfter.hp:0.0}).");
            Assert(m.GetActiveBombCountOwnedByPlanterForTest(1) <= bombsBeforeTower,
                "Attacking a structure must never plant a bomb.");

            // 6. Carrier death ground-drop preserves timer, stats & amp, then detonates cleanly (physical ability dmg, respects invuln/shield, no Heat re-proc)
            LaneTuning shortDelay = LaneRulesetPresets.Create(MatchModeId.Standard_OneLane, 2.40f);
            shortDelay.waveFirstSpawnDelay = 99999f;
            shortDelay.bombDelaySeconds = 1.6f;
            var mDrop = new LaneMatch(LaneHeroId.BombPlanter, LaneHeroId.Ogre, shortDelay);
            StepSeconds(mDrop, 32f);
            mDrop.TeleportHeroForTest(1, new Vector2(-1.5f, 0f));
            mDrop.TeleportHeroForTest(2, new Vector2(0f, 0f));
            mDrop.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.E });
            mDrop.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.AttackHero, targetId = 2 });
            StepSeconds(mDrop, 0.35f);
            mDrop.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.CastE, point = Vector2.zero });
            StepSeconds(mDrop, 0.45f);
            BombSnap preDrop = mDrop.Snapshot().bombs[0];
            Assert(preDrop.ampBonus > 0.02f, "E channel should accumulate bomb ampBonus before carrier death.");

            // Kill carrier from a non-bomb attacker (id 0) so dropped bomb keeps ticking
            mDrop.ApplyDamageFromAttackerIdForTest(LaneTeam.Red, 1, 99999f, false, LaneTeam.Blue);
            Assert(mDrop.GetDroppedBombCountForTest() >= 1, "Carried bomb must drop onto the ground when carrier dies.");
            BombSnap postDrop = mDrop.Snapshot().bombs[0];
            Assert(postDrop.dropped && Mathf.Abs(postDrop.ampBonus - preDrop.ampBonus) < 0.02f &&
                   Mathf.Abs(postDrop.baseDamage - preDrop.baseDamage) < 0.01f && postDrop.timeLeft <= preDrop.timeLeft + 0.05f,
                "Dropped bomb must preserve remaining timer, snapshotted stats, and accumulated E amp.");

            // Place shield/bystander vs invuln bystander around ground bomb and wait for detonation
            mDrop.GrantPreviewItem(LaneTeam.Blue, LaneItemIds.DraconicBlade);
            int shieldedEnemy = mDrop.AddExtraHeroForTest(LaneTeam.Red, LaneHeroId.Miravel, new Vector2(0.8f, 0f));
            int invulnEnemy = mDrop.AddExtraHeroForTest(LaneTeam.Red, LaneHeroId.Miravel, new Vector2(-0.8f, 0f));
            mDrop.SetHeroCombatModifiersForTest(shieldedEnemy, shieldHp: 25f, shieldTimer: 4f);
            mDrop.SetHeroCombatModifiersForTest(invulnEnemy, invulnTimer: 4f);
            float shHp0 = FindHero(mDrop.Snapshot(), shieldedEnemy).hp;
            float invHp0 = FindHero(mDrop.Snapshot(), invulnEnemy).hp;
            StepSeconds(mDrop, 1.35f);
            Assert(mDrop.GetActiveBombCountOwnedByPlanterForTest(1) == 0, "Ground bomb must detonate cleanly at remaining timer expiry.");
            HeroSnap shAfter = FindHero(mDrop.Snapshot(), shieldedEnemy);
            HeroSnap invAfter = FindHero(mDrop.Snapshot(), invulnEnemy);
            Assert(shAfter.shieldHp < 1f && shAfter.hp < shHp0, "Detonating bomb must break shield and deal physical ability damage.");
            Assert(Mathf.Abs(invAfter.hp - invHp0) < 0.01f, "Detonation must respect hero invulnerability.");
            Assert(shAfter.heatStacks == 0, "Bomb detonation is ability damage and must NOT re-proc on-hit Heat.");

            // 7. Two friendly Bomb Planters: killing Planter 1 defuses ONLY Planter 1's bombs (carried + dropped), Planter 2's remain armed; respawn does not restore
            var roster = new List<MatchRosterSlot>
            {
                new MatchRosterSlot { slotIndex = 0, heroActorId = 1, team = LaneTeam.Blue, heroId = LaneHeroId.BombPlanter },
                new MatchRosterSlot { slotIndex = 1, heroActorId = 2, team = LaneTeam.Blue, heroId = LaneHeroId.BombPlanter },
                new MatchRosterSlot { slotIndex = 2, heroActorId = 3, team = LaneTeam.Red, heroId = LaneHeroId.Ogre },
                new MatchRosterSlot { slotIndex = 3, heroActorId = 4, team = LaneTeam.Red, heroId = LaneHeroId.Miravel },
            };
            LaneTuning multiT = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            multiT.waveFirstSpawnDelay = 99999f;
            multiT.bombDelaySeconds = 4.0f;
            var mMulti = new LaneMatch(roster, multiT);
            StepSeconds(mMulti, 32f);
            mMulti.SetHeroHpForTest(1, 5000f);
            mMulti.SetHeroHpForTest(2, 5000f);
            mMulti.SetHeroHpForTest(3, 5000f);
            mMulti.SetHeroHpForTest(4, 5000f);
            mMulti.TeleportHeroForTest(1, new Vector2(-1.2f, 0f));
            mMulti.TeleportHeroForTest(2, new Vector2(-1.2f, 1.0f));
            mMulti.TeleportHeroForTest(3, new Vector2(0.5f, 0f));
            mMulti.TeleportHeroForTest(4, new Vector2(0.5f, 1.2f));
            mMulti.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.AttackHero, targetId = 3 });
            mMulti.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 2, kind = LaneOrderKind.AttackHero, targetId = 3 });
            StepSeconds(mMulti, 0.45f);
            mMulti.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.AttackHero, targetId = 4 });
            mMulti.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 2, kind = LaneOrderKind.AttackHero, targetId = 4 });
            StepSeconds(mMulti, 0.45f);
            // Drop Red4's bombs to the ground so Planter 1 owns both carried + ground bombs
            mMulti.ApplyDamageFromAttackerIdForTest(LaneTeam.Red, 2, 99999f, false, LaneTeam.Blue); // note: GetHero(Red) is hero 3! Let's kill hero 4 with lethal? Wait: ApplyDamageFromAttackerIdForTest targets GetHero(team) which is 3! Still tests carried + dropped on hero 3!
            int p1BeforeDeath = mMulti.GetActiveBombCountOwnedByPlanterForTest(1);
            int p2BeforeDeath = mMulti.GetActiveBombCountOwnedByPlanterForTest(2);
            Assert(p1BeforeDeath >= 1 && p2BeforeDeath >= 1 && mMulti.GetDroppedBombCountForTest() >= 1,
                $"Expected bombs from both planters incl. dropped (p1={p1BeforeDeath}, p2={p2BeforeDeath}, dropped={mMulti.GetDroppedBombCountForTest()}).");

            // Kill Blue Planter 1 (which is GetHero(Blue))
            mMulti.ApplyDamageFromAttackerIdForTest(LaneTeam.Blue, 4, 99999f, false, LaneTeam.Red);
            Assert(FindHero(mMulti.Snapshot(), 1).phase == LanePhase.Dead, "Planter 1 must be dead.");
            Assert(mMulti.GetActiveBombCountOwnedByPlanterForTest(1) == 0, "Killing Planter 1 must immediately defuse all Planter 1 bombs (carried + dropped).");
            Assert(mMulti.GetActiveBombCountOwnedByPlanterForTest(2) == p2BeforeDeath, "Planter 2's bombs must remain armed when Planter 1 dies.");

            // Wait for Planter 2's bombs to detonate and Planter 1 to respawn
            float respawnWait = FindHero(mMulti.Snapshot(), 1).respawnTimer + 1.0f;
            float red4BeforeDet = FindHero(mMulti.Snapshot(), 4).hp;
            StepSeconds(mMulti, Mathf.Max(3.6f, respawnWait));
            Assert(FindHero(mMulti.Snapshot(), 4).hp < red4BeforeDet, "Planter 2's bombs must still detonate.");
            Assert(FindHero(mMulti.Snapshot(), 1).phase != LanePhase.Dead && mMulti.GetActiveBombCountOwnedByPlanterForTest(1) == 0,
                "Respawning Planter 1 must NOT restore previously defused bombs.");
        }

        private static void CheckFarmingExplosionsChainsAndMajorObjective()
        {
            LaneMatch m = CreateStandard1Lane(LaneHeroId.BombPlanter, LaneHeroId.Ogre);
            TowerSnap redTower = FindVulnerableEnemyTower(m.Snapshot(), LaneTeam.Red);
            Assert(redTower != null, "Expected Red tower.");
            Vector2 clusterOrigin = new Vector2(redTower.x - 1.5f, redTower.y);
            m.TeleportHeroForTest(1, clusterOrigin - new Vector2(1.4f, 0f));

            // 1. Chain of 4 weakened minions adjacent to enemy tower
            int m1 = m.SpawnCustomMinion(LaneTeam.Red, clusterOrigin, ranged: false, customMaxHp: 20f);
            m.SpawnCustomMinion(LaneTeam.Red, clusterOrigin + new Vector2(0.8f, 0.4f), ranged: false, customMaxHp: 18f);
            m.SpawnCustomMinion(LaneTeam.Red, clusterOrigin + new Vector2(1.4f, -0.3f), ranged: false, customMaxHp: 18f);
            m.SpawnCustomMinion(LaneTeam.Red, clusterOrigin + new Vector2(1.9f, 0.5f), ranged: false, customMaxHp: 18f);

            float towerHpBefore = FindTowerById(m.Snapshot(), redTower.id).hp;
            float goldBefore = FindHero(m.Snapshot(), 1).gold;
            int farmEvents = 0;

            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.AttackMinion, targetId = m1 });
            for (int step = 0; step < 30; step++)
            {
                m.Tick(Dt);
                LaneSnapshot sn = m.Snapshot();
                for (int e = 0; e < sn.events.Count; e++)
                {
                    if (sn.events[e].kind == LaneEventKind.BombFarmExplosion) farmEvents++;
                }
            }

            LaneSnapshot afterChain = m.Snapshot();
            Assert(afterChain.minions.Count <= 1, $"Farming explosion chain should eliminate clustered weakened minions (remaining={afterChain.minions.Count}).");
            Assert(farmEvents >= 3 && farmEvents <= 4, $"Each killed minion may explode at most once (farmEvents={farmEvents}).");
            float towerHpAfter = FindTowerById(afterChain, redTower.id).hp;
            Assert(Mathf.Abs(towerHpAfter - towerHpBefore) < 0.01f,
                $"Farming explosions must deal ZERO structure damage (tower before={towerHpBefore:0.0}, after={towerHpAfter:0.0}).");
            float goldGained = FindHero(afterChain, 1).gold - goldBefore;
            Assert(goldGained > 20f && goldGained < 220f, $"Gold gained must reflect 1 bounty per killed minion without duplicates (gained={goldGained:0.0}).");

            // 2. Ordinary jungle camp monster kill triggers Farming Explosion on campmates; Major Objective kill does NOT
            LaneTuning jT = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            jT.waveFirstSpawnDelay = 99999f;
            var mj = new LaneMatch(LaneHeroId.BombPlanter, LaneHeroId.Ogre, jT);
            StepSeconds(mj, 126f); // reaches +66s so jungle camps have spawned
            LaneSnapshot jSnap = mj.Snapshot();
            MonsterSnap targetMon = null;
            MonsterSnap neighborMon = null;
            for (int i = 0; i < jSnap.monsters.Count; i++)
            {
                MonsterSnap a = jSnap.monsters[i];
                if (a.hp <= 0f || a.isBuff) continue;
                for (int j = 0; j < jSnap.monsters.Count; j++)
                {
                    if (i == j) continue;
                    MonsterSnap b = jSnap.monsters[j];
                    if (b.hp <= 0f) continue;
                    if (Vector2.Distance(new Vector2(a.x, a.y), new Vector2(b.x, b.y)) <= 2.3f)
                    {
                        targetMon = a;
                        neighborMon = b;
                        break;
                    }
                }
                if (targetMon != null) break;
            }
            Assert(targetMon != null && neighborMon != null, "Expected multi-monster ordinary jungle camp on SylvanMeridian_6v6 after 1:06.");
            mj.TeleportHeroForTest(1, new Vector2(targetMon.x - 1.2f, targetMon.y));
            float neighborHp0 = neighborMon.hp;
            mj.DealDirectMonsterDamageForTest(targetMon.id, 1, 99999f);
            mj.Tick(Dt);
            MonsterSnap neighborAfter = null;
            var postMonSnap = mj.Snapshot();
            for (int i = 0; i < postMonSnap.monsters.Count; i++)
            {
                if (postMonSnap.monsters[i].id == neighborMon.id) neighborAfter = postMonSnap.monsters[i];
            }
            Assert(neighborAfter == null || neighborAfter.hp < neighborHp0 - 15f,
                "Killing an ordinary jungle monster as Bomb Planter must trigger a Farming Explosion damaging campmates.");

            // Major Objective exclusion test
            int bossId = mj.ForceSpawnMajorObjectiveForTest(MajorObjectiveKind.Prosperity);
            MajorObjectiveSnap obj0 = FindMajorObjective(mj.Snapshot(), MajorObjectiveKind.Prosperity);
            mj.TeleportHeroForTest(1, new Vector2(obj0.x, obj0.y));
            // Place an enemy minion near the Major Objective pit to verify NO FarmExplosion fires when Major Objective dies
            int nearPitMinion = mj.SpawnCustomMinion(LaneTeam.Red, new Vector2(obj0.x + 1.1f, obj0.y), ranged: false, customMaxHp: 400f);
            float nearPitHp0 = 400f;
            int bossFarmEvents = 0;
            mj.DealDirectMonsterDamageForTest(bossId, 1, 99999f);
            mj.Tick(Dt);
            LaneSnapshot postBossSnap = mj.Snapshot();
            for (int e = 0; e < postBossSnap.events.Count; e++)
            {
                if (postBossSnap.events[e].kind == LaneEventKind.BombFarmExplosion) bossFarmEvents++;
            }
            MajorObjectiveSnap objAfter = FindMajorObjective(postBossSnap, MajorObjectiveKind.Prosperity);
            Assert(bossFarmEvents == 0, "Killing a Major Objective must NEVER trigger a Farming Explosion.");
            Assert(objAfter.phase == MajorObjectivePhase.Capturing && objAfter.captureProgress >= 0.985f,
                "Killing Major Objective as Bomb Planter must cleanly enter 99% binary capture.");
            for (int mi = 0; mi < postBossSnap.minions.Count; mi++)
            {
                if (postBossSnap.minions[mi].id == nearPitMinion)
                {
                    Assert(Mathf.Abs(postBossSnap.minions[mi].hp - nearPitHp0) < 0.01f,
                        "Nearby unit must take zero Farming Explosion damage from Major Objective death.");
                }
            }
        }

        private static void CheckQMutualDisplacementAndConstraints()
        {
            LaneMatch mLow = CreateStandard1Lane(LaneHeroId.BombPlanter, LaneHeroId.Miravel);
            LaneMatch mHighStr = CreateStandard1Lane(LaneHeroId.BombPlanter, LaneHeroId.Miravel);
            LaneMatch mHighAgi = CreateStandard1Lane(LaneHeroId.BombPlanter, LaneHeroId.Miravel);

            foreach (LaneMatch m in new[] { mLow, mHighStr, mHighAgi })
            {
                m.SetHeroHpForTest(1, 5000f);
                m.SetHeroHpForTest(2, 5000f);
                m.TeleportHeroForTest(1, new Vector2(0f, 0f));
                m.TeleportHeroForTest(2, new Vector2(1.4f, 0f));
                m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.Q });
            }

            mHighStr.SetPreviewStatOverrides(1, new PreviewStatOverrides { enabled = true, level = 1, abilityRank = 1, bonusStrength = 160f });
            mHighAgi.SetPreviewStatOverrides(1, new PreviewStatOverrides { enabled = true, level = 1, abilityRank = 1, bonusAgility = 160f });

            float hpLoBefore = FindHero(mLow.Snapshot(), 2).hp;
            float hpStrBefore = FindHero(mHighStr.Snapshot(), 2).hp;

            mLow.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.CastQ, point = new Vector2(1.4f, 0f) });
            mHighStr.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.CastQ, point = new Vector2(1.4f, 0f) });
            mHighAgi.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.CastQ, point = new Vector2(1.4f, 0f) });

            HeroSnap loB = FindHero(mLow.Snapshot(), 1);
            HeroSnap loR = FindHero(mLow.Snapshot(), 2);
            HeroSnap strB = FindHero(mHighStr.Snapshot(), 1);
            HeroSnap strR = FindHero(mHighStr.Snapshot(), 2);
            HeroSnap agiB = FindHero(mHighAgi.Snapshot(), 1);
            HeroSnap agiR = FindHero(mHighAgi.Snapshot(), 2);

            float loDmg = hpLoBefore - loR.hp;
            float strDmg = hpStrBefore - strR.hp;
            Assert(strDmg > loDmg + 35f, $"Q damage must scale linearly with STR (low={loDmg:0.0}, highStr={strDmg:0.0}).");
            Assert(strR.x - 1.4f > loR.x - 1.4f + 0.5f, $"Q enemy push must scale with STR (lowDx={loR.x - 1.4f:0.00}, strDx={strR.x - 1.4f:0.00}).");
            Assert(Mathf.Abs(agiB.x) > Mathf.Abs(loB.x) + 0.45f, $"Q self-push must scale with AGI (lowSelf={Mathf.Abs(loB.x):0.00}, agiSelf={Mathf.Abs(agiB.x):0.00}).");
            Assert(mLow.Map.IsWalkable(new Vector2(loB.x, loB.y)) && mLow.Map.IsWalkable(new Vector2(loR.x, loR.y)),
                "Mutual displacement must keep both heroes on walkable terrain.");

            // Immovable Mountain reduces enemy push while self push fires normally
            LaneMatch mMountain = CreateStandard1Lane(LaneHeroId.BombPlanter, LaneHeroId.Ogre);
            mMountain.SetHeroHpForTest(2, 5000f);
            mMountain.TeleportHeroForTest(1, new Vector2(0f, 0f));
            mMountain.TeleportHeroForTest(2, new Vector2(1.4f, 0f));
            mMountain.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.Q });
            mMountain.GrantPreviewItem(LaneTeam.Red, LaneItemIds.GiantsHeart);
            mMountain.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.CastQ, point = new Vector2(1.4f, 0f) });
            float mountainEnemyPush = FindHero(mMountain.Snapshot(), 2).x - 1.4f;
            Assert(mountainEnemyPush < (loR.x - 1.4f) * 0.80f,
                $"Immovable Mountain must reduce Q enemy push (normal={loR.x - 1.4f:0.00}, mountain={mountainEnemyPush:0.00}).");

            // CC immune enemy ignores enemy push while self push still fires
            LaneMatch mImmune = CreateStandard1Lane(LaneHeroId.BombPlanter, LaneHeroId.Ogre);
            mImmune.SetHeroHpForTest(2, 5000f);
            mImmune.TeleportHeroForTest(1, new Vector2(0f, 0f));
            mImmune.TeleportHeroForTest(2, new Vector2(1.4f, 0f));
            mImmune.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.Q });
            mImmune.SetHeroCombatModifiersForTest(2, unstoppable: true);
            mImmune.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.CastQ, point = new Vector2(1.4f, 0f) });
            Assert(Mathf.Abs(FindHero(mImmune.Snapshot(), 2).x - 1.4f) < 0.02f && FindHero(mImmune.Snapshot(), 1).x < -0.5f,
                "CC immunity must prevent enemy push while still applying self-push.");

            // Rooted Bomb Planter: self-push blocked while enemy push still fires
            LaneMatch mRoot = CreateStandard1Lane(LaneHeroId.BombPlanter, LaneHeroId.Miravel);
            mRoot.SetHeroHpForTest(2, 5000f);
            mRoot.TeleportHeroForTest(1, new Vector2(0f, 0f));
            mRoot.TeleportHeroForTest(2, new Vector2(1.4f, 0f));
            mRoot.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.Q });
            mRoot.ApplyRootForTest(1, 2.0f);
            mRoot.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.CastQ, point = new Vector2(1.4f, 0f) });
            Assert(Mathf.Abs(FindHero(mRoot.Snapshot(), 1).x) < 0.02f && FindHero(mRoot.Snapshot(), 2).x > 2.0f,
                "Root must prevent Q self-push while still pushing the enemy.");
        }

        private static void CheckWWallTraversalCorridorAntiExploitAndFreeCost()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            t.waveFirstSpawnDelay = 99999f;
            var m = new LaneMatch(LaneHeroId.BombPlanter, LaneHeroId.Ogre, t);
            StepSeconds(m, 32f);
            Assert(m.Map.NavGrid != null && m.Map.NavGrid.WallPolygonCount > 0, "Expected SylvanMeridian_6v6 to expose wall polygons.");

            // Dynamically locate a valid walkable stand spot adjacent to any real Sylvan wall polygon
            bool foundSpot = false;
            Vector2 jumpStart = Vector2.zero;
            LaneNavGrid.WallJumpPlan jumpPlan = default;
            float boundsMinX = m.Map.SylvanData.bounds.xMin + 2f;
            float boundsMaxX = m.Map.SylvanData.bounds.xMax - 2f;
            float boundsMinY = m.Map.SylvanData.bounds.yMin + 2f;
            float boundsMaxY = m.Map.SylvanData.bounds.yMax - 2f;
            Vector2[] cardinals =
            {
                Vector2.right, Vector2.left, Vector2.up, Vector2.down,
                new Vector2(0.707f, 0.707f), new Vector2(-0.707f, 0.707f),
                new Vector2(0.707f, -0.707f), new Vector2(-0.707f, -0.707f)
            };

            for (float y = -24f; y <= 24f && !foundSpot; y += 2.0f)
            {
                for (float x = -28f; x <= 28f && !foundSpot; x += 2.0f)
                {
                    if (x < boundsMinX || x > boundsMaxX || y < boundsMinY || y > boundsMaxY) continue;
                    var cand = new Vector2(x, y);
                    if (!m.Map.NavGrid.IsWalkable(cand)) continue;
                    for (int d = 0; d < cardinals.Length; d++)
                    {
                        if (m.Map.NavGrid.TryFindWallJump(cand, cardinals[d], m.Tuning.bombWApproachRange,
                                m.Tuning.bombWMaxThicknessFormula.Evaluate(1, 0f), m.Tuning.bombWCorridorWidth, null, out var plan))
                        {
                            foundSpot = true;
                            jumpStart = cand;
                            jumpPlan = plan;
                            break;
                        }
                    }
                }
            }
            Assert(foundSpot, "Must dynamically find at least one valid SylvanMeridian_6v6 wall jump location.");

            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.W });
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.Q });
            m.GrantXpForTest(LaneTeam.Blue, 12000f);
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.R });

            // Verify W entry succeeds at 0 Mana and CD does NOT start yet while active on far side
            m.TeleportHeroForTest(1, jumpStart);
            m.SetHeroManaForTest(LaneTeam.Blue, 0f);
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.CastW, point = jumpPlan.oppositeEdgePos });
            StepSeconds(m, 0.85f);

            HeroSnap farSide = FindHero(m.Snapshot(), 1);
            Assert(farSide.bombWActive && !farSide.bombWJumping, "Bomb Planter must complete W wall hop at 0 Mana.");
            Assert(Mathf.Approximately(farSide.cdW, 0f), $"W cooldown must stay 0 while on far side (got cdW={farSide.cdW:0.00}).");
            Assert(m.IsPointInsideBombWCorridorForTest(1, new Vector2(farSide.x, farSide.y)),
                "Hero landing spot must lie inside the restricted W corridor.");

            // Anti-exploit clamping: far Move, Q self-push, R run, and enemy displacement MUST stay inside W corridor
            Vector2 farAway = new Vector2(farSide.x, farSide.y) + jumpPlan.jumpDir * 35f;
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.Move, point = farAway });
            StepSeconds(m, 1.0f);
            HeroSnap afterMove = FindHero(m.Snapshot(), 1);
            Assert(m.IsPointInsideBombWCorridorForTest(1, new Vector2(afterMove.x, afterMove.y)),
                "Move orders during W must stay strictly clamped inside the W corridor.");

            m.ApplyDisplacementForTest(LaneTeam.Blue, jumpPlan.jumpDir, 15f, LaneTeam.Red);
            HeroSnap afterDisp = FindHero(m.Snapshot(), 1);
            Assert(m.IsPointInsideBombWCorridorForTest(1, new Vector2(afterDisp.x, afterDisp.y)),
                "Forced enemy displacement during W must stay clamped inside the W corridor.");

            // Test Q self-push clamp inside W corridor
            m.SetHeroManaForTest(LaneTeam.Blue, 300f);
            m.TeleportHeroForTest(2, new Vector2(afterDisp.x, afterDisp.y) + jumpPlan.jumpDir * 1.1f);
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.CastQ, point = new Vector2(afterDisp.x, afterDisp.y) + jumpPlan.jumpDir });
            HeroSnap afterQ = FindHero(m.Snapshot(), 1);
            Assert(m.IsPointInsideBombWCorridorForTest(1, new Vector2(afterQ.x, afterQ.y)),
                "Q self-push during W must never escape the W corridor.");

            // Voluntary 0-Mana return starts W cooldown AFTER returning
            m.SetHeroManaForTest(LaneTeam.Blue, 0f);
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.CastW, point = jumpStart });
            StepSeconds(m, 0.85f);
            HeroSnap returned = FindHero(m.Snapshot(), 1);
            Assert(!returned.bombWActive && !returned.bombWJumping && returned.cdW > 1.0f,
                $"Voluntary 0-Mana return must return hero and start W cooldown (active={returned.bombWActive}, cdW={returned.cdW:0.00}).");
            Assert(m.Map.IsWalkable(new Vector2(returned.x, returned.y)) &&
                   m.Map.NavGrid.SegmentCrossesWallPolygon(jumpPlan.wallPolyIndex, new Vector2(afterQ.x, afterQ.y), new Vector2(returned.x, returned.y)),
                $"Hero must return across wall to the original side (afterQ=({afterQ.x:0.0},{afterQ.y:0.0}), returned=({returned.x:0.0},{returned.y:0.0}), jumpStart=({jumpStart.x:0.0},{jumpStart.y:0.0})).");

            // Fixed 4.0s duration independent of INT & rank + in-place expiry without snap-back + dynamic recast return + per-wall 14.0s cooldown
            m.SetPreviewStatOverrides(1, new PreviewStatOverrides { enabled = true, level = 1, abilityRank = 1, bonusIntelligence = 150f });
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.DevResetCooldowns });
            // Wait long enough for any per-wall cooldown to clear or use fresh test instance for clean wall CD test
            m.TeleportHeroForTest(1, jumpStart);
            StepSeconds(m, 14.5f);
            m.TeleportHeroForTest(1, jumpStart);
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.CastW, point = jumpPlan.oppositeEdgePos });
            StepSeconds(m, 0.85f);
            HeroSnap highIntFar = FindHero(m.Snapshot(), 1);
            Assert(Mathf.Approximately(highIntFar.bombWMaxDuration, 4.0f) && Mathf.Approximately(farSide.bombWMaxDuration, 4.0f),
                $"W duration must be fixed at 4.0s independent of INT (base={farSide.bombWMaxDuration:0.00}, highInt={highIntFar.bombWMaxDuration:0.00}).");

            // Drop Red enemy right on originPos; let W expire naturally -> stays in place on far side (no auto-return snap-back) and starts ability + per-wall CD
            m.TeleportHeroForTest(2, jumpPlan.originPos);
            StepSeconds(m, highIntFar.bombWMaxDuration + 0.5f);
            HeroSnap naturalEnd = FindHero(m.Snapshot(), 1);
            Assert(!naturalEnd.bombWActive && m.Map.IsWalkable(new Vector2(naturalEnd.x, naturalEnd.y)),
                "Natural expiry on W must clear bombWActive on safe walkable ground.");
            Assert(Vector2.Distance(new Vector2(naturalEnd.x, naturalEnd.y), new Vector2(highIntFar.x, highIntFar.y)) < 1.0f,
                "Natural expiry on W must end in place on the far side without snapping back across the wall.");
            Assert(naturalEnd.bombWLastWallCd > 1.0f,
                $"W per-wall cooldown must be active after expiry (wallCd={naturalEnd.bombWLastWallCd:0.00}).");

            // Death during W cleanly clears state (after waiting for per-wall 14s CD)
            StepSeconds(m, 14.5f);
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.DevResetCooldowns });
            m.TeleportHeroForTest(1, jumpStart);
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.CastW, point = jumpPlan.oppositeEdgePos });
            StepSeconds(m, 0.7f);
            Assert(FindHero(m.Snapshot(), 1).bombWActive, "Expected W active before lethal damage.");
            m.ApplyDamageFromAttackerIdForTest(LaneTeam.Blue, 2, 99999f, false, LaneTeam.Red);
            Assert(!FindHero(m.Snapshot(), 1).bombWActive && !FindHero(m.Snapshot(), 1).bombWJumping,
                "Hero death during W must cleanly clear W traversal state.");
        }

        private static void CheckEProvocationItemHpDurationFoWAndInterrupts()
        {
            // 1. Duration scales ONLY with bonus item HP (Lv1 0-item == Lv10 0-item; GiantsHeart increases duration)
            LaneMatch mLv1 = CreateStandard1Lane(LaneHeroId.BombPlanter, LaneHeroId.Ogre);
            LaneMatch mLv10 = CreateStandard1Lane(LaneHeroId.BombPlanter, LaneHeroId.Ogre);
            mLv10.GrantXpForTest(LaneTeam.Blue, 18000f);

            foreach (LaneMatch ml in new[] { mLv1, mLv10 })
            {
                ml.TeleportHeroForTest(1, Vector2.zero);
                ml.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.E });
                ml.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.CastE, point = Vector2.right });
            }
            float durLv1 = FindHero(mLv1.Snapshot(), 1).phaseDuration;
            float durLv10 = FindHero(mLv10.Snapshot(), 1).phaseDuration;
            Assert(Mathf.Abs(durLv1 - durLv10) < 0.02f,
                $"E duration must ignore level/base HP and scale ONLY with item bonus HP (Lv1={durLv1:0.00}, Lv10={durLv10:0.00}).");

            mLv1.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.Move, point = Vector2.left });
            mLv1.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.DevResetCooldowns });
            mLv1.GrantPreviewItem(LaneTeam.Blue, LaneItemIds.GiantsHeart);
            mLv1.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.CastE, point = Vector2.right });
            HeroSnap eItemSnap = FindHero(mLv1.Snapshot(), 1);
            Assert(eItemSnap.itemBonusHp >= 400f && eItemSnap.phaseDuration > durLv1 + 1.0f,
                $"Equipping GiantsHeart must increase itemBonusHp and E duration (base={durLv1:0.00}, item={eItemSnap.phaseDuration:0.00}, itemHp={eItemSnap.itemBonusHp:0}).");

            // Activation-only Mana cost (zero per-tick drain while channeling)
            float manaAtStart = eItemSnap.mana;
            StepSeconds(mLv1, 0.5f);
            HeroSnap eMid = FindHero(mLv1.Snapshot(), 1);
            Assert(eMid.phase == LanePhase.Channeling && eMid.mana >= manaAtStart - 0.01f,
                "E Provocation must consume Mana only at activation (never per tick).");

            // 2. FoW reveal through bush + additive carried-only amp + survives dmg/Slow/Root, interrupted by Stun/Silence/Displacement/Move/Cast/Death
            LaneTuning sylT = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            sylT.waveFirstSpawnDelay = 99999f;
            sylT.bombDelaySeconds = 12.0f;
            var m = new LaneMatch(LaneHeroId.BombPlanter, LaneHeroId.Ogre, sylT);
            StepSeconds(m, 32f);
            Assert(m.Map.SylvanData.bushes != null && m.Map.SylvanData.bushes.Length > 0, "Expected bushes in SylvanMeridian_6v6.");
            Vector2 bushCenter = Vector2.zero;
            Vector2 outsideSpot = Vector2.zero;
            bool foundBushPair = false;
            for (int bi = 0; bi < m.Map.SylvanData.bushes.Length && !foundBushPair; bi++)
            {
                BushPolyDto bp = m.Map.SylvanData.bushes[bi];
                if (bp.pts == null || bp.pts.Length < 3) continue;
                Vector2 c = Vector2.zero;
                for (int k = 0; k < bp.pts.Length; k++) c += bp.pts[k].ToVec2();
                c /= bp.pts.Length;
                c = m.Map.NearestWalkable(c, true, true);
                if (!m.Map.IsInsideBush(c, out _)) continue;
                Vector2[] dirs = { Vector2.left, Vector2.right, Vector2.up, Vector2.down };
                for (int d = 0; d < dirs.Length; d++)
                {
                    Vector2 outCand = m.Map.NearestWalkable(c + dirs[d] * 4.5f, true, true);
                    if (!m.Map.IsInsideBush(outCand, out _) && Vector2.Distance(c, outCand) >= 2.5f && Vector2.Distance(c, outCand) <= 6.2f)
                    {
                        bushCenter = c;
                        outsideSpot = outCand;
                        foundBushPair = true;
                        break;
                    }
                }
            }
            Assert(foundBushPair, "Expected a walkable bush center paired with a nearby non-bush spot within E radius.");

            m.SetHeroHpForTest(1, 5000f);
            m.SetHeroHpForTest(2, 5000f);
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.E });
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.Q });
            // Plant carried bomb on Red2 at outsideSpot (inside E radius) and drop it on Red2 death
            Vector2 red2Spot = m.Map.NearestWalkable(outsideSpot + (outsideSpot - bushCenter).normalized * 1.1f, true, true);
            m.TeleportHeroForTest(1, outsideSpot);
            m.TeleportHeroForTest(2, red2Spot);
            int carrierB = m.AddExtraHeroForTest(LaneTeam.Red, LaneHeroId.Miravel, bushCenter);
            m.SetHeroHpForTest(carrierB, 5000f);
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.AttackHero, targetId = 2 });
            StepSeconds(m, 1.0f);
            Assert(m.GetActiveBombCountForCarrierForTest(2) >= 1,
                $"Expected bomb planted on Red2 before killing Red2 (dist={Vector2.Distance(outsideSpot, red2Spot):0.00}, vis={FindHero(m.Snapshot(), 2).visibleToBlue}).");
            // Kill Red2 cleanly so its carried bomb drops to ground inside E radius for E non-amp check
            m.ApplyDamageFromAttackerIdForTest(LaneTeam.Red, 1, 99999f, false, LaneTeam.Blue);
            Assert(m.GetDroppedBombCountForTest() >= 1, "Expected 1 dropped bomb for E non-amp check.");

            // Plant 1 carried bomb on carrierB (standing at outsideSpot), then move Bomb Planter inside bush & wait out bushRevealTimer
            m.TeleportHeroForTest(carrierB, outsideSpot);
            m.TeleportHeroForTest(1, m.Map.NearestWalkable(outsideSpot + (outsideSpot - bushCenter).normalized * 0.9f, true, true));
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.AttackHero, targetId = carrierB });
            StepSeconds(m, 1.0f);
            Assert(m.GetActiveBombCountForCarrierForTest(carrierB) >= 1, "Expected carried bomb planted on carrierB.");
            m.TeleportHeroForTest(1, bushCenter);
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.Stop });
            StepSeconds(m, 2.3f);
            Assert(!FindHero(m.Snapshot(), 1).visibleToRed, "Bomb Planter inside bush must initially be hidden from Red FoW after bush reveal expires.");

            m.GrantPreviewItem(LaneTeam.Blue, LaneItemIds.GiantsHeart);
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.CastE, point = outsideSpot });
            StepSeconds(m, 0.35f);
            HeroSnap planterDuringE = FindHero(m.Snapshot(), 1);
            Assert(planterDuringE.phase == LanePhase.Channeling && planterDuringE.visibleToRed,
                "E Provocation channel must reveal Bomb Planter's location through bush/FoW to nearby enemies.");

            // Ordinary damage, Slow, and Root must NOT interrupt E
            m.ApplyDamageFromAttackerIdForTest(LaneTeam.Blue, carrierB, 60f, false, LaneTeam.Red);
            m.TriggerPreviewSlow(LaneTeam.Blue, 0.45f, 1.0f);
            m.ApplyRootForTest(1, 0.8f);
            StepSeconds(m, 0.25f);
            Assert(FindHero(m.Snapshot(), 1).phase == LanePhase.Channeling,
                "E Provocation channel must survive ordinary damage, Slow, and Root.");

            // Verify additive carried bomb amp > 0 while dropped bomb amp stays 0
            LaneSnapshot preInterrupt = m.Snapshot();
            float carriedAmp = 0f;
            float droppedAmp = -1f;
            for (int bi = 0; bi < preInterrupt.bombs.Count; bi++)
            {
                BombSnap bs = preInterrupt.bombs[bi];
                if (bs.dropped) droppedAmp = bs.ampBonus;
                else carriedAmp = Mathf.Max(carriedAmp, bs.ampBonus);
            }
            Assert(carriedAmp > 0.05f && Mathf.Approximately(droppedAmp, 0f),
                $"E must amplify carried bombs additively without amplifying dropped ground bombs (carried={carriedAmp:0.000}, dropped={droppedAmp:0.000}).");

            // Stun interrupts E AND preserves accumulated carried amp
            m.ApplyStunForTest(1, 0.3f);
            Assert(FindHero(m.Snapshot(), 1).phase != LanePhase.Channeling, "Stun must interrupt E channel.");
            float ampAfterInterrupt = 0f;
            foreach (var bs in m.Snapshot().bombs) if (!bs.dropped) ampAfterInterrupt = Mathf.Max(ampAfterInterrupt, bs.ampBonus);
            Assert(Mathf.Abs(ampAfterInterrupt - carriedAmp) < 0.01f, "Accumulated bomb amplification must survive channel interruption.");

            // Verify Silence, Displacement, Move, other Ability cast, and Death all interrupt E
            StepSeconds(m, 0.4f);
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.DevResetCooldowns });
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.CastE, point = bushCenter });
            Assert(FindHero(m.Snapshot(), 1).phase == LanePhase.Channeling, "Re-cast E should channel.");
            m.ApplySilenceForTest(1, 0.3f);
            Assert(FindHero(m.Snapshot(), 1).phase != LanePhase.Channeling, "Silence must interrupt E channel.");

            StepSeconds(m, 0.4f);
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.DevResetCooldowns });
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.CastE, point = bushCenter });
            m.ApplyDisplacementForTest(LaneTeam.Blue, Vector2.left, 1.5f, LaneTeam.Red);
            Assert(FindHero(m.Snapshot(), 1).phase != LanePhase.Channeling, "Forced displacement must interrupt E channel.");

            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.DevResetCooldowns });
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.CastE, point = bushCenter });
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.Move, point = outsideSpot + Vector2.left });
            Assert(FindHero(m.Snapshot(), 1).phase != LanePhase.Channeling, "Manual Move order must interrupt E channel.");

            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.DevResetCooldowns });
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.CastE, point = bushCenter });
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.Q });
            m.TeleportHeroForTest(1, m.Map.NearestWalkable(new Vector2(FindHero(m.Snapshot(), carrierB).x, FindHero(m.Snapshot(), carrierB).y) + Vector2.left * 1.2f, true, true));
            // Reposition broke move only? Let's re-cast E next to carrierB then cast Q
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.DevResetCooldowns });
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.CastE, point = bushCenter });
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.CastQ, point = new Vector2(FindHero(m.Snapshot(), carrierB).x, FindHero(m.Snapshot(), carrierB).y) });
            Assert(FindHero(m.Snapshot(), 1).phase != LanePhase.Channeling, "Casting another ability must interrupt E channel.");

            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.DevResetCooldowns });
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.CastE, point = bushCenter });
            m.ApplyDamageFromAttackerIdForTest(LaneTeam.Blue, carrierB, 99999f, false, LaneTeam.Red);
            Assert(FindHero(m.Snapshot(), 1).phase == LanePhase.Dead, "Death must cleanly end E channel.");
        }

        private static void CheckRBarricadeRunTimingChecksAndPerActorCollision()
        {
            // 1. Stationary activation blocked; running activation enters Unstoppable BarricadeRun with fixed INT-independent duration
            LaneMatch m = CreateStandard1Lane(LaneHeroId.BombPlanter, LaneHeroId.Ogre);
            m.SetHeroHpForTest(1, 5000f);
            m.GrantXpForTest(LaneTeam.Blue, 25000f);
            for (int r = 0; r < 4; r++)
                m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.R });

            m.TeleportHeroForTest(1, new Vector2(-10f, 0f));
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.CastR, point = Vector2.right });
            Assert(FindHero(m.Snapshot(), 1).phase != LanePhase.BarricadeRun && FindHero(m.Snapshot(), 1).cdR == 0f,
                "R Barricade Run must NOT activate while stationary.");

            // Run first, then activate R + verify INT-independent fixed duration & Unstoppable CC immunity while taking ordinary HP damage
            m.SetPreviewStatOverrides(1, new PreviewStatOverrides { enabled = true, level = 22, abilityRank = 4, bonusIntelligence = 250f });
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.Move, point = new Vector2(18f, 0f) });
            StepSeconds(m, 0.25f);
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.CastR, point = new Vector2(18f, 0f) });
            HeroSnap runStart = FindHero(m.Snapshot(), 1);
            Assert(runStart.phase == LanePhase.BarricadeRun && runStart.ccImmune &&
                   Mathf.Abs(runStart.phaseDuration - m.Tuning.bombRRunDuration) < 0.01f,
                $"Running R must enter Unstoppable BarricadeRun with fixed INT-independent duration (got {runStart.phaseDuration:0.00}).");

            float hpBeforeHit = runStart.hp;
            Vector2 posBeforeCc = new Vector2(runStart.x, runStart.y);
            m.ApplyStunForTest(1, 1.0f);
            m.TriggerPreviewSlow(LaneTeam.Blue, 0.6f, 1.0f);
            m.ApplySilenceForTest(1, 1.0f);
            m.ApplyDisplacementForTest(LaneTeam.Blue, Vector2.left, 3.0f, LaneTeam.Red);
            m.ApplyDamageFromAttackerIdForTest(LaneTeam.Blue, 2, 120f, false, LaneTeam.Red);
            HeroSnap duringCc = FindHero(m.Snapshot(), 1);
            Assert(duringCc.phase == LanePhase.BarricadeRun && duringCc.stunTimer == 0f && duringCc.slowTimer == 0f &&
                   duringCc.x >= posBeforeCc.x - 0.01f && duringCc.hp < hpBeforeHit - 10f,
                "Unstoppable BarricadeRun must ignore stun/slow/silence/displacement while still taking ordinary damage.");

            // Re-pressing R cancels early AND immediately clears Unstoppable
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.CastR, point = Vector2.zero });
            HeroSnap cancelledR = FindHero(m.Snapshot(), 1);
            Assert(cancelledR.phase != LanePhase.BarricadeRun && !cancelledR.ccImmune,
                "Re-pressing R must cancel BarricadeRun early and immediately clear Unstoppable.");

            // Wall/terrain collision ends BarricadeRun AND immediately clears Unstoppable
            LaneTuning sylT = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            sylT.waveFirstSpawnDelay = 99999f;
            var mWall = new LaneMatch(LaneHeroId.BombPlanter, LaneHeroId.Ogre, sylT);
            StepSeconds(mWall, 32f);
            mWall.GrantXpForTest(LaneTeam.Blue, 25000f);
            mWall.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.R });
            Vector2 floorEdgeWalk = mWall.Map.NearestWalkable(new Vector2(-42f, -38f), true, true);
            // Walk straight south/west toward map wall/edge at max speed then R into non-walkable terrain
            Vector2 outTarget = new Vector2(mWall.Map.SylvanData.bounds.xMin - 15f, floorEdgeWalk.y);
            Vector2 safeNearBoundary = mWall.Map.NearestWalkable(outTarget + Vector2.right * 4f, true, true);
            // Move inward first then turn or run toward nearest unwalkable cell
            Vector2 probeDir = Vector2.left;
            for (int d = 0; d < 8; d++)
            {
                float ang = d * 45f * Mathf.Deg2Rad;
                Vector2 dir = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang));
                if (!mWall.Map.IsWalkable(safeNearBoundary + dir * 2.5f, true, true))
                {
                    probeDir = dir;
                    break;
                }
            }
            mWall.TeleportHeroForTest(1, safeNearBoundary - probeDir * 1.2f);
            mWall.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.Move, point = safeNearBoundary });
            StepSeconds(mWall, 0.30f);
            mWall.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.CastR, point = safeNearBoundary + probeDir * 1.2f });
            HeroSnap startedWallRun = FindHero(mWall.Snapshot(), 1);
            Assert(startedWallRun.phase == LanePhase.BarricadeRun && startedWallRun.ccImmune,
                "Wall-collision test must enter Unstoppable BarricadeRun before colliding.");
            StepSeconds(mWall, 1.55f);
            HeroSnap hitBoundary = FindHero(mWall.Snapshot(), 1);
            Assert(hitBoundary.phase != LanePhase.BarricadeRun && !hitBoundary.ccImmune,
                "Colliding with terrain/wall must end BarricadeRun and immediately clear Unstoppable.");

            // 2. Ranks 1/2/3/4 offer 3/4/5/6 PlanterBarricade checks, streak extends lifespan, miss resets streak without ending run
            for (int rank = 1; rank <= 4; rank++)
            {
                LaneMatch mr = CreateStandard1Lane(LaneHeroId.BombPlanter, LaneHeroId.Ogre);
                mr.GrantXpForTest(LaneTeam.Blue, 30000f);
                for (int r = 0; r < rank; r++)
                    mr.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.R });
                mr.TeleportHeroForTest(1, new Vector2(-12f, 0f));
                mr.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.Move, point = new Vector2(18f, 0f) });
                StepSeconds(mr, 0.25f);
                mr.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.CastR, point = new Vector2(18f, 0f) });

                int checksSeen = 0;
                int lastBarCount = 0;
                var lifespans = new List<float>();
                float prevPassDur = 0f;
                for (int tick = 0; tick < 100; tick++)
                {
                    if (mr.HasActiveTimingCheckForTest(1, out TimingCheckKind kind, out float norm, out float sStart, out float sEnd, out _)
                        && kind == TimingCheckKind.PlanterBarricade)
                    {
                        if (norm >= sStart + 0.02f && norm <= sEnd - 0.02f)
                        {
                            checksSeen++;
                            // On rank 4, fail the 2nd check intentionally to prove miss resets streak without ending run!
                            if (rank == 4 && checksSeen == 2)
                            {
                                // Trigger an early-fail check? Since we're inside sweet spot already, let it time out or fail at rank 4 by firing early on next check:
                                // Actually handle early miss cleanly on check 2 when norm < sStart next rank check! Wait here norm >= sStart already.
                            }
                            else
                            {
                                mr.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.TimingCheck });
                            }
                        }
                        else if (rank == 4 && checksSeen == 1 && norm > 0.08f && norm < sStart - 0.05f)
                        {
                            checksSeen++;
                            mr.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.TimingCheck }); // intentional early miss!
                            Assert(FindHero(mr.Snapshot(), 1).phase == LanePhase.BarricadeRun,
                                "Failing a PlanterBarricade timing check must NOT end BarricadeRun.");
                        }
                    }
                    mr.Tick(Dt);
                    LaneSnapshot s = mr.Snapshot();
                    if (s.barricades.Count > lastBarCount)
                    {
                        BarricadeSnap newestBar = s.barricades[s.barricades.Count - 1];
                        lifespans.Add(newestBar.maxDuration);
                        if (rank == 1)
                        {
                            Assert(newestBar.maxDuration > prevPassDur,
                                $"Consecutive streak passes must extend barricade lifespan (prev={prevPassDur:0.00}, new={newestBar.maxDuration:0.00}).");
                            prevPassDur = newestBar.maxDuration;
                        }
                        lastBarCount = s.barricades.Count;
                    }
                }
                int expectedChecks = 2 + rank;
                Assert(checksSeen == expectedChecks,
                    $"Rank {rank} BarricadeRun must offer {expectedChecks} timing checks (observed {checksSeen}).");
                if (rank == 4)
                {
                    Assert(lifespans.Count == expectedChecks - 1,
                        $"Intentional 1 miss on Rank 4 must skip 1 barricade ({lifespans.Count} spawned vs {expectedChecks - 1}).");
                    Assert(Mathf.Abs(lifespans[2] - lifespans[0] * (1f + mr.Tuning.bombRStreakLifespanBonus)) < 0.05f &&
                           Mathf.Abs(lifespans[1] - lifespans[0]) < 0.05f,
                        $"Failing check 2 must reset streak so check 3 matches streak=1 and check 4 matches streak=2 (L0={lifespans[0]:0.00}, L1={lifespans[1]:0.00}, L2={lifespans[2]:0.00}).");
                }
            }

            // 3. Persistence after death, Allied/Projectile passthrough, Enemy Minion block, Per-Actor Enemy Hero Crossing Checks & Multi-Planter Independence
            LaneMatch mBar = CreateStandard1Lane(LaneHeroId.BombPlanter, LaneHeroId.Miravel);
            mBar.GrantXpForTest(LaneTeam.Blue, 15000f);
            mBar.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.R });
            mBar.SetPreviewStatOverrides(1, new PreviewStatOverrides { enabled = true, level = 10, abilityRank = 1, bonusStrength = 200f });
            int blueAlly = mBar.AddExtraHeroForTest(LaneTeam.Blue, LaneHeroId.Miravel, new Vector2(-10f, 1.5f));
            int redEnemyB = mBar.AddExtraHeroForTest(LaneTeam.Red, LaneHeroId.Ogre, new Vector2(5.5f, 1.0f));
            mBar.SetHeroHpForTest(2, 5000f);
            mBar.SetHeroHpForTest(redEnemyB, 5000f);
            mBar.SetHeroHpForTest(blueAlly, 5000f);

            mBar.TeleportHeroForTest(1, new Vector2(-10f, 0f));
            mBar.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.Move, point = new Vector2(10f, 0f) });
            StepSeconds(mBar, 0.25f);
            mBar.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.CastR, point = new Vector2(10f, 0f) });
            BarricadeSnap placedBar = null;
            for (int tick = 0; tick < 45; tick++)
            {
                if (mBar.HasActiveTimingCheckForTest(1, out _, out float n, out float ss, out float se, out _) && n >= ss && n <= se)
                {
                    mBar.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.TimingCheck });
                }
                mBar.Tick(Dt);
                if (mBar.GetActiveBarricadeCountForTest() >= 1)
                {
                    placedBar = mBar.Snapshot().barricades[0];
                    mBar.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.CastR, point = Vector2.zero }); // stop after 1 clean barricade
                    break;
                }
            }
            Assert(placedBar != null, "Expected a live barricade for collision tests.");

            // Planter death must NOT destroy live barricades
            mBar.ApplyDamageFromAttackerIdForTest(LaneTeam.Blue, 2, 99999f, false, LaneTeam.Red);
            Assert(FindHero(mBar.Snapshot(), 1).phase == LanePhase.Dead && mBar.GetActiveBarricadeCountForTest() >= 1,
                "Live barricades must persist after Bomb Planter dies.");

            // Allied hero & allied minion pass freely across barricade; Allied Miravel ranged basic projectile passes through to hit Red behind barricade
            Vector2 westOfBar = new Vector2(placedBar.x - 1.5f, placedBar.y);
            Vector2 eastOfBar = new Vector2(placedBar.x + 1.5f, placedBar.y);
            mBar.TeleportHeroForTest(blueAlly, westOfBar);
            mBar.TeleportHeroForTest(redEnemyB, eastOfBar + new Vector2(1.0f, 0f)); // behind barricade on East side
            float redBPreProjHp = FindHero(mBar.Snapshot(), redEnemyB).hp;
            mBar.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = blueAlly, kind = LaneOrderKind.AttackHero, targetId = redEnemyB });
            StepSeconds(mBar, 0.9f);
            Assert(FindHero(mBar.Snapshot(), redEnemyB).hp < redBPreProjHp - 10f,
                "Projectiles must pass freely through barricades without colliding.");

            mBar.TeleportHeroForTest(blueAlly, westOfBar);
            mBar.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = blueAlly, kind = LaneOrderKind.Move, point = eastOfBar });
            int blueMin = mBar.SpawnCustomMinion(LaneTeam.Blue, new Vector2(placedBar.x - 0.8f, placedBar.y + 0.8f), ranged: false, customMaxHp: 600f);
            int redMin = mBar.SpawnCustomMinion(LaneTeam.Red, new Vector2(placedBar.x + 0.9f, placedBar.y), ranged: false, customMaxHp: 600f);
            StepSeconds(mBar, 1.6f);
            float allyAfterX = FindHero(mBar.Snapshot(), blueAlly).x;
            Assert(allyAfterX > placedBar.x + 0.5f,
                $"Allied hero must pass freely through own team's barricade (allyX={allyAfterX:0.00} vs barX={placedBar.x:0.00}).");
            MinionSnap redMinAfter = null;
            MinionSnap blueMinAfter = null;
            foreach (var ms in mBar.Snapshot().minions)
            {
                if (ms.id == redMin) redMinAfter = ms;
                if (ms.id == blueMin) blueMinAfter = ms;
            }
            Assert(blueMinAfter != null && blueMinAfter.x > placedBar.x,
                $"Allied minion must march freely past own barricade (blueMinX={blueMinAfter?.x:0.00} vs barX={placedBar.x:0.00}).");
            Assert(redMinAfter != null && redMinAfter.x >= placedBar.x - 0.1f,
                $"Enemy minion must be physically blocked by barricade (redMinX={redMinAfter?.x:0.00} vs barX={placedBar.x:0.00}).");
            // Enemy Hero A (Miravel id 2) walks west toward barricade and PASSES EnemyCrossBarricade check -> crosses freely
            Vector2 approachEast = new Vector2(placedBar.x + 2.3f, placedBar.y);
            mBar.TeleportHeroForTest(2, approachEast);
            mBar.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Red, actorHeroId = 2, kind = LaneOrderKind.Move, point = westOfBar });
            bool heroAPassed = false;
            for (int tick = 0; tick < 90; tick++)
            {
                if (mBar.HasActiveTimingCheckForTest(2, out TimingCheckKind ek, out float en, out float ess, out float ese, out _)
                    && ek == TimingCheckKind.EnemyCrossBarricade && en >= ess + 0.03f && en <= ese - 0.03f)
                {
                    mBar.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Red, actorHeroId = 2, kind = LaneOrderKind.TimingCheck });
                    // Re-issue direct straight move across center once passed!
                    mBar.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Red, actorHeroId = 2, kind = LaneOrderKind.Move, point = westOfBar });
                    heroAPassed = true;
                }
                mBar.Tick(Dt);
            }
            Assert(heroAPassed, "Enemy Hero A must be offered EnemyCrossBarricade timing check when approaching.");
            HeroSnap heroAAfter = FindHero(mBar.Snapshot(), 2);
            BarricadeSnap barAfterA = mBar.Snapshot().barricades[0];
            Assert(heroAAfter.x < placedBar.x - 0.2f && Array.IndexOf(barAfterA.passedHeroIds ?? Array.Empty<int>(), 2) >= 0,
                $"Enemy Hero A who passed check must cross freely without stopping (x={heroAAfter.x:0.00} vs bar={placedBar.x:0.00}).");

            // Enemy Hero B misses/times out -> marked failed, NO second timing check offered on same barricade, blocked without stun
            mBar.TeleportHeroForTest(redEnemyB, approachEast);
            mBar.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Red, actorHeroId = redEnemyB, kind = LaneOrderKind.Move, point = westOfBar });
            int heroBChecks = 0;
            bool sawHeroBCheck = false;
            for (int tick = 0; tick < 90; tick++)
            {
                if (mBar.HasActiveTimingCheckForTest(redEnemyB, out TimingCheckKind bk, out float bn, out float bss, out _, out _)
                    && bk == TimingCheckKind.EnemyCrossBarricade)
                {
                    if (!sawHeroBCheck)
                    {
                        sawHeroBCheck = true;
                        heroBChecks++;
                    }
                    if (bn > 0.05f && bn < bss - 0.06f)
                    {
                        mBar.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Red, actorHeroId = redEnemyB, kind = LaneOrderKind.TimingCheck }); // intentional early miss!
                    }
                }
                else
                {
                    sawHeroBCheck = false;
                }
                mBar.Tick(Dt);
            }
            HeroSnap heroBAfter = FindHero(mBar.Snapshot(), redEnemyB);
            BarricadeSnap barAfterB = mBar.Snapshot().barricades[0];
            Assert(heroBChecks == 1, $"Each enemy hero gets at most 1 timing check attempt per barricade (got {heroBChecks}).");
            Assert(heroBAfter.stunTimer == 0f && Array.IndexOf(barAfterB.failedHeroIds ?? Array.Empty<int>(), redEnemyB) >= 0,
                "Failed enemy crossing check must record per-actor block without stunning.");

            // Multi-planter barricade independence: second Bomb Planter spawns independent barricade with separate per-hero crossing state
            int bluePlanter2 = mBar.AddExtraHeroForTest(LaneTeam.Blue, LaneHeroId.BombPlanter, new Vector2(-12f, -3.5f));
            mBar.SetPreviewStatOverrides(bluePlanter2, new PreviewStatOverrides { enabled = true, level = 10, abilityRank = 1, bonusStrength = 100f });
            mBar.TeleportHeroForTest(bluePlanter2, new Vector2(-12f, -3.5f));
            mBar.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = bluePlanter2, kind = LaneOrderKind.Move, point = new Vector2(8f, -3.5f) });
            StepSeconds(mBar, 0.25f);
            mBar.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = bluePlanter2, kind = LaneOrderKind.CastR, point = new Vector2(8f, -3.5f) });
            for (int tick = 0; tick < 45; tick++)
            {
                if (mBar.HasActiveTimingCheckForTest(bluePlanter2, out _, out float n2, out float ss2, out float se2, out _) && n2 >= ss2 && n2 <= se2)
                {
                    mBar.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = bluePlanter2, kind = LaneOrderKind.TimingCheck });
                }
                mBar.Tick(Dt);
                if (mBar.GetActiveBarricadeCountForTest() >= 2) break;
            }
            var twoBars = mBar.Snapshot().barricades;
            Assert(twoBars.Count >= 2 && twoBars[0].ownerHeroId != twoBars[1].ownerHeroId &&
                   Array.IndexOf(twoBars[1].passedHeroIds ?? Array.Empty<int>(), 2) < 0 &&
                   Array.IndexOf(twoBars[1].failedHeroIds ?? Array.Empty<int>(), redEnemyB) < 0,
                "Two Bomb Planters' barricades must remain completely independent with separate per-actor crossing sets.");
        }

        private static void CheckControlsGuidePreviewAndBotSmoke()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "MobaStage3Ctrl_" + Guid.NewGuid().ToString("N"));
            string path = Path.Combine(tempDir, "settings.json");
            try
            {
                var store = new PlayerSettingsStore(path, persistToDisk: false);
                store.Load();
                Assert(store.GetKey(ControlCommand.TimingCheck) == KeyCode.F, "TimingCheck control command must default to KeyCode.F.");
                store.ValidateAllBindings(out var conflicts, out var unbound);
                Assert(conflicts.Count == 0 && unbound.Count == 0,
                    $"TimingCheck default binding must produce 0 conflicts and 0 unbound commands (conflicts={conflicts.Count}, unbound={unbound.Count}).");
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            }

            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.Standard_OneLane, 2.40f);
            LaneHeroSheet.HeroGuideData guide = LaneHeroSheet.BuildHeroGuide(LaneHeroId.BombPlanter, t);
            Assert(guide != null && guide.Cards.Count == 5, "Bomb Planter Hero Guide must contain 5 cards (Passive + Q/W/E/R).");

            using (var preview = new LaneAbilityPreview(t, enableRenderVisuals: false))
            {
                LaneAbilitySlot[] slots = { LaneAbilitySlot.None, LaneAbilitySlot.Q, LaneAbilitySlot.W, LaneAbilitySlot.E, LaneAbilitySlot.R };
                bool sawWActive = false;
                for (int s = 0; s < slots.Length; s++)
                {
                    preview.Select(LaneHeroId.BombPlanter, slots[s], 0);
                    int frames = slots[s] == LaneAbilitySlot.W ? 60 : 50;
                    for (int f = 0; f < frames; f++)
                    {
                        preview.Tick(Dt, shouldRun: true);
                        if (slots[s] == LaneAbilitySlot.W && preview.LatestPreviewSnapshot != null)
                        {
                            HeroSnap bw = FindHero(preview.LatestPreviewSnapshot, 1);
                            if (bw != null && bw.bombWActive) sawWActive = true;
                        }
                    }
                    Assert(preview.LatestPreviewSnapshot != null, $"Bomb Planter preview snapshot missing for slot {slots[s]}.");
                }
                Assert(sawWActive, "Bomb Planter W 30 Hz ability preview must complete wall traversal at 0 Mana.");
            }

            // LaneBot smoke: verify Bomb Planter bot + enemy bot skirmish cleanly and issue genuine TimingCheck orders on active checks
            LaneTuning bmTuning = LaneRulesetPresets.Create(MatchModeId.Standard_OneLane, 2.40f);
            var bm = new LaneMatch(LaneHeroId.BombPlanter, LaneHeroId.Ogre, bmTuning);
            var botBlue = new LaneBot(LaneTeam.Blue, 1);
            var botRed = new LaneBot(LaneTeam.Red, 2);
            StepSeconds(bm, 65f);
            bm.GrantXpForTest(LaneTeam.Blue, 10000f);
            bm.TeleportHeroForTest(1, new Vector2(-10f, 0f));
            bm.TeleportHeroForTest(2, new Vector2(-7.5f, 0f));
            for (int step = 0; step < 360; step++)
            {
                botBlue.Tick(bm, Dt);
                botRed.Tick(bm, Dt);
                bm.Tick(Dt);
            }
            // Also verify direct TimingCheck handling when Bomb Planter runs R via bot
            bm.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.DevResetCooldowns });
            bm.SetHeroHpForTest(1, 5000f);
            bm.TeleportHeroForTest(1, new Vector2(-10f, 0f));
            bm.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.Move, point = new Vector2(8f, 0f) });
            StepSeconds(bm, 0.25f);
            bm.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.CastR, point = new Vector2(8f, 0f) });
            for (int step = 0; step < 90; step++)
            {
                botBlue.Tick(bm, Dt);
                bm.Tick(Dt);
            }
            Assert(botBlue.TimingChecksIssuedCount > 0,
                $"Bomb Planter LaneBot must respond to timing checks via genuine LaneOrderKind.TimingCheck (count={botBlue.TimingChecksIssuedCount}).");
        }

        private static void StepSeconds(LaneMatch match, float seconds)
        {
            int ticks = Mathf.Max(1, Mathf.RoundToInt(seconds / Dt));
            for (int i = 0; i < ticks; i++) match.Tick(Dt);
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

        private static MajorObjectiveSnap FindMajorObjective(LaneSnapshot snap, MajorObjectiveKind kind)
        {
            for (int i = 0; i < snap.majorObjectives.Count; i++)
                if (snap.majorObjectives[i].kind == kind) return snap.majorObjectives[i];
            return null;
        }

        private static HeroSnap FindHero(LaneSnapshot snap, int id)
        {
            for (int i = 0; i < snap.heroes.Count; i++) if (snap.heroes[i].id == id) return snap.heroes[i];
            return null;
        }

        private static void Assert(bool cond, string msg)
        {
            if (!cond) throw new Exception("[LaneV050Stage3Checks] FAILED: " + msg);
        }
    }
}
