using System.Collections.Generic;
using Moba.Duel;
using UnityEngine;

namespace Moba.LaneSlice
{
    public sealed partial class LaneWorld
    {
        private sealed class MonsterRig
        {
            public Transform root;
            public Transform bodyPivot;
            public Transform headPivot;
            public Transform leftArmPivot;
            public Transform rightArmPivot;
            public Transform leftLegPivot;
            public Transform rightLegPivot;
            public MeshRenderer[] renderers;
        }

        private sealed class MonsterRigMeshSet
        {
            public Mesh bodyMesh;
            public Mesh headMesh;
            public Mesh weaponMesh;
            public Mesh legMesh;
        }

        private sealed class MonsterVisual
        {
            public GameObject go;
            public MonsterRig rig;
            public MonsterArchetype archetype;
            public bool isRanged;
            public MeshRenderer[] renderers;
            public MaterialPropertyBlock mpb;

            public GameObject slamOuter;
            public GameObject slamInner;
            public Material slamOuterMat;
            public Material slamInnerMat;

            public Vector3 targetPos;
            public float targetYaw;
            public float baseScale = 1f;
            public float simSpeed;
            public bool provoked;
            public bool returning;
            public bool isRiverWanderer;
            public bool attacking;
            public float attackProgress;
            public bool recovering;
            public bool slamWindup;
            public float slamProgress;
            public Vector2 slamPos;
            public float slamRadius;
            public bool initialized;
        }

        private readonly Dictionary<int, MonsterVisual> monsterVisuals = new Dictionary<int, MonsterVisual>();
        private readonly Dictionary<(MonsterArchetype, bool), MonsterRigMeshSet> monsterRigMeshCache =
            new Dictionary<(MonsterArchetype, bool), MonsterRigMeshSet>();

