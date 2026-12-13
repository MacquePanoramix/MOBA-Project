using Moba.MovementLab;
using UnityEngine;

namespace Moba.LaneSlice
{
    public sealed partial class LaneMatch
    {
        private HeroState CreateHero(int id, LaneTeam team, LaneHeroId heroId, Vector2 pos, float headingDeg)
        {
            var h = new HeroState
            {
                id = id,
                team = team,
                heroId = heroId,
                motor = new MovementMotor(pos, headingDeg),
                prevMotorPos = pos,
                goldExact = tuning.startingGold,
                totalGoldEarned = tuning.startingGold,
                aimDir = team == LaneTeam.Blue ? Vector2.right : Vector2.left,
                firstStrikeIdleTimer = tuning.firstStrikeInactivitySeconds,
            };
            RecalcHeroStats(h, preserveHpRatio: false);
            h.hp = h.maxHp;
            return h;
        }

        private float GetBaseBasicRange(LaneHeroId id)
        {
            switch (id)
            {
                case LaneHeroId.Miravel: return tuning.luisBasicRange;
                case LaneHeroId.Swordsman: return tuning.swordsmanBasicRange;
                case LaneHeroId.LaserShooter: return tuning.laserBasicRange;
                case LaneHeroId.AllPassive: return tuning.allPassiveBasicRange;
                case LaneHeroId.BombPlanter: return tuning.bombPlanterBasicRange;
                default: return 2.2f; // Ogre cannot basic attack
            }
        }

        private float ApplyCdr(HeroState h, float baseCd)
        {
            return Mathf.Max(0.4f, baseCd * CooldownFactor(h.abilityHaste));
        }

        private float ApplyRankedCdr(HeroState h, float baseCd, float perRankReduction, int rank)
        {
            return ApplyCdr(h, baseCd - perRankReduction * tuning.cooldownPerRankScale * Mathf.Max(0, rank - 1));
        }

        private void GetHeroBaseStats(
            LaneHeroId heroId,
            out float baseHp, out float hpPerLvl,
            out float baseAd, out float adPerLvl,
            out float baseArmor, out float baseMr,
            out float baseRegen, out float baseSpeed, out float turnRate,
            out float armorPerLvl, out float mrPerLvl, out float regenPerLvl, out float asPerLvl)
        {
            switch (heroId)
            {
                case LaneHeroId.Ogre:
                    baseHp = 720f; hpPerLvl = 48f; baseAd = 60f; adPerLvl = 5.0f;
                    baseArmor = 16f; baseMr = 12f; baseRegen = 1.6f;
                    baseSpeed = tuning.ogreSpeed; turnRate = tuning.ogreTurnRate;
                    armorPerLvl = 1.85f; mrPerLvl = 1.25f; regenPerLvl = 0.38f; asPerLvl = 0.010f;
                    break;
                case LaneHeroId.Miravel:
                    baseHp = 530f; hpPerLvl = 34f; baseAd = 48f; adPerLvl = 3.5f;
                    baseArmor = 8f; baseMr = 18f; baseRegen = 1.4f;
                    baseSpeed = tuning.luisSpeed; turnRate = tuning.luisTurnRate;
                    armorPerLvl = 1.15f; mrPerLvl = 1.30f; regenPerLvl = 0.25f; asPerLvl = 0.015f;
                    break;
                case LaneHeroId.LaserShooter:
                    baseHp = 480f; hpPerLvl = 30f; baseAd = 46f; adPerLvl = 3.5f;
                    baseArmor = 8f; baseMr = 10f; baseRegen = 1.3f;
                    baseSpeed = tuning.laserSpeed; turnRate = tuning.laserTurnRate;
                    armorPerLvl = 1.05f; mrPerLvl = 0.90f; regenPerLvl = 0.22f; asPerLvl = 0.022f;
                    break;
                case LaneHeroId.AllPassive:
                    baseHp = 640f; hpPerLvl = 44f; baseAd = 56f; adPerLvl = 4.2f;
                    baseArmor = 15f; baseMr = 14f; baseRegen = 1.6f;
                    baseSpeed = tuning.allPassiveSpeed; turnRate = tuning.allPassiveTurnRate;
                    armorPerLvl = 1.70f; mrPerLvl = 1.25f; regenPerLvl = 0.34f; asPerLvl = 0.022f;
                    break;
                case LaneHeroId.BombPlanter:
                    baseHp = 510f; hpPerLvl = 32f; baseAd = 50f; adPerLvl = 3.6f;
                    baseArmor = 10f; baseMr = 11f; baseRegen = 1.4f;
                    baseSpeed = tuning.bombPlanterSpeed; turnRate = tuning.bombPlanterTurnRate;
                    armorPerLvl = 1.15f; mrPerLvl = 1.00f; regenPerLvl = 0.24f; asPerLvl = 0.020f;
                    break;
                default: // Old Man Swordsman
                    baseHp = 615f; hpPerLvl = 40f; baseAd = 54f; adPerLvl = 4.0f;
                    baseArmor = 14f; baseMr = 14f; baseRegen = 1.5f;
                    baseSpeed = tuning.swordsmanSpeed; turnRate = tuning.swordsmanTurnRate;
                    armorPerLvl = 1.65f; mrPerLvl = 1.20f; regenPerLvl = 0.32f; asPerLvl = 0.025f;
                    break;
            }
        }

        private void GetHeroManaBaseAndGrowth(LaneHeroId heroId, out float baseMana, out float manaPerLvl, out float baseRegen, out float regenPerLvl)
        {
            switch (heroId)
            {
                case LaneHeroId.Miravel:
                    baseMana = tuning.miravelBaseMana; manaPerLvl = tuning.miravelManaPerLevel;
                    baseRegen = tuning.miravelBaseManaRegen; regenPerLvl = tuning.miravelManaRegenPerLevel;
                    break;
                case LaneHeroId.LaserShooter:
                    baseMana = tuning.laserBaseMana; manaPerLvl = tuning.laserManaPerLevel;
                    baseRegen = tuning.laserBaseManaRegen; regenPerLvl = tuning.laserManaRegenPerLevel;
                    break;
                case LaneHeroId.BombPlanter:
                    baseMana = tuning.bombPlanterBaseMana; manaPerLvl = tuning.bombPlanterManaPerLevel;
                    baseRegen = tuning.bombPlanterBaseManaRegen; regenPerLvl = tuning.bombPlanterManaRegenPerLevel;
                    break;
                default:
                    baseMana = 0f; manaPerLvl = 0f; baseRegen = 0f; regenPerLvl = 0f;
                    break;
            }
        }

        private void RecalcHeroStats(HeroState h, bool preserveHpRatio)
        {
            float hpRatio = (preserveHpRatio && h.maxHp > 0f) ? Mathf.Clamp01(h.hp / h.maxHp) : 1f;
            float manaRatio = (preserveHpRatio && h.maxMana > 0f) ? Mathf.Clamp01(h.mana / h.maxMana) : 1f;

            float baseHp, hpPerLvl, baseAd, adPerLvl, baseArmor, baseMr, baseRegen, baseSpeed, turnRate;
            float armorPerLvl, mrPerLvl, regenPerLvl, asPerLvl;
            GetHeroBaseStats(h.heroId, out baseHp, out hpPerLvl, out baseAd, out adPerLvl,
                out baseArmor, out baseMr, out baseRegen, out baseSpeed, out turnRate,
                out armorPerLvl, out mrPerLvl, out regenPerLvl, out asPerLvl);

            float itemHp = 0f, itemAd = 0f, itemAs = 0f, itemAh = 0f, itemSpeed = 0f, itemArmor = 0f, itemMr = 0f, itemRegen = 0f;
            float itemStr = 0f, itemAgi = 0f, itemInt = 0f, itemHeal = 0f, itemAuraRegen = 0f;
            float itemMaxMana = 0f, itemManaRegen = 0f, itemPctManaRegen = 0f, itemRcr = 0f;
            ItemPassiveFlags rawPassives = ItemPassiveFlags.None;

            for (int i = -1; i < h.items.Length; i++)
            {
                int slotItemId = i < 0 ? h.starterItemId : h.items[i];
                if (slotItemId == 0 || !LaneItems.TryGet(slotItemId, out LaneItemDef item, tuning.isStandardMode)) continue;
                itemHp += item.AddMaxHp;
                itemAd += item.AddAttackDamage;
                itemAs += item.AddAttackSpeed;
                itemAh += item.AddAbilityHaste;
                itemSpeed += item.AddMoveSpeed;
                itemArmor += item.AddArmor;
                itemMr += item.AddMagicResist;
                itemRegen += item.AddRegen;
                itemStr += item.AddStrength;
                itemAgi += item.AddAgility;
                itemInt += item.AddIntelligence;
                itemHeal += item.AddHealPower;
                itemAuraRegen += item.AddAlliedAuraRegen;
                itemMaxMana += item.AddMaxMana;
                itemManaRegen += item.AddManaRegen;
                itemPctManaRegen += item.AddPercentManaRegen;
                itemRcr += item.AddResourceCostReduction;
                rawPassives |= item.PassiveFlags;
            }

            LaneBalanceProfile bp = tuning.balanceProfile;
            int rawLvlOff = Mathf.Max(0, h.level - 1);
            bool useSep = bp != null && bp.useSeparatedStandardGrowth;
            float hpEffLvl = useSep ? rawLvlOff * bp.hpGrowthScale : rawLvlOff * tuning.levelStatGrowthScale;
            float adEffLvl = useSep ? rawLvlOff * bp.adGrowthScale : rawLvlOff * tuning.levelStatGrowthScale;
            float natArmor = useSep ? armorPerLvl * rawLvlOff * bp.armorGrowthScale : 0f;
            float natMr = useSep ? mrPerLvl * rawLvlOff * bp.mrGrowthScale : 0f;
            float natRegen = useSep ? regenPerLvl * rawLvlOff * bp.hpRegenGrowthScale : 0f;
            float natAs = useSep ? asPerLvl * rawLvlOff * bp.asGrowthScale : 0f;
            float manaEffLvl = useSep ? rawLvlOff * bp.manaGrowthScale : rawLvlOff * tuning.levelStatGrowthScale;
            float manaRegenEffLvl = useSep ? rawLvlOff * bp.manaRegenGrowthScale : rawLvlOff * tuning.levelStatGrowthScale;

            float ovMaxHp = 0f, ovAd = 0f, ovAs = 0f, ovAh = 0f, ovHeal = 0f;
            float ovMaxMana = 0f, ovManaRegen = 0f, ovPctManaRegen = 0f, ovRcr = 0f;
            PreviewStatOverrides ov = default;
            bool hasOv = (previewActorOverrides.TryGetValue(h.id, out ov) && ov.enabled) ||
                         (previewOverrides.TryGetValue(h.team, out ov) && ov.enabled);
            if (hasOv)
            {
                itemStr += Mathf.Max(0f, ov.bonusStrength);
                itemAgi += Mathf.Max(0f, ov.bonusAgility);
                itemInt += Mathf.Max(0f, ov.bonusIntelligence);
                ovAd = ov.bonusAttackDamage;
                ovAs = ov.bonusAttackSpeed;
                ovAh = ov.bonusAbilityHaste;
                ovHeal = ov.bonusHealPower;
                ovMaxHp = ov.bonusMaxHp;
                ovMaxMana = ov.bonusMaxMana;
                ovManaRegen = ov.bonusManaRegen;
                ovPctManaRegen = ov.bonusPercentManaRegen;
                ovRcr = ov.bonusResourceCostReduction;
            }

            // Core rule (01_CORE_SYSTEMS): Str/Agi/Int start at 0 (LoL AP model) and confer ZERO inherent universal stats.
            GetHeroBlessingBonus(h, out TeamBlessingBonus bless);
            h.strength = itemStr + bless.addStr;
            h.agility = itemAgi + bless.addAgi;
            h.intelligence = itemInt + bless.addInt;
            h.passiveFlags = LaneItems.NormalizeEffectivePassives(rawPassives);
            if (!h.HasPassive(ItemPassiveFlags.Windstrider))
            {
                h.momentumFactor = 0f;
                h.momentumBonus = 0f;
            }
            if (!h.HasPassive(ItemPassiveFlags.AdaptiveScales))
            {
                h.adaptiveScales.Clear();
            }
            bool cowardOwned = h.HasPassive(ItemPassiveFlags.FlightReflex);
            h.hasCowardsShield = cowardOwned;
            if (!cowardOwned)
            {
                h.cowardShieldFactor = 0f;
                h.cowardShieldBonus = 0f;
            }
            else
            {
                h.cowardShieldBonus = tuning.cowardShieldResistFormula.Evaluate(1, h.agility) * h.cowardShieldFactor;
            }

            // New W (Stance Temper): stacks & rank scaling read h.rankW (scaled in Standard for Rank 6 balance)
            float swordRankStep = tuning.isStandardMode ? 0.44f : 1f;
            float swordBonus = h.swordStacks * (tuning.swordsmanWStackGain + 2f * swordRankStep * Mathf.Max(0, h.rankW - 1));
            float swordShred = h.swordDebuffStacks * tuning.swordsmanWStackShred;
            float moltenShred = ComputeTotalHeatShred(h.heatEntries);

            h.maxHp = Mathf.Max(100f, baseHp + hpPerLvl * hpEffLvl + itemHp + ovMaxHp + bless.addMaxHp);
            h.itemBonusHp = Mathf.Max(0f, itemHp + ovMaxHp);
            float giantsMightAd = h.HasPassive(ItemPassiveFlags.GiantsMight)
                ? h.maxHp * tuning.giantsMightAdPerMaxHp
                : 0f;
            h.healPower = Mathf.Max(0.1f, 1f + itemHeal + ovHeal + h.takedownHealBonus + bless.addHealPower);
            h.lifesteal = Mathf.Max(0f, h.testLifesteal);
            h.tenacity = Mathf.Clamp(h.testTenacity + bless.tenacity, 0f, 0.75f);
            h.abilityFlatMoveSpeed = h.testAbilityFlatMs + bless.addMs;

            float passiveQAs = 0f;
            float passiveRAd = 0f;
            float awakenRes = 0f;
            if (h.heroId == LaneHeroId.AllPassive)
            {
                float amp = h.passiveAwakened ? (1f + tuning.allPassiveAwakenAmp) : 1f;
                if (h.passiveQBuffTimer > 0f && h.rankQ > 0)
                {
                    passiveQAs = tuning.allPassiveQAsFormula.Evaluate(h.rankQ, 0f) * amp;
                }
                if (h.passiveEBuffTimer > 0f && h.rankE > 0)
                {
                    h.abilityFlatMoveSpeed += tuning.allPassiveEMsFormula.Evaluate(h.rankE, h.agility) * amp;
                }
                if (h.passiveRBuffTimer > 0f && h.rankR > 0)
                {
                    passiveRAd = tuning.allPassiveRAdFormula.Evaluate(h.rankR, h.strength) * amp;
                }
                h.passiveWActiveRadius = (h.passiveWBuffTimer > 0f && h.rankW > 0)
                    ? tuning.allPassiveWRadiusFormula.Evaluate(h.rankW, h.strength) * amp
                    : 0f;
                if (h.passiveAwakened)
                {
                    awakenRes = tuning.allPassiveAwakenResistFormula.Evaluate(1, h.strength);
                    h.tenacity = Mathf.Clamp(h.tenacity + tuning.allPassiveAwakenTenacity, 0f, 0.75f);
                    h.lifesteal += tuning.allPassiveAwakenLifestealBase * h.healPower;
                }
                h.passiveAwakenMaxDuration = tuning.allPassiveAwakenDurationFormula.Evaluate(1, h.intelligence);
            }

            h.attackDamage = Mathf.Max(1f, baseAd + adPerLvl * adEffLvl + itemAd + ovAd + giantsMightAd + passiveRAd + bless.addAd);
            h.bonusAttackSpeed = Mathf.Max(0f, natAs + itemAs + ovAs + passiveQAs + bless.addAs);
            // v0.2.8 Global unbounded diminishing Attack Speed: EffectiveAS = sqrt(1 + k * BonusAS)
            h.attackSpeed = LaneTuning.EffectiveAttackSpeed(h.bonusAttackSpeed, tuning.attackSpeedCurveK);
            h.abilityHaste = Mathf.Max(0f, itemAh + ovAh + bless.addAh);
            h.cooldownReduction = h.abilityHaste / (100f + h.abilityHaste);
            h.armor = baseArmor + natArmor + itemArmor + swordBonus - swordShred - moltenShred + h.cowardShieldBonus + awakenRes + bless.addArmor;
            h.magicResist = baseMr + natMr + itemMr + swordBonus - swordShred - moltenShred + h.cowardShieldBonus + awakenRes + bless.addMr;
            float vitalityRegen = h.vitalityBuffTimer > 0f
                ? tuning.vitalityBuffFlatRegen + h.maxHp * tuning.vitalityBuffPctMaxHpRegen
                : 0f;
            h.regenRate = baseRegen + natRegen + itemRegen + vitalityRegen + bless.addRegen;
            h.itemAlliedAuraRegen = itemAuraRegen;
            float buffSpeedMult = 1f;
            if (h.wandererBuffTimer > 0f && h.lastHeroDamageAge >= 4.0f && h.lastCombatDealtHeroAge >= 4.0f)
            {
                buffSpeedMult += tuning.wandererBuffSpeedBonus;
            }
            if (h.trailblazerTimer > 0f && h.HasPassive(ItemPassiveFlags.Trailblazer) &&
                h.lastHeroDamageAge >= 3.0f && h.lastCombatDealtHeroAge >= 3.0f && IsInTrailblazerZone(h))
            {
                buffSpeedMult += tuning.trailblazerSpeedBonus * ComputeHatchetLaneSafeguard(h);
            }
            // Approved MS order: aggregate item flat+passive MS -> apply item-only diminishing curve -> add innate & ability MS -> apply % mods
            float rawItemMs = itemSpeed + h.momentumBonus + h.slipperyBonus;
            float effItemMs = (bp != null && bp.useItemMoveSpeedDiminishing)
                ? LaneBalanceProfile.EffectiveItemMoveSpeed(rawItemMs, bp.itemMoveSpeedCurveK)
                : rawItemMs;
            h.moveSpeed = (baseSpeed + effItemMs + h.abilityFlatMoveSpeed) * (1f + h.abilityPctMoveSpeed) * buffSpeedMult;
            h.turnRate = turnRate;

            h.resourceKind = GetHeroResourceKind(h.heroId);
            if (h.resourceKind == HeroResourceKind.Mana)
            {
                GetHeroManaBaseAndGrowth(h.heroId, out float bMana, out float mPerLvl, out float bRegen, out float rPerLvl);

                h.rcrStat = Mathf.Max(0f, itemRcr + ovRcr + bless.addRcr);
                h.rcrPct = Mathf.Clamp(tuning.resourceCostReductionFormula.Evaluate(1, h.rcrStat), 0f, 0.99f);
                h.maxMana = Mathf.Max(1f, bMana + mPerLvl * manaEffLvl + itemMaxMana + ovMaxMana);
                float passivePctManaRegen = h.HasPassive(ItemPassiveFlags.AstralSurge)
                    ? tuning.astralSurgePctManaRegen
                    : (h.HasPassive(ItemPassiveFlags.Wellspring) ? tuning.wellspringPctManaRegen : 0f);
                h.percentManaRegenPerSec = Mathf.Max(0f, itemPctManaRegen + ovPctManaRegen + passivePctManaRegen);
                float flatRegen = Mathf.Max(0f, bRegen + rPerLvl * manaRegenEffLvl + itemManaRegen + ovManaRegen + bless.addManaRegen);
                h.manaRegen = flatRegen + h.maxMana * h.percentManaRegenPerSec;
                h.mana = preserveHpRatio ? Mathf.Clamp(h.maxMana * manaRatio, 0f, h.maxMana) : h.maxMana;
                h.netManaRegen = h.manaRegen;
            }
            else
            {
                h.rcrStat = 0f;
                h.rcrPct = 0f;
                h.maxMana = 0f;
                h.percentManaRegenPerSec = 0f;
                h.manaRegen = 0f;
                h.mana = 0f;
                h.netManaRegen = 0f;
            }

            if (h.heroId == LaneHeroId.Ogre)
            {
                h.ogreWindupSpeed = tuning.ogreWindupSpeedFormula.Evaluate(1, h.agility);
                h.ogreRecoverSpeed = h.attackSpeed;
                h.ogreAnimSpeed = h.ogreWindupSpeed;
                if (h.phase == LanePhase.Channeling || h.phase == LanePhase.ComboSeq)
                {
                    h.scale = tuning.ogreRScaleFormula.Evaluate(Mathf.Max(1, h.rankR), h.strength);
                }
                else
                {
                    h.scale = 1f;
                }
            }
            else
            {
                h.ogreWindupSpeed = 1f;
                h.ogreRecoverSpeed = 1f;
                h.ogreAnimSpeed = 1f;
                h.scale = (h.heroId == LaneHeroId.AllPassive && h.passiveAwakened) ? 1.12f : 1f;
            }

            if (preserveHpRatio)
            {
                h.hp = Mathf.Clamp(h.maxHp * hpRatio, 1f, h.maxHp);
            }
        }

