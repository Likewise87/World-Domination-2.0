# Outpost upgrades

Upgrades are permanent improvements built from the **Upgrades** tab. Universal upgrades are available to every outpost. Type-locked upgrades appear only on their matching specialization.

Material costs and research requirements can be enabled or disabled in mod settings. When enabled, the outpost must have access to every listed material and the required research must be complete.

Any stone blocks costs accept vanilla stone blocks. If Fortifications Industrial is loaded, concrete (`FT_BlocksConcrete`) also counts. Rebar, prefab, and packed concrete do not.

## Universal upgrades

| Upgrade | Cost | Research | Effect |
|---|---|---|---|
| Palisade Walls | 350 wood | None | +50 defensive strength |
| Stone Wall | 350 of any stone blocks | None | +120 defensive strength |
| Steel Wall | 500 steel, 100 plasteel | None | +180 defensive strength |
| Plasteel Wall Reinforcements | 500 plasteel, 200 steel | None | +240 defensive strength |
| Spike Traps | 400 wood | None | +50 defensive strength |
| IEDs | 100 steel, 12 industrial components, 200 chemfuel | IEDs | +150 defensive strength and explosive traps on defense maps |
| Auto Turrets | 300 steel, 10 industrial components | Heavy Turrets | +160 defensive strength |
| Basic Hospital | 300 steel, 4 industrial components, 25 herbal medicine | None | +30% offensive recovery and improved occupant treatment |
| Advanced Hospital | 300 steel, 150 silver, 4 industrial components, 15 industrial medicine | Hospital Bed | +60% offensive recovery and improved occupant treatment |
| Tunnel Network | 350 steel, 6 industrial components, 400 wood | None | +4 tiles to ally pull radius |
| Silo | 400 steel | None | +500 virtual food storage |
| Hydroponics Basin | 200 steel, 12 industrial components, 20 plasteel | None | +12 flat virtual food per day |
| Decontamination Equipment | 8 industrial components, 20 plasteel | Machining | Unlocks Decontamination Crew missions; requires Biotech |

Palisade Walls, Stone Wall, Steel Wall, and Plasteel Wall Reinforcements belong to the same wall line. Higher wall tiers replace lower ones for the listed defensive strength bonus (they do not stack). On a manual defense map, the perimeter uses that tier's material (wood, granite blocks, steel, or plasteel). Beyond Our Reach adds further wall tiers when that mod is active. Basic and Advanced Hospital likewise occupy the same hospital line. The interface shows any replacement or prerequisite behavior before construction.

## Recruitment (universal)

These upgrades speed **prisoner resistance reduction** at any outpost (same path as the Warden expert). They do not affect Recruiting Outpost production cycles.

| Upgrade | Cost | Research | Effect |
|---|---|---|---|
| Propaganda Printer | 150 steel, 6 industrial components | None | +15% prisoner recruit speed |
| Propaganda Radio | 250 steel, 10 industrial components | Electricity | +25% prisoner recruit speed (replaces Printer) |
| Re-education Center | 80 steel, 120 plasteel, 4 advanced components | Advanced Fabrication | +35% prisoner recruit speed (replaces Radio) |
| Conversion Chair | 100 steel, 80 plasteel, 4 advanced components | Advanced Fabrication | +15% recruit speed; unwavering captives become recruitable |

Propaganda Printer, Radio, and Re-education Center share one line (build in order). Conversion Chair is a separate line and stacks with propaganda. With Conversion Chair, unwavering captives stay unwavering until a daily recruit pulse where they hold a concurrent recruit slot (list order, same slots as active recruits). That pulse only flips them recruitable (and Maintain Only → Attempt Recruit on first flip); resistance reduction starts on a later pulse. Maintain Only after conversion is an opt-out.

## Mining Outpost

Mining lift tiers improve the tile mining score and add defense.

| Upgrade | Cost | Research | Effect |
|---|---|---|---|
| Mining Lift | 200 steel, 400 wood | None | +15 percentage points mining efficiency, +20 defense |
| Improved Mining Lift | 250 steel, 250 wood, 6 industrial components | Microelectronics | +25 percentage points mining efficiency, +25 defense |
| Advanced Mining Lift | 250 steel, 60 plasteel, 2 advanced components | Fabrication | +35 percentage points mining efficiency, +30 defense |

## Farming Outpost

| Upgrade | Cost | Research | Effect |
|---|---|---|---|
| Irrigation Canals | 2 industrial components, 300 wood | None | +15 percentage points tile fertility, +15 defense |
| Industrial Irrigation | 100 steel, 6 industrial components, 200 wood | None | +30 percentage points tile fertility, +20 defense |

## Hunting Outpost

Industrial Meat Hooks and the watch-tower line improve animal abundance independently. Meat Hooks can therefore be combined with one watch-tower tier.