        private MonsterRigMeshSet GetOrBuildMonsterRigMeshes(MonsterArchetype archetype, bool isRanged)
        {
            var key = (archetype, isRanged);
            if (monsterRigMeshCache.TryGetValue(key, out MonsterRigMeshSet cached)) return cached;

            var set = new MonsterRigMeshSet();
            void Reg(Mesh m) { if (m != null) ownedMeshes.Add(m); }

            Color bone = new Color(0.90f, 0.86f, 0.72f);
            Color dark = new Color(0.18f, 0.20f, 0.19f);

            if (archetype == MonsterArchetype.RiverWanderer)
            {
                Color shell = new Color(0.16f, 0.76f, 0.84f);
                Color belly = new Color(0.24f, 0.44f, 0.56f);
                Color glow = new Color(0.60f, 1.0f, 0.96f);

                var b = new DuelGeometry();
                b.Column(new Vector3(0f, 0.14f, 0f), 0.24f, new Vector2(0.56f, 0.66f), new Vector2(0.46f, 0.54f), 8, belly);
                b.Column(new Vector3(0f, 0.36f, -0.02f), 0.22f, new Vector2(0.48f, 0.56f), new Vector2(0.22f, 0.28f), 8, shell);
                b.Column(new Vector3(0f, 0.52f, -0.04f), 0.08f, new Vector2(0.18f, 0.22f), new Vector2(0.10f, 0.12f), 6, glow);
                set.bodyMesh = b.Bake("WandererShell");

                var h = new DuelGeometry();
                h.Column(new Vector3(0f, 0f, 0.42f), 0.14f, new Vector2(0.18f, 0.20f), new Vector2(0.14f, 0.16f), 6, shell);
                h.Column(new Vector3(-0.08f, 0.08f, 0.56f), 0.06f, new Vector2(0.05f, 0.05f), new Vector2(0.04f, 0.04f), 5, glow);
                h.Column(new Vector3(0.08f, 0.08f, 0.56f), 0.06f, new Vector2(0.05f, 0.05f), new Vector2(0.04f, 0.04f), 5, glow);
                set.headMesh = h.Bake("WandererHead");

                var w = new DuelGeometry();
                w.Beam(Vector3.zero, new Vector3(0.10f, -0.04f, 0.28f), 0.055f, 0.03f, glow, 5);
                set.weaponMesh = w.Bake("WandererFeeler");

                var l = new DuelGeometry();
                l.Beam(Vector3.zero, new Vector3(0.16f, -0.16f, 0.10f), 0.055f, 0.03f, belly, 5);
                set.legMesh = l.Bake("WandererLeg");
            }
            else if (archetype == MonsterArchetype.MajorSiege)
            {
                Color plate = new Color(0.26f, 0.12f, 0.14f);
                Color crimson = new Color(0.92f, 0.24f, 0.16f);
                Color ember = new Color(1.0f, 0.62f, 0.18f);

                var b = new DuelGeometry();
                b.Column(Vector3.zero, 1.05f, new Vector2(0.72f, 0.60f), new Vector2(0.82f, 0.68f), 8, plate);
                b.Column(new Vector3(0f, 0.55f, 0.36f), 0.34f, new Vector2(0.28f, 0.16f), new Vector2(0.22f, 0.14f), 6, ember);
                b.Beam(new Vector3(-0.75f, 0.92f, 0f), new Vector3(-0.98f, 1.38f, -0.05f), 0.16f, 0.04f, crimson, 6);
                b.Beam(new Vector3(0.75f, 0.92f, 0f), new Vector3(0.98f, 1.38f, -0.05f), 0.16f, 0.04f, crimson, 6);
                set.bodyMesh = b.Bake("SiegeBody");

                var h = new DuelGeometry();
                h.Column(Vector3.zero, 0.44f, new Vector2(0.36f, 0.36f), new Vector2(0.28f, 0.30f), 7, crimson);
                h.Beam(new Vector3(-0.24f, 0.32f, 0.12f), new Vector3(-0.44f, 0.68f, 0.42f), 0.11f, 0.025f, bone, 5);
                h.Beam(new Vector3(0.24f, 0.32f, 0.12f), new Vector3(0.44f, 0.68f, 0.42f), 0.11f, 0.025f, bone, 5);
                set.headMesh = h.Bake("SiegeHead");

                var w = new DuelGeometry();
                w.Beam(Vector3.zero, new Vector3(0f, -0.58f, 0.32f), 0.20f, 0.24f, plate, 6);
                w.Column(new Vector3(0f, -0.64f, 0.34f), 0.32f, new Vector2(0.26f, 0.28f), new Vector2(0.20f, 0.22f), 6, ember);
                set.weaponMesh = w.Bake("SiegeClaw");

                var l = new DuelGeometry();
                l.Column(new Vector3(0f, -0.55f, 0f), 0.55f, new Vector2(0.24f, 0.26f), new Vector2(0.20f, 0.22f), 6, plate);
                set.legMesh = l.Bake("SiegeLeg");
            }
            else if (archetype == MonsterArchetype.MajorProsperity)
            {
                Color jade = new Color(0.14f, 0.58f, 0.42f);
                Color gold = new Color(0.95f, 0.80f, 0.26f);
                Color radiant = new Color(0.38f, 1.0f, 0.72f);

                var b = new DuelGeometry();
                b.Column(Vector3.zero, 0.96f, new Vector2(0.60f, 0.54f), new Vector2(0.68f, 0.58f), 8, jade);
                b.Column(new Vector3(0f, 0.48f, 0.32f), 0.32f, new Vector2(0.24f, 0.14f), new Vector2(0.20f, 0.12f), 8, radiant);
                b.Column(new Vector3(0f, 0.85f, -0.22f), 0.46f, new Vector2(0.26f, 0.12f), new Vector2(0.08f, 0.06f), 6, gold);
                set.bodyMesh = b.Bake("ProspBody");

                var h = new DuelGeometry();
                h.Column(Vector3.zero, 0.42f, new Vector2(0.30f, 0.36f), new Vector2(0.20f, 0.24f), 7, jade);
                h.Beam(new Vector3(-0.18f, 0.28f, 0f), new Vector3(-0.34f, 0.72f, -0.18f), 0.08f, 0.02f, gold, 5);
                h.Beam(new Vector3(0.18f, 0.28f, 0f), new Vector3(0.34f, 0.72f, -0.18f), 0.08f, 0.02f, gold, 5);
                set.headMesh = h.Bake("ProspHead");

                var w = new DuelGeometry();
                w.Beam(Vector3.zero, new Vector3(0f, -0.52f, 0.34f), 0.16f, 0.14f, jade, 6);
                w.Column(new Vector3(0f, -0.56f, 0.42f), 0.24f, new Vector2(0.18f, 0.18f), new Vector2(0.06f, 0.06f), 6, radiant);
                set.weaponMesh = w.Bake("ProspClaw");

                var l = new DuelGeometry();
                l.Column(new Vector3(0f, -0.50f, 0f), 0.50f, new Vector2(0.20f, 0.22f), new Vector2(0.16f, 0.18f), 6, jade);
                set.legMesh = l.Bake("ProspLeg");
            }
            else if (archetype == MonsterArchetype.VitalityBuff || archetype == MonsterArchetype.WandererBuff)
            {
                bool vit = archetype == MonsterArchetype.VitalityBuff;
                Color bark = vit ? new Color(0.56f, 0.28f, 0.16f) : new Color(0.22f, 0.26f, 0.48f);
                Color crest = vit ? new Color(1.0f, 0.58f, 0.18f) : new Color(0.36f, 0.90f, 1.0f);

                var b = new DuelGeometry();
                b.Column(Vector3.zero, 0.82f, new Vector2(0.46f, 0.40f), new Vector2(0.52f, 0.44f), 8, bark);
                b.Column(new Vector3(0f, 0.42f, 0.24f), 0.26f, new Vector2(0.20f, 0.12f), new Vector2(0.16f, 0.10f), 6, crest);
                set.bodyMesh = b.Bake($"BuffBody_{archetype}");

                var h = new DuelGeometry();
                h.Column(Vector3.zero, 0.34f, new Vector2(0.24f, 0.26f), new Vector2(0.20f, 0.22f), 7, bark);
                h.Beam(new Vector3(-0.18f, 0.24f, 0.04f), new Vector3(-0.34f, 0.58f, 0.12f), 0.07f, 0.02f, crest, 5);
                h.Beam(new Vector3(0.18f, 0.24f, 0.04f), new Vector3(0.34f, 0.58f, 0.12f), 0.07f, 0.02f, crest, 5);
                set.headMesh = h.Bake($"BuffHead_{archetype}");

                var w = new DuelGeometry();
                w.Beam(Vector3.zero, new Vector3(0.02f, -0.44f, 0.26f), 0.13f, 0.16f, bark, 6);
                w.Column(new Vector3(0.02f, -0.48f, 0.30f), 0.22f, new Vector2(0.18f, 0.18f), new Vector2(0.10f, 0.10f), 6, crest);
                set.weaponMesh = w.Bake($"BuffArm_{archetype}");

                var l = new DuelGeometry();
                l.Column(new Vector3(0f, -0.42f, 0f), 0.42f, new Vector2(0.15f, 0.16f), new Vector2(0.12f, 0.14f), 6, bark);
                set.legMesh = l.Bake($"BuffLeg_{archetype}");
            }
            else if (archetype == MonsterArchetype.HeavySolo)
            {
                Color granite = new Color(0.42f, 0.45f, 0.44f);
                Color moss = new Color(0.28f, 0.54f, 0.28f);

                var b = new DuelGeometry();
                b.Column(Vector3.zero, 0.78f, new Vector2(0.50f, 0.44f), new Vector2(0.56f, 0.48f), 6, granite);
                b.Column(new Vector3(0f, 0.62f, 0f), 0.18f, new Vector2(0.54f, 0.44f), new Vector2(0.46f, 0.36f), 6, moss);
                set.bodyMesh = b.Bake("GolemBody");

                var h = new DuelGeometry();
                h.Column(Vector3.zero, 0.30f, new Vector2(0.26f, 0.26f), new Vector2(0.22f, 0.22f), 6, granite);
                h.Column(new Vector3(0f, 0.14f, 0.22f), 0.08f, new Vector2(0.16f, 0.06f), new Vector2(0.14f, 0.06f), 5, new Color(0.95f, 0.78f, 0.30f));
                set.headMesh = h.Bake("GolemHead");

                var w = new DuelGeometry();
                w.Beam(Vector3.zero, new Vector3(0f, -0.42f, 0.20f), 0.18f, 0.22f, granite, 6);
                set.weaponMesh = w.Bake("GolemFist");

                var l = new DuelGeometry();
                l.Column(new Vector3(0f, -0.38f, 0f), 0.38f, new Vector2(0.18f, 0.20f), new Vector2(0.16f, 0.18f), 6, granite);
                set.legMesh = l.Bake("GolemLeg");
            }
            else if (archetype == MonsterArchetype.MixedTrio)
            {
                Color hide = new Color(0.52f, 0.34f, 0.22f);
                Color mane = new Color(0.32f, 0.20f, 0.14f);

                var b = new DuelGeometry();
                b.Column(Vector3.zero, 0.56f, new Vector2(0.34f, 0.44f), new Vector2(0.30f, 0.38f), 6, hide);
                b.Column(new Vector3(0f, 0.42f, -0.02f), 0.16f, new Vector2(0.14f, 0.36f), new Vector2(0.08f, 0.28f), 5, mane);
                set.bodyMesh = b.Bake("BoarAlphaBody");

                var h = new DuelGeometry();
                h.Column(new Vector3(0f, 0f, 0.08f), 0.26f, new Vector2(0.22f, 0.28f), new Vector2(0.16f, 0.20f), 6, hide);
                h.Beam(new Vector3(-0.14f, 0.08f, 0.24f), new Vector3(-0.24f, 0.24f, 0.40f), 0.05f, 0.015f, bone, 5);
                h.Beam(new Vector3(0.14f, 0.08f, 0.24f), new Vector3(0.24f, 0.24f, 0.40f), 0.05f, 0.015f, bone, 5);
                set.headMesh = h.Bake("BoarAlphaHead");

                var w = new DuelGeometry();
                w.Beam(Vector3.zero, new Vector3(0f, -0.26f, 0.22f), 0.09f, 0.06f, mane, 5);
                set.weaponMesh = w.Bake("BoarClaw");

                var l = new DuelGeometry();
                l.Column(new Vector3(0f, -0.28f, 0f), 0.28f, new Vector2(0.09f, 0.10f), new Vector2(0.07f, 0.08f), 5, mane);
                set.legMesh = l.Bake("BoarLeg");
            }
            else if (isRanged)
            {
                Color teal = new Color(0.28f, 0.60f, 0.52f);
                Color venom = new Color(0.62f, 0.96f, 0.32f);

                var b = new DuelGeometry();
                b.Column(Vector3.zero, 0.44f, new Vector2(0.22f, 0.22f), new Vector2(0.18f, 0.18f), 6, teal);
                set.bodyMesh = b.Bake("SpitterBody");

                var h = new DuelGeometry();
                h.Column(Vector3.zero, 0.20f, new Vector2(0.16f, 0.18f), new Vector2(0.11f, 0.12f), 6, teal);
                h.Column(new Vector3(0f, 0.10f, 0.16f), 0.08f, new Vector2(0.10f, 0.08f), new Vector2(0.06f, 0.06f), 5, venom);
                set.headMesh = h.Bake("SpitterHead");

                var w = new DuelGeometry();
                w.Beam(Vector3.zero, new Vector3(0f, 0.18f, 0.28f), 0.045f, 0.045f, dark, 5);
                w.Column(new Vector3(0f, 0.18f, 0.30f), 0.12f, new Vector2(0.09f, 0.09f), new Vector2(0.04f, 0.04f), 6, venom);
                set.weaponMesh = w.Bake("SpitterOrb");

                var l = new DuelGeometry();
                l.Column(new Vector3(0f, -0.22f, 0f), 0.22f, new Vector2(0.06f, 0.06f), new Vector2(0.05f, 0.05f), 5, dark);
                set.legMesh = l.Bake("SpitterLeg");
            }
            else
            {
                Color coat = new Color(0.42f, 0.54f, 0.32f);
                Color eye = new Color(1.0f, 0.86f, 0.28f);

                var b = new DuelGeometry();
                b.Column(Vector3.zero, 0.42f, new Vector2(0.22f, 0.30f), new Vector2(0.18f, 0.26f), 6, coat);
                set.bodyMesh = b.Bake("HoundBody");

                var h = new DuelGeometry();
                h.Column(new Vector3(0f, 0f, 0.06f), 0.20f, new Vector2(0.15f, 0.22f), new Vector2(0.10f, 0.14f), 6, coat);
                h.Column(new Vector3(-0.07f, 0.16f, -0.02f), 0.10f, new Vector2(0.04f, 0.04f), new Vector2(0.01f, 0.01f), 4, eye);
                h.Column(new Vector3(0.07f, 0.16f, -0.02f), 0.10f, new Vector2(0.04f, 0.04f), new Vector2(0.01f, 0.01f), 4, eye);
                set.headMesh = h.Bake("HoundHead");

                var w = new DuelGeometry();
                w.Beam(Vector3.zero, new Vector3(0f, -0.18f, 0.22f), 0.055f, 0.03f, bone, 5);
                set.weaponMesh = w.Bake("HoundClaw");

                var l = new DuelGeometry();
                l.Column(new Vector3(0f, -0.22f, 0f), 0.22f, new Vector2(0.06f, 0.07f), new Vector2(0.05f, 0.05f), 5, dark);
                set.legMesh = l.Bake("HoundLeg");
            }

            Reg(set.bodyMesh); Reg(set.headMesh); Reg(set.weaponMesh); Reg(set.legMesh);
            monsterRigMeshCache[key] = set;
            return set;
        }

