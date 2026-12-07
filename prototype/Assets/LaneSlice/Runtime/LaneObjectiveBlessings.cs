using System;
using System.Collections.Generic;
using UnityEngine;

namespace Moba.LaneSlice
{
    public enum ObjectiveBlessingKind : byte
    {
        Prosperity = 0, // Permanent blessings (IDs 101..114)
        Siege = 1,      // Timed push blessings (IDs 201..214)
    }

    public readonly struct ObjectiveBlessingDef
    {
        public readonly int id;
        public readonly ObjectiveBlessingKind kind;
        public readonly string name;
        public readonly string shortDesc;
        public readonly float addMaxHp;
        public readonly float addRegen;
        public readonly float addManaRegen;
        public readonly float addAd;
        public readonly float addInt;
        public readonly float addStr;
        public readonly float addAgi;
        public readonly float addArmor;
        public readonly float addMr;
        public readonly float addAs;
        public readonly float addAh;
        public readonly float addRcr;
        public readonly float addHealPower;
        public readonly float addMs;
        public readonly float tenacity;
        public readonly float lowHpDmgAmp;
        public readonly float farmGoldBonus;
        public readonly float structDmgBonus;
        public readonly float pveDmgBonus;
        public readonly float minionHpBonus;
        public readonly float minionDmgBonus;
        public readonly float minionMsBonus;
        public readonly float minionStructBonus;

        public ObjectiveBlessingDef(
            int id, ObjectiveBlessingKind kind, string name, string shortDesc,
            float addMaxHp = 0f, float addRegen = 0f, float addManaRegen = 0f,
            float addAd = 0f, float addInt = 0f, float addStr = 0f, float addAgi = 0f,
            float addArmor = 0f, float addMr = 0f, float addAs = 0f, float addAh = 0f,
            float addRcr = 0f, float addHealPower = 0f, float addMs = 0f, float tenacity = 0f,
            float lowHpDmgAmp = 0f, float farmGoldBonus = 0f, float structDmgBonus = 0f,
            float pveDmgBonus = 0f, float minionHpBonus = 0f, float minionDmgBonus = 0f,
            float minionMsBonus = 0f, float minionStructBonus = 0f)
        {
            this.id = id;
            this.kind = kind;
            this.name = name;
            this.shortDesc = shortDesc;
            this.addMaxHp = addMaxHp;
            this.addRegen = addRegen;
            this.addManaRegen = addManaRegen;
            this.addAd = addAd;
            this.addInt = addInt;
            this.addStr = addStr;
            this.addAgi = addAgi;
            this.addArmor = addArmor;
            this.addMr = addMr;
            this.addAs = addAs;
            this.addAh = addAh;
            this.addRcr = addRcr;
            this.addHealPower = addHealPower;
            this.addMs = addMs;
            this.tenacity = tenacity;
            this.lowHpDmgAmp = lowHpDmgAmp;
            this.farmGoldBonus = farmGoldBonus;
            this.structDmgBonus = structDmgBonus;
            this.pveDmgBonus = pveDmgBonus;
            this.minionHpBonus = minionHpBonus;
            this.minionDmgBonus = minionDmgBonus;
            this.minionMsBonus = minionMsBonus;
            this.minionStructBonus = minionStructBonus;
        }
    }

    public struct TeamBlessingBonus
    {
        public float addMaxHp;
        public float addRegen;
        public float addManaRegen;
        public float addAd;
        public float addInt;
        public float addStr;
        public float addAgi;
        public float addArmor;
        public float addMr;
        public float addAs;
        public float addAh;
        public float addRcr;
        public float addHealPower;
        public float addMs;
        public float tenacity;
        public float lowHpDmgAmp;
        public float farmGoldBonus;
        public float structDmgBonus;
        public float pveDmgBonus;
        public float minionHpBonus;
        public float minionDmgBonus;
        public float minionMsBonus;
        public float minionStructBonus;
    }

