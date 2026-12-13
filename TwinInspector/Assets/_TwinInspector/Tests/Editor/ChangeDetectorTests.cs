using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace TwinInspector.Tests
{
    /// <summary>
    /// Change detection on a synthetic room. The twin is a set of boxes (floor slab, walls, furniture) sampled like the
    /// stored model; the room "now" is another set of boxes seen by a simulated depth sensor (rays from the head, hits
    /// fused per 0.4 m chunk like the headset's scene mesh) while the wearer walks a loop.
    /// </summary>
    public class ChangeDetectorTests
    {
        static ScanCoverage.Parameters P => ScanCoverage.Parameters.Default;
        static ChangeDetector.Parameters D => ChangeDetector.Parameters.Default;

        struct Box { public Vector3 Min, Max; public Box(Vector3 min, Vector3 max) { Min = min; Max = max; } }
        static Box B(float x0, float y0, float z0, float x1, float y1, float z1) => new Box(new Vector3(x0, y0, z0), new Vector3(x1, y1, z1));

        /// <summary>An 8 × 6 m room: floor slab with its top at z = 0, 0.2 m walls 2.6 m high.</summary>
        static List<Box> Room() => new List<Box>
        {
            B(-.2f, -.2f, -.2f, 8.2f, 6.2f, 0),
            B(-.2f, -.2f, 0, 8.2f, 0, 2.6f), B(-.2f, 6, 0, 8.2f, 6.2f, 2.6f),
            B(-.2f, 0, 0, 0, 6, 2.6f), B(8, 0, 0, 8.2f, 6, 2.6f),
        };
        static List<Box> With(List<Box> boxes, params Box[] more) { var list = new List<Box>(boxes); list.AddRange(more); return list; }
        static readonly Box Cabinet = B(4.5f, 2.6f, 0, 5.5f, 3.4f, .9f);

        static Matrix4x4 Swap { get { var m = Matrix4x4.zero; m.m00 = m.m12 = m.m21 = m.m33 = 1; return m; } }
        static Vector3 World(Vector3 twin) => new Vector3(twin.x, twin.z, twin.y);

        static ScanCoverage Twin(List<Box> boxes, ScanCoverage.Parameters p)
        {
            var c = new ScanCoverage(p); int n = 0;
            foreach (var b in boxes)
            {
                var (v, normals, t) = Mesh(b); var area = new Dictionary<Vector3Int, float>();
                c.AddTwin("box" + n++, ScanCoverage.SampleTwin(v, normals, t, p, area), area);
            }
            return c;
        }

        /// <summary>The six faces of a box, four vertices each with the face's outward normal.</summary>
        static (Vector3[] v, Vector3[] n, int[] t) Mesh(Box b)
        {
            var v = new List<Vector3>(); var n = new List<Vector3>(); var t = new List<int>();
            for (int axis = 0; axis < 3; axis++) for (int side = 0; side < 2; side++)
            {
                int u = (axis + 1) % 3, w = (axis + 2) % 3;
                var normal = Vector3.zero; normal[axis] = side == 0 ? -1 : 1;
                int o = v.Count;
                for (int k = 0; k < 4; k++)
                {
                    var p = Vector3.zero;
                    p[axis] = side == 0 ? b.Min[axis] : b.Max[axis];
                    p[u] = (k == 1 || k == 2) ? b.Max[u] : b.Min[u];
                    p[w] = k >= 2 ? b.Max[w] : b.Min[w];
                    v.Add(p); n.Add(normal);
                }
                t.AddRange(new[] { o, o + 1, o + 2, o, o + 2, o + 3 });
            }
            return (v.ToArray(), n.ToArray(), t.ToArray());
        }

        static bool Hit(Box b, Vector3 origin, Vector3 direction, out float distance)
        {
            float near = 0, far = float.MaxValue; distance = 0;
            for (int i = 0; i < 3; i++)
            {
                if (Mathf.Abs(direction[i]) < 1e-8f) { if (origin[i] < b.Min[i] || origin[i] > b.Max[i]) return false; continue; }
                float a = (b.Min[i] - origin[i]) / direction[i], c = (b.Max[i] - origin[i]) / direction[i];
                if (a > c) (a, c) = (c, a);
                near = Mathf.Max(near, a); far = Mathf.Min(far, c);
                if (near > far) return false;
            }
            distance = near; return near > 0;
        }

        /// <summary>The wearer and the headset: rays from the head into the room, fused per chunk; every chunk it touched is sent.</summary>
        sealed class Walk
        {
            public readonly ScanCoverage Coverage; public readonly ChangeDetector Detector;
            public List<Box> Reality; public Vector3 Offset; // the room now, and how far it is off the twin (alignment error)
            readonly Dictionary<string, HashSet<Vector3Int>> chunks = new Dictionary<string, HashSet<Vector3Int>>();
            public float Time;
            /// <param name="demo">The demo-day thresholds (<see cref="DemoCompareProfile"/>) instead of the walking inspection's.</param>
            public Walk(List<Box> twin, List<Box> reality, bool demo = false)
            {
                Coverage = Twin(twin, demo ? DemoCompareProfile.Coverage(P) : P);
                Detector = new ChangeDetector(Coverage, demo ? DemoCompareProfile.Detector(D) : D); Reality = reality;
            }

            /// <summary>The scene mesh is re-made from scratch (after the room changed): old surfaces are gone.</summary>
            public void Remesh() { foreach (var id in chunks.Keys) Detector.RemoveChunk(id); chunks.Clear(); }

            public void At(Vector3 headTwin)
            {
                Coverage.SetInView(Coverage.VisibleFrom(headTwin), Time);
                var touched = new HashSet<string>();
                const int rays = 3000; float golden = Mathf.PI * (3 - Mathf.Sqrt(5));
                for (int i = 0; i < rays; i++)
                {
                    float z = 1 - 2 * (i + .5f) / rays, r = Mathf.Sqrt(1 - z * z), phi = golden * i;
                    var direction = new Vector3(r * Mathf.Cos(phi), r * Mathf.Sin(phi), z);
                    float best = float.MaxValue;
                    foreach (var b in Reality) if (Hit(b, headTwin - Offset, direction, out float d) && d < best) best = d;
                    if (best > 4.5f) continue;
                    var point = headTwin + direction * best;
                    string id = Mathf.FloorToInt(point.x / .4f) + "," + Mathf.FloorToInt(point.y / .4f) + "," + Mathf.FloorToInt(point.z / .4f);
                    if (!chunks.TryGetValue(id, out var set)) chunks.Add(id, set = new HashSet<Vector3Int>());
                    set.Add(new Vector3Int(Mathf.RoundToInt(point.x / .03f), Mathf.RoundToInt(point.y / .03f), Mathf.RoundToInt(point.z / .03f)));
                    touched.Add(id);
                }
                var confirmed = new List<Vector3Int>();
                foreach (var id in touched.OrderBy(x => x))
                {
                    var vertices = chunks[id].Select(q => World((Vector3)q * .03f)).ToArray();
                    var o = ScanCoverage.Observe(vertices, Swap, World(headTwin), Coverage.P); o.Id = id; o.Sequence = ++sequence;
                    Detector.Carve(o);
                    confirmed.Clear(); Coverage.Apply(o, Time, confirmed); Detector.Apply(o, confirmed);
                }
                Detector.Evaluate(Time); Time += 1;
            }
            int sequence;

            /// <summary>A loop around the middle of the room, 0.5 m steps, head at 1.6 m.</summary>
            public void Loop()
            {
                var corners = new[] { new Vector3(1.5f, 1.5f, 1.6f), new Vector3(6.5f, 1.5f, 1.6f), new Vector3(6.5f, 4.5f, 1.6f), new Vector3(1.5f, 4.5f, 1.6f) };
                for (int k = 0; k < 4; k++)
                {
                    var a = corners[k]; var b = corners[(k + 1) % 4];
                    int steps = Mathf.CeilToInt(Vector3.Distance(a, b) / .5f);
                    for (int s = 0; s < steps; s++) At(Vector3.Lerp(a, b, s / (float)steps));
                }
            }
            /// <summary>Demo day: the rater stands on the mat and looks around, one scene-mesh update a second.</summary>
            public void Stand(Vector3 headTwin, int seconds) { for (int i = 0; i < seconds; i++) At(headTwin); }
            /// <summary>Time passes with no new scans (persistence and stability).</summary>
            public void Wait(int seconds) { for (int i = 0; i < seconds; i++) { Detector.Evaluate(Time); Time += 1; } }
            public List<ChangeDetector.Change> Changes => Detector.Changes.ToList();
        }

        static string Describe(IEnumerable<ChangeDetector.Change> changes) => string.Join("; ", changes.Select(c => $"{c.Kind} {c.Cells.Length} cells {c.Min}..{c.Max}"));

        static bool Inside(ChangeDetector.Change c, Box b, float margin = .25f)
            => c.Centroid.x > b.Min.x - margin && c.Centroid.x < b.Max.x + margin && c.Centroid.y > b.Min.y - margin && c.Centroid.y < b.Max.y + margin;

        [Test] public void TheSameRoomHasNoChanges()
        {
            var walk = new Walk(With(Room(), Cabinet), With(Room(), Cabinet));
            walk.Loop(); walk.Wait(8);
            Assert.That(walk.Changes, Is.Empty, Describe(walk.Changes));
            Assert.That(walk.Detector.AlignmentSuspect, Is.False);
            Assert.That(walk.Coverage.Summarize().Scanned, Is.GreaterThan(20), "the loop scans most of the room");
        }

        [Test] public void TenCentimetresOffIsNotAChange()
        {
            var walk = new Walk(With(Room(), Cabinet), With(Room(), Cabinet)) { Offset = new Vector3(.1f, .1f, .03f) };
            walk.Loop(); walk.Wait(8);
            Assert.That(walk.Changes, Is.Empty, Describe(walk.Changes));
        }

        [Test] public void ARemovedCabinetIsMissing()
        {
            var walk = new Walk(With(Room(), Cabinet), Room());
            walk.Loop(); walk.Wait(8);
            var changes = walk.Changes;
            Assert.That(changes.Count, Is.EqualTo(1), Describe(changes));
            Assert.That(changes[0].Kind, Is.EqualTo(CandidateKind.Missing));
            Assert.That(Inside(changes[0], Cabinet), Is.True, Describe(changes));
        }

        [Test] public void AnAddedCabinetIsNew()
        {
            var walk = new Walk(Room(), With(Room(), Cabinet));
            walk.Loop(); walk.Wait(8);
            var changes = walk.Changes;
            Assert.That(changes.Count, Is.EqualTo(1), Describe(changes));
            Assert.That(changes[0].Kind, Is.EqualTo(CandidateKind.New));
            Assert.That(Inside(changes[0], Cabinet), Is.True, Describe(changes));
        }

        [Test] public void AMovedCabinetIsChanged()
        {
            var moved = B(2.5f, 2.6f, 0, 3.5f, 3.4f, .9f);
            var walk = new Walk(With(Room(), Cabinet), With(Room(), moved));
            walk.Loop(); walk.Wait(8);
            var changes = walk.Changes;
            Assert.That(changes.Count, Is.EqualTo(1), Describe(changes));
            Assert.That(changes[0].Kind, Is.EqualTo(CandidateKind.Changed));
            Assert.That(Inside(changes[0], Cabinet), Is.True, "marked where it was");
            var now = changes[0].PairedCells.Aggregate(Vector3.zero, (s, c) => s + walk.Coverage.Center(c)) / changes[0].PairedCells.Length;
            Assert.That(now.x, Is.InRange(2.3f, 3.7f), "and where it is now");
        }

        [Test] public void ASmallBoxIsNotAClearChange()
        {
            var walk = new Walk(Room(), With(Room(), B(3, 3, 0, 3.3f, 3.3f, .45f)));
            walk.Loop(); walk.Wait(8);
            Assert.That(walk.Changes, Is.Empty, Describe(walk.Changes));
        }

        [Test] public void ASmallRemovedBoxIsAHintToCheck()
        {
            // 0.4 × 0.4 × 0.6 m: too small to be sure of from the scene mesh, so a place to look at, not a change.
            var box = B(3, 3, 0, 3.4f, 3.4f, .6f);
            var walk = new Walk(With(Room(), box), Room());
            walk.Loop(); walk.Wait(8);
            Assert.That(walk.Changes, Is.Empty, Describe(walk.Changes));
            var hints = walk.Detector.Hints;
            Assert.That(hints.Count(h => h.Kind == CandidateKind.Missing && h.Centroid.x > 2.7f && h.Centroid.x < 3.7f && h.Centroid.y > 2.7f && h.Centroid.y < 3.7f), Is.EqualTo(1),
                string.Join("; ", hints.Select(h => $"{h.Kind} {h.Cells.Length} at {h.Centroid}")));
        }

        [Test] public void ACabinetGoneFromAgainstAWallIsMissing()
        {
            // Its back to the long wall: the rays through its top end on the wall right behind it.
            var cabinet = B(4.5f, 5.4f, 0, 5.5f, 6, .9f);
            var walk = new Walk(With(Room(), cabinet), Room());
            walk.Loop(); walk.Wait(8);
            var changes = walk.Changes;
            Assert.That(changes.Count, Is.EqualTo(1), Describe(changes));
            Assert.That(changes[0].Kind, Is.EqualTo(CandidateKind.Missing));
            Assert.That(Inside(changes[0], cabinet), Is.True, Describe(changes));
        }

        [Test] public void ACabinetNewAgainstAWallIsNew()
        {
            var cabinet = B(4.5f, 5.4f, 0, 5.5f, 6, .9f);
            var walk = new Walk(Room(), With(Room(), cabinet));
            walk.Loop(); walk.Wait(8);
            var changes = walk.Changes;
            Assert.That(changes.Count, Is.EqualTo(1), Describe(changes));
            Assert.That(changes[0].Kind, Is.EqualTo(CandidateKind.New));
            Assert.That(Inside(changes[0], cabinet), Is.True, Describe(changes));
        }

        [Test] public void WhereTheWalkStoppedShortIsUnchecked()
        {
            // Only the left half of the room, from close to the left wall: the blocks next to what was scanned are open.
            var walk = new Walk(Room(), Room());
            for (float y = 1; y <= 5; y += .5f) walk.At(new Vector3(1.2f, y, 1.6f));
            walk.Wait(6);
            var s = walk.Coverage.Summarize();
            Assert.That(s.UncheckedM2, Is.GreaterThan(0), $"scanned {s.ScannedM2} partly {s.PartialM2} unchecked {s.UncheckedM2}");
            Assert.That(walk.Changes, Is.Empty, Describe(walk.Changes));
        }

        [Test] public void AHoleInTheTwinIsNotNew()
        {
            // The old scan missed a 1.6 m wide stretch of the long wall: what the headset sees there is not a change.
            var twin = Room(); twin.RemoveAt(2);
            twin.Add(B(-.2f, 6, 0, 3, 6.2f, 2.6f)); twin.Add(B(4.6f, 6, 0, 8.2f, 6.2f, 2.6f));
            var walk = new Walk(twin, Room());
            walk.Loop(); walk.Wait(8);
            Assert.That(walk.Changes, Is.Empty, Describe(walk.Changes));
        }

        [Test] public void ACartWheeledAwayIsForgotten()
        {
            var cart = B(3.6f, 3.2f, 0, 4.6f, 3.8f, 1.2f);
            var walk = new Walk(Room(), With(Room(), cart));
            walk.Loop(); walk.Wait(8);
            Assert.That(walk.Changes.Count(c => c.Kind == CandidateKind.New), Is.EqualTo(1), "parked long enough, the cart is new");
            walk.Reality = Room(); walk.Remesh(); walk.Loop(); walk.Wait(8);
            Assert.That(walk.Changes, Is.Empty, Describe(walk.Changes));
        }

        [Test] public void NothingCountsBeforeItLasted()
        {
            // Pacing in front of the cabinet, a step a second.
            var walk = new Walk(Room(), With(Room(), Cabinet));
            Vector3 Step(int i) => new Vector3(3.4f, i % 2 == 0 ? 2.4f : 3.6f, 1.6f);
            for (int i = 0; i < 4; i++) walk.At(Step(i));
            Assert.That(walk.Changes, Is.Empty, "four seconds: too early");
            for (int i = 4; i < 14; i++) walk.At(Step(i));
            Assert.That(walk.Changes.Count, Is.EqualTo(1), Describe(walk.Changes));
        }

        [Test] public void AMisalignedTwinIsSuspect()
        {
            var walk = new Walk(Room(), Room()) { Offset = new Vector3(.8f, .6f, 0) };
            walk.Loop(); walk.Wait(8);
            Assert.That(walk.Detector.AlignmentSuspect, Is.True, $"ratio {walk.Coverage.Summarize().Ratio:P0}");
        }

        /// <summary>Dec 13 log: the gate closed at the first evaluation, with nothing in view yet, because every known block
        /// counted, looked at or not. Only blocks viewed count now.</summary>
        [Test] public void NothingInViewIsNotSuspect()
        {
            var walk = new Walk(Room(), Room(), demo: true);
            walk.Detector.Evaluate(0);
            var s = walk.Coverage.Summarize();
            Assert.That(s.Known, Is.GreaterThanOrEqualTo(6), "enough twin blocks for the gate");
            Assert.That(s.Viewed, Is.Zero);
            Assert.That(walk.Detector.AlignmentSuspect, Is.False);
        }

        [Test] public void ClearForgetsEverything()
        {
            var walk = new Walk(Room(), With(Room(), Cabinet));
            walk.Loop(); walk.Wait(8);
            Assert.That(walk.Changes, Is.Not.Empty);
            walk.Coverage.ClearObserved(); walk.Detector.Clear(); walk.Wait(2);
            Assert.That(walk.Changes, Is.Empty);
            Assert.That(walk.Detector.PresentCells, Is.EqualTo(0));
        }

        // ---- Demo day: a rater standing still on a mat and turning their head (DemoCompareProfile) ----

        static readonly Vector3 Mat = new Vector3(2, 3, 1.6f);
        static string Rejected(Walk walk) => " | rejected: " + string.Join("; ", walk.Detector.Rejected);

        [Test] public void AStillRaterFindsACasePutDownTwoMetresAway()
        {
            var box = B(4, 2.7f, 0, 4.6f, 3.3f, .7f); // the operator's 0.6 m case, 2 m in front of the mat
            var demo = new Walk(Room(), With(Room(), box), true);
            demo.Stand(Mat, 14); demo.Wait(4);
            var changes = demo.Changes;
            Assert.That(changes.Count, Is.EqualTo(1), Describe(changes) + Rejected(demo));
            Assert.That(changes[0].Kind, Is.EqualTo(CandidateKind.New));
            Assert.That(Inside(changes[0], box), Is.True, Describe(changes));
        }

        [Test] public void AStillRaterFindsACaseThreeMetresAwayOnlyWithTheDemoProfile()
        {
            var box = B(4.7f, 2.7f, 0, 5.3f, 3.3f, .8f);
            var walking = new Walk(Room(), With(Room(), box));
            walking.Stand(Mat, 14); walking.Wait(4);
            Assert.That(walking.Changes, Is.Empty, "walking thresholds: beyond 2.5 m a cell needs a second place 0.5 m away. " + Describe(walking.Changes));
            var demo = new Walk(Room(), With(Room(), box), true);
            demo.Stand(Mat, 14); demo.Wait(4);
            var changes = demo.Changes;
            Assert.That(changes.Count, Is.EqualTo(1), Describe(changes) + Rejected(demo));
            Assert.That(Inside(changes[0], box), Is.True, Describe(changes));
        }

        [Test] public void AStillRaterSeesNoChangesInAnUnchangedRoom()
        {
            var demo = new Walk(With(Room(), Cabinet), With(Room(), Cabinet), true);
            demo.Stand(Mat, 14); demo.Wait(4);
            Assert.That(demo.Changes, Is.Empty, Describe(demo.Changes));
        }

        [Test] public void APersonStandingNearTheRaterIsNotAChange()
        {
            var person = B(3.9f, 3.6f, 0, 4.3f, 4.15f, 1.75f); // 0.4 × 0.55 m, 1.75 m tall, 2 m from the mat
            var demo = new Walk(Room(), With(Room(), person), true);
            demo.Stand(Mat, 14); demo.Wait(4);
            Assert.That(demo.Changes, Is.Empty, Describe(demo.Changes));
            Assert.That(string.Join("; ", demo.Detector.Rejected), Does.Contain("person-shaped"), Rejected(demo));
            var counted = new Walk(Room(), With(Room(), person), true); counted.Detector.P.FilterPersonShapes = false;
            counted.Stand(Mat, 14); counted.Wait(4);
            Assert.That(counted.Changes.Count(c => c.Kind == CandidateKind.New), Is.EqualTo(1), "with the filter off it is New: " + Describe(counted.Changes) + Rejected(counted));
        }
    }
}
