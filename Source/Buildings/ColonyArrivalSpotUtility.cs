using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace TSA_WorldDomination
{
    /// <summary>
    /// Colony-home lookup for prisoner land/drop arrivals and non-prisoner pawn drop pods.
    /// </summary>
    public static class ColonyArrivalSpotUtility
    {
        public static bool IsColonyHomeMap(Map map)
        {
            return map != null
                && map.IsPlayerHome
                && map.ParentFaction == Faction.OfPlayer
                && !Outpost_EstablishmentRequirements.IsActiveCamp(map.Parent);
        }

        public static Building? FindPrisonerDeliverySpot(Map map)
        {
            return FindSpawnedSpot(map, WD_BuildingDefOf.TSA_WD_PrisonerDeliverySpot);
        }

        public static Building? FindPawnArrivalSpot(Map map)
        {
            return FindSpawnedSpot(map, WD_BuildingDefOf.TSA_WD_PawnArrivalSpot);
        }

        public static bool CaravanHasColonyPrisoner(Caravan caravan)
        {
            if (caravan?.PawnsListForReading == null) return false;
            List<Pawn> pawns = caravan.PawnsListForReading;
            for (int i = 0; i < pawns.Count; i++)
            {
                if (pawns[i] != null && pawns[i].IsPrisonerOfColony)
                    return true;
            }
            return false;
        }

        public static bool DropHasColonyPrisoner(IReadOnlyList<Pawn> pawns)
        {
            if (pawns == null) return false;
            for (int i = 0; i < pawns.Count; i++)
            {
                Pawn pawn = pawns[i];
                if (pawn != null && !pawn.Destroyed && !pawn.Dead && pawn.IsPrisonerOfColony)
                    return true;
            }
            return false;
        }

        private static Building? FindSpawnedSpot(Map map, ThingDef? def)
        {
            if (map == null || def == null) return null;
            var list = map.listerThings.ThingsOfDef(def);
            if (list == null || list.Count == 0) return null;
            Building? spot = list[0] as Building;
            return spot != null && spot.Spawned ? spot : null;
        }
    }
}
