# EasyWeld

A server plugin for Space Engineers 1, for dedicated servers that run [Magnetar](https://github.com/CometWorks/magnetar).

When a player welds a block by hand and the suit has the ore but not the components, the welder makes them on the spot.
Blocks can be placed with nothing but ore and a welder in the suit, too. Players install nothing.

- [What it does](#what-it-does)
- [Known limits](#known-limits)
- [Installing](#installing)
- [Settings](#settings)
- [When something is wrong](#when-something-is-wrong)
- [Building](#building)
- [How the code works](#how-the-code-works)
- [License](#license)

## What it does

**Welding.** Components in the suit are used first. The welder in hand makes what is still missing from ore, straight
into the block, as far as the ore goes. If there is too little ore, it goes into the parts the block needs next.

| Welder | Adds |
|---|---|
| Welder | Steel Plate, Interior Plate, Construction Comp., Girder, Small Steel Tube, Large Steel Tube |
| Enhanced Welder | Motor, Computer, Display |
| Proficient Welder | Bulletproof Glass, Solar Cell, Power Cell |
| Elite Welder | Radio-comm Comp., Detector Comp. |

Each welder also makes everything the ones above it can.

**Placing.** The game only lets a player place a block with its first component in the suit, and checks that on the
player's own computer. So while the player holds a block or a welder, the server keeps one of each component that blocks
start with in the suit. A used one is replaced at once, or when the welder stops if it is working. Without mods those are
Steel Plate, Interior Plate, Construction Comp., Girder and Small Steel Tube, and Bulletproof Glass from the Proficient
Welder on. Components from mods join them when they are in a welder's list. While holding a block, the best welder in the
suit decides what can be made. Without a welder in the suit, nothing is made.

**Cost.** The ore a refinery and an assembler would need on that server, times the Ore Cost setting. At the default of 1.5
and 3x assembler efficiency, a Steel Plate costs 15 Iron Ore.

Ship welders, welders from mods and creative mode work as they do without the plugin.

## Known limits

- The player's game does not know about the ore, so it can show a missing component for a moment at the start of a weld.
- A player who places blocks very quickly can be faster than the server makes the next part.
- A completely full suit may have no room for a part.
- On a block that waits for an ore the player lacks, every new pull of the trigger can put one of each part kept in the suit
  into a later step.
- A player can put the parts that are kept ready into a container and gets new ones for ore, without a refinery or an assembler.

## Installing

It needs a Space Engineers 1 dedicated server started with Magnetar.

1. [Build the plugin](#building). Use the `net10.0` version for MagnetarInterim and the `net48` version for MagnetarLegacy.
2. Stop the server.
3. Copy `EasyWeld.dll` to `Local\EasyWeld\` in the Magnetar config folder. That is the folder given with `-config`. Without
   it, it is the `Magnetar` folder next to the launcher, or with `-useHome` `Magnetar\Magnetar` in the user's application
   data folder (`%APPDATA%` on Windows, `~/.config` on Linux).
4. Enable it in `Profiles\Current.xml` in the same folder by adding its file name to `Local`:

   ```xml
   <Local>
     <string>EasyWeld.dll</string>
   </Local>
   ```
5. Start the server. The server log shows `[EasyWeld] ... Loaded`, and `EasyWeld.cfg` appears in the server's data folder.
   On a server run by Quasar, the line is in JSON instead, with `"plugin":"EasyWeld"` and `Loaded`.

### Removing it

Take the entry out of the profile and restart the server. The plugin adds nothing to the world, so saves are not affected.
Components it made are normal components.

## Settings

Change them in Quasar, where they apply at once, or in `EasyWeld.cfg` in the server's data folder, where they apply after a
restart. The file only holds settings that differ from the defaults. The others are in it as comments. A setting with a
misspelled name in the file is ignored without a message.

A Quasar cluster has one set of settings for all its nodes. Changes there apply with the next cluster update, and
`EasyWeld.cfg` is not used.

| Setting | Default | What it does |
|---|---|---|
| `Enabled` | `true` | Turns the plugin on or off |
| `OreCost` | `1.5` | Ore cost compared with a refinery and an assembler, from 0.1 to 100 |
| `Welder` | Steel Plate, Interior Plate, Construction Comp., Girder, Small and Large Steel Tube | What every welder can make |
| `EnhancedWelder` | Motor, Computer, Display | What the Enhanced Welder adds |
| `ProficientWelder` | Bulletproof Glass, Solar Cell, Power Cell | What the Proficient Welder adds |
| `EliteWelder` | Radio-comm Comp., Detector Comp. | What the Elite Welder adds |

### Example

Ore costs the same as in a refinery and an assembler, and the Elite Welder also makes metal grids:

```xml
<?xml version="1.0" encoding="utf-8"?>
<EasyWeldConfig>
  <OreCost>1</OreCost>
  <EliteWelder>
    <string>RadioCommunication</string>
    <string>Detector</string>
    <string>MetalGrid</string>
  </EliteWelder>
</EasyWeldConfig>
```

A list in the file replaces the default list, so name every component it should hold.

### Ore cost

Ore per component = ingots in the recipe / assembler efficiency of the server / ingots the refinery makes from one ore x
`OreCost`. That is the price with a Refinery without upgrade modules.

A part taken apart gives back its ingots. Below an `OreCost` of 1 that is more than a Refinery makes from the ore the part cost.
A Basic Refinery only makes 70% as many, so players who have no better one already gain ingots below about 1.43. Refineries
from mods can be worse still.

With the default settings and 3x assembler efficiency:

| Component | Subtype | Ore |
|---|---|---|
| Steel Plate | `SteelPlate` | 15 Iron |
| Interior Plate | `InteriorPlate` | 2.14 Iron |
| Construction Comp. | `Construction` | 5.71 Iron |
| Girder | `Girder` | 4.29 Iron |
| Small Steel Tube | `SmallTube` | 3.57 Iron |
| Large Steel Tube | `LargeTube` | 21.43 Iron |
| Motor | `Motor` | 14.29 Iron, 6.25 Nickel |
| Computer | `Computer` | 0.36 Iron, 0.14 Silicon |
| Display | `Display` | 0.71 Iron, 3.57 Silicon |
| Bulletproof Glass | `BulletproofGlass` | 10.71 Silicon |
| Solar Cell | `SolarCell` | 3.75 Nickel, 4.29 Silicon |
| Power Cell | `PowerCell` | 7.14 Iron, 2.5 Nickel, 0.71 Silicon |
| Radio-comm Comp. | `RadioCommunication` | 5.71 Iron, 0.71 Silicon |
| Detector Comp. | `Detector` | 3.57 Iron, 18.75 Nickel |

At 1x efficiency everything costs three times as much. A part that only the Prototech Assembler makes, `PrototechPanel`, costs the
same on every server, as that assembler ignores the efficiency. The same goes for assemblers from mods that do so, and for parts
that only a Survival Kit makes and whose recipe holds ore.

### Component lists

In Quasar, type part of a component's name or subtype in a list and pick it. The search finds every component of the running
game that can be made from ore, mods included, and shows the first 50. It needs Magnetar 2.4.3.14 and Quasar 1.8.1 or newer,
and finds nothing until the world has loaded.

In the file, or without the search, use the component's subtype, with the same capitals. A component belongs to the first
welder that lists it, and every better welder can make it too.

These vanilla components can be added: `MetalGrid`, `Thrust`, `Reactor`, `GravityGenerator`, `Medical`, `Explosives`,
`Superconductor`, `Canvas` and `PrototechPanel`. The others are skipped. Most Prototech components need Prototech Scrap, which
has no ore, and no block makes Prototech Frames, plushies or Zone Chips.

Components from mods work when every ingot in the recipe has an ore with the same subtype, and the game's `Ingots` blueprint
class has a refinery recipe that makes the ingot from that ore alone. A recipe that needs another component doesn't work.
When a mod adds a second recipe for a component, the one marked as primary counts, and recipes that no block can use, or only one
that players can't build, never do.

The lists also decide which blocks players can place from ore. A block can only be placed with its first component in the suit,
so the plugin keeps one of each listed component that a block starts with ready there. `SteelPlate`, `InteriorPlate`,
`Construction` and `Girder` cover nearly all vanilla blocks. For a block from a mod, add its first component to a list. Every
such component takes some room and ore in the suit. A component that a mod turns into a block item in the inventory is not
kept ready.

## When something is wrong

| What you see | Meaning |
|---|---|
| No line from EasyWeld in the log | The plugin is not enabled, or the wrong build was copied |
| `'Name' is skipped: no block makes a component with that subtype` | A name in a component list is misspelled, its mod is not loaded, or no assembler or other block that players can build has a recipe that makes that component alone |
| `'Name' is skipped: its recipe can't be traced back to ore` | Part of the recipe has no ore with a refinery recipe, or a mod's odd amounts would make the part free. See [Settings](#component-lists) |
| `OreCost ... is not between 0.1 and 100, using ...` | Correct `OreCost` in the settings file and restart the server, or set it in Quasar |
| `Could not read ... EasyWeld.cfg. EasyWeld is off. ...` | The settings file has an error, or another program had it open. Repair it and restart the server, or turn the plugin on in Quasar. Any change there replaces the file and keeps the old one as `EasyWeld.cfg.bak` |
| `Could not save ... EasyWeld.cfg, ...` | Another program has the settings file open, or the server may not write to it. The plugin tries again every ten seconds and logs when it worked |
| `Could not list the components for the settings` | The search box in Quasar finds nothing until a setting is changed or a world is loaded. Subtypes can still be typed, and welding is not affected. The error follows it in the log |
| `EasyWeld is off until the server restarts` | Something failed, for example after a game update. Welding goes on as in the plain game. The error follows it in the log |

## Building

Needs:
- the .NET 10 SDK
- the Space Engineers dedicated server, or the game, for its assemblies
- a Magnetar install, for `PluginSdk.dll`

Create `Directory.Build.props.user` next to `Directory.Build.props`. Git ignores it:

```xml
<Project>
  <PropertyGroup>
    <Dedicated64>D:\DedicatedServer\DedicatedServer64</Dedicated64>
    <Magnetar>C:\Users\you\AppData\Roaming\Magnetar</Magnetar>
  </PropertyGroup>
</Project>
```

Then:

```
dotnet build EasyWeld.sln -c Release
dotnet test Tests -c Release
```

| Output | For |
|---|---|
| `ServerPlugin\bin\Release\net10.0\EasyWeld.dll` | MagnetarInterim |
| `ServerPlugin\bin\Release\net48\EasyWeld.dll` | MagnetarLegacy, only built on Windows |

Game and Magnetar files are never copied into the plugin's output. The tests get a copy next to them, about 60 MB for each .NET
version, which Git ignores.

Build against the Magnetar version the server runs. With 2.4.3.14 or newer the settings get the component search box, and that
build is not for older versions. A build against an older version has no search box.

### Tests

The tests cover the ore costs, the welder lists, saving and loading the settings, and that the patch fits the installed game.
On Windows they run on .NET Framework 4.8 and .NET 10, as the plugin does. The test of the search box is skipped when the
installed Magnetar has none. They don't start a server. Try a change on a test server too, and placing blocks with a game
client, as the check for that runs on the player's computer.

`LiveTest` checks the plugin on a real headless server in Docker, without a player. It needs the .NET 10 SDK, Docker, bash,
and a folder with the server's `DedicatedServer64` and `Content`, which are only read:

```
bash LiveTest/run.sh <server folder> <new run folder>
```

The script builds `LiveTest`, a plugin that does the checks, and sets up everything else in the run folder: the settings from
`LiveTest/Server`, the plugin's source, which Magnetar builds as it does for players, and `LiveTest/TestMod`, a small mod with
its own ore, components and blocks. Magnetar downloads its own helper plugins from GitHub, always their current version, and
they run in the container, which can reach the network. The server shows up on Steam while it runs. Nobody can join it, as its
random password hash is only in the run folder. On Windows, use a run folder in your user folder when others use the
computer. The script prints the results and fails when a check fails. Its first lines list what else can be set. The checks
change the world and the settings, so `LiveTest` does nothing on a server that the script didn't start.

The live test runs MagnetarInterim. MagnetarLegacy only runs on Windows, so try the plugin on such a server by hand.

### Version

Change it in both places:
- `Version` in `Directory.Build.props`, used by local builds
- the assembly attributes in `ServerPlugin/Plugin.cs`, used when Magnetar builds the plugin from source

### Publishing

`EasyWeld.xml` is the MagnetarHub descriptor. Set `RepoId` and `Commit`, then copy it to the `Plugins` folder of the
magnetar-hub repository. Never change `Id`.

## How the code works

| File | Job |
|---|---|
| `ServerPlugin/Plugin.cs` | Starts with the server, loads the settings, calls the parts below from the game's update |
| `ServerPlugin/EasyWeldConfig.cs` | The settings. Quasar builds its editor from the attributes |
| `ServerPlugin/OreRecipe.cs` | The ore cost of one component |
| `ServerPlugin/ConversionTable.cs` | What each welder can make. Built when a world loads and again when a setting changes |
| `ServerPlugin/ComponentCatalog.cs` | The components that can be made from ore, for the search box in Quasar |
| `ServerPlugin/BuildOrder.cs` | The order in which a block's missing components are made |
| `ServerPlugin/SuitCrafter.cs` | Takes ore from the suit and makes components |
| `ServerPlugin/Patches/StockpilePatch.cs` | The only patch on the game |

- **Welding.** The patch runs after `MySlimBlock.MoveItemsToConstructionStockpile`, which moves components from the suit into
  the block. It makes what is still missing in the order the block is built. It does nothing when another plugin stopped the
  game's method, for example to protect a grid.
- **Placing.** A player's own game refuses to place a block without its first component, and tells the server nothing. So six
  times a second the plugin gives players who hold a block or a vanilla welder one of each such component they lack. It makes
  none while the welder is working, as the game would put them into the block's last steps and use up ore it needs first.
- **Recipes.** They come from the running game, so changes by mods count. Each ingot is priced in the ore with the same name.
- **Search box.** Quasar asks for results from its own thread, so the search only reads a list that never changes once built.
  The code is inside `#if PLUGIN_SDK_1_3`, which is only defined for Magnetar versions that have the search.
- **Errors.** An unexpected error while making components is logged once and turns the plugin off until the server restarts.
  Welding goes on as in the plain game. The ore of a component that is just being made for placing can be lost then.

After a game update, check that `MySlimBlock.MoveItemsToConstructionStockpile` and the private field `MySlimBlock.m_stockpile`
still exist. The test `TheGameIsPatchedUntilThePluginIsUnloaded` does that against the installed server files.

## License

[AGPL-3.0](LICENSE)
