using System;
using System.Collections.Generic;
using System.Linq;

namespace KeitetsuTweaks.Testing
{
    /// <summary>What has been seen in a running scene so far.</summary>
    internal enum Outcome
    {
        Running,
        /// <summary>The tweak did what it should.</summary>
        Tweaked,
        /// <summary>The game behaved as it does without the tweak.</summary>
        Vanilla,
        /// <summary>Neither happened in time: the scene itself needs a look.</summary>
        Unclear,
    }

    /// <summary>
    /// A test map for one tweak. With the tweak on, the scene has to end as
    /// <see cref="Outcome.Tweaked"/>, with it off as <see cref="Outcome.Vanilla"/>: a scene that can't
    /// tell the two apart proves nothing.
    /// </summary>
    internal sealed class Scene
    {
        public readonly string setting;
        public readonly string group;
        public readonly string variant;
        /// <summary>What to look for, for whoever watches.</summary>
        public readonly string expect;
        public readonly Action<Stage> build;

        /// <summary>Settings that are on in both runs.</summary>
        public string[] always = Array.Empty<string>();
        /// <summary>The value of a number setting while the tweak is on (bool settings are just switched on).</summary>
        public float? value;
        public int maxTicks = 5000;
        /// <summary>What it means if nothing happened until the time is up.</summary>
        public Outcome atTimeout = Outcome.Unclear;
        /// <summary>Nothing to check automatically, only to look at.</summary>
        public bool manual;
        /// <summary>With the tweak off there is nothing to see.</summary>
        public bool onOnly;

        public Scene(string group, string setting, string variant, string expect, Action<Stage> build)
        {
            this.group = group;
            this.setting = setting;
            this.variant = variant;
            this.expect = expect;
            this.build = build;
        }

        public bool NeedsRestart => KeitetsuTweaksSettings.RequiresRestart(setting);

        public string Name => variant.Length == 0 ? setting : setting + " (" + variant + ")";

        public static readonly List<Scene> All = CleaningScenes.All
            .Concat(WorkScenes.All).Concat(FoodScenes.All).Concat(LeisureScenes.All)
            .Concat(OtherScenes.All).Concat(RestartScenes.All).ToList();
    }
}
