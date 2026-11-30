using HarmonyLib;
using RimWorld;
using Verse;

namespace TSA_WorldDomination
{
    /// <summary>Marks <see cref="ColonyStrengthPool"/> dirty when player pawns arrive, leave, or change faction.</summary>
    [HarmonyPatch(typeof(Pawn), nameof(Pawn.SpawnSetup))]
    public static class Patch_Pawn_SpawnSetup_ColonyStrengthPool
    {
        public static void Postfix(Pawn __instance, Map map)
        {
            if (__instance?.Faction == null || !__instance.Faction.IsPlayer) return;
            ColonyStrengthPool.NotifyPawnsChanged(map);
        }
    }

    [HarmonyPatch(typeof(Pawn), nameof(Pawn.DeSpawn))]
    public static class Patch_Pawn_DeSpawn_ColonyStrengthPool
    {
        public static void Prefix(Pawn __instance)
        {
            if (__instance?.Faction == null || !__instance.Faction.IsPlayer) return;
            ColonyStrengthPool.NotifyPawnsChanged(__instance.Map);
        }
    }

    [HarmonyPatch(typeof(Thing), nameof(Thing.SetFaction))]
    public static class Patch_Thing_SetFaction_ColonyStrengthPool
    {
        public static void Prefix(Thing __instance, out Faction __state)
        {
            __state = __instance?.Faction;
        }

        public static void Postfix(Thing __instance, Faction newFaction, Faction __state)
        {
            if (!(__instance is Pawn pawn) || !pawn.Spawned) return;
            bool wasPlayer = __state != null && __state.IsPlayer;
            bool isPlayer = newFaction != null && newFaction.IsPlayer;
            if (wasPlayer == isPlayer) return;
            ColonyStrengthPool.NotifyPawnsChanged(pawn.Map);
        }
    }
}
