"""Offline twin views for SAM: colour images plus, per pixel, the exact twin triangle it shows.

A small numpy rasteriser (perspective, z-buffer, flat per-triangle colour with light shading) over one LOD of every
tile, so masks found in 2D map back to 3D triangles without any reprojection error. Cameras stand at eye height
in open floor space and look around. Used by tools/segment_twin_sam.py; it never runs on the headset.

usage: python -I tools/twin_render.py work/twin/CAB_G_HD <out dir> [--lod 0] [--spacing 2.5] [--yaws 8]
"""
import argparse
import glob
import json
from pathlib import Path

import numpy as np


def load(twin, lod=0):
    """Concatenated mesh in twin coordinates (z up) and, per triangle, its tile name and index within that tile."""
    pos, col, fac, tile_of, local, names, off = [], [], [], [], [], [], 0
    for t, f in enumerate(sorted(glob.glob(str(Path(twin) / "simplified" / "*" / f"lod{lod}.npz")))):
        d = np.load(f)
        names.append(Path(f).parent.name)
        pos.append(d["positions"].astype(np.float64)); col.append(d["colors"][:, :3].astype(np.float32))
        faces = d["faces"].astype(np.int64)
        fac.append(faces + off); tile_of.append(np.full(len(faces), t, np.int32)); local.append(np.arange(len(faces), dtype=np.int32))
        off += len(d["positions"])
    mesh = {"positions": np.concatenate(pos), "colors": np.concatenate(col), "faces": np.concatenate(fac),
            "tile": np.concatenate(tile_of), "local": np.concatenate(local), "tiles": names}
    mesh["draw_positions"], mesh["draw_colors"], mesh["draw_faces"], mesh["orig"] = subdivide(mesh["positions"], mesh["colors"], mesh["faces"])
    return mesh


def subdivide(p, c, f, max_edge=.3):
    """Splits long triangles (decimated floors) so that near-plane culling drops only a small piece. `orig` maps every
    drawn triangle back to the mesh triangle it came from."""
    P, C, f = np.asarray(p), np.asarray(c), f.copy()
    orig = np.arange(len(f))
    for _ in range(8):
        e = np.stack([np.linalg.norm(P[f[:, 1]] - P[f[:, 0]], axis=1), np.linalg.norm(P[f[:, 2]] - P[f[:, 1]], axis=1),
                      np.linalg.norm(P[f[:, 0]] - P[f[:, 2]], axis=1)], 1)
        big = e.max(1) > max_edge
        if not big.any():
            break
        b = f[big]; n = len(b); base = len(P)
        mids = np.concatenate([(P[b[:, 0]] + P[b[:, 1]]) / 2, (P[b[:, 1]] + P[b[:, 2]]) / 2, (P[b[:, 2]] + P[b[:, 0]]) / 2])
        midc = np.concatenate([(C[b[:, 0]] + C[b[:, 1]]) / 2, (C[b[:, 1]] + C[b[:, 2]]) / 2, (C[b[:, 2]] + C[b[:, 0]]) / 2])
        P = np.concatenate([P, mids]); C = np.concatenate([C, midc])
        m01, m12, m20 = base + np.arange(n), base + n + np.arange(n), base + 2 * n + np.arange(n)
        new = np.concatenate([np.stack([b[:, 0], m01, m20], 1), np.stack([m01, b[:, 1], m12], 1),
                              np.stack([m20, m12, b[:, 2]], 1), np.stack([m01, m12, m20], 1)])
        o = orig[big]
        f = np.concatenate([f[~big], new]); orig = np.concatenate([orig[~big], np.tile(o, 4)])
    return P, C, f, orig


def camera(eye, yaw_deg, pitch_deg, fov_deg, size):
    yaw, pitch = np.radians(yaw_deg), np.radians(pitch_deg)
    forward = np.array([np.cos(yaw) * np.cos(pitch), np.sin(yaw) * np.cos(pitch), np.sin(pitch)])
    right = np.cross(forward, [0, 0, 1.]); right /= np.linalg.norm(right)
    up = np.cross(right, forward)
    return {"eye": np.asarray(eye, float), "R": np.stack([right, up, forward]), "f": size / 2 / np.tan(np.radians(fov_deg) / 2),
            "size": size, "yaw": float(yaw_deg), "pitch": float(pitch_deg), "fov": float(fov_deg)}


