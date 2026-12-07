using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using Unity.Profiling;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Moba.LaneSlice
{
    /// <summary>
    /// Entry scene controller for WoodlandLane (Milestone 3+4).
    /// Orchestrates lobby setup, 30 Hz authoritative simulation, Unity Relay / TCP links,
    /// MOBA quick-cast + Attack-Move controls, and CLI smoke-test hooks.
    /// </summary>
    public sealed class LaneScene : MonoBehaviour
    {
        public LaneTuning tuning = new LaneTuning();

        private enum SessionMode
        {
            Lobby = 0,
            Practice = 1,
            Host = 2,
            Guest = 3,
        }

        private SessionMode mode = SessionMode.Lobby;
        private MatchModeId selectedMatchMode = MatchModeId.QuickTesting_WoodlandLane;
        private RosterPresetKind rosterPreset = RosterPresetKind.OneVsOne;
        private readonly List<MatchRosterSlot> lobbyRoster = new List<MatchRosterSlot>();
        private readonly Dictionary<int, int> peerToActorHeroId = new Dictionary<int, int>();
        private readonly List<LaneBot> activeBots = new List<LaneBot>();
        private BotTeamCommBus blueBotComms;
        private BotTeamCommBus redBotComms;
        public IReadOnlyList<LaneBot> ActiveBots => activeBots;
        public BotTeamCommBus BlueBotComms => blueBotComms;
        public BotTeamCommBus RedBotComms => redBotComms;
        public LaneSnapshot LatestSnap => latestSnap;
        private float exploreReferenceSpeed = 2.40f;
        private LaneTuning activeTuning;
        private LaneHeroId localPick = LaneHeroId.Ogre;
        private LaneHeroId botOrRemotePick = LaneHeroId.Miravel;
        private LaneTeam localTeam = LaneTeam.Blue;
        private int localActorHeroId = 1;
        private int cliWaitPeers = 1;
        private float cliAutoExitSeconds;
        private float cliSessionElapsed;

        private LaneMatch match;
        private LaneBot bot;
        private ILaneLink link;
        private LaneWorld world;
        private LaneHud hud;
        private LaneUpdater updater;
        private LaneAbilityPreview abilityPreview;
        private LaneSnapshot latestSnap;
        private Camera mainCam;

        private float simAccum;
        private int hoveredEntityId;
        private string cliStatus = string.Empty;
        private bool hostStartSent;
        private bool headlessMode;
        private string perfBenchOutPath;
        private string uiShotsOutDir;
        private string v041ShotsOutDir;
        private string v050ShotsOutDir;
        private bool benchMeasureActive;
        private float benchUpdateMsAccum;
        private float benchOnGuiMsAccum;
        private readonly Stopwatch benchSw = new Stopwatch();

        private PlayerSettingsStore settingsStore;
        private readonly LaneRtsSelection rtsSelection = new LaneRtsSelection();
        private readonly List<ControllableUnitInfo> scratchAuthorized = new List<ControllableUnitInfo>();
        private bool draggingSelectionBox;
        private Vector2 dragStartScreenPos;
        private Vector2 dragCurrentScreenPos;

        public LaneHeroId LocalPick => localPick;
        public LaneHeroId RemoteOrBotPick => botOrRemotePick;
        public MatchModeId SelectedMatchMode => selectedMatchMode;
        public RosterPresetKind SelectedRosterPreset => rosterPreset;
        public IReadOnlyList<MatchRosterSlot> LobbyRoster => lobbyRoster;
        public int LocalActorHeroId => localActorHeroId;
        public bool IsSpectator => mode != SessionMode.Lobby && localActorHeroId == 0;
        public bool IsDeveloperControlsAllowed => mode == SessionMode.Practice || (mode == SessionMode.Host && (link == null || link.ConnectedPeerCount == 0));
        public bool DevRevealAllFoW { get; set; }
        public float DevTimeScale { get; set; } = 1f;
        public int MatchSeed { get; set; } = 1001;
        public bool BotPersonalityVariation { get; set; } = true;
        public SpectatorVisionMode SpectatorVision { get; set; } = SpectatorVisionMode.Omniscient;
        public int SpectatorFollowHeroId { get; set; }
        public bool SpectatorFollowLocked { get; set; }
        public int SpectatorSelectedHeroId { get; set; }
        public bool SimPaused { get; set; }
        private int pendingSingleStepTicks;
        public float JungleFirstSpawnOverride { get; private set; } = 60f;
        public float ExploreReferenceSpeed => exploreReferenceSpeed;
        public LaneTuning ActiveTuning => activeTuning ?? tuning;
        public float ActiveMapHalfLength => match != null && match.Map != null ? match.Map.HalfLength : ActiveTuning.laneHalfLength;
        public float ActiveMapHalfWidth => match != null && match.Map != null ? match.Map.HalfWidth : ActiveTuning.laneHalfWidth;
        public LaneHeroId ActiveHeroId
        {
            get
            {
                HeroSnap s = latestSnap != null ? FindLocalHero(latestSnap) : null;
                return s != null ? s.heroId : localPick;
            }
        }
        public HeroControlProfile ActiveControlProfile => HeroControlCatalog.ForHero(ActiveHeroId);
        public PlayerSettingsStore Settings => settingsStore;
        public LaneRtsSelection RtsSelection => rtsSelection;
        public bool IsRtsActiveForCurrentHero => ActiveControlProfile.IsRtsEnabled(settingsStore?.Data);
        public bool IsRtsDragBoxActive => IsRtsActiveForCurrentHero && draggingSelectionBox && (dragCurrentScreenPos - dragStartScreenPos).magnitude >= 6f;
        public Rect RtsDragBoxGuiRect
        {
            get
            {
                float xMin = Mathf.Min(dragStartScreenPos.x, dragCurrentScreenPos.x);
                float xMax = Mathf.Max(dragStartScreenPos.x, dragCurrentScreenPos.x);
                float yTop = Screen.height - Mathf.Max(dragStartScreenPos.y, dragCurrentScreenPos.y);
                float yBot = Screen.height - Mathf.Min(dragStartScreenPos.y, dragCurrentScreenPos.y);
                return Rect.MinMaxRect(xMin, yTop, xMax, yBot);
            }
        }
        public bool IsInMatch => mode != SessionMode.Lobby;
        public bool IsHostOrPractice => mode == SessionMode.Practice || mode == SessionMode.Host;
        public ILaneLink ActiveLink => link;
        public LaneUpdater Updater => updater;
        public LaneAbilityPreview AbilityPreview => abilityPreview;
        public string StatusBanner => link != null ? link.StatusText : cliStatus;

        private void Start()
        {
            headlessMode = Application.isBatchMode;
            Application.runInBackground = true;
            updater = new LaneUpdater();
            updater.RecoverFromPreviousUpdateIfNeeded();
            settingsStore = new PlayerSettingsStore(persistToDisk: !headlessMode);
            settingsStore.Load();

            mainCam = Camera.main;
            if (mainCam == null)
            {
                var camGo = new GameObject("Main Camera");
                mainCam = camGo.AddComponent<Camera>();
                mainCam.tag = "MainCamera";
            }
            mainCam.backgroundColor = new Color(0.11f, 0.14f, 0.12f);
            mainCam.fieldOfView = 45f;

            var map = new LaneMap(tuning);
            world = new LaneWorld(map);
            hud = new LaneHud(this, tuning);
            if (!headlessMode)
            {
                abilityPreview = new LaneAbilityPreview(tuning, enableRenderVisuals: true);
            }

            ApplyRosterPreset(RosterPresetKind.OneVsOne);
            ParseCliArgs();
        }

        private void ParseCliArgs()
        {
            string[] args = Environment.GetCommandLineArgs();
            string tcpHostBind = null;
            string tcpJoinEp = null;
            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], "-laneMode", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    string m = args[i + 1].Trim().ToLowerInvariant();
                    if (m == "1lane" || m == "1l") selectedMatchMode = MatchModeId.Standard_OneLane;
                    else if (m == "2lane" || m == "2l") selectedMatchMode = MatchModeId.Standard_TwoLane;
                    else if (m == "6v6" || m == "sylvan") selectedMatchMode = MatchModeId.SylvanMeridian_6v6;
                    else selectedMatchMode = MatchModeId.QuickTesting_WoodlandLane;
                }
                else if (string.Equals(args[i], "-lanePeers", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length &&
                         int.TryParse(args[i + 1], out int pc))
                {
                    cliWaitPeers = Mathf.Clamp(pc, 1, 11);
                    if (cliWaitPeers >= 2) ApplyRosterPreset(RosterPresetKind.TwoVsTwo);
                }
                else if (string.Equals(args[i], "-laneHero", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    string hk = args[i + 1].Trim().ToLowerInvariant();
                    if (hk == "miravel" || hk == "luis") localPick = LaneHeroId.Miravel;
                    else if (hk == "swordsman" || hk == "sword") localPick = LaneHeroId.Swordsman;
                    else if (hk == "laser" || hk == "lasershooter") localPick = LaneHeroId.LaserShooter;
                    else if (hk == "allpassive" || hk == "passive") localPick = LaneHeroId.AllPassive;
                    else if (hk == "bombplanter" || hk == "bomber" || hk == "bomb") localPick = LaneHeroId.BombPlanter;
                    else localPick = LaneHeroId.Ogre;
                    if (lobbyRoster.Count > 0) lobbyRoster[0].heroId = localPick;
                }
                else if (string.Equals(args[i], "-laneAutoExit", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length &&
                         float.TryParse(args[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out float exitS))
                {
                    cliAutoExitSeconds = Mathf.Max(0.5f, exitS);
                }
                else if (string.Equals(args[i], "-laneHost", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    tcpHostBind = args[i + 1];
                }
                else if (string.Equals(args[i], "-laneJoin", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    tcpJoinEp = args[i + 1];
                }
                else if (string.Equals(args[i], "-perfBench", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    perfBenchOutPath = args[i + 1];
                }
                else if (string.Equals(args[i], "-uiShots", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    uiShotsOutDir = args[i + 1];
                }
                else if (string.Equals(args[i], "-v041Shots", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    v041ShotsOutDir = args[i + 1];
                }
                else if (string.Equals(args[i], "-v050Shots", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    v050ShotsOutDir = args[i + 1];
                }
            }

            if (!string.IsNullOrEmpty(tcpHostBind))
            {
                TcpLaneLink.ParseEndpoint(tcpHostBind, 47777, out string host, out int port);
                StartHostTcp(host, port);
                return;
            }
            if (!string.IsNullOrEmpty(tcpJoinEp))
            {
                JoinTcp(tcpJoinEp);
                return;
            }

            if (!string.IsNullOrEmpty(perfBenchOutPath) && !headlessMode)
            {
                StartCoroutine(RunPerfBenchRoutine(perfBenchOutPath));
            }
            else if (!string.IsNullOrEmpty(uiShotsOutDir) && !headlessMode)
            {
                StartCoroutine(RunUiShotsRoutine(uiShotsOutDir));
            }
            else if (!string.IsNullOrEmpty(v041ShotsOutDir) && !headlessMode)
            {
                StartCoroutine(RunV041PlayabilityShotsRoutine(v041ShotsOutDir));
            }
            else if (!string.IsNullOrEmpty(v050ShotsOutDir) && !headlessMode)
            {
                StartCoroutine(RunV050ShowcaseShotsRoutine(v050ShotsOutDir));
            }
        }

        public void SetLocalPick(LaneHeroId hero)
        {
            localPick = hero;
            if (lobbyRoster.Count > 0 && lobbyRoster[0].control == RosterControlKind.Human)
            {
                lobbyRoster[0].heroId = hero;
            }
            if (link != null && link.IsConnected)
            {
                link.SendPick(hero);
                if (mode == SessionMode.Lobby && link.IsHost)
                {
                    BroadcastLobbyRoster();
                }
            }
        }

        private void BroadcastLobbyRoster()
        {
            if (link == null || !link.IsConnected) return;
            link.SendRosterSync(new MatchStartConfig
            {
                mode = selectedMatchMode,
                tuning = ActiveTuning,
                slots = LaneMatchPresets.CloneRoster(lobbyRoster),
                matchSeed = MatchSeed,
                botPersonalityVariation = BotPersonalityVariation,
            });
        }

        public void SetBotHero(LaneHeroId hero)
        {
            botOrRemotePick = hero;
        }

        public void SetTeamSize(int teamSize)
        {
            int n = Mathf.Clamp(teamSize, 1, 6);
            switch (n)
            {
                case 1: ApplyRosterPreset(RosterPresetKind.OneVsOne); break;
                case 2: ApplyRosterPreset(RosterPresetKind.TwoVsTwo); break;
                case 3: ApplyRosterPreset(RosterPresetKind.ThreeVsThree); break;
                case 4: ApplyRosterPreset(RosterPresetKind.FourVsFour); break;
                case 5: ApplyRosterPreset(RosterPresetKind.FiveVsFive); break;
                default: ApplyRosterPreset(RosterPresetKind.SixVsSixAsymmetricMirrored); break;
            }
        }

        public void SetMatchMode(MatchModeId modeId)
        {
            selectedMatchMode = modeId;
            if (modeId == MatchModeId.SylvanMeridian_6v6 && lobbyRoster.Count < 2)
            {
                ApplyRosterPreset(RosterPresetKind.SixVsSixAsymmetricMirrored);
            }
        }

        public void ApplyRosterPreset(RosterPresetKind preset)
        {
            rosterPreset = preset;
            lobbyRoster.Clear();
            if (preset == RosterPresetKind.OneVsOne)
            {
                lobbyRoster.AddRange(LaneMatchPresets.BuildEqualTeamRoster(1, selectedMatchMode, BotDifficulty.Advanced, BotBrainKind.V060, allBots: false, hostHero: localPick, rivalHero: botOrRemotePick));
            }
            else if (preset == RosterPresetKind.TwoVsTwo)
            {
                lobbyRoster.AddRange(LaneMatchPresets.BuildEqualTeamRoster(2, selectedMatchMode, BotDifficulty.Advanced, BotBrainKind.V060, allBots: false, hostHero: localPick, rivalHero: botOrRemotePick));
            }
            else if (preset == RosterPresetKind.ThreeVsThree)
            {
                lobbyRoster.AddRange(LaneMatchPresets.BuildEqualTeamRoster(3, selectedMatchMode, BotDifficulty.Advanced, BotBrainKind.V060, allBots: false, hostHero: localPick, rivalHero: botOrRemotePick));
            }
            else if (preset == RosterPresetKind.FourVsFour)
            {
                lobbyRoster.AddRange(LaneMatchPresets.BuildEqualTeamRoster(4, selectedMatchMode, BotDifficulty.Advanced, BotBrainKind.V060, allBots: false, hostHero: localPick, rivalHero: botOrRemotePick));
            }
            else if (preset == RosterPresetKind.FiveVsFive)
            {
                lobbyRoster.AddRange(LaneMatchPresets.BuildEqualTeamRoster(5, selectedMatchMode, BotDifficulty.Advanced, BotBrainKind.V060, allBots: false, hostHero: localPick, rivalHero: botOrRemotePick));
            }
            else if (preset == RosterPresetKind.BotVsBotSpectate)
            {
                lobbyRoster.AddRange(LaneMatchPresets.BuildEqualTeamRoster(2, selectedMatchMode, BotDifficulty.Advanced, BotBrainKind.V060, allBots: true, hostHero: localPick, rivalHero: botOrRemotePick));
            }
            else if (preset == RosterPresetKind.SixVsSixMirrored)
            {
                selectedMatchMode = MatchModeId.SylvanMeridian_6v6;
                lobbyRoster.AddRange(LaneMatchPresets.BuildSixVsSixMirrored(BotDifficulty.Advanced, BotBrainKind.V060));
            }
            else if (preset == RosterPresetKind.SixVsSixAsymmetricMirrored || preset == RosterPresetKind.SixVsSixCustom)
            {
                selectedMatchMode = MatchModeId.SylvanMeridian_6v6;
                lobbyRoster.AddRange(LaneMatchPresets.BuildSixVsSixAsymmetricMirrored(BotDifficulty.Advanced, BotBrainKind.V060));
            }
            else if (preset == RosterPresetKind.SixVsSixSpectate)
            {
                selectedMatchMode = MatchModeId.SylvanMeridian_6v6;
                lobbyRoster.AddRange(LaneMatchPresets.BuildSixVsSixAsymmetricMirrored(BotDifficulty.Advanced, BotBrainKind.V060, allBots: true));
            }
        }

        public void CycleRosterSlotHero(int slotIdx)
        {
            if (slotIdx < 0 || slotIdx >= lobbyRoster.Count) return;
            lobbyRoster[slotIdx].heroId = (LaneHeroId)(((int)lobbyRoster[slotIdx].heroId + 1) % 6);
            if (slotIdx == 0 && lobbyRoster[0].control == RosterControlKind.Human) localPick = lobbyRoster[0].heroId;
            if (lobbyRoster.Count >= 12) rosterPreset = RosterPresetKind.SixVsSixCustom;
        }

        public void ToggleRosterSlotControl(int slotIdx)
        {
            if (slotIdx < 0 || slotIdx >= lobbyRoster.Count) return;
            lobbyRoster[slotIdx].control = lobbyRoster[slotIdx].control == RosterControlKind.Human ? RosterControlKind.Bot : RosterControlKind.Human;
            lobbyRoster[slotIdx].peerId = lobbyRoster[slotIdx].control == RosterControlKind.Human && slotIdx == 0 ? 0 : -1;
            rosterPreset = lobbyRoster.Count >= 12 ? RosterPresetKind.SixVsSixCustom : RosterPresetKind.Custom;
        }

        public void CycleRosterSlotRole(int slotIdx)
        {
            if (slotIdx < 0 || slotIdx >= lobbyRoster.Count) return;
            int next = ((int)lobbyRoster[slotIdx].assignedRole + 1) % 7;
            lobbyRoster[slotIdx].assignedRole = (BotRole)next;
            rosterPreset = lobbyRoster.Count >= 12 ? RosterPresetKind.SixVsSixCustom : RosterPresetKind.Custom;
        }

        public void CycleRosterSlotDifficulty(int slotIdx)
        {
            if (slotIdx < 0 || slotIdx >= lobbyRoster.Count) return;
            lobbyRoster[slotIdx].botDifficulty = (BotDifficulty)(((int)lobbyRoster[slotIdx].botDifficulty + 1) % 4);
        }

        public void CycleRosterSlotBrain(int slotIdx)
        {
            if (slotIdx < 0 || slotIdx >= lobbyRoster.Count) return;
            BotBrainKind cur = lobbyRoster[slotIdx].brainKind;
            lobbyRoster[slotIdx].brainKind = cur == BotBrainKind.V060
                ? BotBrainKind.V050
                : (cur == BotBrainKind.V050 ? BotBrainKind.LegacyV04 : BotBrainKind.V060);
        }

        public void SwapLobbySides()
        {
            LaneMatchPresets.SwapTeamSides(lobbyRoster);
            rosterPreset = lobbyRoster.Count >= 12 ? RosterPresetKind.SixVsSixCustom : RosterPresetKind.Custom;
        }

        public void SetMatchSeed(int seed) => MatchSeed = seed;

        public void RandomizeMatchSeed() => MatchSeed = unchecked((MatchSeed * 1103515245 + 12345) & 0x7FFFFFFF);

        public void ToggleBotPersonalityVariation() => BotPersonalityVariation = !BotPersonalityVariation;

        public void SetExploreReferenceSpeed(float refSpeed)
        {
            exploreReferenceSpeed = Mathf.Clamp(refSpeed, 1.5f, 5.0f);
            if (activeTuning != null)
            {
                LaneRulesetPresets.ApplyReferenceMoveSpeed(activeTuning, exploreReferenceSpeed);
            }
            if (mode == SessionMode.Practice || mode == SessionMode.Host || mode == SessionMode.Guest)
            {
                IssueLocalOrder(new LaneOrder
                {
                    team = localTeam,
                    kind = LaneOrderKind.SetSpeedPreset,
                    param = Mathf.RoundToInt(exploreReferenceSpeed * 100f),
                });
            }
        }

        public void SetJungleFirstSpawnSeconds(float sec)
        {
            JungleFirstSpawnOverride = Mathf.Clamp(sec, 15f, 90f);
            if (activeTuning != null && activeTuning.isStandardMode)
            {
                activeTuning.jungleFirstSpawnSeconds = JungleFirstSpawnOverride;
            }
        }

        public void OrderCutNearestTree()
        {
            if (latestSnap == null) return;
            HeroSnap self = FindHero(latestSnap, localTeam);
            if (self == null) return;
            IssueLocalOrder(new LaneOrder
            {
                team = localTeam,
                kind = LaneOrderKind.DestroyTree,
                point = new Vector2(self.x, self.y),
                actorHeroId = self.id,
            });
        }

        public void OrderRegrowAllTrees()
        {
            IssueLocalOrder(new LaneOrder
            {
                team = localTeam,
                kind = LaneOrderKind.RegrowTrees,
            });
        }

        public float SampleMapElevation(float x, float z) =>
            match != null && match.Map != null ? match.Map.SampleElevation(new Vector2(x, z)) : 0f;

        public void StartPractice()
        {
            CleanupLink();
            mode = SessionMode.Practice;
            latestSnap = null;
            simAccum = 0f;

            activeTuning = selectedMatchMode == MatchModeId.QuickTesting_WoodlandLane
                ? tuning
                : LaneRulesetPresets.Create(selectedMatchMode, exploreReferenceSpeed);
            if (selectedMatchMode == MatchModeId.QuickTesting_WoodlandLane)
            {
                activeTuning.matchMode = MatchModeId.QuickTesting_WoodlandLane;
            }
            else
            {
                activeTuning.jungleFirstSpawnSeconds = JungleFirstSpawnOverride;
            }

            if (lobbyRoster.Count == 0) ApplyRosterPreset(RosterPresetKind.OneVsOne);
            if (rosterPreset == RosterPresetKind.OneVsOne && lobbyRoster.Count == 2)
            {
                lobbyRoster[0].heroId = localPick;
                lobbyRoster[1].heroId = botOrRemotePick;
                match = new LaneMatch(localPick, botOrRemotePick, activeTuning);
            }
            else
            {
                match = new LaneMatch(lobbyRoster, activeTuning);
            }

            // Determine local player actor (0 = Spectator if all slots are bots!)
            match.allowDevCheats = true;
            match.MatchSeed = MatchSeed;
            DevTimeScale = 1f;
            SimPaused = false;
            pendingSingleStepTicks = 0;
            SpectatorVision = SpectatorVisionMode.Omniscient;
            SpectatorFollowLocked = false;
            SpectatorFollowHeroId = 0;
            localActorHeroId = 0;
            localTeam = LaneTeam.Blue;
            activeBots.Clear();
            bot = null;
            blueBotComms = new BotTeamCommBus(LaneTeam.Blue);
            redBotComms = new BotTeamCommBus(LaneTeam.Red);
            int blueTeamIdx = 0;
            int redTeamIdx = 0;
            for (int i = 0; i < lobbyRoster.Count; i++)
            {
                MatchRosterSlot sl = lobbyRoster[i];
                int teamIdx = sl.team == LaneTeam.Blue ? blueTeamIdx++ : redTeamIdx++;
                if (sl.control == RosterControlKind.Human && localActorHeroId == 0)
                {
                    localActorHeroId = sl.heroActorId;
                    localTeam = sl.team;
                }
                else if (sl.control == RosterControlKind.Bot)
                {
                    var b = CreateBotForSlot(sl, teamIdx);
                    activeBots.Add(b);
                    if (bot == null) bot = b;
                }
            }
            SpectatorSelectedHeroId = localActorHeroId > 0
                ? localActorHeroId
                : (lobbyRoster.Count > 0 ? lobbyRoster[0].heroActorId : 1);
            DevRevealAllFoW = false;
            if (hud != null) hud.ScoreboardOpen = false;

            rtsSelection.Reset();
            draggingSelectionBox = false;
            hud.SettingsOpen = false;
            hud.ItemCompendiumOpen = false;
            hud.DebugBarOpen = selectedMatchMode == MatchModeId.SylvanMeridian_6v6;
            world.CameraLocked = false;
            world.RebuildMap(match.Map);

            LaneSnapshot snap = match.Snapshot();
            ApplyLocalSnapshot(snap);
            if (localActorHeroId > 0) world.CenterCameraOnHero(FindLocalHero(snap));
            else if (snap.heroes.Count > 0) world.CenterCameraOnHero(snap.heroes[0]);
        }

        public void StartHostRelay()
        {
            CleanupLink();
            int remoteSlots = lobbyRoster.Count > 1
                ? Mathf.Clamp(lobbyRoster.Count - 1, 1, 11)
                : (selectedMatchMode == MatchModeId.SylvanMeridian_6v6 ? 11 : 1);
            link = RelayLaneLink.HostRelay(remoteSlots);
            HookLink(isHost: true);
        }

        public void JoinRelay(string code)
        {
            CleanupLink();
            link = RelayLaneLink.JoinRelay(code);
            HookLink(isHost: false);
        }

        public void StartHostTcp(string bindHost = "0.0.0.0", int port = 47777)
        {
            CleanupLink();
            link = TcpLaneLink.Host(bindHost, port);
            HookLink(isHost: true);
        }

        public void JoinTcp(string endpoint)
        {
            CleanupLink();
            link = TcpLaneLink.Connect(endpoint, 47777);
            HookLink(isHost: false);
        }

        public void ReturnToLobby()
        {
            CleanupLink();
            mode = SessionMode.Lobby;
            match = null;
            bot = null;
            activeBots.Clear();
            peerToActorHeroId.Clear();
            cliSessionElapsed = 0f;
            latestSnap = null;
            hud.ShopOpen = false;
            hud.HeroSheetOpen = false;
            hud.ItemCompendiumOpen = false;
            hud.SettingsOpen = false;
            rtsSelection.Reset();
            draggingSelectionBox = false;
            world.ResetVisuals();
        }

        public void Rematch()
        {
            if (mode == SessionMode.Practice)
            {
                StartPractice();
            }
            else if (mode == SessionMode.Host && link != null && link.IsConnected)
            {
                BeginHostMatchNow();
            }
        }

        public void SendLocalAbilityLevelUp(LaneAbilitySlot slot)
        {
            if (mode == SessionMode.Lobby) return;
            IssueLocalOrder(new LaneOrder
            {
                team = localTeam,
                kind = LaneOrderKind.LevelAbility,
                param = (int)slot,
            });
        }

        public void SendLocalBuyItem(int itemId)
        {
            if (mode == SessionMode.Lobby) return;
            IssueLocalOrder(new LaneOrder
            {
                team = localTeam,
                kind = LaneOrderKind.BuyItem,
                param = itemId,
            });
        }

        public void SendLocalBuyItemSmart(int itemId)
        {
            if (mode == SessionMode.Lobby) return;
            IssueLocalOrder(new LaneOrder
            {
                team = localTeam,
                kind = LaneOrderKind.BuyItemSmart,
                param = itemId,
            });
        }

        public void SendLocalSellItem(int slotIndex)
        {
            if (mode == SessionMode.Lobby) return;
            IssueLocalOrder(new LaneOrder
            {
                team = localTeam,
                kind = LaneOrderKind.SellItem,
                param = slotIndex,
            });
        }

        public void SendLocalUndoShop()
        {
            if (mode == SessionMode.Lobby) return;
            IssueLocalOrder(new LaneOrder
            {
                team = localTeam,
                kind = LaneOrderKind.UndoShop,
            });
        }

        public void SendLocalRecall()
        {
            if (mode == SessionMode.Lobby) return;
            IssueLocalOrder(new LaneOrder
            {
                team = localTeam,
                kind = LaneOrderKind.Recall,
            });
        }

        public void ToggleCameraLock()
        {
            world.CameraLocked = !world.CameraLocked;
        }

        public void CheckForUpdates()
        {
            if (updater != null && !updater.IsBusy)
            {
                StartCoroutine(updater.CheckForUpdatesCoroutine());
            }
        }

        public void DownloadAndApplyUpdate()
        {
            if (updater != null && !updater.IsBusy && updater.UpdateAvailable)
            {
                StartCoroutine(updater.DownloadAndApplyCoroutine());
            }
        }

        public void OpenReleasesInBrowser()
        {
            updater?.OpenReleasePageInBrowser();
        }

        private void HookLink(bool isHost)
        {
            hostStartSent = false;
            localTeam = isHost ? LaneTeam.Blue : LaneTeam.Red;
            localActorHeroId = isHost ? 1 : 2;
            peerToActorHeroId.Clear();

            link.RemotePickChanged += hero =>
            {
                botOrRemotePick = hero;
                if (lobbyRoster.Count > 1 && peerToActorHeroId.Count <= 1)
                {
                    int targetIdx = 1;
                    for (int i = 0; i < lobbyRoster.Count; i++)
                    {
                        if (lobbyRoster[i].peerId > 0) { targetIdx = i; break; }
                    }
                    lobbyRoster[targetIdx].heroId = hero;
                }
            };

            link.PeerConnected += peerId =>
            {
                if (!isHost) return;
                // Map incoming peer to first unassigned non-host slot (preferring opposite team human slot first)
                int assignedActor = 0;
                for (int pass = 0; pass < 2 && assignedActor == 0; pass++)
                {
                    for (int i = 0; i < lobbyRoster.Count; i++)
                    {
                        if (i == 0 && lobbyRoster[0].control == RosterControlKind.Human) continue;
                        if (lobbyRoster[i].peerId == 0) continue;
                        if (pass == 0 && lobbyRoster[i].team == LaneTeam.Blue) continue;
                        int aid = lobbyRoster[i].heroActorId;
                        bool taken = false;
                        foreach (var kv in peerToActorHeroId) if (kv.Value == aid) { taken = true; break; }
                        if (!taken)
                        {
                            lobbyRoster[i].peerId = peerId;
                            lobbyRoster[i].control = RosterControlKind.Human;
                            assignedActor = aid;
                            break;
                        }
                    }
                }
                if (assignedActor == 0)
                {
                    int nextId = lobbyRoster.Count + 1;
                    LaneTeam t = (lobbyRoster.Count % 2 == 1) ? LaneTeam.Red : LaneTeam.Blue;
                    lobbyRoster.Add(new MatchRosterSlot { slotIndex = lobbyRoster.Count, heroActorId = nextId, peerId = peerId, team = t, heroId = LaneHeroId.Miravel, control = RosterControlKind.Human, displayName = $"Peer {peerId}" });
                    assignedActor = nextId;
                }
                peerToActorHeroId[peerId] = assignedActor;
                BroadcastLobbyRoster();
            };

            link.PeerDisconnected += (peerId, _) =>
            {
                if (peerToActorHeroId.TryGetValue(peerId, out int aid))
                {
                    peerToActorHeroId.Remove(peerId);
                    for (int i = 0; i < lobbyRoster.Count; i++)
                    {
                        if (lobbyRoster[i].heroActorId == aid)
                        {
                            lobbyRoster[i].peerId = -1;
                            lobbyRoster[i].control = RosterControlKind.Bot;
                        }
                    }
                    BroadcastLobbyRoster();
                }
            };

            link.PeerPickReceived += (peerId, _, hero) =>
            {
                if (!isHost) return;
                if (peerToActorHeroId.TryGetValue(peerId, out int aid))
                {
                    for (int i = 0; i < lobbyRoster.Count; i++)
                    {
                        if (lobbyRoster[i].heroActorId == aid) lobbyRoster[i].heroId = hero;
                    }
                    BroadcastLobbyRoster();
                }
            };

            link.RosterSyncReceived += cfg =>
            {
                if (isHost || cfg == null || cfg.slots == null || cfg.slots.Count == 0) return;
                selectedMatchMode = cfg.mode;
                MatchSeed = cfg.matchSeed;
                BotPersonalityVariation = cfg.botPersonalityVariation;
                lobbyRoster.Clear();
                lobbyRoster.AddRange(LaneMatchPresets.CloneRoster(cfg.slots));
            };

            link.StartReceived += (hostHero, guestHero, syncedTuning) =>
            {
                if (isHost) return;
                EnterGuestMatch(syncedTuning, hostHero, guestHero, null);
            };

            link.MultiStartReceived += cfg =>
            {
                if (isHost || cfg == null) return;
                localActorHeroId = cfg.assignedActorHeroId > 0 ? cfg.assignedActorHeroId : 2;
                MatchSeed = cfg.matchSeed;
                BotPersonalityVariation = cfg.botPersonalityVariation;
                EnterGuestMatch(cfg.tuning, localPick, botOrRemotePick, cfg.slots);
            };

            // Host uses PeerOrderReceived exclusively so 1-peer links never double-execute orders
            link.PeerOrderReceived += (peerId, order) =>
            {
                if (mode != SessionMode.Host || match == null) return;
                // Authoritative sender-identity clamping: peer can control ONLY its assigned actor
                if (peerToActorHeroId.TryGetValue(peerId, out int actorId))
                {
                    order.actorHeroId = actorId;
                    for (int i = 0; i < lobbyRoster.Count; i++)
                    {
                        if (lobbyRoster[i].heroActorId == actorId) { order.team = lobbyRoster[i].team; break; }
                    }
                    match.EnqueueOrApplyOrder(order);
                }
            };

            link.SnapshotReceived += snap =>
            {
                if (mode == SessionMode.Guest)
                {
                    bool first = latestSnap == null;
                    ApplyLocalSnapshot(snap);
                    if (first) world.CenterCameraOnHero(FindLocalHero(snap));
                }
            };

            link.Disconnected += reason =>
            {
                cliStatus = reason;
                if (mode == SessionMode.Host || mode == SessionMode.Guest)
                {
                    ReturnToLobby();
                }
            };
        }

        private void EnterGuestMatch(LaneTuning syncedTuning, LaneHeroId hostHero, LaneHeroId guestHero, List<MatchRosterSlot> slots)
        {
            activeTuning = syncedTuning ?? tuning;
            selectedMatchMode = activeTuning.matchMode;
            mode = SessionMode.Guest;
            localTeam = LaneTeam.Red;
            if (slots != null)
            {
                for (int i = 0; i < slots.Count; i++)
                {
                    if (slots[i].heroActorId == localActorHeroId)
                    {
                        localTeam = slots[i].team;
                        break;
                    }
                }
            }
            latestSnap = null;
            rtsSelection.Reset();
            draggingSelectionBox = false;
            hud.SettingsOpen = false;
            hud.ItemCompendiumOpen = false;
            world.CameraLocked = false;
            var map = new LaneMap(activeTuning);
            world.RebuildMap(map);
            cliStatus = $"Guest match started ({LaneNames.ShortName(guestHero)} vs {LaneNames.ShortName(hostHero)})";
            Debug.Log($"Lane match received (Guest, actor={localActorHeroId}).");
        }

        private void BeginHostMatchNow()
        {
            mode = SessionMode.Host;
            simAccum = 0f;
            latestSnap = null;
            activeTuning = selectedMatchMode == MatchModeId.QuickTesting_WoodlandLane
                ? tuning
                : LaneRulesetPresets.Create(selectedMatchMode, exploreReferenceSpeed);
            if (selectedMatchMode == MatchModeId.QuickTesting_WoodlandLane) activeTuning.matchMode = MatchModeId.QuickTesting_WoodlandLane;
            else activeTuning.jungleFirstSpawnSeconds = JungleFirstSpawnOverride;

            if (lobbyRoster.Count == 0) ApplyRosterPreset(RosterPresetKind.OneVsOne);
            if (lobbyRoster.Count == 2 && lobbyRoster[1].peerId > 0)
            {
                lobbyRoster[0].heroId = localPick;
                lobbyRoster[1].heroId = botOrRemotePick;
                match = new LaneMatch(localPick, botOrRemotePick, activeTuning);
            }
            else
            {
                match = new LaneMatch(lobbyRoster, activeTuning);
            }

            localActorHeroId = lobbyRoster[0].control == RosterControlKind.Human ? lobbyRoster[0].heroActorId : 0;
            localTeam = lobbyRoster[0].team;
            bool hasRemotePeers = link != null && link.ConnectedPeerCount > 0;
            match.allowDevCheats = !hasRemotePeers;
            match.MatchSeed = MatchSeed;
            DevTimeScale = 1f;
            SimPaused = false;
            pendingSingleStepTicks = 0;
            SpectatorVision = SpectatorVisionMode.Omniscient;
            SpectatorFollowLocked = false;
            SpectatorFollowHeroId = 0;
            SpectatorSelectedHeroId = localActorHeroId > 0 ? localActorHeroId : lobbyRoster[0].heroActorId;
            if (hasRemotePeers) DevRevealAllFoW = false;
            activeBots.Clear();
            bot = null;
            blueBotComms = new BotTeamCommBus(LaneTeam.Blue);
            redBotComms = new BotTeamCommBus(LaneTeam.Red);
            int blueTeamIdx = 0;
            int redTeamIdx = 0;
            for (int i = 0; i < lobbyRoster.Count; i++)
            {
                MatchRosterSlot s = lobbyRoster[i];
                int teamIdx = s.team == LaneTeam.Blue ? blueTeamIdx++ : redTeamIdx++;
                if (s.control == RosterControlKind.Bot && s.peerId < 0)
                {
                    activeBots.Add(CreateBotForSlot(s, teamIdx));
                }
            }

            rtsSelection.Reset();
            draggingSelectionBox = false;
            hud.SettingsOpen = false;
            hud.ItemCompendiumOpen = false;
            world.CameraLocked = false;
            world.RebuildMap(match.Map);

            if (peerToActorHeroId.Count > 0)
            {
                foreach (var kv in peerToActorHeroId)
                {
                    link.SendStartMulti(new MatchStartConfig
                    {
                        mode = selectedMatchMode,
                        tuning = activeTuning,
                        slots = LaneMatchPresets.CloneRoster(lobbyRoster),
                        assignedActorHeroId = kv.Value,
                        matchSeed = MatchSeed,
                        botPersonalityVariation = BotPersonalityVariation,
                    }, kv.Key);
                }
            }
            else if (link.ConnectedPeerCount > 0)
            {
                link.SendStart(localPick, botOrRemotePick, activeTuning);
            }

            LaneSnapshot snap = match.Snapshot();
            ApplyLocalSnapshot(snap);
            link.SendSnapshot(snap);
            world.CenterCameraOnHero(FindLocalHero(snap));

            Debug.Log($"Lane match started (Host, peers={link.ConnectedPeerCount}, mode={selectedMatchMode}).");
        }

        private void CleanupLink()
        {
            if (link != null)
            {
                link.Dispose();
                link = null;
            }
            hostStartSent = false;
        }

        private void Update()
        {
            if (benchMeasureActive) benchSw.Restart();
            if (link != null)
            {
                link.Tick();

                if (link != null && mode == SessionMode.Lobby && link.IsConnected && !link.IsHost)
                {
                    // Guest announces current pick upon connect
                    if (!hostStartSent)
                    {
                        hostStartSent = true;
                        link.SendPick(localPick);
                    }
                }
                else if (link != null && mode == SessionMode.Lobby && link.IsConnected && link.IsHost && !hostStartSent)
                {
                    // Auto-start when headless CLI -laneHost has all expected peers connected
                    if (headlessMode && link.ConnectedPeerCount >= cliWaitPeers)
                    {
                        hostStartSent = true;
                        BeginHostMatchNow();
                    }
                }
            }

            if (cliAutoExitSeconds > 0f && mode != SessionMode.Lobby)
            {
                cliSessionElapsed += Time.deltaTime;
                if (cliSessionElapsed >= cliAutoExitSeconds)
                {
                    Application.Quit(0);
                    return;
                }
            }

            if (mode == SessionMode.Practice || mode == SessionMode.Host)
            {
                bool canControlSim = IsDeveloperControlsAllowed || IsSpectator;
                float step = 1f / Mathf.Max(15f, ActiveTuning.tickHz);
                if (canControlSim && SimPaused)
                {
                    int steps = Mathf.Min(12, pendingSingleStepTicks);
                    pendingSingleStepTicks -= steps;
                    for (int s = 0; s < steps; s++)
                    {
                        LaneBot.TickBots(match, activeBots, step);
                        match.Tick(step);
                        LaneSnapshot snap = match.Snapshot();
                        ApplyLocalSnapshot(snap);
                        if (mode == SessionMode.Host && link != null && link.IsConnected)
                        {
                            link.SendSnapshot(snap);
                        }
                    }
                }
                else
                {
                    float dt = Mathf.Min(0.1f, Time.deltaTime);
                    float timeScale = canControlSim ? Mathf.Clamp(DevTimeScale, 0.5f, 8f) : 1f;
                    simAccum += dt * timeScale;
                    int maxGuard = Mathf.Clamp(Mathf.CeilToInt(timeScale * 4f) + 4, 8, 36);
                    int guard = 0;
                    while (simAccum >= step && guard < maxGuard)
                    {
                        simAccum -= step;
                        guard++;
                        LaneBot.TickBots(match, activeBots, step);
                        match.Tick(step);
                        LaneSnapshot snap = match.Snapshot();
                        ApplyLocalSnapshot(snap);
                        if (mode == SessionMode.Host && link != null && link.IsConnected)
                        {
                            link.SendSnapshot(snap);
                        }
                    }
                }
            }

            if (!headlessMode && !hud.IsCapturingKeybind)
            {
                if (Input.GetKeyDown(KeyCode.Escape))
                {
                    if (hud.IsTextInputFocused) hud.RequestBlurTextInput();
                    else if (hud.SettingsOpen) hud.SettingsOpen = false;
                    else if (hud.HeroSheetOpen) hud.HeroSheetOpen = false;
                    else if (hud.ItemCompendiumOpen) hud.ItemCompendiumOpen = false;
                    else if (hud.ShopOpen) hud.ShopOpen = false;
                    else if (hud.ShowHelp) hud.ShowHelp = false;
                    else if (mode != SessionMode.Lobby) hud.SettingsOpen = true;
                }
                else if (mode == SessionMode.Lobby && !hud.IsTextInputFocused &&
                         WasCommandPressed(ControlCommand.ToggleSettings, checkAvailable: false))
                {
                    hud.SettingsOpen = !hud.SettingsOpen;
                }
            }

            if (mode != SessionMode.Lobby && !headlessMode)
            {
                if (!hud.IsCapturingKeybind)
                {
                    HandleMatchInput();
                }
                world.SuppressEdgeScroll = hud.ShopOpen || hud.HeroSheetOpen || hud.ItemCompendiumOpen || hud.SettingsOpen || hud.IsDraggingMinimap;
                world.TickFrame(mainCam, Time.deltaTime);
                hud.TickPopups(Time.deltaTime);
            }

            if (abilityPreview != null)
            {
                bool runPreview = !headlessMode && hud != null && !hud.SettingsOpen &&
                                  (settingsStore == null || settingsStore.Data.enableAbilityDemos) &&
                                  (hud.HeroSheetOpen || (hud.ItemCompendiumOpen && hud.SelectedCompendiumItemHasPassive));
                abilityPreview.Tick(Time.deltaTime, runPreview);
            }
            if (benchMeasureActive)
            {
                benchSw.Stop();
                benchUpdateMsAccum += (float)benchSw.Elapsed.TotalMilliseconds;
            }
        }

        private void HandleMatchInput()
        {
            if (WasCommandPressed(ControlCommand.ToggleSettings, checkAvailable: false))
            {
                hud.SettingsOpen = !hud.SettingsOpen;
            }
            if (hud.SettingsOpen)
            {
                draggingSelectionBox = false;
                return;
            }

            if (Input.GetKeyDown(KeyCode.F9))
            {
                hud.DebugBarOpen = !hud.DebugBarOpen;
                RefreshWorldDiagnosticsVisual();
            }
            if (!hud.IsTextInputFocused && Input.GetKeyDown(KeyCode.Tab))
            {
                hud.ScoreboardOpen = !hud.ScoreboardOpen;
            }
            if (IsSpectator && !hud.IsTextInputFocused && Input.GetKeyDown(KeyCode.Space))
            {
                SimPaused = !SimPaused;
            }
            if (IsSpectator && SpectatorFollowLocked &&
                (Input.GetKey(KeyCode.UpArrow) || Input.GetKey(KeyCode.DownArrow) ||
                 Input.GetKey(KeyCode.LeftArrow) || Input.GetKey(KeyCode.RightArrow) ||
                 Input.GetMouseButtonDown(2)))
            {
                SpectatorFollowLocked = false;
                world.CameraLocked = false;
            }
            if (WasCommandPressed(ControlCommand.ToggleHelp, checkAvailable: false)) hud.ShowHelp = !hud.ShowHelp;
            if (WasCommandPressed(ControlCommand.ToggleShop, checkAvailable: false))
            {
                hud.ShopOpen = !hud.ShopOpen;
                if (hud.ShopOpen)
                {
                    hud.ItemCompendiumOpen = false;
                    hud.HeroSheetOpen = false;
                }
            }
            if (WasCommandPressed(ControlCommand.ToggleHeroSheet, checkAvailable: false))
            {
                if (hud.HeroSheetOpen)
                {
                    hud.HeroSheetOpen = false;
                }
                else
                {
                    HeroSnap s = latestSnap != null ? FindHero(latestSnap, localTeam) : null;
                    hud.OpenHeroSheet(s != null ? s.heroId : localPick);
                }
            }
            if (IsSpectator)
            {
                if (WasCommandPressed(ControlCommand.ToggleCameraLock, checkAvailable: false)) ToggleSpectatorFollow();
                draggingSelectionBox = false;
                hoveredEntityId = 0;
                return;
            }
            if (WasCommandPressed(ControlCommand.ToggleCameraLock, checkAvailable: false)) ToggleCameraLock();
            if (IsCommandHeld(ControlCommand.CenterCamera, checkAvailable: false) && latestSnap != null)
            {
                world.CenterCameraOnHero(FindLocalHero(latestSnap));
            }
            if (WasCommandPressed(ControlCommand.TimingCheck, checkAvailable: false))
            {
                IssueLocalOrder(new LaneOrder
                {
                    team = localTeam,
                    kind = LaneOrderKind.TimingCheck,
                });
            }
            if (hud.IsDraggingMinimap)
            {
                draggingSelectionBox = false;
                return;
            }

            bool hasPoint = RaycastCursorGround(out Vector2 cursorGround);
            hoveredEntityId = (latestSnap != null && hasPoint) ? FindHoveredHostileEntity(latestSnap, localTeam, cursorGround) : 0;

            bool ctrlHeld = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            bool shiftHeld = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);

            HandleRtsInput(hasPoint, cursorGround, ctrlHeld, shiftHeld);

            HeroControlProfile profile = ActiveControlProfile;
            int[] targetUnitIds = rtsSelection.GetCommandTargetUnitIds(IsRtsActiveForCurrentHero, latestSnap, localTeam);

            if (ctrlHeld)
            {
                if (WasCommandPressed(ControlCommand.CastQ, checkAvailable: false)) SendLocalAbilityLevelUp(LaneAbilitySlot.Q);
                else if (WasCommandPressed(ControlCommand.CastW, checkAvailable: false)) SendLocalAbilityLevelUp(LaneAbilitySlot.W);
                else if (WasCommandPressed(ControlCommand.CastE, checkAvailable: false)) SendLocalAbilityLevelUp(LaneAbilitySlot.E);
                else if (WasCommandPressed(ControlCommand.CastR, checkAvailable: false)) SendLocalAbilityLevelUp(LaneAbilitySlot.R);
            }
            else if (hasPoint)
            {
                if (WasCommandPressed(ControlCommand.CastQ)) IssueCast(LaneOrderKind.CastQ, cursorGround);
                else if (WasCommandPressed(ControlCommand.CastW)) IssueCast(LaneOrderKind.CastW, cursorGround);
                else if (WasCommandPressed(ControlCommand.CastE)) IssueCast(LaneOrderKind.CastE, cursorGround);
                else if (WasCommandPressed(ControlCommand.CastR)) IssueCast(LaneOrderKind.CastR, cursorGround);
                else if (WasCommandPressed(ControlCommand.PlaceObserverWard))
                {
                    IssueLocalOrder(new LaneOrder
                    {
                        team = localTeam,
                        kind = LaneOrderKind.PlaceObserverWard,
                        point = cursorGround,
                    });
                }
                else if (WasCommandPressed(ControlCommand.PlaceSentryWard))
                {
                    IssueLocalOrder(new LaneOrder
                    {
                        team = localTeam,
                        kind = LaneOrderKind.PlaceSentryWard,
                        point = cursorGround,
                    });
                }
                else if (WasCommandPressed(ControlCommand.AttackMove))
                {
                    IssueLocalOrder(new LaneOrder
                    {
                        team = localTeam,
                        kind = LaneOrderKind.AttackMove,
                        point = cursorGround,
                        unitIds = targetUnitIds,
                    });
                }
            }

            if (WasCommandPressed(ControlCommand.Stop))
            {
                IssueLocalOrder(new LaneOrder
                {
                    team = localTeam,
                    kind = LaneOrderKind.Stop,
                    unitIds = targetUnitIds,
                });
            }
            if (WasCommandPressed(ControlCommand.Recall))
            {
                SendLocalRecall();
            }

            if (hasPoint)
            {
                KeyCode moveKey = settingsStore.GetKey(ControlCommand.Move);
                KeyCode atkKey = settingsStore.GetKey(ControlCommand.AttackOrder);
                bool sharedKey = moveKey == atkKey;

                if (sharedKey)
                {
                    if (WasRawKeyTriggered(moveKey))
                    {
                        if (hoveredEntityId > 0 && latestSnap != null && profile.SupportsBasicAttack &&
                            TryClassifyTarget(latestSnap, localTeam, hoveredEntityId, out LaneOrderKind atkKind))
                        {
                            IssueLocalOrder(new LaneOrder
                            {
                                team = localTeam,
                                kind = atkKind,
                                targetId = hoveredEntityId,
                                point = cursorGround,
                                unitIds = targetUnitIds,
                            });
                        }
                        else if (profile.IsCommandAvailable(ControlCommand.Move, settingsStore.Data))
                        {
                            IssueLocalOrder(new LaneOrder
                            {
                                team = localTeam,
                                kind = LaneOrderKind.Move,
                                point = cursorGround,
                                unitIds = targetUnitIds,
                            });
                        }
                    }
                }
                else
                {
                    if (WasRawKeyTriggered(atkKey) && profile.SupportsBasicAttack &&
                        hoveredEntityId > 0 && latestSnap != null &&
                        TryClassifyTarget(latestSnap, localTeam, hoveredEntityId, out LaneOrderKind atkKind))
                    {
                        IssueLocalOrder(new LaneOrder
                        {
                            team = localTeam,
                            kind = atkKind,
                            targetId = hoveredEntityId,
                            point = cursorGround,
                            unitIds = targetUnitIds,
                        });
                    }
                    else if (WasRawKeyTriggered(moveKey) && profile.IsCommandAvailable(ControlCommand.Move, settingsStore.Data))
                    {
                        IssueLocalOrder(new LaneOrder
                        {
                            team = localTeam,
                            kind = LaneOrderKind.Move,
                            point = cursorGround,
                            unitIds = targetUnitIds,
                        });
                    }
                }
            }
        }

        private void HandleRtsInput(bool hasPoint, Vector2 cursorGround, bool ctrlHeld, bool shiftHeld)
        {
            if (!IsRtsActiveForCurrentHero || hud.ShopOpen || hud.HeroSheetOpen || hud.ItemCompendiumOpen || hud.SettingsOpen || hud.IsTextInputFocused)
            {
                draggingSelectionBox = false;
                return;
            }

            bool selectionChanged = false;
            if (WasCommandPressed(ControlCommand.RtsSelectHero))
            {
                selectionChanged |= rtsSelection.SelectHero(latestSnap, localTeam);
            }
            if (WasCommandPressed(ControlCommand.RtsSelectAllUnits))
            {
                selectionChanged |= rtsSelection.SelectAllControllable(latestSnap, localTeam) > 0;
            }
            if (WasCommandPressed(ControlCommand.RtsCycleUnit))
            {
                selectionChanged |= rtsSelection.CycleSelectedUnit(latestSnap, localTeam);
            }

            for (int g = 1; g <= LaneRtsSelection.MaxControlGroups; g++)
            {
                ControlCommand grpCmd = ControlCommand.RtsGroup1 + (g - 1);
                if (!WasCommandPressed(grpCmd)) continue;
                if (ctrlHeld)
                {
                    rtsSelection.AssignControlGroup(g, latestSnap, localTeam);
                }
                else if (rtsSelection.RecallControlGroup(g, latestSnap, localTeam, Time.unscaledTime, out bool centerCam, out Vector2 focusPos))
                {
                    selectionChanged = true;
                    if (centerCam && settingsStore != null && settingsStore.Data.rtsDoubleTapGroupCentersCamera)
                    {
                        world.CenterCameraAt(focusPos);
                    }
                }
            }

            bool allowMouse0Rts = settingsStore.GetKey(ControlCommand.Move) != KeyCode.Mouse0 &&
                                  settingsStore.GetKey(ControlCommand.AttackMove) != KeyCode.Mouse0 &&
                                  settingsStore.GetKey(ControlCommand.Stop) != KeyCode.Mouse0 &&
                                  settingsStore.GetKey(ControlCommand.CastQ) != KeyCode.Mouse0 &&
                                  settingsStore.GetKey(ControlCommand.CastW) != KeyCode.Mouse0 &&
                                  settingsStore.GetKey(ControlCommand.CastE) != KeyCode.Mouse0 &&
                                  settingsStore.GetKey(ControlCommand.CastR) != KeyCode.Mouse0;

            if (allowMouse0Rts && Input.GetMouseButtonDown(0) && !hud.PointerOverUi)
            {
                draggingSelectionBox = true;
                dragStartScreenPos = Input.mousePosition;
                dragCurrentScreenPos = Input.mousePosition;
            }

            if (draggingSelectionBox)
            {
                dragCurrentScreenPos = Input.mousePosition;
                if (Input.GetMouseButtonUp(0))
                {
                    float dragLen = (dragCurrentScreenPos - dragStartScreenPos).magnitude;
                    if (dragLen >= 6f && mainCam != null && latestSnap != null)
                    {
                        float xMin = Mathf.Min(dragStartScreenPos.x, dragCurrentScreenPos.x);
                        float xMax = Mathf.Max(dragStartScreenPos.x, dragCurrentScreenPos.x);
                        float yMin = Mathf.Min(dragStartScreenPos.y, dragCurrentScreenPos.y);
                        float yMax = Mathf.Max(dragStartScreenPos.y, dragCurrentScreenPos.y);
                        selectionChanged |= rtsSelection.SelectByPredicate(u =>
                        {
                            Vector3 sp = mainCam.WorldToScreenPoint(new Vector3(u.Pos.x, 0.5f, u.Pos.y));
                            return sp.z > 0f && sp.x >= xMin && sp.x <= xMax && sp.y >= yMin && sp.y <= yMax;
                        }, shiftHeld, latestSnap, localTeam) > 0;
                    }
                    else if (hasPoint && latestSnap != null)
                    {
                        if (TryFindNearestAuthorizedUnit(latestSnap, localTeam, cursorGround, 1.15f, out int hitUnitId))
                        {
                            selectionChanged |= rtsSelection.SelectSingleUnit(hitUnitId, shiftHeld, latestSnap, localTeam);
                        }
                    }
                    draggingSelectionBox = false;
                }
            }

            if (selectionChanged && latestSnap != null)
            {
                world.UpdateSelectionRings(latestSnap, rtsSelection.SelectedUnitIds);
            }
        }

        private bool TryFindNearestAuthorizedUnit(LaneSnapshot snap, LaneTeam team, Vector2 cursor, float maxRadius, out int unitId)
        {
            unitId = 0;
            rtsSelection.GetAuthorizedUnits(snap, team, scratchAuthorized);
            float best = maxRadius;
            for (int i = 0; i < scratchAuthorized.Count; i++)
            {
                float d = Vector2.Distance(cursor, scratchAuthorized[i].Pos);
                if (d < best)
                {
                    best = d;
                    unitId = scratchAuthorized[i].Id;
                }
            }
            return unitId > 0;
        }

        private bool WasCommandPressed(ControlCommand cmd, bool checkAvailable = true)
        {
            if (settingsStore == null) return false;
            if (checkAvailable && !ActiveControlProfile.IsCommandAvailable(cmd, settingsStore.Data)) return false;
            return WasRawKeyTriggered(settingsStore.GetKey(cmd));
        }

        private bool IsCommandHeld(ControlCommand cmd, bool checkAvailable = true)
        {
            if (settingsStore == null) return false;
            if (hud != null && hud.IsTextInputFocused) return false;
            if (checkAvailable && !ActiveControlProfile.IsCommandAvailable(cmd, settingsStore.Data)) return false;
            KeyCode key = settingsStore.GetKey(cmd);
            if (key == KeyCode.None) return false;
            if (key >= KeyCode.Mouse0 && key <= KeyCode.Mouse6 && hud.PointerOverUi) return false;
            return Input.GetKey(key);
        }

        private bool WasRawKeyTriggered(KeyCode key)
        {
            if (key == KeyCode.None) return false;
            if (hud != null && hud.IsTextInputFocused) return false;
            if (key >= KeyCode.Mouse0 && key <= KeyCode.Mouse6 && hud.PointerOverUi) return false;
            return Input.GetKeyDown(key);
        }

        private void IssueCast(LaneOrderKind kind, Vector2 point)
        {
            IssueLocalOrder(new LaneOrder
            {
                team = localTeam,
                kind = kind,
                point = point,
            });
        }

        private static string AssignBotLane(MatchModeId modeId, int teamBotIndex)
        {
            if (modeId == MatchModeId.Standard_TwoLane)
                return (teamBotIndex % 2 == 0) ? "Top" : "Bot";
            if (modeId == MatchModeId.SylvanMeridian_6v6)
            {
                int slot = teamBotIndex % 4;
                if (slot == 0) return "Top";
                if (slot == 1) return "Mid";
                if (slot == 2) return "Bot";
                return "Jungle";
            }
            return "Mid";
        }

        private LaneBot CreateBotForSlot(MatchRosterSlot sl, int teamIdx)
        {
            BotRole role = sl.assignedRole != BotRole.Auto
                ? sl.assignedRole
                : BotRoleUtil.DefaultRoleForIndex(selectedMatchMode, teamIdx);
            string lane = BotRoleUtil.PreferredLaneId(role, selectedMatchMode);
            BotTeamCommBus bus = sl.team == LaneTeam.Blue ? blueBotComms : redBotComms;
            int pSeed = unchecked(MatchSeed * 397 ^ (sl.heroActorId * 101 + 7));
            BotPersonality personality = BotPersonality.Create(pSeed, enableVariation: BotPersonalityVariation);
            return new LaneBot(sl.team, sl.heroActorId, role, sl.brainKind, sl.botDifficulty, personality, bus, lane);
        }

        public void GetEffectiveVision(out bool revealAll, out LaneTeam perspectiveTeam)
        {
            if (IsSpectator)
            {
                if (SpectatorVision == SpectatorVisionMode.BlueTeam)
                {
                    revealAll = false;
                    perspectiveTeam = LaneTeam.Blue;
                }
                else if (SpectatorVision == SpectatorVisionMode.RedTeam)
                {
                    revealAll = false;
                    perspectiveTeam = LaneTeam.Red;
                }
                else
                {
                    revealAll = true;
                    perspectiveTeam = LaneTeam.Blue;
                }
                return;
            }
            revealAll = IsDeveloperControlsAllowed && DevRevealAllFoW;
            perspectiveTeam = localTeam;
        }

        public void SetSpectatorVision(SpectatorVisionMode visionMode)
        {
            SpectatorVision = visionMode;
            if (latestSnap != null) ApplyLocalSnapshot(latestSnap);
        }

        public void RequestSingleStep()
        {
            SimPaused = true;
            pendingSingleStepTicks++;
        }

        public void SetDevTimeScale(float scale)
        {
            DevTimeScale = Mathf.Clamp(scale, 0.5f, 8f);
            SimPaused = false;
        }

        public void SelectSpectatorHero(int heroActorId, bool enableFollow)
        {
            SpectatorSelectedHeroId = heroActorId;
            if (hud != null) hud.InspectedBotHeroId = heroActorId;
            if (enableFollow)
            {
                SpectatorFollowHeroId = heroActorId;
                SpectatorFollowLocked = true;
            }
            FocusSpectatorHero(heroActorId);
            if (latestSnap != null) ApplyLocalSnapshot(latestSnap);
        }

        public void ToggleSpectatorFollow()
        {
            if (!SpectatorFollowLocked)
            {
                if (SpectatorSelectedHeroId <= 0 && latestSnap != null && latestSnap.heroes.Count > 0)
                {
                    SpectatorSelectedHeroId = latestSnap.heroes[0].id;
                }
                SpectatorFollowHeroId = SpectatorSelectedHeroId;
                SpectatorFollowLocked = SpectatorFollowHeroId > 0;
            }
            else
            {
                SpectatorFollowLocked = false;
            }
            if (world != null) world.CameraLocked = IsSpectator && SpectatorFollowLocked && SpectatorFollowHeroId > 0;
            if (latestSnap != null) ApplyLocalSnapshot(latestSnap);
        }

        public void FocusSpectatorHero(int heroActorId)
        {
            SpectatorSelectedHeroId = heroActorId;
            if (latestSnap == null || world == null) return;
            for (int i = 0; i < latestSnap.heroes.Count; i++)
            {
                if (latestSnap.heroes[i].id == heroActorId)
                {
                    world.CenterCameraOnHero(latestSnap.heroes[i]);
                    return;
                }
            }
        }

        public void IssueDevOrder(LaneOrderKind kind, int param = 0)
        {
            if (!IsDeveloperControlsAllowed || match == null) return;
            int targetActor = localActorHeroId;
            LaneTeam targetTeam = localTeam;
            if (targetActor <= 0 && latestSnap != null && latestSnap.heroes.Count > 0)
            {
                targetActor = latestSnap.heroes[0].id;
                targetTeam = latestSnap.heroes[0].team;
            }
            match.EnqueueOrApplyOrder(new LaneOrder
            {
                actorHeroId = targetActor,
                team = targetTeam,
                kind = kind,
                param = param,
            });
        }

        public void IssueLocalOrder(LaneOrder order)
        {
            if (IsSpectator) return;
            order.team = localTeam;
            if (order.actorHeroId <= 0 && localActorHeroId > 0) order.actorHeroId = localActorHeroId;
            if (mode == SessionMode.Practice || mode == SessionMode.Host)
            {
                match?.EnqueueOrApplyOrder(order);
            }
            else if (mode == SessionMode.Guest && link != null && link.IsConnected)
            {
                link.SendOrder(order);
            }
        }

        public void CenterCameraAtWorld(Vector2 pos)
        {
            if (IsSpectator) SpectatorFollowLocked = false;
            world?.CenterCameraAt(pos);
        }

        public bool TryGetCameraViewportWorldBounds(out Vector2 minWorld, out Vector2 maxWorld)
        {
            minWorld = Vector2.zero;
            maxWorld = Vector2.zero;
            if (mainCam == null || world == null) return false;
            float planeY = world.WorldOffset.y + world.CamFocus.y;
            var plane = new Plane(Vector3.up, new Vector3(0f, planeY, 0f));
            Vector2 off2 = new Vector2(world.WorldOffset.x, world.WorldOffset.z);
            float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
            int hits = 0;
            for (int cy = 0; cy <= 1; cy++)
            {
                for (int cx = 0; cx <= 1; cx++)
                {
                    Ray r = mainCam.ViewportPointToRay(new Vector3(cx, cy, 0f));
                    if (plane.Raycast(r, out float enter) && enter > 0f && enter < 500f)
                    {
                        Vector3 p = r.GetPoint(enter);
                        Vector2 lp = new Vector2(p.x - off2.x, p.z - off2.y);
                        if (lp.x < minX) minX = lp.x;
                        if (lp.x > maxX) maxX = lp.x;
                        if (lp.y < minZ) minZ = lp.y;
                        if (lp.y > maxZ) maxZ = lp.y;
                        hits++;
                    }
                }
            }
            if (hits < 4) return false;
            float halfL = ActiveMapHalfLength;
            float halfW = ActiveMapHalfWidth;
            minWorld = new Vector2(Mathf.Clamp(minX, -halfL, halfL), Mathf.Clamp(minZ, -halfW, halfW));
            maxWorld = new Vector2(Mathf.Clamp(maxX, -halfL, halfL), Mathf.Clamp(maxZ, -halfW, halfW));
            return maxWorld.x > minWorld.x && maxWorld.y > minWorld.y;
        }

        public void RefreshWorldDiagnosticsVisual()
        {
            if (world == null) return;
            if (hud == null || !hud.DebugBarOpen || !hud.AiDiagnosticsOpen || latestSnap == null || activeBots.Count == 0)
            {
                world.SetAiDiagnosticVisual(false, Vector2.zero, Vector2.zero, Color.yellow);
                return;
            }
            int targetBotId = hud.InspectedBotHeroId > 0 ? hud.InspectedBotHeroId : activeBots[0].ActorHeroId;
            LaneBot botRef = null;
            for (int i = 0; i < activeBots.Count; i++)
            {
                if (activeBots[i].ActorHeroId == targetBotId) { botRef = activeBots[i]; break; }
            }
            if (botRef == null) botRef = activeBots[0];
            HeroSnap hSnap = null;
            for (int i = 0; i < latestSnap.heroes.Count; i++)
            {
                if (latestSnap.heroes[i].id == botRef.ActorHeroId) { hSnap = latestSnap.heroes[i]; break; }
            }
            if (hSnap != null && hSnap.phase != LanePhase.Dead)
            {
                Color col = hSnap.team == LaneTeam.Blue ? new Color(0.26f, 0.86f, 1f, 0.9f) : new Color(1f, 0.48f, 0.30f, 0.9f);
                world.SetAiDiagnosticVisual(true, new Vector2(hSnap.x, hSnap.y), botRef.Diagnostics.goalTargetPos, col);
            }
            else
            {
                world.SetAiDiagnosticVisual(false, Vector2.zero, Vector2.zero, Color.yellow);
            }
        }

        private void ApplyLocalSnapshot(LaneSnapshot snap)
        {
            latestSnap = snap;
            bool rtsActive = !IsSpectator && IsRtsActiveForCurrentHero;
            bool autoSelect = settingsStore != null && settingsStore.Data.rtsAutoSelectSummons;
            rtsSelection.SyncWithSnapshot(snap, localTeam, rtsActive, autoSelect);
            GetEffectiveVision(out bool revealAll, out LaneTeam viewTeam);
            int camFollowId = IsSpectator ? (SpectatorFollowLocked ? SpectatorFollowHeroId : 0) : localActorHeroId;
            if (IsSpectator)
            {
                world.CameraLocked = SpectatorFollowLocked && SpectatorFollowHeroId > 0;
            }
            world.ApplySnapshot(snap, viewTeam, ActiveTuning, hoveredEntityId, rtsActive ? rtsSelection.SelectedUnitIds : null, revealAll, camFollowId);
            RefreshWorldDiagnosticsVisual();
            hud.PushSnapshot(snap, viewTeam, hoveredEntityId);
        }

        private bool RaycastCursorGround(out Vector2 groundPos)
        {
            groundPos = Vector2.zero;
            if (mainCam == null) return false;
            Ray ray = mainCam.ScreenPointToRay(Input.mousePosition);
            var plane = new Plane(Vector3.up, Vector3.zero);
            if (!plane.Raycast(ray, out float enter)) return false;
            Vector3 hit = ray.GetPoint(enter);
            if (match != null && match.Map != null && match.Map.UsesGridNav)
            {
                for (int pass = 0; pass < 2; pass++)
                {
                    float elev = match.Map.SampleElevation(new Vector2(hit.x, hit.z));
                    var elevPlane = new Plane(Vector3.up, new Vector3(0f, elev, 0f));
                    if (elevPlane.Raycast(ray, out float e2))
                    {
                        hit = ray.GetPoint(e2);
                    }
                }
            }
            groundPos = new Vector2(hit.x, hit.z);
            return true;
        }

        private static int FindHoveredHostileEntity(LaneSnapshot snap, LaneTeam selfTeam, Vector2 cursor)
        {
            float best = 1.05f;
            int found = 0;

            for (int i = 0; i < snap.heroes.Count; i++)
            {
                HeroSnap h = snap.heroes[i];
                bool vis = selfTeam == LaneTeam.Blue ? h.visibleToBlue : h.visibleToRed;
                if (h.team == selfTeam || h.phase == LanePhase.Dead || !vis) continue;
                float d = Vector2.Distance(cursor, new Vector2(h.x, h.y));
                if (d < best)
                {
                    best = d;
                    found = h.id;
                }
            }
            for (int i = 0; i < snap.illusions.Count; i++)
            {
                IllusionSnap ill = snap.illusions[i];
                if (ill.team == selfTeam) continue;
                float d = Vector2.Distance(cursor, new Vector2(ill.x, ill.y));
                if (d < best)
                {
                    best = d;
                    found = ill.id;
                }
            }
            for (int i = 0; i < snap.minions.Count; i++)
            {
                MinionSnap m = snap.minions[i];
                bool vis = selfTeam == LaneTeam.Blue ? m.visibleToBlue : m.visibleToRed;
                if (m.team == selfTeam || !vis) continue;
                float d = Vector2.Distance(cursor, new Vector2(m.x, m.y));
                if (d < best)
                {
                    best = d;
                    found = m.id;
                }
            }
            for (int i = 0; i < snap.monsters.Count; i++)
            {
                MonsterSnap mon = snap.monsters[i];
                bool vis = selfTeam == LaneTeam.Blue ? mon.visibleToBlue : mon.visibleToRed;
                if (mon.hp <= 0f || !vis) continue;
                float d = Vector2.Distance(cursor, new Vector2(mon.x, mon.y));
                if (d < best)
                {
                    best = d;
                    found = mon.id;
                }
            }
            for (int i = 0; i < snap.wards.Count; i++)
            {
                WardSnap w = snap.wards[i];
                bool vis = selfTeam == LaneTeam.Blue ? w.visibleToBlue : w.visibleToRed;
                if (w.team == selfTeam || w.hp <= 0 || !vis) continue;
                float d = Vector2.Distance(cursor, new Vector2(w.x, w.y));
                if (d < best)
                {
                    best = d;
                    found = w.id;
                }
            }
            for (int i = 0; i < snap.towers.Count; i++)
            {
                TowerSnap t = snap.towers[i];
                if (t.team == selfTeam || !t.alive) continue;
                float d = Vector2.Distance(cursor, new Vector2(t.x, t.y));
                if (d < 1.35f && (found == 0 || d < best))
                {
                    found = t.id;
                }
            }
            return found;
        }

        private static bool TryClassifyTarget(LaneSnapshot snap, LaneTeam selfTeam, int targetId, out LaneOrderKind kind)
        {
            for (int i = 0; i < snap.heroes.Count; i++)
            {
                if (snap.heroes[i].id == targetId && snap.heroes[i].team != selfTeam)
                {
                    kind = LaneOrderKind.AttackHero;
                    return true;
                }
            }
            for (int i = 0; i < snap.illusions.Count; i++)
            {
                if (snap.illusions[i].id == targetId && snap.illusions[i].team != selfTeam)
                {
                    kind = LaneOrderKind.AttackHero;
                    return true;
                }
            }
            for (int i = 0; i < snap.minions.Count; i++)
            {
                if (snap.minions[i].id == targetId && snap.minions[i].team != selfTeam)
                {
                    kind = LaneOrderKind.AttackMinion;
                    return true;
                }
            }
            for (int i = 0; i < snap.monsters.Count; i++)
            {
                if (snap.monsters[i].id == targetId)
                {
                    kind = LaneOrderKind.AttackMonster;
                    return true;
                }
            }
            for (int i = 0; i < snap.wards.Count; i++)
            {
                if (snap.wards[i].id == targetId && snap.wards[i].team != selfTeam)
                {
                    kind = LaneOrderKind.AttackWard;
                    return true;
                }
            }
            for (int i = 0; i < snap.towers.Count; i++)
            {
                if (snap.towers[i].id == targetId && snap.towers[i].team != selfTeam)
                {
                    kind = LaneOrderKind.AttackTower;
                    return true;
                }
            }
            kind = LaneOrderKind.Move;
            return false;
        }

        private HeroSnap FindLocalHero(LaneSnapshot snap)
        {
            if (snap == null) return null;
            if (localActorHeroId > 0)
            {
                for (int i = 0; i < snap.heroes.Count; i++)
                {
                    if (snap.heroes[i].id == localActorHeroId) return snap.heroes[i];
                }
            }
            return FindHero(snap, localTeam);
        }

        private static HeroSnap FindHero(LaneSnapshot snap, LaneTeam team)
        {
            if (snap == null) return null;
            for (int i = 0; i < snap.heroes.Count; i++)
            {
                if (snap.heroes[i].team == team) return snap.heroes[i];
            }
            return null;
        }

        public void BeginOnlineHostMatchFromLobby()
        {
            if (link != null && link.IsHost && link.IsConnected)
            {
                hostStartSent = true;
                BeginHostMatchNow();
            }
        }

        private void OnGUI()
        {
            if (headlessMode || hud == null) return;
            if (benchMeasureActive)
            {
                benchSw.Restart();
                hud.Draw(mainCam, world.CameraLocked);
                benchSw.Stop();
                benchOnGuiMsAccum += (float)benchSw.Elapsed.TotalMilliseconds;
                return;
            }
            hud.Draw(mainCam, world.CameraLocked);
        }

        private void OnDestroy()
        {
            abilityPreview?.Dispose();
            abilityPreview = null;
            LaneItemIcons.DisposeAll();
            LaneUiCommon.DisposeAll();
            CleanupLink();
        }

        private IEnumerator RunPerfBenchRoutine(string outPath)
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 300;
            CultureInfo inv = CultureInfo.InvariantCulture;
            bool origDemos = settingsStore == null || settingsStore.Data.enableAbilityDemos;

            ProfilerRecorder mainThreadRec = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread", 15);
            ProfilerRecorder gcAllocRec = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame", 15);
            ProfilerRecorder drawCallsRec = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Draw Calls Count", 15);
            ProfilerRecorder setPassRec = ProfilerRecorder.StartNew(ProfilerCategory.Render, "SetPass Calls Count", 15);

            var sb = new StringBuilder();
            sb.AppendLine($"=== WINDOWED PERF BENCH ({LaneUpdater.BuildVersion}, {Screen.width}x{Screen.height}, Gfx={SystemInfo.graphicsDeviceName}, Quality={QualitySettings.names[QualitySettings.GetQualityLevel()]}) ===");
            sb.AppendLine($"TimestampUTC={DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss", inv)} | ProfilerValid(MainThread={mainThreadRec.Valid}, DrawCalls={drawCallsRec.Valid}, GCAlloc={gcAllocRec.Valid})");
            sb.AppendLine();

            yield return null;
            yield return null;

            IEnumerator MeasurePhase(string label, int warmupFrames, int measureFrames, Action<int> perFrameAct)
            {
                for (int w = 0; w < warmupFrames; w++)
                {
                    perFrameAct?.Invoke(-1 - w);
                    yield return new WaitForEndOfFrame();
                }

                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                int gen0Start = GC.CollectionCount(0);
                long memStart = GC.GetTotalMemory(false);
                int meshesStart = Resources.FindObjectsOfTypeAll<Mesh>().Length;
                int matsStart = Resources.FindObjectsOfTypeAll<Material>().Length;

                var frameTimes = new double[measureFrames];
                double updateSum = 0;
                double onGuiSum = 0;
                double profMainSum = 0;
                double drawCallSum = 0;
                double setPassSum = 0;
                double gcFrameSum = 0;

                benchMeasureActive = true;
                var frameSw = new Stopwatch();
                for (int f = 0; f < measureFrames; f++)
                {
                    benchUpdateMsAccum = 0f;
                    benchOnGuiMsAccum = 0f;
                    frameSw.Restart();
                    perFrameAct?.Invoke(f);
                    yield return new WaitForEndOfFrame();
                    frameSw.Stop();

                    frameTimes[f] = frameSw.Elapsed.TotalMilliseconds;
                    updateSum += benchUpdateMsAccum;
                    onGuiSum += benchOnGuiMsAccum;
                    if (mainThreadRec.Valid) profMainSum += mainThreadRec.LastValue / 1_000_000.0;
                    if (drawCallsRec.Valid) drawCallSum += drawCallsRec.LastValue;
                    if (setPassRec.Valid) setPassSum += setPassRec.LastValue;
                    if (gcAllocRec.Valid) gcFrameSum += gcAllocRec.LastValue / 1024.0;
                }
                benchMeasureActive = false;

                long memEnd = GC.GetTotalMemory(false);
                int gen0End = GC.CollectionCount(0);
                int meshesEnd = Resources.FindObjectsOfTypeAll<Mesh>().Length;
                int matsEnd = Resources.FindObjectsOfTypeAll<Material>().Length;

                Array.Sort(frameTimes);
                double sum = 0;
                for (int i = 0; i < frameTimes.Length; i++) sum += frameTimes[i];
                double avgMs = sum / measureFrames;
                double p95Ms = frameTimes[Math.Clamp((int)Math.Floor(measureFrames * 0.95) - 1, 0, measureFrames - 1)];
                double maxMs = frameTimes[measureFrames - 1];
                double fps = avgMs > 0.001 ? 1000.0 / avgMs : 0;

                string profExtra = drawCallsRec.Valid
                    ? $" | ProfMain={(profMainSum / measureFrames).ToString("0.00", inv)}ms Draws={(drawCallSum / measureFrames).ToString("0.0", inv)} SetPass={(setPassSum / measureFrames).ToString("0.0", inv)} FrameGC={(gcFrameSum / measureFrames).ToString("0.0", inv)}KB"
                    : string.Empty;

                sb.AppendLine(
                    $"{label,-34} | FPS={fps.ToString("0.0", inv),6} | Frame Avg={avgMs.ToString("0.00", inv),6}ms P95={p95Ms.ToString("0.00", inv),6}ms Max={maxMs.ToString("0.00", inv),6}ms | " +
                    $"UpdateAvg={(updateSum / measureFrames).ToString("0.00", inv),6}ms OnGuiAvg={(onGuiSum / measureFrames).ToString("0.00", inv),6}ms | " +
                    $"Heap+={(Math.Max(0L, memEnd - memStart) / 1024L),5}KB Gen0={Math.Max(0, gen0End - gen0Start)} Mesh+={(meshesEnd - meshesStart),3} Mat+={(matsEnd - matsStart),3}{profExtra}");
            }

            // 1. Lobby with Hero Guide Closed
            hud.HeroSheetOpen = false;
            yield return MeasurePhase("1_Lobby_GuideClosed", 15, 60, null);

            // 2. Lobby with Hero Guide Open, Demos OFF
            if (settingsStore != null) settingsStore.Data.enableAbilityDemos = false;
            hud.OpenHeroSheet(LaneHeroId.Ogre);
            yield return MeasurePhase("2_Lobby_GuideOpen_DemosOFF", 15, 60, null);

            // 3. Lobby with Hero Guide Open, Demos ON + Ability Switch + Slider Adjust
            if (settingsStore != null) settingsStore.Data.enableAbilityDemos = true;
            hud.OpenHeroSheet(LaneHeroId.LaserShooter);
            var switchSlots = new[] { LaneAbilitySlot.Q, LaneAbilitySlot.W, LaneAbilitySlot.E, LaneAbilitySlot.R, LaneAbilitySlot.None };
            yield return MeasurePhase("3_Lobby_GuideOpen_DemosON", 15, 90, f =>
            {
                if (f >= 0 && f % 20 == 19)
                {
                    LaneAbilitySlot nextSlot = switchSlots[(f / 20) % switchSlots.Length];
                    hud.BenchSelectPreviewSlot(LaneHeroId.LaserShooter, nextSlot, 0);
                }
                else if (f >= 0 && f % 6 == 3 && abilityPreview != null)
                {
                    PreviewStatOverrides ov = abilityPreview.Overrides;
                    ov.bonusIntelligence = (f * 3f) % 150f;
                    ov.bonusAgility = (f * 2f) % 120f;
                    abilityPreview.ApplyLiveOverrides(ov);
                }
            });

            // 4. Live Match with Hero Guide Closed
            hud.HeroSheetOpen = false;
            abilityPreview?.Deactivate();
            StartPractice();
            yield return MeasurePhase("4_Match_GuideClosed", 15, 60, null);

            // 5. Live Match with Hero Guide Open, Demos ON
            hud.OpenHeroSheet(LaneHeroId.Miravel);
            hud.BenchSelectPreviewSlot(LaneHeroId.Miravel, LaneAbilitySlot.R, 0);
            yield return MeasurePhase("5_Match_GuideOpen_DemosON", 15, 90, null);

            // 6. Item Compendium Open, Demos ON + Passive Tab Switching + Sliders
            hud.HeroSheetOpen = false;
            hud.ShopOpen = false;
            hud.OpenItemCompendium(LaneItemIds.BananaBlade);
            var itemPasses = new[]
            {
                (LaneItemIds.BananaBlade, 0),
                (LaneItemIds.BananaBlade, 1),
                (LaneItemIds.GiantsHeart, 0),
                (LaneItemIds.GiantsHeart, 1),
                (LaneItemIds.DraconicBlade, 0),
                (LaneItemIds.DraconicBlade, 1),
            };
            yield return MeasurePhase("6_Compendium_DemosON", 15, 90, f =>
            {
                if (f >= 0 && f % 15 == 14)
                {
                    var next = itemPasses[(f / 15) % itemPasses.Length];
                    hud.BenchSelectCompendiumItem(next.Item1, next.Item2);
                }
                else if (f >= 0 && f % 6 == 3 && abilityPreview != null)
                {
                    PreviewStatOverrides ov = abilityPreview.Overrides;
                    ov.bonusAgility = (f * 3f) % 140f;
                    ov.bonusMaxHp = (f * 30f) % 1200f;
                    abilityPreview.ApplyLiveOverrides(ov);
                }
            });

            // 7. Compendium Open/Close Cycle Stability (verifies 0 leaks)
            yield return MeasurePhase("7_Compendium_OpenCloseCycle", 10, 60, f =>
            {
                if (f >= 0 && f % 10 == 0)
                {
                    if (hud.ItemCompendiumOpen)
                    {
                        hud.ItemCompendiumOpen = false;
                        abilityPreview?.Deactivate();
                    }
                    else
                    {
                        hud.OpenItemCompendium(LaneItemIds.GiantsHeart);
                    }
                }
            });
            hud.ItemCompendiumOpen = false;
            abilityPreview?.Deactivate();

            // 8. Live 6v6 Sylvan Meridian Spectator Match (12 Heroes + 12-Bot AI + Minions + Fog/World Render)
            ReturnToLobby();
            SetMatchMode(MatchModeId.SylvanMeridian_6v6);
            ApplyRosterPreset(RosterPresetKind.SixVsSixSpectate);
            MatchSeed = 5001;
            StartPractice();
            hud.DebugBarOpen = false;
            for (int tick = 0; tick < 900; tick++)
            {
                LaneBot.TickBots(match, activeBots, 1f / 30f);
                match.Tick(1f / 30f);
            }
            ApplyLocalSnapshot(match.Snapshot());
            world.CenterCameraAt(Vector2.zero);
            yield return MeasurePhase("8_Sylvan6v6_Spectator_Live", 15, 90, null);
            ReturnToLobby();

            if (settingsStore != null) settingsStore.Data.enableAbilityDemos = origDemos;
            mainThreadRec.Dispose();
            gcAllocRec.Dispose();
            drawCallsRec.Dispose();
            setPassRec.Dispose();

            string dir = Path.GetDirectoryName(outPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(outPath, sb.ToString(), new UTF8Encoding(false));
            Debug.Log($"[LaneScene] Perf bench written to {outPath}");
            Application.Quit(0);
        }

        private IEnumerator RunUiShotsRoutine(string outDir)
        {
            if (!Directory.Exists(outDir)) Directory.CreateDirectory(outDir);
            if (settingsStore != null) settingsStore.Data.enableAbilityDemos = true;

            // 1. Main Lobby showing Item Compendium CTA
            hud.ShopOpen = false;
            hud.HeroSheetOpen = false;
            hud.ItemCompendiumOpen = false;
            yield return new WaitForSeconds(0.35f);
            yield return new WaitForEndOfFrame();
            CaptureScreenPng(Path.Combine(outDir, "01_lobby.png"));

            // 2. Match Shop with Interactive Recipe Tree (partial ownership + duplicate copy count + auto-buy CTA)
            StartPractice();
            yield return null;
            if (match != null)
            {
                match.SetHeroGoldForTest(localTeam, 900);
                match.TryBuyItem(localTeam, LaneItemIds.LifeCrystal, out _);
                match.TryBuyItem(localTeam, LaneItemIds.Titanstone, out _);
                match.SetHeroGoldForTest(localTeam, 600);
                ApplyLocalSnapshot(match.Snapshot());
            }
            hud.ShopOpen = true;
            hud.BenchSelectShopItem(LaneItemIds.GiantsHeart, ItemBrowseTab.All, ItemStatFilter.None, "");
            yield return new WaitForSeconds(0.25f);
            yield return new WaitForEndOfFrame();
            CaptureScreenPng(Path.Combine(outDir, "02_shop_recipe_tree.png"));

            // 3. Shop Filtered Advanced Grid inspecting Banana Blade
            hud.BenchSelectShopItem(LaneItemIds.BananaBlade, ItemBrowseTab.Advanced, ItemStatFilter.None, "");
            yield return new WaitForSeconds(0.25f);
            yield return new WaitForEndOfFrame();
            CaptureScreenPng(Path.Combine(outDir, "03_shop_filtered_grid.png"));

            // 4. Item Compendium — Banana Blade (Crescent Strike demo + 4 passive tabs + AD/AGI/INT sliders)
            hud.ShopOpen = false;
            hud.OpenItemCompendium(LaneItemIds.BananaBlade);
            yield return new WaitForSeconds(0.70f);
            yield return new WaitForEndOfFrame();
            CaptureScreenPng(Path.Combine(outDir, "04_compendium_banana_blade.png"));

            // 5. Item Compendium — The Giant's Heart (Ancient Vitality amber deferred-damage HP bar + direct stats vs passives)
            hud.BenchSelectCompendiumItem(LaneItemIds.GiantsHeart, 0);
            yield return new WaitForSeconds(0.75f);
            yield return new WaitForEndOfFrame();
            CaptureScreenPng(Path.Combine(outDir, "05_compendium_giants_heart.png"));

            // 6. Hero Guide — Chain Laser Overdrive Prism Beam preview
            hud.ItemCompendiumOpen = false;
            hud.OpenHeroSheet(LaneHeroId.LaserShooter);
            hud.BenchSelectPreviewSlot(LaneHeroId.LaserShooter, LaneAbilitySlot.R, 0);
            yield return new WaitForSeconds(0.95f);
            yield return new WaitForEndOfFrame();
            CaptureScreenPng(Path.Combine(outDir, "06_hero_guide.png"));

            Application.Quit(0);
        }

        private IEnumerator RunV041PlayabilityShotsRoutine(string outDir)
        {
            if (!Directory.Exists(outDir)) Directory.CreateDirectory(outDir);
            localPick = LaneHeroId.Miravel;
            botOrRemotePick = LaneHeroId.Ogre;
            selectedMatchMode = MatchModeId.SylvanMeridian_6v6;
            ApplyRosterPreset(RosterPresetKind.OneVsOne);
            StartPractice();
            hud.DebugBarOpen = false;
            yield return null;
            yield return null;

            // 1. Unlocked camera centered on Miravel at Blue Base + Minimap viewport
            if (world.CameraLocked) throw new InvalidOperationException("v0.4.1 camera must start unlocked for conventional heroes.");
            yield return new WaitForEndOfFrame();
            CaptureScreenPng(Path.Combine(outDir, "01_sylvan_spawn_unlocked_cam.png"));

            // 2. Smooth 4-dir pan + Top lane view (viewport rectangle moved to Top Left)
            world.ApplyCameraPanInput(new Vector2(0.3f, 1.0f), 0.35f);
            world.CenterCameraAt(new Vector2(-28f, 52f));
            yield return null;
            yield return new WaitForEndOfFrame();
            CaptureScreenPng(Path.Combine(outDir, "02_sylvan_top_lane_cam.png"));

            // 3. Minimap-repositioned Bot lane view (viewport rectangle moved to Bot Right)
            world.CenterCameraAt(new Vector2(36f, -52f));
            yield return null;
            yield return new WaitForEndOfFrame();
            CaptureScreenPng(Path.Combine(outDir, "03_sylvan_bot_lane_cam.png"));

            // 4. Advance past 1:00 (waves + camps spawned), place Miravel in Top lane & verify local Q orb spawn
            if (match != null)
            {
                for (int s = 0; s < 500; s++) match.Tick(0.25f);
                match.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.Q });
                match.TeleportHeroForTest(1, new Vector2(-22f, 52f));
                for (int s = 0; s < 35; s++)
                {
                    match.Tick(0.25f);
                    if (match.Snapshot().orbs.Count > 0) break;
                }
                LaneSnapshot orbSnap = match.Snapshot();
                ApplyLocalSnapshot(orbSnap);
                world.CenterCameraOnHero(FindLocalHero(orbSnap));
            }
            yield return new WaitForSeconds(0.15f);
            yield return new WaitForEndOfFrame();
            CaptureScreenPng(Path.Combine(outDir, "04_sylvan_miravel_top_orb.png"));

            // 5. Jungle monster silhouettes, HP bars & synchronized attack/slam telegraph
            if (match != null)
            {
                LaneSnapshot ms0 = match.Snapshot();
                MonsterSnap pickMon = null;
                for (int i = 0; i < ms0.monsters.Count; i++)
                {
                    MonsterSnap cand = ms0.monsters[i];
                    if (cand.hp > 0f && (cand.isBuff || cand.archetype == MonsterArchetype.HeavySolo))
                    {
                        pickMon = cand;
                        break;
                    }
                }
                if (pickMon != null)
                {
                    match.TeleportHeroForTest(1, new Vector2(pickMon.x - 1.9f, pickMon.y));
                    match.DealDirectMonsterDamageForTest(pickMon.id, 1, 25f);
                    for (int t = 0; t < 10; t++)
                    {
                        match.Tick(0.05f);
                        LaneSnapshot stepSnap = match.Snapshot();
                        for (int m = 0; m < stepSnap.monsters.Count; m++)
                        {
                            if (stepSnap.monsters[m].id == pickMon.id && (stepSnap.monsters[m].slamWindup || stepSnap.monsters[m].attacking))
                            {
                                break;
                            }
                        }
                    }
                    LaneSnapshot monSnap = match.Snapshot();
                    ApplyLocalSnapshot(monSnap);
                    world.CenterCameraAt(new Vector2(pickMon.x, pickMon.y));
                }
            }
            yield return new WaitForSeconds(0.20f);
            yield return new WaitForEndOfFrame();
            CaptureScreenPng(Path.Combine(outDir, "05_sylvan_jungle_monsters_hp.png"));

            // 6. Standard Starters 350g in Fountain Shop
            if (match != null)
            {
                match.TeleportHeroForTest(1, match.Map.FountainPos(LaneTeam.Blue));
                ApplyLocalSnapshot(match.Snapshot());
            }
            hud.ShopOpen = true;
            hud.BenchSelectShopItem(LaneItemIds.WoodlandSalve, ItemBrowseTab.Starters, ItemStatFilter.None, "");
            yield return new WaitForSeconds(0.20f);
            yield return new WaitForEndOfFrame();
            CaptureScreenPng(Path.Combine(outDir, "06_sylvan_standard_starters_350g.png"));

            Application.Quit(0);
        }

        private IEnumerator RunV050ShowcaseShotsRoutine(string outDir)
        {
            if (!Directory.Exists(outDir)) Directory.CreateDirectory(outDir);

            // 1. 6v6 Lobby Preset (Sylvan Meridian Asymmetric Mirrored)
            SetMatchMode(MatchModeId.SylvanMeridian_6v6);
            ApplyRosterPreset(RosterPresetKind.SixVsSixAsymmetricMirrored);
            MatchSeed = 5001;
            hud.ShopOpen = false;
            hud.HeroSheetOpen = false;
            hud.ItemCompendiumOpen = false;
            hud.SettingsOpen = false;
            hud.ScoreboardOpen = false;
            hud.AiDiagnosticsOpen = false;
            hud.DebugBarOpen = false;
            yield return null;
            yield return null;
            yield return new WaitForEndOfFrame();
            CaptureScreenPng(Path.Combine(outDir, "01_lobby_6v6_asymmetric.png"));

            // 2. Hero Guide — All-Passive Hero (30 Hz Burning Aura preview)
            if (settingsStore != null) settingsStore.Data.enableAbilityDemos = true;
            hud.OpenHeroSheet(LaneHeroId.AllPassive);
            hud.BenchSelectPreviewSlot(LaneHeroId.AllPassive, LaneAbilitySlot.W, 0);
            yield return new WaitForSeconds(0.75f);
            yield return new WaitForEndOfFrame();
            CaptureScreenPng(Path.Combine(outDir, "02_hero_guide_allpassive.png"));

            // 3. Hero Guide — Bomb Planter (30 Hz W Wall Corridor preview)
            hud.OpenHeroSheet(LaneHeroId.BombPlanter);
            hud.BenchSelectPreviewSlot(LaneHeroId.BombPlanter, LaneAbilitySlot.W, 0);
            yield return new WaitForSeconds(0.85f);
            yield return new WaitForEndOfFrame();
            CaptureScreenPng(Path.Combine(outDir, "03_hero_guide_bombplanter.png"));

            // 4. All-Passive Hero Awakening Gameplay (Q + W + E + R active + Awakened aura & HUD)
            hud.HeroSheetOpen = false;
            abilityPreview?.Deactivate();
            localPick = LaneHeroId.AllPassive;
            botOrRemotePick = LaneHeroId.Ogre;
            selectedMatchMode = MatchModeId.Standard_OneLane;
            ApplyRosterPreset(RosterPresetKind.OneVsOne);
            StartPractice();
            hud.DebugBarOpen = false;
            SimPaused = true;

            for (int s = 0; s < 35; s++) match.Tick(1f);
            match.GrantXpForTest(LaneTeam.Blue, 9000f);
            for (int r = 0; r < 2; r++)
            {
                match.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.Q });
                match.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.W });
                match.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.E });
                match.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.R });
            }
            match.SetHeroHpForTest(1, 5000f);
            match.SetHeroHpForTest(2, 5000f);
            match.TeleportHeroForTest(1, new Vector2(-4f, 0f));
            match.TeleportHeroForTest(2, new Vector2(-2.5f, 0f));
            for (int i = 0; i < 32; i++)
            {
                match.Tick(0.1f);
                if (i == 1 || i == 12 || i == 23)
                {
                    match.ApplyDamageFromAttackerIdForTest(LaneTeam.Blue, 2, 20f, false, LaneTeam.Red);
                }
            }
            match.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.AttackHero, targetId = 2 });
            for (int t = 0; t < 90; t++)
            {
                match.Tick(0.05f);
                if (FindHero(match.Snapshot(), LaneTeam.Blue).passiveQBuffTimer > 0f) break;
            }
            match.AddExtraHeroForTest(LaneTeam.Red, LaneHeroId.Miravel, new Vector2(-2.2f, 0.7f));
            match.SetHeroHpForTest(2, 10f);
            match.ApplyDamageFromAttackerIdForTest(LaneTeam.Red, 1, 250f, false, LaneTeam.Blue);
            match.Tick(0.05f);
            LaneSnapshot s4 = match.Snapshot();
            HeroSnap blueH = FindHero(s4, LaneTeam.Blue);
            Debug.Log($"[v050Shots] AllPassive Awakened={blueH.passiveAwakened} Q={blueH.passiveQBuffTimer:0.0} W={blueH.passiveWBuffTimer:0.0} E={blueH.passiveEBuffTimer:0.0} R={blueH.passiveRBuffTimer:0.0}");
            ApplyLocalSnapshot(s4);
            world.CenterCameraOnHero(FindLocalHero(s4));
            yield return null;
            yield return null;
            yield return new WaitForEndOfFrame();
            CaptureScreenPng(Path.Combine(outDir, "04_allpassive_awakening_gameplay.png"));

            // 5. Bomb Planter Planted Bombs + Deployed Barricade + Active [F] Timing Check Gauge
            ReturnToLobby();
            localPick = LaneHeroId.BombPlanter;
            botOrRemotePick = LaneHeroId.Ogre;
            selectedMatchMode = MatchModeId.Standard_OneLane;
            ApplyRosterPreset(RosterPresetKind.OneVsOne);
            StartPractice();
            hud.DebugBarOpen = false;
            SimPaused = true;

            for (int s = 0; s < 35; s++) match.Tick(1f);
            match.GrantXpForTest(LaneTeam.Blue, 18000f);
            for (int r = 0; r < 3; r++)
            {
                match.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.Q });
                match.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.W });
                match.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.E });
                match.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.R });
            }
            match.SetHeroHpForTest(1, 3000f);
            match.SetHeroHpForTest(2, 3000f);
            match.TeleportHeroForTest(1, new Vector2(-8f, 0f));
            match.TeleportHeroForTest(2, new Vector2(-6.2f, 0f));
            match.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.AttackHero, targetId = 2 });
            for (int t = 0; t < 90; t++)
            {
                match.Tick(1f / 30f);
                if (FindHero(match.Snapshot(), LaneTeam.Blue).activeOwnedBombCount >= 2) break;
            }
            match.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.Move, point = new Vector2(14f, 0f) });
            for (int t = 0; t < 8; t++) match.Tick(1f / 30f);
            match.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.CastR, point = new Vector2(14f, 0f) });
            int barricadesPassed = 0;
            bool hasCheck = false;
            for (int t = 0; t < 120; t++)
            {
                match.Tick(1f / 30f);
                if (match.HasActiveTimingCheckForTest(1, out TimingCheckKind tk, out float norm, out float sStart, out _, out _)
                    && tk == TimingCheckKind.PlanterBarricade)
                {
                    if (barricadesPassed == 0 && norm >= sStart + 0.02f)
                    {
                        match.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.TimingCheck });
                        barricadesPassed++;
                    }
                    else if (barricadesPassed >= 1 && norm >= 0.35f)
                    {
                        hasCheck = true;
                        break;
                    }
                }
            }
            LaneSnapshot s5 = match.Snapshot();
            Debug.Log($"[v050Shots] BombPlanter bombs={s5.bombs.Count} barricades={s5.barricades.Count} activeCheck={hasCheck}");
            ApplyLocalSnapshot(s5);
            world.CenterCameraOnHero(FindLocalHero(s5));
            yield return null;
            yield return null;
            yield return new WaitForEndOfFrame();
            CaptureScreenPng(Path.Combine(outDir, "05_bombplanter_bombs_barricade_f_check.png"));

            // 6. Spectator 6v6 + [Tab] 12-Hero Scoreboard on Sylvan Meridian V2
            ReturnToLobby();
            SetMatchMode(MatchModeId.SylvanMeridian_6v6);
            ApplyRosterPreset(RosterPresetKind.SixVsSixSpectate);
            MatchSeed = 5001;
            StartPractice();
            hud.DebugBarOpen = false;
            SimPaused = true;
            for (int t = 0; t < 4200; t++)
            {
                LaneBot.TickBots(match, activeBots, 1f / 30f);
                match.Tick(1f / 30f);
            }
            SetSpectatorVision(SpectatorVisionMode.Omniscient);
            hud.ScoreboardOpen = true;
            LaneSnapshot s6 = match.Snapshot();
            ApplyLocalSnapshot(s6);
            world.CenterCameraAt(Vector2.zero);
            yield return null;
            yield return null;
            yield return new WaitForEndOfFrame();
            CaptureScreenPng(Path.Combine(outDir, "06_spectator_6v6_teamfight_scoreboard.png"));

            // 7. Spectator Blue FoW + [F9] AI Diagnostics Overlay + World Route Line
            hud.ScoreboardOpen = false;
            SetSpectatorVision(SpectatorVisionMode.BlueTeam);
            HeroSnap focusHero = null;
            for (int i = 0; i < s6.heroes.Count; i++)
            {
                HeroSnap h = s6.heroes[i];
                if (h.team == LaneTeam.Blue && h.phase != LanePhase.Dead)
                {
                    if (focusHero == null || h.id == 2) focusHero = h;
                    if (h.id == 2) break;
                }
            }
            if (focusHero == null && s6.heroes.Count > 0) focusHero = s6.heroes[0];
            if (focusHero != null) SelectSpectatorHero(focusHero.id, enableFollow: false);
            hud.DebugBarOpen = true;
            hud.AiDiagnosticsOpen = true;
            RefreshWorldDiagnosticsVisual();
            ApplyLocalSnapshot(s6);
            if (focusHero != null) world.CenterCameraOnHero(focusHero);
            yield return null;
            yield return null;
            yield return new WaitForEndOfFrame();
            CaptureScreenPng(Path.Combine(outDir, "07_spectator_f9_ai_diagnostics.png"));

            // 8. Standard Shop showing Stage 7 v0.5.0 scaled item costs
            ReturnToLobby();
            localPick = LaneHeroId.Ogre;
            botOrRemotePick = LaneHeroId.Miravel;
            selectedMatchMode = MatchModeId.Standard_OneLane;
            ApplyRosterPreset(RosterPresetKind.OneVsOne);
            StartPractice();
            hud.DebugBarOpen = false;
            hud.AiDiagnosticsOpen = false;
            hud.ScoreboardOpen = false;
            SimPaused = true;
            match.SetHeroGoldForTest(LaneTeam.Blue, 3600);
            ApplyLocalSnapshot(match.Snapshot());
            hud.ShopOpen = true;
            hud.BenchSelectShopItem(LaneItemIds.GiantsHeart, ItemBrowseTab.Advanced, ItemStatFilter.None, "");
            yield return new WaitForSeconds(0.25f);
            yield return new WaitForEndOfFrame();
            CaptureScreenPng(Path.Combine(outDir, "08_standard_shop_v050_costs.png"));

            Application.Quit(0);
        }

        private static void CaptureScreenPng(string path)
        {
            var tex = new Texture2D(Screen.width, Screen.height, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0);
            tex.Apply();
            byte[] png = EncodeRgbaToPng(tex.GetPixels32(), tex.width, tex.height);
            File.WriteAllBytes(path, png);
            UnityEngine.Object.Destroy(tex);
        }

        private static byte[] EncodeRgbaToPng(Color32[] pixels, int w, int h)
        {
            using (var raw = new MemoryStream())
            {
                // PNG filters: 0 (None) per scanline top-down
                for (int y = h - 1; y >= 0; y--)
                {
                    raw.WriteByte(0);
                    int row = y * w;
                    for (int x = 0; x < w; x++)
                    {
                        Color32 c = pixels[row + x];
                        raw.WriteByte(c.r);
                        raw.WriteByte(c.g);
                        raw.WriteByte(c.b);
                        raw.WriteByte(c.a);
                    }
                }
                byte[] scan = raw.ToArray();
                byte[] zlib;
                using (var zms = new MemoryStream())
                {
                    zms.WriteByte(0x78);
                    zms.WriteByte(0x01);
                    using (var def = new System.IO.Compression.DeflateStream(zms, System.IO.Compression.CompressionLevel.Fastest, true))
                    {
                        def.Write(scan, 0, scan.Length);
                    }
                    uint adler = ComputeAdler32(scan);
                    WriteBigEndianUInt(zms, adler);
                    zlib = zms.ToArray();
                }

                using (var png = new MemoryStream())
                {
                    byte[] sig = { 137, 80, 78, 71, 13, 10, 26, 10 };
                    png.Write(sig, 0, sig.Length);

                    using (var ihdr = new MemoryStream(13))
                    {
                        WriteBigEndianUInt(ihdr, (uint)w);
                        WriteBigEndianUInt(ihdr, (uint)h);
                        ihdr.WriteByte(8); // bit depth
                        ihdr.WriteByte(6); // RGBA
                        ihdr.WriteByte(0);
                        ihdr.WriteByte(0);
                        ihdr.WriteByte(0);
                        WritePngChunk(png, "IHDR", ihdr.ToArray());
                    }
                    WritePngChunk(png, "IDAT", zlib);
                    WritePngChunk(png, "IEND", Array.Empty<byte>());
                    return png.ToArray();
                }
            }
        }

        private static void WriteBigEndianUInt(Stream s, uint v)
        {
            s.WriteByte((byte)((v >> 24) & 0xFF));
            s.WriteByte((byte)((v >> 16) & 0xFF));
            s.WriteByte((byte)((v >> 8) & 0xFF));
            s.WriteByte((byte)(v & 0xFF));
        }

        private static uint ComputeAdler32(byte[] data)
        {
            uint a = 1, b = 0;
            for (int i = 0; i < data.Length; i++)
            {
                a = (a + data[i]) % 65521;
                b = (b + a) % 65521;
            }
            return (b << 16) | a;
        }

        private static void WritePngChunk(Stream s, string type, byte[] data)
        {
            WriteBigEndianUInt(s, (uint)data.Length);
            byte[] t = Encoding.ASCII.GetBytes(type);
            s.Write(t, 0, 4);
            if (data.Length > 0) s.Write(data, 0, data.Length);
            uint crc = 0xFFFFFFFFu;
            crc = UpdateCrc32(crc, t, 0, 4);
            crc = UpdateCrc32(crc, data, 0, data.Length);
            WriteBigEndianUInt(s, crc ^ 0xFFFFFFFFu);
        }

        private static uint UpdateCrc32(uint crc, byte[] buf, int off, int len)
        {
            for (int i = off; i < off + len; i++)
            {
                crc ^= buf[i];
                for (int b = 0; b < 8; b++)
                {
                    crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : (crc >> 1);
                }
            }
            return crc;
        }
    }
}