        private void TickHeroes(float dt)
        {
            for (int i = 0; i < heroes.Count; i++)
            {
                HeroState h = heroes[i];
                TickSingleHero(h, dt);
                if (h.phase != LanePhase.Dead)
                {
                    if (h.heroId == LaneHeroId.AllPassive)
                    {
                        TickAllPassiveHero(h, dt);
                    }
                    else if (h.heroId == LaneHeroId.BombPlanter)
                    {
                        TickBombPlanterW(h, dt);
                    }
                    if (h.hasCowardsShield)
                    {
                        UpdateCowardsShield(h, dt);
                    }
                    h.prevMotorPos = h.motor.Position;
                }
                else
                {
                    h.prevMotorPos = h.motor.Position;
                }
            }
        }

        private void TickSingleHero(HeroState h, float dt)
        {
            if (!tuning.isStandardMode || matchTime >= 0f)
            {
                AddGold(h, tuning.passiveGoldPerSecond * dt);
                if (h.HasPassive(ItemPassiveFlags.GuidingFlame))
                {
                    AddGold(h, tuning.lanternGuidingFlameGps * ComputeLanternSoftAbuseMult(h) * dt);
                }
            }
            if (h.HasPassive(ItemPassiveFlags.Companionship))
            {
                if (h.lanternCharges < tuning.lanternMaxCharges)
                {
                    h.lanternChargeTimer += dt;
                    while (h.lanternChargeTimer >= tuning.lanternChargeSeconds && h.lanternCharges < tuning.lanternMaxCharges)
                    {
                        h.lanternChargeTimer -= tuning.lanternChargeSeconds;
                        h.lanternCharges++;
                    }
                }
                else
                {
                    h.lanternChargeTimer = 0f;
                }
            }
            else
            {
                h.lanternCharges = 0;
                h.lanternChargeTimer = 0f;
            }

            if (h.wardCharges < tuning.wardMaxCharges)
            {
                float rechargeDur = h.HasPassive(ItemPassiveFlags.GuidingLight)
                    ? tuning.wardChargeLanternSeconds
                    : tuning.wardChargeNormalSeconds;
                h.wardChargeTimer += dt;
                while (h.wardChargeTimer >= rechargeDur && h.wardCharges < tuning.wardMaxCharges)
                {
                    h.wardChargeTimer -= rechargeDur;
                    h.wardCharges++;
                }
            }
            else
            {
                h.wardChargeTimer = 0f;
            }

            h.cdQ = Mathf.Max(0f, h.cdQ - dt);
            h.cdW = Mathf.Max(0f, h.cdW - dt);
            h.cdE = Mathf.Max(0f, h.cdE - dt);
            h.cdR = Mathf.Max(0f, h.cdR - dt);

            if (h.phase == LanePhase.Dead)
            {
                h.respawnTimer = Mathf.Max(0f, h.respawnTimer - dt);
                if (h.respawnTimer <= 0f)
                {
                    int teamSlotIdx = 0;
                    for (int ti = 0; ti < heroes.Count; ti++)
                    {
                        if (heroes[ti].id == h.id) break;
                        if (heroes[ti].team == h.team) teamSlotIdx++;
                    }
                    Vector2 spawn = ComputeCompactFountainSpawnPos(map.SpawnPos(h.team), teamSlotIdx, h.team);
                    h.motor = new MovementMotor(spawn, h.team == LaneTeam.Blue ? 90f : 270f);
                    h.prevMotorPos = spawn;
                    RecalcHeroStats(h, preserveHpRatio: false);
                    h.hp = h.maxHp;
                    h.phase = LanePhase.Idle;
                    h.activeSlot = LaneAbilitySlot.None;
                    h.scale = 1f;
                    h.damageReduction = 0f;
                    h.damageTakenMult = 1f;
                    h.healReceivedMult = 1f;
                    h.cowardRetreatStreak = 0f;
                    h.cowardGraceTimer = 0f;
                    h.cowardShieldState = 0;
                    h.laserSlowOverlapCount = 0;
                    h.laserSlowElapsed = 0f;
                    h.laserEStepPending = false;
                    h.swordsmanLastStrikeHeavy = false;
                    h.firstStrikeIdleTimer = tuning.firstStrikeInactivitySeconds;
                    h.silenceTimer = 0f;
                    h.rootTimer = 0f;
                    h.invulnerableTimer = 0f;
                    h.unstoppableTimer = 0f;
                    h.wasWandererOoc = false;
                    h.wasTrailblazerActive = false;
                }
                return;
            }

            h.damageTakenMult = 1f;
            h.healReceivedMult = 1f;
            ReapplyActiveZonesOnHero(h);

            // Timers: damage age, Momentum Greaves, Shield, Grievous, Slippery Trickster, First Strike, Stage F Buffs/Trailblazer
            h.lastHeroDamageAge += dt;
            h.lastCombatDealtHeroAge += dt;
            if (h.bushRevealTimer > 0f) h.bushRevealTimer = Mathf.Max(0f, h.bushRevealTimer - dt);
            if (h.silenceTimer > 0f) h.silenceTimer = Mathf.Max(0f, h.silenceTimer - dt);
            if (h.rootTimer > 0f) h.rootTimer = Mathf.Max(0f, h.rootTimer - dt);
            if (h.invulnerableTimer > 0f) h.invulnerableTimer = Mathf.Max(0f, h.invulnerableTimer - dt);
            if (h.unstoppableTimer > 0f) h.unstoppableTimer = Mathf.Max(0f, h.unstoppableTimer - dt);

            bool stageFBuffChanged = false;
            if (h.vitalityBuffTimer > 0f)
            {
                h.vitalityBuffTimer = Mathf.Max(0f, h.vitalityBuffTimer - dt);
                if (h.vitalityBuffTimer <= 0f) stageFBuffChanged = true;
            }
            if (h.wandererBuffTimer > 0f)
            {
                h.wandererBuffTimer = Mathf.Max(0f, h.wandererBuffTimer - dt);
                if (h.wandererBuffTimer <= 0f) stageFBuffChanged = true;
            }
            bool isWandererOoc = h.wandererBuffTimer > 0f && h.lastHeroDamageAge >= 4.0f && h.lastCombatDealtHeroAge >= 4.0f;
            if (isWandererOoc != h.wasWandererOoc)
            {
                h.wasWandererOoc = isWandererOoc;
                stageFBuffChanged = true;
            }
            if (h.trailblazerTimer > 0f)
            {
                h.trailblazerTimer = Mathf.Max(0f, h.trailblazerTimer - dt);
            }
            bool trailActiveNow = h.trailblazerTimer > 0f && h.HasPassive(ItemPassiveFlags.Trailblazer) &&
                h.lastHeroDamageAge >= 3.0f && h.lastCombatDealtHeroAge >= 3.0f && IsInTrailblazerZone(h);
            if (trailActiveNow != h.wasTrailblazerActive)
            {
                h.wasTrailblazerActive = trailActiveNow;
                stageFBuffChanged = true;
            }
            if (h.hatchetMomentumStacks > 0 && matchTime - h.hatchetLastCampClearTime >= tuning.hatchetDecayDelay)
            {
                h.hatchetDecayAccum += dt;
                if (h.hatchetDecayAccum >= tuning.hatchetDecayInterval)
                {
                    h.hatchetDecayAccum -= tuning.hatchetDecayInterval;
                    h.hatchetMomentumStacks = Mathf.Max(0, h.hatchetMomentumStacks - 1);
                }
            }
            if (stageFBuffChanged) RecalcHeroStats(h, preserveHpRatio: true);
            if (h.fountainRushCd > 0f) h.fountainRushCd = Mathf.Max(0f, h.fountainRushCd - dt);
            bool inFountainNow = map.IsInFountain(h.team, h.motor.Position);
            if (tuning.isStandardMode)
            {
                if (inFountainNow)
                {
                    h.wasInFountain = true;
                }
                else if (h.wasInFountain)
                {
                    h.wasInFountain = false;
                    if (h.fountainRushCd <= 0f)
                    {
                        h.fountainRushTimer = tuning.fountainDepartureDuration;
                        h.fountainRushCd = tuning.fountainDepartureCooldown;
                    }
                }
                if (h.fountainRushTimer > 0f)
                {
                    if (h.phase != LanePhase.Idle || h.lastHeroDamageAge < 0.1f)
                    {
                        h.fountainRushTimer = 0f;
                    }
                    else
                    {
                        h.fountainRushTimer = Mathf.Max(0f, h.fountainRushTimer - dt);
                    }
                }
            }
            if (h.colossusCd > 0f) h.colossusCd = Mathf.Max(0f, h.colossusCd - dt);
            if (h.shieldTimer > 0f)
            {
                h.shieldTimer = Mathf.Max(0f, h.shieldTimer - dt);
                if (h.shieldTimer <= 0f) h.shieldHp = 0f;
            }
            if (h.grievousTimer > 0f) h.grievousTimer = Mathf.Max(0f, h.grievousTimer - dt);
            if (h.slipperyCd > 0f) h.slipperyCd = Mathf.Max(0f, h.slipperyCd - dt);
            if (h.phase != LanePhase.Windup && !h.twinSecondPending)
            {
                h.firstStrikeIdleTimer = Mathf.Min(tuning.firstStrikeInactivitySeconds, h.firstStrikeIdleTimer + dt);
            }

            bool momentumChanged = false;
            if (h.HasPassive(ItemPassiveFlags.Windstrider))
            {
                float targetM = (h.motor.IsMoving && h.lastHeroDamageAge > 2.0f)
                    ? Mathf.Min(1f, h.momentumFactor + dt / 3.0f)
                    : Mathf.Max(0f, h.momentumFactor - dt / 1.5f);
                if (Mathf.Abs(targetM - h.momentumFactor) > 0.0001f)
                {
                    h.momentumFactor = targetM;
                    StatFormula windFormula = (tuning.balanceProfile != null && tuning.balanceProfile.useStandardItemMoveSpeedOverrides)
                        ? tuning.balanceProfile.standardMomentumGreavesFormula
                        : tuning.momentumGreavesFormula;
                    float nextBonus = windFormula.Evaluate(1, h.agility) * h.momentumFactor;
                    if (Mathf.Abs(nextBonus - h.momentumBonus) > 0.02f) momentumChanged = true;
                    h.momentumBonus = nextBonus;
                }
            }

            if (h.slipperyTimer > 0f)
            {
                h.slipperyTimer = Mathf.Max(0f, h.slipperyTimer - dt);
                float nextSlip = h.slipperyTimer > 0f
                    ? h.slipperyInitialBonus * (h.slipperyTimer / Mathf.Max(0.1f, tuning.slipperyTricksterDuration))
                    : 0f;
                if (Mathf.Abs(nextSlip - h.slipperyBonus) > 0.01f || nextSlip == 0f) momentumChanged = true;
                h.slipperyBonus = nextSlip;
            }

            if (h.invisTimer > 0f)
            {
                h.invisTimer = Mathf.Max(0f, h.invisTimer - dt);
                if (h.invisTimer <= 0f) h.invisible = false;
            }

            if (h.wardTimer > 0f) h.wardTimer = Mathf.Max(0f, h.wardTimer - dt);
            if (h.stunTimer > 0f) h.stunTimer = Mathf.Max(0f, h.stunTimer - dt);
            if (h.slowTimer > 0f)
            {
                h.laserSlowElapsed += dt;
                h.slowTimer = Mathf.Max(0f, h.slowTimer - dt);
                if (h.slowTimer <= 0f)
                {
                    h.slowAmount = 0f;
                    h.laserSlowOverlapCount = 0;
                    h.laserSlowElapsed = 0f;
                }
            }
            else if (h.laserSlowOverlapCount > 0)
            {
                h.laserSlowOverlapCount = 0;
                h.laserSlowElapsed = 0f;
            }
            if (h.swordMarkTimer > 0f) h.swordMarkTimer = Mathf.Max(0f, h.swordMarkTimer - dt);
            if (h.laserStackTimer > 0f)
            {
                h.laserStackTimer -= dt;
                if (h.laserStackTimer <= 0f)
                {
                    h.laserStackTimer = 0f;
                    h.laserStacks = 0;
                }
            }

            bool recalcNeeded = false;
            if (h.swordStackTimer > 0f)
            {
                h.swordStackTimer -= dt;
                if (h.swordStackTimer <= 0f)
                {
                    h.swordStackTimer = 0f;
                    h.swordStacks = 0;
                    recalcNeeded = true;
                }
            }
            if (h.swordDebuffTimer > 0f)
            {
                h.swordDebuffTimer -= dt;
                if (h.swordDebuffTimer <= 0f)
                {
                    h.swordDebuffTimer = 0f;
                    h.swordDebuffStacks = 0;
                    recalcNeeded = true;
                }
            }

            // Adaptive Scales one-by-one decay after hold period
            for (int sc = h.adaptiveScales.Count - 1; sc >= 0; sc--)
            {
                AdaptiveScalesEntry e = h.adaptiveScales[sc];
                if (e.stacks <= 0)
                {
                    h.adaptiveScales.RemoveAt(sc);
                    continue;
                }
                if (e.holdTimer > 0f)
                {
                    e.holdTimer -= dt;
                }
                else
                {
                    e.decayAccum += dt;
                    if (e.decayAccum >= tuning.adaptiveScalesDecayStep)
                    {
                        e.decayAccum -= tuning.adaptiveScalesDecayStep;
                        e.stacks--;
                        if (e.stacks <= 0) h.adaptiveScales.RemoveAt(sc);
                    }
                }
            }

            // Shared Heat (Dragonfire DoT + Molten Edge shred decay)
            if (h.heatEntries.Count > 0)
            {
                float heatHalf = Mathf.Max(0.1f, tuning.draconicHeatHalfPoint);
                for (int hi = h.heatEntries.Count - 1; hi >= 0; hi--)
                {
                    HeatEntry he = h.heatEntries[hi];
                    if (he.stacks <= 0)
                    {
                        h.heatEntries.RemoveAt(hi);
                        recalcNeeded = true;
                        continue;
                    }
                    he.dotAccum += dt;
                    while (he.dotAccum >= 0.5f && h.phase != LanePhase.Dead)
                    {
                        he.dotAccum -= 0.5f;
                        HeroState owner = FindHeroById(he.ownerHeroId);
                        float intel = owner != null ? owner.intelligence : 0f;
                        float dps = tuning.dragonfireDpsFormula.Evaluate(1, intel);
                        float stackFactor = he.stacks / (he.stacks + heatHalf);
                        DealDamageToHero(h, dps * 0.5f * stackFactor, isMagic: true, isTrueDamage: false,
                            he.ownerHeroId, owner != null ? owner.team : (h.team == LaneTeam.Blue ? LaneTeam.Red : LaneTeam.Blue),
                            triggerMiravelWard: false, flags: DamageFlags.DamageOverTime);
                        if (h.phase == LanePhase.Dead) return;
                    }
                    if (he.holdTimer > 0f)
                    {
                        he.holdTimer -= dt;
                    }
                    else
                    {
                        he.decayAccum += dt;
                        if (he.decayAccum >= tuning.draconicHeatDecayStep)
                        {
                            he.decayAccum -= tuning.draconicHeatDecayStep;
                            he.stacks--;
                            recalcNeeded = true;
                            if (he.stacks <= 0) h.heatEntries.RemoveAt(hi);
                        }
                    }
                }
            }

            // Ancient Vitality deferred damage payout (even distribution, no double mitigation/re-deferral, credits original attacker)
            if (h.deferredDamage.Count > 0)
            {
                for (int di = h.deferredDamage.Count - 1; di >= 0; di--)
                {
                    DeferredDamageEntry de = h.deferredDamage[di];
                    de.elapsed += dt;
                    float frac = de.duration > 0.0001f ? Mathf.Clamp01(de.elapsed / de.duration) : 1f;
                    float targetPaid = de.totalAmount * frac;
                    float payNow = Mathf.Max(0f, targetPaid - de.paidSoFar);
                    de.paidSoFar += payNow;
                    if (payNow > 0f)
                    {
                        if (de.attackerTeam != h.team && h.invulnerableTimer <= 0f)
                        {
                            CancelRecall(h);
                        }
                        float hpBeforePay = h.hp;
                        h.hp = Mathf.Max(0f, h.hp - payNow);
                        h.telemetry.damageTakenEffective += Mathf.Max(0f, hpBeforePay - h.hp);
                        if (h.hp <= 0f)
                        {
                            OnHeroKilled(h, de.attackerHeroId, de.attackerTeam);
                            return;
                        }
                    }
                    if (de.elapsed >= de.duration - 0.0001f)
                    {
                        h.deferredDamage.RemoveAt(di);
                    }
                }
            }

            if (recalcNeeded || momentumChanged) RecalcHeroStats(h, preserveHpRatio: true);

            // Miravel E Curse tick
            if (h.curseTimer > 0f)
            {
                h.curseTimer = Mathf.Max(0f, h.curseTimer - dt);
                h.curseTickAccum += dt;
                if (h.curseTickAccum >= 0.5f)
                {
                    h.curseTickAccum -= 0.5f;
                    HeroState source = FindHeroById(h.curseSourceHeroId) ?? GetEnemyHero(h.team);
                    int rankE = Mathf.Max(1, source.rankE);
                    float baseDps = tuning.luisCurseDpsFormula.Evaluate(rankE, source.intelligence);
                    float stackMult = 1f + 0.35f * Mathf.Max(0, h.curseStacks - 1);
                    DealDamageToHero(h, baseDps * 0.5f * stackMult, isMagic: true, isTrueDamage: false,
                        source.id, source.team, triggerMiravelWard: false);
                    PushEvent(LaneEventKind.LuisCurseProc, source.team, h.motor.Position, Vector2.up, 0.7f, h.curseStacks, string.Empty);
                    if (h.phase == LanePhase.Dead) return;
                }
                if (h.curseTimer <= 0f) h.curseStacks = 0;
            }

            // Passive health regen + Miravel aura (INT radius, HealPower allied & drain, can push negative!) + universal Kindred Charm aura + Salve
            float allyAura = 0f;
            float enemyPenalty = 0f;
            HeroState drainSource = null;
            for (int j = 0; j < heroes.Count; j++)
            {
                HeroState other = heroes[j];
                if (other.phase == LanePhase.Dead) continue;
                float d = Vector2.Distance(h.motor.Position, other.motor.Position);

                // Kindred Charm allied regen aura works for ANY hero purchasing the item
                if (other.team == h.team && other.itemAlliedAuraRegen > 0f && d <= tuning.kindredAuraRadius)
                {
                    allyAura += other.itemAlliedAuraRegen * other.healPower;
                    if (other.id != h.id && h.hp < h.maxHp) RecordAlliedHelper(h, other.id);
                }

                if (other.heroId != LaneHeroId.Miravel) continue;
                float mirRadius = tuning.luisAuraRadiusFormula.Evaluate(1, other.intelligence);
                if (d > mirRadius) continue;

                float auraLvlScale = tuning.isStandardMode ? tuning.levelStatGrowthScale : 1.0f;
                if (other.team == h.team)
                {
                    allyAura += (tuning.luisAllyAuraRegenBase + 0.35f * auraLvlScale * (other.level - 1)) * other.healPower;
                    if (other.id != h.id && h.hp < h.maxHp) RecordAlliedHelper(h, other.id);
                }
                else
                {
                    enemyPenalty += (tuning.luisEnemyAuraRegenPenaltyBase + 0.35f * auraLvlScale * (other.level - 1)) * other.healPower;
                    drainSource = other;
                    RecordEnemyAssistTouch(h, other.id);
                }
            }

            h.miravelLifeAura = allyAura;
            h.miravelDrainAura = enemyPenalty;

            float salveRegen = (h.HasPassive(ItemPassiveFlags.MossMend) && h.lastHeroDamageAge >= tuning.woodlandSalveOutOfCombat) ? tuning.woodlandSalveRegen : 0f;
            float primordialRegen = h.HasPassive(ItemPassiveFlags.PrimordialVitality)
                ? tuning.primordialVitalityMaxRegen * (1f - Mathf.Clamp01(h.hp / Mathf.Max(1f, h.maxHp)))
                : 0f;
            float grievousMult = h.grievousTimer > 0f ? (1f - tuning.grievousHealReduction) : 1f;
            float netRegen = h.regenRate + allyAura + salveRegen + primordialRegen - enemyPenalty;
            if (netRegen > 0f)
            {
                float fountainMult = ComputeFountainOfLifeMult(h, HealSourceKind.NaturalRegen);
                float effectivePositive = netRegen * h.healReceivedMult * fountainMult * grievousMult;
                h.netRegenRate = effectivePositive;
                h.hp = Mathf.Min(h.maxHp, h.hp + effectivePositive * dt);
            }
            else if (netRegen < 0f)
            {
                // Provisional rule (05_OPEN_QUESTIONS): negative natural regeneration applies raw HP decay
                // bypassing Grievous Wounds, resistances, shields, and E Ward; grants Miravel kill credit if lethal.
                h.netRegenRate = netRegen;
                float hpBeforeDecay = h.hp;
                h.hp = Mathf.Max(0f, h.hp + netRegen * dt);
                float actualDecay = Mathf.Max(0f, hpBeforeDecay - h.hp);
                if (actualDecay > 0f)
                {
                    h.telemetry.damageTakenEffective += actualDecay;
                    if (drainSource != null && drainSource.team != h.team)
                    {
                        drainSource.telemetry.heroDamageEffective += actualDecay;
                    }
                }
                if (drainSource != null && drainSource.team != h.team && h.invulnerableTimer <= 0f)
                {
                    CancelRecall(h);
                }
                if (h.heroId == LaneHeroId.AllPassive && h.rankW > 0 && drainSource != null && drainSource.team != h.team && h.invulnerableTimer <= 0f)
                {
                    OnAllPassiveHeroTookPvpDamage(h);
                }
                if (h.hp <= 0f)
                {
                    int srcId = drainSource != null ? drainSource.id : 0;
                    LaneTeam srcTeam = drainSource != null ? drainSource.team : (h.team == LaneTeam.Blue ? LaneTeam.Red : LaneTeam.Blue);
                    OnHeroKilled(h, srcId, srcTeam);
                    return;
                }
            }
            else
            {
                h.netRegenRate = 0f;
            }
            TickFountainHealingAndLaser(h, dt);
            if (h.phase == LanePhase.Dead) return;
            ClearShopUndoIfInvalid(h);
            EnforceOpeningGateConstraint(h);
            // Lingering Restoration delayed healing ticks (never recursively stored, never Fountain-of-Life double-amped)
            if (h.deferredHeals.Count > 0)
            {
                for (int hl = h.deferredHeals.Count - 1; hl >= 0; hl--)
                {
                    DeferredHealEntry he = h.deferredHeals[hl];
                    he.elapsed += dt;
                    float frac = he.duration > 0.0001f ? Mathf.Clamp01(he.elapsed / he.duration) : 1f;
                    float targetPaid = he.totalAmount * frac;
                    float payNow = Mathf.Max(0f, targetPaid - he.paidSoFar);
                    he.paidSoFar += payNow;
                    if (payNow > 0f) HealHero(h, payNow, HealSourceKind.LingeringRestoration);
                    if (he.elapsed >= he.duration - 0.0001f) h.deferredHeals.RemoveAt(hl);
                }
            }
            if (h.lowManaPopupCd > 0f) h.lowManaPopupCd = Mathf.Max(0f, h.lowManaPopupCd - dt);

            // Continuous Mana regeneration (active inside and outside combat) + fountain recovery + Mana passives
            if (h.resourceKind == HeroResourceKind.Mana && h.maxMana > 0f)
            {
                float fountainMana = map.IsInFountain(h.team, h.motor.Position)
                    ? (tuning.isStandardMode ? h.maxMana * tuning.fountainManaPctPerSec : tuning.fountainManaPerSec)
                    : 0f;
                float dewSipMana = (h.HasPassive(ItemPassiveFlags.DewSip) && h.lastHeroDamageAge >= tuning.manaDewOutOfCombat)
                    ? tuning.manaDewOutOfCombatRegen
                    : 0f;
                float tidecallerMana = h.HasPassive(ItemPassiveFlags.TidecallerFlow)
                    ? tuning.tidecallerMaxMissingManaRegen * (1f - Mathf.Clamp01(h.mana / Mathf.Max(1f, h.maxMana)))
                    : 0f;
                float totalManaRegen = h.manaRegen + dewSipMana + tidecallerMana + fountainMana;
                if (totalManaRegen > 0f)
                {
                    h.mana = Mathf.Min(h.maxMana, h.mana + totalManaRegen * dt);
                }
                float activeChannelDrain = (h.heroId == LaneHeroId.Miravel && h.phase == LanePhase.Channeling && h.activeSlot == LaneAbilitySlot.R)
                    ? EvaluateAbilityResourceCost(h, LaneAbilitySlot.R)
                    : 0f;
                h.netManaRegen = totalManaRegen - activeChannelDrain;
            }
            else
            {
                h.netManaRegen = 0f;
            }

            // Miravel Q Passive Orb Spawner — inverse Ability Haste cooldown scaling without artificial 4.0s floor
            if (h.heroId == LaneHeroId.Miravel && h.rankQ >= 1)
            {
                h.orbCooldown -= dt;
                if (h.orbCooldown <= 0f)
                {
                    SpawnLuisOrb(h);
                    h.orbCooldown = ApplyRankedCdr(h, tuning.luisOrbInterval, 0.6f, h.rankQ);
                }
            }

            if (h.bufferedOrder.HasValue)
            {
                h.bufferedOrderTimer -= dt;
                if (h.bufferedOrderTimer <= 0f) h.bufferedOrder = null;
            }

            switch (h.phase)
            {
                case LanePhase.Windup:
                    TickBasicWindup(h, dt);
                    break;
                case LanePhase.Casting:
                    TickAbilityCasting(h, dt);
                    break;
                case LanePhase.Channeling:
                    TickHeroChannel(h, dt);
                    break;
                case LanePhase.ComboSeq:
                    TickOgreComboSequence(h, dt);
                    break;
                case LanePhase.ExecuteDash:
                    TickSwordsmanDash(h, dt);
                    break;
                case LanePhase.Recalling:
                    TickRecall(h, dt);
                    break;
                case LanePhase.BarricadeRun:
                    TickBombPlanterBarricadeRun(h, dt);
                    break;
                case LanePhase.Recover:
                    h.phaseTimer -= dt;
                    if (h.phaseTimer <= 0f)
                    {
                        h.phase = LanePhase.Idle;
                        h.activeSlot = LaneAbilitySlot.None;
                        if (h.bufferedOrder.HasValue && (h.stunTimer <= 0f || IsCcImmune(h)))
                        {
                            LaneOrder ord = h.bufferedOrder.Value;
                            h.bufferedOrder = null;
                            ApplyOrderImmediate(h, ord);
                            return;
                        }
                    }
                    break;
            }

            if (h.stunTimer > 0f && !IsCcImmune(h)) return;

            if (h.phase == LanePhase.Idle)
            {
                if (h.bufferedOrder.HasValue)
                {
                    LaneOrder ord = h.bufferedOrder.Value;
                    h.bufferedOrder = null;
                    ApplyOrderImmediate(h, ord);
                    if (h.phase != LanePhase.Idle) return;
                }

                TickIdleMovementAndAcquire(h, dt);
            }
        }