    /// <summary>
    /// Stage 3 Provisional 28-Blessing Roguelike Epic Monster Catalog:
    /// 14 permanent Prosperity blessings (101..114) and 14 timed Siege blessings (201..214).
    /// Zero-Mana heroes receive an HP/s vitality substitute whenever a blessing grants Mana/s.
    /// </summary>
    public static class LaneObjectiveBlessings
    {
        public static readonly ObjectiveBlessingDef[] ProsperityCatalog =
        {
            new ObjectiveBlessingDef(101, ObjectiveBlessingKind.Prosperity, "Sylvan Vigor", "+180 HP, +3.5 HP/s", addMaxHp: 180f, addRegen: 3.5f),
            new ObjectiveBlessingDef(102, ObjectiveBlessingKind.Prosperity, "Keen Edge", "+22 AD, +12% AS", addAd: 22f, addAs: 0.12f),
            new ObjectiveBlessingDef(103, ObjectiveBlessingKind.Prosperity, "Arcane Conduit", "+26 INT, +12 AH, +2.5 Mana/s", addInt: 26f, addAh: 12f, addManaRegen: 2.5f),
            new ObjectiveBlessingDef(104, ObjectiveBlessingKind.Prosperity, "Stonehide Ward", "+20 Armor, +18 MR", addArmor: 20f, addMr: 18f),
            new ObjectiveBlessingDef(105, ObjectiveBlessingKind.Prosperity, "Windstep Pact", "+0.18 MS, +18 AGI", addMs: 0.18f, addAgi: 18f),
            new ObjectiveBlessingDef(106, ObjectiveBlessingKind.Prosperity, "Colossus Sinew", "+20 STR, +120 HP", addStr: 20f, addMaxHp: 120f),
            new ObjectiveBlessingDef(107, ObjectiveBlessingKind.Prosperity, "Verdant Mend", "+18% HealPower, +3.0 HP/s", addHealPower: 0.18f, addRegen: 3.0f),
            new ObjectiveBlessingDef(108, ObjectiveBlessingKind.Prosperity, "Golden Harvest", "+12% CS/Camp Gold, +14 RCR", farmGoldBonus: 0.12f, addRcr: 14f),
            new ObjectiveBlessingDef(109, ObjectiveBlessingKind.Prosperity, "Iron Resolve", "+18% Tenacity, +140 HP", tenacity: 0.18f, addMaxHp: 140f),
            new ObjectiveBlessingDef(110, ObjectiveBlessingKind.Prosperity, "Predator Instinct", "+14% vs <40% HP Heroes", lowHpDmgAmp: 0.14f, addAd: 10f),
            new ObjectiveBlessingDef(111, ObjectiveBlessingKind.Prosperity, "Hunter's Creed", "+22% Dmg vs Monsters/Objectives", pveDmgBonus: 0.22f, addAs: 0.10f),
            new ObjectiveBlessingDef(112, ObjectiveBlessingKind.Prosperity, "Tactical Tempo", "+16 AH, +18 RCR", addAh: 16f, addRcr: 18f),
            new ObjectiveBlessingDef(113, ObjectiveBlessingKind.Prosperity, "Meridian Balance", "+12 STR, +12 AGI, +12 INT", addStr: 12f, addAgi: 12f, addInt: 12f),
            new ObjectiveBlessingDef(114, ObjectiveBlessingKind.Prosperity, "Deep Wellspring", "+3.5 Mana/s, +3.5 HP/s", addManaRegen: 3.5f, addRegen: 3.5f),
        };

        public static readonly ObjectiveBlessingDef[] SiegeCatalog =
        {
            new ObjectiveBlessingDef(201, ObjectiveBlessingKind.Siege, "Siegebreakers", "+28% Hero Struct Dmg, +22% Minion Struct", structDmgBonus: 0.28f, minionStructBonus: 0.22f),
            new ObjectiveBlessingDef(202, ObjectiveBlessingKind.Siege, "Iron Vanguard", "+35% Empowered Minion HP, +20 Armor", minionHpBonus: 0.35f, addArmor: 20f),
            new ObjectiveBlessingDef(203, ObjectiveBlessingKind.Siege, "Warbanner Rush", "+22% Minion MS, +0.20 Hero MS", minionMsBonus: 0.22f, addMs: 0.20f),
            new ObjectiveBlessingDef(204, ObjectiveBlessingKind.Siege, "Catapult Fury", "+30% Minion Dmg, +25 AD", minionDmgBonus: 0.30f, addAd: 25f),
            new ObjectiveBlessingDef(205, ObjectiveBlessingKind.Siege, "Bastion March", "+250 HP, +22 Armor/MR", addMaxHp: 250f, addArmor: 22f, addMr: 22f),
            new ObjectiveBlessingDef(206, ObjectiveBlessingKind.Siege, "Relentless Volley", "+24% AS, +20% Minion Dmg", addAs: 0.24f, minionDmgBonus: 0.20f),
            new ObjectiveBlessingDef(207, ObjectiveBlessingKind.Siege, "Arcane Bombard", "+35 INT, +18 AH", addInt: 35f, addAh: 18f),
            new ObjectiveBlessingDef(208, ObjectiveBlessingKind.Siege, "Gatecrasher Might", "+30 STR, +24% Struct Dmg", addStr: 30f, structDmgBonus: 0.24f),
            new ObjectiveBlessingDef(209, ObjectiveBlessingKind.Siege, "Fleet Skirmishers", "+28 AGI, +0.22 MS", addAgi: 28f, addMs: 0.22f),
            new ObjectiveBlessingDef(210, ObjectiveBlessingKind.Siege, "Sanctuary March", "+8.0 HP/s, +24% HealPower", addRegen: 8.0f, addHealPower: 0.24f),
            new ObjectiveBlessingDef(211, ObjectiveBlessingKind.Siege, "Juggernaut Wave", "+25% Minion HP/Dmg, +20% Tenacity", minionHpBonus: 0.25f, minionDmgBonus: 0.25f, tenacity: 0.20f),
            new ObjectiveBlessingDef(212, ObjectiveBlessingKind.Siege, "Spellfire Siege", "+4.5 Mana/s, +25 RCR, +22 INT", addManaRegen: 4.5f, addRcr: 25f, addInt: 22f),
            new ObjectiveBlessingDef(213, ObjectiveBlessingKind.Siege, "Demolition Aura", "+35% Hero Struct Dmg, +18% Minion Struct", structDmgBonus: 0.35f, minionStructBonus: 0.18f),
            new ObjectiveBlessingDef(214, ObjectiveBlessingKind.Siege, "Ruinous Tempo", "+20% Low-HP Hero Dmg, +22% Minion MS", lowHpDmgAmp: 0.20f, minionMsBonus: 0.22f),
        };

