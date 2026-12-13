using System;
using System.Collections.Generic;
using Moba.MovementLab;
using UnityEngine;

namespace Moba.LaneSlice
{
    public sealed partial class LaneMatch
    {
        private struct ShopUndoEntry
        {
            public int starterItemId;
            public int[] items;
            public float goldExact;
        }

        private bool baseGatesOpen = true;
        private bool jungleUnlocked = true;
        private bool waveZeroSpawned;
        private bool suppressUndoPush;

        public bool BaseGatesOpen => baseGatesOpen;
        public bool JungleUnlocked => jungleUnlocked;

        private void InitializeOpeningPhase()
        {
            if (tuning.isStandardMode)
            {
                matchTime = -Mathf.Abs(tuning.openingPrepSeconds);
                baseGatesOpen = matchTime >= -Mathf.Abs(tuning.gateOpenSeconds);
                waveZeroSpawned = matchTime >= 0f;
                jungleUnlocked = matchTime >= tuning.jungleFirstSpawnSeconds;
                nextWaveTimer = tuning.waveInterval;
                bannerText = "Opening Prep (-60s) — Pick Starting Loadout";
                bannerTimer = 4.0f;
            }
            else
            {
                matchTime = 0f;
                baseGatesOpen = true;
                waveZeroSpawned = true;
                jungleUnlocked = true;
                nextWaveTimer = tuning.waveFirstSpawnDelay;
            }
        }

        private void TickOpeningPhase()
        {
            if (!tuning.isStandardMode)
            {
                baseGatesOpen = true;
                jungleUnlocked = true;
                return;
            }

            if (!baseGatesOpen && matchTime >= -Mathf.Abs(tuning.gateOpenSeconds))
            {
                baseGatesOpen = true;
                bannerText = "Base Gates Open!";
                bannerTimer = 3.0f;
            }

            if (!waveZeroSpawned && matchTime >= 0f)
            {
                waveZeroSpawned = true;
                nextWaveTimer = tuning.waveInterval;
                waveNumber++;
                SpawnWaveForTeam(LaneTeam.Blue);
                SpawnWaveForTeam(LaneTeam.Red);
                bannerText = "Minions Have Spawned!";
                bannerTimer = 3.2f;
            }

            if (!jungleUnlocked && matchTime >= tuning.jungleFirstSpawnSeconds)
            {
                jungleUnlocked = true;
                bannerText = "Jungle Camps Have Spawned!";
                bannerTimer = 3.0f;
            }
        }

        private void EnforceOpeningGateConstraint(HeroState h)
        {
            if (!tuning.isStandardMode || baseGatesOpen || h.phase == LanePhase.Dead) return;
            Vector2 ftn = map.FountainPos(h.team);
            Vector2 pos = h.motor.Position;
            Vector2 delta = pos - ftn;
            float maxR = Mathf.Max(4f, tuning.baseGateClampRadius);
            if (delta.sqrMagnitude > maxR * maxR)
            {
                Vector2 targetPos = ftn + delta.normalized * (maxR - 0.15f);
                Vector2 safe = map.NearestWalkable(targetPos, BlueMainAlive(), RedMainAlive());
                h.motor = new MovementMotor(safe, h.motor.HeadingDegrees);
                h.prevMotorPos = safe;
            }
        }

        public float GetXpToNext(int level) => LaneRulesetPresets.GetXpToNext(level, tuning);

        private bool CanLevelAbilitySlot(HeroState h, LaneAbilitySlot slot)
        {
            if (h == null || h.skillPoints <= 0) return false;
            int cap = LaneRulesetPresets.MaxAllowedAbilityRank(slot, h.level, tuning);
            switch (slot)
            {
                case LaneAbilitySlot.Q: return h.rankQ < cap;
                case LaneAbilitySlot.W: return h.rankW < cap;
                case LaneAbilitySlot.E: return h.rankE < cap;
                case LaneAbilitySlot.R: return h.rankR < cap;
                default: return false;
            }
        }

