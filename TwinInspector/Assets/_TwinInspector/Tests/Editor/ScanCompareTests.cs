using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEngine;

namespace TwinInspector.Tests
{
    public class ScanCompareTests
    {
        static ScanCoverage.Parameters P => ScanCoverage.Parameters.Default; // 0.2 m cells, 1 m blocks, 4 m range, datum 0

        /// <summary>A flat floor patch (twin coordinates, Z up) from x0..x1, y0..y1 at height z, two triangles.</summary>
        static (Vector3[] v, int[] t) Floor(float x0, float y0, float x1, float y1, float z = 0)
            => (new[] { new Vector3(x0, y0, z), new Vector3(x1, y0, z), new Vector3(x1, y1, z), new Vector3(x0, y1, z) }, new[] { 0, 1, 2, 0, 2, 3 });

        /// <summary>Scene-mesh vertices on a grid over the same area, in world space (Y up) with an identity alignment swap.</summary>
        static Vector3[] Scan(float x0, float y0, float x1, float y1, float step = .1f)
        {
            var list = new List<Vector3>();
            for (float x = x0; x <= x1 + 1e-4f; x += step) for (float y = y0; y <= y1 + 1e-4f; y += step) list.Add(new Vector3(x, 0, y));
            return list.ToArray();
        }
        /// <summary>World (Y up) to twin (Z up) without translation: the matrix TwinRoot gives at the origin.</summary>
        static Matrix4x4 Swap { get { var m = Matrix4x4.zero; m.m00 = m.m12 = m.m21 = m.m33 = 1; return m; } }

        static Vector3[] Normals(int n, Vector3 normal) { var a = new Vector3[n]; for (int i = 0; i < n; i++) a[i] = normal; return a; }
        static void AddFloor(ScanCoverage c, string part, float x0, float y0, float x1, float y1, float z = 0)
        { var (v, t) = Floor(x0, y0, x1, y1, z); c.AddTwin(part, ScanCoverage.SampleTwin(v, Normals(4, new Vector3(0, 0, 1)), t, P)); }
        /// <summary>A vertical wall in the plane x = x0 from y0..y1, 0..2 m high, facing ±X.</summary>
        static void AddWall(ScanCoverage c, string part, float x0, float y0, float y1, float facing)
        {
            var v = new[] { new Vector3(x0, y0, 0), new Vector3(x0, y1, 0), new Vector3(x0, y1, 2), new Vector3(x0, y0, 2) };
            c.AddTwin(part, ScanCoverage.SampleTwin(v, Normals(4, new Vector3(facing, 0, 0)), new[] { 0, 1, 2, 0, 2, 3 }, P));
        }
        static void Look(ScanCoverage c, Vector3 headTwin) => c.SetInView(c.VisibleFrom(headTwin), 0);
        /// <summary>Head position in world space (Y up) for a twin position (Z up) under <see cref="Swap"/>.</summary>
        static Vector3 World(Vector3 twin) => new Vector3(twin.x, twin.z, twin.y);

        [Test] public void TwinSamplingKeepsFacesAndTheHeightBand()
        {
            var (v, t) = Floor(0, 0, 2, 2);
            var cells = ScanCoverage.SampleTwin(v, Normals(4, new Vector3(0, 0, 1)), t, P);
            Assert.That(cells.Count, Is.InRange(100, 121), "a 2×2 m floor at 0.2 m cells is about 10×10 cells");
            foreach (var f in cells.Values) Assert.That(f, Is.EqualTo(ScanCoverage.Up));
            var (high, ht) = Floor(0, 0, 2, 2, 5);
            Assert.That(ScanCoverage.SampleTwin(high, Normals(4, new Vector3(0, 0, 1)), ht, P), Is.Empty, "5 m above the datum is outside the band");
        }

        [Test] public void FloorSeenFromCloseByIsScanned()
        {
            var c = new ScanCoverage(P); AddFloor(c, "floor", 0, 0, 3, 1);
            var head = new Vector3(.5f, .5f, 1.6f);
            Look(c, head);
            Assert.That(c.State(new Vector2Int(0, 0)), Is.EqualTo(BlockState.Unscanned), "in view but not seen yet");
            c.Apply(ScanCoverage.Observe(Scan(0, 0, 1, 1), Swap, World(head), P), 1);
            Assert.That(c.State(new Vector2Int(0, 0)), Is.EqualTo(BlockState.Scanned));
            Assert.That(c.State(new Vector2Int(2, 0)), Is.Not.EqualTo(BlockState.Scanned), "two blocks away was not seen");
        }