        private void UpdateCowardsShield(HeroState h, float dt)
        {
            float oldBonus = h.cowardShieldBonus;
            Vector2 moveDelta = h.motor.Position - h.prevMotorPos;
            float actualSpeed = dt > 0.0001f ? moveDelta.magnitude / dt : 0f;
            float minRetreatSpeed = Mathf.Max(0.45f, h.moveSpeed * tuning.cowardShieldMinSpeedRatio);
            bool movingMeaningfully = actualSpeed >= minRetreatSpeed;

            bool hasEligibleAttacker = false;
            Vector2 awayFromAttacker = Vector2.zero;
            if (h.lastHeroDamageAge <= tuning.cowardShieldMemorySeconds && h.lastHeroAttackerId > 0)
            {
                HeroState attacker = FindHeroById(h.lastHeroAttackerId);
                if (attacker != null && attacker.phase != LanePhase.Dead)
                {
                    Vector2 delta = h.motor.Position - attacker.motor.Position;
                    if (delta.sqrMagnitude > 0.0025f)
                    {
                        hasEligibleAttacker = true;
                        awayFromAttacker = delta.normalized;
                    }
                }
            }

            if (hasEligibleAttacker)
            {
                float moveDot = movingMeaningfully ? Vector2.Dot(moveDelta.normalized, awayFromAttacker) : 0f;
                bool isRetreating = movingMeaningfully && moveDot >= tuning.cowardShieldRetreatDot;
                bool isPursuing = movingMeaningfully && moveDot <= tuning.cowardShieldPursuitDot;

                if (isRetreating)
                {
                    h.cowardRetreatStreak += dt;
                    if (h.cowardRetreatStreak >= tuning.cowardShieldCommitDelay)
                    {
                        h.cowardShieldFactor = Mathf.Min(1f, h.cowardShieldFactor + dt / Mathf.Max(0.05f, tuning.cowardShieldBuildupSeconds));
                    }
                    // Grace period is earned only after sustained retreating (blocks rapid left-right exploit)
                    if (h.cowardRetreatStreak >= tuning.cowardShieldMinGraceStreak && h.cowardShieldFactor >= 0.15f)
                    {
                        h.cowardGraceTimer = tuning.cowardShieldGraceSeconds;
                    }
                    h.cowardShieldState = h.cowardShieldFactor >= 0.99f
                        ? (byte)2
                        : (h.cowardShieldFactor > 0.001f ? (byte)1 : (byte)0);
                }
                else if (isPursuing)
                {
                    // Actively moving toward attacker breaks grace immediately and decays faster than standing still
                    h.cowardRetreatStreak = 0f;
                    h.cowardGraceTimer = 0f;
                    h.cowardShieldFactor = Mathf.Max(0f, h.cowardShieldFactor - dt / Mathf.Max(0.05f, tuning.cowardShieldPursuitDecaySeconds));
                    h.cowardShieldState = h.cowardShieldFactor > 0.001f ? (byte)4 : (byte)0;
                }
                else
                {
                    // Brief stops, stuns, obstacles, or perpendicular drift hold existing stacks during grace without adding more
                    h.cowardRetreatStreak = 0f;
                    if (h.cowardGraceTimer > 0f && h.cowardShieldFactor > 0.001f)
                    {
                        h.cowardGraceTimer = Mathf.Max(0f, h.cowardGraceTimer - dt);
                        h.cowardShieldState = 3;
                    }
                    else
                    {
                        h.cowardShieldFactor = Mathf.Max(0f, h.cowardShieldFactor - dt / Mathf.Max(0.05f, tuning.cowardShieldStopDecaySeconds));
                        h.cowardShieldState = h.cowardShieldFactor > 0.001f ? (byte)4 : (byte)0;
                    }
                }
            }
            else
            {
                h.cowardRetreatStreak = 0f;
                h.cowardGraceTimer = 0f;
                h.cowardShieldFactor = Mathf.Max(0f, h.cowardShieldFactor - dt / Mathf.Max(0.05f, tuning.cowardShieldStopDecaySeconds));
                h.cowardShieldState = h.cowardShieldFactor > 0.001f ? (byte)4 : (byte)0;
            }

            float nextBonus = tuning.cowardShieldResistFormula.Evaluate(1, h.agility) * h.cowardShieldFactor;
            if (Mathf.Abs(nextBonus - oldBonus) > 0.05f || (h.cowardShieldFactor <= 0.001f && oldBonus > 0f))
            {
                RecalcHeroStats(h, preserveHpRatio: true);
            }
        }

