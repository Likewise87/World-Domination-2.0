using System;
using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Verse.AI;

namespace TSA_WorldDomination
{
    /// <summary>
    /// Colony map armory for <see cref="Dialog_OutpostArmory"/>: stock is live haulables;
    /// equip and unequip are instant (SplitOff / GenPlace). No virtual food or Send.
    /// </summary>
    public sealed class ColonyArmoryHost : IArmoryHost
    {
        private static readonly List<ThingDefCountClass> EmptyStock = new List<ThingDefCountClass>(0);
        private readonly List<Thing> mapThings = new List<Thing>(64);
        private readonly List<Pawn> listedScratch = new List<Pawn>(32);
        private int listedGen;
        private int stockGen;

        public Settlement Colony { get; }

        public ColonyArmoryHost(Settlement colony)
        {
            Colony = colony;
            RebuildMapThings();
        }

        public string LabelCap => Colony?.LabelCap ?? "";
        public bool Destroyed => Colony == null || Colony.Destroyed || Colony.Map == null;
        public WorldObject MessageLookTarget => Colony;

        public bool CanMutate => !Destroyed;
        public bool SupportsVirtualFood => false;
        public bool SupportsConvertFood => false;
        public bool SupportsSendLaunch => false;
        public bool SupportsCeAmmo => true;
        public bool SupportsDrugs => true;

        public void CollectListedPawns(List<Pawn> into)
        {
            into?.Clear();
            if (into == null || Colony?.Map == null) return;
            ColonyTrenchDefenseUtility.CollectImmediateTransferCandidates(Colony.Map, into);
        }

        public int ListedPawnGeneration
        {
            get
            {
                listedScratch.Clear();
                CollectListedPawns(listedScratch);
                int n = listedScratch.Count;
                listedScratch.Clear();
                return n + (listedGen << 16);
            }
        }

        public IList<ThingDefCountClass> Stock => EmptyStock;
        public ThingOwner<Thing> Uniques => null;
        public IList<Thing> MapThings
        {
            get
            {
                RebuildMapThingsIfNeeded();
                return mapThings;
            }
        }

        public int GetStockCountMatching(ThingDefCountClass row) => 0;

        public bool CanStoreDef(ThingDef def) => def != null && OutpostArmoryUtility.IsArmoryItem(def);

        public bool HasDrugStock
        {
            get
            {
                RebuildMapThingsIfNeeded();
                for (int i = 0; i < mapThings.Count; i++)
                {
                    if (OutpostArmoryUtility.IsDrugDef(mapThings[i]?.def)) return true;
                }
                return false;
            }
        }

        public bool TryStoreFromPawn(Pawn pawn, Thing thing, int count, out string fail)
        {
            fail = null;
            if (!CanMutate) { fail = "TSA_WD_Armory_FailManualDefense".Translate(); return false; }
            if (pawn == null || thing == null || thing.Destroyed) return false;
            if (!CanStoreDef(thing.def))
            {
                fail = "TSA_WD_Armory_FailNotStorable".Translate(thing.LabelCap);
                return false;
            }

            EndJob(pawn);
            Thing detached = OutpostArmoryUtility.TryTakeFromPawn(pawn, thing, count, out fail);
            if (detached == null) return false;
            if (!PlaceNear(pawn, detached))
            {
                fail = "TSA_WD_Armory_FailNotStorable".Translate(detached.LabelCap);
                bool restored = pawn.inventory?.innerContainer != null
                    && pawn.inventory.innerContainer.TryAdd(detached, true);
                if (!restored && !detached.Destroyed)
                    detached.Destroy(DestroyMode.Vanish);
                return false;
            }
            NotifyChanged();
            return true;
        }

        public bool TryDestroyFromPawn(Pawn pawn, Thing thing, int count, out string fail)
        {
            fail = null;
            if (!CanMutate) { fail = "TSA_WD_Armory_FailManualDefense".Translate(); return false; }
            EndJob(pawn);
            Thing detached = OutpostArmoryUtility.TryTakeFromPawn(pawn, thing, count, out fail);
            if (detached == null) return false;
            if (!detached.Destroyed) detached.Destroy(DestroyMode.Vanish);
            NotifyChanged();
            return true;
        }

