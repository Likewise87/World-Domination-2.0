using System;
using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace TSA_WorldDomination
{
    public class WD_MapComponent_CaravanClash : MapComponent
    {
        private WorldObjectDef travelerDef;
        private Faction enemyFaction;
        private float travelerStrength;
        private int destinationTileId = -1;
        private string travelerLabel;

        private TravelerMission savedMission = TravelerMission.Expansion;
        private WorldObject savedOrigin;
        private WorldObject savedTarget;

        /// <summary>Type-change Path B safety net (encounters should be gated off).</summary>
        public int RetargetOutpostIfMatches(WorldObject_WD_Outpost oldOutpost, WorldObject_WD_Outpost newOutpost)
        {
            if (oldOutpost == null || newOutpost == null) return 0;
            int n = 0;
            if (ReferenceEquals(savedOrigin, oldOutpost))
            {
                savedOrigin = newOutpost;
                n++;
            }
            if (ReferenceEquals(savedTarget, oldOutpost))
            {
                savedTarget = newOutpost;
                n++;
            }
            if (ReferenceEquals(savedOriginalTarget, oldOutpost))
            {
                savedOriginalTarget = newOutpost;
                n++;
            }
            if (ReferenceEquals(savedPreTurretDetourTarget, oldOutpost))
            {
                savedPreTurretDetourTarget = newOutpost;
                n++;
            }
            return n;
        }
        private float savedInitialStrength;
        private float savedAttritionStrengthFloor = -1f;
        private bool savedAttritionStrengthFloorCombatLowered;
        private int latchedSpawnedEnemyCombatants;
        private int latchedRemainingEnemyCombatants;
        private bool savedPackUpRequiresRefound;
        private string savedPackUpOriginLabel;
        private int savedMassRelocationDestTile = -1;
        private SettlementTier savedMassRelocationTier = SettlementTier.T1;
        private float savedMassRelocationDefensiveStrength;
        private bool savedIsDesperationRaid;
        private bool savedIsInvasionRaid;
        private int savedDesperationGroupId;
        private int savedDesperationExpectedCount;
        private int savedDesperationArrivedCount;
        private int savedDesperationWaitUntilTick = -1;
        private bool savedDesperationIsHost;
        private int savedDesperationAggressorFactionId = -1;
        private int savedIntelTrackId;
        private float savedIntelAssessedDefTotal = -1f;
        private bool savedIsNimbleScout;
        private int savedScoutExtraWaypointsLeft;
        private int savedPlayerScoutExpireTick = -1;
        private List<int> savedScoutWaypointQueue;
        private WorldObject savedOriginalTarget;
        private RaidLaunchTargetKind savedCachedTargetKind = RaidLaunchTargetKind.NPC;
        private bool savedIsTurretDetour;
        private WorldObject savedPreTurretDetourTarget;
        private bool goodwillGrantedOnWin;
        private List<int> savedTrenchResolvedOwnerIds = new List<int>();

        private bool encounterActive = false;
        private bool playerHasWon = false;
        /// <summary>
        /// Latched when no effective enemy threats remain (dead/downed/PanicFlee). Survives reform before
        /// <see cref="playerHasWon"/> is set so MapRemoved does not respawn the traveler.
        /// </summary>
        private bool enemiesBroken = false;
        /// <summary>
        /// Player fled via aerial/shuttle. Traveler already respawned;
        /// Ambush teardown waits until escape craft leaves this map.
        /// </summary>
        private bool playerFled = false;
        /// <summary>
        /// Player shuttle/VF launch started from this Ambush but may still be mid-skyfaller.
        /// Suppresses wipe/teardown if the last ground fighter dies before the craft leaves.
        /// </summary>
        private bool aerialLeaveInProgress = false;
        private int startTick = -1;
        private bool leftoversDiscarded = false;
        // Legacy; scribe only — old loot dialog path removed; player uses vanilla reform caravan.
        private bool lootResolved = false;
        /// <summary>Prevents stacking multiple Ambush teardown long-events (flee Phase B retries).</summary>
        private bool fleeTeardownQueued = false;
        /// <summary>True when this clash map was opened on a tile that still has a player AT Turret.</summary>
        private bool foughtOnPlayerAtTurret;

        private List<Pawn> interceptRrPawns = new List<Pawn>();
        private WorldObject interceptRrOrigin;
        /// <summary>Per-pawn home when a colony trench fight mixes colony and support-outpost pawns. Missing = <see cref="interceptRrOrigin"/>.</summary>
        private Dictionary<Pawn, WorldObject> interceptPawnHomes = new Dictionary<Pawn, WorldObject>();
        private List<Pawn> interceptPawnHomesKeys;
        private List<WorldObject> interceptPawnHomesValues;

        /// <summary>True only while the interception raid incident is executing; not saved.</summary>
        public bool InterceptionRaidPending { get; set; }

        /// <summary>Clash map generated with <c>WD_BridgeClash</c> (water + granite bridge). Not saved; Ambush is temporary.</summary>
        public bool IsBridgeClash { get; set; }

        /// <summary>For ForceRaidDirection / other mods: do not steer this raid; WD sets spawn or encounter is active.</summary>
        public bool ShouldSkipExternalRaidSteering => InterceptionRaidPending || encounterActive;

        /// <summary>
        /// Mid-fight: block drafted map-edge auto-caravan exit. Cleared after WD victory so vanilla
        /// <see cref="FormCaravanComp"/> reform caravan remains available. Stays blocked after aerial flee
        /// until Ambush teardown (no edge reform while escape craft is still on the map).
        /// </summary>
        public bool BlocksPlayerEdgeExit => (encounterActive || playerFled || aerialLeaveInProgress) && !playerHasWon;

        /// <summary>True after WD victory latch (reform caravan may leave).</summary>
        public bool PlayerHasWon => playerHasWon;

        /// <summary>True while a WD caravan/camp/bridge clash fight is active (mech control bypass gate).</summary>
        public bool EncounterActive => encounterActive;

        /// <summary>RR / colony-trench intercept origin registered via <see cref="RegisterInterceptRrDrop"/>.</summary>
        public bool IsInterceptOrigin(WorldObject origin) =>
            origin != null && interceptRrOrigin != null && ReferenceEquals(interceptRrOrigin, origin);

        /// <summary>
        /// Won WD Ambush clash on this tile (for reform caravan ambush target re-stamp).
        /// Prefers Ambush parents; falls back to any won clash tracker on the tile.
        /// </summary>
        public static WD_MapComponent_CaravanClash FindWonClashOnTile(PlanetTile tile)
        {
            if (!tile.Valid) return null;
            var maps = Current.Game?.Maps;
            if (maps == null) return null;
            WD_MapComponent_CaravanClash fallback = null;
            for (int i = 0; i < maps.Count; i++)
            {
                Map m = maps[i];
                if (m == null || m.Tile != tile) continue;
                WD_MapComponent_CaravanClash clash = m.GetComponent<WD_MapComponent_CaravanClash>();
                if (clash == null || !clash.playerHasWon) continue;
                MapParent parent = m.Parent;
                if (parent != null && !parent.Destroyed && parent.def == WorldObjectDefOf.Ambush)
                    return clash;
                fallback ??= clash;
            }
            return fallback;
        }

        /// <summary>Clash running on a persistent player Camp map (not a temporary Ambush site).</summary>
        public bool IsCampClash =>
            map?.Parent != null
            && !map.Parent.Destroyed
            && Outpost_EstablishmentRequirements.IsActiveCamp(map.Parent);

        /// <summary>
        /// Colony trench Fight Ambush (trench corridor layout). Outpost trenches use
        /// <see cref="WD_MapComponent_OutpostDefense"/> instead.
        /// </summary>
        public bool IsColonyTrenchClash =>
            !IsCampClash && map?.GetComponent<MapComponent_WdTrenchClashLayout>() != null;

        public WD_MapComponent_CaravanClash(Map map) : base(map) { }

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

        public void SetInterceptPawnHome(Pawn pawn, WorldObject home)
        {
            if (pawn == null || home == null) return;
            interceptPawnHomes ??= new Dictionary<Pawn, WorldObject>();
            interceptPawnHomes[pawn] = home;
        }

        public WorldObject GetInterceptPawnHome(Pawn pawn)
        {
            if (pawn != null && interceptPawnHomes != null
                && interceptPawnHomes.TryGetValue(pawn, out WorldObject home) && home != null)
                return home;
            return interceptRrOrigin;
        }

        /// <summary>Live tagged pawns whose home is <paramref name="home"/>.</summary>
        public void AppendPawnsWithHome(WorldObject home, List<Pawn> into)
        {
            if (home == null || into == null || interceptRrPawns == null) return;
            for (int i = 0; i < interceptRrPawns.Count; i++)
            {
                Pawn p = interceptRrPawns[i];
                if (p == null || p.Destroyed || p.Dead) continue;
                if (ReferenceEquals(GetInterceptPawnHome(p), home))
                    into.Add(p);
            }
        }

        public void MarkHomeColoniesDirty()
        {
            ColonyStrengthPool.MarkDirty(ColonyStrengthPool.CompFor(interceptRrOrigin));
            if (interceptPawnHomes == null) return;
            foreach (var kv in interceptPawnHomes)
                ColonyStrengthPool.MarkDirty(ColonyStrengthPool.CompFor(kv.Value));
        }

        /// <summary>Ambush teardown only. Camp clashes keep tagged pawns on the persistent map.</summary>
        public void ReturnInterceptRrPawnsIfTempMap()
        {
            if (IsCampClash) return;
            if (interceptRrPawns == null || interceptRrPawns.Count == 0) return;
            int tile = map != null && map.Tile.Valid ? map.Tile.tileId : -1;
            WdRrInterceptDropUtility.ReturnPawnsByHome(interceptRrOrigin, interceptRrPawns, interceptPawnHomes, tile);
            interceptRrPawns.Clear();
            interceptPawnHomes?.Clear();
            interceptRrOrigin = null;
        }

        /// <summary>Return tagged pawns whose home is a live player outpost (not the colony); leaves the rest tagged.</summary>
        private void ReturnOutpostHomedPawns()
        {
            if (interceptRrPawns == null || interceptPawnHomes == null || interceptPawnHomes.Count == 0) return;
            var byOutpost = new Dictionary<WorldObject_WD_Outpost, List<Pawn>>();
            for (int i = interceptRrPawns.Count - 1; i >= 0; i--)
            {
                Pawn p = interceptRrPawns[i];
                if (p == null) continue;
                if (!(GetInterceptPawnHome(p) is WorldObject_WD_Outpost home) || home.Destroyed) continue;
                if (!byOutpost.TryGetValue(home, out List<Pawn> list))
                    byOutpost[home] = list = new List<Pawn>();
                list.Add(p);
                interceptRrPawns.RemoveAt(i);
                interceptPawnHomes.Remove(p);
            }
            foreach (KeyValuePair<WorldObject_WD_Outpost, List<Pawn>> kv in byOutpost)
                WdRrInterceptDropUtility.ReturnSupportPawnsToOutpost(kv.Key, kv.Value);
        }

        /// <summary>Colony trench intercept win: loot, homecoming, captives, or orphan caravan if the colony is gone.</summary>
        private bool TryFinishColonyTrenchInterceptVictory()
        {
            if (!(interceptRrOrigin is Settlement colony) || colony.Faction != Faction.OfPlayer)
                return false;

            bool colonyLive = !colony.Destroyed && colony.Map != null;

            if (!colonyLive)
            {
                int tile = map != null && map.Tile.Valid ? map.Tile.tileId : colony.Tile.tileId;
                ReturnOutpostHomedPawns();
                var caravanBody = new List<Pawn>();
                CollectOrphanCaravanPawns(caravanBody);
                if (caravanBody.Count > 0 && tile >= 0 && Find.WorldGrid.InBounds(tile))
                {
                    CaravanMaker.MakeCaravan(caravanBody, Faction.OfPlayer, tile, true);
                    Find.LetterStack.ReceiveLetter(
                        "TSA_WD_ColonyTrench_OrphanCaravanLabel".Translate(),
                        "TSA_WD_ColonyTrench_OrphanCaravanText".Translate(caravanBody.Count.ToString()),
                        LetterDefOf.NeutralEvent,
                        new LookTargets(caravanBody));
                }

                interceptRrPawns?.Clear();
                interceptPawnHomes?.Clear();
                interceptRrOrigin = null;
                return true;
            }

            ColonyTrenchLootUtility.TransferAmbushLootToColony(colony, map);

            int captives = ColonyTrenchDefenseUtility.HarvestCaptivesFromClashMap(colony, map);

            int returning = 0;
            if (interceptRrPawns != null)
            {
                for (int i = 0; i < interceptRrPawns.Count; i++)
                {
                    Pawn p = interceptRrPawns[i];
                    if (p != null && !p.Destroyed && !p.Dead)
                        returning++;
                }
            }

            ReturnInterceptRrPawnsIfTempMap();

            string captiveSuffix = captives > 0
                ? "\n\n" + "TSA_WD_ColonyTrench_FightWonCaptivesExtra".Translate(captives.ToString())
                : "";
            Find.LetterStack.ReceiveLetter(
                "TSA_WD_ColonyTrench_FightWonLabel".Translate(),
                "TSA_WD_ColonyTrench_FightWonText".Translate(returning.ToString()) + captiveSuffix,
                LetterDefOf.PositiveEvent,
                colony);

            return true;
        }

        private void CollectOrphanCaravanPawns(List<Pawn> into)
        {
            if (into == null) return;
            Faction player = Faction.OfPlayer;

            if (interceptRrPawns != null)
            {
                for (int i = 0; i < interceptRrPawns.Count; i++)
                {
                    Pawn p = interceptRrPawns[i];
                    if (p == null || p.Destroyed || p.Dead) continue;
                    if (p.Spawned) p.DeSpawn();
                    p.holdingOwner?.Remove(p);
                    if (!p.IsPrisonerOfColony && p.Faction != player)
                        p.SetFaction(player);
                    into.Add(p);
                }
            }

            if (map?.mapPawns?.AllPawnsSpawned == null) return;
            IReadOnlyList<Pawn> all = map.mapPawns.AllPawnsSpawned;
            for (int i = 0; i < all.Count; i++)
            {
                Pawn pawn = all[i];
                if (!OutpostPrisonerUtility.IsManualDefenseCapturable(pawn, player))
                    continue;
                if (pawn.Spawned) pawn.DeSpawn();
                pawn.holdingOwner?.Remove(pawn);
                if (pawn.guest != null)
                    pawn.guest.SetGuestStatus(player, GuestStatus.Prisoner);
                if (!into.Contains(pawn))
                    into.Add(pawn);
            }
        }

        /// <summary>True when this tile already has a loaded temporary Ambush map hosting a WD caravan clash.</summary>
        public static bool TileHasBusyCaravanClashAmbush(PlanetTile tile)
        {
            if (!tile.Valid) return false;
            var maps = Current.Game?.Maps;
            if (maps == null) return false;
            for (int i = 0; i < maps.Count; i++)
            {
                Map m = maps[i];
                if (m == null || m.Tile != tile) continue;
                MapParent parent = m.Parent;
                if (parent == null || parent.Destroyed || parent.def != WorldObjectDefOf.Ambush) continue;
                if (m.GetComponent<WD_MapComponent_CaravanClash>() != null)
                    return true;
            }
            return false;
        }

        /// <summary>True while a Camp clash on this tile is still fighting or mid aerial-flee cleanup.</summary>
        public static bool TileHasBusyCampClash(PlanetTile tile)
        {
            if (!tile.Valid) return false;
            var maps = Current.Game?.Maps;
            if (maps == null) return false;
            for (int i = 0; i < maps.Count; i++)
            {
                Map m = maps[i];
                if (m == null || m.Tile != tile) continue;
                MapParent parent = m.Parent;
                if (parent == null || parent.Destroyed) continue;
                if (!Outpost_EstablishmentRequirements.IsActiveCamp(parent)) continue;
                WD_MapComponent_CaravanClash clash = m.GetComponent<WD_MapComponent_CaravanClash>();
                if (clash == null) continue;
                if (clash.encounterActive || clash.playerFled)
                    return true;
            }
            return false;
        }

        public static bool TileHasBusyCampClash(int tileId)
        {
            if (tileId < 0) return false;
            PlanetLayer surface = Find.WorldGrid?.Surface;
            if (surface == null) return false;
            return TileHasBusyCampClash(new PlanetTile(tileId, surface));
        }

        public void StoreAndDestroyTraveler(WorldObject_Traveler traveler)
        {
            this.travelerDef = traveler.def;
            this.enemyFaction = traveler.Faction;
            this.travelerStrength = traveler.travelerStrength;
            traveler.EnsureAttritionStrengthFloor();
            this.savedAttritionStrengthFloor = traveler.attritionStrengthFloor;
            this.savedAttritionStrengthFloorCombatLowered = traveler.attritionStrengthFloorCombatLowered;
            this.latchedSpawnedEnemyCombatants = 0;
            this.latchedRemainingEnemyCombatants = 0;
            savedTrenchResolvedOwnerIds.Clear();
            if (traveler.trenchResolvedOwnerIds != null)
                savedTrenchResolvedOwnerIds.AddRange(traveler.trenchResolvedOwnerIds);
            this.destinationTileId = (traveler.pather != null && traveler.pather.destTile != PlanetTile.Invalid)
                ? traveler.pather.destTile.tileId
                : -1;
            this.travelerLabel = traveler.Label;
            this.savedMission = traveler.mission;
            this.savedOrigin = traveler.originObject;
            this.savedTarget = traveler.targetObject;
            this.savedInitialStrength = traveler.initialStrength;
            this.savedPackUpRequiresRefound = traveler.packUpRequiresRefound;
            this.savedPackUpOriginLabel = traveler.packUpOriginLabel;
            this.savedMassRelocationDestTile = traveler.massRelocationDestTile;
            this.savedMassRelocationTier = traveler.massRelocationTier;
            this.savedMassRelocationDefensiveStrength = traveler.massRelocationDefensiveStrength;
            this.savedIsDesperationRaid = traveler.isDesperationRaid;
            this.savedIsInvasionRaid = traveler.isInvasionRaid;
            this.savedDesperationGroupId = traveler.desperationGroupId;
            this.savedDesperationExpectedCount = traveler.desperationExpectedCount;
            this.savedDesperationArrivedCount = traveler.desperationArrivedCount;
            this.savedDesperationWaitUntilTick = traveler.desperationWaitUntilTick;
            this.savedDesperationIsHost = traveler.desperationIsHost;
            this.savedDesperationAggressorFactionId = traveler.desperationAggressorFactionId;
            this.savedIntelTrackId = traveler.intelTrackId;
            this.savedIntelAssessedDefTotal = traveler.intelAssessedDefTotal;
            this.savedIsNimbleScout = traveler.isNimbleScout;
            this.savedScoutExtraWaypointsLeft = traveler.scoutExtraWaypointsLeft;
            this.savedPlayerScoutExpireTick = traveler.playerScoutExpireTick;
            this.savedScoutWaypointQueue = traveler.scoutWaypointQueue != null
                ? new List<int>(traveler.scoutWaypointQueue)
                : null;
            this.savedOriginalTarget = traveler.originalTargetObject;
            this.savedCachedTargetKind = traveler.cachedTargetKind;
            this.savedIsTurretDetour = traveler.isTurretDetour;
            this.savedPreTurretDetourTarget = traveler.preTurretDetourTarget;
            this.goodwillGrantedOnWin = false;

            this.encounterActive = true;
            this.startTick = Find.TickManager.TicksGame;
            this.leftoversDiscarded = false;
            this.lootResolved = false;
            this.playerHasWon = false;
            this.enemiesBroken = false;
            this.playerFled = false;
            this.aerialLeaveInProgress = false;
            this.fleeTeardownQueued = false;
            this.foughtOnPlayerAtTurret = AtTurretUtility.TileHasPlayerAtTurret(map.Tile.tileId);

            WDVerbose.Msg($"[TSA WD] Data saved for {travelerLabel}. Original destroyed.");
            traveler.Destroy();
        }

        public override void MapComponentTick()
        {
            if (playerHasWon)
                return;

            if (playerFled)
            {
                if (Find.TickManager.TicksGame % 60 == 0)
                    TryFinishFleeTeardownIfSafe();
                return;
            }

            if (!encounterActive) return;

            if (Find.TickManager.TicksGame % 60 == 0)
            {
                LatchEnemyCombatants();
                // Launch started; ground force wiped mid-skyfaller — latch flee once craft is off-map.
                if (aerialLeaveInProgress
                    && !PlayerForceStillFightingForFlee()
                    && !WD_TempEncounterAerialLeaveUtility.AnyEscapedSurvivorsStillOnThisMap(map)
                    && ThreatExists())
                {
                    ResolvePlayerFledClashPhaseA();
                    TryFinishFleeTeardownIfSafe();
                    return;
                }

                CheckEncounterState();
            }
        }

        private void CheckEncounterState()
        {
            bool threatExists = ThreatExists();
            bool inboundHostile = WD_TempEncounterAerialLeaveUtility.AnyInboundRaidThreat(map);
            if (!threatExists && !inboundHostile)
                enemiesBroken = true;

            bool playerContending = PlayerForceStillContending();

            if (!threatExists && !inboundHostile && playerContending)
            {
                if (Find.TickManager.TicksGame > startTick + 600)
                {
                    WDVerbose.Msg($"[TSA WD] Victory detected for {travelerLabel}.");
                    playerHasWon = true;
                    encounterActive = false;
                    aerialLeaveInProgress = false;
                    NpcRaidKillGoodwillUtility.TryRewardFromSnapshot(
                        enemyFaction,
                        travelerStrength,
                        savedTarget,
                        savedOriginalTarget,
                        savedCachedTargetKind,
                        savedIsTurretDetour,
                        savedPreTurretDetourTarget,
                        ref goodwillGrantedOnWin);
                    if (IsCampClash)
                        DiscardEncounterLeftovers();
                    else if (!TryFinishColonyTrenchInterceptVictory())
                        ReturnInterceptRrPawnsIfTempMap();
                    string victoryKey = IsCampClash
                        ? "TSA_WD_CampClashVictory"
                        : (IsColonyTrenchClash ? "TSA_WD_ColonyTrenchClashVictory" : "TSA_WD_InterceptionVictory");
                    Messages.Message(victoryKey.Translate(), MessageTypeDefOf.PositiveEvent);
                }
                return;
            }

            if (!playerContending && (threatExists || inboundHostile))
            {
                // Boarded / launching: suppress wipe. Lose only when craft has left (or leave hooks fire).
                if (AnyPlayerClashSurvivorsEscaped() || aerialLeaveInProgress)
                    return;

                LatchEnemyCombatants();
                RespawnNewTraveler(fled: false);
                ReturnInterceptRrPawnsIfTempMap();
                ExecuteAllDownedPlayerPawns();
                DiscardEncounterLeftovers();
                if (!IsCampClash)
                    QueueAmbushEncounterMapTeardown();
            }
        }

        private bool ThreatExists()
        {
            // Same rule for trader and raid clashes: dead/downed/PanicFlee are not threats.
            // (GenHostility(..., countDowned: true) would keep downed animals blocking victory.)
            return AnyLivingCaravanFactionPawnThreat();
        }

        /// <summary>
        /// Successful launch from this Ambush map. Marks leave-in-progress immediately so a mid-launch
        /// ground wipe cannot tear down the map under the skyfaller. Full flee only if no standing/inbound force.
        /// </summary>
        public void NotifyPossibleAerialLeave()
        {
            if (playerHasWon) return;
            if (playerFled) return;
            if (!encounterActive) return;

            aerialLeaveInProgress = true;

            if (!ThreatExists()) return;
            if (PlayerForceStillFightingForFlee()) return;

            ResolvePlayerFledClashPhaseA();
        }

        /// <summary>
        /// World airborne spawned from this clash tile (VF aerial / TravellingTransporters).
        /// No-op if a standing/inbound player force remains on the Ambush (partial shuttle evacuate).
        /// </summary>
        public void NotifyAirborneSurvivorsLeftThisClash()
        {
            if (playerHasWon)
            {
                aerialLeaveInProgress = false;
                if (!PlayerForceStillFightingForFlee())
                    TryFinishAmbushCleanupIfCraftGone();
                return;
            }
            if (encounterActive)
            {
                // Some left by air, some still fighting — keep the clash map alive.
                if (PlayerForceStillFightingForFlee())
                {
                    aerialLeaveInProgress = false;
                    return;
                }

                aerialLeaveInProgress = false;

                // Enemies already cleared while boarding/leaving: win, do not respawn traveler.
                if (enemiesBroken || (!ThreatExists() && !WD_TempEncounterAerialLeaveUtility.AnyInboundRaidThreat(map)))
                {
                    playerHasWon = true;
                    encounterActive = false;
                }
                else
                    ResolvePlayerFledClashPhaseA();
            }
            else
                aerialLeaveInProgress = false;

            if (playerFled)
                TryFinishFleeTeardownIfSafe();
            else if (playerHasWon)
                TryFinishAmbushCleanupIfCraftGone();
        }

        public static WD_MapComponent_CaravanClash FindClashNeedingAerialFleeOnTile(int tileId)
        {
            if (tileId < 0) return null;
            var maps = Current.Game?.Maps;
            if (maps == null) return null;
            for (int i = 0; i < maps.Count; i++)
            {
                Map m = maps[i];
                if (m == null || !m.Tile.Valid || m.Tile.tileId != tileId) continue;
                MapParent parent = m.Parent;
                if (parent == null || parent.Destroyed || parent.def != WorldObjectDefOf.Ambush) continue;
                WD_MapComponent_CaravanClash clash = m.GetComponent<WD_MapComponent_CaravanClash>();
                if (clash == null) continue;
                if (clash.playerHasWon) continue;
                if (!clash.encounterActive && !clash.playerFled) continue;
                return clash;
            }
            return null;
        }

        public static void NotifyWorldAirborneFromStartTile(int startTileId)
            => WD_TempEncounterAerialLeaveUtility.NotifyWorldAirborneFromStartTile(startTileId);

        public static void NotifyPossibleAerialLeaveFromMap(Map map)
            => WD_TempEncounterAerialLeaveUtility.NotifyPossibleAerialLeaveFromMap(map);

        public static int TryGetTravellingTransportersStartTileId(TravellingTransporters pods)
            => WD_TempEncounterAerialLeaveUtility.TryGetTravellingTransportersStartTileId(pods);

        private void ResolvePlayerFledClashPhaseA()
        {
            if (playerFled || playerHasWon) return;
            if (!encounterActive) return;

            WDVerbose.Msg($"[TSA WD] Aerial/shuttle flee Phase A for {travelerLabel}.");
            LatchEnemyCombatants();
            RespawnNewTraveler(fled: true);
            playerFled = true;
            ReturnInterceptRrPawnsIfTempMap();
            ExecuteAllDownedPlayerPawns();
        }

        private void TryFinishFleeTeardownIfSafe()
        {
            if (!playerFled || playerHasWon) return;
            if (PlayerForceStillFightingForFlee()) return;
            if (aerialLeaveInProgress || WD_TempEncounterAerialLeaveUtility.AnyEscapedSurvivorsStillOnThisMap(map)) return;
            ResolvePlayerFledClashPhaseB();
        }

        /// <summary>Ambush cleanup after aerial leave when the clash already resolved (win or flee).</summary>
        private void TryFinishAmbushCleanupIfCraftGone()
        {
            if (PlayerForceStillFightingForFlee()) return;
            if (aerialLeaveInProgress || WD_TempEncounterAerialLeaveUtility.AnyEscapedSurvivorsStillOnThisMap(map)) return;
            DiscardEncounterLeftovers();
            QueueAmbushEncounterMapTeardown();
        }

        private void ResolvePlayerFledClashPhaseB()
        {
            if (!playerFled || playerHasWon) return;
            if (PlayerForceStillFightingForFlee()) return;
            if (aerialLeaveInProgress || WD_TempEncounterAerialLeaveUtility.AnyEscapedSurvivorsStillOnThisMap(map)) return;

            WDVerbose.Msg($"[TSA WD] Aerial/shuttle flee Phase B teardown for {travelerLabel}.");
            aerialLeaveInProgress = false;
            DiscardEncounterLeftovers();
            if (IsCampClash)
            {
                // Persistent Camp: clear flee latch so later walkers are not blocked forever.
                playerFled = false;
                return;
            }
            QueueAmbushEncounterMapTeardown();
        }

        private bool AnyPlayerClashSurvivorsEscaped()
            => WD_TempEncounterAerialLeaveUtility.AnyPlayerSurvivorsEscaped(map);

        private bool PlayerForceStillContending()
            => WD_TempEncounterAerialLeaveUtility.PlayerForceStillContending(map);

        private bool PlayerForceStillFightingForFlee()
            => WD_TempEncounterAerialLeaveUtility.AnyPlayerForceStandingOnMap(map)
               || WD_TempEncounterAerialLeaveUtility.AnyInboundPlayerForce(map);

        private static bool IsCombatIneffective(Pawn p)
            => WD_TempEncounterAerialLeaveUtility.IsCombatIneffective(p);

        private bool AnyLivingCaravanFactionPawnThreat()
        {
            if (enemyFaction == null) return false;
            foreach (Pawn p in map.mapPawns.AllPawnsSpawned)
            {
                if (IsCombatIneffective(p)) continue;
                if (p.Faction != enemyFaction) continue;
                return true;
            }

            return false;
        }

        /// <summary>Latch spawned vs remaining enemy combatants while the clash map is live.</summary>
        private void LatchEnemyCombatants()
        {
            int remaining = TravelerMapFightSurvivorUtility.CountClashEnemyCombatants(map, enemyFaction);
            if (remaining > latchedSpawnedEnemyCombatants)
                latchedSpawnedEnemyCombatants = remaining;
            if (latchedSpawnedEnemyCombatants > 0)
                latchedRemainingEnemyCombatants = remaining;
        }

        private void ExecuteAllDownedPlayerPawns()
        {
            var allPawns = map.mapPawns.AllPawnsSpawned;
            for (int i = allPawns.Count - 1; i >= 0; i--)
            {
                var p = allPawns[i];
                if (p.Faction != null && p.Faction.IsPlayer && p.Downed && !p.Dead
                    && !IsInterceptRrTagged(p))
                    p.Kill(null);
            }
        }

        public override void MapRemoved()
        {
            base.MapRemoved();

            if (playerHasWon && !lootResolved)
                lootResolved = true;

            // Do not trust hostile pawn lists on a dying/empty map — wipe teardown often clears
            // pawns before MapRemoved, which previously abandoned the stored traveler.
            // enemiesBroken was latched while the map was live (fleeers count as clear); skip respawn.
            // playerFled already respawned the traveler in Phase A.
            if (encounterActive && !playerHasWon && !playerFled)
            {
                if (enemiesBroken)
                {
                    playerHasWon = true;
                    encounterActive = false;
                    WDVerbose.Msg($"[TSA WD] Victory on map exit (enemies broken) for {travelerLabel}.");
                }
                else
                    RespawnNewTraveler(fled: false);
            }

            playerFled = false;

            ReturnInterceptRrPawnsIfTempMap();
            DiscardEncounterLeftovers();
            DestroyAmbushParentIfPresent();

            Faction fac = enemyFaction;
            if (fac != null)
            {
                LongEventHandler.ExecuteWhenFinished(delegate
                {
                    DiscardOrphanEnemyFactionVehiclesFromWorldPawns(fac, mapStillAllowed: null);
                });
            }
        }

        private void RespawnNewTraveler(bool fled = false)
        {
            if (!encounterActive || travelerDef == null) return;

            WorldObject_Traveler newTraveler = (WorldObject_Traveler)WorldObjectMaker.MakeWorldObject(travelerDef);
            newTraveler.Tile = map.Tile;
            newTraveler.SetFaction(enemyFaction);
            float restoredStrength = TravelerMapFightSurvivorUtility.ScaleStoredStrength(
                this.travelerStrength, latchedRemainingEnemyCombatants, latchedSpawnedEnemyCombatants);
            if (restoredStrength <= 0.01f)
            {
                encounterActive = false;
                return;
            }
            newTraveler.travelerStrength = restoredStrength;
            newTraveler.initialStrength = this.savedInitialStrength > 0f ? this.savedInitialStrength : this.travelerStrength;
            newTraveler.RestoreAttritionFloor(savedAttritionStrengthFloor, savedAttritionStrengthFloorCombatLowered);
            newTraveler.mission = savedMission;
            newTraveler.originObject = savedOrigin;
            newTraveler.targetObject = savedTarget;
            newTraveler.intelTrackId = savedIntelTrackId;
            newTraveler.intelAssessedDefTotal = savedIntelAssessedDefTotal;
            newTraveler.isNimbleScout = savedIsNimbleScout;
            newTraveler.scoutExtraWaypointsLeft = savedScoutExtraWaypointsLeft;
            newTraveler.playerScoutExpireTick = savedPlayerScoutExpireTick;
            newTraveler.scoutWaypointQueue = savedScoutWaypointQueue != null && savedScoutWaypointQueue.Count > 0
                ? new List<int>(savedScoutWaypointQueue)
                : null;
            if (savedTrenchResolvedOwnerIds != null && savedTrenchResolvedOwnerIds.Count > 0)
            {
                newTraveler.trenchResolvedOwnerIds ??= new List<int>();
                newTraveler.trenchResolvedOwnerIds.Clear();
                newTraveler.trenchResolvedOwnerIds.AddRange(savedTrenchResolvedOwnerIds);
            }
            newTraveler.packUpRequiresRefound = savedPackUpRequiresRefound;
            newTraveler.packUpOriginLabel = savedPackUpOriginLabel;
            newTraveler.massRelocationDestTile = savedMassRelocationDestTile;
            newTraveler.massRelocationTier = savedMassRelocationTier;
            newTraveler.massRelocationDefensiveStrength = savedMassRelocationDefensiveStrength;
            newTraveler.isDesperationRaid = savedIsDesperationRaid;
            newTraveler.isInvasionRaid = savedIsInvasionRaid;
            newTraveler.desperationGroupId = savedDesperationGroupId;
            newTraveler.desperationExpectedCount = savedDesperationExpectedCount;
            newTraveler.desperationArrivedCount = savedDesperationArrivedCount;
            newTraveler.desperationWaitUntilTick = savedDesperationWaitUntilTick;
            newTraveler.desperationIsHost = savedDesperationIsHost;
            newTraveler.desperationAggressorFactionId = savedDesperationAggressorFactionId;
            if (newTraveler.spawnTick == 0)
                newTraveler.spawnTick = Find.TickManager.TicksGame;

            Find.WorldObjects.Add(newTraveler);

            int destId = destinationTileId;
            if (destId < 0 && savedTarget != null && !savedTarget.Destroyed)
                destId = savedTarget.Tile.tileId;

            bool moving = false;
            if (destId >= 0 && newTraveler.pather != null)
            {
                newTraveler.pather.StartPath(PlanetSurfaceWorldActions.PlanetTileForWdTravel(destId, newTraveler));
                moving = newTraveler.pather.moving;
            }

            WDVerbose.Msg($"[TSA WD] {(fled ? "Flee" : "Defeat")}/Closure: {travelerLabel} recreated on world map dest={destId} moving={moving}.");
            string failKey;
            if (IsCampClash)
                failKey = fled ? "TSA_WD_CampClashFled" : "TSA_WD_CampClashFailed";
            else if (IsColonyTrenchClash)
                failKey = fled ? "TSA_WD_ColonyTrenchClashFled" : "TSA_WD_ColonyTrenchClashFailed";
            else
                failKey = fled ? "TSA_WD_InterceptionFled" : "TSA_WD_InterceptionFailed";
            Messages.Message(failKey.Translate(travelerLabel), MessageTypeDefOf.NegativeEvent);

            if (foughtOnPlayerAtTurret)
            {
                AtTurretUtility.DestroyPlayerAtTurretOnTileAfterClashDefeat(map.Tile.tileId, savedOrigin);
                foughtOnPlayerAtTurret = false;
            }

            encounterActive = false;
        }

        private void DiscardEncounterLeftovers()
        {
            if (travelerDef == null && !encounterActive && !playerHasWon && enemyFaction == null)
                return;

            if (!leftoversDiscarded)
            {
                leftoversDiscarded = true;

                var nonVehicles = new List<Pawn>();
                var vehicles = new List<Pawn>();
                CollectMapLeftovers(nonVehicles, vehicles);

                for (int i = 0; i < nonVehicles.Count; i++)
                    TryDestroyLeftoverPawn(nonVehicles[i]);
                for (int i = 0; i < vehicles.Count; i++)
                    VehicleFrameworkOutpostDissolveCompat.DestroyVehiclePawnForCleanup(vehicles[i]);
            }

            DiscardOrphanEnemyFactionVehiclesFromWorldPawns(enemyFaction, map);
        }

        private void CollectMapLeftovers(List<Pawn> nonVehicles, List<Pawn> vehicles)
        {
            var spawned = map?.mapPawns?.AllPawnsSpawned;
            if (spawned == null) return;

            for (int i = 0; i < spawned.Count; i++)
            {
                Pawn p = spawned[i];
                if (p == null || p.Destroyed) continue;
                if (!IsEncounterLeftover(p)) continue;
                if (VehicleFrameworkOutpostDissolveCompat.IsVehicleFrameworkVehiclePawn(p))
                    vehicles.Add(p);
                else
                    nonVehicles.Add(p);
            }
        }

        private bool IsEncounterLeftover(Pawn p)
        {
            if (p.Faction != null && p.Faction.IsPlayer) return false;
            if (VehicleFrameworkOutpostDissolveCompat.IsVehicleFrameworkVehiclePawn(p)
                && p.Faction != null && p.Faction.IsPlayer)
                return false;
            if (p.IsPrisonerOfColony || p.IsSlaveOfColony) return false;
            if (enemyFaction != null && p.Faction == enemyFaction) return true;
            if (savedMission != TravelerMission.Trader && p.HostileTo(Faction.OfPlayer)) return true;
            return false;
        }

        private static void TryDestroyLeftoverPawn(Pawn p)
        {
            if (p == null || p.Destroyed) return;
            try
            {
                if (!p.Destroyed)
                    p.Destroy(DestroyMode.Vanish);
                if (Find.WorldPawns != null && Find.WorldPawns.Contains(p))
                    Find.WorldPawns.RemovePawn(p);
            }
            catch (Exception ex)
            {
                Log.Warning($"[TSA WD] Caravan clash leftover cleanup failed for {p.LabelShortCap}: {ex.Message}");
            }
        }

        private static void DiscardOrphanEnemyFactionVehiclesFromWorldPawns(Faction enemyFac, Map mapStillAllowed)
        {
            if (enemyFac == null || Find.WorldPawns == null) return;

            List<Pawn> orphans = null;
            foreach (Pawn p in Find.WorldPawns.AllPawnsAlive)
            {
                if (p == null || p.Destroyed) continue;
                if (p.Faction != enemyFac) continue;
                if (!VehicleFrameworkOutpostDissolveCompat.IsVehicleFrameworkVehiclePawn(p)) continue;
                if (p.GetCaravan() != null) continue;
                if (p.Spawned && p.Map != null && p.Map != mapStillAllowed) continue;
                orphans ??= new List<Pawn>();
                orphans.Add(p);
            }

            if (orphans == null) return;
            for (int i = 0; i < orphans.Count; i++)
                VehicleFrameworkOutpostDissolveCompat.DestroyVehiclePawnForCleanup(orphans[i]);
        }

        private void QueueAmbushEncounterMapTeardown()
        {
            MapParent parent = map?.Parent;
            if (parent == null || parent.Destroyed || parent.def != WorldObjectDefOf.Ambush) return;
            if (fleeTeardownQueued) return;
            fleeTeardownQueued = true;
            LongEventHandler.ExecuteWhenFinished(TeardownAmbushEncounterMapNow);
        }

        private void TeardownAmbushEncounterMapNow()
        {
            MapParent parent = map?.Parent;
            if (parent == null || parent.Destroyed || parent.def != WorldObjectDefOf.Ambush) return;
            try
            {
                if (parent.HasMap && map != null && Current.Game.Maps.Contains(map))
                    Current.Game.DeinitAndRemoveMap(map, false);
                else if (!parent.Destroyed)
                    parent.Destroy();
            }
            catch (Exception ex)
            {
                Log.Warning($"[TSA WD] Clash encounter map destroy failed: {ex.Message}");
            }
        }

        private void DestroyAmbushParentIfPresent()
        {
            MapParent parent = map?.Parent;
            if (parent == null || parent.Destroyed || parent.def != WorldObjectDefOf.Ambush) return;
            try
            {
                if (!parent.Destroyed)
                    parent.Destroy();
            }
            catch (Exception ex)
            {
                Log.Warning($"[TSA WD] Clash Ambush parent destroy failed: {ex.Message}");
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Defs.Look(ref travelerDef, "travelerDef");
            Scribe_References.Look(ref enemyFaction, "enemyFaction");
            Scribe_Values.Look(ref travelerStrength, "travelerStrength");
            Scribe_Values.Look(ref savedAttritionStrengthFloor, "savedAttritionStrengthFloor", -1f);
            Scribe_Values.Look(ref savedAttritionStrengthFloorCombatLowered, "savedAttritionStrengthFloorCombatLowered", false);
            Scribe_Values.Look(ref latchedSpawnedEnemyCombatants, "latchedSpawnedEnemyCombatants", 0);
            Scribe_Values.Look(ref latchedRemainingEnemyCombatants, "latchedRemainingEnemyCombatants", 0);
            Scribe_Values.Look(ref destinationTileId, "destinationTile", -1);
            Scribe_Values.Look(ref travelerLabel, "travelerLabel");
            Scribe_Values.Look(ref encounterActive, "encounterActive");
            Scribe_Values.Look(ref playerHasWon, "playerHasWon");
            Scribe_Values.Look(ref enemiesBroken, "enemiesBroken", false);
            Scribe_Values.Look(ref playerFled, "playerFled", false);
            Scribe_Values.Look(ref aerialLeaveInProgress, "aerialLeaveInProgress", false);
            Scribe_Values.Look(ref startTick, "startTick");
            Scribe_Values.Look(ref savedMission, "savedMission", TravelerMission.Expansion);
            Scribe_References.Look(ref savedOrigin, "savedOrigin");
            Scribe_References.Look(ref savedTarget, "savedTarget");
            Scribe_References.Look(ref savedOriginalTarget, "savedOriginalTarget");
            Scribe_Values.Look(ref savedCachedTargetKind, "savedCachedTargetKind", RaidLaunchTargetKind.NPC);
            Scribe_Values.Look(ref savedIsTurretDetour, "savedIsTurretDetour", false);
            Scribe_References.Look(ref savedPreTurretDetourTarget, "savedPreTurretDetourTarget");
            Scribe_Values.Look(ref goodwillGrantedOnWin, "goodwillGrantedOnWin", false);
            Scribe_Values.Look(ref savedInitialStrength, "savedInitialStrength", 0f);
            Scribe_Values.Look(ref savedPackUpRequiresRefound, "savedPackUpRequiresRefound", false);
            Scribe_Values.Look(ref savedPackUpOriginLabel, "savedPackUpOriginLabel");
            Scribe_Values.Look(ref savedMassRelocationDestTile, "savedMassRelocationDestTile", -1);
            Scribe_Values.Look(ref savedMassRelocationTier, "savedMassRelocationTier", SettlementTier.T1);
            Scribe_Values.Look(ref savedMassRelocationDefensiveStrength, "savedMassRelocationDefensiveStrength", 0f);
            Scribe_Values.Look(ref savedIsDesperationRaid, "savedIsDesperationRaid", false);
            Scribe_Values.Look(ref savedIsInvasionRaid, "savedIsInvasionRaid", false);
            Scribe_Values.Look(ref savedDesperationGroupId, "savedDesperationGroupId", 0);
            Scribe_Values.Look(ref savedDesperationExpectedCount, "savedDesperationExpectedCount", 0);
            Scribe_Values.Look(ref savedDesperationArrivedCount, "savedDesperationArrivedCount", 0);
            Scribe_Values.Look(ref savedDesperationWaitUntilTick, "savedDesperationWaitUntilTick", -1);
            Scribe_Values.Look(ref savedDesperationIsHost, "savedDesperationIsHost", false);
            Scribe_Values.Look(ref savedDesperationAggressorFactionId, "savedDesperationAggressorFactionId", -1);
            Scribe_Values.Look(ref savedIntelTrackId, "savedIntelTrackId", 0);
            Scribe_Values.Look(ref savedIntelAssessedDefTotal, "savedIntelAssessedDefTotal", -1f);
            Scribe_Values.Look(ref savedIsNimbleScout, "savedIsNimbleScout", false);
            Scribe_Values.Look(ref savedScoutExtraWaypointsLeft, "savedScoutExtraWaypointsLeft", 0);
            Scribe_Values.Look(ref savedPlayerScoutExpireTick, "savedPlayerScoutExpireTick", -1);
            Scribe_Collections.Look(ref savedScoutWaypointQueue, "savedScoutWaypointQueue", LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit && savedScoutWaypointQueue == null)
                savedScoutWaypointQueue = null;
            Scribe_Values.Look(ref leftoversDiscarded, "leftoversDiscarded", false);
            Scribe_Values.Look(ref foughtOnPlayerAtTurret, "foughtOnPlayerAtTurret", false);
            Scribe_Values.Look(ref lootResolved, "lootResolved", false);
            Scribe_Collections.Look(ref interceptRrPawns, "interceptRrPawns", LookMode.Reference);
            Scribe_References.Look(ref interceptRrOrigin, "interceptRrOrigin");
            if (interceptRrPawns == null) interceptRrPawns = new List<Pawn>();
            Scribe_Collections.Look(ref interceptPawnHomes, "interceptPawnHomes", LookMode.Reference, LookMode.Reference,
                ref interceptPawnHomesKeys, ref interceptPawnHomesValues);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                interceptPawnHomes ??= new Dictionary<Pawn, WorldObject>();
                interceptPawnHomes.RemoveAll(kv => kv.Key == null || kv.Value == null);
            }
            Scribe_Collections.Look(ref savedTrenchResolvedOwnerIds, "savedTrenchResolvedOwnerIds", LookMode.Value);
            if (savedTrenchResolvedOwnerIds == null) savedTrenchResolvedOwnerIds = new List<int>();

            if (Scribe.mode == LoadSaveMode.PostLoadInit && playerHasWon)
                encounterActive = false;
        }
    }
}