        private void TickIdleMovementAndAcquire(HeroState h, float dt)
        {
            if (h.isAttackMoving && h.attackTargetKind == LaneTargetKind.None)
            {
                float scan = Mathf.Max(GetBaseBasicRange(h.heroId) + 1.8f, 4.8f);
                if (TryAcquireTargetNear(h, h.motor.Position, scan, out LaneTargetKind kind, out int id))
                {
                    h.attackTargetKind = kind;
                    h.attackTargetId = id;
                }
            }

            if (h.attackTargetKind != LaneTargetKind.None)
            {
                if (!IsValidHostileTarget(h.team, h.attackTargetKind, h.attackTargetId, out Vector2 tPos, out float tRad))
                {
                    h.attackTargetKind = LaneTargetKind.None;
                    h.attackTargetId = 0;
                    if (h.isAttackMoving && Vector2.Distance(h.motor.Position, h.attackMoveDest) > 0.7f)
                    {
                        TryRouteHero(h, h.attackMoveDest);
                    }
                    return;
                }

                if (h.heroId == LaneHeroId.Ogre)
                {
                    if (Vector2.Distance(h.motor.Position, tPos) > 2.2f)
                    {
                        TryRouteHero(h, tPos);
                        AdvanceMotor(h, dt);
                    }
                    else
                    {
                        h.motor.Stop();
                        h.motor.TurnToward(tPos, ResetMoveTuning(turnRate: h.turnRate), dt);
                    }
                    return;
                }

                float baseRange = GetBaseBasicRange(h.heroId);
                float dist = Vector2.Distance(h.motor.Position, tPos);
                if (dist <= baseRange + tRad)
                {
                    h.motor.Stop();
                    h.motor.TurnToward(tPos, ResetMoveTuning(turnRate: h.turnRate), dt);
                    StartBasicWindup(h, tPos);
                    return;
                }

                if (!h.motor.IsMoving || Vector2.Distance(h.motor.Destination, tPos) > 0.65f)
                {
                    TryRouteHero(h, tPos);
                }
            }

            if (h.motor.IsMoving)
            {
                AdvanceMotor(h, dt);
            }
        }

        private void AdvanceMotor(HeroState h, float dt, float speedScale = 1f)
        {
            if (h.rootTimer > 0f && !IsCcImmune(h))
            {
                h.motor.Stop();
                return;
            }
            float rushMult = (h.fountainRushTimer > 0f && tuning.fountainDepartureDuration > 0.01f)
                ? (1f + tuning.fountainDepartureBonusRatio * (h.fountainRushTimer / tuning.fountainDepartureDuration))
                : 1f;
            float effSpeed = h.moveSpeed * rushMult * speedScale * (1f - Mathf.Clamp(h.slowAmount, 0f, 0.75f));
            MovementTuning mt = ResetMoveTuning(
                Mathf.Max(0.8f, effSpeed),
                tuning.motorAcceleration,
                tuning.motorDeceleration,
                h.turnRate,
                90f);
            h.motor.Tick(dt, mt);
            ResolveLaserDecoyBlocking(h);
            ResolveBarricadeCollisionForHero(h);
            if (h.heroId == LaneHeroId.BombPlanter && h.bombWActive)
            {
                EnforceBombWCorridor(h);
            }
            else if (!map.IsWalkable(h.motor.Position, BlueMainAlive(), RedMainAlive(), GetHeroExtraBlockedPredicate(h)))
            {
                System.Func<Vector2, bool> extra = GetHeroExtraBlockedPredicate(h);
                Vector2 slid = map.PushOut(h.prevMotorPos, h.motor.Position - h.prevMotorPos, BlueMainAlive(), RedMainAlive(), extra);
                Vector2 safePos = map.IsWalkable(slid, BlueMainAlive(), RedMainAlive(), extra)
                    ? slid
                    : map.NearestWalkable(h.motor.Position, BlueMainAlive(), RedMainAlive(), extra);
                h.motor.SetPositionPreserveSpeed(safePos);
            }
        }

        private float GetBaseBasicWindup(LaneHeroId heroId)
        {
            switch (heroId)
            {
                case LaneHeroId.Miravel: return tuning.luisBasicWindup;
                case LaneHeroId.LaserShooter: return tuning.laserBasicWindup;
                case LaneHeroId.AllPassive: return tuning.allPassiveBasicWindup;
                case LaneHeroId.BombPlanter: return tuning.bombPlanterBasicWindup;
                default: return tuning.swordsmanHit1Windup;
            }
        }

        private void StartBasicWindup(HeroState h, Vector2 targetPos)
        {
            if (h.heroId == LaneHeroId.Miravel && h.invisible) h.invisible = false;

            float asMult = Mathf.Max(0.4f, h.attackSpeed);
            bool firstStrike = h.HasPassive(ItemPassiveFlags.FirstStrike) &&
                               h.firstStrikeIdleTimer >= tuning.firstStrikeInactivitySeconds - 0.0001f;
            // Consume First Strike on wind-up start so cancelling repeatedly cannot exploit shortened wind-up
            h.firstStrikeIdleTimer = 0f;

            h.aimDir = DirectionTo(h.motor.Position, targetPos, h.aimDir);
            h.phase = LanePhase.Windup;
            h.activeSlot = LaneAbilitySlot.None;
            h.twinSecondPending = false;
            h.swordsmanLastStrikeHeavy = false;
            float rawWindup = GetBaseBasicWindup(h.heroId);
            if (firstStrike)
            {
                float red = Mathf.Clamp(tuning.firstStrikeReductionFormula.Evaluate(1, h.agility), 0f, 0.75f);
                float reducedRaw = Mathf.Max(tuning.firstStrikeMinRawWindup, rawWindup * (1f - red));
                h.phaseDuration = Mathf.Max(tuning.firstStrikeMinFinalWindup, reducedRaw / asMult);
            }
            else
            {
                h.phaseDuration = rawWindup / asMult;
            }
            h.phaseTimer = h.phaseDuration;
        }

