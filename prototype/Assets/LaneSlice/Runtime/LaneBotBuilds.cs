using System.Collections.Generic;
using UnityEngine;

namespace Moba.LaneSlice
{
    /// <summary>
    /// Hero-and-role-aware adaptive build, shopping, starter, and L22 6/6/6/4 skill leveling planner.
    /// Uses only locally observed enemy memory and guarantees resourceless heroes never buy Mana items.
    /// </summary>
    public static class LaneBotBuilds
    {
        public static int SelectStarterItem(LaneHeroId heroId, BotRole role, bool isStandardMode)
        {
            if (!isStandardMode) return 0;

            if (role == BotRole.Support) return LaneItemIds.CompanionsLantern;
            if (role == BotRole.SafeJungle) return LaneItemIds.ForestersHatchet;
            if (role == BotRole.AdvancedJungle) return LaneItemIds.PathfindersCompass;

            bool usesMana = LaneMatch.GetHeroResourceKind(heroId) == HeroResourceKind.Mana;
            if (!usesMana)
            {
                if (heroId == LaneHeroId.Swordsman) return LaneItemIds.MinersHatchet;
                if (heroId == LaneHeroId.AllPassive) return LaneItemIds.BrawlersBuckler;
                return LaneItemIds.BrawlersBuckler;
            }

            if (heroId == LaneHeroId.Miravel) return LaneItemIds.ManaDewVial;
            if (heroId == LaneHeroId.LaserShooter) return LaneItemIds.ManaDewVial;
            return LaneItemIds.ManaDewVial; // BombPlanter laner
        }

        public static bool IsManaItem(int itemId)
        {
            if (!LaneItems.TryGet(itemId, out LaneItemDef def)) return false;
            if (def.AddMaxMana > 0f || def.AddManaRegen > 0f || def.AddPercentManaRegen > 0f || def.AddResourceCostReduction > 0f)
            {
                return true;
            }
            const ItemPassiveFlags manaFlags = ItemPassiveFlags.DewSip |
                                               ItemPassiveFlags.Wellspring |
                                               ItemPassiveFlags.AstralSurge |
                                               ItemPassiveFlags.TidecallerFlow |
                                               ItemPassiveFlags.FrugalFocus;
            return (def.PassiveFlags & manaFlags) != 0;
        }

        public static void BuildAdaptivePlan(
            LaneHeroId heroId,
            BotRole role,
            HeroSnap self,
            BotMemory memory,
            bool isStandardMode,
            int[] outPlan6,
            out BotBuildArchetype archetype)
        {
            BuildAdaptivePlan(heroId, role, self, memory, isStandardMode, outPlan6, out archetype, useAdaptivePolicy: true);
        }

