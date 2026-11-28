using HarmonyLib;
using RimWorld.Planet;
using Verse;

namespace TSA_WorldDomination
{
    /// <summary>
    /// LocationGenerator only rejects AnyWorldObjectAt; extend to WD forts / trenches / water.
    /// </summary>
    [HarmonyPatch(typeof(WorldComponent_LocationGenerator), nameof(WorldComponent_LocationGenerator.TryFindSiteTile))]
    public static class Patch_LocationGenerator_TryFindSiteTile_WdForts
    {
        [HarmonyPrefix]
        public static bool Prefix(PlanetLayer layer, out PlanetTile tile, ref bool __result)
        {
            tile = PlanetTile.Invalid;
            if (layer == null)
            {
                __result = false;
                return false;
            }

            PlanetTile other = new PlanetTile(0, Find.WorldGrid.Surface);
            if (TileFinder.TryFindRandomPlayerTile(out PlanetTile tile2, allowCaravans: false))
                other = tile2;

            __result = TileFinder.TryFindTileWithDistance(
                layer.GetClosestTile_NewTemp(other, validSettlement: true),
                0,
                int.MaxValue,
                out tile,
                WorldActions_Fortifications.AllowsNewWorldObjectAt);
            return false;
        }
    }
}
