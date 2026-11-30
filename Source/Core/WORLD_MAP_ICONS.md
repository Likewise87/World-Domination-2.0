# World-map icons and cached textures

How to use this file: open when adding or changing globe-mesh `Material`, expanding icons, or any static `Texture2D` / `Material` fields anywhere in the codebase. Do not use it for keyed copy, tiles/pathing (`PLANET_LAYERS.md`), or hub windows (`UI_WINDOWS.md`). After a code change that moves an icon rule, edit this file in the same pass.

## Unity assets on static fields (`Texture2D` / `Material`)

RimWorld requires types that declare **static** `Texture`, `Texture2D`, or `Material` fields to be marked with `[StaticConstructorOnStartup]`. Those assets must load on the **main thread** at startup. This is a general C# rule, not just a world-map one. Without the attribute, the game logs:

`Type X probably needs a StaticConstructorOnStartup attribute, because it has a field … of type Texture/Texture2D/Material.`

**Always check this when adding cached icons, mats, or lazy `ContentFinder` / `MaterialPool` fields** — including runtime-only holders like `WdItemDragDrop.dragIcon` (no `ContentFinder`; still flagged because the field type is `Texture`).

Rules:

- Put `[StaticConstructorOnStartup]` on the **exact type that owns the static field** (not a sibling helper in the same file, unless the field lives there).
- Prefer a small dedicated static holder (see `WD_PlaySettingsWorldRowAssets`, `WorldOverlayLineMaterials`) when a `WorldComponent` / dialog would otherwise only exist for caching icons.
- **Inspect tabs (`WITab_*`):** WorldObjectDefs instantiate tab types during def resolve. Do **not** put `ContentFinder` / static `Texture2D` fields on the WITab type itself — even with `[StaticConstructorOnStartup]`, early construction can run the static ctor off the main thread. Use a sibling assets holder (e.g. `WITab_Outpost_WarehouseAssets`).
- Nested / companion types with their own static assets need their **own** attribute (e.g. `Dialog_OutpostSelection` vs `WD_OutpostSelectionCachedDefs`).
- Properties that only *return* a `Texture2D` without storing one do not need the attribute; **fields** do.
- Dictionaries of materials (`Dictionary<int, Material>`) are not flagged the same way, but if you add a bare `static Material` / `static Texture` / `static Texture2D` field, add the attribute.
- Treat this warning as a regression, not as harmless noise. If a new static cached icon/texture/material is added, the owning type must get the attribute in the same pass.

## Settlement Intel / player FoW (world icons + tiles)

Session overlay (`WdFowDraw`). Requires kill switch `enableSettlementIntel` + stage gate ≠ Never (`IsGateConfigured`). Not ModSettings. Draw uses **player** discovery (`EffectiveViewFaction`). Debug **Toggle FoW Visibility** (WD Debug Tools) flips session `ShowFogOfWar` to hide tile/icon FoW while inspecting.

| Rule | Behavior |
|------|----------|
| Active | `WdFowDraw.IsActive` = Show FoW + gate configured (player FoW draw) |
| Hide (WorldObjects) | `SuppressWorldIcon` when `IsFowHidden` (raw `IsDiscovered` / `IsTravelerDiscovered`, never raid `Knows`). Own-faction always viewable |
| Map selection | `WdFowSelection.BlocksSelection` + `Patch_WdFowWorldSelection`: click / drag / select-all skip FoW-hidden. Does **not** gate `WorldSelector.Select` (UI Jump+Select). Dimmed stay selectable |
| FoW targets | Settlement, WD outpost, AT turret, player Watch Tower, advanced building, settlement ruin (`WorldObject_WdSettlementRuin`), non-shell WD traveler |
| FoW observers (field) | AT (fire range); NPC Adv Watch Tower + player Watch Tower (10). Other adv buildings are targets only. |
| Force ExpandingIcon | While FoW active, FoW targets use ForceFixedIcon + Material skip so dim does not fight a full-bright mesh |
| Dim | `WdFowDraw.ApplyIconColor` multiplies ExpandingIcon alpha (~0.40) for known sites outside LOS (Awareness band or memory) and travelers in Awareness / remain-visible; bright only in LOS. Harmony on `WorldObject.get_ExpandingIconColor` plus `WorldObject_WD_AdvancedBuilding` override. Draw path: cache read only — no `EnsureFowDrawCacheFresh` |
| Ghosts | Relation/player underlays, settlement tier labels, outpost world-map labels skip hidden WOs |
| Shells / vanilla caravans / roads | Not FoW **icon** targets (always visible). Vanilla caravans still **paint explored tiles** at scout Awareness |
| Tile never seen | `WD_WorldLayer_FowIncognita` opaque black hexes (`WdFowTileMemory` explored bits) |
| Tile explored, out of LOS | `WD_WorldLayer_FowShroud` semi-transparent black (~0.5a) — Awareness explore or remembered explore outside clear LOS |
| Tile current LOS | Clear (verts collapsed) |
| Traps / road blocks / trenches | Not WorldObjects. Hide when tile (or trench edge endpoint) is unexplored via `WdFowDraw.ShouldDrawTileOverlay` |
| MutatorWorldIcons | Optional Compat Prefix on `DrawTileMaterials`: skip unless FoW inactive or tile explored (`IsTileExploredForView`); grey shroud still shows icons |

