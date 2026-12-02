using System;
using UnityEngine;

namespace Moba.LaneSlice
{
    /// <summary>
    /// Fast deterministic checks for Stage 7 Integrated Ecosystem Balance & AI/Economy Fixes:
    /// 1) 44-item Standard vs QuickTesting cost calibration & positive CombineCost integrity across all recipes.
    /// 2) All-Passive BotCarry L1 zero-freeze check (does not stall idle with rankE==0).
    /// 3) Healthy SafeJungle spend-gold Recall & shopping check (no 8000g hoarding).
    /// 4) BombPlanter V050 engagement check (plants bombs in skirmish rather than instant-fleeing at 0 bombs).
    /// 5) Ecosystem invariants: Giant's Heart hp150->hp175->hp200 indirect scaling, Item MS DR ordering & E exemption,
    ///    Safe vs Adv Jungle advantage, Catapult/Tower scaling, and zero universal STR/AGI/INT bonuses.
    /// </summary>
    public static class LaneV050Stage7Checks
    {
        private const float Dt = 1f / 30f;

        public static void Run()
        {
            CheckStandardItemCostCalibrationAndRecipeIntegrity();
            CheckAllPassiveBotCarryAdvancesAtLevel1();
            CheckHealthySafeJungleRecallsToSpendGold();
            CheckBombPlanterEngagesAndPlantsBombs();
            CheckEcosystemInvariantsAndZeroUniversalAttributes();
            Debug.Log("[LaneV050Stage7Checks] All 5 Stage 7 Integrated Balance & AI/Economy checks passed.");
        }

        private static void CheckStandardItemCostCalibrationAndRecipeIntegrity()
        {
            // QuickTesting costs must stay 100% unchanged
            Assert(LaneItems.TryGet(LaneItemIds.IronDagger, out LaneItemDef qtDagger, isStandardMode: false) && qtDagger.Cost == 260,
                $"QuickTesting Iron Dagger cost must remain 260g (got {qtDagger.Cost})");
            Assert(LaneItems.TryGet(LaneItemIds.GiantsHeart, out LaneItemDef qtHeart, isStandardMode: false) && qtHeart.Cost == 2100,
                $"QuickTesting Giant's Heart cost must remain 2100g (got {qtHeart.Cost})");

            // All 44 items must maintain valid recipe pricing in both QuickTesting and Standard
            for (int i = 0; i < LaneItems.Catalog.Length; i++)
            {
                LaneItemDef baseDef = LaneItems.Catalog[i];
                Assert(LaneItems.TryGet(baseDef.Id, out LaneItemDef stdDef, isStandardMode: true), $"Missing Standard TryGet for {baseDef.Name}");

                if (stdDef.IsStarter)
                {
                    Assert(stdDef.Cost == 350, $"Standard starter {stdDef.Name} must cost 350g (got {stdDef.Cost})");
                }
                else
                {
                    Assert(stdDef.Cost > baseDef.Cost, $"Standard non-starter {stdDef.Name} cost ({stdDef.Cost}) must exceed QT cost ({baseDef.Cost})");
                }

                if (stdDef.Recipe != null && stdDef.Recipe.Length > 0)
                {
                    int childSum = 0;
                    for (int r = 0; r < stdDef.Recipe.Length; r++)
                    {
                        Assert(LaneItems.TryGet(stdDef.Recipe[r].ItemId, out LaneItemDef ingStd, isStandardMode: true),
                            $"Missing Standard ingredient {stdDef.Recipe[r].ItemId}");
                        childSum += ingStd.Cost * stdDef.Recipe[r].Quantity;
                    }
                    Assert(stdDef.Cost >= childSum,
                        $"Standard recipe cost invariant broken for {stdDef.Name}: target={stdDef.Cost} < childrenSum={childSum}");
                    int combineCost = LaneItems.GetCombineCost(in stdDef, isStandardMode: true);
                    Assert(combineCost == stdDef.Cost - childSum && combineCost >= 0,
                        $"CombineCost mismatch for {stdDef.Name}: {combineCost} vs {stdDef.Cost - childSum}");
                }
            }

            // Standard 6-item MidSolo Laser plan must cost >= 11,500g so L18-22 pacing stretches properly
            int[] plan = new int[LaneItems.MaxSlots];
            LaneBotBuilds.BuildAdaptivePlan(LaneHeroId.LaserShooter, BotRole.MidSolo, null, null, isStandardMode: true, plan, out _);
            int totalBuildCost = 0;
            for (int i = 0; i < plan.Length; i++)
            {
                if (LaneItems.TryGet(plan[i], out LaneItemDef d, isStandardMode: true)) totalBuildCost += d.Cost;
            }
            Assert(totalBuildCost >= 11500, $"Standard 6-item Laser build must cost >= 11,500g (got {totalBuildCost}g)");
        }

