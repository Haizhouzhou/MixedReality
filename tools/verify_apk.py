"""Check APK integrity, ARM64-only libraries, the exact bundled LOD2 spaces and the packaged SAM models."""
import argparse
import hashlib
import json
from pathlib import Path
import zipfile


def verify(apk):
    apk = Path(apk)
    # The SAM models (about 48 MB) are packaged since v1.13.1, so the APK no longer fits GitHub's 100 MB file limit and is
    # shared as a release asset or file, not committed. The limit still catches an accidentally bloated build.
    assert apk.stat().st_size < 150_000_000, "APK must remain below 150 MB"
    assets = Path(__file__).resolve().parents[1] / "TwinInspector/Assets/StreamingAssets"
    source = assets / "twins"
    spaces = json.loads((source / "spaces.json").read_text())["spaces"]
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
        expected, demo_bytes = set(), {}
        for space in spaces:
            if not space.get("packaged"):
                continue  # transferred to the headset with push_space.py
            prefix = f"assets/twins/{space['id']}/"
            manifest = json.loads(package.read(prefix + "manifest.json"))
            assert manifest["demo"] is True and manifest["scan"] == space["scan"], space["id"]
            for tile in manifest["tiles"]:
                assert set(tile["files"]) == {"2"}, "Only LOD2 belongs in the APK"
                relative = tile["files"]["2"]
                expected.add(prefix + relative)
                assert hashlib.sha256(package.read(prefix + relative)).digest() == hashlib.sha256((source / space["id"] / relative).read_bytes()).digest(), prefix + relative
            demo_bytes[space["id"]] = sum(item.file_size for item in package.infolist() if item.filename.startswith(prefix))
            assert demo_bytes[space["id"]] <= 15_000_000, space["id"]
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
              "space_uncompressed_bytes": demo_bytes, "demo_lods": [2],
              "checks": ["ZIP CRC", "ARM64 IL2CPP", "exact source space GLB hashes", "no full-detail GLBs", "each space <=15 MB", "APK <150 MB", "SAM models packaged with matching hashes", "no checkpoints or ONNX"]}
    print(json.dumps(result, indent=2))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("apk", type=Path)
    verify(parser.parse_args().apk)
