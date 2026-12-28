# Everything of the simulated weather in the editor

**Built.** How to use it: [Divide guide](../examples/divide/README.md#make-your-own-planet).

Goal: everything in `climate/simulated/` can be set, drawn and changed in the world editor, also for a copy of Earth.
Before this, the editor only knew heights, ground types, mountains and some of the planet's values, and only for planets it had made itself.

## Plan

1. **One list of drawn things.** A project keeps lakes, ice sheets, ground outlines, ridges, hurricane seas, current fronts,
   the sinking sea, land bridges, sea walls, plate edges, quake zones and volcanoes as *features*: a kind, a name, points and
   values. One table says for each kind how it is drawn and which values it has, so validation, panels and export share it.
2. **One tool, Planet.** It replaces Climate, Weather and Effects for planets without averages, and comes on top of them on Earth.
   Every feature works the same: click points, Apply, then change its values. Points can be dragged, inserted and deleted.
3. **All values** of `simulation.json`.
4. **Copies of installed planets.** The finished height map is stored in the project. Painted land, heights and mountains go on top
   of it, so an untouched copy exports the same ground, byte for byte.
5. **Both kinds of weather for Earth.** The copy keeps its averages. Preview can show either.

## Review

Checked against the code before building. These points changed the plan:

| Problem | Answer |
| --- | --- |
| Earth's weather grid is not the regular one of new planets: 192 × 94, first cell centred on 0° | Rows and columns are found from the cells themselves |
| Earth has no separate land shape, and its height map has another coastline than its provinces | The map remembers how the provinces covered it. Only squares where that changed get new land or sea |
| The starting weather only checks the number of ground squares, which lakes and named mountains can change | They count in the fingerprint of the starting weather |
| An exported copy would count as a planet without averages, and its regional layers would stop the simulated weather | Averages are exported as `regional/` files, and a layer remembers that it is regional |
| A copy of Earth whose coast was changed has no fitting starting weather, and making it takes minutes | It can still be exported, with regional weather only. The editor says so |
| Outlines cannot cross the date line, and polar ice cannot be clicked as an outline | Drawing across it is refused. Ice caps have their own buttons |
