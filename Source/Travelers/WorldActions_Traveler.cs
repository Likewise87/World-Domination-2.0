using System;
using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using Verse;
using Verse.AI;
using UnityEngine;

namespace TSA_WorldDomination
{
    public static partial class WorldActions_Traveler
    {


        /// <summary>RR / warehouse ballistic drop pods (higher = slower). Default for settings.</summary>
        public const int DropPodTicksPerMove = 15;



        public static int GetDropPodTicksPerMove()
        {
            float v = WorldDominationMod.settings?.dropPodTicksPerMove ?? DropPodTicksPerMove;
            v = Mathf.Clamp(v, WorldDominationSettings.MinDropPodTicksPerMove, WorldDominationSettings.MaxDropPodTicksPerMove);
            return Mathf.Max(1, Mathf.RoundToInt(v));
        }

        /// <summary>
        /// Walking WD traveler ticks per tile from settings (clamped). Used for spawn TPM and prep/attrition estimates.
        /// </summary>
        public static int GetWalkingTicksPerMove()
        {
            float v = WorldDominationMod.settings?.walkingTravelerTicksPerMove
                ?? WorldDominationSettings.DefWalkingTravelerTicksPerMove;
            v = Mathf.Clamp(
                v,
                WorldDominationSettings.MinWalkingTravelerTicksPerMove,
                WorldDominationSettings.MaxWalkingTravelerTicksPerMove);
            return Mathf.RoundToInt(v);
        }

        /// <summary>
        /// Scout ticks per tile = walking / <see cref="WorldDominationSettings.intelScoutSpeedMult"/>
        /// (Def 1.2× faster). Lower = faster. Stable buff still applies on top for NPC scouts.
        /// </summary>
        public static int GetScoutTicksPerMove()
        {
            float mult = WorldDominationMod.settings?.intelScoutSpeedMult
                ?? WorldDominationSettings.DefIntelScoutSpeedMult;
            mult = Mathf.Clamp(
                mult,
                WorldDominationSettings.MinIntelScoutSpeedMult,
                WorldDominationSettings.MaxIntelScoutSpeedMult);
            return Mathf.Max(60, Mathf.RoundToInt(GetWalkingTicksPerMove() / mult));
        }

        public static bool ValidateMission(WorldObject_Traveler traveler, PlanetTile destTile)
        {
            switch (traveler.mission)
            {
                case TravelerMission.Expansion:
                    int dest = destTile.tileId;
                    var seth = WorldDominationMod.settings;

                    bool isOccupied = false;
                    if (Find.WorldObjects.AnyWorldObjectAt(dest))
                    {
                        foreach (var wo in Find.WorldObjects.ObjectsAt(dest))
                        {
                            if (wo != traveler) { isOccupied = true; break; }
                        }
                    }

                    if (isOccupied) return false;
                    if (!TileFinder.IsValidTileForNewSettlement(dest)) return false;
                    if (Outpost_EstablishmentRequirements.IsTileBlockedByMinDistanceCached(dest)) return false;
                    var spreadMgr = Find.World.GetComponent<WorldComponent_SpreadManager>();
                    if (WorldActions_GrowthExpand.IsTargetSaturated(dest, traveler.Faction, seth, spreadMgr)) return false;
                    return true;

                case TravelerMission.MassRelocation:
                    // Arrival handles blocked→raid / redirect / refound; keep pathing while strength remains.
                    return traveler.travelerStrength > 0.01f && traveler.Faction != null;

                case TravelerMission.DesperationRally:
                    return traveler.travelerStrength > 0.01f && traveler.Faction != null;

                case TravelerMission.TurtleConsolidate:
                    return traveler.travelerStrength > 0.01f && traveler.Faction != null;

                case TravelerMission.Raid:
                case TravelerMission.RaidDropPod:
                case TravelerMission.RaidGravship:
                    if (traveler.isTurretDetour)
                    {
                        if (AtTurretRetaliationUtility.IsFieldStructureTarget(traveler.targetObject) && !traveler.targetObject.Destroyed)
                            return true;
                        // Turret gone mid-route: resume original target instead of aborting the whole raid.
                        return AtTurretRetaliationUtility.TryResumeAfterTurretDetour(traveler);
                    }
                    return TravelerEndpointUtility.IsLiveEndpoint(traveler.targetObject);

                case TravelerMission.RoadBuilding:
                    if (traveler.originObject == null || traveler.originObject.Destroyed) return false;
                    RoadDef plannedRoad = WorldActions_Roads.GetRoadDefForActor(traveler.originObject);
                    if (plannedRoad == null) return true;
                    // Must validate only the edge we just crossed. Allow crossing segments already at the planned
                    // tier so the pather can reuse them toward the next gap (ShouldUpgradeRoad is false there).
                    int prev = traveler.pather.previousTileId;
                    if (prev < 0) return true;
                    return WorldActions_Roads.RoadBuilderMayCrossEdge(prev, traveler.Tile.tileId, traveler.Tile.Layer, plannedRoad);

                case TravelerMission.TrenchBuilding:
                case TravelerMission.TrenchClearing:
                    return traveler.originObject != null && !traveler.originObject.Destroyed;

                case TravelerMission.BridgeBuilding:
                case TravelerMission.BridgeDeconstruct:
                    return traveler.originObject != null && !traveler.originObject.Destroyed;

                case TravelerMission.RoadBlock:
                    return traveler.originObject != null && !traveler.originObject.Destroyed;

                case TravelerMission.SpikeTrap:
                    return traveler.originObject != null && !traveler.originObject.Destroyed;

                case TravelerMission.AtTurret:
                    return traveler.originObject != null && !traveler.originObject.Destroyed;

                case TravelerMission.WatchTower:
                    return traveler.originObject != null && !traveler.originObject.Destroyed;

                case TravelerMission.NpcAtTurret:
                    if (traveler.originObject == null || traveler.originObject.Destroyed) return false;
                    if (traveler.IsAdvancedBuilder)
                        return WorldActions_AdvancedBuildings.IsBuildableTile(destTile.tileId, traveler.originObject as Settlement);
                    return AtTurretUtility.IsEmptyOffRoadTurretSite(destTile.tileId);

                case TravelerMission.NpcFortify:
                    if (traveler.originObject == null || traveler.originObject.Destroyed) return false;
                    // Abort if the destination became a settlement / player colony / outpost tile.
                    return !WorldActions_RoadBlocks.TileHasSettlementOrOutpost(destTile.tileId);

                case TravelerMission.Decontamination:
                    return traveler.originObject != null && !traveler.originObject.Destroyed;

                case TravelerMission.OutpostDelivery:
                    return TravelerEndpointUtility.IsLiveEndpoint(traveler.targetObject)
                        && TravelerEndpointUtility.IsLiveEndpoint(traveler.originObject);
                case TravelerMission.Trader:
                    if (traveler.originObject == null || traveler.originObject.Destroyed ||
                        traveler.targetObject == null || traveler.targetObject.Destroyed)
                        return false;
                    // NPC settlements, player colonies, and player WD outposts are all valid destinations.
                    return true;
                case TravelerMission.OutpostUpgrade:
                    return traveler.targetObject is WorldObject_WD_Outpost targetOutpost && !targetOutpost.Destroyed;
                case TravelerMission.SettlementBuy:
                {
                    if (!(traveler is WorldObject_Traveler_SettlementBuy buyTraveler))
                        return false;
                    return SettlementBuyUtility.IsDealStillValid(buyTraveler);
                }
                case TravelerMission.SettlementGift:
                {
                    if (!(traveler is WorldObject_Traveler_SettlementGift giftTraveler))
                        return false;
                    return SettlementGiftUtility.IsGiftStillValid(giftTraveler);
                }
                case TravelerMission.SettlementBribe:
                case TravelerMission.RaidBribe:
                {
                    if (!(traveler is WorldObject_Traveler_SettlementBribe bribeTraveler))
                        return false;
                    return SettlementBribeUtility.IsBribeStillValid(bribeTraveler);
                }
                case TravelerMission.DiplomacyNegotiate:
                {
                    if (!(traveler is WorldObject_Traveler_DiplomacyNegotiate negotiateTraveler))
                        return false;
                    return DiplomacyNegotiateUtility.IsDealStillValid(negotiateTraveler);
                }
                case TravelerMission.RapidResponseIntercept:
                    if (traveler.targetObject is WorldObject_Traveler rapidTarget)
                        return !rapidTarget.Destroyed;
                    if (traveler.targetObject is Caravan rapidCaravanTarget)
                        return !rapidCaravanTarget.Destroyed && rapidCaravanTarget.Spawned;
                    return false;
                case TravelerMission.RapidResponseDropPod:
                {
                    // Prefer a live world-object target; otherwise land at the path destination tile.
                    if (TravelerEndpointUtility.IsLiveEndpoint(traveler.targetObject))
                        return true;
                    int id = destTile.tileId;
                    if (id < 0 || !Find.WorldGrid.InBounds(id)) return false;
                    return PlanetSurfaceWorldActions.IsPlanetSurfaceTileForWorldActions(destTile);
                }

                case TravelerMission.DebugRaidTransit:
                {
                    int id = destTile.tileId;
                    if (id < 0 || !Find.WorldGrid.InBounds(id)) return false;
                    return PlanetSurfaceWorldActions.IsPlanetSurfaceTileForWorldActions(destTile);
                }

                default:
                    return true;
            }
        }

        public static void ExecuteArrival(WorldObject_Traveler traveler, int previousTileId)
        {
            if (WdPostLoadGuard.ShouldDeferTravelerArrival()
                && (WorldObject_Traveler.IsRaidMission(traveler.mission)
                    || traveler.mission == TravelerMission.MortarStrike
                    || traveler.mission == TravelerMission.AntiAirStrike))
                return;

            if (WorldObject_Traveler.IsRaidMission(traveler.mission)
                && traveler.targetObject is WorldObject_WD_Outpost raidOutpost
                && raidOutpost.BlocksAutoRaidResolution())
                return;

            switch (traveler.mission)
            {
                case TravelerMission.Expansion:
                    ExecuteExpansion(traveler);
                    if (traveler != null && !traveler.Destroyed)
                        traveler.Destroy();
                    break;
                case TravelerMission.MassRelocation:
                    WorldActions_PackUp.ExecuteMassRelocationArrival(traveler);
                    break;
                case TravelerMission.DesperationRally:
                    WorldActions_AssaultRally.ExecuteRallyArrival(traveler);
                    break;
                case TravelerMission.TurtleConsolidate:
                    WorldActions_Turtle.ExecuteTurtleArrival(traveler);
                    break;
                case TravelerMission.Raid:
                case TravelerMission.RaidDropPod:
                case TravelerMission.RaidGravship:
                    var manager = Find.World.GetComponent<WorldComponent_SpreadManager>();

                    traveler.targetRaidDefenseCooldownReservationTick = -1;
                    traveler.playerColonyRaidCooldownReservationTick = -1;

                    // AT turret arrival: open-field clash. Detours resume the original target; primary turret raids refund remnant and end.
                    if (AtTurretRetaliationUtility.TryResolveTurretDetourArrival(traveler, manager))
                        break;

                    // Routes to the new Efficiency/Proportional math. Feature B: a true return means marauding
                    // accepted a new target and re-pathed the traveler; it must not be destroyed here.
                    bool marauding = Raid_Simulated.ExecuteTravelerRaid(traveler, manager);

                    if (!marauding && traveler != null && !traveler.Destroyed)
                    {
                        traveler.Destroy();
                    }
                    break;
                case TravelerMission.RoadBuilding:
                    ExecuteRoadPaving(traveler, previousTileId);
                    if (traveler != null && !traveler.Destroyed)
                    {
                        ColonyWorldBuildRequirements.TryRefundUnappliedConstructionMaterials(traveler);
                        traveler.Destroy();
                    }
                    break;
                case TravelerMission.TrenchBuilding:
                case TravelerMission.TrenchClearing:
                    WorldActions_Trenches.ExecuteTrenchWork(traveler);
                    if (traveler != null && !traveler.Destroyed)
                    {
                        ColonyWorldBuildRequirements.TryRefundUnappliedConstructionMaterials(traveler);
                        traveler.Destroy();
                    }
                    break;
                case TravelerMission.BridgeBuilding:
                    WorldActions_BuildBridge.ExecuteBridgeArrival(traveler);
                    if (traveler != null && !traveler.Destroyed)
                    {
                        ColonyWorldBuildRequirements.TryRefundUnappliedConstructionMaterials(traveler);
                        traveler.Destroy();
                    }
                    break;
                case TravelerMission.BridgeDeconstruct:
                    WorldActions_BuildBridge.ExecuteBridgeDeconstructArrival(traveler);
                    if (traveler != null && !traveler.Destroyed)
                        traveler.Destroy();
                    break;
                case TravelerMission.RoadBlock:
                    WorldActions_RoadBlocks.ExecuteRoadBlockArrival(traveler);
                    if (traveler != null && !traveler.Destroyed)
                    {
                        ColonyWorldBuildRequirements.TryRefundUnappliedConstructionMaterials(traveler);
                        traveler.Destroy();
                    }
                    break;
                case TravelerMission.SpikeTrap:
                    WorldActions_SpikeTraps.ExecuteSpikeTrapArrival(traveler);
                    if (traveler != null && !traveler.Destroyed)
                    {
                        ColonyWorldBuildRequirements.TryRefundUnappliedConstructionMaterials(traveler);
                        traveler.Destroy();
                    }
                    break;
                case TravelerMission.AtTurret:
                    WorldActions_AtTurrets.ExecuteAtTurretArrival(traveler);
                    if (traveler != null && !traveler.Destroyed)
                    {
                        ColonyWorldBuildRequirements.TryRefundUnappliedConstructionMaterials(traveler);
                        traveler.Destroy();
                    }
                    break;
                case TravelerMission.WatchTower:
                    WorldActions_WatchTowers.ExecuteArrival(traveler);
                    if (traveler != null && !traveler.Destroyed)
                    {
                        ColonyWorldBuildRequirements.TryRefundUnappliedConstructionMaterials(traveler);
                        traveler.Destroy();
                    }
                    break;
                case TravelerMission.NpcAtTurret:
                    if (traveler.IsAdvancedBuilder)
                        WorldActions_AdvancedBuildings.ExecuteBuilderArrival(traveler);
                    else
                        WorldActions_NpcFortify.ExecuteNpcAtTurretArrival(traveler);
                    if (traveler != null && !traveler.Destroyed)
                        traveler.Destroy();
                    break;
                case TravelerMission.NpcFortify:
                    WorldActions_NpcFortify.ExecuteFortifyArrival(traveler);
                    if (traveler != null && !traveler.Destroyed)
                        traveler.Destroy();
                    break;
                case TravelerMission.Decontamination:
                    WorldActions_Decontamination.ExecuteDecontaminationArrival(traveler);
                    if (traveler != null && !traveler.Destroyed)
                        traveler.Destroy();
                    break;
                case TravelerMission.OutpostDelivery:
                    if (traveler is WorldObject_Traveler_Outpost_Delivery delivery)
                        ExecuteOutpostDelivery(delivery);
                    if (traveler != null && !traveler.Destroyed)
                        traveler.Destroy();
                    break;
                case TravelerMission.Trader:
                    ExecuteTraderArrival(traveler);
                    if (traveler != null && !traveler.Destroyed)
                        traveler.Destroy();
                    break;
                case TravelerMission.Scout:
                    if (traveler.Faction != null)
                    {
                        WorldActions_Scout.DiscoverSitesInScoutBubble(traveler.Faction, traveler.Tile.tileId, traveler);
                        WorldComponent_SettlementIntel.Get()?.RecordScoutTileSeen(traveler.Faction, traveler.Tile.tileId);
                    }
                    // Continue may Destroy via StartPath fail; re-check before finishing the scout.
                    if (traveler == null || traveler.Destroyed) break;
                    if (WorldActions_Scout.TryContinueScoutMission(traveler))
                        break;
                    if (traveler.Destroyed) break;
                    traveler.isNimbleScout = false;
                    if (WorldActions_PlayerScout.IsLivePlayerScout(traveler))
                        traveler.playerScoutQuietDismiss = true;
                    traveler.Destroy();
                    break;
                case TravelerMission.OutpostUpgrade:
                    if (traveler is WorldObject_Traveler_Outpost_Upgrade upgradeTraveler)
                        ExecuteOutpostUpgradeArrival(upgradeTraveler);
                    if (traveler != null && !traveler.Destroyed)
                        traveler.Destroy();
                    break;
                case TravelerMission.OutpostTypeChange:
                    if (traveler is WorldObject_Traveler_Outpost_TypeChange typeChangeTraveler)
                        ExecuteOutpostTypeChangeArrival(typeChangeTraveler);
                    if (traveler != null && !traveler.Destroyed)
                        traveler.Destroy();
                    break;
                case TravelerMission.SettlementBuy:
                    if (traveler is WorldObject_Traveler_SettlementBuy buyTraveler)
                        ExecuteSettlementBuyArrival(buyTraveler);
                    if (traveler != null && !traveler.Destroyed)
                        traveler.Destroy();
                    break;
                case TravelerMission.SettlementGift:
                    if (traveler is WorldObject_Traveler_SettlementGift giftTraveler)
                        ExecuteSettlementGiftArrival(giftTraveler);
                    if (traveler != null && !traveler.Destroyed)
                        traveler.Destroy();
                    break;
                case TravelerMission.DiplomacyNegotiate:
                    if (traveler is WorldObject_Traveler_DiplomacyNegotiate negotiateTraveler)
                        DiplomacyNegotiateUtility.CompleteArrival(negotiateTraveler);
                    if (traveler != null && !traveler.Destroyed)
                        traveler.Destroy();
                    break;
                case TravelerMission.SettlementBribe:
                    if (traveler is WorldObject_Traveler_SettlementBribe settleBribe)
                        SettlementBribeUtility.ExecuteSettlementBribeArrival(settleBribe);
                    if (traveler != null && !traveler.Destroyed)
                        traveler.Destroy();
                    break;
                case TravelerMission.RaidBribe:
                    bool raidBribeDone = ExecuteRaidBribeArrival(traveler);
                    if (raidBribeDone && traveler != null && !traveler.Destroyed)
                        traveler.Destroy();
                    break;
                case TravelerMission.MortarStrike:
                    ExecuteMortarStrike(traveler);
                    if (traveler != null && !traveler.Destroyed)
                        traveler.Destroy();
                    break;
                case TravelerMission.AntiAirStrike:
                    FinishAntiAirShell(traveler);
                    break;
                case TravelerMission.RapidResponseIntercept:
                    bool rapidResponseDone = ExecuteRapidResponseIntercept(traveler);
                    if (rapidResponseDone && traveler != null && !traveler.Destroyed)
                        traveler.Destroy();
                    break;
                case TravelerMission.RapidResponseDropPod:
                    if (traveler is WorldObject_Traveler_RapidResponseDropPod dropPod)
                        ExecuteRapidResponseDropPodArrival(dropPod);
                    if (traveler != null && !traveler.Destroyed)
                        traveler.Destroy();
                    break;
                case TravelerMission.DebugRaidTransit:
                    // Dev-only pathing test: no raid simulation, no strength refunds (no contributionFactors).
                    if (Prefs.DevMode)
                        Log.Message($"[TSA WD] Debug raid traveler arrived at tile {traveler.Tile.tileId}; despawning.");
                    if (traveler != null && !traveler.Destroyed)
                        traveler.Destroy();
                    break;
            }
        }

