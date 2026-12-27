# WeatherSim

A planet-sized weather simulation in C# (.NET 10; the only package is ILGPU, for graphics cards). Sunlight, rotation, land, sea and mountains go in. Winds, storms, rain, snow, monsoons and ocean currents come out. None of those results are scripted: no line of code says where the trade winds, the Indian monsoon or the Gulf Stream should be. There are two stated assumptions, both in the sea and both with a switch: where water sinks in the North Atlantic, and where the two great warm currents leave the coast.

## Run it

```
dotnet run -c Release --project src/WeatherSim.Web
```

Open http://localhost:5080. The map starts from a world that has already been running for a few years, so the climate is settled.

| Option | Effect |
|---|---|
| `--cold true` | Start from still air instead, and watch the circulation form over about two months |
| `--hourly true` | Run everything every hour, also the layers that normally run once a day |
| `--hurricanes true` | Add hurricanes. Also a checkbox under "What if" |
| `--quakes true` | Add random earthquakes at sea and volcanic eruptions. Also a checkbox under "What if" |
| `--quakeRate 10` | Ten times as many of them as in nature |
| `--gpu true` | Calculate the climate on the graphics card, if there is one. Also a checkbox under "What if" |
| `--gpuName 4070` | Use the card with this in its name. Without it the best one is taken |
| `--urls http://localhost:6000` | Use another port |
| `--state path/to/file` | Start from another saved world |

Prove the effects:

```
dotnet run -c Release --project src/WeatherSim.Proofs            # about 3 minutes on 2 cores
dotnet run -c Release --project src/WeatherSim.Proofs -- full    # adds 5 reruns of 14 months each: about 80 minutes on 2 cores
```

Test the graphics card in this machine, and see how much faster it is:

```
dotnet run -c Release --project src/WeatherSim.Proofs -- gpu
```

Use it as a library:

```csharp
var sim = new Simulation();
sim.World.Load(SphereGrid.StatePath);          // optional
sim.RunDays(30);

int bergen = SphereGrid.CellAt(60.4f, 5.3f);
Console.WriteLine($"{sim.World.AirT[bergen] - 273.15f:F1} C, {sim.World.Precip(bergen):F2} mm/h");
```

## Grid

192 longitudes x 94 latitudes = **18,048 cells**, about 1.9 degrees each. That is the layout of the classic T62 weather-model grid, with evenly spaced rows. A cell is land or ocean.

Cells on coastlines and in mountains are split into 4 x 4 subcells of about 50 km. Each subcell has its own height, surface type, temperature, soil water, snow and rainfall. The air itself lives on the 18,048 cells, in 8 levels.

### A finer grid

The grid size is chosen when building. Set `GridScale` in `Directory.Build.props`, or add it to the command:

```
dotnet run -c Release --project src/WeatherSim.Web -p:GridScale=2
```

| `GridScale` | Cells | Cell size | Time per simulated day |
|---|---|---|---|
| 1 (normal) | 192 x 94 | 1.9 degrees | 2.0 s on 2 threads |
| 2 | 384 x 188 | 0.9 degrees | 12.5 s on 4 threads |
| 4 | 768 x 376, as fine as the subcells | 0.5 degrees | about 88 s on 8 threads |

Subcells stay about 50 km, so the map of land and mountains is the same on all three. Time steps, smoothing and small-scale mixing follow the cell size.

Each grid needs its own saved world: `climate/simulated/start.state` of the game's Earth pack for the normal grid, `earth-x2.state` and `earth-x4.state` for the others. Those two are not included, so the viewer starts from still air on a finer grid. To make one, with `gpu` at the end to use the graphics card. Three years on an RTX 5070 Ti should take about 10 minutes with `GridScale=2` and 1.5 to 2 hours with `GridScale=4`; on the CPU a year with `GridScale=2` takes over an hour:

```
dotnet run -c Release --project src/WeatherSim.Proofs -p:GridScale=2 -- spinup 3 gpu
```

## Layers

Layers run bottom to top and only talk through `World`. Each declares how often it needs to run.

