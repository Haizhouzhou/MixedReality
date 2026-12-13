# TwinInspector

TwinInspector is a Unity application for inspecting a scanned building on Samsung Galaxy XR. It lays the building's 2022 digital twin over camera passthrough and aligns it to the room by hand, with surveyed markers or automatically from the headset's scene mesh. It finds where the room has changed since the scan, and stores inspection notes in the building's original coordinates. The same project runs in the Unity Editor with mouse and keyboard, and can replay a recorded headset walk.

**Version 1.16.2** · Android XR · Unity 6000.3.26f1 · package `com.mrtwin.inspector`

[Setup and development guide](TwinInspector/README.md) · [Development notes](TwinInspector/docs/DEVLOG.md) · [Space data releases](https://github.com/Haizhouzhou/MixedReality/releases)

![TwinInspector comparison controls above the four-part spatial tool strip](TwinInspector/docs/screenshots/v12-mode.png)

*The inspection panel sits above the tool strip in a shared world-space dock. All images on this page are captures from the Unity Editor.*

## What it does

- **Spaces.** At start the app asks which space to inspect: Foyer EO Nord and E Nord 2026 (our 2026 NavVis scans of the EO and E foyers around the E3 lecture hall), Foyer Nord E3 (HG E3 Hall, floor E, 2022), Foyer Süd E7 (HG E7 Hall), HG Main Hall, CAB Main Hall, CAB G Floor or CAB G Floor HD. Each space keeps its own alignment, annotations and dismissed changes.
- **Views.** Reality, Twin or Overlay. Colour or Technical rendering, opacity, and a Lens that reveals the twin around the pointed surface. In Twin mode you can roam the model.
- **Alignment.** Drag by hand, enter surveyed marker poses, adjust numerically, or use **Auto align**, which matches the scene mesh's walls, floor and ceiling to the twin. The result is kept relative to the room when the system recentres the view.
- **Auto compare.** Walk with Compare on. The scene mesh is coloured by how much of each 1 m block has been scanned. Clear differences from the twin are boxed as Missing, New or Changed (moved). Smaller ones are marked **to check**. See [below](#auto-compare).
- **Annotations.** Missing, New, Changed, Note, Remove and Keep, as points or regions. **Select object** picks a whole object in the twin (offline SAM 2.1 labels) or in reality (SAM on the calibrated camera frame). Export to JSON, CSV and OBJ.
- **Walking.** The app keeps the twin fixed to the room while you walk, and offers **Continue here** before the system's 1.5 m start-point boundary fades the view.
- **Languages.** English, 中文, Deutsch, Français and Italiano. Chinese, French and Italian are machine translated and unreviewed.

| Section | Use |
| --- | --- |
| **01 Mode** | Reality, Twin or Overlay; Colour or Technical; opacity; Lens. |
| **02 Align** | Hand drag, markers, numeric adjustment, Auto align, Forget alignment. |
| **03 Annotate** | Place or select an annotation; Auto compare. |
| **04 List** | Annotations and change candidates: confirm, dismiss, retype, delete, export. |

The gear cell left of the strip opens **00 Setup**: switch space, Preferences (language, input, menu position, sound), Guide, Diagnostics, **Rater UI** (asks first, then switches to the demo-day UI) and Close.

### Demo day (rater UI)

From 1.14.0 the app starts in the rater UI for the demo-day stand; from 1.16.0 that is Foyer EO Nord, our 2 Dec 2026 scan of the venue. It opens that space without asking and shows a Start card, which works once the operator has aligned the space: Auto align from a short headset scan first, or the two floor marks measured on the scan, which ship with it. From 1.16.1 the strip follows the poster's four steps for a first-time wearer standing on a mat: **01 Scan** (the scan alone, its date named, fading to the room when the wearer steps off), **02 Align** (the scan as lines on the room, with the fit the operator got: centimetres and share of the walls for Auto align, or the floor marks), **03 What's new** (blue boxes for new objects, red for objects in the scan that are gone, yellow for moved ones; pinch one to select it, then Confirm or Dismiss it, Undo for 5 s) and **04 Findings** (the confirmed findings drawn in the scan, with a count of each kind and of the dismissed boxes). Of the fainter to-check boxes, only the strong ones for new objects are offered. People standing around are not reported, and the operator can hide Missing objects.

Tapping the strip's left cell (it shows the version) asks first: **Switch** to the Classic UI, open the **Operator** page, or Cancel. Holding it for 2 s (or F12 in the Editor) still opens the operator pages directly: **Next rater** (export the findings, clear them and bring back dismissed boxes), **Idle**, and **Set up**: Alignment (Auto align with walls counted above the space's wall height, 2.2 m at Foyer EO Nord, so poster panels are ignored; fine steps around the operator; Snap to floor; Save), **Floor marks** (two taped marks that restore the alignment after a restart when anchors fail), Space, the people and missing toggles, Language, Performance and **Classic UI**, which switches back to the four sections above (and the same button switches to the rater UI again).

## Auto compare

![Auto compare in the Editor replay: a clear Missing (red), and to-check boxes for smaller differences](TwinInspector/docs/screenshots/v110-compare-hints.png)

*Replay of a recorded walk on CAB G Floor with test edits in the twin. The red box is a clear Missing; the fainter boxes are "to check".*

Rays from the head to the scene mesh are followed through the twin, cut into 0.2 m cells. A ray that passes through a twin surface and ends well behind it means **Missing**. A ray that stops well in front of the twin means **New**. A Missing and a New of similar size close together are one **Changed** (moved) object.

- **Clear changes** need three agreeing rays per cell, 5 s of persistence, a cluster of at least 12 cells, and about 1 m² of surface. That is roughly a small cabinet. They must also sit next to a scanned block. If the twin looks misaligned, nothing is offered.
- **To check**: a smaller cluster (from 0.2 m²) gets a fainter box. Walk up to it and look. If it was noise seen from afar, it goes away after 4 s up close. Confirm or Dismiss it like any change.
- Objects **against a wall or in a corner** have their own rules, because the wall's cells would otherwise hide them.
- The compare page shows the **area not checked yet** at the edge of the scan. An empty list there does not mean nothing changed.

`Editor/ChangeBenchmark.cs` scores the detector on a recorded walk with known edits. In that recording, the v1.10.0 results were:

| Case | Result |
| --- | --- |
| No edits, aligned or misaligned by 5–8 cm or 1–1.5° | no false changes; 1–3 to check |
| Box in the open, 0.6–0.8 m | found as a change (8/8) |
| Box in the open, 0.2–0.4 m | change or strong "to check" (12/12) |
| Box at a wall or in a corner, 0.8 m | found as a change (4/4) |
| Box at a wall or in a corner, 0.2–0.6 m | change or "to check" in 12 of 16; the 0.2–0.3 m boxes in two tight corners are missed |
| Furniture removed from the twin | found as New; a thin slice inside a counter is not |

Details, thresholds and the rules that were tried and dropped are in the [guide](TwinInspector/README.md#auto-compare-scan-coverage-changes-recording-and-replay).

## Views and annotations

| Colour | Technical |
| --- | --- |
| ![HGE hall with sampled scan colours](TwinInspector/docs/screenshots/v12-hall-colour.png) | ![Same hall and camera with architectural edges and elevation contours](TwinInspector/docs/screenshots/v12-hall-technical.png) |

Colour keeps the scan's sampled colours. Technical uses plain shading, crease and silhouette lines, and 0.5 m elevation contours. The datum grid follows the building's coordinates, with 1 m ticks and 10 m lines.

| Type selection | Annotation list |
| --- | --- |
| ![Annotation types with distinct geometric symbols](TwinInspector/docs/screenshots/v12-picker.png) | ![Annotation list with type, index, distance and editing controls](TwinInspector/docs/screenshots/v12-list.png) |

Each annotation type has its own glyph and colour: Missing is a red circle with a minus, New a blue square with a plus, Changed a yellow triangle with a delta, and Note a grey diamond. Labels face the viewer.

Hands tap buttons with a fingertip within reach of a panel, and point and pinch beyond it (Both, the default; Setup → Preferences → Input chooses Tap or Pinch only). Controllers work the same way. The dock sits to the right, 45 cm away and 20 cm below the eyes, with its inner edge kept out of the line of sight. It stays still in the room and moves only when you step away, turn away or turn past it. Summon it with the palm up, or pin it.

## Run the application

### Unity Editor

1. Clone this repository. Open the **`TwinInspector` folder** in Unity **6000.3.26f1**.
2. Open `Assets/_TwinInspector/Scenes/Inspector.unity` and enter Play mode.

The packaged hall demo loads when no external data is present. To replay a recorded headset walk instead of the simulator, choose **TwinInspector → Scan replay → Choose recording…**.

| Input | Action |
| --- | --- |
| Right mouse + move | Look around |
| W / A / S / D, E / Q | Move |
| Left mouse | Operate UI, place or select |
| 1 / 2 / 3 / 4 | Mode / Align / Annotate / List |
| Tab | Show the dock |

### Samsung Galaxy XR

The app runs standalone on the headset. A computer is needed only to install it, transfer space data and fetch recordings or exports. Build the APK in Unity (File → Build Profiles → Android → Build), connect the headset with USB debugging enabled, and run:

```bash
adb install -r TwinInspector-1.16.2.apk
```

```bash
adb shell am start -n com.mrtwin.inspector/com.unity3d.player.UnityPlayerGameActivity
```

Grant the camera, scene-understanding and hand-tracking permissions. The APK includes Foyer EO Nord and E Nord 2026 (our 2026 scans) and both 2022 foyers (HG E3 and E7 Hall) in full detail, reduced-detail HG Main Hall and CAB Main Hall, and the MobileSAM models for Select object, which the app installs into its storage on first start. Full-detail spaces are in the [`data-2026-12-02` release](https://github.com/Haizhouzhou/MixedReality/releases/tag/data-2026-12-02); see [Download space data](TwinInspector/README.md#download-space-data-from-github-releases).

The version is **1.16.2**, Android version code **28**. The APK is about 265 MB, over GitHub's 100 MB file limit, so share it as a release asset or file rather than committing it. `-r` keeps the app's data when the APK is signed with the same key. An APK built on another computer must replace an uninstalled app, which deletes its data.

## Release history

| Version | Changes |
| --- | --- |
| 1.16.2 | From the 13 Dec headset log at Foyer EO Nord: the twin now follows the system floor when a recenter moves it (it rose by about 1 m twice when the headset was taken off and put on, leaving the twin floor at waist height); the compare gate counts only viewed blocks and stops at 20 % covered in the rater UI (a good alignment reached 22-47 %, the 50 % gate hid every change); every view shows every annotation (the Findings step in the Twin view showed none of the findings confirmed in Reality, and annotations made on the twin were hidden in Reality); Confirm and Save return at once after saving the pose, and the persistent anchor, which this headset mostly fails to save after 10 s, is saved in the background |
| 1.16.1 | Demo steps in the poster's order (01 Scan, 02 Align, 03 What's new, 04 Findings); the Align step names the fit (Auto align centimetres and wall share, or floor marks); visitors see Missing and moved boxes as well as New, with to-check boxes only for new objects; Confirm or Dismiss a box, and Next rater brings dismissed boxes back; findings drawn in the scan with a count per kind |
| 1.16.0 | Demo default Foyer EO Nord, the EO level of our 2026 stair scan (1.15.0 had shipped floor E under that name); built-in floor marks align it without a headset scan; Start waits for an alignment; texts name the scan date; wall height per space (2.2 m at EO); the demo space resets on update; space lists as pages of buttons instead of a scroll list |
| 1.15.0 | Our 2 Dec 2026 NavVis + NKSR scans as full-detail spaces; `ReleaseBuild.Android` batch build |
| 1.14.1 | A tap on the dock's left cell asks before switching between the rater and Classic UI and also opens the operator page; Setup has a Rater UI button; the 2 s hold stays as a fallback |
| 1.14.0 | Demo day: rater UI (Start, Overlay, Twin, What's new, Findings) and a hidden operator page (Next rater, Idle, alignment with wall height, fine steps around the viewer, floor marks, Classic UI); both foyers in full detail in the APK, Foyer Nord (HG E3) by default; 72 Hz with a 500k triangle budget, opaque Twin view and tiles kept while standing; Twin fades to the room on stepping off; still-rater change thresholds (4 m) with a person filter and New only |
| 1.13.1 | MobileSAM models packaged in the APK and installed on first start; `push_twin.ps1 -Models` removed |
| 1.13.0 | Fixes from the 8 Dec headset test: Both input and a closer menu by default; the menu no longer moves while read; no hand ray through panels in Tap mode; Select object in Overlay, and on unlabelled spots MobileSAM runs in the same pinch; auto align always stops for review; scan no longer lowered 15 cm; Floor snap uses the twin floor under you; two-hand drag only on Roam; HG E3 datum −0.42 m; version shown from the build; version, drag and floor-point log lines |
| 1.12.3 | Hand ray thick black over everything; scan shown and matched 15 cm lower; floor probe log for fingertip, scan, twin and system floor |
| 1.12.2 | A wall is a vertical surface that rises from the floor to 2 m or more, counted whole; desks and cabinets are not walls |
| 1.12.1 | Hand ray always shown, wider and in the accent red; a tap keeps its fingertip across panel edges |
| 1.12.0 | Space directory always uses the hand ray and pinch; hand ray from the shoulder through the knuckles; auto align ignores walls below 2 m (replaced in 1.12.2); floor grid lies on the twin floor under the viewer |
| 1.11.0 | Menu stays still beside the line of sight and moves only when needed; Select object in Twin mode draws a ray and dot like Reality mode, with aim logging; scanned floor shows green again |
| 1.10.1 | Select object: SAM work spread over frames, pointer follows the hand while processing, aim diagnostics; scan colours no longer draw over the panels |
| 1.10.0 | Auto compare: "to check" tier for small and cornered differences, wall and corner rules, unchecked-area readout, benchmark |
| 1.9.0 | Auto compare: scan coverage colours, depth-based change detection, scan recording and Editor replay. Replaces the triangle diff |
| 1.8.0 | Twin objects from offline SAM 2.1 labels; Reality select on the calibrated camera frame; Reality and Twin annotations kept apart |
| 1.7.0 | Select object in the twin and in reality; Remove and Keep types |
| 1.6.x | Recenter handling, Continue here, auto align at start-up with ceiling matching, lazily following menu, Tap input, CAB G Floor spaces |
| 1.5.x | Automatic alignment from the scene mesh; Forget alignment |
| 1.4.x | Inspection spaces, 00 Setup, Chinese UI, body-relative dock with palm summon |
| 1.3 | Change candidates, region annotations, exports, guide, four languages, MobileSAM prototype |

## Verification

v1.10.0 was checked on 3 December 2026 in the Unity Editor:

- All 15 `ChangeDetectorTests` pass. The full EditMode suite passes except two older tests, `CameraModelTests.DirectionInvertsProjectionWithDistortion` and `DepthSelectionTests.SamOutlineKeepsATouchingObjectOut`, which also failed before this release.
- The benchmark results are as in the table above.
- In a Play-mode replay of the CAB G Floor recording with test edits, the only clear change shown at any time was the real one. The edits under 0.4 m appeared as strong "to check" items, and confirming one stored an annotation.

These releases have not yet been run on the headset. Earlier checks are in [the verification history](TwinInspector/docs/VERIFICATION.md), with [evidence](TwinInspector/docs/evidence/) and the [device acceptance procedure](TwinInspector/README.md#device-acceptance-run).

## Repository layout

```text
TwinInspector/                       Unity project
  Assets/_TwinInspector/             Application code, shaders, prefabs, scene, tests
  Assets/StreamingAssets/twins/      Packaged spaces and spaces.json index
  docs/                              Development notes, screenshots and verification evidence
tools/                               Scan processing, deployment, recordings and Unity scripts
```

Raw scans, intermediate meshes, recordings and Unity caches are not in Git. The [guide](TwinInspector/README.md) documents coordinates, the build and the tile pipeline.

## Credits

The hall geometry is derived from the **LaMAR HGE** dataset by ETH Zurich and Microsoft, scan `navvis_2022-02-06_12.55.11`. Redistributed tiles keep **CC BY-SA 4.0**; the [bundled notice](TwinInspector/Assets/StreamingAssets/twins/HG_MainHall/LICENSE.txt) records the source and processing changes.

The CAB entrance hall (`CAB_MainHall`) is derived from the **LaMAR CAB** dataset, scan `navvis_2022-06-25_11.14.36`; its [notice](TwinInspector/Assets/StreamingAssets/twins/CAB_MainHall/LICENSE.txt) records the same CC BY-SA 4.0 terms.

Foyer EO Nord (`HG_EO_Nord_2026`, the EO level of dataset `2026-12-02_11.11.31`) and E Nord 2026 (`HG_E_Nord_2026`, dataset `2026-12-02_10.24.48`) are our own NavVis scans of ETH Zurich HG, with surfaces reconstructed by NKSR 1.0.3 ([`tools/nksr_reconstruct.py`](tools/nksr_reconstruct.py)). They are released under **CC BY 4.0**; the [bundled notice](tools/licences/NAVVIS_2026.txt) records the source and processing changes.

The interface uses **Inter 4.1** by Rasmus Andersson and a subset of **Noto Sans SC**, both under the SIL Open Font License. Unity, Google XR and other dependency notices remain with their packages.

The live object selector uses [MobileSAM](https://github.com/ChaoningZhang/MobileSAM) (Apache-2.0); model provenance and hashes are in [the model contract](tools/sam/MODELS.md).
