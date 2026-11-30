using System;
using System.Collections.Generic;
using UnityEngine;

namespace TwinInspector
{
    /// <summary>Reality-mode Select object from the headset's environment depth alone, independent of the twin. Pure rules,
    /// safe on a worker thread and covered by Editor tests: unprojecting a depth image, finding the floor and walls, and
    /// taking the connected 3 cm cells around the pinched point as the object.</summary>
    public static class DepthSelection
    {
        public const float Voxel=.03f;
        public const float SearchRadius=1.5f, GrowMargin=.25f, MaxExtent=3f;

        /// <summary>How the depth values are to be read. Android XR does not document it, so the app scores every
        /// combination against the scene mesh once (EnvironmentDepth.Calibrate) and keeps the best.</summary>
        public enum Encoding { Metres, Ndc, ReversedNdc }
        [Serializable] public struct Convention
        {
            public Encoding encoding; public bool flipRows, radial;
            public override string ToString()=>encoding+(flipRows?" flipped":"")+(radial?" radial":" planar");
        }
        public static IEnumerable<Convention> AllConventions()
        {
            foreach(Encoding e in Enum.GetValues(typeof(Encoding)))for(int f=0;f<2;f++)for(int r=0;r<2;r++)yield return new Convention{encoding=e,flipRows=f==1,radial=r==1};
        }

        /// <summary>One depth image with its view: pose in world space and the tangents of its four field-of-view angles.</summary>
        public sealed class Frame
        {
            public int Width,Height;public float[] Values;public Pose Pose;
            public float TanLeft,TanRight,TanDown,TanUp,Near=.05f,Far=100;
            public Convention Convention;
        }

        public static float Metres(float value,Encoding encoding,float near,float far)
        {
            if(!(value>0)||float.IsInfinity(value))return float.NaN;
            switch(encoding)
            {
                case Encoding.Metres:return value;
                case Encoding.Ndc:return value>=1?float.NaN:near*far/(far-value*(far-near));
                default:return near*far/(near+value*(far-near));
            }
        }

        /// <summary>Direction (unnormalised, z = 1 in the view's local frame) of the pixel centre.</summary>
        public static Vector3 PixelDirection(Frame f,int x,int y,bool flipRows)
        {
            float u=(x+.5f)/f.Width,v=(y+.5f)/f.Height;if(flipRows)v=1-v;
            return new Vector3(Mathf.Lerp(f.TanLeft,f.TanRight,u),Mathf.Lerp(f.TanDown,f.TanUp,v),1);
        }

        /// <summary>World point of a pixel under a convention; NaN components when the depth is invalid.</summary>
        public static Vector3 Unproject(Frame f,int x,int y,Convention c)
        {
            float d=Metres(f.Values[y*f.Width+x],c.encoding,f.Near,f.Far);
            if(float.IsNaN(d)||d<f.Near||d>20)return new Vector3(float.NaN,float.NaN,float.NaN);
            var dir=PixelDirection(f,x,y,c.flipRows);
            var local=c.radial?dir.normalized*d:dir*d;
            return f.Pose.position+f.Pose.rotation*local;
        }

        /// <summary>Every `step`-th pixel as a world point.</summary>
        public static List<Vector3> Cloud(Frame f,int step=2)
        {
            var points=new List<Vector3>(f.Width*f.Height/(step*step));
            for(int y=0;y<f.Height;y+=step)for(int x=0;x<f.Width;x+=step){var p=Unproject(f,x,y,f.Convention);if(!float.IsNaN(p.x))points.Add(p);}
            return points;
        }

        /// <summary>Distance along a pointing ray to the first cloud point within `radius` of it.</summary>
        public static bool PickAlongRay(IReadOnlyList<Vector3> points,Ray ray,float radius,out Vector3 hit)
        {
            float best=float.MaxValue;hit=default;var d=ray.direction.normalized;
            foreach(var p in points)
            {
                var v=p-ray.origin;float t=Vector3.Dot(v,d);if(t<.1f||t>=best)continue;
                if((v-d*t).sqrMagnitude<=radius*radius){best=t;hit=p;}
            }
            return best<float.MaxValue;
        }