| Layer | Runs | What it does |
|---|---|---|
| Sun | hourly | Sun height from latitude, date and hour; seasons, day length, distance to the sun |
| Radiation and clouds | hourly | Sunlight reflected and absorbed by cloud, vapour, ozone and dust, infrared trapped by vapour, CO2 and cloud |
| Surface heat and moisture | hourly | Ground, snow, ice and sea trade heat and water with the air, per subcell |
| Clouds, rain and snow | hourly | Thunderstorms, frontal rain, mountain rain and rain shadows |
| Wind and pressure | hourly, in 16 steps (more on finer grids) | The equations of motion, including the Coriolis effect |
| Hurricanes (off unless asked for) | hourly | Starts storms where sea and air allow it, follows them and spins up the wind around them |
| Quakes and volcanoes (off unless asked for) | hourly | Draws lots for quakes and eruptions, works out tsunamis, warns coasts, carries ash with the wind |
| Mountain ranges | hourly | 54 named ranges as walls that can be flattened or raised |
| Vegetation | daily | Land that gets enough rain and warmth over a year stays green and dark, the rest turns to bright desert |
| Warm sea layer | daily | Depth of the stirred top of the sea: deeper with wind and winter cooling, shallower in sunshine |
| Sea ice | daily | Freezing and melting, on lakes too |
| Ocean currents | daily, in 24 one-hour steps (more on finer grids) | Wind-driven currents, upwelling, heat transport |
| Atlantic sinking | with the currents | Takes cold water out of the far north and returns it in the far south |
| Climate record | hourly | Monthly averages and the monsoon finder; only watches |

To run the daily layers every hour too, use `new SimOptions { EverythingHourly = true }`, or `--hourly true` in the viewer. Amounts per day stay the same. It takes about 10% longer. One year from the same world, average of two runs each:

| | Daily layers once a day | Everything hourly | Difference between two equal runs |
|---|---|---|---|
| World, air | 16.3 C | 16.6 C | 0.1 |
| Sea at 30 to 60 N, summer | 17.7 C | 20.4 C | 0.1 |
| Stirred depth there in summer | 37 m | 17 m | 1 |
| Northern Arabian Sea in May (real: 29.3) | 26.0 C | 28.2 C | 0.5 |
| India, June to September, mm/day | 3.5 | 4.1 | 0.9 |

So summer seas are stirred less and get warmer, which helps the Arabian Sea and probably overdoes it further north. Winters hardly change.

A daily layer of your own also runs hourly in this mode. Multiply anything it does "per day" by `World.SlowHours / 24f`.

A mountain range is one object covering many cells (`Geography/MountainRange.cs`). Wind below its crest is braked at every cell face it crosses.

Add your own layer on top:

```csharp
public sealed class HeatedCityLayer : ILayer
{
    public string Name => "Heated city";
    public Cadence Every => Cadence.Hourly;
    public void Update(World w)
    {
        int c = SphereGrid.CellAt(59.9f, 10.7f);
        for (int t = w.Terrain.TileStart[c]; t < w.Terrain.TileStart[c + 1]; t++) w.SoilT[t] += 0.05f;    // waste heat, K an hour
    }
}

sim.AddOnTop(new HeatedCityLayer());

// A layer on top runs last. Change something the other layers build on, like soil temperature: sunlight, for one, is worked out anew every hour.
```

## On the graphics card

