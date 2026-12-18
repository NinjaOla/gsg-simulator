# Simulation inspirations

This is a design exploration, not a feature specification or a commitment to a
particular setting, release order, or implementation. The aim is to capture a
deep simulation in which the player's decisions matter because the world has
people, institutions, scarce resources, geography, and memory.

## Inspiration and source

The main reference is [Geoplanetical's Steam page](https://store.steampowered.com/app/940230/Geoplanetical/),
including its description, promotional screenshots, and
[roadmap image](https://shared.fastly.steamstatic.com/store_item_assets/steam/apps/940230/extras/18c83fc0d6c5c0a776abf03647b2d834.avif).
The store page describes a living geopolitical simulation with interconnected
political, economic, social, diplomatic, and military systems. Its screenshots
illustrate, among other things, supply-chain inspection, legislative votes,
strategic warfare, infrastructure investment, and an agenda of upcoming
decisions.

The roadmap lists possible additions without dates or a defined priority,
including deeper trade, telecommunications, cyberattacks, rebels, more
international organizations, political leaders, future technology, and space
exploration. It also names continuing work on AI, diplomacy, and stability.
Promotional screenshots and a roadmap are not proof that every depicted feature
is complete or currently available. Everything below is **our own proposed
design**, not a description of Geoplanetical's internal implementation.

## The design north star

**Simulate the reasons things happen, not just the results.**

A government can allocate money to hospitals, but money alone does not create
trained staff, medicine, beds, or public trust. A country can sign an import
agreement, but the goods must exist, be affordable, and reach it through
available routes. A state can order mobilization, but soldiers, equipment,
transport, public support, and time impose limits.

The interesting game is the tension between these constraints:

- **Resources are shared.** Workers, goods, infrastructure, and public money
  have competing uses. Strengthening one priority can weaken another.
- **Institutions mediate power.** The player can propose a policy without
  necessarily having the authority, votes, or administrative capacity to enact
  it. Other actors have interests and can say no.
- **Actions have time horizons.** A subsidy can help immediately, while training
  workers or expanding capacity takes longer. Promises can outlive governments.
- **Local conditions matter.** A national surplus can coexist with a provincial
  shortage if goods, people, or services cannot reach the right place.
- **History matters.** Debt, damaged infrastructure, exhausted reserves, skills,
  trust, and previous agreements shape future choices.
- **Consequences are legible.** The player should be able to follow a causal
  chain and identify which decisions might change it.

This is not a request for maximum detail everywhere. A small number of
interacting, understandable mechanisms is more valuable than hundreds of
isolated modifiers. Complexity should create meaningful choices, not require
the player to micromanage every transaction.

## The world we want to model

Consider the world as several layers of state that interact rather than as
independent minigames:

| Layer | Persistent state | Examples of decisions and consequences |
| --- | --- | --- |
| Geography and infrastructure | Provinces, resources, routes, facilities, damage | Where to invest; a damaged port limits imports. |
| People and society | Population groups, employment, skills, needs, wealth, support | A price shock hurts groups differently; workers may move or organize. |
| Production and exchange | Capacity, input requirements, stocks, demand, trade | A factory competes for electricity and workers; buyers seek other suppliers. |
| Government and institutions | Treasury, obligations, laws, offices, legislatures | A budget can be affordable but politically blocked. |
| Countries and diplomacy | Interests, commitments, relationships, access and disputes | A sanction changes both political relationships and real trade opportunities. |
| Security and conflict | Forces, readiness, supply, control, casualties, war support | Equipment and logistics constrain operations; war affects civilians and production. |
| Knowledge and environment | Skills, research, adoption, natural stocks, climate pressures | Discovery is not immediate adoption; depleted resources change future options. |

These are conceptual boundaries, not a demand for one class or actor per row.
Each important quantity should have an owner, a unit, a location or scope, and
a clear update rule. Avoid storing several independently writable copies of the
same underlying fact.

## Systems to explore

### People, livelihoods, and social groups

People should be more than a single national approval score. Start with a
manageable number of aggregate groups per province, differentiated by role
and material circumstances rather than simulating every individual. Potential
dimensions include employment, income, savings, skills, age, access to
services, and political interests. Introduce a dimension only when it changes
decisions or explains a result.

- Households earn income, pay taxes and living costs, consume goods, and may
  draw down savings. Being employed is not the same as being able to afford
  necessities.
- Different groups are exposed differently to rising food prices, unemployment,
  taxes, rent, or service cuts. A policy can have winners and losers even when
  the national average improves.
- Sustained unmet needs may reduce satisfaction and trust, encourage migration
  or organizing, and eventually create political pressure. Conditions should
  accumulate and recover over time, rather than flipping a permanent unrest
  switch after one bad tick.
- Migration needs both a reason to leave and a plausible destination. Moving
  people changes the labor force and demand in both places; skills should not
  be created or destroyed merely by moving.
- Later, unions, employers, civil organizations, and regional movements can
  represent organized interests. Their bargaining power should follow from
  membership, institutions, and circumstances.

**Choice:** compensate households, subsidize a good, negotiate wages, or invest
in production. Each addresses a different cause and distributes costs
differently.

### Production, consumption, and markets

Model the economy as flows constrained by real capacity, not as money appearing
from an abstract growth percentage. A sector or facility transforms inputs,
labor, and capacity into output over time. Keep the first set of goods small:
each additional good should create a distinct constraint or decision.

- Track **stocks** separately from **flows**: a reserve is measured in units;
  production, consumption, and deliveries are units per period. A factory with
  nominal capacity cannot produce without its required inputs and labor.
- Demand includes households, production, construction, government, and later
  the military. If supply is insufficient, an explicit allocation rule
  determines who receives what. The rule must be deterministic and visible,
  not an accidental consequence of iteration order.
- Prices can communicate scarcity and shape future behavior, but price alone
  does not magically deliver a physical good. A later market model should
  distinguish a desire to buy from purchasing power and actual delivery.
- Businesses or sector aggregates can hire, reduce output, or invest in
  response to expected demand and costs. Investment requires financing,
  construction resources, and time; it may be a mistake if demand later falls.
- Resource extraction should eventually distinguish reserves, extraction rate,
  accessibility, and environmental cost. Depletion should matter on the
  timescale of the campaign rather than functioning as an arbitrary timer.

**Choice:** an energy subsidy can keep factories open now, but it costs money
and may delay investment in less vulnerable energy sources.

### Trade, logistics, and strategic dependence

Trade should connect actual surpluses and deficits. A contract is not the
same thing as a shipment, and a shipment is not the same thing as an arrival.
Even an initially simplified trade model should make capacity and ownership
explicit.

- A route can have available capacity, travel time, costs, and access
  restrictions. Multiple users may compete for the same bottleneck.
- Imports depend on a willing supplier, available goods, the buyer's ability to
  pay, and a usable route. A sanction or blockade can affect either party and
  can have consequences beyond the targeted relationship.
- Reserves buy time but have acquisition, storage, and opportunity costs.
  Diversification trades efficiency for resilience; domestic production can
  reduce exposure but still depend on imported inputs.
- Trade agreements and transit rights should change what actors *can* do or
  the cost of doing it, not simply grant an unrelated national bonus.

**Choice:** import cheap grain through one exposed port, maintain a costly
reserve, or invest in alternative suppliers and transport.

### State capacity, budgets, and public services

Distinguish a government's desired policy, its legally authorized budget, what
it actually pays for, and what services are delivered. A funded target is not
necessarily an achieved outcome.

- Taxes draw on identifiable activity or incomes; tax rates, taxable bases,
  collection capacity, and compliance need not be the same thing.
- Spending has recurring obligations and may compete with debt service,
  procurement, and investment. Borrowing can move costs through time rather
  than make them disappear. Avoid implying that debt is always good or bad.
- Services use workers, facilities, supplies, operating funds, and access.
  Hospital capacity, for example, may be limited by trained personnel even if
  a building and budget exist.
- Administrative reach affects how quickly a new policy is implemented and
  whether benefits actually reach intended recipients. Better administration
  itself costs resources and takes time.
- Public investment has stages: approval, financing, construction, operation,
  and maintenance. Record commitments separately from money already spent.

**Choice:** raise pay to retain nurses, build a hospital for future capacity,
or buy supplies to use the capacity already available.

### Institutions, politics, and legitimacy

Politics should determine whose interests can be represented and how policy
becomes binding, not merely add a popularity meter over an otherwise
unconstrained state.

- Laws and institutions define who may propose, approve, veto, implement,
  or overturn a decision. A minimal model could begin with one legislature,
  a government, voting blocs, and a few laws.
- Parties and factions evaluate policies through interests, ideology,
  commitments, relationships, and strategic incentives. Support is not
  automatically bought by a high generic relationship value.
- Elections, coalitions, confidence votes, and succession change who holds
  authority. Losing office need not destroy the world or erase commitments.
  An opposition role is an appealing longer-term possibility, not a
  requirement for the first country-control loop.
- Promises should have an accountable owner, a deadline or term, and an
  observable fulfillment condition. Failure can affect credibility even if it
  arose from circumstances outside the government's control.
- Legitimacy is distinct from approval: someone may dislike a government while
  accepting its authority, or support a policy while distrusting the
  institution enforcing it.

**Choice:** win votes through compromise, spend political capital, postpone
reform, or risk an election. Institutions should make these genuinely
different paths.

### Diplomacy and organizations

Countries need goals, constraints, and memory rather than a single opinion
number. Their interests can overlap even when their governments dislike each
other, and an ally can refuse a request that conflicts with its obligations.

- Represent agreements as specific obligations and permissions: duration,
  parties, conditions, and consequences of breach. Examples include transit,
  market access, aid, defense commitments, and ceasefires.
- Negotiations can exchange commitments rather than instant modifiers. A
  proposal should make clear what is requested, what is offered, who must
  ratify it, and when it expires.
- Diplomatic pressure is credible when backed by actual dependencies or
  capabilities. Sanctions, aid, military guarantees, and mediation all have
  costs and possible unintended consequences.
- International bodies can provide voting procedures, membership rules, and
  collective commitments. Start with generic mechanics before modeling many
  named real-world institutions.

**Choice:** protect a trade relationship, honor an ally's request, or preserve
domestic support when those goals conflict.

### Military, security, and the home front

Conflict should use the same economy, geography, and population as peacetime.
Military strength is not an isolated number that ignores production or
logistics.

- Recruitment and mobilization draw people away from civilian employment.
  Units need equipment, fuel, supplies, maintenance, and replacement personnel.
- Geography, transport, access, and control shape supply. Occupation is
  different from legal ownership; a ceasefire is different from a final peace.
- Let players set strategic objectives and constraints, with subordinate
  planning as a possible later layer. Automated execution must remain
  inspectable and overrideable rather than becoming a black box.
- Losses, disruption, displacement, and war duration affect households,
  production, politics, and willingness to continue. Civilian consequences
  should not be reduced to a free tactical bonus.
- Intelligence can introduce uncertain or delayed information. What a country
  believes should be distinguished from the authoritative underlying state.

**Choice:** pursue an offensive now, conserve scarce supplies, or negotiate
while domestic support and industrial capacity still allow it.

### Weather, climate, and a changing planet

The globe should be a physical world that changes the decisions countries face,
not just a map on which independent economies operate. Weather, climate,
energy, land use, and human adaptation can form one of the game's deepest
long-term systems.

Distinguish three layers:

- **Weather** is the short-term state of a place: temperature, rainfall, wind,
  storms, and similar conditions. It varies by location and season.
- **Climate** describes the longer-term distribution of those conditions.
  A warming climate changes the likelihood and severity of some conditions;
  it does not mean every day or every region is warmer than before.
- **Exposure and vulnerability** determine consequences. The same heatwave can
  have very different effects depending on population, buildings, power
  supply, healthcare, working conditions, and access to cooling.

Potential connections:

- **Food and water:** rainfall, temperature, soil moisture, and irrigation
  affect agricultural yields. Drought can reduce harvests and water availability
  at the same time. Reservoirs and groundwater provide buffers but are not
  unlimited.
- **Energy:** wind, sunlight, water availability, and temperature influence
  both electricity supply and demand. Heat can increase cooling demand and
  constrain some generators or transmission equipment; drought can reduce
  hydropower and cooling water.
- **Health and labor:** heat affects vulnerable groups, outdoor workers, and
  health services. Cooling and adaptation can reduce harm, but require
  electricity, equipment, money, and time.
- **Infrastructure and logistics:** floods, storms, fire, and heat can damage
  facilities or interrupt transport and electricity. Maintenance, warning
  systems, and resilient construction reduce exposure but do not guarantee
  safety.
- **Migration and politics:** recurring losses or declining livelihoods can
  encourage relocation, increase pressure on housing and services elsewhere,
  and create disputes over responsibility and support.
- **Land and ecosystems:** deforestation, land management, water extraction,
  and restoration can affect local flood risk, agricultural resilience,
  biodiversity, and carbon storage. Benefits and tradeoffs depend on place
  and the time allowed for recovery.

Weather events should be correlated in space and time rather than rolling an
unrelated disaster for every province every day. Seasons, regional climate,
recent conditions, and long-term warming can inform a constrained stochastic
model. Floods, droughts, and storms should result from or be consistent with
the modeled conditions, rather than appearing as arbitrary unrelated penalties.
Not every extreme event should become more frequent everywhere: impacts depend
on the specific hazard, geography, and the chosen climate model.

### Greenhouse gases and global warming

The energy transition matters because today's production and consumption can
change the climate that future generations inherit. A useful simplified model
could connect:

1. Fuel use, industrial processes, agriculture, and land-use change to
   greenhouse gas emissions, with each source recorded once.
2. Emissions and modeled removals to atmospheric greenhouse gas stocks.
   Emissions are a **flow**; atmospheric concentration is a **stock**.
   Natural sinks and deliberate removals have limits and their own timescales.
3. Atmospheric concentrations to a long-term global temperature response,
   including delayed warming and ocean heat uptake. Map the global signal to
   regional climate changes using an explicit, documented approximation.
4. Regional climate changes to shifts in weather risks, water availability,
   sea-level exposure, ecosystems, and other outcomes over time.

Burning fuel releases waste heat, but the principal driver of long-term
human-caused global warming is the increased heat trapped by greenhouse
gases, not simply all the energy humans use being released as heat. Likewise,
cutting emissions slows the accumulation of greenhouse gases; it does not
automatically return temperatures to their earlier level.

This should be an intentionally simplified and calibrated game model, not a
claim to forecast real weather or assign a particular disaster to a single
emitter. Record starting conditions and assumptions, allow scenario
uncertainty, and explain whether warming is measured relative to a
preindustrial baseline or another reference period. A fictional world should
be able to provide different starting data and parameters.

### Energy systems and the green transition

Energy is a connection between industry, household welfare, security, and
climate. A country should be able to change its energy mix, but a transition
is a sequence of investments and adjustments, not an instant switch from
“dirty” to “clean.”

- **Demand:** households, services, industry, transport, and construction
  require different forms of energy. Electrification can reduce direct fuel
  use while increasing electricity demand; efficiency can reduce the energy
  needed for the same service.
- **Supply:** fossil, nuclear, hydro, wind, solar, and other sources have
  different construction times, operating costs, fuel or resource needs,
  emissions, and constraints. Some sources depend strongly on weather; others
  depend on fuel, cooling, maintenance, or reliable infrastructure.
- **Grid and balancing:** installed power capacity is not the same as energy
  delivered. Generation, demand, imports, storage, and transmission capacity
  must be reconciled over a defined period. Storage shifts energy through time
  and incurs losses; it does not create it.
- **Investment and supply chains:** new generation, grid connections, storage,
  insulation, public transport, and industrial equipment require finance,
  land, materials, skilled workers, and construction capacity. A renewable
  project can reduce fuel imports while increasing demand for other materials.
- **Transition costs and benefits:** closing or converting facilities affects
  workers, local tax bases, asset owners, and energy prices. Cleaner air,
  lower fuel exposure, new employment, and reduced emissions may materialize
  at different times and in different places.
- **Policy instruments:** standards, carbon pricing, subsidies, public
  investment, retraining, research, and support for affected households
  change incentives and capabilities in different ways. A policy's political
  feasibility and distributional effects matter as much as its stated goal.
- **Security and diplomacy:** countries can cooperate on grids, research,
  financing, and shared emissions goals, or compete for minerals, technology,
  and industrial capacity. Carbon-intensive exporters and vulnerable
  importers will have different interests.

Track direct emissions at the point they occur so that electricity emissions
are not counted again when a factory consumes the power. Consumption-based
reporting, if added, should be a separate attribution view rather than a
second addition to global emissions. Likewise, lower operational emissions
need not mean zero lifecycle impacts; add construction and supply-chain
emissions only when those flows are actually modeled.

**Choice:** keep a fuel plant running for near-term reliability, build
lower-emission generation and grid capacity, or combine a gradual transition
with efficiency and support for affected workers. Each route has distinct
costs, dependencies, and risks; none should be a universally correct button.

### Example: a hotter world creates a new energy problem

This is a possible multi-year chain, not an inevitable scripted outcome:

1. Global greenhouse gas emissions accumulate over time. The modeled climate
   warms with a delay, shifting a region's distribution of hot days.
2. During a particular summer, a heatwave raises electricity demand while
   low river levels restrict hydropower and some cooling-dependent generation.
3. A grid with limited spare capacity imports electricity, draws on storage,
   or rations demand. The choices depend on available connections, reserves,
   and the rules for allocating shortages.
4. Households without affordable cooling and outdoor workers face greater
   risks. Hospitals face more demand while needing reliable electricity
   themselves; affected firms may lose output.
5. The government can fund immediate relief and later invest in insulation,
   grid capacity, storage, cleaner generation, water management, or health
   preparedness. These measures compete for money, workers, and materials.
6. Additional fossil generation may help address the immediate shortage but
   also consumes fuel and produces emissions. Lower-emission capacity can
   reduce future emissions and import exposure, but must actually be built
   and integrated into a reliable system.

Climate change is a shared global problem: one country bears only part of the
cost or benefit of its own emissions decisions, while exposure, wealth, and
historical contributions differ. That makes agreements, financing, credibility,
and adaptation meaningful diplomatic and political questions.

### Research and other long horizons

The long game should be about changing capabilities and dependencies, not
simply stacking permanent technology bonuses.

- Research produces knowledge; adoption requires investment, skills,
  infrastructure, and time. A country can know how to build something without
  being able to deploy it at scale.
- Education, migration, and research compete for scarce expertise. A research
  partnership can accelerate learning without instantly transferring an
  entire industrial base.
- Renewable resources may recover if use stays within their capacity; finite
  deposits can decline. The depth of each environmental model should follow
  the decisions and consequences it actually supports.
- Space, future technology, and planetary development are interesting
  long-term extensions only if they use the same principles of resources,
  logistics, governance, and delayed consequences.

## Example: one shock, several valid responses

This is a **proposed** chain, not existing gameplay or a claim about exact
Geoplanetical mechanics:

1. A country normally imports fuel through a port. A disruption cuts the
   amount that can arrive; existing reserves initially hide the problem.
2. As fuel stocks fall, electricity production becomes constrained. Available
   electricity is allocated according to an explicit policy and capacity.
3. Factories receive less power, reducing output and potentially wages. Food
   processing and public services may compete for the same electricity.
4. Households face lower income or higher prices. Affected groups lose
   satisfaction over time; firms and workers press for different responses.
5. Lower activity reduces some tax receipts while emergency support increases
   spending. Political blocs disagree on how to respond.
6. The government can release reserves, buy from another supplier, ration
   power, subsidize households, or accelerate new capacity. Each response
   has an expense, delay, distributional effect, or dependency.
7. Once supplies recover, output need not bounce back instantly: depleted
   reserves, debt, damaged trust, and delayed investment can persist.

None of these outcomes should be a scripted guarantee. They depend on the
country's starting conditions, available options, and other actors' decisions.
The same disruption can be a crisis for one country and a manageable cost for
another.

## Information and player experience

The simulation is only as playable as its explanations. The referenced
screenshots are particularly useful here: they show input/output flows,
proposed legislation with expected support, project commitments, and a
prioritized agenda.

- **Explain a value:** show the current figure, relevant contributing factors,
  units, reporting period, and what changed since the previous report.
- **Trace a bottleneck:** let the player follow a shortage from consumption
  back through stocks, deliveries, production, inputs, and route capacity.
- **Show obligations and deadlines:** surface votes, treaty responses, projects,
  resource shortages, and election dates in a prioritized agenda. Distinguish
  a required decision from an informative warning.
- **Preview, then report:** show known costs, permissions, likely consequences,
  and uncertainty before a decision. Afterward, distinguish an accepted order
  from an executed action and show the actual result.
- **Separate fact from estimate:** domestic data may be delayed or incomplete;
  foreign intelligence can be uncertain. Do not expose hidden authoritative
  values in multiplayer merely to make a tooltip convenient.
- **Support multiple levels of attention:** headline indicators should lead to
  drill-downs, not replace them. Offer automation and defaults that the player
  can understand and change.

Explanations need not claim perfect causality. If several factors interact,
show the actual recorded inputs and model contributions rather than inventing
an authoritative-sounding reason after the fact.

## A first playable vertical slice

Begin with a small, testable economy built around food. This is a recommended
direction, not an already implemented system.

**Scope:** two countries, a few provinces, one food good, provincial stocks,
food production and household demand, a simple transport limit, a treasury,
one measure of shortage pressure, and one player order to move or release
food. Initially use a transparent fixed price or no price at all; add a price
mechanism only when purchasing power and allocation have defined semantics.

**Illustrative weekly settlement:**

1. A capital starts with 70 food units and needs 100 this week. A port starts
   with 40, needs 15 locally, and has capacity to ship 20 this week.
2. A player orders 30 units sent from the port. If the order is valid when
   applied, reserve 30; the remaining 10 are available for local consumption.
3. Ship 20 this week, leaving 20 at the port, of which 10 remain reserved for
   the order. The capital now has 90. No food has been created or duplicated.
4. The capital consumes 90 and has a shortage of 10. The port consumes its
   10 unreserved units and has a shortage of 5. The 10 reserved units remain
   at the port for the outstanding order.
5. Shortage pressure updates from the result. The player can inspect why
   each place fell short and cancel the remaining order if the rules allow.

This example intentionally makes a hard tradeoff: saving food for the port
requires changing the order or its reservation policy; it is not automatically
available just because it physically remains there. Define when reservations
expire, what happens when ownership or route access changes, and whether
partial orders are allowed before implementing the feature.

**Acceptance for this slice:** the player can see the problem, make a
meaningful choice, observe a consequence in both provinces, and explain it.
Scenarios should cover insufficient goods, competing orders, route
interruption, cancellation, ownership changes, and save/load during an
outstanding order.

## Grow by adding connections, not disconnected features

The following is a dependency-oriented sequence to evaluate, not a scheduled
roadmap. Each stage should leave a playable, understandable game:

1. **Food and movement:** stocks, production, consumption, shortages, limited
   transport, player orders, and explanations.
2. **Livelihoods and public finance:** employment or income, affordability,
   taxes, support payments, and clear government budget constraints. Decide
   how the existing abstract income model is replaced or coexists so the same
   production is not counted twice.
3. **Capacity and investment:** an input-dependent producer, a construction
   project, labor competition, and maintenance. Add energy when it creates a
   useful bottleneck, not just another number.
4. **Trade and country behavior:** a second country can exchange goods through
   constrained routes. Introduce limited AI decisions and agreements with
   explicit costs and obligations.
5. **Politics and services:** social groups, a minimal legislature, voting on
   a budget or law, and one service with staff and supply constraints.
6. **Weather, energy, and long horizons:** start with seasonal weather affecting
   food or energy; then connect actual fuel use and emissions to a simplified
   global climate and regional risks. Build diplomacy, military supply, and
   research on the same underlying people, resources, and institutions.

At every stage, check that a new feature creates a new decision and at least
one meaningful connection to an existing system. Avoid expanding the number of
goods, countries, and rules before the core flows remain understandable and
stable over long runs.

## Fit with this repository

The current [README](README.md) describes a running multiplayer-capable
foundation with monthly population and treasury changes, a console and globe
client, and save/load. Population is currently an aggregate per province;
the default economy collects abstract monthly income. Country-specific player
actions and country AI are not yet implemented. Narrative events and decisions
exist, including weighted choices for uncontrolled countries, but they are not
a general country AI or the proposed systems above.

The architecture provides useful foundations:

- `SimulationEngine` owns authoritative state and scheduled systems;
  `GameSessionActor` owns the engine. A future player or AI controller proposes
  commands through the same authoritative path, and the engine applies them at
  tick boundaries. Clients do not read or mutate the engine directly.
- Put gameplay rules and persistent domain state in `SimEngine.Game`, keeping
  the engine and game free of Akka dependencies. Server actors coordinate
  sessions and commands rather than becoming an alternative simulation.
- Use state, variables, and declared system dependencies for calculations.
  Deferred events communicate completed facts; they are delivered after systems
  run and are not a same-tick calculation pipeline. Narrative events can
  express choices and context, but should not replace underlying material
  rules with scripted bonuses.
- Make cadence and timing explicit. If a weekly system needs monthly output,
  define the stored value or accumulator and its period. For feedback loops,
  decide which prior-period values are read or which calculation has one owner;
  do not rely on registration order to resolve cycles.
- Persist new authoritative state and deterministic random streams through the
  existing save/load mechanisms. Static content remains locally loaded and
  content-hash checked; clients receive permitted dynamic views through the
  existing protocol and state cache.

## Design and engineering guardrails

- **Conservation and accounting:** goods must have a source and destination;
  transfers must not duplicate stock. Specify money creation, taxes, debt, and
  write-offs explicitly instead of assuming every change is a transfer.
- **Determinism:** define stable ordering, rounding, overflow handling, and
  seeded randomness. Simultaneous claims on scarce resources need a deliberate
  tie-break or allocation rule.
- **Bounded feedback:** prices, expectations, satisfaction, and investment
  should respond on understandable timescales. Avoid uncontrolled oscillation,
  instant recovery, and permanent collapse from one small shock.
- **Environmental time and scale:** keep short-term regional weather separate
  from long-term global climate. Seed and save weather randomness and relevant
  stocks, choose explicit sampling intervals, and verify that changing tick
  resolution does not silently change the intended rates or probabilities.
- **Scale:** aggregate where individual detail has no meaningful gameplay
  effect. Benchmark representative world sizes and long campaigns before
  multiplying entities, goods, or per-tick calculations.
- **Visibility:** maintain enough information to explain important outcomes,
  but bound historical data and protect hidden information. A public report
  and a complete server-side ledger need not contain the same facts.
- **Robust scenarios:** test conservation, insufficient supply, simultaneous
  orders, extreme values, no route, interrupted projects, ownership changes,
  and save/load. Run longer simulations to identify runaway debt, population,
  prices, or shortages, not just whether a single tick succeeds.
- **Content and calibration:** distinguish game assumptions from historical
  data. Record units, provenance, date, and uncertainty for real-world
  starting values; support synthetic worlds so the rules are not tied to one
  country or date.

## Questions to resolve through prototypes

1. What is the player's primary identity: the state, a government, a party, or
   a selectable role? How should a loss of power work in multiplayer?
2. Which economic flows must be physical and local, and which can be safely
   aggregated by region or country?
3. When supply is scarce, who allocates it: market rules, institutions, player
   priorities, or a combination? How are competing claims resolved fairly?
4. How much information is public, delayed, estimated, or secret? What does
   each player or AI controller have permission to observe?
5. How should the simulation reconcile real-world plausibility with readable,
   balanced gameplay and alternative or fictional settings?
6. Which decisions should be directly controlled, delegated, or automated,
   and how can the player understand or override automation?
7. What simulation speed, world size, and campaign duration must remain
   responsive on representative hardware?

The answers should come from small playable experiments and observed behavior,
not from committing to the largest possible feature list in advance.
