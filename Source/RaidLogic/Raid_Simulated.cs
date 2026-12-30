using System;
using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using Verse;
using UnityEngine;

namespace TSA_WorldDomination
{
    public static class Raid_Simulated
    {
        /// <summary>
        /// At raid resolution (settlement arrival or caravan interception), abort if diplomacy changed
        /// so the attacker is no longer hostile to the defender. Refunds committed strength via contribution DNA.
        /// </summary>
        /// <param name="defenderFactionOverride">When set (e.g. player caravan interception), used instead of <paramref name="target"/>.Faction.</param>
        /// <returns>True if the raid was aborted (caller should stop processing).</returns>
        public static bool TryAbortIfNoLongerHostile(
            WorldObject_Traveler traveler,
            WorldObject attacker,
            WorldObject target,
            WorldComponent_SpreadManager manager,
            Faction defenderFactionOverride = null)
        {
            if (traveler == null) return false;

            Faction attFac = attacker?.Faction ?? TravelerEndpointUtility.GetRaidAttackerFaction(traveler);
            Faction defFac = defenderFactionOverride ?? target?.Faction;
            if (attFac == null || defFac == null) return false;
            if (WorldActions_Utils.SafeHostileTo(attFac, defFac)) return false;

            float efficiency = (traveler.initialStrength > 0) ? (traveler.travelerStrength / traveler.initialStrength) : 1f;
            WorldObject attWorld = attacker ?? traveler.originObject ?? traveler;

            var abortEntry = new SpreadLogEntry(
                "TSA_WD_Log_Raid_Aborted_NoLongerHostile".Translate(attFac.Name, defFac.Name),
                attWorld, target);
            abortEntry.isRaid = true;
            abortEntry.isAttempt = true;
            abortEntry.isAborted = true;
            abortEntry.attStr = traveler.initialStrength;
            abortEntry.efficiencyFactor = efficiency;
            abortEntry.defStr = 0f;
            manager?.AddLog(abortEntry);
            RefundStrength(traveler, 1.0f, efficiency);
            RefundAlliedRaidOrderGoodwill(traveler);
            traveler.suppressDestroyedWorldFx = true;
            return true;
        }

        /// <summary>
        /// Mid-travel / single-shot: abort+refund via <see cref="TryAbortIfNoLongerHostile"/> then Destroy
        /// so a later tick cannot double-refund DNA.
        /// </summary>
        public static bool TryAbortAndDestroyIfNoLongerHostile(
            WorldObject_Traveler traveler,
            WorldObject attacker,
            WorldObject target,
            WorldComponent_SpreadManager manager,
            Faction defenderFactionOverride = null)
        {
            if (traveler == null || traveler.Destroyed) return false;
            if (!TryAbortIfNoLongerHostile(traveler, attacker, target, manager, defenderFactionOverride))
                return false;
            if (!traveler.Destroyed)
                traveler.Destroy();
            return true;
        }

