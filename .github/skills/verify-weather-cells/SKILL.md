---
name: verify-weather-cells
description: Verify cell weather, rain transport, and baseline versus physics-first changes using Aspire structured telemetry and deterministic Earth simulations.
---

# Verify weather cells

Use the standalone weather-probe, not a live campaign. It reads the built Earth
profile and runs the enabled models for 2024, seed 42, starting on 2023-12-31.
Keep the same cells, profile and seed before and after an edit. Rebuild between runs.

From the repository root, check `aspire ps` first. Reuse an existing host only
with permission; never stop another user's host. For a fresh run:

```powershell
$app = 'src\SimEngine.AppHost'
$env:WeatherProbe__Cells = '137038,137039,137040,137041,136041,134005'
aspire start --isolated --apphost $app --non-interactive
aspire resource weather-probe start --apphost $app --non-interactive
```

Wait for the resource to finish. In Aspire Structured logs select weather-probe
and search WeatherCell, or use the dashboard telemetry API through the CLI:

```powershell
$logs = aspire otel logs weather-probe --apphost $app --format Json --search WeatherCell -n 400 --nologo | ConvertFrom-Json
$rows = $logs.attributes
$rows | Where-Object Month -eq '2024-07' | Format-Table CellId,Model,Surface,RainMm,SnowMm,WetDays,EvaporationMm,SoilMm,NormalMm
```

Check for one row per month, distinct selected cell and enabled model (144 rows
for six cells with both models). Do not sum duplicate runs. Missing records are
not zeroes: check `aspire logs weather-probe --apphost $app` and export status.
Use up to 16 IDs. Parse numeric attributes using invariant culture.

Compare January and July offshore (137038), near Mumbai (137039), eastward
(137040, 137041), inland Maharashtra (136041) and the Sahara control (134005).
Check whether a wet coast stops abruptly at dry inland cells. Compare rain plus
snow against monthly normal precipitation, not daily readings. Soil is closing
storage, not a sum. Baseline ocean evaporation is not simulated. A single seed
can reveal regressions but cannot validate a climatology. Report discrepancies.

Repeat the log query with `--search PhysicsMoisture` for the physics water
budget and `--search PhysicsAir` for pressure and wind (12 rows per selected cell
for each query with physics enabled). Join on CellId and Month. Opening + signed
prevailing, onshore and pressure mixing + evaporation must equal rain + snow +
ventilation + overflow + closing, all in mm. UpliftMm is included in rain and
snow, not an additional loss. Verify zero ResidualMm and that each closing
matches the next opening. Ventilation and overflow should now be zero. For
global conservation compare area-weighted depths plus saved volume remainders
against evaporation minus precipitation, as in `EnvironmentTests`.

For ridge tests append `115003,115004,132045,131045` to the selection before
starting the host. Compare Norway west/east and Himalayan south/north. Look for
windward uplift and a change in wind direction between January and July.
PressureHpa, EastMs and NorthMs are monthly means for the pressure component
before edge blocking, not total wind. Positive means eastward/northward.
PressureMixMm includes pressure drift, turbulent exchange and depth rounding.
Use separate searches for each record type to avoid truncating the results.

Run `dotnet test tests\SimEngine.Tests -c Release --filter FullyQualifiedName~EnvironmentTests`.
Stop only the host you started with `aspire stop --apphost $app --non-interactive`.
