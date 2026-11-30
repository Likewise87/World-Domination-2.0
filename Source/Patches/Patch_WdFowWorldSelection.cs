using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace TSA_WorldDomination
{
    /// <summary>
    /// Keep FoW-hidden world objects out of map click / drag / select-all candidate lists.
    /// Does not patch <see cref="WorldSelector.Select"/> (UI Jump+Select stays free).
    /// </summary>
    public static class Patch_WdFowWorldSelection
    {
        [HarmonyPatch(typeof(GenWorldUI), nameof(GenWorldUI.WorldObjectsUnderMouse))]
        public static class WorldObjectsUnderMouse_Postfix
        {
            public static void Postfix(List<WorldObject> __result)
            {
                if (__result == null || __result.Count == 0) return;
                if (!WdFowDraw.DrawFogForCurrentView) return;
                __result.RemoveAll(WdFowSelection.BlocksSelection);
            }
        }

        [HarmonyPatch(typeof(WorldSelector), "SelectAllMatchingObjectUnderMouseOnScreen")]
        public static class SelectAllMatching_Prefix
        {
            public static bool Prefix(WorldSelector __instance)
            {
                if (!WdFowDraw.DrawFogForCurrentView)
                    return true;

                List<WorldObject> underMouse = __instance.SelectableObjectsUnderMouse().ToList();
                if (underMouse.Count == 0)
                    return false;

                WorldObject seed = underMouse[0];
                Type type = seed.GetType();
                List<WorldObject> all = Find.WorldObjects.AllWorldObjects;
                for (int i = 0; i < all.Count; i++)
                {
                    WorldObject wo = all[i];
                    if (wo == null || wo.Destroyed) continue;
                    if (type != wo.GetType()) continue;
                    if (wo != seed && !wo.AllMatchingObjectsOnScreenMatchesWith(seed)) continue;
                    if (!wo.VisibleToCameraNow()) continue;
                    if (WdFowSelection.BlocksSelection(wo)) continue;
                    __instance.Select(wo);
                }
                return false;
            }
        }

        [HarmonyPatch(typeof(WorldObjectSelectionUtility), nameof(WorldObjectSelectionUtility.MultiSelectableWorldObjectsInScreenRectDistinct))]
        public static class MultiSelectable_Postfix
        {
            public static void Postfix(Rect rect, ref IEnumerable<WorldObject> __result)
            {
                if (__result == null) return;
                if (!WdFowDraw.DrawFogForCurrentView) return;
                __result = __result.Where(wo => !WdFowSelection.BlocksSelection(wo));
            }
        }
    }
}