        /// <summary>Returns true when Feature B marauding accepted a new target and the traveler should be kept alive by the caller instead of destroyed.</summary>
        public static bool ExecuteTravelerRaid(WorldObject_Traveler traveler, WorldComponent_SpreadManager manager)
        {
            if (traveler?.targetObject is WorldObject_WD_Outpost outpost && outpost.Faction == Faction.OfPlayer)
            {
                PlayerWdRaidDispatchUtil.NotifyPlayerContact(traveler);
                HandlePlayerOutpostRaidArrival(traveler, manager);
                return false;
            }

            var seth = WorldDominationMod.settings;
            WorldObject attacker = TravelerEndpointUtility.GetRaidAttackerContext(traveler);
            Faction attackerFaction = TravelerEndpointUtility.GetRaidAttackerFaction(traveler);
            WorldObject target = traveler.targetObject;

            float efficiency = (traveler.initialStrength > 0) ? (traveler.travelerStrength / traveler.initialStrength) : 1.0f;

            if (!TravelerEndpointUtility.IsLiveEndpoint(target) || target.Faction == attackerFaction)
            {
                string abortKey = !TravelerEndpointUtility.IsLiveEndpoint(target) ? "TSA_WD_Log_Raid_Aborted_TargetNull" :
                    "TSA_WD_Log_Raid_Aborted_SameFaction";
                var abortEntry = new SpreadLogEntry(abortKey.Translate(), attacker, target);
                abortEntry.isRaid = true;
                abortEntry.isAttempt = true;
                abortEntry.isAborted = true;
                abortEntry.attStr = traveler.initialStrength;
                abortEntry.efficiencyFactor = efficiency;
                abortEntry.defStr = 0f;
                manager?.AddLog(abortEntry);
                RefundStrength(traveler, 1.0f);
                RefundAlliedRaidOrderGoodwill(traveler);
                traveler.suppressDestroyedWorldFx = true;
                return false;
            }

            if (TryAbortIfNoLongerHostile(traveler, attacker, target, manager))
                return false;

            var targetComp = target.GetComponent<CompViralSpread>();

            if (target is Settlement settlement && target.Faction != null && target.Faction.IsPlayer)
            {
                // World caravan becomes a map raid; not a combat wipe overlay.
                // No live origin settlement: pack-up / desperation / debug Create-raid columns
                // (same as TryInterceptRaidAtPlayerColony). Uses traveler.Faction + mission
                // (land / drop-pod / gravship) for the incident.
                PlayerWdRaidDispatchUtil.NotifyPlayerContact(traveler);
                traveler.suppressDestroyedWorldFx = true;
                if (attacker is Settlement attSettlement)
                {
                    Raid_OnPlayerColony.HandleRaidOnPlayer(attSettlement, settlement, traveler.raidAttackerList, traveler.travelerStrength, traveler.raidAttackerDetails, manager, traveler);
                }
                else if (traveler.Faction != null)
                {
                    Raid_OnPlayerColony.HandleRaidOnPlayerFromPackUp(settlement, traveler.travelerStrength, manager, traveler);
                }
                else
                {
                    var abortEntry = new SpreadLogEntry("TSA_WD_Log_Raid_Aborted_TargetNull".Translate(), attacker, target);
                    abortEntry.isRaid = true;
                    abortEntry.isAttempt = true;
                    abortEntry.isAborted = true;
                    abortEntry.attStr = traveler.initialStrength;
                    abortEntry.efficiencyFactor = efficiency;
                    abortEntry.defStr = 0f;
                    manager?.AddLog(abortEntry);
                    RefundStrength(traveler, 1.0f);
                    RefundAlliedRaidOrderGoodwill(traveler);
                }
                return false;
            }

            // --- COMBAT DATA (shared snapshot: same defender discovery + totals as preview/launch; primary counted once) ---
            var objectsWithComp = WorldActions_Utils.GetWorldObjectsWithCompByFaction();
            float attAgg = traveler.travelerStrength;

            if (attackerFaction != null)
                AtTurretUtility.DiscoverOwnedAtsForAttacker(target, attackerFaction);

            var defSnap = Raid_MathSnapshot.BuildDefenders(
                target, attacker, attackerFaction, objectsWithComp, manager, seth, arrivingRaider: traveler);
            float defAgg = defSnap.Total;

            // GotBurned: surprise stronger than fogged assess — caution only, do not Discover neighbors.
            if (traveler.intelAssessedDefTotal >= 0f)
            {
                float burnTrigger = seth?.settlementIntelBurnTriggerRatio
                    ?? WorldDominationSettings.DefSettlementIntelBurnTriggerRatio;
                if (defAgg > traveler.intelAssessedDefTotal * burnTrigger)
                    WorldComponent_SettlementIntel.Get()?.StampGotBurned(attackerFaction, target);
            }

            List<WorldObject> fullDefList = new List<WorldObject> { target };
            foreach (var a in defSnap.allies) fullDefList.Add(a.obj);

            float ratio = attAgg / (defAgg > 0 ? defAgg : 1f);
            RaidResolvedOutcome resolved = RaidCasualtyModel.Resolve(ratio, seth, null, attackerFaction, target?.Faction);
            bool won = resolved.attackerWon;
            float winChance = resolved.winChance;
            float attLossPct = resolved.attLossPct;
            float defLossPct = resolved.defLossPct;
            BattleMarginTier attSeverity = resolved.attSeverity;
            BattleMarginTier defCoalitionSeverity = resolved.defCoalitionSeverity;

            // Capture "before" with the SAME metric as "after" (total local defense power / RR traveler strength).
            var defStrengthsBefore = new Dictionary<WorldObject, float>();
            foreach (var wo in fullDefList)
                defStrengthsBefore[wo] = RapidResponseLateAssistUtility.StrengthForLog(wo);

            // Primary loses a fraction of its whole battlefield (unless conquered); allies risk only their committed detachment.
            ApplyDefenderLosses(defSnap, target, won, defLossPct, seth);
            RapidResponseLateAssistUtility.ConsumeAssisting(defSnap, defLossPct);

            WDVerbose.Msg($"RaidArrival(NPC) {attacker?.LabelCap}->{target.LabelCap}: att={attAgg:F0} def={defAgg:F0} (primary={defSnap.primary.totalLocalDefense:F0}, allies={defSnap.allies.Count}) ratio={ratio:F2} win={winChance:P0} -> {(won ? "WON" : "LOST")} attSev={attSeverity} defCoal={defCoalitionSeverity} attLoss={attLossPct:P0} defLoss={defLossPct:P0}");

            // --- SURGICAL: APPLY DEFENSE COOLDOWN (Triggered Post-Arrival) ---
            if (!won && targetComp != null)
            {
                targetComp.defenseCooldownTick = Find.TickManager.TicksGame + CompViralSpread.CooldownTicksFromDays(seth.cooldownBeingRaidedDays);
            }

            HandleNotifications(target, attacker, won, attackerFaction);

            float survivalPct = 1.0f - attLossPct;
            List<string> finalAttDetails = BuildFinalAttDetails(traveler.raidAttackerList, traveler.raidAttackerDetails, survivalPct);
            List<string> finalDefDetails = BuildFinalDefDetails(fullDefList, defStrengthsBefore, won, target);
            List<RaidForceLogRow> finalAttForceRows = RaidForceLogRow.CloneList(traveler.raidAttackerForceRows);
            List<RaidForceLogRow> finalDefForceRows = RaidForceRow.BuildResolutionDefenderLogRows(fullDefList, defStrengthsBefore, won, target);

            WorldObject victoryOrigin = TravelerEndpointUtility.IsLiveEndpoint(traveler.originObject) ? traveler.originObject : null;

            if (won)
            {
                RefundStrength(traveler, survivalPct);
                traveler.suppressDestroyedWorldFx = true;
                if (traveler.raidOrderOutcome == RaidOrderOutcome.AllyClaimsTarget)
                {
                    return ResolveVictory(target, victoryOrigin, manager, traveler.initialStrength, defAgg, ratio, winChance, finalAttDetails, finalDefDetails, attLossPct, defLossPct, efficiency, traveler.contributionFactors, traveler.CachedLaunchTotalTravelTicks, attackerFaction, attSeverity, defCoalitionSeverity, finalAttForceRows, finalDefForceRows, traveler);
                }
                else if (traveler.raidOrderOutcome == RaidOrderOutcome.AllyAwardsToPlayer)
                {
                    ResolveVictoryAwardedToPlayer(target, traveler, manager, defAgg, ratio, winChance, finalAttDetails, finalDefDetails, attLossPct, defLossPct, efficiency, attSeverity, defCoalitionSeverity, finalAttForceRows, finalDefForceRows);
                    return false;
                }
                else if ((victoryOrigin?.Faction != null && victoryOrigin.Faction.IsPlayer) || (attackerFaction != null && attackerFaction.IsPlayer))
                {
                    ResolveVictoryWithPlayerConquestChoices(target, traveler, manager, defAgg, ratio, winChance, finalAttDetails, finalDefDetails, attLossPct, defLossPct, efficiency, attSeverity, defCoalitionSeverity, finalAttForceRows, finalDefForceRows);
                    return false;
                }
                else
                {
                    return ResolveVictory(target, victoryOrigin, manager, traveler.initialStrength, defAgg, ratio, winChance, finalAttDetails, finalDefDetails, attLossPct, defLossPct, efficiency, traveler.contributionFactors, traveler.CachedLaunchTotalTravelTicks, attackerFaction, attSeverity, defCoalitionSeverity, finalAttForceRows, finalDefForceRows, traveler);
                }
            }
            else
            {
                RefundStrength(traveler, 1.0f - attLossPct);
                ApplyLossesAndLog(attacker, target, traveler.raidAttackerList, fullDefList, attLossPct, defLossPct, "TSA_WD_Log_Raid_Failed".Translate(), null, manager, traveler.initialStrength, defAgg, ratio, false, winChance, finalAttDetails, finalDefDetails, efficiency, traveler.contributionFactors, traveler.CachedLaunchTotalTravelTicks, attSeverity, defCoalitionSeverity, finalAttForceRows, finalDefForceRows);
                return false;
            }
        }

        public static void RefundStrength(WorldObject_Traveler traveler, float survivalMultiplier)
        {
            if (traveler == null || survivalMultiplier <= 0f || traveler.contributionFactors == null) return;
            float totalRefundPool = traveler.travelerStrength * survivalMultiplier;

            foreach (var entry in traveler.contributionFactors)
            {
                if (TravelerEndpointUtility.IsLiveEndpoint(entry.Key))
                {
                    var comp = entry.Key.GetComponent<CompViralSpread>();
                    if (comp != null)
                        comp.AddStrengthNoTierUpgrade(totalRefundPool * entry.Value);
                }
            }
        }

        private static void RefundStrength(WorldObject_Traveler traveler, float survivalMultiplier, float efficiency)
        {
            RefundStrength(traveler, survivalMultiplier);
        }

        public static void RefundAlliedRaidOrderGoodwill(WorldObject_Traveler traveler)
        {
            if (traveler == null || traveler.alliedRaidOrderGoodwillRefunded) return;
            if (traveler.raidOrderOutcome == RaidOrderOutcome.PlayerOutpostConquestMenu) return;
            int paid = traveler.alliedRaidOrderGoodwillPaid;
            if (paid <= 0) return;

            Faction ally = traveler.originObject?.Faction ?? traveler.Faction;
            Faction player = Faction.OfPlayerSilentFail;
            if (ally == null || player == null) return;

            GoodwillChangeNotifier.RefundAlliedRaidOrder(ally, traveler.targetObject, paid);
            traveler.alliedRaidOrderGoodwillRefunded = true;
        }

        private static void HandlePlayerOutpostRaidArrival(WorldObject_Traveler traveler, WorldComponent_SpreadManager manager)
        {
            if (traveler?.targetObject is WorldObject_WD_Outpost outpost
                && outpost.Faction == Faction.OfPlayer)
            {
                if (outpost.BlocksAutoRaidResolution())
                    return;

                // Always offer Choice while anything remains on-site or on concurrent maps / virtual strength.
                // Dialog holds traveler data; world object despawn is not a combat wipe.
                traveler.suppressDestroyedWorldFx = true;
                Find.WindowStack.Add(new Dialog_OutpostDefenseChoice(traveler, outpost, manager));
                return;
            }

            ResolvePlayerOutpostRaidArrival(traveler, manager);
        }

