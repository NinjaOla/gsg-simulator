---
name: verify-weather-cells
description: Verify the regional weather of single cells (temperature, rain, snow, soil) with deterministic Earth runs and Aspire structured telemetry.
---

# Verify weather cells

Use the standalone weather-probe, not a live campaign. It reads the built Earth profile and runs the
regional weather for 2024, seed 42, starting on 2023-12-31. It does not run the simulated weather.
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
$rows | Where-Object Month -eq '2024-07' | Format-Table CellId,Surface,RainMm,SnowMm,WetDays,EvaporationMm,SoilMm,NormalMm
```

Check for one row per month and distinct selected cell (72 rows for six cells). Do not sum duplicate
runs. Missing records are not zeroes: check `aspire logs weather-probe --apphost $app` and export status.
Use up to 16 IDs. Parse numeric attributes using invariant culture.

Compare January and July offshore (137038), near Mumbai (137039), eastward
(137040, 137041), inland Maharashtra (136041) and the Sahara control (134005).
Check whether a wet coast stops abruptly at dry inland cells. Compare rain plus
snow against monthly normal precipitation, not daily readings. Soil is closing
storage, not a sum. Ocean evaporation is not part of this model. A single seed
can reveal regressions but cannot validate a climatology. Report discrepancies.

For single days, set `WeatherProbe__DailyFrom` and `WeatherProbe__DailyThrough` (yyyy-MM-dd) and search
DailyWeather: one row per cell and day. For ten years against the averages, run the console with
`--weather-calibration`.

Run `dotnet test tests\SimEngine.Tests -c Release --filter FullyQualifiedName~EnvironmentTests`.
Stop only the host you started with `aspire stop --apphost $app --non-interactive`.
