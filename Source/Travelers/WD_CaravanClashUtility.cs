using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using Verse;
using UnityEngine;

namespace TSA_WorldDomination
{
    /// <summary>
    /// Caravan vs WD traveler map clashes. Long events run synchronously (doAsynchronously false) so
    /// raid/vehicle graphic loads (Vehicle Framework / VVERaid) stay on the main thread.
    /// </summary>
    public static class WD_CaravanClashUtility
    {
        private const int EntryBandWidth = 12;

        private enum CardinalEdge
        {
            West, East, North, South
        }

        public static void StartInterceptionEncounter(Caravan playerCaravan, WorldObject_Traveler traveler)
        {
            if (OdysseyGravshipCaravanClashCompat.ShouldSkipPlayerCaravanClash(playerCaravan))
                return;

            if (WD_MapComponent_CaravanClash.TileHasBusyCaravanClashAmbush(playerCaravan.Tile))
            {
                if (Prefs.DevMode)
                    WDVerbose.Msg($"[TSA WD] Skipping caravan clash: busy Ambush map on tile {playerCaravan.Tile}");
                return;
            }

            if (traveler != null && traveler.mission == TravelerMission.Trader)
            {
                StartTraderCaravanClashEncounter(playerCaravan, traveler);
                return;
            }

            if (traveler != null && WorldObject_Traveler.IsRaidMission(traveler.mission)
                && playerCaravan?.Faction != null
                && Raid_Simulated.TryAbortIfNoLongerHostile(
                    traveler,
                    traveler.originObject,
                    traveler.targetObject,
                    Find.World.GetComponent<WorldComponent_SpreadManager>(),
                    playerCaravan.Faction))
            {
                traveler.Destroy();
                return;
            }

            LongEventHandler.QueueLongEvent(delegate
            {
                if (playerCaravan == null || playerCaravan.Destroyed || traveler == null || traveler.Destroyed)
                    return;

                // Temporary overrun before Ambush map gen (player AT fate is marked when the traveler is stored).
                if (!WorldComponent_WdBridges.IsBridgedWaterTile(playerCaravan.Tile))
                    AtTurretUtility.TryOverrunHostileAtTurret(playerCaravan);

                Map map = GetOrGenerateMapForTile(
                    playerCaravan.Tile,
                    GenStep_WD_BridgeClash.CameFromWorldTile(playerCaravan),
                    GenStep_WD_BridgeClash.CameFromWorldTile(traveler));
                if (map == null)
                {
                    ResumeTravelerAfterFailedClashEncounter(traveler);
                    return;
                }

                if (WorldObject_Traveler.IsRaidMission(traveler.mission)
                    && playerCaravan.Faction != null
                    && Raid_Simulated.TryAbortIfNoLongerHostile(
                        traveler,
                        traveler.originObject,
                        traveler.targetObject,
                        Find.World.GetComponent<WorldComponent_SpreadManager>(),
                        playerCaravan.Faction))
                {
                    traveler.Destroy();
                    return;
                }

                var tracker = GetOrAddClashTracker(map);
                float points = ComputeInterceptionRaidPoints(traveler, map, forceTrench: false);
                LogInterceptionRaidPoints(traveler, map, points, forceTrench: false);

                tracker.InterceptionRaidPending = true;
                try
                {
                    Raid_OnPlayerColony.IsCaravanClashInterception = true;

                    StopBothForEncounter(playerCaravan, traveler);
                    EnterPlayerCaravanForClash(playerCaravan, map, tracker);

                    ExecuteInterceptionRaidIncident(map, traveler, points);
                }
                finally
                {
                    Raid_OnPlayerColony.IsCaravanClashInterception = false;
                    tracker.InterceptionRaidPending = false;
                }

                tracker.StoreAndDestroyTraveler(traveler);

                SendPlayerCaravanClashStartedLetter(map, traveler.Label, traveler.Faction?.Name ?? "");
            }, "GeneratingArea", false, null);
        }

