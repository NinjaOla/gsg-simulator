"""Build Earth Real's independent WorldPop 2025 ODbL database from the global GeoTIFF."""

import math
import struct
import sys
import zlib
from pathlib import Path

import numpy as np
import rasterio


def tiles(source):
    if (source.crs.to_epsg(), source.width, source.height) != (4326, 43200, 17280) or not np.allclose(
        source.bounds, (-180, -60, 180, 84), atol=0.00001, rtol=0
    ):
        raise ValueError("Expected the WorldPop R2025A global 30 arc-second mosaic")

    # Map pixel centres to roughly square 1 km cells. Narrow the number of
    # columns towards the poles, but never move a resident across a degree line.
    centres = (np.arange(120) + 0.5) / 120
    total = 0.0
    for south in range(-60, 84):
        top = (83 - south) * 120
        strip = source.read(1, window=((top, top + 120), (0, 43200)))[::-1]
        width = round(111.195 * math.cos(math.radians(south + 0.5)))
        dest = (centres * 111).astype(int)[:, None] * width + (centres * width).astype(int)
        for x in range(360):
            block = strip[:, x * 120 : (x + 1) * 120]
            valid = block > 0
            if not valid.any():
                continue
            counts = np.bincount(dest[valid], weights=block[valid], minlength=111 * width)
            # Largest remainders within each tile; carry fractional tile totals
            # forward so rounding cannot change the rounded global population.
            before = round(total)
            total += float(counts.sum())
            whole = counts.astype("<u4")
            extra = round(total) - before - int(whole.sum())
            if extra:
                whole[np.argsort(whole - counts, kind="stable")[:extra]] += 1
            if whole.any():
                yield x - 180, south, width, whole


if __name__ == "__main__":
    folder = Path(__file__).resolve().parents[1] / "src/SimEngine.Game/data/packs/earth-real/bodies/earth/population"
    folder.mkdir(exist_ok=True)
    total = occupied = 0
    with rasterio.open(sys.argv[1]) as source, (folder / "worldpop-2025.state").open("wb") as output:
        output.write(b"WP1K")
        output.write(struct.pack("<H", 2025))
        for west, south, width, counts in tiles(source):
            total += int(counts.sum())
            occupied += np.count_nonzero(counts)
            data = zlib.compress(counts.tobytes(), 6)
            output.write(struct.pack("<hbBH", west, south, width, len(data)))
            output.write(data)
    print(f"{total:,} residents in {occupied:,} cells")
