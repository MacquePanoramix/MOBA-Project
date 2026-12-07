using System;
using System.Collections.Generic;
using UnityEngine;

namespace Moba.LaneSlice
{
    public static class LaneV060Stage3BChecks
    {
        private static readonly (int w, int h)[] Resolutions =
        {
            (1280, 720),
            (1600, 900),
            (1920, 1080),
            (2560, 1440),
            (2560, 1080),
            (3440, 1440),
        };

        public static void Run()
        {
            CheckResolutionScalingInvariants();
            CheckNonOverlappingHudLayoutAcrossResolutions();
            CheckHeroGuideTinyCoefficientsAndStage3ABombW();
            CheckLaneWorldAndVfxSmokeAcrossAllHeroes();
            CheckMinimapPixelBoundsWithinScreen();
            Debug.Log("[LaneV060Stage3BChecks] All 5 Stage 3B UI, scaling, guide & 3D visual checks passed.");
        }

        private static void CheckResolutionScalingInvariants()
        {
            for (int i = 0; i < Resolutions.Length; i++)
            {
                (int sw, int sh) = Resolutions[i];
                Vector2 logical = LaneUiScale.LogicalSize(sw, sh, out float scale);
                Assert(scale >= LaneUiScale.MinScale - 0.0001f && scale <= LaneUiScale.MaxScale + 0.0001f,
                    $"UI scale out of clamp bounds at {sw}x{sh}: {scale}");
                Assert(logical.x >= 1439.5f && logical.y >= 809.5f,
                    $"Logical canvas too small at {sw}x{sh}: {logical.x:0.0}x{logical.y:0.0}");
            }
        }

        private static void CheckNonOverlappingHudLayoutAcrossResolutions()
        {
            for (int i = 0; i < Resolutions.Length; i++)
            {
                (int sw, int sh) = Resolutions[i];
                MatchHudRects layout = LaneHudLayout.ComputeMatchLayout(
                    sw,
                    sh,
                    isStandardMode: true,
                    isSpectator: true,
                    hasActiveCaptureBar: true,
                    hasActiveBlessings: true,
                    hasRtsUnits: true,
                    debugOpen: true,
                    aiDiagOpen: true,
                    mapHalfLength: 160f,
                    mapHalfWidth: 100f);

                Rect[] hudPanels =
                {
                    layout.topBar,
                    layout.blessingsStrip,
                    layout.objectiveStrip,
                    layout.captureBar,
                    layout.spectatorBar,
                    layout.debugBar,
                    layout.aiDiag,
                    layout.minimap,
                    layout.bottomDock,
                    layout.rtsBar,
                };
                string[] hudNames =
                {
                    "topBar", "blessingsStrip", "objectiveStrip", "captureBar",
                    "spectatorBar", "debugBar", "aiDiag", "minimap", "bottomDock", "rtsBar"
                };

                for (int a = 0; a < hudPanels.Length; a++)
                {
                    AssertInsideCanvas(hudPanels[a], layout.uiW, layout.uiH, $"{hudNames[a]}@{sw}x{sh}");
                    for (int b = a + 1; b < hudPanels.Length; b++)
                    {
                        Assert(!OverlapsMeaningfully(hudPanels[a], hudPanels[b]),
                            $"HUD overlap between {hudNames[a]} {hudPanels[a]} and {hudNames[b]} {hudPanels[b]} at {sw}x{sh}");
                    }
                }

                // Active modal/drawer panels must clear top header stack, bottom dock, and RTS selection bar.
                AssertInsideCanvas(layout.drawer, layout.uiW, layout.uiH, $"drawer@{sw}x{sh}");
                Assert(!OverlapsMeaningfully(layout.drawer, layout.topBar), $"drawer overlaps topBar at {sw}x{sh}");
                Assert(!OverlapsMeaningfully(layout.drawer, layout.bottomDock), $"drawer overlaps bottomDock at {sw}x{sh}");
                Assert(!OverlapsMeaningfully(layout.drawer, layout.rtsBar), $"drawer overlaps rtsBar at {sw}x{sh}");

                AssertInsideCanvas(layout.scoreboard, layout.uiW, layout.uiH, $"scoreboard@{sw}x{sh}");
                Assert(!OverlapsMeaningfully(layout.scoreboard, layout.topBar), $"scoreboard overlaps topBar at {sw}x{sh}");
                Assert(!OverlapsMeaningfully(layout.scoreboard, layout.bottomDock), $"scoreboard overlaps bottomDock at {sw}x{sh}");
            }
        }

