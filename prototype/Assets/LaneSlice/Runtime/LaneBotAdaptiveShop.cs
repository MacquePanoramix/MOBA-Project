using System;
using UnityEngine;

namespace Moba.LaneSlice
{
    /// <summary>
    /// Stage 2C FoW-legal dynamic adaptive shop policy.
    /// Re-evaluates all legal capstone builds at each shop visit using hero ability scalings,
    /// role utility, current inventory/component continuity, available gold, visible enemy
    /// threats and items, allied composition, active objectives, and deterministic seed-controlled
    /// exploration among comparably strong options.
    /// </summary>
    public static class LaneBotAdaptiveShop
    {
        private static readonly int[] CandidateCapstones =
        {
            LaneItemIds.ExecutionersAxe,
            LaneItemIds.CowardsShield,
            LaneItemIds.ChaliceOfLife,
            LaneItemIds.DraconicBlade,
            LaneItemIds.GiantsHeart,
            LaneItemIds.BananaBlade,
            LaneItemIds.KindredCenser,
            LaneItemIds.BlightedThorn,
            LaneItemIds.AstralReservoir,
            LaneItemIds.TidecallerChalice,
            LaneItemIds.EconomistsTome,
            LaneItemIds.MomentumGreaves,
            LaneItemIds.ColossusPauldron,
        };

        public static int SelectOpeningStarter(
            LaneHeroId heroId,
            BotRole role,
            HeroSnap self,
            bool isStandardMode,
            out string suitabilityReason)
        {
            if (!isStandardMode)
            {
                suitabilityReason = "QuickTesting:NoStarter";
                return 0;
            }

            if (role == BotRole.Support)
            {
                suitabilityReason = "Support:CompanionsLantern(sharedIncome+heal)";
                return LaneItemIds.CompanionsLantern;
            }
            if (role == BotRole.SafeJungle)
            {
                suitabilityReason = "SafeJg:ForestersHatchet(monsterDmg+sustain)";
                return LaneItemIds.ForestersHatchet;
            }
            if (role == BotRole.AdvancedJungle)
            {
                suitabilityReason = "AdvJg:PathfindersCompass(clear+tempo)";
                return LaneItemIds.PathfindersCompass;
            }

            bool usesMana = LaneMatch.GetHeroResourceKind(heroId) == HeroResourceKind.Mana;
            if (!usesMana)
            {
                if (heroId == LaneHeroId.Swordsman)
                {
                    suitabilityReason = "ResourcelessSwordsman:MinersHatchet(AD+CS)";
                    return LaneItemIds.MinersHatchet;
                }
                suitabilityReason = $"Resourceless{heroId}:BrawlersBuckler(HP+duel)";
                return LaneItemIds.BrawlersBuckler;
            }

            if (heroId == LaneHeroId.Miravel)
            {
                suitabilityReason = "ManaMiravel:ManaDewVial(sustain+caster)";
                return LaneItemIds.ManaDewVial;
            }
            if (heroId == LaneHeroId.LaserShooter)
            {
                suitabilityReason = "ManaLaser:ManaDewVial(abilityPoke)";
                return LaneItemIds.ManaDewVial;
            }
            suitabilityReason = "ManaBombPlanter:ManaDewVial(manaPool+trap)";
            return LaneItemIds.ManaDewVial;
        }

        public static BotBuildArchetype InferArchetype(LaneHeroId heroId, BotRole role)
        {
            if (role == BotRole.Support) return BotBuildArchetype.SupportUtility;
            switch (heroId)
            {
                case LaneHeroId.Ogre: return BotBuildArchetype.BruiserTank;
                case LaneHeroId.Miravel: return (role == BotRole.MidSolo || role == BotRole.TopSolo) ? BotBuildArchetype.IntAmpCaster : BotBuildArchetype.SupportUtility;
                case LaneHeroId.Swordsman: return BotBuildArchetype.AdSkirmisher;
                case LaneHeroId.LaserShooter: return BotBuildArchetype.IntAmpCaster;
                case LaneHeroId.AllPassive: return BotBuildArchetype.SustainDuelist;
                case LaneHeroId.BombPlanter: return BotBuildArchetype.BombSpecialist;
                default: return BotBuildArchetype.BruiserTank;
            }
        }