        private MonsterVisual BuildMonsterVisual(MonsterSnap mon)
        {
            MonsterRigMeshSet set = GetOrBuildMonsterRigMeshes(mon.archetype, mon.isRanged);
            var go = new GameObject($"Monster_{mon.archetype}_{mon.id}");
            go.transform.SetParent(root, false);
            var renderers = new List<MeshRenderer>(6);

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
                mr.sharedMaterial = vertexMat;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
                renderers.Add(mr);
            }

            var rig = new MonsterRig { root = go.transform };
            bool isLarge = mon.archetype == MonsterArchetype.MajorSiege || mon.archetype == MonsterArchetype.MajorProsperity;
            bool isBuffOrHeavy = mon.isBuff || mon.archetype == MonsterArchetype.HeavySolo;
            float hipY = isLarge ? 0.50f : (isBuffOrHeavy ? 0.40f : (mon.isRiverWanderer ? 0.16f : 0.24f));
            float legSpread = isLarge ? 0.36f : (isBuffOrHeavy ? 0.25f : (mon.isRiverWanderer ? 0.32f : 0.14f));

            rig.leftLegPivot = NewPivot("LeftLeg", rig.root, new Vector3(-legSpread, hipY, 0f));
            rig.rightLegPivot = NewPivot("RightLeg", rig.root, new Vector3(legSpread, hipY, 0f));
            AddPart("LegL", rig.leftLegPivot, Vector3.zero, set.legMesh);
            AddPart("LegR", rig.rightLegPivot, Vector3.zero, set.legMesh);

