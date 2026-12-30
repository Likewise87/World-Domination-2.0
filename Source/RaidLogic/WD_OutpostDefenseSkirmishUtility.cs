using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace TSA_WorldDomination
{
    /// <summary>
    /// Soft second chance after a failed simulated auto-resolve: injure some occupants, cut outpost strength,
    /// persist raid context, and reopen the defense choice dialog.
    /// </summary>
    public static class WD_OutpostDefenseSkirmishUtility
    {
        public const float OccupantInjuryFraction = 0.2f;
        public const float DefenderStrengthLossFraction = 0.15f;

        private const string CePackageId = "CETeam.CombatExtended";
        private const float VanillaSharpArmorPenetration = 0.28f;
        private const float VanillaBluntArmorPenetration = 0.18f;
        private const float CeSharpArmorPenetrationMm = 6f;
        private const float CeBluntArmorPenetrationMpa = 16f;

        /// <summary>Armor-aware AA pod wound (single hit, 8-18 severity).</summary>
        public static void ApplyBruiseOrCut(Pawn pawn)
        {
            if (pawn == null || pawn.Dead || pawn.Destroyed) return;
            int injuriesBefore = CountInjuries(pawn);
            ApplyVirtualHit(pawn, Rand.Range(8f, 18f), floorBruise: false);
            ApplyWoundFloorIfNeeded(pawn, injuriesBefore);
        }

        /// <summary>Skirmish / auto-resolve captive wounds: 4-12 mixed hits of 8-18 severity with ±25% variance. Armor is the mitigation.</summary>
        public static void ApplySkirmishInjuries(Pawn pawn)
        {
            if (pawn == null || pawn.Dead || pawn.Destroyed) return;
            int injuriesBefore = CountInjuries(pawn);
            int hits = Rand.RangeInclusive(4, 12);
            for (int i = 0; i < hits; i++)
            {
                if (pawn.Dead || pawn.Destroyed) return;
                float amount = Rand.Range(8f, 18f) * Rand.Range(0.75f, 1.25f);
                ApplyVirtualHit(pawn, amount, floorBruise: false);
            }
            ApplyWoundFloorIfNeeded(pawn, injuriesBefore);
        }

        private static void ApplyWoundFloorIfNeeded(Pawn pawn, int injuriesBefore)
        {
            if (pawn == null || pawn.Dead || pawn.Destroyed) return;
            if (CountInjuries(pawn) > injuriesBefore) return;
            ApplyVirtualHit(pawn, Rand.Range(3f, 5f), floorBruise: true);
        }

        private static void ApplyVirtualHit(Pawn pawn, float amount, bool floorBruise)
        {
            DamageDef dmgDef = floorBruise ? DamageDefOf.Blunt : PickVirtualDamageDef();
            bool ce = ModsConfig.IsActive(CePackageId);
            float armorPenetration = floorBruise
                ? 0f
                : ResolveArmorPenetration(dmgDef, ce);

            Thing? instigator = ce ? pawn : null;
            ThingDef? weapon = ce ? pawn.equipment?.Primary?.def : null;
            // Leave hitPart unset so vanilla coverage can still hit eyes, noses, and digits.
            var dinfo = new DamageInfo(
                dmgDef,
                Mathf.Max(1f, amount),
                armorPenetration,
                instigator: instigator,
                weapon: weapon,
                instigatorGuilty: false);
            pawn.TakeDamage(dinfo);
        }

        private static DamageDef PickVirtualDamageDef()
        {
            float roll = Rand.Value;
            if (roll < 0.34f) return DamageDefOf.Cut;
            if (roll < 0.67f) return DamageDefOf.Stab;
            return DamageDefOf.Blunt;
        }

        private static float ResolveArmorPenetration(DamageDef dmgDef, bool ce)
        {
            bool blunt = dmgDef == DamageDefOf.Blunt;
            if (ce)
                return blunt ? CeBluntArmorPenetrationMpa : CeSharpArmorPenetrationMm;
            return blunt ? VanillaBluntArmorPenetration : VanillaSharpArmorPenetration;
        }

        private static int CountInjuries(Pawn pawn)
        {
            int count = 0;
            List<Hediff>? hediffs = pawn.health?.hediffSet?.hediffs;
            if (hediffs == null) return 0;
            for (int i = 0; i < hediffs.Count; i++)
            {
                if (hediffs[i] is Hediff_Injury)
                    count++;
            }
            return count;
        }

        public static void BeginSkirmishFollowUp(
            WorldObject_Traveler traveler,
            WorldObject_WD_Outpost outpost,
            WorldComponent_SpreadManager manager)
        {
            if (traveler == null || outpost == null || outpost.Destroyed) return;

            int pawnsHurt = ApplyOccupantInjuries(outpost);
            var strengthComp = outpost.GetComponent<CompViralSpread>();
            float strengthBefore = strengthComp?.GetTotalLocalDefensePower() ?? 0f;
            strengthComp?.ReduceStrength(DefenderStrengthLossFraction, allowDemotion: true);
            float strengthLost = Mathf.Max(0f, strengthBefore - (strengthComp?.GetTotalLocalDefensePower() ?? 0f));
            outpost.CapturePendingSkirmishFromTraveler(traveler);
            outpost.SetPendingSkirmishLossSummary(strengthLost, pawnsHurt);

            manager?.AddLog(new SpreadLogEntry(
                "TSA_WD_OutpostDefense_SkirmishLog".Translate(outpost.LabelCap, traveler.Faction?.Name ?? "Unknown"),
                traveler,
                outpost) { category = SpreadLogCategory.Raid });

            Find.LetterStack.ReceiveLetter(
                "TSA_WD_OutpostDefense_SkirmishLetter_Label".Translate(),
                "TSA_WD_OutpostDefense_SkirmishLetter_Text".Translate(outpost.LabelCap, traveler.Faction?.Name ?? "Unknown"),
                LetterDefOf.ThreatBig,
                outpost);

            OpenSkirmishDialog(outpost, manager);
        }

        public static void OpenSkirmishDialog(WorldObject_WD_Outpost outpost, WorldComponent_SpreadManager manager)
        {
            if (outpost == null || outpost.Destroyed || !outpost.PendingSkirmishDefense) return;
            if (DialogAlreadyOpenFor(outpost)) return;

            WorldObject_Traveler traveler = outpost.RecreatePendingSkirmishTraveler();
            if (traveler == null)
            {
                Log.Warning($"[TSA WD] Pending skirmish on {outpost.LabelCap} could not rebuild raid context; clearing.");
                outpost.ClearPendingSkirmishDefense();
                return;
            }

            Find.WindowStack.Add(new Dialog_OutpostDefenseChoice(traveler, outpost, manager, isSkirmishFollowUp: true));
        }

        public static void TryReopenPendingSkirmishDialogs()
        {
            if (Current.ProgramState != ProgramState.Playing) return;
            var worldObjects = Find.WorldObjects?.AllWorldObjects;
            if (worldObjects == null) return;
            var manager = Find.World?.GetComponent<WorldComponent_SpreadManager>();

            for (int i = 0; i < worldObjects.Count; i++)
            {
                if (worldObjects[i] is WorldObject_WD_Outpost outpost
                    && !outpost.Destroyed
                    && outpost.PendingSkirmishDefense
                    && outpost.Faction == Faction.OfPlayer)
                {
                    OpenSkirmishDialog(outpost, manager);
                }
            }
        }

        public static bool DialogAlreadyOpenFor(WorldObject_WD_Outpost outpost)
        {
            if (outpost == null || Find.WindowStack == null) return false;
            var windows = Find.WindowStack.Windows;
            for (int i = 0; i < windows.Count; i++)
            {
                if (windows[i] is Dialog_OutpostDefenseChoice choice && choice.IsForOutpost(outpost))
                    return true;
            }
            return false;
        }

        private static int ApplyOccupantInjuries(WorldObject_WD_Outpost outpost)
        {
            List<Pawn> pool = new List<Pawn>();
            List<Pawn> occupants = outpost.Occupants;
            for (int i = 0; i < occupants.Count; i++)
            {
                Pawn p = occupants[i];
                if (p == null || p.Destroyed || p.Dead) continue;
                if (p.RaceProps == null || !p.RaceProps.Humanlike) continue;
                pool.Add(p);
            }

            if (pool.Count == 0) return 0;

            int hurtCount = Mathf.Max(1, Mathf.CeilToInt(pool.Count * OccupantInjuryFraction));
            hurtCount = Mathf.Min(hurtCount, pool.Count);
            pool.Shuffle();
            for (int i = 0; i < hurtCount; i++)
                ApplySkirmishInjuries(pool[i]);
            outpost.SetOccupantsNeedHealing(true);
            return hurtCount;
        }
    }
}
