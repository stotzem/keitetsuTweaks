using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using KeitetsuTweaks.Tweaks;
using LudeonTK;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Profile;

namespace KeitetsuTweaks.Testing
{
    /// <summary>
    /// Runs the scenes on the map of a quick test ("Dev quicktest" in the main menu, or -quicktest).
    /// While a scene is up, the settings in memory are those of the scene; the player's own are put
    /// back afterwards and are never overwritten on disk.
    /// </summary>
    internal static class TestMap
    {
        private static readonly FieldInfo[] SettingFields = typeof(KeitetsuTweaksSettings)
            .GetFields(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);

        private static Dictionary<FieldInfo, object> ownSettings;
        private static Game quickTest;

        public static Scene Scene { get; private set; }
        public static Stage Stage { get; private set; }
        public static Outcome Outcome { get; private set; }

        public static bool IsUnattended => GenCommandLine.CommandLineArgPassed("tweaktests")
            || GenCommandLine.TryGetCommandLineArg("tweaktests", out _);

        private static KeitetsuTweaksSettings Settings => KeitetsuTweaksMod.Settings;

        /// <summary>A setting as the player has it, whatever the scene changed.</summary>
        public static object OwnValue(string setting)
        {
            FieldInfo field = KeitetsuTweaksSettings.Field(setting);
            return ownSettings != null ? ownSettings[field] : field.GetValue(Settings);
        }

        [DebugAction("Keitetsu's Tweaks", "Test maps", allowedGameStates = AllowedGameStates.PlayingOnMap)]
        private static List<DebugActionNode> TestMaps() => Scene.All.Select(scene =>
            new DebugActionNode(scene.group + ": " + scene.Name, DebugActionType.Action, () => Start(scene, true))).ToList();

        /// <summary>Clears the middle of the map and builds the scene there. Only in a quick test, as it kills everybody.</summary>
        public static void Start(Scene scene, bool on)
        {
            if (Current.Game != quickTest)
            {
                Messages.Message("Test maps clear the map, so they only work in a dev quicktest.", MessageTypeDefOf.RejectInput, false);
                return;
            }
            ownSettings ??= SettingFields.ToDictionary(f => f, f => f.GetValue(Settings));
            Settings.Reset();
            foreach (string setting in scene.always)
            {
                KeitetsuTweaksSettings.Field(setting).SetValue(Settings, true);
            }
            FieldInfo field = KeitetsuTweaksSettings.Field(scene.setting);
            if (!on && field.FieldType == typeof(bool))
            {
                // Some options are on by default.
                field.SetValue(Settings, false);
            }
            else if (on)
            {
                field.SetValue(Settings, scene.value.HasValue ? Convert.ChangeType(scene.value.Value, field.FieldType) : true);
            }
            Apply();
            Scene = scene;
            Outcome = Outcome.Running;
            Stage = new Stage(Find.CurrentMap, on);
            scene.build(Stage);
            // Whoever was spawned first has already looked for a job, before the scene was complete.
            Stage.map.regionAndRoomUpdater.TryRebuildDirtyRegionsAndRooms();
            Stage.SwitchOn();
            Stage.LookAtScene();
            Find.WindowStack.TryRemove(typeof(TestPanel), false);
            Find.WindowStack.Add(new TestPanel());
            Find.TickManager.CurTimeSpeed = TimeSpeed.Normal;
        }

        private static void Apply()
        {
            RoomStatThresholds.Apply();
            TableSearchRadius.Apply();
            FullDeconstructReturn.Apply();
            TechTraversal.Update();
        }

        /// <summary>Puts the player's settings back.</summary>
        public static void End()
        {
            if (ownSettings == null)
            {
                return;
            }
            foreach (KeyValuePair<FieldInfo, object> entry in ownSettings)
            {
                entry.Key.SetValue(Settings, entry.Value);
            }
            ownSettings = null;
            Scene = null;
            Stage = null;
            Apply();
        }

        private static void Tick()
        {
            if (Stage == null || Outcome != Outcome.Running || Scene.manual)
            {
                return;
            }
            Stage.ticks++;
            Stage.everyTick?.Invoke();
            Outcome = Stage.tweaked() ? Outcome.Tweaked
                : Stage.vanilla() ? Outcome.Vanilla
                : Stage.ticks >= Scene.maxTicks ? Scene.atTimeout
                : Outcome.Running;
        }

        // ------------------------------------------------------------------ patches