        public static void BuildAdaptivePlan(
            LaneHeroId heroId,
            BotRole role,
            HeroSnap self,
            BotMemory memory,
            bool isStandardMode,
            int[] outPlan6,
            out BotBuildArchetype archetype,
            bool useAdaptivePolicy)
        {
            archetype = ChooseArchetype(heroId, role);

            float physThreat = 1f, magThreat = 1f, healThreat = 0.5f, maxEnemyHp = 800f;
            if (useAdaptivePolicy && memory != null)
            {
                memory.AggregateObservedEnemyThreats(out physThreat, out magThreat, out healThreat, out maxEnemyHp);
            }

            bool usesMana = LaneMatch.GetHeroResourceKind(heroId) == HeroResourceKind.Mana;
            bool needAntiHeal = useAdaptivePolicy && healThreat >= 2.1f;
            bool favorArmor = useAdaptivePolicy && physThreat >= magThreat * 1.15f;
            bool favorMr = useAdaptivePolicy && magThreat >= physThreat * 1.15f;
            bool highHpEnemies = useAdaptivePolicy && maxEnemyHp >= 1500f;
            bool behindSurvive = useAdaptivePolicy && self != null && self.deaths >= self.kills + 2;
            bool snowballOffense = useAdaptivePolicy && self != null && self.kills >= self.deaths + 2 && !behindSurvive;

            switch (archetype)
            {
                case BotBuildArchetype.SupportUtility:
                    outPlan6[0] = usesMana ? LaneItemIds.TidecallerChalice : LaneItemIds.ColossusPauldron;
                    outPlan6[1] = LaneItemIds.KindredCenser;
                    outPlan6[2] = isStandardMode ? LaneItemIds.MomentumGreaves : LaneItemIds.ChaliceOfLife;
                    outPlan6[3] = needAntiHeal ? LaneItemIds.BlightedThorn : LaneItemIds.ChaliceOfLife;
                    outPlan6[4] = favorArmor ? LaneItemIds.CowardsShield : LaneItemIds.GiantsHeart;
                    outPlan6[5] = usesMana ? LaneItemIds.AstralReservoir : LaneItemIds.ColossusPauldron;
                    break;

                case BotBuildArchetype.BruiserTank:
                    outPlan6[0] = LaneItemIds.ColossusPauldron;
                    outPlan6[1] = LaneItemIds.GiantsHeart;
                    outPlan6[2] = isStandardMode ? LaneItemIds.MomentumGreaves : LaneItemIds.ChaliceOfLife;
                    outPlan6[3] = favorMr ? LaneItemIds.ChaliceOfLife : LaneItemIds.CowardsShield;
                    outPlan6[4] = needAntiHeal ? LaneItemIds.BlightedThorn : LaneItemIds.ExecutionersAxe;
                    outPlan6[5] = highHpEnemies ? LaneItemIds.DraconicBlade : LaneItemIds.GiantsHeart;
                    break;

                case BotBuildArchetype.SustainDuelist:
                    outPlan6[0] = LaneItemIds.DraconicBlade;
                    outPlan6[1] = LaneItemIds.GiantsHeart;
                    outPlan6[2] = LaneItemIds.ChaliceOfLife;
                    outPlan6[3] = needAntiHeal ? LaneItemIds.BlightedThorn : (isStandardMode ? LaneItemIds.MomentumGreaves : LaneItemIds.CowardsShield);
                    outPlan6[4] = favorArmor ? LaneItemIds.ColossusPauldron : LaneItemIds.ExecutionersAxe;
                    outPlan6[5] = LaneItemIds.CowardsShield;
                    break;

                case BotBuildArchetype.AdSkirmisher:
                    outPlan6[0] = LaneItemIds.DraconicBlade;
                    outPlan6[1] = LaneItemIds.ExecutionersAxe;
                    outPlan6[2] = needAntiHeal ? LaneItemIds.BlightedThorn : LaneItemIds.BananaBlade;
                    outPlan6[3] = isStandardMode ? LaneItemIds.MomentumGreaves : LaneItemIds.GiantsHeart;
                    outPlan6[4] = favorArmor ? LaneItemIds.CowardsShield : LaneItemIds.ChaliceOfLife;
                    outPlan6[5] = LaneItemIds.GiantsHeart;
                    break;

                case BotBuildArchetype.IntAmpCaster:
                    outPlan6[0] = usesMana ? LaneItemIds.AstralReservoir : LaneItemIds.GiantsHeart;
                    outPlan6[1] = LaneItemIds.BananaBlade;
                    outPlan6[2] = usesMana ? LaneItemIds.TidecallerChalice : LaneItemIds.ExecutionersAxe;
                    outPlan6[3] = usesMana ? LaneItemIds.EconomistsTome : LaneItemIds.ChaliceOfLife;
                    outPlan6[4] = isStandardMode ? LaneItemIds.MomentumGreaves : LaneItemIds.CowardsShield;
                    outPlan6[5] = needAntiHeal ? LaneItemIds.BlightedThorn : (favorArmor ? LaneItemIds.CowardsShield : LaneItemIds.ChaliceOfLife);
                    break;

                case BotBuildArchetype.BombSpecialist:
                default:
                    outPlan6[0] = usesMana ? LaneItemIds.AstralReservoir : LaneItemIds.ExecutionersAxe;
                    outPlan6[1] = LaneItemIds.DraconicBlade;
                    outPlan6[2] = LaneItemIds.GiantsHeart; // scales E channel duration strictly via itemBonusHp!
                    outPlan6[3] = needAntiHeal ? LaneItemIds.BlightedThorn : LaneItemIds.BananaBlade;
                    outPlan6[4] = usesMana ? LaneItemIds.TidecallerChalice : LaneItemIds.ChaliceOfLife;
                    outPlan6[5] = isStandardMode ? LaneItemIds.MomentumGreaves : LaneItemIds.ExecutionersAxe;
                    break;
            }

            if (useAdaptivePolicy)
            {
                if (needAntiHeal && outPlan6[1] != LaneItemIds.BlightedThorn && outPlan6[0] != LaneItemIds.BlightedThorn)
                {
                    PromotePlanItem(outPlan6, LaneItemIds.BlightedThorn, 1);
                }
                if (behindSurvive)
                {
                    PromotePlanItem(outPlan6, favorArmor ? LaneItemIds.CowardsShield : LaneItemIds.GiantsHeart, 1);
                }
                else if (snowballOffense)
                {
                    int offId = (archetype == BotBuildArchetype.IntAmpCaster)
                        ? LaneItemIds.BananaBlade
                        : LaneItemIds.ExecutionersAxe;
                    PromotePlanItem(outPlan6, offId, 1);
                }
                else if (favorArmor)
                {
                    PromotePlanItem(outPlan6, LaneItemIds.CowardsShield, 2);
                }
                else if (favorMr)
                {
                    PromotePlanItem(outPlan6, LaneItemIds.ChaliceOfLife, 2);
                }
            }

            // Hard safety guarantee: NEVER put a Mana item in a resourceless hero's build plan
            if (!usesMana)
            {
                for (int i = 0; i < outPlan6.Length; i++)
                {
                    if (IsManaItem(outPlan6[i]))
                    {
                        outPlan6[i] = favorMr ? LaneItemIds.ChaliceOfLife : LaneItemIds.GiantsHeart;
                    }
                }
            }
        }

