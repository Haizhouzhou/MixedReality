using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace TwinInspector.Tests
{
    public class DepthSelectionTests
    {
        static List<Vector3> Grid(Vector3 origin,Vector3 a,Vector3 b,float step=.01f)
        {
            var points=new List<Vector3>();int na=Mathf.RoundToInt(a.magnitude/step),nb=Mathf.RoundToInt(b.magnitude/step);
            for(int i=0;i<=na;i++)for(int j=0;j<=nb;j++)points.Add(origin+a*(i/(float)na)+b*(j/(float)nb));
            return points;
        }
        /// <summary>Floor at y=0, a 4 m wide 2.6 m high wall at z=1, and a 0.5 m box standing against it.</summary>
        static List<Vector3> Room()
        {
            var p=new List<Vector3>();
            p.AddRange(Grid(new Vector3(-2,0,-1),new Vector3(4,0,0),new Vector3(0,0,2),.02f));
            p.AddRange(Grid(new Vector3(-2,0,1),new Vector3(4,0,0),new Vector3(0,2.6f,0),.02f));
            var box=new Vector3(-.25f,0,.5f);
            p.AddRange(Grid(box,new Vector3(.5f,0,0),new Vector3(0,.5f,0)));                       // front
            p.AddRange(Grid(box+new Vector3(0,.5f,0),new Vector3(.5f,0,0),new Vector3(0,0,.5f)));   // top
            p.AddRange(Grid(box,new Vector3(0,0,.5f),new Vector3(0,.5f,0)));                       // left side
            p.AddRange(Grid(box+new Vector3(.5f,0,0),new Vector3(0,0,.5f),new Vector3(0,.5f,0)));   // right side
            return p;
        }

        [Test] public void TheBoxAgainstTheWallIsSelectedWithoutWallOrFloor()
        {
            var cloud=Room();var tap=new Vector3(0,.3f,.5f);
            float floor=DepthSelection.FloorHeight(cloud,tap);
            Assert.That(floor,Is.EqualTo(0).Within(.03f));
            var walls=DepthSelection.Walls(cloud,floor);
            Assert.That(walls.Count,Is.GreaterThanOrEqualTo(1),"the 4 m wall");
            var cells=DepthSelection.Object(cloud,tap,floor,walls);
            var extent=DepthSelection.Extent(cells);
            Assert.That(extent.size.x,Is.EqualTo(.5f).Within(.08f));
            Assert.That(extent.size.y,Is.EqualTo(.5f).Within(.08f),"floor removed under the box");
            Assert.That(extent.max.z,Is.LessThan(1.02f),"wall not included");
            Assert.That(extent.min.x,Is.GreaterThan(-.35f),"the wall beside the box is not included");
        }

        [Test] public void ANewViewOnlyAddsCellsConnectedToTheObject()
        {
            var cloud=Room();var tap=new Vector3(0,.3f,.5f);var walls=DepthSelection.Walls(cloud,0);
            var front=DepthSelection.Object(Grid(new Vector3(-.25f,0,.5f),new Vector3(.5f,0,0),new Vector3(0,.5f,0)),tap,0,walls);
            var other=new List<Vector3>(cloud);other.AddRange(Grid(new Vector3(1.2f,0,.2f),new Vector3(.3f,0,0),new Vector3(0,.3f,0))); // a separate stool
            var grown=DepthSelection.Object(other,tap,0,walls,front);
            Assert.That(grown.Count,Is.GreaterThan(front.Count),"top and sides added");
            Assert.That(DepthSelection.Extent(grown).max.x,Is.LessThan(.4f),"the separate stool stays out");
        }

        [Test] public void PickAlongRayTakesTheFirstSurface()
        {
            var cloud=Room();
            Assert.That(DepthSelection.PickAlongRay(cloud,new Ray(new Vector3(0,.3f,-1),Vector3.forward),.03f,out var hit),Is.True);
            Assert.That(hit.z,Is.EqualTo(.5f).Within(.03f),"the box front, not the wall behind it");
        }

        [Test] public void ConventionsUnprojectConsistently()
        {
            var frame=new DepthSelection.Frame{Width=2,Height=2,Values=new[]{2f,2f,2f,2f},Pose=new Pose(Vector3.zero,Quaternion.identity),TanLeft=-1,TanRight=1,TanDown=-1,TanUp=1};
            var planar=DepthSelection.Unproject(frame,1,1,new DepthSelection.Convention{encoding=DepthSelection.Encoding.Metres});
            Assert.That(planar.z,Is.EqualTo(2).Within(1e-4f),"planar depth is the z distance");
            var radial=DepthSelection.Unproject(frame,1,1,new DepthSelection.Convention{encoding=DepthSelection.Encoding.Metres,radial=true});
            Assert.That(radial.magnitude,Is.EqualTo(2).Within(1e-4f),"radial depth is the ray length");
            Assert.That(DepthSelection.Metres(.5f,DepthSelection.Encoding.Ndc,.05f,100),Is.EqualTo(.05f*100/(100-.5f*99.95f)).Within(1e-4f));
            Assert.That(DepthSelection.AllConventions().Count(),Is.EqualTo(12));
            Assert.That(DepthSelection.Score(new float[]{1,2,float.NaN},new float[]{1,2,3}),Is.EqualTo(float.PositiveInfinity),"too few samples to judge");
        }

        [Test] public void OneCellHasSixFacesTwoCellsShareOne()
        {
            Assert.That(DepthSelection.Faces(new HashSet<Vector3Int>{Vector3Int.zero}).Count,Is.EqualTo(36));
            Assert.That(DepthSelection.Faces(new HashSet<Vector3Int>{Vector3Int.zero,Vector3Int.right}).Count,Is.EqualTo(60));
        }
    }
}
