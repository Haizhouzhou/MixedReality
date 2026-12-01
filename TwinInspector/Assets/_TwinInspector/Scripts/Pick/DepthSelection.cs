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

        /// <summary>The limit around a selected object: upright, turned by `Yaw` degrees about the vertical, standing on the
        /// floor. Later views only add points inside it; the user can enlarge or shrink it.</summary>
        [Serializable] public sealed class Box
        {
            public Vector3 Center;public float Yaw;public Vector3 Size;
            public bool Contains(Vector3 p){var r=Quaternion.Euler(0,-Yaw,0)*(p-Center);return Mathf.Abs(r.x)<=Size.x*.5f&&Mathf.Abs(r.y)<=Size.y*.5f&&Mathf.Abs(r.z)<=Size.z*.5f;}
            /// <summary>Scaled about its centre, the bottom kept on the floor.</summary>
            public Box Scaled(float factor,float floorY)
            {
                var size=Vector3.Max(Size*factor,Vector3.one*.1f);float bottom=float.IsNegativeInfinity(floorY)?Center.y-Size.y*.5f:floorY;
                return new Box{Center=new Vector3(Center.x,bottom+size.y*.5f,Center.z),Yaw=Yaw,Size=size};
            }
            public Vector3[] Corners()
            {
                var c=new Vector3[8];var q=Quaternion.Euler(0,Yaw,0);
                for(int i=0;i<8;i++)c[i]=Center+q*Vector3.Scale(Size*.5f,new Vector3((i&1)==0?-1:1,(i&2)==0?-1:1,(i&4)==0?-1:1));
                return c;
            }
        }

        /// <summary>Depth-image pixel of a world point; false behind the view or outside the image.</summary>
        public static bool PixelOf(Frame f,Vector3 world,out int x,out int y)
        {
            var local=Quaternion.Inverse(f.Pose.rotation)*(world-f.Pose.position);x=y=-1;
            if(local.z<=.01f)return false;
            float u=(local.x/local.z-f.TanLeft)/(f.TanRight-f.TanLeft),v=(local.y/local.z-f.TanDown)/(f.TanUp-f.TanDown);
            if(f.Convention.flipRows)v=1-v;
            x=Mathf.FloorToInt(u*f.Width);y=Mathf.FloorToInt(v*f.Height);
            return x>=0&&y>=0&&x<f.Width&&y<f.Height;
        }

        /// <summary>World point of every pixel (NaN where depth is invalid).</summary>
        public static Vector3[] PointGrid(Frame f)
        {
            var grid=new Vector3[f.Width*f.Height];
            for(int y=0;y<f.Height;y++)for(int x=0;x<f.Width;x++)grid[y*f.Width+x]=Unproject(f,x,y,f.Convention);
            return grid;
        }

        static bool Usable(Vector3 p,float floorY,IReadOnlyList<Plane> walls)
        {
            if(float.IsNaN(p.x)||p.y<floorY+.03f)return false;
            foreach(var plane in walls)if(Mathf.Abs(plane.GetDistanceToPoint(p))<.025f)return false;
            return true;
        }

        /// <summary>The object in the depth image: from the pixel at `tap`, 4-connected pixels whose 3D points are close to
        /// their neighbour's (2 cm plus 2 % of the distance), off the floor and walls. A depth jump (the wall behind a chair,
        /// the next object) ends the region. Over `maxFraction` of the image means the pinch hit background.</summary>
        public static List<Vector3> SegmentImage(Frame f,Vector3[] grid,Vector3 tap,float floorY,IReadOnlyList<Plane> walls,float maxFraction=.4f)
        {
            var result=new List<Vector3>();
            if(!PixelOf(f,tap,out int sx,out int sy))return result;
            int seed=-1;float best=float.MaxValue;
            for(int dy=-6;dy<=6;dy++)for(int dx=-6;dx<=6;dx++)
            {
                int x=sx+dx,y=sy+dy;if(x<0||y<0||x>=f.Width||y>=f.Height)continue;
                var p=grid[y*f.Width+x];if(!Usable(p,floorY,walls))continue;
                float d=(p-tap).sqrMagnitude;if(d<best&&d<.01f){best=d;seed=y*f.Width+x;}
            }
            if(seed<0)return result;
            var seen=new bool[grid.Length];var queue=new Queue<int>();seen[seed]=true;queue.Enqueue(seed);int limit=(int)(grid.Length*maxFraction);
            while(queue.Count>0)
            {
                int i=queue.Dequeue();var p=grid[i];result.Add(p);
                if(result.Count>limit){result.Clear();return result;}
                int x=i%f.Width,y=i/f.Width;float step=.02f+.02f*Vector3.Distance(p,f.Pose.position);
                void Visit(int nx,int ny)
                {
                    if(nx<0||ny<0||nx>=f.Width||ny>=f.Height)return;int n=ny*f.Width+nx;if(seen[n])return;
                    var q=grid[n];if(!Usable(q,floorY,walls)||(q-p).sqrMagnitude>step*step)return;
                    seen[n]=true;queue.Enqueue(n);
                }
                Visit(x+1,y);Visit(x-1,y);Visit(x,y+1);Visit(x,y-1);
            }
            return result;
        }

        /// <summary>Upright box around the points (main horizontal direction from their spread), standing on the floor,
        /// with `margin` added on every side but the bottom.</summary>
        public static Box FitBox(IReadOnlyList<Vector3> points,float floorY,float margin=.08f,Vector3? viewer=null)
        {
            var box=FitTight(points,floorY,margin);
            if(viewer==null)return box;
            // One view sees the front (a grazing top often not even that), so the box would be only a few centimetres deep
            // and later views of the back would fall outside it. Deepen it away from the viewer to at least its width.
            var away=box.Center-viewer.Value;away.y=0;if(away.sqrMagnitude<1e-6f)return box;away.Normalize();
            var local=Quaternion.Euler(0,-box.Yaw,0)*away;bool alongX=Mathf.Abs(local.x)>Mathf.Abs(local.z);
            float depth=alongX?box.Size.x:box.Size.z,width=alongX?box.Size.z:box.Size.x,target=Mathf.Clamp(width,.3f,1.2f);
            if(depth>=target)return box;
            var size=box.Size;if(alongX)size.x=target;else size.z=target;
            var axis=Quaternion.Euler(0,box.Yaw,0)*(alongX?Vector3.right*Mathf.Sign(local.x):Vector3.forward*Mathf.Sign(local.z));
            return new Box{Center=box.Center+axis*(target-depth)*.5f,Yaw=box.Yaw,Size=size};
        }
        static Box FitTight(IReadOnlyList<Vector3> points,float floorY,float margin)
        {
            Vector3 mean=Vector3.zero;foreach(var p in points)mean+=p;mean/=Mathf.Max(1,points.Count);
            float xx=0,xz=0,zz=0;foreach(var p in points){float dx=p.x-mean.x,dz=p.z-mean.z;xx+=dx*dx;xz+=dx*dz;zz+=dz*dz;}
            // Principal direction angle from +x towards +z; Unity's yaw turns +x towards -z, hence the minus.
            float yaw=-.5f*Mathf.Atan2(2*xz,xx-zz)*Mathf.Rad2Deg;var inv=Quaternion.Euler(0,-yaw,0);
            Vector3 lo=Vector3.one*float.MaxValue,hi=Vector3.one*float.MinValue;
            foreach(var p in points){var r=inv*(p-mean);lo=Vector3.Min(lo,r);hi=Vector3.Max(hi,r);}
            float bottom=float.IsNegativeInfinity(floorY)?lo.y+mean.y:floorY;float top=hi.y+mean.y+margin;
            var centreLocal=new Vector3((lo.x+hi.x)*.5f,0,(lo.z+hi.z)*.5f);
            var centre=mean+Quaternion.Euler(0,yaw,0)*centreLocal;centre.y=(bottom+top)*.5f;
            return new Box{Center=centre,Yaw=yaw,Size=new Vector3(hi.x-lo.x+2*margin,top-bottom,hi.z-lo.z+2*margin)};
        }

        /// <summary>Cells of the object inside the box: occupied cells (2+ points) connected to the cells of `seeds`.</summary>
        public static HashSet<Vector3Int> Cells(IReadOnlyList<Vector3> points,Box box,IEnumerable<Vector3> seeds)
        {
            var counts=new Dictionary<Vector3Int,int>();
            foreach(var p in points)if(box.Contains(p)){var c=Cell(p);counts[c]=counts.TryGetValue(c,out int n)?n+1:1;}
            var occupied=new HashSet<Vector3Int>();foreach(var pair in counts)if(pair.Value>=2)occupied.Add(pair.Key);
            var result=new HashSet<Vector3Int>();var queue=new Queue<Vector3Int>();
            foreach(var s in seeds){var c=Cell(s);if(occupied.Contains(c)&&result.Add(c))queue.Enqueue(c);}
            while(queue.Count>0)
            {
                var c=queue.Dequeue();
                for(int dz=-1;dz<=1;dz++)for(int dy=-1;dy<=1;dy++)for(int dx=-1;dx<=1;dx++)
                {var n=c+new Vector3Int(dx,dy,dz);if(occupied.Contains(n)&&result.Add(n))queue.Enqueue(n);}
            }
            return result;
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
        public static List<Vector3> Faces(HashSet<Vector3Int> cells,float scale=1)
        {
            var tris=new List<Vector3>();float h=Voxel*.5f*scale;bool solid=scale>=1;
            Vector3Int[] dirs={Vector3Int.right,Vector3Int.left,Vector3Int.up,Vector3Int.down,new Vector3Int(0,0,1),new Vector3Int(0,0,-1)};
            foreach(var c in cells)
            {
                var o=Centre(c);
                foreach(var d in dirs)
                {
                    if(solid&&cells.Contains(c+d))continue;
                    Vector3 n=d;var a=n.x!=0?Vector3.up:Vector3.right;var b=Vector3.Cross(n,a);
                    var centre=o+n*h;var p0=centre+(-a-b)*h;var p1=centre+(a-b)*h;var p2=centre+(a+b)*h;var p3=centre+(-a+b)*h;
                    tris.AddRange(new[]{p0,p1,p2,p0,p2,p3});
                }
            }
            return tris;
        }

        /// <summary>The object SAM outlined in a render of the scene mesh: points that project inside the mask (logit ≥
        /// `logit`, within `window`, 1024 px image) at a plausible view depth, grouped into 3 cm cells (2+ points) and kept
        /// when connected to a seed's cell. Unlike a box, it follows the object's own outline, so another object standing in
        /// the same area stays out (device test, Dec 1).</summary>
        public static HashSet<Vector3Int> MaskCells(IReadOnlyList<Vector3> points,Matrix4x4 worldToClip,float[] mask,Rect window,float near,float far,IEnumerable<Vector3> seeds,float logit=-1f)
            => MaskCells(points,(Vector3 p,out Vector2 pixel,out float depth)=>ObjectSelection.Project(worldToClip,p,out pixel,out depth),mask,window,near,far,seeds,logit);

        /// <summary>A projection into SAM's 1024 px image (top-left origin) with the depth along the view axis.</summary>
        public delegate bool Projector(Vector3 world,out Vector2 pixel,out float depth);

        /// <summary>The same with any projection, e.g. the calibrated camera with lens distortion (CameraModel).</summary>
        public static HashSet<Vector3Int> MaskCells(IReadOnlyList<Vector3> points,Projector project,float[] mask,Rect window,float near,float far,IEnumerable<Vector3> seeds,float logit=-1f)
        {
            var counts=new Dictionary<Vector3Int,int>();
            foreach(var p in points)
            {
                if(!project(p,out var pixel,out float depth)||depth<near||depth>far||!window.Contains(pixel))continue;
                if(mask!=null&&PickGeometry.Bilinear(mask,256,256,pixel.x/4-.5f,pixel.y/4-.5f)<logit)continue;
                var c=Cell(p);counts[c]=counts.TryGetValue(c,out int n)?n+1:1;
            }
            var occupied=new HashSet<Vector3Int>();foreach(var pair in counts)if(pair.Value>=2)occupied.Add(pair.Key);
            var result=new HashSet<Vector3Int>();var queue=new Queue<Vector3Int>();
            foreach(var s in seeds)
            {
                var c=Cell(s);
                // A seed may sit in a neighbouring cell of the sampled surface.
                for(int dz=-1;dz<=1;dz++)for(int dy=-1;dy<=1;dy++)for(int dx=-1;dx<=1;dx++){var n=c+new Vector3Int(dx,dy,dz);if(occupied.Contains(n)&&result.Add(n))queue.Enqueue(n);}
            }
            while(queue.Count>0)
            {
                var c=queue.Dequeue();
                for(int dz=-1;dz<=1;dz++)for(int dy=-1;dy<=1;dy++)for(int dx=-1;dx<=1;dx++)
                {var n=c+new Vector3Int(dx,dy,dz);if(occupied.Contains(n)&&result.Add(n))queue.Enqueue(n);}
            }
            return result;
        }

        /// <summary>Points spread over scene-mesh triangles (world space) whose centroid is within `radius` of `centre`, about
        /// `step` apart, at most `max`. The headset's scene mesh is placed by the system and stays aligned with the room;
        /// reading the depth image ourselves was 37 cm off on the headset (Dec 1), so Reality selection works on the mesh.</summary>
        public static List<Vector3> SampleMesh(IEnumerable<(Vector3[] vertices,int[] triangles)> meshes,Vector3 centre,float radius,float step=.02f,int max=400000)
        {
            var points=new List<Vector3>();float r2=radius*radius;
            foreach(var (v,t) in meshes)
            {
                if(v==null||t==null)continue;
                for(int i=0;i+2<t.Length;i+=3)
                {
                    var a=v[t[i]];var b=v[t[i+1]];var c=v[t[i+2]];var m=(a+b+c)/3;if((m-centre).sqrMagnitude>r2)continue;
                    float edge=Mathf.Max((b-a).magnitude,Mathf.Max((c-b).magnitude,(a-c).magnitude));int n=Mathf.Clamp(Mathf.CeilToInt(edge/step),1,60);
                    for(int u=0;u<=n;u++)for(int w=0;u+w<=n;w++){points.Add(a+(b-a)*(u/(float)n)+(c-a)*(w/(float)n));if(points.Count>=max)return points;}
                }
            }
            return points;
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
