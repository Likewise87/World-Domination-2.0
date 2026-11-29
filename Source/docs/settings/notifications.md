# Notifications

These settings decide which World Domination events produce right-side alerts, messages, or letters. The notification radius applies only to nearby world events. Your holdings, incoming raids, and diplomacy notifications are not distance-limited.

## Right-side alerts

| Control | Default |
|---|---:|
| Show world threat alert (right side) | On |
| Show critical outpost food alert (right side) | On |
| WD: Drop Pod Delivery in range of AA | On |
| Show outpost silver upkeep alert (right side) | On |
| Show construction insufficient-strength alert (right side) | On |
| Show construction insufficient-materials alert (right side) | On |
| Show outposts without production alert (right side) | On |
| Show outposts without experts alert (right side) | On |
| Show Mid Game alert (right side) | On |
| Show Late Game alert (right side) | On |

The threat alert reports landing raid points after the active storyteller clamp. The upkeep alert only has an effect when experimental outpost upkeep and Mid/Late escalation are active.

## Nearby world events

| Control | Default |
|---|---:|
| Notification radius (tiles) | 15 |
| Notify when a settlement is founded nearby | On |
| Notify when a settlement is captured | On |
| Notify when a settlement is destroyed nearby | On |
| Notify when a settlement is razed nearby | On |

The radius can be set from 1 to 500 tiles. Distance is measured from your colony, or the nearest outpost if you have no colony. When player Fog of War is on, the settlement-founded letter also requires that the site is already known or discovered (`WdPlayerIntel.ShouldNotifyNearbyWorldObject`).

## Your outposts and raids

| Control | Default |
|---|---:|
| Notify when a player outpost is destroyed | On |
| Notify when a WD Raid is launched at your Colony | On |
| Notify when a WD Raid is launched at one of your Outposts | On |
| Notify when a raid diverts away from you | On |
| Letter on outpost incident | On |
| Notify when goods arrive at a Warehouse Outpost | On |
| Notify when outpost deliveries arrive at your colony | On |
| Notify when an outpost prisoner is recruited and leaves | On |
| Settlement purchase completed | On |
| Settlement purchase failed | On |
| Diplomacy negotiate started | Off |
| Diplomacy negotiate completed | On |
| Diplomacy negotiate failed | On |
| Settlement bribe completed | On |
| Settlement bribe failed | On |
| Raid bribe completed | On |
| Raid bribe failed | On |
| Bribe caravan intercepted | On |
| Bribe ceasefire expired | On |
| Notify when a player caravan has a clash | On |
| Notify about Rapid Response caravan clashes | On |
| Notify when a traveler takes pollution damage | On |
| Notify when an outpost takes pollution damage | On |

The traveler pollution letter is sent only for the first polluted-tile strength loss suffered by each of your WD travelers. The outpost pollution setting can produce a daily message and a destruction letter.

## Mortar and anti-air

| Control | Default |
|---|---:|
| Notify when your mortar fires | On |
| Notify when your anti-air fires | On |
| Notify when your anti-air shoots down hostile mortar shells | Off |
| Notify when enemy mortars target you | On |
| Notify when enemy anti-air targets your drop pods | On |
| Notify when enemy anti-air shoots down your mortar shells | Off |
| Notify when enemies fire mortars at each other | Off |

The final option also covers enemy anti-air engaging another NPC faction's airborne targets.

## AT Turrets

| Control | Default |
|---|---:|
| Notify when your AT Turret kills a target | On |
| Notify when your AT Turret damages a target | Off |
| Notify when your AT Turret is destroyed | On |
| Notify when an enemy AT Turret damages your forces | Off |
| Notify when an enemy AT Turret kills your forces | On |

## WD diplomacy & power-balance letters

| Control | Default |
|---|---:|
| Notify: world leader handicap | Off |
| Notify: underdog buff | Off |
| Notify: expansionist zeal | On |
| Notify: anti-leader coalition | On |
| Notify: random diplomatic shifts | On |
| Notify: allies from trade | On |
| Notify: strong-faction wars | On |

## Related settings

- [Diplomacy, Buffs & Debuffs](diplomacy.md)
- [Mid Game and Late Game](late-game.md)
- [NPC Artillery (T4)](t4-mortar.md)
