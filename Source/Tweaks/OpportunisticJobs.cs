using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace KeitetsuTweaks.Tweaks
{
    /// <summary>
    /// Hooks into the place where the game slips in a hauling job on the way to another job. The
    /// game queues the original job and resumes it afterwards. Inspired by Common Sense by avilmask.
    /// - Sensible detours: before a bill, the hauling detour is measured to the first ingredient,
    ///   where the colonist goes first, instead of to the workbench.
    /// - Clean before work: a cleaning job is slipped in if there was no hauling.
    /// </summary>
    [HarmonyPatch(typeof(Pawn_JobTracker), nameof(Pawn_JobTracker.TryOpportunisticJob))]
    internal static class OpportunisticJobs
    {
        /// <summary>
        /// Per pawn (thingIDNumber), the last job (loadID) there was a look for filth before. The
        /// queued job runs through here again after the cleaning, so this keeps the limit.
        /// </summary>
        private static readonly Dictionary<int, int> checkedJobs = new Dictionary<int, int>();

        private static KeitetsuTweaksSettings Settings => KeitetsuTweaksMod.Settings;

        private static void Prefix(Job job, ref LocalTargetInfo? __state)
        {
            if (Settings.sensibleDetours && job.def == JobDefOf.DoBill && job.targetQueueB?.Count > 0
                && job.targetQueueB[0].Thing?.SpawnedOrAnyParentSpawned == true)
            {
                __state = job.targetA;
                job.targetA = job.targetQueueB[0].Thing.PositionHeld;
            }
        }

        [HarmonyPriority(Priority.First)]
        private static void Postfix(Job job, Pawn ___pawn, ref Job __result, ref LocalTargetInfo? __state)
        {
            Restore(job, ref __state);
            if (__result != null || job.playerForced || !Settings.cleanBeforeWork
                || !Cleaning.CanClean(___pawn))
            {
                return;
            }
            IntVec3 spot = SpotToClean(job);
            if (!spot.IsValid || (checkedJobs.TryGetValue(___pawn.thingIDNumber, out int id) && id == job.loadID))
            {
                return;
            }
            checkedJobs[___pawn.thingIDNumber] = job.loadID;
            __result = Cleaning.CleanJob(___pawn, spot, Settings.cleanBeforeWorkLimit);
        }

        private static void Finalizer(Job job, ref LocalTargetInfo? __state) => Restore(job, ref __state);

        private static void Restore(Job job, ref LocalTargetInfo? state)
        {
            if (state.HasValue)
            {
                job.targetA = state.Value;
                state = null;
            }
        }

        /// <summary>A cell in the room to clean before <paramref name="job"/>, or invalid if it needs none.</summary>
        private static IntVec3 SpotToClean(Job job)
        {
            if (job.def == JobDefOf.DoBill)
            {
                // Cleaning while crafting replaces this: it cleans once the ingredients are there.
                return Settings.cleanWhileCrafting || !CompCleanAround.Allowed(job.targetA.Thing)
                    ? IntVec3.Invalid
                    : Cleaning.CellInRoom(job.targetA);
            }
            if (job.def == JobDefOf.Research || job.def == JobDefOf.OperateScanner
                || job.def == JobDefOf.PrisonerAttemptRecruit || job.def == JobDefOf.PrisonerConvert
                || job.def == JobDefOf.PrisonerEnslave || job.def == JobDefOf.SpectateCeremony)
            {
                return Cleaning.CellInRoom(job.targetA);
            }
            // Recreation at a building: around the seat if there is one, else around the building.
            if (job.def.joyKind != null && job.targetA.Thing is Building
                && job.def.driverClass != typeof(JobDriver_SocialRelax))
            {
                return Cleaning.CellInRoom(job.targetB.IsValid ? job.targetB : job.targetA);
            }
            return IsWorkAtBuilding(job) ? Cleaning.CellInRoom(job.targetA) : IntVec3.Invalid;
        }

        /// <summary>
        /// Any other work at a building in a room, such as refueling or hacking. Not emergencies
        /// and construction work: a building site gets dirty anyway.
        /// </summary>
        private static bool IsWorkAtBuilding(Job job)
        {
            WorkGiverDef work = job.workGiverDef;
            return work != null && !work.emergency && work.workType != WorkTypeDefOf.Construction
                && job.def.allowOpportunisticPrefix && job.targetA.Thing is Building { Spawned: true } building
                && !(building is Frame) && !(building is Building_Door) && CompCleanAround.Allowed(building)
                && Cleaning.CellInRoom(building).GetRoom(building.Map)?.PsychologicallyOutdoors == false;
        }
    }
}
