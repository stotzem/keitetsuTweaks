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
    /// Finds the filth colonists clean on the side: before work or a meal, between fetching the
    /// ingredients and crafting, and after tending. The vanilla cleaning work giver decides what
    /// may be cleaned (home area, reservations, fresh filth), so other mods that change it count.
    /// Inspired by Common Sense by avilmask.
    /// </summary>
    internal static class Cleaning
    {
        /// <summary>Rooms up to this size (in cells) are cleaned as a whole, larger ones only close by.</summary>
        private const int WholeRoomCells = 160;

        private const float IndoorRadius = 10f;
        private const float OutdoorRadius = 4f;

        /// <summary>Most filth cleaned in one go, even if the limit in the settings is 0 (unlimited).</summary>
        private const int HardLimit = 60;

        private static WorkGiver_Scanner cleaner;

        private static WorkGiver_Scanner Cleaner => cleaner ??=
            DefDatabase<WorkGiverDef>.GetNamedSilentFail("CleanFilth")?.Worker as WorkGiver_Scanner;

        private static readonly Action<JobDriver, Func<JobCondition, Job>> SetFinalizerJob =
            AccessTools.MethodDelegate<Action<JobDriver, Func<JobCondition, Job>>>(
                AccessTools.Method(typeof(JobDriver), "SetFinalizerJob"));

        /// <summary>
        /// Whether the pawn is one of the player's people, has cleaning turned on in the work tab,
        /// is free to do it and doesn't need a doctor first.
        /// </summary>
        public static bool CanClean(Pawn pawn) =>
            pawn.Spawned && pawn.IsColonist && !pawn.Drafted && !pawn.Downed && !pawn.InMentalState
            && !pawn.IsBurning() && pawn.workSettings?.Initialized == true
            && !pawn.WorkTypeIsDisabled(WorkTypeDefOf.Cleaning) && pawn.workSettings.WorkIsActive(WorkTypeDefOf.Cleaning)
            && pawn.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation)
            && !HealthAIUtility.ShouldBeTendedNowByPlayer(pawn);

        /// <summary>
        /// The filth around <paramref name="center"/>, nearest first: the whole room with its
        /// doorways, or only close by if the room is large or it is outdoors. At most
        /// <paramref name="limit"/> pieces, 0 means no limit.
        /// </summary>
        public static List<Thing> FilthAround(Pawn pawn, IntVec3 center, int limit)
        {
            var found = new List<Thing>();
            Map map = pawn.Map;
            if (Cleaner == null || !center.IsValid || !center.InBounds(map))
            {
                return found;
            }
            Room room = center.GetRoom(map);
            bool outdoors = room == null || room.PsychologicallyOutdoors;
            IEnumerable<Filth> candidates = !outdoors && room.CellCount <= WholeRoomCells
                ? FilthInRoom(room)
                : FilthInRadius(map, center, outdoors ? null : room);
            int max = limit > 0 ? limit : HardLimit;
            foreach (Filth filth in candidates)
            {
                if (!filth.IsForbidden(pawn) && Cleaner.HasJobOnThing(pawn, filth)
                    && pawn.CanReach(filth, PathEndMode.Touch, Danger.None))
                {
                    found.Add(filth);
                    if (found.Count >= max)
                    {
                        break;
                    }
                }
            }
            return found;

            IEnumerable<Filth> FilthInRoom(Room inside) => inside.ContainedAndAdjacentThings.OfType<Filth>()
                .Where(f => f.GetRoom() is Room r && (r == inside || r.IsDoorway))
                .OrderBy(f => f.Position.DistanceToSquared(center)).ToList();
        }

        /// <summary>The filth close to a cell; only in <paramref name="room"/> and doorways, unless it is null.</summary>
        private static IEnumerable<Filth> FilthInRadius(Map map, IntVec3 center, Room room)
        {
            foreach (IntVec3 cell in GenRadial.RadialCellsAround(center, room == null ? OutdoorRadius : IndoorRadius, true))
            {
                if (!cell.InBounds(map)
                    || (room != null && !(cell.GetRoom(map) is Room there && (there == room || there.IsDoorway))))
                {
                    continue;
                }
                List<Thing> things = cell.GetThingList(map);
                for (int i = 0; i < things.Count; i++)
                {
                    if (things[i] is Filth filth)
                    {
                        yield return filth;
                    }
                }
            }
        }

        /// <summary>A vanilla cleaning job for the filth around a cell, or null if there is none.</summary>
        public static Job CleanJob(Pawn pawn, IntVec3 center, int limit)
        {
            List<Thing> filth = FilthAround(pawn, center, limit);
            if (filth.Count == 0)
            {
                return null;
            }
            Job job = JobMaker.MakeJob(JobDefOf.Clean);
            // From each piece to the one closest to it, instead of zigzagging through the room.
            IntVec3 position = pawn.Position;
            while (filth.Count > 0)
            {
                Thing next = TakeClosest(filth, position);
                position = next.Position;
                job.AddQueuedTarget(TargetIndex.A, next);
            }
            return job;
        }

        private static Thing TakeClosest(List<Thing> filth, IntVec3 position)
        {
            Thing closest = filth.MinBy(f => f.Position.DistanceToSquared(position));
            filth.Remove(closest);
            return closest;
        }

        /// <summary>
        /// Toils that clean as a part of another job, with nothing to do if
        /// <paramref name="findFilth"/> returns null or an empty list. They have to be added
        /// whatever the settings are, so the saved toil index of a running job stays valid.
        /// </summary>
        /// <param name="barIndex">A target the job doesn't need any more, for the progress bar; None for no bar.</param>
        /// <param name="goBack">Where to go after cleaning, or null if the next toil walks by itself.</param>
        public static IEnumerable<Toil> CleanToils(JobDriver driver, Func<List<Thing>> findFilth, TargetIndex barIndex, Toil goBack = null)
        {
            Pawn pawn = driver.pawn;
            Job job = driver.job;
            List<Thing> filth = null;
            Filth current = null;
            float workDone = 0f;
            float totalDone = 0f;
            float totalNeeded = 1f;
            Toil end = Toils_General.Label();
            Toil cleaned = goBack ?? end;

            // After loading a game, this is null, and the job goes on without the rest of the cleaning.
            bool Gone() => current == null || !current.Spawned;

            Toil find = ToilMaker.MakeToil("KeitetsuTweaks_FindFilth");
            find.initAction = () =>
            {
                filth = !job.playerForced && CanClean(pawn) ? findFilth() : null;
                if (filth.NullOrEmpty())
                {
                    driver.JumpToToil(end);
                }
            };
            find.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return find;

            Toil next = ToilMaker.MakeToil("KeitetsuTweaks_NextFilth");
            next.initAction = () =>
            {
                filth?.RemoveAll(f => !f.Spawned || !pawn.CanReserve(f));
                if (filth.NullOrEmpty())
                {
                    current = null;
                    driver.JumpToToil(cleaned);
                    return;
                }
                current = (Filth)TakeClosest(filth, pawn.Position);
                pawn.Reserve(current, job);
                if (barIndex != TargetIndex.None)
                {
                    job.SetTarget(barIndex, current);
                }
            };
            next.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return next;

            // Not Toils_Goto.GotoThing: it ends the whole job if rain washes the filth away.
            Toil go = ToilMaker.MakeToil("KeitetsuTweaks_GotoFilth");
            go.initAction = () => pawn.pather.StartPath(current, PathEndMode.Touch);
            go.defaultCompleteMode = ToilCompleteMode.PatherArrival;
            go.JumpIf(Gone, next);
            yield return go;

            Toil clean = ToilMaker.MakeToil("KeitetsuTweaks_CleanFilth");
            clean.initAction = () =>
            {
                workDone = 0f;
                totalDone = 0f;
                if (!Gone())
                {
                    totalNeeded = Mathf.Max(1f, current.def.filth.cleaningWorkToReduceThickness * current.thickness);
                }
            };
            clean.tickIntervalAction = delta =>
            {
                if (Gone())
                {
                    return;
                }
                // The same speed as the vanilla cleaning job.
                float work = pawn.GetStatValue(StatDefOf.CleaningSpeed) * delta;
                float floor = current.Position.GetTerrain(current.Map).GetStatValueAbstract(StatDefOf.CleaningTimeFactor);
                if (floor != 0f)
                {
                    work /= floor;
                }
                workDone += work;
                totalDone += work;
                if (workDone > current.def.filth.cleaningWorkToReduceThickness)
                {
                    workDone = 0f;
                    current.ThinFilth();
                    if (current.Destroyed)
                    {
                        pawn.records.Increment(RecordDefOf.MessesCleaned);
                        driver.JumpToToil(next);
                    }
                }
            };
            clean.defaultCompleteMode = ToilCompleteMode.Never;
            clean.WithEffect(EffecterDefOf.Clean, () => current);
            if (barIndex != TargetIndex.None)
            {
                clean.WithProgressBar(barIndex, () => totalDone / totalNeeded, interpolateBetweenActorAndTarget: true);
            }
            clean.PlaySustainerOrSound(() =>
            {
                SoundDef sound = current?.def.filth.cleaningSound;
                return sound.NullOrUndefined() ? SoundDefOf.Interact_CleanFilth : sound;
            });
            clean.JumpIf(Gone, next);
            yield return clean;

            if (goBack != null)
            {
                yield return goBack;
            }
            yield return end;
        }

        /// <summary>A cell in the room of a thing: buildings may block their own cell, which has no room.</summary>
        public static IntVec3 CellInRoom(LocalTargetInfo target)
        {
            if (!(target.Thing is Building building) || !building.Spawned)
            {
                return target.Cell;
            }
            if (building.def.hasInteractionCell)
            {
                return building.InteractionCell;
            }
            if (building.GetRoom() != null)
            {
                return building.Position;
            }
            foreach (IntVec3 cell in GenAdj.CellsAdjacentCardinal(building))
            {
                if (cell.InBounds(building.Map) && cell.GetRoom(building.Map) != null)
                {
                    return cell;
                }
            }
            return building.Position;
        }

        /// <summary>
        /// Clean after tending: the doctor cleans around the patient as the final part of the job,
        /// unless somebody else still needs tending.
        /// </summary>
        [HarmonyPatch(typeof(JobDriver_TendPatient), "MakeNewToils")]
        private static class AfterTending
        {
            private static IEnumerable<Toil> Postfix(IEnumerable<Toil> __result, JobDriver_TendPatient __instance)
            {
                SetFinalizerJob(__instance, condition => FinalJob(__instance, condition));
                foreach (Toil toil in __result)
                {
                    yield return toil;
                }
            }

            private static Job FinalJob(JobDriver driver, JobCondition condition)
            {
                KeitetsuTweaksSettings settings = KeitetsuTweaksMod.Settings;
                Pawn doctor = driver.pawn;
                Pawn patient = driver.job.targetA.Pawn;
                if (!settings.cleanAfterTending || condition != JobCondition.Succeeded || driver.job.playerForced || patient == null
                    || !patient.Spawned || !CanClean(doctor)
                    || doctor.Map.mapPawns.FreeColonistsAndPrisonersSpawned.Any(p =>
                        p != patient && HealthAIUtility.ShouldBeTendedNowByPlayer(p)))
                {
                    return null;
                }
                return CleanJob(doctor, patient.Position, settings.cleanAfterTendingLimit);
            }
        }

        /// <summary>
        /// Clean before work also covers prison cells: who brought food to a prisoner cleans the
        /// cell afterwards.
        /// </summary>
        [HarmonyPatch(typeof(JobDriver_FoodDeliver), "MakeNewToils")]
        private static class AfterFoodDelivery
        {
            private static IEnumerable<Toil> Postfix(IEnumerable<Toil> __result, JobDriver_FoodDeliver __instance)
            {
                SetFinalizerJob(__instance, condition => FinalJob(__instance, condition));
                foreach (Toil toil in __result)
                {
                    yield return toil;
                }
            }

            private static Job FinalJob(JobDriver driver, JobCondition condition)
            {
                KeitetsuTweaksSettings settings = KeitetsuTweaksMod.Settings;
                return settings.cleanBeforeWork && condition == JobCondition.Succeeded && !driver.job.playerForced
                    && CanClean(driver.pawn)
                    ? CleanJob(driver.pawn, driver.job.targetC.Cell, settings.cleanBeforeWorkLimit)
                    : null;
            }
        }

        /// <summary>
        /// Clean before eating: once the food is in hand, the pawn cleans around the seat they are
        /// going to take. Not if there is no seat, or if they are too hungry to wait.
        /// </summary>
        [HarmonyPatch]
        private static class BeforeEating
        {
            private static IEnumerable<System.Reflection.MethodBase> TargetMethods()
            {
                yield return AccessTools.Method(typeof(JobDriver_Ingest), "PrepareToIngestToils_ToolUser");
                yield return AccessTools.Method(typeof(JobDriver_Ingest), "PrepareToIngestToils_Dispenser");
            }

            private static IEnumerable<Toil> Postfix(IEnumerable<Toil> __result, JobDriver_Ingest __instance)
            {
                foreach (Toil toil in __result)
                {
                    if (toil.debugName == "CarryIngestibleToChewSpot")
                    {
                        // Target C is only used for extra food, which has been taken by now.
                        foreach (Toil extra in CleanToils(__instance, () => FilthAtSeat(__instance), TargetIndex.C))
                        {
                            yield return extra;
                        }
                    }
                    yield return toil;
                }
            }

            private static List<Thing> FilthAtSeat(JobDriver driver)
            {
                KeitetsuTweaksSettings settings = KeitetsuTweaksMod.Settings;
                Pawn pawn = driver.pawn;
                Thing food = driver.job.targetA.Thing;
                if (!settings.cleanBeforeEating || food == null || pawn.needs.food?.CurCategory >= HungerCategory.UrgentlyHungry
                    || !Toils_Ingest.TryFindChairOrSpot(pawn, food, out IntVec3 cell)
                    || !cell.GetThingList(pawn.Map).Any(t => t.def.building?.isSittable == true))
                {
                    return null;
                }
                return FilthAround(pawn, cell, settings.cleanBeforeWorkLimit);
            }
        }

        /// <summary>Clean before socializing: the same at a gathering spot, once the drink is in hand.</summary>
        [HarmonyPatch(typeof(JobDriver_SocialRelax), "MakeNewToils")]
        private static class BeforeSocializing
        {
            private static IEnumerable<Toil> Postfix(IEnumerable<Toil> __result, JobDriver_SocialRelax __instance)
            {
                bool added = false;
                foreach (Toil toil in __result)
                {
                    if (!added && toil.debugName == "GotoCell")
                    {
                        added = true;
                        // The job needs all three targets to the end, so there is no progress bar.
                        foreach (Toil extra in CleanToils(__instance, () => FilthAtSeat(__instance), TargetIndex.None))
                        {
                            yield return extra;
                        }
                    }
                    yield return toil;
                }
            }

            private static List<Thing> FilthAtSeat(JobDriver driver)
            {
                KeitetsuTweaksSettings settings = KeitetsuTweaksMod.Settings;
                return settings.cleanBeforeEating
                    ? FilthAround(driver.pawn, CellInRoom(driver.job.targetB), settings.cleanBeforeWorkLimit)
                    : null;
            }
        }

        /// <summary>
        /// Don't clear snow while it falls: no clearing of snow or sand during snow, rain or a
        /// sandstorm, unless ordered.
        /// </summary>
        [HarmonyPatch(typeof(WorkGiver_ClearSnowOrSand), nameof(WorkGiver_ClearSnowOrSand.ShouldSkip))]
        private static class SkipSnowClearing
        {
            private static void Postfix(Pawn pawn, bool forced, ref bool __result)
            {
                if (__result || forced || !KeitetsuTweaksMod.Settings.skipSnowClearing)
                {
                    return;
                }
                WeatherManager weather = pawn.Map.weatherManager;
                __result = weather.SnowRate > 0.01f || weather.RainRate > 0.01f || weather.SandRate > 0.01f;
            }
        }
    }

    /// <summary>
    /// A switch on every workbench that turns cleaning around it off. The comp is added to all
    /// buildings with a bills tab at startup; the switch only shows while its setting is on.
    /// </summary>
    public class CompCleanAround : ThingComp
    {
        private bool clean = true;

        /// <summary>Whether colonists may clean around this building before or while using it.</summary>
        public static bool Allowed(Thing thing) =>
            !KeitetsuTweaksMod.Settings.cleanPerBench || thing?.TryGetComp<CompCleanAround>()?.clean != false;

        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Values.Look(ref clean, "KeitetsuTweaks_cleanAround", true);
        }

        public override IEnumerable<Gizmo> CompGetGizmosExtra()
        {
            KeitetsuTweaksSettings settings = KeitetsuTweaksMod.Settings;
            if (settings.cleanPerBench && (settings.cleanBeforeWork || settings.cleanWhileCrafting)
                && parent.Faction == Faction.OfPlayer)
            {
                yield return new Command_Toggle
                {
                    defaultLabel = "KeitetsuTweaks_CleanAround".Translate(),
                    defaultDesc = "KeitetsuTweaks_CleanAround_Desc".Translate(),
                    icon = ThingDefOf.Filth_Dirt.uiIcon,
                    isActive = () => clean,
                    toggleAction = () => clean = !clean,
                };
            }
        }
    }

    [StaticConstructorOnStartup]
    internal static class CleanAroundSetup
    {
        static CleanAroundSetup()
        {
            foreach (ThingDef def in DefDatabase<ThingDef>.AllDefs)
            {
                if (def.category == ThingCategory.Building && typeof(ThingWithComps).IsAssignableFrom(def.thingClass)
                    && def.inspectorTabs?.Contains(typeof(ITab_Bills)) == true)
                {
                    def.comps.Add(new CompProperties(typeof(CompCleanAround)));
                }
            }
        }
    }
}