            rig.bodyPivot = NewPivot("Body", rig.root, new Vector3(0f, hipY * 0.92f, 0f));
            AddPart("Torso", rig.bodyPivot, Vector3.zero, set.bodyMesh);

            float headY = isLarge ? 1.00f : (isBuffOrHeavy ? 0.78f : (mon.isRiverWanderer ? 0.18f : 0.42f));
            rig.headPivot = NewPivot("Head", rig.bodyPivot, new Vector3(0f, headY, isLarge || isBuffOrHeavy ? 0.12f : 0.08f));
            AddPart("HeadMesh", rig.headPivot, Vector3.zero, set.headMesh);

            float armX = isLarge ? 0.68f : (isBuffOrHeavy ? 0.48f : (mon.isRiverWanderer ? 0.30f : 0.24f));
            float armY = isLarge ? 0.78f : (isBuffOrHeavy ? 0.62f : (mon.isRiverWanderer ? 0.18f : 0.30f));
            rig.leftArmPivot = NewPivot("LeftArm", rig.bodyPivot, new Vector3(-armX, armY, 0.06f));
            rig.rightArmPivot = NewPivot("RightArm", rig.bodyPivot, new Vector3(armX, armY, 0.06f));
            AddPart("ClawL", rig.leftArmPivot, Vector3.zero, set.weaponMesh);
            AddPart("ClawR", rig.rightArmPivot, Vector3.zero, set.weaponMesh);

