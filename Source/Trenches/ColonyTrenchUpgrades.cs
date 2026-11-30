using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace TSA_WorldDomination
{
    /// <summary>
    /// Colony trench-eligible upgrade levels on <see cref="CompViralSpread"/> (player colony only).
    /// Shared <see cref="OutpostUpgradeDef"/> catalog filtered to trench turrets / trench build radius.
    /// </summary>
    public static class ColonyTrenchUpgrades
    {
        public const string ImprovedTrenchBuildingDefName = "TSA_WD_Upgrade_ImprovedTrenchBuilding";

        public static bool IsTrenchEligible(OutpostUpgradeDef def)
        {
            if (def == null) return false;
            if (def.enablesTrenchDefenseTurrets) return true;
            if (def.trenchBuildRadiusBonus > 0.01f) return true;
            return false;
        }

        public static bool IsVisibleInColonyMenu(OutpostUpgradeDef def)
        {
            if (!IsTrenchEligible(def)) return false;
            if (def.enablesTrenchDefenseTurrets && WdMedievalMode.Active)
                return false;
            return true;
        }

        public static Dictionary<string, int> GetOrCreateLevels(CompViralSpread comp)
        {
            if (comp == null) return null;
            if (comp.colonyTrenchUpgradeLevels == null)
                comp.colonyTrenchUpgradeLevels = new Dictionary<string, int>();
            return comp.colonyTrenchUpgradeLevels;
        }

        public static int GetLevel(CompViralSpread comp, string defName)
        {
            if (comp?.colonyTrenchUpgradeLevels == null || string.IsNullOrEmpty(defName)) return 0;
            return comp.colonyTrenchUpgradeLevels.TryGetValue(defName, out int lvl) ? lvl : 0;
        }

        public static float GetDefensiveBonus(CompViralSpread comp)
        {
            if (comp?.colonyTrenchUpgradeLevels == null || comp.colonyTrenchUpgradeLevels.Count == 0)
                return 0f;
            float total = 0f;
            foreach (var kv in comp.colonyTrenchUpgradeLevels)
            {
                if (kv.Value <= 0) continue;
                OutpostUpgradeDef def = DefDatabase<OutpostUpgradeDef>.GetNamedSilentFail(kv.Key);
                if (def == null || !IsTrenchEligible(def)) continue;
                if (def.enablesTrenchDefenseTurrets && WdMedievalMode.Active) continue;
                total += def.defensiveStrengthBonus;
            }
            return total;
        }

        public static float GetTrenchBuildRadiusBonus(CompViralSpread comp)
        {
            if (comp?.colonyTrenchUpgradeLevels == null || comp.colonyTrenchUpgradeLevels.Count == 0)
                return 0f;
            float total = 0f;
            foreach (var kv in comp.colonyTrenchUpgradeLevels)
            {
                if (kv.Value <= 0) continue;
                OutpostUpgradeDef def = DefDatabase<OutpostUpgradeDef>.GetNamedSilentFail(kv.Key);
                if (def == null) continue;
                total += def.trenchBuildRadiusBonus * kv.Value;
            }
            return total;
        }

        public static float GetTrenchBuildRadiusBonus(WorldObject_WD_Outpost outpost)
        {
            if (outpost == null) return 0f;
            float total = 0f;
            // Outpost builtUpgradeLevels is private; use GetUpgradeLevel per known trench-radius defs.
            foreach (OutpostUpgradeDef def in DefDatabase<OutpostUpgradeDef>.AllDefsListForReading)
            {
                if (def == null || def.trenchBuildRadiusBonus <= 0.01f) continue;
                int lvl = outpost.GetUpgradeLevel(def.defName);
                if (lvl > 0)
                    total += def.trenchBuildRadiusBonus * lvl;
            }
            return total;
        }

        public static bool HasTrenchDefenseTurrets(CompViralSpread comp)
        {
            if (WdMedievalMode.Active) return false;
            if (comp?.colonyTrenchUpgradeLevels == null) return false;
            foreach (var kv in comp.colonyTrenchUpgradeLevels)
            {
                if (kv.Value <= 0) continue;
                OutpostUpgradeDef def = DefDatabase<OutpostUpgradeDef>.GetNamedSilentFail(kv.Key);
                if (def != null && def.enablesTrenchDefenseTurrets)
                    return true;
            }
            return false;
        }

        public static bool TryPurchase(Settlement colony, OutpostUpgradeDef def, out string reject)
        {
            reject = null;
            if (colony == null || colony.Destroyed || def == null || !IsVisibleInColonyMenu(def))
            {
                reject = "TSA_WD_ColonyTrench_Upgrade_Fail".Translate();
                return false;
            }
            var comp = colony.GetComponent<CompViralSpread>();
            if (comp == null)
            {
                reject = "TSA_WD_ColonyTrench_Upgrade_Fail".Translate();
                return false;
            }
            if (GetLevel(comp, def.defName) > 0)
            {
                reject = "TSA_WD_ColonyTrench_Upgrade_AlreadyBuilt".Translate(def.LabelCap);
                return false;
            }

            Map map = ColonyTrenchDefenseUtility.EnsureColonyMap(colony);
            if (map == null)
            {
                reject = "TSA_WD_ColonyTrench_Upgrade_Fail".Translate();
                return false;
            }

            List<OutpostUpgradeCostEntry> cost = def.GetEffectiveCost();
            if (cost != null && cost.Count > 0)
            {
                if (!ColonyWorldBuildMaterials.HasCost(map, null, cost, out string reason))
                {
                    reject = reason ?? "TSA_WD_ColonyTrench_Upgrade_Fail".Translate();
                    return false;
                }
                if (!ColonyWorldBuildMaterials.DeductCost(map, null, cost, out reason, out _))
                {
                    reject = reason ?? "TSA_WD_ColonyTrench_Upgrade_Fail".Translate();
                    return false;
                }
            }

            Dictionary<string, int> levels = GetOrCreateLevels(comp);
            levels[def.defName] = Mathf.Max(1, def.lineTier);
            return true;
        }

        public static void CollectCatalog(List<OutpostUpgradeDef> into)
        {
            into?.Clear();
            if (into == null) return;
            List<OutpostUpgradeDef> all = DefDatabase<OutpostUpgradeDef>.AllDefsListForReading;
            for (int i = 0; i < all.Count; i++)
            {
                OutpostUpgradeDef def = all[i];
                if (IsVisibleInColonyMenu(def))
                    into.Add(def);
            }
            into.Sort((a, b) => string.CompareOrdinal(a?.label, b?.label));
        }
    }
}
