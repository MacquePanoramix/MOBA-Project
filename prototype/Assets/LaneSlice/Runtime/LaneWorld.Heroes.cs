using System.Collections.Generic;
using Moba.Duel;
using UnityEngine;

namespace Moba.LaneSlice
{
    public sealed partial class LaneWorld
    {
        private sealed class HeroRig
        {
            public Transform root;
            public Transform bodyPivot;
            public Transform rightArmPivot;
            public Transform leftArmPivot;
            public Transform leftLegPivot;
            public Transform rightLegPivot;
            public MeshRenderer[] renderers;
        }

        private sealed class HeroRigMeshSet
        {
            public Mesh legMesh;
            public Mesh torsoMesh;
            public Mesh leftArmMesh;
            public Mesh rightArmMesh;
        }

        private readonly Dictionary<LaneHeroId, HeroRigMeshSet> heroRigMeshCache = new Dictionary<LaneHeroId, HeroRigMeshSet>();

        private HeroRigMeshSet GetOrBuildHeroRigMeshes(LaneHeroId heroId)
        {
            if (heroRigMeshCache.TryGetValue(heroId, out HeroRigMeshSet cached))
            {
                return cached;
            }

            var set = new HeroRigMeshSet();
            void Register(Mesh m)
            {
                if (m != null) ownedMeshes.Add(m);
            }

            if (heroId == LaneHeroId.Ogre)
            {
                Color skin = new Color(0.42f, 0.56f, 0.34f);
                Color leather = new Color(0.36f, 0.24f, 0.16f);
                Color club = new Color(0.48f, 0.31f, 0.18f);

                var legGeo = new DuelGeometry();
                legGeo.Column(new Vector3(0f, -0.72f, 0f), 0.72f, new Vector2(0.22f, 0.22f), new Vector2(0.18f, 0.18f), 7, leather);
                set.legMesh = legGeo.Bake("OgreLeg");

                var bodyGeo = new DuelGeometry();
                bodyGeo.Column(Vector3.zero, 0.92f, new Vector2(0.54f, 0.44f), new Vector2(0.44f, 0.36f), 8, skin);
                bodyGeo.Column(new Vector3(0f, 0.86f, 0.08f), 0.42f, new Vector2(0.26f, 0.24f), new Vector2(0.22f, 0.20f), 8, skin * 1.06f);
                bodyGeo.Column(new Vector3(0f, 0.04f, 0f), 0.16f, new Vector2(0.55f, 0.45f), new Vector2(0.53f, 0.43f), 8, leather);
                set.torsoMesh = bodyGeo.Bake("OgreTorso");

                var lArmGeo = new DuelGeometry();
                lArmGeo.Beam(Vector3.zero, new Vector3(-0.08f, -0.50f, 0.24f), 0.15f, 0.12f, skin, 7);
                set.leftArmMesh = lArmGeo.Bake("OgreLeftArm");

                var rArmGeo = new DuelGeometry();
                rArmGeo.Beam(Vector3.zero, new Vector3(0.04f, -0.34f, 0.22f), 0.15f, 0.12f, skin, 7);
                rArmGeo.Beam(new Vector3(0.04f, -0.34f, 0.22f), new Vector3(0.08f, -0.52f, 1.12f), 0.09f, 0.19f, club, 7);
                set.rightArmMesh = rArmGeo.Bake("OgreClubArm");
            }
            else if (heroId == LaneHeroId.Miravel)
            {
                Color robe = new Color(0.25f, 0.62f, 0.76f);
                Color shawl = new Color(0.86f, 0.90f, 0.75f);
                Color staff = new Color(0.55f, 0.38f, 0.20f);
                Color gem = new Color(0.38f, 1f, 0.72f);

                var bodyGeo = new DuelGeometry();
                bodyGeo.Column(Vector3.zero, 1.25f, new Vector2(0.38f, 0.38f), new Vector2(0.22f, 0.22f), 8, robe);
                bodyGeo.Column(new Vector3(0f, 1.25f, 0.02f), 0.36f, new Vector2(0.20f, 0.20f), new Vector2(0.16f, 0.16f), 8, shawl);
                set.torsoMesh = bodyGeo.Bake("MiravelRobe");

                var lGeo = new DuelGeometry();
                lGeo.Beam(Vector3.zero, new Vector3(-0.06f, -0.30f, 0.26f), 0.07f, 0.055f, robe, 6);
                lGeo.Column(new Vector3(-0.06f, -0.32f, 0.28f), 0.10f, new Vector2(0.06f, 0.06f), new Vector2(0.05f, 0.05f), 6, shawl);
                set.leftArmMesh = lGeo.Bake("MiravelLeftArm");

                var rGeo = new DuelGeometry();
                rGeo.Beam(new Vector3(0f, -0.64f, 0.02f), new Vector3(0.05f, 0.72f, 0.36f), 0.045f, 0.045f, staff, 6);
                rGeo.Column(new Vector3(0.05f, 0.72f, 0.36f), 0.20f, new Vector2(0.12f, 0.12f), new Vector2(0.05f, 0.05f), 6, gem);
                set.rightArmMesh = rGeo.Bake("MiravelStaffArm");
            }
            else if (heroId == LaneHeroId.Swordsman)
            {
                Color tunic = new Color(0.24f, 0.26f, 0.34f);
                Color sash = new Color(0.82f, 0.66f, 0.28f);
                Color strawHat = new Color(0.76f, 0.64f, 0.40f);
                Color darkIron = new Color(0.28f, 0.31f, 0.38f);
                Color heavyEdge = new Color(0.95f, 0.78f, 0.42f);
                Color lightSteel = new Color(0.76f, 0.94f, 1.0f);

                var legGeo = new DuelGeometry();
                legGeo.Column(new Vector3(0f, -0.56f, 0f), 0.56f, new Vector2(0.14f, 0.14f), new Vector2(0.12f, 0.12f), 6, tunic * 0.85f);
                set.legMesh = legGeo.Bake("SwordLeg");

                var bodyGeo = new DuelGeometry();
                bodyGeo.Column(Vector3.zero, 0.64f, new Vector2(0.30f, 0.26f), new Vector2(0.25f, 0.22f), 8, tunic);
                bodyGeo.Column(new Vector3(0f, 0.12f, 0f), 0.18f, new Vector2(0.29f, 0.25f), new Vector2(0.29f, 0.25f), 8, sash);
                bodyGeo.Column(new Vector3(0f, 0.64f, 0.04f), 0.28f, new Vector2(0.16f, 0.16f), new Vector2(0.15f, 0.15f), 8, sash * 1.1f);
                bodyGeo.Column(new Vector3(0f, 0.90f, 0.02f), 0.22f, new Vector2(0.46f, 0.46f), new Vector2(0.06f, 0.06f), 10, strawHat);
                set.torsoMesh = bodyGeo.Bake("SwordTorso");

                var lGeo = new DuelGeometry();
                lGeo.Beam(Vector3.zero, new Vector3(-0.10f, -0.02f, 1.18f), 0.092f, 0.056f, darkIron, 6);
                lGeo.Beam(new Vector3(-0.02f, 0.01f, 0.24f), new Vector3(-0.10f, 0.01f, 1.16f), 0.044f, 0.022f, heavyEdge, 5);
                lGeo.Column(new Vector3(-0.02f, -0.04f, 0.16f), 0.10f, new Vector2(0.10f, 0.10f), new Vector2(0.10f, 0.10f), 6, sash);
                set.leftArmMesh = lGeo.Bake("SwordLeftBladeHeavy");

                var rGeo = new DuelGeometry();
                rGeo.Beam(Vector3.zero, new Vector3(0.06f, -0.02f, 0.84f), 0.030f, 0.014f, lightSteel, 5);
                rGeo.Column(new Vector3(0.01f, -0.04f, 0.12f), 0.06f, new Vector2(0.055f, 0.055f), new Vector2(0.055f, 0.055f), 6, sash);
                set.rightArmMesh = rGeo.Bake("SwordRightBladeLight");
            }
            else if (heroId == LaneHeroId.AllPassive)
            {
                Color plate = new Color(0.24f, 0.25f, 0.31f);
                Color trim = new Color(0.38f, 0.40f, 0.48f);
                Color bronze = new Color(0.84f, 0.62f, 0.24f);
                Color auraCore = new Color(1.0f, 0.82f, 0.28f);
                Color wrap = new Color(0.52f, 0.20f, 0.14f);

                // Armored warrior greaves + bronze knee guards
                var legGeo = new DuelGeometry();
                legGeo.Column(new Vector3(0f, -0.58f, 0f), 0.14f, new Vector2(0.18f, 0.20f), new Vector2(0.15f, 0.17f), 7, bronze);
                legGeo.Column(new Vector3(0f, -0.44f, 0f), 0.44f, new Vector2(0.16f, 0.17f), new Vector2(0.14f, 0.15f), 7, plate);
                legGeo.Column(new Vector3(0f, -0.18f, 0.04f), 0.11f, new Vector2(0.16f, 0.16f), new Vector2(0.15f, 0.15f), 7, bronze);
                set.legMesh = legGeo.Bake("AllPassiveLeg");

                // Broad armored cuirass, belt + waist tassets, layered shoulder pauldrons, glowing rune core, visored crested helm
                var bodyGeo = new DuelGeometry();
                bodyGeo.Column(new Vector3(0f, -0.02f, 0f), 0.16f, new Vector2(0.32f, 0.26f), new Vector2(0.28f, 0.24f), 8, wrap);
                bodyGeo.Column(new Vector3(-0.22f, -0.08f, 0.02f), 0.22f, new Vector2(0.13f, 0.16f), new Vector2(0.10f, 0.14f), 6, plate);
                bodyGeo.Column(new Vector3(0.22f, -0.08f, 0.02f), 0.22f, new Vector2(0.13f, 0.16f), new Vector2(0.10f, 0.14f), 6, plate);
                bodyGeo.Column(new Vector3(0f, 0.10f, 0f), 0.62f, new Vector2(0.35f, 0.28f), new Vector2(0.39f, 0.30f), 8, plate);
                bodyGeo.Column(new Vector3(0f, 0.12f, 0f), 0.12f, new Vector2(0.37f, 0.30f), new Vector2(0.37f, 0.30f), 8, bronze);
                bodyGeo.Column(new Vector3(-0.38f, 0.50f, 0f), 0.20f, new Vector2(0.17f, 0.22f), new Vector2(0.13f, 0.18f), 7, trim);
                bodyGeo.Column(new Vector3(-0.40f, 0.60f, 0f), 0.08f, new Vector2(0.14f, 0.19f), new Vector2(0.08f, 0.12f), 7, bronze);
                bodyGeo.Column(new Vector3(0.38f, 0.50f, 0f), 0.20f, new Vector2(0.17f, 0.22f), new Vector2(0.13f, 0.18f), 7, trim);
                bodyGeo.Column(new Vector3(0.40f, 0.60f, 0f), 0.08f, new Vector2(0.14f, 0.19f), new Vector2(0.08f, 0.12f), 7, bronze);
                bodyGeo.Column(new Vector3(0f, 0.40f, 0.26f), 0.20f, new Vector2(0.13f, 0.08f), new Vector2(0.11f, 0.07f), 8, auraCore);
                bodyGeo.Column(new Vector3(0f, 0.72f, 0.03f), 0.30f, new Vector2(0.20f, 0.21f), new Vector2(0.18f, 0.19f), 8, bronze);
                bodyGeo.Column(new Vector3(0f, 0.80f, 0.12f), 0.10f, new Vector2(0.16f, 0.11f), new Vector2(0.15f, 0.10f), 6, plate);
                bodyGeo.Column(new Vector3(0f, 0.98f, 0.01f), 0.16f, new Vector2(0.07f, 0.22f), new Vector2(0.04f, 0.14f), 6, auraCore);
                set.torsoMesh = bodyGeo.Bake("AllPassiveTorso");

                // Heavy armored brawler gauntlets with rune knuckles
                var lGeo = new DuelGeometry();
                lGeo.Beam(Vector3.zero, new Vector3(-0.04f, -0.30f, 0.22f), 0.11f, 0.12f, trim, 7);
                lGeo.Column(new Vector3(-0.04f, -0.37f, 0.28f), 0.24f, new Vector2(0.16f, 0.18f), new Vector2(0.15f, 0.16f), 7, bronze);
                lGeo.Column(new Vector3(-0.04f, -0.34f, 0.36f), 0.12f, new Vector2(0.12f, 0.07f), new Vector2(0.10f, 0.06f), 6, auraCore);
                set.leftArmMesh = lGeo.Bake("AllPassiveLeftGauntlet");

                var rGeo = new DuelGeometry();
                rGeo.Beam(Vector3.zero, new Vector3(0.04f, -0.30f, 0.22f), 0.11f, 0.12f, trim, 7);
                rGeo.Column(new Vector3(0.04f, -0.37f, 0.28f), 0.24f, new Vector2(0.16f, 0.18f), new Vector2(0.15f, 0.16f), 7, bronze);
                rGeo.Column(new Vector3(0.04f, -0.34f, 0.36f), 0.12f, new Vector2(0.12f, 0.07f), new Vector2(0.10f, 0.06f), 6, auraCore);
                set.rightArmMesh = rGeo.Bake("AllPassiveRightGauntlet");
            }
            else if (heroId == LaneHeroId.BombPlanter)
            {
                Color coat = new Color(0.28f, 0.24f, 0.22f);
                Color vest = new Color(0.74f, 0.42f, 0.16f);
                Color brass = new Color(0.92f, 0.72f, 0.24f);
                Color fuse = new Color(1.0f, 0.36f, 0.16f);

                var legGeo = new DuelGeometry();
                legGeo.Column(new Vector3(0f, -0.52f, 0f), 0.52f, new Vector2(0.13f, 0.14f), new Vector2(0.11f, 0.11f), 6, coat);
                legGeo.Column(new Vector3(0f, -0.20f, 0.02f), 0.10f, new Vector2(0.13f, 0.13f), new Vector2(0.13f, 0.13f), 6, vest);
                set.legMesh = legGeo.Bake("BombPlanterLeg");

                var bodyGeo = new DuelGeometry();
                bodyGeo.Column(Vector3.zero, 0.62f, new Vector2(0.28f, 0.24f), new Vector2(0.25f, 0.22f), 8, coat);
                bodyGeo.Column(new Vector3(0f, 0.14f, 0.01f), 0.22f, new Vector2(0.30f, 0.26f), new Vector2(0.30f, 0.26f), 8, vest);
                bodyGeo.Column(new Vector3(0f, 0.28f, -0.25f), 0.36f, new Vector2(0.20f, 0.14f), new Vector2(0.18f, 0.12f), 6, brass);
                bodyGeo.Column(new Vector3(0f, 0.64f, 0.02f), 0.26f, new Vector2(0.17f, 0.17f), new Vector2(0.15f, 0.15f), 8, vest);
                bodyGeo.Column(new Vector3(0f, 0.86f, 0.04f), 0.12f, new Vector2(0.19f, 0.19f), new Vector2(0.08f, 0.08f), 8, coat);
                set.torsoMesh = bodyGeo.Bake("BombPlanterTorso");

                var lGeo = new DuelGeometry();
                lGeo.Beam(Vector3.zero, new Vector3(0.05f, -0.26f, 0.16f), 0.08f, 0.08f, coat, 6);
                lGeo.Column(new Vector3(0.05f, -0.28f, 0.22f), 0.16f, new Vector2(0.11f, 0.11f), new Vector2(0.11f, 0.11f), 6, brass);
                set.leftArmMesh = lGeo.Bake("BombPlanterLeftArm");

                var rGeo = new DuelGeometry();
                rGeo.Beam(Vector3.zero, new Vector3(-0.04f, -0.24f, 0.20f), 0.08f, 0.08f, coat, 6);
                rGeo.Column(new Vector3(-0.04f, -0.28f, 0.30f), 0.18f, new Vector2(0.15f, 0.15f), new Vector2(0.14f, 0.14f), 8, coat * 0.75f);
                rGeo.Column(new Vector3(-0.04f, -0.09f, 0.30f), 0.09f, new Vector2(0.05f, 0.05f), new Vector2(0.03f, 0.03f), 6, fuse);
                set.rightArmMesh = rGeo.Bake("BombPlanterRightBombArm");
            }
            else
            {
                Color coat = new Color(0.16f, 0.24f, 0.38f);
                Color trim = new Color(0.36f, 0.56f, 0.74f);
                Color prism = new Color(0.26f, 0.95f, 1.0f);
                Color gunmetal = new Color(0.22f, 0.26f, 0.32f);

                var legGeo = new DuelGeometry();
                legGeo.Column(new Vector3(0f, -0.54f, 0f), 0.54f, new Vector2(0.12f, 0.13f), new Vector2(0.10f, 0.10f), 6, gunmetal);
                legGeo.Column(new Vector3(0f, -0.18f, 0.03f), 0.08f, new Vector2(0.11f, 0.11f), new Vector2(0.11f, 0.11f), 6, prism);
                set.legMesh = legGeo.Bake("LaserLeg");

                var bodyGeo = new DuelGeometry();
                bodyGeo.Column(Vector3.zero, 0.66f, new Vector2(0.26f, 0.22f), new Vector2(0.23f, 0.20f), 8, coat);
                bodyGeo.Column(new Vector3(0f, 0.28f, -0.22f), 0.34f, new Vector2(0.16f, 0.10f), new Vector2(0.14f, 0.09f), 6, gunmetal);
                bodyGeo.Column(new Vector3(0f, 0.38f, -0.24f), 0.16f, new Vector2(0.11f, 0.07f), new Vector2(0.09f, 0.06f), 6, prism);
                bodyGeo.Column(new Vector3(0f, 0.66f, 0.02f), 0.28f, new Vector2(0.17f, 0.17f), new Vector2(0.15f, 0.15f), 8, trim);
                bodyGeo.Column(new Vector3(0f, 0.78f, 0.10f), 0.09f, new Vector2(0.16f, 0.12f), new Vector2(0.15f, 0.11f), 6, prism);
                set.torsoMesh = bodyGeo.Bake("LaserTorso");

                var lGeo = new DuelGeometry();
                lGeo.Beam(Vector3.zero, new Vector3(0.08f, -0.10f, 0.36f), 0.06f, 0.05f, coat, 6);
                lGeo.Column(new Vector3(0.08f, -0.10f, 0.36f), 0.08f, new Vector2(0.06f, 0.06f), new Vector2(0.05f, 0.05f), 6, prism);
                set.leftArmMesh = lGeo.Bake("LaserLeftArm");

                var rGeo = new DuelGeometry();
                rGeo.Beam(Vector3.zero, new Vector3(-0.04f, -0.06f, 0.32f), 0.06f, 0.055f, coat, 6);
                rGeo.Beam(new Vector3(-0.04f, -0.04f, 0.18f), new Vector3(-0.04f, -0.04f, 1.04f), 0.065f, 0.052f, gunmetal, 6);
                rGeo.Beam(new Vector3(-0.04f, 0.02f, 0.56f), new Vector3(-0.04f, 0.02f, 1.12f), 0.036f, 0.026f, prism, 6);
                set.rightArmMesh = rGeo.Bake("LaserPrismRifle");
            }

            Register(set.legMesh);
            Register(set.torsoMesh);
            Register(set.leftArmMesh);
            Register(set.rightArmMesh);
            heroRigMeshCache[heroId] = set;
            return set;
        }

