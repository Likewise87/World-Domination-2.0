using System.Collections.Generic;
using System.Text;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace TSA_WorldDomination
{
    /// <summary>
    /// Rapid Response pods that intercepted a traveler: tag origin + pawns so temp-map teardown
    /// returns living and downed fighters instead of deleting them.
    /// Dest-targeted extras are not registered here.
    /// </summary>
    public static class WdRrInterceptDropUtility
    {
        /// <summary>
        /// Fire-and-forget unescorted cargo: free prisoners/slaves into the world (non-player),
        /// destroy mechanoids. Never forms a player caravan or returns to origin.
        /// </summary>
        public static void DisposeUnescortedDropPodCargo(List<Pawn> pawns)
        {
            if (pawns == null || pawns.Count == 0) return;

            int freed = 0;
            int lostMechs = 0;
            var look = new List<Pawn>();
            for (int i = 0; i < pawns.Count; i++)
            {
                Pawn p = pawns[i];
                if (p == null || p.Destroyed || p.Dead) continue;
                if (p.Spawned) p.DeSpawn();
                p.holdingOwner?.Remove(p);

                if (p.RaceProps?.IsMechanoid == true)
                {
                    lostMechs++;
                    p.Destroy(DestroyMode.Vanish);
                    continue;
                }

                bool captive = p.IsPrisonerOfColony || OutpostPawnIdeologyUtil.IsSlaveHumanlike(p);
                if (p.guest != null)
                    p.guest.SetGuestStatus(null);

                Faction releaseTo = p.HomeFaction;
                if (releaseTo == null || releaseTo.IsPlayer || releaseTo == Faction.OfPlayer)
                    releaseTo = null;
                if (releaseTo != null)
                    p.SetFaction(releaseTo);
                else if (p.Faction == Faction.OfPlayer || p.Faction?.IsPlayer == true)
                    p.SetFaction(null);

                Find.WorldPawns.PassToWorld(p, PawnDiscardDecideMode.Decide);
                if (captive || p.RaceProps?.Humanlike == true)
                    freed++;
                look.Add(p);
            }
            pawns.Clear();

            if (freed <= 0 && lostMechs <= 0) return;
            var sb = new StringBuilder();
            if (freed > 0 && lostMechs > 0)
                sb.Append("TSA_WD_PawnDropPod_UnescortedLostFreedBoth".Translate(freed.ToString(), lostMechs.ToString()));
            else if (freed > 0)
                sb.Append("TSA_WD_PawnDropPod_UnescortedFreed".Translate(freed.ToString()));
            else
                sb.Append("TSA_WD_PawnDropPod_UnescortedLostMechs".Translate(lostMechs.ToString()));
            Find.LetterStack.ReceiveLetter(
                "TSA_WD_PawnDropPod_UnescortedLostLabel".Translate(),
                sb.ToString(),
                LetterDefOf.NegativeEvent,
                look.Count > 0 ? new LookTargets(look) : null);
        }

        public static void RegisterOnMap(Map map, WorldObject origin, IReadOnlyList<Pawn> pawns)
        {
            if (map == null || pawns == null || pawns.Count == 0) return;

            WD_MapComponent_CaravanClash clash = map.GetComponent<WD_MapComponent_CaravanClash>();
            if (clash != null && !clash.IsCampClash)
                clash.RegisterInterceptRrDrop(origin, pawns);

            WD_MapComponent_OutpostDefense defense = map.GetComponent<WD_MapComponent_OutpostDefense>();
            defense?.RegisterInterceptRrDrop(origin, pawns);
        }

        public static bool IsTagged(Map map, Pawn pawn)
        {
            if (map == null || pawn == null) return false;
            WD_MapComponent_CaravanClash clash = map.GetComponent<WD_MapComponent_CaravanClash>();
            if (clash != null && clash.IsInterceptRrTagged(pawn))
                return true;
            WD_MapComponent_OutpostDefense defense = map.GetComponent<WD_MapComponent_OutpostDefense>();
            return defense != null && defense.IsInterceptRrTagged(pawn);
        }

        public static void ReturnPawnsToOrigin(WorldObject origin, List<Pawn> pawns, int fallbackTile, bool unescortedFireAndForget = false)
        {
            if (pawns == null || pawns.Count == 0) return;
            if (unescortedFireAndForget)
            {
                DisposeUnescortedDropPodCargo(pawns);
                return;
            }

            var living = new List<Pawn>();
            for (int i = 0; i < pawns.Count; i++)
            {
                Pawn p = pawns[i];
                if (p == null || p.Destroyed || p.Dead) continue;
                if (p.Spawned) p.DeSpawn();
                p.holdingOwner?.Remove(p);
                living.Add(p);
            }
            pawns.Clear();
            if (living.Count == 0) return;

            WorldObject_WD_Outpost originOutpost = origin as WorldObject_WD_Outpost;
            if (originOutpost != null && !originOutpost.Destroyed)
            {
                // Same contract as dest arrival: frozen outpost cannot accept occupants.
                if (originOutpost.ManualDefenseActive)
                {
                    DumpPawnsAsCaravan(living, originOutpost.Tile.tileId);
                    Messages.Message(
                        "TSA_WD_OutpostDefense_FrozenDuringManualDefense".Translate(),
                        MessageTypeDefOf.RejectInput,
                        false);
                    return;
                }

                var refuseDump = new List<Pawn>();
                for (int i = 0; i < living.Count; i++)
                {
                    Pawn p = living[i];
                    if (p == null || p.Destroyed) continue;
                    // Keep colony prisoners as prisoners (do not SetFaction → colonist then AddPawn).
                    if (originOutpost.TryHandleArrivingPrisoner(p, null))
                    {
                        if (!originOutpost.Prisoners.Contains(p))
                            refuseDump.Add(p);
                        continue;
                    }
                    if (p.Faction != Faction.OfPlayer)
                        p.SetFaction(Faction.OfPlayer);
                    originOutpost.AddPawn(p, null);
                }
                if (refuseDump.Count > 0)
                    DumpPawnsAsCaravan(refuseDump, originOutpost.Tile.tileId);
                return;
            }

            Settlement originSettlement = origin as Settlement;
            if (originSettlement != null
                && originSettlement.Faction == Faction.OfPlayer
                && !originSettlement.Destroyed)
            {
                Map colonyMap = ColonyTrenchDefenseUtility.EnsureColonyMap(originSettlement);
                if (colonyMap != null)
                {
                    ColonyReturnPlacementUtility.PlacePawnsOnColonyMap(colonyMap, living);
                    return;
                }
            }

            MapParent originColony = origin as MapParent;
            if (originColony != null && !originColony.Destroyed && originColony.HasMap)
            {
                ColonyReturnPlacementUtility.PlacePawnsOnColonyMap(originColony.Map, living);
                return;
            }

            int tile = fallbackTile;
            if (origin != null && !origin.Destroyed)
                tile = origin.Tile.tileId;
            if (tile < 0 || !Find.WorldGrid.InBounds(tile))
                tile = Find.AnyPlayerHomeMap?.Tile.tileId ?? tile;
            if (tile >= 0 && Find.WorldGrid.InBounds(tile))
                CaravanMaker.MakeCaravan(living, Faction.OfPlayer, tile, true);
        }

        /// <summary>
        /// Return pawns grouped by per-pawn home (colony trench with lending outposts).
        /// Pawns without a home entry go to <paramref name="defaultOrigin"/>.
        /// </summary>
        public static void ReturnPawnsByHome(
            WorldObject defaultOrigin,
            IReadOnlyList<Pawn> pawns,
            IReadOnlyDictionary<Pawn, WorldObject> homes,
            int fallbackTile)
        {
            if (pawns == null || pawns.Count == 0) return;
            var byHome = new Dictionary<WorldObject, List<Pawn>>();
            var noHome = new List<Pawn>();
            for (int i = 0; i < pawns.Count; i++)
            {
                Pawn p = pawns[i];
                if (p == null) continue;
                WorldObject home = null;
                if (homes != null && homes.TryGetValue(p, out WorldObject h) && h != null && !h.Destroyed)
                    home = h;
                if (home == null || home == defaultOrigin)
                {
                    noHome.Add(p);
                    continue;
                }
                if (!byHome.TryGetValue(home, out List<Pawn> list))
                    byHome[home] = list = new List<Pawn>();
                list.Add(p);
            }

            foreach (KeyValuePair<WorldObject, List<Pawn>> kv in byHome)
            {
                if (kv.Key is WorldObject_WD_Outpost outpost)
                    ReturnSupportPawnsToOutpost(outpost, kv.Value);
                else
                    ReturnPawnsToOrigin(kv.Key, kv.Value, fallbackTile);
            }
            if (noHome.Count > 0)
                ReturnPawnsToOrigin(defaultOrigin, noHome, fallbackTile);
        }

        /// <summary>Lent occupants / stored transport / mechs back to their donor outpost without touching ManualDefenseActive.</summary>
        public static void ReturnSupportPawnsToOutpost(WorldObject_WD_Outpost outpost, List<Pawn> pawns)
        {
            if (outpost == null || pawns == null) return;
            var refuse = new List<Pawn>();
            for (int i = 0; i < pawns.Count; i++)
            {
                Pawn p = pawns[i];
                if (p == null || p.Destroyed || p.Dead) continue;
                p.GetCaravan()?.RemovePawn(p);
                if (p.Spawned) p.DeSpawn();
                p.holdingOwner?.Remove(p);
                bool ok;
                if (OutpostPawnClassificationUtil.IsMechanoidWorker(p))
                    ok = outpost.StoreMechanoid(p, null);
                else if (p.RaceProps?.Humanlike == true && !VehicleFrameworkOutpostDissolveCompat.IsVehicleFrameworkVehiclePawn(p))
                    ok = outpost.ReturnDefenseSupportPawns(new List<Pawn> { p }) > 0;
                else
                    ok = outpost.StoreAnimalOrVehicle(p, null);
                if (!ok) refuse.Add(p);
            }
            pawns.Clear();
            if (refuse.Count > 0)
                DumpPawnsAsCaravan(refuse, outpost.Tile.tileId);
        }

        public static void DumpPawnsAsCaravan(IReadOnlyList<Pawn> pawns, int tile)
        {
            if (pawns == null || pawns.Count == 0) return;
            var living = new List<Pawn>();
            for (int i = 0; i < pawns.Count; i++)
            {
                Pawn p = pawns[i];
                if (p == null || p.Destroyed || p.Dead) continue;
                if (p.Spawned) p.DeSpawn();
                p.holdingOwner?.Remove(p);
                // Prisoners stay guest-of-colony; forcing player faction would promote them to colonists.
                if (!p.IsPrisonerOfColony && p.Faction != Faction.OfPlayer)
                    p.SetFaction(Faction.OfPlayer);
                living.Add(p);
            }
            if (living.Count == 0) return;
            if (tile < 0 || !Find.WorldGrid.InBounds(tile))
                tile = Find.AnyPlayerHomeMap?.Tile.tileId ?? 0;
            CaravanMaker.MakeCaravan(living, Faction.OfPlayer, tile, true);
        }
    }
}
