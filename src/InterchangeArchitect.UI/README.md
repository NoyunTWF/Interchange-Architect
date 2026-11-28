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
| `stage` | string | `Closed`, `Drawing`, `Planning`, `Planned` or `Failed` |
| `corners` | number | Corners placed, 0-1000 |
| `areaClosed` | boolean | The area is closed |
| `areaSquareMetres` | number | The area's size |
| `openEnds` | number | Open road ends found in the area, 0-10000 |
| `summary` | string | The planner's result in plain words |
| `messages` | string[] | Things the player should know |
| `discord` | boolean | A Discord link is set, so its buttons show |
| `settings` | object | `panelX` and `panelY` (the panel's top-left corner as a fraction of the screen, below 0 for its usual place), `panelCollapsed` |

| Trigger | Argument | Does |
|---|---|---|
| `toggleTool` | none | Opens or closes the tool |
| `close` | none | Closes the tool |
| `clearArea` | none | Clears the area (Ctrl+Z brings it back) |
| `undo` | none | Undoes the last change to the area |
| `setPanelPlace` | number, number | Saves the panel's place; below 0 puts it back |
| `setPanelCollapsed` | boolean | Folds or unfolds the panel |
| `openLink` | `bug` or `discord` | Opens that link; any other key does nothing |