        public bool TryMoveThingToPawn(Pawn src, Pawn dst, Thing thing, int count, bool toInventory, out string fail)
        {
            fail = null;
            if (!CanMutate) { fail = "TSA_WD_Armory_FailManualDefense".Translate(); return false; }
            if (src == null || dst == null || thing == null || thing.Destroyed || count <= 0) return false;
            if (!toInventory && !OutpostArmoryUtility.IsEquipSlotDef(thing.def))
            {
                fail = "TSA_WD_Armory_FailNotEquippable".Translate(thing.LabelCap);
                return false;
            }

            EndJob(src);
            EndJob(dst);
            count = OutpostArmoryUtility.ClampAssignCount(dst, thing.def, count, toInventory);
            if (count <= 0)
            {
                fail = OutpostArmoryUtility.NoCapacityReason(dst, thing.def);
                return false;
            }
            if (!OutpostArmoryUtility.CanReceiveThing(dst, thing, out fail, toInventory))
                return false;

            Thing detached = OutpostArmoryUtility.TryTakeFromPawn(src, thing, count, out fail);
            if (detached == null) return false;
            if (TryWearOrStow(dst, detached, toInventory, out fail))
            {
                NotifyChanged();
                return true;
            }
            PlaceNear(src, detached);
            return false;
        }

        public bool TryGiveStockToPawn(Pawn pawn, ThingDefCountClass row, int count, out string fail, bool forceInventory = false)
        {
            fail = "TSA_WD_Armory_FailNotStorable".Translate(row?.thingDef?.LabelCap ?? "?");
            return false;
        }

        public bool TryGiveUniqueToPawn(Pawn pawn, Thing thing, out string fail, bool forceInventory = false)
        {
            fail = null;
            return TryGiveMapThing(pawn, thing, thing?.stackCount > 0 ? thing.stackCount : 1, out fail, forceInventory);
        }

        public bool TryGiveMapThing(Pawn pawn, Thing mapThing, int count, out string fail, bool forceInventory = false)
        {
            fail = null;
            if (!CanMutate) { fail = "TSA_WD_Armory_FailManualDefense".Translate(); return false; }
            if (pawn == null || mapThing == null || mapThing.Destroyed || !mapThing.Spawned || count <= 0)
                return false;
            if (!OutpostArmoryUtility.CanReceiveThing(pawn, mapThing, out fail, forceInventory))
                return false;

            count = OutpostArmoryUtility.ClampAssignCount(pawn, mapThing.def, count, forceInventory);
            if (count <= 0)
            {
                fail = OutpostArmoryUtility.NoCapacityReason(pawn, mapThing.def);
                return false;
            }

            EndJob(pawn);
            Map map = mapThing.Map;
            IntVec3 cell = mapThing.Position;
            Thing taken = mapThing.stackCount > count ? mapThing.SplitOff(count) : mapThing;
            if (taken == null || taken.Destroyed) return false;
            if (taken.Spawned) taken.DeSpawn();

            if (TryWearOrStow(pawn, taken, forceInventory, out fail))
            {
                NotifyChanged();
                return true;
            }

            if (!taken.Destroyed && map != null)
                GenPlace.TryPlaceThing(taken, cell, map, ThingPlaceMode.Near);
            return false;
        }

        public int StripInventoryMatching(Predicate<ThingDef> match, List<Pawn> only, out string fail)
        {
            fail = null;
            if (!CanMutate) { fail = "TSA_WD_Armory_FailManualDefense".Translate(); return 0; }
            if (match == null) return 0;
            int moved = 0;
            List<Pawn> pawns = only;
            if (pawns == null)
            {
                listedScratch.Clear();
                CollectListedPawns(listedScratch);
                pawns = listedScratch;
            }
            for (int i = 0; i < pawns.Count; i++)
            {
                Pawn p = pawns[i];
                if (p?.inventory?.innerContainer == null) continue;
                var snap = new List<Thing>(p.inventory.innerContainer);
                for (int j = 0; j < snap.Count; j++)
                {
                    Thing t = snap[j];
                    if (t?.def == null || !match(t.def)) continue;
                    if (TryStoreFromPawn(p, t, t.stackCount, out _)) moved++;
                }
            }
            listedScratch.Clear();
            return moved;
        }

        public int TryAutoAssignFood(List<Pawn> targets, out string fail)
        {
            fail = "TSA_WD_Armory_AssignedFoodNone".Translate();
            return 0;
        }

        public int TryAutoAssignAmmo(List<Pawn> targets, out string fail)
        {
            fail = null;
            if (!CanMutate) { fail = "TSA_WD_Armory_FailManualDefense".Translate(); return 0; }
            // Minimal: give CE ammo stacks from map into inventory when possible.
            int units = 0;
            RebuildMapThings();
            if (targets == null || targets.Count == 0) return 0;
            for (int ti = 0; ti < targets.Count; ti++)
            {
                Pawn p = targets[ti];
                if (p == null || !OutpostArmoryUtility.IsArmoryEquipTarget(p)) continue;
                for (int i = mapThings.Count - 1; i >= 0; i--)
                {
                    Thing t = mapThings[i];
                    if (t == null || t.Destroyed || !OutpostArmoryUtility.IsAmmoDef(t.def)) continue;
                    int want = OutpostArmoryUtility.ClampAssignCount(p, t.def, t.stackCount, true);
                    if (want <= 0) continue;
                    if (TryGiveMapThing(p, t, want, out _, true))
                        units += want;
                }
            }
            return units;
        }

