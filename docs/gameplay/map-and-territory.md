# Map and territory

**No tiles.** An earlier version of this plan divided the world into 10 km tiles.
That made fronts and borders look like stairs. Now each thing uses what fits it:

| Thing | Stored as |
| --- | --- |
| Peacetime borders | GeoJSON shapes, in [layers](#borders-in-layers) |
| Towns, city districts, plants, ports | GPS points |
| Roads and railways | Lines between points |
| Who holds what in a war | A holder per place and per stretch of road |
| Weather | The weather grid, about 200 km per cell. A place looks up its cell |
| Front line and occupied land | **Not stored.** Worked out from who holds what |

Population lives in places. Jobs, income, opinions and factories are kept per
state (about 2,600). When a state is divided, they are shared out by where people
live.

## Places and cities

- **A small town** is one point with one holder.
- **A big city** is a group of district points, perhaps 5–20, joined by streets
  and bridges. It can be half taken, or split by its river. Districts can be made
  from population data. You see one city until you zoom in or it is fought over.
- **Countryside** follows the nearest place that can be reached.

## Roads, rivers and open country

**Not every road and river.** The world gets big roads, railways, and the smaller
roads needed so that every town is connected. Rivers are kept if they are large
enough to stop an army. The map draws even less until you zoom in.

Tested on Finnmark: that leaves 58% of the roads and 14% of the places, and the
same war ends the same way at the same hour. Finnmark itself keeps all its data.

| Way | Speed in the prototype | Supplies |
| --- | --- | --- |
| Main road, own side | 32 km/h | Full |
| Main road, hostile | 8 km/h | Full once held |
| **Open country**, on paths too small for the map | 3 km/h | About a sixth |
| Large river without a bridge, on foot | 3 hours extra | |
| **Impassable** | Never | Never |

- **Leaving the road** makes a *track*. It behaves like any small road: both sides
  can use it, it can be cut, and it joins the roads it meets.
- **Impassable** is its own map layer, with lakes and glaciers now. High mountains
  and deep swamp follow when we have heights. We can draw in it by hand.
- **Chokepoints** are not marked by hand. They are where few ways through exist.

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
- **Borders:** occupied or ceded land takes its part of the deposit along.

In the economy prototype firms could at first build oil fields anywhere, and a
fuel embargo did nothing. Fuel must be tied to deposits, or it is not strategic.

## The front line

Ground belongs to whoever can reach it first on foot from what they hold. Rivers
and lakes slow that down, so the line bends around them. Land far from everything
stays with its owner. The game draws a smooth line where the two sides meet.

![A pocket at Lakselv after the road behind it was cut](img/front-encircled.png)

Tested: three Finnish battalions drive from Inari to Lakselv.

| What happens | Result |
| --- | --- |
| All three go to the front | A Norwegian battalion retakes Karasjok behind them. Cut off after 13 hours, out of supplies on day 4, surrender on day 6 |
| The general leaves one as guard in Karasjok | The same counter-attack fails. The road stays open |
| Guard in place, but the counter-attack leaves the road | It walks around the guard and cuts the road 16 km from Karasjok on day 2. The two in front surrender on day 7 |

Encirclement needs no rule of its own: no held road back to a depot means no
supplies. A fine grid is used for a moment to find the line, like a weather map
does. It is never saved and owns nothing.

## Occupation

Occupying a place gives control of its people, factories and lines, not ownership.
So **what** you take matters more than how much. Tested on Bayern (with the old
tiles), taking 20% of the land:

| Taken first | People held | Cities held | Germany's output after a year |
| --- | --- | --- | --- |
| Cities | 6.0 of 9.5 million | All 12 | −2.2% |
| Countryside | 0.4 million | None | No change |

Occupied people keep their opinions. They work less, hide things and join
resistance, depending on how they are treated and what they had before.

## Borders in layers

| Layer | Holds | Changes when |
| --- | --- | --- |
| 1. Source map | The downloaded GeoJSON | We download a newer one |
| 2. **Our map edits** | Small islands removed, missing ones added, a coast nudged for looks or play | We see fit |
| 3. Border changes | Every treaty line, in order, with date | A peace deal or reform |
| 4. Ownership | Which country owns each state | A state is transferred |
| 5. Control | Who holds each place and road | Every hour in a war |
| 6. Claims | Who says it should be theirs | Politics |

- Layers 1–3 give the state shapes. The result is worked out **once**, when a
  layer is added, and saved. Otherwise a later version of the game could move old
  borders a little.
- **Map edits** are a short list in their own file, each with a reason. So the
  source can be replaced without losing them. The first real one: the source map
  has no island under the town of Vardø.
- A nudge moves shared corners for both neighbours, so no gap opens between them.
- An edit that makes land overlap or fold is refused.

## Drawing a peace

1. **Choose land:** click whole states, or draw a line. Helpers: *along the front*,
   *a strip of N km*, *a line of latitude*, *follow the river*, *an old border*.
2. **See the result before signing:** people, towns, factories, lines and
   resources on each side.
3. **Choose what it becomes:** part of a neighbouring state, a new state, or a new
   country. The game suggests one by size.

Tested on Finnmark, with 4,000 km² as the limit for a new state:

| Line | Land | People in places | Becomes |
| --- | --- | --- | --- |
| Along the front | 2,003 km² | 5,787 | Part of Lapland |
| The first 10 km | 5,606 km² in Finnmark | 3,350 | New state |
| | 1,084 km² in Troms | 0 | Part of Lapland |
| Drawn from the border to Porsangerfjord | 26,151 km² | 27,583 | New state |

![A drawn peace line](img/peace-line.png)

- A line that stops short is carried on to the nearest border.
- Leftover crumbs follow the larger side. Real islands stay with the closest side.
- No land is lost, and no two states overlap. The tests check this.
- The part with the state capital keeps the old name.
- Money and debt are divided by people. Factories follow their place.

## Data

| Data | Source | Notes |
| --- | --- | --- |
| Places | GeoNames, OpenStreetMap | 238,000 places with 500+ people |
| Roads, railways, rivers | OpenStreetMap | Connected, which cutting supplies needs. Share-alike licence for the data |
| People | GHS-POP | Every 5 years from 1975. The server is closed until 4 January 2027, so not used yet |
| Lakes, glaciers, borders | Natural Earth | Public domain, coarse |

Licences are kept in [THIRD-PARTY.md](../../THIRD-PARTY.md).

## Not solved yet

- The borders are coarse: the Finnish village Karigasniemi lands on the Norwegian side.
  A place must know its own country, or the border must be more detailed.
- Heights, so mountains slow and block. That also decides many borders.
- City districts are planned, not tested. Finnmark has no big city.
- Railways are in the data, but carry no supplies yet. Finnmark has almost none.
- Water rights along rivers, and zones at sea.
- Berlin was merged into Brandenburg when small provinces were joined. **Rule to
  add:** never merge away a state with more than a million people.
