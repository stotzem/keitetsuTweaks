using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using KeitetsuTweaks.Tweaks;
using RimWorld;
using Verse;
using Verse.AI;

namespace KeitetsuTweaks.Testing
{
    /// <summary>The older tweaks that take effect without a restart.</summary>
    internal static class OtherScenes
    {
        public static readonly List<Scene> All = new List<Scene>
        {
            new Scene("Items and food", "tableSearchRadius", "", "The table is 59 cells away; the colonist walks there with the meal.", s =>
            {
                s.Building("Table2x2c", 62, 14);
                s.Building("DiningChair", 62, 13);
                s.Item("MealSimple", 5, 14);
                Pawn pawn = s.Colonist(3, 14);
                pawn.needs.food.CurLevelPercentage = 0.22f;
                bool sat = false;
                s.everyTick = () => sat |= pawn.Position == s.At(62, 13);
                s.tweaked = () => sat && pawn.needs.food.CurLevelPercentage > 0.4f;
                s.vanilla = () => !sat && pawn.needs.food.CurLevelPercentage > 0.4f;
            }),

            new Scene("Buildings", "fullDeconstructReturn", "", "Deconstructing the steel wall returns all 5 steel.", s =>
            {
                Thing wall = s.Building("Wall", 14, 14, null, "Steel");
                s.map.designationManager.AddDesignation(new Designation(wall, DesignationDefOf.Deconstruct));
                s.Colonist(10, 14, WorkTypeDefOf.Construction);
                int Steel() => s.map.listerThings.ThingsOfDef(ThingDefOf.Steel).Sum(t => t.stackCount);
                s.tweaked = () => wall.Destroyed && Steel() >= 5;
                s.vanilla = () => wall.Destroyed && Steel() < 5;
            }),

            new Scene("Buildings", "noBreakdowns", "", "Years of wear in seconds: the electric stove doesn't break down.", s =>
            {
                s.Power(18, 14);
                CompBreakdownable comp = s.Building("ElectricStove", 14, 14).TryGetComp<CompBreakdownable>();
                s.everyTick = () =>
                {
                    for (int i = 0; i < 500 && s.ticks > 60 && !comp.BrokenDown; i++)
                    {
                        comp.CheckForBreakdown();
                    }
                };
                s.vanilla = () => comp.BrokenDown;
            }) { maxTicks = 400, atTimeout = Outcome.Tweaked },

            new Scene("Rooms and filth", "roomStatThresholds", "", "With the factor at 50%, the room gets a better impressiveness than it deserves.", s =>
            {
                s.Room(10, 10, 6, 6);
                s.Building("Bed", 12, 12);
                float highest = RoomStatDefOf.Impressiveness.scoreStages.Max(stage => stage.minScore);
                s.Check(() => highest < 150f);
            }) { value = 0.5f },

            new Scene("Colonists", "dontGenerateRelations", "", "None of these people is related to another.", s =>
            {
                var pawns = new List<Pawn>();
                for (int i = 0; i < 40; i++)
                {
                    Pawn pawn = PawnGenerator.GeneratePawn(new PawnGenerationRequest(PawnKindDefOf.Colonist, Faction.OfPlayer,
                        forceGenerateNewPawn: true, colonistRelationChanceFactor: 50f));
                    GenSpawn.Spawn(pawn, s.At(10 + 2 * (i % 10), 10 + 2 * (i / 10)), s.map);
                    pawns.Add(pawn);
                }
                bool related = pawns.Any(p => p.relations.DirectRelations.Count > 0);
                s.Check(() => !related);
            }),

            new Scene("Colonists", "lowerPrisonerExpectations", "", "The colony is rich, but the prisoner's expectations are low.", s =>
            {
                s.Room(10, 10, 6, 6);
                s.PrisonBed(11, 13);
                Pawn prisoner = s.Prisoner(14, 12);
                for (int i = 0; i < 60; i++)
                {
                    s.Item("Gold", 25 + i % 10, 10 + i / 10, 500);
                }
                s.map.wealthWatcher.ForceRecount();
                Find.Selector.Select(prisoner);
                s.Check(() => ExpectationsUtility.CurrentExpectationFor(prisoner).order <= ExpectationDefOf.Low.order);
            }),

            new Scene("Colonists", "considerateRomance", "", "The two on the left are a happy couple. The third one likes her, but doesn't make a pass at her.", s =>
            {
                Pawn man = s.Person(12, 14, Gender.Male);
                Pawn woman = s.Person(13, 14, Gender.Female);
                Pawn third = s.Person(16, 14, Gender.Male);
                man.relations.AddDirectRelation(PawnRelationDefOf.Lover, woman);
                Befriend(man, woman);
                Befriend(third, woman);
                InteractionWorker worker = InteractionDefOf.RomanceAttempt.Worker;
                s.Check(() => worker.RandomSelectionWeight(third, woman) <= 0f);
            }),

            new Scene("Colonists", "orientationMatters", "", "The two are lovers, but both are attracted to women: he would turn down a proposal.", s =>
            {
                Pawn one = s.Person(12, 14, Gender.Male);
                Pawn other = s.Person(13, 14, Gender.Male);
                one.relations.AddDirectRelation(PawnRelationDefOf.Lover, other);
                Befriend(one, other);
                s.Check(() => InteractionWorker_MarriageProposal.AcceptanceChance(one, other) <= 0f);
            }),

            new Scene("Ideology", "properSuppression", "", "The slave is well suppressed and can't take part in a rebellion.", s =>
            {
                Pawn slave = s.Colonist(14, 14);
                s.Colonist(10, 14);
                slave.guest.SetGuestStatus(Faction.OfPlayer, GuestStatus.Slave);
                slave.needs.AddOrRemoveNeedsAsAppropriate();
                slave.needs.TryGetNeed<Need_Suppression>().CurLevelPercentage = 0.9f;
                s.Check(() => !SlaveRebellionUtility.CanParticipateInSlaveRebellion(slave));
            }),

            new Scene("Ideology", "youLookFine", "", "The colonist would like a new hairstyle, but doesn't go to the styling station.", s =>
            {
                s.Building("StylingStation", 14, 14);
                Pawn pawn = s.Colonist(10, 10);
                Stage.Schedule(pawn, TimeAssignmentDefOf.Anything);
                pawn.style.RequestLookChange();
                pawn.style.nextStyleChangeAttemptTick = 0;
                s.vanilla = () => pawn.CurJobDef == JobDefOf.UseStylingStationAutomatic;
            }) { maxTicks = 2500, atTimeout = Outcome.Tweaked },

            new Scene("Storyteller", "infestationBlockingFloors", "", "A cave with a concrete floor: infestations don't start here. (Debug action \"Infestation\" to try it.)", s =>
            {
                CellRect mountain = new CellRect(s.At(5, 2).x, s.At(5, 2).z, 60, 40);
                CellRect cave = CellRect.CenteredOn(mountain.CenterCell, 7);
                foreach (IntVec3 cell in mountain)
                {
                    s.map.roofGrid.SetRoof(cell, RoofDefOf.RoofRockThick);
                    if (cave.Contains(cell))
                    {
                        s.map.terrainGrid.SetTerrain(cell, DefDatabase<TerrainDef>.GetNamed("PavedTile"));
                    }
                    else
                    {
                        GenSpawn.Spawn(Stage.Def("Granite"), cell, s.map);
                    }
                }
                s.Building("Bed", cave.minX - s.At(0, 0).x + 1, cave.minZ - s.At(0, 0).z + 1);
                s.Check(() =>
                {
                    AccessTools.Method(typeof(InfestationCellFinder), "CalculateLocationCandidates").Invoke(null, new object[] { s.map });
                    var score = AccessTools.Method(typeof(InfestationCellFinder), "GetScoreAt");
                    return !cave.Cells.Any(c => (float)score.Invoke(null, new object[] { c, s.map }) > 0f);
                });
            }),

            new Scene("Storyteller", "orbitalTraderAlert", "", "A trade ship is in range: there is an alert on the right.", s =>
            {
                s.Building("CommsConsole", 14, 14);
                s.Power(18, 14);
                s.Colonist(10, 10);
                s.map.passingShipManager.AddShip(new TradeShip(DefDatabase<TraderKindDef>.GetNamed("Orbital_BulkGoods")));
                var alert = new Alert_KeitetsuTweaks_OrbitalTrader();
                s.tweaked = () => s.ticks > 300 && alert.GetReport().active;
                s.vanilla = () => s.ticks > 300 && !alert.GetReport().active;
            }),

            new Scene("Storyteller", "traderPawnAlert", "", "A caravan arrives: there is an alert on the right, a click jumps to the trader.", s =>
            {
                s.Colonist(10, 10);
                IncidentParms parms = StorytellerUtility.DefaultParmsNow(IncidentCategoryDefOf.Misc, s.map);
                parms.target = s.map;
                IncidentDefOf.TraderCaravanArrival.Worker.TryExecute(parms);
                var alert = new Alert_KeitetsuTweaks_TraderPawn();
                bool Trader() => s.map.mapPawns.AllHumanlikeSpawned.Any(p => p.CanTradeNow);
                s.tweaked = () => Trader() && alert.GetReport().active;
                s.vanilla = () => Trader() && !alert.GetReport().active;
            }),
        };

        private static void Befriend(Pawn one, Pawn other)
        {
            for (int i = 0; i < 4; i++)
            {
                one.needs.mood.thoughts.memories.TryGainMemory(DefDatabase<ThoughtDef>.GetNamed("DeepTalk"), other);
                other.needs.mood.thoughts.memories.TryGainMemory(DefDatabase<ThoughtDef>.GetNamed("DeepTalk"), one);
            }
        }
    }
}