        [HarmonyPatch(typeof(Root_Play), nameof(Root_Play.SetupForQuickTestPlay))]
        private static class RememberQuickTest
        {
            private static void Postfix() => quickTest = Current.Game;
        }

        [HarmonyPatch(typeof(TickManager), nameof(TickManager.DoSingleTick))]
        private static class EveryTick
        {
            private static void Postfix() => Tick();
        }

        [HarmonyPatch(typeof(MemoryUtility), nameof(MemoryUtility.ClearAllMapsAndWorld))]
        private static class LeavingTheGame
        {
            private static void Prefix() => End();
        }

        /// <summary>Closing the settings page during a scene must not save the scene's settings.</summary>
        [HarmonyPatch(typeof(KeitetsuTweaksMod), nameof(KeitetsuTweaksMod.WriteSettings))]
        private static class DontSave
        {
            private static bool Prefix()
            {
                if (ownSettings == null)
                {
                    return true;
                }
                Apply();
                return false;
            }
        }

        /// <summary>No incidents, no change of weather and the scene's temperature.</summary>
        [HarmonyPatch]
        private static class Undisturbed
        {
            private static IEnumerable<MethodBase> TargetMethods()
            {
                yield return AccessTools.Method(typeof(Storyteller), nameof(Storyteller.StorytellerTick));
                yield return AccessTools.Method(typeof(WeatherDecider), nameof(WeatherDecider.WeatherDeciderTick));
                yield return AccessTools.Method(typeof(GameEnder), nameof(GameEnder.CheckOrUpdateGameOver));
                yield return AccessTools.Method(typeof(WildAnimalSpawner), nameof(WildAnimalSpawner.WildAnimalSpawnerTick));
            }

            private static bool Prefix() => Stage == null;
        }

        [HarmonyPatch(typeof(MapTemperature), nameof(MapTemperature.OutdoorTemp), MethodType.Getter)]
        private static class Temperature
        {
            private static void Postfix(ref float __result)
            {
                if (Stage != null)
                {
                    __result = Stage.outdoorTemperature;
                }
            }
        }

        /// <summary>
        /// With -tweaktests on the command line (together with -quicktest), all scenes run by
        /// themselves, with the tweak on and off. The results go to TweakTests.txt in the save data
        /// folder, then the game quits. -tweaktests=name only runs the scenes whose name contains it (several with commas).
        /// </summary>
        [HarmonyPatch(typeof(Game), nameof(Game.UpdatePlay))]
        private static class Unattended
        {
            private const float SecondsPerFrame = 0.25f;

            private static readonly List<string> results = new List<string>();
            private static readonly List<string> errors = new List<string>();
            private static Queue<(Scene scene, bool on)> queue;

            [HarmonyPatch(typeof(Log), nameof(Log.Error), typeof(string))]
            private static class CollectErrors
            {
                private static void Postfix(string text)
                {
                    if (queue != null && errors.Count < 5)
                    {
                        errors.Add(text.Length > 700 ? text.Substring(0, 700) : text);
                    }
                }
            }

            private static void Postfix()
            {
                if (!IsUnattended || Current.Game != quickTest || Find.CurrentMap == null)
                {
                    return;
                }
                if (queue == null)
                {
                    string filter = GenCommandLine.TryGetCommandLineArg("tweaktests", out string name) ? name : "";
                    queue = new Queue<(Scene, bool)>(Scene.All.Where(s => filter.Split(',').Any(f => s.Name.IndexOf(f, StringComparison.OrdinalIgnoreCase) >= 0))
                        .SelectMany(s => s.manual || s.NeedsRestart || s.onOnly ? new[] { (s, true) } : new[] { (s, true), (s, false) }));
                    Next();
                }
                if (Scene == null)
                {
                    return;
                }
                Find.TickManager.CurTimeSpeed = TimeSpeed.Paused;
                float until = Time.realtimeSinceStartup + SecondsPerFrame;
                int manualTicks = 0;
                while (Time.realtimeSinceStartup < until && Outcome == Outcome.Running && !(Scene.manual && ++manualTicks > 60))
                {
                    Find.TickManager.DoSingleTick();
                }
                if (Outcome != Outcome.Running || Scene.manual)
                {
                    Report();
                    Next();
                }
            }

