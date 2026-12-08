using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;

namespace TwinInspector
{
    /// <summary>03 Annotate → Select object. Pinch an object once: when the twin carries offline object labels (TwinObjects,
    /// SAM 2.1 on the workstation) and the pinched triangle has one, that whole object is selected at once. Otherwise
    /// MobileSAM segments it in a twin render taken from the eye towards that point and the hit triangles grow into the
    /// whole connected twin object (ObjectSelection.Grow). The object lights up continuously through the twin shader (SelectionVolume), and the chosen type (Remove, Keep, Note, Missing,
    /// New, Changed) is stored as an annotation with that region. In Reality mode with headset depth it works on the real
    /// scene instead, independent of the twin (ObjectSelector.Reality.cs). A loop selection was tried and removed (Nov 30):
    /// drawing in the air was imprecise and easy to trigger by accident.</summary>
    [DefaultExecutionOrder(100)] // after InputRouter has routed this frame's pinch
    public sealed partial class ObjectSelector : MonoBehaviour
    {
        public enum State { Idle, Waiting, Processing, Review }
        AppBootstrap app;SamModels models;SamRunner runner;CancellationTokenSource operation;readonly TwinObjects offline=new TwinObjects();
        Collider tapCollider;int tapTriangle;bool offlineLabelled;
        Vector3 eye;Quaternion eyeRotation;Vector3 tapPoint,tapNormal;
        Vector3 anchorPoint,anchorNormal;AnnotationRegion pendingRegion;
        public State Current {get;private set;}
        /// <summary>Review of a pinch that found no object: the action marks that point (what Mark a surface used to do).</summary>
        public bool PointOnly {get;private set;}
        /// <summary>Point review after the offline labels had no object at the pinch: live recognition (MobileSAM on a twin
        /// render, about 1.5 s) is offered instead of run, since a pinch there is often meant for a point.</summary>
        public bool CanRecognizeLive {get;private set;}
        public bool SamAvailable {get;private set;}
        public string LastSummary {get;private set;}
        public Vector3 Size {get;private set;}
        public event Action Changed;

        public async void Initialize(AppBootstrap application)
        {
            app=application;
            if(!app.Config.ObjectPickEnabled)return;
            try{models=await SamModels.VerifyAsync(TwinPaths.ModelsRoot(app.Config));if(this)SamAvailable=true;}
            catch(Exception error){DevLog.Write("Select object without SAM: "+error.Message);}
        }

        /// <summary>Start waiting for a pinch on an object. The panel stays open (it sits beside the view) so Cancel is at hand.</summary>
        // The state changes before the volume refresh: in Review, ShowSelected keeps the pending result, so Redraw left the
        // previous object lit until the next pinch.
        public void Begin(){if(Current==State.Processing)return;pendingRegion=null;CanRecognizeLive=false;ClearReality();app.Placer.Active=false;Set(State.Waiting);app.Volume?.ShowSelected();if(SamAvailable&&RealityAvailable)_=WarmUp();}
        /// <summary>Loads the SAM workers a frame after Select opens, so their one-time stall comes before pointing, not on the first pinch.</summary>
        async System.Threading.Tasks.Task WarmUp()
        {
            try{await Awaitable.NextFrameAsync(destroyCancellationToken);runner??=new SamRunner(models,TwinPaths.ModelsRoot(app.Config));runner.Load();}
            catch(OperationCanceledException){}
            catch(Exception error){DevLog.Write("SAM warm-up: "+error.Message);}
        }
        public void Cancel(){operation?.Cancel();pendingRegion=null;CanRecognizeLive=false;ClearReality();Set(State.Idle);app.Volume?.ShowSelected();}

        void LateUpdate()
        {
            if(!app||!app.Ready||!app.Input)return;
            if(Current==State.Processing&&RealityMode)worstFrame=Mathf.Max(worstFrame,Time.unscaledDeltaTime);
            UpdatePointer();
            if(Current==State.Review&&RealityMode){RealityLateUpdate();return;}
            if(Current!=State.Waiting)return;
            var input=app.Input;
            if(!input.Pressed||input.OverUI)return;
            if(RealityAvailable){if(input.ConsumePress())PinchReality();return;}
            if(!input.HasBuildingHit){if(input.ConsumePress())Notify("toast.pointAtAVisibleTwinSurface");return;}
            if(!input.ConsumePress())return;
            eye=app.Viewer.transform.position;eyeRotation=app.Viewer.transform.rotation;tapPoint=input.BuildingHit.point;
            tapCollider=input.BuildingHit.collider;tapTriangle=input.BuildingHit.triangleIndex;
            tapNormal=Vector3.Dot(input.BuildingHit.normal,eye-tapPoint)<0?-input.BuildingHit.normal:input.BuildingHit.normal;
            _=Process();
        }

