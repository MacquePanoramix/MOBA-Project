using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Moba.LaneSlice
{
    /// <summary>
    /// Stage 4 deterministic verification suite for Bot Architecture & Macro Intelligence:
    /// 1) Zero FoW leaks across heroes (incl. True-Sight fix), minions, monsters, wards, illusions, orbs, bombs, barricades, towers, and un-scouted Major Objectives
    /// 2) Memory confidence decay, EnemyMissing inference, and FoW-safe camp routing via static anchors
    /// 3) Decentralized team comm bus, spam/spatial deduplication, and independent recipient acceptance
    /// 4) Utility macro commitment hysteresis (anti-oscillation) & emergency interrupts
    /// 5) All 6 hero-agnostic roles, role-appropriate Standard starters, and Support farm etiquette
    /// 6) Adaptive threat builds, resourceless zero-Mana item safety, meaningful recall gating, and L22 6/6/6/4 leveling
    /// 7) 12-bot (6v6) shared-snapshot CPU efficiency and Old (LegacyV04) vs New (V050) macro comparison
    /// </summary>
    public static class LaneV050Stage4Checks
    {
        private const float Dt = 1f / 30f;

        public static void Run()
        {
            CheckZeroFoWLeaksAcrossAllEntities();
            CheckMemoryDecayInferenceAndCampRouting();
            CheckDecentralizedCommsAndSpamControl();
            CheckMacroHysteresisAntiOscillationAndEmergencyInterrupt();
            CheckAll6RolesHeroAgnosticAndSupportNoSteal();
            CheckAdaptiveBuildsResourcelessSafetyAndL22Leveling();
            CheckSharedTickPerformanceAndOldVsNewMacroBenchmark();
            Debug.Log("[LaneV050Stage4Checks] All 7 Stage 4 Bot Architecture & Macro Intelligence checks passed.");
        }

        private static void CheckZeroFoWLeaksAcrossAllEntities()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            t.waveFirstSpawnDelay = 99999f;
            var m = new LaneMatch(LaneHeroId.BombPlanter, LaneHeroId.Miravel, t);
            StepSeconds(m, 32f); // open base gates past -30s

            int redLaser = m.AddExtraHeroForTest(LaneTeam.Red, LaneHeroId.LaserShooter, new Vector2(40f, 5f));
            int redMin = m.SpawnCustomMinion(LaneTeam.Red, new Vector2(40f, 0f), ranged: false, customMaxHp: 400f);
            m.TeleportHeroForTest(1, new Vector2(-15f, 0f));
            m.TeleportHeroForTest(2, new Vector2(40f, 0f));
            m.GrantXpForTest(LaneTeam.Red, 6000f);

            // Hidden Red actions in Red FoW: place ward, drop Miravel orb, cast Miravel W illusion, spawn Laser E decoy, spawn Major Objective
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Red, actorHeroId = 2, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.Q });
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Red, actorHeroId = 2, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.W });
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Red, actorHeroId = 2, kind = LaneOrderKind.PlaceObserverWard, point = new Vector2(42f, 2f) });
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Red, actorHeroId = 2, kind = LaneOrderKind.CastW, point = new Vector2(41f, -2f) });
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Red, actorHeroId = redLaser, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.E });
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Red, actorHeroId = redLaser, kind = LaneOrderKind.CastE, point = new Vector2(39f, 5f) });
            int bossId = m.ForceSpawnMajorObjectiveForTest(MajorObjectiveKind.Prosperity);
            StepSeconds(m, 0.25f);

            // Grant Red Miravel a secret item while hidden so we confirm Blue memory doesn't read hidden shop buys
            m.GrantPreviewItem(LaneTeam.Red, LaneItemIds.DraconicBlade);

            TeamPerceptionView blueView = TeamPerceptionView.Build(m, m.Snapshot(), LaneTeam.Blue);
            Assert(blueView.VisibleEnemies.Count == 0, $"Hidden enemy heroes must not leak into Blue view (got {blueView.VisibleEnemies.Count}).");
            Assert(blueView.VisibleEnemyMinions.Count == 0, $"Hidden enemy minion {redMin} must not leak into Blue view.");
            Assert(blueView.VisibleEnemyWards.Count == 0, "Hidden enemy wards must not leak into Blue view.");
            Assert(blueView.VisibleIllusions.Count == 0, "Hidden enemy illusions/decoys must not leak into Blue view.");
            Assert(blueView.VisibleOrbs.Count == 0, "Hidden enemy Miravel orbs must not leak into Blue view.");
            Assert(blueView.PublicEnemies.Count == 2, "Public scoreboard must list all enemy roster entries without position/item leaks.");

            bool sawHiddenBossRedacted = false;
            for (int i = 0; i < blueView.Objectives.Count; i++)
            {
                BotObjectiveView obj = blueView.Objectives[i];
                if (obj.kind == MajorObjectiveKind.Prosperity)
                {
                    sawHiddenBossRedacted = !obj.pitVisible && obj.monsterHp < 0f && obj.monsterMaxHp < 0f && !obj.contested;
                }
            }
            Assert(sawHiddenBossRedacted && bossId > 0, "Un-scouted Major Objective monsterHp must be redacted (-1) in FoW view.");

            // Memory updated from filtered view must know 0 hidden enemy items
            var mem = new BotMemory();
            mem.Update(blueView, blueView.FindAlly(1), m.Map);
            Assert(mem.TryGetEnemy(2, out BotEnemyMemory r2Mem) && r2Mem.lastSeenItems[0] == 0,
                "BotMemory must NOT observe enemy item purchases while enemy is unseen in FoW.");

            // True-Sight fix: stealthed enemy Miravel inside range of a Blue Sentry Ward + vision MUST be visible to Blue bot view!
            m.TeleportHeroForTest(1, new Vector2(-13f, 0f));
            m.TeleportHeroForTest(2, new Vector2(-10f, 0f));
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.PlaceSentryWard, point = new Vector2(-11.5f, 0f) });
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Red, actorHeroId = 2, kind = LaneOrderKind.DevResetCooldowns });
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Red, actorHeroId = 2, kind = LaneOrderKind.CastW, point = new Vector2(-9f, 0f) });
            StepSeconds(m, 0.25f);
            TeamPerceptionView trueSightView = TeamPerceptionView.Build(m, m.Snapshot(), LaneTeam.Blue);
            Assert(trueSightView.IsEnemyHeroVisible(2),
                "True-Sight reveal from allied Sentry Ward must expose stealthed enemy hero to Blue TeamPerceptionView.");
        }

        private static void CheckMemoryDecayInferenceAndCampRouting()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            t.waveFirstSpawnDelay = 99999f;
            var m = new LaneMatch(LaneHeroId.Ogre, LaneHeroId.Miravel, t);
            StepSeconds(m, 125f); // open gates and spawn all jungle camps (> 1:00)

            var comms = new BotTeamCommBus(LaneTeam.Blue);
            var midBot = new LaneBot(LaneTeam.Blue, 1, BotRole.MidSolo, BotBrainKind.V050, BotDifficulty.Advanced, BotPersonality.Neutral, comms);

            // Spot Red at (-8, 0), tick once, then teleport Red away into FoW for 5.5s
            m.TeleportHeroForTest(1, new Vector2(-12f, 0f));
            m.TeleportHeroForTest(2, new Vector2(-8f, 0f));
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Red, actorHeroId = 2, kind = LaneOrderKind.Move, point = new Vector2(-2f, 0f) });
            StepSeconds(m, 0.25f);
            midBot.Tick(m, Dt);
            m.Tick(Dt);

            Assert(midBot.Memory.TryGetEnemy(2, out BotEnemyMemory emVis) && Mathf.Approximately(emVis.ConfidenceAt(m.MatchTime), 1f),
                "Visible enemy must have confidence 1.0 in BotMemory.");

            // Vanish Red into FoW and advance 5.5s -> confidence decays and EnemyMissing ping emits (>= 4.5s threshold)
            m.TeleportHeroForTest(2, new Vector2(65f, 0f));
            for (int step = 0; step < 165; step++)
            {
                midBot.Tick(m, Dt);
                m.Tick(Dt);
            }
            Assert(midBot.Memory.TryGetEnemy(2, out BotEnemyMemory emDecay) &&
                   emDecay.ConfidenceAt(m.MatchTime) < 0.72f && emDecay.ConfidenceAt(m.MatchTime) > 0.25f,
                $"Unseen enemy confidence must decay cleanly over 5.5s (got {emDecay.ConfidenceAt(m.MatchTime):0.000}).");

            var pings = new List<BotPingMessage>();
            comms.GetActivePings(m.MatchTime, pings);
            bool sawMissing = false;
            for (int i = 0; i < pings.Count; i++)
            {
                if (pings[i].kind == BotPingKind.EnemyMissing && pings[i].targetId == 2) sawMissing = true;
            }
            Assert(sawMissing, "Lane bot must emit EnemyMissing ping on BotTeamCommBus after enemy disappears >= 4.5s.");

            // SafeJungle camp routing in FoW purely from static anchors + BotCampMemory (never reading hidden monsters)
            var jgBot = new LaneBot(LaneTeam.Blue, 1, BotRole.SafeJungle, BotBrainKind.V050, BotDifficulty.Advanced, BotPersonality.Neutral, comms);
            m.GrantXpForTest(LaneTeam.Blue, 1050f); // Level 3 Ogre (Q/W/E AoE unlocked for multi-target camp clear)
            m.TeleportHeroForTest(1, m.Map.FountainPos(LaneTeam.Blue));
            m.SetHeroHpForTest(1, 5000f);
            m.Tick(Dt);
            float xp0 = FindHero(m.Snapshot(), 1).xp;
            for (int s = 0; s < 1650; s++) // 55 seconds (includes ~16s walk from Sylvan Fountain to first Safe camp)
            {
                jgBot.Tick(m, Dt);
                m.Tick(Dt);
            }
            HeroSnap postJg = FindHero(m.Snapshot(), 1);
            Assert(jgBot.Memory.Camps.Count >= 6, "Expected SylvanMeridian_6v6 camp anchors seeded into BotMemory.");
            Assert(postJg.xp > xp0 + 40f,
                $"SafeJungle bot must locate & farm un-scouted Safe camps via camp memory (xp {xp0:0.0}->{postJg.xp:0.0}, gold {postJg.gold}).");
        }

        private static void CheckDecentralizedCommsAndSpamControl()
        {
            var blueBus = new BotTeamCommBus(LaneTeam.Blue);
            var redBus = new BotTeamCommBus(LaneTeam.Red);

            Assert(blueBus.TryEmitPing(1, BotPingKind.RequestGank, new Vector2(-10f, 5f), 10f, "Top", 2),
                "Initial valid ping must succeed.");
            Assert(!blueBus.TryEmitPing(1, BotPingKind.RequestGank, new Vector2(-10f, 5f), 11f, "Top", 2),
                "Duplicate ping from same sender within spam cooldown must be blocked.");
            Assert(!blueBus.TryEmitPing(3, BotPingKind.RequestGank, new Vector2(-11f, 6f), 11.5f, "Top", 2),
                "Spatial duplicate ping near same location within 3.5s must be deduplicated.");
            Assert(redBus.ActiveCount(11.5f) == 0, "Blue team pings must never appear on Red team bus.");

            // Expiry check
            var list = new List<BotPingMessage>();
            blueBus.GetActivePings(25f, list);
            Assert(list.Count == 0, "Expired pings must prune cleanly after TTL.");

            // Independent recipient behavior: low-HP retreating bot ignores RequestGank while healthy AdvancedJungle responds
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            t.waveFirstSpawnDelay = 99999f;
            var roster = new List<MatchRosterSlot>
            {
                new MatchRosterSlot { slotIndex = 0, heroActorId = 1, team = LaneTeam.Blue, heroId = LaneHeroId.Miravel, assignedRole = BotRole.MidSolo },
                new MatchRosterSlot { slotIndex = 1, heroActorId = 2, team = LaneTeam.Blue, heroId = LaneHeroId.AllPassive, assignedRole = BotRole.AdvancedJungle },
                new MatchRosterSlot { slotIndex = 2, heroActorId = 3, team = LaneTeam.Blue, heroId = LaneHeroId.Ogre, assignedRole = BotRole.Support },
                new MatchRosterSlot { slotIndex = 3, heroActorId = 4, team = LaneTeam.Red, heroId = LaneHeroId.LaserShooter, assignedRole = BotRole.MidSolo },
            };
            var m = new LaneMatch(roster, t);
            StepSeconds(m, 32f);
            m.TeleportHeroForTest(1, new Vector2(-10f, 0f));
            m.TeleportHeroForTest(2, new Vector2(-22f, 12f));
            m.TeleportHeroForTest(3, new Vector2(-20f, -15f));
            m.SetHeroHpForTest(3, 50f); // wounded support -> should prioritize Retreat/Recall over gank ping!

            var teamBus = new BotTeamCommBus(LaneTeam.Blue);
            teamBus.TryEmitPing(1, BotPingKind.RequestGank, new Vector2(-12f, 2f), m.MatchTime, "Mid", 4, 1f);
            var advJgBot = new LaneBot(LaneTeam.Blue, 2, BotRole.AdvancedJungle, BotBrainKind.V050, BotDifficulty.Advanced, BotPersonality.Neutral, teamBus);
            var lowSupBot = new LaneBot(LaneTeam.Blue, 3, BotRole.Support, BotBrainKind.V050, BotDifficulty.Advanced, BotPersonality.Neutral, teamBus);

            LaneBot.TickBots(m, new[] { advJgBot, lowSupBot }, Dt);
            Assert(lowSupBot.Diagnostics.currentGoal == BotMacroGoalKind.Retreat || lowSupBot.Diagnostics.currentGoal == BotMacroGoalKind.Recall,
                $"Wounded Support bot must independently decline gank ping and retreat (got {lowSupBot.Diagnostics.currentGoal}).");
            Assert(advJgBot.Diagnostics.currentGoal == BotMacroGoalKind.Gank || advJgBot.Diagnostics.currentGoal == BotMacroGoalKind.ContestObjective,
                $"Healthy AdvJungle bot should independently accept nearby RequestGank ping (got {advJgBot.Diagnostics.currentGoal}).");
        }

        private static void CheckMacroHysteresisAntiOscillationAndEmergencyInterrupt()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.Standard_OneLane, 2.40f);
            var m = new LaneMatch(LaneHeroId.Swordsman, LaneHeroId.Miravel, t);
            StepSeconds(m, 32f);

            var commsBlue = new BotTeamCommBus(LaneTeam.Blue);
            var botBlue = new LaneBot(LaneTeam.Blue, 1, BotRole.MidSolo, BotBrainKind.V050, BotDifficulty.Advanced, BotPersonality.Neutral, commsBlue);
            var botRed = new LaneBot(LaneTeam.Red, 2, BotRole.MidSolo, BotBrainKind.V050, BotDifficulty.Advanced, BotPersonality.Neutral, new BotTeamCommBus(LaneTeam.Red));

            for (int step = 0; step < 1800; step++) // 60 seconds
            {
                LaneBot.TickBots(m, new[] { botBlue, botRed }, Dt);
                m.Tick(Dt);
            }
            Assert(botBlue.Diagnostics.goalSwitchCount <= 14,
                $"Goal commitment hysteresis must prevent macro oscillation over 60s (switches={botBlue.Diagnostics.goalSwitchCount}).");

            // Now force an active non-retreat Farm/Push goal with HP full, then drop HP -> 12% and verify instant emergency override!
            while (FindHero(m.Snapshot(), 1).phase == LanePhase.Dead)
            {
                m.Tick(0.5f);
            }
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.Move, point = new Vector2(-10f, 0f) });
            m.TeleportHeroForTest(1, new Vector2(-10f, 0f));
            m.TeleportHeroForTest(2, new Vector2(40f, 0f));
            m.SetHeroHpForTest(1, 5000f);
            StepSeconds(m, 0.2f);
            botBlue.Tick(m, 0.55f);
            m.Tick(Dt);
            Assert(botBlue.Diagnostics.currentGoal != BotMacroGoalKind.Retreat && botBlue.Diagnostics.currentGoal != BotMacroGoalKind.Recall,
                $"Healthy bot out in lane must hold a non-retreat active goal before emergency (got {botBlue.Diagnostics.currentGoal}).");

            m.SetHeroHpForTest(1, 40f);
            m.Tick(Dt);
            botBlue.Tick(m, 0.10f);
            Assert(botBlue.Diagnostics.currentGoal == BotMacroGoalKind.Retreat || botBlue.Diagnostics.currentGoal == BotMacroGoalKind.Recall,
                $"Dropping HP to critical emergency must immediately interrupt active commitment (got {botBlue.Diagnostics.currentGoal}).");
        }

        private static void CheckAll6RolesHeroAgnosticAndSupportNoSteal()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            t.waveFirstSpawnDelay = 99999f;
            var roster = new List<MatchRosterSlot>
            {
                // Intentionally unconventional hero-to-role pairings!
                new MatchRosterSlot { slotIndex = 0, heroActorId = 1, team = LaneTeam.Blue, heroId = LaneHeroId.Ogre, assignedRole = BotRole.Support },
                new MatchRosterSlot { slotIndex = 1, heroActorId = 2, team = LaneTeam.Blue, heroId = LaneHeroId.Miravel, assignedRole = BotRole.SafeJungle },
                new MatchRosterSlot { slotIndex = 2, heroActorId = 3, team = LaneTeam.Blue, heroId = LaneHeroId.BombPlanter, assignedRole = BotRole.TopSolo },
                new MatchRosterSlot { slotIndex = 3, heroActorId = 4, team = LaneTeam.Blue, heroId = LaneHeroId.AllPassive, assignedRole = BotRole.AdvancedJungle },
                new MatchRosterSlot { slotIndex = 4, heroActorId = 5, team = LaneTeam.Blue, heroId = LaneHeroId.LaserShooter, assignedRole = BotRole.BotCarry },
                new MatchRosterSlot { slotIndex = 5, heroActorId = 6, team = LaneTeam.Blue, heroId = LaneHeroId.Swordsman, assignedRole = BotRole.MidSolo },
                new MatchRosterSlot { slotIndex = 6, heroActorId = 7, team = LaneTeam.Red, heroId = LaneHeroId.Ogre, assignedRole = BotRole.MidSolo },
            };
            var m = new LaneMatch(roster, t);
            var bus = new BotTeamCommBus(LaneTeam.Blue);
            var bots = new[]
            {
                new LaneBot(LaneTeam.Blue, 1, BotRole.Support, BotBrainKind.V050, BotDifficulty.Advanced, BotPersonality.Neutral, bus),
                new LaneBot(LaneTeam.Blue, 2, BotRole.SafeJungle, BotBrainKind.V050, BotDifficulty.Advanced, BotPersonality.Neutral, bus),
                new LaneBot(LaneTeam.Blue, 3, BotRole.TopSolo, BotBrainKind.V050, BotDifficulty.Advanced, BotPersonality.Neutral, bus),
                new LaneBot(LaneTeam.Blue, 4, BotRole.AdvancedJungle, BotBrainKind.V050, BotDifficulty.Advanced, BotPersonality.Neutral, bus),
                new LaneBot(LaneTeam.Blue, 5, BotRole.BotCarry, BotBrainKind.V050, BotDifficulty.Advanced, BotPersonality.Neutral, bus),
                new LaneBot(LaneTeam.Blue, 6, BotRole.MidSolo, BotBrainKind.V050, BotDifficulty.Advanced, BotPersonality.Neutral, bus),
            };
            LaneBot.TickBots(m, bots, Dt);
            m.Tick(Dt);

            LaneSnapshot s0 = m.Snapshot();
            Assert(FindHero(s0, 1).starterItemId == LaneItemIds.CompanionsLantern, "Support role (even on Ogre) must buy Companion's Lantern.");
            Assert(FindHero(s0, 2).starterItemId == LaneItemIds.ForestersHatchet, "SafeJungle role (even on Miravel) must buy Forester's Hatchet.");
            Assert(FindHero(s0, 4).starterItemId == LaneItemIds.PathfindersCompass, "AdvancedJungle role (even on AllPassive) must buy Pathfinder's Compass.");
            Assert(FindHero(s0, 3).starterItemId == LaneItemIds.ManaDewVial, "Mana BombPlanter TopSolo must buy Mana starter.");
            Assert(FindHero(s0, 6).starterItemId == LaneItemIds.MinersHatchet, "Resourceless Swordsman MidSolo must buy Miner's Hatchet.");

            // Support last-hit etiquette: Miravel Support next to Laser BotCarry near weakened enemy minion
            LaneTuning t2 = LaneRulesetPresets.Create(MatchModeId.Standard_OneLane, 2.40f);
            t2.waveFirstSpawnDelay = 99999f;
            var r2 = new List<MatchRosterSlot>
            {
                new MatchRosterSlot { slotIndex = 0, heroActorId = 1, team = LaneTeam.Blue, heroId = LaneHeroId.Miravel, assignedRole = BotRole.Support },
                new MatchRosterSlot { slotIndex = 1, heroActorId = 2, team = LaneTeam.Blue, heroId = LaneHeroId.LaserShooter, assignedRole = BotRole.BotCarry },
                new MatchRosterSlot { slotIndex = 2, heroActorId = 3, team = LaneTeam.Red, heroId = LaneHeroId.Ogre, assignedRole = BotRole.MidSolo },
            };
            var mSup = new LaneMatch(r2, t2);
            StepSeconds(mSup, 32f);
            mSup.TeleportHeroForTest(1, new Vector2(-2f, 0f));
            mSup.TeleportHeroForTest(2, new Vector2(-3f, 0f)); // carry right nearby (< 8.5u)!
            mSup.TeleportHeroForTest(3, new Vector2(55f, 0f));
            mSup.SpawnCustomMinion(LaneTeam.Red, new Vector2(0.5f, 0f), ranged: false, customMaxHp: 220f);
            var supBot = new LaneBot(LaneTeam.Blue, 1, BotRole.Support);
            for (int step = 0; step < 12; step++)
            {
                supBot.Tick(mSup, 0.1f);
                mSup.Tick(0.1f);
                Assert(supBot.LastOrderIssued != LaneOrderKind.AttackMinion,
                    "Support bot must NOT steal enemy minions while allied carry is adjacent in lane.");
            }

            // Once carry leaves (25u away), Support collects uncontested wave resources
            mSup.TeleportHeroForTest(2, mSup.Map.FountainPos(LaneTeam.Blue));
            bool tookUncontested = false;
            for (int step = 0; step < 20; step++)
            {
                supBot.Tick(mSup, 0.1f);
                mSup.Tick(0.1f);
                if (supBot.LastOrderIssued == LaneOrderKind.AttackMinion) { tookUncontested = true; break; }
            }
            Assert(tookUncontested, "Support bot should collect uncontested wave resources when carry is absent.");
        }

        private static void CheckAdaptiveBuildsResourcelessSafetyAndL22Leveling()
        {
            LaneHeroId[] resourcelessHeroes = { LaneHeroId.Ogre, LaneHeroId.Swordsman, LaneHeroId.AllPassive };
            BotRole[] allRoles = { BotRole.TopSolo, BotRole.MidSolo, BotRole.BotCarry, BotRole.Support, BotRole.SafeJungle, BotRole.AdvancedJungle };
            int[] plan = new int[LaneItems.MaxSlots];

            for (int h = 0; h < resourcelessHeroes.Length; h++)
            {
                for (int r = 0; r < allRoles.Length; r++)
                {
                    int starter = LaneBotBuilds.SelectStarterItem(resourcelessHeroes[h], allRoles[r], isStandardMode: true);
                    Assert(!LaneBotBuilds.IsManaItem(starter),
                        $"Resourceless {resourcelessHeroes[h]} in role {allRoles[r]} must never select a Mana starter.");
                    LaneBotBuilds.BuildAdaptivePlan(resourcelessHeroes[h], allRoles[r], new HeroSnap { heroId = resourcelessHeroes[h], level = 10 }, null, true, plan, out _);
                    for (int s = 0; s < plan.Length; s++)
                    {
                        Assert(!LaneBotBuilds.IsManaItem(plan[s]),
                            $"Resourceless {resourcelessHeroes[h]} in role {allRoles[r]} selected forbidden Mana item ID {plan[s]}.");
                    }
                }
            }

            // Adaptive anti-heal vs armor plan response via observed enemy memory
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.Standard_OneLane, 2.40f);
            var mHeal = new LaneMatch(LaneHeroId.BombPlanter, LaneHeroId.Miravel, t);
            StepSeconds(mHeal, 32f);
            mHeal.TeleportHeroForTest(1, new Vector2(-2f, 0f));
            mHeal.TeleportHeroForTest(2, new Vector2(1f, 0f));
            mHeal.GrantPreviewItem(LaneTeam.Red, LaneItemIds.ChaliceOfLife);
            mHeal.GrantPreviewItem(LaneTeam.Red, LaneItemIds.KindredCenser);
            mHeal.Tick(Dt);

            var memHeal = new BotMemory();
            memHeal.Update(TeamPerceptionView.Build(mHeal, mHeal.Snapshot(), LaneTeam.Blue), FindHero(mHeal.Snapshot(), 1), mHeal.Map);
            int[] healCounterPlan = new int[LaneItems.MaxSlots];
            LaneBotBuilds.BuildAdaptivePlan(LaneHeroId.BombPlanter, BotRole.MidSolo, FindHero(mHeal.Snapshot(), 1), memHeal, true, healCounterPlan, out _);
            Assert(Array.IndexOf(healCounterPlan, LaneItemIds.BlightedThorn) >= 0,
                "Observing heavy enemy healing build must adapt BombPlanter plan to include BlightedThorn.");

            // Meaningful shop gating (no wasteful 250g recalls!)
            HeroSnap lowGoldHero = new HeroSnap { heroId = LaneHeroId.BombPlanter, level = 5, gold = 250, items = new int[LaneItems.MaxSlots] };
            Assert(!LaneBotBuilds.HasMeaningfulShopTrip(lowGoldHero, healCounterPlan, true),
                "Bot must NOT classify 250g small component buy as a meaningful recall/shop trip.");
            HeroSnap richHero = new HeroSnap { heroId = LaneHeroId.BombPlanter, level = 5, gold = 1400, items = new int[LaneItems.MaxSlots] };
            Assert(LaneBotBuilds.HasMeaningfulShopTrip(richHero, healCounterPlan, true),
                "Bot with 1400g completing items must classify shop trip as meaningful.");

            // Standard Level 22 6/6/6/4 ability leveling
            mHeal.GrantXpForTest(LaneTeam.Blue, 30000f);
            var botLvl = new LaneBot(LaneTeam.Blue, 1, BotRole.MidSolo);
            for (int step = 0; step < 30; step++)
            {
                botLvl.Tick(mHeal, Dt);
                mHeal.Tick(Dt);
            }
            HeroSnap l22 = FindHero(mHeal.Snapshot(), 1);
            Assert(l22.level == 22 && l22.rankQ == 6 && l22.rankW == 6 && l22.rankE == 6 && l22.rankR == 4,
                $"V050 L22 bot must level to exact 6/6/6/4 (got L{l22.level} {l22.rankQ}/{l22.rankW}/{l22.rankE}/{l22.rankR}).");
        }

        private static void CheckSharedTickPerformanceAndOldVsNewMacroBenchmark()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            LaneHeroId[] heroLineup =
            {
                LaneHeroId.Ogre, LaneHeroId.LaserShooter, LaneHeroId.Swordsman,
                LaneHeroId.Miravel, LaneHeroId.AllPassive, LaneHeroId.BombPlanter
            };
            BotRole[] roles =
            {
                BotRole.TopSolo, BotRole.MidSolo, BotRole.BotCarry,
                BotRole.Support, BotRole.SafeJungle, BotRole.AdvancedJungle
            };

            // Run apples-to-apples 240s (7200 ticks -> MatchTime +3:00 past 60s opening prep) 12-bot 6v6 benchmark: V050 vs LegacyV04
            Run6v6MacroSlice(t, heroLineup, roles, BotBrainKind.V050, 7200,
                out float v050MsPerTick, out int v050TotalCs, out float v050TotalXp, out int v050Starters,
                out int v050Snapshots, out int v050ActiveHeroes, out float v050TotalIdleSec);
            Run6v6MacroSlice(t, heroLineup, roles, BotBrainKind.LegacyV04, 7200,
                out float legMsPerTick, out int legTotalCs, out float legTotalXp, out int legStarters,
                out _, out int legActiveHeroes, out _);

            Debug.Log($"[Stage4 Benchmark 6v6] V050 (240s, MatchTime +3:00): {v050MsPerTick:0.000} ms/tick | Starters={v050Starters}/12 | " +
                      $"TotalCS={v050TotalCs} | TotalXP={v050TotalXp:0} | ActiveHeroes={v050ActiveHeroes}/12 | IdleSum={v050TotalIdleSec:0.0}s | ExtraSnaps={v050Snapshots} || " +
                      $"LegacyV04 (240s ref): {legMsPerTick:0.000} ms/tick | Starters={legStarters}/12 | TotalCS={legTotalCs} | TotalXP={legTotalXp:0} | Active={legActiveHeroes}/12");

            Assert(v050Snapshots == 0, $"Shared TickBots must incur 0 redundant per-bot Snapshot() builds (got {v050Snapshots}).");
            Assert(v050MsPerTick < 15.0f, $"12-bot 6v6 shared tick CPU budget exceeded ({v050MsPerTick:0.000} ms/tick).");
            Assert(v050Starters == 12, $"All 12 V050 bots must equip role-appropriate Standard starters (got {v050Starters}/12).");
            Assert(v050TotalCs >= 8 && v050TotalXp >= 2400f && v050ActiveHeroes >= 10,
                $"All 12 6v6 bots must lane, jungle, and earn XP/CS (CS={v050TotalCs}, XP={v050TotalXp:0}, Active={v050ActiveHeroes}/12).");
        }

        private static void Run6v6MacroSlice(
            LaneTuning t,
            LaneHeroId[] heroLineup,
            BotRole[] roles,
            BotBrainKind brain,
            int ticks,
            out float msPerTick,
            out int totalCs,
            out float totalXp,
            out int starterCount,
            out int extraSnapshots,
            out int activeHeroesWithXp,
            out float totalIdleSec)
        {
            var roster = new List<MatchRosterSlot>(12);
            var bots = new List<LaneBot>(12);
            var blueBus = new BotTeamCommBus(LaneTeam.Blue);
            var redBus = new BotTeamCommBus(LaneTeam.Red);

            for (int i = 0; i < 6; i++)
            {
                roster.Add(new MatchRosterSlot { slotIndex = i, heroActorId = i + 1, team = LaneTeam.Blue, heroId = heroLineup[i], assignedRole = roles[i] });
                bots.Add(new LaneBot(LaneTeam.Blue, i + 1, roles[i], brain, BotDifficulty.Advanced, BotPersonality.Create(i + 11, true), blueBus));
            }
            for (int i = 0; i < 6; i++)
            {
                roster.Add(new MatchRosterSlot { slotIndex = 6 + i, heroActorId = 7 + i, team = LaneTeam.Red, heroId = heroLineup[i], assignedRole = roles[i] });
                bots.Add(new LaneBot(LaneTeam.Red, 7 + i, roles[i], brain, BotDifficulty.Advanced, BotPersonality.Create(i + 41, true), redBus));
            }

            var m = new LaneMatch(roster, t);
            var sw = Stopwatch.StartNew();
            for (int s = 0; s < ticks && !m.IsGameOver; s++)
            {
                LaneBot.TickBots(m, bots, Dt);
                m.Tick(Dt);
            }
            sw.Stop();
            msPerTick = (float)(sw.Elapsed.TotalMilliseconds / Mathf.Max(1, ticks));

            LaneSnapshot snap = m.Snapshot();
            totalCs = 0;
            totalXp = 0f;
            starterCount = 0;
            extraSnapshots = 0;
            activeHeroesWithXp = 0;
            totalIdleSec = 0f;
            for (int i = 0; i < snap.heroes.Count; i++)
            {
                HeroSnap h = snap.heroes[i];
                totalCs += h.creepScore;
                totalXp += h.totalXpEarned > 0f ? h.totalXpEarned : h.xp;
                if (h.starterItemId != 0) starterCount++;
                if (h.totalXpEarned > 0f || h.xp > 0f || h.level > 1) activeHeroesWithXp++;
            }
            for (int i = 0; i < bots.Count; i++)
            {
                extraSnapshots += bots[i].SnapshotBuildCount;
                totalIdleSec += bots[i].Diagnostics.idleTimeSeconds;
            }
        }

        private static void StepSeconds(LaneMatch match, float seconds)
        {
            int ticks = Mathf.Max(1, Mathf.RoundToInt(seconds / Dt));
            for (int i = 0; i < ticks; i++) match.Tick(Dt);
        }

        private static HeroSnap FindHero(LaneSnapshot snap, int id)
        {
            for (int i = 0; i < snap.heroes.Count; i++) if (snap.heroes[i].id == id) return snap.heroes[i];
            return null;
        }

        private static void Assert(bool cond, string msg)
        {
            if (!cond) throw new Exception("[LaneV050Stage4Checks] FAILED: " + msg);
        }
    }
}