        private HeroRig BuildHeroRig(LaneHeroId heroId, string name, Transform parent, Material mat)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var renderers = new List<MeshRenderer>();
            HeroRigMeshSet meshes = GetOrBuildHeroRigMeshes(heroId);

            var rig = new HeroRig { root = go.transform };

            MeshRenderer AddPart(string partName, Transform partParent, Vector3 localPos, Mesh mesh)
            {
                var p = new GameObject(partName);
                p.transform.SetParent(partParent, false);
                p.transform.localPosition = localPos;
                p.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = p.AddComponent<MeshRenderer>();
                mr.sharedMaterial = mat;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
                renderers.Add(mr);
                return mr;
            }

            Transform NewPivot(string pivotName, Transform pivotParent, Vector3 localPos)
            {
                var p = new GameObject(pivotName);
                p.transform.SetParent(pivotParent, false);
                p.transform.localPosition = localPos;
                return p.transform;
            }

            if (heroId == LaneHeroId.Ogre)
            {
                rig.leftLegPivot = NewPivot("LeftLegPivot", go.transform, new Vector3(-0.24f, 0.72f, 0f));
                rig.rightLegPivot = NewPivot("RightLegPivot", go.transform, new Vector3(0.24f, 0.72f, 0f));
                AddPart("LeftLeg", rig.leftLegPivot, Vector3.zero, meshes.legMesh);
                AddPart("RightLeg", rig.rightLegPivot, Vector3.zero, meshes.legMesh);

                rig.bodyPivot = NewPivot("BodyPivot", go.transform, new Vector3(0f, 0.66f, 0f));
                AddPart("Torso", rig.bodyPivot, Vector3.zero, meshes.torsoMesh);

                rig.leftArmPivot = NewPivot("LeftArmPivot", rig.bodyPivot, new Vector3(-0.48f, 0.72f, 0.04f));
                AddPart("LeftArm", rig.leftArmPivot, Vector3.zero, meshes.leftArmMesh);

                rig.rightArmPivot = NewPivot("RightArmPivot", rig.bodyPivot, new Vector3(0.48f, 0.72f, 0.04f));
                AddPart("RightArmClub", rig.rightArmPivot, Vector3.zero, meshes.rightArmMesh);
            }
            else if (heroId == LaneHeroId.Miravel)
            {
                rig.leftLegPivot = NewPivot("LeftLegPivot", go.transform, new Vector3(-0.14f, 0.45f, 0f));
                rig.rightLegPivot = NewPivot("RightLegPivot", go.transform, new Vector3(0.14f, 0.45f, 0f));
                rig.bodyPivot = NewPivot("BodyPivot", go.transform, Vector3.zero);

                AddPart("Robe", rig.bodyPivot, Vector3.zero, meshes.torsoMesh);

                rig.leftArmPivot = NewPivot("LeftArmPivot", rig.bodyPivot, new Vector3(-0.30f, 1.02f, 0.06f));
                AddPart("LeftArm", rig.leftArmPivot, Vector3.zero, meshes.leftArmMesh);

                rig.rightArmPivot = NewPivot("RightArmPivot", rig.bodyPivot, new Vector3(0.32f, 1.02f, 0.08f));
                AddPart("StaffArm", rig.rightArmPivot, Vector3.zero, meshes.rightArmMesh);
            }
            else if (heroId == LaneHeroId.Swordsman)
            {
                rig.leftLegPivot = NewPivot("LeftLegPivot", go.transform, new Vector3(-0.16f, 0.56f, 0f));
                rig.rightLegPivot = NewPivot("RightLegPivot", go.transform, new Vector3(0.16f, 0.56f, 0f));
                AddPart("LeftLeg", rig.leftLegPivot, Vector3.zero, meshes.legMesh);
                AddPart("RightLeg", rig.rightLegPivot, Vector3.zero, meshes.legMesh);

                rig.bodyPivot = NewPivot("BodyPivot", go.transform, new Vector3(0f, 0.50f, 0f));
                AddPart("TorsoHat", rig.bodyPivot, Vector3.zero, meshes.torsoMesh);

                rig.leftArmPivot = NewPivot("LeftArmPivot", rig.bodyPivot, new Vector3(-0.34f, 0.42f, 0.06f));
                AddPart("LeftBlade", rig.leftArmPivot, Vector3.zero, meshes.leftArmMesh);

                rig.rightArmPivot = NewPivot("RightArmPivot", rig.bodyPivot, new Vector3(0.32f, 0.44f, 0.06f));
                AddPart("RightBlade", rig.rightArmPivot, Vector3.zero, meshes.rightArmMesh);
            }
            else if (heroId == LaneHeroId.AllPassive)
            {
                rig.leftLegPivot = NewPivot("LeftLegPivot", go.transform, new Vector3(-0.18f, 0.58f, 0f));
                rig.rightLegPivot = NewPivot("RightLegPivot", go.transform, new Vector3(0.18f, 0.58f, 0f));
                AddPart("LeftLeg", rig.leftLegPivot, Vector3.zero, meshes.legMesh);
                AddPart("RightLeg", rig.rightLegPivot, Vector3.zero, meshes.legMesh);

                rig.bodyPivot = NewPivot("BodyPivot", go.transform, new Vector3(0f, 0.56f, 0f));
                AddPart("TorsoCore", rig.bodyPivot, Vector3.zero, meshes.torsoMesh);

                rig.leftArmPivot = NewPivot("LeftArmPivot", rig.bodyPivot, new Vector3(-0.37f, 0.52f, 0.06f));
                AddPart("LeftGauntlet", rig.leftArmPivot, Vector3.zero, meshes.leftArmMesh);

                rig.rightArmPivot = NewPivot("RightArmPivot", rig.bodyPivot, new Vector3(0.37f, 0.52f, 0.06f));
                AddPart("RightGauntlet", rig.rightArmPivot, Vector3.zero, meshes.rightArmMesh);
            }
            else if (heroId == LaneHeroId.BombPlanter)
            {
                rig.leftLegPivot = NewPivot("LeftLegPivot", go.transform, new Vector3(-0.15f, 0.52f, 0f));
                rig.rightLegPivot = NewPivot("RightLegPivot", go.transform, new Vector3(0.15f, 0.52f, 0f));
                AddPart("LeftLeg", rig.leftLegPivot, Vector3.zero, meshes.legMesh);
                AddPart("RightLeg", rig.rightLegPivot, Vector3.zero, meshes.legMesh);

                rig.bodyPivot = NewPivot("BodyPivot", go.transform, new Vector3(0f, 0.52f, 0f));
                AddPart("TorsoSatchel", rig.bodyPivot, Vector3.zero, meshes.torsoMesh);

                rig.leftArmPivot = NewPivot("LeftArmPivot", rig.bodyPivot, new Vector3(-0.30f, 0.48f, 0.05f));
                AddPart("LeftArm", rig.leftArmPivot, Vector3.zero, meshes.leftArmMesh);

                rig.rightArmPivot = NewPivot("RightArmPivot", rig.bodyPivot, new Vector3(0.30f, 0.48f, 0.06f));
                AddPart("RightBombArm", rig.rightArmPivot, Vector3.zero, meshes.rightArmMesh);
            }
            else
            {
                rig.leftLegPivot = NewPivot("LeftLegPivot", go.transform, new Vector3(-0.15f, 0.54f, 0f));
                rig.rightLegPivot = NewPivot("RightLegPivot", go.transform, new Vector3(0.15f, 0.54f, 0f));
                AddPart("LeftLeg", rig.leftLegPivot, Vector3.zero, meshes.legMesh);
                AddPart("RightLeg", rig.rightLegPivot, Vector3.zero, meshes.legMesh);

                rig.bodyPivot = NewPivot("BodyPivot", go.transform, new Vector3(0f, 0.54f, 0f));
                AddPart("TorsoHelm", rig.bodyPivot, Vector3.zero, meshes.torsoMesh);

                rig.leftArmPivot = NewPivot("LeftArmPivot", rig.bodyPivot, new Vector3(-0.27f, 0.44f, 0.04f));
                AddPart("LeftArm", rig.leftArmPivot, Vector3.zero, meshes.leftArmMesh);

                rig.rightArmPivot = NewPivot("RightArmPivot", rig.bodyPivot, new Vector3(0.28f, 0.44f, 0.06f));
                AddPart("PrismRifle", rig.rightArmPivot, Vector3.zero, meshes.rightArmMesh);
            }