        public int TryAutoAssignDrugs(List<Pawn> targets, out string fail)
        {
            fail = null;
            if (!CanMutate) { fail = "TSA_WD_Armory_FailManualDefense".Translate(); return 0; }
            int units = 0;
            RebuildMapThings();
            if (targets == null) return 0;
            for (int ti = 0; ti < targets.Count; ti++)
            {
                Pawn p = targets[ti];
                if (p == null || OutpostArmoryUtility.IsTeetotaler(p)) continue;
                for (int i = mapThings.Count - 1; i >= 0; i--)
                {
                    Thing t = mapThings[i];
                    if (t == null || !OutpostArmoryUtility.IsDrugDef(t.def)) continue;
                    if (TryGiveMapThing(p, t, 1, out _, true)) units++;
                }
            }
            return units;
        }

        public int TryQuickStripWeapons(List<Pawn> targets, out string fail)
            => QuickStrip(targets, t => t is ThingWithComps && t.def.IsWeapon && !OutpostArmoryUtility.IsAmmoDef(t.def), out fail);

        public int TryQuickStripArmor(List<Pawn> targets, out string fail)
            => QuickStrip(targets, t => t is Apparel ap && OutpostArmoryUtility.IsArmorApparel(ap.def), out fail);

        public int TryQuickStripApparel(List<Pawn> targets, out string fail)
            => QuickStrip(targets, t => t is Apparel ap && !OutpostArmoryUtility.IsArmorApparel(ap.def), out fail);

        public int TryQuickEquip(
            List<Pawn> targets,
            List<ThingDefCountClass> stock,
            List<Thing> uniques,
            out int weapons,
            out int apparel,
            out string fail)
        {
            weapons = 0;
            apparel = 0;
            fail = null;
            if (!CanMutate) { fail = "TSA_WD_Armory_FailManualDefense".Translate(); return 0; }
            RebuildMapThings();
            var pool = new List<Thing>();
            if (uniques != null) pool.AddRange(uniques);
            for (int i = 0; i < mapThings.Count; i++)
            {
                Thing t = mapThings[i];
                if (t != null && OutpostArmoryUtility.IsQuickEquipStoreDef(t.def) && !pool.Contains(t))
                    pool.Add(t);
            }
            if (targets == null) return 0;
            int total = 0;
            for (int i = 0; i < targets.Count; i++)
            {
                Pawn p = targets[i];
                if (p == null || !OutpostArmoryUtility.IsArmoryEquipTarget(p)) continue;
                if (p.equipment != null && p.equipment.Primary == null)
                {
                    Thing best = FindBest(pool, t => OutpostArmoryUtility.IsQuickEquipWeaponDef(t.def)
                        && OutpostArmoryUtility.CanReceiveThing(p, t, out _, false));
                    if (best != null && TryGiveMapThing(p, best, 1, out _, false))
                    {
                        weapons++;
                        total++;
                        pool.Remove(best);
                    }
                }
                while (true)
                {
                    Thing bestAp = FindBest(pool, t => t.def.IsApparel
                        && OutpostArmoryUtility.FindConflictingApparel(p, t.def).Count == 0
                        && OutpostArmoryUtility.CanReceiveThing(p, t, out _, false));
                    if (bestAp == null) break;
                    if (!TryGiveMapThing(p, bestAp, 1, out _, false)) break;
                    apparel++;
                    total++;
                    pool.Remove(bestAp);
                }
            }
            return total;
        }

        public float StoredFoodNutrition => 0f;
        public float ConvertAllStoredFood() => 0f;

        public string TabHeadline => "TSA_WD_Armory_OpenButton".Translate() + ": " + LabelCap;

        public void NotifyChanged()
        {
            stockGen++;
            listedGen++;
            RebuildMapThings();
            ColonyStrengthPool.MarkDirty(ColonyStrengthPool.CompFor(Colony));
            Window_AllPlayerGear.InvalidateCache();
        }

        private int QuickStrip(List<Pawn> targets, Predicate<Thing> match, out string fail)
        {
            fail = null;
            if (!CanMutate) { fail = "TSA_WD_Armory_FailManualDefense".Translate(); return 0; }
            if (targets == null) return 0;
            int moved = 0;
            for (int i = 0; i < targets.Count; i++)
            {
                Pawn p = targets[i];
                if (p == null) continue;
                var held = new List<Thing>();
                if (p.equipment != null)
                {
                    for (int e = p.equipment.AllEquipmentListForReading.Count - 1; e >= 0; e--)
                        held.Add(p.equipment.AllEquipmentListForReading[e]);
                }
                if (p.apparel != null)
                {
                    List<Apparel> worn = p.apparel.WornApparel;
                    for (int a = 0; a < worn.Count; a++) held.Add(worn[a]);
                }
                for (int h = 0; h < held.Count; h++)
                {
                    Thing t = held[h];
                    if (t == null || !match(t)) continue;
                    if (TryStoreFromPawn(p, t, t.stackCount > 0 ? t.stackCount : 1, out _)) moved++;
                }
            }
            return moved;
        }

