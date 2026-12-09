# Translations

Each UI language has one file here (`en.json`, `bn.json`, `ar.json`, `hi.json`, `id.json`,
`ml.json`, `ta.json`, `te.json`). `en.json` is the reference: every key in it must exist in
the others. A missing key shows the key name itself in the app.

`help/{lang}.json` holds the Settings › Help guide. All help files must have the same
sections and the same number of items in each section.

## Review status

| Language   | Status |
|------------|--------|
| English    | Reference |
| Bangla     | Reviewed by a native speaker |
| Arabic     | Machine-assisted, needs native review |
| Hindi      | Machine-assisted, needs native review |
| Indonesian | Machine-assisted, needs native review |
| Malayalam  | Machine-assisted, needs native review |
| Tamil      | Machine-assisted, needs native review |
| Telugu     | Machine-assisted, needs native review. Ramadan duas (`RDua_*`) and the daily duas were converted from Devanagari to Telugu script and should be checked first. |

Religious terms (salah names, jamaat, adhkar, qada) follow the usual Muslim usage of each
language rather than a literal translation; keep that when editing.

## Conventions

- Keep `{0}`, `{1}` placeholders and their order meaning intact.
- Short countdown units (`Unit_Hour_Short`, `Unit_Min_Short`, `Unit_Sec_Short`) must stay
  one or two letters, or the countdown gets clipped.
- Do not put digits in translations; the app localizes numbers itself (Bangla digits for
  Bangla, clock-style countdowns for Arabic).
