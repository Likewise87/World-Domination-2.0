using System;
using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace TSA_WorldDomination
{
    public class WD_MapComponent_OutpostDefense : MapComponent
    {
        private WorldObjectDef travelerDef;
        private Faction enemyFaction;
        private float travelerStrength;
        private float initialStrength;
        private float savedAttritionStrengthFloor = -1f;
        private bool savedAttritionStrengthFloorCombatLowered;
        private int latchedSpawnedEnemyCombatants;
        private int latchedRemainingEnemyCombatants;
        private int spawnTick;
        private TravelerMission savedMission = TravelerMission.Raid;
        private RaidOrderOutcome raidOrderOutcome = RaidOrderOutcome.PlayerOutpostConquestMenu;
        private int alliedRaidOrderGoodwillPaid;
        private bool alliedRaidOrderGoodwillRefunded;
        private WorldObject savedOrigin;
        private WorldObject_WD_Outpost outpost;
        private List<WorldObject> raidAttackerList = new List<WorldObject>();
        private List<string> raidAttackerDetails = new List<string>();
        private List<RaidForceLogRow> raidAttackerForceRows = new List<RaidForceLogRow>();
        private List<RaidForceLogRow> raidDefenderForceRows = new List<RaidForceLogRow>();
        private List<WorldObject> contributionKeys = new List<WorldObject>();
        private List<float> contributionValues = new List<float>();
        private List<Pawn> borrowedPawns = new List<Pawn>();
        /// <summary>Parallel to <see cref="borrowedPawns"/>: home outpost or colony for each borrowed fighter.</summary>
        private List<WorldObject> borrowedPawnHomes = new List<WorldObject>();
        /// <summary>Player support outposts that lent real pawns; skip virtual ally loss on shared resolve.</summary>
        private List<WorldObject_WD_Outpost> realSupportDonors = new List<WorldObject_WD_Outpost>();
        private List<Pawn> borrowedStoredTransportPawns = new List<Pawn>();
        /// <summary>Parallel to <see cref="borrowedStoredTransportPawns"/>: home outpost for each hull/animal.</summary>
        private List<WorldObject_WD_Outpost> borrowedStoredTransportHomes = new List<WorldObject_WD_Outpost>();
        private List<Pawn> borrowedMechanoids = new List<Pawn>();
        /// <summary>Parallel to <see cref="borrowedMechanoids"/>: home outpost for each mech.</summary>
        private List<WorldObject_WD_Outpost> borrowedMechanoidHomes = new List<WorldObject_WD_Outpost>();
        private bool encounterActive;
        private bool resolved;
        private bool mapRemovalQueued;
        private int startTick = -1;
        private bool raidLaunched;
        private int raidLaunchedTick = -1;
        /// <summary>True once living hostile pawns were observed (not merely inbound drop pods).</summary>
        private bool raidThreatSeen;
        /// <summary>True once inbound drop pods / skyfallers were observed this raid.</summary>
        private bool raidInboundSeen;
        private int raidArrivalTick = -1;
        private float raidArrivalRealtime = -1f;
        private float pendingRaidPoints;
        private int postLoadGraceUntilTick = -1;
        /// <summary>Launch started; suppress defeat while skyfaller / shuttle still owns the map.</summary>
        private bool aerialLeaveInProgress;
        /// <summary>Full aerial flee latched; await craft gone then defeat teardown.</summary>
        private bool playerFled;
        private List<Pawn> interceptRrPawns = new List<Pawn>();
        private WorldObject interceptRrOrigin;
        /// <summary>
        /// Crew/cargo collected off remaining player VF hulls before teardown empties them.
        /// Transient: filled at resolve, not scribed.
        /// </summary>
        private List<Pawn> vfTeardownCollectedAboard;

        public WD_MapComponent_OutpostDefense(Map map) : base(map) { }

        public void RegisterInterceptRrDrop(WorldObject origin, IReadOnlyList<Pawn> pawns)
        {
            if (origin != null)
                interceptRrOrigin = origin;
            if (pawns == null) return;
            interceptRrPawns ??= new List<Pawn>();
            for (int i = 0; i < pawns.Count; i++)
            {
                Pawn p = pawns[i];
                if (p == null || p.Destroyed) continue;
                if (!interceptRrPawns.Contains(p))
                    interceptRrPawns.Add(p);
            }
        }

        public bool IsInterceptRrTagged(Pawn pawn)
            => pawn != null && interceptRrPawns != null && interceptRrPawns.Contains(pawn);

        public void ReturnInterceptRrPawns()
        {
            if (interceptRrPawns == null || interceptRrPawns.Count == 0) return;
            int tile = map != null && map.Tile.Valid ? map.Tile.tileId : -1;
            WdRrInterceptDropUtility.ReturnPawnsToOrigin(interceptRrOrigin, interceptRrPawns, tile);
            interceptRrOrigin = null;
        }

        public bool IsActiveEncounterFor(WorldObject_WD_Outpost target)
            => encounterActive && !resolved && outpost != null && outpost == target;

        /// <summary>Outpost this temporary defense map belongs to (may be null after teardown).</summary>
        public WorldObject_WD_Outpost LinkedOutpost => outpost;

        /// <summary>Type-change Path B safety net (encounters should be gated off).</summary>
        public int RetargetOutpostIfMatches(WorldObject_WD_Outpost oldOutpost, WorldObject_WD_Outpost newOutpost)
        {
            if (oldOutpost == null || newOutpost == null) return 0;
            int n = 0;
            if (ReferenceEquals(outpost, oldOutpost))
            {
                outpost = newOutpost;
                n++;
            }
            if (ReferenceEquals(savedOrigin, oldOutpost))
            {
                savedOrigin = newOutpost;
                n++;
            }
            if (ReferenceEquals(interceptRrOrigin, oldOutpost))
            {
                interceptRrOrigin = newOutpost;
                n++;
            }
            if (borrowedPawnHomes != null)
            {
                for (int i = 0; i < borrowedPawnHomes.Count; i++)
                {
                    if (ReferenceEquals(borrowedPawnHomes[i], oldOutpost))
                    {
                        borrowedPawnHomes[i] = newOutpost;
                        n++;
                    }
                }
            }
            if (realSupportDonors != null)
            {
                for (int i = 0; i < realSupportDonors.Count; i++)
                {
                    if (ReferenceEquals(realSupportDonors[i], oldOutpost))
                    {
                        realSupportDonors[i] = newOutpost;
                        n++;
                    }
                }
            }
            return n;
        }

        /// <summary>
        /// Active unresolved defense / mid-flee: block drafted map-edge auto-caravan exit.
        /// </summary>
        public bool BlocksPlayerEdgeExit => (encounterActive || playerFled || aerialLeaveInProgress) && !resolved;

        public static bool HasActiveEncounterFor(WorldObject_WD_Outpost target)
            => CountActiveEncountersFor(target) > 0;

        /// <summary>Active temporary defense map for this outpost, or null if none (first match).</summary>
        public static Map FindActiveMapFor(WorldObject_WD_Outpost target)
        {
            if (target == null || target.Destroyed)
                return null;

            var maps = Current.Game?.Maps;
            if (maps == null)
                return null;

            for (int i = 0; i < maps.Count; i++)
            {
                WD_MapComponent_OutpostDefense tracker = maps[i].GetComponent<WD_MapComponent_OutpostDefense>();
                if (tracker != null && tracker.IsActiveEncounterFor(target))
                    return maps[i];
            }

            return null;
        }

        public static int CountActiveEncountersFor(WorldObject_WD_Outpost target)
        {
            if (target == null || target.Destroyed) return 0;
            var maps = Current.Game?.Maps;
            if (maps == null) return 0;
            int n = 0;
            for (int i = 0; i < maps.Count; i++)
            {
                WD_MapComponent_OutpostDefense tracker = maps[i]?.GetComponent<WD_MapComponent_OutpostDefense>();
                if (tracker != null && tracker.IsActiveEncounterFor(target))
                    n++;
            }
            return n;
        }

        /// <summary>Active defense map for this outpost on a specific world tile, or null.</summary>
        public static Map FindActiveMapOnTile(WorldObject_WD_Outpost target, int tileId)
        {
            if (target == null || target.Destroyed || tileId < 0) return null;
            var maps = Current.Game?.Maps;
            if (maps == null) return null;
            for (int i = 0; i < maps.Count; i++)
            {
                Map m = maps[i];
                if (m == null || !m.Tile.Valid || m.Tile.tileId != tileId) continue;
                WD_MapComponent_OutpostDefense tracker = m.GetComponent<WD_MapComponent_OutpostDefense>();
                if (tracker != null && tracker.IsActiveEncounterFor(target))
                    return m;
            }
            return null;
        }

        /// <summary>Collect every active defense map for this outpost into <paramref name="into"/>.</summary>
        public static void CollectActiveMapsFor(WorldObject_WD_Outpost target, List<Map> into)
        {
            into?.Clear();
            if (into == null || target == null || target.Destroyed) return;
            var maps = Current.Game?.Maps;
            if (maps == null) return;
            for (int i = 0; i < maps.Count; i++)
            {
                Map m = maps[i];
                if (m == null) continue;
                WD_MapComponent_OutpostDefense tracker = m.GetComponent<WD_MapComponent_OutpostDefense>();
                if (tracker != null && tracker.IsActiveEncounterFor(target))
                    into.Add(m);
            }
        }

        /// <summary>
        /// Combat strength of primary-home borrowed pawns still on active defense maps for this outpost.
        /// Used while <see cref="WorldObject_WD_Outpost.ManualDefenseActive"/> freezes logical strength updates.
        /// </summary>
        public static float SumCommittedPrimaryDefenseCost(WorldObject_WD_Outpost target)
        {
            if (target == null || target.Destroyed) return 0f;
            var maps = Current.Game?.Maps;
            if (maps == null) return 0f;
            float sum = 0f;
            for (int i = 0; i < maps.Count; i++)
            {
                WD_MapComponent_OutpostDefense tracker = maps[i]?.GetComponent<WD_MapComponent_OutpostDefense>();
                if (tracker == null || !tracker.IsActiveEncounterFor(target)) continue;
                sum += tracker.SumPrimaryBorrowedCombatCost(target);
            }
            return sum;
        }

        private float SumPrimaryBorrowedCombatCost(WorldObject_WD_Outpost primary)
        {
            float sum = 0f;
            AddPrimaryCost(borrowedPawns, borrowedPawnHomes, primary, ref sum);
            AddPrimaryCost(borrowedMechanoids, borrowedMechanoidHomes, primary, ref sum);
            AddPrimaryCost(borrowedStoredTransportPawns, borrowedStoredTransportHomes, primary, ref sum);
            return sum;
        }

        private static void AddPrimaryCost(
            List<Pawn> pawns,
            List<WorldObject> homes,
            WorldObject_WD_Outpost primary,
            ref float sum)
        {
            if (pawns == null) return;
            for (int i = 0; i < pawns.Count; i++)
            {
                Pawn p = pawns[i];
                if (p == null || p.Destroyed || p.Dead) continue;
                WorldObject home = primary;
                if (homes != null && i < homes.Count && homes[i] != null && !homes[i].Destroyed)
                    home = homes[i];
                if (home != primary) continue;
                sum += OutpostStrengthBudget.GetPawnCost(p);
            }
        }

        private static void AddPrimaryCost(
            List<Pawn> pawns,
            List<WorldObject_WD_Outpost> homes,
            WorldObject_WD_Outpost primary,
            ref float sum)
        {
            if (pawns == null) return;
            for (int i = 0; i < pawns.Count; i++)
            {
                Pawn p = pawns[i];
                if (p == null || p.Destroyed || p.Dead) continue;
                WorldObject_WD_Outpost home = primary;
                if (homes != null && i < homes.Count && homes[i] != null && !homes[i].Destroyed)
                    home = homes[i];
                if (home != primary) continue;
                sum += OutpostStrengthBudget.GetPawnCost(p);
            }
        }

        /// <summary>Clear MDA only when no active defense maps remain for this outpost.</summary>
        public static void TryClearManualDefenseActiveIfNoEncounters(WorldObject_WD_Outpost target)
        {
            if (target == null || target.Destroyed) return;
            if (CountActiveEncountersFor(target) > 0) return;
            target.ClearManualDefenseActive();
        }

        /// <summary>Before outpost Destroy: dump survivors from every active defense map as a caravan.</summary>
        public static void EvacuateSurvivorsToCaravanBeforeOwnerDestroy(WorldObject_WD_Outpost target)
        {
            if (target == null) return;
            var maps = Current.Game?.Maps;
            if (maps == null) return;
            for (int i = maps.Count - 1; i >= 0; i--)
            {
                Map m = maps[i];
                if (m == null) continue;
                WD_MapComponent_OutpostDefense tracker = m.GetComponent<WD_MapComponent_OutpostDefense>();
                if (tracker == null || !tracker.IsActiveEncounterFor(target)) continue;
                tracker.EvacuateSurvivorsAsCaravanForOwnerDestroy();
            }
        }

        private void EvacuateSurvivorsAsCaravanForOwnerDestroy()
        {
            if (resolved) return;
            resolved = true;
            encounterActive = false;
            CollectAndEmptyRemainingPlayerVfHullsOnDefenseMap();
            ReturnInterceptRrPawns();
            ReturnExtraPlayerPawnsAsCaravan(includeDowned: true);
            // Borrowed primary pawns: return as caravan body rather than AddPawn to a dying outpost.
            List<Pawn> body = SurvivingBorrowedPawns();
            body.AddRange(SurvivingBorrowedMechanoids());
            body.AddRange(SurvivingBorrowedStoredTransportPawns());
            if (body.Count > 0 && map != null && map.Tile.Valid)
            {
                for (int i = 0; i < body.Count; i++)
                {
                    Pawn p = body[i];
                    if (p == null || p.Destroyed || p.Dead) continue;
                    if (p.Spawned) p.DeSpawn();
                }
                try
                {
                    CaravanMaker.MakeCaravan(body, Faction.OfPlayer, map.Tile, true);
                }
                catch (Exception ex)
                {
                    Log.Warning($"[TSA WD] EvacuateSurvivorsAsCaravanForOwnerDestroy failed: {ex.Message}");
                }
            }
            QueueTemporaryMapRemoval();
        }

        /// <summary>Defense map on tile that still needs aerial flee Phase A/B (not yet resolved).</summary>
        public static WD_MapComponent_OutpostDefense FindDefenseNeedingAerialFleeOnTile(int tileId)
        {
            if (tileId < 0) return null;
            var maps = Current.Game?.Maps;
            if (maps == null) return null;
            for (int i = 0; i < maps.Count; i++)
            {
                Map m = maps[i];
                if (m == null || !m.Tile.Valid || m.Tile.tileId != tileId) continue;
                WD_MapComponent_OutpostDefense defense = m.GetComponent<WD_MapComponent_OutpostDefense>();
                if (defense == null) continue;
                if (defense.resolved) continue;
                if (!defense.encounterActive && !defense.playerFled) continue;
                return defense;
            }
            return null;
        }

        private bool IsWithinPostLoadGrace()
            => postLoadGraceUntilTick >= 0 && Find.TickManager.TicksGame < postLoadGraceUntilTick;

        public void BeginEncounter(
            WorldObject_Traveler traveler,
            WorldObject_WD_Outpost targetOutpost,
            List<Pawn> defenders,
            List<WorldObject> defenderHomes,
            List<Pawn> storedTransportPawns,
            List<WorldObject_WD_Outpost> storedTransportHomes = null,
            List<Pawn> mechanoidPawns = null,
            List<WorldObject_WD_Outpost> mechanoidHomes = null,
            List<WorldObject_WD_Outpost> supportDonors = null)
        {
            travelerDef = traveler.def;
            enemyFaction = traveler.Faction;
            travelerStrength = traveler.travelerStrength;
            initialStrength = traveler.initialStrength > 0f ? traveler.initialStrength : traveler.travelerStrength;
            traveler.EnsureAttritionStrengthFloor();
            savedAttritionStrengthFloor = traveler.attritionStrengthFloor;
            savedAttritionStrengthFloorCombatLowered = traveler.attritionStrengthFloorCombatLowered;
            latchedSpawnedEnemyCombatants = 0;
            latchedRemainingEnemyCombatants = 0;
            spawnTick = traveler.spawnTick;
            savedMission = traveler.mission;
            raidOrderOutcome = traveler.raidOrderOutcome;
            alliedRaidOrderGoodwillPaid = traveler.alliedRaidOrderGoodwillPaid;
            alliedRaidOrderGoodwillRefunded = traveler.alliedRaidOrderGoodwillRefunded;
            savedOrigin = traveler.originObject;
            outpost = targetOutpost;

            raidAttackerList = traveler.raidAttackerList != null ? new List<WorldObject>(traveler.raidAttackerList) : new List<WorldObject>();
            raidAttackerDetails = traveler.raidAttackerDetails != null ? new List<string>(traveler.raidAttackerDetails) : new List<string>();
            raidAttackerForceRows = RaidForceLogRow.CloneList(traveler.raidAttackerForceRows);
            raidDefenderForceRows = RaidForceLogRow.CloneList(traveler.raidDefenderForceRows);

            contributionKeys = new List<WorldObject>();
            contributionValues = new List<float>();
            if (traveler.contributionFactors != null)
            {
                foreach (var kv in traveler.contributionFactors)
                {
                    contributionKeys.Add(kv.Key);
                    contributionValues.Add(kv.Value);
                }
            }

            borrowedPawns = defenders != null ? new List<Pawn>(defenders) : new List<Pawn>();
            borrowedPawnHomes = defenderHomes != null ? new List<WorldObject>(defenderHomes) : new List<WorldObject>();
            realSupportDonors = supportDonors != null ? new List<WorldObject_WD_Outpost>(supportDonors) : new List<WorldObject_WD_Outpost>();
            RepairBorrowedHomesParity();
            borrowedStoredTransportPawns = storedTransportPawns != null ? new List<Pawn>(storedTransportPawns) : new List<Pawn>();
            borrowedStoredTransportHomes = storedTransportHomes != null
                ? new List<WorldObject_WD_Outpost>(storedTransportHomes)
                : new List<WorldObject_WD_Outpost>();
            RepairStoreHomesParity(borrowedStoredTransportPawns, borrowedStoredTransportHomes);
            borrowedMechanoids = mechanoidPawns != null ? new List<Pawn>(mechanoidPawns) : new List<Pawn>();
            borrowedMechanoidHomes = mechanoidHomes != null
                ? new List<WorldObject_WD_Outpost>(mechanoidHomes)
                : new List<WorldObject_WD_Outpost>();
            RepairStoreHomesParity(borrowedMechanoids, borrowedMechanoidHomes);
            encounterActive = true;
            resolved = false;
            aerialLeaveInProgress = false;
            playerFled = false;
            raidLaunched = false;
            raidLaunchedTick = -1;
            raidThreatSeen = false;
            raidInboundSeen = false;
            raidArrivalTick = -1;
            raidArrivalRealtime = -1f;
            pendingRaidPoints = 0f;
            startTick = Find.TickManager.TicksGame;
        }

        public void ScheduleRaidArrival(float raidPoints, int delayTicks)
        {
            pendingRaidPoints = raidPoints;
            raidArrivalTick = Find.TickManager.TicksGame + System.Math.Max(0, delayTicks);
            raidArrivalRealtime = Time.realtimeSinceStartup + (System.Math.Max(0, delayTicks) / 60f);
            raidLaunched = false;
            if (delayTicks <= 0)
                LaunchPendingRaid();
        }

        public override void MapComponentTick()
        {
            if (resolved) return;

            if (playerFled)
            {
                if (Find.TickManager.TicksGame % 60 == 0)
                    TryFinishFleeDefeatIfSafe();
                return;
            }

            if (!encounterActive) return;

            LaunchPendingRaidIfDue();
            if (Find.TickManager.TicksGame % 60 == 0)
            {
                LatchEnemyCombatants();
                if (aerialLeaveInProgress
                    && !PlayerForceStillFightingForFlee()
                    && !WD_TempEncounterAerialLeaveUtility.AnyEscapedSurvivorsStillOnThisMap(map)
                    && RaidThreatStillActive())
                {
                    ResolvePlayerFledDefensePhaseA();
                    TryFinishFleeDefeatIfSafe();
                    return;
                }

                CheckEncounterState();
            }
        }

        private void LaunchPendingRaidIfDue()
        {
            if (raidLaunched || raidArrivalTick < 0) return;
            bool realtimeDue = raidArrivalRealtime > 0f && Time.realtimeSinceStartup >= raidArrivalRealtime;
            bool tickFallbackDue = Find.TickManager.TicksGame >= raidArrivalTick + 1800;
            if (!realtimeDue && !tickFallbackDue) return;
            LaunchPendingRaid();
        }

        private void LaunchPendingRaid()
        {
            if (raidLaunched) return;
            raidLaunched = true;
            raidLaunchedTick = Find.TickManager.TicksGame;
            raidThreatSeen = false;
            raidInboundSeen = false;
            WorldObject_Traveler traveler = RecreateTransientTraveler();
            if (traveler == null)
            {
                ResolveRaidLaunchFailed("no traveler context for raid launch");
                return;
            }

            bool ok = WD_OutpostDefenseEncounterUtility.ExecuteRaidIncident(map, traveler, pendingRaidPoints);
            if (!ok)
                ResolveRaidLaunchFailed("raid incident and manual spawn produced no hostiles");
        }

        private void CheckEncounterState()
        {
            if (!raidLaunched)
                return;

            if (IsWithinPostLoadGrace())
                return;

            // Brief settle after the raid incident fires (covers walk-in spawn delay too).
            if (raidLaunchedTick >= 0 && Find.TickManager.TicksGame < raidLaunchedTick + 90)
                return;

            if (Find.TickManager.TicksGame <= startTick + 600)
                return;

            bool defenderFighting = PlayerForceStillContending();

            if (!defenderFighting)
            {
                if (!AnyBorrowedDefenderExists())
                {
                    AbortEncounterRestoreDefenders("no valid borrowed defenders after load");
                    return;
                }

                // Enemies already cleared while defenders are boarded / leaving — win (absorb shuttle).
                bool inboundEarly = AnyInboundRaidThreat();
                bool hostilesEarly = GenHostility.AnyHostileActiveThreatToPlayer(map, true);
                if (inboundEarly)
                    raidInboundSeen = true;
                if (hostilesEarly)
                    raidThreatSeen = true;
                if (raidThreatSeen && !hostilesEarly && !inboundEarly)
                {
                    ResolveManualVictory();
                    return;
                }

                // Boarded / launching: suppress wipe. Lose only when craft has left (or leave hooks fire).
                if (aerialLeaveInProgress
                    || WD_TempEncounterAerialLeaveUtility.AnyPlayerSurvivorsEscaped(map))
                    return;

                ResolveManualDefeat();
                return;
            }

            bool inbound = AnyInboundRaidThreat();
            bool hostiles = GenHostility.AnyHostileActiveThreatToPlayer(map, true);

            // Only living hostiles arm victory. Inbound pods must NOT — otherwise the gap between
            // skyfaller despawn and pawn open counts as "threat gone" and auto-wins.
            if (inbound)
                raidInboundSeen = true;
            if (hostiles)
                raidThreatSeen = true;

            if (inbound)
                return;

            if (!raidThreatSeen)
            {
                // Longer grace if pods were seen (open delay); shorter if the incident never spawned anything.
                int graceTicks = raidInboundSeen ? 5000 : 1800;
                if (raidLaunchedTick >= 0
                    && Find.TickManager.TicksGame >= raidLaunchedTick + graceTicks)
                {
                    // Never treat an empty launch as a defense victory (modded factions can fail to spawn).
                    ResolveRaidLaunchFailed("no hostile pawns after grace");
                }
                return;
            }

            if (!hostiles && defenderFighting)
            {
                ResolveManualVictory();
                return;
            }
        }

        private bool RaidThreatStillActive()
            => GenHostility.AnyHostileActiveThreatToPlayer(map, true);

        /// <summary>Latch spawned vs remaining raid combatants while the defense map is live.</summary>
        private void LatchEnemyCombatants()
        {
            int remaining = TravelerMapFightSurvivorUtility.CountOutpostRaidCombatants(map);
            if (remaining > latchedSpawnedEnemyCombatants)
                latchedSpawnedEnemyCombatants = remaining;
            if (latchedSpawnedEnemyCombatants > 0)
                latchedRemainingEnemyCombatants = remaining;
        }

        /// <summary>
        /// Incoming / opening drop pods still count as an unresolved raid (not a victory condition).
        /// </summary>
        private bool AnyInboundRaidThreat()
            => WD_TempEncounterAerialLeaveUtility.AnyInboundRaidThreat(map);

        /// <summary>Standing, inbound arrival, or boarded hold — map-wide contending force (not borrowed-only).</summary>
        private bool PlayerForceStillContending()
            => WD_TempEncounterAerialLeaveUtility.PlayerForceStillContending(map);

        /// <summary>
        /// Flee Phase A/B: standing or inbound only. Boarded hold is the flee itself and must not block it.
        /// </summary>
        private bool PlayerForceStillFightingForFlee()
            => WD_TempEncounterAerialLeaveUtility.AnyPlayerForceStandingOnMap(map)
               || WD_TempEncounterAerialLeaveUtility.AnyInboundPlayerForce(map);

        private bool AnyBorrowedDefenderExists()
        {
            return AnyBorrowedPawnReferenceExists(borrowedPawns)
                || AnyBorrowedPawnReferenceExists(borrowedStoredTransportPawns)
                || AnyBorrowedPawnReferenceExists(borrowedMechanoids);
        }

        private static bool AnyBorrowedPawnReferenceExists(List<Pawn> list)
        {
            if (list == null) return false;
            for (int i = 0; i < list.Count; i++)
            {
                Pawn pawn = list[i];
                if (pawn != null && !pawn.Destroyed)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Successful launch from this defense map. Marks leave-in-progress immediately so a mid-launch
        /// wipe cannot tear down the map under the skyfaller. Full flee only if no on-map fighting force.
        /// </summary>
        public void NotifyPossibleAerialLeave()
        {
            if (resolved) return;
            if (playerFled) return;
            if (!encounterActive) return;

            aerialLeaveInProgress = true;

            if (!RaidThreatStillActive()) return;
            if (PlayerForceStillFightingForFlee()) return;

            ResolvePlayerFledDefensePhaseA();
        }

        /// <summary>
        /// World airborne spawned from this defense tile. No-op if fighters remain on the map.
        /// </summary>
        public void NotifyAirborneSurvivorsLeftThisDefense()
        {
            if (resolved)
            {
                aerialLeaveInProgress = false;
                return;
            }

            if (encounterActive)
            {
                if (PlayerForceStillFightingForFlee())
                {
                    aerialLeaveInProgress = false;
                    return;
                }

                aerialLeaveInProgress = false;

                if (!RaidThreatStillActive() && raidThreatSeen)
                {
                    ResolveManualVictory();
                    return;
                }

                ResolvePlayerFledDefensePhaseA();
            }
            else
                aerialLeaveInProgress = false;

            if (playerFled)
                TryFinishFleeDefeatIfSafe();
        }

        private void ResolvePlayerFledDefensePhaseA()
        {
            if (playerFled || resolved) return;
            if (!encounterActive) return;

            WDVerbose.Msg($"[TSA WD] Outpost defense aerial flee Phase A for {outpost?.Label ?? "unknown"}.");
            playerFled = true;
            // Do not resolve raid yet — wait until craft clears the map (Phase B).
        }

        private void TryFinishFleeDefeatIfSafe()
        {
            if (!playerFled || resolved) return;
            if (PlayerForceStillFightingForFlee()) return;
            if (aerialLeaveInProgress || WD_TempEncounterAerialLeaveUtility.AnyEscapedSurvivorsStillOnThisMap(map))
                return;
            ResolvePlayerFledDefensePhaseB();
        }

        private void ResolvePlayerFledDefensePhaseB()
        {
            if (!playerFled || resolved) return;
            if (PlayerForceStillFightingForFlee()) return;
            if (aerialLeaveInProgress || WD_TempEncounterAerialLeaveUtility.AnyEscapedSurvivorsStillOnThisMap(map))
                return;

            WDVerbose.Msg($"[TSA WD] Outpost defense aerial flee Phase B defeat for {outpost?.Label ?? "unknown"}.");
            aerialLeaveInProgress = false;
            ResolveManualDefeat();
        }

        private void AbortEncounterRestoreDefenders(string reason)
        {
            if (resolved) return;
            resolved = true;
            encounterActive = false;

            Log.Warning($"[TSA WD] Aborting outpost defense encounter ({reason}) for {outpost?.Label ?? "unknown"} — restoring defenders without destroying outpost.");

            CollectAndEmptyRemainingPlayerVfHullsOnDefenseMap();
            AbsorbExtraPlayerForceIntoOutpost();
            ReturnBorrowedStoredTransportByHome();
            ReturnBorrowedMechanoidsByHome();
            ReturnBorrowedPawnsByHome();
            ReturnInterceptRrPawns();
            TryClearManualDefenseActiveIfNoEncounters(outpost);
        }

        /// <summary>
        /// Raid never formed hostiles: restore borrowed defenders, park extras, resolve traveler as a failed attack
        /// (not a player victory absorb / not an outpost-destroying defeat).
        /// </summary>
        private void ResolveRaidLaunchFailed(string reason)
        {
            if (resolved) return;

            Log.Warning($"[TSA WD] Outpost defense raid failed to form for {outpost?.Label ?? "unknown"} ({reason}); aborting without victory.");

            CollectAndEmptyRemainingPlayerVfHullsOnDefenseMap();
            ReturnInterceptRrPawns();
            AbsorbExtraPlayerForceIntoOutpost();
            AbortEncounterRestoreDefenders(reason);
            ResolveSharedOutpostRaid(attackerWon: false);

            string outpostLabel = outpost?.LabelCap ?? "Outpost";
            string factionName = enemyFaction?.Name ?? "Unknown";
            Messages.Message(
                "TSA_WD_OutpostDefense_RaidFailedToForm".Translate(outpostLabel, factionName),
                outpost ?? (LookTargets)new GlobalTargetInfo(map.Center, map),
                MessageTypeDefOf.NeutralEvent,
                false);

            QueueTemporaryMapRemoval();
        }

        private List<Pawn> SurvivingBorrowedPawns()
        {
            var list = new List<Pawn>();
            if (borrowedPawns == null) return list;
            for (int i = 0; i < borrowedPawns.Count; i++)
            {
                Pawn pawn = borrowedPawns[i];
                if (pawn == null || pawn.Destroyed || pawn.Dead) continue;
                if (WD_TempEncounterAerialLeaveUtility.IsAliveEscapeeOffMap(pawn, map)) continue;
                if (pawn.Faction != null && pawn.Faction.IsPlayer)
                    list.Add(pawn);
            }
            return list;
        }

        private List<Pawn> SurvivingBorrowedStoredTransportPawns()
        {
            var list = new List<Pawn>();
            if (borrowedStoredTransportPawns == null) return list;
            for (int i = 0; i < borrowedStoredTransportPawns.Count; i++)
            {
                Pawn pawn = borrowedStoredTransportPawns[i];
                if (pawn == null || pawn.Destroyed || pawn.Dead) continue;
                if (WD_TempEncounterAerialLeaveUtility.IsAliveEscapeeOffMap(pawn, map)) continue;
                if (pawn.Faction != null && pawn.Faction.IsPlayer)
                    list.Add(pawn);
            }
            return list;
        }

        private List<Pawn> SurvivingBorrowedMechanoids()
        {
            var list = new List<Pawn>();
            if (borrowedMechanoids == null) return list;
            for (int i = 0; i < borrowedMechanoids.Count; i++)
            {
                Pawn pawn = borrowedMechanoids[i];
                if (pawn == null || pawn.Destroyed || pawn.Dead) continue;
                if (WD_TempEncounterAerialLeaveUtility.IsAliveEscapeeOffMap(pawn, map)) continue;
                if (pawn.Faction != null && pawn.Faction.IsPlayer)
                    list.Add(pawn);
            }
            return list;
        }

        private void ResolveManualVictory()
        {
            if (resolved) return;
            resolved = true;
            encounterActive = false;

            string outpostLabel = outpost?.LabelCap ?? "Outpost";
            // Empty remaining player VF hulls while they are still spawned, then return borrowed
            // defenders so extras scan sees spawned crew and empty hulls.
            CollectAndEmptyRemainingPlayerVfHullsOnDefenseMap();
            ReturnBorrowedStoredTransportByHome();
            ReturnBorrowedMechanoidsByHome();
            int returned = ReturnBorrowedPawnsByHome();
            ReturnInterceptRrPawns();
            TryClearManualDefenseActiveIfNoEncounters(outpost);
            AbsorbExtraPlayerForceIntoOutpost();
            int captivesTaken = 0;
            if (outpost != null && !outpost.Destroyed)
                captivesTaken = OutpostPrisonerUtility.HarvestCaptivesFromDefenseMap(outpost, map, vfTeardownCollectedAboard);

            int lootStored = 0;
            if (outpost != null && !outpost.Destroyed && map != null)
                lootStored = OutpostDefenseLootUtility.SalvageMapIntoOutpostArmory(outpost, map);

            ResolveSharedOutpostRaid(attackerWon: false);

            bool trench = IsTrenchClashMap;
            string letterText = (trench
                    ? "TSA_WD_OutpostTrench_VictoryLetter_Text"
                    : "TSA_WD_OutpostDefense_VictoryLetter_Text")
                .Translate(outpostLabel, enemyFaction?.Name ?? "Unknown", returned);
            if (captivesTaken > 0)
                letterText += "\n\n" + "TSA_WD_Letter_OutpostDefended_Captives".Translate(captivesTaken.ToString());
            if (lootStored > 0)
                letterText += "\n\n" + "TSA_WD_OutpostDefense_LootStored".Translate(lootStored.ToString(), outpostLabel);
            Find.LetterStack.ReceiveLetter(
                (trench
                    ? "TSA_WD_OutpostTrench_VictoryLetter_Label"
                    : "TSA_WD_OutpostDefense_VictoryLetter_Label").Translate(),
                letterText,
                LetterDefOf.PositiveEvent,
                outpost ?? (LookTargets)new GlobalTargetInfo(map.Center, map));
            QueueTemporaryMapRemoval();
        }

        private void ResolveManualDefeat()
        {
            if (resolved) return;
            resolved = true;
            encounterActive = false;

            string outpostLabel = outpost?.LabelCap ?? "Outpost";
            CollectAndEmptyRemainingPlayerVfHullsOnDefenseMap();
            ReturnInterceptRrPawns();
            ReturnExtraPlayerPawnsAsCaravan(includeDowned: false);
            KillRemainingBorrowedPawns();
            KillRemainingBorrowedStoredTransportPawns();
            KillRemainingBorrowedMechanoids();
            TryClearManualDefenseActiveIfNoEncounters(outpost);
            // Other maps still fighting: do not Destroy the outpost; resume stored column with losses.
            if (outpost != null && !outpost.Destroyed && CountActiveEncountersFor(outpost) > 0)
                ResolveSharedOutpostRaidWithoutDestroy(attackerWon: true);
            else
                ResolveSharedOutpostRaid(attackerWon: true);

            if (WorldDominationMod.settings?.notifyOutpostDestroyed ?? true)
            {
                bool trench = IsTrenchClashMap;
                Find.LetterStack.ReceiveLetter(
                    (trench
                        ? "TSA_WD_OutpostTrench_DefeatLetter_Label"
                        : "TSA_WD_OutpostDefense_DefeatLetter_Label").Translate(),
                    (trench
                        ? "TSA_WD_OutpostTrench_DefeatLetter_Text"
                        : "TSA_WD_OutpostDefense_DefeatLetter_Text")
                        .Translate(outpostLabel, enemyFaction?.Name ?? "Unknown"),
                    LetterDefOf.NegativeEvent,
                    new GlobalTargetInfo(map.Center, map));
            }
            QueueTemporaryMapRemoval();
        }

        private bool IsTrenchClashMap =>
            map?.GetComponent<MapComponent_WdTrenchClashLayout>() != null;

        private void KillRemainingBorrowedPawns()
        {
            KillBorrowedListSkippingEscapees(borrowedPawns);
        }

        private void KillRemainingBorrowedMechanoids()
        {
            KillBorrowedListSkippingEscapees(borrowedMechanoids);
        }

        private void KillRemainingBorrowedStoredTransportPawns()
        {
            KillBorrowedListSkippingEscapees(borrowedStoredTransportPawns);
        }

        private void KillBorrowedListSkippingEscapees(List<Pawn> list)
        {
            if (list == null) return;
            for (int i = 0; i < list.Count; i++)
            {
                Pawn pawn = list[i];
                if (pawn == null || pawn.Destroyed || pawn.Dead) continue;
                if (WD_TempEncounterAerialLeaveUtility.IsAliveEscapeeOffMap(pawn, map))
                    continue;
                pawn.Kill(null);
            }
        }

        /// <summary>
        /// Collect aboard crew/cargo, then empty every remaining spawned player VF hull on this
        /// defense map. Must run before borrowed hull DeSpawn, Kill, or MakeCaravan.
        /// Skips destroyed, escaped, and departing aerial hulls.
        /// </summary>
        private void CollectAndEmptyRemainingPlayerVfHullsOnDefenseMap()
        {
            if (map?.mapPawns?.AllPawnsSpawned == null) return;

            vfTeardownCollectedAboard ??= new List<Pawn>();
            var seen = new HashSet<Pawn>();
            for (int i = 0; i < vfTeardownCollectedAboard.Count; i++)
            {
                Pawn already = vfTeardownCollectedAboard[i];
                if (already != null)
                    seen.Add(already);
            }

            IReadOnlyList<Pawn> spawned = map.mapPawns.AllPawnsSpawned;
            var hulls = new List<Pawn>();
            for (int i = 0; i < spawned.Count; i++)
            {
                Pawn pawn = spawned[i];
                if (pawn == null || pawn.Destroyed || pawn.Dead) continue;
                if (pawn.Faction != Faction.OfPlayer) continue;
                if (!VehicleFrameworkOutpostDissolveCompat.IsVehicleFrameworkVehiclePawn(pawn)) continue;
                if (ShouldSkipVfHullOnDefenseTeardown(pawn)) continue;
                hulls.Add(pawn);
            }

            for (int i = 0; i < hulls.Count; i++)
            {
                Pawn hull = hulls[i];
                VehicleFrameworkOutpostDissolveCompat.CollectPawnsAboardVehicleForRoster(
                    hull, vfTeardownCollectedAboard, seen);
                VehicleFrameworkOutpostDissolveCompat.EmptyVehiclePawnForTransfer(hull);
            }
        }

        /// <summary>
        /// Disembark-first empty can still leave leftovers unspawned. Append those collected
        /// occupants so Absorb / ReturnExtra keep their existing faction and borrowed filters.
        /// </summary>
        private void AppendUnspawnedVfTeardownOccupants(
            List<Pawn> dest,
            HashSet<Pawn> borrowed,
            bool includeDowned)
        {
            if (dest == null || vfTeardownCollectedAboard == null) return;
            var listed = new HashSet<Pawn>(dest);
            for (int i = 0; i < vfTeardownCollectedAboard.Count; i++)
            {
                Pawn pawn = vfTeardownCollectedAboard[i];
                if (pawn == null || pawn.Destroyed || pawn.Dead) continue;
                if (pawn.Spawned) continue;
                if (!listed.Add(pawn)) continue;
                if (pawn.Faction != Faction.OfPlayer) continue;
                if (borrowed != null && borrowed.Contains(pawn)) continue;
                if (IsInterceptRrTagged(pawn)) continue;
                if (VehicleFrameworkOutpostDissolveCompat.IsVehicleFrameworkVehiclePawn(pawn)) continue;
                if (WD_TempEncounterAerialLeaveUtility.IsAliveEscapeeOffMap(pawn, map)) continue;
                if (!includeDowned && pawn.Downed) continue;
                dest.Add(pawn);
            }
        }

        /// <summary>Victory: fold remaining extras + landed Odyssey shuttles + VF hulls into the outpost (not a caravan).</summary>
        private void AbsorbExtraPlayerForceIntoOutpost()
        {
            if (outpost == null || outpost.Destroyed || map == null || map.mapPawns == null)
                return;

            CollectAndEmptyRemainingPlayerVfHullsOnDefenseMap();

            var borrowed = BuildBorrowedSet();
            var vehiclesToStore = new List<Pawn>();
            IReadOnlyList<Pawn> allPawns = map.mapPawns.AllPawnsSpawned;
            for (int i = 0; i < allPawns.Count; i++)
            {
                Pawn pawn = allPawns[i];
                if (pawn == null || pawn.Destroyed || pawn.Dead) continue;
                if (pawn.Faction != Faction.OfPlayer) continue;
                if (borrowed.Contains(pawn)) continue;
                if (IsInterceptRrTagged(pawn)) continue;
                if (!VehicleFrameworkOutpostDissolveCompat.IsVehicleFrameworkVehiclePawn(pawn)) continue;
                if (ShouldSkipVfHullOnDefenseTeardown(pawn)) continue;
                vehiclesToStore.Add(pawn);
            }

            for (int i = 0; i < vehiclesToStore.Count; i++)
                VehicleFrameworkOutpostDissolveCompat.EmptyVehiclePawnForTransfer(vehiclesToStore[i]);

            var toAbsorb = new List<Pawn>();
            allPawns = map.mapPawns.AllPawnsSpawned;
            for (int i = 0; i < allPawns.Count; i++)
            {
                Pawn pawn = allPawns[i];
                if (pawn == null || pawn.Destroyed || pawn.Dead) continue;
                if (pawn.Faction != Faction.OfPlayer) continue;
                if (borrowed.Contains(pawn)) continue;
                if (IsInterceptRrTagged(pawn)) continue;
                if (VehicleFrameworkOutpostDissolveCompat.IsVehicleFrameworkVehiclePawn(pawn)) continue;
                if (WD_TempEncounterAerialLeaveUtility.IsAliveEscapeeOffMap(pawn, map)) continue;
                toAbsorb.Add(pawn);
            }
            AppendUnspawnedVfTeardownOccupants(toAbsorb, borrowed, includeDowned: true);

            var shuttles = CollectExtraPassengerShuttles(map);

            for (int i = 0; i < toAbsorb.Count; i++)
            {
                Pawn pawn = toAbsorb[i];
                if (pawn == null || pawn.Destroyed) continue;
                if (pawn.Spawned) pawn.DeSpawn();
                pawn.holdingOwner?.Remove(pawn);
                if (pawn.Faction != Faction.OfPlayer)
                    pawn.SetFaction(Faction.OfPlayer);

                if (OutpostPawnClassificationUtil.IsMechanoidWorker(pawn))
                    outpost.StoreMechanoid(pawn);
                else if (pawn.RaceProps != null && pawn.RaceProps.Humanlike)
                    outpost.AddPawn(pawn, null);
                else
                    outpost.StoreAnimalOrVehicle(pawn);
            }

            for (int i = 0; i < vehiclesToStore.Count; i++)
            {
                Pawn hull = vehiclesToStore[i];
                if (hull == null || hull.Destroyed) continue;
                outpost.StoreAnimalOrVehicle(hull);
            }

            for (int i = 0; i < shuttles.Count; i++)
            {
                Building_PassengerShuttle shuttle = shuttles[i];
                if (shuttle == null || shuttle.Destroyed) continue;
                shuttle.holdingOwner?.Remove(shuttle);
                if (shuttle.Spawned)
                    shuttle.DeSpawn(DestroyMode.Vanish);
                outpost.StorePassengerShuttle(shuttle);
            }
        }

        private bool ShouldSkipVfHullOnDefenseTeardown(Pawn hull)
        {
            if (hull == null || hull.Destroyed) return true;
            if (WD_TempEncounterAerialLeaveUtility.IsAliveEscapeeOffMap(hull, map)) return true;
            if (WD_TempEncounterAerialLeaveUtility.IsVfVehicleDepartingOnMap(hull, map)) return true;
            return false;
        }

        private HashSet<Pawn> BuildBorrowedSet()
        {
            var borrowed = new HashSet<Pawn>();
            void AddList(List<Pawn> list)
            {
                if (list == null) return;
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i] != null) borrowed.Add(list[i]);
                }
            }
            AddList(borrowedPawns);
            AddList(borrowedStoredTransportPawns);
            AddList(borrowedMechanoids);
            return borrowed;
        }

        private int ReturnExtraPlayerPawnsAsCaravan(bool includeDowned)
        {
            if (outpost == null || outpost.Destroyed || map == null || map.mapPawns == null)
                return 0;

            CollectAndEmptyRemainingPlayerVfHullsOnDefenseMap();
            var borrowed = BuildBorrowedSet();

            // Disembark VF crew/cargo before MakeCaravan — boarded pawns are not in AllPawnsSpawned.
            IReadOnlyList<Pawn> allPawns = map.mapPawns.AllPawnsSpawned;
            for (int i = 0; i < allPawns.Count; i++)
            {
                Pawn pawn = allPawns[i];
                if (pawn == null || pawn.Destroyed || pawn.Dead) continue;
                if (pawn.Faction != Faction.OfPlayer) continue;
                if (borrowed.Contains(pawn)) continue;
                if (IsInterceptRrTagged(pawn)) continue;
                if (!VehicleFrameworkOutpostDissolveCompat.IsVehicleFrameworkVehiclePawn(pawn)) continue;
                if (ShouldSkipVfHullOnDefenseTeardown(pawn)) continue;
                VehicleFrameworkOutpostDissolveCompat.EmptyVehiclePawnForTransfer(pawn);
            }

            var toReturn = new List<Pawn>();
            allPawns = map.mapPawns.AllPawnsSpawned;
            for (int i = 0; i < allPawns.Count; i++)
            {
                Pawn pawn = allPawns[i];
                if (pawn == null || pawn.Destroyed || pawn.Dead) continue;
                if (pawn.Faction != Faction.OfPlayer) continue;
                if (borrowed.Contains(pawn)) continue;
                if (IsInterceptRrTagged(pawn)) continue;
                if (WD_TempEncounterAerialLeaveUtility.IsAliveEscapeeOffMap(pawn, map)) continue;
                if (ShouldSkipVfHullOnDefenseTeardown(pawn)) continue;
                if (!includeDowned && pawn.Downed) continue;
                toReturn.Add(pawn);
            }
            AppendUnspawnedVfTeardownOccupants(toReturn, borrowed, includeDowned);

            // Odyssey passenger shuttles are buildings, not pawns — salvage before map teardown.
            var shuttles = CollectExtraPassengerShuttles(map);

            for (int i = 0; i < toReturn.Count; i++)
            {
                Pawn pawn = toReturn[i];
                if (pawn == null || pawn.Destroyed) continue;
                if (pawn.Spawned) pawn.DeSpawn();
                pawn.holdingOwner?.Remove(pawn);
                if (pawn.Faction != Faction.OfPlayer)
                    pawn.SetFaction(Faction.OfPlayer);
            }

            for (int i = 0; i < shuttles.Count; i++)
            {
                Building_PassengerShuttle shuttle = shuttles[i];
                if (shuttle == null || shuttle.Destroyed) continue;
                shuttle.holdingOwner?.Remove(shuttle);
                if (shuttle.Spawned)
                    shuttle.DeSpawn(DestroyMode.Vanish);
            }

            if (toReturn.Count == 0)
            {
                // No carriers for a shuttle caravan — park any salvaged shuttles on the outpost.
                for (int i = 0; i < shuttles.Count; i++)
                {
                    Building_PassengerShuttle shuttle = shuttles[i];
                    if (shuttle == null || shuttle.Destroyed) continue;
                    outpost.StorePassengerShuttle(shuttle);
                }
                return 0;
            }

            Caravan caravan = CaravanMaker.MakeCaravan(toReturn, Faction.OfPlayer, outpost.Tile, true);
            if (caravan != null)
            {
                if (caravan.PawnsListForReading.Count == 0)
                {
                    caravan.Destroy();
                    for (int i = 0; i < shuttles.Count; i++)
                    {
                        Building_PassengerShuttle shuttle = shuttles[i];
                        if (shuttle == null || shuttle.Destroyed) continue;
                        outpost.StorePassengerShuttle(shuttle);
                    }
                    return 0;
                }

                if (shuttles.Count > 0)
                    OdysseyShuttleOutpostEstablishmentCompat.AttachStoredShuttlesToCaravan(caravan, shuttles);

                // Attach can no-op (already has a shuttle / no human carrier) — park leftovers on the outpost.
                for (int i = 0; i < shuttles.Count; i++)
                {
                    Building_PassengerShuttle shuttle = shuttles[i];
                    if (shuttle == null || shuttle.Destroyed) continue;
                    if (CaravanInventoryUtility.GetOwnerOf(caravan, shuttle) != null) continue;
                    outpost.StorePassengerShuttle(shuttle);
                }

                Messages.Message("TSA_WD_OutpostDefense_ExtraPawnsReturned".Translate(toReturn.Count, outpost.LabelCap), caravan, MessageTypeDefOf.PositiveEvent, false);
                return toReturn.Count;
            }

            for (int i = 0; i < shuttles.Count; i++)
            {
                Building_PassengerShuttle shuttle = shuttles[i];
                if (shuttle == null || shuttle.Destroyed) continue;
                outpost.StorePassengerShuttle(shuttle);
            }
            return 0;
        }

        /// <summary>
        /// Player Odyssey passenger shuttles still spawned on the temporary defense map.
        /// Must be collected before <see cref="QueueTemporaryMapRemoval"/> destroys them with the map.
        /// </summary>
        private static List<Building_PassengerShuttle> CollectExtraPassengerShuttles(Map map)
        {
            var result = new List<Building_PassengerShuttle>();
            if (!ModsConfig.OdysseyActive || map?.listerThings?.AllThings == null)
                return result;

            List<Thing> all = map.listerThings.AllThings;
            for (int i = 0; i < all.Count; i++)
            {
                Thing t = all[i];
                if (t == null || t.Destroyed) continue;
                if (t is not Building_PassengerShuttle shuttle) continue;
                if (shuttle.Faction != null && shuttle.Faction != Faction.OfPlayer) continue;
                result.Add(shuttle);
            }

            return result;
        }

        private void ResolveSharedOutpostRaid(bool attackerWon)
        {
            WorldObject_Traveler traveler = RecreateTransientTraveler();
            if (traveler == null) return;
            HashSet<WorldObject> skipAllyVirtualLoss = BuildRealSupportSkipSet();
            Raid_Simulated.ResolvePlayerOutpostRaidArrival(
                traveler,
                Find.World.GetComponent<WorldComponent_SpreadManager>(),
                attackerWon,
                suppressOutpostLetter: true,
                allowSkirmishRetry: true,
                skipAllyVirtualLoss: skipAllyVirtualLoss);
        }

        /// <summary>
        /// Concurrent maps still live: apply virtual losses but keep the outpost; respawn the column toward the hub.
        /// </summary>
        private void ResolveSharedOutpostRaidWithoutDestroy(bool attackerWon)
        {
            WorldObject_Traveler traveler = RecreateTransientTraveler();
            if (traveler == null) return;
            float restoredStrength = TravelerMapFightSurvivorUtility.ScaleStoredStrength(
                traveler.travelerStrength, latchedRemainingEnemyCombatants, latchedSpawnedEnemyCombatants);
            traveler.ApplyExternalStrength(restoredStrength);
            if (traveler.travelerStrength <= 0.01f)
                return;
            if (map != null && map.Tile.Valid)
                traveler.Tile = map.Tile;
            HashSet<WorldObject> skipAllyVirtualLoss = BuildRealSupportSkipSet();
            Raid_Simulated.ResolvePlayerOutpostRaidArrival(
                traveler,
                Find.World.GetComponent<WorldComponent_SpreadManager>(),
                attackerWon,
                suppressOutpostLetter: true,
                allowSkirmishRetry: false,
                skipAllyVirtualLoss: skipAllyVirtualLoss,
                preservePlayerOutpostDespiteAttackerWin: true);
        }

        private HashSet<WorldObject> BuildRealSupportSkipSet()
        {
            var set = new HashSet<WorldObject>();
            if (realSupportDonors == null) return set;
            for (int i = 0; i < realSupportDonors.Count; i++)
            {
                WorldObject_WD_Outpost donor = realSupportDonors[i];
                if (donor != null && !donor.Destroyed)
                    set.Add(donor);
            }
            return set;
        }

        /// <summary>Return surviving borrowed fighters to home outposts or the colony.</summary>
        private int ReturnBorrowedPawnsByHome()
        {
            RepairBorrowedHomesParity();
            List<Pawn> survivors = SurvivingBorrowedPawns();
            int returned = 0;
            for (int i = 0; i < survivors.Count; i++)
            {
                Pawn pawn = survivors[i];
                WorldObject home = ResolveBorrowedHome(pawn);
                if (home == null || home.Destroyed)
                    home = outpost;
                if (home == null || home.Destroyed) continue;

                WD_OutpostDefenseEncounterUtility.ReturnOneDefenderToHome(pawn, home, outpost);
                returned++;
            }

            // ManualDefenseActive cleared by TryClearManualDefenseActiveIfNoEncounters after all maps end.
            return returned;
        }

        private WorldObject ResolveBorrowedHome(Pawn pawn)
        {
            if (pawn == null || borrowedPawns == null || borrowedPawnHomes == null) return outpost;
            for (int i = 0; i < borrowedPawns.Count; i++)
            {
                if (borrowedPawns[i] != pawn) continue;
                if (i < borrowedPawnHomes.Count && borrowedPawnHomes[i] != null && !borrowedPawnHomes[i].Destroyed)
                    return borrowedPawnHomes[i];
                return outpost;
            }
            return outpost;
        }

        private void ReturnBorrowedStoredTransportByHome()
        {
            List<Pawn> survivors = SurvivingBorrowedStoredTransportPawns();
            for (int i = 0; i < survivors.Count; i++)
            {
                Pawn pawn = survivors[i];
                WorldObject_WD_Outpost home = ResolveStoreHome(
                    pawn, borrowedStoredTransportPawns, borrowedStoredTransportHomes);
                if (home == null || home.Destroyed) home = outpost;
                if (home == null || home.Destroyed) continue;
                if (pawn.Spawned) pawn.DeSpawn();
                home.ReturnManualDefenseStoredTransportPawns(new List<Pawn> { pawn });
            }
        }

        private void ReturnBorrowedMechanoidsByHome()
        {
            List<Pawn> survivors = SurvivingBorrowedMechanoids();
            for (int i = 0; i < survivors.Count; i++)
            {
                Pawn pawn = survivors[i];
                WorldObject_WD_Outpost home = ResolveStoreHome(
                    pawn, borrowedMechanoids, borrowedMechanoidHomes);
                if (home == null || home.Destroyed) home = outpost;
                if (home == null || home.Destroyed) continue;
                if (pawn.Spawned) pawn.DeSpawn();
                home.ReturnManualDefenseMechanoids(new List<Pawn> { pawn });
            }
        }

        private WorldObject_WD_Outpost ResolveStoreHome(
            Pawn pawn,
            List<Pawn> pawns,
            List<WorldObject_WD_Outpost> homes)
        {
            if (pawn == null || pawns == null || homes == null) return outpost;
            for (int i = 0; i < pawns.Count; i++)
            {
                if (pawns[i] != pawn) continue;
                if (i < homes.Count && homes[i] != null && !homes[i].Destroyed)
                    return homes[i];
                return outpost;
            }
            return outpost;
        }

        private void RepairStoreHomesParity(List<Pawn> pawns, List<WorldObject_WD_Outpost> homes)
        {
            if (pawns == null || homes == null) return;
            while (homes.Count < pawns.Count)
                homes.Add(outpost);
            while (homes.Count > pawns.Count)
                homes.RemoveAt(homes.Count - 1);
            for (int i = 0; i < homes.Count; i++)
            {
                if (homes[i] == null || homes[i].Destroyed)
                    homes[i] = outpost;
            }
        }

        private void RepairBorrowedHomesParity(bool logMismatch = false)
        {
            if (borrowedPawns == null) borrowedPawns = new List<Pawn>();
            if (borrowedPawnHomes == null) borrowedPawnHomes = new List<WorldObject>();
            if (realSupportDonors == null) realSupportDonors = new List<WorldObject_WD_Outpost>();

            bool mismatched = borrowedPawnHomes.Count != borrowedPawns.Count;
            if (mismatched && logMismatch)
                Log.Warning($"[TSA WD] Outpost defense borrowedPawnHomes length {borrowedPawnHomes.Count} != borrowedPawns {borrowedPawns.Count}; repairing with attacked outpost fallback.");

            while (borrowedPawnHomes.Count < borrowedPawns.Count)
                borrowedPawnHomes.Add(outpost);
            while (borrowedPawnHomes.Count > borrowedPawns.Count)
                borrowedPawnHomes.RemoveAt(borrowedPawnHomes.Count - 1);

            for (int i = 0; i < borrowedPawnHomes.Count; i++)
            {
                if (borrowedPawnHomes[i] == null || borrowedPawnHomes[i].Destroyed)
                {
                    if (logMismatch)
                        Log.Warning($"[TSA WD] Outpost defense missing home for borrowed pawn index {i}; falling back to attacked outpost.");
                    borrowedPawnHomes[i] = outpost;
                }
            }
        }

        private WorldObject_Traveler RecreateTransientTraveler()
        {
            WorldObjectDef def = travelerDef ?? DefDatabase<WorldObjectDef>.GetNamedSilentFail("TSA_WD_Traveler_Outpost_Raid");
            if (def == null) return null;
            var traveler = (WorldObject_Traveler)WorldObjectMaker.MakeWorldObject(def);
            traveler.SetFaction(enemyFaction);
            traveler.travelerStrength = travelerStrength;
            traveler.initialStrength = initialStrength > 0f ? initialStrength : travelerStrength;
            traveler.RestoreAttritionFloor(savedAttritionStrengthFloor, savedAttritionStrengthFloorCombatLowered);
            traveler.spawnTick = spawnTick > 0 ? spawnTick : Find.TickManager.TicksGame;
            traveler.mission = savedMission;
            traveler.originObject = savedOrigin;
            traveler.targetObject = outpost;
            traveler.raidOrderOutcome = raidOrderOutcome;
            traveler.alliedRaidOrderGoodwillPaid = alliedRaidOrderGoodwillPaid;
            traveler.alliedRaidOrderGoodwillRefunded = alliedRaidOrderGoodwillRefunded;
            traveler.raidAttackerList = raidAttackerList != null ? new List<WorldObject>(raidAttackerList) : new List<WorldObject>();
            traveler.raidAttackerDetails = raidAttackerDetails != null ? new List<string>(raidAttackerDetails) : new List<string>();
            traveler.raidAttackerForceRows = RaidForceLogRow.CloneList(raidAttackerForceRows);
            traveler.raidDefenderForceRows = RaidForceLogRow.CloneList(raidDefenderForceRows);
            traveler.contributionFactors = new Dictionary<WorldObject, float>();
            if (contributionKeys != null && contributionValues != null)
            {
                int count = System.Math.Min(contributionKeys.Count, contributionValues.Count);
                for (int i = 0; i < count; i++)
                {
                    if (contributionKeys[i] != null)
                        traveler.contributionFactors[contributionKeys[i]] = contributionValues[i];
                }
            }
            return traveler;
        }

        public override void MapRemoved()
        {
            base.MapRemoved();
            if (resolved) return;
            if (IsWithinPostLoadGrace()) return;

            // Mid-flee map kill: treat as defeat, do not restore escapees into the outpost.
            if (playerFled || aerialLeaveInProgress)
            {
                if (!resolved)
                {
                    resolved = true;
                    encounterActive = false;
                    aerialLeaveInProgress = false;
                    CollectAndEmptyRemainingPlayerVfHullsOnDefenseMap();
                    ReturnInterceptRrPawns();
                    ReturnExtraPlayerPawnsAsCaravan(includeDowned: false);
                    KillRemainingBorrowedPawns();
                    KillRemainingBorrowedStoredTransportPawns();
                    KillRemainingBorrowedMechanoids();
                    TryClearManualDefenseActiveIfNoEncounters(outpost);
                    if (outpost != null && !outpost.Destroyed && CountActiveEncountersFor(outpost) > 0)
                        ResolveSharedOutpostRaidWithoutDestroy(attackerWon: true);
                    else
                        ResolveSharedOutpostRaid(attackerWon: true);
                }
                return;
            }

            if (!encounterActive) return;
            AbortEncounterRestoreDefenders("map removed before encounter resolved");
        }

        private void QueueTemporaryMapRemoval()
        {
            if (mapRemovalQueued || map == null) return;
            mapRemovalQueued = true;
            Map mapToRemove = map;
            MapParent parent = mapToRemove.Parent;

            LongEventHandler.QueueLongEvent(delegate
            {
                WD_OutpostDefenseMapUtility.ClearSettlementCenter(mapToRemove);
                if (mapToRemove != null && Current.Game.Maps.Contains(mapToRemove))
                    Current.Game.DeinitAndRemoveMap(mapToRemove, false);
                if (parent != null && !parent.Destroyed)
                    parent.Destroy();
            }, "GeneratingArea", false, null);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Defs.Look(ref travelerDef, "travelerDef");
            Scribe_References.Look(ref enemyFaction, "enemyFaction");
            Scribe_Values.Look(ref travelerStrength, "travelerStrength", 0f);
            Scribe_Values.Look(ref initialStrength, "initialStrength", 0f);
            Scribe_Values.Look(ref savedAttritionStrengthFloor, "savedAttritionStrengthFloor", -1f);
            Scribe_Values.Look(ref savedAttritionStrengthFloorCombatLowered, "savedAttritionStrengthFloorCombatLowered", false);
            Scribe_Values.Look(ref latchedSpawnedEnemyCombatants, "latchedSpawnedEnemyCombatants", 0);
            Scribe_Values.Look(ref latchedRemainingEnemyCombatants, "latchedRemainingEnemyCombatants", 0);
            Scribe_Values.Look(ref spawnTick, "spawnTick", 0);
            Scribe_Values.Look(ref savedMission, "savedMission", TravelerMission.Raid);
            Scribe_Values.Look(ref raidOrderOutcome, "raidOrderOutcome", RaidOrderOutcome.PlayerOutpostConquestMenu);
            Scribe_Values.Look(ref alliedRaidOrderGoodwillPaid, "alliedRaidOrderGoodwillPaid", 0);
            Scribe_Values.Look(ref alliedRaidOrderGoodwillRefunded, "alliedRaidOrderGoodwillRefunded", false);
            Scribe_References.Look(ref savedOrigin, "savedOrigin");
            Scribe_References.Look(ref outpost, "outpost");
            Scribe_Collections.Look(ref raidAttackerList, "raidAttackerList", LookMode.Reference);
            Scribe_Collections.Look(ref raidAttackerDetails, "raidAttackerDetails", LookMode.Value);
            Scribe_Collections.Look(ref raidAttackerForceRows, "raidAttackerForceRows", LookMode.Deep);
            Scribe_Collections.Look(ref raidDefenderForceRows, "raidDefenderForceRows", LookMode.Deep);
            Scribe_Collections.Look(ref contributionKeys, "contributionKeys", LookMode.Reference);
            Scribe_Collections.Look(ref contributionValues, "contributionValues", LookMode.Value);
            Scribe_Collections.Look(ref borrowedPawns, "borrowedPawns", LookMode.Reference);
            Scribe_Collections.Look(ref borrowedPawnHomes, "borrowedPawnHomes", LookMode.Reference);
            Scribe_Collections.Look(ref realSupportDonors, "realSupportDonors", LookMode.Reference);
            Scribe_Collections.Look(ref borrowedStoredTransportPawns, "borrowedStoredTransportPawns", LookMode.Reference);
            Scribe_Collections.Look(ref borrowedStoredTransportHomes, "borrowedStoredTransportHomes", LookMode.Reference);
            Scribe_Collections.Look(ref borrowedMechanoids, "borrowedMechanoids", LookMode.Reference);
            Scribe_Collections.Look(ref borrowedMechanoidHomes, "borrowedMechanoidHomes", LookMode.Reference);
            Scribe_Collections.Look(ref interceptRrPawns, "interceptRrPawns", LookMode.Reference);
            Scribe_References.Look(ref interceptRrOrigin, "interceptRrOrigin");
            Scribe_Values.Look(ref encounterActive, "encounterActive", false);
            Scribe_Values.Look(ref resolved, "resolved", false);
            Scribe_Values.Look(ref aerialLeaveInProgress, "aerialLeaveInProgress", false);
            Scribe_Values.Look(ref playerFled, "playerFled", false);
            Scribe_Values.Look(ref mapRemovalQueued, "mapRemovalQueued", false);
            Scribe_Values.Look(ref startTick, "startTick", -1);
            Scribe_Values.Look(ref raidLaunched, "raidLaunched", false);
            Scribe_Values.Look(ref raidLaunchedTick, "raidLaunchedTick", -1);
            Scribe_Values.Look(ref raidThreatSeen, "raidThreatSeen", false);
            Scribe_Values.Look(ref raidInboundSeen, "raidInboundSeen", false);
            Scribe_Values.Look(ref raidArrivalTick, "raidArrivalTick", -1);
            Scribe_Values.Look(ref pendingRaidPoints, "pendingRaidPoints", 0f);

            if (raidAttackerList == null) raidAttackerList = new List<WorldObject>();
            if (raidAttackerDetails == null) raidAttackerDetails = new List<string>();
            if (raidAttackerForceRows == null) raidAttackerForceRows = new List<RaidForceLogRow>();
            if (raidDefenderForceRows == null) raidDefenderForceRows = new List<RaidForceLogRow>();
            if (contributionKeys == null) contributionKeys = new List<WorldObject>();
            if (contributionValues == null) contributionValues = new List<float>();
            if (borrowedPawns == null) borrowedPawns = new List<Pawn>();
            if (borrowedPawnHomes == null) borrowedPawnHomes = new List<WorldObject>();
            if (realSupportDonors == null) realSupportDonors = new List<WorldObject_WD_Outpost>();
            if (borrowedStoredTransportPawns == null) borrowedStoredTransportPawns = new List<Pawn>();
            if (borrowedStoredTransportHomes == null) borrowedStoredTransportHomes = new List<WorldObject_WD_Outpost>();
            if (borrowedMechanoids == null) borrowedMechanoids = new List<Pawn>();
            if (borrowedMechanoidHomes == null) borrowedMechanoidHomes = new List<WorldObject_WD_Outpost>();
            if (interceptRrPawns == null) interceptRrPawns = new List<Pawn>();
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                RepairBorrowedHomesParity(logMismatch: true);
                RepairStoreHomesParity(borrowedStoredTransportPawns, borrowedStoredTransportHomes);
                RepairStoreHomesParity(borrowedMechanoids, borrowedMechanoidHomes);
            }
            if (Scribe.mode == LoadSaveMode.PostLoadInit && encounterActive && !resolved)
            {
                postLoadGraceUntilTick = Find.TickManager.TicksGame + 300;
                startTick = Find.TickManager.TicksGame;
                if (!raidLaunched && raidArrivalTick >= 0)
                    raidArrivalRealtime = Time.realtimeSinceStartup + 15f;
                if (raidLaunched)
                {
                    if (AnyInboundRaidThreat())
                        raidInboundSeen = true;
                    // Only living hostiles arm victory — never inbound pods alone.
                    if (GenHostility.AnyHostileActiveThreatToPlayer(map, true))
                        raidThreatSeen = true;
                }
            }

            if (Scribe.mode == LoadSaveMode.PostLoadInit && playerFled && !resolved)
            {
                postLoadGraceUntilTick = Find.TickManager.TicksGame + 300;
                // Craft may already be gone after load — finish defeat when safe.
                TryFinishFleeDefeatIfSafe();
            }
        }
    }
}