        /// <summary>
        /// Hostile column walks onto a player Camp: raid the existing camp map (no Ambush site).
        /// Caller already validated busy/empty gates; traveler is stored and destroyed like caravan clash.
        /// </summary>
        public static void StartCampClashEncounter(MapParent camp, WorldObject_Traveler traveler)
        {
            if (camp == null || camp.Destroyed || traveler == null || traveler.Destroyed) return;
            if (WD_MapComponent_CaravanClash.TileHasBusyCampClash(camp.Tile))
            {
                if (Prefs.DevMode)
                    WDVerbose.Msg($"[TSA WD] Skipping camp clash: busy Camp clash on tile {camp.Tile}");
                // Caller may already have StopDead(); never leave a live non-moving traveler here.
                ResumeTravelerAfterFailedClashEncounter(traveler);
                return;
            }

            string letterTravelerLabel = traveler.Label;
            string letterFactionName = traveler.Faction?.Name ?? "";

            LongEventHandler.QueueLongEvent(delegate
            {
                if (camp == null || camp.Destroyed || traveler == null || traveler.Destroyed)
                    return;

                if (WorldObject_Traveler.IsRaidMission(traveler.mission)
                    && Raid_Simulated.TryAbortIfNoLongerHostile(
                        traveler,
                        traveler.originObject,
                        traveler.targetObject,
                        Find.World.GetComponent<WorldComponent_SpreadManager>(),
                        Faction.OfPlayerSilentFail))
                {
                    traveler.Destroy();
                    return;
                }

                Map map = camp.Map;
                if (map == null)
                    map = GetOrGenerateMapUtility.GetOrGenerateMap(camp.Tile, Find.World.info.initialMapSize, camp.def);
                if (map == null)
                {
                    ResumeTravelerAfterFailedClashEncounter(traveler);
                    return;
                }

                if (!CampMapHasLivingPlayerPawn(map))
                {
                    ResumeTravelerAfterFailedClashEncounter(traveler);
                    return;
                }

                var tracker = GetOrAddClashTracker(map);
                if (WorldComponent_WdBridges.IsBridgedWaterTile(map.Tile))
                {
                    tracker.IsBridgeClash = true;
                    int playerFrom = GenStep_WD_BridgeClash.CameFromWorldTile(
                        GenStep_WD_BridgeClash.FindPlayerCaravanOnTile(map.Tile));
                    GenStep_WD_BridgeClash.ApplyEncounterApproaches(
                        map,
                        playerFrom,
                        GenStep_WD_BridgeClash.CameFromWorldTile(traveler));
                }

                float points = ComputeInterceptionRaidPoints(traveler, map, forceTrench: false);
                LogInterceptionRaidPoints(traveler, map, points, forceTrench: false);

                traveler.pather?.StopDead();

                tracker.InterceptionRaidPending = true;
                try
                {
                    Raid_OnPlayerColony.IsCaravanClashInterception = true;
                    ExecuteInterceptionRaidIncident(map, traveler, points, "TSA_WD_CampClash_Label".Translate());
                }
                finally
                {
                    Raid_OnPlayerColony.IsCaravanClashInterception = false;
                    tracker.InterceptionRaidPending = false;
                }

                tracker.StoreAndDestroyTraveler(traveler);
                SendPlayerCampClashStartedLetter(map, letterTravelerLabel, letterFactionName);
            }, "GeneratingArea", false, null);
        }

        public static bool CampMapHasLivingPlayerPawn(Map map)
        {
            var spawned = map?.mapPawns?.AllPawnsSpawned;
            if (spawned == null) return false;
            for (int i = 0; i < spawned.Count; i++)
            {
                Pawn p = spawned[i];
                if (p == null || p.Destroyed || p.Dead) continue;
                if (p.Faction != null && p.Faction.IsPlayer)
                    return true;
            }
            return false;
        }

        public static void StartInterceptionEncounterDropPods(
            IReadOnlyList<Pawn> playerPawns,
            WorldObject_Traveler traveler,
            WorldObject origin = null)
            => StartInterceptionEncounterDropPods(playerPawns, traveler, origin, forceTrenchCorridorMap: false);

        /// <summary>
        /// Colony trench walk-over fight: real Encounter biome map with <c>WD_TrenchClash</c> corridor overlay.
        /// Loss/flee respawns the traveler toward its saved destination (colony).
        /// </summary>
        /// <param name="pawnHomes">Per-pawn return target (colony trench with lending outposts); null = all return to <paramref name="origin"/>.</param>
        public static void StartTrenchInterceptionEncounterDropPods(
            IReadOnlyList<Pawn> playerPawns,
            WorldObject_Traveler traveler,
            WorldObject origin = null,
            Dictionary<Pawn, WorldObject> pawnHomes = null)
            => StartInterceptionEncounterDropPods(playerPawns, traveler, origin, forceTrenchCorridorMap: true, pawnHomes);