        private static void PromotePlanItem(int[] plan, int itemId, int targetSlot)
        {
            if (plan == null || targetSlot < 0 || targetSlot >= plan.Length) return;
            for (int i = 0; i < plan.Length; i++)
            {
                if (plan[i] == itemId)
                {
                    if (i > targetSlot)
                    {
                        int tmp = plan[targetSlot];
                        plan[targetSlot] = itemId;
                        plan[i] = tmp;
                    }
                    return;
                }
            }
            plan[targetSlot] = itemId;
        }

        private static BotBuildArchetype ChooseArchetype(LaneHeroId heroId, BotRole role)
        {
            if (role == BotRole.Support) return BotBuildArchetype.SupportUtility;
            switch (heroId)
            {
                case LaneHeroId.Ogre: return BotBuildArchetype.BruiserTank;
                case LaneHeroId.Miravel: return role == BotRole.MidSolo || role == BotRole.TopSolo ? BotBuildArchetype.IntAmpCaster : BotBuildArchetype.SupportUtility;
                case LaneHeroId.Swordsman: return BotBuildArchetype.AdSkirmisher;
                case LaneHeroId.LaserShooter: return BotBuildArchetype.IntAmpCaster;
                case LaneHeroId.AllPassive: return BotBuildArchetype.SustainDuelist;
                case LaneHeroId.BombPlanter: return BotBuildArchetype.BombSpecialist;
                default: return BotBuildArchetype.BruiserTank;
            }
        }

        public static int SelectNextTargetAdvancedItem(HeroSnap self, int[] buildPlan)
        {
            if (self == null || buildPlan == null) return 0;
            int[] rem = new int[LaneItems.MaxSlots];
            if (self.items != null)
            {
                for (int s = 0; s < LaneItems.MaxSlots; s++) rem[s] = LaneItems.MigrateItemId(self.items[s]);
            }

            for (int i = 0; i < buildPlan.Length; i++)
            {
                int targetId = LaneItems.MigrateItemId(buildPlan[i]);
                if (targetId <= 0) continue;

                int foundSlot = -1;
                for (int s = 0; s < rem.Length; s++)
                {
                    if (rem[s] == targetId)
                    {
                        foundSlot = s;
                        break;
                    }
                }
                if (foundSlot >= 0)
                {
                    rem[foundSlot] = -1;
                    continue;
                }
                return targetId;
            }
            return 0;
        }

        public static int SelectNextPurchaseItemId(HeroSnap self, int[] buildPlan, bool isStandardMode, out bool completesTarget)
        {
            completesTarget = false;
            if (self == null || buildPlan == null) return 0;

            int nextTarget = SelectNextTargetAdvancedItem(self, buildPlan);
            if (nextTarget <= 0) return 0;

            // Resourceless double-check
            if (LaneMatch.GetHeroResourceKind(self.heroId) == HeroResourceKind.None && IsManaItem(nextTarget))
            {
                return 0;
            }

            AutoPurchasePlan auto = LaneItems.ResolveAutoPurchase(nextTarget, self.items, self.gold, isStandardMode);
            if (auto != null && auto.CanBuyAnything && auto.StepItemIds.Count > 0)
            {
                completesTarget = auto.BuysCompleteTarget;
                int pick = auto.StepItemIds[0];
                if (LaneMatch.GetHeroResourceKind(self.heroId) == HeroResourceKind.None && IsManaItem(pick))
                {
                    return 0;
                }
                return pick;
            }
            return 0;
        }