        /// <summary>
        /// Hostile ground columns that step onto a player mortar or rapid-response outpost tile are diverted
        /// to that fortress (choke-point defense), even when their original target was elsewhere.
        /// Covers raids plus Vanguard (<see cref="TravelerMission.MassRelocation"/>), Invasion/desperation
        /// rally columns (<see cref="TravelerMission.DesperationRally"/>), and Turtle migrants
        /// (<see cref="TravelerMission.TurtleConsolidate"/>). Drop-pod / gravship raids do not walk tiles
        /// and are not intercepted here. Invasion attack marches already use <see cref="TravelerMission.Raid"/>.
        /// Returns true when the traveler was stopped / consumed for this hop.
        /// </summary>
        /// <summary>
        /// Hostile ground columns that step onto a player trench tile open Choice for that trench owner
        /// (Let them pass once per owner / Fight / Auto for outposts). Traveler stays parked until
        /// Let them pass resumes or Fight/Auto despawn it (same destroy contract as normal outpost manual defense).
        /// </summary>
        public static bool TryInterceptRaidAtTrench(WorldObject_Traveler traveler)
        {
            if (traveler == null || traveler.Destroyed) return false;
            if (!WorldComponent_WdTrenches.FeatureEnabled) return false;
            if (!IsFortressChokeEligibleMission(traveler.mission)) return false;

            Faction player = Faction.OfPlayerSilentFail;
            if (player == null || traveler.Faction == null) return false;
            if (!WorldActions_Utils.SafeHostileTo(traveler.Faction, player)) return false;

            int tileId = traveler.Tile.tileId;
            if (!WorldComponent_WdTrenches.HasTrenchAt(tileId)) return false;
            if (!WorldComponent_WdTrenches.TryGetOwnerAt(tileId, out WorldObject owner) || owner == null || owner.Destroyed)
                return false;
            // Hub arrival stays normal outpost/colony defense; trench Choice is for arm tiles only.
            if (owner.Tile.tileId == tileId) return false;
            // Disconnected / orphan arms must not open Choice (prune should have removed them).
            if (!WorldComponent_WdTrenches.IsConnectedToOwnerHubStatic(tileId, owner))
                return false;

            if (WdTrenchInterceptUtility.HasResolvedOwner(traveler, owner))
                return false;
            if (WdTrenchInterceptUtility.OwnerBusy(owner))
                return false;

            traveler.pather?.StopDead();
            var manager = Find.World?.GetComponent<WorldComponent_SpreadManager>();

            if (owner is WorldObject_WD_Outpost outpost && outpost.Faction == Faction.OfPlayer)
            {
                Find.WindowStack.Add(new Dialog_OutpostDefenseChoice(traveler, outpost, manager, isSkirmishFollowUp: false, isTrenchIntercept: true));
                return true;
            }

            if (owner is Settlement colony
                && colony.Faction == Faction.OfPlayer
                && !colony.Destroyed)
            {
                Find.WindowStack.Add(new Dialog_ColonyTrenchDefenseChoice(traveler, colony, manager));
                return true;
            }

            return false;
        }

        public static bool TryInterceptRaidAtFortressOutpost(WorldObject_Traveler traveler)
        {
            if (traveler == null || traveler.Destroyed) return false;
            if (!IsFortressChokeEligibleMission(traveler.mission)) return false;

            Faction player = Faction.OfPlayerSilentFail;
            if (player == null || traveler.Faction == null) return false;
            if (!WorldActions_Utils.SafeHostileTo(traveler.Faction, player)) return false;

            WorldObject_WD_Outpost fortress = FindPlayerFortressOutpostAt(traveler.Tile.tileId);
            if (fortress == null || fortress.Destroyed) return false;

            // Intended destination is already this outpost: normal arrival resolves it.
            if (ReferenceEquals(traveler.targetObject, fortress))
                return false;

            // Already fighting here: do not consume a second caravan into a stuck/destroyed state.
            if (fortress.BlocksAutoRaidResolution())
                return false;

            WorldObject previousTarget = traveler.targetObject;
            traveler.pather?.StopDead();
            traveler.targetObject = fortress;

            var manager = Find.World?.GetComponent<WorldComponent_SpreadManager>();
            try
            {
                string prevLabel = previousTarget?.LabelCap ?? "?";
                WDVerbose.Msg($"Raid choke intercept: {traveler.LabelCap} diverted from {prevLabel} to fortress {fortress.LabelCap} tile={fortress.Tile.tileId} mission={traveler.mission}");
                manager?.AddLog(new SpreadLogEntry(
                    "TSA_WD_Log_Raid_ChokeIntercept".Translate(traveler.LabelCap, fortress.LabelCap, prevLabel),
                    traveler, fortress) { category = SpreadLogCategory.Raid });

                HandlePlayerOutpostRaidArrival(traveler, manager);
            }
            finally
            {
                // Never leave StopDead + live traveler if arrival/dialog path threw or skipped Destroy.
                if (traveler != null && !traveler.Destroyed)
                {
                    NpcRaidKillGoodwillUtility.TryRewardPlayerForKillingTraveler(traveler, playerAttributed: true);
                    traveler.Destroy();
                }
            }

            return true;
        }

        /// <summary>
        /// Hostile ground columns that step onto the player colony tile are diverted into a colony map raid,
        /// even when their original target was elsewhere. Same mission filter as
        /// <see cref="TryInterceptRaidAtFortressOutpost"/>. Skip when the colony map is unloaded (do not consume).
        /// Returns true when the traveler was stopped / consumed for this hop.
        /// </summary>
        public static bool TryInterceptRaidAtPlayerColony(WorldObject_Traveler traveler)
        {
            if (traveler == null || traveler.Destroyed) return false;
            if (!IsFortressChokeEligibleMission(traveler.mission)) return false;

            Faction player = Faction.OfPlayerSilentFail;
            if (player == null || traveler.Faction == null) return false;
            if (!WorldActions_Utils.SafeHostileTo(traveler.Faction, player)) return false;

            Settlement colony = FindPlayerColonyAt(traveler.Tile.tileId);
            if (colony == null || colony.Destroyed) return false;

            // Intended destination is already this colony: normal arrival resolves it.
            if (ReferenceEquals(traveler.targetObject, colony))
                return false;

            // Unloaded map: HandleRaidOnPlayer would no-op after applying cooldown. Let the traveler continue.
            if (colony.Map == null)
                return false;

            WorldObject previousTarget = traveler.targetObject;
            traveler.pather?.StopDead();
            traveler.targetObject = colony;
            traveler.suppressDestroyedWorldFx = true;

            var manager = Find.World?.GetComponent<WorldComponent_SpreadManager>();
            try
            {
                string prevLabel = previousTarget?.LabelCap ?? "?";
                WDVerbose.Msg($"Raid colony choke: {traveler.LabelCap} diverted from {prevLabel} to colony {colony.LabelCap} tile={colony.Tile.tileId} mission={traveler.mission}");
                manager?.AddLog(new SpreadLogEntry(
                    "TSA_WD_Log_Raid_ChokeInterceptColony".Translate(traveler.LabelCap, colony.LabelCap, prevLabel),
                    traveler, colony) { category = SpreadLogCategory.Raid });

                WorldObject attacker = TravelerEndpointUtility.GetRaidAttackerContext(traveler);
                if (attacker is Settlement attSettlement)
                {
                    Raid_OnPlayerColony.HandleRaidOnPlayer(
                        attSettlement,
                        colony,
                        traveler.raidAttackerList,
                        traveler.travelerStrength,
                        traveler.raidAttackerDetails,
                        manager,
                        traveler);
                }
                else
                {
                    // Vanguard / Turtle / pack-up / desperation columns have no live origin settlement.
                    Raid_OnPlayerColony.HandleRaidOnPlayerFromPackUp(
                        colony,
                        traveler.travelerStrength,
                        manager,
                        traveler);
                }
            }
            finally
            {
                if (traveler != null && !traveler.Destroyed)
                {
                    NpcRaidKillGoodwillUtility.TryRewardPlayerForKillingTraveler(traveler, playerAttributed: true);
                    traveler.Destroy();
                }
            }

            return true;
        }

