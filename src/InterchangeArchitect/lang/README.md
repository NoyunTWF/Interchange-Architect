# Language files

Every `<locale>.json` in this folder is a language for the panel; the game only ever shows locales it supports, but a file for a locale added later keeps working. English and Chinese built-in tables live in
`src/InterchangeArchitect/Localization/Words.cs`; a JSON file here is merged on top of the English base, so a translator
only supplies the keys they translate.

## Shipped languages

| Locale | Language | Notes |
|---|---|---|
| `en-US` | English | source |
| `zh-HANS` | Simplified Chinese | full, including tooltips and help |
| `zh-HANT` | Traditional Chinese | full, including tooltips and help |
| `de-DE` | German | panel strings; tooltip bodies fall back to English |
| `es-ES` | Spanish | panel strings |
| `fr-FR` | French | panel strings |
| `it-IT` | Italian | panel strings |
| `ja-JP` | Japanese | panel strings |
| `ko-KR` | Korean | panel strings |
| `pl-PL` | Polish | panel strings |
| `pt-BR` | Brazilian Portuguese | panel strings |
| `ru-RU` | Russian | panel strings |

The non-Chinese translations were machine-assisted: corrections by native speakers are welcome and need no
code change, only the values in the matching file. Tooltip and help bodies not in a file fall back to English until a
translator adds them; design-family names are translated in every shipped language.

## Adding a language

1. Copy the base file:

   ```bash
   cp src/InterchangeArchitect/lang/en-US.json src/InterchangeArchitect/lang/ja-JP.json
   ```

   The file name is the game's locale id: `en-US`, `zh-HANS`, `ja-JP`, `ko-KR`, `ru-RU`, `de-DE`, `fr-FR`, `es-ES`,
   `it-IT`, `pl-PL`, `pt-BR`, `zh-HANT`.

2. Translate only the values, never the ids, and keep the `{0}` placeholders (a translation may use fewer of them, in
   a different order; it must not use a number the English text does not use):

   ```json
   {
       "IA.Build": "建造",
       "IA.Msg.TrafficEnds": "交通模组：这些道路端中有 {0} 个已有你自定义的车道连接或优先级。"
   }
   ```

3. Check it:

   ```bash
   pwsh -File tools/check-l10n.ps1
   ```

   It reports broken JSON, duplicate ids, English values with CJK characters, ids used by the code with no word,
   values that no longer match `Words.cs`, and placeholders a translation uses but the English text does not. It does not
   measure coverage.

4. Open a pull request with the one new file.

## Rules

| Rule | Why |
|---|---|
| Ids never change | They are the contract between the code, the tables and every translation |
| Values are strings, no comments | The file is a flat JSON object |
| Placeholders `{0}`, `{1}`… | The game table formats them; do not add format specifiers like `{0:0.0}` |
| Missing keys | Fall back to English, and then to the id; nothing breaks |
| `IA.Tip.*` / `IA.Help.*` | Their English text is in the panel code (`tips.tsx`, `DesignPicker.tsx`); the language files carry only translations |

## Fallback order

The game table for the active locale (English base + this locale's file), then the built-in English table, then the id.

## Maintenance

- The built-in tables in `Words.cs` are the source for the shipped `en-US.json`, `zh-HANS.json` and the panel fallback
  table. After editing `Words.cs`, regenerate them:

  ```bash
  pwsh -File tools/regen-lang.ps1
  ```

- `tools/regen-lang.ps1` fails on duplicate ids; `tools/check-l10n.ps1` cross-checks ids and placeholders.
