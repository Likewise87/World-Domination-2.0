using System;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace TSA_WorldDomination
{
    /// <summary>
    /// Establish-dialog Preview Radius: sticky coverage fill, cyan ghost ExpandingIcon,
    /// temporary FoW sight, hide ruins on the tile, and a movable Proceed dialog.
    /// </summary>
    [StaticConstructorOnStartup]
    public static class OutpostEstablishRadiusPreview
    {
        private const float GhostAlpha = 0.40f;
        private const float GhostIconSize = 36f;

        private static readonly Texture2D PreviewButtonIcon =
            ContentFinder<Texture2D>.Get("UI/Commands/ShowAllyRadius", false) ?? BaseContent.BadTex;

        private static bool active;
        private static bool ending;
        private static int tileId = -1;
        private static WorldObjectDef ghostDef;
        private static float radius;
        private static OutpostCoverageFillKind fillKind;
        private static bool accuracyBands;
        private static Func<Window> reopenDialog;
        private static Action continueEstablish;

        /// <summary>While a preview session is active, selection-dialog PostClose must skip conquest reopen / remote clear.</summary>
        public static bool SuppressSelectionPostClose => active;

        public static bool IsActive => active;

        public static Texture2D ButtonIcon => PreviewButtonIcon;

        public static bool TryResolve(
            WorldObjectDef def,
            out float resolvedRadius,
            out OutpostCoverageFillKind kind,
            out bool useAccuracyBands)
        {
            resolvedRadius = 0f;
            kind = OutpostCoverageFillKind.Purple;
            useAccuracyBands = false;
            if (def == null) return false;

            var s = WorldDominationMod.settings;

            if (Outpost_Production_Utils.IsFoodProducerOutpost(def))
            {
                resolvedRadius = s?.maxLogisticsRange ?? WorldDominationSettings.DefMaxLogisticsRange;
                kind = OutpostCoverageFillKind.Green;
                return resolvedRadius > 0f;
            }

            if (Outpost_Production_Utils.IsWarehouseOutpost(def))
            {
                resolvedRadius = s?.warehouseAuraRadiusTiles ?? WorldDominationSettings.DefWarehouseAuraRadiusTiles;
                kind = OutpostCoverageFillKind.Purple;
                return resolvedRadius > 0f;
            }

            if (Outpost_Production_Utils.IsPowerPlantOutpost(def))
            {
                resolvedRadius = s?.maxPowerSupplyRange ?? WorldDominationSettings.DefMaxPowerSupplyRange;
                kind = OutpostCoverageFillKind.Purple;
                return resolvedRadius > 0f;
            }

            if (Outpost_Production_Utils.IsRapidResponseOutpost(def))
            {
                resolvedRadius = RapidResponseUtility.GetConfiguredMaxRangeTiles();
                kind = OutpostCoverageFillKind.Purple;
                return resolvedRadius > 0f;
            }

            if (Outpost_Production_Utils.IsMortarOutpost(def))
            {
                resolvedRadius = Mathf.Max(1f, s?.mortarRange ?? WorldDominationSettings.DefMortarRange);
                kind = OutpostCoverageFillKind.Red;
                useAccuracyBands = true;
                return resolvedRadius > 0f;
            }

            return false;
        }

        /// <summary>Hide defeated settlement / ruins icons on the preview tile while the session is active.</summary>
        public static bool ShouldHideWorldObjectIcon(WorldObject wo)
        {
            if (!active || tileId < 0 || wo == null || wo.Destroyed) return false;
            if (wo.Tile.tileId != tileId) return false;
            // Conquest leave-map uses vanilla DestroyedSettlement; timed WD raze uses WorldObject_WdSettlementRuin.
            return wo is DestroyedSettlement
                || wo is WorldObject_WdSettlementRuin
                || wo is Settlement;
        }

        /// <summary>
        /// Close the selection dialog (caller supplies close), then show fill + ghost + Proceed dialog.
        /// </summary>
        public static void Begin(
            int tile,
            WorldObjectDef def,
            Action closeSelectionDialog,
            Func<Window> reopen,
            Action onContinue)
        {
            if (tile < 0 || def == null || !TryResolve(def, out float r, out OutpostCoverageFillKind kind, out bool bands))
                return;

            EndSession(clearFill: true, clearFow: true);

            active = true;
            ending = false;
            tileId = tile;
            ghostDef = def;
            radius = r;
            fillKind = kind;
            accuracyBands = bands;
            reopenDialog = reopen;
            continueEstablish = onContinue;

            closeSelectionDialog?.Invoke();

            ApplyStickyFill();
            ApplyPreviewFow();
            NotifyRuinIconDirty();
            CameraJumper.TryJump(new GlobalTargetInfo(tile));
            Find.WindowStack.Add(new Dialog_EstablishRadiusProceed(GoBackToSelection, ContinueEstablish));
        }

        public static void DrawGhostIfActive()
        {
            if (!active || ghostDef == null || tileId < 0) return;
            if (!PlanetSurfaceWorldActions.IsPlanetSurfaceLayerSelected()) return;

            var grid = Find.WorldGrid;
            if (grid == null || tileId >= grid.TilesCount) return;

            Vector3 worldPos = grid.GetTileCenter(tileId);
            PlanetLayer layer = PlanetSurfaceWorldActions.WdSurfaceLayer;
            Vector3 origin = layer != null ? layer.Origin : Vector3.zero;
            Camera cam = Find.WorldCamera;
            if (cam == null) return;
            if (Vector3.Dot(worldPos - origin, cam.transform.position - origin) <= 0f)
                return;

            Vector2 screen = GenWorldUI.WorldToUIPosition(worldPos);
            if (screen.x < -40f || screen.y < -40f
                || screen.x > UI.screenWidth + 40f || screen.y > UI.screenHeight + 40f)
                return;

            Texture2D tex = ghostDef.ExpandingIconTexture;
            if (tex == null) return;

            float size = GhostIconSize;
            Rect rect = new Rect(screen.x - size * 0.5f, screen.y - size * 0.5f, size, size);
            Color prev = GUI.color;
            GUI.color = new Color(Color.cyan.r, Color.cyan.g, Color.cyan.b, GhostAlpha);
            GUI.DrawTexture(rect, tex, ScaleMode.ScaleToFit, alphaBlend: true);
            GUI.color = prev;
        }

        private static void ApplyStickyFill()
        {
            PlanetLayer layer = PlanetSurfaceWorldActions.WdSurfaceLayer;
            if (layer == null || tileId < 0) return;
            var center = new PlanetTile(tileId, layer);
            Material hop = fillKind == OutpostCoverageFillKind.Red
                ? WorldOverlayLineMaterials.RadiusRed
                : WorldOverlayLineMaterials.RecruitTradingRadiusRing;
            RadiusFillHoverController.SetStickyHold(true);
            WD_RadiusOverlayMode.DrawOrFill(
                center,
                radius,
                fillKind,
                hop,
                accuracyBands: accuracyBands,
                accuracyBandMaxRange: accuracyBands ? radius : -1f);
        }

        /// <summary>Fresh outpost Awareness (T1 baseline, age 0, no occupants / upgrades), then LOS frac.</summary>
        private static void ApplyPreviewFow()
        {
            if (!WdPlayerIntel.PlayerFogActive || tileId < 0) return;
            var intel = WorldComponent_SettlementIntel.Get();
            if (intel?.TileFow == null) return;

            var seth = WorldDominationMod.settings;
            if (seth == null) return;

            float awareness = seth.GetAttackRangeBaseline(SettlementTier.T1);
            float growth = WorldComponent_SettlementIntel.GetLosGrowthFactor(
                null, seth, Find.World?.GetComponent<WorldComponent_SpreadManager>());
            awareness *= growth;
            if (awareness <= 0f) return;
            float los = awareness * WorldComponent_SettlementIntel.GetLosFrac();

            PlanetLayer layer = PlanetSurfaceWorldActions.WdSurfaceLayer;
            if (layer == null) return;
            intel.TileFow.SetEstablishPreviewDisk(new PlanetTile(tileId, layer), awareness, los);
            intel.ForceRebuildFowDrawCacheNow();
        }

        private static void ClearPreviewFow()
        {
            var intel = WorldComponent_SettlementIntel.Get();
            if (intel?.TileFow == null) return;
            intel.TileFow.ClearEstablishPreviewDisk();
            intel.ForceRebuildFowDrawCacheNow();
        }

        private static void NotifyRuinIconDirty()
        {
            Patch_WdWorldObjectNoExpandingIcon.NotifyIconModeChanged();
        }

        private static void GoBackToSelection()
        {
            if (ending) return;
            ending = true;
            Func<Window> reopen = reopenDialog;
            EndSession(clearFill: true, clearFow: true);
            if (reopen != null)
            {
                Window w = reopen();
                if (w != null)
                    Find.WindowStack.Add(w);
            }
        }

        private static void ContinueEstablish()
        {
            if (ending) return;
            ending = true;
            Action cont = continueEstablish;
            // Keep explored tiles from the peek; drop the temporary clear-LOS disk (real outpost will replace it).
            EndSession(clearFill: true, clearFow: true);
            cont?.Invoke();
        }

        private static void EndSession(bool clearFill, bool clearFow)
        {
            bool wasActive = active;
            active = false;
            ending = false;
            int prevTile = tileId;
            tileId = -1;
            ghostDef = null;
            radius = 0f;
            fillKind = OutpostCoverageFillKind.Purple;
            accuracyBands = false;
            reopenDialog = null;
            continueEstablish = null;
            RadiusFillHoverController.SetStickyHold(false);
            if (clearFill && WD_WorldLayer_OutpostCoverageFill.ClearTarget())
            {
                WorldComponent_WDVisualizerToggle.ClearCoverageFillForceRebuild();
                WorldComponent_WDVisualizerToggle.MarkOutpostCoverageFillDirtyPublic();
            }
            if (clearFow)
                ClearPreviewFow();
            if (wasActive && prevTile >= 0)
                NotifyRuinIconDirty();
        }
    }
}