        private void TickBasicWindup(HeroState h, float dt)
        {
            if (!IsValidHostileTarget(h.team, h.attackTargetKind, h.attackTargetId, out Vector2 tPos, out float tRad))
            {
                h.phase = LanePhase.Idle;
                h.twinSecondPending = false;
                h.attackTargetKind = LaneTargetKind.None;
                return;
            }

            float maxAllowed = GetBaseBasicRange(h.heroId) + tRad + tuning.basicMotionBuffer;
            if (Vector2.Distance(h.motor.Position, tPos) > maxAllowed)
            {
                h.phase = LanePhase.Idle;
                h.twinSecondPending = false;
                return;
            }

            h.aimDir = DirectionTo(h.motor.Position, tPos, h.aimDir);
            h.motor.TurnToward(tPos, ResetMoveTuning(turnRate: h.turnRate), dt);

            h.phaseTimer -= dt;
            if (h.phaseTimer > 0f) return;

            float asMult = Mathf.Max(0.4f, h.attackSpeed);

            if (h.heroId == LaneHeroId.Miravel)
            {
                h.basicSwingAlt = (h.basicSwingAlt + 1) & 1;
                float dmg = h.attackDamage;
                projectiles.Add(new ProjectileState
                {
                    id = AllocId(),
                    team = h.team,
                    kind = LaneProjKind.LuisBolt,
                    sourceHeroId = h.id,
                    pos = h.motor.Position + h.aimDir * 0.45f,
                    speed = tuning.luisBasicProjSpeed,
                    damage = dmg,
                    isMagic = false,
                    targetKind = h.attackTargetKind,
                    targetId = h.attackTargetId,
                    lastKnownTarget = tPos,
                });
                PushEvent(LaneEventKind.LuisBasicShot, h.team, h.motor.Position, h.aimDir, 0.8f, dmg, string.Empty);

                h.phase = LanePhase.Recover;
                h.phaseDuration = tuning.luisBasicRecover / asMult;
                h.phaseTimer = h.phaseDuration;
                return;
            }

            if (h.heroId == LaneHeroId.LaserShooter)
            {
                h.basicSwingAlt = (h.basicSwingAlt + 1) & 1;
                FireChainLaserAttack(h, h.attackTargetKind, h.attackTargetId, tPos, damageScale: 1f, isUltProc: false);
                h.phase = LanePhase.Recover;
                h.phaseDuration = tuning.laserBasicRecover / asMult;
                h.phaseTimer = h.phaseDuration;
                return;
            }

            if (h.heroId == LaneHeroId.AllPassive)
            {
                h.basicSwingAlt = (h.basicSwingAlt + 1) & 1;
                HeroState hitHero = h.attackTargetKind == LaneTargetKind.Hero ? FindHeroById(h.attackTargetId) : null;
                bool validPvpHit = hitHero != null && hitHero.team != h.team &&
                    hitHero.phase != LanePhase.Dead && hitHero.phase != LanePhase.ExecuteDash &&
                    hitHero.invulnerableTimer <= 0f;
                ApplyBasicStrikeToTarget(h, h.attackTargetKind, h.attackTargetId, h.attackDamage);
                if (validPvpHit)
                {
                    OnAllPassiveBasicHitEnemyHero(h);
                }
                PushEvent(LaneEventKind.AllPassiveBasicPunch, h.team, h.motor.Position, h.aimDir, 0.95f, h.attackDamage, string.Empty);
                h.phase = LanePhase.Recover;
                h.phaseDuration = tuning.allPassiveBasicRecover / asMult;
                h.phaseTimer = h.phaseDuration;
                return;
            }

            if (h.heroId == LaneHeroId.BombPlanter)
            {
                ResolveBombPlanterBasicAttack(h, tPos);
                return;
            }

            // Swordsman Twin-Blade: 1st light strike -> AGI-improved transition -> 2nd heavy strike -> Recovery (all scaled inversely by Attack Speed)
            if (!h.twinSecondPending)
            {
                h.basicSwingAlt = (h.basicSwingAlt + 2) & ~1;
                h.swordsmanLastStrikeHeavy = false;
                ExecuteSwordsmanStrike(h, isFirstStrike: true, h.attackTargetKind, h.attackTargetId, tPos);
                if (h.attackTargetKind == LaneTargetKind.None || !IsValidHostileTarget(h.team, h.attackTargetKind, h.attackTargetId, out _, out _))
                {
                    h.phase = LanePhase.Recover;
                    h.phaseDuration = tuning.swordsmanBasicRecover / asMult;
                    h.phaseTimer = h.phaseDuration;
                    return;
                }

                h.twinSecondPending = true;
                h.twinTargetKind = (int)h.attackTargetKind;
                h.twinTargetId = h.attackTargetId;
                float transitionDelay = tuning.swordsmanHit2DelayFormula.Evaluate(1, h.agility);
                h.phaseDuration = transitionDelay / asMult;
                h.phaseTimer = h.phaseDuration;
            }
            else
            {
                h.basicSwingAlt = (h.basicSwingAlt + 1) | 1;
                h.twinSecondPending = false;
                h.swordsmanLastStrikeHeavy = true;
                ExecuteSwordsmanStrike(h, isFirstStrike: false, (LaneTargetKind)h.twinTargetKind, h.twinTargetId, tPos);
                h.phase = LanePhase.Recover;
                h.phaseDuration = tuning.swordsmanBasicRecover / asMult;
                h.phaseTimer = h.phaseDuration;
            }
        }

        private void ExecuteSwordsmanStrike(HeroState h, bool isFirstStrike, LaneTargetKind kind, int targetId, Vector2 targetPos)
        {
            float adRatio = isFirstStrike ? tuning.swordsmanHit1AdRatio : tuning.swordsmanHit2AdRatio;
            float baseStrike = h.attackDamage * adRatio;

            if (kind == LaneTargetKind.Hero || kind == LaneTargetKind.Minion)
            {
                h.swordLastTargetKind = (int)kind;
                h.swordLastTargetId = targetId;
                h.swordMarkTimer = tuning.swordsmanRLookbackFormula.Evaluate(Mathf.Max(1, h.rankR), h.intelligence);
            }

            ApplyBasicStrikeToTarget(h, kind, targetId, baseStrike);
            PushEvent(LaneEventKind.SwordsmanSlash, h.team, targetPos, h.aimDir,
                isFirstStrike ? 0.85f : 1.45f, baseStrike, isFirstStrike ? "LIGHT" : "HEAVY");

            // Swapped W & E (v0.2.8): 1st light strike activates W (Stance Temper), 2nd heavy strike activates E (Vital Draw)
            if (isFirstStrike && h.rankW >= 1 && (kind == LaneTargetKind.Hero || kind == LaneTargetKind.Minion))
            {
                float selfDur = tuning.swordsmanWBuffDurationFormula.Evaluate(h.rankW, h.intelligence);
                float debuffDur = tuning.swordsmanWDebuffDurationFormula.Evaluate(h.rankW, h.intelligence);

                h.swordStacks = Mathf.Min(tuning.swordsmanWMaxStacks, h.swordStacks + 1);
                h.swordStackTimer = selfDur;
                RecalcHeroStats(h, preserveHpRatio: true);

                if (kind == LaneTargetKind.Hero)
                {
                    HeroState enemy = FindHeroById(targetId);
                    if (enemy != null && enemy.team != h.team && enemy.phase != LanePhase.Dead)
                    {
                        enemy.swordDebuffStacks = Mathf.Min(tuning.swordsmanWMaxStacks, enemy.swordDebuffStacks + 1);
                        enemy.swordDebuffTimer = debuffDur;
                        RecalcHeroStats(enemy, preserveHpRatio: true);
                    }
                }
                else
                {
                    for (int m = 0; m < minions.Count; m++)
                    {
                        if (minions[m].id == targetId && minions[m].hp > 0f)
                        {
                            minions[m].swordShredStacks = Mathf.Min(tuning.swordsmanWMaxStacks, minions[m].swordShredStacks + 1);
                            minions[m].swordShredTimer = debuffDur;
                            break;
                        }
                    }
                }
                h.telemetry.uniqueMechanicProcs++;
                PushEvent(LaneEventKind.SwordsmanEProc, h.team, targetPos, Vector2.up, 0.85f, h.swordStacks, $"W:{h.swordStacks}");
            }
            else if (!isFirstStrike && h.rankE >= 1 && (kind == LaneTargetKind.Hero || kind == LaneTargetKind.Minion))
            {
                float targetMaxHp = GetTargetMaxHp(kind, targetId);
                if (targetMaxHp > 0f)
                {
                    float pct = tuning.swordsmanEPercentHpFormula.Evaluate(h.rankE, h.strength);
                    float bonusDmg = targetMaxHp * pct;
                    if (kind == LaneTargetKind.Minion) bonusDmg = Mathf.Min(bonusDmg, 140f);
                    ApplyMagicOrPhysicalToTarget(h, kind, targetId, bonusDmg, isMagic: true);
                    float heal = bonusDmg * tuning.swordsmanEHealShare * h.healPower;
                    HealHero(h, heal);
                    h.telemetry.uniqueMechanicProcs++;
                    PushEvent(LaneEventKind.SwordsmanWHeal, h.team, h.motor.Position, Vector2.up, 1.1f, heal, $"+{Mathf.RoundToInt(heal)}");
                }
            }
        }

        private Vector2 ComputeCompactFountainSpawnPos(Vector2 baseSpawn, int teamSlotIdx, LaneTeam team)
        {
            Vector2 ftn = map.FountainPos(team);
            float maxR = Mathf.Max(0.45f, tuning.fountainRadius - 0.55f);
            Vector2 offset = Vector2.zero;
            if (teamSlotIdx > 0)
            {
                int col = teamSlotIdx / 3;
                int row = teamSlotIdx % 3;
                float xSign = team == LaneTeam.Blue ? -1f : 1f;
                float dx = col == 0 ? 0f : xSign * 0.95f;
                float dy = row == 0 ? 0f : (row == 1 ? 1.15f : -1.15f);
                offset = new Vector2(dx, dy);
            }
            Vector2 candidate = baseSpawn + offset;
            Vector2 fromFtn = candidate - ftn;
            if (fromFtn.magnitude > maxR)
            {
                candidate = ftn + fromFtn.normalized * maxR;
            }
            return map.NearestWalkable(candidate, BlueMainAlive(), RedMainAlive());
        }

        private bool IsInTrailblazerZone(HeroState h)
        {
            if (h == null) return false;
            Vector2 p = h.motor.Position;
            if (!tuning.isStandardMode) return true;
            if (map.IsInRiver(p)) return true;
            // Exclude own deep Fountain/Base and own deep Safe Jungle; active in River, Advanced Jungle, enemy jungle, and lane approaches
            if (h.team == LaneTeam.Blue)
            {
                if (p.x < -88f) return false;
                if (p.x < -56f && Mathf.Abs(p.y) < 50f) return false;
            }
            else
            {
                if (p.x > 88f) return false;
                if (p.x > 56f && Mathf.Abs(p.y) < 50f) return false;
            }
            return Mathf.Abs(p.x) <= 88f && (Mathf.Abs(p.x) <= 58f || Mathf.Abs(p.y) >= 46f || (h.team == LaneTeam.Blue ? p.x > 56f : p.x < -56f));
        }

        private float GetTargetMaxHp(LaneTargetKind kind, int targetId)
        {
            if (kind == LaneTargetKind.Hero)
            {
                for (int i = 0; i < heroes.Count; i++)
                {
                    if (heroes[i].id == targetId) return heroes[i].maxHp;
                }
            }
            else if (kind == LaneTargetKind.Minion)
            {
                for (int i = 0; i < minions.Count; i++)
                {
                    if (minions[i].id == targetId) return minions[i].maxHp;
                }
            }
            else if (kind == LaneTargetKind.Monster)
            {
                MonsterState mon = FindMonsterById(targetId);
                if (mon != null) return mon.maxHp;
            }
            return 0f;
        }

        private void ApplyBasicStrikeToTarget(HeroState attacker, LaneTargetKind kind, int targetId, float physicalDmg)
        {
            ApplyMagicOrPhysicalToTarget(attacker, kind, targetId, physicalDmg, isMagic: false, isBasicAttack: true);
        }

        private void ApplyMagicOrPhysicalToTarget(HeroState attacker, LaneTargetKind kind, int targetId, float dmg, bool isMagic, bool isBasicAttack = false)
        {
            if (kind == LaneTargetKind.Hero)
            {
                HeroState enemy = FindHeroById(targetId);
                if (enemy != null && enemy.team != attacker.team)
                {
                    DealDamageToHero(enemy, dmg, isMagic, false, attacker.id, attacker.team,
                        flags: isBasicAttack ? (DamageFlags.BasicOrMinion | DamageFlags.OnHit) : DamageFlags.None);
                    return;
                }
                for (int i = 0; i < illusions.Count; i++)
                {
                    if (illusions[i].id == targetId)
                    {
                        DealDamageToIllusion(illusions[i], dmg, isMagic, attacker.id, attacker.team);
                        return;
                    }
                }
            }
            else if (kind == LaneTargetKind.Minion)
            {
                for (int i = 0; i < minions.Count; i++)
                {
                    if (minions[i].id == targetId)
                    {
                        DealDamageToMinion(minions[i], dmg, isMagic, attacker.id, attacker.team, isOnHit: isBasicAttack);
                        return;
                    }
                }
            }
            else if (kind == LaneTargetKind.Tower && !isMagic)
            {
                TowerState tower = FindTowerById(targetId) ?? GetEnemyTower(attacker.team);
                if (tower != null && tower.id == targetId)
                {
                    DealDamageToTower(tower, dmg, attacker.id, attacker.team);
                }
            }
            else if (kind == LaneTargetKind.Monster)
            {
                MonsterState mon = FindMonsterById(targetId);
                if (mon != null && mon.hp > 0f)
                {
                    DealDamageToMonster(mon, dmg, isMagic, attacker.id, isAoe: false, isOnHit: isBasicAttack);
                }
            }
            else if (kind == LaneTargetKind.Ward)
            {
                WardState w = FindWardById(targetId);
                if (w != null && w.team != attacker.team && w.hp > 0)
                {
                    DamageWard(w, attacker);
                }
            }
        }

