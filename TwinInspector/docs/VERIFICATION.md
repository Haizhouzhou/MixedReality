# Verification history (v1.3 – v1.5.2)

These are the checks recorded for earlier releases, moved from the repository front page. Later releases are listed in the [front page](../../README.md#verification).

v1.5.2 (Forget alignment) was checked on 31 October 2026: the assemblies compile with 0 errors, the solver tests pass in a standalone .NET harness (including recovery of a scrambled twin), the 11 Python tests pass, and `tools/check_text_fit.py` passes for 439 strings. On the Galaxy XR, Forget ran once in HG E3 Hall and logged the alignment forgotten and the twin scrambled. A following auto-alignment and a restart without a saved alignment are not recorded in the log. The Unity Test Runner was not run.

v1.5.1 (dock and change-detection fixes) was checked on 31 October 2026: the Runtime, Editor and Test assemblies compile with 0 errors, the 11 Python tests pass, and `tools/check_text_fit.py` passes for 414 strings. On the Galaxy XR, the fixed build logged the app hiding and returning as the system came to the front and left it (`System in front=`). The Unity Test Runner was not run.

v1.5.0 (automatic alignment) was checked on 25 October 2026. Verified:
- The Runtime, Editor and Test assemblies compile with 0 errors.
- `tools/check_text_fit.py` passes for 379 strings.
- The seven `AutoAlignerTests` pass in a standalone .NET harness. A random-transform stress test recovers 12 of 12 scans to within 0.01° and 3 mm.

On the Galaxy XR in HG E3 Hall, scene meshing delivered up to about 1,200 chunks. Logs from the earlier test builds led to the floor, furniture-band, near-alignment and parallel-wall changes. With the released code, after a headset restart, two matches were marked reliable. Both had 85–86% wall inliers, 1.2 cm RMS, ambiguity 2.4 and a wall-direction constraint of 0.20. One was confirmed and saved as a persistent anchor. Accuracy has not been checked against surveyed ground truth, and the Unity Test Runner was not run.

v1.4.1 (dock placement, pin and palm summon) was checked on 24 October 2026: the Runtime, Editor and Test assemblies compile with 0 errors, the 11 Python tests pass, and `tools/check_text_fit.py` measures 219 labels and readouts in five languages within 95% of their boxes. The user tested the 1.4.1 build on the Galaxy XR and reported no problems; the new `DockTests` were written for the Unity Test Runner, but no run of them was recorded here.

v1.4 was checked on 24 October 2026 (Europe/Paris): the Runtime, Editor and Test assemblies compile with Unity's compiler with 0 errors, the 11 Python tests pass, and the four packaged/transferred spaces pass the tile seam and budget verifiers. On the Galaxy XR, the start-up space choice loaded CAB Main Hall and HG Main Hall (its full Region A data), and Space switching tore down HG Main Hall and started HG E3 Hall; that run exposed a marker-loading fault for unpackaged spaces, after whose fix HG E3 Hall loaded its transferred data. The Unity EditMode tests (including the new space and language tests) were not run for this release, and HG E7 Hall, Chinese rendering and per-space annotation persistence were checked by the user on the headset without log evidence. The v1.3 results below still describe the unchanged inspection features.

The v1.3 build was checked on 23 October 2026 (Europe/Paris).

| Check | Result |
| --- | --- |
| C# compilation | 0 errors, 0 warnings |
| Shader compilation | 0 errors |
| Android OpenXR project validation | 0 issues |
| Unity / Python tests | 32 / 11 passed |
| Desktop interaction | Mouse UI, placement, flight and shortcuts passed |
| Synthetic XRI workflows | Left hand, right hand, left controller and right controller passed independently |
| Persistence and export | Legacy/v2 annotations, region reload, JSON/CSV and scene OBJ patch export passed |
| Geometry fixture | All three edits found: 2 Missing, 1 New, 1 Changed; 1 other candidate |
| Guide and languages | First-launch/reopen passed; 21 states × 4 languages, zero overflow or missing keys/glyphs |
| Experimental SAM | Functional column/wall tests passed; disabled by default because GPU dispatch exceeds frame budget |
| Android package | Build succeeded; ARM64 IL2CPP and all 32 bundled tile hashes verified |

The build reports 354 warnings: 353 from Inference Engine shaders (including unsupported compute variants) and one existing Pipeline Editor-service warning. TwinInspector scripts have zero warnings. SAM stays disabled; these package warnings and device behavior still require evaluation before enabling it. No headset was connected during this verification. Physical hand/controller tracking, near poke, both-eye rendering, runtime OpenXR logs, anchor relocalization and device performance still need a headset acceptance run. The **72 FPS minimum, 90 FPS target and 300-draw-call budget are targets, not measured results**.
