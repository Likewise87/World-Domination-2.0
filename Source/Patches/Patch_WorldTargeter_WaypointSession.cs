using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace TSA_WorldDomination
{
    /// <summary>
    /// Shift+RMB while a waypoint session is bound: pop last marker and skip the
    /// vanilla cancel in <see cref="WorldTargeter.ProcessInputEvents"/> (not TargeterUpdate).
    /// </summary>
    [HarmonyPatch(typeof(WorldTargeter), nameof(WorldTargeter.ProcessInputEvents))]
    public static class Patch_WorldTargeter_WaypointSession_RmbUndo
    {
        public static bool Prefix()
        {
            Event ev = Event.current;
            if (ev == null || ev.type != EventType.MouseDown || ev.button != 1)
                return true;
            if (!WdWorldTargeterWaypointSession.IsShiftHeld())
                return true;
            if (!WdWorldTargeterWaypointSession.TryPopLast())
                return true;

            // Swallow RMB so vanilla does not StopTargeting the whole project.
            ev.Use();
            return false;
        }
    }

    /// <summary>Drop the bind whenever targeting actually ends (confirm, Esc, plain RMB).</summary>
    [HarmonyPatch(typeof(WorldTargeter), nameof(WorldTargeter.StopTargeting))]
    public static class Patch_WorldTargeter_WaypointSession_ClearOnStop
    {
        public static void Prefix()
        {
            WdWorldTargeterWaypointSession.Clear();
        }
    }
}
