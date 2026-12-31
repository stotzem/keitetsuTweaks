# keitetsu's Tweaks

A RimWorld 1.7 mod that bundles small gameplay tweaks from many different mods into one
personal mod. Requires [Harmony](https://steamcommunity.com/sharedfiles/filedetails/?id=2009463077).
Every tweak is off by default and is switched on or adjusted under
**Options → Mod settings → keitetsu's Tweaks**. Options marked with * take
effect after a restart, the others immediately. The sections are grouped into tabs (Colony,
People, Behavior, World, DLCs); DLC sections only show up when the DLC is active.

| Section | Tweaks |
|---|---|
| Items and food | stackable chunks, insect jelly isn't a meal, less desirable survival meals and pemmican, table search radius, hay doesn't need cooling, pretty precious metals, stronger steel |
| Buildings | no default storage settings, always refuel turrets, increased facility range, sterile tiles aren't ugly, full deconstruct return, no breakdowns, movable cryptosleep caskets, torches burn forever, deconstructible ancient ruins |
| Rooms and filth | room stat and space thresholds, filth vanishes with rain and time, fridge as a room type |
| Research | tech traversal: a tech level that grows with your research |
| Colonists | no mood penalty for banishing, endless recreation, no random relations, considerate romance, orientation matters in relationships, cold psychopaths, don't pack food, milder insulting sprees, lower prisoner expectations, skilled stonecutting |
| Apparel | hair over clothing, masks with hats |
| Cleaning | clean before work, before eating, between fetching and crafting and after tending, cleaning switch on workbenches, don't clear snow while it falls |
| Work and hauling | gather all ingredients first, haul ingredients to storage first, sensible detours, use spoiling ingredients first, full ingredient list, unload button in the inventory, put items back into the inventory |
| Food and drugs | eat spoiling meals first, the right amount of sweets, pack food sooner, hay for taming and training, treats for patients, drug policies look ahead, take any drug from the inventory, random ingredients in found meals, insect meat stacks |
| Leisure | drink up in time, meditate only as long as needed, recreation outdoors, other things during recreation time, mood recovers while asleep, stay inside in bad weather, stay out of other people's rooms |
| Plants and trees | tidy crop textures |
| Storyteller and quests | more traders and visitors with Randy, more varied quest rewards, show offered pawns, infestation-blocking floors, orbital trader and trader alerts, colony size, raid strategies |
| Royalty | gunlinks give mortar accuracy, anima grass never dies, meditation ignores nearby buildings, replantable anima trees, no backstory limits for meditation, higher royal apparel counts for lower titles |
| Ideology | all roles are capable, artists are production specialists, Gauranlen trees ignore nearby buildings, replantable Gauranlen trees, unlocked ideoligion buildings, no desired apparel, slave body straps for nudists, no meme limit, you look fine, proper suppression |
| Biotech | larger gene banks, polux trees ignore nearby buildings, replantable polux trees |
| Anomaly | movable monolith and obelisks, replantable harbinger trees, rain washes away gray flesh and revenant filth |
| Odyssey | replantable archean trees, cheap grav anchors |

The settings explain each tweak below its option. The same descriptions are on the
[website](https://stotzem.github.io/KeitetsuTweaks/), which is generated from them (`docs/`, don't edit it by hand).

[Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3854556883) ·
[Source on GitHub](https://github.com/stotzem/KeitetsuTweaks)

## Known limitations

- The tweaks only cover vanilla and DLC content, not items or buildings from other mods.
- The increased facility range leaves the Anomaly containment buildings (inhibitors,
  harvesters) alone.
- Don't turn on the same tweak here and in FrozenSnowFox Tweaks or Tweaks Galore, and don't
  use endless recreation together with Endless Recreation, or the romance and psychopath tweaks
  together with Less Stupid Romance Attempt, or the tweaks under Behavior together with Common
  Sense.
- "Use spoiling ingredients first" only sorts the ingredients the game finds near the workbench
  and what is in the same storage; it doesn't search the whole map for older ones.
- Tech traversal changes the tech level of the player faction def, which other mods may read
  too. Its research window options only affect the vanilla research window.
- Torches burn forever leaves braziers alone: the game refuels them in generated throne rooms.

## How it works

There are three kinds of tweaks. `Defs/` only holds the job of the unload button and the fridge
room role, which do nothing while their tweak is off.

- **XML patches** in `Patches/` change defs while the game loads. Each is wrapped in
  `KeitetsuTweaks.PatchOperationTweak` (`Source/PatchOperationTweak.cs`), which applies its
  operations only when a bool setting is on and fills in `{settingName}` placeholders with
  setting values. These settings are marked `[RequiresRestart]`.
- **Live def changes** (`Source/Tweaks/RoomStatThresholds.cs`, `TableSearchRadius.cs`,
  `FullDeconstructReturn.cs`) keep the vanilla values and reapply the setting at startup and
  whenever the settings are saved. A few def changes run once at startup instead
  (`WaitThisIsBetter.cs`, `AncientDeconstruction.cs`) and are marked `[RequiresRestart]`.
- **Harmony patches** (`Source/Tweaks/EndlessRecreation.cs`, `SmallPatches.cs`,
  `TechTraversal.cs` ...) change game code. All patches are applied at startup by
  `Harmony.PatchAll` and check their setting on every call, so they take effect immediately.
  The tweaks for bills (`Bills.cs`) and for cleaning before eating (`Cleaning.cs`) add toils to
  the vanilla jobs. These are always there and skip themselves while their setting is off, so a
  saved job continues at the right toil.
  The alerts in `TraderAlerts.cs` are found by the game itself and only show while their
  setting is on.

## Adding a tweak

1. Add a public field (bool, int, float or string) with a vanilla default to
   `Source/KeitetsuTweaksSettings.cs`; mark it `[RequiresRestart]` if an XML patch reads it.
   Saving and resetting work by reflection.
2. Add the patch: an operation in `Patches/`, or a class under `Source/Tweaks/` (a live def
   change or a Harmony patch).
3. Add its control to its section's method in `Source/SettingsWindow.cs`; a new section also
   needs an entry in `VisibleGroups()` and the strings `KeitetsuTweaks_Section_<key>` and
   `KeitetsuTweaks_Section_<key>_Desc` (its description under the sub-tabs).
4. Add `KeitetsuTweaks_<field>` and `KeitetsuTweaks_<field>_Desc` to `Languages/English/` and
   `Languages/German (Deutsch)/`.

## Test maps

Debug builds contain a test map for nearly every tweak (`Source/Testing/`); release builds don't. Build
with `dotnet build -c Debug`, copy the mod as below, turn on development mode and start "Dev
quicktest" from the main menu. Then open the debug actions menu and choose **Test maps** under
*keitetsu's Tweaks*.

Each scene clears the middle of the map, builds what it needs and says what to look for. A small
window shows what was seen and starts the scene again with the tweak on or off. The scenes change the
settings only in memory. Tweaks that need a restart can't be switched there: turn them on
in the mod settings first.

`RimWorld -quicktest -tweaktests` runs all scenes unattended, with the tweak on and off, writes
`TweakTests.txt` to the save data folder and quits. `-tweaktests=clean,romance` runs only the scenes
with one of these words in their name.

A new tweak gets a scene in the list of its group. With the tweak off, the scene has to
show the vanilla behavior, otherwise it proves nothing.

## Building

Requires the [.NET SDK](https://dotnet.microsoft.com/download) (10 or newer). Game references
come from the `Krafs.Rimworld.Ref` NuGet package, so the
project builds without RimWorld installed. The DLL goes to `Assemblies/`.

### Linux

```bash
dotnet build -c Release
MODS=~/.local/share/Steam/steamapps/common/RimWorld/Mods
mkdir -p "$MODS/KeitetsuTweaks"
cp -r About Assemblies Defs Languages Patches LICENSE "$MODS/KeitetsuTweaks/"
```

### Windows (PowerShell)

```powershell
dotnet build -c Release
$mods = "C:\Program Files (x86)\Steam\steamapps\common\RimWorld\Mods"
New-Item -ItemType Directory -Force "$mods\KeitetsuTweaks" | Out-Null
Copy-Item -Recurse -Force About, Assemblies, Defs, Languages, Patches, LICENSE "$mods\KeitetsuTweaks\"
```

Adjust the Mods path if RimWorld is installed elsewhere.

## Contributing

Bug reports, ideas and pull requests are welcome on
[GitHub](https://github.com/stotzem/KeitetsuTweaks), or leave a comment on the Steam Workshop page.
Translations into other languages are welcome too: add `Languages/<Language>/` and open a pull request.

## Credits and license

Many tweaks are inspired by
[FrozenSnowFox Tweaks](https://steamcommunity.com/sharedfiles/filedetails/?id=2893432492) by
FrozenSnowFox and [Tweaks Galore](https://steamcommunity.com/sharedfiles/filedetails/?id=2695164414)
by Neronix17, endless recreation by
[Endless Recreation](https://steamcommunity.com/sharedfiles/filedetails/?id=3410477716) by
seobongzu, the romance and psychopath tweaks by
[Less Stupid Romance Attempt (Continued)](https://steamcommunity.com/sharedfiles/filedetails/?id=2014603702)
by Mlie, originally by Dazz Aephiex, the tweaks under Behavior and the fridge room type by
[Common Sense](https://steamcommunity.com/sharedfiles/filedetails/?id=1561769193) by avilmask;
the patches here are written from scratch.
Licensed under the MIT License, see [LICENSE](LICENSE).
