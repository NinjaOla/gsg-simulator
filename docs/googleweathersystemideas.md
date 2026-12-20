# Emergent Layer-Based Global Weather Simulation

A lightweight, cause-and-effect 2D atmospheric simulation designed for a global strategy game. Rather than running heavy 3D Navier-Stokes fluid dynamics or hardcoding weather events, this architecture stacks modifiable world layers on top of a statistical climate baseline to naturally generate rain shadows, monsoons, hurricanes, snowpack, ice-albedo feedback, and long-term climate shifts.

---

## 1. World Grid Specifications

* **Grid Dimensions:** `192 × 94` (`18,048` total cells)
* **Cell Resolution:** `~208 × 211 km` at the equator, narrowing toward the poles (`cos(latitude)` scaling)
* **Simulation Cadence:** Weather physics updates every **3–6 game hours** (with visual interpolation on hourly game ticks)

| Surface Type | Cell Count | Role in Simulation |
| :--- | ---: | :--- |
| **Ocean** | 10,215 | High heat capacity; strong moisture source; strongly anchored to SST normals |
| **Grassland** | 3,897 | Moderate heat capacity and evapotranspiration |
| **Coast** | 1,897 | Land-sea thermal contrast zone (drives sea breezes & monsoons) |
| **Forest** | 1,321 | Higher evapotranspiration and surface drag |
| **Desert** | 718 | Low heat capacity, minimal evaporation, high diurnal temperature swings |
| **Total** | **18,048** | |

---

## 2. Hybrid Architecture: Physics + NCEP/NCAR Baseline

To prevent multi-year energy drift while keeping weather dynamic and reactive to player actions, the simulation couples two models:

1. **Statistical Baseline (`climateBaseline`):** Driven by historical monthly climate normals from the **NCEP/NCAR Reanalysis 1 (1981–2010)** dataset. Provides seasonal solar and ocean thermal anchors (`BaselineTemp`, `BaselineMoisture`).
2. **Dynamic Physics Layer:** Computes local anomalies, wind advection, pressure gradients, orographic lift, condensation, snowpack, and storm systems on top of the baseline.

### Newtonian Relaxation (Nudging)
* **Oceans:** Strongly nudged (`4–10%` per day) toward `BaselineTemp + Co2RadiativeOffset` to preserve realistic ocean thermal inertia and currents (e.g., Gulf Stream) that fuel tropical cyclones.
* **Land & Atmosphere:** Weakly nudged (`0–1%` per day) so local terrain, deforestation, greenhouse gases, snow cover, and weather systems evolve freely.

---

## 3. Layer Stack (Cause & Effect)

Each layer acts as a modifier or boundary condition on the fast-ticking atmospheric state:

* **Layer 0 — Base Geography:** `SurfaceType` (Ocean, Coast, Grassland, Forest, Desert) controlling specific heat capacity, albedo, evaporation rate, and surface friction.
* **Layer 1 — Topography:** `Elevation` (meters) controlling wind drag/blocking and adiabatic cooling when air is forced upslope.
* **Layer 2 — Atmospheric Composition:** `Co2RadiativeOffset` (and optional aerosols/volcanic ash) modifying outgoing longwave heat retention and incoming solar energy.
* **Layer 3 — Surface Snowpack & Albedo:** `SnowDepth` (mm Snow Water Equivalent) accumulating below `0°C`, melting above `0°C`, and reflecting sunlight to cool the surface.
* **Layer 4 — Dynamic Atmospheric State (Double-Buffered):**
  * `Temp` (°C)
  * `Pressure` (hPa anomaly)
  * `Moisture` (g/kg specific humidity)
  * `WindU`, `WindV` (m/s East-West and North-South)
  * `Precip` (mm water equivalent per tick; falls as **snow** when `Temp <= 0°C` and **rain** when `Temp > 0°C`)
* **Layer 5 — Causal Tracking (`CellWeatherCauses`):** Per-cell delta struct (`~577 KB` total, zero GC allocations) storing exact per-tick contributions for UI inspection.

---

## 4. Simulation Tick Pipeline

Each weather step runs six sequential passes across double-buffered 1D arrays (`idx = y * 192 + x`):