| Upgrade | Cost | Research | Effect |
|---|---|---|---|
| Industrial Meat Hooks | 250 steel, 4 industrial components | Machining | +15 percentage points animal abundance, +10 defense |
| Wooden Watch Tower | 100 steel, 2 industrial components, 200 wood | None | +15 percentage points animal abundance, +25 defense |
| Improved Watch Tower | 200 steel, 4 industrial components, 200 wood | None | +25 percentage points animal abundance, +35 defense |
| Advanced Watch Tower | 50 plasteel, 80 steel, 4 industrial components, 100 wood | None | +35 percentage points animal abundance, +50 defense |

## Fishing Outpost

These upgrades are available only with Odyssey. Nets, pier, and trawler gear use separate upgrade lines and can be combined.

| Upgrade | Cost | Research | Effect |
|---|---|---|---|
| Fishing Nets | 150 wood, 80 steel, 150 cloth | None | +15 percentage points fish abundance, +15 defense |
| Coastal Pier | 100 steel, 6 industrial components, 200 wood | None | +25 percentage points fish abundance, +30 defense |
| Trawler Gear | 100 steel, 100 wood, 6 industrial components, 150 cloth | None | +25 percentage points fish abundance, +30 defense |

## Artillery Outpost

| Upgrade | Cost | Research | Effect |
|---|---|---|---|
| Anti-Air Gun | 300 steel, 14 industrial components, 250 chemfuel | Mortars | Unlocks automatic anti-air fire, +40 defense |
| Targeting System | 300 steel, 14 industrial components | Mortars | +10 percentage points mortar hit chance, 10% shorter cooldown, +30 defense |
| Improved Shells | 250 steel, 10 industrial components, 300 chemfuel | Mortars | +150 mortar and anti-air shell damage, +30 defense |
| Advanced Shells | 100 plasteel, 8 advanced components, 400 chemfuel | Mortars | +300 mortar and anti-air shell damage, +50 defense |

Anti-Air Gun and Targeting System are independent. Improved and Advanced Shells occupy one shell line.

## Research Outpost

Both research upgrades are independent and stack.

| Upgrade | Cost | Research | Effect |
|---|---|---|---|
| Advanced Microscopes | 6 industrial components, 30 plasteel | Microelectronics | +20 percentage points research efficiency |
| Advanced Lab Equipment | 6 industrial components, 30 plasteel | Microelectronics | +20 percentage points research efficiency |

## Power Plant Outpost

Each power project is an independent line, so all four can operate together.

| Upgrade | Cost | Research | Effect |
|---|---|---|---|
| Solar Arrays | 250 steel, 4 industrial components | Solar Panels | +500 W remote power |
| Chemfuel Generators | 300 steel, 6 industrial components, 100 chemfuel | Biofuel Refining | +1,000 W remote power |
| Advanced Grid Controls | 250 steel, 8 industrial components | Microelectronics | +1,000 W remote power |
| Geothermal Power Plant | 500 steel, 12 industrial components, 80 plasteel | Geothermal Power | +2,000 W remote power |

## Ranch Outpost

Barn tiers improve tile fertility (same pattern as farm irrigation) and defense.

| Upgrade | Cost | Research | Effect |
|---|---|---|---|
| Basic Barn | 200 wood | None | +15 percentage points tile fertility, +20 defense |
| Insulated Barn | 100 of any stone blocks, 100 steel | Electricity | +30 percentage points tile fertility, +40 defense |
| Tech Barn | 100 of any stone blocks, 100 steel, 12 industrial components | Fabrication | +50 percentage points tile fertility, +60 defense |

## Warehouse Outpost

The two warehouse upgrades are independent and stack with the warehouse's base aura.

| Upgrade | Cost | Research | Effect |
|---|---|---|---|
| Logistics Network | 200 steel, 10 industrial components | Microelectronics | +10 percentage points aura productivity, +5 tiles aura radius |
| Warehouse Forklifters | 200 steel, 10 industrial components | Microelectronics | +10 percentage points aura productivity, +5 tiles aura radius |

## Planning upgrades

Defensive strength is useful at every exposed outpost, but specialization upgrades usually provide the best return at already productive sites. Improve strong fertility, animal, fish, and mining tiles before trying to rescue poor ones. Hospitals belong at sites that frequently spend offensive strength. Tunnels are most useful inside a cluster of mutually supporting sites. Silos and hydroponics stabilize isolated garrisons.

??? note "Advanced"
    Bonuses shown in the tables are the definition values before mod-setting multipliers or other systems. Percentage-point tile bonuses add to the relevant world-tile score. Production and recovery percentages act through their respective outpost calculations.

    Upgrades sharing an upgrade-line ID represent tiers of the same installation. Independent lines can stack even when they are in the same category. The Upgrades tab shows the effective result and whether a previous tier is replaced.
