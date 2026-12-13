using System;
using System.Collections.Generic;
using Moba.MovementLab;
using UnityEngine;

namespace Moba.LaneSlice
{
    /// <summary>
    /// Pure-C# fixed-step MOBA lane simulation. Authoritative over heroes, waves, towers,
    /// items, levels, projectiles, orbs, illusions, and combat math.
    /// </summary>
    public sealed partial class LaneMatch
    {
        private static readonly float[] XpThresholds = { 0f, 180f, 240f, 320f, 420f, 540f };

        private sealed class HeroState
        {
            public int id;
            public LaneTeam team;
            public LaneHeroId heroId;
            public MovementMotor motor;
            public int level = 1;
            public float xp;
            public int skillPoints = 1;
            public float goldExact;
            public int kills;
            public int deaths;
            public int assists;
            public int killStreak;
            public int deathStreak;
            public int creepScore;

            public float hp;
            public float maxHp;
            public float respawnTimer;
            public bool invisible;
            public float invisTimer;

            // Conventional stats vs independent Str/Agi/Int scaling attributes (0 inherent bonuses)
            public float strength;
            public float agility;
            public float intelligence;
            public float attackDamage;
            public float attackSpeed = 1f;
            public float bonusAttackSpeed;
            public float abilityHaste;
            public float cooldownReduction;
            public float armor;
            public float magicResist;
            public float regenRate;
            public float netRegenRate;
            public float healPower = 1f;
            public float takedownHealBonus;
            public float itemAlliedAuraRegen;
            public float moveSpeed;
            public float turnRate;
            public float damageReduction;
            public float ogreAnimSpeed = 1f;
            public float ogreWindupSpeed = 1f;
            public float ogreRecoverSpeed = 1f;
            public bool hasCowardsShield;
            public float cowardShieldFactor;
            public float cowardShieldBonus;
            public float cowardRetreatStreak;
            public float cowardGraceTimer;
            public byte cowardShieldState;
            public Vector2 prevMotorPos;
            public int lastHeroAttackerId;
            public float lastHeroDamageAge = 999f;
            public float scale = 1f;

            public LanePhase phase = LanePhase.Idle;
            public LaneAbilitySlot activeSlot = LaneAbilitySlot.None;
            public float phaseTimer;
            public float phaseDuration;
            public Vector2 aimDir = Vector2.right;
            public Vector2 castTarget;

            public int rankQ;
            public int rankW;
            public int rankE;
            public int rankR;
            public float cdQ;
            public float cdW;
            public float cdE;
            public float cdR;
            public float maxCdQ;
            public float maxCdW;
            public float maxCdE;
            public float maxCdR;

            public float stunTimer;
            public float slowTimer;
            public float slowAmount;
            public float damageTakenMult = 1f;
            public float healReceivedMult = 1f;

            // Miravel (Luís) kit state
            public float wardTimer;
            public float orbCooldown = 1.0f;
            public float curseTimer;
            public int curseStacks;
            public int curseSourceHeroId;
            public float curseTickAccum;

            // Swordsman kit state
            public bool twinSecondPending;
            public int twinTargetKind;
            public int twinTargetId;
            public int swordStacks;
            public float swordStackTimer;
            public int swordDebuffStacks;
            public float swordDebuffTimer;
            public int swordLastTargetKind;
            public int swordLastTargetId;
            public float swordMarkTimer;
            public Vector2 dashEndPos;
            public bool dashHitApplied;
            public int dashTargetKind;
            public int dashTargetId;

            // Ogre R queue
            public readonly List<(LaneAbilitySlot slot, Vector2 dir)> rQueue = new List<(LaneAbilitySlot, Vector2)>();
            public int rStrikeIndex;
            public bool rStrikeInFollowthrough;
            public int basicSwingAlt;

            // Chain Laser Shooter state
            public int laserStacks;
            public float laserStackTimer;
            public float laserQCurRange;
            public int laserQKillCount;
            public readonly HashSet<int> laserQHitIds = new HashSet<int>();
            public float laserRProcAccum;
            public int laserSlowOverlapCount;
            public float laserSlowElapsed;
            public Vector2 laserEStepStartPos;
            public Vector2 laserEStepEndPos;
            public bool laserEStepPending;
            public bool swordsmanLastStrikeHeavy;

            // Aura & expanded item passives / status
            public ItemPassiveFlags passiveFlags;
            public bool HasPassive(ItemPassiveFlags flag) => (passiveFlags & flag) != 0;

            public float miravelDrainAura;
            public float miravelLifeAura;
            public float momentumFactor;
            public float momentumBonus;
            public float shieldHp;
            public float shieldTimer;
            public float colossusCd;
            public float grievousTimer;

            // Stage D/E Custom Item & Specialized Component State
            public float firstStrikeIdleTimer;
            public float slipperyTimer;
            public float slipperyCd;
            public float slipperyInitialBonus;
            public float slipperyBonus;
            public readonly List<DeferredDamageEntry> deferredDamage = new List<DeferredDamageEntry>();
            public readonly List<DeferredHealEntry> deferredHeals = new List<DeferredHealEntry>();
            public readonly List<AdaptiveScalesEntry> adaptiveScales = new List<AdaptiveScalesEntry>();
            public readonly List<HeatEntry> heatEntries = new List<HeatEntry>();

            // Stage C Shared Hero Resource state
            public HeroResourceKind resourceKind;
            public float mana;
            public float maxMana;
            public float manaRegen;
            public float percentManaRegenPerSec;
            public float netManaRegen;
            public float rcrStat;
            public float rcrPct;
            public float lowManaPopupCd;

            // Targeting / Attack-Move / Input buffering
            public LaneTargetKind attackTargetKind = LaneTargetKind.None;
            public int attackTargetId;
            public bool isAttackMoving;
            public Vector2 attackMoveDest;
            public LaneOrder? bufferedOrder;
            public float bufferedOrderTimer;

            public bool wasInFountain = true;
            public float fountainRushTimer;
            public float fountainRushCd;
            public float fountainLaserAccum;

            public readonly Dictionary<int, float> recentEnemyDamagers = new Dictionary<int, float>();
            public readonly Dictionary<int, float> recentAlliedHelpers = new Dictionary<int, float>();
            public readonly Stack<ShopUndoEntry> shopUndoStack = new Stack<ShopUndoEntry>();

            // v0.5.0 Shared Hero Status, Defense & Buff Channels (used by All-Passive, Bomb Planter & Multi-Hero)
            public float lifesteal;
            public float tenacity;
            public float silenceTimer;
            public float rootTimer;
            public float invulnerableTimer;
            public float unstoppableTimer;
            public bool unstoppableActive;
            public float abilityFlatMoveSpeed;
            public float abilityPctMoveSpeed;
            public bool wasWandererOoc;
            public float testAbilityFlatMs;
            public float testTenacity;
            public float testLifesteal;

            // Hero 5 (All-Passive Hero) Passive Stacks, Buffs & Awakening State
            public int passiveQStacks;
            public int passiveWStacks;
            public int passiveEStacks;
            public float passiveQGraceTimer;
            public float passiveQDecayAccum;
            public float passiveQBuffTimer;
            public float passiveWGraceTimer;
            public float passiveWDecayAccum;
            public float passiveWBuffTimer;
            public float passiveWIntervalCd;
            public float passiveWTickAccum;
            public float passiveWActiveRadius;
            public float passiveEGraceTimer;
            public float passiveEDecayAccum;
            public float passiveEBuffTimer;
            public float passiveEStationaryAccum;
            public float passiveRBuffTimer;
            public bool passiveAwakened;
            public bool passiveAwakenMaintained;
            public float passiveAwakenTimer;
            public float passiveAwakenMaxDuration;

            // Stage F Starter Slot, Lantern/Hatchet/Compass, Jungle Buffs & Shared Wards
            public int starterItemId;
            public int lanternCharges;
            public float lanternChargeTimer;
            public readonly List<float> recentPersonalLaneCsTimes = new List<float>();
            public int hatchetMomentumStacks;
            public float hatchetLastCampClearTime = -999f;
            public float hatchetDecayAccum;
            public float trailblazerTimer;
            public bool wasTrailblazerActive;
            public float vitalityBuffTimer;
            public float wandererBuffTimer;
            public int wardCharges = 1;
            public float wardChargeTimer;
            public float lastCombatDealtHeroAge = 999f;
            public float bushRevealTimer;

            // v0.5.0 Stage 3 Hero 6 (Bomb Planter) State
            public float itemBonusHp;
            public bool bombWActive;
            public bool bombWJumping;
            public bool bombWReturning;
            public int bombWWallIndex = -1;
            public Vector2 bombWOriginPos;
            public Vector2 bombWLandingPos;
            public Vector2 bombWInitialJumpDir;
            public Vector2 bombWJumpStartPos;
            public Vector2 bombWJumpEndPos;
            public float bombWTimeLeft;
            public float bombWMaxDuration;
            public bool bombWCanJump;
            public Vector2 bombWPreviewLandPos;
            public readonly int[] bombWWallCdIds = new int[] { -1, -1, -1, -1, -1, -1, -1, -1 };
            public readonly float[] bombWWallCdTimers = new float[8];
            public Vector2 bombRDir;
            public int bombRStreak;
            public int bombRChecksSpawned;
            public int bombRTotalChecks;
            public float bombRNextCheckTimer;
            public float bombRCheckInterval;
            public float bombRCheckDuration;

            // v0.5.0 Stage 6 Match & Simulator Telemetry
            public float totalGoldEarned;
            public float totalXpEarned;
            public float damageDealtToHeroes;
            public float damageDealtTotal;
            public float damageReceived;
            public float healingDone;
            public int monsterKills;
            public int towersDestroyed;
            public int objectivesCaptured;
            public int castsQ;
            public int castsW;
            public int castsE;
            public int castsR;
            public int timingChecksPassed;
            public int timingChecksFailed;
            public int allPassiveAwakenings;
            public int bombsPlanted;
            public int bombsDetonated;
            public HeroTelemetryStats telemetry;

            public readonly int[] items = new int[LaneItems.MaxSlots];
        }

        private sealed class TowerState
        {
            public int id;
            public LaneTeam team;
            public LaneStructureKind structureKind = LaneStructureKind.OuterTower;
            public string laneId = "Mid";
            public int tier = 1;
            public bool invulnerable;
            public int rampStacks;
            public int platesRemaining;
            public int maxPlates;
            public bool platesActive;
            public int navStructureId = -1;
            public Vector2 pos;
            public float hp;
            public float maxHp;
            public float armor;
            public float attackDamage;
            public float attackRange;
            public float attackInterval;
            public bool alive = true;
            public LaneTargetKind targetKind = LaneTargetKind.None;
            public int targetId;
            public float fireCooldown;
            public bool aggroLockedOnHero;
            public int lastHeroTargetId;
            public float rampResetTimer;
        }

        private sealed class MinionState
        {
            public int id;
            public LaneTeam team;
            public bool ranged;
            public MinionKind kind = MinionKind.Melee;
            public string laneId = "Mid";
            public int waypointIndex;
            public bool empowered;
            public bool siegeEmpowered;
            public float heroAggroTimer;
            public int forcedHeroTargetId;
            public MovementMotor motor;
            public float hp;
            public float maxHp;
            public float attackDamage;
            public float attackCooldown;
            public float attackWindup;
            public bool windingUp;
            public LaneTargetKind targetKind = LaneTargetKind.None;
            public int targetId;
            public LaneTargetKind windupTargetKind = LaneTargetKind.None;
            public int windupTargetId;
            public int attackSeq;
            public float stallTimer;
            public Vector2 stallAnchor;
            public bool hasStallAnchor;
            public float flankSign = 1f;
            public float stunTimer;
            public float slowTimer;
            public float slowAmount;
            public int laserSlowOverlapCount;
            public float laserSlowElapsed;
            public int swordShredStacks;
            public float swordShredTimer;
            public float damageTakenMult = 1f;
            public float healReceivedMult = 1f;
            public int laserStacks;
            public float laserStackTimer;
            public bool isPreviewDummy;
            public bool bombFarmExploded;
            public readonly List<HeatEntry> heatEntries = new List<HeatEntry>();
        }

        private sealed class DeferredDamageEntry
        {
            public float totalAmount;
            public float paidSoFar;
            public float duration;
            public float elapsed;
            public int attackerHeroId;
            public LaneTeam attackerTeam;
        }

        private sealed class DeferredHealEntry
        {
            public float totalAmount;
            public float paidSoFar;
            public float duration;
            public float elapsed;
        }

        private sealed class AdaptiveScalesEntry
        {
            public int attackerHeroId;
            public int stacks;
            public float holdTimer;
            public float decayAccum;
        }

        private sealed class HeatEntry
        {
            public int ownerHeroId;
            public int stacks;
            public float holdTimer;
            public float decayAccum;
            public float dotAccum;
        }

        private sealed class IllusionState
        {
            public int id;
            public int ownerHeroId;
            public LaneTeam team;
            public MovementMotor motor;
            public float hp;
            public float maxHp;
            public float timeLeft;
            public Vector2 dest;
            public float moveSpeed;
            public float armor;
            public float magicResist;
            public bool isLaserDecoy;
            public float decoyRadius;
            public int laserStacks;
            public float laserStackTimer;
            public bool isPreviewDummy;
        }

        private sealed class ProjectileState
        {
            public int id;
            public LaneTeam team;
            public LaneProjKind kind;
            public int sourceHeroId;
            public int sourceMinionId;
            public Vector2 pos;
            public float speed;
            public float damage;
            public bool isMagic;
            public LaneTargetKind targetKind;
            public int targetId;
            public Vector2 lastKnownTarget;
        }

        private sealed class OrbState
        {
            public int id;
            public LaneTeam ownerTeam;
            public int ownerHeroId;
            public Vector2 pos;
            public float timeLeft;
            public float duration;
        }

        private sealed class ZoneState
        {
            public int ownerHeroId;
            public LaneTeam team;
            public Vector2 pos;
            public float radius;
            public float elapsed;
            public float duration;
            public float tickAccum;
            public int rankR;
        }

        private readonly LaneTuning tuning;
        private readonly LaneMap map;
        private readonly List<HeroState> heroes = new List<HeroState>();
        private readonly List<TowerState> towers = new List<TowerState>();
        private readonly List<MinionState> minions = new List<MinionState>();
        private readonly List<IllusionState> illusions = new List<IllusionState>();
        private readonly List<ProjectileState> projectiles = new List<ProjectileState>();
        private readonly List<OrbState> orbs = new List<OrbState>();
        private readonly List<ZoneState> zones = new List<ZoneState>();
        private readonly List<VisualEventSnap> events = new List<VisualEventSnap>();
        private readonly List<VisualEventSnap> pendingOrderEvents = new List<VisualEventSnap>();
        private readonly List<LaserBeamSnap> laserBeams = new List<LaserBeamSnap>();
        private readonly List<Vector2> scratchRoute = new List<Vector2>();
        private readonly MovementTuning scratchMoveTuning = new MovementTuning();
        private readonly Dictionary<LaneTeam, PreviewStatOverrides> previewOverrides = new Dictionary<LaneTeam, PreviewStatOverrides>();
        private readonly Dictionary<int, PreviewStatOverrides> previewActorOverrides = new Dictionary<int, PreviewStatOverrides>();

        private MovementTuning ResetMoveTuning(
            float maxSpeed = 5f,
            float acceleration = 8f,
            float deceleration = 12f,
            float turnRate = 300f,
            float turnSlowdownAngle = 85f)
        {
            scratchMoveTuning.MaxSpeed = maxSpeed;
            scratchMoveTuning.Acceleration = acceleration;
            scratchMoveTuning.Deceleration = deceleration;
            scratchMoveTuning.TurnRate = turnRate;
            scratchMoveTuning.TurnSlowdownAngle = turnSlowdownAngle;
            return scratchMoveTuning;
        }

        private int nextEntityId = 100;
        private int tickCount;
        private float matchTime;
        private bool inTick;
        private float nextWaveTimer;
        private int waveNumber;
        private bool gameOver;
        private int winnerTeam = -1;
        private string bannerText = string.Empty;
        private float bannerTimer;
        public bool auditPassiveMinionMarch;
        public bool allowDevCheats = true;
        public int MatchSeed { get; set; } = 1001;
        public int BlueTowersDestroyed { get; private set; }
        public int RedTowersDestroyed { get; private set; }
        public int BlueSiegeCaptures { get; private set; }
        public int RedSiegeCaptures { get; private set; }
        public int BlueProsperityCaptures { get; private set; }
        public int RedProsperityCaptures { get; private set; }

        public LaneTuning Tuning => tuning;
        public LaneMap Map => map;
        public int TickCount => tickCount;
        public float MatchTime => matchTime;
        public bool IsGameOver => gameOver;
        public int WinnerTeam => winnerTeam;

        public LaneMatch(LaneHeroId blueHero, LaneHeroId redHero, LaneTuning customTuning = null, LaneMap sharedMap = null)
        {
            tuning = customTuning ?? new LaneTuning();
            map = sharedMap ?? new LaneMap(tuning);

            heroes.Add(CreateHero(1, LaneTeam.Blue, blueHero, map.SpawnPos(LaneTeam.Blue), 90f));
            heroes.Add(CreateHero(2, LaneTeam.Red, redHero, map.SpawnPos(LaneTeam.Red), 270f));

            if (sharedMap != null && sharedMap.NavGrid != null) sharedMap.NavGrid.ResetDynamicState();
            if (map.SylvanData != null && map.SylvanData.towers != null && map.SylvanData.towers.Length > 0)
            {
                BuildStructuresFromSylvanData(map.SylvanData);
            }
            else
            {
                towers.Add(new TowerState
                {
                    id = 10,
                    team = LaneTeam.Blue,
                    structureKind = LaneStructureKind.OuterTower,
                    laneId = "Mid",
                    tier = 1,
                    pos = map.TowerPos(LaneTeam.Blue),
                    hp = tuning.towerMaxHp,
                    maxHp = tuning.towerMaxHp,
                    armor = tuning.towerArmor,
                    attackDamage = tuning.towerAttackDamage,
                    attackRange = tuning.towerAttackRange,
                    attackInterval = tuning.towerAttackInterval,
                    alive = true,
                });
                towers.Add(new TowerState
                {
                    id = 11,
                    team = LaneTeam.Red,
                    structureKind = LaneStructureKind.OuterTower,
                    laneId = "Mid",
                    tier = 1,
                    pos = map.TowerPos(LaneTeam.Red),
                    hp = tuning.towerMaxHp,
                    maxHp = tuning.towerMaxHp,
                    armor = tuning.towerArmor,
                    attackDamage = tuning.towerAttackDamage,
                    attackRange = tuning.towerAttackRange,
                    attackInterval = tuning.towerAttackInterval,
                    alive = true,
                });
            }

            InitializeOpeningPhase();
            InitializeJungleAndRiver();
        }

        public LaneMatch(IReadOnlyList<MatchRosterSlot> roster, LaneTuning customTuning = null, LaneMap sharedMap = null)
        {
            tuning = customTuning ?? new LaneTuning();
            map = sharedMap ?? new LaneMap(tuning);
            if (sharedMap != null && sharedMap.NavGrid != null) sharedMap.NavGrid.ResetDynamicState();

            if (roster == null || roster.Count == 0)
            {
                heroes.Add(CreateHero(1, LaneTeam.Blue, LaneHeroId.Ogre, map.SpawnPos(LaneTeam.Blue), 90f));
                heroes.Add(CreateHero(2, LaneTeam.Red, LaneHeroId.Miravel, map.SpawnPos(LaneTeam.Red), 270f));
            }
            else
            {
                int blueIdx = 0, redIdx = 0, nextAutoId = 1;
                for (int i = 0; i < roster.Count; i++)
                {
                    MatchRosterSlot s = roster[i];
                    int actorId = s.heroActorId > 0 ? s.heroActorId : nextAutoId;
                    nextAutoId = Mathf.Max(nextAutoId + 1, actorId + 1);
                    int laneOffsetIdx = s.team == LaneTeam.Blue ? blueIdx++ : redIdx++;
                    Vector2 baseSpawn = map.SpawnPos(s.team);
                    Vector2 safe = ComputeCompactFountainSpawnPos(baseSpawn, laneOffsetIdx, s.team);
                    heroes.Add(CreateHero(actorId, s.team, s.heroId, safe, s.team == LaneTeam.Blue ? 90f : 270f));
                }
            }

            if (map.SylvanData != null && map.SylvanData.towers != null && map.SylvanData.towers.Length > 0)
            {
                BuildStructuresFromSylvanData(map.SylvanData);
            }
            else
            {
                towers.Add(new TowerState
                {
                    id = 10,
                    team = LaneTeam.Blue,
                    structureKind = LaneStructureKind.OuterTower,
                    laneId = "Mid",
                    tier = 1,
                    pos = map.TowerPos(LaneTeam.Blue),
                    hp = tuning.towerMaxHp,
                    maxHp = tuning.towerMaxHp,
                    armor = tuning.towerArmor,
                    attackDamage = tuning.towerAttackDamage,
                    attackRange = tuning.towerAttackRange,
                    attackInterval = tuning.towerAttackInterval,
                    alive = true,
                });
                towers.Add(new TowerState
                {
                    id = 11,
                    team = LaneTeam.Red,
                    structureKind = LaneStructureKind.OuterTower,
                    laneId = "Mid",
                    tier = 1,
                    pos = map.TowerPos(LaneTeam.Red),
                    hp = tuning.towerMaxHp,
                    maxHp = tuning.towerMaxHp,
                    armor = tuning.towerArmor,
                    attackDamage = tuning.towerAttackDamage,
                    attackRange = tuning.towerAttackRange,
                    attackInterval = tuning.towerAttackInterval,
                    alive = true,
                });
            }

            InitializeOpeningPhase();
            InitializeJungleAndRiver();
        }

        public int AddExtraHeroForTest(LaneTeam team, LaneHeroId heroId, Vector2 pos)
        {
            int newId = 1;
            for (int i = 0; i < heroes.Count; i++)
            {
                if (heroes[i].id >= newId) newId = heroes[i].id + 1;
            }
            Vector2 safe = map.NearestWalkable(pos, BlueMainAlive(), RedMainAlive());
            HeroState h = CreateHero(newId, team, heroId, safe, team == LaneTeam.Blue ? 90f : 270f);
            heroes.Add(h);
            return h.id;
        }

        private void GetStructureTierStats(LaneStructureKind kind, out float hp, out float armor, out float atkDmg)
        {
            LaneBalanceProfile bp = tuning.balanceProfile;
            if (bp != null && bp.useTieredStructures)
            {
                switch (kind)
                {
                    case LaneStructureKind.OuterTower: hp = bp.t1Hp; armor = bp.t1Armor; atkDmg = bp.t1Damage; return;
                    case LaneStructureKind.InnerTower: hp = bp.t2Hp; armor = bp.t2Armor; atkDmg = bp.t2Damage; return;
                    case LaneStructureKind.BaseTower: hp = bp.t3Hp; armor = bp.t3Armor; atkDmg = bp.t3Damage; return;
                    case LaneStructureKind.CoreTower: hp = bp.t4Hp; armor = bp.t4Armor; atkDmg = bp.t4Damage; return;
                    case LaneStructureKind.Barracks: hp = bp.barracksHp; armor = bp.barracksArmor; atkDmg = 0f; return;
                    case LaneStructureKind.Core: hp = bp.coreHp; armor = bp.coreArmor; atkDmg = 0f; return;
                }
            }
            hp = kind == LaneStructureKind.Core ? tuning.towerMaxHp * 2.2f
                : (kind == LaneStructureKind.Barracks ? tuning.towerMaxHp * 1.15f : tuning.towerMaxHp);
            armor = tuning.towerArmor;
            atkDmg = (kind == LaneStructureKind.Barracks || kind == LaneStructureKind.Core) ? 0f : tuning.towerAttackDamage;
        }

