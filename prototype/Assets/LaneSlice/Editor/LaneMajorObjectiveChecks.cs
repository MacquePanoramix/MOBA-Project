using System;
using UnityEngine;

namespace Moba.LaneSlice
{
    public static class LaneMajorObjectiveChecks
    {
        private const float Dt = 1f / 30f;

        public static void Run()
        {
            CheckUncontestedKillAndCapture();
            CheckOutsidePitLastHitSteal();
            CheckStealWithTeammatesInsideZone();
            CheckBothTeamsPresentFreezesProgress();
            CheckSingleHeroContestsMultipleEnemies1vN();
            CheckNeitherTeamPresentHoldsAndResetsSecure();
            CheckReversalOf99PercentClaim();
            CheckFinalSecuringInterrupted();
            CheckSimultaneousKillingBlowsOnSameTick();
            CheckHeroDeathDuringCapture();
            CheckGlobalTeamRewardOnceAndNonHeroExclusion();
            CheckCorrectRespawnTiming();
            CheckMultiplayerSnapshotSyncAndSize();

            Debug.Log("[LaneMajorObjectiveChecks] All 13 Stage G Section 76 Major Objective & 99% Binary Capture checks passed.");
        }

        private static LaneMatch CreateStandardMatch()
        {
            LaneTuning tuning = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            return new LaneMatch(LaneHeroId.Ogre, LaneHeroId.Miravel, tuning);
        }

        private static MajorObjectiveSnap GetObj(LaneMatch match, MajorObjectiveKind kind)
        {
            LaneSnapshot snap = match.Snapshot();
            for (int i = 0; i < snap.majorObjectives.Count; i++)
            {
                if (snap.majorObjectives[i].kind == kind) return snap.majorObjectives[i];
            }
            throw new Exception($"Missing MajorObjectiveSnap for {kind}");
        }

        private static HeroSnap GetHero(LaneMatch match, int id)
        {
            LaneSnapshot snap = match.Snapshot();
            for (int i = 0; i < snap.heroes.Count; i++)
            {
                if (snap.heroes[i].id == id) return snap.heroes[i];
            }
            throw new Exception($"Missing hero id {id}");
        }

        private static void StepSeconds(LaneMatch match, float seconds)
        {
            int ticks = Mathf.RoundToInt(seconds / Dt);
            for (int i = 0; i < ticks; i++) match.Tick(Dt);
        }

        private static void CheckUncontestedKillAndCapture()
        {
            LaneMatch match = CreateStandardMatch();
            StepSeconds(match, 62f); // reach post-pregame safely
            int bossId = match.ForceSpawnMajorObjectiveForTest(MajorObjectiveKind.Prosperity);
            MajorObjectiveSnap obj = GetObj(match, MajorObjectiveKind.Prosperity);
            var pitCenter = new Vector2(obj.x, obj.y);

            match.TeleportHeroForTest(1, pitCenter);
            HeroSnap hBefore = GetHero(match, 1);

            match.DealDirectMonsterDamageForTest(bossId, 1, 99999f);
            match.Tick(Dt);

            // Stage 3 Kill-vs-Capture separation: Boss Kill immediately grants Gold + XP, Pit opens at 99% for the announced Blessing!
            HeroSnap hAfterKill = GetHero(match, 1);
            Assert(hAfterKill.gold >= hBefore.gold + 390f,
                $"Major objective kill must grant immediate teamwide gold (+400), got {hAfterKill.gold - hBefore.gold}");
            Assert(hAfterKill.level > hBefore.level || hAfterKill.xp > hBefore.xp + 200f,
                "Major objective kill must grant immediate teamwide XP (+480)");

            obj = GetObj(match, MajorObjectiveKind.Prosperity);
            Assert(obj.phase == MajorObjectivePhase.Capturing, "Boss death must open Capturing phase");
            Assert(obj.captureProgress >= 0.985f, $"Blue kill should open at +0.99 claim, got {obj.captureProgress:0.000}");
            int expectedBlessingId = obj.upcomingBlessingId;
            Assert(expectedBlessingId >= 101 && expectedBlessingId <= 114,
                $"Expected valid announced Prosperity blessing id 101..114, got {expectedBlessingId}");

            StepSeconds(match, 1.2f);
            obj = GetObj(match, MajorObjectiveKind.Prosperity);
            Assert(obj.phase == MajorObjectivePhase.Capturing && obj.secureProgress > 0.45f,
                "Before 2.0s uninterrupted hold, objective must still be Securing");

            StepSeconds(match, 1.1f);
            obj = GetObj(match, MajorObjectiveKind.Prosperity);
            Assert(obj.phase == MajorObjectivePhase.Respawning, "After 2.0s uninterrupted hold, objective should complete");
            LaneSnapshot snapCaptured = match.Snapshot();
            HeroSnap hCaptured = GetHero(match, 1);
            Assert(Mathf.Abs(hCaptured.gold - hAfterKill.gold) < 15f,
                "Prosperity capture must grant the Blessing rather than duplicate gold");
            Assert(snapCaptured.blueProsperityBlessings != null && snapCaptured.blueProsperityBlessings.Length == 1 &&
                snapCaptured.blueProsperityBlessings[0] == expectedBlessingId,
                "Prosperity capture must grant the pre-announced permanent team blessing");
        }

