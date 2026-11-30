using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace TSA_WorldDomination
{
    /// <summary>
    /// Inspect tab on player colonies that own trenches: trench-eligible upgrades only,
    /// instant map-stock purchase (mirrors outpost Upgrades layout, not the traveler path).
    /// </summary>
    public class WITab_ColonyTrench_Upgrades : WITab
    {
        private const float HeaderOffsetY = 0f;
        private const float ColGap = 18f;
        private const float IconColW = 56f;
        private const float IconPadding = 8f;

        private Vector2 rightScrollPos;
        private Vector2 leftDetailScrollPos;
        private string selectedUpgradeDefName;
        private Settlement selectionColony;

        private readonly List<OutpostUpgradeDef> catalog = new List<OutpostUpgradeDef>();
        private readonly List<CachedColonyUpgradeRow> cachedRows = new List<CachedColonyUpgradeRow>(8);
        private readonly Dictionary<string, Dictionary<string, bool>> availabilityByDef =
            new Dictionary<string, Dictionary<string, bool>>();

        private int cachedRowsTick = -1;
        private int cachedRowsFingerprint = int.MinValue;
        private string cachedHeadline;
        private string cachedEmptyLabel;
        private string cachedBuyLabel;

        private struct CachedColonyUpgradeRow
        {
            public OutpostUpgradeDef Def;
            public string ImpactSummary;
            public bool Built;
            public bool CanBuy;
            public string RejectReason;
        }

        public WITab_ColonyTrench_Upgrades()
        {
            size = new Vector2(960f, 580f);
            labelKey = "TSA_WD_ColonyTrench_UpgradesTabLabel";
        }

        private Settlement SelColony => SelObject as Settlement;

        public override bool IsVisible
        {
            get
            {
                Settlement colony = SelColony;
                if (colony == null || colony.Destroyed || colony.Faction != Faction.OfPlayer)
                    return false;
                if (!colony.HasMap) return false;
                return WorldComponent_WdTrenches.Get()?.OwnerHasAnyEdge(colony) == true;
            }
        }

        protected override void FillTab()
        {
            Settlement colony = SelColony;
            if (colony == null) return;

            if (!ReferenceEquals(selectionColony, colony))
            {
                selectionColony = colony;
                selectedUpgradeDefName = null;
                rightScrollPos = Vector2.zero;
                leftDetailScrollPos = Vector2.zero;
                InvalidateCatalogCache();
            }

            EnsureCatalogFresh(colony);
            EnsureDefaultSelection();

            Rect body = new Rect(0f, HeaderOffsetY, size.x, size.y - HeaderOffsetY).ContractedBy(10f);
            Text.Font = GameFont.Medium;
            Widgets.Label(
                new Rect(body.x, body.y, body.width, 30f),
                cachedHeadline ??= "TSA_WD_ColonyTrench_UpgradesTitle".Translate());
            Text.Font = GameFont.Small;
            Widgets.DrawLineHorizontal(body.x, body.y + 32f, body.width);

            float columnsTop = body.y + 38f;
            float columnsBottom = body.yMax;
            float leftW = Mathf.Max(260f, body.width * 0.42f);
            Rect leftArea = new Rect(body.x, columnsTop, leftW, columnsBottom - columnsTop);
            Rect rightArea = new Rect(
                body.x + leftW + ColGap,
                columnsTop,
                body.xMax - (body.x + leftW + ColGap),
                columnsBottom - columnsTop);
            Widgets.DrawLineVertical(body.x + leftW + ColGap * 0.5f, columnsTop, columnsBottom - columnsTop);

            DrawLeftColumn(leftArea, colony);
            DrawRightColumn(rightArea, colony);
        }

        private void EnsureDefaultSelection()
        {
            if (catalog.Count == 0)
            {
                selectedUpgradeDefName = null;
                return;
            }

            if (!string.IsNullOrEmpty(selectedUpgradeDefName))
            {
                for (int i = 0; i < catalog.Count; i++)
                {
                    if (catalog[i]?.defName == selectedUpgradeDefName)
                        return;
                }
            }

            selectedUpgradeDefName = catalog[0]?.defName;
        }

        private OutpostUpgradeDef SelectedDef
        {
            get
            {
                if (string.IsNullOrEmpty(selectedUpgradeDefName)) return null;
                for (int i = 0; i < catalog.Count; i++)
                {
                    OutpostUpgradeDef d = catalog[i];
                    if (d != null && d.defName == selectedUpgradeDefName)
                        return d;
                }
                return null;
            }
        }

        private void DrawLeftColumn(Rect leftArea, Settlement colony)
        {
            CompViralSpread comp = colony.GetComponent<CompViralSpread>();
            OutpostUpgradeDef def = SelectedDef;
            if (def == null)
            {
                GUI.color = Color.gray;
                Widgets.Label(leftArea, cachedEmptyLabel ??= "TSA_WD_ColonyTrench_Upgrade_Empty".Translate());
                GUI.color = Color.white;
                return;
            }

            bool built = ColonyTrenchUpgrades.GetLevel(comp, def.defName) > 0;
            float contentH = MeasureDetailHeight(def, leftArea.width - 8f);
            Rect view = new Rect(0f, 0f, leftArea.width - 16f, Mathf.Max(contentH, leftArea.height));
            Widgets.BeginScrollView(leftArea, ref leftDetailScrollPos, view);

            float x = 0f;
            float y = 0f;
            float w = view.width;

            Texture2D icon = Outpost_Upgrade_UI.GetUpgradeIcon(def);
            Rect iconRect = new Rect(x, y, Outpost_Upgrade_UI.DetailIconSize, Outpost_Upgrade_UI.DetailIconSize);
            if (icon != null)
                Outpost_Upgrade_UI.DrawTextureTopFit(iconRect, icon);
            else
                Widgets.DrawBox(iconRect);

            Text.Font = GameFont.Medium;
            Widgets.Label(
                new Rect(
                    x + Outpost_Upgrade_UI.DetailIconSize + 10f,
                    y,
                    w - Outpost_Upgrade_UI.DetailIconSize - 10f,
                    Outpost_Upgrade_UI.DetailTitleLineH),
                def.LabelCap);
            Text.Font = GameFont.Small;
            y += Mathf.Max(Outpost_Upgrade_UI.DetailIconSize, Outpost_Upgrade_UI.DetailTitleLineH) + 4f;

            string desc = def.description;
            if (!desc.NullOrEmpty())
            {
                float descH = Text.CalcHeight(desc, w);
                GUI.color = Color.gray;
                Widgets.Label(new Rect(x, y, w, descH), desc);
                GUI.color = Color.white;
                y += descH + Outpost_Upgrade_UI.DetailSectionGap;
            }

            GUI.color = new Color(0.75f, 0.82f, 1f);
            Widgets.Label(new Rect(x, y, w, Outpost_Upgrade_UI.DetailLineH),
                "TSA_WD_OutpostUpgrades_ColumnBenefits".Translate());
            GUI.color = Color.white;
            y += Outpost_Upgrade_UI.DetailLineH;
            y = Outpost_Upgrade_UI.DrawBenefitLines(x, y, w, def, false, built, null);
            y += Outpost_Upgrade_UI.DetailSectionGap;

            availabilityByDef.TryGetValue(def.defName, out Dictionary<string, bool> avail);
            y = Outpost_Upgrade_UI.DrawCostSection(x, y, w, def, avail, built);
            y += Outpost_Upgrade_UI.DetailSectionGap;

            if (built)
            {
                Rect box = new Rect(x, y, w, Outpost_Upgrade_UI.DeployedStatusBoxH);
                Widgets.DrawBoxSolid(box, Outpost_Upgrade_UI.RowBgDeployed);
                Widgets.DrawBox(box);
                GUI.color = Color.green;
                Text.Anchor = TextAnchor.MiddleCenter;
                Widgets.Label(box, "TSA_WD_ColonyTrench_Upgrade_AlreadyBuilt".Translate(def.LabelCap));
                Text.Anchor = TextAnchor.UpperLeft;
                GUI.color = Color.white;
            }
            else
            {
                Rect buyRect = new Rect(x, y, w, Outpost_Upgrade_UI.BuildButtonH);
                CachedColonyUpgradeRow? row = FindCachedRow(def.defName);
                bool canBuy = row?.CanBuy == true;
                GUI.enabled = canBuy;
                if (Widgets.ButtonText(buyRect, cachedBuyLabel ??= "TSA_WD_ColonyTrench_Upgrade_Buy".Translate()))
                    PromptPurchase(colony, def);
                GUI.enabled = true;
                if (!canBuy && !string.IsNullOrEmpty(row?.RejectReason))
                    TooltipHandler.TipRegion(buyRect, row.Value.RejectReason);
            }

            Widgets.EndScrollView();
        }

        private void DrawRightColumn(Rect rightArea, Settlement colony)
        {
            float y = rightArea.y;
            Widgets.Label(
                new Rect(rightArea.x, y, rightArea.width, Outpost_Upgrade_UI.RightColHeaderH),
                cachedHeadline ??= "TSA_WD_ColonyTrench_UpgradesTitle".Translate());
            y += Outpost_Upgrade_UI.RightColHeaderH + 2f;

            if (cachedRows.Count == 0)
            {
                GUI.color = Color.gray;
                Widgets.Label(
                    new Rect(rightArea.x, y, rightArea.width, 28f),
                    cachedEmptyLabel ??= "TSA_WD_ColonyTrench_Upgrade_Empty".Translate());
                GUI.color = Color.white;
                return;
            }

            Rect scrollOuter = new Rect(rightArea.x, y, rightArea.width, rightArea.yMax - y);
            float rowH = Outpost_Upgrade_UI.CompactRowHeight + Outpost_Upgrade_UI.CompactRowPadding;
            float viewH = cachedRows.Count * rowH;
            Rect view = new Rect(0f, 0f, scrollOuter.width - 16f, Mathf.Max(viewH, scrollOuter.height));
            Widgets.BeginScrollView(scrollOuter, ref rightScrollPos, view);

            float curY = 0f;
            for (int i = 0; i < cachedRows.Count; i++)
            {
                CachedColonyUpgradeRow row = cachedRows[i];
                OutpostUpgradeDef def = row.Def;
                if (def == null) continue;

                bool isSelected = def.defName == selectedUpgradeDefName;
                Rect rowRect = new Rect(0f, curY, view.width, Outpost_Upgrade_UI.CompactRowHeight);

                if (isSelected)
                    Widgets.DrawBoxSolid(rowRect, Outpost_Upgrade_UI.RowBgSelected);
                else
                {
                    Color? bg = Outpost_Upgrade_UI.GetRowBackground(row.Built, false, false, false, false);
                    if (bg.HasValue)
                        Widgets.DrawBoxSolid(rowRect, bg.Value);
                }
                if (isSelected)
                    Widgets.DrawBox(rowRect, 1);

                float rowContentY = curY + (rowRect.height - Outpost_Upgrade_UI.CompactRowHeight) * 0.5f;
                Texture2D icon = Outpost_Upgrade_UI.GetUpgradeIcon(def);
                Rect iconRect = new Rect(
                    IconPadding,
                    rowContentY + (Outpost_Upgrade_UI.CompactRowHeight - Outpost_Upgrade_UI.CompactRowIconSize) * 0.5f,
                    Outpost_Upgrade_UI.CompactRowIconSize,
                    Outpost_Upgrade_UI.CompactRowIconSize);
                if (icon != null)
                    Outpost_Upgrade_UI.DrawTextureTopFit(iconRect, icon);

                Rect labelRect = new Rect(
                    IconColW,
                    rowContentY,
                    view.width - IconColW - 8f,
                    22f);
                Text.Anchor = TextAnchor.MiddleLeft;
                Widgets.Label(labelRect, def.LabelCap);
                Text.Anchor = TextAnchor.UpperLeft;
                if (!string.IsNullOrEmpty(row.ImpactSummary))
                {
                    Rect impactRect = new Rect(IconColW, rowContentY + 22f, view.width - IconColW - 8f, 24f);
                    Text.Font = GameFont.Tiny;
                    GUI.color = new Color(0.65f, 0.65f, 0.65f);
                    Widgets.Label(impactRect, row.ImpactSummary);
                    GUI.color = Color.white;
                    Text.Font = GameFont.Small;
                }

                if (Mouse.IsOver(rowRect))
                    Widgets.DrawHighlight(rowRect);
                if (Widgets.ButtonInvisible(rowRect))
                    selectedUpgradeDefName = def.defName;

                curY += rowH;
            }

            Widgets.EndScrollView();
        }

        private void InvalidateCatalogCache()
        {
            cachedRowsTick = -1;
            cachedRowsFingerprint = int.MinValue;
        }

        private void EnsureCatalogFresh(Settlement colony)
        {
            int fp = CatalogFingerprint(colony);
            int tick = Find.TickManager.TicksGame;
            if (cachedRows.Count > 0
                && cachedRowsFingerprint == fp
                && cachedRowsTick >= 0
                && tick - cachedRowsTick < Outpost_Dialog_UI.LiveRefreshIntervalTicks)
                return;

            CompViralSpread comp = colony.GetComponent<CompViralSpread>();
            Map map = ColonyTrenchDefenseUtility.EnsureColonyMap(colony);
            ColonyTrenchUpgrades.CollectCatalog(catalog);
            cachedRows.Clear();
            availabilityByDef.Clear();
            for (int i = 0; i < catalog.Count; i++)
            {
                OutpostUpgradeDef def = catalog[i];
                if (def == null) continue;

                bool built = ColonyTrenchUpgrades.GetLevel(comp, def.defName) > 0;
                var avail = new Dictionary<string, bool>();
                availabilityByDef[def.defName] = avail;

                bool canBuy = false;
                string reject = null;
                if (!built)
                {
                    List<OutpostUpgradeCostEntry> cost = def.GetEffectiveCost();
                    if (map == null)
                        reject = "TSA_WD_ColonyTrench_Upgrade_Fail".Translate();
                    else if (cost != null && cost.Count > 0)
                    {
                        canBuy = ColonyWorldBuildMaterials.HasCost(map, null, cost, out reject, avail);
                        if (!canBuy && reject.NullOrEmpty())
                            reject = "TSA_WD_ColonyTrench_Upgrade_Fail".Translate();
                    }
                    else
                        canBuy = true;
                }

                cachedRows.Add(new CachedColonyUpgradeRow
                {
                    Def = def,
                    ImpactSummary = Outpost_Upgrade_UI.FormatCompactImpactSummary(def),
                    Built = built,
                    CanBuy = canBuy,
                    RejectReason = reject
                });
            }

            cachedRowsFingerprint = fp;
            cachedRowsTick = tick;
        }

        private CachedColonyUpgradeRow? FindCachedRow(string defName)
        {
            if (string.IsNullOrEmpty(defName)) return null;
            for (int i = 0; i < cachedRows.Count; i++)
            {
                if (cachedRows[i].Def?.defName == defName)
                    return cachedRows[i];
            }
            return null;
        }

        private static int CatalogFingerprint(Settlement colony)
        {
            unchecked
            {
                int h = WdMedievalMode.Active ? 1 : 0;
                var levels = colony?.GetComponent<CompViralSpread>()?.colonyTrenchUpgradeLevels;
                if (levels == null || levels.Count == 0)
                    return h;
                foreach (var kv in levels)
                {
                    h = (h * 397) ^ (kv.Key?.GetHashCode() ?? 0);
                    h = (h * 397) ^ kv.Value;
                }
                return h;
            }
        }

        private float MeasureDetailHeight(OutpostUpgradeDef def, float w)
        {
            float h = Mathf.Max(Outpost_Upgrade_UI.DetailIconSize, Outpost_Upgrade_UI.DetailTitleLineH) + 4f;
            if (!def.description.NullOrEmpty())
                h += Text.CalcHeight(def.description, w) + Outpost_Upgrade_UI.DetailSectionGap;
            int benefitLines = Outpost_Upgrade_UI.CountBenefitLines(def);
            h += Outpost_Upgrade_UI.DetailLineH;
            h += benefitLines == 0
                ? Outpost_Upgrade_UI.DetailLineH
                : benefitLines * Outpost_Upgrade_UI.DetailLineH;
            h += Outpost_Upgrade_UI.DetailSectionGap;
            h += Outpost_Upgrade_UI.DetailLineH;
            List<OutpostUpgradeCostEntry> costs = def.GetEffectiveCost();
            int costLines = 0;
            if (costs != null)
            {
                for (int i = 0; i < costs.Count; i++)
                {
                    if (costs[i]?.thingDef != null && costs[i].count > 0)
                        costLines++;
                }
            }
            h += Mathf.Max(1, costLines) * Outpost_Upgrade_UI.DetailCostLineH;
            h += Outpost_Upgrade_UI.DetailSectionGap;
            h += Outpost_Upgrade_UI.BuildButtonH + 8f;
            return h;
        }

        private void PromptPurchase(Settlement colony, OutpostUpgradeDef def)
        {
            if (def == null) return;
            string msg = "TSA_WD_ColonyTrench_Upgrade_Confirm".Translate(def.LabelCap);
            Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(msg, () => ExecutePurchase(colony, def), true));
        }

        private void ExecutePurchase(Settlement colony, OutpostUpgradeDef def)
        {
            if (ColonyTrenchUpgrades.TryPurchase(colony, def, out string reject))
            {
                SoundDefOf.Click.PlayOneShotOnCamera();
                Messages.Message(
                    "TSA_WD_ColonyTrench_Upgrade_Built".Translate(def.LabelCap),
                    colony,
                    MessageTypeDefOf.TaskCompletion,
                    false);
                InvalidateCatalogCache();
                EnsureCatalogFresh(colony);
            }
            else if (!reject.NullOrEmpty())
            {
                Messages.Message(reject, MessageTypeDefOf.RejectInput);
            }
        }
    }
}
