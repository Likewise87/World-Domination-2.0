using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace TSA_WorldDomination
{
    /// <summary>
    /// Playing-time WD world debug overlay. Distinct from <see cref="Dialog_WdWorldSetup"/> (SSS layout).
    /// Opened from Dev Tools → World Domination → WD Debug Tools
    /// </summary>
    [StaticConstructorOnStartup]
    public class Dialog_WdWorldDebug : Window
    {
        private enum DebugDashKind : byte
        {
            Click,
            Action,
            SelfManaged,
            Instant
        }

        private sealed class DebugDashItem
        {
            public string Id;
            public Texture2D Icon;
            public string Tip;
            public DebugDashKind Kind;
            public Action Action;
            public float IconInnerPad;
        }

        private Vector2 scrollPosition;
        private string searchFilter = "";
        /// <summary>While searching, true when the current section header matched so all body items show.</summary>
        private bool searchSectionHeaderMatched;
        private static bool favoritesExpanded = true;
        private static bool settlementsExpanded = true;
        private static bool fortsExpanded = true;
        private static bool raidsExpanded = true;
        private static bool intelExpanded = true;
        private static bool progressionExpanded = true;
        private static bool questsExpanded = true;
        private static bool miscExpanded;

        private const float ToolButtonHeight = 36f;
        private const float StarColWidth = 36f;
        private const float NavButtonIconSize = 26f;
        private const float NavButtonIconPad = 8f;
        private const float NavButtonIconTextGap = 6f;
        private const float PlusMinusIconInnerPad = 3f;
        private const float ScrollbarWidth = 16f;
        /// <summary>Gap between chrome buttons and scrollbar (keep tight).</summary>
        private const float ScrollContentRightPad = 2f;
        private const float ExpandCollapseBtnW = 82f;
        private const float ExpandCollapseBtnH = 22f;

        private static readonly Color NavSlateFill = new Color(0.16f, 0.18f, 0.22f, 0.92f);
        private static readonly Color NavBtnBgHover = new Color(0.22f, 0.26f, 0.32f, 0.96f);
        private static readonly Color NavBtnBgPress = new Color(0.12f, 0.14f, 0.17f, 0.96f);
        private static readonly Color NavBtnBgSelected = new Color(0.26f, 0.32f, 0.40f, 0.98f);
        private static readonly Color NavBtnOutline = new Color(0.55f, 0.62f, 0.72f, 0.42f);
        private static readonly Color NavBtnOutlineHover = new Color(0.78f, 0.84f, 0.92f, 0.72f);
        private static readonly Color NavBtnOutlineSelected = new Color(0.55f, 0.85f, 1f, 0.70f);
        private static readonly Color StarFavorited = new Color(1f, 0.85f, 0.2f);
        private static readonly Color StarUnfavorited = new Color(0.55f, 0.55f, 0.55f, 0.7f);

        private static readonly Texture2D IconPlus = TexButton.Plus;
        private static readonly Texture2D IconMinus = TexButton.Minus;
        private static readonly Texture2D IconDelete = TexButton.Delete;
        private static readonly Texture2D IconTurret =
            ContentFinder<Texture2D>.Get(AtTurretUtility.TexturePathForTier(AtTurretTier.Medium), false);
        private static readonly Texture2D IconRoadBlock =
            ContentFinder<Texture2D>.Get("UI/Commands/Build_RoadBlock", false);
        private static readonly Texture2D IconTrap =
            ContentFinder<Texture2D>.Get("WorldObjects/Fortifications/WorldSpikeTrap", false);
        private static readonly Texture2D IconAdv =
            ContentFinder<Texture2D>.Get("WorldObjects/AdvancedBuildings/AdvWO_Silo", false) ?? IconRoadBlock;
        private static readonly Texture2D IconAttack = TexCommand.Attack;
        private static readonly Texture2D IconConfig =
            ContentFinder<Texture2D>.Get("UI/Commands/Config", false) ?? TexButton.Info;

        private static Dictionary<string, DebugDashItem> catalogById;
        private static List<DebugDashItem> settlementsTools;
        private static List<DebugDashItem> fortsTools;
        private static List<DebugDashItem> raidsTools;
        private static List<DebugDashItem> intelTools;
        private static List<DebugDashItem> progressionTools;
        private static List<DebugDashItem> questsTools;
        private static List<DebugDashItem> miscTools;

        public override Vector2 InitialSize
        {
            get
            {
                float h = Mathf.Min(780f, UI.screenHeight - 48f);
                return new Vector2(430f, h);
            }
        }

        public Dialog_WdWorldDebug()
        {
            doCloseButton = true;
            doCloseX = true;
            draggable = true;
            absorbInputAroundWindow = false;
            forcePause = false;
            closeOnClickedOutside = false;
            preventCameraMotion = false;
            optionalTitle = null;
        }

        protected override void SetInitialSizeAndPosition()
        {
            Vector2 size = InitialSize;
            float x = 12f;
            float y = 12f;
            if (y + size.y > UI.screenHeight - 8f)
                y = Mathf.Max(8f, UI.screenHeight - size.y - 8f);
            windowRect = new Rect(x, y, size.x, size.y).Rounded();
        }

        public override void PreClose()
        {
            WD_WorldDebugOps.CancelActive();
            base.PreClose();
        }

        public override void DoWindowContents(Rect inRect)
        {
            EnsureCatalog();
            WD_WorldDebugOps.TickClearIfIdle();

            float y = inRect.y;
            float titleH = Outpost_Dialog_UI.DialogTitleHeight;
            float midY = y + titleH * 0.5f;
            float bottomReserve = 44f;
            // Chrome listing width (same as scroll content); Collapse all right-aligns to this.
            float viewW = inRect.width - ScrollbarWidth - ScrollContentRightPad;
            float chromeRight = inRect.x + viewW;

            Rect collapseRect = new Rect(
                chromeRight - ExpandCollapseBtnW,
                midY - ExpandCollapseBtnH * 0.5f,
                ExpandCollapseBtnW,
                ExpandCollapseBtnH);
            Rect expandRect = new Rect(
                collapseRect.x - 4f - ExpandCollapseBtnW,
                collapseRect.y,
                ExpandCollapseBtnW,
                ExpandCollapseBtnH);
            float titleLabelW = Mathf.Max(0f, expandRect.x - inRect.x - 6f);
            Text.Font = GameFont.Medium;
            float titleTextH = Text.LineHeight;
            Text.Anchor = TextAnchor.MiddleLeft;
            Widgets.Label(
                new Rect(inRect.x, midY - titleTextH * 0.5f, titleLabelW, titleTextH),
                "WD Debug Tools");
            Text.Anchor = TextAnchor.UpperLeft;
            Text.Font = GameFont.Tiny;
            if (Widgets.ButtonText(expandRect, "TSA_WD_Settings_ExpandAll".Translate()))
                SetAllExpanded(true);
            if (Widgets.ButtonText(collapseRect, "TSA_WD_Settings_CollapseAll".Translate()))
                SetAllExpanded(false);
            y += Outpost_Dialog_UI.DialogTitleRowAdvance;
            Text.Font = GameFont.Small;

            // Same layout as SettingsUI.DrawSettingsSearchBar (label 22% | field 78%, 28px).
            const float searchH = 28f;
            Rect searchRow = new Rect(inRect.x, y, viewW, searchH);
            string searchTip = "TSA_WD_Settings_SearchTip".Translate();
            if (!searchTip.NullOrEmpty())
                SettingsUI.TipRegion(searchRow, searchTip);
            Widgets.Label(searchRow.LeftPart(0.22f), "TSA_WD_Settings_Search".Translate());
            searchFilter = Widgets.TextField(searchRow.RightPart(0.78f), searchFilter ?? "");
            y += searchH + 6f;

            Rect outRect = new Rect(inRect.x, y, inRect.width, inRect.height - (y - inRect.y) - bottomReserve);
            Rect viewRect = new Rect(0f, 0f, viewW, EstimateViewHeight());
            Widgets.BeginScrollView(outRect, ref scrollPosition, viewRect);
            var listing = new Listing_Standard();
            listing.Begin(viewRect);

            DrawFavorites(listing);
            DrawSettlements(listing);
            DrawForts(listing);
            DrawRaids(listing);
            DrawIntel(listing);
            DrawProgression(listing);
            DrawQuests(listing);
            DrawMisc(listing);

            listing.End();
            Widgets.EndScrollView();
        }

        private static void SetAllExpanded(bool expanded)
        {
            favoritesExpanded = expanded;
            settlementsExpanded = expanded;
            fortsExpanded = expanded;
            raidsExpanded = expanded;
            intelExpanded = expanded;
            progressionExpanded = expanded;
            questsExpanded = expanded;
            miscExpanded = expanded;
        }

        private bool IsSearchActive =>
            !searchFilter.NullOrEmpty() && searchFilter.Trim().Length > 0;

        private static bool TextMatchesFilter(string text, string q) =>
            !text.NullOrEmpty() && text.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;

        private bool ItemMatchesQuery(DebugDashItem item)
        {
            if (item == null) return false;
            string q = searchFilter.Trim();
            return TextMatchesFilter(item.Id, q) || TextMatchesFilter(item.Tip, q);
        }

        private bool AnyFavoriteMatches()
        {
            var ids = WorldDominationMod.settings?.wdDebugFavoriteIds;
            if (ids == null || catalogById == null) return false;
            for (int i = 0; i < ids.Count; i++)
            {
                if (catalogById.TryGetValue(ids[i], out DebugDashItem item) && ItemMatchesQuery(item))
                    return true;
            }
            return false;
        }

        private bool AnyToolMatches(List<DebugDashItem> tools)
        {
            if (tools == null) return false;
            for (int i = 0; i < tools.Count; i++)
            {
                if (ItemMatchesQuery(tools[i]))
                    return true;
            }
            return false;
        }

        private int CountMatchingFavorites()
        {
            var ids = WorldDominationMod.settings?.wdDebugFavoriteIds;
            if (ids == null || catalogById == null) return 0;
            if (!IsSearchActive) return ids.Count;
            int n = 0;
            for (int i = 0; i < ids.Count; i++)
            {
                if (catalogById.TryGetValue(ids[i], out DebugDashItem item) && ItemMatchesQuery(item))
                    n++;
            }
            return n;
        }

        private int CountMatchingTools(string sectionTitle, List<DebugDashItem> tools)
        {
            if (tools == null) return 0;
            if (!IsSearchActive) return tools.Count;
            if (TextMatchesFilter(sectionTitle, searchFilter.Trim()))
                return tools.Count;
            int n = 0;
            for (int i = 0; i < tools.Count; i++)
            {
                if (ItemMatchesQuery(tools[i]))
                    n++;
            }
            return n;
        }

        private void DrawFavorites(Listing_Standard listing)
        {
            if (!DrawSection(listing, "Favorites", ref favoritesExpanded, AnyFavoriteMatches)) return;

            var ids = WorldDominationMod.settings?.wdDebugFavoriteIds;
            if (ids == null || ids.Count == 0) return;

            for (int i = 0; i < ids.Count; i++)
            {
                if (catalogById != null && catalogById.TryGetValue(ids[i], out DebugDashItem item) && item != null)
                    DrawDashItem(listing, item);
            }
        }

        private void DrawSettlements(Listing_Standard listing)
        {
            if (!DrawSection(listing, "Settlements", ref settlementsExpanded, () => AnyToolMatches(settlementsTools))) return;
            DrawToolList(listing, settlementsTools);
        }

        private void DrawForts(Listing_Standard listing)
        {
            if (!DrawSection(listing, "Fortifications and buildings", ref fortsExpanded, () => AnyToolMatches(fortsTools))) return;
            DrawToolList(listing, fortsTools);
        }

        private void DrawRaids(Listing_Standard listing)
        {
            if (!DrawSection(listing, "Raids and travelers", ref raidsExpanded, () => AnyToolMatches(raidsTools))) return;
            DrawToolList(listing, raidsTools);
        }

        private void DrawIntel(Listing_Standard listing)
        {
            if (!DrawSection(listing, "Intel", ref intelExpanded, () => AnyToolMatches(intelTools))) return;
            DrawToolList(listing, intelTools);
        }

        private void DrawProgression(Listing_Standard listing)
        {
            if (!DrawSection(listing, "Game progression / Difficulty", ref progressionExpanded, () => AnyToolMatches(progressionTools))) return;
            DrawToolList(listing, progressionTools);
        }

        private void DrawQuests(Listing_Standard listing)
        {
            if (!DrawSection(listing, "Quests", ref questsExpanded, () => AnyToolMatches(questsTools))) return;
            DrawToolList(listing, questsTools);
        }

        private void DrawMisc(Listing_Standard listing)
        {
            if (!DrawSection(listing, "Misc", ref miscExpanded, () => AnyToolMatches(miscTools))) return;
            DrawToolList(listing, miscTools);
        }

        private void DrawToolList(Listing_Standard listing, List<DebugDashItem> tools)
        {
            if (tools == null) return;
            for (int i = 0; i < tools.Count; i++)
                DrawDashItem(listing, tools[i]);
        }

        private bool DrawSection(Listing_Standard listing, string title, ref bool expanded, Func<bool> bodyHasMatches)
        {
            if (IsSearchActive)
            {
                string q = searchFilter.Trim();
                bool headerMatch = TextMatchesFilter(title, q);
                bool bodyMatch = bodyHasMatches != null && bodyHasMatches();
                if (!headerMatch && !bodyMatch)
                {
                    searchSectionHeaderMatched = false;
                    return false;
                }

                searchSectionHeaderMatched = headerMatch;
                listing.Gap(SettingsUI.StandardGap);
                Rect r = listing.GetRect(26f);
                Color c = SettingsUI.SectionHeaderColor;
                string colorHex = ColorUtility.ToHtmlStringRGBA(c);
                Text.Font = GameFont.Small;
                Widgets.Label(r, $"<b><color=#{colorHex}>▼  {title}</color></b>");
                listing.GapLine(6f);
                listing.Gap(4f);
                return true;
            }

            searchSectionHeaderMatched = false;
            return SettingsUI.DrawCollapsibleHeader(listing, title, ref expanded, SettingsUI.SectionHeaderColor);
        }

        private float EstimateViewHeight()
        {
            float h = 24f;
            if (IsSearchActive)
            {
                string q = searchFilter.Trim();
                void AddSection(string title, int matchCount, int fullCount)
                {
                    bool headerMatch = TextMatchesFilter(title, q);
                    int n = headerMatch ? fullCount : matchCount;
                    if (n > 0 || headerMatch)
                        h += SectionHeight(true, n);
                }

                int favFull = WorldDominationMod.settings?.wdDebugFavoriteIds?.Count ?? 0;
                AddSection("Favorites", CountMatchingFavorites(), favFull);
                AddSection("Settlements", CountMatchingTools("Settlements", settlementsTools), settlementsTools?.Count ?? 0);
                AddSection("Fortifications and buildings",
                    CountMatchingTools("Fortifications and buildings", fortsTools), fortsTools?.Count ?? 0);
                AddSection("Raids and travelers",
                    CountMatchingTools("Raids and travelers", raidsTools), raidsTools?.Count ?? 0);
                AddSection("Intel", CountMatchingTools("Intel", intelTools), intelTools?.Count ?? 0);
                AddSection("Game progression / Difficulty",
                    CountMatchingTools("Game progression / Difficulty", progressionTools), progressionTools?.Count ?? 0);
                AddSection("Quests", CountMatchingTools("Quests", questsTools), questsTools?.Count ?? 0);
                AddSection("Misc", CountMatchingTools("Misc", miscTools), miscTools?.Count ?? 0);
                return Mathf.Max(h, 200f);
            }

            int favCount = WorldDominationMod.settings?.wdDebugFavoriteIds?.Count ?? 0;
            h += SectionHeight(favoritesExpanded, favCount);
            h += SectionHeight(settlementsExpanded, settlementsTools?.Count ?? 6);
            h += SectionHeight(fortsExpanded, fortsTools?.Count ?? 12);
            h += SectionHeight(raidsExpanded, raidsTools?.Count ?? 9);
            h += SectionHeight(intelExpanded, intelTools?.Count ?? 8);
            h += SectionHeight(progressionExpanded, progressionTools?.Count ?? 4);
            h += SectionHeight(questsExpanded, questsTools?.Count ?? 6);
            h += SectionHeight(miscExpanded, miscTools?.Count ?? 10);
            return Mathf.Max(h, 200f);
        }

        private static float SectionHeight(bool expanded, int buttons) =>
            40f + (expanded ? buttons * 40f + 12f : 0f);

        private void DrawDashItem(Listing_Standard listing, DebugDashItem item)
        {
            if (item == null) return;
            if (IsSearchActive && !searchSectionHeaderMatched && !ItemMatchesQuery(item))
                return;

            Rect row = listing.GetRect(ToolButtonHeight);
            Rect starCell = new Rect(row.x, row.y, StarColWidth, row.height);
            Rect btn = new Rect(row.x + StarColWidth, row.y, Mathf.Max(0f, row.width - StarColWidth), row.height);

            var settings = WorldDominationMod.settings;
            bool favorited = settings != null && settings.IsWdDebugFavorite(item.Id);

            Text.Anchor = TextAnchor.MiddleCenter;
            Text.Font = GameFont.Medium;
            GUI.color = favorited ? StarFavorited : StarUnfavorited;
            Widgets.Label(starCell, favorited ? "★" : "☆");
            GUI.color = Color.white;
            Text.Font = GameFont.Tiny;
            Text.Anchor = TextAnchor.UpperLeft;
            TooltipHandler.TipRegion(starCell, "Favorite");
            if (Widgets.ButtonInvisible(starCell))
            {
                settings?.ToggleWdDebugFavorite(item.Id);
                SoundDefOf.Click.PlayOneShotOnCamera();
            }

            bool selected = item.Kind != DebugDashKind.Instant
                && WD_WorldDebugOps.ActiveToolLabel == item.Id;
            DrawDashButton(btn, item.Id, item.Icon, selected, () => InvokeItem(item), item.Tip, item.IconInnerPad);

            listing.Gap(4f);
        }

        private static void InvokeItem(DebugDashItem item)
        {
            if (item?.Action == null) return;
            switch (item.Kind)
            {
                case DebugDashKind.Click:
                    WD_WorldDebugOps.BeginRepeatClick(item.Id, item.Tip, item.Action);
                    break;
                case DebugDashKind.Action:
                    WD_WorldDebugOps.BeginAction(item.Id, item.Action);
                    break;
                case DebugDashKind.SelfManaged:
                    item.Action();
                    break;
                case DebugDashKind.Instant:
                    WD_WorldDebugOps.RunInstant(item.Action);
                    break;
            }
        }

        private static void DrawDashButton(Rect r, string label, Texture2D icon,
            bool selected, Action onClick, string tip, float iconInnerPad = 0f)
        {
            bool mouseOver = Mouse.IsOver(r);
            bool pressed = mouseOver && Input.GetMouseButton(0);
            Color bg = selected ? NavBtnBgSelected : pressed ? NavBtnBgPress : mouseOver ? NavBtnBgHover : NavSlateFill;
            Widgets.DrawBoxSolid(r, bg);
            GUI.color = selected ? NavBtnOutlineSelected : mouseOver ? NavBtnOutlineHover : NavBtnOutline;
            Widgets.DrawBox(r, 1);
            GUI.color = Color.white;

            float textLeft = r.x + NavButtonIconPad;
            if (icon != null)
            {
                float pad = Mathf.Max(0f, iconInnerPad);
                Rect iconRect = new Rect(
                    r.x + NavButtonIconPad + pad,
                    r.y + (r.height - NavButtonIconSize) * 0.5f + pad,
                    NavButtonIconSize - pad * 2f,
                    NavButtonIconSize - pad * 2f);
                Widgets.DrawTextureFitted(iconRect, icon, 1f);
                textLeft = r.x + NavButtonIconPad + NavButtonIconSize + NavButtonIconTextGap;
            }

            Text.Font = GameFont.Small;
            Text.Anchor = TextAnchor.MiddleLeft;
            float labelW = Mathf.Max(0f, r.xMax - textLeft - 4f);
            Widgets.Label(new Rect(textLeft, r.y, labelW, r.height), label.Truncate(labelW));
            Text.Anchor = TextAnchor.UpperLeft;

            if (!tip.NullOrEmpty())
                TooltipHandler.TipRegion(r, tip);
            if (Widgets.ButtonInvisible(r))
            {
                DebugActions_FloatMenus.NotifyDialogButtonClicked(r);
                SoundDefOf.Click.PlayOneShotOnCamera();
                onClick();
            }
        }

        private static void EnsureCatalog()
        {
            if (catalogById != null) return;

            catalogById = new Dictionary<string, DebugDashItem>();
            settlementsTools = new List<DebugDashItem>();
            fortsTools = new List<DebugDashItem>();
            raidsTools = new List<DebugDashItem>();
            intelTools = new List<DebugDashItem>();
            progressionTools = new List<DebugDashItem>();
            questsTools = new List<DebugDashItem>();
            miscTools = new List<DebugDashItem>();

            void Add(List<DebugDashItem> section, string id, Texture2D icon, string tip, DebugDashKind kind,
                Action action, float iconInnerPad = 0f)
            {
                var item = new DebugDashItem
                {
                    Id = id,
                    Icon = icon,
                    Tip = tip,
                    Kind = kind,
                    Action = action,
                    IconInnerPad = iconInnerPad
                };
                section.Add(item);
                catalogById[id] = item;
            }

            Add(settlementsTools, "Spawn WD settlement (multi-place)...", IconConfig,
                "Open faction/tier menus, then multi-place WD settlements on the world map.",
                DebugDashKind.Instant, DebugActions_Settlements.SpawnWdSettlementMultiPlace);
            Add(settlementsTools, "Upgrade tier", IconPlus,
                "WD debug: click a settlement or outpost to upgrade tier.",
                DebugDashKind.Click, DebugActions_Settlements.UpgradeSettlementTier, PlusMinusIconInnerPad);
            Add(settlementsTools, "Downgrade tier", IconMinus,
                "WD debug: click a settlement or outpost to downgrade tier.",
                DebugDashKind.Click, DebugActions_Settlements.DowngradeSettlementTier, PlusMinusIconInnerPad);
            Add(settlementsTools, "Strength +100", IconPlus,
                "WD debug: click a settlement or outpost to add strength.",
                DebugDashKind.Click, DebugActions_Settlements.DebugStrengthPlus100, PlusMinusIconInnerPad);
            Add(settlementsTools, "Strength -100", IconMinus,
                "WD debug: click a settlement or outpost to reduce strength.",
                DebugDashKind.Click, DebugActions_Settlements.DebugStrengthMinus100, PlusMinusIconInnerPad);
            Add(settlementsTools, "Clear raid protection CD", IconDelete,
                "WD debug: click a settlement, outpost, or colony to clear raid protection.",
                DebugDashKind.Click, DebugActions_Settlements.ClearRaidProtectionCooldown);

            Add(fortsTools, "Place road block", IconRoadBlock,
                "Faction → kind → multi-place road blocks on valid tiles.",
                DebugDashKind.Action, DebugActions_Travelers.CreateRoadblockHere);
            Add(fortsTools, "Place spike trap", IconTrap,
                "Faction → kind → multi-place spike traps on valid tiles.",
                DebugDashKind.Action, DebugActions_Travelers.CreateSpikeTrapHere);
            Add(fortsTools, "Place AT turret", IconTurret,
                "Faction → tier → multi-place AT turrets on valid tiles.",
                DebugDashKind.Action, DebugActions_Travelers.CreateAtTurretHere);
            Add(fortsTools, "Place advanced building", IconAdv,
                "Pick building type, then click an NPC settlement to place nearby.",
                DebugDashKind.SelfManaged, WD_WorldDebugOps.BeginPlaceAdvancedBuilding);
            Add(fortsTools, "Place road", IconConfig,
                "Pick road tier, then click start and end tiles to paint a path.",
                DebugDashKind.SelfManaged, WD_WorldDebugOps.BeginPlaceRoad);
            Add(fortsTools, "Place bridge", IconConfig,
                "Click water-adjacent banks to place a stone bridge span.",
                DebugDashKind.SelfManaged, WD_WorldDebugOps.BeginPlaceBridge);
            Add(fortsTools, "Place trench", IconConfig,
                "Click start then end to dig a trench path from the nearest player outpost hub (same rules as normal dig).",
                DebugDashKind.SelfManaged, WD_WorldDebugOps.BeginPlaceTrench);
            Add(fortsTools, "Wipe trench owner", IconDelete,
                "Click a trench tile to wipe all trenches owned by that arm's owner.",
                DebugDashKind.Click, WD_WorldDebugOps.WipeTrenchAtMouse);
            Add(fortsTools, "Delete Fortification/Building", IconDelete,
                "Click a tile to remove a road block, spike trap, AT, or advanced building.",
                DebugDashKind.Action, DebugActions_Travelers.DeleteRoadblockHere);
            Add(fortsTools, "Destroy road", IconDelete,
                "Click tiles to strip land road links.",
                DebugDashKind.SelfManaged, WD_WorldDebugOps.BeginDestroyRoad);
            Add(fortsTools, "Destroy bridge", IconDelete,
                "Click a bank or water tile to destroy a bridge.",
                DebugDashKind.SelfManaged, WD_WorldDebugOps.BeginDestroyBridge);
            Add(fortsTools, "Damage fortification 500", IconMinus,
                "WD debug: click a road block, spike trap, AT, or artillery turret (−500 HP).",
                DebugDashKind.Click, WD_WorldDebugOps.DamageFortification500);
            Add(fortsTools, "Heal fortification 500", IconPlus,
                "WD debug: click a road block, spike trap, AT, or artillery turret (+500 HP).",
                DebugDashKind.Click, WD_WorldDebugOps.HealFortification500);
            Add(fortsTools, "Force daily project now", IconAdv,
                "WD debug: click an NPC settlement to force a daily advanced building project.",
                DebugDashKind.Click, DebugActions_AdvancedBuildings.ForceAttempt);

            Add(raidsTools, "Force raid from target", IconAttack,
                "Raid type → click an NPC settlement to force that raid style.",
                DebugDashKind.SelfManaged, WD_WorldDebugOps.BeginForceRaidFromTarget);
            Add(raidsTools, "Force desperation raid", IconAttack,
                "WD debug: click an NPC settlement to force desperation.",
                DebugDashKind.Click, DebugActions_Travelers.ForceDesperationRaidClickSettlement);
            Add(raidsTools, "Force Turtle", IconAttack,
                "WD debug: click an NPC settlement to force Turtle.",
                DebugDashKind.Click, DebugActions_Travelers.ForceTurtleClickSettlement);
            Add(raidsTools, "Force Vanguard", IconAttack,
                "WD debug: click an NPC settlement to force Vanguard.",
                DebugDashKind.Click, DebugActions_Travelers.ForceVanguardForwardAssault);
            Add(raidsTools, "Force Invasion", IconAttack,
                "WD debug: click an NPC settlement to force Invasion.",
                DebugDashKind.Click, DebugActions_Travelers.ForceInvasionForwardAssault);
            Add(raidsTools, "Create raid", IconAttack,
                "Raid type → faction → strength → origin tile → dest tile (land bait if no target WO).",
                DebugDashKind.SelfManaged, WD_WorldDebugOps.BeginCreateRaid);
            Add(raidsTools, "Create outpost / colony raid", IconAttack,
                "Click a player outpost or colony, then type → faction → strength → origin tile.",
                DebugDashKind.SelfManaged, WD_WorldDebugOps.BeginCreateOutpostOrColonyRaid);
            Add(raidsTools, "Destroy travelers on tile", IconDelete,
                "Pick a tile and destroy all WD travelers there.",
                DebugDashKind.Action, DebugActions_Travelers.DestroyTravelersOnTile);
            Add(raidsTools, "Destroy all active travelers", IconDelete,
                "Immediately destroy every spawned WD traveler.",
                DebugDashKind.Instant, DebugActions_Travelers.DestroyAllActiveTravelers);

            Add(intelTools, "View World as / Show FoW", IconConfig,
                "Debug: pick a faction POV or toggle Show fog of war. Normal play uses player FoW when Settlement Intel is enabled.",
                DebugDashKind.Instant, WorldComponent_WDVisualizerToggle.OpenViewWorldAsFloatMenu);
            Add(intelTools, "Make site known to faction", IconConfig,
                "Click a settlement/outpost, then pick To all factions or a single faction to Discover it.",
                DebugDashKind.SelfManaged, WD_WorldDebugOps.BeginMakeSiteKnownToFaction);
            Add(intelTools, "Make site unknown to faction", IconDelete,
                "Click a settlement/outpost, then pick faction X to Forget it for X.",
                DebugDashKind.SelfManaged, WD_WorldDebugOps.BeginMakeSiteUnknownToFaction);
            Add(intelTools, "Clear knowledge of selected", IconDelete,
                "Click a settlement or outpost to clear all factions' knowledge of that site.",
                DebugDashKind.Click, WD_WorldDebugOps.ClearKnowledgeOfSelected);
            Add(intelTools, "Clear faction intel", IconDelete,
                "Wipe known sites/travelers/GotBurned for the player or a clicked site's faction.",
                DebugDashKind.SelfManaged, WD_WorldDebugOps.BeginClearFactionIntel);
            Add(intelTools, "Set/clear GotBurned", IconConfig,
                "Stamp or clear GotBurned with the player as attacker vs a clicked site.",
                DebugDashKind.SelfManaged, WD_WorldDebugOps.BeginSetOrClearGotBurned);
            Add(intelTools, "Force scout from selected NPC settlement", IconAttack,
                "Click an NPC settlement to spawn a nimble scout (ignores T2/cooldown gates).",
                DebugDashKind.Click, WD_WorldDebugOps.ForceScoutFromSelectedNpcSettlement);
            Add(intelTools, "Bootstrap intel now", IconConfig,
                "Run SettlementIntel BootstrapAllFactions immediately.",
                DebugDashKind.Instant, WD_WorldDebugOps.BootstrapIntelNow);

            Add(progressionTools, "Force Early Game", IconConfig,
                "Force escalation stage to Early.",
                DebugDashKind.Instant, DebugActions_Escalation.ForceEarlyGame);
            Add(progressionTools, "Force Mid Game", IconConfig,
                "Force escalation stage to Mid.",
                DebugDashKind.Instant, DebugActions_Escalation.ForceMidGame);
            Add(progressionTools, "Force Late Game", IconConfig,
                "Force escalation stage to Late.",
                DebugDashKind.Instant, DebugActions_Escalation.ForceLateGame);
            Add(progressionTools, "Show cluster stats", IconConfig,
                "WD debug: click a settlement for cluster stats.",
                DebugDashKind.Click, DebugActions_Travelers.ShowClusterStats);

            Add(questsTools, "Road building quest: force generate", IconConfig,
                "Force the colony road-link quest (ignores setting; needs colony + nearby ally/neutral town).",
                DebugDashKind.Instant, DebugActions_Quests.RoadBuildingForceGenerate);
            Add(questsTools, "Build outpost quest: force generate", IconConfig,
                "Force the first-outpost intro quest (ignores setting; needs nearby ally/neutral asker).",
                DebugDashKind.Instant, DebugActions_Quests.BuildOutpostForceGenerate);
            Add(questsTools, "Capture settlement quest: force generate", IconConfig,
                "Force the common-enemy settlement quest (ignores setting; needs asker + shared enemy town).",
                DebugDashKind.Instant, DebugActions_Quests.CaptureSettlementForceGenerate);
            Add(questsTools, "Spy-ops quest: force generate", IconConfig,
                "Force the spy-ops intro quest (ignores setting; needs asker + shared enemy town).",
                DebugDashKind.Instant, DebugActions_Quests.SpyOpsForceGenerate);
            Add(questsTools, "Fortify quest: force generate", IconConfig,
                "Force the fortify intro quest (ignores setting; needs asker + their land-reachable town).",
                DebugDashKind.Instant, DebugActions_Quests.FortifyQuestForceGenerate);
            Add(questsTools, "Scout world map quest: force generate", IconConfig,
                "Force the scout-the-world-map intro quest (ignores setting; needs closest ally/neutral town).",
                DebugDashKind.Instant, DebugActions_Quests.ScoutWorldMapForceGenerate);
            Add(questsTools, "Victory: force generate quest", IconConfig,
                "Start / re-roll the World Domination victory quest.",
                DebugDashKind.Instant, DebugActions_Quests.VictoryForceGenerateQuest);
            Add(questsTools, "Victory: set streak to 14", IconConfig,
                "Set victory hold-day streak to 14 (near completion).",
                DebugDashKind.Instant, DebugActions_Quests.VictoryStreak14);
            Add(questsTools, "Victory: force complete", IconConfig,
                "Complete active victory quest or open victory dialog.",
                DebugDashKind.Instant, DebugActions_Quests.VictoryForceComplete);

            Add(miscTools, "Pollution +25%", IconPlus,
                "WD debug: click a world tile to add 25% pollution (Biotech). Clamped 0-100%.",
                DebugDashKind.Click, DebugActions_WorldDebug.PollutionPlus25AtMouse, PlusMinusIconInnerPad);
            Add(miscTools, "Pollution -25%", IconMinus,
                "WD debug: click a world tile to remove 25% pollution (Biotech). Clamped 0-100%.",
                DebugDashKind.Click, DebugActions_WorldDebug.PollutionMinus25AtMouse, PlusMinusIconInnerPad);
            Add(miscTools, "Toggle unlimited assault mortar support", IconConfig,
                "Flip experimentalUnlimitedAssaultMortarSupport and report the new state.",
                DebugDashKind.Instant, () => ToggleSettingBool(
                    "Unlimited assault mortar support",
                    () => WorldDominationMod.settings.experimentalUnlimitedAssaultMortarSupport,
                    v => WorldDominationMod.settings.experimentalUnlimitedAssaultMortarSupport = v));
            Add(miscTools, "Toggle outpost armory", IconConfig,
                "Flip experimentalOutpostArmory and report the new state.",
                DebugDashKind.Instant, () => ToggleSettingBool(
                    "Outpost armory",
                    () => WorldDominationMod.settings.experimentalOutpostArmory,
                    v => WorldDominationMod.settings.experimentalOutpostArmory = v));
            Add(miscTools, "Toggle outpost CE passive ammo", IconConfig,
                "Flip experimentalOutpostCePassiveAmmo and report the new state.",
                DebugDashKind.Instant, () => ToggleSettingBool(
                    "Outpost CE passive ammo",
                    () => WorldDominationMod.settings.experimentalOutpostCePassiveAmmo,
                    v => WorldDominationMod.settings.experimentalOutpostCePassiveAmmo = v));
            Add(miscTools, "Toggle retain outpost equipment color", IconConfig,
                "Flip experimentalRetainOutpostEquipmentColor and report the new state.",
                DebugDashKind.Instant, () => ToggleSettingBool(
                    "Retain outpost equipment color",
                    () => WorldDominationMod.settings.experimentalRetainOutpostEquipmentColor,
                    v => WorldDominationMod.settings.experimentalRetainOutpostEquipmentColor = v));
            Add(miscTools, "Toggle trench defenses", IconConfig,
                "Flip enableTrenches; turning off calls WorldActions_Trenches.OnFeatureDisabled.",
                DebugDashKind.Instant, ToggleTrenches);
            Add(miscTools, "Force outpost type change", IconConfig,
                "Click a player outpost, then pick a new outpost type (debug force apply).",
                DebugDashKind.SelfManaged, WD_WorldDebugOps.BeginForceOutpostTypeChange);
            Add(miscTools, "Force random diplomacy change", IconConfig,
                "Force a random diplomacy buff/nerf change.",
                DebugDashKind.Instant, DebugActions_Travelers.ForceRandomDiplomacyChange);
            Add(miscTools, "Trigger revolt", IconConfig,
                "Pick rebel faction (defeated labeled), then click a seed settlement for a real revolt (settings target range, soft-fill).",
                DebugDashKind.SelfManaged, DebugActions_Settlements.BeginTriggerRevolt);
            Add(miscTools, "Defeat Faction", IconConfig,
                "Click an NPC WD settlement: destroy all of that faction's towns and mark defeated.",
                DebugDashKind.SelfManaged, DebugActions_Settlements.BeginDefeatFaction);
            Add(miscTools, "Change Settlement Owner", IconConfig,
                "Click an NPC WD settlement, then pick a new WD owner (defeated labeled). Replaces the settlement (name/type/strength kept); respawns owned AT/advanced buildings; restamps road blocks and spike traps.",
                DebugDashKind.SelfManaged, DebugActions_Settlements.BeginChangeSettlementOwner);
            Add(miscTools, "Warehouse: add full stack...", IconConfig,
                "Pick a thing def and add a full stack to a warehouse.",
                DebugDashKind.Action, DebugActions_Warehouse.AddFullStackToWarehouse);
            Add(miscTools, "Unlock outpost upgrade delivery", IconConfig,
                "Click a player outpost to clear a stuck pending upgrade delivery.",
                DebugDashKind.Action, DebugActions_Travelers.UnlockOutpostUpgradeSelection);
            Add(miscTools, "Add unwavering prisoner to outpost", IconConfig,
                "Click a player outpost to add an unwavering prisoner.",
                DebugDashKind.Action, DebugActions_Travelers.AddUnwaveringPrisonerToOutpost);
            Add(miscTools, "Simulate settlement conquered here", IconConfig,
                "Open conquest outpost dialog at a clicked ruins/settlement tile.",
                DebugDashKind.Action, DebugActions_Travelers.OpenConquestOutpostDialogAtTile);
            Add(miscTools, "Raid bias → player (15d)", IconConfig,
                "Click NPC site: that faction biases raids toward the player for 15 days (not a quest).",
                DebugDashKind.Click, DebugActions_Quests.RaidBiasClickedToPlayer);
            Add(miscTools, "Raid bias: clear", IconConfig,
                "Click NPC site: clear that faction’s raid bias.",
                DebugDashKind.Click, DebugActions_Quests.RaidBiasClearClicked);
        }

        private static void ToggleSettingBool(string label, Func<bool> get, Action<bool> set)
        {
            if (WorldDominationMod.settings == null) return;
            bool next = !get();
            set(next);
            Messages.Message($"WD debug: {label} → {(next ? "ON" : "OFF")}", MessageTypeDefOf.NeutralEvent);
        }

        private static void ToggleTrenches()
        {
            if (WorldDominationMod.settings == null) return;
            bool next = !WorldDominationMod.settings.enableTrenches;
            WorldDominationMod.settings.enableTrenches = next;
            if (!next)
                WorldActions_Trenches.OnFeatureDisabled();
            Messages.Message($"WD debug: Trench defenses → {(next ? "ON" : "OFF")}", MessageTypeDefOf.NeutralEvent);
        }
    }
}