        /// <summary>Runs live recognition for the pinch whose offline lookup found no object.</summary>
        public void RecognizeLive(){if(Current!=State.Review||!CanRecognizeLive)return;CanRecognizeLive=false;_=Process(true);}

        async Task Process(bool live=false)
        {
            RealityMode=false;Set(State.Processing);operation=new CancellationTokenSource();operation.CancelAfter(TimeSpan.FromSeconds(45));var token=operation.Token;
            var clock=Stopwatch.StartNew();string outcome="failed";double samMs=0;int seeds=0,count=0;string source="sam-tap";
            try
            {
                if(!live)
                {
                    var known=await Offline(token);
                    if(known!=null)
                    {
                        source="sam-offline";count=known.Value.result.Count;anchorPoint=tapPoint;anchorNormal=tapNormal;
                        await Show(known.Value.request,known.Value.result,source,token);
                        outcome="selected";return;
                    }
                    // A labelled twin whose labels miss this spot: with MobileSAM, run it now in the same pinch (as on a twin
                    // without labels); without it, offer the point and Detect live as two steps.
                    if(offlineLabelled&&!SamAvailable){source="sam-offline";outcome="point";ReviewPoint();CanRecognizeLive=true;Changed?.Invoke();return;}
                }
                using var capture=new TwinCapture(eye,Quaternion.LookRotation(tapPoint-eye,Vector3.up),app.Viewer.fieldOfView);
                var worldToClip=capture.WorldToClip;
                ObjectSelection.Project(worldToClip,tapPoint,out var prompt,out _);
                var window=new Rect(prompt.x-160,prompt.y-160,320,320); // without SAM: about a third of the view around the pinch
                float[] mask=null;
                if(SamAvailable)
                {
                    var pixels=await capture.ReadAsync(token,()=>app.Style.SetCaptureVisible(true),()=>app.Style.SetCaptureVisible(false));var sam=Stopwatch.StartNew();
                    runner??=new SamRunner(models,TwinPaths.ModelsRoot(app.Config));
                    mask=await runner.RunAsync(pixels,prompt,app.Config.ObjectPickFramesBudgetMs,token);
                    samMs=sam.Elapsed.TotalMilliseconds;
                    window=ObjectSelection.Grow(MaskBounds(mask),.08f,1024);
                }
                var request=await Seeds(capture,worldToClip,mask,window,token);seeds=request.Tiles.Sum(t=>t.Seeds.Count);
                if(seeds<6){outcome="point";ReviewPoint();return;}
                var result=await Task.Run(()=>ObjectSelection.Grow(request),token);token.ThrowIfCancellationRequested();count=result.Count;
                if(result.Count<4){outcome="point";ReviewPoint();return;}
                await Show(request,result,source,token);
                outcome="selected";
            }
            // A worker interrupted mid-schedule is not reused (as in ObjectPicker).
            catch(OperationCanceledException){outcome="cancelled";runner?.Dispose();runner=null;}
            catch(Exception error){DevLog.Write("Select object failed: "+error);Notify("toast.noObjectFound");runner?.Dispose();runner=null;}
            finally
            {
                DevLog.Write(FormattableString.Invariant($"Select object result={outcome} source={source} sam={SamAvailable} mask={runner?.LastChoice} scores={(runner?.LastScores==null?"":string.Join("/",runner.LastScores.Select(s=>s.ToString("F2",System.Globalization.CultureInfo.InvariantCulture))))} sam_ms={samMs:F0} total_ms={clock.Elapsed.TotalMilliseconds:F0} seeds={seeds} triangles={count} size={Size.x:F2}x{Size.z:F2}x{Size.y:F2}"));
                operation?.Dispose();operation=null;
                if(Current==State.Processing)Set(State.Waiting);
            }
        }

        async Task Show(ObjectSelection.Request request,ObjectSelection.Result result,string source,CancellationToken token)
        {
            pendingRegion=await Region(request,result,source,token);
            var world=new List<Vector3>(result.Count*3);
            foreach(var tile in request.Tiles)if(result.Triangles.TryGetValue(tile.Id,out var ids))foreach(int t in ids)for(int j=0;j<3;j++)world.Add(tile.Vertices[tile.Triangles[t*3+j]]);
            await app.Volume.ShowAsync(world,token);
            Size=result.WorldBounds.size;LastSummary=FormattableString.Invariant($"{Size.x:F1} × {Size.z:F1} × {Size.y:F1} m");
            PointOnly=false;Set(State.Review);
        }

