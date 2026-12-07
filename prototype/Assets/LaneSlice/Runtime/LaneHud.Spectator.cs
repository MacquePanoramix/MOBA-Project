using System.Collections.Generic;
using UnityEngine;

namespace Moba.LaneSlice
{
    public sealed partial class LaneHud
    {
        private readonly List<BotPingMessage> diagBusPingsScratch = new List<BotPingMessage>(16);

        partial void DrawSpectatorBar()
        {
            if (!scene.IsSpectator || snap == null || snap.gameOver) return;
            EnsureStyles();

            Rect sr = hudLayout.spectatorBar.width > 100f
                ? hudLayout.spectatorBar
                : new Rect(10f, snap.isStandardMode ? 72f : 48f, Mathf.Min(1220f, hudLayout.uiW - 20f), 54f);
            TrackPointer(sr);
            DrawBox(sr, new Color(0.07f, 0.11f, 0.16f, 0.94f));

            GUILayout.BeginArea(new Rect(sr.x + 6f, sr.y + 3f, sr.width - 12f, sr.height - 6f));

            // Row 1: Vision Mode + Playback + Follow + Overlays
            GUILayout.BeginHorizontal();
            GUILayout.Label("<b><color=#88e2ff>SPECTATOR</color></b>", GUILayout.Width(96f));

            foreach (var vm in new[]
            {
                (SpectatorVisionMode.Omniscient, "Omniscient", 76f),
                (SpectatorVisionMode.BlueTeam, "Blue FoW", 66f),
                (SpectatorVisionMode.RedTeam, "Red FoW", 62f),
            })
            {
                GUI.backgroundColor = scene.SpectatorVision == vm.Item1
                    ? (vm.Item1 == SpectatorVisionMode.BlueTeam ? new Color(0.32f, 0.72f, 1f) : (vm.Item1 == SpectatorVisionMode.RedTeam ? new Color(1f, 0.45f, 0.40f) : new Color(0.42f, 0.92f, 0.58f)))
                    : Color.white;
                if (GUILayout.Button(vm.Item2, compactBtnStyle, GUILayout.Width(vm.Item3), GUILayout.Height(21f)))
                {
                    scene.SetSpectatorVision(vm.Item1);
                }
            }
            GUI.backgroundColor = Color.white;
            GUILayout.Space(8f);

            GUI.backgroundColor = scene.SimPaused ? new Color(1f, 0.68f, 0.28f) : Color.white;
            if (GUILayout.Button(scene.SimPaused ? "Resume [Spc]" : "Pause [Spc]", compactBtnStyle, GUILayout.Width(84f), GUILayout.Height(21f)))
            {
                scene.SimPaused = !scene.SimPaused;
            }
            GUI.backgroundColor = Color.white;
            if (GUILayout.Button("Step +1", compactBtnStyle, GUILayout.Width(54f), GUILayout.Height(21f)))
            {
                scene.RequestSingleStep();
            }
            foreach (float mult in new[] { 0.5f, 1f, 2f, 4f, 8f })
            {
                GUI.backgroundColor = !scene.SimPaused && Mathf.Abs(scene.DevTimeScale - mult) < 0.08f
                    ? new Color(0.95f, 0.80f, 0.40f)
                    : Color.white;
                if (GUILayout.Button(mult < 1f ? ".5x" : $"{mult:0}x", compactBtnStyle, GUILayout.Width(30f), GUILayout.Height(21f)))
                {
                    scene.SetDevTimeScale(mult);
                }
            }

            GUILayout.FlexibleSpace();
            GUI.backgroundColor = scene.SpectatorFollowLocked ? new Color(0.45f, 0.90f, 0.65f) : Color.white;
            if (GUILayout.Button(scene.SpectatorFollowLocked ? "Follow: LOCKED" : "Follow: FreeCam", compactBtnStyle, GUILayout.Width(104f), GUILayout.Height(21f)))
            {
                scene.ToggleSpectatorFollow();
            }
            GUI.backgroundColor = ScoreboardOpen ? new Color(0.45f, 0.78f, 1f) : Color.white;
            if (GUILayout.Button("[Tab] Scoreboard", compactBtnStyle, GUILayout.Width(104f), GUILayout.Height(21f)))
            {
                ScoreboardOpen = !ScoreboardOpen;
            }
            GUI.backgroundColor = AiDiagnosticsOpen ? new Color(0.45f, 0.92f, 0.65f) : Color.white;
            if (GUILayout.Button("[F9] AI Diag", compactBtnStyle, GUILayout.Width(84f), GUILayout.Height(21f)))
            {
                DebugBarOpen = true;
                AiDiagnosticsOpen = !AiDiagnosticsOpen;
                scene.RefreshWorldDiagnosticsVisual();
            }
            GUI.backgroundColor = Color.white;
            GUILayout.EndHorizontal();

            // Row 2: 12-Hero Team Selection
            GUILayout.BeginHorizontal();
            for (int i = 0; i < snap.heroes.Count; i++)
            {
                HeroSnap h = snap.heroes[i];
                bool sel = h.id == scene.SpectatorSelectedHeroId;
                string tag = h.team == LaneTeam.Blue ? "B" : "R";
                string dead = h.phase == LanePhase.Dead ? $" ({h.respawnTimer:0}s)" : string.Empty;
                GUI.backgroundColor = sel
                    ? new Color(1f, 0.86f, 0.34f)
                    : (h.team == LaneTeam.Blue ? new Color(0.32f, 0.72f, 1f) : new Color(1f, 0.45f, 0.40f));
                if (GUILayout.Button($"[{tag}] {LaneNames.ShortName(h.heroId)} L{h.level}{dead}", compactBtnStyle, GUILayout.Height(21f)))
                {
                    bool rightOrAlreadySel = Event.current.button == 1 || sel;
                    scene.SelectSpectatorHero(h.id, enableFollow: rightOrAlreadySel ? !scene.SpectatorFollowLocked : scene.SpectatorFollowLocked);
                }
            }
            GUI.backgroundColor = Color.white;
            GUILayout.EndHorizontal();

            GUILayout.EndArea();
        }

