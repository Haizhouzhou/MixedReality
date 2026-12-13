using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace TwinInspector.Tests
{
    /// <summary>v1.14.0 demo day: the pure parts of the stand (wall height, fine steps around the operator, floor marks, the
    /// fade to reality, the person filter and the 3D pick of a change); v1.16.1: the poster's step order, the fit line, the
    /// hints raters see and the findings summary; v1.16.2: annotations in every view.</summary>
    public sealed class DemoDayTests
    {
        static uint Span(float low, float high)
        {
            uint m = 0; for (int b = AutoAligner.WallColumns.HeightBin(low); b <= AutoAligner.WallColumns.HeightBin(high); b++) m |= 1u << b; return m;
        }

        [Test] public void PosterPanelsAreNotWallsAboveTheDemoWallHeight()
        {
            var panel = Span(0, 2.15f); var wall = Span(0, 2.7f);
            Assert.That(AutoAligner.WallColumns.TallMask(panel, 2f), Is.True, "2 m: a 2.15 m poster panel passes for a wall");
            Assert.That(AutoAligner.WallColumns.TallMask(panel, 2.4f), Is.False, "2.4 m: the panel is left out");
            Assert.That(AutoAligner.WallColumns.TallMask(wall, 2.4f), Is.True, "a real wall still counts");
            Assert.That(AutoAligner.WallColumns.TallMask(wall, 2.6f), Is.True);
        }

        [Test] public void WallHeightChoicesSnapAndCycle()
        {
            Assert.That(DemoPreferences.Snap(2.35f), Is.EqualTo(2.4f).Within(1e-4f));
            Assert.That(DemoPreferences.Snap(9f), Is.EqualTo(2.6f).Within(1e-4f));
            Assert.That(DemoPreferences.NextWallTop(2f), Is.EqualTo(2.2f).Within(1e-4f));
            Assert.That(DemoPreferences.NextWallTop(2.6f), Is.EqualTo(2f).Within(1e-4f), "after the largest the smallest");
        }

        [Test] public void FineStepsTurnAroundTheViewerNotTheTwinOrigin()
        {
            var position = new Vector3(14, .3f, -22); var rotation = Quaternion.Euler(0, 30, 0);
            var viewer = new Vector3(1, 1.6f, 2); var forward = new Vector3(.3f, -.2f, 1);
            var under = new Vector3(viewer.x, 0, viewer.z); // the twin point under the viewer, on the floor
            var local = Quaternion.Inverse(rotation) * (under - position);
            var (p, r) = ManualAlignment.AroundViewer(position, rotation, viewer, forward, 0, 0, 0, .25f);
            var after = p + r * local;
            Assert.That(Vector3.Distance(after, under), Is.LessThan(1e-3f), "what lies under the viewer stays put");
            Assert.That(Quaternion.Angle(r, rotation), Is.EqualTo(.25f).Within(.02f));
            // The twin origin, 25 m away, swings instead: 0.25° there is about 11 cm.
            Assert.That(Vector3.Distance(p, position), Is.InRange(.09f, .13f));
        }

        [Test] public void FineStepsMoveAlongTheFlattenedView()
        {
            var (p, _) = ManualAlignment.AroundViewer(Vector3.zero, Quaternion.identity, new Vector3(0, 1.6f, 0), new Vector3(0, -.9f, .1f), .05f, .01f, 0, 0);
            Assert.That(p.x, Is.EqualTo(.05f).Within(1e-4f), "right of a view looking +Z and down is +X");
            Assert.That(p.z, Is.EqualTo(.01f).Within(1e-4f), "forward stays level");
            Assert.That(p.y, Is.EqualTo(0).Within(1e-6f));
        }

        [Test] public void TwoFloorMarksRestoreTheTwinPose()
        {
            var rotation = Quaternion.Euler(0, 37, 0); var position = new Vector3(3, -.42f, 5);
            var aLocal = new Vector3(-12.3f, .42f, 4.1f); var bLocal = new Vector3(-10.1f, .42f, 6.6f);
            var aWorld = position + rotation * aLocal; var bWorld = position + rotation * bLocal;
            var (p, r) = LandmarkRestore.Solve(aLocal, bLocal, aWorld, bWorld);
            Assert.That(Vector3.Distance(p, position), Is.LessThan(1e-3f));
            Assert.That(Quaternion.Angle(r, rotation), Is.LessThan(.01f));
            // Marks pinched 2 cm off still give the pose within a few centimetres and a fraction of a degree.
            var (p2, r2) = LandmarkRestore.Solve(aLocal, bLocal, aWorld + new Vector3(.02f, 0, 0), bWorld + new Vector3(0, 0, -.02f));
            Assert.That(Vector3.Distance(p2 + r2 * aLocal, aWorld), Is.LessThan(.04f));
            Assert.That(Quaternion.Angle(r2, rotation), Is.LessThan(1f));
        }

        [Test] public void TheTwinFadesToRealityWhenTheRaterStepsOff()
        {
            Assert.That(TwinStyle.SafetyTarget(0, 0), Is.EqualTo(1).Within(1e-4f), "on the mat: solid");
            Assert.That(TwinStyle.SafetyTarget(.45f, 0), Is.EqualTo(1).Within(1e-4f), "leaning stays solid");
            float half = TwinStyle.SafetyTarget(.7f, 0);
            Assert.That(half, Is.InRange(.2f, .95f), "fading");
            Assert.That(TwinStyle.SafetyTarget(1.2f, 0), Is.LessThan(.15f), "a step off the mat: the room shows");
            Assert.That(TwinStyle.SafetyTarget(.1f, 1.2f), Is.LessThan(.15f), "walking fast, even on the mat");
        }

        // ---- Person filter: spans on 0.2 m cells ----

        static ChangeDetector Detector() => new ChangeDetector(new ScanCoverage(ScanCoverage.Parameters.Default), DemoCompareProfile.Detector(ChangeDetector.Parameters.Default));

        /// <summary>The cells a vertical surface touches: a footprint polyline (twin X, Y), from the floor to a height.</summary>
        static ChangeDetector.Change Upright(float height, params Vector2[] footprint) => UprightFrom(0, height, footprint);

        /// <summary>As <see cref="Upright"/>, but New only from <paramref name="bottom"/> up (what the detector finds: never the
        /// cells next to the floor, and from the mat often only the upper body).</summary>
        static ChangeDetector.Change UprightFrom(float bottom, float height, params Vector2[] footprint)
        {
            var cells = new HashSet<Vector3Int>();
            for (int i = 0; i + 1 < footprint.Length; i++)
                for (int s = 0; s <= 40; s++)
                {
                    var q = Vector2.Lerp(footprint[i], footprint[i + 1], s / 40f);
                    for (float z = bottom + .05f; z < height; z += .1f) cells.Add(new Vector3Int(Mathf.FloorToInt(q.x / .2f), Mathf.FloorToInt(q.y / .2f), Mathf.FloorToInt(z / .2f)));
                }
            var list = cells.ToArray();
            var centroid = list.Aggregate(Vector3.zero, (sum, c) => sum + ((Vector3)c + Vector3.one * .5f) * .2f) / list.Length;
            var min = list.Aggregate(new Vector3Int(999, 999, 999), Vector3Int.Min); var max = list.Aggregate(new Vector3Int(-999, -999, -999), Vector3Int.Max);
            return new ChangeDetector.Change { Kind = CandidateKind.New, Cells = list, Centroid = centroid, Min = (Vector3)min * .2f, Max = ((Vector3)max + Vector3.one) * .2f };
        }

        /// <summary>The two faces of a w × d box turned by <paramref name="degrees"/> that a viewer at -X sees.</summary>
        static Vector2[] Front(Vector2 centre, float w, float d, float degrees)
        {
            float a = degrees * Mathf.Deg2Rad; var u = new Vector2(Mathf.Cos(a), Mathf.Sin(a)); var v = new Vector2(-u.y, u.x);
            var corners = new[] { centre - u * (w / 2) - v * (d / 2), centre + u * (w / 2) - v * (d / 2), centre + u * (w / 2) + v * (d / 2), centre - u * (w / 2) + v * (d / 2) };
            int first = 0; for (int i = 1; i < 4; i++) if (corners[i].x < corners[first].x) first = i;
            return new[] { corners[(first + 3) % 4], corners[first], corners[(first + 1) % 4] };
        }

        [Test] public void StandingPeopleAreFilteredAtAnyHeading()
        {
            var detector = Detector();
            foreach (float degrees in new[] { 0f, 30f, 45f, 60f, 90f })
                foreach (var centre in new[] { new Vector2(3.03f, 2.97f), new Vector2(3.1f, 3.1f), new Vector2(2.92f, 3.05f) })
                {
                    var person = Upright(1.75f, Front(centre, .55f, .35f, degrees));
                    Assert.That(detector.PersonShaped(person), Is.True, $"person at {degrees}° {centre}: {detector.HorizontalSpan(person.Cells, person.Centroid):F2} m across");
                }
        }

        [Test] public void PeopleSeenFromTheKneesOrTheWaistUpAreStillPeople()
        {
            // New cells start 0.4 m above the floor at the earliest, so what counts is how high the top is above the floor,
            // not the cluster's own height (a 1.55 m person seen from 0.4 m up spans 1.2 m of cells).
            var detector = Detector(); var front = Front(new Vector2(3.03f, 2.97f), .55f, .35f, 30);
            Assert.That(detector.PersonShaped(UprightFrom(.4f, 1.75f, front)), Is.True, "1.75 m person, New from 0.4 m up");
            Assert.That(detector.PersonShaped(UprightFrom(.4f, 1.55f, front)), Is.True, "1.55 m person, New from 0.4 m up");
            Assert.That(detector.PersonShaped(UprightFrom(1f, 1.75f, front)), Is.True, "only the upper body is New");
            Assert.That(detector.PersonShaped(UprightFrom(.4f, 1.25f, Front(new Vector2(3, 3), .6f, .5f, 0))), Is.False, "a 1.25 m counter, New from 0.4 m up, stays a change");
        }

        [Test] public void PosterPanelsTablesAndCasesAreKept()
        {
            var detector = Detector();
            foreach (float degrees in new[] { 0f, 30f, 45f, 90f })
            {
                var poster = Upright(2f, Front(new Vector2(3.05f, 3.05f), 1.15f, .1f, degrees));
                Assert.That(detector.PersonShaped(poster), Is.False, $"poster panel at {degrees}°: {detector.HorizontalSpan(poster.Cells, poster.Centroid):F2} m across");
            }
            Assert.That(detector.PersonShaped(Upright(1.1f, Front(new Vector2(3, 3), .7f, .7f, 0))), Is.False, "standing table: too low");
            Assert.That(detector.PersonShaped(Upright(.6f, Front(new Vector2(3, 3), .6f, .6f, 20))), Is.False, "case: too low");
            Assert.That(new ChangeDetector(new ScanCoverage(ScanCoverage.Parameters.Default), ChangeDetector.Parameters.Default).P.FilterPersonShapes, Is.False,
                "the walking inspection keeps everything");
        }

        // ---- Picking a change in the room ----

        [Test] public void APinchRayHitsAChangeBox()
        {
            var min = new Vector3(2, 2, 0); var max = new Vector3(2.6f, 2.6f, .8f);
            Assert.That(AnnotationVisuals.BoxHit(new Vector3(0, 2.3f, 1.6f), new Vector3(1, 0, -.4f).normalized, min, max, out float d), Is.True);
            Assert.That(d, Is.InRange(2f, 2.4f));
            Assert.That(AnnotationVisuals.BoxHit(new Vector3(0, 2.3f, 1.6f), new Vector3(1, 0, .2f).normalized, min, max, out _), Is.False, "over the top");
            Assert.That(AnnotationVisuals.BoxHit(new Vector3(0, 2.3f, 1.6f), new Vector3(-1, 0, -.4f).normalized, min, max, out _), Is.False, "behind the ray");
        }

        /// <summary>The rater texts name the scan day, not the year: our NavVis scan was made 12 days before the demo.</summary>
        [Test] public void RaterTextsNameTheScanDay()
        {
            var en = "Jan,Feb,Mar,Apr,May,Jun,Jul,Aug,Sep,Oct,Nov,Dec".Split(',');
            Assert.That(InspectorUI.FormatScanDate("navvis_2026-12-02_11.11.31", "{0} {1} {2}", en, "2026"), Is.EqualTo("2 Dec 2026"));
            Assert.That(InspectorUI.FormatScanDate("navvis_2022-02-06_12.55.11", "{0}. {1} {2}", "Jan.,Feb.,März,Apr.,Mai,Juni,Juli,Aug.,Sep.,Okt.,Nov.,Dez.".Split(','), "2022"), Is.EqualTo("6. Feb. 2022"));
            Assert.That(InspectorUI.FormatScanDate("navvis_2026-12-02_11.11.31", "{2}-{3:00}-{0:00}", "1,2,3,4,5,6,7,8,9,10,11,12".Split(','), "2026"), Is.EqualTo("2026-12-02"));
            Assert.That(InspectorUI.FormatScanDate("none", "{0} {1} {2}", en, "2022"), Is.EqualTo("2022"), "no date in the name");
        }

        /// <summary>An update opens the new demo space even if the operator picked another one before (PlayerPrefs survive
        /// adb install -r), and Foyer EO Nord's wall height fits its 2.3 m ceiling.</summary>
        [Test] public void UpdateOpensTheNewDemoSpaceAndWallHeightIsPerSpace()
        {
            Assert.That(DemoPreferences.StoredSpace("HG_E3_Hall", "", "1.16.0", "HG_EO_Nord_2026"), Is.EqualTo("HG_EO_Nord_2026"), "chosen before v1.16");
            Assert.That(DemoPreferences.StoredSpace("HG_E3_Hall", "1.15.0", "1.16.0", "HG_EO_Nord_2026"), Is.EqualTo("HG_EO_Nord_2026"));
            Assert.That(DemoPreferences.StoredSpace("HG_E3_Hall", "1.16.0", "1.16.0", "HG_EO_Nord_2026"), Is.EqualTo("HG_E3_Hall"), "chosen in this version");
            Assert.That(DemoPreferences.StoredSpace("", "1.16.0", "1.16.0", "HG_EO_Nord_2026"), Is.EqualTo("HG_EO_Nord_2026"));
            Assert.That(DemoPreferences.DefaultWallTop(new TwinSpace { id = "HG_EO_Nord_2026", wall_top_m = 2.2f }, true), Is.EqualTo(2.2f).Within(1e-4f));
            Assert.That(DemoPreferences.DefaultWallTop(new TwinSpace { id = "HG_E3_Hall" }, true), Is.EqualTo(2.4f).Within(1e-4f), "rater UI, poster panels");
            Assert.That(DemoPreferences.DefaultWallTop(new TwinSpace { id = "HG_E3_Hall" }, false), Is.EqualTo(AutoAligner.WallTopMin).Within(1e-4f));
        }

        /// <summary>Foyer EO Nord's built-in marks are round pillars: a pinch at the near side of a pillar's foot plus one radius
        /// along the line of sight finds its centre, at any heading; floor marks (radius 0) stay where they are pinched.</summary>
        [Test] public void APinchAtAPillarsFootFindsItsCentre()
        {
            var centre = new Vector3(3, 0, 4); const float radius = .27f;
            foreach (var eye in new[] { new Vector3(0, 1.6f, 0), new Vector3(6, 1.6f, 1), new Vector3(3, 1.6f, 9) })
            {
                var toward = centre - eye; toward.y = 0; var near = centre - toward.normalized * radius;
                Assert.That(Vector3.Distance(LandmarkRestore.PastPillar(near, eye, radius), centre), Is.LessThan(1e-4f));
            }
            Assert.That(LandmarkRestore.PastPillar(centre, Vector3.zero, 0), Is.EqualTo(centre));
        }

        static void InEnglish(System.Action test)
        {
            string saved = InteractionPreferences.Language, previous = L.Language;
            try { L.Language = "en"; test(); }
            finally { L.Language = previous; InteractionPreferences.Language = saved; L.ClearMissing(); }
        }

        /// <summary>v1.16.1: the rater steps follow the poster's columns (Scan, Align, What's new, Findings), on the strip too.</summary>
        [Test] public void RaterStepsFollowThePoster()
        {
            CollectionAssert.AreEqual(new[] { "demoTwin", "demoOverlay", "demoChanges", "findings" }, InspectorUI.DemoSteps);
            InEnglish(() =>
            {
                Assert.That(L.Get("demo.step.twin"), Is.EqualTo("01 / Scan"));
                Assert.That(L.Get("demo.step.overlay"), Is.EqualTo("02 / Align"));
                Assert.That(L.Get("demo.strip.scan") + " " + L.Get("demo.strip.align"), Is.EqualTo("SCAN ALIGN"));
            });
        }

        /// <summary>The Align step says how the twin was placed and how well, and when it was moved by hand afterwards.</summary>
        [Test] public void AlignStepNamesTheFit()
        {
            InEnglish(() =>
            {
                Assert.That(InspectorUI.FitText(true, "auto", .019f, .85f, false), Is.EqualTo("Fit: 1.9 cm on 85 % of the scanned walls (Auto align)."));
                Assert.That(InspectorUI.FitText(true, "auto", .019f, .85f, true), Does.EndWith("then fine steps."));
                Assert.That(InspectorUI.FitText(true, "marks", 0, 0, false), Is.EqualTo("Fit: two floor marks (two pillars)."));
                Assert.That(InspectorUI.FitText(true, "", 0, 0, true), Is.EqualTo("Fit: saved alignment."), "placed another way, or before v1.16.1");
                Assert.That(InspectorUI.FitText(false, "auto", .019f, .85f, false), Is.Empty, "not aligned");
            });
        }

        /// <summary>Raters see clear changes of every kind, but of the faint hints only strong New ones.</summary>
        [Test] public void RatersSeeClearChangesOfEveryKindButOnlyStrongNewHints()
        {
            Assert.That(ChangeCandidates.OffersHint(false, true, CandidateKind.New, true), Is.True);
            Assert.That(ChangeCandidates.OffersHint(false, true, CandidateKind.New, false), Is.False);
            Assert.That(ChangeCandidates.OffersHint(false, true, CandidateKind.Missing, true), Is.False);
            Assert.That(ChangeCandidates.OffersHint(true, false, CandidateKind.Changed, true), Is.False, "New only");
            Assert.That(ChangeCandidates.OffersHint(false, false, CandidateKind.Missing, false), Is.True, "Classic UI: every hint");
        }

        /// <summary>The Findings page counts the confirmed findings by kind and what the rater dismissed.</summary>
        [Test] public void FindingsSummaryCountsKindsAndDismissed()
        {
            InEnglish(() => Assert.That(InspectorUI.FindingsSummary(new[] { AnnotationType.New, AnnotationType.New, AnnotationType.Missing, AnnotationType.Note }, 3),
                Is.EqualTo("2 new \u00b7 1 missing \u00b7 0 moved \u00b7 3 dismissed")));
        }

        /// <summary>v1.16.2: every view shows every annotation. On Dec 13 the Findings step (Twin view) showed none of the
        /// findings confirmed in What's new (Reality), and a Remove made on the twin was gone in Reality.</summary>
        [Test] public void AnnotationsShowInEveryView()
        {
            var reality = new Annotation { view = "reality" }; var twin = new Annotation { view = "twin" };
            Assert.That(AnnotationVisuals.MarkerShown(reality, ViewMode.Twin, false), Is.True, "a finding from What's new, on the Findings step");
            Assert.That(AnnotationVisuals.MarkerShown(twin, ViewMode.Passthrough, false), Is.True, "a Remove made on the twin, seen in Reality");
            Assert.That(AnnotationVisuals.MarkerShown(twin, ViewMode.Twin, true), Is.True);
            Assert.That(AnnotationVisuals.MarkerShown(twin, ViewMode.Overlay, false), Is.False, "a twin annotation still follows the lens in Overlay");
            Assert.That(AnnotationVisuals.MarkerShown(null, ViewMode.Overlay, true), Is.False);
        }
    }
}