        /// <summary>Floor under a point: the lowest 2 cm height band below it holding at least 4 % of the nearby points.</summary>
        public static float FloorHeight(IReadOnlyList<Vector3> points,Vector3 near,float radius=2f)
        {
            var heights=new List<float>();
            foreach(var p in points){var dx=p.x-near.x;var dz=p.z-near.z;if(dx*dx+dz*dz<=radius*radius&&p.y<=near.y+.05f)heights.Add(p.y);}
            if(heights.Count<20)return float.NegativeInfinity;
            heights.Sort();float lo=heights[0];var bins=new int[Mathf.Max(1,Mathf.CeilToInt((near.y+.05f-lo)/.02f)+1)];
            foreach(var h in heights)bins[Mathf.Clamp((int)((h-lo)/.02f),0,bins.Length-1)]++;
            for(int i=0;i<bins.Length;i++)if(bins[i]>=heights.Count*.04f)return lo+(i+1)*.02f;
            return float.NegativeInfinity;
        }

        /// <summary>Walls: vertical planes (RANSAC, fixed seed) whose inliers span over 2.5 m sideways or reach above 2.3 m
        /// over the floor. A cabinet front is narrower and lower, so it stays part of the object.</summary>
        public static List<Plane> Walls(IReadOnlyList<Vector3> points,float floorY,int maxWalls=3)
        {
            // Only points above the floor: a vertical plane through the front of a box also crosses a long strip of floor,
            // which made the box front look 4 m wide and removed it as a wall (Editor test, Nov 30).
            var walls=new List<Plane>();var random=new System.Random(7);
            var remaining=float.IsNegativeInfinity(floorY)?new List<Vector3>(points):System.Linq.Enumerable.ToList(System.Linq.Enumerable.Where(points,p=>p.y>floorY+.1f));
            for(int w=0;w<maxWalls&&remaining.Count>200;w++)
            {
                Plane best=default;int bestCount=0;
                for(int i=0;i<300;i++)
                {
                    var p=remaining[random.Next(remaining.Count)];var q=remaining[random.Next(remaining.Count)];
                    var along=q-p;along.y=0;if(along.sqrMagnitude<.09f)continue;
                    var n=Vector3.Cross(along,Vector3.up).normalized;var plane=new Plane(n,p);int count=0;
                    for(int k=0;k<remaining.Count;k+=4)if(Mathf.Abs(plane.GetDistanceToPoint(remaining[k]))<.02f)count++;
                    if(count>bestCount){bestCount=count;best=plane;}
                }
                if(bestCount*4<300)break;
                var inliers=new List<Vector3>();var rest=new List<Vector3>();
                foreach(var p in remaining)(Mathf.Abs(best.GetDistanceToPoint(p))<.02f?inliers:rest).Add(p);
                var side=Vector3.Cross(best.normal,Vector3.up);float s0=float.MaxValue,s1=float.MinValue,top=float.MinValue;
                foreach(var p in inliers){float s=Vector3.Dot(p,side);s0=Mathf.Min(s0,s);s1=Mathf.Max(s1,s);top=Mathf.Max(top,p.y);}
                float height=float.IsNegativeInfinity(floorY)?0:top-floorY;
                if(s1-s0<2.5f&&height<2.3f)break; // the largest plane is not a wall, so no smaller one is either
                walls.Add(best);remaining=rest;
            }
            return walls;
        }

        public static Vector3Int Cell(Vector3 p)=>new Vector3Int(Mathf.FloorToInt(p.x/Voxel),Mathf.FloorToInt(p.y/Voxel),Mathf.FloorToInt(p.z/Voxel));
        public static Vector3 Centre(Vector3Int c)=>new Vector3((c.x+.5f)*Voxel,(c.y+.5f)*Voxel,(c.z+.5f)*Voxel);

