# Credits

Interchange Architect is made by **[TevBenji](https://github.com/TevBenji)** and released under the
[GNU General Public License v3.0](LICENSE).

## Projects this mod builds on

| Project | Author | Licence | What it contributed |
|---|---|---|---|
| [Placemaker](https://github.com/jackwrichards/placemaker) (commit `e654b32`) | jackwrichards | GPL-3.0 | Net course and delete definitions, the invisible build tool, the road-cull crash guard, the world snapshot pattern, the test runner's new city and camera, and the panel's UI plumbing |
| ParkManager | tomkpunkt | GPL-3.0 | The net course definition pattern, credited through Placemaker |
| Grid Road Generator | Ti4goc | GPL-3.0 | Course positions and UI registration patterns, credited through Placemaker |
| [CS2-NetworkTools](https://github.com/lucarager/CS2-NetworkTools) | Luca Rager | MIT | The lookup of the game's own UI components, credited through Placemaker |
| [Stepped Streets](https://github.com/TevBenji/Stepped-Streets) | TevBenji | GPL-3.0 | The area tool (drawing, reshaping, undo, the right-click gesture), planning on a worker thread, the preview, the build and removal steps, the settings and the publishing script |
| [Footbridge Builder](https://github.com/TevBenji/Footbridge-Builder) | TevBenji | GPL-3.0 | Raised pieces (each end's own elevation, forced elevation, the game's own pricing), the panel that moves and folds, the hotkey listener |
| [Big City Performance](https://github.com/TevBenji/Big-City-Performance) | TevBenji | GPL-3.0 | The crash check, the Options page's Help buttons and the start-up registration that names what failed |
| [Road Builder](https://github.com/JadHajjar/RoadBuilder-CSII) | JadHajjar | MIT | Road Builder by JadHajjar (MIT): its code showed how Road Builder roads are made; Interchange Architect reads them and asks Road Builder for matching ramps. No code is copied (`src/InterchangeArchitect/Build/RoadBuilderRamps.cs` calls its public methods only when it is installed) |
| [section2change](https://github.com/zilianli/section2change) | Ifliz (zilianli) | MIT | The idea of named height limits for crossings and of keeping bridge pillars off the roads below (`src/InterchangeArchitect.Core/Design/Standards.cs` keeps its notice; the values themselves were measured again in game) |

## Adapted files

All from [Placemaker](https://github.com/jackwrichards/placemaker) by jackwrichards, GPL-3.0, commit `e654b32`, by way of
Stepped Streets and Footbridge Builder.

| File | Adapted from | What changed |
|---|---|---|
| `src/InterchangeArchitect/Build/NetBuildSystem.cs` | The net course path of `Game/Build/BuildService.Emit.cs`, including `Elevate` | Road prefabs by entity (Road Builder stand-ins waited for), each end's own elevation and the forced-elevation flags, ends joined to existing nodes, nothing applied when the game refuses a piece bar a short allow list, what was built told by the entities that appeared |
| `src/InterchangeArchitect/Build/RemoveBuildSystem.cs` | The delete definitions of `Game/Suite/SuiteFixture.cs` and the clearing in `BuildService.Owner.cs` | A standalone removal of edges and loose nodes, in batches, counting what is gone; a city road end the build merged is built back on its old line in the same Apply |
| `src/InterchangeArchitect/Build/BuildToolSystem.cs` | `Game/Build/BuildToolSystem.cs` and the tool hand-off in `BuildService.cs` | Own activation, one Clear at the start, previous-tool restoration |
| `src/InterchangeArchitect/Build/TerrainBuildSystem.cs` | The terraform brush path of `Game/Build/BuildService.Terrain.cs` | A standalone system shaping the ground to a finished target raster pass by pass, with the brush calibration and its rollback; no dabs, water or zoning |
| `src/InterchangeArchitect/Build/TerraformRaster.cs` | `Core/Terrain/TerraformRaster.cs` and the rollback strength of `TerraformApplyMath.cs` | Only the shift-pass parts, made from the planner's ground or from heights read back for an undo |
| `src/InterchangeArchitect/Build/TerrainCullGuard.cs` | `Game/Build/TerrainCullGuard.cs` | Copied; namespace and log lines changed |
| `src/InterchangeArchitect/Panel/PanelSystem.cs` | The JSON binding and trigger pattern of `Game/UI/PlacemakerUISystem.cs` | One state value with the area and its open road ends; the panel's place and fold |
| `src/InterchangeArchitect/InterchangeArchitect.csproj` | `Placemaker.csproj` | Standalone game references and the UI bundle step |
| `src/InterchangeArchitect.UI/src/components/ToolbarButton.tsx` | `UI/src/components/ToolbarButton.tsx` | Own icon and toggle; sits beside other mods' buttons without moving them |
| `src/InterchangeArchitect.UI/src/lib/*` (`vanilla.ts`, `bindings.ts`, `errorBoundary.tsx`, `tips.tsx`), `src/index.tsx`, `types/*.d.ts`, `webpack.config.js`, `tools/css-lint.js`, `tools/css-presence.js` | The matching Placemaker UI files | Trimmed to this mod's panel; credits Grid Road Generator and CS2-NetworkTools |

Every adapted file keeps its original header and adds a line naming its source and what changed:
`Adapted from Placemaker (jackwrichards, GPL-3.0). Modified by TevBenji, <date>: <changes>.`

## Original work

Original work by TevBenji (2026), GPL-3.0: the open-end reading (`src/InterchangeArchitect/Tool/SiteSnapshot.cs`), the build
gate's allow list and the checks of what was built (`src/InterchangeArchitect/Build/BuildChecks.cs`, `AfterBuildCheck.cs`), the
planner (`src/InterchangeArchitect.Core/`: the design grammar, ramp placement, levels, grading, pieces, rules, scoring and
labels; its ground grading follows the approach of Stepped Streets' graded ground), the tool, preview, settings, crash check
and panel, and the icon.

The planner's realism score compares designs with ranges measured on about 400 real interchanges in ten countries.
Contains information from OpenStreetMap, © OpenStreetMap contributors, available under the Open Database Licence (ODbL)
(https://www.openstreetmap.org/copyright). The measured table is compiled into `src/InterchangeArchitect.Core/Design/RealRanges.cs`.

The planner's design numbers come from published road design manuals (Caltrans Highway Design Manual chapter 500, WSDOT
Design Manual chapter 1360, DMRB CD 122 under the Open Government Licence, the German RAA 2008), cited where they are used.

## Game data

Cities: Skylines II, its assets and its modding API belong to Colossal Order and Paradox Interactive. Interchange Architect
is an independent mod and is not made or endorsed by them.