        private static string ResolveBarracksLaneId(SylvanMapData data, Vector2 bp, int fallbackIndex)
        {
            if (data != null && data.lanes != null && data.lanes.Length > 0)
            {
                string bestName = null;
                float bestDistSq = float.MaxValue;
                for (int i = 0; i < data.lanes.Length; i++)
                {
                    LanePolylineDto lane = data.lanes[i];
                    if (lane == null || string.IsNullOrEmpty(lane.name) || lane.pts == null) continue;
                    for (int p = 0; p < lane.pts.Length; p++)
                    {
                        float dSq = (lane.pts[p].ToVec2() - bp).sqrMagnitude;
                        if (dSq < bestDistSq)
                        {
                            bestDistSq = dSq;
                            bestName = lane.name;
                        }
                    }
                }
                if (!string.IsNullOrEmpty(bestName)) return bestName;
            }
            string[] laneNames = { "Top", "Mid", "Bot" };
            return fallbackIndex < laneNames.Length ? laneNames[fallbackIndex] : "Mid";
        }

        private void BuildStructuresFromSylvanData(SylvanMapData data)
        {
            int nextSid = 10;
            for (int i = 0; i < data.towers.Length; i++)
            {
                TowerSpecDto td = data.towers[i];
                LaneTeam team = td.team == "Red" ? LaneTeam.Red : LaneTeam.Blue;
                LaneStructureKind kind = td.tier == "T1" ? LaneStructureKind.OuterTower
                    : (td.tier == "T2" ? LaneStructureKind.InnerTower
                    : (td.tier == "T3" ? LaneStructureKind.BaseTower : LaneStructureKind.CoreTower));
                int tierNum = td.tier == "T1" ? 1 : (td.tier == "T2" ? 2 : (td.tier == "T3" ? 3 : 4));
                var pos = new Vector2(td.x, td.y);
                int navId = map.NavGrid != null ? map.NavGrid.RegisterDynamicStructure(pos, tuning.towerRadius) : -1;
                GetStructureTierStats(kind, out float hp, out float arm, out float dmg);
                LaneBalanceProfile bp = tuning.balanceProfile;
                bool plated = tierNum == 1 && bp != null && bp.enableTowerPlating && tuning.isStandardMode && bp.towerPlateCount > 0;
                towers.Add(new TowerState
                {
                    id = nextSid++,
                    team = team,
                    structureKind = kind,
                    laneId = td.lane ?? "Mid",
                    tier = tierNum,
                    platesRemaining = plated ? bp.towerPlateCount : 0,
                    maxPlates = plated ? bp.towerPlateCount : 0,
                    platesActive = plated,
                    navStructureId = navId,
                    pos = pos,
                    hp = hp,
                    maxHp = hp,
                    armor = arm,
                    attackDamage = dmg,
                    attackRange = tuning.towerAttackRange,
                    attackInterval = tuning.towerAttackInterval,
                    alive = true,
                });
            }
            if (data.bases != null)
            {
                for (int b = 0; b < data.bases.Length; b++)
                {
                    BaseSpecDto bd = data.bases[b];
                    LaneTeam team = bd.team == "Red" ? LaneTeam.Red : LaneTeam.Blue;
                    if (bd.barracks != null)
                    {
                        GetStructureTierStats(LaneStructureKind.Barracks, out float rHp, out float rArm, out _);
                        for (int k = 0; k < bd.barracks.Length; k++)
                        {
                            Vector2 bp = bd.barracks[k].ToVec2();
                            int navId = map.NavGrid != null ? map.NavGrid.RegisterDynamicStructure(bp, 1.45f) : -1;
                            towers.Add(new TowerState
                            {
                                id = nextSid++,
                                team = team,
                                structureKind = LaneStructureKind.Barracks,
                                laneId = ResolveBarracksLaneId(data, bp, k),
                                tier = 3,
                                navStructureId = navId,
                                pos = bp,
                                hp = rHp,
                                maxHp = rHp,
                                armor = rArm,
                                attackDamage = 0f,
                                attackRange = 0f,
                                attackInterval = 1f,
                                alive = true,
                            });
                        }
                    }
                    Vector2 cp = bd.core.ToVec2();
                    int coreNavId = map.NavGrid != null ? map.NavGrid.RegisterDynamicStructure(cp, 2.60f) : -1;
                    GetStructureTierStats(LaneStructureKind.Core, out float cHp, out float cArm, out _);
                    towers.Add(new TowerState
                    {
                        id = nextSid++,
                        team = team,
                        structureKind = LaneStructureKind.Core,
                        laneId = "Base",
                        tier = 5,
                        navStructureId = coreNavId,
                        pos = cp,
                        hp = cHp,
                        maxHp = cHp,
                        armor = cArm,
                        attackDamage = 0f,
                        attackRange = 0f,
                        attackInterval = 1f,
                        alive = true,
                    });
                }
            }
            UpdateStructureProgressionLocks();
        }

        private float GetStructureRadius(TowerState t)
        {
            if (t == null) return tuning.towerRadius;
            if (t.structureKind == LaneStructureKind.Core) return 2.60f;
            if (t.structureKind == LaneStructureKind.Barracks) return 1.45f;
            return tuning.towerRadius;
        }

        private TowerState FindNearestEnemyStructure(LaneTeam selfTeam, Vector2 fromPos, float maxEdgeDist = float.MaxValue, bool onlyVulnerable = true)
        {
            TowerState best = null;
            float bestDist = maxEdgeDist;
            for (int i = 0; i < towers.Count; i++)
            {
                TowerState tw = towers[i];
                if (tw.team == selfTeam || !tw.alive) continue;
                if (onlyVulnerable && tw.invulnerable) continue;
                float edgeDist = Mathf.Max(0f, Vector2.Distance(fromPos, tw.pos) - GetStructureRadius(tw));
                if (edgeDist < bestDist)
                {
                    bestDist = edgeDist;
                    best = tw;
                }
            }
            return best;
        }

        private void UpdateStructureProgressionLocks()
        {
            if (!tuning.isStandardMode || towers.Count <= 2)
            {
                for (int i = 0; i < towers.Count; i++) towers[i].invulnerable = false;
                return;
            }

            foreach (LaneTeam team in new[] { LaneTeam.Blue, LaneTeam.Red })
            {
                bool anyBarracksDown = false;
                int barracksCount = 0;
                int coreTowersAlive = 0;

                for (int i = 0; i < towers.Count; i++)
                {
                    TowerState s = towers[i];
                    if (s.team != team) continue;
                    if (s.structureKind == LaneStructureKind.Barracks)
                    {
                        barracksCount++;
                        if (!s.alive) anyBarracksDown = true;
                    }
                    else if (s.structureKind == LaneStructureKind.CoreTower && s.alive)
                    {
                        coreTowersAlive++;
                    }
                }

                // T1 -> T2 -> T3 -> Barracks per lane; any Barracks down unlocks T4s; both T4s down unlocks Core
                for (int i = 0; i < towers.Count; i++)
                {
                    TowerState s = towers[i];
                    if (s.team != team) continue;
                    if (!s.alive)
                    {
                        s.invulnerable = false;
                        continue;
                    }
                    if (s.structureKind == LaneStructureKind.OuterTower)
                    {
                        s.invulnerable = false;
                    }
                    else if (s.structureKind == LaneStructureKind.InnerTower)
                    {
                        s.invulnerable = IsLaneStructureAlive(team, s.laneId, LaneStructureKind.OuterTower);
                    }
                    else if (s.structureKind == LaneStructureKind.BaseTower)
                    {
                        s.invulnerable = IsLaneStructureAlive(team, s.laneId, LaneStructureKind.OuterTower) ||
                                         IsLaneStructureAlive(team, s.laneId, LaneStructureKind.InnerTower);
                    }
                    else if (s.structureKind == LaneStructureKind.Barracks)
                    {
                        s.invulnerable = IsLaneStructureAlive(team, s.laneId, LaneStructureKind.OuterTower) ||
                                         IsLaneStructureAlive(team, s.laneId, LaneStructureKind.InnerTower) ||
                                         IsLaneStructureAlive(team, s.laneId, LaneStructureKind.BaseTower);
                    }
                    else if (s.structureKind == LaneStructureKind.CoreTower)
                    {
                        s.invulnerable = barracksCount > 0 ? !anyBarracksDown : false;
                    }
                    else if (s.structureKind == LaneStructureKind.Core)
                    {
                        s.invulnerable = (barracksCount > 0 && !anyBarracksDown) || coreTowersAlive > 0;
                    }
                }
            }
        }

        private bool IsLaneStructureAlive(LaneTeam team, string laneId, LaneStructureKind kind)
        {
            for (int i = 0; i < towers.Count; i++)
            {
                TowerState tw = towers[i];
                if (tw.team == team && tw.structureKind == kind && tw.laneId == laneId && tw.alive) return true;
            }
            return false;
        }

        private bool IsEnemyBarracksDownForLane(LaneTeam minionTeam, string laneId)
        {
            LaneTeam enemyTeam = minionTeam == LaneTeam.Blue ? LaneTeam.Red : LaneTeam.Blue;
            for (int i = 0; i < towers.Count; i++)
            {
                TowerState tw = towers[i];
                if (tw.team == enemyTeam && tw.structureKind == LaneStructureKind.Barracks && tw.laneId == laneId)
                {
                    return !tw.alive;
                }
            }
            return false;
        }

        public void TriggerPreviewStructureDamage(int towerId, float rawDamage, LaneTeam attackerTeam)
        {
            TowerState tw = FindTowerById(towerId);
            if (tw != null) DealDamageToTower(tw, rawDamage, 0, attackerTeam);
        }

        private bool BlueMainAlive() => towers.Count > 0 && towers[0].alive;
        private bool RedMainAlive() => towers.Count > 1 && towers[1].alive;

        private HeroState GetHero(LaneTeam team)
        {
            for (int i = 0; i < heroes.Count; i++)
                if (heroes[i].team == team) return heroes[i];
            return heroes.Count > 0 ? heroes[0] : null;
        }

        private HeroState GetEnemyHero(LaneTeam team)
        {
            for (int i = 0; i < heroes.Count; i++)
                if (heroes[i].team != team) return heroes[i];
            return heroes.Count > 1 ? heroes[1] : (heroes.Count > 0 ? heroes[0] : null);
        }

        private TowerState GetEnemyTower(LaneTeam team)
        {
            for (int i = 0; i < towers.Count; i++)
                if (towers[i].team != team && towers[i].alive) return towers[i];
            for (int i = 0; i < towers.Count; i++)
                if (towers[i].team != team) return towers[i];
            return towers.Count > 0 ? towers[0] : null;
        }

        private TowerState FindTowerById(int id)
        {
            for (int i = 0; i < towers.Count; i++)
                if (towers[i].id == id) return towers[i];
            return null;
        }

        public bool IsAreaOccupiedByLivingUnit(Vector2 pos, float radius)
        {
            float rSq = radius * radius;
            for (int i = 0; i < heroes.Count; i++)
            {
                if (heroes[i].phase != LanePhase.Dead && (heroes[i].motor.Position - pos).sqrMagnitude <= rSq) return true;
            }
            for (int i = 0; i < minions.Count; i++)
            {
                if (minions[i].hp > 0f && (minions[i].motor.Position - pos).sqrMagnitude <= rSq) return true;
            }
            return false;
        }

        public void SetPreviewStatOverrides(LaneTeam team, PreviewStatOverrides overrides)
        {
            previewOverrides[team] = overrides;
            HeroState h = GetHero(team);
            ApplyPreviewOverrideToHero(h, overrides);
        }

        public void SetPreviewStatOverrides(int actorHeroId, PreviewStatOverrides overrides)
        {
            previewActorOverrides[actorHeroId] = overrides;
            HeroState h = FindHeroById(actorHeroId);
            if (h != null) ApplyPreviewOverrideToHero(h, overrides);
        }

        private void ApplyPreviewOverrideToHero(HeroState h, PreviewStatOverrides overrides)
        {
            if (h == null) return;
            if (overrides.enabled)
            {
                h.level = Mathf.Clamp(overrides.level > 0 ? overrides.level : 1, 1, tuning.maxLevel);
                int maxBasicRank = Mathf.Clamp(overrides.abilityRank > 0 ? overrides.abilityRank : 1, 1, tuning.maxBasicRank);
                h.rankQ = maxBasicRank;
                h.rankW = maxBasicRank;
                h.rankE = maxBasicRank;
                h.rankR = Mathf.Clamp(overrides.abilityRank > 0 ? overrides.abilityRank : 1, 1, tuning.maxUltRank);
            }
            RecalcHeroStats(h, preserveHpRatio: true);
        }

        public void DisableTowersForPreview()
        {
            for (int i = 0; i < towers.Count; i++)
            {
                towers[i].alive = false;
                towers[i].hp = 0f;
                if (towers[i].navStructureId >= 0 && map.NavGrid != null)
                {
                    map.NavGrid.SetDynamicStructureActive(towers[i].navStructureId, false);
                }
            }
        }

        public int ConfigurePreviewHero(LaneTeam team, Vector2 pos, float headingDeg, float hpFraction = 1f)
        {
            HeroState h = GetHero(team);
            Vector2 safe = map.ClampInsideLane(pos);
            h.motor = new MovementMotor(safe, headingDeg);
            h.prevMotorPos = safe;
            h.phase = LanePhase.Idle;
            h.activeSlot = LaneAbilitySlot.None;
            h.phaseTimer = 0f;
            h.phaseDuration = 0f;
            h.cdQ = 0f;
            h.cdW = 0f;
            h.cdE = 0f;
            h.cdR = 0f;
            h.stunTimer = 0f;
            h.slowTimer = 0f;
            h.slowAmount = 0f;
            h.curseTimer = 0f;
            h.curseStacks = 0;
            h.wardTimer = 0f;
            h.invisible = false;
            h.invisTimer = 0f;
            h.swordStacks = 0;
            h.swordDebuffStacks = 0;
            h.laserStacks = 0;
            h.rQueue.Clear();
            h.rStrikeIndex = 0;
            h.twinSecondPending = false;
            h.lowManaPopupCd = 0f;
            ClearAttackAndRoute(h);
            RecalcHeroStats(h, preserveHpRatio: false);
            h.hp = Mathf.Clamp(h.maxHp * Mathf.Clamp01(hpFraction), 1f, h.maxHp);
            return h.id;
        }

        public void SetPreviewHeroPosition(int heroId, Vector2 pos, float headingDeg = 90f)
        {
            HeroState h = FindHeroById(heroId);
            if (h == null) return;
            Vector2 safe = map.NearestWalkable(pos, BlueMainAlive(), RedMainAlive());
            h.motor = new MovementMotor(safe, headingDeg);
            h.prevMotorPos = safe;
            ClearAttackAndRoute(h);
        }

        public void SetPreviewHeroPosition(LaneTeam team, Vector2 pos, float headingDeg = 90f)
        {
            HeroState h = GetHero(team);
            if (h != null) SetPreviewHeroPosition(h.id, pos, headingDeg);
        }

        public int SpawnPreviewDummyMinion(LaneTeam team, Vector2 pos, bool ranged = false, float maxHp = 800f, float hpFraction = 1f)
        {
            Vector2 safe = map.ClampInsideLane(pos);
            float hp = Mathf.Clamp(maxHp * Mathf.Clamp01(hpFraction), 1f, maxHp);
            var m = new MinionState
            {
                id = AllocId(),
                team = team,
                ranged = ranged,
                motor = new MovementMotor(safe, team == LaneTeam.Blue ? 90f : 270f),
                hp = hp,
                maxHp = maxHp,
                isPreviewDummy = true,
            };
            minions.Add(m);
            return m.id;
        }

        public int SpawnPreviewOrb(LaneTeam team, Vector2 pos)
        {
            HeroState owner = GetHero(team);
            Vector2 safe = map.ClampInsideLane(pos);
            int id = AllocId();
            orbs.Add(new OrbState
            {
                id = id,
                ownerTeam = team,
                ownerHeroId = owner.id,
                pos = safe,
                timeLeft = tuning.luisOrbDuration,
                duration = tuning.luisOrbDuration,
            });
            PushEvent(LaneEventKind.LuisOrbSpawn, team, safe, Vector2.up, tuning.luisOrbPickupRadius, 0f, string.Empty);
            return id;
        }

        public void GrantPreviewItem(LaneTeam team, int itemId)
        {
            int canonical = LaneItems.MigrateItemId(itemId);
            if (!LaneItems.TryGet(canonical, out _)) return;
            HeroState h = GetHero(team);
            for (int i = 0; i < h.items.Length; i++)
            {
                if (h.items[i] == 0)
                {
                    h.items[i] = canonical;
                    RecalcHeroStats(h, preserveHpRatio: true);
                    return;
                }
            }
        }

        public void ClearPreviewItems(LaneTeam team)
        {
            HeroState h = GetHero(team);
            for (int i = 0; i < h.items.Length; i++) h.items[i] = 0;
            h.heatEntries.Clear();
            h.adaptiveScales.Clear();
            h.deferredDamage.Clear();
            h.deferredHeals.Clear();
            RecalcHeroStats(h, preserveHpRatio: true);
        }

        public void SetPreviewHeroHpFraction(LaneTeam team, float hpFraction)
        {
            HeroState h = GetHero(team);
            h.hp = Mathf.Clamp(h.maxHp * Mathf.Clamp01(hpFraction), 1f, h.maxHp);
        }

        public void SetPreviewHeroManaFraction(LaneTeam team, float manaFraction)
        {
            HeroState h = GetHero(team);
            if (h.maxMana > 0f)
            {
                h.mana = Mathf.Clamp(h.maxMana * Mathf.Clamp01(manaFraction), 0f, h.maxMana);
            }
        }

        public void SetPreviewOutOfCombatAge(LaneTeam team, float seconds)
        {
            GetHero(team).lastHeroDamageAge = Mathf.Max(0f, seconds);
        }

        public void SetPreviewFirstStrikeIdle(LaneTeam team, float seconds)
        {
            GetHero(team).firstStrikeIdleTimer = Mathf.Max(0f, seconds);
        }

        public void TriggerPreviewSlow(LaneTeam targetTeam, float slowFraction, float duration)
        {
            ApplySlowToHero(GetHero(targetTeam), slowFraction, duration);
        }

        public void TriggerPreviewDisplacement(LaneTeam targetTeam, Vector2 dir, float distance)
        {
            Vector2 safeDir = dir.sqrMagnitude > 0.0001f ? dir.normalized : Vector2.right;
            ApplyDisplacementToHero(GetHero(targetTeam), safeDir, distance, GetEnemyHero(targetTeam).id);
        }

        public void TriggerPreviewHeroDamage(
            LaneTeam attackerTeam,
            LaneTeam victimTeam,
            float rawDamage,
            bool isMagic = false,
            bool isTrueDamage = false,
            bool isBasicHit = false)
        {
            DamageFlags flags = isBasicHit ? (DamageFlags.BasicOrMinion | DamageFlags.OnHit) : DamageFlags.None;
            DealDamageToHero(
                GetHero(victimTeam),
                rawDamage,
                isMagic,
                isTrueDamage,
                GetHero(attackerTeam).id,
                attackerTeam,
                triggerMiravelWard: true,
                flags: flags);
        }

        public void TriggerPreviewMinionHitHero(LaneTeam targetTeam, float rawDamage)
        {
            LaneTeam enemyTeam = targetTeam == LaneTeam.Blue ? LaneTeam.Red : LaneTeam.Blue;
            DealDamageToHero(
                GetHero(targetTeam),
                rawDamage,
                isMagic: false,
                isTrueDamage: false,
                attackerHeroId: 0,
                attackerTeam: enemyTeam,
                triggerMiravelWard: false,
                flags: DamageFlags.BasicOrMinion);
        }

        public void TriggerPreviewHeal(LaneTeam team, float amount)
        {
            HealHero(GetHero(team), amount, HealSourceKind.AbilityOrItem);
        }

        public static float ResistanceFactor(float resistance)
        {
            return resistance >= 0f
                ? 100f / (100f + resistance)
                : 2f - 100f / (100f - resistance);
        }

        public static float CooldownFactor(float abilityHaste)
        {
            return 100f / (100f + Mathf.Max(0f, abilityHaste));
        }

        public void EnqueueOrApplyOrder(LaneOrder order)
        {
            if (gameOver) return;
            HeroState resolvedActor = order.actorHeroId > 0 ? (FindHeroById(order.actorHeroId) ?? GetHero(order.team)) : GetHero(order.team);
            if (order.kind == LaneOrderKind.LevelAbility)
            {
                TryLevelAbility(resolvedActor, (LaneAbilitySlot)order.param);
                return;
            }
            if (order.kind == LaneOrderKind.BuyItem)
            {
                TryBuyItem(resolvedActor, order.param, out _);
                return;
            }
            if (order.kind == LaneOrderKind.BuyItemSmart)
            {
                TryBuyItemSmart(resolvedActor, order.param, out _, out _);
                return;
            }
            if (order.kind == LaneOrderKind.SellItem)
            {
                TrySellItem(resolvedActor, order.param, out _);
                return;
            }
            if (order.kind == LaneOrderKind.UndoShop)
            {
                TryUndoShop(resolvedActor, out _);
                return;
            }
            if (order.kind == LaneOrderKind.Recall)
            {
                TryStartRecall(resolvedActor);
                return;
            }
            if (order.kind == LaneOrderKind.TimingCheck)
            {
                ProcessTimingCheckOrder(resolvedActor);
                return;
            }

            if (order.kind == LaneOrderKind.DestroyTree)
            {
                CancelRecall(resolvedActor);
                if (order.targetId > 0) map.DestroyTree(order.targetId);
                else
                {
                    DynamicTreeState nearest = map.FindNearestAliveTree(order.point, 2.2f);
                    if (nearest != null) map.DestroyTree(nearest.id);
                }
                return;
            }
            if (order.kind == LaneOrderKind.RegrowTrees)
            {
                if (map.NavGrid != null) map.TickTrees(tuning.treeRegrowthSeconds + 1f, IsAreaOccupiedByLivingUnit);
                return;
            }
            if (order.kind == LaneOrderKind.SetSpeedPreset)
            {
                float targetRef = order.param > 0 ? order.param / 100f : LaneRulesetPresets.StandardReferenceSpeed;
                LaneRulesetPresets.ApplyReferenceMoveSpeed(tuning, targetRef);
                for (int i = 0; i < heroes.Count; i++) RecalcHeroStats(heroes[i], preserveHpRatio: true);
                return;
            }
            if (order.kind == LaneOrderKind.DevGrantGold || order.kind == LaneOrderKind.DevGrantXp ||
                order.kind == LaneOrderKind.DevResetCooldowns || order.kind == LaneOrderKind.DevSpawnWave ||
                order.kind == LaneOrderKind.DevSpawnObjective)
            {
                if (!allowDevCheats) return;
                if (order.kind == LaneOrderKind.DevGrantGold)
                {
                    resolvedActor.goldExact += order.param > 0 ? order.param : 1000f;
                }
                else if (order.kind == LaneOrderKind.DevGrantXp)
                {
                    GrantHeroXp(resolvedActor, order.param > 0 ? order.param : 1000f);
                }
                else if (order.kind == LaneOrderKind.DevResetCooldowns)
                {
                    resolvedActor.cdQ = 0f; resolvedActor.cdW = 0f; resolvedActor.cdE = 0f; resolvedActor.cdR = 0f;
                    if (resolvedActor.phase != LanePhase.Dead)
                    {
                        resolvedActor.hp = resolvedActor.maxHp;
                        if (resolvedActor.maxMana > 0f) resolvedActor.mana = resolvedActor.maxMana;
                    }
                }
                else if (order.kind == LaneOrderKind.DevSpawnWave)
                {
                    waveNumber++;
                    SpawnWaveForTeam(LaneTeam.Blue);
                    SpawnWaveForTeam(LaneTeam.Red);
                }
                else if (order.kind == LaneOrderKind.DevSpawnObjective)
                {
                    ForceSpawnMajorObjectiveForTest(order.param == 0 ? MajorObjectiveKind.Siege : MajorObjectiveKind.Prosperity);
                }
                return;
            }

            HeroState h = order.actorHeroId > 0 ? (FindHeroById(order.actorHeroId) ?? GetHero(order.team)) : GetHero(order.team);

            bool isUnitCommand = order.kind == LaneOrderKind.Stop ||
                                 order.kind == LaneOrderKind.Move ||
                                 order.kind == LaneOrderKind.AttackMove ||
                                 order.kind == LaneOrderKind.AttackHero ||
                                 order.kind == LaneOrderKind.AttackMinion ||
                                 order.kind == LaneOrderKind.AttackTower ||
                                 order.kind == LaneOrderKind.AttackMonster ||
                                 order.kind == LaneOrderKind.AttackWard;

            if (isUnitCommand && order.unitIds != null && order.unitIds.Length > 0)
            {
                var seen = new HashSet<int>();
                for (int i = 0; i < order.unitIds.Length; i++)
                {
                    int uid = order.unitIds[i];
                    if (!seen.Add(uid)) continue;

                    if (uid == h.id)
                    {
                        ProcessHeroOrder(h, order);
                    }
                    else if (TryFindAuthorizedControllableIllusion(order.team, h.id, uid, out IllusionState ill))
                    {
                        ApplyControllableIllusionOrder(ill, order);
                    }
                }
                return;
            }

            ProcessHeroOrder(h, order);
        }

