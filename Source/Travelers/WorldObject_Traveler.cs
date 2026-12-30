using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace TSA_WorldDomination
{
    public enum TravelerMission { Expansion, Raid, RoadBuilding, RoadBlock, SpikeTrap, Decontamination, OutpostDelivery, Trader, OutpostUpgrade, OutpostTypeChange, MortarStrike, AntiAirStrike, RapidResponseIntercept, RapidResponseDropPod, DebugRaidTransit, RaidDropPod, RaidGravship, SettlementBuy, SettlementGift, SettlementBribe, RaidBribe, NpcFortify, DiplomacyNegotiate, AtTurret, NpcAtTurret, MassRelocation, DesperationRally, TurtleConsolidate, BridgeBuilding, BridgeDeconstruct, TrenchBuilding, TrenchClearing, Scout, WatchTower }
    public enum RaidOrderOutcome { PlayerOutpostConquestMenu, AllyClaimsTarget, AllyAwardsToPlayer }

    public class WorldObject_Traveler : WorldObject
    {
        /// <summary>Def for <see cref="WorldDominationSettings.walkingTravelerTicksPerMove"/> (~lightly loaded walk). Live spawn/prep use <see cref="WorldActions_Traveler.GetWalkingTicksPerMove"/>. Lower = faster.</summary>
        public const int DefaultTicksPerMove = 2200;

        /// <summary>True for walking raids and T4 ballistic drop-pod raids.</summary>
        public static bool IsRaidMission(TravelerMission mission) =>
            mission == TravelerMission.Raid
            || mission == TravelerMission.RaidDropPod
            || mission == TravelerMission.RaidGravship;

        /// <summary>Aerial delivery missions that paint FoW at 2× land scout/caravan radius (not mortar/AA shells).</summary>
        public static bool IsDropPodRevealMission(TravelerMission mission) =>
            mission == TravelerMission.RaidDropPod
            || mission == TravelerMission.RaidGravship
            || mission == TravelerMission.RapidResponseDropPod;

        /// <summary>True for any ballistic FoW reveal observer (missions + goods/upgrade/trade drop pods).</summary>
        public static bool IsDropPodRevealObserver(WorldObject_Traveler t)
        {
            if (t == null) return false;
            if (IsShellMission(t.mission)) return false;
            if (IsDropPodRevealMission(t.mission)) return true;
            return WD_PathFollower.IsBallisticWorldFlight(t);
        }

        public WD_PathFollower pather;
        public TravelerMission mission;
        public int ticksPerMove = DefaultTicksPerMove;
        public float travelerStrength;
        public float initialStrength;
        public float projectedArrivalStrength;
        /// <summary>
        /// Live travel-attrition floor. Unset (-1) until spawn/load rebuild.
        /// External damage may drop <see cref="travelerStrength"/> below this; attrition never raises strength.
        /// </summary>
        public float attritionStrengthFloor = -1f;
        /// <summary>True after external damage lowered <see cref="attritionStrengthFloor"/> below the settings floor.</summary>
        public bool attritionStrengthFloorCombatLowered;
        /// <summary>Mid/Late attrition rest: stopped to regenerate toward <see cref="initialStrength"/>.</summary>
        public bool attritionResting;
        /// <summary>Destination tile id while resting (-1 if unset).</summary>
        public int attritionRestDestTile = -1;
        /// <summary>Last tick damaged by mortar / AT / AA; -1 = never.</summary>
        public int lastHostileFireTick = -1;
        /// <summary>Pack-up forward assault: cancel/clash must remount strength (home already destroyed).</summary>
        public bool packUpRequiresRefound;
        /// <summary>Label of destroyed pack-up home for UI/inspect when <see cref="originObject"/> is null.</summary>
        public string packUpOriginLabel;
        /// <summary>MassRelocation reserved destination tile.</summary>
        public int massRelocationDestTile = -1;
        /// <summary>Tier to restore on Vanguard founding / pack-up refound.</summary>
        public SettlementTier massRelocationTier = SettlementTier.T1;
        /// <summary>Carried defensive strength for Vanguard spawn / refound.</summary>
        public float massRelocationDefensiveStrength;
        /// <summary>Shared Vanguard assembly id for local rally absorb (&gt;0 when active).</summary>
        public int vanguardGroupId;
        /// <summary>Forward Assault Invasion coordinated raid (homes stay; ToO suppressed).</summary>
        public bool isInvasionRaid;
        /// <summary>Desperation raid: pack-up group that rallies then raids.</summary>
        public bool isDesperationRaid;
        public int desperationGroupId;
        public int desperationExpectedCount;
        public int desperationArrivedCount;
        public int desperationWaitUntilTick = -1;
        public bool desperationIsHost;
        public int desperationAggressorFactionId = -1;
        /// <summary>Turtle consolidate: leaf settlements pack up and deposit strength into a hub, which then fortifies.</summary>
        public int turtleGroupId;
        public int turtleExpectedCount;
        public int turtleArrivedCount;
        /// <summary>True once this leaf deposited or was counted lost — prevents Destroy from double-notifying the group.</summary>
        public bool turtleLeafResolved;
        /// <summary>Hostile spike traps this traveler has already triggered (anti-cheese cap).</summary>
        public int spikeTrapsTriggered;
        /// <summary>
        /// When true, <see cref="Destroy"/> skips the world-map destroyed caravan fade
        /// (abort / failed launch / peaceful despawn).
        /// </summary>
        public bool suppressDestroyedWorldFx;

        /// <summary>True after the first pollution-exit warning for this traveler (one yellow letter max).</summary>
        public bool pollutionDamageWarned;

        /// <summary>
        /// Owner WorldObject IDs for which this column already resolved a trench Choice (Skip / Fight / Auto).
        /// Covers all arms of that owner. Copied on <see cref="WD_MapComponent_CaravanClash"/> respawn.
        /// </summary>
        public List<int> trenchResolvedOwnerIds = new List<int>();

        public Dictionary<WorldObject, float> contributionFactors;
        public int spawnTick;

        // Mortar / flak shell payload (MortarStrike / AntiAirStrike)
        public float mortarDamage;
        public bool mortarHit = true;
        public int mortarTargetTravelerId = -1;
        /// <summary>Assault-map artillery: on arrival, rain shells on loaded settlement map instead of world strength damage.</summary>
        public bool assaultArtillerySupport;
        public IntVec3 assaultAimCell;
        public string assaultShellDefName = string.Empty;
        public int assaultScatterRadius;
        /// <summary>When true, this flak shell is the engagement resolver (hit/damage/letter); cosmetics are false.</summary>
        public bool antiAirIsResolver;
        /// <summary><see cref="AntiAirFireUtils.AntiAirTargetKind"/> stored as byte for scribing.</summary>
        public byte antiAirTargetKind;
        /// <summary>Flak lead flight: Slerp from AA to predicted meeting point (no tile path).</summary>
        public bool antiAirLeadFlight;
        public Vector3 antiAirLeadFrom;
        public Vector3 antiAirLeadTo;
        public float antiAirLeadTicksTotal;
        public float antiAirLeadTicksLeft;
        public bool rapidResponseStrengthRefunded;
        /// <summary>Prevents double grant when same-tile clash and arrival both observe the win.</summary>
        public bool rapidResponseWinXpGranted;
        /// <summary>
        /// When the quarry despawns near a defended site, hold this intercept for late-assist consume
        /// instead of abort-refunding (<see cref="RapidResponseLateAssistUtility"/>).
        /// </summary>
        public WorldObject lateAssistHeldSite;
        /// <summary>True when this intercept was launched by Feature C settlement ambush (sally, not player Rapid Response).</summary>
        public bool isSettlementAmbushSally;
        /// <summary>Feature C: when false, settlements will not ambush this traveler (rolled once at player-bound raid dispatch).</summary>
        public bool canBeAmbushed = true;
        /// <summary>Settlement intel: durable column id (survives clash respawn). 0 = unset.</summary>
        public int intelTrackId;
        /// <summary>Settlement intel: fogged defender total stored at raid launch for GotBurned compare. -1 = unset.</summary>
        public float intelAssessedDefTotal = -1f;
        /// <summary>Nimble scout party (crack-fall + bearing avoid).</summary>
        public bool isNimbleScout;
        /// <summary>Extra ring/hop waypoints after the first scout target; 0 = finish on next arrival.</summary>
        public int scoutExtraWaypointsLeft;
        /// <summary>Player scout: remaining destination tile ids (visited in order). Null for NPC chaos scouts.</summary>
        public List<int> scoutWaypointQueue;
        /// <summary>Player scout: TicksGame when max lifetime ends. ≤0 = no lifetime cap (NPC scouts).</summary>
        public int playerScoutExpireTick = -1;
        /// <summary>
        /// Player scout: set before Destroy for cancel / lifetime / finished waypoints so
        /// <see cref="WorldActions_PlayerScout.NotifyPlayerScoutDestroyedIfNeeded"/> does not fire.
        /// </summary>
        public bool playerScoutQuietDismiss;
        /// <summary>TicksGame stamp from <see cref="WorldComponent_SpreadManager.RecordPlayerWdRaidLaunch"/>; -1 if none.</summary>
        public int playerWdRaidCapStampTick = -1;
        /// <summary>True after this raid reaches player colony / outpost defense / player clash (drought timer + no unstamp).</summary>
        public bool playerRaidContacted;
        /// <summary>Forced drought raid launched beyond the settlement's normal attack range.</summary>
        public bool beyondNormalAttackRange;
        /// <summary>Faction that wiped this traveler in combat (set immediately before Destroy). Used for raid-cap unstamp.</summary>
        public Faction destroyedByFaction;
        /// <summary>True when wiped by attrition expire or pollution (set before Destroy/Abort). Used for raid-cap unstamp.</summary>
        public bool destroyedByEnvironment;
        /// <summary>NpcAtTurret crew building an advanced building (def name); null for AT turret crews.</summary>
        public string advancedBuildDefName;
        public bool IsAdvancedBuilder => mission == TravelerMission.NpcAtTurret && !advancedBuildDefName.NullOrEmpty();
        private int lastRapidResponseTargetTile = -1;
        private int lastRapidResponseInterceptTile = -1;

        /// <summary>Full-route travel ticks set once when the path starts (inspect UI; scribed). -1 = legacy / unset.</summary>
        private float cachedTotalTravelTicksAtLaunch = -1f;

        public float CachedLaunchTotalTravelTicks => cachedTotalTravelTicksAtLaunch;

        /// <summary>Called from <see cref="WD_PathFollower.StartPath"/> from the fresh <see cref="WorldPath"/> before any node is consumed.</summary>
        public void SetLaunchTotalTravelTicks(float ticks) => cachedTotalTravelTicksAtLaunch = ticks;

        /// <summary>UI + inspect: full-route days at path start (<see cref="cachedTotalTravelTicksAtLaunch"/>).</summary>
        public bool TryGetTotalExpectedTravelDays(out float days)
        {
            if (cachedTotalTravelTicksAtLaunch >= 0f)
            {
                days = cachedTotalTravelTicksAtLaunch / 60000f;
                return true;
            }
            days = 0f;
            return false;
        }

        private Vector3 tweenedPos = Vector3.zero;
        /// <summary>Cached tile centers for the current hop — avoid GetTileCenter twice per tick.</summary>
        private int tweenFromTileId = int.MinValue;
        private int tweenToTileId = int.MinValue;
        private Vector3 tweenFromCenter;
        private Vector3 tweenToCenter;

        /// <summary>Cached <see cref="ExpandingIcon"/> for <see cref="ResolveIconTexturePath"/> (avoids per-frame ContentFinder).</summary>
        private Texture2D? cachedExpandingIcon;
        private string? cachedExpandingIconPath;

        /// <summary>Throttle shell <see cref="ExpandingIconRotation"/> WorldToScreenPoint work to every N frames.</summary>
        private const int ShellFacingCacheFrames = 3;
        private float cachedShellFacingAngle;
        private int cachedShellFacingFrame = -999;
        private bool cachedShellFacingValid;

        public WorldObject originObject;
        public WorldObject targetObject;
        /// <summary>
        /// Launch-time destination. Set once via <see cref="CaptureOriginalTargetIfUnset"/> and kept across
        /// target-of-opportunity, maraud, choke intercept, and AT Turret detours (those only change <see cref="targetObject"/>).
        /// </summary>
        public WorldObject originalTargetObject;
        /// <summary>Player-ordered trader caravan (goodwill paid); skips arrival goodwill gain and uses <see cref="orderedTraderKind"/>.</summary>
        public bool playerOrderedTrader;
        public TraderKindDef orderedTraderKind;
        public RaidOrderOutcome raidOrderOutcome = RaidOrderOutcome.PlayerOutpostConquestMenu;
        public int alliedRaidOrderGoodwillPaid;
        public bool alliedRaidOrderGoodwillRefunded;
        public int playerColonyRaidCooldownReservationTick = -1;
        public int targetRaidDefenseCooldownReservationTick = -1;

        /// <summary>Cached <see cref="RaidLaunchTargetKind"/> classification of the current <see cref="targetObject"/>. Must be re-run and stored on every Feature A retarget / Feature B maraud accept so arrival/combat resolution never reads stale metadata from before a swap.</summary>
        public RaidLaunchTargetKind cachedTargetKind = RaidLaunchTargetKind.NPC;
        /// <summary>Feature A: number of target-of-opportunity retargets accepted so far (per-traveler cap).</summary>
        public int targetOfOpportunityRetargets;
        /// <summary>Feature B: number of post-victory marauding continuations accepted so far (per-traveler chain cap).</summary>
        public int maraudingChainCount;
        /// <summary>Combined Feature A + B counter, capped against <see cref="WorldDominationSettings.targetChangesMaxLifetime"/> in addition to each feature's own per-feature cap.</summary>
        public int totalTargetChanges;
        /// <summary>Feature A: tick of the last full (expensive) target-of-opportunity evaluation, throttling how often a raid weaving past a dense watcher cluster can re-evaluate.</summary>
        public int lastOpportunityEvalTick = -99999;
        /// <summary>True while this raid has diverted to assault an AT Turret and will resume its original target afterward.</summary>
        public bool isTurretDetour;
        /// <summary>True after this raid has used its one proximity AT Turret pull.</summary>
        public bool atTurretProximityDetourConsumed;
        /// <summary>How many post-shell-hit AT Turret detours this raid has already begun (cap <see cref="AtTurretRetaliationUtility.MaxHitDetours"/>).</summary>
        public int atTurretHitDetourCount;
        /// <summary>Original <see cref="targetObject"/> saved for the duration of an AT Turret detour.</summary>
        public WorldObject preTurretDetourTarget;
        /// <summary>Original path destination tile id saved with the AT Turret detour (-1 if unknown).</summary>
        public int preTurretDetourDestTileId = -1;
        /// <summary>Original <see cref="cachedTargetKind"/> saved with the AT Turret detour.</summary>
        public RaidLaunchTargetKind preTurretDetourCachedKind = RaidLaunchTargetKind.NPC;
        /// <summary>Idempotency: player already received NPC-kill-assist goodwill for wiping this traveler.</summary>
        public bool npcKillGoodwillGranted;
        public List<WorldObject> raidAttackerList = new List<WorldObject>();
        public List<string> raidAttackerDetails = new List<string>();
        /// <summary>Structured attacker breakdown for resolution Details (icon rows). Parallel to <see cref="raidAttackerDetails"/>.</summary>
        public List<RaidForceLogRow> raidAttackerForceRows = new List<RaidForceLogRow>();
        /// <summary>Structured defender breakdown snapshot at launch for resolution Details.</summary>
        public List<RaidForceLogRow> raidDefenderForceRows = new List<RaidForceLogRow>();

        /// <summary>Npc Fortify payload: place trap vs road block on arrival.</summary>
        public bool fortifyIsTrap;
        public SpikeTrapKind fortifySpikeTrapKind = SpikeTrapKind.Spike;
        public RoadBlockKind fortifyRoadBlockKind = RoadBlockKind.Light;
        /// <summary>Npc Fortify: remove a road block on arrival instead of placing.</summary>
        public bool fortifyIsClearing;
        /// <summary>Npc Fortify: this pulse left roads open between own towns (Action Log category).</summary>
        public bool fortifyOwnTownsOpen;
        /// <summary>Isolation Pressure forced expand: stamp founding raid/defense shields on arrival.</summary>
        public bool isolationPressureExpand;
        /// <summary>Strategic Expand (safe tuck-away). Used for Action Log success wording.</summary>
        public bool strategicExpand;

        // --- SURGICAL: Road Path Caching for Travelers ---
        public List<int> cachedPathTiles = new List<int>();

        /// <summary>Materials deducted at launch for world-build construction; used for abort refunds.</summary>
        public List<OutpostUpgradeCostEntry> constructionMaterialCosts;
        /// <summary>True after the paid construction unit was successfully applied.</summary>
        public bool constructionWorkApplied;
        /// <summary>Prevents double strength+material abort refunds.</summary>
        public bool constructionAbortRefunded;
        /// <summary>Prevents double material-only refunds.</summary>
        public bool constructionMaterialsRefunded;

        public void StoreConstructionMaterialCosts(List<OutpostUpgradeCostEntry> costs)
        {
            constructionMaterialCosts = costs;
            constructionWorkApplied = false;
            constructionMaterialsRefunded = false;
            constructionAbortRefunded = false;
        }

        public void MarkConstructionWorkApplied()
        {
            constructionWorkApplied = true;
        }

        /// <summary>Paired lists avoid RimWorld dict scribe errors when keys/values counts mismatch (corrupt saves).</summary>
        private List<WorldObject> scribeContribKeys;
        private List<float> scribeContribVals;

        /// <summary>Single world-map icon material per traveler (faction-tinted), same pattern as WorldObject_WD_Outpost.</summary>
        private Material travelerExpandingMaterial;


        private int cachedInspectTick = -1;
        private string cachedInspectString;

        // --- SURGICAL: Target Identification ---
        public bool IsTargetingPlayer => TravelerEndpointUtility.IsLiveEndpoint(targetObject) && targetObject.Faction != null && targetObject.Faction.IsPlayer;

        /// <summary>Hostile raids only—not outpost supply caravans.</summary>
        public bool ShowTargetingPlayerWarning => IsRaidMission(mission) && IsTargetingPlayer;

        /// <summary>Dashboard warning banner: NPC raids, traders, and mortar shells heading to a player endpoint—not player deliveries or upgrades.</summary>
        public bool IsHostileNpcTravelerTargetingPlayer =>
            IsTargetingPlayer
            && Faction != null
            && !Faction.IsPlayer
            && (IsRaidMission(mission)
                || mission == TravelerMission.Trader
                || mission == TravelerMission.MortarStrike
                || mission == TravelerMission.AntiAirStrike
                || mission == TravelerMission.DebugRaidTransit);

        /// <summary>Dashboard sort: raid→colony, raid→outpost, delivery→colony, then everything else.</summary>
        public static int DashboardListTier(WorldObject_Traveler t)
        {
            if (t == null) return 99;
            if (IsRaidTargetingPlayerColony(t)) return 0;
            if (IsRaidTargetingPlayerOutpost(t)) return 1;
            if (IsOutpostDeliveryToPlayerColony(t)) return 2;
            return 3;
        }

        private static bool IsPlayerColonyTarget(WorldObject wo)
        {
            if (!TravelerEndpointUtility.IsLiveEndpoint(wo) || wo.Faction?.IsPlayer != true) return false;
            return wo is Settlement && wo is MapParent mp && mp.HasMap;
        }

        private static bool IsPlayerOutpostTarget(WorldObject wo)
        {
            if (!TravelerEndpointUtility.IsLiveEndpoint(wo)) return false;
            return wo is WorldObject_WD_Outpost o && o.Faction?.IsPlayer == true;
        }

        private static bool IsRaidTargetingPlayerColony(WorldObject_Traveler t) =>
            IsRaidMission(t.mission) && IsPlayerColonyTarget(t.targetObject);

        private static bool IsRaidTargetingPlayerOutpost(WorldObject_Traveler t) =>
            IsRaidMission(t.mission) && IsPlayerOutpostTarget(t.targetObject);

        private static bool IsOutpostDeliveryToPlayerColony(WorldObject_Traveler t) =>
            t.mission == TravelerMission.OutpostDelivery && IsPlayerColonyTarget(t.targetObject);

        private static readonly List<WorldObject_Traveler> sortedTravelersBuffer = new List<WorldObject_Traveler>();

        public static List<WorldObject_Traveler> SortTravelersForUi(IEnumerable<WorldObject_Traveler> all, int maxCount)
        {
            sortedTravelersBuffer.Clear();
            sortedTravelersBuffer.AddRange(all);
            sortedTravelersBuffer.Sort((a, b) =>
            {
                int cmp = DashboardListTier(a).CompareTo(DashboardListTier(b));
                if (cmp != 0) return cmp;
                return a.spawnTick.CompareTo(b.spawnTick);
            });
            if (sortedTravelersBuffer.Count > maxCount)
                sortedTravelersBuffer.RemoveRange(maxCount, sortedTravelersBuffer.Count - maxCount);
            return sortedTravelersBuffer;
        }

        private static readonly Dictionary<TravelerMission, string> missionLabelCache = new Dictionary<TravelerMission, string>();
        private static string targetingYouCache;

        /// <summary>Short type label for world objects, dashboard, and travelers list tooltips.</summary>
        public static string GetMissionTypeLabel(TravelerMission mission)
        {
            if (!missionLabelCache.TryGetValue(mission, out string label))
            {
                label = mission switch
                {
                    TravelerMission.Raid => "TSA_WD_RaiderCaravan".Translate(),
                    TravelerMission.RaidDropPod => "TSA_WD_RaiderDropPods".Translate(),
                    TravelerMission.RaidGravship => "TSA_WD_RaiderGravship".Translate(),
                    TravelerMission.Expansion => "TSA_WD_ExpansionCaravan".Translate(),
                    TravelerMission.MassRelocation => "TSA_WD_MassRelocationCaravan".Translate(),
                    TravelerMission.DesperationRally => "TSA_WD_DesperationRallyCaravan".Translate(),
                    TravelerMission.TurtleConsolidate => "TSA_WD_TurtleConsolidateCaravan".Translate(),
                    TravelerMission.RoadBuilding => "TSA_WD_RoadBuilderCaravan".Translate(),
                    TravelerMission.BridgeBuilding => "TSA_WD_BridgeBuilderCaravan".Translate(),
                    TravelerMission.BridgeDeconstruct => "TSA_WD_BridgeDeconstructCaravan".Translate(),
                    TravelerMission.RoadBlock => "TSA_WD_Traveler_Outpost_RoadBlock".Translate(),
                    TravelerMission.SpikeTrap => "TSA_WD_Traveler_Outpost_SpikeTrap".Translate(),
                    TravelerMission.Decontamination => "TSA_WD_Traveler_Outpost_Decontamination".Translate(),
                    TravelerMission.OutpostDelivery => "TSA_WD_Traveler_Outpost_Delivery".Translate(),
                    TravelerMission.Trader => "TSA_WD_TraderCaravan".Translate(),
                    TravelerMission.Scout => "TSA_WD_ScoutCaravan".Translate(),
                    TravelerMission.OutpostUpgrade => "TSA_WD_Traveler_Outpost_Upgrade".Translate(),
                    TravelerMission.OutpostTypeChange => "TSA_WD_Traveler_Outpost_TypeChange".Translate(),
                    TravelerMission.MortarStrike => "TSA_WD_Traveler_MortarStrike".Translate(),
                    TravelerMission.AntiAirStrike => "TSA_WD_Traveler_FlakShell".Translate(),
                    TravelerMission.RapidResponseIntercept => "TSA_WD_Traveler_RapidResponseIntercept".Translate(),
                    TravelerMission.RapidResponseDropPod => "TSA_WD_Traveler_RapidResponseDropPod".Translate(),
                    TravelerMission.DebugRaidTransit => "TSA_WD_DebugRaidTravelerLabel".Translate(),
                    TravelerMission.SettlementBuy => "TSA_WD_SettlementBuyerCaravan".Translate(),
                    TravelerMission.SettlementGift => "TSA_WD_SettlementGifterCaravan".Translate(),
                    TravelerMission.SettlementBribe => "TSA_WD_BribeSettlementCaravan".Translate(),
                    TravelerMission.RaidBribe => "TSA_WD_BribeRaidCaravan".Translate(),
                    TravelerMission.NpcFortify => "TSA_WD_Traveler_NpcFortify".Translate(),
                    TravelerMission.NpcAtTurret => "TSA_WD_Traveler_NpcAtTurret".Translate(),
                    TravelerMission.AtTurret => "TSA_WD_Traveler_AtTurret".Translate(),
                    TravelerMission.WatchTower => "TSA_WD_Traveler_WatchTower".Translate(),
                    _ => "TSA_WD_TravelerCaravan".Translate()
                };
                missionLabelCache[mission] = label;
            }
            return label;
        }

        /// <summary>Mission label with Invasion / Host flavors for AssaultRally travelers.</summary>
        public static string GetMissionTypeLabel(WorldObject_Traveler traveler)
        {
            if (traveler == null) return GetMissionTypeLabel(TravelerMission.Raid);
            if (traveler.mission == TravelerMission.DesperationRally)
            {
                if (traveler.desperationIsHost)
                {
                    return traveler.isDesperationRaid
                        ? "TSA_WD_DesperationHostCaravan".Translate()
                        : "TSA_WD_InvasionHostCaravan".Translate();
                }
                if (!traveler.isDesperationRaid)
                    return "TSA_WD_InvasionRallyCaravan".Translate();
            }
            return GetMissionTypeLabel(traveler.mission);
        }

        public override string Label
        {
            get
            {
                string baseLabel = mission == TravelerMission.MortarStrike && originObject is WorldObject_AT_Turret
                    ? (string)"TSA_WD_Traveler_AT_Shell".Translate()
                    : IsAdvancedBuilder
                        ? (string)"TSA_WD_Traveler_AdvancedBuilder".Translate()
                        : GetMissionTypeLabel(this);
                if (!ShowTargetingPlayerWarning) return baseLabel;
                targetingYouCache ??= "TSA_WD_TargetingYou".Translate();
                return $"{baseLabel} ({targetingYouCache})";
            }
        }

        public WorldObject_Traveler()
        {
            pather = new WD_PathFollower(this);
            contributionFactors = new Dictionary<WorldObject, float>();
        }

        public override IEnumerable<Gizmo> GetGizmos()
        {
            foreach (Gizmo g in base.GetGizmos())
                yield return g;
            foreach (Gizmo g in WD_Outpost_RapidResponse.GetTravelerGizmos(this))
                yield return g;
            foreach (Gizmo g in WorldActions_PlayerScout.GetTravelerGizmos(this))
                yield return g;
            foreach (Gizmo g in Action_Settlement_Bribe.GetRaidGizmos(this))
                yield return g;
            foreach (Gizmo g in RadiusHoverGizmos.GetSightForTraveler(this))
                yield return g;
        }

        /// <summary>Texture path from def XML: <c>expandingIconTexture</c> if set, else <c>texture</c> (same as vanilla <see cref="WorldObjectDef"/>).</summary>
        public static string? GetIconTexturePathFromDef(WorldObjectDef? d)
        {
            if (d == null) return null;
            if (!d.expandingIconTexture.NullOrEmpty()) return d.expandingIconTexture;
            if (!d.texture.NullOrEmpty()) return d.texture;
            return null;
        }

        /// <summary>World-map / UI icon path for this traveler instance (defs may share a class; subclasses can override for mode-specific art).</summary>
        public virtual string? ResolveIconTexturePath()
        {
            // Turtle uses the Raid def as the spawn vehicle; Vanguard / Invasion reuse raid or rally defs.
            if (mission == TravelerMission.TurtleConsolidate)
                return "WorldObjects/Travelers/Caravan_Turtle";
            if (mission == TravelerMission.MassRelocation)
                return "WorldObjects/Travelers/Caravan_Vanguard";
            if (mission == TravelerMission.Raid && isInvasionRaid)
                return "WorldObjects/Travelers/Caravan_Invasion";
            // Walking Raid (incl. maraud after a drop-pod first strike that flipped mission but kept the pod def).
            if (mission == TravelerMission.Raid)
                return "WorldObjects/Travelers/Caravan_Raiders";
            // Invasion assembly / host wait still uses DesperationRally mission for save compat.
            if (mission == TravelerMission.DesperationRally && !isDesperationRaid)
                return "WorldObjects/Travelers/Caravan_Invasion";
            return GetIconTexturePathFromDef(def);
        }

        /// <summary>
        /// Vanilla prefers <see cref="WorldObjectDef.ExpandingIconTexture"/> and never consults <see cref="Material"/>.
        /// Warehouse drop-pod deliveries share the goods traveler def, so we must resolve per-instance here.
        /// </summary>
        public override Texture2D ExpandingIcon
        {
            get
            {
                string path = ResolveIconTexturePath();
                if (!path.NullOrEmpty())
                {
                    if (cachedExpandingIcon != null && cachedExpandingIconPath == path)
                        return cachedExpandingIcon;
                    Texture2D tex = ContentFinder<Texture2D>.Get(path, false);
                    if (tex != null)
                    {
                        cachedExpandingIcon = tex;
                        cachedExpandingIconPath = path;
                        return tex;
                    }
                }
                return base.ExpandingIcon;
            }
        }

        /// <summary>
        /// Far/zoomed-out icon only. Mortar/flak art faces east; <c>AT_Shell</c> faces north (see offset in
        /// <see cref="TryGetShellFacingScreenAngle"/>). Rotate so the nose matches screen travel direction.
        /// </summary>
        public override float ExpandingIconRotation
        {
            get
            {
                if (!IsShellMission(mission))
                    return base.ExpandingIconRotation;
                return TryGetShellFacingScreenAngle(out float angle) ? angle : 0f;
            }
        }

        /// <summary>
        /// Draw airborne travelers above settlements (10), sites, and ground caravans (100).
        /// Vanilla <see cref="TravellingTransporters"/> use 60; we go above caravan so flight reads as "over" the tile.
        /// </summary>
        public override float ExpandingIconPriority
        {
            get
            {
                if (WD_PathFollower.IsBallisticWorldFlight(this))
                    return 110f;
                return base.ExpandingIconPriority;
            }
        }

        /// <summary>AT Shell art points north; east-relative facing math needs +90° (same as <c>AT_Gun</c>).</summary>
        private const float NorthFacingShellTextureOffsetDeg = 90f;

        /// <summary>True for shells fired by <see cref="WorldObject_AT_Turret"/> (not mortar shells). Anti-air ignores these.</summary>
        public bool IsAtTurretShell()
        {
            if (mission != TravelerMission.MortarStrike) return false;
            if (originObject is WorldObject_AT_Turret) return true;
            return def?.defName == "TSA_WD_Traveler_AT_Shell";
        }

        private bool UsesNorthFacingShellArt() => IsAtTurretShell();

        /// <summary>
        /// Screen-space facing for mortar/flak icons. Default texture forward = +X (east). Uses WorldToScreenPoint Y-up so
        /// <see cref="Widgets.DrawTextureRotated"/> (CCW positive) points the nose along the shot.
        /// Cached for a few frames — angle is stable within a hop.
        /// </summary>
        private bool TryGetShellFacingScreenAngle(out float angleDeg)
        {
            int frame = Time.frameCount;
            if (cachedShellFacingValid && frame - cachedShellFacingFrame < ShellFacingCacheFrames)
            {
                angleDeg = cachedShellFacingAngle;
                return true;
            }

            angleDeg = 0f;
            Vector3 from;
            Vector3 to;
            if (antiAirLeadFlight && mission == TravelerMission.AntiAirStrike)
            {
                from = antiAirLeadFrom;
                to = antiAirLeadTo;
            }
            else if (pather != null && pather.moving
                && (tweenFromCenter - tweenToCenter).sqrMagnitude > 1e-8f)
            {
                from = tweenFromCenter;
                to = tweenToCenter;
            }
            else if (TravelerEndpointUtility.IsLiveEndpoint(originObject)
                && TravelerEndpointUtility.IsLiveEndpoint(targetObject))
            {
                from = originObject.DrawPos;
                to = targetObject.DrawPos;
            }
            else
                return false;

            Camera cam = Find.WorldCamera;
            if (cam == null) return false;

            Vector3 s0 = cam.WorldToScreenPoint(from);
            Vector3 s1 = cam.WorldToScreenPoint(to);
            if (s0.z <= 0f || s1.z <= 0f) return false;

            Vector2 d = new Vector2(s1.x - s0.x, s1.y - s0.y);
            if (d.sqrMagnitude < 0.25f) return false;

            // WorldToScreenPoint is Y-up; expanding icons draw in Y-down UI space — flip Y so up/down match.
            angleDeg = Mathf.Atan2(-d.y, d.x) * Mathf.Rad2Deg;
            if (UsesNorthFacingShellArt())
                angleDeg += NorthFacingShellTextureOffsetDeg;
            cachedShellFacingAngle = angleDeg;
            cachedShellFacingFrame = frame;
            cachedShellFacingValid = true;
            return true;
        }

        public override Material Material
        {
            get
            {
                if (travelerExpandingMaterial == null && def != null)
                {
                    string path = ResolveIconTexturePath();
                    if (!path.NullOrEmpty())
                    {
                        Color c = Faction?.Color ?? Color.white;
                        travelerExpandingMaterial = MaterialPool.MatFrom(path, ShaderDatabase.WorldOverlayTransparentLit, c, WorldMaterials.WorldObjectRenderQueue);
                    }
                }
                return travelerExpandingMaterial ?? base.Material;
            }
        }

        /// <summary>Clears cached zoomed-in material, expanding icon, and shell facing so the next draw resolves again.</summary>
        public void InvalidateTravelerMaterialCache()
        {
            travelerExpandingMaterial = null;
            cachedExpandingIcon = null;
            cachedExpandingIconPath = null;
            cachedShellFacingValid = false;
        }

        /// <summary>Live count of spawned travelers; used by CaravansCount patch to prevent false "path leak" warnings.</summary>
        public static int ActiveCount { get; private set; }

        private static readonly List<WorldObject_Traveler> liveTravelers = new List<WorldObject_Traveler>();

        /// <summary>Read-only view of spawned travelers for per-frame GUI consumers (underlays). Do not mutate.</summary>
        public static IReadOnlyList<WorldObject_Traveler> LiveTravelers => liveTravelers;

        /// <summary>
        /// Rebuild the static live-traveler registry from the current world. Static state is not reset
        /// between save loads in one session, so orphaned travelers from a prior game can linger and
        /// inflate <see cref="ActiveCount"/>. Called from <see cref="WorldActions_Orchestrator.FinalizeInit"/>,
        /// which runs after world objects are spawned on load, so it is order-independent and authoritative.
        /// </summary>
        public static void RebuildLiveRegistry()
        {
            liveTravelers.Clear();
            WorldObjectsHolder worldObjects = Find.WorldObjects;
            if (worldObjects == null)
            {
                ActiveCount = 0;
                return;
            }
            List<WorldObject> all = worldObjects.AllWorldObjects;
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i] is WorldObject_Traveler t && !t.Destroyed)
                    liveTravelers.Add(t);
            }
            ActiveCount = liveTravelers.Count;
        }

        public override void Destroy()
        {
            // Re-entrant / already-destroyed: never call base.Destroy twice (StartPath fail mid-scout hop, etc.).
            if (Destroyed) return;

            MortarWorldFx.TryNotifyGroundCombatCaravanDestroyed(this);
            if (playerColonyRaidCooldownReservationTick > 0
                && targetObject is Settlement playerSettlement
                && playerSettlement.Faction?.IsPlayer == true)
                Raid_OnPlayerColony.ReleaseRaidDefenseCooldownReservation(playerSettlement, playerColonyRaidCooldownReservationTick);
            if (targetRaidDefenseCooldownReservationTick > 0)
                Raid_DefenseCooldownReservations.ReleaseRaidDefenseCooldownReservation(targetObject, targetRaidDefenseCooldownReservationTick);
            if (this is WorldObject_Traveler_Outpost_Upgrade upgradeTraveler
                && upgradeTraveler.targetObject is WorldObject_WD_Outpost outpost
                && !outpost.Destroyed)
            {
                IReadOnlyList<PendingOutpostUpgradeEntry> cargo = upgradeTraveler.UpgradeCargo;
                for (int i = 0; i < cargo.Count; i++)
                {
                    PendingOutpostUpgradeEntry e = cargo[i];
                    if (e == null || string.IsNullOrEmpty(e.defName)) continue;
                    outpost.ClearPendingUpgradeIfMatches(e.defName, e.level);
                }
            }
            // Rapid-response strength is deducted at dispatch; refunds only via TravelerEndpointUtility (abort / surviving clash strength).
            liveTravelers.RemoveAll(t => t == this);
            ActiveCount = liveTravelers.Count;
            pather?.StopDead();
            if (mission == TravelerMission.RoadBuilding && originObject != null && !originObject.Destroyed)
                originObject.GetComponent<CompViralSpread>()?.NotifyRoadBuilderReturned();
            if ((mission == TravelerMission.BridgeBuilding || mission == TravelerMission.BridgeDeconstruct)
                && originObject != null && !originObject.Destroyed)
                originObject.GetComponent<CompViralSpread>()?.NotifyBridgeCrewReturned();
            if (mission == TravelerMission.RoadBlock && originObject != null && !originObject.Destroyed)
                originObject.GetComponent<CompViralSpread>()?.NotifyRoadBlockCrewReturned();
            if (mission == TravelerMission.SpikeTrap && originObject != null && !originObject.Destroyed)
                originObject.GetComponent<CompViralSpread>()?.NotifySpikeTrapCrewReturned();
            if (mission == TravelerMission.AtTurret && originObject != null && !originObject.Destroyed)
                originObject.GetComponent<CompViralSpread>()?.NotifyAtTurretCrewReturned();
            if (mission == TravelerMission.WatchTower && originObject != null && !originObject.Destroyed)
                originObject.GetComponent<CompViralSpread>()?.NotifyWatchTowerCrewReturned();
            if (mission == TravelerMission.Decontamination && originObject != null && !originObject.Destroyed)
                originObject.GetComponent<CompViralSpread>()?.NotifyDecontaminationCrewReturned();
            if ((mission == TravelerMission.TrenchBuilding || mission == TravelerMission.TrenchClearing)
                && originObject != null && !originObject.Destroyed)
                WorldActions_Trenches.NotifyBuilderDestroyed(this);
            if (mission == TravelerMission.TurtleConsolidate && !turtleLeafResolved && turtleGroupId > 0)
                WorldActions_Turtle.NotifyTurtleTravelerDestroyedUnresolved(this);
            WorldComponent_InterceptionScheduler.Current?.UnregisterTraveler(this);
            if (isSettlementAmbushSally)
                WorldComponent_SettlementWatchIndex.Get()?.NotifyAmbushSallyDestroyed();
            if (assaultArtillerySupport && mission == TravelerMission.MortarStrike)
                WD_AssaultArtillerySupport.NotifyAssaultShellRemoved(this);
            PlayerWdRaidDispatchUtil.NotifyDestroyedBeforeContact(this);
            if (isNimbleScout)
                WorldActions_Scout.RecordScoutKillBearing(this);
            if (destroyedByFaction?.IsPlayer == true)
                NpcRaidKillGoodwillUtility.TryRewardPlayerForKillingTraveler(this, playerAttributed: true);
            WorldActions_PlayerScout.NotifyPlayerScoutDestroyedIfNeeded(this);
            WorldComponent_SettlementIntel.Get()?.NotifyTravelerFullyDestroyed(this);

            base.Destroy();
        }

        public override void SpawnSetup()
        {
            base.SpawnSetup();
            bool newlyLive = false;
            if (!liveTravelers.Contains(this))
            {
                liveTravelers.Add(this);
                ActiveCount = liveTravelers.Count;
                newlyLive = true;
            }
            tweenedPos = Find.WorldGrid.GetTileCenter(Tile);
            tweenFromCenter = tweenToCenter = tweenedPos;
            tweenFromTileId = tweenToTileId = Tile.tileId;
            if (spawnTick == 0) spawnTick = Find.TickManager.TicksGame;
            if (newlyLive)
                WorldComponent_InterceptionScheduler.Current?.RegisterTraveler(this);

            // FoW: hide until classified (absence from fowHiddenIds means visible → spawn flash).
            // Then spot immediately so in-sight caravans appear on the same tick without waiting for first hop.
            if (newlyLive)
            {
                var intel = WorldComponent_SettlementIntel.Get();
                intel?.HideTravelerIconUntilClassified(this);
                if (intel != null && WorldComponent_SettlementIntel.IsTracking())
                    intel.TrySpotTravelerFromSettlementsAndCaravans(this);
            }

            // --- SURGICAL: Capture Initial Strength if not set yet ---
            if (initialStrength <= 0) initialStrength = travelerStrength;
            EnsureAttritionStrengthFloor();

            // projectedArrivalStrength is locked in exactly once by WD_PathFollower.StartPath,
            // using initialStrength × efficiency derived from the real launch-time path ticks.
            // Do NOT recompute it here: SpawnSetup runs before StartPath on fresh spawns
            // (destTile is still -1), and runs again on load where it would overwrite the
            // scribed value with a drifting "current tile" estimate.
        }

        /// <summary>World ticks remaining to <see cref="WD_PathFollower.destTile"/>: partial current hop + edges along the unconsumed <see cref="WD_PathFollower.curPath"/> (matches path follower).</summary>
        public float GetRemainingTravelTicks()
        {
            if (pather == null || !pather.moving) return 0f;
            return pather.GetRemainingTravelTicks();
        }

        /// <summary>Settings-derived attrition floor for the current Early / Mid-Late rest gate.</summary>
        public float GetSettingsAttritionFloor()
        {
            if (initialStrength <= 0f) return 0f;
            var seth = WorldDominationMod.settings;
            if (seth == null)
                return initialStrength * 0.4f;
            var manager = Find.World?.GetComponent<WorldComponent_SpreadManager>();
            if (TravelerAttritionRest.IsFeatureActive(seth, manager))
                return TravelerAttritionRest.RestThresholdStrength(this, seth);
            return initialStrength * (1f - Mathf.Clamp01(seth.maxTravelPercentageStrengthLoss));
        }

        /// <summary>Rebuild or refresh the live attrition floor. Never raises <see cref="travelerStrength"/>.</summary>
        public void EnsureAttritionStrengthFloor()
        {
            if (initialStrength <= 0f && travelerStrength > 0f)
                initialStrength = travelerStrength;

            float settingsFloor = GetSettingsAttritionFloor();
            if (attritionStrengthFloor < 0f)
            {
                attritionStrengthFloor = settingsFloor;
                if (travelerStrength + 0.01f < settingsFloor)
                {
                    attritionStrengthFloor = Mathf.Max(0f, travelerStrength);
                    attritionStrengthFloorCombatLowered = true;
                }
                return;
            }

            if (!attritionStrengthFloorCombatLowered)
                attritionStrengthFloor = settingsFloor;
        }

        /// <summary>
        /// Apply external strength damage (traps, artillery, clashes, taxes). May go below the travel floor
        /// and then lowers that floor to the surviving strength.
        /// </summary>
        public void ApplyExternalStrength(float after)
        {
            EnsureAttritionStrengthFloor();
            travelerStrength = Mathf.Max(0f, after);
            if (travelerStrength + 0.01f < attritionStrengthFloor)
            {
                attritionStrengthFloor = travelerStrength;
                attritionStrengthFloorCombatLowered = true;
            }
        }

        /// <summary>Copy a stored live floor onto a respawned traveler, then lower it if restored strength is below it.</summary>
        public void RestoreAttritionFloor(float storedFloor, bool combatLowered)
        {
            attritionStrengthFloor = storedFloor;
            attritionStrengthFloorCombatLowered = combatLowered;
            EnsureAttritionStrengthFloor();
            if (travelerStrength + 0.01f < attritionStrengthFloor)
            {
                attritionStrengthFloor = travelerStrength;
                attritionStrengthFloorCombatLowered = true;
            }
        }

        private void ClampAttritionToLiveFloor(float before, float liveFloor)
        {
            if (before + 0.01f >= liveFloor && travelerStrength < liveFloor)
                travelerStrength = liveFloor;
        }

        public override string GetInspectString()
        {
            int tick = Find.TickManager.TicksGame;
            if (tick == cachedInspectTick && cachedInspectString != null)
                return cachedInspectString;
            cachedInspectTick = tick;
            cachedInspectString = BuildInspectString();
            return cachedInspectString;
        }

        private string BuildInspectString()
        {
            StringBuilder sb = new StringBuilder();
            // Base implementation usually ends with \n; AppendLine would add another and create a blank inspect row.
            string baseInspect = base.GetInspectString();
            if (!baseInspect.NullOrEmpty())
                sb.AppendLine(baseInspect.TrimEnd('\r', '\n'));

            string relationLabel = WorldActions_Utils.GetRelationshipLabel(Faction).CapitalizeFirst();
            sb.AppendLine($"{"TSA_WD_Traveller_DiploStatus".Translate()}: {relationLabel}");

            // --- STRENGTH BREAKDOWN ---
            float currentEfficiency = (initialStrength > 0) ? (travelerStrength / initialStrength) : 1f;
            sb.AppendLine($"{"TSA_WD_StrengthAtDeparture".Translate()}: {travelerStrength:F0} / {initialStrength:F0} ({currentEfficiency.ToStringPercent()})");
            if (attritionResting)
                sb.AppendLine("TSA_WD_Traveller_AttritionResting".Translate());

            float ticksSinceDeparture = Find.TickManager.TicksGame - spawnTick;
            float daysSinceDeparture = ticksSinceDeparture / 60000f;

            string originLabel = TravelerEndpointUtility.IsLiveEndpoint(originObject)
                ? WdPlayerIntel.LabelForLetter(originObject)
                : (!packUpOriginLabel.NullOrEmpty()
                    ? packUpOriginLabel
                    : "TSA_WD_Traveller_Unknown".Translate().ToString());

            string destLabel = TravelerEndpointUtility.IsLiveEndpoint(targetObject)
                ? WdPlayerIntel.LabelForLetter(targetObject)
                : (pather != null ? pather.destTile.tileId.ToString() : "TSA_WD_Traveller_Unknown".Translate());
            sb.AppendLine($"{"TSA_WD_Traveller_Origin".Translate()}: {originLabel}");

            sb.AppendLine($"{"TSA_WD_Traveller_Destination".Translate()}: {destLabel}");

            sb.AppendLine($"{"TSA_WD_TimeSinceDeparture".Translate()}: {daysSinceDeparture:F1} {"TSA_WD_Days".Translate()}");
            if (cachedTotalTravelTicksAtLaunch >= 0f)
                sb.AppendLine($"{"TSA_WD_Traveller_TotalExpectedTravelTime".Translate()}: {(cachedTotalTravelTicksAtLaunch / 60000f):F1} {"TSA_WD_Days".Translate()}");
            else
                sb.AppendLine($"{"TSA_WD_Traveller_TotalExpectedTravelTime".Translate()}: {"TSA_WD_Traveller_Unknown".Translate()}");

            if (playerScoutExpireTick > 0 && mission == TravelerMission.Scout)
            {
                float left = Mathf.Max(0f, (playerScoutExpireTick - Find.TickManager.TicksGame) / 60000f);
                sb.AppendLine("TSA_WD_Intel_PlayerScout_LifetimeLeft".Translate(left.ToString("F1")));
            }

            return sb.ToString().TrimEnd('\r', '\n');
        }

        public override void DrawExtraSelectionOverlays()
        {
            base.DrawExtraSelectionOverlays();
            WD_RadiusOverlayPrefs.DrawSelectDrivenIfNeeded(this);
            if (!PlanetSurfaceWorldActions.IsPlanetSurfaceLayerSelected()) return;
            // Scout remaining stops (orange building-project markers) — independent of path zoom hide.
            WorldActions_PlayerScout.DrawScoutWaypointsIfSelected(this);
            // Path must live here — not in Draw(). When always-show-icon is on,
            // Patch_WdWorldObjectNoExpandingIcon skips both world-object draw layers,
            // so Draw() never runs for travelers (expanding OnGUI icon still does).
            if (WD_WorldMapZoomUtil.IsZoomedTooFarOut(WD_WorldMapZoomUtil.TravelerPathHideAltitudePercent))
                return;
            // Always draw this caravan's route to its current destination (white), like other travelers.
            // The orange full-project corridor is drawn from the outpost/colony selection overlay only.
            pather?.DrawPathHelper();
        }

        /// <summary>Outpost/colony construction and fortify crews that travel to a worksite tile (no <see cref="targetObject"/>).</summary>
        public static bool IsConstructionMission(TravelerMission m) =>
            m == TravelerMission.RoadBuilding
            || m == TravelerMission.RoadBlock
            || m == TravelerMission.SpikeTrap
            || m == TravelerMission.AtTurret
            || m == TravelerMission.WatchTower
            || m == TravelerMission.Decontamination
            || m == TravelerMission.NpcFortify
            || m == TravelerMission.NpcAtTurret;

        /// <summary>
        /// When an outpost/colony is selected, draw white routes for its active construction crews.
        /// Orange project corridors alone do not show which caravan is going where.
        /// </summary>
        public static void DrawConstructionTravelerPathsForOrigin(WorldObject origin)
        {
            if (origin == null || origin.Destroyed) return;
            if (!Find.WorldSelector.IsSelected(origin)) return;
            if (WD_WorldMapZoomUtil.IsZoomedTooFarOut(WD_WorldMapZoomUtil.TravelerPathHideAltitudePercent))
                return;

            for (int i = 0; i < liveTravelers.Count; i++)
            {
                WorldObject_Traveler t = liveTravelers[i];
                if (t == null || t.Destroyed) continue;
                if (t.originObject != origin) continue;
                if (!IsConstructionMission(t.mission)) continue;
                t.pather?.DrawPathHelper();
            }
        }

        public void BeginAntiAirLeadFlight(Vector3 from, Vector3 to, float ticks)
        {
            antiAirLeadFlight = true;
            antiAirLeadFrom = from;
            antiAirLeadTo = to;
            antiAirLeadTicksTotal = Mathf.Max(1f, ticks);
            antiAirLeadTicksLeft = antiAirLeadTicksTotal;
            tweenedPos = from;
            pather?.StopDead();
        }

        /// <summary>
        /// Remember the current <see cref="targetObject"/> as the launch destination if not already captured.
        /// Call before any mid-travel retarget (ToO, maraud, choke, AT detour).
        /// </summary>
        public void CaptureOriginalTargetIfUnset()
        {
            if (originalTargetObject != null) return;
            if (!TravelerEndpointUtility.IsLiveEndpoint(targetObject)) return;
            originalTargetObject = targetObject;
        }

        /// <summary>True if the shell’s strike target no longer exists (destroyed or despawned). Manual and auto shells both use this to despawn mid-flight.</summary>
        private bool MortarStrikePrimaryTargetGone()
            => targetObject == null || targetObject.Destroyed;

        /// <summary>
        /// AT shells that never reach <see cref="WorldActions_Traveler.ExecuteMortarStrike"/> (target died mid-flight,
        /// leaked stationary shell) still need an action-log miss line.
        /// </summary>
        private void TryLogUnresolvedAtShellMiss()
        {
            if (!IsAtTurretShell()) return;
            if (!(originObject is WorldObject_AT_Turret atGun) || atGun.Destroyed) return;
            AtTurretNotifyUtility.NotifyShellMiss(atGun, targetObject);
        }

        internal static bool IsShellMission(TravelerMission m) =>
            m == TravelerMission.MortarStrike || m == TravelerMission.AntiAirStrike;

        /// <summary>
        /// Same cadence as vanilla <see cref="Caravan"/>: path + tween live in <see cref="TickInterval"/>,
        /// so updates batch when the world map is not selected (<see cref="WorldObject.UpdateRateTicks"/>).
        /// </summary>
        protected override void TickInterval(int delta)
        {
            base.TickInterval(delta);
            if (Destroyed || delta <= 0)
                return;

            if (antiAirLeadFlight && mission == TravelerMission.AntiAirStrike)
            {
                TickAntiAirLeadFlight(delta);
                return;
            }

            pather?.PatherTick(delta);
            if (Destroyed)
                return;

            if (WorldActions_PlayerScout.TryExpirePlayerScoutIfLifetimeElapsed(this))
                return;

            // Ballistic drop pods skip per-tile intel; paint FoW on an interval while airborne.
            if (IsDropPodRevealObserver(this)
                && WorldComponent_SettlementIntel.IsTracking()
                && this.IsHashIntervalTick(120, delta))
                WorldComponent_SettlementIntel.Get()?.TrySpotTravelerFromSettlementsAndCaravans(this);

            if (mission == TravelerMission.DesperationRally && desperationIsHost
                && this.IsHashIntervalTick(250, delta))
                WorldActions_AssaultRally.TickRallyHost(this);

            if (mission == TravelerMission.MassRelocation && desperationIsHost && vanguardGroupId > 0
                && this.IsHashIntervalTick(250, delta))
                WorldActions_PackUp.TickVanguardRallyHost(this);

            TryRetryDeferredRaidArrival(delta);

            // Rare mid-travel diplomacy: raid columns (incl. Invasion) dissolve+refund if no longer hostile.
            if (IsRaidMission(mission)
                && this.IsHashIntervalTick(2500, delta)
                && !Destroyed)
            {
                var hostMgr = Find.World?.GetComponent<WorldComponent_SpreadManager>();
                Raid_Simulated.TryAbortAndDestroyIfNoLongerHostile(this, originObject, targetObject, hostMgr);
                if (Destroyed) return;
            }

            if (!IsShellMission(mission)
                && (pather == null || !pather.moving)
                && this.IsHashIntervalTick(TravelerMotionGuard.TrenchChoiceReopenHashInterval, delta))
                TravelerMotionGuard.TryReopenTrenchInterceptChoiceIfNeeded(this);

            if (!IsShellMission(mission)
                && (pather == null || !pather.moving)
                && this.IsHashIntervalTick(TravelerMotionGuard.StrandedHealHashInterval, delta))
                TravelerMotionGuard.TryHealStrandedMotion(this);

            if ((mission == TravelerMission.RapidResponseIntercept || mission == TravelerMission.RaidBribe)
                && this.IsHashIntervalTick(180, delta))
                RefreshRapidResponseInterceptPath(false);

            // Ballistic AA targets keep Tile at launch; NPC T4 scan is sparse (3× interval, round-robin).
            // Re-wake periodically so flak engages when hop progress enters AA range (fire gate is current-pos only).
            if (pather != null && pather.moving
                && AntiAirFireUtils.IsAirborneAaTarget(this)
                && this.IsHashIntervalTick(60, delta)
                && spawnTick != Find.TickManager.TicksGame)
            {
                AntiAirFireUtils.WakeAllForDropPod(this, logSkips: false);
            }

            if (IsShellMission(mission) && pather != null && pather.moving
                && this.IsHashIntervalTick(60, delta) && MortarStrikePrimaryTargetGone())
            {
                TryLogUnresolvedAtShellMiss();
                Destroy();
                return;
            }

            // Safety net: a mortar/flak shell should always be either in flight or already destroyed on arrival.
            // If one ends up stationary (moving == false) on a later tick, it has leaked; clean it up.
            // O(1), mission-gated; excludes the spawn tick (StartPath runs synchronously that frame).
            if (IsShellMission(mission)
                && !antiAirLeadFlight
                && (pather == null || !pather.moving)
                && spawnTick != Find.TickManager.TicksGame)
            {
                if (Prefs.DevMode)
                    Log.Warning($"[TSA WD] Cleaning up stationary shell \"{Label}\" (leaked stuck on world map).");
                TryLogUnresolvedAtShellMiss();
                Destroy();
                return;
            }

            // Mortar shells and drop-pod warehouse / RR / raid drop pods ignore attrition (paid at launch or in-flight for seconds).
            // Stationary travelers (DesperationRally host wait, stopped caravans) do not bleed strength — only movers.
            // Mid/Late attrition rest: regenerate while parked, then resume path.
            var seth = WorldDominationMod.settings;
            if (seth == null)
            {
                // fall through without attrition/rest
            }
            else if (attritionResting)
            {
                TravelerAttritionRest.TickRestingRegen(this, seth, delta);
            }
            else
            {
                bool skipAttrition = IsShellMission(mission)
                    || mission == TravelerMission.RapidResponseDropPod
                    || mission == TravelerMission.RaidDropPod
                    || mission == TravelerMission.RaidGravship
                    || WD_PathFollower.IsBallisticWorldFlight(this)
                    || pather == null
                    || !pather.moving;
                if (!skipAttrition && this.IsHashIntervalTick(180, delta))
                {
                    float intervalRate = (seth.strengthLossPerHour / 2500f) * 180f;
                    float attritionMult = 1f;
                    var manager = Find.World?.GetComponent<WorldComponent_SpreadManager>();
                    if (manager != null && Faction == manager.expansionistZealFaction && Find.TickManager.TicksGame < manager.expansionistZealExpiryTick)
                        attritionMult = seth.zealAttritionMult;
                    intervalRate *= attritionMult;

                    float before = travelerStrength;
                    travelerStrength = Mathf.Max(0f, travelerStrength * (1f - intervalRate));

                    EnsureAttritionStrengthFloor();
                    float liveFloor = attritionStrengthFloor;
                    bool restActive = TravelerAttritionRest.IsFeatureActive(seth, manager);
                    if (restActive && initialStrength > 0f)
                    {
                        float threshold = TravelerAttritionRest.RestThresholdStrength(this, seth);
                        if (before >= threshold)
                        {
                            // Attrition-only crossing: clamp at rest floor; optionally begin rest.
                            if (travelerStrength < threshold)
                                travelerStrength = threshold;
                            if (travelerStrength <= threshold + 0.01f
                                && TravelerAttritionRest.CanBeginRest(this, seth))
                            {
                                TravelerAttritionRest.BeginRest(this);
                            }
                        }
                        else
                        {
                            // Already below rest threshold: attrition may not raise strength.
                            // Combat-lowered floors still clamp further travel loss.
                            ClampAttritionToLiveFloor(before, liveFloor);
                        }
                    }
                    else
                    {
                        ClampAttritionToLiveFloor(before, liveFloor);
                    }

                    bool shouldExpire = travelerStrength <= 0.01f;
                    if (shouldExpire)
                    {
                        // Strength ran out under fire: this is a kill, not a cancellation, so cargo is lost.
                        PlayerWdRaidDispatchUtil.MarkDestroyedByEnvironment(this);
                        TravelerEndpointUtility.AbortTraveler(
                            this, "TSA_WD_Log_TravelerExpired".Translate(Label), manager, refundCargo: false);
                        return;
                    }
                }
            }

            Vector3 targetRoot;
            if (pather != null && pather.moving && pather.nextTile.Valid)
            {
                // Off-camera LOD: advance pather above; snap DrawPos to current tile only when the tile changes.
                // Avoids per-tick hop blend / Slerp for travelers the player cannot see. Ballistic single-hop
                // flights (mortar/AT shells, drop pods) are excluded: their Tile stays pinned at the launch tile
                // for the whole flight, so this shortcut would freeze DrawPos at the origin the entire time and
                // misplace impact/flak FX. Ballistic flights are short, so always Slerping them is cheap.
                if (!WorldObjectSelectionUtility.VisibleToCameraNow(this) && !WD_PathFollower.IsBallisticWorldFlight(this))
                {
                    int tileId = Tile.tileId;
                    if (tweenFromTileId != tileId || tweenToTileId != tileId)
                    {
                        tweenedPos = Find.WorldGrid.GetTileCenter(Tile);
                        tweenFromCenter = tweenToCenter = tweenedPos;
                        tweenFromTileId = tweenToTileId = tileId;
                        cachedShellFacingValid = false;
                    }
                    return;
                }

                EnsureTweenHopCenters(Tile.tileId, pather.nextTile.tileId);
                // Direct hop lerp (vanilla CaravanTweenerUtility style). Ballistic must Slerp so DrawPos
                // stays on the planet surface — a linear chord goes through the globe.
                float pct = 1f - (pather.nextTileCostLeft / Mathf.Max(0.001f, pather.nextTileCostTotal));
                pct = Mathf.Clamp01(pct);
                if (WD_PathFollower.IsBallisticWorldFlight(this))
                    targetRoot = Vector3.Slerp(tweenFromCenter, tweenToCenter, pct);
                else
                    targetRoot = tweenToCenter * pct + tweenFromCenter * (1f - pct);
            }
            else
            {
                int tileId = Tile.tileId;
                if (tweenFromTileId != tileId || tweenToTileId != tileId)
                {
                    tweenFromCenter = tweenToCenter = Find.WorldGrid.GetTileCenter(Tile);
                    tweenFromTileId = tweenToTileId = tileId;
                    cachedShellFacingValid = false;
                }
                targetRoot = tweenFromCenter;
            }
            // Direct assignment — no spring follow (cheaper every tick; matches caravan hop blend).
            tweenedPos = targetRoot;
        }

        private void TickAntiAirLeadFlight(int delta)
        {
            if (this.IsHashIntervalTick(60, delta) && MortarStrikePrimaryTargetGone())
            {
                antiAirLeadFlight = false;
                Destroy();
                return;
            }

            antiAirLeadTicksLeft -= delta;
            float total = Mathf.Max(0.001f, antiAirLeadTicksTotal);
            float pct = Mathf.Clamp01(1f - antiAirLeadTicksLeft / total);
            tweenedPos = Vector3.Slerp(antiAirLeadFrom, antiAirLeadTo, pct);

            if (antiAirLeadTicksLeft > 0f)
                return;

            antiAirLeadFlight = false;
            WorldActions_Traveler.FinishAntiAirShell(this);
        }

        private void EnsureTweenHopCenters(int fromTileId, int toTileId)
        {
            if (tweenFromTileId == fromTileId && tweenToTileId == toTileId)
                return;
            WorldGrid grid = Find.WorldGrid;
            tweenFromCenter = grid.GetTileCenter(fromTileId);
            tweenToCenter = grid.GetTileCenter(toTileId);
            tweenFromTileId = fromTileId;
            tweenToTileId = toTileId;
            cachedShellFacingValid = false;
        }

        /// <summary>
        /// After a ballistic <see cref="WD_PathFollower.StartPath"/>, nudge the hop start along the great-circle
        /// toward the aim tile. <paramref name="fractionOfTileRadius"/> 1 = roughly the tile edge (halfway to the
        /// neighbor center); 0.8 keeps the muzzle flash inside the origin tile but clearly off-center.
        /// </summary>
        public void ApplyBallisticSpawnOffsetTowardAim(float fractionOfTileRadius = 0.8f)
        {
            if (pather == null || !pather.moving || !pather.nextTile.Valid) return;
            WorldGrid grid = Find.WorldGrid;
            if (grid == null) return;
            int fromId = Tile.tileId;
            int toId = pather.nextTile.tileId;
            if (fromId < 0 || toId < 0 || fromId == toId) return;

            EnsureTweenHopCenters(fromId, toId);
            float approxDist = Mathf.Max(1f, grid.ApproxDistanceInTiles(fromId, toId));
            // Half a tile toward dest ≈ 0.5 / hopDistance along the full hop slerp.
            float t = Mathf.Clamp01((0.5f * Mathf.Clamp01(fractionOfTileRadius)) / approxDist);
            tweenFromCenter = Vector3.Slerp(tweenFromCenter, tweenToCenter, t);
            tweenedPos = tweenFromCenter;
            cachedShellFacingValid = false;
        }

        /// <summary>
        /// After ArrivalAction StopDead, post-load grace or busy outpost defense can defer resolution.
        /// Retry via <see cref="WorldActions_Traveler.ExecuteArrival"/> (handles colony + outpost correctly).
        /// </summary>
        private void TryRetryDeferredRaidArrival(int delta)
        {
            if (!IsRaidMission(mission) || Destroyed)
                return;
            if (pather == null || pather.moving)
                return;
            if (!TravelerEndpointUtility.IsLiveEndpoint(targetObject))
                return;
            if (targetObject.Tile != Tile)
                return;
            if (WdPostLoadGuard.ShouldDeferTravelerArrival())
                return;
            if (targetObject is WorldObject_WD_Outpost outpost && outpost.BlocksAutoRaidResolution())
                return;
            if (!this.IsHashIntervalTick(60, delta))
                return;

            int prev = pather.previousTileId;
            WorldActions_Traveler.ExecuteArrival(this, prev);
            if (!Destroyed
                && (pather == null || !pather.moving)
                && !TravelerMotionGuard.IsIntentionallyStationary(this))
                Destroy();
        }

        /// <summary>
        /// Lead-intercept pathing for Rapid Response and raid bribes: cut off ahead on the target's route when possible,
        /// wait on that tile, or close directly if already between the target and its destination (never flee toward dest).
        /// </summary>
        public void RefreshRapidResponseInterceptPath(bool force)
        {
            if (pather == null) return;
            if (mission != TravelerMission.RapidResponseIntercept && mission != TravelerMission.RaidBribe) return;

            // Feature C (real-caravan ambush/RR): no lead-intercept math (real Caravan_PathFollower, not WD_PathFollower) —
            // simply keep re-aiming at the caravan's current tile. WD_SameTileTravelerClash.AfterTravelerLanded_TravelerVsCaravan
            // resolves the actual encounter for free once this traveler lands on the caravan's tile.
            if (targetObject is Caravan caravanTarget)
            {
                if (caravanTarget.Destroyed || !caravanTarget.Spawned)
                {
                    AbortRapidResponseIfTargetLost();
                    return;
                }
                if (caravanTarget.Tile != Tile && TryAbortSettlementAmbushIfTargetEscaped(caravanTarget.Tile))
                    return;
                RefreshRapidResponseInterceptPathForCaravan(caravanTarget, force);
                return;
            }

            if (!(targetObject is WorldObject_Traveler target) || target.Destroyed)
            {
                AbortRapidResponseIfTargetLost();
                return;
            }
            int targetTile = target.Tile;
            if (targetTile < 0)
            {
                AbortRapidResponseIfTargetLost();
                return;
            }

            if (targetTile != Tile && TryAbortSettlementAmbushIfTargetEscaped(targetTile))
                return;

            // Same tile: RR clashes / bribe delivers.
            if (targetTile == Tile)
            {
                if (pather.moving)
                    pather.StopDead();
                CompleteMovingTargetMeetupIfPossible();
                return;
            }

            int interceptTile = ResolveRapidResponseInterceptTile(target);
            if (interceptTile < 0) interceptTile = targetTile;
            interceptTile = ClampRapidResponseAimNotAwayFromHostile(interceptTile, target);

            if (!force && interceptTile == lastRapidResponseInterceptTile && targetTile == lastRapidResponseTargetTile) return;
            lastRapidResponseTargetTile = targetTile;
            lastRapidResponseInterceptTile = interceptTile;

            // Ahead on the hostile's route: wait here; do not path further toward their destination.
            if (interceptTile == Tile)
            {
                if (pather.moving)
                    pather.StopDead();
                return;
            }

            if (pather.destTile.Valid && pather.destTile.tileId == interceptTile) return;
            PlanetTile interceptPlanetTile = PlanetSurfaceWorldActions.PlanetTileForWdTravel(interceptTile, this);
            if (!pather.RetargetDestinationAfterCurrentHop(interceptPlanetTile))
                pather.StartPath(interceptPlanetTile, skipLaunchTravelCache: true);
        }

        /// <summary>
        /// Settlement ambush and Rapid Response both use this mission. If the quarry is destroyed or despawns
        /// mid-chase, refund strength to the origin (same as arrival abort / cancel gizmo) — unless the
        /// intercept is close enough to the defended site for late-assist hold.
        /// </summary>
        private void AbortRapidResponseIfTargetLost()
        {
            if (mission != TravelerMission.RapidResponseIntercept) return;
            if (Destroyed || rapidResponseStrengthRefunded) return;

            // Already parked for late assist at a live site: stay until raid resolve consumes us.
            if (lateAssistHeldSite != null && !lateAssistHeldSite.Destroyed)
            {
                pather?.StopDead();
                return;
            }

            WorldObject defendedSite = null;
            if (targetObject is WorldObject_Traveler quarry)
                defendedSite = quarry.targetObject;
            if (defendedSite == null || defendedSite.Destroyed)
                defendedSite = lateAssistHeldSite;
            if (RapidResponseLateAssistUtility.TryBeginHold(this, defendedSite))
                return;

            var manager = Find.World?.GetComponent<WorldComponent_SpreadManager>();
            TravelerEndpointUtility.AbortTraveler(
                this,
                "TSA_WD_Log_RapidResponseAborted".Translate(originObject?.LabelCap ?? "?").ToString(),
                manager,
                refundCargo: true,
                category: SpreadLogCategory.Raid);
        }

        /// <summary>Feature C sally: give up if the quarry is farther than <see cref="SettlementAmbushUtility.PursuitRangeMult"/> × the origin's ambush watch range.</summary>
        private bool TryAbortSettlementAmbushIfTargetEscaped(int targetTile)
        {
            if (!isSettlementAmbushSally || mission != TravelerMission.RapidResponseIntercept) return false;
            if (Destroyed || rapidResponseStrengthRefunded) return false;
            if (targetTile < 0) return false;
            if (!TravelerEndpointUtility.IsLiveEndpoint(originObject)) return false;
            int originTile = originObject.Tile;
            if (originTile < 0) return false;

            var manager = Find.World?.GetComponent<WorldComponent_SpreadManager>();
            if (manager == null) return false;
            int dist = WorldActions_Utils.GetDistance(originTile, targetTile, manager);
            float watch = SettlementAmbushUtility.GetWatchRangeTiles(originObject, WorldDominationMod.settings);
            if (dist <= watch * SettlementAmbushUtility.PursuitRangeMult) return false;

            bool notifyPlayer = targetObject?.Faction != null && targetObject.Faction.IsPlayer;
            TravelerEndpointUtility.AbortTraveler(
                this,
                "TSA_WD_Log_SettlementAmbushPursuitStopped".Translate(originObject.LabelCap).ToString(),
                manager);
            if (notifyPlayer)
                Messages.Message("TSA_WD_Message_SettlementAmbushPursuitStopped".Translate(), MessageTypeDefOf.NeutralEvent);
            return true;
        }

        private void RefreshRapidResponseInterceptPathForCaravan(Caravan target, bool force)
        {
            if (target == null || target.Destroyed || !target.Spawned) return;
            int targetTile = target.Tile;
            if (targetTile < 0) return;

            if (targetTile == Tile)
            {
                if (pather.moving)
                    pather.StopDead();
                return;
            }

            if (!force && targetTile == lastRapidResponseTargetTile) return;
            lastRapidResponseTargetTile = targetTile;
            lastRapidResponseInterceptTile = targetTile;

            if (pather.destTile.Valid && pather.destTile.tileId == targetTile) return;
            PlanetTile targetPlanetTile = PlanetSurfaceWorldActions.PlanetTileForWdTravel(targetTile, this);
            if (!pather.RetargetDestinationAfterCurrentHop(targetPlanetTile))
                pather.StartPath(targetPlanetTile, skipLaunchTravelCache: true);
        }

        private void CompleteMovingTargetMeetupIfPossible()
        {
            if (mission == TravelerMission.RapidResponseIntercept)
                WorldActions_Traveler.TryCompleteRapidResponseSameTile(this);
            else if (mission == TravelerMission.RaidBribe)
                WorldActions_Traveler.TryCompleteRaidBribeSameTile(this);
        }

        private int ResolveRapidResponseInterceptTile(WorldObject_Traveler target)
        {
            if (target == null || target.Destroyed) return -1;
            WorldGrid grid = Find.WorldGrid;
            if (grid == null) return target.Tile;

            // Already ahead on the hostile's route: meet them (or wait). Do not cut further toward their destination.
            if (IsBetweenHostileAndItsDestination(target))
                return ResolveChaseHostileTile(target);

            int bestLateTile = target.Tile;
            float bestLateTicks = float.MaxValue;
            if (TryUseRapidResponseInterceptCandidate(target.Tile, 0f, ref bestLateTile, ref bestLateTicks, out int reachableTile))
                return reachableTile;

            WD_PathFollower tp = target.pather;
            if (tp == null || !tp.moving)
                return bestLateTile;

            float targetEta = Mathf.Max(0f, tp.nextTileCostLeft) * Mathf.Max(1, target.ticksPerMove);
            if (tp.nextTile.Valid)
            {
                if (TryUseRapidResponseInterceptCandidate(tp.nextTile.tileId, targetEta, ref bestLateTile, ref bestLateTicks, out reachableTile))
                {
                    // Prefer aiming further along the path when we already know the path.
                    WorldPath pathEarly = tp.curPath;
                    if (pathEarly != null && pathEarly.Found && pathEarly.NodesLeftCount > 0)
                        return AdvanceRapidResponseAimAlongPath(pathEarly, -1, reachableTile);
                    return reachableTile;
                }
            }

            WorldPath path = tp.curPath;
            if (path != null && path.Found)
            {
                int fromTile = tp.nextTile.Valid ? tp.nextTile.tileId : target.Tile;
                int maxLookahead = Mathf.Min(path.NodesLeftCount, 20);
                for (int i = 0; i < maxLookahead; i++)
                {
                    PlanetTile node = path.Peek(i);
                    if (!node.Valid) continue;
                    targetEta += TravelUtils.GetTravelerHopDifficultyUnits(fromTile, node) * Mathf.Max(1, target.ticksPerMove);
                    fromTile = node.tileId;
                    if (TryUseRapidResponseInterceptCandidate(node.tileId, targetEta, ref bestLateTile, ref bestLateTicks, out reachableTile))
                        return AdvanceRapidResponseAimAlongPath(path, i, reachableTile);
                }
            }

            return bestLateTile;
        }

        /// <summary>True when we are closer to the hostile's destination than they are, and roughly on their corridor.</summary>
        private bool IsBetweenHostileAndItsDestination(WorldObject_Traveler target)
        {
            if (target == null) return false;
            WD_PathFollower tp = target.pather;
            WorldGrid grid = Find.WorldGrid;
            if (grid == null || tp == null || !tp.moving || !tp.destTile.Valid) return false;

            int us = Tile;
            int hostile = target.Tile;
            int dest = tp.destTile.tileId;
            if (us < 0 || hostile < 0 || dest < 0) return false;

            float hostileToDest = grid.ApproxDistanceInTiles(hostile, dest);
            float usToDest = grid.ApproxDistanceInTiles(us, dest);
            float usToHostile = grid.ApproxDistanceInTiles(us, hostile);
            if (usToDest >= hostileToDest - 0.5f) return false;

            // Corridor check: us lies near the hostile→dest geodesic.
            float slack = usToHostile + usToDest - hostileToDest;
            return slack <= 2.5f;
        }

        /// <summary>Aim at the hostile (next hop if moving). Prefer meeting them over sitting on a cut-off tile behind us.</summary>
        private static int ResolveChaseHostileTile(WorldObject_Traveler target)
        {
            if (target == null) return -1;
            int chaseTile = target.Tile;
            WD_PathFollower tp = target.pather;
            if (tp != null && tp.moving && tp.nextTile.Valid)
                chaseTile = tp.nextTile.tileId;
            return chaseTile;
        }

        /// <summary>Never path to a tile farther from the hostile than we already are (that reads as fleeing).</summary>
        private int ClampRapidResponseAimNotAwayFromHostile(int aimTile, WorldObject_Traveler target)
        {
            WorldGrid grid = Find.WorldGrid;
            if (grid == null || target == null || aimTile < 0) return aimTile;

            int us = Tile;
            int hostile = target.Tile;
            if (us < 0 || hostile < 0) return aimTile;

            float distUs = grid.ApproxDistanceInTiles(us, hostile);
            float distAim = grid.ApproxDistanceInTiles(aimTile, hostile);
            if (distAim <= distUs + 0.5f)
                return aimTile;

            int chase = ResolveChaseHostileTile(target);
            // If chase would also be farther (rare), wait in place.
            if (chase < 0) return us;
            float distChase = grid.ApproxDistanceInTiles(chase, hostile);
            return distChase <= distUs + 0.5f ? chase : us;
        }

        /// <summary>After the first viable intercept tile on the target path, aim +2 nodes further (clamp to path end).</summary>
        private static int AdvanceRapidResponseAimAlongPath(WorldPath path, int foundIndex, int fallbackTile)
        {
            if (path == null || !path.Found) return fallbackTile;
            int nodes = path.NodesLeftCount;
            if (nodes <= 0) return fallbackTile;
            int aimIndex = foundIndex < 0
                ? Mathf.Min(1, nodes - 1) // nextTile was viable → aim ~2 into path (index 1)
                : Mathf.Min(foundIndex + 2, nodes - 1);
            if (aimIndex < 0) return fallbackTile;
            PlanetTile node = path.Peek(aimIndex);
            return node.Valid ? node.tileId : fallbackTile;
        }

        private bool TryUseRapidResponseInterceptCandidate(int candidateTile, float targetEtaTicks, ref int bestLateTile, ref float bestLateTicks, out int reachableTile)
        {
            reachableTile = -1;
            if (candidateTile < 0) return false;
            float responseEta = EstimateRapidResponseTicksTo(candidateTile);
            if (responseEta <= targetEtaTicks)
            {
                reachableTile = candidateTile;
                return true;
            }

            float lateTicks = responseEta - targetEtaTicks;
            if (lateTicks < bestLateTicks)
            {
                bestLateTicks = lateTicks;
                bestLateTile = candidateTile;
            }
            return false;
        }

        private float EstimateRapidResponseTicksTo(int tile)
        {
            if (tile < 0 || Find.WorldGrid == null) return 0f;
            if (tile == Tile) return 0f;
            float ticksPerTile = Mathf.Max(1, ticksPerMove);
            if (pather != null && pather.moving && pather.nextTile.Valid)
            {
                if (pather.nextTile.tileId == tile)
                    return Mathf.Max(0f, pather.nextTileCostLeft) * ticksPerTile;
                return Mathf.Max(0f, pather.nextTileCostLeft) * ticksPerTile
                    + Mathf.Max(1f, Find.WorldGrid.ApproxDistanceInTiles(pather.nextTile.tileId, tile)) * ticksPerTile;
            }
            return Mathf.Max(1f, Find.WorldGrid.ApproxDistanceInTiles(Tile, tile)) * ticksPerTile;
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Deep.Look(ref pather, "pather", this);
            Scribe_Values.Look(ref mission, "mission");
            Scribe_Values.Look(ref travelerStrength, "travelerStrength");
            Scribe_Values.Look(ref initialStrength, "initialStrength");
            Scribe_Values.Look(ref projectedArrivalStrength, "projectedArrivalStrength");
            Scribe_Values.Look(ref attritionStrengthFloor, "attritionStrengthFloor", -1f);
            Scribe_Values.Look(ref attritionStrengthFloorCombatLowered, "attritionStrengthFloorCombatLowered", false);
            Scribe_Collections.Look(ref trenchResolvedOwnerIds, "trenchResolvedOwnerIds", LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit && trenchResolvedOwnerIds == null)
                trenchResolvedOwnerIds = new List<int>();
            Scribe_Values.Look(ref attritionResting, "attritionResting", false);
            Scribe_Values.Look(ref attritionRestDestTile, "attritionRestDestTile", -1);
            Scribe_Values.Look(ref lastHostileFireTick, "lastHostileFireTick", -1);
            Scribe_Values.Look(ref packUpRequiresRefound, "packUpRequiresRefound", false);
            Scribe_Values.Look(ref packUpOriginLabel, "packUpOriginLabel");
            Scribe_Values.Look(ref massRelocationDestTile, "massRelocationDestTile", -1);
            Scribe_Values.Look(ref massRelocationTier, "massRelocationTier", SettlementTier.T1);
            Scribe_Values.Look(ref massRelocationDefensiveStrength, "massRelocationDefensiveStrength", 0f);
            Scribe_Values.Look(ref vanguardGroupId, "vanguardGroupId", 0);
            Scribe_Values.Look(ref isInvasionRaid, "isInvasionRaid", false);
            Scribe_Values.Look(ref isDesperationRaid, "isDesperationRaid", false);
            Scribe_Values.Look(ref desperationGroupId, "desperationGroupId", 0);
            Scribe_Values.Look(ref desperationExpectedCount, "desperationExpectedCount", 0);
            Scribe_Values.Look(ref desperationArrivedCount, "desperationArrivedCount", 0);
            Scribe_Values.Look(ref desperationWaitUntilTick, "desperationWaitUntilTick", -1);
            Scribe_Values.Look(ref desperationIsHost, "desperationIsHost", false);
            Scribe_Values.Look(ref desperationAggressorFactionId, "desperationAggressorFactionId", -1);
            Scribe_Values.Look(ref turtleGroupId, "turtleGroupId", 0);
            Scribe_Values.Look(ref turtleExpectedCount, "turtleExpectedCount", 0);
            Scribe_Values.Look(ref turtleArrivedCount, "turtleArrivedCount", 0);
            Scribe_Values.Look(ref turtleLeafResolved, "turtleLeafResolved", false);
            Scribe_Values.Look(ref spikeTrapsTriggered, "spikeTrapsTriggered", 0);
            Scribe_Values.Look(ref pollutionDamageWarned, "pollutionDamageWarned", false);
            Scribe_Values.Look(ref ticksPerMove, "ticksPerMove", DefaultTicksPerMove);
            Scribe_Values.Look(ref cachedTotalTravelTicksAtLaunch, "cachedTotalTravelTicksAtLaunch", -1f);
            Scribe_References.Look(ref originObject, "originObject");
            Scribe_References.Look(ref targetObject, "targetObject");
            Scribe_References.Look(ref originalTargetObject, "originalTargetObject");
            Scribe_Values.Look(ref playerOrderedTrader, "playerOrderedTrader", false);
            Scribe_Defs.Look(ref orderedTraderKind, "orderedTraderKind");
            Scribe_Values.Look(ref raidOrderOutcome, "raidOrderOutcome", RaidOrderOutcome.PlayerOutpostConquestMenu);
            Scribe_Values.Look(ref alliedRaidOrderGoodwillPaid, "alliedRaidOrderGoodwillPaid", 0);
            Scribe_Values.Look(ref alliedRaidOrderGoodwillRefunded, "alliedRaidOrderGoodwillRefunded", false);
            Scribe_Values.Look(ref playerColonyRaidCooldownReservationTick, "playerColonyRaidCooldownReservationTick", -1);
            Scribe_Values.Look(ref targetRaidDefenseCooldownReservationTick, "targetRaidDefenseCooldownReservationTick", -1);
            Scribe_Values.Look(ref cachedTargetKind, "cachedTargetKind", RaidLaunchTargetKind.NPC);
            Scribe_Values.Look(ref targetOfOpportunityRetargets, "targetOfOpportunityRetargets", 0);
            Scribe_Values.Look(ref maraudingChainCount, "maraudingChainCount", 0);
            Scribe_Values.Look(ref totalTargetChanges, "totalTargetChanges", 0);
            Scribe_Values.Look(ref lastOpportunityEvalTick, "lastOpportunityEvalTick", -99999);
            Scribe_Values.Look(ref isTurretDetour, "isTurretDetour", false);
            Scribe_Values.Look(ref npcKillGoodwillGranted, "npcKillGoodwillGranted", false);
            // Legacy single-flag saves: treat as proximity + hit budget fully spent.
            bool legacyAtTurretDetourConsumed = false;
            Scribe_Values.Look(ref legacyAtTurretDetourConsumed, "atTurretDetourConsumed", false);
            Scribe_Values.Look(ref atTurretProximityDetourConsumed, "atTurretProximityDetourConsumed", false);
            Scribe_Values.Look(ref atTurretHitDetourCount, "atTurretHitDetourCount", 0);
            Scribe_Values.Look(ref advancedBuildDefName, "advancedBuildDefName");
            if (Scribe.mode == LoadSaveMode.LoadingVars && legacyAtTurretDetourConsumed)
            {
                atTurretProximityDetourConsumed = true;
                if (atTurretHitDetourCount < AtTurretRetaliationUtility.MaxHitDetours)
                    atTurretHitDetourCount = AtTurretRetaliationUtility.MaxHitDetours;
            }
            Scribe_References.Look(ref preTurretDetourTarget, "preTurretDetourTarget");
            Scribe_Values.Look(ref preTurretDetourDestTileId, "preTurretDetourDestTileId", -1);
            Scribe_Values.Look(ref preTurretDetourCachedKind, "preTurretDetourCachedKind", RaidLaunchTargetKind.NPC);
            Scribe_Collections.Look(ref raidAttackerList, "raidAttackerList", LookMode.Reference);
            Scribe_Collections.Look(ref raidAttackerDetails, "raidAttackerDetails", LookMode.Value);
            Scribe_Collections.Look(ref raidAttackerForceRows, "raidAttackerForceRows", LookMode.Deep);
            Scribe_Collections.Look(ref raidDefenderForceRows, "raidDefenderForceRows", LookMode.Deep);
            Scribe_Values.Look(ref fortifyIsTrap, "fortifyIsTrap", false);
            Scribe_Values.Look(ref fortifySpikeTrapKind, "fortifySpikeTrapKind", SpikeTrapKind.Spike);
            Scribe_Values.Look(ref fortifyRoadBlockKind, "fortifyRoadBlockKind", RoadBlockKind.Light);
            Scribe_Values.Look(ref fortifyIsClearing, "fortifyIsClearing", false);
            Scribe_Values.Look(ref fortifyOwnTownsOpen, "fortifyOwnTownsOpen", false);
            Scribe_Values.Look(ref isolationPressureExpand, "isolationPressureExpand", false);
            Scribe_Values.Look(ref strategicExpand, "strategicExpand", false);
            Scribe_Collections.Look(ref constructionMaterialCosts, "constructionMaterialCosts", LookMode.Deep);
            if (Scribe.mode == LoadSaveMode.PostLoadInit && constructionMaterialCosts == null)
                constructionMaterialCosts = null;
            Scribe_Values.Look(ref constructionWorkApplied, "constructionWorkApplied", false);
            Scribe_Values.Look(ref constructionAbortRefunded, "constructionAbortRefunded", false);
            Scribe_Values.Look(ref constructionMaterialsRefunded, "constructionMaterialsRefunded", false);
            Scribe_Values.Look(ref spawnTick, "spawnTick");
            Scribe_Values.Look(ref mortarDamage, "mortarDamage", 0f);
            Scribe_Values.Look(ref mortarHit, "mortarHit", true);
            Scribe_Values.Look(ref mortarTargetTravelerId, "mortarTargetTravelerId", -1);
            Scribe_Values.Look(ref assaultArtillerySupport, "assaultArtillerySupport", false);
            Scribe_Values.Look(ref assaultAimCell, "assaultAimCell", default(IntVec3));
            Scribe_Values.Look(ref assaultShellDefName, "assaultShellDefName", string.Empty);
            Scribe_Values.Look(ref assaultScatterRadius, "assaultScatterRadius", 0);
            Scribe_Values.Look(ref antiAirIsResolver, "antiAirIsResolver", false);
            Scribe_Values.Look(ref antiAirTargetKind, "antiAirTargetKind", (byte)0);
            Scribe_Values.Look(ref antiAirLeadFlight, "antiAirLeadFlight", false);
            Scribe_Values.Look(ref antiAirLeadFrom, "antiAirLeadFrom", Vector3.zero);
            Scribe_Values.Look(ref antiAirLeadTo, "antiAirLeadTo", Vector3.zero);
            Scribe_Values.Look(ref antiAirLeadTicksTotal, "antiAirLeadTicksTotal", 0f);
            Scribe_Values.Look(ref antiAirLeadTicksLeft, "antiAirLeadTicksLeft", 0f);
            Scribe_Values.Look(ref rapidResponseStrengthRefunded, "rapidResponseStrengthRefunded", false);
            Scribe_Values.Look(ref rapidResponseWinXpGranted, "rapidResponseWinXpGranted", false);
            Scribe_References.Look(ref lateAssistHeldSite, "lateAssistHeldSite");
            Scribe_Values.Look(ref isSettlementAmbushSally, "isSettlementAmbushSally", false);
            Scribe_Values.Look(ref canBeAmbushed, "canBeAmbushed", true);
            Scribe_Values.Look(ref intelTrackId, "intelTrackId", 0);
            Scribe_Values.Look(ref intelAssessedDefTotal, "intelAssessedDefTotal", -1f);
            Scribe_Values.Look(ref isNimbleScout, "isNimbleScout", false);
            Scribe_Values.Look(ref scoutExtraWaypointsLeft, "scoutExtraWaypointsLeft", 0);
            Scribe_Values.Look(ref playerScoutExpireTick, "playerScoutExpireTick", -1);
            Scribe_Collections.Look(ref scoutWaypointQueue, "scoutWaypointQueue", LookMode.Value);
            Scribe_Values.Look(ref playerWdRaidCapStampTick, "playerWdRaidCapStampTick", -1);
            Scribe_Values.Look(ref playerRaidContacted, "playerRaidContacted", false);
            Scribe_Values.Look(ref beyondNormalAttackRange, "beyondNormalAttackRange", false);
            Scribe_References.Look(ref destroyedByFaction, "destroyedByFaction");
            Scribe_Values.Look(ref destroyedByEnvironment, "destroyedByEnvironment", false);
            Scribe_Values.Look(ref lastRapidResponseTargetTile, "lastRapidResponseTargetTile", -1);
            Scribe_Values.Look(ref lastRapidResponseInterceptTile, "lastRapidResponseInterceptTile", -1);

            if (Scribe.mode == LoadSaveMode.Saving)
            {
                scribeContribKeys = new List<WorldObject>();
                scribeContribVals = new List<float>();
                if (contributionFactors != null)
                    foreach (var kv in contributionFactors)
                        if (kv.Key != null)
                        {
                            scribeContribKeys.Add(kv.Key);
                            scribeContribVals.Add(kv.Value);
                        }
            }
            if (Scribe.mode == LoadSaveMode.LoadingVars)
            {
                scribeContribKeys = null;
                scribeContribVals = null;
            }
            Scribe_Collections.Look(ref scribeContribKeys, "contribFactorKeys", LookMode.Reference);
            Scribe_Collections.Look(ref scribeContribVals, "contribFactorVals", LookMode.Value);

            // --- SURGICAL: Expose cached path ---
            Scribe_Collections.Look(ref cachedPathTiles, "cachedPathTiles", LookMode.Value);

            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                if (raidAttackerForceRows == null) raidAttackerForceRows = new List<RaidForceLogRow>();
                if (raidDefenderForceRows == null) raidDefenderForceRows = new List<RaidForceLogRow>();
                contributionFactors = new Dictionary<WorldObject, float>();
                var keys = scribeContribKeys ?? new List<WorldObject>();
                var vals = scribeContribVals ?? new List<float>();
                int n = Mathf.Min(keys.Count, vals.Count);
                if (keys.Count != vals.Count)
                    Log.Warning("[TSA World Domination] Traveler (tile " + Tile + "): contribution factor key/value count mismatch (" + keys.Count + " vs " + vals.Count + "); using first " + n + " pairs.");
                for (int i = 0; i < n; i++)
                    if (keys[i] != null)
                        contributionFactors[keys[i]] = vals[i];
                scribeContribKeys = null;
                scribeContribVals = null;
                EnsureAttritionStrengthFloor();
            }
        }

        public override Vector3 DrawPos => (tweenedPos == Vector3.zero) ? base.DrawPos : tweenedPos;

        /// <summary>Float menu when player has a caravan selected and right-clicks this traveler: Move here (tile only) or Attack Caravan (chase until in range).</summary>
        public override IEnumerable<FloatMenuOption> GetFloatMenuOptions(Caravan caravan)
        {
            foreach (var opt in base.GetFloatMenuOptions(caravan))
                yield return opt;

            if (caravan == null || caravan.Faction != Faction.OfPlayer) yield break;

            int targetTile = Tile;

            yield return new FloatMenuOption("TSA_WD_Traveler_MoveHere".Translate(), () =>
            {
                if (caravan.Destroyed) return;
                caravan.pather.StartPath(PlanetSurfaceWorldActions.PlanetTileForWdTravel(targetTile, caravan), null, false, false);
            });

            if (!OdysseyGravshipCaravanClashCompat.ShouldSkipPlayerCaravanClash(caravan))
            {
                yield return new FloatMenuOption("TSA_WD_Traveler_AttackCaravan".Translate(), () =>
                {
                    if (caravan.Destroyed || this.Destroyed) return;
                    var comp = Find.World.GetComponent<WorldComponent_CaravanChaseTraveler>();
                    if (comp == null)
                    {
                        comp = new WorldComponent_CaravanChaseTraveler(Find.World);
                        Find.World.components.Add(comp);
                    }
                    comp.AddChase(caravan, this);
                    caravan.pather.StartPath(PlanetSurfaceWorldActions.PlanetTileForWdTravel(targetTile, caravan), null, false, false);
                });
            }
        }
    }

    public class WorldObject_Traveler_Outpost_Raid : WorldObject_Traveler { }
    public class WorldObject_Traveler_Outpost_RoadBuilder : WorldObject_Traveler { }

    /// <summary>Traveler that carries produced items from an outpost to the player colony and delivers them at the map edge (teleport-style).</summary>
    public class WorldObject_Traveler_Outpost_Delivery : WorldObject_Traveler, IThingHolder
    {
        public const string DropPodIconTexturePath = "WorldObjects/Travelers/DropPod_OutpostGoods";

        public List<ThingDefCountClass> deliveryItems = new List<ThingDefCountClass>();
        /// <summary>Virtual food pool nutrition transferred with this shipment (warehouse → outpost).</summary>
        public float deliveryVirtualFood;
        /// <summary>When true, flies straight to the destination tile (mortar-style) and delivers via drop pods on arrival.</summary>
        public bool deliveryViaDropPod;

        /// <summary>
        /// Real Things riding along because def+stuff+quality cannot rebuild them (persona weapons,
        /// art, quest items). Ordinary armory cargo uses <see cref="deliveryItems"/>.
        /// </summary>
        private ThingOwner<Thing> cargoUniques;

        /// <summary>Set by the arrival handlers so Destroy does not also wipe delivered cargo.</summary>
        private bool cargoHandled;

        public WorldObject_Traveler_Outpost_Delivery()
        {
            cargoUniques = new ThingOwner<Thing>(this, LookMode.Deep, removeContentsIfDestroyed: true)
            {
                dontTickContents = true
            };
        }

        public ThingOwner<Thing> CargoUniques => cargoUniques;

        public bool UsesBallisticWorldFlight => deliveryViaDropPod;

        public bool HasDeliveryCargo =>
            deliveryVirtualFood > 0.001f
            || (deliveryItems != null && deliveryItems.Exists(tc => tc?.thingDef != null && tc.count > 0))
            || (cargoUniques != null && cargoUniques.Count > 0);

        /// <summary>
        /// Deliberately hides <see cref="WorldObject.ParentHolder"/>. Null keeps in-flight cargo out
        /// of ThingOwnerUtility map and holder walks.
        /// </summary>
        public new IThingHolder ParentHolder => null;

        public ThingOwner GetDirectlyHeldThings() => cargoUniques;

        public void GetChildHolders(List<IThingHolder> outChildren) =>
            ThingOwnerUtility.AppendThingHoldersFromThings(outChildren, cargoUniques);

        /// <summary>Called by arrival handlers once the cargo has been delivered somewhere.</summary>
        public void MarkCargoHandled()
        {
            cargoHandled = true;
            deliveryItems?.Clear();
            deliveryVirtualFood = 0f;
        }

        /// <summary>
        /// Returns cargo to its origin. Only for a genuine cancellation (the destination is gone);
        /// attrition and hostile destruction both lose the cargo instead. Outpost origin: rows and
        /// uniques go back into its store, virtual food into its pool, and rows it cannot store
        /// (non-gear at a non-warehouse outpost) are dropped at a player colony. Colony origin: rows
        /// and uniques are placed at the delivery spot.
        /// </summary>
        public void RefundCargoToOrigin()
        {
            if (cargoHandled) return;
            cargoHandled = true;

            if (originObject is WorldObject_WD_Outpost originOutpost && !originOutpost.Destroyed)
            {
                if (deliveryItems != null && deliveryItems.Count > 0)
                    OutpostStorageUtility.DepositRows(originOutpost, deliveryItems);
                OutpostStorageUtility.DepositUniques(originOutpost, cargoUniques);
                if (deliveryVirtualFood > 0.001f)
                {
                    var logi = originOutpost.GetComponent<CompOutpostLogistics>();
                    if (logi != null) CompOutpostLogistics.AddVirtualFoodNutrition(logi, deliveryVirtualFood);
                }
            }
            else if (originObject is MapParent colony && colony.HasMap)
            {
                if (deliveryItems != null && deliveryItems.Count > 0)
                    SettlementBuyUtility.RefundItems(colony, deliveryItems);
                if (cargoUniques != null && cargoUniques.Count > 0)
                {
                    IntVec3 cell = WorldActions_Traveler.FindColonyDeliveryOrTradeDropCell(colony.Map);
                    while (cargoUniques.Count > 0)
                    {
                        Thing t = cargoUniques[0];
                        cargoUniques.Remove(t);
                        if (t == null || t.Destroyed) continue;
                        if (!GenPlace.TryPlaceThing(t, cell, colony.Map, ThingPlaceMode.Near) && !t.Destroyed)
                            t.Destroy(DestroyMode.Vanish);
                    }
                }
            }

            deliveryItems?.Clear();
            deliveryVirtualFood = 0f;
            cargoUniques?.ClearAndDestroyContents();
        }

        public override void Destroy()
        {
            // Any death in transit loses the cargo: anti-air, mortars, ambush, clashes, attrition,
            // road blocks, spike traps and pollution all funnel through here.
            if (!cargoHandled)
            {
                NotifyCargoLost();
                deliveryItems?.Clear();
                deliveryVirtualFood = 0f;
                cargoUniques?.ClearAndDestroyContents();
                cargoHandled = true;
            }
            base.Destroy();
        }

        private void NotifyCargoLost()
        {
            if (Faction != Faction.OfPlayer) return;
            if (!HasDeliveryCargo) return;

            var sb = new System.Text.StringBuilder();
            if (deliveryItems != null)
            {
                for (int i = 0; i < deliveryItems.Count; i++)
                {
                    ThingDefCountClass e = deliveryItems[i];
                    if (e?.thingDef == null || e.count <= 0) continue;
                    sb.AppendLine("  - " + e.thingDef.LabelCap + " x" + e.count);
                }
            }
            if (cargoUniques != null)
            {
                for (int i = 0; i < cargoUniques.Count; i++)
                {
                    Thing t = cargoUniques[i];
                    if (t != null) sb.AppendLine("  - " + t.LabelCap);
                }
            }
            if (deliveryVirtualFood > 0.001f)
                sb.AppendLine("  - " + "TSA_WD_Armory_LostFood".Translate(deliveryVirtualFood.ToString("F0")));

            if (sb.Length == 0) return;

            Find.LetterStack?.ReceiveLetter(
                "TSA_WD_Armory_CargoLostLabel".Translate(),
                "TSA_WD_Armory_CargoLost".Translate(
                    TravelerEndpointUtility.IsLiveEndpoint(targetObject) ? targetObject.LabelCap : "?")
                    + "\n" + sb,
                LetterDefOf.NegativeEvent,
                new LookTargets(this));
        }

        /// <summary>
        /// Warehouse drop-pod deliveries share the goods traveler def; invalidate the cached material when the icon path changes.
        /// </summary>
        public override string? ResolveIconTexturePath()
        {
            if (deliveryViaDropPod)
                return DropPodIconTexturePath;
            return base.ResolveIconTexturePath();
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref deliveryItems, "deliveryItems", LookMode.Deep);
            List<WdStockVisualRecord> visualSnap = null;
            WdStockExtrasTable.ExposeVisualSnapshot(deliveryItems, ref visualSnap, "deliveryItemVisuals");
            Scribe_Values.Look(ref deliveryVirtualFood, "deliveryVirtualFood", 0f);
            Scribe_Values.Look(ref deliveryViaDropPod, "deliveryViaDropPod", false);
            Scribe_Deep.Look(ref cargoUniques, "cargoUniques", this);
            Scribe_Values.Look(ref cargoHandled, "cargoHandled", false);
            if (deliveryItems == null) deliveryItems = new List<ThingDefCountClass>();
            if (cargoUniques == null)
            {
                cargoUniques = new ThingOwner<Thing>(this, LookMode.Deep, removeContentsIfDestroyed: true)
                {
                    dontTickContents = true
                };
            }
            if (Scribe.mode == LoadSaveMode.PostLoadInit && deliveryViaDropPod)
                InvalidateTravelerMaterialCache();
        }
    }

    public class WorldObject_Traveler_Outpost_Upgrade : WorldObject_Traveler
    {
        public const string DropPodIconTexturePath = "WorldObjects/Travelers/DropPod_OutpostUpgrade";

        /// <summary>Legacy single-slot fields; forever Look'd and mirrored from <see cref="cargoUpgrades"/>[0].</summary>
        public string upgradeDefName;
        public int upgradeLevel;
        /// <summary>One or more prepaid upgrades this traveler delivers (batch = one traveler, many cargo lines).</summary>
        private List<PendingOutpostUpgradeEntry> cargoUpgrades = new List<PendingOutpostUpgradeEntry>();
        /// <summary>When true, flies ballistic like goods drop pods and can be engaged by anti-air.</summary>
        public bool upgradeViaDropPod;
        /// <summary>Set once the upgrade has been applied, so Destroy knows this was not a loss.</summary>
        public bool upgradeResolved;

        public bool UsesBallisticWorldFlight => upgradeViaDropPod;

        public IReadOnlyList<PendingOutpostUpgradeEntry> UpgradeCargo
        {
            get
            {
                EnsureCargoFromLegacy();
                return cargoUpgrades;
            }
        }

        public int UpgradeCargoCount
        {
            get
            {
                EnsureCargoFromLegacy();
                return cargoUpgrades.Count;
            }
        }

        public void SetUpgradeCargo(IList<PendingOutpostUpgradeEntry> entries)
        {
            if (cargoUpgrades == null)
                cargoUpgrades = new List<PendingOutpostUpgradeEntry>();
            else
                cargoUpgrades.Clear();
            if (entries != null)
            {
                for (int i = 0; i < entries.Count; i++)
                {
                    PendingOutpostUpgradeEntry e = entries[i];
                    if (e == null || string.IsNullOrEmpty(e.defName) || e.level <= 0) continue;
                    cargoUpgrades.Add(new PendingOutpostUpgradeEntry
                    {
                        defName = e.defName,
                        level = e.level
                    });
                }
            }
            SyncLegacyFieldsFromCargo();
        }

        public void SetUpgradeCargoFromDefs(IList<OutpostUpgradeDef> defs, int level = 1)
        {
            if (cargoUpgrades == null)
                cargoUpgrades = new List<PendingOutpostUpgradeEntry>();
            else
                cargoUpgrades.Clear();
            int lvl = level > 0 ? level : 1;
            if (defs != null)
            {
                for (int i = 0; i < defs.Count; i++)
                {
                    OutpostUpgradeDef def = defs[i];
                    if (def == null || string.IsNullOrEmpty(def.defName)) continue;
                    cargoUpgrades.Add(new PendingOutpostUpgradeEntry
                    {
                        defName = def.defName,
                        level = lvl
                    });
                }
            }
            SyncLegacyFieldsFromCargo();
        }

        public string FormatCargoLabels(string separator = ", ")
        {
            EnsureCargoFromLegacy();
            if (cargoUpgrades.Count == 0) return upgradeDefName ?? "?";
            var parts = new List<string>(cargoUpgrades.Count);
            for (int i = 0; i < cargoUpgrades.Count; i++)
            {
                PendingOutpostUpgradeEntry e = cargoUpgrades[i];
                if (e == null || string.IsNullOrEmpty(e.defName)) continue;
                var def = DefDatabase<OutpostUpgradeDef>.GetNamedSilentFail(e.defName);
                parts.Add(def != null ? def.LabelCap.Resolve() : e.defName);
            }
            return parts.Count > 0 ? string.Join(separator, parts) : (upgradeDefName ?? "?");
        }

        private void EnsureCargoFromLegacy()
        {
            if (cargoUpgrades == null)
                cargoUpgrades = new List<PendingOutpostUpgradeEntry>();
            if (cargoUpgrades.Count == 0 && !string.IsNullOrEmpty(upgradeDefName))
            {
                cargoUpgrades.Add(new PendingOutpostUpgradeEntry
                {
                    defName = upgradeDefName,
                    level = upgradeLevel > 0 ? upgradeLevel : 1
                });
            }
        }

        private void SyncLegacyFieldsFromCargo()
        {
            if (cargoUpgrades != null && cargoUpgrades.Count > 0 && cargoUpgrades[0] != null)
            {
                upgradeDefName = cargoUpgrades[0].defName;
                upgradeLevel = cargoUpgrades[0].level > 0 ? cargoUpgrades[0].level : 1;
            }
        }

        public override void Destroy()
        {
            // Materials were deducted and pending entries set at launch. Losing the traveler
            // clears every cargo line on this shipment (no refund).
            if (!upgradeResolved && targetObject is WorldObject_WD_Outpost outpost && !outpost.Destroyed)
            {
                EnsureCargoFromLegacy();
                bool anyCleared = false;
                for (int i = 0; i < cargoUpgrades.Count; i++)
                {
                    PendingOutpostUpgradeEntry e = cargoUpgrades[i];
                    if (e == null || string.IsNullOrEmpty(e.defName)) continue;
                    if (outpost.ClearPendingUpgradeAfterLoss(e.defName, e.level))
                        anyCleared = true;
                }
                if (anyCleared && Faction == Faction.OfPlayer)
                {
                    string upgradeLabel = FormatCargoLabels();
                    Find.LetterStack?.ReceiveLetter(
                        "TSA_WD_Armory_UpgradeLostLabel".Translate(),
                        "TSA_WD_Armory_UpgradeLost".Translate(upgradeLabel, outpost.LabelCap),
                        LetterDefOf.NegativeEvent,
                        new LookTargets(outpost));
                }
            }
            base.Destroy();
        }

        public override string? ResolveIconTexturePath()
        {
            if (upgradeViaDropPod)
                return DropPodIconTexturePath;
            return base.ResolveIconTexturePath();
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref upgradeDefName, "upgradeDefName");
            Scribe_Values.Look(ref upgradeLevel, "upgradeLevel", 0);
            Scribe_Collections.Look(ref cargoUpgrades, "cargoUpgrades", LookMode.Deep);
            Scribe_Values.Look(ref upgradeViaDropPod, "upgradeViaDropPod", false);
            Scribe_Values.Look(ref upgradeResolved, "upgradeResolved", false);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                if (cargoUpgrades == null)
                    cargoUpgrades = new List<PendingOutpostUpgradeEntry>();
                cargoUpgrades.RemoveAll(e => e == null || string.IsNullOrEmpty(e.defName) || e.level <= 0);
                EnsureCargoFromLegacy();
                SyncLegacyFieldsFromCargo();
                if (upgradeViaDropPod)
                    InvalidateTravelerMaterialCache();
            }
        }
    }

    /// <summary>Buy / gift / negotiate payment travelers. Share Caravan_Trader / DropPod_Trader art; bribes stay land-only.</summary>
    public abstract class WorldObject_Traveler_TradePayment : WorldObject_Traveler
    {
        public const string DropPodTraderTexturePath = "WorldObjects/Travelers/DropPod_Trader";

        public bool tradeViaDropPod;

        public bool UsesBallisticWorldFlight => tradeViaDropPod;

        public override string? ResolveIconTexturePath()
        {
            if (tradeViaDropPod)
                return DropPodTraderTexturePath;
            return base.ResolveIconTexturePath();
        }

        protected void ExposeTradeDropPod()
        {
            Scribe_Values.Look(ref tradeViaDropPod, "tradeViaDropPod", false);
            if (Scribe.mode == LoadSaveMode.PostLoadInit && tradeViaDropPod)
                InvalidateTravelerMaterialCache();
        }
    }

    /// <summary>Virtual buy caravan: carries reserved payment goods to an ally/neutral NPC settlement.</summary>
    public class WorldObject_Traveler_SettlementBuy : WorldObject_Traveler_TradePayment
    {
        public List<ThingDefCountClass> paymentItems = new List<ThingDefCountClass>();
        /// <summary>Goodwill already deducted at launch; refunded on abort unless lost in transit.</summary>
        public int pendingGoodwill;
        public Faction sellerFaction;
        /// <summary>Tier locked at launch; mismatch invalidates the deal.</summary>
        public SettlementTier dealTier = SettlementTier.T1;
        public bool completed;
        public bool paymentRefunded;

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref paymentItems, "paymentItems", LookMode.Deep);
            Scribe_Values.Look(ref pendingGoodwill, "pendingGoodwill", 0);
            Scribe_References.Look(ref sellerFaction, "sellerFaction");
            Scribe_Values.Look(ref dealTier, "dealTier", SettlementTier.T1);
            Scribe_Values.Look(ref completed, "completed", false);
            Scribe_Values.Look(ref paymentRefunded, "paymentRefunded", false);
            ExposeTradeDropPod();
            if (paymentItems == null) paymentItems = new List<ThingDefCountClass>();
        }

        public override void Destroy()
        {
            // Invalid-deal / arrival abort refunds first. Mid-route combat Destroy = payment lost (or seized if clash set looter first).
            if (!completed && !paymentRefunded)
                SettlementBuyUtility.MarkPaymentLostInTransit(this);
            base.Destroy();
        }
    }

    /// <summary>Virtual gift caravan: carries reserved goods to an ally/neutral NPC settlement.</summary>
    public class WorldObject_Traveler_SettlementGift : WorldObject_Traveler_TradePayment
    {
        public List<ThingDefCountClass> paymentItems = new List<ThingDefCountClass>();
        public Faction recipientFaction;
        public bool completed;
        public bool paymentRefunded;

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref paymentItems, "paymentItems", LookMode.Deep);
            Scribe_References.Look(ref recipientFaction, "recipientFaction");
            Scribe_Values.Look(ref completed, "completed", false);
            Scribe_Values.Look(ref paymentRefunded, "paymentRefunded", false);
            ExposeTradeDropPod();
            if (paymentItems == null) paymentItems = new List<ThingDefCountClass>();
        }

        public override void Destroy()
        {
            if (!completed && !paymentRefunded)
                SettlementGiftUtility.MarkPaymentLostInTransit(this);
            base.Destroy();
        }
    }

    /// <summary>Virtual bribe caravan: settlement ceasefire delivery, or chase-dissolve of a ground raid.</summary>
    public class WorldObject_Traveler_SettlementBribe : WorldObject_Traveler
    {
        public enum BribeKind : byte { Settlement = 0, Raid = 1 }

        public List<ThingDefCountClass> paymentItems = new List<ThingDefCountClass>();
        public Faction targetFaction;
        public BribeKind bribeKind = BribeKind.Settlement;
        public int ceasefireDays;
        public float askSilver;
        public bool completed;
        public bool paymentRefunded;

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref paymentItems, "paymentItems", LookMode.Deep);
            Scribe_References.Look(ref targetFaction, "targetFaction");
            Scribe_Values.Look(ref bribeKind, "bribeKind", BribeKind.Settlement);
            Scribe_Values.Look(ref ceasefireDays, "ceasefireDays", 0);
            Scribe_Values.Look(ref askSilver, "askSilver", 0f);
            Scribe_Values.Look(ref completed, "completed", false);
            Scribe_Values.Look(ref paymentRefunded, "paymentRefunded", false);
            if (paymentItems == null) paymentItems = new List<ThingDefCountClass>();
        }

        public override void Destroy()
        {
            if (!completed && !paymentRefunded)
                SettlementBribeUtility.MarkPaymentLostInTransit(this);
            base.Destroy();
        }
    }

    /// <summary>Virtual negotiate caravan: pays a faction to change relation with another faction.</summary>
    public class WorldObject_Traveler_DiplomacyNegotiate : WorldObject_Traveler_TradePayment
    {
        public List<ThingDefCountClass> paymentItems = new List<ThingDefCountClass>();
        public Faction negotiatorFaction;
        public Faction targetFaction;
        public DiplomacyNegotiateAction action;
        public FactionRelationKind desiredKind = FactionRelationKind.Neutral;
        public float askSilver;
        public bool completed;
        public bool paymentRefunded;

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref paymentItems, "paymentItems", LookMode.Deep);
            Scribe_References.Look(ref negotiatorFaction, "negotiatorFaction");
            Scribe_References.Look(ref targetFaction, "targetFaction");
            Scribe_Values.Look(ref action, "action", DiplomacyNegotiateAction.DeclareWar);
            Scribe_Values.Look(ref desiredKind, "desiredKind", FactionRelationKind.Neutral);
            Scribe_Values.Look(ref askSilver, "askSilver", 0f);
            Scribe_Values.Look(ref completed, "completed", false);
            Scribe_Values.Look(ref paymentRefunded, "paymentRefunded", false);
            ExposeTradeDropPod();
            if (paymentItems == null) paymentItems = new List<ThingDefCountClass>();
        }

        public override void Destroy()
        {
            if (!completed && !paymentRefunded)
                DiplomacyNegotiateUtility.MarkPaymentLostInTransit(this);
            base.Destroy();
        }
    }

    /// <summary>Rapid Response drop-pod dispatch: ballistic flight (warehouse drop-pod speed) carrying real pawns.</summary>
    public class WorldObject_Traveler_RapidResponseDropPod : WorldObject_Traveler
    {
        public List<Pawn> carriedPawns = new List<Pawn>();
        public WorldObjectDef establishOutpostDef;
        public List<ThingDefCountClass> deliveryItems = new List<ThingDefCountClass>();
        /// <summary>
        /// Fire-and-forget transfer: no free escort colonist in cargo. On abort / dead dest,
        /// captives are freed and mechs lost instead of returning to origin as a player caravan.
        /// </summary>
        public bool unescortedFireAndForget;

        public bool UsesBallisticWorldFlight => true;

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref carriedPawns, "carriedPawns", LookMode.Deep);
            if (carriedPawns == null) carriedPawns = new List<Pawn>();
            Scribe_Defs.Look(ref establishOutpostDef, "establishOutpostDef");
            Scribe_Collections.Look(ref deliveryItems, "rrDeliveryItems", LookMode.Deep);
            if (deliveryItems == null) deliveryItems = new List<ThingDefCountClass>();
            Scribe_Values.Look(ref unescortedFireAndForget, "unescortedFireAndForget", false);
        }

        public override void Destroy()
        {
            ReturnCarriedPawnsToOrigin();
            base.Destroy();
        }

        /// <summary>If destroyed or aborted before arrival, put surviving pawns back into the origin outpost or colony.</summary>
        public void ReturnCarriedPawnsToOrigin()
        {
            if (carriedPawns == null || carriedPawns.Count == 0) return;
            WdRrInterceptDropUtility.ReturnPawnsToOrigin(
                originObject,
                carriedPawns,
                Tile.tileId,
                unescortedFireAndForget);
        }

        /// <summary>Hand off carried pawns for arrival delivery without returning them to origin on Destroy.</summary>
        public List<Pawn> TakeCarriedPawns()
        {
            var list = carriedPawns ?? new List<Pawn>();
            carriedPawns = new List<Pawn>();
            return list;
        }
    }

    /// <summary>Removes world objects that are traveler defs but not the current WorldObject_Traveler type (e.g. from old TSA_WorldDomination.Experimental namespace).</summary>
    public static class TravelerRemnantCleanup
    {
        public static int RemoveOrphanedTravelers()
        {
            if (Find.WorldObjects == null) return 0;
            var toRemove = Find.WorldObjects.AllWorldObjects
                .Where(wo => wo != null && IsOrphanedTraveler(wo))
                .ToList();
            foreach (var wo in toRemove)
                wo.Destroy();
            return toRemove.Count;
        }

        private static bool IsOrphanedTraveler(WorldObject wo)
        {
            if (wo.def?.defName == null) return false;
            if (!wo.def.defName.StartsWith("TSA_WD_Traveler_")) return false;
            if (wo is WorldObject_Traveler) return false;
            return true;
        }
    }
}
