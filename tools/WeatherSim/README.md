# WeatherSim

A planet-sized weather simulation in C# (.NET 10, no NuGet packages). Sunlight, rotation, land, sea and mountains go in. Winds, storms, rain, snow, monsoons and ocean currents come out. None of those results are scripted: no line of code says where the trade winds, the Indian monsoon or the Gulf Stream should be. There are two stated assumptions, both in the sea and both with a switch: where water sinks in the North Atlantic, and where the two great warm currents leave the coast.

## Run it

```
dotnet run -c Release --project src/WeatherSim.Web
```

Open http://localhost:5080. The map starts from a world that has already been running for a few years, so the climate is settled.

| Option | Effect |
|---|---|
| `--cold true` | Start from still air instead, and watch the circulation form over about two months |
| `--urls http://localhost:6000` | Use another port |
| `--state path/to/file` | Start from another saved world |

Prove the effects:

```
dotnet run -c Release --project src/WeatherSim.Proofs            # about 3 minutes on 2 cores
dotnet run -c Release --project src/WeatherSim.Proofs -- full    # adds 5 reruns of 14 months each: about 80 minutes on 2 cores
```

Use it as a library:

```csharp
var sim = new Simulation();
sim.World.Load("earth.state");          // optional
sim.RunDays(30);

int bergen = SphereGrid.CellAt(60.4f, 5.3f);
Console.WriteLine($"{sim.World.AirT[bergen] - 273.15f:F1} C, {sim.World.Precip(bergen):F2} mm/h");
```

## Grid

192 longitudes x 94 latitudes = **18,048 cells**, about 1.9 degrees each. That is the layout of the classic T62 weather-model grid, with evenly spaced rows. A cell is land or ocean.

Cells on coastlines and in mountains are split into 4 x 4 subcells of about 50 km. Each subcell has its own height, surface type, temperature, soil water, snow and rainfall. The air itself lives on the 18,048 cells, in 8 levels.

## Layers

Layers run bottom to top and only talk through `World`. Each declares how often it needs to run.

| Layer | Runs | What it does |
|---|---|---|
| Sun | hourly | Sun height from latitude, date and hour; seasons, day length, distance to the sun |
| Radiation and clouds | hourly | Sunlight reflected and absorbed by cloud, vapour, ozone and dust, infrared trapped by vapour, CO2 and cloud |
| Surface heat and moisture | hourly | Ground, snow, ice and sea trade heat and water with the air, per subcell |
| Clouds, rain and snow | hourly | Thunderstorms, frontal rain, mountain rain and rain shadows |
| Wind and pressure | hourly, in 12 five-minute steps | The equations of motion, including the Coriolis effect |
| Mountain ranges | hourly | 54 named ranges as walls that can be flattened or raised |
| Vegetation | daily | Land that gets enough rain and warmth over a year stays green and dark, the rest turns to bright desert |
| Warm sea layer | daily | Depth of the stirred top of the sea: deeper with wind and winter cooling, shallower in sunshine |
| Sea ice | daily | Freezing and melting, on lakes too |
| Ocean currents | daily, in 24 one-hour steps | Wind-driven currents, upwelling, heat transport |
| Atlantic sinking | with the currents | Takes cold water out of the far north and returns it in the far south |
| Climate record | hourly | Monthly averages and the monsoon finder; only watches |

A mountain range is one object covering many cells (`Geography/MountainRange.cs`). Wind below its crest is braked at every cell face it crosses.

Add your own layer on top:

```csharp
public sealed class VolcanoLayer : ILayer
{
    public string Name => "Volcano";
    public Cadence Every => Cadence.Hourly;
    public void Update(World w)
    {
        int c = SphereGrid.CellAt(64f, -19f);
        w.SunGround[c] *= 0.3f;                 // ash dims the ground
    }
}

sim.AddOnTop(new VolcanoLayer());
```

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

`docs/proof-results.txt` has the full output: 31 of 32 quick checks pass. The one that fails: the northern Arabian Sea is 3.3 C too cold in May, and the limit is 3. The reruns with a cause removed (`-- full`) were last made two versions ago.

