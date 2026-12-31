using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;
using Verse.Sound;

namespace KeitetsuTweaks.Tweaks
{
    /// <summary>
    /// Smarter work on bills: haul ingredients to storage first, fetch all ingredients in one go,
    /// clean between fetching and crafting, use up what spoils soon, and list all ingredients.
    /// Inspired by Common Sense by avilmask.
    /// </summary>
    internal static class Bills
    {
        private static KeitetsuTweaksSettings Settings => KeitetsuTweaksMod.Settings;

        /// <summary>
        /// Haul ingredients to storage first: if an ingredient lies around outside the workbench's
        /// room and only a part of the stack is needed, the whole stack is hauled to storage
        /// instead, if the storage is closer than the workbench. Then it is no longer lying around, so
        /// the bill is next.
        /// </summary>
        [HarmonyPatch(typeof(WorkGiver_DoBill), nameof(WorkGiver_DoBill.JobOnThing))]
        private static class HaulFirst
        {
            private static void Postfix(Pawn pawn, Thing thing, bool forced, ref Job __result)
            {
                if (!Settings.haulIngredientsFirst || forced || __result?.def != JobDefOf.DoBill
                    || !(__result.bill is Bill_Production) || __result.targetQueueB.NullOrEmpty()
                    || __result.countQueue?.Count != __result.targetQueueB.Count
                    || pawn.WorkTypeIsDisabled(WorkTypeDefOf.Hauling))
                {
                    return;
                }
                Room room = Cleaning.CellInRoom(thing).GetRoom(pawn.Map);
                for (int i = 0; i < __result.targetQueueB.Count; i++)
                {
                    Thing ingredient = __result.targetQueueB[i].Thing;
                    if (ingredient == null || !ingredient.Spawned || ingredient.def.stackLimit <= 1
                        || ingredient.stackCount <= __result.countQueue[i] || ingredient.IsInValidStorage()
                        || (room != null && !room.PsychologicallyOutdoors && ingredient.GetRoom() == room)
                        || !HaulAIUtility.PawnCanAutomaticallyHaul(pawn, ingredient, false))
                    {
                        continue;
                    }
                    // Only if the storage is closer than the workbench, so it doesn't become a long detour.
                    Job haul = HaulAIUtility.HaulToStorageJob(pawn, ingredient, false);
                    if (haul != null && ingredient.Position.DistanceToSquared(haul.targetB.Cell)
                        < ingredient.Position.DistanceToSquared(thing.Position))
                    {
                        __result = haul;
                        return;
                    }
                }
            }
        }

        /// <summary>
        /// Adds two parts to the bill job: before the vanilla collecting, the pawn puts all
        /// ingredients into the inventory (the vanilla toils can take them from there), and before
        /// the crafting, the pawn cleans. The toils are always added and skip themselves while
        /// their setting is off, so the saved toil index of a running job stays valid.
        /// </summary>
        [HarmonyPatch(typeof(JobDriver_DoBill), "MakeNewToils")]
        private static class DoBillToils
        {
            private static IEnumerable<Toil> Postfix(IEnumerable<Toil> __result, JobDriver_DoBill __instance)
            {
                __instance.AddFinishAction(_ => DropGathered(__instance));
                bool gatherAdded = false;
                bool cleanAdded = false;
                foreach (Toil toil in __result)
                {
                    if (!gatherAdded && toil.debugName == "ExtractNextTargetFromQueue")
                    {
                        gatherAdded = true;
                        foreach (Toil extra in GatherToils(__instance))
                        {
                            yield return extra;
                        }
                    }
                    else if (!cleanAdded && toil.debugName == "MakeUnfinishedThingIfNeeded")
                    {
                        cleanAdded = true;
                        foreach (Toil extra in CleanToils(__instance))
                        {
                            yield return extra;
                        }
                    }
                    yield return toil;
                }
            }

