using System.Collections.Generic;
using UnityEngine;

namespace Moba.LaneSlice
{
    /// <summary>
    /// IMGUI interface for Ultimate Free MOBA (Woodland Lane vertical slice):
    /// 4-hero lobby, personal Settings & context-aware keybindings, optional/required RTS marquee & unit bar,
    /// world-space health & status overlays, ability & attribute dock, 20-item Shop, and minimap.
    /// </summary>
    public sealed partial class LaneHud
    {
        private readonly LaneScene scene;
        private readonly LaneTuning tuning;
        private readonly List<FloatingPopup> popups = new List<FloatingPopup>();

        private LaneSnapshot snap;
        private LaneTeam localTeam;
        private int hoveredId;
        private string relayJoinInput = string.Empty;
        private string tcpJoinInput = "127.0.0.1:47777";
        private string shopFeedback = string.Empty;
        private float shopFeedbackTimer;
        private Texture2D whiteTex;
        private LaneHeroId inspectedHero = LaneHeroId.Ogre;
        private Vector2 heroSheetScroll;
        private Vector2 shopScroll;
        private Vector2 shopDetailScroll;
        private int selectedShopItemId = LaneItemIds.ExecutionersAxe;
        private bool showShopMath;
        private GUIStyle sheetTextStyle;
        private GUIStyle sheetBodyStyle;
        private GUIStyle sheetSectionStyle;
        private GUIStyle sheetFactPillStyle;
        private GUIStyle sheetMathBoxStyle;
        private GUIStyle sheetTipBoxStyle;
        private GUIStyle cardBoxStyle;
        private GUIStyle cardHeaderStyle;
        private GUIStyle tooltipStyle;
        private GUIStyle compactRowLabelStyle;
        private GUIStyle compactBtnStyle;
        private bool showExactMath;
        private readonly HashSet<int> expandedMathCards = new HashSet<int>();
        private LaneAbilitySlot previewSlot = LaneAbilitySlot.Q;
        private bool previewSandboxMode;
        private Vector2 previewPaneScroll;
        private bool blurTextInputRequested;
        private string hoverTooltipText;
        private Rect hoverTooltipAnchor;
        private readonly LaneHeroSheet.HeroGuideCache heroGuideCache = new LaneHeroSheet.HeroGuideCache();
        private static readonly LaneHeroId[] AllHeroOrder = { LaneHeroId.Ogre, LaneHeroId.Miravel, LaneHeroId.Swordsman, LaneHeroId.LaserShooter, LaneHeroId.AllPassive, LaneHeroId.BombPlanter };
        private float timingFlashTimer;
        private string timingFlashText = string.Empty;
        private bool timingFlashSuccess;
        private static readonly LaneAbilitySlot[] AbilitySlotOrder = { LaneAbilitySlot.None, LaneAbilitySlot.Q, LaneAbilitySlot.W, LaneAbilitySlot.E, LaneAbilitySlot.R };

        public bool ShopOpen { get; set; }
        public bool HeroSheetOpen { get; set; }
        public bool ItemCompendiumOpen { get; set; }
        public bool SettingsOpen { get; set; }
        public bool ShowHelp { get; set; }
        public bool DebugBarOpen { get; set; }
        public bool ScoreboardOpen { get; set; }
        public bool AiDiagnosticsOpen { get; set; }
        public int InspectedBotHeroId { get; set; }
        public bool PointerOverUi { get; private set; }
        public bool IsDraggingMinimap { get; private set; }
        public Rect LastMinimapRect { get; private set; }
        public bool IsCapturingKeybind => capturingCommand.HasValue;
        public bool IsTextInputFocused { get; private set; }
        public bool SelectedCompendiumItemHasPassive { get; private set; }

        private Vector2 lobbyRosterScroll;
        private Vector2 aiDiagScroll;
        private Vector2 scoreboardScroll;
        private MatchHudRects hudLayout;
        private string seedInput = "1001";

        public void RequestBlurTextInput()
        {
            blurTextInputRequested = true;
            IsTextInputFocused = false;
        }

        partial void OnOpenItemCompendium(int itemId);
        partial void DrawEncyclopediaDrawer(bool inMatch);
        partial void DrawSpectatorBar();
        partial void DrawScoreboardOverlay();
        partial void DrawAiDiagnosticsPanel();

        public void OpenItemCompendium(int itemId = 0)
        {
            ItemCompendiumOpen = true;
            HeroSheetOpen = false;
            SettingsOpen = false;
            ShopOpen = false;
            OnOpenItemCompendium(itemId);
        }

        public void OpenHeroSheet(LaneHeroId hero)
        {
            inspectedHero = hero;
            HeroSheetOpen = true;
            ItemCompendiumOpen = false;
            SettingsOpen = false;
            heroSheetScroll = Vector2.zero;
            previewPaneScroll = Vector2.zero;
            previewSlot = LaneAbilitySlot.Q;
            scene.AbilityPreview?.Select(hero, previewSlot, 0);
        }

        internal void BenchSelectPreviewSlot(LaneHeroId hero, LaneAbilitySlot slot, int exampleIndex = 0)
        {
            inspectedHero = hero;
            previewSlot = slot;
            scene.AbilityPreview?.Select(hero, slot, exampleIndex);
        }

        public void OpenSettings()
        {
            SettingsOpen = true;
            HeroSheetOpen = false;
            ItemCompendiumOpen = false;
            ShopOpen = false;
            capturingCommand = null;
            pendingConflictCmd = null;
            settingsNotice = string.Empty;
        }

        private sealed class FloatingPopup
        {
            public Vector3 worldPos;
            public string text;
            public Color color;
            public float age;
            public float duration;
        }

        public LaneHud(LaneScene scene, LaneTuning tuning)
        {
            this.scene = scene;
            this.tuning = tuning;
        }

        public void PushSnapshot(LaneSnapshot s, LaneTeam team, int hoveredEntityId)
        {
            snap = s;
            localTeam = team;
            hoveredId = hoveredEntityId;

            if (s != null)
            {
                for (int i = 0; i < s.events.Count; i++)
                {
                    VisualEventSnap ev = s.events[i];
                    if (string.IsNullOrEmpty(ev.label)) continue;
                    Color c = Color.white;
                    if (ev.kind == LaneEventKind.LuisOrbPulse || ev.kind == LaneEventKind.SwordsmanWHeal) c = new Color(0.45f, 1f, 0.72f);
                    else if (ev.kind == LaneEventKind.OgreStrike || ev.kind == LaneEventKind.SwordsmanRSlash) c = new Color(1f, 0.76f, 0.25f);
                    else if (ev.kind == LaneEventKind.LuisCurseProc) c = new Color(0.84f, 0.56f, 1f);
                    else if (ev.kind == LaneEventKind.TowerAggro) c = new Color(1f, 0.30f, 0.26f);
                    else if (ev.kind == LaneEventKind.CcBlocked) c = new Color(1f, 0.90f, 0.40f);
                    else if (ev.kind == LaneEventKind.LevelUp) c = new Color(0.50f, 0.88f, 1f);
                    else if (ev.kind == LaneEventKind.LaserGoldBonus) c = new Color(1f, 0.88f, 0.28f);
                    else if (ev.kind == LaneEventKind.LaserShock || ev.kind == LaneEventKind.LaserDecoy) c = new Color(0.32f, 0.94f, 1f);
                    else if (ev.kind == LaneEventKind.InsufficientMana) c = new Color(0.45f, 0.82f, 1f);
                    else if (ev.kind == LaneEventKind.RecallComplete) c = new Color(0.42f, 0.90f, 1f);
                    else if (ev.kind == LaneEventKind.FountainLaser) c = new Color(1f, 0.25f, 0.25f);
                    else if (ev.kind == LaneEventKind.BombDetonate || ev.kind == LaneEventKind.BombFarmExplosion) c = new Color(1f, 0.45f, 0.16f);
                    else if (ev.kind == LaneEventKind.BombDefuse) c = new Color(0.65f, 0.78f, 0.92f);
                    else if (ev.kind == LaneEventKind.BarricadePlaced) c = new Color(1f, 0.76f, 0.26f);
                    else if (ev.kind == LaneEventKind.TimingCheckResult)
                    {
                        c = ev.value > 0.5f ? new Color(0.36f, 1f, 0.54f) : new Color(1f, 0.32f, 0.26f);
                        timingFlashText = ev.label;
                        timingFlashSuccess = ev.value > 0.5f;
                        timingFlashTimer = 0.42f;
                    }

                    popups.Add(new FloatingPopup
                    {
                        worldPos = new Vector3(ev.x, 1.85f, ev.y),
                        text = ev.label,
                        color = c,
                        age = 0f,
                        duration = 1.25f,
                    });
                }
            }
        }

        public void TickPopups(float dt)
        {
            if (timingFlashTimer > 0f) timingFlashTimer = Mathf.Max(0f, timingFlashTimer - dt);
            if (shopFeedbackTimer > 0f)
            {
                shopFeedbackTimer = Mathf.Max(0f, shopFeedbackTimer - dt);
                if (shopFeedbackTimer <= 0f) shopFeedback = string.Empty;
            }
            for (int i = popups.Count - 1; i >= 0; i--)
            {
                popups[i].age += dt;
                popups[i].worldPos += Vector3.up * (0.95f * dt);
                if (popups[i].age >= popups[i].duration) popups.RemoveAt(i);
            }
        }

        private Texture2D WhiteTex
        {
            get
            {
                if (whiteTex == null)
                {
                    whiteTex = new Texture2D(1, 1);
                    whiteTex.SetPixel(0, 0, Color.white);
                    whiteTex.Apply();
                }
                return whiteTex;
            }
        }

        private void DrawBox(Rect r, Color col)
        {
            Color prev = GUI.color;
            GUI.color = col;
            GUI.DrawTexture(r, WhiteTex);
            GUI.color = prev;
        }

        private static string FormatTeamBlessingNames(int[] prosperityIds, int siegeId, float siegeTimer)
        {
            var sb = new System.Text.StringBuilder();
            if (prosperityIds != null)
            {
                for (int i = 0; i < prosperityIds.Length; i++)
                {
                    if (LaneObjectiveBlessings.TryGet(prosperityIds[i], out ObjectiveBlessingDef def))
                    {
                        if (sb.Length > 0) sb.Append(", ");
                        sb.Append($"<color=#7ef2aa>{def.name}</color>");
                    }
                }
            }
            if (siegeId > 0 && LaneObjectiveBlessings.TryGet(siegeId, out ObjectiveBlessingDef sDef))
            {
                if (sb.Length > 0) sb.Append(", ");
                string rem = siegeTimer > 0.1f ? $" ({siegeTimer:0}s)" : string.Empty;
                sb.Append($"<color=#ff9860>{sDef.name}{rem}</color>");
            }
            return sb.ToString();
        }

        private static string BuildBlessingsHoverTooltip(LaneSnapshot s)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("<b>ACTIVE EPIC BLESSINGS</b>");
            if (s.majorObjectives != null)
            {
                for (int i = 0; i < s.majorObjectives.Count; i++)
                {
                    MajorObjectiveSnap mo = s.majorObjectives[i];
                    if (mo.upcomingBlessingId > 0 && !string.IsNullOrEmpty(mo.upcomingBlessingName))
                    {
                        string col = mo.kind == MajorObjectiveKind.Siege ? "#ff9c52" : "#7ef2aa";
                        sb.Append($"\n<color={col}>Next {mo.kind}:</color> <b>{mo.upcomingBlessingName}</b> — {mo.upcomingBlessingShortDesc}");
                    }
                }
            }
            AppendTeamBlessingTooltip(sb, "BLUE", "#6bb8ff", s.blueProsperityBlessings, s.blueSiegeBlessingId, s.blueSiegeBuffTimer);
            AppendTeamBlessingTooltip(sb, "RED", "#ff7870", s.redProsperityBlessings, s.redSiegeBlessingId, s.redSiegeBuffTimer);
            return sb.ToString();
        }

        private static void AppendTeamBlessingTooltip(
            System.Text.StringBuilder sb,
            string teamLabel,
            string teamColor,
            int[] prosIds,
            int siegeId,
            float siegeTimer)
        {
            bool any = (prosIds != null && prosIds.Length > 0) || siegeId > 0;
            if (!any) return;
            sb.Append($"\n\n<color={teamColor}><b>{teamLabel} TEAM:</b></color>");
            if (prosIds != null)
            {
                for (int i = 0; i < prosIds.Length; i++)
                {
                    if (LaneObjectiveBlessings.TryGet(prosIds[i], out ObjectiveBlessingDef def))
                    {
                        sb.Append($"\n• <color=#7ef2aa>{def.name}:</color> {def.shortDesc}");
                    }
                }
            }
            if (siegeId > 0 && LaneObjectiveBlessings.TryGet(siegeId, out ObjectiveBlessingDef sDef))
            {
                sb.Append($"\n• <color=#ff9c52>{sDef.name} ({siegeTimer:0}s):</color> {sDef.shortDesc}");
            }
        }

