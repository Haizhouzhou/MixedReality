# TwinInspector development log

## 2026-10-14 — implementation plan

Read the course proposal, implementation brief, existing memory-mapped PLY reader, installed Android XR permission/camera/anchor documentation, and Google Extensions changelog and image/passthrough samples. Preserve the configured package versions and Unsafe compatibility plugin. Do not access HoloLens session directories.

1. Implement resumable bounded-memory CPU chunking, QEM LOD generation, GLB export, manifest, previews and independent verification. Process and verify Region A first.
2. Configure Unity through the CLI and Editor APIs, import interaction samples, implement the twin coordinate adapter and budgeted tile loader, and verify in the simulator.
3. Build the Swiss token/prefab system, view controls, manual/marker alignment, persistent anchors and annotations. Test coordinate round trips and persistence.
4. Build the Android APK and process Region B; document results, installation and the two device-only checks. Commit milestones on main.

Initial observations: repository has no commits; CLI cannot yet see an Editor instance from the restricted shell; adb daemon startup needs investigation. No headset result has been obtained. Google Extensions 1.4 removed its generic image provider, but retains marker and QR support via its sample's reference-image library conventions.

All device performance, passthrough, physical marker alignment and anchor relocalization results remain **unverified** until measured on a connected headset.

### Pipeline tooling milestone

- Implemented transactional PLY batches, per-cell compact NPZ, bounded QEM runs, normalized byte vertex-colour GLBs, manifests and top-down previews. Origin is `[20,0,0]`; glTFast's X reflection is corrected once by a 180° Y adapter.
- Four Python tests pass: asymmetric coordinate/handedness round trip, degenerate/duplicate removal, small real PLY end-to-end plus resume, and quadric reduction with finite colours. Independent trimesh verification passes on the synthetic integration fixture. Full Region A verification remains pending processing.
- Official Inter 4.1 archive downloaded. A4 marker sheets generated and independently decoded with OpenCV: ArUco 4×4_50 ID 0 and QR `TWIN-01`. The 150 mm physical symbol size is encoded at 300 dpi; the QR test uses camera-scale resolution.
- Design conflicts resolved in favour of the brief's legibility and contrast requirements: body text 21 mm at 1 m; ink text instead of muted text. See DESIGN.md.
- adb service works outside the restricted shell; `adb devices -l` reports **no devices**. Unity CLI reports the existing 6000.3.26f1 editor ready on port 7800 when run outside the restricted shell. No project settings changed yet.

### Real-scan processing findings

- Read all 384,836,269 source faces without loading the complete mesh. Region A retained 131,695,328 faces in 45 centroid cells; largest cell 7,249,920 faces. Original chunking/compaction run measured peak working set 977,002,496 bytes, below 8 GB.
- Pure QEM stalled on disconnected scan fragments, including at LOD0 on some tiles. Added bounded adaptive fragment welding followed by QEM; actual tolerances are recorded per tile/LOD. Caps 80/160/320 mm for LOD0/1/2. This is a documented deviation from 1 mm-only preprocessing, necessary to enforce the requested triangle targets on this scan, and needs visual inspection. No accuracy result is inferred from the tolerance.
- Stopped only our identified pipeline processes and resumed from their completed checkpoints while fixing this. The unrelated background processes and HoloLens download directories were not touched. All four Python tests pass after the fix.
- Follow-up controlled experiment identified arbitrary face-batch cuts as the main cause of the fragmentation. Complete-tile QEM on the 6,331,253-face cell produced 70,471 triangles in 78.3 seconds at 2,570,227,712 bytes peak working set, with only the original 1 mm weld; lower targets also succeeded. Switched to whole compact tiles up to 8 M faces, with spatial median splits only above that limit. Preserved the old experimental reductions outside the runtime output and restarted the affected simplification stage. Tiny boundary cells use a 64-triangle lower-LOD floor rather than dropping disconnected valid surfaces.

### Region A verified

- 45 tiles, 135 GLBs: independent trimesh verification **PASS**, including normalized uint8 COLOR_0, triangle counts, byte sizes, bounds, finite geometry, safe paths and LOD reduction.
- LOD0: **1,463,812 triangles / 29,612,000 bytes**. LOD1: **364,520 / 7,534,492 bytes**. LOD2: **86,618 / 1,895,084 bytes**. All region and per-tile budgets pass.
- Two-worker simplification observed combined peak working set **4,519,534,592 bytes**. Final maximum adaptive weld 5 mm / 80 mm / 160 mm for LOD0/1/2. Most LOD0 tiles use 1 mm. Preview visually retains hall outline, columns and the rotunda to the west; low-LOD scatter preview is sparse by construction and is not a surface-accuracy measurement.
- Five Python tests pass. Unity pre-change baseline: zero compile errors, zero console errors/warnings and zero Android OpenXR validation issues. Required Google features enabled, duplicate Google meshing disabled.

### Application implementation and automated checks

- Implemented bounded asynchronous GLB streaming, LOD2 collision surfaces, original-frame coordinate conversion, three view modes, global blend/style shaders, marker/QR alignment, two-hand yaw/translation, floor/height controls, persistent-anchor APIs with JSON fallback, and transactional annotation editing/export.
- Imported XRI Starter Assets, Hands Interaction Demo and XR Device Simulator; XR Hands visualization and Google tracking/passthrough samples remain reference assets. Only Main is in the build scene list.
- Created Inter SDF assets, shared DesignTokens/materials, a reusable PanelBase and surface AnnotationMarker. Main and prefabs are authored through Unity Editor APIs, never by editing asset YAML.
- Latest runtime and Editor compilation: **0 errors / 0 warnings**. Android OpenXR validation after render-settings changes: **0 issues**. Six Unity tests pass: asymmetric glTF handedness, aligned coordinate/normal/quaternion round trip, annotation restart/edit/delete ID behavior, and three unsafe-path rejection cases. Evidence saved under `docs/evidence/`.
- Simulator testing caught a MaterialPropertyBlock constructed during serialization and a Settings reference unloaded by NewScene. Moved the material block allocation to main-thread use, reload required assets after scene creation, and added a Settings fallback. Physical marker tracking and Android anchor restoration remain untested.
- Region B revealed small disconnected boundary remnants that cannot meet per-tile ratio targets within the bounded welding tolerance. Preserve at most 1,024 excess triangles per tile/LOD (or the existing 2% tolerance), record the exact excess, and retain hard total-region budgets. The independent verifier checks this declared exception. Partial tiles are recomputed on resume so reported welding tolerances remain accurate.

### Final simulator and visual verification

- The only enabled build scene is `Assets/_TwinInspector/Scenes/Inspector.unity`. The reusable builder and simulator helper use the same scene. Google Editor streaming auto-start is disabled so an absent headset does not interfere with local simulation; Android tracking features remain enabled.
- Final simulator run: **45 loaded tiles, 882,999 resident triangles including collision geometry, zero pending loads and zero tile failures**. The initial unaligned pose now places the viewer in the open hall, looking west in the Editor. Scanned back faces accept annotation rays, with annotation normals facing the viewer.
- Runtime smoke checks passed: all three modes, global blend, manual nudge and height lock, simulated marker/cancel, annotation create/select/retype/reload/delete, JSON and CSV export. The visual suite also verified actual LOD2 collider hits and alignment JSON save/restore. Temporary QA annotations were removed after capture.
- Inspected six running panel captures and the hall view. Corrected a clipped view-mode label, slider knob shape, incomplete visible list row, and clipped tool-strip label. The final contact sheet and hall view are in `docs/images/`; all imagery is rendered by Unity from the running implementation.
- Final Editor compilation: **0 errors / 0 warnings**. Six EditMode tests passed again in 0.54 seconds. Android OpenXR validation: **0 issues**. The CLI console history retains a resolved earlier QA raycast exception; the final live Unity console reports zero errors/warnings.
- Paused only the identified Region B worker to give the first Android build sufficient RAM. Tile checkpoints are retained. On this 16 GB machine, simultaneous full Unity recompilation and mesh reduction caused paging; run large build and reduction stages sequentially.
- Device results remain unavailable: no authorized headset is connected. No device FPS, permission-prompt, passthrough, physical marker, controller/hand interaction or persistent-anchor relocalization result is claimed.

### Android build compatibility

- The first full Vulkan/ARM64 IL2CPP compilation reached Gradle packaging. Both installed XR packages injected `android.software.xr.api.spatial`, with versions 1 and 3, into the same generated library manifest; Gradle rejected the duplicate feature. OpenXR Project Validation does not detect this package overlap.
- Added post-generation normalization of duplicate XR features, permissions and native-library declarations, preserving the highest feature version and required capabilities. The package versions and Unsafe compatibility assembly remain unchanged.
- Unity became unresponsive after the confirmed Gradle failure. Restarted only the task's Editor and restored the two AR Foundation simulation assets from its temporary build folder, preserving their contents and GUIDs. Native compiler outputs and downloaded dependencies remain cached for the retry.
- Independently inspected the Android stripped assembly: all nine JSON DTOs retain public fields and default constructors. The installed Android XR documentation confirms the runtime CPU/GPU metric names used by PerfHud.
- Recovery UI inspection could not proceed because Computer Use app approval timed out. Preserved the scene backup under `work/scene_recovery_20261015` and reopened via the Unity CLI in batch mode. The normalization fixture passes, including idempotence and retaining spatial API version 3. Fresh compilation has no errors and Android OpenXR validation remains at zero issues.

## 2026-10-15 — APK verified

- Pipeline build `build_6d7aa554b87d`: **Succeeded**, **0 errors**, 1 expected warning that the Pipeline Editor control service is disabled in player builds. The cached retry took 294.808 seconds. Final Android OpenXR validation: **0 issues**.
- APK: `Builds/TwinInspector-0.1.0.apk`, **55,348,562 bytes**. SHA-256: `58b22bb4d9828fc6d6a2c5e697d46c4eac9cc21c0bb83613a9f6a635e7d80ae6`.
- Verified ZIP integrity, ARM64-only native libraries and IL2CPP, application `com.mrtwin.inspector` version 0.1.0, GameActivity launch, min SDK 25 / target SDK 36, and required camera, scene-understanding and hand permissions. The XR packages also declare their OpenXR and eye-tracking capabilities.
- The APK contains exactly **45 Region A LOD2 GLBs**, with hashes matching their source files, and no higher-detail GLBs. The complete bundled fallback is **1,944,771 uncompressed bytes**. The build report's aggregate size includes intermediate files; it is not the APK size.
- Final `adb devices -l`: **no devices attached**. Installation, headset launch, permissions, FPS, physical marker registration, hand/controller behavior and anchor relocalization remain unverified. The exact device acceptance sequence is in README.
- Closed the verified batch-mode Editor normally to release memory. Preserved Unity's generated recovery scene outside the project under `work/scene_recovery_assets_20261015`. Resumed Region B with two workers and an enforced combined 8 GB working-set limit. Rebuilt boundary tile `x-1_y-6` from source so its actual 80 / 160 / 320 mm cleanup caps and retained fragments are recorded accurately.


## 2026-10-15 — v1.1 interaction and spatial UI

- Added `InputRouter` for active XRI ray hits and abstract Select/UI Press, with a direct screen-space mouse fallback when no HMD is tracked. Annotation placement and two-hand registration no longer depend on an active controller transform. Optional controllers use trigger confirmation.
- Authored four inspection rays alongside the hand/controller modality groups, retaining XR Hands tracking, pinch action readers and poke interactors. Rebound sample poke/system-gesture suppression to the new rays. Disabled sample locomotion and simulator defaults, stripped controller mesh renderers, and suppressed every sample beam renderer.
- Added Editor flight (RMB yaw/pitch, WASD, vertical E/Q or Space/Shift, Alt boost, wheel speed), direct mouse UGUI and annotation clicks, keys 1–4, M and Tab. The corner key hint appears only with PerfHud.
- Added two-hand pinch world-drag in Twin mode. Tracking-space samples move XR Origin with inverse translation/yaw while preserving floor height; ManualAlignment still moves TwinRoot. UI, active annotation placement and registration suppress roaming.
- Replaced the strip's panel-relative position with a separate world anchor: 0.55 m ahead, 22° below eye level, 25° heading comfort cone and 150 ms ease-out. Palm-up uses the left XR Hands palm pose. Full-height square paper/ink cells use 1 mm shared borders and Inter Medium uppercase labels with 6% tracking. Replaced sample rays with an 8 mm ink/accent reticle and paper outline.
- Actual Input System QA passes mouse clicks on all four tools, screen-ray annotation creation, keys 1–4, marker M, Tab, RMB rotation/forward flight, zero roll, vertical E and cursor unlock. A 15° look leaves the strip stationary; 50° recenters it. QA annotations are deleted afterward. Eight Unity tests and eight Python tests pass. Android OpenXR validation reports zero issues.
- Region B baseline completed: 172 tiles, 3,964,188 LOD0 triangles / 80,385,404 bytes. Its old boolean fragment allowances are interpreted as their exact bounded counts by the independent verifier; no threshold was relaxed. All 516 GLBs pass geometry/budget checks. This baseline has not been regenerated for the new seam policy.
- The independent source-edge audit of old Region A tile x2_y0 found missing boundary edges at all LODs, with maximum nearest-vertex displacement 0.365 / 0.548 / 2.330 m. v1.1 now pins all open edges at every QEM pass and removes subsequent welding. The exact boundary policy invalidates old reduction checkpoints. Region A regeneration and complete exported-edge verification passed; results follow below.