        public static void StartInterceptionEncounterDropPods(
            IReadOnlyList<Pawn> playerPawns,
            WorldObject_Traveler traveler,
            WorldObject origin,
            bool forceTrenchCorridorMap,
            Dictionary<Pawn, WorldObject> pawnHomes = null)
        {
            if (playerPawns == null || playerPawns.Count == 0 || traveler == null || traveler.Destroyed) return;

            int tileId = traveler.Tile.tileId;
            Map loaded = RapidResponseUtility.MapAtTile(tileId);
            if (loaded != null && !forceTrenchCorridorMap)
            {
                RapidResponseUtility.DropPawnsViaDropPods(playerPawns, loaded);
                WdRrInterceptDropUtility.RegisterOnMap(loaded, origin, playerPawns);
                return;
            }

            if (WD_PathFollower.IsBallisticWorldFlight(traveler))
            {
                WdRrInterceptDropUtility.DumpPawnsAsCaravan(playerPawns, tileId);
                return;
            }

            string letterTravelerLabel = traveler.Label;
            string letterFactionName = traveler.Faction?.Name ?? "";

            LongEventHandler.QueueLongEvent(delegate
            {
                if (traveler == null || traveler.Destroyed)
                {
                    WdRrInterceptDropUtility.ReturnPawnsByHome(origin, playerPawns, pawnHomes, tileId);
                    return;
                }

                int fightTile = traveler.Tile.tileId;
                if (!WorldComponent_WdBridges.IsBridgedWaterTile(fightTile))
                    AtTurretUtility.TryOverrunHostileAtTurretOnTile(fightTile, Faction.OfPlayer, traveler);

                // Bridge polarity: player approach (RR origin / caravan) first; hostile traveler previous as fallback.
                int playerFrom = origin != null && !origin.Destroyed && origin.Tile.Valid
                    ? origin.Tile.tileId
                    : -1;
                int hostileFrom = GenStep_WD_BridgeClash.CameFromWorldTile(traveler);

                Map map = forceTrenchCorridorMap
                    ? GetOrGenerateTrenchClashMap(
                        traveler.Tile,
                        playerFromTile: playerFrom,
                        hostileFromTile: hostileFrom)
                    : GetOrGenerateMapForTile(
                        traveler.Tile,
                        playerFrom,
                        hostileFrom);
                if (map == null)
                {
                    ResumeTravelerAfterFailedClashEncounter(traveler);
                    WdRrInterceptDropUtility.ReturnPawnsByHome(origin, playerPawns, pawnHomes, fightTile);
                    return;
                }
                Faction encounterFaction = traveler.Faction;

                if (WorldObject_Traveler.IsRaidMission(traveler.mission)
                    && Raid_Simulated.TryAbortIfNoLongerHostile(
                        traveler,
                        traveler.originObject,
                        traveler.targetObject,
                        Find.World.GetComponent<WorldComponent_SpreadManager>(),
                        Faction.OfPlayer))
                {
                    traveler.Destroy();
                    WdRrInterceptDropUtility.ReturnPawnsByHome(origin, playerPawns, pawnHomes, fightTile);
                    return;
                }

                var tracker = GetOrAddClashTracker(map);
                if (forceTrenchCorridorMap
                    || map.GetComponent<MapComponent_WdTrenchClashLayout>() != null)
                {
                    var trenchLayout = map.GetComponent<MapComponent_WdTrenchClashLayout>();
                    if (trenchLayout != null)
                        GenStep_WD_TrenchClash.PreferHostileEdgeFromApproach(
                            map, trenchLayout, hostileFrom, playerFromTile: playerFrom);
                    GenStep_WD_TrenchClash.SpawnPawnsSpreadInTrench(playerPawns, map);
                }
                else
                {
                    RapidResponseUtility.DropPawnsViaDropPods(playerPawns, map);
                }
                WdRrInterceptDropUtility.RegisterOnMap(map, origin, playerPawns);
                if (pawnHomes != null)
                {
                    foreach (KeyValuePair<Pawn, WorldObject> kv in pawnHomes)
                        tracker.SetInterceptPawnHome(kv.Key, kv.Value);
                }

                if (traveler.mission == TravelerMission.Trader)
                {
                    bool spawnedTraderForces = WD_TraderCaravanClash.SpawnTraderClashForces(map, traveler);
                    tracker.StoreAndDestroyTraveler(traveler);
                    if (!spawnedTraderForces)
                    {
                        float traderFallbackPoints = ComputeInterceptionRaidPoints(traveler, map, forceTrenchCorridorMap);
                        LogInterceptionRaidPoints(traveler, map, traderFallbackPoints, forceTrenchCorridorMap);
                        tracker.InterceptionRaidPending = true;
                        try
                        {
                            Raid_OnPlayerColony.IsCaravanClashInterception = true;
                            string traderRaidLabel = forceTrenchCorridorMap
                                ? "TSA_WD_ColonyTrenchClash_Label".Translate()
                                : "TSA_WD_Interception_Label".Translate();
                            ExecuteInterceptionRaidIncident(map, encounterFaction, traderFallbackPoints, traderRaidLabel);
                        }
                        finally
                        {
                            Raid_OnPlayerColony.IsCaravanClashInterception = false;
                            tracker.InterceptionRaidPending = false;
                        }
                    }
                }
                else
                {
                    float points = ComputeInterceptionRaidPoints(traveler, map, forceTrenchCorridorMap);
                    LogInterceptionRaidPoints(traveler, map, points, forceTrenchCorridorMap);
                    tracker.StoreAndDestroyTraveler(traveler);
                    tracker.InterceptionRaidPending = true;
                    try
                    {
                        Raid_OnPlayerColony.IsCaravanClashInterception = true;
                        string raidLabel = forceTrenchCorridorMap
                            ? "TSA_WD_ColonyTrenchClash_Label".Translate()
                            : "TSA_WD_Interception_Label".Translate();
                        ExecuteInterceptionRaidIncident(map, encounterFaction, points, raidLabel);
                    }
                    finally
                    {
                        Raid_OnPlayerColony.IsCaravanClashInterception = false;
                        tracker.InterceptionRaidPending = false;
                    }
                }

                if (forceTrenchCorridorMap)
                    SendPlayerColonyTrenchClashStartedLetter(map, letterTravelerLabel, letterFactionName);
                else
                    SendPlayerCaravanClashStartedLetter(map, letterTravelerLabel, letterFactionName);
            }, "GeneratingArea", false, null);
        }