        public void Draw(Camera cam, bool camLocked)
        {
            PointerOverUi = false;
            HandleKeybindCaptureEvent();

            if (!scene.IsInMatch || snap == null)
            {
                DrawLobby();
                return;
            }

            HeroSnap self = null;
            HeroSnap enemy = null;
            for (int i = 0; i < snap.heroes.Count; i++)
            {
                HeroSnap h = snap.heroes[i];
                if (scene.LocalActorHeroId > 0 && h.id == scene.LocalActorHeroId) self = h;
                else if (self == null && scene.LocalActorHeroId > 0 && h.team == localTeam) self = h;
                else if (h.team != localTeam) enemy = h;
            }
            if (self == null && !scene.IsSpectator)
            {
                for (int i = 0; i < snap.heroes.Count; i++)
                {
                    if (snap.heroes[i].team == localTeam) { self = snap.heroes[i]; break; }
                }
            }

            if (Event.current.type == EventType.Repaint)
            {
                hoverTooltipText = null;
            }

            if (cam != null)
            {
                DrawWorldBars(cam, self);
                DrawPopups(cam);
            }

            DrawRtsSelectionBox();

            bool hasActiveCapture = false;
            bool hasBlessings = (snap.blueProsperityBlessings != null && snap.blueProsperityBlessings.Length > 0) ||
                                (snap.redProsperityBlessings != null && snap.redProsperityBlessings.Length > 0) ||
                                snap.blueSiegeBlessingId > 0 ||
                                snap.redSiegeBlessingId > 0;
            if (snap.majorObjectives != null)
            {
                for (int i = 0; i < snap.majorObjectives.Count; i++)
                {
                    if (snap.majorObjectives[i].phase == MajorObjectivePhase.Capturing) hasActiveCapture = true;
                    if (snap.majorObjectives[i].upcomingBlessingId > 0) hasBlessings = true;
                }
            }

            hudLayout = LaneHudLayout.ComputeMatchLayout(
                Screen.width,
                Screen.height,
                snap.isStandardMode,
                scene.IsSpectator,
                hasActiveCapture,
                hasBlessings,
                scene.IsRtsActiveForCurrentHero,
                DebugBarOpen && !SettingsOpen,
                AiDiagnosticsOpen && DebugBarOpen && !SettingsOpen,
                scene.ActiveMapHalfLength,
                scene.ActiveMapHalfWidth);

            Matrix4x4 prevMatrix = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(hudLayout.uiScale, hudLayout.uiScale, 1f));
            try
            {
                bool prevGuiEnabled = GUI.enabled;
                if (SettingsOpen) GUI.enabled = false;
                DrawTopBar(self, enemy, camLocked);
                DrawStatusBar(self, enemy);
                if (DebugBarOpen && !SettingsOpen) DrawDebugBar(self);
                DrawCenterBanners(self);
                if (scene.IsSpectator && !SettingsOpen) DrawSpectatorBar();
                DrawRtsSelectionBar();
                HeroSnap dockHero = self;
                if (dockHero == null && scene.IsSpectator && snap.heroes.Count > 0)
                {
                    for (int i = 0; i < snap.heroes.Count; i++)
                    {
                        if (snap.heroes[i].id == scene.SpectatorSelectedHeroId) { dockHero = snap.heroes[i]; break; }
                    }
                    if (dockHero == null) dockHero = snap.heroes[0];
                }
                if (dockHero != null)
                {
                    DrawTimingCheckOverlay(dockHero);
                    DrawBottomDock(dockHero, readOnly: scene.IsSpectator);
                }
                DrawMinimap(self, enemy);
                if (ScoreboardOpen && !SettingsOpen) DrawScoreboardOverlay();
                if (DebugBarOpen && AiDiagnosticsOpen && !SettingsOpen) DrawAiDiagnosticsPanel();
                if (HeroSheetOpen && !SettingsOpen) DrawHeroSheetDrawer(dockHero, inMatch: true);
                if (ItemCompendiumOpen && !SettingsOpen) DrawEncyclopediaDrawer(inMatch: true);
                if (ShopOpen && self != null && !scene.IsSpectator && !SettingsOpen) DrawShopDrawer(self);
                if (ShowHelp && !SettingsOpen) DrawHelpOverlay();
                GUI.enabled = prevGuiEnabled;
                if (SettingsOpen)
                {
                    DrawBox(new Rect(0, 0, hudLayout.uiW, hudLayout.uiH), new Color(0.03f, 0.04f, 0.05f, 0.58f));
                    DrawSettingsDrawer(self, inMatch: true);
                }
                UpdateTextFocusState();
                DrawHoverTooltip();
            }
            finally
            {
                GUI.matrix = prevMatrix;
            }
        }

        private void UpdateTextFocusState()
        {
            string focused = GUI.GetNameOfFocusedControl();
            IsTextInputFocused = !string.IsNullOrEmpty(focused) &&
                                 (focused == "ShopSearchInput" || focused == "CompendiumSearchInput" || focused == "LobbySeedInput");
        }

        private string KeyLabel(ControlCommand cmd) =>
            scene.Settings != null ? scene.Settings.GetKeyLabel(cmd) : ControlCommandCatalog.FormatKeyLabel(ControlCommandCatalog.GetMeta(cmd).DefaultKey);

        private void DrawLobby()
        {
            if (Event.current.type == EventType.Repaint)
            {
                hoverTooltipText = null;
            }

            hudLayout = LaneHudLayout.ComputeMatchLayout(
                Screen.width,
                Screen.height,
                false,
                false,
                false,
                false,
                false,
                false,
                false,
                160f,
                100f);

            Matrix4x4 prevMatrix = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(hudLayout.uiScale, hudLayout.uiScale, 1f));
            try
            {
                if (SettingsOpen)
                {
                    DrawBox(new Rect(0, 0, hudLayout.uiW, hudLayout.uiH), new Color(0.08f, 0.10f, 0.11f, 0.96f));
                    DrawSettingsDrawer(null, inMatch: false);
                    UpdateTextFocusState();
                    DrawHoverTooltip();
                    return;
                }
                if (HeroSheetOpen)
                {
                    DrawBox(new Rect(0, 0, hudLayout.uiW, hudLayout.uiH), new Color(0.08f, 0.10f, 0.11f, 0.96f));
                    DrawHeroSheetDrawer(null, inMatch: false);
                    UpdateTextFocusState();
                    DrawHoverTooltip();
                    return;
                }
                if (ItemCompendiumOpen)
                {
                    DrawBox(new Rect(0, 0, hudLayout.uiW, hudLayout.uiH), new Color(0.08f, 0.10f, 0.11f, 0.96f));
                    DrawEncyclopediaDrawer(inMatch: false);
                    UpdateTextFocusState();
                    DrawHoverTooltip();
                    return;
                }

                Rect panel = hudLayout.lobby;
                float w = panel.width;
                float cardW = (w - 40f - 8f * (AllHeroOrder.Length - 1)) / AllHeroOrder.Length;
                DrawBox(new Rect(0, 0, hudLayout.uiW, hudLayout.uiH), new Color(0.08f, 0.10f, 0.11f, 0.94f));
                DrawBox(panel, new Color(0.13f, 0.16f, 0.18f, 0.98f));

                GUILayout.BeginArea(new Rect(panel.x + 18, panel.y + 14, panel.width - 36, panel.height - 28));
            GUILayout.Label("<b><size=20>ULTIMATE FREE MOBA</size></b>  <color=#b0bec8><size=13>— Woodland Lane Prototype</size></color>");
            string rtsTag = scene.Settings != null && scene.Settings.Data.enableOptionalRtsControls ? "RTS: ON" : "RTS: OFF";
            GUILayout.Label(
                $"Abilities [{KeyLabel(ControlCommand.CastQ)}/{KeyLabel(ControlCommand.CastW)}/{KeyLabel(ControlCommand.CastE)}/{KeyLabel(ControlCommand.CastR)}] • " +
                $"[{KeyLabel(ControlCommand.AttackMove)}] Attack-Move • [{KeyLabel(ControlCommand.Stop)}] Stop • [{KeyLabel(ControlCommand.Move)}] Move/Attack • " +
                $"[{KeyLabel(ControlCommand.ToggleShop)}] Shop • [{KeyLabel(ControlCommand.ToggleHeroSheet)}] Scaling • [{KeyLabel(ControlCommand.ToggleSettings)}] Settings ({rtsTag})");
            GUILayout.Space(8);

            GUILayout.BeginHorizontal();
            GUILayout.Label("<b>1. Choose Your Hero:</b>");
            GUILayout.FlexibleSpace();
            GUI.backgroundColor = new Color(0.95f, 0.80f, 0.40f);
            if (GUILayout.Button("Item Compendium (44)", GUILayout.Width(172f), GUILayout.Height(24f)))
            {
                OpenItemCompendium(selectedCompendiumItemId);
            }
            GUI.backgroundColor = Color.white;
            if (GUILayout.Button("Hero Numbers & Scaling", GUILayout.Width(175f), GUILayout.Height(24f)))
            {
                if (HeroSheetOpen) HeroSheetOpen = false;
                else OpenHeroSheet(scene.LocalPick);
            }
            if (GUILayout.Button($"Settings ({KeyLabel(ControlCommand.ToggleSettings)})", GUILayout.Width(135f), GUILayout.Height(24f)))
            {
                if (SettingsOpen) SettingsOpen = false;
                else OpenSettings();
            }
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            for (int hi = 0; hi < AllHeroOrder.Length; hi++)
            {
                DrawHeroPickCard(AllHeroOrder[hi], cardW);
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(8);
            GUILayout.BeginVertical("box");
            GUILayout.BeginHorizontal();
            GUILayout.Label("<b>2. Battlefield / Mode:</b>", GUILayout.Width(148f));
            foreach (var mp in new[]
            {
                (MatchModeId.QuickTesting_WoodlandLane, "Quick Testing", 118f),
                (MatchModeId.Standard_OneLane, "Standard 1-Lane", 132f),
                (MatchModeId.Standard_TwoLane, "Standard 2-Lane", 132f),
                (MatchModeId.SylvanMeridian_6v6, "Sylvan V2 (6v6)", 128f),
            })
            {
                GUI.backgroundColor = scene.SelectedMatchMode == mp.Item1 ? new Color(0.35f, 0.78f, 0.52f) : Color.white;
                if (GUILayout.Button(mp.Item2, GUILayout.Width(mp.Item3), GUILayout.Height(24f)))
                {
                    scene.SetMatchMode(mp.Item1);
                }
            }
            GUI.backgroundColor = Color.white;
            if (scene.SelectedMatchMode != MatchModeId.QuickTesting_WoodlandLane)
            {
                GUILayout.Space(8);
                GUILayout.Label("Speed:", GUILayout.Width(44f));
                foreach (float sp in new[] { 2.20f, 2.40f, 2.67f, 2.90f, 3.75f })
                {
                    GUI.backgroundColor = Mathf.Abs(scene.ExploreReferenceSpeed - sp) < 0.02f ? new Color(0.95f, 0.80f, 0.40f) : Color.white;
                    if (GUILayout.Button($"{sp:0.00}", GUILayout.Width(42f), GUILayout.Height(24f)))
                    {
                        scene.SetExploreReferenceSpeed(sp);
                    }
                }
                GUI.backgroundColor = Color.white;
                GUILayout.Space(8);
                GUILayout.Label("Jungle:", GUILayout.Width(46f));
                foreach (var jg in new[] { (30f, "0:30"), (45f, "0:45"), (60f, "1:00") })
                {
                    GUI.backgroundColor = Mathf.Abs(scene.JungleFirstSpawnOverride - jg.Item1) < 1f ? new Color(0.35f, 0.78f, 0.52f) : Color.white;
                    if (GUILayout.Button(jg.Item2, GUILayout.Width(38f), GUILayout.Height(24f)))
                    {
                        scene.SetJungleFirstSpawnSeconds(jg.Item1);
                    }
                }
                GUI.backgroundColor = Color.white;
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(4);
            GUILayout.BeginHorizontal();
            GUILayout.Label("<b>Format:</b>", GUILayout.Width(54f));
            foreach (var rp in new[]
            {
                (RosterPresetKind.OneVsOne, "1v1", 36f),
                (RosterPresetKind.TwoVsTwo, "2v2", 36f),
                (RosterPresetKind.ThreeVsThree, "3v3", 36f),
                (RosterPresetKind.FourVsFour, "4v4", 36f),
                (RosterPresetKind.FiveVsFive, "5v5", 36f),
                (RosterPresetKind.SixVsSixMirrored, "6v6", 36f),
                (RosterPresetKind.SixVsSixAsymmetricMirrored, "Asym 6v6", 68f),
                (RosterPresetKind.BotVsBotSpectate, "BvB 2v2", 62f),
                (RosterPresetKind.SixVsSixSpectate, "6v6 Spec", 66f),
            })
            {
                GUI.backgroundColor = scene.SelectedRosterPreset == rp.Item1 ? new Color(0.35f, 0.78f, 0.52f) : Color.white;
                if (GUILayout.Button(rp.Item2, GUILayout.Width(rp.Item3), GUILayout.Height(22f)))
                {
                    scene.ApplyRosterPreset(rp.Item1);
                }
            }
            GUI.backgroundColor = Color.white;
            if (GUILayout.Button("Swap Sides", GUILayout.Width(78f), GUILayout.Height(22f)))
            {
                scene.SwapLobbySides();
            }
            GUILayout.Space(6);
            GUILayout.Label("Seed:", GUILayout.Width(36f));
            GUI.SetNextControlName("LobbySeedInput");
            seedInput = GUILayout.TextField(seedInput, 9, GUILayout.Width(60f));
            if (int.TryParse(seedInput, out int parsedSeed)) scene.SetMatchSeed(parsedSeed);
            if (GUILayout.Button("Rnd", GUILayout.Width(36f), GUILayout.Height(22f)))
            {
                scene.RandomizeMatchSeed();
                seedInput = scene.MatchSeed.ToString();
            }
            GUI.backgroundColor = scene.BotPersonalityVariation ? new Color(0.55f, 0.85f, 1f) : Color.white;
            if (GUILayout.Button(scene.BotPersonalityVariation ? "Pers:Var" : "Pers:Fix", GUILayout.Width(66f), GUILayout.Height(22f)))
            {
                scene.ToggleBotPersonalityVariation();
            }
            GUI.backgroundColor = Color.white;
            GUILayout.EndHorizontal();

            var roster = scene.LobbyRoster;
            if (roster.Count <= 4)
            {
                GUILayout.Space(3);
                GUILayout.BeginHorizontal();
                for (int si = 0; si < roster.Count; si++)
                {
                    MatchRosterSlot sl = roster[si];
                    string tTag = sl.team == LaneTeam.Blue ? "<color=#6bb8ff>B</color>" : "<color=#ff7870>R</color>";
                    string cTag = sl.control == RosterControlKind.Human ? "H" : "Bot";
                    if (GUILayout.Button($"{tTag}:{LaneNames.ShortName(sl.heroId)} ({cTag}) [{BotRoleUtil.ShortLabel(sl.assignedRole)}]", GUILayout.Height(22f)))
                    {
                        if (Event.current.button == 1) scene.ToggleRosterSlotControl(si);
                        else scene.CycleRosterSlotHero(si);
                    }
                }
                GUILayout.EndHorizontal();
            }
            else
            {
                GUILayout.Space(3);
                EnsureStyles();
                lobbyRosterScroll = GUILayout.BeginScrollView(lobbyRosterScroll, GUILayout.Height(156f));
                GUILayout.BeginHorizontal();

                void DrawTeamColumn(LaneTeam teamFilter, string title, string titleHex)
                {
                    GUILayout.BeginVertical("box");
                    GUILayout.Label($"<b><color={titleHex}>{title}</color></b>");
                    for (int si = 0; si < roster.Count; si++)
                    {
                        MatchRosterSlot sl = roster[si];
                        if (sl.team != teamFilter) continue;
                        GUILayout.BeginHorizontal();
                        if (GUILayout.Button(LaneNames.ShortName(sl.heroId), compactBtnStyle, GUILayout.Width(96f), GUILayout.Height(19f)))
                        {
                            scene.CycleRosterSlotHero(si);
                        }
                        if (GUILayout.Button(BotRoleUtil.ShortLabel(sl.assignedRole), compactBtnStyle, GUILayout.Width(68f), GUILayout.Height(19f)))
                        {
                            scene.CycleRosterSlotRole(si);
                        }
                        GUI.backgroundColor = sl.control == RosterControlKind.Human ? new Color(0.45f, 0.85f, 0.55f) : Color.white;
                        if (GUILayout.Button(sl.control == RosterControlKind.Human ? "Human" : "Bot", compactBtnStyle, GUILayout.Width(50f), GUILayout.Height(19f)))
                        {
                            scene.ToggleRosterSlotControl(si);
                        }
                        GUI.backgroundColor = Color.white;
                        string dTag = sl.botDifficulty.ToString().Substring(0, 3);
                        if (GUILayout.Button(dTag, compactBtnStyle, GUILayout.Width(38f), GUILayout.Height(19f)))
                        {
                            scene.CycleRosterSlotDifficulty(si);
                        }
                        string bLbl = sl.brainKind == BotBrainKind.V060 ? "V6" : (sl.brainKind == BotBrainKind.V050 ? "V5" : "V4");
                        if (GUILayout.Button(bLbl, compactBtnStyle, GUILayout.Width(30f), GUILayout.Height(19f)))
                        {
                            scene.CycleRosterSlotBrain(si);
                        }
                        GUILayout.EndHorizontal();
                    }
                    GUILayout.EndVertical();
                }

                DrawTeamColumn(LaneTeam.Blue, "BLUE TEAM", "#6bb8ff");
                DrawTeamColumn(LaneTeam.Red, "RED TEAM", "#ff7870");
                GUILayout.EndHorizontal();
                GUILayout.EndScrollView();
            }
            GUILayout.EndVertical();

            GUILayout.Space(12);
            GUILayout.BeginHorizontal();

            // Practice vs Bot box
            GUILayout.BeginVertical("box", GUILayout.Width(w * 0.34f));
            GUILayout.Label("<b>Solo vs Sparring Bot</b>");
            GUILayout.Label($"Bot Hero: <b>{LaneNames.DisplayName(scene.RemoteOrBotPick)}</b>");
            GUILayout.BeginHorizontal();
            foreach (LaneHeroId id in new[] { LaneHeroId.Ogre, LaneHeroId.Miravel, LaneHeroId.Swordsman })
            {
                if (GUILayout.Button(LaneNames.ShortName(id), GUILayout.Height(23))) scene.SetBotHero(id);
            }
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            foreach (LaneHeroId id in new[] { LaneHeroId.LaserShooter, LaneHeroId.AllPassive, LaneHeroId.BombPlanter })
            {
                if (GUILayout.Button(LaneNames.ShortName(id), GUILayout.Height(23))) scene.SetBotHero(id);
            }
            GUILayout.EndHorizontal();
            GUILayout.Space(6);
            if (GUILayout.Button("Start Lane vs Bot", GUILayout.Height(36))) scene.StartPractice();
            GUILayout.EndVertical();

            // Unity Relay box
            GUILayout.BeginVertical("box", GUILayout.Width(w * 0.34f));
            GUILayout.Label("<b>Online via Unity Relay (Free Room Code)</b>");
            if (string.IsNullOrWhiteSpace(Application.cloudProjectId))
            {
                GUILayout.Label("<color=#ffcf66>Note: Unity Cloud Project ID is unlinked in Project Settings -> Services. Link free project in Editor for Room Codes, or use Direct TCP.</color>");
            }
            if (GUILayout.Button("Host Relay Room", GUILayout.Height(28))) scene.StartHostRelay();
            if (scene.ActiveLink != null && !string.IsNullOrEmpty(scene.ActiveLink.JoinCode))
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label($"Room Code: <size=16><b>{scene.ActiveLink.JoinCode}</b></size>");
                if (GUILayout.Button("Copy", GUILayout.Width(54), GUILayout.Height(24)))
                {
                    GUIUtility.systemCopyBuffer = scene.ActiveLink.JoinCode;
                }
                GUILayout.EndHorizontal();
            }
            GUILayout.BeginHorizontal();
            relayJoinInput = GUILayout.TextField(relayJoinInput, 12, GUILayout.Width(96));
            if (GUILayout.Button("Paste", GUILayout.Width(50), GUILayout.Height(24)))
            {
                relayJoinInput = (GUIUtility.systemCopyBuffer ?? string.Empty).Trim().ToUpperInvariant();
            }
            if (GUILayout.Button("Join Code", GUILayout.Height(24))) scene.JoinRelay(relayJoinInput);
            GUILayout.EndHorizontal();
            if (scene.ActiveLink != null && scene.ActiveLink.IsConnected && !string.IsNullOrEmpty(scene.ActiveLink.JoinCode))
            {
                GUILayout.Label($"Friend picked: <b>{LaneNames.ShortName(scene.RemoteOrBotPick)}</b>");
                if (scene.ActiveLink.IsHost && GUILayout.Button("Launch Online Match!", GUILayout.Height(30)))
                {
                    scene.BeginOnlineHostMatchFromLobby();
                }
            }
            GUILayout.EndVertical();

            // Direct TCP box
            GUILayout.BeginVertical("box");
            GUILayout.Label("<b>Direct TCP Fallback (:47777)</b>");
            if (GUILayout.Button("Host TCP (0.0.0.0:47777)", GUILayout.Height(28))) scene.StartHostTcp("0.0.0.0", 47777);
            GUILayout.BeginHorizontal();
            tcpJoinInput = GUILayout.TextField(tcpJoinInput, 40, GUILayout.Width(155));
            if (GUILayout.Button("Join TCP", GUILayout.Height(24))) scene.JoinTcp(tcpJoinInput);
            GUILayout.EndHorizontal();
            if (scene.ActiveLink != null && scene.ActiveLink.IsHost && scene.ActiveLink.IsConnected)
            {
                GUILayout.Label($"Friend picked: <b>{LaneNames.ShortName(scene.RemoteOrBotPick)}</b>");
                if (GUILayout.Button("Launch TCP Match!", GUILayout.Height(30))) scene.BeginOnlineHostMatchFromLobby();
            }
            GUILayout.EndVertical();

            GUILayout.EndHorizontal();

            GUILayout.Space(8);
            string status = scene.StatusBanner;
            if (!string.IsNullOrEmpty(status))
            {
                GUILayout.Label($"<b>Status:</b> {status}");
            }

            GUILayout.FlexibleSpace();
            GUILayout.BeginHorizontal("box");
            LaneUpdater upd = scene.Updater;
            GUILayout.Label($"<b>Build:</b> {LaneUpdater.BuildVersion}", GUILayout.Width(92));
            int cdRem = upd != null ? upd.GetCooldownRemainingSeconds() : 0;
            bool inErrorCooldown = cdRem > 0 && upd.LastErrorKind != UpdateErrorKind.None;
            GUI.enabled = upd != null && !upd.IsBusy;
            string checkLabel = inErrorCooldown ? $"Wait ({cdRem}s)" : "Check for Updates";
            if (GUILayout.Button(checkLabel, GUILayout.Width(145), GUILayout.Height(24)))
            {
                scene.CheckForUpdates();
            }
            if (upd != null && upd.UpdateAvailable)
            {
                GUI.backgroundColor = new Color(0.35f, 0.85f, 0.48f);
                string sizeTag = upd.LatestSizeBytes > 0 ? $" ({upd.LatestSizeBytes / (1024f * 1024f):0.0} MB)" : string.Empty;
                if (GUILayout.Button($"Update to {upd.LatestTag}{sizeTag}", GUILayout.Width(185), GUILayout.Height(24)))
                {
                    scene.DownloadAndApplyUpdate();
                }
                GUI.backgroundColor = Color.white;
            }
            GUI.enabled = true;
            if (upd != null)
            {
                bool emphasizeFallback = upd.ShowBrowserFallback;
                if (emphasizeFallback) GUI.backgroundColor = new Color(0.95f, 0.78f, 0.35f);
                string browserBtn = emphasizeFallback ? "Open Download Page" : "Releases";
                float browserW = emphasizeFallback ? 148f : 76f;
                if (GUILayout.Button(browserBtn, GUILayout.Width(browserW), GUILayout.Height(24)))
                {
                    scene.OpenReleasesInBrowser();
                }
                GUI.backgroundColor = Color.white;
            }
            if (upd != null && !string.IsNullOrEmpty(upd.Status))
            {
                GUILayout.Label(upd.Status);
            }
            GUILayout.EndHorizontal();

            GUILayout.EndArea();
            }
            finally
            {
                GUI.matrix = prevMatrix;
            }
        }

        private void DrawHeroPickCard(LaneHeroId id, float cardW)
        {
            bool selected = scene.LocalPick == id;
            GUILayout.BeginVertical("box", GUILayout.Width(cardW));
            GUI.backgroundColor = selected ? new Color(0.35f, 0.78f, 0.52f) : Color.white;
            if (GUILayout.Button($"{(selected ? "[SELECTED] " : "")}{LaneNames.DisplayName(id)}", GUILayout.Height(30)))
            {
                scene.SetLocalPick(id);
            }
            GUI.backgroundColor = Color.white;
            GUILayout.Label(LaneNames.RoleSummary(id));
            if (GUILayout.Button("Numbers & Scaling", GUILayout.Height(22)))
            {
                OpenHeroSheet(id);
            }
            GUILayout.EndVertical();
        }

        private void DrawWorldBars(Camera cam, HeroSnap local)
        {
            scene.GetEffectiveVision(out bool revealAll, out LaneTeam viewTeam);
            // Heroes
            for (int i = 0; i < snap.heroes.Count; i++)
            {
                HeroSnap h = snap.heroes[i];
                if (h.phase == LanePhase.Dead) continue;
                bool heroVis = revealAll || h.team == viewTeam || (viewTeam == LaneTeam.Blue ? h.visibleToBlue : h.visibleToRed);
                if (!heroVis || (h.invisible && h.team != viewTeam && !revealAll)) continue;

                Vector3 scr = cam.WorldToScreenPoint(new Vector3(h.x, h.elevation + 2.25f, h.y));
                if (scr.z <= 0f) continue;
                float x = scr.x - 42f;
                float y = Screen.height - scr.y;

                Color fill = h.team == LaneTeam.Blue ? new Color(0.26f, 0.72f, 1f) : new Color(0.95f, 0.34f, 0.30f);
                float hpPct = h.hp / Mathf.Max(1f, h.maxHp);
                DrawBar(new Rect(x, y, 84f, 9f), hpPct, fill);
                if (h.deferredDamageTotal > 1f)
                {
                    // Readable amber segment on tail of HP showing outstanding Ancient Vitality deferred debt
                    float defPct = Mathf.Clamp01(h.deferredDamageTotal / Mathf.Max(1f, h.maxHp));
                    float filledW = Mathf.Clamp01(hpPct) * 84f;
                    float defW = Mathf.Min(filledW, Mathf.Max(3f, defPct * 84f));
                    DrawBox(new Rect(x + filledW - defW, y, defW, 9f), new Color(0.98f, 0.68f, 0.16f, 0.94f));
                }
                if (h.shieldHp > 1f)
                {
                    float shPct = Mathf.Clamp01(h.shieldHp / Mathf.Max(1f, h.maxHp));
                    float barX = x + Mathf.Clamp01(hpPct) * 84f;
                    float shW = Mathf.Min(84f - (barX - x), shPct * 84f);
                    if (shW < 6f)
                    {
                        shW = Mathf.Min(84f, shPct * 84f);
                        barX = x + Mathf.Max(0f, 84f - shW);
                    }
                    DrawBox(new Rect(barX, y, shW, 9f), new Color(0.84f, 0.94f, 1f, 0.95f));
                }
                float labelY = y - 18f;
                if (h.resourceKind == HeroResourceKind.Mana && h.maxMana > 0f)
                {
                    DrawBar(new Rect(x, y + 10f, 84f, 4f), h.mana / Mathf.Max(1f, h.maxMana), new Color(0.24f, 0.62f, 0.98f));
                }

                string tag = $"L{h.level} {LaneNames.ShortName(h.heroId)}";
                if (h.stunTimer > 0f) tag += " [STUN]";
                else if (h.curseTimer > 0f) tag += $" [CURSE x{h.curseStacks}]";
                else if (h.wardTimer > 0f) tag += " [WARD]";
                if (h.laserStacks > 0) tag += $" [LASER x{h.laserStacks}]";
                if (h.heatStacks > 0) tag += $" [HEAT x{h.heatStacks}]";
                if (h.adaptiveScalesStacks > 0) tag += $" [SCALES x{h.adaptiveScalesStacks}]";
                if (h.deferredDamageTotal >= 1f) tag += $" [DEFER {Mathf.RoundToInt(h.deferredDamageTotal)}]";
                if (h.firstStrikeReady) tag += " [1ST]";
                if (h.slipperyBonus > 0.05f) tag += " [SLIP]";
                if (h.miravelDrainAura > 0.05f) tag += " [DRAIN]";
                if (h.grievousTimer > 0f) tag += " [ANTI-HEAL]";
                if (h.shieldHp > 1f) tag += $" [SHIELD {Mathf.RoundToInt(h.shieldHp)}]";
                else if (h.cowardShieldBonus > 1f) tag += $" [COWARD +{Mathf.RoundToInt(h.cowardShieldBonus)}]";
                if (h.heroId == LaneHeroId.AllPassive)
                {
                    if (h.passiveAwakened)
                    {
                        tag += h.passiveAwakenMaintained ? " [AWAKENED]" : $" [AWAKEN {h.passiveAwakenTimer:0.0}s]";
                    }
                    else
                    {
                        tag += $" [Q{h.passiveQStacks} W{h.passiveWStacks} E{h.passiveEStacks}]";
                    }
                }
                if (snap.bombs != null && snap.bombs.Count > 0)
                {
                    int bombCnt = 0;
                    float soonest = float.MaxValue;
                    for (int bi = 0; bi < snap.bombs.Count; bi++)
                    {
                        BombSnap b = snap.bombs[bi];
                        if (!b.dropped && b.carrierHeroId == h.id)
                        {
                            bombCnt++;
                            if (b.timeLeft < soonest) soonest = b.timeLeft;
                        }
                    }
                    if (bombCnt > 0)
                    {
                        tag += $" <color=#ff9848>[BOMB x{bombCnt} ({soonest:0.0}s)]</color>";
                    }
                }

                GUI.Label(new Rect(x - 42f, labelY, 220f, 18f), tag);
            }

            // Illusions & Laser Decoys
            for (int i = 0; i < snap.illusions.Count; i++)
            {
                IllusionSnap ill = snap.illusions[i];
                bool illVis = revealAll || !snap.isStandardMode || ill.team == viewTeam || (viewTeam == LaneTeam.Blue ? ill.visibleToBlue : ill.visibleToRed);
                if (!illVis) continue;
                Vector3 scr = cam.WorldToScreenPoint(new Vector3(ill.x, scene.SampleMapElevation(ill.x, ill.y) + 2.15f, ill.y));
                if (scr.z <= 0f) continue;
                float sy = Screen.height - scr.y;
                DrawBar(new Rect(scr.x - 35f, sy, 70f, 7f), ill.hp / Mathf.Max(1f, ill.maxHp),
                    new Color(0.45f, 0.92f, 1f));
                if (ill.isLaserDecoy)
                {
                    GUI.Label(new Rect(scr.x - 32f, sy - 16f, 72f, 16f), ill.laserStacks > 0 ? $"DECOY L{ill.laserStacks}" : "DECOY");
                }
            }

            // Minions
            for (int i = 0; i < snap.minions.Count; i++)
            {
                MinionSnap m = snap.minions[i];
                bool minionVis = revealAll || m.team == viewTeam || (viewTeam == LaneTeam.Blue ? m.visibleToBlue : m.visibleToRed);
                if (!minionVis) continue;
                Vector3 scr = cam.WorldToScreenPoint(new Vector3(m.x, scene.SampleMapElevation(m.x, m.y) + 1.35f, m.y));
                if (scr.z <= 0f) continue;
                bool hovered = m.id == hoveredId;
                Color col = m.team == LaneTeam.Blue ? new Color(0.32f, 0.70f, 0.95f) : new Color(0.92f, 0.36f, 0.32f);
                float sy = Screen.height - scr.y;
                DrawBar(new Rect(scr.x - 18f, sy, 36f, hovered ? 6f : 4f), m.hp / Mathf.Max(1f, m.maxHp), col);
                if (m.laserStacks > 0)
                {
                    GUI.Label(new Rect(scr.x + 20f, sy - 7f, 42f, 16f), $"L{m.laserStacks}");
                }
            }

            // Jungle Monsters, River Wanderers & Major Objectives (FoW-respecting)
            if (snap.monsters != null)
            {
                for (int i = 0; i < snap.monsters.Count; i++)
                {
                    MonsterSnap mon = snap.monsters[i];
                    if (mon.hp <= 0f) continue;
                    bool monVis = revealAll || !snap.isStandardMode || (viewTeam == LaneTeam.Blue ? mon.visibleToBlue : mon.visibleToRed);
                    if (!monVis) continue;

                    bool isMajor = mon.archetype == MonsterArchetype.MajorSiege || mon.archetype == MonsterArchetype.MajorProsperity;
                    bool isImportant = isMajor || mon.isBuff || mon.archetype == MonsterArchetype.HeavySolo;
                    float yOff = isMajor ? 2.85f : (isImportant ? 1.85f : (mon.isRiverWanderer ? 1.15f : 1.20f));
                    Vector3 scr = cam.WorldToScreenPoint(new Vector3(mon.x, scene.SampleMapElevation(mon.x, mon.y) + yOff, mon.y));
                    if (scr.z <= 0f) continue;

                    float barW = isMajor ? 104f : (isImportant ? 78f : (mon.isRiverWanderer ? 68f : 52f));
                    float barH = isMajor ? 9f : (isImportant ? 7f : 5f);
                    Color fillCol = mon.archetype == MonsterArchetype.MajorSiege
                        ? new Color(1.0f, 0.36f, 0.22f)
                        : (mon.archetype == MonsterArchetype.MajorProsperity
                            ? new Color(0.28f, 0.96f, 0.62f)
                            : (mon.isRiverWanderer
                                ? new Color(0.32f, 0.92f, 1.0f)
                                : (mon.isBuff ? new Color(0.98f, 0.68f, 0.22f) : new Color(0.76f, 0.88f, 0.38f))));
                    float sy = Screen.height - scr.y;
                    float bx = scr.x - barW * 0.5f;
                    DrawBar(new Rect(bx, sy, barW, barH), mon.hp / Mathf.Max(1f, mon.maxHp), fillCol);

                    string lbl = string.Empty;
                    if (mon.archetype == MonsterArchetype.MajorSiege) lbl = $"SIEGE {Mathf.CeilToInt(mon.hp)}/{Mathf.CeilToInt(mon.maxHp)}";
                    else if (mon.archetype == MonsterArchetype.MajorProsperity) lbl = $"PROSPERITY {Mathf.CeilToInt(mon.hp)}/{Mathf.CeilToInt(mon.maxHp)}";
                    else if (mon.isRiverWanderer) lbl = mon.provoked ? "Wanderer [FLEE]" : "Wanderer";
                    else if (isImportant || mon.hp < mon.maxHp * 0.99f) lbl = $"{Mathf.CeilToInt(mon.hp)}/{Mathf.CeilToInt(mon.maxHp)}";
                    if (mon.slamWindup) lbl += " <color=#ffcf44>[SLAM!]</color>";
                    if (!string.IsNullOrEmpty(lbl))
                    {
                        GUI.Label(new Rect(bx - 16f, sy - 17f, barW + 64f, 18f), lbl);
                    }
                }
            }

            // Towers
            for (int i = 0; i < snap.towers.Count; i++)
            {
                TowerSnap t = snap.towers[i];
                if (!t.alive) continue;
                Vector3 scr = cam.WorldToScreenPoint(new Vector3(t.x, scene.SampleMapElevation(t.x, t.y) + (t.structureKind == LaneStructureKind.Core ? 5.1f : 4.1f), t.y));
                if (scr.z <= 0f) continue;
                Color col = t.team == LaneTeam.Blue ? new Color(0.28f, 0.72f, 1f) : new Color(0.96f, 0.34f, 0.28f);
                Rect barR = new Rect(scr.x - 48f, Screen.height - scr.y, 96f, 10f);
                DrawBar(barR, t.hp / Mathf.Max(1f, t.maxHp), col);
                if (t.platesActive && t.maxPlates > 0 && t.platesRemaining > 0)
                {
                    int pipCount = t.maxPlates;
                    for (int p = 1; p < pipCount; p++)
                    {
                        float px = barR.x + (barR.width * p / pipCount);
                        bool intact = (pipCount - p) <= t.platesRemaining;
                        DrawBox(new Rect(px - 0.75f, barR.y, 1.5f, barR.height), intact ? new Color(0.98f, 0.82f, 0.28f, 0.95f) : new Color(0.15f, 0.15f, 0.18f, 0.75f));
                    }
                }
                string plateTag = (t.platesActive && t.platesRemaining > 0) ? $" <color=#ffd258>[{t.platesRemaining}P]</color>" : string.Empty;
                GUI.Label(new Rect(scr.x - 46f, Screen.height - scr.y - 18f, 118f, 18f), $"{Mathf.CeilToInt(t.hp)} HP{plateTag}");
            }
        }

        private void DrawPopups(Camera cam)
        {
            for (int i = 0; i < popups.Count; i++)
            {
                FloatingPopup p = popups[i];
                Vector3 scr = cam.WorldToScreenPoint(p.worldPos);
                if (scr.z <= 0f) continue;
                Color prev = GUI.color;
                Color c = p.color;
                c.a = 1f - (p.age / p.duration);
                GUI.color = c;
                GUI.Label(new Rect(scr.x - 45f, Screen.height - scr.y, 120f, 22f), $"<b>{p.text}</b>");
                GUI.color = prev;
            }
        }

        private void DrawBar(Rect r, float pct, Color fill)
        {
            DrawBox(new Rect(r.x - 1, r.y - 1, r.width + 2, r.height + 2), new Color(0f, 0f, 0f, 0.78f));
            DrawBox(r, new Color(0.18f, 0.20f, 0.22f, 0.9f));
            DrawBox(new Rect(r.x, r.y, r.width * Mathf.Clamp01(pct), r.height), fill);
        }

        private void DrawTopBar(HeroSnap self, HeroSnap enemy, bool camLocked)
        {
            Rect bar = hudLayout.topBar;
            TrackPointer(bar);
            DrawBox(bar, new Color(0.09f, 0.11f, 0.13f, 0.88f));

            GUILayout.BeginArea(new Rect(bar.x + 8, bar.y + 4, bar.width - 16, bar.height - 8));
            GUILayout.BeginHorizontal();
            bool preGame = snap.matchTime < 0f;
            float absT = Mathf.Abs(snap.matchTime);
            int mins = Mathf.FloorToInt(absT / 60f);
            int secs = Mathf.FloorToInt(absT % 60f);
            string clockStr = preGame ? $"-{mins:00}:{secs:00}" : $"{mins:00}:{secs:00}";
            string gateTag = snap.isStandardMode && !snap.baseGatesOpen ? " <color=#ffcf66>[GATES LOCKED]</color>" : string.Empty;

            string kda = self != null ? $"{self.kills}/{self.deaths}/{self.assists} CS:{self.creepScore}" : "";
            string twInfo;
            if (snap.towers.Count <= 2)
            {
                TowerSnap blueT = snap.towers.Count > 0 ? snap.towers[0] : null;
                TowerSnap redT = snap.towers.Count > 1 ? snap.towers[1] : null;
                twInfo = $"Towers B:{(blueT != null && blueT.alive ? Mathf.CeilToInt(blueT.hp).ToString() : "DOWN")} | R:{(redT != null && redT.alive ? Mathf.CeilToInt(redT.hp).ToString() : "DOWN")}";
            }
            else
            {
                int bAlive = 0, bTotal = 0, rAlive = 0, rTotal = 0;
                for (int i = 0; i < snap.towers.Count; i++)
                {
                    if (snap.towers[i].team == LaneTeam.Blue) { bTotal++; if (snap.towers[i].alive) bAlive++; }
                    else { rTotal++; if (snap.towers[i].alive) rAlive++; }
                }
                twInfo = $"Structures B:{bAlive}/{bTotal} | R:{rAlive}/{rTotal}";
            }
            string pingInfo = scene.ActiveLink != null ? $"Ping:{scene.ActiveLink.PingMs}ms" : (scene.IsSpectator ? "Spectator" : "Bot");

            GUILayout.Label($"<b>{clockStr}</b>{gateTag}  Wave {snap.waveNumber} (next {snap.nextWaveIn:0.0}s)  •  {kda}  •  {twInfo}  •  {pingInfo}");
            GUILayout.FlexibleSpace();
            GUI.backgroundColor = ScoreboardOpen ? new Color(0.45f, 0.78f, 1f) : Color.white;
            if (GUILayout.Button("[Tab] Board", GUILayout.Width(84))) ScoreboardOpen = !ScoreboardOpen;
            GUI.backgroundColor = Color.white;
            if (GUILayout.Button("[F9] Debug", GUILayout.Width(82)))
            {
                DebugBarOpen = !DebugBarOpen;
                scene.RefreshWorldDiagnosticsVisual();
            }
            string camBtn = scene.IsSpectator
                ? (scene.SpectatorFollowLocked ? "Follow:ON" : "Follow:OFF")
                : $"[{KeyLabel(ControlCommand.ToggleCameraLock)}] {(camLocked ? "Cam:Locked" : "Cam:Free")}";
            if (GUILayout.Button(camBtn, GUILayout.Width(108)))
            {
                if (scene.IsSpectator) scene.ToggleSpectatorFollow();
                else scene.ToggleCameraLock();
            }
            if (GUILayout.Button($"[{KeyLabel(ControlCommand.ToggleHeroSheet)}] Scaling", GUILayout.Width(90)))
            {
                if (HeroSheetOpen) HeroSheetOpen = false;
                else OpenHeroSheet(self != null ? self.heroId : scene.LocalPick);
            }
            if (GUILayout.Button("Compendium", GUILayout.Width(94)))
            {
                if (ItemCompendiumOpen)
                {
                    ItemCompendiumOpen = false;
                    scene.AbilityPreview?.Deactivate();
                }
                else
                {
                    OpenItemCompendium(selectedCompendiumItemId);
                }
            }
            if (GUILayout.Button($"[{KeyLabel(ControlCommand.ToggleShop)}] Shop", GUILayout.Width(80)))
            {
                ShopOpen = !ShopOpen;
                if (ShopOpen)
                {
                    ItemCompendiumOpen = false;
                    HeroSheetOpen = false;
                }
            }
            if (GUILayout.Button($"[{KeyLabel(ControlCommand.ToggleSettings)}] Settings", GUILayout.Width(98)))
            {
                if (SettingsOpen) SettingsOpen = false;
                else OpenSettings();
            }
            if (GUILayout.Button($"[{KeyLabel(ControlCommand.ToggleHelp)}] Help", GUILayout.Width(80))) ShowHelp = !ShowHelp;
            if (GUILayout.Button("Lobby", GUILayout.Width(64))) scene.ReturnToLobby();
            GUILayout.EndHorizontal();
            GUILayout.EndArea();
        }

        private void DrawCenterBanners(HeroSnap self)
        {
            EnsureStyles();
            float bannerY = hudLayout.topBar.yMax + 6f;

            if (snap.isStandardMode && hudLayout.blessingsStrip.height > 0f)
            {
                Rect bStrip = hudLayout.blessingsStrip;
                TrackPointer(bStrip);
                DrawBox(bStrip, new Color(0.07f, 0.10f, 0.14f, 0.90f));
                string bTxt = FormatTeamBlessingNames(snap.blueProsperityBlessings, snap.blueSiegeBlessingId, snap.blueSiegeBuffTimer);
                string rTxt = FormatTeamBlessingNames(snap.redProsperityBlessings, snap.redSiegeBlessingId, snap.redSiegeBuffTimer);
                string upTxt = string.Empty;
                if (snap.majorObjectives != null)
                {
                    for (int i = 0; i < snap.majorObjectives.Count; i++)
                    {
                        MajorObjectiveSnap mo = snap.majorObjectives[i];
                        if (mo.upcomingBlessingId > 0 && !string.IsNullOrEmpty(mo.upcomingBlessingName))
                        {
                            string col = mo.kind == MajorObjectiveKind.Siege ? "#ff9c52" : "#7ef2aa";
                            upTxt += $"  <color={col}>Next {(mo.kind == MajorObjectiveKind.Siege ? "Siege" : "Pros")}:</color> {mo.upcomingBlessingName}";
                        }
                    }
                }
                string stripMarkup =
                    $"<color=#6bb8ff><b>B:</b></color> {(string.IsNullOrEmpty(bTxt) ? "-" : bTxt)}  •  " +
                    $"<color=#ff7870><b>R:</b></color> {(string.IsNullOrEmpty(rTxt) ? "-" : rTxt)}{upTxt}";
                GUI.Label(new Rect(bStrip.x + 8f, bStrip.y + 2f, bStrip.width - 16f, 18f), stripMarkup, compactRowLabelStyle);
                if (Event.current.type == EventType.Repaint && bStrip.Contains(Event.current.mousePosition))
                {
                    SetHoverTooltip(BuildBlessingsHoverTooltip(snap), new Vector2(bStrip.x * hudLayout.uiScale, bStrip.y * hudLayout.uiScale), bStrip.size);
                }
                bannerY = Mathf.Max(bannerY, bStrip.yMax + 4f);
            }

            if (snap.isStandardMode && snap.majorObjectives != null && snap.majorObjectives.Count > 0 && !snap.gameOver)
            {
                Rect strip = hudLayout.objectiveStrip.width > 100f
                    ? hudLayout.objectiveStrip
                    : new Rect((hudLayout.uiW - 600f) * 0.5f, bannerY, 600f, 22f);
                DrawBox(strip, new Color(0.08f, 0.11f, 0.14f, 0.88f));
                string oTxt = string.Empty;
                MajorObjectiveSnap activeCap = null;
                for (int i = 0; i < snap.majorObjectives.Count; i++)
                {
                    MajorObjectiveSnap mo = snap.majorObjectives[i];
                    string nm = mo.kind == MajorObjectiveKind.Siege ? "Siege" : "Prosperity";
                    scene.GetEffectiveVision(out bool revealPitAll, out LaneTeam viewPitTeam);
                    bool pitVis = revealPitAll || !snap.isStandardMode ||
                        (viewPitTeam == LaneTeam.Blue ? mo.pitVisibleToBlue : mo.pitVisibleToRed);
                    string blessHint = mo.upcomingBlessingId > 0 && !string.IsNullOrEmpty(mo.upcomingBlessingName)
                        ? $" [{mo.upcomingBlessingName}]"
                        : string.Empty;
                    if (mo.phase == MajorObjectivePhase.Alive)
                        oTxt += pitVis
                            ? $"<color=#ffe066>{nm}: ALIVE ({Mathf.CeilToInt(mo.monsterHp)} HP){blessHint}</color>   "
                            : $"<color=#ffe066>{nm}: ALIVE{blessHint}</color>   ";
                    else if (mo.phase == MajorObjectivePhase.Capturing)
                    {
                        activeCap = mo;
                        oTxt += $"<color=#ff9c52>{nm}: CAPTURING{blessHint}</color>   ";
                    }
                    else if (mo.phase == MajorObjectivePhase.Respawning)
                    {
                        float rem = Mathf.Max(0f, mo.respawnTimer);
                        oTxt += $"{nm}: {Mathf.FloorToInt(rem / 60f):00}:{Mathf.FloorToInt(rem % 60f):00}{blessHint}   ";
                    }
                    else
                    {
                        float openAt = mo.kind == MajorObjectiveKind.Siege ? scene.ActiveTuning.siegeInitialSpawnTime : scene.ActiveTuning.prosperityInitialSpawnTime;
                        float rem = Mathf.Max(0f, openAt - Mathf.Max(0f, snap.matchTime));
                        oTxt += $"{nm}: {Mathf.FloorToInt(rem / 60f):00}:{Mathf.FloorToInt(rem % 60f):00}{blessHint}   ";
                    }
                }
                if (snap.blueSiegeBuffTimer > 0f) oTxt += $"<color=#5ec4ff>Blue Siege {snap.blueSiegeBuffTimer:0}s</color> ";
                if (snap.redSiegeBuffTimer > 0f) oTxt += $"<color=#ff6e66>Red Siege {snap.redSiegeBuffTimer:0}s</color>";
                GUI.Label(new Rect(strip.x + 8f, strip.y + 2f, strip.width - 16f, 18f), oTxt, compactRowLabelStyle);
                bannerY = Mathf.Max(bannerY, strip.yMax + 4f);

                if (activeCap != null)
                {
                    Rect capRect = hudLayout.captureBar.width > 100f
                        ? hudLayout.captureBar
                        : new Rect((hudLayout.uiW - 440f) * 0.5f, bannerY, 440f, 28f);
                    DrawBox(capRect, new Color(0.10f, 0.12f, 0.15f, 0.94f));
                    float mag = Mathf.Clamp01(Mathf.Abs(activeCap.captureProgress));
                    Color barCol = activeCap.contested
                        ? new Color(1f, 0.85f, 0.25f, 0.9f)
                        : (activeCap.captureProgress >= 0f ? new Color(0.25f, 0.65f, 1f, 0.9f) : new Color(0.95f, 0.30f, 0.28f, 0.9f));
                    DrawBox(new Rect(capRect.x + 6f, capRect.y + 20f, (capRect.width - 12f) * mag, 5f), barCol);
                    string holder = activeCap.contested ? "CONTESTED (FROZEN)"
                        : (activeCap.controllingTeam == 0 ? $"BLUE {Mathf.RoundToInt(mag * 100f)}% (Secure {Mathf.RoundToInt(activeCap.secureProgress * 100f)}%)"
                        : (activeCap.controllingTeam == 1 ? $"RED {Mathf.RoundToInt(mag * 100f)}% (Secure {Mathf.RoundToInt(activeCap.secureProgress * 100f)}%)"
                        : $"UNOCCUPIED ({Mathf.RoundToInt(mag * 100f)}%)"));
                    string capNm = activeCap.kind == MajorObjectiveKind.Siege ? "SIEGE" : "PROSPERITY";
                    GUI.Label(new Rect(capRect.x + 8f, capRect.y + 2f, capRect.width - 16f, 18f), $"<b>{capNm}: {holder}</b>");
                    bannerY = Mathf.Max(bannerY, capRect.yMax + 4f);
                }
            }

            if (scene.IsSpectator && hudLayout.spectatorBar.height > 0f)
            {
                bannerY = Mathf.Max(bannerY, hudLayout.spectatorBar.yMax + 4f);
            }
            if (DebugBarOpen && hudLayout.debugBar.height > 0f)
            {
                bannerY = Mathf.Max(bannerY, hudLayout.debugBar.yMax + 4f);
            }

            if (!string.IsNullOrEmpty(snap.banner))
            {
                float bW = Mathf.Min(540f, hudLayout.uiW - 40f);
                var r = new Rect((hudLayout.uiW - bW) * 0.5f, bannerY, bW, 34f);
                DrawBox(r, new Color(0.12f, 0.10f, 0.14f, 0.88f));
                GUI.Label(new Rect(r.x + 12f, r.y + 6f, r.width - 24f, 24f), $"<b><size=15>{snap.banner}</size></b>");
                bannerY = r.yMax + 4f;
            }

            if (self != null && self.heroId == LaneHeroId.Ogre && self.phase == LanePhase.Channeling && self.activeSlot == LaneAbilitySlot.R && !snap.gameOver)
            {
                string qKey = KeyLabel(ControlCommand.CastQ);
                string wKey = KeyLabel(ControlCommand.CastW);
                float cw = Mathf.Min(560f, hudLayout.uiW - 40f);
                var cr = new Rect((hudLayout.uiW - cw) * 0.5f, bannerY, cw, 46f);
                DrawBox(cr, new Color(0.16f, 0.12f, 0.05f, 0.94f));
                string slots = string.Empty;
                for (int i = 0; i < tuning.ogreRMaxStrikes; i++)
                {
                    if (i > 0) slots += "  ";
                    if (self.rQueue != null && i < self.rQueue.Count)
                    {
                        slots += self.rQueue[i].slot == (int)LaneAbilitySlot.Q ? $"[{qKey}]" : $"[{wKey}]";
                    }
                    else
                    {
                        slots += "[ - ]";
                    }
                }
                GUI.Label(new Rect(cr.x + 12f, cr.y + 4f, cr.width - 24f, 20f),
                    $"<b><color=#ffcf44>RAMPAGE CHANNEL ({self.phaseTimer:0.0}s) — Press [{qKey}] or [{wKey}] at cursor to queue strikes!</color></b>");
                GUI.Label(new Rect(cr.x + 12f, cr.y + 23f, cr.width - 24f, 20f),
                    $"<color=#fff2c2>Queued ({self.rComboCount}/{tuning.ogreRMaxStrikes}):  <b>{slots}</b></color>");
                bannerY = cr.yMax + 4f;
            }

            if (self != null && self.phase == LanePhase.Recalling && !snap.gameOver)
            {
                var rr = new Rect((hudLayout.uiW - 320f) * 0.5f, bannerY + 4f, 320f, 36f);
                DrawBox(rr, new Color(0.08f, 0.14f, 0.22f, 0.94f));
                DrawBar(new Rect(rr.x + 12f, rr.y + 22f, rr.width - 24f, 8f), self.recallProgress, new Color(0.32f, 0.82f, 1f));
                GUI.Label(new Rect(rr.x + 12f, rr.y + 2f, rr.width - 24f, 18f),
                    $"<b><color=#8ce0ff>RECALLING TO FOUNTAIN ({self.phaseTimer:0.0}s)</color></b>");
            }

            if (snap.gameOver)
            {
                var win = new Rect((hudLayout.uiW - 360f) * 0.5f, (hudLayout.uiH - 150f) * 0.42f, 360f, 150f);
                TrackPointer(win);
                DrawBox(win, new Color(0.10f, 0.12f, 0.14f, 0.96f));
                GUILayout.BeginArea(new Rect(win.x + 16, win.y + 14, win.width - 32, win.height - 28));
                string title = scene.IsSpectator
                    ? (snap.winnerTeam == (int)LaneTeam.Blue ? "BLUE TEAM WINS!" : "RED TEAM WINS!")
                    : (snap.winnerTeam == (int)localTeam ? "VICTORY!" : "DEFEAT");
                GUILayout.Label($"<b><size=20>{title}</size></b>");
                GUILayout.Label(snap.banner);
                GUILayout.Space(12);
                GUILayout.BeginHorizontal();
                if (scene.IsHostOrPractice && GUILayout.Button("Rematch", GUILayout.Height(34))) scene.Rematch();
                if (GUILayout.Button("Return to Lobby", GUILayout.Height(34))) scene.ReturnToLobby();
                GUILayout.EndHorizontal();
                GUILayout.EndArea();
            }
        }

        private void DrawBottomDock(HeroSnap h, bool readOnly = false)
        {
            Rect dock = hudLayout.bottomDock.width > 100f
                ? hudLayout.bottomDock
                : new Rect(10f, hudLayout.uiH - 176f, Mathf.Min(980f, hudLayout.uiW - 270f), 166f);
            TrackPointer(dock);
            DrawBox(dock, new Color(0.09f, 0.11f, 0.13f, 0.92f));

            float innerW = dock.width - 20f;
            float leftColW = Mathf.Clamp(innerW * 0.30f, 250f, 286f);
            float rightColW = Mathf.Clamp(innerW * 0.27f, 224f, 260f);

            GUILayout.BeginArea(new Rect(dock.x + 10, dock.y + 8, innerW, dock.height - 16));
            GUILayout.BeginHorizontal();

            // Left: Separated Conventional Stats vs Scaling Attributes
            GUILayout.BeginVertical(GUILayout.Width(leftColW));
            GUILayout.Label($"<b>{LaneNames.DisplayName(h.heroId)}</b> Lvl {h.level}  ({Mathf.RoundToInt(h.xp)}/{Mathf.RoundToInt(h.xpToNext)} XP)");
            string regenCol = h.netRegenRate < -0.05f ? "#ff7b7b" : "#9effbe";
            GUILayout.Label($"HP {Mathf.CeilToInt(h.hp)}/{Mathf.RoundToInt(h.maxHp)} <color={regenCol}>({h.netRegenRate:+0.0;-0.0;+0.0}/s)</color>" +
                            (h.phase == LanePhase.Dead ? $" <color=#ff8888>RESPAWN {h.respawnTimer:0.0}s</color>" : ""));
            if (h.resourceKind == HeroResourceKind.Mana && h.maxMana > 0f)
            {
                string rcrTag = h.rcrPct > 0.005f ? $"  <color=#8cd8ff>RCR -{h.rcrPct * 100f:0}%</color>" : "";
                GUILayout.Label($"<color=#4da6ff>Mana {Mathf.FloorToInt(h.mana)}/{Mathf.RoundToInt(h.maxMana)} ({h.netManaRegen:+0.0;-0.0;+0.0}/s)</color>{rcrTag}");
            }
            GUILayout.Label($"AD:{h.attackDamage:0}  AS:{h.attackSpeed:0.00}x  AH:{h.abilityHaste:0} (-{h.cooldownReduction * 100f:0}% CD)  MS:{h.moveSpeed:0.00}");
            GUILayout.Label($"Arm:{h.armor:0}  MR:{h.magicResist:0}  HPwr:{h.healPower * 100f:0}%");
            GUILayout.Label($"<color=#9ad8ff>Scalars (0 free): STR {h.strength:0} • AGI {h.agility:0} • INT {h.intelligence:0}</color>");
            if (h.heroId == LaneHeroId.Ogre)
            {
                GUILayout.Label($"<color=#ffd070>Ogre: Wind {h.ogreWindupSpeed:0.00}x (AGI) • Rec {h.ogreRecoverSpeed:0.00}x (AS)</color>");
            }
            else if (h.heroId == LaneHeroId.Swordsman && (h.swordStacks != 0 || h.swordMarkedTargetId > 0))
            {
                GUILayout.Label($"<color=#ffd070>W Resist: {(h.swordResistDelta >= 0 ? "+" : "")}{h.swordResistDelta:0}  R Mark: {(h.swordMarkedTargetId > 0 ? "READY" : "-")}</color>");
            }
            else if (h.heroId == LaneHeroId.AllPassive)
            {
                if (h.passiveAwakened)
                {
                    string awTxt = h.passiveAwakenMaintained
                        ? $"AWAKENED (HOLD — {h.lifesteal * 100f:0}% LS, {h.tenacity * 100f:0}% Ten)"
                        : $"AWAKENED: {h.passiveAwakenTimer:0.0}s / {h.passiveAwakenMaxDuration:0.0}s (+50% Buffs)";
                    GUILayout.Label($"<color=#ffe066><b>{awTxt}</b></color>");
                }
                else
                {
                    int activeBuffs = (h.passiveQBuffTimer > 0f ? 1 : 0) + (h.passiveWBuffTimer > 0f ? 1 : 0) +
                                      (h.passiveEBuffTimer > 0f ? 1 : 0) + (h.passiveRBuffTimer > 0f ? 1 : 0);
                    GUILayout.Label($"<color=#b6d8ff>Momentum: {activeBuffs}/4 buffs active → Awakening</color>");
                }
            }
            else if (h.heroId == LaneHeroId.BombPlanter)
            {
                string wallCdTag = h.bombWLastWallCd > 0.05f ? $" • WallCD {h.bombWLastWallCd:0.0}s" : "";
                string wInfo = h.bombWActive
                    ? $"<color=#ffcf5c>W WINDOW {h.bombWTimeLeft:0.0}s ({KeyLabel(ControlCommand.CastW)} return)</color>"
                    : (h.bombWCanJump ? $"<color=#5cf2d6>WALL HOP READY ({KeyLabel(ControlCommand.CastW)} Free)</color>" : $"Bombs:{h.activeOwnedBombCount} • ItemHP:+{h.itemBonusHp:0}{wallCdTag}");
                GUILayout.Label(wInfo);
            }
            GUILayout.EndVertical();

            // Center: Ability Slots Q/W/E/R (respecting bound keys & hero control profile)
            HeroControlProfile activeProfile = HeroControlCatalog.ForHero(h.heroId);
            string qLbl = KeyLabel(ControlCommand.CastQ);
            string wLbl = KeyLabel(ControlCommand.CastW);
            string eLbl = KeyLabel(ControlCommand.CastE);
            string rLbl = KeyLabel(ControlCommand.CastR);
            GUILayout.BeginVertical();
            if (h.heroId == LaneHeroId.Ogre && h.phase == LanePhase.Channeling && h.activeSlot == LaneAbilitySlot.R)
            {
                GUILayout.Label($"<b><color=#ffcf44>{rLbl} CHANNEL: Press {qLbl} or {wLbl} at cursor ({h.rComboCount}/{tuning.ogreRMaxStrikes})</color></b>");
            }
            else if (h.heroId == LaneHeroId.AllPassive && h.passiveAwakened)
            {
                string st = h.passiveAwakenMaintained
                    ? "<b><color=#ffe45e>AWAKENED STATE: ALL 4 PASSIVES OVERLAP (PAUSED — +50% STRENGTH)</color></b>"
                    : $"<b><color=#ffae42>AWAKENED COUNTDOWN: {h.passiveAwakenTimer:0.0}s / {h.passiveAwakenMaxDuration:0.0}s (+50% STRENGTH)</color></b>";
                GUILayout.Label(st);
            }
            LaneTuning activeT = scene.ActiveTuning;
            GUILayout.BeginHorizontal();
            DrawAbilitySlot(h, LaneAbilitySlot.Q, qLbl, h.rankQ, h.cdQ, h.maxCdQ, LaneRulesetPresets.MaxAllowedAbilityRank(LaneAbilitySlot.Q, h.level, activeT), readOnly);
            DrawAbilitySlot(h, LaneAbilitySlot.W, wLbl, h.rankW, h.cdW, h.maxCdW, LaneRulesetPresets.MaxAllowedAbilityRank(LaneAbilitySlot.W, h.level, activeT), readOnly);
            DrawAbilitySlot(h, LaneAbilitySlot.E, eLbl, h.rankE, h.cdE, h.maxCdE, LaneRulesetPresets.MaxAllowedAbilityRank(LaneAbilitySlot.E, h.level, activeT), readOnly);
            int maxR = LaneRulesetPresets.MaxAllowedAbilityRank(LaneAbilitySlot.R, h.level, activeT);
            DrawAbilitySlot(h, LaneAbilitySlot.R, rLbl, h.rankR, h.cdR, h.maxCdR, maxR, readOnly);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (h.skillPoints > 0)
            {
                GUILayout.Label($"<color=#78ff9e><b>{h.skillPoints} Skill Point(s) — Ctrl+{qLbl}/{wLbl}/{eLbl}/{rLbl} or +</b></color>");
            }
            else if (!activeProfile.SupportsBasicAttack)
            {
                GUILayout.Label($"<color=#ffd088>No Basic Attacks • [{KeyLabel(ControlCommand.Stop)}] Stop</color>");
            }
            GUILayout.FlexibleSpace();
            GUI.enabled = !readOnly && h.phase == LanePhase.Idle;
            if (GUILayout.Button($"[{KeyLabel(ControlCommand.Recall)}] Recall", GUILayout.Width(94f), GUILayout.Height(20f)))
            {
                scene.SendLocalRecall();
            }
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();

            // Right: Gold, Starter Slot, Shared Wards & 6 Regular Slots
            bool stdMode = snap != null && snap.isStandardMode;
            float tileW = Mathf.Floor((rightColW - 10f) / 3f);
            GUILayout.BeginVertical(GUILayout.Width(rightColW));
            GUILayout.BeginHorizontal();
            GUILayout.Label($"<b>Gold: <color=#ffdf5c>{h.gold}g</color></b>", GUILayout.Width(96f));
            GUI.enabled = !readOnly;
            if (GUILayout.Button($"[5]Obs:{h.wardCharges}", GUILayout.Width(72f), GUILayout.Height(20f)))
            {
                scene.IssueLocalOrder(new LaneOrder { team = localTeam, kind = LaneOrderKind.PlaceObserverWard, point = new Vector2(h.x, h.y) });
            }
            if (GUILayout.Button("[6]Sen", GUILayout.Width(64f), GUILayout.Height(20f)))
            {
                scene.IssueLocalOrder(new LaneOrder { team = localTeam, kind = LaneOrderKind.PlaceSentryWard, point = new Vector2(h.x, h.y) });
            }
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            if (h.starterItemId > 0 && LaneItems.TryGet(h.starterItemId, out LaneItemDef sDef, stdMode))
            {
                string stMeta = h.lanternCharges > 0 ? $" ({h.lanternCharges}c)" : (h.hatchetMomentumStacks > 0 ? $" (x{h.hatchetMomentumStacks})" : "");
                GUILayout.Label($"<color=#ffcf68>Starter:</color> {sDef.Name}{stMeta}", sheetSectionStyle);
            }
            else if (h.vitalityBuffTimer > 0f || h.wandererBuffTimer > 0f || h.trailblazerTimer > 0f)
            {
                string bTxt = h.vitalityBuffTimer > 0f ? $"Vit {h.vitalityBuffTimer:0}s " : "";
                if (h.wandererBuffTimer > 0f) bTxt += $"Wan {h.wandererBuffTimer:0}s ";
                if (h.trailblazerTimer > 0f) bTxt += $"Trl {h.trailblazerTimer:0}s";
                GUILayout.Label($"<color=#8dff9e>{bTxt.Trim()}</color>", sheetSectionStyle);
            }
            bool canShopNow = h.phase == LanePhase.Dead || h.inFountain;
            for (int row = 0; row < 2; row++)
            {
                GUILayout.BeginHorizontal();
                for (int col = 0; col < 3; col++)
                {
                    int idx = row * 3 + col;
                    int id = h.items[idx];
                    LaneItemDef def = default;
                    bool hasItem = id > 0 && LaneItems.TryGet(id, out def, stdMode);
                    if (hasItem)
                    {
                        GUILayout.Box(GUIContent.none, sheetFactPillStyle, GUILayout.Width(tileW), GUILayout.Height(34f));
                        Rect boxR = GUILayoutUtility.GetLastRect();
                        GUI.DrawTexture(new Rect(boxR.x + 2f, boxR.y + 5f, 24f, 24f), LaneItemIcons.GetIcon(def.Id), ScaleMode.ScaleToFit);
                        string shortLbl = def.Name.Length > 11 ? def.Name.Substring(0, 10) + "…" : def.Name;
                        GUI.Label(new Rect(boxR.x + 27f, boxR.y + 3f, boxR.width - 29f, 28f), $"<b>{shortLbl}</b>", sheetSectionStyle);
                        if (Event.current.type == EventType.Repaint && boxR.Contains(Event.current.mousePosition))
                        {
                            SetHoverTooltip(LaneHeroSheet.BuildItemTooltip(def, canShopNow), GUIUtility.GUIToScreenPoint(boxR.position), boxR.size);
                        }
                    }
                    else
                    {
                        GUILayout.Box("-", GUILayout.Width(tileW), GUILayout.Height(34f));
                    }
                }
                GUILayout.EndHorizontal();
            }
            GUILayout.EndVertical();

            GUILayout.EndHorizontal();
            GUILayout.EndArea();
        }

        private void DrawAbilitySlot(HeroSnap h, LaneAbilitySlot slot, string key, int rank, float cd, float maxCd, int maxRank, bool readOnly = false)
        {
            float manaCost = slot == LaneAbilitySlot.Q ? h.costQ
                : (slot == LaneAbilitySlot.W ? h.costW
                : (slot == LaneAbilitySlot.E ? h.costE : h.costR));
            bool isContinuous = slot == LaneAbilitySlot.R && h.costModeR == ResourceCostMode.ContinuousPerSecond;
            float requiredMana = isContinuous ? Mathf.Max(1f, manaCost * tuning.miravelRMinStartFraction) : manaCost;
            bool usesMana = h.resourceKind == HeroResourceKind.Mana && manaCost > 0.01f;
            bool noMana = usesMana && rank > 0 && (h.mana + 0.0001f < requiredMana);

            GUI.color = noMana ? new Color(0.75f, 0.80f, 0.90f, 0.90f) : Color.white;
            GUILayout.BeginVertical("box", GUILayout.Width(90f), GUILayout.Height(106f));
            GUI.color = Color.white;
            GUILayout.Label($"<b>[{key}]</b> {(rank > 0 ? $"R{rank}" : "Lock")}");
            bool isPassiveSlot = (h.heroId == LaneHeroId.Miravel && slot == LaneAbilitySlot.Q) ||
                                 (h.heroId == LaneHeroId.Swordsman && (slot == LaneAbilitySlot.W || slot == LaneAbilitySlot.E)) ||
                                 (h.heroId == LaneHeroId.AllPassive);
            if (isPassiveSlot)
            {
                if (h.heroId == LaneHeroId.AllPassive)
                {
                    if (rank <= 0)
                    {
                        GUILayout.Label("<color=#9aa8b8>LOCKED</color>");
                    }
                    else if (slot == LaneAbilitySlot.Q)
                    {
                        GUILayout.Label($"<color=#ffe066>St {h.passiveQStacks}/{tuning.allPassiveQThreshold}</color>");
                        GUILayout.Label(h.passiveQBuffTimer > 0.05f
                            ? $"<color=#80ff9f>{(h.passiveAwakened ? "AMP " : "")}{h.passiveQBuffTimer:0.0}s</color>"
                            : "<color=#9de0ff>PASSIVE</color>");
                    }
                    else if (slot == LaneAbilitySlot.W)
                    {
                        GUILayout.Label($"<color=#ff9e66>St {h.passiveWStacks}/{tuning.allPassiveWThreshold}</color>");
                        GUILayout.Label(h.passiveWBuffTimer > 0.05f
                            ? $"<color=#80ff9f>{(h.passiveAwakened ? "AMP " : "")}{h.passiveWBuffTimer:0.0}s</color>"
                            : "<color=#9de0ff>PASSIVE</color>");
                    }
                    else if (slot == LaneAbilitySlot.E)
                    {
                        GUILayout.Label($"<color=#78e2a0>St {h.passiveEStacks}/{tuning.allPassiveEThreshold} ({h.passiveEStationaryProgress:0.0}s)</color>");
                        GUILayout.Label(h.passiveEBuffTimer > 0.05f
                            ? $"<color=#80ff9f>{(h.passiveAwakened ? "AMP " : "")}{h.passiveEBuffTimer:0.0}s</color>"
                            : "<color=#9de0ff>PASSIVE</color>");
                    }
                    else
                    {
                        GUILayout.Label("<color=#ffbd59>Takedown</color>");
                        GUILayout.Label(h.passiveRBuffTimer > 0.05f
                            ? $"<color=#80ff9f>{(h.passiveAwakened ? "AMP " : "")}{h.passiveRBuffTimer:0.0}s</color>"
                            : "<color=#9de0ff>PASSIVE</color>");
                    }
                }
                else
                {
                    GUILayout.Label("<color=#9de0ff>PASSIVE</color>");
                }
            }
            else if (rank <= 0)
            {
                GUILayout.Label("-");
            }
            else if (cd > 0.05f)
            {
                GUILayout.Label($"<color=#ff9070><b>{cd:0.0}s</b></color>");
            }
            else if (h.heroId == LaneHeroId.BombPlanter && slot == LaneAbilitySlot.W && h.bombWLastWallCd > 0.05f && !h.bombWActive)
            {
                GUILayout.Label($"<color=#ffc868><b>Wall {h.bombWLastWallCd:0.0}s</b></color>");
            }
            else if (noMana)
            {
                GUILayout.Label("<color=#ff7878><b>NO MANA</b></color>");
            }
            else
            {
                GUILayout.Label("<color=#80ff9f>READY</color>");
            }
            if (usesMana && !isPassiveSlot)
            {
                string costCol = noMana ? "#ff8282" : "#62c6ff";
                string costStr = isContinuous ? $"{manaCost:0}/s" : $"{manaCost:0}M";
                GUILayout.Label($"<color={costCol}><b>{costStr}</b></color>");
            }
            else if (h.heroId == LaneHeroId.BombPlanter && slot == LaneAbilitySlot.W)
            {
                GUILayout.Label(h.bombWActive ? "<color=#5cf2d6><b>RETURN</b></color>" : "<color=#7dffb3><b>FREE</b></color>");
            }

            bool canLevel = !readOnly && h.skillPoints > 0 && rank < maxRank;
            if (canLevel && GUILayout.Button("+", GUILayout.Height(20f)))
            {
                scene.SendLocalAbilityLevelUp(slot);
            }
            GUILayout.EndVertical();

            Rect slotRect = GUILayoutUtility.GetLastRect();
            if (Event.current.type == EventType.Repaint && slotRect.Contains(Event.current.mousePosition))
            {
                LaneHeroSheet.AbilityCardData card = LaneHeroSheet.BuildAbilityTooltip(h.heroId, slot, scene.ActiveTuning, h);
                if (card != null)
                {
                    SetHoverTooltip(FormatAbilityTooltip(card), GUIUtility.GUIToScreenPoint(slotRect.position), slotRect.size);
                }
            }
        }

        private void DrawTimingCheckOverlay(HeroSnap self)
        {
            TimingCheckSnap active = null;
            if (snap != null && snap.timingChecks != null)
            {
                for (int i = 0; i < snap.timingChecks.Count; i++)
                {
                    if (snap.timingChecks[i].actorHeroId == self.id)
                    {
                        active = snap.timingChecks[i];
                        break;
                    }
                }
            }

            if (active == null && timingFlashTimer <= 0f) return;

            Rect panel = hudLayout.timingOverlay.width > 100f
                ? hudLayout.timingOverlay
                : new Rect((hudLayout.uiW - 340f) * 0.5f, hudLayout.uiH - 270f, 340f, 50f);
            float w = panel.width;
            DrawBox(panel, new Color(0.06f, 0.08f, 0.11f, 0.92f));
            // High-contrast geometric border (accessible without color alone)
            DrawBox(new Rect(panel.x, panel.y, panel.width, 2f), Color.white);
            DrawBox(new Rect(panel.x, panel.yMax - 2f, panel.width, 2f), Color.white);

            string checkKey = KeyLabel(ControlCommand.TimingCheck);
            if (active == null)
            {
                string col = timingFlashSuccess ? "#80ff9f" : "#ff8282";
                string sym = timingFlashSuccess ? "✓" : "✕";
                GUI.Label(new Rect(panel.x + 12f, panel.y + 13f, w - 24f, 24f),
                    $"<b><size=14><color={col}>{sym} {timingFlashText}</color></size></b>");
                return;
            }

            string prompt = active.kind == TimingCheckKind.PlanterBarricade
                ? $"BARRICADE [{checkKey}] (Streak {active.streakCount})"
                : $"VAULT BARRICADE [{checkKey}]";
            GUI.Label(new Rect(panel.x + 10f, panel.y + 4f, w - 20f, 18f), $"<b><color=#fff2b0>{prompt}</color></b>");

            var track = new Rect(panel.x + 14f, panel.y + 25f, w - 28f, 14f);
            DrawBox(track, new Color(0.16f, 0.19f, 0.24f, 0.96f));

            float swX = track.x + track.width * active.sweetStart;
            float swW = Mathf.Max(8f, track.width * (active.sweetEnd - active.sweetStart));
            var sweetR = new Rect(swX, track.y - 2f, swW, track.height + 4f);
            DrawBox(sweetR, new Color(0.28f, 0.88f, 0.52f, 0.85f));
            // Distinct white vertical gate markers on sweet zone boundaries
            DrawBox(new Rect(sweetR.x, sweetR.y - 1f, 2f, sweetR.height + 2f), Color.white);
            DrawBox(new Rect(sweetR.xMax - 2f, sweetR.y - 1f, 2f, sweetR.height + 2f), Color.white);

            float norm = active.duration > 0.001f ? Mathf.Clamp01(active.elapsed / active.duration) : 0f;
            float markerX = track.x + track.width * norm - 3f;
            DrawBox(new Rect(markerX, track.y - 4f, 6f, track.height + 8f), new Color(1f, 0.94f, 0.30f, 1f));
        }

        // DrawShopDrawer moved to LaneHud.Shop.cs

        private static int CountOwnedDirect(int[] inventory, int canonicalId)
        {
            if (inventory == null) return 0;
            int n = 0;
            for (int i = 0; i < inventory.Length; i++)
            {
                if (LaneItems.MigrateItemId(inventory[i]) == canonicalId) n++;
            }
            return n;
        }

        private static string FormatDirectStatsLine(LaneItemDef item)
        {
            var parts = new List<string>();
            if (item.AddMaxHp != 0f) parts.Add($"+{item.AddMaxHp:0} Max HP");
            if (item.AddAttackDamage != 0f) parts.Add($"+{item.AddAttackDamage:0} AD");
            if (item.AddAttackSpeed != 0f) parts.Add($"+{item.AddAttackSpeed * 100f:0}% AS");
            if (item.AddArmor != 0f) parts.Add($"+{item.AddArmor:0} Armor");
            if (item.AddMagicResist != 0f) parts.Add($"+{item.AddMagicResist:0} MR");
            if (item.AddRegen != 0f) parts.Add($"+{item.AddRegen:0.#} HP/s");
            if (item.AddHealPower != 0f) parts.Add($"+{item.AddHealPower * 100f:0}% Heal Power");
            if (item.AddAlliedAuraRegen != 0f) parts.Add($"+{item.AddAlliedAuraRegen:0.#} Allied Aura HP/s");
            if (item.AddMoveSpeed != 0f) parts.Add($"+{item.AddMoveSpeed:0.##} Move Speed");
            if (item.AddAbilityHaste != 0f) parts.Add($"+{item.AddAbilityHaste:0} Ability Haste");
            if (item.AddStrength != 0f) parts.Add($"+{item.AddStrength:0} STR");
            if (item.AddAgility != 0f) parts.Add($"+{item.AddAgility:0} AGI");
            if (item.AddIntelligence != 0f) parts.Add($"+{item.AddIntelligence:0} INT");
            if (item.AddMaxMana != 0f) parts.Add($"+{item.AddMaxMana:0} Max Mana");
            if (item.AddManaRegen != 0f) parts.Add($"+{item.AddManaRegen:0.#} Mana/s");
            if (item.AddPercentManaRegen != 0f) parts.Add($"+{item.AddPercentManaRegen * 100f:0.##}% Max Mana/s");
            if (item.AddResourceCostReduction != 0f) parts.Add($"+{item.AddResourceCostReduction:0} RCR");
            return string.Join(" • ", parts);
        }

        private void DrawDebugBar(HeroSnap self)
        {
            Rect r = hudLayout.debugBar.width > 100f
                ? hudLayout.debugBar
                : new Rect(10f, scene.IsSpectator ? 132f : 76f, Mathf.Min(900f, hudLayout.uiW - 20f), 64f);
            if (!scene.IsDeveloperControlsAllowed)
            {
                var ro = new Rect(r.x, r.y, Mathf.Min(780f, r.width), 30f);
                TrackPointer(ro);
                DrawBox(ro, new Color(0.11f, 0.14f, 0.16f, 0.92f));
                GUILayout.BeginArea(new Rect(ro.x + 8f, ro.y + 4f, ro.width - 16f, ro.height - 6f));
                GUILayout.BeginHorizontal();
                GUILayout.Label("<b>[F9] Telemetry:</b> <color=#ffaa77>Dev tools locked in connected multiplayer.</color>");
                if (self != null)
                {
                    GUILayout.Label($"MS:{self.moveSpeed:0.00}  Elev:{self.elevation:+0.00;-0.00;0.00}u  CS:{self.creepScore}");
                }
                GUILayout.EndHorizontal();
                GUILayout.EndArea();
                return;
            }

            TrackPointer(r);
            DrawBox(r, new Color(0.10f, 0.13f, 0.16f, 0.94f));
            GUILayout.BeginArea(new Rect(r.x + 8f, r.y + 4f, r.width - 16f, r.height - 8f));
            GUILayout.BeginHorizontal();
            GUILayout.Label("<b>[F9] Dev:</b>", GUILayout.Width(68f));
            float activeRef = snap != null && snap.referenceMoveSpeed > 0.1f ? snap.referenceMoveSpeed : scene.ExploreReferenceSpeed;
            foreach (float sp in new[] { 2.20f, 2.40f, 2.67f, 2.90f, 3.75f })
            {
                GUI.backgroundColor = Mathf.Abs(activeRef - sp) < 0.02f ? new Color(0.95f, 0.80f, 0.40f) : Color.white;
                if (GUILayout.Button($"{sp:0.00}", GUILayout.Width(42f), GUILayout.Height(22f)))
                {
                    scene.SetExploreReferenceSpeed(sp);
                }
            }
            GUI.backgroundColor = Color.white;
            GUILayout.Label("Speed:", GUILayout.Width(44f));
            foreach (float mult in new[] { 1f, 2f, 4f })
            {
                GUI.backgroundColor = Mathf.Abs(scene.DevTimeScale - mult) < 0.1f ? new Color(0.45f, 0.85f, 1f) : Color.white;
                if (GUILayout.Button($"{mult:0}x", GUILayout.Width(30f), GUILayout.Height(22f))) scene.DevTimeScale = mult;
            }
            GUI.backgroundColor = scene.DevRevealAllFoW ? new Color(0.95f, 0.85f, 0.35f) : Color.white;
            if (GUILayout.Button(scene.DevRevealAllFoW ? "FoW:Reveal" : "FoW:Normal", GUILayout.Width(86f), GUILayout.Height(22f)))
            {
                scene.DevRevealAllFoW = !scene.DevRevealAllFoW;
            }
            GUI.backgroundColor = Color.white;
            if (GUILayout.Button("Cut Tree", GUILayout.Width(66f), GUILayout.Height(22f))) scene.OrderCutNearestTree();
            if (GUILayout.Button("Regrow", GUILayout.Width(62f), GUILayout.Height(22f))) scene.OrderRegrowAllTrees();
            if (self != null)
            {
                string bushTag = self.inBush ? " • <color=#8dff9e>BUSH</color>" : "";
                string rushTag = self.fountainRushTimer > 0.05f ? $" • <color=#7de0ff>RUSH {self.fountainRushTimer:0.0}s</color>" : "";
                GUILayout.Label($"MS:{self.moveSpeed:0.00} • Elev:{self.elevation:+0.00;-0.00;0.00}u{bushTag}{rushTag}");
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(3f);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("+1000g", GUILayout.Width(68f), GUILayout.Height(22f))) scene.IssueDevOrder(LaneOrderKind.DevGrantGold, 1000);
            if (GUILayout.Button("+1000 XP", GUILayout.Width(74f), GUILayout.Height(22f))) scene.IssueDevOrder(LaneOrderKind.DevGrantXp, 1000);
            if (GUILayout.Button("Reset CDs", GUILayout.Width(80f), GUILayout.Height(22f))) scene.IssueDevOrder(LaneOrderKind.DevResetCooldowns);
            if (GUILayout.Button("Spawn Wave", GUILayout.Width(90f), GUILayout.Height(22f))) scene.IssueDevOrder(LaneOrderKind.DevSpawnWave);
            if (GUILayout.Button("Spawn Siege", GUILayout.Width(92f), GUILayout.Height(22f))) scene.IssueDevOrder(LaneOrderKind.DevSpawnObjective, 0);
            if (GUILayout.Button("Spawn Prosperity", GUILayout.Width(116f), GUILayout.Height(22f))) scene.IssueDevOrder(LaneOrderKind.DevSpawnObjective, 1);
            GUILayout.FlexibleSpace();
            if (self != null)
            {
                float mins = Mathf.Max(0.25f, Mathf.Max(0f, snap != null ? snap.matchTime : 0f) / 60f);
                float gpm = self.gold / mins;
                float xpm = self.xp / mins;
                GUILayout.Label($"Gold:{self.gold} ({gpm:0}/m) • XP:{Mathf.RoundToInt(self.xp)} ({xpm:0}/m) • CS:{self.creepScore}");
            }
            GUILayout.EndHorizontal();
            GUILayout.EndArea();
        }

        private void DrawMinimap(HeroSnap self, HeroSnap enemy)
        {
            float halfL = Mathf.Max(1f, scene.ActiveMapHalfLength);
            float halfW = Mathf.Max(1f, scene.ActiveMapHalfWidth);
            Rect r = hudLayout.minimap.width > 50f
                ? hudLayout.minimap
                : new Rect(hudLayout.uiW - 258f, hudLayout.uiH - 160f, 248f, 150f);
            LastMinimapRect = LaneUiScale.ToScreenPixels(r, hudLayout.uiScale);
            TrackPointer(r);
            DrawBox(r, new Color(0.08f, 0.10f, 0.11f, 0.94f));
            scene.GetEffectiveVision(out bool spectatorReveal, out LaneTeam viewTeam);

            Vector2 MinimapToWorld(Vector2 guiPos)
            {
                float u = Mathf.Clamp01((guiPos.x - r.x) / Mathf.Max(1f, r.width));
                float v = Mathf.Clamp01((guiPos.y - r.y) / Mathf.Max(1f, r.height));
                return new Vector2(Mathf.Lerp(-halfL, halfL, u), Mathf.Lerp(halfW, -halfW, v));
            }

            Event ev = Event.current;
            if (ev != null && ev.button == 0)
            {
                if (ev.type == EventType.MouseDown && r.Contains(ev.mousePosition))
                {
                    IsDraggingMinimap = true;
                    PointerOverUi = true;
                    scene.CenterCameraAtWorld(MinimapToWorld(ev.mousePosition));
                    ev.Use();
                }
                else if (IsDraggingMinimap && ev.type == EventType.MouseDrag)
                {
                    PointerOverUi = true;
                    scene.CenterCameraAtWorld(MinimapToWorld(ev.mousePosition));
                    ev.Use();
                }
                else if (IsDraggingMinimap && ev.type == EventType.MouseUp)
                {
                    PointerOverUi = true;
                    scene.CenterCameraAtWorld(MinimapToWorld(ev.mousePosition));
                    IsDraggingMinimap = false;
                    ev.Use();
                }
            }
            if (IsDraggingMinimap)
            {
                if (!Input.GetMouseButton(0))
                {
                    IsDraggingMinimap = false;
                }
                else
                {
                    PointerOverUi = true;
                    if (ev != null && ev.type == EventType.Repaint)
                    {
                        scene.CenterCameraAtWorld(MinimapToWorld(ev.mousePosition));
                    }
                }
            }

            void Dot(float wx, float wy, float sz, Color c)
            {
                float u = Mathf.InverseLerp(-halfL, halfL, wx);
                float v = 1f - Mathf.InverseLerp(-halfW, halfW, wy);
                DrawBox(new Rect(r.x + u * (r.width - sz), r.y + v * (r.height - sz), sz, sz), c);
            }

            for (int i = 0; i < snap.towers.Count; i++)
            {
                TowerSnap t = snap.towers[i];
                if (!t.alive) continue;
                Dot(t.x, t.y, 7f, t.team == LaneTeam.Blue ? Color.cyan : Color.red);
            }
            for (int i = 0; i < snap.minions.Count; i++)
            {
                MinionSnap m = snap.minions[i];
                bool vis = spectatorReveal || m.team == viewTeam || (viewTeam == LaneTeam.Blue ? m.visibleToBlue : m.visibleToRed);
                if (!vis) continue;
                Dot(m.x, m.y, 3f, m.team == LaneTeam.Blue ? new Color(0.5f, 0.85f, 1f) : new Color(1f, 0.5f, 0.5f));
            }
            for (int i = 0; i < snap.monsters.Count; i++)
            {
                MonsterSnap mon = snap.monsters[i];
                if (mon.hp <= 0f) continue;
                bool vis = spectatorReveal || !snap.isStandardMode || (viewTeam == LaneTeam.Blue ? mon.visibleToBlue : mon.visibleToRed);
                if (!vis) continue;
                Color mc = mon.isRiverWanderer ? new Color(0.35f, 0.92f, 0.96f) : (mon.isBuff ? new Color(0.95f, 0.65f, 0.25f) : new Color(0.60f, 0.72f, 0.45f));
                Dot(mon.x, mon.y, mon.isBuff || mon.isRiverWanderer ? 5f : 3.5f, mc);
            }
            for (int i = 0; i < snap.wards.Count; i++)
            {
                WardSnap w = snap.wards[i];
                bool vis = spectatorReveal || w.team == viewTeam || (viewTeam == LaneTeam.Blue ? w.visibleToBlue : w.visibleToRed);
                if (!vis) continue;
                Dot(w.x, w.y, 4f, w.isSentry ? new Color(0.55f, 0.65f, 1f) : new Color(0.95f, 0.90f, 0.35f));
            }
            if (snap.majorObjectives != null)
            {
                for (int i = 0; i < snap.majorObjectives.Count; i++)
                {
                    MajorObjectiveSnap mo = snap.majorObjectives[i];
                    bool pitVis = spectatorReveal || !snap.isStandardMode || (viewTeam == LaneTeam.Blue ? mo.pitVisibleToBlue : mo.pitVisibleToRed);
                    Color oc = mo.phase == MajorObjectivePhase.Capturing
                        ? ((pitVis && mo.contested) ? Color.yellow : (mo.captureProgress >= 0f ? new Color(0.30f, 0.72f, 1f) : new Color(1f, 0.35f, 0.30f)))
                        : (mo.phase == MajorObjectivePhase.Alive
                            ? (mo.kind == MajorObjectiveKind.Siege ? new Color(1f, 0.45f, 0.2f) : new Color(0.30f, 0.95f, 0.60f))
                            : new Color(0.55f, 0.48f, 0.70f, 0.7f));
                    Dot(mo.x, mo.y, mo.phase == MajorObjectivePhase.Alive || mo.phase == MajorObjectivePhase.Capturing ? 7.5f : 5.5f, oc);
                }
            }
            for (int i = 0; i < snap.orbs.Count; i++)
            {
                OrbSnap o = snap.orbs[i];
                bool orbVis = spectatorReveal || !snap.isStandardMode || o.ownerTeam == viewTeam || (viewTeam == LaneTeam.Blue ? o.visibleToBlue : o.visibleToRed);
                if (!orbVis) continue;
                Dot(o.x, o.y, 4f, Color.green);
            }
            for (int i = 0; i < snap.heroes.Count; i++)
            {
                HeroSnap h = snap.heroes[i];
                if (h.phase == LanePhase.Dead) continue;
                bool heroVis = spectatorReveal || h.team == viewTeam || (viewTeam == LaneTeam.Blue ? h.visibleToBlue : h.visibleToRed);
                if (!heroVis) continue;
                Color hc = (self != null && h.id == self.id) || (scene.IsSpectator && h.id == scene.SpectatorSelectedHeroId)
                    ? Color.yellow
                    : (h.team == LaneTeam.Blue ? new Color(0.35f, 0.78f, 1f) : new Color(1f, 0.42f, 0.25f));
                Dot(h.x, h.y, 7f, hc);
            }

            if (scene.TryGetCameraViewportWorldBounds(out Vector2 vpMin, out Vector2 vpMax))
            {
                float u0 = Mathf.Clamp01(Mathf.InverseLerp(-halfL, halfL, vpMin.x));
                float u1 = Mathf.Clamp01(Mathf.InverseLerp(-halfL, halfL, vpMax.x));
                float v0 = Mathf.Clamp01(1f - Mathf.InverseLerp(-halfW, halfW, vpMax.y));
                float v1 = Mathf.Clamp01(1f - Mathf.InverseLerp(-halfW, halfW, vpMin.y));
                float x0 = r.x + u0 * r.width;
                float y0 = r.y + v0 * r.height;
                float vw = Mathf.Max(6f, (u1 - u0) * r.width);
                float vh = Mathf.Max(6f, (v1 - v0) * r.height);
                Color vpCol = new Color(0.96f, 0.94f, 0.80f, 0.85f);
                DrawBox(new Rect(x0, y0, vw, 1.5f), vpCol);
                DrawBox(new Rect(x0, y0 + vh - 1.5f, vw, 1.5f), vpCol);
                DrawBox(new Rect(x0, y0, 1.5f, vh), vpCol);
                DrawBox(new Rect(x0 + vw - 1.5f, y0, 1.5f, vh), vpCol);
            }
            _ = enemy;
        }

        private void DrawHeroSheetDrawer(HeroSnap liveSelf, bool inMatch)
        {
            EnsureStyles();
            LaneAbilityPreview preview = scene.AbilityPreview;
            bool demosOn = scene.Settings == null || scene.Settings.Data.enableAbilityDemos;
            if (preview != null && (preview.Mode != PreviewMode.HeroAbility || preview.SelectedHero != inspectedHero))
            {
                preview.Select(inspectedHero, previewSlot, 0);
            }

            Rect r = inMatch
                ? (hudLayout.drawer.width > 100f
                    ? hudLayout.drawer
                    : new Rect(14f, 52f, Mathf.Max(920f, hudLayout.uiW - 28f), Mathf.Max(420f, hudLayout.uiH - 228f)))
                : (hudLayout.lobby.width > 100f
                    ? hudLayout.lobby
                    : new Rect(14f, 12f, Mathf.Max(960f, hudLayout.uiW - 28f), Mathf.Max(540f, hudLayout.uiH - 24f)));
            TrackPointer(r);
            DrawBox(r, new Color(0.08f, 0.10f, 0.13f, 0.98f));

            float innerW = r.width - 28f;
            float leftW = Mathf.Floor((innerW - 12f) * 0.56f);
            float rightW = Mathf.Max(280f, innerW - leftW - 12f);
            float leftContentW = Mathf.Max(300f, leftW - 34f);

            GUILayout.BeginArea(new Rect(r.x + 14f, r.y + 12f, innerW, r.height - 24f));
            GUILayout.BeginHorizontal();
            GUILayout.Label($"<color={LaneHeroSheet.ColText}><b><size=15>HERO GUIDE, PREVIEW & SCALING SANDBOX</size></b></color>");
            GUILayout.FlexibleSpace();
            for (int hi = 0; hi < AllHeroOrder.Length; hi++)
            {
                LaneHeroId id = AllHeroOrder[hi];
                bool active = inspectedHero == id;
                GUI.backgroundColor = active ? new Color(0.32f, 0.76f, 0.52f) : new Color(0.75f, 0.80f, 0.88f);
                if (GUILayout.Button(LaneNames.ShortName(id), GUILayout.Width(86f), GUILayout.Height(25f)))
                {
                    inspectedHero = id;
                    heroSheetScroll = Vector2.zero;
                    previewPaneScroll = Vector2.zero;
                    preview?.Select(id, previewSlot, 0);
                }
            }
            GUI.backgroundColor = showExactMath ? new Color(0.34f, 0.60f, 0.94f) : new Color(0.75f, 0.80f, 0.88f);
            if (GUILayout.Button(showExactMath ? "Hide All Math" : "Show All Math", GUILayout.Width(102f), GUILayout.Height(25f)))
            {
                showExactMath = !showExactMath;
            }
            GUI.backgroundColor = new Color(0.95f, 0.80f, 0.40f);
            if (GUILayout.Button("Items", GUILayout.Width(58f), GUILayout.Height(25f)))
            {
                OpenItemCompendium(selectedCompendiumItemId);
            }
            GUI.backgroundColor = Color.white;
            if (GUILayout.Button("X", GUILayout.Width(28f), GUILayout.Height(25f)))
            {
                HeroSheetOpen = false;
                preview?.Deactivate();
            }
            GUILayout.EndHorizontal();
            GUILayout.Space(6);

            bool hasLiveMatchHero = liveSelf != null && liveSelf.heroId == inspectedHero;
            bool usingSandbox = !hasLiveMatchHero || previewSandboxMode;
            PreviewStatOverrides activeOverrides = preview != null ? preview.Overrides : default;
            LaneTuning guideTuning = scene != null && scene.ActiveTuning != null ? scene.ActiveTuning : tuning;
            LaneHeroSheet.HeroGuideData guide = heroGuideCache.GetOrBuild(
                inspectedHero, guideTuning, liveSelf, usingSandbox, activeOverrides, out _);

            GUILayout.BeginHorizontal();

            // LEFT PANE: Structured Ability Guide Cards
            heroSheetScroll = GUILayout.BeginScrollView(heroSheetScroll, GUILayout.Width(leftW));

            GUILayout.BeginVertical(cardBoxStyle);
            string snapBadge = (hasLiveMatchHero && !usingSandbox)
                ? $"<color={LaneHeroSheet.ColLive}><b>[LIVE MATCH]</b></color>"
                : $"<color={LaneHeroSheet.ColInt}><b>[SANDBOX Lv {(preview != null ? preview.Overrides.level : 1)}]</b></color>";
            GUILayout.Label($"<color={LaneHeroSheet.ColText}><b><size=16>{guide.Title}</size></b></color> {snapBadge}  <color={LaneHeroSheet.ColMuted}>— {guide.IdentitySummary}</color>", cardHeaderStyle);
            GUILayout.Space(3);
            GUILayout.Label(guide.BaseStatsLine, sheetTextStyle);
            if (!string.IsNullOrEmpty(guide.LiveStatsLine))
            {
                GUILayout.Label(guide.LiveStatsLine, sheetTextStyle);
            }
            GUILayout.EndVertical();

            for (int i = 0; i < guide.Cards.Count; i++)
            {
                LaneHeroSheet.AbilityCardData card = guide.Cards[i];
                int mathKey = ((int)inspectedHero * 32) + i;
                bool cardMathOpen = showExactMath || expandedMathCards.Contains(mathKey);
                bool isPreviewed = card.Slot == previewSlot;

                GUILayout.Space(7);
                GUI.backgroundColor = isPreviewed ? new Color(0.84f, 0.96f, 0.90f) : Color.white;
                GUILayout.BeginVertical(cardBoxStyle);
                GUI.backgroundColor = Color.white;

                GUILayout.BeginHorizontal();
                GUILayout.Label($"<color={LaneHeroSheet.ColCc}><b>[{card.KeyBadge}]</b></color> <color={LaneHeroSheet.ColText}><b>{card.Name}</b></color>", cardHeaderStyle);
                GUILayout.FlexibleSpace();
                if (!string.IsNullOrEmpty(card.MetaRight))
                {
                    GUILayout.Label($"<color={LaneHeroSheet.ColMuted}>{card.MetaRight}</color>", sheetTextStyle);
                    GUILayout.Space(4);
                }
                GUI.backgroundColor = isPreviewed ? new Color(0.32f, 0.78f, 0.56f) : new Color(0.56f, 0.64f, 0.74f);
                if (GUILayout.Button(isPreviewed ? "Previewing" : "Preview", GUILayout.Width(76f), GUILayout.Height(21f)))
                {
                    previewSlot = card.Slot;
                    preview?.Select(inspectedHero, previewSlot, 0);
                }
                if (card.MathLines.Count > 0)
                {
                    GUI.backgroundColor = cardMathOpen ? new Color(0.36f, 0.62f, 0.94f) : new Color(0.66f, 0.72f, 0.80f);
                    if (GUILayout.Button(cardMathOpen ? "Hide Math" : "Show Math", GUILayout.Width(74f), GUILayout.Height(21f)))
                    {
                        if (showExactMath)
                        {
                            showExactMath = false;
                            expandedMathCards.Remove(mathKey);
                        }
                        else if (!expandedMathCards.Remove(mathKey))
                        {
                            expandedMathCards.Add(mathKey);
                        }
                    }
                }
                GUI.backgroundColor = Color.white;
                GUILayout.EndHorizontal();

                if (!string.IsNullOrEmpty(card.PlainDescription))
                {
                    GUILayout.Space(3);
                    GUILayout.Label(card.PlainDescription, sheetBodyStyle);
                }

                if (card.KeyFacts.Count > 0)
                {
                    GUILayout.Space(4);
                    float usedW = 0f;
                    GUILayout.BeginHorizontal();
                    for (int k = 0; k < card.KeyFacts.Count; k++)
                    {
                        LaneHeroSheet.KeyFactPill kf = card.KeyFacts[k];
                        string pillMarkup = $"<color={LaneHeroSheet.ColMuted}>{kf.Label}:</color> <color={kf.ColorHex}><b>{kf.Value}</b></color>";
                        float pillW = Mathf.Min(leftContentW - 12f, sheetFactPillStyle.CalcSize(new GUIContent(pillMarkup)).x + 12f);
                        if (usedW > 0f && usedW + pillW > leftContentW - 12f)
                        {
                            GUILayout.FlexibleSpace();
                            GUILayout.EndHorizontal();
                            GUILayout.Space(2);
                            GUILayout.BeginHorizontal();
                            usedW = 0f;
                        }
                        GUILayout.Label(pillMarkup, sheetFactPillStyle, GUILayout.Width(pillW));
                        GUILayout.Space(4);
                        usedW += pillW + 4f;
                    }
                    GUILayout.FlexibleSpace();
                    GUILayout.EndHorizontal();
                }

                if (card.ScalingRows.Count > 0)
                {
                    GUILayout.Space(5);
                    GUILayout.Label($"<color={LaneHeroSheet.ColMuted}><b>WHAT SCALES?</b></color>", sheetSectionStyle);
                    for (int s = 0; s < card.ScalingRows.Count; s++)
                    {
                        LaneHeroSheet.ScalingRow row = card.ScalingRows[s];
                        string valText = string.IsNullOrEmpty(row.SummaryText)
                            ? string.Empty
                            : $": <color=#d8e4ed>{row.SummaryText}</color>";
                        string liveSuffix = string.IsNullOrEmpty(row.LiveText)
                            ? string.Empty
                            : $"  <color={LaneHeroSheet.ColLive}><b>(Now: {row.LiveText})</b></color>";
                        GUILayout.Label(
                            $"  • <color={row.StatColorHex}><b>{row.StatTag}</b></color> → <color={LaneHeroSheet.ColText}>{row.AffectedProperty}</color> <color={LaneHeroSheet.ColMuted}>[{row.CurveLabel}]</color>{valText}{liveSuffix}",
                            sheetTextStyle);
                    }
                }

                if (!string.IsNullOrEmpty(card.LiveLine))
                {
                    GUILayout.Space(3);
                    GUILayout.Label(card.LiveLine, sheetTextStyle);
                }

                if (cardMathOpen && card.MathLines.Count > 0)
                {
                    GUILayout.Space(4);
                    GUILayout.BeginVertical(sheetMathBoxStyle);
                    GUILayout.Label($"<color={LaneHeroSheet.ColInt}><b>EXACT MATH</b></color>", sheetSectionStyle);
                    for (int m = 0; m < card.MathLines.Count; m++)
                    {
                        GUILayout.Label($"<color={LaneHeroSheet.ColMuted}>• {card.MathLines[m]}</color>", sheetTextStyle);
                    }
                    GUILayout.EndVertical();
                }

                if (!string.IsNullOrEmpty(card.PracticalTip))
                {
                    GUILayout.Space(4);
                    GUILayout.Label($"<color={LaneHeroSheet.ColCc}><b>Tip:</b></color> <color=#dce7cf>{card.PracticalTip}</color>", sheetTipBoxStyle);
                }

                GUILayout.EndVertical();
            }

            GUILayout.Space(7);
            GUILayout.BeginVertical(cardBoxStyle);
            GUILayout.Label($"<b><color={LaneHeroSheet.ColInt}>SHARED ATTRIBUTE & ITEM RULES</color></b>", cardHeaderStyle);
            for (int i = 0; i < guide.RuleLines.Count; i++)
            {
                GUILayout.Label($"• {guide.RuleLines[i]}", sheetTextStyle);
            }
            GUILayout.EndVertical();
            GUILayout.EndScrollView();

            GUILayout.Space(10);

            // RIGHT PANE: Isolated Ability Demonstration & Interactive Scaling Sandbox
            GUILayout.BeginVertical(cardBoxStyle, GUILayout.Width(rightW));
            GUILayout.BeginHorizontal();
            GUILayout.Label($"<color={LaneHeroSheet.ColText}><b>ABILITY DEMO & SANDBOX</b></color>", cardHeaderStyle);
            GUILayout.FlexibleSpace();
            GUI.backgroundColor = demosOn ? new Color(0.32f, 0.76f, 0.52f) : new Color(0.65f, 0.45f, 0.45f);
            if (GUILayout.Button(demosOn ? "Demos: ON" : "Demos: OFF", GUILayout.Width(94f), GUILayout.Height(22f)))
            {
                bool nextDemos = !demosOn;
                scene.Settings?.SetAbilityDemosEnabled(nextDemos);
                if (!nextDemos) preview?.Deactivate();
                demosOn = nextDemos;
            }
            GUI.backgroundColor = Color.white;
            GUILayout.EndHorizontal();
            GUILayout.Space(4);

            // Slot Selector Row
            GUILayout.BeginHorizontal();
            for (int si = 0; si < AbilitySlotOrder.Length; si++)
            {
                LaneAbilitySlot slotOpt = AbilitySlotOrder[si];
                string lbl = slotOpt == LaneAbilitySlot.None ? "Passive" : slotOpt.ToString();
                GUI.backgroundColor = previewSlot == slotOpt ? new Color(0.34f, 0.64f, 0.94f) : new Color(0.72f, 0.78f, 0.85f);
                if (GUILayout.Button(lbl, GUILayout.Height(22f)))
                {
                    previewSlot = slotOpt;
                    preview?.Select(inspectedHero, previewSlot, 0);
                }
            }
            GUI.backgroundColor = Color.white;
            GUILayout.EndHorizontal();

            // Multi-example switcher if available
            string[] examples = LaneAbilityPreview.GetExampleNames(inspectedHero, previewSlot);
            if (examples.Length > 1 && preview != null)
            {
                GUILayout.Space(3);
                GUILayout.BeginHorizontal();
                for (int e = 0; e < examples.Length; e++)
                {
                    GUI.backgroundColor = preview.ExampleIndex == e ? new Color(0.32f, 0.76f, 0.52f) : new Color(0.72f, 0.78f, 0.85f);
                    if (GUILayout.Button(examples[e], GUILayout.Height(21f)))
                    {
                        preview.Select(inspectedHero, previewSlot, e);
                    }
                }
                GUI.backgroundColor = Color.white;
                GUILayout.EndHorizontal();
            }

            GUILayout.Space(4);
            float boxW = Mathf.Max(240f, rightW - 22f);
            float boxH = Mathf.Clamp(boxW * 0.52f, 136f, Mathf.Min(224f, r.height * 0.34f));
            Rect texRect = GUILayoutUtility.GetRect(boxW, boxH);
            DrawBox(texRect, new Color(0.05f, 0.07f, 0.10f, 1f));
            if (demosOn && preview != null && preview.PreviewTexture != null)
            {
                GUI.DrawTexture(texRect, preview.PreviewTexture, ScaleMode.ScaleToFit, false);
                preview.DrawOverlayBars(texRect, sheetSectionStyle);
            }
            else
            {
                GUI.Label(
                    new Rect(texRect.x + 12f, texRect.y + texRect.height * 0.34f, texRect.width - 24f, 64f),
                    $"<color={LaneHeroSheet.ColMuted}>Animated ability demonstrations are paused/disabled.\nSliders and scaling previews below remain live.</color>",
                    sheetTextStyle);
            }

            if (preview != null)
            {
                GUILayout.Space(3);
                GUILayout.BeginHorizontal();
                GUI.backgroundColor = preview.IsPaused ? new Color(0.84f, 0.68f, 0.30f) : new Color(0.32f, 0.76f, 0.52f);
                if (GUILayout.Button(preview.IsPaused ? "Play" : "Pause", GUILayout.Width(64f), GUILayout.Height(21f)))
                {
                    preview.IsPaused = !preview.IsPaused;
                }
                GUI.backgroundColor = Color.white;
                if (GUILayout.Button("Replay", GUILayout.Width(64f), GUILayout.Height(21f)))
                {
                    preview.IsPaused = false;
                    preview.RestartScenario();
                }
                GUILayout.FlexibleSpace();
                GUILayout.Label($"<color={LaneHeroSheet.ColMuted}>Loop {preview.ElapsedInLoop:0.0}s / {preview.LoopDuration:0.0}s</color>", sheetSectionStyle);
                GUILayout.EndHorizontal();

                if (!string.IsNullOrEmpty(preview.ScenarioCaption))
                {
                    GUILayout.Label($"<color=#dce7cf>{preview.ScenarioCaption}</color>", sheetTextStyle);
                }

                GUILayout.Space(4);
                previewPaneScroll = GUILayout.BeginScrollView(previewPaneScroll);

                if (hasLiveMatchHero)
                {
                    GUILayout.BeginHorizontal();
                    GUI.backgroundColor = !previewSandboxMode ? new Color(0.32f, 0.76f, 0.52f) : new Color(0.68f, 0.74f, 0.80f);
                    if (GUILayout.Button("Live Match Stats", GUILayout.Height(21f))) previewSandboxMode = false;
                    GUI.backgroundColor = previewSandboxMode ? new Color(0.34f, 0.64f, 0.94f) : new Color(0.68f, 0.74f, 0.80f);
                    if (GUILayout.Button("Sandbox Sliders", GUILayout.Height(21f))) previewSandboxMode = true;
                    GUI.backgroundColor = Color.white;
                    GUILayout.EndHorizontal();
                    GUILayout.Space(3);
                }

                PreviewStatOverrides ov = preview.Overrides;
                LaneTuning sandboxT = scene.ActiveTuning;
                int maxRank = previewSlot == LaneAbilitySlot.R ? sandboxT.maxUltRank : sandboxT.maxBasicRank;
                GUILayout.BeginHorizontal();
                GUILayout.Label($"<color={LaneHeroSheet.ColText}><b>Lv {ov.level}</b></color>", sheetTextStyle, GUILayout.Width(42f));
                if (GUILayout.Button("-", GUILayout.Width(24f), GUILayout.Height(20f)) && ov.level > 1)
                {
                    ov.level--;
                    previewSandboxMode = true;
                    preview.ApplyLiveOverrides(ov);
                }
                if (GUILayout.Button("+", GUILayout.Width(24f), GUILayout.Height(20f)) && ov.level < sandboxT.maxLevel)
                {
                    ov.level++;
                    previewSandboxMode = true;
                    preview.ApplyLiveOverrides(ov);
                }
                if (previewSlot != LaneAbilitySlot.None)
                {
                    GUILayout.Space(8);
                    GUILayout.Label($"<color={LaneHeroSheet.ColText}><b>Rk {Mathf.Clamp(ov.abilityRank, 1, maxRank)}</b></color>", sheetTextStyle, GUILayout.Width(42f));
                    if (GUILayout.Button("-", GUILayout.Width(24f), GUILayout.Height(20f)) && ov.abilityRank > 1)
                    {
                        ov.abilityRank--;
                        previewSandboxMode = true;
                        preview.ApplyLiveOverrides(ov);
                    }
                    if (GUILayout.Button("+", GUILayout.Width(24f), GUILayout.Height(20f)) && ov.abilityRank < maxRank)
                    {
                        ov.abilityRank++;
                        previewSandboxMode = true;
                        preview.ApplyLiveOverrides(ov);
                    }
                }
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("Reset", GUILayout.Width(58f), GUILayout.Height(20f)))
                {
                    preview.ResetOverrides();
                    previewSandboxMode = !hasLiveMatchHero;
                }
                GUILayout.EndHorizontal();

                List<PreviewSliderSpec> sliders = LaneAbilityPreview.GetRelevantSliders(inspectedHero, previewSlot);
                for (int si = 0; si < sliders.Count; si++)
                {
                    PreviewSliderSpec spec = sliders[si];
                    float cur = LaneAbilityPreview.GetOverrideValue(in ov, spec.Field);
                    string valText = spec.AsPercent ? $"+{cur * 100f:0}%" : $"+{cur:0}";
                    GUILayout.BeginHorizontal();
                    GUILayout.Label($"<color={spec.ColorHex}><b>{spec.Label}</b></color>", sheetTextStyle, GUILayout.Width(124f));
                    float raw = GUILayout.HorizontalSlider(cur, spec.Min, spec.Max);
                    float snapped = Mathf.Clamp(Mathf.Round(raw / spec.Step) * spec.Step, spec.Min, spec.Max);
                    GUILayout.Label($"<b>{valText}</b>", sheetTextStyle, GUILayout.Width(46f));
                    GUILayout.EndHorizontal();
                    if (Mathf.Abs(snapped - cur) > 0.0001f)
                    {
                        LaneAbilityPreview.SetOverrideValue(ref ov, spec.Field, snapped);
                        previewSandboxMode = true;
                        preview.ApplyLiveOverrides(ov);
                    }
                }

                GUILayout.EndScrollView();
            }

            GUILayout.EndVertical();
            GUILayout.EndHorizontal();
            GUILayout.EndArea();
        }

        private void DrawStatusBar(HeroSnap self, HeroSnap enemy)
        {
            if (self == null || self.phase == LanePhase.Dead) return;
            EnsureStyles();

            var pills = new List<(string text, Color bg)>();
            if (self.miravelLifeAura > 0.05f)
                pills.Add(($"<color={LaneHeroSheet.ColHeal}><b>LIFE AURA +{self.miravelLifeAura:0.0}/s</b></color>", new Color(0.08f, 0.22f, 0.16f, 0.90f)));
            if (self.miravelDrainAura > 0.05f)
                pills.Add(($"<color=#e09eff><b>REGEN DRAIN -{self.miravelDrainAura:0.0}/s</b></color>", new Color(0.24f, 0.10f, 0.30f, 0.92f)));
            if (self.grievousTimer > 0f)
                pills.Add(($"<color=#ff8a7a><b>ANTI-HEAL -35% ({self.grievousTimer:0.0}s)</b></color>", new Color(0.30f, 0.10f, 0.10f, 0.92f)));
            if (self.curseTimer > 0f)
                pills.Add(($"<color=#dca0ff><b>CURSED x{self.curseStacks} ({self.curseTimer:0.0}s)</b></color>", new Color(0.24f, 0.08f, 0.32f, 0.92f)));
            if (self.wardTimer > 0f)
                pills.Add(($"<color=#66ffd1><b>WARD ({self.wardTimer:0.0}s)</b></color>", new Color(0.08f, 0.24f, 0.22f, 0.92f)));
            float mySiegeT = self.team == LaneTeam.Blue ? snap.blueSiegeBuffTimer : snap.redSiegeBuffTimer;
            if (mySiegeT > 0f)
                pills.Add(($"<color=#ffd055><b>SIEGE WAVES ({mySiegeT:0}s)</b></color>", new Color(0.30f, 0.18f, 0.05f, 0.92f)));
            if (self.shieldHp > 1f)
                pills.Add(($"<color=#bde8ff><b>SHIELD {Mathf.RoundToInt(self.shieldHp)} ({self.shieldTimer:0.0}s)</b></color>", new Color(0.10f, 0.20f, 0.28f, 0.92f)));
            if (self.cowardShieldBonus > 0.5f || self.cowardShieldState > 0)
            {
                string stateTag = self.cowardShieldState == 1 ? "BUILD"
                    : (self.cowardShieldState == 2 ? "ACTIVE"
                    : (self.cowardShieldState == 3 ? "HOLD" : "FADE"));
                Color stateBg = self.cowardShieldState == 2
                    ? new Color(0.10f, 0.24f, 0.28f, 0.92f)
                    : (self.cowardShieldState == 4 ? new Color(0.26f, 0.14f, 0.08f, 0.92f) : new Color(0.22f, 0.20f, 0.08f, 0.92f));
                pills.Add(($"<color=#ffe066><b>COWARD {stateTag} +{Mathf.RoundToInt(self.cowardShieldBonus)}</b></color>", stateBg));
            }
            if (self.heatStacks > 0)
                pills.Add(($"<color=#ff8a3d><b>HEAT x{self.heatStacks} ({self.heatTimer:0.0}s)</b></color>", new Color(0.28f, 0.12f, 0.06f, 0.92f)));
            if (self.adaptiveScalesStacks > 0)
                pills.Add(($"<color=#8be0ff><b>SCALES x{self.adaptiveScalesStacks} (+{Mathf.RoundToInt(self.adaptiveScalesBonus)})</b></color>", new Color(0.08f, 0.20f, 0.28f, 0.92f)));
            if (self.deferredDamageTotal >= 1f)
                pills.Add(($"<color=#ffb84d><b>DEFERRED {Mathf.RoundToInt(self.deferredDamageTotal)}</b></color>", new Color(0.30f, 0.18f, 0.06f, 0.92f)));
            if (self.firstStrikeReady)
                pills.Add(($"<color=#ffe888><b>FIRST STRIKE READY</b></color>", new Color(0.24f, 0.22f, 0.08f, 0.92f)));
            if (self.slipperyBonus > 0.05f)
                pills.Add(($"<color=#9ef0c8><b>SLIPPERY +{self.slipperyBonus:0.00} MS</b></color>", new Color(0.08f, 0.24f, 0.18f, 0.92f)));
            if (self.momentumBonus > 0.05f)
                pills.Add(($"<color=#78ff9e><b>MOMENTUM +{self.momentumBonus:0.00} MS</b></color>", new Color(0.08f, 0.22f, 0.12f, 0.92f)));
            if (self.stunTimer > 0f)
                pills.Add(($"<color=#ffe066><b>STUNNED ({self.stunTimer:0.0}s)</b></color>", new Color(0.32f, 0.24f, 0.06f, 0.92f)));
            if (self.slowTimer > 0f)
                pills.Add(($"<color=#ffb866><b>SLOWED {self.slowAmount * 100f:0}% ({self.slowTimer:0.0}s)</b></color>", new Color(0.28f, 0.16f, 0.08f, 0.92f)));
            if (self.laserStacks > 0)
                pills.Add(($"<color=#4ee8ff><b>LASER STACKS x{self.laserStacks} ({self.laserStackTimer:0.0}s)</b></color>", new Color(0.08f, 0.22f, 0.28f, 0.92f)));
            if (enemy != null && enemy.phase != LanePhase.Dead && !enemy.invisible)
            {
                if (enemy.curseTimer > 0f)
                    pills.Add(($"<color=#dca0ff><b>ENEMY CURSED x{enemy.curseStacks}</b></color>", new Color(0.18f, 0.10f, 0.24f, 0.88f)));
                if (enemy.grievousTimer > 0f)
                    pills.Add(($"<color=#ff9e8a><b>ENEMY ANTI-HEAL</b></color>", new Color(0.22f, 0.10f, 0.10f, 0.88f)));
                if (enemy.laserStacks > 0)
                    pills.Add(($"<color=#4ee8ff><b>ENEMY LASER x{enemy.laserStacks}</b></color>", new Color(0.08f, 0.18f, 0.26f, 0.88f)));
            }

            float px = 12f;
            float py = hudLayout.topBar.yMax + 4f;
            if (hudLayout.blessingsStrip.height > 0f) py = Mathf.Max(py, hudLayout.blessingsStrip.yMax + 4f);
            if (hudLayout.objectiveStrip.height > 0f) py = Mathf.Max(py, hudLayout.objectiveStrip.yMax + 4f);
            if (hudLayout.captureBar.height > 0f) py = Mathf.Max(py, hudLayout.captureBar.yMax + 4f);
            if (hudLayout.spectatorBar.height > 0f) py = Mathf.Max(py, hudLayout.spectatorBar.yMax + 4f);
            if (hudLayout.debugBar.height > 0f) py = Mathf.Max(py, hudLayout.debugBar.yMax + 4f);
            float wrapW = hudLayout.uiW > 100f ? hudLayout.uiW : Screen.width;
            for (int i = 0; i < pills.Count; i++)
            {
                GUIContent gc = new GUIContent(pills[i].text);
                Vector2 sz = sheetTextStyle.CalcSize(gc);
                float pw = Mathf.Clamp(sz.x + 14f, 88f, 220f);
                if (px + pw > wrapW - 12f)
                {
                    px = 12f;
                    py += 24f;
                }
                var pr = new Rect(px, py, pw, 21f);
                DrawBox(pr, pills[i].bg);
                GUI.Label(new Rect(pr.x + 6f, pr.y + 2f, pr.width - 12f, 18f), pills[i].text, sheetTextStyle);
                px += pw + 6f;
            }
        }

        private void SetHoverTooltip(string text, Vector2 screenPos, Vector2 size)
        {
            hoverTooltipText = text;
            float s = hudLayout.uiScale > 0.1f ? hudLayout.uiScale : 1f;
            hoverTooltipAnchor = new Rect(screenPos.x / s, screenPos.y / s, size.x, size.y);
        }

        private void DrawHoverTooltip()
        {
            if (Event.current.type != EventType.Repaint || string.IsNullOrEmpty(hoverTooltipText)) return;
            EnsureStyles();

            float uiW = hudLayout.uiW > 100f ? hudLayout.uiW : Screen.width;
            float uiH = hudLayout.uiH > 100f ? hudLayout.uiH : Screen.height;
            float tipW = 320f;
            float tipH = tooltipStyle.CalcHeight(new GUIContent(hoverTooltipText), tipW) + 4f;
            float tx = Mathf.Clamp(hoverTooltipAnchor.x, 8f, uiW - tipW - 8f);
            float ty = hoverTooltipAnchor.y - tipH - 8f;
            if (ty < 8f)
            {
                ty = Mathf.Min(uiH - tipH - 8f, hoverTooltipAnchor.y + hoverTooltipAnchor.height + 8f);
            }

            GUI.Label(new Rect(tx, ty, tipW, tipH), hoverTooltipText, tooltipStyle);
        }

        private string FormatAbilityTooltip(LaneHeroSheet.AbilityCardData card)
        {
            string s = $"<color={LaneHeroSheet.ColCc}><b>[{card.KeyBadge}]</b></color> <b>{card.Name}</b>";
            if (!string.IsNullOrEmpty(card.MetaRight)) s += $"\n<color={LaneHeroSheet.ColMuted}>{card.MetaRight}</color>";
            if (!string.IsNullOrEmpty(card.PlainDescription)) s += $"\n{card.PlainDescription}";
            if (card.KeyFacts.Count > 0)
            {
                s += "\n";
                for (int k = 0; k < card.KeyFacts.Count; k++)
                {
                    if (k > 0) s += "  •  ";
                    s += $"<color={LaneHeroSheet.ColMuted}>{card.KeyFacts[k].Label}:</color> <color={card.KeyFacts[k].ColorHex}><b>{card.KeyFacts[k].Value}</b></color>";
                }
            }
            if (card.ScalingRows.Count > 0)
            {
                s += $"\n<color={LaneHeroSheet.ColMuted}><b>What Scales:</b></color>";
                for (int i = 0; i < card.ScalingRows.Count; i++)
                {
                    LaneHeroSheet.ScalingRow row = card.ScalingRows[i];
                    string valText = string.IsNullOrEmpty(row.SummaryText) ? string.Empty : $": {row.SummaryText}";
                    s += $"\n• <color={row.StatColorHex}><b>{row.StatTag}</b></color> → {row.AffectedProperty}{valText}";
                }
            }
            if (!string.IsNullOrEmpty(card.LiveLine)) s += $"\n{card.LiveLine}";
            if (!string.IsNullOrEmpty(card.PracticalTip)) s += $"\n<color={LaneHeroSheet.ColCc}><b>Tip:</b></color> <color=#dce7cf>{card.PracticalTip}</color>";
            if (showExactMath && card.MathLines.Count > 0) s += $"\n<color={LaneHeroSheet.ColMuted}>{card.MathLine}</color>";
            return s;
        }

        private Texture2D MakeSolidTex(Color col)
        {
            var t = new Texture2D(1, 1);
            t.SetPixel(0, 0, col);
            t.Apply();
            return t;
        }

        private void EnsureStyles()
        {
            if (sheetTextStyle == null)
            {
                sheetTextStyle = new GUIStyle(GUI.skin.label)
                {
                    richText = true,
                    wordWrap = true,
                    fontSize = 12,
                };
            }
            if (sheetBodyStyle == null)
            {
                sheetBodyStyle = new GUIStyle(GUI.skin.label)
                {
                    richText = true,
                    wordWrap = true,
                    fontSize = 13,
                };
                sheetBodyStyle.normal.textColor = new Color(0.91f, 0.94f, 0.97f);
            }
            if (sheetSectionStyle == null)
            {
                sheetSectionStyle = new GUIStyle(GUI.skin.label)
                {
                    richText = true,
                    wordWrap = false,
                    fontSize = 11,
                };
            }
            if (sheetFactPillStyle == null)
            {
                sheetFactPillStyle = new GUIStyle(GUI.skin.box)
                {
                    richText = true,
                    wordWrap = false,
                    fontSize = 11,
                    alignment = TextAnchor.MiddleLeft,
                    padding = new RectOffset(7, 7, 3, 3),
                    margin = new RectOffset(0, 0, 1, 1),
                };
                sheetFactPillStyle.normal.background = MakeSolidTex(new Color(0.10f, 0.14f, 0.19f, 0.98f));
                sheetFactPillStyle.normal.textColor = Color.white;
            }
            if (sheetMathBoxStyle == null)
            {
                sheetMathBoxStyle = new GUIStyle(GUI.skin.box)
                {
                    padding = new RectOffset(8, 8, 6, 6),
                    margin = new RectOffset(2, 2, 2, 2),
                };
                sheetMathBoxStyle.normal.background = MakeSolidTex(new Color(0.06f, 0.08f, 0.11f, 0.98f));
            }
            if (sheetTipBoxStyle == null)
            {
                sheetTipBoxStyle = new GUIStyle(GUI.skin.box)
                {
                    richText = true,
                    wordWrap = true,
                    fontSize = 12,
                    alignment = TextAnchor.MiddleLeft,
                    padding = new RectOffset(8, 8, 5, 5),
                    margin = new RectOffset(2, 2, 2, 2),
                };
                sheetTipBoxStyle.normal.background = MakeSolidTex(new Color(0.13f, 0.16f, 0.12f, 0.96f));
                sheetTipBoxStyle.normal.textColor = new Color(0.86f, 0.91f, 0.81f);
            }
            if (cardHeaderStyle == null)
            {
                cardHeaderStyle = new GUIStyle(GUI.skin.label)
                {
                    richText = true,
                    wordWrap = true,
                    fontSize = 14,
                };
            }
            if (cardBoxStyle == null)
            {
                cardBoxStyle = new GUIStyle(GUI.skin.box)
                {
                    padding = new RectOffset(10, 10, 8, 8),
                    margin = new RectOffset(2, 2, 4, 4),
                };
                cardBoxStyle.normal.background = MakeSolidTex(new Color(0.13f, 0.16f, 0.21f, 0.96f));
            }
            if (tooltipStyle == null)
            {
                tooltipStyle = new GUIStyle(GUI.skin.box)
                {
                    richText = true,
                    wordWrap = true,
                    fontSize = 12,
                    alignment = TextAnchor.UpperLeft,
                    padding = new RectOffset(9, 9, 7, 7),
                };
                tooltipStyle.normal.background = MakeSolidTex(new Color(0.06f, 0.08f, 0.11f, 0.98f));
                tooltipStyle.normal.textColor = Color.white;
            }
            if (compactRowLabelStyle == null)
            {
                compactRowLabelStyle = new GUIStyle(GUI.skin.label)
                {
                    richText = true,
                    wordWrap = false,
                    fontSize = 11,
                    alignment = TextAnchor.MiddleLeft,
                    padding = new RectOffset(4, 2, 0, 0),
                    margin = new RectOffset(0, 0, 0, 0),
                };
            }
            if (compactBtnStyle == null)
            {
                compactBtnStyle = new GUIStyle(GUI.skin.button)
                {
                    richText = true,
                    fontSize = 10,
                    alignment = TextAnchor.MiddleCenter,
                    padding = new RectOffset(4, 4, 1, 1),
                    margin = new RectOffset(0, 0, 1, 0),
                };
            }
        }

        private void DrawHelpOverlay()
        {
            HeroControlProfile profile = scene.ActiveControlProfile;
            bool rtsActive = scene.IsRtsActiveForCurrentHero;
            float panelH = rtsActive ? 318f : 268f;
            var r = new Rect(16f, 54f, 520f, panelH);
            TrackPointer(r);
            DrawBox(r, new Color(0.08f, 0.10f, 0.12f, 0.94f));
            GUILayout.BeginArea(new Rect(r.x + 12, r.y + 10, r.width - 24, r.height - 20));
            GUILayout.Label($"<b>ULTIMATE FREE MOBA — CONTROLS ({profile.DisplayName})</b>");
            if (profile.SupportsBasicAttack)
            {
                GUILayout.Label($"• [{KeyLabel(ControlCommand.Move)}] ground: Move  |  [{KeyLabel(ControlCommand.AttackOrder)}] enemy: Continuous auto-attack");
                GUILayout.Label($"• [{KeyLabel(ControlCommand.AttackMove)}]: Quick-Cast Attack-Move toward cursor");
            }
            else
            {
                GUILayout.Label($"• [{KeyLabel(ControlCommand.Move)}] ground/enemy: Move ({profile.MovementSummary})");
                GUILayout.Label($"• <color=#ffcf66>Basic Attack & Attack-Move disabled by {profile.DisplayName} hero rules</color>");
            }
            GUILayout.Label($"• [{KeyLabel(ControlCommand.CastQ)} / {KeyLabel(ControlCommand.CastW)} / {KeyLabel(ControlCommand.CastE)} / {KeyLabel(ControlCommand.CastR)}]: Quick-Cast abilities  |  Ctrl+key: Level up");
            if (profile.SupportsStop)
            {
                string stopNote = profile.GetCommandNote(ControlCommand.Stop);
                GUILayout.Label($"• [{KeyLabel(ControlCommand.Stop)}]: Stop — {(string.IsNullOrEmpty(stopNote) ? "cancels movement & basic wind-up" : stopNote)}");
            }
            else
            {
                GUILayout.Label("• <color=#ffcf66>Stop command disabled for this hero control profile</color>");
            }
            GUILayout.Label($"• [{KeyLabel(ControlCommand.ToggleShop)}]: Shop  |  [{KeyLabel(ControlCommand.ToggleHeroSheet)}]: Scaling Cards  |  [{KeyLabel(ControlCommand.ToggleSettings)}]: Settings");
            GUILayout.Label($"• [{KeyLabel(ControlCommand.ToggleCameraLock)}]: Cam Lock (Arrows/edge/MMB pan)  |  [{KeyLabel(ControlCommand.CenterCamera)}]: Center hero");
            if (rtsActive)
            {
                GUILayout.Label($"<color=#78ff9e><b>RTS Multi-Unit Active:</b> Left-Drag box select • [{KeyLabel(ControlCommand.RtsSelectHero)}] Hero • [{KeyLabel(ControlCommand.RtsSelectAllUnits)}] All • [{KeyLabel(ControlCommand.RtsCycleUnit)}] Cycle • [{KeyLabel(ControlCommand.RtsGroup1)}-{KeyLabel(ControlCommand.RtsGroup4)}] Groups (Ctrl+key assigns)</color>");
            }
            GUILayout.EndArea();
        }

        private void TrackPointer(Rect guiRect)
        {
            float s = hudLayout.uiScale > 0.1f ? hudLayout.uiScale : 1f;
            Vector2 guiMouse = new Vector2(Input.mousePosition.x / s, (Screen.height - Input.mousePosition.y) / s);
            if (guiRect.Contains(guiMouse)) PointerOverUi = true;
        }
    }
}
