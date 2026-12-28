# Divide (Experimental)

A small made-up planet with [simulated weather](../../docs/world-weather-model.md): one continent, a mountain wall
from south to north, a plateau and an island. `divide.world.json` is the editor project. The
[pack](../../src/SimEngine.Game/data/mods/divide) is exported from it.

The country DIV owns the only state, Crosslands. The island belongs to nobody. There are no climate averages, so the
weather is always simulated, and nobody painted rain or wind.

It has 1000 ppm CO2, more than twice as much as Earth. Both poles are open sea and freeze over, and white ice reflects sunlight.
With 420 ppm the planet was still cooling by almost 0.2 °C a year after 20 years.

## Play

Build the [Stride client](../../src/SimEngine.Game.Ui.Stride/README.md), choose **Single player** and then **Divide**. The
other steps are the same as on Earth.

## Where to look

```text
                 west coast    range     plateau      east coast
37.5 N   ~80~       81   82   83 | 84   85   86   87   88   ~89~   ~90~
22.5 N   ~104~     105  106  107 |108  109  110  111  112  ~113~   114
                                                                island
```

| Cell | Center (longitude, latitude) | What it is |
| ---: | --- | --- |
| 80 | -67.5, 37.5 | Open ocean |
| 81 | -52.5, 37.5 | West coast |
| 83 / 84 | -22.5 / -7.5, 37.5 | West and east of the mountains, crest 3200 m |
| 85 | 7.5, 37.5 | Plateau, 1800 m |
| 87 | 37.5, 37.5 | Lowland at the same latitude |
| 114 | 82.5, 22.5 | Island |

## Make your own planet

Start the Stride client with `--editor examples/divide/divide.world.json`, or make an empty planet with **World > New planet**.

| Tool | What it does on a planet |
| --- | --- |
| **Land** | Land, with or without a state |
| **Climate** | Heights, ground types, and **Planet settings**: length of year and day, gravity, tilt, sunlight, CO2 |
| **Weather** | Mountains: set height and width, click a line along the crest, then **Apply**. Also renames and removes them |
| **Preview** | Makes starting weather, then shows temperature, rain, snow and wind of the coming days |

Heights, ground, mountains and planet values are the same in all scenarios of a project. **Effects** only works on
regional weather, so not here.

**Starting weather.** A game needs weather to begin with, and making it means simulating some years. That takes about a
minute per year on a graphics card and five without. The result is saved beside the project as
`<project>.<fingerprint>.start.state`. The fingerprint is that of the terrain, so after a change of land, heights, ground or
mountains the file no longer fits and you make a new one. Old files stay until you delete them. After a change of only the planet's values the
file still fits, and the weather adapts during the game.

Watch the temperature in the progress line. If it still falls or rises from one year to the next, the climate has not settled: make more years, or
change the planet's CO2 or sunlight.

Export needs starting weather. An installed planet cannot be opened as a copy, because the pack only has the finished
terrain. Open its `.world.json` instead. Projects made for the older physical weather cannot be opened.

## Commands

```sh
editor=tools/SimEngine.WorldEditor
dotnet run --project "$editor" -- planetary my-world 6371 24 my-world.world.json
dotnet run --project "$editor" -- start-weather my-world.world.json 10 gpu
dotnet run --project "$editor" -- export my-world.world.json exports
```

Leave out `gpu` to use only the processor. `divide FILE` writes the Divide project again. Its starting weather comes from the
installed pack as long as the terrain is the same.