        private static float ComputeInterceptionRaidPoints(WorldObject_Traveler traveler, Map map, bool forceTrench = false)
        {
            WdRaidPointClampScope scope = RaidPointsHelper.ScopeForClashMap(map, forceTrench);
            return RaidPointsHelper.ClampRaidPointsToStorytellerBand(traveler?.travelerStrength ?? 0f, map, scope);
        }

        private static void LogInterceptionRaidPoints(WorldObject_Traveler traveler, Map map, float points, bool forceTrench = false)
        {
            var seth = WorldDominationMod.settings;
            if (seth == null) return;

            float raw = traveler?.travelerStrength ?? 0f;
            WdRaidPointClampScope scope = RaidPointsHelper.ScopeForClashMap(map, forceTrench);

            if (!RaidPointsHelper.IsStorytellerBandClampActive(scope))
            {
                string why = seth.alwaysUseStrengthAsRaidPoints
                    ? "Always use Strength as Raid points is ON: storyteller floor/ceiling are not applied."
                    : $"Clamp for scope {scope} is OFF: using traveler strength as raid points.";
                WDVerbose.Msg(
                    "[TSA WD] Interception raid points:" + "\n"
                    + $"  Scope: {scope}" + "\n"
                    + $"  Traveler strength: {raw:F0}" + "\n"
                    + $"  {why}" + "\n"
                    + $"  Raid points used for incident: {points:F0}");
                return;
            }

            RaidPointsHelper.GetWdRaidPointClampBounds(
                map,
                out Map baselineMap,
                out float baseline,
                out float floor,
                out float ceiling,
                out float minFrac,
                out float maxFrac);

            string baselineWhere = baselineMap != null ? $"map tile {baselineMap.Tile}" : "unknown map";
            if (baselineMap != null && baselineMap != map)
                baselineWhere += $" (WD uses this player-home baseline instead of encounter map tile {map.Tile})";

            string verdict;
            if (raw < floor - 0.01f)
                verdict = "Clamped to floor (traveler strength was below the floor).";
            else if (raw > ceiling + 0.01f)
                verdict = "Clamped to ceiling (traveler strength was above the ceiling).";
            else
                verdict = "No clamping needed. Using traveler strength as raid points.";

            WDVerbose.Msg(
                "[TSA WD] Interception raid points:" + "\n"
                + $"  Scope: {scope}" + "\n"
                + $"  Traveler strength: {raw:F0}" + "\n"
                + $"  Storyteller threat baseline: {baseline:F0} ({baselineWhere})" + "\n"
                + $"  Floor = baseline × {minFrac:0.###} = {floor:F0}" + "\n"
                + $"  Ceiling = baseline × {maxFrac:0.###} = {ceiling:F0}" + "\n"
                + $"  {verdict}" + "\n"
                + $"  Raid points used for incident: {points:F0}");
        }

        private static WD_MapComponent_CaravanClash GetOrAddClashTracker(Map map)
        {
            var tracker = map.GetComponent<WD_MapComponent_CaravanClash>();
            if (tracker == null)
            {
                tracker = new WD_MapComponent_CaravanClash(map);
                map.components.Add(tracker);
            }
            return tracker;
        }

        private static void ExecuteInterceptionRaidIncident(Map map, WorldObject_Traveler traveler, float points)
        {
            ExecuteInterceptionRaidIncident(map, traveler?.Faction, points, "TSA_WD_Interception_Label".Translate());
        }

        private static void ExecuteInterceptionRaidIncident(
            Map map, WorldObject_Traveler traveler, float points, string customLetterLabel)
        {
            ExecuteInterceptionRaidIncident(map, traveler?.Faction, points, customLetterLabel);
        }

        private static void ExecuteInterceptionRaidIncident(Map map, Faction faction, float points)
        {
            ExecuteInterceptionRaidIncident(map, faction, points, "TSA_WD_Interception_Label".Translate());
        }

