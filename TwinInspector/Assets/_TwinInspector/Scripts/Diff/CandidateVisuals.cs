using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace TwinInspector
{
    /// <summary>Auto compare candidates in 3D: a marker with type and size above each change, and its cells as translucent
    /// boxes in the type colour (a moved object: where it was, and where it is now in the New colour). A hint (a small
    /// difference to look at) has fainter boxes and a "to check" marker.</summary>
    public sealed class CandidateVisuals : MonoBehaviour
    {
        public sealed class Visual {public Candidate Candidate;public AnnotationMarker Marker;public RegionPatch Patch,Paired;public int Built=-1;}
        readonly Dictionary<string,Visual> visuals=new Dictionary<string,Visual>();
        AppBootstrap app;
        public IEnumerable<Visual> Items=>visuals.Values;
        public void Initialize(AppBootstrap application){app=application;app.Changes.Changed+=Refresh;L.Changed+=Refresh;Refresh();}
        void Refresh()
        {
            if(!app||!app.Changes)return;
            var live=new HashSet<string>(app.Changes.Candidates.Select(c=>c.id));
            foreach(var id in visuals.Keys.Where(id=>!live.Contains(id)).ToArray()){Discard(visuals[id]);visuals.Remove(id);}
            foreach(var c in app.Changes.Candidates)
            {
                if(!visuals.TryGetValue(c.id,out var item))
                {
                    var parent=app.Root.transform;
                    var marker=Instantiate(app.Tokens.AnnotationPrefab,parent).GetComponent<AnnotationMarker>();
                    item=new Visual{Marker=marker,Patch=Patch("Candidate cells "+c.id),Paired=Patch("Candidate new place "+c.id)};visuals.Add(c.id,item);
                }
                var change=app.Changes.ChangeOf(c);
                int version=c.chunk_or_tile_version*2+(c.hint?1:0);
                if(change!=null&&item.Built!=version)
                {
                    item.Built=version;
                    var toLocal=item.Patch.transform.worldToLocalMatrix*app.Root.WorldToTwinMatrix.inverse;
                    // A hint is fainter: a place to look at, not a change yet.
                    BuildCells(item.Patch,change.Cells,app.Changes.CellM,toLocal,AnnotationTypes.Colour(c.Type),c.hint?(c.strong?.2f:.12f):.3f);
                    if(change.PairedCells!=null)BuildCells(item.Paired,change.PairedCells,app.Changes.CellM,toLocal,AnnotationTypes.Colour(AnnotationType.New),.3f);
                    else BuildCells(item.Paired,new Vector3Int[0],app.Changes.CellM,toLocal,Color.clear,0);
                }
                item.Candidate=c;item.Marker.UpdateCandidate(c,app.Changes.Selected==c,app.Root,app.Tokens);
            }
        }
        RegionPatch Patch(string name){var patch=new GameObject(name).AddComponent<RegionPatch>();patch.transform.SetParent(app.Root.transform,false);return patch;}
        static void Discard(Visual v){if(v.Marker)Destroy(v.Marker.gameObject);if(v.Patch)Destroy(v.Patch.gameObject);if(v.Paired)Destroy(v.Paired.gameObject);}

        /// <summary>The outer faces of a set of twin cells (Z up, cellM) as boxes, through twinToLocal into the patch.</summary>
        public static void BuildCells(RegionPatch patch,IList<Vector3Int> cells,float cellM,Matrix4x4 twinToLocal,Color tint,float alpha)
        {
            var set=new HashSet<Vector3Int>(cells);var corners=new List<Vector3>();
            Vector3Int[] directions={Vector3Int.right,Vector3Int.left,Vector3Int.up,Vector3Int.down,new Vector3Int(0,0,1),new Vector3Int(0,0,-1)};
            float h=cellM*.5f;
            foreach(var c in set)
            {
                var o=((Vector3)c+Vector3.one*.5f)*cellM;
                foreach(var d in directions)
                {
                    if(set.Contains(c+d))continue;
                    Vector3 n=d;var a=n.x!=0?Vector3.up:Vector3.right;var b=Vector3.Cross(n,a);
                    var centre=o+n*h;corners.AddRange(new[]{centre+(-a-b)*h,centre+(a-b)*h,centre+(a+b)*h,centre+(-a-b)*h,centre+(a+b)*h,centre+(-a+b)*h});
                }
            }
            var indices=Enumerable.Range(0,corners.Count).ToArray();var all=Enumerable.Range(0,corners.Count/3).ToArray();
            patch.Build(corners.ToArray(),indices,all,null,twinToLocal,AppBootstrap.Instance.Tokens.DiffPatchMaterial,AnnotationType.Note,alpha,20000,tint);
        }
        void LateUpdate()
        {
            if(!app||!app.Ready||!app.Changes)return;
            foreach(var item in visuals.Values)
            {
                bool show=app.Changes.Shown(item.Candidate);
                item.Marker.gameObject.SetActive(show);item.Patch.gameObject.SetActive(show);item.Paired.gameObject.SetActive(show);if(show)item.Marker.Present(app.Viewer);
            }
        }
        void OnDestroy(){if(app&&app.Changes)app.Changes.Changed-=Refresh;L.Changed-=Refresh;foreach(var v in visuals.Values)Discard(v);}
    }
}
