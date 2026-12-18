using RimWorld;
using RimWorld.Planet;
using Verse;

namespace TSA_WorldDomination
{
    /// <summary>Shared clear helpers for road blocks, spike traps, AT turrets, advanced buildings, and player Watch Towers.</summary>
    public static class WorldActions_Fortifications
    {
        public static bool HasFortificationAt(int tileId) =>
            WorldComponent_RoadBlocks.Get()?.HasBlockAt(tileId) == true
            || WorldComponent_SpikeTraps.Get()?.HasTrapAt(tileId) == true
            || AtTurretUtility.TileHasAtTurret(tileId)
            || WorldComponent_AdvancedBuildings.Get()?.HasAt(tileId) == true
            || WorldObject_WD_PlayerWatchTower.FindAt(tileId) != null;

        /// <summary>
        /// AT turret, advanced building, or player Watch Tower on the tile. Road blocks / traps must refuse these tiles
        /// (same mutual exclusion AT eligibility already applies the other way).
        /// </summary>
        public static bool HasWorldObjectAssetAt(int tileId) =>
            AtTurretUtility.TileHasAtTurret(tileId)
            || WorldComponent_AdvancedBuildings.Get()?.HasAt(tileId) == true
            || WorldObject_WD_PlayerWatchTower.FindAt(tileId) != null;

        /// <summary>
        /// True when quests / sites / settlements / outpost founding must not claim this tile
        /// (placed forts, or exclusive trench segments; hub trench roots stay exempt).
        /// </summary>
        public static bool BlocksNewWorldOccupant(int tileId) =>
            tileId >= 0
            && (HasFortificationAt(tileId) || WorldComponent_WdTrenches.HasExclusiveTrenchAt(tileId));

        /// <summary>
        /// Mimics vanilla <see cref="BiomeDef.canBuildBase"/>: Ocean/Lake (and bridged ocean that
        /// stays Ocean) stay invalid even when WD bridges clear <see cref="World.Impassable"/>.
        /// Sea Ice keeps <c>WaterCovered</c> but allows bases — do not use raw WaterCovered here.
        /// </summary>
        public static bool IsWaterBlockedForNewOccupant(int tileId)
        {
            if (tileId < 0) return false;
            WorldGrid grid = Find.WorldGrid;
            if (grid == null || !grid.InBounds(tileId)) return false;
            BiomeDef biome = grid[tileId].PrimaryBiome;
            return biome != null && !biome.canBuildBase;
        }

        /// <summary>
        /// Empty-tile pick for new world objects: no existing WorldObject, no WD fort/trench,
        /// biome must allow a base (bridged Ocean still fails).
        /// </summary>
        public static bool AllowsNewWorldObjectAt(PlanetTile tile)
        {
            if (!tile.Valid) return false;
            if (Find.WorldObjects.AnyWorldObjectAt(tile)) return false;
            int id = tile.tileId;
            if (BlocksNewWorldOccupant(id)) return false;
            if (IsWaterBlockedForNewOccupant(id)) return false;
            return true;
        }

        /// <summary>Refresh FastTileFinder settlement-validity after component forts change (WorldObjects dirty themselves).</summary>
        public static void NotifyTileOccupancyChanged(int tileId)
        {
            if (tileId < 0) return;
            WorldGrid grid = Find.WorldGrid;
            if (grid == null || !grid.InBounds(tileId)) return;
            PlanetLayer layer = PlanetSurfaceWorldActions.WdSurfaceLayer ?? grid.Surface;
            if (layer?.FastTileFinder == null) return;
            layer.FastTileFinder.DirtyTile(new PlanetTile(tileId, layer));
        }

        public static bool TryClearAt(int tileId)
        {
            if (tileId < 0) return false;
            bool cleared = false;
            if (WorldComponent_RoadBlocks.Get()?.TryClear(tileId) == true)
                cleared = true;
            if (WorldComponent_SpikeTraps.Get()?.TryClear(tileId) == true)
                cleared = true;

            WorldObject_AT_Turret turret = AtTurretUtility.FindTurretAt(tileId);
            if (turret != null && !turret.Destroyed)
            {
                turret.suppressDestroyedLetter = true;
                turret.Destroy();
                cleared = true;
            }

            WorldObject_WD_AdvancedBuilding building = WorldComponent_AdvancedBuildings.Get()?.At(tileId);
            if (building != null && !building.Destroyed)
            {
                building.suppressDestroyedLetter = true;
                building.Destroy();
                cleared = true;
            }

            // Quiet Destroy — do not call DestroyTower (combat BuiltFortification log).
            WorldObject_WD_PlayerWatchTower tower = WorldObject_WD_PlayerWatchTower.FindAt(tileId);
            if (tower != null && !tower.Destroyed)
            {
                tower.Destroy();
                cleared = true;
            }

            return cleared;
        }
    }
}
