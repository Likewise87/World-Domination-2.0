using System;
using System.Collections.Generic;
using RimWorld.Planet;
using Verse;

namespace TSA_WorldDomination
{
    /// <summary>
    /// Stock + pawn surface for <see cref="Dialog_OutpostArmory"/> (outpost CompOutpostArmory or colony map haulables).
    /// </summary>
    public interface IArmoryHost
    {
        string LabelCap { get; }
        bool Destroyed { get; }
        WorldObject MessageLookTarget { get; }

        bool CanMutate { get; }
        bool SupportsVirtualFood { get; }
        bool SupportsConvertFood { get; }
        bool SupportsSendLaunch { get; }
        bool SupportsCeAmmo { get; }
        bool SupportsDrugs { get; }

        void CollectListedPawns(List<Pawn> into);
        int ListedPawnGeneration { get; }

        IList<ThingDefCountClass> Stock { get; }
        ThingOwner<Thing> Uniques { get; }
        /// <summary>Live map stacks (colony). Not owned by a ThingOwner; give via <see cref="TryGiveMapThing"/>.</summary>
        IList<Thing> MapThings { get; }
        int GetStockCountMatching(ThingDefCountClass row);
        bool CanStoreDef(ThingDef def);
        bool HasDrugStock { get; }

        bool TryStoreFromPawn(Pawn pawn, Thing thing, int count, out string fail);
        bool TryDestroyFromPawn(Pawn pawn, Thing thing, int count, out string fail);
        bool TryMoveThingToPawn(Pawn src, Pawn dst, Thing thing, int count, bool toInventory, out string fail);
        bool TryGiveStockToPawn(Pawn pawn, ThingDefCountClass row, int count, out string fail, bool forceInventory = false);
        bool TryGiveUniqueToPawn(Pawn pawn, Thing thing, out string fail, bool forceInventory = false);
        /// <summary>SplitOff/equip from a live map stack. Count is clamped; leftover stays on the map.</summary>
        bool TryGiveMapThing(Pawn pawn, Thing mapThing, int count, out string fail, bool forceInventory = false);

        int StripInventoryMatching(Predicate<ThingDef> match, List<Pawn> only, out string fail);
        int TryAutoAssignFood(List<Pawn> targets, out string fail);
        int TryAutoAssignAmmo(List<Pawn> targets, out string fail);
        int TryAutoAssignDrugs(List<Pawn> targets, out string fail);
        int TryQuickStripWeapons(List<Pawn> targets, out string fail);
        int TryQuickStripArmor(List<Pawn> targets, out string fail);
        int TryQuickStripApparel(List<Pawn> targets, out string fail);
        int TryQuickEquip(
            List<Pawn> targets,
            List<ThingDefCountClass> stock,
            List<Thing> uniques,
            out int weapons,
            out int apparel,
            out string fail);

        float StoredFoodNutrition { get; }
        float ConvertAllStoredFood();

        string TabHeadline { get; }
        void NotifyChanged();
    }
}