        public static int TotalCount => ProsperityCatalog.Length + SiegeCatalog.Length;

        public static bool TryGet(int id, out ObjectiveBlessingDef def)
        {
            for (int i = 0; i < ProsperityCatalog.Length; i++)
            {
                if (ProsperityCatalog[i].id == id) { def = ProsperityCatalog[i]; return true; }
            }
            for (int i = 0; i < SiegeCatalog.Length; i++)
            {
                if (SiegeCatalog[i].id == id) { def = SiegeCatalog[i]; return true; }
            }
            def = default;
            return false;
        }

        public static int RollNextBlessingId(MajorObjectiveKind kind, int matchSeed, int spawnOrdinal, int lastBlessingId)
        {
            return RollNextBlessingId(
                kind == MajorObjectiveKind.Prosperity ? ObjectiveBlessingKind.Prosperity : ObjectiveBlessingKind.Siege,
                matchSeed, spawnOrdinal, lastBlessingId);
        }

        public static int RollNextBlessingId(ObjectiveBlessingKind kind, int matchSeed, int spawnOrdinal, int lastBlessingId)
        {
            ObjectiveBlessingDef[] arr = kind == ObjectiveBlessingKind.Prosperity ? ProsperityCatalog : SiegeCatalog;
            if (arr.Length == 0) return 0;
            uint h = unchecked((uint)(matchSeed * 747796405 + spawnOrdinal * 2654435761u + (kind == ObjectiveBlessingKind.Prosperity ? 101u : 202u)));
            h ^= h >> 13;
            h *= 1274126177u;
            h ^= h >> 16;
            int idx = (int)(h % (uint)arr.Length);
            if (arr.Length > 1 && arr[idx].id == lastBlessingId)
            {
                idx = (idx + 1) % arr.Length;
            }
            return arr[idx].id;
        }

        public static void AggregateTeamBlessings(
            IReadOnlyList<int> prosperityIds,
            int activeSiegeId,
            bool isResourceless,
            out TeamBlessingBonus total)
        {
            total = default;
            if (prosperityIds != null)
            {
                for (int i = 0; i < prosperityIds.Count; i++)
                {
                    if (TryGet(prosperityIds[i], out ObjectiveBlessingDef d))
                    {
                        Accumulate(ref total, in d, isResourceless);
                    }
                }
            }
            if (activeSiegeId > 0 && TryGet(activeSiegeId, out ObjectiveBlessingDef sd))
            {
                Accumulate(ref total, in sd, isResourceless);
            }
        }

        private static void Accumulate(ref TeamBlessingBonus t, in ObjectiveBlessingDef d, bool isResourceless)
        {
            t.addMaxHp += d.addMaxHp;
            t.addRegen += d.addRegen + (isResourceless ? d.addManaRegen * 1.1f : 0f);
            t.addManaRegen += isResourceless ? 0f : d.addManaRegen;
            t.addAd += d.addAd;
            t.addInt += d.addInt;
            t.addStr += d.addStr;
            t.addAgi += d.addAgi;
            t.addArmor += d.addArmor;
            t.addMr += d.addMr;
            t.addAs += d.addAs;
            t.addAh += d.addAh;
            t.addRcr += isResourceless ? 0f : d.addRcr;
            t.addHealPower += d.addHealPower;
            t.addMs += d.addMs;
            t.tenacity = Mathf.Clamp(t.tenacity + d.tenacity, 0f, 0.50f);
            t.lowHpDmgAmp += d.lowHpDmgAmp;
            t.farmGoldBonus += d.farmGoldBonus;
            t.structDmgBonus += d.structDmgBonus;
            t.pveDmgBonus += d.pveDmgBonus;
            t.minionHpBonus += d.minionHpBonus;
            t.minionDmgBonus += d.minionDmgBonus;
            t.minionMsBonus += d.minionMsBonus;
            t.minionStructBonus += d.minionStructBonus;
        }
    }
}
