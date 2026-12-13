using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Moba.LaneSlice
{
    public static class LaneEditor
    {
        private const string ScenePath = "Assets/LaneSlice/Scenes/WoodlandLane.unity";
        private const string DuelScenePath = "Assets/Duel/Scenes/WoodlandDuel.unity";
        private const string MoveScenePath = "Assets/MovementLab/Scenes/MovementLab.unity";
        private const string WindowsBuildDir = "Builds/WindowsLane";

        [MenuItem("Moba/Woodland Lane/Create Scene")]
        public static void CreateLaneScene()
        {
            string dir = Path.GetDirectoryName(ScenePath);
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var lightGo = new GameObject("Directional Light");
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.15f;
            light.color = new Color(1f, 0.96f, 0.88f);
            lightGo.transform.rotation = Quaternion.Euler(52f, -32f, 0f);

            var camGo = new GameObject("Main Camera");
            var cam = camGo.AddComponent<Camera>();
            cam.tag = "MainCamera";
            cam.backgroundColor = new Color(0.11f, 0.14f, 0.12f);
            cam.fieldOfView = 45f;
            camGo.transform.position = new Vector3(0f, 17.5f, -13.2f);
            camGo.transform.rotation = Quaternion.Euler(53f, 0f, 0f);

            var controllerGo = new GameObject("LaneController");
            controllerGo.AddComponent<LaneScene>();

            EditorSceneManager.SaveScene(scene, ScenePath);

            var buildScenes = new List<EditorBuildSettingsScene>
            {
                new EditorBuildSettingsScene(ScenePath, true),
            };
            if (File.Exists(DuelScenePath)) buildScenes.Add(new EditorBuildSettingsScene(DuelScenePath, true));
            if (File.Exists(MoveScenePath)) buildScenes.Add(new EditorBuildSettingsScene(MoveScenePath, true));
            EditorBuildSettings.scenes = buildScenes.ToArray();

            AssetDatabase.SaveAssets();
            Debug.Log($"[LaneEditor] Saved {ScenePath} and registered Build Settings.");
        }

        [MenuItem("Moba/Woodland Lane/Run All Checks")]
        public static void RunAllChecks()
        {
            LaneMatchChecks.Run();
            LaneResourceAndItemChecks.Run();
            LanePerfAndUxChecks.Run();
            LaneNetChecks.Run();
            LaneBattlefieldV2Checks.Run();
            LaneStandardPacingChecks.Run();
            LaneWaveAndStructureChecks.Run();
            LaneJungleVisionObjectiveChecks.Run();
            LaneMajorObjectiveChecks.Run();
            LaneMultiPeerNetChecks.Run();
            LaneBotAndDevToolChecks.Run();
            LaneV041PlayabilityChecks.Run();
            LaneV050Stage1Checks.Run();
            LaneV050Stage2Checks.Run();
            LaneV050Stage3Checks.Run();
            LaneV050Stage4Checks.Run();
            LaneV050Stage5Checks.Run();
            LaneV050Stage6Checks.Run();
            LaneV050Stage7Checks.Run();
            LaneV060Stage1Checks.Run();
            LaneV060Stage2Checks.Run();
            LaneV060Stage2B1Checks.Run();
            LaneV060Stage2B2Checks.Run();
            LaneV060Stage2CChecks.Run();
            LaneV060Stage2DChecks.Run();
            LaneV060Stage3AChecks.Run();
            LaneV060Stage3BChecks.Run();
            LaneV060Stage4AChecks.Run();
            LaneV060Stage4AGrandChecks.Run();
            LaneV060Stage4ARTelemetryChecks.Run();
            LaneV060Stage4ARMigrationChecks.Run();
            Debug.Log("[LaneEditor] All WoodlandLane & Sylvan V2 automated checks PASSED.");
        }

        [MenuItem("Moba/Woodland Lane/Run Stage 7 Balance Suite")]
        public static void RunStage7BalanceSuite()
        {
            LaneV050Stage7BalanceExperiments.Run();
        }

        [MenuItem("Moba/Woodland Lane/Run Stage 6 Batch Sim")]
        public static void RunBatchSim6v6()
        {
            var configs = new List<BatchSimConfig>
            {
                new BatchSimConfig
                {
                    label = "6v6_Mirrored_5001",
                    seed = 5001,
                    matchMode = MatchModeId.SylvanMeridian_6v6,
                    presetKind = RosterPresetKind.SixVsSixMirrored,
                    swapSides = false,
                    referenceMoveSpeed = 2.40f,
                    difficulty = BotDifficulty.Advanced,
                    brainKind = BotBrainKind.V050,
                    personalityVariation = true,
                    maxMatchMinutes = 90f,
                },
                new BatchSimConfig
                {
                    label = "6v6_Asym_5002",
                    seed = 5002,
                    matchMode = MatchModeId.SylvanMeridian_6v6,
                    presetKind = RosterPresetKind.SixVsSixAsymmetricMirrored,
                    swapSides = false,
                    referenceMoveSpeed = 2.40f,
                    difficulty = BotDifficulty.Advanced,
                    brainKind = BotBrainKind.V050,
                    personalityVariation = true,
                    maxMatchMinutes = 90f,
                },
                new BatchSimConfig
                {
                    label = "6v6_AsymSwap_5002",
                    seed = 5002,
                    matchMode = MatchModeId.SylvanMeridian_6v6,
                    presetKind = RosterPresetKind.SixVsSixAsymmetricMirrored,
                    swapSides = true,
                    referenceMoveSpeed = 2.40f,
                    difficulty = BotDifficulty.Advanced,
                    brainKind = BotBrainKind.V050,
                    personalityVariation = true,
                    maxMatchMinutes = 90f,
                },
            };

            List<MatchSimResult> results = LaneMatchSimulator.RunBatch(configs);
            string artifactsDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Artifacts"));
            string matchCsv = Path.Combine(artifactsDir, "batch_sim_stage6_matches.csv");
            string heroCsv = Path.Combine(artifactsDir, "batch_sim_stage6_heroes.csv");
            string jsonPath = Path.Combine(artifactsDir, "batch_sim_stage6.json");
            LaneMatchSimulator.ExportCsv(results, matchCsv, heroCsv);
            LaneMatchSimulator.ExportJson(results, jsonPath);

            for (int i = 0; i < results.Count; i++)
            {
                MatchSimResult r = results[i];
                Debug.Log($"[Stage6BatchSim] {r.label} | Victory={r.completedVictory} ({r.winnerName}) | " +
                          $"Clock={r.matchDurationSeconds / 60f:0.1}m ({r.totalTicks} ticks, {r.msPerTick:0.000} ms/tick) | " +
                          $"K={r.blueKills}v{r.redKills} | StructKilled={r.blueTowersDestroyed}v{r.redTowersDestroyed} | " +
                          $"Siege={r.blueSiegeCaptures}v{r.redSiegeCaptures} Prosp={r.blueProsperityCaptures}v{r.redProsperityCaptures}");
            }
            Debug.Log($"[Stage6BatchSim] Exported CSV/JSON to {artifactsDir}");
        }

        [MenuItem("Moba/Woodland Lane/Run Balance Experiments")]
        public static void RunBalanceExperiments()
        {
            LaneBalanceHarness.RunAll();
        }

        [MenuItem("Moba/Woodland Lane/Run Preview Perf Bench")]
        public static void RunPreviewPerfBench()
        {
            LanePerfBench.RunPreviewPerfBench();
        }

        [Serializable]
        private sealed class RuntimeRouteDto
        {
            public string team;
            public string lane;
            public List<Vec2Dto> pts = new List<Vec2Dto>();
        }

        [Serializable]
        private sealed class RuntimeRouteFileDto
        {
            public List<RuntimeRouteDto> routes = new List<RuntimeRouteDto>();
        }

        [MenuItem("Moba/Woodland Lane/Export Runtime Minion Routes")]
        public static void ExportRuntimeMinionRoutes()
        {
            var outFile = new RuntimeRouteFileDto();
            string[] laneOrder = { "Top", "Mid", "Bot" };
            const float dt = 1f / 30f;

            for (int t = 0; t < 2; t++)
            {
                LaneTeam targetTeam = t == 0 ? LaneTeam.Blue : LaneTeam.Red;
                LaneTuning tuning = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
                var match = new LaneMatch(LaneHeroId.Ogre, LaneHeroId.Miravel, tuning)
                {
                    auditPassiveMinionMarch = true,
                };

                // Advance across -60s pre-game countdown past 0:00 so Wave 1 spawns at Barracks
                for (int i = 0; i < 1810; i++) match.Tick(dt);

                var snap0 = match.Snapshot();
                var trackedIds = new Dictionary<string, int>();
                var trackedRoutes = new Dictionary<string, RuntimeRouteDto>();
                for (int l = 0; l < laneOrder.Length; l++)
                {
                    string lane = laneOrder[l];
                    var dto = new RuntimeRouteDto { team = targetTeam.ToString(), lane = lane };
                    trackedRoutes[lane] = dto;
                    outFile.routes.Add(dto);
                    for (int m = 0; m < snap0.minions.Count; m++)
                    {
                        var ms = snap0.minions[m];
                        if (ms.hp > 0f && ms.team == targetTeam && ms.kind == MinionKind.Melee && ms.laneId == lane)
                        {
                            trackedIds[lane] = ms.id;
                            dto.pts.Add(new Vec2Dto { x = ms.x, y = ms.y });
                            break;
                        }
                    }
                }

                // Sample every 0.5s (15 ticks) across 160s of full march from Barracks to enemy Core
                for (int step = 0; step < 320; step++)
                {
                    for (int sub = 0; sub < 15; sub++) match.Tick(dt);
                    var s = match.Snapshot();
                    for (int l = 0; l < laneOrder.Length; l++)
                    {
                        string lane = laneOrder[l];
                        if (!trackedIds.TryGetValue(lane, out int mid)) continue;
                        for (int m = 0; m < s.minions.Count; m++)
                        {
                            if (s.minions[m].id == mid && s.minions[m].hp > 0f)
                            {
                                trackedRoutes[lane].pts.Add(new Vec2Dto { x = s.minions[m].x, y = s.minions[m].y });
                                break;
                            }
                        }
                    }
                }
            }

            string repoRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            string outPath = Path.Combine(repoRoot, "docs", "map_design", "v2", "runtime_minion_routes.json");
            Directory.CreateDirectory(Path.GetDirectoryName(outPath));
            File.WriteAllText(outPath, JsonUtility.ToJson(outFile, true));
            Debug.Log($"[LaneEditor] Exported {outFile.routes.Count} runtime minion routes to {outPath}.");
        }

        [MenuItem("Moba/Woodland Lane/Build Windows Player")]
        public static void BuildWindows()
        {
            CreateLaneScene();
            if (!Directory.Exists(WindowsBuildDir)) Directory.CreateDirectory(WindowsBuildDir);

            string exePath = Path.Combine(WindowsBuildDir, "WoodlandLane.exe");
            var opts = new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = exePath,
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None,
            };

            BuildReport report = BuildPipeline.BuildPlayer(opts);
            if (report.summary.result != BuildResult.Succeeded)
            {
                throw new InvalidOperationException($"Windows build failed: {report.summary.result}");
            }

            string howTo =
@"ULTIMATE FREE MOBA — Woodland Lane & The Sylvan Meridian (" + LaneUpdater.BuildVersion + @") — HOW TO PLAY

1. BATTLEFIELD MODES & FLEXIBLE ROSTERS (LOBBY):
   - Quick Testing (Woodland Lane): Preserved fast 1v1 sandbox (Level 6, 3/3/3/2 ranks, outer tower ends match).
   - Standard 1-Lane (196u x 64u): Full Level 22 Core-victory pacing with 4 Safe camps + Prosperity pit + River Wanderers.
   - Standard 2-Lane (220u x 104u): Top Solo & Bot Duo lanes, 8 Safe/Adv camps, Siege (North) & Prosperity (South) pits, T1->T2->T3->Barracks->T4->Core chain.
   - Sylvan Meridian V2 (6v6): Full 3-lane hourglass battlefield (T1->T2->T3->Rax->T4->Core, 10 jungle camps, destructible/regrowing trees, 3-tier elevation, +10% High-Ground sight, zero uphill misses).
   - Flexible 6v6 & Custom Rosters: Pick 6v6 Mirrored, 6v6 Asymmetric Mirrored, 6v6 Custom, 6v6 Spectate, 1v1, 2v2, Swap Team Sides, Match Seed, Bot Personality Variation, and per-slot Hero/Role/Difficulty/Brain selectors for up to 12 actors via Unity Relay or Direct TCP (:47777).

2. STANDARD PACING, BALANCE, VISION & OBJECTIVES (v0.5.0):
   - Provisional v0.5.0 Standard Balance: Separated L22 natural stat growth profiles, item-only Movement Speed diminishing returns, tiered T1-T4/Barracks/Core defenses & Catapult structure bonus, match-time monster scaling, Standard item cost scaling, and multi-layer FoW bot AI.
   - Reference Movement: 2.40 u/s deliberate baseline (speed presets in [F9] Dev Panel for testing). Leaving Fountain grants temporary Fountain Rush speed.
   - Progression & Recall: Level 22 max (6/6/6/4 ranks at 1/3/5/7/9/11 & 6/11/16/21). [T] channels a 10s free Recall to Fountain (10% HP/s + 15% Mana/s). Base Shop supports 100% LIFO [Undo] before leaving Fountain or acting.
   - Permanent Starter Slot: Buy any 350g starter at -60s (301-308) before Base Gates unlock at -30s (Quick Testing preserves 180-250g legacy starters).
   - Fog of War & Wards: [4] Observer Ward (vision) and [5] stationary Sentry Ward (true sight inside allied vision) share 2 team-independent charges (max 2 active).
   - Major Objectives: River Wanderers roam & flee (river vision); Prosperity (South 10:00) grants team Gold+XP; Siege (North 20:00) grants empowering team wave buff. Slaying opens the 99% Killer Claim binary capture pit (2.0s secure, ~18s full reversal, frozen 1vN contest).

3. CONTROLS (CUSTOMIZABLE IN [F10 / SETTINGS]):
   - Right-Click ground: Move  |  Right-Click enemy: Auto-attack (Ogre approaches instead)
   - [A]: Attack-Move  |  [S]: Stop  |  [Q / W / E / R]: Cast ([Ctrl+key] or [+] to level up)
   - [F]: Timing Check (Bomb Planter [R] Barricade Run & crossing enemy barricades)
   - [4 / 5]: Observer / Sentry Ward  |  [T]: 10s Recall  |  [C]: Hero Guide  |  [B]: Shop
   - [Tab]: 12-Hero Scoreboard  |  Camera: Unlocked at start & centered on spawn; Screen-edge / Arrows / MMB drag pan, Left-Click/Drag minimap repositions camera, [Space] centers hero, [Y] toggles Lock/Free Cam.
   - Spectator Mode: Omniscient / Blue FoW / Red FoW toggle, [Space] Pause/Resume, Step +1, 0.5x-8x speed, Follow Lock/FreeCam, and 12-hero focus buttons.
   - [F9]: Developer Controls & optional AI Diagnostics overlay (disabled in multiplayer)  |  [F10]: Personal Settings & Item Compendium in Top Bar.

4. SIX PLAYABLE HEROES, RESOURCE SYSTEM & GLOBAL ATTACK SPEED:
   - Global Attack Speed: EffectiveAS = sqrt(1 + 2.4 * BonusAS) (unbounded diminishing returns, zero universal STR/AGI/INT bonuses).
   - Ogre (Resourceless): No basic attacks; CC-immune during casts; STR scales Q outer width, W knockback, E radius, stuns, and R size area multiplier.
   - Miravel (Hero Luis — Mana): Heal Power scales Passive aura/enemy regen drain (can turn negative for real HP loss!), Q orb, and R amps; W decoy stealth, E stealth-safe curse ward, R continuous Mana sanctum.
   - Old Man Swordsman (Resourceless): Asymmetric Twin-Blade chaining W Stance Temper -> E Vital Draw; Q slow arc; R execute dash.
   - Chain Laser Shooter (Mana): Endless bouncing basic lasers (INT hop/stacks); Q laser pierce; W overlapping slow zones; E stun decoy step-back; R upfront-Mana beam.
   - All-Passive Hero (Resourceless): Purely passive Q/W/E/R stacks (Q hero-basic AS, W PvP-hit Burning Aura, E stationary MS exempt from item DR, R takedown AD); overlapping all 4 triggers Awakening (basic lifesteal, STR Arm/MR, Tenacity, +50% active buff strength amp).
   - Bomb Planter (Mana; W completely free): Hero basics deal 0 immediate dmg and plant 30s delayed bombs (AD dmg, INT radius; planter death defuses all pending bombs); minion/monster last-hits trigger unlimited-chain Farming Explosions; Q mutual push-off, W free wall-hop corridor, E item-HP-scaled reveal/bomb-amp channel, R unstoppable barricade run with [F] timing checks.

5. ONE-CLICK UPDATES & DIRECT DOWNLOAD FALLBACK:
   - In the Lobby bottom bar, click 'Check for Updates' (static manifest avoids GitHub REST API rate limits; SHA-256 + ZIP integrity verified).
   - Direct release URL: https://github.com/MacquePanoramix/MOBA-Project/releases/latest/download/WoodlandLane-Windows.zip
";
            File.WriteAllText(Path.Combine(WindowsBuildDir, "HOW_TO_PLAY.txt"), howTo);
            File.WriteAllText(Path.Combine(WindowsBuildDir, "version.txt"), LaneUpdater.BuildVersion);
            File.WriteAllText(Path.Combine(WindowsBuildDir, "updater_config.json"),
                JsonUtility.ToJson(new LaneUpdater.UpdaterConfig(), true));
            Debug.Log($"[LaneEditor] Build succeeded at {exePath} ({report.summary.totalSize / (1024f * 1024f):0.0} MB).");
        }
    }
}