        private float ComputeComebackXpMultiplier(HeroState recipient)
        {
            if (recipient == null || !tuning.isStandardMode) return 1f;
            LaneBalanceProfile bp = tuning.balanceProfile;
            if (bp == null || !bp.enableComebackXp) return 1f;
            int enemyCount = 0;
            float enemyLevelSum = 0f;
            for (int i = 0; i < heroes.Count; i++)
            {
                if (heroes[i].team != recipient.team)
                {
                    enemyCount++;
                    enemyLevelSum += heroes[i].level;
                }
            }
            if (enemyCount == 0) return 1f;
            float avgEnemyLvl = enemyLevelSum / enemyCount;
            int gap = Mathf.FloorToInt(avgEnemyLvl) - recipient.level;
            if (gap < bp.comebackXpLevelGapMin) return 1f;
            float bonus = (gap - bp.comebackXpLevelGapMin + 1) * bp.comebackXpPerLevelBonus;
            return 1f + Mathf.Min(bp.comebackXpMaxBonus, Mathf.Max(0f, bonus));
        }

        private void AwardProximitySharedXp(LaneTeam deadTeam, Vector2 deathPos, float baseXp, int killerHeroId)
        {
            if (baseXp <= 0f) return;
            var recipients = new List<HeroState>(6);
            for (int i = 0; i < heroes.Count; i++)
            {
                HeroState h = heroes[i];
                if (h.team == deadTeam || h.phase == LanePhase.Dead) continue;
                bool inRange = Vector2.Distance(h.motor.Position, deathPos) <= tuning.minionXpRadius;
                if (h.id == killerHeroId || inRange)
                {
                    recipients.Add(h);
                }
            }
            if (recipients.Count == 0) return;

            float mult = tuning.isStandardMode
                ? LaneRulesetPresets.StandardXpShareMultipliers[Mathf.Clamp(recipients.Count - 1, 0, LaneRulesetPresets.StandardXpShareMultipliers.Length - 1)]
                : 1.0f;
            float eachXp = baseXp * mult;
            for (int i = 0; i < recipients.Count; i++)
            {
                GrantHeroXp(recipients[i], eachXp * ComputeComebackXpMultiplier(recipients[i]));
            }
        }

        private void OnHeroTakedownParticipant(HeroState participant, HeroState victim, bool isKill)
        {
            if (participant == null) return;
            if (participant.heroId == LaneHeroId.Miravel)
            {
                participant.takedownHealBonus += tuning.luisTakedownHealPowerGain;
                RecalcHeroStats(participant, preserveHpRatio: true);
            }
            else if (participant.heroId == LaneHeroId.AllPassive && participant.phase != LanePhase.Dead && participant.rankR > 0)
            {
                float rDur = tuning.allPassiveRDurationFormula.Evaluate(participant.rankR, participant.intelligence);
                participant.passiveRBuffTimer = rDur;
                PushEvent(LaneEventKind.PassiveBuffActivate, participant.team, participant.motor.Position, Vector2.up, 1.4f, rDur, "R PASSIVE +AD!");
                EvaluateAllPassiveAwakeningImmediate(participant);
                RecalcHeroStats(participant, preserveHpRatio: true);
            }
        }

        private void RecordEnemyHeroDamage(HeroState victim, int attackerHeroId, LaneTeam attackerTeam)
        {
            if (victim == null || attackerHeroId <= 0 || attackerTeam == victim.team) return;
            victim.recentEnemyDamagers[attackerHeroId] = matchTime;
        }

