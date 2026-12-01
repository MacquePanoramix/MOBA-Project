using System;
using System.Collections.Generic;
using UnityEngine;

namespace Moba.LaneSlice
{
    public enum PreviewStatField
    {
        AttackDamage = 0,
        Strength = 1,
        Agility = 2,
        Intelligence = 3,
        AttackSpeed = 4,
        AbilityHaste = 5,
        HealPower = 6,
        MaxHp = 7,
        MaxMana = 8,
        ManaRegen = 9,
        ResourceCostReduction = 10,
    }

    public readonly struct PreviewSliderSpec
    {
        public readonly PreviewStatField Field;
        public readonly string Label;
        public readonly string ColorHex;
        public readonly float Min;
        public readonly float Max;
        public readonly float Step;
        public readonly bool AsPercent;

        public PreviewSliderSpec(
            PreviewStatField field,
            string label,
            string colorHex,
            float min,
            float max,
            float step,
            bool asPercent = false)
        {
            Field = field;
            Label = label;
            ColorHex = colorHex;
            Min = min;
            Max = max;
            Step = step;
            AsPercent = asPercent;
        }
    }

    public enum PreviewMode : byte
    {
        HeroAbility = 0,
        ItemPassive = 1,
    }

    /// <summary>
    /// Isolated, self-contained in-engine ability & item passive preview sandbox.
    /// Runs its own separate LaneMatch + LaneWorld (offset at y = -260) and disabled Camera + RenderTexture
    /// so it never touches active match state, multiplayer commands, or main camera rendering.
    /// </summary>
    public sealed partial class LaneAbilityPreview : IDisposable
    {
        private readonly LaneTuning baseTuning;
        private readonly LaneTuning previewTuning;
        private readonly bool enableRenderVisuals;
        private readonly Vector3 previewWorldOffset = new Vector3(0f, -260f, 0f);
        private readonly List<(float atSec, Action act)> timeline = new List<(float, Action)>();
        private int timelineCursor;

        private static readonly Dictionary<(LaneHeroId, LaneAbilitySlot), List<PreviewSliderSpec>> RelevantSliderCache =
            new Dictionary<(LaneHeroId, LaneAbilitySlot), List<PreviewSliderSpec>>();
        private static readonly string[] OgreQExamples = { "Ex 1: Central Stun", "Ex 2: Outer Shockwave" };
        private static readonly string[] MiravelQExamples = { "Ex 1: Ally Orb Pulse", "Ex 2: Enemy Orb Deny" };
        private static readonly string[] DefaultExampleNames = { "Ability Demo" };

        private LaneMap sharedPreviewMap;
        private LaneMap sharedBombWallPreviewMap;
        private LaneMatch sim;
        private LaneWorld world;
        private Camera previewCam;
        private RenderTexture renderTexture;
        private LaneSnapshot latestSnap;

        private float simAccum;
        private float renderAccum;
        private bool renderDirty = true;
        private float elapsedInLoop;
        private float loopDuration = 4.2f;
        private int redHeroId;

        public bool IsActive { get; private set; }
        public bool IsPaused { get; set; }
        public PreviewMode Mode { get; private set; } = PreviewMode.HeroAbility;
        public LaneHeroId SelectedHero { get; private set; } = LaneHeroId.Ogre;
        public LaneAbilitySlot SelectedSlot { get; private set; } = LaneAbilitySlot.Q;
        public int SelectedItemId { get; private set; }
        public int SelectedPassiveIndex { get; private set; }
        public string SelectedPassiveName { get; private set; } = string.Empty;
        public int ExampleIndex { get; private set; }
        public PreviewStatOverrides Overrides = DefaultOverrides(LaneAbilitySlot.Q);
        public float ElapsedInLoop => elapsedInLoop;
        public float LoopDuration => loopDuration;
        public int SimulationTickCount { get; private set; }
        public Texture PreviewTexture => renderTexture;
        public LaneSnapshot LatestPreviewSnapshot => latestSnap;
        public string ScenarioCaption { get; private set; } = string.Empty;
        public string LiveTelemetryLine { get; private set; } = string.Empty;

        public LaneAbilityPreview(LaneTuning sourceTuning, bool enableRenderVisuals = true)
        {
            baseTuning = sourceTuning ?? new LaneTuning();
            previewTuning = new LaneTuning
            {
                waveFirstSpawnDelay = 99999f,
                passiveGoldPerSecond = 0f,
                startingGold = 0,
                attackSpeedCurveK = baseTuning.attackSpeedCurveK,
                ogreImmuneDuringRecovery = baseTuning.ogreImmuneDuringRecovery,
            };
            this.enableRenderVisuals = enableRenderVisuals && !Application.isBatchMode;
        }

        public static PreviewStatOverrides DefaultOverrides(LaneAbilitySlot slot)
        {
            return new PreviewStatOverrides
            {
                enabled = true,
                level = slot == LaneAbilitySlot.R ? 4 : 1,
                abilityRank = 1,
            };
        }

        public static string[] GetExampleNames(LaneHeroId hero, LaneAbilitySlot slot)
        {
            if (hero == LaneHeroId.Ogre && slot == LaneAbilitySlot.Q)
            {
                return OgreQExamples;
            }
            if (hero == LaneHeroId.Miravel && slot == LaneAbilitySlot.Q)
            {
                return MiravelQExamples;
            }
            return DefaultExampleNames;
        }

        private static PreviewSliderSpec CreateSliderSpec(PreviewStatField f)
        {
            switch (f)
            {
                case PreviewStatField.AttackDamage:
                    return new PreviewSliderSpec(f, "+Attack Damage", LaneHeroSheet.ColAd, 0f, 160f, 5f);
                case PreviewStatField.Strength:
                    return new PreviewSliderSpec(f, "+Strength", LaneHeroSheet.ColStr, 0f, 180f, 5f);
                case PreviewStatField.Agility:
                    return new PreviewSliderSpec(f, "+Agility", LaneHeroSheet.ColAgi, 0f, 180f, 5f);
                case PreviewStatField.Intelligence:
                    return new PreviewSliderSpec(f, "+Intelligence", LaneHeroSheet.ColInt, 0f, 180f, 5f);
                case PreviewStatField.AttackSpeed:
                    return new PreviewSliderSpec(f, "+Attack Speed", LaneHeroSheet.ColAgi, 0f, 3.0f, 0.15f, asPercent: true);
                case PreviewStatField.AbilityHaste:
                    return new PreviewSliderSpec(f, "+Ability Haste", LaneHeroSheet.ColInt, 0f, 100f, 5f);
                case PreviewStatField.HealPower:
                    return new PreviewSliderSpec(f, "+Heal Power", LaneHeroSheet.ColHeal, 0f, 1.5f, 0.10f, asPercent: true);
                case PreviewStatField.MaxHp:
                    return new PreviewSliderSpec(f, "+Max HP", LaneHeroSheet.ColHp, 0f, 1500f, 50f);
                case PreviewStatField.MaxMana:
                    return new PreviewSliderSpec(f, "+Max Mana", LaneHeroSheet.ColMana, 0f, 800f, 25f);
                case PreviewStatField.ManaRegen:
                    return new PreviewSliderSpec(f, "+Mana Regen", LaneHeroSheet.ColMana, 0f, 20f, 0.5f);
                case PreviewStatField.ResourceCostReduction:
                default:
                    return new PreviewSliderSpec(f, "+Cost Reduc.", LaneHeroSheet.ColMana, 0f, 120f, 5f);
            }
        }

