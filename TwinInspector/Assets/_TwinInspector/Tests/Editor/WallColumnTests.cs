using NUnit.Framework;
using UnityEngine;

namespace TwinInspector.Tests
{
    public sealed class WallColumnTests
    {
        static uint Span(float low, float high)
        {
            uint m = 0; for (int b = AutoAligner.WallColumns.HeightBin(low); b <= AutoAligner.WallColumns.HeightBin(high); b++) m |= 1u << b; return m;
        }
        [Test] public void FloorToCeilingWallIsAWall() => Assert.That(AutoAligner.WallColumns.TallMask(Span(0, 3)), Is.True);
        [Test] public void DeskAndCabinetAreNotWalls()
        {
            Assert.That(AutoAligner.WallColumns.TallMask(Span(0, .75f)), Is.False, "desk");
            Assert.That(AutoAligner.WallColumns.TallMask(Span(0, 1.8f)), Is.False, "cabinet");
        }
        [Test] public void SurfaceThatDoesNotReachTheFloorIsNotAWall() => Assert.That(AutoAligner.WallColumns.TallMask(Span(1.2f, 3)), Is.False);
        [Test] public void WallWithAWindowGapStillCounts() => Assert.That(AutoAligner.WallColumns.TallMask(Span(0, .9f) | Span(1.6f, 3)), Is.True);

        [Test] public void LowPartOfAWallIsMarkedButADeskBesideItIsNot()
        {
            var p = new System.Collections.Generic.List<Vector3>(); var n = new System.Collections.Generic.List<Vector3>();
            for (float x = 0; x <= 4; x += .05f) for (float y = 0; y <= 3; y += .05f) { p.Add(new Vector3(x, y, 0)); n.Add(Vector3.forward); }
            for (float x = 1; x <= 2; x += .05f) for (float y = 0; y <= .75f; y += .05f) { p.Add(new Vector3(x, y, 1.5f)); n.Add(Vector3.back); }
            var cloud = new AutoAligner.Cloud { Points = p.ToArray(), Normals = n.ToArray() };
            AutoAligner.MarkWalls(cloud, 0);
            for (int i = 0; i < cloud.Count; i++)
                Assert.That(cloud.Walls[i], Is.EqualTo(cloud.Points[i].z < 1), $"point {cloud.Points[i]}");
        }
    }
}