        private static void ExecuteInterceptionRaidIncident(
            Map map, Faction faction, float points, string customLetterLabel)
        {
            IncidentParms parms = new IncidentParms
            {
                target = map,
                points = points,
                faction = faction,
                raidArrivalMode = PawnsArrivalModeDefOf.EdgeWalkIn,
                raidStrategy = RaidStrategyDefOf.ImmediateAttack,
                silent = true,
                customLetterLabel = customLetterLabel
            };
            WdRaidParmsUtility.ApplyFightToLastRaidParms(parms);

            WdRaidParmsUtility.EnsureFactionCompatibleRaidParms(parms, PawnsArrivalModeDefOf.EdgeWalkIn);
            // Spawn steering only helps edge walk-in; drop arrivals resolve their own centers.
            if (parms.raidArrivalMode == null || parms.raidArrivalMode == PawnsArrivalModeDefOf.EdgeWalkIn)
                TryAssignInterceptionSpawn(map, parms);

            bool incidentOk = IncidentDefOf.RaidEnemy.Worker.TryExecute(parms);
            WdEncounterSpawnCellUtility.EnsureReachableRaidOrManual(
                map,
                faction,
                points,
                parms.raidStrategy,
                parms.customLetterLabel,
                incidentOk);
        }

        private static void StartTraderCaravanClashEncounter(Caravan playerCaravan, WorldObject_Traveler traveler)
        {
            string letterTravelerLabel = traveler?.Label ?? "";
            string letterFactionName = traveler?.Faction?.Name ?? "";

            LongEventHandler.QueueLongEvent(delegate
            {
                if (playerCaravan == null || playerCaravan.Destroyed || traveler == null || traveler.Destroyed)
                    return;

                if (!WorldComponent_WdBridges.IsBridgedWaterTile(playerCaravan.Tile))
                    AtTurretUtility.TryOverrunHostileAtTurret(playerCaravan);

                Map map = GetOrGenerateMapForTile(
                    playerCaravan.Tile,
                    GenStep_WD_BridgeClash.CameFromWorldTile(playerCaravan),
                    GenStep_WD_BridgeClash.CameFromWorldTile(traveler));
                if (map == null)
                {
                    ResumeTravelerAfterFailedClashEncounter(traveler);
                    return;
                }

                var tracker = GetOrAddClashTracker(map);

                StopBothForEncounter(playerCaravan, traveler);
                EnterPlayerCaravanForClash(playerCaravan, map, tracker);
                if (!WD_TraderCaravanClash.SpawnTraderClashForces(map, traveler))
                {
                    float raidPoints = ComputeInterceptionRaidPoints(traveler, map, forceTrench: false);
                    LogInterceptionRaidPoints(traveler, map, raidPoints, forceTrench: false);
                    WDVerbose.Msg("[TSA WD] Trader interception: using RaidEnemy fallback (no trader pawn group for this faction).");
                    tracker.InterceptionRaidPending = true;
                    try
                    {
                        Raid_OnPlayerColony.IsCaravanClashInterception = true;
                        ExecuteInterceptionRaidIncident(map, traveler, raidPoints);
                    }
                    finally
                    {
                        Raid_OnPlayerColony.IsCaravanClashInterception = false;
                        tracker.InterceptionRaidPending = false;
                    }
                }

                tracker.StoreAndDestroyTraveler(traveler);

                SendPlayerCaravanClashStartedLetter(map, letterTravelerLabel, letterFactionName);
            }, "GeneratingArea", false, null);
        }

        private static void SendPlayerCaravanClashStartedLetter(Map map, string travelerLabel, string factionName)
        {
            if (!(WorldDominationMod.settings?.notifyPlayerCaravanClash ?? WorldDominationSettings.DefNotifyPlayerCaravanClash))
                return;
            Find.LetterStack.ReceiveLetter(
                "TSA_WD_Letter_Interception_Label".Translate(),
                "TSA_WD_Letter_Interception_Text".Translate(travelerLabel, factionName),
                LetterDefOf.ThreatBig,
                new GlobalTargetInfo(map.Center, map)
            );
        }

        private static void SendPlayerColonyTrenchClashStartedLetter(Map map, string travelerLabel, string factionName)
        {
            if (!(WorldDominationMod.settings?.notifyPlayerCaravanClash ?? WorldDominationSettings.DefNotifyPlayerCaravanClash))
                return;
            Find.LetterStack.ReceiveLetter(
                "TSA_WD_Letter_ColonyTrenchClash_Label".Translate(),
                "TSA_WD_Letter_ColonyTrenchClash_Text".Translate(travelerLabel, factionName),
                LetterDefOf.ThreatBig,
                new GlobalTargetInfo(map.Center, map)
            );
        }