        public static List<PreviewSliderSpec> GetRelevantSliders(LaneHeroId hero, LaneAbilitySlot slot)
        {
            if (RelevantSliderCache.TryGetValue((hero, slot), out List<PreviewSliderSpec> cached))
            {
                return cached;
            }
            var list = new List<PreviewSliderSpec>();
            void Add(PreviewStatField f) => list.Add(CreateSliderSpec(f));

            switch (hero)
            {
                case LaneHeroId.Ogre:
                    if (slot == LaneAbilitySlot.None)
                    {
                        Add(PreviewStatField.Agility);
                        Add(PreviewStatField.AttackSpeed);
                    }
                    else
                    {
                        Add(PreviewStatField.AttackDamage);
                        Add(PreviewStatField.Strength);
                        Add(PreviewStatField.Agility);
                        Add(PreviewStatField.AttackSpeed);
                        Add(PreviewStatField.AbilityHaste);
                    }
                    break;
                case LaneHeroId.Miravel:
                    if (slot == LaneAbilitySlot.None)
                    {
                        Add(PreviewStatField.HealPower);
                        Add(PreviewStatField.Intelligence);
                        Add(PreviewStatField.AttackDamage);
                        Add(PreviewStatField.AttackSpeed);
                    }
                    else if (slot == LaneAbilitySlot.Q)
                    {
                        Add(PreviewStatField.HealPower);
                        Add(PreviewStatField.Intelligence);
                        Add(PreviewStatField.AbilityHaste);
                    }
                    else if (slot == LaneAbilitySlot.W)
                    {
                        Add(PreviewStatField.AbilityHaste);
                        Add(PreviewStatField.MaxMana);
                        Add(PreviewStatField.ManaRegen);
                        Add(PreviewStatField.ResourceCostReduction);
                    }
                    else if (slot == LaneAbilitySlot.E)
                    {
                        Add(PreviewStatField.Intelligence);
                        Add(PreviewStatField.AbilityHaste);
                        Add(PreviewStatField.MaxMana);
                        Add(PreviewStatField.ManaRegen);
                        Add(PreviewStatField.ResourceCostReduction);
                    }
                    else if (slot == LaneAbilitySlot.R)
                    {
                        Add(PreviewStatField.HealPower);
                        Add(PreviewStatField.Intelligence);
                        Add(PreviewStatField.AbilityHaste);
                        Add(PreviewStatField.MaxMana);
                        Add(PreviewStatField.ManaRegen);
                        Add(PreviewStatField.ResourceCostReduction);
                    }
                    break;
                case LaneHeroId.Swordsman:
                    if (slot == LaneAbilitySlot.None)
                    {
                        Add(PreviewStatField.AttackDamage);
                        Add(PreviewStatField.Agility);
                        Add(PreviewStatField.AttackSpeed);
                    }
                    else if (slot == LaneAbilitySlot.Q)
                    {
                        Add(PreviewStatField.AttackDamage);
                        Add(PreviewStatField.Agility);
                        Add(PreviewStatField.AbilityHaste);
                    }
                    else if (slot == LaneAbilitySlot.W)
                    {
                        Add(PreviewStatField.Intelligence);
                    }
                    else if (slot == LaneAbilitySlot.E)
                    {
                        Add(PreviewStatField.Strength);
                        Add(PreviewStatField.HealPower);
                    }
                    else if (slot == LaneAbilitySlot.R)
                    {
                        Add(PreviewStatField.AttackDamage);
                        Add(PreviewStatField.Strength);
                        Add(PreviewStatField.Agility);
                        Add(PreviewStatField.Intelligence);
                        Add(PreviewStatField.AbilityHaste);
                    }
                    break;
                case LaneHeroId.LaserShooter:
                    if (slot == LaneAbilitySlot.None)
                    {
                        Add(PreviewStatField.AttackDamage);
                        Add(PreviewStatField.AttackSpeed);
                        Add(PreviewStatField.Intelligence);
                    }
                    else if (slot == LaneAbilitySlot.Q)
                    {
                        Add(PreviewStatField.AttackDamage);
                        Add(PreviewStatField.Intelligence);
                        Add(PreviewStatField.AbilityHaste);
                        Add(PreviewStatField.MaxMana);
                        Add(PreviewStatField.ManaRegen);
                        Add(PreviewStatField.ResourceCostReduction);
                    }
                    else if (slot == LaneAbilitySlot.W)
                    {
                        Add(PreviewStatField.Intelligence);
                        Add(PreviewStatField.AbilityHaste);
                        Add(PreviewStatField.MaxMana);
                        Add(PreviewStatField.ManaRegen);
                        Add(PreviewStatField.ResourceCostReduction);
                    }
                    else if (slot == LaneAbilitySlot.E)
                    {
                        Add(PreviewStatField.Agility);
                        Add(PreviewStatField.Intelligence);
                        Add(PreviewStatField.AbilityHaste);
                        Add(PreviewStatField.MaxMana);
                        Add(PreviewStatField.ManaRegen);
                        Add(PreviewStatField.ResourceCostReduction);
                    }
                    else if (slot == LaneAbilitySlot.R)
                    {
                        Add(PreviewStatField.AttackDamage);
                        Add(PreviewStatField.AttackSpeed);
                        Add(PreviewStatField.Intelligence);
                        Add(PreviewStatField.Agility);
                        Add(PreviewStatField.AbilityHaste);
                        Add(PreviewStatField.MaxMana);
                        Add(PreviewStatField.ManaRegen);
                        Add(PreviewStatField.ResourceCostReduction);
                    }
                    break;
                case LaneHeroId.AllPassive:
                    if (slot == LaneAbilitySlot.None)
                    {
                        Add(PreviewStatField.Strength);
                        Add(PreviewStatField.Intelligence);
                        Add(PreviewStatField.HealPower);
                        Add(PreviewStatField.AttackDamage);
                        Add(PreviewStatField.AttackSpeed);
                    }
                    else if (slot == LaneAbilitySlot.Q)
                    {
                        Add(PreviewStatField.Intelligence);
                        Add(PreviewStatField.AttackSpeed);
                        Add(PreviewStatField.AttackDamage);
                    }
                    else if (slot == LaneAbilitySlot.W)
                    {
                        Add(PreviewStatField.Intelligence);
                        Add(PreviewStatField.Strength);
                    }
                    else if (slot == LaneAbilitySlot.E)
                    {
                        Add(PreviewStatField.Agility);
                        Add(PreviewStatField.Intelligence);
                    }
                    else if (slot == LaneAbilitySlot.R)
                    {
                        Add(PreviewStatField.Strength);
                        Add(PreviewStatField.Intelligence);
                        Add(PreviewStatField.AttackDamage);
                    }
                    break;
                case LaneHeroId.BombPlanter:
                    if (slot == LaneAbilitySlot.None)
                    {
                        Add(PreviewStatField.AttackDamage);
                        Add(PreviewStatField.Intelligence);
                        Add(PreviewStatField.AttackSpeed);
                    }
                    else if (slot == LaneAbilitySlot.Q)
                    {
                        Add(PreviewStatField.Strength);
                        Add(PreviewStatField.Agility);
                        Add(PreviewStatField.AbilityHaste);
                    }
                    else if (slot == LaneAbilitySlot.W)
                    {
                        Add(PreviewStatField.Agility);
                        Add(PreviewStatField.Intelligence);
                        Add(PreviewStatField.AbilityHaste);
                    }
                    else if (slot == LaneAbilitySlot.E)
                    {
                        Add(PreviewStatField.Intelligence);
                        Add(PreviewStatField.MaxHp);
                        Add(PreviewStatField.AbilityHaste);
                        Add(PreviewStatField.MaxMana);
                    }
                    else if (slot == LaneAbilitySlot.R)
                    {
                        Add(PreviewStatField.Strength);
                        Add(PreviewStatField.AbilityHaste);
                        Add(PreviewStatField.MaxMana);
                    }
                    break;
            }
            RelevantSliderCache[(hero, slot)] = list;
            return list;
        }

