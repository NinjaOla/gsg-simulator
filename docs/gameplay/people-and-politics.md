# People and politics

**People compare their life with what they expected.** That one rule makes the
country feel alive.

## Age and population

**Design decision:** track age only. Start with one demographic group per
populated province. [Split and merge groups](dynamic-demographics.md)
when control or administration changes. Use 101 whole-person counts: ages 0
through 99 and a final 100+ group. No split by sex, no age arrays on the
1 km map and no separate simulation for each settlement. Sum the counts
across states for national statistics. The social groups below are a
different breakdown of the same people, not another set of residents.

Settle births and deaths monthly, not on every tick. Use birth rates per
1,000 residents, not births per woman. Births enter age zero; deaths
depend on age. Carry fractional remainders for vital rates and age
survivors on an annual boundary in the first version. Keep survivors
in 100+ once they reach it.

**Laws set eligibility ages.** Apply the governing country's current
workforce and pension laws separately to each state's age counts. When a
law takes effect, recalculate eligibility without changing anyone's age.
For example, raising the pension age from 65 to 67 changes eligibility for
ages 65 and 66 unless the law protects existing recipients. It does not
automatically put them in work. People can qualify for a pension and still
be legally allowed to work. A baby boom affects workforce eligibility only
when those children reach the legal working age.

[PopulationSystem](../../src/SimEngine.Game/Population/Growth/PopulationSystem.cs)
uses births minus deaths in Earth Demo. Packs without `ageProfiles` retain
the province net growth rule. `PopulationVariables.ProvinceAges` exposes the
settled counts; workforce and pension rules belong to other systems.

### When a border changes

The ledger supports the following transfers in tests. The military game
does not yet supply settled borders. Use the [population grid](map-and-territory.md#places-and-cities) to work
out **how many** residents change administration, and the source state's
age shares to estimate **which ages** transfer. Occupation can split a
group without changing administrative totals. Use the group's current
cohorts on liberation or annexation, not a fresh sample of its province.

If Finland gains territory with 10,000 residents and 18% of Finnmark is
under 15, about 1,800 of the transferred residents are children. Allocate
the 10,000 across all ages proportionally. Round down, then give remaining
people to the largest fractional remainders, breaking ties by age. Subtract
and add the exact same counts. The receiving state's new shares follow
from its totals, not an average of two percentages. This preserves every
age group globally. A local baby boom before the split is averaged across
Finnmark; one after the split is tracked in the new group.

## Who lives in a state

Four groups, each with its share, living standard, expectations, satisfaction and
political views:

| Group | Lives on | Feels first |
| --- | --- | --- |
| Rural | Low wages, food prices | Fuel, droughts, distance |
| Workers | Wages | Prices, closed factories |
| Professionals | High wages | Taxes, services, freedom |
| Owners | Profits and interest | Taxes, seizures, strikes |

Later: students, soldiers, pensioners and minorities, but only when a decision
needs them.

## How opinions move

```text
living standard  −  what people expect  →  satisfaction
low satisfaction  →  away from the system in power, towards its opposite
propaganda  ×  how unhappy people are  →  extra pull in one direction
```

Expectations follow reality slowly. A rich country in decline is therefore angrier
than a poor country that improves. Tested with a 25% fall in living standards:

| Situation | Socialist support |
| --- | --- |
| Market economy, good times | 16.5% |
| Market economy, slump | About 22% |
| Good times with socialist propaganda | 18.7% |
| **Slump with socialist propaganda** | **About 30%** |
| *Planned* economy, slump | 11.5%, and liberals and conservatives rise |

It works in both directions, and propaganda alone does little.

Five movements to start with: socialist, social democrat, liberal, conservative,
nationalist. Parties are later built from them, with leaders and promises.

## Stability

| Option | Problem or strength |
| --- | --- |
| A. A bar from 0 to 100% with bonuses | You wrote it yourself: "100% = 10% better" explains nothing |
| B. Only events | Feels random |
| **C. Four reasons to accept the government** | You see *what* holds the country together, and what would break it |

| Pillar | Comes from | Lost by |
| --- | --- | --- |
| **Delivery** | Life is as good as expected | Slumps, shortages, blackouts |
| **Consent** | People had a say | Broken promises, stolen elections; richer people ask for more of it |
| **Order** | Laws work, police are trusted | Strikes, crime, unpaid police |
| **Pride** | Shared purpose | Humiliation, lost wars; grows with real success |

A summary is shown, but it gives **no bonuses**. Consequences come from the parts:
low delivery → strikes → less output. Low consent → protests → elections or force.

## Losing power

You play the country, not a party, so losing an election does not end the game.

| Country type | When support is gone |
| --- | --- |
| Free elections | A new government with new promises. It locks some of your options for a while (its programme) and opens others |
| Little freedom | After about half a year in crisis: collapse, coup or revolution. Laws, ownership and allies can flip overnight |

## Dictators

A dictator has no consent to fall back on and lives on delivery and order. Tested:

- One who raises living standards for 15 years **stays in power**.
- Stability sinks slowly anyway (about 540 → 517 of 1,000), because richer people
  want a say.
- In a slump the same government falls to 385. Crisis begins at 380.

Repression buys order now, and costs consent, skilled people who leave, and honest
reports: a frightened minister tells you what you want to hear.

## The Olympics

Hosting gives pride. The bill is judged by how people live. Tested:

| Country | Satisfaction | Stability |
| --- | --- | --- |
| Rich, doing well | +30 | +38 |
| Rich, in a slump | −71 | −29 |
| Poor, in a slump | −114 | −5 |

The same rule fits other prestige projects: a palace, a moon mission, a new
capital.

## What the player does here

- **Laws:** 20–30 that matter (press freedom, strikes, ownership, conscription),
  each with who gains and who loses. Not 100.
- **Promises:** public, with a date. Kept ones build consent; broken ones cost more
  than never promising.
- **Parliament** (step 2): some laws and budgets need a majority. You bargain
  with changes to the law, not with points.
- **Media:** fund, free, censor or run campaigns, also in other countries.

## Not solved yet

Migration, religion, language and minorities, and terror are left out on purpose.
Migration comes first. Compare jobs, housing costs and living standards at
both ends. A move adds residents to one settlement and takes them from another,
even within the same state. See [Alta over 100 years](map-and-territory.md#making-alta-a-hub-over-100-years).
