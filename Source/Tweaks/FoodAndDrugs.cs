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
    /// What people and animals eat and which drugs they take, and what is in generated meals.
    /// Inspired by Common Sense by avilmask.
    /// </summary>
    internal static class FoodAndDrugs
    {
        private static KeitetsuTweaksSettings Settings => KeitetsuTweaksMod.Settings;

        /// <summary>Food for people, as opposed to hay and kibble.</summary>
        private static bool IsPeopleFood(ThingDef def) =>
            def.ingestible.HumanEdible && (def.ingestible.foodType & (FoodTypeFlags.Kibble | FoodTypeFlags.Plant)) == 0;

        /// <summary>
        /// The right amount of sweets: food eaten for recreation is limited to what still fits
        /// into the stomach, like a meal.
        /// </summary>
        [HarmonyPatch(typeof(JoyGiver_Ingest), "CreateIngestJob")]
        private static class RightAmountOfSweets
        {
            private static void Postfix(Thing ingestible, Pawn pawn, Job __result)
            {
                if (Settings.rightAmountOfSweets && __result != null && !ingestible.def.IsDrug
                    && ingestible.def.IsNutritionGivingIngestible && pawn.needs.food != null)
                {
                    __result.count = Mathf.Min(__result.count, FoodUtility.WillIngestStackCountOf(
                        pawn, ingestible.def, FoodUtility.NutritionForEater(pawn, ingestible)));
                }
            }
        }

        /// <summary>
        /// Spoiling meals first: the sooner a meal spoils, the more attractive it is. The bonus is
        /// small against the difference between kinds of meals. Also makes food for people less
        /// attractive for animals that are fed by hand (see <see cref="HayForAnimals"/>).
        /// </summary>
        [HarmonyPatch(typeof(FoodUtility), nameof(FoodUtility.FoodOptimality))]
        private static class Optimality
        {
            private const float MaxBonus = 20f;
            private const float BonusFromTicks = 5f * GenDate.TicksPerDay;
            private const float PeopleFoodPenalty = 100f;

            private static void Postfix(Pawn eater, Thing foodSource, ThingDef foodDef, bool takingToInventory, ref float __result)
            {
                if (Settings.spoilingMealsFirst && !takingToInventory && eater.RaceProps.Humanlike)
                {
                    CompRottable rottable = foodSource.TryGetComp<CompRottable>();
                    if (rottable != null && rottable.Active && rottable.Stage == RotStage.Fresh)
                    {
                        __result += MaxBonus * Mathf.InverseLerp(BonusFromTicks, 0f, rottable.TicksUntilRotAtCurrentTemp);
                    }
                }
                if (Settings.feedAnimalsHay && eater.IsAnimal && IsPeopleFood(foodDef))
                {
                    __result -= PeopleFoodPenalty;
                }
            }
        }

        /// <summary>
        /// Hay for animals: the game leaves out plant food, and hay with it, when it looks for food
        /// to tame or train an animal with. If it found nothing or food for people, take hay.
        /// </summary>
        [HarmonyPatch(typeof(FoodUtility), nameof(FoodUtility.BestFoodSourceOnMap))]
        private static class HayForAnimals
        {
            private static void Postfix(Pawn getter, Pawn eater, bool allowPlant, FoodPreferability maxPref,
                float? minNutrition, ref ThingDef foodDef, ref Thing __result)
            {
                if (!Settings.feedAnimalsHay || allowPlant || getter == eater || !getter.RaceProps.Humanlike
                    || !eater.IsAnimal || (__result != null && (foodDef?.ingestible == null || !IsPeopleFood(foodDef))))
                {
                    return;
                }
                Thing hay = GenClosest.ClosestThing_Global_Reachable(getter.Position, getter.Map,
                    getter.Map.listerThings.ThingsInGroup(ThingRequestGroup.HaulableEver), PathEndMode.ClosestTouch,
                    TraverseParms.For(getter), 9999f, t =>
                        t.def.ingestible != null && (t.def.ingestible.foodType & FoodTypeFlags.Plant) != 0
                        && t.def.ingestible.preferability <= maxPref && t.def.IsNutritionGivingIngestible
                        && t.IngestibleNow && !t.IsForbidden(getter) && !t.IsNotFresh() && eater.WillEat(t, getter)
                        && t.IsSociallyProper(getter)
                        && getter.CanReserve(t, 10, minNutrition.HasValue
                            ? Mathf.Min(t.stackCount, FoodUtility.StackCountForNutrition(minNutrition.Value, FoodUtility.NutritionForEater(eater, t)))
                            : 1));
                if (hay != null)
                {
                    __result = hay;
                    foodDef = hay.def;
                }
            }
        }

        /// <summary>
        /// Treats for patients: who visits a patient brings along recreational food or a drug the patient's drug policy allows for recreation, if there is any.
        /// </summary>
        private static class TreatsForPatients
        {
            /// <summary>Visits for the visitor's own recreation.</summary>
            [HarmonyPatch(typeof(JoyGiver_VisitSickPawn), nameof(JoyGiver_VisitSickPawn.TryGiveJob))]
            private static class ForRecreation
            {
                private static void Postfix(Pawn pawn, ref Job __result) => BringTreat(pawn, ref __result);
            }

            /// <summary>Visits as a doctor's work, to patients with very low recreation.</summary>
            [HarmonyPatch(typeof(WorkGiver_VisitSickPawn), nameof(WorkGiver_VisitSickPawn.JobOnThing))]
            private static class ForWork
            {
                private static void Postfix(Pawn pawn, ref Job __result) => BringTreat(pawn, ref __result);
            }

            private static List<ThingDef> treats;

            private static List<ThingDef> Treats => treats ??= DefDatabase<ThingDef>.AllDefs
                .Where(d => d.category == ThingCategory.Item && d.IsIngestible && d.ingestible.joyKind != null && d.ingestible.joy > 0f)
                .ToList();

            private static void BringTreat(Pawn pawn, ref Job __result)
            {
                if (!Settings.treatsForPatients || !(__result?.targetA.Thing is Pawn patient)
                    || !FeedPatientUtility.ShouldBeFed(patient)
                    || !pawn.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation))
                {
                    return;
                }
                var candidates = new List<Thing>();
                foreach (ThingDef def in Treats)
                {
                    if (WouldEnjoy(patient, def))
                    {
                        candidates.AddRange(pawn.Map.listerThings.ThingsOfDef(def));
                    }
                }
                Thing treat = GenClosest.ClosestThing_Global_Reachable(pawn.Position, pawn.Map, candidates,
                    PathEndMode.ClosestTouch, TraverseParms.For(pawn), 9999f, t =>
                        t.IngestibleNow && !t.IsForbidden(pawn) && !t.IsNotFresh() && pawn.CanReserve(t, 10, 1)
                        && t.IsSociallyProper(patient) && (t.def.IsDrug || patient.WillEat(t, pawn)));
                if (treat == null)
                {
                    return;
                }
                JobMaker.ReturnToPool(__result);
                __result = JobMaker.MakeJob(JobDefOf.FeedPatient, treat, patient);
                __result.count = Mathf.Min(treat.stackCount, FoodUtility.WillIngestStackCountOf(
                    patient, treat.def, FoodUtility.NutritionForEater(patient, treat)));
            }

            private static bool WouldEnjoy(Pawn patient, ThingDef def)
            {
                if (patient.needs.joy == null || patient.needs.joy.tolerances.BoredOf(def.ingestible.joyKind))
                {
                    return false;
                }
                if (!def.IsDrug)
                {
                    return patient.needs.food != null && patient.needs.food.CurLevelPercentage < 0.9f;
                }
                // No second dose while the first one still works.
                return patient.drugs?.CurrentPolicy != null && patient.drugs.CurrentPolicy[def].allowedForJoy
                    && patient.CanTakeDrug(def)
                    && def.ingestible.outcomeDoers?.OfType<IngestionOutcomeDoer_GiveHediff>()
                        .Any(o => o.hediffDef != null && patient.health.hediffSet.HasHediff(o.hediffDef)) != true;
            }
        }

        /// <summary>
        /// Drug policies look at where the mood is heading: a drug that is only to be taken below a
        /// certain mood isn't taken if the mood is already on its way back above it.
        /// </summary>
        [HarmonyPatch(typeof(Pawn_DrugPolicyTracker), nameof(Pawn_DrugPolicyTracker.AllowedToTakeScheduledNow))]
        private static class PotentialMood
        {
            private static void Postfix(Pawn_DrugPolicyTracker __instance, ThingDef thingDef, ref bool __result)
            {
                if (!__result || !Settings.drugsByPotentialMood || __instance.pawn.needs.mood == null)
                {
                    return;
                }
                float threshold = __instance.CurrentPolicy[thingDef].onlyIfMoodBelow;
                __result = threshold >= 1f || __instance.pawn.needs.mood.CurInstantLevelPercentage < threshold;
            }
        }

        /// <summary>
        /// Take any drug from the inventory: the button in the gear tab also shows for drugs the
        /// colonist wouldn't take on their own.
        /// </summary>
        [HarmonyPatch(typeof(FoodUtility), nameof(FoodUtility.WillIngestFromInventoryNow))]
        private static class AnyDrugFromInventory
        {
            private static void Postfix(Pawn pawn, Thing inv, ref bool __result)
            {
                if (!__result && Settings.anyDrugFromInventory && pawn.RaceProps.Humanlike && inv.def.IsIngestible && inv.def.IsDrug)
                {
                    __result = inv.IngestibleNow;
                }
            }
        }

        /// <summary>
        /// Random ingredients: meals that traders, raiders, visitors or quests bring get ordinary
        /// ingredients of their recipe, instead of none at all.
        /// </summary>
        private static class RandomIngredients
        {
            private static readonly Dictionary<ThingDef, List<List<ThingDef>>> choices = new Dictionary<ThingDef, List<List<ThingDef>>>();

            [HarmonyPatch(typeof(ThingSetMaker), nameof(ThingSetMaker.Generate), typeof(ThingSetMakerParams))]
            private static class InThingSets
            {
                private static void Postfix(List<Thing> __result) => AddTo(__result);
            }

            [HarmonyPatch(typeof(PawnInventoryGenerator), nameof(PawnInventoryGenerator.GenerateInventoryFor))]
            private static class InInventories
            {
                private static void Postfix(Pawn p) => AddTo(p.inventory?.innerContainer);
            }

            private static void AddTo(IEnumerable<Thing> things)
            {
                if (!Settings.randomIngredients || things == null)
                {
                    return;
                }
                foreach (Thing thing in things)
                {
                    CompIngredients comp = thing?.TryGetComp<CompIngredients>();
                    if (comp == null || comp.ingredients.Count > 0 || !thing.def.IsNutritionGivingIngestible)
                    {
                        continue;
                    }
                    List<List<ThingDef>> parts = Choices(thing.def);
                    foreach (List<ThingDef> part in parts)
                    {
                        // A recipe with a single slot (simple meals) often mixes two ingredients.
                        int count = parts.Count == 1 ? Rand.RangeInclusive(1, 2) : 1;
                        foreach (ThingDef ingredient in part.InRandomOrder().Take(count))
                        {
                            if (comp.ingredients.Count < CompIngredients.MaxNumIngredients)
                            {
                                comp.RegisterIngredient(ingredient);
                            }
                        }
                    }
                }
            }

            /// <summary>The ordinary ingredients for each slot of the meal's recipe; for nutrient paste, any raw food.</summary>
            private static List<List<ThingDef>> Choices(ThingDef meal)
            {
                if (choices.TryGetValue(meal, out List<List<ThingDef>> result))
                {
                    return result;
                }
                RecipeDef recipe = DefDatabase<RecipeDef>.AllDefs
                    .FirstOrDefault(r => r.products?.Any(p => p.thingDef == meal) == true && r.ingredients?.Count > 0);
                IEnumerable<IEnumerable<ThingDef>> slots = recipe != null
                    ? recipe.ingredients.Select(i => i.filter.AllowedThingDefs.Where(d =>
                        i.IsFixedIngredient || recipe.fixedIngredientFilter.Allows(d)))
                    : meal == ThingDefOf.MealNutrientPaste
                        ? new[] { ThingCategoryDef.Named("FoodRaw").DescendantThingDefs }
                        : Enumerable.Empty<IEnumerable<ThingDef>>();
                result = slots.Select(s => s.Where(IsOrdinary).Distinct().ToList()).Where(s => s.Count > 0).ToList();
                choices[meal] = result;
                return result;
            }

            /// <summary>No human or insect meat, fungus or anything else somebody could object to.</summary>
            private static bool IsOrdinary(ThingDef def) =>
                def.IsNutritionGivingIngestible && !def.IsCorpse && !def.IsDrug && !def.IsFungus
                && def.ingestible.HumanEdible && def.ingestible.specialThoughtAsIngredient == null
                && (def.ingredient == null || def.ingredient.mergeCompatibilityTags.NullOrEmpty())
                && (def.ingestible.sourceDef?.ingredient == null || def.ingestible.sourceDef.ingredient.mergeCompatibilityTags.NullOrEmpty());
        }
    }
}