The whole climate can be calculated on a graphics card (GPU) with [ILGPU](https://github.com/m4rs-mt/ILGPU): NVIDIA cards through CUDA, AMD and Intel through OpenCL. Nothing extra to install beyond the normal driver. Switch it on with `--gpu true`, the checkbox "Use the graphics card" under "What if", the command `gpu on`, or in code:

```csharp
var sim = new Simulation(new SimOptions { UseGpu = true });
sim.Run(24 * 30);                       // many hours in one go: the world is copied to the card and back only once
Console.WriteLine(sim.GpuNote);         // the card in use, or why there is none
```

- **No card, or one that fails:** it says so and calculates on the CPU. Before a card is used, one hour is calculated on both and compared.
- **What runs there:** sun, radiation, surface, rain, wind, vegetation, sea layer, ice, currents, sinking and the climate record. Mountains, hurricanes and quakes stay on the CPU: they are lists of events, not work per cell. With hurricanes or quakes on, the card and the CPU exchange data more often, which costs some of the gain.
- **Same weather, not the same digits.** Rounding differs. After two days on the test device the typical difference was 0.04 C and 0.13 m/s. Moving the starting numbers by one rounding step on the CPU does about the same: 0.05 C and 0.16 m/s after three days. After two or three weeks the storms are in other places, as with any small change; the climate is the same.

Measured on an NVIDIA RTX 5070 Ti against 16 CPU threads, hurricanes and quakes off. After two hours the two differed by at most 0.0002 C and 0.0004 m/s on all three grids.

| `GridScale` | 1 month, card | 1 month, CPU | 6 months, card | 6 months, CPU | Gain |
|---|---|---|---|---|---|
| 1 | 2.2 s | 14.3 s | 13 s | 1.4 min | 6.4 times |
| 2 | 13 s | 3.6 min | 1.3 min | 21.6 min | 16.6 times |
| 4 | 2.5 min | 39.5 min | 15 min | 3.9 hours | 15.6 times |

The `gpu` test above measures the same on your machine. AMD and Intel cards have not been tried; for those the programs have only been compiled. `--gpuName test` runs them on ILGPU's test device, which imitates a card on the CPU (very slow).

A layer that should run on the card is written as cell jobs: small structs that say what happens in one cell. `SunLayer` is the shortest example and `Compute/Cells.cs` has the rules. The same code runs on the CPU. Ordinary layers, like the one above, still work with the card, but then the world is copied back and forth every time they run; `Reads` and `Writes` in `ILayer` limit that to what they need. Only the steps of the wind exist twice, in `WindLayer` and `Compute/WindOnGpu.cs`, because the CPU version is tuned for the CPU. Change both.

## Looking ahead

"Look ahead" in the viewer, or the command `forecast 3`, runs a copy of the world up to 24 months into the future in the background. Click a place to see its months: temperature, range and rain. The simulation can go on meanwhile.

```csharp
var ahead = Forecast.Start(sim, days: 90);
ahead.Work.Wait();                                          // or read the days up to ahead.Done while it works
float rain = ahead[Outlook.Rain, day: 40, bergen];          // mm that day
foreach (var storm in ahead.Hurricanes) { }                 // also Quakes and Eruptions
```

It is what will happen, down to the hour a quake strikes, as long as nobody changes anything and both run on the same kind of device. Set off a quake or change a "What if" and the forecast is marked as out of date.

On the CPU (8 threads), one month takes about 25 seconds on the normal grid, 3.5 minutes with `GridScale=2` and 40 minutes with `GridScale=4`, if nothing else runs.

## Where each effect comes from

| Effect | Cause in the code | Switch it off with |
|---|---|---|
| Seasons, long summer days | `SunLayer.Declination` | `AxialTilt = 0` |
| Trade winds, westerlies, jet streams, cyclones | `WindLayer`: pressure force plus Coriolis | `Rotation = false` |
| Monsoons | `SurfaceLayer`: land warms in hours, the sea in months | `AxialTilt = 0` |
| Rain shadows | `Terrain` walls and slopes, `RainLayer.LiftOverMountains` | `RemovedRanges` or `MountainRange.Enabled` |
| Gulf Stream, Kuroshio | `OceanLayer`: Coriolis grows with latitude | `OceanBetaEffect = false` |
| Cold winter sea off Japan and New England | `OceanLayer.Fronts` keeps warm water south | `CurrentsLeaveCoast = false` |
| Mild Norwegian winters | `AtlanticSinking` draws warm water north | `AtlanticSinking = false` |

## Results

`docs/proof-results.txt` has the full output, all from the fourth round, before the changes in the fifth: 38 of 42 checks pass, 31 of 33 quick ones and 7 of 9 reruns.

| Question | With the cause | Cause removed |
|---|---|---|
| Does rotation turn the air around a low? | 7.7 m/s, opposite ways in each hemisphere | 0.0 m/s without rotation |
| Does the varying Coriolis effect make the Kuroshio? | 0.13 m/s in the west, 0.01 in the east | 0.05 west, 0.04 east |
| Does sinking water feed the Gulf Stream? | 0.18 m/s after six years | 0.10 from wind alone |
| Does the Gulf Stream warm its sea? | 20.0 C | 19.6 C without currents |
| Do seasons make monsoons? | 697 monsoon cells | 15 cells with an upright axis |
| Do mountains feed the South Asian monsoon? | 6.9 mm/day in summer, land and sea | 8.5 mm/day with every range flattened, so not here |
| Do the Western Ghats hold rain at the coast? | Coast gets 1.4 times the rain of the sea in front | 1.1 times without the Ghats |
| Do mountains keep the Taklamakan dry? | 209 mm a year | 436 mm a year |
| Do the mountains make Norway's coast wet? | Coast gets 2.5 times the rain of the lee side | 1.1 times |

**The checks that fail:**

- *The winter sea around Japan and off New England is cold enough.* Japan is 0.9 C too warm, New England 3.2 C, and the limit is 3.
- *Kuroshio is there.* The current is (0.12 m/s), but the eastern half of the Pacific has sped up to 0.08, and the check wants a clearer difference.
- *Norwegian winters turn colder without sinking water.* They do, by 1.7 C in the first 14 months; the check asks for 2. The sea takes years to cool.
- *The sea along the Kuroshio cools without currents.* It warms by 0.3 C instead. The likely reason is that the coast is now cold because currents and the front keep warm water away; this has not been tested.

The first two passed on the world shipped before. The version before the fourth round fails them too after the same three extra years, so they come from slow drift in the sea.

The Gulf Stream does not slow within 14 months of switching sinking off, because the missing water takes years to fill in. The six-year ocean runs show the difference.

## Atlantic sinking: the first assumption

Cold, salty water sinks in the far North Atlantic, flows south along the bottom and is replaced by warm water from the south. Salt and the deep sea are not simulated, so `AtlanticSinking` is told where this happens: it takes cold water out of the upper ocean between Greenland, Iceland and Norway and returns the same amount, just as cold, in the far South Atlantic. How much depends on the temperature difference between north and south. It never says where currents go.

Three full-model years with it and four without. These were run before the mountain, cloud and rain changes below; with those, Bergen has -3 to -2 C in January, Tromso -3 to 0 C in winter and London +5 to +6 C, all with sinking on:

| | Without | With | Observed, roughly |
|---|---|---|---|
| Bergen, January | -22 to -12 C | -7 to -5 C | +2 C |
| Tromso, winter | -28 to -22 C | -13 to -1 C | -3 C |
| London, winter | -2 to +1 C | +4 to +5 C | +5 C |
| Gulf Stream at 31 N, end of year | 0.04 to 0.08 m/s | 0.15 m/s | 1 m/s or more |
| Sea off Bergen, winter | 0 to 1 C | 6 to 8 C | 7 C |
| Sea ice, Nordic and Barents seas | 3.3 to 3.9 million km2 | 0.8 to 1.0 | about 1 to 2 |

Switch it off with `AtlanticSinking = false` or in the "What if" panel.

### Ocean variants that were tried and left out

Ocean-only runs of 8 to 12 years, driven by one recorded year of simulated weather. The air cannot respond here, so only compare rows with each other.

| Variant | Gulf Stream | Sea off Bergen, winter | Extra heat to the air north of 45 N |
|---|---|---|---|
| As before | 0.05 m/s | 0.4 C | 0 |
| Water parcels that move part of a cell a day | 0.05 | 0.1 | 0.02 PW |
| Narrow fast stream inside each cell | 0.05 (0.9 in the stream) | 0.0 | 0.00 |
| 50 km cells in the North Atlantic (5 years) | 0.11 | 0.5 | -0.14 |
| Twice the westerly wind drag | 0.07 | 1.6 | 0.11 |
| **Atlantic sinking** | **0.14** | **5.6** | **0.54** |
| Sinking + parcels | 0.13 | 4.9 | 0.44 |
| Sinking + narrow stream | 0.13 | 5.4 | 0.50 |
| Sinking + 50 km cells (8 years) | 0.22 | 4.7 | 0.45 |
| Sinking + twice the wind drag | 0.15 | 5.6 | 0.58 |

What counts is how much warm water arrives, not how fast it moves. Parcels, a narrow stream and small cells move the same water differently; sinking makes more of it come.

## How India got its monsoon, first round

July and August rain over Indian land, mm/day. Observed: about 9. One season per row unless noted; the same settings differ by about 1 to 2 from year to year, so small steps prove nothing.

| Step | India | Ghats coast / sea in front |
|---|---|---|
| Before | 3.0 | 8.6 / 7.7 |
| Ridge heights, new ranges, low ridges let fast wind over | 4.3 | 10.5 / 7.4 |
| + more rain from the same climb (lift 0.9 instead of 0.5) | 3.8 | 10.4 / 9.1 |
| + storms mix with the air around them, 10% per km | 4.1 | 12.1 / 10.6 |
| the same, 20% | 2.9 | 13.8 / 8.8 |
| the same, 35% | 3.4 | 15.0 / 6.1 |
| 20% + dry ground air feeds storms | 3.9 | 15.2 / 7.0 |
| 20% + vegetation follows yearly rain | 3.9 | 16.5 / 11.6 |
| 10% + vegetation + sea air kept damp near the surface | 7.2 | 13.5 / 7.4 |
| the same, full year | 8.1 | 13.8 / 5.9 |
| + only deep clouds rain over land (dry winters), brighter clouds: three years | 6.6, 4.8, 5.6 | 15.7 / 6.3, 11.5 / 6.2, 9.9 / 7.3 |

What was wrong: ridges averaged away over 50 km, Pakistan's mountains not acting as walls, coastal heights spilling onto the sea, India coloured as desert, and sea air losing its moisture upward before it reached land.

## The sea and the monsoon, second round

The sea was too cold in the tropics and warmed months too late. Measured against NOAA's ERSST v5 (average of 1991 to 2020) and the energy budget of Wild et al. (2015):

| Fault | Fix | Where |
|---|---|---|
| The sea evaporated into the average of a kilometre of air | A thin surface layer, and the damp lower 600 m | `SurfaceLayer.SeaExchange`, `NearSea` |
| The air took up 57 W/m2 of sunlight, really about 80 | More for ozone, cloud drops, dust and soot | `RadiationLayer` |
| The sea warmed and cooled as a fixed 50 m slab | Ten slabs; wind, sun and cooling set the stirred depth | `WarmSeaLayer` |
| Land evaporated freely until the soil was empty | Leaves and drying soil hold water back | `SurfaceLayer.LeafResistance` |
| Tibet was green | Plants also need a warm month | `VegetationLayer` |
| Storms started from the average of the lowest kilometre | They start from its damp lower part | `RainLayer.DampStart` |

| | Before | Now | Real |
|---|---|---|---|
| Typical error in sea temperature, 60 S to 60 N | 3.0 C | 1.9 C | 0 |
| Tropical seas | 24.9 C | 27.2 C | 27.4 C |
| Northern Arabian Sea in May | 23.2 C | 26.4 C | 29.3 C |
| World rain, mm/day | 3.5 | 3.1 | 2.7 |
| World temperature | 14.3 C | 16.4 C | 14 to 15 C |
| India, June to September, mm/day (three years) | 3.4 to 3.8 | 3.4 to 4.1 | about 7 |
| India, December to March, mm/day | 1.5 | 0.7 | under 1 |

So the sea, the winds and the dry winters are much better, and the total monsoon rain on Indian land is not. It still starts in July. The cause found so far: winter air over Pakistan, Iran and Central Asia is about 8 C too cold. It blows out over the Arabian Sea, which is then too cold to feed the monsoon in June. That air is too cold because storms at middle latitudes carry too little heat north.

What did not help India: weaker small-scale mixing, storms that mix more with dry air, storms that need damper air, and a lower cloud-depth limit over land. All were within one year's difference from the next.

## Winter air, currents and lakes, third round

The guess from the second round was wrong. Averaged around the globe, winter air at 1.5 to 5 km is within about 1 C of the real atmosphere (ERA-Interim) between 25 and 65 N, so storms carry enough heat north. The error was regional: Siberian cold should pour south over China and Japan, but it leaked out west of Tibet, over Iran and Pakistan.

| Test, January | Air over Japan and east China | North wind over Iran and Pakistan (real: 0.4 m/s from the south) |
|---|---|---|
| Before | 6.3 C too warm | 2.3 m/s |
| Without the brake of the mountain walls | 5.9 | 2.5 |
| With the real sea everywhere | 1.2 | 0.6 |
| With the real sea around China and Japan only | 4.9 | 1.6 |
| Final version | 6.4 | 1.7 |

The sea was the cause: the water off Japan and New England was up to 10 C too warm in January. What changed:

| Fault | Fix | Where |
|---|---|---|
| Warm currents hugged the coast to 45 N | They leave the coast near 35 N. **This is an assumption**, see below | `SimOptions.CurrentsLeaveCoast`, `OceanLayer.Fronts` |
| Deep currents ran across shallow seas | They follow the edge of the shelf; only wind drift crosses it | `OceanLayer`, `Terrain.SeaFloor` |
| The water below 50 m never met the cold deep sea | Slow exchange with 4 C water, over a century | `OceanLayer.DeepYears` |
| The Caspian, the Great Lakes and Lake Victoria were dry land | 16 lakes with their own depth, ice and evaporation | `Geography/Lake.cs`, `SimOptions.Lakes` |

| | Before | Now (two years) | Real |
|---|---|---|---|
| Winter sea around Japan, error | +8.4 C | -0.6 and -0.1 C | 0 |
| Typical error in sea temperature, 60 S to 60 N | 1.9 C | 1.5 and 1.7 C | 0 |
| Westerlies at 48 N and 48 S | 1.1 and 1.7 m/s | 1.7 and 3.8, 1.6 and 3.3 m/s | about 2 and 6 |
| India, July and August, mm/day | 3.5 and 6.8 | 6.6 and 7.5, 6.3 and 6.2 | 9.1 and 8.2 |
| India, June, mm/day | 0.8 | 0.1 and 0.4 | 5.5 |

So the sea is right, but the winter air over Japan has not followed, and June in India is still dry. Better heat trapping by dry air was tried and gave only 1 C at Karachi; it was left out.

### Currents that leave the coast: the second assumption

The real Kuroshio and Gulf Stream shoot out to sea near 35 N because of their own momentum. Cells 200 km wide cannot show that, and other coarse ocean models share the problem. `OceanLayer.Fronts` draws two lines that the warm water does not cross. Switch it off with `CurrentsLeaveCoast = false` or in the "What if" panel. The checks for "wind and rotation alone" run without it.

## Lost heat and a blow-up, fourth round

| Fault | Fix | Where |
|---|---|---|
| Where the sea was stirred deeper than 50 m, heat moved by currents and overturning was not passed on to the water below. In January about 1.1 to 1.3 PW went missing, some 3 W/m2 over all sea | The water below gets its part | `WarmSeaLayer.Shift` |
| The line the Kuroshio does not cross had a hole one cell wide at the date line | The line runs across the date line | `OceanLayer.Prepare` |
| Strong wind over the Antarctic ice could set off ripples that grew until the numbers blew up. It happened after 27 months in one run; the version before did the same when started from that weather | 16 wind steps an hour instead of 12, with the brakes kept as strong per hour | `WindLayer.StepsPerHour` |

The same three years with and without these fixes, last year of each:

| | Without | With | Real |
|---|---|---|---|
| World temperature | 16.7 C | 16.9 C | 14 to 15 C |
| Northern Arabian Sea in May | 26.5 C | 27.3 C | 29.3 C |
| India, June to September, mm/day | 4.1 | 4.0 | about 7 |
| Westerlies at 48 N and 48 S | 1.7 and 3.1 m/s | 1.9 and 2.9 m/s | about 2 and 6 |
| Winter sea around Japan | 8.9 C | 8.8 C | 7.9 C |
| Winter sea off New England | 11.1 C | 11.0 C | 7.8 C |

Most of these are no larger than one year differs from the next. Both versions end about half a degree warmer than the world shipped before, so the climate had not fully settled.

## Heat from nowhere, fifth round

| Fault | Fix | Where |
|---|---|---|
| The ground got extra infrared from the warm bottom of the lowest layer, but the layer never paid for it. That made 4 to 5 W/m2 from nothing | The layer loses what the ground gains | `RadiationLayer` |
| Wind energy lost to friction vanished, about 1.6 W/m2 | It warms the air | `WindLayer.FrictionHeat` |
| Too little infrared escaped to space through clear, dry air | `WindowShare` 0.33 instead of 0.30 (tuned) | `RadiationLayer` |
| Leaves held back too much water | `LeafResistance` 50 instead of 120 s/m (tuned) | `SurfaceLayer` |
| Cold ground still traded a fifth of the usual heat with calm air | A twentieth (tuned; made almost no difference) | `SurfaceLayer.Calm` |

Two-year runs from the same world, last year of each. "Too warm" is against measured monthly maps, 60 S to 60 N:

| | World | Land air too warm by | Sea too warm by |
|---|---|---|---|
| Before | 17.2 C | 4.0 C | 0.9 C |
| Heat balance closed (the first two) | 16.5 C | 3.0 C | 0.5 C |
| All five | 16.0 C | 2.1 C | 0.2 C |

Two more years from there, on two grids:

| | World | Land air too warm by | Typical error, land air | Typical error, sea |
|---|---|---|---|---|
| Normal grid | 15.7 C | 1.6 C | 3.9 C | 1.9 C |
| `GridScale=2` | 15.1 C | 0.8 C | 3.7 C | 1.9 C |

Neither the physics nor the finer grid helped the Indian monsoon, and air south of 60 S is still about 7 C too warm.

**The saved world is older than this round.** `earth.state` was made with the previous physics, so the world cools by about a degree over the first years. The numbers in "Results" and "Where it differs" also come from before this round.

## Hurricanes

The eye of a hurricane is about 50 km wide and a cell 200, so the weather itself cannot make one. `HurricaneLayer` adds them; switch it on with `new SimOptions { Hurricanes = true }`, `--hurricanes true` or in the "What if" panel.

- **Birth.** Six sea areas are marked. Every hour each of their cells gets a chance that depends on the simulated sea (above 26 C), damp air halfway up, little wind shear and air that already turns. Season and place follow from that; there is no calendar.
- **Path.** The simulated wind 300 to 900 km around the eye, from about 1.5 to 7 km up, carries it, plus 2 m/s toward the pole and the west (beta drift).
- **Strength.** Grows toward the limit the sea below can feed, held back by shear and dry air; fades over land and cool water.
- **Effect.** The cell with the eye is flagged (`World.HurricaneCentre`) and the air within 900 km is pulled toward the storm's winds. The energy comes out of the heat of the same air. Heavy rain near the eye, 27 mm a day against 4 further out, follows from the wind by itself.

One year from the shipped world. The birth rate and growth were tuned to the world totals; the split between seas was not:

| | Simulated | Real, roughly |
|---|---|---|
| Storms (above 17 m/s) | 79 | 85 |
| North Atlantic: storms, hurricanes, major | 12, 10, 4 | 14, 7, 3 |
| East Pacific: storms, hurricanes, major | 8, 6, 2 | 15, 8, 4 |
| West Pacific: storms | 25 | 26 |
| North Indian: storms | 4 | 4 to 6 |

Real numbers: US National Hurricane Center (1991 to 2020) for the first two seas, World Meteorological Organization for the total; the last two are older or rougher. Numbers differ a lot from year to year: two other seeds gave 9 and 17 Atlantic storms before tuning.

The grid sees only about half of a storm's strongest wind. `Hurricane.Wind` has the real one, and the "Hurricanes" map draws it in 50 km subcells. Storms are not kept in a saved world. World temperature and rain over the year stay the same with and without them.

## Quakes, tsunamis and volcanoes

Switch random events on with `new SimOptions { Quakes = true }`, `--quakes true` or in the "What if" panel. Events set off by hand work either way.

**Chance.** 37 zones, such as Japan, Chile, Iceland, Italy and the Grand Canyon, each have their own percentage per day for a quake of magnitude 6 or more at sea and for an eruption of size 2 or more. They are in `quake-zones.csv` in `climate/` of the game's Earth pack; edit it and rebuild. The numbers come from the quakes of 1976 to 2025 and the eruptions since 1900. Zones where nothing has happened since then (the Grand Canyon, Yellowstone, Korea) have a guess: about once in a thousand years, ten thousand for Yellowstone. There are no random quakes on land, no stress that builds up and no aftershocks.

**Tsunamis.** Worked out in full when the quake strikes, on the 50 km subcells. Every cell with a coast in the path is marked at once, hours before the water comes:

```csharp
float height = world.TsunamiHeight[cell];                                 // m at the coast, 0 = no warning
double hours = world.TsunamiArrives[cell] - world.Clock.Hour;             // until the first wave
foreach (var t in world.Tsunamis) foreach (var c in t.Coasts) { }         // each 50 km of coast: Lat, Lon, Height, Hours
```

The warning stays until six hours after the first wave. Compared with real ones:

| | Simulated | Real |
|---|---|---|
| Sumatra 2004: Thailand | 8.9 m after 2.1 h | about 10 m |
| Sumatra 2004: Sri Lanka | 3.5 m after 1.9 h | 5 to 11 m |
| Sumatra 2004: Somalia | 1.3 m after 7.0 h | after 7 to 8 h |
| Chile 1960: Hilo, Hawaii | 3.6 m after 14.4 h | 11 m after 15 h |

Arrival times are good. Heights are typical for a whole stretch of coast; one bay can get three times as much. Islands smaller than a subcell, such as the Maldives, are not there.

**What a tsunami does to the sea.** Almost nothing. The water in the open moves back and forth at 5 cm a second for some minutes, which carries nothing anywhere, so currents are left alone. Breaking waves stir the coast: after a magnitude 9.1, cells hit by 10 m or more were 0.3 C cooler for over a week, cells hit by 2 to 5 m 0.02 C. That rests on a guess that 5% of the energy goes into mixing.

**Volcanoes.** 206 of them. Size 2 only marks the map. From size 3 they blow ash, which drifts with the wind 5 to 10 km up, takes sunlight away and falls out within about two weeks. Not included: the sulphur that stays higher up and cools the whole world for a year or two after the largest ones.

**By hand.** Click the map and use "Set off", type in the window the viewer runs in, or send the same text to `/api/command`:

```
quake 3.3 96 9.1            latitude, longitude, magnitude
volcano krakatau 6          name or zone, size 2 to 8
volcano 36.4 -113.1 5       anywhere
tsunami                     what is under way
zones, volcanoes, help
```

```
curl -X POST localhost:5080/api/command -H "Content-Type: application/json" -d '{"text":"quake 3.3 96 9.1"}'
```

In code: `QuakeLayer.Strike(world, 3.3f, 96f, 9.1f)` and `QuakeLayer.Erupt(world, Volcano.Find("Krakatau")!, 6)`. Events, warnings and ash are not kept in a saved world.

Data: plate edges by Peter Bird (2003), converted by Hugo Ahlenius, Nordpil (Open Data Commons Attribution License); quakes from the US Geological Survey; volcanoes and eruptions from the Global Volcanism Program, Smithsonian Institution. `tools/build_quake_data.py` rebuilds the files.

## Where it differs from the real Earth

- **Ocean currents are still too slow**, about five times at best. A cell is about 200 km wide and the real Gulf Stream about 100 km.
- **Norwegian winters have warmed**, to 1.1 C on average over land from December to February, from -1.8 C two versions ago. The city temperatures further up are from older versions.
- **India's monsoon starts in July instead of June.** July and August brought 3.2 and 8.1 mm/day in the last year, against about 9 and 8 observed, and June 0.7 against 5.5.
- **Winter air over Japan and east China is about 6 C too warm at 1.5 to 5 km, and Pakistan about 9 C too cold at the ground.** The cause of what is left has not been found. Measured before the fourth round.
- **Westerlies are weak in the south**, 2.9 m/s at 48 S against about 6 observed. In the north they are nearly right, 1.9 m/s against about 2.
- **It is 2 to 3 C too warm**, mostly over land, and rains 3.1 mm a day against 2.7 observed.
- Rivers, small lakes, the Aral Sea, salt, ozone chemistry and moving dust are left out.
- Winds above 115 m/s are cut off. Switching rotation off also adds a stronger brake on fast winds, because nothing else holds them in balance.

It is for exploring cause and effect, not for forecasting.

The game uses it too, as an option: see [the weather engine](../../docs/world-weather-model.md#optional-the-weathersim-engine). `WeatherSim.Maps` holds what all viewers share: the map frames, the layers with their colours (the same list as in `wwwroot/app.js`; change both), and `MapPainter`, which draws a map with everything on it into pixels. `Simulation.Save` and `Load` keep a running world without loss.

## Speed

One simulated day takes about 1.1 seconds on 2 cores and 0.75 on 8 (Ryzen 7 5800X), so a year takes about 7 or 4.5 minutes. The work is split across all cores.

With a graphics card: see "On the graphics card".

## Sources

- Land mask: NOAA GLOBE, 1 km, via the `global-land-mask` package. Average heights: NOAA ETOPO, 20 arc minutes, from the matplotlib basemap examples. Ridge heights: ETOPO1 at 10 arc minutes, from github.com/fatiando-data. The crest lines of the Western Ghats, Cardamom, Garo and Khasi hills are typed in by hand in `MountainRange.cs`, because they are thinner than either grid; treat them as approximate. `tools/build_earth_data.py` rebuilds the bundled file.
- Sea temperatures for the checks: NOAA ERSST v5, 1991 to 2020. Energy budget: Wild et al. (2015), Climate Dynamics 44, 3393. Stirred sea layer: Kraus and Turner (1967), Niiler and Kraus (1977).
- Winds and heights for the January comparison: ERA-Interim monthly means, from github.com/pydata/xarray-data. Lake outlines are typed in by hand and approximate.
- Methods: Arakawa C grid and polar filter (Arakawa and Lamb 1977), monotone transport (van Leer 1977), convection (Betts and Miller 1986, simplified after Frierson 2007), western boundary currents (Stommel 1948, Munk 1950), equatorial upwelling (Zebiak and Cane 1987), monsoon tests (Ramage 1971, Wang and Ding 2008).
- The wind solver was checked against the Held and Suarez (1994) benchmark: mid-latitude jet of about 30 m/s near 41 to 45 degrees, surface westerlies of 8 to 9 m/s beneath it.
- ILGPU, by Marcel Koester and others: University of Illinois/NCSA Open Source License.
