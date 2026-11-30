using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace TSA_WorldDomination
{
    [StaticConstructorOnStartup]
    public static class Action_Outpost_BuildTrench
    {
        private static Texture2D cachedBuildIcon;
        private static Texture2D cachedRemoveIcon;
        private static Texture2D cachedCancelIcon;

        private static readonly List<int> ClearPreviewTilesScratch = new List<int>(16);
        private static int clearPreviewMouseTile = int.MinValue;
        private static int clearPreviewThrottleFrame;

        public static Texture2D BuildIcon =>
            cachedBuildIcon ??= ContentFinder<Texture2D>.Get("UI/Commands/Build_Trench", false)
                ?? ContentFinder<Texture2D>.Get("UI/Commands/BuildRoad", false)
                ?? TexCommand.Replant;

        public static Texture2D RemoveIcon =>
            cachedRemoveIcon ??= ContentFinder<Texture2D>.Get("UI/Commands/Remove_Trench", false)
                ?? BuildIcon;

        public static IEnumerable<Gizmo> GetGizmos(WorldObject actor)
        {
            if (!WorldComponent_WdTrenches.IsEligiblePlayerTrenchOwner(actor)) yield break;
            var comp = actor.GetComponent<CompViralSpread>();
            if (comp == null || comp.trenchTargetTile == -1) yield break;

            yield return new Command_Action
            {
                defaultLabel = comp.trenchIsClearing
                    ? "TSA_WD_CancelTrenchRemoval".Translate()
                    : "TSA_WD_CancelTrench".Translate(),
                defaultDesc = "TSA_WD_CancelTrenchDesc".Translate(),
                icon = cachedCancelIcon ??= ContentFinder<Texture2D>.Get("UI/Designators/Cancel"),
                action = delegate
                {
                    WorldActions_Trenches.DestroyActiveTrenchBuildersFrom(actor);
                    WorldActions_Trenches.ClearTrenchProject(comp);
                    Messages.Message("TSA_WD_Trench_Cancelled".Translate(actor.LabelCap), MessageTypeDefOf.NeutralEvent);
                }
            };
        }

        public static FloatMenuOption MakeBuildMenuOption(WorldObject actor, CompViralSpread comp)
        {
            Texture2D icon = BuildIcon;
            if (!WorldComponent_WdTrenches.IsEligiblePlayerTrenchOwner(actor))
            {
                return new FloatMenuOption("TSA_WD_BuildTrench".Translate(), null, icon, Color.cyan)
                {
                    Disabled = true,
                    tooltip = "TSA_WD_Trench_OutpostOnly".Translate()
                };
            }
            if (!WorldComponent_WdTrenches.FeatureEnabled)
            {
                return new FloatMenuOption("TSA_WD_BuildTrench".Translate(), null, icon, Color.cyan)
                {
                    Disabled = true,
                    tooltip = "TSA_WD_Trench_Disabled".Translate()
                };
            }
            if (comp.trenchTargetTile != -1)
            {
                return new FloatMenuOption("TSA_WD_CancelCurrentProjectFirst".Translate(), () => { }, icon, Color.cyan)
                {
                    Disabled = true
                };
            }
            if (HasBlockingProject(comp))
            {
                return new FloatMenuOption("TSA_WD_CancelCurrentProjectFirst".Translate(), () => { }, icon, Color.cyan)
                {
                    Disabled = true
                };
            }

            var option = new FloatMenuOption(
                "TSA_WD_BuildTrench".Translate(),
                () => StartTargeting(actor, comp, clearing: false),
                icon,
                Color.cyan)
            {
                tooltip = "TSA_WD_BuildTrenchDesc".Translate(
                    WorldComponent_WdTrenches.GetMaxBuildRadiusTiles(actor).ToString(),
                    WorldComponent_WdTrenches.WoodPerSegment.ToString())
            };
            // Top-level row shows wood-per-segment cost icons (same gate pattern as road/block kinds).
            ColonyWorldBuildRequirements.ApplyGate(
                option,
                ColonyWorldBuildUtility.GetActorConstructionSkillRaw(actor),
                minConstruction: 0,
                requiredResearch: null,
                WorldActions_Trenches.GetWoodCostPerSegment());
            return option;
        }

        public static FloatMenuOption MakeRemoveMenuOption(WorldObject actor, CompViralSpread comp)
        {
            Texture2D icon = RemoveIcon;
            if (!WorldComponent_WdTrenches.IsEligiblePlayerTrenchOwner(actor))
            {
                return new FloatMenuOption("TSA_WD_RemoveTrench".Translate(), null, icon, Color.white)
                {
                    Disabled = true
                };
            }
            if (!WorldComponent_WdTrenches.FeatureEnabled)
            {
                return new FloatMenuOption("TSA_WD_RemoveTrench".Translate(), null, icon, Color.white)
                {
                    Disabled = true
                };
            }
            if (comp.trenchTargetTile != -1 || HasBlockingProject(comp))
            {
                return new FloatMenuOption("TSA_WD_CancelCurrentProjectFirst".Translate(), () => { }, icon, Color.white)
                {
                    Disabled = true
                };
            }

            if (!OwnerHasAnyTrench(actor))
            {
                return new FloatMenuOption("TSA_WD_RemoveTrench".Translate(), () => { }, icon, Color.white)
                {
                    Disabled = true,
                    tooltip = "TSA_WD_Trench_NoneOwned".Translate()
                };
            }

            return new FloatMenuOption("TSA_WD_RemoveTrench".Translate(), () =>
            {
                StartClearTargeting(actor, comp);
            }, icon, Color.white)
            {
                tooltip = "TSA_WD_RemoveTrenchDesc".Translate()
            };
        }

        /// <summary>Peel the whole network tip-by-tip at one segment strength each.</summary>
        public static FloatMenuOption MakeClearAllMenuOption(WorldObject actor, CompViralSpread comp)
        {
            Texture2D icon = RemoveIcon;
            if (!WorldComponent_WdTrenches.IsEligiblePlayerTrenchOwner(actor))
            {
                return new FloatMenuOption("TSA_WD_ClearAllTrenches".Translate(), null, icon, Color.white)
                {
                    Disabled = true
                };
            }
            if (!WorldComponent_WdTrenches.FeatureEnabled)
            {
                return new FloatMenuOption("TSA_WD_ClearAllTrenches".Translate(), null, icon, Color.white)
                {
                    Disabled = true
                };
            }
            if (comp.trenchTargetTile != -1 || HasBlockingProject(comp))
            {
                return new FloatMenuOption("TSA_WD_CancelCurrentProjectFirst".Translate(), () => { }, icon, Color.white)
                {
                    Disabled = true
                };
            }

            if (!OwnerHasAnyTrench(actor))
            {
                return new FloatMenuOption("TSA_WD_ClearAllTrenches".Translate(), () => { }, icon, Color.white)
                {
                    Disabled = true,
                    tooltip = "TSA_WD_Trench_NoneOwned".Translate()
                };
            }

            return new FloatMenuOption("TSA_WD_ClearAllTrenches".Translate(), () =>
            {
                comp.trenchIsClearing = true;
                comp.trenchTargetTile = actor.Tile.tileId;
                comp.trenchProgress = 0f;
                comp.trenchTargetName = actor.LabelCap;
                comp.cachedTrenchPathTiles ??= new List<int>();
                comp.cachedTrenchPathTiles.Clear();
                Messages.Message("TSA_WD_Trench_RemovalStarted".Translate(actor.LabelCap), actor, MessageTypeDefOf.NeutralEvent);
            }, icon, Color.white)
            {
                tooltip = "TSA_WD_ClearAllTrenchesDesc".Translate()
            };
        }

        private static bool OwnerHasAnyTrench(WorldObject actor)
        {
            var trenches = WorldComponent_WdTrenches.Get();
            if (trenches == null || !trenches.HasAny) return false;
            var edges = trenches.Edges;
            for (int i = 0; i < edges.Count; i++)
            {
                if (edges[i] == null) continue;
                if (trenches.TryGetOwner(edges[i].tileA, out var o) && o == actor)
                    return true;
            }
            return false;
        }

        private static void StartClearTargeting(WorldObject actor, CompViralSpread comp)
        {
            if (!WorldComponent_WdTrenches.IsEligiblePlayerTrenchOwner(actor)) return;
            CameraJumper.TryJump(actor.Tile);

            float range = WorldComponent_WdTrenches.GetMaxBuildRadiusTiles(actor);
            PlanetLayer layer = PlanetSurfaceWorldActions.LayerOf(actor);
            int hubTile = actor.Tile.tileId;
            var trenches = WorldComponent_WdTrenches.Get();

            Messages.Message("TSA_WD_Trench_ClearTargetTip".Translate(), MessageTypeDefOf.NeutralEvent);
            clearPreviewMouseTile = int.MinValue;
            ClearPreviewTilesScratch.Clear();

            Find.WorldTargeter.BeginTargeting(
                target =>
                {
                    if (target.Tile < 0) return false;
                    int tile = target.Tile.tileId;
                    if (tile == hubTile)
                    {
                        Messages.Message("TSA_WD_Trench_CannotClearHub".Translate(), MessageTypeDefOf.RejectInput);
                        return false;
                    }
                    if (trenches == null
                        || !trenches.TryGetOwner(tile, out WorldObject owner)
                        || owner != actor)
                    {
                        Messages.Message("TSA_WD_Trench_NoTrench".Translate(), MessageTypeDefOf.RejectInput);
                        return false;
                    }

                    int n = trenches.PreviewClearAtTile(actor, tile);
                    if (n <= 0)
                    {
                        Messages.Message("TSA_WD_Trench_NoTrench".Translate(), MessageTypeDefOf.RejectInput);
                        return false;
                    }

                    comp.trenchIsClearing = true;
                    comp.trenchTargetTile = tile;
                    comp.trenchProgress = 0f;
                    comp.trenchTargetName = tile.ToString();
                    comp.cachedTrenchPathTiles ??= new List<int>();
                    comp.cachedTrenchPathTiles.Clear();
                    Messages.Message(
                        "TSA_WD_Trench_ClearPreview".Translate(n.ToString()) + " "
                        + "TSA_WD_Trench_RemovalStarted".Translate(actor.LabelCap),
                        actor,
                        MessageTypeDefOf.NeutralEvent);
                    return true;
                },
                true,
                RemoveIcon,
                false,
                () =>
                {
                    WD_RadiusOverlayMode.DrawOrFill(
                        new PlanetTile(hubTile, layer),
                        range,
                        OutpostCoverageFillKind.Orange,
                        Action_Outpost_BuildRoad.RoadLineOrange);

                    int mouse = GenWorld.MouseTile();
                    if (mouse != clearPreviewMouseTile || Time.frameCount - clearPreviewThrottleFrame >= 5)
                    {
                        clearPreviewMouseTile = mouse;
                        clearPreviewThrottleFrame = Time.frameCount;
                        ClearPreviewTilesScratch.Clear();
                        if (mouse >= 0 && trenches != null
                            && mouse != hubTile
                            && trenches.TryGetOwner(mouse, out WorldObject o) && o == actor)
                        {
                            trenches.PreviewClearAtTile(actor, mouse, ClearPreviewTilesScratch);
                        }
                    }

                    for (int i = 0; i < ClearPreviewTilesScratch.Count; i++)
                        Action_Outpost_BuildRoad.DrawOrangeCircle(ClearPreviewTilesScratch[i]);
                },
                _ => "TSA_WD_Trench_ClearTargetTip".Translate(),
                target =>
                {
                    if (!target.IsValid || target.Tile < 0) return false;
                    int tile = target.Tile.tileId;
                    if (tile == hubTile) return false;
                    return trenches != null
                        && trenches.TryGetOwner(tile, out WorldObject o)
                        && o == actor;
                });
        }

        public static bool HasBlockingProject(CompViralSpread comp)
        {
            if (comp == null) return true;
            if (comp.roadTargetTile != -1) return true;
            if (WorldActions_BuildBridge.HasActiveBridgeProject(comp)) return true;
            if (WorldActions_RoadBlocks.HasActiveRoadBlockProject(comp)) return true;
            if (WorldActions_SpikeTraps.HasActiveSpikeTrapProject(comp)) return true;
            if (WorldActions_AtTurrets.HasActiveAtTurretProject(comp)) return true;
            if (WorldActions_Decontamination.HasActiveDecontaminationProject(comp)) return true;
            if (WorldActions_PlayerScout.HasActiveScoutProject(comp)) return true;
            return false;
        }

        private static void StartTargeting(WorldObject actor, CompViralSpread comp, bool clearing)
        {
            if (!WorldComponent_WdTrenches.IsEligiblePlayerTrenchOwner(actor)) return;
            CameraJumper.TryJump(actor.Tile);

            float range = WorldComponent_WdTrenches.GetMaxBuildRadiusTiles(actor);
            PlanetLayer layer = PlanetSurfaceWorldActions.LayerOf(actor);
            int hubTile = actor.Tile.tileId;

            // Waypoints are legs after the forced hub start (road-style Shift+click).
            var waypoints = new List<int>();
            List<int> committedPath = null;
            int previewMouseTile = int.MinValue;
            List<int> previewLeg = null;
            int previewThrottleFrame = 0;

            int LastAnchor() => waypoints.Count > 0 ? waypoints[waypoints.Count - 1] : hubTile;

            bool InRange(int tile) =>
                Find.WorldGrid.ApproxDistanceInTiles(actor.Tile, new PlanetTile(tile)) <= range + 0.01f;

            void RefreshAfterSessionChange()
            {
                previewMouseTile = int.MinValue;
                previewLeg = null;
                if (waypoints.Count == 0)
                {
                    committedPath = null;
                    return;
                }
                var probe = new List<int>();
                committedPath = WorldActions_Trenches.TryBuildTrenchPath(
                    actor, waypoints[waypoints.Count - 1], waypoints.GetRange(0, waypoints.Count - 1), probe)
                    ? probe
                    : null;
            }

            bool TryCommitToDest(int destTile, List<int> pathWaypoints)
            {
                var path = new List<int>();
                if (!WorldActions_Trenches.TryBuildTrenchPath(actor, destTile, pathWaypoints, path, out string failReason)
                    || path.Count < 2)
                {
                    Messages.Message(
                        failReason.NullOrEmpty() ? "TSA_WD_Trench_InvalidPath".Translate() : failReason,
                        MessageTypeDefOf.RejectInput,
                        false);
                    return false;
                }

                if (!WorldActions_Trenches.PathHasNewDig(path))
                {
                    Messages.Message("TSA_WD_Trench_NeedNewDig".Translate(), MessageTypeDefOf.RejectInput, false);
                    return false;
                }

                comp.trenchIsClearing = false;
                comp.trenchTargetTile = destTile;
                comp.trenchProgress = 0f;
                comp.trenchTargetName = destTile.ToString();
                comp.cachedTrenchPathTiles ??= new List<int>();
                comp.cachedTrenchPathTiles.Clear();
                comp.cachedTrenchPathTiles.AddRange(path);
                comp.trenchWaypointTiles ??= new List<int>();
                comp.trenchWaypointTiles.Clear();
                comp.trenchWaypointTiles.AddRange(pathWaypoints);
                Messages.Message(
                    "TSA_WD_Trench_BuildStarted".Translate(actor.LabelCap),
                    actor,
                    MessageTypeDefOf.NeutralEvent);
                return true;
            }

            Find.WorldTargeter.BeginTargeting(
                target =>
                {
                    if (target.Tile < 0) return false;
                    int tile = target.Tile.tileId;
                    if (tile == hubTile) return false;

                    // Session markers first: LMB confirms current polyline ending at last waypoint.
                    if (waypoints.Count > 0 && waypoints.Contains(tile))
                    {
                        int dest = waypoints[waypoints.Count - 1];
                        var prior = waypoints.GetRange(0, waypoints.Count - 1);
                        return TryCommitToDest(dest, prior);
                    }

                    bool shift = Event.current != null && Event.current.shift;
                    if (!InRange(tile))
                    {
                        Messages.Message(
                            "TSA_WD_Trench_OutOfRange".Translate(range.ToString("F0")),
                            MessageTypeDefOf.RejectInput);
                        return false;
                    }

                    // Shift+click = waypoint. Plain click on owned trench confirms when there is new dig/reconnect.
                    bool ownedBranch = IsOwnedBranchPoint(actor, tile);
                    if (shift)
                    {
                        var probe = new List<int>();
                        if (!WorldActions_Trenches.TryBuildTrenchPath(actor, tile, waypoints, probe, out string fail)
                            || probe.Count < 2)
                        {
                            Messages.Message(
                                fail.NullOrEmpty() ? "TSA_WD_Trench_InvalidPath".Translate() : fail,
                                MessageTypeDefOf.RejectInput,
                                false);
                            return false;
                        }

                        waypoints.Add(tile);
                        committedPath = probe;
                        previewMouseTile = int.MinValue;
                        previewLeg = null;
                        Messages.Message(
                            "TSA_WD_Trench_WaypointAdded".Translate(waypoints.Count),
                            MessageTypeDefOf.TaskCompletion);
                        return false;
                    }

                    var path = new List<int>();
                    if (!WorldActions_Trenches.TryBuildTrenchPath(actor, tile, waypoints, path, out string failReason)
                        || path.Count < 2)
                    {
                        Messages.Message(
                            failReason.NullOrEmpty() ? "TSA_WD_Trench_InvalidPath".Translate() : failReason,
                            MessageTypeDefOf.RejectInput,
                            false);
                        return false;
                    }

                    if (!WorldActions_Trenches.PathHasNewDig(path))
                    {
                        // No new edge yet: treat owned trench as selecting a tip/branch for the next click.
                        if (ownedBranch)
                        {
                            waypoints.Add(tile);
                            committedPath = path;
                            previewMouseTile = int.MinValue;
                            previewLeg = null;
                            Messages.Message("TSA_WD_Trench_TipSelected".Translate(), MessageTypeDefOf.TaskCompletion);
                            return false;
                        }
                        Messages.Message("TSA_WD_Trench_NeedNewDig".Translate(), MessageTypeDefOf.RejectInput, false);
                        return false;
                    }

                    return TryCommitToDest(tile, new List<int>(waypoints));
                },
                true,
                BuildIcon,
                false,
                () =>
                {
                    WD_RadiusOverlayMode.DrawOrFill(
                        new PlanetTile(hubTile, layer),
                        range,
                        OutpostCoverageFillKind.Orange,
                        Action_Outpost_BuildRoad.RoadLineOrange);
                    Action_Outpost_BuildRoad.DrawRoadPathFromCalculatedNodes(
                        committedPath,
                        Action_Outpost_BuildRoad.RoadLineOrange);
                    Action_Outpost_BuildRoad.DrawWaypointMarkers(waypoints, layer);

                    int mouseTile = GenWorld.MouseTile();
                    int anchor = LastAnchor();
                    if (mouseTile < 0 || mouseTile == hubTile || !InRange(mouseTile))
                    {
                        previewMouseTile = mouseTile;
                        previewLeg = null;
                    }
                    else if (mouseTile != previewMouseTile && Time.frameCount - previewThrottleFrame >= 5)
                    {
                        previewMouseTile = mouseTile;
                        previewThrottleFrame = Time.frameCount;
                        var probe = new List<int>();
                        previewLeg = WorldActions_Trenches.TryBuildTrenchPath(actor, mouseTile, waypoints, probe)
                            ? probe
                            : null;
                    }

                    Action_Outpost_BuildRoad.DrawRoadPathFromCalculatedNodes(
                        previewLeg,
                        Action_Outpost_BuildRoad.RoadLineOrange);
                    if (mouseTile >= 0 && previewLeg != null && previewLeg.Count >= 2)
                        Action_Outpost_BuildRoad.DrawOrangeStar(mouseTile);
                },
                _ =>
                {
                    if (waypoints.Count > 0)
                        return "TSA_WD_Trench_WaypointLabel".Translate(waypoints.Count);
                    return "TSA_WD_Trench_WaypointTip".Translate();
                },
                target =>
                {
                    if (!target.IsValid || target.Tile < 0) return false;
                    int tile = target.Tile.tileId;
                    if (tile == hubTile) return false;
                    if (waypoints.Count > 0 && waypoints.Contains(tile))
                        return true;
                    if (tile == LastAnchor()) return false;
                    if (!InRange(tile)) return false;
                    PlanetTile pTile = new PlanetTile(tile, layer);
                    if (Find.World.Impassable(pTile)) return false;
                    return true;
                });
            WdWorldTargeterWaypointSession.Bind(waypoints, RefreshAfterSessionChange);
        }

        /// <summary>Owned trench tile that can extend / branch (under MaxArmDegree).</summary>
        private static bool IsOwnedBranchPoint(WorldObject hub, int tile)
        {
            if (hub == null || tile < 0 || tile == hub.Tile.tileId) return false;
            var trenches = WorldComponent_WdTrenches.Get();
            if (trenches == null || !WorldComponent_WdTrenches.HasTrenchAt(tile)) return false;
            if (!trenches.TryGetOwner(tile, out WorldObject owner) || owner != hub) return false;
            int deg = trenches.Degree(tile);
            return deg >= 1 && deg < WorldComponent_WdTrenches.MaxArmDegree;
        }

        public static void DrawTrenchOverlayIfSelected(WorldObject worldObject)
        {
            if (worldObject == null || !Find.WorldSelector.IsSelected(worldObject)) return;

            var comp = worldObject.GetComponent<CompViralSpread>();
            if (comp == null || !WorldActions_Trenches.HasActiveTrenchProject(comp)) return;

            if (!WorldComponent_WdTrenches.IsEligiblePlayerTrenchOwner(worldObject)) return;

            if (comp.cachedTrenchPathTiles != null && comp.cachedTrenchPathTiles.Count > 0)
            {
                Action_Outpost_BuildRoad.DrawRoadPathFromCalculatedNodes(
                    comp.cachedTrenchPathTiles,
                    Action_Outpost_BuildRoad.RoadLineOrange);
                if (comp.trenchTargetTile >= 0)
                    Action_Outpost_BuildRoad.DrawOrangeStar(comp.trenchTargetTile);
            }

            if (comp.trenchCachedWorkTile >= 0)
                Action_Outpost_BuildRoad.DrawOrangeCircle(comp.trenchCachedWorkTile);
        }
    }
}
