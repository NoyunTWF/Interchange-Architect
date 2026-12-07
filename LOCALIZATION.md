# Localization

The panel's words are ids (`IA.*`) in the game's own localization table. The panel asks the game for text by id through
`cs2/l10n`; the words live in `lang/<locale>.json` next to the mod, with built-in English and Chinese tables as the
fallback.

## What is translated

| Where | What |
|---|---|
| Panel chrome | title, section titles, row and stat labels, action buttons, design-picker label, search placeholder |
| Panel state | status line for every stage, keyboard/mouse hints, priority names and meanings, size wording, "N of M" design count |
| Tooltips | every row tooltip body and every section help text (`IA.Tip.*`, `IA.Help.*`) |
| Design names | the planner catalogue (trumpet, cloverleaf, parclo, turbine, stack, roundabout, …) via the explicit `lib/designNames.ts` map; a saved design keeps its own name |
| Picker and editor | band titles, "Auto: best for this site", "Changed design", "These fit:" / "Try instead:", "Nothing matches…", "Not a named type…", tooltips for design type / change / save / delete / turn / collector roads / levels |
| Mod messages | build-stage status lines, the two traffic-mod warnings, "not built" log lines stay English |
| Options page | settings name, tab, groups, key-binding label, the three option labels and descriptions |

## What is not translated, on purpose

The planner's generated sentences (summary, reason, description, ends/room lines, the picked-design advice text and
design names, saved designs' own names such as My design 1 and the Delete <name> tooltip header), log output, and a few aria-only labels. Translating those would need the planner to emit keys, which is
the separate discussion in issue #45.

## Where things live

| File | Responsibility |
|---|---|
| `Localization.cs` | the `en-US` / `zh-HANS` constants and the active locale |
| `Localization/Registry.cs` | registers every game locale: English base, Chinese for zh-HANS, then that locale's file; also the source for `WordsFor` |
| `Localization/Lookup.cs` | `Text(id, args)`: game table, then built-in English, then the id |
| `Localization/Render.cs` | formats plain argument values |
| `Localization/LangFile.cs` | reads `lang/<locale>.json`; a broken file is logged and skipped |
| `Localization/Words.cs` | built-in English and Chinese tables |
| `Settings/InterchangeSettings.cs` | the Options page labels, built from the tables for each locale |
| `lang/*.json` | shipped languages; `lang/README.md` explains adding one |
| `tools/regen-lang.ps1` | regenerates the JSON files and the panel's English fallback table from `Words.cs` |
| `tools/check-l10n.ps1` | checks ids, duplicates, placeholders, CJK in English and Words/JSON drift |

## Adding a label

1. Add its id and both words to `Localization/Words.cs`:

   ```csharp
   { "IA.Panel.SomeLabel", "Some label" },   // EnglishWords
   { "IA.Panel.SomeLabel", "某个标签" },     // ChineseWords
   ```

2. Regenerate the data and check it:

   ```powershell
   pwsh -File tools/regen-lang.ps1
   pwsh -File tools/check-l10n.ps1
   ```

3. In the panel, pass the id, not the English text:

   ```tsx
   <div>{t("IA.Panel.SomeLabel")}</div>
   ```

   C# uses `Localization.Text("IA.Panel.SomeLabel", args)`.

## Rules

- Ids are a public contract: add, do not rename.
- Placeholders are `{0}`, `{1}`…; English uses them consecutively, a translation may use fewer.
- `IA.Tip.*` and `IA.Help.*` carry only translations: their English text lives in the panel code (`tips.tsx`, `DesignPicker.tsx`) and is
  passed as the fallback.
- Tooltip bodies are looked up by the English label through `TIP_IDS`; a renamed label needs its map entry updated.