        public static void EvaluateAndSelectShopPlan(
            LaneMatch match,
            TeamPerceptionView view,
            HeroSnap self,
            BotMemory memory,
            BotRole role,
            BotPersonality personality,
            BotPolicyConfig policyConfig,
            int[] outPlan6,
            out BotBuildArchetype archetype,
            out int nextPurchaseId,
            out bool completesTarget,
            out string reasonSummary)
        {
            archetype = self != null ? InferArchetype(self.heroId, role) : BotBuildArchetype.BruiserTank;
            nextPurchaseId = 0;
            completesTarget = false;
            reasonSummary = "None";

            if (self == null || outPlan6 == null || outPlan6.Length < LaneItems.MaxSlots) return;

            bool isStandardMode = view != null ? view.IsStandardMode : (match != null && match.Tuning.isStandardMode);
            bool adaptiveEnabled = policyConfig == null || policyConfig.enableAdaptiveShop;
            if (!adaptiveEnabled)
            {
                LaneBotBuilds.BuildAdaptivePlan(self.heroId, role, self, memory, isStandardMode, outPlan6, out archetype, useAdaptivePolicy: false);
                nextPurchaseId = LaneBotBuilds.SelectNextPurchaseItemIdV060(self, outPlan6, isStandardMode, out completesTarget);
                reasonSummary = nextPurchaseId > 0 ? $"FixedBaseline:{nextPurchaseId}" : "FixedBaseline";
                return;
            }

            bool usesMana = LaneMatch.GetHeroResourceKind(self.heroId) == HeroResourceKind.Mana;
            bool isSupport = role == BotRole.Support;
            bool isJungler = BotRoleUtil.IsJungler(role);

            float physThreat = 1f, magThreat = 1f, healThreat = 0.5f, maxEnemyHp = 800f;
            int enemyArmorItems = 0, enemyMrItems = 0, enemyHealItems = 0, enemyBurstThreats = 0;
            if (memory != null)
            {
                memory.AggregateObservedEnemyThreats(out physThreat, out magThreat, out healThreat, out maxEnemyHp);
                memory.AggregateObservedEnemyItems(out enemyArmorItems, out enemyMrItems, out enemyHealItems, out enemyBurstThreats);
            }

            bool needAntiHeal = healThreat >= 2.2f || enemyHealItems >= 2;
            bool armorSkew = physThreat >= magThreat * 1.15f;
            bool magicSkew = magThreat >= physThreat * 1.15f;
            bool behindSurvive = self.deaths >= self.kills + 2 || (self.deaths >= 4 && self.kills == 0);
            bool snowballOffense = !behindSurvive && self.kills >= self.deaths + 2;

            bool allyHasCenser = false;
            bool allyHasAntiHeal = false;
            if (view != null)
            {
                for (int i = 0; i < view.Allies.Count; i++)
                {
                    HeroSnap a = view.Allies[i];
                    if (a.id == self.id || a.items == null) continue;
                    for (int s = 0; s < a.items.Length; s++)
                    {
                        int aid = LaneItems.MigrateItemId(a.items[s]);
                        if (aid == LaneItemIds.KindredCenser) allyHasCenser = true;
                        else if (aid == LaneItemIds.BlightedThorn) allyHasAntiHeal = true;
                    }
                    if (allyHasCenser && allyHasAntiHeal) break;
                }
            }

            bool objSoon = false;
            if (view != null)
            {
                for (int oi = 0; oi < view.Objectives.Count; oi++)
                {
                    BotObjectiveView mo = view.Objectives[oi];
                    if (mo.phase == MajorObjectivePhase.Alive || mo.phase == MajorObjectivePhase.Capturing || mo.respawnTimer <= 60f)
                    {
                        objSoon = true;
                        break;
                    }
                }
            }

            int completedOwnedCount = 0;
            if (self.items != null)
            {
                for (int s = 0; s < self.items.Length; s++)
                {
                    int id = LaneItems.MigrateItemId(self.items[s]);
                    if (id > 0 && LaneItems.TryGet(id, out LaneItemDef d, isStandardMode) &&
                        (d.Category == LaneItemCategory.Advanced || d.Category == LaneItemCategory.ProvisionalAdvanced))
                    {
                        completedOwnedCount++;
                    }
                }
            }

            int candCount = CandidateCapstones.Length;
            Span<int> ids = stackalloc int[candCount];
            Span<float> scores = stackalloc float[candCount];
            int validCount = 0;
            float bestBaseScore = float.MinValue;

            BotSpecialistKind spec = policyConfig != null ? policyConfig.specialistProfile : BotSpecialistKind.None;

            for (int i = 0; i < candCount; i++)
            {
                int itemId = CandidateCapstones[i];
                if (!usesMana && LaneBotBuilds.IsManaItem(itemId)) continue;
                if (!LaneItems.TryGet(itemId, out LaneItemDef def, isStandardMode)) continue;

                int alreadyOwned = CountOwnedItem(self.items, itemId);
                float sc = ScoreHeroAffinity(self.heroId, role, def, isStandardMode);

                // Situation & observed threat counters
                if (itemId == LaneItemIds.BlightedThorn)
                {
                    if (needAntiHeal && !allyHasAntiHeal)
                    {
                        sc += 0.85f + Mathf.Min(1.05f, Mathf.Max(0f, healThreat - 2.2f) * 0.28f) + (enemyHealItems >= 4 ? 0.18f : 0f);
                    }
                    else if (needAntiHeal && allyHasAntiHeal && healThreat >= 3.4f)
                    {
                        sc += 0.16f;
                    }
                    else if (needAntiHeal)
                    {
                        sc += 0.08f;
                    }
                    else
                    {
                        sc -= 0.30f;
                    }
                }
                else if (itemId == LaneItemIds.KindredCenser)
                {
                    if (allyHasCenser) sc -= 0.85f;
                    else if (isSupport || self.heroId == LaneHeroId.Miravel) sc += 0.65f;
                }
                else if (itemId == LaneItemIds.MomentumGreaves)
                {
                    if (isStandardMode)
                    {
                        if (completedOwnedCount >= 1 && alreadyOwned == 0)
                        {
                            sc += (isJungler || isSupport || self.heroId == LaneHeroId.Swordsman || self.heroId == LaneHeroId.AllPassive || self.heroId == LaneHeroId.Ogre)
                                ? 0.72f
                                : 0.56f;
                            if (objSoon) sc += 0.18f;
                        }
                        else if (alreadyOwned == 0)
                        {
                            sc += (isJungler || self.heroId == LaneHeroId.Swordsman) ? 0.38f : 0.20f;
                        }
                        else
                        {
                            sc -= 1.20f;
                        }
                    }
                    else
                    {
                        sc -= 0.35f;
                    }
                }
                else if (itemId == LaneItemIds.ChaliceOfLife)
                {
                    if ((magicSkew || enemyBurstThreats >= 2) && alreadyOwned == 0 &&
                        (isSupport || self.heroId == LaneHeroId.Ogre || self.heroId == LaneHeroId.AllPassive || self.heroId == LaneHeroId.Swordsman))
                    {
                        sc += 0.42f;
                    }
                }

                if (armorSkew) sc += def.AddArmor * 0.018f;
                if (magicSkew) sc += def.AddMagicResist * 0.018f;
                if (behindSurvive)
                {
                    sc += def.AddMaxHp * 0.0012f + (def.AddArmor + def.AddMagicResist) * 0.012f + def.AddRegen * 0.05f;
                    if (itemId == LaneItemIds.CowardsShield || itemId == LaneItemIds.GiantsHeart || itemId == LaneItemIds.ChaliceOfLife) sc += 0.28f;
                }
                else if (snowballOffense)
                {
                    sc += def.AddAttackDamage * 0.012f + def.AddIntelligence * 0.010f + def.AddAttackSpeed * 0.65f;
                    if (itemId == LaneItemIds.DraconicBlade || itemId == LaneItemIds.ExecutionersAxe || itemId == LaneItemIds.BananaBlade) sc += 0.26f;
                }

                if (enemyArmorItems >= 2 && (itemId == LaneItemIds.DraconicBlade || itemId == LaneItemIds.ExecutionersAxe || itemId == LaneItemIds.BananaBlade))
                {
                    sc += 0.22f;
                }
                if (enemyBurstThreats >= 2 && (itemId == LaneItemIds.GiantsHeart || itemId == LaneItemIds.CowardsShield))
                {
                    sc += 0.18f;
                }
                if (maxEnemyHp >= 1500f && (def.PassiveFlags & ItemPassiveFlags.WoundedStrike) != 0)
                {
                    sc += 0.30f;
                }

                // Specialist bias
                if (spec == BotSpecialistKind.DefensiveCounter)
                {
                    sc += (def.AddArmor + def.AddMagicResist) * 0.009f + def.AddMaxHp * 0.0007f;
                }
                else if (spec == BotSpecialistKind.TeamfightBrawler)
                {
                    sc += def.AddAttackDamage * 0.008f + def.AddIntelligence * 0.006f + ((itemId == LaneItemIds.KindredCenser && !allyHasCenser) ? 0.25f : 0f);
                }
                else if (spec == BotSpecialistKind.JungleTempo && itemId == LaneItemIds.MomentumGreaves)
                {
                    sc += 0.30f;
                }

                // Component continuity & immediate objective power spike
                AutoPurchasePlan auto = LaneItems.ResolveAutoPurchase(itemId, self.items, self.gold, isStandardMode);
                if (auto != null && auto.ValidItem)
                {
                    int targetCost = Mathf.Max(1, auto.TargetItem.Cost > 0 ? auto.TargetItem.Cost : def.Cost);
                    float ownedRatio = 1f - Mathf.Clamp01((float)auto.InitialRemainingCost / targetCost);
                    sc += ownedRatio * 0.72f;
                    if (auto.BuysCompleteTarget)
                    {
                        sc += objSoon ? 1.05f : 0.82f;
                    }
                    else if (auto.CanBuyAnything && completedOwnedCount < 2 && auto.InitialRemainingCost <= self.gold + 450)
                    {
                        sc += 0.24f;
                    }
                }

                // Avoid stacking duplicate unique-passive capstones unless finishing 6th slot
                if (alreadyOwned > 0)
                {
                    sc -= (completedOwnedCount < 4) ? 2.40f * alreadyOwned : 1.15f * alreadyOwned;
                }

                ids[validCount] = itemId;
                scores[validCount] = sc;
                if (sc > bestBaseScore) bestBaseScore = sc;
                validCount++;
            }

            // Seed-controlled exploration ONLY among comparably strong options (within 10% of top)
            bool explore = policyConfig == null || policyConfig.enableShopExploration;
            if (explore && validCount > 1 && bestBaseScore > 0f)
            {
                float band = Mathf.Max(0.14f, Mathf.Abs(bestBaseScore) * 0.10f);
                for (int i = 0; i < validCount; i++)
                {
                    if (bestBaseScore - scores[i] <= band)
                    {
                        uint h = unchecked((uint)(personality.seed * 747796405 + self.id * 2654435761u + completedOwnedCount * 2246822519u + ids[i] * 3266489917u));
                        h ^= h >> 13;
                        h *= 1274126177u;
                        h ^= h >> 16;
                        float jitter = (((h & 0xFFFFu) / 65535f) * 2f - 1f) * 0.09f;
                        scores[i] += jitter;
                    }
                }
            }

            // Insertion sort descending
            for (int i = 1; i < validCount; i++)
            {
                int keyId = ids[i];
                float keyScore = scores[i];
                int j = i - 1;
                while (j >= 0 && scores[j] < keyScore)
                {
                    ids[j + 1] = ids[j];
                    scores[j + 1] = scores[j];
                    j--;
                }
                ids[j + 1] = keyId;
                scores[j + 1] = keyScore;
            }

            int fill = Mathf.Min(outPlan6.Length, validCount);
            for (int i = 0; i < fill; i++) outPlan6[i] = ids[i];
            for (int i = fill; i < outPlan6.Length; i++) outPlan6[i] = LaneItemIds.GiantsHeart;

            nextPurchaseId = LaneBotBuilds.SelectNextPurchaseItemIdV060(self, outPlan6, isStandardMode, out completesTarget);
            int leadItem = fill > 0 ? outPlan6[0] : 0;
            string leadName = LaneItems.TryGet(leadItem, out LaneItemDef ld, isStandardMode) ? ld.Name : leadItem.ToString();
            string tags = $"{(needAntiHeal ? "antiHeal," : "")}{(behindSurvive ? "survive," : (snowballOffense ? "snowball," : ""))}{(armorSkew ? "armor," : (magicSkew ? "mr," : ""))}{(completesTarget ? "spike" : "path")}";
            reasonSummary = $"{leadName}[{tags.TrimEnd(',')}]";
        }