        private static void CheckHeroGuideTinyCoefficientsAndStage3ABombW()
        {
            var tinyLin = new StatFormula(10f, 2f, ScalingCurve.Linear, 0.0035f, 0f);
            string tinyFmt = LaneHeroSheet.FormatFormula(tinyLin, "INT", "dmg");
            Assert(tinyFmt.Contains("0.0035"), $"Expected tiny linear coeff 0.0035 in '{tinyFmt}'");
            string tinyMath = LaneHeroSheet.FormatExactMath(tinyLin, "INT", "dmg");
            Assert(tinyMath.Contains("0.0035"), $"Expected tiny linear coeff in exact math '{tinyMath}'");

            var tinyPct = new StatFormula(0.10f, 0.02f, ScalingCurve.Linear, 0.0040f, 0f);
            string tinyPctFmt = LaneHeroSheet.FormatFormula(tinyPct, "INT", asPercent: true);
            Assert(tinyPctFmt.Contains("0.4%"), $"Expected 0.4% (not rounded away) in '{tinyPctFmt}'");

            LaneTuning sylvan = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            LaneHeroSheet.HeroGuideData bombGuide = LaneHeroSheet.BuildHeroGuide(LaneHeroId.BombPlanter, sylvan);
            LaneHeroSheet.AbilityCardData bombW = null;
            for (int i = 0; i < bombGuide.Cards.Count; i++)
            {
                if (bombGuide.Cards[i].Slot == LaneAbilitySlot.W)
                {
                    bombW = bombGuide.Cards[i];
                    break;
                }
            }
            Assert(bombW != null, "BombPlanter W card missing.");
            Assert(bombW.MetaRight.Contains("14.0s") || bombW.PlainDescription.Contains("remains in place") || bombW.PlainDescription.Contains("remain in place"),
                $"BombPlanter W card missing Stage 3A behavior: Meta='{bombW.MetaRight}', Desc='{bombW.PlainDescription}'");
            for (int r = 0; r < bombW.ScalingRows.Count; r++)
            {
                Assert(!bombW.ScalingRows[r].AffectedProperty.Contains("Opposite-side duration"),
                    "Stage 3A fixed 4s BombPlanter [W] should not claim INT duration scaling.");
            }

            LaneHeroId[] heroes =
            {
                LaneHeroId.Ogre,
                LaneHeroId.Miravel,
                LaneHeroId.Swordsman,
                LaneHeroId.LaserShooter,
                LaneHeroId.AllPassive,
                LaneHeroId.BombPlanter,
            };
            for (int hi = 0; hi < heroes.Length; hi++)
            {
                LaneHeroSheet.HeroGuideData g = LaneHeroSheet.BuildHeroGuide(heroes[hi], sylvan);
                Assert(g.Cards.Count >= 4, $"Hero guide {heroes[hi]} should expose full kit cards.");
                for (int c = 0; c < g.Cards.Count; c++)
                {
                    for (int s = 0; s < g.Cards[c].ScalingRows.Count; s++)
                    {
                        Assert(!string.IsNullOrEmpty(g.Cards[c].ScalingRows[s].SummaryText),
                            $"Missing ScalingRow.SummaryText on {heroes[hi]} card {g.Cards[c].KeyBadge}");
                    }
                }
            }
        }