        private void ProcessHeroOrder(HeroState h, LaneOrder order)
        {
            if (h.phase == LanePhase.Dead)
            {
                return;
            }

            HeroControlProfile profile = HeroControlCatalog.ForHero(h.heroId);

            if (order.kind == LaneOrderKind.Stop)
            {
                CancelRecall(h);
                if (!profile.SupportsStop)
                {
                    return;
                }
                CancelChannelIfInterrupted(h, byMoveOrOrder: true);
                if (h.phase == LanePhase.Windup)
                {
                    h.phase = LanePhase.Idle;
                    h.activeSlot = LaneAbilitySlot.None;
                    h.twinSecondPending = false;
                }
                ClearAttackAndRoute(h);
                h.bufferedOrder = null;
                h.bufferedOrderTimer = 0f;
                return;
            }

            if (order.kind == LaneOrderKind.AttackMove ||
                order.kind == LaneOrderKind.AttackHero ||
                order.kind == LaneOrderKind.AttackMinion ||
                order.kind == LaneOrderKind.AttackTower ||
                order.kind == LaneOrderKind.AttackMonster ||
                order.kind == LaneOrderKind.AttackWard)
            {
                if (!profile.SupportsBasicAttack)
                {
                    return;
                }
            }

            // Ogre R channel accepts Q and W combo inputs directly!
            if (h.heroId == LaneHeroId.Ogre && h.phase == LanePhase.Channeling && h.activeSlot == LaneAbilitySlot.R)
            {
                if (order.kind == LaneOrderKind.CastQ || order.kind == LaneOrderKind.CastW)
                {
                    if (h.rQueue.Count < tuning.ogreRMaxStrikes)
                    {
                        Vector2 dir = DirectionTo(h.motor.Position, order.point, h.aimDir);
                        h.rQueue.Add((order.kind == LaneOrderKind.CastQ ? LaneAbilitySlot.Q : LaneAbilitySlot.W, dir));
                        h.aimDir = dir;
                    }
                    return;
                }
            }

            bool isCast = order.kind >= LaneOrderKind.CastQ && order.kind <= LaneOrderKind.CastR;

            if (h.stunTimer > 0f && !IsCcImmune(h))
            {
                if (isCast)
                {
                    h.bufferedOrder = order;
                    h.bufferedOrderTimer = 0.25f;
                }
                return;
            }
            if (isCast && h.silenceTimer > 0f && !IsCcImmune(h))
            {
                return;
            }
            if (h.rootTimer > 0f && (order.kind == LaneOrderKind.Move || order.kind == LaneOrderKind.AttackMove))
            {
                h.motor.Stop();
            }

            // Bomb Planter Barricade Run: only R (cancel) is accepted via ProcessHeroOrder; all other hero actions blocked
            if (h.heroId == LaneHeroId.BombPlanter && h.phase == LanePhase.BarricadeRun)
            {
                if (order.kind == LaneOrderKind.CastR)
                {
                    EndBombPlanterBarricadeRun(h, cancelled: true);
                }
                return;
            }

            // Miravel R channel & Bomb Planter E Provocation channel are interrupted by movement, attacks, stop, or other abilities
            if ((h.heroId == LaneHeroId.Miravel && h.phase == LanePhase.Channeling && h.activeSlot == LaneAbilitySlot.R) ||
                (h.heroId == LaneHeroId.BombPlanter && h.phase == LanePhase.Channeling && h.activeSlot == LaneAbilitySlot.E))
            {
                LaneOrderKind selfCast = h.heroId == LaneHeroId.Miravel ? LaneOrderKind.CastR : LaneOrderKind.CastE;
                if (order.kind != selfCast)
                {
                    InterruptChannel(h);
                }
                else
                {
                    return;
                }
            }

            // Ability casts immediately cancel basic-attack windup or basic backswing so spells never feel eaten
            if (isCast && (h.phase == LanePhase.Windup || (h.phase == LanePhase.Recover && h.activeSlot == LaneAbilitySlot.None)))
            {
                h.phase = LanePhase.Idle;
                h.twinSecondPending = false;
            }

            // Buffer cast requests briefly during another ability cast, channel, dash, or ability recovery
            if (isCast && (h.phase == LanePhase.Casting || h.phase == LanePhase.Channeling ||
                           h.phase == LanePhase.ComboSeq || h.phase == LanePhase.ExecuteDash ||
                           (h.phase == LanePhase.Recover && h.activeSlot != LaneAbilitySlot.None)))
            {
                h.bufferedOrder = order;
                h.bufferedOrderTimer = 0.30f;
                return;
            }

            ApplyOrderImmediate(h, order);
        }

        private bool TryFindAuthorizedControllableIllusion(LaneTeam team, int ownerHeroId, int unitId, out IllusionState found)
        {
            for (int i = 0; i < illusions.Count; i++)
            {
                IllusionState ill = illusions[i];
                if (ill.id == unitId &&
                    ill.team == team &&
                    ill.ownerHeroId == ownerHeroId &&
                    !ill.isLaserDecoy &&
                    ill.hp > 0f)
                {
                    found = ill;
                    return true;
                }
            }
            found = null;
            return false;
        }

        private void ApplyControllableIllusionOrder(IllusionState ill, LaneOrder order)
        {
            if (order.kind == LaneOrderKind.Stop)
            {
                ill.motor.Stop();
                ill.dest = ill.motor.Position;
                return;
            }

            Vector2 rawPoint = order.point;
            if (order.kind == LaneOrderKind.AttackHero ||
                order.kind == LaneOrderKind.AttackMinion ||
                order.kind == LaneOrderKind.AttackTower)
            {
                LaneTargetKind tk = order.kind == LaneOrderKind.AttackHero
                    ? LaneTargetKind.Hero
                    : (order.kind == LaneOrderKind.AttackMinion ? LaneTargetKind.Minion : LaneTargetKind.Tower);
                if (IsValidHostileTarget(ill.team, tk, order.targetId, out Vector2 tPos, out _))
                {
                    rawPoint = tPos;
                }
            }

            Vector2 safePos = map.NearestWalkable(ill.motor.Position, BlueMainAlive(), RedMainAlive());
            if ((safePos - ill.motor.Position).sqrMagnitude > 0.0025f)
            {
                ill.motor.SetPositionPreserveSpeed(safePos);
            }

            Vector2 dest = map.NearestWalkable(map.ClampInsideLane(rawPoint), BlueMainAlive(), RedMainAlive());
            ill.dest = dest;
            if (Vector2.Distance(ill.motor.Position, dest) > 0.12f)
            {
                map.SetMotorDestination(ill.motor, dest, BlueMainAlive(), RedMainAlive());
            }
            else
            {
                ill.motor.Stop();
            }
        }

        private void ApplyOrderImmediate(HeroState h, LaneOrder order)
        {
            if (h.phase == LanePhase.Dead) return;
            if (order.kind == LaneOrderKind.Recall)
            {
                TryStartRecall(h);
                return;
            }
            if (h.phase == LanePhase.Recalling)
            {
                CancelRecall(h);
            }

            switch (order.kind)
            {
                case LaneOrderKind.Move:
                    if (h.heroId == LaneHeroId.LaserShooter && h.phase == LanePhase.Channeling && h.activeSlot == LaneAbilitySlot.R)
                    {
                        ClearAttackIntent(h);
                        TryRouteHero(h, order.point);
                        break;
                    }
                    if (IsBusyCasting(h)) return;
                    if (h.phase == LanePhase.Windup || (h.phase == LanePhase.Recover && h.activeSlot == LaneAbilitySlot.None))
                    {
                        h.phase = LanePhase.Idle;
                        h.activeSlot = LaneAbilitySlot.None;
                        h.twinSecondPending = false;
                    }
                    ClearAttackIntent(h);
                    TryRouteHero(h, order.point);
                    break;

                case LaneOrderKind.AttackMove:
                {
                    if (IsBusyCasting(h)) return;
                    Vector2 clamped = map.ClampInsideLane(order.point);
                    PushEvent(LaneEventKind.AttackMoveRing, h.team, clamped, h.aimDir, 0.9f, 0f, string.Empty);

                    bool found = TryAcquireTargetNear(h, clamped, tuning.attackMoveScanRadius, out LaneTargetKind foundKind, out int foundId);
                    if (!found)
                    {
                        float selfScan = Mathf.Max(GetBaseBasicRange(h.heroId) + 1.8f, 4.8f);
                        found = TryAcquireTargetNear(h, h.motor.Position, selfScan, out foundKind, out foundId);
                    }

                    if (found)
                    {
                        bool sameTarget = h.attackTargetKind == foundKind && h.attackTargetId == foundId;
                        bool inBasicWindup = h.phase == LanePhase.Windup;
                        bool inBasicRecover = h.phase == LanePhase.Recover && h.activeSlot == LaneAbilitySlot.None;

                        h.isAttackMoving = true;
                        h.attackMoveDest = clamped;

                        if (inBasicWindup && (sameTarget || h.twinSecondPending))
                        {
                            break;
                        }
                        if (inBasicRecover)
                        {
                            h.attackTargetKind = foundKind;
                            h.attackTargetId = foundId;
                            break;
                        }
                        if (inBasicWindup && !sameTarget)
                        {
                            h.phase = LanePhase.Idle;
                            h.activeSlot = LaneAbilitySlot.None;
                            h.twinSecondPending = false;
                        }
                        h.attackTargetKind = foundKind;
                        h.attackTargetId = foundId;
                    }
                    else
                    {
                        if (h.phase == LanePhase.Windup || (h.phase == LanePhase.Recover && h.activeSlot == LaneAbilitySlot.None))
                        {
                            h.phase = LanePhase.Idle;
                            h.activeSlot = LaneAbilitySlot.None;
                            h.twinSecondPending = false;
                        }
                        ClearAttackIntent(h);
                        h.isAttackMoving = true;
                        h.attackMoveDest = clamped;
                        TryRouteHero(h, clamped);
                    }
                    break;
                }

                case LaneOrderKind.AttackHero:
                case LaneOrderKind.AttackMinion:
                case LaneOrderKind.AttackTower:
                case LaneOrderKind.AttackMonster:
                case LaneOrderKind.AttackWard:
                    if (IsBusyCasting(h)) return;
                    LaneTargetKind tk = order.kind == LaneOrderKind.AttackHero
                        ? LaneTargetKind.Hero
                        : (order.kind == LaneOrderKind.AttackMinion ? LaneTargetKind.Minion
                        : (order.kind == LaneOrderKind.AttackMonster ? LaneTargetKind.Monster
                        : (order.kind == LaneOrderKind.AttackWard ? LaneTargetKind.Ward : LaneTargetKind.Tower)));
                    if (!IsValidHostileTarget(h.team, tk, order.targetId, out Vector2 tPos, out _))
                    {
                        TryRouteHero(h, order.point);
                        return;
                    }
                    h.isAttackMoving = false;
                    h.attackTargetKind = tk;
                    h.attackTargetId = order.targetId;
                    break;

                case LaneOrderKind.PlaceObserverWard:
                    TryPlaceWard(h, order.point, isSentry: false, out _);
                    break;
                case LaneOrderKind.PlaceSentryWard:
                    TryPlaceWard(h, order.point, isSentry: true, out _);
                    break;

                case LaneOrderKind.CastQ:
                    TryCastAbility(h, LaneAbilitySlot.Q, order.point);
                    break;
                case LaneOrderKind.CastW:
                    TryCastAbility(h, LaneAbilitySlot.W, order.point);
                    break;
                case LaneOrderKind.CastE:
                    TryCastAbility(h, LaneAbilitySlot.E, order.point);
                    break;
                case LaneOrderKind.CastR:
                    TryCastAbility(h, LaneAbilitySlot.R, order.point);
                    break;
            }
        }

        public bool TryLevelAbility(LaneTeam team, LaneAbilitySlot slot) => TryLevelAbility(GetHero(team), slot);

        private bool TryLevelAbility(HeroState h, LaneAbilitySlot slot)
        {
            if (gameOver || !CanLevelAbilitySlot(h, slot)) return false;

            switch (slot)
            {
                case LaneAbilitySlot.Q:
                    h.rankQ++;
                    break;
                case LaneAbilitySlot.W:
                    h.rankW++;
                    break;
                case LaneAbilitySlot.E:
                    h.rankE++;
                    break;
                case LaneAbilitySlot.R:
                    h.rankR++;
                    break;
                default:
                    return false;
            }

            h.skillPoints--;
            RecalcHeroStats(h, preserveHpRatio: true);
            return true;
        }

        public bool TryBuyItem(LaneTeam team, int itemId, out string reason) => TryBuyItem(GetHero(team), itemId, out reason);

        private bool TryBuyItem(HeroState h, int itemId, out string reason)
        {
            if (gameOver || h == null)
            {
                reason = "Match ended.";
                return false;
            }
            int goldInt = Mathf.FloorToInt(h.goldExact);
            PurchasePlan plan = LaneItems.ResolvePurchase(itemId, h.items, goldInt, tuning.isStandardMode);
            if (!plan.ValidItem)
            {
                reason = plan.Reason;
                return false;
            }

            bool inFountain = h.phase == LanePhase.Dead || map.IsInFountain(h.team, h.motor.Position);
            if (!inFountain)
            {
                reason = "Shop only open inside your Fountain or while respawning.";
                return false;
            }

            if (plan.TargetItem.IsStarter && tuning.isStandardMode)
            {
                if (tuning.isStandardMode && baseGatesOpen)
                {
                    reason = "Starter item selection became permanent when base gates opened (-30s).";
                    return false;
                }
                if (h.starterItemId != 0)
                {
                    reason = "Dedicated Starter Slot already filled (use Undo before -30s to change).";
                    return false;
                }
                if (goldInt < plan.TargetItem.Cost)
                {
                    reason = $"Need {plan.TargetItem.Cost}g (have {goldInt}g).";
                    return false;
                }
                PushShopUndoSnapshot(h);
                h.starterItemId = plan.TargetItem.Id;
                h.goldExact -= plan.TargetItem.Cost;
                RecalcHeroStats(h, preserveHpRatio: true);
                PushEvent(LaneEventKind.Purchase, h.team, h.motor.Position, Vector2.up, 1f, plan.TargetItem.Cost, plan.TargetItem.Name);
                reason = $"Equipped Starter: {plan.TargetItem.Name}.";
                return true;
            }

            if (!plan.CanPurchase)
            {
                reason = plan.Reason;
                return false;
            }

            int targetSlot = -1;
            if (plan.ConsumedSlots.Count > 0)
            {
                targetSlot = plan.ConsumedSlots[0];
            }
            else
            {
                for (int i = 0; i < h.items.Length; i++)
                {
                    if (h.items[i] == 0)
                    {
                        targetSlot = i;
                        break;
                    }
                }
            }

            if (targetSlot < 0)
            {
                reason = "Inventory full (6/6).";
                return false;
            }

            PushShopUndoSnapshot(h);
            for (int c = 0; c < plan.ConsumedSlots.Count; c++)
            {
                h.items[plan.ConsumedSlots[c]] = 0;
            }

            h.items[targetSlot] = plan.TargetItem.Id;
            h.goldExact -= plan.RemainingCost;
            RecalcHeroStats(h, preserveHpRatio: true);
            PushEvent(LaneEventKind.Purchase, h.team, h.motor.Position, Vector2.up, 1f, plan.RemainingCost, plan.TargetItem.Name);
            reason = plan.ConsumedSlots.Count > 0 && plan.RemainingCost < plan.BaseCost
                ? $"Upgraded to {plan.TargetItem.Name} ({plan.RemainingCost}g)."
                : $"Bought {plan.TargetItem.Name}.";
            return true;
        }

        public bool TryBuyItemSmart(LaneTeam team, int itemId, out string reason, out List<int> boughtIds) =>
            TryBuyItemSmart(GetHero(team), itemId, out reason, out boughtIds);

        private bool TryBuyItemSmart(HeroState h, int itemId, out string reason, out List<int> boughtIds)
        {
            boughtIds = new List<int>();
            if (gameOver || h == null)
            {
                reason = "Match ended.";
                return false;
            }
            bool inFountain = h.phase == LanePhase.Dead || map.IsInFountain(h.team, h.motor.Position);
            if (!inFountain)
            {
                reason = "Shop only open inside your Fountain or while respawning.";
                return false;
            }

            int goldInt = Mathf.FloorToInt(h.goldExact);
            if (LaneItems.TryGet(itemId, out LaneItemDef rawDef, tuning.isStandardMode) && rawDef.IsStarter && tuning.isStandardMode)
            {
                bool boughtStarter = TryBuyItem(h, rawDef.Id, out reason);
                if (boughtStarter) boughtIds.Add(rawDef.Id);
                return boughtStarter;
            }
            AutoPurchasePlan auto = LaneItems.ResolveAutoPurchase(itemId, h.items, goldInt, tuning.isStandardMode);
            if (!auto.ValidItem || !auto.CanBuyAnything)
            {
                reason = auto.Reason;
                return false;
            }

            PushShopUndoSnapshot(h);
            bool prevSuppress = suppressUndoPush;
            suppressUndoPush = true;
            try
            {
                for (int i = 0; i < auto.StepItemIds.Count; i++)
                {
                    int stepId = auto.StepItemIds[i];
                    if (!TryBuyItem(h, stepId, out string stepReason))
                    {
                        if (boughtIds.Count == 0)
                        {
                            if (h.shopUndoStack.Count > 0) h.shopUndoStack.Pop();
                            reason = stepReason;
                            return false;
                        }
                        break;
                    }
                    boughtIds.Add(stepId);
                }
            }
            finally
            {
                suppressUndoPush = prevSuppress;
            }
            if (boughtIds.Count == 0 && h.shopUndoStack.Count > 0) h.shopUndoStack.Pop();

            reason = auto.Reason;
            return boughtIds.Count > 0;
        }

        public bool TrySellItem(LaneTeam team, int slotIndex, out string reason) => TrySellItem(GetHero(team), slotIndex, out reason);

        private bool TrySellItem(HeroState h, int slotIndex, out string reason)
        {
            if (gameOver || h == null)
            {
                reason = "Match ended.";
                return false;
            }
            if (slotIndex < 0 || slotIndex >= h.items.Length)
            {
                reason = "Invalid inventory slot.";
                return false;
            }
            int itemId = h.items[slotIndex];
            if (itemId == 0 || !LaneItems.TryGet(itemId, out LaneItemDef item, tuning.isStandardMode))
            {
                reason = "Slot is empty.";
                return false;
            }

            bool inFountain = h.phase == LanePhase.Dead || map.IsInFountain(h.team, h.motor.Position);
            if (!inFountain)
            {
                reason = "Items can only be sold inside your Fountain or while respawning.";
                return false;
            }

            PushShopUndoSnapshot(h);
            int refund = LaneItems.SellRefund(item.Cost);
            h.items[slotIndex] = 0;
            h.goldExact += refund;
            RecalcHeroStats(h, preserveHpRatio: true);
            PushEvent(LaneEventKind.Purchase, h.team, h.motor.Position, Vector2.up, 1f, refund, $"Sold +{refund}g");
            reason = $"Sold {item.Name} (+{refund}g).";
            return true;
        }

        public void Tick(float dt)
        {
            if (dt <= 0f || gameOver) return;
            tickCount++;
            matchTime += dt;
            events.Clear();
            if (pendingOrderEvents.Count > 0)
            {
                events.AddRange(pendingOrderEvents);
                pendingOrderEvents.Clear();
            }
            laserBeams.Clear();

            inTick = true;
            try
            {
                if (bannerTimer > 0f)
                {
                    bannerTimer = Mathf.Max(0f, bannerTimer - dt);
                    if (bannerTimer <= 0f) bannerText = string.Empty;
                }

                TickOpeningPhase();

                TickWaveSpawns(dt);
                TickJungleAndRiver(dt);
                TickWardsAndVision(dt);
                TickOrbs(dt);
                TickZones(dt);
                TickBombs(dt);
                map.TickTrees(dt, IsAreaOccupiedByLivingUnit);
                TickHeroes(dt);
                TickIllusions(dt);
                TickMinions(dt);
                TickTimingChecksAndBarricades(dt);
                ResolveUnitBodyBlocking();
                TickTowers(dt);
                TickProjectiles(dt);
                if ((tickCount % 30) == 0)
                {
                    UpdateLanePressureTelemetry();
                }
            }
            finally
            {
                inTick = false;
            }
        }

        private void UpdateLanePressureTelemetry()
        {
            Vector2 bF = map.FountainPos(LaneTeam.Blue);
            Vector2 rF = map.FountainPos(LaneTeam.Red);
            Vector2 axisVec = rF - bF;
            float span = axisVec.magnitude;
            if (span < 10f) return;
            Vector2 axis = axisVec / span;
            Vector2 mid = 0.5f * (bF + rF);
            float halfLen = 0.5f * span;

            for (int hi = 0; hi < heroes.Count; hi++)
            {
                HeroState h = heroes[hi];
                if (h.phase == LanePhase.Dead || map.IsInFountain(h.team, h.motor.Position)) continue;
                float p = Mathf.Clamp(Vector2.Dot(h.motor.Position - mid, axis) / halfLen, -1f, 1f);
                float forward = h.team == LaneTeam.Blue ? p : -p;
                if (forward <= 0.05f) continue;

                bool hasWaveSupport = false;
                for (int mi = 0; mi < minions.Count; mi++)
                {
                    MinionState m = minions[mi];
                    if (m.team == h.team && m.hp > 0f && (m.motor.Position - h.motor.Position).sqrMagnitude <= 144f)
                    {
                        hasWaveSupport = true;
                        break;
                    }
                }
                if (!hasWaveSupport)
                {
                    for (int ti = 0; ti < towers.Count; ti++)
                    {
                        TowerState tw = towers[ti];
                        if (tw.team != h.team && tw.alive && !tw.invulnerable && (tw.pos - h.motor.Position).sqrMagnitude <= 144f)
                        {
                            hasWaveSupport = true;
                            break;
                        }
                    }
                }
                if (hasWaveSupport)
                {
                    h.telemetry.lanePressureScore += forward;
                }
            }
        }

