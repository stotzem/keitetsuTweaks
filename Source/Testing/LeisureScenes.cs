using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace KeitetsuTweaks.Testing
{
    internal static class LeisureScenes
    {
        private const string Group = "Leisure";

        /// <summary>A strong good memory, so the mood is on its way up.</summary>
        public static void Cheer(Pawn pawn) =>
            pawn.needs.mood.thoughts.memories.TryGainMemory(DefDatabase<ThoughtDef>.GetNamed("Catharsis"));

        public static readonly List<Scene> All = new List<Scene>
        {
            new Scene(Group, "socialRelaxEconomy", "", "The colonist sits a while with a beer and drinks up as soon as that fills the rest of the recreation need.", s =>
            {
                CleaningScenes.DiningRoom(s);
                Thing beer = s.Item("Beer", 14, 11);
                Pawn pawn = s.Colonist(12, 11);
                Stage.Schedule(pawn, TimeAssignmentDefOf.Joy);
                pawn.needs.joy.CurLevel = 0.75f;
                Stage.StartJoy(pawn, "SocialRelax");
                float before = 0f;
                s.everyTick = () =>
                {
                    if (!beer.Destroyed)
                    {
                        before = pawn.needs.joy.CurLevel;
                    }
                };
                s.tweaked = () => beer.Destroyed && before < 0.95f;
                s.vanilla = () => before >= 0.97f;
            }) { maxTicks = 8000 },

            new Scene(Group, "meditationEconomy", "", "The colonist stops meditating once there is no more recreation to gain, instead of sitting on.", s =>
            {
                s.Building("MeditationSpot", 14, 14);
                Pawn pawn = s.Colonist(12, 12);
                Stage.Schedule(pawn, TimeAssignmentDefOf.Anything);
                pawn.needs.joy.CurLevel = 0.97f;
                Job job = MeditationUtility.GetMeditationJob(pawn, forJoy: false);
                pawn.jobs.StartJob(job, JobCondition.InterruptForced);
                s.tweaked = () => pawn.CurJob != job;
            }) { maxTicks = 3500, atTimeout = Outcome.Vanilla },

            new Scene(Group, "outdoorRecreation", "", "The colonist needs to get out: always the horseshoes in the yard (or a walk), never the chess table in the house.", s =>
            {
                s.Room(10, 10, 7, 6);
                s.Building("ChessTable", 13, 13);
                s.Building("DiningChair", 13, 12);
                s.Building("HorseshoesPin", 30, 14);
                Pawn pawn = s.Colonist(13, 11);
                pawn.needs.outdoors.CurLevel = 0.2f;
                pawn.needs.joy.CurLevel = 0.3f;
                // The choice is random, so ask often.
                var giver = new JobGiver_GetJoy();
                giver.ResolveReferences();
                var tryGiveJob = AccessTools.Method(typeof(JobGiver_GetJoy), "TryGiveJob");
                bool inside = false;
                for (int i = 0; i < 60; i++)
                {
                    var job = (Job)tryGiveJob.Invoke(giver, new object[] { pawn });
                    LocalTargetInfo target = job == null ? LocalTargetInfo.Invalid : job.targetB.IsValid ? job.targetB : job.targetA;
                    inside |= target.IsValid && target.Cell.Roofed(s.map);
                }
                Stage.Schedule(pawn, TimeAssignmentDefOf.Joy);
                s.Check(() => !inside);
            }),

            new Scene(Group, "otherNeedsDuringRecreation", "", "It is time for recreation, but the colonist just had enough: at 88% it's back to research, not back to the fun.", s =>
            {
                Find.ResearchManager.SetCurrentProject(DefDatabase<ResearchProjectDef>.AllDefs.First(p => p.CanStartNow));
                s.Building("SimpleResearchBench", 24, 14);
                s.Building("HorseshoesPin", 14, 14);
                Pawn pawn = s.Colonist(18, 10, WorkTypeDefOf.Research);
                Stage.Schedule(pawn, TimeAssignmentDefOf.Joy);
                pawn.needs.joy.CurLevel = 1f;
                s.everyTick = () =>
                {
                    if (s.ticks == 120)
                    {
                        pawn.needs.joy.CurLevel = 0.88f;
                        pawn.jobs.EndCurrentJob(JobCondition.InterruptForced);
                    }
                };
                s.tweaked = () => s.ticks > 130 && Stage.Doing(pawn, JobDefOf.Research);
                s.vanilla = () => s.ticks > 130 && pawn.CurJobDef?.joyKind != null;
            }),

            new Scene(Group, "moodRecoversAsleep", "", "The sleeping colonist's mood slowly rises.", s =>
            {
                s.Room(10, 10, 5, 5);
                s.Building("Bed", 12, 12);
                Pawn pawn = s.Colonist(12, 10);
                Stage.Schedule(pawn, TimeAssignmentDefOf.Sleep);
                pawn.needs.rest.CurLevel = 0.2f;
                Cheer(pawn);
                pawn.needs.mood.CurLevel = 0.1f;
                float start = -1f;
                int asleepAt = 0;
                s.everyTick = () =>
                {
                    if (start < 0f && !pawn.Awake())
                    {
                        start = pawn.needs.mood.CurLevel;
                        asleepAt = s.ticks;
                    }
                };
                s.tweaked = () => start >= 0f && s.ticks > asleepAt + 2000 && pawn.needs.mood.CurLevel > start + 0.01f;
                s.vanilla = () => start >= 0f && s.ticks > asleepAt + 2000 && pawn.needs.mood.CurLevel <= start + 0.01f;
            }),

            new Scene(Group, "wanderSheltered", "", "It rains: the idle colonists stay under the roof.", s =>
            {
                s.SetWeather(DefDatabase<WeatherDef>.GetNamed("Rain"));
                s.Room(20, 12, 8, 6);
                var pawns = new List<Pawn> { s.Colonist(22, 14), s.Colonist(24, 14), s.Colonist(26, 14) };
                s.vanilla = () => pawns.Any(p => p.CurJobDef == JobDefOf.GotoWander && !p.CurJob.targetA.Cell.Roofed(s.map));
            }) { maxTicks = 4000, atTimeout = Outcome.Tweaked },

            new Scene(Group, "wanderPolitely", "", "The idle colonist never strolls into the bedroom of the sleeping one.", s =>
            {
                CellRect bedroom = s.Room(20, 12, 5, 5);
                var bed = (Building_Bed)s.Building("Bed", 22, 14);
                Pawn owner = s.Colonist(22, 12);
                owner.ownership.ClaimBedIfNonMedical(bed);
                Stage.Schedule(owner, TimeAssignmentDefOf.Sleep);
                owner.needs.rest.CurLevel = 0.1f;
                Pawn guest = s.Colonist(22, 8);
                var canWander = AccessTools.Method(typeof(RCellFinder), "CanWanderToCell");
                object[] arguments = canWander.GetParameters().Select(p => p.HasDefaultValue ? p.DefaultValue : null).ToArray();
                Danger danger = Danger.Deadly;
                bool May(IntVec3 cell)
                {
                    for (int i = 0; i < arguments.Length; i++)
                    {
                        switch (canWander.GetParameters()[i].Name)
                        {
                            case "c": arguments[i] = cell; break;
                            case "pawn": arguments[i] = guest; break;
                            case "root": arguments[i] = guest.Position; break;
                            case "maxDanger": arguments[i] = danger; break;
                        }
                    }
                    return (bool)canWander.Invoke(null, arguments);
                }
                s.map.regionAndRoomUpdater.TryRebuildDirtyRegionsAndRooms();
                bool allowed = bedroom.Cells.Any(May);
                s.Check(() => !allowed);
            }),

            new Scene(Group, "fridgeRooms", "", "Hover over the room or open the room stats: it is called a fridge.", s =>
            {
                CellRect room = s.Room(10, 10, 6, 6);
                s.Building("Shelf", 12, 12);
                Thing cooler = s.Building("Cooler", 13, 16);
                s.map.roofGrid.SetRoof(cooler.Position + IntVec3.North, null);
                cooler.TryGetComp<CompTempControl>().TargetTemperature = -5f;
                s.Power(18, 16);
                s.map.regionAndRoomUpdater.TryRebuildDirtyRegionsAndRooms();
                s.Check(() => room.CenterCell.GetRoom(s.map).Role.defName == "KeitetsuTweaks_Fridge");
            }),

            new Scene(Group, "endlessRecreation", "", "The idle colonist keeps having fun; the recreation need settles just below 88% and never gets full.", s =>
            {
                s.Building("HorseshoesPin", 14, 14);
                s.Building("ChessTable", 22, 14);
                s.Building("DiningChair", 22, 13);
                Pawn pawn = s.Colonist(18, 12);
                Stage.Schedule(pawn, TimeAssignmentDefOf.Anything);
                pawn.needs.joy.CurLevel = 0.95f;
                s.tweaked = () => s.ticks >= 2500 && pawn.needs.joy.CurLevel < 0.9f;
                s.vanilla = () => s.ticks >= 2500 && pawn.needs.joy.CurLevel >= 0.9f;
            }),
        };
    }
}