        private static bool ExecuteRapidResponseIntercept(WorldObject_Traveler traveler)
        {
            if (traveler == null) return true;
            var manager = Find.World?.GetComponent<WorldComponent_SpreadManager>();

            if (traveler.targetObject is Caravan caravanTarget)
                return ExecuteRapidResponseInterceptVsCaravan(traveler, caravanTarget, manager);

            WorldObject_Traveler target = traveler.targetObject as WorldObject_Traveler;
            if (target == null || target.Destroyed || target.Faction == null || traveler.Faction == null || !WorldActions_Utils.SafeHostileTo(traveler.Faction, target.Faction))
            {
                // Same-tile clash may have already resolved and refunded; just despawn quietly.
                if (traveler.rapidResponseStrengthRefunded)
                {
                    traveler.suppressDestroyedWorldFx = true;
                    return true;
                }
                TravelerEndpointUtility.RefundRapidResponseStrength(traveler, traveler.travelerStrength);
                manager?.AddLog(new SpreadLogEntry(
                    "TSA_WD_Log_RapidResponseAborted".Translate(traveler.originObject?.LabelCap ?? "?"),
                    traveler.originObject,
                    traveler.targetObject)
                { category = SpreadLogCategory.Raid });
                traveler.suppressDestroyedWorldFx = true;
                return true;
            }

            if (target.Tile != traveler.Tile)
            {
                traveler.pather?.StartPath(PlanetSurfaceWorldActions.PlanetTileForWdTravel(target.Tile, traveler));
                return false;
            }

            float defBefore = Mathf.Max(0f, target.travelerStrength);
            if (traveler.travelerStrength <= 0f || defBefore <= 0f)
                return true;

            Faction enemyFaction = target.Faction;
            OpenFieldClashResult clash = OpenFieldClashUtility.ResolveTravelerClash(traveler, target, traveler, manager);
            if (!clash.ok)
                return true;

            bool won = OpenFieldClashUtility.SideWon(clash, traveler);
            float defAfter = target.Destroyed ? 0f : Mathf.Max(0f, target.travelerStrength);
            int captivesTaken = 0;
            if (won)
            {
                captivesTaken = OutpostPrisonerUtility.TryCaptureFromRapidResponseWin(
                    traveler, enemyFaction, defBefore, defAfter);
            }
            WD_Outpost_RapidResponse.TryGrantWinSkillXp(traveler, won);
            float refund = OpenFieldClashUtility.SurvivorStrengthFor(clash, traveler);
            TravelerEndpointUtility.RefundRapidResponseStrength(traveler, refund);
            SendRapidResponseClashLetter(traveler, target, won, defBefore, defAfter, captivesTaken);
            // Survivors despawn after intercept; do not show wipe art when strength returns home.
            if (!traveler.Destroyed && refund > 0.01f)
                traveler.suppressDestroyedWorldFx = true;
            return true;
        }

        /// <summary>
        /// Feature C (real-caravan ambush/RR): the actual combat is already resolved by the tile-exit landing hook
        /// (<see cref="WD_SameTileTravelerClash.AfterTravelerLanded_TravelerVsCaravan"/>), which runs unconditionally
        /// before mission dispatch on every hop this interceptor lands. This only handles the fallback where the
        /// caravan moved away between the landing check and mission dispatch, or is no longer a valid target.
        /// </summary>
        private static bool ExecuteRapidResponseInterceptVsCaravan(WorldObject_Traveler traveler, Caravan target, WorldComponent_SpreadManager manager)
        {
            if (target == null || target.Destroyed || !target.Spawned || target.Faction == null
                || traveler.Faction == null || !WorldActions_Utils.SafeHostileTo(traveler.Faction, target.Faction))
            {
                if (traveler.rapidResponseStrengthRefunded)
                {
                    traveler.suppressDestroyedWorldFx = true;
                    return true;
                }
                TravelerEndpointUtility.RefundRapidResponseStrength(traveler, traveler.travelerStrength);
                manager?.AddLog(new SpreadLogEntry(
                    "TSA_WD_Log_RapidResponseAborted".Translate(traveler.originObject?.LabelCap ?? "?"),
                    traveler.originObject,
                    traveler.targetObject)
                { category = SpreadLogCategory.Raid });
                traveler.suppressDestroyedWorldFx = true;
                return true;
            }

            if (target.Tile == traveler.Tile)
            {
                // The landing hook already handled (or is about to handle, from the same tile-exit block) the
                // actual interception encounter for a hostile caravan on this tile; do not destroy this traveler
                // out from under a queued encounter.
                return false;
            }

            traveler.RefreshRapidResponseInterceptPath(true);
            return false;
        }

        /// <summary>Resolve an RR intercept that is already on the target's tile (waiting / chase catch-up) without requiring a path arrival.</summary>
        public static void TryCompleteRapidResponseSameTile(WorldObject_Traveler traveler)
        {
            if (traveler == null || traveler.Destroyed) return;
            if (traveler.mission != TravelerMission.RapidResponseIntercept) return;
            if (!(traveler.targetObject is WorldObject_Traveler target) || target.Destroyed) return;
            if (target.Tile != traveler.Tile) return;

            if (ExecuteRapidResponseIntercept(traveler) && traveler != null && !traveler.Destroyed)
                traveler.Destroy();
        }

        /// <summary>Deliver a raid bribe when already on the raid's tile (waiting lead intercept / catch-up).</summary>
        public static void TryCompleteRaidBribeSameTile(WorldObject_Traveler traveler)
        {
            if (traveler == null || traveler.Destroyed) return;
            if (traveler.mission != TravelerMission.RaidBribe) return;
            if (!(traveler.targetObject is WorldObject_Traveler target) || target.Destroyed) return;
            if (target.Tile != traveler.Tile) return;

            if (ExecuteRaidBribeArrival(traveler) && traveler != null && !traveler.Destroyed)
                traveler.Destroy();
        }

        private static bool ExecuteRaidBribeArrival(WorldObject_Traveler traveler)
        {
            if (!(traveler is WorldObject_Traveler_SettlementBribe bribe))
                return true;

            if (!SettlementBribeUtility.IsBribeStillValid(bribe, out var failReason))
            {
                SettlementBribeUtility.RefundPayment(bribe, failReason);
                return true;
            }

            var target = bribe.targetObject as WorldObject_Traveler;
            if (target == null || target.Destroyed)
            {
                SettlementBribeUtility.RefundPayment(bribe, SettlementBribeUtility.BribeFailReason.TargetGone);
                return true;
            }

            if (target.Tile != bribe.Tile)
            {
                bribe.RefreshRapidResponseInterceptPath(true);
                return false;
            }

            SettlementBribeUtility.ExecuteRaidBribeArrival(bribe);
            return true;
        }

        /// <summary>Auto-resolve hostile travelers with World Raids open-field math. <paramref name="incoming"/> is the initiator for role fallback.</summary>
        public static OpenFieldClashResult ResolveTravelerClashByRaidMath(
            WorldObject_Traveler a,
            WorldObject_Traveler b,
            WorldObject_Traveler incoming,
            WorldComponent_SpreadManager manager)
            => OpenFieldClashUtility.ResolveTravelerClash(a, b, incoming, manager);

        /// <summary>Legacy name â€” routes to raid-math resolve with <paramref name="attacker"/> as incoming for role fallback.</summary>
        public static void ResolveTravelerClashBySubtraction(
            WorldObject_Traveler attacker,
            WorldObject_Traveler defender,
            WorldComponent_SpreadManager manager)
            => ResolveTravelerClashByRaidMath(attacker, defender, attacker, manager);

        /// <summary>Stamp origin settlement when a Trader or Expansion caravan is killed by interception (not ordinary arrival).</summary>
        internal static void StampOriginInterceptedIfApplicable(WorldObject_Traveler destroyed)
        {
            if (destroyed == null) return;
            var senderComp = destroyed.originObject?.GetComponent<CompViralSpread>();
            if (senderComp == null) return;
            if (destroyed.mission == TravelerMission.Trader)
                senderComp.MarkCaravanIntercepted();
            else if (destroyed.mission == TravelerMission.Expansion)
                senderComp.MarkExpansionIntercepted();
        }

        /// <summary>
        /// NPC WD traveler that destroys a trader: origin settlement gets the receiver trade reward (strength + possible tier-up).
        /// </summary>
        internal static void TryAwardTraderInterceptLoot(WorldObject_Traveler winner, WorldObject_Traveler loser)
        {
            if (winner == null || loser == null) return;
            if (loser.mission != TravelerMission.Trader) return;
            if (winner.Faction == null || winner.Faction.IsPlayer) return;

            WorldObject origin = winner.originObject;
            CompViralSpread originComp = origin?.GetComponent<CompViralSpread>();
            if (originComp == null) return;

            var seth = WorldDominationMod.settings;
            if (seth == null) return;

            TraderArrivalRewardResult outcome = originComp.ApplyTraderArrivalReward(
                seth.traderCaravanReceiverRewardStrength,
                seth.traderTierUpgradeChanceT1ToT2,
                seth.traderTierUpgradeChanceT2ToT3,
                seth.traderTierUpgradeChanceT3ToT4,
                seth.traderInfraChanceT1,
                seth.traderInfraChanceT2,
                seth.traderInfraChanceT3);

            var manager = Find.World?.GetComponent<WorldComponent_SpreadManager>();
            if (manager == null) return;

            manager.AddLog(new SpreadLogEntry(
                "TSA_WD_Log_TraderTrade_HeaderIntercept".Translate(
                    origin?.LabelCap ?? "?",
                    loser.LabelCap),
                origin,
                loser)
            { category = SpreadLogCategory.Trade });
            LogTraderTradeParty(
                manager,
                "TSA_WD_Log_TraderTrade_RoleInterceptor".Translate(origin?.LabelCap ?? "?"),
                outcome,
                origin,
                loser);
        }