### v1.1 geometry acceptance

- Rebuilt all 45 Region A tiles with exact source open boundaries at every LOD. Totals: LOD0 **1,293,355 triangles / 29,710,628 bytes**; LOD1 **820,558 / 20,264,836**; LOD2 **815,667 / 20,169,364**. The LOD0 budget passes. Lower LOD ratios are intentionally constrained by pinned source edges; no destructive welding is used to force a target.
- Independently checked all **135 exported GLBs**: **zero missing source boundary edges**, maximum coordinate displacement **0.00000190735 m**, attributable to float32 export rounding. The proof is bound to exact GLB SHA-256 digests; stale proofs are rejected. Geometry, colour accessors, bounds, sizes and budgets pass `verify_tiles.py`.
- Activated the result at `work/twin/HGE_2022-02-06/region_a`; retained the previous dataset as `region_a_v10`. Mixed LOD neighbours share the same preserved source boundary.
- The fallback contains **32 complete nearby Region A LOD2 tiles**, **14,048,147 total bytes**, below the 15 MB limit. The complete 45-tile dataset remains external. The selection is recorded in the demo manifest.
- A Windows progress-file reader briefly blocked telemetry-file replacement. Memory-limit enforcement now precedes telemetry publication, retries transient sharing locks and survives publication errors. A scoped watchdog guarded the ongoing run; the conservative two-worker peak bound from per-worker peaks plus parent allowance is **5,434,110,976 bytes**, below 8 GB. Added a regression test for the sharing-lock retry.


### Final viewport refinements

