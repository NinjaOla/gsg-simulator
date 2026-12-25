# Map and territory

## Three layers

| Layer | Size | Holds | Used for |
| --- | --- | --- | --- |
| **Tile** | 10 × 10 km, about 1.47 million on land | Its state, how many live there, terrain, who occupies it | Fronts, peace lines, rivers, deposits |
| **State** | About 2,600 in the world | Jobs, income, opinions, factories, power use | Almost everything the player reads |
| **Country** | About 240 | Budget, laws, currency, research, diplomacy | What the player decides |

**Cities are points on tiles**, not a layer of their own. The prototype has 7,315
of them. A state's population is always the sum of its tiles.

Only *how many people* is stored per tile. Jobs, income and politics are stored
per state. When a state is divided, they are shared out by where people live. That
keeps the detail affordable: tiles are only touched when a border moves.

### Why not finer or coarser?

| Tile | Land tiles | Memory and loading | Feels like |
| --- | --- | --- | --- |
| 25 km | 235,000 | Tiny | Too coarse for Luxembourg or a 10 km strip |
| **10 km** | 1,470,000 | About 34 MB, 2 seconds | One day's advance; "take 10 km" is one tile |
| 5 km | About 6 million | About 4 times more | Only useful with moving single battalions |

### States need cleaning up

Today's provinces are uneven: 232 in the UK, 193 in Slovenia, 101 in France. The
prototype merges small ones within each country, 4,596 → 2,628.

It goes too far in one place: Berlin was swallowed by Brandenburg. **Rule to add:**
never merge away a state with more than a million people.

## Resources

| Option | Good | Bad |
| --- | --- | --- |
| A. A number per state (HoI4) | Simple | Dead map, no reason to fight for a place inside a state |
| B. Drawn zones (GeoJSON) | Exact | Hard edges, much drawing, hard to change |
| **C. Deposits** | Pretty, explorable, can be cut by a border | Needs a data pass |

**Pick C.** A deposit is a centre, a radius, an amount, a quality and "known or
not". The game draws all of them as one smooth heat map, like the coal map you
liked. The number per state is the sum of what lies inside it, so tables still work.

- **Finding:** a survey costs money and shows an uncertain amount. Better
  technology finds deeper deposits.
- **Opening:** choose a spot, get an offer: cost, years to first output, yearly
  output, cost per unit, years left. Accept, haggle or leave it.
- **Running out:** output falls over decades. Your fund and your voters notice.
- **Borders:** an occupied or ceded tile takes its part of the deposit along.

In the economy prototype firms could at first build oil fields anywhere, and a
fuel embargo did nothing. Fuel must be tied to deposits, or it is not strategic.

## Occupation

Occupying a tile gives control of the people, factories and lines on it, not
ownership. So **what** you take matters more than how much. Tested on Bayern,
taking 20% of the land:

| Taken first | People held | Cities held | Germany's output after a year |
| --- | --- | --- | --- |
| Cities | 6.0 of 9.5 million | All 12 | −2.2% |
| Countryside | 0.4 million | None | No change |

Occupied people keep their opinions. They work less, hide things and join
resistance, depending on how they are treated and what they had before.

## Borders that move

A peace deal is drawn on tiles, with helpers: *whole states*, *the front line*,
*a strip of N km*, *a line of latitude*, *follow the river*.

Tested on Finnmark with real population:

| Norway gives Finland | Tiles | People | Becomes |
| --- | --- | --- | --- |
| A 10 km strip | 62 | 3,465 | Part of Lapland |
| Everything east of 25.5°E | 230 | 32,606 | A new state, "Finnmark (FIN)" |

![The 10 km strip](img/finnmark-strip.png)
![The larger cut](img/finnmark-split.png)

- A small cut joins a neighbouring state of the new owner; a large one becomes a
  new state. The limit is a number we can tune.
- People, factories and savings are divided by where people live. Nothing appears
  or disappears; the tests check this.
- The player can rename new states, and merge or split own states for a cost.

## Rivers, mountains and roads

- **Rivers** are edges between tiles. **Bridges** are the few places that carry
  heavy traffic. Rules are in [War](war-and-peace.md#rivers-roads-and-chokepoints).
- **Impassable** tiles exist: high mountains, glaciers, deep swamp.
- **Roads and railways** are a level per tile edge, not lines the player draws.
- **Chokepoints** are not marked by hand. They are where few passable tiles meet.

## Not solved yet

- Water rights along rivers (dams upstream) fit here but wait for step 3.
- Sea zones and economic zones at sea need their own pass.
- Real data for rivers, bridges and deposits is not collected.