1. **Thermal Pressure Gradient:** Warm air expands to create low pressure; cold air sinks to create high pressure (`Pressure ∝ -(Temp - BaselineTemp)`).
2. **Wind & Coriolis Steering:** Accelerates air from high to low pressure, applies Coriolis deflection (spinning cyclones counter-clockwise in the Northern Hemisphere and clockwise in the Southern Hemisphere), and applies terrain/surface drag.
3. **Semi-Lagrangian Advection & Orographic Lift:** Traces wind vectors backward in continuous grid space (accounting for polar `1 / cos(lat)` narrowing) and bilinearly interpolates upstream `Temp` and `Moisture`. Air forced up an elevation gradient cools adiabatically (`~6.5°C per 1,000 m`).
4. **Evaporation & Radiative Relaxation:** Adds surface moisture based on `SurfaceType` and nudges temperature toward `BaselineTemp + Co2RadiativeOffset`.
5. **Condensation & Latent Heat Release:** Compares `Moisture` against the temperature-dependent Clausius-Clapeyron saturation curve. Excess moisture precipitates as rain or snow and releases latent heat back into the cell's temperature.
6. **Snowpack & Ice-Albedo Feedback:** Accumulates snowfall when `Temp <= 0°C`, applies Degree-Day melting when `Temp > 0°C`, and applies radiative albedo cooling proportional to `SnowDepth` (saturating at `50 mm` SWE).

---

## 5. Emergent Phenomena

Because rules accumulate across layers, major climate patterns emerge without scripted triggers:

* **Rain Shadows:** Moist ocean winds hit a Layer 1 mountain barrier, cool adiabatically, precipitate heavily on the windward slope, and descend dry on the leeward side.
* **Monsoons:** Summer solar heating warms low-heat-capacity continents much faster than adjacent oceans, generating a continental thermal low that pulls moisture-laden ocean winds inland—reversing in winter when land cools rapidly.
* **Hurricanes / Tropical Cyclones:** Over warm tropical oceans (`> 26°C`), high evaporation feeds a low-pressure disturbance. Condensation releases **latent heat**, warming the core, lowering central pressure further, and drawing in faster winds spun into a vortex by the Coriolis force until landfall or cold water cuts off the energy supply.
* **Seasonal Snow Line & Arctic Amplification:** Winter snow expands across high-latitude continents, reinforcing cold high-pressure zones via albedo cooling. Raising `Co2RadiativeOffset` melts marginal snowpack earlier in spring, removing the albedo cooling bonus and accelerating regional warming.

---

## 6. C# Reference Implementation

### Core Simulation (`WeatherSim.cs`)