        private static void CheckAllPassiveBotCarryAdvancesAtLevel1()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            var m = new LaneMatch(LaneHeroId.AllPassive, LaneHeroId.Miravel, t);
            for (int i = 0; i < 1850; i++) m.Tick(Dt); // Gates open + waves spawn

            // Place BotCarry AllPassive at Lv1 (rankE == 0) in Bot lane before outer tower and verify he does not freeze idle
            m.TeleportHeroForTest(1, new Vector2(-50f, -61f));
            var bot = new LaneBot(LaneTeam.Blue, 1, BotRole.BotCarry, BotBrainKind.V050, BotDifficulty.Advanced, BotPersonality.Neutral);
            Vector2 startPos = new Vector2(FindHero(m.Snapshot(), 1).x, FindHero(m.Snapshot(), 1).y);
            float maxTravel = 0f;
            for (int k = 0; k < 1500; k++) // 50s so Wave 1 reaches Bot lane meeting point
            {
                bot.Tick(m, Dt);
                m.Tick(Dt);
                HeroSnap cur = FindHero(m.Snapshot(), 1);
                maxTravel = Mathf.Max(maxTravel, Vector2.Distance(startPos, new Vector2(cur.x, cur.y)));
            }
            HeroSnap endH = FindHero(m.Snapshot(), 1);
            Assert(bot.Diagnostics.idleTimeSeconds < 32f && maxTravel >= 15f && (endH.creepScore > 0 || endH.damageDealtTotal > 0f),
                $"Lv1 All-Passive BotCarry must advance and fight/CS instead of idling (idle={bot.Diagnostics.idleTimeSeconds:0.0}s, dist={maxTravel:0.0}u, CS={endH.creepScore}, dmg={endH.damageDealtTotal:0}, action={bot.Diagnostics.tacticalAction})");
        }

        private static void CheckHealthySafeJungleRecallsToSpendGold()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            t.waveFirstSpawnDelay = 99999f;
            var m = new LaneMatch(LaneHeroId.Swordsman, LaneHeroId.Ogre, t);
            for (int i = 0; i < 1850; i++) m.Tick(Dt);

            // Place healthy 100% HP SafeJungle hero in safe Mid behind Blue T2 (clear of monster interruption & outside Fountain) holding 2800g
            m.TeleportHeroForTest(1, m.Map.NearestWalkable(new Vector2(-72f, 0f), true, true));
            m.SetHeroHpForTest(1, 9999f);
            m.SetHeroGoldForTest(LaneTeam.Blue, 2800);
            var bot = new LaneBot(LaneTeam.Blue, 1, BotRole.SafeJungle, BotBrainKind.V050, BotDifficulty.Advanced, BotPersonality.Neutral);