        private void AwardKillAndAssistBounties(HeroState victim, HeroState directKiller)
        {
            if (!tuning.isStandardMode)
            {
                HeroState killer = directKiller != null && directKiller.team != victim.team
                    ? directKiller
                    : GetEnemyHero(victim.team);
                bool creditedKiller = killer != null &&
                    (directKiller != null && directKiller.id == killer.id ||
                     Vector2.Distance(killer.motor.Position, victim.motor.Position) <= 13f);
                if (creditedKiller)
                {
                    killer.kills++;
                    killer.telemetry.kills = killer.kills;
                    AddGold(killer, tuning.heroKillGold);
                    GrantHeroXp(killer, tuning.heroKillXp);
                    OnHeroTakedownParticipant(killer, victim, isKill: true);
                }
                foreach (var kv in victim.recentEnemyDamagers)
                {
                    if (matchTime - kv.Value > tuning.assistWindowSeconds) continue;
                    if (creditedKiller && killer != null && kv.Key == killer.id) continue;
                    HeroState a = FindHeroById(kv.Key);
                    if (a != null && a.team != victim.team)
                    {
                        a.assists++;
                        a.telemetry.assists = a.assists;
                        OnHeroTakedownParticipant(a, victim, isKill: false);
                    }
                }
                string legacyName = killer != null ? LaneNames.ShortName(killer.heroId) : "Tower";
                string legacyMsg = $"{legacyName} SLAIN {LaneNames.ShortName(victim.heroId)}!";
                bannerText = legacyMsg;
                bannerTimer = 3.2f;
                PushEvent(LaneEventKind.KillBanner, killer != null ? killer.team : (victim.team == LaneTeam.Blue ? LaneTeam.Red : LaneTeam.Blue),
                    victim.motor.Position, Vector2.up, 1.5f, 0f, legacyMsg);
                return;
            }

            // Standard mode: shutdowns, diminishing death streak bounties, 50% assist split, zero gold loss
            int priorVictimStreak = victim.killStreak;
            int priorVictimDeathStreak = victim.deathStreak;
            victim.killStreak = 0;
            victim.deathStreak++;

            float baseScale = tuning.baseKillGold / 260f;
            float[] dimTable = { 260f, 200f, 150f, 110f, 80f };
            float dimGold = dimTable[Mathf.Clamp(priorVictimDeathStreak, 0, dimTable.Length - 1)] * baseScale;
            float shutdownGold = priorVictimStreak >= 3
                ? Mathf.Min(tuning.shutdownMaxBonus, (priorVictimStreak - 2) * tuning.shutdownStepGold)
                : 0f;
            float killBounty = dimGold + shutdownGold;
            float killXp = tuning.heroKillXp * (1f + 0.08f * Mathf.Max(0, victim.level - 1));

            // Find most recent hero attacker if victim died to tower/minion shortly after hero hit
            HeroState resolvedKiller = directKiller != null && directKiller.team != victim.team ? directKiller : null;
            if (resolvedKiller == null)
            {
                float newestTs = float.NegativeInfinity;
                foreach (var kv in victim.recentEnemyDamagers)
                {
                    if (matchTime - kv.Value <= tuning.assistWindowSeconds && kv.Value > newestTs)
                    {
                        HeroState cand = FindHeroById(kv.Key);
                        if (cand != null && cand.team != victim.team)
                        {
                            newestTs = kv.Value;
                            resolvedKiller = cand;
                        }
                    }
                }
            }

            if (resolvedKiller != null)
            {
                resolvedKiller.kills++;
                resolvedKiller.telemetry.kills = resolvedKiller.kills;
                resolvedKiller.killStreak++;
                resolvedKiller.deathStreak = 0;
                AddGold(resolvedKiller, killBounty);
                GrantHeroXp(resolvedKiller, killXp * ComputeComebackXpMultiplier(resolvedKiller));
                OnHeroTakedownParticipant(resolvedKiller, victim, isKill: true);
            }

            // Assist pool split across other opposing heroes who damaged/CC'd victim OR recently healed/assisted the killer/assisters
            var assisterIds = new HashSet<int>();
            var assisters = new List<HeroState>(5);
            foreach (var kv in victim.recentEnemyDamagers)
            {
                if (matchTime - kv.Value > tuning.assistWindowSeconds) continue;
                if (resolvedKiller != null && kv.Key == resolvedKiller.id) continue;
                HeroState a = FindHeroById(kv.Key);
                if (a != null && a.team != victim.team && assisterIds.Add(a.id))
                {
                    assisters.Add(a);
                }
            }
            if (resolvedKiller != null)
            {
                foreach (var kv in resolvedKiller.recentAlliedHelpers)
                {
                    if (matchTime - kv.Value > tuning.assistWindowSeconds) continue;
                    if (kv.Key == resolvedKiller.id) continue;
                    HeroState a = FindHeroById(kv.Key);
                    if (a != null && a.team == resolvedKiller.team && assisterIds.Add(a.id))
                    {
                        assisters.Add(a);
                    }
                }
            }
            if (assisters.Count > 0)
            {
                float assistGoldEach = (killBounty * tuning.assistPoolRatio) / assisters.Count;
                float assistXpEach = (killXp * tuning.assistPoolRatio) / assisters.Count;
                for (int i = 0; i < assisters.Count; i++)
                {
                    assisters[i].assists++;
                    assisters[i].telemetry.assists = assisters[i].assists;
                    AddGold(assisters[i], assistGoldEach);
                    GrantHeroXp(assisters[i], assistXpEach * ComputeComebackXpMultiplier(assisters[i]));
                    OnHeroTakedownParticipant(assisters[i], victim, isKill: false);
                }
            }
            victim.recentEnemyDamagers.Clear();

            string killerLabel = resolvedKiller != null ? LaneNames.ShortName(resolvedKiller.heroId) : "Tower";
            string shutdownTag = shutdownGold > 0f ? $" (+{Mathf.RoundToInt(shutdownGold)}g SHUTDOWN)" : string.Empty;
            string msg = $"{killerLabel} SLAIN {LaneNames.ShortName(victim.heroId)}!{shutdownTag}";
            bannerText = msg;
            bannerTimer = 3.2f;
            PushEvent(LaneEventKind.KillBanner, resolvedKiller != null ? resolvedKiller.team : (victim.team == LaneTeam.Blue ? LaneTeam.Red : LaneTeam.Blue),
                victim.motor.Position, Vector2.up, 1.5f, 0f, msg);
        }

