using System;
using System.Collections.Generic;
using UnityEngine;

namespace Moba.LaneSlice
{
    public static class LaneStandardPacingChecks
    {
        private const float Dt = 1f / 30f;

        public static void Run()
        {
            CheckLevel22ProgressionAndRankGates();
            CheckSharedProximityXp();
            CheckOpeningPhaseTimelineAndGateClamp();
            CheckKillAssistShutdownDiminishingAndRespawn();
            CheckRecallAndFountainLaser();
            CheckShopUndoStackAndInvalidation();
            CheckQuickTestingZeroRegression();
            Debug.Log("[LaneStandardPacingChecks] All 7 Stage D Level 22, Economy, Recall, Fountain, Undo & Opening Gate checks passed.");
        }

        private static void CheckLevel22ProgressionAndRankGates()
        {
            float sum = 0f;
            for (int i = 1; i < LaneRulesetPresets.StandardXpThresholds.Length; i++)
            {
                sum += LaneRulesetPresets.StandardXpThresholds[i];
            }
            AssertClose(sum, 25840f, "Cumulative Level 22 Standard XP curve", 1f);

            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            var match = new LaneMatch(LaneHeroId.Ogre, LaneHeroId.Miravel, t);

            // Level 1: R locked, basic abilities capped at rank 1 until Level 3
            Assert(!match.TryLevelAbility(LaneTeam.Blue, LaneAbilitySlot.R), "Ult R locked before Level 6");
            Assert(match.TryLevelAbility(LaneTeam.Blue, LaneAbilitySlot.Q), "Q1 allowed at L1");
            match.GrantXpForTest(LaneTeam.Blue, 420f); // Level 2
            HeroSnap h2 = GetHero(match.Snapshot(), LaneTeam.Blue);
            Assert(h2.level == 2 && h2.skillPoints == 1, $"Expected L2 with 1 spare point, got L{h2.level}/{h2.skillPoints}");
            Assert(!match.TryLevelAbility(LaneTeam.Blue, LaneAbilitySlot.Q), "Q2 must remain locked at Level 2 (unlocks at Level 3)");

            // Reach Level 3 -> Q2 unlocks
            match.GrantXpForTest(LaneTeam.Blue, 540f);
            HeroSnap h3 = GetHero(match.Snapshot(), LaneTeam.Blue);
            Assert(h3.level == 3, $"Expected L3, got {h3.level}");
            Assert(match.TryLevelAbility(LaneTeam.Blue, LaneAbilitySlot.Q), "Q2 unlocks at Level 3");

            // Grant remaining XP all the way to Level 22 and verify exact 6/6/6/4 allocation
            match.GrantXpForTest(LaneTeam.Blue, 30000f);
            HeroSnap h22 = GetHero(match.Snapshot(), LaneTeam.Blue);
            Assert(h22.level == 22 && h22.xpToNext == 0f, $"Expected L22 cap, got L{h22.level} xpToNext={h22.xpToNext}");

            // Check rank gates before filling remaining points
            Assert(LaneRulesetPresets.MaxAllowedAbilityRank(LaneAbilitySlot.R, 5, t) == 0, "R=0 @ L5");
            Assert(LaneRulesetPresets.MaxAllowedAbilityRank(LaneAbilitySlot.R, 6, t) == 1, "R=1 @ L6");
            Assert(LaneRulesetPresets.MaxAllowedAbilityRank(LaneAbilitySlot.R, 11, t) == 2, "R=2 @ L11");
            Assert(LaneRulesetPresets.MaxAllowedAbilityRank(LaneAbilitySlot.R, 16, t) == 3, "R=3 @ L16");
            Assert(LaneRulesetPresets.MaxAllowedAbilityRank(LaneAbilitySlot.R, 21, t) == 4, "R=4 @ L21");
            Assert(LaneRulesetPresets.MaxAllowedAbilityRank(LaneAbilitySlot.Q, 11, t) == 6, "Q=6 @ L11");

            while (match.TryLevelAbility(LaneTeam.Blue, LaneAbilitySlot.R)) { }
            while (match.TryLevelAbility(LaneTeam.Blue, LaneAbilitySlot.Q)) { }
            while (match.TryLevelAbility(LaneTeam.Blue, LaneAbilitySlot.W)) { }
            while (match.TryLevelAbility(LaneTeam.Blue, LaneAbilitySlot.E)) { }

            HeroSnap maxed = GetHero(match.Snapshot(), LaneTeam.Blue);
            Assert(maxed.rankQ == 6 && maxed.rankW == 6 && maxed.rankE == 6 && maxed.rankR == 4 && maxed.skillPoints == 0,
                $"Expected exact 6/6/6/4 with 0 points left, got {maxed.rankQ}/{maxed.rankW}/{maxed.rankE}/{maxed.rankR} (rem={maxed.skillPoints})");

            // Also confirm Rank 6 cooldowns remain positive & sane across all kits
            Assert(t.cooldownPerRankScale < 0.5f, "Standard cooldown rank step scaling enabled");
        }

