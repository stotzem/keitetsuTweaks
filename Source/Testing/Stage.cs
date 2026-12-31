using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Verse.AI;

namespace KeitetsuTweaks.Testing
{
    /// <summary>
    /// An emptied piece of the map and the tools to build a scene on it. Cells are given relative
    /// to its lower left corner.
    /// </summary>
    internal sealed class Stage
    {
        public const int Width = 70;
        public const int Height = 44;

        private static readonly AccessTools.FieldRef<Filth, int> GrowTick = AccessTools.FieldRefAccess<Filth, int>("growTick");

        public readonly Map map;
        public readonly CellRect area;
        public readonly bool on;

        /// <summary>Checked every tick: the tweak works, or the game does what it does without it.</summary>
        public Func<bool> tweaked = () => false;
        public Func<bool> vanilla = () => false;
        /// <summary>Runs every tick before the checks.</summary>
        public Action everyTick;
        public int ticks;
        public float outdoorTemperature = 21f;

        public Stage(Map map, bool on)
        {
            this.map = map;
            this.on = on;
            area = CellRect.CenteredOn(map.Center, Width, Height);
            Clear();
            NeutralColony();
        }

        public IntVec3 At(int x, int z) => new IntVec3(area.minX + x, 0, area.minZ + z);

        /// <summary>For things that can be told right away, without waiting for anybody to do something.</summary>
        public void Check(Func<bool> works)
        {
            tweaked = works;
            vanilla = () => !works();
        }

        // ------------------------------------------------------------------ clearing

        private void Clear()
        {
            bool allowed = Thing.allowDestroyNonDestroyable;
            Thing.allowDestroyNonDestroyable = true;
            try
            {
                Find.Selector.ClearSelection();
                foreach (Pawn pawn in map.mapPawns.AllPawnsSpawned.ToList())
                {
                    pawn.Destroy();
                }
                foreach (Zone zone in map.zoneManager.AllZones.ToList())
                {
                    zone.Delete();
                }
                GenDebug.ClearArea(area, map);
                foreach (Thing thing in map.listerThings.AllThings.ToList())
                {
                    if (!thing.Destroyed && (thing.def.category == ThingCategory.Item || thing is Filth || thing is Fire
                        || thing.Faction == Faction.OfPlayer))
                    {
                        thing.Destroy();
                    }
                }
            }
            finally
            {
                Thing.allowDestroyNonDestroyable = allowed;
            }
            map.designationManager.RemoveAllDesignationsOfDef(DesignationDefOf.Tame);
            map.passingShipManager.passingShips.Clear();
            foreach (GameCondition condition in map.gameConditionManager.ActiveConditions.ToList())
            {
                condition.End();
            }
            SetWeather(WeatherDefOf.Clear);
            foreach (IntVec3 cell in map.AllCells)
            {
                map.areaManager.Home[cell] = area.Contains(cell);
            }
            foreach (IntVec3 cell in area)
            {
                map.terrainGrid.SetTerrain(cell, TerrainDefOf.Concrete);
                map.snowGrid.SetDepth(cell, 0f);
                map.areaManager.SnowOrSandClear[cell] = false;
                map.fogGrid.Unfog(cell);
            }
            foreach (Letter letter in Find.LetterStack.LettersListForReading.ToList())
            {
                Find.LetterStack.RemoveLetter(letter);
            }
            Messages.Clear();
            // Ten in the morning, and late enough in the game for recreation (5000 ticks).
            int hours = (10 - GenLocalDate.HourOfDay(map) + 24) % 24;
            Find.TickManager.DebugSetTicksGame(Find.TickManager.TicksGame + 6 * GenDate.TicksPerDay + hours * GenDate.TicksPerHour);
        }

        public void SetWeather(WeatherDef weather)
        {
            map.weatherManager.lastWeather = weather;
            map.weatherManager.curWeather = weather;
            map.weatherManager.curWeatherAge = 100000;
        }