            rig.renderers = renderers.ToArray();
            return rig;
        }

        private sealed class MinionRig
        {
            public Transform root;
            public Transform bodyPivot;
            public Transform armPivot;
            public Transform leftLegPivot;
            public Transform rightLegPivot;
            public MeshRenderer[] renderers;
        }

        private sealed class MinionRigMeshSet
        {
            public Mesh bodyMesh;
            public Mesh armMesh;
            public Mesh legMesh;
        }

        private readonly Dictionary<(MinionKind, LaneTeam), MinionRigMeshSet> minionRigMeshCache =
            new Dictionary<(MinionKind, LaneTeam), MinionRigMeshSet>();

        private MinionRigMeshSet GetOrBuildMinionRigMeshes(MinionKind kind, LaneTeam team)
        {
            var key = (kind, team);
            if (minionRigMeshCache.TryGetValue(key, out MinionRigMeshSet cached)) return cached;

            var set = new MinionRigMeshSet();
            void Reg(Mesh m) { if (m != null) ownedMeshes.Add(m); }

            Color teamMain = team == LaneTeam.Blue ? new Color(0.28f, 0.56f, 0.88f) : new Color(0.86f, 0.30f, 0.26f);
            Color teamTrim = team == LaneTeam.Blue ? new Color(0.55f, 0.88f, 1.0f) : new Color(1.0f, 0.65f, 0.45f);
            Color wood = new Color(0.45f, 0.31f, 0.18f);
            Color stone = new Color(0.52f, 0.54f, 0.58f);

            if (kind == MinionKind.Catapult)
            {
                var bodyGeo = new DuelGeometry();
                bodyGeo.Column(new Vector3(0f, 0.14f, 0f), 0.30f, new Vector2(0.44f, 0.62f), new Vector2(0.38f, 0.52f), 6, wood);
                bodyGeo.Column(new Vector3(0f, 0.44f, 0.08f), 0.18f, new Vector2(0.26f, 0.36f), new Vector2(0.20f, 0.28f), 6, teamMain);
                set.bodyMesh = bodyGeo.Bake($"CatapultBody_{team}");

                var armGeo = new DuelGeometry();
                armGeo.Beam(Vector3.zero, new Vector3(0f, 0.52f, -0.45f), 0.06f, 0.05f, wood, 6);
                armGeo.Column(new Vector3(0f, 0.46f, -0.48f), 0.16f, new Vector2(0.18f, 0.18f), new Vector2(0.14f, 0.14f), 8, stone);
                set.armMesh = armGeo.Bake($"CatapultArm_{team}");

                var wheelGeo = new DuelGeometry();
                wheelGeo.Beam(new Vector3(-0.08f, 0f, 0f), new Vector3(0.08f, 0f, 0f), 0.20f, 0.20f, teamMain * 0.7f, 8);
                set.legMesh = wheelGeo.Bake($"CatapultWheel_{team}");
            }
            else if (kind == MinionKind.Ranged)
            {
                var bodyGeo = new DuelGeometry();
                bodyGeo.Column(Vector3.zero, 0.68f, new Vector2(0.22f, 0.22f), new Vector2(0.16f, 0.16f), 6, teamMain);
                bodyGeo.Column(new Vector3(0f, 0.68f, 0.02f), 0.22f, new Vector2(0.13f, 0.13f), new Vector2(0.08f, 0.08f), 6, teamTrim);
                set.bodyMesh = bodyGeo.Bake($"RangedBody_{team}");

                var armGeo = new DuelGeometry();
                armGeo.Beam(Vector3.zero, new Vector3(0.02f, 0.42f, 0.28f), 0.03f, 0.03f, wood, 5);
                armGeo.Column(new Vector3(0.02f, 0.42f, 0.28f), 0.14f, new Vector2(0.08f, 0.08f), new Vector2(0.03f, 0.03f), 6, teamTrim);
                set.armMesh = armGeo.Bake($"RangedStaff_{team}");

                var legGeo = new DuelGeometry();
                legGeo.Column(new Vector3(0f, -0.24f, 0f), 0.24f, new Vector2(0.06f, 0.06f), new Vector2(0.05f, 0.05f), 5, teamMain * 0.75f);
                set.legMesh = legGeo.Bake($"RangedLeg_{team}");
            }
            else
            {
                var bodyGeo = new DuelGeometry();
                bodyGeo.Column(Vector3.zero, 0.58f, new Vector2(0.27f, 0.24f), new Vector2(0.21f, 0.19f), 6, teamMain);
                bodyGeo.Column(new Vector3(0f, 0.58f, 0.02f), 0.20f, new Vector2(0.14f, 0.14f), new Vector2(0.11f, 0.11f), 6, teamTrim);
                set.bodyMesh = bodyGeo.Bake($"MeleeBody_{team}");

                var armGeo = new DuelGeometry();
                armGeo.Beam(Vector3.zero, new Vector3(0.03f, -0.14f, 0.34f), 0.04f, 0.03f, stone, 5);
                set.armMesh = armGeo.Bake($"MeleeSword_{team}");

                var legGeo = new DuelGeometry();
                legGeo.Column(new Vector3(0f, -0.24f, 0f), 0.24f, new Vector2(0.07f, 0.07f), new Vector2(0.06f, 0.06f), 5, teamMain * 0.72f);
                set.legMesh = legGeo.Bake($"MeleeLeg_{team}");
            }

            Reg(set.bodyMesh); Reg(set.armMesh); Reg(set.legMesh);
            minionRigMeshCache[key] = set;
            return set;
        }

