using HarmonyLib;
using RimWorld.Planet;
using Verse;

namespace TSA_WorldDomination
{
    /// <summary>
    /// Quests, FastTileFinder, and NPC expand treat WD forts / exclusive trenches / no-base biomes
    /// (Ocean/Lake incl. bridged ocean; not Sea Ice) as invalid settlement tiles.
    /// </summary>
    [HarmonyPatch(typeof(TileFinder), nameof(TileFinder.IsValidTileForNewSettlement))]
    public static class Patch_TileFinder_IsValidTileForNewSettlement_WdForts
    {
        [HarmonyPostfix]
        public static void Postfix(PlanetTile tile, ref bool __result)
        {
            if (!__result || !tile.Valid) return;
            int id = tile.tileId;
            if (WorldActions_Fortifications.BlocksNewWorldOccupant(id)
                || WorldActions_Fortifications.IsWaterBlockedForNewOccupant(id))
            {
                __result = false;
            }
        }
    }
}
