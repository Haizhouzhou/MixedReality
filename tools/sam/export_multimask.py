"""MobileSAM export whose decoder returns all four masks (single-output token + three multimask levels).

The v1.3 decoder was exported with --return-single-mask: SAM then keeps the mask it scores best, which for a point on a
chair is often the seat alone. With all four, the app chooses (SamRunner.ChooseMask), preferring the whole object.
Same pinned checkpoint and official exporter as export_mobilesam.py; only that flag differs.

usage: work/sam-py311/bin/python -I tools/sam/export_multimask.py --image <photo> --point X Y [--out work/sam]
Writes mobile_sam_encoder.onnx, mobile_sam_decoder.onnx, onnx-manifest.json (read by SamModelSerializer) and a
preview of the four masks for the prompt.
"""
import argparse
import importlib.util
import json
from pathlib import Path
import subprocess
import sys

ROOT = Path(__file__).resolve().parents[2]
_spec = importlib.util.spec_from_file_location("export_mobilesam", Path(__file__).with_name("export_mobilesam.py"))
base = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(base)


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--out", type=Path, default=ROOT / "work/sam")
    ap.add_argument("--image", type=Path, required=True)
    ap.add_argument("--point", type=float, nargs=2, required=True, metavar=("X", "Y"))
    a = ap.parse_args()
    a.out.mkdir(parents=True, exist_ok=True)
    checkpoint, official = a.out / "mobile_sam.pt", a.out / "export_onnx_model.py"
    base.fetch("weights/mobile_sam.pt", checkpoint)
    base.fetch("scripts/export_onnx_model.py", official)

    import numpy as np
    import onnx
    import onnxruntime as ort
    import torch
    from PIL import Image
    from mobile_sam import sam_model_registry

    torch.manual_seed(1303)
    encoder, decoder = a.out / "mobile_sam_encoder.onnx", a.out / "mobile_sam_decoder.onnx"
    if not encoder.exists():
        sam = sam_model_registry["vit_t"](checkpoint=str(checkpoint)).eval().cpu()
        with torch.no_grad():
            torch.onnx.export(sam.image_encoder, torch.zeros(1, 3, 1024, 1024), str(encoder),
                              opset_version=17, input_names=["image"], output_names=["image_embeddings"])
        del sam
    if not decoder.exists():
        subprocess.run([sys.executable, "-I", str(official), "--checkpoint", str(checkpoint), "--model-type", "vit_t",
                        "--output", str(decoder), "--opset", "17"], check=True)
    for path in (encoder, decoder):
        onnx.checker.check_model(str(path))

    original = Image.open(a.image).convert("RGB")
    w, h = original.size
    scale = 1024 / max(w, h)
    nw, nh = int(w * scale + .5), int(h * scale + .5)
    resized = np.asarray(original.resize((nw, nh), Image.Resampling.BILINEAR), dtype=np.float32)
    normalized = (resized - np.asarray(base.MEAN, np.float32)) / np.asarray(base.STD, np.float32)
    image = np.zeros((1, 3, 1024, 1024), np.float32)
    image[0, :, :nh, :nw] = normalized.transpose(2, 0, 1)
    embeddings = ort.InferenceSession(str(encoder), providers=["CPUExecutionProvider"]).run(None, {"image": image})[0]
    session = ort.InferenceSession(str(decoder), providers=["CPUExecutionProvider"])
    point = [a.point[0] * scale, a.point[1] * scale]
    out = dict(zip([o.name for o in session.get_outputs()], session.run(None, {
        "image_embeddings": embeddings, "point_coords": np.array([[point, [0, 0]]], np.float32),
        "point_labels": np.array([[1, -1]], np.float32), "mask_input": np.zeros((1, 1, 256, 256), np.float32),
        "has_mask_input": np.zeros(1, np.float32), "orig_im_size": np.array([1024, 1024], np.float32)})))
    low, scores = out["low_res_masks"], out["iou_predictions"][0]
    areas = [int((low[0, i] > 0).sum()) for i in range(low.shape[1])]
    if low.shape[1] != 4:
        raise SystemExit(f"Expected four masks, got {low.shape}")

    import matplotlib
    matplotlib.use("Agg")
    import matplotlib.pyplot as plt
    fig, axs = plt.subplots(1, 4, figsize=(20, 5.6))
    shown = np.asarray(original.resize((nw, nh)))
    for i, ax in enumerate(axs):
        m = np.array(Image.fromarray(((low[0, i] > 0) * 255).astype(np.uint8)).resize((1024, 1024)))[:nh, :nw] > 0
        tinted = shown.copy(); tinted[m] = (tinted[m] * .4 + np.array([0, 200, 255]) * .6).astype(np.uint8)
        ax.imshow(tinted); ax.plot(*point, "r+", ms=18, mew=3); ax.axis("off")
        ax.set_title(f"{'single-output' if i == 0 else f'level {i}'}  score {scores[i]:.2f}  area {areas[i]}")
    fig.tight_layout(); fig.savefig(a.out / "multimask-preview.png", dpi=60)

    manifest = {"input_size": 1024, "mean": base.MEAN, "std": base.STD,
                "encoder": "mobile_sam_encoder.onnx", "decoder": "mobile_sam_decoder.onnx",
                "encoder_sha256": base.digest(encoder), "decoder_sha256": base.digest(decoder),
                "revision": base.REVISION, "low_res_only": False, "multimask": True,
                "checkpoint_sha256": base.digest(checkpoint), "official_export_sha256": base.digest(official),
                "validation_scores": [round(float(s), 3) for s in scores], "validation_areas_256": areas}
    (a.out / "onnx-manifest.json").write_text(json.dumps(manifest, indent=2) + "\n")
    print(json.dumps(manifest, indent=2))


if __name__ == "__main__":
    main()