        /// <summary>The pinched object from the twin's offline labels: every loaded LOD2 triangle with the pinched triangle's
        /// object id. Null when the twin has no labels or the pinched triangle has none (floor, wall, or an object SAM 2.1 did
        /// not find); MobileSAM then runs as before. Tiles whose collision is not loaded (far away) cannot contribute.</summary>
        async Task<(ObjectSelection.Request request,ObjectSelection.Result result)?> Offline(CancellationToken token)
        {
            offlineLabelled=false;
            if(!tapCollider||tapTriangle<0)return null;
            TileHandle pinched=null;
            foreach(var tile in app.Loader.Tiles)if(tile.Collision&&tapCollider.transform.IsChildOf(tile.Collision.transform)){pinched=tile;break;}
            if(pinched==null)return null;
            var labels=await offline.LabelsAsync(app.Loader.DataRoot,pinched.Data,token);token.ThrowIfCancellationRequested();
            if(labels==null||tapTriangle>=labels.Length)return null;
            offlineLabelled=true;
            if(labels[tapTriangle]<0)return null;
            int id=labels[tapTriangle];
            var request=new ObjectSelection.Request();var result=new ObjectSelection.Result();bool first=true;
            foreach(var tile in app.Loader.Tiles.ToArray())
            {
                if(!tile.Collision)continue;
                var own=await offline.LabelsAsync(app.Loader.DataRoot,tile.Data,token);token.ThrowIfCancellationRequested();
                if(own==null||!tile.Collision)continue;
                var picked=new List<int>();for(int t=0;t<own.Length;t++)if(own[t]==id)picked.Add(t);
                if(picked.Count==0||!TryTileMesh(tile.Data.id,out var world,out var triangles)||triangles.Length!=own.Length*3)continue;
                request.Tiles.Add(new ObjectSelection.Tile{Id=tile.Data.id,Vertices=world,Triangles=triangles});
                result.Triangles[tile.Data.id]=picked.ToArray();result.Count+=picked.Count;
                foreach(int t in picked)for(int j=0;j<3;j++){var p=world[triangles[t*3+j]];if(first){result.WorldBounds=new Bounds(p,Vector3.zero);first=false;}else result.WorldBounds.Encapsulate(p);}
            }
            DevLog.Write($"Select object offline object={id} tiles={request.Tiles.Count} triangles={result.Count}");
            return result.Count<4?null:(request,result);
        }