        private static void SendRapidResponseClashLetter(
            WorldObject_Traveler response,
            WorldObject_Traveler target,
            bool won,
            float targetStrengthBefore,
            float targetStrengthAfter,
            int captivesTaken = 0)
        {
            SendRapidResponseClashLetter(
                response,
                target?.LabelCap ?? "?",
                won,
                targetStrengthBefore,
                targetStrengthAfter,
                captivesTaken,
                WdPlayerIntel.LookTargetsOrNull(
                    target != null && !target.Destroyed ? target : null,
                    response?.originObject));
        }

        internal static void SendRapidResponseClashLetter(
            WorldObject_Traveler response,
            string targetLabel,
            bool won,
            float targetStrengthBefore,
            float targetStrengthAfter,
            int captivesTaken,
            LookTargets look)
        {
            if (!ShouldNotifyPlayerRapidResponseClash(response))
                return;

            WorldObject origin = response?.originObject;
            string originLabel = origin?.LabelCap ?? "?";
            Find.LetterStack.ReceiveLetter(
                won ? "TSA_WD_Letter_RapidResponseClashWon_Label".Translate() : "TSA_WD_Letter_RapidResponseClashLost_Label".Translate(),
                won
                    ? FormatRapidResponseClashWonText(originLabel, targetLabel, captivesTaken)
                    : FormatRapidResponseClashLostText(originLabel, targetLabel, targetStrengthBefore, targetStrengthAfter),
                won ? LetterDefOf.PositiveEvent : LetterDefOf.NegativeEvent,
                look);
        }

        /// <summary>
        /// Player-facing Rapid Response clash letters only: real Rapid Response outpost owned by the player.
        /// NPC settlement intercepts (and any other RapidResponseIntercept origins) stay silent.
        /// </summary>
        internal static bool ShouldNotifyPlayerRapidResponseClash(WorldObject_Traveler response)
        {
            if (!(WorldDominationMod.settings?.notifyRapidResponseCaravanClash ?? WorldDominationSettings.DefNotifyRapidResponseCaravanClash))
                return false;
            if (response == null) return false;
            if (!(response.originObject is WorldObject_WD_Outpost outpost) || !outpost.IsRapidResponseOutpost)
                return false;
            if (outpost.Faction?.IsPlayer != true && response.Faction?.IsPlayer != true)
                return false;
            return true;
        }

        internal static TaggedString FormatRapidResponseClashWonText(
            string originLabel,
            string targetLabel,
            int captivesTaken)
        {
            TaggedString text = "TSA_WD_Letter_RapidResponseClashWon_Text".Translate(originLabel, targetLabel);
            if (captivesTaken > 0)
                text += "\n\n" + "TSA_WD_Letter_OutpostDefended_Captives".Translate(captivesTaken.ToString());
            return text;
        }

        internal static TaggedString FormatRapidResponseClashLostText(
            string originLabel,
            string targetLabel,
            float targetStrengthBefore,
            float targetStrengthAfter)
        {
            int before = Mathf.RoundToInt(Mathf.Max(0f, targetStrengthBefore));
            int after = Mathf.RoundToInt(Mathf.Max(0f, targetStrengthAfter));
            return "TSA_WD_Letter_RapidResponseClashLost_Text".Translate(
                originLabel.Named("OUTPOST"),
                targetLabel.Named("TARGET"),
                before.Named("BEFORE"),
                after.Named("AFTER"));
        }


        /// <summary>
        /// Dispatches a Rapid-Response-style interceptor. <paramref name="origin"/> is any live <see cref="WorldObject"/>
        /// with a <see cref="CompViralSpread"/> (player outpost or, since Feature C, a plain NPC settlement).
        /// <paramref name="target"/> is either a WD <see cref="WorldObject_Traveler"/> (trader/gift/bribe/raid) or a
        /// real vanilla <see cref="Caravan"/> — the caravan case relies on <see cref="WD_SameTileTravelerClash.AfterTravelerLanded_TravelerVsCaravan"/>,
        /// already fired unconditionally at every tile-exit, to resolve the actual encounter once this interceptor lands on the caravan's tile.
        /// </summary>
        public static WorldObject_Traveler SpawnRapidResponseInterceptTraveler(WorldObject origin, WorldObject target, float strength)
        {
            if (origin == null || target == null || target.Destroyed) return null;
            if (!(target is WorldObject_Traveler) && !(target is Caravan)) return null;
            var def = DefDatabase<WorldObjectDef>.GetNamedSilentFail("TSA_WD_Traveler_RapidResponseIntercept");
            if (def == null)
            {
                Log.Error("[TSA World Domination] Missing WorldObjectDef TSA_WD_Traveler_RapidResponseIntercept.");
                return null;
            }

            var traveler = (WorldObject_Traveler)WorldObjectMaker.MakeWorldObject(def);
            traveler.Tile = origin.Tile;
            traveler.SetFaction(origin.Faction);
            traveler.originObject = origin;
            traveler.targetObject = target;
            traveler.mission = TravelerMission.RapidResponseIntercept;
            traveler.ticksPerMove = RapidResponseUtility.GetTicksPerMove();
            traveler.travelerStrength = Mathf.Max(0f, strength);
            traveler.initialStrength = traveler.travelerStrength;
            traveler.contributionFactors[origin] = 1f;
            Find.WorldObjects.Add(traveler);
            traveler.RefreshRapidResponseInterceptPath(true);
            return traveler;
        }

        /// <summary>Ballistic RR drop-pod traveler carrying real pawns (warehouse drop-pod speed, RR caravan icon).</summary>
        public static WorldObject_Traveler_RapidResponseDropPod SpawnRapidResponseDropPodTraveler(
            WorldObject_WD_Outpost origin,
            WorldObject target,
            List<Pawn> pawns)
        {
            if (origin == null || target == null || target.Destroyed || pawns == null || pawns.Count == 0)
                return null;
            return SpawnPlayerPawnDropPodTraveler(origin, target.Tile.tileId, pawns, target);
        }

        /// <summary>Ballistic RR drop-pod to a destination tile. Optional <paramref name="target"/> enables special arrival (clash, colony map, outpost join).</summary>
        public static WorldObject_Traveler_RapidResponseDropPod SpawnRapidResponseDropPodTraveler(
            WorldObject_WD_Outpost origin,
            int destTileId,
            List<Pawn> pawns,
            WorldObject target = null)
            => SpawnPlayerPawnDropPodTraveler(origin, destTileId, pawns, target);

        /// <summary>
        /// Player pawn drop-pod from an outpost or colony <paramref name="origin"/>.
        /// Uses the RapidResponseDropPod world object / arrival path.
        /// </summary>
        public static WorldObject_Traveler_RapidResponseDropPod SpawnPlayerPawnDropPodTraveler(
            WorldObject origin,
            int destTileId,
            List<Pawn> pawns,
            WorldObject target = null,
            List<ThingDefCountClass> deliveryItems = null,
            WorldObjectDef establishOutpostDef = null)
        {
            if (origin == null || origin.Destroyed || pawns == null || pawns.Count == 0)
                return null;
            if (destTileId < 0 || !Find.WorldGrid.InBounds(destTileId))
                return null;
            var def = DefDatabase<WorldObjectDef>.GetNamedSilentFail("TSA_WD_Traveler_RapidResponseDropPod");
            if (def == null)
            {
                Log.Error("[TSA World Domination] Missing WorldObjectDef TSA_WD_Traveler_RapidResponseDropPod.");
                return null;
            }

            var traveler = (WorldObject_Traveler_RapidResponseDropPod)WorldObjectMaker.MakeWorldObject(def);
            traveler.Tile = origin.Tile;
            traveler.SetFaction(origin.Faction ?? Faction.OfPlayer);
            traveler.originObject = origin;
            traveler.targetObject = TravelerEndpointUtility.IsLiveEndpoint(target) ? target : null;
            traveler.mission = TravelerMission.RapidResponseDropPod;
            traveler.ticksPerMove = GetDropPodTicksPerMove();
            traveler.travelerStrength = pawns.Count;
            traveler.initialStrength = pawns.Count;
            traveler.carriedPawns = new List<Pawn>(pawns);
            traveler.unescortedFireAndForget = !PlayerPawnTransferUtility.PawnListHasFreeEscort(pawns);
            if (deliveryItems != null && deliveryItems.Count > 0)
                traveler.deliveryItems = new List<ThingDefCountClass>(deliveryItems);
            traveler.establishOutpostDef = establishOutpostDef;
            Find.WorldObjects.Add(traveler);
            traveler.pather.StartPath(PlanetSurfaceWorldActions.PlanetTileForWdTravel(destTileId, origin));
            AntiAirFireUtils.WakeAllForDropPod(traveler);
            return traveler;
        }

        public static WorldObject_Traveler_RapidResponseDropPod SpawnPlayerPawnDropPodTraveler(
            WorldObject origin,
            WorldObject target,
            List<Pawn> pawns)
        {
            if (origin == null || target == null || target.Destroyed)
                return null;
            return SpawnPlayerPawnDropPodTraveler(origin, target.Tile.tileId, pawns, target);
        }

        private static void ExecuteRapidResponseDropPodArrival(WorldObject_Traveler_RapidResponseDropPod traveler)
        {
            if (traveler == null) return;
            List<Pawn> removed = traveler.TakeCarriedPawns();
            if (removed == null || removed.Count == 0) return;

            if (traveler.establishOutpostDef != null)
            {
                ExecuteEstablishDropPodArrival(traveler, removed);
                return;
            }

            WorldObject target = traveler.targetObject;
            WorldObject originWo = traveler.originObject;
            int landTile = traveler.Tile.tileId;
            bool unescorted = traveler.unescortedFireAndForget;

            void ReturnHome()
            {
                WdRrInterceptDropUtility.ReturnPawnsToOrigin(originWo, removed, landTile, unescorted);
            }

            void DropOnMap(Map map, bool interceptTag)
            {
                if (target is Caravan targetCaravan && !targetCaravan.Destroyed)
                    CaravanEnterMapUtility.Enter(targetCaravan, map, CaravanEnterMode.Edge);
                RapidResponseUtility.DropPawnsViaDropPods(removed, map);
                if (interceptTag && !unescorted)
                    WdRrInterceptDropUtility.RegisterOnMap(map, originWo, removed);
                string label = map.Parent?.LabelCap ?? ("#" + landTile);
                Messages.Message(
                    "TSA_WD_RapidResponse_DropPodsArrived".Translate(removed.Count.ToString(), label),
                    MessageTypeDefOf.NeutralEvent,
                    false);
            }

            // 1. Destination is a player outpost: extras of that outpost (no intercept tag).
            if (target is WorldObject_WD_Outpost destOutpost && destOutpost.Faction == Faction.OfPlayer
                && !destOutpost.Destroyed)
            {
                // Prefer a defense map on the traveler's current tile (trench arm), else hub/first.
                Map defenseMap = WD_MapComponent_OutpostDefense.FindActiveMapOnTile(destOutpost, traveler.Tile.tileId)
                    ?? WD_MapComponent_OutpostDefense.FindActiveMapFor(destOutpost);
                if (defenseMap != null)
                {
                    DropOnMap(defenseMap, interceptTag: false);
                    return;
                }
                if (destOutpost.ManualDefenseActive)
                {
                    if (unescorted)
                    {
                        WdRrInterceptDropUtility.DisposeUnescortedDropPodCargo(removed);
                        return;
                    }
                    WdRrInterceptDropUtility.DumpPawnsAsCaravan(removed, destOutpost.Tile.tileId);
                    Messages.Message("TSA_WD_OutpostDefense_FrozenDuringManualDefense".Translate(), MessageTypeDefOf.RejectInput, false);
                    return;
                }
                int added = 0;
                var failed = new List<Pawn>();
                var refuseDump = new List<Pawn>();
                for (int i = 0; i < removed.Count; i++)
                {
                    Pawn pawn = removed[i];
                    if (pawn == null || pawn.Destroyed || pawn.Dead) continue;
                    // Transfer keeps GuestStatus.Prisoner; re-capture like land/transporters (do not AddPawn → Occupants).
                    if (destOutpost.TryHandleArrivingPrisoner(pawn, null))
                    {
                        if (destOutpost.Prisoners.Contains(pawn))
                            added++;
                        else
                            refuseDump.Add(pawn);
                        continue;
                    }
                    if (destOutpost.AddPawn(pawn, null!))
                        added++;
                    else if (!unescorted && originWo is WorldObject_WD_Outpost originLive && !originLive.Destroyed)
                    {
                        if (originLive.TryHandleArrivingPrisoner(pawn, null)
                            && originLive.Prisoners.Contains(pawn))
                            added++;
                        else if (!pawn.IsPrisonerOfColony && originLive.AddPawn(pawn, null!))
                            added++;
                        else
                            failed.Add(pawn);
                    }
                    else
                        failed.Add(pawn);
                }
                if (refuseDump.Count > 0)
                {
                    if (unescorted)
                        WdRrInterceptDropUtility.DisposeUnescortedDropPodCargo(refuseDump);
                    else
                        WdRrInterceptDropUtility.DumpPawnsAsCaravan(refuseDump, destOutpost.Tile.tileId);
                }
                if (failed.Count > 0)
                    WdRrInterceptDropUtility.DisposeUnescortedDropPodCargo(failed);
                Messages.Message("TSA_WD_RapidResponse_DropPodsArrived".Translate(added.ToString(), destOutpost.LabelCap), MessageTypeDefOf.NeutralEvent, false);
                return;
            }

            // 1b. Live player colony map parent as target.
            if (target is MapParent destColony
                && !(destColony is WorldObject_WD_Outpost)
                && destColony.Faction == Faction.OfPlayer
                && !destColony.Destroyed
                && destColony.HasMap)
            {
                DropOnMap(destColony.Map, interceptTag: false);
                return;
            }

            // Unescorted fire-and-forget: intended player holding is gone — free/lose cargo; no player caravan.
            if (unescorted)
            {
                WdRrInterceptDropUtility.DisposeUnescortedDropPodCargo(removed);
                return;
            }

            // 2. Any loaded map on the land tile (defense, clash, camp, colony).
            Map loaded = RapidResponseUtility.MapAtTile(landTile);
            if (loaded == null && target != null && !target.Destroyed)
                loaded = RapidResponseUtility.MapAtTile(target.Tile.tileId);
            if (loaded != null)
            {
                bool intercept = target is WorldObject_Traveler;
                DropOnMap(loaded, intercept);
                return;
            }

            // 3. No map, ballistic target: land as caravan, leave the enemy flying.
            if (target is WorldObject_Traveler ballistic
                && WD_PathFollower.IsBallisticWorldFlight(ballistic))
            {
                WdRrInterceptDropUtility.DumpPawnsAsCaravan(removed, landTile);
                Messages.Message(
                    "TSA_WD_RapidResponse_DropPodsArrived".Translate(removed.Count.ToString(), "#" + landTile),
                    MessageTypeDefOf.NeutralEvent,
                    false);
                return;
            }

            // 4. Walking traveler, no map: start a clash.
            if (target is WorldObject_Traveler hostileTraveler && TravelerEndpointUtility.IsLiveEndpoint(hostileTraveler))
            {
                WD_CaravanClashUtility.StartInterceptionEncounterDropPods(removed, hostileTraveler, originWo);
                return;
            }

            if (landTile < 0 || !Find.WorldGrid.InBounds(landTile))
            {
                ReturnHome();
                Messages.Message("TSA_WD_RapidResponse_DropPodsAborted".Translate(), MessageTypeDefOf.RejectInput, false);
                return;
            }

            Faction faction = traveler.Faction ?? Faction.OfPlayer;
            Caravan caravan = CaravanMaker.MakeCaravan(removed, faction, landTile, true);
            string destLabel = caravan != null ? caravan.LabelCap : ("#" + landTile);
            Messages.Message("TSA_WD_RapidResponse_DropPodsArrived".Translate(removed.Count.ToString(), destLabel), MessageTypeDefOf.NeutralEvent, false);
        }