        /// <summary>
        /// The quick test makes up an ideoligion. What it says about food, drugs, love or the outdoors must
        /// not decide how a scene ends, so everyone gets the plain one of the classic mode. And the question for the colony's name would only be in the way.
        /// </summary>
        private void NeutralColony()
        {
            Faction.OfPlayer.Name = "Test colony";
            if (map.Parent is Settlement settlement)
            {
                settlement.Name = "Test map";
                settlement.namedByPlayer = true;
            }
            FactionIdeosTracker ideos = Faction.OfPlayer.ideos;
            if (!ModsConfig.IdeologyActive || ideos?.PrimaryIdeo == null || ideos.PrimaryIdeo.classicMode)
            {
                return;
            }
            Ideo ideo = IdeoGenerator.GenerateClassicIdeo(ideos.PrimaryIdeo.culture, default, noExpansionIdeo: false);
            foreach (Precept precept in ideo.PreceptsListForReading.Where(p => InTheWay.Contains(p.def.issue?.defName)).ToList())
            {
                ideo.RemovePrecept(precept);
            }
            Find.IdeoManager.Add(ideo);
            ideos.SetPrimary(ideo);
        }

        private static readonly string[] InTheWay = { "NutrientPasteEating", "InsectMeat" };

        /// <summary>Switches everything on at once; the game takes up to 200 ticks for it.</summary>
        public void SwitchOn()
        {
            map.powerNetManager.UpdatePowerNetsAndConnections_First();
            foreach (Building building in map.listerBuildings.allBuildingsColonist)
            {
                var power = building.TryGetComp<CompPowerTrader>();
                if (power?.PowerNet != null && power.PowerNet.CurrentEnergyGainRate() > 0f && FlickUtility.WantsToBeOn(building) && !building.IsBrokenDown())
                {
                    power.PowerOn = true;
                }
            }
        }

        /// <summary>Points the camera at whatever has been built.</summary>
        public void LookAtScene()
        {
            List<IntVec3> cells = map.listerThings.AllThings.Where(t => area.Contains(t.Position)
                && (t is Pawn || t.Faction == Faction.OfPlayer || t.def.category == ThingCategory.Item)).Select(t => t.Position).ToList();
            if (cells.Count > 0)
            {
                CellRect used = CellRect.FromLimits(cells.Min(c => c.x), cells.Min(c => c.z), cells.Max(c => c.x), cells.Max(c => c.z));
                Find.CameraDriver.SetRootPosAndSize(used.CenterVector3, Mathf.Clamp(Mathf.Max(used.Width / 2f, used.Height), 14f, 30f));
            }
        }

        // ------------------------------------------------------------------ building

        public static ThingDef Def(string defName) => DefDatabase<ThingDef>.GetNamed(defName);

        /// <summary>A roofed room with this inside; the door is in the middle of the lower wall.</summary>
        public CellRect Room(int x, int z, int width, int height, string floor = "WoodPlankFloor", bool door = true)
        {
            var inside = new CellRect(area.minX + x, area.minZ + z, width, height);
            CellRect outside = inside.ExpandedBy(1);
            var doorCell = new IntVec3(inside.CenterCell.x, 0, outside.minZ);
            foreach (IntVec3 cell in outside)
            {
                map.terrainGrid.SetTerrain(cell, DefDatabase<TerrainDef>.GetNamed(floor));
                if (!inside.Contains(cell) && cell.GetEdifice(map) == null)
                {
                    bool isDoor = door && cell == doorCell;
                    Place(isDoor ? ThingDefOf.Door : ThingDefOf.Wall, cell, Rot4.North, isDoor ? ThingDefOf.WoodLog : Def("BlocksGranite"));
                }
                map.roofGrid.SetRoof(cell, RoofDefOf.RoofConstructed);
            }
            map.regionAndRoomUpdater.TryRebuildDirtyRegionsAndRooms();
            inside.CenterCell.GetRoom(map).Temperature = 21f;
            return inside;
        }

        public Thing Place(ThingDef def, IntVec3 cell, Rot4 rotation, ThingDef stuff = null)
        {
            Thing thing = ThingMaker.MakeThing(def, def.MadeFromStuff ? stuff ?? GenStuff.DefaultStuffFor(def) : null);
            if (def.CanHaveFaction)
            {
                thing.SetFactionDirect(Faction.OfPlayer);
            }
            thing = GenSpawn.Spawn(thing, cell, map, rotation);
            thing.TryGetComp<CompRefuelable>()?.Refuel(500f);
            return thing;
        }

        public Thing Building(string defName, int x, int z, Rot4? rotation = null, string stuff = null) =>
            Place(Def(defName), At(x, z), rotation ?? Rot4.North, stuff == null ? null : Def(stuff));