        /// <summary>
        /// Hostile ground columns that step onto a player Camp tile fight on the existing camp map
        /// (caravan-clash bookkeeping: resume on player loss). Busy / empty camps: pass through.
        /// Same mission filter as <see cref="TryInterceptRaidAtFortressOutpost"/>.
        /// Returns true when the traveler was stopped / consumed for this hop.
        /// </summary>
        public static bool TryInterceptRaidAtPlayerCamp(WorldObject_Traveler traveler)
        {
            if (traveler == null || traveler.Destroyed) return false;
            if (!IsFortressChokeEligibleMission(traveler.mission)) return false;

            Faction player = Faction.OfPlayerSilentFail;
            if (player == null || traveler.Faction == null) return false;
            if (!WorldActions_Utils.SafeHostileTo(traveler.Faction, player)) return false;

            MapParent camp = FindPlayerCampAt(traveler.Tile.tileId);
            if (camp == null || camp.Destroyed) return false;

            if (WD_MapComponent_CaravanClash.TileHasBusyCampClash(traveler.Tile))
                return false;

            Map map = camp.Map;
            if (map == null)
            {
                // Need the map to verify living pawns before consuming; generate onto the Camp parent.
                map = GetOrGenerateMapUtility.GetOrGenerateMap(camp.Tile, Find.World.info.initialMapSize, camp.def);
            }
            if (map == null) return false;
            if (!WD_CaravanClashUtility.CampMapHasLivingPlayerPawn(map))
                return false;

            WorldObject previousTarget = traveler.targetObject;
            traveler.pather?.StopDead();
            traveler.suppressDestroyedWorldFx = true;

            var manager = Find.World?.GetComponent<WorldComponent_SpreadManager>();
            string prevLabel = previousTarget?.LabelCap ?? "?";
            WDVerbose.Msg($"Raid camp choke: {traveler.LabelCap} diverted from {prevLabel} to camp {camp.LabelCap} tile={camp.Tile.tileId} mission={traveler.mission}");
            manager?.AddLog(new SpreadLogEntry(
                "TSA_WD_Log_Raid_ChokeInterceptCamp".Translate(traveler.LabelCap, camp.LabelCap, prevLabel),
                traveler, camp) { category = SpreadLogCategory.Raid });

            WD_CaravanClashUtility.StartCampClashEncounter(camp, traveler);
            return true;
        }

        /// <summary>Ground missions that trigger mortar/RR fortress, player-colony, and player-camp walk-over defense.</summary>
        public static bool IsFortressChokeEligibleMission(TravelerMission mission)
        {
            switch (mission)
            {
                case TravelerMission.Raid:
                case TravelerMission.MassRelocation:
                case TravelerMission.DesperationRally:
                case TravelerMission.TurtleConsolidate:
                    return true;
                default:
                    return false;
            }
        }

        private static MapParent FindPlayerCampAt(int tileId)
        {
            if (tileId < 0 || Find.WorldObjects == null) return null;
            foreach (WorldObject wo in Find.WorldObjects.ObjectsAt(tileId))
            {
                if (wo == null || wo.Destroyed) continue;
                if (!Outpost_EstablishmentRequirements.IsActiveCamp(wo)) continue;
                if (wo.Faction == null || !wo.Faction.IsPlayer) continue;
                if (wo is MapParent mp)
                    return mp;
            }
            return null;
        }

        private static WorldObject_WD_Outpost FindPlayerFortressOutpostAt(int tileId)
        {
            if (tileId < 0 || Find.WorldObjects == null) return null;

            WorldObject_WD_Outpost best = null;
            foreach (WorldObject wo in Find.WorldObjects.ObjectsAt(tileId))
            {
                if (wo is not WorldObject_WD_Outpost op || op.Destroyed) continue;
                if (op.Faction == null || !op.Faction.IsPlayer) continue;
                if (!op.IsMortarOutpost && !op.IsRapidResponseOutpost) continue;

                if (op.BlocksAutoRaidResolution())
                    return op;

                if (best == null || (op.HasLivingManualDefensePawns() && !best.HasLivingManualDefensePawns()))
                    best = op;
            }
            return best;
        }

        /// <summary>Player colony Settlement on this tile (not a WD outpost). Prefers <see cref="InfluenceUtils.GetPlayerColony"/>.</summary>
        private static Settlement FindPlayerColonyAt(int tileId)
        {
            if (tileId < 0) return null;

            Settlement primary = InfluenceUtils.GetPlayerColony();
            if (primary != null && !primary.Destroyed && primary.Tile.tileId == tileId)
                return primary;

            if (Find.WorldObjects == null) return null;
            foreach (WorldObject wo in Find.WorldObjects.ObjectsAt(tileId))
            {
                if (wo is not Settlement s || s.Destroyed) continue;
                if (s.Faction == null || !s.Faction.IsPlayer) continue;
                return s;
            }
            return null;
        }

