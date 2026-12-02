"""Experimental: split a twin into objects with SAM 2.1 over many rendered views (tools/twin_render.py).

Stage "masks": SAM 2.1's automatic mask generator on every view; each mask becomes the set of twin triangles it covers
(exact, from the per-pixel triangle ids). Stage "merge": the twin is first cut into superpoints (patches of similar
normal and colour, --sp-k); a mask takes a superpoint when it covers most of what that view sees of it, so object edges
follow the geometry instead of each view's mask outline. Masks from different views that cover mostly the same
superpoints are the same object; each superpoint gets the object that most masks give it, then unlabelled hidden faces of
the same object are filled through shared vertices. Structure (floor, walls, ceiling from segment_twin.py) never
becomes an object. SAM runs on the workstation (Apple GPU via MPS), never on the headset.

usage: work/sam-py311/bin/python -I tools/segment_twin_sam.py masks <views dir> --checkpoint work/sam2/sam2.1_hiera_large.pt
       work/sam-py311/bin/python -I tools/segment_twin_sam.py merge <views dir> work/twin/CAB_G_HD <out dir> --structure <segment_twin.py out>/labels.npz
       work/sam-py311/bin/python -I tools/segment_twin_sam.py ship work/twin/CAB_G_HD <out dir>/labels_sam.npz

Stage "ship": the labels on each tile's LOD2 mesh (tiles/<id>/objects_lod2.bin), pushed with the tiles; the headset's
Select object then takes the pinched object from them and runs MobileSAM only where there is no label.
"""
import argparse
import json
import time
from pathlib import Path

import numpy as np


def masks(a):
    import torch
    from PIL import Image
    from sam2.automatic_mask_generator import SAM2AutomaticMaskGenerator
    from sam2.build_sam import build_sam2
    device = "mps" if torch.backends.mps.is_available() else "cpu"
    model = build_sam2("configs/sam2.1/sam2.1_hiera_l.yaml" if a.model == "large" else "configs/sam2.1/sam2.1_hiera_s.yaml",
                       str(a.checkpoint), device=device)
    generator = SAM2AutomaticMaskGenerator(model, points_per_side=a.points, points_per_batch=64, pred_iou_thresh=.8,
                                           stability_score_thresh=.9, min_mask_region_area=200)
    meta = json.loads((a.views / "views.json").read_text())
    views = meta["views"][:a.limit] if a.limit else meta["views"]
    for v in views:
        out = a.views / f"view{v['view']:04d}_masks.npz"
        if out.exists() or v["coverage"] < .3:
            continue
        started = time.time()
        image = np.asarray(Image.open(a.views / f"view{v['view']:04d}.png").convert("RGB"))
        tri = np.load(a.views / f"view{v['view']:04d}_tri.npy")
        with torch.inference_mode():
            found = generator.generate(image)
        ids, offsets, counts, scores, areas = [], [0], [], [], []
        for m in found:
            seg = m["segmentation"]
            if seg.mean() > a.max_fraction:
                continue
            t = tri[seg & (tri >= 0)]
            if len(t) < 50:
                continue
            u, c = np.unique(t, return_counts=True)
            ids.append(u); counts.append(c); offsets.append(offsets[-1] + len(u))
            scores.append(m["predicted_iou"]); areas.append(int(seg.sum()))
        np.savez_compressed(out, tris=np.concatenate(ids) if ids else np.zeros(0, np.int32),
                            pixels=np.concatenate(counts) if counts else np.zeros(0, np.int32),
                            offsets=np.array(offsets), scores=np.array(scores), areas=np.array(areas))
        print(f"view {v['view']}: {len(found)} masks, kept {len(scores)}, {time.time() - started:.1f} s", flush=True)


def weld(p, F, tol=.002):
    """Faces over vertices merged within `tol` m, so tiles (exported with their own vertices) connect at the seams."""
    _, inverse = np.unique(np.round(p / tol).astype(np.int64), axis=0, return_inverse=True)
    return inverse.reshape(-1)[F]