        private static void ExecuteEstablishDropPodArrival(WorldObject_Traveler_RapidResponseDropPod traveler, List<Pawn> removed)
        {
            WorldObjectDef outpostDef = traveler.establishOutpostDef;
            traveler.establishOutpostDef = null;
            int landTile = traveler.Tile.tileId;
            var goods = MaterializeDeliveryItems(traveler.deliveryItems);
            if (traveler.deliveryItems != null)
                traveler.deliveryItems.Clear();

            Faction fac = traveler.Faction ?? Faction.OfPlayer;
            if (outpostDef == null || landTile < 0 || !Find.WorldGrid.InBounds(landTile))
            {
                Caravan orphan = CaravanMaker.MakeCaravan(removed, fac, Mathf.Max(0, landTile), true);
                for (int i = 0; i < goods.Count; i++)
                    if (goods[i] != null && !goods[i].Destroyed && orphan != null)
                        orphan.AddPawnOrItem(goods[i], false);
                Messages.Message(
                    "TSA_WD_RemoteEstablish_Failed".Translate(outpostDef?.LabelCap ?? ""),
                    orphan,
                    MessageTypeDefOf.RejectInput,
                    false);
                return;
            }

            Caravan establishCaravan = CaravanMaker.MakeCaravan(removed, fac, landTile, true);
            if (establishCaravan == null || establishCaravan.Destroyed)
            {
                for (int i = 0; i < goods.Count; i++)
                    if (goods[i] != null && !goods[i].Destroyed)
                        goods[i].Destroy(DestroyMode.Vanish);
                Messages.Message(
                    "TSA_WD_RemoteEstablish_Failed".Translate(outpostDef.LabelCap),
                    MessageTypeDefOf.RejectInput,
                    false);
                return;
            }
            for (int i = 0; i < goods.Count; i++)
            {
                Thing t = goods[i];
                if (t == null || t.Destroyed) continue;
                establishCaravan.AddPawnOrItem(t, false);
            }

            // Fresh caravan from drop-pod land: skip fully-stopped gate (stale MovingNow / Destination).
            string reason = null;
            if (!Outpost_EstablishmentRequirements.CanEstablishAt(
                    landTile, outpostDef, establishCaravan, out reason, requireFullyStopped: false)
                || !CaravanArrivalAction_EstablishWdOutpost.TryFinalizeFromCaravan(establishCaravan, landTile, outpostDef))
            {
                Messages.Message(
                    "TSA_WD_RemoteEstablish_Failed".Translate(reason ?? outpostDef.LabelCap),
                    establishCaravan,
                    MessageTypeDefOf.RejectInput,
                    false);
            }
        }

        private static List<Thing> MaterializeDeliveryItems(List<ThingDefCountClass> items)
        {
            var list = new List<Thing>();
            if (items == null) return list;
            for (int i = 0; i < items.Count; i++)
            {
                ThingDefCountClass tc = items[i];
                if (tc?.thingDef == null || tc.count <= 0) continue;
                int remaining = tc.count;
                while (remaining > 0)
                {
                    int chunk = GetDeliveryChunkSize(tc.thingDef, remaining);
                    if (chunk <= 0) break;
                    remaining -= chunk;
                    Thing t = MakeDeliveryThing(tc.thingDef, chunk, tc.stuff, tc.quality);
                    if (t == null) continue;
                    WdStockExtrasTable.ApplyVisualsToThing(t, tc);
                    list.Add(t);
                }
            }
            return list;
        }

        private static void ExecuteOutpostUpgradeArrival(WorldObject_Traveler_Outpost_Upgrade traveler)
        {
            if (!(traveler.targetObject is WorldObject_WD_Outpost outpost)) return;
            traveler.upgradeResolved = true;
            IReadOnlyList<PendingOutpostUpgradeEntry> cargo = traveler.UpgradeCargo;
            int applied = 0;
            for (int i = 0; i < cargo.Count; i++)
            {
                PendingOutpostUpgradeEntry e = cargo[i];
                if (e == null || string.IsNullOrEmpty(e.defName)) continue;
                if (outpost.ApplyPendingUpgradeMatching(e.defName, e.level))
                    applied++;
            }
            var manager = Find.World.GetComponent<WorldComponent_SpreadManager>();
            string upgradeLabel = traveler.FormatCargoLabels();
            if (applied > 0)
            {
                if (cargo.Count <= 1)
                {
                    int level = cargo.Count > 0 && cargo[0] != null ? cargo[0].level : traveler.upgradeLevel;
                    manager?.AddLog(new SpreadLogEntry(
                        "TSA_WD_Log_OutpostUpgradeApplied".Translate(outpost.LabelCap, upgradeLabel, level.ToString()),
                        traveler.originObject, outpost));
                }
                else
                {
                    manager?.AddLog(new SpreadLogEntry(
                        "TSA_WD_Log_OutpostUpgradeBatchApplied".Translate(outpost.LabelCap, applied.ToString(), upgradeLabel),
                        traveler.originObject, outpost));
                }
            }
            else
            {
                manager?.AddLog(new SpreadLogEntry(
                    "TSA_WD_Log_OutpostUpgradeApplyFailed".Translate(outpost.LabelCap),
                    traveler.originObject, outpost));
            }
        }

        private static void ExecuteOutpostTypeChangeArrival(WorldObject_Traveler_Outpost_TypeChange traveler)
        {
            traveler.typeChangeResolved = true;
            if (!(traveler.targetObject is WorldObject_WD_Outpost outpost) || outpost.Destroyed)
                return;
            WorldObjectDef newDef = DefDatabase<WorldObjectDef>.GetNamedSilentFail(traveler.typeChangeDefName)
                ?? DefDatabase<WorldObjectDef>.GetNamedSilentFail(outpost.PendingTypeChangeDefName);
            if (newDef == null)
            {
                outpost.ClearPendingTypeChange();
                return;
            }
            if (!OutpostTypeChangeUtility.Apply(outpost, newDef, traveler, out string reason))
            {
                outpost.ClearPendingTypeChange();
                if (traveler.Faction == Faction.OfPlayer)
                    Messages.Message(reason ?? "TSA_WD_TypeChange_ApplyFailed".Translate(), outpost, MessageTypeDefOf.NegativeEvent);
            }
        }

        /// <param name="origin">Visual dispatch origin (colony or warehouse). Symbolic traveler carries no cargo.</param>
        public static bool SpawnOutpostTypeChangeTraveler(WorldObject_WD_Outpost outpost, WorldObject origin, string typeChangeDefName)
        {
            if (outpost == null || origin == null || string.IsNullOrEmpty(typeChangeDefName)) return false;
            if (ReferenceEquals(outpost, origin) || outpost.Tile == origin.Tile) return false;
            var def = DefDatabase<WorldObjectDef>.GetNamedSilentFail("TSA_WD_Traveler_Outpost_TypeChange");
            if (def == null) return false;

            bool viaDropPod = OutpostDispatchMode.GetViaDropPod(origin)
                && RapidResponseUtility.TransportPodsResearched();
            if (viaDropPod
                && !PlayerPawnDropPodUtility.TryConsumeComponents(
                    PlayerPawnDropPodUtility.ComponentCostPerLaunch, out string componentReason))
            {
                Messages.Message(
                    componentReason ?? "TSA_WD_PawnDropPod_AllWouldAbort".Translate(),
                    origin,
                    MessageTypeDefOf.RejectInput);
                return false;
            }

            var traveler = (WorldObject_Traveler_Outpost_TypeChange)WorldObjectMaker.MakeWorldObject(def);
            traveler.Tile = origin.Tile;
            traveler.SetFaction(Faction.OfPlayer);
            traveler.originObject = origin;
            traveler.targetObject = outpost;
            traveler.mission = TravelerMission.OutpostTypeChange;
            traveler.typeChangeViaDropPod = viaDropPod;
            if (viaDropPod)
                traveler.InvalidateTravelerMaterialCache();
            traveler.ticksPerMove = viaDropPod ? GetDropPodTicksPerMove() : GetWalkingTicksPerMove();
            traveler.travelerStrength = 100f;
            traveler.initialStrength = 100f;
            traveler.typeChangeDefName = typeChangeDefName;
            Find.WorldObjects.Add(traveler);
            traveler.pather.StartPath(PlanetSurfaceWorldActions.PlanetTileForWdTravel(outpost.Tile, origin));
            if (traveler.Destroyed)
                return false;
            if (viaDropPod)
                AntiAirFireUtils.WakeAllForDropPod(traveler);
            string typeLabel = DefDatabase<WorldObjectDef>.GetNamedSilentFail(typeChangeDefName)?.LabelCap ?? typeChangeDefName;
            Find.World.GetComponent<WorldComponent_SpreadManager>()?.AddLog(new SpreadLogEntry(
                "TSA_WD_Log_OutpostTypeChangeLaunched".Translate(origin.LabelCap, outpost.LabelCap, typeLabel),
                origin, outpost));
            return true;
        }

        private static void ExecuteTraderArrival(WorldObject_Traveler traveler)
        {
            var seth = WorldDominationMod.settings;
            if (seth == null) return;

            WorldObject origin = traveler.originObject;
            WorldObject target = traveler.targetObject;

            CompViralSpread senderComp = origin?.GetComponent<CompViralSpread>();
            TraderArrivalRewardResult senderOutcome = senderComp?.ApplyTraderArrivalReward(
                seth.traderCaravanSenderRewardStrength,
                seth.traderTierUpgradeChanceT1ToT2,
                seth.traderTierUpgradeChanceT2ToT3,
                seth.traderTierUpgradeChanceT3ToT4,
                seth.traderInfraChanceT1,
                seth.traderInfraChanceT2,
                seth.traderInfraChanceT3) ?? TraderArrivalRewardResult.None;

            CompViralSpread receiverComp = target?.GetComponent<CompViralSpread>();
            TraderArrivalRewardResult receiverOutcome = receiverComp?.ApplyTraderArrivalReward(
                seth.traderCaravanReceiverRewardStrength,
                seth.traderTierUpgradeChanceT1ToT2,
                seth.traderTierUpgradeChanceT2ToT3,
                seth.traderTierUpgradeChanceT3ToT4,
                seth.traderInfraChanceT1,
                seth.traderInfraChanceT2,
                seth.traderInfraChanceT3) ?? TraderArrivalRewardResult.None;

            Faction senderFaction = origin?.Faction;
            Faction receiverFaction = target?.Faction;
            bool playerOrdered = traveler.playerOrderedTrader;
            if (!playerOrdered)
            {
            int goodwill = Mathf.RoundToInt(seth.traderCaravanGoodwillGain);
            if (goodwill > 0 && senderFaction != null && receiverFaction != null && senderFaction != receiverFaction)
                {
                    if (senderFaction.IsPlayer || receiverFaction.IsPlayer)
            {
                senderFaction.TryAffectGoodwillWith(receiverFaction, goodwill);
                        GoodwillChangeNotifier.NotifyTraderCaravanArrival(senderFaction, receiverFaction, goodwill);
                    }
                    else
                    {
                        WorldActions_DiplomacyBuffsNerfs.ApplyNpcTraderGoodwill(senderFaction, receiverFaction, goodwill);
                    }
                }
            }

            if (target is Settlement colonyTarget && colonyTarget.Faction == Faction.OfPlayer)
            {
                FactionRelationKind rel = WorldActions_Utils.SafeRelationKindWith(senderFaction, Faction.OfPlayerSilentFail);
                bool hostile = rel == FactionRelationKind.Hostile;
                Faction blockingTraderFaction = null;
                bool blockedByHostileTrader = !hostile
                    && colonyTarget.HasMap
                    && Trader_OnPlayerColony.TryFindHostileTraderAlreadyOnMap(
                        colonyTarget.Map, senderFaction, out blockingTraderFaction);

                if (hostile || !colonyTarget.HasMap)
                {
                    if (playerOrdered)
                    {
                        Messages.Message(
                            hostile
                                ? "TSA_WD_OrderedTrader_SpawnSkippedHostile".Translate(senderFaction?.Name ?? "?", colonyTarget.LabelCap)
                                : "TSA_WD_OrderedTrader_SpawnSkippedNoMap".Translate(colonyTarget.LabelCap),
                            colonyTarget,
                            MessageTypeDefOf.NeutralEvent);
                    }
                }
                else if (blockedByHostileTrader)
                {
                    Messages.Message(
                        "TSA_WD_Trader_SpawnSkippedHostileVisitor".Translate(
                            senderFaction?.Name ?? "?",
                            blockingTraderFaction?.Name ?? "?",
                            colonyTarget.LabelCap),
                        colonyTarget,
                        MessageTypeDefOf.NeutralEvent);
                }
                else
                {
                    TraderKindDef kind = playerOrdered ? traveler.orderedTraderKind : null;
                    if (!Trader_OnPlayerColony.TrySpawnTraderOnPlayerColony(colonyTarget, senderFaction, kind) && playerOrdered)
                    {
                        Messages.Message(
                            "TSA_WD_OrderedTrader_SpawnFailed".Translate(colonyTarget.LabelCap),
                            colonyTarget,
                            MessageTypeDefOf.NegativeEvent);
                    }
                }
            }

            var manager = Find.World.GetComponent<WorldComponent_SpreadManager>();
            if (manager != null)
            {
                manager.AddLog(new SpreadLogEntry(
                    "TSA_WD_Log_TraderTrade_Header".Translate(origin?.LabelCap ?? "?", target?.LabelCap ?? "?"),
                    origin,
                    target)
                { category = SpreadLogCategory.Trade });

                string senderLabel = origin?.LabelCap ?? "?";
                string receiverLabel = target?.LabelCap ?? "?";
                LogTraderTradeParty(manager, "TSA_WD_Log_TraderTrade_RoleSender".Translate(senderLabel), senderOutcome, origin, target);
                LogTraderTradeParty(manager, "TSA_WD_Log_TraderTrade_RoleReceiver".Translate(receiverLabel), receiverOutcome, origin, target);
            }
        }

