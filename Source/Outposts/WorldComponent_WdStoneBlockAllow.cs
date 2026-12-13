using System;
using System.Collections.Generic;
using RimWorld.Planet;
using Verse;

namespace TSA_WorldDomination
{
    /// <summary>
    /// Per-save allowlist for AnyStoneBlocks costs. Empty disallowed set = all block types allowed.
    /// </summary>
    public class WorldComponent_WdStoneBlockAllow : WorldComponent
    {
        private HashSet<string> disallowedDefNames = new HashSet<string>();
        private int revision;

        private static WorldComponent_WdStoneBlockAllow cached;
        private static List<ThingDef> catalog;
        private static bool catalogBuilt;

        public WorldComponent_WdStoneBlockAllow(World world) : base(world)
        {
            cached = this;
        }

        public int Revision => revision;

        public static WorldComponent_WdStoneBlockAllow Get()
        {
            if (cached != null && cached.world == Find.World) return cached;
            cached = Find.World?.GetComponent<WorldComponent_WdStoneBlockAllow>();
            return cached;
        }

        public static bool IsAllowed(ThingDef def)
        {
            if (def?.defName == null) return false;
            WorldComponent_WdStoneBlockAllow comp = Get();
            if (comp == null || comp.disallowedDefNames == null || comp.disallowedDefNames.Count == 0)
                return true;
            return !comp.disallowedDefNames.Contains(def.defName);
        }

        public static bool IsAllowedDefName(string defName)
        {
            if (string.IsNullOrEmpty(defName)) return false;
            WorldComponent_WdStoneBlockAllow comp = Get();
            if (comp == null || comp.disallowedDefNames == null || comp.disallowedDefNames.Count == 0)
                return true;
            return !comp.disallowedDefNames.Contains(defName);
        }

        public void SetAllowed(ThingDef def, bool allowed)
        {
            if (def?.defName == null) return;
            if (disallowedDefNames == null)
                disallowedDefNames = new HashSet<string>();
            bool changed;
            if (allowed)
                changed = disallowedDefNames.Remove(def.defName);
            else
                changed = disallowedDefNames.Add(def.defName);
            if (changed) revision++;
        }

        /// <summary>Stone-block ThingDefs, built once after defs load. Never walk DefDatabase from UI.</summary>
        public static IReadOnlyList<ThingDef> Catalog
        {
            get
            {
                EnsureCatalog();
                return catalog;
            }
        }

        public static void EnsureCatalog()
        {
            if (catalogBuilt && catalog != null) return;
            catalogBuilt = true;
            catalog = new List<ThingDef>(8);
            List<ThingDef> all = DefDatabase<ThingDef>.AllDefsListForReading;
            for (int i = 0; i < all.Count; i++)
            {
                ThingDef d = all[i];
                if (d == null || !ColonyWorldBuildMaterials.IsStoneBlockDef(d)) continue;
                catalog.Add(d);
            }
            catalog.Sort((a, b) => string.Compare(
                a.LabelCap.Resolve(),
                b.LabelCap.Resolve(),
                StringComparison.CurrentCultureIgnoreCase));
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref disallowedDefNames, "wdStoneBlockDisallowed", LookMode.Value);
            if (disallowedDefNames == null)
                disallowedDefNames = new HashSet<string>();
        }
    }
}