| Question | With the cause | Cause removed |
|---|---|---|
| Does rotation turn the air around a low? | 7.7 m/s, opposite ways in each hemisphere | 0.0 m/s without rotation |
| Does the varying Coriolis effect make the Kuroshio? | 0.17 m/s in the west, 0.01 in the east | 0.07 west, 0.05 east |
| Does sinking water feed the Gulf Stream? | 0.21 m/s after six years | 0.10 from wind alone |
| Does the Gulf Stream warm its sea? | 18.9 C | 18.1 C without currents |
| Do seasons make monsoons? | 580 monsoon cells | 57 cells with an upright axis |
| Do mountains feed the South Asian monsoon? | 5.8 mm/day in summer, land and sea | 6.4 mm/day with every range flattened, so not here |
| Do the Western Ghats hold rain at the coast? | Coast gets 1.4 times the rain of the sea in front | 1.2 times without the Ghats |
| Do mountains keep the Taklamakan dry? | 214 mm a year | 490 mm a year |
| Do the mountains make Norway's coast wet? | Coast gets 2.5 times the rain of the lee side | 1.0 times |

**The checks that failed on the previous version** (the first one passes now; the other two have not been rerun):

- *South Asia with its seas has a wet summer and a dry winter.* Summer is wetter (5.8 mm/day against 4.0), but the Bay of Bengal and the sea south of India rain too much in winter. The same check for Indian land alone passes.
- *The coast loses its extra rain without the Ghats.* It loses some, 10 to 7 mm/day, but the coast itself still draws rain, so the ratio only drops from 1.4 to 1.2. The check asks for more.
- *Norwegian winters turn colder without sinking water.* They do, by 1.6 C in the first 14 months; the check asks for 2. The sea takes years to cool.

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

## Where it differs from the real Earth

- **Ocean currents are still too slow**, about five times at best. A cell is about 200 km wide and the real Gulf Stream about 100 km.
- **Norway is still too cold in winter**, by about 5 C near Bergen (-4 to -3 C in January) and 1 to 2 C near Tromso. London is 2 to 4 C too mild.
- **India's monsoon starts in July instead of June.** July and August bring 6 to 7.5 mm/day against about 8.5, June almost nothing.
- **Winter air over Japan and east China is about 6 C too warm at 1.5 to 5 km, and Pakistan about 9 C too cold at the ground.** The cause of what is left has not been found.
- **Westerlies are weak in the south**, 3.3 to 3.8 m/s at 48 S against about 6 observed. In the north they are nearly right, 1.6 to 1.7 m/s against about 2.
- **It is about 1.5 C too warm**, mostly over land, and rains 3.1 mm a day against 2.7 observed.
- Rivers, small lakes, the Aral Sea, salt, ozone chemistry and moving dust are left out.
- Winds above 115 m/s are cut off. Switching rotation off also adds a stronger brake on fast winds, because nothing else holds them in balance.

It is for exploring cause and effect, not for forecasting.

## Speed

One simulated day takes about 2 seconds on 2 CPU cores, so a year takes about 12 minutes. The work is split across all cores.

## Sources

- Land mask: NOAA GLOBE, 1 km, via the `global-land-mask` package. Average heights: NOAA ETOPO, 20 arc minutes, from the matplotlib basemap examples. Ridge heights: ETOPO1 at 10 arc minutes, from github.com/fatiando-data. The crest lines of the Western Ghats, Cardamom, Garo and Khasi hills are typed in by hand in `MountainRange.cs`, because they are thinner than either grid; treat them as approximate. `tools/build_earth_data.py` rebuilds the bundled file.
- Sea temperatures for the checks: NOAA ERSST v5, 1991 to 2020. Energy budget: Wild et al. (2015), Climate Dynamics 44, 3393. Stirred sea layer: Kraus and Turner (1967), Niiler and Kraus (1977).
- Winds and heights for the January comparison: ERA-Interim monthly means, from github.com/pydata/xarray-data. Lake outlines are typed in by hand and approximate.
- Methods: Arakawa C grid and polar filter (Arakawa and Lamb 1977), monotone transport (van Leer 1977), convection (Betts and Miller 1986, simplified after Frierson 2007), western boundary currents (Stommel 1948, Munk 1950), equatorial upwelling (Zebiak and Cane 1987), monsoon tests (Ramage 1971, Wang and Ding 2008).
- The wind solver was checked against the Held and Suarez (1994) benchmark: mid-latitude jet of about 30 m/s near 41 to 45 degrees, surface westerlies of 8 to 9 m/s beneath it.