        /// <summary>A bed for prisoners, which makes the room a prison cell.</summary>
        public void PrisonBed(int x, int z)
        {
            var bed = (Building_Bed)Building("Bed", x, z);
            bed.ForPrisoners = true;
            bed.GetRoom().Notify_RoomShapeChanged();
        }

        /// <summary>A power source; everything within six cells connects to it by itself.</summary>
        public void Power(int x, int z) => Building("VanometricPowerCell", x, z);

        /// <summary>A stack of items; <paramref name="rot"/> is how far it is on the way to rotting (0 to 1).</summary>
        public Thing Item(string defName, int x, int z, int count = 1, float rot = 0f) => Item(Def(defName), x, z, count, rot);

        public Thing Item(ThingDef def, int x, int z, int count = 1, float rot = 0f)
        {
            Thing thing = Make(def, count, rot);
            GenSpawn.Spawn(thing, At(x, z), map);
            return thing;
        }

        public static Thing Make(ThingDef def, int count = 1, float rot = 0f)
        {
            Thing thing = ThingMaker.MakeThing(def, def.MadeFromStuff ? GenStuff.DefaultStuffFor(def) : null);
            thing.stackCount = count;
            CompRottable rottable = thing.TryGetComp<CompRottable>();
            if (rottable != null)
            {
                rottable.RotProgress = rottable.PropsRot.TicksToRotStart * rot;
            }
            return thing;
        }

        /// <summary>Six pieces of dirt in a room, old enough to be cleaned.</summary>
        public List<Filth> Dirt(CellRect room)
        {
            var dirt = new List<Filth>();
            foreach (IntVec3 cell in room.Cells.Where(c => c.Standable(map) && c.GetFirstItem(map) == null
                && c.GetFirstPawn(map) == null).InRandomOrder().Take(6))
            {
                var filth = (Filth)GenSpawn.Spawn(ThingDefOf.Filth_Dirt, cell, map);
                GrowTick(filth) = Find.TickManager.TicksGame - GenDate.TicksPerDay;
                dirt.Add(filth);
            }
            return dirt;
        }

        public Zone_Stockpile Stockpile(int x, int z, int width, int height, params string[] allowed)
        {
            var zone = new Zone_Stockpile(StorageSettingsPreset.DefaultStockpile, map.zoneManager);
            map.zoneManager.RegisterZone(zone);
            foreach (IntVec3 cell in new CellRect(area.minX + x, area.minZ + z, width, height))
            {
                zone.AddCell(cell);
            }
            zone.settings.filter.SetDisallowAll();
            foreach (string defName in allowed)
            {
                zone.settings.filter.SetAllow(Def(defName), true);
            }
            return zone;
        }

        public Bill_Production Bill(Thing bench, string recipe)
        {
            var bill = (Bill_Production)DefDatabase<RecipeDef>.GetNamed(recipe).MakeNewBill();
            bill.repeatCount = 1;
            ((IBillGiver)bench).BillStack.AddBill(bill);
            return bill;
        }

        // ------------------------------------------------------------------ people

        /// <summary>
        /// A healthy, content colonist without traits who can do any work, but only does the given
        /// kinds, the first with priority 1, the second with priority 2 and so on.
        /// </summary>
        public Pawn Colonist(int x, int z, params WorkTypeDef[] work) => Person(x, z, null, work);