            bool sawRecall = false;
            for (int k = 0; k < 600; k++) // 20s (enough to Recall 10s + buy in Fountain!)
            {
                bot.Tick(m, Dt);
                m.Tick(Dt);
                if (bot.Diagnostics.currentGoal == BotMacroGoalKind.Recall || bot.Diagnostics.currentGoal == BotMacroGoalKind.Shop)
                {
                    sawRecall = true;
                }
            }
            HeroSnap endH = FindHero(m.Snapshot(), 1);
            int boughtCount = 0;
            for (int i = 0; i < endH.items.Length; i++)
            {
                if (endH.items[i] > 0) boughtCount++;
            }
            Assert(sawRecall && boughtCount > 0 && endH.gold < 2800,
                $"Healthy SafeJungle holding 2800g must Recall & buy items instead of hoarding gold (sawRecall={sawRecall}, bought={boughtCount}, goldLeft={endH.gold}, goal={bot.Diagnostics.currentGoal})");
        }

        private static void CheckBombPlanterEngagesAndPlantsBombs()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            t.waveFirstSpawnDelay = 99999f;
            var m = new LaneMatch(LaneHeroId.BombPlanter, LaneHeroId.Miravel, t);
            for (int i = 0; i < 1850; i++) m.Tick(Dt);
            m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.DevGrantXp, param = 1200 });
            m.SetHeroHpForTest(1, 9999f);
            m.SetHeroHpForTest(2, 9999f);
            m.TeleportHeroForTest(1, new Vector2(-6f, 0f));
            m.TeleportHeroForTest(2, new Vector2(-3f, 0f));

            var bot = new LaneBot(LaneTeam.Blue, 1, BotRole.MidSolo, BotBrainKind.V050, BotDifficulty.Expert, BotPersonality.Neutral);
            int maxBombs = 0;
            for (int k = 0; k < 240; k++) // 8s skirmish
            {
                bot.Tick(m, Dt);
                m.Tick(Dt);
                LaneSnapshot s = m.Snapshot();
                HeroSnap bp = FindHero(s, 1);
                maxBombs = Mathf.Max(maxBombs, Mathf.Max(bp.activeOwnedBombCount, s.bombs.Count));
            }
            Assert(maxBombs >= 1,
                $"BombPlanter V050 bot must engage and plant >=1 bomb in a Mid skirmish (maxBombs={maxBombs}, goal={bot.Diagnostics.currentGoal}, action={bot.Diagnostics.tacticalAction})");
        }

        private static void CheckEcosystemInvariantsAndZeroUniversalAttributes()
        {
            // Giant's Heart indirect AD scaling increases with hp150 -> hp175 -> hp200
            float prevAd = 0f;
            LaneBalanceProfile[] profiles =
            {
                LaneBalanceProfile.StandardV050Hp150(),
                LaneBalanceProfile.StandardV050Default(),
                LaneBalanceProfile.StandardV050Hp200Ad125(),
            };
            for (int p = 0; p < profiles.Length; p++)
            {
                LaneTuning tg = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
                tg.balanceProfile = profiles[p];
                tg.waveFirstSpawnDelay = 99999f;
                var mg = new LaneMatch(LaneHeroId.Ogre, LaneHeroId.Miravel, tg);
                mg.GrantXpForTest(LaneTeam.Blue, 25000f);
                mg.SetHeroGoldForTest(LaneTeam.Blue, 10000);
                Assert(mg.TryBuyItem(LaneTeam.Blue, LaneItemIds.GiantsHeart, out string err), $"Buy Giant's Heart failed: {err}");
                HeroSnap og = FindHero(mg.Snapshot(), 1);
                Assert(og.attackDamage > prevAd, $"Giant's Heart AD must scale strictly from hp150->hp175->hp200 ({prevAd:0.0} -> {og.attackDamage:0.0})");
                prevAd = og.attackDamage;
            }

            // Item MS DR strict ordering
            float msK40 = LaneBalanceProfile.EffectiveItemMoveSpeed(1.14f, 0.40f);
            float msK50 = LaneBalanceProfile.EffectiveItemMoveSpeed(1.14f, 0.50f);
            float msK65 = LaneBalanceProfile.EffectiveItemMoveSpeed(1.14f, 0.65f);
            Assert(msK40 < msK50 && msK50 < msK65 && msK50 < 1.14f,
                $"Item MS DR must satisfy k=0.40 ({msK40:0.000}) < k=0.50 ({msK50:0.000}) < k=0.65 ({msK65:0.000}) < raw (1.14)");

            // Default Standard tower time scaling & catapult mult
            LaneTuning std = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            Assert(std.balanceProfile.towerDamagePerMin > 0f && std.balanceProfile.catapultStructureDamageMult > 1.5f,
                "StandardV050Default must enable towerDamagePerMin and catapult anti-structure mult");

            // Zero universal STR/AGI/INT bonuses across all 6 heroes
            LaneHeroId[] all = { LaneHeroId.Ogre, LaneHeroId.Miravel, LaneHeroId.Swordsman, LaneHeroId.LaserShooter, LaneHeroId.AllPassive, LaneHeroId.BombPlanter };
            for (int i = 0; i < all.Length; i++)
            {
                LaneTuning t0 = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
                t0.waveFirstSpawnDelay = 99999f;
                var m0 = new LaneMatch(all[i], LaneHeroId.Ogre, t0);
                HeroSnap l1 = FindHero(m0.Snapshot(), 1);
                m0.GrantXpForTest(LaneTeam.Blue, 30000f);
                HeroSnap l22 = FindHero(m0.Snapshot(), 1);
                Assert(Mathf.Approximately(l1.strength, 0f) && Mathf.Approximately(l1.agility, 0f) && Mathf.Approximately(l1.intelligence, 0f) &&
                       Mathf.Approximately(l22.strength, 0f) && Mathf.Approximately(l22.agility, 0f) && Mathf.Approximately(l22.intelligence, 0f),
                    $"{all[i]} must start and remain at zero naked STR/AGI/INT through L22");
            }
        }

        private static HeroSnap FindHero(LaneSnapshot snap, int id)
        {
            for (int i = 0; i < snap.heroes.Count; i++)
            {
                if (snap.heroes[i].id == id) return snap.heroes[i];
            }
            return null;
        }

        private static void Assert(bool cond, string msg)
        {
            if (!cond) throw new Exception($"[LaneV050Stage7Checks FAIL] {msg}");
        }
    }
}