        private static void LogTraderTradeParty(WorldComponent_SpreadManager manager, string roleTagged, TraderArrivalRewardResult result, WorldObject a, WorldObject b)
        {
            if (result.Outcome == TraderArrivalRewardOutcome.NoEffect)
            {
                manager.AddLog(new SpreadLogEntry("TSA_WD_Log_TraderTrade_NoStrengthLine".Translate(roleTagged), a, b)
                { category = SpreadLogCategory.Trade });
                return;
            }

            string detail = result.Outcome == TraderArrivalRewardOutcome.StrengthAndTierUp
                ? "TSA_WD_Log_TraderTrade_OutcomeUpgrade".Translate()
                : "TSA_WD_Log_TraderTrade_OutcomeStrength".Translate();
            if (!string.IsNullOrEmpty(result.InfraLabel))
                detail = "TSA_WD_Log_TraderTrade_OutcomeWithInfra".Translate(detail, result.InfraLabel);
            manager.AddLog(new SpreadLogEntry("TSA_WD_Log_TraderTrade_Line".Translate(roleTagged, detail), a, b)
            { category = SpreadLogCategory.Trade });
        }

        private static void ExecuteOutpostDelivery(WorldObject_Traveler_Outpost_Delivery delivery)
        {
            if (delivery == null || !delivery.HasDeliveryCargo) return;

            // Cargo reached a destination, so Destroy must not treat it as lost in transit.
            // Set before the branches: every path below either delivers or deliberately discards.
            try
            {
                ExecuteOutpostDeliveryInner(delivery);
            }
            finally
            {
                delivery.MarkCargoHandled();
            }
        }

        private static void ExecuteOutpostDeliveryInner(WorldObject_Traveler_Outpost_Delivery delivery)
        {
            if (delivery.targetObject is WorldObject_WD_Outpost playerOutpost
                && playerOutpost.Faction == Faction.OfPlayer)
            {
                ExecuteOutpostDeliveryToPlayerOutpost(delivery, playerOutpost);
                return;
            }

            // Virtual food cannot deliver to a colony map.
            if (delivery.deliveryVirtualFood > 0.001f) return;

            var mapParent = delivery.targetObject as MapParent;
            if (mapParent == null || !mapParent.HasMap) return;
            bool anyRows = delivery.deliveryItems != null && delivery.deliveryItems.Count > 0;
            bool anyUniques = delivery.CargoUniques != null && delivery.CargoUniques.Count > 0;
            if (!anyRows && !anyUniques) return;

            if (delivery.deliveryViaDropPod)
            {
                ExecuteOutpostDeliveryColonyDropPods(delivery, mapParent);
                return;
            }

            ExecuteOutpostDeliveryColonyCaravan(delivery, mapParent);
        }

        /// <summary>
        /// Player outpost arrival (warehouse or not): physical cargo, meals included, is stored as items
        /// through <see cref="OutpostStorageUtility"/>. Only explicit
        /// <see cref="WorldObject_Traveler_Outpost_Delivery.deliveryVirtualFood"/> tops up the food pool.
        /// </summary>
        private static void ExecuteOutpostDeliveryToPlayerOutpost(
            WorldObject_Traveler_Outpost_Delivery delivery,
            WorldObject_WD_Outpost outpost)
        {
            var logi = outpost.GetComponent<CompOutpostLogistics>();
            float vfAdded = 0f;
            if (delivery.deliveryVirtualFood > 0.001f && logi != null)
                vfAdded = CompOutpostLogistics.AddVirtualFoodNutrition(logi, delivery.deliveryVirtualFood);

            List<ThingDefCountClass> storedRows = OutpostStorageUtility.DepositRows(outpost, delivery.deliveryItems);
            List<string> uniqueLines = OutpostStorageUtility.DepositUniques(outpost, delivery.CargoUniques);
            Window_AllPlayerGear.InvalidateCache();
            SendGoodsArrivedLetter(delivery, outpost, storedRows, vfAdded, logi, uniqueLines);
        }

        private static void SendGoodsArrivedLetter(
            WorldObject_Traveler_Outpost_Delivery delivery,
            WorldObject_WD_Outpost outpost,
            List<ThingDefCountClass> storedRows,
            float vfAdded,
            CompOutpostLogistics logi,
            List<string> uniqueLines)
        {
            string originLabel = delivery.originObject?.Label ?? "?";
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("TSA_WD_Warehouse_GoodsArrived_Letter".Translate(originLabel, outpost.LabelCap));

            if (storedRows != null)
            {
                for (int i = 0; i < storedRows.Count; i++)
                    sb.AppendLine("- " + FormatDeliveryItemLine(storedRows[i]));
            }

            if (uniqueLines != null)
            {
                for (int i = 0; i < uniqueLines.Count; i++)
                    sb.AppendLine(uniqueLines[i]);
            }

            if (vfAdded > 0.001f && logi != null)
            {
                sb.AppendLine("- " + "TSA_WD_WarehouseTab_VirtualFood".Translate()
                    + " +" + vfAdded.ToString("F0")
                    + " (" + logi.currentFood.ToString("F0") + "/" + logi.EffectiveMaxFood.ToString("F0") + ")");
            }

            string letterLabel = "TSA_WD_Warehouse_GoodsArrived_LetterLabel".Translate(outpost.LabelCap);
            if (WorldDominationMod.settings?.notifyWarehouseGoodsArrived ?? WorldDominationSettings.DefNotifyWarehouseGoodsArrived)
                Find.LetterStack.ReceiveLetter(letterLabel, sb.ToString().TrimEnd(), LetterDefOf.PositiveEvent, outpost);
        }

        private static string FormatDeliveryItemLine(ThingDefCountClass tc)
        {
            string name = tc.thingDef.LabelCap;
            if (tc.stuff != null)
            {
                string stuffAdj = tc.stuff.LabelAsStuff;
                if (!string.IsNullOrEmpty(stuffAdj))
                    name = stuffAdj.CapitalizeFirst() + " " + tc.thingDef.LabelCap;
            }
            if (tc.thingDef.HasComp(typeof(CompQuality)))
                name += " (" + tc.quality.GetLabel() + ")";
            return name + " " + tc.count + "x";
        }

        /// <summary>Detaches every unique from the traveler so the caller owns them outright.</summary>
        private static List<Thing> TakeCargoUniques(WorldObject_Traveler_Outpost_Delivery delivery)
        {
            var result = new List<Thing>();
            ThingOwner<Thing> uniques = delivery?.CargoUniques;
            if (uniques == null) return result;
            while (uniques.Count > 0)
            {
                Thing t = uniques[0];
                uniques.Remove(t);
                if (t != null && !t.Destroyed) result.Add(t);
            }
            return result;
        }

        private static void ExecuteOutpostDeliveryColonyCaravan(WorldObject_Traveler_Outpost_Delivery delivery, MapParent mapParent)
        {
            var map = mapParent.Map;
            IntVec3 dropCell;
            Building deliverySpot = FindDeliverySpot(map);
            if (deliverySpot != null)
            {
                dropCell = deliverySpot.Position;
            }
            else
            {
            var dir = Find.WorldGrid.GetRotFromTo(mapParent.Tile, delivery.Tile);
                dropCell = FindDeliveryDropCell(map, dir);
            }

            // When a delivery spot is placed, cluster goods as tightly as possible around it
            // (Near spirals outward to the closest free cell and merges into existing stacks).
            // Map-edge arrivals keep the looser drifting scatter for flavor.
            bool clusterTight = deliverySpot != null;

            var lookAt = new List<Thing>();
            var things = new List<Thing>();
            IntVec3 nextCell = dropCell;
            // Uniques are placed as the real instances they are, so traits and art survive the trip.
            foreach (Thing unique in TakeCargoUniques(delivery))
            {
                things.Add(unique);
                TryPlaceDeliveryThing(unique, ref nextCell, map, dropCell, lookAt, clusterTight);
            }
            foreach (var tc in delivery.deliveryItems)
            {
                if (tc?.thingDef == null || tc.count <= 0) continue;
                int remaining = tc.count;
                while (remaining > 0)
                {
                    int chunk = GetDeliveryChunkSize(tc.thingDef, remaining);
                    if (chunk <= 0) break;
                    remaining -= chunk;
                    Thing t = MakeDeliveryThing(tc.thingDef, chunk, tc.stuff, tc.quality);
                    if (t == null) continue;
                    WdStockExtrasTable.ApplyVisualsToThing(t, tc);
                    things.Add(t);
                    if (clusterTight)
                        TryPlaceDeliveryThing(t, ref nextCell, map, dropCell, lookAt, clusterTight: true);
                    else
                        TryPlaceDeliveryThing(t, ref nextCell, map, dropCell, lookAt, clusterTight: false);
                }
            }

            if (things.Count > 0 && delivery.originObject != null)
            {
                string text = "TSA_WD_OutpostDelivery_Letter".Translate(delivery.originObject.Label) + "\n";
                foreach (var tc in delivery.deliveryItems)
                {
                    if (tc?.thingDef == null || tc.count <= 0) continue;
                    text += "  - " + tc.thingDef.LabelCap + " x" + tc.count + "\n";
                }
                string letterLabel = "TSA_WD_OutpostDelivery_LetterLabel".Translate(delivery.originObject.Label);
                if (WorldDominationMod.settings?.notifyOutpostDeliveryToColonyArrived ?? WorldDominationSettings.DefNotifyOutpostDeliveryToColonyArrived)
                Find.LetterStack.ReceiveLetter(letterLabel, text, LetterDefOf.PositiveEvent, new LookTargets(lookAt));
            }
        }

        private static void ExecuteOutpostDeliveryColonyDropPods(WorldObject_Traveler_Outpost_Delivery delivery, MapParent mapParent)
        {
            var map = mapParent.Map;
            Building deliverySpot = FindDeliverySpot(map);
            IntVec3 dropCell;
            if (deliverySpot != null)
                dropCell = deliverySpot.Position;
            else
            {
                var dir = Find.WorldGrid.GetRotFromTo(mapParent.Tile, delivery.Tile);
                dropCell = FindDeliveryDropCell(map, dir);
            }

            var things = new List<Thing>();
            foreach (var tc in delivery.deliveryItems)
            {
                if (tc?.thingDef == null || tc.count <= 0) continue;
                int remaining = tc.count;
                while (remaining > 0)
                {
                    int chunk = GetDeliveryChunkSize(tc.thingDef, remaining);
                    if (chunk <= 0) break;
                    remaining -= chunk;
                    Thing t = MakeDeliveryThing(tc.thingDef, chunk, tc.stuff, tc.quality);
                    if (t == null) continue;
                    WdStockExtrasTable.ApplyVisualsToThing(t, tc);
                    things.Add(t);
                }
            }

            things.AddRange(TakeCargoUniques(delivery));

            if (things.Count == 0) return;

            DropPodUtility.DropThingsNear(dropCell, map, things);

            if (delivery.originObject != null)
            {
                string text = "TSA_WD_OutpostDelivery_Letter".Translate(delivery.originObject.Label) + "\n";
                foreach (var tc in delivery.deliveryItems)
                {
                    if (tc?.thingDef == null || tc.count <= 0) continue;
                    text += "  - " + tc.thingDef.LabelCap + " x" + tc.count + "\n";
                }
                string letterLabel = "TSA_WD_OutpostDelivery_LetterLabel".Translate(delivery.originObject.Label);
                if (WorldDominationMod.settings?.notifyOutpostDeliveryToColonyArrived ?? WorldDominationSettings.DefNotifyOutpostDeliveryToColonyArrived)
                    Find.LetterStack.ReceiveLetter(letterLabel, text, LetterDefOf.PositiveEvent, new LookTargets(dropCell, map));
            }
        }

        private const int DeliveryBorderInset = 4;
        private const int DeliveryScatterRadius = 14;

        private static Thing MakeDeliveryThing(ThingDef def, int stackCount) =>
            MakeDeliveryThing(def, stackCount, preferredStuff: null, preferredQuality: null);

