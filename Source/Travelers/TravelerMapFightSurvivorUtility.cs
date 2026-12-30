using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace TSA_WorldDomination
{
    /// <summary>
    /// Live-map attacker survivor counts for clash / outpost defense restore.
    /// MapRemoved must not recount pawns; latch while the map is still live.
    /// </summary>
    public static class TravelerMapFightSurvivorUtility
    {
        public static int CountClashEnemyCombatants(Map map, Faction enemyFaction)
        {
            if (map?.mapPawns?.AllPawnsSpawned == null || enemyFaction == null) return 0;
            int n = 0;
            foreach (Pawn p in map.mapPawns.AllPawnsSpawned)
            {
                if (WD_TempEncounterAerialLeaveUtility.IsCombatIneffective(p)) continue;
                if (p.Faction != enemyFaction) continue;
                n++;
            }
            return n;
        }

        public static int CountOutpostRaidCombatants(Map map)
        {
            if (map?.mapPawns?.AllPawnsSpawned == null || Faction.OfPlayer == null) return 0;
            int n = 0;
            foreach (Pawn p in map.mapPawns.AllPawnsSpawned)
            {
                if (WD_TempEncounterAerialLeaveUtility.IsCombatIneffective(p)) continue;
                if (p.Faction == null || !p.HostileTo(Faction.OfPlayer)) continue;
                n++;
            }
            return n;
        }

        public static float ScaleStoredStrength(float storedStrength, int remaining, int spawned)
        {
            if (spawned <= 0) return Mathf.Max(0f, storedStrength);
            float ratio = Mathf.Clamp01(remaining / (float)spawned);
            return Mathf.Max(0f, storedStrength) * ratio;
        }
    }
}
