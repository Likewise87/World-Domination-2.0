using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace TSA_WorldDomination
{
    /// <summary>
    /// Session FoW overlay. Draw uses player discovery when Settlement Intel is on.
    /// Debug may turn <see cref="ShowFogOfWar"/> off to see the full map while inspecting.
    /// </summary>
    public static class WdFowDraw
    {
        public const float DimAlphaMul = 0.40f;

        /// <summary>Session toggle (default on). Debug may turn off to see full map while inspecting.</summary>
        public static bool ShowFogOfWar = true;

        /// <summary>
        /// Tracking/explore gate: Settlement Intel kill+gate on and session FoW draw enabled.
        /// Keep true while the player toggle is off so caravan/airborne explore and sight disks still run.
        /// </summary>
        public static bool IsActive =>
            ShowFogOfWar
            && WorldComponent_SettlementIntel.IsGateConfigured();

        /// <summary>
        /// Whether the current view should hide/draw FoW tiles and icons.
        /// Requires <see cref="WorldDominationSettings.intelPlayerFogOfWar"/> when the gate is on.
        /// </summary>
        public static bool DrawFogForCurrentView
        {
            get
            {
                if (!IsActive) return false;
                var seth = WorldDominationMod.settings;
                return seth == null || seth.intelPlayerFogOfWar;
            }
        }

        /// <summary>Faction whose discovery / explored tiles drive the overlay (always the player).</summary>
        public static Faction EffectiveViewFaction => Faction.OfPlayerSilentFail;

        public static bool IsFowTarget(WorldObject wo)
        {
            if (wo == null || wo.Destroyed) return false;
            if (wo is Settlement) return true;
            if (wo is WorldObject_WD_Outpost) return true;
            if (wo is WorldObject_AT_Turret) return true;
            if (wo is WorldObject_WD_PlayerWatchTower) return true;
            if (wo is WorldObject_WD_AdvancedBuilding) return true;
            if (wo is WorldObject_WdSettlementRuin) return true;
            if (wo is WorldObject_Traveler t)
                return !WorldObject_Traveler.IsShellMission(t.mission);
            return false;
        }

        /// <summary>
        /// Tile overlays that are not WorldObjects (traps / road blocks / trench edges):
        /// hide on fully black (unexplored) tiles when FoW is active.
        /// </summary>
        public static bool ShouldDrawTileOverlay(int tileId)
        {
            if (!DrawFogForCurrentView) return true;
            if (tileId < 0) return false;
            var intel = WorldComponent_SettlementIntel.Get();
            if (intel?.TileFow == null) return true;
            return intel.TileFow.IsTileExploredForView(tileId);
        }

        public static void SetShowFogOfWar(bool enabled)
        {
            if (ShowFogOfWar == enabled) return;
            ShowFogOfWar = enabled;
            var intel = WorldComponent_SettlementIntel.Get();
            intel?.InvalidateFowDrawCache();
            intel?.NotifyTileFowViewChanged();
            Patch_WdWorldObjectNoExpandingIcon.NotifyIconModeChanged();
        }

        public static void ClearIfGateOff()
        {
            if (!WorldComponent_SettlementIntel.IsGateConfigured() && !ShowFogOfWar)
                SetShowFogOfWar(true);
        }

        /// <summary>Multiply alpha when dimmed. Cache read only.</summary>
        public static Color ApplyIconColor(WorldObject wo, Color c)
        {
            // Cache read only on draw path.
            if (wo == null || !DrawFogForCurrentView) return c;
            var intel = WorldComponent_SettlementIntel.Get();
            if (intel == null || !intel.IsFowDimmed(wo)) return c;
            c.a *= DimAlphaMul;
            return c;
        }
    }
}