        [Test] public void AGlanceFromAfarNeedsASecondView()
        {
            var c = new ScanCoverage(P); AddFloor(c, "floor", 0, 0, 1, 1);
            var far = new Vector3(3.3f, .5f, 1.6f); // about 3 m from the floor block: beyond the 2.5 m confirmation range
            Look(c, far);
            c.Apply(ScanCoverage.Observe(Scan(0, 0, 1, 1), Swap, World(far), P), 1);
            Assert.That(c.CoveredCells, Is.EqualTo(0), "one view from afar is not enough");
            var other = new Vector3(3.3f, 1.2f, 1.6f); // 0.7 m to the side
            c.Apply(ScanCoverage.Observe(Scan(0, 0, 1, 1), Swap, World(other), P), 2);
            Assert.That(c.CoveredCells, Is.GreaterThan(20), "a second view from another place confirms it");
        }

        [Test] public void TheBackOfAWallIsNeverInView()
        {
            var c = new ScanCoverage(P);
            AddWall(c, "front", 2, 0, 1, -1); // faces the head at x = 0.5
            AddWall(c, "back", 2.45f, 0, 1, 1); // the other face of the same, 45 cm thick wall
            Look(c, new Vector3(.5f, .5f, 1.6f));
            var front = c.Cell(new Vector3(2, .5f, 1)); var back = c.Cell(new Vector3(2.45f, .5f, 1));
            Assert.That(c.InView(front), Is.True);
            Assert.That(c.InView(back), Is.False);
        }

        [Test] public void SurfacesBelowTheFloorAreNotInView()
        {
            var c = new ScanCoverage(P);
            AddFloor(c, "floor", 0, 0, 2, 2);
            var (v, t) = Floor(0, 0, 2, 2, -.25f); c.AddTwin("slab underside", ScanCoverage.SampleTwin(v, Normals(4, new Vector3(0, 0, -1)), t, P));
            Look(c, new Vector3(1, 1, 1.6f));
            Assert.That(c.InView(c.Cell(new Vector3(1.5f, 1.5f, .05f))), Is.True);
            Assert.That(c.InView(c.Cell(new Vector3(1.5f, 1.5f, -.25f))), Is.False);
        }

        [Test] public void FloorUnderATableIsNotInView()
        {
            var c = new ScanCoverage(P);
            AddFloor(c, "floor", 0, 0, 3, 1);
            AddFloor(c, "table", 1.4f, 0, 2.6f, 1, .8f);
            Look(c, new Vector3(.3f, .5f, 1.6f));
            Assert.That(c.InView(c.Cell(new Vector3(.9f, .5f, .05f))), Is.True, "open floor near the head");
            Assert.That(c.InView(c.Cell(new Vector3(2.5f, .5f, .05f))), Is.False, "floor under the far side of the table");
            Assert.That(c.InView(c.Cell(new Vector3(2.1f, .5f, .85f))), Is.True, "the table top");
        }

        [Test] public void OnePointCoversOnlyAlongTheNormal()
        {
            var c = new ScanCoverage(P); AddFloor(c, "floor", 0, 0, 1, 1);
            var head = new Vector3(.5f, .5f, 1.6f); Look(c, head);
            c.Apply(ScanCoverage.Observe(new[] { new Vector3(.5f, .25f, .5f) }, Swap, World(head), P), 1); // 25 cm above the floor
            Assert.That(c.CoveredCells, Is.EqualTo(1), "one cell up covers the floor cell below it, not its neighbours");
        }

        [Test] public void ScannedFloorWithoutTwinIsMarked()
        {
            var c = new ScanCoverage(P);
            c.Apply(ScanCoverage.Observe(Scan(0, 0, 1, 1), Swap, World(new Vector3(.5f, .5f, 1.6f)), P), 1);
            Assert.That(c.State(new Vector2Int(0, 0)), Is.EqualTo(BlockState.NoTwin));
            Assert.That(c.Summarize().NoTwin, Is.EqualTo(1));
        }