        /// <summary>
        /// Spawns a delivery item. Never passes stuff unless <see cref="BuildableDef.MadeFromStuff"/>;
        /// strips leftover Stuff that would trip CostListAdjusted (e.g. CE-stuffed FlakVest after a mod
        /// removes stuffCategories).
        /// </summary>
        internal static Thing MakeDeliveryThing(ThingDef def, int stackCount, ThingDef preferredStuff, QualityCategory? preferredQuality)
        {
            if (def == null || def.category == ThingCategory.Ethereal || def.category == ThingCategory.Pawn) return null;
            // Never spawn the abstract minified-crate root (or other unusable junk) as a delivery.
            if (def.thingClass != null && typeof(MinifiedThing).IsAssignableFrom(def.thingClass)) return null;
            if (!def.PlayerAcquirable || def.IsBlueprint || def.IsFrame || def.destroyOnDrop) return null;
            if (def.category == ThingCategory.Building && !def.Minifiable) return null;

            ThingDef stuff = null;
            if (def.MadeFromStuff)
            {
                if (preferredStuff != null && preferredStuff.IsStuff && preferredStuff.stuffProps != null
                    && preferredStuff.stuffProps.CanMake(def))
                    stuff = preferredStuff;
                if (stuff == null)
                    stuff = GenStuff.RandomStuffByCommonalityFor(def, TechLevel.Undefined);
                if (stuff == null)
                    stuff = GenStuff.RandomStuffInexpensiveFor(def, Faction.OfPlayer);
            }

            Thing t = stuff != null ? ThingMaker.MakeThing(def, stuff) : ThingMaker.MakeThing(def);
            // Defensive: CostListAdjusted(def, stuff) errors when Stuff is set on a non-stuffable def
            // (common after CE adds stuffCategories and another mod strips them).
            if (t != null && t.Stuff != null && !t.def.MadeFromStuff)
            {
                t.SetStuffDirect(null);
                // If a Harmony postfix re-applies Stuff, do not place the broken instance into player inventory
                // (quests call CostListAdjusted on accessible things and will red-error otherwise).
                if (t.Stuff != null)
                {
                    try { t.Destroy(DestroyMode.Vanish); } catch { /* ignore */ }
                    return null;
                }
            }

            if (preferredQuality.HasValue && t != null)
                t.TryGetComp<CompQuality>()?.SetQuality(preferredQuality.Value, ArtGenerationContext.Outsider);

            if (ShouldMinifyForDelivery(def))
            {
                t.stackCount = 1;
                return MinifyUtility.MakeMinified(t);
            }

            int maxStack = def.stackLimit > 0 ? def.stackLimit : stackCount;
            t.stackCount = Mathf.Min(stackCount, maxStack);
            return t;
        }

        private static bool ShouldMinifyForDelivery(ThingDef def) =>
            def != null && def.Minifiable;

        private static int GetDeliveryChunkSize(ThingDef def, int remaining)
        {
            if (def == null || remaining <= 0) return 0;
            if (ShouldMinifyForDelivery(def)) return 1;
            int maxStack = def.stackLimit > 0 ? def.stackLimit : remaining;
            return Mathf.Min(remaining, maxStack);
        }

        private static bool TryPlaceDeliveryThing(Thing t, ref IntVec3 nextCell, Map map, IntVec3 anchor, List<Thing> lookAt, bool clusterTight)
        {
            if (t == null || map == null) return false;

            if (clusterTight)
            {
                if (GenPlace.TryPlaceThing(t, anchor, map, ThingPlaceMode.Near, (placed, _) => lookAt.Add(placed)))
                    return true;
            }
            else if (GenPlace.TryPlaceThing(t, nextCell, map, ThingPlaceMode.Direct, (placed, _) => lookAt.Add(placed)))
            {
                IntVec3 nearCell = CellFinder.RandomClosewalkCellNear(nextCell, map, DeliveryScatterRadius);
                if (nearCell.Standable(map))
                    nextCell = nearCell;
                return true;
            }

            IntVec3 placedAt = anchor;
            if (GenPlace.TryPlaceThing(t, anchor, map, ThingPlaceMode.Near, (placed, _) =>
                {
                    lookAt.Add(placed);
                    placedAt = placed.Position;
                }))
            {
                nextCell = placedAt;
                return true;
            }

            bool Reachable(IntVec3 c) =>
                c.InBounds(map) && c.Standable(map) && !c.Fogged(map) && map.reachability.CanReachColony(c);

            placedAt = anchor;
            if (CellFinderLoose.TryGetRandomCellWith(Reachable, map, 1000, out IntVec3 fallback)
                && GenPlace.TryPlaceThing(t, fallback, map, ThingPlaceMode.Near, (placed, _) =>
                {
                    lookAt.Add(placed);
                    placedAt = placed.Position;
                }))
            {
                nextCell = placedAt;
                return true;
            }

            Log.Warning($"[TSA WD] Could not place outpost delivery item {t.Label} on {map}. Destroying.");
            t.Destroy(DestroyMode.Vanish);
            return false;
        }

        /// <summary>
        /// Pick a cell on the colony map for delivered outpost goods that is guaranteed to be
        /// standable and reachable by the colony, so items never spawn under a mountain or behind
        /// deep water. Prefers an open, unroofed edge cell on the side facing the sending outpost,
        /// inset at least <see cref="DeliveryBorderInset"/> cells from the map border, then degrades
        /// gracefully through several reachable fallbacks.
        /// </summary>
        private static IntVec3 FindDeliveryDropCell(Map map, Rot4 dir)
        {
            // Reachable + standable + visible. CanReachColony excludes cells walled off by
            // mountain or separated from the base by deep water.
            bool Reachable(IntVec3 c) =>
                c.InBounds(map) && c.Standable(map) && !c.Fogged(map)
                && map.reachability.CanReachColony(c);

            // Ideal cells additionally avoid natural mountain (thick) roofs so goods land in the open.
            bool Ideal(IntVec3 c)
            {
                if (!Reachable(c)) return false;
                RoofDef roof = c.GetRoof(map);
                return roof == null || !roof.isThickRoof;
            }

            IntVec3 InsetFromBorder(IntVec3 edgeCell)
            {
                if (!dir.IsValid || DeliveryBorderInset <= 0) return edgeCell;
                IntVec3 inward = dir.Opposite.FacingCell;
                for (int steps = DeliveryBorderInset; steps >= 1; steps--)
                {
                    IntVec3 candidate = edgeCell;
                    for (int i = 0; i < steps; i++)
                        candidate += inward;
                    if (Ideal(candidate)) return candidate;
                    if (Reachable(candidate)) return candidate;
                }
                return edgeCell;
            }

            IntVec3 cell;

            // 1. Open edge cell on the side facing the outpost (flavor: goods arrive from that direction).
            if (CellFinder.TryFindRandomEdgeCellWith(Ideal, map, dir, CellFinder.EdgeRoadChance_Always, out cell))
                return InsetFromBorder(cell);

            // 2. Any open, reachable edge cell.
            if (CellFinder.TryFindRandomEdgeCellWith(Ideal, map, CellFinder.EdgeRoadChance_Always, out cell))
                return InsetFromBorder(cell);

            // 3. Vanilla trade drop spot: an open cell near the colony that pawns can reach.
            cell = DropCellFinder.TradeDropSpot(map);
            if (Ideal(cell)) return cell;

            // 4. Any reachable standable cell, allowing roofed/cave cells if nothing else is open.
            if (CellFinderLoose.TryGetRandomCellWith(Reachable, map, 1000, out cell))
                return cell;

            // 5. Last resort: trade drop spot regardless (always returns a colony-side cell).
            return DropCellFinder.TradeDropSpot(map);
        }

        /// <summary>The single player-placed outpost delivery spot on this map, or null if none. When present, outpost goods land around it instead of the map edge.</summary>
        public static Building FindDeliverySpot(Map map)
        {
            if (map == null) return null;
            var list = map.listerThings.ThingsOfDef(WD_BuildingDefOf.TSA_WD_OutpostDeliverySpot);
            if (list == null || list.Count == 0) return null;
            Building spot = list[0] as Building;
            return spot != null && spot.Spawned ? spot : null;
        }

        /// <summary>Prefer the player Outpost Delivery Spot; otherwise vanilla trade drop spot.</summary>
        public static IntVec3 FindColonyDeliveryOrTradeDropCell(Map map)
        {
            Building spot = FindDeliverySpot(map);
            if (spot != null)
                return spot.Position;
            return DropCellFinder.TradeDropSpot(map);
        }

        /// <summary>
        /// Spawn an outpost delivery traveler to a resolved colony or warehouse target. Returns false
        /// without spawning when the destination fails <see cref="Outpost_Warehouse_Delivery.IsValidShipmentDestination"/>;
        /// callers that already withdrew cargo must put it back.
        /// </summary>
        public static bool SpawnOutpostDeliveryTraveler(
            WorldObject_WD_Outpost outpost,
            List<ThingDefCountClass> items,
            WorldObject explicitDestination = null,
            bool viaDropPod = false,
            float virtualFood = 0f,
            List<Thing> uniques = null)
        {
            if (outpost == null) return false;

            WorldObject destination = explicitDestination;
            if (destination == null && !Outpost_Warehouse_Delivery.TryResolveDeliveryTarget(outpost, out destination))
                return false;
            if (!Outpost_Warehouse_Delivery.IsValidShipmentDestination(
                    destination, outpost, items, uniques?.Count ?? 0, virtualFood, out _))
                return false;

            return SpawnDeliveryTravelerFrom(outpost, items, destination, viaDropPod, virtualFood, uniques);
        }

        /// <summary>
        /// Shared spawn for any delivery origin. Colonies have no <see cref="CompViralSpread"/>, so
        /// they pay no strength; that matches other colony-origin actions such as road building.
        /// Returns false before touching <paramref name="uniques"/> when nothing can be spawned.
        /// </summary>
        public static bool SpawnDeliveryTravelerFrom(
            WorldObject origin,
            List<ThingDefCountClass> items,
            WorldObject destination,
            bool viaDropPod = false,
            float virtualFood = 0f,
            List<Thing> uniques = null)
        {
            if (origin == null || destination == null) return false;
            bool hasItems = items != null && items.Exists(tc => tc?.thingDef != null && tc.count > 0);
            bool hasUniques = uniques != null && uniques.Count > 0;
            if (!hasItems && !hasUniques && virtualFood <= 0.001f) return false;
            if (viaDropPod && !RapidResponseUtility.TransportPodsResearched()) return false;

            var def = DefDatabase<WorldObjectDef>.GetNamedSilentFail("TSA_WD_Traveler_Outpost_Delivery");
            if (def == null) return false;

            var traveler = (WorldObject_Traveler_Outpost_Delivery)WorldObjectMaker.MakeWorldObject(def);
            traveler.Tile = origin.Tile;
            traveler.SetFaction(origin.Faction ?? Faction.OfPlayer);
            traveler.originObject = origin;
            traveler.targetObject = destination;
            traveler.mission = TravelerMission.OutpostDelivery;
            traveler.deliveryViaDropPod = viaDropPod;
            if (viaDropPod)
                traveler.InvalidateTravelerMaterialCache();
            float cost = WorldDominationMod.settings?.outpostDeliveryStrengthCost ?? 50f;
            traveler.deliveryItems = hasItems ? new List<ThingDefCountClass>(items) : new List<ThingDefCountClass>();
            traveler.deliveryVirtualFood = Mathf.Max(0f, virtualFood);
            traveler.ticksPerMove = viaDropPod ? GetDropPodTicksPerMove() : GetWalkingTicksPerMove();
            traveler.travelerStrength = cost;

            if (hasUniques)
            {
                for (int i = 0; i < uniques.Count; i++)
                {
                    Thing t = uniques[i];
                    if (t == null || t.Destroyed) continue;
                    if (t.Spawned) t.DeSpawn(DestroyMode.Vanish);
                    if (!traveler.CargoUniques.TryAddOrTransfer(t, canMergeWithExistingStacks: false) && !t.Destroyed)
                        t.Destroy(DestroyMode.Vanish);
                }
            }

            Find.WorldObjects.Add(traveler);

            var comp = origin.GetComponent<CompViralSpread>();
            if (comp != null)
                comp.strength = Mathf.Max(0, comp.strength - cost);

            traveler.pather.StartPath(PlanetSurfaceWorldActions.PlanetTileForWdTravel(destination.Tile, origin));
            if (viaDropPod)
                AntiAirFireUtils.WakeAllForDropPod(traveler);
            return true;
        }

        /// <param name="origin">Visual dispatch origin (the colony map parent or a contributing warehouse outpost). Symbolic traveler; prepaid upgrades are listed as cargo.</param>
        public static bool SpawnOutpostUpgradeTraveler(WorldObject_WD_Outpost outpost, WorldObject origin, string upgradeDefName, int level)
        {
            if (string.IsNullOrEmpty(upgradeDefName) || level <= 0) return false;
            var one = new List<PendingOutpostUpgradeEntry>
            {
                new PendingOutpostUpgradeEntry { defName = upgradeDefName, level = level }
            };
            return SpawnOutpostUpgradeTraveler(outpost, origin, one);
        }

        /// <summary>One traveler, one strength pool, one drop-pod component. Cargo may list many prepaid upgrades.</summary>
        public static bool SpawnOutpostUpgradeTraveler(
            WorldObject_WD_Outpost outpost,
            WorldObject origin,
            IList<PendingOutpostUpgradeEntry> cargo)
        {
            if (outpost == null || origin == null || cargo == null || cargo.Count == 0) return false;
            if (ReferenceEquals(outpost, origin) || outpost.Tile == origin.Tile) return false;
            var def = DefDatabase<WorldObjectDef>.GetNamedSilentFail("TSA_WD_Traveler_Outpost_Upgrade");
            if (def == null) return false;

            bool viaDropPod = OutpostDispatchMode.GetViaDropPod(origin)
                && RapidResponseUtility.TransportPodsResearched();
            if (viaDropPod
                && !PlayerPawnDropPodUtility.TryConsumeComponents(
                    PlayerPawnDropPodUtility.ComponentCostPerLaunch, out string componentReason))
            {
                Messages.Message(
                    componentReason ?? "TSA_WD_PawnDropPod_AllWouldAbort".Translate(),
                    origin,
                    MessageTypeDefOf.RejectInput);
                return false;
            }

            var traveler = (WorldObject_Traveler_Outpost_Upgrade)WorldObjectMaker.MakeWorldObject(def);
            traveler.Tile = origin.Tile;
            traveler.SetFaction(Faction.OfPlayer);
            traveler.originObject = origin;
            traveler.targetObject = outpost;
            traveler.mission = TravelerMission.OutpostUpgrade;
            traveler.upgradeViaDropPod = viaDropPod;
            if (viaDropPod)
                traveler.InvalidateTravelerMaterialCache();
            traveler.ticksPerMove = viaDropPod ? GetDropPodTicksPerMove() : GetWalkingTicksPerMove();
            traveler.travelerStrength = 100f;
            traveler.initialStrength = 100f;
            traveler.SetUpgradeCargo(cargo);
            if (traveler.UpgradeCargoCount == 0) return false;
            Find.WorldObjects.Add(traveler);
            traveler.pather.StartPath(PlanetSurfaceWorldActions.PlanetTileForWdTravel(outpost.Tile, origin));
            if (traveler.Destroyed)
                return false;
            if (viaDropPod)
                AntiAirFireUtils.WakeAllForDropPod(traveler);

            string upgradeLabel = traveler.FormatCargoLabels();
            if (traveler.UpgradeCargoCount <= 1)
            {
                int level = traveler.upgradeLevel > 0 ? traveler.upgradeLevel : 1;
                Find.World.GetComponent<WorldComponent_SpreadManager>()?.AddLog(new SpreadLogEntry(
                    "TSA_WD_Log_OutpostUpgradeLaunched".Translate(origin.LabelCap, outpost.LabelCap, upgradeLabel, level.ToString()),
                    origin, outpost));
            }
            else
            {
                Find.World.GetComponent<WorldComponent_SpreadManager>()?.AddLog(new SpreadLogEntry(
                    "TSA_WD_Log_OutpostUpgradeBatchLaunched".Translate(
                        origin.LabelCap, outpost.LabelCap, traveler.UpgradeCargoCount.ToString(), upgradeLabel),
                    origin, outpost));
            }
            return true;
        }

