using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace TSA_WorldDomination
{
    /// <summary>
    /// Session binder for world-build polyline / multi-tile designators.
    /// Bound list is owned by the active <see cref="RimWorld.Planet.WorldTargeter"/> action;
    /// Shift+RMB pops the last marker without cancelling targeting.
    /// </summary>
    public static class WdWorldTargeterWaypointSession
    {
        private static List<int> nodes;
        private static Action onChanged;

        public static bool IsBound => nodes != null;

        public static void Bind(List<int> sessionNodes, Action changed)
        {
            nodes = sessionNodes;
            onChanged = changed;
        }

        public static void Clear()
        {
            nodes = null;
            onChanged = null;
        }

        public static bool Contains(int tileId)
        {
            if (nodes == null || nodes.Count == 0) return false;
            return nodes.Contains(tileId);
        }

        /// <summary>
        /// Remove the last session marker. Returns true when a marker was removed
        /// (caller should swallow the RMB cancel for this frame).
        /// </summary>
        public static bool TryPopLast()
        {
            if (nodes == null || nodes.Count == 0) return false;
            nodes.RemoveAt(nodes.Count - 1);
            onChanged?.Invoke();
            Messages.Message(
                "TSA_WD_RoadWaypointRemoved".Translate(nodes.Count),
                MessageTypeDefOf.TaskCompletion,
                false);
            return true;
        }

        public static bool IsShiftHeld()
        {
            return Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)
                || (Event.current != null && Event.current.shift);
        }
    }
}
