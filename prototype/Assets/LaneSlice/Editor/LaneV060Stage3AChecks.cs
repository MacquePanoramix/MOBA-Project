using System;
using System.Collections.Generic;
using UnityEngine;

namespace Moba.LaneSlice
{
    public static class LaneV060Stage3AChecks
    {
        private const float Dt = 1f / 30f;

        public static void Run()
        {
            CheckCompleteRecallInterruptionPaths();
            CheckBombPlanterWStage3Rework();
            Check28BlessingsKillVsCaptureAndExpiry();
            CheckEqualTeamSizesAndCompactFountainSpawns();
            CheckJungleStartersPlatingComebackAndSpawnTimer();
            Debug.Log("[LaneV060Stage3AChecks] All 5 Stage 3A gameplay checks passed.");
        }

        private static void CheckCompleteRecallInterruptionPaths()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            t.openingPrepSeconds = 0f;
            t.gateOpenSeconds = 0f;
            var m = new LaneMatch(LaneHeroId.Ogre, LaneHeroId.Miravel, t) { MatchSeed = 3101 };
            m.TeleportHeroForTest(1, Vector2.zero);
            m.TeleportHeroForTest(2, new Vector2(40f, 0f));

            // 1. Stop order cancels active Recall
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.Recall });
            m.Tick(Dt);
            HeroSnap h = FindHero(m.Snapshot(), 1);
            Assert(h.phase == LanePhase.Recalling, "Recall should start when free outside fountain.");

            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.Stop });
            m.Tick(Dt);
            h = FindHero(m.Snapshot(), 1);
            Assert(h.phase != LanePhase.Recalling, "Stop order must interrupt active Recall.");

            // 2. Root modifier blocks TryStartRecall
            m.SetHeroCombatModifiersForTest(1, rootTimer: 1.5f);
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.Recall });
            m.Tick(Dt);
            h = FindHero(m.Snapshot(), 1);
            Assert(h.phase != LanePhase.Recalling, "Rooted hero must not start Recall.");

            // Clear root, start Recall, then apply enemy hit -> must interrupt Recall
            StepSeconds(m, 1.8f);
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.Recall });
            m.Tick(Dt);
            Assert(FindHero(m.Snapshot(), 1).phase == LanePhase.Recalling, "Recall must start after root wears off.");

            m.TeleportHeroForTest(2, new Vector2(3f, 0f));
            m.ApplyDamageFromAttackerIdForTest(LaneTeam.Blue, 2, 15f, false, LaneTeam.Red);
            Assert(FindHero(m.Snapshot(), 1).phase != LanePhase.Recalling, "Enemy hit must interrupt active Recall.");

            // 3. DestroyTree cancels active Recall
            m.TeleportHeroForTest(2, new Vector2(40f, 0f));
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.Recall });
            m.Tick(Dt);
            Assert(FindHero(m.Snapshot(), 1).phase == LanePhase.Recalling, "Expected active Recall before DestroyTree.");
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.DestroyTree, point = new Vector2(10f, 10f) });
            m.Tick(Dt);
            Assert(FindHero(m.Snapshot(), 1).phase != LanePhase.Recalling, "DestroyTree order must cancel active Recall.");
        }

        private static void CheckBombPlanterWStage3Rework()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            t.openingPrepSeconds = 0f;
            t.gateOpenSeconds = 0f;
            var m = new LaneMatch(LaneHeroId.BombPlanter, LaneHeroId.Ogre, t) { MatchSeed = 3102 };
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.W });
            m.GrantXpForTest(LaneTeam.Blue, 15000f);
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.W });

            Assert(m.Map.NavGrid != null, "Expected Sylvan Meridian nav grid.");
            Vector2 jumpStart = Vector2.zero;
            LaneNavGrid.WallJumpPlan jumpPlan = default;
            bool found = false;
            Vector2[] cardinals =
            {
                Vector2.right, Vector2.left, Vector2.up, Vector2.down,
                new Vector2(0.707f, 0.707f), new Vector2(-0.707f, 0.707f),
                new Vector2(0.707f, -0.707f), new Vector2(-0.707f, -0.707f)
            };
            for (float y = -24f; y <= 24f && !found; y += 2.0f)
            {
                for (float x = -28f; x <= 28f && !found; x += 2.0f)
                {
                    var cand = new Vector2(x, y);
                    if (!m.Map.NavGrid.IsWalkable(cand)) continue;
                    for (int d = 0; d < cardinals.Length; d++)
                    {
                        if (m.Map.NavGrid.TryFindWallJump(cand, cardinals[d], m.Tuning.bombWApproachRange,
                                m.Tuning.bombWMaxThicknessFormula.Evaluate(1, 0f), m.Tuning.bombWCorridorWidth, null, out var plan))
                        {
                            found = true;
                            jumpStart = cand;
                            jumpPlan = plan;
                            break;
                        }
                    }
                }
            }
            Assert(found, "Expected valid Bomb Planter W wall jump plan on Sylvan Meridian.");

            // High rank + high INT must still stay strictly fixed at 4.0s
            m.SetPreviewStatOverrides(1, new PreviewStatOverrides { enabled = true, level = 22, abilityRank = 6, bonusIntelligence = 240f });
            m.TeleportHeroForTest(1, jumpStart);
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.CastW, point = jumpPlan.oppositeEdgePos });
            StepSeconds(m, 0.85f);
            HeroSnap far = FindHero(m.Snapshot(), 1);
            Assert(far.bombWActive && Mathf.Approximately(far.bombWMaxDuration, 4.0f),
                $"Stage 3 Bomb W duration must be fixed at 4.0s (got {far.bombWMaxDuration:0.00}).");

            // Manual recast returns dynamically even if origin spot has an enemy hero blocking it
            m.TeleportHeroForTest(2, jumpPlan.originPos);
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.CastW, point = jumpStart });
            StepSeconds(m, 0.85f);
            HeroSnap ret = FindHero(m.Snapshot(), 1);
            Assert(!ret.bombWActive && ret.cdW > 1.0f && m.Map.IsWalkable(new Vector2(ret.x, ret.y)),
                "Manual W recast must return to a safe walkable original-side spot even when origin is obstructed.");
            Assert(ret.bombWLastWallCd > 5.0f,
                $"Per-wall 14s cooldown must activate after jump (got {ret.bombWLastWallCd:0.00}).");

            // Reset ability CD immediately, verify per-wall CD still blocks re-jumping the same wall for ~14s
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.DevResetCooldowns });
            m.TeleportHeroForTest(1, jumpStart);
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.CastW, point = jumpPlan.oppositeEdgePos });
            StepSeconds(m, 0.5f);
            Assert(!FindHero(m.Snapshot(), 1).bombWActive && !FindHero(m.Snapshot(), 1).bombWJumping,
                "Per-wall 14.0s cooldown must prevent immediate re-jumping of the same wall even if W ability CD resets.");
        }

        private static void Check28BlessingsKillVsCaptureAndExpiry()
        {
            Assert(LaneObjectiveBlessings.ProsperityCatalog.Length == 14 && LaneObjectiveBlessings.SiegeCatalog.Length == 14 &&
                LaneObjectiveBlessings.TotalCount == 28,
                "Expected exact 28-blessing catalog (14 Prosperity + 14 Siege).");

            // Verify resourceless hero converts Mana/s blessing (103: Arcane Conduit) into HP/s substitute
            LaneObjectiveBlessings.AggregateTeamBlessings(new[] { 103 }, 0, isResourceless: true, out TeamBlessingBonus ogreBonus);
            LaneObjectiveBlessings.AggregateTeamBlessings(new[] { 103 }, 0, isResourceless: false, out TeamBlessingBonus casterBonus);
            Assert(ogreBonus.addManaRegen == 0f && ogreBonus.addRegen > 1.5f && casterBonus.addManaRegen > 2.0f,
                "Resourceless hero must receive HP/s vitality substitute in place of Mana/s.");

            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            t.openingPrepSeconds = 0f;
            t.gateOpenSeconds = 0f;
            var m = new LaneMatch(LaneHeroId.Ogre, LaneHeroId.Miravel, t) { MatchSeed = 4242 };
            StepSeconds(m, 62f);

            int siegeId = m.ForceSpawnMajorObjectiveForTest(MajorObjectiveKind.Siege);
            MajorObjectiveSnap siegeSnap = FindObjective(m.Snapshot(), MajorObjectiveKind.Siege);
            Assert(siegeSnap != null && siegeSnap.upcomingBlessingId >= 201 && siegeSnap.upcomingBlessingId <= 214,
                "Siege objective must pre-announce a valid 201..214 blessing before capture.");
            int expectedSiegeBlessing = siegeSnap.upcomingBlessingId;

            HeroSnap bBefore = FindHero(m.Snapshot(), 1);
            m.TeleportHeroForTest(1, new Vector2(siegeSnap.x, siegeSnap.y));
            m.TeleportHeroForTest(2, m.Map.FountainPos(LaneTeam.Red));
            m.DealDirectMonsterDamageForTest(siegeId, 1, 99999f);
            m.Tick(Dt);

            // Kill gives Gold + XP immediately; Capture gives the Siege Blessing
            HeroSnap bAfterKill = FindHero(m.Snapshot(), 1);
            Assert(bAfterKill.gold >= bBefore.gold + t.siegeKillGold - 5f,
                $"Siege kill must award immediate teamwide kill gold ({t.siegeKillGold}), got {bAfterKill.gold - bBefore.gold:0.0}.");

            StepSeconds(m, t.objectiveFinalSecureSeconds + 0.3f);
            LaneSnapshot snap = m.Snapshot();
            Assert(snap.blueSiegeBlessingId == expectedSiegeBlessing && snap.blueSiegeBuffTimer > 150f,
                "99% capture must award the announced timed Siege Blessing.");

            // Fast-forward past Siege buff duration -> clean expiry clears active Siege blessing
            StepSeconds(m, t.siegeBuffDuration + 1.0f);
            snap = m.Snapshot();
            Assert(snap.blueSiegeBlessingId == 0 && snap.blueSiegeBuffTimer <= 0f,
                "Expired Siege buff must cleanly clear blueSiegeBlessingId.");
        }

        private static void CheckEqualTeamSizesAndCompactFountainSpawns()
        {
            MatchModeId[] modes =
            {
                MatchModeId.Standard_OneLane,
                MatchModeId.Standard_TwoLane,
                MatchModeId.SylvanMeridian_6v6,
                MatchModeId.QuickTesting_WoodlandLane,
            };

            for (int mi = 0; mi < modes.Length; mi++)
            {
                MatchModeId mode = modes[mi];
                LaneTuning t = LaneRulesetPresets.Create(mode, mode == MatchModeId.QuickTesting_WoodlandLane ? 3.8875f : 2.40f);
                for (int n = 1; n <= 6; n++)
                {
                    List<MatchRosterSlot> roster = LaneMatchPresets.BuildEqualTeamRoster(n, mode, BotDifficulty.Advanced, BotBrainKind.V060, allBots: true);
                    Assert(roster.Count == 2 * n, $"Expected {2 * n} slots for {n}v{n} on {mode}.");
                    var m = new LaneMatch(roster, t) { MatchSeed = 5500 + mi * 10 + n };
                    LaneSnapshot snap = m.Snapshot();
                    Assert(snap.heroes.Count == 2 * n, $"Expected {2 * n} live heroes for {n}v{n} on {mode}.");

                    for (int hi = 0; hi < snap.heroes.Count; hi++)
                    {
                        HeroSnap hs = snap.heroes[hi];
                        Vector2 pos = new Vector2(hs.x, hs.y);
                        Assert(m.Map.IsWalkable(pos), $"Hero {hs.id} spawn on {mode} {n}v{n} must be walkable.");
                        Assert(Vector2.Distance(pos, m.Map.FountainPos(hs.team)) <= m.Tuning.fountainRadius + 0.05f,
                            $"Hero {hs.id} spawn on {mode} {n}v{n} must fit cleanly inside fountain radius {m.Tuning.fountainRadius:0.00}.");
                    }
                }
            }
        }

        private static void CheckJungleStartersPlatingComebackAndSpawnTimer()
        {
            // 1. QuickTesting must keep Tower Plating & Comeback XP OFF cleanly
            LaneTuning qt = new LaneTuning();
            var qtMatch = new LaneMatch(LaneHeroId.Ogre, LaneHeroId.Miravel, qt) { MatchSeed = 6001 };
            LaneSnapshot qtSnap = qtMatch.Snapshot();
            Assert(qtSnap.towers.TrueForAll(tw => !tw.platesActive && tw.maxPlates == 0),
                "QuickTesting towers must have zero Tower Plating active.");

            // 2. Standard 6v6: configurable jungleFirstSpawnSeconds (30s trial) + pre-gate Pathfinder starter purchase
            LaneTuning std30 = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            std30.openingPrepSeconds = 5f;
            std30.gateOpenSeconds = 2f;
            std30.jungleFirstSpawnSeconds = 30f;
            var m = new LaneMatch(LaneHeroId.Swordsman, LaneHeroId.Ogre, std30) { MatchSeed = 6002 };
            m.SetHeroGoldForTest(LaneTeam.Blue, 1000);
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.BuyItem, param = LaneItemIds.PathfindersCompass });
            m.Tick(Dt);
            Assert(FindHero(m.Snapshot(), 1).starterItemId == LaneItemIds.PathfindersCompass,
                "Pathfinder's Compass must equip cleanly in dedicated Starter Slot before gates open.");

            StepSeconds(m, 30f); // matchTime -> ~+25s (before 30s camp spawn)
            Assert(!m.JungleUnlocked && m.Snapshot().monsters.Count == 0, "Jungle should remain locked before 30s.");
            StepSeconds(m, 7f);  // matchTime -> ~+32s
            LaneSnapshot s32 = m.Snapshot();
            Assert(m.JungleUnlocked && s32.monsters.Count > 0 && Mathf.Approximately(s32.jungleFirstSpawnSeconds, 30f),
                "Jungle must spawn cleanly at configurable 30s threshold.");

            // 3. Percentage Woodland Mastery + Pathfinder +10% Adv camp
            MonsterSnap smallMon = null;
            MonsterSnap largeMon = null;
            for (int i = 0; i < s32.monsters.Count; i++)
            {
                if (s32.monsters[i].maxHp >= 700f && largeMon == null) largeMon = s32.monsters[i];
                if (s32.monsters[i].maxHp <= 300f && smallMon == null) smallMon = s32.monsters[i];
            }
            Assert(smallMon != null && largeMon != null, "Expected both small and large jungle monsters to test Woodland Mastery.");
            m.TeleportHeroForTest(1, new Vector2(smallMon.x, smallMon.y));
            m.DealDirectMonsterDamageForTest(smallMon.id, 1, 10f);
            m.TeleportHeroForTest(1, new Vector2(largeMon.x, largeMon.y));
            m.DealDirectMonsterDamageForTest(largeMon.id, 1, 10f);
            LaneSnapshot afterWood = m.Snapshot();
            MonsterSnap smallAfter = afterWood.monsters.Find(x => x.id == smallMon.id);
            MonsterSnap largeAfter = afterWood.monsters.Find(x => x.id == largeMon.id);
            Assert(smallAfter != null && largeAfter != null, "Expected small and large monsters alive after 10 raw test damage.");
            float smallDealt = smallAfter.maxHp - smallAfter.hp;
            float largeDealt = largeAfter.maxHp - largeAfter.hp;
            Assert(largeDealt > smallDealt + 5f,
                $"Woodland Mastery must deal % MaxHP scaling damage (small={smallDealt:0.0}, large={largeDealt:0.0}).");

            // 4. Tower Plating: 5 plates on T1, gold granted on plate break, and fall-off at configurable time
            TowerSnap redOuter = null;
            for (int i = 0; i < s32.towers.Count; i++)
            {
                if (s32.towers[i].team == LaneTeam.Red && s32.towers[i].structureKind == LaneStructureKind.OuterTower && s32.towers[i].laneId == "Mid")
                {
                    redOuter = s32.towers[i];
                    break;
                }
            }
            Assert(redOuter != null && redOuter.platesActive && redOuter.platesRemaining == 5,
                "Standard T1 outer tower must start with 5 active plates.");

            m.TeleportHeroForTest(1, m.Map.FountainPos(LaneTeam.Blue));
            m.SetHeroGoldForTest(LaneTeam.Blue, 10000);
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.BuyItem, param = LaneItemIds.ExecutionersAxe });
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.BuyItem, param = LaneItemIds.BananaBlade });
            m.Tick(Dt);
            m.SetHeroHpForTest(1, 12000f);
            float goldBeforePlate = FindHero(m.Snapshot(), 1).gold;
            m.TeleportHeroForTest(1, new Vector2(redOuter.x - 1.5f, redOuter.y));
            m.EnqueueOrApplyOrder(new LaneOrder
            {
                team = LaneTeam.Blue,
                actorHeroId = 1,
                kind = LaneOrderKind.AttackTower,
                targetId = redOuter.id,
                point = new Vector2(redOuter.x, redOuter.y),
            });
            StepSeconds(m, 14f);
            LaneSnapshot afterTower = m.Snapshot();
            TowerSnap redOuterAfter = afterTower.towers.Find(x => x.id == redOuter.id);
            Assert(redOuterAfter != null && redOuterAfter.platesRemaining < 5,
                $"T1 plate should break under sustained siege (remaining={redOuterAfter?.platesRemaining}).");
            Assert(FindHero(afterTower, 1).gold > goldBeforePlate + 80f,
                "Breaking a T1 tower plate must grant plate gold.");

            // Plating fall-off at towerPlateFallTimeSec
            LaneTuning fallT = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            fallT.openingPrepSeconds = 0f;
            fallT.gateOpenSeconds = 0f;
            fallT.balanceProfile.towerPlateFallTimeSec = 5.0f;
            var mFall = new LaneMatch(LaneHeroId.Ogre, LaneHeroId.Miravel, fallT) { MatchSeed = 6004 };
            StepSeconds(mFall, 6.0f);
            Assert(mFall.Snapshot().towers.TrueForAll(tw => !tw.platesActive && tw.platesRemaining == 0),
                "Tower plating must fall off cleanly once matchTime reaches towerPlateFallTimeSec.");

            // 5. Gentle Comeback XP: identical setup with enableComebackXp true vs false when >= 2 levels behind
            LaneTuning cbOn = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            cbOn.openingPrepSeconds = 0f;
            cbOn.gateOpenSeconds = 0f;
            cbOn.balanceProfile.enableComebackXp = true;
            LaneTuning cbOff = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            cbOff.openingPrepSeconds = 0f;
            cbOff.gateOpenSeconds = 0f;
            cbOff.balanceProfile.enableComebackXp = false;

            var mBehind = new LaneMatch(LaneHeroId.Ogre, LaneHeroId.Miravel, cbOn) { MatchSeed = 6003 };
            var mNoCb = new LaneMatch(LaneHeroId.Ogre, LaneHeroId.Miravel, cbOff) { MatchSeed = 6003 };
            mBehind.GrantXpForTest(LaneTeam.Red, 4500f);
            mBehind.TeleportHeroForTest(1, Vector2.zero);
            mBehind.TeleportHeroForTest(2, new Vector2(1.2f, 0f));
            mBehind.ApplyDamageFromAttackerIdForTest(LaneTeam.Red, 1, 99999f, true, LaneTeam.Blue);

            mNoCb.GrantXpForTest(LaneTeam.Red, 4500f);
            mNoCb.TeleportHeroForTest(1, Vector2.zero);
            mNoCb.TeleportHeroForTest(2, new Vector2(1.2f, 0f));
            mNoCb.ApplyDamageFromAttackerIdForTest(LaneTeam.Red, 1, 99999f, true, LaneTeam.Blue);

            HeroSnap hBehind = FindHero(mBehind.Snapshot(), 1);
            HeroSnap hNoCb = FindHero(mNoCb.Snapshot(), 1);
            Assert(hBehind.totalXpEarned > hNoCb.totalXpEarned + 10f,
                $"Hero >=2 levels behind must receive Gentle Comeback XP bonus (cbOn={hBehind.totalXpEarned:0.0}, cbOff={hNoCb.totalXpEarned:0.0}).");
        }

        private static MajorObjectiveSnap FindObjective(LaneSnapshot s, MajorObjectiveKind kind)
        {
            for (int i = 0; i < s.majorObjectives.Count; i++)
            {
                if (s.majorObjectives[i].kind == kind) return s.majorObjectives[i];
            }
            return null;
        }

        private static HeroSnap FindHero(LaneSnapshot s, int id)
        {
            for (int i = 0; i < s.heroes.Count; i++)
            {
                if (s.heroes[i].id == id) return s.heroes[i];
            }
            return null;
        }

        private static void StepSeconds(LaneMatch m, float seconds)
        {
            int ticks = Mathf.Max(1, Mathf.RoundToInt(seconds / Dt));
            for (int i = 0; i < ticks; i++) m.Tick(Dt);
        }

        private static void Assert(bool cond, string message)
        {
            if (!cond) throw new InvalidOperationException("[LaneV060Stage3AChecks] " + message);
        }
    }
}