        /// <summary>Rays through the mask (and loop) from the capture eye; the hit triangles seed the growth, their depths
        /// set the depth window, and the tiles they touch (plus neighbours in view) supply the geometry.</summary>
        async Task<ObjectSelection.Request> Seeds(TwinCapture capture,Matrix4x4 worldToClip,float[] mask,Rect window,CancellationToken token)
        {
            var samples=new List<Vector2>(4096);
            for(int y=0;y<64;y++)for(int x=0;x<64;x++)
            {
                var p=new Vector2(Mathf.Lerp(window.xMin,window.xMax,(x+.5f)/64),Mathf.Lerp(window.yMin,window.yMax,(y+.5f)/64));
                if(mask!=null&&PickGeometry.Bilinear(mask,256,256,p.x/4-.5f,p.y/4-.5f)<=0)continue;
                samples.Add(p);
            }
            var colliders=new Dictionary<Collider,TileHandle>();
            foreach(var tile in app.Loader.Tiles)if(tile.Collision)foreach(var c in tile.Collision.GetComponentsInChildren<MeshCollider>())colliders[c]=tile;
            var seeds=new Dictionary<TileHandle,HashSet<int>>();var depths=new List<float>();var seedPoints=new List<Vector3>();
            var commands=new NativeArray<RaycastCommand>(Mathf.Max(1,samples.Count),Allocator.Persistent);var hits=new NativeArray<RaycastHit>(Mathf.Max(1,samples.Count),Allocator.Persistent);JobHandle handle=default;
            try
            {
                for(int i=0;i<samples.Count;i++){var ray=capture.Camera.ViewportPointToRay(new Vector3(samples[i].x/1024,1-samples[i].y/1024,0));commands[i]=new RaycastCommand(ray.origin,ray.direction,new QueryParameters(1<<8,false,QueryTriggerInteraction.Ignore,true),80);}
                handle=RaycastCommand.ScheduleBatch(commands.GetSubArray(0,samples.Count),hits.GetSubArray(0,samples.Count),32,1);JobHandle.ScheduleBatchedJobs();
                do{await Awaitable.NextFrameAsync();}while(!handle.IsCompleted);handle.Complete();token.ThrowIfCancellationRequested();
                float best=float.MaxValue;
                for(int i=0;i<samples.Count;i++)
                {
                    var hit=hits[i];if(!hit.collider||hit.triangleIndex<0||!colliders.TryGetValue(hit.collider,out var tile))continue;
                    if(!seeds.TryGetValue(tile,out var set)){set=new HashSet<int>();seeds[tile]=set;}set.Add(hit.triangleIndex);
                    depths.Add(Vector3.Dot(hit.point-eye,capture.Camera.transform.forward));seedPoints.Add(hit.point);
                    float centre=(samples[i]-window.center).sqrMagnitude;
                    if(centre<best){best=centre;anchorPoint=hit.point;anchorNormal=Vector3.Dot(hit.normal,eye-hit.point)<0?-hit.normal:hit.normal;}
                }
            }
            finally{handle.Complete();commands.Dispose();hits.Dispose();}
            var request=new ObjectSelection.Request{WorldToClip=worldToClip,Mask=mask,Window=window};
            if(depths.Count==0)return request;
            depths.Sort();float near=depths[0],far=depths[(int)(depths.Count*.9f)];
            // The back of the object lies behind its visible front by up to about its width.
            float width=window.width/1024*2*Mathf.Tan(capture.Camera.fieldOfView*.5f*Mathf.Deg2Rad)*depths[depths.Count/2];
            request.Near=Mathf.Max(.05f,near-.15f);request.Far=far+Mathf.Clamp(width,.3f,1.5f);
            request.FloorY=FloorUnder(seedPoints);
            var planes=GeometryUtility.CalculateFrustumPlanes(capture.Camera);
            foreach(var tile in app.Loader.Tiles)
            {
                if(!tile.Collision)continue;var filter=tile.Collision.GetComponentInChildren<MeshFilter>();if(!filter||!filter.sharedMesh||!filter.sharedMesh.isReadable)continue;
                var renderer=tile.Collision.GetComponentInChildren<Collider>();if(!seeds.ContainsKey(tile)&&(!renderer||!GeometryUtility.TestPlanesAABB(planes,renderer.bounds)))continue;
                var local=filter.sharedMesh.vertices;var matrix=filter.transform.localToWorldMatrix;var world=new Vector3[local.Length];for(int i=0;i<local.Length;i++)world[i]=matrix.MultiplyPoint3x4(local[i]);
                request.Tiles.Add(new ObjectSelection.Tile{Id=tile.Data.id,Vertices=world,Triangles=filter.sharedMesh.triangles,Seeds=seeds.TryGetValue(tile,out var s)?s:new HashSet<int>()});
            }
            return request;
        }

        /// <summary>The twin floor under the object: straight down from up to 24 of SAM's hits, the lowest upward surface
        /// within 3 m, lower quartile over the hits. The space's nominal datum was a few centimetres off in places, so floor
        /// triangles next to the object were not recognised and joined the selection (device test, Dec 1).</summary>
        float FloorUnder(List<Vector3> points)
        {
            var floor=app.Root.WorldToTwin(anchorPoint);floor.z=app.Style.DatumZ;float datum=app.Root.TwinToWorld(floor).y;
            var lows=new List<float>();bool backfaces=Physics.queriesHitBackfaces;Physics.queriesHitBackfaces=true;
            try
            {
                int step=Mathf.Max(1,points.Count/24);
                for(int i=0;i<points.Count;i+=step)
                {
                    float low=float.MaxValue;
                    foreach(var h in Physics.RaycastAll(points[i]+Vector3.up*.01f,Vector3.down,3,1<<8,QueryTriggerInteraction.Ignore))
                        if(Mathf.Abs(h.normal.y)>.85f)low=Mathf.Min(low,h.point.y);
                    if(low<float.MaxValue)lows.Add(low);
                }
            }
            finally{Physics.queriesHitBackfaces=backfaces;}
            if(lows.Count==0)return datum;
            lows.Sort();return lows[lows.Count/4];
        }
        async Task<AnnotationRegion> Region(ObjectSelection.Request request,ObjectSelection.Result result,string source,CancellationToken token)
        {
            var toTwin=app.Root.WorldToTwinMatrix;var points=new List<Vector3>();var triangles=new List<int>();
            foreach(var tile in request.Tiles)
            {
                if(!result.Triangles.TryGetValue(tile.Id,out var ids))continue;
                foreach(int t in ids)for(int j=0;j<3;j++){triangles.Add(points.Count);points.Add(tile.Vertices[tile.Triangles[t*3+j]]);}
            }
            var built=await Task.Run(()=>{var twin=points.Select(p=>toTwin.MultiplyPoint3x4(p)).ToArray();return RegionBuilder.Build(twin,triangles.ToArray());},token);
            var region=built.ToRegion(source);region.kind="object";
            var bounds=result.WorldBounds;var lo=app.Root.WorldToTwin(bounds.min);var hi=app.Root.WorldToTwin(bounds.max);
            region.extent_m=TwinRoot.Array(new Vector3(Mathf.Abs(hi.x-lo.x),Mathf.Abs(hi.y-lo.y),Mathf.Abs(hi.z-lo.z)));
            var refs=result.Triangles.Select(pair=>new AnnotationRegion.TriangleReference{tile=pair.Key,lod=2,indices=pair.Value}).ToArray();
            region.triangles=refs[0];region.additional_triangles=refs.Skip(1).ToArray();
            return region;
        }