        public static float GetOverrideValue(in PreviewStatOverrides ov, PreviewStatField field)
        {
            switch (field)
            {
                case PreviewStatField.AttackDamage: return ov.bonusAttackDamage;
                case PreviewStatField.Strength: return ov.bonusStrength;
                case PreviewStatField.Agility: return ov.bonusAgility;
                case PreviewStatField.Intelligence: return ov.bonusIntelligence;
                case PreviewStatField.AttackSpeed: return ov.bonusAttackSpeed;
                case PreviewStatField.AbilityHaste: return ov.bonusAbilityHaste;
                case PreviewStatField.HealPower: return ov.bonusHealPower;
                case PreviewStatField.MaxHp: return ov.bonusMaxHp;
                case PreviewStatField.MaxMana: return ov.bonusMaxMana;
                case PreviewStatField.ManaRegen: return ov.bonusManaRegen;
                case PreviewStatField.ResourceCostReduction: return ov.bonusResourceCostReduction;
                default: return 0f;
            }
        }

        public static void SetOverrideValue(ref PreviewStatOverrides ov, PreviewStatField field, float value)
        {
            ov.enabled = true;
            switch (field)
            {
                case PreviewStatField.AttackDamage: ov.bonusAttackDamage = value; break;
                case PreviewStatField.Strength: ov.bonusStrength = value; break;
                case PreviewStatField.Agility: ov.bonusAgility = value; break;
                case PreviewStatField.Intelligence: ov.bonusIntelligence = value; break;
                case PreviewStatField.AttackSpeed: ov.bonusAttackSpeed = value; break;
                case PreviewStatField.AbilityHaste: ov.bonusAbilityHaste = value; break;
                case PreviewStatField.HealPower: ov.bonusHealPower = value; break;
                case PreviewStatField.MaxHp: ov.bonusMaxHp = value; break;
                case PreviewStatField.MaxMana: ov.bonusMaxMana = value; break;
                case PreviewStatField.ManaRegen: ov.bonusManaRegen = value; break;
                case PreviewStatField.ResourceCostReduction: ov.bonusResourceCostReduction = value; break;
            }
        }

        public void Select(LaneHeroId hero, LaneAbilitySlot slot, int exampleIndex = 0)
        {
            bool changedSelection = Mode != PreviewMode.HeroAbility || SelectedHero != hero || SelectedSlot != slot;
            Mode = PreviewMode.HeroAbility;
            SelectedItemId = 0;
            SelectedPassiveIndex = 0;
            SelectedPassiveName = string.Empty;
            LiveTelemetryLine = string.Empty;
            SelectedHero = hero;
            SelectedSlot = slot;
            string[] exNames = GetExampleNames(hero, slot);
            ExampleIndex = Mathf.Clamp(exampleIndex, 0, exNames.Length - 1);
            if (changedSelection)
            {
                Overrides.enabled = true;
                int maxRank = slot == LaneAbilitySlot.R ? 2 : 3;
                Overrides.abilityRank = Mathf.Clamp(Overrides.abilityRank <= 0 ? 1 : Overrides.abilityRank, 1, maxRank);
                Overrides.level = slot == LaneAbilitySlot.R ? Mathf.Max(4, Overrides.level) : Mathf.Clamp(Overrides.level <= 0 ? 1 : Overrides.level, 1, baseTuning.maxLevel);
            }
            RestartScenario();
        }

        public void ResetOverrides()
        {
            Overrides = DefaultOverrides(SelectedSlot);
            RestartScenario();
        }

        public void ApplyLiveOverrides(PreviewStatOverrides next)
        {
            bool structuralChange = Mode == PreviewMode.HeroAbility &&
                                    (next.level != Overrides.level || next.abilityRank != Overrides.abilityRank);
            Overrides = next;
            Overrides.enabled = true;
            if (sim != null)
            {
                sim.SetPreviewStatOverrides(LaneTeam.Blue, Overrides);
                latestSnap = sim.Snapshot();
                if (Mode == PreviewMode.ItemPassive) UpdateItemLiveTelemetry();
                if (enableRenderVisuals && world != null)
                {
                    world.ApplySnapshot(latestSnap, LaneTeam.Blue, baseTuning, hoveredEntityId: 0);
                }
                renderDirty = true;
            }
            if (structuralChange && IsActive)
            {
                RestartScenario();
            }
        }

        public void RestartScenario()
        {
            EnsureRenderInfrastructure();
            if (sharedPreviewMap == null)
            {
                sharedPreviewMap = new LaneMap(previewTuning);
            }

            previewTuning.attackSpeedCurveK = baseTuning.attackSpeedCurveK;
            previewTuning.ogreImmuneDuringRecovery = baseTuning.ogreImmuneDuringRecovery;
            previewTuning.bombDelaySeconds = baseTuning.bombDelaySeconds;

            elapsedInLoop = 0f;
            simAccum = 0f;
            renderDirty = true;
            timelineCursor = 0;
            timeline.Clear();

            bool useBombWallMap = Mode == PreviewMode.HeroAbility &&
                                  SelectedHero == LaneHeroId.BombPlanter &&
                                  SelectedSlot == LaneAbilitySlot.W;
            if (useBombWallMap && sharedBombWallPreviewMap == null)
            {
                sharedBombWallPreviewMap = BuildBombWallPreviewMap(previewTuning);
            }
            if (enableRenderVisuals && world != null)
            {
                world.SetPreviewWallVisual(useBombWallMap, new Vector2(1.4f, 0f), new Vector2(2.6f, 8.0f));
            }

            if (Mode == PreviewMode.ItemPassive)
            {
                RestartItemPassiveScenario();
                latestSnap = sim.Snapshot();
                UpdateItemLiveTelemetry();
            }
            else
            {
                LiveTelemetryLine = string.Empty;
                LaneHeroId redHero = SelectedHero == LaneHeroId.Miravel ? LaneHeroId.Swordsman : LaneHeroId.Miravel;
                if (SelectedHero == LaneHeroId.LaserShooter && SelectedSlot == LaneAbilitySlot.E)
                {
                    redHero = LaneHeroId.Miravel;
                }
                LaneMap activeMap = useBombWallMap ? sharedBombWallPreviewMap : sharedPreviewMap;
                sim = new LaneMatch(SelectedHero, redHero, previewTuning, activeMap);
                sim.DisableTowersForPreview();
                sim.SetPreviewStatOverrides(LaneTeam.Blue, Overrides);
                BuildScenarioScript();
                latestSnap = sim.Snapshot();
            }

            if (enableRenderVisuals && world != null)
            {
                world.SoftResetForPreviewLoop();
                world.ApplySnapshot(latestSnap, LaneTeam.Blue, previewTuning, hoveredEntityId: 0);
            }
        }

        public void Tick(float dt, bool shouldRun)
        {
            if (!shouldRun)
            {
                Deactivate();
                return;
            }

            IsActive = true;
            if (sim == null)
            {
                RestartScenario();
            }

            float clampedDt = Mathf.Min(0.05f, Mathf.Max(0f, dt));
            if (!IsPaused)
            {
                simAccum += clampedDt;
                const float fixedStep = 1f / 30f;
                int guard = 0;
                while (simAccum >= fixedStep && guard < 4)
                {
                    simAccum -= fixedStep;
                    guard++;
                    elapsedInLoop += fixedStep;
                    while (timelineCursor < timeline.Count && elapsedInLoop >= timeline[timelineCursor].atSec)
                    {
                        timeline[timelineCursor].act?.Invoke();
                        timelineCursor++;
                    }
                    sim.Tick(fixedStep);
                    SimulationTickCount++;
                    latestSnap = sim.Snapshot();
                    if (Mode == PreviewMode.ItemPassive)
                    {
                        UpdateItemLiveTelemetry();
                    }
                    if (enableRenderVisuals && world != null)
                    {
                        world.ApplySnapshot(latestSnap, LaneTeam.Blue, baseTuning, hoveredEntityId: 0);
                    }
                    renderDirty = true;
                    if (elapsedInLoop >= loopDuration)
                    {
                        RestartScenario();
                        break;
                    }
                }

                if (enableRenderVisuals && world != null)
                {
                    world.TickFrame(null, clampedDt);
                    renderDirty = true;
                }
                renderAccum += clampedDt;
            }

            if (enableRenderVisuals && previewCam != null && renderTexture != null && renderDirty &&
                (IsPaused || renderAccum >= (1f / 30f)))
            {
                renderAccum = 0f;
                renderDirty = false;
                RenderPreviewFrame();
            }
        }

