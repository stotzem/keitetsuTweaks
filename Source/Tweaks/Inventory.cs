using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.Sound;

namespace KeitetsuTweaks.Tweaks
{
    /// <summary>
    /// Items pawns carry: a button to bring one to storage, and food or medicine goes back
    /// into the inventory if its use is interrupted. Inspired by Common Sense by avilmask.
    /// </summary>
    internal static class Inventory
    {
        private static KeitetsuTweaksSettings Settings => KeitetsuTweaksMod.Settings;

        /// <summary>
        /// Unload button: in the gear tab, left of the mass of everything the pawn carries or wears.
        /// Clicking it queues the job that brings the item to storage, clicking it again cancels
        /// the job.
        /// </summary>
        [StaticConstructorOnStartup]
        [HarmonyPatch(typeof(ITab_Pawn_Gear), "DrawThingRow")]
        private static class UnloadButton
        {
            private const float RowHeight = 28f;
            private const float ButtonSize = 24f;

            /// <summary>What vanilla draws right of the button: info, drop and ingest button, and the mass.</summary>
            private const float RightOfButton = 3 * ButtonSize + 60f;

            private static readonly Texture2D Icon = ContentFinder<Texture2D>.Get("UI/Designators/Haul");
            private static readonly JobDef UnloadItem = DefDatabase<JobDef>.GetNamed("KeitetsuTweaks_UnloadItem");
            private static readonly Func<ITab_Pawn_Gear, Pawn> SelectedPawn =
                AccessTools.MethodDelegate<Func<ITab_Pawn_Gear, Pawn>>(AccessTools.PropertyGetter(typeof(ITab_Pawn_Gear), "SelPawnForGear"));
            private static readonly Func<ITab_Pawn_Gear, bool> CanControlColonist =
                AccessTools.MethodDelegate<Func<ITab_Pawn_Gear, bool>>(AccessTools.PropertyGetter(typeof(ITab_Pawn_Gear), "CanControlColonist"));

            private static void Postfix(ITab_Pawn_Gear __instance, float y, float width, Thing thing, bool inventory)
            {
                if (!Settings.unloadButton || !CanControlColonist(__instance))
                {
                    return;
                }
                Pawn pawn = SelectedPawn(__instance);
                if (!pawn.Spawned || pawn.IsQuestLodger() || !JobDriver_UnloadItem.Has(pawn, thing)
                    || (!inventory && pawn.kindDef.destroyGearOnDrop)
                    || (thing is Apparel apparel && pawn.apparel?.IsLocked(apparel) == true))
                {
                    return;
                }
                Job job = FindJob(pawn, thing);
                // y is a ref parameter that vanilla has already moved to the next row.
                var rect = new Rect(width - RightOfButton - ButtonSize, y - RowHeight, ButtonSize, ButtonSize);
                TooltipHandler.TipRegion(rect, (job == null ? "KeitetsuTweaks_UnloadItem" : "KeitetsuTweaks_UnloadItemCancel").Translate());
                if (!Widgets.ButtonImage(rect, Icon, job == null ? Color.white : Color.yellow))
                {
                    return;
                }
                SoundDefOf.Tick_High.PlayOneShotOnCamera();
                if (job != null)
                {
                    pawn.jobs.EndCurrentOrQueuedJob(job, JobCondition.InterruptForced);
                    return;
                }
                // Vanilla asks the same before dropping something that gives a mechanitor bandwidth.
                Action unload = () => Unload(pawn, thing);
                if (!ModsConfig.BiotechActive || !MechanitorUtility.TryConfirmBandwidthLossFromDroppingThing(pawn, thing, unload))
                {
                    unload();
                }
            }

            private static void Unload(Pawn pawn, Thing thing)
            {
                Job job = JobMaker.MakeJob(UnloadItem, thing);
                job.count = thing.stackCount;
                pawn.jobs.TryTakeOrderedJob(job, JobTag.Misc, requestQueueing: true);
            }

