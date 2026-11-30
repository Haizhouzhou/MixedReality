using System;
using System.Collections.Generic;
using UnityEngine;

namespace TwinInspector
{
    /// <summary>Pure rules for Select object: growing the SAM hits of a pinch into
    /// the whole twin object (its hidden sides and back included). Safe on a worker thread; covered by Editor tests.</summary>
    public static class ObjectSelection
    {
        /// <summary>SAM logits are thresholded at 0; hidden faces of the object project just inside its silhouette, so the
        /// 3D growth accepts a slightly larger mask. Was -3, which let the growth follow a reconstruction error that fused
        /// two objects well past SAM's outline (device test, Nov 30).</summary>
        public const float GrowLogit=-1;
        public const int MaxTriangles=60000;

        public static Rect Grow(Rect rect,float factor,float limit)
        {
            float dx=rect.width*factor*.5f,dy=rect.height*factor*.5f;
            return Rect.MinMaxRect(Mathf.Max(0,rect.xMin-dx),Mathf.Max(0,rect.yMin-dy),Mathf.Min(limit,rect.xMax+dx),Mathf.Min(limit,rect.yMax+dy));
        }

        /// <summary>Image position (1024 px, top-left origin) and view depth of a world point; false behind the camera.</summary>
        public static bool Project(Matrix4x4 worldToClip,Vector3 world,out Vector2 pixel,out float depth)
        {
            var clip=worldToClip*new Vector4(world.x,world.y,world.z,1);depth=clip.w;
            if(clip.w<=1e-4f){pixel=default;return false;}
            pixel=new Vector2((clip.x/clip.w*.5f+.5f)*1024,(1-(clip.y/clip.w*.5f+.5f))*1024);
            return true;
        }

        public sealed class Tile {public string Id;public Vector3[] Vertices;public int[] Triangles;public HashSet<int> Seeds=new HashSet<int>();}
        public sealed class Request
        {
            public List<Tile> Tiles=new List<Tile>();
            public Matrix4x4 WorldToClip;
            public float[] Mask;            // 256x256 SAM logits, or null without SAM
            public Rect Window;             // 1024 px; triangles outside never count
            public float Near,Far;          // view depth window in metres
            public float FloorY;            // world height of the floor under the object
        }
        public sealed class Result
        {
            public Dictionary<string,int[]> Triangles=new Dictionary<string,int[]>();
            public int Count;public Bounds WorldBounds;public bool Truncated;
        }

        /// <summary>Candidates are triangles whose centroid projects into the window and the (slightly grown) mask, at a
        /// plausible depth, and that are not floor. Starting from the triangles SAM's samples hit, the selection grows through
        /// shared vertices (welded at 3 mm, also across tile seams) to every connected candidate: the sides and back of the
        /// object project inside its silhouette too, while the floor it stands on is excluded and stops the growth.</summary>
        public static Result Grow(Request request)
        {
            var tris=new List<(int tile,int index)>();var keys=new Dictionary<long,List<int>>();var vertexKeys=new List<long[]>();
            for(int t=0;t<request.Tiles.Count;t++)
            {
                var tile=request.Tiles[t];var v=tile.Vertices;var f=tile.Triangles;
                for(int i=0;i+2<f.Length;i+=3)
                {
                    var a=v[f[i]];var b=v[f[i+1]];var c=v[f[i+2]];var centroid=(a+b+c)/3;
                    if(!Candidate(request,a,b,c,centroid))continue;
                    int id=tris.Count;tris.Add((t,i/3));var ks=new[]{Key(a),Key(b),Key(c)};vertexKeys.Add(ks);
                    foreach(var k in ks){if(!keys.TryGetValue(k,out var list)){list=new List<int>(4);keys[k]=list;}list.Add(id);}
                }
            }
            var result=new Result();var chosen=new bool[tris.Count];var queue=new Queue<int>();
            for(int id=0;id<tris.Count;id++)if(request.Tiles[tris[id].tile].Seeds.Contains(tris[id].index)){chosen[id]=true;queue.Enqueue(id);}
            int count=queue.Count;
            while(queue.Count>0)
            {
                int id=queue.Dequeue();
                foreach(var k in vertexKeys[id])foreach(var next in keys[k])
                {
                    if(chosen[next])continue;
                    if(count>=MaxTriangles){result.Truncated=true;break;}
                    chosen[next]=true;count++;queue.Enqueue(next);
                }
            }
            var perTile=new Dictionary<int,List<int>>();bool first=true;var bounds=new Bounds();
            for(int id=0;id<tris.Count;id++)
            {
                if(!chosen[id])continue;var (t,index)=tris[id];
                if(!perTile.TryGetValue(t,out var list)){list=new List<int>();perTile[t]=list;}list.Add(index);
                var tile=request.Tiles[t];for(int j=0;j<3;j++){var p=tile.Vertices[tile.Triangles[index*3+j]];if(first){bounds=new Bounds(p,Vector3.zero);first=false;}else bounds.Encapsulate(p);}
            }
            foreach(var pair in perTile){pair.Value.Sort();result.Triangles[request.Tiles[pair.Key].Id]=pair.Value.ToArray();}
            result.Count=count;result.WorldBounds=bounds;return result;
        }

        static bool Candidate(Request r,Vector3 a,Vector3 b,Vector3 c,Vector3 centroid)
        {
            if(centroid.y<r.FloorY-.05f)return false;
            var normal=Vector3.Cross(b-a,c-a);
            if(normal.sqrMagnitude<1e-12f)return false;
            if(Mathf.Abs(normal.normalized.y)>.9f&&centroid.y<r.FloorY+.06f)return false; // the floor (or slab) itself
            if(!Project(r.WorldToClip,centroid,out var pixel,out float depth))return false;
            if(depth<r.Near||depth>r.Far||!r.Window.Contains(pixel))return false;
            if(r.Mask!=null&&PickGeometry.Bilinear(r.Mask,256,256,pixel.x/4-.5f,pixel.y/4-.5f)<GrowLogit)return false;
            return true;
        }

        static long Key(Vector3 p)
        {
            long x=(long)Mathf.Floor(p.x/.003f)&0x1FFFFF,y=(long)Mathf.Floor(p.y/.003f)&0x1FFFFF,z=(long)Mathf.Floor(p.z/.003f)&0x1FFFFF;
            return (x<<42)|(y<<21)|z;
        }
    }
}