        private void ClearAttackIntent(HeroState h)
        {
            h.attackTargetKind = LaneTargetKind.None;
            h.attackTargetId = 0;
            h.isAttackMoving = false;
        }

        private void ClearAttackAndRoute(HeroState h)
        {
            ClearAttackIntent(h);
            h.motor.Stop();
        }

        private static bool IsBusyCasting(HeroState h)
        {
            return h.phase == LanePhase.Casting ||
                   h.phase == LanePhase.Channeling ||
                   h.phase == LanePhase.ComboSeq ||
                   h.phase == LanePhase.ExecuteDash ||
                   h.phase == LanePhase.BarricadeRun;
        }

        private bool IsCcImmune(HeroState h)
        {
            if (h == null) return false;
            if (h.invulnerableTimer > 0f || h.unstoppableActive || h.unstoppableTimer > 0f) return true;
            if (h.heroId != LaneHeroId.Ogre) return false;
            if (h.phase == LanePhase.Casting || h.phase == LanePhase.Channeling || h.phase == LanePhase.ComboSeq)
            {
                return true;
            }
            return tuning.ogreImmuneDuringRecovery && h.phase == LanePhase.Recover && h.activeSlot != LaneAbilitySlot.None;
        }

        private void RecordAlliedHelper(HeroState beneficiary, int helperHeroId)
        {
            if (beneficiary == null || helperHeroId <= 0 || beneficiary.id == helperHeroId) return;
            HeroState helper = FindHeroById(helperHeroId);
            if (helper == null || helper.team != beneficiary.team || helper.phase == LanePhase.Dead) return;
            beneficiary.recentAlliedHelpers[helperHeroId] = matchTime;
        }

        private void RecordEnemyAssistTouch(HeroState victim, int attackerHeroId)
        {
            if (victim == null || attackerHeroId <= 0) return;
            HeroState attacker = FindHeroById(attackerHeroId);
            if (attacker == null || attacker.team == victim.team) return;
            victim.recentEnemyDamagers[attackerHeroId] = matchTime;
        }

        private void TryRouteHero(HeroState h, Vector2 destination)
        {
            if (h.rootTimer > 0f && !IsCcImmune(h))
            {
                h.motor.Stop();
                return;
            }
            Func<Vector2, bool> extra = GetHeroExtraBlockedPredicate(h);
            Vector2 safePos = map.NearestWalkable(h.motor.Position, BlueMainAlive(), RedMainAlive(), extra);
            if ((safePos - h.motor.Position).sqrMagnitude > 0.0025f)
            {
                h.motor.SetPositionPreserveSpeed(safePos);
            }
            Vector2 safeDest = map.NearestWalkable(destination, BlueMainAlive(), RedMainAlive(), extra);
            map.SetMotorDestination(h.motor, safeDest, BlueMainAlive(), RedMainAlive(), extra);
        }

        private bool TryAcquireTargetNear(HeroState h, Vector2 searchCenter, float radius, out LaneTargetKind kind, out int targetId)
        {
            float bestDistSq = radius * radius;
            kind = LaneTargetKind.None;
            targetId = 0;

            for (int hi = 0; hi < heroes.Count; hi++)
            {
                HeroState enemy = heroes[hi];
                if (enemy.team == h.team || !IsHostileHeroTargetable(enemy)) continue;
                if (tuning.isStandardMode && !IsHeroVisibleToTeam(enemy, h.team)) continue;
                float dSq = (enemy.motor.Position - searchCenter).sqrMagnitude;
                if (dSq <= bestDistSq)
                {
                    bestDistSq = dSq;
                    kind = LaneTargetKind.Hero;
                    targetId = enemy.id;
                }
            }

            if (kind != LaneTargetKind.Hero)
            {
                for (int i = 0; i < illusions.Count; i++)
                {
                    IllusionState ill = illusions[i];
                    if (ill.team == h.team || ill.hp <= 0f) continue;
                    float dSq = (ill.motor.Position - searchCenter).sqrMagnitude;
                    if (dSq < bestDistSq)
                    {
                        bestDistSq = dSq;
                        kind = LaneTargetKind.Hero;
                        targetId = ill.id;
                    }
                }
            }

            for (int i = 0; i < minions.Count; i++)
            {
                MinionState m = minions[i];
                if (m.team == h.team || m.hp <= 0f) continue;
                if (tuning.isStandardMode && !IsPointVisibleToTeam(h.team, m.motor.Position, map.IsInsideBush(m.motor.Position, out int mBush), mBush, false)) continue;
                float dSq = (m.motor.Position - searchCenter).sqrMagnitude;
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    kind = LaneTargetKind.Minion;
                    targetId = m.id;
                }
            }

            for (int i = 0; i < monsters.Count; i++)
            {
                MonsterState mon = monsters[i];
                if (mon.hp <= 0f) continue;
                if (tuning.isStandardMode && !IsPointVisibleToTeam(h.team, mon.motor.Position, map.IsInsideBush(mon.motor.Position, out int mb), mb, false)) continue;
                float dSq = (mon.motor.Position - searchCenter).sqrMagnitude;
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    kind = LaneTargetKind.Monster;
                    targetId = mon.id;
                }
            }

