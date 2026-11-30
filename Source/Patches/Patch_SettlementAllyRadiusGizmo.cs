using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace TSA_WorldDomination
{
    /// <summary>
    /// Ally-pull radius on NPC settlements and the player colony; AttackRadius on NPCs only.
    /// Player colony also gets sight hover. Outposts wire AllyRadius via their own gizmos.
    /// </summary>
    public static class Patch_SettlementAllyRadiusGizmo
    {
        public static IEnumerable<Gizmo> GetGizmos(Settlement settlement)
        {
            if (settlement == null || settlement.Destroyed)
                yield break;
            if (settlement.Faction == null)
                yield break;

            if (settlement.Faction.IsPlayer)
            {
                // Same ally-pull disk used when collecting support outposts for colony trench defense.
                foreach (var g in AllyRadiusGizmo.Get(settlement))
                    yield return g;
                foreach (var g in RadiusHoverGizmos.GetSightForPlayerColony(settlement))
                    yield return g;
                yield break;
            }

            if (settlement.GetComponent<CompViralSpread>() == null)
                yield break;

            foreach (var g in AllyRadiusGizmo.Get(settlement))
                yield return g;
            foreach (var g in RadiusHoverGizmos.GetAttackForSettlement(settlement))
                yield return g;
        }
    }
}