        private static void CheckOutsidePitLastHitSteal()
        {
            LaneMatch match = CreateStandardMatch();
            StepSeconds(match, 62f);
            int bossId = match.ForceSpawnMajorObjectiveForTest(MajorObjectiveKind.Prosperity);
            MajorObjectiveSnap obj = GetObj(match, MajorObjectiveKind.Prosperity);
            var pitCenter = new Vector2(obj.x, obj.y);

            // Both teams outside pit; Red snipes last hit from afar
            match.TeleportHeroForTest(1, match.Map.FountainPos(LaneTeam.Blue));
            match.TeleportHeroForTest(2, pitCenter + new Vector2(obj.radius + 3.0f, 0f));
            match.DealDirectMonsterDamageForTest(bossId, 2, 99999f);
            match.Tick(Dt);

            obj = GetObj(match, MajorObjectiveKind.Prosperity);
            Assert(obj.phase == MajorObjectivePhase.Capturing && obj.captureProgress <= -0.985f,
                "Outside last hit must claim -0.99 for Red");

            StepSeconds(match, 3.0f);
            obj = GetObj(match, MajorObjectiveKind.Prosperity);
            Assert(obj.phase == MajorObjectivePhase.Capturing && obj.secureProgress <= 0.01f,
                "Empty zone after outside steal must hold at 99% without auto-completing");

            match.TeleportHeroForTest(2, pitCenter);
            StepSeconds(match, 2.2f);
            obj = GetObj(match, MajorObjectiveKind.Prosperity);
            Assert(obj.phase == MajorObjectivePhase.Respawning && obj.controllingTeam == (int)LaneTeam.Red,
                "Stealer entering pit for 2.0s must complete capture");
        }

        private static void CheckStealWithTeammatesInsideZone()
        {
            LaneMatch match = CreateStandardMatch();
            StepSeconds(match, 62f);
            int bossId = match.ForceSpawnMajorObjectiveForTest(MajorObjectiveKind.Prosperity);
            MajorObjectiveSnap obj = GetObj(match, MajorObjectiveKind.Prosperity);
            var pitCenter = new Vector2(obj.x, obj.y);

            // Red teammate stands inside pit while Red #2 kills from outside
            int redAlly = match.AddExtraHeroForTest(LaneTeam.Red, LaneHeroId.LaserShooter, pitCenter);
            Assert(redAlly > 2, "Extra Red ally should be created");
            match.TeleportHeroForTest(1, match.Map.FountainPos(LaneTeam.Blue));
            match.TeleportHeroForTest(2, pitCenter + new Vector2(obj.radius + 3.0f, 0f));

            match.DealDirectMonsterDamageForTest(bossId, 2, 99999f);
            StepSeconds(match, 2.2f);
            obj = GetObj(match, MajorObjectiveKind.Prosperity);
            Assert(obj.phase == MajorObjectivePhase.Respawning && obj.controllingTeam == (int)LaneTeam.Red,
                "Outside last hit with teammate already inside zone must complete in 2.0s");
        }

        private static void CheckBothTeamsPresentFreezesProgress()
        {
            LaneMatch match = CreateStandardMatch();
            StepSeconds(match, 62f);
            int bossId = match.ForceSpawnMajorObjectiveForTest(MajorObjectiveKind.Prosperity);
            MajorObjectiveSnap obj = GetObj(match, MajorObjectiveKind.Prosperity);
            var pitCenter = new Vector2(obj.x, obj.y);

            match.TeleportHeroForTest(1, pitCenter);
            match.TeleportHeroForTest(2, pitCenter + Vector2.right * 1.5f);
            match.DealDirectMonsterDamageForTest(bossId, 1, 99999f);
            StepSeconds(match, 5.0f);

            obj = GetObj(match, MajorObjectiveKind.Prosperity);
            Assert(obj.phase == MajorObjectivePhase.Capturing && obj.contested,
                "1v1 presence inside zone must produce binary contested state");
            Assert(Mathf.Abs(obj.captureProgress - 0.99f) < 0.01f && obj.secureProgress < 0.01f,
                "Contested progress must stay completely frozen at 0.99 with 0 secureProgress");
        }

