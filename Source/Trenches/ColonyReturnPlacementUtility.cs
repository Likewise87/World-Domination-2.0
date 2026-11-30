using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace TSA_WorldDomination
{
    /// <summary>
    /// Spawn returning colony trench / RR intercept fighters onto the live colony map without drop pods.
    /// </summary>
    public static class ColonyReturnPlacementUtility
    {
        private static readonly RoomRoleDef DiningRoomRole = DefDatabase<RoomRoleDef>.GetNamed("DiningRoom");
        private static readonly RoomRoleDef RecRoomRole = DefDatabase<RoomRoleDef>.GetNamed("RecRoom");
        private static readonly RoomRoleDef HospitalRoomRole = DefDatabase<RoomRoleDef>.GetNamed("Hospital");

        private static readonly List<IntVec3> RoomCellScratch = new List<IntVec3>(64);

        public static int PlacePawnsOnColonyMap(Map map, List<Pawn> pawns)
        {
            if (map == null || pawns == null || pawns.Count == 0) return 0;

            int placed = 0;
            for (int i = 0; i < pawns.Count; i++)
            {
                Pawn pawn = pawns[i];
                if (pawn == null || pawn.Destroyed || pawn.Dead) continue;

                // Resolve while still spawned when possible — FindBedFor / reachability need Map+Position.
                IntVec3 cell = ResolveSpawnCell(pawn, map);
                if (!cell.IsValid)
                    cell = ColonyTrenchDefenseUtility.FindReachableEdgeCellPublic(map);
                if (!cell.IsValid)
                    cell = DropCellFinder.TradeDropSpot(map);
                if (!cell.IsValid)
                    continue;

                if (pawn.Spawned)
                {
                    if (pawn.Position == cell && pawn.Map == map)
                        continue;
                    pawn.DeSpawn();
                }
                pawn.holdingOwner?.Remove(pawn);

                if (!pawn.IsPrisonerOfColony && pawn.Faction != Faction.OfPlayer)
                    pawn.SetFaction(Faction.OfPlayer);

                if (Find.WorldPawns != null && Find.WorldPawns.Contains(pawn))
                    Find.WorldPawns.RemovePawn(pawn);

                try
                {
                    GenSpawn.Spawn(pawn, cell, map);
                    if (pawn.Spawned)
                        placed++;
                }
                catch
                {
                    // leave pawn off-map rather than destroy
                }
            }

            return placed;
        }

        private static IntVec3 ResolveSpawnCell(Pawn pawn, Map map)
        {
            if (pawn == null || map == null) return IntVec3.Invalid;

            bool usesBeds = PawnUsesBeds(pawn);
            bool needsCare = pawn.Downed || HealthAIUtility.ShouldSeekMedicalRestUrgent(pawn);

            if (usesBeds && needsCare)
            {
                IntVec3 med = FindFreeMedicalBedCell(map, pawn);
                if (med.IsValid) return med;

                IntVec3 own = SleepingSlotIfFree(pawn.ownership?.OwnedBed, map, pawn);
                if (own.IsValid) return own;
            }
            else if (usesBeds && !needsCare)
            {
                IntVec3 own = SleepingSlotIfFree(pawn.ownership?.OwnedBed, map, pawn);
                if (own.IsValid) return own;
            }

            IntVec3 dining = FindCellInRoomRole(map, DiningRoomRole);
            if (dining.IsValid) return dining;

            IntVec3 rec = FindCellInRoomRole(map, RecRoomRole);
            if (rec.IsValid) return rec;

            if (usesBeds && needsCare)
            {
                IntVec3 hospital = FindCellInRoomRole(map, HospitalRoomRole);
                if (hospital.IsValid) return hospital;
            }

            return FindSafeColonyCell(map);
        }

        private static bool PawnUsesBeds(Pawn pawn)
        {
            if (pawn == null) return false;
            if (pawn.RaceProps?.IsMechanoid == true) return false;
            return RestUtility.CanUseBedEver(pawn, ThingDefOf.Bed);
        }

        private static IntVec3 FindFreeMedicalBedCell(Map map, Pawn forPawn)
        {
            if (map?.listerBuildings?.AllBuildingsColonistOfClass<Building_Bed>() == null)
                return IntVec3.Invalid;

            // FindBedFor → ClosestThingReachable NREs when the pawn has no Map/Position.
            if (forPawn != null && forPawn.Spawned && forPawn.Map == map)
            {
                Building_Bed reserved = RestUtility.FindBedFor(forPawn, forPawn, false, true) as Building_Bed;
                if (reserved != null && reserved.Medical)
                {
                    IntVec3 slot = SleepingSlotIfFree(reserved, map, forPawn);
                    if (slot.IsValid) return slot;
                }
            }

            foreach (Building_Bed bed in map.listerBuildings.AllBuildingsColonistOfClass<Building_Bed>())
            {
                if (bed == null || !bed.Spawned || !bed.Medical || bed.ForPrisoners) continue;
                IntVec3 sleep = SleepingSlotIfFree(bed, map, forPawn);
                if (sleep.IsValid) return sleep;
            }

            return IntVec3.Invalid;
        }

        private static IntVec3 SleepingSlotIfFree(Building_Bed bed, Map map, Pawn forPawn)
        {
            if (bed == null || !bed.Spawned || bed.Map != map || bed.ForPrisoners) return IntVec3.Invalid;
            if (forPawn != null && !RestUtility.CanUseBedNow(bed, forPawn, false, true, null))
                return IntVec3.Invalid;

            for (int i = 0; i < bed.SleepingSlotsCount; i++)
            {
                IntVec3 sleep = bed.GetSleepingSlotPos(i);
                if (!sleep.IsValid || !sleep.InBounds(map)) continue;
                if (sleep.GetFirstPawn(map) != null) continue;
                return sleep;
            }

            return IntVec3.Invalid;
        }

        private static IntVec3 FindCellInRoomRole(Map map, RoomRoleDef role)
        {
            if (map == null || role == null) return IntVec3.Invalid;

            RoomCellScratch.Clear();
            foreach (Room room in map.regionGrid.AllRooms)
            {
                if (room == null || !room.ProperRoom || room.Role != role) continue;
                foreach (IntVec3 cell in room.Cells)
                {
                    if (!cell.Standable(map) || cell.Fogged(map)) continue;
                    if (!map.reachability.CanReachColony(cell)) continue;
                    RoomCellScratch.Add(cell);
                }
            }

            if (RoomCellScratch.Count == 0) return IntVec3.Invalid;
            return RoomCellScratch[Rand.Range(0, RoomCellScratch.Count)];
        }

        private static IntVec3 FindSafeColonyCell(Map map)
        {
            if (map == null) return IntVec3.Invalid;

            bool Ok(IntVec3 c) =>
                c.InBounds(map) && c.Standable(map) && !c.Fogged(map) && map.reachability.CanReachColony(c);

            if (CellFinderLoose.TryGetRandomCellWith(Ok, map, 1000, out IntVec3 cell))
                return cell;

            return ColonyTrenchDefenseUtility.FindReachableEdgeCellPublic(map);
        }
    }
}