        private void RenderPreviewFrame()
        {
            if (previewCam == null || renderTexture == null) return;
            PositionCameraForSelection();
            if (world != null) world.SetRootActive(true);
            try
            {
                previewCam.Render();
            }
            finally
            {
                if (world != null) world.SetRootActive(false);
            }
        }

        public void Deactivate()
        {
            if (!IsActive) return;
            IsActive = false;
            simAccum = 0f;
            renderAccum = 0f;
            world?.SetRootActive(false);
        }

        public void Dispose()
        {
            Deactivate();
            if (world != null)
            {
                world.Dispose();
                world = null;
            }
            if (previewCam != null)
            {
                UnityEngine.Object.Destroy(previewCam.gameObject);
                previewCam = null;
            }
            if (renderTexture != null)
            {
                renderTexture.Release();
                UnityEngine.Object.Destroy(renderTexture);
                renderTexture = null;
            }
        }

        public void DrawOverlayBars(Rect texRect, GUIStyle barTextStyle)
        {
            if (!enableRenderVisuals || previewCam == null || latestSnap == null) return;
            float firstHeroScreenX = -9999f;
            float firstHeroScreenY = -9999f;
            for (int i = 0; i < latestSnap.heroes.Count; i++)
            {
                HeroSnap h = latestSnap.heroes[i];
                if (h.phase == LanePhase.Dead) continue;
                Vector3 wp = previewWorldOffset + new Vector3(h.x, 2.25f, h.y);
                Vector3 vp = previewCam.WorldToViewportPoint(wp);
                if (vp.z <= 0f || vp.x < 0f || vp.x > 1f || vp.y < 0f || vp.y > 1f) continue;

                float sx = texRect.x + vp.x * texRect.width;
                float sy = texRect.y + (1f - vp.y) * texRect.height;
                float bw = 58f;
                var bg = new Rect(sx - bw * 0.5f, sy, bw, 6f);
                Color prev = GUI.color;
                GUI.color = new Color(0.08f, 0.10f, 0.12f, 0.92f);
                GUI.DrawTexture(bg, Texture2D.whiteTexture);
                float fill = h.maxHp > 0f ? Mathf.Clamp01(h.hp / h.maxHp) : 0f;
                float innerW = bw - 2f;
                GUI.color = h.team == LaneTeam.Blue ? new Color(0.28f, 0.88f, 0.42f) : new Color(0.92f, 0.30f, 0.28f);
                GUI.DrawTexture(new Rect(bg.x + 1f, bg.y + 1f, innerW * fill, 4f), Texture2D.whiteTexture);
                if (h.deferredDamageTotal >= 1f && h.maxHp > 0f)
                {
                    float deferFrac = Mathf.Clamp(h.deferredDamageTotal / h.maxHp, 0f, fill);
                    float deferPx = innerW * deferFrac;
                    GUI.color = new Color(1.0f, 0.68f, 0.16f, 0.96f);
                    GUI.DrawTexture(new Rect(bg.x + 1f + innerW * (fill - deferFrac), bg.y + 1f, deferPx, 4f), Texture2D.whiteTexture);
                }
                if (h.shieldHp >= 1f && h.maxHp > 0f)
                {
                    float shFrac = Mathf.Clamp01(h.shieldHp / h.maxHp);
                    GUI.color = new Color(0.75f, 0.94f, 1.0f, 0.92f);
                    GUI.DrawTexture(new Rect(bg.x + 1f, bg.y + 1f, innerW * shFrac, 2f), Texture2D.whiteTexture);
                }
                if (h.resourceKind == HeroResourceKind.Mana && h.maxMana > 0f)
                {
                    var mbg = new Rect(sx - bw * 0.5f, sy + 7f, bw, 4f);
                    GUI.color = new Color(0.08f, 0.10f, 0.14f, 0.9f);
                    GUI.DrawTexture(mbg, Texture2D.whiteTexture);
                    float mfill = Mathf.Clamp01(h.mana / h.maxMana);
                    GUI.color = new Color(0.26f, 0.64f, 0.98f);
                    GUI.DrawTexture(new Rect(mbg.x + 1f, mbg.y + 1f, (bw - 2f) * mfill, 2f), Texture2D.whiteTexture);
                }
                GUI.color = prev;

                string tag = h.team == LaneTeam.Blue ? "You" : "Target";
                if (h.stunTimer > 0f) tag += " [STUN]";
                else if (h.heatStacks > 0) tag += $" [HEAT x{h.heatStacks}]";
                else if (h.adaptiveScalesStacks > 0) tag += $" [SCALES x{h.adaptiveScalesStacks}]";
                else if (h.deferredDamageTotal >= 1f) tag += $" [DEFER {Mathf.RoundToInt(h.deferredDamageTotal)}]";
                else if (h.shieldHp >= 1f) tag += $" [SHIELD {Mathf.RoundToInt(h.shieldHp)}]";
                else if (h.curseTimer > 0f) tag += $" [CURSE x{h.curseStacks}]";
                else if (h.laserStacks > 0) tag += $" [x{h.laserStacks}]";
                else if (h.wardTimer > 0f) tag += " [WARD]";
                if (h.slowTimer > 0f) tag += $" [-{Mathf.RoundToInt(h.slowAmount * 100f)}%]";
                else if (h.cowardShieldBonus >= 1f) tag += $" [FLIGHT +{Mathf.RoundToInt(h.cowardShieldBonus)}]";
                else if (h.slipperyBonus >= 0.05f) tag += $" [+{h.slipperyBonus:0.0} MS]";

                float tagY = sy - 15f;
                if (i == 0)
                {
                    firstHeroScreenX = sx;
                    firstHeroScreenY = tagY;
                }
                else if (Mathf.Abs(sx - firstHeroScreenX) < 88f && Mathf.Abs(tagY - firstHeroScreenY) < 16f)
                {
                    tagY -= 14f;
                }
                float tagX = Mathf.Clamp(sx - 66f, texRect.x + 2f, texRect.xMax - 134f);
                GUI.Label(new Rect(tagX, tagY, 132f, 14f), $"<color=#e8eff7>{tag}</color>", barTextStyle);
            }

            for (int i = 0; i < latestSnap.minions.Count; i++)
            {
                MinionSnap m = latestSnap.minions[i];
                Vector3 wp = previewWorldOffset + new Vector3(m.x, 1.35f, m.y);
                Vector3 vp = previewCam.WorldToViewportPoint(wp);
                if (vp.z <= 0f || vp.x < 0f || vp.x > 1f || vp.y < 0f || vp.y > 1f) continue;

                float sx = texRect.x + vp.x * texRect.width;
                float sy = texRect.y + (1f - vp.y) * texRect.height;
                float bw = 28f;
                Color prev = GUI.color;
                GUI.color = new Color(0.08f, 0.10f, 0.12f, 0.85f);
                GUI.DrawTexture(new Rect(sx - bw * 0.5f, sy, bw, 4f), Texture2D.whiteTexture);
                float fill = m.maxHp > 0f ? Mathf.Clamp01(m.hp / m.maxHp) : 0f;
                GUI.color = m.team == LaneTeam.Blue ? new Color(0.45f, 0.82f, 1f) : new Color(0.95f, 0.42f, 0.35f);
                GUI.DrawTexture(new Rect(bgX(sx, bw) + 1f, sy + 1f, (bw - 2f) * fill, 2f), Texture2D.whiteTexture);
                GUI.color = prev;
            }

            if (!string.IsNullOrEmpty(LiveTelemetryLine))
            {
                var barR = new Rect(texRect.x + 4f, texRect.yMax - 20f, texRect.width - 8f, 17f);
                Color prev = GUI.color;
                GUI.color = new Color(0.05f, 0.07f, 0.10f, 0.84f);
                GUI.DrawTexture(barR, Texture2D.whiteTexture);
                GUI.color = prev;
                GUI.Label(barR, LiveTelemetryLine, barTextStyle);
            }
        }

