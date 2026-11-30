using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace TSA_WorldDomination
{
    /// <summary>
    /// Colony trench manual win: salvage loose clash-map loot onto the live colony (no drop pods).
    /// </summary>
    public static class ColonyTrenchLootUtility
    {
        private static readonly List<Thing> salvageScratch = new List<Thing>(128);

        /// <summary>Returns how many things were placed on the colony map.</summary>
        public static int TransferAmbushLootToColony(Settlement colony, Map clashMap)
        {
            if (colony == null || colony.Destroyed || clashMap == null) return 0;

            Map colonyMap = ColonyTrenchDefenseUtility.EnsureColonyMap(colony);
            if (colonyMap == null) return 0;

            salvageScratch.Clear();
            OutpostDefenseLootUtility.GatherSalvageFromMap(clashMap, salvageScratch);
            if (salvageScratch.Count == 0) return 0;

            IntVec3 anchor = ResolveDropAnchor(colony, colonyMap, clashMap);
            int placed = 0;
            for (int i = 0; i < salvageScratch.Count; i++)
            {
                Thing thing = salvageScratch[i];
                if (thing == null || thing.Destroyed) continue;
                if (thing.Spawned)
                    thing.DeSpawn(DestroyMode.Vanish);
                else
                    thing.holdingOwner?.Remove(thing);

                if (GenPlace.TryPlaceThing(thing, anchor, colonyMap, ThingPlaceMode.Near))
                    placed++;
                else
                    OutpostStorageUtility.RefundUnstoredThing(thing);
            }

            salvageScratch.Clear();
            return placed;
        }

        private static IntVec3 ResolveDropAnchor(Settlement colony, Map colonyMap, Map clashMap)
        {
            Building spot = WorldActions_Traveler.FindDeliverySpot(colonyMap);
            if (spot != null && spot.Spawned)
                return spot.Position;

            Rot4 dir = Rot4.Random;
            if (colony.Tile.Valid && clashMap.Tile.Valid)
                dir = Find.WorldGrid.GetRotFromTo(clashMap.Tile, colony.Tile);

            return FindReachableBorderCell(colonyMap, dir);
        }

        private static IntVec3 FindReachableBorderCell(Map map, Rot4 fromDir)
        {
            if (map == null) return DropCellFinder.TradeDropSpot(map);

            bool Reachable(IntVec3 c) =>
                c.InBounds(map) && c.Standable(map) && !c.Fogged(map) && map.reachability.CanReachColony(c);

            if (fromDir.IsValid
                && CellFinder.TryFindRandomEdgeCellWith(Reachable, map, fromDir, CellFinder.EdgeRoadChance_Ignore, out IntVec3 edge))
                return edge;

            if (CellFinder.TryFindRandomEdgeCellWith(
                    Reachable, map, CellFinder.EdgeRoadChance_Ignore, out edge))
                return edge;

            if (CellFinderLoose.TryGetRandomCellWith(Reachable, map, 1000, out IntVec3 any))
                return any;

            return DropCellFinder.TradeDropSpot(map);
        }
    }
}