# Gameplay plans

You play as a country. This folder says what you do in it, which systems make it
alive, how they affect each other, and in what order to build them.

It builds on [inspirations.md](../../inspirations.md), which explains the ideas
("simulate the reasons things happen"). Here those ideas become choices.
These are design targets, not a feature list. Some experiments live in
[branches](#branches); others are playable in the main game.

For the current implementation, [choose a map](../../README.md#which-earth-should-i-open)
and follow the [Stride controls](../../src/SimEngine.Game.Ui.Stride/README.md#map-modes-and-layers).
Earth Real contains world-scale geography and overlays. Earth Demo and Minimal Demo
also support direct unit orders, supply, closures and combat. Earth Demo
simulates monthly births and deaths and annual ageing. Military occupation
does not yet affect civilians, and migration has no automatic rules.

| Document | About |
| --- | --- |
| [Map and territory](map-and-territory.md) | Places, roads, front lines, border layers, resources |
| [Dynamic demographic states](dynamic-demographics.md) | Nordic census assignment, age cohorts, live population maps, saves and multiplayer; synthetic territory scenarios |
| [People and politics](people-and-politics.md) | Groups, opinions, stability, elections, dictators, the Olympics |
| [Economy and money](economy-and-money.md) | Goods, trade, budget, currency, debt |
| [Power, telecoms and transport](power-telecoms-transport.md) | The networks everything depends on |
| [Projects and buildings](projects-and-buildings.md) | What you build, and what grows by itself |
| [Technology and equipment](technology-and-equipment.md) | Research, unlocks, military orders |
| [War and peace](war-and-peace.md) | Fronts, orders, bridges, supply, peace deals |
| [Diplomacy and organizations](diplomacy-and-organizations.md) | Treaties, the UN, unions, world events |
| [Delegation](delegation.md) | Ministers, and how AI countries play |
| [Prototype results](prototype-results.md) | What I tested, with numbers |
| [Assumptions and open questions](assumptions-and-questions.md) | What I assumed, and what only you can decide |

## Three possible games

All three use the same world. They differ in what fills the player's evening.

| | A. The cabinet | B. The builder state | C. Borders and power |
| --- | --- | --- | --- |
| Closest to | SuperPower 2, Geoplanetical | Geoplanetical's energy and extraction screens, Victoria 3 | HoI4, EU5 |
| You mostly | Set budgets, taxes and laws, answer events | Read the map, place big projects, fix bottlenecks | Plan wars, draw peace lines, run alliances |
| Strong at | Wide choice, quick to learn | A visible country that changes because of you | Tension and stories |
| Weak at | Sliders feel detached from the world | Thin once everything is built | Peace is boring; needs very good AI |
| Clicks | Few | Medium | Many in war |
| Risk to build | Low | Medium | High |

**Recommendation: B is the heart, A is the control panel, C comes third.**
The map, the weather and the globe are what this project has that the others
lack, so decisions should start on the map: a dry reservoir, a coal field, a
missing bridge. Budgets and ministers (A) keep it from becoming click work. War
(C) then attacks things the player built and understands, which makes it matter.

## How a month plays

1. **The desk** shows at most a handful of items, sorted: *decide now*, *getting
   worse*, *finished*. Each names a cause and a place.
2. **Click one** and the map goes there. "Factories in the south stand still →
   short of power → the line from the north is full."
3. **Choose.** New line (2 years), buy power abroad (now, costs currency), cut
   factories before homes (free, unpopular), or hand it to the energy minister.
4. **Run time.** Later the desk tells you what your choice did.

Rules that keep it playable:

- One or two real decisions per game month, the rest can be delegated.
- Every number answers "why?" in one click, and "what can I do?" in the next.
- You never place something small. If you would build it 50 times, it is a
  policy or a budget, not a building.
- No bonus without a cause. Nothing says "+10%"; it says what changed.

## How the systems connect

```mermaid
flowchart LR
  Weather --> Power & Food[Economy]
  Land[Map, deposits] --> Food
  Power --> Food
  Transport --> Food
  Food -->|jobs, prices| People
  Power -->|blackouts| People
  People -->|votes, strikes| Government
  Food -->|taxes| Budget
  Government -->|laws, limits| Budget
  Budget --> Projects & Research & Army
  Projects --> Power & Transport & Land
  Research --> Projects & Army
  Army -->|occupation, damage| Land & Power & Transport
  Diplomacy -->|sanctions, deals| Food
  Army --> Diplomacy
  People -->|willingness to go on| Army
```

The same picture as a table. Read a row as "when this changes, it moves…":

| From | Moves | Prototyped |
| --- | --- | --- |
| Dry year | Hydro power → factories dark → output, then mood | Yes |
| Fuel embargo | Fuel price → power price → all prices | Yes |
| Welfare without money | Debt, or inflation if printed | Yes |
| Falling living standards | Support for whoever is not in charge → election or collapse | Yes |
| Propaganda | Little in good times, a lot in bad times | Yes |
| Cut road | Supplies stop, the unit ahead surrenders | Yes |
| Lost cities | Workers, taxes and output go; empty land costs almost nothing | Yes |
| Bombed lines | A local blackout in a country with power to spare | Yes |
| Olympics | Pride if people do well, anger if they do not | Yes |
| War losses | Willingness to continue, not combat strength | No |
| Blown bridge | Supply stops on that axis | No |
| 5G or fibre | Service output, drones, but also dependence on the grid | No |

## Your questions, short answers

| You asked | Answer | More |
| --- | --- | --- |
| Can I turn Alta into a regional hub? | Move public jobs there and invest in links. People and firms decide whether to follow | [Map](map-and-territory.md#making-alta-a-hub-over-100-years) |
| Can one take 10 km of a state? | Yes. Choose "a strip of 10 km" or draw any line | [Map](map-and-territory.md#drawing-a-peace) |
| Can a peace deal divide a city like Berlin? | Yes. Draw the line and agree who administers each sector and who can cross | [Map](map-and-territory.md#dividing-a-city) |
| Are the starting provinces permanent? | No. Reforms and peace deals can split, merge or redraw them without changing the source GeoJSON | [Map](map-and-territory.md#borders-in-layers) |
| Resources: number or zones? | Deposits on the map, shown as a heat map; the state number is the sum | [Map](map-and-territory.md#resources) |
| 0–100% stability? | No. Four reasons people accept a government; stability is only their summary | [People](people-and-politics.md#stability) |
| "100% = fights 10% better"? | No. Support decides how *long* a country fights, not how well | [War](war-and-peace.md#willingness-to-continue) |
| Dictator who provides? | Can last for decades. Gets fragile when delivery stops | [People](people-and-politics.md#dictators) |
| Olympics in a bad economy? | Backfires, more the poorer people are | [People](people-and-politics.md#the-olympics) |
| Economy between EU5 and SP2? | Sectors run themselves; you set direction and place big projects | [Economy](economy-and-money.md) |
| Few buildings? | About 15 project types, no small buildings | [Projects](projects-and-buildings.md) |
| 2G–5G, fibre, DSL? | National programmes with coverage on the map | [Networks](power-telecoms-transport.md#telecoms) |
| Orders or production lines? | Orders. Each occupies a factory line that gets better with practice | [Equipment](technology-and-equipment.md#equipment) |
| Tech tree that opens several things? | A web: one step opens options in several fields | [Technology](technology-and-equipment.md) |
| Move units or draw? | Draw areas and arrows; generals move the units | [War](war-and-peace.md) |
| Fluid front lines? | Yes. The line follows from who holds the roads and places | [Map](map-and-territory.md#the-front-line) |
| River without a bridge? | No crossing for vehicles or supply. Engineers can build a slow one | [War](war-and-peace.md#rivers-roads-and-chokepoints) |
| How deep is transport? | Links with limited capacity. No single trains or trucks | [Networks](power-telecoms-transport.md#transport) |
| Panama, a Thai canal? | Canals are sea links with an owner; new ones are megaprojects | [Projects](projects-and-buildings.md#a-canal-through-thailand) |
| Micromanagement? | Any system can be handed to a minister with goals | [Delegation](delegation.md) |

## Build order

Each step should be fun before the next one starts.

| Step | You can play | Needs |
| --- | --- | --- |
| **1. The dry winter** | Run Norway through a dry year: buy power, ration, build lines, stay popular | States, places, people, market, power grid, weather, a first desk, 4 project types |
| **2. The next election** | Taxes, promises, a finance minister, being voted out, a planned economy that works or fails | Delegation, laws, events |
| **3. Digging and selling** | Find a deposit, open it, live on one export, see a price crash | Deposits, transport links, trade deals |
| **4. New machines** | Research web, telecoms, military orders | Technology, equipment |
| **5. A border war** | One war between two neighbours, fought over bridges and lines, ended with a drawn border | Roads, front lines, supply, peace deals |
| **6. The world reacts** | Sanctions, unions, the UN, world events | AI goals, organizations |

inspirations.md suggests starting with food. I suggest **power** instead: the
world already has weather, power cannot be stored so choices come quickly, and
the prototype shows clear causes on the map. Food uses the same machinery.

**Where to stop and judge:** after step 1. If one dry winter in Norway is not
interesting for half an hour, more systems will not save it.

## Branches

Stacked: each contains the ones above it. None changes the normal game.

| Branch | Content | Try it |
| --- | --- | --- |
| `proto/territory` | Real people and cities on 10 km tiles. The tiles are to be replaced | `territory` |
| `proto/population` | Groups, opinions, four pillars, elections and collapse | `people` |
| `proto/pop-and-eco` | Goods, prices, trade, budget, currency, finance minister | `economy` |
| `proto/pop-eco-power` | Plants, lines, blackouts | `power` |
| `proto/frontline` | Front line on real roads, off-road marches, border layers, map edits | `front` |

```sh
git switch proto/frontline
dotnet run --project tools/SimEngine.GameLab -c Release -- front
```

`front` writes pages with a time slider to `artifacts/gamelab`. Open them in a browser.