        private static float bgX(float sx, float bw) => sx - bw * 0.5f;

        private void EnsureRenderInfrastructure()
        {
            if (!enableRenderVisuals) return;

            if (sharedPreviewMap == null)
            {
                sharedPreviewMap = new LaneMap(previewTuning);
            }
            if (world == null)
            {
                world = new LaneWorld(sharedPreviewMap, previewWorldOffset, buildEnvironment: false, enableAudio: false);
                world.SetRootActive(false);
            }
            if (renderTexture == null)
            {
                renderTexture = new RenderTexture(384, 224, 16, RenderTextureFormat.ARGB32)
                {
                    name = "HeroGuidePreviewRT",
                    filterMode = FilterMode.Bilinear,
                    antiAliasing = 1,
                    useMipMap = false,
                };
                renderTexture.Create();
            }
            if (previewCam == null)
            {
                var camGo = new GameObject("HeroGuidePreviewCamera");
                previewCam = camGo.AddComponent<Camera>();
                previewCam.enabled = false;
                previewCam.targetTexture = renderTexture;
                previewCam.clearFlags = CameraClearFlags.SolidColor;
                previewCam.backgroundColor = new Color(0.06f, 0.08f, 0.11f, 1f);
                previewCam.fieldOfView = 42f;
                previewCam.nearClipPlane = 0.2f;
                previewCam.farClipPlane = 60f;
                previewCam.allowHDR = false;
                previewCam.allowMSAA = false;
                previewCam.useOcclusionCulling = false;
                previewCam.depthTextureMode = DepthTextureMode.None;
                previewCam.renderingPath = RenderingPath.Forward;
            }
        }

        private void PositionCameraForSelection()
        {
            Vector3 focus = previewWorldOffset;
            if (Mode == PreviewMode.ItemPassive)
            {
                focus += PositionItemCameraOffset();
            }
            else
            {
                if (SelectedHero == LaneHeroId.Ogre && SelectedSlot == LaneAbilitySlot.W)
                    focus += new Vector3(1.8f, 0f, 0f);
                else if (SelectedHero == LaneHeroId.LaserShooter && SelectedSlot == LaneAbilitySlot.R)
                    focus += new Vector3(1.4f, 0f, 0f);
            }
            previewCam.transform.position = focus + new Vector3(0f, 10.6f, -9.0f);
            previewCam.transform.LookAt(focus + new Vector3(0f, 0.4f, 0f));
        }

        private void At(float sec, Action act) => timeline.Add((sec, act));

        private void BuildScenarioScript()
        {
            switch (SelectedHero)
            {
                case LaneHeroId.Ogre: BuildOgreScript(); break;
                case LaneHeroId.Miravel: BuildMiravelScript(); break;
                case LaneHeroId.Swordsman: BuildSwordsmanScript(); break;
                case LaneHeroId.LaserShooter: BuildLaserScript(); break;
                case LaneHeroId.AllPassive: BuildAllPassiveScript(); break;
                case LaneHeroId.BombPlanter: BuildBombPlanterScript(); break;
            }
        }

