# Map and territory

**A small fishing village should be able to become a major industrial city over
80 simulated years without anyone having to redraw the political map.**

Geography sets the possibilities. People and investment change which places
matter. Political borders decide who administers them.

## Map architecture

**Administrative GeoJSON gives us the provinces at the start of a campaign.**
The scenario says which country owns each one. From then on, the current
[administrative borders](#borders-in-layers) determine who governs where.
Redrawing a province doesn't move a coastline, a town or a railway.

The [land, ocean and provinces plan](../ocean-geometry-plan.md) starts with
Finnmark. A fjord stays open to the sea, a lake blocks travel on foot, and
neither depends on whether the weather grid is fine enough to show it.

**No fixed tiles for territory.** The old 10 km tiles made fronts and borders
look like stairs. Population and weather can use independent grids without
turning either grid into ownership or movement boundaries:

| Layer | What belongs there |
| --- | --- |
| Land and water | Coastlines, lakes, terrain, land use and farmland |
| Administration | Province boundaries, initially from GeoJSON, later changed by reforms and treaties |
| Places | GPS centres for settlements, plants and ports. Towns and cities also have an urban area |
| Population | Residents per kilometre cell, including countryside outside named places |
| Deposits | A centre, extent and remaining resources |
| Networks | Roads, railways, shipping routes, power lines and pipelines between places |
| Weather | Its own grid, about 200 km per cell. A place looks up its cell |
| Control | Who holds each place and stretch of road |
| Derived maps | Economic activity, supply coverage, front lines and occupied land, worked out from the layers above |

Keep politics and administration at state level. When a state splits, people
follow their settlements, industry follows its sites, agriculture follows
productive land and infrastructure follows its routes. A sparsely populated
valley might supply most of a state's power. Dividing everything by population
would give the dam to the wrong side.

**Spend detail where things are happening.** Use regional totals for routine
work in quiet countryside. Track population, jobs and housing in settlements.
Work out local movement and supply in active conflicts, but resolve fighting
one place at a time. Zoom changes what we draw, never the simulation result.

## Places and cities

**One city, one place, one target** unless a [peace deal divides it](#dividing-a-city).
The GPS point tells us where the city is. Its footprint describes the built-up
area, not the whole municipality or a boundary for counting every resident.

**Today:** Earth Demo's assigned [population grid](../../src/SimEngine.Game.Ui.Stride/README.md#inspect-population)
seeds province totals, including residents outside named places. Earth Real's
grid is visual only. Settlement labels never seed the simulation. A centre
inside an urban area can refer to the parent with `populationIncludedIn`.

**For future control:** count residents once by location, including people
outside settlements. A frontier moving across a valley in Finnmark could
change who controls its residents without capturing a town or moving anyone.
Do not add city labels to grid totals or treat all land outside a point
marker as rural. The current ground system records contacts, not occupied area.

If the starting urban area is unknown, estimate it from population and density.
A million people at 5,000 per km² gives 200 km², or a radius of about 8 km.
After that, keep **population, housing capacity and built-up area** separately.
With room for 1.15 million, another 100,000 residents can move in without the
city spreading. Building taller adds capacity; developing land at the edge
also expands the footprint. Density is population divided by built-up area.
Even a large city needs no districts or street map.

A GPS centre and radius are enough for a village. For a large city, use a
simplified polygon, or several polygons if the built-up area has gaps. This
lets development follow a shoreline or a transport corridor without treating
everything inside a circle as urban.

**Oslo has two outlines.** Its administrative boundary includes forests and
lakes. Its built-up area can extend into neighbouring municipalities. The GPS
point anchors the label, not the boundary. One province can contain several
towns, and one urban area can cross a provincial border without becoming
two cities.

Click anywhere in the highlighted area, or on the city marker when zoomed out,
to give a [city order](war-and-peace.md#city-orders). Show the target before
confirmation: **Defend Oslo** or **Hold countryside outside Oslo**. Troops
inside the area use urban terrain. Outside it they use the local terrain.

### Making Alta a hub over 100 years

Playing Norway, you decide to make Alta a northern hub. You can **require a
government agency to move its jobs to Alta** and put new public posts there.
Moving 1,000 posts from Oslo means 1,000 fewer in Oslo. It does not instantly
move 1,000 households. Some staff move, some leave and some posts stay vacant.

Over the next decades you can improve the port, strengthen the power supply
and make land available for housing. Firms decide whether to invest. Workers
weigh jobs and wages against rents and living conditions. If housing lags,
higher rents can swallow the wage advantage.

After a century, look at where people work and where goods travel. Do nearby
towns trade through Alta? Are private employers still hiring when public
hiring stops? That's how you know you built a hub. No special status or
border change is needed. The same choices should work in any settlement.

You could also split Finnmark into three regions, give Alta its own
administration like Oslo, merge neighbouring municipalities or move the
national capital to Alta. These are political decisions, not automatic
rewards for reaching a population threshold.

## Roads, rivers and open country

The figures and track rules below describe the earlier Finnmark prototype.
For the playable packs, see [ground movement](../../src/SimEngine.Game/data/README.md#ground-units-in-the-norway-pilot).
Leaving a road does not create a new link, and only physical water, not a
drawn river line, blocks walking across a river.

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

- **Leaving the road** on passable ground makes a *track*. It behaves like any
  small road: both sides can use it, it can be cut, and it joins the roads it meets.
- **Impassable** in the frontline prototype includes lakes and glaciers.
  The main game's province graph does not yet route around lakes.

### Mountain passes and chokepoints

**Land is not always passable.** A steep ridge can block movement off-road
while a road through the pass connects the valleys on either side.

| Ground | What can cross |
| --- | --- |
| Open | Units can leave the road and make tracks |
| Difficult | Allowed units move more slowly and carry less |
| Road only | Follow an open road or tunnel. No tracks or shortcuts across bends |
| Impassable | No route for that movement type |

The same range might have a foot trail and just one road suitable for trucks.
If the road closes, people can still walk over the pass but freight needs a
detour. A second tunnel could make both valleys less dependent on that road.
The [movement graph](../ocean-geometry-plan.md#mountain-passes) determines
where the chokepoints are. The map author need not label them.

**Weather changes the route, not the terrain.** A frozen lake may open a
seasonal crossing for walkers but not trucks. After heavy rain a swamp can
become impassable to vehicles until it drains, even after the rain stops.
The route preview should explain why. See [weather and movement](../ocean-geometry-plan.md#apply-conditions-in-movement).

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

Keep three questions separate: **Who owns the land? Who controls the routes
and places? Where are troops present?** Holding the nearest town does not
give an army hundreds of kilometres of empty countryside.

Every unit has three zones. Size and equipment decide how wide they are.

| Zone | Depends on | Means | In the test |
| --- | --- | --- | --- |
| **Held** | Men, vehicles, terrain | Your colour on the map | 6 km for a battalion with vehicles, 3 km on foot. A quarter of the men hold half as far |
| **Watched** | Drones, radar, helicopters | Enemies there move a quarter slower | 15 km |
| **Under fire** | Artillery, drones | Nobody's, but supplies on roads there arrive at half speed | 30 km |

- Technology mostly widens the last two. A drone can stop trucks, but not hold a village.
- **A road nobody guards** is a strip of 1 km on each side. Long advances look as
  fragile as they are.
- **A road is held only while supplies use it.** Once cut off, it is lost from the far
  end inwards, 2 km an hour. After a day only the ground around the units is left.
- **All other land** stays with its owner. A small pocket (under 100 km²) changes
  hands when it is surrounded and has no town or unit left.
- Rivers slow crossings. Lakes force a detour unless a crossing is available.

![The pocket at Lakselv a day after the road behind it was cut](img/front-encircled.png)
![Zones around a guarded road; orange is under fire](img/front-zones.png)

Three sizes were compared. The war went the same way each time; the map did not:

| A battalion holds | Most land held at once |
| --- | --- |
| 3 km | 221 km² |
| 6 km | 335 km² |
| 15 km | 1,426 km² |

**I suggest about 6 km.** 15 km paints large areas that nobody could hold.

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
The [demographic ledger](dynamic-demographics.md#splitting-regrouping-and-integration)
models this in tests, not from unit positions. A
temporary group follows the occupied residents through liberation or annexation
without moving them on the map.
So **what** you take matters more than how much. Tested on Bayern (with the old
tiles), taking 20% of the land:

| Taken first | People held | Cities held | Germany's output after a year |
| --- | --- | --- | --- |
| Cities | 6.0 of 9.5 million | All 12 | −2.2% |
| Countryside | 0.4 million | None | No change |

Occupied people keep their opinions. They work less, hide things and join
resistance, depending on how they are treated and what they had before.

## Borders in layers

The campaign save keeps reforms, treaties and the resulting boundaries
separate from the source GeoJSON. Starting a new campaign still gives you
the original provinces.

| Layer | Holds | Changes when |
| --- | --- | --- |
| 1. Source map | Our own file, [made from](#where-the-map-comes-from) OpenStreetMap or Natural Earth | We make a newer one |
| 2. **Our map edits** | Small islands removed, missing ones added, a coast nudged for looks or play | We see fit |
| 3. Border changes | Dated splits, mergers and boundary changes | A peace deal or reform |
| 4. Ownership | Which country owns each state, initially set by the scenario | A state is transferred |
| 5. Control | Who holds each place and road | Every hour in a war |
| 6. Claims | Who says it should be theirs | Politics |

- Layers 1–3 give the state shapes. The result is worked out **once**, when a
  layer is added, and saved. Otherwise a later version of the game could move old
  borders a little.
- **Map edits** are a short list in their own file, each with a reason. So the
  source can be replaced without losing them. None are needed in
  Finnmark at the moment.
- A nudge moves shared corners for both neighbours, so no gap opens between them.
- An edit that makes land overlap or fold is refused.

## Drawing a peace

1. **Choose land:** click whole states, or draw a line. Helpers: *along the front*,
   *a strip of N km*, *a line of latitude*, *follow the river*, *an old border*.
2. **See the result before signing:** people, towns, factories, lines and
   resources on each side. If the line crosses a city, choose **Divide city**
   or bend the line around it to keep it on either side.
3. **Choose what it becomes:** part of a neighbouring state, a new state, or a new
   country. The game suggests one by size.

Tested on Finnmark, with 4,000 km² as the limit for a new state:

| Line | Land | People in places | Becomes |
| --- | --- | --- | --- |
| Along the front | 314 km² | 5,367 | Part of Lapland |
| The first 10 km | 5,757 km² in Finnmark | 2,520 | New state |
| | 1,085 km² in Troms | 0 | Part of Lapland |
| Drawn from the border to Porsangerfjord | 25,728 km² | 38,950 | New state |

![A drawn peace line](img/peace-line.png)

- A line that stops short is carried on to the nearest border.
- Leftover crumbs follow the larger side. Real islands stay with the closest side.
- No land is lost, and no two states overlap. The tests check this.
- The part with the state capital keeps the old name.
- Money and debt are divided by people. Factories follow their place.

### Dividing a city

**A peace deal can create a divided city during play.** Think of Berlin's
Soviet and Western sectors. The treaty can assign separate administrations
without transferring sovereignty, or make the line a national border.

The agreed line cuts the urban area, not the GPS marker. Each side becomes a
separately selectable place under the same city name. Only divided cities need
sectors. No street map is required.

- **People and housing:** preview each side's share using local data where
  available, otherwise use its share of the built-up area. The totals must
  match the original city exactly. Nobody moves just because a line was drawn.
- **Sites and access:** factories and stations stay where they are. Roads and
  railways crossing the line become border crossings. A treaty can guarantee
  access to a sector surrounded by the other side's territory.
- **After signing:** each sector can grow, trade and receive supplies separately.
  Growth does not move the line. A later agreement can reunite the city using
  the sectors' current populations and assets, not the old pre-division totals.

## Where the map comes from

**Aim for a coastline you recognise at normal play zoom.** EU5 is a useful
reference for how much detail to show. Keep the long arms of a fjord, the
headlands that frame its mouth and the islands that shape a route. Smooth
away small bends and coves where they add clutter. We don't need every
hundred metres of shore to match the source.

**Current packs.** The game reads local files, not a live map service.
OpenStreetMap-derived data stays in separate files. See the
[licence register](../../THIRD-PARTY.md) for sources and credits.

| Pack | Land and places | Networks and population |
| --- | --- | --- |
| [Minimal Demo](../../src/SimEngine.Game/data/README.md#norway-map-pilot) | Kartverket N250, SSB urban areas and selected smaller places | Strategic routes, hubs and barriers; no resident grid |
| [Earth Demo](../../src/SimEngine.Game/data/README.md#earth-demo) | Norway plus aligned Swedish and Finnish land, national settlement data and capital footprints | Connected Nordic crossings and supply links; Eurostat 2021 census cells |
| [Earth Real](../../src/SimEngine.Game/data/README.md#earth-real) | Natural Earth land, lake cutouts, populated places and built-up areas | Natural Earth transport for display; WorldPop 2025 estimates |

### Earlier Finnmark comparison

Natural Earth is drawn for world maps and leaves out small bends and islands. Exact
roads on top of it look wrong. Checked with 862 places in and around Finnmark:

| Borders and coast from | In the wrong country | In the sea |
| --- | --- | --- |
| Natural Earth | 18 | 255 |
| OpenStreetMap, simplified | 0 | 8 |

Simplifying cut Finnmark from 490,000 points to 14,700, and the five states fill
0.4 MB. Neighbours are simplified along the same line, so no gaps appear. Each place
also stores its own country, so rules hold even where a drawn border is a bit off.

These numbers describe the five-state prototype, not the shipped Norway
coastline or the accuracy of Earth Real's global markers.

## Not solved yet

- How much shoreline detail to keep worldwide. Compare the
  [Norway pilot](../ocean-geometry-plan.md#1-prove-the-geometry-in-two-small-maps)
  with the source before choosing a simplification tolerance.
- Zones do not depend on terrain or weather yet, and the general ignores enemy guns.
- Heights, so mountains slow and block. That also decides many borders.
- How to handle overlapping urban areas. Finnmark has no big city to test this on.
- [Rail supply](../../src/SimEngine.Game/data/README.md#ground-supply) checks
  reachability for each unit independently. Shared capacity and stockpiles
  are not modelled.
- Water rights along rivers, and zones at sea.
- Berlin was merged into Brandenburg when small provinces were joined. **Rule to
  add:** never merge away a state with more than a million people.