        public static bool HasMeaningfulShopTrip(HeroSnap self, int[] buildPlan, bool isStandardMode)
        {
            if (self == null || buildPlan == null) return false;
            int nextTarget = SelectNextTargetAdvancedItem(self, buildPlan);
            if (nextTarget <= 0) return false;

            AutoPurchasePlan auto = LaneItems.ResolveAutoPurchase(nextTarget, self.items, self.gold, isStandardMode);
            if (auto == null || !auto.CanBuyAnything) return false;
            if (auto.BuysCompleteTarget) return true;

            int minMeaningfulSpend = isStandardMode ? (self.level >= 7 ? 1050 : 680) : (self.level >= 7 ? 750 : 520);
            return auto.TotalGoldSpent >= minMeaningfulSpend;
        }

        public static LaneAbilitySlot SelectNextSkillToLevel(HeroSnap self, BotRole role, LaneTuning tuning)
        {
            if (self == null || self.skillPoints <= 0) return LaneAbilitySlot.None;

            // Always take R whenever legal at L6/11/16/21 (Standard Ranks 1-4) or L4/6 (QuickTesting Ranks 1-2)
            int allowedR = tuning != null
                ? LaneRulesetPresets.MaxAllowedAbilityRank(LaneAbilitySlot.R, self.level, tuning)
                : (self.level >= 6 ? 1 : 0);
            if (self.rankR < allowedR)
            {
                return LaneAbilitySlot.R;
            }

            LaneAbilitySlot[] order;
            switch (self.heroId)
            {
                case LaneHeroId.Miravel:
                    order = role == BotRole.Support
                        ? new[] { LaneAbilitySlot.Q, LaneAbilitySlot.E, LaneAbilitySlot.W }
                        : new[] { LaneAbilitySlot.Q, LaneAbilitySlot.W, LaneAbilitySlot.E };
                    break;
                case LaneHeroId.Swordsman:
                    order = new[] { LaneAbilitySlot.Q, LaneAbilitySlot.E, LaneAbilitySlot.W };
                    break;
                case LaneHeroId.LaserShooter:
                    order = new[] { LaneAbilitySlot.Q, LaneAbilitySlot.W, LaneAbilitySlot.E };
                    break;
                case LaneHeroId.AllPassive:
                    order = new[] { LaneAbilitySlot.W, LaneAbilitySlot.Q, LaneAbilitySlot.E };
                    break;
                case LaneHeroId.BombPlanter:
                    order = role == BotRole.Support
                        ? new[] { LaneAbilitySlot.E, LaneAbilitySlot.Q, LaneAbilitySlot.W }
                        : new[] { LaneAbilitySlot.Q, LaneAbilitySlot.W, LaneAbilitySlot.E };
                    break;
                default: // Ogre
                    order = role == BotRole.Support
                        ? new[] { LaneAbilitySlot.Q, LaneAbilitySlot.E, LaneAbilitySlot.W }
                        : new[] { LaneAbilitySlot.Q, LaneAbilitySlot.W, LaneAbilitySlot.E };
                    break;
            }

            int maxBasicCap = tuning != null ? tuning.maxBasicRank : 3;
            for (int cap = 1; cap <= maxBasicCap; cap++)
            {
                for (int i = 0; i < order.Length; i++)
                {
                    LaneAbilitySlot slot = order[i];
                    int allowed = tuning != null
                        ? LaneRulesetPresets.MaxAllowedAbilityRank(slot, self.level, tuning)
                        : cap;
                    int cur = slot == LaneAbilitySlot.Q ? self.rankQ : (slot == LaneAbilitySlot.W ? self.rankW : self.rankE);
                    if (cur < Mathf.Min(cap, allowed))
                    {
                        return slot;
                    }
                }
            }
            return LaneAbilitySlot.None;
        }

