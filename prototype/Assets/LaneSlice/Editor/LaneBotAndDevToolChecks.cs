using System;
using System.Collections.Generic;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Moba.LaneSlice
{
    public static class LaneBotAndDevToolChecks
    {
        public static void Run()
        {
            CheckBotRespectsFogOfWar();
            CheckBotStandardShopRecallWardAndCapture();
            CheckAutomatedBvBMatchesStable();
            CheckDevControlsAndMultiplayerLockout();

            Debug.Log("[LaneBotAndDevToolChecks] All 4 Stage I FoW Bot, Macro, 1v1/2v2 BvB & Dev Lockout checks passed.");
        }

        private static void AdvanceUntilGatesOpen(LaneMatch match)
        {
            for (int i = 0; i < 300; i++)
            {
                if (match.Snapshot().baseGatesOpen) return;
                match.Tick(0.25f);
            }
            Assert(match.Snapshot().baseGatesOpen, "Standard match base gates failed to open in test setup.");
        }

        private static void CheckBotRespectsFogOfWar()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.Standard_OneLane, 2.40f);
            var match = new LaneMatch(LaneHeroId.LaserShooter, LaneHeroId.Miravel, t);
            AdvanceUntilGatesOpen(match);

            var blueBot = new LaneBot(LaneTeam.Blue, 1, "Mid");

            // Place Blue Bot and Red Hero far outside vision on an unwarded map (32u apart)
            match.TeleportHeroForTest(1, new Vector2(-12f, 0f));
            match.TeleportHeroForTest(2, new Vector2(20f, 0f));
            match.Tick(0.1f);

            LaneSnapshot hiddenSnap = match.Snapshot();
            HeroSnap redHidden = FindHero(hiddenSnap, 2);
            Assert(!redHidden.visibleToBlue, "Red hero 32u away on unwarded Standard_OneLane must be hidden by Fog of War");

            // Advance past decideAccum (0.24s)
            for (int i = 0; i < 4; i++)
            {
                blueBot.Tick(match, 0.1f);
                match.Tick(0.1f);
            }
            Assert(!blueBot.LastTickSawVisibleEnemy,
                "Bot must NOT detect an enemy hidden behind Fog of War");
            Assert(blueBot.LastOrderIssued != LaneOrderKind.AttackHero &&
                   blueBot.LastOrderIssued != LaneOrderKind.CastQ &&
                   blueBot.LastOrderIssued != LaneOrderKind.CastW &&
                   blueBot.LastOrderIssued != LaneOrderKind.CastE &&
                   blueBot.LastOrderIssued != LaneOrderKind.CastR,
                $"Bot issued aggressive hero order ({blueBot.LastOrderIssued}) without vision!");

            // Drop a Blue Observer ward near Red while Blue is temporarily nearby, then return Blue far back
            match.TeleportHeroForTest(1, new Vector2(18f, 0f));
            match.Tick(0.05f);
            match.EnqueueOrApplyOrder(new LaneOrder
            {
                team = LaneTeam.Blue,
                actorHeroId = 1,
                kind = LaneOrderKind.PlaceObserverWard,
                point = new Vector2(19f, 0f),
            });
            match.TeleportHeroForTest(1, new Vector2(-12f, 0f));
            match.Tick(0.1f);

            LaneSnapshot wardedSnap = match.Snapshot();
            HeroSnap redWarded = FindHero(wardedSnap, 2);
            Assert(redWarded.visibleToBlue, "Observer ward near (19,0) must reveal Red hero at (20,0)");

            for (int i = 0; i < 4; i++)
            {
                blueBot.Tick(match, 0.1f);
                match.Tick(0.1f);
            }
            Assert(blueBot.LastTickSawVisibleEnemy,
                "Bot must detect enemy once ward vision reveals them in Fog of War");
        }

        private static void CheckBotStandardShopRecallWardAndCapture()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.Standard_OneLane, 2.40f);
            var match = new LaneMatch(LaneHeroId.Ogre, LaneHeroId.Miravel, t);
            var blueBot = new LaneBot(LaneTeam.Blue, 1, "Mid");

            // 1. Starter item auto-buy in fountain
            blueBot.Tick(match, 0.1f);
            match.Tick(0.1f);
            HeroSnap self0 = FindHero(match.Snapshot(), 1);
            Assert(self0.starterItemId != 0, "Standard bot in fountain must purchase a permanent starter item");

            AdvanceUntilGatesOpen(match);

            // 2. Low-HP bot far from enemy initiates 10s Recall
            match.TeleportHeroForTest(1, new Vector2(-10f, 0f));
            match.TeleportHeroForTest(2, new Vector2(45f, 0f));
            match.Tick(0.1f);
            match.SetHeroHpForTest(LaneTeam.Blue, 90f);
            for (int i = 0; i < 4; i++)
            {
                blueBot.Tick(match, 0.1f);
                match.Tick(0.1f);
            }
            HeroSnap recallingSelf = FindHero(match.Snapshot(), 1);
            Assert(recallingSelf.phase == LanePhase.Recalling || blueBot.LastOrderIssued == LaneOrderKind.Recall,
                "Low-HP bot safely out of combat on Standard map must initiate Recall");

            // 3. Ward placement when forward (>26u from fountain) and healthy
            var match2 = new LaneMatch(LaneHeroId.Ogre, LaneHeroId.Miravel, t);
            var bot2 = new LaneBot(LaneTeam.Blue, 1, "Mid");
            AdvanceUntilGatesOpen(match2);
            match2.TeleportHeroForTest(1, new Vector2(-4f, 0f));
            match2.TeleportHeroForTest(2, new Vector2(60f, 0f));
            for (int i = 0; i < 95; i++)
            {
                bot2.Tick(match2, 0.1f);
                match2.Tick(0.1f);
                if (match2.Snapshot().wards.Count > 0) break;
            }
            Assert(match2.Snapshot().wards.Count > 0,
                "Standard bot roaming forward with ward charges must place Observer/Sentry wards");

            // 4. Objective 99% Capture contest response (Prosperity exists on Standard_OneLane)
            int monId = match2.ForceSpawnMajorObjectiveForTest(MajorObjectiveKind.Prosperity);
            match2.DealDirectMonsterDamageForTest(monId, 1, 999999f);
            match2.Tick(0.1f);
            MajorObjectiveSnap mo0 = FindObjective(match2.Snapshot(), MajorObjectiveKind.Prosperity);
            Assert(mo0 != null && mo0.phase == MajorObjectivePhase.Capturing, "Prosperity pit should enter Capturing phase");

            match2.TeleportHeroForTest(1, new Vector2(mo0.x, mo0.y + 10f));
            match2.TeleportHeroForTest(2, new Vector2(70f, 0f));
            for (int i = 0; i < 80; i++)
            {
                bot2.Tick(match2, 0.1f);
                match2.Tick(0.1f);
            }
            MajorObjectiveSnap moAfter = FindObjective(match2.Snapshot(), MajorObjectiveKind.Prosperity);
            Assert(moAfter != null && (moAfter.phase == MajorObjectivePhase.Respawning || moAfter.captureProgress > 0.1f),
                $"Bot within contest radius should enter pit and capture toward 99% (phase={moAfter?.phase}, progress={moAfter?.captureProgress:0.00})");
        }

        private static void CheckAutomatedBvBMatchesStable()
        {
            // Case A: 1v1 BvB on Standard_OneLane
            LaneTuning t1 = LaneRulesetPresets.Create(MatchModeId.Standard_OneLane, 2.40f);
            var m1 = new LaneMatch(LaneHeroId.Ogre, LaneHeroId.Miravel, t1);
            var bots1 = new[]
            {
                new LaneBot(LaneTeam.Blue, 1, "Mid"),
                new LaneBot(LaneTeam.Red, 2, "Mid"),
            };
            for (int s = 0; s < 1800; s++)
            {
                for (int b = 0; b < bots1.Length; b++) bots1[b].Tick(m1, 0.1f);
                m1.Tick(0.1f);
                if (m1.IsGameOver) break;
            }
            LaneSnapshot snap1 = m1.Snapshot();
            Assert(snap1.heroes.Count == 2, "1v1 BvB must maintain 2 heroes");
            int totalCs1 = 0;
            for (int i = 0; i < snap1.heroes.Count; i++)
            {
                HeroSnap h = snap1.heroes[i];
                AssertValidHeroState(h, "1v1 BvB");
                totalCs1 += h.creepScore;
                Assert(h.gold > t1.startingGold || h.items[0] != 0 || h.starterItemId != 0,
                    $"1v1 BvB hero {h.id} failed to accumulate gold/items");
            }
            Assert(totalCs1 > 0 || snap1.heroes[0].xp > 100f || snap1.heroes[1].xp > 100f,
                "1v1 BvB bots must engage lane waves and earn XP/CS");

            // Case B: 2v2 BvB on Standard_TwoLane (Top + Bot bots)
            LaneTuning t2 = LaneRulesetPresets.Create(MatchModeId.Standard_TwoLane, 2.40f);
            var roster = new List<MatchRosterSlot>
            {
                new MatchRosterSlot { slotIndex = 0, heroActorId = 1, peerId = -1, team = LaneTeam.Blue, heroId = LaneHeroId.Swordsman, control = RosterControlKind.Bot, displayName = "B1" },
                new MatchRosterSlot { slotIndex = 1, heroActorId = 2, peerId = -1, team = LaneTeam.Blue, heroId = LaneHeroId.LaserShooter, control = RosterControlKind.Bot, displayName = "B2" },
                new MatchRosterSlot { slotIndex = 2, heroActorId = 3, peerId = -1, team = LaneTeam.Red, heroId = LaneHeroId.Ogre, control = RosterControlKind.Bot, displayName = "R1" },
                new MatchRosterSlot { slotIndex = 3, heroActorId = 4, peerId = -1, team = LaneTeam.Red, heroId = LaneHeroId.Miravel, control = RosterControlKind.Bot, displayName = "R2" },
            };
            var m2 = new LaneMatch(roster, t2);
            var bots2 = new[]
            {
                new LaneBot(LaneTeam.Blue, 1, "Top"),
                new LaneBot(LaneTeam.Blue, 2, "Bot"),
                new LaneBot(LaneTeam.Red, 3, "Top"),
                new LaneBot(LaneTeam.Red, 4, "Bot"),
            };
            for (int s = 0; s < 1800; s++)
            {
                for (int b = 0; b < bots2.Length; b++) bots2[b].Tick(m2, 0.1f);
                m2.Tick(0.1f);
                if (m2.IsGameOver) break;
            }
            LaneSnapshot snap2 = m2.Snapshot();
            Assert(snap2.heroes.Count == 4, "2v2 BvB must maintain all 4 heroes");
            float sumXp = 0f;
            for (int i = 0; i < snap2.heroes.Count; i++)
            {
                HeroSnap h = snap2.heroes[i];
                AssertValidHeroState(h, "2v2 BvB");
                sumXp += h.xp;
            }
            Assert(sumXp > 400f, $"2v2 BvB bots failed to earn combat XP across lanes (sumXp={sumXp:0.0})");
        }

        private static void CheckDevControlsAndMultiplayerLockout()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.Standard_TwoLane, 2.40f);
            var devMatch = new LaneMatch(LaneHeroId.Miravel, LaneHeroId.Ogre, t);
            devMatch.allowDevCheats = true;
            devMatch.Tick(0.1f);
            HeroSnap before = FindHero(devMatch.Snapshot(), 1);
            int waveBefore = devMatch.Snapshot().waveNumber;

            // Put Q rank up & verify DevResetCooldowns + DevGrantGold + DevGrantXp + DevSpawnWave + DevSpawnObjective
            devMatch.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.W });
            devMatch.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.DevGrantGold, param = 1000 });
            devMatch.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.DevGrantXp, param = 1000 });
            devMatch.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.DevSpawnWave });
            devMatch.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.DevSpawnObjective, param = 0 });
            devMatch.Tick(0.1f);

            // Trigger W cooldown then DevResetCooldowns
            devMatch.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.CastW, point = new Vector2(0f, 0f) });
            devMatch.Tick(0.2f);
            devMatch.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.DevResetCooldowns });
            devMatch.Tick(0.05f);

            LaneSnapshot afterDevSnap = devMatch.Snapshot();
            HeroSnap afterDevHero = FindHero(afterDevSnap, 1);
            MajorObjectiveSnap siegeAfter = FindObjective(afterDevSnap, MajorObjectiveKind.Siege);
            Assert(afterDevHero.gold >= before.gold + 1000, "DevGrantGold must add gold when allowDevCheats = true");
            Assert(afterDevHero.level > before.level, $"DevGrantXp must advance hero level when allowDevCheats = true (before L{before.level}, after L{afterDevHero.level})");
            Assert(afterDevHero.cdW <= 0.01f, "DevResetCooldowns must clear active cooldowns when allowDevCheats = true");
            Assert(afterDevSnap.waveNumber > waveBefore, "DevSpawnWave must increment wave count when allowDevCheats = true");
            Assert(siegeAfter != null && siegeAfter.phase == MajorObjectivePhase.Alive,
                "DevSpawnObjective(0) must spawn Siege when allowDevCheats = true");

            // Now verify strict lockout when allowDevCheats = false (connected multiplayer)
            var mpMatch = new LaneMatch(LaneHeroId.Miravel, LaneHeroId.Ogre, t);
            mpMatch.allowDevCheats = false;
            mpMatch.Tick(0.1f);
            HeroSnap mpBefore = FindHero(mpMatch.Snapshot(), 1);
            int mpWaveBefore = mpMatch.Snapshot().waveNumber;
            mpMatch.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.W });
            mpMatch.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.CastW, point = new Vector2(0f, 0f) });
            mpMatch.Tick(0.15f);
            float mpCdBefore = FindHero(mpMatch.Snapshot(), 1).cdW;

            mpMatch.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.DevGrantGold, param = 1000 });
            mpMatch.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.DevGrantXp, param = 1000 });
            mpMatch.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.DevResetCooldowns });
            mpMatch.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.DevSpawnWave });
            mpMatch.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.DevSpawnObjective, param = 0 });
            mpMatch.Tick(0.05f);

            LaneSnapshot mpAfterSnap = mpMatch.Snapshot();
            HeroSnap mpAfter = FindHero(mpAfterSnap, 1);
            MajorObjectiveSnap mpSiege = FindObjective(mpAfterSnap, MajorObjectiveKind.Siege);
            Assert(mpAfter.gold < mpBefore.gold + 500, "DevGrantGold MUST be ignored when allowDevCheats = false");
            Assert(mpAfter.level == mpBefore.level && mpAfter.xp < mpBefore.xp + 50f, "DevGrantXp MUST be ignored when allowDevCheats = false");
            Assert(mpCdBefore <= 0f || mpAfter.cdW > 0.5f, "DevResetCooldowns MUST be ignored when allowDevCheats = false");
            Assert(mpAfterSnap.waveNumber == mpWaveBefore, "DevSpawnWave MUST be ignored when allowDevCheats = false");
            Assert(mpSiege == null || mpSiege.phase != MajorObjectivePhase.Alive,
                "DevSpawnObjective MUST be ignored when allowDevCheats = false");
        }

        private static void AssertValidHeroState(HeroSnap h, string label)
        {
            Assert(!float.IsNaN(h.x) && !float.IsNaN(h.y) && !float.IsNaN(h.hp) && !float.IsNaN(h.mana),
                $"{label} hero {h.id} produced NaN state!");
        }

        private static HeroSnap FindHero(LaneSnapshot snap, int actorId)
        {
            for (int i = 0; i < snap.heroes.Count; i++)
            {
                if (snap.heroes[i].id == actorId) return snap.heroes[i];
            }
            return null;
        }

        private static MajorObjectiveSnap FindObjective(LaneSnapshot snap, MajorObjectiveKind kind)
        {
            if (snap.majorObjectives == null) return null;
            for (int i = 0; i < snap.majorObjectives.Count; i++)
            {
                if (snap.majorObjectives[i].kind == kind) return snap.majorObjectives[i];
            }
            return null;
        }

        private static void Assert(bool cond, string message)
        {
            if (!cond) throw new Exception("[LaneBotAndDevToolChecks] FAILED: " + message);
        }
    }
}
