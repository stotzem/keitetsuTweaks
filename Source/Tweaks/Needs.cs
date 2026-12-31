using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace KeitetsuTweaks.Tweaks
{
    /// <summary>
    /// How colonists spend their free time: recreation, meditation, wandering and sleep. Inspired
    /// by Common Sense by avilmask.
    /// </summary>
    internal static class Needs
    {
        private static KeitetsuTweaksSettings Settings => KeitetsuTweaksMod.Settings;

        /// <summary>
        /// Drink up in time: who relaxes with a drink finishes it as soon as it fills up the rest
        /// of the recreation need, instead of sitting on until the need is full without it.
        /// </summary>
        [HarmonyPatch(typeof(JobDriver_SocialRelax), "MakeNewToils")]
        private static class SocialRelaxEconomy
        {
            /// <summary>Sit at least this long (in ticks), so there is time for a chat.</summary>
            private const int MinSittingTicks = 600;

            private static IEnumerable<Toil> Postfix(IEnumerable<Toil> __result, JobDriver_SocialRelax __instance)
            {
                foreach (Toil toil in __result)
                {
                    if (toil.socialMode == RandomSocialMode.SuperActive && toil.tickIntervalAction != null)
                    {
                        Action<int> vanilla = toil.tickIntervalAction;
                        toil.tickIntervalAction = delta =>
                        {
                            int index = __instance.CurToilIndex;
                            vanilla(delta);
                            if (Settings.socialRelaxEconomy && !__instance.ended && __instance.CurToilIndex == index
                                && __instance.ticksLeftThisToil < toil.defaultDuration - MinSittingTicks
                                && DrinkFillsUp(__instance.pawn, __instance.job))
                            {
                                __instance.ReadyForNextToil();
                            }
                        };
                    }
                    yield return toil;
                }
            }

            private static bool DrinkFillsUp(Pawn pawn, Job job)
            {
                IngestibleProperties drink = job.targetC.Thing?.def.ingestible;
                Need_Joy joy = pawn.needs.joy;
                if (drink == null || joy == null || job.doUntilGatheringEnded)
                {
                    return false;
                }
                float gain = drink.joy * joy.tolerances.JoyFactorFromTolerance(drink.JoyKind);
                return gain > 0f && joy.CurLevel + gain >= 1f;
            }
        }

        /// <summary>
        /// Mood recovers while asleep: the game freezes the mood of sleeping people. With this, a
        /// low mood slowly rises to the middle, but not above what the pawn's thoughts allow.
        /// </summary>
        [HarmonyPatch(typeof(Need_Mood), nameof(Need_Mood.NeedInterval))]
        private static class MoodRecovery
        {
            private const float Target = 0.5f;

            /// <summary>2% per hour (a need interval is 150 ticks, 0.06 hours).</summary>
            private const float PerInterval = 0.02f * 0.06f;

            private static void Postfix(Need_Mood __instance, Pawn ___pawn)
            {
                if (Settings.moodRecoversAsleep && __instance.CurLevel < Target && !___pawn.Awake()
                    && !___pawn.Suspended && !___pawn.InMentalState
                    && ___pawn.health.capacities.CanBeAwake)
                {
                    float limit = Mathf.Min(Target, __instance.CurInstantLevel);
                    if (__instance.CurLevel < limit)
                    {
                        __instance.CurLevel = Mathf.Min(limit, __instance.CurLevel + PerInterval);
                    }
                }
            }
        }

        /// <summary>
        /// Meditation economy: who meditates in their free time stops once the psyfocus is where
        /// it should be and there is no more recreation to gain. Reigning isn't affected.
        /// </summary>
        [HarmonyPatch(typeof(JobDriver_Meditate), "MeditationTick")]
        private static class MeditationEconomy
        {
            private static void Postfix(JobDriver_Meditate __instance)
            {
                Pawn pawn = __instance.pawn;
                if (!Settings.meditationEconomy || !pawn.IsHashIntervalTick(60) || __instance.ended
                    || __instance.GetType() != typeof(JobDriver_Meditate) || !pawn.IsColonist
                    || __instance.job.playerForced || pawn.InBed()
                    || pawn.timetable?.CurrentAssignment == TimeAssignmentDefOf.Meditate)
                {
                    return;
                }
                Need_Joy joy = pawn.needs.joy;
                bool joyDone = joy == null || joy.CurLevel > 0.98f || joy.tolerances.BoredOf(__instance.job.def.joyKind);
                Pawn_PsychicEntropyTracker psyche = pawn.psychicEntropy;
                bool psyfocusDone = !ModsConfig.RoyaltyActive || psyche == null || !pawn.HasPsylink
                    || psyche.PsychicSensitivity <= float.Epsilon
                    || psyche.CurrentPsyfocus >= Mathf.Min(psyche.TargetPsyfocus, 0.99f);
                if (joyDone && psyfocusDone)
                {
                    __instance.EndJobWith(JobCondition.Succeeded);
                }
            }
        }

        /// <summary>
        /// Recreation outdoors: who needs to get out and could enjoy it now looks for recreation
        /// under the open sky first.
        /// </summary>
        [HarmonyPatch(typeof(JobGiver_GetJoy), "TryGiveJob")]
        private static class OutdoorRecreation
        {
            private const float OutdoorsBelow = 0.5f;
            private const int Tries = 8;

            private static readonly Func<JobGiver_GetJoy, Pawn, Job> TryGiveJob =
                AccessTools.MethodDelegate<Func<JobGiver_GetJoy, Pawn, Job>>(AccessTools.Method(typeof(JobGiver_GetJoy), "TryGiveJob"));

            private static bool searching;

            private static void Postfix(JobGiver_GetJoy __instance, Pawn pawn, ref Job __result)
            {
                // Only for ordinary recreation, not for its variants in bed, at gatherings etc.
                if (searching || __result == null || !Settings.outdoorRecreation
                    || __instance.GetType() != typeof(JobGiver_GetJoy)
                    || pawn.needs.outdoors == null || pawn.needs.outdoors.CurLevel >= OutdoorsBelow
                    || IsOutdoors(pawn, __result) || !JoyUtility.EnjoyableOutsideNow(pawn))
                {
                    return;
                }
                searching = true;
                try
                {
                    for (int i = 0; i < Tries; i++)
                    {
                        Job job = TryGiveJob(__instance, pawn);
                        if (job == null)
                        {
                            return;
                        }
                        if (IsOutdoors(pawn, job))
                        {
                            JobMaker.ReturnToPool(__result);
                            __result = job;
                            return;
                        }
                        JobMaker.ReturnToPool(job);
                    }
                }
                finally
                {
                    searching = false;
                }
            }

            /// <summary>Whether the job takes place at a spot without a roof: the seat if there is one, else the target.</summary>
            private static bool IsOutdoors(Pawn pawn, Job job)
            {
                LocalTargetInfo target = job.targetB.IsValid ? job.targetB : job.targetA;
                IntVec3 cell = target.HasThing ? target.Thing.PositionHeld : target.Cell;
                return cell.IsValid && cell.InBounds(pawn.Map) && !cell.Roofed(pawn.Map)
                    && cell.GetRoom(pawn.Map)?.PsychologicallyOutdoors != false;
            }
        }

        /// <summary>
        /// Other needs during recreation: once the recreation need is full, a colonist does other
        /// things until it has dropped to 80%, instead of returning to the fun every few minutes.
        /// Who wakes up early and hasn't had enough fun yet has some before going to work.
        /// </summary>
        [HarmonyPatch(typeof(ThinkNode_Priority_GetJoy), nameof(ThinkNode_Priority_GetJoy.GetPriority))]
        private static class OtherNeedsDuringRecreation
        {
            private const float FullFrom = 0.95f;
            private const float AgainBelow = 0.8f;

            /// <summary>In hours scheduled for sleep, the game gives work 3 and recreation 2.</summary>
            private const float AboveWorkWhenAwake = 4f;

            /// <summary>Pawns (thingIDNumber) that had enough fun for now.</summary>
            private static readonly HashSet<int> satisfied = new HashSet<int>();

            private static void Postfix(Pawn pawn, ref float __result)
            {
                if (!Settings.otherNeedsDuringRecreation || pawn.needs.joy == null)
                {
                    return;
                }
                float level = pawn.needs.joy.CurLevel;
                if (level >= FullFrom)
                {
                    satisfied.Add(pawn.thingIDNumber);
                }
                else if (level < AgainBelow)
                {
                    satisfied.Remove(pawn.thingIDNumber);
                }
                if (__result > 0f && satisfied.Contains(pawn.thingIDNumber))
                {
                    __result = 0f;
                }
                else if (__result > 0f && pawn.timetable?.CurrentAssignment == TimeAssignmentDefOf.Sleep)
                {
                    __result = Mathf.Max(__result, AboveWorkWhenAwake);
                }
            }
        }

        /// <summary>
        /// Sheltered and polite wandering: idle colonists and their animals stay under a roof in bad
        /// weather. They and guests keep out of other people's bedrooms, prison cells, hospitals,
        /// fridges and containment cells.
        /// </summary>
        private static class Wandering
        {
            /// <summary>After this many tries the game takes any cell, so the search never fails.</summary>
            private const int MaxTryIndex = 25;

            private const int BuildingsToTry = 60;

            private static RoomRoleDef containmentCell;
            private static bool lookedForContainmentCell;

            /// <summary>Only there with Anomaly.</summary>
            private static RoomRoleDef ContainmentCell
            {
                get
                {
                    if (!lookedForContainmentCell)
                    {
                        lookedForContainmentCell = true;
                        containmentCell = DefDatabase<RoomRoleDef>.GetNamedSilentFail("ContainmentCell");
                    }
                    return containmentCell;
                }
            }

            private static bool IsBad(Pawn pawn, IntVec3 cell) =>
                (Settings.wanderSheltered && StaysInside(pawn) && !cell.Roofed(pawn.Map))
                || (Settings.wanderPolitely && IsPolite(pawn) && IsPrivate(pawn, cell.GetRoom(pawn.Map)));

            private static bool StaysInside(Pawn pawn)
            {
                if (pawn.InMentalState)
                {
                    return false;
                }
                if (pawn.IsColonist)
                {
                    return !JoyUtility.EnjoyableOutsideNow(pawn);
                }
                // Animals don't mind the rain, only what harms them.
                return pawn.IsAnimal && pawn.Faction == Faction.OfPlayer
                    && (pawn.Map.gameConditionManager.ConditionIsActive(GameConditionDefOf.ToxicFallout)
                        || (pawn.Map.Biome.inVacuum && pawn.ConcernedByVacuum));
            }

            private static bool IsPolite(Pawn pawn) =>
                pawn.Faction != null && !pawn.InMentalState && !pawn.IsPrisoner && !pawn.HostileTo(Faction.OfPlayer);

            private static bool IsPrivate(Pawn pawn, Room room)
            {
                if (room == null || room.PsychologicallyOutdoors)
                {
                    return false;
                }
                if (room.IsPrisonCell || room.Role == RoomRoleDefOf.Hospital
                    || (room.Role != null && room.Role == ContainmentCell) || RoomRoleWorker_Fridge.IsFridge(room))
                {
                    return true;
                }
                return room.Role == RoomRoleDefOf.Bedroom && room.Owners.Any()
                    && pawn.ownership?.OwnedBed?.GetRoom() != room
                    && !room.Owners.Any(o => o == pawn || o == pawn.playerSettings?.Master
                        || LovePartnerRelationUtility.LovePartnerRelationExists(o, pawn));
            }

            [HarmonyPatch(typeof(RCellFinder), "CanWanderToCell")]
            private static class Cell
            {
                private static void Postfix(IntVec3 c, Pawn pawn, int tryIndex, ref bool __result)
                {
                    if (__result && tryIndex < MaxTryIndex && IsBad(pawn, c))
                    {
                        __result = false;
                    }
                }
            }

            /// <summary>
            /// The game ends up with a random cell if it finds nothing suitable, for example close
            /// to an outer wall. Who is at a good place already stays there instead.
            /// </summary>
            [HarmonyPatch(typeof(RCellFinder), nameof(RCellFinder.RandomWanderDestFor))]
            private static class Destination
            {
                private static void Postfix(Pawn pawn, ref IntVec3 __result)
                {
                    if (__result.InBounds(pawn.Map) && IsBad(pawn, __result) && !IsBad(pawn, pawn.Position))
                    {
                        __result = pawn.Position;
                    }
                }
            }

            /// <summary>The cell colonists wander around: if it is a bad one, take one next to a random building.</summary>
            [HarmonyPatch(typeof(WanderUtility), nameof(WanderUtility.GetColonyWanderRoot))]
            private static class Root
            {
                private static void Postfix(Pawn pawn, ref IntVec3 __result)
                {
                    if (!__result.InBounds(pawn.Map) || !IsBad(pawn, __result))
                    {
                        return;
                    }
                    List<Building> buildings = pawn.Map.listerBuildings.allBuildingsColonist;
                    for (int i = 0; i < BuildingsToTry && buildings.Count > 0; i++)
                    {
                        Building building = buildings.RandomElement();
                        IntVec3 cell = GenAdjFast.AdjacentCells8Way(building).RandomElement();
                        if (cell.InBounds(pawn.Map) && pawn.Map.areaManager.Home[cell] && cell.Standable(pawn.Map)
                            && !cell.IsForbidden(pawn) && !IsBad(pawn, cell)
                            && pawn.CanReach(cell, PathEndMode.OnCell, Danger.None))
                        {
                            __result = cell;
                            return;
                        }
                    }
                }
            }
        }
    }

    /// <summary>
    /// Fridge: a storeroom with the cold side of a cooler in it that is set to cool food. Only a name for the room, while
    /// the setting is on; it wins against the vanilla storeroom by one point.
    /// </summary>
    public class RoomRoleWorker_Fridge : RoomRoleWorker_StoreRoom
    {
        /// <summary>In °C: food keeps longer below this.</summary>
        private const float FridgeBelow = 10f;

        public override float GetScore(Room room)
        {
            if (!KeitetsuTweaksMod.Settings.fridgeRooms)
            {
                return 0f;
            }
            float score = base.GetScore(room);
            return score > 0f && HasFridgeCooler(room) ? score + 1f : 0f;
        }

        /// <summary>Whether a room is a fridge, whatever it is called.</summary>
        public static bool IsFridge(Room room) =>
            room.Role?.Worker is RoomRoleWorker_StoreRoom && HasFridgeCooler(room);

        private static bool HasFridgeCooler(Room room)
        {
            foreach (Thing thing in room.ContainedAndAdjacentThings)
            {
                if (thing is Building_Cooler cooler && cooler.compTempControl?.TargetTemperature < FridgeBelow
                    && (cooler.Position + IntVec3.South.RotatedBy(cooler.Rotation)).GetRoom(room.Map) == room)
                {
                    return true;
                }
            }
            return false;
        }

        public override float GetScoreDeltaIfBuildingPlaced(Room room, ThingDef buildingDef) => 0f;
    }
}
