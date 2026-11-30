using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace TSA_WorldDomination
{
    /// <summary>
    /// SSoT for Rapid Response / settlement-ambush intercepts that arrive near the raid target
    /// in time to contribute virtual defender strength instead of abort-refunding.
    /// </summary>
    public static class RapidResponseLateAssistUtility
    {
        private static readonly List<WorldObject_Traveler> Scratch = new List<WorldObject_Traveler>(8);

        public static float GetRadiusTiles(WorldDominationSettings seth = null)
        {
            seth ??= WorldDominationMod.settings;
            float r = seth?.rapidResponseLateAssistRadiusTiles
                ?? WorldDominationSettings.DefRapidResponseLateAssistRadiusTiles;
            return Mathf.Max(0f, r);
        }

        /// <summary>
        /// Live <see cref="TravelerMission.RapidResponseIntercept"/> caravans that match the arriving
        /// raider (or are held for this defended site after the quarry despawned) and sit within radius.
        /// </summary>
        public static void CollectAssistingIntercepts(
            WorldObject defendedSite,
            WorldObject_Traveler raider,
            List<WorldObject_Traveler> into,
            float? radiusOverride = null)
        {
            into?.Clear();
            if (into == null || defendedSite == null || defendedSite.Destroyed) return;

            float radius = radiusOverride ?? GetRadiusTiles();
            Faction defFaction = defendedSite.Faction;
            if (defFaction == null) return;

            IReadOnlyList<WorldObject_Traveler> live = WorldObject_Traveler.LiveTravelers;
            for (int i = 0; i < live.Count; i++)
            {
                WorldObject_Traveler rr = live[i];
                if (!IsEligibleAssisting(rr, defendedSite, raider, defFaction, radius))
                    continue;
                into.Add(rr);
            }
        }

        /// <summary>Scratch-backed collect for callers that do not own a list (cleared on next call).</summary>
        public static List<WorldObject_Traveler> CollectAssistingInterceptsScratch(
            WorldObject defendedSite,
            WorldObject_Traveler raider,
            float? radiusOverride = null)
        {
            CollectAssistingIntercepts(defendedSite, raider, Scratch, radiusOverride);
            return Scratch;
        }

        public static bool IsEligibleAssisting(
            WorldObject_Traveler rr,
            WorldObject defendedSite,
            WorldObject_Traveler raider,
            Faction defFaction,
            float radius)
        {
            if (rr == null || rr.Destroyed) return false;
            if (rr.mission != TravelerMission.RapidResponseIntercept) return false;
            if (rr.rapidResponseStrengthRefunded) return false;
            if (rr.travelerStrength <= 0.01f) return false;
            if (defendedSite == null || defendedSite.Destroyed) return false;
            if (defFaction == null) return false;

            if (!MatchesQuarryOrHold(rr, defendedSite, raider))
                return false;
            if (!IsFriendlyToDefender(rr, defFaction))
                return false;

            int dist = WorldActions_Utils.GetDistanceUncached(rr.Tile.tileId, defendedSite.Tile.tileId);
            return dist <= radius;
        }

        /// <summary>
        /// When the quarry despawns before an open-field clash, hold the intercept near the defended
        /// site so raid resolve can consume it instead of full abort-refund.
        /// </summary>
        public static bool TryBeginHold(WorldObject_Traveler rr, WorldObject defendedSite)
        {
            if (rr == null || rr.Destroyed || rr.rapidResponseStrengthRefunded) return false;
            if (rr.mission != TravelerMission.RapidResponseIntercept) return false;
            if (defendedSite == null || defendedSite.Destroyed) return false;
            Faction defFaction = defendedSite.Faction;
            if (defFaction == null || !IsFriendlyToDefender(rr, defFaction)) return false;

            float radius = GetRadiusTiles();
            int dist = WorldActions_Utils.GetDistanceUncached(rr.Tile.tileId, defendedSite.Tile.tileId);
            if (dist > radius) return false;

            rr.lateAssistHeldSite = defendedSite;
            rr.pather?.StopDead();
            return true;
        }

        /// <summary>
        /// Apply defender loss share to assisting intercepts, refund survivors to origin, destroy travelers.
        /// Call after site <c>ApplyDefenderLosses</c> and before the raider is destroyed when possible.
        /// </summary>
        public static void ConsumeAssisting(RaidDefenderSnapshot snap, float defLossPct)
        {
            if (snap?.allies == null || snap.allies.Count == 0) return;
            defLossPct = Mathf.Clamp01(defLossPct);

            for (int i = 0; i < snap.allies.Count; i++)
            {
                RaidContribEntry entry = snap.allies[i];
                if (entry?.obj is not WorldObject_Traveler rr) continue;
                if (rr.Destroyed || rr.mission != TravelerMission.RapidResponseIntercept) continue;
                if (rr.rapidResponseStrengthRefunded) continue;

                float committed = entry.committed > 0f ? entry.committed : rr.travelerStrength;
                float survivors = Mathf.Max(0f, committed * (1f - defLossPct));
                rr.lateAssistHeldSite = null;
                TravelerEndpointUtility.RefundRapidResponseStrength(rr, survivors);
                if (!rr.Destroyed)
                {
                    rr.suppressDestroyedWorldFx = true;
                    rr.Destroy();
                }
            }
        }

        public static bool IsRapidResponseAllyEntry(RaidContribEntry entry)
            => entry?.obj is WorldObject_Traveler t
               && t.mission == TravelerMission.RapidResponseIntercept;

        public static float StrengthForLog(WorldObject wo)
        {
            if (wo is WorldObject_Traveler t)
                return t.Destroyed ? 0f : t.travelerStrength;
            return wo?.GetComponent<CompViralSpread>()?.GetTotalLocalDefensePower() ?? 0f;
        }

        private static bool MatchesQuarryOrHold(
            WorldObject_Traveler rr,
            WorldObject defendedSite,
            WorldObject_Traveler raider)
        {
            if (rr.lateAssistHeldSite != null
                && !rr.lateAssistHeldSite.Destroyed
                && ReferenceEquals(rr.lateAssistHeldSite, defendedSite))
                return true;

            if (raider != null && ReferenceEquals(rr.targetObject, raider))
                return true;

            // Hub Choice destroys the quarry while the dialog is open; hold may not have run yet this tick.
            if (raider != null
                && raider.Destroyed
                && ReferenceEquals(rr.targetObject, raider)
                && ReferenceEquals(raider.targetObject, defendedSite))
                return true;

            return false;
        }

        private static bool IsFriendlyToDefender(WorldObject_Traveler rr, Faction defFaction)
        {
            Faction originFaction = rr.Faction ?? rr.originObject?.Faction;
            if (originFaction == null) return false;
            if (originFaction == defFaction) return true;
            return WorldActions_Utils.SafeRelationKindWith(originFaction, defFaction) == FactionRelationKind.Ally;
        }
    }
}