Call `NotifyIconModeChanged` when FoW draw visibility changes. Icon cache rebuild: `EnsureFowDrawCacheFresh` on **world tick only** (`InvalidateFowDrawCache` / Discover `Version` / ~90t). Tile visible disks: `MarkVisibleStructureDirty` or FoW view refresh only — do not force planet reconcile from icon invalidate. Tile mesh: dirty queues + progressive `Regenerate`; `NotifyTileFowViewChanged` when Show FoW toggles (also dirties trench mesh). `SetDirty` must not `EnsureRegistered` mid-draw.

## WD outpost world-map icons (`Material` vs expanding)

Vanilla draws world objects in two layers. Mixing their textures is what made outposts look "rotated" or stacked.

| Layer | API | WD outpost source | When visible |
|-------|-----|-------------------|--------------|
| Globe mesh | `WorldObject.Material` → `DrawQuadTangentialToPlanet` | `Faction.def.settlementTexturePath` (settlement-style, faction-colored) | Far / close zoom; planet-tangent (can look tilted on screen) |
| Expanding UI | `WorldObject.ExpandingIcon` (default from def) | XML `expandingIconTexture` (outpost-type art, e.g. `WorldObjects/Outposts/WD_Outpost_Farming`) | Screen-upright IMGUI icons while expand transition is active |

**Hard rules (Jul 2026 regression):**

- **Never** point `WorldObject_WD_Outpost.Material` at `def.texture` / outpost-type art. That stacks the same art as an upright expanding icon **on top of** a planet-tangent mesh → "normal icon + rotated copy".
- Keep `Material` on `Faction.def.settlementTexturePath` (fallback `World/WorldObjects/Settlements/Settlement`), same as the working Jul 22 backup.
- Outpost-type identity when zoomed for expanding icons comes from XML `expandingIconTexture` only. Do not override `ExpandingIcon` to `FactionIcon` (that made every outpost look like the colony).
- If AA (or any upgrade) should change the look, swap **`ExpandingIcon` only** (or XML), never the `Material` path used for the globe mesh. Mortar + AA upgrade uses `WorldObjects/Outposts/WD_Outpost_Mortar_AA` via `WorldObject_WD_Outpost.ExpandingIcon`.
- Do not empty-override `Draw()` to "fix" tilt. Restore the settlement-path `Material` instead.
- **Suppressing the globe mesh for WD outposts / travelers / settlements:** use isolated `Patch_WdWorldObjectNoExpandingIcon` (TransitionPct=1 **plus** both Expandable/NonExpandable `ShouldSkip` so Material never draws), gated by Notifications settings toggles (default on). That keeps the upright expanding icon at every zoom and avoids the planet-tangent / double-image look. Do not point Material at outpost-type art as a substitute.
- **Mortar / flak shells + `MortarWorldFx`:** at far zoom use the same `WD_WorldMapZoomUtil.IsSurfaceOverlayZoomedTooFarOut` gate as road blocks / spike traps. Shell travelers (`MortarStrike` / `AntiAirStrike` only — not drop pods) force TransitionPct=0 and skip both Material layers so they do not stay visible from space when always-show traveler icons is on.
- **Terrain-hide disappearing icons:** vanilla fades expanding icons at `WorldCameraZoomRange.VeryClose` and shows Material instead. With Material skipped, icons must stay (`TransitionPct` Prefix/Postfix = 1 for ForceFixedIcon). Also patch `WorldObjectSelectionUtility.HiddenBehindTerrainNow`: the camera–icon chord often clips inside the planet sphere (`obstructsExpandingIcons`), so the hide test false-positives and blanks upright ForceFixedIcon (settlements / outposts / travelers) at any zoom near the limb. Bypass that hide for ForceFixedIcon on the **camera-facing hemisphere**, measured in the object's `PlanetLayer.Origin` frame (`Dot(DrawPos - Origin, CameraPosition - Origin) > 0`). Do not use world-origin Dot (wrong when layer Origin is offset). Keep far-side hide so icons do not show through the planet. Never restore Material for ForceFixedIcon to “fix” VeryClose blanks.
- **Traveler FoW spawn:** new non-shell travelers are added to `fowHiddenIds` until classified (`HideTravelerIconUntilClassified`), then spotted on SpawnSetup; hop pass rebuilds hide/dim immediately (`EnsureFowDrawCacheFresh`) so icons do not flash bright then vanish, and do not stay stale across a hop.
- **VeryClose blank despite would-draw:** with Material skipped, vanilla `ExpandableWorldObjectsOnGUI` can still leave ForceFixedIcon with no visible pixels at `WorldCameraZoomRange.VeryClose` even when `TransitionPct=1` and `HiddenBehindTerrainNow=false`. After that OnGUI, re-blit ForceFixedIcon with `GUI.DrawTexture` + `ExpandedIconScreenRect` (see `ExpandableWorldObjectsOnGUI_VeryCloseBlit_Patch`). Apply `WorldObject.ExpandingIconRotation` (`UI.RotateAroundPivot` around `rect.center`, restore `GUI.matrix`) so AT turrets and shells keep facing; skip the matrix path when the angle is ~0. Do not re-enable Material. Dot / zoom-band hide-bypass tweaks do not fix this path.
- Road-block `DrawQuadTangentialToPlanet` rotation and FlakSmoke `GUI.matrix` rotation were red herrings for the blank-icon bug. Use `GUI.matrix` only to apply ExpandingIconRotation on the VeryClose re-blit.