        private static float ScoreHeroAffinity(LaneHeroId heroId, BotRole role, LaneItemDef def, bool isStandardMode)
        {
            float s = 0f;
            switch (heroId)
            {
                case LaneHeroId.Ogre:
                    s += def.AddMaxHp * 0.0018f + def.AddStrength * 0.022f + def.AddAttackDamage * 0.015f + def.AddArmor * 0.015f + def.AddMagicResist * 0.014f + def.AddAgility * 0.014f;
                    if (def.Id == LaneItemIds.ColossusPauldron) s += 0.55f;
                    if (def.Id == LaneItemIds.GiantsHeart) s += 0.45f;
                    if (def.Id == LaneItemIds.DraconicBlade) s += 0.35f;
                    break;

                case LaneHeroId.Miravel:
                    s += def.AddIntelligence * 0.022f + def.AddHealPower * 1.40f + def.AddAlliedAuraRegen * 0.14f + def.AddAbilityHaste * 0.016f + def.AddResourceCostReduction * 0.014f + def.AddMaxMana * 0.0014f;
                    if (def.Id == LaneItemIds.KindredCenser && role == BotRole.Support) s += 0.65f;
                    if (def.Id == LaneItemIds.TidecallerChalice) s += 0.55f;
                    if (def.Id == LaneItemIds.BananaBlade && (role == BotRole.MidSolo || role == BotRole.TopSolo)) s += 0.48f;
                    if (def.Id == LaneItemIds.AstralReservoir) s += 0.42f;
                    break;

                case LaneHeroId.Swordsman:
                    s += def.AddAttackDamage * 0.024f + def.AddAttackSpeed * 1.35f + def.AddAgility * 0.022f + def.AddStrength * 0.016f + def.AddMoveSpeed * 0.35f;
                    if (def.Id == LaneItemIds.DraconicBlade) s += 0.55f;
                    if (def.Id == LaneItemIds.ExecutionersAxe) s += 0.52f;
                    break;

                case LaneHeroId.LaserShooter:
                    s += def.AddIntelligence * 0.026f + def.AddAttackSpeed * 1.10f + def.AddAbilityHaste * 0.018f + def.AddResourceCostReduction * 0.016f + def.AddMaxMana * 0.0014f;
                    if (def.Id == LaneItemIds.AstralReservoir) s += 0.58f;
                    if (def.Id == LaneItemIds.BananaBlade) s += 0.56f;
                    if (def.Id == LaneItemIds.EconomistsTome) s += 0.38f;
                    break;

                case LaneHeroId.AllPassive:
                    s += def.AddStrength * 0.020f + def.AddAgility * 0.018f + def.AddIntelligence * 0.016f + def.AddAttackDamage * 0.018f + def.AddMaxHp * 0.0014f + def.AddArmor * 0.012f;
                    if (def.Id == LaneItemIds.DraconicBlade) s += 0.58f;
                    if (def.Id == LaneItemIds.GiantsHeart) s += 0.52f;
                    if (def.Id == LaneItemIds.ChaliceOfLife) s += 0.36f;
                    break;

                case LaneHeroId.BombPlanter:
                    // Bomb E duration scales strictly with item bonus HP; Q/W/E scale with STR/AGI/INT; bombs scale with AD/INT
                    s += def.AddAttackDamage * 0.018f + def.AddIntelligence * 0.020f + def.AddStrength * 0.016f + def.AddMaxHp * 0.0015f + def.AddMaxMana * 0.0012f + def.AddResourceCostReduction * 0.014f;
                    if (def.Id == LaneItemIds.GiantsHeart) s += 0.50f;
                    if (def.Id == LaneItemIds.AstralReservoir) s += 0.50f;
                    if (def.Id == LaneItemIds.DraconicBlade) s += 0.44f;
                    if (def.Id == LaneItemIds.BananaBlade) s += 0.40f;
                    break;
            }
            if (def.Id == LaneItemIds.EconomistsTome && isStandardMode) s += 0.14f;
            return s;
        }

        private static int CountOwnedItem(int[] items, int itemId)
        {
            if (items == null) return 0;
            int count = 0;
            for (int i = 0; i < items.Length; i++)
            {
                if (LaneItems.MigrateItemId(items[i]) == itemId) count++;
            }
            return count;
        }
    }
}