            for (int i = 0; i < wards.Count; i++)
            {
                WardState w = wards[i];
                if (w.team == h.team || w.hp <= 0 || !IsWardVisibleToTeam(w, h.team)) continue;
                float dSq = (w.pos - searchCenter).sqrMagnitude;
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    kind = LaneTargetKind.Ward;
                    targetId = w.id;
                }
            }

            TowerState enemyTower = FindNearestEnemyStructure(h.team, searchCenter, radius + 3.0f, onlyVulnerable: true);
            if (enemyTower != null && enemyTower.alive)
            {
                float effectiveDist = Mathf.Max(0f, Vector2.Distance(enemyTower.pos, searchCenter) - GetStructureRadius(enemyTower));
                if (effectiveDist * effectiveDist < bestDistSq)
                {
                    kind = LaneTargetKind.Tower;
                    targetId = enemyTower.id;
                }
            }

            return kind != LaneTargetKind.None;
        }

        private bool IsHostileHeroTargetable(HeroState enemy)
        {
            return enemy != null && enemy.phase != LanePhase.Dead && enemy.phase != LanePhase.ExecuteDash && !enemy.invisible;
        }

        private bool IsValidHostileTarget(LaneTeam selfTeam, LaneTargetKind kind, int id, out Vector2 pos, out float radius)
        {
            pos = Vector2.zero;
            radius = 0.45f;

            switch (kind)
            {
                case LaneTargetKind.Hero:
                    HeroState enemy = FindHeroById(id);
                    if (enemy != null && enemy.team != selfTeam &&
                        enemy.phase != LanePhase.Dead && enemy.phase != LanePhase.ExecuteDash &&
                        (!enemy.invisible || (tuning.isStandardMode && IsPointUnderTrueSight(selfTeam, enemy.motor.Position))) &&
                        (!tuning.isStandardMode || IsHeroVisibleToTeam(enemy, selfTeam)))
                    {
                        pos = enemy.motor.Position;
                        radius = 0.52f;
                        return true;
                    }
                    // Also allow targeting active enemy illusions if matching ID
                    for (int i = 0; i < illusions.Count; i++)
                    {
                        if (illusions[i].id == id && illusions[i].team != selfTeam && illusions[i].hp > 0f)
                        {
                            pos = illusions[i].motor.Position;
                            radius = illusions[i].isLaserDecoy ? illusions[i].decoyRadius : 0.50f;
                            return true;
                        }
                    }
                    return false;

                case LaneTargetKind.Minion:
                    for (int i = 0; i < minions.Count; i++)
                    {
                        if (minions[i].id == id && minions[i].team != selfTeam && minions[i].hp > 0f)
                        {
                            pos = minions[i].motor.Position;
                            radius = 0.34f;
                            return true;
                        }
                    }
                    return false;

                case LaneTargetKind.Tower:
                {
                    TowerState tower = FindTowerById(id);
                    if (tower != null && tower.alive && tower.team != selfTeam)
                    {
                        pos = tower.pos;
                        radius = GetStructureRadius(tower);
                        return true;
                    }
                    return false;
                }

                case LaneTargetKind.Monster:
                {
                    MonsterState mon = FindMonsterById(id);
                    if (mon != null && mon.hp > 0f)
                    {
                        pos = mon.motor.Position;
                        radius = mon.radius;
                        return true;
                    }
                    return false;
                }

                case LaneTargetKind.Ward:
                {
                    WardState w = FindWardById(id);
                    if (w != null && w.team != selfTeam && w.hp > 0 && IsWardVisibleToTeam(w, selfTeam))
                    {
                        pos = w.pos;
                        radius = 0.30f;
                        return true;
                    }
                    return false;
                }
            }
            return false;
        }

        private static Vector2 DirectionTo(Vector2 from, Vector2 to, Vector2 fallback)
        {
            Vector2 delta = to - from;
            return delta.sqrMagnitude > 0.0001f ? delta.normalized : (fallback.sqrMagnitude > 0.0001f ? fallback.normalized : Vector2.right);
        }

        private static float AngleDegrees(Vector2 dir)
        {
            return Mathf.Atan2(dir.x, dir.y) * Mathf.Rad2Deg;
        }

        private void ApplyStunToHero(HeroState target, float duration, int attackerHeroId)
        {
            if (target.phase == LanePhase.Dead || target.phase == LanePhase.ExecuteDash) return;
            if (IsCcImmune(target))
            {
                PushEvent(LaneEventKind.CcBlocked, target.team, target.motor.Position, Vector2.up, 0.9f, 0f, "IMMUNE");
                return;
            }

            if (target.phase == LanePhase.Channeling)
            {
                InterruptChannel(target);
            }
            else if (target.phase == LanePhase.Recalling)
            {
                CancelRecall(target);
            }
            else if (target.phase == LanePhase.Windup)
            {
                target.phase = LanePhase.Idle;
                target.twinSecondPending = false;
            }
            else if (target.phase == LanePhase.Casting && target.heroId == LaneHeroId.LaserShooter && target.activeSlot == LaneAbilitySlot.E)
            {
                target.phase = LanePhase.Idle;
                target.activeSlot = LaneAbilitySlot.None;
                target.laserEStepPending = false;
            }

            float effDur = duration * (1f - Mathf.Clamp(target.tenacity, 0f, 0.75f));
            target.stunTimer = Mathf.Max(target.stunTimer, effDur);
            target.rStrikeInFollowthrough = false;
            target.motor.Stop();

            if (attackerHeroId > 0)
            {
                RecordEnemyAssistTouch(target, attackerHeroId);
                HeroState attacker = FindHeroById(attackerHeroId);
                if (attacker != null && attacker.team != target.team)
                {
                    attacker.telemetry.ccSecondsApplied += effDur;
                    attacker.telemetry.ccInstancesApplied++;
                    TriggerColossusShield(attacker);
                }
            }
        }

        private void ApplySlowToHero(HeroState target, float slowFraction, float duration, int attackerHeroId = 0)
        {
            if (target.phase == LanePhase.Dead || IsCcImmune(target)) return;
            float effectiveSlow = AdjustSlowForWeightlessness(target, slowFraction);
            float effDur = duration * (1f - Mathf.Clamp(target.tenacity, 0f, 0.75f));
            target.slowAmount = Mathf.Max(target.slowAmount, effectiveSlow);
            target.slowTimer = Mathf.Max(target.slowTimer, effDur);
            if (attackerHeroId > 0)
            {
                RecordEnemyAssistTouch(target, attackerHeroId);
                HeroState attacker = FindHeroById(attackerHeroId);
                if (attacker != null && attacker.team != target.team && effDur > 0f)
                {
                    attacker.telemetry.ccSecondsApplied += effDur * Mathf.Clamp01(effectiveSlow);
                    attacker.telemetry.ccInstancesApplied++;
                }
            }
        }

        private void ApplyRootToHero(HeroState target, float duration, int attackerHeroId = 0)
        {
            if (target == null || target.phase == LanePhase.Dead || target.phase == LanePhase.ExecuteDash) return;
            if (IsCcImmune(target))
            {
                PushEvent(LaneEventKind.CcBlocked, target.team, target.motor.Position, Vector2.up, 0.9f, 0f, "IMMUNE");
                return;
            }
            CancelRecall(target);
            float effDur = duration * (1f - Mathf.Clamp(target.tenacity, 0f, 0.75f));
            target.rootTimer = Mathf.Max(target.rootTimer, effDur);
            target.motor.Stop();
            if (attackerHeroId > 0)
            {
                RecordEnemyAssistTouch(target, attackerHeroId);
                HeroState attacker = FindHeroById(attackerHeroId);
                if (attacker != null && attacker.team != target.team && effDur > 0f)
                {
                    attacker.telemetry.ccSecondsApplied += effDur;
                    attacker.telemetry.ccInstancesApplied++;
                }
            }
        }

        private void ApplySilenceToHero(HeroState target, float duration, int attackerHeroId = 0)
        {
            if (target == null || target.phase == LanePhase.Dead || target.phase == LanePhase.ExecuteDash) return;
            if (IsCcImmune(target))
            {
                PushEvent(LaneEventKind.CcBlocked, target.team, target.motor.Position, Vector2.up, 0.9f, 0f, "IMMUNE");
                return;
            }
            if (target.phase == LanePhase.Channeling) InterruptChannel(target);
            CancelRecall(target);
            float effDur = duration * (1f - Mathf.Clamp(target.tenacity, 0f, 0.75f));
            target.silenceTimer = Mathf.Max(target.silenceTimer, effDur);
            if (attackerHeroId > 0)
            {
                RecordEnemyAssistTouch(target, attackerHeroId);
                HeroState attacker = FindHeroById(attackerHeroId);
                if (attacker != null && attacker.team != target.team && effDur > 0f)
                {
                    attacker.telemetry.ccSecondsApplied += effDur;
                    attacker.telemetry.ccInstancesApplied++;
                }
            }
        }

        private float AdjustSlowForWeightlessness(HeroState target, float slowFraction)
        {
            float clamped = Mathf.Clamp(slowFraction, 0f, 0.95f);
            if (target != null && target.HasPassive(ItemPassiveFlags.Weightlessness))
            {
                clamped *= (1f - Mathf.Clamp01(tuning.weightlessnessSlowReduction));
            }
            return clamped;
        }

        private void ComputeLaserWSlow(int totalShocks, int rankW, float elapsedSoFar, out float combinedSlow, out float remainingDuration)
        {
            float singleSlow = tuning.laserWSlowBase + tuning.laserWSlowPerRank * Mathf.Max(0, rankW - 1);
            if (totalShocks <= 1)
            {
                combinedSlow = singleSlow;
            }
            else
            {
                float extra = totalShocks - 1f;
                float hp = Mathf.Max(0.1f, tuning.laserWSlowOverlapHalfPoint);
                combinedSlow = singleSlow + (tuning.laserWSlowMaxCap - singleSlow) * (extra / (extra + hp));
            }
            float totalDur = tuning.laserWSlowDuration * Mathf.Sqrt(1f + tuning.laserWSlowDurSqrtK * Mathf.Max(0, totalShocks - 1));
            remainingDuration = Mathf.Max(0f, totalDur - Mathf.Max(0f, elapsedSoFar));
        }

        private void ApplyLaserWSlow(HeroState target, int hitsThisCast, int rankW, int attackerHeroId = 0)
        {
            if (target.phase == LanePhase.Dead || hitsThisCast <= 0) return;
            if (IsCcImmune(target))
            {
                PushEvent(LaneEventKind.CcBlocked, target.team, target.motor.Position, Vector2.up, 1.1f, 0f, "CC IMMUNE");
                return;
            }
            if (target.slowTimer <= 0f)
            {
                target.laserSlowOverlapCount = 0;
                target.laserSlowElapsed = 0f;
            }
            target.laserSlowOverlapCount += hitsThisCast;
            ComputeLaserWSlow(target.laserSlowOverlapCount, rankW, target.laserSlowElapsed, out float slowAmt, out float remDur);
            float effDur = remDur * (1f - Mathf.Clamp(target.tenacity, 0f, 0.75f));
            float adjSlow = AdjustSlowForWeightlessness(target, slowAmt);
            target.slowAmount = Mathf.Max(target.slowAmount, adjSlow);
            target.slowTimer = Mathf.Max(target.slowTimer, effDur);
            if (attackerHeroId > 0)
            {
                RecordEnemyAssistTouch(target, attackerHeroId);
                HeroState attacker = FindHeroById(attackerHeroId);
                if (attacker != null && attacker.team != target.team && effDur > 0f)
                {
                    attacker.telemetry.ccSecondsApplied += effDur * Mathf.Clamp01(adjSlow);
                    attacker.telemetry.ccInstancesApplied++;
                }
            }
        }

        private void ApplyLaserWSlow(MinionState target, int hitsThisCast, int rankW)
        {
            if (target.hp <= 0f || hitsThisCast <= 0) return;
            if (target.slowTimer <= 0f)
            {
                target.laserSlowOverlapCount = 0;
                target.laserSlowElapsed = 0f;
            }
            target.laserSlowOverlapCount += hitsThisCast;
            ComputeLaserWSlow(target.laserSlowOverlapCount, rankW, target.laserSlowElapsed, out float slowAmt, out float remDur);
            target.slowAmount = Mathf.Max(target.slowAmount, slowAmt);
            target.slowTimer = Mathf.Max(target.slowTimer, remDur);
        }

        public void GrantXpForTest(LaneTeam team, float amount)
        {
            GrantHeroXp(GetHero(team), amount);
        }

        public int SpawnCustomMinion(LaneTeam team, Vector2 pos, bool ranged = false, float customMaxHp = -1f)
        {
            Vector2 safe = map.NearestWalkable(pos, BlueMainAlive(), RedMainAlive());
            float hp = customMaxHp > 0f ? customMaxHp : (ranged ? tuning.minionMaxHpRanged : tuning.minionMaxHpMelee);
            int id = AllocId();
            int wpIdx = 1;
            if (tuning.isStandardMode)
            {
                Vector2[] wps = GetLaneWaypoints("Mid", team);
                if (wps != null && wps.Length >= 2)
                {
                    int bestIdx = 0;
                    float bestDistSq = float.MaxValue;
                    for (int i = 0; i < wps.Length; i++)
                    {
                        float dSq = (wps[i] - safe).sqrMagnitude;
                        if (dSq < bestDistSq)
                        {
                            bestDistSq = dSq;
                            bestIdx = i;
                        }
                    }
                    wpIdx = Mathf.Min(wps.Length - 1, bestIdx + 1);
                }
            }
            minions.Add(new MinionState
            {
                id = id,
                team = team,
                ranged = ranged,
                kind = ranged ? MinionKind.Ranged : MinionKind.Melee,
                laneId = "Mid",
                waypointIndex = wpIdx,
                flankSign = (id & 1) == 0 ? 1f : -1f,
                motor = new MovementMotor(safe, team == LaneTeam.Blue ? 90f : 270f),
                hp = hp,
                maxHp = hp,
            });
            return id;
        }

        private void ApplyDisplacementToHero(HeroState target, Vector2 dir, float distance, int attackerHeroId = 0)
        {
            if (target.phase == LanePhase.Dead || target.phase == LanePhase.ExecuteDash) return;
            if (IsCcImmune(target))
            {
                PushEvent(LaneEventKind.CcBlocked, target.team, target.motor.Position, Vector2.up, 0.9f, 0f, "IMMUNE");
                return;
            }

            if (target.phase == LanePhase.Channeling)
            {
                InterruptChannel(target);
            }
            CancelRecall(target);

            if (attackerHeroId > 0)
            {
                RecordEnemyAssistTouch(target, attackerHeroId);
                HeroState attacker = FindHeroById(attackerHeroId);
                if (attacker != null)
                {
                    if (attacker.team != target.team)
                    {
                        attacker.telemetry.ccSecondsApplied += 0.35f;
                        attacker.telemetry.ccInstancesApplied++;
                    }
                    TriggerColossusShield(attacker);
                }
            }

            if (target.HasPassive(ItemPassiveFlags.ImmovableMountain))
            {
                float resistFrac = Mathf.Clamp(tuning.immovableMountainFormula.Evaluate(1, target.strength), 0f, 0.90f);
                distance *= (1f - resistFrac);
            }

            Vector2 moved = map.PushOut(target.motor.Position, dir.normalized * distance, BlueMainAlive(), RedMainAlive(), GetHeroExtraBlockedPredicate(target));
            float heading = target.motor.HeadingDegrees;
            target.motor = new MovementMotor(moved, heading);
            target.prevMotorPos = moved;
            if (target.heroId == LaneHeroId.AllPassive)
            {
                // Forced displacement interrupts the current incomplete stationary second while preserving existing E stacks
                target.passiveEStationaryAccum = 0f;
            }

            // Resolve open question: does displacement break Swordsman's second Twin-Blade strike if knocked out of reach?
            if (tuning.swordsmanDisplaceCancelsSecondHit &&
                target.heroId == LaneHeroId.Swordsman &&
                target.twinSecondPending)
            {
                if (IsValidHostileTarget(target.team, (LaneTargetKind)target.twinTargetKind, target.twinTargetId, out Vector2 tPos, out float tRad))
                {
                    if (Vector2.Distance(moved, tPos) > tuning.swordsmanBasicRange + tRad + tuning.basicMotionBuffer * 0.5f)
                    {
                        target.twinSecondPending = false;
                    }
                }
                else
                {
                    target.twinSecondPending = false;
                }
            }
        }

        private void TriggerColossusShield(HeroState h)
        {
            if (h == null || h.phase == LanePhase.Dead || !h.HasPassive(ItemPassiveFlags.TitanAegis) || h.colossusCd > 0f) return;
            float shield = tuning.colossusShieldFormula.Evaluate(1, h.strength);
            float prevShield = h.shieldHp;
            h.shieldHp = Mathf.Max(h.shieldHp, shield);
            h.telemetry.shieldGranted += Mathf.Max(0f, h.shieldHp - prevShield);
            h.shieldTimer = 4.0f;
            h.colossusCd = 12.0f;
            PushEvent(LaneEventKind.LevelUp, h.team, h.motor.Position, Vector2.up, 1.2f, shield, $"SHIELD +{Mathf.RoundToInt(shield)}");
        }

        private HeroState FindHeroById(int heroId)
        {
            if (heroId <= 0) return null;
            for (int i = 0; i < heroes.Count; i++)
            {
                if (heroes[i].id == heroId) return heroes[i];
            }
            return null;
        }

        private float GetAdaptiveScalesBonus(HeroState target, int attackerHeroId)
        {
            if (target == null || !target.HasPassive(ItemPassiveFlags.AdaptiveScales) || attackerHeroId <= 0) return 0f;
            for (int i = 0; i < target.adaptiveScales.Count; i++)
            {
                AdaptiveScalesEntry e = target.adaptiveScales[i];
                if (e.attackerHeroId == attackerHeroId && e.stacks > 0)
                {
                    float maxBonus = tuning.adaptiveScalesMaxResistFormula.Evaluate(1, target.strength);
                    return maxBonus * (e.stacks / (e.stacks + Mathf.Max(0.1f, tuning.adaptiveScalesStackHalfPoint)));
                }
            }
            return 0f;
        }

        private void AddOrRefreshAdaptiveScales(HeroState target, int attackerHeroId)
        {
            if (target == null || !target.HasPassive(ItemPassiveFlags.AdaptiveScales) || attackerHeroId <= 0) return;
            for (int i = 0; i < target.adaptiveScales.Count; i++)
            {
                if (target.adaptiveScales[i].attackerHeroId == attackerHeroId)
                {
                    target.adaptiveScales[i].stacks = Mathf.Min(tuning.adaptiveScalesMaxStacks, target.adaptiveScales[i].stacks + 1);
                    target.adaptiveScales[i].holdTimer = tuning.adaptiveScalesHoldDuration;
                    target.adaptiveScales[i].decayAccum = 0f;
                    return;
                }
            }
            target.adaptiveScales.Add(new AdaptiveScalesEntry
            {
                attackerHeroId = attackerHeroId,
                stacks = 1,
                holdTimer = tuning.adaptiveScalesHoldDuration,
                decayAccum = 0f,
            });
        }

        private void AddOrRefreshHeat(List<HeatEntry> list, int ownerHeroId)
        {
            if (ownerHeroId <= 0) return;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].ownerHeroId == ownerHeroId)
                {
                    list[i].stacks = Mathf.Min(tuning.draconicHeatMaxStacks, list[i].stacks + 1);
                    list[i].holdTimer = tuning.draconicHeatHoldDuration;
                    list[i].decayAccum = 0f;
                    return;
                }
            }
            list.Add(new HeatEntry
            {
                ownerHeroId = ownerHeroId,
                stacks = 1,
                holdTimer = tuning.draconicHeatHoldDuration,
                decayAccum = 0f,
                dotAccum = 0f,
            });
        }

        private float ComputeTotalHeatShred(List<HeatEntry> list)
        {
            float total = 0f;
            float hp = Mathf.Max(0.1f, tuning.draconicHeatHalfPoint);
            for (int i = 0; i < list.Count; i++)
            {
                HeatEntry e = list[i];
                if (e.stacks <= 0) continue;
                HeroState owner = FindHeroById(e.ownerHeroId);
                float intel = owner != null ? owner.intelligence : 0f;
                total += tuning.moltenEdgeShredFormula.Evaluate(1, intel) * (e.stacks / (e.stacks + hp));
            }
            return total;
        }

        public static bool IsPointInBananaCrescent(Vector2 candidate, Vector2 attackerPos, Vector2 primaryPos, float intelligence, LaneTuning t)
        {
            LaneTuning cfg = t ?? new LaneTuning();
            Vector2 delta = primaryPos - attackerPos;
            Vector2 fwd = delta.sqrMagnitude > 0.0001f ? delta.normalized : Vector2.right;
            float outerR = cfg.bananaCrescentRadiusFormula.Evaluate(1, intelligence);
            Vector2 outerCenter = primaryPos + fwd * (outerR * 0.42f);
            float innerR = outerR * 0.78f;
            Vector2 innerCenter = primaryPos - fwd * (outerR * 0.20f);
            return (candidate - outerCenter).sqrMagnitude <= outerR * outerR &&
                   (candidate - innerCenter).sqrMagnitude > innerR * innerR;
        }

        private void TriggerBananaCrescent(HeroState attacker, LaneTargetKind primaryKind, int primaryId, Vector2 primaryPos)
        {
            if (attacker == null || !attacker.HasPassive(ItemPassiveFlags.CrescentStrike)) return;
            float coeff = tuning.bananaCrescentCoeffFormula.Evaluate(1, attacker.agility);
            float cleaveDmg = attacker.attackDamage * coeff;
            if (cleaveDmg <= 0f) return;

            Vector2 atkPos = attacker.motor.Position;
            Vector2 fwd = DirectionTo(atkPos, primaryPos, attacker.aimDir);
            float outerR = tuning.bananaCrescentRadiusFormula.Evaluate(1, attacker.intelligence);

            for (int hi = 0; hi < heroes.Count; hi++)
            {
                HeroState enemyHero = heroes[hi];
                if (enemyHero.team == attacker.team || enemyHero.phase == LanePhase.Dead) continue;
                if ((primaryKind != LaneTargetKind.Hero || enemyHero.id != primaryId) &&
                    IsPointInBananaCrescent(enemyHero.motor.Position, atkPos, primaryPos, attacker.intelligence, tuning))
                {
                    DealDamageToHero(enemyHero, cleaveDmg, isMagic: false, isTrueDamage: false, attacker.id, attacker.team,
                        triggerMiravelWard: false, flags: DamageFlags.None);
                }
            }

            for (int i = 0; i < illusions.Count; i++)
            {
                IllusionState ill = illusions[i];
                if (ill.team != attacker.team && ill.hp > 0f &&
                    (primaryKind != LaneTargetKind.Hero || ill.id != primaryId) &&
                    IsPointInBananaCrescent(ill.motor.Position, atkPos, primaryPos, attacker.intelligence, tuning))
                {
                    DealDamageToIllusion(ill, cleaveDmg, isMagic: false, attacker.id, attacker.team);
                }
            }

            for (int i = 0; i < minions.Count; i++)
            {
                MinionState m = minions[i];
                if (m.team != attacker.team && m.hp > 0f &&
                    (primaryKind != LaneTargetKind.Minion || m.id != primaryId) &&
                    IsPointInBananaCrescent(m.motor.Position, atkPos, primaryPos, attacker.intelligence, tuning))
                {
                    DealDamageToMinion(m, cleaveDmg, isMagic: false, attacker.id, attacker.team, isOnHit: false);
                }
            }

            for (int i = 0; i < monsters.Count; i++)
            {
                MonsterState mon = monsters[i];
                if (mon.hp > 0f &&
                    (primaryKind != LaneTargetKind.Monster || mon.id != primaryId) &&
                    IsPointInBananaCrescent(mon.motor.Position, atkPos, primaryPos, attacker.intelligence, tuning))
                {
                    DealDamageToMonster(mon, cleaveDmg, isMagic: false, attacker.id, isAoe: true, isOnHit: false);
                }
            }

            PushEvent(LaneEventKind.BananaCrescent, attacker.team, primaryPos, fwd, outerR, cleaveDmg, string.Empty);
        }

        private void DealDamageToHero(
            HeroState target,
            float rawDamage,
            bool isMagic,
            bool isTrueDamage,
            int attackerHeroId,
            LaneTeam attackerTeam,
            bool triggerMiravelWard = true,
            DamageFlags flags = DamageFlags.None)
        {
            if (target.phase == LanePhase.Dead || target.phase == LanePhase.ExecuteDash || target.invulnerableTimer > 0f || rawDamage <= 0f) return;

            HeroState attacker = FindHeroById(attackerHeroId);
            if (attacker != null && attacker.team == target.team) attacker = null;

            bool isDeferredPayout = (flags & DamageFlags.DeferredPayout) != 0;
            bool isDoT = (flags & DamageFlags.DamageOverTime) != 0;
            bool isBasicOrMinion = (flags & DamageFlags.BasicOrMinion) != 0;
            bool isOnHit = (flags & DamageFlags.OnHit) != 0;

            // 1. Wounded Strike / Final Judgment outgoing hero damage amp + Prosperity/Siege low-HP amp
            if (attacker != null && !isDeferredPayout)
            {
                float hpFrac = Mathf.Clamp01(target.hp / Mathf.Max(1f, target.maxHp));
                float missingFrac = 1f - hpFrac;
                if (attacker.HasPassive(ItemPassiveFlags.FinalJudgment))
                {
                    float maxAmp = tuning.finalJudgmentFormula.Evaluate(1, attacker.strength);
                    rawDamage *= (1f + maxAmp * missingFrac);
                }
                else if (attacker.HasPassive(ItemPassiveFlags.WoundedStrike))
                {
                    rawDamage *= (1f + tuning.bloodstoneMaxAmp * missingFrac);
                }
                TeamBlessingBonus atkBless = GetTeamBlessingBonus(attacker.team);
                if (atkBless.lowHpDmgAmp > 0f && hpFrac < 0.40f)
                {
                    rawDamage *= (1f + atkBless.lowHpDmgAmp);
                }
            }

            // 2. Resistance mitigation + per-attacker Adaptive Scales
            float adaptiveBonus = (!isTrueDamage && attackerHeroId > 0 && attackerTeam != target.team)
                ? GetAdaptiveScalesBonus(target, attackerHeroId)
                : 0f;
            float baseRes = (isMagic ? target.magicResist : target.armor) + adaptiveBonus;
            float mult = isTrueDamage ? 1f : ResistanceFactor(baseRes);
            float postRes = rawDamage * mult * target.damageTakenMult * (1f - target.damageReduction);
            if (isBasicOrMinion && target.HasPassive(ItemPassiveFlags.Sturdy) && postRes > 0f)
            {
                postRes = Mathf.Max(1f, postRes - tuning.brawlerBucklerBlock);
            }

            // 3. Shield absorption prior to Ancient Vitality deferral split (conserves overflow exactly)
            float preShieldPostRes = postRes;
            float absorbedShield = 0f;
            if (target.shieldHp > 0f && postRes > 0f)
            {
                absorbedShield = Mathf.Min(target.shieldHp, postRes);
                target.shieldHp -= absorbedShield;
                postRes -= absorbedShield;
                target.telemetry.shieldAbsorbedEffective += absorbedShield;
                if (target.shieldHp <= 0f) target.shieldTimer = 0f;
            }
            float mitigatedAmt = Mathf.Max(0f, rawDamage - preShieldPostRes);
            if (mitigatedAmt > 0f)
            {
                target.telemetry.damageMitigated += mitigatedAmt;
            }

            float immediateLoss = postRes;
            if (!isDeferredPayout && target.HasPassive(ItemPassiveFlags.AncientVitality) && postRes > 0f)
            {
                float deferFrac = Mathf.Clamp(tuning.ancientVitalityDeferFractionFormula.Evaluate(1, target.maxHp), 0f, 0.70f);
                float deferDur = Mathf.Max(0.5f, tuning.ancientVitalityDurationFormula.Evaluate(1, target.strength));
                float deferred = postRes * deferFrac;
                immediateLoss = postRes - deferred;
                if (deferred > 0.0001f)
                {
                    target.deferredDamage.Add(new DeferredDamageEntry
                    {
                        totalAmount = deferred,
                        paidSoFar = 0f,
                        duration = deferDur,
                        elapsed = 0f,
                        attackerHeroId = attackerHeroId,
                        attackerTeam = attackerTeam,
                    });
                }
            }

            float hpBeforeHit = target.hp;
            float effectiveHeroDmg = Mathf.Min(hpBeforeHit + absorbedShield, Mathf.Max(0f, preShieldPostRes));
            target.hp = Mathf.Max(0f, target.hp - immediateLoss);
            float actualImmediateHpLoss = Mathf.Max(0f, hpBeforeHit - target.hp);
            if (attacker != null && preShieldPostRes > 0f)
            {
                attacker.damageDealtToHeroes += preShieldPostRes;
                attacker.damageDealtTotal += preShieldPostRes;
                if (!isDeferredPayout && effectiveHeroDmg > 0f)
                {
                    attacker.telemetry.heroDamageEffective += effectiveHeroDmg;
                }
            }
            if (immediateLoss > 0f)
            {
                target.damageReceived += immediateLoss;
                if (actualImmediateHpLoss > 0f)
                {
                    target.telemetry.damageTakenEffective += actualImmediateHpLoss;
                }
            }

            if (attackerTeam != target.team && preShieldPostRes > 0f)
            {
                CancelRecall(target);
            }
            RecordEnemyHeroDamage(target, attackerHeroId, attackerTeam);
            if (target.heroId == LaneHeroId.AllPassive && target.rankW > 0 && attacker != null && attacker.team != target.team && !isDeferredPayout && preShieldPostRes > 0f)
            {
                OnAllPassiveHeroTookPvpDamage(target);
            }
            if (tuning.isStandardMode && !isDoT && !isDeferredPayout && attackerHeroId > 0 && attackerTeam != target.team && rawDamage > 0f)
            {
                HeroState aggroAtk = FindHeroById(attackerHeroId);
                if (aggroAtk != null) AlertNearbyMinionsOnHeroAttack(aggroAtk, target.team);
            }

            if (attacker != null)
            {
                bool recalcTarget = false;
                attacker.lastCombatDealtHeroAge = 0f;
                attacker.bushRevealTimer = Mathf.Max(attacker.bushRevealTimer, 2.0f);
                if (attacker.trailblazerTimer > 0f)
                {
                    attacker.trailblazerTimer = 0f;
                    RecalcHeroStats(attacker, preserveHpRatio: true);
                }
                if (target.trailblazerTimer > 0f)
                {
                    target.trailblazerTimer = 0f;
                    recalcTarget = true;
                }
                target.bushRevealTimer = Mathf.Max(target.bushRevealTimer, 2.0f);
                target.lastHeroAttackerId = attackerHeroId;
                target.lastHeroDamageAge = 0f;

                if (target.momentumFactor > 0f || target.momentumBonus > 0f)
                {
                    target.momentumFactor = 0f;
                    target.momentumBonus = 0f;
                    recalcTarget = true;
                }

                if (attacker.HasPassive(ItemPassiveFlags.Wither))
                {
                    target.grievousTimer = Mathf.Max(target.grievousTimer, tuning.grievousDuration);
                }

                // Tower aggro: switch any nearby allied tower onto the attacker if both are near tower protection
                if (IsHostileHeroTargetable(attacker))
                {
                    for (int tw = 0; tw < towers.Count; tw++)
                    {
                        TowerState allyTower = towers[tw];
                        if (allyTower.team != target.team || !allyTower.alive || allyTower.structureKind == LaneStructureKind.Barracks || allyTower.structureKind == LaneStructureKind.Core) continue;
                        if (Vector2.Distance(attacker.motor.Position, allyTower.pos) <= tuning.towerAttackRange &&
                            Vector2.Distance(target.motor.Position, allyTower.pos) <= tuning.towerAttackRange + 2.5f)
                        {
                            if (allyTower.targetKind != LaneTargetKind.Hero || allyTower.targetId != attacker.id)
                            {
                                allyTower.targetKind = LaneTargetKind.Hero;
                                allyTower.targetId = attacker.id;
                                allyTower.aggroLockedOnHero = true;
                                PushEvent(LaneEventKind.TowerAggro, allyTower.team, attacker.motor.Position, Vector2.up, 1.35f, 0f, "TOWER AGGRO!");
                            }
                        }
                    }
                }

                // Miravel E Ward check when enemy hero damages Miravel
                if (triggerMiravelWard && target.heroId == LaneHeroId.Miravel && target.wardTimer > 0f)
                {
                    ApplyMiravelCurse(attacker, target);
                }

                // Slippery Trickster: enemy hero damage burst on fixed cooldown (no AH scaling, no refresh on CD)
                if (!isDeferredPayout && target.hp > 0f && target.HasPassive(ItemPassiveFlags.SlipperyTrickster) && target.slipperyCd <= 0f)
                {
                    StatFormula slipFormula = (tuning.balanceProfile != null && tuning.balanceProfile.useStandardItemMoveSpeedOverrides)
                        ? tuning.balanceProfile.standardSlipperyTricksterFormula
                        : tuning.slipperyTricksterBonusFormula;
                    target.slipperyInitialBonus = slipFormula.Evaluate(1, target.agility);
                    target.slipperyBonus = target.slipperyInitialBonus;
                    target.slipperyTimer = tuning.slipperyTricksterDuration;
                    target.slipperyCd = tuning.slipperyTricksterCooldown;
                    recalcTarget = true;
                }

                // Shared hero-lifesteal on basic attacks (basics vs enemy heroes, excludes omnivamp/DoTs/deferred)
                if (isBasicOrMinion && !isDeferredPayout && !isDoT && attacker.lifesteal > 0f && preShieldPostRes > 0f)
                {
                    float lsHeal = preShieldPostRes * attacker.lifesteal;
                    if (lsHeal > 0.05f) HealHero(attacker, lsHeal, HealSourceKind.AbilityOrItem, applyHealPower: false);
                }

                // On-hit triggers: Shared Heat (Draconic Blade) & Crescent Strike (Banana Blade)
                if (isOnHit)
                {
                    if (attacker.HasPassive(ItemPassiveFlags.DragonfireAndMoltenEdge) && target.hp > 0f)
                    {
                        AddOrRefreshHeat(target.heatEntries, attacker.id);
                        recalcTarget = true;
                    }
                    if (attacker.HasPassive(ItemPassiveFlags.CrescentStrike))
                    {
                        TriggerBananaCrescent(attacker, LaneTargetKind.Hero, target.id, target.motor.Position);
                    }
                }

                if (recalcTarget && target.hp > 0f)
                {
                    RecalcHeroStats(target, preserveHpRatio: true);
                }
            }

            // Adaptive Scales: build independent per-attacker stacks on direct physical/magical hero hits (never DoTs)
            if (!isTrueDamage && !isDoT && !isDeferredPayout && attackerHeroId > 0 && attackerTeam != target.team &&
                target.hp > 0f && target.HasPassive(ItemPassiveFlags.AdaptiveScales))
            {
                AddOrRefreshAdaptiveScales(target, attackerHeroId);
            }

            if (target.hp > 0f && target.HasPassive(ItemPassiveFlags.TitanAegis) && target.colossusCd <= 0f &&
                target.hp / Mathf.Max(1f, target.maxHp) < 0.45f)
            {
                TriggerColossusShield(target);
            }

            if (target.hp <= 0f)
            {
                OnHeroKilled(target, attackerHeroId, attackerTeam);
            }
        }

        private void DealDamageToMinion(MinionState m, float rawDamage, bool isMagic, int attackerHeroId, LaneTeam attackerTeam, bool isOnHit = false)
        {
            if (m.hp <= 0f || rawDamage <= 0f) return;
            HeroState attacker = FindHeroById(attackerHeroId);
            if (attacker != null && !isMagic && attacker.HasPassive(ItemPassiveFlags.Cleaver))
            {
                rawDamage += tuning.minerHatchetBonusDmg;
            }
            float moltenShred = ComputeTotalHeatShred(m.heatEntries);
            float res = (isMagic ? 0f : -m.swordShredStacks * tuning.swordsmanWStackShred) - moltenShred;
            res = Mathf.Max(-60f, res);
            float dmg = rawDamage * ResistanceFactor(res) * m.damageTakenMult;
            float actualMinionDmg = Mathf.Min(m.hp, Mathf.Max(0f, dmg));
            m.hp = Mathf.Max(0f, m.hp - dmg);
            if (attacker != null && dmg > 0f)
            {
                attacker.damageDealtTotal += dmg;
                if (actualMinionDmg > 0f) attacker.telemetry.minionDamageEffective += actualMinionDmg;
            }

            if (isOnHit && attacker != null)
            {
                if (!isMagic && attacker.lifesteal > 0f && dmg > 0f)
                {
                    float lsHeal = Mathf.Min(m.hp + dmg, dmg) * attacker.lifesteal;
                    if (lsHeal > 0.05f) HealHero(attacker, lsHeal, HealSourceKind.AbilityOrItem, applyHealPower: false);
                }
                if (attacker.HasPassive(ItemPassiveFlags.DragonfireAndMoltenEdge) && m.hp > 0f)
                {
                    AddOrRefreshHeat(m.heatEntries, attacker.id);
                }
                if (attacker.HasPassive(ItemPassiveFlags.CrescentStrike))
                {
                    TriggerBananaCrescent(attacker, LaneTargetKind.Minion, m.id, m.motor.Position);
                }
            }

            if (m.hp <= 0f)
            {
                float gold = m.kind == MinionKind.Catapult
                    ? tuning.minionGoldCatapult
                    : (m.ranged ? tuning.minionGoldRanged : tuning.minionGoldMelee);
                float xp = m.kind == MinionKind.Catapult
                    ? tuning.minionXpCatapult
                    : (m.ranged ? tuning.minionXpRanged : tuning.minionXpMelee);

                // Gold & CS strictly require a hero last hit
                HeroState killerHero = attackerHeroId > 0 && attackerTeam != m.team ? FindHeroById(attackerHeroId) : null;
                bool heroLastHit = killerHero != null && killerHero.team != m.team;
                if (heroLastHit)
                {
                    gold *= 1f + GetTeamBlessingBonus(killerHero.team).farmGoldBonus;
                    AddGold(killerHero, gold);
                    killerHero.creepScore++;
                    killerHero.recentPersonalLaneCsTimes.Add(matchTime);
                    PruneRecentLaneCs(killerHero);
                    TryTriggerAlliedCompanionsLantern(killerHero, m.motor.Position);
                }

                // Shared proximity XP (100/65/45/35/28/24% in Standard; 100% single-hero in QuickTesting)
                AwardProximitySharedXp(m.team, m.motor.Position, xp, heroLastHit ? killerHero.id : 0);

                // Approved mechanic: Bomb Planter last-hits trigger unlimited-chain Farming Explosions (1 per unit)
                if (heroLastHit && killerHero.heroId == LaneHeroId.BombPlanter && !m.bombFarmExploded)
                {
                    m.bombFarmExploded = true;
                    EnqueueBombFarmingExplosion(killerHero, m.motor.Position, m.id);
                }
            }
        }

        private void DealDamageToTower(TowerState tower, float rawDamage, int attackerHeroId, LaneTeam attackerTeam)
        {
            if (!tower.alive || tower.invulnerable || rawDamage <= 0f) return;
            HeroState attacker = FindHeroById(attackerHeroId);
            if (attacker != null && attackerHeroId > 0)
            {
                rawDamage *= 1f + GetTeamBlessingBonus(attacker.team).structDmgBonus;
            }

            float armor = tower.armor > 0f ? tower.armor : tuning.towerArmor;
            LaneBalanceProfile bp = tuning.balanceProfile;
            if (tower.platesActive && tower.maxPlates > 0 && bp != null && bp.enableTowerPlating)
            {
                int missingPlates = Mathf.Max(0, tower.maxPlates - tower.platesRemaining);
                armor += missingPlates * bp.towerPlateBulwarkArmorPerMissing;
                int nearbyEnemyHeroes = 0;
                for (int hi = 0; hi < heroes.Count; hi++)
                {
                    HeroState eh = heroes[hi];
                    if (eh.team != tower.team && eh.phase != LanePhase.Dead &&
                        Vector2.Distance(eh.motor.Position, tower.pos) <= 13.5f)
                    {
                        nearbyEnemyHeroes++;
                    }
                }
                if (nearbyEnemyHeroes > 1)
                {
                    armor += (nearbyEnemyHeroes - 1) * bp.towerPlateNearbyArmorPerExtraHero;
                }
            }

            float dmg = rawDamage * ResistanceFactor(armor);
            float actualStructDmg = Mathf.Min(tower.hp, Mathf.Max(0f, dmg));
            tower.hp = Mathf.Max(0f, tower.hp - dmg);
            if (attacker != null && dmg > 0f)
            {
                attacker.damageDealtTotal += dmg;
                if (actualStructDmg > 0f)
                {
                    switch (tower.structureKind)
                    {
                        case LaneStructureKind.OuterTower:
                            attacker.telemetry.structureDamageOuter += actualStructDmg;
                            break;
                        case LaneStructureKind.InnerTower:
                        case LaneStructureKind.BaseTower:
                            attacker.telemetry.structureDamageInner += actualStructDmg;
                            break;
                        case LaneStructureKind.Barracks:
                            attacker.telemetry.structureDamageBarracks += actualStructDmg;
                            break;
                        case LaneStructureKind.CoreTower:
                            attacker.telemetry.structureDamageCoreTower += actualStructDmg;
                            break;
                        case LaneStructureKind.Core:
                            attacker.telemetry.structureDamageCore += actualStructDmg;
                            break;
                    }
                }
            }

            if (tower.platesActive && tower.maxPlates > 0 && bp != null && bp.enableTowerPlating && tower.maxHp > 0f)
            {
                float plateStep = tower.maxHp / tower.maxPlates;
                int newRemaining = tower.hp <= 0f
                    ? 0
                    : Mathf.Clamp(Mathf.CeilToInt((tower.hp - 0.01f) / plateStep), 0, tower.maxPlates);
                int broken = tower.platesRemaining - newRemaining;
                if (broken > 0)
                {
                    tower.platesRemaining = newRemaining;
                    float totalPlateGold = broken * bp.towerPlateGold;
                    var recipients = new List<HeroState>(6);
                    for (int hi = 0; hi < heroes.Count; hi++)
                    {
                        HeroState rh = heroes[hi];
                        if (rh.team == attackerTeam && rh.phase != LanePhase.Dead &&
                            Vector2.Distance(rh.motor.Position, tower.pos) <= 13.5f)
                        {
                            recipients.Add(rh);
                        }
                    }
                    if (recipients.Count > 0)
                    {
                        float share = totalPlateGold / recipients.Count;
                        for (int ri = 0; ri < recipients.Count; ri++)
                        {
                            AddGold(recipients[ri], share);
                        }
                    }
                    else if (attacker != null)
                    {
                        AddGold(attacker, totalPlateGold);
                    }
                    PushEvent(LaneEventKind.TowerPlateBroken, attackerTeam, tower.pos, Vector2.up, 2.2f,
                        totalPlateGold, $"{tower.laneId} T{tower.tier}");
                    if (tower.platesRemaining <= 0)
                    {
                        tower.platesActive = false;
                    }
                }
            }

            if (tower.hp <= 0f)
            {
                tower.alive = false;
                if (attackerTeam == LaneTeam.Blue) BlueTowersDestroyed++;
                else RedTowersDestroyed++;
                if (attacker != null) attacker.towersDestroyed++;
                if (tower.navStructureId >= 0 && map.NavGrid != null)
                {
                    map.NavGrid.SetDynamicStructureActive(tower.navStructureId, false);
                }
                UpdateStructureProgressionLocks();
                if (tuning.outerTowerEndsMatch || tower.structureKind == LaneStructureKind.Core)
                {
                    winnerTeam = (int)attackerTeam;
                    gameOver = true;
                    string objName = tower.structureKind == LaneStructureKind.Core ? "CORE" : "OUTER TOWER";
                    bannerText = $"{(attackerTeam == LaneTeam.Blue ? "BLUE" : "RED")} DESTROYS THE {objName} — VICTORY!";
                    bannerTimer = 10f;
                }
            }
        }

        private void DealDamageToIllusion(IllusionState ill, float rawDamage, bool isMagic, int attackerHeroId, LaneTeam attackerTeam, int sourceMinionId = 0)
        {
            if (ill.hp <= 0f || rawDamage <= 0f) return;
            float dmg = rawDamage * ResistanceFactor(isMagic ? ill.magicResist : ill.armor);
            ill.hp = Mathf.Max(0f, ill.hp - dmg);

            HeroState owner = FindHeroById(ill.ownerHeroId) ?? GetHero(ill.team);
            if (ill.isLaserDecoy && attackerTeam != ill.team)
            {
                int rankE = Mathf.Max(1, owner.rankE);
                float zapDmg = tuning.laserEDecoyDamageFormula.Evaluate(rankE, owner.intelligence);
                float stunDur = tuning.laserEStunFormula.Evaluate(rankE, 0f);

                if (attackerHeroId > 0)
                {
                    HeroState attacker = FindHeroById(attackerHeroId) ?? GetHero(attackerTeam);
                    if (attacker.id == attackerHeroId && attacker.phase != LanePhase.Dead)
                    {
                        float mult = LaserStackMultiplier(owner, attacker.laserStacks);
                        DealDamageToHero(attacker, zapDmg * mult, isMagic: true, isTrueDamage: false,
                            owner.id, owner.team, triggerMiravelWard: true);
                        ApplyLaserStackHero(attacker);
                        ApplyStunToHero(attacker, stunDur, owner.id);
                        PushEvent(LaneEventKind.LaserShock, owner.team, ill.motor.Position, Vector2.up, 1.3f, zapDmg, "DECOY ZAP!");
                    }
                    // Designer rule: if damaged by a hero, the decoy disappears
                    ill.hp = 0f;
                    ill.timeLeft = 0f;
                    return;
                }

                if (sourceMinionId > 0)
                {
                    for (int i = 0; i < minions.Count; i++)
                    {
                        if (minions[i].id == sourceMinionId && minions[i].hp > 0f)
                        {
                            float mult = LaserStackMultiplier(owner, minions[i].laserStacks);
                            DealDamageToMinion(minions[i], zapDmg * mult, true, owner.id, owner.team);
                            ApplyLaserStackMinion(minions[i]);
                            minions[i].stunTimer = Mathf.Max(minions[i].stunTimer, stunDur);
                            PushEvent(LaneEventKind.LaserShock, owner.team, minions[i].motor.Position, Vector2.up, 0.9f, zapDmg, string.Empty);
                            break;
                        }
                    }
                }
                return;
            }

            // Designer-confirmed: damaging Miravel's W illusion while E Ward is active curses the attacker!
            if (owner.wardTimer > 0f && attackerHeroId > 0 && attackerTeam != ill.team)
            {
                HeroState attacker = FindHeroById(attackerHeroId);
                if (attacker != null && attacker.team != ill.team)
                {
                    ApplyMiravelCurse(attacker, owner);
                }
            }
        }

        private float ComputeFountainOfLifeMult(HeroState target, HealSourceKind source)
        {
            if (target == null || source == HealSourceKind.LingeringRestoration || !target.HasPassive(ItemPassiveFlags.FountainOfLife))
            {
                return 1f;
            }
            float missingFrac = 1f - Mathf.Clamp01(target.hp / Mathf.Max(1f, target.maxHp));
            float maxAmp = tuning.fountainOfLifeFormula.Evaluate(1, Mathf.Max(0f, target.healPower - 1f));
            return 1f + maxAmp * missingFrac;
        }

        private void HealHero(HeroState target, float rawAmount, HealSourceKind source = HealSourceKind.AbilityOrItem, bool applyHealPower = true, int sourceHeroId = 0)
        {
            if (target == null || target.phase == LanePhase.Dead || rawAmount <= 0f) return;
            float fountainMult = ComputeFountainOfLifeMult(target, source);
            float gMult = (source != HealSourceKind.LingeringRestoration && target.grievousTimer > 0f)
                ? (1f - tuning.grievousHealReduction)
                : 1f;
            float hpBefore = target.hp;
            float hpwrScale = applyHealPower ? 1f : 1f; // Pre-scaled callers explicitly avoid double HealPower
            float gain = rawAmount * target.healReceivedMult * fountainMult * gMult * hpwrScale;
            target.hp = Mathf.Min(target.maxHp, target.hp + gain);
            float actualRestored = Mathf.Max(0f, target.hp - hpBefore);
            float overheal = Mathf.Max(0f, gain - actualRestored);
            if (source != HealSourceKind.Fountain && (actualRestored > 0f || overheal > 0f))
            {
                HeroState cred = sourceHeroId > 0 ? (FindHeroById(sourceHeroId) ?? target) : target;
                if (actualRestored > 0f)
                {
                    cred.healingDone += actualRestored;
                    cred.telemetry.healingEffective += actualRestored;
                }
                if (overheal > 0f)
                {
                    cred.telemetry.overhealAmount += overheal;
                }
            }

            if (actualRestored > 0f && sourceHeroId > 0 && sourceHeroId != target.id)
            {
                RecordAlliedHelper(target, sourceHeroId);
            }

            if (source == HealSourceKind.AbilityOrItem && actualRestored > 0f && target.HasPassive(ItemPassiveFlags.LingeringRestoration))
            {
                target.deferredHeals.Add(new DeferredHealEntry
                {
                    totalAmount = actualRestored * tuning.lingeringRestorationShare,
                    paidSoFar = 0f,
                    duration = Mathf.Max(0.25f, tuning.lingeringRestorationDuration),
                    elapsed = 0f,
                });
            }
        }

        private void OnHeroKilled(HeroState victim, int attackerHeroId, LaneTeam attackerTeam)
        {
            if (victim.phase == LanePhase.Channeling)
            {
                InterruptChannel(victim);
            }
            if (victim.phase == LanePhase.BarricadeRun)
            {
                EndBombPlanterBarricadeRun(victim, cancelled: false);
            }
            OnCarrierHeroDiedBombs(victim);
            if (victim.heroId == LaneHeroId.BombPlanter)
            {
                DefuseBombsOwnedByPlanter(victim);
                ClearBombPlanterStateOnDeath(victim);
            }
            CancelActiveTimingChecksForActor(victim.id);
            CancelRecall(victim);
            victim.phase = LanePhase.Dead;
            victim.hp = 0f;
            victim.mana = 0f;
            victim.netManaRegen = 0f;
            victim.lowManaPopupCd = 0f;
            victim.fountainLaserAccum = 0f;
            victim.deaths++;
            victim.telemetry.deaths = victim.deaths;
            victim.respawnTimer = LaneRulesetPresets.ComputeRespawnSeconds(victim.level, tuning);
            victim.invisible = false;
            victim.wardTimer = 0f;
            victim.stunTimer = 0f;
            victim.slowTimer = 0f;
            victim.slowAmount = 0f;
            victim.curseTimer = 0f;
            victim.curseStacks = 0;
            victim.twinSecondPending = false;
            victim.cowardShieldFactor = 0f;
            victim.cowardShieldBonus = 0f;
            victim.cowardRetreatStreak = 0f;
            victim.cowardGraceTimer = 0f;
            victim.cowardShieldState = 0;
            victim.shieldHp = 0f;
            victim.shieldTimer = 0f;
            victim.grievousTimer = 0f;
            victim.momentumFactor = 0f;
            victim.momentumBonus = 0f;
            victim.slipperyTimer = 0f;
            victim.slipperyInitialBonus = 0f;
            victim.silenceTimer = 0f;
            victim.rootTimer = 0f;
            victim.invulnerableTimer = 0f;
            victim.unstoppableTimer = 0f;
            victim.unstoppableActive = false;
            victim.abilityFlatMoveSpeed = 0f;
            victim.abilityPctMoveSpeed = 0f;
            victim.lifesteal = 0f;
            victim.tenacity = 0f;
            victim.scale = 1f;
            victim.passiveQStacks = 0;
            victim.passiveWStacks = 0;
            victim.passiveEStacks = 0;
            victim.passiveQGraceTimer = 0f;
            victim.passiveQDecayAccum = 0f;
            victim.passiveQBuffTimer = 0f;
            victim.passiveWGraceTimer = 0f;
            victim.passiveWDecayAccum = 0f;
            victim.passiveWBuffTimer = 0f;
            victim.passiveWIntervalCd = 0f;
            victim.passiveWTickAccum = 0f;
            victim.passiveWActiveRadius = 0f;
            victim.passiveEGraceTimer = 0f;
            victim.passiveEDecayAccum = 0f;
            victim.passiveEBuffTimer = 0f;
            victim.passiveEStationaryAccum = 0f;
            victim.passiveRBuffTimer = 0f;
            victim.passiveAwakened = false;
            victim.passiveAwakenMaintained = false;
            victim.passiveAwakenTimer = 0f;
            victim.passiveAwakenMaxDuration = 0f;
            victim.slipperyBonus = 0f;
            victim.deferredDamage.Clear();
            victim.deferredHeals.Clear();
            victim.adaptiveScales.Clear();
            victim.heatEntries.Clear();
            victim.firstStrikeIdleTimer = tuning.firstStrikeInactivitySeconds;
            victim.rStrikeInFollowthrough = false;
            victim.miravelDrainAura = 0f;
            victim.miravelLifeAura = 0f;
            victim.netRegenRate = 0f;
            victim.lastHeroDamageAge = 999f;
            victim.lastCombatDealtHeroAge = 999f;
            victim.bushRevealTimer = 0f;
            victim.vitalityBuffTimer = 0f;
            victim.wandererBuffTimer = 0f;
            victim.trailblazerTimer = 0f;
            victim.laserStacks = 0;
            victim.laserStackTimer = 0f;
            victim.laserQCurRange = 0f;
            victim.laserQKillCount = 0;
            victim.laserQHitIds.Clear();
            victim.laserRProcAccum = 0f;
            victim.laserSlowOverlapCount = 0;
            victim.laserSlowElapsed = 0f;
            victim.laserEStepPending = false;
            victim.swordsmanLastStrikeHeavy = false;
            victim.rQueue.Clear();
            ClearAttackAndRoute(victim);
            AwardKillAndAssistBounties(victim, FindHeroById(attackerHeroId));
        }

        private static void AddGold(HeroState h, float amount)
        {
            if (h == null || amount <= 0f) return;
            h.goldExact += amount;
            h.totalGoldEarned += amount;
            h.telemetry.totalGoldEarned = Mathf.RoundToInt(h.totalGoldEarned);
        }

        private static void RecordAbilityCast(HeroState h, LaneAbilitySlot slot)
        {
            if (h == null) return;
            h.telemetry.abilitiesCast++;
            switch (slot)
            {
                case LaneAbilitySlot.Q: h.castsQ++; break;
                case LaneAbilitySlot.W: h.castsW++; break;
                case LaneAbilitySlot.E: h.castsE++; break;
                case LaneAbilitySlot.R: h.castsR++; break;
            }
        }

        private void GrantHeroXp(HeroState h, float amount)
        {
            if (amount <= 0f) return;
            h.totalXpEarned += amount;
            h.telemetry.totalXpEarned = h.totalXpEarned;
            if (h.level >= tuning.maxLevel) return;
            h.xp += amount;
            while (h.level < tuning.maxLevel)
            {
                float need = GetXpToNext(h.level);
                if (need <= 0f || h.xp < need) break;
                h.xp -= need;
                h.level++;
                h.skillPoints++;
                RecalcHeroStats(h, preserveHpRatio: true);
                PushEvent(LaneEventKind.LevelUp, h.team, h.motor.Position, Vector2.up, 1.2f, h.level, $"LEVEL {h.level}");
            }
            if (h.level >= tuning.maxLevel) h.xp = 0f;
        }

        private int AllocId() => ++nextEntityId;

        private void PushEvent(LaneEventKind kind, LaneTeam team, Vector2 pos, Vector2 dir, float radius, float value, string label)
        {
            var ev = new VisualEventSnap
            {
                id = AllocId(),
                kind = kind,
                team = team,
                x = pos.x,
                y = pos.y,
                dirX = dir.x,
                dirY = dir.y,
                radius = radius,
                value = value,
                label = label ?? string.Empty,
            };
            events.Add(ev);
            if (!inTick)
            {
                pendingOrderEvents.Add(ev);
            }
        }

        private void PushLaserBeam(LaneTeam team, Vector2 from, Vector2 to, float width, bool isUlt)
        {
            if (laserBeams.Count >= 24) return;
            laserBeams.Add(new LaserBeamSnap
            {
                team = team,
                x0 = from.x,
                y0 = from.y,
                x1 = to.x,
                y1 = to.y,
                width = width,
                isUlt = isUlt,
            });
        }

        public LaneSnapshot Snapshot()
        {
            var snap = new LaneSnapshot
            {
                tick = tickCount,
                matchTime = matchTime,
                nextWaveIn = nextWaveTimer,
                waveNumber = waveNumber,
                gameOver = gameOver,
                winnerTeam = winnerTeam,
                banner = bannerText ?? string.Empty,
                isStandardMode = tuning.isStandardMode,
                baseGatesOpen = baseGatesOpen,
                jungleUnlocked = jungleUnlocked,
            };

            for (int i = 0; i < heroes.Count; i++)
            {
                HeroState h = heroes[i];
                float deferTotal = 0f;
                for (int d = 0; d < h.deferredDamage.Count; d++)
                {
                    deferTotal += Mathf.Max(0f, h.deferredDamage[d].totalAmount - h.deferredDamage[d].paidSoFar);
                }
                int maxHeatStacks = 0;
                float maxHeatTimer = 0f;
                for (int ht = 0; ht < h.heatEntries.Count; ht++)
                {
                    if (h.heatEntries[ht].stacks > maxHeatStacks) maxHeatStacks = h.heatEntries[ht].stacks;
                    if (h.heatEntries[ht].holdTimer > maxHeatTimer) maxHeatTimer = h.heatEntries[ht].holdTimer;
                }
                int maxScaleStacks = 0;
                for (int sc = 0; sc < h.adaptiveScales.Count; sc++)
                {
                    if (h.adaptiveScales[sc].stacks > maxScaleStacks) maxScaleStacks = h.adaptiveScales[sc].stacks;
                }
                float maxScaleBonus = maxScaleStacks > 0
                    ? tuning.adaptiveScalesMaxResistFormula.Evaluate(1, h.strength) * (maxScaleStacks / (maxScaleStacks + Mathf.Max(0.1f, tuning.adaptiveScalesStackHalfPoint)))
                    : 0f;

                var hs = new HeroSnap
                {
                    id = h.id,
                    team = h.team,
                    heroId = h.heroId,
                    level = h.level,
                    xp = h.xp,
                    xpToNext = GetXpToNext(h.level),
                    skillPoints = h.skillPoints,
                    gold = Mathf.FloorToInt(h.goldExact),
                    kills = h.kills,
                    deaths = h.deaths,
                    creepScore = h.creepScore,
                    x = h.motor.Position.x,
                    y = h.motor.Position.y,
                    headingDeg = h.motor.HeadingDegrees,
                    speed = h.phase == LanePhase.BarricadeRun ? h.moveSpeed : h.motor.Speed,
                    radius = 0.50f,
                    hp = h.hp,
                    maxHp = h.maxHp,
                    respawnTimer = h.respawnTimer,
                    invisible = h.invisible,
                    ccImmune = IsCcImmune(h),
                    attackDamage = h.attackDamage,
                    attackSpeed = h.attackSpeed,
                    bonusAttackSpeed = h.bonusAttackSpeed,
                    abilityHaste = h.abilityHaste,
                    cooldownReduction = h.cooldownReduction,
                    armor = h.armor,
                    magicResist = h.magicResist,
                    regenRate = h.regenRate,
                    netRegenRate = h.netRegenRate,
                    healPower = h.healPower,
                    moveSpeed = h.moveSpeed,
                    damageReduction = h.damageReduction,
                    cowardShieldBonus = h.cowardShieldBonus,
                    cowardShieldFactor = h.cowardShieldFactor,
                    cowardShieldState = h.cowardShieldState,
                    ogreAnimSpeed = h.ogreWindupSpeed,
                    ogreWindupSpeed = h.ogreWindupSpeed,
                    ogreRecoverSpeed = h.ogreRecoverSpeed,
                    ogreQCentralHalfWidth = h.heroId == LaneHeroId.Ogre ? tuning.ogreQWidth * h.scale : 0f,
                    ogreQOuterHalfWidth = h.heroId == LaneHeroId.Ogre ? tuning.ogreQOuterWidthFormula.Evaluate(Mathf.Max(1, h.rankQ), h.strength) : 0f,
                    ogreWRange = h.heroId == LaneHeroId.Ogre ? tuning.ogreWRange * h.scale : 0f,
                    ogreERadius = h.heroId == LaneHeroId.Ogre ? tuning.ogreERadiusFormula.Evaluate(Mathf.Max(1, h.rankE), h.strength) * h.scale : 0f,
                    miravelAuraRadius = h.heroId == LaneHeroId.Miravel ? tuning.luisAuraRadiusFormula.Evaluate(1, h.intelligence) : 0f,
                    strength = h.strength,
                    agility = h.agility,
                    intelligence = h.intelligence,
                    scale = h.scale,
                    phase = h.phase,
                    activeSlot = h.activeSlot,
                    phaseTimer = h.phaseTimer,
                    phaseDuration = h.phaseDuration,
                    aimDirX = h.aimDir.x,
                    aimDirY = h.aimDir.y,
                    castTargetX = h.castTarget.x,
                    castTargetY = h.castTarget.y,
                    rankQ = h.rankQ,
                    rankW = h.rankW,
                    rankE = h.rankE,
                    rankR = h.rankR,
                    cdQ = h.cdQ,
                    cdW = h.cdW,
                    cdE = h.cdE,
                    cdR = h.cdR,
                    maxCdQ = h.maxCdQ,
                    maxCdW = h.maxCdW,
                    maxCdE = h.maxCdE,
                    maxCdR = h.maxCdR,
                    stunTimer = h.stunTimer,
                    slowTimer = h.slowTimer,
                    slowAmount = h.slowAmount,
                    damageTakenMult = h.damageTakenMult,
                    healReceivedMult = h.healReceivedMult,
                    curseTimer = h.curseTimer,
                    curseStacks = h.curseStacks,
                    wardTimer = h.wardTimer,
                    orbCooldown = h.orbCooldown,
                    swordResistDelta = h.swordStacks * (tuning.swordsmanWStackGain + 2f * Mathf.Max(0, h.rankW - 1)) - h.swordDebuffStacks * tuning.swordsmanWStackShred,
                    swordStacks = h.swordStacks > 0 ? h.swordStacks : -h.swordDebuffStacks,
                    swordStackTimer = Mathf.Max(h.swordStackTimer, h.swordDebuffTimer),
                    swordMarkedTargetId = h.swordMarkTimer > 0f ? h.swordLastTargetId : 0,
                    swordMarkedTimer = h.swordMarkTimer,
                    attackTargetKind = (int)h.attackTargetKind,
                    attackTargetId = h.attackTargetId,
                    isAttackMoving = h.isAttackMoving,
                    rComboCount = h.rQueue.Count,
                    miravelDrainAura = h.miravelDrainAura,
                    miravelLifeAura = h.miravelLifeAura,
                    shieldHp = h.shieldHp,
                    shieldTimer = h.shieldTimer,
                    grievousTimer = h.grievousTimer,
                    momentumBonus = h.momentumBonus,
                    colossusCd = h.colossusCd,
                    deferredDamageTotal = deferTotal,
                    heatStacks = maxHeatStacks,
                    heatTimer = maxHeatTimer,
                    adaptiveScalesStacks = maxScaleStacks,
                    adaptiveScalesBonus = maxScaleBonus,
                    firstStrikeReady = h.HasPassive(ItemPassiveFlags.FirstStrike) && h.firstStrikeIdleTimer >= tuning.firstStrikeInactivitySeconds - 0.0001f,
                    firstStrikeIdle = h.firstStrikeIdleTimer,
                    slipperyBonus = h.slipperyBonus,
                    slipperyCd = h.slipperyCd,
                    rStrikeIndex = h.rStrikeIndex,
                    rStrikeIsFinal = h.phase == LanePhase.ComboSeq && h.rQueue.Count > 0 && h.rStrikeIndex == h.rQueue.Count - 1,
                    basicSwingAlt = h.basicSwingAlt,
                    isTwinSecondStrike = h.twinSecondPending || (h.phase == LanePhase.Recover && h.activeSlot == LaneAbilitySlot.None && h.swordsmanLastStrikeHeavy),
                    laserStacks = h.laserStacks,
                    laserStackTimer = h.laserStackTimer,
                    laserBeamRange = (h.heroId == LaneHeroId.LaserShooter &&
                        ((h.phase == LanePhase.Casting && h.activeSlot == LaneAbilitySlot.Q) ||
                         (h.phase == LanePhase.Channeling && h.activeSlot == LaneAbilitySlot.R)))
                        ? h.laserQCurRange
                        : 0f,
                    laserStepProgress = (h.heroId == LaneHeroId.LaserShooter && h.phase == LanePhase.Casting && h.activeSlot == LaneAbilitySlot.E && h.phaseDuration > 0.01f)
                        ? 1f - Mathf.Clamp01(h.phaseTimer / h.phaseDuration)
                        : 0f,
                    resourceKind = h.resourceKind,
                    mana = h.mana,
                    maxMana = h.maxMana,
                    manaRegen = h.manaRegen,
                    netManaRegen = h.netManaRegen,
                    rcrStat = h.rcrStat,
                    rcrPct = h.rcrPct,
                    costQ = EvaluateAbilityResourceCost(h, LaneAbilitySlot.Q),
                    costW = EvaluateAbilityResourceCost(h, LaneAbilitySlot.W),
                    costE = EvaluateAbilityResourceCost(h, LaneAbilitySlot.E),
                    costR = EvaluateAbilityResourceCost(h, LaneAbilitySlot.R),
                    costModeR = GetAbilityResourceSpec(h.heroId, LaneAbilitySlot.R, tuning).Mode,
                    elevation = map.SampleElevation(h.motor.Position),
                    fountainRushTimer = h.fountainRushTimer,
                    inBush = map.IsInsideBush(h.motor.Position, out _),
                    assists = h.assists,
                    killStreak = h.killStreak,
                    totalXpEarned = h.totalXpEarned,
                    totalGoldEarned = Mathf.RoundToInt(h.totalGoldEarned),
                    monsterKills = h.monsterKills,
                    damageDealtToHeroes = h.damageDealtToHeroes,
                    damageDealtTotal = h.damageDealtTotal,
                    damageReceived = h.damageReceived,
                    healingDone = h.healingDone,
                    towersDestroyed = h.towersDestroyed,
                    objectivesCaptured = h.objectivesCaptured,
                    recallProgress = (h.phase == LanePhase.Recalling && h.phaseDuration > 0.01f) ? 1f - Mathf.Clamp01(h.phaseTimer / h.phaseDuration) : 0f,
                    inFountain = map.IsInFountain(h.team, h.motor.Position),
                    canUndoShop = h.shopUndoStack.Count > 0 && (h.phase == LanePhase.Dead || map.IsInFountain(h.team, h.motor.Position)),
                    undoStackCount = h.shopUndoStack.Count,
                    starterItemId = h.starterItemId,
                    lanternCharges = h.lanternCharges,
                    lanternChargeTimer = h.lanternChargeTimer,
                    hatchetMomentumStacks = h.hatchetMomentumStacks,
                    trailblazerTimer = h.trailblazerTimer,
                    vitalityBuffTimer = h.vitalityBuffTimer,
                    wandererBuffTimer = h.wandererBuffTimer,
                    wardCharges = h.wardCharges,
                    wardChargeTimer = h.wardChargeTimer,
                    activeWardCount = CountActiveWards(h.id),
                    visibleToBlue = IsHeroVisibleToTeam(h, LaneTeam.Blue),
                    visibleToRed = IsHeroVisibleToTeam(h, LaneTeam.Red),
                    passiveQStacks = h.passiveQStacks,
                    passiveWStacks = h.passiveWStacks,
                    passiveEStacks = h.passiveEStacks,
                    passiveQBuffTimer = h.passiveQBuffTimer,
                    passiveWBuffTimer = h.passiveWBuffTimer,
                    passiveEBuffTimer = h.passiveEBuffTimer,
                    passiveRBuffTimer = h.passiveRBuffTimer,
                    passiveWActiveRadius = h.passiveWActiveRadius,
                    passiveEStationaryProgress = Mathf.Clamp01(h.passiveEStationaryAccum / Mathf.Max(0.1f, tuning.allPassiveEStackInterval)),
                    passiveAwakened = h.passiveAwakened,
                    passiveAwakenMaintained = h.passiveAwakenMaintained,
                    passiveAwakenTimer = h.passiveAwakenTimer,
                    passiveAwakenMaxDuration = h.passiveAwakenMaxDuration > 0f ? h.passiveAwakenMaxDuration : tuning.allPassiveAwakenDurationFormula.Evaluate(1, h.intelligence),
                    lifesteal = h.lifesteal,
                    tenacity = h.tenacity,
                    itemBonusHp = h.itemBonusHp,
                    activeOwnedBombCount = h.heroId == LaneHeroId.BombPlanter ? CountBombsOwnedBy(h.id) : 0,
                    bombWActive = h.bombWActive,
                    bombWJumping = h.bombWJumping,
                    bombWTimeLeft = h.bombWTimeLeft,
                    bombWMaxDuration = h.bombWMaxDuration,
                    bombWCanJump = h.bombWCanJump,
                    bombWPreviewLandX = h.bombWPreviewLandPos.x,
                    bombWPreviewLandY = h.bombWPreviewLandPos.y,
                    bombWOriginX = h.bombWOriginPos.x,
                    bombWOriginY = h.bombWOriginPos.y,
                    bombWEdgeX = GetBombWNearestEdge(h).x,
                    bombWEdgeY = GetBombWNearestEdge(h).y,
                    bombERadius = h.heroId == LaneHeroId.BombPlanter && h.rankE > 0
                        ? tuning.bombERadiusFormula.Evaluate(h.rankE, h.intelligence)
                        : 0f,
                    bombRStreak = h.bombRStreak,
                    bombWLastWallIndex = GetHeroSnapWallIndex(h, out float wallCdSnap),
                    bombWLastWallCd = wallCdSnap,
                };
                h.telemetry.totalGoldEarned = Mathf.RoundToInt(h.totalGoldEarned);
                h.telemetry.totalXpEarned = h.totalXpEarned;
                h.telemetry.kills = h.kills;
                h.telemetry.deaths = h.deaths;
                h.telemetry.assists = h.assists;
                hs.telemetry = h.telemetry;
                for (int r = 0; r < h.rQueue.Count; r++)
                {
                    hs.rQueue.Add(new LaneQueuedStrikeSnap
                    {
                        slot = (int)h.rQueue[r].slot,
                        dirX = h.rQueue[r].dir.x,
                        dirY = h.rQueue[r].dir.y,
                    });
                }
                Array.Copy(h.items, hs.items, LaneItems.MaxSlots);
                snap.heroes.Add(hs);
            }

            snap.referenceMoveSpeed = tuning.referenceMoveSpeed;
            if (map.NavGrid != null)
            {
                IReadOnlyList<DynamicTreeState> treeStates = map.NavGrid.Trees;
                for (int i = 0; i < treeStates.Count; i++)
                {
                    if (!treeStates[i].alive) snap.destroyedTreeIds.Add(treeStates[i].id);
                }
            }

            for (int i = 0; i < towers.Count; i++)
            {
                TowerState t = towers[i];
                snap.towers.Add(new TowerSnap
                {
                    id = t.id,
                    team = t.team,
                    structureKind = t.structureKind,
                    laneId = t.laneId,
                    tier = t.tier,
                    invulnerable = t.invulnerable,
                    rampStacks = t.rampStacks,
                    platesRemaining = t.platesRemaining,
                    maxPlates = t.maxPlates,
                    platesActive = t.platesActive,
                    x = t.pos.x,
                    y = t.pos.y,
                    hp = t.hp,
                    maxHp = t.maxHp,
                    alive = t.alive,
                    attackRange = (t.structureKind == LaneStructureKind.Barracks || t.structureKind == LaneStructureKind.Core)
                        ? 0f
                        : (t.attackRange > 0f ? t.attackRange : tuning.towerAttackRange),
                    targetKind = (int)t.targetKind,
                    targetId = t.targetId,
                    fireCooldown = t.fireCooldown,
                    aggroLockedOnHero = t.aggroLockedOnHero,
                });
            }

            for (int i = 0; i < minions.Count; i++)
            {
                MinionState m = minions[i];
                if (m.hp <= 0f) continue;
                snap.minions.Add(new MinionSnap
                {
                    id = m.id,
                    team = m.team,
                    ranged = m.ranged,
                    kind = m.kind,
                    empowered = m.empowered,
                    siegeEmpowered = m.siegeEmpowered,
                    windingUp = m.windingUp,
                    attackWindupProgress = m.windingUp
                        ? 1f - Mathf.Clamp01(m.attackWindup / (m.kind == MinionKind.Catapult ? 0.36f : 0.25f))
                        : 0f,
                    attackSeq = m.attackSeq,
                    speed = m.motor.Speed,
                    laneId = m.laneId,
                    x = m.motor.Position.x,
                    y = m.motor.Position.y,
                    headingDeg = m.motor.HeadingDegrees,
                    hp = m.hp,
                    maxHp = m.maxHp,
                    slowTimer = m.slowTimer,
                    stunTimer = m.stunTimer,
                    laserStacks = m.laserStacks,
                    visibleToBlue = !tuning.isStandardMode || m.team == LaneTeam.Blue ||
                        IsPointVisibleToTeam(LaneTeam.Blue, m.motor.Position, map.IsInsideBush(m.motor.Position, out int mb), mb, false),
                    visibleToRed = !tuning.isStandardMode || m.team == LaneTeam.Red ||
                        IsPointVisibleToTeam(LaneTeam.Red, m.motor.Position, map.IsInsideBush(m.motor.Position, out int mr), mr, false),
                });
            }

            for (int i = 0; i < illusions.Count; i++)
            {
                IllusionState ill = illusions[i];
                bool illInBush = map.IsInsideBush(ill.motor.Position, out int illBush);
                snap.illusions.Add(new IllusionSnap
                {
                    id = ill.id,
                    ownerHeroId = ill.ownerHeroId,
                    team = ill.team,
                    x = ill.motor.Position.x,
                    y = ill.motor.Position.y,
                    headingDeg = ill.motor.HeadingDegrees,
                    speed = ill.motor.Speed,
                    hp = ill.hp,
                    maxHp = ill.maxHp,
                    timeLeft = ill.timeLeft,
                    isLaserDecoy = ill.isLaserDecoy,
                    controllable = !ill.isLaserDecoy,
                    decoyRadius = ill.decoyRadius,
                    laserStacks = ill.laserStacks,
                    visibleToBlue = !tuning.isStandardMode || ill.team == LaneTeam.Blue || IsPointVisibleToTeam(LaneTeam.Blue, ill.motor.Position, illInBush, illBush, false),
                    visibleToRed = !tuning.isStandardMode || ill.team == LaneTeam.Red || IsPointVisibleToTeam(LaneTeam.Red, ill.motor.Position, illInBush, illBush, false),
                });
            }

            for (int i = 0; i < projectiles.Count; i++)
            {
                ProjectileState p = projectiles[i];
                bool pInBush = map.IsInsideBush(p.pos, out int pBush);
                snap.projectiles.Add(new ProjectileSnap
                {
                    id = p.id,
                    ownerHeroId = p.sourceHeroId,
                    team = p.team,
                    kind = p.kind,
                    x = p.pos.x,
                    y = p.pos.y,
                    targetX = p.lastKnownTarget.x,
                    targetY = p.lastKnownTarget.y,
                    visibleToBlue = !tuning.isStandardMode || p.team == LaneTeam.Blue || IsPointVisibleToTeam(LaneTeam.Blue, p.pos, pInBush, pBush, false),
                    visibleToRed = !tuning.isStandardMode || p.team == LaneTeam.Red || IsPointVisibleToTeam(LaneTeam.Red, p.pos, pInBush, pBush, false),
                });
            }

            for (int i = 0; i < orbs.Count; i++)
            {
                OrbState o = orbs[i];
                bool oInBush = map.IsInsideBush(o.pos, out int oBush);
                snap.orbs.Add(new OrbSnap
                {
                    id = o.id,
                    ownerHeroId = o.ownerHeroId,
                    ownerTeam = o.ownerTeam,
                    x = o.pos.x,
                    y = o.pos.y,
                    timeLeft = o.timeLeft,
                    duration = o.duration,
                    visibleToBlue = !tuning.isStandardMode || o.ownerTeam == LaneTeam.Blue || IsPointVisibleToTeam(LaneTeam.Blue, o.pos, oInBush, oBush, false),
                    visibleToRed = !tuning.isStandardMode || o.ownerTeam == LaneTeam.Red || IsPointVisibleToTeam(LaneTeam.Red, o.pos, oInBush, oBush, false),
                });
            }

            for (int i = 0; i < zones.Count; i++)
            {
                ZoneState z = zones[i];
                bool zInBush = map.IsInsideBush(z.pos, out int zBush);
                snap.zones.Add(new ZoneSnap
                {
                    ownerHeroId = z.ownerHeroId,
                    team = z.team,
                    x = z.pos.x,
                    y = z.pos.y,
                    radius = z.radius,
                    intensity = Mathf.Clamp01(z.elapsed / Mathf.Max(0.25f, z.duration)),
                    timeLeft = Mathf.Max(0f, z.duration - z.elapsed),
                    visibleToBlue = !tuning.isStandardMode || z.team == LaneTeam.Blue || IsPointVisibleToTeam(LaneTeam.Blue, z.pos, zInBush, zBush, false),
                    visibleToRed = !tuning.isStandardMode || z.team == LaneTeam.Red || IsPointVisibleToTeam(LaneTeam.Red, z.pos, zInBush, zBush, false),
                });
            }

            for (int i = 0; i < events.Count; i++)
            {
                snap.events.Add(events[i]);
            }

            for (int i = 0; i < laserBeams.Count; i++)
            {
                snap.beams.Add(laserBeams[i]);
            }

            for (int i = 0; i < monsters.Count; i++)
            {
                MonsterState mon = monsters[i];
                if (mon.hp <= 0f) continue;
                bool inBush = map.IsInsideBush(mon.motor.Position, out int mBush);
                snap.monsters.Add(new MonsterSnap
                {
                    id = mon.id,
                    campId = mon.campId,
                    zone = mon.zone,
                    archetype = mon.archetype,
                    isBuff = mon.isBuff,
                    isRiverWanderer = mon.isRiverWanderer,
                    provoked = mon.provoked,
                    returning = mon.returning,
                    slamWindup = mon.slamWindupTimer > 0f,
                    slamProgress = mon.slamWindupTimer > 0f ? 1f - Mathf.Clamp01(mon.slamWindupTimer / Mathf.Max(0.1f, mon.slamWindupDuration)) : 0f,
                    speed = mon.motor.Speed,
                    attacking = mon.attackWindingUp,
                    attackProgress = mon.attackWindingUp ? 1f - Mathf.Clamp01(mon.attackWindupTimer / Mathf.Max(0.05f, mon.attackWindupDuration)) : 0f,
                    recovering = mon.attackRecoverTimer > 0f,
                    isRanged = mon.isRanged,
                    slamX = mon.slamCenter.x,
                    slamY = mon.slamCenter.y,
                    slamRadius = mon.slamRadius,
                    x = mon.motor.Position.x,
                    y = mon.motor.Position.y,
                    headingDeg = mon.motor.HeadingDegrees,
                    hp = mon.hp,
                    maxHp = mon.maxHp,
                    visibleToBlue = !tuning.isStandardMode || IsPointVisibleToTeam(LaneTeam.Blue, mon.motor.Position, inBush, mBush, false),
                    visibleToRed = !tuning.isStandardMode || IsPointVisibleToTeam(LaneTeam.Red, mon.motor.Position, inBush, mBush, false),
                });
            }

            for (int i = 0; i < wards.Count; i++)
            {
                WardState w = wards[i];
                if (w.hp <= 0) continue;
                snap.wards.Add(new WardSnap
                {
                    id = w.id,
                    team = w.team,
                    ownerHeroId = w.ownerHeroId,
                    isSentry = w.isSentry,
                    x = w.pos.x,
                    y = w.pos.y,
                    hp = w.hp,
                    maxHp = w.maxHp,
                    timeLeft = w.timeLeft,
                    maxDuration = w.maxDuration,
                    visibleToBlue = IsWardVisibleToTeam(w, LaneTeam.Blue),
                    visibleToRed = IsWardVisibleToTeam(w, LaneTeam.Red),
                });
            }

            for (int i = 0; i < riverShrines.Count; i++)
            {
                RiverShrineState s = riverShrines[i];
                snap.riverShrines.Add(new RiverShrineSnap
                {
                    id = s.id,
                    team = s.team,
                    half = s.half,
                    x = s.pos.x,
                    y = s.pos.y,
                    timeLeft = s.timeLeft,
                    radius = s.radius,
                });
            }

            snap.nextWandererHalf = nextWandererHalf ?? string.Empty;
            snap.nextWandererTime = nextWandererTimeAbs;
            snap.blueSiegeBuffTimer = blueSiegeBuffTimer;
            snap.redSiegeBuffTimer = redSiegeBuffTimer;
            snap.blueProsperityBlessings = blueProsperityBlessings.ToArray();
            snap.redProsperityBlessings = redProsperityBlessings.ToArray();
            snap.blueSiegeBlessingId = blueSiegeBlessingId;
            snap.redSiegeBlessingId = redSiegeBlessingId;
            snap.jungleFirstSpawnSeconds = tuning.jungleFirstSpawnSeconds;
            PopulateMajorObjectiveSnapshots(snap.majorObjectives);
            PopulateBombPlanterSnapshots(snap);
            PopulateSnapshotPotentialTelemetry(snap);

            return snap;
        }

        private void PopulateSnapshotPotentialTelemetry(LaneSnapshot snap)
        {
            float blueCoreHp = 1f, redCoreHp = 1f;
            bool sawBlueCore = false, sawRedCore = false;
            float blueStructSum = 0f, redStructSum = 0f;
            int blueAlive = 0, redAlive = 0;

            for (int i = 0; i < towers.Count; i++)
            {
                TowerState tw = towers[i];
                float hpPct = tw.alive && tw.maxHp > 0.1f ? Mathf.Clamp01(tw.hp / tw.maxHp) : 0f;
                if (tw.team == LaneTeam.Blue)
                {
                    if (tw.alive) blueAlive++;
                    blueStructSum += hpPct;
                    if (tw.structureKind == LaneStructureKind.Core || (tuning.outerTowerEndsMatch && !sawBlueCore))
                    {
                        blueCoreHp = hpPct;
                        sawBlueCore = true;
                    }
                }
                else
                {
                    if (tw.alive) redAlive++;
                    redStructSum += hpPct;
                    if (tw.structureKind == LaneStructureKind.Core || (tuning.outerTowerEndsMatch && !sawRedCore))
                    {
                        redCoreHp = hpPct;
                        sawRedCore = true;
                    }
                }
            }
            snap.blueCoreHpPct = blueCoreHp;
            snap.redCoreHpPct = redCoreHp;
            snap.blueStructHpPctSum = blueStructSum;
            snap.redStructHpPctSum = redStructSum;
            snap.blueStructAlive = blueAlive;
            snap.redStructAlive = redAlive;

            int bGold = 0, rGold = 0, bCnt = 0, rCnt = 0;
            float bXp = 0f, rXp = 0f, bReadySum = 0f, rReadySum = 0f;
            for (int i = 0; i < heroes.Count; i++)
            {
                HeroState h = heroes[i];
                float hpR = h.phase == LanePhase.Dead || h.maxHp <= 0.1f ? 0f : Mathf.Clamp01(h.hp / h.maxHp);
                float manaR = (h.resourceKind == HeroResourceKind.Mana && h.maxMana > 0.1f) ? Mathf.Clamp01(h.mana / h.maxMana) : 1f;
                int readySkills = 0;
                if (h.rankQ > 0 && h.cdQ <= 0.05f) readySkills++;
                if (h.rankW > 0 && h.cdW <= 0.05f) readySkills++;
                if (h.rankE > 0 && h.cdE <= 0.05f) readySkills++;
                if (h.rankR > 0 && h.cdR <= 0.05f) readySkills++;
                float readiness = h.phase == LanePhase.Dead ? 0f : (0.60f * hpR + 0.20f * manaR + 0.20f * (readySkills / 4f));

                if (h.team == LaneTeam.Blue)
                {
                    bGold += Mathf.RoundToInt(h.totalGoldEarned);
                    bXp += h.totalXpEarned;
                    bReadySum += readiness;
                    bCnt++;
                }
                else
                {
                    rGold += Mathf.RoundToInt(h.totalGoldEarned);
                    rXp += h.totalXpEarned;
                    rReadySum += readiness;
                    rCnt++;
                }
            }
            snap.blueTeamGold = bGold;
            snap.redTeamGold = rGold;
            snap.blueTeamXp = bXp;
            snap.redTeamXp = rXp;
            snap.blueReadiness = bCnt > 0 ? Mathf.Clamp01(bReadySum / bCnt) : 0f;
            snap.redReadiness = rCnt > 0 ? Mathf.Clamp01(rReadySum / rCnt) : 0f;

            snap.blueEpicCount = BlueProsperityCaptures + BlueSiegeCaptures;
            snap.redEpicCount = RedProsperityCaptures + RedSiegeCaptures;
            snap.blueBlessingCount = blueProsperityBlessings.Count + (blueSiegeBuffTimer > 0f ? 1 : 0);
            snap.redBlessingCount = redProsperityBlessings.Count + (redSiegeBuffTimer > 0f ? 1 : 0);

            Vector2 bF = map.FountainPos(LaneTeam.Blue);
            Vector2 rF = map.FountainPos(LaneTeam.Red);
            Vector2 axisVec = rF - bF;
            float span = axisVec.magnitude;
            float lp = 0f;
            if (span >= 10f)
            {
                Vector2 axis = axisVec / span;
                Vector2 mid = 0.5f * (bF + rF);
                float halfLen = 0.5f * span;
                float bPush = 0f, rPush = 0f;
                int bM = 0, rM = 0;
                for (int i = 0; i < minions.Count; i++)
                {
                    MinionState m = minions[i];
                    if (m.hp <= 0f) continue;
                    float coord = Mathf.Clamp(Vector2.Dot(m.motor.Position - mid, axis) / halfLen, -1f, 1f);
                    if (m.team == LaneTeam.Blue) { bPush += 0.5f * (1f + coord); bM++; }
                    else { rPush += 0.5f * (1f - coord); rM++; }
                }
                float bAvg = bM > 0 ? bPush / bM : 0.5f;
                float rAvg = rM > 0 ? rPush / rM : 0.5f;
                lp = Mathf.Clamp(bAvg - rAvg, -1f, 1f);
            }
            snap.lanePressureAvg = lp;
        }

        public static HeroResourceKind GetHeroResourceKind(LaneHeroId heroId)
        {
            return (heroId == LaneHeroId.Miravel || heroId == LaneHeroId.LaserShooter || heroId == LaneHeroId.BombPlanter)
                ? HeroResourceKind.Mana
                : HeroResourceKind.None;
        }

        public static AbilityResourceSpec GetAbilityResourceSpec(LaneHeroId heroId, LaneAbilitySlot slot, LaneTuning t)
        {
            if (t == null) t = new LaneTuning();
            if (heroId == LaneHeroId.Miravel)
            {
                switch (slot)
                {
                    case LaneAbilitySlot.W:
                        return new AbilityResourceSpec(HeroResourceKind.Mana, ResourceCostMode.Flat, t.miravelWManaBase, t.miravelWManaPerRank, usesCostReduction: true);
                    case LaneAbilitySlot.E:
                        return new AbilityResourceSpec(HeroResourceKind.Mana, ResourceCostMode.Flat, t.miravelEManaBase, t.miravelEManaPerRank, usesCostReduction: true);
                    case LaneAbilitySlot.R:
                        return new AbilityResourceSpec(HeroResourceKind.Mana, ResourceCostMode.ContinuousPerSecond, t.miravelRManaPerSecBase, t.miravelRManaPerSecPerRank, usesCostReduction: true);
                    default:
                        return new AbilityResourceSpec(HeroResourceKind.Mana, ResourceCostMode.None, 0f, 0f, usesCostReduction: false);
                }
            }
            if (heroId == LaneHeroId.LaserShooter)
            {
                switch (slot)
                {
                    case LaneAbilitySlot.Q:
                        return new AbilityResourceSpec(HeroResourceKind.Mana, ResourceCostMode.Flat, t.laserQManaBase, t.laserQManaPerRank, usesCostReduction: true);
                    case LaneAbilitySlot.W:
                        return new AbilityResourceSpec(HeroResourceKind.Mana, ResourceCostMode.Flat, t.laserWManaBase, t.laserWManaPerRank, usesCostReduction: true);
                    case LaneAbilitySlot.E:
                        return new AbilityResourceSpec(HeroResourceKind.Mana, ResourceCostMode.Flat, t.laserEManaFlat, 0f, usesCostReduction: true);
                    case LaneAbilitySlot.R:
                        return new AbilityResourceSpec(HeroResourceKind.Mana, ResourceCostMode.Flat, t.laserRManaUpfront, 0f, usesCostReduction: true);
                    default:
                        return new AbilityResourceSpec(HeroResourceKind.Mana, ResourceCostMode.None, 0f, 0f, usesCostReduction: false);
                }
            }
            if (heroId == LaneHeroId.BombPlanter)
            {
                switch (slot)
                {
                    case LaneAbilitySlot.Q:
                        return new AbilityResourceSpec(HeroResourceKind.Mana, ResourceCostMode.Flat, t.bombQManaBase, t.bombQManaPerRank, usesCostReduction: true);
                    case LaneAbilitySlot.W:
                        // Approved rule: Bomb Planter W is completely free (entry AND return)
                        return new AbilityResourceSpec(HeroResourceKind.Mana, ResourceCostMode.None, 0f, 0f, usesCostReduction: false);
                    case LaneAbilitySlot.E:
                        return new AbilityResourceSpec(HeroResourceKind.Mana, ResourceCostMode.Flat, t.bombEManaBase, t.bombEManaPerRank, usesCostReduction: true);
                    case LaneAbilitySlot.R:
                        return new AbilityResourceSpec(HeroResourceKind.Mana, ResourceCostMode.Flat, t.bombRManaBase, t.bombRManaPerRank, usesCostReduction: true);
                    default:
                        return new AbilityResourceSpec(HeroResourceKind.Mana, ResourceCostMode.None, 0f, 0f, usesCostReduction: false);
                }
            }
            return default;
        }

        private float EvaluateAbilityResourceCost(HeroState h, LaneAbilitySlot slot)
        {
            if (h == null || h.resourceKind == HeroResourceKind.None) return 0f;
            AbilityResourceSpec spec = GetAbilityResourceSpec(h.heroId, slot, tuning);
            if (spec.Mode == ResourceCostMode.None) return 0f;
            int rank = slot == LaneAbilitySlot.Q ? h.rankQ
                : (slot == LaneAbilitySlot.W ? h.rankW
                : (slot == LaneAbilitySlot.E ? h.rankE : h.rankR));
            if (rank <= 0) rank = 1;
            return spec.EvaluateEffectiveCost(rank, h.maxMana, h.mana, h.rcrPct);
        }

        public float ComputeEffectiveAbilityCost(LaneTeam team, LaneAbilitySlot slot)
        {
            return EvaluateAbilityResourceCost(GetHero(team), slot);
        }

        public void SetHeroManaForTest(LaneTeam team, float manaAmount)
        {
            HeroState h = GetHero(team);
            h.mana = h.resourceKind == HeroResourceKind.Mana ? Mathf.Clamp(manaAmount, 0f, h.maxMana) : 0f;
        }

        public void SetHeroGoldForTest(LaneTeam team, int gold)
        {
            HeroState h = GetHero(team);
            h.goldExact = Mathf.Max(0, gold);
        }

        public void SetHeroHpForTest(LaneTeam team, float hpAmount)
        {
            HeroState h = GetHero(team);
            if (h.phase == LanePhase.Dead) return;
            h.hp = Mathf.Clamp(hpAmount, 1f, h.maxHp);
        }

        public void SetHeroHpForTest(int actorHeroId, float hpAmount)
        {
            HeroState h = FindHeroById(actorHeroId);
            if (h == null || h.phase == LanePhase.Dead) return;
            h.hp = Mathf.Clamp(hpAmount, 1f, h.maxHp);
        }

        public void SetStructureHpForTest(int structureId, float hpAmount)
        {
            for (int i = 0; i < towers.Count; i++)
            {
                if (towers[i].id == structureId && towers[i].alive)
                {
                    towers[i].hp = Mathf.Clamp(hpAmount, 1f, towers[i].maxHp);
                    return;
                }
            }
        }

        public void ApplyMinionDamageForTest(int minionId, float rawDamage)
        {
            for (int i = 0; i < minions.Count; i++)
            {
                if (minions[i].id == minionId && minions[i].hp > 0f)
                {
                    LaneTeam opp = minions[i].team == LaneTeam.Blue ? LaneTeam.Red : LaneTeam.Blue;
                    DealDamageToMinion(minions[i], rawDamage, isMagic: false, attackerHeroId: 0, attackerTeam: opp);
                    return;
                }
            }
        }

        public void SetHeroCombatModifiersForTest(int actorHeroId, float abilityFlatMs = 0f, float tenacity = 0f, float lifesteal = 0f, float shieldHp = 0f, float shieldTimer = 0f, float invulnTimer = 0f, float rootTimer = 0f, float silenceTimer = 0f, bool unstoppable = false)
        {
            HeroState h = FindHeroById(actorHeroId);
            if (h == null) return;
            h.testAbilityFlatMs = abilityFlatMs;
            h.testTenacity = Mathf.Clamp(tenacity, 0f, 0.75f);
            h.testLifesteal = Mathf.Max(0f, lifesteal);
            if (shieldHp > 0f) { h.shieldHp = shieldHp; h.shieldTimer = Mathf.Max(0.1f, shieldTimer); }
            h.invulnerableTimer = invulnTimer;
            h.rootTimer = rootTimer;
            h.silenceTimer = silenceTimer;
            h.unstoppableActive = unstoppable;
            RecalcHeroStats(h, preserveHpRatio: true);
        }

        public void HealHeroForTest(int healerActorId, int targetActorId, float rawHeal)
        {
            HeroState target = FindHeroById(targetActorId);
            if (target != null) HealHero(target, rawHeal, HealSourceKind.AbilityOrItem, applyHealPower: true, sourceHeroId: healerActorId);
        }

        public void ApplyDamageForTest(LaneTeam targetTeam, float rawDamage, bool isMagic, bool isTrueDamage, LaneTeam attackerTeam, DamageFlags flags = DamageFlags.None)
        {
            HeroState target = GetHero(targetTeam);
            HeroState attacker = GetHero(attackerTeam);
            DealDamageToHero(target, rawDamage, isMagic, isTrueDamage, attacker.id, attacker.team, triggerMiravelWard: false, flags: flags);
        }

        public void ApplyDamageFromAttackerIdForTest(LaneTeam targetTeam, int attackerId, float rawDamage, bool isMagic, LaneTeam attackerTeam, DamageFlags flags = DamageFlags.None)
        {
            HeroState target = GetHero(targetTeam);
            DealDamageToHero(target, rawDamage, isMagic, false, attackerId, attackerTeam, triggerMiravelWard: false, flags: flags);
        }

        public float ApplyDisplacementForTest(LaneTeam targetTeam, Vector2 dir, float distance, LaneTeam attackerTeam)
        {
            HeroState target = GetHero(targetTeam);
            HeroState attacker = GetHero(attackerTeam);
            Vector2 before = target.motor.Position;
            ApplyDisplacementToHero(target, dir, distance, attacker.id);
            return Vector2.Distance(before, target.motor.Position);
        }

        public void ApplyStunForTest(int targetHeroId, float duration, int attackerHeroId = 0)
        {
            HeroState target = FindHeroById(targetHeroId);
            if (target != null) ApplyStunToHero(target, duration, attackerHeroId);
        }

        public void ApplyRootForTest(int targetHeroId, float duration, int attackerHeroId = 0)
        {
            HeroState target = FindHeroById(targetHeroId);
            if (target != null) ApplyRootToHero(target, duration, attackerHeroId);
        }

        public void ApplySilenceForTest(int targetHeroId, float duration, int attackerHeroId = 0)
        {
            HeroState target = FindHeroById(targetHeroId);
            if (target != null) ApplySilenceToHero(target, duration, attackerHeroId);
        }

        public bool TryConsumeResourceSpec(LaneTeam team, AbilityResourceSpec spec, int rank, out float spent)
        {
            return TryConsumeResourceSpec(GetHero(team), spec, rank, out spent);
        }

        private bool TryConsumeResourceSpec(HeroState h, AbilityResourceSpec spec, int rank, out float spent)
        {
            spent = 0f;
            if (h == null || h.resourceKind != spec.ResourceKind || spec.ResourceKind == HeroResourceKind.None || spec.Mode == ResourceCostMode.None)
            {
                return true;
            }
            float cost = spec.EvaluateEffectiveCost(Mathf.Max(1, rank), h.maxMana, h.mana, h.rcrPct);
            if (spec.Mode == ResourceCostMode.ContinuousPerSecond)
            {
                float minRequired = Mathf.Max(1f, cost * tuning.miravelRMinStartFraction);
                if (h.mana + 0.0001f < minRequired)
                {
                    EmitInsufficientManaFeedback(h);
                    return false;
                }
                return true;
            }
            if (h.mana + 0.0001f < cost)
            {
                EmitInsufficientManaFeedback(h);
                return false;
            }
            spent = Mathf.Min(h.mana, cost);
            h.mana = Mathf.Max(0f, h.mana - spent);
            float refund = 0f;
            if (spent > 0f && spec.Mode == ResourceCostMode.Flat && h.HasPassive(ItemPassiveFlags.FrugalFocus))
            {
                float beforeRef = h.mana;
                h.mana = Mathf.Min(h.maxMana, h.mana + spent * tuning.frugalFocusRefundRatio);
                refund = Mathf.Max(0f, h.mana - beforeRef);
            }
            h.telemetry.manaSpent += Mathf.Max(0f, spent - refund);
            return true;
        }

        private bool TryConsumeHeroAbilityResource(HeroState h, LaneAbilitySlot slot)
        {
            if (h == null || h.resourceKind == HeroResourceKind.None) return true;
            AbilityResourceSpec spec = GetAbilityResourceSpec(h.heroId, slot, tuning);
            int rank = slot == LaneAbilitySlot.Q ? h.rankQ
                : (slot == LaneAbilitySlot.W ? h.rankW
                : (slot == LaneAbilitySlot.E ? h.rankE : h.rankR));
            return TryConsumeResourceSpec(h, spec, Mathf.Max(1, rank), out _);
        }

        public HeroMatchStats[] CollectMatchStats()
        {
            var stats = new HeroMatchStats[heroes.Count];
            for (int i = 0; i < heroes.Count; i++)
            {
                HeroState h = heroes[i];
                var itemsCopy = new int[LaneItems.MaxSlots];
                Array.Copy(h.items, itemsCopy, LaneItems.MaxSlots);
                h.telemetry.totalGoldEarned = Mathf.RoundToInt(h.totalGoldEarned);
                h.telemetry.totalXpEarned = h.totalXpEarned;
                h.telemetry.kills = h.kills;
                h.telemetry.deaths = h.deaths;
                h.telemetry.assists = h.assists;
                stats[i] = new HeroMatchStats
                {
                    actorHeroId = h.id,
                    team = h.team,
                    heroId = h.heroId,
                    level = h.level,
                    kills = h.kills,
                    deaths = h.deaths,
                    assists = h.assists,
                    creepScore = h.creepScore,
                    monsterKills = h.monsterKills,
                    currentGold = Mathf.FloorToInt(h.goldExact),
                    totalGoldEarned = Mathf.RoundToInt(h.totalGoldEarned),
                    totalXpEarned = h.totalXpEarned,
                    starterItemId = h.starterItemId,
                    completedItemIds = itemsCopy,
                    damageDealtToHeroes = h.damageDealtToHeroes,
                    damageDealtTotal = h.damageDealtTotal,
                    damageReceived = h.damageReceived,
                    healingDone = h.healingDone,
                    towersDestroyed = h.towersDestroyed,
                    objectivesCaptured = h.objectivesCaptured,
                    castsQ = h.castsQ,
                    castsW = h.castsW,
                    castsE = h.castsE,
                    castsR = h.castsR,
                    timingChecksPassed = h.timingChecksPassed,
                    timingChecksFailed = h.timingChecksFailed,
                    allPassiveAwakenings = h.allPassiveAwakenings,
                    bombsPlanted = h.bombsPlanted,
                    bombsDetonated = h.bombsDetonated,
                    telemetry = h.telemetry,
                };
            }
            return stats;
        }

        public BotPotentialStateSnapshot ComputePotentialState(LaneTeam perspective)
        {
            float blueCoreHp = 1f, redCoreHp = 1f;
            bool sawBlueCore = false, sawRedCore = false;
            float blueStructSum = 0f, redStructSum = 0f;
            int blueAlive = 0, redAlive = 0;

            for (int i = 0; i < towers.Count; i++)
            {
                TowerState tw = towers[i];
                float hpPct = tw.alive && tw.maxHp > 0.1f ? Mathf.Clamp01(tw.hp / tw.maxHp) : 0f;
                if (tw.team == LaneTeam.Blue)
                {
                    if (tw.alive) blueAlive++;
                    blueStructSum += hpPct;
                    if (tw.structureKind == LaneStructureKind.Core || (tuning.outerTowerEndsMatch && !sawBlueCore))
                    {
                        blueCoreHp = hpPct;
                        sawBlueCore = true;
                    }
                }
                else
                {
                    if (tw.alive) redAlive++;
                    redStructSum += hpPct;
                    if (tw.structureKind == LaneStructureKind.Core || (tuning.outerTowerEndsMatch && !sawRedCore))
                    {
                        redCoreHp = hpPct;
                        sawRedCore = true;
                    }
                }
            }

            int bGold = 0, rGold = 0, bKills = 0, rKills = 0, bCnt = 0, rCnt = 0;
            float bXp = 0f, rXp = 0f, bReadySum = 0f, rReadySum = 0f;
            for (int i = 0; i < heroes.Count; i++)
            {
                HeroState h = heroes[i];
                float hpR = h.phase == LanePhase.Dead || h.maxHp <= 0.1f ? 0f : Mathf.Clamp01(h.hp / h.maxHp);
                float manaR = (h.resourceKind == HeroResourceKind.Mana && h.maxMana > 0.1f) ? Mathf.Clamp01(h.mana / h.maxMana) : 1f;
                int readySkills = 0;
                if (h.rankQ > 0 && h.cdQ <= 0.05f) readySkills++;
                if (h.rankW > 0 && h.cdW <= 0.05f) readySkills++;
                if (h.rankE > 0 && h.cdE <= 0.05f) readySkills++;
                if (h.rankR > 0 && h.cdR <= 0.05f) readySkills++;
                float readiness = h.phase == LanePhase.Dead ? 0f : (0.60f * hpR + 0.20f * manaR + 0.20f * (readySkills / 4f));

                if (h.team == LaneTeam.Blue)
                {
                    bGold += Mathf.RoundToInt(h.totalGoldEarned);
                    bXp += h.totalXpEarned;
                    bKills += h.kills;
                    bReadySum += readiness;
                    bCnt++;
                }
                else
                {
                    rGold += Mathf.RoundToInt(h.totalGoldEarned);
                    rXp += h.totalXpEarned;
                    rKills += h.kills;
                    rReadySum += readiness;
                    rCnt++;
                }
            }

            float lp = ComputeLiveLanePressureAvg();
            return BuildPotentialState(
                blueCoreHp, redCoreHp, blueStructSum, redStructSum, blueAlive, redAlive,
                bGold, rGold, bXp, rXp, bKills, rKills,
                BlueProsperityCaptures + BlueSiegeCaptures, RedProsperityCaptures + RedSiegeCaptures,
                blueProsperityBlessings.Count + (blueSiegeBuffTimer > 0f ? 1 : 0),
                redProsperityBlessings.Count + (redSiegeBuffTimer > 0f ? 1 : 0),
                bCnt > 0 ? Mathf.Clamp01(bReadySum / bCnt) : 0f,
                rCnt > 0 ? Mathf.Clamp01(rReadySum / rCnt) : 0f,
                lp, perspective);
        }

        public static BotPotentialStateSnapshot ComputePotentialState(LaneSnapshot snap, LaneTeam perspective)
        {
            if (snap == null) return default;
            int bKills = 0, rKills = 0;
            if (snap.heroes != null)
            {
                for (int i = 0; i < snap.heroes.Count; i++)
                {
                    HeroSnap hs = snap.heroes[i];
                    if (hs.team == LaneTeam.Blue) bKills += hs.kills;
                    else rKills += hs.kills;
                }
            }
            return BuildPotentialState(
                snap.blueCoreHpPct, snap.redCoreHpPct, snap.blueStructHpPctSum, snap.redStructHpPctSum,
                snap.blueStructAlive, snap.redStructAlive,
                snap.blueTeamGold, snap.redTeamGold, snap.blueTeamXp, snap.redTeamXp,
                bKills, rKills,
                snap.blueEpicCount, snap.redEpicCount,
                snap.blueBlessingCount, snap.redBlessingCount,
                snap.blueReadiness, snap.redReadiness,
                snap.lanePressureAvg, perspective);
        }

        private float ComputeLiveLanePressureAvg()
        {
            Vector2 bF = map.FountainPos(LaneTeam.Blue);
            Vector2 rF = map.FountainPos(LaneTeam.Red);
            Vector2 axisVec = rF - bF;
            float span = axisVec.magnitude;
            if (span < 10f) return 0f;
            Vector2 axis = axisVec / span;
            Vector2 mid = 0.5f * (bF + rF);
            float halfLen = 0.5f * span;
            float bPush = 0f, rPush = 0f;
            int bM = 0, rM = 0;
            for (int i = 0; i < minions.Count; i++)
            {
                MinionState m = minions[i];
                if (m.hp <= 0f) continue;
                float coord = Mathf.Clamp(Vector2.Dot(m.motor.Position - mid, axis) / halfLen, -1f, 1f);
                if (m.team == LaneTeam.Blue) { bPush += 0.5f * (1f + coord); bM++; }
                else { rPush += 0.5f * (1f - coord); rM++; }
            }
            float bAvg = bM > 0 ? bPush / bM : 0.5f;
            float rAvg = rM > 0 ? rPush / rM : 0.5f;
            return Mathf.Clamp(bAvg - rAvg, -1f, 1f);
        }

        private static BotPotentialStateSnapshot BuildPotentialState(
            float blueCoreHpPct, float redCoreHpPct,
            float blueStructHpPctSum, float redStructHpPctSum,
            int blueStructAlive, int redStructAlive,
            int blueTeamGold, int redTeamGold,
            float blueTeamXp, float redTeamXp,
            int blueKills, int redKills,
            int blueEpicCount, int redEpicCount,
            int blueBlessingCount, int redBlessingCount,
            float blueReadiness, float redReadiness,
            float lanePressureAvg,
            LaneTeam perspective)
        {
            int sign = perspective == LaneTeam.Blue ? 1 : -1;
            float coreAdv = Mathf.Clamp(blueCoreHpPct - redCoreHpPct, -1f, 1f);
            float structHpAdv = Mathf.Clamp((blueStructHpPctSum - redStructHpPctSum) / 8f, -1f, 1f);
            float coreStructAdv = sign * Mathf.Clamp(0.55f * coreAdv + 0.45f * structHpAdv, -1f, 1f);

            int rawGoldDiff = blueTeamGold - redTeamGold;
            float rawXpDiff = blueTeamXp - redTeamXp;
            float goldAdv = Mathf.Clamp(rawGoldDiff / Mathf.Max(2500f, 0.25f * (blueTeamGold + redTeamGold)), -1f, 1f);
            float xpAdv = Mathf.Clamp(rawXpDiff / Mathf.Max(2500f, 0.25f * (blueTeamXp + redTeamXp)), -1f, 1f);
            float econProgAdv = sign * Mathf.Clamp(0.60f * goldAdv + 0.40f * xpAdv, -1f, 1f);

            float epicAdv = Mathf.Clamp((blueEpicCount - redEpicCount) / 3f, -1f, 1f);
            float blessAdv = Mathf.Clamp((blueBlessingCount - redBlessingCount) / 3f, -1f, 1f);
            float epicBlessingAdv = sign * Mathf.Clamp(0.55f * epicAdv + 0.45f * blessAdv, -1f, 1f);

            float combatReadinessAdv = sign * Mathf.Clamp(blueReadiness - redReadiness, -1f, 1f);
            float lanePressureAdv = sign * Mathf.Clamp(lanePressureAvg, -1f, 1f);

            return new BotPotentialStateSnapshot
            {
                coreStructAdv = coreStructAdv,
                econProgAdv = econProgAdv,
                epicBlessingAdv = epicBlessingAdv,
                combatReadinessAdv = combatReadinessAdv,
                lanePressureAdv = lanePressureAdv,
                blueCoreHpPct = blueCoreHpPct,
                redCoreHpPct = redCoreHpPct,
                teamGoldDiff = sign * rawGoldDiff,
                teamXpDiff = sign * rawXpDiff,
                teamKillsDiff = sign * (blueKills - redKills),
                teamStructDiff = sign * (blueStructAlive - redStructAlive),
            };
        }

        public void FillTeamTelemetryTotals(LaneTeam team, out int totalKills, out int totalDeaths, out int totalGold, out float totalXp, out int totalObjs)
        {
            totalKills = 0;
            totalDeaths = 0;
            totalGold = 0;
            totalXp = 0f;
            for (int i = 0; i < heroes.Count; i++)
            {
                HeroState h = heroes[i];
                if (h.team != team) continue;
                totalKills += h.kills;
                totalDeaths += h.deaths;
                totalGold += Mathf.RoundToInt(h.totalGoldEarned);
                totalXp += h.totalXpEarned;
            }
            totalObjs = team == LaneTeam.Blue
                ? (BlueProsperityCaptures + BlueSiegeCaptures)
                : (RedProsperityCaptures + RedSiegeCaptures);
        }

        private void EmitInsufficientManaFeedback(HeroState h)
        {
            if (h.lowManaPopupCd > 0f) return;
            h.lowManaPopupCd = 0.85f;
            PushEvent(LaneEventKind.InsufficientMana, h.team, h.motor.Position, Vector2.up, 0.9f, h.mana, "Not enough Mana");
        }
    }
}
