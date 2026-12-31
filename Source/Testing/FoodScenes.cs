using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using Verse.AI;

namespace KeitetsuTweaks.Testing
{
    internal static class FoodScenes
    {
        private const string Group = "Food and drugs";

        public static readonly List<Scene> All = new List<Scene>
        {
            new Scene(Group, "spoilingMealsFirst", "", "The colonist walks past the fresh meal and eats the one that is about to spoil.", s =>
            {
                Thing fresh = s.Item("MealSimple", 14, 14);
                Thing old = s.Item("MealSimple", 16, 14, 1, 0.65f);
                Pawn pawn = s.Colonist(10, 14);
                pawn.needs.food.CurLevelPercentage = 0.22f;
                s.tweaked = () => Stage.Doing(pawn, JobDefOf.Ingest) && pawn.CurJob.targetA.Thing == old;
                s.vanilla = () => Stage.Doing(pawn, JobDefOf.Ingest) && pawn.CurJob.targetA.Thing == fresh;
            }),

            new Scene(Group, "rightAmountOfSweets", "", "The nearly full colonist takes only as much chocolate as still fits.", s =>
            {
                s.Item("Chocolate", 14, 14, 20);
                Pawn pawn = s.Colonist(10, 14);
                Stage.Schedule(pawn, TimeAssignmentDefOf.Joy);
                pawn.needs.joy.CurLevel = 0.3f;
                pawn.needs.food.CurLevelPercentage = 0.95f;
                int count = Stage.StartJoy(pawn, "EatChocolate")?.count ?? 0;
                s.Check(() => count > 0 && count * Stage.Def("Chocolate").GetStatValueAbstract(StatDefOf.Nutrition) <= 0.11f);
            }),

            new Scene(Group, "feedAnimalsHay", "", "The handler tames the muffalo with hay, not with the rice next to it.", s =>
            {
                s.Item("RawRice", 12, 14, 75);
                s.Item("Hay", 16, 14, 75);
                Pawn muffalo = PawnGenerator.GeneratePawn(PawnKindDefOf.Muffalo);
                GenSpawn.Spawn(muffalo, s.At(24, 14), s.map);
                muffalo.needs.food.CurLevelPercentage = 0.5f;
                s.map.designationManager.AddDesignation(new Designation(muffalo, DesignationDefOf.Tame));
                Pawn pawn = s.Colonist(10, 14, WorkTypeDefOf.Handling);
                bool Takes(string food) => Stage.Doing(pawn, JobDefOf.Tame) && pawn.CurJob.targetC.Thing?.def.defName == food;
                s.tweaked = () => Takes("Hay");
                s.vanilla = () => Takes("RawRice");
            }),

            new Scene(Group, "treatsForPatients", "recreation", "The visitor brings the bored patient some chocolate.", s =>
            {
                Pawn patient = BoredPatient(s);
                Pawn pawn = s.Colonist(12, 4);
                Stage.Schedule(pawn, TimeAssignmentDefOf.Joy);
                pawn.needs.joy.CurLevel = 0.3f;
                Stage.StartJoy(pawn, "VisitSickPawn");
                Visit(s, pawn);
            }),

            new Scene(Group, "treatsForPatients", "doctor", "The same when a doctor visits the patient as work.", s =>
            {
                Pawn patient = BoredPatient(s);
                Pawn pawn = s.Colonist(12, 4, WorkTypeDefOf.Doctor);
                Visit(s, pawn);
            }),

            new Scene(Group, "drugsByPotentialMood", "", "The mood is low but on its way up, so the colonist doesn't take the beer that the drug policy schedules for a mood below 50%.", s =>
            {
                s.Item("Beer", 14, 14, 5);
                Pawn pawn = s.Colonist(10, 14);
                DrugPolicy policy = Current.Game.drugPolicyDatabase.MakeNewDrugPolicy();
                DrugPolicyEntry beer = policy[Stage.Def("Beer")];
                beer.allowScheduled = true;
                beer.daysFrequency = 1f;
                beer.onlyIfMoodBelow = 0.5f;
                pawn.drugs.CurrentPolicy = policy;
                LeisureScenes.Cheer(pawn);
                pawn.needs.mood.CurLevel = 0.3f;
                s.vanilla = () => Stage.Doing(pawn, JobDefOf.Ingest);
            }) { maxTicks = 1000, atTimeout = Outcome.Tweaked },

            new Scene(Group, "anyDrugFromInventory", "", "The colonist wouldn't touch the go-juice, but the gear tab still has the button to take it.", s =>
            {
                Pawn pawn = s.Colonist(14, 14);
                pawn.story.traits.GainTrait(new Trait(TraitDefOf.DrugDesire, -1));
                Thing drug = Stage.Give(pawn, "GoJuice");
                Find.Selector.Select(pawn);
                s.Check(() => FoodUtility.WillIngestFromInventoryNow(pawn, drug));
            }),

            new Scene(Group, "randomIngredients", "", "The visitors carried these meals: each of them names ingredients.", s =>
            {
                var meals = new List<Thing>();
                Faction faction = Find.FactionManager.RandomNonHostileFaction(allowNonHumanlike: false) ?? Find.FactionManager.OfAncients;
                for (int i = 0; i < 80 && meals.Count < 6; i++)
                {
                    Pawn visitor = PawnGenerator.GeneratePawn(new PawnGenerationRequest(PawnKindDefOf.Villager, faction, forceGenerateNewPawn: true));
                    foreach (Thing meal in visitor.inventory.innerContainer.Where(t => t.def.ingestible?.IsMeal == true
                        && t.TryGetComp<CompIngredients>() != null).ToList())
                    {
                        visitor.inventory.innerContainer.Remove(meal);
                        GenSpawn.Spawn(meal, s.At(12 + 2 * meals.Count, 14), s.map);
                        meals.Add(meal);
                    }
                    visitor.Destroy();
                }
                if (meals.Count > 0)
                {
                    s.Check(() => meals.All(m => m.TryGetComp<CompIngredients>().ingredients.Count > 0));
                }
            }),
        };

        private static Pawn BoredPatient(Stage s)
        {
            s.Room(10, 10, 7, 6);
            Thing bed = s.Building("HospitalBed", 13, 13);
            ((Building_Bed)bed).Medical = true;
            Pawn patient = s.Patient(bed);
            patient.needs.joy.CurLevel = 0.05f;
            patient.needs.food.CurLevelPercentage = 0.6f;
            s.Item("Chocolate", 14, 5, 10);
            return patient;
        }

        private static void Visit(Stage s, Pawn pawn)
        {
            s.tweaked = () => Stage.Doing(pawn, JobDefOf.FeedPatient) && pawn.CurJob.targetA.Thing?.def.defName == "Chocolate";
            s.vanilla = () => Stage.Doing(pawn, JobDefOf.VisitSickPawn);
        }
    }
}