        private void TryCastAbility(HeroState h, LaneAbilitySlot slot, Vector2 cursorPoint)
        {
            if (h.heroId == LaneHeroId.AllPassive) return;
            if (h.heroId == LaneHeroId.BombPlanter && slot == LaneAbilitySlot.W && h.bombWActive)
            {
                TryCastBombPlanterW(h, cursorPoint);
                return;
            }
            if (h.heroId == LaneHeroId.BombPlanter && slot == LaneAbilitySlot.R && h.phase == LanePhase.BarricadeRun)
            {
                EndBombPlanterBarricadeRun(h, cancelled: true);
                return;
            }
            int rank = slot == LaneAbilitySlot.Q ? h.rankQ :
                       slot == LaneAbilitySlot.W ? h.rankW :
                       slot == LaneAbilitySlot.E ? h.rankE : h.rankR;
            if (rank <= 0) return;

            float cd = slot == LaneAbilitySlot.Q ? h.cdQ :
                       slot == LaneAbilitySlot.W ? h.cdW :
                       slot == LaneAbilitySlot.E ? h.cdE : h.cdR;
            if (cd > 0f) return;

            Vector2 dir = DirectionTo(h.motor.Position, cursorPoint, h.aimDir);

            if (h.heroId == LaneHeroId.Miravel)
            {
                if (slot == LaneAbilitySlot.Q) return;
                if (slot == LaneAbilitySlot.W)
                {
                    if (!TryConsumeHeroAbilityResource(h, LaneAbilitySlot.W)) return;
                    CastMiravelW(h, cursorPoint);
                    RecordAbilityCast(h, LaneAbilitySlot.W);
                    OnHeroCastAbilityForCurse(h, isFollowupStrike: false);
                    return;
                }
                if (slot == LaneAbilitySlot.E)
                {
                    if (!TryConsumeHeroAbilityResource(h, LaneAbilitySlot.E)) return;
                    CastMiravelE(h);
                    RecordAbilityCast(h, LaneAbilitySlot.E);
                    OnHeroCastAbilityForCurse(h, isFollowupStrike: false);
                    return;
                }
                if (slot == LaneAbilitySlot.R)
                {
                    if (!TryConsumeHeroAbilityResource(h, LaneAbilitySlot.R)) return;
                    CastMiravelR(h, cursorPoint);
                    RecordAbilityCast(h, LaneAbilitySlot.R);
                    OnHeroCastAbilityForCurse(h, isFollowupStrike: false);
                    return;
                }
            }

            if (h.heroId == LaneHeroId.Swordsman)
            {
                if (slot == LaneAbilitySlot.W || slot == LaneAbilitySlot.E) return;
                if (slot == LaneAbilitySlot.Q)
                {
                    h.motor.Stop();
                    h.aimDir = dir;
                    h.motor = new MovementMotor(h.motor.Position, AngleDegrees(dir));
                    h.phase = LanePhase.Casting;
                    h.activeSlot = LaneAbilitySlot.Q;
                    h.phaseDuration = tuning.swordsmanQWindupFormula.Evaluate(h.rankQ, h.agility);
                    h.phaseTimer = h.phaseDuration;
                    h.cdQ = ApplyRankedCdr(h, tuning.swordsmanQCooldown, 0.5f, h.rankQ);
                    h.maxCdQ = h.cdQ;
                    RecordAbilityCast(h, LaneAbilitySlot.Q);
                    OnHeroCastAbilityForCurse(h, false);
                    return;
                }
                if (slot == LaneAbilitySlot.R)
                {
                    TryCastSwordsmanR(h);
                    return;
                }
            }

            if (h.heroId == LaneHeroId.LaserShooter)
            {
                if (slot == LaneAbilitySlot.Q)
                {
                    if (!TryConsumeHeroAbilityResource(h, LaneAbilitySlot.Q)) return;
                    CastLaserQ(h, cursorPoint);
                    return;
                }
                if (slot == LaneAbilitySlot.W)
                {
                    CastLaserW(h);
                    return;
                }
                if (slot == LaneAbilitySlot.E)
                {
                    if (!TryConsumeHeroAbilityResource(h, LaneAbilitySlot.E)) return;
                    CastLaserE(h, cursorPoint);
                    return;
                }
                if (slot == LaneAbilitySlot.R)
                {
                    if (!TryConsumeHeroAbilityResource(h, LaneAbilitySlot.R)) return;
                    CastLaserR(h, cursorPoint);
                    return;
                }
            }

            if (h.heroId == LaneHeroId.BombPlanter)
            {
                if (slot == LaneAbilitySlot.Q) TryCastBombPlanterQ(h, cursorPoint);
                else if (slot == LaneAbilitySlot.W) TryCastBombPlanterW(h, cursorPoint);
                else if (slot == LaneAbilitySlot.E) TryCastBombPlanterE(h);
                else if (slot == LaneAbilitySlot.R) TryCastBombPlanterR(h, cursorPoint);
                return;
            }

            if (h.heroId == LaneHeroId.Ogre)
            {
                h.motor.Stop();
                h.attackTargetKind = LaneTargetKind.None;
                h.isAttackMoving = false;
                h.aimDir = dir;
                h.motor = new MovementMotor(h.motor.Position, AngleDegrees(dir));

                float windupMult = Mathf.Max(0.4f, h.ogreWindupSpeed);

                if (slot == LaneAbilitySlot.R)
                {
                    h.phase = LanePhase.Channeling;
                    h.activeSlot = LaneAbilitySlot.R;
                    h.phaseDuration = tuning.ogreRChannelDuration;
                    h.phaseTimer = h.phaseDuration;
                    h.damageReduction = tuning.ogreRDamageReduction;
                    h.scale = tuning.ogreRScaleFormula.Evaluate(Mathf.Max(1, h.rankR), h.strength);
                    h.rQueue.Clear();
                    h.rStrikeIndex = 0;
                    h.rStrikeInFollowthrough = false;
                    h.cdR = ApplyRankedCdr(h, tuning.ogreRCooldown, 4f, h.rankR);
                    h.maxCdR = h.cdR;
                    RecordAbilityCast(h, LaneAbilitySlot.R);
                    OnHeroCastAbilityForCurse(h, false);
                    return;
                }

                h.phase = LanePhase.Casting;
                h.activeSlot = slot;
                if (slot == LaneAbilitySlot.Q)
                {
                    h.phaseDuration = tuning.ogreQWindup / windupMult;
                    h.cdQ = ApplyRankedCdr(h, tuning.ogreQCooldown, 0.6f, h.rankQ);
                    h.maxCdQ = h.cdQ;
                }
                else if (slot == LaneAbilitySlot.W)
                {
                    h.phaseDuration = tuning.ogreWWindup / windupMult;
                    h.cdW = ApplyRankedCdr(h, tuning.ogreWCooldown, 0.6f, h.rankW);
                    h.maxCdW = h.cdW;
                }
                else
                {
                    h.phaseDuration = tuning.ogreEWindup / windupMult;
                    h.cdE = ApplyRankedCdr(h, tuning.ogreECooldown, 0.8f, h.rankE);
                    h.maxCdE = h.cdE;
                }
                h.phaseTimer = h.phaseDuration;
                RecordAbilityCast(h, slot);
                OnHeroCastAbilityForCurse(h, false);
            }
        }

        private void OnHeroCastAbilityForCurse(HeroState caster, bool isFollowupStrike)
        {
            if (caster.curseTimer <= 0f) return;
            if (isFollowupStrike && !tuning.ogreRStacksCursePerStrike) return;

            caster.curseStacks = Mathf.Min(5, caster.curseStacks + 1);
            caster.curseTimer += tuning.luisECurseBonusDuration;
        }

        private void ApplyMiravelCurse(HeroState victim, HeroState miravel)
        {
            float rankScale = tuning.isStandardMode ? 0.44f : 1f;
            victim.curseSourceHeroId = miravel.id;
            victim.curseStacks = Mathf.Max(1, victim.curseStacks);
            victim.curseTimer = Mathf.Max(victim.curseTimer, tuning.luisECurseBaseDuration + 0.4f * rankScale * Mathf.Max(0, miravel.rankE - 1));
            PushEvent(LaneEventKind.LuisCurseProc, miravel.team, victim.motor.Position, Vector2.up, 1.0f, victim.curseStacks, "CURSED");
        }

        private void CastMiravelW(HeroState h, Vector2 cursorPoint)
        {
            float rankScale = tuning.isStandardMode ? 0.44f : 1f;
            h.invisible = true;
            h.invisTimer = tuning.luisWDuration + 0.4f * rankScale * Mathf.Max(0, h.rankW - 1);
            h.cdW = ApplyRankedCdr(h, tuning.luisWCooldown, 1.1f, h.rankW);
            h.maxCdW = h.cdW;

            Vector2 spawnPos = map.NearestWalkable(h.motor.Position, BlueMainAlive(), RedMainAlive());
            Vector2 dest = map.NearestWalkable(map.ClampInsideLane(cursorPoint), BlueMainAlive(), RedMainAlive());
            var illMotor = new MovementMotor(spawnPos, AngleDegrees(DirectionTo(spawnPos, dest, h.aimDir)));
            if (Vector2.Distance(spawnPos, dest) > 0.15f)
            {
                map.SetMotorDestination(illMotor, dest, BlueMainAlive(), RedMainAlive());
            }

            illusions.Add(new IllusionState
            {
                id = AllocId(),
                ownerHeroId = h.id,
                team = h.team,
                motor = illMotor,
                hp = Mathf.Max(80f, h.hp),
                maxHp = h.maxHp,
                timeLeft = tuning.luisWIllusionDuration,
                dest = dest,
                moveSpeed = h.moveSpeed,
                armor = h.armor,
                magicResist = h.magicResist,
            });
            PushEvent(LaneEventKind.LuisIllusionCast, h.team, spawnPos, DirectionTo(spawnPos, dest, h.aimDir), 1.1f, 0f, string.Empty);
        }

        private void CastMiravelE(HeroState h)
        {
            float rankScale = tuning.isStandardMode ? 0.44f : 1f;
            // Designer rule: Retribution Ward preserves active W invisibility so stealth ambushes work
            h.wardTimer = tuning.luisEWardDuration + 0.6f * rankScale * Mathf.Max(0, h.rankE - 1);
            h.cdE = ApplyRankedCdr(h, tuning.luisECooldown, 0.8f, h.rankE);
            h.maxCdE = h.cdE;
        }

        private void CastMiravelR(HeroState h, Vector2 cursorPoint)
        {
            if (h.invisible) h.invisible = false;
            h.motor.Stop();
            h.attackTargetKind = LaneTargetKind.None;
            h.isAttackMoving = false;

            Vector2 offset = cursorPoint - h.motor.Position;
            if (offset.magnitude > tuning.luisRRange)
            {
                offset = offset.normalized * tuning.luisRRange;
            }
            Vector2 center = map.ClampInsideLane(h.motor.Position + offset);
            h.castTarget = center;
            h.aimDir = DirectionTo(h.motor.Position, center, h.aimDir);
            h.phase = LanePhase.Channeling;
            h.activeSlot = LaneAbilitySlot.R;
            h.phaseDuration = tuning.luisRChannelDuration;
            h.phaseTimer = h.phaseDuration;
            h.cdR = ApplyRankedCdr(h, tuning.luisRCooldown, 3f, h.rankR);
            h.maxCdR = h.cdR;

            zones.Add(new ZoneState
            {
                ownerHeroId = h.id,
                team = h.team,
                pos = center,
                radius = tuning.luisRRadiusFormula.Evaluate(h.rankR, h.intelligence),
                duration = tuning.luisRChannelDuration,
                rankR = h.rankR,
            });
        }

        private void InterruptChannel(HeroState h)
        {
            if (h.heroId == LaneHeroId.Miravel && h.activeSlot == LaneAbilitySlot.R)
            {
                for (int i = zones.Count - 1; i >= 0; i--)
                {
                    if (zones[i].ownerHeroId == h.id) zones.RemoveAt(i);
                }
            }
            h.rStrikeInFollowthrough = false;
            h.phase = LanePhase.Idle;
            h.activeSlot = LaneAbilitySlot.None;
        }

        private void CancelChannelIfInterrupted(HeroState h, bool byMoveOrOrder)
        {
            if (!byMoveOrOrder || h.phase != LanePhase.Channeling) return;
            if ((h.heroId == LaneHeroId.Miravel && h.activeSlot == LaneAbilitySlot.R) ||
                (h.heroId == LaneHeroId.BombPlanter && h.activeSlot == LaneAbilitySlot.E))
            {
                InterruptChannel(h);
            }
        }

        private void TickHeroChannel(HeroState h, float dt)
        {
            if (h.heroId == LaneHeroId.BombPlanter && h.activeSlot == LaneAbilitySlot.E)
            {
                TickBombPlanterEChannel(h, dt);
                return;
            }
            if (h.heroId == LaneHeroId.LaserShooter && h.activeSlot == LaneAbilitySlot.R)
            {
                h.laserQCurRange = tuning.laserRRange;
                if (h.motor.IsMoving)
                {
                    float rRatio = tuning.laserRMoveRatioFormula.Evaluate(Mathf.Max(1, h.rankR), h.agility);
                    AdvanceMotor(h, dt, rRatio);
                }
                float interval = tuning.laserRProcInterval / Mathf.Max(0.4f, h.attackSpeed);
                h.laserRProcAccum += dt;
                int procGuard = 0;
                while (h.laserRProcAccum >= interval && procGuard < 16)
                {
                    h.laserRProcAccum -= interval;
                    FireLaserRBeamProc(h);
                    procGuard++;
                }

                h.phaseTimer -= dt;
                if (h.phaseTimer <= 0f)
                {
                    h.laserQCurRange = 0f;
                    h.phase = LanePhase.Recover;
                    h.phaseDuration = 0.16f;
                    h.phaseTimer = h.phaseDuration;
                }
                return;
            }

            if (h.heroId == LaneHeroId.Miravel && h.activeSlot == LaneAbilitySlot.R)
            {
                float drainPerSec = EvaluateAbilityResourceCost(h, LaneAbilitySlot.R);
                float drainTick = drainPerSec * dt;
                if (h.mana < drainTick || h.mana <= 0.0001f)
                {
                    h.mana = 0f;
                    h.netManaRegen = h.manaRegen;
                    InterruptChannel(h);
                    return;
                }
                float actualDrain = Mathf.Min(h.mana, drainTick);
                h.mana = Mathf.Max(0f, h.mana - drainTick);
                h.telemetry.manaSpent += actualDrain;
            }

            h.phaseTimer -= dt;
            if (h.phaseTimer > 0f) return;

            if (h.heroId == LaneHeroId.Miravel)
            {
                InterruptChannel(h);
                return;
            }

            if (h.heroId == LaneHeroId.Ogre)
            {
                if (h.rQueue.Count == 0)
                {
                    h.scale = 1f;
                    h.damageReduction = 0f;
                    h.phase = LanePhase.Idle;
                    h.activeSlot = LaneAbilitySlot.None;
                    return;
                }
                BeginNextOgreComboStrike(h);
            }
        }

        private void BeginNextOgreComboStrike(HeroState h)
        {
            h.rStrikeInFollowthrough = false;
            if (h.rStrikeIndex >= h.rQueue.Count)
            {
                h.scale = 1f;
                h.damageReduction = 0f;
                h.rQueue.Clear();
                h.phase = LanePhase.Recover;
                h.phaseDuration = tuning.ogreRPostComboRecover / Mathf.Max(0.4f, h.ogreRecoverSpeed);
                h.phaseTimer = h.phaseDuration;
                return;
            }

            (LaneAbilitySlot slot, Vector2 dir) = h.rQueue[h.rStrikeIndex];
            h.aimDir = dir;
            h.activeSlot = slot;
            h.phase = LanePhase.ComboSeq;
            Vector2 moved = map.PushOut(h.motor.Position, dir * tuning.ogreRLungeDistance, BlueMainAlive(), RedMainAlive());
            h.motor = new MovementMotor(moved, AngleDegrees(dir));

            bool isFinal = h.rStrikeIndex == h.rQueue.Count - 1;
            float baseW = isFinal ? tuning.ogreRFinalWindup : tuning.ogreRFastWindup;
            h.phaseDuration = baseW / Mathf.Max(0.4f, h.ogreWindupSpeed);
            h.phaseTimer = h.phaseDuration;
        }

        private void TickOgreComboSequence(HeroState h, float dt)
        {
            h.phaseTimer -= dt;
            if (h.phaseTimer > 0f) return;

            if (h.rStrikeInFollowthrough)
            {
                h.rStrikeInFollowthrough = false;
                BeginNextOgreComboStrike(h);
                return;
            }

            bool isFinal = h.rStrikeIndex == h.rQueue.Count - 1;
            h.telemetry.uniqueMechanicProcs++;
            float dmgMult = isFinal ? tuning.ogreRFinalCritMultiplier : 0.82f;
            if (h.rQueue[h.rStrikeIndex].slot == LaneAbilitySlot.Q)
            {
                ExecuteOgreQ(h, dmgMult, isFinal);
            }
            else
            {
                ExecuteOgreW(h, dmgMult, isFinal);
            }

            h.rStrikeIndex++;
            if (h.rStrikeIndex < h.rQueue.Count)
            {
                h.rStrikeInFollowthrough = true;
                h.phaseDuration = Mathf.Max(0.005f, tuning.ogreRStrikeFollowthrough / Mathf.Max(0.4f, h.ogreRecoverSpeed));
                h.phaseTimer = h.phaseDuration;
                return;
            }

            BeginNextOgreComboStrike(h);
        }