        [Test] public void ClearForgetsScansAndViewsButKeepsTheTwin()
        {
            var c = new ScanCoverage(P); AddFloor(c, "floor", 0, 0, 1, 1);
            var head = new Vector3(.5f, .5f, 1.6f); Look(c, head);
            c.Apply(ScanCoverage.Observe(Scan(0, 0, 1, 1), Swap, World(head), P), 1);
            c.ClearObserved();
            Assert.That(c.State(new Vector2Int(0, 0)), Is.EqualTo(BlockState.Unscanned));
            Assert.That(c.InViewCells, Is.EqualTo(0));
            Assert.That(c.TwinCells, Is.GreaterThan(0));
            AddFloor(c, "floor", 0, 0, 1, 1);
            Assert.That(c.Blocks[new Vector2Int(0, 0)].Twin, Is.LessThanOrEqualTo(36), "a part added again adds nothing");
        }

        [Test] public void PaintEncodesStateAndRatio()
        {
            var c = new ScanCoverage(P); AddFloor(c, "floor", 0, 0, 2, 1);
            var head = new Vector3(.5f, .5f, 1.6f); Look(c, head);
            c.Apply(ScanCoverage.Observe(Scan(0, 0, 1, 1), Swap, World(head), P), 1);
            var pixels = new Color32[4 * 2];
            c.Paint(pixels, new Vector2Int(-1, 0), 4, 2);
            Assert.That(pixels[1].g, Is.EqualTo(153), "block (0,0) scanned → state 3 × 51");
            Assert.That(pixels[1].a, Is.EqualTo(255));
            Assert.That(pixels[0].a, Is.EqualTo(0), "no twin and nothing seen at (−1,0)");
        }

        [Test] public void RecordingRoundTripsAndSurvivesATruncatedTail()
        {
            string path = Path.Combine(Path.GetTempPath(), "scan-test-" + System.Guid.NewGuid().ToString("N") + ScanRecording.Extension);
            try
            {
                var vertices = new[] { new Vector3(1.2345f, 0, -3.5f), new Vector3(2, 1, -3), new Vector3(1, 2.5f, -2) };
                var matrix = Matrix4x4.TRS(new Vector3(1, 2, 3), Quaternion.Euler(0, 30, 0), Vector3.one);
                using (var r = new ScanRecorder(path, new ScanRecordingHeader { space = "HG_MainHall", scan = "hg", datum_z = -1.5f }))
                {
                    r.Add(new ScanRecord { Type = ScanRecordType.Alignment, Time = 0, Matrix = matrix });
                    r.Add(new ScanRecord { Type = ScanRecordType.Pose, Time = .1f, Position = new Vector3(1, 1.6f, 2), Rotation = Quaternion.Euler(10, 20, 0) });
                    r.Add(new ScanRecord { Type = ScanRecordType.Chunk, Time = .2f, Text = "c1", Vertices = vertices, Triangles = new[] { 0, 1, 2 } });
                    r.Flush();
                    r.Add(new ScanRecord { Type = ScanRecordType.Remove, Time = .3f, Text = "c1" });
                    r.Add(new ScanRecord { Type = ScanRecordType.Event, Time = .4f, Text = "mode=Passthrough" });
                }
                var records = ScanRecording.Load(path, out string problem);
                Assert.That(problem, Is.Null);
                Assert.That(records.Count, Is.EqualTo(6));
                var header = JsonUtility.FromJson<ScanRecordingHeader>(records[0].Text);
                Assert.That(header.space, Is.EqualTo("HG_MainHall")); Assert.That(header.datum_z, Is.EqualTo(-1.5f));
                Assert.That(records[1].Matrix, Is.EqualTo(matrix));
                Assert.That(records[2].Position, Is.EqualTo(new Vector3(1, 1.6f, 2)));
                var chunk = records[3];
                Assert.That(chunk.Text, Is.EqualTo("c1")); CollectionAssert.AreEqual(new[] { 0, 1, 2 }, chunk.Triangles);
                for (int i = 0; i < 3; i++) Assert.That(Vector3.Distance(chunk.Vertices[i], vertices[i]), Is.LessThan(.001f), "millimetre quantisation");
                Assert.That(records[5].Text, Is.EqualTo("mode=Passthrough"));

                // A recording cut off mid-block keeps the complete blocks before it.
                var bytes = File.ReadAllBytes(path); File.WriteAllBytes(path, bytes[..(bytes.Length - 5)]);
                records = ScanRecording.Load(path, out problem);
                Assert.That(problem, Is.Not.Null);
                Assert.That(records.Count, Is.EqualTo(4));
            }
            finally { File.Delete(path); }
        }
    }
}
