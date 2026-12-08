# Interchange Architect UI

This is the game's React panel and toolbar button. The game supplies React and the `cs2/*` APIs; the bundle doesn't ship a second React runtime. Toolchain versions are pinned in `package.json` and `package-lock.json`.

From this directory:

```powershell
npm ci
npm run build
npm run typecheck
npm test
npm run lint:css
```

The output is `build/InterchangeArchitect.mjs`, `build/InterchangeArchitect.css` and hashed icons under `build/images/interchangearchitect/`. CSS class names carry the `ia_` prefix. CSS lint runs during webpack and rejects what the game's UI engine doesn't support. Dimensions use the game's `rem` units.

After `npm ci`, `dotnet build InterchangeArchitect.sln -c Release` also runs webpack with `INTERCHANGE_ARCHITECT_UI_OUT` set to the C# project's output folder. Neither build installs anything. Without `node_modules`, or with `-p:SkipUI=true`, the C# build skips the bundle with a warning.

After a Release build, `pwsh -File tools/check-panel-json.ps1` checks the compiled C# JSON writers without starting the game.

## Binding contract

Group: `InterchangeArchitect`. Value: `state`, a `ValueBinding<string>` carrying JSON, written by `src/InterchangeArchitect/Panel/PanelSystem.cs` and read by `src/lib/state.ts`. `readState` never throws and clamps every field, so a missing binding or broken JSON reads as a closed tool. A change to the contract touches `PanelSystem.cs`, `src/lib/state.ts` and `tests/state.test.cjs` together.