- Visually verified the red/paper reticle on an actual collider hit and the disc/leader/label annotation on regenerated geometry. Corrected the reticle ring winding so its visible face points toward the viewer.
- Technical view previously relied on a second derivative of a reconstructed normal, which produced a flat blue silhouette in the actual capture. Added light-independent surface relief and grazing-angle edge contrast, retaining the monochrome tint and leaving Colour view unchanged.
- The first Android v1.1 build exposed an Android-only obsolete `PermissionDeniedAndDontAskAgain` subscription. Removed it; Unity uses `PermissionDenied` as the fallback, as documented in its [permission callback reference](https://docs.unity3d.com/ja/6000.0/ScriptReference/Android.PermissionCallbacks.PermissionDeniedAndDontAskAgain.html). Final build results follow below.
- With the complete new Region A active, the loader prioritizes 29 tiles at the initial view, **1,199,332 resident triangles including collision geometry**, zero load failures and no pending loads. It stays within the 1.2 M streaming budget and changes the selected tiles with the viewer.

### v1.1 final build and acceptance

- Final Android build `build_95cb8c8ceb95`: **Succeeded** in **192.020 seconds**, **0 errors**, **0 warnings from TwinInspector scripts**. The sole build warning says the Pipeline Editor control service is disabled in Player builds because no runtime control configuration is present. Post-build `recompile_status` completed without errors; Android OpenXR validation reports **0 issues**.
- Rebuilt `Builds/TwinInspector-0.1.0.apk`: **66,014,471 bytes**, SHA-256 **23e08596c75b053ca28634cab7a8bb326e3bec14d3c6d08608fa80f21ff2b189**. Verified ZIP CRC, ARM64 IL2CPP, GameActivity, required camera/scene/hand permissions and preservation of all nine JSON data types through Android stripping.
- The APK includes exactly **32 LOD2 GLBs**, each matching the regenerated source hash, no higher-detail GLBs, and **14,048,147 bytes** of uncompressed fallback data. The full 45-tile Region A remains available externally; lower LOD targets yield to exact boundary preservation.
- Acceptance evidence: **8/8 Unity tests**, **8/8 Python tests**, additional seam-proof tamper regression, actual queued mouse/keyboard Play-mode checks, all 135 Region A exported-edge checks, and seven hall/panel captures plus reticle and annotation close-ups. See `docs/evidence/` and `docs/screenshots/`.
- Final `adb devices -l` remains empty. Physical Galaxy XR pinch/poke, palm anchoring, controller pickup, world-drag, marker tracking, anchor relocalization and device frame rate require headset acceptance; no hardware result is inferred from Editor tests.

### Shared APK for teammate testing

- At the owner's request, added the verified `Builds/TwinInspector-0.1.0.apk` to the private GitHub repository and linked it from the README. Its 66,014,471 bytes are below GitHub's 100 MiB Git-file limit. This is an explicit exception to the original build-output exclusion; all other build outputs and external data remain ignored.
- The binary and SHA-256 are unchanged from the accepted v1.1 build above. Android package version remains 0.1.0; application source is commit `55d82ce`. Repository access is required to download it. Physical headset verification remains outstanding.

### Panel docking improvement

- Settings and all tool pages now sit centered 24 mm above the four-cell strip at the same depth. They share a world anchor and the 150 ms comfort-cone recenter, so the panel stays close to the buttons without becoming a head-locked HUD.
- Palm mode moves only the compact strip. The full panel keeps its world pose; opening a page from the palm summons a reachable world panel, and lowering the palm restores the shared layout. Annotation placement still hides the panel. Feedback toasts appear above the panel and do not cover the tool buttons.
- Compilation passes with **0 errors and 0 warnings**. Actual queued mouse/keyboard checks pass tool-page clicks, the opacity slider, annotation placement, flight and shortcuts. Layout checks confirm the 24 mm gap on Setup, Mode, Align, List and the annotation picker, no motion within 15°, and shared recenter after a 50° turn.
- Simulated palm transitions through the production spatial update confirm that the full panel does not follow hand motion, opening a page recenters it, and returning to world mode restores the gap. Physical palm tracking has not been re-tested for this patch. Refreshed screenshots include `docs/screenshots/panel-docked.png`; detailed evidence is in `docs/evidence/panel-dock.txt` and `desktop-v11.txt`.
- Android build `build_62e2c7ae021f` from application source `5dc7fd7` **succeeded** in **608.283 seconds**, with **0 errors** and only the existing Pipeline Editor-service warning. Post-build compilation is clear and Android OpenXR validation reports **0 issues**. The stripped Android assembly contains the new docking methods and retains all nine JSON data types.
- Updated shared APK: **66,012,611 bytes**, SHA-256 **82b1fcb4efe99a5268388bb246c8facdafbc0ac3a6987dbb03bd5aaf64602fde**. ZIP integrity, ARM64 IL2CPP and all 32 bundled LOD2 hashes pass; fallback size remains 14,048,147 bytes. Install over the existing app with `adb install -r` to retain saved data.

## 2026-10-15 — v1.2 architectural inspection and accessible spatial controls

- Kept the existing scene, packages, Android identity, loading budgets, coordinate frame and saved-data schemas. Application version is now **1.2.0** (Android version code 2); the tracked delivery filename remains `Builds/TwinInspector-0.1.0.apk`.
- Technical rendering caches adjacency, area-weighted normals and bounded concavity per loaded mesh/LOD. Shared edge quads expand in stereo screen space to a roughly one-pixel Ink core with an anti-aliased footprint; coplanar noise and unpaired chunk-cut edges are omitted. Measured vertices are unchanged. Original-frame 0.5 m contours and the existing datum grid share the alignment-aware coordinate matrix. Colour rendering remains available. No scan processing was rerun.
- Added an optional Overlay Lens with 0.5–5 m radius, 20% boundary falloff and 150 ms hold/fade. Its solid inner region writes depth; a shared non-depth-writing shell handles the soft boundary. Outside geometry is clipped in fill, edges, contours and grid. UI capture preserves the last center. Near/far screenshots demonstrate different apparent footprints of the same physical radius.
- The numbered Swiss strip and pages share the existing 24 mm dock. Either hand can summon it with a qualified, re-armed palm gesture and then operate it. Preferences persist handedness, sound and volume. Active, hover, press and disabled states are distinct; geometric type icons retain their identity under selection. Bundled Inter digit advances and required symbols are retained during player builds.
- One adaptive position/quaternion filter drives each actual XRI ray; the existing continuous input readers feed ownership and the 0.4/0.3, 150 ms pre-pinch lifecycle. Single-hand fixed-reference alignment, transition-safe two-hand alignment, one-hand Roam controls and automatic return to the physical comparison frame share the existing router. Roaming suspends anchor following without changing saved registration.
- Annotation anchors and persisted normals stay fixed. Separate billboard glyphs meet 1.5° at 10/20/30 m, independent selection targets meet 2°, and labels use their own text scale. Picking uses stable angular ranking and building occlusion; enlarged colliders are unnecessary. The reticle scales to 0.35° and contracts continuously. Cached, zero-ended procedural hover/confirmation clips accompany accepted actions, with complete visual feedback when muted.
- **16/16 Unity tests pass**, including coordinate consistency, angular sizing, crease discrimination, pinch cancellation/re-arm and single-hand ownership. Full production-XRI synthetic workflows pass independently for left hand, right hand, left controller and right controller: summon, preferences, comparison, Lens, alignment/save/reload, simulated marker confirmation, roaming/return, creation/retyping, list drag/selection, deletion and export. These fixtures supply tracked poses/continuous values; they do not establish physical tracking.
- Actual Editor captures are in `docs/screenshots/v12-*.png`. Lens UI hold/no-hit fade, live alignment and LOD movement checks pass. The external view settles at 29 tiles / 1,199,332 source-plus-collider triangles; the packaged demo loads all 32 tiles / 1,133,706 triangles with zero failures. Packaged-demo mode switching, annotation save/reload and JSON/CSV export pass. The rendering cache adds edge geometry without changing the existing streaming budget; hardware rendering cost remains unmeasured.
- Final rendering checks compare the same camera at 100% and 75% render scale. Stroke width uses output dimensions, with explicit XR eye-texture scale compensation. A synthetic constant-height datum plane stays lightly shaded; it does not turn into a filled contour. All four shaders report zero compilation messages. The final unattended desktop run passes flight, mouse UI, direct annotation placement, shortcuts and the 24 mm dock checks; a fresh packaged-demo run reports zero Editor console errors/warnings.
- Selected and hovered annotation labels have explicit canvas priority over ordinary labels. Controlled overlap captures verify that emphasis stays readable while the geometric type identity and physical anchor remain unchanged.
- Final Android build `build_c4587f016d7d` **succeeded** in **258.404 seconds**, with **0 errors** and the existing warning that the Pipeline Editor control service has no player runtime configuration. Post-build compilation reports **0 errors / 0 warnings**; Android OpenXR project validation reports **0 issues**. The APK retains `com.mrtwin.inspector`, GameActivity, ARM64 IL2CPP and all nine JSON data types after stripping.
- Delivery APK: **66,366,495 bytes**, SHA-256 **bf4e2daafa8afc507413752684df6590251254ec5eac60e537de70de593e6030**. ZIP integrity and exact hashes of all 32 packaged LOD2 tiles pass; fallback data remains **14,048,147 bytes**. Production dataset settings are restored and verified in the APK. Application source, generated assets, evidence and APK are recorded in commit `7cd4f90`.
- Final `adb devices -l` is empty. Installation/launch, physical left/right hand and controller tracking, near poke, both-eye output, runtime OpenXR logs, marker/anchor relocalization and headset performance remain **unverified**. Neither the 72 FPS minimum / 90 FPS target nor the 300-draw-call budget is claimed from Editor measurements.

### Repository documentation

- Added an illustrated repository README with the inspection workflow, Editor controls, APK installation, release checksum and verification status. Existing Editor captures show the dock, Colour/Technical views, Lens and annotation controls. The project README remains the detailed build and data guide.
- The documentation update leaves the verified v1.2 application binary unchanged.

## v1.3 autonomous implementation — 2026-10-22

Plan: (1) geometry/schema/localisation foundations; (2) device and simulated reality sources; (3) bounded geometry diff engine; (4) candidate patches and review UI; (5) refinement export and evaluation; (6) guide and four languages; (7) bounded MobileSAM integration; (8) diagnostic probes; (9) complete validation, Android build and publication.

Baseline: main 80b0ca3, implementation branch v1.3, brief committed e68ddfb. Python mr imports numpy/trimesh. Unity 6000.3.26f1 started by this run. `adb devices -l` returned only `List of devices attached`; all device behavior remains unverified. The authoritative numbered stages in PROMPT_TwinInspector_v1.3.md govern gates for features implemented so far; Android builds at Stages 5 and 9. Fixture separation is interpreted between independent edits (the moved object's own removal/addition are necessarily 0.7 m apart).

Stage 1: collision meshes stay CPU-readable; lifecycle notifications track collision-set changes. Optional annotation regions preserve the original frame and IDs, legacy files upgrade on save. PCA/convex-hull geometry, invariant CSV and OBJ writers, English resource strings and persistent preferences added. Multi-tile regions may include optional `additional_triangles`; the required primary triangle reference is unchanged. Memory measurement and validation follow below.
Stage 1 validation: 22/22 EditMode tests pass (16 original + 6 new), zero current compile errors/warnings, zero OpenXR Android issues. Initial test-assembly Newtonsoft reference error was repaired with an explicit precompiled reference; CLI history retains that resolved error, while live console groundTruth is zero. Evidence: tests-stage1-v13.json and compile-stage1-v13.txt.

Stage 2: AR Foundation 6.6 meshInfosChanged source and deterministic Editor source implemented. Missing GLB normals are generated before snapshotting. Real Region A produces 69 chunks and 815,253 triangles after fixture edits; every chunk is readable, on layer 9, and at most 20,000 triangles. Loaded collision CPU positions/normals/indices require at least 15,264,348 additional bytes for 29 loaded tiles (excludes overhead/other channels); total Unity allocated memory at this checkpoint 802,172,710 bytes. Fixture: e1 (9.98,8,0.6), e2 (15,10,0.45), e3 from (9.98,15,0.4) to (10.68,15,0.4), noise sigma .02 seed 1303. Validation checks retained-triangle intersections and coverage; see source-v13.txt. The coalescing contract test exposed Unity's fake-null collider semantics; replaced ?? with Unity's explicit existence test. Pure sampler, cluster and candidate contract helpers were added alongside these tests in preparation for Stage 3.

Stage 3: bounded RaycastCommand/OverlapSphereCommand work with later-frame completion, immutable worker clustering, queue coalescing, version/generation checks, geometric floor/ceiling filtering, persistence, one-to-one Changed pairing and persisted dismissal spheres. A real QA run found a streaming-boundary ambiguity: expanded loaded AABBs also cover parts of unloaded neighbor tiles. Samples in the expanded bounds of an unloaded tile are now conservatively unknown. This additional coverage guard removes false New candidates without using simulator IDs or fixture labels. Initial removal on a thick column crossed tile boundaries and fragmented; final fixture uses e1 (12,0,.6), e3 (34,19,.4) -> (33.3,19,.4), retaining e2 (15,10,.45). The fixture validator still requires >=50 intersected triangles. Initial run before the guard is retained in the work history; final metrics and counts are in diff-engine-v13.txt. All planted edits found; Changed members hidden and target within .5m. Batched triangleIndex verified in a real MeshCollider query; no synchronous fallback is required.
Stage 4: candidate meshes, hollow glyphs, combined angular selection, confirmation/dismissal and Diff controls passed real Input System mouse clicks through the production UI. Confirmation round-trips its region; dismissal remains suppressed after a complete re-evaluation. Global patch geometry is capped at 50,000 triangles. Screenshots v13-candidates, v13-picker-candidate, v13-list-candidates and v13-diff-toggle captured from Play mode; the candidate picker image was visually inspected. diff-v13.txt records assertPatches=False. Guide/language destinations are completed in Stage 6; device gestures remain unverified.

Stage 5: asynchronous export snapshots the current scene mesh and writes nearby New/Changed triangles as bounded, twin-frame OBJ patches alongside JSON and CSV. The repeated UI QA now passes with assertPatches=True and verifies the confirmed New patch contains vertices and faces. The standard-library evaluation tool reports type-aware and type-agnostic one-to-one metrics; 11 Python tests pass. The example evaluates one confirmed New annotation against three fixture targets (precision 1, recall 1/3, error 0.097 m); it is not a full-detection benchmark. Narrow linker preservation keeps all 13 JSON DTOs in the stripped Android assembly.
Stage 5 interim Android build build_83952a875be2 succeeded in 934.227 seconds: zero errors, only the existing Pipeline editor-service configuration warning. APK 66,813,063 bytes, SHA-256 e05a3aa87853ccf7503618d24910209876e2d03ab45a1fb03218aa491144cde1; ARM64 IL2CPP, version 1.3.0 / code 3 and all 32 bundled LOD2 tile hashes verified. The interim binary is retained locally until the Stage 9 final build replaces it. This checkpoint includes guide work prepared during compilation; final evidence will cover the complete release tree.

Stage 6: six-card first-launch/reopenable guide, persistent runtime language selection, semantic resource keys and generated atlas character coverage. English and German terminology reviewed by the implementation agent against the brief glossary; no human language review is claimed. French and Italian are machine translated, unreviewed. All four languages render 20 page/card states with zero overflow, missing keys or missing glyph warnings. Initial checks caught three 24 mm slider labels too tall and two German guide sentences using three lines; corrected to 19-point labels and shorter full sentences. Button/row auto-size minimum 16, strip minimum 12. Guide first launch, five Next actions, Done, reopen and Skip pass in English and German; screenshots visually inspected. All 30 Unity tests pass, current compile errors/warnings and Android OpenXR issues are zero. A transient Windows file mapping lock on old setup.txt affected only evidence writing after assets were saved; the builder now writes setup-v13.txt and rerun succeeded. Diff can safely release its completed work on disable for isolated UI inspection. Physical tracking remains unverified.

Stage 7: installed Unity Inference Engine/Sentis 2.6.1 (assembly Unity.InferenceEngine), with its required app-ui 2.2.4 dependency; no existing package version changed. Package 2.6.0 first reported missing Hub authentication, but official 2.6.1 installation succeeded. CPU-only pinned MobileSAM export passed ONNX checking and ONNX Runtime validation on the permitted NavVis column image (nonempty mask, predicted IoU 0.979965; this is confidence, not measured accuracy). Serialized encoder 27,899,484 bytes and decoder 20,517,020 bytes load successfully; SHA-256 manifest, provenance and Apache license are committed externally. Temporary ONNX import assets were removed through AssetDatabase before building. The full dynamic decoder imports; low_res_masks is sampled bilinearly, with no Resize workaround.

SAM's explicit prototype path captures a colour-only twin render, schedules the encoder iterably, decodes, back-projects accepted mask samples and preserves the annotation type. Initial coarse-triangle expansion and adjoining angled surfaces caused a 36–48 degree normal error. Regions now fit accepted grid samples, reject >0.5m discontinuities and additionally reject normals >30 degrees from the prompt (two-sided sign-independent). This intentionally yields a conservative visible surface patch, not a guarantee of complete semantic-object coverage. A verified vertical column and wall now pass area, normal and prompt-containment tests (0.5413 / 4.2603 m2, 0 / 5.42 degrees); page-close cancellation and external-model integrity pass. The first proposed wall fixture hit a sloping surface and was replaced with a measured vertical wall, with an explicit vertical-normal assertion. A teardown regression found while stopping Play mode was fixed by guarding destroyed roots in DiffEngine.RebuildVisible.

**Stage 7 release gate: SAM disabled by default (`objectPickEnabled=false`).** The package's first GPU dispatch blocked the Editor for 30,070.55 ms (33,127.6 ms total); an earlier cold attempt hit the 45-second timeout. Subsequent functional runs were 468.7 / 659.0 ms total, but encoder scheduling peaks 4.88 / 23.77 ms and decoder scheduling 10.15 / 38.23 ms still fail the strict frame budget. ScheduleIterable cannot preempt one layer/driver compilation. The bounded integration effort therefore uses the brief's optional-feature fallback: retain tested code, models and re-enable instructions, hide the action in the release, and continue all other delivery work. Sampled Unity allocations do not include complete GPU-driver memory, so the 400 MB target is not claimed. Device performance is unverified. URP 17.3 warns when setting built-in stereoTargetEye; the capture now uses its source-verified standalone SingleCameraRequest path without additional camera data or an XR pass, avoiding that unsupported setter. Evidence: sam-export, sam-serialize, sam-performance, pick and pick-cancel-v13.

Stage 8: added a disabled AROcclusionManager to the viewer through ProjectBuilder and an opt-in DeviceProbes service. Depth subscribes for one frame, logs texture property ID/name, dimensions/array depth/format, descriptor support, FOVs, poses, near/far and a disposed CPU-image attempt, then disables the manager; no-frame timeout is eight seconds. Camera2 enumerates IDs and characteristics without opening a camera; AndroidJavaException/SecurityException is logged. Diagnostics retains its 120 mm readout with a short localized status and three 144 mm actions. Both production UI buttons return exactly "Editor: probe unavailable" and leave occlusion disabled. Physical descriptor contents and camera access remain unverified. Tests-stage7-v13 also covers the combined compiled probe code: 32/32 pass, current compile errors/warnings and Android OpenXR issues zero.

Stage 9 regression: the unchanged single-hand workflow exposed a list interaction race after two successful modalities: a background candidate update destroyed the ScrollRect during a pinch drag. InspectorUI now coalesces background diff refreshes until the pointer leaves and the held input ends, with a 0.5-second idle margin, and preserves the scroll offset. Explicit page actions still render immediately. A production Input System regression verifies hovered and held controls survive, refresh resumes after release, and the scroll position persists (`list-refresh-v13.txt`). The original v1.2 input scripts remain unchanged. Current localisation coverage is 21 page/card states in each of four languages, all zero overflow/missing-key counts, with zero missing-glyph warnings.

The final Android metadata audit initially included SamModels' compiler-generated async state machine among nested DTO classes and incorrectly required a parameterless class constructor on that struct. The verifier now excludes types marked CompilerGeneratedAttribute while continuing to check every declared JSON DTO, public field and default constructor. This fixes the audit scope without changing runtime code or relaxing preservation checks for data contracts.


### v1.3 final verification — 2026-10-23 (Europe/Paris)

Final Android build `build_0defc2fd1512`: **Succeeded**, 1431.269 seconds, 0 errors. **354 build warnings**: 353 from the installed Inference Engine shader sources (320 ConvGeneric unsupported-variant warnings plus 33 pixel-shader warnings), and one existing Pipeline Editor control-service warning. Basename-only ConvGeneric messages were checked against the installed package source; no warning originates in TwinInspector scripts. Full messages and the classification are retained in build-v13.json / build-warnings-v13.json. These package warnings are not suppressed or claimed harmless; SAM remains disabled and device evaluation is outstanding. C# compilation is clean, Android OpenXR validation has zero issues, and all 32 Unity / 11 Python tests pass. The current console reports zero errors and 34 warning entries; historical CLI entries from repaired development errors are not current errors.

APK: `TwinInspector/Builds/TwinInspector-0.1.0.apk`, **77,210,373 bytes**, SHA-256 **3d8ddab95b8afadd32b939e8595b0bf6e0a4e0e75416931e0b29384342297824**, version **1.3.0**, code **3**, package `com.mrtwin.inspector`. ZIP integrity, ARM64 IL2CPP, exact hashes of all 32 packaged LOD2 tiles and all 14 JSON DTOs after stripping pass. The serialized SAM weights are external, with no temporary model imports in Assets and no model files in the APK. The filename remains unchanged for deployment-script compatibility.

The table distinguishes implementation evidence from physical acceptance. “done” does not establish headset behavior or device performance.

| Brief §0 | Status | Evidence under `docs/evidence/` |
|---|---|---|
| 1 Geometry diff engine | done; device behavior unverified | diff-engine-v13.txt; tests-v13.json |
| 2 Deterministic Editor reality | done | source-v13.txt; diff-engine-v13.txt |
| 3 Candidate review, confirm, dismiss, toggle | done | diff-v13.txt; list-refresh-v13.txt |
| 4 Persistent region annotations / v1 compatibility | done | tests-v13.json; diff-v13.txt |
| 5 Scene-mesh OBJ refinement exports | done | diff-v13.txt (assertPatches=True) |
| 6 Six-card guide | done | guide-v13.txt |
| 7 Four languages and layout | done | strings-v13.txt; tests-v13.json |
| 8 SAM object picker | blocked (model-runtime dispatch exceeds frame budget); release flag false | sam-performance-v13.txt; pick-v13.txt; pick-cancel-v13.txt; release-config-v13.txt |
| 9 Diagnostic probes | done; device outputs unverified | probes-v13.txt; build-v13.json |
| 10 Evaluation tooling | done | python-tests-v13.txt; evaluation-v13.md |
| 11 Android build and regression checks | done | compile-v13.json; tests-v13.json; build-v13.json; apk-v13.json; android-metadata-v13.txt; android-json-metadata-v13.txt; desktop/spatial/single-hand-v13.txt |
| 12 Documentation and git delivery | done at release publication below | README.md; ../README.md; DESIGN.md; this log; publication record |
| 13 Physical headset acceptance | unverified (device) | device-v13.txt; ../README.md → Device acceptance run |

Measured Editor results: **0.611 ms average diff main-thread time**, maxima **2,048 rays and 2,048 overlaps per frame** over the final 180-frame sample. All three independent fixture edits found: **2 Missing + 1 New + 1 Changed**, plus **1 other** visible candidate. Paired Changed members are hidden and the New member lies within 0.5 m of its planted target. These are fixture results, not surveyed real-world precision. The saved evaluation example uses one confirmed annotation and must not be read as the engine's overall recall.

Strings: **en 0, de 0, fr 0, it 0** overflows; each language covers 21 page/card states, with zero missing keys and zero missing-glyph warnings. English/German terminology is agent-reviewed against the brief glossary; French/Italian are machine-translated and unreviewed. All four unchanged synthetic XRI workflows pass (left/right hand, left/right controller), as do desktop and spatial regressions. The final background-list-refresh regression passes.

SAM functional prototype: column **468.7 ms**, wall **659.0 ms** warm total time; areas **0.5413 / 4.2603 m²**, normal errors **0 / 5.42°**. Cold total **33,127.6 ms**, including a **30,070.55 ms** single scheduling stall; warm encoder scheduling peaks **4.88 / 23.77 ms**, decoder **10.15 / 38.23 ms**. These violate the 4 ms scheduling target, so `objectPickEnabled=false` is the release default and the button is hidden. Sampled Unity allocations exclude GPU-driver allocations; neither the 400 MB memory target nor device latency is verified.

Stage commits: 1 `3e7bce1`; 2 `e4c659e`; 3 `9671119`; 4 `13129e2`; 5 `4ecc386`; 6 `0adb34f`; 7 `ee2c24d`; 8 `cea8868`; 9 `bf5818d`. Release tag: `v1.3.0`. `gh` is not installed, so the authorized local-merge publication path was used; no pull request was created.

Final `adb devices -l` output:

```text
List of devices attached
```

Open [HUMAN] items, in execution order:

1. **Device acceptance v1.3:** connect/authorize Samsung Galaxy XR, record device model/runtime/build ID/date, install with `adb install -r`, transfer Region A and optionally the external models, launch and grant camera, scene-understanding and hand-tracking permissions. Complete/reopen the guide, inspect German Mode/List/strip labels, then switch back. See the project README for exact install/push/pull commands.
2. Align with a surveyed marker or manually and save. Run Depth probe and Camera probe, pull logs and paste the actual descriptors into this log. Verify physical hands/controllers, near poke, both-eye rendering and anchor relocalization; synthetic inputs do not establish these.
3. Walk the hall for two minutes in Overlay with Diff on. Record whether `Diff chunks=` shows a scene mesh, first-candidate latency, per-kind counts, false candidates, FPS/CPU/GPU and draw calls. The 72 FPS minimum / 90 FPS target and 300 draw calls remain targets.
4. Confirm/retype a known physical change, restart to check its region, dismiss/recompute another, export/pull and inspect JSON/CSV/OBJ on the laptop. Replace the Editor fixture ground truth with surveyed physical changes for evaluation. Timestamp intervals are a proxy, not actual task duration.
5. **Optional SAM evaluation, after the ordinary flow passes:** use an explicitly enabled evaluation build and transfer hash-validated models, select a column and measure cold/warm latency, memory and cancellation. Transferring models alone does not enable the release flag. Do not enable it by default until device scheduling and memory gates pass.
6. Record failures as well as successes under “Device acceptance v1.3”. Human French/Italian language review is still open; those translations remain marked unreviewed.

Implementation decisions and reasons:

- Conservative unloaded-tile coverage exclusion treats ambiguous streamed boundaries as unknown and prevents false New patches without reading fixture labels.
- Optional `additional_triangles` preserves the primary region reference while representing clusters crossing tile boundaries.
- The moved object's own endpoints are exempt from the 3 m independent-edit separation because the required pairing radius is 1 m.
- SAM uses bilinear low-resolution decoder-mask sampling, actual accepted back-projection samples, a 0.5 m discontinuity limit and a 30° normal-coherence guard; this avoids coarse-triangle overreach and yields a conservative visible surface patch rather than guaranteed full-object coverage.
- URP's standalone SingleCameraRequest path replaces the unsupported built-in stereoTargetEye setter, retaining the twin-only colour capture without the obsolete-API warning.
- The package/model runtime fails the frame budget, so the brief's bounded optional-feature fallback is used: code/models retained, SAM disabled, geometric comparison enabled.
- Background diff refreshes wait for idle UI input and preserve scroll position because rebuilding a live ScrollRect interrupts real interaction.
- Deployment is standalone local processing after installation/data transfer; the workstation prepares data and retrieves exports. Continuous PC or server inference is not part of the application architecture, and hardware support/performance remains subject to the above acceptance run.

### Publication record

Stage 9 commit **bf5818d1ce6be3769162b3124ef36220a389b9bd** was pushed to `origin/v1.3`, fast-forwarded into `main`, and published with annotated tag **v1.3.0**. The remote tag object is `7c903982b7d7a850fd482de1d91fbb31ceda5f74`; its peeled commit and `origin/main` both resolved to the Stage 9 commit immediately after publication. GitHub accepted the 73.63 MiB APK with its standard advisory about files above 50 MiB; it is below the project's 95 MB limit. PR: none (`gh` unavailable; local-merge route authorized).

Quoted `git log origin/main --oneline -3`, captured immediately after the release push and before this documentation-only audit commit:

```text
bf5818d v1.3 Stage 9 — verified Android release, interaction regression and acceptance docs
cea8868 v1.3 Stage 8 — bounded depth and Camera2 metadata probes
ee2c24d v1.3 Stage 7 — validated MobileSAM prototype with guarded release fallback
```

This follow-up records the publication proof without changing the tagged application or APK. The final build's Unity-authored preload entries reference the existing XR General Settings and OpenXR Package Settings assets; they are retained. No model asset is preloaded or bundled.

### First Galaxy XR test — 2026-10-24 (Europe/Paris)

The user connected a Samsung Galaxy XR (SM-I610, Android 14 / API 34, build I610UEU2AZF3) and chose to test display and operation in a different room from the scanned hall. The verified release APK updated the existing installation from 0.1.0 / code 1 to 1.3.0 / code 3, preserving application data. Camera, scene-understanding and hand-tracking permissions were already granted. The existing annotations and alignment directories were empty when backed up.

The initial Region A transfer failed with ADB `secure_mkdirs: Operation not permitted` while creating nested tile directories. Explicit `adb shell mkdir -p` succeeded and a single-file transfer verified the workaround. `tools/push_twin.ps1` now creates all tile directories through the shell before the existing sync transfer. The retry transferred 134 files and skipped the already tested file. All 135 device GLBs match local SHA-256 values; the active manifest also matches the locally staged manifest. Versioned paths and manifest-last activation remain intact.

After restart, the app logged `Manifest A: 45 tiles, demo=False` and `Ready: Region A · external data`. The user confirmed seeing the Guide or numbered 00–05 menu. This establishes startup and visible UI only; hand interaction, both-eye correctness, annotation persistence and exports still require observation. The user was directed to Twin and Colour for the next step. No runtime code or APK changed in this test.

The next user report confirms the hall is visible and pinch clicks work after following the Twin / Colour instructions. A Note creation/list check was then requested. ADB disconnected before its saved file could be retrieved; the last device listing was empty. This does not establish whether the user unplugged USB or another connection issue occurred, nor does it yet establish continued untethered operation. An earlier local log contains an export completion at 08:33:40 (`patches=0`), but the exported files have not been retrieved or validated.

Five initial samples between 08:31:28 and 08:32:09 local time report 43.7, 46.0, 39.9, 38.0 and 40.1 FPS, with reported GPU times 33.88–47.36 ms and 15–32 resident tiles. These are initial operation/loading samples, not a controlled steady-view benchmark, and do not meet the 72 FPS minimum. Refresh requests repeatedly alternate between 72 and 90 Hz as pending loads change; requested refresh is not measured FPS. `Diff chunks=0` in this interval provides no evidence of physical scene-mesh comparison. The unrelated room also prevents a valid new/old-scene accuracy evaluation. SAM remains disabled and external models were not transferred.

Evidence: `docs/evidence/device-first-run-v13.txt`; full session logs, empty-save backups and per-file device hashes are retained locally under `work/device-tests/2026-10-24-v13-082718`. Earlier release-time statements that no device was connected describe that release snapshot, not this subsequent test.

## v1.4 — inspection spaces, Setup entry and Chinese — 2026-10-24 (Europe/Paris)

Developed on macOS with Unity 6000.3.26f1 (Hongrui Wu).

- **Spaces.** `StreamingAssets/twins/spaces.json` lists the inspectable spaces; the former `twin_demo` is now `twins/HG_MainHall`. One id names every copy of a space's data: `twins/<id>` (packaged LOD2), `work/twin/<id>` (pipeline output), `files/twin/<id>` on the headset, and its annotation, alignment and dismissal files. The app asks for a space after tracking is ready; Skip opens `Settings.defaultSpace`. Spaces cut from one scan keep separate storage and are aligned separately.
- **New spaces.** `CAB_MainHall` comes from the cropped `entrance_hall.ply` of CAB `navvis_2022-06-25_11.14.36` (8 tiles, LOD0 295,462 triangles, `datum_z` −4.8 m from the dominant horizontal surface). `HG_E3_Hall` (`--region 16,69,-33,4,-1,8`) and `HG_E7_Hall` (`--region 16,69,16,52,-1,8`) come from HG `navvis_2022-02-06_12.55.11` (28 tiles each; LOD0 861,418 and 679,807 triangles). All passed `verify_seams.py` and `verify_tiles.py`. Cropped meshes have many open boundaries, so pinned borders keep LOD1/LOD2 close to LOD0.
- **APK budget.** HG and CAB are packaged as LOD2 (the dev build measured 89.5 MB). E3/E7 LOD2 would add about 20 MB and exceed the 95 MB limit, so they are transferred with the new cross-platform `tools/push_space.py` and appear greyed out until then. Full data for all four spaces is attached to release `data-2026-10-24`.
- **Pipeline.** `twin_pipeline.py` gained `--mesh`, `--region auto`, `--region-name`, `--origin auto`, `--building` and `--datum-z`; defaults keep existing HG outputs' fingerprints. `package_demo.py` handles any building; `verify_apk.py` checks every packaged space.
- **Setup entry.** A gear cell left of the four tools opens 00 Setup from any view: Space (switch after confirmation: per-space services are torn down and rebuilt), Preferences (Language), Guide, Close. Setup no longer repeats Manual alignment and View modes.
- **Languages.** First run is English (no longer the system language); 中文 joins en/de/fr/it. Chinese is machine translated and unreviewed. Glyphs come from Noto Sans SC subsets (`tools/subset_cjk_font.py`, OFL) added at runtime as fallbacks of the Inter fonts and removed on quit.
- **Editor.** `Settings.editorDataPath` is now `work/twin` relative to the repository (was a workstation `E:` path); the Editor loads `work/twin/<id>` when present. SAM models moved to `files/models` on the device.

Device evidence (Galaxy XR SM-I610, headset clock set to 2026-06-12): CAB Main Hall loaded its 8 packaged tiles and mostly ran at 90 FPS; HG Main Hall loaded full Region A (45 tiles) after the backed-up data was restored; switching HG Main Hall → HG E3 Hall tore down and restarted services but exposed a NullReferenceException when an unpackaged space looked for packaged markers. After the fix, HG E3 Hall loaded its transferred data. The rebuild after the first headset test required uninstalling (different signing key); app data was backed up and restored, and the one CAB annotation was migrated to `CAB_MainHall.json`.

Not verified for v1.4: Unity EditMode tests (not run; new `SpacesTests` and string tests compile), HG E7 Hall and Chinese rendering on the device (reported working by the user, no log evidence), repeated space switching, and APK verification of the final 1.4.0 build.

## v1.4.1 — body-relative dock, pin and palm summon — 2026-10-24 (Europe/Paris)

- **Placement.** The dock (tool strip + panel) follows a saved offset from the estimated body direction (`DockPlacement`): the body direction trails head yaw by a 35° dead zone, so looking at the dock leaves it in place while turning brings it along; position eases with a 120 ms time constant and holds still under an active pointer. Defaults: 30° right, 60 cm, 20 cm below eye height (chosen by the user on the headset).
- **Grab bar.** A short handle under the strip, faint at rest and full when hovered or when a palm is within 15 cm, drags the whole dock along the pointer ray; the drop pose becomes the saved offset (clamped to 40–90 cm, ±45°, −30…+20 cm).
- **Pin and palm.** A pin cell mirrors the gear on the right. Pinned: always visible. Unpinned: a raised palm shows the dock; it fades over 0.5 s after 2 s with no palm up, the head more than 25° from it and no use; never before a space has loaded. Turning the palm gesture off keeps the dock pinned (pin greyed).
- **Pages.** Preferences → Menu position: distance / sideways / height sliders (live), Palm up on/off, Reset, Back. Diagnostics moved to 00 Setup; Preferences' Recenter / back became Back.
- **Text fit.** `tools/check_text_fit.py` measures labels and readouts with the real Inter / Noto Sans SC advances against their layout boxes. It found a truncated "cm" readout (fixed by a 96 px readout), German space-page hints that already overflowed in v1.4.0, and six other strings under a 5% margin; all were shortened.
- Version 1.4.1 (code 5). Tests: `DockTests` cover body-yaw following, home pose, drag offsets and clamping, the hide rule and the forced pin.

Evidence: assemblies compile with 0 errors; 11 Python tests pass; text-fit check passes for 219 strings. The user tested the 1.4.1 build on the Galaxy XR and reported no problems; no Unity Test Runner run was recorded. Not yet evaluated: near-poke dragging of the grab bar (it follows the far ray) and whether the 35° / 25° / 2 s thresholds suit longer inspections.

## Scene meshing and the safety boundary — device investigation, 2026-10-24 (Europe/Paris)

Galaxy XR SM-I610 with the 1.4.1 build plus diagnostics; headset clock 2026-06-12.

**Scene meshing.** Until now `ARMeshManager` had switched itself off: Unity's "Android XR: Meshing" (`ARMeshFeature`) never created an `XRMeshSubsystem`, so the diff engine always reported `chunks=0`. Both `Android-Scene-Mesh` (Unity) and `AndroidXRMeshProvider` (Google XR Extensions) descriptors were registered, and Google's `XRSceneMeshingFeature` declares Unity's feature as conflicting. With Unity's feature off and "Android XR (Extensions): Scene Meshing" on, the new Diagnostics → Scene probe recorded 783 chunks, 77,004 triangles and 72.6 m² (34.7 m² floor-like, 29.4 m² wall-like) over 9.7 × 9.4 m after 8 m of walking. Plane detection now requests horizontal and vertical planes (55 vertical planes, 280 m² in one walk). `SceneSurfaceSource` retries a disabled mesh manager every 2 s (10 tries) and logs each attempt.

**Why the app "disappears" when walking.** The system classifies the app as a VR background (`vrBackgroundModeState=AppOpenXr`) and applies its stationary boundary (`borderRadiusMeters=1.5`). Near and outside it the system fades the app (`FADE_ALL_FULLSCREEN_QUAD`, boundary alpha up to 1.0) and shows its own passthrough. Passthrough drawn through Unity's OpenXR alpha blend is not counted: the system's passthrough stack shows `spatialApi=SpatialApi(requestEnabled=false, alpha=0.0, overridden=true)`. Android's immersive quality guideline ties free walking to a passthrough opacity above 0.5. Tried and rejected:
- `PROPERTY_XR_BOUNDARY_TYPE_RECOMMENDED = XR_BOUNDARY_TYPE_LARGE` (manifest, kept as recommended for moving users): the radius stayed 1.5 m; per the guideline it would cover only about 2 m anyway.
- Unbounded reference space (`XRUnboundedRefSpaceFeature`, `TrackingOriginModeFlags.Unbounded`): the fade still reached 1.0 outside 1.5 m, and the origin moved off the floor (head height 1.62 m → 1.37 m). Removed.
- Jetpack XR SceneCore 1.0.0 `SpatialEnvironment.preferredPassthroughOpacity = 1`: the session was created, but the system grants this OpenXR full-space-unmanaged activity only `SpatialAudio`, not `PASSTHROUGH_CONTROL` (`capability=false`), so the preference was ignored. It also pushed the APK to 95.7 MB. Removed.

Every "minimize" found in these logs was the headset being taken off (Doff / QVRService pause countdown, head height about 1.1 m), not the boundary. `permissionLevel` of the boundary was DISABLED in some sessions without a known cause; the user is checking the headset settings. The app now logs focus/pause with view, passthrough and tracking space. Open: walking-scale inspection outside 1.5 m remains limited by the system boundary.

## Auto alignment from the scene mesh — 2026-10-24 (Europe/Paris)

- **Flow.** Align → Auto align opens a scan page. It shows the wall and floor area the scene mesh has seen. Align now becomes available at 6 m² of wall and 2 m² of floor. The match runs on a worker thread and moves the twin for review: match %, deviation, distance moved and angle turned. Confirm saves the result through `AnchorPersistence`, the same way as manual and marker alignment. Cancel puts the twin back, and Rescan starts again. The Align page now opens with Auto align and Use marker; the drag hint became a one-line label, and Save alignment spans the bottom row.
- **Solver (`AutoAligner`).** It solves 4 degrees of freedom (yaw and translation), since gravity is shared. Steps:
  1. The scene floor comes from the largest upward surface 0.4–2.4 m below the head, and the twin floor from `datum_z`.
  2. Yaw candidates come from the dominant wall direction modulo 90°, or a 10° sweep when the walls have no clear direction.
  3. A floor-plan search scores the scene's 0.2 m wall cells against the twin's wall cells.
  4. The top 6 candidates are refined with robust point-to-plane ICP.
  5. Candidates are scored on wall points only: inliers within 5 cm, plus RMS. Floor points fit anywhere along a floor, so they would hide a placement that slid along a wall.
  6. Among near-equal fits, the solver keeps the smallest change from the current alignment. *Ambiguity* is the chosen fit's score divided by the best distinct alternative's score. A result is called reliable only with ≥45% inliers, RMS ≤ 4 cm and ambiguity ≥ 1.15. Otherwise the review says that another place fits as well.
- **Inputs (`AutoAlignment`).** The scene comes from triangles within 10 m of the viewer, sampled every 5 cm. The twin comes from every tile's LOD2, loaded once per space while the user scans and sampled every 10 cm in the root frame (sampling triangles rather than vertices, because a twin wall is often two triangles). The twin within 20 m of the viewer is tried first; the whole twin is tried only if that result is not reliable. Both clouds are solved relative to the viewer, so "smallest change" is measured where the user stands. Every result and candidate is written to the log.
- Tests: `AutoAlignerTests` covers these cases on a synthetic 20 × 12 m hall with an inner L-wall, two columns, ±1 cm noise and an added box:
  - recovery from a partial scan: yaw within 0.5°, translation within 3 cm, reliable;
  - a look-alike position that is recovered but not called reliable;
  - floor estimation under a table;
  - Unity's yaw convention;
  - refusal when too little wall was scanned;
  - triangle sampling.

Evidence: the assemblies compile with 0 errors. The solver tests pass in a standalone .NET harness (Unity-dependent tests not run there): 12 of 12 random transforms were recovered to within 0.01° and 3 mm in 1.5–3 s; with the twin sampled at 10 cm, the error was at most 2 mm. Text-fit check passes for 359 strings. Not yet run: the Unity Test Runner, the Editor simulator and the headset. Twin sizes for the device: about 1,900–9,000 m² of LOD2 surface per space.

### First headset test in HG E3 Hall and tuning

The log had 13 matches. Their inlier shares were 32–79%. Several were wrong, and the correct and wrong solutions were close in score. Four causes were found:
- **The floor was read off desk tops.** The floor estimate came out as 0.84 m and 0.94 m when the floor origin was at 0. The headset looks ahead, so it scans more desk top than floor, and "largest upward surface" picked the desk.
- **Mirror-image fits.** Candidates 180° apart scored similarly in the symmetric hall (yaw 52° against 231°), and the choice could jump between them.
- **Sliding along parallel walls.** Repeated scans after a confirmed alignment returned 0.12 m, 0.36 m and 0.44 m along the same axis. When the scan sees only parallel walls, ICP's normal equations become singular and it stopped. The candidate kept the floor-plan search's 0.2 m grid position and was never refined.
- **Furniture in the score.** Desks, chairs and boxes that the 2022 twin does not have counted as wall points.

Changes:
- **Floor.** Use the tracked floor height when an upward surface lies within 25 cm of it. Otherwise use the lowest broad upward surface: at least a quarter of the peak and at least 40 samples.
- **Furniture.** Vertical scene surfaces below 0.8 m above the floor are left out of ICP, scoring and the floor-plan search.
- **Current alignment.** The current alignment is always refined as a candidate. A fit within 15° and 1.5 m of it is kept when it scores at least 85% of the best. Distant look-alikes then do not count as ambiguity.
- **ICP damping.** Light diagonal damping keeps an unconstrained direction where it is.
- **Slide check.** `Constraint` is the ratio of the weaker to the stronger horizontal eigenvalue of the matched wall normals. Below 0.12 the result is not reliable, and the review says to scan a cross wall or column.

Tests added: lowest floor under a larger desk top; a corridor flagged as sliding; a symmetric room keeping the near fit over its 180° image. All seven solver tests pass in the harness. The stress test still recovers 12/12. Not yet re-tested on the headset.

### Second headset test: scans saw only parallel walls

Both new matches had `constraint` 0.07 and 0.02, well under the 0.12 threshold. The scans saw only walls running in one direction, so the position along them was undetermined. Both results were marked unreliable, and one was confirmed anyway. The scanned floor was consistently 0.21 m above the tracked floor.

Changes:
- **Scan view.** While scanning and matching, the twin and its floor grid are hidden (`TwinStyle.SetScanView`). Each counted scene-mesh chunk is shown with `ScanSurface.shader`, a transparent overlay with a 25 cm world grid. Colours: blue for walls above the 0.8 m furniture band, green for floor, grey for everything else.
- **Cross walls.** Align now also needs 1.5 m² of wall within ±35° of perpendicular to the main wall direction. Directions are put in 10° bins. Wall coverage now counts only walls above the band, and floor coverage counts only surfaces within 30 cm of the tracked floor. The scan instruction moved to the tip under the readout; the readout shows walls/floor on one line and cross walls on the other.

Compiles; text-fit check passes. The shader has not been compiled outside Unity yet.

### Headset restart and the v1.5.0 result

A further build received no scene mesh at all (`Diff chunks=0`). The Unity meshing feature was still enabled. The cause was in the system: logcat showed the headset's `perceptionhost` restarting three times within 35 s, with camera-channel errors. After that, its Meshing service reported "resumed" but delivered nothing. A headset restart fixed it. The scan page now says so when no chunk has arrived 8 s into a scan, and logs it.

After the restart, HG E3 Hall gave two reliable matches: 85–86% wall inliers, 1.2 cm RMS, ambiguity 2.35–2.39 and constraint 0.20–0.21. The second was confirmed and saved as a persistent anchor. The user reported the scan view working.

`tools/record_headset.py` records the wearer's view with `adb shell screenrecord` (1776 × 960, passthrough included) in 3-minute parts. The display must be awake: a sleeping headset gives `INVALID_LAYER_STACK`.

## v1.5.0 — automatic alignment — 2026-10-25 (Europe/Paris)

Release of the work in the three sections above: Auto align with scan view, Reset scan and Rescan, the solver, and Google scene meshing. Also included are the large-boundary manifest property, Diagnostics → Scene probe and the recording script. Version 1.5.0, Android version code 6.

## v1.5.2 — Forget alignment — 2026-10-31 (Europe/Paris)

For demonstrating auto alignment from a mess. Align → Forget alignment asks for confirmation, deletes the space's saved pose (with its backup) and persistent anchor, and throws the twin 30–60° and 2.5–4 m off about the viewer, plus 40 cm up. That is beyond the 15° and 1.5 m in which `AutoAligner` keeps a fit near the current alignment, so the solver must find the position itself. Annotations are stored in twin coordinates and stay attached. Save alignment now shares the bottom row with Forget.

Evidence: the assemblies compile with 0 errors; the solver tests pass in a standalone harness, including recovery of a scrambled twin; the text-fit check passes. On the Galaxy XR, Forget ran once in HG E3 Hall, logging `Alignment forgotten` and `Alignment scrambled: yaw=-39.7° shift=(0.70, 0.40, -3.30)`. A following auto-alignment and a restart without a saved alignment are not recorded in the log; the Unity Test Runner was not run. Version 1.5.2, Android version code 8.

## v1.5.1 — dock and detection fixes — 2026-10-31 (Europe/Paris)

- **Grab bar removed.** It dragged unreliably and caught accidental pinches. The Menu position page is now the only way to move the dock.
- **Dock limits.** Distance is limited to 40–60 cm, also when reading a value saved by an older version. Reset now restores the position, palm gesture and pin.
- **Change detection off by default.** Each space now starts with detection off, and no candidates are computed until the user turns it on. Strip cell 03 opens a new Annotate page with Mark a surface and the Change detection switch, which replaces Diff on/off on the display page. Switching either way clears existing candidates.
- **Hidden behind the system interface.** Logcat showed the session going FOCUSED → VISIBLE for 30 s with no Unity focus event (07:49:19), so `OnApplicationFocus` alone misses the system menu. `AppBootstrap` now also reads the session state through the OpenXR package's native `session_GetSessionState`. While the session is not focused, the camera draws nothing over a transparent background.

Evidence: the Runtime, Tests and Editor assemblies compile with 0 errors; the 11 Python tests pass; the text-fit check passes for 414 strings. On the headset, the build logged `System in front=True`, `False` and `True` again in HG E3 Hall, so the hiding logic responds to the system. No separate check of the other fixes was recorded. The Unity Test Runner was not run, including the new dock test. Version 1.5.1, Android version code 7.

## Safety boundary: passthrough experiments and recenter handling

**Boundary still at 1.5 m.** Walking about 1.5 m from the start point shows the system's out-of-bounds warning and fades the app, as in the 2026-10-24 investigation. Two further attempts to make the system treat the app as a passthrough app:

- **Experiment 1 — passthrough from the first frame.** `AppBootstrap.Awake` disabled `ARCameraManager` until permissions and session readiness, so the app started in opaque blend mode. The experiment enabled it and a transparent camera background in `Awake`. Log: `2026-11-16T23:27:15Z Boundary experiment: passthrough requested at launch=True`. The warning still appeared at about 1.5 m. Reverted.
- **System setting.** `adb shell dumpsys` exposes no boundary radius or app classification; it shows only `BoundarySetupActivity` and the secure setting `guardian_boundary_placement_mode` (owner `com.android.systemui`, value 0). Setting it to 1 with `adb shell settings put secure` was accepted (`get` returned 1) but read 0 again after a rebuild and after an app start. Whether the system resets it on app launch or on reinstall was not separated. Reset to 0.
- **Experiment 2 — explicit passthrough composition layer.** A new `SystemPassthrough` component added a Google `XRPassthroughLayerData` composition layer (double-sided 5 m sphere around the viewer, order −1 behind the scene layer, opacity 1, off in Twin mode) in addition to the transparent background. Log: `2026-11-17T00:44:59Z … passthrough layer created order=-1 data=XRPassthroughLayerData extension=True`, then `camera=Ready` every 10 s. The warning still appeared at about 1.5 m. The passthrough opacity the system reports (`XRRecommendedSettingsFeature`) was not recorded because "Android XR: Recommended Settings" was not enabled. Reverted.

Together with the three attempts of 2026-10-24 (large-boundary manifest property, unbounded reference space, Jetpack SceneCore passthrough preference), no app-side setting found so far lifts the stationary boundary for this OpenXR app. Meta Quest offers an app-side boundary suppression when a passthrough layer is rendered; Android XR documents no equivalent. Walking-scale inspection therefore needs the app to be restarted near the boundary (see "Continue here" below).

**Recenter handling.** Added `RecenterKeeper`: the twin's pose is kept relative to a world-locked session anchor, so a system recenter, which moves the whole tracking frame, no longer moves the twin with the user. Alignment changes (manual, nudges, auto alignment, a followed persistent anchor) become the new remembered pose. A boundary hint (`text.recenterHint`, five languages; FR/IT machine translated) appears at 1.2 m from the tracking origin and re-arms below 0.8 m. Logs: `Tracking origin updated (recenter)`, `Recenter compensated #n`, `Recenter hint at … m`. Two Editor tests cover the pose arithmetic. Device results follow in the next section.

### Recenter, "Continue here" and Roam

On Galaxy XR the view is recentred by **touching and holding the side of the headset**; the top button's long press offers only Google, Bixby or None.

**Recenter handling (`RecenterKeeper`).** The first version compensated every intermediate state of a system recenter: five moves within 2 s, including two `1.36 m, 0.0°` jumps (Unity's default camera height while the origin briefly switched `Floor` → `Device` → `Floor`). v2 waits until the system UI has left, the origin is back in floor mode and the anchor tracks for 0.5 s, then compensates once, horizontally and in yaw only. Device result: after side-touch recentres and after taking the headset off and on, a twin edge stayed at the same spot in the room and the twin floor stayed on the room floor (log e.g. `Recenter compensated #1 after system recenter: moved twin 4.01 m, 18.5°`). In Twin mode the keeper pauses, because roaming moves the XR rig and the session anchor with it.

**The boundary is centred where the app starts.** A view recentre (`Tracking origin updated`, head local `(0, y, 0)`) and redoing the boundary in Settings → Boundary did not move it; starting the app at another spot did.

**Persistent anchors fail on this headset.** `supportsSave=True`, `TryAddAnchorAsync` succeeds (`Tracking`), but `TrySaveAnchorAsync` returns `UnknownError` after exactly 10 s (the package timeout). Logcat: `[Persistence] Failed to get map_pose_node for map: ffc625db-… has no pose node` and `No map selector available. Not selecting map.` about ten times per second. Not fixed by a headset restart, looking around for 30 s, or boundary re-setup. `SCENE_UNDERSTANDING_FINE` is granted (`_COARSE` is not, but fine covers it). Alignment therefore falls back to JSON, which is only valid when the app restarts at the same spot and heading.

**"Continue here".** At 1.2 m from the start point in Overlay/Reality, with no alignment or annotation in progress, a page offers Cancel / Continue here. Continue stores the twin pose relative to the head's floor position and heading (`files/handoff.json`, valid 3 min), restarts the app (new task, then process exit), reopens the same space without the space choice and restores the twin and view mode. In Twin mode the hint only says "Boundary near · please go back". Device result (CAB Main Hall, built-in data): restart in about 6s; restored pose differed by 0.7° and about 0.1 m at the twin origin roughly 11 m away; the boundary was centred at the new spot. Not yet repeated with full Region A.

**Roam.** Forward/Backwards/Left/Right did nothing on the headset: the hold buttons stopped on the pointer-exit event that a hand ray produces when the pinch closes, and `RecenterKeeper` (before the Twin pause) cancelled the rig movement. The buttons are now single clicks of 1 m (`HandLocomotion.StepMetres`), like the 30° turns; the header reads "CLICK · 1 m · 30°". Confirmed working on the headset.

### Review fixes, performance switches

**Fixes from the code review.**
- **Floor snap** used the twin's height 0 as the floor and ignored the manifest's `datum_z`, which was added with CAB after floor snap was written. The datum grid, contours, change detection and auto alignment already treat `datum_z` as the floor; floor snap now sets root height = plane − `datum_z` + origin Z (`ManualAlignment.FloorSnapHeight`). HG spaces (datum 0) are unchanged; CAB would previously have placed the hall 4.8 m too low. `FloorSnapTests` checks four cases including CAB's. Not yet checked on the headset.
- **Auto-alignment data race.** `SurfaceChunk.Capture` published the vertex array before converting it to world space, and the three arrays one at a time, while `AutoAlignment.Match` read them on a worker thread after waiting for the twin load. Each capture now builds a complete `SurfaceChunk.Geometry` and publishes it at once; `Match` takes these snapshots on the main thread right before the worker starts.
- **Tile holes.** `TwinLoader` released a tile's visual when the budget was short and then skipped the load if it still did not fit, leaving a hole. It now skips without releasing, and a swap that does not add triangles (e.g. to a coarser level after the budget was lowered) always proceeds and keeps the old visual until the new one is ready.
- **JSON backup.** A corrupt `.bak` no longer throws out of `JsonStore.Read`; it is logged and treated as missing.
- **Annotation schema mismatch: change reverted.** Making `AnnotationStore` move an unexpected file aside instead of throwing failed `SchemaV2Tests.LegacyUpgradesOnSaveAndRegionsRoundTrip`, which deliberately requires a newer schema (`twin-annotations/3`) to be refused so an older app cannot overwrite newer data. The original behaviour was restored.

**Diagnostics → Performance.** Runtime switches for headset measurements (`RuntimeTuning`), kept across restarts in PlayerPrefs: triangle budget (Settings asset / 800k / 500k), detail distance (100 / 60 / 35 % of the LOD distances), anti-aliasing (4× / 2× / off; applied to the URP asset on the device only) and a fixed refresh rate (72 / 90 Hz), plus Reset. The refresh rate no longer switches between 72 and 90 Hz with tile loading. Each 10 s `Metrics` log line now includes the view mode, Technical/Colour and the active switches, so logs can be evaluated without notes.

**Strings.** The Chinese texts added this session (recenter hint, Continue here, Roam, Performance) use characters that were not in the bundled subsets; the Noto Sans SC subsets were regenerated with subset_cjk_font.py and now cover every character of zh.json. The "×" in the anti-aliasing label is written as "x" in all languages, because "×" is not in the Inter atlas.

**README** updated to v1.5: version and current device status, Auto align and Forget alignment, the change-detection switch, Roam click steps, Diagnostics → Performance, five languages, a new section "Walking: boundary, recenter and Continue here", the signing-key note, and a checklist for the next device session.

**Tests.** Unity Test Runner (EditMode), 59 of 60 passed, including the new `FloorSnapTests` (4) and `RecenterKeeperTests` (2); the one failure was the annotation change above, since reverted. Re-run after the revert: 60/60. Still need to check the floor snap for CAB.

## Alignment at start-up and CAB/HG tests

Device log times below are headset time and today's log file is `2026-06-12.log`.

**Auto align at start-up.** When no persistent anchor is restored and the app was not restarted by Continue here, the Auto align scan page opens after the space loads ("Look around slowly · aligning to the room"). Matching starts as soon as the scan reaches the existing wall, floor and cross-wall thresholds. A result is confirmed without a tap only if it is reliable, does not slide, has at least 60 % wall inliers and ambiguity ≥ 1.5 (`AutoAlignment.AutoConfirmInliers/AutoConfirmAmbiguity`); otherwise the normal review page stays open. `Settings.autoAlignAtStart` (default on) switches it off. `AnchorPersistence.PersistentRestored` reports whether an anchor placed the twin. A first build failed to compile because a second local named `resumed` was declared in `AppBootstrap.InitializeAsync`; renamed to `handedOver`.

**Default placement uses `datum_z`.** Before any saved or automatic alignment the twin's main floor (`datum_z`) is placed on the tracked floor, with the same formula as floor snap. Previously the twin's height 0 was placed there, so CAB (datum −4.8 m) appeared one storey too low in Twin mode. Confirmed on the headset: after the fix the CAB floor was at the user's level.

**Floor fallback in the scan gate.** The scan counted floor area only within 30 cm of the headset's floor height. In the CAB entrance hall the headset floor was 57 cm off, so the scanned floor was shown grey and stayed at 0 of 2 m². When less than 0.5 m² of horizontal surface lies near the headset floor, the lowest broad horizontal surface below the head (at least 1 m² seen and a quarter of the largest) becomes the floor reference; once switched it may only move down (a table seen before the floor). Log: `Auto alignment: floor taken from the scan at y=0.57 (headset floor y=0.00, 0.0 m² near it)`.

**CAB entrance hall results.**
- First automatic run (before the stricter threshold): `reliable=True`, 47 % wall inliers, ambiguity 2.20, constraint 0.55, `floorHint=NaN` (origin not in floor mode), scene floor 0.75. The result turned the twin about 41° and moved it 14.5 m; all six alternatives had 13–21 % inliers. It was confirmed automatically, i.e. a confident wrong match. The user corrected the alignment by hand. This motivated the 60 % / 1.5 threshold.
- Second run (floor fallback active, floor mode): best candidate 28 % inliers, RMS 2.7 cm, ambiguity 1.26, constraint 0.17, `reliable=False`, left for review; the suggested placement was about 90° off. No candidate exceeded 28 %, so the scan does not resemble any part of the 2022 model well (likely changes in the hall since 2022, scanning beyond the 23 × 26 m model crop, or several floor levels: horizontal surfaces at −4.8, about −5.1 and −7.1 m in the model).
- For comparison, HG E3 Hall on 2026-10-24: 85–86 % inliers, 1.2 cm RMS, ambiguity 2.35–2.39.

**Persistent anchors are intermittent.** The automatic confirmation at 05:53 (headset time) logged `Persistent anchor saved`; four manual saves later in the session (06:13–06:19) timed out after 10 s with `UnknownError`, so `anchor_id` stayed empty and only the JSON pose was saved. The successful anchor belonged to the wrong 41° placement and was dropped by the next save.

**Continue here is sensitive to head rotation.** A restart carried the pose across, but the head heading after the restart differed by 11° (relative yaw 315.0° before, restored at 304.0°), which shifted the twin by about 1 m at its origin. The save made right after the restart therefore stored a wrong pose.

**HG E3 Hall.**  In the dimly lit hall the scene mesh delivered nothing: `Auto alignment: no scene mesh after 8 s · tracking=Floor`. Lighting could not be changed; a headset restart is the known remedy for the perception service stopping, not yet tried. Auto alignment needs enough light for scene meshing.

**Marker calibration** (record a marker's twin pose from the current alignment, then align from it after any restart) was written but removed at the user's request before use; markers remain physically untested.

**Open.** Fix the headset floor height (57 cm off) and date; repeat auto alignment in HG E3 Hall with a working scene mesh and lighting, including a restart from a different spot.

### November 19: boundary switch, auto align while walking, ceiling, pinch input

**Boundary and Continue here.** The Galaxy XR has a developer setting, Developer settings → *Guardian boundary and safety features*, that turns the stationary 1.5 m boundary off. With it off, walking the halls works without any app-side workaround, so the Continue here restart (`ContinueHere.cs`, its strings and the handoff resume in `AppBootstrap`) and the recenter hint in `RecenterKeeper` were removed. Recenter handling itself stays. The switch is per device and has to be set on each headset.


**Auto align while walking** (`AutoAlignment.cs`). The start-up flow used to match once, as soon as 6 m² of wall had been scanned. That was too little to tell look-alike places apart (CAB: 41° and 90° off). Now, while scanning, a background match runs every 4 s once at least 3 m² of new wall has been seen. The twin does not move until two matches in a row agree (within 25 cm and 2°) and pass the confidence bar; it then snaps in (confirmed automatically at start-up, review page otherwise). Scan radius 10 → 30 m, twin crop 20 → 40 m, so walls passed earlier still count. The readout shows the latest match; tips and the start-up toast now say "walk along the walls".

**Ceiling** (`AutoAligner.cs`). Horizontal surfaces at least 2.2 m above the floor count as ceiling. For each candidate, scanned ceiling is compared with the twin's ceiling height in the same 25 cm column (15 cm tolerance; columns without twin surface within 1 m do not count). Agreeing ceiling keeps a candidate's score, disagreeing ceiling halves it, and a fit whose ceiling mostly disagrees is not reliable. The floor-plan search uses the same rule. Scanned ceiling is shown amber, and the readout has a third line "Ceiling N m²".

**Height from the local floor.** The first headset test showed 0 % ceiling agreement for every candidate, including the right one (61 % walls, 2.3 cm). Cause: the twin height came from the space's datum, not from the twin floor under the viewer; walls do not notice a vertical offset, ceilings do. Each candidate now takes its height from the median gap between the scanned floor and the twin floor in the same columns. In the retest the twin sat about 40 cm lower (t.y +0.33 → −0.07) and the right candidate's ceiling agreed 100 %. This probably also explains the earlier "floor 20 cm too high". As a safety net, a ceiling that agrees for no candidate (suspended ceiling, lamps) is left out of the decision and logged as ignored for now.

**Confidence bar.** Retest: 52–54 % walls at 2.1–2.5 cm with a 2.6–6.6× lead, but no snap, because of the 60 % bar and mostly parallel walls (constraint 0.08–0.11). A match now also counts as confident at ≥ 50 % with a lead of ≥ 2× (the wrong CAB match had 47 %). While the latest match only has parallel walls, the tip says "Only parallel walls: scan a cross wall or column". After scanning a cross wall, it snapped in.

**Pinch input** (`InputRouter.cs`, `TrackedRayPose.cs`). Pinching panels did nothing. The log showed the pinch strength arriving (0.6–0.85) but the pinch button never firing (`select=False`). The hand select and UI press bindings are now redirected to the pinch strength (presses at the Input System's 0.5 press point). Second bug: after taking the headset off and on, the hand ray stayed off (`ready=False`), because the hand objects were inactive when the "focus regained" message went out. `TrackedRayPose` now checks `Application.isFocused` every frame. While a hand points at a panel, a thin line shows the target, and every pinch start and end is logged.

**Tap or pinch preference.** Setup > Preferences > Input chooses Pinch (default) or Tap, stored as `TwinInspector.tap`. Pinch disables the poke interactors and the pointing-gesture switch; Tap restores the original behaviour. The change applies immediately. The Preferences bottom row is now Sound · Input · Back. New strings in all five languages, Chinese with existing glyphs only.

Evidence: the solver compiles and its 15 tests pass in a standalone .NET harness, including three new ones. Two look-alike halls differing only in ceiling height: the right one is picked; without ceilings it lands 30 m off in the wrong one. A room whose floor is 0.3 m off the datum: correct height; the previous solver was 0.3 m off and in the wrong hall. A suspended ceiling missing from the twin: left out. On the Galaxy XR: auto align snapped in after walking and scanning a cross wall; ceiling amber and counted; pinch presses panels and survives taking the headset off. Unity Test Runner: 63/63.


### November 21: menu smoothness, minimize, pinch input, tap/pinch preference

**Diagnosis.** New metrics in the log: `slow_frames` and `worst_ms` per 10 s, and `UI page … built in N ms` for pages over 8 ms. Page building is not the cause of stutter (one page above 8 ms, 10–14 ms), and the display refresh rate is requested once per start. Frame rate by space on the Galaxy XR: HG Main Hall (1.15–1.2 M triangles) 29–41 FPS at 45 ms GPU, HG E7 (865 k) 62–72 FPS, CAB (589 k) 70–72 FPS. The default triangle budget in Diagnostics → Performance is now 800 k; 1.2 M remains as the second option.

**Menu motion.** The dock followed every head movement and was always in motion, which looked like judder at frame rates below 72 Hz, worst while walking: re-projection of late frames is only correct for content fixed in the room. The dock now follows lazily: it stays put within 25 cm and 15° of its home, glides there in 0.2 s otherwise, stays fixed in the room while the viewer walks (above 0.3 m/s), and moves once they have stood still for 0.35 s. A dock left more than 1.5 m away reappears at its place.

**Minimize.** A new cell at the right of the strip hides the whole menu, pinned or not; raising a palm brings it back. The cell is disabled when the palm gesture is off. The palm gesture now also accepts an open hand held towards the face, and the palm hand's own pinch reading no longer blocks it.

**Pinch input.** Findings from the per-control pinch log:
- The Galaxy XR reports 0.2–0.35 pinch strength for a relaxed hand. Hand pinch is rescaled so 0.3 reads as 0; the press point stays at 0.5.
- The hand ray's press reader was in ObjectReference mode and read a sample component that pressed only near 1.0. It now reads the hand's Select and Select Value actions directly, so presses fire at a normal pinch (0.6).
- Grasp (curled fingers, a fist) also counted as pinch and select. That made the idle hand take the pointer and a curled hand drag the twin. Hands now select by pinching only.
- After a palm summon, the lowered palm hand read 0.4–0.9 pinch strength and took the pointer from the hand aiming at the menu. A hand pointing at a menu panel (steadily for 0.12 s) now beats one that only pinches.
- XRI's UI raycast often reported no hit while the hand pointed at the menu, and pinches went to the twin behind it. A plane test against the visible panels now also counts as "over the menu".
- The line is drawn per hand to the panel it points at, plus a 1 s stub when a hand is newly found. Lines get their material once design resources exist (the right one was magenta before).
- The hand ray survives taking the headset off: `TrackedRayPose` checks `Application.isFocused` every frame.
- The log records why a ray is missing (`Hand ray …`) and every change of pointer owner.

**Tap or pinch.** Preferences → Input offers Pinch, Tap or Both (default Both); an earlier two-way choice is kept. In Tap and Both, each hand taps when its fingertip is within 15 cm of a panel and pinches with the ray beyond 25 cm. Only one method can press per hand at a time. This replaces the sample's pointing-gesture switch, which turned the ray off on the way into a pinch. No ray is drawn while a hand is within tapping reach. Pinching the twin works in every mode. New strings in all five languages, Chinese with existing glyphs only.



## v1.6.1 — CAB G Floor spaces, Tap default, menu fixes — 2026-11-30 (Europe/Paris)

Developed on macOS with Unity 6000.3.26f1 (Hongrui Wu). Version 1.6.1 (code 10).

**CAB G Floor (`CAB_G`, `CAB_G_HD`).** The middle wing of CAB floor G (stair room, cross-shaped hall, corridor and the lounge with the open staircase). The scanner trajectory walked three floors, at −9.2, −4.8 (CAB Main Hall) and 0.0 m; the floor at 0.0 m matches the campus map's floor G. The wing runs at 52.75° to the scan axes, so the new `tools/crop_mesh.py` cuts an oriented box in the aligned frame (u 20–73 m, v −38 to −15 m, z −0.5 to 4.5 m) and keeps the original XYZ, like `entrance_hall.ply`. `CAB_G` comes from `mesh_simplified.ply` (8.6 M triangles in the box): 21 tiles, 571,408 LOD0 triangles, but LOD1/LOD2 barely shrink (pinned borders of the already fragmented simplified mesh), so LOD2 is 13.2 MB. `CAB_G_HD` is the same box from `mesh.ply` (42.5 M triangles) with `--target-ratio 0.03`: 1,288,905 LOD0, 621,323 LOD1, 612,729 LOD2 triangles. Both pass `verify_seams.py` and `verify_tiles.py`, are listed in `spaces.json` unpackaged (the APK has about 5 MB left below 95 MB) and were transferred with `push_space.py`; device and local tile hashes match. CAB_G was checked on the headset by the user; CAB_G_HD's frame rate is not yet measured.

**Tap is the default input.** `InteractionPreferences.DefaultPress` is Tap (was Both). A choice already made in Preferences → Input is kept.

**Tap: no pinch dot on panels, no double taps.** In Tap mode the hand ray still exists (pinching the twin works in every mode), so `SwissReticle` drew its dot on panels and `InputRouter` drew the 1 s stub of a newly found hand; both are now off for panels when panels are not pressed by pinching. The dot on twin surfaces stays. `PressGuard` drops a second panel press within 0.35 s while tapping is on: a fingertip resting on a button wobbled across the poke threshold, and a new page put a button under the same fingertip. Pinch-only presses are not limited.

**Menu position and palm summon.** After the lazily following dock (Nov 21), Menu position did nothing: the dock holds still while a hand ray points at a panel (`OverUI`), which on that page is nearly always, and the whole distance range (40–60 cm) is smaller than the 25 cm dead zone. A first fix that glided after the pointer left the panel therefore never ran on the headset. The sliders and Reset now move the dock at once (`ToolStrip.PlacementChanged`). A raised palm now always brings the dock to the current view (it only showed a dock that was already visible in place), and in Tap mode the other hand's pinch reading (often 0.6–1.0 at rest, logged as "Palm up ignored: the other hand is holding") no longer blocks it. Defaults unchanged: 60 cm, 30° to the right, 20 cm below the eyes.

**iCloud.** The repository lives on an iCloud-synced Desktop. iCloud conflict copies ("… 2", "… 3") inside `Library/` broke four builds (duplicate TypeDB registrations, duplicate GameActivity and IL2CPP symbols) and blocked the Editor at start-up. The repository folder is now `MR/MixedReality.nosync` with a `MixedReality` symlink in its place; a batch compile afterwards wrote about 3,000 files into `Library` without a single conflict copy.

**Tests.** Unity EditMode (batch mode) 70/70, including the new `DockTests` cases (Tap default, PressGuard, dead zone) and the CAB_G/CAB_G_HD catalog assertions; Python 12/12 including `test_crop_mesh.py`. The menu, palm and Tap changes are not yet confirmed on the headset after the last fix.

## Select object, Remove/Keep, four-mask SAM, iCloud move — 2026-11-30 (in progress, not versioned)

Developed on macOS with Unity 6000.3.26f1 (Hongrui Wu). Version stays 1.6.1.

**Select object (03 Annotate).** One entry replaces Mark a surface and Pick object: pinch an object and MobileSAM segments it in a twin render taken from the eye towards that point; the hit triangles grow through shared vertices (welded at 3 mm, across tile seams) into the whole object, limited to SAM's outline (logit ≥ −1), a depth window and above the floor (`ObjectSelection.Grow`). A pinch that finds no object offers to mark that point. The chosen type is stored with an `object` region (LOD2 triangle references). A loop selection was built and removed after the device test: drawing in the air was imprecise and easy to trigger. Remaining limit: a reconstruction error that fuses two objects inside SAM's outline still joins them.

**Continuous highlight.** Drawing the selected LOD2 triangles looked like a loose triangle mesh. The selection is now rasterised into a 3D grid (`SelectionVolume`, ≥ 2.5 cm cells, ≤ 96³, one cell of margin) and the twin shader tints its own LOD0 surface inside it, with a rim and a slow pulse; in Reality mode only the selected object is drawn. A selected stored object annotation lights up in its type colour.

**Types and tools.** `Remove` and `Keep` are appended to `AnnotationType` (stored lower-case; an older app reads unknown names as Note, so the schema stays `twin-annotations/2`), with marker and UI glyphs. 03 Annotate has Clear all (confirmation; the previous file stays as `.bak`). The pointer dot is 0.9° (was 0.35°) and cyan while selecting, also in Reality mode. Reality mode hid the twin from SAM's capture, which selected a shapeless patch; the capture now shows the twin for that one render.

**Four-mask SAM.** `tools/sam/export_multimask.py` re-exports the pinned MobileSAM decoder without `--return-single-mask` (same checkpoint and exporter hashes; the encoder `.sentis` is byte-identical). On the CAB Cray photo the best-scored level was one seat segment (0.98) and the whole machine scored 0.87; `SamRunner.ChooseMask` takes the largest level scored ≥ 0.8 that covers ≤ 35 % of the image. Device: one selection about 1.6 s (encoder 1.2 s), at most 4 ms per frame.

**Offline twin segmentation (experimental).** `tools/segment_twin.py` (geometry: local floor, height cap, wall planes, 5 cm connectivity; 32 objects on CAB_G_HD in 2 s), `tools/twin_render.py` (numpy rasteriser with per-pixel triangle ids, 224 eye-height views) and `tools/segment_twin_sam.py` (SAM 2.1 automatic masks per view, merged by triangle IoU across views, whole before part). Not yet used by the app.

**Reality-mode probes.** The camera probe now saves one frame per camera and logs lens values; the depth probe saves a depth image when a CPU image exists. Galaxy XR: cameras 0 and 2 give the world-facing colour view (1280×960 via WebCamTexture), camera 1 an avatar placeholder, Camera2 camera 3 is a 672×672 depth-output device. Lens intrinsics and poses are unavailable for the colour cameras, so colour selection needs a one-time checkerboard calibration. Environment depth: 320×320 per eye, R32 float, FOV about ±46°, near 0.05 m; no CPU image (GPU readback needed).

**iCloud.** `.nosync` did not stop iCloud: it put dataless conflict copies into `Library` after the rename and a Gradle build blocked reading one. The repository now lives in `~/Developer/MixedReality`, with a symlink at its old Desktop path and `~/Developer/Mesh` pointing at the scans.

**Tests.** EditMode 75/75 (new: object growth, selection volume, mask choice, Remove/Keep, Clear). Device: selection, highlight and Clear checked by the user before the last Reality and growth fixes.

## v1.7.0 — Select object in the twin and in reality — 2026-11-30 (Europe/Paris)

Developed on macOS with Unity 6000.3.26f1 (Hongrui Wu). Version 1.7.0 (code 11). Versions the section above together with:

**Reality-mode Select object from depth only.** In Reality mode, with headset depth, Select object no longer uses the twin. A pinch takes one environment depth frame (`EnvironmentDepth`: GPU readback of the left eye, 320×320), the pointing ray meets the depth cloud (scene mesh as fallback), the floor under the point is removed (lowest dense 2 cm band), walls are removed (vertical RANSAC planes wider than 2.5 m or reaching 2.3 m above the floor, using only points 10 cm above the floor), and the 3 cm cells connected to the point are the object, shown as cyan cubes. Until Confirm, moving 35 cm or turning 20° and pausing 0.4 s adds the connected cells seen from there; walking all round is optional. More than 3 m of cells is taken as wall or floor and offers to mark the point. The region (kind `reality`) stores the cells in the twin frame and the number of views; a selected stored one shows its cells in the type colour. The depth encoding is undocumented: the first frame is scored under 12 conventions (metres / NDC / reversed NDC × row flip × planar / radial) against the scene mesh and the best one is kept once its median error is below 12 cm. An Editor test caught the box front being removed as a wall because its plane crossed a 4 m strip of floor.

**Offline SAM 2.1 run.** All 216 usable views of CAB_G_HD were segmented with SAM 2.1 small (20×20 prompts, about 30 s per view on the Mac GPU) and merged into 129 objects. Display cases, the stairs and door panels separate well; floor patches and wall panels where the geometric structure labels missed them still count as objects. Not yet used by the app.

**Tests.** EditMode 80/80 (new: `DepthSelectionTests`). Not yet run on the headset: Reality-mode depth selection, the depth convention choice, the pointer dot and Reality capture fix.

**Open.**
- Headset: Reality depth selection on a free-standing and a wall-backed object; log the depth convention and its error; check the cube highlight against the real object; multi-view growth; store and reselect.
- Headset: twin Select object after the growth limit (logit ≥ −1), the 4-mask choice on real objects, the larger dot, Reality capture of the twin.
- Offline segmentation: drop low horizontal and wide flat vertical groups in the merge, then ship per-triangle object ids with the space and look them up on a pinch (live SAM as fallback).
- Colour cameras for Reality mode: one checkerboard calibration (intrinsics with fisheye distortion, camera-to-head pose, latency) per headset, then SAM on the camera frame.
- Part 2 main line: occupancy grid from depth against the twin for Missing/Extra detection per object.
- Housekeeping: delete the old Bee cache folder (12 GB) and the duplicate dev APKs on the Desktop; consider moving `Mesh` out of iCloud; share one keystore so builds from other machines update in place.


## v1.12.0 — HG E3 demo fixes — 2026-12-06 (Europe/Zurich)

Branch `test-demo`, started from `origin/main` v1.11.0 (`52a3bb3`); the `test-hg-e3` field branch is not included. Version 1.12.0 (code 17).

**Space directory uses the ray.** While Choose a space or its confirmation is shown, panels are pressed with the hand ray and a pinch whatever the saved input preference (fingertip taps on the rows often did not open a space). The saved preference is unchanged and returns once a space is chosen; a held pinch finishes on the ray before switching back.

**Walls from 2 m.** Auto align takes vertical surfaces as walls only from 2 m above the floor, with no upper limit, in coverage, the floor-plan search, ICP, evaluation and the scan colours: desks and cabinets between 0.8 and 2 m pulled matches off. The twin's wall band counts from its main floor near the datum (`AutoAligner.TwinFloor`), because the HG E3 hall floor lies 0.42 m below the space datum (measured from the 28 LOD0 tiles: 268 m² at −0.42 m, 100 m² of corridor at +0.02 m). Guidance in all five languages says only walls above 2 m count; Chinese font subsets regenerated; `check_text_fit.py` passes for the guidance.

**Floor grid.** The metre grid followed the datum for the whole space and so floated 0.42 m above the E3 hall floor. It now lies on the lowest upward twin surface 0.4–2.6 m below the viewer (stepping through desks on the same tile collider), probed at 4 Hz and eased at 0.5 m/s.

**Hand ray.** The system aim pose did not follow the hand on the headset (fixed direction from the fingertip in the field test; 50–110° to the side in the Dec 3 log). Hand rays now start at the pinch point and run from an estimated shoulder (25 cm below, 18 cm beside the head) through the thumb and index knuckles; the aim pose is the fallback when joints are not tracked.

**Not changed on request.** The floor normal tolerance for scan colours and floor estimation stays as in v1.11.0.

**Tests.** New `SpaceDirectoryInputTests` and `HandRayTests`. Not yet run in Unity or on the headset at the time of writing.

## v1.12.1 — headset feedback on v1.12.0 — 2026-12-06

Inspector2 `1.12.0-demo.de109cd` (code 20) was installed and tried in HG E3.

**Hand ray visible.** The 2→1 mm black ink line vanished against the dark room and black buttons. Hand lines are now 4.5→3 mm in the accent red (#E30613), 45 % opaque at the hand and solid at the panel, drawn with `OverlayLine` over panels and the twin.

**Hand ray always shown.** The ray appeared only while a hand owned the pointer (pinching or aiming at a panel), and in Tap mode never away from the panels, so during Annotate and Select object it came and went. Each tracked hand that is not tapping a panel now shows its ray to the twin or scanned room (20 m) or 1.5 m along it. Select object keeps only its dot.

**Taps across panel edges.** Near/far switching measured the fingertip's distance only while it was in front of a panel rectangle; crossing an edge read as infinitely far and turned the hand into a ray mid-tap. Distance is now to the closest point of the rectangle, and a hand whose poke is pressing keeps the fingertip until release.

**Grey scan below 2 m is intended.** With walls counted only from 2 m, vertical scan below that height (furniture band) stays grey; blue is wall evidence. In the test, walls reached 10.6/6 m² but cross walls only 0.1/1.5 m²: a perpendicular wall above 2 m must be scanned before matching.

## v1.12.2 — walls are floor-to-2 m surfaces — 2026-12-06

v1.12.0 misread the request: it counted only the part of a vertical surface above 2 m, so the lower half of every wall turned grey. What was meant: a vertical surface is a wall when it rises from the floor to at least 2 m; then all of it counts. Desks, cabinets and boxes do not reach 2 m and are not walls.

`AutoAligner.WallColumns` bins vertical surface per 0.2 m floor-plan cell and 10° direction (modulo 180°) into 0.2 m height bins from 0.4 m below the floor. Merged with the neighbouring cells and directions, a column is a wall when its lowest bin is within 0.5 m of the floor (`WallBottomMax`), it reaches 2 m (`WallTopMin`), and at least 60 % of the bins in between are seen (windows and occlusion leave gaps). Scene and twin clouds are marked per point (`Cloud.Walls`) and every wall test in the solver uses the mark. Scan coverage keeps per-chunk column masks and decides walls over all chunks, since a wall's bottom and top can lie in different chunks; wall area, direction bins and cross walls count whole columns. `ScanSurface.shader` colours a vertical surface blue only in floor-plan cells marked in a 320 × 320 R8 wall map (64 m around the scan start, one cell of margin) that `AutoAlignment` uploads with each coverage update. Guidance in all five languages updated; Chinese font subsets regenerated; text fit checked.

## v1.12.3 — black ray, floor probe — 2026-12-06

Feedback on 1.12.2: the red ray is not wanted; a thick black line drawn over everything is. Hand lines are now 6→4 mm in ink black, still drawn with `OverlayLine` (no depth test) above panels, twin and scan.

The scanned floor matched the real floor when touched but looked far below or above it when standing. To measure instead of guess, `InputRouter.ProbeFloor` logs once a second, whenever a fingertip is 1 m or more below the head: the fingertip height, the scanned mesh, the twin and the system floor directly under it (`Floor probe ...` in logcat).

**Scan lowered by 15 cm (hard-coded).** Rather than a floor-touch calibration, `AutoAlignment.ScanMeshDrop = 0.15 m`: earlier logs put the Galaxy XR scene-mesh floor 0.14–0.16 m above the system floor. The scan overlay is drawn this much lower, and coverage, floor estimation and matching use the lowered mesh, so the twin is aligned to the lowered surface. The floor probe stays to check the value.

## v1.13.0 — fixes from the 8 Dec headset test — 2026-12-08

The 8 Dec test in HG E3 (log `files/logs/2026-06-12.log`; the headset clock was wrong) ran v1.11.0, not 1.12.3: the hand ray pointed a median 71° off the shoulder-to-palm line, which is the system aim pose that 1.12.0 replaced, and there is no `Floor probe` line. Auto align itself was good there (two trials agreed, 88 % wall inliers, rms 1.9 cm, ceiling 100 %), and the scanned floor lay 2 cm from the system floor, not 15 cm. Complaints: panels hard to press, the menu moving away, Select object hard to reach, the floor too high in Twin mode, walls and railing off. Changes, each fixing the cause where it lies and removing what the fix leaves unused:

**Input and menu.** `InteractionPreferences.DefaultPress` is Both: the fingertip taps within 15 cm of a panel and the hand ray pinches beyond it. The dock's default distance is 0.45 m instead of 0.6 m, within reach of a relaxed arm; at that distance the 0.75 m strip rests about 45° right (edge rule). A saved preference still wins: on a headset that ran an earlier version, set Input to Both and Reset the menu position. The centre-of-view rule (the dock swung aside after covering the centre for 1.5 s while unused for 6 s) is removed with `CenterGrace`, `EngagedSeconds` and `CoversCentre`: head direction cannot tell reading the dock from looking past it. In Tap mode a hand ray that meets a panel is not drawn, since it cannot press it.

**Select object in Overlay.** `ObjectSelector.Begin` no longer refuses Overlay, and the Select pointer draws on the twin in Twin and Overlay (`!= Passthrough`). 03 Annotate always shows Select object; `button.selectNeedsMode` and `toast.selectNeedsMode` are gone. Annotations made in Overlay are twin annotations, as before. On a twin with offline labels, a spot they miss now runs MobileSAM in the same pinch (`if(offlineLabelled && !SamAvailable)`); the two-step point and Detect live page remains only without the models.

**Floor height.** HG E3 was cut without `--datum-z`, so its datum 0 is the corridor and the hall floor lies at −0.42 m. The manifest is corrected to `datum_z: -0.42` (README command updated; the headset copy and the data release zip are patched separately, see below). `TwinStyle.TwinFloorBelow` moved to `TwinRoot.FloorBelow` (world height); the floor grid still uses it, and Floor snap now puts the twin floor under the viewer on the tracked floor, falling back to the datum rule where no twin floor lies below. Start-up placement keeps the datum. `AutoAlignment.ScanMeshDrop` is removed with its four uses: the system floor, not the scan, was the low one, so the drop put the twin 15 cm low and shifted Auto compare and Reality Select by the same amount.

**Auto align always stops for review.** The start-up path confirmed a confident match without a look. `AutoAlignment.Automatic`, `TakeAutoConfirmed` and the confirm branch of `AcceptAsync` (now `Accept`) are removed, with `toast.autoAligned`. `Confident()` and its thresholds (renamed `Confident*`) still decide when two agreeing background trials move the twin for review. Leaving the page during review puts the twin back as before and now says so (`toast.autoAlignDiscarded`, five languages; no new Chinese glyphs, so the font subsets were not regenerated).

**Two-hand drag only on Roam.** `HandLocomotion.DragEnabled` is set by `InspectorUI.Show` for the Roam page only; a two-hand pinch during Annotate or Select object dragged the view off the aligned room in Twin mode.

**Version and logs.** Setup shows `"v" + Application.version` instead of the stale `meta.version` ("v1.8.0", removed). Each session's log starts with `TwinInspector <version> on <device>`; `World drag start/end` lines record drags; the `Auto alignment` line adds `floorPoints=` (scanned floor points that set the height; under 50, the height came from the twin's main floor).

**Not in code.** Back up `files/` from the headset before installing. Patch the headset's HG E3 manifest in place (pull, set `datum_z`, push as `.pending`, `mv`), the same in `work/twin/HG_E3_Hall/manifest.json` and in `twin-HG_E3_Hall.zip` of the data release. The SAM models were already on the test headset (`sam=True` in the log). The shoulder ray (1.12.0) has not been tried on the headset yet; test it before changing it.

**Tests.** `DockTests`: `BothIsTheDefaultInput` replaces `FingertipTapIsTheDefaultInput`; the rest-angle test asserts `|rest| >= half` instead of `CoversCentre`. `tools/check_text_fit.py` checks the new toast and drops the removed ones. Not yet run in Unity or on the headset at the time of writing.

## v1.13.1 — SAM models in the APK — 2026-12-08

Select object needed a separate `push_twin.ps1 -Models` after every fresh install; without it Reality select silently fell back to the 1 m box with Area + / − (the 8 Dec evening screenshots). The models are now packaged:

**Where they live.** `models.json` and the two `.sentis` files moved from `tools/sam/models/` to `TwinInspector/Assets/StreamingAssets/sam/` (git mv, same blobs); `MODELS.md` moved to `tools/sam/`. `TwinPaths.BundledModelsRoot` names the folder; `TwinPaths.ModelsRoot` is now a property: the packaged folder in the Editor, `files/models` on the headset. `Settings.editorModelsPath` is removed (field, property and asset line).

**Install on first start.** The model loader needs a file path, and packaged files sit inside the APK, so `SamModels.LoadAsync` copies the two models (`TwinPaths.CopyToFileAsync`, through a `.pending` file) and then `models.json` into `files/models` when the copy there is missing, has a different manifest, or fails its hash check; the hashes are checked at every start as before. It runs once per session and is shared by Select object and the older Pick object. Log: `SAM models installed from the APK (<revision>) in <n> ms`. A failure still leaves Select object on its point and box fallback.

**Removed and changed tools.** `push_twin.ps1 -Models` is removed. `verify_apk.py` now requires both models in `assets/sam/` with the manifest's hashes and only those two `.sentis` files, still forbids ONNX and checkpoints, and allows up to 150 MB: the models add about 40 MB compressed, so the APK (about 130 MB) no longer fits GitHub's 100 MB file limit and is shared as a file or release asset. `SamModelSerializer` writes to `StreamingAssets/sam` directly (without the `.bak` that `JsonStore` keeps, which would be packaged). `tools/unity/finish_sam_import_v13.cs` and `pick_cancel_v13.cs` follow the new path. `tools/sam/README.md` and `MODELS.md` no longer call the feature disabled by default.

**Tests.** `verify_apk.py` passes on a test package built from `StreamingAssets` and fails with a clear message without the models. Unity compile, EditMode tests and the device install are not yet run at the time of writing.