def edge_pairs(Fw):
    """Pairs of triangles sharing an edge (consecutive owners of each edge, so non-manifold edges still connect)."""
    e = np.concatenate([Fw[:, [0, 1]], Fw[:, [1, 2]], Fw[:, [2, 0]]]); e.sort(1)
    tri = np.tile(np.arange(len(Fw)), 3)
    key = e[:, 0] * (int(Fw.max()) + 1) + e[:, 1]
    o = np.argsort(key, kind="stable"); key, tri = key[o], tri[o]
    same = key[1:] == key[:-1]
    pairs = np.stack([tri[:-1][same], tri[1:][same]], 1)
    return pairs[pairs[:, 0] != pairs[:, 1]]


def superpoints(p, F, colors, area, k, colour_weight, min_area):
    """Felzenszwalb-Huttenlocher graph segmentation of the triangles (as ScanNet's mesh segmentator): edge weight is
    normal change (1 - cos) plus colour change; a region accepts an edge while the weight stays below its internal
    variation plus k / its area (m^2). Regions under `min_area` then join their most similar neighbour. Returns one
    superpoint id per triangle."""
    Fw = weld(p, F)
    n = np.cross(p[F[:, 1]] - p[F[:, 0]], p[F[:, 2]] - p[F[:, 0]])
    n /= np.maximum(np.linalg.norm(n, axis=1, keepdims=True), 1e-12)
    col = colors[F].mean(1) / 255.
    pairs = edge_pairs(Fw)
    w = 1 - np.abs(np.einsum("ij,ij->i", n[pairs[:, 0]], n[pairs[:, 1]])) + colour_weight * np.linalg.norm(col[pairs[:, 0]] - col[pairs[:, 1]], axis=1)
    o = np.argsort(w, kind="stable"); pairs, w = pairs[o].tolist(), w[o].tolist()
    parent = list(range(len(F))); size = area.tolist(); internal = [0.] * len(F)
    def find(i):
        while parent[i] != i:
            parent[i] = parent[parent[i]]; i = parent[i]
        return i
    for (x, y), weight in zip(pairs, w):
        rx, ry = find(x), find(y)
        if rx != ry and weight <= min(internal[rx] + k / max(size[rx], 1e-9), internal[ry] + k / max(size[ry], 1e-9)):
            parent[ry] = rx; size[rx] += size[ry]; internal[rx] = weight
    for x, y in pairs:  # in order of similarity
        rx, ry = find(x), find(y)
        if rx != ry and (size[rx] < min_area or size[ry] < min_area):
            parent[ry] = rx; size[rx] += size[ry]
    roots = np.array([find(i) for i in range(len(F))])
    return np.unique(roots, return_inverse=True)[1].reshape(-1), Fw


