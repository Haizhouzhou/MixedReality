"""Crop a NavVis triangle PLY to an oriented box in the aligned (world) frame.

The box is given in a frame rotated by --yaw degrees about z, so a building
wing that is not axis-aligned can be cut tightly:
    u =  x cos(yaw) + y sin(yaw)
    v = -x sin(yaw) + y cos(yaw)
A triangle is kept when all three vertices lie inside u, v and z limits.
Vertices are written in the session's original XYZ, like entrance_hall.ply,
so twin_pipeline.py applies proc/alignment_global.txt as for any session mesh.

usage: python crop_mesh.py <session> <out.ply> --mesh proc/meshes/mesh_simplified.ply
           --yaw 52.75 --u 20,73 --v -38,-15 --z -0.5,4.5
"""
import argparse
import importlib.util
from pathlib import Path

import numpy as np

# Explicit sibling import also works under Python -I.
_spec = importlib.util.spec_from_file_location("twin_pipeline", Path(__file__).with_name("twin_pipeline.py"))
_pipeline = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(_pipeline)
FACE_DTYPE, read_alignment, read_ply_layout = _pipeline.FACE_DTYPE, _pipeline.read_alignment, _pipeline.read_ply_layout

BLOCK = 5_000_000


def inside(points, yaw, u, v, z):
    r = np.radians(yaw)
    pu = points[:, 0] * np.cos(r) + points[:, 1] * np.sin(r)
    pv = -points[:, 0] * np.sin(r) + points[:, 1] * np.cos(r)
    return (pu >= u[0]) & (pu <= u[1]) & (pv >= v[0]) & (pv <= v[1]) & (points[:, 2] >= z[0]) & (points[:, 2] <= z[1])


def crop(ply, alignment, out, yaw, u, v, z):
    offset, nv, nf, dtype = read_ply_layout(ply)
    rotation, translation = read_alignment(alignment)
    verts = np.memmap(ply, dtype=dtype, mode="r", offset=offset, shape=(nv,))
    keep = np.zeros(nv, bool)
    for s in range(0, nv, BLOCK):
        b = np.asarray(verts[s:s + BLOCK])
        p = np.stack([b["x"], b["y"], b["z"]], 1) @ rotation.T + translation
        keep[s:s + BLOCK] = inside(p, yaw, u, v, z)
    faces = np.memmap(ply, dtype=FACE_DTYPE, mode="r", offset=offset + nv * dtype.itemsize, shape=(nf,))
    kept = []
    for s in range(0, nf, BLOCK):
        f = np.asarray(faces[s:s + BLOCK])
        if (f["count"] != 3).any():
            raise ValueError("Expected triangles only")
        idx = f["indices"]
        kept.append(idx[keep[idx].all(1)])
    tri = np.concatenate(kept) if kept else np.zeros((0, 3), np.uint32)
    used = np.unique(tri)
    remap = np.full(nv, -1, np.int64)
    remap[used] = np.arange(len(used))
    out_v = np.asarray(verts[used])
    out_f = np.zeros(len(tri), FACE_DTYPE)
    out_f["count"] = 3
    out_f["indices"] = remap[tri].astype(np.uint32)
    props = "".join(f"property {'double' if dtype[n].kind == 'f' and dtype[n].itemsize == 8 else 'float' if dtype[n].kind == 'f' else 'uchar'} {n}\n" for n in dtype.names)
    header = (f"ply\nformat binary_little_endian 1.0\n"
              f"comment Cropped from NavVis mesh; original XYZ coordinates preserved\n"
              f"comment crop_mesh.py yaw={yaw:g} u={u[0]:g},{u[1]:g} v={v[0]:g},{v[1]:g} z={z[0]:g},{z[1]:g} (aligned frame)\n"
              f"element vertex {len(used)}\n{props}element face {len(tri)}\n"
              f"property list uchar uint vertex_indices\nend_header\n")
    out.parent.mkdir(parents=True, exist_ok=True)
    tmp = out.with_suffix(".tmp")
    with tmp.open("wb") as f:
        f.write(header.encode("ascii"))
        f.write(out_v.astype(dtype).tobytes())
        f.write(out_f.tobytes())
    tmp.replace(out)
    return len(used), len(tri)


def pair(text):
    a, b = map(float, text.split(","))
    if a >= b:
        raise argparse.ArgumentTypeError("expected min,max")
    return a, b


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("session", type=Path)
    ap.add_argument("out", type=Path)
    ap.add_argument("--mesh", default="proc/meshes/mesh.ply")
    ap.add_argument("--yaw", type=float, default=0.)
    ap.add_argument("--u", type=pair, required=True)
    ap.add_argument("--v", type=pair, required=True)
    ap.add_argument("--z", type=pair, required=True)
    a = ap.parse_args()
    nv, nf = crop(a.session / a.mesh, a.session / "proc/alignment_global.txt", a.out, a.yaw, a.u, a.v, a.z)
    print(f"{a.out}: {nv} vertices, {nf} triangles")


if __name__ == "__main__":
    main()
