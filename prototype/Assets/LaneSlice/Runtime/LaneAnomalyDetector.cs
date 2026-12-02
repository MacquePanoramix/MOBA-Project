using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace Moba.LaneSlice
{
    public enum AnomalyKind : byte
    {
        InvalidNumericState = 0,
        LowLevelLateMatch = 1,
        ProlongedUnexplainedIdle = 2,
        RepeatedFailedMoveOrders = 3,
        NavigationLoop = 4,
        RepeatedIdenticalDeaths = 5,
        UnspentGoldHoarding = 6,
        FailedPurchaseLoop = 7,
        UnusedSkillPoints = 8,
        UnusedAbilities = 9,
        UnusedHeroMechanic = 10,
        StuckPermanentBuff = 11,
        IllegalTerrainPosition = 12,
        IgnoredThreatenedStructure = 13,
        IgnoredExposedCore = 14,
        FailedObjectiveResolution = 15,
        NonFinishingMatch = 16,
        BrokenDamageAttribution = 17,
    }

    public enum AnomalySeverity : byte
    {
        Info = 0,
        Warning = 1,
        Critical = 2,
    }

    [Serializable]
    public sealed class BotTraceEntry
    {
        public float timeSec;
        public int tick;
        public float posX;
        public float posY;
        public float hp;
        public float maxHp;
        public int level;
        public int gold;
        public string goal = string.Empty;
        public float goalScore;
        public string tacticalAction = string.Empty;
        public string orderKind = string.Empty;
    }

    [Serializable]
    public sealed class AnomalyRecord
    {
        public AnomalyKind kind;
        public string kindName = string.Empty;
        public AnomalySeverity severity;
        public string severityName = string.Empty;
        public int matchSeed;
        public float matchTimeSec;
        public int tick;
        public int heroActorId;
        public string heroId = string.Empty;
        public string role = string.Empty;
        public string summary = string.Empty;
        public BotTraceEntry[] recentTrace = Array.Empty<BotTraceEntry>();
    }

    /// <summary>
    /// Deterministic autonomous gameplay QA &amp; anomaly detector for headless and batch matches.
    /// Distinguishes intentional bounded tactical waits from broken freezes, detects nav loops,
    /// economy/skill-point stalls, terrain escapes, ignored exposed structures, and captures a
    /// compact rolling decision ring buffer per actor for replay slicing.
    /// </summary>
    public sealed class LaneMatchAnomalyTracker
    {
        private const int RingCapacity = 60;

        private sealed class HeroMonitorState
        {
            public readonly BotTraceEntry[] ring = new BotTraceEntry[RingCapacity];
            public int ringHead;
            public int ringCount;
            public float lastTraceSampleTime = -999f;
            public string lastGoalRecorded = string.Empty;
            public string lastOrderRecorded = string.Empty;

            public Vector2 lastPos;
            public bool hasLastPos;
            public int prevCs;
            public float prevHeroDmg;
            public int prevDeaths;

            public float unexplainedIdleStreak;
            public float cumulativeUnexplainedIdle;
            public float goldHoardStreak;
            public int prevGold = -1;
            public float skillPointHoldStreak;
            public float outOfBoundsStreak;

            public int failedMoveStreak;
            public float failedMoveWindowTimer;

            // Nav loop / oscillation detection
            public readonly Queue<(float t, Vector2 p)> recentPathSamples = new Queue<(float, Vector2)>(32);
            public Vector2 prevStepDir;
            public Vector2 lastNavSamplePos;
            public bool hasNavSamplePos;
            public int navReversalCount;

            // Repeated identical death locations
            public readonly List<(float t, Vector2 p)> recentDeathSpots = new List<(float, Vector2)>(8);

            // Failed purchase detection (frequent recall without item count change)
            public int prevItemCount;
            public float recallStartedTime = -999f;
            public LanePhase prevPhase = LanePhase.Idle;
            public int emptyRecallStreak;

            // Permanent buff sanity check
            public float highVitalityStreak;
            public float highWandererStreak;
        }

        private readonly int matchSeed;
        private readonly LaneTuning tuning;
        private readonly LaneMap map;
        private readonly Dictionary<int, HeroMonitorState> perHero = new Dictionary<int, HeroMonitorState>(16);
        private readonly HashSet<ulong> emittedDedup = new HashSet<ulong>();
        private readonly List<AnomalyRecord> anomalies = new List<AnomalyRecord>(16);
        private readonly Dictionary<int, LaneBot> botLookupScratch = new Dictionary<int, LaneBot>(16);

        private float blueExposedCoreIgnoredStreak;
        private float redExposedCoreIgnoredStreak;
        private float blueThreatStructIgnoredStreak;
        private float redThreatStructIgnoredStreak;
        private float sampleTimer;

        public IReadOnlyList<AnomalyRecord> Anomalies => anomalies;

        public LaneMatchAnomalyTracker(int matchSeed, LaneTuning tuning, LaneMap map)
        {
            this.matchSeed = matchSeed;
            this.tuning = tuning ?? new LaneTuning();
            this.map = map;
        }

        public void ObserveTick(LaneSnapshot snap, IReadOnlyList<LaneBot> bots, float dt)
        {
            if (snap == null || snap.heroes == null) return;

            botLookupScratch.Clear();
            if (bots != null)
            {
                for (int i = 0; i < bots.Count; i++)
                {
                    LaneBot b = bots[i];
                    if (b != null) botLookupScratch[b.ActorHeroId] = b;
                }
            }

            float t = snap.matchTime;
            bool sampleNavThisTick = false;
            sampleTimer += dt;
            if (sampleTimer >= 0.5f)
            {
                sampleTimer -= 0.5f;
                sampleNavThisTick = true;
            }

            for (int i = 0; i < snap.heroes.Count; i++)
            {
                HeroSnap hs = snap.heroes[i];
                if (hs == null) continue;
                botLookupScratch.TryGetValue(hs.id, out LaneBot bot);

                if (!perHero.TryGetValue(hs.id, out HeroMonitorState st))
                {
                    st = new HeroMonitorState();
                    perHero[hs.id] = st;
                }

                RecordRingSampleIfNeeded(st, hs, bot, snap.tick, t);

                // 1. Invalid numeric state (NaN/Infinity or absurd bounds)
                if (IsInvalidFloat(hs.x) || IsInvalidFloat(hs.y) || IsInvalidFloat(hs.hp) ||
                    IsInvalidFloat(hs.maxHp) || IsInvalidFloat(hs.mana) || IsInvalidFloat(hs.maxMana) ||
                    IsInvalidFloat(hs.attackDamage) || IsInvalidFloat(hs.moveSpeed) ||
                    IsInvalidFloat(hs.totalXpEarned) || hs.maxHp <= 0f || hs.hp > hs.maxHp * 1.10f + 1f)
                {
                    EmitOnce(AnomalyKind.InvalidNumericState, AnomalySeverity.Critical, snap.tick, t, hs, bot,
                        $"Invalid numeric state: hp={hs.hp:0.0}/{hs.maxHp:0.0} pos=({hs.x:0.0},{hs.y:0.0}) ms={hs.moveSpeed:0.00} xp={hs.totalXpEarned:0.0}", st);
                }

                // Track death spot clustering
                if (hs.deaths > st.prevDeaths)
                {
                    st.prevDeaths = hs.deaths;
                    Vector2 dPos = new Vector2(hs.x, hs.y);
                    st.recentDeathSpots.Add((t, dPos));
                    for (int k = st.recentDeathSpots.Count - 1; k >= 0; k--)
                    {
                        if (t - st.recentDeathSpots[k].t > 360f) st.recentDeathSpots.RemoveAt(k);
                    }
                    int cluster = 0;
                    for (int k = 0; k < st.recentDeathSpots.Count; k++)
                    {
                        if (Vector2.Distance(st.recentDeathSpots[k].p, dPos) <= 10f) cluster++;
                    }
                    if (cluster >= 3)
                    {
                        EmitOnce(AnomalyKind.RepeatedIdenticalDeaths, AnomalySeverity.Warning, snap.tick, t, hs, bot,
                            $"Repeated identical deaths ({cluster} within 10u in <=360s near ({dPos.x:0.0},{dPos.y:0.0}))", st);
                    }
                }

                if (hs.phase == LanePhase.Dead)
                {
                    st.hasLastPos = false;
                    st.hasNavSamplePos = false;
                    st.unexplainedIdleStreak = 0f;
                    st.failedMoveStreak = 0;
                    st.recentPathSamples.Clear();
                    st.navReversalCount = 0;
                    st.prevPhase = hs.phase;
                    continue;
                }

                Vector2 pos = new Vector2(hs.x, hs.y);
                float moved = st.hasLastPos ? Vector2.Distance(pos, st.lastPos) : 0f;
                bool activeAction = hs.phase == LanePhase.Windup || hs.phase == LanePhase.Recover ||
                    hs.phase == LanePhase.Casting || hs.phase == LanePhase.Channeling ||
                    hs.phase == LanePhase.Recalling || hs.phase == LanePhase.ExecuteDash ||
                    hs.phase == LanePhase.BarricadeRun || hs.phase == LanePhase.ComboSeq ||
                    hs.bombWJumping || hs.stunTimer > 0f;

                bool didCombatOrFarm = hs.creepScore > st.prevCs || hs.damageDealtToHeroes > st.prevHeroDmg + 0.5f ||
                    (hs.attackTargetKind != 0 && (hs.phase == LanePhase.Windup || hs.phase == LanePhase.Recover));
                st.prevCs = hs.creepScore;
                st.prevHeroDmg = hs.damageDealtToHeroes;

                // 2. Illegal terrain position check
                bool isSpecialMobility = hs.bombWJumping || hs.phase == LanePhase.ExecuteDash || hs.phase == LanePhase.BarricadeRun;
                if (map != null && !isSpecialMobility)
                {
                    bool outsideHardBounds = Mathf.Abs(pos.x) > map.HalfLength + 2.5f || Mathf.Abs(pos.y) > map.HalfWidth + 2.5f;
                    bool invalidWalk = outsideHardBounds ||
                        (map.NavGrid != null ? !map.NavGrid.IsStaticWalkable(pos) : !map.IsWalkable(pos, true, true));
                    if (invalidWalk)
                    {
                        st.outOfBoundsStreak += dt;
                        if (outsideHardBounds || st.outOfBoundsStreak >= 2.0f)
                        {
                            EmitOnce(AnomalyKind.IllegalTerrainPosition, AnomalySeverity.Critical, snap.tick, t, hs, bot,
                                $"Illegal terrain/OOB position at ({pos.x:0.0},{pos.y:0.0}) for {st.outOfBoundsStreak:0.0}s", st);
                        }
                    }
                    else
                    {
                        st.outOfBoundsStreak = 0f;
                    }
                }

                // 3. Prolonged unexplained idle vs bounded tactical wait
                string tact = bot != null && bot.Diagnostics != null ? bot.Diagnostics.tacticalAction : string.Empty;
                bool isIntentionalWait = (string.Equals(tact, "WaitForTiming", StringComparison.Ordinal) ||
                    string.Equals(tact, "AllPassiveStackE", StringComparison.Ordinal) ||
                    string.Equals(tact, "AllPassiveWaitAndStackE", StringComparison.Ordinal)) && st.unexplainedIdleStreak < 4.5f;

                bool stationaryNow = moved < 0.04f && !activeAction && !didCombatOrFarm && t >= 0f;
                if (stationaryNow && !isIntentionalWait)
                {
                    st.unexplainedIdleStreak += dt;
                    st.cumulativeUnexplainedIdle += dt;
                    if (st.unexplainedIdleStreak >= 25f)
                    {
                        EmitOnce(AnomalyKind.ProlongedUnexplainedIdle, AnomalySeverity.Critical, snap.tick, t, hs, bot,
                            $"Prolonged unexplained idle streak={st.unexplainedIdleStreak:0.0}s at ({pos.x:0.0},{pos.y:0.0}), goal={bot?.Diagnostics?.currentGoal}, tact={tact}", st);
                    }
                    else if (st.cumulativeUnexplainedIdle >= 180f)
                    {
                        EmitOnce(AnomalyKind.ProlongedUnexplainedIdle, AnomalySeverity.Warning, snap.tick, t, hs, bot,
                            $"Cumulative unexplained idle={st.cumulativeUnexplainedIdle:0.0}s at t={t:0.0}s", st);
                    }
                }
                else
                {
                    if (!isIntentionalWait) st.unexplainedIdleStreak = 0f;
                    else st.unexplainedIdleStreak += dt * 0.5f; // Bounded waits still age so infinite WaitForTiming gets caught
                }

                // 4. Repeated failed move orders (strictly Idle with no active auto-attack target)
                if (bot != null && (bot.LastOrderIssued == LaneOrderKind.Move || bot.LastOrderIssued == LaneOrderKind.AttackMove) &&
                    hs.phase == LanePhase.Idle && hs.attackTargetKind == 0 &&
                    moved < 0.015f && !activeAction && t >= 0f)
                {
                    st.failedMoveWindowTimer += dt;
                    if (st.failedMoveWindowTimer >= 0.5f)
                    {
                        st.failedMoveWindowTimer -= 0.5f;
                        st.failedMoveStreak++;
                        if (st.failedMoveStreak >= 12)
                        {
                            EmitOnce(AnomalyKind.RepeatedFailedMoveOrders, AnomalySeverity.Warning, snap.tick, t, hs, bot,
                                $"Repeated stalled move/attack-move orders ({st.failedMoveStreak} half-sec checks, <0.25u displacement) at ({pos.x:0.0},{pos.y:0.0})", st);
                        }
                    }
                }
                else if (moved > 0.20f)
                {
                    st.failedMoveStreak = 0;
                    st.failedMoveWindowTimer = 0f;
                }

                // 5. Navigation loop / oscillation check (every 0.5s)
                if (sampleNavThisTick && t >= 0f)
                {
                    if (didCombatOrFarm || activeAction)
                    {
                        st.recentPathSamples.Clear();
                        st.navReversalCount = 0;
                        st.hasNavSamplePos = false;
                        st.prevStepDir = Vector2.zero;
                    }
                    else
                    {
                        st.recentPathSamples.Enqueue((t, pos));
                        while (st.recentPathSamples.Count > 0 && t - st.recentPathSamples.Peek().t > 12f)
                        {
                            st.recentPathSamples.Dequeue();
                        }

                        if (st.hasNavSamplePos)
                        {
                            Vector2 delta = pos - st.lastNavSamplePos;
                            if (delta.sqrMagnitude > 0.04f)
                            {
                                Vector2 stepDir = delta.normalized;
                                if (st.prevStepDir.sqrMagnitude > 0.5f && Vector2.Dot(stepDir, st.prevStepDir) < -0.55f)
                                {
                                    st.navReversalCount++;
                                }
                                st.prevStepDir = stepDir;
                            }
                        }
                        st.lastNavSamplePos = pos;
                        st.hasNavSamplePos = true;

                        if (st.navReversalCount >= 6 && st.recentPathSamples.Count >= 12)
                        {
                            float minX = float.MaxValue, maxX = float.MinValue, minY = float.MaxValue, maxY = float.MinValue;
                            foreach (var s in st.recentPathSamples)
                            {
                                if (s.p.x < minX) minX = s.p.x;
                                if (s.p.x > maxX) maxX = s.p.x;
                                if (s.p.y < minY) minY = s.p.y;
                                if (s.p.y > maxY) maxY = s.p.y;
                            }
                            if ((maxX - minX) <= 6.5f && (maxY - minY) <= 6.5f)
                            {
                                EmitOnce(AnomalyKind.NavigationLoop, AnomalySeverity.Warning, snap.tick, t, hs, bot,
                                    $"Navigation oscillation loop: {st.navReversalCount} reversals inside {maxX - minX:0.0}x{maxY - minY:0.0}u over 12s", st);
                            }
                        }
                    }
                }

                // 6. Gold hoarding & Failed purchase loop
                int itemCount = CountItems(hs);
                bool fullBuild = itemCount >= LaneItems.MaxSlots;
                float hoardThreshold = tuning.isStandardMode ? 2800f : 1800f;
                if (hs.gold >= hoardThreshold && !fullBuild)
                {
                    st.goldHoardStreak += dt;
                    if (st.goldHoardStreak >= 120f)
                    {
                        EmitOnce(AnomalyKind.UnspentGoldHoarding, AnomalySeverity.Warning, snap.tick, t, hs, bot,
                            $"Hoarded {hs.gold}g for {st.goldHoardStreak:0.0}s with only {itemCount}/{LaneItems.MaxSlots} items", st);
                    }
                }
                else
                {
                    st.goldHoardStreak = 0f;
                }

                if (hs.phase == LanePhase.Recalling && st.prevPhase != LanePhase.Recalling)
                {
                    st.recallStartedTime = t;
                }
                if (!fullBuild && hs.inFountain && st.prevPhase != LanePhase.Recalling && t - st.recallStartedTime < 12f && hs.gold >= 900)
                {
                    if (itemCount == st.prevItemCount && st.prevGold == hs.gold)
                    {
                        st.emptyRecallStreak++;
                        if (st.emptyRecallStreak >= 3)
                        {
                            EmitOnce(AnomalyKind.FailedPurchaseLoop, AnomalySeverity.Warning, snap.tick, t, hs, bot,
                                $"Returned to fountain {st.emptyRecallStreak} times with {hs.gold}g without purchasing", st);
                        }
                    }
                    else
                    {
                        st.emptyRecallStreak = 0;
                    }
                    st.recallStartedTime = -999f;
                }
                st.prevItemCount = itemCount;
                st.prevGold = hs.gold;
                st.prevPhase = hs.phase;

                // 7. Unused skill points
                if (hs.skillPoints >= 2 && t >= 15f)
                {
                    st.skillPointHoldStreak += dt;
                    if (st.skillPointHoldStreak >= 45f)
                    {
                        EmitOnce(AnomalyKind.UnusedSkillPoints, AnomalySeverity.Warning, snap.tick, t, hs, bot,
                            $"Held {hs.skillPoints} unused skill points for {st.skillPointHoldStreak:0.0}s (lvl {hs.level})", st);
                    }
                }
                else
                {
                    st.skillPointHoldStreak = 0f;
                }

                // 8. Low level late match
                if (tuning.isStandardMode && t >= 1200f && hs.level <= 6)
                {
                    EmitOnce(AnomalyKind.LowLevelLateMatch, AnomalySeverity.Critical, snap.tick, t, hs, bot,
                        $"Hero only Level {hs.level} at {t / 60f:0.0}m ({t:0.0}s)", st);
                }

                // 9. Stuck buff timer check (temporary camp buffs far above tuned duration)
                float maxExpectedBuff = tuning.buffDurationSeconds + 30f;
                if (hs.vitalityBuffTimer > maxExpectedBuff)
                {
                    st.highVitalityStreak += dt;
                    if (st.highVitalityStreak >= 5f)
                    {
                        EmitOnce(AnomalyKind.StuckPermanentBuff, AnomalySeverity.Warning, snap.tick, t, hs, bot,
                            $"Vitality buff timer unexpectedly high ({hs.vitalityBuffTimer:0.0}s)", st);
                    }
                }
                else st.highVitalityStreak = 0f;

                if (hs.wandererBuffTimer > maxExpectedBuff)
                {
                    st.highWandererStreak += dt;
                    if (st.highWandererStreak >= 5f)
                    {
                        EmitOnce(AnomalyKind.StuckPermanentBuff, AnomalySeverity.Warning, snap.tick, t, hs, bot,
                            $"Wanderer buff timer unexpectedly high ({hs.wandererBuffTimer:0.0}s)", st);
                    }
                }
                else st.highWandererStreak = 0f;

                st.lastPos = pos;
                st.hasLastPos = true;
            }

            // 10. Team structure & Core defense checks
            CheckCoreAndTowerDefense(snap, bots, dt);
        }

        public void FinalizeMatch(MatchSimResult res, LaneSnapshot finalSnap)
        {
            if (res == null) return;
            float t = res.matchDurationSeconds;
            int tick = res.totalTicks;

            if (!res.completedVictory)
            {
                EmitGlobalOnce(AnomalyKind.NonFinishingMatch, AnomalySeverity.Critical, tick, t,
                    $"Match did not reach Core victory within limit (duration={t:0.0}s / {t / 60f:0.0}m, winner={res.winnerName})");
            }

            if (res.heroResults != null && t >= 900f)
            {
                float totalHeroDmg = 0f;
                for (int i = 0; i < res.heroResults.Length; i++)
                {
                    HeroSimResult hr = res.heroResults[i];
                    totalHeroDmg += hr.damageDealtToHeroes;

                    bool isPassiveHero = string.Equals(hr.heroName, "All-Passive", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(hr.heroName, "AllPassive", StringComparison.OrdinalIgnoreCase);
                    bool isBomber = string.Equals(hr.heroName, "Bomb Planter", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(hr.heroName, "BombPlanter", StringComparison.OrdinalIgnoreCase);

                    if (!isPassiveHero && hr.castsQ + hr.castsW + hr.castsE + hr.castsR == 0)
                    {
                        HeroMonitorState st = perHero.TryGetValue(hr.actorHeroId, out HeroMonitorState s) ? s : null;
                        EmitGlobalHeroOnce(AnomalyKind.UnusedAbilities, AnomalySeverity.Critical, tick, t,
                            hr.actorHeroId, hr.heroName, hr.role,
                            $"{hr.heroName} finished {t / 60f:0.0}m match with ZERO ability casts", st);
                    }

                    if (isPassiveHero && hr.allPassiveAwakenings == 0)
                    {
                        HeroMonitorState st = perHero.TryGetValue(hr.actorHeroId, out HeroMonitorState s) ? s : null;
                        EmitGlobalHeroOnce(AnomalyKind.UnusedHeroMechanic, AnomalySeverity.Warning, tick, t,
                            hr.actorHeroId, hr.heroName, hr.role,
                            $"All-Passive Hero recorded 0 Awakenings in {t / 60f:0.0}m match", st);
                    }

                    if (isBomber && hr.bombsPlanted == 0)
                    {
                        HeroMonitorState st = perHero.TryGetValue(hr.actorHeroId, out HeroMonitorState s) ? s : null;
                        EmitGlobalHeroOnce(AnomalyKind.UnusedHeroMechanic, AnomalySeverity.Warning, tick, t,
                            hr.actorHeroId, hr.heroName, hr.role,
                            $"Bomb Planter planted 0 bombs in {t / 60f:0.0}m match", st);
                    }
                }

                if (res.blueKills + res.redKills >= 4 && (IsInvalidFloat(totalHeroDmg) || totalHeroDmg <= 1f))
                {
                    EmitGlobalOnce(AnomalyKind.BrokenDamageAttribution, AnomalySeverity.Critical, tick, t,
                        $"Match has {res.blueKills + res.redKills} kills but total damageDealtToHeroes={totalHeroDmg:0.0}");
                }
            }

            if (finalSnap != null && finalSnap.majorObjectives != null)
            {
                for (int i = 0; i < finalSnap.majorObjectives.Count; i++)
                {
                    MajorObjectiveSnap mo = finalSnap.majorObjectives[i];
                    if (mo == null) continue;
                    if (IsInvalidFloat(mo.captureProgress) || Mathf.Abs(mo.captureProgress) > 1.35f ||
                        (mo.phase == MajorObjectivePhase.Capturing && mo.monsterHp > 1f))
                    {
                        EmitGlobalOnce(AnomalyKind.FailedObjectiveResolution, AnomalySeverity.Critical, tick, t,
                            $"Objective {mo.id} has inconsistent state: phase={mo.phase}, captureProgress={mo.captureProgress:0.00}, monsterHp={mo.monsterHp:0.0}");
                    }
                }
            }
        }

        private void CheckCoreAndTowerDefense(LaneSnapshot snap, IReadOnlyList<LaneBot> bots, float dt)
        {
            if (snap.towers == null) return;
            CheckTeamCoreAndStructs(snap, LaneTeam.Blue, bots, dt, ref blueExposedCoreIgnoredStreak, ref blueThreatStructIgnoredStreak);
            CheckTeamCoreAndStructs(snap, LaneTeam.Red, bots, dt, ref redExposedCoreIgnoredStreak, ref redThreatStructIgnoredStreak);
        }

        private void CheckTeamCoreAndStructs(
            LaneSnapshot snap,
            LaneTeam team,
            IReadOnlyList<LaneBot> bots,
            float dt,
            ref float exposedCoreStreak,
            ref float threatStructStreak)
        {
            TowerSnap core = null;
            TowerSnap threatenedStruct = null;

            for (int i = 0; i < snap.towers.Count; i++)
            {
                TowerSnap tw = snap.towers[i];
                if (tw == null || !tw.alive || tw.team != team) continue;
                if (tw.structureKind == LaneStructureKind.Core) core = tw;
                if (!tw.invulnerable && tw.hp < tw.maxHp * 0.96f)
                {
                    bool enemyNear = HasHostileNear(snap, team, new Vector2(tw.x, tw.y), 14f);
                    if (enemyNear)
                    {
                        if (tw.structureKind == LaneStructureKind.Core)
                        {
                            threatenedStruct = tw;
                        }
                        else if (threatenedStruct == null)
                        {
                            threatenedStruct = tw;
                        }
                    }
                }
            }

            if (core != null && !core.invulnerable && core.hp < core.maxHp * 0.96f)
            {
                Vector2 corePos = new Vector2(core.x, core.y);
                bool hasDefenderNear = HasAliveAllyNear(snap, team, corePos, 35f, out HeroSnap farAliveAlly);
                if (!hasDefenderNear && farAliveAlly != null && HasHostileNear(snap, team, corePos, 18f))
                {
                    exposedCoreStreak += dt;
                    if (exposedCoreStreak >= 18f)
                    {
                        botLookupScratch.TryGetValue(farAliveAlly.id, out LaneBot farBot);
                        perHero.TryGetValue(farAliveAlly.id, out HeroMonitorState st);
                        EmitOnce(AnomalyKind.IgnoredExposedCore, AnomalySeverity.Critical, snap.tick, snap.matchTime,
                            farAliveAlly, farBot,
                            $"{team} Core exposed ({core.hp:0}/{core.maxHp:0}) with zero defenders within 35u for {exposedCoreStreak:0.0}s (alive ally {farAliveAlly.heroId}@{farAliveAlly.id} goal={farBot?.Diagnostics?.currentGoal})",
                            st);
                    }
                }
                else
                {
                    exposedCoreStreak = 0f;
                }
            }
            else
            {
                exposedCoreStreak = 0f;
            }

            if (threatenedStruct != null && threatenedStruct.structureKind != LaneStructureKind.Core && threatenedStruct.hp < threatenedStruct.maxHp * 0.55f)
            {
                Vector2 sPos = new Vector2(threatenedStruct.x, threatenedStruct.y);
                if (!HasAliveAllyNear(snap, team, sPos, 28f, out HeroSnap farAlly))
                {
                    threatStructStreak += dt;
                    if (threatStructStreak >= 25f && farAlly != null)
                    {
                        botLookupScratch.TryGetValue(farAlly.id, out LaneBot farBot);
                        perHero.TryGetValue(farAlly.id, out HeroMonitorState st);
                        EmitOnce(AnomalyKind.IgnoredThreatenedStructure, AnomalySeverity.Warning, snap.tick, snap.matchTime,
                            farAlly, farBot,
                            $"{team} {threatenedStruct.laneId} {threatenedStruct.structureKind} threatened at {threatenedStruct.hp:0}/{threatenedStruct.maxHp:0} with no ally within 28u for {threatStructStreak:0.0}s",
                            st);
                    }
                }
                else
                {
                    threatStructStreak = 0f;
                }
            }
            else
            {
                threatStructStreak = 0f;
            }
        }

        private static bool HasHostileNear(LaneSnapshot snap, LaneTeam defendingTeam, Vector2 center, float radius)
        {
            float rSq = radius * radius;
            for (int i = 0; i < snap.heroes.Count; i++)
            {
                HeroSnap h = snap.heroes[i];
                if (h.team != defendingTeam && h.phase != LanePhase.Dead)
                {
                    float dx = h.x - center.x;
                    float dy = h.y - center.y;
                    if (dx * dx + dy * dy <= rSq) return true;
                }
            }
            if (snap.minions != null)
            {
                for (int i = 0; i < snap.minions.Count; i++)
                {
                    MinionSnap m = snap.minions[i];
                    if (m.team != defendingTeam && m.hp > 0f)
                    {
                        float dx = m.x - center.x;
                        float dy = m.y - center.y;
                        if (dx * dx + dy * dy <= rSq) return true;
                    }
                }
            }
            return false;
        }

        private static bool HasAliveAllyNear(LaneSnapshot snap, LaneTeam team, Vector2 center, float radius, out HeroSnap fallbackFarAlive)
        {
            fallbackFarAlive = null;
            float rSq = radius * radius;
            for (int i = 0; i < snap.heroes.Count; i++)
            {
                HeroSnap h = snap.heroes[i];
                if (h.team == team && h.phase != LanePhase.Dead)
                {
                    float dx = h.x - center.x;
                    float dy = h.y - center.y;
                    if (dx * dx + dy * dy <= rSq) return true;
                    if (fallbackFarAlive == null) fallbackFarAlive = h;
                }
            }
            return false;
        }

        private void RecordRingSampleIfNeeded(HeroMonitorState st, HeroSnap hs, LaneBot bot, int tick, float timeSec)
        {
            string goal = bot != null && bot.Diagnostics != null ? bot.Diagnostics.currentGoal.ToString() : hs.phase.ToString();
            string order = bot != null ? bot.LastOrderIssued.ToString() : "External";
            bool changed = !string.Equals(goal, st.lastGoalRecorded, StringComparison.Ordinal) ||
                           !string.Equals(order, st.lastOrderRecorded, StringComparison.Ordinal);

            if (!changed && timeSec - st.lastTraceSampleTime < 0.5f) return;

            st.lastTraceSampleTime = timeSec;
            st.lastGoalRecorded = goal;
            st.lastOrderRecorded = order;

            st.ring[st.ringHead] = new BotTraceEntry
            {
                timeSec = timeSec,
                tick = tick,
                posX = hs.x,
                posY = hs.y,
                hp = hs.hp,
                maxHp = hs.maxHp,
                level = hs.level,
                gold = hs.gold,
                goal = goal,
                goalScore = bot != null && bot.Diagnostics != null ? bot.Diagnostics.goalScore : 0f,
                tacticalAction = bot != null && bot.Diagnostics != null ? (bot.Diagnostics.tacticalAction ?? string.Empty) : string.Empty,
                orderKind = order,
            };
            st.ringHead = (st.ringHead + 1) % RingCapacity;
            if (st.ringCount < RingCapacity) st.ringCount++;
        }

        private void EmitOnce(
            AnomalyKind kind,
            AnomalySeverity severity,
            int tick,
            float timeSec,
            HeroSnap hs,
            LaneBot bot,
            string summary,
            HeroMonitorState st)
        {
            ulong key = ((ulong)(uint)hs.id << 16) | (uint)kind;
            if (!emittedDedup.Add(key)) return;

            anomalies.Add(new AnomalyRecord
            {
                kind = kind,
                kindName = kind.ToString(),
                severity = severity,
                severityName = severity.ToString(),
                matchSeed = matchSeed,
                matchTimeSec = timeSec,
                tick = tick,
                heroActorId = hs.id,
                heroId = hs.heroId.ToString(),
                role = bot != null ? BotRoleUtil.ShortLabel(bot.Role) : hs.team.ToString(),
                summary = summary,
                recentTrace = SnapshotRing(st),
            });
        }

        private void EmitGlobalHeroOnce(
            AnomalyKind kind,
            AnomalySeverity severity,
            int tick,
            float timeSec,
            int actorHeroId,
            string heroName,
            string role,
            string summary,
            HeroMonitorState st)
        {
            ulong key = ((ulong)(uint)actorHeroId << 16) | (uint)kind;
            if (!emittedDedup.Add(key)) return;

            anomalies.Add(new AnomalyRecord
            {
                kind = kind,
                kindName = kind.ToString(),
                severity = severity,
                severityName = severity.ToString(),
                matchSeed = matchSeed,
                matchTimeSec = timeSec,
                tick = tick,
                heroActorId = actorHeroId,
                heroId = heroName ?? string.Empty,
                role = role ?? string.Empty,
                summary = summary,
                recentTrace = SnapshotRing(st),
            });
        }

        private void EmitGlobalOnce(AnomalyKind kind, AnomalySeverity severity, int tick, float timeSec, string summary)
        {
            ulong key = (0xFFFFul << 16) | (uint)kind;
            if (!emittedDedup.Add(key)) return;

            anomalies.Add(new AnomalyRecord
            {
                kind = kind,
                kindName = kind.ToString(),
                severity = severity,
                severityName = severity.ToString(),
                matchSeed = matchSeed,
                matchTimeSec = timeSec,
                tick = tick,
                heroActorId = 0,
                heroId = "Match",
                role = "Global",
                summary = summary,
                recentTrace = Array.Empty<BotTraceEntry>(),
            });
        }

        private static BotTraceEntry[] SnapshotRing(HeroMonitorState st)
        {
            if (st == null || st.ringCount == 0) return Array.Empty<BotTraceEntry>();
            var arr = new BotTraceEntry[st.ringCount];
            int start = (st.ringHead - st.ringCount + RingCapacity) % RingCapacity;
            for (int i = 0; i < st.ringCount; i++)
            {
                arr[i] = st.ring[(start + i) % RingCapacity];
            }
            return arr;
        }

        private static int CountItems(HeroSnap hs)
        {
            if (hs.items == null) return 0;
            int c = 0;
            for (int i = 0; i < hs.items.Length; i++)
            {
                if (hs.items[i] > 0) c++;
            }
            return c;
        }

        private static bool IsInvalidFloat(float v) => float.IsNaN(v) || float.IsInfinity(v);

        public static string FormatTraceText(IReadOnlyList<BotTraceEntry> trace)
        {
            if (trace == null || trace.Count == 0) return "(empty trace)";
            CultureInfo inv = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            for (int i = 0; i < trace.Count; i++)
            {
                BotTraceEntry e = trace[i];
                sb.AppendLine(
                    $"t={e.timeSec.ToString("0.00", inv)}s tick={e.tick} pos=({e.posX.ToString("0.0", inv)},{e.posY.ToString("0.0", inv)}) " +
                    $"hp={e.hp.ToString("0", inv)}/{e.maxHp.ToString("0", inv)} L{e.level} g={e.gold} " +
                    $"goal={e.goal}({e.goalScore.ToString("0.00", inv)}) tact={e.tacticalAction} order={e.orderKind}");
            }
            return sb.ToString();
        }
    }
}
