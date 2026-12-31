using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace TSA_WorldDomination
{
    /// <summary>Player gift caravan to ally/neutral settlements: goods only, goodwill + investment on arrival.</summary>
    public static class SettlementGiftUtility
    {
        public const float GiftMeterCapSilver = 20000f;

        /// <summary>Minimum gift meter value (SellPriceFactor valuation). From settings; Def 1000.</summary>
        public static float MinGiftSilver =>
            Mathf.Max(1f, WorldDominationMod.settings?.settlementGiftMinSilver ?? WorldDominationSettings.DefSettlementGiftMinSilver);

        /// <summary>Sell-price gift value ÷ this = base goodwill before the high-relations fade. From settings; Def 200.</summary>
        public static float GoodwillDivisor =>
            Mathf.Max(1f, WorldDominationMod.settings?.settlementGiftGoodwillDivisor ?? WorldDominationSettings.DefSettlementGiftGoodwillDivisor);

        private const float GiftGoodwillCurveHigh = 200f;
        private const float GiftGoodwillFactorAtHigh = 0.25f;

        public static bool CanShowGiftGizmo(Settlement settlement, out string disabledReason)
        {
            disabledReason = null;
            if (settlement == null || settlement.Destroyed || settlement.Faction == null || settlement.Faction.IsPlayer)
                return false;
            if (!PlanetSurfaceWorldActions.IsPlanetSurfaceWorldObjectForWorldActions(settlement))
                return false;
            if (!WorldActions_Utils.IsWdParticipant(settlement.Faction))
                return false;
            if (!SettlementBuyUtility.IsEligibleSellerRelation(settlement.Faction))
                return false;

            if (HasPendingGiftForSettlement(settlement))
            {
                disabledReason = "TSA_WD_GiftSettlement_Pending".Translate();
                return true;
            }

            if (!SettlementBuyUtility.HasPlayerPaymentOrigin(settlement.Tile, out disabledReason))
                return true;

            return true;
        }

        public static bool HasPendingGiftForSettlement(Settlement settlement)
        {
            if (settlement == null || Find.WorldObjects == null) return false;
            var all = Find.WorldObjects.AllWorldObjects;
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i] is WorldObject_Traveler_SettlementGift gift
                    && !gift.Destroyed
                    && gift.targetObject == settlement)
                    return true;
            }
            return false;
        }

        public static bool MeetsMinGift(float offeredSilver) =>
            SettlementBuyUtility.MeetsAsk(offeredSilver, MinGiftSilver);

        public static bool IsGiftStillValid(WorldObject_Traveler_SettlementGift gift) =>
            IsGiftStillValid(gift, out _);

        public static bool IsGiftStillValid(WorldObject_Traveler_SettlementGift gift, out SettlementGiftFailReason failReason)
        {
            failReason = SettlementGiftFailReason.None;
            if (gift == null)
            {
                failReason = SettlementGiftFailReason.SettlementGone;
                return false;
            }
            if (!(gift.targetObject is Settlement settlement) || settlement.Destroyed)
            {
                failReason = SettlementGiftFailReason.SettlementGone;
                return false;
            }
            if (gift.recipientFaction != null && settlement.Faction != gift.recipientFaction)
            {
                failReason = SettlementGiftFailReason.FactionChanged;
                return false;
            }
            if (!SettlementBuyUtility.IsEligibleSellerRelation(settlement.Faction))
            {
                failReason = SettlementGiftFailReason.BadRelation;
                return false;
            }
            return true;
        }

        public enum SettlementGiftFailReason
        {
            None,
            LostInTransit,
            SettlementGone,
            BadRelation,
            FactionChanged
        }

        public static void RefundPayment(WorldObject_Traveler_SettlementGift gift, SettlementGiftFailReason failReason = SettlementGiftFailReason.SettlementGone)
        {
            if (gift == null || gift.paymentRefunded) return;
            gift.paymentRefunded = true;
            bool hadGoods = gift.paymentItems != null && gift.paymentItems.Count > 0;
            SettlementBuyUtility.RefundItems(gift.originObject, gift.paymentItems);
            gift.paymentItems?.Clear();
            NotifyAborted(gift, failReason, refundedPayment: hadGoods);
        }

        /// <summary>
        /// Caravan destroyed en route. If <paramref name="looter"/> is set (hostile world clash), invest silver budget near the clash tile.
        /// </summary>
        public static void MarkPaymentLostInTransit(WorldObject_Traveler_SettlementGift gift, Faction looter = null)
        {
            if (gift == null || gift.paymentRefunded || gift.completed) return;
            gift.paymentRefunded = true;

            float budget = SettlementBuyUtility.MarketValueOf(gift.paymentItems);
            int clashTile = gift.Tile;
            gift.paymentItems?.Clear();

            if (looter != null && !looter.IsPlayer && budget > 0.01f)
            {
                SettlementCaravanLootUtility.AwardLootToFaction(looter, clashTile, budget, isGiftMission: true);
                return;
            }

            NotifyAborted(gift, SettlementGiftFailReason.LostInTransit, refundedPayment: false);
        }

        private static void NotifyAborted(WorldObject_Traveler_SettlementGift gift, SettlementGiftFailReason failReason, bool refundedPayment)
        {
            if (!(WorldDominationMod.settings?.notifySettlementBuyAborted ?? WorldDominationSettings.DefNotifySettlementBuyAborted))
                return;
            string label = "TSA_WD_GiftSettlement_AbortLetterLabel".Translate();
            string target = gift?.targetObject?.LabelCap ?? "?";
            string text = failReason switch
            {
                SettlementGiftFailReason.LostInTransit =>
                    "TSA_WD_GiftSettlement_AbortLetterTextLost".Translate(target),
                SettlementGiftFailReason.BadRelation =>
                    "TSA_WD_GiftSettlement_AbortLetterTextBadRelation".Translate(target),
                SettlementGiftFailReason.FactionChanged =>
                    "TSA_WD_GiftSettlement_AbortLetterTextFactionChanged".Translate(target),
                SettlementGiftFailReason.SettlementGone =>
                    "TSA_WD_GiftSettlement_AbortLetterTextSettlementGone".Translate(target),
                _ => refundedPayment
                    ? "TSA_WD_GiftSettlement_AbortLetterTextRefund".Translate(target)
                    : "TSA_WD_GiftSettlement_AbortLetterText".Translate(target)
            };
            Find.LetterStack.ReceiveLetter(label, text, LetterDefOf.NeutralEvent, gift?.targetObject);
        }

        public static bool TryLaunchGift(Settlement settlement, List<ThingDefCountClass> paymentItems, out string reason)
        {
            reason = null;
            if (settlement == null || settlement.Destroyed)
            {
                reason = "TSA_WD_GiftSettlement_TargetGone".Translate();
                return false;
            }
            if (!SettlementBuyUtility.IsEligibleSellerRelation(settlement.Faction))
            {
                reason = "TSA_WD_GiftSettlement_BadRelation".Translate();
                return false;
            }
            if (HasPendingGiftForSettlement(settlement))
            {
                reason = "TSA_WD_GiftSettlement_Pending".Translate();
                return false;
            }

            float goodsMv = SettlementBuyUtility.MarketValueOf(paymentItems);
            if (!MeetsMinGift(goodsMv))
            {
                reason = "TSA_WD_GiftSettlement_UnderMin".Translate(MinGiftSilver.ToString("F0"));
                return false;
            }

            var paymentCopy = new List<ThingDefCountClass>();
            if (paymentItems != null)
            {
                for (int i = 0; i < paymentItems.Count; i++)
                {
                    var tc = paymentItems[i];
                    if (tc?.thingDef == null || tc.count <= 0) continue;
                    paymentCopy.Add(SettlementBuyUtility.CloneStockRow(tc, tc.count));
                }
            }

            if (!SettlementBuyUtility.DeductPaymentItems(settlement.Tile, paymentCopy, out reason, out var contributed))
                return false;

            Map colonyMap = Find.AnyPlayerHomeMap;
            var warehouses = SettlementBuyUtility.GetContributingWarehouses(settlement.Tile);
            WorldObject origin = SettlementBuyUtility.ResolveBuyOrigin(settlement.Tile, colonyMap, warehouses, contributed);
            if (origin == null)
            {
                reason = "TSA_WD_GiftSettlement_NoOrigin".Translate();
                SettlementBuyUtility.RefundItems(colonyMap?.Parent, paymentCopy);
                return false;
            }
            if (origin.Tile == settlement.Tile)
            {
                reason = "TSA_WD_GiftSettlement_SameTile".Translate();
                SettlementBuyUtility.RefundItems(origin, paymentCopy);
                return false;
            }

            if (!WorldActions_Traveler.SpawnSettlementGiftTraveler(settlement, origin, paymentCopy, settlement.Faction))
            {
                reason = "TSA_WD_GiftSettlement_SpawnFailed".Translate();
                SettlementBuyUtility.RefundItems(origin, paymentCopy);
                return false;
            }

            return true;
        }

        /// <summary>
        /// Expected Send gift goodwill from sell-price gift value, using current relations.
        /// Does not apply the change.
        /// </summary>
        public static int ExpectedGoodwillFromSellValue(Faction? faction, float sellValue)
        {
            if (faction == null || sellValue <= 0f) return 0;

            int current = GoodwillChangeNotifier.GetPlayerGoodwill(faction);
            int cap = WorldActions_DiplomacyBuffsNerfs.MaxGoodwillAbs;
            if (current >= cap) return 0;

            float gained = ApplyGiftGoodwillCurve(sellValue / GoodwillDivisor, current);
            float room = cap - current;
            return Mathf.Max(0, Mathf.RoundToInt(Mathf.Min(gained, room)));
        }

        /// <summary>
        /// Goodwill from gift goods (does not call GiveGift; avoids double investment).
        /// Uses the same sell-price value as the gift meter, then weakens as relations rise.
        /// </summary>
        public static int ApplyVanillaGiftGoodwill(Settlement settlement, List<ThingDefCountClass> items)
        {
            if (settlement?.Faction == null || items == null || items.Count == 0) return 0;

            int change = ExpectedGoodwillFromSellValue(
                settlement.Faction,
                SettlementBuyUtility.MarketValueOf(items));
            if (change == 0) return 0;
            // Letter on gift arrival reports goodwill / allegiance; skip the vanilla goodwill Message.
            settlement.Faction.TryAffectGoodwillWith(
                Faction.OfPlayer,
                change,
                canSendMessage: false,
                canSendHostilityLetter: true,
                reason: HistoryEventDefOf.GaveGift);
            return change;
        }

        private static float GiftGoodwillFactor(float goodwill)
        {
            float t = Mathf.Clamp01(goodwill / GiftGoodwillCurveHigh);
            return Mathf.Lerp(1f, GiftGoodwillFactorAtHigh, t);
        }

        /// <summary>
        /// Integrate the 0→200 fade in 0.25-goodwill steps so one large gift does not skip the curve.
        /// </summary>
        private static float ApplyGiftGoodwillCurve(float baseChange, int currentGoodwill)
        {
            if (baseChange <= 0f) return 0f;

            float gained = 0f;
            float remaining = baseChange;
            while (remaining >= 0.25f)
            {
                gained += 0.25f * GiftGoodwillFactor(currentGoodwill + gained);
                remaining -= 0.25f;
            }

            gained += remaining * GiftGoodwillFactor(currentGoodwill + gained);
            return gained;
        }
    }
}