        public static bool SpawnOutpostUpgradeTraveler(
            WorldObject_WD_Outpost outpost,
            WorldObject origin,
            IList<OutpostUpgradeDef> upgrades,
            int level = 1)
        {
            if (upgrades == null || upgrades.Count == 0) return false;
            var cargo = new List<PendingOutpostUpgradeEntry>(upgrades.Count);
            int lvl = level > 0 ? level : 1;
            for (int i = 0; i < upgrades.Count; i++)
            {
                OutpostUpgradeDef u = upgrades[i];
                if (u == null || string.IsNullOrEmpty(u.defName)) continue;
                cargo.Add(new PendingOutpostUpgradeEntry { defName = u.defName, level = lvl });
            }
            return SpawnOutpostUpgradeTraveler(outpost, origin, cargo);
        }

        private static bool OriginWantsTradeDropPod(WorldObject origin) =>
            origin != null
            && OutpostDispatchMode.GetViaDropPod(origin)
            && RapidResponseUtility.TransportPodsResearched();

        private static bool TryConsumeTradeDropPodComponent(WorldObject origin)
        {
            if (!OriginWantsTradeDropPod(origin)) return true;
            if (PlayerPawnDropPodUtility.TryConsumeComponents(
                    PlayerPawnDropPodUtility.ComponentCostPerLaunch, out string componentReason))
                return true;
            Messages.Message(
                componentReason ?? "TSA_WD_PawnDropPod_AllWouldAbort".Translate(),
                origin,
                MessageTypeDefOf.RejectInput);
            return false;
        }

        private static void ApplyTradeDropPodLaunch(WorldObject_Traveler_TradePayment traveler, WorldObject origin)
        {
            bool viaDropPod = OriginWantsTradeDropPod(origin);
            traveler.tradeViaDropPod = viaDropPod;
            traveler.ticksPerMove = viaDropPod ? GetDropPodTicksPerMove() : GetWalkingTicksPerMove();
            if (viaDropPod)
                traveler.InvalidateTravelerMaterialCache();
        }

        private static void WakeTradeDropPodIfNeeded(WorldObject_Traveler_TradePayment traveler)
        {
            if (traveler != null && traveler.tradeViaDropPod && !traveler.Destroyed)
                AntiAirFireUtils.WakeAllForDropPod(traveler);
        }

        public static bool SpawnSettlementBuyTraveler(
            Settlement settlement,
            WorldObject origin,
            List<ThingDefCountClass> paymentItems,
            int pendingGoodwill,
            Faction sellerFaction)
        {
            if (settlement == null || origin == null || settlement.Destroyed) return false;
            if (origin.Tile == settlement.Tile) return false;
            if (!TryConsumeTradeDropPodComponent(origin)) return false;
            var def = DefDatabase<WorldObjectDef>.GetNamedSilentFail("TSA_WD_Traveler_SettlementBuy");
            if (def == null) return false;

            var traveler = (WorldObject_Traveler_SettlementBuy)WorldObjectMaker.MakeWorldObject(def);
            traveler.Tile = origin.Tile;
            traveler.SetFaction(Faction.OfPlayer);
            traveler.originObject = origin;
            traveler.targetObject = settlement;
            traveler.mission = TravelerMission.SettlementBuy;
            ApplyTradeDropPodLaunch(traveler, origin);
            traveler.travelerStrength = 100f;
            traveler.initialStrength = 100f;
            traveler.pendingGoodwill = Mathf.Max(0, pendingGoodwill);
            traveler.sellerFaction = sellerFaction;
            traveler.dealTier = SettlementBuyUtility.GetCurrentSettlementTier(settlement);
            traveler.paymentItems = paymentItems != null
                ? new List<ThingDefCountClass>(paymentItems)
                : new List<ThingDefCountClass>();
            Find.WorldObjects.Add(traveler);
            traveler.pather.StartPath(PlanetSurfaceWorldActions.PlanetTileForWdTravel(settlement.Tile, origin));
            if (traveler.Destroyed)
                return false;
            WakeTradeDropPodIfNeeded(traveler);

            Find.World.GetComponent<WorldComponent_SpreadManager>()?.AddLog(new SpreadLogEntry(
                "TSA_WD_Log_SettlementBuyLaunched".Translate(origin.LabelCap, settlement.LabelCap, sellerFaction?.Name ?? "?"),
                origin,
                settlement) { category = SpreadLogCategory.Diplomacy });
            return true;
        }

        public static bool SpawnSettlementGiftTraveler(
            Settlement settlement,
            WorldObject origin,
            List<ThingDefCountClass> paymentItems,
            Faction recipientFaction)
        {
            if (settlement == null || origin == null || settlement.Destroyed) return false;
            if (origin.Tile == settlement.Tile) return false;
            if (!TryConsumeTradeDropPodComponent(origin)) return false;
            var def = DefDatabase<WorldObjectDef>.GetNamedSilentFail("TSA_WD_Traveler_SettlementGift");
            if (def == null) return false;

            var traveler = (WorldObject_Traveler_SettlementGift)WorldObjectMaker.MakeWorldObject(def);
            traveler.Tile = origin.Tile;
            traveler.SetFaction(Faction.OfPlayer);
            traveler.originObject = origin;
            traveler.targetObject = settlement;
            traveler.mission = TravelerMission.SettlementGift;
            ApplyTradeDropPodLaunch(traveler, origin);
            traveler.travelerStrength = 100f;
            traveler.initialStrength = 100f;
            traveler.recipientFaction = recipientFaction;
            traveler.paymentItems = paymentItems != null
                ? new List<ThingDefCountClass>(paymentItems)
                : new List<ThingDefCountClass>();
            Find.WorldObjects.Add(traveler);
            traveler.pather.StartPath(PlanetSurfaceWorldActions.PlanetTileForWdTravel(settlement.Tile, origin));
            if (traveler.Destroyed)
                return false;
            WakeTradeDropPodIfNeeded(traveler);

            Find.World.GetComponent<WorldComponent_SpreadManager>()?.AddLog(new SpreadLogEntry(
                "TSA_WD_Log_SettlementGiftLaunched".Translate(origin.LabelCap, settlement.LabelCap, recipientFaction?.Name ?? "?"),
                origin,
                settlement) { category = SpreadLogCategory.Diplomacy });
            return true;
        }

        public static bool SpawnDiplomacyNegotiateTraveler(
            Settlement destination,
            WorldObject origin,
            List<ThingDefCountClass> paymentItems,
            Faction negotiatorFaction,
            Faction targetFaction,
            DiplomacyNegotiateAction action,
            float askSilver)
        {
            if (destination == null || origin == null || destination.Destroyed) return false;
            if (origin.Tile == destination.Tile) return false;
            if (!TryConsumeTradeDropPodComponent(origin)) return false;
            var def = DefDatabase<WorldObjectDef>.GetNamedSilentFail("TSA_WD_Traveler_DiplomacyNegotiate");
            if (def == null) return false;

            var traveler = (WorldObject_Traveler_DiplomacyNegotiate)WorldObjectMaker.MakeWorldObject(def);
            traveler.Tile = origin.Tile;
            traveler.SetFaction(Faction.OfPlayer);
            traveler.originObject = origin;
            traveler.targetObject = destination;
            traveler.mission = TravelerMission.DiplomacyNegotiate;
            ApplyTradeDropPodLaunch(traveler, origin);
            traveler.travelerStrength = 100f;
            traveler.initialStrength = 100f;
            traveler.negotiatorFaction = negotiatorFaction;
            traveler.targetFaction = targetFaction;
            traveler.action = action;
            traveler.desiredKind = DiplomacyNegotiateUtility.DesiredKind(action);
            traveler.askSilver = askSilver;
            traveler.paymentItems = paymentItems != null
                ? new List<ThingDefCountClass>(paymentItems)
                : new List<ThingDefCountClass>();
            Find.WorldObjects.Add(traveler);
            traveler.pather.StartPath(PlanetSurfaceWorldActions.PlanetTileForWdTravel(destination.Tile, origin));
            if (traveler.Destroyed)
                return false;
            WakeTradeDropPodIfNeeded(traveler);

            string actionLabel = DiplomacyNegotiateUtility.ActionVerbLabel(action);
            Find.World.GetComponent<WorldComponent_SpreadManager>()?.AddLog(new SpreadLogEntry(
                "TSA_WD_Log_NegotiateLaunched".Translate(
                    origin.LabelCap,
                    negotiatorFaction?.Name ?? "?",
                    actionLabel,
                    targetFaction?.Name ?? "?"),
                origin,
                destination)
            {
                highlightKind = SpreadLogHighlightKind.Diplomacy
            });

            if (WorldDominationMod.settings?.notifyDiplomacyNegotiateStarted ?? false)
            {
                Find.LetterStack.ReceiveLetter(
                    "TSA_WD_Negotiate_StartLetterLabel".Translate(),
                    "TSA_WD_Negotiate_StartLetterText".Translate(
                        negotiatorFaction?.Name ?? "?",
                        actionLabel,
                        targetFaction?.Name ?? "?"),
                    LetterDefOf.NeutralEvent,
                    traveler);
            }

            return true;
        }

        public static bool SpawnSettlementBribeTraveler(
            Settlement settlement,
            WorldObject origin,
            List<ThingDefCountClass> paymentItems,
            Faction targetFaction,
            int ceasefireDays,
            float askSilver)
        {
            if (settlement == null || origin == null || settlement.Destroyed) return false;
            if (origin.Tile == settlement.Tile) return false;
            var def = DefDatabase<WorldObjectDef>.GetNamedSilentFail("TSA_WD_Traveler_SettlementBribe");
            if (def == null) return false;

            var traveler = (WorldObject_Traveler_SettlementBribe)WorldObjectMaker.MakeWorldObject(def);
            traveler.Tile = origin.Tile;
            traveler.SetFaction(Faction.OfPlayer);
            traveler.originObject = origin;
            traveler.targetObject = settlement;
            traveler.mission = TravelerMission.SettlementBribe;
            traveler.bribeKind = WorldObject_Traveler_SettlementBribe.BribeKind.Settlement;
            traveler.ticksPerMove = GetWalkingTicksPerMove();
            traveler.travelerStrength = 100f;
            traveler.initialStrength = 100f;
            traveler.targetFaction = targetFaction;
            traveler.ceasefireDays = Mathf.Max(1, ceasefireDays);
            traveler.askSilver = Mathf.Max(0f, askSilver);
            traveler.paymentItems = paymentItems != null
                ? new List<ThingDefCountClass>(paymentItems)
                : new List<ThingDefCountClass>();
            Find.WorldObjects.Add(traveler);
            traveler.pather.StartPath(PlanetSurfaceWorldActions.PlanetTileForWdTravel(settlement.Tile, origin));
            if (traveler.Destroyed)
                return false;

            Find.World.GetComponent<WorldComponent_SpreadManager>()?.AddLog(new SpreadLogEntry(
                "TSA_WD_Log_BribeSettlementLaunched".Translate(origin.LabelCap, settlement.LabelCap, targetFaction?.Name ?? "?"),
                origin,
                settlement) { category = SpreadLogCategory.Diplomacy });
            return true;
        }

        public static bool SpawnRaidBribeTraveler(
            WorldObject_Traveler raid,
            WorldObject origin,
            List<ThingDefCountClass> paymentItems,
            Faction targetFaction,
            float askSilver)
        {
            if (raid == null || origin == null || raid.Destroyed) return false;
            var def = DefDatabase<WorldObjectDef>.GetNamedSilentFail("TSA_WD_Traveler_SettlementBribe");
            if (def == null) return false;

            var traveler = (WorldObject_Traveler_SettlementBribe)WorldObjectMaker.MakeWorldObject(def);
            traveler.Tile = origin.Tile;
            traveler.SetFaction(Faction.OfPlayer);
            traveler.originObject = origin;
            traveler.targetObject = raid;
            traveler.mission = TravelerMission.RaidBribe;
            traveler.bribeKind = WorldObject_Traveler_SettlementBribe.BribeKind.Raid;
            traveler.ticksPerMove = GetWalkingTicksPerMove();
            traveler.travelerStrength = 100f;
            traveler.initialStrength = 100f;
            traveler.targetFaction = targetFaction;
            traveler.askSilver = Mathf.Max(0f, askSilver);
            traveler.paymentItems = paymentItems != null
                ? new List<ThingDefCountClass>(paymentItems)
                : new List<ThingDefCountClass>();
            Find.WorldObjects.Add(traveler);
            traveler.RefreshRapidResponseInterceptPath(true);
            if (traveler.Destroyed)
                return false;

            Find.World.GetComponent<WorldComponent_SpreadManager>()?.AddLog(new SpreadLogEntry(
                "TSA_WD_Log_BribeRaidLaunched".Translate(origin.LabelCap, raid.LabelCap, targetFaction?.Name ?? "?"),
                origin,
                raid) { category = SpreadLogCategory.Diplomacy });
            return true;
        }

