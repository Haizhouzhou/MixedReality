using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

namespace TwinInspector
{
    /// <summary>Reality-mode Select object from headset depth only (no twin, no camera image; the colour cameras need a
    /// calibration first). First the object is found in the depth image itself: from the pinched pixel, neighbouring pixels
    /// join while their 3D points stay close, so the depth jump to the wall behind or to the next object ends it; floor and
    /// walls never join. Its points give an upright limit box. Later views (step aside, pause) add only points inside the
    /// box, and Larger/Smaller rescale the box and recompute from every point gathered so far. Growing 3 cm cells in 3D
    /// alone took in everything near a chair (device test, Dec 1).</summary>
    public sealed partial class ObjectSelector
    {
        public bool RealityMode {get;private set;}
        public bool Confirmed {get;private set;}
        public int Views {get;private set;}
        public DepthSelection.Box LimitBox {get;private set;}
        Ray aim;HashSet<Vector3Int> cells;float floorY;List<Plane> walls;
        readonly List<Vector3> gathered=new List<Vector3>();List<Vector3> objectSeeds;
        Vector3 captureHead,lastHead;Quaternion captureRotation;float stillSince;bool growing;
        RegionPatch cubes;LineRenderer boxLines;
        /// <summary>A new view is taken after 35 cm or 20 degrees of head movement, once the head has been still for 0.4 s
        /// (depth then matches the tracked pose).</summary>
        public const float NewViewMetres=.35f, NewViewDegrees=20, StillSeconds=.4f, StillSpeed=.15f;
        /// <summary>Points kept for rescaling the box: within this distance of the pinch, at most MaxGathered.</summary>
        const float GatherRadius=2.5f;const int MaxGathered=300000, MaxShownCells=3500;

        async Task ProcessReality()
        {
            RealityMode=true;Confirmed=false;PointOnly=false;Views=0;gathered.Clear();Set(State.Processing);
            operation=new System.Threading.CancellationTokenSource();operation.CancelAfter(TimeSpan.FromSeconds(20));var token=operation.Token;
            var clock=System.Diagnostics.Stopwatch.StartNew();string outcome="failed";int objectPoints=0;
            try
            {
                var frame=await app.Depth.CaptureAsync(token);
                if(frame==null){outcome="no depth";Notify("toast.depthUnavailable");return;}
                var grid=await Task.Run(()=>DepthSelection.PointGrid(frame),token);
                var cloud=new List<Vector3>(grid.Length/4);for(int y=0;y<frame.Height;y+=2)for(int x=0;x<frame.Width;x+=2){var p=grid[y*frame.Width+x];if(!float.IsNaN(p.x))cloud.Add(p);}
                Vector3 tap;
                if(!DepthSelection.PickAlongRay(cloud,aim,.04f,out tap))
                {
                    if(!Physics.Raycast(aim,out var meshHit,10,1<<9,QueryTriggerInteraction.Ignore)){outcome="nothing pointed at";Notify("toast.noObjectFound");return;}
                    tap=meshHit.point;
                }
                tapPoint=tap;tapNormal=-aim.direction;
                var found=await Task.Run(()=>
                {
                    float floor=DepthSelection.FloorHeight(cloud,tap);
                    var near=cloud.Where(p=>(p-tap).sqrMagnitude<9).ToList();
                    var w=DepthSelection.Walls(near,floor);
                    return (floor,w,DepthSelection.SegmentImage(frame,grid,tap,floor,w));
                },token);
                floorY=found.floor;walls=found.w;var points=found.Item3;objectPoints=points.Count;
                if(points.Count<30){outcome="no object, point";ReviewPoint();return;}
                LimitBox=DepthSelection.FitBox(points,floorY,.08f,frame.Pose.position);
                if(Mathf.Max(LimitBox.Size.x,Mathf.Max(LimitBox.Size.y,LimitBox.Size.z))>DepthSelection.MaxExtent)
                {outcome="too large (wall or floor), point";Notify("toast.realityTooLarge");ReviewPoint();return;}
                objectSeeds=points;Gather(grid);
                await Recompute(token);
                Views=1;captureHead=app.Viewer.transform.position;captureRotation=app.Viewer.transform.rotation;
                outcome="selected";Set(State.Review);
            }
            catch(OperationCanceledException){outcome="cancelled";}
            catch(Exception error){DevLog.Write("Reality select failed: "+error);Notify("toast.noObjectFound");}
            finally
            {
                DevLog.Write(FormattableString.Invariant($"Reality select result={outcome} object_points={objectPoints} cells={cells?.Count??0} box={(LimitBox==null?"-":$"{LimitBox.Size.x:F2}x{LimitBox.Size.z:F2}x{LimitBox.Size.y:F2}")} floor={floorY:F2} walls={walls?.Count??0} convention={app.Depth.LastConvention} total_ms={clock.Elapsed.TotalMilliseconds:F0}"));
                operation?.Dispose();operation=null;
                if(Current==State.Processing)Set(State.Waiting);
            }
        }