def merge(a):
    import importlib.util
    spec = importlib.util.spec_from_file_location("twin_render", Path(__file__).with_name("twin_render.py"))
    render = importlib.util.module_from_spec(spec); spec.loader.exec_module(render)
    mesh = render.load(a.twin, 0)
    p, F = mesh["positions"], mesh["faces"]
    n_tri = len(F)
    area = np.linalg.norm(np.cross(p[F[:, 1]] - p[F[:, 0]], p[F[:, 2]] - p[F[:, 0]]), axis=1) / 2
    structure = np.load(a.structure)["labels"] == -2 if a.structure else np.zeros(n_tri, bool)
    if len(structure) != n_tri:
        raise SystemExit("structure labels do not match the mesh")
    a.out.mkdir(parents=True, exist_ok=True)
    # 0. Units the masks vote on: superpoints (geometrically coherent patches), or single triangles with --sp-k 0.
    if a.sp_k > 0:
        started = time.time()
        unit, Fw = superpoints(p, F, mesh["colors"], area, a.sp_k, a.sp_colour, a.sp_min_area)
        np.savez_compressed(a.out / "superpoints.npz", superpoints=unit)
        print(f"{unit.max() + 1:,} superpoints in {time.time() - started:.0f} s", flush=True)
        if a.sp_preview:
            preview(a, mesh, unit, int(unit.max()) + 1, "superpoints", "Superpoints")
    else:
        unit, Fw = np.arange(n_tri), weld(p, F)
    n_unit = int(unit.max()) + 1
    unit_area = np.bincount(unit, area, n_unit)
    # A superpoint is structure when mostly floor/wall/ceiling, or when larger than any object surface (the floor of a
    # hall is one superpoint whose structure labels, from segment_twin.py, covered only 41%; it became a 300 m^2 object).
    unit_structure = (np.bincount(unit, area * structure, n_unit) > .5 * unit_area) | (unit_area > a.max_unit_area)
    # 1. Masks as sets of non-structure units: a unit belongs to a mask when the mask covers most of what that view sees of it.
    sets, views_of = [], []
    for f in sorted(a.views.glob("view*_masks.npz")):
        d = np.load(f); off = d["offsets"]
        if len(off) < 2:
            continue
        seen = np.load(str(f).replace("_masks.npz", "_tri.npy")).ravel()
        visible = np.bincount(unit[seen[seen >= 0]], minlength=n_unit)
        for k in range(len(off) - 1):
            t, px = d["tris"][off[k]:off[k + 1]], d["pixels"][off[k]:off[k + 1]]
            u, inverse = np.unique(unit[t], return_inverse=True)
            covered = np.bincount(inverse, px) / np.maximum(visible[u], 1)
            members = u[(covered >= a.sp_cover) & ~unit_structure[u]]
            if unit_area[members].sum() < a.min_area or px[~unit_structure[unit[t]]].sum() < .5 * px.sum():
                continue  # tiny, or mostly floor/wall/ceiling
            sets.append(members); views_of.append(f.name[:8])
    print(f"{len(sets)} object-like masks from {len(set(views_of))} views", flush=True)
    # 2. Same object across views: area IoU over units above a.iou (union-find).
    parent = list(range(len(sets)))
    def find(i):
        while parent[i] != i:
            parent[i] = parent[parent[i]]; i = parent[i]
        return i
    owners = {}
    for i, s in enumerate(sets):
        for t in s:
            owners.setdefault(int(t), []).append(i)
    sa = np.array([unit_area[s].sum() for s in sets])
    pairs = set()
    for lst in owners.values():
        for x in range(len(lst)):
            for y in range(x + 1, len(lst)):
                pairs.add((lst[x], lst[y]))
    for (i, j) in pairs:
        inter = unit_area[np.intersect1d(sets[i], sets[j], assume_unique=True)].sum()
        if inter / (sa[i] + sa[j] - inter) > a.iou:
            parent[find(i)] = find(j)
    groups = {}
    for i in range(len(sets)):
        groups.setdefault(find(i), []).append(i)
    objects = []
    for members in groups.values():
        support = len({views_of[i] for i in members})
        if support < a.min_views:
            continue
        votes = np.bincount(np.concatenate([sets[i] for i in members]), minlength=n_unit)
        units = np.flatnonzero(votes >= max(1, len(members) // 3))
        if len(units) == 0:
            continue
        span = np.ptp(p[F[np.isin(unit, units)]].reshape(-1, 3)[:, :2], axis=0).max()
        if span > a.max_span:
            continue  # several objects (or a room) fused through shared masks
        objects.append({"units": units, "support": support, "area": float(unit_area[units].sum())})
    # 3. Whole before part: larger objects claim units first; a group already mostly claimed was a part of one.
    objects.sort(key=lambda o: -o["area"])
    unit_label = np.where(unit_structure, -2, -1).astype(np.int64)
    kept = []
    for o in objects:
        free = unit_label[o["units"]] == -1
        if unit_area[o["units"][free]].sum() < .4 * o["area"] or o["area"] < a.min_area:
            continue
        oid = len(kept); unit_label[o["units"][free]] = oid; kept.append(o)
    labels = unit_label[unit]
    for o in kept:
        o["tris"] = np.flatnonzero(np.isin(unit, o["units"]))
    # 4. Hidden faces: grow each object through shared vertices into unlabelled non-structure triangles near it.
    from collections import deque
    vert_tris = {}
    for t, f3 in enumerate(Fw):
        for v in f3:
            vert_tris.setdefault(int(v), []).append(t)
    centroid = p[F].mean(1)
    for oid, o in enumerate(kept):
        lo, hi = centroid[o["tris"]].min(0) - .05, centroid[o["tris"]].max(0) + .05
        queue = deque(np.flatnonzero(labels == oid))
        while queue:
            t = queue.popleft()
            for v in Fw[t]:
                for nb in vert_tris[int(v)]:
                    if labels[nb] == -1 and np.all(centroid[nb] >= lo) and np.all(centroid[nb] <= hi):
                        labels[nb] = oid; queue.append(nb)
    np.savez_compressed(a.out / "labels_sam.npz", labels=labels)
    summary = []
    for oid, o in enumerate(kept):
        t = np.flatnonzero(labels == oid); c = centroid[t]
        summary.append({"id": oid, "triangles": int(len(t)), "views": o["support"], "min": c.min(0).round(3).tolist(),
                        "max": c.max(0).round(3).tolist(), "extent": (c.max(0) - c.min(0)).round(3).tolist()})
    (a.out / "objects_sam.json").write_text(json.dumps({"objects": summary, "masks": len(sets)}, indent=1))
    print(f"{len(kept)} objects, {int((labels >= 0).sum()):,} object triangles", flush=True)
    preview(a, mesh, labels, len(kept))


def preview(a, mesh, labels, n, name="objects_sam", title="SAM 2.1 objects"):
    """Top view plus a few rendered views tinted by object (or superpoint)."""
    import matplotlib
    matplotlib.use("Agg")
    import matplotlib.pyplot as plt
    from PIL import Image
    p, F = mesh["positions"], mesh["faces"]; c = p[F].mean(1)
    r = np.radians(a.yaw); u = -(c[:, 0] * np.cos(r) + c[:, 1] * np.sin(r)); v = -(-c[:, 0] * np.sin(r) + c[:, 1] * np.cos(r))
    palette = np.random.default_rng(5).uniform(.15, .95, (max(n, 1), 3))
    fig, ax = plt.subplots(figsize=(22, 10))
    s, o = labels == -2, labels >= 0
    ax.scatter(u[s], v[s], s=.05, c="#dddddd"); ax.scatter(u[labels == -1], v[labels == -1], s=.05, c="#999999")
    ax.scatter(u[o], v[o], s=.3, c=palette[labels[o]])
    for k in range(n if n <= 500 else 0):
        m = labels == k
        ax.text(u[m].mean(), v[m].mean(), str(k), fontsize=7)
    ax.set_aspect("equal"); ax.set_title(f"{title}: {n}"); fig.tight_layout(); fig.savefig(a.out / f"{name}_top.png", dpi=70)
    tiles = []
    for f in sorted(a.views.glob("view*_tri.npy"))[::max(1, len(list(a.views.glob('view*_tri.npy'))) // 8)][:8]:
        tri = np.load(f); img = np.asarray(Image.open(str(f).replace("_tri.npy", ".png")).convert("RGB")).astype(np.float32)
        lab = np.where(tri >= 0, labels[np.maximum(tri, 0)], -1)
        m = lab >= 0
        img[m] = img[m] * .45 + palette[lab[m]] * 255 * .55
        tiles.append(Image.fromarray(img.astype(np.uint8)).resize((384, 384)))
    sheet = Image.new("RGB", (384 * 4, 384 * 2), (255, 255, 255))
    for i, t in enumerate(tiles):
        sheet.paste(t, ((i % 4) * 384, (i // 4) * 384))
    sheet.save(a.out / f"{name}_views.jpg")


OBJECTS_MAGIC = b"TWOB"
OBJECTS_FILE = "objects_lod2.bin"


def ship(a):
    """Carries the LOD0 object labels to every tile's LOD2 mesh, the one the headset raycasts and selects in, as
    tiles/<id>/objects_lod2.bin next to lod2.glb: "TWOB", u32 version 1, u32 triangle count, then one i32 object id per
    LOD2 triangle in glb order (-1 = no object). Each LOD2 triangle samples its centroid and six interior points; each
    sample takes the label of the nearest LOD0 triangle centroid (any tile, within --max-distance); the triangle gets
    the object only when a majority of its samples agree, so a big decimated wall triangle touching a chair stays -1."""
    from scipy.spatial import cKDTree
    labels = np.load(a.labels)["labels"]
    names, centres, offset = [], [], 0
    for f in sorted((a.twin / "simplified").glob("*/lod0.npz")):
        d = np.load(f); p = d["positions"].astype(np.float64); F = d["faces"].astype(np.int64)
        names.append(f.parent.name); centres.append(p[F].mean(1)); offset += len(F)
    if offset != len(labels):
        raise SystemExit(f"labels ({len(labels):,}) do not match the twin's LOD0 triangles ({offset:,}): rerun merge on this twin")
    tree = cKDTree(np.concatenate(centres))
    weights = np.array([[1 / 3, 1 / 3, 1 / 3], [.6, .2, .2], [.2, .6, .2], [.2, .2, .6], [.45, .45, .1], [.1, .45, .45], [.45, .1, .45]])
    need = (len(weights) + 1) // 2
    shipped, present = 0, set()
    for name in names:
        d = np.load(a.twin / "simplified" / name / "lod2.npz"); p = d["positions"].astype(np.float64); F = d["faces"].astype(np.int64)
        samples = np.einsum("sk,tkd->tsd", weights, p[F])  # triangles x samples x 3
        dist, idx = tree.query(samples.reshape(-1, 3), distance_upper_bound=a.max_distance)
        found = np.isfinite(dist)
        lab = np.full(len(idx), -1, np.int64); lab[found] = labels[idx[found]]
        lab = np.where(lab >= 0, lab, -1).reshape(len(F), len(weights))
        out = np.full(len(F), -1, np.int32)
        for t in np.flatnonzero((lab >= 0).sum(1) >= need):
            ids, counts = np.unique(lab[t][lab[t] >= 0], return_counts=True)
            if counts.max() >= need:
                out[t] = ids[counts.argmax()]
        dest = a.twin / "tiles" / name / OBJECTS_FILE
        if not dest.parent.is_dir():
            raise SystemExit(f"No exported tile folder {dest.parent}: run the pipeline export first")
        tmp = dest.with_suffix(".tmp")
        tmp.write_bytes(OBJECTS_MAGIC + np.array([1, len(F)], "<u4").tobytes() + out.astype("<i4").tobytes())
        tmp.replace(dest)
        shipped += int((out >= 0).sum()); present.update(np.unique(out[out >= 0]).tolist())
    total = int(labels.max()) + 1 if (labels >= 0).any() else 0
    print(f"{len(names)} tiles, {shipped:,} LOD2 object triangles, {len(present)} of {total} objects reach LOD2", flush=True)


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    sub = ap.add_subparsers(dest="stage", required=True)
    m = sub.add_parser("masks")
    m.add_argument("views", type=Path)
    m.add_argument("--checkpoint", type=Path, required=True)
    m.add_argument("--points", type=int, default=24, help="prompt grid per side")
    m.add_argument("--max-fraction", type=float, default=.25, help="masks larger than this share of the image are background")
    m.add_argument("--limit", type=int, default=0)
    m.add_argument("--model", default="large", choices=["large", "small"])
    g = sub.add_parser("merge")
    g.add_argument("views", type=Path)
    g.add_argument("twin", type=Path)
    g.add_argument("out", type=Path)
    g.add_argument("--structure", type=Path, help="labels.npz from segment_twin.py (-2 = floor, wall, ceiling)")
    g.add_argument("--iou", type=float, default=.5)
    g.add_argument("--min-views", type=int, default=2)
    g.add_argument("--min-area", type=float, default=.03, help="m^2")
    g.add_argument("--yaw", type=float, default=0.)
    g.add_argument("--sp-k", type=float, default=.02, help="superpoint scale (larger = bigger patches); 0 votes on single triangles")
    g.add_argument("--sp-colour", type=float, default=.3, help="weight of colour change against normal change")
    g.add_argument("--sp-min-area", type=float, default=.003, help="m^2; smaller superpoints join a neighbour")
    g.add_argument("--max-unit-area", type=float, default=15., help="m^2; larger superpoints are structure")
    g.add_argument("--max-span", type=float, default=10., help="m; objects with a longer horizontal extent are dropped")
    g.add_argument("--sp-preview", action="store_true", help="also write superpoints_top.png and superpoints_views.jpg")
    g.add_argument("--sp-cover", type=float, default=.5, help="share of a superpoint's visible pixels a mask must cover")
    s = sub.add_parser("ship", help="write each tile's objects_lod2.bin for the headset's Select object")
    s.add_argument("twin", type=Path)
    s.add_argument("labels", type=Path, help="labels_sam.npz from merge")
    s.add_argument("--max-distance", type=float, default=.08, help="m from a LOD2 sample to the nearest LOD0 triangle")
    a = ap.parse_args()
    {"masks": masks, "merge": merge, "ship": ship}[a.stage](a)


if __name__ == "__main__":
    main()
