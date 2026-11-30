using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace TSA_WorldDomination
{
    /// <summary>
    /// Colony trench arm intercept: Fight / Auto (colony pool plus lending outposts) / Let pass.
    /// Layout mirrors <see cref="Dialog_OutpostDefenseChoice"/> trench mode.
    /// </summary>
    public class Dialog_ColonyTrenchDefenseChoice : Window
    {
        private readonly WorldObject_Traveler traveler;
        private readonly Settlement colony;
        private readonly WorldComponent_SpreadManager manager;

        private float attackerStrength;
        private float defenderStrength;
        private float attackerRatio;
        private RaidOutcomeForecast defenderForecast;

        private List<RaidForceRow> atkForceRows = new List<RaidForceRow>();
        private List<RaidForceRow> defForceRows = new List<RaidForceRow>();
        private List<string> atkDetails = new List<string>();
        private List<string> defDetails = new List<string>();
        private readonly List<KeyValuePair<WorldObject_WD_Outpost, float>> supportScratch =
            new List<KeyValuePair<WorldObject_WD_Outpost, float>>();
        private Vector2 scrollAtk;
        private Vector2 scrollDef;

        private string cachedTitleLabel;
        private string cachedArrivalLine;

        public override Vector2 InitialSize => new Vector2(650f, 700f);

        public Dialog_ColonyTrenchDefenseChoice(
            WorldObject_Traveler traveler,
            Settlement colony,
            WorldComponent_SpreadManager manager)
        {
            this.traveler = traveler;
            this.colony = colony;
            this.manager = manager;
            doCloseX = false;
            doCloseButton = false;
            absorbInputAroundWindow = true;
            forcePause = true;
            closeOnAccept = false;
            closeOnCancel = false;
            CalculateDefenseMath();
        }

        public bool IsForColony(Settlement candidate)
            => colony != null && candidate != null && colony == candidate;

        public bool IsForTraveler(WorldObject_Traveler candidate)
            => traveler != null && candidate != null && traveler == candidate;

        private void CalculateDefenseMath()
        {
            attackerStrength = Mathf.Max(0f, traveler?.travelerStrength ?? 0f);
            supportScratch.Clear();
            defenderStrength = ColonyTrenchDefenseUtility.BuildAutoDefense(colony, traveler, manager, supportScratch);
            attackerRatio = 0f;
            defenderForecast = default;
            atkForceRows.Clear();
            defForceRows.Clear();
            atkDetails = new List<string>();
            defDetails = new List<string>();

            var seth = WorldDominationMod.settings;
            cachedTitleLabel = "TSA_WD_ColonyTrench_Title".Translate().ToString();

            float departed = traveler != null && traveler.initialStrength > 0f
                ? traveler.initialStrength
                : attackerStrength;
            float efficiency = departed > 0.01f ? Mathf.Clamp01(attackerStrength / departed) : 1f;
            string arrMath = departed.ToString("F0") + " x " + efficiency.ToStringPercent() + " = " + attackerStrength.ToString("F0");
            cachedArrivalLine = "TSA_WD_StrengthAtArrival".Translate() + ": " + arrMath;

            if (traveler == null || colony == null)
                return;

            BuildAttackerForceRows(seth, attackerStrength);
            BuildDefenderForceRows(seth);

            attackerRatio = attackerStrength / (defenderStrength > 0f ? defenderStrength : 1f);
            defenderForecast = RaidCasualtyModel.GetForecast(attackerRatio, seth, traveler?.Faction, colony?.Faction);
        }

        private void BuildDefenderForceRows(WorldDominationSettings seth)
        {
            defForceRows.Clear();
            defDetails = new List<string>();
            float colonyStrength = ColonyTrenchDefenseUtility.GetColonyDefenseStrength(colony);
            var row = new RaidForceRow
            {
                Label = colony?.LabelCap ?? "Colony",
                Faction = colony?.Faction,
                Role = RaidContribRole.DefenderPrimary,
                Committed = colonyStrength,
                DisplayStrength = colonyStrength,
                Included = true,
                CanToggle = false,
            };
            row.Tooltip = RaidForceRow.BuildTooltip(row);
            defForceRows.Add(row);
            defDetails.Add(row.ToLegacyDetailLine());

            for (int i = 0; i < supportScratch.Count; i++)
            {
                RaidForceRow ally = RaidForceRow.FromWorldObject(
                    supportScratch[i].Key, RaidContribRole.DefenderAlly, supportScratch[i].Value, seth, included: true, canToggle: false);
                defForceRows.Add(ally);
                defDetails.Add(ally.ToLegacyDetailLine());
            }
        }

        private void BuildAttackerForceRows(WorldDominationSettings seth, float arrivedStrength)
        {
            atkForceRows.Clear();
            atkDetails = new List<string>();

            if (traveler?.contributionFactors != null && traveler.contributionFactors.Count > 0)
            {
                var ordered = new List<WorldObject>();
                WorldObject origin = traveler.originObject;
                if (origin != null && traveler.contributionFactors.ContainsKey(origin))
                    ordered.Add(origin);

                if (traveler.raidAttackerList != null)
                {
                    for (int i = 0; i < traveler.raidAttackerList.Count; i++)
                    {
                        WorldObject wo = traveler.raidAttackerList[i];
                        if (wo == null || ordered.Contains(wo)) continue;
                        if (traveler.contributionFactors.ContainsKey(wo))
                            ordered.Add(wo);
                    }
                }

                foreach (var kv in traveler.contributionFactors)
                {
                    if (kv.Key != null && !ordered.Contains(kv.Key))
                        ordered.Add(kv.Key);
                }

                for (int i = 0; i < ordered.Count; i++)
                {
                    WorldObject wo = ordered[i];
                    if (wo == null) continue;
                    float share = traveler.contributionFactors.TryGetValue(wo, out float factor)
                        ? factor * arrivedStrength
                        : 0f;
                    RaidContribRole role = i == 0 ? RaidContribRole.AttackerPrimary : RaidContribRole.AttackerAlly;
                    RaidForceRow row = RaidForceRow.FromWorldObject(wo, role, share, seth, included: true, canToggle: false);
                    atkForceRows.Add(row);
                    atkDetails.Add(row.ToLegacyDetailLine());
                }
                return;
            }

            WorldObject fallback = traveler?.originObject;
            if (fallback != null)
            {
                RaidForceRow row = RaidForceRow.FromWorldObject(
                    fallback, RaidContribRole.AttackerPrimary, arrivedStrength, seth, included: true, canToggle: false);
                atkForceRows.Add(row);
                atkDetails.Add(row.ToLegacyDetailLine());
                return;
            }

            var synthetic = new RaidForceRow
            {
                Label = traveler?.Faction?.Name ?? "?",
                Faction = traveler?.Faction,
                Role = RaidContribRole.AttackerPrimary,
                Committed = arrivedStrength,
                DisplayStrength = arrivedStrength,
                Included = true,
                CanToggle = false,
            };
            synthetic.Tooltip = RaidForceRow.BuildTooltip(synthetic);
            atkForceRows.Add(synthetic);
            atkDetails.Add(synthetic.ToLegacyDetailLine());
        }

        public override void DoWindowContents(Rect inRect)
        {
            Listing_Standard listing = new Listing_Standard();
            listing.Begin(inRect);

            Text.Font = GameFont.Medium;
            listing.Label(cachedTitleLabel);
            Text.Font = GameFont.Small;
            listing.GapLine();

            Rect pauseRect = listing.GetRect(
                Outpost_Dialog_UI.PauseHeaderHeight + Outpost_Dialog_UI.AfterPauseBannerGap);
            float pauseY = pauseRect.y;
            Outpost_Dialog_UI.DrawGamePausedLabel(ref pauseY, pauseRect.width, pauseRect.x);

            listing.Label("TSA_WD_ColonyTrench_Text".Translate(
                colony?.LabelCap ?? "Colony",
                traveler?.Faction?.Name ?? "Unknown"));
            listing.Gap(8f);

            Rect powers = listing.GetRect(70f);
            RaidUIUtils.DrawRaidPowerBoxes(powers, attackerStrength, defenderStrength, "TSA_WD_Attackers", "TSA_WD_Defender");

            listing.Gap(12f);
            listing.Label(cachedArrivalLine);

            listing.Gap(8f);
            float relStr = defenderStrength > 0f ? (defenderStrength / attackerStrength) : defenderStrength;
            RaidUIUtils.DrawRaidForecast(listing, defenderForecast, attackerRatio, defenderPerspective: true,
                "TSA_WD_RelativeStrength".Translate(relStr.ToString("F2")));

            listing.Gap(15f);
            listing.Label("TSA_WD_ReinforcementBreakdown".Translate());
            Rect breakdownRect = listing.GetRect(180f);
            RaidUIUtils.DrawRaidForceBreakdownScrolls(
                breakdownRect,
                atkForceRows,
                defForceRows,
                atkDetails,
                defDetails,
                ref scrollAtk,
                ref scrollDef);

            listing.GapLine();

            Rect utilityRow = listing.GetRect(36f);
            if (Widgets.ButtonText(utilityRow, "TSA_WD_ColonyTrench_GoToColony".Translate()))
                GoToColony();

            listing.Gap(8f);
            Rect actionRow = listing.GetRect(42f);
            float third = (actionRow.width - 12f) / 3f;
            Rect autoRect = new Rect(actionRow.x, actionRow.y, third, actionRow.height);
            Rect manualRect = new Rect(actionRow.x + third + 6f, actionRow.y, third, actionRow.height);
            Rect skipRect = new Rect(actionRow.x + 2f * (third + 6f), actionRow.y, third, actionRow.height);

            bool sameArmBusy = traveler != null
                && WdTrenchInterceptUtility.HasLiveDefenseMapOnTile(colony, traveler.Tile.tileId);

            if (Widgets.ButtonText(autoRect, "TSA_WD_OutpostDefense_AutoResolve".Translate()))
            {
                Close();
                ColonyTrenchDefenseUtility.TryAutoResolve(traveler, colony, manager);
            }
            if (!sameArmBusy && Widgets.ButtonText(manualRect, "TSA_WD_OutpostDefense_FightManually".Translate()))
            {
                Close();
                if (traveler != null && !traveler.Destroyed)
                    traveler.targetObject = colony;
                Find.WindowStack.Add(new Dialog_OutpostDefenseDeploy(traveler, colony, manager));
            }
            else if (sameArmBusy)
            {
                GUI.color = Color.gray;
                Widgets.ButtonText(manualRect, "TSA_WD_OutpostDefense_FightManually".Translate());
                GUI.color = Color.white;
                TooltipHandler.TipRegion(manualRect, "TSA_WD_OutpostDefense_FightDisabledSameArm".Translate());
            }
            if (Widgets.ButtonText(skipRect, "TSA_WD_OutpostDefense_SkipTrench".Translate()))
            {
                Close();
                ColonyTrenchDefenseUtility.SkipTrench(traveler, colony);
            }

            listing.End();
        }

        private void GoToColony()
        {
            if (colony == null || colony.Destroyed) return;
            windowRect.x = Mathf.Max(20f, UI.screenWidth - windowRect.width - 30f);
            windowRect.y = Mathf.Max(20f, (UI.screenHeight - windowRect.height) * 0.5f);
            CameraJumper.TryJump(colony);
            Find.WorldSelector.ClearSelection();
            Find.WorldSelector.Select(colony);
        }
    }
}
