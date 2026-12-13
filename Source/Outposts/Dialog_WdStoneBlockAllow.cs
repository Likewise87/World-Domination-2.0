using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace TSA_WorldDomination
{
    /// <summary>Global AnyStoneBlocks allowlist. Opened from the outpost Upgrades tab headline.</summary>
    public class Dialog_WdStoneBlockAllow : Window
    {
        private const float HeaderHeight = 28f;
        private const float RowH = 32f;
        private const float IconSize = 24f;
        private const float CheckSize = 24f;
        private const float ColPad = 6f;
        private const float ColStockW = 88f;
        private const float ColUseW = 168f;

        private Vector2 scrollPos;
        private int countsTick = -1;
        private readonly List<string> cachedCountLabels = new List<string>(16);

        public override Vector2 InitialSize => new Vector2(560f, 520f);

        public Dialog_WdStoneBlockAllow()
        {
            doCloseX = true;
            absorbInputAroundWindow = true;
            closeOnClickedOutside = false;
        }

        public override void PostOpen()
        {
            base.PostOpen();
            WorldComponent_WdStoneBlockAllow.EnsureCatalog();
            RefreshCounts(force: true);
        }

        public override void DoWindowContents(Rect inRect)
        {
            RefreshCounts(force: false);

            IReadOnlyList<ThingDef> catalog = WorldComponent_WdStoneBlockAllow.Catalog;
            Text.Font = GameFont.Medium;
            Widgets.Label(new Rect(0f, 0f, inRect.width, 30f), "TSA_WD_OutpostUpgrades_StoneAllowTitle".Translate());
            Text.Font = GameFont.Small;

            float buttonsH = CloseButSize.y + 12f;
            float tableTop = 36f;
            float tableH = Mathf.Max(40f, inRect.height - tableTop - buttonsH);
            Rect headerRect = new Rect(0f, tableTop, inRect.width, HeaderHeight);
            DrawHeaders(headerRect);
            Widgets.DrawLineHorizontal(0f, tableTop + HeaderHeight, inRect.width);

            Rect scrollOuter = new Rect(0f, tableTop + HeaderHeight + 4f, inRect.width, Mathf.Max(24f, tableH - HeaderHeight - 4f));
            int n = catalog != null ? catalog.Count : 0;
            float contentH = n == 0 ? 28f : n * RowH;
            Rect scrollView = new Rect(0f, 0f, inRect.width - 16f, Mathf.Max(contentH, scrollOuter.height));
            Widgets.BeginScrollView(scrollOuter, ref scrollPos, scrollView);

            if (n == 0)
            {
                GUI.color = Color.gray;
                Widgets.Label(new Rect(0f, 0f, scrollView.width, 24f), "TSA_WD_OutpostUpgrades_StoneAllowEmpty".Translate());
                GUI.color = Color.white;
            }
            else
            {
                for (int i = 0; i < n; i++)
                    DrawRow(new Rect(0f, i * RowH, scrollView.width, RowH), catalog[i], i);
            }

            Widgets.EndScrollView();

            Rect closeRect = new Rect(inRect.width - CloseButSize.x, inRect.height - CloseButSize.y, CloseButSize.x, CloseButSize.y);
            if (Widgets.ButtonText(closeRect, "CloseButton".Translate()))
                Close();
        }

        private static void LayoutColumns(float width, out float typeW, out float stockX, out float useX)
        {
            useX = width - ColUseW;
            stockX = useX - ColStockW;
            typeW = Mathf.Max(80f, stockX - ColPad);
        }

        private void DrawHeaders(Rect hRect)
        {
            LayoutColumns(hRect.width - 16f, out float typeW, out float stockX, out float useX);
            Text.Font = GameFont.Tiny;
            GUI.color = Color.gray;
            Text.Anchor = TextAnchor.MiddleLeft;
            Rect typeRect = new Rect(hRect.x + ColPad, hRect.y, typeW - ColPad, HeaderHeight);
            Widgets.Label(typeRect, "TSA_WD_OutpostUpgrades_StoneAllowColType".Translate());

            Rect stockRect = new Rect(hRect.x + stockX, hRect.y, ColStockW - ColPad, HeaderHeight);
            Text.Anchor = TextAnchor.MiddleRight;
            Widgets.Label(stockRect, "TSA_WD_OutpostUpgrades_StoneAllowColStock".Translate());
            TooltipHandler.TipRegion(stockRect, "TSA_WD_OutpostUpgrades_StoneAllowStockTip".Translate());

            Rect useRect = new Rect(hRect.x + useX, hRect.y, ColUseW - ColPad, HeaderHeight);
            Text.Anchor = TextAnchor.MiddleCenter;
            Widgets.Label(useRect, "TSA_WD_OutpostUpgrades_StoneAllowColUse".Translate());
            TooltipHandler.TipRegion(useRect, "TSA_WD_OutpostUpgrades_StoneAllowTip".Translate());

            Text.Anchor = TextAnchor.UpperLeft;
            GUI.color = Color.white;
            Text.Font = GameFont.Small;
        }

        private void DrawRow(Rect row, ThingDef def, int index)
        {
            if (def == null) return;
            if ((index % 2) == 0)
                Widgets.DrawHighlight(row);
            if (Mouse.IsOver(row))
                Widgets.DrawLightHighlight(row);

            LayoutColumns(row.width, out float typeW, out float stockX, out float useX);

            Rect iconRect = new Rect(row.x + ColPad, row.y + (row.height - IconSize) * 0.5f, IconSize, IconSize);
            Widgets.ThingIcon(iconRect, def);
            Rect nameRect = new Rect(iconRect.xMax + 6f, row.y, Mathf.Max(24f, typeW - (iconRect.xMax + 6f - row.x)), row.height);
            Text.Anchor = TextAnchor.MiddleLeft;
            Widgets.Label(nameRect, def.LabelCap);

            Rect stockRect = new Rect(row.x + stockX, row.y, ColStockW - ColPad, row.height);
            Text.Anchor = TextAnchor.MiddleRight;
            string countLabel = index < cachedCountLabels.Count ? cachedCountLabels[index] : "0";
            Widgets.Label(stockRect, countLabel);
            TooltipHandler.TipRegion(stockRect, "TSA_WD_OutpostUpgrades_StoneAllowStockTip".Translate());

            Rect checkRect = new Rect(
                row.x + useX + (ColUseW - CheckSize) * 0.5f,
                row.y + (row.height - CheckSize) * 0.5f,
                CheckSize,
                CheckSize);
            bool allowed = WorldComponent_WdStoneBlockAllow.IsAllowed(def);
            bool draw = allowed;
            Widgets.Checkbox(checkRect.position, ref draw, CheckSize, paintable: true);
            if (draw != allowed)
            {
                WorldComponent_WdStoneBlockAllow comp = WorldComponent_WdStoneBlockAllow.Get();
                comp?.SetAllowed(def, draw);
            }

            Text.Anchor = TextAnchor.UpperLeft;
        }

        private void RefreshCounts(bool force)
        {
            int tick = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            if (!force && countsTick >= 0 && tick - countsTick < Outpost_Dialog_UI.LiveRefreshIntervalTicks)
                return;
            countsTick = tick;
            IReadOnlyList<ThingDef> catalog = WorldComponent_WdStoneBlockAllow.Catalog;
            cachedCountLabels.Clear();
            if (catalog == null) return;
            for (int i = 0; i < catalog.Count; i++)
                cachedCountLabels.Add(ColonyWorldBuildMaterials.CountHaveForThingDef(catalog[i]).ToString());
        }
    }
}
