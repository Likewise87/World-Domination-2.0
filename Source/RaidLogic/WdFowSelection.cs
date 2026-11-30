using RimWorld.Planet;
using Verse;

namespace TSA_WorldDomination
{
    /// <summary>
    /// World-map click / drag / select-all must not pick FoW-hidden icons.
    /// Does not gate <see cref="WorldSelector.Select"/> (UI jump paths stay free).
    /// </summary>
    public static class WdFowSelection
    {
        /// <summary>
        /// True when player FoW draw is active and this object is in the hide cache.
        /// Dimmed (known, out of LOS) returns false.
        /// </summary>
        public static bool BlocksSelection(WorldObject wo)
        {
            if (wo == null || wo.Destroyed) return false;
            if (!WdFowDraw.DrawFogForCurrentView) return false;
            var intel = WorldComponent_SettlementIntel.Get();
            return intel != null && intel.IsFowHidden(wo);
        }
    }
}