            rig.renderers = renderers.ToArray();

            var vis = new MonsterVisual
            {
                go = go,
                rig = rig,
                archetype = mon.archetype,
                isRanged = mon.isRanged,
                renderers = rig.renderers,
                mpb = new MaterialPropertyBlock(),
                isRiverWanderer = mon.isRiverWanderer,
                baseScale = mon.archetype == MonsterArchetype.MajorSiege ? 1.48f
                    : (mon.archetype == MonsterArchetype.MajorProsperity ? 1.40f
                    : (mon.isBuff ? 1.24f
                    : (mon.archetype == MonsterArchetype.HeavySolo ? 1.18f
                    : (mon.archetype == MonsterArchetype.MixedTrio ? 1.06f
                    : (mon.isRiverWanderer ? 1.05f : 0.92f))))),
            };

            if (mon.isBuff || mon.archetype == MonsterArchetype.HeavySolo ||
                mon.archetype == MonsterArchetype.MajorSiege || mon.archetype == MonsterArchetype.MajorProsperity)
            {
                vis.slamOuter = CreateUnlitMesh($"MonSlamOuter_{mon.id}", ringMesh, new Color(1f, 0.28f, 0.16f, 0.75f));
                vis.slamInner = CreateUnlitMesh($"MonSlamInner_{mon.id}", ringMesh, new Color(1f, 0.62f, 0.20f, 0.55f));
                vis.slamOuterMat = vis.slamOuter.GetComponent<MeshRenderer>().sharedMaterial;
                vis.slamInnerMat = vis.slamInner.GetComponent<MeshRenderer>().sharedMaterial;
                vis.slamOuter.SetActive(false);
                vis.slamInner.SetActive(false);
            }