            private static Job FindJob(Pawn pawn, Thing thing)
            {
                if (pawn.CurJob?.def == UnloadItem && pawn.CurJob.targetA.Thing == thing)
                {
                    return pawn.CurJob;
                }
                foreach (QueuedJob queued in pawn.jobs.jobQueue)
                {
                    if (queued.job.def == UnloadItem && queued.job.targetA.Thing == thing)
                    {
                        return queued.job;
                    }
                }
                return null;
            }
        }

        /// <summary>
        /// Back into the inventory: when a job ends early, the thing that was taken out of the
        /// inventory for it goes back there instead of being dropped.
        /// </summary>
        private static class PutBack
        {
            /// <summary>Per pawn (thingIDNumber), the thing last taken out of the inventory (thingIDNumber).</summary>
            private static readonly Dictionary<int, int> takenFromInventory = new Dictionary<int, int>();

            [HarmonyPatch(typeof(Toils_Misc), nameof(Toils_Misc.TakeItemFromInventoryToCarrier))]
            private static class Remember
            {
                private static void Postfix(Pawn pawn, Toil __result)
                {
                    __result.initAction += () =>
                    {
                        Thing carried = pawn.carryTracker.CarriedThing;
                        if (carried != null)
                        {
                            takenFromInventory[pawn.thingIDNumber] = carried.thingIDNumber;
                        }
                    };
                }
            }

            /// <summary>Doctors take medicine out of their inventory with a toil of its own.</summary>
            [HarmonyPatch(typeof(Toils_Tend), nameof(Toils_Tend.PickupMedicine))]
            private static class RememberMedicine
            {
                private static void Postfix(TargetIndex ind, Toil __result)
                {
                    Action vanilla = __result.initAction;
                    __result.initAction = () =>
                    {
                        Pawn doctor = __result.actor;
                        Thing medicine = doctor.CurJob.GetTarget(ind).Thing;
                        bool own = doctor.carryTracker.CarriedThing == null && medicine != null
                            && doctor.inventory?.Contains(medicine) == true;
                        vanilla();
                        if (own && doctor.carryTracker.CarriedThing != null)
                        {
                            takenFromInventory[doctor.thingIDNumber] = doctor.carryTracker.CarriedThing.thingIDNumber;
                        }
                    };
                }
            }

            [HarmonyPatch(typeof(Pawn_JobTracker), "CleanupCurrentJob")]
            private static class Return
            {
                private static void Prefix(Pawn_JobTracker __instance, Pawn ___pawn, JobCondition condition, bool? carryThingAfterJobOverride)
                {
                    Job job = __instance.curJob;
                    Thing carried = ___pawn.carryTracker?.CarriedThing;
                    if (job == null || carried == null)
                    {
                        return;
                    }
                    bool taken = takenFromInventory.TryGetValue(___pawn.thingIDNumber, out int id) && id == carried.thingIDNumber;
                    // After loading a game, only the eating job still knows where the food came from.
                    taken |= __instance.curDriver is JobDriver_Ingest { EatingFromInventory: true };
                    if (!taken)
                    {
                        return;
                    }
                    takenFromInventory.Remove(___pawn.thingIDNumber);
                    // A doctor may have medicine left although the job is done.
                    bool unfinished = condition != JobCondition.Succeeded || __instance.curDriver is JobDriver_TendPatient;
                    if (Settings.putBackInInventory && unfinished && ___pawn.IsColonist
                        && !___pawn.Dead && !___pawn.Destroyed && ___pawn.inventory != null
                        && !(carryThingAfterJobOverride ?? job.def.carryThingAfterJob))
                    {
                        ___pawn.carryTracker.innerContainer.TryTransferToContainer(carried, ___pawn.inventory.innerContainer, carried.stackCount);
                    }
                }
            }
        }
    }

    /// <summary>
    /// Brings one item (target A) the pawn carries, wears or wields to storage, or drops it if
    /// there is no place for it. Clothes and weapons are taken off at the storage. The vanilla job for this only unloads what the pawn doesn't need itself.
    /// </summary>
    public class JobDriver_UnloadItem : JobDriver
    {
        private const TargetIndex ItemInd = TargetIndex.A;
        private const TargetIndex CellInd = TargetIndex.B;

        private const int UnequipTicks = 30;

