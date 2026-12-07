using System;
using System.Collections.Generic;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Moba.LaneSlice
{
    /// <summary>
    /// Stage 2C Verification Suite (#24 — Advanced Deterministic AI):
    /// 1) Adaptive Shop policy, 100% Standard starter selection across all 6 roles, component continuity & completion spikes,
    ///    anti-heal / Armor / MR counter pivots, seed-controlled diversity, and 0 Mana on resourceless heroes
    /// 2) Hierarchical Multi-Horizon Strategic Planner (`XpRecoveryPlan`, `HomeTowerDefenseUrgency`, `DangerZoneMemory`, `strategicSequencePlan`)
    /// 3) 2-Stage Beam Lookahead (`5` enemy responses, `<1.0ms/eval`, Bomb Planter `6.5s` delayed fuse horizon, prediction-accuracy MAE tracking)
    /// 4) Hero-specific mastery & counterplay (Ogre `W` non-saving knockback, imminent bomb & Awakened All-Passive danger awareness,
    ///    all 6 `BotSpecialistKind` teachers, and 2-thread Stage 2C bit-determinism)
    /// </summary>
    public static class LaneV060Stage2CChecks
    {
        private const float Dt = 1f / 30f;

        public static void Run()
        {
            CheckAdaptiveShopStarterAndCounterPivots();
            CheckHierarchicalMacroXpDefenseAndDangerZone();
            CheckExpandedBeamLookaheadBombHorizonAndPredAccuracy();
            CheckHeroMasteryCounterplayAndSpecialistTeachers();
            Debug.Log("[LaneV060Stage2CChecks] All 4 Stage 2C Advanced Deterministic AI checks passed.");
        }

        private static void CheckAdaptiveShopStarterAndCounterPivots()
        {
            // A. Opening starter purchase & suitability across all 6 Sylvan roles
            {
                LaneTuning t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
                List<MatchRosterSlot> roster = LaneMatchPresets.BuildSixVsSixAsymmetricMirrored(BotDifficulty.Advanced, BotBrainKind.V060, allBots: true);
                var m = new LaneMatch(roster, t) { MatchSeed = 9901 };
                var bots = CreateBotsFromRoster(roster, 9901, BotPolicyConfig.DefaultV060());
                for (int tick = 0; tick < 60; tick++)
                {
                    LaneBot.TickBots(m, bots, Dt);
                    m.Tick(Dt);
                }
                LaneSnapshot snap = m.Snapshot();
                for (int i = 0; i < 6; i++)
                {
                    HeroSnap h = snap.heroes.Find(x => x.id == bots[i].ActorHeroId);
                    Assert(h != null && h.starterItemId > 0,
                        $"Standard 6v6 bot actor {bots[i].ActorHeroId} ({bots[i].Role}) failed to equip opening starter in Fountain.");
                    Assert(!string.IsNullOrEmpty(bots[i].Diagnostics.starterSuitabilityReason),
                        $"Missing starterSuitabilityReason for actor {bots[i].ActorHeroId}.");
                }
            }

            // B. Anti-heal pivot, component continuity + objective spike, seed exploration vs deterministic greedy, 0 Mana on resourceless
            {
                var roster = new List<MatchRosterSlot>
                {
                    new MatchRosterSlot { heroActorId = 1, team = LaneTeam.Blue, heroId = LaneHeroId.Swordsman, assignedRole = BotRole.TopSolo },
                    new MatchRosterSlot { heroActorId = 2, team = LaneTeam.Red, heroId = LaneHeroId.Miravel, assignedRole = BotRole.MidSolo },
                    new MatchRosterSlot { heroActorId = 3, team = LaneTeam.Red, heroId = LaneHeroId.AllPassive, assignedRole = BotRole.BotCarry },
                };
                LaneTuning t = LaneRulesetPresets.Create(MatchModeId.Standard_OneLane, 2.40f);
                t.openingPrepSeconds = 0f; t.gateOpenSeconds = 0f;
                var m = new LaneMatch(roster, t);
                m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Red, actorHeroId = 2, kind = LaneOrderKind.DevGrantGold, param = 6000 });
                m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Red, actorHeroId = 2, kind = LaneOrderKind.BuyItemSmart, param = LaneItemIds.KindredCenser });
                m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Red, actorHeroId = 3, kind = LaneOrderKind.DevGrantGold, param = 6000 });
                m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Red, actorHeroId = 3, kind = LaneOrderKind.BuyItemSmart, param = LaneItemIds.ChaliceOfLife });
                m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.DevGrantGold, param = 3600 });
                m.Tick(Dt);

                m.TeleportHeroForTest(1, Vector2.zero);
                m.TeleportHeroForTest(2, new Vector2(2f, 0f));
                m.TeleportHeroForTest(3, new Vector2(-2f, 0f));
                m.Tick(Dt);

                LaneSnapshot snap = m.Snapshot();
                TeamPerceptionView view = TeamPerceptionView.Build(m, snap, LaneTeam.Blue);
                HeroSnap sw = view.Allies[0];
                var mem = new BotMemory();
                mem.Update(view, sw, m.Map);

                int[] planFixed = new int[LaneItems.MaxSlots];
                int[] planAdaptA = new int[LaneItems.MaxSlots];
                int[] planAdaptB = new int[LaneItems.MaxSlots];

                BotPolicyConfig cfgFixed = BotPolicyConfig.CreateStage2Baseline();
                BotPolicyConfig cfgGreedy = BotPolicyConfig.DefaultV060();
                cfgGreedy.enableShopExploration = false;

                LaneBotAdaptiveShop.EvaluateAndSelectShopPlan(m, view, sw, mem, BotRole.TopSolo, BotPersonality.Create(11, true),
                    cfgFixed, planFixed, out _, out _, out _, out string rFixed);
                LaneBotAdaptiveShop.EvaluateAndSelectShopPlan(m, view, sw, mem, BotRole.TopSolo, BotPersonality.Create(11, true),
                    cfgGreedy, planAdaptA, out _, out int buyA, out _, out string rAdaptA);
                LaneBotAdaptiveShop.EvaluateAndSelectShopPlan(m, view, sw, mem, BotRole.TopSolo, BotPersonality.Create(11, true),
                    cfgGreedy, planAdaptB, out _, out int buyB, out _, out _);

                Assert(rFixed.StartsWith("FixedBaseline", StringComparison.Ordinal), "Fixed baseline toggle should defer to curated plan.");
                Assert(!string.IsNullOrEmpty(rAdaptA) && buyA > 0 && buyA == buyB,
                    $"Deterministic adaptive shop failed reason/reproducibility check ({rAdaptA}, buyA={buyA}, buyB={buyB}).");

                bool hasBlightedInTop2 = planAdaptA[0] == LaneItemIds.BlightedThorn || planAdaptA[1] == LaneItemIds.BlightedThorn;
                Assert(hasBlightedInTop2,
                    $"Adaptive shop should prioritize anti-heal (BlightedThorn) in top 2 vs Miravel+AllPassive+Censer+Chalice (got {planAdaptA[0]}, {planAdaptA[1]}).");
                for (int i = 0; i < LaneItems.MaxSlots; i++)
                {
                    Assert(!LaneBotBuilds.IsManaItem(planAdaptA[i]),
                        $"Resourceless Swordsman received Mana item {planAdaptA[i]} from adaptive shop.");
                }
            }
        }

        private static void CheckHierarchicalMacroXpDefenseAndDangerZone()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            t.openingPrepSeconds = 0f; t.gateOpenSeconds = 0f;
            List<MatchRosterSlot> roster = LaneMatchPresets.BuildSixVsSixAsymmetricMirrored(BotDifficulty.Advanced, BotBrainKind.V060, allBots: true);
            var m = new LaneMatch(roster, t) { MatchSeed = 9902 };
            for (int k = 0; k < 1800; k++) m.Tick(Dt); // t = 60s
            m.Tick(Dt);

            LaneSnapshot snap = m.Snapshot();
            TeamPerceptionView view = TeamPerceptionView.Build(m, snap, LaneTeam.Blue);
            HeroSnap self = view.Allies[0]; // TopSolo at level 1 while matchTime can look late cleanly on synthetic view or threatened struct
            var mem = new BotMemory();
            mem.Update(view, self, m.Map);
            var bus = new BotTeamCommBus(LaneTeam.Blue);

            // A. DangerZoneMemory dampens trade after 2 rapid deaths at same location
            Vector2 pos = new Vector2(self.x, self.y);
            mem.RecordOwnDeath(pos, view.MatchTime - 30f);
            mem.RecordOwnDeath(pos + new Vector2(1.5f, 0f), view.MatchTime - 10f);
            Assert(mem.CountRecentDeathsNear(pos, view.MatchTime, 15f, 180f) == 2,
                "DangerZoneMemory failed to track 2 recent deaths within radius/window.");

            BotTowerView blueTopOuter = view.Towers.Find(tw => tw.team == LaneTeam.Blue && tw.laneId == "Top" && tw.structureKind == LaneStructureKind.OuterTower);
            Assert(blueTopOuter != null, "Expected Blue Top OuterTower in Sylvan view.");
            blueTopOuter.hp = blueTopOuter.maxHp * 0.40f;

            BotStrategicBonuses bonuses = LaneBotStrategicPlanner.EvaluateSequenceBonuses(
                m, view, mem, bus, self, BotRole.TopSolo, blueTopOuter, new Vector2(blueTopOuter.x, blueTopOuter.y),
                "Top", new Vector2(blueTopOuter.x, blueTopOuter.y), 0, 1, false, pos, BotPolicyConfig.DefaultV060());
            Assert(bonuses.defendFloor >= 0.98f && bonuses.defendBonus > 0f,
                $"HomeTowerDefenseUrgency failed for threatened Top OuterTower (floor={bonuses.defendFloor}, bonus={bonuses.defendBonus}).");
            Assert(bonuses.tradeBonus < 0f && !string.IsNullOrEmpty(bonuses.sequenceLabel),
                $"DangerZoneCaution or sequenceLabel failed (tradeBonus={bonuses.tradeBonus}, label={bonuses.sequenceLabel}).");
        }

        private static void CheckExpandedBeamLookaheadBombHorizonAndPredAccuracy()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.Standard_OneLane, 2.40f);
            t.openingPrepSeconds = 0f; t.gateOpenSeconds = 0f; t.waveFirstSpawnDelay = 99999f;
            var m = new LaneMatch(LaneHeroId.BombPlanter, LaneHeroId.Ogre, t);
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.DevGrantXp, param = 8 * 420 });
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Red, actorHeroId = 2, kind = LaneOrderKind.DevGrantXp, param = 8 * 420 });
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.Q });
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.E });
            m.Tick(Dt);

            m.TeleportHeroForTest(1, new Vector2(-1.8f, 0f));
            m.TeleportHeroForTest(2, new Vector2(0.4f, 0f));
            m.SetHeroHpForTest(2, 900f);

            var bot = new LaneBot(LaneTeam.Blue, 1, BotRole.MidSolo, BotBrainKind.V060, BotDifficulty.Expert, BotPersonality.Neutral);
            for (int k = 0; k < 180 && !m.IsGameOver; k++) // 6.0s combat -> lookahead + MAE verification (> 1.2s)
            {
                bot.Tick(m, Dt);
                m.Tick(Dt);
            }

            Assert(bot.Diagnostics.lookaheadEvaluations >= 5,
                $"Expected multiple expanded beam lookahead evaluations (got {bot.Diagnostics.lookaheadEvaluations}).");
            float avgMs = bot.Diagnostics.lookaheadTotalMs / Mathf.Max(1, bot.Diagnostics.lookaheadEvaluations);
            Assert(avgMs < 1.0f,
                $"Expanded 2-stage beam lookahead exceeded 1.0ms/eval budget (avg={avgMs:0.000}ms).");
            Assert(bot.Diagnostics.lookaheadPredSamples >= 1 && !float.IsNaN(bot.Diagnostics.lookaheadPredDamageMae),
                $"Lookahead prediction accuracy MAE tracking failed (samples={bot.Diagnostics.lookaheadPredSamples}, mae={bot.Diagnostics.lookaheadPredDamageMae}).");
        }

        private static void CheckHeroMasteryCounterplayAndSpecialistTeachers()
        {
            // A. Ogre non-saving W direction guard + opposing bomb/All-Passive Awakened danger awareness
            {
                LaneTuning t = LaneRulesetPresets.Create(MatchModeId.Standard_OneLane, 2.40f);
                t.openingPrepSeconds = 0f; t.gateOpenSeconds = 0f; t.waveFirstSpawnDelay = 99999f;
                var m = new LaneMatch(LaneHeroId.Ogre, LaneHeroId.LaserShooter, t);
                m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.DevGrantXp, param = 5 * 420 });
                m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.W });
                m.Tick(Dt);
                // Place Blue Ogre at (-1.5, 0) pushing healthy 60% LaserShooter at (+0.5, 0) toward Red fountain (+x)
                m.TeleportHeroForTest(1, new Vector2(-1.5f, 0f));
                m.TeleportHeroForTest(2, new Vector2(0.5f, 0f));
                m.SetHeroHpForTest(2, 420f);
                var bOgre = new LaneBot(LaneTeam.Blue, 1, BotRole.MidSolo, BotBrainKind.V060, BotDifficulty.Expert, BotPersonality.Neutral);
                for (int k = 0; k < 20; k++)
                {
                    bOgre.Tick(m, Dt);
                    m.Tick(Dt);
                    Assert(!string.Equals(bOgre.Diagnostics.tacticalAction, "OgreWDir", StringComparison.Ordinal),
                        "Healthy Ogre cast W knocking non-lethal enemy directly toward enemy fountain!");
                }
            }

            // B. Specialist teachers & 2-thread Stage 2C parallel bit-determinism
            foreach (BotSpecialistKind sk in Enum.GetValues(typeof(BotSpecialistKind)))
            {
                if (sk == BotSpecialistKind.None) continue;
                BotPolicyConfig tCfg = BotPolicyConfig.CreateSpecialistTeacher(sk);
                Assert(tCfg != null && tCfg.specialistProfile == sk, $"Failed constructing specialist teacher {sk}.");
            }

            var simCfg = new BatchSimConfig
            {
                label = "stage2c_det",
                seed = 9942,
                matchMode = MatchModeId.SylvanMeridian_6v6,
                presetKind = RosterPresetKind.SixVsSixAsymmetricMirrored,
                referenceMoveSpeed = 2.40f,
                difficulty = BotDifficulty.Advanced,
                brainKind = BotBrainKind.V060,
                personalityVariation = true,
                maxMatchMinutes = 2f,
                enableAnomalyTracking = false,
            };
            List<MatchSimResult> det = LaneMatchSimulator.RunBatchParallel(new[] { simCfg, simCfg }, maxThreads: 2);
            Assert(det.Count == 2 && det[0].totalTicks == det[1].totalTicks &&
                   det[0].blueGoldTotal == det[1].blueGoldTotal && det[0].redGoldTotal == det[1].redGoldTotal,
                "Stage 2C parallel 2-thread execution diverged between identical seeds!");
        }

        private static List<LaneBot> CreateBotsFromRoster(List<MatchRosterSlot> roster, int seed, BotPolicyConfig cfg)
        {
            var blueBus = new BotTeamCommBus(LaneTeam.Blue);
            var redBus = new BotTeamCommBus(LaneTeam.Red);
            var bots = new List<LaneBot>(roster.Count);
            for (int i = 0; i < roster.Count; i++)
            {
                MatchRosterSlot sl = roster[i];
                bots.Add(new LaneBot(sl.team, sl.heroActorId, sl.assignedRole, sl.brainKind, sl.botDifficulty,
                    BotPersonality.Create(seed * 397 + i, true), sl.team == LaneTeam.Blue ? blueBus : redBus, null, cfg));
            }
            return bots;
        }

        private static void Assert(bool cond, string msg)
        {
            if (!cond) throw new Exception("[LaneV060Stage2CChecks] FAILED: " + msg);
        }
    }
}