            return vis;
        }

        private void SyncMonsterVisuals(LaneSnapshot snap, LaneTeam localTeam, bool revealAll)
        {
            var activeMonsters = new HashSet<int>();
            if (snap.monsters != null)
            {
                for (int i = 0; i < snap.monsters.Count; i++)
                {
                    MonsterSnap mon = snap.monsters[i];
                    if (mon.hp <= 0f) continue;
                    activeMonsters.Add(mon.id);

                    if (!monsterVisuals.TryGetValue(mon.id, out MonsterVisual vis) ||
                        vis.archetype != mon.archetype || vis.isRanged != mon.isRanged)
                    {
                        DestroyMonsterVisual(vis);
                        vis = BuildMonsterVisual(mon);
                        monsterVisuals[mon.id] = vis;
                    }

                    bool monVis = revealAll || !snap.isStandardMode ||
                        (localTeam == LaneTeam.Blue ? mon.visibleToBlue : mon.visibleToRed);
                    vis.go.SetActive(monVis);

                    vis.targetPos = ToWorld(mon.x, mon.y);
                    vis.targetYaw = mon.headingDeg;
                    vis.simSpeed = mon.speed;
                    vis.provoked = mon.provoked;
                    vis.returning = mon.returning;
                    vis.isRiverWanderer = mon.isRiverWanderer;
                    vis.attacking = mon.attacking;
                    vis.attackProgress = mon.attackProgress;
                    vis.recovering = mon.recovering;
                    vis.slamWindup = mon.slamWindup;
                    vis.slamProgress = mon.slamProgress;
                    vis.slamPos = new Vector2(mon.slamX, mon.slamY);
                    vis.slamRadius = mon.slamRadius;

                    Color tint = Color.white;
                    if (mon.slamWindup) tint = new Color(1f, 0.74f, 0.52f, 1f);
                    else if (mon.returning) tint = new Color(0.75f, 0.90f, 1f, 1f);
                    else if (mon.isRiverWanderer && mon.provoked) tint = new Color(0.75f, 1f, 1f, 1f);

                    for (int r = 0; r < vis.renderers.Length; r++)
                    {
                        if (vis.renderers[r] == null) continue;
                        vis.mpb.SetColor("_Color", tint);
                        vis.renderers[r].SetPropertyBlock(vis.mpb);
                    }

                    if (!vis.initialized)
                    {
                        vis.go.transform.position = vis.targetPos;
                        vis.go.transform.rotation = Quaternion.Euler(0f, vis.targetYaw, 0f);
                        vis.go.transform.localScale = Vector3.one * vis.baseScale;
                        vis.initialized = true;
                    }

                    if (vis.slamOuter != null && vis.slamInner != null)
                    {
                        bool showSlam = monVis && mon.slamWindup && mon.slamRadius > 0.5f;
                        vis.slamOuter.SetActive(showSlam);
                        vis.slamInner.SetActive(showSlam);
                        if (showSlam)
                        {
                            float sr = mon.slamRadius;
                            vis.slamOuter.transform.position = ToWorld(mon.slamX, mon.slamY, 0.08f);
                            vis.slamOuter.transform.localScale = new Vector3(sr, 1f, sr);
                            float ir = Mathf.Lerp(0.15f * sr, sr, Mathf.Clamp01(mon.slamProgress));
                            vis.slamInner.transform.position = ToWorld(mon.slamX, mon.slamY, 0.095f);
                            vis.slamInner.transform.localScale = new Vector3(ir, 1f, ir);
                        }
                    }
                }
            }

            var staleIds = new List<int>();
            foreach (var kv in monsterVisuals)
            {
                if (!activeMonsters.Contains(kv.Key)) staleIds.Add(kv.Key);
            }
            for (int i = 0; i < staleIds.Count; i++)
            {
                DestroyMonsterVisual(monsterVisuals[staleIds[i]]);
                monsterVisuals.Remove(staleIds[i]);
            }
        }

