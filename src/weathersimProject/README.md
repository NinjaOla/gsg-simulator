# WeatherSim

A planet-sized weather simulation in C# (.NET 10, no NuGet packages). Sunlight, rotation, land, sea and mountains go in. Winds, storms, rain, snow, monsoons and ocean currents come out. None of those results are scripted: no line of code says where the trade winds, the Indian monsoon or the Gulf Stream should be. There is one stated assumption: where water sinks in the North Atlantic.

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
dotnet run -c Release --project src/WeatherSim.Proofs -- full    # adds 4 reruns of 14 months each: about an hour on 2 cores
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
| Radiation and clouds | hourly | Sunlight reflected and absorbed, infrared trapped by vapour, CO2 and cloud |
| Surface heat and moisture | hourly | Ground, snow, ice and sea trade heat and water with the air, per subcell |
| Clouds, rain and snow | hourly | Thunderstorms, frontal rain, mountain rain and rain shadows |
| Wind and pressure | hourly, in 12 five-minute steps | The equations of motion, including the Coriolis effect |
| Mountain ranges | hourly | 29 named ranges as walls that can be flattened or raised |
| Vegetation | daily | Wet ground greens and darkens, dry ground turns to desert |
| Sea ice | daily | Freezing and melting |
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
| Mild Norwegian winters | `AtlanticSinking` draws warm water north | `AtlanticSinking = false` |

## Results

`docs/proof-results.txt` has the full output: 33 of 34 checks pass.

| Question | With the cause | Cause removed |
|---|---|---|
| Does rotation turn the air around a low? | 7.7 m/s, opposite ways in each hemisphere | 0.0 m/s without rotation |
| Does the varying Coriolis effect make the Kuroshio? | 0.17 m/s in the west, 0.01 in the east | 0.07 west, 0.05 east |
| Does sinking water feed the Gulf Stream? | 0.21 m/s after six years | 0.10 from wind alone |
| Does the Gulf Stream warm its sea? | 19.7 C | 18.7 C without currents |
| Do seasons make monsoons? | 601 monsoon cells | 42 cells with an upright axis |
| Do mountains feed the South Asian monsoon? | 6.9 mm/day in summer | 5.4 mm/day with every range flattened |
| Do the mountains make Norway's coast wet? | Coast gets 2.7 times the rain of the lee side | 1.1 times |

**The check that fails:** flattening the mountains should let rain into the Taklamakan desert, and it barely does (479 mm a year against 450). The desert is also too wet to begin with.

The Gulf Stream does not slow within 14 months of switching sinking off, because the missing water takes years to fill in. The six-year ocean runs show the difference.

## Atlantic sinking: the one assumption

Cold, salty water sinks in the far North Atlantic, flows south along the bottom and is replaced by warm water from the south. Salt and the deep sea are not simulated, so `AtlanticSinking` is told where this happens: it takes cold water out of the upper ocean between Greenland, Iceland and Norway and returns the same amount, just as cold, in the far South Atlantic. How much depends on the temperature difference between north and south. It never says where currents go.

Three full-model years with it and four without:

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

## Where it differs from the real Earth

- **Ocean currents are still too slow**, about five times at best. A cell is about 200 km wide and the real Gulf Stream about 100 km.
- **Norway is still too cold in winter**, by about 7 C near Bergen.
- **Rain over Indian land is wrong.** The winds reverse and the seas around India get their summer rain, but too little reaches the land in summer and too much falls there in winter.
- **Westerlies are weak**, 1.2 m/s at 48 N and 1.9 at 48 S against about 2 and 6 observed. Halving the friction over land or removing the mountain brakes changed them by no more than one year differs from the next.
- **It rains too much overall**, 3.9 mm a day against 2.7 observed, and the world is about 1 C too warm at 15.9 C.
- Rivers, lakes, salt, ozone chemistry and aerosols are left out.
- Winds above 115 m/s are cut off. Switching rotation off also adds a stronger brake on fast winds, because nothing else holds them in balance.

It is for exploring cause and effect, not for forecasting.

## Speed

One simulated day takes about 2 seconds on 2 CPU cores, so a year takes about 12 minutes. The work is split across all cores.

## Sources

- Land mask: NOAA GLOBE, 1 km, via the `global-land-mask` package. Heights: NOAA ETOPO, 20 arc minutes, from the matplotlib basemap examples. `tools/build_earth_data.py` rebuilds the bundled file.
- Methods: Arakawa C grid and polar filter (Arakawa and Lamb 1977), monotone transport (van Leer 1977), convection (Betts and Miller 1986, simplified after Frierson 2007), western boundary currents (Stommel 1948, Munk 1950), equatorial upwelling (Zebiak and Cane 1987), monsoon tests (Ramage 1971, Wang and Ding 2008).
- The wind solver was checked against the Held and Suarez (1994) benchmark: mid-latitude jet of about 30 m/s near 41 to 45 degrees, surface westerlies of 8 to 9 m/s beneath it.
