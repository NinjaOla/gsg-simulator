# Prototype results

Measured in December 2026 with `tools/SimEngine.GameLab` on the branches listed in
the [index](README.md#branches). The prototypes answer "does this idea behave
sensibly?". They are not tuned, not balanced, and not part of the normal game.

## Can the computer keep up?

| Part | Whole Earth |
| --- | --- |
| Load map with 10 km tiles (to be replaced) | About 2 s, 34 MB |
| Find all state borders | About 70 ms, only needed when borders change |
| Society, one month | 6.6 ms |
| Economy and society, one month, 240 countries | About 17 ms |
| Power grid, one solve, 2,631 states and 6,246 lines | 10–25 ms |

There is plenty of room for more systems and for running some of them daily.

## Territory

Real population is conserved in every cut, transfer and occupation. Finnmark comes
out at 77,252 people; the real number is about 75,000. More numbers:
[Map and territory](map-and-territory.md#occupation).

## Front line

Finnmark, on every main road in OpenStreetMap (5,638 km). What happened is in
[Map and territory](map-and-territory.md#the-front-line).

| Measured | Result |
| --- | --- |
| Finding the front line | 60–670 ms at worst, for an area of 143,000 km², with several wars running at once |
| Cutting states in a peace | 0.1–1.4 s, only when a treaty is signed |
| Land lost by cutting | Less than a thousandth of a km² |
| All roads against main roads only | 2,412 against 1,408 stretches; same outcome |
| Largest change in two hours | 100, 241 and 1,155 km² with small, medium and large zones |

The first version let any battalion claim 15–18 km to each side. Now
[size and equipment](map-and-territory.md#the-front-line) decide.

The map, roads and places are real. The battalions, distances and losses are made up.
The front line must get faster, or run only where something moved, before a war with
hundreds of units.

## People

See the tables in [People and politics](people-and-politics.md). In short: slumps
move people away from whichever system is in charge, propaganda needs unhappy
people to work, and a dictator who delivers survives.

## Economy

The world left alone for 30 years, 240 countries:

| Year | World output | Unemployment | Countries with a shortage |
| --- | --- | --- | --- |
| 0 | $88.3 trillion | 6.0% | 0 |
| 9 | $99.6 trillion | 6.3% | 0 |
| 18 | $112.1 trillion | 7.4% | 8 |
| 24 | $120.8 trillion | 8.0% | 23 |
| 30 | $130.8 trillion | 9.4% | 0 |

In the years sampled, no country went above 20% inflation, 20% unemployment or
150% debt. The late shortages are fuel: known deposits run into their limit and
fuel becomes the dearest good. That is a good reason for exploration and new energy.

**Getting there was hard.** The first versions exploded after two to twelve years.
What fixed it is worth remembering:

| Problem | Fix |
| --- | --- |
| Everybody bought from the world pool at once, then trade froze | Standing contracts that change slowly |
| A shortage of one good stopped the goods needed to make it | Producers are served before shoppers |
| Prices fed on themselves | Price *level* (inflation) and *relative* prices are separate |
| Owners' savings grew forever, then flooded the shops | Spending follows income, with a small cushion |
| Productivity rounded to zero for some goods | Finer units |

**Embargo:** with *no* fuel imports for two years, Germany's fuel price ends about
40% higher relative to other goods, and power about 20%. Output hardly moves, since
the rough data has Germany importing only 27% of its fuel. The mechanism works; the
data does not.

**Finance minister:** see [Delegation](delegation.md#how-it-works).

## Power

See [Power, telecoms and transport](power-telecoms-transport.md#power). Cutting the
lines to Nordrhein-Westfalen for six months costs Germany about 1% of output at
first. After the repair comes a slump, with unemployment up to 9.6% against 6.2%
without the attack, because firms had over-invested. That second effect is
too strong and needs work.

## Tests

- 36 new tests cover what must never break: people, goods, trade and money add up,
  the minister respects locks, no line carries more than it can, and saving changes
  nothing.
- All 472 tests in `SimEngine.Tests` pass on `proto/frontline`.
- In `SimEngine.Server.Tests` 165 pass and 2 fail. The same two (saving with a
  Windows-style path) fail on `main` on Linux.
- `SimEngine.Rendering.Tests` was not run; it needs the Six Labors licence.

## What the prototypes do not show

- Whether any of this is **fun**. There is no interface yet.
- Whether the numbers are right. Energy mix, fuel exports and tuning are my
  judgement, not datasets.
- How AI countries behave with goals of their own. Only their budgets are run.
- Large wars, transport, technology, telecoms, projects and diplomacy.