        public static void ResolvePlayerOutpostRaidArrival(
            WorldObject_Traveler traveler,
            WorldComponent_SpreadManager manager,
            bool? forcedAttackerWon = null,
            bool suppressOutpostLetter = false,
            bool allowSkirmishRetry = true,
            HashSet<WorldObject> skipAllyVirtualLoss = null,
            bool preservePlayerOutpostDespiteAttackerWin = false,
            bool trenchDefenseLetter = false)
        {
            var seth = WorldDominationMod.settings;
            WorldObject attacker = TravelerEndpointUtility.GetRaidAttackerContext(traveler);
            Faction attackerFaction = TravelerEndpointUtility.GetRaidAttackerFaction(traveler);
            WorldObject target = traveler.targetObject;
            float efficiency = (traveler.initialStrength > 0) ? (traveler.travelerStrength / traveler.initialStrength) : 1.0f;

            if (!TravelerEndpointUtility.IsLiveEndpoint(target) || target.Faction == attackerFaction)
            {
                string abortKey = !TravelerEndpointUtility.IsLiveEndpoint(target) ? "TSA_WD_Log_Raid_Aborted_TargetNull" :
                    "TSA_WD_Log_Raid_Aborted_SameFaction";
                var abortEntry = new SpreadLogEntry(abortKey.Translate(), attacker, target);
                abortEntry.isRaid = true;
                abortEntry.isAttempt = true;
                abortEntry.isAborted = true;
                abortEntry.attStr = traveler.initialStrength;
                abortEntry.efficiencyFactor = efficiency;
                abortEntry.defStr = 0f;
                manager?.AddLog(abortEntry);
                RefundStrength(traveler, 1.0f);
                RefundAlliedRaidOrderGoodwill(traveler);
                if (target is WorldObject_WD_Outpost abortOutpost)
                    abortOutpost.ClearPendingSkirmishDefense();
                traveler.suppressDestroyedWorldFx = true;
                return;
            }

            if (TryAbortIfNoLongerHostile(traveler, attacker, target, manager))
            {
                if (target is WorldObject_WD_Outpost hostileAbortOutpost)
                    hostileAbortOutpost.ClearPendingSkirmishDefense();
                return;
            }

            // Shared snapshot: same defender discovery + totals as preview/launch/NPC arrival; primary counted once.
            var objectsWithComp = WorldActions_Utils.GetWorldObjectsWithCompByFaction();
            var targetComp = target.GetComponent<CompViralSpread>();
            float effectiveAttAgg = traveler.travelerStrength;

            if (attackerFaction != null)
                AtTurretUtility.DiscoverOwnedAtsForAttacker(target, attackerFaction);

            var defSnap = Raid_MathSnapshot.BuildDefenders(
                target, attacker, attackerFaction, objectsWithComp, manager, seth, arrivingRaider: traveler);
            float finalDefAgg = defSnap.Total;

            var fullDefListLocal = new List<WorldObject> { target };
            foreach (var a in defSnap.allies) fullDefListLocal.Add(a.obj);

            float ratio = effectiveAttAgg / (finalDefAgg > 0 ? finalDefAgg : 1f);
            RaidResolvedOutcome resolved = forcedAttackerWon.HasValue
                ? RaidCasualtyModel.Resolve(ratio, seth, forcedAttackerWon, attackerFaction, target?.Faction)
                : RaidCasualtyModel.Resolve(ratio, seth, null, attackerFaction, target?.Faction);
            bool won = resolved.attackerWon;
            float winChance = resolved.winChance;
            float attLossPct = resolved.attLossPct;
            float defLossPct = resolved.defLossPct;
            BattleMarginTier attSeverity = resolved.attSeverity;
            BattleMarginTier defCoalitionSeverity = resolved.defCoalitionSeverity;

            // Soft second chance for simulated auto-resolve only (not map-forced outcomes).
            if (won
                && allowSkirmishRetry
                && !forcedAttackerWon.HasValue
                && target is WorldObject_WD_Outpost skirmishOutpost
                && skirmishOutpost.Faction == Faction.OfPlayer
                && skirmishOutpost.HasOnSiteLivingManualDefensePawns())
            {
                WDVerbose.Msg($"RaidArrival(Outpost) skirmish follow-up at {skirmishOutpost.LabelCap}: att={effectiveAttAgg:F0} def={finalDefAgg:F0} ratio={ratio:F2} winChance={winChance:P0}");
                traveler.suppressDestroyedWorldFx = true;
                traveler.ApplyExternalStrength(traveler.travelerStrength * (1f - attLossPct));
                if (traveler.travelerStrength <= 0.01f)
                {
                    traveler.Destroy();
                    return;
                }
                WD_OutpostDefenseSkirmishUtility.BeginSkirmishFollowUp(traveler, skirmishOutpost, manager);
                return;
            }

            if (target is WorldObject_WD_Outpost resolvedOutpost)
                resolvedOutpost.ClearPendingSkirmishDefense();

            // Capture "before" with the SAME metric as "after" (total local defense / RR traveler strength), BEFORE applying losses.
            var defStrengthsBefore = new Dictionary<WorldObject, float>();
            foreach (var wo in fullDefListLocal)
                defStrengthsBefore[wo] = RapidResponseLateAssistUtility.StrengthForLog(wo);

            // Primary loses a fraction of its whole battlefield (unless conquered); allies risk only their committed detachment.
            // Manual map fights that borrowed real support pawns skip virtual ally loss for those donors.
            ApplyDefenderLosses(defSnap, target, won, defLossPct, seth, skipAllyVirtualLoss);
            RapidResponseLateAssistUtility.ConsumeAssisting(defSnap, defLossPct);

            if (!won && targetComp != null)
            {
                targetComp.defenseCooldownTick = Find.TickManager.TicksGame + CompViralSpread.CooldownTicksFromDays(CompViralSpread.GetDefenseCooldownDaysFor(target));
            }

            WDVerbose.Msg($"RaidArrival(Outpost) {attacker?.LabelCap}->{target.LabelCap}: att={effectiveAttAgg:F0} def={finalDefAgg:F0} (primary={defSnap.primary.totalLocalDefense:F0}, allies={defSnap.allies.Count}) ratio={ratio:F2} win={winChance:P0} -> {(won ? "WON" : "LOST")} attSev={attSeverity} defCoal={defCoalitionSeverity} attLoss={attLossPct:P0} defLoss={defLossPct:P0}");

            float survivalPct = 1.0f - attLossPct;
            List<string> finalAttDetails = BuildFinalAttDetails(traveler.raidAttackerList, traveler.raidAttackerDetails, survivalPct);
            List<string> finalDefDetails = BuildFinalDefDetails(fullDefListLocal, defStrengthsBefore, won, target);
            List<RaidForceLogRow> finalAttForceRows = RaidForceLogRow.CloneList(traveler.raidAttackerForceRows);
            List<RaidForceLogRow> finalDefForceRows = RaidForceRow.BuildResolutionDefenderLogRows(fullDefListLocal, defStrengthsBefore, won, target);

            WorldObject victoryOrigin = TravelerEndpointUtility.IsLiveEndpoint(traveler.originObject) ? traveler.originObject : null;

            if (won)
            {
                if (!suppressOutpostLetter)
                    HandleNotifications(target, attacker, won, attackerFaction, captivesTaken: 0, trenchDefenseLetter: trenchDefenseLetter);

                int tile = target.Tile;
                string originalName = (target is Settlement s) ? (s.Name ?? s.LabelCap) : target.LabelCap;
                Faction targetFaction = target.Faction;
                bool targetWasPlayerOwned = targetFaction != null && targetFaction.IsPlayer;
                SettlementTier tier = targetComp?.tier ?? SettlementTier.T1;

                RefundStrength(traveler, survivalPct);
                traveler.suppressDestroyedWorldFx = true;
                if (traveler.raidOrderOutcome == RaidOrderOutcome.AllyClaimsTarget)
                {
                    ResolveVictory(target, victoryOrigin, manager, traveler.initialStrength, finalDefAgg, ratio, winChance, finalAttDetails, finalDefDetails, attLossPct, defLossPct, efficiency, traveler.contributionFactors, traveler.CachedLaunchTotalTravelTicks, attackerFaction, attSeverity, defCoalitionSeverity, finalAttForceRows, finalDefForceRows);
                }
                else if (preservePlayerOutpostDespiteAttackerWin
                    && targetWasPlayerOwned
                    && target is WorldObject_WD_Outpost preservedOutpost
                    && !preservedOutpost.Destroyed)
                {
                    // Concurrent trench/hub maps still live: virtual losses only; resume column toward hub.
                    ApplyLossesAndLog(attacker, target, traveler.raidAttackerList, null, attLossPct, defLossPct,
                        "TSA_WD_Log_Raid_Successful".Translate(originalName), originalName, manager,
                        traveler.initialStrength, finalDefAgg, ratio, true, winChance, finalAttDetails, finalDefDetails,
                        efficiency, traveler.contributionFactors, traveler.CachedLaunchTotalTravelTicks,
                        attSeverity, defCoalitionSeverity, finalAttForceRows, finalDefForceRows);
                    if (!traveler.Spawned && Find.WorldObjects != null)
                    {
                        if (!traveler.Tile.Valid)
                            traveler.Tile = preservedOutpost.Tile;
                        Find.WorldObjects.Add(traveler);
                    }
                    WdTrenchInterceptUtility.MarkResolved(traveler, preservedOutpost);
                    if (traveler.pather != null)
                        traveler.pather.StartPath(preservedOutpost.Tile);
                    Messages.Message(
                        "TSA_WD_OutpostDefense_TrenchLossResumed".Translate(preservedOutpost.LabelCap, traveler.LabelCap),
                        traveler,
                        MessageTypeDefOf.NeutralEvent);
                    return;
                }
                else
                {
                    if (targetWasPlayerOwned && target is WorldObject_WD_Outpost playerOutpost
                        && (attSeverity == BattleMarginTier.Close || attSeverity == BattleMarginTier.Normal))
                    {
                        playerOutpost.SpawnRetreatCaravan(1f - defLossPct);
                    }

                    ApplyLossesAndLog(attacker, target, traveler.raidAttackerList, null, attLossPct, defLossPct, "TSA_WD_Log_Raid_Successful".Translate(originalName), originalName, manager, traveler.initialStrength, finalDefAgg, ratio, true, winChance, finalAttDetails, finalDefDetails, efficiency, traveler.contributionFactors, traveler.CachedLaunchTotalTravelTicks, attSeverity, defCoalitionSeverity, finalAttForceRows, finalDefForceRows);

                    NotifyCommonEnemyQuestBeforeDestroy(target);
                    if (target is Settlement lostNpcOutpostPath && lostNpcOutpostPath.Faction != null && !lostNpcOutpostPath.Faction.IsPlayer)
                        WorldActions_DesperationRaid.NotifyNpcSettlementLost(lostNpcOutpostPath, attackerFaction);
                    List<Faction> priorRuinKnowers = new List<Faction>(8);
                    WorldObject_WdSettlementRuin.CapturePriorKnowers(target, priorRuinKnowers);
                    if (targetWasPlayerOwned && target is WorldObject_WD_Outpost dyingOutpost)
                        WD_MapComponent_OutpostDefense.EvacuateSurvivorsToCaravanBeforeOwnerDestroy(dyingOutpost);
                    target.Destroy();
                    if (targetWasPlayerOwned)
                    {
                        SettlementTier outcomeTier = tier;
                        if (traveler.isDesperationRaid)
                            outcomeTier = WorldActions_DesperationRaid.TierFromHostStrength(traveler.initialStrength * (1f - attLossPct));
                        ApplyNpcRaidVictoryTileOutcome(tile, originalName, outcomeTier, attackerFaction, traveler.initialStrength, attLossPct, traveler.contributionFactors, targetFaction, priorRuinKnowers);
                        if (traveler.isDesperationRaid)
                        {
                            Settlement founded = Find.WorldObjects.SettlementAt(tile);
                            WorldActions_DesperationRaid.OnDesperationVictory(traveler, tile, founded);
                        }
                    }
                    else if (traveler.raidOrderOutcome == RaidOrderOutcome.AllyAwardsToPlayer)
                    {
                        ConquestOpportunityUtility.RegisterSimulatedConquest(tile, originalName, tier);
                        var allyAwardContext = new ConquestOpportunityContext(tile, originalName, -1, tier, targetFaction, -1);
                        Find.WindowStack.Add(new Dialog_OutpostSelection(tile, originalName, -1, tier, allyAwardContext));
                    }
                    else
                    {
                        ConquestOpportunityUtility.RegisterSimulatedConquestAndOpenMenu(tile, originalName, tier, targetFaction);
                    }
                }
            }
            else
            {
                RefundStrength(traveler, 1.0f - attLossPct);
                ApplyLossesAndLog(attacker, target, traveler.raidAttackerList, null, attLossPct, defLossPct, "TSA_WD_Log_Raid_Failed".Translate(), null, manager, traveler.initialStrength, finalDefAgg, ratio, false, winChance, finalAttDetails, finalDefDetails, efficiency, traveler.contributionFactors, traveler.CachedLaunchTotalTravelTicks, attSeverity, defCoalitionSeverity, finalAttForceRows, finalDefForceRows);

                int captivesTaken = 0;
                // Auto-resolve defender win: virtual captives (manual map path harvests before wipe instead).
                if (!forcedAttackerWon.HasValue
                    && target is WorldObject_WD_Outpost defendedOutpost
                    && defendedOutpost.Faction == Faction.OfPlayer
                    && !defendedOutpost.Destroyed)
                {
                    captivesTaken = OutpostPrisonerUtility.GenerateVirtualCaptivesAfterDefense(
                        defendedOutpost,
                        attackerFaction,
                        traveler.initialStrength,
                        attLossPct);
                }

                if (!suppressOutpostLetter)
                    HandleNotifications(target, attacker, won, attackerFaction, captivesTaken, trenchDefenseLetter: trenchDefenseLetter);
            }
        }