            private static void Report()
            {
                bool ok = errors.Count == 0 && (Scene.manual || Outcome == (Stage.on ? Outcome.Tweaked : Outcome.Vanilla));
                results.Add($"{(ok ? "ok  " : "FAIL")} {Scene.Name} [{(Stage.on ? "on" : "off")}]: {(Scene.manual ? "built" : Outcome.ToString())} after {Stage.ticks} ticks");
                if (!ok)
                {
                    results.AddRange(Stage.map.mapPawns.AllPawnsSpawned.Select(p =>
                        $"       {p.LabelShort} at {p.Position - Stage.At(0, 0)}: {p.CurJob?.ToString() ?? "no job"}"));
                }
                results.AddRange(errors.Select(e => "       error: " + e.Replace("\n", "\n         ")));
                errors.Clear();
                File.WriteAllLines(Path.Combine(GenFilePaths.SaveDataFolderPath, "TweakTests.txt"), results);
            }

            private static void Next()
            {
                while (queue.Count > 0)
                {
                    (Scene scene, bool on) = queue.Dequeue();
                    try
                    {
                        Start(scene, on);
                        return;
                    }
                    catch (Exception e)
                    {
                        results.Add($"FAIL {scene.Name} [{(on ? "on" : "off")}]: {e}");
                        errors.Clear();
                    }
                }
                results.Add("done");
                File.WriteAllLines(Path.Combine(GenFilePaths.SaveDataFolderPath, "TweakTests.txt"), results);
                End();
                Root.Shutdown();
            }
        }
    }

    /// <summary>The small window of a running scene: what to look for, what was seen, and the way to the next one.</summary>
    internal sealed class TestPanel : Window
    {
        public override Vector2 InitialSize => new Vector2(430f, 250f);

        protected override float Margin => 12f;

        public TestPanel()
        {
            draggable = true;
            doCloseX = true;
            closeOnCancel = false;
            closeOnAccept = false;
            closeOnClickedOutside = false;
            absorbInputAroundWindow = false;
            preventCameraMotion = false;
            focusWhenOpened = false;
        }

        protected override void SetInitialSizeAndPosition() =>
            windowRect = new Rect(10f, 10f, InitialSize.x, InitialSize.y);

        public override void DoWindowContents(Rect inRect)
        {
            Scene scene = TestMap.Scene;
            Stage stage = TestMap.Stage;
            if (scene == null || stage == null)
            {
                Close();
                return;
            }
            var list = new Listing_Standard();
            list.Begin(inRect);
            string label = ("KeitetsuTweaks_" + scene.setting).Translate();
            list.Label((scene.variant.Length == 0 ? label : label + " (" + scene.variant + ")").Colorize(ColoredText.TipSectionTitleColor));
            list.Label(scene.expect);
            list.Gap();
            if (scene.NeedsRestart)
            {
                list.Label("Loaded with this tweak: " + (Equals(TestMap.OwnValue(scene.setting), true) ? "on" : "off")
                    + ". Change it in the mod settings before the test and restart.");
            }
            else
            {
                list.Label("Tweak: " + (stage.on ? "on" : "off") + (scene.manual ? "" : " - " + Seen(stage)));
            }

            float y = inRect.height - 66f;
            float half = inRect.width / 2f - 3f;
            if (Widgets.ButtonText(new Rect(0f, y, half, 30f), scene.NeedsRestart ? "Again" : "Again, tweak on"))
            {
                TestMap.Start(scene, true);
            }
            if (!scene.NeedsRestart && Widgets.ButtonText(new Rect(half + 6f, y, half, 30f), "Again, tweak off"))
            {
                TestMap.Start(scene, false);
            }
            int index = Scene.All.IndexOf(scene);
            if (index > 0 && Widgets.ButtonText(new Rect(0f, y + 36f, half, 30f), "Previous"))
            {
                TestMap.Start(Scene.All[index - 1], true);
            }
            if (index < Scene.All.Count - 1 && Widgets.ButtonText(new Rect(half + 6f, y + 36f, half, 30f), "Next"))
            {
                TestMap.Start(Scene.All[index + 1], true);
            }
            list.End();
        }

        private static string Seen(Stage stage)
        {
            switch (TestMap.Outcome)
            {
                case Outcome.Running: return "waiting ...";
                case Outcome.Tweaked: return (stage.on ? "works" : "tweaked behavior although it is off").Colorize(stage.on ? Color.green : Color.red);
                case Outcome.Vanilla: return (stage.on ? "doesn't work, vanilla behavior" : "vanilla behavior, as expected").Colorize(stage.on ? Color.red : Color.green);
                default: return "nothing seen in time".Colorize(Color.yellow);
            }
        }
    }
}