            private static IEnumerable<Toil> GatherToils(JobDriver_DoBill driver)
            {
                Pawn pawn = driver.pawn;
                Job job = driver.job;
                Toil done = Toils_General.Label();

                Toil next = ToilMaker.MakeToil("KeitetsuTweaks_NextIngredient");
                next.initAction = () =>
                {
                    int index = NextToGather(pawn, job);
                    if (index < 0)
                    {
                        driver.JumpToToil(done);
                    }
                    else
                    {
                        job.SetTarget(TargetIndex.C, job.targetQueueB[index].Thing);
                    }
                };
                next.defaultCompleteMode = ToilCompleteMode.Instant;
                yield return next;

                yield return Toils_Goto.GotoThing(TargetIndex.C, PathEndMode.ClosestTouch)
                    .FailOnForbidden(TargetIndex.C).FailOnSomeonePhysicallyInteracting(TargetIndex.C);

                Toil take = ToilMaker.MakeToil("KeitetsuTweaks_TakeIngredient");
                take.initAction = () =>
                {
                    Thing thing = job.targetC.Thing;
                    int index = job.targetQueueB.FindIndex(t => t.Thing == thing);
                    if (index < 0 || thing.stackCount < job.countQueue[index])
                    {
                        driver.EndJobWith(JobCondition.Incompletable);
                        return;
                    }
                    Map map = pawn.Map;
                    IntVec3 position = thing.Position;
                    Thing taken = thing.SplitOff(job.countQueue[index]);
                    if (!pawn.inventory.innerContainer.TryAdd(taken, canMergeWithExistingStacks: false))
                    {
                        GenPlace.TryPlaceThing(taken, position, map, ThingPlaceMode.Near);
                        driver.EndJobWith(JobCondition.Incompletable);
                        return;
                    }
                    thing.def.soundPickup?.PlayOneShot(new TargetInfo(pawn.Position, map));
                    if (taken != thing && map.reservationManager.ReservedBy(thing, pawn, job))
                    {
                        map.reservationManager.Release(thing, pawn, job);
                    }
                    job.targetQueueB[index] = taken;
                    driver.JumpToToil(next);
                };
                take.defaultCompleteMode = ToilCompleteMode.Instant;
                yield return take;

                yield return done;
            }

            /// <summary>
            /// The queue index of the closest ingredient that still has to be picked up, or -1. A
            /// single ingredient is left to the vanilla toils: carrying it by hand is as fast.
            /// </summary>
            private static int NextToGather(Pawn pawn, Job job)
            {
                List<LocalTargetInfo> queue = job.targetQueueB;
                if (!Settings.gatherIngredients || pawn.inventory == null || !pawn.RaceProps.Humanlike
                    || queue == null || queue.Count < 2 || job.countQueue?.Count != queue.Count)
                {
                    return -1;
                }
                int best = -1;
                int bestDistance = int.MaxValue;
                for (int i = 0; i < queue.Count; i++)
                {
                    Thing thing = queue[i].Thing;
                    if (thing == null || !thing.Spawned || thing is UnfinishedThing || job.countQueue[i] <= 0
                        || (Settings.gatherRespectCapacity
                            && MassUtility.CountToPickUpUntilOverEncumbered(pawn, thing) < job.countQueue[i]))
                    {
                        continue;
                    }
                    int distance = thing.Position.DistanceToSquared(pawn.Position);
                    if (distance < bestDistance)
                    {
                        best = i;
                        bestDistance = distance;
                    }
                }
                return best;
            }

            /// <summary>If the job ends early, ingredients still in the inventory are put down.</summary>
            private static void DropGathered(JobDriver_DoBill driver)
            {
                Pawn pawn = driver.pawn;
                Job job = driver.job;
                if (job == null || pawn.inventory == null || !pawn.SpawnedOrAnyParentSpawned)
                {
                    return;
                }
                var targets = new List<LocalTargetInfo> { job.targetB };
                if (job.targetQueueB != null)
                {
                    targets.AddRange(job.targetQueueB);
                }
                foreach (LocalTargetInfo target in targets)
                {
                    if (target.Thing != null && pawn.inventory.innerContainer.Contains(target.Thing))
                    {
                        pawn.inventory.innerContainer.TryDrop(target.Thing, pawn.PositionHeld, pawn.MapHeld,
                            ThingPlaceMode.Near, out _);
                    }
                }
            }