        private MinionRig BuildMinionRig(MinionKind kind, LaneTeam team, string name, Transform parent, Material sharedMat)
        {
            MinionRigMeshSet set = GetOrBuildMinionRigMeshes(kind, team);
            var rootObj = new GameObject(name);
            rootObj.transform.SetParent(parent, false);
            var renderers = new List<MeshRenderer>(4);

            Transform NewPivot(string pivotName, Transform p, Vector3 localPos)
            {
                var g = new GameObject(pivotName);
                g.transform.SetParent(p, false);
                g.transform.localPosition = localPos;
                return g.transform;
            }
            void AddPart(string partName, Transform p, Vector3 localPos, Mesh mesh)
            {
                if (mesh == null) return;
                var g = new GameObject(partName);
                g.transform.SetParent(p, false);
                g.transform.localPosition = localPos;
                g.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = g.AddComponent<MeshRenderer>();
                mr.sharedMaterial = sharedMat;
                renderers.Add(mr);
            }

            var rig = new MinionRig { root = rootObj.transform };
            float legY = kind == MinionKind.Catapult ? 0.20f : 0.24f;
            float legX = kind == MinionKind.Catapult ? 0.44f : 0.11f;
            rig.leftLegPivot = NewPivot("LeftLeg", rig.root, new Vector3(-legX, legY, 0f));
            rig.rightLegPivot = NewPivot("RightLeg", rig.root, new Vector3(legX, legY, 0f));
            AddPart("LegL", rig.leftLegPivot, Vector3.zero, set.legMesh);
            AddPart("LegR", rig.rightLegPivot, Vector3.zero, set.legMesh);

            rig.bodyPivot = NewPivot("Body", rig.root, new Vector3(0f, kind == MinionKind.Catapult ? 0f : 0.22f, 0f));
            AddPart("Torso", rig.bodyPivot, Vector3.zero, set.bodyMesh);

            Vector3 armPos = kind == MinionKind.Catapult ? new Vector3(0f, 0.42f, 0.05f) : new Vector3(0.24f, 0.40f, 0.05f);
            rig.armPivot = NewPivot("WeaponArm", rig.bodyPivot, armPos);
            AddPart("Weapon", rig.armPivot, Vector3.zero, set.armMesh);
            rig.renderers = renderers.ToArray();
            return rig;
        }