| Field | Type | Meaning |
|---|---|---|
| `stage` | string | `Closed`, `Drawing`, `Planning`, `Planned`, `Building`, `Built` or `Failed` |
| `corners` | number | Corners placed, 0-1000 |
| `areaClosed` | boolean | The area is closed |
| `areaSquareMetres` | number | The area's size |
| `openEnds` | number | Open road ends found in the area, 0-10000 |
| `endsLine` | string | What the ends make, e.g. "4 open ends: two highways crossing at 72°" |
| `summary` | string | The tool's result in plain words (the status line once the area is closed) |
| `label` | string | The shown design's nearest named type, e.g. "Trumpet B" |
| `reason` | string | One line: why this design |
| `description` | string | What the design is made of |
| `design`, `designs` | number | The shown design (1-based, 0 = none) and how many Next design cycles through, 0-1000 |
| `ramps`, `bridges`, `levels` | number | The shown design's counts, 0-10000 |
| `progress` | number | 0-1 while building |
| `canBuild` | boolean | Build would start |
| `canRemove` | boolean | There is a last interchange to remove |
| `removeSummary` | string | What Remove last interchange would take away |
| `report` | string[] | The last build's or removal's report, in plain words |
| `warning` | string | One warning shown apart (e.g. Traffic mod lane connections); empty when none |
| `messages` | string[] | Things the player should know |
| `discord` | boolean | A Discord link is set, so its buttons show |
| `picking` | boolean | The player clicks the roads to join (true, the default) rather than drawing an area |
| `picked` | number | Open road ends picked, 0-10000 |
| `roomMetres` | number | How much further out the area should reach for more turns to fit, 0-10000 m; 0 hides Make it bigger |
| `roomLine` | string | That in words, e.g. "Every turn fits with the area about 120 m further out." |
| `laneEnd` | string | Lanes by hand: the road end on show, e.g. "From the west"; empty hides the Lanes section |
| `laneEndLanes` | number | Its lanes in, 0-100 |
| `laneWays` | object[] | Its ways through, left turns first: `words` (e.g. "Left to the north") and `lanes` the player gave it, 0-100 (0 = the planner's choice); at most 100, empty words dropped |
| `picker` | object | The design picker, below |
| `settings` | object | `panelX` and `panelY` (the panel's top-left corner as a fraction of the screen, -1-1, below 0 for its usual place), `panelCollapsed`; `priority` (one of `Balanced`, `TrafficFlow`, `Looks`, `Compact`, `Cheapest`, `LowProfile`, `Quiet`, `FitsTheLand`, `RoomToGrow`, `Safety`; anything else reads as `Balanced`), `size` (0 Compact to 1 Realistic, 0.5 by default), `shapeGround` (true by default), `anarchy` (false by default) |

| Trigger | Argument | Does |
|---|---|---|
| `toggleTool` | none | Opens or closes the tool |
| `close` | none | Closes the tool |
| `clearArea` | none | Clears the area (Ctrl+Z brings it back) |
| `undo` | none | Undoes the last change to the area |
| `build` | none | Builds the shown design |
| `removeLast` | none | Removes the last interchange built |
| `nextDesign` | none | Shows the next design, back to the first after the last |
| `growArea` | none | Grows the area by `roomMetres` on every side and re-plans (undoable) |
| `setPicking` | boolean | Picks roads (true) or draws an area (false); starts again (undoable) |
| `stepLaneEnd` | number | Shows the next (above 0) or previous road end in the Lanes section |
| `setWayLanes` | number, number | Gives way `n` of `laneWays` that many lanes (0 = the planner's choice, clamped to the road's lanes) and re-plans |
| `setPriority` | string | One of the ten priority names; re-plans |
| `setSize` | number | 0-1 in steps of 0.1, sent once when a drag ends; re-plans |
| `setShapeGround` | boolean | Shape the ground on or off; re-plans |
| `setAnarchy` | boolean | Anarchy on or off; re-plans |
| `setPanelPlace` | number, number | Saves the panel's place; below 0 puts it back |
| `setPanelCollapsed` | boolean | Folds or unfolds the panel |
| `openLink` | `bug` or `discord` | Opens that link; any other key does nothing |
| `pickDesign` | string | `""` for Auto, `family:<name>` for a listed family, `saved:<name>` for a saved design; anything else does nothing. Plans again |
| `editDesign` | string | Changes the design on show and plans exactly that here: `turn <n> <form>` (0-based, a form from `choices`), `collectors on` or `off`, `levels <n>` (0 for any) |
| `saveDesign` | string | Saves the design on show under the name (trimmed, one line, at most `longestName` characters; empty takes the first free "My design N"); the same name replaces |
| `deleteDesign` | string | Deletes that saved design; deleting the pick goes back to Auto |

The `picker` object. A new area starts on Auto. Saved designs are recipes (each turn's kind of ramp, collector roads, the most
levels), kept in `ModsData/InterchangeArchitect/Designs.txt` (one per line: name, a tab, the recipe's words), so they fit any
site of their kind in any city.

| Field | Type | Meaning |
|---|---|---|
| `pick` | string | `""` (Auto), `family:<name>`, `saved:<name>`, or `edit` (the editor's changes) |
| `options` | object[] | Every named family, then the saved designs, at most 500: `name`, `group` (the kind of site, `Custom` for saved ones), `also` (other words to search by), `saved`, `applies` (made for this kind of site), `fits`, `squeezed` (fits only with the shortest ramps), `reason` (why it doesn't fit; empty when it does) |
| `failed` | string | Why the pick can't be built here; empty when it can |
| `others` | string[] | Up to 3 family names to try instead (with `failed`, ones that fit; with `cramped`, a roomier one) |
| `cramped` | string | Why the pick would look cramped here (squeezed, or more levels than real ones of its family); it can still be built |
| `canSave`, `custom`, `canEdit` | boolean | The design on show can be saved; it is no named type; it can be changed |
| `turns` | object[] | The design's turns, at most 8: `label` (e.g. "From the west to the north") and `form` (`Loop`, `Flyover`, `Sweep`, `Windmill`, `Diagonal` or `Both`; others are dropped) |
| `choices` | object[] | The forms a turn may take: `form` and its `label` (e.g. "Sweeping flyover") |
| `collectorsShown`, `collectors` | boolean | Collector roads can go with these turns, and are on |
| `levels`, `mostLevels` | number | The most levels the design may stack (0 for any) and the highest choice, 1-20 |
| `longestName` | number | The longest name Save keeps, 1-200 |