        private static List<string> BuildFinalAttDetails(List<WorldObject> attList, List<string> attDetails, float survivalPct)
        {
            List<string> list = new List<string>();
            if (attList == null) return list;
            char delim = Raid_ReinforcementLogic.DetailTooltipDelimiter;
            for (int i = 0; i < attList.Count; i++)
            {
                string baseInfo = (attDetails != null && i < attDetails.Count) ? attDetails[i] : (attList[i]?.LabelCap ?? "Unknown");
                string survivedSuffix = " (Survived: " + (survivalPct * 100f).ToString("F0") + "%)";
                if (baseInfo.IndexOf(delim) >= 0)
                {
                    int idx = baseInfo.IndexOf(delim);
                    list.Add(baseInfo.Substring(0, idx) + survivedSuffix + delim + baseInfo.Substring(idx + 1));
                }
                else
                    list.Add(baseInfo + survivedSuffix);
            }
            return list;
        }

        /// <summary>
        /// Applies defender losses consistently for all simulated raids: the primary target loses a fraction of its whole
        /// battlefield (offensive + defensive) unless it was conquered (won == true, handled by the caller's destroy/replace),
        /// while each ally only loses the detachment it committed (<c>defLossPct * committed</c>) instead of a fraction of its
        /// entire garrison.
        /// </summary>
        private static void ApplyDefenderLosses(
            RaidDefenderSnapshot defSnap,
            WorldObject target,
            bool won,
            float defLossPct,
            WorldDominationSettings seth,
            HashSet<WorldObject> skipAllyVirtualLoss = null)
        {
            if (defSnap == null) return;
            if (!won)
                target?.GetComponent<CompViralSpread>()?.ReduceStrength(defLossPct, true);
            foreach (var a in defSnap.allies)
            {
                if (a.obj == null) continue;
                // RR traveler strength is consumed via RapidResponseLateAssistUtility after this method.
                if (RapidResponseLateAssistUtility.IsRapidResponseAllyEntry(a))
                    continue;
                if (skipAllyVirtualLoss != null && skipAllyVirtualLoss.Contains(a.obj))
                    continue;
                a.obj.GetComponent<CompViralSpread>()?.ReduceOffensiveByAmount(defLossPct * a.committed, true);
            }
        }

        /// <summary>Before/after rows for the final raid log. Both sides use the SAME metric (total local defense power) so deltas are honest; a conquered target reports 0 after.</summary>
        private static List<string> BuildFinalDefDetails(List<WorldObject> fullDefList, Dictionary<WorldObject, float> before, bool won, WorldObject target)
        {
            List<string> list = new List<string>();
            char delim = Raid_ReinforcementLogic.DetailTooltipDelimiter;
            for (int i = 0; i < fullDefList.Count; i++)
            {
                var wo = fullDefList[i];
                float b = before.ContainsKey(wo) ? before[wo] : 0f;
                float a = (won && wo == target)
                    ? 0f
                    : RapidResponseLateAssistUtility.StrengthForLog(wo);
                string display = $"{wo.LabelCap}: {b:F0} -> {a:F0}";
                string tip = "TSA_WD_OfCurrentStrength".Translate(b.ToString("F0")) + " → " + "TSA_WD_StrengthAfter".Translate(a.ToString("F0"));
                list.Add(display + delim + tip);
            }
            return list;
        }

        private static void ResolveVictoryWithPlayerConquestChoices(WorldObject target, WorldObject_Traveler traveler, WorldComponent_SpreadManager manager, float defAgg, float ratio, float winChance, List<string> attDet, List<string> defDet, float attLoss, float defLoss, float efficiency, BattleMarginTier attSeverity = BattleMarginTier.Normal, BattleMarginTier defCoalitionSeverity = BattleMarginTier.Normal, List<RaidForceLogRow> attForceRows = null, List<RaidForceLogRow> defForceRows = null)
        {
            int tile = target.Tile;
            string originalName = (target is Settlement sOld) ? (sOld.Name ?? sOld.LabelCap) : target.LabelCap;
            Faction targetFaction = target.Faction;
            SettlementTier tier = target.GetComponent<CompViralSpread>()?.tier ?? SettlementTier.T1;
            WorldObject attacker = TravelerEndpointUtility.GetRaidAttackerContext(traveler);

            ApplyLossesAndLog(attacker, target, traveler.raidAttackerList, null!, attLoss, defLoss, "TSA_WD_Log_Raid_Successful".Translate(originalName), originalName, manager, traveler.initialStrength, defAgg, ratio, true, winChance, attDet, defDet, efficiency, traveler.contributionFactors, traveler.CachedLaunchTotalTravelTicks, attSeverity, defCoalitionSeverity, attForceRows, defForceRows);

            NotifyCommonEnemyQuestBeforeDestroy(target);
            if (target is Settlement lostNpc && lostNpc.Faction != null && !lostNpc.Faction.IsPlayer)
                WorldActions_DesperationRaid.NotifyNpcSettlementLost(lostNpc, Faction.OfPlayer);
            target.Destroy();
            ConquestOpportunityUtility.RegisterSimulatedConquestAndOpenMenu(tile, originalName, tier, targetFaction);
        }