        /// <summary>Occupied cells (two points or more) near the seed, above the floor and off the walls, connected (26
        /// neighbours) to the seed: the cell at `tap`, or with `existing` every existing cell (multi-view growth).</summary>
        public static HashSet<Vector3Int> Object(IReadOnlyList<Vector3> points,Vector3 tap,float floorY,IReadOnlyList<Plane> walls,HashSet<Vector3Int> existing=null)
        {
            Bounds region;
            if(existing!=null&&existing.Count>0){region=new Bounds(Centre(System.Linq.Enumerable.First(existing)),Vector3.zero);foreach(var c in existing)region.Encapsulate(Centre(c));region.Expand(GrowMargin*2);}
            else region=new Bounds(tap,Vector3.one*SearchRadius*2);
            var counts=new Dictionary<Vector3Int,int>();
            foreach(var p in points)
            {
                if(!region.Contains(p)||p.y<floorY+.03f)continue;
                bool wall=false;foreach(var plane in walls)if(Mathf.Abs(plane.GetDistanceToPoint(p))<.025f){wall=true;break;}
                if(wall)continue;
                var c=Cell(p);counts[c]=counts.TryGetValue(c,out int n)?n+1:1;
            }
            var occupied=new HashSet<Vector3Int>();foreach(var pair in counts)if(pair.Value>=2)occupied.Add(pair.Key);
            var result=new HashSet<Vector3Int>();var queue=new Queue<Vector3Int>();
            if(existing!=null&&existing.Count>0){foreach(var c in existing){result.Add(c);queue.Enqueue(c);}}
            else
            {
                var start=Cell(tap);Vector3Int? seed=null;float best=float.MaxValue;
                for(int dz=-3;dz<=3;dz++)for(int dy=-3;dy<=3;dy++)for(int dx=-3;dx<=3;dx++)
                {var c=start+new Vector3Int(dx,dy,dz);if(!occupied.Contains(c))continue;float d=(Centre(c)-tap).sqrMagnitude;if(d<best){best=d;seed=c;}}
                if(seed==null)return result;
                result.Add(seed.Value);queue.Enqueue(seed.Value);
            }
            while(queue.Count>0)
            {
                var c=queue.Dequeue();
                for(int dz=-1;dz<=1;dz++)for(int dy=-1;dy<=1;dy++)for(int dx=-1;dx<=1;dx++)
                {var n=c+new Vector3Int(dx,dy,dz);if(occupied.Contains(n)&&result.Add(n))queue.Enqueue(n);}
            }
            return result;
        }

        public static Bounds Extent(IEnumerable<Vector3Int> cells)
        {
            bool first=true;var b=new Bounds();
            foreach(var c in cells){var p=Centre(c);if(first){b=new Bounds(p,Vector3.one*Voxel);first=false;}else b.Encapsulate(new Bounds(p,Vector3.one*Voxel));}
            return b;
        }

        /// <summary>Outer faces of the cells as triangles (three world points each), for the cube highlight and the region.</summary>
        public static List<Vector3> Faces(HashSet<Vector3Int> cells)
        {
            var tris=new List<Vector3>();float h=Voxel*.5f;
            Vector3Int[] dirs={Vector3Int.right,Vector3Int.left,Vector3Int.up,Vector3Int.down,new Vector3Int(0,0,1),new Vector3Int(0,0,-1)};
            foreach(var c in cells)
            {
                var o=Centre(c);
                foreach(var d in dirs)
                {
                    if(cells.Contains(c+d))continue;
                    Vector3 n=d;var a=n.x!=0?Vector3.up:Vector3.right;var b=Vector3.Cross(n,a);
                    var centre=o+n*h;var p0=centre+(-a-b)*h;var p1=centre+(a-b)*h;var p2=centre+(a+b)*h;var p3=centre+(-a+b)*h;
                    tris.AddRange(new[]{p0,p1,p2,p0,p2,p3});
                }
            }
            return tris;
        }

        /// <summary>Median |depth along ray − scene-mesh hit| of a convention: lower is better.</summary>
        public static float Score(IReadOnlyList<float> predicted,IReadOnlyList<float> measured)
        {
            var errors=new List<float>();for(int i=0;i<predicted.Count;i++)if(!float.IsNaN(predicted[i])&&!float.IsNaN(measured[i]))errors.Add(Mathf.Abs(predicted[i]-measured[i]));
            if(errors.Count<20)return float.PositiveInfinity;
            errors.Sort();return errors[errors.Count/2];
        }
    }
}
