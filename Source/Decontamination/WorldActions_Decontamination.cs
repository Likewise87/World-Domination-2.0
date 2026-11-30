using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace TSA_WorldDomination
{
    public static class WorldActions_Decontamination
    {
        /// <summary>Prep ticks for one scrub segment. Uses asphalt (T3) baseline ratio like heavy road work.</summary>
        public static float GetDecontaminationProgressRequiredTicks()
        {
            SettlementTier baselineTier = SettlementTier.T3;
            float baseline = WorldActions_Roads.GetRoadProgressRequiredTicks(baselineTier);
            var s = WorldDominationMod.settings;
            float work = s != null ? s.GetDecontaminationWork() : WorldDominationSettings.DefDecontaminationWork;
            float refWork = s != null
                ? s.GetFallbackRoadWork(baselineTier)
                : WorldDominationSettings.DefFallbackAsphaltRoadWork;
            if (refWork < 1f) refWork = 1f;
            return baseline * (Mathf.Max(1f, work) / refWork);
        }

        public static float GetEstimatedDaysPerSegment(WorldObject_WD_Outpost outpost)
        {
            if (outpost == null) return -1f;
            float workSpeed = WorldActions_Roads.GetRoadProgressWorkSpeed(outpost);
            if (workSpeed < 0.01f) return -1f;
            float ticks = GetDecontaminationProgressRequiredTicks() / workSpeed;
            return ticks / GenDate.TicksPerDay;
        }

        public static float GetExpeditionStrengthCost()
        {
            var s = WorldDominationMod.settings;
            float cost = Mathf.Max(1f, s != null
                ? s.GetDecontaminationExpeditionStrength()
                : WorldDominationSettings.DefDecontaminationExpeditionStrength);
            return s != null ? s.ScaleWorldBuildStrengthCost(cost) : cost;
        }

        /// <summary>Cumulative Construction skill required to launch a decontamination mission.</summary>
        public const int MinConstructionSkill = 10;

        public static int GetMinConstruction()
        {
            return MinConstructionSkill;
        }

        public static float GetMaxRange()
        {
            var s = WorldDominationMod.settings;
            return s != null ? s.maxDecontaminationRange : WorldDominationSettings.DefMaxDecontaminationRange;
        }

        public static float GetMaxRange(WorldObject source)
        {
            float range = GetMaxRange();
            if (source is WorldObject_WD_Outpost wdOutpost)
                range *= 1f + OutpostExpertUtility.GetEngineerConstructionRadiusBonus(wdOutpost);
            return range;
        }

        public static bool HasActiveDecontaminationProject(CompViralSpread comp)
        {
            return comp != null && comp.decontamPlannedTiles != null && comp.decontamPlannedTiles.Count > 0;
        }

        public static bool IsTilePolluted(int tileId)
        {
            var grid = Find.WorldGrid;
            if (grid == null || tileId < 0 || tileId >= grid.TilesCount) return false;
            return grid[tileId].pollution > 0.0001f;
        }

        /// <summary>
        /// Walkable for decontam corridors: land plus open/bridged water.
        /// Do not reuse <see cref="WorldActions_RoadBlocks.IsFlatPathWalkable"/> (land/bridged only).
        /// </summary>
        public static bool IsDecontamPathWalkable(int tileId, PlanetLayer layer = null)
        {
            WorldGrid grid = Find.WorldGrid;
            if (grid == null || tileId < 0 || !grid.InBounds(tileId)) return false;
            layer ??= PlanetSurfaceWorldActions.WdSurfaceLayer ?? grid.Surface;
            if (layer == null) return false;
            if (grid[tileId].WaterCovered) return true;
            PlanetTile pTile = new PlanetTile(tileId, layer);
            return !Find.World.Impassable(pTile);
        }

        public static bool IsValidWorkTile(int tileId)
        {
            // Scrub tiles may host settlements, colonies, or outposts (including the sending site).
            // Do not reuse road-block eligibility, which rejects occupied tiles.
            if (!IsDecontamPathWalkable(tileId)) return false;
            return IsTilePolluted(tileId);
        }

        /// <summary>
        /// Waypoint / destination click eligibility: land or water walkable. Settlements, colonies, and outposts
        /// (including the originating outpost tile) are allowed; pollution is checked when filtering work tiles.
        /// </summary>
        public static bool IsValidPlanNode(int tileId)
        {
            return IsDecontamPathWalkable(tileId);
        }

        /// <summary>
        /// Same success rule as decontam <see cref="WD_PathFollower.StartPath"/>: dry vanilla path, else forced water fallback.
        /// Does not gate on <c>allowCaravansTravelOverWater</c>. Hop-BFS is not reachability.
        /// </summary>
        public static bool CanReachDecontamWorkTile(PlanetTile from, PlanetTile dest)
        {
            if (!from.Valid || !dest.Valid) return false;
            if (from.tileId == dest.tileId) return true;
            if (from.Layer != dest.Layer) return false;

            using (WorldPath path = from.Layer.Pather.FindPath(from, dest, null))
            {
                if (path != null && path.Found && !WorldActions_Roads.RoadBuildingPathTouchesUnbridgedWater(path))
                    return true;
            }

            return TravelerWaterPathing.TryBuildFallbackPath(from, dest, out var waterPath)
                && waterPath != null
                && waterPath.Count > 1;
        }

        /// <summary>
        /// Uniform-cost hop path allowing open water (dest-first). Bounded like road-block hops (max 64).
        /// </summary>
        public static List<int> FindDecontamHopPathDestFirst(int startTileId, int endTileId)
        {
            if (startTileId == endTileId)
                return new List<int> { startTileId };

            WorldGrid grid = Find.WorldGrid;
            PlanetLayer layer = PlanetSurfaceWorldActions.WdSurfaceLayer;
            if (grid == null || layer == null) return null;
            if (!grid.InBounds(startTileId) || !grid.InBounds(endTileId)) return null;

            float direct = grid.ApproxDistanceInTiles(startTileId, endTileId);
            int maxHops = Mathf.Max(8, Mathf.CeilToInt(direct * 3f) + 8);
            if (maxHops > 64) maxHops = 64;

            decontamHopPrev.Clear();
            decontamHopHops.Clear();
            decontamHopQueue.Clear();
            decontamHopClosed.Clear();

            decontamHopQueue.Enqueue(startTileId);
            decontamHopPrev[startTileId] = -1;
            decontamHopHops[startTileId] = 0;
            decontamHopClosed.Add(startTileId);

            bool found = false;
            while (decontamHopQueue.Count > 0)
            {
                int cur = decontamHopQueue.Dequeue();
                if (cur == endTileId)
                {
                    found = true;
                    break;
                }

                int hops = decontamHopHops[cur];
                if (hops >= maxHops)
                    continue;

                decontamHopNeighbors.Clear();
                grid.GetTileNeighbors(cur, decontamHopNeighbors);
                for (int i = 0; i < decontamHopNeighbors.Count; i++)
                {
                    PlanetTile npt = decontamHopNeighbors[i];
                    if (!npt.Valid || npt.Layer != layer) continue;
                    int next = npt.tileId;
                    if (!grid.InBounds(next) || decontamHopClosed.Contains(next)) continue;
                    if (!IsDecontamPathWalkable(next, layer)) continue;

                    decontamHopClosed.Add(next);
                    decontamHopPrev[next] = cur;
                    decontamHopHops[next] = hops + 1;
                    decontamHopQueue.Enqueue(next);
                }
            }

            if (!found || !decontamHopPrev.ContainsKey(endTileId))
                return null;

            var destFirst = new List<int>();
            for (int t = endTileId; t >= 0; t = decontamHopPrev[t])
            {
                destFirst.Add(t);
                if (t == startTileId) break;
            }
            if (destFirst.Count < 1 || destFirst[destFirst.Count - 1] != startTileId)
                return null;
            return destFirst;
        }

        private static readonly Dictionary<int, int> decontamHopPrev = new Dictionary<int, int>(128);
        private static readonly Dictionary<int, int> decontamHopHops = new Dictionary<int, int>(128);
        private static readonly Queue<int> decontamHopQueue = new Queue<int>(128);
        private static readonly HashSet<int> decontamHopClosed = new HashSet<int>();
        private static readonly List<PlanetTile> decontamHopNeighbors = new List<PlanetTile>(8);

        public static List<int> FilterPlannedTilesFromClickedNodes(List<int> clickedNodes)
        {
            var result = new List<int>();
            if (clickedNodes == null || clickedNodes.Count == 0) return result;

            var seen = new HashSet<int>();
            void TryAdd(int tile)
            {
                if (!seen.Add(tile)) return;
                if (IsValidWorkTile(tile))
                    result.Add(tile);
            }

            TryAdd(clickedNodes[0]);

            for (int i = 0; i < clickedNodes.Count - 1; i++)
            {
                int a = clickedNodes[i];
                int b = clickedNodes[i + 1];
                if (a == b) continue;

                List<int> pathDestFirst = FindDecontamHopPathDestFirst(a, b);
                if (pathDestFirst == null || pathDestFirst.Count < 2) continue;
                for (int n = pathDestFirst.Count - 1; n >= 0; n--)
                    TryAdd(pathDestFirst[n]);
            }

            return result;
        }

        public static void ClearDecontaminationProject(CompViralSpread comp)
        {
            if (comp == null) return;
            DestroyActiveDecontaminationCrewsFrom(comp.parent);
            comp.decontamPlannedTiles?.Clear();
            comp.decontamClickedNodes?.Clear();
            comp.decontamCachedPathTiles?.Clear();
            comp.decontamProgress = 0f;
            comp.decontamWorkIndex = 0;
            comp.decontamCachedWorkTile = -1;
            comp.decontamTargetName = string.Empty;
            comp.NotifyDecontaminationCrewReturned();
        }

        public static void DestroyActiveDecontaminationCrewsFrom(WorldObject origin)
        {
            if (origin == null || Find.WorldObjects == null) return;
            var allWo = Find.WorldObjects.AllWorldObjects;
            for (int wi = allWo.Count - 1; wi >= 0; wi--)
            {
                if (allWo[wi] is WorldObject_Traveler t
                    && t.mission == TravelerMission.Decontamination
                    && t.originObject == origin
                    && !t.Destroyed)
                {
                    t.Destroy();
                }
            }
        }

        public static bool HasActiveDecontaminationCrewFrom(WorldObject origin)
        {
            if (origin == null || Find.WorldObjects == null) return false;
            foreach (var wo in Find.WorldObjects.AllWorldObjects)
            {
                if (wo is WorldObject_Traveler t && !t.Destroyed
                    && t.mission == TravelerMission.Decontamination
                    && t.originObject == origin)
                    return true;
            }
            return false;
        }

        public static int GetCurrentWorkTile(CompViralSpread comp)
        {
            if (comp?.decontamPlannedTiles == null) return -1;
            while (comp.decontamWorkIndex < comp.decontamPlannedTiles.Count)
            {
                int tile = comp.decontamPlannedTiles[comp.decontamWorkIndex];
                if (IsValidWorkTile(tile))
                    return tile;
                comp.decontamWorkIndex++;
            }
            return -1;
        }

        public static bool LaunchDecontaminationCrewFromOutpost(WorldObject actor)
        {
            var comp = actor?.GetComponent<CompViralSpread>();
            if (!HasActiveDecontaminationProject(comp)) return false;

            int workTile = GetCurrentWorkTile(comp);
            comp.decontamCachedWorkTile = workTile;
            if (workTile < 0)
            {
                ClearDecontaminationProject(comp);
                return false;
            }

            float cost = GetExpeditionStrengthCost();
            if (WorldActions_Utils.GetCurrentPoolStrength(comp) < cost) return false;

            return SpawnDecontaminationTraveler(actor, workTile, cost, cost);
        }

        /// <summary>
        /// NPC settlements: scrub the closest polluted work tile in range (home tile first when polluted).
        /// Pays up to settings cost without pulling offense below 10; still spawns if paid is 0 (traveler strength 1).
        /// </summary>
        public static bool TryNpcSettlementAutoDecontaminate(WorldObject settlement)
        {
            var comp = settlement?.GetComponent<CompViralSpread>();
            if (comp == null || !comp.IsSettlement) return false;
            if (!WorldActions_Utils.CanNpcWdReactiveAction(settlement.Faction)) return false;
            // Pollution-adapted factions never auto-scrub (lore); independent of the damage-immunity setting.
            if (PollutionImmunity.IsPollutionAdaptedFaction(settlement)) return false;

            var s = WorldDominationMod.settings;
            if (s == null || !s.travelerPollutionDamageEnabled) return false;

            if (comp.DecontamBuilderInField || HasActiveDecontaminationCrewFrom(settlement))
                return false;

            int radius = s.pollutionDamageRadius;
            int workTile = SitePollutionDamage.FindClosestPollutedWorkTile(settlement.Tile, radius);
            if (workTile < 0) return false;

            if (HasActiveDecontaminationProject(comp))
                ClearDecontaminationProject(comp);

            float cost = Mathf.Max(1f, s.npcSettlementDecontaminationStrengthCost);
            const float offenseFloor = 10f;
            float paid = Mathf.Min(cost, Mathf.Max(0f, comp.offensiveStrength - offenseFloor));
            float travelerStr = Mathf.Max(1f, paid);

            if (comp.decontamPlannedTiles == null)
                comp.decontamPlannedTiles = new List<int>();
            if (comp.decontamClickedNodes == null)
                comp.decontamClickedNodes = new List<int>();
            if (comp.decontamCachedPathTiles == null)
                comp.decontamCachedPathTiles = new List<int>();

            comp.decontamPlannedTiles.Clear();
            comp.decontamPlannedTiles.Add(workTile);
            comp.decontamClickedNodes.Clear();
            comp.decontamClickedNodes.Add(workTile);
            comp.decontamCachedPathTiles.Clear();
            comp.decontamWorkIndex = 0;
            comp.decontamProgress = 0f;
            comp.decontamCachedWorkTile = workTile;
            comp.decontamTargetName = string.Empty;

            if (!SpawnDecontaminationTraveler(settlement, workTile, paid, travelerStr))
            {
                ClearDecontaminationProject(comp);
                return false;
            }

            // Same-tile scrub finishes inside Spawn (traveler already gone). Only mark in-field when a crew is traveling.
            if (HasActiveDecontaminationCrewFrom(settlement))
                comp.NotifyDecontaminationCrewDispatched();
            return true;
        }

        private static bool SpawnDecontaminationTraveler(WorldObject origin, int destTile, float deductAmount, float travelerStrength)
        {
            var comp = origin.GetComponent<CompViralSpread>();
            if (comp == null) return false;

            if (deductAmount > 0f)
            {
                if (ColonyStrengthPool.IsColony(comp))
                {
                    if (!ColonyStrengthPool.TryConsume(comp, deductAmount)) return false;
                }
                else
                {
                    comp.strength = Mathf.Max(0f, comp.strength - deductAmount);
                    comp.CheckTierUpdate(false);
                }
            }

            WorldObjectDef def = DefDatabase<WorldObjectDef>.GetNamed("TSA_WD_Traveler_Outpost_Decontamination", false)
                ?? DefDatabase<WorldObjectDef>.GetNamed("TSA_WD_Traveler_Outpost_RoadBlock", false)
                ?? DefDatabase<WorldObjectDef>.GetNamed("TSA_WD_Traveler_Outpost_RoadBuilder", false);
            if (def == null)
            {
                if (deductAmount > 0f)
                    comp.AddStrength(deductAmount);
                return false;
            }

            float strengthOnTraveler = Mathf.Max(1f, travelerStrength);
            WorldObject_Traveler traveler = (WorldObject_Traveler)WorldObjectMaker.MakeWorldObject(def);
            traveler.Tile = origin.Tile;
            traveler.SetFaction(origin.Faction);
            traveler.mission = TravelerMission.Decontamination;
            traveler.originObject = origin;
            traveler.travelerStrength = strengthOnTraveler;
            traveler.initialStrength = strengthOnTraveler;

            Find.WorldObjects.Add(traveler);

            PlanetTile destPt = PlanetSurfaceWorldActions.PlanetTileForWdTravel(destTile, origin);
            // Home-tile / same-tile scrub: StartPath would Arrive+Destroy before this method returns,
            // which callers used to treat as failure and which would leave DecontamBuilderInField stuck.
            if (destPt.tileId == origin.Tile.tileId)
            {
                WorldActions_Traveler.ExecuteArrival(traveler, -1);
                if (traveler != null && !traveler.Destroyed)
                    traveler.Destroy();
                return true;
            }

            traveler.pather.StartPath(destPt);
            if (traveler.Destroyed)
            {
                if (deductAmount > 0f)
                    comp.AddStrength(deductAmount);
                return false;
            }
            return true;
        }

        public static void ExecuteDecontaminationArrival(WorldObject_Traveler traveler)
        {
            if (traveler == null) return;
            WorldObject origin = traveler.originObject;
            var comp = origin?.GetComponent<CompViralSpread>();
            if (comp == null || !HasActiveDecontaminationProject(comp)) return;

            int tile = traveler.Tile.tileId;
            bool pollutedBefore = IsTilePolluted(tile);
            ApplyPollutionReduction(tile);
            if (pollutedBefore)
                Outpost_ConstructionXp.TryGrant(traveler, Outpost_OccupantProgression.EventXpBuildCompleteT3);

            // Stay on this tile until pollution is gone; each visit only removes settings pp.
            if (!IsTilePolluted(tile))
            {
                if (comp.decontamWorkIndex < comp.decontamPlannedTiles.Count
                    && comp.decontamPlannedTiles[comp.decontamWorkIndex] == tile)
                {
                    comp.decontamWorkIndex++;
                }
                else
                {
                    int idx = comp.decontamPlannedTiles.IndexOf(tile);
                    if (idx >= 0)
                        comp.decontamWorkIndex = idx + 1;
                }
            }

            int next = GetCurrentWorkTile(comp);
            comp.decontamCachedWorkTile = next;
            if (next < 0)
                ClearDecontaminationProject(comp);
            else if (next != tile)
                comp.decontamCachedPathTiles?.Clear();
        }

        public static void ApplyPollutionReduction(int tileId)
        {
            var grid = Find.WorldGrid;
            if (grid == null || tileId < 0 || tileId >= grid.TilesCount) return;
            Tile tile = grid[tileId];
            var s = WorldDominationMod.settings;
            float amount = s != null
                ? s.GetDecontaminationPollutionReduction()
                : WorldDominationSettings.DefDecontaminationPollutionReductionPp * 0.01f;
            tile.pollution = Mathf.Clamp01(tile.pollution - amount);
            // Vanilla pollution mesh is region-cached; data change alone does not redraw (same as Toxic Fissure).
            Find.World?.renderer?.Notify_TilePollutionChanged(new PlanetTile(tileId));
            WD_WorldLayer_PollutionOverlay.InvalidateAndDirtyIfActive();
        }
    }
}