        /// <summary>Keeps usable points near the pinch from a frame (for later rescaling of the box).</summary>
        void Gather(Vector3[] grid)
        {
            foreach(var p in grid)
            {
                if(gathered.Count>=MaxGathered)break;
                if(float.IsNaN(p.x)||(p-tapPoint).sqrMagnitude>GatherRadius*GatherRadius||p.y<floorY+.03f)continue;
                bool wall=false;foreach(var plane in walls)if(Mathf.Abs(plane.GetDistanceToPoint(p))<.025f){wall=true;break;}
                if(!wall)gathered.Add(p);
            }
        }

        /// <summary>Cells inside the box connected to the object found in the first image.</summary>
        async Task Recompute(System.Threading.CancellationToken token)
        {
            var box=LimitBox;var points=gathered.ToArray();var seeds=objectSeeds;
            cells=await Task.Run(()=>DepthSelection.Cells(points,box,seeds),token);
            ShowCubes();Summarise();
        }

        /// <summary>Larger or smaller limit box (factor 1.2 or 1/1.2), then the cells are recomputed.</summary>
        public void ScaleBox(float factor)
        {
            if(!RealityMode||LimitBox==null||Current!=State.Review||Confirmed||growing)return;
            LimitBox=LimitBox.Scaled(factor,floorY);_=RescaleAsync();
        }
        async Task RescaleAsync()
        {
            growing=true;
            try{await Recompute(destroyCancellationToken);DevLog.Write(FormattableString.Invariant($"Reality select box {LimitBox.Size.x:F2}x{LimitBox.Size.z:F2}x{LimitBox.Size.y:F2} cells={cells.Count}"));Changed?.Invoke();}
            catch(OperationCanceledException){}
            finally{growing=false;}
        }

        void RealityLateUpdate()
        {
            if(Confirmed||growing||cells==null)return;
            var head=app.Viewer.transform;float dt=Mathf.Max(Time.unscaledDeltaTime,1e-4f);
            float speed=(head.position-lastHead).magnitude/dt;lastHead=head.position;
            if(speed>StillSpeed){stillSince=Time.unscaledTime;return;}
            if(Time.unscaledTime-stillSince<StillSeconds)return;
            bool moved=Vector3.Distance(head.position,captureHead)>NewViewMetres||Quaternion.Angle(head.rotation,captureRotation)>NewViewDegrees;
            if(moved)_=AddView();
        }

        async Task AddView()
        {
            growing=true;captureHead=app.Viewer.transform.position;captureRotation=app.Viewer.transform.rotation;
            try
            {
                var frame=await app.Depth.CaptureAsync(destroyCancellationToken);
                if(frame==null||cells==null||Confirmed)return;
                var grid=await Task.Run(()=>DepthSelection.PointGrid(frame),destroyCancellationToken);
                int before=cells.Count;Gather(grid);
                // Seeds for the new view: the object's own points so far (its cells' centres).
                objectSeeds=cells.Select(DepthSelection.Centre).ToList();
                await Recompute(destroyCancellationToken);
                if(cells.Count>before)Views++;
                Changed?.Invoke();
                DevLog.Write($"Reality select view added={cells.Count-before} cells={cells.Count} views={Views} gathered={gathered.Count}");
            }
            catch(OperationCanceledException){}
            catch(Exception error){DevLog.Write("Reality select view failed: "+error.Message);}
            finally{growing=false;}
        }

