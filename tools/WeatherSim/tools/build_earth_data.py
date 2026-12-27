"""Builds terrain.bin.gz of the game's Earth pack (768 x 376 subcells, south to north, 180W to 180E).

Inputs (elevation and land mask are public domain, NOAA):
  etopo20data.gz                      20-arc-minute elevation, shipped with matplotlib basemap examples
  globe_combined_mask_compressed.npz  1 km land mask, from the global-land-mask package on PyPI
  earth-topography-10arcmin.nc        10-arc-minute elevation (ETOPO1, NOAA), from github.com/fatiando-data. Needs h5py.
                                      Only the highest point in each subcell is kept: the ridge line that averages hide.
Usage: python build_earth_data.py etopo20data.gz globe_combined_mask_compressed.npz earth-topography-10arcmin.nc out.bin.gz
"""
import gzip, sys
import numpy as np

NX, NY = 768, 376
z = np.loadtxt(gzip.open(sys.argv[1])).reshape(-1)
nlat = 540 if z.size % 540 == 0 else 541
z = z.reshape(nlat, -1)
print("etopo", z.shape, z.min(), z.max())
nlon = z.shape[1]
if nlon == 1081: z = z[:, :-1]; nlon = 1080
lon0 = 20.0 + 180.0 / 1080 if nlat == 540 else 20.0
lats = np.linspace(-90 + 90 / nlat, 90 - 90 / nlat, nlat) if nlat == 540 else np.linspace(-90, 90, nlat)

K = 3                                   # oversample, then block mean
flon = -180 + (np.arange(NX * K) + .5) * 360 / (NX * K)
flat = -90 + (np.arange(NY * K) + .5) * 180 / (NY * K)
fx = ((flon - lon0) % 360) / (360 / nlon); x0 = np.floor(fx).astype(int); wx = fx - x0
fy = np.clip(np.interp(flat, lats, np.arange(nlat)), 0, nlat - 1.001); y0 = np.floor(fy).astype(int); wy = (fy - y0)[:, None]
g = lambda a, b: z[np.ix_(a, b % nlon)]
f = (g(y0, x0) * (1 - wx) + g(y0, x0 + 1) * wx) * (1 - wy) + (g(y0 + 1, x0) * (1 - wx) + g(y0 + 1, x0 + 1) * wx) * wy
elev = f.reshape(NY, K, NX, K).mean((1, 3))

d = np.load(sys.argv[2], allow_pickle=False)
ocean, mlat = d["mask"], d["lat"]       # True = ocean
if mlat[0] > mlat[-1]: ocean = ocean[::-1]
yi = np.arange(21600) * NY // 21600; xi = np.arange(43200) * NX // 43200
land = np.zeros((NY, NX)); n = np.bincount(yi, minlength=NY)
xb = np.searchsorted(xi, np.arange(NX))
for y in range(21600): land[yi[y]] += np.add.reduceat((~ocean[y]).astype(np.int32), xb)
land /= n[:, None] * np.bincount(xi, minlength=NX)[None]
print("land fraction", (land.mean(1) * np.cos(np.radians(-90 + (np.arange(NY) + .5) * 180 / NY))).sum() / np.cos(np.radians(-90 + (np.arange(NY) + .5) * 180 / NY)).sum())

import h5py
with h5py.File(sys.argv[3]) as f:
    fine, la, lo = f["topography"][:-1, :-1], f["latitude"][:-1], f["longitude"][:-1]
ridge = np.zeros((NY, NX))
# each subcell takes the highest grid point within its own bounds, widened by half a step so none is missed
for y in range(NY):
    a, b = -90 + y * 180 / NY, -90 + (y + 1) * 180 / NY
    rows = np.where((la >= a - .04) & (la <= b + .04))[0]
    band = fine[rows].max(0)
    for x in range(NX):
        c, d = -180 + x * 360 / NX, -180 + (x + 1) * 360 / NX
        ridge[y, x] = band[(lo >= c - .04) & (lo <= d + .04)].max()
ridge = np.maximum(ridge, elev)

with gzip.GzipFile(sys.argv[4], "wb", 9, mtime=0) as o:
    o.write(np.round(elev).astype("<i2").tobytes()); o.write(np.round(land * 255).astype("u1").tobytes()); o.write(np.round(ridge).astype("<i2").tobytes())
np.save("/tmp/elev.npy", elev); np.save("/tmp/land.npy", land)
