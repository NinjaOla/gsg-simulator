"""Approximate game-scale locations, not terminal boundaries or airfield data."""
import sys

import shapely as s
from shapely.ops import nearest_points

from common import feature, inverse, land, project, write

airports = [
    ("efhk", "Helsinki-Vantaa", 24.96, 60.32),
    ("eftu", "Turku", 22.26, 60.515),
    ("eftp", "Tampere-Pirkkala", 23.61, 61.415),
    ("efva", "Vaasa", 21.76, 63.05),
    ("efkk", "Kokkola-Pietarsaari", 23.14, 63.72),
    ("efou", "Oulu", 25.36, 64.93),
    ("efro", "Rovaniemi", 25.83, 66.56),
    ("efki", "Kajaani", 27.69, 64.285),
    ("efku", "Kuopio", 27.8, 63.01),
    ("efkt", "Kittilä", 24.85, 67.7),
    ("efiv", "Ivalo", 27.41, 68.61),
    ("efks", "Kuusamo", 29.24, 66.0),
    ("efma", "Mariehamn", 19.9, 60.12),
]
ports = [
    ("vuosaari", "Helsinki–Vuosaari", 25.18, 60.215),
    ("kotka", "Kotka", 26.925, 60.45),
    ("hamina", "Hamina", 27.15, 60.537),
    ("hanko", "Hanko", 22.97, 59.828),
    ("turku", "Turku", 22.216, 60.44),
    ("naantali", "Naantali", 22.046, 60.456),
    ("rauma", "Rauma", 21.46, 61.13),
    ("pori", "Pori", 21.48, 61.6),
    ("vaasa", "Vaasa", 21.57, 63.087),
    ("kokkola", "Kokkola", 23.054, 63.85),
    ("oulu", "Oulu", 25.42, 64.98),
    ("kemi", "Kemi", 24.52, 65.67),
    ("tornio", "Tornio", 24.16, 65.75),
    ("raahe", "Raahe", 24.42, 64.65),
]
mask = land(sys.argv[1])
for layer, role, locations in [("airports", "international", airports), ("ports", "industrial", ports)]:
    features = []
    for key, name, x, y in locations:
        p = s.Point(x, y)
        if not mask.contains(p):
            area = s.transform(mask.intersection(p.buffer(.15)), project, interleaved=False)
            q = nearest_points(s.transform(p, project, interleaved=False), area.buffer(-80))[1]
            p = s.set_precision(s.transform(q, inverse, interleaved=False), 1e-6)
            print(name, p)
        assert mask.contains(p)
        features.append(feature(layer + "-" + key, dict(name=name, role=role), p))
    write(layer, "strategic", features)