            private static IEnumerable<Toil> CleanToils(JobDriver_DoBill driver)
            {
                List<Thing> FindFilth() => Settings.cleanWhileCrafting && CompCleanAround.Allowed(driver.job.targetA.Thing)
                    ? Cleaning.FilthAround(driver.pawn, Cleaning.CellInRoom(driver.job.targetA), Settings.cleanWhileCraftingLimit)
                    : null;

                return Cleaning.CleanToils(driver, FindFilth, TargetIndex.C,
                    goBack: Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.InteractionCell));
            }
        }

        /// <summary>
        /// Use ingredients before they spoil: among the ingredients found, those that spoil first
        /// come first, then the closest ones. The game looks at the surroundings of the workbench
        /// step by step and stops when it has enough, so this doesn't send anybody across the map.
        /// If it finds an ingredient in a storage, everything else in there counts as found too.
        /// </summary>
        private static class SpoilingFirst
        {
            private const int TicksPerStep = GenDate.TicksPerHour;

            /// <summary>Hours until the thing spoils, or the maximum if it doesn't or is frozen.</summary>
            private static int HoursLeft(Thing thing)
            {
                CompRottable rottable = thing.TryGetComp<CompRottable>();
                return rottable == null || !rottable.Active || rottable.Stage != RotStage.Fresh
                    ? int.MaxValue
                    : rottable.TicksUntilRotAtCurrentTemp / TicksPerStep;
            }

            /// <summary>Hours the thing would last without cooling: tells frozen things apart, the oldest first.</summary>
            private static int HoursLeftUncooled(Thing thing)
            {
                CompRottable rottable = thing.TryGetComp<CompRottable>();
                return rottable == null || !rottable.Active || rottable.Stage != RotStage.Fresh
                    ? int.MaxValue
                    : (int)((rottable.PropsRot.TicksToRotStart - rottable.RotProgress) / TicksPerStep);
            }

            private static void Sort(List<Thing> things, Func<Thing, float> value, Func<Thing, int> distance)
            {
                if (things.Count < 2)
                {
                    return;
                }
                // Each key is calculated once per thing: with many stacks, that is the slow part.
                List<Thing> sorted = things.OrderBy(HoursLeft).ThenBy(HoursLeftUncooled).ThenBy(value).ThenBy(distance).ToList();
                things.Clear();
                things.AddRange(sorted);
            }

            /// <summary>
            /// Adds what else is in the storages of the ingredients found so far. The game gets a
            /// copy of its list with these, so its own search isn't affected.
            /// </summary>
            [HarmonyPatch(typeof(WorkGiver_DoBill), "TryFindBestIngredientsHelper")]
            private static class WholeStorage
            {
                private static void Prefix(Predicate<Thing> thingValidator, ref Predicate<List<Thing>> foundAllIngredientsAndChoose,
                    Pawn pawn, Thing billGiver, float searchRadius)
                {
                    if (!Settings.spoilingIngredientsFirst || billGiver is Pawn)
                    {
                        return;
                    }
                    Predicate<List<Thing>> vanilla = foundAllIngredientsAndChoose;
                    var searched = new HashSet<ISlotGroup>();
                    var extra = new List<Thing>();
                    foundAllIngredientsAndChoose = found =>
                    {
                        foreach (Thing thing in found)
                        {
                            if (!thing.Spawned || thing.TryGetComp<CompRottable>() == null)
                            {
                                continue;
                            }
                            SlotGroup slots = thing.GetSlotGroup();
                            ISlotGroup storage = (ISlotGroup)slots?.StorageGroup ?? slots;
                            if (storage != null && searched.Add(storage))
                            {
                                extra.AddRange(storage.HeldThings.Where(CanUse));
                            }
                        }
                        return vanilla(extra.Count == 0 ? found : found.Union(extra).ToList());
                    };

                    bool CanUse(Thing t) => t.Spawned && t.TryGetComp<CompRottable>() != null && thingValidator(t)
                        && (t.Position - billGiver.Position).LengthHorizontalSquared < searchRadius * searchRadius
                        && !t.IsForbidden(pawn) && pawn.CanReserve(t) && pawn.CanReach(t, PathEndMode.ClosestTouch, Danger.Deadly);
                }
            }

