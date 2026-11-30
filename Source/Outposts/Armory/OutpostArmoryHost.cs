using System;
using System.Collections.Generic;
using RimWorld.Planet;
using Verse;

namespace TSA_WorldDomination
{
    /// <summary>Outpost armory surface for <see cref="Dialog_OutpostArmory"/> — thin wrap, no behaviour change.</summary>
    public sealed class OutpostArmoryHost : IArmoryHost
    {
        private static readonly List<Thing> EmptyMapThings = new List<Thing>(0);
        private static readonly List<ThingDefCountClass> EmptyStock = new List<ThingDefCountClass>(0);

        public WorldObject_WD_Outpost Outpost { get; }

        public OutpostArmoryHost(WorldObject_WD_Outpost outpost)
        {
            Outpost = outpost;
        }

        private CompOutpostArmory Armory => CompOutpostArmory.Get(Outpost);

        public string LabelCap => Outpost?.LabelCap ?? "";
        public bool Destroyed => Outpost == null || Outpost.Destroyed;
        public WorldObject MessageLookTarget => Outpost;

        public bool CanMutate => OutpostArmoryUtility.CanMutate(Outpost);
        public bool SupportsVirtualFood => true;
        public bool SupportsConvertFood => true;
        public bool SupportsSendLaunch => true;
        public bool SupportsCeAmmo => true;
        public bool SupportsDrugs => true;

        public void CollectListedPawns(List<Pawn> into)
            => OutpostArmoryUtility.AppendArmoryListedPawns(Outpost, into);

        public int ListedPawnGeneration
        {
            get
            {
                int a = Outpost?.Occupants?.Count ?? 0;
                int b = Outpost?.StoredAnimalsAndVehicles?.Count ?? 0;
                int c = Outpost?.StoredMechanoids?.Count ?? 0;
                return a + (b << 10) + (c << 20);
            }
        }

        public IList<ThingDefCountClass> Stock => (IList<ThingDefCountClass>)Armory?.Stock ?? EmptyStock;
        public ThingOwner<Thing> Uniques => Armory?.Uniques;
        public IList<Thing> MapThings => EmptyMapThings;

        public int GetStockCountMatching(ThingDefCountClass row)
            => Armory?.GetStockCountMatching(row) ?? 0;

        public bool CanStoreDef(ThingDef def)
            => OutpostStorageUtility.CanStoreRow(Outpost, def);

        public bool HasDrugStock
        {
            get
            {
                var armory = Armory;
                if (armory == null) return false;
                List<ThingDefCountClass> rows = armory.ArmoryRows();
                for (int i = 0; i < rows.Count; i++)
                {
                    if (OutpostArmoryUtility.IsDrugDef(rows[i]?.thingDef)) return true;
                }
                ThingOwner<Thing> u = armory.Uniques;
                if (u != null)
                {
                    for (int i = 0; i < u.Count; i++)
                    {
                        if (OutpostArmoryUtility.IsDrugDef(u[i]?.def)) return true;
                    }
                }
                return false;
            }
        }

        public bool TryStoreFromPawn(Pawn pawn, Thing thing, int count, out string fail)
            => OutpostArmoryUtility.TryStoreFromPawn(Outpost, pawn, thing, count, out fail);

        public bool TryDestroyFromPawn(Pawn pawn, Thing thing, int count, out string fail)
            => OutpostArmoryUtility.TryDestroyFromPawn(Outpost, pawn, thing, count, out fail);

        public bool TryMoveThingToPawn(Pawn src, Pawn dst, Thing thing, int count, bool toInventory, out string fail)
            => OutpostArmoryUtility.TryMoveThingToPawn(Outpost, src, dst, thing, count, toInventory, out fail);

        public bool TryGiveStockToPawn(Pawn pawn, ThingDefCountClass row, int count, out string fail, bool forceInventory = false)
            => OutpostArmoryUtility.TryGiveStockToPawn(Outpost, pawn, row, count, out fail, forceInventory);

        public bool TryGiveUniqueToPawn(Pawn pawn, Thing thing, out string fail, bool forceInventory = false)
            => OutpostArmoryUtility.TryGiveUniqueToPawn(Outpost, pawn, thing, out fail, forceInventory);

        public bool TryGiveMapThing(Pawn pawn, Thing mapThing, int count, out string fail, bool forceInventory = false)
        {
            fail = "TSA_WD_Armory_FailNotStorable".Translate(mapThing?.LabelCap ?? "?");
            return false;
        }

        public int StripInventoryMatching(Predicate<ThingDef> match, List<Pawn> only, out string fail)
            => OutpostArmoryUtility.StripInventoryMatching(Outpost, match, out fail, only);

        public int TryAutoAssignFood(List<Pawn> targets, out string fail)
            => OutpostArmoryUtility.TryAutoAssignFoodFromStore(Outpost, out fail, targets);

        public int TryAutoAssignAmmo(List<Pawn> targets, out string fail)
            => OutpostArmoryUtility.TryAutoAssignAmmoFromStore(Outpost, out fail, targets);

        public int TryAutoAssignDrugs(List<Pawn> targets, out string fail)
            => OutpostArmoryUtility.TryAutoAssignDrugsFromStore(Outpost, out fail, targets);

        public int TryQuickStripWeapons(List<Pawn> targets, out string fail)
            => OutpostArmoryUtility.TryQuickStripWeapons(Outpost, targets, out fail);

        public int TryQuickStripArmor(List<Pawn> targets, out string fail)
            => OutpostArmoryUtility.TryQuickStripArmor(Outpost, targets, out fail);

        public int TryQuickStripApparel(List<Pawn> targets, out string fail)
            => OutpostArmoryUtility.TryQuickStripApparel(Outpost, targets, out fail);

        public int TryQuickEquip(
            List<Pawn> targets,
            List<ThingDefCountClass> stock,
            List<Thing> uniques,
            out int weapons,
            out int apparel,
            out string fail)
            => OutpostArmoryUtility.TryQuickEquip(Outpost, targets, stock, uniques, out weapons, out apparel, out fail);

        public float StoredFoodNutrition => OutpostFoodConversion.StoredNutrition(Outpost);

        public float ConvertAllStoredFood()
            => OutpostFoodConversion.ConvertRows(Outpost, OutpostFoodConversion.AllFoodRows(Outpost), out _);

        public string TabHeadline => OutpostTranslationUtil.TabHeadline(Outpost, "TSA_WD_Armory_OpenButton");

        public void NotifyChanged()
        {
            Outpost?.NotifyVirtualPawnsChanged();
            Window_OutpostOverview.InvalidateCache();
            Window_AllPlayerGear.InvalidateCache();
        }
    }
}