        private static void CheckSingleHeroContestsMultipleEnemies1vN()
        {
            LaneMatch match = CreateStandardMatch();
            StepSeconds(match, 62f);
            int bossId = match.ForceSpawnMajorObjectiveForTest(MajorObjectiveKind.Prosperity);
            MajorObjectiveSnap obj = GetObj(match, MajorObjectiveKind.Prosperity);
            var pitCenter = new Vector2(obj.x, obj.y);

            // 3 Blue heroes vs 1 Red hero!
            match.TeleportHeroForTest(1, pitCenter);
            match.AddExtraHeroForTest(LaneTeam.Blue, LaneHeroId.Miravel, pitCenter + Vector2.up * 1.5f);
            match.AddExtraHeroForTest(LaneTeam.Blue, LaneHeroId.Swordsman, pitCenter + Vector2.down * 1.5f);
            match.TeleportHeroForTest(2, pitCenter + Vector2.right * 1.5f);

            match.DealDirectMonsterDamageForTest(bossId, 1, 99999f);
            StepSeconds(match, 6.0f);

            obj = GetObj(match, MajorObjectiveKind.Prosperity);
            Assert(obj.phase == MajorObjectivePhase.Capturing && obj.contested,
                "3v1 presence must STILL produce binary contested freeze (numerical superiority does not override)");
            Assert(Mathf.Abs(obj.captureProgress - 0.99f) < 0.01f && obj.secureProgress < 0.01f,
                "3v1 contested progress must remain frozen");
        }

        private static void CheckNeitherTeamPresentHoldsAndResetsSecure()
        {
            LaneMatch match = CreateStandardMatch();
            StepSeconds(match, 62f);
            int bossId = match.ForceSpawnMajorObjectiveForTest(MajorObjectiveKind.Prosperity);
            MajorObjectiveSnap obj = GetObj(match, MajorObjectiveKind.Prosperity);
            var pitCenter = new Vector2(obj.x, obj.y);

            match.TeleportHeroForTest(1, pitCenter);
            match.TeleportHeroForTest(2, match.Map.FountainPos(LaneTeam.Red));
            match.DealDirectMonsterDamageForTest(bossId, 1, 99999f);
            StepSeconds(match, 1.2f);
            obj = GetObj(match, MajorObjectiveKind.Prosperity);
            Assert(obj.secureProgress > 0.5f, "Blue must reach >50% secure progress before vacating");

            // Blue exits pit
            match.TeleportHeroForTest(1, pitCenter + new Vector2(obj.radius + 4f, 0f));
            StepSeconds(match, 5.0f);

            obj = GetObj(match, MajorObjectiveKind.Prosperity);
            Assert(obj.phase == MajorObjectivePhase.Capturing && Mathf.Abs(obj.captureProgress - 0.99f) < 0.01f && obj.secureProgress < 0.01f,
                "Empty zone must hold 0.99 claim unchanged and reset partial secureTimer");
        }