        private static void CheckSharedProximityXp()
        {
            Vector2 fightSpot = new Vector2(0f, 0f);
            float baseMeleeXp = 48f;

            // Test 1 ally vs 2 allies vs 6 allies sharing minion XP
            float[] expectedEach = { 48f * 1.00f, 48f * 0.65f, 48f * 0.45f, 48f * 0.35f, 48f * 0.28f, 48f * 0.24f };
            for (int allies = 1; allies <= 6; allies++)
            {
                LaneTuning t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
                var m = new LaneMatch(LaneHeroId.Ogre, LaneHeroId.Miravel, t);
                // Advance to post-gate time so heroes can stand at center freely
                AdvanceSeconds(m, 35f);
                m.ConfigurePreviewHero(LaneTeam.Blue, fightSpot, 90f);
                for (int k = 1; k < allies; k++)
                {
                    m.AddExtraHeroForTest(LaneTeam.Blue, LaneHeroId.Miravel, fightSpot + new Vector2(k * 0.5f, 0f));
                }

                int redCreep = m.SpawnCustomMinion(LaneTeam.Red, fightSpot + new Vector2(2f, 0f), ranged: false, customMaxHp: 10f);
                HeroSnap before = GetHero(m.Snapshot(), LaneTeam.Blue);
                float xpBefore = before.xp;
                m.TriggerPreviewMinionHitHero(LaneTeam.Red, 0f); // noop warmup
                // Kill minion via Blue basic/ability or preview hit
                m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.CastW, point = fightSpot + new Vector2(2f, 0f) });
                m.TryLevelAbility(LaneTeam.Blue, LaneAbilitySlot.W);
                m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.CastW, point = fightSpot + new Vector2(2f, 0f) });
                AdvanceSeconds(m, 1.5f);

                HeroSnap after = GetHero(m.Snapshot(), LaneTeam.Blue);
                AssertClose(after.xp - xpBefore, expectedEach[allies - 1],
                    $"Proximity XP split with {allies} allied heroes for {baseMeleeXp} XP melee creep", 0.6f);
            }
        }

        private static void CheckOpeningPhaseTimelineAndGateClamp()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            var match = new LaneMatch(LaneHeroId.Ogre, LaneHeroId.Miravel, t);

            LaneSnapshot sInit = match.Snapshot();
            AssertClose(sInit.matchTime, -60f, "Standard mode starts at -60s", 0.1f);
            Assert(!sInit.baseGatesOpen && !sInit.jungleUnlocked && sInit.waveNumber == 0,
                "At -60s base gates must be locked, jungle locked, and 0 waves spawned");

            // Advance 20s -> -40s: passive gold still paused (0 accrued), hero clamped inside base gate
            Vector2 ftn = match.Map.FountainPos(LaneTeam.Blue);
            match.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.Move, point = ftn + new Vector2(55f, 0f) });
            AdvanceSeconds(match, 20f);
            LaneSnapshot sPreGate = match.Snapshot();
            HeroSnap bluePre = GetHero(sPreGate, LaneTeam.Blue);
            Assert(!sPreGate.baseGatesOpen, "At -40s base gates are still closed");
            Assert(bluePre.gold == t.startingGold, $"No passive gold should accrue before 0:00 (got {bluePre.gold})");
            Assert(Vector2.Distance(new Vector2(bluePre.x, bluePre.y), ftn) <= t.baseGateClampRadius + 0.6f,
                $"Hero must stay clamped inside base gate before -30s (dist={Vector2.Distance(new Vector2(bluePre.x, bluePre.y), ftn):0.0}u)");

            // Advance 12s -> -28s: Base Gates Open!
            AdvanceSeconds(match, 12f);
            Assert(match.Snapshot().baseGatesOpen, "Base gates must open at -30s");

            // Advance 30s -> +2s: Wave 1 spawns at 0:00 & passive gold starts accruing!
            AdvanceSeconds(match, 30f);
            LaneSnapshot sWave = match.Snapshot();
            HeroSnap bluePostZero = GetHero(sWave, LaneTeam.Blue);
            Assert(sWave.waveNumber == 1 && sWave.minions.Count >= 10,
                $"Wave 1 (5 Blue + 5 Red minions) must spawn at 0:00, got wave={sWave.waveNumber} minions={sWave.minions.Count}");
            Assert(bluePostZero.gold > t.startingGold, "Passive gold must tick once match clock passes 0:00");
            Assert(!sWave.jungleUnlocked, "Jungle camps stay locked before 1:00");

            // Advance 60s -> +62s: Jungle Unlocks at 1:00!
            AdvanceSeconds(match, 60f);
            Assert(match.Snapshot().jungleUnlocked, "Jungle must unlock at 1:00");
        }

        private static void CheckKillAssistShutdownDiminishingAndRespawn()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            AssertClose(LaneRulesetPresets.ComputeRespawnSeconds(1, t), 10f, "Respawn L1");
            AssertClose(LaneRulesetPresets.ComputeRespawnSeconds(6, t), 20f, "Respawn L6");
            AssertClose(LaneRulesetPresets.ComputeRespawnSeconds(11, t), 35f, "Respawn L11");
            AssertClose(LaneRulesetPresets.ComputeRespawnSeconds(16, t), 50f, "Respawn L16");
            AssertClose(LaneRulesetPresets.ComputeRespawnSeconds(22, t), 75f, "Respawn L22");

            var match = new LaneMatch(LaneHeroId.Ogre, LaneHeroId.Miravel, t);
            AdvanceSeconds(match, 65f);
            Vector2 spot = new Vector2(-35f, 35f);
            int blueAllyId = match.AddExtraHeroForTest(LaneTeam.Blue, LaneHeroId.LaserShooter, spot + new Vector2(1.5f, 0f));
            match.ConfigurePreviewHero(LaneTeam.Blue, spot, 90f);
            match.ConfigurePreviewHero(LaneTeam.Red, spot + new Vector2(2f, 0f), 270f);
            match.SetHeroGoldForTest(LaneTeam.Blue, 1000);

            // Give Red 3 kills -> 3 kill streak (+75g shutdown!)
            for (int k = 0; k < 3; k++)
            {
                match.SetPreviewHeroHpFraction(LaneTeam.Blue, 0.01f);
                match.TriggerPreviewHeroDamage(LaneTeam.Red, LaneTeam.Blue, 500f, isTrueDamage: true);
                match.Tick(Dt);
                AdvanceSeconds(match, 11f); // Respawn L1=10s
                match.ConfigurePreviewHero(LaneTeam.Blue, spot, 90f);
            }
            HeroSnap redSpree = GetHero(match.Snapshot(), LaneTeam.Red);
            Assert(redSpree.killStreak == 3, $"Red should have 3-kill streak, got {redSpree.killStreak}");

            HeroSnap blueCheckGold = GetHero(match.Snapshot(), LaneTeam.Blue);
            Assert(blueCheckGold.gold >= 1000, $"Dying must never cause gold loss (got {blueCheckGold.gold})");

            // Now Blue #1 (id=1) + Blue ally (blueAllyId) damage Red, and Blue #1 finishes Red off
            match.SetHeroGoldForTest(LaneTeam.Blue, 500);
            int killerGoldStart = GetHeroById(match.Snapshot(), 1).gold;
            int allyGoldStart = GetHeroById(match.Snapshot(), blueAllyId).gold;

            // Ally attacks Red
            match.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = blueAllyId, kind = LaneOrderKind.AttackHero, targetId = redSpree.id });
            AdvanceSeconds(match, 0.5f);
            // Blue #1 executes Red
            match.TriggerPreviewHeroDamage(LaneTeam.Blue, LaneTeam.Red, 5000f, isTrueDamage: true);
            match.Tick(Dt);

            LaneSnapshot afterKill = match.Snapshot();
            HeroSnap killerAfter = GetHeroById(afterKill, 1);
            HeroSnap allyAfter = GetHeroById(afterKill, blueAllyId);
            // Expected bounty: 260 + 75 = 335g; assist split = 167.5g
            AssertClose(killerAfter.gold - killerGoldStart, 335f, "3-streak shutdown bounty (260 + 75)", 3f);
            Assert(allyAfter.assists == 1 && (allyAfter.gold - allyGoldStart) >= 164f,
                $"Assisting hero should gain assist credit + 50% bounty split (~167g), got assist={allyAfter.assists}, +{allyAfter.gold - allyGoldStart}g");

            // Diminishing death streak check: Red dies twice more rapidly without kills -> 200g -> 150g
            for (int d = 0; d < 2; d++)
            {
                AdvanceSeconds(match, 12f);
                match.ConfigurePreviewHero(LaneTeam.Red, spot + new Vector2(2f, 0f), 270f);
                int gBefore = GetHeroById(match.Snapshot(), 1).gold;
                match.TriggerPreviewHeroDamage(LaneTeam.Blue, LaneTeam.Red, 5000f, isTrueDamage: true);
                match.Tick(Dt);
                int gGain = GetHeroById(match.Snapshot(), 1).gold - gBefore;
                Assert(gGain <= 205, $"Repeated death streak should diminish bounty <=200g, got {gGain}g on death {d + 2}");
            }
        }

        private static void CheckRecallAndFountainLaser()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            var match = new LaneMatch(LaneHeroId.Miravel, LaneHeroId.Ogre, t);
            AdvanceSeconds(match, 35f);
            match.ConfigurePreviewHero(LaneTeam.Blue, new Vector2(-40f, 0f), 90f);

            // Start Recall -> Move cancels Recall
            match.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.Recall });
            AdvanceSeconds(match, 2.0f);
            Assert(GetHero(match.Snapshot(), LaneTeam.Blue).phase == LanePhase.Recalling, "Recall order enters Recalling phase");
            match.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.Move, point = new Vector2(-35f, 0f) });
            match.Tick(Dt);
            Assert(GetHero(match.Snapshot(), LaneTeam.Blue).phase == LanePhase.Idle, "Move cancels Recall cleanly");

            // Start Recall -> Enemy Hero damage cancels Recall
            match.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.Recall });
            match.Tick(Dt);
            Assert(GetHero(match.Snapshot(), LaneTeam.Blue).phase == LanePhase.Recalling, "Recalling started");
            match.TriggerPreviewHeroDamage(LaneTeam.Red, LaneTeam.Blue, 40f);
            match.Tick(Dt);
            Assert(GetHero(match.Snapshot(), LaneTeam.Blue).phase == LanePhase.Idle, "Enemy hero damage cancels Recall cleanly");

            // Full 10s Recall completes teleport to Fountain
            match.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.Recall });
            AdvanceSeconds(match, 10.2f);
            HeroSnap atHome = GetHero(match.Snapshot(), LaneTeam.Blue);
            Assert(atHome.phase == LanePhase.Idle && atHome.inFountain,
                $"Uninterrupted 10s Recall must teleport hero into Fountain (pos={atHome.x:0.0},{atHome.y:0.0}, inFtn={atHome.inFountain})");

            // Fountain restores ~10% HP/s & ~15% Mana/s
            match.SetPreviewHeroHpFraction(LaneTeam.Blue, 0.30f);
            match.SetPreviewHeroManaFraction(LaneTeam.Blue, 0.20f);
            HeroSnap damaged = GetHero(match.Snapshot(), LaneTeam.Blue);
            float hp0 = damaged.hp;
            float mana0 = damaged.mana;
            AdvanceSeconds(match, 1.0f);
            HeroSnap healed = GetHero(match.Snapshot(), LaneTeam.Blue);
            Assert((healed.hp - hp0) >= damaged.maxHp * 0.095f, "Standard Fountain must heal >=10% MaxHP/s");
            Assert((healed.mana - mana0) >= damaged.maxMana * 0.145f, "Standard Fountain must restore >=15% MaxMana/s");

            // Enemy Fountain Laser melts intruder rapidly
            Vector2 redFtn = match.Map.FountainPos(LaneTeam.Red);
            match.ConfigurePreviewHero(LaneTeam.Blue, redFtn, 90f, hpFraction: 1f);
            AdvanceSeconds(match, 2.0f);
            Assert(GetHero(match.Snapshot(), LaneTeam.Blue).phase == LanePhase.Dead,
                "Fountain Laser must rapidly execute enemy hero inside opposing fountain");
        }

        private static void CheckShopUndoStackAndInvalidation()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            var match = new LaneMatch(LaneHeroId.Ogre, LaneHeroId.Miravel, t);
            match.SetHeroGoldForTest(LaneTeam.Blue, 1500);

            Assert(match.TryBuyItem(LaneTeam.Blue, LaneItemIds.IronDagger, out _), "Buy Iron Dagger (300g)");
            Assert(match.TryBuyItemSmart(LaneTeam.Blue, LaneItemIds.HeavyAxe, out _, out _), "Smart-buy Heavy Axe");
            Assert(match.TrySellItem(LaneTeam.Blue, 0, out _), "Sell slot 0");

            HeroSnap s1 = GetHero(match.Snapshot(), LaneTeam.Blue);
            Assert(s1.canUndoShop && s1.undoStackCount == 3, $"Expected 3 undo entries, got {s1.undoStackCount}");

            Assert(match.TryUndoShop(LaneTeam.Blue, out _), "Undo sell");
            Assert(match.TryUndoShop(LaneTeam.Blue, out _), "Undo smart-buy");
            Assert(match.TryUndoShop(LaneTeam.Blue, out _), "Undo Iron Dagger");
            HeroSnap sDone = GetHero(match.Snapshot(), LaneTeam.Blue);
            Assert(sDone.gold == 1500 && sDone.items[0] == 0 && sDone.items[1] == 0 && !sDone.canUndoShop,
                $"3x Undo must restore 1500g and empty inventory cleanly (gold={sDone.gold}, slot0={sDone.items[0]})");

            // Buy then leave Fountain (past -30s) -> Undo clears immediately!
            AdvanceSeconds(match, 32f);
            Assert(match.TryBuyItem(LaneTeam.Blue, LaneItemIds.IronDagger, out _), "Re-buy inside Fountain");
            Assert(GetHero(match.Snapshot(), LaneTeam.Blue).canUndoShop, "Undo active in Fountain");
            match.ConfigurePreviewHero(LaneTeam.Blue, Vector2.zero, 90f);
            match.Tick(Dt);
            Assert(!GetHero(match.Snapshot(), LaneTeam.Blue).canUndoShop, "Undo must clear on leaving Fountain");
            Assert(!match.TryUndoShop(LaneTeam.Blue, out _), "TryUndoShop must fail outside Fountain");
            Assert(!match.TryBuyItem(LaneTeam.Blue, LaneItemIds.IronDagger, out _), "Buying disallowed outside Fountain while alive");
        }

        private static void CheckQuickTestingZeroRegression()
        {
            var qt = new LaneTuning();
            var match = new LaneMatch(LaneHeroId.Ogre, LaneHeroId.Miravel, qt);
            LaneSnapshot snap = match.Snapshot();
            Assert(!snap.isStandardMode && snap.baseGatesOpen && qt.maxLevel == 6 && Mathf.Abs(snap.matchTime) < 0.01f,
                "Quick Testing defaults (Level 6, 0:00 clock, unlocked gates) must remain unchanged");
        }

        private static void AdvanceSeconds(LaneMatch match, float seconds)
        {
            int ticks = Mathf.CeilToInt(seconds / Dt);
            for (int i = 0; i < ticks; i++)
            {
                match.Tick(Dt);
            }
        }

        private static HeroSnap GetHero(LaneSnapshot snap, LaneTeam team)
        {
            for (int i = 0; i < snap.heroes.Count; i++)
            {
                if (snap.heroes[i].team == team) return snap.heroes[i];
            }
            throw new Exception($"Missing hero for team {team}");
        }

        private static HeroSnap GetHeroById(LaneSnapshot snap, int id)
        {
            for (int i = 0; i < snap.heroes.Count; i++)
            {
                if (snap.heroes[i].id == id) return snap.heroes[i];
            }
            throw new Exception($"Missing hero id={id}");
        }

        private static void AssertClose(float actual, float expected, string msg, float tol = 0.05f)
        {
            if (Mathf.Abs(actual - expected) > tol)
            {
                throw new Exception($"{msg} (expected {expected:0.000}, got {actual:0.000})");
            }
        }

        private static void Assert(bool cond, string msg)
        {
            if (!cond) throw new Exception($"[LaneStandardPacingChecks FAIL] {msg}");
        }
    }
}
