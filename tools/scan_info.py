"""Summarise a scan recording (.tirec): duration, head path, scene-mesh chunk updates, alignment changes and events.

usage: python -I tools/scan_info.py work/scans/<file>.tirec [--path out.csv]

--path writes the head positions (time, x, y, z in the headset's world space, Y up) as CSV.
The format is described in TwinInspector/Assets/_TwinInspector/Scripts/Compare/ScanRecording.cs.
"""
import argparse
import json
import math
import struct
import zlib
from collections import Counter
from pathlib import Path

MAGIC = b"TIREC1\n"


def read_string(b, o):
    # .NET BinaryWriter: 7-bit encoded length, then UTF-8
    n = shift = 0
    while True:
        byte = b[o]; o += 1
        n |= (byte & 0x7F) << shift; shift += 7
        if byte < 0x80:
            break
    return b[o:o + n].decode("utf-8"), o + n


def records(path):
    data = Path(path).read_bytes()
    if not data.startswith(MAGIC):
        raise SystemExit("Not a scan recording")
    o = len(MAGIC)
    while o + 8 <= len(data):
        packed, raw = struct.unpack_from("<ii", data, o); o += 8
        if o + packed > len(data):
            print("(truncated last block)")
            break
        block = zlib.decompress(data[o:o + packed], -15); o += packed
        p = 0
        while p < len(block):
            kind, t = struct.unpack_from("<Bf", block, p); p += 5
            r = {"type": kind, "time": t}
            if kind in (0, 4, 5):
                r["text"], p = read_string(block, p)
            elif kind == 1:
                r["pos"] = struct.unpack_from("<3f", block, p); p += 28
            elif kind == 2:
                r["matrix"] = struct.unpack_from("<16f", block, p); p += 64
            elif kind == 3:
                r["text"], p = read_string(block, p)
                n, = struct.unpack_from("<i", block, p); p += 4
                quantized = block[p] == 1; p += 1
                if quantized:
                    mn = struct.unpack_from("<3f", block, p); p += 12
                    q = struct.unpack_from(f"<{3 * n}H", block, p); p += 6 * n
                    r["min"] = mn
                    r["max"] = tuple(mn[i] + max(q[i::3], default=0) / 1000 for i in range(3))
                else:
                    v = struct.unpack_from(f"<{3 * n}f", block, p); p += 12 * n
                    r["min"] = tuple(min(v[i::3], default=0) for i in range(3))
                    r["max"] = tuple(max(v[i::3], default=0) for i in range(3))
                r["vertices"] = n
                m, = struct.unpack_from("<i", block, p); p += 4
                small = block[p] == 1; p += 1
                p += m * (2 if small else 4)
                r["triangles"] = m // 3
            else:
                raise SystemExit(f"Unknown record type {kind}")
            yield r


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("file")
    parser.add_argument("--path", help="write head positions as CSV")
    args = parser.parse_args()
    poses, updates, events, alignments, removes = [], Counter(), [], [], 0
    sizes, extents, header = [], [], None
    for r in records(args.file):
        if r["type"] == 0:
            header = json.loads(r["text"])
        elif r["type"] == 1:
            poses.append((r["time"], *r["pos"]))
        elif r["type"] == 2:
            alignments.append(r)
        elif r["type"] == 3:
            updates[r["text"]] += 1; sizes.append(r["vertices"])
            extents.append(max(r["max"][i] - r["min"][i] for i in range(3)))
        elif r["type"] == 4:
            removes += 1
        elif r["type"] == 5:
            events.append((r["time"], r["text"]))
    print(json.dumps(header, indent=1))
    duration = poses[-1][0] if poses else 0
    walked = sum(math.dist(a[1:4:2], b[1:4:2]) for a, b in zip(poses, poses[1:]))
    print(f"duration {duration:.1f} s, head samples {len(poses)}, walked {walked:.1f} m (horizontal)")
    if poses:
        xs = [p[1] for p in poses]; zs = [p[3] for p in poses]; ys = [p[2] for p in poses]
        print(f"head x {min(xs):.1f}..{max(xs):.1f}  z {min(zs):.1f}..{max(zs):.1f}  height {min(ys):.2f}..{max(ys):.2f}")
    total = sum(updates.values())
    print(f"chunk updates {total} ({total / max(duration, 1e-3):.0f}/s), distinct chunks {len(updates)}, removed {removes}")
    if sizes:
        s = sorted(sizes); e = sorted(extents)
        print(f"vertices per update median {s[len(s) // 2]}, p95 {s[int(len(s) * .95)]}, max {s[-1]}; chunk extent median {e[len(e) // 2]:.2f} m, max {e[-1]:.2f} m")
        print(f"updates per chunk: max {max(updates.values())}, median {sorted(updates.values())[len(updates) // 2]}")
    print(f"alignment records {len(alignments)}")
    for t, text in events:
        print(f"  {t:6.1f}s  {text}")
    if args.path:
        with open(args.path, "w") as f:
            f.write("time,x,y,z\n")
            for p in poses:
                f.write("%.2f,%.3f,%.3f,%.3f\n" % p)


if __name__ == "__main__":
    main()
