using System;
using System.Collections.Generic;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Moba.LaneSlice
{
    /// <summary>
    /// Stage 2B-1 Verification Suite (#22 — Foundational Battlefield Reliability):
    /// 1) Automated BattlefieldGeometryValidator (0 errors on Sylvan &amp; QuickTesting) + merged S1-Mid Bastion W traversal
    /// 2) 3D surface rebuild &amp; lit low-poly 3D bush parity (vertexMat shader, height >= 0.55f, clipped river water, cuttable tree variant)
    /// 3) Minion crowd progression across Top/Bot curves, barricade blocking &amp; intentional hero body-blocking (0 passthrough, 0 deadlocks)
    /// 4) Deterministic melee minion reach &amp; windup hit-validation (start envelope, mid-windup flee cancel, mid-windup kill cancel, ranged/catapult intact)
    /// </summary>
    public static class LaneV060Stage2B1Checks
    {
        private const float Dt = 1f / 30f;

        public static void Run()
        {
            CheckGeometryValidatorAndMergedCliffTraversal();
            CheckSylvan3DMeshAnd3DBushParity();
            CheckMinionCrowdProgressionBarricadeAndBodyBlock();
            CheckMeleeMinionReachAndWindupValidation();
            Debug.Log("[LaneV060Stage2B1Checks] All 4 Stage 2B-1 Battlefield, 3D Bush & Minion Combat checks passed.");
        }

        private static void CheckGeometryValidatorAndMergedCliffTraversal()
        {
            LaneTuning sylvanTuning = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            var sylvanMap = new LaneMap(sylvanTuning);
            BattlefieldGeometryReport sylvanReport = LaneBattlefieldGeometryValidator.Validate(sylvanMap);
            Assert(sylvanReport.errors.Count == 0,
                $"Expected 0 Sylvan geometry errors, got {sylvanReport.errors.Count}: {string.Join(" | ", sylvanReport.errors)}");

            LaneTuning quickTuning = LaneRulesetPresets.Create(MatchModeId.QuickTesting_WoodlandLane, 3.75f);
            var quickMap = new LaneMap(quickTuning);
            BattlefieldGeometryReport quickReport = LaneBattlefieldGeometryValidator.Validate(quickMap);
            Assert(quickReport.errors.Count == 0,
                $"Expected 0 QuickTesting geometry errors, got {quickReport.errors.Count}: {string.Join(" | ", quickReport.errors)}");

            // Test Bomb Planter [W] traversal and dynamic return across all 4 merged Safe-to-Mid bastions
            string[] mergedIds =
            {
                "B_safe_s1N_mid_bastion",
                "R_safe_s1N_mid_bastion",
                "B_safe_s1S_mid_bastion",
                "R_safe_s1S_mid_bastion",
            };

            LaneTuning cliffTuning = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            cliffTuning.meleeCreepsPerWave = 0;
            cliffTuning.rangedCreepsPerWave = 0;
            cliffTuning.catapultEveryNWaves = 0;
            var m = new LaneMatch(LaneHeroId.BombPlanter, LaneHeroId.Ogre, cliffTuning);
            StepSeconds(m, 32f);
            m.SetHeroHpForTest(1, 9999f);
            Assert(m.TryLevelAbility(LaneTeam.Blue, LaneAbilitySlot.W), "Expected Blue Bomb Planter to level W at Level 1");

            WallPolyDto[] wallDtos = m.Map.SylvanData.walls;
            Vector2[] dirs = { Vector2.up, Vector2.down, Vector2.left, Vector2.right, new Vector2(0.707f, 0.707f), new Vector2(-0.707f, 0.707f) };
            for (int mi = 0; mi < mergedIds.Length; mi++)
            {
                string id = mergedIds[mi];
                int wallIdx = -1;
                for (int wi = 0; wi < wallDtos.Length; wi++)
                {
                    if (wallDtos[wi].id == id) { wallIdx = wi; break; }
                }
                Assert(wallIdx >= 0, $"Missing merged cliff wall {id} in sylvan_meridian_v2.json");

                Vector2 centroid = Vector2.zero;
                Vec2Dto[] pts = wallDtos[wallIdx].pts;
                for (int pi = 0; pi < pts.Length; pi++) centroid += pts[pi].ToVec2();
                centroid /= pts.Length;

                // Try probes near the merged cliff until FindWallJump succeeds across its thin arm
                bool foundHop = false;
                Vector2 startPos = Vector2.zero;
                LaneNavGrid.WallJumpPlan plan = default;
                for (float oy = -11f; oy <= 11f && !foundHop; oy += 1.5f)
                {
                    for (float ox = -11f; ox <= 11f && !foundHop; ox += 1.5f)
                    {
                        Vector2 cand = centroid + new Vector2(ox, oy);
                        if (!m.Map.IsWalkable(cand)) continue;
                        for (int di = 0; di < dirs.Length; di++)
                        {
                            if (m.Map.NavGrid.TryFindWallJump(cand, dirs[di], m.Tuning.bombWApproachRange,
                                    m.Tuning.bombWMaxThicknessFormula.Evaluate(1, 0f), m.Tuning.bombWCorridorWidth, null, out plan)
                                && plan.wallPolyIndex == wallIdx)
                            {
                                foundHop = true;
                                startPos = cand;
                                break;
                            }
                        }
                    }
                }
                Assert(foundHop, $"Expected valid Bomb Planter [W] hop across merged cliff {id}");

                m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.DevResetCooldowns });
                m.TeleportHeroForTest(1, startPos);
                m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.CastW, point = startPos + plan.jumpDir * 4.0f });
                StepSeconds(m, 0.85f);
                HeroSnap farSide = FindHero(m.Snapshot(), 1);
                Assert(farSide.bombWActive && m.Map.IsWalkable(new Vector2(farSide.x, farSide.y)),
                    $"Hero must traverse merged cliff {id} onto walkable ground (active={farSide.bombWActive}, pos=({farSide.x:0.00},{farSide.y:0.00}))");

                Vector2 dynRet = m.Map.NavGrid.FindDynamicReturnSpot(
                    wallIdx, new Vector2(farSide.x, farSide.y), plan.originPos, plan.jumpDir,
                    m.Tuning.bombWMaxThicknessFormula.Evaluate(1, 0f), null);
                Assert(m.Map.IsWalkable(dynRet),
                    $"FindDynamicReturnSpot across merged cliff {id} must resolve walkable spot (got {dynRet})");

                // Return via return hop when origin is obstructed by Red hero
                m.TeleportHeroForTest(2, plan.originPos);
                m.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.CastW, point = plan.originPos });
                StepSeconds(m, 0.85f);
                HeroSnap returned = FindHero(m.Snapshot(), 1);
                Assert(!returned.bombWActive && m.Map.IsWalkable(new Vector2(returned.x, returned.y)),
                    $"Hero returning across merged cliff {id} must land on valid walkable ground");
                m.TeleportHeroForTest(2, m.Map.FountainPos(LaneTeam.Red));
            }
        }

        private static void CheckSylvan3DMeshAnd3DBushParity()
        {
            LaneTuning sylvanTuning = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            var sylvanMap = new LaneMap(sylvanTuning);
            var world = new LaneWorld(sylvanMap, Vector3.zero, buildEnvironment: true, enableAudio: false);
            try
            {
                Transform env = world.RootTransform != null ? world.RootTransform.Find("SylvanEnvironment") : null;
                Assert(env != null, "Expected SylvanEnvironment root transform.");

                // 1. 3D Bushes: lit vertex material (not Sprites/Default) and 3D vertical height >= 0.55f
                Transform bushesTf = env.Find("SylvanBushes");
                Assert(bushesTf != null, "Expected SylvanBushes object.");
                MeshFilter bushMf = bushesTf.GetComponent<MeshFilter>();
                MeshRenderer bushMr = bushesTf.GetComponent<MeshRenderer>();
                Assert(bushMf != null && bushMf.sharedMesh != null, "SylvanBushes missing MeshFilter/sharedMesh.");
                Assert(bushMf.sharedMesh.bounds.size.y >= 0.55f,
                    $"Expected 3D bush bounds.size.y >= 0.55f, got {bushMf.sharedMesh.bounds.size.y:0.000}");
                Assert(bushMr != null && bushMr.sharedMaterial != null && bushMr.sharedMaterial.shader.name != "Sprites/Default",
                    $"SylvanBushes must use lit vertexMat rather than unlit {bushMr?.sharedMaterial?.shader?.name}");
                AssertNoNaNVertices(bushMf.sharedMesh, "SylvanBushesMesh");

                // 2. RiverWater clipped inside river bounds (X well inside [-25, +25] rather than +/-127 quad)
                Transform waterTf = env.Find("RiverWater");
                Assert(waterTf != null, "Expected RiverWater object.");
                Mesh waterMesh = waterTf.GetComponent<MeshFilter>()?.sharedMesh;
                Assert(waterMesh != null && waterMesh.bounds.min.x > -26f && waterMesh.bounds.max.x < 26f,
                    $"Expected RiverWater X bounds clipped inside [-26, +26], got [{waterMesh?.bounds.min.x:0.0}, {waterMesh?.bounds.max.x:0.0}]");
                AssertNoNaNVertices(waterMesh, "SylvanRiverWater");

                // 3. Conforming props & terrain zero NaNs
                Transform terrainTf = env.Find("Terrain");
                Mesh terrainMesh = terrainTf?.GetComponent<MeshFilter>()?.sharedMesh;
                Assert(terrainMesh != null, "Expected SylvanTerrainMesh.");
                AssertNoNaNVertices(terrainMesh, "SylvanTerrainMesh");

                Transform propsTf = env.Find("SylvanProps");
                Mesh propsMesh = propsTf?.GetComponent<MeshFilter>()?.sharedMesh;
                Assert(propsMesh != null, "Expected SylvanPropsMesh.");
                AssertNoNaNVertices(propsMesh, "SylvanPropsMesh");

                // 4. Cuttable tree variant mesh assigned
                bool foundCutMesh = false;
                bool foundNormalMesh = false;
                IReadOnlyList<DynamicTreeState> trees = sylvanMap.NavGrid.Trees;
                for (int i = 0; i < trees.Count; i++)
                {
                    Transform tObj = env.Find($"Tree_{trees[i].id}");
                    Mesh m = tObj?.GetComponent<MeshFilter>()?.sharedMesh;
                    if (m != null && m.name == "SylvanTreeCuttable" && trees[i].cuttableShortcut) foundCutMesh = true;
                    if (m != null && m.name == "SylvanTreeAlive" && !trees[i].cuttableShortcut) foundNormalMesh = true;
                }
                Assert(foundCutMesh && foundNormalMesh,
                    $"Expected both SylvanTreeCuttable and SylvanTreeAlive meshes (cut={foundCutMesh}, norm={foundNormalMesh}).");
            }
            finally
            {
                world.Dispose();
            }
        }

        private static void CheckMinionCrowdProgressionBarricadeAndBodyBlock()
        {
            // 1. Curve progression & zero wall-embedding across Top/Mid/Bot lanes on Sylvan Meridian
            LaneTuning sylvanTuning = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            var m = new LaneMatch(LaneHeroId.Ogre, LaneHeroId.Miravel, sylvanTuning);
            m.auditPassiveMinionMarch = true;
            m.ConfigurePreviewHero(LaneTeam.Blue, m.Map.FountainPos(LaneTeam.Blue), 90f);
            m.ConfigurePreviewHero(LaneTeam.Red, m.Map.FountainPos(LaneTeam.Red), 270f);

            // Reach Wave 1 + advance 22s so waves traverse Top/Bot curves & Mid
            StepSeconds(m, 83f);
            LaneSnapshot snap = m.Snapshot();
            var xMaxByLaneBlue = new Dictionary<string, float>();
            for (int i = 0; i < snap.minions.Count; i++)
            {
                MinionSnap mn = snap.minions[i];
                Assert(!float.IsNaN(mn.x) && !float.IsNaN(mn.y), $"NaN minion pos id={mn.id}");
                Vector2 p = new Vector2(mn.x, mn.y);
                Assert(m.Map.IsWalkable(p), $"Minion {mn.id} in {mn.laneId} ended on unwalkable tile {p}");
                if (mn.team == LaneTeam.Blue)
                {
                    if (!xMaxByLaneBlue.ContainsKey(mn.laneId) || mn.x > xMaxByLaneBlue[mn.laneId])
                        xMaxByLaneBlue[mn.laneId] = mn.x;
                }
            }
            Assert(xMaxByLaneBlue.ContainsKey("Top") && xMaxByLaneBlue["Top"] > -92f,
                $"Blue Top minions should progress well past barracks (-101), got maxX={xMaxByLaneBlue.GetValueOrDefault("Top", -999f):0.0}");
            Assert(xMaxByLaneBlue.ContainsKey("Bot") && xMaxByLaneBlue["Bot"] > -92f,
                $"Blue Bot minions should progress well past barracks (-101), got maxX={xMaxByLaneBlue.GetValueOrDefault("Bot", -999f):0.0}");
            Assert(xMaxByLaneBlue.ContainsKey("Mid") && xMaxByLaneBlue["Mid"] > -85f,
                $"Blue Mid minions should progress well past barracks (-99.5), got maxX={xMaxByLaneBlue.GetValueOrDefault("Mid", -999f):0.0}");

            // 2. Barricade blocking & Hero body-blocking (no passthrough) on Standard_OneLane (exercises ResolveUnitBodyBlocking + local avoidance)
            LaneTuning std1 = LaneRulesetPresets.Create(MatchModeId.Standard_OneLane, 2.40f);
            std1.waveFirstSpawnDelay = 99999f;
            std1.gateOpenSeconds = 0f;
            std1.openingPrepSeconds = 0f;
            std1.meleeCreepsPerWave = 0;
            std1.rangedCreepsPerWave = 0;
            std1.catapultEveryNWaves = 0;
            var mb = new LaneMatch(LaneHeroId.BombPlanter, LaneHeroId.Ogre, std1);
            mb.DisableTowersForPreview();
            mb.auditPassiveMinionMarch = true;
            mb.SetHeroHpForTest(1, 9000f);
            mb.SetHeroManaForTest(LaneTeam.Blue, 999f);
            mb.GrantXpForTest(LaneTeam.Blue, 12000f);
            mb.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.LevelAbility, param = (int)LaneAbilitySlot.R });

            // Bomb Planter must run and complete a TimingCheck during BarricadeRun to place a barricade segment
            mb.TeleportHeroForTest(1, new Vector2(-6f, 0f));
            mb.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.Move, point = new Vector2(6f, 0f) });
            StepSeconds(mb, 0.25f);
            mb.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.CastR, point = new Vector2(6f, 0f) });
            BarricadeSnap placedBar = null;
            for (int tick = 0; tick < 60; tick++)
            {
                if (mb.HasActiveTimingCheckForTest(1, out _, out float n, out float ss, out float se, out _) && n >= ss && n <= se)
                {
                    mb.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.TimingCheck });
                }
                mb.Tick(Dt);
                if (mb.Snapshot().barricades.Count >= 1)
                {
                    placedBar = mb.Snapshot().barricades[0];
                    mb.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, actorHeroId = 1, kind = LaneOrderKind.CastR, point = Vector2.zero });
                    break;
                }
            }
            Assert(placedBar != null, "Expected active Bomb Planter barricade.");

            int redMinId = mb.SpawnCustomMinion(LaneTeam.Red, new Vector2(placedBar.x + 2.5f, placedBar.y), ranged: false, customMaxHp: 600f);
            mb.TeleportHeroForTest(1, new Vector2(-18f, 0f));
            mb.TeleportHeroForTest(2, new Vector2(18f, 0f));
            StepSeconds(mb, 1.5f);
            MinionSnap blockedByBarricade = FindMinion(mb.Snapshot(), redMinId);
            Assert(blockedByBarricade != null && blockedByBarricade.x >= placedBar.x - 0.15f && mb.Map.IsWalkable(new Vector2(blockedByBarricade.x, blockedByBarricade.y)),
                $"Enemy minion must be blocked cleanly by Bomb Planter barricade at x={placedBar.x:0.00} (got x={blockedByBarricade?.x:0.00}).");

            // Hero body-block: stationary Ogre at (1.8, 0) pushes/deflects approaching Blue melee minion without passthrough
            var mh = new LaneMatch(LaneHeroId.Miravel, LaneHeroId.Ogre, std1);
            mh.DisableTowersForPreview();
            mh.auditPassiveMinionMarch = true;
            mh.TeleportHeroForTest(1, new Vector2(-16f, 0f));
            mh.TeleportHeroForTest(2, new Vector2(1.8f, 0f));
            int blueWalkerId = mh.SpawnCustomMinion(LaneTeam.Blue, new Vector2(-0.5f, 0f), ranged: false, customMaxHp: 600f);
            float minHeroMinionDist = float.MaxValue;
            for (int tick = 0; tick < 90; tick++)
            {
                mh.Tick(Dt);
                LaneSnapshot hs = mh.Snapshot();
                MinionSnap bw = FindMinion(hs, blueWalkerId);
                HeroSnap ogre = FindHero(hs, 2);
                if (bw != null && ogre != null)
                {
                    float d = Vector2.Distance(new Vector2(bw.x, bw.y), new Vector2(ogre.x, ogre.y));
                    if (d < minHeroMinionDist) minHeroMinionDist = d;
                }
            }
            Assert(minHeroMinionDist >= 0.65f,
                $"Hero body-block must prevent minion passing right through hero center (minDist={minHeroMinionDist:0.000}u).");
        }

        private static void CheckMeleeMinionReachAndWindupValidation()
        {
            LaneTuning qtProfile = LaneRulesetPresets.Create(MatchModeId.QuickTesting_WoodlandLane);
            LaneTuning sylvanProfile = LaneRulesetPresets.Create(MatchModeId.SylvanMeridian_6v6, 2.40f);
            Assert(Mathf.Approximately(qtProfile.minionMeleeRange, 1.35f),
                $"QuickTesting minionMeleeRange must remain 1.35f, got {qtProfile.minionMeleeRange:0.00}");
            Assert(Mathf.Approximately(sylvanProfile.minionMeleeRange, 0.92f),
                $"Standard Sylvan minionMeleeRange must be 0.92f, got {sylvanProfile.minionMeleeRange:0.00}");

            LaneTuning qt = LaneRulesetPresets.Create(MatchModeId.Standard_OneLane, 2.40f);
            qt.waveFirstSpawnDelay = 99999f;
            qt.gateOpenSeconds = 0f;
            qt.openingPrepSeconds = 0f;
            qt.meleeCreepsPerWave = 0;
            qt.rangedCreepsPerWave = 0;
            qt.catapultEveryNWaves = 0;

            // Case 1: Inside startReach completes windup, deals damage, increments attackSeq, emits MinionMeleeStrike
            {
                var m = new LaneMatch(LaneHeroId.Ogre, LaneHeroId.Miravel, qt);
                m.DisableTowersForPreview();
                m.TeleportHeroForTest(1, new Vector2(-18f, 0f));
                m.TeleportHeroForTest(2, new Vector2(18f, 0f));
                int bm = m.SpawnCustomMinion(LaneTeam.Blue, new Vector2(-0.6f, 0f), ranged: false, customMaxHp: 600f);
                int rm = m.SpawnCustomMinion(LaneTeam.Red, new Vector2(0.6f, 0f), ranged: false, customMaxHp: 600f);

                bool sawStrike = false;
                int seqMax = 0;
                for (int i = 0; i < 45; i++)
                {
                    m.Tick(Dt);
                    LaneSnapshot s = m.Snapshot();
                    for (int e = 0; e < s.events.Count; e++)
                    {
                        if (s.events[e].kind == LaneEventKind.MinionMeleeStrike) sawStrike = true;
                    }
                    MinionSnap ms = FindMinion(s, bm);
                    if (ms != null && ms.attackSeq > seqMax) seqMax = ms.attackSeq;
                }
                MinionSnap rAfter = FindMinion(m.Snapshot(), rm);
                Assert(sawStrike && seqMax >= 1 && rAfter != null && rAfter.hp < 600f,
                    $"Case 1 failed: sawStrike={sawStrike}, seqMax={seqMax}, targetHp={rAfter?.hp}");
            }

            // Case 2: Melee minion outside startReach (dist 3.2u vs ~1.67u) moves inward rather than long-range swinging
            {
                var m = new LaneMatch(LaneHeroId.Ogre, LaneHeroId.Miravel, qt);
                m.DisableTowersForPreview();
                m.TeleportHeroForTest(1, new Vector2(-18f, 0f));
                m.TeleportHeroForTest(2, new Vector2(18f, 0f));
                int bm = m.SpawnCustomMinion(LaneTeam.Blue, new Vector2(-1.6f, 0f), ranged: false, customMaxHp: 600f);
                int rm = m.SpawnCustomMinion(LaneTeam.Red, new Vector2(1.6f, 0f), ranged: false, customMaxHp: 600f);
                for (int i = 0; i < 3; i++)
                {
                    m.Tick(Dt);
                    MinionSnap ms = FindMinion(m.Snapshot(), bm);
                    Assert(ms != null && !ms.windingUp && ms.x > -1.6f,
                        $"Outside startReach must move forward before winding up (x={ms?.x:0.00}, windup={ms?.windingUp}).");
                }
            }

            // Case 3: Target moves beyond hitReach mid-windup -> cancels swing cleanly (0 dmg, 0 attackSeq++)
            {
                var m = new LaneMatch(LaneHeroId.Ogre, LaneHeroId.Miravel, qt);
                m.DisableTowersForPreview();
                m.TeleportHeroForTest(1, new Vector2(-18f, 0f));
                m.TeleportHeroForTest(2, new Vector2(5.5f, 0f));
                int bm = m.SpawnCustomMinion(LaneTeam.Blue, new Vector2(0f, 0f), ranged: false, customMaxHp: 600f);
                int seqBefore = 0;
                bool startedWindup = false;
                for (int i = 0; i < 10; i++)
                {
                    m.Tick(Dt);
                    MinionSnap ms = FindMinion(m.Snapshot(), bm);
                    if (ms != null && ms.windingUp)
                    {
                        startedWindup = true;
                        seqBefore = ms.attackSeq;
                        break;
                    }
                    // Step Red hero closer if needed
                    m.TeleportHeroForTest(2, new Vector2(1.2f, 0f));
                }
                Assert(startedWindup, "Expected Blue melee minion to enter windup against nearby Red hero.");

                float hpBefore = FindHero(m.Snapshot(), 2).hp;
                m.TeleportHeroForTest(2, new Vector2(12f, 0f)); // Target dashes away mid-windup
                bool sawCancel = false;
                bool sawStrike = false;
                int seqAfter = seqBefore;
                for (int i = 0; i < 12; i++)
                {
                    m.Tick(Dt);
                    LaneSnapshot s = m.Snapshot();
                    for (int e = 0; e < s.events.Count; e++)
                    {
                        if (s.events[e].kind == LaneEventKind.MinionMeleeStrike && s.events[e].team == LaneTeam.Blue) sawStrike = true;
                    }
                    MinionSnap ms = FindMinion(s, bm);
                    if (ms != null)
                    {
                        if (!ms.windingUp) sawCancel = true;
                        seqAfter = ms.attackSeq;
                    }
                }
                float hpAfter = FindHero(m.Snapshot(), 2).hp;
                Assert(sawCancel && !sawStrike && seqAfter == seqBefore && Mathf.Approximately(hpAfter, hpBefore),
                    $"Mid-windup flee must cancel swing with 0 dmg & 0 attackSeq increment (cancel={sawCancel}, strike={sawStrike}, seq={seqBefore}->{seqAfter}, hp={hpBefore}->{hpAfter}).");
            }

            // Case 4: Locked windup target dies mid-windup -> cancels swing (does NOT zero-windup-swap to nearby neighbor)
            {
                var m = new LaneMatch(LaneHeroId.Ogre, LaneHeroId.Miravel, qt);
                m.DisableTowersForPreview();
                m.TeleportHeroForTest(1, new Vector2(-18f, 0f));
                m.TeleportHeroForTest(2, new Vector2(18f, 0f));
                int bm = m.SpawnCustomMinion(LaneTeam.Blue, new Vector2(-0.6f, 0f), ranged: false, customMaxHp: 600f);
                int rPrimary = m.SpawnCustomMinion(LaneTeam.Red, new Vector2(0.55f, 0f), ranged: false, customMaxHp: 40f);
                int rNeighbor = m.SpawnCustomMinion(LaneTeam.Red, new Vector2(-0.55f, 1.0f), ranged: false, customMaxHp: 600f);

                bool enteredWindup = false;
                int seqBefore = 0;
                for (int i = 0; i < 10; i++)
                {
                    m.Tick(Dt);
                    MinionSnap ms = FindMinion(m.Snapshot(), bm);
                    if (ms != null && ms.windingUp)
                    {
                        enteredWindup = true;
                        seqBefore = ms.attackSeq;
                        break;
                    }
                }
                Assert(enteredWindup, "Expected Blue melee minion to windup against rPrimary.");

                // Execute rPrimary mid-windup via direct damage
                m.ApplyMinionDamageForTest(rPrimary, 999f);
                bool anyStrikeBeforeNewWindup = false;
                for (int i = 0; i < 6; i++)
                {
                    m.Tick(Dt);
                    LaneSnapshot s = m.Snapshot();
                    for (int e = 0; e < s.events.Count; e++)
                    {
                        if (s.events[e].kind == LaneEventKind.MinionMeleeStrike && s.events[e].team == LaneTeam.Blue)
                            anyStrikeBeforeNewWindup = true;
                    }
                }
                MinionSnap neighBefore = FindMinion(m.Snapshot(), rNeighbor);
                MinionSnap bmMid = FindMinion(m.Snapshot(), bm);
                Assert(!anyStrikeBeforeNewWindup && bmMid != null && bmMid.attackSeq == seqBefore && neighBefore != null && Mathf.Approximately(neighBefore.hp, 600f),
                    $"Dead windup target must cancel without instant neighbor damage (strike={anyStrikeBeforeNewWindup}, seq={seqBefore}->{bmMid?.attackSeq}, neighHp={neighBefore?.hp}).");
            }

            // Case 5: Ranged minion still fires projectile normally
            {
                var m = new LaneMatch(LaneHeroId.Ogre, LaneHeroId.Miravel, qt);
                m.DisableTowersForPreview();
                m.TeleportHeroForTest(1, new Vector2(-18f, 0f));
                m.TeleportHeroForTest(2, new Vector2(18f, 0f));
                m.SpawnCustomMinion(LaneTeam.Blue, new Vector2(-2.2f, 0f), ranged: true, customMaxHp: 400f);
                int rm = m.SpawnCustomMinion(LaneTeam.Red, new Vector2(2.2f, 0f), ranged: false, customMaxHp: 600f);
                bool sawProj = false;
                for (int i = 0; i < 45; i++)
                {
                    m.Tick(Dt);
                    if (m.Snapshot().projectiles.Count > 0) sawProj = true;
                }
                Assert(sawProj && FindMinion(m.Snapshot(), rm).hp < 600f,
                    $"Ranged minion must continue firing projectile and damaging target (sawProj={sawProj}).");
            }
        }

        private static void AssertNoNaNVertices(Mesh mesh, string label)
        {
            Vector3[] verts = mesh.vertices;
            for (int i = 0; i < verts.Length; i++)
            {
                Vector3 v = verts[i];
                Assert(!float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsNaN(v.z),
                    $"{label} contains NaN vertex at index {i}.");
            }
        }

        private static HeroSnap FindHero(LaneSnapshot s, int actorHeroId)
        {
            for (int i = 0; i < s.heroes.Count; i++)
                if (s.heroes[i].id == actorHeroId) return s.heroes[i];
            return null;
        }

        private static MinionSnap FindMinion(LaneSnapshot s, int id)
        {
            for (int i = 0; i < s.minions.Count; i++)
                if (s.minions[i].id == id) return s.minions[i];
            return null;
        }

        private static void StepSeconds(LaneMatch match, float seconds)
        {
            int ticks = Mathf.CeilToInt(seconds / Dt);
            for (int i = 0; i < ticks; i++) match.Tick(Dt);
        }

        private static void Assert(bool cond, string msg)
        {
            if (!cond) throw new Exception($"[LaneV060Stage2B1Checks] ASSERTION FAILED: {msg}");
        }
    }
}
