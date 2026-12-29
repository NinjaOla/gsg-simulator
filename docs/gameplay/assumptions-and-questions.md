# Assumptions and open questions

## Assumptions I made

Change any of them; the last column says what it would cost.

| # | Assumption | If you disagree |
| --- | --- | --- |
| 1 | You play the country itself. Elections change your options, never end the game | Playing a party or leader changes the politics plan a lot |
| 2 | Peace should be interesting on its own; most play time has no war | War moves up in the build order |
| 3 | No fixed territory tiles. Population and weather grids do not define control | |
| 3b | The world gets main roads and large rivers only; the rest is open country | More detail works, but costs data and drawing |
| 4 | Small provinces are merged into about 2,600 states | Keeping all 4,596 also works, with more lists to read |
| 5 | The player draws orders; units are not moved one by one | Direct control means far more interface and AI work |
| 6 | 12–15 goods in the end, 7 now | More goods mean more clicks or more hidden automation |
| 7 | Ordinary buildings are not placed by hand | |
| 8 | Real countries and data, but history is free from day one | Scripted history needs a lot of content |
| 9 | Economy monthly, supply daily, war every six hours | |
| 10 | Every gameplay number is a whole number, so all players and saves agree | Already a rule in this project |
| 11 | AI countries use the same orders as players and do not cheat | |
| 12 | Nothing gives a bare percentage bonus | |

## Data

| Data | Used | Weakness |
| --- | --- | --- |
| Population and cities | [Pack-specific grids and settlement sources](map-and-territory.md#where-the-map-comes-from) | Census and estimate years differ from one another and from the campaign date |
| GDP | Natural Earth in the prototype | From 2019, while games start in 2000 |
| Energy mix, fuel exporters | My rough numbers | Needs a real source |
| Roads, rail, rivers, places | Nordic gameplay networks and global Natural Earth previews | A visible line need not be routable. Keep share-alike data separate |
| Deposits, heights | Nothing yet | Needs collecting, with licences checked |

## Questions only you can answer

My default is what happens if you say nothing.

1. **Start year?** 2000 means 25 years of known history and 3G auctions, but needs
   data from 2000. Population for 2000 exists (GHS-POP). *Default: move the start to about 2020, where data is better.*
2. **How dark may it get?** Repression, propaganda and occupation are in the plan.
   Nuclear war, famine as a weapon and ethnic cleansing need a clear choice.
   *Default: consequences are shown, atrocities are not an action you can click.*
3. **Must ministers obey?** *Default: limits always, skill varies, disagreement is
   open.* See [Delegation](delegation.md#must-a-minister-obey).
4. **Multiplayer or single player first?** The server supports both. *Default:
   design for single player and never block multiplayer.*
5. **How long is a campaign?** *Default: 20–30 years in 15–25 hours.*
6. **First country?** *Default: Norway. Small, strong power story, oil, and
   neighbours to trade with.*

## Biggest risks

| Risk | What to do |
| --- | --- |
| Many systems, no fun | Stop and judge after "The dry winter" |
| The player cannot see why | No system is finished without its "why?" view |
| The economy becomes unstable again | Run the 30-year test on every change |
| AI countries behave stupidly | Same brain as the ministers, so players find the mistakes early |
| Data work grows without end | Rough numbers first, real sources for one region at a time |
