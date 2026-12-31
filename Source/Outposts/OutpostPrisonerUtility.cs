using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace TSA_WorldDomination
{
    /// <summary>Harvest, virtual capture, and Warden resistance ticks for outpost-held prisoners.</summary>
    public static class OutpostPrisonerUtility
    {
        private const int VirtualCaptiveSafetyCeiling = 12;
        private const float StrengthPerEstimatedAttacker = 50f;
        /// <summary>Share of estimated lost attackers that become virtual captives on Auto/RR wins.</summary>
        private const float VirtualCaptiveOfLostFraction = 0.18f;

        /// <summary>Humanlike captives eligible for outpost storage (includes unwavering). Excludes mechanoids / VF vehicles / subhumans.</summary>
        public static bool IsOutpostCapturable(Pawn pawn)
        {
            if (pawn == null || pawn.Destroyed || pawn.Dead) return false;
            if (pawn.RaceProps?.Humanlike != true) return false;
            if (pawn.IsSubhuman) return false;
            if (OutpostPawnClassificationUtil.IsMechanoidWorker(pawn)) return false;
            if (VehicleFrameworkOutpostDissolveCompat.IsVehicleFrameworkVehiclePawn(pawn)) return false;
            return true;
        }

        /// <summary>Same as <see cref="IsOutpostCapturable"/> but also requires <see cref="Pawn_GuestTracker.Recruitable"/>.</summary>
        public static bool IsRecruitableCapturable(Pawn pawn)
        {
            if (!IsOutpostCapturable(pawn)) return false;
            if (pawn.guest != null && !pawn.guest.Recruitable) return false;
            return true;
        }

        /// <summary>Downed hostiles and already-captured colony prisoners on a defense map (unwavering allowed).</summary>
        public static bool IsManualDefenseCapturable(Pawn pawn, Faction playerFaction)
        {
            if (!IsOutpostCapturable(pawn)) return false;
            if (pawn.Faction != null && pawn.Faction.IsPlayer) return false;
            if (pawn.IsPrisonerOfColony) return true;
            if (!pawn.Downed) return false;
            return playerFaction != null && pawn.HostileTo(playerFaction);
        }

        public static int HarvestCaptivesFromDefenseMap(
            WorldObject_WD_Outpost outpost,
            Map map,
            IReadOnlyList<Pawn> extraCandidates = null)
        {
            if (outpost == null || outpost.Destroyed || !outpost.TakePrisoners || map?.mapPawns == null) return 0;
            Faction player = Faction.OfPlayer;
            if (player == null) return 0;

            var toCapture = new List<Pawn>();
            IReadOnlyList<Pawn> all = map.mapPawns.AllPawnsSpawned;
            for (int i = 0; i < all.Count; i++)
            {
                Pawn pawn = all[i];
                if (IsManualDefenseCapturable(pawn, player))
                    toCapture.Add(pawn);
            }

            if (extraCandidates != null)
            {
                var listed = new HashSet<Pawn>(toCapture);
                for (int i = 0; i < extraCandidates.Count; i++)
                {
                    Pawn pawn = extraCandidates[i];
                    if (pawn == null || pawn.Destroyed || pawn.Dead) continue;
                    if (pawn.Spawned) continue;
                    if (!listed.Add(pawn)) continue;
                    if (IsManualDefenseCapturable(pawn, player))
                        toCapture.Add(pawn);
                }
            }

            int captured = 0;
            for (int i = 0; i < toCapture.Count; i++)
            {
                Pawn captive = toCapture[i];
                OutpostDefenseLootUtility.StripAndBankCaptiveGear(captive, outpost);
                if (outpost.TryCaptureAsPrisoner(captive))
                    captured++;
            }
            return captured;
        }

        /// <summary>
        /// Auto-resolve defender win: generate recruitable virtual captives from attacker losses.
        /// Volume is intentional; safety ceiling only.
        /// </summary>
        public static int GenerateVirtualCaptivesAfterDefense(
            WorldObject_WD_Outpost outpost,
            Faction attackerFaction,
            float attackerInitialStrength,
            float attackerLossPct)
        {
            return GenerateVirtualCaptivesFromEnemyLosses(
                outpost, attackerFaction, attackerInitialStrength, attackerLossPct);
        }

        /// <summary>
        /// Virtual captives from a defeated enemy strength pool (outpost defense or Rapid Response win).
        /// Count uses the existing strength/loss formula; kinds roll from the enemy faction's cheap Combat
        /// band (<see cref="Outpost_Recruiting.CheapKindCostBandFactor"/>), not a full-strength raid group.
        /// </summary>
        public static int GenerateVirtualCaptivesFromEnemyLosses(
            WorldObject_WD_Outpost outpost,
            Faction enemyFaction,
            float enemyInitialStrength,
            float enemyLossPct)
        {
            if (outpost == null || outpost.Destroyed || !outpost.TakePrisoners) return 0;
            if (enemyFaction == null || enemyFaction.IsPlayer) return 0;
            if (enemyLossPct <= 0.05f) return 0;

            int estimatedForce = Mathf.Max(1, Mathf.RoundToInt(enemyInitialStrength / StrengthPerEstimatedAttacker));
            // Roughly 18% of lost enemies become captives.
            int desired = Mathf.RoundToInt(estimatedForce * enemyLossPct * VirtualCaptiveOfLostFraction);
            desired = Mathf.Clamp(desired, 0, VirtualCaptiveSafetyCeiling);
            if (desired <= 0 && enemyLossPct >= 0.35f && estimatedForce >= 2)
                desired = 1;
            if (desired <= 0) return 0;

            Outpost_Recruiting.BuildPawnKindPoolFromFaction(enemyFaction, captivePawnKindPoolScratch);
            Outpost_Recruiting.BuildXenotypePoolFromFaction(enemyFaction, captiveXenotypePoolScratch);

            int captured = 0;
            for (int i = 0; i < desired; i++)
            {
                PawnKindDef kind = Outpost_Recruiting.RollPawnKindFromPool(captivePawnKindPoolScratch);
                XenotypeDef xenotype = Outpost_Recruiting.RollXenotypeFromPool(captiveXenotypePoolScratch);
                Pawn pawn = Outpost_Recruiting.GenerateHostilePawn(enemyFaction, xenotype, kind);
                if (pawn == null || pawn.Destroyed)
                    continue;

                if (!IsOutpostCapturable(pawn))
                {
                    pawn.Destroy(DestroyMode.Vanish);
                    continue;
                }

                // Wound while gear is still worn so armor can reduce the hits, then strip.
                WD_OutpostDefenseSkirmishUtility.ApplySkirmishInjuries(pawn);
                if (pawn.Destroyed)
                    continue;

                OutpostDefenseLootUtility.StripAndBankCaptiveGear(pawn, outpost);
                if (!outpost.TryCaptureAsPrisoner(pawn))
                {
                    if (!pawn.Destroyed)
                        pawn.Destroy(DestroyMode.Vanish);
                    continue;
                }

                outpost.NotePrisonerMaybeNeedsHealing(pawn);
                captured++;
            }

            return captured;
        }

        private static readonly List<Outpost_Recruiting.PawnKindPoolEntry> captivePawnKindPoolScratch =
            new List<Outpost_Recruiting.PawnKindPoolEntry>(16);
        private static readonly List<Outpost_Recruiting.XenotypePoolEntry> captiveXenotypePoolScratch =
            new List<Outpost_Recruiting.XenotypePoolEntry>(16);

        /// <summary>
        /// Player Rapid Response intercept win: deposit virtual captives at the origin RR outpost.
        /// Not gated by the clash letter notify setting.
        /// </summary>
        public static int TryCaptureFromRapidResponseWin(
            WorldObject_Traveler response,
            Faction enemyFaction,
            float enemyStrengthBefore,
            float enemyStrengthAfter)
        {
            if (response == null) return 0;
            if (!(response.originObject is WorldObject_WD_Outpost outpost) || outpost.Destroyed)
                return 0;
            if (!outpost.IsRapidResponseOutpost) return 0;
            if (outpost.Faction?.IsPlayer != true && response.Faction?.IsPlayer != true) return 0;
            if (!outpost.TakePrisoners) return 0;
            if (enemyFaction == null || enemyFaction.IsPlayer) return 0;

            float before = Mathf.Max(0f, enemyStrengthBefore);
            if (before <= 0f) return 0;
            float after = Mathf.Max(0f, enemyStrengthAfter);
            float lossPct = after <= 0.01f ? 1f : Mathf.Clamp01((before - after) / before);
            return GenerateVirtualCaptivesFromEnemyLosses(outpost, enemyFaction, before, lossPct);
        }

        public static bool IsEligibleRecruitCandidate(Pawn pawn)
        {
            if (pawn == null || pawn.Destroyed || pawn.Dead || pawn.guest == null) return false;
            if (!pawn.guest.Recruitable) return false;
            return pawn.guest.ExclusiveInteractionMode == PrisonerInteractionModeDefOf.AttemptRecruit;
        }

        /// <summary>
        /// Unwavering captive waiting for Conversion Chair: still takes a concurrent recruit slot
        /// (list order) so conversion only happens when it is their turn.
        /// </summary>
        public static bool NeedsConversionChairFlip(WorldObject_WD_Outpost outpost, Pawn pawn)
        {
            if (outpost == null || !outpost.HasBuiltUnwaveringRecruitUnlock()) return false;
            if (pawn?.guest == null || pawn.Destroyed || pawn.Dead) return false;
            if (pawn.IsSubhuman) return false;
            if (pawn.guest.Recruitable) return false;
            return IsOutpostCapturable(pawn);
        }

        /// <summary>Consumes a concurrent recruit slot: active Attempt Recruit, or Conversion Chair pending flip.</summary>
        public static bool ConsumesRecruitSlot(WorldObject_WD_Outpost outpost, Pawn pawn)
        {
            if (IsEligibleRecruitCandidate(pawn)) return true;
            return NeedsConversionChairFlip(outpost, pawn);
        }

        /// <summary>True when this captive currently occupies one of the outpost's concurrent recruit slots.</summary>
        public static bool IsCurrentlyBeingRecruited(WorldObject_WD_Outpost outpost, Pawn pawn)
        {
            if (outpost == null || pawn == null || !ConsumesRecruitSlot(outpost, pawn)) return false;
            int slots = OutpostPrisonerResistanceScaling.GetConcurrentRecruitSlots(outpost);
            int seen = 0;
            List<Pawn> list = outpost.Prisoners;
            for (int i = 0; i < list.Count; i++)
            {
                Pawn cand = list[i];
                if (!ConsumesRecruitSlot(outpost, cand)) continue;
                if (cand == pawn) return seen < slots;
                seen++;
                if (seen >= slots) return false;
            }
            return false;
        }

        public static bool TryMovePrisoner(WorldObject_WD_Outpost outpost, Pawn pawn, int delta)
        {
            if (outpost == null || pawn == null || delta == 0) return false;
            List<Pawn> list = outpost.Prisoners;
            int idx = list.IndexOf(pawn);
            if (idx < 0) return false;
            int dest = idx + delta;
            if (dest < 0 || dest >= list.Count) return false;
            list.RemoveAt(idx);
            list.Insert(dest, pawn);
            return true;
        }

        public static bool TryMovePrisonerToExtreme(WorldObject_WD_Outpost outpost, Pawn pawn, bool toTop)
        {
            if (outpost == null || pawn == null) return false;
            List<Pawn> list = outpost.Prisoners;
            int idx = list.IndexOf(pawn);
            if (idx < 0) return false;
            if (toTop)
            {
                if (idx == 0) return false;
                list.RemoveAt(idx);
                list.Insert(0, pawn);
            }
            else
            {
                if (idx == list.Count - 1) return false;
                list.RemoveAt(idx);
                list.Add(pawn);
            }
            return true;
        }

        public static void TickPrisonerRecruitmentOneDay(WorldObject_WD_Outpost outpost)
        {
            if (outpost == null || outpost.Destroyed) return;
            List<Pawn> list = outpost.Prisoners;
            if (list.Count == 0) return;

            float resistanceDrop = OutpostExpertUtility.GetRecruiterResistanceReductionPerDay(outpost);
            int slots = OutpostPrisonerResistanceScaling.GetConcurrentRecruitSlots(outpost);
            int used = 0;
            float resistanceReduced = 0f;
            bool convertedAny = false;

            var toRecruit = new List<Pawn>();
            for (int i = 0; i < list.Count; i++)
            {
                Pawn pawn = list[i];
                if (!ConsumesRecruitSlot(outpost, pawn)) continue;
                if (used >= slots) break;
                used++;

                // Conversion Chair pulse: flip Recruitable only; resistance starts on a later pulse.
                if (NeedsConversionChairFlip(outpost, pawn))
                {
                    if (TryApplyConversionChairToPawn(pawn))
                        convertedAny = true;
                    continue;
                }

                if (!IsEligibleRecruitCandidate(pawn)) continue;

                float resistance = pawn.guest.resistance;
                if (resistance > 0f && resistanceDrop > 0f)
                {
                    float after = Mathf.Max(0f, resistance - resistanceDrop);
                    resistanceReduced += resistance - after;
                    pawn.guest.resistance = after;
                    resistance = after;
                }

                if (resistance <= 0f)
                    toRecruit.Add(pawn);
            }

            if (resistanceReduced > 0f)
            {
                WorldDominationSettings seth = WorldDominationMod.settings;
                float perPoint = seth?.outpostRecruitSocialXpPerResistance ?? 0f;
                if (perPoint > 0f)
                {
                    Outpost_OccupantProgression.ApplySkillXpPoolSplit(
                        outpost,
                        resistanceReduced * perPoint,
                        SkillDefOf.Social);
                }
            }

            if (toRecruit.Count > 0)
                outpost.RecruitPrisonersBatch(toRecruit);

            if (toRecruit.Count > 0 || convertedAny || (resistanceDrop > 0f && used > 0))
                Window_Prisoners.InvalidateCache();
        }

        /// <summary>
        /// Conversion Chair: flip unwavering → recruitable (permanent). On that first flip only,
        /// switch MaintainOnly → Attempt Recruit. Returns true when a flip happened.
        /// Resistance is not reduced here; the next daily pulse chips them if they still hold a slot.
        /// </summary>
        public static bool TryApplyConversionChairToPawn(Pawn pawn)
        {
            if (pawn?.guest == null || pawn.Destroyed || pawn.Dead) return false;
            if (pawn.IsSubhuman) return false;
            if (pawn.guest.Recruitable) return false;

            pawn.guest.Recruitable = true;
            if (!pawn.guest.Recruitable) return false;

            if (pawn.guest.ExclusiveInteractionMode == PrisonerInteractionModeDefOf.MaintainOnly)
            {
                PrisonerInteractionModeDef recruit = PrisonerInteractionModeDefOf.AttemptRecruit;
                if (recruit != null)
                    pawn.guest.SetExclusiveInteraction(recruit);
            }
            return true;
        }
    }
}
