using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace TSA_WorldDomination
{
    /// <summary>
    /// Player colony strength pool (player side only). Max is derived from colony pawns like
    /// <see cref="WorldObject_WD_Outpost.GetTargetStrength"/>; only the readiness fraction is scribed
    /// (<see cref="CompViralSpread.colonyStrengthReadiness"/>), so pawns moving in or out rescale current
    /// with the max. <see cref="CompViralSpread.offensiveStrength"/> stays zero for NPC planning.
    /// </summary>
    public static class ColonyStrengthPool
    {
        public const int RefreshIntervalTicks = 2500;
        private const float Epsilon = 0.01f;

        private static readonly List<Pawn> CommittedScratch = new List<Pawn>(16);

        public static bool IsColony(CompViralSpread comp) => comp != null && comp.IsPlayerMapSettlement;

        public static CompViralSpread CompFor(WorldObject wo)
        {
            if (!(wo is Settlement s) || s.Faction != Faction.OfPlayer) return null;
            CompViralSpread comp = s.GetComponent<CompViralSpread>();
            return IsColony(comp) ? comp : null;
        }

        public static void MarkDirty(CompViralSpread comp)
        {
            if (comp != null) comp.colonyStrengthDirty = true;
        }

        /// <summary>Pawn spawned / despawned / changed faction on <paramref name="map"/>.</summary>
        public static void NotifyPawnsChanged(Map map)
        {
            if (map == null || Current.ProgramState != ProgramState.Playing) return;
            CompViralSpread comp = CompFor(map.Parent);
            if (comp != null)
            {
                comp.colonyStrengthDirty = true;
                return;
            }
            var clash = map.GetComponent<WD_MapComponent_CaravanClash>();
            if (clash != null && clash.EncounterActive)
                clash.MarkHomeColoniesDirty();
        }

        public static float GetTarget(CompViralSpread comp)
        {
            if (!IsColony(comp)) return 0f;
            EnsureFresh(comp);
            return Mathf.Max(0f, comp.colonyStrengthTargetCache);
        }

        public static float GetReadiness(CompViralSpread comp)
        {
            if (!IsColony(comp)) return 0f;
            EnsureFresh(comp);
            return comp.colonyStrengthReadiness < 0f ? 1f : Mathf.Clamp01(comp.colonyStrengthReadiness);
        }

        public static float GetCurrent(CompViralSpread comp) => GetReadiness(comp) * GetTarget(comp);

        /// <summary>Retain floor for builds: <see cref="WorldDominationSettings.garrisonRetainPct"/> times the colony max.</summary>
        public static float GetRetainFloor(CompViralSpread comp, WorldDominationSettings seth)
        {
            if (seth == null) return 0f;
            return GetTarget(comp) * Mathf.Clamp01(seth.garrisonRetainPct);
        }

        public static float GetAvailableLeavingGarrison(CompViralSpread comp, WorldDominationSettings seth)
            => Mathf.Max(0f, GetCurrent(comp) - GetRetainFloor(comp, seth));

        /// <summary>Raw consume (no retain floor). Fails when the colony has no pawns or not enough strength.</summary>
        public static bool TryConsume(CompViralSpread comp, float cost)
        {
            if (!IsColony(comp)) return false;
            if (cost <= 0f) return true;
            float target = GetTarget(comp);
            if (target <= Epsilon) return false;
            float current = GetReadiness(comp) * target;
            if (current + Epsilon < cost) return false;
            comp.colonyStrengthReadiness = Mathf.Clamp01((current - cost) / target);
            return true;
        }

        public static void Add(CompViralSpread comp, float amount)
        {
            if (!IsColony(comp) || amount <= 0f) return;
            float target = GetTarget(comp);
            if (target <= Epsilon) return;
            comp.colonyStrengthReadiness = Mathf.Clamp01(GetReadiness(comp) + amount / target);
        }

        /// <summary>Auto-resolve loss: removes that fraction of current strength.</summary>
        public static void ApplyLossPct(CompViralSpread comp, float pct)
        {
            if (!IsColony(comp)) return;
            pct = Mathf.Clamp01(pct);
            if (pct <= 0f) return;
            comp.colonyStrengthReadiness = Mathf.Clamp01(GetReadiness(comp) * (1f - pct));
        }

        /// <summary>Deploy budget: current minus colony pawns already committed on live trench maps.</summary>
        public static float GetAvailableForDefense(CompViralSpread comp)
        {
            if (!IsColony(comp)) return 0f;
            float committed = SumCommittedCost(comp.parent);
            return Mathf.Max(0f, GetCurrent(comp) - committed);
        }

        public static float GetDailyRegen(CompViralSpread comp)
        {
            if (!IsColony(comp)) return 0f;
            float target = GetTarget(comp);
            if (target <= Epsilon) return 0f;
            return Mathf.Max(CompViralSpread.OutpostOffensiveRecoveryMinFlat, target * CompViralSpread.OutpostOffensiveRecoveryFraction);
        }

        /// <summary>CompTick every 250 ticks: refresh when dirty or due.</summary>
        public static void TickRare(CompViralSpread comp)
        {
            if (!IsColony(comp)) return;
            EnsureFresh(comp);
        }

        /// <summary>Daily regen, same rate as outpost offensive recovery. Paused while a colony trench fight is live.</summary>
        public static void TickDaily(CompViralSpread comp)
        {
            if (!IsColony(comp)) return;
            if (comp.parent is Settlement s && ColonyTrenchDefenseUtility.HasActiveTrenchClashForColony(s)) return;
            float gain = GetDailyRegen(comp);
            if (gain > 0f) Add(comp, gain);
        }

        private static void EnsureFresh(CompViralSpread comp)
        {
            int now = Find.TickManager?.TicksGame ?? 0;
            if (!comp.colonyStrengthDirty
                && comp.colonyStrengthTargetCache >= 0f
                && now - comp.colonyStrengthTargetTick < RefreshIntervalTicks)
                return;
            if (!(comp.parent is Settlement colony) || colony.Map == null) return;

            comp.colonyStrengthTargetCache = ComputeTarget(colony);
            comp.colonyStrengthTargetTick = now;
            comp.colonyStrengthDirty = false;
            if (comp.colonyStrengthReadiness < 0f)
                comp.colonyStrengthReadiness = 1f;
        }

        private static float ComputeTarget(Settlement colony)
        {
            float sum = 0f;
            Faction player = Faction.OfPlayer;
            IReadOnlyList<Pawn> pawns = colony.Map.mapPawns?.SpawnedPawnsInFaction(player);
            if (pawns != null)
            {
                for (int i = 0; i < pawns.Count; i++)
                {
                    Pawn p = pawns[i];
                    if (!CountsTowardPool(p)) continue;
                    sum += OutpostStrengthBudget.GetPawnCost(p);
                }
            }
            sum += SumCommittedCost(colony);
            return Mathf.Min(sum, WorldObject_WD_Outpost.DefaultOffensiveStrengthCap);
        }

        public static bool CountsTowardPool(Pawn p)
        {
            if (p == null || p.Destroyed || p.Dead) return false;
            if (p.Faction != Faction.OfPlayer) return false;
            if (p.IsPrisonerOfColony) return false;
            if (p.IsQuestLodger()) return false;
            return true;
        }

        private static float SumCommittedCost(WorldObject colony)
        {
            CollectCommittedPawns(colony, CommittedScratch);
            float sum = 0f;
            for (int i = 0; i < CommittedScratch.Count; i++)
                sum += OutpostStrengthBudget.GetPawnCost(CommittedScratch[i]);
            CommittedScratch.Clear();
            return sum;
        }

        /// <summary>Colony-home pawns alive on live colony trench clash maps.</summary>
        public static void CollectCommittedPawns(WorldObject colony, List<Pawn> into)
        {
            into.Clear();
            if (colony == null) return;
            var maps = Current.Game?.Maps;
            if (maps == null) return;
            for (int i = 0; i < maps.Count; i++)
            {
                Map m = maps[i];
                if (m == null || ReferenceEquals(m, (colony as MapParent)?.Map)) continue;
                var clash = m.GetComponent<WD_MapComponent_CaravanClash>();
                if (clash == null || !clash.EncounterActive) continue;
                clash.AppendPawnsWithHome(colony, into);
            }
        }
    }
}
