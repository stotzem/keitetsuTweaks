using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using Verse.AI;
using KeitetsuTweaks.Tweaks;
using HarmonyLib;

namespace KeitetsuTweaks.Testing
{
    internal static class CleaningScenes
    {
        private const string Group = "Cleaning";

        private static WorkTypeDef Cooking => DefDatabase<WorkTypeDef>.GetNamed("Cooking");

        private static int Left(List<Filth> dirt) => dirt.Count(d => d.Spawned);

        public static readonly List<Scene> All = new List<Scene>
        {
            new Scene(Group, "cleanBeforeWork", "research", "The colonist cleans the laboratory before sitting down at the bench.", s =>
            {
                Find.ResearchManager.SetCurrentProject(DefDatabase<ResearchProjectDef>.AllDefs.First(p => p.CanStartNow));
                CellRect room = s.Room(10, 10, 9, 7);
                s.Building("SimpleResearchBench", 14, 14);
                List<Filth> dirt = s.Dirt(room);
                Pawn pawn = s.Colonist(14, 4, WorkTypeDefOf.Research, WorkTypeDefOf.Cleaning);
                s.tweaked = () => Left(dirt) == 0 && Stage.Doing(pawn, JobDefOf.Research);
                s.vanilla = () => Left(dirt) > 0 && Stage.Doing(pawn, JobDefOf.Research) && pawn.Position.GetRoom(s.map) == room.CenterCell.GetRoom(s.map);
            }),

            new Scene(Group, "cleanBeforeWork", "prison", "The warden brings the prisoner a meal and cleans the cell right afterwards.", s =>
            {
                CellRect room = s.Room(10, 10, 6, 6);
                s.PrisonBed(11, 13);
                List<Filth> dirt = s.Dirt(room);
                Pawn prisoner = s.Prisoner(14, 12);
                prisoner.needs.food.CurLevelPercentage = 0.22f;
                s.Item("MealSimple", 13, 4);
                Pawn pawn = s.Colonist(12, 4, WorkTypeDefOf.Warden, WorkTypeDefOf.Cleaning);
                bool delivered = false;
                s.everyTick = () => delivered |= Stage.Doing(pawn, JobDefOf.DeliverFood);
                s.tweaked = () => delivered && Stage.CleansOnTheSide(pawn) && Left(dirt) < 6;
                s.vanilla = () => delivered && !Stage.Doing(pawn, JobDefOf.DeliverFood) && pawn.CurJob != null && !Stage.CleansOnTheSide(pawn);
            }),

            new Scene(Group, "cleanBeforeEating", "meal", "The colonist fetches the meal, cleans the dining room with it in hand and only then sits down.", s =>
            {
                CellRect room = DiningRoom(s);
                List<Filth> dirt = s.Dirt(room);
                s.Item("MealSimple", 14, 5);
                Pawn pawn = s.Colonist(10, 4, WorkTypeDefOf.Cleaning);
                Hungry(s, pawn, dirt);
            }),

            new Scene(Group, "cleanBeforeEating", "dispenser", "The same with a meal from the nutrient paste dispenser.", s =>
            {
                CellRect room = DiningRoom(s);
                s.Building("NutrientPasteDispenser", 25, 14);
                Thing hopper = s.Building("Hopper", 25, 12);
                GenSpawn.Spawn(Stage.Make(Stage.Def("RawRice"), 75), hopper.Position, s.map);
                s.Power(29, 15);
                List<Filth> dirt = s.Dirt(room);
                Pawn pawn = s.Colonist(10, 4, WorkTypeDefOf.Cleaning);
                Hungry(s, pawn, dirt);
            }),

            new Scene(Group, "cleanBeforeEating", "socializing", "The colonist fetches a beer, cleans around the table and then sits down to relax.", s =>
            {
                CellRect room = DiningRoom(s);
                List<Filth> dirt = s.Dirt(room);
                s.Item("Beer", 14, 5, 5);
                Pawn pawn = s.Colonist(10, 4, WorkTypeDefOf.Cleaning);
                Stage.Schedule(pawn, TimeAssignmentDefOf.Joy);
                pawn.needs.joy.CurLevel = 0.3f;
                Stage.StartJoy(pawn, "SocialRelax");
                s.tweaked = () => Left(dirt) == 0 && pawn.CurJobDef?.defName == "SocialRelax";
                s.vanilla = () => Left(dirt) > 0 && pawn.needs.joy.CurLevel > 0.32f;
            }),

            new Scene(Group, "cleanWhileCrafting", "", "The cook fetches the ingredients, cleans the kitchen and then starts cooking.", s =>
            {
                List<Filth> dirt = Kitchen(s, out _, out Pawn pawn);
                s.tweaked = () => Left(dirt) == 0 && Stage.Doing(pawn, JobDefOf.DoBill);
                s.vanilla = () => Left(dirt) > 0 && s.Any("MealSimple");
            }),

            new Scene(Group, "cleanPerBench", "", "The cleaning switch of this stove is off, so the cook leaves the dirt alone until the meal is done.", s =>
            {
                List<Filth> dirt = Kitchen(s, out Thing stove, out _);
                AccessTools.Field(typeof(CompCleanAround), "clean").SetValue(stove.TryGetComp<CompCleanAround>(), false);
                s.tweaked = () => Left(dirt) == 6 && s.Any("MealSimple");
                s.vanilla = () => Left(dirt) < 6;
            }) { always = new[] { "cleanWhileCrafting" } },

            new Scene(Group, "cleanAfterTending", "", "The doctor tends the patient and then cleans around the bed.", s =>
            {
                CellRect room = s.Room(10, 10, 7, 6);
                Thing bed = s.Building("HospitalBed", 13, 13);
                ((Building_Bed)bed).Medical = true;
                Pawn patient = s.Patient(bed);
                Hediff cut = HediffMaker.MakeHediff(HediffDefOf.Cut, patient, patient.RaceProps.body.corePart);
                cut.Severity = 6f;
                patient.health.AddHediff(cut, patient.RaceProps.body.corePart);
                s.Item("MedicineIndustrial", 14, 5, 5);
                List<Filth> dirt = s.Dirt(room);
                Pawn pawn = s.Colonist(12, 4, WorkTypeDefOf.Doctor, WorkTypeDefOf.Cleaning);
                bool tended = false;
                s.everyTick = () => tended |= Stage.Doing(pawn, JobDefOf.TendPatient);
                s.tweaked = () => tended && Stage.CleansOnTheSide(pawn) && Left(dirt) < 6;
                s.vanilla = () => tended && !Stage.Doing(pawn, JobDefOf.TendPatient) && pawn.CurJob != null && !Stage.CleansOnTheSide(pawn);
            }),

            new Scene(Group, "skipSnowClearing", "", "It snows and the yard is marked for clearing, but nobody clears it.", s =>
            {
                s.outdoorTemperature = -5f;
                s.SetWeather(DefDatabase<WeatherDef>.GetNamed("SnowGentle"));
                foreach (IntVec3 cell in new CellRect(s.At(10, 10).x, s.At(10, 10).z, 8, 8))
                {
                    s.map.snowGrid.SetDepth(cell, 0.8f);
                    s.map.areaManager.SnowOrSandClear[cell] = true;
                }
                Pawn pawn = s.Colonist(8, 8, WorkTypeDefOf.Cleaning);
                s.vanilla = () => Stage.Doing(pawn, JobDefOf.ClearSnow);
            }) { maxTicks = 1500, atTimeout = Outcome.Tweaked },
        };

        public static CellRect DiningRoom(Stage s)
        {
            CellRect room = s.Room(10, 10, 8, 7);
            s.Building("Table2x2c", 13, 13);
            s.Building("DiningChair", 13, 12, Rot4.North);
            s.Building("DiningChair", 14, 12, Rot4.North);
            return room;
        }

        private static void Hungry(Stage s, Pawn pawn, List<Filth> dirt)
        {
            pawn.needs.food.CurLevelPercentage = 0.22f;
            s.tweaked = () => Left(dirt) == 0 && Stage.Doing(pawn, JobDefOf.Ingest) && pawn.carryTracker.CarriedThing != null;
            s.vanilla = () => Left(dirt) > 0 && pawn.needs.food.CurLevelPercentage > 0.4f;
        }

        private static List<Filth> Kitchen(Stage s, out Thing stove, out Pawn pawn)
        {
            CellRect room = s.Room(10, 10, 9, 6);
            stove = s.Building("FueledStove", 14, 14);
            s.Bill(stove, "CookMealSimple");
            s.Item("RawRice", 13, 5, 75);
            List<Filth> dirt = s.Dirt(room);
            pawn = s.Colonist(10, 4, Cooking, WorkTypeDefOf.Cleaning);
            return dirt;
        }
    }
}
