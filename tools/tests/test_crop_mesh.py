"""Oriented-box crop keeps whole triangles inside the box and the original XYZ."""
import importlib.util
from pathlib import Path
import tempfile
import unittest

import numpy as np

ROOT = Path(__file__).resolve().parents[1]
spec = importlib.util.spec_from_file_location("crop_mesh", ROOT / "crop_mesh.py")
crop_mesh = importlib.util.module_from_spec(spec)
spec.loader.exec_module(crop_mesh)

VERTEX = np.dtype([("x", "<f8"), ("y", "<f8"), ("z", "<f8"), ("red", "u1"), ("green", "u1"), ("blue", "u1")])


def write_ply(path, points, faces):
    v = np.zeros(len(points), VERTEX)
    v["x"], v["y"], v["z"] = points.T
    v["red"] = np.arange(len(points))
    f = np.zeros(len(faces), crop_mesh.FACE_DTYPE)
    f["count"], f["indices"] = 3, faces
    header = ("ply\nformat binary_little_endian 1.0\n"
              f"element vertex {len(points)}\nproperty double x\nproperty double y\nproperty double z\n"
              "property uchar red\nproperty uchar green\nproperty uchar blue\n"
              f"element face {len(faces)}\nproperty list uchar uint vertex_indices\nend_header\n")
    path.write_bytes(header.encode() + v.tobytes() + f.tobytes())


class CropTests(unittest.TestCase):
    def test_rotated_box_with_translated_alignment(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            # Alignment: identity rotation, +10 m in x. A box rotated 90 deg maps u=y, v=-x.
            alignment = root / "alignment_global.txt"
            alignment.write_text("pose_graph_optimized, ref, 1, 0, 0, 0, 10, 0, 0\n")
            points = np.array([
                [-10.0, 1.0, 0.0], [-9.5, 1.0, 0.0], [-10.0, 1.5, 0.0],  # world x 0..0.5, y 1..1.5: inside
                [-9.0, 1.0, 0.0], [-10.0, 5.0, 0.0],                     # outside in v / u
            ])
            faces = np.array([[0, 1, 2], [0, 1, 3], [0, 2, 4]], np.uint32)
            ply, out = root / "in.ply", root / "out.ply"
            write_ply(ply, points, faces)
            nv, nf = crop_mesh.crop(ply, alignment, out, 90, (0, 2), (-0.8, 0.1), (-1, 1))
            self.assertEqual((nv, nf), (3, 1))
            offset, n, m, dtype = crop_mesh.read_ply_layout(out)
            v = np.frombuffer(out.read_bytes(), dtype, n, offset)
            np.testing.assert_allclose(np.stack([v["x"], v["y"], v["z"]], 1), points[:3])
            self.assertEqual(list(v["red"]), [0, 1, 2])
            f = np.frombuffer(out.read_bytes(), crop_mesh.FACE_DTYPE, m, offset + n * dtype.itemsize)
            self.assertEqual(f["indices"].tolist(), [[0, 1, 2]])


if __name__ == "__main__":
    unittest.main()
