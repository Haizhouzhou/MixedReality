"""Experimental: split a twin into objects with SAM 2.1 over many rendered views (tools/twin_render.py).

Stage "masks": SAM 2.1's automatic mask generator on every view; each mask becomes the set of twin triangles it covers
(exact, from the per-pixel triangle ids). Stage "merge": masks from different views that cover mostly the same
triangles are the same object; each triangle gets the object that most masks give it, then unlabelled hidden faces of
the same object are filled through shared vertices. Structure (floor, walls, ceiling from segment_twin.py) never
becomes an object. Runs on the workstation (Apple GPU via MPS), never on the headset.

usage: work/sam-py311/bin/python -I tools/segment_twin_sam.py masks <views dir> --checkpoint work/sam2/sam2.1_hiera_large.pt
       work/sam-py311/bin/python -I tools/segment_twin_sam.py merge <views dir> work/twin/CAB_G_HD <out dir>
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
    # 1. Masks as sets of non-structure triangles.
    sets, views_of = [], []
    for f in sorted(a.views.glob("view*_masks.npz")):
        d = np.load(f); off = d["offsets"]
        for k in range(len(off) - 1):
            t = d["tris"][off[k]:off[k + 1]]
            keep = ~structure[t]
            if area[t[keep]].sum() < a.min_area or area[t[keep]].sum() < .5 * area[t].sum():
                continue  # tiny, or mostly floor/wall/ceiling
            sets.append(np.sort(t[keep])); views_of.append(f.name[:8])
    print(f"{len(sets)} object-like masks from {len(set(views_of))} views", flush=True)
    # 2. Same object across views: area IoU over triangles above a.iou (union-find).
    parent = list(range(len(sets)))
    def find(i):
        while parent[i] != i:
            parent[i] = parent[parent[i]]; i = parent[i]
        return i
    owners = {}
    for i, s in enumerate(sets):
        for t in s:
            owners.setdefault(int(t), []).append(i)
    sa = np.array([area[s].sum() for s in sets])
    pairs = {}
    for lst in owners.values():
        if len(lst) > 1:
            for x in range(len(lst)):
                for y in range(x + 1, len(lst)):
                    pairs[(lst[x], lst[y])] = 0
    for (i, j) in pairs:
        inter = area[np.intersect1d(sets[i], sets[j], assume_unique=True)].sum()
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
        votes = np.bincount(np.concatenate([sets[i] for i in members]), minlength=n_tri)
        tris = np.flatnonzero(votes >= max(1, len(members) // 3))
        objects.append({"tris": tris, "support": support, "area": float(area[tris].sum())})
    # 3. Whole before part: larger objects claim triangles first; a group already mostly claimed was a part of one.
    objects.sort(key=lambda o: -o["area"])
    labels = np.where(structure, -2, -1).astype(np.int64)
    kept = []
    for o in objects:
        free = labels[o["tris"]] == -1
        if area[o["tris"][free]].sum() < .4 * o["area"] or o["area"] < a.min_area:
            continue
        oid = len(kept); labels[o["tris"][free]] = oid; kept.append(o)
    # 4. Hidden faces: grow each object through shared vertices into unlabelled non-structure triangles near it.
    from collections import deque
    vert_tris = {}
    for t, f3 in enumerate(F):
        for v in f3:
            vert_tris.setdefault(int(v), []).append(t)
    centroid = p[F].mean(1)
    for oid, o in enumerate(kept):
        lo, hi = centroid[o["tris"]].min(0) - .05, centroid[o["tris"]].max(0) + .05
        queue = deque(np.flatnonzero(labels == oid))
        while queue:
            t = queue.popleft()
            for v in F[t]:
                for nb in vert_tris[int(v)]:
                    if labels[nb] == -1 and np.all(centroid[nb] >= lo) and np.all(centroid[nb] <= hi):
                        labels[nb] = oid; queue.append(nb)
    a.out.mkdir(parents=True, exist_ok=True)
    np.savez_compressed(a.out / "labels_sam.npz", labels=labels)
    summary = []
    for oid, o in enumerate(kept):
        t = np.flatnonzero(labels == oid); c = centroid[t]
        summary.append({"id": oid, "triangles": int(len(t)), "views": o["support"], "min": c.min(0).round(3).tolist(),
                        "max": c.max(0).round(3).tolist(), "extent": (c.max(0) - c.min(0)).round(3).tolist()})
    (a.out / "objects_sam.json").write_text(json.dumps({"objects": summary, "masks": len(sets)}, indent=1))
    print(f"{len(kept)} objects, {int((labels >= 0).sum()):,} object triangles", flush=True)
    preview(a, mesh, labels, len(kept))


def preview(a, mesh, labels, n):
    """Top view plus a few rendered views tinted by object."""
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
    for k in range(n):
        m = labels == k
        ax.text(u[m].mean(), v[m].mean(), str(k), fontsize=7)
    ax.set_aspect("equal"); ax.set_title(f"SAM 2.1 objects: {n}"); fig.tight_layout(); fig.savefig(a.out / "objects_sam_top.png", dpi=70)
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
    sheet.save(a.out / "objects_sam_views.jpg")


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
    a = ap.parse_args()
    if a.stage == "masks":
        masks(a)
    else:
        merge(a)


if __name__ == "__main__":
    main()
