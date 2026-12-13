using System;
using System.Collections.Generic;
using UnityEngine;

namespace Moba.LaneSlice
{
    public static class LaneV060Stage4ARTelemetryChecks
    {
        private const float Dt = 1f / 30f;

        public static void Run()
        {
            CheckMonotonicXpAndOverkillClamping();
            CheckStructureDamageSplitAndZeroFromMinions();
            CheckMiravelNegRegenHealShieldMitigationCcAndMana();
            CheckTrajectorySinkStampingTowerFeaturePlanRecordingAndSymmetry();
            Debug.Log("[LaneV060Stage4ARTelemetryChecks] All 4 Stage 4A-R telemetry, runtime & symmetry checks passed.");
        }

        private static void CheckMonotonicXpAndOverkillClamping()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.Standard_OneLane, 2.40f);
            t.openingPrepSeconds = 0.2f;
            t.gateOpenSeconds = 0.1f;
            t.jungleFirstSpawnSeconds = 0.2f;

            var m = new LaneMatch(LaneHeroId.Swordsman, LaneHeroId.Ogre, t);
            float prevTotalXp = 0f;
            for (int step = 0; step < 30; step++)
            {
                m.GrantXpForTest(LaneTeam.Blue, 1800f);
                m.Tick(Dt);
                HeroSnap bs = m.Snapshot().heroes[0];
                Assert(bs.totalXpEarned >= prevTotalXp - 0.001f,
                    $"totalXpEarned decreased across level-ups: {prevTotalXp:0.0} -> {bs.totalXpEarned:0.0}");
                prevTotalXp = bs.totalXpEarned;
            }
            HeroSnap capped = m.Snapshot().heroes[0];
            Assert(capped.level == t.maxLevel && capped.totalXpEarned > 5000f,
                $"Expected level {t.maxLevel} with high monotonic totalXpEarned, got L{capped.level}, xp={capped.totalXpEarned}.");

            // Grant more XP at L22 cap: must remain monotonic (never drop)
            m.GrantXpForTest(LaneTeam.Blue, 1000f);
            m.Tick(Dt);
            HeroSnap postCap = m.Snapshot().heroes[0];
            Assert(postCap.totalXpEarned >= prevTotalXp,
                $"totalXpEarned dropped at level cap: {prevTotalXp:0.0} -> {postCap.totalXpEarned:0.0}");

            // Hero overkill clamping (deal 500 true damage to 40 HP target)
            m.SetHeroHpForTest(2, 40f);
            HeroSnap beforeRed = FindHero(m.Snapshot(), 2);
            float expectedMaxEffective = beforeRed.hp;
            float beforeDealt = FindHero(m.Snapshot(), 1).telemetry.heroDamageEffective;
            m.ApplyDamageForTest(LaneTeam.Red, 500f, isMagic: false, isTrueDamage: true, attackerTeam: LaneTeam.Blue);
            float afterDealt = FindHero(m.Snapshot(), 1).telemetry.heroDamageEffective;
            float dealt = afterDealt - beforeDealt;
            Assert(dealt > 0f && dealt <= expectedMaxEffective + 0.1f,
                $"Hero overkill not clamped: expected <= {expectedMaxEffective:0.0}, got {dealt:0.0}");

