using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace TSA_WorldDomination
{
    public static class WdTrenchInterceptUtility
    {
        public static bool HasResolvedOwner(WorldObject_Traveler traveler, WorldObject owner)
        {
            if (traveler == null || owner == null) return false;
            if (traveler.trenchResolvedOwnerIds == null) return false;
            return traveler.trenchResolvedOwnerIds.Contains(owner.ID);
        }

        public static void MarkResolved(WorldObject_Traveler traveler, WorldObject owner)
        {
            if (traveler == null || owner == null) return;
            traveler.trenchResolvedOwnerIds ??= new List<int>();
            if (!traveler.trenchResolvedOwnerIds.Contains(owner.ID))
                traveler.trenchResolvedOwnerIds.Add(owner.ID);
        }

        public static void CopyResolvedOwners(WorldObject_Traveler from, WorldObject_Traveler to)
        {
            if (from == null || to == null) return;
            if (from.trenchResolvedOwnerIds == null || from.trenchResolvedOwnerIds.Count == 0) return;
            to.trenchResolvedOwnerIds ??= new List<int>();
            for (int i = 0; i < from.trenchResolvedOwnerIds.Count; i++)
            {
                int id = from.trenchResolvedOwnerIds[i];
                if (!to.trenchResolvedOwnerIds.Contains(id))
                    to.trenchResolvedOwnerIds.Add(id);
            }
        }

        /// <summary>
        /// True when a live Fight map already occupies this world tile for the trench owner.
        /// Concurrent maps are allowed on other arms; Fight on the same tile is disabled (Auto/Skip only).
        /// </summary>
        public static bool HasLiveDefenseMapOnTile(WorldObject owner, int tileId)
        {
            if (owner == null || owner.Destroyed || tileId < 0) return false;

            if (owner is WorldObject_WD_Outpost op)
                return WD_MapComponent_OutpostDefense.FindActiveMapOnTile(op, tileId) != null;

            if (owner is Settlement colony && colony.Faction == Faction.OfPlayer)
                return ColonyTrenchDefenseUtility.HasActiveTrenchClashOnTile(colony, tileId);

            return false;
        }

        public static bool OwnerHasOpenDefenseDialog(WorldObject owner)
        {
            if (owner == null || owner.Destroyed) return false;
            var stack = Find.WindowStack?.Windows;
            if (stack == null) return false;

            if (owner is WorldObject_WD_Outpost op)
            {
                for (int i = 0; i < stack.Count; i++)
                {
                    if (stack[i] is Dialog_OutpostDefenseChoice choice && choice.IsForOutpost(op))
                        return true;
                    if (stack[i] is Dialog_OutpostDefenseDeploy deploy && deploy.IsForOutpost(op))
                        return true;
                }
                return false;
            }

            if (owner is Settlement colony && colony.Faction == Faction.OfPlayer)
            {
                for (int i = 0; i < stack.Count; i++)
                {
                    if (stack[i] is Dialog_ColonyTrenchDefenseChoice choice && choice.IsForColony(colony))
                        return true;
                    if (stack[i] is Dialog_OutpostDefenseDeploy deploy && deploy.IsForColony(colony))
                        return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Legacy name kept for MotionGuard reopen. Active Fight maps do NOT busy the owner
        /// (concurrent arms). Open Choice/Deploy for this owner still returns true so reopen waits.
        /// </summary>
        public static bool OwnerBusy(WorldObject owner)
        {
            if (owner == null || owner.Destroyed) return true;
            return OwnerHasOpenDefenseDialog(owner);
        }
    }
}