        private static void ResolveVictoryAwardedToPlayer(WorldObject target, WorldObject_Traveler traveler, WorldComponent_SpreadManager manager, float defAgg, float ratio, float winChance, List<string> attDet, List<string> defDet, float attLoss, float defLoss, float efficiency, BattleMarginTier attSeverity = BattleMarginTier.Normal, BattleMarginTier defCoalitionSeverity = BattleMarginTier.Normal, List<RaidForceLogRow> attForceRows = null, List<RaidForceLogRow> defForceRows = null)
        {
            int tile = target.Tile;
            string originalName = (target is Settlement sOld) ? (sOld.Name ?? sOld.LabelCap) : target.LabelCap;
            Faction targetFaction = target.Faction;
            SettlementTier tier = target.GetComponent<CompViralSpread>()?.tier ?? SettlementTier.T1;
            WorldObject attacker = TravelerEndpointUtility.GetRaidAttackerContext(traveler);

            ApplyLossesAndLog(attacker, target, traveler.raidAttackerList, null!, attLoss, defLoss, "TSA_WD_Log_Raid_Successful".Translate(originalName), originalName, manager, traveler.initialStrength, defAgg, ratio, true, winChance, attDet, defDet, efficiency, traveler.contributionFactors, traveler.CachedLaunchTotalTravelTicks, attSeverity, defCoalitionSeverity, attForceRows, defForceRows);

            NotifyCommonEnemyQuestBeforeDestroy(target);
            if (target is Settlement lostNpc2 && lostNpc2.Faction != null && !lostNpc2.Faction.IsPlayer)
                WorldActions_DesperationRaid.NotifyNpcSettlementLost(lostNpc2, Faction.OfPlayer);
            target.Destroy();
            ConquestOpportunityUtility.RegisterSimulatedConquest(tile, originalName, tier);
            var allyAwardContext = new ConquestOpportunityContext(tile, originalName, -1, tier, targetFaction, -1);
            Find.WindowStack.Add(new Dialog_OutpostSelection(tile, originalName, -1, tier, allyAwardContext));
        }

        private static int CountNpcSurfaceSettlements()
        {
            int total = 0;
            var globalSettlements = Find.WorldObjects?.Settlements;
            if (globalSettlements == null) return 0;
            for (int i = 0; i < globalSettlements.Count; i++)
            {
                var gs = globalSettlements[i];
                if (gs.Faction != null && !gs.Faction.IsPlayer && !gs.Faction.def.hidden
                    && PlanetSurfaceWorldActions.IsPlanetSurfaceWorldObjectForWorldActions(gs))
                    total++;
            }
            return total;
        }

        private static void CreateConquerorSettlement(int tile, string name, SettlementTier tier, Faction attackerFaction, float attAgg, float attLoss, Dictionary<WorldObject, float> dna, Faction previousOwnerFaction = null, List<Faction> priorRuinKnowers = null)
        {
            var seth = WorldDominationMod.settings;
            int maxSettlements = seth?.maxSettlements ?? WorldDominationSettings.DefMaxSettlements;
            if (CountNpcSurfaceSettlements() >= maxSettlements)
            {
                WorldObject_WdSettlementRuin.Spawn(tile, name, attackerFaction, priorRuinKnowers);
                TryNotifySettlementRazed(tile, name, attackerFaction);
                return;
            }

            Settlement newS = (Settlement)WorldObjectMaker.MakeWorldObject(WorldObjectDefOf.Settlement);
            newS.SetFaction(attackerFaction);
            newS.Tile = tile;
            newS.Name = name;

            var nc = newS.GetComponent<CompViralSpread>();
            if (nc != null)
            {
                nc.tier = tier;
                nc.defenseCooldownTick = Find.TickManager.TicksGame + CompViralSpread.CooldownTicksFromDays(WorldDominationMod.settings.cooldownBeingRaidedDays);
                float tierMax = (tier == SettlementTier.T1) ? 500f :
                                (tier == SettlementTier.T2) ? 1000f :
                                (tier == SettlementTier.T3) ? 1600f : 2250f;
                float survivingStrength = attAgg * (1f - attLoss);
                float amountToStay = Mathf.Min(survivingStrength, tierMax);
                float tierMin = CompViralSpread.GetStrengthRange(tier).min;
                if (amountToStay < tierMin) amountToStay = tierMin;
                nc.strength = amountToStay;
                nc.defensiveStrength = nc.GetBaseDefensiveStrength();

                float overflow = survivingStrength - amountToStay;
                if (overflow > 1f && dna != null)
                {
                    foreach (var entry in dna)
                    {
                        if (TravelerEndpointUtility.IsLiveEndpoint(entry.Key))
                            entry.Key.GetComponent<CompViralSpread>()?.AddStrengthNoTierUpgrade(overflow * entry.Value);
                    }
                }
            }

            Find.WorldObjects.Add(newS);
            WorldComponent_SettlementIntel.Get()?.NotifySiteAppearedAfterInit(newS);
            Find.World?.GetComponent<Text_WorldTierOnSettlements>()?.NotifyTierLabelCacheDirty();

            var manager = Find.World?.GetComponent<WorldComponent_SpreadManager>();
            if (manager != null)
            {
                string factionName = attackerFaction?.Name ?? "?";
                manager.AddLog(new SpreadLogEntry(
                    "TSA_WD_Log_ConquestSettlementFounded".Translate(factionName, newS.LabelCap, tier.ToString()),
                    newS));
            }

            TryNotifySettlementCaptured(newS, attackerFaction, previousOwnerFaction);
        }

        /// <summary>After a successful NPC raid: roll raze chance (timed WD ruins) or spawn attacker settlement.</summary>
        private static void ApplyNpcRaidVictoryTileOutcome(int tile, string originalName, SettlementTier tier, Faction attackerFaction, float attAgg, float attLoss, Dictionary<WorldObject, float> dna, Faction previousOwnerFaction = null, List<Faction> priorRuinKnowers = null)
        {
            if (attackerFaction == null) return;
            var seth = WorldDominationMod.settings;
            float razeChance = Mathf.Clamp01(seth?.razeChance ?? WorldDominationSettings.DefRazeChance);
            if (Rand.Value < razeChance)
            {
                WorldObject_WdSettlementRuin.Spawn(tile, originalName, attackerFaction, priorRuinKnowers);
                TryNotifySettlementRazed(tile, originalName, attackerFaction);
                return;
            }
            CreateConquerorSettlement(tile, originalName, tier, attackerFaction, attAgg, attLoss, dna, previousOwnerFaction, priorRuinKnowers);
        }

        private static void TryNotifySettlementCaptured(Settlement settlement, Faction attackerFaction, Faction previousOwnerFaction)
        {
            if (settlement == null || settlement.Tile < 0) return;
            var seth = WorldDominationMod.settings;
            if (seth == null || !seth.notifyNpcConquestSettlement) return;
            if (!WD_NotifyProximity.IsWithinPlayerNotificationRadius(settlement.Tile)) return;
            string attackerName = attackerFaction?.Name ?? settlement.Faction?.Name ?? "Unknown";
            string settlementName = settlement.LabelCap;
            string previousName = previousOwnerFaction?.Name ?? "Unknown";
            Find.LetterStack.ReceiveLetter(
                "TSA_WD_Letter_SettlementCaptured_Label".Translate(),
                "TSA_WD_Letter_SettlementCaptured_Text".Translate(attackerName, settlementName, previousName),
                LetterDefOf.NeutralEvent,
                new GlobalTargetInfo(settlement));
        }