## NPC settlement ExpandingIcon (subtype art)

Vanilla `Settlement.ExpandingIcon` is `Faction.def.FactionIcon`. WD overrides that for **NPC** settlements that have a known T1/T2 subtype on `CompViralSpread`:

| Layer | Rule |
|-------|------|
| ExpandingIcon | When `WorldComponent_WDVisualizerToggle.ShowSettlementTypeIcons` is on (default): Harmony Prefix on `Settlement.get_ExpandingIcon` → `SettlementTypeIconUtility` returns subtype art (`WorldObjects/Settlements/T1_*` … `T4_*`) only. No faction badge. Resolved tex cached on `CompViralSpread` until `NotifySettlementTypeIconDirty` (tier/subtype change). When off: vanilla `FactionIcon`. |
| ExpandingIconColor | Vanilla (faction tint on greyscale type art, same as other WorldObjects). |
| Material | Unchanged (`settlementTexturePath` + faction tint). Still skipped when always-show settlement icons is on (`Patch_WdWorldObjectNoExpandingIcon`). |

**Path map:** Farming→`T1_Farm`, Logging→`T1_Logging`, Mining→`T1_Mining`, Refuge→`T1_Refuge`, Camp→`T1_Camp`/`T2_Camp`, Production→`T2_Production`, Slavery→`T2_Prison`, Vanguard→`T1_Vanguard`/`T2_Vanguard`/`T3_Vanguard`/`T4_Vanguard` (by tier), Fortress→`T3_Fortress`, Citadel→`T4_Citadel`. Unknown / missing file / player Colony·Outpost → keep vanilla FactionIcon.

Do **not** put subtype art on `Material`. Do **not** Destroy ContentFinder textures when clearing the per-comp cache (null the pointers only).

## Traveler expanding / Material icons (`ResolveIconTexturePath`)

`WorldObject_Traveler` resolves art per instance (shared defs, mission flags). Both `ExpandingIcon` and `Material` use `ResolveIconTexturePath()` (cached; call `InvalidateTravelerMaterialCache` if the path can change after spawn).

