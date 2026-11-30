using RimWorld;
using RimWorld.Planet;
using Verse;

namespace TSA_WorldDomination
{
    /// <summary>
    /// Prevents live travelers from sitting forever with <c>pather.moving == false</c> when not in an
    /// intentional park (attrition rest, rally host wait, RR lead wait, deferred outpost defense, etc.).
    /// </summary>
    public static class TravelerMotionGuard
    {
        public const int StrandedHealHashInterval = 600;
        public const int TrenchChoiceReopenHashInterval = 60;

        /// <summary>True when a live traveler may legitimately remain stationary.</summary>
        public static bool IsIntentionallyStationary(WorldObject_Traveler traveler)
        {
            if (traveler == null || traveler.Destroyed)
                return true;

            if (traveler.attritionResting)
                return true;
            if (traveler.desperationIsHost)
                return true;
            if (traveler.antiAirLeadFlight)
                return true;

            if (traveler.mission == TravelerMission.RapidResponseIntercept
                || traveler.mission == TravelerMission.RaidBribe)
                return true;

            if (WdPostLoadGuard.ShouldDeferTravelerArrival()
                && (WorldObject_Traveler.IsRaidMission(traveler.mission)
                    || traveler.mission == TravelerMission.MortarStrike
                    || traveler.mission == TravelerMission.AntiAirStrike))
                return true;

            if (traveler.targetObject is WorldObject_WD_Outpost outpost
                && !outpost.Destroyed
                && outpost.Tile == traveler.Tile
                && outpost.BlocksAutoRaidResolution())
                return true;

            // Trench Choice / Deploy: StopDead on an arm tile until Skip / Fight-confirm / Auto resolves the owner.
            if (TryGetPendingTrenchInterceptOwner(traveler, out _))
                return true;

            if (WD_MapComponent_CaravanClash.TileHasBusyCampClash(traveler.Tile))
                return true;

            return false;
        }

        /// <summary>
        /// Same eligibility as <see cref="Raid_Simulated.TryInterceptRaidAtTrench"/> minus StopDead / dialog open:
        /// hostile fortress-eligible column on a connected player trench arm, owner not yet resolved.
        /// </summary>
        public static bool TryGetPendingTrenchInterceptOwner(
            WorldObject_Traveler traveler,
            out WorldObject owner)
        {
            owner = null;
            if (traveler == null || traveler.Destroyed) return false;
            if (!WorldComponent_WdTrenches.FeatureEnabled) return false;
            if (!Raid_Simulated.IsFortressChokeEligibleMission(traveler.mission)) return false;

            Faction player = Faction.OfPlayerSilentFail;
            if (player == null || traveler.Faction == null) return false;
            if (!WorldActions_Utils.SafeHostileTo(traveler.Faction, player)) return false;

            int tileId = traveler.Tile.tileId;
            if (!WorldComponent_WdTrenches.HasTrenchAt(tileId)) return false;
            if (!WorldComponent_WdTrenches.TryGetOwnerAt(tileId, out WorldObject o) || o == null || o.Destroyed)
                return false;
            if (o.Faction != Faction.OfPlayer) return false;
            if (o is not WorldObject_WD_Outpost && o is not Settlement) return false;
            // Hub tile uses normal outpost/colony arrival; Choice is arm-only.
            if (o.Tile.tileId == tileId) return false;
            if (!WorldComponent_WdTrenches.IsConnectedToOwnerHubStatic(tileId, o))
                return false;
            if (WdTrenchInterceptUtility.HasResolvedOwner(traveler, o))
                return false;

            owner = o;
            return true;
        }

        /// <summary>Outpost-only helper kept for existing call sites.</summary>
        public static bool TryGetPendingTrenchInterceptOutpost(
            WorldObject_Traveler traveler,
            out WorldObject_WD_Outpost outpost)
        {
            outpost = null;
            if (!TryGetPendingTrenchInterceptOwner(traveler, out WorldObject owner))
                return false;
            if (owner is not WorldObject_WD_Outpost op) return false;
            outpost = op;
            return true;
        }