        /// <summary>Whether the pawn has the thing in the inventory, wears it or wields it.</summary>
        public static bool Has(Pawn pawn, Thing thing) =>
            thing != null && (pawn.inventory?.innerContainer.Contains(thing) == true
                || (thing is Apparel worn && pawn.apparel?.Contains(worn) == true)
                || (thing is ThingWithComps weapon && pawn.equipment?.Contains(weapon) == true));

        /// <summary>How long it takes to take the item off, 0 if it is in the inventory.</summary>
        private int TakeOffTicks =>
            !Has(pawn, TargetThingA) || pawn.inventory.innerContainer.Contains(TargetThingA) ? 0
            : TargetThingA is Apparel ? Mathf.RoundToInt(TargetThingA.GetStatValue(StatDefOf.EquipDelay) * 60f)
            : UnequipTicks;

        public override bool TryMakePreToilReservations(bool errorOnFailed) => true;

        protected override IEnumerable<Toil> MakeNewToils()
        {
            yield return Toils_General.Wait(10);

            Toil findCell = ToilMaker.MakeToil("KeitetsuTweaks_FindStoreCell");
            findCell.initAction = () =>
            {
                if (!Has(pawn, TargetThingA))
                {
                    EndJobWith(JobCondition.Incompletable);
                }
                else if (StoreUtility.TryFindStoreCellNearColonyDesperate(TargetThingA, pawn, out IntVec3 cell))
                {
                    job.SetTarget(CellInd, cell);
                }
                else
                {
                    Drop();
                }
            };
            findCell.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return findCell;

            yield return Toils_Reserve.Reserve(CellInd);
            yield return Toils_Goto.GotoCell(CellInd, PathEndMode.Touch);

            int duration = 1;
            Toil takeOff = ToilMaker.MakeToil("KeitetsuTweaks_TakeOff");
            takeOff.initAction = () =>
            {
                duration = Mathf.Max(1, TakeOffTicks);
                ticksLeftThisToil = duration;
            };
            takeOff.defaultCompleteMode = ToilCompleteMode.Delay;
            takeOff.WithProgressBar(ItemInd, () => 1f - (float)ticksLeftThisToil / duration);
            yield return takeOff;

            Toil takeOut = ToilMaker.MakeToil("KeitetsuTweaks_TakeOut");
            takeOut.initAction = () =>
            {
                if (!Has(pawn, TargetThingA))
                {
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                MoveToInventory();
                int count = Mathf.Min(TargetThingA.stackCount, pawn.carryTracker.MaxStackSpaceEver(TargetThingA.def));
                if (count <= 0 || !TargetThingA.def.EverStorable(willMinifyIfPossible: false)
                    || pawn.inventory.innerContainer.TryTransferToContainer(TargetThingA, pawn.carryTracker.innerContainer, count, out Thing carried) <= 0)
                {
                    Drop();
                    return;
                }
                job.count = count;
                job.SetTarget(ItemInd, carried);
                carried.SetForbidden(false, warnOnFail: false);
            };
            takeOut.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return takeOut;

            Toil carry = Toils_Haul.CarryHauledThingToCell(CellInd);
            yield return carry;
            yield return Toils_Haul.PlaceHauledThingInCell(CellInd, carry, storageMode: true);
        }

        /// <summary>Takes the item off if the pawn wears or wields it.</summary>
        private void MoveToInventory()
        {
            if (TargetThingA is Apparel apparel && pawn.apparel?.Contains(apparel) == true)
            {
                pawn.apparel.Remove(apparel);
                pawn.inventory.innerContainer.TryAdd(apparel, canMergeWithExistingStacks: false);
            }
            else if (TargetThingA is ThingWithComps weapon && pawn.equipment?.Contains(weapon) == true)
            {
                pawn.equipment.TryTransferEquipmentToContainer(weapon, pawn.inventory.innerContainer);
            }
        }

        private void Drop()
        {
            MoveToInventory();
            pawn.inventory.innerContainer.TryDrop(TargetThingA, ThingPlaceMode.Near, TargetThingA.stackCount, out _);
            EndJobWith(JobCondition.Succeeded);
        }
    }
}