        /// <summary>Nothing to select there (open floor, a wall, or something that is not in the twin): offer to mark the point.</summary>
        void ReviewPoint()
        {
            pendingRegion=null;PointOnly=true;CanRecognizeLive=false;anchorPoint=tapPoint;anchorNormal=tapNormal;Size=Vector3.zero;LastSummary="";
            app.Volume?.Hide();Set(State.Review);
        }
        /// <summary>Stores the selection as an annotation of this type, at the object's visible point nearest the prompt
        /// (or at the pinched point when no object was found).</summary>
        public void Commit(AnnotationType type)
        {
            if(Current!=State.Review||(pendingRegion==null&&!PointOnly))return;
            var item=app.Annotations.Add(app.Root.WorldToTwin(anchorPoint),app.Root.NormalToTwin(anchorNormal),app.Root.WorldToTwin(eye),app.Root.RotationToTwin(eyeRotation),type,pendingRegion);
            DevLog.Write($"Select object stored {item.id} type={item.type} triangles={(pendingRegion?.triangles==null?0:pendingRegion.triangles.indices.Length+(pendingRegion.additional_triangles?.Sum(r=>r.indices.Length)??0))} cells={pendingRegion?.cells_twin?.Length??0} views={pendingRegion?.views??0}");
            pendingRegion=null;app.Feedback?.Confirm(true);
            app.UI.Notify(L.Format("toast.objectMarked0",AnnotationTypes.Prefix(type)));
            Begin(); // ready for the next object
        }

        /// <summary>World-space LOD2 collision geometry of a loaded tile (the mesh that region triangle indices address).</summary>
        public static bool TryTileMesh(string tileId,out Vector3[] world,out int[] triangles)
        {
            world=null;triangles=null;var app=AppBootstrap.Instance;if(!app||!app.Loader)return false;
            foreach(var tile in app.Loader.Tiles)
            {
                if(tile.Data.id!=tileId||!tile.Collision)continue;
                var filter=tile.Collision.GetComponentInChildren<MeshFilter>();if(!filter||!filter.sharedMesh||!filter.sharedMesh.isReadable)return false;
                var local=filter.sharedMesh.vertices;var matrix=filter.transform.localToWorldMatrix;world=new Vector3[local.Length];
                for(int i=0;i<local.Length;i++)world[i]=matrix.MultiplyPoint3x4(local[i]);
                triangles=filter.sharedMesh.triangles;return true;
            }
            return false;
        }
        static Rect MaskBounds(float[] mask)
        {
            int x0=256,y0=256,x1=-1,y1=-1;
            for(int y=0;y<256;y++)for(int x=0;x<256;x++)if(mask[y*256+x]>0){x0=Math.Min(x0,x);y0=Math.Min(y0,y);x1=Math.Max(x1,x);y1=Math.Max(y1,y);}
            return x1<0?Rect.MinMaxRect(0,0,1024,1024):Rect.MinMaxRect(x0*4,y0*4,(x1+1)*4,(y1+1)*4);
        }
        void Notify(string key){if(app&&app.UI)app.UI.Notify(L.Get(key));}
        // The camera runs only from a pinch until the selection ends: kept open while pointing, the ray stopped following the
        // hand (device test Dec 2) and the camera-in-use dot stayed on.
        void Set(State state){Current=state;if(state==State.Idle||state==State.Waiting)StopFeed();Changed?.Invoke();}
        void OnDestroy()
        {
            operation?.Cancel();ClearReality();DestroyPointer();
            if(Current!=State.Processing){runner?.Dispose();runner=null;}else _=DisposeWhenIdle();
        }
        async Task DisposeWhenIdle(){while(Current==State.Processing)await Task.Yield();runner?.Dispose();runner=null;}
    }
}
