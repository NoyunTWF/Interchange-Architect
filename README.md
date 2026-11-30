# Interchange Architect

<img alt="Status" src="https://img.shields.io/badge/status-in%20development-d97706">
<img alt="Version" src="https://img.shields.io/badge/version-0.1.0-1f6feb">
<img alt="Game version" src="https://img.shields.io/badge/Cities%3A%20Skylines%20II-1.6-0e7490">
<a href="LICENSE"><img alt="Licence" src="https://img.shields.io/badge/licence-GPL--3.0-c2410c"></a>

A Cities: Skylines II mod that designs and builds a highway interchange for you.

> **In development.** It designs, builds and removes interchanges in a test city, and isn't on Paradox Mods yet.

## The idea

Building a good interchange by hand takes hours of careful ramp work, and often other mods. **Interchange Architect will
do it for you.** Click the highways you want to join. The mod reads each open end: where it is,
which way it points, how high it sits, how many lanes come in and go out. It then works out the best interchange for those
ends with engineering rules and a score, shows it as a preview, and builds it with the game's own roads when you press
**Build**.

- Any angle, on hills, for left- or right-hand traffic, with highways that don't line up
- One-way highways that only leave or only arrive, joined as roads of their own
- Railways and paths woven through: tracks keep their own line and pass under highways in tunnels and cuttings, paths cross
  ramps on footbridges or through underpasses, bus and bike lanes carry on
- Streets too: where only streets meet, a street flyover, an underpass in a cutting or a two-level roundabout, built of
  ordinary streets that keep their bus and bike lanes and pavements
- Curves that ease in and out like real ramps, with no kinks where the pieces meet
- Your own Road Builder roads kept as they are
- No other mods needed, Anarchy included
- An undo for the last build
- Simple to use: click the roads, look, build

The planner picks the design and names it (trumpet, parclo, cloverleaf, turbine, stack and more); you can also pick a type
yourself, or change a design and save it as your own.

## How to use it

1. Open the tool with **Ctrl+Shift+J** or its button in the toolbar.
2. Click each road to join, or click once on the ground near the gap to pick up every open road end there. Click a road
   again (or right-click near its end) to leave it out, **Ctrl+Z** to undo, **Esc** to let go of them all and again to close
   the tool. The mod works out the area the design needs round those ends and shows it on the map. Click a highway that
   already meets another at grade and the mod picks that junction: the interchange replaces it, and Remove puts it back.
   **Draw an area instead** in the panel lets you click corners round the ends yourself: then the design must fit inside your
   area, and every open end in it is joined. Drag a corner or the middle of an edge to reshape it, right-click a corner to
   remove it.
3. The panel says what it found, for example "8 open ends: two highways crossing at 72°", and the map marks each end: green
   where traffic comes in, orange where it goes out, blue where it does both.
4. A moment later the design appears on the map, every piece at its planned height and coloured by level, with a ring where
   two roads cross, a line under each pillar, a dashed line over each tunnel and the ground it will reshape. The panel names it ("Turbine", "Trumpet",
   "Diamond") and says why it was chosen. **Next design** shows the next best. When your road ends are too close together
   for a proper interchange, the mod takes up the last stretch of each road inside your area and rebuilds it as part of the
   interchange: that stretch shows in red and the panel says so, for example "Rebuilds 420 m of Meadow Highway inside your
   area". It never takes up a piece with buildings, zoning, transit stops or another road joined to it. When a turn still
   doesn't fit, the panel says how much more room it needs ("Every turn fits with the area about 120 m further out") and
   **Make it bigger** grows the area by that much and designs again. With picked roads the mod does that by itself.
5. **Lanes** shows one road end's lanes at a time, left to right. Give a way through its own number of lanes and the design
   splits the road there: the wide road ends and narrower roads carry on side by side. **Auto** leaves it to the planner.
6. **Priority** says what matters most (Balanced, Traffic flow, Looks, Compact, Cheapest, Low profile, Quiet, Fits the land,
   Room to grow, Safety), **Size** goes from compact to full real-world lengths, and **Shape the ground** cuts and fills so
   ramps sit on the ground instead of tall bridges. Each change designs again.
7. **Build**. The ground is shaped first, then every road goes in at once through the game's own road tools. If the game
   refuses any part, nothing is built and the panel says what and where. Afterwards the panel reports what it checked:
   every piece built, no ramp joined to a road it should cross, every crossing high enough, every way through drivable.
8. **Remove last interchange** takes away exactly what the build made, puts your road ends and any stretch it rebuilt back
   as they were, and puts the ground back.

**Design type** at the top of the Design section is Auto by default: the planner picks the best design for the site. Open
it to choose one yourself from every named design (trumpet, directional T, diamond, parclo, single-point, diverging
diamond, dumbbell, cloverleaf, cloverstack, turbine, windmill, clovermill, diverging windmill, stack,
pretzel, street flyover, two-level roundabout and more), with a search box. The ones that fit come
first; the others are greyed with a short reason. Pick one and the planner designs exactly that type for your site. If it
can't be built there, the panel says why and offers the ones that fit with one click; if it would look cramped, it says
so and you can still build it. **Change this design** sets each turn to a loop, a flyover or a windmill ramp, collector roads, and the most
levels, and **Save** keeps it under a name in the Custom part of the list. Saved designs keep their parts, not their shape,
so they fit any site of the same kind in any city. A new area starts on Auto again.

If your highways are Road Builder roads and Road Builder is installed, the ramps are made in the same style. If you use the
Traffic mod, the panel warns you when building would reset lane connections you set on those road ends or on a stretch it
rebuilds.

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
| `src/InterchangeArchitect` | The mod: the tool, the preview, the build and its checks, removal and the settings |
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
