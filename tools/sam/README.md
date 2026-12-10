# MobileSAM build tools

The app runs MobileSAM locally on a colour rendering of the **old twin**. It does not acquire a passthrough image, identify real-world changes, or contact an inference server. Geometry comparison remains independent of SAM.

**Status.** Select object uses these models and is switched on in the Settings asset (`objectPickEnabled: 1`). The models are packaged in the APK since v1.13.1 (see [model contract](MODELS.md)). In v1.3 the feature was off by default because the package's first GPU dispatch blocked the Editor for about 30 seconds (`sam-performance-v13.txt`); the app now loads the models when Select object opens, before the first pinch. Speed and GPU memory on Galaxy XR are still to be measured.

Upstream: [official MobileSAM repository](https://github.com/ChaoningZhang/MobileSAM), revision `f706ad9c4eb7f219c00d9050e46328518ffb65d2`.

Checkpoint: [mobile_sam.pt at the pinned revision](https://raw.githubusercontent.com/ChaoningZhang/MobileSAM/f706ad9c4eb7f219c00d9050e46328518ffb65d2/weights/mobile_sam.pt), SHA-256 `6dbb90523a35330fedd7f1d3dfc66f995213d81b29a5ca8108dbcdd4e37d6c2f`. The official decoder export script is fetched from the same revision, SHA-256 `611adce2b32d126ec08f9ec3788100e7c1b947e1030156031bf22d5329c70482`.

Reproduce from the repository root (PowerShell):

```powershell
& 'D:\miniforge3\envs\mr\python.exe' -I -m venv work/sam-venv
& ./work/sam-venv/Scripts/python.exe -I -m pip install -r tools/requirements-sam.txt
& ./work/sam-venv/Scripts/python.exe -I tools/sam/export_mobilesam.py
```

Export is CPU-only, with two encoder/validation threads. The decoder uses the pinned repository exporter at ONNX opset 17. The permitted read-only NavVis photo is `00000-cam0__center.jpg`; the column prompt is `(260,1100)` in original pixels. Validation requires a nonempty mask and predicted IoU above 0.5. That score is model confidence, not measured accuracy. Exact inputs, hashes and result are in `TwinInspector/docs/evidence/sam-export-v13.txt`.

For serialization, temporarily copy both `work/sam/*.onnx` into `TwinInspector/Assets/_TwinInspector/ModelsImport/`, let Unity import them, and run **TwinInspector → Serialize SAM models**. Unity Inference Engine/Sentis **2.6.1** supplies `Unity.InferenceEngine`, `Worker`, `BackendType.GPUCompute`, `ScheduleIterable`, `ModelLoader.Load(string)` and `ModelWriter.Save`. Then run `tools/unity/finish_sam_import_v13.cs` through the Unity CLI to remove only those temporary import assets. The serializer writes both runtime files and `models.json` to `TwinInspector/Assets/StreamingAssets/sam/`, which the APK packages; they are reloaded before cleanup. Nothing under `ModelsImport` belongs in a release commit or APK.

The first attempt with package 2.6.0 reported invalid Unity Hub authentication. The retry with compatible patch 2.6.1 succeeded through the official package manager; no alternate registry or authentication bypass was used. Other existing package versions remain pinned.

Nothing has to be deployed separately: the app installs the packaged models into its storage on first start and checks their hashes at every start. Missing or corrupt models leave Select object on its point and box fallback while ordinary inspection continues. See [model contract](MODELS.md).
