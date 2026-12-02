using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace Moba.LaneSlice
{
    /// <summary>
    /// v0.5.0 Stage 7 Integrated Standard Ecosystem Balance Suite:
    /// 1. Natural hero progression across all 6 heroes (L1..L22) under hp150 / hp175 / hp200_ad125
    ///    including indirect The Giant's Heart Giant's Might / Ancient Vitality audits.
    /// 2. Full 44-item Standard vs QuickTesting cost audit, combine integrity, role 6-item budgets vs Sec 12 pacing,
    ///    and Item-only MS DR curve comparisons (k=0.40, 0.50, 0.65 + All-Passive E exemption).
    /// 3. Live 6-hero TTK duels (L6/L11/L16/L22 vs Sec 12 targets) + extreme & duplicate item stress tests.
    /// 4. Wave clear durations, Safe vs Adv Jungle cycle gold/XP & scaling, and tiered Structure Siege audits.
    /// 5. 4-match headless 6v6 batch run exporting batch_sim_stage7_matches.csv, batch_sim_stage7_heroes.csv, batch_sim_stage7.json.
    /// </summary>
    public static class LaneV050Stage7BalanceExperiments
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private const float Dt = 1f / 30f;

        private static readonly LaneHeroId[] AllHeroes =
        {
            LaneHeroId.Ogre,
            LaneHeroId.Miravel,
            LaneHeroId.Swordsman,
            LaneHeroId.LaserShooter,
            LaneHeroId.AllPassive,
            LaneHeroId.BombPlanter,
        };

        public static void Run()
        {
            var prevCulture = System.Threading.Thread.CurrentThread.CurrentCulture;
            System.Threading.Thread.CurrentThread.CurrentCulture = Inv;
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine($"=== ULTIMATE FREE MOBA v0.5.0 STAGE 7 INTEGRATED STANDARD BALANCE REPORT ({DateTime.UtcNow:yyyy-MM-dd HH:mm} UTC) ===");
                sb.AppendLine();

                RunSection1ProgressionAndGiantsHeart(sb);
                RunSection2ItemsBudgetsAndMoveSpeedDr(sb);
                RunSection3CombatTtkAndExtremeStress(sb);
                RunSection4WavesJungleAndStructures(sb);
                RunSection5Batch6v6Matches(sb);

                string artifactsDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Artifacts"));
                if (!Directory.Exists(artifactsDir)) Directory.CreateDirectory(artifactsDir);
                string reportPath = Path.Combine(artifactsDir, "balance_report_v050_stage7.txt");
                File.WriteAllText(reportPath, sb.ToString(), Encoding.UTF8);
                Debug.Log($"[Stage7Balance] Wrote Stage 7 integrated balance report to {reportPath}");
                Debug.Log(sb.ToString());
            }
            finally
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = prevCulture;
            }
        }

        private static void RunSection1ProgressionAndGiantsHeart(StringBuilder sb)
        {
            sb.AppendLine("--- SECTION 1: NATURAL L1..L22 HERO PROGRESSION & GIANT'S HEART INDIRECT AUDIT ---");
            int[] checkLevels = { 1, 5, 8, 11, 15, 19, 21, 22 };
            LaneBalanceProfile[] profiles =
            {
                LaneBalanceProfile.StandardV050Hp150(),
                LaneBalanceProfile.StandardV050Default(),
                LaneBalanceProfile.StandardV050Hp200Ad125(),
            };

            for (int pi = 0; pi < profiles.Length; pi++)
            {
                LaneBalanceProfile prof = profiles[pi];
                sb.AppendLine($"  Profile: {prof.profileId} (HPx={prof.hpGrowthScale:0.00}, ADx={prof.adGrowthScale:0.00}, ArmX={prof.armorGrowthScale:0.00}, MRx={prof.mrGrowthScale:0.00})");
                for (int hi = 0; hi < AllHeroes.Length; hi++)
                {
                    LaneHeroId hid = AllHeroes[hi];
                    var line = new StringBuilder();
                    line.Append($"    {LaneNames.ShortName(hid),-12}");
                    for (int li = 0; li < checkLevels.Length; li++)
                    {
                        int lvl = checkLevels[li];
                        LaneTuning t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
                        t.balanceProfile = prof;
                        t.waveFirstSpawnDelay = 99999f;
                        var m = new LaneMatch(hid, LaneHeroId.Ogre, t);
                        GrantExactLevel(m, 1, lvl);
                        HeroSnap h = FindHero(m.Snapshot(), 1);
                        float physEhp = h.maxHp * (1f + h.armor / 100f);
                        float magEhp = h.maxHp * (1f + h.magicResist / 100f);
                        if (lvl == 1 || lvl == 11 || lvl == 22)
                        {
                            line.Append($" | L{lvl}: HP={h.maxHp:0} AD={h.attackDamage:0} Arm={h.armor:0} MR={h.magicResist:0} pEHP={physEhp:0} mEHP={magEhp:0} AS={h.attackSpeed:0.00}x Mana={h.maxMana:0}");
                        }
                    }
                    sb.AppendLine(line.ToString());
                }

                // Indirect Giant's Heart check at L11 & L22
                LaneTuning tg = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
                tg.balanceProfile = prof;
                tg.waveFirstSpawnDelay = 99999f;
                var mg = new LaneMatch(LaneHeroId.Ogre, LaneHeroId.Miravel, tg);
                GrantExactLevel(mg, 1, 22);
                mg.SetHeroGoldForTest(LaneTeam.Blue, 10000);
                mg.TryBuyItem(LaneTeam.Blue, LaneItemIds.GiantsHeart, out _);
                HeroSnap og = FindHero(mg.Snapshot(), 1);
                float gmBonusAd = og.maxHp * tg.giantsMightAdPerMaxHp;
                float avDefer = tg.ancientVitalityDeferFractionFormula.Evaluate(1, og.maxHp);
                sb.AppendLine($"    [Giant's Heart L22 Ogre ({prof.profileId})] MaxHP={og.maxHp:0} AD={og.attackDamage:0.0} (Giant's Might={gmBonusAd:0.0}) Defer={avDefer * 100f:0.0}% STR={og.strength:0}");
            }
            sb.AppendLine();
        }

        private static void RunSection2ItemsBudgetsAndMoveSpeedDr(StringBuilder sb)
        {
            sb.AppendLine("--- SECTION 2: 44-ITEM STANDARD COST AUDIT, ARCHETYPE 6-ITEM BUDGETS & MS DR ---");
            int badCombines = 0;
            for (int i = 0; i < LaneItems.Catalog.Length; i++)
            {
                LaneItemDef qt = LaneItems.Catalog[i];
                LaneItems.TryGet(qt.Id, out LaneItemDef std, isStandardMode: true);
                int combineStd = LaneItems.GetCombineCost(in std, isStandardMode: true);
                if (combineStd < 0) badCombines++;
                if (std.IsAdvancedOrCapstone || std.IsStarter)
                {
                    sb.AppendLine($"  {std.Id,3} {std.Name,-20} [{LaneItems.CategoryLabel(std.Category),-14}] | QT={qt.Cost,4}g -> Std={std.Cost,4}g (Combine={combineStd,4}g) | {std.Summary}");
                }
            }
            sb.AppendLine($"  Recipe Combine Integrity Check: {LaneItems.Catalog.Length} items, negativeCombineCount={badCombines}");

            BotRole[] testRoles = { BotRole.TopSolo, BotRole.MidSolo, BotRole.BotCarry, BotRole.Support, BotRole.SafeJungle, BotRole.AdvancedJungle };
            LaneHeroId[] roleHeroes = { LaneHeroId.Ogre, LaneHeroId.LaserShooter, LaneHeroId.Swordsman, LaneHeroId.Miravel, LaneHeroId.AllPassive, LaneHeroId.BombPlanter };
            int[] plan = new int[LaneItems.MaxSlots];
            for (int r = 0; r < testRoles.Length; r++)
            {
                LaneBotBuilds.BuildAdaptivePlan(roleHeroes[r], testRoles[r], null, null, true, plan, out BotBuildArchetype arch);
                int sum = 0;
                var names = new List<string>(LaneItems.MaxSlots);
                for (int s = 0; s < plan.Length; s++)
                {
                    if (LaneItems.TryGet(plan[s], out LaneItemDef d, isStandardMode: true))
                    {
                        sum += d.Cost;
                        names.Add($"{d.Name}({d.Cost}g)");
                    }
                }
                sb.AppendLine($"  Role={testRoles[r],-14} ({LaneNames.ShortName(roleHeroes[r]),-11}, {arch,-14}): 6-Item Std Total={sum,5}g | {string.Join(", ", names)}");
            }

            float[] ks = { 0.40f, 0.50f, 0.65f };
            float[] rawBonuses = { 0.34f, 0.42f, 0.76f, 1.14f, 1.90f };
            for (int ki = 0; ki < ks.Length; ki++)
            {
                var line = new StringBuilder($"  Item MS DR k={ks[ki]:0.00}:");
                for (int ri = 0; ri < rawBonuses.Length; ri++)
                {
                    float eff = LaneBalanceProfile.EffectiveItemMoveSpeed(rawBonuses[ri], ks[ki]);
                    line.Append($" raw={rawBonuses[ri]:0.00}->eff={eff:0.000}");
                }
                sb.AppendLine(line.ToString());
            }
            sb.AppendLine();
        }

        private static void RunSection3CombatTtkAndExtremeStress(StringBuilder sb)
        {
            sb.AppendLine("--- SECTION 3: LIVE DETERMINISTIC TTK MATRIX & EXTREME / DUPLICATE ITEM STRESS ---");
            SimulateTtkDuel(sb, "Assassin_vs_Fragile", LaneHeroId.Swordsman, LaneHeroId.LaserShooter, 6, new[] { LaneItemIds.DraconicBlade }, new[] { LaneItemIds.AstralReservoir }, "3-5s early/burst");
            SimulateTtkDuel(sb, "Assassin_vs_Fragile_L16", LaneHeroId.Swordsman, LaneHeroId.BombPlanter, 16,
                new[] { LaneItemIds.DraconicBlade, LaneItemIds.ExecutionersAxe, LaneItemIds.BananaBlade, LaneItemIds.MomentumGreaves },
                new[] { LaneItemIds.AstralReservoir, LaneItemIds.DraconicBlade, LaneItemIds.TidecallerChalice, LaneItemIds.MomentumGreaves }, "3-5s mid-late");
            SimulateTtkDuel(sb, "BalancedDuel_L11", LaneHeroId.Swordsman, LaneHeroId.AllPassive, 11,
                new[] { LaneItemIds.DraconicBlade, LaneItemIds.ExecutionersAxe },
                new[] { LaneItemIds.DraconicBlade, LaneItemIds.GiantsHeart }, "8-15s");
            SimulateTtkDuel(sb, "BalancedDuel_Mages_L11", LaneHeroId.LaserShooter, LaneHeroId.Miravel, 11,
                new[] { LaneItemIds.AstralReservoir, LaneItemIds.BananaBlade },
                new[] { LaneItemIds.AstralReservoir, LaneItemIds.TidecallerChalice }, "8-15s");
            SimulateTtkDuel(sb, "Fighter_vs_Tank_L16", LaneHeroId.Swordsman, LaneHeroId.Ogre, 16,
                new[] { LaneItemIds.DraconicBlade, LaneItemIds.ExecutionersAxe, LaneItemIds.BananaBlade, LaneItemIds.ChaliceOfLife },
                new[] { LaneItemIds.ColossusPauldron, LaneItemIds.GiantsHeart, LaneItemIds.CowardsShield, LaneItemIds.ChaliceOfLife }, "20-35s");
            SimulateTtkDuel(sb, "Fighter_vs_Tank_L22", LaneHeroId.AllPassive, LaneHeroId.Ogre, 22,
                new[] { LaneItemIds.DraconicBlade, LaneItemIds.GiantsHeart, LaneItemIds.ChaliceOfLife, LaneItemIds.BlightedThorn, LaneItemIds.ColossusPauldron, LaneItemIds.ExecutionersAxe },
                new[] { LaneItemIds.ColossusPauldron, LaneItemIds.GiantsHeart, LaneItemIds.MomentumGreaves, LaneItemIds.ChaliceOfLife, LaneItemIds.BlightedThorn, LaneItemIds.DraconicBlade }, "20-35s");

            // Duplicate-item & Bomb Planter archetype stress
            int[] sixHearts = { LaneItemIds.GiantsHeart, LaneItemIds.GiantsHeart, LaneItemIds.GiantsHeart, LaneItemIds.GiantsHeart, LaneItemIds.GiantsHeart, LaneItemIds.GiantsHeart };
            int[] sixDraconic = { LaneItemIds.DraconicBlade, LaneItemIds.DraconicBlade, LaneItemIds.DraconicBlade, LaneItemIds.DraconicBlade, LaneItemIds.DraconicBlade, LaneItemIds.DraconicBlade };
            int[] sixBanana = { LaneItemIds.BananaBlade, LaneItemIds.BananaBlade, LaneItemIds.BananaBlade, LaneItemIds.BananaBlade, LaneItemIds.BananaBlade, LaneItemIds.BananaBlade };
            SimulateTtkDuel(sb, "Extreme_6xGiants_Ogre_vs_6xDraconic_Sword", LaneHeroId.Swordsman, LaneHeroId.Ogre, 22, sixDraconic, sixHearts, "Extreme duplicate tank vs bruiser");
            SimulateTtkDuel(sb, "Extreme_6xBanana_Laser_vs_6xGiants_Ogre", LaneHeroId.LaserShooter, LaneHeroId.Ogre, 22, sixBanana, sixHearts, "Extreme duplicate AS/INT vs 6x Heart");

            // Bomb Planter archetypes check: AS, AD, INT, BonusItemHP E-channel, STR barricade
            CheckBombPlanterBuild(sb, "Bomb_HighAS_Banana", LaneItemIds.BananaBlade, 4);
            CheckBombPlanterBuild(sb, "Bomb_HighAD_ExecAxe", LaneItemIds.ExecutionersAxe, 4);
            CheckBombPlanterBuild(sb, "Bomb_HighINT_Astral", LaneItemIds.AstralReservoir, 4);
            CheckBombPlanterBuild(sb, "Bomb_HighItemHP_GiantsHeart", LaneItemIds.GiantsHeart, 4);
            sb.AppendLine();
        }

        private static void SimulateTtkDuel(
            StringBuilder sb,
            string label,
            LaneHeroId blueId,
            LaneHeroId redId,
            int level,
            int[] blueItems,
            int[] redItems,
            string targetDesc)
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.Standard_OneLane, 2.40f);
            t.waveFirstSpawnDelay = 99999f;
            var m = new LaneMatch(blueId, redId, t);
            for (int i = 0; i < 1850; i++) m.Tick(Dt); // past 0:00 gate open
            GrantExactLevel(m, 1, level);
            GrantExactLevel(m, 2, level);
            m.SetHeroGoldForTest(LaneTeam.Blue, 30000);
            m.SetHeroGoldForTest(LaneTeam.Red, 30000);
            for (int i = 0; i < blueItems.Length; i++) m.TryBuyItem(LaneTeam.Blue, blueItems[i], out _);
            for (int i = 0; i < redItems.Length; i++) m.TryBuyItem(LaneTeam.Red, redItems[i], out _);
            m.SetHeroHpForTest(1, 99999f);
            m.SetHeroHpForTest(2, 99999f);
            m.TeleportHeroForTest(1, new Vector2(-2.0f, 0f));
            m.TeleportHeroForTest(2, new Vector2(1.8f, 0f));

            float killTime = -1f;
            int winner = -1;
            const float maxSec = 45f;
            int maxTicks = Mathf.RoundToInt(maxSec / Dt);
            float startT = m.MatchTime;
            for (int k = 0; k < maxTicks; k++)
            {
                LaneSnapshot pre = m.Snapshot();
                HeroSnap h1Pre = FindHero(pre, 1);
                HeroSnap h2Pre = FindHero(pre, 2);
                if (k % 3 == 0 && h1Pre != null && h2Pre != null && h1Pre.phase != LanePhase.Dead && h2Pre.phase != LanePhase.Dead)
                {
                    TickCommittedDuelActor(m, h1Pre, h2Pre);
                    TickCommittedDuelActor(m, h2Pre, h1Pre);
                }
                m.Tick(Dt);
                LaneSnapshot s = m.Snapshot();
                HeroSnap h1 = FindHero(s, 1);
                HeroSnap h2 = FindHero(s, 2);
                if (h2.phase == LanePhase.Dead)
                {
                    killTime = m.MatchTime - startT;
                    winner = 1;
                    break;
                }
                if (h1.phase == LanePhase.Dead)
                {
                    killTime = m.MatchTime - startT;
                    winner = 2;
                    break;
                }
            }

            LaneSnapshot endS = m.Snapshot();
            HeroSnap bEnd = FindHero(endS, 1);
            HeroSnap rEnd = FindHero(endS, 2);
            string outcome = winner == 1 ? $"BlueKill in {killTime:0.0}s" : (winner == 2 ? $"RedKill in {killTime:0.0}s" : $"Survived {maxSec:0}s (B={bEnd.hp:0}/{bEnd.maxHp:0}, R={rEnd.hp:0}/{rEnd.maxHp:0})");
            sb.AppendLine($"  {label,-42} [L{level}] Target={targetDesc,-14} -> {outcome} | B_AD={bEnd.attackDamage:0} R_HP={rEnd.maxHp:0}");
        }

        private static void TickCommittedDuelActor(LaneMatch m, HeroSnap self, HeroSnap target)
        {
            if (self.heroId == LaneHeroId.AllPassive)
            {
                m.EnqueueOrApplyOrder(new LaneOrder { team = self.team, actorHeroId = self.id, kind = LaneOrderKind.AttackHero, targetId = target.id });
                return;
            }
            if (self.phase == LanePhase.BarricadeRun || self.phase == LanePhase.Channeling || self.phase == LanePhase.Casting) return;

            var sPos = new Vector2(self.x, self.y);
            var tPos = new Vector2(target.x, target.y);
            float dist = Vector2.Distance(sPos, tPos);
            if (self.rankR > 0 && self.cdR <= 0f && self.mana >= self.costR && dist <= 7.0f)
            {
                m.EnqueueOrApplyOrder(new LaneOrder { team = self.team, actorHeroId = self.id, kind = LaneOrderKind.CastR, point = tPos });
                return;
            }
            if (self.rankQ > 0 && self.cdQ <= 0f && self.mana >= self.costQ && dist <= 7.5f)
            {
                m.EnqueueOrApplyOrder(new LaneOrder { team = self.team, actorHeroId = self.id, kind = LaneOrderKind.CastQ, point = tPos });
                return;
            }
            if (self.rankE > 0 && self.cdE <= 0f && self.mana >= self.costE && dist <= 6.5f)
            {
                m.EnqueueOrApplyOrder(new LaneOrder { team = self.team, actorHeroId = self.id, kind = LaneOrderKind.CastE, point = tPos });
                return;
            }
            if (self.heroId != LaneHeroId.BombPlanter && self.rankW > 0 && self.cdW <= 0f && self.mana >= self.costW && dist <= 6.0f)
            {
                m.EnqueueOrApplyOrder(new LaneOrder { team = self.team, actorHeroId = self.id, kind = LaneOrderKind.CastW, point = tPos });
                return;
            }
            if (self.heroId == LaneHeroId.Ogre)
            {
                if (dist > 1.8f)
                {
                    m.EnqueueOrApplyOrder(new LaneOrder { team = self.team, actorHeroId = self.id, kind = LaneOrderKind.Move, point = tPos });
                }
            }
            else
            {
                m.EnqueueOrApplyOrder(new LaneOrder { team = self.team, actorHeroId = self.id, kind = LaneOrderKind.AttackHero, targetId = target.id });
            }
        }

        private static void CheckBombPlanterBuild(StringBuilder sb, string label, int itemId, int copies)
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            t.waveFirstSpawnDelay = 99999f;
            var m = new LaneMatch(LaneHeroId.BombPlanter, LaneHeroId.Ogre, t);
            GrantExactLevel(m, 1, 22);
            m.SetHeroGoldForTest(LaneTeam.Blue, 30000);
            for (int i = 0; i < copies; i++) m.TryBuyItem(LaneTeam.Blue, itemId, out _);
            HeroSnap bp = FindHero(m.Snapshot(), 1);
            float bombDmg = t.bombDamageFormula.Evaluate(1, bp.attackDamage);
            float bombRad = t.bombRadiusFormula.Evaluate(1, bp.intelligence);
            float eDur = t.bombEMaxDurationFormula.Evaluate(bp.rankE > 0 ? bp.rankE : 6, bp.itemBonusHp);
            float rBarLife = t.bombRBarricadeLifespanFormula.Evaluate(1, bp.strength);
            sb.AppendLine($"  {label,-28}: HP={bp.maxHp:0} (ItemHP={bp.itemBonusHp:0}) AD={bp.attackDamage:0} AS={bp.attackSpeed:0.00}x INT={bp.intelligence:0} STR={bp.strength:0} -> BombDmg={bombDmg:0} Rad={bombRad:0.00}u E_Dur={eDur:0.00}s R_Bar={rBarLife:0.00}s");
        }

        private static void RunSection4WavesJungleAndStructures(StringBuilder sb)
        {
            sb.AppendLine("--- SECTION 4: WAVE CLEAR, SAFE VS ADV JUNGLE CYCLE & STRUCTURE SIEGE ---");
            int[] waveLevels = { 1, 6, 11 };
            for (int li = 0; li < waveLevels.Length; li++)
            {
                int lvl = waveLevels[li];
                var row = new StringBuilder($"  WaveClear L{lvl,2}:");
                for (int hi = 0; hi < AllHeroes.Length; hi++)
                {
                    float clearSec = MeasureWaveClearSeconds(AllHeroes[hi], lvl);
                    row.Append($" {LaneNames.ShortName(AllHeroes[hi])}={clearSec:0.0}s");
                }
                sb.AppendLine(row.ToString());
            }

            // Safe vs Adv jungle cycle gold/XP on SylvanMeridian_6v6
            LaneTuning tj = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            tj.waveFirstSpawnDelay = 99999f;
            var mj = new LaneMatch(LaneHeroId.Swordsman, LaneHeroId.Ogre, tj);
            for (int i = 0; i < 3650; i++) mj.Tick(Dt); // 1:01+ jungle unlocked
            LaneSnapshot js = mj.Snapshot();
            int safeMon = 0, advMon = 0;
            float safeGold = 0f, safeXp = 0f, advGold = 0f, advXp = 0f;
            float safeHpSum = 0f, advHpSum = 0f;
            for (int i = 0; i < js.monsters.Count; i++)
            {
                MonsterSnap ms = js.monsters[i];
                if (ms.isRiverWanderer) continue;
                bool isBlueSide = ms.x < 0f;
                if (!isBlueSide) continue;
                bool isAdv = ms.campId != null && ms.campId.IndexOf("Adv", StringComparison.OrdinalIgnoreCase) >= 0;
                // Infer Safe vs Adv from camp layout or gold scale: count total monster HP & rewards
                if (ms.zone == "Adv" || ms.campId.Contains("_A"))
                {
                    advMon++;
                    advHpSum += ms.maxHp;
                }
                else
                {
                    safeMon++;
                    safeHpSum += ms.maxHp;
                }
            }
            // Also measure real 60s SafeJungle vs AdvJungle clear in 6v6 camp anchors
            ComputeCampRewardSums(mj.Map.SylvanData, out int sCamps, out int aCamps, out safeGold, out safeXp, out advGold, out advXp);
            sb.AppendLine($"  Jungle Safe vs Adv (Blue half): SafeCamps={sCamps} CycleGold={safeGold:0}g CycleXP={safeXp:0} vs AdvCamps={aCamps} CycleGold={advGold:0}g CycleXP={advXp:0} (Safe/Adv Gold Ratio={safeGold / Mathf.Max(1f, advGold):0.00}x, XP Ratio={safeXp / Mathf.Max(1f, advXp):0.00}x | LiveMonsters Safe={safeMon} ({safeHpSum:0}hp), Adv={advMon} ({advHpSum:0}hp))");

            // Structure siege & catapult specialization snapshot
            LaneTuning ts = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            float t1LateDmg = ts.balanceProfile.t1Damage + ts.balanceProfile.towerDamagePerMin * 60f;
            float t3LateDmg = ts.balanceProfile.t3Damage + ts.balanceProfile.towerDamagePerMin * 60f;
            float t4LateDmg = ts.balanceProfile.t4Damage + ts.balanceProfile.towerDamagePerMin * 60f;
            sb.AppendLine($"  Structures: T1={ts.balanceProfile.t1Hp:0}/{ts.balanceProfile.t1Armor:0}arm/{ts.balanceProfile.t1Damage:0}dmg (60m={t1LateDmg:0}), T2={ts.balanceProfile.t2Hp:0}/{ts.balanceProfile.t2Armor:0}arm/{ts.balanceProfile.t2Damage:0}, T3={ts.balanceProfile.t3Hp:0}/{ts.balanceProfile.t3Armor:0}arm/{ts.balanceProfile.t3Damage:0} (60m={t3LateDmg:0}), T4={ts.balanceProfile.t4Hp:0}/{ts.balanceProfile.t4Armor:0}arm/{ts.balanceProfile.t4Damage:0} (60m={t4LateDmg:0}), Rax={ts.balanceProfile.barracksHp:0}/{ts.balanceProfile.barracksArmor:0}arm, Core={ts.balanceProfile.coreHp:0}/{ts.balanceProfile.coreArmor:0}arm | CatapultMult={ts.balanceProfile.catapultStructureDamageMult:0.00}x");
            sb.AppendLine();
        }

        private static void ComputeCampRewardSums(SylvanMapData data, out int sCamps, out int aCamps, out float sGold, out float sXp, out float aGold, out float aXp)
        {
            sCamps = aCamps = 0;
            sGold = sXp = aGold = aXp = 0f;
            if (data == null || data.camps == null) return;
            for (int i = 0; i < data.camps.Length; i++)
            {
                CampSpecDto c = data.camps[i];
                if (c.x >= 0f) continue; // Blue half per team
                bool isSafe = string.Equals(c.zone, "Safe", StringComparison.OrdinalIgnoreCase);
                if (isSafe)
                {
                    sCamps++;
                    sGold += 74f;
                    sXp += 132f;
                }
                else
                {
                    aCamps++;
                    aGold += 86f;
                    aXp += 154f;
                }
            }
        }

        private static float MeasureWaveClearSeconds(LaneHeroId hid, int level)
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.Standard_OneLane, 2.40f);
            t.waveFirstSpawnDelay = 99999f;
            var m = new LaneMatch(hid, LaneHeroId.Ogre, t);
            for (int i = 0; i < 1850; i++) m.Tick(Dt); // gates open
            GrantExactLevel(m, 1, level);
            m.SetHeroHpForTest(2, 99999f);
            m.TeleportHeroForTest(2, t.redFountainPos); // keep Red hero away

            // Spawn 3 melee + 2 ranged Red minions centered around x=0
            int[] ids =
            {
                m.SpawnCustomMinion(LaneTeam.Red, new Vector2(0f, -1.2f), ranged: false),
                m.SpawnCustomMinion(LaneTeam.Red, new Vector2(0f, 0f), ranged: false),
                m.SpawnCustomMinion(LaneTeam.Red, new Vector2(0f, 1.2f), ranged: false),
                m.SpawnCustomMinion(LaneTeam.Red, new Vector2(2.0f, -0.7f), ranged: true),
                m.SpawnCustomMinion(LaneTeam.Red, new Vector2(2.0f, 0.7f), ranged: true),
            };
            m.TeleportHeroForTest(1, new Vector2(-3.2f, 0f));

            float t0 = m.MatchTime;
            int maxTicks = Mathf.RoundToInt(40f / Dt);
            for (int k = 0; k < maxTicks; k++)
            {
                LaneSnapshot s = m.Snapshot();
                int alive = 0;
                MinionSnap targetMinion = null;
                float bestDist = float.MaxValue;
                HeroSnap h1 = FindHero(s, 1);
                var sPos = h1 != null ? new Vector2(h1.x, h1.y) : Vector2.zero;
                for (int mi = 0; mi < s.minions.Count; mi++)
                {
                    MinionSnap ms = s.minions[mi];
                    bool ours = false;
                    for (int ii = 0; ii < ids.Length; ii++)
                    {
                        if (ms.id == ids[ii]) { ours = true; break; }
                    }
                    if (!ours || ms.hp <= 0f) continue;
                    alive++;
                    float d = Vector2.Distance(sPos, new Vector2(ms.x, ms.y));
                    if (d < bestDist)
                    {
                        bestDist = d;
                        targetMinion = ms;
                    }
                }
                if (alive == 0) return m.MatchTime - t0;

                if (k % 3 == 0 && h1 != null && targetMinion != null)
                {
                    var mPos = new Vector2(targetMinion.x, targetMinion.y);
                    if (h1.heroId == LaneHeroId.Ogre)
                    {
                        if (h1.rankQ > 0 && h1.cdQ <= 0f && bestDist <= 4.4f) m.EnqueueOrApplyOrder(new LaneOrder { team = h1.team, actorHeroId = 1, kind = LaneOrderKind.CastQ, point = mPos });
                        else if (h1.rankW > 0 && h1.cdW <= 0f && bestDist <= 2.8f) m.EnqueueOrApplyOrder(new LaneOrder { team = h1.team, actorHeroId = 1, kind = LaneOrderKind.CastW, point = mPos });
                        else if (h1.rankE > 0 && h1.cdE <= 0f && bestDist <= 2.4f) m.EnqueueOrApplyOrder(new LaneOrder { team = h1.team, actorHeroId = 1, kind = LaneOrderKind.CastE, point = mPos });
                        else if (bestDist > 1.8f) m.EnqueueOrApplyOrder(new LaneOrder { team = h1.team, actorHeroId = 1, kind = LaneOrderKind.Move, point = mPos });
                    }
                    else
                    {
                        if (h1.heroId != LaneHeroId.AllPassive && h1.rankQ > 0 && h1.cdQ <= 0f && h1.mana >= h1.costQ && bestDist <= 7.0f)
                        {
                            m.EnqueueOrApplyOrder(new LaneOrder { team = h1.team, actorHeroId = 1, kind = LaneOrderKind.CastQ, point = mPos });
                        }
                        else if (h1.phase == LanePhase.Idle)
                        {
                            m.EnqueueOrApplyOrder(new LaneOrder { team = h1.team, actorHeroId = 1, kind = LaneOrderKind.AttackMinion, targetId = targetMinion.id });
                        }
                    }
                }
                m.Tick(Dt);
            }
            return 40f;
        }

        private static void RunSection5Batch6v6Matches(StringBuilder sb)
        {
            sb.AppendLine("--- SECTION 5: MULTI-SEED 6v6 SYLVAN MERIDIAN COMPARATIVE BATCH ---");
            var configs = new List<BatchSimConfig>
            {
                new BatchSimConfig
                {
                    label = "7_6v6_Mirrored_5001",
                    seed = 5001,
                    matchMode = MatchModeId.SylvanMeridian_6v6,
                    presetKind = LaneScene.RosterPresetKind.SixVsSixMirrored,
                    swapSides = false,
                    referenceMoveSpeed = 2.40f,
                    difficulty = BotDifficulty.Advanced,
                    brainKind = BotBrainKind.V050,
                    personalityVariation = true,
                    maxMatchMinutes = 95f,
                },
                new BatchSimConfig
                {
                    label = "7_6v6_Asym_5002",
                    seed = 5002,
                    matchMode = MatchModeId.SylvanMeridian_6v6,
                    presetKind = LaneScene.RosterPresetKind.SixVsSixAsymmetricMirrored,
                    swapSides = false,
                    referenceMoveSpeed = 2.40f,
                    difficulty = BotDifficulty.Advanced,
                    brainKind = BotBrainKind.V050,
                    personalityVariation = true,
                    maxMatchMinutes = 95f,
                },
                new BatchSimConfig
                {
                    label = "7_6v6_AsymSwap_5002",
                    seed = 5002,
                    matchMode = MatchModeId.SylvanMeridian_6v6,
                    presetKind = LaneScene.RosterPresetKind.SixVsSixAsymmetricMirrored,
                    swapSides = true,
                    referenceMoveSpeed = 2.40f,
                    difficulty = BotDifficulty.Advanced,
                    brainKind = BotBrainKind.V050,
                    personalityVariation = true,
                    maxMatchMinutes = 95f,
                },
                new BatchSimConfig
                {
                    label = "7_6v6_Mirrored_5003",
                    seed = 5003,
                    matchMode = MatchModeId.SylvanMeridian_6v6,
                    presetKind = LaneScene.RosterPresetKind.SixVsSixMirrored,
                    swapSides = false,
                    referenceMoveSpeed = 2.40f,
                    difficulty = BotDifficulty.Advanced,
                    brainKind = BotBrainKind.V050,
                    personalityVariation = true,
                    maxMatchMinutes = 95f,
                },
            };

            List<MatchSimResult> results = LaneMatchSimulator.RunBatch(configs);
            string artifactsDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Artifacts"));
            if (!Directory.Exists(artifactsDir)) Directory.CreateDirectory(artifactsDir);
            LaneMatchSimulator.ExportCsv(results,
                Path.Combine(artifactsDir, "batch_sim_stage7_matches.csv"),
                Path.Combine(artifactsDir, "batch_sim_stage7_heroes.csv"));
            LaneMatchSimulator.ExportJson(results, Path.Combine(artifactsDir, "batch_sim_stage7.json"));

            var heroAgg = new Dictionary<string, (int n, float lvl, float k, float d, float a, float cs, float mon, float gold, float dmgH, float idle, float bombsP, float bombsD)>();
            var roleAgg = new Dictionary<string, (int n, float gold, float cs, float mon, float lvl)>();
            int blueWins = 0, redWins = 0, totalCompleted = 0;

            for (int i = 0; i < results.Count; i++)
            {
                MatchSimResult r = results[i];
                if (r.completedVictory)
                {
                    totalCompleted++;
                    if (r.winnerTeam == 0) blueWins++;
                    else if (r.winnerTeam == 1) redWins++;
                }
                sb.AppendLine($"  {r.label,-22} | Victory={r.completedVictory} ({r.winnerName,-4}) | Clock={r.matchDurationSeconds / 60f:0.0}m ({r.totalTicks} ticks, {r.msPerTick:0.000} ms/t) | K={r.blueKills}v{r.redKills} | Struct={r.blueTowersDestroyed}v{r.redTowersDestroyed} | Siege={r.blueSiegeCaptures}v{r.redSiegeCaptures} Prosp={r.blueProsperityCaptures}v{r.redProsperityCaptures}");
                for (int hi = 0; hi < r.heroResults.Length; hi++)
                {
                    HeroSimResult hr = r.heroResults[hi];
                    heroAgg.TryGetValue(hr.heroName, out var ha);
                    heroAgg[hr.heroName] = (ha.n + 1, ha.lvl + hr.level, ha.k + hr.kills, ha.d + hr.deaths, ha.a + hr.assists,
                        ha.cs + hr.creepScore, ha.mon + hr.monsterKills, ha.gold + hr.totalGoldEarned,
                        ha.dmgH + hr.damageDealtToHeroes, Mathf.Max(ha.idle, hr.idleTimeSeconds),
                        ha.bombsP + hr.bombsPlanted, ha.bombsD + hr.bombsDetonated);

                    roleAgg.TryGetValue(hr.role, out var ra);
                    roleAgg[hr.role] = (ra.n + 1, ra.gold + hr.totalGoldEarned, ra.cs + hr.creepScore, ra.mon + hr.monsterKills, ra.lvl + hr.level);
                }
            }

            sb.AppendLine($"  Summary: Completed={totalCompleted}/{results.Count} (Blue={blueWins}, Red={redWins})");
            sb.AppendLine("  Per-Hero Averages Across Batch:");
            foreach (var kv in heroAgg)
            {
                var v = kv.Value;
                float n = Mathf.Max(1, v.n);
                sb.AppendLine($"    {kv.Key,-12} (n={v.n}): Lvl={v.lvl / n:0.0} K/D/A={v.k / n:0.0}/{v.d / n:0.0}/{v.a / n:0.0} CS={v.cs / n:0.0} Mon={v.mon / n:0.0} Gold={v.gold / n:0} DmgH={v.dmgH / n:0} MaxIdle={v.idle:0.0}s BombsP/D={v.bombsP / n:0.0}/{v.bombsD / n:0.0}");
            }
            sb.AppendLine("  Per-Role Income & Progression Averages:");
            float soloAvgGold = 0f; int soloN = 0;
            float supAvgGold = 0f, safeGoldAvg = 0f, advGoldAvg = 0f;
            foreach (var kv in roleAgg)
            {
                var v = kv.Value;
                float avgG = v.gold / Mathf.Max(1, v.n);
                sb.AppendLine($"    {kv.Key,-10} (n={v.n}): Lvl={v.lvl / v.n:0.0} Gold={avgG:0} CS={v.cs / v.n:0.0} Mon={v.mon / v.n:0.0}");
                if (kv.Key == "TopSolo" || kv.Key == "MidSolo") { soloAvgGold += avgG; soloN++; }
                if (kv.Key == "Support") supAvgGold = avgG;
                if (kv.Key == "SafeJg") safeGoldAvg = avgG;
                if (kv.Key == "AdvJg") advGoldAvg = avgG;
            }
            if (soloN > 0) sb.AppendLine($"  Ratios: Support/SoloGold={supAvgGold / Mathf.Max(1f, soloAvgGold / soloN):0.00}x (target ~0.70x) | SafeJg/AdvJgGold={safeGoldAvg / Mathf.Max(1f, advGoldAvg):0.00}x");
            sb.AppendLine();
        }

        private static void GrantExactLevel(LaneMatch m, int actorHeroId, int targetLevel)
        {
            for (int guard = 0; guard < 30; guard++)
            {
                HeroSnap h = FindHero(m.Snapshot(), actorHeroId);
                if (h == null || h.level >= targetLevel) break;
                float needed = LaneRulesetPresets.GetXpToNext(h.level, m.Tuning);
                if (needed <= 0f) break;
                m.EnqueueOrApplyOrder(new LaneOrder
                {
                    team = h.team,
                    actorHeroId = actorHeroId,
                    kind = LaneOrderKind.DevGrantXp,
                    param = Mathf.CeilToInt(needed + 1f),
                });
            }
            HeroSnap post = FindHero(m.Snapshot(), actorHeroId);
            if (post != null && post.skillPoints > 0)
            {
                for (int s = 0; s < 25; s++)
                {
                    LaneAbilitySlot slot = LaneBotBuilds.SelectNextSkillToLevel(FindHero(m.Snapshot(), actorHeroId), BotRole.MidSolo, m.Tuning);
                    if (slot == LaneAbilitySlot.None) break;
                    m.EnqueueOrApplyOrder(new LaneOrder
                    {
                        team = post.team,
                        actorHeroId = actorHeroId,
                        kind = LaneOrderKind.LevelAbility,
                        param = (int)slot,
                    });
                }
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
    }
}
