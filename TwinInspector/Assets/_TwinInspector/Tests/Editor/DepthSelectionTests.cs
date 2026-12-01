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

        /// <summary>A rendered planar depth image: eye at (0,1,-2) looking along +z at the room above.</summary>
        static DepthSelection.Frame Render(int size=96)
        {
            var f=new DepthSelection.Frame{Width=size,Height=size,Values=new float[size*size],Pose=new Pose(new Vector3(0,1,-2),Quaternion.identity),TanLeft=-.6f,TanRight=.6f,TanDown=-.6f,TanUp=.6f};
            for(int y=0;y<size;y++)for(int x=0;x<size;x++)
            {
                var d=DepthSelection.PixelDirection(f,x,y,false);var o=f.Pose.position;float best=float.MaxValue;
                void Try(float t,System.Func<Vector3,bool> inside){if(t>0&&t<best&&inside(o+d*t))best=t;}
                if(d.y<0)Try((0-o.y)/d.y,p=>true);                                                            // floor
                Try((1-o.z)/d.z,p=>true);                                                                       // wall
                Try((.5f-o.z)/d.z,p=>Mathf.Abs(p.x)<=.25f&&p.y>=0&&p.y<=.5f);                                 // box front
                if(d.y<0)Try((.5f-o.y)/d.y,p=>Mathf.Abs(p.x)<=.25f&&p.z>=.5f&&p.z<=1);                       // box top
                if(d.x!=0){Try((.25f-o.x)/d.x,p=>p.y>=0&&p.y<=.5f&&p.z>=.5f&&p.z<=1);Try((-.25f-o.x)/d.x,p=>p.y>=0&&p.y<=.5f&&p.z>=.5f&&p.z<=1);}
                f.Values[y*size+x]=best<float.MaxValue?best:0;
            }
            return f;
        }

        [Test] public void TheDepthImageSeparatesTheBoxFromWallAndFloor()
        {
            var f=Render();var grid=DepthSelection.PointGrid(f);var cloud=grid.Where(p=>!float.IsNaN(p.x)).ToList();var tap=new Vector3(0,.3f,.5f);
            float floor=DepthSelection.FloorHeight(cloud,tap);var walls=DepthSelection.Walls(cloud,floor);
            var points=DepthSelection.SegmentImage(f,grid,tap,floor,walls);
            Assert.That(points.Count,Is.GreaterThan(30));
            Assert.That(points.All(p=>Mathf.Abs(p.x)<=.27f&&p.z<=1.01f&&p.y>=floor),Is.True,"only the box");
            var box=DepthSelection.FitBox(points,floor,.08f,f.Pose.position);
            Assert.That(box.Size.y,Is.EqualTo(.5f+.08f).Within(.06f),"from the floor to the top plus margin");
            Assert.That(box.Contains(new Vector3(0,.25f,.7f)),Is.True,"deepened away from the viewer to hold the unseen back");Assert.That(box.Contains(new Vector3(.6f,.25f,.7f)),Is.False);
        }

        [Test] public void FitBoxFollowsTheObjectsDirection()
        {
            // A 1.2 m long, 0.2 m deep bench turned 30 degrees (Unity yaw): the box must be long along the bench.
            var q=Quaternion.Euler(0,30,0);var points=new List<Vector3>();
            for(float a=-.6f;a<=.6f;a+=.02f)for(float b=-.1f;b<=.1f;b+=.02f)for(float y=.05f;y<=.45f;y+=.05f)points.Add(q*new Vector3(a,0,b)+Vector3.up*y);
            var box=DepthSelection.FitBox(points,0,0);
            Assert.That(box.Size.x,Is.EqualTo(1.2f).Within(.05f));Assert.That(box.Size.z,Is.EqualTo(.2f).Within(.05f));
            Assert.That(box.Contains(q*new Vector3(.55f,0,0)+Vector3.up*.2f),Is.True);Assert.That(box.Contains(q*new Vector3(0,0,.3f)+Vector3.up*.2f),Is.False);
        }

        [Test] public void TheLimitBoxKeepsNeighboursOutAndScalesOnTheFloor()
        {
            var box=new DepthSelection.Box{Center=new Vector3(0,.3f,0),Size=new Vector3(.6f,.6f,.6f)};
            var points=new List<Vector3>();for(float x=-.25f;x<=.9f;x+=.01f)for(float y=.05f;y<=.5f;y+=.01f)points.Add(new Vector3(x,y,0));
            var cells=DepthSelection.Cells(points,box,new[]{new Vector3(0,.3f,0)});
            Assert.That(DepthSelection.Extent(cells).max.x,Is.LessThan(.33f),"a touching neighbour outside the box stays out");
            var larger=box.Scaled(2,0);
            Assert.That(larger.Center.y-larger.Size.y*.5f,Is.EqualTo(0).Within(1e-4f),"still standing on the floor");
            Assert.That(DepthSelection.Extent(DepthSelection.Cells(points,larger,new[]{new Vector3(0,.3f,0)})).max.x,Is.GreaterThan(.55f));
            Assert.That(DepthSelection.Faces(new HashSet<Vector3Int>{Vector3Int.zero,Vector3Int.right},.45f).Count,Is.EqualTo(72),"small cubes keep all faces");
        }

        static void MeshBox(List<Vector3> v,List<int> t,Vector3 min,Vector3 size)
        {
            int o=v.Count;for(int i=0;i<8;i++)v.Add(min+Vector3.Scale(size,new Vector3(i&1,(i>>1)&1,(i>>2)&1)));
            int[] q={0,1,3,2, 4,6,7,5, 0,4,5,1, 2,3,7,6, 0,2,6,4, 1,5,7,3};
            for(int k=0;k<24;k+=4)t.AddRange(new[]{o+q[k],o+q[k+1],o+q[k+2],o+q[k],o+q[k+2],o+q[k+3]});
        }
        static void MeshQuad(List<Vector3> v,List<int> t,Vector3 a,Vector3 b,Vector3 c,Vector3 d){int o=v.Count;v.AddRange(new[]{a,b,c,d});t.AddRange(new[]{o,o+1,o+2,o,o+2,o+3});}

        [Test] public void SceneMeshFlowSelectsTheChairNotTheWallFloorOrTable()
        {
            // Scene mesh as the headset delivers it: floor, a 4 m wall at z=1, a chair (0.5 m) against the wall and a
            // table 20 cm to its right. Pinched on the chair's front at (0, 0.3, 0.5).
            var v=new List<Vector3>();var t=new List<int>();
            MeshQuad(v,t,new Vector3(-2,0,-2),new Vector3(-2,0,1),new Vector3(2,0,1),new Vector3(2,0,-2));
            MeshQuad(v,t,new Vector3(-2,0,1),new Vector3(-2,2.6f,1),new Vector3(2,2.6f,1),new Vector3(2,0,1));
            MeshBox(v,t,new Vector3(-.25f,0,.5f),new Vector3(.5f,.9f,.5f));
            MeshBox(v,t,new Vector3(.45f,0,.2f),new Vector3(1,.75f,.6f));
            var meshes=new List<(Vector3[],int[])>{(v.ToArray(),t.ToArray())};var tap=new Vector3(0,.3f,.5f);
            var points=DepthSelection.SampleMesh(meshes,tap,2.5f);
            float floor=DepthSelection.FloorHeight(points,tap);
            Assert.That(floor,Is.EqualTo(0).Within(.03f));
            var walls=DepthSelection.Walls(points.Where(p=>(p-tap).sqrMagnitude<9).ToList(),floor);
            var found=DepthSelection.Object(points,tap,floor,walls);
            var box=DepthSelection.FitBox(found.Select(DepthSelection.Centre).ToList(),floor,.08f,new Vector3(0,1.6f,-1.5f));
            var usable=points.Where(p=>p.y>=floor+.03f&&!walls.Any(pl=>Mathf.Abs(pl.GetDistanceToPoint(p))<.025f)).ToList();
            var cells=DepthSelection.Cells(usable,box,new[]{tap});
            var extent=DepthSelection.Extent(cells);
            Assert.That(extent.size.x,Is.EqualTo(.5f).Within(.08f),"the chair only, not the table beside it");
            Assert.That(extent.size.y,Is.EqualTo(.9f).Within(.1f));
            Assert.That(extent.max.z,Is.LessThan(1.02f),"not the wall");
            Assert.That(extent.max.x,Is.LessThan(.35f));
        }

        [Test] public void SamOutlineKeepsATouchingObjectOut()
        {
            // Chair x -0.25..0.25 and a table touching it at x = 0.25; SAM outlined the chair only.
            var v=new List<Vector3>();var t=new List<int>();
            MeshBox(v,t,new Vector3(-.25f,0,.5f),new Vector3(.5f,.9f,.5f));
            MeshBox(v,t,new Vector3(.25f,0,.4f),new Vector3(1,.75f,.6f));
            var points=DepthSelection.SampleMesh(new List<(Vector3[],int[])>{(v.ToArray(),t.ToArray())},new Vector3(0,.4f,.6f),2.5f);
            var eye=new Vector3(0,1.5f,-1.5f);var target=new Vector3(0,.4f,.6f);
            var view=Matrix4x4.Scale(new Vector3(1,1,-1))*Matrix4x4.TRS(eye,Quaternion.LookRotation(target-eye,Vector3.up),Vector3.one).inverse;
            var worldToClip=Matrix4x4.Perspective(60,1,.05f,80)*view;
            // Mask: the chair's projected outline (all its corners), as SAM would give it.
            var corners=new List<Vector2>();
            for(int i=0;i<8;i++){ObjectSelection.Project(worldToClip,new Vector3(-.25f,0,.5f)+Vector3.Scale(new Vector3(.5f,.9f,.5f),new Vector3(i&1,(i>>1)&1,(i>>2)&1)),out var px,out _);corners.Add(px);}
            var rect=Rect.MinMaxRect(corners.Min(c=>c.x),corners.Min(c=>c.y),corners.Max(c=>c.x),corners.Max(c=>c.y));
            var mask=new float[256*256];for(int y=0;y<256;y++)for(int x=0;x<256;x++)mask[y*256+x]=rect.Contains(new Vector2(x*4+2,y*4+2))?4:-8;
            var cells=DepthSelection.MaskCells(points,worldToClip,mask,ObjectSelection.Grow(rect,.08f,1024),.5f,5,new[]{new Vector3(0,.45f,.5f)});
            var extent=DepthSelection.Extent(cells);
            Assert.That(extent.min.x,Is.LessThan(-.2f));
            Assert.That(extent.max.x,Is.LessThan(.33f),"the touching table stays out");
            Assert.That(extent.size.y,Is.EqualTo(.9f).Within(.1f));
        }

        [Test] public void OneCellHasSixFacesTwoCellsShareOne()
        {
            Assert.That(DepthSelection.Faces(new HashSet<Vector3Int>{Vector3Int.zero}).Count,Is.EqualTo(36));
            Assert.That(DepthSelection.Faces(new HashSet<Vector3Int>{Vector3Int.zero,Vector3Int.right}).Count,Is.EqualTo(60));
        }
    }
}
