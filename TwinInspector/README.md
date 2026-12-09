# TwinInspector — setup and development

This guide covers the Unity project, controls, Android deployment and external scan data. For an illustrated overview, see the [repository README](../README.md).

TwinInspector v1.7 uses Unity **6000.3.26f1**, XRI **3.6.1**, OpenXR, URP, glTFast and Unity Inference Engine/Sentis **2.6.1**. The Android application version is **1.7.0**, code **11**, with package ID `com.mrtwin.inspector`; v1.6.0 versions the November 2026 changes (recenter handling, auto align while walking, ceiling matching, Roam steps, Diagnostics → Performance, lazy menu and minimize, pinch/tap input, review fixes). The tracked APK `Builds/TwinInspector-0.1.0.apk` is still the verified **v1.3** build; rebuild for the current features. It includes a 32-tile hall demo and can update an existing installation with `adb install -r`, preserving saved data. The existing filename is retained by the delivery scripts. External scans, caches, checkpoints and ONNX intermediates are excluded from Git. Serialized SAM models are tracked under `Assets/StreamingAssets/sam` and packaged in the APK since v1.13.1; the tracked v1.3 APK predates that.

![Numbered inspection panel and tool strip in the HGE hall](docs/screenshots/v12-mode.png)

*Unity Editor capture. The panel and strip share a world-space dock.*

See [DEVLOG](docs/DEVLOG.md) for build and verification results. Editor and synthetic input checks do not establish physical tracking, stereo correctness or headset frame rate.

