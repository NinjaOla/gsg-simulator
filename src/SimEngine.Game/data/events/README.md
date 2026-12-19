# Narrative event packs

Put `.json` files directly in a [pack or scenario](../README.md#making-a-mod)'s
`events/` folder. Files load in ordinal filename order within each layer.
Remove obsolete copies from the output before starting a new game.
All participants need identical files; event packs are part of the world hash.
Use a new game after changing packs. Saves from before the narrative system
have a different set of deterministic random streams.

Associate `**/events/*.json` (except localization) with the [JSON Schema](../schemas/events.schema.json)
in your editor. The game also checks references, identifiers, timing and action
parameters at startup. `events` adds new IDs; duplicates fail. `replace` takes
complete definitions with existing IDs. `disable` takes existing IDs. No field
merging occurs. Later replacements win; follow-ups must still resolve.

```json
{
  "schemaVersion": 1, "events": [], "disable": ["olympics.winter"],
  "replace": [{"id":"olympics.summer", "trigger":{"type":"yearly"},
    "scope":"random_country", "effects":[{"type":"event.publish_news","text":"olympics.summer"}]}]
}
```

## Localization

News, decision prompts and options use a label key in `text`. Move any old
inline `strings` into `data/localization/en/` and start a new game. For
example, save these labels as `data/localization/en/events/fair.json`:

```json
{
  "fair.ask": "Sponsor a fair in {country}? {@common.treasury}: {economy.funds}",
  "fair.yes": "Pay 10",
  "fair.no": "Not now",
  "fair.open": "{country} opens the fair to {population.total} residents."
}
```

`{@common.treasury}` reuses a label from [common.json](../localization/en/common.json).
The server captures the country tag and fallback name, treasury in cents and
population before the news effect batch commits or when a decision opens.
The client displays funds in whole currency units with two decimal places.
See [localization](../localization/README.md) for language selection and fallback.

## Automatic events and news

[olympics.json](../packs/olympics/events/olympics.json) defines two independent four-year schedules
offset by two years. On January 1, each checks `year % interval == offset`.
`monthly` uses `year * 12 + month - 1` instead. The default interval is 1,
offset 0. Use `chance` from 0 to 1 for a random roll at each opportunity.

The default `country` scope evaluates each eligible country separately.
`random_country` selects **one** eligible country before rolling chance.
Effects run on that country; `event.publish_news` broadcasts once to everyone.
The server retains the latest 50 headlines. Negative balances are allowed:
`amountE2: -50000` means a charge of 500, not 50,000.

## Decisions and chains

```json
{
  "schemaVersion": 1,
  "events": [
    {
      "id": "fair.offer",
      "trigger": { "type": "monthly", "chance": 0.05 },
      "conditions": { "type": "economy.funds", "operator": "gte", "value": 1000 },
      "cooldownDays": 365,
      "text": "fair.ask",
      "timeoutDays": 30,
      "defaultOption": "decline",
      "options": [
        {
          "id": "sponsor", "text": "fair.yes", "aiWeight": 2,
          "effects": [
            { "type": "economy.change_funds", "amountE2": -1000 },
            { "type": "event.schedule", "event": "fair.open", "delayDays": 14 }
          ]
        },
        { "id": "decline", "text": "fair.no", "effects": [] }
      ]
    },
    {
      "id": "fair.open",
      "trigger": { "type": "triggered_only" },
      "effects": [{ "type": "event.publish_news", "text": "fair.open" }]
    }
  ]
}
```

Schedules capture the country and chain ID. `delayDays` must be positive.
The follow-up checks eligibility when due. A country cannot have two open
copies of the same decision. If its conditions stop holding, the decision
is cancelled. The cooldown starts when the event opens. Uncontrolled
countries choose immediately by relative `aiWeight` (default 1). All-zero
weights and expired decisions use `defaultOption`.

Use `all` or `any` with arrays of conditions, or `not` with one condition.
`economy.funds` (cents) and `population.total` (residents) support `gte`,
`lte` and `eq`. For per-country memory, use `event.set_flag` and
`event.clear_flag` effects and an `event.has_flag` condition, all with a
`flag` string. A trigger of `economy.income_collected` reacts to the actual
income fact on the following tick, for that country.

## Extending the game

An **action** requests a change; a **trigger** observes a completed fact.
Follow [EconomyActions](../../Economy/EconomyActions.cs)
to register typed feature handlers at catalog construction. Declare state
dependencies, validate parameters when loading and stage mutations in
`ActionBatch` rather than modifying state while preparing effects. Update
the schema and [narrative tests](../../../../tests/SimEngine.Tests/Game/NarrativeTests.cs).
JSON cannot invoke arbitrary methods or actions the game hasn't registered.
