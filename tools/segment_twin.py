"""Experimental: split a twin into object instances by geometry alone.

1. Merge every tile's LOD0 (twin/world frame, z up).
2. Structure: floor (up-facing, within --floor-band of --datum-z), ceiling (horizontal, at least
   --ceiling-height above the datum) and walls (vertical planes with at least --wall-area m^2 and
   --wall-height m of height span, found by binning normal direction and plane offset).
3. The remaining faces are grouped by 26-connectivity of --voxel sized cells; groups between
   --min-extent and --max-extent are kept as objects.

Writes <out>/labels.npz (per face: -2 structure, -1 clutter/noise, >=0 object id), objects.json
and preview images. Nothing here runs on the headset.

usage: python -I tools/segment_twin.py work/twin/CAB_G_HD <out dir> [--yaw 52.75]
"""
import argparse
import glob
import json
from pathlib import Path

import numpy as np
from scipy.sparse import coo_matrix
from scipy.sparse.csgraph import connected_components


def load(twin):
    pos, col, fac, off = [], [], [], 0
    for f in sorted(glob.glob(str(Path(twin) / "simplified" / "*" / "lod0.npz"))):
        d = np.load(f)
        pos.append(d["positions"].astype(np.float64)); col.append(d["colors"]); fac.append(d["faces"].astype(np.int64) + off)
        off += len(d["positions"])
    return np.concatenate(pos), np.concatenate(col), np.concatenate(fac)


def face_geometry(p, f):
    a, b, c = p[f[:, 0]], p[f[:, 1]], p[f[:, 2]]
    cross = np.cross(b - a, c - a)
    area = np.linalg.norm(cross, axis=1) / 2
    normal = cross / np.maximum(area[:, None] * 2, 1e-12)
    return (a + b + c) / 3, normal, area


def walls(cent, normal, area, vertical, min_area, min_height, angle_bin=5., offset_bin=.05, tol=.05):
    """Vertical planes: bin faces by normal direction (mod 180 deg) and signed offset, keep big tall bins."""
    idx = np.flatnonzero(vertical)
    n = normal[idx, :2] / np.maximum(np.linalg.norm(normal[idx, :2], axis=1, keepdims=True), 1e-9)
    ang = np.degrees(np.arctan2(n[:, 1], n[:, 0])) % 180
    flip = np.where(np.degrees(np.arctan2(n[:, 1], n[:, 0])) % 360 >= 180, -1, 1)
    r = np.radians(ang)
    offset = (cent[idx, 0] * np.cos(r) + cent[idx, 1] * np.sin(r))
    a_key = np.round(ang / angle_bin).astype(np.int64) % int(180 / angle_bin)
    o_key = np.round(offset / offset_bin).astype(np.int64)
    key = a_key * 10_000_000 + o_key
    uniq, inv = np.unique(key, return_inverse=True)
    bin_area = np.bincount(inv, weights=area[idx])
    zmin = np.full(len(uniq), np.inf); zmax = np.full(len(uniq), -np.inf)
    np.minimum.at(zmin, inv, cent[idx, 2]); np.maximum.at(zmax, inv, cent[idx, 2])
    # Neighbouring offset bins of one wall: accept a bin when it or its neighbours form a big tall plane.
    big = set()
    lookup = {k: i for i, k in enumerate(uniq)}
    for i, k in enumerate(uniq):
        tot, lo, hi = 0., np.inf, -np.inf
        for d in (-1, 0, 1):
            j = lookup.get(k + d)
            if j is not None:
                tot += bin_area[j]; lo = min(lo, zmin[j]); hi = max(hi, zmax[j])
        if tot >= min_area and hi - lo >= min_height:
            big.add(i)
    mask = np.zeros(len(cent), bool)
    mask[idx[np.isin(inv, list(big))]] = True
    del flip, tol
    return mask


def local_floor(cent, nz, area, datum, cell=.5, band=(-.4, .6)):
    """Floor height per 0.5 m column: the area-weighted median of up-facing faces near the datum; datum where none."""
    up = (nz > .85) & (cent[:, 2] > datum + band[0]) & (cent[:, 2] < datum + band[1])
    key = np.floor(cent[:, :2] / cell).astype(np.int64)
    lin = key[:, 0] * 1_000_003 + key[:, 1]
    floor = np.full(len(cent), datum)
    cells, inv = np.unique(lin, return_inverse=True)
    heights = np.full(len(cells), np.nan)
    ui = np.flatnonzero(up)
    order = ui[np.lexsort((cent[ui, 2], inv[ui]))]
    groups = np.split(order, np.flatnonzero(np.diff(inv[order])) + 1)
    for g in groups:
        if len(g) == 0 or area[g].sum() < .02:
            continue
        w = np.cumsum(area[g]); heights[inv[g[0]]] = cent[g[np.searchsorted(w, w[-1] / 2)], 2]
    ok = ~np.isnan(heights)
    floor = np.where(ok[inv], heights[inv], datum)
    return floor