        private void TickAbilityCasting(HeroState h, float dt)
        {
            if (h.heroId == LaneHeroId.LaserShooter && h.activeSlot == LaneAbilitySlot.Q)
            {
                TickLaserQBeam(h, dt);
                return;
            }
            if (h.heroId == LaneHeroId.BombPlanter && h.activeSlot == LaneAbilitySlot.W && h.bombWJumping)
            {
                TickBombWJumpCasting(h, dt);
                return;
            }

            h.phaseTimer -= dt;

            if (h.heroId == LaneHeroId.LaserShooter && h.activeSlot == LaneAbilitySlot.E && h.laserEStepPending)
            {
                float progress = 1f - Mathf.Clamp01(h.phaseTimer / Mathf.Max(0.01f, h.phaseDuration));
                Vector2 nextStep = Vector2.Lerp(h.laserEStepStartPos, h.laserEStepEndPos, progress);
                h.motor = new MovementMotor(nextStep, AngleDegrees(h.aimDir));
                if (h.phaseTimer <= 0f)
                {
                    CompleteLaserEStep(h);
                }
                return;
            }

            if (h.phaseTimer > 0f) return;

            if (h.heroId == LaneHeroId.LaserShooter && h.activeSlot == LaneAbilitySlot.R)
            {
                h.phase = LanePhase.Channeling;
                h.activeSlot = LaneAbilitySlot.R;
                h.phaseDuration = tuning.laserRDurationFormula.Evaluate(Mathf.Max(1, h.rankR), h.intelligence);
                h.phaseTimer = h.phaseDuration;
                h.laserRProcAccum = 0f;
                h.laserQCurRange = tuning.laserRRange;
                FireLaserRBeamProc(h);
                return;
            }

            float recoverMult = Mathf.Max(0.4f, h.ogreRecoverSpeed);

            if (h.heroId == LaneHeroId.Ogre)
            {
                if (h.activeSlot == LaneAbilitySlot.Q)
                {
                    ExecuteOgreQ(h, 1f, false);
                    h.phase = LanePhase.Recover;
                    h.phaseDuration = tuning.ogreQRecover / recoverMult;
                }
                else if (h.activeSlot == LaneAbilitySlot.W)
                {
                    ExecuteOgreW(h, 1f, false);
                    h.phase = LanePhase.Recover;
                    h.phaseDuration = tuning.ogreWRecover / recoverMult;
                }
                else
                {
                    ExecuteOgreE(h);
                    h.phase = LanePhase.Recover;
                    h.phaseDuration = tuning.ogreERecover / recoverMult;
                }
                h.phaseTimer = h.phaseDuration;
                return;
            }

            if (h.heroId == LaneHeroId.Swordsman && h.activeSlot == LaneAbilitySlot.Q)
            {
                ExecuteSwordsmanQ(h);
                h.phase = LanePhase.Recover;
                h.phaseDuration = tuning.swordsmanQRecover; // Fixed: AGI only accelerates Q wind-up
                h.phaseTimer = h.phaseDuration;
            }
        }

        private static int ClassifyOgreQZone(
            Vector2 point,
            Vector2 origin,
            Vector2 fwd,
            float centralRange,
            float centralHalfW,
            float outerRange,
            float totalHalfW)
        {
            Vector2 delta = point - origin;
            float along = Vector2.Dot(delta, fwd);
            if (along < -0.25f) return 0;
            float perp = Mathf.Abs(delta.x * fwd.y - delta.y * fwd.x);
            if (along <= centralRange && perp <= centralHalfW) return 1;
            if (along <= outerRange && perp <= totalHalfW) return 2;
            return 0;
        }

        private void ExecuteOgreQ(HeroState h, float damageMult, bool isCritBanner)
        {
            int rankQ = Mathf.Max(1, h.rankQ);
            float scale = h.scale;
            float centralDmg = tuning.ogreQDamageFormula.Evaluate(rankQ, h.attackDamage) * damageMult;
            float outerDmg = centralDmg * tuning.ogreQOuterDamageRatio;
            float stun = tuning.ogreQStunFormula.Evaluate(rankQ, h.strength);

            float centralRange = tuning.ogreQRange * scale;
            float centralHalfW = tuning.ogreQWidth * scale;
            float outerExtraW = tuning.ogreQOuterWidthFormula.Evaluate(rankQ, h.strength);
            float totalHalfW = centralHalfW + outerExtraW;
            float outerRange = centralRange + outerExtraW * 0.45f;

            Vector2 fwd = h.aimDir.normalized;
            Vector2 origin = h.motor.Position;

            for (int hi = 0; hi < heroes.Count; hi++)
            {
                HeroState enemy = heroes[hi];
                if (enemy.team == h.team || enemy.phase == LanePhase.Dead) continue;
                int zone = ClassifyOgreQZone(enemy.motor.Position, origin, fwd, centralRange, centralHalfW, outerRange, totalHalfW);
                if (zone == 1)
                {
                    DealDamageToHero(enemy, centralDmg, false, false, h.id, h.team);
                    ApplyStunToHero(enemy, stun, h.id);
                }
                else if (zone == 2)
                {
                    DealDamageToHero(enemy, outerDmg, false, false, h.id, h.team);
                }
            }
            for (int i = 0; i < illusions.Count; i++)
            {
                if (illusions[i].team == h.team) continue;
                int zone = ClassifyOgreQZone(illusions[i].motor.Position, origin, fwd, centralRange, centralHalfW, outerRange, totalHalfW);
                if (zone == 1)
                {
                    DealDamageToIllusion(illusions[i], centralDmg, false, h.id, h.team);
                }
                else if (zone == 2)
                {
                    DealDamageToIllusion(illusions[i], outerDmg, false, h.id, h.team);
                }
            }
            for (int i = 0; i < minions.Count; i++)
            {
                if (minions[i].team == h.team) continue;
                int zone = ClassifyOgreQZone(minions[i].motor.Position, origin, fwd, centralRange, centralHalfW, outerRange, totalHalfW);
                if (zone == 1)
                {
                    DealDamageToMinion(minions[i], centralDmg, false, h.id, h.team);
                    minions[i].stunTimer = Mathf.Max(minions[i].stunTimer, stun);
                }
                else if (zone == 2)
                {
                    DealDamageToMinion(minions[i], outerDmg, false, h.id, h.team);
                }
            }
            for (int i = 0; i < monsters.Count; i++)
            {
                int zone = ClassifyOgreQZone(monsters[i].motor.Position, origin, fwd, centralRange, centralHalfW, outerRange, totalHalfW);
                if (zone == 1) DealDamageToMonster(monsters[i], centralDmg, false, h.id, isAoe: true);
                else if (zone == 2) DealDamageToMonster(monsters[i], outerDmg, false, h.id, isAoe: true);
            }

            PushEvent(isCritBanner ? LaneEventKind.OgreStrike : LaneEventKind.OgreSlam, h.team, origin, fwd, centralRange, centralDmg,
                isCritBanner ? $"CRIT {Mathf.RoundToInt(centralDmg)}!" : "CENTRAL");
            PushEvent(LaneEventKind.OgreQShockwave, h.team, origin, fwd, totalHalfW, outerRange, "SHOCKWAVE");
        }

        private void ExecuteOgreW(HeroState h, float damageMult, bool isCritBanner)
        {
            int rankW = Mathf.Max(1, h.rankW);
            float wRange = tuning.ogreWRange * h.scale;
            float dmg = tuning.ogreWDamageFormula.Evaluate(rankW, h.attackDamage) * damageMult;
            float knockback = tuning.ogreWKnockbackFormula.Evaluate(rankW, h.strength);
            Vector2 fwd = h.aimDir.normalized;
            Vector2 origin = h.motor.Position;

            for (int hi = 0; hi < heroes.Count; hi++)
            {
                HeroState enemy = heroes[hi];
                if (enemy.team != h.team && enemy.phase != LanePhase.Dead && IsInCone(enemy.motor.Position, origin, fwd, wRange + 0.40f, tuning.ogreWArcCos))
                {
                    DealDamageToHero(enemy, dmg, false, false, h.id, h.team);
                    Vector2 pushDir = DirectionTo(origin, enemy.motor.Position, fwd);
                    ApplyDisplacementToHero(enemy, pushDir, knockback, h.id);
                }
            }
            for (int i = 0; i < illusions.Count; i++)
            {
                if (illusions[i].team != h.team && IsInCone(illusions[i].motor.Position, origin, fwd, wRange + 0.40f, tuning.ogreWArcCos))
                {
                    DealDamageToIllusion(illusions[i], dmg, false, h.id, h.team);
                }
            }
            for (int i = 0; i < minions.Count; i++)
            {
                if (minions[i].team != h.team && IsInCone(minions[i].motor.Position, origin, fwd, wRange + 0.30f, tuning.ogreWArcCos))
                {
                    DealDamageToMinion(minions[i], dmg, false, h.id, h.team);
                    Vector2 pushDir = DirectionTo(origin, minions[i].motor.Position, fwd);
                    Vector2 moved = map.PushOut(minions[i].motor.Position, pushDir * (knockback * 0.8f), BlueMainAlive(), RedMainAlive());
                    minions[i].motor = new MovementMotor(moved, minions[i].motor.HeadingDegrees);
                }
            }
            for (int i = 0; i < monsters.Count; i++)
            {
                if (IsInCone(monsters[i].motor.Position, origin, fwd, wRange + 0.35f, tuning.ogreWArcCos))
                {
                    DealDamageToMonster(monsters[i], dmg, false, h.id, isAoe: true);
                }
            }

            PushEvent(isCritBanner ? LaneEventKind.OgreStrike : LaneEventKind.OgreSweep, h.team, origin, fwd, wRange, dmg,
                isCritBanner ? $"CRIT {Mathf.RoundToInt(dmg)}!" : string.Empty);
        }

        private void ExecuteOgreE(HeroState h)
        {
            int rankE = Mathf.Max(1, h.rankE);
            float eRadius = tuning.ogreERadiusFormula.Evaluate(rankE, h.strength) * h.scale;
            float dmg = tuning.ogreEDamageFormula.Evaluate(rankE, h.attackDamage);
            float stun = tuning.ogreEStunFormula.Evaluate(rankE, h.strength);
            Vector2 origin = h.motor.Position;

            for (int hi = 0; hi < heroes.Count; hi++)
            {
                HeroState enemy = heroes[hi];
                if (enemy.team != h.team && enemy.phase != LanePhase.Dead && Vector2.Distance(enemy.motor.Position, origin) <= eRadius + 0.38f)
                {
                    DealDamageToHero(enemy, dmg, false, false, h.id, h.team);
                    ApplyStunToHero(enemy, stun, h.id);
                }
            }
            for (int i = 0; i < illusions.Count; i++)
            {
                if (illusions[i].team != h.team && Vector2.Distance(illusions[i].motor.Position, origin) <= eRadius + 0.38f)
                {
                    DealDamageToIllusion(illusions[i], dmg, false, h.id, h.team);
                }
            }
            for (int i = 0; i < minions.Count; i++)
            {
                if (minions[i].team != h.team && Vector2.Distance(minions[i].motor.Position, origin) <= eRadius + 0.30f)
                {
                    DealDamageToMinion(minions[i], dmg, false, h.id, h.team);
                    minions[i].stunTimer = Mathf.Max(minions[i].stunTimer, stun);
                }
            }
            for (int i = 0; i < monsters.Count; i++)
            {
                if (Vector2.Distance(monsters[i].motor.Position, origin) <= eRadius + monsters[i].radius)
                {
                    DealDamageToMonster(monsters[i], dmg, false, h.id, isAoe: true);
                }
            }

            PushEvent(LaneEventKind.OgreStomp, h.team, origin, h.aimDir, eRadius, dmg, string.Empty);
        }

        private void ExecuteSwordsmanQ(HeroState h)
        {
            float dmg = tuning.swordsmanQDamageFormula.Evaluate(h.rankQ, h.attackDamage);
            float qRankScale = tuning.isStandardMode ? 0.44f : 1f;
            float slow = tuning.swordsmanQSlow + 0.05f * qRankScale * Mathf.Max(0, h.rankQ - 1);
            Vector2 fwd = h.aimDir.normalized;
            Vector2 origin = h.motor.Position;

            LaneTargetKind markedKind = LaneTargetKind.None;
            int markedId = 0;

            for (int hi = 0; hi < heroes.Count; hi++)
            {
                HeroState enemy = heroes[hi];
                if (enemy.team != h.team && enemy.phase != LanePhase.Dead && IsInCone(enemy.motor.Position, origin, fwd, tuning.swordsmanQRange + 0.45f, tuning.swordsmanQArcCos))
                {
                    DealDamageToHero(enemy, dmg, false, false, h.id, h.team);
                    ApplySlowToHero(enemy, slow, tuning.swordsmanQSlowDuration, h.id);
                    if (enemy.phase != LanePhase.Dead && !enemy.invisible)
                    {
                        markedKind = LaneTargetKind.Hero;
                        markedId = enemy.id;
                    }
                }
            }
            for (int i = 0; i < illusions.Count; i++)
            {
                if (illusions[i].team != h.team && IsInCone(illusions[i].motor.Position, origin, fwd, tuning.swordsmanQRange + 0.45f, tuning.swordsmanQArcCos))
                {
                    DealDamageToIllusion(illusions[i], dmg, false, h.id, h.team);
                    if (markedKind == LaneTargetKind.None && illusions[i].hp > 0f)
                    {
                        markedKind = LaneTargetKind.Hero;
                        markedId = illusions[i].id;
                    }
                }
            }

            float closestMinionDistSq = float.MaxValue;
            int closestMinionId = 0;
            for (int i = 0; i < minions.Count; i++)
            {
                if (minions[i].team != h.team && IsInCone(minions[i].motor.Position, origin, fwd, tuning.swordsmanQRange + 0.35f, tuning.swordsmanQArcCos))
                {
                    DealDamageToMinion(minions[i], dmg, false, h.id, h.team);
                    if (minions[i].hp > 0f)
                    {
                        minions[i].slowAmount = Mathf.Max(minions[i].slowAmount, slow);
                        minions[i].slowTimer = Mathf.Max(minions[i].slowTimer, tuning.swordsmanQSlowDuration);
                        float dSq = (minions[i].motor.Position - origin).sqrMagnitude;
                        if (dSq < closestMinionDistSq)
                        {
                            closestMinionDistSq = dSq;
                            closestMinionId = minions[i].id;
                        }
                    }
                }
            }
            for (int i = 0; i < monsters.Count; i++)
            {
                if (IsInCone(monsters[i].motor.Position, origin, fwd, tuning.swordsmanQRange + monsters[i].radius, tuning.swordsmanQArcCos))
                {
                    DealDamageToMonster(monsters[i], dmg, false, h.id, isAoe: true);
                }
            }

            if (markedKind == LaneTargetKind.None && closestMinionId > 0)
            {
                markedKind = LaneTargetKind.Minion;
                markedId = closestMinionId;
            }
            if (markedKind != LaneTargetKind.None)
            {
                h.swordLastTargetKind = (int)markedKind;
                h.swordLastTargetId = markedId;
                h.swordMarkTimer = tuning.swordsmanRLookbackFormula.Evaluate(Mathf.Max(1, h.rankR), h.intelligence);
            }

            PushEvent(LaneEventKind.SwordsmanQSlash, h.team, origin, fwd, tuning.swordsmanQRange, dmg, string.Empty);
        }

        private void TryCastSwordsmanR(HeroState h)
        {
            if (h.swordMarkTimer <= 0f || h.swordLastTargetId == 0) return;

            LaneTargetKind kind = (LaneTargetKind)h.swordLastTargetKind;
            if (!IsValidHostileTarget(h.team, kind, h.swordLastTargetId, out Vector2 tPos, out _)) return;
            if (Vector2.Distance(h.motor.Position, tPos) > tuning.swordsmanRRange) return;

            h.motor.Stop();
            Vector2 dir = DirectionTo(h.motor.Position, tPos, h.aimDir);
            h.aimDir = dir;
            Vector2 pastTarget = map.NearestWalkable(tPos + dir * 1.15f, BlueMainAlive(), RedMainAlive());

            h.phase = LanePhase.ExecuteDash;
            h.activeSlot = LaneAbilitySlot.R;
            h.dashTargetKind = (int)kind;
            h.dashTargetId = h.swordLastTargetId;
            h.dashEndPos = pastTarget;
            h.dashHitApplied = false;
            h.cdR = ApplyRankedCdr(h, tuning.swordsmanRCooldown, 4f, h.rankR);
            h.maxCdR = h.cdR;
            RecordAbilityCast(h, LaneAbilitySlot.R);
            OnHeroCastAbilityForCurse(h, false);
        }

