using System;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace TSA_WorldDomination
{
    /// <summary>
    /// Prisoner caravans entering a colony home map spawn at the Prisoner Delivery Spot when one is placed.
    /// Re-enters the spawn-func overload so inventory unload and prisoner wait still run.
    /// </summary>
    [HarmonyPatch(typeof(CaravanEnterMapUtility), nameof(CaravanEnterMapUtility.Enter),
        new Type[]
        {
            typeof(Caravan),
            typeof(Map),
            typeof(CaravanEnterMode),
            typeof(CaravanDropInventoryMode),
            typeof(bool),
            typeof(Predicate<IntVec3>)
        })]
    public static class Patch_CaravanEnterMapUtility_Enter_ColonyArrival
    {
        public static bool Prefix(
            Caravan caravan,
            Map map,
            CaravanEnterMode enterMode,
            CaravanDropInventoryMode dropInventoryMode,
            bool draftColonists)
        {
            if (enterMode != CaravanEnterMode.Edge) return true;
            if (!ColonyArrivalSpotUtility.IsColonyHomeMap(map)) return true;
            if (!ColonyArrivalSpotUtility.CaravanHasColonyPrisoner(caravan)) return true;

            Building? spot = ColonyArrivalSpotUtility.FindPrisonerDeliverySpot(map);
            if (spot == null) return true;

            CaravanEnterMapUtility.Enter(
                caravan,
                map,
                _ => CellFinder.RandomSpawnCellForPawnNear(spot.Position, map),
                dropInventoryMode,
                draftColonists);
            return false;
        }
    }
}
