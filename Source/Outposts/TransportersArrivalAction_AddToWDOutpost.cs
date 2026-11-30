using System;
using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace TSA_WorldDomination
{
    /// <summary>OE-style: transport pods land directly into a WD outpost (virtual pawns), no caravan stop gate.
    /// During manual defense, pods instead drop onto the temporary battlefield as extra fighters.</summary>
    public class TransportersArrivalAction_AddToWDOutpost : TransportersArrivalAction
    {
        private WorldObject_WD_Outpost outpost;
        /// <summary>Optional defense MapParent chosen at launch when multiple Fight maps are active.</summary>
        private MapParent preferredDefenseSite;

        public override bool GeneratesMap => false;

        /// <summary>Avoid long-event / map-load flow so launching stays on the world layer.</summary>
        public override bool ShouldUseLongEvent(List<ActiveTransporterInfo> transporters, PlanetTile tile) => false;

        public TransportersArrivalAction_AddToWDOutpost() { }

        public TransportersArrivalAction_AddToWDOutpost(WorldObject_WD_Outpost addTo, MapParent defenseSite = null)
        {
            outpost = addTo;
            preferredDefenseSite = defenseSite;
        }

        public override void Arrived(List<ActiveTransporterInfo> transporters, PlanetTile tile)
        {
            List<Thing> list = new List<Thing>();
            if (transporters != null)
            {
                for (int i = 0; i < transporters.Count; i++)
                {
                    foreach (Thing thing in transporters[i].innerContainer)
                    {
                        if (thing != null)
                            list.Add(thing);
                    }
                }
            }

            if (outpost == null || !outpost.Spawned)
            {
                DumpTransporterThingsAsCaravan(list, tile.tileId);
                return;
            }

            // Mid-flight / reinforce: drop onto the active defense map as extras (not into virtual garrison).
            if (outpost.ManualDefenseActive)
            {
                if (TryDropOntoActiveDefense(outpost, list, preferredDefenseSite))
                    return;

                Messages.Message("TSA_WD_OutpostDefense_FrozenDuringManualDefense".Translate(), MessageTypeDefOf.RejectInput, false);
                DumpTransporterThingsAsCaravan(list, outpost.Tile);
                return;
            }

            var humanlikes = new List<Pawn>();
            var mechanoids = new List<Pawn>();
            var animals = new List<Pawn>();
            var nonPawns = new List<Thing>();
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] is Pawn pawn)
                {
                    if (pawn.RaceProps != null && pawn.RaceProps.Humanlike && !OutpostPawnClassificationUtil.IsMechanoidWorker(pawn))
                        humanlikes.Add(pawn);
                    else if (OutpostPawnClassificationUtil.IsMechanoidWorker(pawn))
                        mechanoids.Add(pawn);
                    else
                        animals.Add(pawn);
                }
                else
                    nonPawns.Add(list[i]);
            }

            foreach (Pawn pawn in humanlikes)
            {
                if (pawn.IsPrisonerOfColony)
                {
                    if (outpost.TryHandleArrivingPrisoner(pawn, null))
                    {
                        if (outpost.Prisoners.Contains(pawn))
                            Messages.Message("TSA_WD_Pod_AddedPawn".Translate(pawn.LabelShortCap, outpost.LabelCap), outpost, MessageTypeDefOf.TaskCompletion, true);
                    }
                    continue;
                }

                if (outpost.AddPawn(pawn, null))
                    Messages.Message("TSA_WD_Pod_AddedPawn".Translate(pawn.LabelShortCap, outpost.LabelCap), outpost, MessageTypeDefOf.TaskCompletion, true);
            }

            if (mechanoids.Count > 0)
            {
                int storedMechs = 0;
                for (int i = 0; i < mechanoids.Count; i++)
                {
                    if (outpost.StoreMechanoid(mechanoids[i]))
                        storedMechs++;
                }
                if (storedMechs > 0)
                    Messages.Message("TSA_WD_StoredMechanoids_Message".Translate(storedMechs, outpost.LabelCap), outpost, MessageTypeDefOf.TaskCompletion, false);
            }

            if (animals.Count > 0)
            {
                int stored = 0;
                for (int i = 0; i < animals.Count; i++)
                {
                    if (outpost.StoreAnimalOrVehicle(animals[i]))
                        stored++;
                }

                if (stored > 0)
                    Messages.Message("TSA_WD_StoredTransportPawns_Message".Translate(stored, outpost.LabelCap), outpost, MessageTypeDefOf.TaskCompletion, false);
            }

            bool isWarehouse = Outpost_Production_Utils.IsWarehouseOutpost(outpost.def);
            int storedThings = 0;
            foreach (Thing thing in nonPawns)
            {
                if (thing == null || thing.Destroyed) continue;
                if (OutpostStorageUtility.TryStoreThing(outpost, thing))
                {
                    storedThings++;
                    continue;
                }
                Messages.Message("TSA_WD_PodArrival_ItemNotStored".Translate(thing.Label), MessageTypeDefOf.NeutralEvent);
                OutpostStorageUtility.RefundUnstoredThing(thing);
            }
            if (storedThings > 0)
                Messages.Message(
                    (isWarehouse ? "TSA_WD_Warehouse_PodDeposit" : "TSA_WD_Armory_PodDeposit").Translate(storedThings, outpost.LabelCap),
                    outpost, MessageTypeDefOf.TaskCompletion, false);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref outpost, "wdOutpost");
            Scribe_References.Look(ref preferredDefenseSite, "wdDefenseSite");
        }

        public override FloatMenuAcceptanceReport StillValid(IEnumerable<IThingHolder> pods, PlanetTile destinationTile)
        {
            if (outpost == null || !outpost.Spawned || outpost.Faction != Faction.OfPlayer)
                return false;
            if (outpost.ManualDefenseActive)
            {
                if (!WD_MapComponent_OutpostDefense.HasActiveEncounterFor(outpost))
                    return FloatMenuAcceptanceReport.WithFailMessage("TSA_WD_OutpostDefense_FrozenDuringManualDefense".Translate());
                if (preferredDefenseSite != null && preferredDefenseSite.HasMap)
                    return preferredDefenseSite.Tile == destinationTile;
                return outpost.Tile == destinationTile.tileId;
            }
            return outpost.Tile == destinationTile.tileId;
        }

        /// <summary>Same pattern as Outposts Expanded <c>GetFloatMenuOptions</c>.</summary>
        public static IEnumerable<FloatMenuOption> GetFloatMenuOptions(IEnumerable<IThingHolder> pods, Action<PlanetTile, TransportersArrivalAction> launchAction, WorldObject_WD_Outpost targetOutpost)
        {
            if (targetOutpost == null || !targetOutpost.Spawned || targetOutpost.Faction != Faction.OfPlayer)
                yield break;

            PlanetLayer layer = PlanetSurfaceWorldActions.LayerOf(targetOutpost);
            PlanetTile hubPt = new PlanetTile(targetOutpost.Tile, layer);

            if (!targetOutpost.ManualDefenseActive)
            {
                foreach (var o in TransportersArrivalActionUtility.GetFloatMenuOptions<TransportersArrivalAction_AddToWDOutpost>(
                    () => true,
                    () => new TransportersArrivalAction_AddToWDOutpost(targetOutpost),
                    "TSA_WD_Pod_AddToOutpost".Translate(targetOutpost.LabelCap),
                    launchAction,
                    hubPt,
                    launch => launch()))
                    yield return o;
                yield break;
            }

            var maps = new List<Map>();
            WD_MapComponent_OutpostDefense.CollectActiveMapsFor(targetOutpost, maps);
            if (maps.Count == 0)
                yield break;

            for (int i = 0; i < maps.Count; i++)
            {
                Map m = maps[i];
                if (m?.Parent is not MapParent site || !site.HasMap) continue;
                PlanetTile dest = site.Tile.Valid ? site.Tile : hubPt;
                string tileLabel = site.Tile.Valid ? site.Tile.tileId.ToString() : "?";
                string label = maps.Count == 1
                    ? "TSA_WD_Pod_ReinforceDefense".Translate(targetOutpost.LabelCap)
                    : "TSA_WD_Pod_ReinforceDefenseAtTile".Translate(targetOutpost.LabelCap, tileLabel);
                MapParent captureSite = site;
                foreach (var o in TransportersArrivalActionUtility.GetFloatMenuOptions<TransportersArrivalAction_AddToWDOutpost>(
                    () => captureSite != null && captureSite.HasMap && targetOutpost.ManualDefenseActive,
                    () => new TransportersArrivalAction_AddToWDOutpost(targetOutpost, captureSite),
                    label,
                    launchAction,
                    dest,
                    launch => launch()))
                    yield return o;
            }
        }

        /// <summary>Drop pod contents onto the temporary defense map. Extras return as a caravan on win/loss.</summary>
        private static bool TryDropOntoActiveDefense(WorldObject_WD_Outpost outpost, List<Thing> things, MapParent preferredSite)
        {
            if (outpost == null || things == null || things.Count == 0)
                return false;

            Map map = null;
            if (preferredSite != null && preferredSite.HasMap)
            {
                var tracker = preferredSite.Map.GetComponent<WD_MapComponent_OutpostDefense>();
                if (tracker != null && tracker.IsActiveEncounterFor(outpost))
                    map = preferredSite.Map;
            }
            map ??= WD_MapComponent_OutpostDefense.FindActiveMapFor(outpost);
            if (map == null)
                return false;

            var toDrop = new List<Thing>(things.Count);
            for (int i = 0; i < things.Count; i++)
            {
                Thing thing = things[i];
                if (thing == null || thing.Destroyed) continue;
                thing.holdingOwner?.Remove(thing);
                if (thing is Pawn pawn)
                {
                    if (pawn.Spawned) pawn.DeSpawn();
                    if (pawn.Faction != Faction.OfPlayer)
                        pawn.SetFaction(Faction.OfPlayer);
                }
                toDrop.Add(thing);
            }

            if (toDrop.Count == 0)
                return false;

            IntVec3 dropCell = FindDefenseDropCell(map);
            DropPodUtility.DropThingsNear(dropCell, map, toDrop);
            Messages.Message(
                "TSA_WD_Pod_ReinforcedDefense".Translate(outpost.LabelCap),
                new LookTargets(dropCell, map),
                MessageTypeDefOf.PositiveEvent,
                false);
            CameraJumper.TryJump(new GlobalTargetInfo(dropCell, map));
            return true;
        }

        private static IntVec3 FindDefenseDropCell(Map map)
        {
            IntVec3 cell;
            if (CellFinderLoose.TryGetRandomCellWith(
                    c => c.InBounds(map) && c.Standable(map) && !c.Fogged(map),
                    map,
                    1000,
                    out cell))
                return cell;
            return DropCellFinder.TradeDropSpot(map);
        }

        /// <summary>When reinforce fails mid-flight, dump pod contents as a caravan on the tile.</summary>
        private static void DumpTransporterThingsAsCaravan(List<Thing> things, int tile)
        {
            if (things == null || things.Count == 0) return;
            var pawns = new List<Pawn>();
            for (int i = 0; i < things.Count; i++)
            {
                if (things[i] is not Pawn pawn || pawn.Destroyed) continue;
                pawn.holdingOwner?.Remove(pawn);
                if (pawn.Spawned) pawn.DeSpawn();
                if (pawn.Faction != Faction.OfPlayer)
                    pawn.SetFaction(Faction.OfPlayer);
                pawns.Add(pawn);
            }
            if (pawns.Count == 0) return;

            Caravan caravan = CaravanMaker.MakeCaravan(pawns, Faction.OfPlayer, tile, true);
            if (caravan == null) return;

            for (int i = 0; i < things.Count; i++)
            {
                Thing thing = things[i];
                if (thing == null || thing.Destroyed || thing is Pawn) continue;
                thing.holdingOwner?.Remove(thing);
                caravan.AddPawnOrItem(thing, true);
            }
        }

        /// <summary>Legacy cleanup for non-humanlike pod pawns; kept as a safety fallback for older call sites.</summary>
        private static void VanishPodArrivalPawn(Pawn pawn)
        {
            if (pawn == null || pawn.Destroyed) return;

            VehicleFrameworkOutpostDissolveCompat.TryEjectPawnFromHostingVehicle(pawn);
            if (pawn.Destroyed) return;

            pawn.ownership?.UnclaimAll();
            if (pawn.Spawned) pawn.DeSpawn();
            pawn.holdingOwner?.Remove(pawn);
            if (Find.WorldPawns != null && Find.WorldPawns.Contains(pawn))
                Find.WorldPawns.RemovePawn(pawn);
            if (!pawn.Destroyed)
                pawn.Destroy(DestroyMode.Vanish);
        }
    }
}
