"""Check APK integrity, ARM64-only libraries, the exact bundled spaces (LOD2, or every level for the demo-day foyers) and the
packaged SAM models."""
import argparse
import hashlib
import json
from pathlib import Path
import zipfile


def verify(apk):
    apk = Path(apk)
    # The SAM models (about 48 MB) are packaged since v1.13.1, and since v1.14.0 the two demo-day foyers in full detail (about
    # 75 MB), so the APK is shared as a release asset or file, not committed. The limit still catches an accidentally bloated build.
    # v1.15.0 adds our 2026 NavVis scans (HG_EO_FoyerNord, HG_FoyerNord_Upper) in full detail, about 65 MB: hence 280 MB.
    assert apk.stat().st_size < 280_000_000, "APK must remain below 280 MB"
    assets = Path(__file__).resolve().parents[1] / "TwinInspector/Assets/StreamingAssets"
    source = assets / "twins"
    spaces = json.loads((source / "spaces.json").read_text(encoding="utf-8"))["spaces"]
    with zipfile.ZipFile(apk) as package:
        assert package.testzip() is None, "APK ZIP integrity failure"
        names = set(package.namelist())
        assert not any(name.lower().endswith((".onnx", ".pt")) for name in names), "Model checkpoints and ONNX exports must not be bundled"
        assert "assets/sam/models.json" in names, "SAM models are not packaged (TwinInspector/Assets/StreamingAssets/sam)"
        models = json.loads((assets / "sam" / "models.json").read_text())
        assert package.read("assets/sam/models.json") == (assets / "sam" / "models.json").read_bytes(), "Packaged SAM manifest differs from source"
        for kind in ("encoder", "decoder"):
            assert hashlib.sha256(package.read("assets/sam/" + models[kind])).hexdigest() == models[kind + "_sha256"], models[kind]
        assert {name for name in names if name.lower().endswith(".sentis")} == {"assets/sam/" + models[kind] for kind in ("encoder", "decoder")}, "Only the two SAM models belong in the APK"
        assert json.loads(package.read("assets/twins/spaces.json"))["spaces"] == spaces, "Packaged space index differs from source"
        expected, demo_bytes, lods = set(), {}, set()
        for space in spaces:
            if not space.get("packaged"):
                continue  # transferred to the headset with push_space.py
            prefix = f"assets/twins/{space['id']}/"
            manifest = json.loads(package.read(prefix + "manifest.json"))
            full = bool(space.get("full_packaged"))
            # A LOD2 demo cut (demo: true), or a demo-day foyer with every level (demo: false, as on the headset).
            assert manifest.get("demo", False) is not full and manifest["scan"] == space["scan"], space["id"]
            for tile in manifest["tiles"]:
                levels = set(tile["files"])
                if full:
                    assert "2" in levels and levels <= {"0", "1", "2"}, f"{space['id']} {tile['id']}: every level of a full space belongs in the APK"
                else:
                    assert levels == {"2"}, "Only LOD2 belongs in the APK"
                for level in sorted(levels):
                    relative = tile["files"][level]
                    expected.add(prefix + relative); lods.add(int(level))
                    assert hashlib.sha256(package.read(prefix + relative)).digest() == hashlib.sha256((source / space["id"] / relative).read_bytes()).digest(), prefix + relative
            demo_bytes[space["id"]] = sum(item.file_size for item in package.infolist() if item.filename.startswith(prefix))
            assert demo_bytes[space["id"]] <= (48_000_000 if full else 15_000_000), space["id"]
        assert {name for name in names if name.endswith(".glb")} == expected
        abis = {name.split("/")[1] for name in names if name.startswith("lib/") and name.endswith(".so")}
        assert abis == {"arm64-v8a"}, abis
        assert "lib/arm64-v8a/libil2cpp.so" in names
        assert "lib/arm64-v8a/libunity.so" in names
        assert "AndroidManifest.xml" in names
    digest = hashlib.sha256()
    with apk.open("rb") as stream:
        for chunk in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(chunk)
    result = {"status": "PASS", "apk": apk.name, "bytes": apk.stat().st_size,
              "sha256": digest.hexdigest(), "abis": sorted(abis), "demo_tiles": len(expected),
              "space_uncompressed_bytes": demo_bytes, "lods": sorted(lods),
              "full_packaged": [space["id"] for space in spaces if space.get("packaged") and space.get("full_packaged")],
              "checks": ["ZIP CRC", "ARM64 IL2CPP", "exact source space GLB hashes", "full detail only for full_packaged spaces", "each LOD2 space <=15 MB, each full space <=48 MB", "APK <280 MB", "SAM models packaged with matching hashes", "no checkpoints or ONNX"]}
    print(json.dumps(result, indent=2))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("apk", type=Path)
    verify(parser.parse_args().apk)