        private static Mesh BuildMinionMesh(bool ranged)
        {
            var g = new DuelGeometry();
            Color armor = ranged ? new Color(0.48f, 0.46f, 0.62f) : new Color(0.55f, 0.56f, 0.52f);
            Color crest = new Color(0.88f, 0.86f, 0.80f);
            float h = ranged ? 0.88f : 0.78f;
            float r = ranged ? 0.22f : 0.28f;
            g.Column(Vector3.zero, h, new Vector2(r, r), new Vector2(r * 0.72f, r * 0.72f), 6, armor);
            g.Column(new Vector3(0f, h, 0.02f), 0.24f, new Vector2(0.14f, 0.14f), new Vector2(0.10f, 0.10f), 6, crest);
            if (ranged)
            {
                g.Beam(new Vector3(0.22f, 0.30f, 0.05f), new Vector3(0.24f, 1.15f, 0.28f), 0.03f, 0.03f, crest, 5);
            }
            return g.Bake(ranged ? "RangedMinionMesh" : "MeleeMinionMesh");
        }

        private static Mesh BuildOrbMesh()
        {
            var g = new DuelGeometry();
            Color outer = new Color(0.35f, 1f, 0.68f);
            g.Column(new Vector3(0f, -0.25f, 0f), 0.25f, new Vector2(0.08f, 0.08f), new Vector2(0.32f, 0.32f), 10, outer);
            g.Column(new Vector3(0f, 0f, 0f), 0.25f, new Vector2(0.32f, 0.32f), new Vector2(0.08f, 0.08f), 10, outer * 1.1f);
            return g.Bake("OrbMesh");
        }

