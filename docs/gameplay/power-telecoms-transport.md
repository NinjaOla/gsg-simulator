# Power, telecoms and transport

These are networks. All three ask the same question: **the country has enough, but
can it reach the place that needs it?** They can share one solver, one map view and
one way of explaining a bottleneck. The power prototype already contains it.

## Power

Plants stand in states, lines join neighbouring states, and lines have limited room.

- **Order of use:** cheapest plants first (water, wind, sun, nuclear, coal, gas).
- **Order of cuts:** factories, then homes, then hospitals. The player can change it.
- **Own country first,** then neighbours help as far as the lines allow.
- **Prices per area** can follow later, as in the real Nordic market.

Tested on Norway:

| Water in the rivers | Factories supplied, foreign lines open | Foreign lines closed |
| --- | --- | --- |
| 100% | 100% | 100% |
| 80% | 93% | 65% |
| 65% | 70% | 38% |
| 50% | 51% | 11% |

Homes and hospitals kept their power in every case. The cable abroad is a real
decision: it helps in dry years, and voters may dislike what it does to prices.

Tested on Nordrhein-Westfalen, which makes only 63% of its own power: cutting the
lines around it darkens a quarter of its factories. Destroying just as many
megawatts of coal plants across Germany darkens nothing. **Lines are targets.**

### What you do

- Place a plant: type, place, size. The map shows water, wind, sun and coal, and
  hatches where it is not allowed. You get cost, build time and running cost.
- Strengthen a line, or lay a sea cable.
- Set the order of cuts and how much reserve to keep.
- Or give the minister a goal: "10% reserve, no new coal, homes never dark".

Weather decides wind, sun, rivers and demand. The weather simulation can feed this
directly.

## Telecoms

| Option | Verdict |
| --- | --- |
| A. A technology that gives a bonus | Dull |
| B. Place masts | Far too many clicks |
| **C. National programmes with coverage per state** | Pick this |

A programme has a technology (2G, 3G, 4G, 5G; DSL, fibre, satellite), a coverage
goal ("95% of people in 5 years") and an owner:

| Who builds | Good | Bad |
| --- | --- | --- |
| The state | You choose where; the countryside gets it | Your money |
| Sold licences | Income now | Cities first, the countryside last or never |
| Private with a coverage rule | Balanced | Lower licence price |

What coverage changes: service output and remote work, how fast people learn news
(and propaganda), drones and command in war. What it costs: power use, and foreign
equipment is a spying question.

## Transport

| Option | Verdict |
| --- | --- |
| A. Goods teleport | A blockade means nothing |
| B. Every train and truck | Unplayable at world scale |
| **C. Links with capacity** | Pick this |

Links join state hubs, ports and airports. Each has a type, a capacity in tonnes
per day, a cost and an owner:

| Link | Capacity | Cost | Note |
| --- | --- | --- | --- |
| Sea | Huge | Very low | Needs ports; blockades; canals and straits |
| Rail | High | Low | Few routes, easy to cut |
| Road | Medium | Medium | Everywhere, slow to stop completely |
| Air | Tiny | Very high | Ignores the front; needs airports |
| Pipeline | High, one good | Very low | A political object |

Goods and army supply **share** the same links. Send a large army east and the
freight on that line suffers, which people at home notice.

You see trains and ships moving on the globe, but they are drawn from the flow.
Nobody commands them.

**Canals and straits** are sea links with an owner, a capacity and a toll. Close
Panama and ships take the long way: more days, more cost, fewer free ships.

Update rhythm: goods weekly, army supply daily, power hourly at most. The world's
grid takes 10–25 ms to solve, so daily is affordable.

## Not solved yet

Transport and telecoms are not prototyped. Water supply could be a fourth network,
but only if it creates decisions the others do not.
