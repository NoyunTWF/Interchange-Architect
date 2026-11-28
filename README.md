# Interchange Architect

<img alt="Status" src="https://img.shields.io/badge/status-in%20development-d97706">
<img alt="Version" src="https://img.shields.io/badge/version-0.1.0-1f6feb">
<img alt="Game version" src="https://img.shields.io/badge/Cities%3A%20Skylines%20II-1.6-0e7490">
<a href="LICENSE"><img alt="Licence" src="https://img.shields.io/badge/licence-GPL--3.0-c2410c"></a>

A Cities: Skylines II mod that designs and builds a highway interchange for you.

> **In development.** This version can draw an area and find the open road ends inside it. It doesn't design or build
> interchanges yet, and it isn't on Paradox Mods.

## The idea

Building a good interchange by hand takes hours of careful ramp work, and often other mods. **Interchange Architect will
do it for you.** Draw an area over the open ends of the highways you want to join. The mod reads each end: where it is,
which way it points, how high it sits, how many lanes come in and go out. It then works out the best interchange for those
ends with engineering rules and a score, shows it as a preview, and builds it with the game's own roads when you press
**Build**.

- Any angle, on hills, for left- or right-hand traffic
- Your own Road Builder roads kept as they are
- No other mods needed, Anarchy included
- An undo for the last build
- Simple to use: draw, look, build

Named types such as trumpet, parclo, cloverleaf, turbine and stack will only describe what the planner found; you don't pick
one from a list.

## What works now

1. Open the tool with **Ctrl+Shift+J** or its button in the toolbar.
2. Click corners on the map, then click the first corner to close the area. Drag a corner or the middle of an edge to
   reshape it, right-click a corner to remove it, **Ctrl+Z** to undo, **Esc** to clear the area and again to close the tool.
3. The panel says how many open road ends are in the area, and the map marks each one: green where traffic comes in,
   orange where it goes out, blue where it does both. The details of each end go to `InterchangeArchitect.log`.

## Found a bug?

Open an issue at https://github.com/TevBenji/Interchange-Architect/issues with a screenshot and your
`InterchangeArchitect.log`, from `%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\Logs`. Options,
Interchange Architect, **Report a bug** opens the page for you.

## Building from source

<img alt=".NET Framework 4.8" src="https://img.shields.io/badge/.NET%20Framework-4.8-512bd4?logo=dotnet&logoColor=white">
<img alt="C# 9" src="https://img.shields.io/badge/C%23-9-239120">
<img alt="Unity ECS" src="https://img.shields.io/badge/Unity-ECS-222222?logo=unity&logoColor=white">
<img alt="React" src="https://img.shields.io/badge/React-18-087ea4?logo=react&logoColor=white">
<img alt="TypeScript" src="https://img.shields.io/badge/TypeScript-5-3178c6?logo=typescript&logoColor=white">

**Requirements:** Windows, Cities: Skylines II, the .NET SDK 9 or later, and Node.js 18 or later. The mod targets
.NET Framework 4.8 with C# 9 and compiles against the game's own assemblies.

```powershell
git clone https://github.com/TevBenji/Interchange-Architect.git
cd Interchange-Architect/src/InterchangeArchitect.UI
npm ci
cd ../..
dotnet build InterchangeArchitect.sln -c Release
```

The build writes the mod, including the panel bundle, to `src/InterchangeArchitect/bin/Release`. If the game is not
installed under `D:\Steam`, point the build at it:
`-p:ManagedPath="<Steam library>\steamapps\common\Cities Skylines II\Cities2_Data\Managed"`. Building never installs the mod.

### Project layout

| Folder | What's in it |
|---|---|
| `src/InterchangeArchitect.Core` | The planner: pure C#, no game types, so it runs and is tested outside the game |
| `src/InterchangeArchitect` | The mod: the tool, the preview, the build plumbing and the settings |
| `src/InterchangeArchitect.UI` | The panel: React and TypeScript, bundled for the game's UI |
| `tools` | The Paradox Mods publishing script |

## More mods by me

- **[Big City Performance](https://mods.paradoxplaza.com/mods/166756/Windows)**: a million-person city runs at about normal speed instead of crawling.
- **[Footbridge Builder](https://mods.paradoxplaza.com/mods/166416/Windows)**: point at a road and it builds a pedestrian bridge that cims use.
- **[Stepped Streets](https://mods.paradoxplaza.com/mods/166090/Windows)**: draw an area on a hillside and it builds a whole neighbourhood.

## Credits

Interchange Architect is made by [TevBenji](https://github.com/TevBenji). The tool, panel, build steps and test plumbing
started from the same author's **[Stepped Streets](https://github.com/TevBenji/Stepped-Streets)**,
**[Footbridge Builder](https://github.com/TevBenji/Footbridge-Builder)** and
**[Big City Performance](https://github.com/TevBenji/Big-City-Performance)**. Parts of the build code are adapted from
**[Placemaker](https://github.com/jackwrichards/placemaker)** by jackwrichards, which in turn credits ParkManager by tomkpunkt,
Grid Road Generator by Ti4goc and CS2-NetworkTools by Luca Rager. The full, file-by-file account is in
[CREDITS.md](CREDITS.md).

## Licence

Released under the [GNU General Public License v3.0](LICENSE). Cities: Skylines II is a trademark of Paradox Interactive;
this is an independent mod, not made or endorsed by Paradox Interactive or Colossal Order.