        private static void SendPlayerCampClashStartedLetter(Map map, string travelerLabel, string factionName)
        {
            if (!(WorldDominationMod.settings?.notifyPlayerCaravanClash ?? WorldDominationSettings.DefNotifyPlayerCaravanClash))
                return;
            Find.LetterStack.ReceiveLetter(
                "TSA_WD_Letter_CampClash_Label".Translate(),
                "TSA_WD_Letter_CampClash_Text".Translate(travelerLabel, factionName),
                LetterDefOf.ThreatBig,
                new GlobalTargetInfo(map.Center, map)
            );
        }

        private static void EnterPlayerCaravanForClash(Caravan playerCaravan, Map map, WD_MapComponent_CaravanClash tracker)
        {
            var trench = map.GetComponent<MapComponent_WdTrenchClashLayout>();
            List<IntVec3> trenchPool = GenStep_WD_TrenchClash.GetPlayerSpawnPool(trench);
            if (trenchPool != null && trenchPool.Count > 0)
            {
                var standable = new List<IntVec3>();
                for (int i = 0; i < trenchPool.Count; i++)
                {
                    IntVec3 c = trenchPool[i];
                    if (c.InBounds(map) && c.Standable(map) && !c.Fogged(map))
                        standable.Add(c);
                }
                if (standable.Count > 0)
                {
                    standable.Shuffle();
                    int idx = 0;
                    CaravanEnterMapUtility.Enter(playerCaravan, map, _ =>
                    {
                        IntVec3 cell = standable[idx % standable.Count];
                        idx++;
                        return cell;
                    });
                    return;
                }
            }

            if (tracker != null && tracker.IsBridgeClash
                && GenStep_WD_BridgeClash.TryFindStandableNear(map, GenStep_WD_BridgeClash.WestSpawnCell(map), out IntVec3 west))
            {
                CaravanEnterMapUtility.Enter(playerCaravan, map, _ => west);
                return;
            }
            CaravanEnterMapUtility.Enter(playerCaravan, map, CaravanEnterMode.Edge);
        }

        private static void TryAssignInterceptionSpawn(Map map, IncidentParms parms)
        {
            IntVec3 preferred = IntVec3.Invalid;

            if (GenStep_WD_TrenchClash.TryGetHostileEdgeSpawn(map, out IntVec3 trenchEdge, out Rot4 trenchRot))
            {
                preferred = trenchEdge;
                parms.spawnRotation = trenchRot;
            }
            else
            {
                var bridgeTracker = map.GetComponent<WD_MapComponent_CaravanClash>();
                if (bridgeTracker != null && bridgeTracker.IsBridgeClash
                    && GenStep_WD_BridgeClash.TryFindStandableNear(map, GenStep_WD_BridgeClash.EastSpawnCell(map), out IntVec3 east))
                {
                    preferred = east;
                    IntVec3 toward = GenStep_WD_BridgeClash.WestSpawnCell(map);
                    parms.spawnRotation = Rot4.FromAngleFlat((toward - east).ToVector3().AngleFlat());
                }
            }

            if (!preferred.IsValid)
            {
                // Prefer opposite-edge band from player centroid; validator may still re-pick.
                var playerCells = new List<IntVec3>();
                WdEncounterSpawnCellUtility.CollectPlayerAnchors(map, playerCells);
                if (playerCells.Count > 0)
                {
                    int sx = 0, sz = 0;
                    for (int i = 0; i < playerCells.Count; i++)
                    {
                        sx += playerCells[i].x;
                        sz += playerCells[i].z;
                    }
                    var centroid = new IntVec3(sx / playerCells.Count, 0, sz / playerCells.Count);
                    CardinalEdge playerEdge = DominantCardinalEdge(centroid, map);
                    CardinalEdge opposite = OppositeCardinal(playerEdge);
                    if (TryFindEntryInBand(map, opposite, EntryBandWidth, out IntVec3 bandCell) && bandCell.IsValid)
                    {
                        preferred = bandCell;
                        parms.spawnRotation = DesiredRotFor(opposite);
                    }
                }
            }

            if (WdEncounterSpawnCellUtility.TryValidateOrRepickHostileSpawn(
                    map, preferred, out IntVec3 cell, out Rot4 rot))
            {
                parms.spawnCenter = cell;
                parms.spawnRotation = rot;
            }
            else if (preferred.IsValid)
            {
                parms.spawnCenter = preferred;
            }
        }

        private static CardinalEdge DominantCardinalEdge(IntVec3 c, Map map)
        {
            var rect = CellRect.WholeMap(map);
            int dW = c.x - rect.minX;
            int dE = rect.maxX - c.x;
            int dS = c.z - rect.minZ;
            int dN = rect.maxZ - c.z;
            int min = Mathf.Min(Mathf.Min(dW, dE), Mathf.Min(dS, dN));
            if (min == dW) return CardinalEdge.West;
            if (min == dE) return CardinalEdge.East;
            if (min == dS) return CardinalEdge.South;
            return CardinalEdge.North;
        }