            /// <summary>Recipes with fixed ingredients (crafting): sort first, the game skips its own sorting.</summary>
            [HarmonyPatch(typeof(WorkGiver_DoBill), "TryFindBestIngredientsInSet_NoMixHelper")]
            private static class NoMix
            {
                private static void Prefix(List<Thing> availableThings, IntVec3 rootCell, ref bool alreadySorted, Bill bill)
                {
                    if (Settings.spoilingIngredientsFirst && bill != null && !alreadySorted)
                    {
                        Sort(availableThings, _ => 0f, t => (t.PositionHeld - rootCell).LengthHorizontalSquared);
                        alreadySorted = true;
                    }
                }
            }

            /// <summary>Recipes that mix ingredients (cooking): replaces the sorting inside the method.</summary>
            [HarmonyPatch(typeof(WorkGiver_DoBill), "TryFindBestBillIngredientsInSet_AllowMix")]
            private static class AllowMix
            {
                private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
                {
                    var vanilla = new Action<List<Thing>, Func<Thing, float>, Func<Thing, int>>(GenCollection.SortBy).Method;
                    var replacement = AccessTools.Method(typeof(AllowMix), nameof(SortMixed));
                    bool found = false;
                    foreach (CodeInstruction instruction in instructions)
                    {
                        if (instruction.Calls(vanilla))
                        {
                            found = true;
                            instruction.opcode = OpCodes.Call;
                            instruction.operand = replacement;
                        }
                        yield return instruction;
                    }
                    if (!found)
                    {
                        Log.Warning("[KeitetsuTweaks] spoilingIngredientsFirst doesn't work for cooking: the sorting was not found.");
                    }
                }

                private static void SortMixed(List<Thing> things, Func<Thing, float> value, Func<Thing, int> distance)
                {
                    if (Settings.spoilingIngredientsFirst)
                    {
                        Sort(things, value, distance);
                    }
                    else
                    {
                        things.SortBy(value, distance);
                    }
                }
            }
        }

        /// <summary>
        /// Full ingredient list: where a bill only says "ingredients", it names all that can be used.
        /// </summary>
        [HarmonyPatch]
        private static class FullIngredientList
        {
            private static IEnumerable<System.Reflection.MethodBase> TargetMethods()
            {
                yield return AccessTools.Method(typeof(IngredientValueGetter_Nutrition), nameof(IngredientValueGetter.BillRequirementsDescription));
                yield return AccessTools.Method(typeof(IngredientValueGetter_Volume), nameof(IngredientValueGetter.BillRequirementsDescription));
            }

            private static void Postfix(RecipeDef r, IngredientCount ing, ref string __result)
            {
                if (!Settings.fullIngredientList)
                {
                    return;
                }
                string vague = "UsableIngredients".Translate();
                if (vague.NullOrEmpty() || ing.filter.Summary != vague)
                {
                    return;
                }
                List<string> names = ing.filter.AllowedThingDefs
                    .Where(d => r.fixedIngredientFilter.AllowedDefCount == 0 || r.fixedIngredientFilter.Allows(d))
                    .Select(d => d.label).Distinct().OrderBy(l => l).ToList();
                if (names.Count > 0)
                {
                    __result = __result.Replace(vague, names.ToCommaList());
                }
            }
        }
    }
}