def voxel_components(points, size):
    keys = np.floor(points / size).astype(np.int64)
    keys -= keys.min(0)
    dims = keys.max(0) + 1
    lin = (keys[:, 0] * dims[1] + keys[:, 1]) * dims[2] + keys[:, 2]
    cells, inv = np.unique(lin, return_inverse=True)
    ck = np.stack(np.unravel_index(cells, tuple(dims)), 1)
    rows, cols = [], []
    for dx in (-1, 0, 1):
        for dy in (-1, 0, 1):
            for dz in (-1, 0, 1):
                if (dx, dy, dz) <= (0, 0, 0):
                    continue
                nk = ck + (dx, dy, dz)
                ok = np.all((nk >= 0) & (nk < dims), 1)
                nl = (nk[:, 0] * dims[1] + nk[:, 1]) * dims[2] + nk[:, 2]
                pos = np.searchsorted(cells, nl)
                hit = ok & (pos < len(cells)) & (cells[np.minimum(pos, len(cells) - 1)] == nl)
                rows.append(np.flatnonzero(hit)); cols.append(pos[hit])
    r = np.concatenate(rows); c = np.concatenate(cols)
    g = coo_matrix((np.ones(len(r), np.int8), (r, c)), shape=(len(cells), len(cells)))
    _, cell_label = connected_components(g, directed=False)
    return cell_label[inv]


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("twin", type=Path)
    ap.add_argument("out", type=Path)
    ap.add_argument("--datum-z", type=float, default=0.)
    ap.add_argument("--floor-band", type=float, default=.08)
    ap.add_argument("--ceiling-height", type=float, default=2.3, help="height above the local floor treated as ceiling structure")
    ap.add_argument("--wall-area", type=float, default=2.5)
    ap.add_argument("--wall-height", type=float, default=1.8)
    ap.add_argument("--voxel", type=float, default=.05)
    ap.add_argument("--min-extent", type=float, default=.15)
    ap.add_argument("--max-extent", type=float, default=6.)
    ap.add_argument("--min-faces", type=int, default=150)
    ap.add_argument("--yaw", type=float, default=0., help="only for the preview: rotate so the building is axis-aligned")
    a = ap.parse_args()
    a.out.mkdir(parents=True, exist_ok=True)

    p, col, f = load(a.twin)
    cent, normal, area = face_geometry(p, f)
    nz = normal[:, 2]
    local = local_floor(cent, nz, area, a.datum_z)
    h = cent[:, 2] - local
    # Floor, the slab below it, and everything above --ceiling-height (ceilings, beams, lamps) count as structure:
    # the objects of interest stand on the floor below head height.
    floor = (nz > .85) & (np.abs(h) < a.floor_band)
    ceiling = (h < -a.floor_band) | (h > a.ceiling_height)
    vertical = np.abs(nz) < .25
    wall = walls(cent, normal, area, vertical, a.wall_area, a.wall_height)
    structure = floor | ceiling | wall
    rest = np.flatnonzero(~structure)
    comp = voxel_components(cent[rest], a.voxel)

    labels = np.full(len(f), -1, np.int64)
    labels[structure] = -2
    objects = []
    order = np.argsort(comp, kind="stable")
    bounds = np.flatnonzero(np.diff(comp[order])) + 1
    for group in np.split(order, bounds):
        faces = rest[group]
        pts = cent[faces]
        lo, hi = pts.min(0), pts.max(0)
        ext = hi - lo
        if len(faces) < a.min_faces or ext.max() < a.min_extent or ext[:2].max() > a.max_extent:
            continue
        oid = len(objects)
        labels[faces] = oid
        objects.append({"id": oid, "faces": int(len(faces)), "area_m2": round(float(area[faces].sum()), 3),
                        "min": lo.round(3).tolist(), "max": hi.round(3).tolist(), "extent": ext.round(3).tolist(),
                        "centroid": pts.mean(0).round(3).tolist(), "height_above_floor": round(float(lo[2] - local[faces].min()), 3)})
    np.savez_compressed(a.out / "labels.npz", labels=labels)
    summary = {"faces": int(len(f)), "floor": int(floor.sum()), "ceiling": int(ceiling.sum()), "wall": int(wall.sum()),
               "remaining": int(len(rest)), "components": int(comp.max() + 1), "objects": len(objects),
               "object_faces": int((labels >= 0).sum()), "params": {k: (str(v) if isinstance(v, Path) else v) for k, v in vars(a).items()}}
    (a.out / "objects.json").write_text(json.dumps({"summary": summary, "objects": objects}, indent=1))
    print(json.dumps(summary, indent=1))
    preview(a.out, cent, labels, len(objects), a.yaw)


def preview(out, cent, labels, n, yaw):
    import matplotlib
    matplotlib.use("Agg")
    import matplotlib.pyplot as plt
    r = np.radians(yaw)
    u = -(cent[:, 0] * np.cos(r) + cent[:, 1] * np.sin(r))
    v = -(-cent[:, 0] * np.sin(r) + cent[:, 1] * np.cos(r))
    rng = np.random.default_rng(3)
    palette = rng.uniform(.15, .95, (max(n, 1), 3))
    fig, axs = plt.subplots(2, 1, figsize=(22, 15), gridspec_kw={"height_ratios": [3, 1]})
    s = labels == -2
    o = labels >= 0
    x = labels == -1
    axs[0].scatter(u[s], v[s], s=.05, c="#d8d8d8")
    axs[0].scatter(u[x], v[x], s=.05, c="#888888")
    axs[0].scatter(u[o], v[o], s=.25, c=palette[labels[o]])
    for oid in range(n):
        m = labels == oid
        axs[0].text(u[m].mean(), v[m].mean(), str(oid), fontsize=6)
    axs[0].set_aspect("equal"); axs[0].set_title(f"top view: {n} objects (colour), structure light grey, unassigned dark grey")
    axs[1].scatter(u[s], cent[s, 2], s=.05, c="#d8d8d8")
    axs[1].scatter(u[o], cent[o, 2], s=.25, c=palette[labels[o]])
    axs[1].set_aspect("equal"); axs[1].set_title("side view")
    fig.tight_layout(); fig.savefig(out / "objects_top.png", dpi=70)


if __name__ == "__main__":
    main()
