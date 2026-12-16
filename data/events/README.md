# Narrative event packs

Add a uniquely named `.json` file here and rebuild, or install it directly
in `Worlds/events/` beside the executable. Every file in that directory is
active. Remove obsolete copies from the output before starting a new game.
All participants need identical files; event packs are part of the world hash.
Use a new game after changing packs. Saves from before the narrative system
have a different set of deterministic random streams.

Associate `data/events/*.json` with the [JSON Schema](../schemas/events.schema.json)
in your editor. The game also checks references, identifiers, timing and action
parameters at startup. Put reusable labels in `strings`; `{country}` expands
to the selected country's display name. String keys and event IDs must be
unique across packs. A pack can contain just strings and an empty `events` array.

## Automatic events and news

[olympics.json](olympics.json) defines two independent four-year schedules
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
  "strings": {
    "fair.ask": "Sponsor a fair in {country}?",
    "fair.yes": "Pay 10",
    "fair.no": "Not now",
    "fair.open": "The fair opens in {country}."
  },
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
Follow [EconomyActions](../../src/SimEngine.Game/Economy/EconomyActions.cs)
to register typed feature handlers at catalog construction. Declare state
dependencies, validate parameters when loading and stage mutations in
`ActionBatch` rather than modifying state while preparing effects. Update
the schema and [narrative tests](../../tests/SimEngine.Tests/Game/NarrativeTests.cs).
JSON cannot invoke arbitrary methods or actions the game hasn't registered.
