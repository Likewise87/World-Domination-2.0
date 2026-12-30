using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace TSA_WorldDomination
{
    /// <summary>
    /// Colony trench intercept: Auto from <see cref="ColonyStrengthPool"/> plus lending player outposts,
    /// Fight deploy extraction, and captive delivery onto the player colony map (prison beds, else reachable edge).
    /// Does not touch NPC-facing offensive/defensive pools or hub storyteller / ranking.
    /// </summary>
    public static class ColonyTrenchDefenseUtility
    {
        private const int VirtualCaptiveSafetyCeiling = 12;
        private const float StrengthPerEstimatedAttacker = 50f;
        /// <summary>Share of estimated lost attackers that become virtual captives on Auto wins.</summary>
        private const float VirtualCaptiveOfLostFraction = 0.18f;

        private static readonly List<Pawn> EligibleScratch = new List<Pawn>(32);
        private static readonly List<Pawn> LeavingScratch = new List<Pawn>(32);
        private static readonly List<(Pawn pawn, float str)> RankedScratch = new List<(Pawn, float)>(32);
        private static readonly List<Outpost_Recruiting.PawnKindPoolEntry> KindPoolScratch =
            new List<Outpost_Recruiting.PawnKindPoolEntry>(16);
        private static readonly List<Outpost_Recruiting.XenotypePoolEntry> XenotypePoolScratch =
            new List<Outpost_Recruiting.XenotypePoolEntry>(16);

        public static bool IsPlayerColonySettlement(WorldObject wo) =>
            wo is Settlement settlement
            && settlement.Faction == Faction.OfPlayer
            && !settlement.Destroyed;

        public static Settlement AsPlayerColony(WorldObject wo) =>
            IsPlayerColonySettlement(wo) ? (Settlement)wo : null;

        private static readonly List<Pawn> SurplusResultScratch = new List<Pawn>(32);

        /// <summary>Colony side of trench Auto: colony pool (available for defense) plus trench-upgrade bonuses.</summary>
        public static float GetColonyDefenseStrength(Settlement colony)
        {
            CompViralSpread comp = ColonyStrengthPool.CompFor(colony);
            return ColonyStrengthPool.GetAvailableForDefense(comp) + GetColonyTrenchUpgradeDefensiveBonus(colony);
        }

        /// <summary>
        /// Trench Auto defenders: the colony plus nearby player outposts lending their detach pool
        /// (same ally pull as outpost defense). <paramref name="supports"/> receives (outpost, committed).
        /// </summary>
        public static float BuildAutoDefense(
            Settlement colony,
            WorldObject_Traveler traveler,
            WorldComponent_SpreadManager manager,
            List<KeyValuePair<WorldObject_WD_Outpost, float>> supports)
        {
            supports?.Clear();
            float total = GetColonyDefenseStrength(colony);
            if (colony == null) return total;
            List<WorldObject_WD_Outpost> donors = WD_OutpostDefenseEncounterUtility.CollectPlayerSupportOutposts(colony, traveler, manager);
            for (int i = 0; i < donors.Count; i++)
            {
                float committed = OutpostStrengthBudget.GetAvailableForSupportDefense(donors[i]);
                if (committed <= 0.01f) continue;
                supports?.Add(new KeyValuePair<WorldObject_WD_Outpost, float>(donors[i], committed));
                total += committed;
            }
            return total;
        }

        /// <summary>Walk-ready free escorts + mechs that can leave without emptying the colony escort floor.</summary>
        public static void CollectDeployableSurplus(Settlement colony, List<Pawn> into)
        {
            into?.Clear();
            if (into == null || colony?.Map == null) return;

            EligibleScratch.Clear();
            RankedScratch.Clear();
            CollectImmediateTransferCandidates(colony.Map, EligibleScratch);
            for (int i = 0; i < EligibleScratch.Count; i++)
            {
                Pawn p = EligibleScratch[i];
                VirtualPawnSummary v = VirtualPawnSummary.FromPawn(p);
                float str = v != null ? v.CombatStrength : 0f;
                RankedScratch.Add((p, str));
            }

            RankedScratch.Sort((a, b) => b.str.CompareTo(a.str));

            LeavingScratch.Clear();
            for (int i = 0; i < RankedScratch.Count; i++)
            {
                Pawn candidate = RankedScratch[i].pawn;
                LeavingScratch.Add(candidate);
                if (!PlayerPawnTransferUtility.ValidateColonyLeavingPawns(colony, LeavingScratch, out _))
                    LeavingScratch.RemoveAt(LeavingScratch.Count - 1);
            }

            // Never AddRange onto LeavingScratch itself (aliasing doubles the result).
            if (!ReferenceEquals(into, LeavingScratch))
                into.AddRange(LeavingScratch);
        }

        /// <summary>Sum of trench-eligible upgrade defensive bonuses built on the colony.</summary>
        public static float GetColonyTrenchUpgradeDefensiveBonus(Settlement colony)
        {
            var comp = colony?.GetComponent<CompViralSpread>();
            return ColonyTrenchUpgrades.GetDefensiveBonus(comp);
        }

        public static void CollectImmediateTransferCandidates(Map map, List<Pawn> into)
        {
            into?.Clear();
            if (into == null || map?.mapPawns?.AllPawnsSpawned == null) return;
            Faction player = Faction.OfPlayer;
            if (player == null) return;

            var pawns = map.mapPawns.AllPawnsSpawned;
            for (int i = 0; i < pawns.Count; i++)
            {
                Pawn p = pawns[i];
                if (p == null || p.Destroyed || p.Dead) continue;
                if (p.Faction != player) continue;
                if (p.IsPrisonerOfColony) continue;
                if (!PlayerPawnTransferUtility.IsCapableOfImmediateTransfer(p)) continue;

                bool freeEscort = PlayerPawnTransferUtility.IsFreeEscortHumanlike(p);
                bool mech = p.RaceProps?.IsMechanoid == true;
                if (!freeEscort && !mech) continue;
                into.Add(p);
            }
        }

        public static bool TryAutoResolve(
            WorldObject_Traveler traveler,
            Settlement colony,
            WorldComponent_SpreadManager manager)
        {
            if (traveler == null || traveler.Destroyed || colony == null || colony.Destroyed)
                return false;

            WdTrenchInterceptUtility.MarkResolved(traveler, colony);

            float attackerStrength = Mathf.Max(0f, traveler.travelerStrength);
            var supports = new List<KeyValuePair<WorldObject_WD_Outpost, float>>();
            float defenderStrength = BuildAutoDefense(colony, traveler, manager, supports);
            float ratio = attackerStrength / (defenderStrength > 0f ? defenderStrength : 1f);
            var seth = WorldDominationMod.settings;
            RaidResolvedOutcome outcome = RaidCasualtyModel.Resolve(
                ratio, seth, null, traveler.Faction, colony.Faction);

            bool defenderWon = !outcome.attackerWon;
            ApplyAutoResolveDefenderWounds(colony, outcome.defLossPct);
            ColonyStrengthPool.ApplyLossPct(ColonyStrengthPool.CompFor(colony), outcome.defLossPct);
            for (int i = 0; i < supports.Count; i++)
                supports[i].Key.GetComponent<CompViralSpread>()?.ReduceOffensiveByAmount(outcome.defLossPct * supports[i].Value, true);
            int captives = 0;

            if (defenderWon)
            {
                float initial = traveler.initialStrength > 0f ? traveler.initialStrength : attackerStrength;
                captives = GenerateAndDeliverVirtualCaptives(
                    colony, traveler.Faction, initial, outcome.attLossPct);

                manager?.AddLog(new SpreadLogEntry(
                    "TSA_WD_Log_ColonyTrench_AutoWin".Translate(
                        colony.LabelCap, traveler.LabelCap, captives.ToString()),
                    traveler, colony) { category = SpreadLogCategory.Raid });

                string attackerName = traveler.Faction?.Name ?? traveler.LabelCap;
                string letterText = "TSA_WD_ColonyTrench_AutoWinLetter_Text".Translate(colony.LabelCap, attackerName);
                if (captives > 0)
                    letterText += "\n\n" + "TSA_WD_ColonyTrench_FightWonCaptivesExtra".Translate(captives.ToString());
                Find.LetterStack.ReceiveLetter(
                    "TSA_WD_ColonyTrench_AutoWinLetter_Label".Translate(),
                    letterText,
                    LetterDefOf.PositiveEvent,
                    colony);

                traveler.suppressDestroyedWorldFx = true;
                traveler.Destroy();
            }
            else
            {
                manager?.AddLog(new SpreadLogEntry(
                    "TSA_WD_Log_ColonyTrench_AutoLose".Translate(colony.LabelCap, traveler.LabelCap),
                    traveler, colony) { category = SpreadLogCategory.Raid });

                Messages.Message(
                    "TSA_WD_ColonyTrench_AutoLose".Translate(colony.LabelCap, traveler.LabelCap),
                    traveler,
                    MessageTypeDefOf.NeutralEvent);

                traveler.ApplyExternalStrength(traveler.travelerStrength * (1f - outcome.attLossPct));
                if (traveler.travelerStrength <= 0.01f)
                {
                    traveler.suppressDestroyedWorldFx = true;
                    traveler.Destroy();
                    return true;
                }

                ResumeTravelerTowardHub(traveler);
            }

            return true;
        }

        public static void ResumeTravelerTowardHub(WorldObject_Traveler traveler)
        {
            if (traveler == null || traveler.Destroyed) return;
            WorldObject dest = traveler.targetObject;
            if (TravelerEndpointUtility.IsLiveEndpoint(dest))
                traveler.pather?.StartPath(dest.Tile);
            else if (traveler.pather != null && traveler.pather.destTile.Valid)
                traveler.pather.StartPath(traveler.pather.destTile);
        }

        public static void SkipTrench(WorldObject_Traveler traveler, Settlement colony)
        {
            WdTrenchInterceptUtility.MarkResolved(traveler, colony);
            ResumeTravelerTowardHub(traveler);
        }

        /// <param name="supportSelections">Nearby player outposts lending occupants / stored transport / mechs.</param>
        public static bool StartManualFight(
            WorldObject_Traveler traveler,
            Settlement colony,
            IReadOnlyList<Pawn> fighters,
            List<KeyValuePair<WorldObject_WD_Outpost, List<Pawn>>> supportSelections = null)
        {
            if (traveler == null || traveler.Destroyed || colony == null || colony.Destroyed)
                return false;

            int ownerCount = fighters?.Count ?? 0;
            bool anySupport = false;
            if (supportSelections != null)
            {
                for (int s = 0; s < supportSelections.Count; s++)
                {
                    List<Pawn> wanted = supportSelections[s].Value;
                    if (wanted != null && wanted.Count > 0)
                    {
                        anySupport = true;
                        break;
                    }
                }
            }
            // Support-only OK when leave-behind keeps every colony pawn home.
            if (ownerCount == 0 && !anySupport) return false;

            if (ownerCount > 0)
            {
                if (!PlayerPawnTransferUtility.ValidateColonyLeavingPawns(colony, fighters as List<Pawn> ?? new List<Pawn>(fighters), out string reject))
                {
                    if (!reject.NullOrEmpty())
                        Messages.Message(reject, MessageTypeDefOf.RejectInput, false);
                    return false;
                }

                for (int i = 0; i < fighters.Count; i++)
                {
                    Pawn p = fighters[i];
                    if (p == null || p.Destroyed || p.Dead) continue;
                    if (!PlayerPawnTransferUtility.IsCapableOfImmediateTransfer(p, out string reason))
                    {
                        Messages.Message(reason, MessageTypeDefOf.RejectInput, false);
                        return false;
                    }
                }
            }

            var all = new List<Pawn>(ownerCount);
            var homes = new Dictionary<Pawn, WorldObject>();
            if (fighters != null)
            {
                for (int i = 0; i < fighters.Count; i++)
                {
                    Pawn p = fighters[i];
                    if (p == null || p.Destroyed || p.Dead) continue;
                    all.Add(p);
                    homes[p] = colony;
                }
            }

            if (supportSelections != null)
            {
                for (int s = 0; s < supportSelections.Count; s++)
                {
                    WorldObject_WD_Outpost donor = supportSelections[s].Key;
                    List<Pawn> wanted = supportSelections[s].Value;
                    if (donor == null || donor.Destroyed || donor.ManualDefenseActive) continue;
                    if (wanted == null || wanted.Count == 0) continue;
                    AppendDonorPawns(donor.ExtractDefenseSupportPawns(wanted), donor, all, homes);
                    AppendDonorPawns(donor.ExtractManualDefenseStoredTransportPawns(wanted), donor, all, homes);
                    AppendDonorPawns(donor.ExtractManualDefenseMechanoids(wanted), donor, all, homes);
                }
            }

            if (all.Count == 0) return false;

            WdTrenchInterceptUtility.MarkResolved(traveler, colony);
            traveler.targetObject = colony;
            WD_CaravanClashUtility.StartTrenchInterceptionEncounterDropPods(all, traveler, colony, homes);
            return true;
        }

        private static void AppendDonorPawns(List<Pawn> extracted, WorldObject home, List<Pawn> all, Dictionary<Pawn, WorldObject> homes)
        {
            if (extracted == null) return;
            for (int i = 0; i < extracted.Count; i++)
            {
                Pawn p = extracted[i];
                if (p == null) continue;
                all.Add(p);
                homes[p] = home;
            }
        }

        public static int GenerateAndDeliverVirtualCaptives(
            Settlement colony,
            Faction enemyFaction,
            float enemyInitialStrength,
            float enemyLossPct)
        {
            if (colony == null || colony.Destroyed) return 0;
            if (enemyFaction == null || enemyFaction.IsPlayer) return 0;
            if (enemyLossPct <= 0.05f) return 0;

            Map map = EnsureColonyMap(colony);
            if (map == null) return 0;

            int estimatedForce = Mathf.Max(1, Mathf.RoundToInt(enemyInitialStrength / StrengthPerEstimatedAttacker));
            int desired = Mathf.RoundToInt(estimatedForce * enemyLossPct * VirtualCaptiveOfLostFraction);
            desired = Mathf.Clamp(desired, 0, VirtualCaptiveSafetyCeiling);
            if (desired <= 0 && enemyLossPct >= 0.35f && estimatedForce >= 2)
                desired = 1;
            if (desired <= 0) return 0;

            Outpost_Recruiting.BuildPawnKindPoolFromFaction(enemyFaction, KindPoolScratch);
            Outpost_Recruiting.BuildXenotypePoolFromFaction(enemyFaction, XenotypePoolScratch);

            int captured = 0;
            for (int i = 0; i < desired; i++)
            {
                PawnKindDef kind = Outpost_Recruiting.RollPawnKindFromPool(KindPoolScratch);
                XenotypeDef xenotype = Outpost_Recruiting.RollXenotypeFromPool(XenotypePoolScratch);
                Pawn pawn = Outpost_Recruiting.GenerateHostilePawn(enemyFaction, xenotype, kind);
                if (pawn == null || pawn.Destroyed) continue;
                if (!OutpostPrisonerUtility.IsOutpostCapturable(pawn))
                {
                    pawn.Destroy(DestroyMode.Vanish);
                    continue;
                }

                WD_OutpostDefenseSkirmishUtility.ApplySkirmishInjuries(pawn);
                OutpostDefenseLootUtility.StripAndPlaceCaptiveGear(pawn, colony, map);
                if (TryDeliverPrisonerToColony(pawn, colony, map))
                    captured++;
                else if (!pawn.Destroyed)
                    pawn.Destroy(DestroyMode.Vanish);
            }

            return captured;
        }

        public static int HarvestCaptivesFromClashMap(Settlement colony, Map clashMap)
        {
            if (colony == null || colony.Destroyed || clashMap?.mapPawns == null) return 0;
            Faction player = Faction.OfPlayer;
            if (player == null) return 0;

            Map colonyMap = EnsureColonyMap(colony);
            if (colonyMap == null) return 0;

            var toCapture = new List<Pawn>();
            IReadOnlyList<Pawn> all = clashMap.mapPawns.AllPawnsSpawned;
            for (int i = 0; i < all.Count; i++)
            {
                Pawn pawn = all[i];
                if (OutpostPrisonerUtility.IsManualDefenseCapturable(pawn, player))
                    toCapture.Add(pawn);
            }

            int captured = 0;
            for (int i = 0; i < toCapture.Count; i++)
            {
                Pawn captive = toCapture[i];
                OutpostDefenseLootUtility.StripAndPlaceCaptiveGear(captive, colony, colonyMap);
                if (TryDeliverPrisonerToColony(captive, colony, colonyMap))
                    captured++;
            }
            return captured;
        }

        public static Map EnsureColonyMap(Settlement colony)
        {
            if (colony == null || colony.Destroyed) return null;
            if (colony.Map != null) return colony.Map;
            return GetOrGenerateMapUtility.GetOrGenerateMap(colony.Tile, Find.World.info.initialMapSize, null);
        }

        /// <summary>Prisoner beds first; otherwise a reachable map-edge cell.</summary>
        public static bool TryDeliverPrisonerToColony(Pawn pawn, Settlement colony, Map map = null)
        {
            if (pawn == null || pawn.Destroyed || pawn.Dead) return false;
            if (colony == null || colony.Destroyed) return false;
            map ??= EnsureColonyMap(colony);
            if (map == null) return false;

            if (pawn.Spawned) pawn.DeSpawn();
            pawn.holdingOwner?.Remove(pawn);
            if (Find.WorldPawns != null && Find.WorldPawns.Contains(pawn))
                Find.WorldPawns.RemovePawn(pawn);

            if (pawn.guest != null)
            {
                pawn.guest.SetGuestStatus(Faction.OfPlayer, GuestStatus.Prisoner);
                if (pawn.guest.Recruitable)
                {
                    PrisonerInteractionModeDef recruit = PrisonerInteractionModeDefOf.AttemptRecruit;
                    if (recruit != null)
                        pawn.guest.SetExclusiveInteraction(recruit);
                }
                else
                {
                    PrisonerInteractionModeDef maintain = PrisonerInteractionModeDefOf.MaintainOnly;
                    if (maintain != null)
                        pawn.guest.SetExclusiveInteraction(maintain);
                }
            }

            IntVec3 cell = FindPrisonerBedCell(map);
            if (!cell.IsValid)
                cell = FindReachableEdgeCell(map);
            if (!cell.IsValid)
                cell = DropCellFinder.TradeDropSpot(map);

            try
            {
                GenSpawn.Spawn(pawn, cell, map);
            }
            catch
            {
                return false;
            }

            Window_Prisoners.InvalidateCache();
            PrisonerRosterUtility.TryAutoSmartAssignNewCapture(pawn);
            return pawn.Spawned;
        }

        private static IntVec3 FindPrisonerBedCell(Map map)
        {
            if (map?.listerBuildings?.AllBuildingsColonistOfClass<Building_Bed>() == null)
                return IntVec3.Invalid;

            foreach (Building_Bed bed in map.listerBuildings.AllBuildingsColonistOfClass<Building_Bed>())
            {
                if (bed == null || !bed.Spawned || !bed.ForPrisoners) continue;
                if (bed.Medical) continue;
                for (int i = 0; i < bed.SleepingSlotsCount; i++)
                {
                    IntVec3 sleep = bed.GetSleepingSlotPos(i);
                    if (!sleep.IsValid || !sleep.InBounds(map)) continue;
                    if (sleep.GetFirstPawn(map) != null) continue;
                    return sleep;
                }
            }
            return IntVec3.Invalid;
        }

        public static IntVec3 FindReachableEdgeCellPublic(Map map) => FindReachableEdgeCell(map);

        private static IntVec3 FindReachableEdgeCell(Map map)
        {
            if (map == null) return IntVec3.Invalid;
            if (RCellFinder.TryFindRandomPawnEntryCell(out IntVec3 cell, map, 0.35f, true, null))
                return cell;
            if (CellFinder.TryFindRandomEdgeCellWith(
                    c => c.Standable(map) && !c.Fogged(map) && map.reachability.CanReachColony(c),
                    map,
                    CellFinder.EdgeRoadChance_Ignore,
                    out cell))
                return cell;
            return IntVec3.Invalid;
        }

        public static bool HasActiveTrenchClashForColony(Settlement colony)
        {
            if (colony == null) return false;
            var maps = Current.Game?.Maps;
            if (maps == null) return false;
            for (int i = 0; i < maps.Count; i++)
            {
                Map m = maps[i];
                if (m == null) continue;
                var clash = m.GetComponent<WD_MapComponent_CaravanClash>();
                if (clash == null || !clash.EncounterActive) continue;
                if (clash.IsInterceptOrigin(colony))
                    return true;
            }
            return false;
        }

        public static bool HasActiveTrenchClashOnTile(Settlement colony, int tileId)
        {
            if (colony == null || tileId < 0) return false;
            var maps = Current.Game?.Maps;
            if (maps == null) return false;
            for (int i = 0; i < maps.Count; i++)
            {
                Map m = maps[i];
                if (m == null || !m.Tile.Valid || m.Tile.tileId != tileId) continue;
                var clash = m.GetComponent<WD_MapComponent_CaravanClash>();
                if (clash == null || !clash.EncounterActive) continue;
                if (clash.IsInterceptOrigin(colony))
                    return true;
            }
            return false;
        }

        /// <summary>Apply Auto casualty wounds to a defLossPct-scaled slice of surplus humanlikes; bed-place downed only.</summary>
        public static void ApplyAutoResolveDefenderWounds(Settlement colony, float defLossPct)
        {
            if (colony?.Map == null) return;
            CollectDeployableSurplus(colony, SurplusResultScratch);
            var humanlikes = new List<Pawn>();
            for (int i = 0; i < SurplusResultScratch.Count; i++)
            {
                Pawn p = SurplusResultScratch[i];
                if (p == null || p.Destroyed || p.Dead) continue;
                if (p.RaceProps?.Humanlike != true) continue;
                humanlikes.Add(p);
            }
            if (humanlikes.Count == 0) return;

            defLossPct = Mathf.Clamp01(defLossPct);
            if (defLossPct < 0.02f) return;

            int hurtCount = Mathf.Clamp(Mathf.CeilToInt(humanlikes.Count * defLossPct), 1, humanlikes.Count);
            humanlikes.Shuffle();
            var toPlace = new List<Pawn>();
            for (int i = 0; i < hurtCount; i++)
            {
                Pawn p = humanlikes[i];
                WD_OutpostDefenseSkirmishUtility.ApplySkirmishInjuries(p);
                if (p.Destroyed || p.Dead) continue;
                if (p.Downed || HealthAIUtility.ShouldSeekMedicalRestUrgent(p))
                    toPlace.Add(p);
            }

            if (toPlace.Count > 0)
                ColonyReturnPlacementUtility.PlacePawnsOnColonyMap(colony.Map, toPlace);
        }
    }
}
