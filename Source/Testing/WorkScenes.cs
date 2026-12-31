using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using Verse.AI;

namespace KeitetsuTweaks.Testing
{
    internal static class WorkScenes
    {
        private const string Group = "Work and hauling";

        private static WorkTypeDef Cooking => DefDatabase<WorkTypeDef>.GetNamed("Cooking");
        private static string Meat => PawnKindDefOf.Muffalo.race.race.meatDef.defName;

        public static readonly List<Scene> All = new List<Scene>
        {
            new Scene(Group, "gatherIngredients", "", "The cook takes meat and rice into the inventory in one trip, then walks to the stove.", s =>
            {
                FineMeal(s, out Pawn pawn);
                // Both at once: the last one goes from the inventory into the hands right away.
                s.tweaked = () => Has(pawn, "RawRice") && Has(pawn, Meat);
                s.vanilla = () => s.Any("MealFine");
            }),

            new Scene(Group, "gatherRespectCapacity", "", "The cook's inventory is already full of steel, so the ingredients are carried one by one.", s =>
            {
                FineMeal(s, out Pawn pawn);
                Stage.Give(pawn, "Steel", 75);
                Stage.Give(pawn, "Steel", 75);
                s.tweaked = () => s.Any("MealFine");
                s.vanilla = () => Carries(pawn, "RawRice");
            }) { always = new[] { "gatherIngredients" } },

            new Scene(Group, "haulIngredientsFirst", "", "The rice lies outside: the cook first hauls the whole stack to the stockpile next to it, then cooks.", s =>
            {
                s.Room(40, 10, 9, 6);
                Thing stove = s.Building("FueledStove", 44, 14);
                s.Bill(stove, "CookMealSimple");
                Thing rice = s.Item("RawRice", 10, 8, 75);
                s.Stockpile(14, 6, 3, 3, "RawRice");
                Pawn pawn = s.Colonist(8, 6, Cooking);
                s.tweaked = () => Stage.Doing(pawn, JobDefOf.HaulToCell);
                s.vanilla = () => Stage.Doing(pawn, JobDefOf.DoBill);
            }),

            new Scene(Group, "sensibleDetours", "", "The rice lies to the left, steel to haul on the way to the stove on the right. The cook goes straight to the rice instead of hauling the steel first.", s =>
            {
                s.Building("FueledStove", 64, 20);
                s.Bill(s.At(64, 20).GetEdifice(s.map), "CookMealSimple");
                s.Item("RawRice", 8, 18, 75);
                s.Item("Steel", 36, 18, 10);
                s.Stockpile(46, 17, 3, 3, "Steel");
                Pawn pawn = s.Colonist(24, 18, Cooking);
                s.tweaked = () => Stage.Doing(pawn, JobDefOf.DoBill);
                s.vanilla = () => Stage.Doing(pawn, JobDefOf.HaulToCell);
            }),

            new Scene(Group, "spoilingIngredientsFirst", "", "The cook takes the rice in the far corner of the storeroom, which is about to spoil, not the fresh rice in front.", s =>
            {
                s.Room(10, 10, 14, 6);
                Thing stove = s.Building("FueledStove", 12, 14);
                s.Bill(stove, "CookMealSimple");
                s.Stockpile(16, 10, 8, 6, "RawRice");
                Thing fresh = s.Item("RawRice", 16, 13, 75);
                Thing old = s.Item("RawRice", 23, 10, 75, 0.95f);
                Pawn pawn = s.Colonist(17, 4, Cooking);
                s.tweaked = () => old.Destroyed || old.stackCount < 75;
                s.vanilla = () => fresh.Destroyed || fresh.stackCount < 75;
            }),

            new Scene(Group, "fullIngredientList", "", "Open the details of the bill at the stove: the ingredients are listed by name.", s =>
            {
                // Most cooking recipes name a category; only the vague ones say just "ingredients".
                string vague = "UsableIngredients".Translate();
                RecipeDef recipe = DefDatabase<RecipeDef>.AllDefs.First(r => r.AllRecipeUsers.Any(b => b.IsWorkTable)
                    && r.ingredients.Any(i => i.filter.Summary == vague));
                Thing bench = s.Place(recipe.AllRecipeUsers.First(b => b.IsWorkTable), s.At(14, 14), Rot4.North);
                s.Bill(bench, recipe.defName);
                Find.Selector.Select(bench);
                IngredientCount ingredient = recipe.ingredients.First(i => i.filter.Summary == vague);
                s.Check(() => !recipe.IngredientValueGetter.BillRequirementsDescription(recipe, ingredient).TrimEnd(')').EndsWith(vague));
            }),

            new Scene(Group, "unloadButton", "", "Select the colonist, open the gear tab and click the new button next to the beer, the duster and the rifle. The items go to the stockpile, clothes and weapon come off only there. A second click cancels.", s =>
            {
                s.Room(10, 10, 6, 6);
                Zone_Stockpile zone = s.Stockpile(10, 10, 6, 6, "Beer", "Apparel_Duster", "Gun_BoltActionRifle");
                Pawn pawn = s.Colonist(12, 4);
                Thing beer = Stage.Give(pawn, "Beer", 5);
                var duster = (Apparel)Stage.Make(Stage.Def("Apparel_Duster"));
                pawn.apparel.Wear(duster);
                var rifle = (ThingWithComps)Stage.Make(Stage.Def("Gun_BoltActionRifle"));
                pawn.equipment.AddEquipment(rifle);
                Find.Selector.Select(pawn);
                if (TestMap.IsUnattended)
                {
                    // Nobody is there to click, so queue what the button queues.
                    foreach (Thing thing in new[] { beer, duster, rifle })
                    {
                        Job job = JobMaker.MakeJob(DefDatabase<JobDef>.GetNamed("KeitetsuTweaks_UnloadItem"), thing);
                        job.count = thing.stackCount;
                        pawn.jobs.TryTakeOrderedJob(job, JobTag.Misc, requestQueueing: true);
                    }
                }
                s.tweaked = () => new[] { "Beer", "Apparel_Duster", "Gun_BoltActionRifle" }.All(d =>
                    s.map.listerThings.ThingsOfDef(Stage.Def(d)).Any(t => t.GetSlotGroup()?.parent == zone));
            }) { maxTicks = 20000, onOnly = true },

            new Scene(Group, "putBackInInventory", "food", "The colonist eats a meal from the inventory and is interrupted. The meal goes back into the inventory instead of onto the floor.", s =>
            {
                Pawn pawn = s.Colonist(14, 14);
                Stage.Give(pawn, "MealSimple");
                pawn.needs.food.CurLevelPercentage = 0.22f;
                bool interrupted = false;
                s.everyTick = () =>
                {
                    if (!interrupted && Stage.Doing(pawn, JobDefOf.Ingest) && pawn.carryTracker.CarriedThing != null && s.ticks > 60)
                    {
                        interrupted = true;
                        pawn.needs.food.CurLevelPercentage = 0.9f;
                        pawn.jobs.EndCurrentJob(JobCondition.InterruptForced);
                    }
                };
                s.tweaked = () => interrupted && Carries(pawn, "MealSimple");
                s.vanilla = () => interrupted && s.Any("MealSimple") && pawn.carryTracker.CarriedThing == null;
            }),

            new Scene(Group, "putBackInInventory", "medicine", "The doctor carries medicine. The doctor is drafted at the bedside, and the medicine goes back into the inventory instead of onto the floor.", s =>
            {
                s.Room(10, 10, 7, 6);
                Thing bed = s.Building("HospitalBed", 13, 13);
                ((Building_Bed)bed).Medical = true;
                Pawn patient = s.Patient(bed);
                Hediff cut = HediffMaker.MakeHediff(HediffDefOf.Cut, patient, patient.RaceProps.body.corePart);
                cut.Severity = 6f;
                patient.health.AddHediff(cut, patient.RaceProps.body.corePart);
                patient.health.AddHediff(HediffDefOf.Cut, patient.RaceProps.body.corePart).Severity = 5f;
                patient.health.AddHediff(HediffDef.Named("Burn"), patient.RaceProps.body.corePart).Severity = 5f;
                Pawn pawn = s.Colonist(12, 4, WorkTypeDefOf.Doctor);
                Stage.Give(pawn, "MedicineIndustrial", 3);
                bool interrupted = false;
                s.everyTick = () =>
                {
                    if (!interrupted && Stage.Doing(pawn, JobDefOf.TendPatient) && pawn.carryTracker.CarriedThing != null
                        && pawn.Position.AdjacentTo8WayOrInside(patient.Position))
                    {
                        interrupted = true;
                        pawn.drafter.Drafted = true;
                    }
                };
                s.tweaked = () => interrupted && pawn.carryTracker.CarriedThing == null && !s.Any("MedicineIndustrial");
                s.vanilla = () => interrupted && s.Any("MedicineIndustrial");
            }),
        };

        private static bool Carries(Pawn pawn, string defName) =>
            pawn.inventory.innerContainer.Any(t => t.def.defName == defName);

        private static bool Has(Pawn pawn, string defName) =>
            Carries(pawn, defName) || pawn.carryTracker.CarriedThing?.def.defName == defName;

        private static void FineMeal(Stage s, out Pawn pawn)
        {
            s.Room(30, 10, 9, 6);
            Thing stove = s.Building("FueledStove", 34, 14);
            s.Bill(stove, "CookMealFine");
            s.Item("RawRice", 12, 8, 50);
            s.Item(Meat, 12, 14, 50);
            pawn = s.Colonist(8, 6, Cooking);
        }
    }
}