        private void TickSwordsmanDash(HeroState h, float dt)
        {
            Vector2 toEnd = h.dashEndPos - h.motor.Position;
            float dist = toEnd.magnitude;
            float dashSpeed = tuning.swordsmanRDashSpeedFormula.Evaluate(Mathf.Max(1, h.rankR), h.agility);
            float step = dashSpeed * dt;
            Vector2 next = dist <= step ? h.dashEndPos : h.motor.Position + toEnd.normalized * step;
            h.motor = new MovementMotor(next, AngleDegrees(h.aimDir));
            h.prevMotorPos = next;

            if (!h.dashHitApplied && (dist <= step || dist <= 1.25f))
            {
                h.dashHitApplied = true;
                ExecuteSwordsmanRSlash(h);
            }

            if (dist <= step)
            {
                h.phase = LanePhase.Recover;
                h.phaseDuration = 0.18f;
                h.phaseTimer = h.phaseDuration;
            }
        }

        private void ExecuteSwordsmanRSlash(HeroState h)
        {
            LaneTargetKind kind = (LaneTargetKind)h.dashTargetKind;
            int targetId = h.dashTargetId;
            float dmg = tuning.swordsmanRDamageFormula.Evaluate(h.rankR, h.attackDamage);
            float execThresh = Mathf.Min(0.95f, tuning.swordsmanRExecuteFormula.Evaluate(h.rankR, h.strength));

            bool resetCooldown = false;
            Vector2 hitPos = h.motor.Position;

            if (kind == LaneTargetKind.Hero)
            {
                HeroState enemy = FindHeroById(targetId);
                if (enemy != null && enemy.team != h.team && enemy.phase != LanePhase.Dead)
                {
                    hitPos = enemy.motor.Position;
                    DealDamageToHero(enemy, dmg, false, false, h.id, h.team);
                    if (enemy.phase == LanePhase.Dead)
                    {
                        resetCooldown = true;
                    }
                    else if (enemy.hp / enemy.maxHp <= execThresh)
                    {
                        DealDamageToHero(enemy, enemy.maxHp * 4f + 999f, false, true, h.id, h.team);
                        resetCooldown = enemy.phase == LanePhase.Dead;
                    }
                }
            }
            else if (kind == LaneTargetKind.Minion)
            {
                for (int i = 0; i < minions.Count; i++)
                {
                    if (minions[i].id == targetId && minions[i].hp > 0f)
                    {
                        hitPos = minions[i].motor.Position;
                        DealDamageToMinion(minions[i], dmg, false, h.id, h.team);
                        if (minions[i].hp > 0f && minions[i].hp / minions[i].maxHp <= execThresh)
                        {
                            DealDamageToMinion(minions[i], minions[i].hp + 999f, false, h.id, h.team);
                        }
                        if (minions[i].hp <= 0f) resetCooldown = true;
                        break;
                    }
                }
            }

            if (resetCooldown)
            {
                h.cdR = 0f;
                PushEvent(LaneEventKind.SwordsmanRSlash, h.team, hitPos, h.aimDir, 1.5f, dmg, "EXECUTE RESET!");
            }
            else
            {
                PushEvent(LaneEventKind.SwordsmanRSlash, h.team, hitPos, h.aimDir, 1.2f, dmg, $"{Mathf.RoundToInt(dmg)}");
            }
        }

        private static bool IsInBeam(Vector2 point, Vector2 origin, Vector2 fwd, float length, float halfWidth)
        {
            Vector2 delta = point - origin;
            float along = Vector2.Dot(delta, fwd);
            if (along < -0.3f || along > length) return false;
            float perp = Mathf.Abs(delta.x * fwd.y - delta.y * fwd.x);
            return perp <= halfWidth;
        }

        private static bool IsInCone(Vector2 point, Vector2 origin, Vector2 fwd, float radius, float minDot)
        {
            Vector2 delta = point - origin;
            float d = delta.magnitude;
            if (d > radius) return false;
            if (d < 0.35f) return true;
            return Vector2.Dot(delta / d, fwd) >= minDot;
        }

        private void OnAllPassiveBasicHitEnemyHero(HeroState h)
        {
            if (h == null || h.heroId != LaneHeroId.AllPassive || h.phase == LanePhase.Dead || h.rankQ <= 0) return;
            h.passiveQStacks++;
            h.passiveQGraceTimer = tuning.allPassiveStackGraceSeconds;
            h.passiveQDecayAccum = 0f;
            if (h.passiveQStacks >= tuning.allPassiveQThreshold)
            {
                h.passiveQStacks -= tuning.allPassiveQThreshold;
                float qDur = tuning.allPassiveQDurationFormula.Evaluate(h.rankQ, h.intelligence);
                h.passiveQBuffTimer = qDur;
                PushEvent(LaneEventKind.PassiveBuffActivate, h.team, h.motor.Position, Vector2.up, 1.25f, qDur, "Q AS BUFF!");
                EvaluateAllPassiveAwakeningImmediate(h);
                RecalcHeroStats(h, preserveHpRatio: true);
            }
        }

        private void OnAllPassiveHeroTookPvpDamage(HeroState target)
        {
            if (target == null || target.heroId != LaneHeroId.AllPassive || target.phase == LanePhase.Dead || target.rankW <= 0) return;
            target.passiveWGraceTimer = tuning.allPassiveStackGraceSeconds;
            target.passiveWDecayAccum = 0f;
            if (target.passiveWIntervalCd > 0f) return;

            target.passiveWIntervalCd = tuning.allPassiveWStackInterval;
            target.passiveWStacks++;
            if (target.passiveWStacks >= tuning.allPassiveWThreshold)
            {
                target.passiveWStacks -= tuning.allPassiveWThreshold;
                float wDur = tuning.allPassiveWDurationFormula.Evaluate(target.rankW, target.intelligence);
                target.passiveWBuffTimer = wDur;
                PushEvent(LaneEventKind.PassiveBuffActivate, target.team, target.motor.Position, Vector2.up, 1.35f, wDur, "W BURN AURA!");
                EvaluateAllPassiveAwakeningImmediate(target);
                RecalcHeroStats(target, preserveHpRatio: true);
            }
        }

        private void EvaluateAllPassiveAwakeningImmediate(HeroState h)
        {
            EvaluateAllPassiveAwakening(h, 0f, allowCountdownStep: false, out _);
        }

        private void EvaluateAllPassiveAwakening(HeroState h, float dt, bool allowCountdownStep, out bool awakenStateChanged)
        {
            awakenStateChanged = false;
            bool allFour = h.passiveQBuffTimer > 0f &&
                           h.passiveWBuffTimer > 0f &&
                           h.passiveEBuffTimer > 0f &&
                           h.passiveRBuffTimer > 0f;
            float maxDur = tuning.allPassiveAwakenDurationFormula.Evaluate(1, h.intelligence);
            h.passiveAwakenMaxDuration = maxDur;
            if (allFour)
            {
                if (!h.passiveAwakened)
                {
                    h.passiveAwakened = true;
                    h.allPassiveAwakenings++;
                    h.telemetry.uniqueMechanicProcs++;
                    awakenStateChanged = true;
                    PushEvent(LaneEventKind.PassiveAwakening, h.team, h.motor.Position, Vector2.up, 2.2f, maxDur, "AWAKENED!");
                }
                h.passiveAwakenMaintained = true;
                h.passiveAwakenTimer = maxDur;
            }
            else if (h.passiveAwakened)
            {
                h.passiveAwakenMaintained = false;
                if (allowCountdownStep)
                {
                    h.passiveAwakenTimer = Mathf.Max(0f, h.passiveAwakenTimer - dt);
                    if (h.passiveAwakenTimer <= 0f)
                    {
                        h.passiveAwakened = false;
                        awakenStateChanged = true;
                    }
                }
            }
            else
            {
                h.passiveAwakenMaintained = false;
                h.passiveAwakenTimer = 0f;
            }
        }

        private void TickPassiveStackDecay(ref int stacks, ref float graceTimer, ref float decayAccum, float dt, bool pauseGrace)
        {
            if (stacks <= 0)
            {
                graceTimer = 0f;
                decayAccum = 0f;
                return;
            }
            if (pauseGrace) return;
            float rem = dt;
            if (graceTimer > 0f)
            {
                float consumed = Mathf.Min(graceTimer, rem);
                graceTimer -= consumed;
                rem -= consumed;
                if (rem <= 0f) return;
            }
            float step = Mathf.Max(0.1f, tuning.allPassiveStackDecayInterval);
            decayAccum += rem;
            while (decayAccum >= step && stacks > 0)
            {
                decayAccum -= step;
                stacks--;
            }
        }

        private void TickAllPassiveHero(HeroState h, float dt)
        {
            h.passiveWIntervalCd = Mathf.Max(0f, h.passiveWIntervalCd - dt);
            bool statsChanged = false;

            if (h.passiveQBuffTimer > 0f)
            {
                h.passiveQBuffTimer = Mathf.Max(0f, h.passiveQBuffTimer - dt);
                if (h.passiveQBuffTimer <= 0f) statsChanged = true;
            }
            if (h.passiveWBuffTimer > 0f)
            {
                h.passiveWBuffTimer = Mathf.Max(0f, h.passiveWBuffTimer - dt);
                if (h.passiveWBuffTimer <= 0f)
                {
                    h.passiveWTickAccum = 0f;
                    h.passiveWActiveRadius = 0f;
                    statsChanged = true;
                }
            }
            if (h.passiveEBuffTimer > 0f)
            {
                h.passiveEBuffTimer = Mathf.Max(0f, h.passiveEBuffTimer - dt);
                if (h.passiveEBuffTimer <= 0f) statsChanged = true;
            }
            if (h.passiveRBuffTimer > 0f)
            {
                h.passiveRBuffTimer = Mathf.Max(0f, h.passiveRBuffTimer - dt);
                if (h.passiveRBuffTimer <= 0f) statsChanged = true;
            }

            // E: Stationary Momentum — standing basic attacks & turning qualify; any position shift resets partial second
            float moved = Vector2.Distance(h.motor.Position, h.prevMotorPos);
            bool stationaryThisTick = moved <= 0.01f;
            if (h.rankE > 0)
            {
                if (!stationaryThisTick)
                {
                    h.passiveEStationaryAccum = 0f;
                }
                else
                {
                    float eInterval = Mathf.Max(0.1f, tuning.allPassiveEStackInterval);
                    h.passiveEStationaryAccum += dt;
                    while (h.passiveEStationaryAccum >= eInterval)
                    {
                        h.passiveEStationaryAccum -= eInterval;
                        h.passiveEStacks++;
                        h.passiveEGraceTimer = tuning.allPassiveStackGraceSeconds;
                        h.passiveEDecayAccum = 0f;
                        if (h.passiveEStacks >= tuning.allPassiveEThreshold)
                        {
                            h.passiveEStacks -= tuning.allPassiveEThreshold;
                            float eDur = tuning.allPassiveEDurationFormula.Evaluate(h.rankE, h.intelligence);
                            h.passiveEBuffTimer = eDur;
                            statsChanged = true;
                            PushEvent(LaneEventKind.PassiveBuffActivate, h.team, h.motor.Position, Vector2.up, 1.3f, eDur, "E SPEED BUFF!");
                        }
                    }
                }
            }
            else
            {
                h.passiveEStationaryAccum = 0f;
            }

            TickPassiveStackDecay(ref h.passiveQStacks, ref h.passiveQGraceTimer, ref h.passiveQDecayAccum, dt, pauseGrace: false);
            TickPassiveStackDecay(ref h.passiveWStacks, ref h.passiveWGraceTimer, ref h.passiveWDecayAccum, dt, pauseGrace: false);
            TickPassiveStackDecay(ref h.passiveEStacks, ref h.passiveEGraceTimer, ref h.passiveEDecayAccum, dt, pauseGrace: stationaryThisTick && h.rankE > 0);

            EvaluateAllPassiveAwakening(h, dt, allowCountdownStep: true, out bool awakenChanged);
            if (awakenChanged) statsChanged = true;

            if (statsChanged)
            {
                RecalcHeroStats(h, preserveHpRatio: true);
            }

            // W Burning Aura: 0.5s magical ability-damage pulse (heroes, minions, monsters; zero structure damage; zero lifesteal)
            if (h.passiveWBuffTimer > 0f && h.rankW > 0)
            {
                float tickStep = Mathf.Max(0.1f, tuning.allPassiveWTickInterval);
                h.passiveWTickAccum += dt;
                while (h.passiveWTickAccum >= tickStep)
                {
                    h.passiveWTickAccum -= tickStep;
                    float amp = h.passiveAwakened ? (1f + tuning.allPassiveAwakenAmp) : 1f;
                    float dps = tuning.allPassiveWDpsFormula.Evaluate(h.rankW, h.intelligence) * amp;
                    float radius = tuning.allPassiveWRadiusFormula.Evaluate(h.rankW, h.strength) * amp;
                    h.passiveWActiveRadius = radius;
                    float tickDmg = dps * tickStep;
                    Vector2 origin = h.motor.Position;
                    float rSq = radius * radius;

                    for (int hi = 0; hi < heroes.Count; hi++)
                    {
                        HeroState enemy = heroes[hi];
                        if (enemy.team == h.team || enemy.phase == LanePhase.Dead || enemy.phase == LanePhase.ExecuteDash) continue;
                        if ((enemy.motor.Position - origin).sqrMagnitude <= rSq)
                        {
                            DealDamageToHero(enemy, tickDmg, isMagic: true, isTrueDamage: false, h.id, h.team,
                                triggerMiravelWard: true, flags: DamageFlags.DamageOverTime);
                        }
                    }
                    for (int ii = 0; ii < illusions.Count; ii++)
                    {
                        IllusionState ill = illusions[ii];
                        if (ill.team != h.team && ill.hp > 0f && (ill.motor.Position - origin).sqrMagnitude <= rSq)
                        {
                            DealDamageToIllusion(ill, tickDmg, isMagic: true, h.id, h.team);
                        }
                    }
                    for (int mi = 0; mi < minions.Count; mi++)
                    {
                        MinionState min = minions[mi];
                        if (min.team != h.team && min.hp > 0f && (min.motor.Position - origin).sqrMagnitude <= rSq)
                        {
                            DealDamageToMinion(min, tickDmg, isMagic: true, h.id, h.team, isOnHit: false);
                        }
                    }
                    for (int mni = 0; mni < monsters.Count; mni++)
                    {
                        MonsterState mon = monsters[mni];
                        if (mon.hp > 0f && (mon.motor.Position - origin).sqrMagnitude <= (radius + mon.radius) * (radius + mon.radius))
                        {
                            DealDamageToMonster(mon, tickDmg, isMagic: true, h.id, isAoe: true, isOnHit: false);
                        }
                    }
                    PushEvent(LaneEventKind.PassiveBurnPulse, h.team, origin, Vector2.up, radius, tickDmg, string.Empty);
                }
            }
        }
    }
}