        private static CardinalEdge OppositeCardinal(CardinalEdge e)
        {
            switch (e)
            {
                case CardinalEdge.West: return CardinalEdge.East;
                case CardinalEdge.East: return CardinalEdge.West;
                case CardinalEdge.North: return CardinalEdge.South;
                default: return CardinalEdge.North;
            }
        }

        private static CellRect CardinalBand(Map map, CardinalEdge edge, int band)
        {
            var rect = CellRect.WholeMap(map);
            if (rect.Area <= 0) return CellRect.Empty;
            int w = Mathf.Clamp(band, 1, Mathf.Max(rect.Width, rect.Height));
            switch (edge)
            {
                case CardinalEdge.West: return new CellRect(rect.minX, rect.minZ, w, rect.Height);
                case CardinalEdge.East: return new CellRect(rect.maxX - (w - 1), rect.minZ, w, rect.Height);
                case CardinalEdge.North: return new CellRect(rect.minX, rect.maxZ - (w - 1), rect.Width, w);
                default: return new CellRect(rect.minX, rect.minZ, rect.Width, w);
            }
        }

        private static bool TryFindEntryInBand(Map map, CardinalEdge edge, int band, out IntVec3 cell)
        {
            cell = IntVec3.Invalid;
            var bandRect = CardinalBand(map, edge, band);
            if (bandRect.Area <= 0) return false;

            var anchors = new List<IntVec3>();
            var reach = new List<IntVec3>();
            WdEncounterSpawnCellUtility.CollectPlayerAnchors(map, anchors);
            WdEncounterSpawnCellUtility.BuildReachAnchors(map, anchors, reach);

            bool InBand(IntVec3 c) =>
                bandRect.Contains(c) && WdEncounterSpawnCellUtility.IsValidHostileSpawn(map, c, reach);
            if (RCellFinder.TryFindRandomPawnEntryCell(out cell, map, 0.35f, true, InBand))
                return true;

            for (int i = 0; i < 240; i++)
            {
                var c = bandRect.RandomCell;
                if (!WdEncounterSpawnCellUtility.IsValidHostileSpawn(map, c, reach)) continue;
                cell = c;
                return true;
            }

            return false;
        }

        private static Rot4 DesiredRotFor(CardinalEdge e)
        {
            switch (e)
            {
                case CardinalEdge.West: return Rot4.East;
                case CardinalEdge.East: return Rot4.West;
                case CardinalEdge.North: return Rot4.South;
                default: return Rot4.North;
            }
        }

        private static MapGeneratorDef ClashMapGeneratorForTile(PlanetTile tile)
        {
            if (WorldComponent_WdBridges.IsBridgedWaterTile(tile))
            {
                MapGeneratorDef bridge = DefDatabase<MapGeneratorDef>.GetNamedSilentFail("WD_BridgeClash");
                if (bridge != null) return bridge;
            }
            return MapGeneratorDefOf.Encounter;
        }

        private static Map GetOrGenerateTrenchClashMap(
            PlanetTile tile,
            int playerFromTile = -1,
            int hostileFromTile = -1)
        {
            if (!tile.Valid) return null;
            if (OdysseyGravshipCaravanClashCompat.TileBlocksPlayerCaravanClash(tile))
                return null;

            MapGeneratorDef genDef = DefDatabase<MapGeneratorDef>.GetNamedSilentFail("WD_TrenchClash")
                ?? MapGeneratorDefOf.Encounter;

            Map existingAmbush = Current.Game.Maps.FirstOrDefault(m => m.Tile == tile && IsTemporaryClashAmbushMap(m));
            if (existingAmbush != null) return existingAmbush;

            WorldObject pending = GenStep_WD_TrenchClash.ResolveDefendingOwner(tile);
            if (pending is WorldObject_WD_Outpost pendingOutpost)
                GenStep_WD_TrenchClash.PushDefendingOutpost(pendingOutpost);
            GenStep_WD_TrenchClash.PushEncounterApproaches(playerFromTile, hostileFromTile);
            Map map;
            try
            {
                MapParent existing = Find.WorldObjects.MapParentAt(tile);
                if (existing != null)
                {
                    if (existing.def != WorldObjectDefOf.Ambush)
                        return null;
                    map = MapGenerator.GenerateMap(Find.World.info.initialMapSize, existing, genDef, null, null);
                }
                else
                {
                    MapParent site = CreateEncounterSite(tile);
                    map = MapGenerator.GenerateMap(Find.World.info.initialMapSize, site, genDef, null, null);
                }
            }
            finally
            {
                GenStep_WD_TrenchClash.ClearDefendingOutpost();
                GenStep_WD_TrenchClash.ClearEncounterApproaches();
            }

            if (map != null && pending != null)
                GenStep_WD_TrenchClash.EnsureTrenchMapTurrets(map, pending);
            return map;
        }