        public static LaneAbilitySlot SelectNextSkillToLevelV060(HeroSnap self, BotRole role, LaneTuning tuning)
        {
            if (self == null || self.skillPoints <= 0) return LaneAbilitySlot.None;

            int allowedR = tuning != null
                ? LaneRulesetPresets.MaxAllowedAbilityRank(LaneAbilitySlot.R, self.level, tuning)
                : (self.level >= 6 ? 1 : 0);
            if (self.rankR < allowedR)
            {
                return LaneAbilitySlot.R;
            }

            LaneAbilitySlot[] order;
            switch (self.heroId)
            {
                case LaneHeroId.Miravel:
                    order = role == BotRole.Support
                        ? new[] { LaneAbilitySlot.Q, LaneAbilitySlot.E, LaneAbilitySlot.W }
                        : new[] { LaneAbilitySlot.Q, LaneAbilitySlot.W, LaneAbilitySlot.E };
                    break;
                case LaneHeroId.Swordsman:
                    order = new[] { LaneAbilitySlot.Q, LaneAbilitySlot.E, LaneAbilitySlot.W };
                    break;
                case LaneHeroId.LaserShooter:
                    order = new[] { LaneAbilitySlot.Q, LaneAbilitySlot.W, LaneAbilitySlot.E };
                    break;
                case LaneHeroId.AllPassive:
                    order = new[] { LaneAbilitySlot.W, LaneAbilitySlot.Q, LaneAbilitySlot.E };
                    break;
                case LaneHeroId.BombPlanter:
                    order = role == BotRole.Support
                        ? new[] { LaneAbilitySlot.Q, LaneAbilitySlot.E, LaneAbilitySlot.W }
                        : new[] { LaneAbilitySlot.Q, LaneAbilitySlot.E, LaneAbilitySlot.W };
                    break;
                default: // Ogre
                    order = role == BotRole.Support
                        ? new[] { LaneAbilitySlot.Q, LaneAbilitySlot.E, LaneAbilitySlot.W }
                        : new[] { LaneAbilitySlot.Q, LaneAbilitySlot.W, LaneAbilitySlot.E };
                    break;
            }

            // Phase 1: Unlock 1 point in every basic skill first (full kit by level 3)
            for (int i = 0; i < order.Length; i++)
            {
                LaneAbilitySlot slot = order[i];
                int allowed = tuning != null ? LaneRulesetPresets.MaxAllowedAbilityRank(slot, self.level, tuning) : 1;
                int cur = slot == LaneAbilitySlot.Q ? self.rankQ : (slot == LaneAbilitySlot.W ? self.rankW : self.rankE);
                if (cur == 0 && allowed >= 1) return slot;
            }

            // Phase 2: Max primary ability first, then secondary, then tertiary
            for (int i = 0; i < order.Length; i++)
            {
                LaneAbilitySlot slot = order[i];
                int allowed = tuning != null ? LaneRulesetPresets.MaxAllowedAbilityRank(slot, self.level, tuning) : (tuning != null ? tuning.maxBasicRank : 3);
                int cur = slot == LaneAbilitySlot.Q ? self.rankQ : (slot == LaneAbilitySlot.W ? self.rankW : self.rankE);
                if (cur < allowed) return slot;
            }
            return LaneAbilitySlot.None;
        }

        public static int SelectNextPurchaseItemIdV060(HeroSnap self, int[] buildPlan, bool isStandardMode, out bool completesTarget)
        {
            completesTarget = false;
            if (self == null || buildPlan == null) return 0;

            bool usesMana = LaneMatch.GetHeroResourceKind(self.heroId) == HeroResourceKind.Mana;
            int pick = SelectNextPurchaseItemId(self, buildPlan, isStandardMode, out bool comp);
            if (pick > 0)
            {
                PurchasePlan check = LaneItems.ResolvePurchase(pick, self.items, self.gold, isStandardMode);
                if (check.CanPurchase && (usesMana || !IsManaItem(pick)))
                {
                    completesTarget = comp;
                    return pick;
                }
            }
            return 0;
        }

        public static bool HasMeaningfulShopTripV060(HeroSnap self, int[] buildPlan, bool isStandardMode)
        {
            if (SelectNextPurchaseItemIdV060(self, buildPlan, isStandardMode, out bool completesTarget) <= 0)
            {
                return false;
            }
            if (completesTarget || (self != null && self.gold >= 1600)) return true;
            return HasMeaningfulShopTrip(self, buildPlan, isStandardMode);
        }
    }
}