        private static void TryNotifySettlementRazed(int tile, string originalName, Faction attackerFaction)
        {
            if (tile < 0) return;
            var seth = WorldDominationMod.settings;
            if (seth == null || !seth.notifySettlementRazed) return;
            if (!WD_NotifyProximity.IsWithinPlayerNotificationRadius(tile)) return;
            string attackerName = attackerFaction?.Name ?? "Unknown";
            Find.LetterStack.ReceiveLetter(
                "TSA_WD_Letter_SettlementRazed_Label".Translate(),
                "TSA_WD_Letter_SettlementRazed_Text".Translate(originalName ?? "Settlement", attackerName),
                LetterDefOf.NeutralEvent,
                new GlobalTargetInfo(tile));
        }

        /// <summary>Returns true when Feature B marauding accepted a new target for <paramref name="continuationTraveler"/> after this conquest (caller must not destroy it).</summary>
        private static bool ResolveVictory(WorldObject target, WorldObject originObject, WorldComponent_SpreadManager manager, float attAgg, float defAgg, float ratio, float winChance, List<string> attDet, List<string> defDet, float attLoss, float defLoss, float efficiency, Dictionary<WorldObject, float> dna, float pathTravelTicks = -1f, Faction attackerFactionOverride = null, BattleMarginTier attSeverity = BattleMarginTier.Normal, BattleMarginTier defCoalitionSeverity = BattleMarginTier.Normal, List<RaidForceLogRow> attForceRows = null, List<RaidForceLogRow> defForceRows = null, WorldObject_Traveler continuationTraveler = null)
        {
            int tile = target.Tile;
            string originalName = (target is Settlement sOld) ? (sOld.Name ?? sOld.LabelCap) : target.LabelCap;
            Faction attackerFaction = originObject?.Faction ?? attackerFactionOverride;
            Faction previousOwnerFaction = target.Faction;

            SettlementTier tier = target.GetComponent<CompViralSpread>()?.tier ?? SettlementTier.T1;
            if (continuationTraveler != null && continuationTraveler.isDesperationRaid)
                tier = WorldActions_DesperationRaid.TierFromHostStrength(attAgg * (1f - attLoss));

            NotifyCommonEnemyQuestBeforeDestroy(target);
            if (target is Settlement lostSettlement && lostSettlement.Faction != null && !lostSettlement.Faction.IsPlayer)
                WorldActions_DesperationRaid.NotifyNpcSettlementLost(lostSettlement, attackerFaction);
            List<Faction> priorRuinKnowers = new List<Faction>(8);
            WorldObject_WdSettlementRuin.CapturePriorKnowers(target, priorRuinKnowers);
            target.Destroy();
            ApplyNpcRaidVictoryTileOutcome(tile, originalName, tier, attackerFaction, attAgg, attLoss, dna, previousOwnerFaction, priorRuinKnowers);

            if (continuationTraveler != null && continuationTraveler.isDesperationRaid)
            {
                Settlement founded = Find.WorldObjects.SettlementAt(tile);
                WorldActions_DesperationRaid.OnDesperationVictory(continuationTraveler, tile, founded);
            }

            ApplyLossesAndLog(originObject, target, null, null, attLoss, defLoss, "TSA_WD_Log_Raid_Successful".Translate(originalName), originalName, manager, attAgg, defAgg, ratio, true, winChance, attDet, defDet, efficiency, dna, pathTravelTicks, attSeverity, defCoalitionSeverity, attForceRows, defForceRows);

            return TargetOfOpportunityUtility.TryContinueMarauding(continuationTraveler, tile, originalName, manager);
        }

        private static void NotifyCommonEnemyQuestBeforeDestroy(WorldObject target)
        {
            if (target is Settlement settlement)
                WdCommonEnemySettlementQuestHelper.NotifySettlementRemoved(settlement);
        }

        private static void HandleNotifications(
            WorldObject target,
            WorldObject attacker,
            bool won,
            Faction attackerFactionOverride = null,
            int captivesTaken = 0,
            bool trenchDefenseLetter = false)
        {
            if (target.Faction == null || !target.Faction.IsPlayer || target is not WorldObject_WD_Outpost) return;

            // won = attacker won = player outpost lost. Global flag; ignore notification radius.
            if (won && !(WorldDominationMod.settings?.notifyOutpostDestroyed ?? true)) return;

            string attackerName = attacker?.Faction?.Name ?? attackerFactionOverride?.Name ?? "Unknown";
            string label;
            string text;
            if (won)
            {
                label = "TSA_WD_Letter_OutpostRaided_Label".Translate();
                text = "TSA_WD_Letter_OutpostRaided_Text".Translate(target.LabelCap, attackerName);
            }
            else if (trenchDefenseLetter)
            {
                label = "TSA_WD_OutpostTrench_AutoWinLetter_Label".Translate();
                text = "TSA_WD_OutpostTrench_AutoWinLetter_Text".Translate(target.LabelCap, attackerName);
            }
            else
            {
                label = "TSA_WD_Letter_OutpostDefended_Label".Translate();
                text = "TSA_WD_Letter_OutpostDefended_Text".Translate(target.LabelCap, attackerName);
            }
            if (!won && captivesTaken > 0)
                text += "\n\n" + "TSA_WD_Letter_OutpostDefended_Captives".Translate(captivesTaken.ToString());
            Find.LetterStack.ReceiveLetter(label, text, won ? LetterDefOf.NegativeEvent : LetterDefOf.PositiveEvent, target);
        }

        private static void ApplyLossesAndLog(WorldObject attacker, WorldObject target, List<WorldObject> attList, List<WorldObject> defList, float attLossPct, float defLossPct, string message, string customOldLabel, WorldComponent_SpreadManager manager, float attAgg, float defAgg, float ratio, bool victory, float winChance, List<string> attDetails, List<string> defDetails, float efficiency = 1f, Dictionary<WorldObject, float> dna = null, float pathTravelTicks = -1f, BattleMarginTier attSeverity = BattleMarginTier.Normal, BattleMarginTier defCoalitionSeverity = BattleMarginTier.Normal, List<RaidForceLogRow> attForceRows = null, List<RaidForceLogRow> defForceRows = null)
        {
            SpreadLogEntry entry = new SpreadLogEntry(message, attacker, target);
            if (customOldLabel != null) entry.labelB = customOldLabel;
            entry.isRaid = true;
            entry.isAttempt = false;
            entry.attStr = attAgg;
            entry.defStr = defAgg;
            entry.ratio = ratio;
            entry.victory = victory;
            entry.winChance = winChance;
            entry.attLossPct = attLossPct;
            entry.defLossPct = defLossPct;
            entry.attSeverityTier = attSeverity;
            entry.defCoalitionSeverityTier = defCoalitionSeverity;
            entry.marginTier = attSeverity;
            entry.attDetails = attDetails;
            entry.defDetails = defDetails;
            entry.attForceRows = attForceRows ?? new List<RaidForceLogRow>();
            entry.defForceRows = defForceRows ?? new List<RaidForceLogRow>();
            entry.efficiencyFactor = efficiency;
            entry.pathTravelTicks = pathTravelTicks;
            entry.highlightKind = victory ? SpreadLogHighlightKind.RaidSuccess : SpreadLogHighlightKind.None;

            if (dna != null)
            {
                foreach (var kvp in dna)
                {
                    entry.contributionDNAKeys.Add(kvp.Key?.LabelCap ?? "Unknown");
                    entry.contributionDNAValues.Add(kvp.Value);
                }
            }
            manager.AddLog(entry);
        }
    }
}