def rasterize(mesh, cam, near=.15, batch=6_000_000):
    """Returns (triangle id per pixel, -1 for background; depth per pixel)."""
    W = H = cam["size"]
    v = (mesh["draw_positions"] - cam["eye"]) @ cam["R"].T
    z = v[:, 2]
    px = v[:, 0] / np.maximum(z, 1e-6) * cam["f"] + W / 2
    py = -v[:, 1] / np.maximum(z, 1e-6) * cam["f"] + H / 2
    F = mesh["draw_faces"]
    zf = z[F]
    keep = zf.min(1) > near
    X, Y = px[F], py[F]
    keep &= (X.max(1) >= 0) & (X.min(1) < W) & (Y.max(1) >= 0) & (Y.min(1) < H)
    ids = np.flatnonzero(keep)
    X, Y, Z = X[ids], Y[ids], zf[ids]
    x0 = np.clip(np.floor(X.min(1)), 0, W - 1).astype(np.int64); x1 = np.clip(np.ceil(X.max(1)), 0, W - 1).astype(np.int64)
    y0 = np.clip(np.floor(Y.min(1)), 0, H - 1).astype(np.int64); y1 = np.clip(np.ceil(Y.max(1)), 0, H - 1).astype(np.int64)
    area = (X[:, 1] - X[:, 0]) * (Y[:, 2] - Y[:, 0]) - (X[:, 2] - X[:, 0]) * (Y[:, 1] - Y[:, 0])
    ok = np.abs(area) > 1e-9
    ids, X, Y, Z, x0, x1, y0, y1, area = ids[ok], X[ok], Y[ok], Z[ok], x0[ok], x1[ok], y0[ok], y1[ok], area[ok]
    bw, bh = x1 - x0 + 1, y1 - y0 + 1
    counts = bw * bh
    zbuf = np.full(W * H, np.inf); tbuf = np.full(W * H, -1, np.int64)
    order = np.argsort(counts)
    cum = np.cumsum(counts[order])
    start = 0
    while start < len(order):
        end = max(start + 1, np.searchsorted(cum, cum[start] - counts[order[start]] + batch, side="right"))
        sel = order[start:end]; start = end
        c = counts[sel]; total = int(c.sum())
        t = np.repeat(np.arange(len(sel)), c)
        localpix = np.arange(total) - np.repeat(np.cumsum(c) - c, c)
        qx = x0[sel][t] + localpix % bw[sel][t]; qy = y0[sel][t] + localpix // bw[sel][t]
        sx, sy = qx + .5, qy + .5
        Xs, Ys = X[sel][t], Y[sel][t]
        e0 = (Xs[:, 1] - sx) * (Ys[:, 2] - sy) - (Xs[:, 2] - sx) * (Ys[:, 1] - sy)
        e1 = (Xs[:, 2] - sx) * (Ys[:, 0] - sy) - (Xs[:, 0] - sx) * (Ys[:, 2] - sy)
        a = area[sel][t]
        w0, w1 = e0 / a, e1 / a; w2 = 1 - w0 - w1
        inside = (w0 >= -1e-6) & (w1 >= -1e-6) & (w2 >= -1e-6)
        if not inside.any():
            continue
        Zs = Z[sel][t]
        depth = 1 / (w0 / Zs[:, 0] + w1 / Zs[:, 1] + w2 / Zs[:, 2])
        p = (qy * W + qx)[inside]; d = depth[inside]; tri = ids[sel][t][inside]
        o = np.lexsort((d, p)); p, d, tri = p[o], d[o], tri[o]
        first = np.ones(len(p), bool); first[1:] = p[1:] != p[:-1]
        p, d, tri = p[first], d[first], tri[first]
        better = d < zbuf[p]
        zbuf[p[better]] = d[better]; tbuf[p[better]] = tri[better]
    return tbuf.reshape(H, W), zbuf.reshape(H, W)