        private static Mesh BuildProjectileMesh()
        {
            var g = new DuelGeometry();
            g.Column(new Vector3(0f, -0.14f, 0f), 0.28f, new Vector2(0.15f, 0.15f), new Vector2(0.15f, 0.15f), 8, Color.white);
            return g.Bake("ProjMesh");
        }

        private static Mesh BuildRingMesh(float innerR, float outerR, int sides)
        {
            var g = new DuelGeometry();
            for (int i = 0; i < sides; i++)
            {
                float a0 = i * Mathf.PI * 2f / sides;
                float a1 = (i + 1) * Mathf.PI * 2f / sides;
                Vector3 i0 = new Vector3(Mathf.Cos(a0) * innerR, 0f, Mathf.Sin(a0) * innerR);
                Vector3 o0 = new Vector3(Mathf.Cos(a0) * outerR, 0f, Mathf.Sin(a0) * outerR);
                Vector3 o1 = new Vector3(Mathf.Cos(a1) * outerR, 0f, Mathf.Sin(a1) * outerR);
                Vector3 i1 = new Vector3(Mathf.Cos(a1) * innerR, 0f, Mathf.Sin(a1) * innerR);
                g.Quad(i0, o0, o1, i1, Vector3.up, Color.white);
            }
            return g.Bake("RingMesh");
        }