        /// <summary>Ends the optional walking and builds the region; the type buttons follow.</summary>
        public void Confirm()
        {
            if(!RealityMode||cells==null||cells.Count==0||Current!=State.Review)return;
            var faces=DepthSelection.Faces(cells);var toTwin=app.Root.WorldToTwinMatrix;
            var points=faces.Select(p=>toTwin.MultiplyPoint3x4(p)).ToArray();var triangles=Enumerable.Range(0,points.Length).ToArray();
            var region=RegionBuilder.Build(points,triangles).ToRegion("depth");region.kind="reality";
            region.cells_twin=cells.Select(c=>TwinRoot.Array(app.Root.WorldToTwin(DepthSelection.Centre(c)))).ToArray();
            region.cell_m=DepthSelection.Voxel;region.views=Views;
            var extent=DepthSelection.Extent(cells).size;region.extent_m=new[]{extent.x,extent.z,extent.y};
            pendingRegion=region;anchorPoint=tapPoint;anchorNormal=tapNormal;Confirmed=true;app.Depth.End();
            if(boxLines)boxLines.enabled=false;Changed?.Invoke();
        }

        void Summarise(){Size=cells.Count>0?DepthSelection.Extent(cells).size:Vector3.zero;LastSummary=FormattableString.Invariant($"{Size.x:F1} × {Size.z:F1} × {Size.y:F1} m");}

        void ShowCubes()
        {
            if(!cubes)cubes=new GameObject("Reality selection cells").AddComponent<RegionPatch>();
            cubes.gameObject.SetActive(true);BuildCells(cubes,cells,SelectionVolume.PendingTint,.7f);
            ShowBox();
        }
        void ShowBox()
        {
            if(!boxLines)
            {
                boxLines=new GameObject("Reality selection limit").AddComponent<LineRenderer>();boxLines.useWorldSpace=true;boxLines.loop=false;
                boxLines.startWidth=boxLines.endWidth=.003f;boxLines.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;boxLines.receiveShadows=false;
                var material=new Material(app.Tokens.InkMaterial);material.SetColor("_BaseColor",SelectionVolume.PendingTint);boxLines.sharedMaterial=material;
            }
            var c=LimitBox.Corners();
            // One continuous path over all 12 edges (some drawn twice).
            int[] path={0,1,3,2,0,4,5,7,6,4,5,1,3,7,6,2};
            boxLines.positionCount=path.Length;for(int i=0;i<path.Length;i++)boxLines.SetPosition(i,c[path[i]]);boxLines.enabled=true;
        }
        /// <summary>Small cubes (1.35 cm) at the cell centres: light enough to see the real object through; full 3 cm cubes
        /// covered it (Dec 1). At most MaxShownCells are drawn.</summary>
        public static void BuildCells(RegionPatch patch,HashSet<Vector3Int> set,Color tint,float alpha)
        {
            var shown=set;
            if(set.Count>MaxShownCells){int stride=Mathf.CeilToInt(set.Count/(float)MaxShownCells);shown=new HashSet<Vector3Int>(set.Where((c,i)=>i%stride==0));}
            var faces=DepthSelection.Faces(shown,.45f).ToArray();var all=Enumerable.Range(0,faces.Length/3).ToArray();var indices=Enumerable.Range(0,faces.Length).ToArray();
            patch.Build(faces,indices,all,null,patch.transform.worldToLocalMatrix,AppBootstrap.Instance.Tokens.DiffPatchMaterial,AnnotationType.Note,alpha,50000,tint);
        }
        void ClearReality()
        {
            cells=null;walls=null;objectSeeds=null;gathered.Clear();LimitBox=null;Confirmed=false;Views=0;growing=false;
            if(cubes)Destroy(cubes.gameObject);cubes=null;
            if(boxLines){Destroy(boxLines.sharedMaterial);Destroy(boxLines.gameObject);}boxLines=null;
        }
    }
}
