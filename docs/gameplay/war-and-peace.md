# War and peace

**Playable now:** [Minimal Demo and Earth Demo](../../src/SimEngine.Game.Ui.Stride/README.md#ground-orders)
support direct ground orders, waypoint routes, transport closures, supply,
local defence and hourly combat. Front contacts do not transfer territory
or population. The army orders, occupation and peace deals below are design
proposals, not current controls.

## Who moves the units?

| Option | Good | Bad |
| --- | --- | --- |
| A. You move every division (HoI4) | Control, clever tricks | Hundreds of clicks; weak AI is obvious |
| B. Generals do everything (Victoria 3) | Calm | You only watch |
| **C. You draw, generals carry out** | Real plans, few clicks | Generals must be competent and explain themselves |

**Pick C.** Units exist and drive on real roads, so you can see and target them. You
command **armies** with a few drawn orders:

| Order | You draw |
| --- | --- |
| Hold | A line or area, and what may never be given up |
| Attack | An arrow to a goal, and how many losses are acceptable |
| Take or destroy | One target: a bridge, port, airfield, power line |
| Keep out | An area nobody enters: a city, a border, a neighbour |
| Fall back | A line behind you |

Before you confirm, the general answers: chance, time, losses, fuel, and the
weakest point. During the attack you get short reports: "Stopped at the river. The
bridge is gone. Engineers need nine days."

You may take **direct** control of a few special things: fleets, air strikes,
special forces, nuclear weapons.

## Granularity

- Control follows roads and places. The [front line](map-and-territory.md#the-front-line)
  is worked out from that, so it is smooth and moves with the troops.
- Even a big city is [one selectable area](map-and-territory.md#places-and-cities).
  If a [peace deal divides it](map-and-territory.md#dividing-a-city), each
  sector gets its own orders, holder and supply routes.
- Units may leave the road. It is slower, and supplies hardly follow.
- Units are battalions in the prototype. Whether a world war needs brigades instead is
  open. Either way you give orders to armies, not to single units.
- Time runs in steps of six hours while a war is active nearby, days otherwise.

## City orders

Give the army a goal, not street-by-street orders. The general handles placement.

| Order | What the army does |
| --- | --- |
| Attack | Fight for control of the selected city or sector |
| Defend | Hold the urban area and its approaches |
| Surround | Cut the city's supply links without entering it |
| Besiege | Maintain the encirclement and wait for surrender rather than assault |
| Relieve | Reopen a supply route to the city |

**Surrounded is not captured.** A city can still receive supplies by sea if
its port is open and a working route reaches it. Once cut off, it draws on
local reserves. Show how long those reserves are expected to last, civilian
conditions and defender morale. A siege can last weeks without tracking a
single street. The city keeps its holder until it falls or surrenders.

## Rivers, roads and chokepoints

| Situation | Troops on foot | Vehicles | Supply |
| --- | --- | --- | --- |
| Bridge stands | Yes | Yes | Full |
| Bridge blown | Slowly, exposed | **No** | **None** |
| Engineers built a crossing (days) | Yes | Slowly | About a fifth |
| River frozen hard | Yes | Light ones | A little |

- Blowing your own bridge is an order, and so is preparing one in advance.
- **Roads and railways** set how many troops can be fed along them. Ten brigades on
  one forest road starve.
- **Terrain:** forest, city, mountain and mud slow and hide. Some ridges can
  only be crossed on [pass roads or trails](map-and-territory.md#mountain-passes-and-chokepoints).
  Weather turns fields to mud.
- **Chokepoints appear by themselves** where few roads, bridges or open ways exist.
  A map view marks them for both sides.

## Supply

Armies draw on the same [transport links](power-telecoms-transport.md#transport)
as goods. Hubs are cities, ports and airfields. Everything needs a chain from home
to hub to unit; the map colours how well fed each unit is. Hitting one bridge, port
or rail junction can do more than winning a battle.

## Willingness to continue

A happy country does not shoot 10% better. Three separate things:

| | Comes from | Decides |
| --- | --- | --- |
| **Skill** | Training, experience, leaders | How well units fight |
| **Readiness** | Equipment, supply, rest | Whether they can fight now |
| **Willingness** | Why the war is fought, losses, life at home, hope of winning | How *long* the country goes on |

Defending your own home raises willingness far more than any propaganda. A content
population starts higher and falls slower. When it runs out: draft dodging,
strikes, desertion, and at last a government that must make peace or fall.

So a poor dictatorship may fight well and suddenly break, while a democracy starts
reluctantly and lasts.

## Before and after

- **War goals** are set before the war: what you want, and what you tell the world.
  Changing them later costs trust.
- **Less than war** comes first: exercises, blockades, border incidents, hacking,
  paying rebels. Most conflicts should end here.
- **Ceasefire** freezes the front. **Peace** is a treaty: drawn borders, money,
  limits on weapons, rights for people who stay.
- Demands have a price based on what you hold, how tired both sides are, and who is
  watching. Taking land gives you people who may not want you.
- Drawing borders is described in [Map and territory](map-and-territory.md#drawing-a-peace).

## Not solved yet

The prototype has movement, supply, encirclement, a very simple fight, and a
general who picks roads and places guards. Missing:

- Generals who react. Cut-off units now wait and surrender instead of breaking out.
- Fighting that depends on terrain, weather and equipment.
- Air, sea, and fronts with hundreds of units.
- How many can use one road or track at a time.
