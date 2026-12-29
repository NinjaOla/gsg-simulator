"""Extract the Nordic 1 km grid from Eurostat's ESTAT_Census_2021_V3.csv."""

import csv
import gzip
import sys
from pathlib import Path


def extract(source):
    cells = {}
    with source.open(encoding="utf-8-sig", newline="") as stream:
        for row in csv.DictReader(stream):
            if not set(row["CNTR_ID"].split("-")) <= {"FI", "NO", "SE"}:
                continue
            code, count = row["GRD_ID"], int(row["T"])
            if code.endswith("_unallocated") or count <= 0:
                continue
            if not code.startswith("CRS3035RES1000mN"):
                raise ValueError(code)
            north, east = map(int, code.removeprefix("CRS3035RES1000mN").split("E"))
            key = east // 1000, north // 1000
            if east % 1000 or north % 1000 or key in cells:
                raise ValueError(code)
            cells[key] = count
    return cells


if __name__ == "__main__":
    cells = extract(Path(sys.argv[1]))
    if (len(cells), sum(cells.values())) != (244905, 21285597):
        raise ValueError("Expected the complete 2021 V3 Nordic extract")
    folder = Path(__file__).resolve().parents[1] / "src/SimEngine.Game/data/packs/earth-next/bodies/earth/population/europe"
    folder.mkdir(parents=True, exist_ok=True)
    with (folder / "nordic.csv.gz").open("wb") as output:
        with gzip.GzipFile(filename="", mode="wb", fileobj=output, mtime=0) as grid:
            grid.write(b"EPSG:3035,1000,2021\n")
            for (east, north), count in sorted(cells.items()):
                grid.write(f"{east},{north},{count}\n".encode("ascii"))
