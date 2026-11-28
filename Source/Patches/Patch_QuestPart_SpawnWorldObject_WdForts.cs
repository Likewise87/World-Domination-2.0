using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace TSA_WorldDomination
{
    /// <summary>
    /// Preset quest tiles that sit on WD forts / water would spawn and wipe them; relocate with the same
    /// empty-tile rules as LocationGenerator (vanilla only checked AnyWorldObjectAt).
    /// </summary>
    [HarmonyPatch(typeof(QuestPart_SpawnWorldObject), nameof(QuestPart_SpawnWorldObject.Notify_QuestSignalReceived))]
    public static class Patch_QuestPart_SpawnWorldObject_WdForts
    {
        [HarmonyPrefix]
        public static bool Prefix(QuestPart_SpawnWorldObject __instance, Signal signal)
        {
            if (__instance == null || signal.tag != __instance.inSignal) return true;

            Traverse trav = Traverse.Create(__instance);
            if (trav.Field("spawned").GetValue<bool>()) return true;

            WorldObject worldObject = __instance.worldObject;
            if (worldObject == null) return true;

            PlanetTile result = worldObject.Tile;
            if (!result.Valid)
            {
                if (!TileFinder.TryFindNewSiteTile(out result))
                    result = PlanetTile.Invalid;
            }
            else if (!WorldActions_Fortifications.AllowsNewWorldObjectAt(result)
                     && !TileFinder.TryFindPassableTileWithTraversalDistance(
                         result,
                         1,
                         50,
                         out result,
                         WorldActions_Fortifications.AllowsNewWorldObjectAt,
                         ignoreFirstTilePassability: false,
                         TileFinderMode.Near))
            {
                result = PlanetTile.Invalid;
            }

            if (result.Valid)
            {
                worldObject.Tile = result;
                Find.WorldObjects.Add(worldObject);
                trav.Field("spawned").SetValue(true);
            }

            return false;
        }
    }
}
