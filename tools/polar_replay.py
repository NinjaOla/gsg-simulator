"""Replay one year of frozen NOAA ocean columns from a standalone daily probe on stdin."""

from collections import defaultdict
from datetime import date, timedelta
import json
from pathlib import Path
from statistics import mean
import sys


DAY = 86400
AIR = 10_000_000
WATER = 205_000_000
EXCHANGE = 18
FREEZE = -1.8
FUSION = 334_000  # J/kg
CASES = ('control', 'no_transport', 'phase', 'insulated', 'insulated_no_transport', 'insulated_1m')


def read_trace(lines):
    records = defaultdict(dict)
    run = None
    for line in lines:
        fields = line.split()
        if not fields or fields[0] not in ('WeatherProbeRun', 'DailyWeather', 'DailyHeat'):
            continue
        kind, key, *values = fields
        if kind == 'WeatherProbeRun':
            if run is not None or key != 'earth-planetary':
                raise ValueError('Expected one physical Earth probe run')
            run = dict(v.split('=') for v in values)
            if run.get('sea_ice', 'false').lower() != 'false':
                raise ValueError('Offline replay requires a slab control, not coupled ice')
            continue
        day = date.fromisoformat(values[0])
        row = dict(v.split('=') for v in values[1:])
        entry = records[int(key), day]
        if run is None or row.pop('seed') != run['seed'] or kind in entry or row.pop('model', 'physics') != 'physics':
            raise ValueError(f'Mixed or duplicate records for {key} on {day}')
        entry[kind] = {k: float(v) for k, v in row.items()}
    if not records:
        raise ValueError('No daily weather or heat records')
    start, end = date.fromisoformat(run['from']), date.fromisoformat(run['through'])
    if start != date(end.year - 1, 12, 31) or end != date(end.year, 12, 31):
        raise ValueError('Include the preceding December 31 and one complete calendar year')
    days = [start + timedelta(days=i) for i in range((end - start).days + 1)]
    ids = sorted({cell for cell, _ in records})
    if len(records) != len(days) * len(ids) or any(len(v) != 2 or not start <= d <= end for (_, d), v in records.items()):
        raise ValueError('Incomplete weather/heat trace')
    return ids, days, {key: pair['DailyWeather'] | pair['DailyHeat'] for key, pair in records.items()}


def loss(celsius):
    return 0.6 * 5.670374419e-8 * (celsius + 273.15) ** 4


def advance(case, air, water, r):
    # Keep the observed solar absorption, precipitation and (unless removed) sensible import.
    transport = 0 if case.endswith('no_transport') else r['transport_jm2']
    air_sun = 0.18 * r['sun_wm2']
    surface_sun = r['absorbed_wm2'] - air_sun
    air_loss = 0.55 * loss(air / AIR)
    a = air + transport + DAY * (air_sun - air_loss)
    if case in ('control', 'no_transport'):
        surface_loss = 0.45 * loss(water / WATER)
        w = water + DAY * (surface_sun - surface_loss)
        exchange = (w / WATER - a / AIR) / (1 / (EXCHANGE * DAY) + 1 / WATER + 1 / AIR)
    else:
        # All energy below the liquid freezing point is latent, not a colder liquid.
        # For insulation, balance a massless skin against conduction from the interface.
        skin = FREEZE
        if case.startswith('insulated'):
            # Change resistance only, not opening energy, for the thin-cover sensitivity.
            thickness = 1 if case == 'insulated_1m' else (FREEZE * WATER - water) / (917 * FUSION)
            conductance = 2.2 / thickness  # W/m2/K
            low = -273.15
            for _ in range(50):
                mid = (low + skin) / 2
                sensible = (mid - a / AIR) / (1 / EXCHANGE + DAY / AIR)
                net = surface_sun - 0.45 * loss(mid) - sensible + conductance * (FREEZE - mid)
                if net > 0:
                    low = mid
                else:
                    skin = mid
        surface_loss = 0.45 * loss(skin)
        w = water + DAY * (surface_sun - surface_loss)
        exchange = (skin - a / AIR) / (1 / (EXCHANGE * DAY) + 1 / AIR)
    condensation = (r['rain_mm'] + r['snow_mm']) * 2_500_000
    closing_air = a + exchange + condensation
    closing_water = w - exchange + r['latent_jm2'] - condensation
    expected = transport + DAY * (r['absorbed_wm2'] - air_loss - surface_loss) + r['latent_jm2']
    residual = (closing_air - air) + (closing_water - water) - expected
    if not abs(residual) < 1e-4:
        raise ValueError(f'{case}: heat residual {residual} J/m2')
    if not 0 < FREEZE * WATER - closing_water < WATER / 4100 * FUSION:
        raise ValueError(f'{case}: outside the partially frozen slab experiment')
    return closing_air, closing_water


def replay(profile, lines):
    ids, days, records = read_trace(lines)
    cells = {c['cellId']: c for c in profile['cells']}
    normals = {n['id']: n['months'] for n in profile['normals']}
    if profile['worldId'] != 'earth-planetary' or profile['planet'] or profile['layers']:
        raise ValueError('Use the unmodified NOAA planetary export')
    results = []
    for cell in ids:
        if cells[cell]['surface'] != 'ocean':
            raise ValueError(f'{cell} is not pure ocean')
        opening = records[cell, days[0]]
        # The implicit exchange gives the exact post-exchange temperature difference,
        # before latent transfers. Avoid initializing from rounded display temperatures.
        total = opening['closing_jm2'] - opening['latent_jm2']
        air0 = AIR * (total - WATER * opening['exchange_wm2'] / EXCHANGE) / (AIR + WATER)
        air0 += (opening['rain_mm'] + opening['snow_mm']) * 2_500_000
        water0 = opening['closing_jm2'] - air0
        if not 0 < FREEZE * WATER - water0 < WATER / 4100 * FUSION:
            raise ValueError(f'{cell}: requires a frozen opening column')
        for case in CASES:
            air, water = air0, water0
            months = defaultdict(list)
            for day in days[1:]:
                r = records[cell, day]
                air, water = advance(case, air, water, r)
                if case == 'control' and (abs(air + water - r['closing_jm2']) > 0.001 or
                                           abs(air / AIR - r['air_c']) > 0.050001):
                    raise ValueError(f'{cell} {day}: replay does not match solver')
                months[day.month].append(air / AIR)
            normal = normals[cells[cell]['normal']]
            error = mean(abs(mean(v) - normal[m - 1]['temperatureC10'] / 10) for m, v in months.items())
            results.append((cell, case, mean(months[1]), mean(months[7]), error))
    print('cell case jan_air_c jul_air_c monthly_air_mae_c')
    for cell, case, jan, jul, error in results:
        print(cell, case, f'{jan:.3f} {jul:.3f} {error:.3f}')
    for case in CASES:
        error = mean(result[-1] for result in results if result[1] == case)
        print('mean', case, '-', '-', f'{error:.3f}')


if __name__ == '__main__':
    replay(json.loads(Path(sys.argv[1]).read_bytes()), sys.stdin)
