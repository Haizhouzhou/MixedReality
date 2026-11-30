using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

namespace TwinInspector
{
    /// <summary>Reality-mode Select object from headset depth only (no twin, no camera image; the colour cameras need a
    /// calibration first). A pinch takes one depth frame: the pointing ray meets the depth cloud, the floor and walls are
    /// removed, and the 3 cm cells connected to that point are the object, shown as cyan cubes. Until Confirm, stepping to
    /// another side and pausing adds the cells seen from there. Walking all round is optional: many objects stand against
    /// a wall.</summary>
    public sealed partial class ObjectSelector
    {
        public bool RealityMode {get;private set;}
        public bool Confirmed {get;private set;}
        public int Views {get;private set;}
        Ray aim;HashSet<Vector3Int> cells;float floorY;List<Plane> walls;
        Vector3 captureHead,lastHead;Quaternion captureRotation;float stillSince;bool growing;
        RegionPatch cubes;
        /// <summary>A new view is taken after 35 cm or 20 degrees of head movement, once the head has been still for 0.4 s
        /// (camera and depth then match the tracked pose).</summary>
        public const float NewViewMetres=.35f, NewViewDegrees=20, StillSeconds=.4f, StillSpeed=.15f;

        async Task ProcessReality()
        {
            RealityMode=true;Confirmed=false;PointOnly=false;Views=0;Set(State.Processing);
            operation=new System.Threading.CancellationTokenSource();operation.CancelAfter(TimeSpan.FromSeconds(20));var token=operation.Token;
            var clock=System.Diagnostics.Stopwatch.StartNew();string outcome="failed";int pointCount=0;
            try
            {
                var frame=await app.Depth.CaptureAsync(token);
                if(frame==null){outcome="no depth";Notify("toast.depthUnavailable");return;}
                var cloud=await Task.Run(()=>DepthSelection.Cloud(frame,2),token);pointCount=cloud.Count;
                Vector3 tap;
                if(!DepthSelection.PickAlongRay(cloud,aim,.04f,out tap))
                {
                    if(!Physics.Raycast(aim,out var meshHit,10,1<<9,QueryTriggerInteraction.Ignore)){outcome="nothing pointed at";Notify("toast.noObjectFound");return;}
                    tap=meshHit.point;
                }
                tapPoint=tap;tapNormal=-aim.direction;
                var result=await Task.Run(()=>
                {
                    float floor=DepthSelection.FloorHeight(cloud,tap);
                    var near=cloud.Where(p=>(p-tap).sqrMagnitude<9).ToList();
                    var w=DepthSelection.Walls(near,floor);
                    return (floor,w,DepthSelection.Object(cloud,tap,floor,w));
                },token);
                floorY=result.floor;walls=result.w;cells=result.Item3;
                var extent=DepthSelection.Extent(cells).size;
                if(cells.Count<4||Mathf.Max(extent.x,Mathf.Max(extent.y,extent.z))>DepthSelection.MaxExtent)
                {
                    outcome=cells.Count<4?"no object, point":"too large (wall or floor), point";
                    if(cells.Count>=4)Notify("toast.realityTooLarge");
                    cells=null;ReviewPoint();return;
                }
                Views=1;captureHead=app.Viewer.transform.position;captureRotation=app.Viewer.transform.rotation;
                ShowCubes();Summarise();outcome="selected";Set(State.Review);
            }
            catch(OperationCanceledException){outcome="cancelled";}
            catch(Exception error){DevLog.Write("Reality select failed: "+error);Notify("toast.noObjectFound");}
            finally
            {
                DevLog.Write(FormattableString.Invariant($"Reality select result={outcome} points={pointCount} cells={cells?.Count??0} floor={floorY:F2} walls={walls?.Count??0} convention={app.Depth.LastConvention} total_ms={clock.Elapsed.TotalMilliseconds:F0}"));
                operation?.Dispose();operation=null;
                if(Current==State.Processing)Set(State.Waiting);
            }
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
                var existing=new HashSet<Vector3Int>(cells);
                var grown=await Task.Run(()=>DepthSelection.Object(DepthSelection.Cloud(frame,2),tapPoint,floorY,walls,existing),destroyCancellationToken);
                if(cells==null||Confirmed)return;
                int added=grown.Count-cells.Count;
                var extent=DepthSelection.Extent(grown).size;
                if(added>0&&Mathf.Max(extent.x,Mathf.Max(extent.y,extent.z))<=DepthSelection.MaxExtent){cells=grown;Views++;ShowCubes();Summarise();Changed?.Invoke();}
                DevLog.Write($"Reality select view added={added} cells={cells.Count} views={Views}");
            }
            catch(OperationCanceledException){}
            catch(Exception error){DevLog.Write("Reality select view failed: "+error.Message);}
            finally{growing=false;}
        }

        /// <summary>Ends the optional walking and builds the region; the type buttons follow.</summary>
        public void Confirm()
        {
            if(!RealityMode||cells==null||Current!=State.Review)return;
            var faces=DepthSelection.Faces(cells);var toTwin=app.Root.WorldToTwinMatrix;
            var points=faces.Select(p=>toTwin.MultiplyPoint3x4(p)).ToArray();var triangles=Enumerable.Range(0,points.Length).ToArray();
            var region=RegionBuilder.Build(points,triangles).ToRegion("depth");region.kind="reality";
            region.cells_twin=cells.Select(c=>TwinRoot.Array(app.Root.WorldToTwin(DepthSelection.Centre(c)))).ToArray();
            region.cell_m=DepthSelection.Voxel;region.views=Views;
            var extent=DepthSelection.Extent(cells).size;region.extent_m=new[]{extent.x,extent.z,extent.y};
            pendingRegion=region;anchorPoint=tapPoint;anchorNormal=tapNormal;Confirmed=true;app.Depth.End();Changed?.Invoke();
        }

        void Summarise(){Size=DepthSelection.Extent(cells).size;LastSummary=FormattableString.Invariant($"{Size.x:F1} × {Size.z:F1} × {Size.y:F1} m");}

        void ShowCubes()
        {
            if(!cubes){cubes=new GameObject("Reality selection cells").AddComponent<RegionPatch>();}
            cubes.gameObject.SetActive(true);BuildCells(cubes,cells,SelectionVolume.PendingTint,.45f);
        }
        /// <summary>The cells' outer faces as one patch in world space.</summary>
        public static void BuildCells(RegionPatch patch,HashSet<Vector3Int> set,Color tint,float alpha)
        {
            var faces=DepthSelection.Faces(set).ToArray();var all=Enumerable.Range(0,faces.Length/3).ToArray();var indices=Enumerable.Range(0,faces.Length).ToArray();
            patch.Build(faces,indices,all,null,patch.transform.worldToLocalMatrix,AppBootstrap.Instance.Tokens.DiffPatchMaterial,AnnotationType.Note,alpha,50000,tint);
        }
        void ClearReality(){cells=null;walls=null;Confirmed=false;Views=0;growing=false;if(cubes)Destroy(cubes.gameObject);cubes=null;}
    }
}