        private static Mesh BuildForwardBeamMesh()
        {
            var g = new DuelGeometry();
            g.Quad(
                new Vector3(-0.5f, 0f, 0f),
                new Vector3(-0.5f, 0f, 1f),
                new Vector3(0.5f, 0f, 1f),
                new Vector3(0.5f, 0f, 0f),
                Vector3.up, Color.white);
            return g.Bake("BeamQuadMesh");
        }

        private static Mesh BuildConeMesh(float cosHalfAngle, int segments)
        {
            var g = new DuelGeometry();
            float halfAngle = Mathf.Acos(Mathf.Clamp(cosHalfAngle, -0.95f, 0.98f));
            for (int i = 0; i < segments; i++)
            {
                float a0 = Mathf.Lerp(-halfAngle, halfAngle, i / (float)segments);
                float a1 = Mathf.Lerp(-halfAngle, halfAngle, (i + 1) / (float)segments);
                Vector3 p0 = new Vector3(Mathf.Sin(a0), 0f, Mathf.Cos(a0));
                Vector3 p1 = new Vector3(Mathf.Sin(a1), 0f, Mathf.Cos(a1));
                g.Face(Vector3.zero, p0, p1, Vector3.up, Color.white);
            }
            return g.Bake("ConeArcMesh");
        }
    }
}
