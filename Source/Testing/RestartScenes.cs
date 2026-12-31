using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace KeitetsuTweaks.Testing
{
    /// <summary>
    /// Tweaks that change defs while the game loads. They can't be switched in a scene, so these
    /// only put the things to look at on the map.
    /// </summary>
    internal static class RestartScenes
    {
        public static readonly List<Scene> All = new List<Scene>
        {
            Look("Items and food", "stackableChunks", "The hauler piles the chunks up in the stockpile.", s =>
            {
                for (int i = 0; i < 8; i++)
                {
                    s.Item("ChunkGranite", 10 + 2 * i, 10);
                }
                s.Stockpile(12, 14, 2, 2, "ChunkGranite");
                s.Colonist(10, 13, WorkTypeDefOf.Hauling);
            }),
            Look("Items and food", "insectJellyIsntAMeal", "The hungry colonist takes the simple meal, not the jelly right next to them.", s =>
            {
                s.Item("InsectJelly", 11, 14, 20);
                s.Item("MealSimple", 20, 14);
                Hungry(s.Colonist(10, 14));
            }),
            Look("Items and food", "lessDesirableLongTermFood", "The hungry colonist takes the simple meal, not the survival meal or the pemmican right next to them.", s =>
            {
                s.Item("MealSurvivalPack", 11, 14);
                s.Item("Pemmican", 11, 15, 30);
                s.Item("MealSimple", 24, 14);
                Hungry(s.Colonist(10, 14));
            }),
            Look("Items and food", "hayDoesntNeedCooling", "Select the hay: it doesn't say that it spoils.", s => s.Item("Hay", 14, 14, 75)),
            Look("Items and food", "prettyPreciousMetals", "Turn on the beauty display: gold and silver on the floor are pretty.", s =>
            {
                s.Item("Gold", 14, 14, 100);
                s.Item("Silver", 18, 14, 100);
            }),
            Look("Items and food", "strongerSteel", "Compare the hit points of the steel wall with the wooden one.", s =>
            {
                s.Building("Wall", 14, 14, null, "Steel");
                s.Building("Wall", 17, 14, null, "WoodLog");
            }),
            Look("Items and food", "insectMeatIsNormal", "The colonist eats the insect meat meal without complaints (needs tab).", s =>
            {
                Thing meal = s.Item("MealSimple", 14, 14);
                meal.TryGetComp<CompIngredients>().RegisterIngredient(Stage.Def("Meat_Megaspider"));
                Hungry(s.Colonist(10, 14));
            }),
            Look("Items and food", "packFoodSooner", "The colonist is 40% fed and packs a meal.", s =>
            {
                s.Item("MealSimple", 14, 14, 5);
                s.Colonist(10, 14).needs.food.CurLevelPercentage = 0.4f;
            }),
            Look("Items and food", "dontPackFood", "The colonist is well fed and doesn't pack a meal.", s =>
            {
                s.Item("MealSimple", 14, 14, 5);
                s.Colonist(10, 14);
            }),
            Look("Buildings", "noDefaultStorageSettings", "The shelf doesn't accept anything yet (storage tab).", s => s.Building("Shelf", 14, 14)),
            Look("Buildings", "alwaysRefuelTurrets", "The turret has used a little of its ammo and is reloaded.", s =>
            {
                s.Power(20, 14);
                s.Building("Turret_MiniTurret", 14, 14).TryGetComp<CompRefuelable>().ConsumeFuel(8f);
                s.Item("Steel", 10, 12, 75);
                s.Colonist(10, 10, WorkTypeDefOf.Hauling);
            }),
            Look("Buildings", "increasedLinkablesRange", "Select the tool cabinet: it is connected to the workbench far away.", s =>
            {
                s.Building("ToolCabinet", 10, 14);
                s.Building("HandTailoringBench", 40, 14);
            }),
            Look("Buildings", "sterileTilesArentUgly", "Turn on the beauty display: the sterile floor is neutral.", s => s.Room(10, 10, 6, 6, "SterileTile")),
            Look("Buildings", "minifiableCryptosleepCaskets", "Select the casket: it can be uninstalled.", s => s.Building("CryptosleepCasket", 14, 14)),
            Look("Buildings", "lagFreeLamps", "Select the torch: it needs no fuel.", s => s.Building("TorchLamp", 14, 14)),
            Look("Buildings", "ancientDeconstruction", "The rusted car can be marked for deconstruction.", s =>
            {
                Thing car = ThingMaker.MakeThing(Stage.Def("AncientRustedCar"));
                GenSpawn.Spawn(car, s.At(14, 14), s.map);
                s.Colonist(10, 10, WorkTypeDefOf.Construction);
            }),
            Look("Rooms and filth", "filthVanishes", "Speed up the game: it rains and the dirt outside washes off.", s =>
            {
                s.SetWeather(DefDatabase<WeatherDef>.GetNamed("Rain"));
                s.Dirt(new CellRect(s.At(10, 10).x, s.At(10, 10).z, 6, 6));
            }),
            Look("Colonists", "skilledStonecutting", "The colonist cuts blocks and gets better at crafting (skills in the bio tab).", s =>
            {
                Thing table = s.Building("TableStonecutter", 14, 14);
                s.Bill(table, "Make_StoneBlocksGranite").repeatCount = 5;
                for (int i = 0; i < 5; i++)
                {
                    s.Item("ChunkGranite", 10 + 2 * i, 9);
                }
                s.Colonist(10, 11, WorkTypeDefOf.Crafting);
            }),
            Look("Apparel", "renderHairOverClothing", "Pause and look at the colonists walking up: long hair lies over the duster.", s =>
            {
                for (int i = 0; i < 4; i++)
                {
                    Pawn pawn = s.Person(10 + 3 * i, 14, Gender.Female);
                    pawn.apparel.DestroyAll();
                    pawn.story.hairDef = DefDatabase<HairDef>.AllDefs.Where(h => h.styleTags?.Contains("HairLong") == true)
                        .OrderBy(h => h.defName).ElementAtOrDefault(i) ?? pawn.story.hairDef;
                    pawn.apparel.Wear((Apparel)Stage.Make(Stage.Def("Apparel_Duster")));
                    pawn.Rotation = Rot4.North;
                    pawn.drafter.Drafted = true;
                }
            }),
            Look("Apparel", "wearMasksWithHats", "The colonist can wear the gas mask and the cowboy hat together (right-click to wear).", s =>
            {
                s.Item("Apparel_GasMask", 12, 14);
                s.Item("Apparel_CowboyHat", 14, 14);
                Find.Selector.Select(s.Colonist(10, 14));
            }),
        };

        private static Scene Look(string group, string setting, string expect, System.Action<Stage> build) =>
            new Scene(group, setting, "", expect, build) { manual = true };

        private static void Hungry(Pawn pawn) => pawn.needs.food.CurLevelPercentage = 0.22f;
    }
}