            // Minion overkill clamping (wait for Wave 1 spawn then hit low-HP enemy minion for excess)
            for (int tick = 0; tick < 120 && m.Snapshot().minions.Count == 0; tick++) m.Tick(Dt);
            LaneSnapshot ws = m.Snapshot();
            MinionSnap redMin = null;
            for (int i = 0; i < ws.minions.Count; i++)
            {
                if (ws.minions[i].team == LaneTeam.Red && ws.minions[i].hp > 0f) { redMin = ws.minions[i]; break; }
            }
            Assert(redMin != null, "Expected spawned Red minion for overkill check.");
            float minHpBefore = redMin.hp;
            m.TeleportHeroForTest(1, new Vector2(redMin.x - 1.2f, redMin.y));
            // Reduce minion HP using direct test damage to <= 15
            if (minHpBefore > 15f)
            {
                m.ApplyMinionDamageForTest(redMin.id, minHpBefore - 15f);
            }
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.AttackMinion, targetId = redMin.id });
            for (int tick = 0; tick < 35 && FindHero(m.Snapshot(), 1).telemetry.minionDamageEffective <= 0f; tick++) m.Tick(Dt);
            HeroSnap postMin = FindHero(m.Snapshot(), 1);
            Assert(postMin.telemetry.minionDamageEffective > 0f && postMin.telemetry.minionDamageEffective <= 20f,
                $"Minion overkill not clamped: minionDamageEffective={postMin.telemetry.minionDamageEffective:0.0}");
            Assert(postMin.telemetry.TotalStructureDamage == 0f,
                $"Non-tower damage leaked into TotalStructureDamage: {postMin.telemetry.TotalStructureDamage:0.0}");

            // Monster overkill clamping via Sylvan 6v6 match after jungle unlock
            LaneTuning t6 = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            t6.openingPrepSeconds = 0.2f;
            t6.gateOpenSeconds = 0.1f;
            t6.jungleFirstSpawnSeconds = 0.2f;
            var m6 = new LaneMatch(LaneHeroId.Swordsman, LaneHeroId.Ogre, t6);
            for (int tick = 0; tick < 20; tick++) m6.Tick(Dt);
            LaneSnapshot ms6 = m6.Snapshot();
            Assert(ms6.monsters.Count > 0, "Expected spawned Sylvan monsters.");
            MonsterSnap mon = ms6.monsters[0];
            m6.DealDirectMonsterDamageForTest(mon.id, 1, 99999f);
            HeroSnap hMon = FindHero(m6.Snapshot(), 1);
            Assert(hMon.telemetry.monsterDamageEffective > 0f && hMon.telemetry.monsterDamageEffective <= mon.maxHp + 0.1f,
                $"Monster overkill not clamped: dealt={hMon.telemetry.monsterDamageEffective:0.0}, maxHp={mon.maxHp:0.0}");
            Assert(hMon.telemetry.TotalStructureDamage == 0f, "Monster damage leaked into TotalStructureDamage.");
        }

        private static void CheckStructureDamageSplitAndZeroFromMinions()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            t.openingPrepSeconds = 0.2f;
            t.gateOpenSeconds = 1.0f;
            var m = new LaneMatch(LaneHeroId.LaserShooter, LaneHeroId.Ogre, t);
            m.GrantXpForTest(LaneTeam.Blue, 18000f);
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.DevGrantGold, param = 10000 });
            for (int tick = 0; tick < 10; tick++) m.Tick(Dt);

            TowerSnap rMidT1 = null, rMidT2 = null, rMidT3 = null, rMidRax = null, rCore = null;
            var rT4s = new List<TowerSnap>();
            LaneSnapshot s0 = m.Snapshot();
            for (int i = 0; i < s0.towers.Count; i++)
            {
                TowerSnap tw = s0.towers[i];
                if (tw.team != LaneTeam.Red) continue;
                if (tw.structureKind == LaneStructureKind.OuterTower && tw.laneId == "Mid") rMidT1 = tw;
                else if (tw.structureKind == LaneStructureKind.InnerTower && tw.laneId == "Mid") rMidT2 = tw;
                else if (tw.structureKind == LaneStructureKind.BaseTower && tw.laneId == "Mid") rMidT3 = tw;
                else if (tw.structureKind == LaneStructureKind.Barracks && tw.laneId == "Mid") rMidRax = tw;
                else if (tw.structureKind == LaneStructureKind.CoreTower) rT4s.Add(tw);
                else if (tw.structureKind == LaneStructureKind.Core) rCore = tw;
            }
            Assert(rMidT1 != null && rMidT2 != null && rMidT3 != null && rMidRax != null && rT4s.Count == 2 && rCore != null,
                "Expected full Sylvan Mid structure chain + 2 CoreTowers + Core.");

            void HeroDestroyLowHpStructure(TowerSnap tw, float hp)
            {
                Assert(!FindTower(m.Snapshot(), tw.id).invulnerable, $"Structure {tw.structureKind}#{tw.id} unexpectedly invulnerable.");
                m.SetHeroHpForTest(1, 50000f);
                m.SetStructureHpForTest(tw.id, hp);
                m.TeleportHeroForTest(1, new Vector2(tw.x - 2.4f, tw.y - 2.4f));
                m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.AttackTower, targetId = tw.id });
                for (int tick = 0; tick < 90 && FindTower(m.Snapshot(), tw.id).alive && !m.Snapshot().gameOver; tick++) m.Tick(Dt);
                Assert(!FindTower(m.Snapshot(), tw.id).alive, $"Expected hero to destroy {tw.structureKind}#{tw.id}.");
            }

            HeroDestroyLowHpStructure(rMidT1, 22f);
            HeroDestroyLowHpStructure(rMidT2, 24f);
            m.TriggerPreviewStructureDamage(rMidT3.id, 100000f, LaneTeam.Blue); // unlock Barracks without attributing hero damage
            HeroDestroyLowHpStructure(rMidRax, 26f);
            HeroDestroyLowHpStructure(rT4s[0], 28f);
            m.TriggerPreviewStructureDamage(rT4s[1].id, 100000f, LaneTeam.Blue); // unlock Core cleanly
            HeroDestroyLowHpStructure(rCore, 40f);

            HeroSnap endHero = FindHero(m.Snapshot(), 1);
            Assert(endHero.telemetry.structureDamageOuter > 0f && endHero.telemetry.structureDamageOuter <= 22.1f,
                $"Outer overkill not clamped: {endHero.telemetry.structureDamageOuter:0.0}");
            Assert(endHero.telemetry.structureDamageInner > 0f && endHero.telemetry.structureDamageInner <= 24.1f,
                $"Inner overkill not clamped: {endHero.telemetry.structureDamageInner:0.0}");
            Assert(endHero.telemetry.structureDamageBarracks > 0f && endHero.telemetry.structureDamageBarracks <= 26.1f,
                $"Barracks overkill not clamped: {endHero.telemetry.structureDamageBarracks:0.0}");
            Assert(endHero.telemetry.structureDamageCoreTower > 0f && endHero.telemetry.structureDamageCoreTower <= 28.1f,
                $"CoreTower overkill not clamped: {endHero.telemetry.structureDamageCoreTower:0.0}");
            Assert(endHero.telemetry.structureDamageCore > 0f && endHero.telemetry.structureDamageCore <= 40.1f,
                $"Core overkill not clamped: {endHero.telemetry.structureDamageCore:0.0}");

            float expectedSum = endHero.telemetry.structureDamageOuter + endHero.telemetry.structureDamageInner +
                                endHero.telemetry.structureDamageBarracks + endHero.telemetry.structureDamageCoreTower +
                                endHero.telemetry.structureDamageCore;
            Assert(Mathf.Abs(endHero.telemetry.TotalStructureDamage - expectedSum) < 0.01f,
                $"TotalStructureDamage mismatch: {endHero.telemetry.TotalStructureDamage:0.00} vs {expectedSum:0.00}");
        }

        private static void CheckMiravelNegRegenHealShieldMitigationCcAndMana()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.Standard_OneLane, 2.40f);
            t.openingPrepSeconds = 0.2f;
            t.gateOpenSeconds = 1.0f;

            // Miravel negative regen + heal vs overheal + shield + mitigation + mana spent
            var m = new LaneMatch(LaneHeroId.Miravel, LaneHeroId.Ogre, t);
            m.GrantXpForTest(LaneTeam.Blue, 6000f);
            m.Tick(Dt);
            for (int sl = 1; sl <= 4; sl++)
            {
                m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = sl });
            }
            for (int i = 0; i < 10; i++) m.Tick(Dt);
            m.SetHeroManaForTest(LaneTeam.Blue, 2000f);
            m.TeleportHeroForTest(1, Vector2.zero);
            m.TeleportHeroForTest(2, new Vector2(1.5f, 0f));
            m.SetHeroHpForTest(2, 600f);

            // Upfront W mana spent (Miravel Q is passive; W/E are active upfront costs)
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.CastW, point = new Vector2(1.5f, 0f) });
            for (int i = 0; i < 15; i++) m.Tick(Dt);
            float manaAfterW = FindHero(m.Snapshot(), 1).telemetry.manaSpent;
            Assert(manaAfterW > 0f, "Expected upfront manaSpent after Miravel W.");

            // Negative regen aura (E) + continuous R mana drain
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.CastE, point = Vector2.zero });
            m.Tick(Dt);
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.CastR, point = new Vector2(1.5f, 0f) });
            for (int i = 0; i < 45; i++) m.Tick(Dt);
            HeroSnap postAuraMir = FindHero(m.Snapshot(), 1);
            HeroSnap postAuraOgre = FindHero(m.Snapshot(), 2);
            Assert(postAuraMir.telemetry.manaSpent > manaAfterW + 1f, "Expected continuous Miravel R manaSpent.");
            Assert(postAuraMir.telemetry.heroDamageEffective > 0f && postAuraOgre.telemetry.damageTakenEffective > 0f,
                "Expected Miravel negative regen / aura damage attributed to Miravel and Ogre.");

            // Heal vs Overheal separation (measured as deltas to avoid skew from earlier self-heals)
            float healBefore = postAuraMir.telemetry.healingEffective;
            float overBefore = postAuraMir.telemetry.overhealAmount;
            m.SetHeroHpForTest(1, postAuraMir.maxHp - 40f);
            m.HealHeroForTest(1, 1, 150f);
            HeroSnap afterHeal = FindHero(m.Snapshot(), 1);
            float effDelta = afterHeal.telemetry.healingEffective - healBefore;
            float overDelta = afterHeal.telemetry.overhealAmount - overBefore;
            Assert(effDelta > 35f && effDelta <= 45f && overDelta > 95f,
                $"Heal vs overheal mismatch: effDelta={effDelta:0.0}, overDelta={overDelta:0.0}");

            // Shield absorption + armor mitigation
            m.SetHeroCombatModifiersForTest(2, shieldHp: 100f, shieldTimer: 5f);
            float mitBefore = FindHero(m.Snapshot(), 2).telemetry.damageMitigated;
            m.ApplyDamageForTest(LaneTeam.Red, 140f, isMagic: false, isTrueDamage: false, attackerTeam: LaneTeam.Blue);
            HeroSnap ogreAfter = FindHero(m.Snapshot(), 2);
            Assert(ogreAfter.telemetry.shieldAbsorbedEffective > 0f && ogreAfter.telemetry.damageMitigated > mitBefore,
                $"Expected shield absorb ({ogreAfter.telemetry.shieldAbsorbedEffective:0.0}) & mitigation ({ogreAfter.telemetry.damageMitigated:0.0}) > {mitBefore:0.0}.");

            // CC attribution (Swordsman Q slow, Laser W slow)
            var mCc = new LaneMatch(LaneHeroId.Swordsman, LaneHeroId.Ogre, t);
            mCc.GrantXpForTest(LaneTeam.Blue, 2000f);
            mCc.Tick(Dt);
            mCc.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.Q });
            for (int i = 0; i < 10; i++) mCc.Tick(Dt);
            mCc.TeleportHeroForTest(1, Vector2.zero);
            mCc.TeleportHeroForTest(2, new Vector2(1.8f, 0f));
            mCc.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.CastQ, point = new Vector2(1.8f, 0f) });
            for (int i = 0; i < 30; i++) mCc.Tick(Dt);
            HeroSnap bsPost = FindHero(mCc.Snapshot(), 1);
            Assert(bsPost.telemetry.ccInstancesApplied >= 1 && bsPost.telemetry.ccSecondsApplied > 0f,
                $"Expected Swordsman Q CC telemetry, got instances={bsPost.telemetry.ccInstancesApplied}, sec={bsPost.telemetry.ccSecondsApplied:0.00}");

            // Laser W slow attribution
            var mLas = new LaneMatch(LaneHeroId.LaserShooter, LaneHeroId.Ogre, t);
            mLas.GrantXpForTest(LaneTeam.Blue, 2000f);
            mLas.Tick(Dt);
            mLas.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.Q });
            mLas.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.W });
            for (int i = 0; i < 10; i++) mLas.Tick(Dt);
            mLas.TeleportHeroForTest(1, Vector2.zero);
            mLas.TeleportHeroForTest(2, new Vector2(2.5f, 0f));
            mLas.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.CastQ, point = new Vector2(2.5f, 0f) });
            for (int i = 0; i < 30; i++) mLas.Tick(Dt);
            mLas.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.CastW, point = new Vector2(2.5f, 0f) });
            for (int i = 0; i < 30; i++) mLas.Tick(Dt);
            HeroSnap blPost = FindHero(mLas.Snapshot(), 1);
            Assert(blPost.telemetry.ccInstancesApplied >= 1 && blPost.telemetry.ccSecondsApplied > 0f,
                $"Expected Laser W CC telemetry, got instances={blPost.telemetry.ccInstancesApplied}, sec={blPost.telemetry.ccSecondsApplied:0.00}");

            // Unique mechanic procs on BombPlanter
            var mBomb = new LaneMatch(LaneHeroId.BombPlanter, LaneHeroId.Ogre, t);
            for (int i = 0; i < 10; i++) mBomb.Tick(Dt);
            mBomb.TeleportHeroForTest(1, Vector2.zero);
            mBomb.TeleportHeroForTest(2, new Vector2(2.0f, 0f));
            mBomb.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.AttackHero, targetId = 2 });
            for (int i = 0; i < 35; i++) mBomb.Tick(Dt);
            HeroSnap bbPost = FindHero(mBomb.Snapshot(), 1);
            HeroMatchStats[] bombStats = mBomb.CollectMatchStats();
            Assert(bombStats[0].bombsPlanted >= 1 && bbPost.telemetry.uniqueMechanicProcs >= 1,
                $"Expected BombPlanter uniqueMechanicProcs >= 1, got bombs={bombStats[0].bombsPlanted}, procs={bbPost.telemetry.uniqueMechanicProcs}");
        }

        private static void CheckTrajectorySinkStampingTowerFeaturePlanRecordingAndSymmetry()
        {
            // Verify live features[17] (nearEnemyTower)
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.Standard_OneLane, 2.40f);
            t.openingPrepSeconds = 0f;
            t.gateOpenSeconds = 0f;
            var m = new LaneMatch(LaneHeroId.Ogre, LaneHeroId.Ogre, t);
            LaneSnapshot snap0 = m.Snapshot();
            TeamPerceptionView viewBlue = TeamPerceptionView.Build(m, snap0, LaneTeam.Blue);
            TowerSnap redOuter = null;
            for (int i = 0; i < snap0.towers.Count; i++)
            {
                if (snap0.towers[i].team == LaneTeam.Red && snap0.towers[i].structureKind == LaneStructureKind.OuterTower)
                {
                    redOuter = snap0.towers[i];
                    break;
                }
            }
            Assert(redOuter != null, "Expected Red OuterTower for features[17] check.");
            bool nearAtTower = LaneBotLookahead.IsNearEnemyTowerForFeatures(viewBlue, new Vector2(redOuter.x - 2f, redOuter.y));
            bool farFromTower = LaneBotLookahead.IsNearEnemyTowerForFeatures(viewBlue, viewBlue.OwnFountainPos);
            Assert(nearAtTower && !farFromTower, $"IsNearEnemyTowerForFeatures failed: near={nearAtTower}, far={farFromTower}");

            var feat = new float[BotLearnedValueModel.V4TacIn];
            LaneBotLookahead.BuildTacticalFeatures(viewBlue.Allies[0], viewBlue.Allies[0], 3f, 0f, 1f, 1f, 100f, feat, nearAtTower, viewBlue);
            Assert(Mathf.Approximately(feat[17], 1f), $"Expected features[17]==1 when near tower, got {feat[17]}");
            LaneBotLookahead.BuildTacticalFeatures(viewBlue.Allies[0], viewBlue.Allies[0], 3f, 0f, 1f, 1f, 100f, feat, farFromTower, viewBlue);
            Assert(Mathf.Approximately(feat[17], -1f), $"Expected features[17]==-1 when far from tower, got {feat[17]}");

            // Full fast sim run with attached BotTrajectorySink verifying terminal stamping & tactical plan recording
            var sink = new BotTrajectorySink { TrackedTeam = LaneTeam.Blue, TrackBothTeams = true };
            BotPolicyConfig pol = BotPolicyConfig.DefaultV060();
            pol.SetTrajectorySink(sink);

            var cfg = new BatchSimConfig
            {
                seed = 777,
                matchMode = MatchModeId.Standard_OneLane,
                presetKind = RosterPresetKind.OneVsOne,
                difficulty = BotDifficulty.Expert,
                brainKind = BotBrainKind.V060,
                bluePolicy = pol,
                redPolicy = pol,
                maxMatchMinutes = 3.0f,
                enableAnomalyTracking = false,
            };
            MatchSimResult simRes = LaneMatchSimulator.RunSingleMatch(cfg, maxTicksOverride: 3600);
            Assert(simRes != null && sink.MatchEndTime > 0f && sink.TerminalHeroStats.Count >= 2,
                $"BotTrajectorySink terminal stamp failed: endTime={sink.MatchEndTime}, statsCount={sink.TerminalHeroStats.Count}");
            Assert(sink.MacroSamples.Count > 0, "Expected recorded MacroSamples.");
            bool sawValidTactical = false;
            for (int i = 0; i < sink.TacticalSamples.Count; i++)
            {
                BotTacticalDecisionSample ts = sink.TacticalSamples[i];
                if (ts.chosenPlanKind >= 0 && ts.legalPlanMask != 0 && ts.basePlanScores13 != null && ts.basePlanScores13.Length == 13)
                {
                    sawValidTactical = true;
                    break;
                }
            }
            Assert(sawValidTactical, "Expected TacticalSamples with valid chosenPlanKind, legalPlanMask, and basePlanScores13.");

            // Check Blue vs Red team-mirrored fallback directions at symmetric lane coordinates
            TeamPerceptionView symBlueView = TeamPerceptionView.Build(m, snap0, LaneTeam.Blue);
            TeamPerceptionView symRedView = TeamPerceptionView.Build(m, snap0, LaneTeam.Red);
            HeroSnap blueHero = snap0.heroes[0];
            HeroSnap redHero = snap0.heroes[1];
            blueHero.x = -2f;
            blueHero.y = 0f;
            redHero.x = 2f;
            redHero.y = 0f;
            Vector2 bluePos = LaneBotMechanics.ComputeOptimalSpacingPos(m, symBlueView, null, blueHero, redHero, enemyTower: null, preferredRange: 5f, isRanged: true, allowTowerDive: false);
            Vector2 redPos = LaneBotMechanics.ComputeOptimalSpacingPos(m, symRedView, null, redHero, blueHero, enemyTower: null, preferredRange: 5f, isRanged: true, allowTowerDive: false);
            Assert(bluePos.x < -2f && redPos.x > 2f && Mathf.Abs(bluePos.x + redPos.x) < 0.05f,
                $"Blue/Red spacing retreat must mirror symmetrically across teams: blue={bluePos}, red={redPos}");
        }

        private static HeroSnap FindHero(LaneSnapshot snap, int id)
        {
            for (int i = 0; i < snap.heroes.Count; i++) if (snap.heroes[i].id == id) return snap.heroes[i];
            return null;
        }

        private static TowerSnap FindTower(LaneSnapshot snap, int id)
        {
            for (int i = 0; i < snap.towers.Count; i++) if (snap.towers[i].id == id) return snap.towers[i];
            return null;
        }

        private static void Assert(bool cond, string msg)
        {
            if (!cond) throw new Exception("[LaneV060Stage4ARTelemetryChecks] " + msg);
        }
    }
}