        public Pawn Person(int x, int z, Gender? gender, params WorkTypeDef[] work)
        {
            Pawn pawn = PawnGenerator.GeneratePawn(new PawnGenerationRequest(PawnKindDefOf.Colonist, Faction.OfPlayer,
                forceGenerateNewPawn: true, canGeneratePawnRelations: false, allowAddictions: false, allowFood: false,
                fixedBiologicalAge: 30f, fixedGender: gender, forcedXenotype: XenotypeDefOf.Baseliner));
            pawn.story.Childhood = Harmless(BackstorySlot.Childhood);
            pawn.story.Adulthood = Harmless(BackstorySlot.Adulthood);
            foreach (Trait trait in pawn.story.traits.allTraits.ToList())
            {
                pawn.story.traits.RemoveTrait(trait);
            }
            pawn.health.RemoveAllHediffs();
            pawn.inventory.DestroyAll();
            pawn.equipment.DestroyAllEquipment();
            GenSpawn.Spawn(pawn, At(x, z), map);
            pawn.Notify_DisabledWorkTypesChanged();
            foreach (SkillRecord skill in pawn.skills.skills)
            {
                skill.Notify_SkillDisablesChanged();
                skill.Level = 10;
            }
            Find.PlaySettings.useWorkPriorities = true;
            pawn.workSettings.EnableAndInitialize();
            foreach (WorkTypeDef type in DefDatabase<WorkTypeDef>.AllDefs)
            {
                pawn.workSettings.SetPriority(type, 0);
            }
            for (int i = 0; i < work.Length; i++)
            {
                pawn.workSettings.SetPriority(work[i], Mathf.Min(i + 1, 4));
            }
            // The default policy depends on the ideoligion the game started with.
            pawn.drugs.CurrentPolicy = Current.Game.drugPolicyDatabase.AllPolicies.First(p => p.sourceDef?.defName == "SocialDrugs");
            Schedule(pawn, TimeAssignmentDefOf.Work);
            Content(pawn);
            return pawn;
        }

        private static BackstoryDef Harmless(BackstorySlot slot) => DefDatabase<BackstoryDef>.AllDefs
            .Where(b => b.slot == slot && b.workDisables == WorkTags.None && b.forcedTraits.NullOrEmpty() && b.shuffleable)
            .OrderBy(b => b.defName).First();

        public static void Content(Pawn pawn)
        {
            foreach (Need need in pawn.needs.AllNeeds)
            {
                need.CurLevelPercentage = 0.9f;
            }
        }

        public static void Schedule(Pawn pawn, TimeAssignmentDef assignment)
        {
            for (int hour = 0; hour < 24; hour++)
            {
                pawn.timetable.SetAssignment(hour, assignment);
            }
        }

        public Pawn Prisoner(int x, int z)
        {
            Pawn pawn = Colonist(x, z);
            pawn.SetFaction(Find.FactionManager.RandomNonHostileFaction(allowNonHumanlike: false) ?? Find.FactionManager.OfAncients);
            pawn.guest.SetGuestStatus(Faction.OfPlayer, GuestStatus.Prisoner);
            Content(pawn);
            return pawn;
        }

        /// <summary>Somebody who can't get up, lying in the given bed.</summary>
        public Pawn Patient(Thing bed)
        {
            Pawn pawn = Colonist(1, 1);
            foreach (BodyPartRecord leg in pawn.RaceProps.body.GetPartsWithTag(BodyPartTagDefOf.MovingLimbCore).ToList())
            {
                var missing = (Hediff_MissingPart)HediffMaker.MakeHediff(HediffDefOf.MissingBodyPart, pawn, leg);
                missing.IsFresh = false;
                pawn.health.AddHediff(missing, leg);
            }
            RestUtility.TuckIntoBed((Building_Bed)bed, pawn, pawn, rescued: false);
            return pawn;
        }

        /// <summary>Puts something into the pawn's inventory.</summary>
        public static Thing Give(Pawn pawn, string defName, int count = 1)
        {
            Thing thing = Make(Def(defName), count);
            pawn.inventory.innerContainer.TryAdd(thing, canMergeWithExistingStacks: false);
            return thing;
        }

        /// <summary>Starts recreation of one kind, as if the pawn had chosen it.</summary>
        public static Job StartJoy(Pawn pawn, string joyGiver)
        {
            Job job = DefDatabase<JoyGiverDef>.GetNamed(joyGiver).Worker.TryGiveJob(pawn);
            if (job == null)
            {
                Log.Error("[KeitetsuTweaks test] no job from " + joyGiver);
                return null;
            }
            pawn.jobs.StartJob(job, JobCondition.InterruptForced);
            return job;
        }

        public static bool Doing(Pawn pawn, JobDef job) => pawn.CurJobDef == job;

        /// <summary>Cleaning slipped in by a tweak: it doesn't come from the cleaning work.</summary>
        public static bool CleansOnTheSide(Pawn pawn) => Doing(pawn, JobDefOf.Clean) && pawn.CurJob.workGiverDef == null;

        /// <summary>Whether things of this kind lie anywhere on the map.</summary>
        public bool Any(string defName) => map.listerThings.ThingsOfDef(Def(defName)).Count > 0;
    }
}