        private void BuildOgreScript()
        {
            sim.ConfigurePreviewHero(LaneTeam.Blue, new Vector2(-2.2f, 0f), 90f);
            redHeroId = sim.ConfigurePreviewHero(LaneTeam.Red, new Vector2(1.4f, 0f), 270f);

            switch (SelectedSlot)
            {
                case LaneAbilitySlot.None:
                    loopDuration = 3.8f;
                    ScenarioCaption = "Ogre winds up E while Miravel fires Q/W: CC-Immune animation absorbs stun; AGI speeds wind-up, AS speeds recovery.";
                    At(0.25f, () => sim.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.CastE, point = new Vector2(1.4f, 0f) }));
                    At(0.45f, () => sim.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Red, kind = LaneOrderKind.AttackHero, targetId = 1 }));
                    break;

                case LaneAbilitySlot.Q:
                    loopDuration = 3.6f;
                    if (ExampleIndex == 1)
                    {
                        redHeroId = sim.ConfigurePreviewHero(LaneTeam.Red, new Vector2(0.8f, 1.35f), 270f);
                        sim.SpawnPreviewDummyMinion(LaneTeam.Red, new Vector2(0.8f, -1.40f), maxHp: 600f);
                        ScenarioCaption = "Outer Shockwave zone (STR widens): deals reduced damage with zero stun.";
                    }
                    else
                    {
                        redHeroId = sim.ConfigurePreviewHero(LaneTeam.Red, new Vector2(1.0f, 0f), 270f);
                        ScenarioCaption = "Central Club Slam (AD dmg, STR stun): full physical damage + central stun.";
                    }
                    At(0.30f, () => sim.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.CastQ, point = new Vector2(2.4f, 0f) }));
                    break;

                case LaneAbilitySlot.W:
                    loopDuration = 3.5f;
                    sim.ConfigurePreviewHero(LaneTeam.Blue, new Vector2(-4.2f, 0f), 90f);
                    redHeroId = sim.ConfigurePreviewHero(LaneTeam.Red, new Vector2(-1.7f, 0f), 270f);
                    ScenarioCaption = "Club Sweep (AD dmg, STR sqrt knockback): hurls enemy backward with no artificial push cap.";
                    At(0.30f, () => sim.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.CastW, point = new Vector2(1.0f, 0f) }));
                    break;

                case LaneAbilitySlot.E:
                    loopDuration = 3.5f;
                    sim.ConfigurePreviewHero(LaneTeam.Blue, new Vector2(0f, 0f), 90f);
                    redHeroId = sim.ConfigurePreviewHero(LaneTeam.Red, new Vector2(2.15f, 0f), 270f);
                    sim.SpawnPreviewDummyMinion(LaneTeam.Red, new Vector2(-1.8f, 1.1f), maxHp: 500f);
                    sim.SpawnPreviewDummyMinion(LaneTeam.Red, new Vector2(-1.4f, -1.4f), maxHp: 500f);
                    ScenarioCaption = "Quake Stomp (STR radius + stun): stuns uniformly across the entire scaled circle.";
                    At(0.25f, () => sim.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.CastE, point = Vector2.right }));
                    break;

                case LaneAbilitySlot.R:
                    loopDuration = 5.4f;
                    sim.ConfigurePreviewHero(LaneTeam.Blue, new Vector2(-2.2f, 0f), 90f);
                    redHeroId = sim.ConfigurePreviewHero(LaneTeam.Red, new Vector2(0.4f, 0f), 270f);
                    ScenarioCaption = "Rampage Combo (STR size): grows Ogre & enlarges Q/W/E, executing queued Q→W→Q→W ending in 1.85x CRIT.";
                    At(0.20f, () => sim.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.CastR, point = Vector2.right }));
                    At(0.55f, () => sim.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.CastQ, point = new Vector2(1.0f, 0f) }));
                    At(0.95f, () => sim.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.CastW, point = new Vector2(2.0f, 0f) }));
                    At(1.35f, () => sim.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.CastQ, point = new Vector2(2.0f, 0f) }));
                    At(1.75f, () => sim.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.CastW, point = new Vector2(3.5f, 0f) }));
                    break;
            }
        }

        private void BuildMiravelScript()
        {
            switch (SelectedSlot)
            {
                case LaneAbilitySlot.None:
                    loopDuration = 4.4f;
                    sim.ConfigurePreviewHero(LaneTeam.Blue, new Vector2(-1.4f, 0f), 90f, hpFraction: 0.72f);
                    redHeroId = sim.ConfigurePreviewHero(LaneTeam.Red, new Vector2(2.2f, 0f), 270f, hpFraction: 0.35f);
                    sim.SpawnPreviewDummyMinion(LaneTeam.Blue, new Vector2(-3.2f, 1.4f), maxHp: 300f, hpFraction: 0.55f);
                    ScenarioCaption = "Vitality Drain Aura (INT radius, Heal Power strength): heals allies while pushing enemy regen negative.";
                    At(0.40f, () => sim.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.AttackHero, targetId = redHeroId }));
                    At(1.40f, () => sim.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.Stop }));
                    break;

                case LaneAbilitySlot.Q:
                    loopDuration = 3.8f;
                    if (ExampleIndex == 1)
                    {
                        sim.ConfigurePreviewHero(LaneTeam.Blue, new Vector2(-4.2f, 0f), 90f);
                        redHeroId = sim.ConfigurePreviewHero(LaneTeam.Red, new Vector2(2.2f, 0f), 270f, hpFraction: 0.8f);
                        sim.SpawnPreviewOrb(LaneTeam.Blue, new Vector2(-0.5f, 0f));
                        ScenarioCaption = "Enemy Orb Deny: stepping onto an uncollected orb crushes it before Miravel arrives.";
                        At(0.25f, () => sim.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Red, kind = LaneOrderKind.Move, point = new Vector2(-0.5f, 0f) }));
                    }
                    else
                    {
                        sim.ConfigurePreviewHero(LaneTeam.Blue, new Vector2(-3.0f, 0f), 90f, hpFraction: 0.60f);
                        redHeroId = sim.ConfigurePreviewHero(LaneTeam.Red, new Vector2(1.4f, 0f), 270f, hpFraction: 0.85f);
                        sim.SpawnPreviewDummyMinion(LaneTeam.Blue, new Vector2(-0.2f, 1.6f), maxHp: 300f, hpFraction: 0.50f);
                        sim.SpawnPreviewOrb(LaneTeam.Blue, new Vector2(-0.4f, 0f));
                        ScenarioCaption = "Ally Orb Pulse (Heal Power heal/dmg, INT radius): touching orb pulses healing & magic damage.";
                        At(0.25f, () => sim.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.Move, point = new Vector2(-0.2f, 0f) }));
                    }
                    break;

                case LaneAbilitySlot.W:
                    loopDuration = 4.4f;
                    sim.ConfigurePreviewHero(LaneTeam.Blue, new Vector2(-3.2f, 0f), 90f);
                    redHeroId = sim.ConfigurePreviewHero(LaneTeam.Red, new Vector2(3.6f, 0f), 270f);
                    ScenarioCaption = "Shimmer Decoy (fixed durations): turns Miravel invisible while sending decoy to cursor spot.";
                    At(0.30f, () => sim.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.CastW, point = new Vector2(2.2f, 0.2f) }));
                    At(0.75f, () => sim.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.Move, point = new Vector2(-1.6f, -2.2f) }));
                    break;

                case LaneAbilitySlot.E:
                    loopDuration = 4.6f;
                    sim.ConfigurePreviewHero(LaneTeam.Blue, new Vector2(-2.0f, 0f), 90f);
                    redHeroId = sim.ConfigurePreviewHero(LaneTeam.Red, new Vector2(0.8f, 0f), 270f);
                    ScenarioCaption = "Retribution Ward (INT Curse DPS): attacker becomes Cursed; casting enemy abilities escalates stacks & timer.";
                    At(0.25f, () => sim.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.CastE, point = Vector2.zero }));
                    At(0.65f, () => sim.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Red, kind = LaneOrderKind.AttackHero, targetId = 1 }));
                    At(1.55f, () => sim.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Red, kind = LaneOrderKind.CastQ, point = new Vector2(-2.0f, 0f) }));
                    At(2.35f, () => sim.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Red, kind = LaneOrderKind.Stop }));
                    break;

                case LaneAbilitySlot.R:
                    loopDuration = 4.8f;
                    sim.ConfigurePreviewHero(LaneTeam.Blue, new Vector2(-2.4f, 0f), 90f, hpFraction: 0.65f);
                    redHeroId = sim.ConfigurePreviewHero(LaneTeam.Red, new Vector2(1.4f, 0f), 270f, hpFraction: 0.85f);
                    sim.SpawnPreviewOrb(LaneTeam.Blue, new Vector2(-2.2f, 0f));
                    ScenarioCaption = "Ramping Sanctum (INT radius, Bonus Heal Power caps): ramps ally heal amplification & enemy vulnerability + slow.";
                    At(0.20f, () => sim.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.CastR, point = new Vector2(1.0f, 0f) }));
                    At(1.10f, () => sim.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Red, kind = LaneOrderKind.Move, point = new Vector2(-2.0f, 0f) }));
                    break;
            }
        }

        private void BuildSwordsmanScript()
        {
            sim.ConfigurePreviewHero(LaneTeam.Blue, new Vector2(-1.4f, 0f), 90f, hpFraction: 0.72f);
            redHeroId = sim.ConfigurePreviewHero(LaneTeam.Red, new Vector2(0.45f, 0f), 270f);

            switch (SelectedSlot)
            {
                case LaneAbilitySlot.None:
                    loopDuration = 3.6f;
                    ScenarioCaption = "Twin-Blade (AS + AGI): 1st light sabre slash [W] followed by heavy greatsword cleave [E].";
                    At(0.25f, () => sim.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.AttackHero, targetId = redHeroId }));
                    break;

                case LaneAbilitySlot.Q:
                    loopDuration = 3.5f;
                    sim.ConfigurePreviewHero(LaneTeam.Blue, new Vector2(-2.0f, 0f), 90f);
                    redHeroId = sim.ConfigurePreviewHero(LaneTeam.Red, new Vector2(0.4f, 0f), 270f);
                    ScenarioCaption = "Hamstring Arc (AD dmg, AGI wind-up, fixed 0.24s rec): cleaves arc, slows, and marks target for R.";
                    At(0.25f, () => sim.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.CastQ, point = new Vector2(2.0f, 0f) }));
                    At(0.90f, () => sim.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Red, kind = LaneOrderKind.Move, point = new Vector2(4.2f, 0f) }));
                    break;

                case LaneAbilitySlot.W:
                    loopDuration = 3.8f;
                    ScenarioCaption = "Stance Temper (1st Light Hit): builds self Arm/MR & shreds enemy Arm/MR (INT scales separate timers).";
                    At(0.25f, () => sim.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.AttackHero, targetId = redHeroId }));
                    break;

                case LaneAbilitySlot.E:
                    loopDuration = 3.8f;
                    sim.ConfigurePreviewHero(LaneTeam.Blue, new Vector2(-1.4f, 0f), 90f, hpFraction: 0.45f);
                    ScenarioCaption = "Vital Draw (2nd Heavy Hit): STR % Max HP magic burst + Heal Power self healing halo.";
                    At(0.25f, () => sim.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.AttackHero, targetId = redHeroId }));
                    break;

                case LaneAbilitySlot.R:
                    loopDuration = 4.2f;
                    sim.ConfigurePreviewHero(LaneTeam.Blue, new Vector2(-1.6f, 0f), 90f);
                    redHeroId = sim.ConfigurePreviewHero(LaneTeam.Red, new Vector2(0.4f, 0f), 270f, hpFraction: 0.22f);
                    ScenarioCaption = "Finishing Cross (AD dmg, STR execute, AGI dash speed, INT mark): marks with Q then dashes through for reset.";
                    At(0.25f, () => sim.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.CastQ, point = new Vector2(1.0f, 0f) }));
                    At(1.15f, () => sim.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.CastR, point = new Vector2(1.4f, 0f) }));
                    break;
            }
        }

        private void BuildLaserScript()
        {
            switch (SelectedSlot)
            {
                case LaneAbilitySlot.None:
                    loopDuration = 3.8f;
                    sim.ConfigurePreviewHero(LaneTeam.Blue, new Vector2(-4.8f, 0f), 90f);
                    sim.SpawnPreviewDummyMinion(LaneTeam.Red, new Vector2(-0.5f, 0.2f), maxHp: 700f);
                    sim.SpawnPreviewDummyMinion(LaneTeam.Red, new Vector2(1.8f, 1.5f), maxHp: 700f);
                    sim.SpawnPreviewDummyMinion(LaneTeam.Red, new Vector2(3.6f, -0.4f), maxHp: 700f);
                    redHeroId = sim.ConfigurePreviewHero(LaneTeam.Red, new Vector2(4.6f, 1.4f), 270f);
                    ScenarioCaption = "Chain Laser Passive (INT bounce distance & stack cap): endless non-repeating hops stack laser vulnerability.";
                    At(0.25f, () => sim.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.AttackHero, targetId = redHeroId }));
                    break;

                case LaneAbilitySlot.Q:
                    loopDuration = 3.6f;
                    sim.ConfigurePreviewHero(LaneTeam.Blue, new Vector2(-4.4f, 0f), 90f);
                    sim.SpawnPreviewDummyMinion(LaneTeam.Red, new Vector2(-1.2f, 0f), maxHp: 45f);
                    sim.SpawnPreviewDummyMinion(LaneTeam.Red, new Vector2(0.8f, 0f), maxHp: 45f);
                    redHeroId = sim.ConfigurePreviewHero(LaneTeam.Red, new Vector2(2.6f, 0f), 270f);
                    ScenarioCaption = "Extending Line Beam (AD dmg, INT sqrt extension speed): sweeps across line with escalating multi-kill bonus gold.";
                    At(0.25f, () => sim.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.CastQ, point = new Vector2(4.0f, 0f) }));
                    break;

                case LaneAbilitySlot.W:
                    loopDuration = 4.2f;
                    sim.ConfigurePreviewHero(LaneTeam.Blue, new Vector2(-4.0f, 0f), 90f);
                    sim.SpawnPreviewDummyMinion(LaneTeam.Red, new Vector2(0.6f, 1.1f), maxHp: 700f);
                    sim.SpawnPreviewDummyMinion(LaneTeam.Red, new Vector2(0.6f, -1.1f), maxHp: 700f);
                    redHeroId = sim.ConfigurePreviewHero(LaneTeam.Red, new Vector2(1.5f, 0f), 270f);
                    ScenarioCaption = "Resonant Stack Shock (INT dmg & radius, bounded+sqrt overlapping slows): chain basics then detonate W.";
                    At(0.20f, () => sim.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.AttackHero, targetId = redHeroId }));
                    At(1.30f, () => sim.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.CastW, point = new Vector2(1.5f, 0f) }));
                    break;

                case LaneAbilitySlot.E:
                    loopDuration = 4.4f;
                    sim.ConfigurePreviewHero(LaneTeam.Blue, new Vector2(-0.5f, 0f), 90f);
                    redHeroId = sim.ConfigurePreviewHero(LaneTeam.Red, new Vector2(2.2f, 0f), 270f);
                    ScenarioCaption = "Hologram Reposition (AGI step speed, INT zap, rank-only stun): calm step-back spawns blocking stun decoy.";
                    At(0.25f, () => sim.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.CastE, point = new Vector2(2.2f, 0f) }));
                    At(0.75f, () => sim.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Red, kind = LaneOrderKind.AttackHero, targetId = 1 }));
                    break;

                case LaneAbilitySlot.R:
                    loopDuration = 5.0f;
                    sim.ConfigurePreviewHero(LaneTeam.Blue, new Vector2(-4.0f, -1.2f), 90f);
                    sim.SpawnPreviewDummyMinion(LaneTeam.Red, new Vector2(0.5f, 0.5f), maxHp: 900f);
                    sim.SpawnPreviewDummyMinion(LaneTeam.Red, new Vector2(2.0f, -0.6f), maxHp: 900f);
                    redHeroId = sim.ConfigurePreviewHero(LaneTeam.Red, new Vector2(2.8f, 0.6f), 270f);
                    ScenarioCaption = "Overdrive Prism Beam (INT dur, AS proc cadence, AGI move %): sustained moving beam fires independent chain procs.";
                    At(0.20f, () => sim.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.CastR, point = new Vector2(4.0f, 0.2f) }));
                    At(0.90f, () => sim.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.Move, point = new Vector2(-2.2f, 1.4f) }));
                    break;
            }
        }

        private void BuildAllPassiveScript()
        {
            switch (SelectedSlot)
            {
                case LaneAbilitySlot.None:
                    loopDuration = 6.2f;
                    sim.ConfigurePreviewHero(LaneTeam.Blue, new Vector2(-1.4f, 0f), 90f);
                    redHeroId = sim.ConfigurePreviewHero(LaneTeam.Red, new Vector2(0.2f, 0f), 270f);
                    sim.SetHeroHpForTest(redHeroId, 5000f);
                    int targetId = sim.AddExtraHeroForTest(LaneTeam.Red, LaneHeroId.Miravel, new Vector2(-0.2f, 0.9f));
                    sim.SetHeroHpForTest(targetId, 10f);
                    ScenarioCaption = "Awakening (STR Arm/MR, HPwr Lifesteal, INT Countdown): overlapping Q+W+E+R pauses countdown and +50% amplifies active buffs.";
                    // Stand 3.1s for E while hitting redHeroId for Q -> take PvP hits for W -> W aura finishes targetId for R -> Awakening!
                    At(0.05f, () => sim.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.AttackHero, targetId = redHeroId }));
                    At(0.10f, () => sim.ApplyDamageFromAttackerIdForTest(LaneTeam.Blue, redHeroId, 20f, false, LaneTeam.Red));
                    At(1.15f, () => sim.ApplyDamageFromAttackerIdForTest(LaneTeam.Blue, redHeroId, 20f, false, LaneTeam.Red));
                    At(2.20f, () => sim.ApplyDamageFromAttackerIdForTest(LaneTeam.Blue, redHeroId, 20f, false, LaneTeam.Red));
                    break;

                case LaneAbilitySlot.Q:
                    loopDuration = 4.6f;
                    sim.ConfigurePreviewHero(LaneTeam.Blue, new Vector2(-1.2f, 0f), 90f);
                    redHeroId = sim.ConfigurePreviewHero(LaneTeam.Red, new Vector2(0.5f, 0f), 270f);
                    ScenarioCaption = "Combat Frenzy [Q] (Rank BonusAS -> Global EffAS, INT duration): 4 basic hits vs enemy hero activate Bonus AS.";
                    At(0.15f, () => sim.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.AttackHero, targetId = redHeroId }));
                    break;

                case LaneAbilitySlot.W:
                    loopDuration = 4.8f;
                    sim.ConfigurePreviewHero(LaneTeam.Blue, new Vector2(-1.2f, 0f), 90f);
                    redHeroId = sim.ConfigurePreviewHero(LaneTeam.Red, new Vector2(0.8f, 0f), 270f);
                    sim.SpawnPreviewDummyMinion(LaneTeam.Red, new Vector2(-1.2f, 2.0f), maxHp: 700f);
                    ScenarioCaption = "Retaliatory Ember [W] (INT DPS & Dur, STR Radius): 3 PvP damage intervals (1/s max) ignite a magic burning aura.";
                    At(0.15f, () => sim.ApplyDamageFromAttackerIdForTest(LaneTeam.Blue, redHeroId, 18f, false, LaneTeam.Red));
                    At(1.25f, () => sim.ApplyDamageFromAttackerIdForTest(LaneTeam.Blue, redHeroId, 18f, false, LaneTeam.Red));
                    At(2.35f, () => sim.ApplyDamageFromAttackerIdForTest(LaneTeam.Blue, redHeroId, 18f, false, LaneTeam.Red));
                    break;

                case LaneAbilitySlot.E:
                    loopDuration = 5.0f;
                    sim.ConfigurePreviewHero(LaneTeam.Blue, new Vector2(-3.2f, 0f), 90f);
                    redHeroId = sim.ConfigurePreviewHero(LaneTeam.Red, new Vector2(3.6f, 0f), 270f);
                    ScenarioCaption = "Grounded Coil [E] (AGI Ability MS exempt from item DR, INT duration): standing still 3s surges movement speed.";
                    At(3.15f, () => sim.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.Move, point = new Vector2(2.6f, 0f) }));
                    break;

                case LaneAbilitySlot.R:
                    loopDuration = 4.2f;
                    sim.ConfigurePreviewHero(LaneTeam.Blue, new Vector2(-1.2f, 0f), 90f);
                    redHeroId = sim.ConfigurePreviewHero(LaneTeam.Red, new Vector2(0.4f, 0f), 270f);
                    sim.SetHeroHpForTest(redHeroId, 30f);
                    ScenarioCaption = "Executioner's Surge [R] (STR Flat AD, INT duration): hero takedown (kill or assist) empowers basic attacks.";
                    At(0.20f, () => sim.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.AttackHero, targetId = redHeroId }));
                    break;
            }
        }

        private static LaneMap BuildBombWallPreviewMap(LaneTuning wallTuning)
        {
            var data = new SylvanMapData
            {
                bounds = new MapBoundsDto { xMin = -14f, xMax = 14f, yMin = -10f, yMax = 10f },
                floorBoundary = new[]
                {
                    new Vec2Dto { x = -13f, y = -9f },
                    new Vec2Dto { x = 13f, y = -9f },
                    new Vec2Dto { x = 13f, y = 9f },
                    new Vec2Dto { x = -13f, y = 9f },
                },
                walls = new[]
                {
                    new WallPolyDto
                    {
                        id = "PREVIEW_WALL",
                        pts = new[]
                        {
                            new Vec2Dto { x = 0.1f, y = -4.0f },
                            new Vec2Dto { x = 2.7f, y = -4.0f },
                            new Vec2Dto { x = 2.7f, y = 4.0f },
                            new Vec2Dto { x = 0.1f, y = 4.0f },
                        },
                    },
                },
                trees = Array.Empty<TreeSpecDto>(),
                bushes = Array.Empty<BushPolyDto>(),
                towers = Array.Empty<TowerSpecDto>(),
                lanes = Array.Empty<LanePolylineDto>(),
                camps = Array.Empty<CampSpecDto>(),
                objectives = Array.Empty<ObjectiveSpecDto>(),
                bases = new[]
                {
                    new BaseSpecDto { team = "Blue", fountain = new Vec2Dto { x = -10f, y = 0f }, core = new Vec2Dto { x = -11f, y = 0f }, barracks = Array.Empty<Vec2Dto>() },
                    new BaseSpecDto { team = "Red", fountain = new Vec2Dto { x = 10f, y = 0f }, core = new Vec2Dto { x = 11f, y = 0f }, barracks = Array.Empty<Vec2Dto>() },
                },
            };
            return new LaneMap(data, wallTuning);
        }

        private void BuildBombPlanterScript()
        {
            switch (SelectedSlot)
            {
                case LaneAbilitySlot.None:
                    loopDuration = 4.4f;
                    previewTuning.bombDelaySeconds = 1.8f;
                    sim.ConfigurePreviewHero(LaneTeam.Blue, new Vector2(-2.2f, 0f), 90f);
                    redHeroId = sim.ConfigurePreviewHero(LaneTeam.Red, new Vector2(-0.5f, 0f), 270f);
                    sim.SpawnPreviewDummyMinion(LaneTeam.Red, new Vector2(1.4f, 0.8f), maxHp: 22f);
                    sim.SpawnPreviewDummyMinion(LaneTeam.Red, new Vector2(2.6f, 0.8f), maxHp: 35f);
                    ScenarioCaption = "Delayed Bombs & Chain Farming (Linear AD, Bounded INT): hero hits plant 0-dmg bombs; creep kills chain-explode.";
                    At(0.15f, () => sim.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.AttackHero, targetId = redHeroId }));
                    At(0.95f, () =>
                    {
                        var sn = sim.Snapshot();
                        if (sn.minions.Count > 0)
                        {
                            sim.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.AttackMinion, targetId = sn.minions[0].id });
                        }
                    });
                    break;

                case LaneAbilitySlot.Q:
                    loopDuration = 3.6f;
                    sim.ConfigurePreviewHero(LaneTeam.Blue, new Vector2(-1.0f, 0f), 90f);
                    redHeroId = sim.ConfigurePreviewHero(LaneTeam.Red, new Vector2(0.8f, 0f), 270f);
                    ScenarioCaption = "Mutual Displacement [Q] (STR enemy push + dmg, AGI self push): pushes off adjacent enemy in opposite directions.";
                    At(0.30f, () => sim.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.CastQ, point = new Vector2(0.8f, 0f) }));
                    break;

                case LaneAbilitySlot.W:
                    loopDuration = 4.8f;
                    sim.ConfigurePreviewHero(LaneTeam.Blue, new Vector2(-1.4f, 0f), 90f);
                    sim.SetHeroManaForTest(LaneTeam.Blue, 0f);
                    redHeroId = sim.ConfigurePreviewHero(LaneTeam.Red, new Vector2(4.2f, 0.6f), 270f);
                    ScenarioCaption = "Wall Traversal [W] (0 Mana Free, AGI thickness/speed, INT time): hops wall into restricted corridor and returns.";
                    At(0.25f, () => sim.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.CastW, point = new Vector2(1.5f, 0f) }));
                    At(1.05f, () => sim.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.AttackHero, targetId = redHeroId }));
                    At(3.15f, () => sim.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.CastW, point = new Vector2(-1.4f, 0f) }));
                    break;

                case LaneAbilitySlot.E:
                    loopDuration = 4.6f;
                    previewTuning.bombDelaySeconds = 2.6f;
                    sim.ConfigurePreviewHero(LaneTeam.Blue, new Vector2(-2.2f, 0f), 90f);
                    redHeroId = sim.ConfigurePreviewHero(LaneTeam.Red, new Vector2(-0.4f, 0f), 270f);
                    ScenarioCaption = "Provocation [E] (Linear Item Bonus HP duration, INT amp/s & radius): channels taunt revealing FoW and amping carried bombs.";
                    At(0.15f, () => sim.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.AttackHero, targetId = redHeroId }));
                    At(0.60f, () => sim.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.CastE, point = new Vector2(-0.4f, 0f) }));
                    break;

                case LaneAbilitySlot.R:
                    loopDuration = 4.8f;
                    sim.ConfigurePreviewHero(LaneTeam.Blue, new Vector2(-5.4f, 0f), 90f);
                    redHeroId = sim.ConfigurePreviewHero(LaneTeam.Red, new Vector2(-6.6f, 0f), 270f);
                    ScenarioCaption = "Barricade Run [R] (Fixed 2.6s Unstoppable, STR width/life): sprint + [F] checks drop perpendicular barricades behind you.";
                    At(0.10f, () => sim.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.Move, point = new Vector2(6.5f, 0f) }));
                    At(0.25f, () => sim.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.CastR, point = new Vector2(6.5f, 0f) }));
                    At(0.56f, () => sim.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.TimingCheck }));
                    At(1.38f, () => sim.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.TimingCheck }));
                    At(2.20f, () => sim.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Blue, kind = LaneOrderKind.TimingCheck }));
                    At(0.55f, () => sim.EnqueueOrApplyOrder(new LaneOrder { team = LaneTeam.Red, kind = LaneOrderKind.Move, point = new Vector2(4.0f, 0f) }));
                    break;
            }
        }
    }
}