        private bool TryStartRecall(HeroState h)
        {
            if (h == null || h.phase != LanePhase.Idle || h.stunTimer > 0f || h.rootTimer > 0f || h.silenceTimer > 0f || h.bombWActive || h.bombWJumping)
            {
                return false;
            }
            ClearAttackAndRoute(h);
            h.phase = LanePhase.Recalling;
            h.activeSlot = LaneAbilitySlot.None;
            h.phaseDuration = Mathf.Max(0.5f, tuning.recallChannelSeconds);
            h.phaseTimer = h.phaseDuration;
            return true;
        }

        private void CancelRecall(HeroState h)
        {
            if (h != null && h.phase == LanePhase.Recalling)
            {
                h.phase = LanePhase.Idle;
                h.activeSlot = LaneAbilitySlot.None;
                h.phaseTimer = 0f;
                h.phaseDuration = 0f;
                PushEvent(LaneEventKind.RecallInterrupted, h.team, h.motor.Position, Vector2.up, 1.0f, 0f, "INTERRUPTED");
            }
        }

        private void TickRecall(HeroState h, float dt)
        {
            if (h.phase != LanePhase.Recalling) return;
            h.phaseTimer = Mathf.Max(0f, h.phaseTimer - dt);
            if (h.phaseTimer > 0f) return;

            Vector2 home = map.NearestWalkable(map.FountainPos(h.team), BlueMainAlive(), RedMainAlive());
            h.motor = new MovementMotor(home, h.team == LaneTeam.Blue ? 90f : 270f);
            h.prevMotorPos = home;
            h.wasInFountain = true;
            h.phase = LanePhase.Idle;
            h.activeSlot = LaneAbilitySlot.None;
            h.phaseTimer = 0f;
            h.phaseDuration = 0f;
            PushEvent(LaneEventKind.RecallComplete, h.team, home, Vector2.up, 1.8f, 0f, "RECALLED");
        }