        private static void CheckReversalOf99PercentClaim()
        {
            LaneMatch match = CreateStandardMatch();
            StepSeconds(match, 62f);
            int bossId = match.ForceSpawnMajorObjectiveForTest(MajorObjectiveKind.Prosperity);
            MajorObjectiveSnap obj = GetObj(match, MajorObjectiveKind.Prosperity);
            var pitCenter = new Vector2(obj.x, obj.y);

            // Red claims at -0.99, then Blue enters uncontested to reverse across ~18s + 2.0s secure
            match.TeleportHeroForTest(2, match.Map.FountainPos(LaneTeam.Red));
            match.TeleportHeroForTest(1, pitCenter);
            match.DealDirectMonsterDamageForTest(bossId, 2, 99999f);
            match.Tick(Dt);
            Assert(GetObj(match, MajorObjectiveKind.Prosperity).captureProgress <= -0.985f, "Initial claim should be Red -0.99");

            // At t = 9.0s (halfway through 18s reversal), captureProgress should be near 0.0
            StepSeconds(match, 9.0f);
            obj = GetObj(match, MajorObjectiveKind.Prosperity);
            Assert(obj.phase == MajorObjectivePhase.Capturing && Mathf.Abs(obj.captureProgress) < 0.15f,
                $"Mid-reversal progress after 9s should pass near 0, got {obj.captureProgress:0.00}");

            // At t = 18.2s total, reached +0.99 but still needs 2.0s secure
            StepSeconds(match, 9.2f);
            obj = GetObj(match, MajorObjectiveKind.Prosperity);
            Assert(obj.phase == MajorObjectivePhase.Capturing && obj.captureProgress >= 0.98f,
                "At 18.2s claim should reach +0.99 and begin final 2.0s secure");

            StepSeconds(match, 2.2f);
            obj = GetObj(match, MajorObjectiveKind.Prosperity);
            Assert(obj.phase == MajorObjectivePhase.Respawning && obj.controllingTeam == (int)LaneTeam.Blue,
                "Full ~18s reversal + ~2s final secure must award Blue");
        }

        private static void CheckFinalSecuringInterrupted()
        {
            LaneMatch match = CreateStandardMatch();
            StepSeconds(match, 62f);
            int bossId = match.ForceSpawnMajorObjectiveForTest(MajorObjectiveKind.Prosperity);
            MajorObjectiveSnap obj = GetObj(match, MajorObjectiveKind.Prosperity);
            var pitCenter = new Vector2(obj.x, obj.y);

            match.TeleportHeroForTest(1, pitCenter);
            match.TeleportHeroForTest(2, match.Map.FountainPos(LaneTeam.Red));
            match.DealDirectMonsterDamageForTest(bossId, 1, 99999f);
            StepSeconds(match, 1.5f);
            Assert(GetObj(match, MajorObjectiveKind.Prosperity).secureProgress > 0.70f, "Blue must reach ~75% secure");

            // Enemy interrupts for 0.3s
            match.TeleportHeroForTest(2, pitCenter + Vector2.right * 1.5f);
            StepSeconds(match, 0.3f);
            obj = GetObj(match, MajorObjectiveKind.Prosperity);
            Assert(obj.contested && obj.secureProgress < 0.01f, "Enemy interruption must immediately reset secureProgress");

            // Enemy leaves; after 1.5s Blue must STILL be securing (fresh uninterrupted 2.0s required)
            match.TeleportHeroForTest(2, match.Map.FountainPos(LaneTeam.Red));
            StepSeconds(match, 1.5f);
            obj = GetObj(match, MajorObjectiveKind.Prosperity);
            Assert(obj.phase == MajorObjectivePhase.Capturing, "Resuming after interruption must still require full 2.0s");

            StepSeconds(match, 0.7f);
            Assert(GetObj(match, MajorObjectiveKind.Prosperity).phase == MajorObjectivePhase.Respawning,
                "Should complete cleanly after fresh 2.0s uninterrupted");
        }

        private static void CheckSimultaneousKillingBlowsOnSameTick()
        {
            LaneMatch match = CreateStandardMatch();
            StepSeconds(match, 62f);
            int bossId = match.ForceSpawnMajorObjectiveForTest(MajorObjectiveKind.Prosperity);
            MajorObjectiveSnap obj = GetObj(match, MajorObjectiveKind.Prosperity);
            var pitCenter = new Vector2(obj.x, obj.y);

            match.TeleportHeroForTest(1, pitCenter);
            match.TeleportHeroForTest(2, match.Map.FountainPos(LaneTeam.Red));

            // Lower boss HP then apply two simultaneous lethal hits in the exact same tick before Step
            match.DealDirectMonsterDamageForTest(bossId, 1, 99999f);
            match.DealDirectMonsterDamageForTest(bossId, 2, 99999f);
            match.Tick(Dt);

            obj = GetObj(match, MajorObjectiveKind.Prosperity);
            Assert(obj.phase == MajorObjectivePhase.Capturing && obj.lastClaimTeam == (int)LaneTeam.Blue,
                "Simultaneous second hit must be ignored cleanly once boss dies");

            StepSeconds(match, 2.2f);
            Assert(GetHero(match, 1).gold < 2000f, "Must never award duplicate team rewards");
        }