        private static void ExecuteSettlementGiftArrival(WorldObject_Traveler_SettlementGift gift)
        {
            if (gift == null) return;

            if (!SettlementGiftUtility.IsGiftStillValid(gift, out var failReason))
            {
                SettlementGiftUtility.RefundPayment(gift, failReason);
                return;
            }

            var settlement = (Settlement)gift.targetObject;
            float silverBudget = SettlementBuyUtility.MarketValueOf(gift.paymentItems);
            var itemsCopy = gift.paymentItems != null
                ? new List<ThingDefCountClass>(gift.paymentItems)
                : new List<ThingDefCountClass>();

            gift.completed = true;
            gift.paymentRefunded = true;
            gift.paymentItems?.Clear();

            Faction giftFaction = settlement.Faction;
            FactionRelationKind beforeKind = WorldActions_Utils.SafeRelationKindWith(
                giftFaction, Faction.OfPlayerSilentFail);
            int goodwillGain = SettlementGiftUtility.ApplyVanillaGiftGoodwill(settlement, itemsCopy);
            FactionRelationKind afterKind = WorldActions_Utils.SafeRelationKindWith(
                giftFaction, Faction.OfPlayerSilentFail);

            FactionSettlementInvestment.AwardFromSilverBudget(
                giftFaction,
                settlement.Tile,
                silverBudget,
                preferFirst: settlement,
                notify: FactionSettlementInvestment.NotifyKind.Gift);

            if (WorldDominationMod.settings?.notifySettlementBuyCompleted ?? WorldDominationSettings.DefNotifySettlementBuyCompleted)
            {
                string factionName = giftFaction?.Name ?? "?";
                string body = "TSA_WD_GiftSettlement_CompletedLetterText".Translate(
                    settlement.LabelCap,
                    factionName,
                    silverBudget.ToString("F0"),
                    (goodwillGain >= 0 ? "+" : "") + goodwillGain.ToString());
                if (beforeKind != afterKind)
                {
                    body += "\n\n" + "TSA_WD_GiftSettlement_CompletedLetterAllegiance".Translate(
                        factionName,
                        beforeKind.GetLabel(),
                        afterKind.GetLabel());
                }
                Find.LetterStack.ReceiveLetter(
                    "TSA_WD_GiftSettlement_CompletedLetterLabel".Translate(),
                    body,
                    LetterDefOf.PositiveEvent,
                    settlement);
            }

            Find.World.GetComponent<WorldComponent_SpreadManager>()?.AddLog(new SpreadLogEntry(
                "TSA_WD_Log_SettlementGiftCompleted".Translate(settlement.LabelCap, settlement.Faction?.Name ?? "?"),
                settlement) { category = SpreadLogCategory.Diplomacy });
        }

        private static void ExecuteSettlementBuyArrival(WorldObject_Traveler_SettlementBuy buy)
        {
            if (buy == null) return;

            if (!SettlementBuyUtility.IsDealStillValid(buy, out var failReason))
            {
                SettlementBuyUtility.RefundPayment(buy, failReason);
                return;
            }

            var settlement = (Settlement)buy.targetObject;
            Faction seller = settlement.Faction;
            string name = settlement.LabelCap;
            int tile = settlement.Tile;
            SettlementTier tier = buy.dealTier;

            float goodsMv = SettlementBuyUtility.MarketValueOf(buy.paymentItems);
            int gwSpent = Mathf.Max(0, buy.pendingGoodwill);
            float silverBudget = goodsMv + gwSpent * SettlementBuyUtility.SilverPerGoodwill;

            // Goodwill was spent at launch; goods travel with the caravan. Consume both on success.
            buy.completed = true;
            buy.paymentRefunded = true;
            buy.paymentItems?.Clear();
            buy.pendingGoodwill = 0;

            // Buying ends any player-ordered road here: refund unbuilt segments as if the order was cancelled.
            CompViralSpread viral = settlement.GetComponent<CompViralSpread>();
            if (viral != null && viral.HasActivePlayerOrderedRoadProject)
                WorldActions_Roads.ClearRoadProject(viral, RoadProjectClearReason.PlayerCancel, seller);

            settlement.Destroy();
            Outpost_EstablishmentRequirements.InvalidateNearbyCountCache();

            FactionSettlementInvestment.AwardFromSilverBudget(
                seller,
                tile,
                silverBudget,
                preferFirst: null,
                notify: FactionSettlementInvestment.NotifyKind.Buy);

            ConquestOpportunityUtility.RegisterSimulatedConquest(tile, name, tier);
            var context = new ConquestOpportunityContext(tile, name, -1, tier, seller, -1, fromSettlementBuy: true);
            Find.WindowStack.Add(new Dialog_OutpostOpportunityChoices(context, allowLeave: false));

            if (WorldDominationMod.settings?.notifySettlementBuyCompleted ?? WorldDominationSettings.DefNotifySettlementBuyCompleted)
            {
                Find.LetterStack.ReceiveLetter(
                    "TSA_WD_BuySettlement_CompleteLetterLabel".Translate(),
                    "TSA_WD_BuySettlement_CompleteLetterText".Translate(name, seller.Name),
                    LetterDefOf.PositiveEvent,
                    new GlobalTargetInfo(tile));
            }

            Find.World.GetComponent<WorldComponent_SpreadManager>()?.AddLog(new SpreadLogEntry(
                "TSA_WD_Log_SettlementBuyCompleted".Translate(name, seller.Name),
                null) { category = SpreadLogCategory.Diplomacy });
        }

        private static void ExecuteExpansion(WorldObject_Traveler traveler)
        {
            var spreadMgr = Find.World.GetComponent<WorldComponent_SpreadManager>();
            string originLabel = traveler.originObject?.LabelCap ?? traveler.Faction?.Name ?? "?";

            if (Find.WorldObjects.AnySettlementAt(traveler.Tile)
                || Outpost_EstablishmentRequirements.TileHasActiveCamp(traveler.Tile))
            {
                spreadMgr?.AddLog(new SpreadLogEntry(
                    "TSA_WD_Log_Expand_SkippedNoValidTile".Translate(originLabel),
                    traveler.originObject));
                return;
            }

            // Final gate: destination may have become blocked (new outpost/settlement) while the caravan was en route.
            var seth = WorldDominationMod.settings;
            if (!TileFinder.IsValidTileForNewSettlement(traveler.Tile)
                || Outpost_EstablishmentRequirements.IsTileBlockedByMinDistanceCached(traveler.Tile)
                || WorldActions_GrowthExpand.IsTargetSaturated(traveler.Tile, traveler.Faction, seth, spreadMgr))
            {
                spreadMgr?.AddLog(new SpreadLogEntry(
                    "TSA_WD_Log_Expand_SkippedNoValidTile".Translate(originLabel),
                    traveler.originObject));
                return;
            }

                Settlement newS = (Settlement)WorldObjectMaker.MakeWorldObject(WorldObjectDefOf.Settlement);
                newS.Tile = traveler.Tile;
                newS.SetFaction(traveler.Faction);
                newS.Name = SettlementNameGenerator.GenerateSettlementName(newS);
                Find.WorldObjects.Add(newS);
            Outpost_EstablishmentRequirements.InvalidateNearbyCountCache();

                var comp = newS.GetComponent<CompViralSpread>();
                if (comp != null)
                {
                    comp.SetState(SettlementTier.T1);
                    comp.strength = traveler.travelerStrength;
                    if (comp.strength < 10f) comp.strength = 10f;
                    comp.CheckTierUpdate();
                if (traveler.isolationPressureExpand)
                    CompViralSpread.ApplyNpcSettlementFoundingShields(newS);
            }
            WorldComponent_SettlementIntel.Get()?.NotifySiteAppearedAfterInit(newS);

            // Always log success when a settlement was placed (comp setup is independent of visibility).
            if (spreadMgr != null)
            {
                string successKey = traveler.isolationPressureExpand
                    ? "TSA_WD_Log_ExpandSuccess_Isolation"
                    : traveler.strategicExpand
                        ? "TSA_WD_Log_ExpandSuccess_Strategic"
                        : "TSA_WD_Log_ExpandSuccess";
                var expandOk = new SpreadLogEntry(
                    successKey.Translate(originLabel, newS.LabelCap),
                    traveler.originObject,
                    newS);
                expandOk.highlightKind = SpreadLogHighlightKind.ExpansionSuccess;
                spreadMgr.AddLog(expandOk);
            }

            TryNotifyNewSettlementFounded(newS);
        }

        private static void TryNotifyNewSettlementFounded(Settlement settlement)
        {
            if (settlement == null || settlement.Tile < 0) return;
            var seth = WorldDominationMod.settings;
            if (seth == null || !seth.notifyNewSettlement) return;
            if (!WD_NotifyProximity.IsWithinPlayerNotificationRadius(settlement.Tile)) return;
            if (!WdPlayerIntel.ShouldNotifyNearbyWorldObject(settlement)) return;
            string factionName = settlement.Faction?.Name ?? "Unknown";
            Find.LetterStack.ReceiveLetter(
                "TSA_WD_Letter_NewSettlement_Label".Translate(),
                "TSA_WD_Letter_NewSettlement_Text".Translate(WdPlayerIntel.LabelForLetter(settlement), factionName),
                LetterDefOf.NeutralEvent,
                WdPlayerIntel.LookTargetsOrNull(settlement));
        }

        private static void ExecuteRoadPaving(WorldObject_Traveler traveler, int previousTileId)
        {
            if (traveler.originObject == null) return;

            var originComp = traveler.originObject.GetComponent<CompViralSpread>();
            PlanetLayer layer = traveler.Tile.Layer;

            if (originComp != null && originComp.roadIsClearing)
            {
                ExecuteRoadRemoval(traveler, previousTileId, originComp, layer);
                return;
            }

            RoadDef plannedRoad = WorldActions_Roads.GetRoadDefForActor(traveler.originObject);
            if (plannedRoad == null) return;

            SettlementTier tier = originComp != null ? originComp.selectedRoadTier : SettlementTier.T1;

            int paveFrom = -1;
            int paveTo = -1;
            bool haveCorridorEdge = originComp?.cachedRoadPathTiles != null
                && WorldActions_Roads.TryGetFirstUnfinishedRoadEdge(originComp.cachedRoadPathTiles, tier, out paveFrom, out paveTo);

            // Prefer the planned corridor edge so shortcuts / waypoint junctions cannot leave a permanent gap.
            if (!haveCorridorEdge)
            {
                if (previousTileId == -1) return;
                paveFrom = previousTileId;
                paveTo = traveler.Tile.tileId;
            }

            // Bridge/water deck: never OverlayRoad asphalt (would replace TSA_WD_StoneBridge and unregister the bridge).
            bool stillNeedsWork = !WorldActions_Roads.IsBridgeOrWaterRoadEdge(paveFrom, paveTo)
                && WorldActions_Roads.ShouldUpgradeRoad(
                    new PlanetTile(paveFrom, layer),
                    new PlanetTile(paveTo, layer),
                plannedRoad
            );

            var manager = Find.World.GetComponent<WorldComponent_SpreadManager>();

            if (stillNeedsWork)
            {
                // ApplyRoadLink silently no-ops on exclusive trenches — cancel instead of redispatch forever.
                if (WorldActions_Roads.RoadEdgeBlockedByExclusiveTrench(paveFrom, paveTo))
                {
                    WorldActions_Roads.CancelRoadProjectBlockedByTrench(traveler.originObject);
                    return;
                }

                WorldActions_Roads.ApplyRoadLink(
                    new PlanetTile(paveTo, layer),
                    new PlanetTile(paveFrom, layer),
                    traveler.originObject
                );
                traveler.MarkConstructionWorkApplied();

                if (manager != null)
                {
                    int remaining = WorldActions_Utils.GetDistanceUncached(traveler.Tile, traveler.pather.destTile.tileId);

                    int workTile = traveler.pather.destTile.tileId;
                    manager.AddLog(new SpreadLogEntry(
                        "TSA_WD_Log_Road_Progress".Translate(
                            traveler.originObject.LabelCap,
                            workTile,
                            remaining
                        ),
                        traveler.originObject,
                        workTile
                    ) { category = SpreadLogCategory.Road });
                }

                Outpost_ConstructionXp.TryGrant(traveler, Outpost_ConstructionXp.XpForRoadTier(tier));

                bool playerRoadProject = traveler.originObject is WorldObject_WD_Outpost
                    || (traveler.originObject is Settlement
                        && (originComp?.playerOrderedRoad == true
                            || ColonyWorldBuildUtility.IsPlayerColonyBuildActor(traveler.originObject)));

                if (playerRoadProject)
                {
                    if (traveler.originObject is WorldObject_WD_Outpost
                        || ColonyWorldBuildUtility.IsPlayerColonyBuildActor(traveler.originObject))
                    Messages.Message("TSA_WD_RoadSegmentComplete".Translate(traveler.originObject.LabelCap), MessageTypeDefOf.PositiveEvent);
                    WorldActions_Roads.RefreshOutpostRoadProjectVisualsAfterSegment(traveler.originObject);
                }
            }
            else
            {
                originComp?.AddStrengthNoTierUpgrade(traveler.travelerStrength);
                // Still advance worksite if corridor says this edge is done but marker was stale.
                if (haveCorridorEdge
                    && (traveler.originObject is WorldObject_WD_Outpost
                        || (traveler.originObject is Settlement
                            && (originComp?.playerOrderedRoad == true
                                || ColonyWorldBuildUtility.IsPlayerColonyBuildActor(traveler.originObject)))))
                {
                    WorldActions_Roads.RefreshOutpostRoadProjectVisualsAfterSegment(traveler.originObject);
                }
            }
        }

        private static void ExecuteRoadRemoval(WorldObject_Traveler traveler, int previousTileId, CompViralSpread originComp, PlanetLayer layer)
        {
            int from = -1;
            int to = -1;
            bool haveCorridorEdge = originComp.cachedRoadPathTiles != null
                && WorldActions_Roads.TryGetFirstRemovableRoadEdge(originComp.cachedRoadPathTiles, out from, out to);

            if (!haveCorridorEdge)
            {
                if (previousTileId == -1) return;
                from = previousTileId;
                to = traveler.Tile.tileId;
            }

            // Bridge teardown is its own mission — land road-removal must not strip deck links.
            bool stillHasRoad = !WorldActions_Roads.IsBridgeOrWaterRoadEdge(from, to)
                && WorldActions_Roads.HasRoadLink(from, to);
            bool playerRoadProject = traveler.originObject is WorldObject_WD_Outpost
                || ColonyWorldBuildUtility.IsPlayerColonyBuildActor(traveler.originObject);

            if (stillHasRoad)
            {
                WorldActions_Roads.RemoveRoadLink(
                    new PlanetTile(from, layer),
                    new PlanetTile(to, layer));

                if (playerRoadProject)
                {
                    Messages.Message("TSA_WD_RoadRemovalSegmentComplete".Translate(traveler.originObject.LabelCap), MessageTypeDefOf.PositiveEvent);
                    WorldActions_Roads.RefreshOutpostRoadProjectVisualsAfterSegment(traveler.originObject);
                }
            }
            else
            {
                originComp.AddStrengthNoTierUpgrade(traveler.travelerStrength);
                if (haveCorridorEdge && playerRoadProject)
                    WorldActions_Roads.RefreshOutpostRoadProjectVisualsAfterSegment(traveler.originObject);
            }
        }

    }
}