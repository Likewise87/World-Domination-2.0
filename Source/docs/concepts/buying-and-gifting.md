# Buying and gifting

Gifts and purchases are peaceful ways to move goodwill and settlement ownership without a raid. Both work on **allied or neutral** WD settlements. Hostile sites use [bribes](hostile-influence.md) instead.

## Sending a gift

Select an allied or neutral settlement and use **Send gift**. Goods leave from your nearest colony or Warehouse Outpost as a gift traveler.

When the gift arrives:

- goodwill with that faction increases from the gift's sell-price value, and less so when relations are already high
- if investment is enabled, silver-equivalent value strengthens nearby settlements of the recipient
- enough investment can fill a settlement's tier and help fund a tier upgrade

If the gift traveler is intercepted, the goods are lost and the interceptor can invest the seized value into its own nearby settlements.

After you conquer a settlement, you can also gift the ruins to an allied or neutral faction for tier-based goodwill while they found a new site there.

## Buying a settlement

When buying is enabled, allied and neutral settlements show **Buy settlement**. You may pay with physical goods, goodwill, or both.

Payment is deducted immediately, then a purchase traveler carries the deal to the target. The seller must still own enough settlements for the sale to stay valid.

On arrival, choose one outcome:

- convert the tile into a WD outpost
- recruit inhabitants
- let another allied or neutral faction settle it

You cannot leave the tile empty or gift it back to the seller.

### Refunds and failures

| Situation | Typical result |
| --- | --- |
| Settlement gone, tier changed, hostility, or seller too small | Payment refunded |
| Purchase traveler destroyed in transit | No refund |
| Overpayment | Never refunded; extra value still invests the seller's towns |

## Investment

Gift and buy payments can convert into faction strength inside an investment radius. Strength fills nearby same-faction settlements toward their current tier caps. After that, paid upgrade thresholds can attempt a tier-up with a success chance.

Vanilla launch-pod gifts into non-player settlements can feed a related investment path when that setting is enabled.

??? note "Advanced"
    Default purchase asks: T1 **5,000**, T2 **12,000**, T3 **20,000**, T4 **30,000** silver. One goodwill covers **200** silver of the ask by default. Maximum goodwill **200**.

    Default investment: **20** strength per **100** silver, radius **50** tiles, upgrade costs **1,500 / 4,000 / 9,000**, tier-up chance **50%**.

    Default goodwill for gifting conquered ruins: T1–T4 **15 / 28 / 45 / 70**. World-map Send gift goodwill uses sell-price value and a configurable silver-per-point rate (default **200**). Gifts weaken as goodwill rises. Minimum gift meter default **1,000** silver.

    Full controls: [Settings: Diplomacy](../settings/diplomacy.md) (**Gifts and purchases**). Wider diplomacy context: [Diplomacy and escalation](../diplomacy.md).

## Related chapters

- [Diplomacy and escalation](../diplomacy.md)
- [Strength and tiers](strength-and-tiers.md)
- [Bribing, sabotage and disinformation](hostile-influence.md)
- [Travelers](../travelers.md)
- [Settings: Diplomacy](../settings/diplomacy.md)