        private static void CheckHeroDeathDuringCapture()
        {
            LaneMatch match = CreateStandardMatch();
            StepSeconds(match, 62f);
            int bossId = match.ForceSpawnMajorObjectiveForTest(MajorObjectiveKind.Prosperity);
            MajorObjectiveSnap obj = GetObj(match, MajorObjectiveKind.Prosperity);
            var pitCenter = new Vector2(obj.x, obj.y);

            match.TeleportHeroForTest(1, pitCenter);
            match.TeleportHeroForTest(2, pitCenter + Vector2.right * 1.5f);
            match.DealDirectMonsterDamageForTest(bossId, 1, 99999f);
            StepSeconds(match, 1.0f);
            Assert(GetObj(match, MajorObjectiveKind.Prosperity).contested, "Must start contested with both alive in pit");

            match.KillHeroForTest(2);
            match.Tick(Dt);
            Assert(!GetObj(match, MajorObjectiveKind.Prosperity).contested, "Dead hero must immediately stop contesting capture");

            StepSeconds(match, 2.2f);
            Assert(GetObj(match, MajorObjectiveKind.Prosperity).phase == MajorObjectivePhase.Respawning,
                "Blue must complete capture once only opposing hero dies");
        }

        private static void CheckGlobalTeamRewardOnceAndNonHeroExclusion()
        {
            LaneMatch match = CreateStandardMatch();
            StepSeconds(match, 62f);
            int distantAlly = match.AddExtraHeroForTest(LaneTeam.Blue, LaneHeroId.Miravel, match.Map.FountainPos(LaneTeam.Blue));
            HeroSnap allyBefore = GetHero(match, distantAlly);

            // Spawn Siege (O1), place Blue Miravel decoy inside O1 pit, kill O1 from outside
            int bossId = match.ForceSpawnMajorObjectiveForTest(MajorObjectiveKind.Siege);
            MajorObjectiveSnap obj = GetObj(match, MajorObjectiveKind.Siege);
            var pitCenter = new Vector2(obj.x, obj.y);

            // Have Red Miravel cast W illusion/decoy into pit while no living heroes inside -> must NOT contest or secure!
            match.TeleportHeroForTest(2, pitCenter + Vector2.right * (obj.radius + 3.0f));
            match.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Red, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.W });
            match.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Red, kind = LaneOrderKind.CastW, point = pitCenter });
            match.TeleportHeroForTest(1, match.Map.FountainPos(LaneTeam.Blue));
            match.DealDirectMonsterDamageForTest(bossId, 2, 99999f);
            StepSeconds(match, 3.0f);

            obj = GetObj(match, MajorObjectiveKind.Siege);
            Assert(obj.phase == MajorObjectivePhase.Capturing && obj.secureProgress < 0.01f,
                "Decoys/summons/minions must NEVER advance objective capture");

            // Now clear Prosperity as Blue while distantAlly sits at Fountain -> ally must get full Prosperity gold/XP once
            int pBoss = match.ForceSpawnMajorObjectiveForTest(MajorObjectiveKind.Prosperity);
            MajorObjectiveSnap pObj = GetObj(match, MajorObjectiveKind.Prosperity);
            var pCenter = new Vector2(pObj.x, pObj.y);
            match.TeleportHeroForTest(1, pCenter);
            match.DealDirectMonsterDamageForTest(pBoss, 1, 99999f);
            StepSeconds(match, 2.2f);

            HeroSnap allyAfter = GetHero(match, distantAlly);
            Assert(allyAfter.gold >= allyBefore.gold + 390f && allyAfter.gold < allyBefore.gold + 460f,
                $"Distant teammate at fountain must receive Prosperity gold exactly once (+400), got {allyAfter.gold - allyBefore.gold}");

            // Now have Blue reverse/capture Siege and verify Siege Buff empowers spawned waves
            match.TeleportHeroForTest(1, pitCenter);
            StepSeconds(match, 21.0f);
            LaneSnapshot snapAfterSiege = match.Snapshot();
            Assert(snapAfterSiege.blueSiegeBuffTimer > 100f,
                $"Blue Siege capture must activate blueSiegeBuffTimer (~180s), got {snapAfterSiege.blueSiegeBuffTimer}");
            bool anySiegeMinion = false;
            for (int i = 0; i < snapAfterSiege.minions.Count; i++)
            {
                if (snapAfterSiege.minions[i].team == LaneTeam.Blue && snapAfterSiege.minions[i].siegeEmpowered)
                {
                    anySiegeMinion = true;
                    break;
                }
            }
            Assert(anySiegeMinion, "Allied minions must become siegeEmpowered after Siege capture");
        }

        private static void CheckCorrectRespawnTiming()
        {
            LaneMatch match = CreateStandardMatch();
            StepSeconds(match, 62f);
            int bossId = match.ForceSpawnMajorObjectiveForTest(MajorObjectiveKind.Prosperity);
            MajorObjectiveSnap obj = GetObj(match, MajorObjectiveKind.Prosperity);
            var pitCenter = new Vector2(obj.x, obj.y);

            match.TeleportHeroForTest(1, pitCenter);
            match.TeleportHeroForTest(2, pitCenter + Vector2.right * 1.5f);
            match.DealDirectMonsterDamageForTest(bossId, 1, 99999f);

            // Contest for 8s: respawnTimer must NOT start ticking while Capturing is unresolved
            StepSeconds(match, 8.0f);
            obj = GetObj(match, MajorObjectiveKind.Prosperity);
            Assert(obj.phase == MajorObjectivePhase.Capturing && obj.respawnTimer <= 0.01f,
                "Respawn timer must not begin while 99% capture remains unresolved");

            // Resolve capture
            match.TeleportHeroForTest(2, match.Map.FountainPos(LaneTeam.Red));
            StepSeconds(match, 2.2f);
            obj = GetObj(match, MajorObjectiveKind.Prosperity);
            Assert(obj.phase == MajorObjectivePhase.Respawning && obj.respawnTimer > 475f && obj.respawnTimer <= 480f,
                $"Respawn timer should start at 480s after capture, got {obj.respawnTimer:0.0}");

            // Advance 470s -> still respawning; advance 12s -> boss respawned!
            StepSeconds(match, 470f);
            Assert(GetObj(match, MajorObjectiveKind.Prosperity).phase == MajorObjectivePhase.Respawning,
                "Boss must not respawn before 480s elapses");
            StepSeconds(match, 12f);
            obj = GetObj(match, MajorObjectiveKind.Prosperity);
            Assert(obj.phase == MajorObjectivePhase.Alive && obj.monsterHp > 2000f,
                "Prosperity boss must respawn cleanly at 480s after capture completed");
        }

        private static void CheckMultiplayerSnapshotSyncAndSize()
        {
            LaneMatch match = CreateStandardMatch();
            StepSeconds(match, 62f);
            int sBoss = match.ForceSpawnMajorObjectiveForTest(MajorObjectiveKind.Siege);
            int pBoss = match.ForceSpawnMajorObjectiveForTest(MajorObjectiveKind.Prosperity);
            MajorObjectiveSnap pObj = GetObj(match, MajorObjectiveKind.Prosperity);

            match.TeleportHeroForTest(1, new Vector2(pObj.x, pObj.y));
            match.TeleportHeroForTest(2, new Vector2(pObj.x + 1.5f, pObj.y));
            match.DealDirectMonsterDamageForTest(pBoss, 1, 99999f);
            match.Tick(Dt);

            LaneSnapshot original = match.Snapshot();
            byte[] encoded = LaneWireCodec.EncodeSnapshot(original);
            Assert(encoded.Length < LaneWireCodec.MaxFrameBytes,
                $"Snapshot byte size ({encoded.Length}) exceeded MaxFrameBytes ({LaneWireCodec.MaxFrameBytes})");

            LaneSnapshot decoded = null;
            LaneWireCodec.Dispatch(encoded, null, null, null, null, s => decoded = s, null);
            Assert(decoded != null && decoded.majorObjectives != null && decoded.majorObjectives.Count == original.majorObjectives.Count,
                "Decoded multiplayer snapshot must preserve majorObjectives list");

            MajorObjectiveSnap dSiege = decoded.majorObjectives.Find(o => o.kind == MajorObjectiveKind.Siege);
            MajorObjectiveSnap dProsp = decoded.majorObjectives.Find(o => o.kind == MajorObjectiveKind.Prosperity);
            Assert(dSiege != null && dSiege.phase == MajorObjectivePhase.Alive && dSiege.monsterId == sBoss,
                "Decoded Siege objective must preserve Alive state and monsterId");
            Assert(dProsp != null && dProsp.phase == MajorObjectivePhase.Capturing && dProsp.contested && Mathf.Abs(dProsp.captureProgress - 0.99f) < 0.01f,
                "Decoded Prosperity objective must preserve contested 99% state across network serialization");
        }

        private static void Assert(bool cond, string msg)
        {
            if (!cond) throw new Exception($"[LaneMajorObjectiveChecks FAIL] {msg}");
        }
    }
}