        private static void DestroyMonsterVisual(MonsterVisual vis)
        {
            if (vis == null) return;
            if (vis.go) Object.Destroy(vis.go);
            if (vis.slamOuter) Object.Destroy(vis.slamOuter);
            if (vis.slamInner) Object.Destroy(vis.slamInner);
            if (vis.slamOuterMat) Object.Destroy(vis.slamOuterMat);
            if (vis.slamInnerMat) Object.Destroy(vis.slamInnerMat);
        }

        private void ClearAllMonsterVisuals()
        {
            foreach (var kv in monsterVisuals) DestroyMonsterVisual(kv.Value);
            monsterVisuals.Clear();
        }

        private void AnimateMonsterRig(MonsterVisual vis, float dt)
        {
            if (vis == null || vis.go == null || !vis.go.activeSelf) return;

            float lerpT = 1f - Mathf.Exp(-18f * dt);
            vis.go.transform.position = Vector3.Lerp(vis.go.transform.position, vis.targetPos, lerpT);
            Quaternion targetRot = Quaternion.Euler(0f, vis.targetYaw, 0f);
            vis.go.transform.rotation = Quaternion.Slerp(vis.go.transform.rotation, targetRot, 1f - Mathf.Exp(-16f * dt));
            vis.go.transform.localScale = Vector3.one * vis.baseScale;

            MonsterRig rig = vis.rig;
            if (rig == null) return;

            float t = Time.time;
            float moveRatio = Mathf.Clamp01(vis.simSpeed / 2.2f);
            float walkFreq = vis.isRiverWanderer && vis.provoked ? 16f : 10f;
            float stride = moveRatio * Mathf.Sin(t * walkFreq) * 28f;
            float breath = Mathf.Sin(t * 2.6f + vis.targetPos.x) * 0.025f;

            Vector3 bodyRot = new Vector3(moveRatio * 7f, 0f, 0f);
            Vector3 headRot = Vector3.zero;
            Vector3 leftArmRot = new Vector3(-stride * 0.6f, 0f, -6f);
            Vector3 rightArmRot = new Vector3(stride * 0.6f, 0f, 6f);
            float bodyLift = breath;

            if (vis.isRiverWanderer)
            {
                if (vis.provoked)
                {
                    // Rapid fleeing scuttle wobble with zero attack swing
                    bodyRot = new Vector3(12f, Mathf.Sin(t * 18f) * 14f, Mathf.Cos(t * 18f) * 8f);
                    bodyLift = Mathf.Abs(Mathf.Sin(t * 16f)) * 0.09f;
                    leftArmRot = new Vector3(Mathf.Sin(t * 20f) * 24f, 0f, -18f);
                    rightArmRot = new Vector3(-Mathf.Sin(t * 20f) * 24f, 0f, 18f);
                }
            }
            else if (vis.slamWindup)
            {
                float p = Mathf.Clamp01(vis.slamProgress);
                if (p < 0.78f)
                {
                    float r = p / 0.78f;
                    bodyRot = new Vector3(-24f * r, 0f, 0f);
                    bodyLift = 0.24f * r;
                    leftArmRot = new Vector3(-115f * r, 0f, -16f);
                    rightArmRot = new Vector3(-115f * r, 0f, 16f);
                }
                else
                {
                    float s = (p - 0.78f) / 0.22f;
                    bodyRot = new Vector3(Mathf.Lerp(-24f, 34f, s), 0f, 0f);
                    bodyLift = Mathf.Lerp(0.24f, -0.04f, s);
                    leftArmRot = new Vector3(Mathf.Lerp(-115f, 70f, s), 0f, -6f);
                    rightArmRot = new Vector3(Mathf.Lerp(-115f, 70f, s), 0f, 6f);
                }
            }
            else if (vis.attacking)
            {
                float p = Mathf.Clamp01(vis.attackProgress);
                if (p < 0.70f)
                {
                    float r = p / 0.70f;
                    bodyRot = new Vector3(-14f * r, -16f * r, 0f);
                    rightArmRot = new Vector3(-68f * r, 0f, 14f);
                    leftArmRot = new Vector3(-22f * r, 0f, -10f);
                }
                else
                {
                    float s = (p - 0.70f) / 0.30f;
                    bodyRot = new Vector3(Mathf.Lerp(-14f, 22f, s), Mathf.Lerp(-16f, 20f, s), 0f);
                    rightArmRot = new Vector3(Mathf.Lerp(-68f, 72f, s), 0f, 4f);
                    leftArmRot = new Vector3(Mathf.Lerp(-22f, 26f, s), 0f, -8f);
                }
            }
            else if (vis.recovering)
            {
                bodyRot = new Vector3(10f, 6f, 0f);
                rightArmRot = new Vector3(26f, 0f, 6f);
            }

            if (rig.bodyPivot != null)
            {
                Vector3 bp = rig.bodyPivot.localPosition;
                float baseHipY = (vis.archetype == MonsterArchetype.MajorSiege || vis.archetype == MonsterArchetype.MajorProsperity ? 0.50f
                    : (vis.archetype == MonsterArchetype.VitalityBuff || vis.archetype == MonsterArchetype.WandererBuff || vis.archetype == MonsterArchetype.HeavySolo ? 0.40f
                    : (vis.isRiverWanderer ? 0.16f : 0.24f))) * 0.92f;
                bp.y = baseHipY + bodyLift;
                rig.bodyPivot.localPosition = bp;
                rig.bodyPivot.localRotation = Quaternion.Slerp(rig.bodyPivot.localRotation, Quaternion.Euler(bodyRot), 1f - Mathf.Exp(-18f * dt));
            }
            if (rig.headPivot != null) rig.headPivot.localRotation = Quaternion.Slerp(rig.headPivot.localRotation, Quaternion.Euler(headRot), 1f - Mathf.Exp(-16f * dt));
            if (rig.leftArmPivot != null) rig.leftArmPivot.localRotation = Quaternion.Slerp(rig.leftArmPivot.localRotation, Quaternion.Euler(leftArmRot), 1f - Mathf.Exp(-20f * dt));
            if (rig.rightArmPivot != null) rig.rightArmPivot.localRotation = Quaternion.Slerp(rig.rightArmPivot.localRotation, Quaternion.Euler(rightArmRot), 1f - Mathf.Exp(-20f * dt));
            if (rig.leftLegPivot != null) rig.leftLegPivot.localRotation = Quaternion.Euler(stride, 0f, 0f);
            if (rig.rightLegPivot != null) rig.rightLegPivot.localRotation = Quaternion.Euler(-stride, 0f, 0f);
        }
    }
}