        /// <summary>
        /// After save/load, trench Choice is gone but the column may still be unresolved on an arm tile.
        /// Re-open Choice once (does not auto-Skip / MarkResolved).
        /// </summary>
        public static void TryReopenTrenchInterceptChoiceIfNeeded(WorldObject_Traveler traveler)
        {
            if (!TryGetPendingTrenchInterceptOwner(traveler, out WorldObject owner))
                return;
            if (WdPostLoadGuard.ShouldDeferTravelerArrival())
                return;
            if (Find.WindowStack == null)
                return;
            // Wait while any Choice/Deploy for this owner is open (forcePause); maps do not block reopen.
            if (WdTrenchInterceptUtility.OwnerHasOpenDefenseDialog(owner))
                return;

            var windows = Find.WindowStack.Windows;
            for (int i = 0; i < windows.Count; i++)
            {
                if (windows[i] is Dialog_OutpostDefenseChoice choice && choice.IsForTraveler(traveler))
                    return;
                if (windows[i] is Dialog_OutpostDefenseDeploy deploy && deploy.IsForTraveler(traveler))
                    return;
                if (windows[i] is Dialog_ColonyTrenchDefenseChoice colonyChoice && colonyChoice.IsForTraveler(traveler))
                    return;
                if (windows[i] is Dialog_OutpostDefenseDeploy colonyDeploy && colonyDeploy.IsForTraveler(traveler))
                    return;
            }

            var manager = Find.World?.GetComponent<WorldComponent_SpreadManager>();
            if (owner is WorldObject_WD_Outpost outpost)
            {
                Find.WindowStack.Add(new Dialog_OutpostDefenseChoice(
                    traveler, outpost, manager, isSkirmishFollowUp: false, isTrenchIntercept: true));
            }
            else if (owner is Settlement colony)
            {
                Find.WindowStack.Add(new Dialog_ColonyTrenchDefenseChoice(traveler, colony, manager));
            }
        }

        /// <summary>
        /// Prefer live <see cref="WorldObject_Traveler.targetObject"/> tile over a stale pather dest
        /// (e.g. choke retarget left dest pointing at a destroyed settlement).
        /// </summary>
        public static PlanetTile ResolveResumeDest(WorldObject_Traveler traveler)
        {
            if (traveler == null)
                return PlanetTile.Invalid;

            if (TravelerEndpointUtility.IsLiveEndpoint(traveler.targetObject))
                return PlanetSurfaceWorldActions.PlanetTileForWdTravel(traveler.targetObject.Tile, traveler);

            if (traveler.pather != null && traveler.pather.destTile.Valid)
                return traveler.pather.destTile;

            if (traveler.attritionRestDestTile >= 0)
                return PlanetSurfaceWorldActions.PlanetTileForWdTravel(traveler.attritionRestDestTile, traveler);

            return PlanetTile.Invalid;
        }

        /// <summary>
        /// Repath or abort a stranded non-moving traveler. No-op while intentionally stationary.
        /// </summary>
        public static void TryHealStrandedMotion(WorldObject_Traveler traveler)
        {
            if (traveler == null || traveler.Destroyed)
                return;
            if (WorldObject_Traveler.IsShellMission(traveler.mission))
                return;
            if (traveler.pather == null)
                return;
            if (traveler.pather.moving)
                return;
            if (traveler.spawnTick == Find.TickManager.TicksGame)
                return;
            if (IsIntentionallyStationary(traveler))
                return;

            PlanetTile dest = ResolveResumeDest(traveler);
            if (!dest.Valid)
            {
                AbortStranded(traveler);
                return;
            }

            if (traveler.pather.destTile != dest)
                traveler.pather.destTile = dest;

            traveler.pather.StartPath(dest, skipLaunchTravelCache: true);
            if (traveler.Destroyed)
                return;
            if (traveler.pather != null && !traveler.pather.moving && !IsIntentionallyStationary(traveler))
                AbortStranded(traveler);
        }

        private static void AbortStranded(WorldObject_Traveler traveler)
        {
            var manager = Find.World?.GetComponent<WorldComponent_SpreadManager>();
            TravelerEndpointUtility.AbortTraveler(
                traveler,
                "TSA_WD_Log_TravelerAborted_Stranded".Translate(traveler.Label),
                manager);
        }
    }
}