| Traveler | Path |
|----------|------|
| Turtle consolidate | `WorldObjects/Travelers/Caravan_Turtle` (Raid def is only the spawn vehicle) |
| Vanguard mass relocation | `WorldObjects/Travelers/Caravan_Vanguard` (also on `TSA_WD_Traveler_MassRelocation` XML) |
| Invasion land raid (`isInvasionRaid`) | `WorldObjects/Travelers/Caravan_Invasion` |
| Invasion rally / host (`DesperationRally` + `!isDesperationRaid`) | `WorldObjects/Travelers/Caravan_Invasion` |
| Invasion drop-pod / gravship | Keep def `WorldObjects/Travelers/DropPod_Raiders` / `WorldObjects/Travelers/Gravship_Raiders` |
| Else | Def `expandingIconTexture` / `texture` |

Do not point traveler `Material` at settlement art. Keep mission overrides in `ResolveIconTexturePath`, not one-off XML defs per flag.

## Fortifications (AT turrets, roadblocks, traps)

| Thing | Globe / overlay | Expanding / identity | Build float menu |
|-------|-----------------|----------------------|------------------|
| AT turret | `Material` = settlement path + faction tint (never AT_Gun) | `WorldObjects/Fortifications/AT_Gun_{Light\|Medium\|Heavy}` via `AtTurretUtility.TexturePathForTier` | `UI/Commands/AT_Gun_{Light\|Medium\|Heavy}_Side` via `UiSideTexturePathForTier` |
| Roadblock | Overlay `MatFrom` + `builtByFaction.Color` (cyan fallback) | n/a (not a WorldObject) | Kind icons from `RoadBlockKindUtil.TexturePath` → `WorldObjects/Fortifications/RoadBlock_{Light\|Medium\|Heavy}` |
| Spike / caltrops | Overlay `MatFrom` + faction tint | n/a | `WorldObjects/Fortifications/WorldSpikeTrap` / `WorldObjects/Fortifications/Caltrops` |
| Trench barbed wire | Overlay `DrawQuadTangentialToPlanet` via `WorldOverlayLineMaterials.TrenchBarbedWire` (`WorldObjects/Trenches/BarbedWireObstacle_1`), size `GetSurfaceOverlayQuadSize(0.15f)` (15% of AT default expanding baseline 1.0); wood sleepers stay as hard world lines. **Medieval mode** (`WdMedievalMode.Active`) suppresses these wire quads (clash maps use MO `DankPyon_CavalrySpike` instead); bridge/sleeper quads still draw | n/a | n/a |
| NPC advanced building (Silo, Hospital, Watch Tower, Stable, Mortar / AA Turret) | `Material` = owner settlement path + faction tint at `GlobeIconAlpha` 0.9 (AT convention, slightly transparent vs settlements) | `WorldObjects/AdvancedBuildings/AdvWO_{Silo\|Hospital\|Watchtower\|Stable\|Mortar\|AA}` from the WorldObjectDef `expandingIconTexture`; same alpha via `ExpandingIconColor` | n/a (NPC only) |

Do **not** use `*_Colorized` texture filenames. Greyscale WorldObjects art is tinted at draw time. Do **not** point AT build menus at world `AT_Gun_*` or ExpandingIcon at `*_Side`.

Advanced buildings are `ForceFixedIcon` like AT turrets. Their art is drawn upright, so `WorldObject_WD_AdvancedBuilding` does **not** override `ExpandingIconRotation`. If top-down turret art is added later, mirror `WorldObject_AT_Turret` (facing state + `ExpandingIconRotation` + north-art offset) so the VeryClose re-blit keeps the facing. The old `WorldObjects/AA_Gun` texture was removed; AA Turrets use `WorldObjects/AdvancedBuildings/AdvWO_AA`.

World-map float menu **Road blocks, traps, AT, buildings, and trenches** (`ShowRoadBlocksAndTraps`, hotkey R, default on): road-block / trap overlays skip their draw; trench berm strips (`WD_WorldLayer_Trenches`) and bridge/wire decorations skip when off (dirty layer on flip); AT turrets and advanced buildings suppress ExpandingIcon + Material via `HideAtTurretWhenFortificationsHidden` in `Patch_WdWorldObjectNoExpandingIcon` (call `NotifyIconModeChanged` when the flag flips). Build/remove trench targeting overlays stay visible while the tool is active. When Settlement Intel FoW is active, traps/blocks/trenches also honor `ShouldDrawTileOverlay` (unexplored = black = hidden) independently of that float-menu toggle. Fortify-blacklist hatch uses the same explored-tile gate; establishment blocked-tile hatch skips unexplored tiles and only counts known blockers for the current FoW view.
