# Client localization

Set `GSG_LANGUAGE=de-DE` before launching Console or Stride to override the
system UI language. Rebuild after editing data, or install files directly
in `localization/` beside the client executable. Translations are not part
of the multiplayer content hash. Clients may use different languages.

Each language directory contains flat JSON dictionaries in any number of
subdirectories. Keys are case-sensitive and unique within a language.
Lookup falls back from region to parent language to `en`. References like
`{@common.treasury}` resolve after merging, so even a fallback template
uses translated labels. Duplicate keys, broken references and cycles fail
when the client loads its catalog.

`LocalizationCatalog.Current.Format(key, values)` accepts named runtime
values, formatted using the selected culture. Values are never interpreted
as templates. [Narrative messages](../events/README.md) supply `{country}`,
`{economy.funds}` and `{population.total}` from saved arguments. Add
country names to `countries.json` using the stable country tag:

| Placeholder | Catalog key | Example |
| --- | --- | --- |
| `{country.tag}` | None (raw tag) | NOR |
| `{country}` or `{country.short}` | `country.NOR` | Norway |
| `{country.formal}` | `country.NOR.formal` | The Norwegian Empire |
| `{country.adjective}` | `country.NOR.adjective` | Norwegian |

Any other `{country.<form>}` looks up `country.<tag>.<form>` without code
changes. For example, define `country.NOR.funnyname` in `countries.json`
and use `{country.funnyname}` in an event to select the host's nickname.
Use `{@country.NOR.funnyname}` to always reference Norway's nickname instead.
`tag` and `short` are reserved. Forms do not change with government type.
Missing forms fall back to the short name, then the
captured display name. Missing top-level keys appear as `[key]` and unavailable
variables remain visible as `{variable}`.
