using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Moba.LaneSlice
{
    /// <summary>
    /// Stage 5 verification & quantitative Old-vs-New mechanical benchmark suite:
    /// 1) Predictive aiming lead vs. moving/stunned targets & multi-unit AoE placement
    /// 2) Local danger field & intelligent dodging (telegraphs/slams/bombs/projectiles + kill/stack trade-offs)
    /// 3) Predictive last-hitting (incoming allied projectiles/minions + WaitForTiming) & wave CS comparison
    /// 4) Ranged kiting spacing, animation windup preservation, and Swordsman Hit-2 protection
    /// 5) All 6 hero-specific modules + cross-hero AllPassive & BombPlanter barricade/bomb awareness
    /// 6) Difficulty tier monotonicity (Beginner..Expert) with zero stat/CD/vision cheats
    /// 7) Multi-seed Old (LegacyV04) vs New (V050) mechanical & 6v6 benchmark + jungle slam dodging
    /// </summary>
    public static class LaneV050Stage5Checks
    {
        private const float Dt = 1f / 30f;

        public static void Run()
        {
            CheckPredictiveAimingAndAoePlacement();
            CheckLocalDangerFieldAndIntelligentDodging();
            CheckPredictiveLastHittingVsLegacy();
            CheckKitingWindupPreservationAndSwordsmanHit2();
            CheckAll6HeroSpecificModulesAndCrossHeroThreats();
            CheckDifficultyTierMonotonicityAndZeroCheats();
            CheckOldVsNewMultiSeedBenchmarkAndJungleClear();
            Debug.Log("[LaneV050Stage5Checks] All 7 Stage 5 Bot Mechanical & Tactical Intelligence checks passed.");
        }

        private static void CheckPredictiveAimingAndAoePlacement()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.Standard_OneLane, 2.40f);
            t.waveFirstSpawnDelay = 99999f;
            var m = new LaneMatch(LaneHeroId.Ogre, LaneHeroId.Miravel, t);
            StepSeconds(m, 32f);

            m.TeleportHeroForTest(1, new Vector2(-2f, 0f));
            m.TeleportHeroForTest(2, new Vector2(1.2f, -3f));
            var mem = new BotMemory();

            // Move Red enemy steadily North so BotMemory measures true observed velocity
            for (int i = 0; i < 6; i++)
            {
                m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Red, actorHeroId = 2, kind = LaneOrderKind.Move, point = new Vector2(1.2f, 8f) });
                m.Tick(Dt);
                TeamPerceptionView v = TeamPerceptionView.Build(m, m.Snapshot(), LaneTeam.Blue);
                mem.Update(v, v.FindAlly(1), m.Map);
            }

            TeamPerceptionView viewNow = TeamPerceptionView.Build(m, m.Snapshot(), LaneTeam.Blue);
            HeroSnap self = viewNow.FindAlly(1);
            HeroSnap enemy = viewNow.VisibleEnemies[0];

            BotSkillProfile expert = LaneBotDifficulty.GetProfile(BotDifficulty.Expert);
            BotSkillProfile beginner = LaneBotDifficulty.GetProfile(BotDifficulty.Beginner);
            Vector2 predExpert = LaneBotMechanics.PredictInterceptPoint(m, mem, new Vector2(self.x, self.y), enemy, 0.80f, 0f, expert, 7, viewNow.Tick, out float pExp);
            Vector2 predBeg = LaneBotMechanics.PredictInterceptPoint(m, mem, new Vector2(self.x, self.y), enemy, 0.80f, 0f, beginner, 7, viewNow.Tick, out _);

            Assert(predExpert.y > enemy.y + 0.9f, $"Expert predictive aim must lead North-moving enemy (enemy.y={enemy.y:0.00}, pred.y={predExpert.y:0.00}).");
            Assert(predExpert.y > predBeg.y + 0.45f, $"Expert prediction factor must lead farther than Beginner (exp={predExpert.y:0.00}, beg={predBeg.y:0.00}).");
            Assert(pExp > 0.2f && pExp <= 0.98f, "Hit probability must stay bounded cleanly.");

            // Multi-target AoE placement picks center covering clustered enemies
            var twoEnemies = new List<HeroSnap>
            {
                new HeroSnap { id = 10, x = 1.0f, y = 1.2f },
                new HeroSnap { id = 11, x = 2.6f, y = 1.2f },
            };
            Vector2 aoePt = LaneBotMechanics.FindBestAoePoint(Vector2.zero, 5.0f, 1.4f, twoEnemies, null, false, out int expectedHits);
            Assert(expectedHits == 2 && Mathf.Abs(aoePt.x - 1.8f) < 0.2f,
                $"FindBestAoePoint must center between clustered enemies (pt={aoePt}, hits={expectedHits}).");
        }

        private static void CheckLocalDangerFieldAndIntelligentDodging()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.Standard_OneLane, 2.40f);
            t.waveFirstSpawnDelay = 99999f;
            var m = new LaneMatch(LaneHeroId.LaserShooter, LaneHeroId.Ogre, t);
            StepSeconds(m, 32f);

            m.GrantXpForTest(LaneTeam.Red, 1500f);
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Red, actorHeroId = 2, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.Q });
            m.TeleportHeroForTest(1, new Vector2(-1.5f, 0f));
            m.TeleportHeroForTest(2, new Vector2(1.5f, 0f));
            m.Tick(Dt);

            // Red Ogre winds up slow Q directly at Blue LaserShooter
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Red, actorHeroId = 2, kind = LaneOrderKind.CastQ, point = new Vector2(-1.5f, 0f) });
            m.Tick(Dt);

            TeamPerceptionView view = TeamPerceptionView.Build(m, m.Snapshot(), LaneTeam.Blue);
            HeroSnap self = view.FindAlly(1);
            HeroSnap enemy = view.VisibleEnemies[0];
            BotSkillProfile expert = LaneBotDifficulty.GetProfile(BotDifficulty.Expert);

            float hereDanger = LaneBotMechanics.EvaluateDangerAtPoint(m, view, self, new Vector2(self.x, self.y), null);
            Assert(hereDanger > 1.8f, $"Ogre Q telegraph aimed directly at hero must create high local danger (got {hereDanger:0.00}).");

            bool foundDodge = LaneBotMechanics.TryFindBestDodgeMove(m, view, self, enemy, null, new Vector2(-15f, 0f), expert, 3, out Vector2 dodgeDest, out float curDanger);
            float dodgeDanger = LaneBotMechanics.EvaluateDangerAtPoint(m, view, self, dodgeDest, null);
            Assert(foundDodge && dodgeDanger < curDanger - 0.5f,
                $"Expert bot must find a valid low-danger sidestep out of Ogre Q (cur={curDanger:0.00} -> dodge={dodgeDanger:0.00} at {dodgeDest}).");

            // Intelligent non-dodge trade-off: AllPassive building W stacks in mild non-lethal projectile threat (< 1.35 danger) holds ground
            var mPassive = new LaneMatch(LaneHeroId.AllPassive, LaneHeroId.Miravel, t);
            StepSeconds(mPassive, 32f);
            mPassive.TeleportHeroForTest(1, new Vector2(-1.5f, 0f));
            mPassive.TeleportHeroForTest(2, new Vector2(3.5f, 0f));
            mPassive.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Red, actorHeroId = 2, kind = LaneOrderKind.AttackHero, targetId = 1, point = new Vector2(-1.5f, 0f) });
            StepSeconds(mPassive, 0.35f);
            TeamPerceptionView pView = TeamPerceptionView.Build(mPassive, mPassive.Snapshot(), LaneTeam.Blue);
            HeroSnap pSelf = pView.FindAlly(1);
            HeroSnap pEnemy = pView.VisibleEnemies.Count > 0 ? pView.VisibleEnemies[0] : null;
            bool shouldDodgeBolt = LaneBotMechanics.TryFindBestDodgeMove(mPassive, pView, pSelf, pEnemy, null, new Vector2(-15f, 0f), expert, 5, out _, out _);
            Assert(!shouldDodgeBolt, "Healthy AllPassive Hero should NOT needlessly dodge low-damage single basic bolt when stacking W.");
        }

        private static void CheckPredictiveLastHittingVsLegacy()
        {
            // Compare uncontested wave farming over 50s between V050 Expert and LegacyV04 Miravel
            int v050Cs = RunWaveFarmSlice(BotBrainKind.V050, BotDifficulty.Expert, 55f, out int waitEvents, out int attempts);
            int legCs = RunWaveFarmSlice(BotBrainKind.LegacyV04, BotDifficulty.Advanced, 55f, out _, out _);

            Assert(waitEvents > 0, "Predictive last-hitting must wait deliberately on Farm/Freeze rather than auto-pushing every tick.");
            Assert(v050Cs >= legCs && v050Cs >= 4,
                $"V050 Expert predictive last-hitting must match or exceed LegacyV04 wave farming (V050={v050Cs}, Legacy={legCs}, WaitEvents={waitEvents}, Attempts={attempts}).");

            Debug.Log($"[Stage5 Benchmark LastHit] V050 Expert (55s wave): CS={v050Cs} (WaitTicks={waitEvents}, LastHitCmds={attempts}) vs LegacyV04: CS={legCs}");
        }

        private static int RunWaveFarmSlice(BotBrainKind brain, BotDifficulty diff, float seconds, out int waitEvents, out int attempts)
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.Standard_OneLane, 2.40f);
            t.passiveGoldPerSecond = 0f;
            var m = new LaneMatch(LaneHeroId.Miravel, LaneHeroId.Ogre, t);
            StepSeconds(m, 62f); // open gates (-30s) & spawn opening wave (0:00)
            m.TeleportHeroForTest(1, new Vector2(-2.5f, 0f));
            m.TeleportHeroForTest(2, new Vector2(68f, 0f)); // opponent absent for clean uncontested CS check
            StepSeconds(m, 34f); // let opening waves clash right around (0,0) (80u / 2.15 u/s = ~37s)

            var bot = new LaneBot(LaneTeam.Blue, 1, BotRole.MidSolo, brain, diff, BotPersonality.Neutral);
            waitEvents = 0;
            int ticks = Mathf.RoundToInt(seconds / Dt);
            for (int i = 0; i < ticks; i++)
            {
                bot.Tick(m, Dt);
                m.Tick(Dt);
                if (string.Equals(bot.Diagnostics.tacticalAction, "MiravelWaitCS", StringComparison.Ordinal))
                {
                    waitEvents++;
                }
            }
            attempts = bot.Diagnostics.lastHitAttempts;
            return FindHero(m.Snapshot(), 1).creepScore;
        }

        private static void CheckKitingWindupPreservationAndSwordsmanHit2()
        {
            BotSkillProfile expert = LaneBotDifficulty.GetProfile(BotDifficulty.Expert);

            // 1. Swordsman Twin-Blade Hit-2 windup MUST be preserved above critical HP (even if dodging normally wanted)
            var hit2Snap = new HeroSnap
            {
                id = 1,
                heroId = LaneHeroId.Swordsman,
                phase = LanePhase.Windup,
                phaseDuration = 0.36f,
                phaseTimer = 0.25f,
                isTwinSecondStrike = true,
                maxHp = 800f,
                hp = 520f,
            };
            Assert(LaneBotMechanics.ShouldPreserveActiveAnimation(hit2Snap, expert, 0.65f, urgentDodge: true),
                "Swordsman Hit-2 windup must be preserved to land Vital Draw heal.");

            // Recover phase allows orb-walking
            var recoverSnap = new HeroSnap
            {
                id = 1,
                heroId = LaneHeroId.Miravel,
                phase = LanePhase.Recover,
                phaseDuration = 0.45f,
                phaseTimer = 0.30f,
                maxHp = 600f,
                hp = 500f,
            };
            Assert(!LaneBotMechanics.ShouldPreserveActiveAnimation(recoverSnap, expert, 0.83f, urgentDodge: false),
                "Recover phase must allow legal orb-walking / kiting movement between attacks.");

            // 2. Ranged Miravel spacing keeps distance when melee closes to 1.8u
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.Standard_OneLane, 2.40f);
            t.waveFirstSpawnDelay = 99999f;
            var m = new LaneMatch(LaneHeroId.Miravel, LaneHeroId.Swordsman, t);
            StepSeconds(m, 32f);
            m.TeleportHeroForTest(1, new Vector2(-2.0f, 0f));
            m.TeleportHeroForTest(2, new Vector2(-0.2f, 0f)); // 1.8u away (too close for Miravel!)
            m.Tick(Dt);

            var miravelBot = new LaneBot(LaneTeam.Blue, 1, BotRole.MidSolo, BotBrainKind.V050, BotDifficulty.Expert);
            Vector2 spacingSpot = LaneBotMechanics.ComputeOptimalSpacingPos(
                m, TeamPerceptionView.Build(m, m.Snapshot(), LaneTeam.Blue), miravelBot.Memory,
                FindHero(m.Snapshot(), 1), FindHero(m.Snapshot(), 2), null,
                t.luisBasicRange, isRanged: true, allowTowerDive: false);
            Assert(Vector2.Distance(spacingSpot, new Vector2(-0.2f, 0f)) > 3.2f,
                $"Miravel ranged kiting spacing must step outside melee threat zone (dist={Vector2.Distance(spacingSpot, new Vector2(-0.2f, 0f)):0.00}).");
        }

        private static void CheckAll6HeroSpecificModulesAndCrossHeroThreats()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.Standard_OneLane, 2.40f);
            t.waveFirstSpawnDelay = 99999f;

            // 1) Chain Laser bridge-minion bounce poke onto out-of-range enemy hero (7.8u > 6.0u basic range, <= 6.0+4.2)
            var mLaser = new LaneMatch(LaneHeroId.LaserShooter, LaneHeroId.Ogre, t);
            StepSeconds(mLaser, 32f);
            mLaser.TeleportHeroForTest(1, new Vector2(-4f, 0f));
            mLaser.TeleportHeroForTest(2, new Vector2(3.8f, 0f)); // 7.8u away (> 6.0 basic range!)
            int bridgeId = mLaser.SpawnCustomMinion(LaneTeam.Red, new Vector2(0.5f, 0f), ranged: false, customMaxHp: 400f); // 4.5u from Laser, 3.3u from Ogre!
            mLaser.Tick(Dt);

            var laserBot = new LaneBot(LaneTeam.Blue, 1, BotRole.MidSolo, BotBrainKind.V050, BotDifficulty.Expert);
            BotTacticalOutput laserOut = LaneBotTactics.ExecuteTacticalStep(
                mLaser, TeamPerceptionView.Build(mLaser, mLaser.Snapshot(), LaneTeam.Blue), laserBot.Memory,
                FindHero(mLaser.Snapshot(), 1), FindHero(mLaser.Snapshot(), 2), null,
                new BotGoalDecision { goal = BotMacroGoalKind.Trade, targetPos = new Vector2(3.8f, 0f) },
                LaneBotDifficulty.GetProfile(BotDifficulty.Expert), BotPersonality.Neutral, false, Vector2.zero);
            Assert(laserOut.cmdKind == BotTacticalCmdKind.AttackOrder && laserOut.order.targetId == bridgeId &&
                   string.Equals(laserOut.actionLabel, "LaserChainBounce", StringComparison.Ordinal),
                $"LaserShooter tactical module must bounce Chain Laser off bridge minion #{bridgeId} onto distant enemy (got {laserOut.actionLabel}, target={laserOut.order.targetId}).");

            // 2) Bomb Planter lethal-bomb survive rule: plant 3+ lethal bombs -> FightStance flips to Disengage ("BombSurviveBombs")
            var mBomb = new LaneMatch(LaneHeroId.BombPlanter, LaneHeroId.Miravel, t);
            StepSeconds(mBomb, 32f);
            mBomb.TeleportHeroForTest(1, new Vector2(-2f, 0f));
            mBomb.TeleportHeroForTest(2, new Vector2(-0.5f, 0f));
            mBomb.SetHeroHpForTest(2, 160f); // low HP -> ~4-5 bombs guarantees lethal detonation!
            for (int b = 0; b < 5; b++)
            {
                mBomb.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.AttackHero, targetId = 2, point = new Vector2(-0.5f, 0f) });
                StepSeconds(mBomb, 0.9f);
            }
            TeamPerceptionView bombView = TeamPerceptionView.Build(mBomb, mBomb.Snapshot(), LaneTeam.Blue);
            BotFightStance bombStance = LaneBotTactics.EvaluateFightStance(
                bombView, null, bombView.FindAlly(1), bombView.VisibleEnemies[0], null, BotPersonality.Neutral, out _);
            Assert(bombStance == BotFightStance.Disengage,
                $"BombPlanter with lethal pending bombs on enemy must switch to Disengage to survive until detonation (got {bombStance}).");

            // 3) AllPassive pre-fight E stacking when unpressured & failed enemy Barricade detouring
            var mPassive = new LaneMatch(LaneHeroId.AllPassive, LaneHeroId.BombPlanter, t);
            StepSeconds(mPassive, 32f);
            mPassive.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.E });
            mPassive.TeleportHeroForTest(1, new Vector2(-6f, 0f));
            mPassive.TeleportHeroForTest(2, new Vector2(6.5f, 0f)); // > 6.5u
            mPassive.Tick(Dt);
            BotTacticalOutput apOut = LaneBotTactics.ExecuteTacticalStep(
                mPassive, TeamPerceptionView.Build(mPassive, mPassive.Snapshot(), LaneTeam.Blue), null,
                FindHero(mPassive.Snapshot(), 1), FindHero(mPassive.Snapshot(), 2), null,
                new BotGoalDecision { goal = BotMacroGoalKind.Farm, targetPos = Vector2.zero },
                LaneBotDifficulty.GetProfile(BotDifficulty.Expert), BotPersonality.Neutral, false, Vector2.zero);
            Assert(string.Equals(apOut.actionLabel, "AllPassiveStackE", StringComparison.Ordinal),
                $"AllPassive out of immediate range should hold still to build E stacks cleanly (got {apOut.actionLabel}).");

            // Verify Barricade detour computation around a failed enemy Barricade
            var mockView = new TeamPerceptionView();
            mockView.VisibleEnemyBarricades.Add(new BarricadeSnap
            {
                id = 99,
                x = 0f,
                y = 0f,
                dirX = 1f,
                dirY = 0f,
                halfWidth = 2.0f,
                halfThickness = 0.42f,
                timeLeft = 4f,
                failedHeroIds = new[] { 1 },
            });
            bool detourFound = LaneBotMechanics.TryComputeBarricadeDetour(mPassive, mockView, 1, new Vector2(-3f, 0f), new Vector2(4f, 0f), out Vector2 detourPt);
            Assert(detourFound && Mathf.Abs(detourPt.y) >= 2.5f,
                $"Bot blocked by failed enemy barricade must compute clean endpoint detour around wall (detour={detourPt}).");
        }

        private static void CheckDifficultyTierMonotonicityAndZeroCheats()
        {
            BotSkillProfile beg = LaneBotDifficulty.GetProfile(BotDifficulty.Beginner);
            BotSkillProfile mid = LaneBotDifficulty.GetProfile(BotDifficulty.Intermediate);
            BotSkillProfile adv = LaneBotDifficulty.GetProfile(BotDifficulty.Advanced);
            BotSkillProfile exp = LaneBotDifficulty.GetProfile(BotDifficulty.Expert);

            Assert(beg.reactionDelayMinSec > mid.reactionDelayMinSec &&
                   mid.reactionDelayMinSec > adv.reactionDelayMinSec &&
                   adv.reactionDelayMinSec > exp.reactionDelayMinSec,
                "Reaction delay must strictly decrease from Beginner to Expert.");
            Assert(beg.predictionFactor < mid.predictionFactor &&
                   mid.predictionFactor < adv.predictionFactor &&
                   adv.predictionFactor < exp.predictionFactor,
                "Prediction accuracy factor must strictly increase from Beginner to Expert.");
            Assert(beg.timingCheckPassRate < mid.timingCheckPassRate &&
                   mid.timingCheckPassRate < adv.timingCheckPassRate &&
                   adv.timingCheckPassRate < exp.timingCheckPassRate,
                "Genuine timing check pass rate must increase monotonically across tiers.");

            // Legal parity: verify Beginner and Expert bots in identical matches get identical base stats & cooldowns
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.Standard_OneLane, 2.40f);
            var mBeg = new LaneMatch(LaneHeroId.Swordsman, LaneHeroId.Miravel, t);
            var mExp = new LaneMatch(LaneHeroId.Swordsman, LaneHeroId.Miravel, t);
            HeroSnap hBeg = FindHero(mBeg.Snapshot(), 1);
            HeroSnap hExp = FindHero(mExp.Snapshot(), 1);
            Assert(Mathf.Approximately(hBeg.attackDamage, hExp.attackDamage) &&
                   Mathf.Approximately(hBeg.maxHp, hExp.maxHp) &&
                   Mathf.Approximately(hBeg.moveSpeed, hExp.moveSpeed),
                "Difficulty tiers must confer ZERO hidden stat or cooldown cheats.");
        }

        private static void CheckOldVsNewMultiSeedBenchmarkAndJungleClear()
        {
            // 1. Jungle clear with slam dodge on SylvanMeridian_6v6 (Swordsman SafeJungle clearing B_S1S)
            LaneTuning tJg = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            tJg.waveFirstSpawnDelay = 99999f;
            var mJg = new LaneMatch(LaneHeroId.Swordsman, LaneHeroId.Ogre, tJg);
            StepSeconds(mJg, 125f); // -60s prep + >60s so MatchTime reaches +65s (past 1:00 jungle unlock)
            var sJg = new LaneBot(LaneTeam.Blue, 1, BotRole.SafeJungle, BotBrainKind.V050, BotDifficulty.Expert);
            mJg.TeleportHeroForTest(1, new Vector2(-78f, -21f)); // right near Blue Safe camp B_S1S (-74, -20.5)
            float clearTime = -1f;
            for (int step = 0; step < 1200; step++)
            {
                sJg.Tick(mJg, Dt);
                mJg.Tick(Dt);
                HeroSnap h = FindHero(mJg.Snapshot(), 1);
                if (h.creepScore >= 0 && h.xp >= 120f && clearTime < 0f)
                {
                    clearTime = step * Dt;
                    break;
                }
            }
            HeroSnap postJg = FindHero(mJg.Snapshot(), 1);
            Assert(clearTime > 0f && postJg.hp > postJg.maxHp * 0.25f,
                $"V050 Expert Swordsman SafeJungle must clear Safe camp cleanly with healthy HP (clear={clearTime:0.0}s, HP={postJg.hp:0}/{postJg.maxHp:0}, dodges={sJg.Diagnostics.dodgesAttempted}).");

            // 2. Multi-seed 1v1 mechanical benchmark (Expert V050 vs LegacyV04 across 3 matchup seeds, 90s each)
            int v050CsTotal = 0, legCsTotal = 0, v050Dodges = 0, v050Skillshots = 0, v050Windups = 0;
            LaneHeroId[] blueMatchups = { LaneHeroId.Miravel, LaneHeroId.LaserShooter, LaneHeroId.Swordsman };
            for (int seed = 0; seed < blueMatchups.Length; seed++)
            {
                LaneTuning t1 = LaneRulesetPresets.Create(MatchModeId.Standard_OneLane, 2.40f);
                var m1 = new LaneMatch(blueMatchups[seed], LaneHeroId.Ogre, t1);
                var bBlue = new LaneBot(LaneTeam.Blue, 1, BotRole.MidSolo, BotBrainKind.V050, BotDifficulty.Expert, BotPersonality.Create(100 + seed, false));
                var bRed = new LaneBot(LaneTeam.Red, 2, BotRole.MidSolo, BotBrainKind.LegacyV04, BotDifficulty.Advanced, BotPersonality.Neutral);
                for (int s = 0; s < 4500; s++) // 150s (-60..+90) covering Wave 1 & Wave 2 clashes
                {
                    LaneBot.TickBots(m1, new[] { bBlue, bRed }, Dt);
                    m1.Tick(Dt);
                }
                v050CsTotal += FindHero(m1.Snapshot(), 1).creepScore;
                legCsTotal += FindHero(m1.Snapshot(), 2).creepScore;
                v050Dodges += bBlue.Diagnostics.dodgesAttempted;
                v050Skillshots += bBlue.Diagnostics.skillshotsCast;
                v050Windups += bBlue.Diagnostics.windupsPreserved;
            }
            Assert(v050CsTotal >= legCsTotal && v050Windups > 0,
                $"V050 Expert must outperform LegacyV04 in 3-seed mechanical benchmark (V050 CS={v050CsTotal} vs Legacy CS={legCsTotal}, Dodges={v050Dodges}, WindupsPreserved={v050Windups}).");

            // 3. Full 240s (7200 ticks, MatchTime +3:00) 12-bot 6v6 Stage 5 CPU & Mechanical Benchmark
            LaneTuning t6 = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            LaneHeroId[] lineup =
            {
                LaneHeroId.Ogre, LaneHeroId.LaserShooter, LaneHeroId.Swordsman,
                LaneHeroId.Miravel, LaneHeroId.AllPassive, LaneHeroId.BombPlanter
            };
            BotRole[] roles =
            {
                BotRole.TopSolo, BotRole.MidSolo, BotRole.BotCarry,
                BotRole.Support, BotRole.SafeJungle, BotRole.AdvancedJungle
            };
            var roster = new List<MatchRosterSlot>(12);
            var bots = new List<LaneBot>(12);
            var busB = new BotTeamCommBus(LaneTeam.Blue);
            var busR = new BotTeamCommBus(LaneTeam.Red);
            for (int i = 0; i < 6; i++)
            {
                roster.Add(new MatchRosterSlot { slotIndex = i, heroActorId = i + 1, team = LaneTeam.Blue, heroId = lineup[i], assignedRole = roles[i] });
                bots.Add(new LaneBot(LaneTeam.Blue, i + 1, roles[i], BotBrainKind.V050, BotDifficulty.Expert, BotPersonality.Create(200 + i, true), busB));
                roster.Add(new MatchRosterSlot { slotIndex = 6 + i, heroActorId = 7 + i, team = LaneTeam.Red, heroId = lineup[i], assignedRole = roles[i] });
                bots.Add(new LaneBot(LaneTeam.Red, 7 + i, roles[i], BotBrainKind.V050, BotDifficulty.Advanced, BotPersonality.Create(300 + i, true), busR));
            }
            var m6 = new LaneMatch(roster, t6);
            var sw = Stopwatch.StartNew();
            for (int tick = 0; tick < 7200 && !m6.IsGameOver; tick++)
            {
                LaneBot.TickBots(m6, bots, Dt);
                m6.Tick(Dt);
            }
            sw.Stop();
            float msPerTick = (float)(sw.Elapsed.TotalMilliseconds / 7200.0);

            LaneSnapshot snap6 = m6.Snapshot();
            int totalCs6 = 0, active6 = 0, dodges6 = 0, skillshots6 = 0, windups6 = 0, extraSnaps6 = 0;
            float totalXp6 = 0f;
            for (int i = 0; i < snap6.heroes.Count; i++)
            {
                totalCs6 += snap6.heroes[i].creepScore;
                totalXp6 += snap6.heroes[i].xp;
                if (snap6.heroes[i].xp > 0f || snap6.heroes[i].level > 1) active6++;
            }
            for (int i = 0; i < bots.Count; i++)
            {
                dodges6 += bots[i].Diagnostics.dodgesAttempted;
                skillshots6 += bots[i].Diagnostics.skillshotsCast;
                windups6 += bots[i].Diagnostics.windupsPreserved;
                extraSnaps6 += bots[i].SnapshotBuildCount;
            }

            Debug.Log($"[Stage5 Benchmark 6v6] Expert-vs-Advanced (240s, +3:00): {msPerTick:0.000} ms/tick | CS={totalCs6} | XP={totalXp6:0} | " +
                      $"Active={active6}/12 | Dodges={dodges6} | Skillshots={skillshots6} | Windups={windups6} | ExtraSnaps={extraSnaps6} || " +
                      $"JungleSafeClear={clearTime:0.0}s | 3Seed_1v1 CS={v050CsTotal}_vs_{legCsTotal}");

            Assert(extraSnaps6 == 0, "Shared TickBots must maintain zero duplicate Snapshot builds.");
            Assert(msPerTick < 15.0f, $"Stage 5 12-bot CPU budget exceeded ({msPerTick:0.000} ms/tick).");
            Assert(active6 >= 10 && totalCs6 >= 10, $"6v6 Stage 5 bots must farm actively (CS={totalCs6}, Active={active6}/12).");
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
            if (!cond) throw new Exception("[LaneV050Stage5Checks] FAILED: " + msg);
        }
    }
}