def colour(mesh, tbuf):
    """Flat per-triangle scan colour with a little directional shading, background in the app's paper colour."""
    F = mesh["draw_faces"]
    rgb = np.full(tbuf.shape + (3,), [242, 241, 236], np.float32)
    m = tbuf >= 0
    tri = tbuf[m]
    p = mesh["draw_positions"]
    n = np.cross(p[F[tri, 1]] - p[F[tri, 0]], p[F[tri, 2]] - p[F[tri, 0]])
    n /= np.maximum(np.linalg.norm(n, axis=1, keepdims=True), 1e-12)
    shade = .78 + .22 * np.abs(n @ np.array([-.35, .48, .8]) / np.linalg.norm([-.35, .48, .8]))
    rgb[m] = mesh["draw_colors"][F[tri]].mean(1) * shade[:, None]
    return np.clip(rgb, 0, 255).astype(np.uint8)


def viewpoints(mesh, spacing, eye_height=1.5, clearance=.6, datum=0.):
    """Eye positions on a grid over the walkable floor, at least `clearance` from any geometry."""
    from scipy.spatial import cKDTree
    p, F = mesh["positions"], mesh["faces"]
    c = p[F].mean(1)
    n = np.cross(p[F[:, 1]] - p[F[:, 0]], p[F[:, 2]] - p[F[:, 0]])
    nz = n[:, 2] / np.maximum(np.linalg.norm(n, axis=1), 1e-12)
    floor = c[(nz > .9) & (np.abs(c[:, 2] - datum) < .15)]
    lo, hi = floor[:, :2].min(0), floor[:, :2].max(0)
    gx, gy = np.meshgrid(np.arange(lo[0], hi[0], spacing), np.arange(lo[1], hi[1], spacing))
    grid = np.stack([gx.ravel(), gy.ravel()], 1)
    near_floor = cKDTree(floor[:, :2]).query(grid)[0] < spacing * .3
    grid = grid[near_floor]
    eyes = np.column_stack([grid, np.full(len(grid), datum + eye_height)])
    tree = cKDTree(p)
    free = tree.query(eyes)[0] > clearance
    # Must stand under a ceiling, i.e. indoors: some geometry above within 4 m.
    above = np.array([len(tree.query_ball_point(e + [0, 0, 1.5], 1.2)) > 0 for e in eyes]) if len(eyes) else np.zeros(0, bool)
    return eyes[free & above]


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("twin", type=Path)
    ap.add_argument("out", type=Path)
    ap.add_argument("--lod", type=int, default=0)
    ap.add_argument("--spacing", type=float, default=2.5)
    ap.add_argument("--yaws", type=int, default=8)
    ap.add_argument("--pitch", type=float, default=-20)
    ap.add_argument("--fov", type=float, default=80)
    ap.add_argument("--size", type=int, default=1024)
    ap.add_argument("--limit", type=int, default=0, help="render only the first N views (pilot)")
    a = ap.parse_args()
    from PIL import Image
    mesh = load(a.twin, a.lod)
    eyes = viewpoints(mesh, a.spacing)
    a.out.mkdir(parents=True, exist_ok=True)
    views = []
    for i, eye in enumerate(eyes):
        for k in range(a.yaws):
            views.append(camera(eye, 360 * k / a.yaws, a.pitch, a.fov, a.size))
    if a.limit:
        views = views[:a.limit]
    print(f"{len(mesh['faces']):,} triangles, {len(eyes)} eye positions, {len(views)} views")
    meta = []
    for i, cam in enumerate(views):
        tbuf, _ = rasterize(mesh, cam)
        Image.fromarray(colour(mesh, tbuf)).save(a.out / f"view{i:04d}.png")
        # Saved ids are mesh triangles (not the subdivided drawing triangles).
        np.save(a.out / f"view{i:04d}_tri.npy", np.where(tbuf >= 0, mesh["orig"][np.maximum(tbuf, 0)], -1).astype(np.int32))
        meta.append({"view": i, "eye": cam["eye"].round(3).tolist(), "yaw": cam["yaw"], "pitch": cam["pitch"], "fov": cam["fov"],
                     "coverage": round(float((tbuf >= 0).mean()), 3)})
        print(f"view {i}: coverage {meta[-1]['coverage']}", flush=True)
    (a.out / "views.json").write_text(json.dumps({"twin": str(a.twin), "lod": a.lod, "tiles": mesh["tiles"], "views": meta}, indent=1))


if __name__ == "__main__":
    main()