        private static void CheckLaneWorldAndVfxSmokeAcrossAllHeroes()
        {
            LaneTuning t = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            t.openingPrepSeconds = 0f;
            t.gateOpenSeconds = 0f;
            List<MatchRosterSlot> roster = LaneMatchPresets.BuildEqualTeamRoster(
                6,
                MatchModeId.SylvanMeridian_6v6,
                BotDifficulty.Advanced,
                BotBrainKind.V060,
                allBots: true);
            var m = new LaneMatch(roster, t) { MatchSeed = 3201 };
            m.Tick(1f / 30f);

            var world = new LaneWorld(m.Map, Vector3.zero, buildEnvironment: false, enableAudio: false);
            try
            {
                LaneSnapshot snap = m.Snapshot();
                snap.events.Add(new VisualEventSnap { kind = LaneEventKind.BombPlant, x = 5f, y = 2f, value = 1f });
                snap.events.Add(new VisualEventSnap { kind = LaneEventKind.RecallInterrupted, x = -10f, y = 0f, value = 1f });
                snap.events.Add(new VisualEventSnap { kind = LaneEventKind.ObjectiveBlessingAnnounced, x = 0f, y = 30f, value = 1f });
                snap.events.Add(new VisualEventSnap { kind = LaneEventKind.ObjectiveBlessingClaimed, x = 0f, y = -30f, value = 1f });
                snap.events.Add(new VisualEventSnap { kind = LaneEventKind.TowerPlateBroken, x = -40f, y = 0f, value = 1f });

                world.ApplySnapshot(snap, LaneTeam.Blue, t, hoveredEntityId: 0, selectedUnitIds: null, revealAll: true, localActorHeroId: 1);
                world.ApplySnapshot(snap, LaneTeam.Blue, t, hoveredEntityId: 0, selectedUnitIds: null, revealAll: true, localActorHeroId: 1);
            }
            finally
            {
                world.Dispose();
            }
        }

        private static void CheckMinimapPixelBoundsWithinScreen()
        {
            for (int i = 0; i < Resolutions.Length; i++)
            {
                (int sw, int sh) = Resolutions[i];
                MatchHudRects layout = LaneHudLayout.ComputeMatchLayout(
                    sw, sh, true, false, false, false, false, false, false, 160f, 100f);
                Rect pxRect = LaneUiScale.ToScreenPixels(layout.minimap, layout.uiScale);
                Assert(pxRect.xMin >= 0f && pxRect.yMin >= 0f && pxRect.xMax <= sw + 0.5f && pxRect.yMax <= sh + 0.5f,
                    $"Minimap pixel bounds {pxRect} escaped {sw}x{sh}");
                Assert(pxRect.width >= 150f && pxRect.height >= 75f,
                    $"Minimap pixel size unexpectedly tiny at {sw}x{sh}: {pxRect.size}");
            }
        }

        private static bool OverlapsMeaningfully(Rect a, Rect b)
        {
            if (a.width <= 0.1f || a.height <= 0.1f || b.width <= 0.1f || b.height <= 0.1f) return false;
            float ox = Mathf.Min(a.xMax, b.xMax) - Mathf.Max(a.xMin, b.xMin);
            float oy = Mathf.Min(a.yMax, b.yMax) - Mathf.Max(a.yMin, b.yMin);
            return ox > 1.0f && oy > 1.0f;
        }

        private static void AssertInsideCanvas(Rect r, float uiW, float uiH, string tag)
        {
            if (r.width <= 0.1f || r.height <= 0.1f) return;
            Assert(r.xMin >= -0.5f && r.yMin >= -0.5f && r.xMax <= uiW + 0.5f && r.yMax <= uiH + 0.5f,
                $"{tag} escaped logical canvas {uiW:0.0}x{uiH:0.0}: {r}");
        }

        private static void Assert(bool cond, string msg)
        {
            if (!cond) throw new Exception("[LaneV060Stage3BChecks] " + msg);
        }
    }
}