        private void TickFountainHealingAndLaser(HeroState h, float dt)
        {
            if (h.phase == LanePhase.Dead) return;

            if (map.IsInFountain(h.team, h.motor.Position))
            {
                float hpPerSec = tuning.isStandardMode ? h.maxHp * tuning.fountainHealPctPerSec : tuning.fountainHealPerSec;
                HealHero(h, hpPerSec * dt, HealSourceKind.Fountain);
            }

            LaneTeam enemyTeam = h.team == LaneTeam.Blue ? LaneTeam.Red : LaneTeam.Blue;
            if (tuning.isStandardMode && map.IsInFountain(enemyTeam, h.motor.Position) && tuning.fountainLaserDps > 0f)
            {
                h.fountainLaserAccum += dt;
                while (h.fountainLaserAccum >= 0.25f && h.phase != LanePhase.Dead)
                {
                    h.fountainLaserAccum -= 0.25f;
                    DealDamageToHero(h, tuning.fountainLaserDps * 0.25f, isMagic: false, isTrueDamage: true,
                        attackerHeroId: 0, attackerTeam: enemyTeam, triggerMiravelWard: false, flags: DamageFlags.None);
                    PushEvent(LaneEventKind.FountainLaser, enemyTeam, h.motor.Position, Vector2.up, 1.3f, 0f, "FOUNTAIN LASER!");
                }
            }
            else
            {
                h.fountainLaserAccum = 0f;
            }
        }

        private void PushShopUndoSnapshot(HeroState h)
        {
            if (h == null || suppressUndoPush) return;
            var snapItems = new int[h.items.Length];
            Array.Copy(h.items, snapItems, h.items.Length);
            h.shopUndoStack.Push(new ShopUndoEntry
            {
                starterItemId = h.starterItemId,
                items = snapItems,
                goldExact = h.goldExact,
            });
        }

        public bool TryUndoShop(LaneTeam team, out string reason) => TryUndoShop(GetHero(team), out reason);

        private bool TryUndoShop(HeroState h, out string reason)
        {
            if (gameOver)
            {
                reason = "Match ended.";
                return false;
            }
            if (h == null || h.shopUndoStack.Count == 0)
            {
                reason = "Nothing to undo.";
                return false;
            }
            bool inFountain = h.phase == LanePhase.Dead || map.IsInFountain(h.team, h.motor.Position);
            if (!inFountain)
            {
                h.shopUndoStack.Clear();
                reason = "Undo unavailable outside Fountain.";
                return false;
            }

            ShopUndoEntry prev = h.shopUndoStack.Peek();
            if (tuning.isStandardMode && baseGatesOpen && prev.starterItemId != h.starterItemId)
            {
                reason = "Starter item became permanent when base gates opened (-30s).";
                return false;
            }
            h.shopUndoStack.Pop();
            h.starterItemId = prev.starterItemId;
            Array.Copy(prev.items, h.items, Mathf.Min(h.items.Length, prev.items.Length));
            h.goldExact = prev.goldExact;
            RecalcHeroStats(h, preserveHpRatio: true);
            PushEvent(LaneEventKind.Purchase, h.team, h.motor.Position, Vector2.up, 1f, 0f, "Undo");
            reason = "Undid last shop transaction (100% refund).";
            return true;
        }

        private void ClearShopUndoIfInvalid(HeroState h)
        {
            if (h == null || h.shopUndoStack.Count == 0 || h.phase == LanePhase.Dead) return;
            bool inFountain = map.IsInFountain(h.team, h.motor.Position);
            bool enteredAction = h.phase != LanePhase.Idle && h.phase != LanePhase.Recalling;
            bool tookHeroDamage = h.lastHeroDamageAge < 0.08f;
            if (!inFountain || enteredAction || tookHeroDamage)
            {
                h.shopUndoStack.Clear();
            }
        }
    }
}