        private void RebuildMapThingsIfNeeded()
        {
            if (mapThings.Count == 0 || stockGen == 0)
                RebuildMapThings();
        }

        private void RebuildMapThings()
        {
            mapThings.Clear();
            Map map = Colony?.Map;
            if (map == null) return;
            List<ColonyArmoryLaunchUtility.ColonyItemEntry> entries = ColonyArmoryLaunchUtility.BuildPickableItems(map);
            for (int i = 0; i < entries.Count; i++)
            {
                Thing t = entries[i].Thing;
                if (t != null && !t.Destroyed) mapThings.Add(t);
            }
            stockGen = Mathf.Max(1, stockGen);
        }

        private static Thing FindBest(List<Thing> pool, Predicate<Thing> ok)
        {
            Thing best = null;
            float bestSilver = float.MinValue;
            for (int i = 0; i < pool.Count; i++)
            {
                Thing t = pool[i];
                if (t == null || t.Destroyed || !t.Spawned || !ok(t)) continue;
                float silver = Mathf.Max(0f, t.GetStatValue(StatDefOf.MarketValue));
                if (silver > bestSilver)
                {
                    bestSilver = silver;
                    best = t;
                }
            }
            return best;
        }

        private static void EndJob(Pawn pawn)
        {
            if (pawn?.jobs != null && pawn.CurJob != null)
                pawn.jobs.EndCurrentJob(JobCondition.InterruptForced, false);
        }

        private static bool PlaceNear(Pawn near, Thing thing)
        {
            if (thing == null || thing.Destroyed) return false;
            Map map = near?.Map ?? thing.Map;
            if (map == null) return false;
            IntVec3 cell = near != null && near.Spawned ? near.Position : thing.PositionHeld;
            if (!cell.IsValid) cell = DropCellFinder.TradeDropSpot(map);
            return GenPlace.TryPlaceThing(thing, cell, map, ThingPlaceMode.Near);
        }

        private static bool TryWearOrStow(Pawn pawn, Thing item, bool forceInventory, out string fail)
        {
            fail = null;
            if (pawn == null || item == null || item.Destroyed) return false;

            if (forceInventory)
            {
                if (pawn.inventory?.innerContainer == null) return false;
                if (!pawn.inventory.innerContainer.TryAdd(item, true))
                {
                    fail = OutpostArmoryUtility.NoCapacityReason(pawn, item.def);
                    return false;
                }
                return true;
            }

            if (item is Apparel apparel)
            {
                if (pawn.apparel == null) return false;
                List<Apparel> conflicts = OutpostArmoryUtility.FindConflictingApparel(pawn, apparel.def);
                for (int i = 0; i < conflicts.Count; i++)
                {
                    if (pawn.apparel.IsLocked(conflicts[i]))
                    {
                        fail = "TSA_WD_Armory_FailLocked".Translate(conflicts[i].LabelCap);
                        return false;
                    }
                }
                Map map = pawn.Map;
                for (int i = 0; i < conflicts.Count; i++)
                {
                    Apparel old = conflicts[i];
                    pawn.apparel.Remove(old);
                    if (map != null)
                        GenPlace.TryPlaceThing(old, pawn.Position, map, ThingPlaceMode.Near);
                }
                if (!OutpostArmoryUtility.CanReceiveThing(pawn, apparel, out fail, false))
                    return false;
                pawn.apparel.Wear(apparel, dropReplacedApparel: true);
                return true;
            }

            if (item is ThingWithComps eq && pawn.equipment != null
                && !OutpostArmoryUtility.GoesToInventory(pawn, eq.def))
            {
                if (pawn.equipment.Primary != null)
                {
                    fail = "TSA_WD_Armory_FailNotEquippable".Translate(eq.LabelCap);
                    return false;
                }
                if (!OutpostArmoryUtility.CanReceiveThing(pawn, eq, out fail, false))
                    return false;
                pawn.equipment.AddEquipment(eq);
                return true;
            }

            if (pawn.inventory?.innerContainer == null) return false;
            if (!pawn.inventory.innerContainer.TryAdd(item, true))
            {
                fail = OutpostArmoryUtility.NoCapacityReason(pawn, item.def);
                return false;
            }
            return true;
        }
    }
}