        partial void DrawScoreboardOverlay()
        {
            if (snap == null) return;
            EnsureStyles();
            scene.GetEffectiveVision(out bool revealAll, out LaneTeam viewTeam);

            Rect r = hudLayout.scoreboard.width > 100f
                ? hudLayout.scoreboard
                : new Rect(14f, 60f, Mathf.Min(1160f, hudLayout.uiW - 28f), Mathf.Min(580f, hudLayout.uiH - 230f));
            TrackPointer(r);
            DrawBox(r, new Color(0.06f, 0.08f, 0.11f, 0.96f));

            int blueKills = 0, redKills = 0, blueGold = 0, redGold = 0, blueStruct = 0, redStruct = 0;
            for (int i = 0; i < snap.heroes.Count; i++)
            {
                HeroSnap hs = snap.heroes[i];
                if (hs.team == LaneTeam.Blue) { blueKills += hs.kills; blueGold += hs.totalGoldEarned > 0 ? hs.totalGoldEarned : hs.gold; }
                else { redKills += hs.kills; redGold += hs.totalGoldEarned > 0 ? hs.totalGoldEarned : hs.gold; }
            }
            for (int i = 0; i < snap.towers.Count; i++)
            {
                if (!snap.towers[i].alive) continue;
                if (snap.towers[i].team == LaneTeam.Blue) blueStruct++;
                else redStruct++;
            }

            GUILayout.BeginArea(new Rect(r.x + 12f, r.y + 10f, r.width - 24f, r.height - 20f));
            GUILayout.BeginHorizontal();
            float absT = Mathf.Abs(snap.matchTime);
            string clk = $"{(snap.matchTime < 0f ? "-" : "")}{Mathf.FloorToInt(absT / 60f):00}:{Mathf.FloorToInt(absT % 60f):00}";
            GUILayout.Label($"<b><size=15>MATCH SCOREBOARD ({clk})</size></b>  •  " +
                            $"<color=#6bb8ff>BLUE {blueKills} Kills ({blueGold}g, {blueStruct} Struct)</color>  vs  " +
                            $"<color=#ff7870>RED {redKills} Kills ({redGold}g, {redStruct} Struct)</color>", cardHeaderStyle);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Close [Tab]", GUILayout.Width(96f), GUILayout.Height(22f))) ScoreboardOpen = false;
            GUILayout.EndHorizontal();

            if (snap.majorObjectives != null && snap.majorObjectives.Count > 0)
            {
                string objSummary = "<b>Objectives:</b> ";
                for (int i = 0; i < snap.majorObjectives.Count; i++)
                {
                    MajorObjectiveSnap mo = snap.majorObjectives[i];
                    string upTag = mo.upcomingBlessingId > 0 && !string.IsNullOrEmpty(mo.upcomingBlessingName)
                        ? $" [{mo.upcomingBlessingName}]"
                        : string.Empty;
                    objSummary += $"{mo.kind}={mo.phase}{upTag}  ";
                }
                objSummary += $"| SiegeBuff B:{snap.blueSiegeBuffTimer:0}s R:{snap.redSiegeBuffTimer:0}s";
                GUILayout.Label(objSummary, sheetTextStyle);
            }
            string bBless = FormatTeamBlessingNames(snap.blueProsperityBlessings, snap.blueSiegeBlessingId, snap.blueSiegeBuffTimer);
            string rBless = FormatTeamBlessingNames(snap.redProsperityBlessings, snap.redSiegeBlessingId, snap.redSiegeBuffTimer);
            if (!string.IsNullOrEmpty(bBless) || !string.IsNullOrEmpty(rBless))
            {
                GUILayout.Label(
                    $"<b>Blessings:</b>  <color=#6bb8ff>Blue:</color> {(string.IsNullOrEmpty(bBless) ? "None" : bBless)}   •   <color=#ff7870>Red:</color> {(string.IsNullOrEmpty(rBless) ? "None" : rBless)}",
                    sheetTextStyle);
            }
            GUILayout.Space(6f);

            scoreboardScroll = GUILayout.BeginScrollView(scoreboardScroll);
            GUILayout.BeginHorizontal();
            void DrawTeamTable(LaneTeam team, string title, string colorHex)
            {
                GUILayout.BeginVertical("box");
                GUILayout.Label($"<b><color={colorHex}>{title}</color></b>", cardHeaderStyle);
                for (int i = 0; i < snap.heroes.Count; i++)
                {
                    HeroSnap hs = snap.heroes[i];
                    if (hs.team != team) continue;
                    bool showFull = revealAll || hs.team == viewTeam || (viewTeam == LaneTeam.Blue ? hs.visibleToBlue : hs.visibleToRed);

                    string roleTag = string.Empty;
                    for (int bi = 0; bi < scene.ActiveBots.Count; bi++)
                    {
                        if (scene.ActiveBots[bi].ActorHeroId == hs.id)
                        {
                            roleTag = $" [{BotRoleUtil.ShortLabel(scene.ActiveBots[bi].Role)}]";
                            break;
                        }
                    }

                    GUILayout.BeginHorizontal();
                    string deadTag = hs.phase == LanePhase.Dead ? $" <color=#ff8888>({hs.respawnTimer:0}s)</color>" : "";
                    GUILayout.Label($"<b>{LaneNames.ShortName(hs.heroId)}</b>{roleTag} L{hs.level}{deadTag}", compactRowLabelStyle, GUILayout.Width(164f));
                    GUILayout.Label($"{hs.kills}/{hs.deaths}/{hs.assists}", compactRowLabelStyle, GUILayout.Width(52f));
                    GUILayout.Label($"CS:{hs.creepScore} JG:{hs.monsterKills}", compactRowLabelStyle, GUILayout.Width(82f));
                    GUILayout.Label(showFull ? $"{hs.gold}g ({hs.totalGoldEarned})" : "?g", compactRowLabelStyle, GUILayout.Width(86f));
                    GUILayout.Label(showFull ? $"Dmg:{Mathf.RoundToInt(hs.damageDealtToHeroes)}" : "Dmg:?", compactRowLabelStyle, GUILayout.Width(66f));

                    // Starter + 6 regular item icons
                    if (showFull)
                    {
                        if (hs.starterItemId > 0)
                        {
                            GUILayout.Label(LaneItemIcons.GetIcon(hs.starterItemId), GUILayout.Width(18f), GUILayout.Height(18f));
                        }
                        for (int sl = 0; sl < LaneItems.MaxSlots; sl++)
                        {
                            int itemId = hs.items[sl];
                            if (itemId > 0)
                            {
                                GUILayout.Label(LaneItemIcons.GetIcon(itemId), GUILayout.Width(18f), GUILayout.Height(18f));
                            }
                        }
                    }
                    else
                    {
                        GUILayout.Label("<color=#7a8896>(In Fog)</color>", compactRowLabelStyle);
                    }
                    GUILayout.FlexibleSpace();
                    GUILayout.EndHorizontal();
                }
                GUILayout.EndVertical();
            }

            DrawTeamTable(LaneTeam.Blue, "BLUE TEAM", "#6bb8ff");
            DrawTeamTable(LaneTeam.Red, "RED TEAM", "#ff7870");
            GUILayout.EndHorizontal();
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        partial void DrawAiDiagnosticsPanel()
        {
            if (snap == null) return;
            EnsureStyles();

            Rect pr = hudLayout.aiDiag.width > 100f
                ? hudLayout.aiDiag
                : new Rect(hudLayout.uiW - 378f, scene.IsSpectator ? 132f : 144f, 368f, Mathf.Min(470f, hudLayout.uiH - 280f));
            TrackPointer(pr);
            DrawBox(pr, new Color(0.06f, 0.09f, 0.13f, 0.95f));

            GUILayout.BeginArea(new Rect(pr.x + 8f, pr.y + 8f, pr.width - 16f, pr.height - 16f));
            GUILayout.BeginHorizontal();
            GUILayout.Label("<b><color=#78ff9e>AI DIAGNOSTICS [F9]</color></b>", cardHeaderStyle);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("X", compactBtnStyle, GUILayout.Width(24f), GUILayout.Height(20f)))
            {
                AiDiagnosticsOpen = false;
                scene.RefreshWorldDiagnosticsVisual();
            }
            GUILayout.EndHorizontal();

            var bots = scene.ActiveBots;
            if (bots == null || bots.Count == 0)
            {
                GUILayout.Label("No active AI bots in this session.", sheetTextStyle);
                GUILayout.EndArea();
                return;
            }

            if (InspectedBotHeroId <= 0 && scene.SpectatorSelectedHeroId > 0)
            {
                InspectedBotHeroId = scene.SpectatorSelectedHeroId;
            }

            GUILayout.BeginHorizontal();
            for (int i = 0; i < bots.Count; i++)
            {
                LaneBot b = bots[i];
                bool sel = b.ActorHeroId == InspectedBotHeroId || (InspectedBotHeroId <= 0 && i == 0);
                if (sel) InspectedBotHeroId = b.ActorHeroId;
                GUI.backgroundColor = sel
                    ? new Color(1f, 0.86f, 0.34f)
                    : (b.Team == LaneTeam.Blue ? new Color(0.32f, 0.72f, 1f) : new Color(1f, 0.45f, 0.40f));
                if (GUILayout.Button($"{(b.Team == LaneTeam.Blue ? "B" : "R")}{b.ActorHeroId}", compactBtnStyle, GUILayout.Height(19f)))
                {
                    InspectedBotHeroId = b.ActorHeroId;
                    scene.RefreshWorldDiagnosticsVisual();
                }
            }
            GUI.backgroundColor = Color.white;
            GUILayout.EndHorizontal();

            LaneBot chosen = bots[0];
            for (int i = 0; i < bots.Count; i++)
            {
                if (bots[i].ActorHeroId == InspectedBotHeroId) { chosen = bots[i]; break; }
            }

            BotDiagnosticState d = chosen.Diagnostics;
            BotPersonality per = chosen.Personality;
            string nextItemName = d.nextTargetItemId > 0 && LaneItems.TryGet(d.nextTargetItemId, out LaneItemDef itemDef)
                ? itemDef.Name
                : "-";

            aiDiagScroll = GUILayout.BeginScrollView(aiDiagScroll);
            GUILayout.Label($"<b>Bot #{chosen.ActorHeroId}</b> ({chosen.Team} {LaneNames.ShortName(d.heroId)}) • Role: <b>{BotRoleUtil.ShortLabel(chosen.Role)}</b>", sheetTextStyle);
            GUILayout.Label($"Difficulty: {chosen.Difficulty} • Brain: {chosen.BrainKind} • Seed: {per.seed}", sheetTextStyle);
            GUILayout.Label($"Personality: Agg {per.aggression:0.00} Risk {per.riskTolerance:0.00} Farm {per.farmingPreference:0.00} Coop {per.teamCooperation:0.00} Roam {per.roamingPreference:0.00}", sheetTextStyle);
            GUILayout.Space(3f);
            GUILayout.Label($"<b>Goal:</b> <color=#ffe066>{d.currentGoal}</color> ({d.goalScore:0.00}) Age:{d.goalCommitAge:0.0}s Sw:{d.goalSwitchCount}", sheetTextStyle);
            GUILayout.Label($"<b>Last Abandon:</b> {(string.IsNullOrEmpty(d.lastAbandonReason) ? "-" : d.lastAbandonReason)}", sheetTextStyle);
            GUILayout.Label($"<b>Top Utility:</b> {d.topUtilitySummary}", sheetTextStyle);
            GUILayout.Label($"<b>Tactical:</b> {d.tacticalAction} | <b>Stance:</b> {d.fightStance}", sheetTextStyle);
            GUILayout.Label($"<b>Target ID:</b> {d.selectedTargetId} • <b>Route Goal:</b> ({d.goalTargetPos.x:0.0}, {d.goalTargetPos.y:0.0})", sheetTextStyle);
            GUILayout.Label($"<b>Threat:</b> {d.localThreatScore:0.00} • <b>Vis/Known Enemies:</b> {d.visibleEnemyCount}/{d.knownEnemyCount}", sheetTextStyle);
            GUILayout.Label($"<b>Build:</b> {d.buildArchetype} → <b>Next:</b> {nextItemName}", sheetTextStyle);
            GUILayout.Label($"<b>Kit State:</b> {d.heroDecisionState}", sheetTextStyle);
            GUILayout.Label($"<b>Perf:</b> CSAtt={d.lastHitAttempts} Dodge={d.dodgesAttempted} Skill={d.skillshotsCast} WindKeep={d.windupsPreserved} Timing={d.timingChecksPassed}/{d.timingChecksTotal} Idle={d.idleTimeSeconds:0.0}s", sheetTextStyle);

            BotTeamCommBus bus = chosen.Team == LaneTeam.Blue ? scene.BlueBotComms : scene.RedBotComms;
            if (bus != null && snap != null)
            {
                bus.GetActivePings(snap.matchTime, diagBusPingsScratch);
                GUILayout.Space(3f);
                GUILayout.Label($"<b>Team Comm Bus ({diagBusPingsScratch.Count}):</b>", sheetTextStyle);
                for (int pi = 0; pi < diagBusPingsScratch.Count && pi < 4; pi++)
                {
                    BotPingMessage pm = diagBusPingsScratch[pi];
                    GUILayout.Label($"  • H{pm.senderHeroId} {pm.kind} @ {pm.laneId} ({pm.location.x:0},{pm.location.y:0})", sheetTextStyle);
                }
            }
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }
    }
}