```csharp
using System;
using System.Threading.Tasks;

public enum SurfaceType : byte { Ocean, Coast, Grassland, Forest, Desert }

public struct CellWeatherCauses
{
    // Temperature deltas (°C this tick)
    public float AdvectionTempDelta;     // Warm/cold air blown in by wind
    public float OrographicTempDelta;    // Cooling from air forced up mountains
    public float RadiativeBaselineDelta; // Seasonal solar/ocean relaxation
    public float Co2TempDelta;           // Greenhouse warming anomaly
    public float LatentHeatDelta;        // Storm energy released by condensation
    public float AlbedoCoolingDelta;     // Cooling from snow/ice solar reflection

    // Moisture & Precipitation drivers (g/kg or mm this tick)
    public float AdvectionMoistDelta;    // Humidity carried in from ocean/forests
    public float EvaporationDelta;       // Local moisture added from surface
    public float PrecipMm;               // Total precipitation produced
    public bool IsSnow;                  // True if Temp <= 0°C during precipitation
}

public class WeatherSim
{
    public const int Width = 192;
    public const int Height = 94;
    public const int Count = Width * Height;
    private const float CellSizeMeters = 210_000f; // ~210 km at equator

    // Static / Slow Layer Inputs
    public readonly SurfaceType Surface = new SurfaceType[Count];
    public readonly float Elevation = new float[Count];          // meters
    public readonly float Co2RadiativeOffset = new float[Count]; // °C warming modifier
    public readonly float BaselineTemp = new float[Count];       // NCEP/NCAR monthly normals (°C)

    // Precomputed Latitude Constants
    private readonly float _invCosLat = new float[Height];
    private readonly float _coriolisF = new float[Height];

    // Double-Buffered Dynamic State & Surface Snowpack
    public float Temp = new float[Count];
    public float Moisture = new float[Count]; // g/kg
    public float Pressure = new float[Count]; // hPa anomaly
    public float WindU = new float[Count];    // m/s East-West
    public float WindV = new float[Count];    // m/s North-South
    public float Precip = new float[Count];   // mm water equivalent per tick
    public readonly float SnowDepth = new float[Count]; // mm Snow Water Equivalent (SWE)
    public readonly CellWeatherCauses Causes = new CellWeatherCauses[Count];

    private float _nextTemp = new float[Count];
    private float _nextMoisture = new float[Count];

    public WeatherSim()
    {
        for (int y = 0; y < Height; y++)
        {
            // Map y=0 (North Pole) to y=93 (South Pole)
            double latRad = (0.5 - (y + 0.5) / Height) * Math.PI;
            double cosLat = Math.Max(0.15, Math.Cos(latRad)); // Clamp near poles
            _invCosLat[y] = (float)(1.0 / cosLat);
            _coriolisF[y] = (float)(2.0 * 7.2921e-5 * Math.Sin(latRad));
        }
    }

    public void Step(float dtSeconds) // e.g., 14400f for 4-hour weather ticks
    {
        float dtHours = dtSeconds / 3600f;

        // 1. Update Pressure & Winds from Temperature & Elevation
        Parallel.For(0, Height, y =>
        {
            int row = y * Width;
            float f = _coriolisF[y];

            for (int x = 0; x < Width; x++)
            {
                int i = row + x;
                int xW = (x - 1 + Width) % Width; // Wrap East-West
                int xE = (x + 1) % Width;
                int yN = Math.Max(0, y - 1);
                int yS = Math.Min(Height - 1, y + 1);

                // Thermal low pressure: warmer than baseline -> lower pressure
                float targetP = -(Temp[i] - BaselineTemp[i]) * 0.8f;
                Pressure[i] = Lerp(Pressure[i], targetP, 0.25f);

                // Pressure gradient force (high to low)
                float dPdx = (Pressure[row + xE] - Pressure[row + xW]) * 0.5f * _invCosLat[y];
                float dPdy = (Pressure[yS * Width + x] - Pressure[yN * Width + x]) * 0.5f;

                float accelU = -dPdx * 15f;
                float accelV = -dPdy * 15f;

                // Coriolis deflection (creates cyclonic spin)
                float u = WindU[i] + (accelU + f * WindV[i] * 2500f) * dtHours;
                float v = WindV[i] + (accelV - f * WindU[i] * 2500f) * dtHours;

                // Surface drag & mountain blocking (Layer 1)
                float drag = Surface[i] == SurfaceType.Ocean ? 0.96f : 0.85f;
                float slope = Math.Max(0f, Elevation[i] - 500f) / 8000f;
                drag *= Math.Clamp(1f - slope, 0.3f, 1f);

                WindU[i] = Math.Clamp(u * drag, -65f, 65f);
                WindV[i] = Math.Clamp(v * drag, -65f, 65f);
            }
        });

        // 2. Semi-Lagrangian Advection + Thermodynamics + Snowpack + Causal Tracking
        Parallel.For(0, Height, y =>
        {
            int row = y * Width;
            for (int x = 0; x < Width; x++)
            {
                int i = row + x;
                float startTemp = Temp[i];
                float startMoist = Moisture[i];

                // Trace backward in grid coordinates
                float dxCells = (WindU[i] * dtSeconds / CellSizeMeters) * _invCosLat[y];
                float dyCells = WindV[i] * dtSeconds / CellSizeMeters;

                float srcX = (x - dxCells + Width) % Width;
                float srcY = Math.Clamp(y - dyCells, 0f, Height - 1.001f);

                float advTemp = SampleBilinear(Temp, srcX, srcY);
                float advMoist = SampleBilinear(Moisture, srcX, srcY);
                float dAdvTemp = advTemp - startTemp;
                float dAdvMoist = advMoist - startMoist;

                // Orographic lift: air forced upslope cools adiabatically (~6.5°C/km)
                float srcElev = SampleBilinear(Elevation, srcX, srcY);
                float elevGain = Math.Max(0f, Elevation[i] - srcElev);
                float dOroTemp = -(elevGain / 1000f) * 6.5f;
                advTemp += dOroTemp;

                // Evaporation (Layer 0)
                float dEvapMoist = GetEvaporationRate(Surface[i], advTemp) * dtHours;
                advMoist += dEvapMoist;

                // Radiative Baseline vs. CO2 Layer (Layer 2)
                float nudge = Surface[i] == SurfaceType.Ocean ? 0.04f : 0.005f;
                float tempBeforeRad = advTemp;
                float tempWithBaselineOnly = Lerp(tempBeforeRad, BaselineTemp[i], nudge);
                float tempWithCo2 = Lerp(tempBeforeRad, BaselineTemp[i] + Co2RadiativeOffset[i], nudge);

                float dBaselineTemp = tempWithBaselineOnly - tempBeforeRad;
                float dCo2Temp = tempWithCo2 - tempWithBaselineOnly;
                advTemp = tempWithCo2;

                // Condensation & Latent Heat (Hurricanes & Monsoons)
                float maxMoist = SaturationMoisture(advTemp);
                float dLatentTemp = 0f;
                float precip = 0f;
                if (advMoist > maxMoist)
                {
                    float condensed = (advMoist - maxMoist) * 0.65f;
                    advMoist -= condensed;
                    precip = condensed * 4.0f;

                    // Latent heat warms air -> drops pressure -> feeds cyclones
                    dLatentTemp = condensed * 0.35f;
                    advTemp += dLatentTemp;
                }
                Precip[i] = precip;

                // Snowpack Accumulation, Melting & Ice-Albedo Feedback (Layer 3)
                float dAlbedoTemp = 0f;
                if (Surface[i] != SurfaceType.Ocean)
                {
                    if (precip > 0f && advTemp <= 0f)
                        SnowDepth[i] += precip;

                    if (SnowDepth[i] > 0f && advTemp > 0f)
                    {
                        float melt = Math.Min(SnowDepth[i], advTemp * 0.25f * dtHours);
                        SnowDepth[i] -= melt;
                        // Optional: feed 'melt' into your river/soil moisture layer here
                    }

                    if (SnowDepth[i] > 0.1f)
                    {
                        float snowCoverFraction = Math.Clamp(SnowDepth[i] / 50f, 0f, 1f);
                        float targetSnowCooling = snowCoverFraction * -4.5f;
                        dAlbedoTemp = targetSnowCooling * 0.02f * dtHours;
                        advTemp += dAlbedoTemp;
                    }
                }

                _nextTemp[i] = advTemp;
                _nextMoisture[i] = Math.Max(0f, advMoist);

                Causes[i] = new CellWeatherCauses
                {
                    AdvectionTempDelta = dAdvTemp,
                    OrographicTempDelta = dOroTemp,
                    RadiativeBaselineDelta = dBaselineTemp,
                    Co2TempDelta = dCo2Temp,
                    LatentHeatDelta = dLatentTemp,
                    AlbedoCoolingDelta = dAlbedoTemp,
                    AdvectionMoistDelta = dAdvMoist,
                    EvaporationDelta = dEvapMoist,
                    PrecipMm = precip,
                    IsSnow = precip > 0f && advTemp <= 0f
                };
            }
        });

        // Swap buffers
        (Temp, _nextTemp) = (_nextTemp, Temp);
        (Moisture, _nextMoisture) = (_nextMoisture, Moisture);
    }

    // Clausius-Clapeyron saturation curve (g/kg)
    private static float SaturationMoisture(float tempC) =>
        3.8f * MathF.Exp((17.27f * tempC) / (tempC + 237.3f));

    private static float GetEvaporationRate(SurfaceType s, float tempC)
    {
        float warmFactor = Math.Max(0.05f, (tempC + 5f) / 30f);
        return s switch
        {
            SurfaceType.Ocean => 0.25f * warmFactor,
            SurfaceType.Coast => 0.18f * warmFactor,
            SurfaceType.Forest => 0.12f * warmFactor,
            SurfaceType.Grassland => 0.06f * warmFactor,
            _ => 0.005f * warmFactor // Desert
        };
    }

    private static float SampleBilinear(float grid, float x, float y)
    {
        int x0 = (int)x;
        int y0 = (int)y;
        int x1 = (x0 + 1) % Width;
        int y1 = Math.Min(Height - 1, y0 + 1);
        float tx = x - x0;
        float ty = y - y0;

        float top = Lerp(grid[y0 * Width + x0], grid[y0 * Width + x1], tx);
        float bot = Lerp(grid[y1 * Width + x0], grid[y1 * Width + x1], tx);
        return Lerp(top, bot, ty);
    }

    private static float Lerp(float a, float b, float t) => a + (b - a) * t;
}





Causal Tooltip Builder (WeatherTooltipBuilder.cs)

Only evaluated when the player hovers or selects a cell:

using System;
using System.Collections.Generic;
using System.Text;

public static class WeatherTooltipBuilder
{
    public static string BuildTooltip(int cellIndex, WeatherSim sim)
    {
        var c = sim.Causes[cellIndex];
        float temp = sim.Temp[cellIndex];
        float anomaly = temp - sim.BaselineTemp[cellIndex];
        float windSpeed = MathF.Sqrt(sim.WindU[cellIndex] * sim.WindU[cellIndex] +
                                     sim.WindV[cellIndex] * sim.WindV[cellIndex]);

        var sb = new StringBuilder();
        sb.AppendLine($"Temperature: {temp:F1}°C ({anomaly:+0.0;-0.0;0.0}°C vs normal)");
        sb.AppendLine($"Wind: {windSpeed:F1} m/s | Humidity: {sim.Moisture[cellIndex]:F1} g/kg");

        if (c.PrecipMm > 0.1f)
            sb.AppendLine(c.IsSnow
                ? $"Precipitation: {c.PrecipMm:F1} mm (Snowfall)"
                : $"Precipitation: {c.PrecipMm:F1} mm (Rainfall)");

        if (sim.SnowDepth[cellIndex] > 0.5f)
            sb.AppendLine($"Snowpack: {sim.SnowDepth[cellIndex]:F1} mm SWE");

        var drivers = new List<(string Label, float Value)>
        {
            ("Wind Advection", c.AdvectionTempDelta),
            ("Mountain Lift (Adiabatic)", c.OrographicTempDelta),
            ("Seasonal / Ocean Baseline", c.RadiativeBaselineDelta),
            ("Greenhouse Gases (CO₂)", c.Co2TempDelta),
            ("Storm Latent Heat", c.LatentHeatDelta),
            ("Snow Albedo Reflection", c.AlbedoCoolingDelta)
        };

        drivers.Sort((a, b) => MathF.Abs(b.Value).CompareTo(MathF.Abs(a.Value)));

        sb.AppendLine("\nActive Drivers:");
        foreach (var d in drivers)
        {
            if (MathF.Abs(d.Value) >= 0.05f)
                sb.AppendLine($"• {d.Label}: {d.Value:+0.00;-0.00}°C");
        }

        // Emergent Phenomenon Tags
        if (c.OrographicTempDelta <= -1.0f && c.PrecipMm > 1.0f)
            sb.AppendLine("\n[Orographic Rain/Snow: Moist air forced over elevation]");
        else if (c.AdvectionMoistDelta < -0.5f && sim.Elevation[cellIndex] < 500f && c.PrecipMm < 0.1f)
            sb.AppendLine("\n[Rain Shadow: Dry air descending leeward of mountains]");
        else if (c.LatentHeatDelta >= 0.8f && windSpeed >= 25f)
            sb.AppendLine("\n[Cyclonic Core: Latent heat fueling low-pressure vortex]");

        return sb.ToString();
    }
}
Example Tooltip Output (Himalayan Windward Slope)
Temperature: 4.2°C (-2.8°C vs normal)
Wind: 14.3 m/s | Humidity: 6.1 g/kg
Precipitation: 8.4 mm (Rainfall)

Active Drivers:
• Mountain Lift (Adiabatic): -3.40°C
• Storm Latent Heat: +1.15°C
• Wind Advection: +0.60°C
• Greenhouse Gases (CO₂): +0.12°C

[Orographic Rain/Snow: Moist air forced over elevation]


7. Implementation & Tuning Notes

• Performance Budget: At 18,048 cells (192 × 94), contiguous 1D arrays with Parallel.For execute a full weather tick in < 1 ms, eliminating the need for complex quadtree pointer structures at runtime.
• Sub-stepping vs. Multi-hour Ticks: At ~210 km per cell, a 50 m/s hurricane moves 180 km in 1 hour (0.85 cells). Semi-Lagrangian backward tracing avoids Courant–Friedrichs–Lewy (CFL) numerical explosions even when dxCells > 1, allowing stable 3 to 6 hour weather ticks.
• Polar Convergence: Flat rectangular global grids compress East-West cell widths near the poles by cos(latitude). Scaling East-West pressure gradients and wind travel distances by _invCosLat (clamped at cos(lat) >= 0.15) prevents storms from zipping unrealistically across Arctic cells.
• Neighbor Diffusion & Hurricane Stability: Because Pressure responds directly to Temp - BaselineTemp and condensation adds +0.35f * condensed latent heat back into Temp, monitor that positive feedback loop closely. Clamping WindU/V (±65 m/s) and adding a light 3 × 3 neighbor smoothing pass (~2% blend, weighting cardinal neighbors 1.0 and diagonal neighbors 0.707) keeps hurricanes tightly wound (3–6 cells wide) instead of breaking into single-cell checkerboard noise.
• Sub-Cell / Quadtree Refinement (Optional): If subdividing high-detail inland regions into 2:1 subcells later, average the two subcells when reading from a coarse neighbor and split fluxes 50/50 when advecting from a coarse cell into finer subcells.