**Current device status (2026-11-17, Galaxy XR SM-I610).** Region A loads from external data at 38–46 FPS (GPU 34–52 ms, about 1.2 M resident triangles), below the 72 FPS minimum; the smaller CAB Main Hall mostly reaches 90. Automatic alignment registered HG E3 Hall reliably (1.2 cm RMS). The system boundary is fixed 1.5 m around the point where the app started; see [Walking: boundary, recenter and Continue here](#walking-boundary-recenter-and-continue-here). Persistent anchors currently fail on the test headset (save times out), so alignment falls back to JSON. Details per test are in the [DEVLOG](docs/DEVLOG.md).

Verified v1.3 APK: **77,210,373 bytes (73.63 MiB)**; SHA-256 `3d8ddab95b8afadd32b939e8595b0bf6e0a4e0e75416931e0b29384342297824`. All 32 Unity and 11 Python tests pass; C# compilation and Android OpenXR project validation report zero errors/warnings and zero issues respectively. The Android build has 354 warnings: 353 from Inference Engine shaders and one existing Pipeline editor-service warning, with zero TwinInspector script warnings. SAM remains disabled. On 2026-10-24, installation and external Region A startup succeeded on Galaxy XR; the user confirmed the Guide/menu, visible hall and working pinch clicks. Initial device samples were 38.0–46.0 FPS, below the 72 FPS target. This is partial device evidence, not completed acceptance; see [first device run](docs/evidence/device-first-run-v13.txt).

## Prepare the data

The planned workflow is standalone Galaxy XR: prepare/install/push on a workstation, disconnect for local inspection, reconnect to retrieve exports or update assets. Neither geometry comparison nor SAM uses a server. The headset needs its supported Android XR tracking and scene-meshing runtime plus the requested permissions; actual availability and frame rate remain unverified until device acceptance. The 16 GB development laptop uses CPU model export and needs no CUDA. It is not a tethered rendering host.

The packaged demo is sufficient to try the application. Process external data only when a full region is needed. The commands below use the development laptop's checkout and `mr` Python environment; adjust those paths on another machine. Python dependencies are listed in [requirements-twin.txt](../tools/requirements-twin.txt).

```powershell
& 'D:\miniforge3\envs\mr\python.exe' -I tools\tests\test_twin_pipeline.py
& 'D:\miniforge3\envs\mr\python.exe' -I tools\twin_pipeline.py all --session dataset\raw\HGE\sessions\navvis_2022-02-06_12.55.11 --region a --out work\twin\HG_MainHall
& 'D:\miniforge3\envs\mr\python.exe' -I tools\verify_seams.py work\twin\HG_MainHall
& 'D:\miniforge3\envs\mr\python.exe' -I tools\verify_tiles.py work\twin\HG_MainHall
```

Repeat with `--region b` and `--out work\twin\HG_RegionB` for the floor. Regions A and B use fixed measured extents rather than semantic indoor segmentation. Centroid clipping retains complete boundary triangles; a triangle can extend outside its cell or region.

The pipeline reads fixed-size PLY batches through read-only memory maps. Checkpointed batches and completed tiles are skipped on rerun. The `config.json` fingerprint rejects a different source/configuration in an existing output. Choose a new output directory for changed settings. `--force` reruns the selected stage; `all --force` rebuilds all stages. Do not run two writers against the same output directory. `--target-ratio` defaults to 0.013 and is reduced automatically if the region triangle budget would be exceeded.

Each compact tile is simplified as a whole up to eight million triangles. Larger tiles use spatial median splits. v1.1 disables independent vertex welding and enables `fast_simplification` 0.2.0 `preserve_border=True` at every reduction. Centroid cuts create zig-zag shared edges that are not necessarily on a 10 m grid plane; preserving only modulo-grid vertices would miss them. Open boundary vertices and edges remain exact across all LODs. Lower LOD triangle ratios may therefore be exceeded; the manifest records the exact excess and boundary policy. The 1.5 M / 5 M regional LOD0 budgets remain hard limits.

Run `tools/verify_seams.py <output>` before `tools/verify_tiles.py <output>`. The seam verifier independently compares every exported GLB against the source chunk's open edges, with a 20 micrometre export-rounding tolerance and zero missing edges. v1.1 reduction checkpoints are versioned by boundary policy; old reductions are rebuilt automatically. The original Region B baseline is verified for geometry and budgets but has not been regenerated with the new seam policy.

Stages can be run separately: `chunk`, `simplify`, `export`, `manifest`, `preview`. Raw data and intermediate chunks stay outside the APK. Every space is named by one id, used everywhere: its entry in `Assets/StreamingAssets/twins/spaces.json`, its packaged LOD2 folder `twins/<id>/` (spaces with `"packaged": true`), its pipeline output `work/twin/<id>/`, its headset folder `files/twin/<id>/` and its annotation/alignment/dismissal files. HG Region A is packaged with:

```powershell
& 'D:\miniforge3\envs\mr\python.exe' -I tools\package_demo.py work\twin\HG_MainHall TwinInspector\Assets\StreamingAssets\twins\HG_MainHall
```

`CAB_MainHall` comes from a cropped mesh in the CAB session (`proc/meshes/entrance_hall.ply`). `--region auto` uses the whole mesh, `--origin auto` picks the nearest 10 m grid point to its centre, and `--datum-z` records the main floor height (−4.8 m in the CAB frame):

```bash
python -I tools/twin_pipeline.py all --session <CAB>/navvis_2022-06-25_11.14.36 --mesh proc/meshes/entrance_hall.ply --region auto --region-name "Main Hall" --origin auto --building CAB --datum-z -4.8 --workers 2 --out work/twin/CAB_MainHall
python -I tools/package_demo.py work/twin/CAB_MainHall TwinInspector/Assets/StreamingAssets/twins/CAB_MainHall --building CAB
```

`CAB_G` is the middle wing of CAB floor G (the stair room, the cross-shaped hall, the corridor and the lounge with the open staircase), floor at 0 m in the CAB frame. The wing runs at 52.75° to the scan axes, so it is cut with `tools/crop_mesh.py`, which crops an oriented box in the aligned frame and keeps the original XYZ, from `mesh_simplified.ply` (8.6 M triangles), then run through the pipeline like CAB Main Hall:

```bash
python -I tools/crop_mesh.py <CAB>/navvis_2022-06-25_11.14.36 <CAB>/navvis_2022-06-25_11.14.36/proc/meshes/cab_g_wing.ply --mesh proc/meshes/mesh_simplified.ply --yaw 52.75 --u 20,73 --v=-38,-15 --z=-0.5,4.5
python -I tools/twin_pipeline.py all --session <CAB>/navvis_2022-06-25_11.14.36 --mesh proc/meshes/cab_g_wing.ply --region auto --region-name "G Floor" --origin auto --building CAB --datum-z 0 --workers 2 --out work/twin/CAB_G
python -I tools/push_space.py CAB_G
```

The result has 21 tiles and 571,408 LOD0 triangles. The many open crop borders are pinned, so LOD2 stays at 567,990 triangles (13.2 MB); CAB_G is therefore transferred, not packaged.

`CAB_G_HD` is the same box cut from the full-resolution `mesh.ply` (42.5 M triangles) with a higher target ratio. Its 21 tiles have 1,288,905 LOD0 triangles (27.9 MB), 621,323 at LOD1 and 612,729 at LOD2; LOD0 is above the default 800 k triangle budget, so distant tiles fall back to LOD1:

```bash
python -I tools/crop_mesh.py <CAB>/navvis_2022-06-25_11.14.36 <CAB>/navvis_2022-06-25_11.14.36/proc/meshes/cab_g_wing_hd.ply --mesh proc/meshes/mesh.ply --yaw 52.75 --u 20,73 --v=-38,-15 --z=-0.5,4.5
python -I tools/twin_pipeline.py all --session <CAB>/navvis_2022-06-25_11.14.36 --mesh proc/meshes/cab_g_wing_hd.ply --region auto --region-name "G Floor HD" --origin auto --building CAB --datum-z 0 --target-ratio 0.03 --workers 2 --out work/twin/CAB_G_HD
python -I tools/push_space.py CAB_G_HD
```

To add another space, choose its id, run the pipeline with `--out work/twin/<id>`, add an entry to `twins/spaces.json`, and either package it (`package_demo.py` into `twins/<id>`, `"packaged": true`; create its `.meta` files by opening the project in Unity before committing) or transfer it with `push_space.py <id>`.

At start-up the app lists `twins/spaces.json` and asks which space to open; Skip opens `Settings.defaultSpace` (`HG_MainHall`). Later, the gear cell → Space switches after a confirmation: the per-space services are destroyed and rebuilt for the new space. Data on the headset (`files/twin/<id>`) replaces the packaged copy when it holds a `manifest.json`; in the Editor, `Settings.editorDataPath` (default `work/twin`, relative to the repository) is checked first, so full pipeline outputs load on the workstation. Spaces with neither packaged nor transferred data appear greyed out. Since 1.14.0 HG_E3_Hall (Foyer Nord, the demo-day space) and HG_E7_Hall (Foyer Süd) are packaged with every level of detail (`"full_packaged": true`, about 74 MB together; `tools/verify_apk.py` checks them). A copy on the headset still replaces the packaged one, so delete `files/twin/HG_E3_Hall` and `files/twin/HG_E7_Hall` on the headset to use the packaged copies, or push newer data with:

```bash
python -I tools/push_space.py HG_E3_Hall
python -I tools/push_space.py HG_E7_Hall
```

Both were cut from the 2022-02-06 HG scan with `--region 16,69,-33,4,-1,8 --region-name "E3 Hall" --datum-z -0.42` and `--region 16,69,16,52,-1,8 --region-name "E7 Hall"` (`--origin auto`, `--out work/twin/HG_E3_Hall` / `HG_E7_Hall`). The E3 hall floor lies 0.42 m below the corridor (twin Z 0); E3 was first cut without `--datum-z` and its manifest corrected to −0.42 in 1.13.0. E7's datum −0.38 m was measured from its own twin floor in 1.14.0 (the packaged manifest; the release zip still has 0): check it on site before relying on it. Annotations, alignment and dismissed candidates are stored per space id, so spaces never share them, even when cut from the same scan: each space is aligned on its own. A space without `markers.json` loads normally with Use marker disabled. The manifest's `datum_z` sets the datum grid, contours and the diff floor; manifests without it use 0.

Chinese text uses subsets of Noto Sans SC in `Resources/Fonts`, added at runtime as fallbacks of the Inter fonts. After changing any `Strings/*.json`, regenerate the subsets from the full fonts ([notofonts/noto-cjk](https://github.com/notofonts/noto-cjk), `Sans/SubsetOTF/SC`):

```bash
python -I tools/subset_cjk_font.py <folder with NotoSansSC-Regular/Medium/Bold.otf>
```

Then check that every label and slider readout still fits its box in all five languages (real font widths, 5% margin):

```bash
python -I tools/check_text_fit.py
```

## Coordinates

Persisted twin coordinates are aligned LaMAR world coordinates, metres, right-handed Z-up. Tiles subtract `origin_world = [20, 0, 0]`, then export `(x,y,z) → (x,z,-y)`. glTFast reflects X into Unity handedness. A single 180° Unity Y rotation on the imported tile container gives local `(x,z,y)`. The root applies only alignment; it never scales the building. The inverse is local `(x,z,y) + origin_world`. Python and C# tests use asymmetric points so a double reflection cannot silently pass. Confirm the rotunda remains west / negative X in the scene.

Annotations and measured marker coordinates always use the original twin frame, with the origin offset restored. Do not measure in the shifted glTF frame.

## Headset setup and data transfer

On the headset, open Settings → About headset → Software information, tap Build number seven times, then enable USB debugging in Developer options. Connect USB-C and accept the RSA prompt. `adb devices` must show an authorized device.

After installing and first launching the APK, push a space's verified data (`push_space.py` works on macOS, Linux and Windows; `push_twin.ps1` is the Windows equivalent):

```bash
python -I tools/push_space.py HG_MainHall
```

```powershell
.\tools\push_twin.ps1 -Space HG_MainHall
# -Serial selects a device when more than one is connected.
```

Only runtime GLBs, marker configuration and the manifest are transferred. Tiles go into a manifest-hash revision directory; the manifest is activated last, so interrupted transfers cannot replace files referenced by the previous manifest. Device destination: `/sdcard/Android/data/com.mrtwin.inspector/files/twin/<space id>/`. SAM models come with the APK; the app copies them to `files/models/` itself. Previous tile revisions are retained. Restart the app after replacing a dataset. A missing external dataset uses a packaged selection of complete nearby Region A LOD2 tiles, capped below 15 MB. External data retains the entire region.

Grant the camera, scene-understanding and hand-tracking permissions. For marker alignment, print `tools/markers/marker_00.png` on A4 at 100%, check the black square is 150 mm, and place it at a surveyed pose. Follow the [marker measurement instructions](../tools/markers/README.md). Shipped coordinates are examples with `measured:false`; automatic headset alignment rejects them. A marker must remain tracked for one second before confirmation.

### Download space data from GitHub Releases

Full-detail space data is not stored in Git. Release [`data-2026-12-02`](https://github.com/Haizhouzhou/MixedReality/releases/tag/data-2026-12-02) holds one zip per space; each contains a folder named by the space id, with `manifest.json`, all LOD tiles and `LICENSE.txt` (CC BY-SA 4.0, LaMAR). The four Main Hall/E3/E7 zips are unchanged from `data-2026-10-24`.

| Asset | Space | Headset folder | Tiles | Size |
|---|---|---|---|---|
| `twin-HG_MainHall.zip` | HG Main Hall (Region A, full detail) | `HG_MainHall` | 45 | 43.5 MB |
| `twin-HG_E3_Hall.zip` | HG E3 Hall (external only) | `HG_E3_Hall` | 28 | 26.5 MB |
| `twin-HG_E7_Hall.zip` | HG E7 Hall (external only) | `HG_E7_Hall` | 28 | 20.1 MB |
| `twin-CAB_MainHall.zip` | CAB Main Hall (full detail) | `CAB_MainHall` | 8 | 12.8 MB |
| `twin-CAB_G.zip` | CAB G Floor (external only) | `CAB_G` | 21 | 24.9 MB |
| `twin-CAB_G_HD.zip` | CAB G Floor HD (external only, with offline object labels `tiles/<id>/objects_lod2.bin`) | `CAB_G_HD` | 21 | 34.9 MB |
| `sam-CAB_G_HD.zip` | Offline SAM 2.1 segmentation of CAB_G_HD (64 objects, superpoint merge and the earlier per-mask merge, previews) | – | – | 2.1 MB |

The object labels let Select object in the twin pick a CAB_G_HD object in about 0.1 s without running SAM on the headset; they come from `tools/segment_twin_sam.py` (masks, merge, ship) and travel with the tiles, so `push_space.py CAB_G_HD` installs them.

Since 1.14.0 HG E3 Hall and HG E7 Hall are built in at full detail; CAB G Floor and CAB G Floor HD stay greyed out until their data is transferred, and the two Main Halls also work from their built-in LOD2 copies. To install the data, connect and authorize the headset, install and launch the app once, then from the repository root:

```bash
mkdir -p work/release && cd work/release
# download the zips and SHA256SUMS.txt from the release page into this folder, then:
shasum -a 256 -c SHA256SUMS.txt
for z in twin-*.zip; do unzip -oq "$z" -d ../twin; done
cd ../..
for space in HG_MainHall HG_E3_Hall HG_E7_Hall CAB_MainHall CAB_G CAB_G_HD; do python3 -I tools/push_space.py "$space"; done
```

Each zip unpacks to `work/twin/<id>`, the same place the pipeline writes, so the Editor also loads them in full detail. `push_space.py` needs only Python 3 and `adb`; it finds `adb` on the `PATH` or in Unity Hub's Android module, otherwise pass `--adb <path>` (on Windows use `py -3` and `Get-FileHash` instead of `shasum`). Reopen the app afterwards. Uninstalling the app deletes these folders; an update signed with the same key keeps them. A build from another computer is signed with that computer's debug key and Android refuses it as an update (`INSTALL_FAILED_UPDATE_INCOMPATIBLE`): either share one keystore in Player Settings → Publishing Settings, or pull `files/` first, reinstall, and push `alignment`, `annotations`, `diff`, `logs` and `twin` back.

## Build, install and launch

Open `Assets/_TwinInspector/Scenes/Inspector.unity`. The scene uses the XRI modality manager with two hand groups and two optional controller groups. The Editor-only XR Device Simulator is disabled by default. The generated assets are committed; `TwinInspector → Rebuild application assets and Inspector` reproduces them through Editor APIs if needed. This command replaces Inspector, so save any intentional scene edits first.

From PowerShell at the repository root, using the development laptop's paths:

```powershell
$env:UNITY_NO_BANNER='1'
$env:UNITY_NON_INTERACTIVE='1'
$env:UNITY_NO_PAGER='1'
$unity='C:\Users\zackz\AppData\Local\Unity\bin\unity.exe'
$project='E:\MixedReality\TwinInspector'
& $unity recompile --project-path $project --timeout 300 --format json
& $unity command eval_file E:\MixedReality\tools\unity\validate.cs 60000 --timeout 120 --project-path $project --result-only
& $unity command build --target Android --outputPath Builds/TwinInspector-0.1.0.apk --confirm true --project-path $project --result-only
& $unity command build_status --project-path $project --result-only
```

Wait for the build status to complete successfully. Vulkan, IL2CPP, ARM64, GameActivity and the existing .NET Framework compatibility setting are retained. Forward+, Render Graph, 4× MSAA, foveation, GPU Resident Drawer and GPU occlusion are configured; HDR, shadows, post-processing and optional camera copies are disabled. Transparent overlay rendering is not eligible for every GPU Resident Drawer optimization; performance still requires headset measurement.

For an unattended build, start the closed project with `& $unity open $project --args='-batchmode'` before issuing the Pipeline commands. The project's Android build callback merges duplicate manifest entries generated by the Unity and Google XR packages, retaining the highest required spatial API version. Keep that callback; otherwise these package versions produce a duplicate-feature Gradle error.

```powershell
$adb='E:\Unity\Editor\6000.3.26f1\Editor\Data\PlaybackEngines\AndroidPlayer\SDK\platform-tools\adb.exe'
& $adb devices -l
& $adb install -r TwinInspector\Builds\TwinInspector-0.1.0.apk
& $adb shell am start -n com.mrtwin.inspector/com.unity3d.player.UnityPlayerGameActivity
& $adb logcat -s Unity
```

## Use in the Editor and on Galaxy XR

Enter Play mode in Inspector and focus the Game view. With no actively tracked HMD, the Editor selects mouse and keyboard automatically. The XRI device simulator stays disabled; v1.3's independent scene-surface fixture simulates reality when external Region A exists. The Editor loads the chosen space from `work/twin/<id>` (`Settings.editorDataPath`, relative to the repository) when that pipeline output exists; otherwise it uses the packaged LOD2 copy, and spaces without either stay greyed out.

| Action | Editor input |
|---|---|
| Look | Hold right mouse; yaw/pitch with zero roll |
| Move | W/A/S/D horizontally; E/Q or Space/Left Shift vertically |
| Speed | Hold Alt for 3× speed; right mouse + wheel adjusts base speed |
| Tool pages | 1 Mode, 2 Align, 3 Annotate, 4 List |
| Interact | Left click world-space buttons, sliders or an annotation surface |
| Recenter | Tab shows the dock at its saved offset |
| Marker simulation | M uses `markers.json` entry zero; this is an Editor fixture |
| Developer hints | Setup → Diagnostics shows PerfHud and the corner key guide |

On Galaxy XR, point and pinch to activate UI or place an annotation; near UI also accepts poke. A tracked controller uses its trigger through the same XRI action readers. The modality manager activates the tracked hand or controller group automatically; no controller model or long sample beam is rendered.

The numbered ToolStrip and active panel share a world-space dock, flanked by the Setup gear (left) and the pin (right). The dock rests beside the line of sight (`DockPlacement`): its inner edge stays at least 5° from the centre of view, so the wide strip sits further out than the saved sideways angle. At rest it is fixed in the room; it moves (a smooth swing around the viewer) only when the viewer steps more than 35 cm or 20 cm up or down, turns away by more than 30° or turns past its far edge, and settles again once the viewer stands still. Looking straight at it never moves it. Defaults are 30° right (about 45° for the 0.75 m strip, whose inner edge keeps the margin), 0.45 m, 0.20 m below eye height; Setup → Preferences → Menu position edits distance (40–60 cm), sideways angle (±45°) and height (−30…+20 cm), and Reset restores the first-run position, palm gesture and pin. The panel remains centered **24 mm above** the strip. Targeting or manipulating a control suspends automatic movement. Briefly raise either available palm to show the dock, then turn the same hand over to operate it; lowering the palm re-arms the gesture. When unpinned, the dock fades over 0.5 s once no palm is up, the head is more than 25° away from it and it has been unused for 2 s; it never fades before a space has loaded. Turning the palm gesture off keeps the dock pinned. Tab shows the dock in the Editor.

- **00 Setup → Guide / Preferences:** six short practice cards open on first launch and can be reopened. Preferences saves the language (English, Chinese, German, French or Italian), Left/Right dominant hand, feedback sound and volume, and the menu position. The available hand always works when the preferred hand is absent. Visual feedback remains when muted.
- **01 Mode:** Reality / Twin / Overlay, Technical / Colour, and the Lens toggle. Opacity / Lens opens the blend and 0.5–5 m radius controls. Lens defaults off and is available in Overlay. Its sphere follows the stabilized building hit; UI retains the last center, while no-hit holds briefly and fades out.
- **01 Mode → Twin → Roam:** each click on Forward / Backwards / Left / Right moves 1 m in the viewing direction (`HandLocomotion.StepMetres`), each Turn click 30°; Return to room goes back. Roaming stays within 50 m of the physical position. On the Roam page a two-hand pinch drags the view through the twin; on other pages it does nothing, so a two-hand pinch while annotating no longer moves the view. Leaving Twin restores the physical inspection frame before comparison. Roaming never saves a building-registration offset.
- **02 Align:** enters Overlay, including from Reality or a roamed Twin view. **Auto align** scans the room (the twin is hidden and the scanned scene mesh is shown: blue walls, green floor), needs 6 m² of wall, 2 m² of floor and 1.5 m² of cross wall, then matches the scene mesh to the twin's LOD2 and shows the result for review in Overlay, also at start-up; only Confirm saves it, and leaving the page (Cancel or any other page) puts the twin back with a notice. Reset scan discards a confusing scan. Manually, point at the building and pinch/drag with one hand; a second pinch adds translation/yaw. Height starts locked. Fine/coarse nudges, height controls, floor snap (the twin floor under the viewer onto the tracked floor; the manifest's `datum_z` where no twin floor lies below), surveyed marker confirmation, Save Alignment and Forget alignment (deletes the saved pose and throws the twin off, for demonstrating Auto align) are available. The interface shows the original-frame datum.
- **03 Annotate:** Select object (in Reality on the scanned room, in Twin and Overlay on the twin; a spot the offline labels miss runs MobileSAM in the same pinch), Mark a surface, and the Change detection switch (off by default; switching clears candidates). Point at a visibly revealed building surface and select. Choose circle/minus Missing, square/plus New, triangle/delta Changed or diamond/dot Note. Geometry, high-contrast symbols and text identify types independently of color. Presentation faces the center-eye camera, while the stored surface anchor and normal remain unchanged.
- **04 List:** review geometric change candidates alongside annotations. Confirm creates a persistent region; Dismiss suppresses that candidate, including after recomputation. Export writes original-frame JSON/CSV and nearby scene-mesh OBJ patches for New/Changed regions. Background results wait until the pointer leaves and dragging ends before refreshing the list, preserving its scroll position. Selection prioritizes visible, best-aligned annotations, with building occlusion and stable tie-breaking.
- **05 Diagnostics:** performance readings, a scene-mesh probe, a one-frame depth-descriptor probe and a Camera2 metadata probe. Editor probes report unavailable. Device metrics remain unavailable when no runtime supplies them.
- **05 Diagnostics → Performance:** runtime switches for measurements on the headset: triangle budget (Settings asset / 800k / 500k), detail distance (100 / 60 / 35 % of the LOD distances), anti-aliasing (4× / 2× / off) and a fixed refresh rate (72 / 90 Hz). Choices persist across restarts; Reset restores the shipped values. Each 10 s `Metrics` log line names the view mode and the active switches.

The pointing filter acts on derived XRI ray transforms before hit testing, using the installed readers' continuous pinch/trigger value. A rising 0.4 strength crossing briefly increases angular damping; 0.3 re-arms it, and confirmation restores responsive dragging. These values and the 150 ms window are serialized tuning values on each inspection ray. Mouse pointing bypasses this filter.

Technical rendering caches mesh adjacency, area-weighted normals and restrained concavity at tile/LOD import. Creases and view-dependent silhouettes use screen-expanded ink segments; unpaired cut edges are excluded so arbitrary zig-zag chunk seams are not treated as architectural edges. No vertex positions are changed. Contours use restored twin Z every 0.5 m, with a stronger zero datum. The existing datum grid uses 1 m crosshairs and 10 m major lines in the same original frame. Its depth-tested marks can be occluded by measured floor surfaces above the datum.

The Lens uses a depth-writing inner region and a separately blended, non-depth-writing outer shell. Both explicitly discard excluded geometry, and the same physical sphere clips outlines, contours and the datum grid. Passthrough outside the reveal is untouched. The fill, edge cache and shell are released with their tile; there is no per-frame mesh processing. Colour mode disables the additional edge renderers.

Glyphs use at least 1.5° angular height at 10–30 m, independent 2° selection targets and separately sized text. The reticle uses approximately 0.35° and contracts continuously with selection strength; only accepted actions produce confirmation. Hover/confirmation sounds are two cached synthesized clips, with a quiet non-spatial default.

Current rendered comparisons and interaction evidence are in [docs/screenshots](docs/screenshots/) and [docs/evidence](docs/evidence/). Rebuilding application assets through the existing menu retains the scene wiring, materials, glyph prefab, UI layers and filtered modality rays.

## Auto compare: scan coverage, changes, recording and replay

03 Annotate → **Auto compare** replaces the old triangle-level change detection, which was removed. Align the twin, switch to Reality, turn Compare on and walk around:

1. The headset's scene mesh is coloured by how much of each 1 m floor block has been scanned.
2. In scanned areas, clear differences from the twin become candidates: a translucent box over their cells, with a label, in the list and in 3D.

The whole twin is cut into 0.2 m cells once, in the background. It uses every tile's LOD0, from 0.3 m below to 2.5 m above the datum. LOD2 is not used here: its simplification bridges gaps with large triangles that are not in the room.

**Coverage:**

- **In view:** every 0.25 m the head moves, 8000 rays are cast from it. Within 4 m, the first twin cell each ray meets, and the cell right behind it, are in view. The back of a wall, the floor under a table and surfaces below the floor never are. Face normals are not used, because scanned walls are several cells thick with noisy normals.
- **Seen:** a scene-mesh cell is seen once it was reached from within 2.5 m, or from two head positions at least 0.5 m apart. A single glance from afar does not count.
- **Covered:** an in-view twin cell is covered by a seen cell in the same place, or one cell off along the cell's surface direction or the viewing ray. One point cannot cover its whole neighbourhood.

**Colours:**

- **Green, scanned:** at least 70 % of a block's in-view cells are covered, and at least 10 % of its twin cells are in view.
- **Amber, partly scanned:** at least 10 % are covered.
- **Blue, no twin data:** the scan saw surfaces where the twin has almost none, such as holes in the 2022 model.
- **Grey:** not yet scanned.

**Changes** (`Scripts/Compare/ChangeDetector.cs`) compare depths along rays. Every scene-mesh vertex within 4 m ends a ray from the head, and the ray is followed through the twin's cells:

- **Missing:** the ray went through a twin surface, and the room was seen at least 0.3 m behind it. The surface must cross the ray at more than about 20°, so a grazing ray to a far floor does not count.
- **New:** the ray stopped at least 0.3 m in front of the twin surface it should have reached, and no twin cell is next to where it stopped. Where the twin has nothing behind, such as a hole in the old scan, nothing is claimed.
- **Against a wall.** An object standing at a wall is hidden by the wall's own cells, so two rules cover it. A ray that went down through a twin top and ended on a wall face counts as Missing at 0.12 m instead of 0.3 m. A ray that stopped in front of a wall, above the twin's floor in that column, counts as New. A neighbouring twin cell blocks a New only if it is offset along an axis on which it has a surface: the wall behind a box no longer hides the box.
- **Changed:** a Missing and a New of similar size, within 3 m of each other, become one moved object. Its old place is boxed in the Changed colour, and its new place in the New colour.

To report only clear differences:

- A cell counts once three rays agree, seen from within 2.5 m or from two places.
- A cell must stay New or Missing for 5 s.
- A New cell must still be in the current mesh, so a person or a cart that left is forgotten.
- Cells join 26-connected clusters. A cluster needs at least 12 cells, 0.4 m along its longest principal axis and 0.35 m along the next.
- A cluster needs at least **1 m² of surface gone or added**. Missing uses the twin's triangle area; New uses cells × 0.04 m². That is about the front and top of a small cabinet. Chairs, doors left at another angle, poles, frames and mesh fins stay below it.
- A cluster is offered only next to a green or amber block, and only after two evaluations in a row (one per second).
- If more than six blocks are known but under half of their in-view twin is covered, the twin is probably misaligned. Then nothing is offered, and the page says so.

**To check.** A smaller cluster (at least 5 cells and 0.2 m²) is not a change, but it is shown as **to check**: a fainter box, a `?? … · to check` label, and a row in the list. Most of these are boxes of 0.2–0.4 m or objects in corners; some are door frames and mesh fins. The detector cannot tell them apart, so the user looks:

- A hint seen mostly from within 2 m (at least 60 % of its cells) is drawn a little stronger.
- Walk to it. If the head has spent 4 s within 1.5 m and under 30 % of its cells were seen up close, it was noise from afar, and it goes away and stays away.
- A hint is never promoted to a change on its own. In the benchmark, every rule that did so also made false changes from a 5–8 cm misalignment, which the coverage cannot detect.
- Confirm stores it like any change; Dismiss hides it for good.

**Not checked yet.** Grey blocks next to scanned ones are where the walk stopped short. The compare page shows their area (`Not checked yet at the edge of the scan: … m²`), so an empty change list is not mistaken for "nothing changed there".

These thresholds are the `ChangeDetector.Parameters` defaults; the clear-change ones are also `compare*` fields of `Resources/Settings.asset`.

The list (04 List) shows candidates after the annotations. Select one by pointing at it or from the list:

- **Confirm** stores it as an annotation of the chosen type. Its region is `kind: "compare"` with `cells_twin` at `cell_m`; for a moved object, the new place is in `paired_new_cells_twin`. Selecting the annotation shows the boxes again, and a confirmed change is not offered again.
- **Dismiss** keeps a sphere around it in `files/compare/<scan>-dismissed.json`, so it is not offered again, in later sessions too. The compare page's **Restore** button forgets all dismissals.

Scans pause in Twin view and while aligning. A realignment of more than 0.5 m or 5° clears them. All sizes and thresholds are the `compare*` fields of `Resources/Settings.asset`.

**Recording** saves what the headset delivers to `files/scans/<space>-<time>.tirec`: scene-mesh chunks, head pose (10 Hz), alignment, view mode and compare events. Files are compressed in blocks, so a recording cut short keeps all but its last second. Copy recordings to the workstation with:

```bash
python -I tools/pull_scans.py            # all new recordings to work/scans (--latest, --list, --delete)
```

In the Editor, choose **TwinInspector → Scan replay → Choose recording…** and enter Play mode. If needed, the recording's space loads. Then the recording plays in place of the scene simulator: mesh, head and twin alignment follow the recording, and Reality and Compare switch on. The log (`logs/<date>.log`) prints coverage and changes every 10 s. The same menu restarts or pauses the replay, sets its speed (1×, 4×, 16×), toggles following the recorded head, and returns to the simulator. At 16× the replay can outrun the twin's loading, so use 1× or 4× to judge changes.

**Tuning offline.** `Editor/ScanReplayHarness.cs` runs a recording through coverage and change detection without Play mode, in recording time, in about a second. It writes a report, a top view (PNG) and the changes as JSON. It needs the twin's cells once:

1. Replay any recording of the space in Play mode. Once the twin is loaded, run `tools/unity/compare_twin_cache.cs` with `unity command eval_file`. It writes `work/scans/cache/<space>-lod0.twincells`.
2. Run `tools/unity/compare_harness.cs` the same way, in or out of Play mode. Set the recording, the parameters (`o.Changes.MinSurfaceM2 = …`) and twin edits there:
   - `Add = true` puts a box into the twin only, so it must come out Missing.
   - `Add = false` removes twin cells, so what is really there must come out New.

On the Dec 2 recording (CAB_G_HD, 89 s, 26 m walked), the result was as follows:

- With no edits, it reports nothing.
- It finds a 1 × 0.8 × 0.9 m cabinet and a 1 × 0.7 × 0.75 m table that were added to the twin only, as Missing, 2.2 and 2.1 m².
- It finds a counter arm removed from the twin as New, 2.1 m².
- Rejected below 1 m²:
  - a glass door's frame (0.66–0.80 m², likely the door at another angle than in 2022);
  - a 0.56 m² mesh fin at a counter.
- With LOD2 instead of LOD0, two more false Missing came from simplification triangles in mid-air.

**Benchmark.** `Editor/ChangeBenchmark.cs` scores the detector on the Dec 2 recording with known edits:

```csharp
TwinInspector.Editor.ChangeBenchmark.Run("clean" | "misaligned" | "open" | "wall" | "new" | "all")
```

Each case ends as **clear**, **strong hint**, **hint**, **none** or **wrong**, plus false changes and changes that were shown for a while and then withdrawn. Results are appended to `work/scans/benchmark.tsv`. Run it after any change to `ChangeDetector`. The groups:

- `clean`: the recording as it is.
- `misaligned`: six alignment errors: 5–8 cm along each axis, 7 cm diagonally, and 1–1.5° of yaw about the middle of the walk.
- `open`: boxes of 0.2–0.8 m added to the twin only, in the open.
- `wall`: the same boxes at a wall or in a corner.
- `new`: furniture and a counter arm removed from the twin.

Results for v1.10.0:

| Case | Result |
|---|---|
| Clean, and all six misalignments | 0 changes, none shown for a while; 1–3 hints |
| Open, 0.2–0.3 m | strong hint (4/4) |
| Open, 0.4 m | 3 clear, 1 strong hint |
| Open, 0.6–0.8 m | clear (4/4) |
| Wall or corner, 0.2–0.3 m | 1 strong hint, 1 hint, 2 not found (tight corners) |
| Wall or corner, 0.4 m | 3 strong hints, 1 hint |
| Wall or corner, 0.6 m | 2 clear, 2 strong hints |
| Wall or corner, 0.8 m | clear (4/4) |
| Removed furniture, 0.6 and 1 m | clear |
| Removed counter arm | clear |
| Removed thin slice inside a counter | not found |

The last one is a known limit: a New cell must have no twin cell next to it.

Rules tried and dropped, with the reason:

- Promoting a hint seen up close to a change: 5–8 cm misalignment made false changes.
- Letting a wall's cells not hide what stands in front of them, for Missing: it made changes appear for a few seconds near counters, and most of the hints under misalignment.
- Counting a box's rim as New: it turned a mesh fin into a New.

## Walking: boundary, recenter and Continue here

Galaxy XR treats the app as a VR app and fades it 1.5 m from the point where it **started** (see the DEVLOG for the five passthrough experiments that did not change this). Recentring the view (touch and hold the side of the headset) and redoing the boundary in Settings do not move it; starting the app elsewhere does.

- **Recenter handling.** `RecenterKeeper` keeps the twin fixed to the room when the system recentres the view or relocalises after the headset was taken off: the twin's pose is kept relative to a world-locked session anchor and corrected once the system has settled (horizontal and yaw only). It pauses in Twin mode, where Roam moves the rig.
- **Continue here.** At 1.2 m from the start point in Overlay or Reality, with no alignment or annotation in progress, a page offers Cancel / Continue here. Continue stores the twin pose relative to the head (`files/handoff.json`, valid 3 minutes), restarts the app at that spot (about 6 s), reopens the same space and restores the twin, so the boundary is centred where the user stands. Stand still and keep looking ahead during the restart; check the alignment afterwards. In Twin mode the hint only asks the user to go back.

## Device acceptance run

v1.3 adds the following acceptance steps. Installation, external-data startup and user-observed Guide/menu visibility, hall rendering and pinch clicks have initial physical evidence; the full workflows below remain **pending physical acceptance**. The first test is in a different room from the scan and cannot validate real change-detection accuracy.

SAM is an experimental implementation, **disabled in the release Settings asset** because cold GPU dispatch exceeded the frame budget. Its functional tests and external models are retained. Step 5 requires an explicitly enabled evaluation build; see [SAM status](../tools/sam/README.md). Transferring models alone does not enable the release flag.

**Next device session (v1.5).** In addition to the steps below:

1. Push Region A again after any uninstall (`push_space.py HG_MainHall`) and confirm Setup reports "Region A · external data".
2. Performance matrix: in HG Main Hall, for each Diagnostics → Performance setting and both Technical/Colour and Overlay/Twin, stand still for 20 s in three viewing directions. Pull `files/logs`; the `Metrics` lines carry the configuration.
3. Continue here with Region A: align to a recognisable edge, walk to the prompt, continue, and check the edge and the new boundary position.
4. Annotation workflow: all four types, retype, delete, restart, export; pull `files/exports` and run `evaluate_annotations.py`.
5. Roam in Twin mode, Return to room, and confirm the overlay still matches the room.

The v1.3 acceptance steps:

1. Record `adb devices -l`, device model/runtime and build ID. Install, push Region A and external models, launch and grant permissions. Complete the first-launch guide, reopen it from Setup, then switch Preferences → Language to Deutsch and back. English/German terminology is agent-reviewed against the glossary; French/Italian are machine translated, unreviewed.
2. Align manually or with a measured marker and save. In Diagnostics run **Depth probe** and **Camera probe**, then pull the log. Record texture descriptor IDs/names, dimensions, array layers, format, FOV/poses/near-far data, CPU depth availability and Camera2 characteristics. These buttons only inspect metadata; Camera2 never opens a camera. The depth probe disables occlusion after one frame or an eight-second timeout.
3. Walk for two minutes in Overlay with Diff on. Record first-candidate latency, counts by kind, `Diff chunks=`, FPS/CPU/GPU readings and false candidates. Confirm a known change, retype, restart and verify its region persists. Dismiss another and check suppression after recomputation.
4. Export and pull JSON/CSV plus the `*-patches` directory. Inspect the OBJ in the original twin frame. New/Changed exports contain observed scene triangles within 1.5 m, capped at 200,000 triangles per annotation; no scene mesh means no patch file and an explicit log message.
5. Create a fresh annotation on a visible twin column, press **Pick object**, and pinch the surface. Check type preservation, plausible region, cold/warm latency, sampled memory and responsiveness. Close the page or move more than 1 m to check cancellation. Missing/invalid models must leave ordinary inspection usable.

```powershell
adb pull /sdcard/Android/data/com.mrtwin.inspector/files/exports work/device-exports
adb pull /sdcard/Android/data/com.mrtwin.inspector/files/logs work/device-logs
& 'D:\miniforge3\envs\mr\python.exe' -I tools/evaluate_annotations.py work/device-exports/EXPORT.json tools/fixtures/ground_truth_example.csv --out work/evaluation.md
```

The shipped ground truth describes the deterministic Editor fixture, not physical hall measurements. Replace it with surveyed changes for a device evaluation. Time between annotation timestamps is an interval proxy, not measured task duration.

Retain the baseline rendering and interaction acceptance checks below as well, after installing, granting permissions and transferring Region A:

1. Confirm camera passthrough around the opaque Setup panel and inspect the loaded hall. Open Diagnostics; record FPS, CPU/GPU time, tile/triangle counts and display rate before loading and after 60 seconds of steady viewing. Acceptance is at least 72 FPS, with 90 as the target. Record draw calls from the Unity profiler when connected; the budget is 300.
2. Switch Reality, Twin and Overlay; test opacity, both styles, contours and datum grid. Enable Lens and test 0.5 / 1.5 / 5 m radii at near and far hits, UI hold and no-hit fade. Confirm both eyes match and peripheral passthrough is unchanged.
3. Independently with left only and right only, summon the dock, change preferences, roam/return, create and edit annotations, scroll and export. Repeat with an optional controller. Try one- and two-hand alignment, fine/coarse nudges, locked/unlocked height and floor snap. Save and restart; record whether Setup reports a persistent anchor or the JSON fallback, and check the overlay against the physical building.
4. Survey and enter the marker pose, set `measured:true`, push again, and confirm stable detection followed by explicit confirmation. Check the west rotunda to detect a coordinate reflection.
5. Create each annotation type, select/retype/delete one, restart, and export. Pull the JSON/CSV and logs with the commands above. Confirm original twin coordinates and stable IDs.

Record the actual device model/runtime, test date, measurements and failures in `docs/DEVLOG.md`. The app's local logs distinguish Editor metrics from device metrics. A configured refresh rate or passing Editor test alone does not satisfy the device FPS requirement.

## Attribution and dependencies

Source geometry: **LaMAR**, ETH Zurich and Microsoft, HGE scene, scan `navvis_2022-02-06_12.55.11`, [lamar.ethz.ch](https://lamar.ethz.ch/), **CC BY-SA 4.0**. Derived geometry changes: region/cell clipping, 1 mm welding, CPU quadric decimation, nearest-source vertex colour sampling and coordinate conversion. Redistributed derived tiles retain CC BY-SA 4.0; see the fallback's LICENSE.txt. LaMAR's reference poses were generated using SuperPoint/SuperGlue; this app registers by matching the headset's scene mesh to the twin (Auto align), by measured markers or manually.

Inter 4.1 by Rasmus Andersson: SIL Open Font License, bundled with its license. Google Extensions and Unity sample notices remain with their packages/imported samples. The `System.Runtime.CompilerServices.Unsafe` compatibility plugin must remain: see its adjacent README. No CUDA reconstruction is used.

References: [Unity Android XR](https://docs.unity3d.com/Packages/com.unity.xr.androidxr-openxr@1.4/manual/index.html), [Google Extensions](https://github.com/android/android-xr-unity-package), [GPU rendering guidance](https://developer.android.com/develop/xr/unity/performance/gpu-rendering), [glTFast runtime loading](https://docs.unity3d.com/Packages/com.unity.cloud.gltfast@6.20/manual/ImportRuntime.html).
