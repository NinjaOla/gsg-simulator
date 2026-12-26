# Weather forecast: future spec

**Status: idea, not built.** Written December 2026. Needs the optional
[WeatherSim engine](world-weather-model.md#optional-the-weathersim-engine).

## Goal

Players see the expected weather for the next 30 days, on the globe and in the
console. The first days are nearly right; later days can be wrong. A forecast helps
with choices such as when to move an army or prepare for a hurricane.

Not included: past weather, forecasts for the regional weather model, and forecasts
of quakes or eruptions.

## What exists today

- `Forecast` in WeatherSim.Core copies the world, runs the copy ahead in the
  background and writes down nine values per cell and day. The browser's "Look ahead"
  uses it.
- The nine values (`Outlook`): rain, snow, average, coldest and warmest temperature,
  wind east, wind north, pressure and strongest wind.
- `World.Nudge` disturbs the air slightly. After two or three weeks the weather is
  a different one with the same climate.
- The game fetches maps of the current hour with `GetWeatherMapAsync`.

`Forecast` can't be used as it is: it is exactly right, it foresees random quakes, and
it doesn't retry when the simulation becomes unstable, as `LiveWeather` does.

## Size and time

18,048 cells, 2 bytes per value, before compression. Calculated, not measured.

| 30 days | Size |
|---|---|
| One value, daily | 1.1 MB |
| **Nine values, daily** | **10 MB** |
| All 14 maps, daily | 15 MB |
| All 14 maps, hourly | 360 MB |

One forecast takes about 22 seconds on 8 cores: 720 hours at the measured 31 ms.
That comes on top of the game's own weather, about 0.75 seconds per game day.

## How to make it uncertain

| | A. Run a disturbed copy | B. Run an exact copy and add errors |
|---|---|---|
| Errors | Grow by themselves; the maps stay believable | Must be invented for each value, and still fit together |
| Extra work per game day | 22 s divided by the days between forecasts | About 0.75 s: only one new day is added |
| Can players work out the true weather? | No, the server never sends it | Perhaps, if the errors are too regular |

**Recommended: A, with a new forecast every 7 game days.** That is about 3 seconds
of extra work per game day. Choose B if that is too slow at high game speed.

The copy needs its own random seed and must have random quakes turned off. With the
game's seed, it would use the same dice for new hurricanes.

## Server

1. Make the first forecast in the background when the game starts. The game doesn't wait.
2. At midnight every 7 days, copy and disturb the world, then calculate the next forecast.
   Keep showing the old one until the new one is complete.
3. If the game runs faster than the forecast, skip that forecast. Never slow the game down.
4. If the copy becomes unstable, disturb it again and start over. After three failures,
   keep the old forecast.
5. The forecast must never change the game's own weather, events or saves. The same
   seed must give the same game with forecasts on or off.
6. If players can change the weather later, make a new forecast after such a change.

**Saves:** store only the date of the forecast, and make a new one after loading. It may
differ from the one before the save. Storing it instead adds up to 10 MB.

## Sending it

- One request per value, for all days: about 1 MB before compression. Clients fetch
  only what they show, as with today's maps.
- The answer holds the date the forecast was made, its first day, the number of days
  and the values.
- The server announces a new forecast, so that clients can drop the old one.
- This changes the network protocol, so its version goes up.

## Showing it

**Stride:** a slider from "Now" to day 30 below the map list. The legend shows the date
and "forecast made 3 days ago". Maps without a forecast are greyed out while the slider
is not on "Now". The report on a place gets a 30-day chart of temperature and rain.

**Console:**

| Command | Shows |
|---|---|
| `weather forecast Oslo` | A table for one place: day, temperature, rain, wind |
| `weather map rain +5` | The map for five days ahead |

Both mark days after the tenth as uncertain. Check this limit against the measurements below.

## Suggestion: weather stations and technology

Good forecasts are something a country builds up. All numbers are first guesses.

**Technology decides how far ahead you see:**

| Level | Forecast | Also gives |
|---|---|---|
| 0. Folk knowledge | None, only the usual weather for the month | |
| 1. Telegraph network | 2 days | Weather now at your own stations |
| 2. Weather balloons | 5 days | Storm warnings |
| 3. Computer models | 10 days | Hurricane tracks |
| 4. Satellites | 14 days | Good forecasts over sea and foreign land |
| 5. Supercomputers | 30 days | Several possible outcomes, shown as a chance in percent |

**Stations decide how good it is, and where:**

- A station improves the forecast around it, most within about 500 km. Without one nearby,
  the forecast is vaguer and covers fewer days.
- Weather moves, so stations upwind help most. In Europe that often means to the west:
  islands, weather ships and friendly neighbours become valuable.
- Stations cost money to build and run. They can be damaged, captured or cut off.

**What this could lead to in play:**

- **Sharing:** allies trade station data. Leaving an alliance can cost you your forecast.
- **War:** hide your weather data, raid enemy stations, or attack in the clear spell
  that only you saw coming.
- **Warnings:** a hurricane or cold snap seen in time does less damage.
- **Farming and trade:** better forecasts mean smaller harvest losses and safer shipping.

**How it could work:** the server still makes one shared set of forecasts, so more
countries cost no extra simulation. For each country it then:

1. cuts off the days its technology can't see;
2. blurs the map where station cover is poor, by mixing in the usual weather for the month;
3. sends only the result, so a player can't read a better forecast than the country has.

The answer therefore depends on who asks, and clients can't share it between countries.
Maps of the *current* weather show everything today. To make stations matter, foreign
and unobserved areas would have to be hidden or blurred there too.

**Smallest version worth trying:** three levels (none, 5 days, 14 days), one station
building per province, and no sharing or sabotage.

**Needed first:** the game has no technology or buildings yet. Until it does, a scenario
file could give each country a fixed level and a list of stations.

## Steps

1. **Measure:** time, memory and error per day ahead for several seeds and seasons,
   while the game is running. Then choose A or B and how often.
2. **Server:** background forecasts, retries and tests.
3. **Network and console:** request, announcement and the two commands.
4. **Stride:** slider and chart.
5. **Optional:** computer players and warnings use the forecast.
6. **Optional:** the smallest version of stations and technology.

## Done when

- A game with forecasts has exactly the same weather as the same game without.
- The forecast error grows with the days ahead, and day 1 is clearly better than day 10.
- No answer contains the true future weather, quakes or eruptions.
- The slowest game tick is at most 20% slower while a forecast is being made.
- Saving, loading and leaving a game work in the middle of a forecast.

## To decide

- Do we want [stations and technology](#suggestion-weather-stations-and-technology), or
  does every country get the same forecast?
- If we do, is the current weather in unobserved areas hidden too?
- Are 30 days useful in play, or is 10 enough? Ten days take a third of the time.
- Do computer players see the same forecast as people?