        private static Map FinishClashMap(Map map, PlanetTile tile)
        {
            if (map == null) return null;
            if (WorldComponent_WdBridges.IsBridgedWaterTile(tile))
                GetOrAddClashTracker(map).IsBridgeClash = true;
            return map;
        }

        private static Map GetOrGenerateMapForTile(PlanetTile tile, int playerFromTile = -1, int hostileFromTile = -1)
        {
            if (!tile.Valid) return null;

            // Belt-and-suspenders: never generate/reuse clash maps on colony / landed gravship tiles
            // (even if MapParentAt is unexpectedly null). Ambush sites are excluded from this check.
            if (OdysseyGravshipCaravanClashCompat.TileBlocksPlayerCaravanClash(tile))
            {
                if (Prefs.DevMode)
                    WDVerbose.Msg($"[TSA WD] Aborting caravan clash map gen: tile blocks clash ({tile})");
                return null;
            }

            MapGeneratorDef genDef = ClashMapGeneratorForTile(tile);

            Map Finish(Map generated)
            {
                Map m = FinishClashMap(generated, tile);
                if (m != null && WorldComponent_WdBridges.IsBridgedWaterTile(tile))
                    GenStep_WD_BridgeClash.ApplyEncounterApproaches(m, playerFromTile, hostileFromTile);
                return m;
            }

            // Only reuse temporary Ambush encounter maps — never a player home / gravship landing map.
            Map map = Current.Game.Maps.FirstOrDefault(m => m.Tile == tile && IsTemporaryClashAmbushMap(m));
            if (map != null) return Finish(map);

            MapParent existing = Find.WorldObjects.MapParentAt(tile);
            GenStep_WD_BridgeClash.PushEncounterApproaches(playerFromTile, hostileFromTile);
            try
            {
                if (existing != null)
                {
                    if (existing.def == WorldObjectDefOf.Ambush)
                    {
                        return Finish(
                            MapGenerator.GenerateMap(Find.World.info.initialMapSize, existing, genDef, null, null));
                    }

                    // Non-Ambush MapParent on tile: do not GenerateMap onto it (would risk wiping a home).
                    if (Prefs.DevMode)
                        WDVerbose.Msg($"[TSA WD] Aborting caravan clash map gen: non-Ambush MapParent ({existing.def?.defName}) on tile {tile}");
                    return null;
                }

                MapParent site = CreateEncounterSite(tile);
                return Finish(
                    MapGenerator.GenerateMap(Find.World.info.initialMapSize, site, genDef, null, null));
            }
            finally
            {
                GenStep_WD_BridgeClash.ClearEncounterApproaches();
            }
        }

        private static bool IsTemporaryClashAmbushMap(Map map) =>
            map?.Parent != null && !map.Parent.Destroyed && map.Parent.def == WorldObjectDefOf.Ambush;

        private static MapParent CreateEncounterSite(PlanetTile tile)
        {
            MapParent site = (MapParent)WorldObjectMaker.MakeWorldObject(WorldObjectDefOf.Ambush);
            site.Tile = tile;
            site.SetFaction(null);
            Find.WorldObjects.Add(site);
            return site;
        }

        private static void StopBothForEncounter(Caravan caravan, WorldObject_Traveler traveler)
        {
            traveler?.pather?.StopDead();
            caravan?.pather?.StopDead();
        }

        /// <summary>Encounter map gen failed or was cancelled — resume route instead of leaving a frozen traveler.</summary>
        internal static void ResumeTravelerAfterFailedClashEncounter(WorldObject_Traveler traveler)
        {
            if (traveler == null || traveler.Destroyed) return;
            WD_PathFollower pather = traveler.pather;
            if (pather == null) return;
            if (pather.moving) return;

            PlanetTile dest = TravelerMotionGuard.ResolveResumeDest(traveler);
            if (!dest.Valid)
            {
                TravelerMotionGuard.TryHealStrandedMotion(traveler);
                return;
            }

            if (pather.destTile != dest)
                pather.destTile = dest;
            pather.StartPath(dest, skipLaunchTravelCache: true);
            if (!pather.moving && !traveler.Destroyed
                && !TravelerMotionGuard.IsIntentionallyStationary(traveler))
            {
                var manager = Find.World?.GetComponent<WorldComponent_SpreadManager>();
                TravelerEndpointUtility.AbortTraveler(
                    traveler,
                    "TSA_WD_Log_TravelerAborted_Stranded".Translate(traveler.Label),
                    manager);
            }
        }
    }
}
