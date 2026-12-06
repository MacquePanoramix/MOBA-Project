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
        StuckMinionCluster = 18,
        FailedLaneProgression = 19,
        InvalidMinionOrMonsterState = 20,
        InvalidProjectileBehavior = 21,
        InvalidStructureTargeting = 22,
        UnexpectedEntityAccumulation = 23,
        InvalidSummonOrObstacleState = 24,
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
            public Vector2 failedMoveAnchorPos;
            public bool hasFailedMoveAnchor;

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

        private struct UnitMoveWatch
        {
            public Vector2 anchor;
            public float stuckSec;
            public float unwalkableSec;
            public int lastTickSeen;
        }

        private struct ProjWatch
        {
            public Vector2 lastPos;
            public float firstSeenTime;
            public float stationarySec;
            public int lastTickSeen;
        }

        private readonly Dictionary<int, UnitMoveWatch> minionWatch = new Dictionary<int, UnitMoveWatch>(64);
        private readonly Dictionary<int, float> monsterWallWatch = new Dictionary<int, float>(32);
        private readonly Dictionary<int, ProjWatch> projWatch = new Dictionary<int, ProjWatch>(64);
        private readonly Dictionary<int, float> towerTargetWatch = new Dictionary<int, float>(32);
        private readonly Dictionary<int, float> laneClusterStallSec = new Dictionary<int, float>(8);
        private readonly List<int> pruneKeyScratch = new List<int>(64);
        private readonly Dictionary<int, HeroSnap> heroByIdScratch = new Dictionary<int, HeroSnap>(16);
        private readonly Dictionary<int, MinionSnap> minionByIdScratch = new Dictionary<int, MinionSnap>(96);
        private readonly Dictionary<int, IllusionSnap> illusionByIdScratch = new Dictionary<int, IllusionSnap>(16);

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
                    st.failedMoveWindowTimer = 0f;
                    st.hasFailedMoveAnchor = false;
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

                bool recoveringInFountain = IsRecoveringInFountain(hs);
                bool capturingObjective = IsActivelyCapturingObjective(snap, pos, bot);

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

                // 3. Prolonged unexplained idle vs bounded tactical wait & legitimate recovery/objective capture
                string tact = bot != null && bot.Diagnostics != null ? bot.Diagnostics.tacticalAction : string.Empty;
                bool isIntentionalWait = (string.Equals(tact, "WaitForTiming", StringComparison.Ordinal) ||
                    string.Equals(tact, "AllPassiveStackE", StringComparison.Ordinal) ||
                    string.Equals(tact, "AllPassiveWaitAndStackE", StringComparison.Ordinal)) && st.unexplainedIdleStreak < 4.5f;

                bool stationaryNow = moved < 0.04f && !activeAction && !didCombatOrFarm &&
                    !recoveringInFountain && !capturingObjective && t >= 0f;
                if (stationaryNow && !isIntentionalWait)
                {
                    st.unexplainedIdleStreak += dt;
                    if (st.unexplainedIdleStreak >= 3.0f)
                    {
                        st.cumulativeUnexplainedIdle += dt;
                    }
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
                    if (recoveringInFountain || capturingObjective || !isIntentionalWait) st.unexplainedIdleStreak = 0f;
                    else st.unexplainedIdleStreak += dt * 0.5f; // Bounded waits still age so infinite WaitForTiming gets caught
                }

                // 4. Repeated failed move orders (anchor-distance reset works accurately at 2.40 u/s)
                if (st.hasFailedMoveAnchor && Vector2.Distance(pos, st.failedMoveAnchorPos) >= 0.85f)
                {
                    st.failedMoveStreak = 0;
                    st.failedMoveWindowTimer = 0f;
                    st.hasFailedMoveAnchor = false;
                }

                bool moveCommandActive = bot != null &&
                    (bot.LastOrderIssued == LaneOrderKind.Move || bot.LastOrderIssued == LaneOrderKind.AttackMove);
                if (moveCommandActive && hs.phase == LanePhase.Idle && hs.attackTargetKind == 0 &&
                    !activeAction && !didCombatOrFarm && !recoveringInFountain && !capturingObjective && t >= 0f)
                {
                    if (!st.hasFailedMoveAnchor)
                    {
                        st.failedMoveAnchorPos = pos;
                        st.hasFailedMoveAnchor = true;
                    }
                    if (Vector2.Distance(pos, st.failedMoveAnchorPos) < 0.85f)
                    {
                        st.failedMoveWindowTimer += dt;
                        if (st.failedMoveWindowTimer >= 0.5f)
                        {
                            st.failedMoveWindowTimer -= 0.5f;
                            st.failedMoveStreak++;
                            if (st.failedMoveStreak >= 12)
                            {
                                EmitOnce(AnomalyKind.RepeatedFailedMoveOrders, AnomalySeverity.Warning, snap.tick, t, hs, bot,
                                    $"Repeated stalled move/attack-move orders ({st.failedMoveStreak} half-sec checks, <0.85u from anchor) at ({pos.x:0.0},{pos.y:0.0})", st);
                            }
                        }
                    }
                }
                else if (recoveringInFountain || capturingObjective || didCombatOrFarm || !moveCommandActive)
                {
                    st.failedMoveStreak = 0;
                    st.failedMoveWindowTimer = 0f;
                    st.hasFailedMoveAnchor = false;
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

            // 11. Whole-battlefield entity QA (minions, monsters, projectiles, towers, summons, obstacles, counts)
            CheckBattlefieldEntities(snap, dt, sampleNavThisTick);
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

        private static bool IsRecoveringInFountain(HeroSnap hs)
        {
            if (hs == null || !hs.inFountain) return false;
            float hpPct = hs.maxHp > 0f ? hs.hp / hs.maxHp : 1f;
            if (hpPct < 0.92f) return true;
            if (hs.resourceKind == HeroResourceKind.Mana && hs.maxMana > 0f && hs.mana / hs.maxMana < 0.92f) return true;
            return false;
        }

        private static bool IsActivelyCapturingObjective(LaneSnapshot snap, Vector2 pos, LaneBot bot)
        {
            if (snap == null || snap.majorObjectives == null) return false;
            bool contestingGoal = bot != null && bot.Diagnostics != null &&
                bot.Diagnostics.currentGoal == BotMacroGoalKind.ContestObjective;
            for (int i = 0; i < snap.majorObjectives.Count; i++)
            {
                MajorObjectiveSnap mo = snap.majorObjectives[i];
                if (mo == null) continue;
                bool activePhase = mo.phase == MajorObjectivePhase.Capturing ||
                    (contestingGoal && mo.phase == MajorObjectivePhase.Alive);
                if (!activePhase) continue;
                float rad = Mathf.Max(4.5f, mo.radius + 1.5f);
                float dx = pos.x - mo.x;
                float dy = pos.y - mo.y;
                if (dx * dx + dy * dy <= rad * rad) return true;
            }
            return false;
        }

        private void CheckBattlefieldEntities(LaneSnapshot snap, float dt, bool pruneNow)
        {
            float t = snap.matchTime;
            int tick = snap.tick;

            heroByIdScratch.Clear();
            for (int i = 0; i < snap.heroes.Count; i++)
            {
                HeroSnap h = snap.heroes[i];
                if (h != null) heroByIdScratch[h.id] = h;
            }

            minionByIdScratch.Clear();
            if (snap.minions != null)
            {
                for (int i = 0; i < snap.minions.Count; i++)
                {
                    MinionSnap m = snap.minions[i];
                    if (m != null) minionByIdScratch[m.id] = m;
                }
            }

            illusionByIdScratch.Clear();
            if (snap.illusions != null)
            {
                for (int i = 0; i < snap.illusions.Count; i++)
                {
                    IllusionSnap il = snap.illusions[i];
                    if (il != null) illusionByIdScratch[il.id] = il;
                }
            }

            // A. Unexpected entity accumulation guard
            int mCnt = snap.minions != null ? snap.minions.Count : 0;
            int pCnt = snap.projectiles != null ? snap.projectiles.Count : 0;
            int iCnt = snap.illusions != null ? snap.illusions.Count : 0;
            int wCnt = snap.wards != null ? snap.wards.Count : 0;
            int bCnt = snap.barricades != null ? snap.barricades.Count : 0;
            int bombCnt = snap.bombs != null ? snap.bombs.Count : 0;
            if (mCnt > 120 || pCnt > 160 || iCnt > 24 || wCnt > 60 || bCnt > 24 || bombCnt > 60)
            {
                EmitGlobalOnce(AnomalyKind.UnexpectedEntityAccumulation, AnomalySeverity.Critical, tick, t,
                    $"Unexpected entity accumulation: minions={mCnt} proj={pCnt} ill={iCnt} wards={wCnt} bar={bCnt} bombs={bombCnt}");
            }

            // B. Minion state, stuck-cluster & lane progression checks
            if (snap.minions != null)
            {
                int[] laneCounts = new int[6];
                float[] minXs = { float.MaxValue, float.MaxValue, float.MaxValue, float.MaxValue, float.MaxValue, float.MaxValue };
                float[] maxXs = { float.MinValue, float.MinValue, float.MinValue, float.MinValue, float.MinValue, float.MinValue };
                float[] minYs = { float.MaxValue, float.MaxValue, float.MaxValue, float.MaxValue, float.MaxValue, float.MaxValue };
                float[] maxYs = { float.MinValue, float.MinValue, float.MinValue, float.MinValue, float.MinValue, float.MinValue };

                for (int i = 0; i < snap.minions.Count; i++)
                {
                    MinionSnap m = snap.minions[i];
                    if (m == null) continue;
                    Vector2 mp = new Vector2(m.x, m.y);
                    bool badNums = IsInvalidFloat(m.x) || IsInvalidFloat(m.y) || IsInvalidFloat(m.hp) || IsInvalidFloat(m.maxHp) || m.hp <= 0f;
                    bool oob = map != null && (Mathf.Abs(mp.x) > map.HalfLength + 4f || Mathf.Abs(mp.y) > map.HalfWidth + 4f);
                    if (badNums || oob)
                    {
                        EmitGlobalOnce(AnomalyKind.InvalidMinionOrMonsterState, AnomalySeverity.Critical, tick, t,
                            $"Invalid minion #{m.id} ({m.team} {m.laneId}): hp={m.hp:0.0} pos=({m.x:0.0},{m.y:0.0}) oob={oob}");
                        continue;
                    }

                    if (!minionWatch.TryGetValue(m.id, out UnitMoveWatch mw))
                    {
                        mw = new UnitMoveWatch { anchor = mp, stuckSec = 0f, unwalkableSec = 0f, lastTickSeen = tick };
                    }
                    mw.lastTickSeen = tick;

                    bool wallBad = map != null && map.NavGrid != null && !map.NavGrid.IsStaticWalkable(mp);
                    mw.unwalkableSec = wallBad ? (mw.unwalkableSec + dt) : 0f;
                    if (mw.unwalkableSec >= 2.5f)
                    {
                        EmitGlobalOnce(AnomalyKind.InvalidMinionOrMonsterState, AnomalySeverity.Critical, tick, t,
                            $"Minion #{m.id} ({m.team} {m.laneId}) trapped inside static terrain at ({mp.x:0.0},{mp.y:0.0}) for {mw.unwalkableSec:0.0}s");
                    }

                    if (t >= 0f && snap.baseGatesOpen)
                    {
                        bool combatNear4 = m.windingUp || IsHostileUnitOrTowerNear(snap, m.team, mp, 4.2f);
                        if (combatNear4 || Vector2.Distance(mp, mw.anchor) >= 1.0f)
                        {
                            mw.anchor = mp;
                            mw.stuckSec = 0f;
                        }
                        else
                        {
                            mw.stuckSec += dt;
                            if (mw.stuckSec >= 14.0f)
                            {
                                EmitGlobalOnce(AnomalyKind.StuckMinionCluster, AnomalySeverity.Warning, tick, t,
                                    $"Stuck minion #{m.id} ({m.team} {m.laneId}) stationary <1.0u without combat for {mw.stuckSec:0.0}s at ({mp.x:0.0},{mp.y:0.0})");
                            }
                        }

                        if (t >= 240f && !m.windingUp && mw.stuckSec >= 2.5f && !IsHostileUnitOrTowerNear(snap, m.team, mp, 6.5f))
                        {
                            int lIdx = LaneBucketIndex(m.laneId);
                            int bucket = ((m.team == LaneTeam.Red ? 1 : 0) * 3) + lIdx;
                            laneCounts[bucket]++;
                            if (mp.x < minXs[bucket]) minXs[bucket] = mp.x;
                            if (mp.x > maxXs[bucket]) maxXs[bucket] = mp.x;
                            if (mp.y < minYs[bucket]) minYs[bucket] = mp.y;
                            if (mp.y > maxYs[bucket]) maxYs[bucket] = mp.y;
                        }
                    }

                    minionWatch[m.id] = mw;
                }

                for (int b = 0; b < 6; b++)
                {
                    bool congested = laneCounts[b] >= 14 && (maxXs[b] - minXs[b]) <= 9.5f && (maxYs[b] - minYs[b]) <= 9.5f;
                    float prevS = laneClusterStallSec.TryGetValue(b, out float sv) ? sv : 0f;
                    float nextS = congested ? (prevS + dt) : 0f;
                    laneClusterStallSec[b] = nextS;
                    if (nextS >= 18.0f)
                    {
                        string tm = (b / 3) == 0 ? "Blue" : "Red";
                        string ln = (b % 3) == 0 ? "Top" : ((b % 3) == 1 ? "Mid" : "Bot");
                        EmitGlobalOnce(AnomalyKind.FailedLaneProgression, AnomalySeverity.Warning, tick, t,
                            $"Failed lane progression: {laneCounts[b]} {tm} {ln} minions stalled in {maxXs[b] - minXs[b]:0.0}x{maxYs[b] - minYs[b]:0.0}u cluster for {nextS:0.0}s");
                    }
                }
            }

            // C. Monsters state check
            if (snap.monsters != null)
            {
                for (int i = 0; i < snap.monsters.Count; i++)
                {
                    MonsterSnap mon = snap.monsters[i];
                    if (mon == null) continue;
                    Vector2 mp = new Vector2(mon.x, mon.y);
                    bool badNums = IsInvalidFloat(mon.x) || IsInvalidFloat(mon.y) || IsInvalidFloat(mon.hp) || IsInvalidFloat(mon.maxHp) || mon.hp <= 0f;
                    bool oob = map != null && (Mathf.Abs(mp.x) > map.HalfLength + 4f || Mathf.Abs(mp.y) > map.HalfWidth + 4f);
                    if (badNums || oob)
                    {
                        EmitGlobalOnce(AnomalyKind.InvalidMinionOrMonsterState, AnomalySeverity.Critical, tick, t,
                            $"Invalid monster #{mon.id} ({mon.campId}): hp={mon.hp:0.0} pos=({mon.x:0.0},{mon.y:0.0}) oob={oob}");
                        continue;
                    }
                    bool wallBad = map != null && map.NavGrid != null && !map.NavGrid.IsStaticWalkable(mp);
                    float wSec = wallBad ? ((monsterWallWatch.TryGetValue(mon.id, out float prevW) ? prevW : 0f) + dt) : 0f;
                    monsterWallWatch[mon.id] = wSec;
                    if (wSec >= 2.5f)
                    {
                        EmitGlobalOnce(AnomalyKind.InvalidMinionOrMonsterState, AnomalySeverity.Critical, tick, t,
                            $"Monster #{mon.id} ({mon.campId}) inside static terrain for {wSec:0.0}s at ({mp.x:0.0},{mp.y:0.0})");
                    }
                }
            }

            // D. Projectile lifetime/movement/bounds check
            if (snap.projectiles != null)
            {
                for (int i = 0; i < snap.projectiles.Count; i++)
                {
                    ProjectileSnap pr = snap.projectiles[i];
                    if (pr == null) continue;
                    Vector2 pp = new Vector2(pr.x, pr.y);
                    bool badNums = IsInvalidFloat(pr.x) || IsInvalidFloat(pr.y) || IsInvalidFloat(pr.targetX) || IsInvalidFloat(pr.targetY);
                    bool oob = map != null && (Mathf.Abs(pp.x) > map.HalfLength + 20f || Mathf.Abs(pp.y) > map.HalfWidth + 20f);
                    if (badNums || oob)
                    {
                        EmitGlobalOnce(AnomalyKind.InvalidProjectileBehavior, AnomalySeverity.Critical, tick, t,
                            $"Invalid projectile #{pr.id} ({pr.kind}) at ({pr.x:0.0},{pr.y:0.0})");
                        continue;
                    }
                    if (!projWatch.TryGetValue(pr.id, out ProjWatch pw))
                    {
                        pw = new ProjWatch { lastPos = pp, firstSeenTime = t, stationarySec = 0f, lastTickSeen = tick };
                    }
                    else
                    {
                        pw.lastTickSeen = tick;
                        pw.stationarySec = Vector2.Distance(pp, pw.lastPos) < 0.02f ? (pw.stationarySec + dt) : 0f;
                        pw.lastPos = pp;
                        if ((t - pw.firstSeenTime) > 12.0f || pw.stationarySec >= 1.5f)
                        {
                            EmitGlobalOnce(AnomalyKind.InvalidProjectileBehavior, AnomalySeverity.Critical, tick, t,
                                $"Stuck projectile #{pr.id} ({pr.kind}) age={t - pw.firstSeenTime:0.0}s stationary={pw.stationarySec:0.0}s at ({pp.x:0.0},{pp.y:0.0})");
                        }
                    }
                    projWatch[pr.id] = pw;
                }
            }

            // E. Tower health & targeting validity check
            if (snap.towers != null)
            {
                for (int i = 0; i < snap.towers.Count; i++)
                {
                    TowerSnap tw = snap.towers[i];
                    if (tw == null || !tw.alive) continue;
                    if (IsInvalidFloat(tw.hp) || IsInvalidFloat(tw.maxHp) || tw.hp > tw.maxHp + 1f)
                    {
                        EmitGlobalOnce(AnomalyKind.InvalidStructureTargeting, AnomalySeverity.Critical, tick, t,
                            $"Invalid structure HP on {tw.team} {tw.laneId} {tw.structureKind}: {tw.hp:0.0}/{tw.maxHp:0.0}");
                        continue;
                    }
                    bool badTarget = false;
                    if (tw.attackRange > 0.1f && tw.targetId > 0 && tw.targetKind != (int)LaneTargetKind.None)
                    {
                        float maxReach = tw.attackRange + 5.5f;
                        if (tw.targetKind == (int)LaneTargetKind.Hero)
                        {
                            if (heroByIdScratch.TryGetValue(tw.targetId, out HeroSnap th))
                            {
                                badTarget = th.phase == LanePhase.Dead ||
                                            Vector2.Distance(new Vector2(tw.x, tw.y), new Vector2(th.x, th.y)) > maxReach;
                            }
                            else if (illusionByIdScratch.TryGetValue(tw.targetId, out IllusionSnap ti))
                            {
                                badTarget = ti.hp <= 0f || ti.timeLeft <= 0f ||
                                            Vector2.Distance(new Vector2(tw.x, tw.y), new Vector2(ti.x, ti.y)) > maxReach;
                            }
                            else
                            {
                                badTarget = true;
                            }
                        }
                        else if (tw.targetKind == (int)LaneTargetKind.Minion)
                        {
                            badTarget = !minionByIdScratch.TryGetValue(tw.targetId, out MinionSnap tm) ||
                                        tm.hp <= 0f ||
                                        Vector2.Distance(new Vector2(tw.x, tw.y), new Vector2(tm.x, tm.y)) > maxReach;
                        }
                    }
                    float btSec = badTarget ? ((towerTargetWatch.TryGetValue(tw.id, out float prevBt) ? prevBt : 0f) + dt) : 0f;
                    towerTargetWatch[tw.id] = btSec;
                    if (btSec >= 2.0f)
                    {
                        EmitGlobalOnce(AnomalyKind.InvalidStructureTargeting, AnomalySeverity.Critical, tick, t,
                            $"Tower {tw.team} {tw.laneId} {tw.structureKind} holds invalid/out-of-range targetKind={tw.targetKind} id={tw.targetId} for {btSec:0.0}s");
                    }
                }
            }

            // F. Summons, Wards, Bombs & Barricades sanity
            if (snap.illusions != null)
            {
                for (int i = 0; i < snap.illusions.Count; i++)
                {
                    IllusionSnap il = snap.illusions[i];
                    if (il == null) continue;
                    bool oob = map != null && (Mathf.Abs(il.x) > map.HalfLength + 4f || Mathf.Abs(il.y) > map.HalfWidth + 4f);
                    if (IsInvalidFloat(il.x) || IsInvalidFloat(il.y) || IsInvalidFloat(il.hp) || oob || il.timeLeft > 360f)
                    {
                        EmitGlobalOnce(AnomalyKind.InvalidSummonOrObstacleState, AnomalySeverity.Critical, tick, t,
                            $"Invalid illusion #{il.id}: pos=({il.x:0.0},{il.y:0.0}) hp={il.hp:0.0} timeLeft={il.timeLeft:0.0}");
                    }
                }
            }
            if (snap.wards != null)
            {
                for (int i = 0; i < snap.wards.Count; i++)
                {
                    WardSnap w = snap.wards[i];
                    if (w == null) continue;
                    bool oob = map != null && (Mathf.Abs(w.x) > map.HalfLength + 4f || Mathf.Abs(w.y) > map.HalfWidth + 4f);
                    if (IsInvalidFloat(w.x) || IsInvalidFloat(w.y) || oob || w.timeLeft > 360f)
                    {
                        EmitGlobalOnce(AnomalyKind.InvalidSummonOrObstacleState, AnomalySeverity.Critical, tick, t,
                            $"Invalid ward #{w.id}: pos=({w.x:0.0},{w.y:0.0}) timeLeft={w.timeLeft:0.0}");
                    }
                }
            }
            if (snap.bombs != null)
            {
                for (int i = 0; i < snap.bombs.Count; i++)
                {
                    BombSnap b = snap.bombs[i];
                    if (b == null) continue;
                    bool oob = map != null && (Mathf.Abs(b.x) > map.HalfLength + 4f || Mathf.Abs(b.y) > map.HalfWidth + 4f);
                    if (IsInvalidFloat(b.x) || IsInvalidFloat(b.y) || oob || b.timeLeft > 360f)
                    {
                        EmitGlobalOnce(AnomalyKind.InvalidSummonOrObstacleState, AnomalySeverity.Critical, tick, t,
                            $"Invalid bomb #{b.id}: pos=({b.x:0.0},{b.y:0.0}) timeLeft={b.timeLeft:0.0}");
                    }
                }
            }
            if (snap.barricades != null)
            {
                for (int i = 0; i < snap.barricades.Count; i++)
                {
                    BarricadeSnap bar = snap.barricades[i];
                    if (bar == null) continue;
                    bool oob = map != null && (Mathf.Abs(bar.x) > map.HalfLength + 4f || Mathf.Abs(bar.y) > map.HalfWidth + 4f);
                    if (IsInvalidFloat(bar.x) || IsInvalidFloat(bar.y) || oob || bar.timeLeft > 360f)
                    {
                        EmitGlobalOnce(AnomalyKind.InvalidSummonOrObstacleState, AnomalySeverity.Critical, tick, t,
                            $"Invalid barricade #{bar.id}: pos=({bar.x:0.0},{bar.y:0.0}) timeLeft={bar.timeLeft:0.0}");
                    }
                }
            }

            // Periodic prune of despawned entity watches
            if (pruneNow)
            {
                pruneKeyScratch.Clear();
                foreach (var kv in minionWatch)
                {
                    if (kv.Value.lastTickSeen != tick) pruneKeyScratch.Add(kv.Key);
                }
                for (int i = 0; i < pruneKeyScratch.Count; i++) minionWatch.Remove(pruneKeyScratch[i]);

                pruneKeyScratch.Clear();
                foreach (var kv in projWatch)
                {
                    if (kv.Value.lastTickSeen != tick) pruneKeyScratch.Add(kv.Key);
                }
                for (int i = 0; i < pruneKeyScratch.Count; i++) projWatch.Remove(pruneKeyScratch[i]);
            }
        }

        private static int LaneBucketIndex(string laneId)
        {
            if (string.Equals(laneId, "Top", StringComparison.OrdinalIgnoreCase)) return 0;
            if (string.Equals(laneId, "Bot", StringComparison.OrdinalIgnoreCase)) return 2;
            return 1;
        }

        private static bool IsHostileUnitOrTowerNear(LaneSnapshot snap, LaneTeam friendlyTeam, Vector2 center, float radius)
        {
            if (HasHostileNear(snap, friendlyTeam, center, radius)) return true;
            if (snap.towers != null)
            {
                float rSq = radius * radius;
                for (int i = 0; i < snap.towers.Count; i++)
                {
                    TowerSnap tw = snap.towers[i];
                    if (tw == null || !tw.alive || tw.team == friendlyTeam) continue;
                    float dx = tw.x - center.x;
                    float dy = tw.y - center.y;
                    if (dx * dx + dy * dy <= rSq) return true;
                }
            }
            return false;
        }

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
