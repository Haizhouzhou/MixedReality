using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace TwinInspector
{
    /// <summary>Continuous highlight for Select object. The selected LOD2 triangles are rasterised into a small 3D grid in the
    /// twin root's frame; the twin shader (TwinSelected in TwinInspection.hlsl) tints its own, finer surface wherever it lies
    /// in that grid. Drawing the LOD2 triangles themselves looked like a loose triangle mesh (device test, Nov 30).
    /// Shows the pending selection, otherwise the selected annotation's object region in its type colour.</summary>
    public sealed class SelectionVolume : MonoBehaviour
    {
        public const float MinVoxel=.025f;
        public const int MaxCells=96;
        public static readonly Color PendingTint=new Color(0f,.78f,1f,.9f);

        public sealed class Grid { public Vector3 Min; public float Voxel; public int X,Y,Z; public byte[] Cells; }

        /// <summary>Marks every cell a triangle passes through (255) and their neighbours (140), so the finer visible surface,
        /// which can sit a few centimetres off the coarse LOD2 one, still falls inside. Input: three points per triangle.</summary>
        public static Grid Voxelize(IReadOnlyList<Vector3> triangles)
        {
            if(triangles==null||triangles.Count<3)throw new ArgumentException("No triangles");
            Vector3 lo=triangles[0],hi=triangles[0];
            foreach(var p in triangles){lo=Vector3.Min(lo,p);hi=Vector3.Max(hi,p);}
            var extent=hi-lo;float voxel=Mathf.Max(MinVoxel,Mathf.Max(extent.x,Mathf.Max(extent.y,extent.z))/(MaxCells-6));
            var grid=new Grid{Voxel=voxel,Min=lo-Vector3.one*voxel*3};
            grid.X=Mathf.Min(MaxCells,Mathf.CeilToInt(extent.x/voxel)+6);grid.Y=Mathf.Min(MaxCells,Mathf.CeilToInt(extent.y/voxel)+6);grid.Z=Mathf.Min(MaxCells,Mathf.CeilToInt(extent.z/voxel)+6);
            var core=new bool[grid.X*grid.Y*grid.Z];
            void Mark(Vector3 p)
            {
                var c=(p-grid.Min)/voxel;int x=(int)c.x,y=(int)c.y,z=(int)c.z;
                if(x>=0&&y>=0&&z>=0&&x<grid.X&&y<grid.Y&&z<grid.Z)core[x+grid.X*(y+grid.Y*z)]=true;
            }
            for(int i=0;i+2<triangles.Count;i+=3)
            {
                var a=triangles[i];var b=triangles[i+1];var c=triangles[i+2];
                float edge=Mathf.Max((b-a).magnitude,Mathf.Max((c-a).magnitude,(c-b).magnitude));
                int n=Mathf.Clamp(Mathf.CeilToInt(edge/(voxel*.5f)),1,400);
                for(int u=0;u<=n;u++)for(int v=0;u+v<=n;v++)Mark(a+(b-a)*(u/(float)n)+(c-a)*(v/(float)n));
            }
            grid.Cells=new byte[core.Length];
            for(int z=0;z<grid.Z;z++)for(int y=0;y<grid.Y;y++)for(int x=0;x<grid.X;x++)
            {
                int i=x+grid.X*(y+grid.Y*z);if(core[i]){grid.Cells[i]=255;continue;}
                // Two cells of soft margin (170, then 90): the finer LOD0 surface lies up to about 5 cm off the LOD2 one, and
                // one cell left it outside in places, which looked patchy on the headset (Dec 1).
                int ring=3;
                for(int dz=-2;dz<=2&&ring>1;dz++)for(int dy=-2;dy<=2&&ring>1;dy++)for(int dx=-2;dx<=2&&ring>1;dx++)
                {
                    int nx=x+dx,ny=y+dy,nz=z+dz;
                    if(nx>=0&&ny>=0&&nz>=0&&nx<grid.X&&ny<grid.Y&&nz<grid.Z&&core[nx+grid.X*(ny+grid.Y*nz)])ring=Mathf.Min(ring,Mathf.Max(Mathf.Abs(dx),Mathf.Max(Mathf.Abs(dy),Mathf.Abs(dz))));
                }
                if(ring==1)grid.Cells[i]=170;else if(ring==2)grid.Cells[i]=90;
            }
            return grid;
        }

        AppBootstrap app;Texture3D texture,empty;Matrix4x4 boxFromLocal;Color tint;bool on;string shownId;AnnotationType shownType;
        CancellationTokenSource building;
        RegionPatch realityPatch,pairedPatch;string realityShownId;

        public void Initialize(AppBootstrap application)
        {
            app=application;
            empty=new Texture3D(1,1,1,TextureFormat.R8,false){name="No selection"};empty.SetPixelData(new byte[]{0},0);empty.Apply(false,true);
            Shader.SetGlobalTexture("_TwinSelection",empty);Shader.SetGlobalFloat("_TwinSelectionOn",0);
            app.Annotations.Changed+=ShowSelected;
        }

        /// <summary>Highlights these world-space triangles (three points each) in the pending selection colour.</summary>
        public async Task ShowAsync(List<Vector3> world,CancellationToken token)
        {
            shownId=null;await Build(world,PendingTint,token);
        }

        /// <summary>Shows the selected annotation's object region, or nothing; a pending Select object result has priority.</summary>
        public void ShowSelected()
        {
            if(!app||!app.Ready)return;
            if(app.Selector&&app.Selector.Current==ObjectSelector.State.Review)return;
            var item=app.Annotations.Selected;var region=item?.region;
            // A Reality-mode object shows its cells only in Reality; with the twin in view it is just its marker (Dec 2: no
            // coloured box over the twin). A twin object lights up only where the twin is drawn. Compare cells show in every view.
            if(region?.kind=="object"&&app.Style.Mode==ViewMode.Passthrough){Hide();return;}
            if(region?.kind=="reality"&&region.cells_twin!=null){if(app.Style.Mode!=ViewMode.Passthrough)Hide();else ShowReality(item);return;}
            if(region?.kind=="compare"&&region.cells_twin!=null){ShowCompare(item);return;}
            if(region==null||region.kind!="object"||region.triangles==null){Hide();return;}
            if(on&&shownId==item.id&&shownType==item.Kind)return;
            var world=new List<Vector3>();var refs=new List<AnnotationRegion.TriangleReference>{region.triangles};
            if(region.additional_triangles!=null)refs.AddRange(region.additional_triangles);
            foreach(var reference in refs)
            {
                if(reference?.indices==null)continue;
                if(!ObjectSelector.TryTileMesh(reference.tile,out var v,out var t)){Hide();return;} // tiles not loaded: no highlight rather than a partial one
                foreach(int index in reference.indices)if(index*3+2<t.Length)for(int j=0;j<3;j++)world.Add(v[t[index*3+j]]);
            }
            if(world.Count<3){Hide();return;}
            var colour=AnnotationTypes.Colour(item.Kind);colour.a=.85f;
            shownId=item.id;shownType=item.Kind;_=Build(world,colour,CancellationToken.None);
        }

        async Task Build(List<Vector3> world,Color colour,CancellationToken token)
        {
            if(realityPatch){Destroy(realityPatch.gameObject);realityPatch=null;realityShownId=null;}
            building?.Cancel();building=CancellationTokenSource.CreateLinkedTokenSource(token);var mine=building.Token;
            var toLocal=app.Root.transform.worldToLocalMatrix;
            var local=new Vector3[world.Count];for(int i=0;i<world.Count;i++)local[i]=toLocal.MultiplyPoint3x4(world[i]);
            var grid=await Task.Run(()=>Voxelize(local),mine);
            if(mine.IsCancellationRequested||!this)return;
            if(texture)Destroy(texture);
            texture=new Texture3D(grid.X,grid.Y,grid.Z,TextureFormat.R8,false){name="Selected object",wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Bilinear};
            texture.SetPixelData(grid.Cells,0);texture.Apply(false,true);
            var size=new Vector3(grid.X,grid.Y,grid.Z)*grid.Voxel;
            boxFromLocal=Matrix4x4.Scale(new Vector3(1/size.x,1/size.y,1/size.z))*Matrix4x4.Translate(-grid.Min);
            tint=colour;on=true;Shader.SetGlobalTexture("_TwinSelection",texture);app.Style.SetSelectionShown(true);
        }

        /// <summary>A Reality-mode selection: its depth cells as cubes in the type colour (the real object has no twin surface).</summary>
        void ShowReality(Annotation item)
        {
            if(realityShownId==item.id&&realityPatch)return;
            Hide();
            var set=new HashSet<Vector3Int>();foreach(var c in item.region.cells_twin)set.Add(DepthSelection.Cell(app.Root.TwinToWorld(TwinRoot.Vector(c))));
            if(!realityPatch)realityPatch=new GameObject("Reality annotation cells").AddComponent<RegionPatch>();
            realityPatch.gameObject.SetActive(true);ObjectSelector.BuildCells(realityPatch,set,AnnotationTypes.Colour(item.Kind),.4f);realityShownId=item.id;
        }
        /// <summary>An auto compare change: its cells as boxes in the type colour (a moved object: also where it is now, in the
        /// New colour), in the twin's frame, in whichever mode the annotation shows.</summary>
        void ShowCompare(Annotation item)
        {
            string key=item.id+":"+item.Kind;
            if(realityShownId==key&&realityPatch)return;
            Hide();
            var region=item.region;float cell=region.cell_m>0?region.cell_m:.2f;
            Vector3Int[] Cells(float[][] centres)=>centres==null?new Vector3Int[0]:System.Array.ConvertAll(centres,c=>new Vector3Int(Mathf.FloorToInt(c[0]/cell),Mathf.FloorToInt(c[1]/cell),Mathf.FloorToInt(c[2]/cell)));
            RegionPatch Make(string name){var patch=new GameObject(name).AddComponent<RegionPatch>();patch.transform.SetParent(app.Root.transform,false);return patch;}
            realityPatch=Make("Compare annotation cells");
            var toLocal=realityPatch.transform.worldToLocalMatrix*app.Root.WorldToTwinMatrix.inverse;
            CandidateVisuals.BuildCells(realityPatch,Cells(region.cells_twin),cell,toLocal,AnnotationTypes.Colour(item.Kind),.4f);
            if(region.paired_new_cells_twin!=null){pairedPatch=Make("Compare annotation new place");CandidateVisuals.BuildCells(pairedPatch,Cells(region.paired_new_cells_twin),cell,toLocal,AnnotationTypes.Colour(AnnotationType.New),.4f);}
            realityShownId=key;
        }
        public void Hide()
        {
            if(realityPatch){Destroy(realityPatch.gameObject);realityPatch=null;}if(pairedPatch){Destroy(pairedPatch.gameObject);pairedPatch=null;}realityShownId=null;
            building?.Cancel();on=false;shownId=null;
            Shader.SetGlobalFloat("_TwinSelectionOn",0);Shader.SetGlobalTexture("_TwinSelection",empty);
            if(app&&app.Style)app.Style.SetSelectionShown(false);
        }

        void LateUpdate()
        {
            if(!on||!app||!app.Root)return;
            // The grid lives in the root's frame, so it follows alignment changes and roaming.
            Shader.SetGlobalMatrix("_TwinSelectionBox",boxFromLocal*app.Root.transform.worldToLocalMatrix);
            var pulse=tint;pulse.a=tint.a*(.8f+.2f*Mathf.Sin(Time.unscaledTime*4));
            Shader.SetGlobalColor("_TwinSelectionColor",pulse);Shader.SetGlobalFloat("_TwinSelectionOn",1);
        }

        void OnDestroy()
        {
            building?.Cancel();
            if(app&&app.Annotations!=null)app.Annotations.Changed-=ShowSelected;
            Shader.SetGlobalFloat("_TwinSelectionOn",0);
            if(texture)Destroy(texture);if(empty)Destroy(empty);if(realityPatch)Destroy(realityPatch.gameObject);if(pairedPatch)Destroy(pairedPatch.gameObject);
        }
    }
}
