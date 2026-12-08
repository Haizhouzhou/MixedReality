using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

namespace TwinInspector
{
    /// <summary>Reality-mode Select object on the headset's scene mesh, independent of the twin.
    ///
    /// Device test (Dec 1): the earlier depth-image version placed its points 37 cm off (median against the scene mesh), its
    /// dot was XRI's hit rather than the ray it selected with, and a failed pinch left a hidden review page that swallowed
    /// every later pinch. Now: (1) while waiting, the hand ray is cast against the scene mesh every frame and its hit is drawn
    /// as a dot with a line from the hand: exactly the point a pinch will use; (2) a pinch samples the scene mesh around that
    /// point, removes floor and walls, takes the 3 cm cells connected to it and fits an upright limit box (Area + / −);
    /// (3) until Confirm, the selection is recomputed inside the box once a second, so it fills in as the headset meshes
    /// more of the object while you look and walk around; (4) a failed pinch says why and keeps waiting.</summary>
    public sealed partial class ObjectSelector
    {
        public bool RealityMode {get;private set;}
        public bool Confirmed {get;private set;}
        public int Views {get;private set;}
        public DepthSelection.Box LimitBox {get;private set;}
        /// <summary>The scene-mesh point the hand ray meets right now (Reality mode, waiting), if any.</summary>
        public bool PointerValid {get;private set;}
        public Vector3 PointerPoint {get;private set;}
        Ray aim;HashSet<Vector3Int> cells;float floorY;List<Plane> walls;List<Vector3> seedsForCells;
        float nextRefresh;bool refreshing;
        // SAM on a render of the scene mesh (when the models are present): the object's own outline instead of a box.
        Material sceneShade;readonly List<(MeshRenderer renderer,Material material,bool enabled)> swapped=new List<(MeshRenderer,Material,bool)>();
        Vector3 captureHead,lastHead;Quaternion captureRotation;float stillSince;
        // Each extra view runs the SAM encoder (about 1.2 s of GPU) and stalled the passthrough when views came every
        // 2 s (device test Dec 1, worst frames 500 ms): at most one per 3 s, only after a real move, and none once the
        // object stops growing.
        public const float NewViewMetres=.5f, NewViewDegrees=30, StillSeconds=.5f, StillSpeed=.15f, ViewSeconds=3;
        public const int MaxViews=8;
        float nextViewAt;int smallGains;
        RegionPatch cubes;LineRenderer boxLines,pointerLine;Transform pointerDot;Material pointerMaterial;
        const float SampleRadius=2.5f, RefreshSeconds=1f;const int MaxShownCells=3500;
        const int SceneMask=1<<9;

        bool RealityAvailable=>app.Style.Mode==ViewMode.Passthrough&&app.SceneSource!=null;
        /// <summary>Select draws its own ray and dot (Reality mode on the scene mesh, Twin and Overlay on the twin), so SwissReticle stays off.</summary>
        public bool DrawsPointer=>app&&app.Style&&(RealityAvailable||app.Style.Mode!=ViewMode.Passthrough);

        /// <summary>The line CenterHint shows in the middle of the view (a string key), or null. Waiting: the room or the spot
        /// under the ray is still being scanned (no scene mesh there yet; Dec 2: "nothing to select here" read as final).
        /// Processing: hold still for the camera, then working. Selected: "selected, hold still" for a moment, and again while
        /// a further view is added.</summary>
        public string HintKey
        {
            get
            {
                if(!app||!app.Ready||!app.Input||!RealityAvailable)return null;
                if(Current==State.Waiting)
                {
                    if(app.SceneSource.Chunks.Count==0)return "hint.noScan";
                    return app.Input.Valid&&!app.Input.OverUI&&!PointerValid?"hint.nothingHere":null;
                }
                if(Current==State.Processing&&RealityMode)return hint??"hint.working";
                if(Current==State.Review&&RealityMode&&!Confirmed)
                {
                    if(addingView)return "hint.addingView";
                    if(Time.unscaledTime-selectedAt<SelectedHintSeconds)return "hint.selected";
                }
                return null;
            }
        }
        string hint;bool addingView;float selectedAt=-10;
        public const float SelectedHintSeconds=1.5f;

        /// <summary>Every frame while waiting: the hand ray drawn as line and dot. Reality mode casts it against the scene mesh;
        /// Twin mode uses the twin hit the pinch will use (InputRouter.BuildingHit). Twin mode had only the small reticle dot,
        /// which was hard to find on far or thin objects and gave no clue when it went missing (device test Dec 3).</summary>
        void UpdatePointer()
        {
            // Also while a pinch is being processed: the ray and dot keep following the hand (a pinch then does nothing), so the
            // seconds SAM takes no longer look like a frozen pointer (Dec 3).
            bool reality=RealityAvailable, twin=!reality&&app.Style.Mode!=ViewMode.Passthrough;
            bool selecting=reality?Current==State.Waiting||Current==State.Processing&&RealityMode:twin&&(Current==State.Waiting||Current==State.Processing&&!RealityMode);
            bool active=selecting&&app.Input.Valid&&!app.Input.OverUI;
            PointerValid=false;
            if(active&&reality&&Physics.Raycast(app.Input.Aim,out var hit,8,SceneMask,QueryTriggerInteraction.Ignore)){PointerValid=true;PointerPoint=hit.point;}
            if(active&&twin&&app.Input.HasBuildingHit){PointerValid=true;PointerPoint=app.Input.BuildingHit.point;}
            EnsurePointerVisuals();
            pointerLine.enabled=false;pointerDot.gameObject.SetActive(active&&PointerValid); // the hand line (InputRouter) draws the ray itself
            if(twin&&selecting)LogTwinPointer(active);
            if(!active)return;
            var start=app.Input.Aim.origin;var end=PointerValid?PointerPoint:app.Input.Aim.GetPoint(1.5f);
            LogPointer(); // both modes: where the ray starts and points against the palm (Twin mode added Dec 3)
            pointerLine.SetPosition(0,start);pointerLine.SetPosition(1,end);
            if(PointerValid)
            {
                // 1.2 degrees across: visible at 3 m, small up close.
                float size=AngularPresentation.Diameter(Vector3.Distance(app.Viewer.transform.position,PointerPoint),1.2f,.012f);
                // On the twin the dot would sit half inside the surface it hit: pull it back along the ray by its radius.
                pointerDot.position=reality?PointerPoint:PointerPoint-app.Input.Aim.direction*size*.5f;pointerDot.localScale=Vector3.one*size;
            }
        }

        /// <summary>Twin-mode Select: once a second while the ray or dot is missing, why (device test Dec 3: the dot was gone).</summary>
        float nextTwinPointerLog;
        void LogTwinPointer(bool active)
        {
            if(active&&PointerValid||Time.unscaledTime<nextTwinPointerLog)return;nextTwinPointerLog=Time.unscaledTime+1;
            DevLog.Write($"Twin select pointer: ray={active} dot={PointerValid} valid={app.Input.Valid} overUI={app.Input.OverUI} twinHit={app.Input.HasBuildingHit} owner={app.Input.OwnerSide}");
        }

        // Diagnostics for "the ray does not follow the hand" (device test Dec 2): once a second while pointing, where the ray
        // starts and points against where the owning hand's palm is. A ray whose start stays put while the palm moves means the
        // system's aim pose froze; a ray that follows the palm but points elsewhere means the aim direction is the problem.
        float nextPointerLog;Vector3 lastPalmLogged,lastAimLogged,lastRawLogged;
        void LogPointer()
        {
            if(Time.unscaledTime<nextPointerLog)return;nextPointerLog=Time.unscaledTime+1;
            var head=app.Viewer.transform;var aim=app.Input.Aim;string side=app.Input.OwnerSide;
            string palm="none",body="-";
            if(side!="none"&&app.Input.TryPalm(side=="left",out var pose))
            {
                palm=FormattableString.Invariant($"{Vector3.Distance(pose.position,aim.origin):F2}m from aim, moved {Vector3.Distance(pose.position,lastPalmLogged):F2}m");
                lastPalmLogged=pose.position;
                // A ray from an estimated shoulder through the palm, for comparison only: a system aim pose that points far
                // from it (Dec 3: 50-110° to the side while the hand was in front) is the system's, not the filter's.
                var flat=Vector3.ProjectOnPlane(head.forward,Vector3.up).normalized;if(flat.sqrMagnitude<.5f)flat=Vector3.forward;
                var shoulder=head.position-Vector3.up*.25f+Vector3.Cross(Vector3.up,flat)*(side=="left"?-.18f:.18f);
                body=FormattableString.Invariant($"{Vector3.Angle(aim.direction,pose.position-shoulder):F0}");
            }
            string raw="-";
            if(app.Input.TryRawAim(out var source))
            {
                var rd=head.InverseTransformDirection(source.direction);
                raw=FormattableString.Invariant($"({rd.x:F2},{rd.y:F2},{rd.z:F2}) filter_off={Vector3.Angle(source.direction,aim.direction):F0}° raw_moved={Vector3.Distance(source.origin,lastRawLogged):F2}m");
                lastRawLogged=source.origin;
            }
            var local=head.InverseTransformPoint(aim.origin);var dir=head.InverseTransformDirection(aim.direction);
            DevLog.Write(FormattableString.Invariant($"{(RealityAvailable?"Reality":"Twin")} pointer owner={side} state={Current} aim_local=({local.x:F2},{local.y:F2},{local.z:F2}) dir_local=({dir.x:F2},{dir.y:F2},{dir.z:F2}) raw_dir_local={raw} off_shoulder_palm={body}° aim_moved={Vector3.Distance(aim.origin,lastAimLogged):F2}m palm={palm} hit={PointerValid} dist={(PointerValid?Vector3.Distance(aim.origin,PointerPoint):0):F2}"));
            lastAimLogged=aim.origin;
        }

        void EnsurePointerVisuals()
        {
            if(pointerLine)return;
            pointerMaterial=new Material(app.Tokens.InkMaterial);pointerMaterial.SetColor("_BaseColor",SelectionVolume.PendingTint);
            pointerLine=new GameObject("Select pointer ray").AddComponent<LineRenderer>();pointerLine.useWorldSpace=true;pointerLine.positionCount=2;
            pointerLine.startWidth=.002f;pointerLine.endWidth=.004f;pointerLine.sharedMaterial=pointerMaterial;
            pointerLine.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;pointerLine.receiveShadows=false;
            var dot=GameObject.CreatePrimitive(PrimitiveType.Sphere);dot.name="Select pointer dot";Destroy(dot.GetComponent<Collider>());
            dot.GetComponent<MeshRenderer>().sharedMaterial=pointerMaterial;dot.GetComponent<MeshRenderer>().shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
            pointerDot=dot.transform;
        }

        /// <summary>A pinch in Reality mode while waiting.</summary>
        void PinchReality()
        {
            if(!PointerValid){Notify(app.SceneSource.Chunks.Count==0?"toast.realityNoScan":"toast.realityPointAtMesh");return;}
            eye=app.Viewer.transform.position;eyeRotation=app.Viewer.transform.rotation;aim=app.Input.Aim;
            app.Feedback?.Confirm(true);_=ProcessReality(PointerPoint);
        }

        List<(Vector3[] vertices,int[] triangles)> MeshesNear(Vector3 centre,float radius)
        {
            var list=new List<(Vector3[],int[])>();
            foreach(var chunk in app.SceneSource.Chunks)
            {
                var g=chunk.Snapshot;if(g==null)continue;
                var b=chunk.Bounds;b.Expand(radius*2);if(!b.Contains(centre))continue;
                list.Add((g.Vertices,g.Triangles));
            }
            return list;
        }

        async Task ProcessReality(Vector3 tap)
        {
            RealityMode=true;Confirmed=false;PointOnly=false;Views=0;LimitBox=null;walls=null;cells=null;Set(State.Processing);
            tapPoint=tap;tapNormal=-aim.direction;
            var clock=System.Diagnostics.Stopwatch.StartNew();string outcome="failed",source="";int pointCount=0;double viewMs=0,samMs=0;worstFrame=0;
            try
            {
                if(SamAvailable)
                {
                    StartFeed();
                    using var view=await ViewFor(tap,true,destroyCancellationToken);source=view.Source;viewMs=clock.Elapsed.TotalMilliseconds;
                    var segment=await SamSegment(view,tap,null,null,destroyCancellationToken);samMs=clock.Elapsed.TotalMilliseconds-viewMs;
                    pointCount=segment.points;floorY=segment.floor;walls=segment.walls;cells=segment.cells;LimitBox=null;
                    if(cells.Count<4){outcome="no object (sam "+source+")";Notify("toast.realityNoObject");return;}
                    Views=1;captureHead=app.Viewer.transform.position;captureRotation=app.Viewer.transform.rotation;nextViewAt=Time.unscaledTime+ViewSeconds;smallGains=0;
                    ShowCubes();Summarise();outcome="selected (sam "+source+")";selectedAt=Time.unscaledTime;Set(State.Review);return;
                }
                var meshes=MeshesNear(tap,SampleRadius);var viewer=eye;
                var result=await Task.Run(()=>
                {
                    var points=DepthSelection.SampleMesh(meshes,tap,SampleRadius);
                    float floor=DepthSelection.FloorHeight(points,tap);
                    var w=DepthSelection.Walls(points.Where(p=>(p-tap).sqrMagnitude<9).ToList(),floor);
                    var found=DepthSelection.Object(points,tap,floor,w);
                    DepthSelection.Box box=null;bool fallback=false;
                    if(found.Count>=4)
                    {
                        box=DepthSelection.FitBox(found.Select(DepthSelection.Centre).ToList(),floor,.08f,viewer);
                        if(Mathf.Max(box.Size.x,Mathf.Max(box.Size.y,box.Size.z))>DepthSelection.MaxExtent)box=null;
                    }
                    if(box==null)
                    {
                        // Connected to too much (a sofa against a shelf, a table touching the wall): start from a 1 m box on
                        // the floor around the point; Area + / − adjusts it.
                        float bottom=float.IsNegativeInfinity(floor)?tap.y-.5f:floor;float top=Mathf.Max(tap.y+.3f,bottom+.5f);
                        box=new DepthSelection.Box{Center=new Vector3(tap.x,(bottom+top)*.5f,tap.z),Yaw=0,Size=new Vector3(1,top-bottom,1)};fallback=true;
                    }
                    var inBox=DepthSelection.Cells(points.Where(p=>p.y>=floor+.03f&&!w.Any(pl=>Mathf.Abs(pl.GetDistanceToPoint(p))<.025f)).ToList(),box,new[]{tap});
                    return (points.Count,floor,w,box,inBox,fallback);
                });
                pointCount=result.Item1;floorY=result.floor;walls=result.w;LimitBox=result.box;cells=result.inBox;
                if(cells.Count<4){outcome="no object";Notify("toast.realityNoObject");return;}
                seedsForCells=cells.Select(DepthSelection.Centre).ToList();seedsForCells.Add(tap);
                if(result.fallback)Notify("toast.realityAdjustArea");
                Views=1;nextRefresh=Time.unscaledTime+RefreshSeconds;ShowCubes();Summarise();
                outcome=result.fallback?"selected (default box)":"selected";selectedAt=Time.unscaledTime;Set(State.Review);
            }
            catch(Exception error){DevLog.Write("Reality select failed: "+error);Notify("toast.realityNoObject");}
            finally
            {
                hint=null;
                DevLog.Write(FormattableString.Invariant($"Reality select result={outcome} mesh_points={pointCount} cells={cells?.Count??0} box={(LimitBox==null?"-":$"{LimitBox.Size.x:F2}x{LimitBox.Size.z:F2}x{LimitBox.Size.y:F2}")} floor={floorY:F2} walls={walls?.Count??0} chunks={app.SceneSource?.Chunks.Count??0} total_ms={clock.Elapsed.TotalMilliseconds:F0}"));
                if(runner!=null&&samMs>0)DevLog.Write(FormattableString.Invariant($"Reality select timing view_ms={viewMs:F0} sam_ms={samMs:F0} encoder_ms={runner.EncoderMs:F0} encoder_layers={runner.EncoderLayers} encoder_frames={runner.EncoderFrames} worst_frame_ms={worstFrame*1000:F0}"));
                if(Current==State.Processing)Set(State.Waiting);
            }
        }

        /// <summary>The longest frame while a pinch was processed, for the timing log line.</summary>
        float worstFrame;

        void RealityLateUpdate()
        {
            if(Confirmed||refreshing||cells==null)return;
            if(LimitBox==null)
            {
                // SAM mode: a new view once the head has moved and paused (the render then matches the tracked pose).
                var head=app.Viewer.transform;float dt=Mathf.Max(Time.unscaledDeltaTime,1e-4f);
                float speed=(head.position-lastHead).magnitude/dt;lastHead=head.position;
                if(speed>StillSpeed){stillSince=Time.unscaledTime;return;}
                if(Time.unscaledTime-stillSince<StillSeconds||Time.unscaledTime<nextViewAt||Views>=MaxViews||smallGains>=2)return;
                if(Vector3.Distance(head.position,captureHead)>NewViewMetres||Quaternion.Angle(head.rotation,captureRotation)>NewViewDegrees)_=AddSamView();
                return;
            }
            if(Time.unscaledTime<nextRefresh)return;
            nextRefresh=Time.unscaledTime+RefreshSeconds;_=Refresh();
        }

        /// <summary>Re-segments the same object from the current viewpoint (prompt: a box around its known cells) and adds
        /// the cells connected to it.</summary>
        async Task AddSamView()
        {
            refreshing=true;captureHead=app.Viewer.transform.position;captureRotation=app.Viewer.transform.rotation;nextViewAt=Time.unscaledTime+ViewSeconds;
            try
            {
                var known=cells.Select(DepthSelection.Centre).ToList();var centre=Vector3.zero;foreach(var p in known)centre+=p;centre/=known.Count;
                var eyeNow=app.Viewer.transform.position;
                // Prompt: a few known points the new view can see, spread out. (A box around the known cells kept SAM
                // inside the part found first, so a half-selected object never grew; device test Dec 1.)
                int stride=Mathf.Max(1,known.Count/500);
                var visible=known.Where((p,i)=>i%stride==0).Where(p=>{var d=p-eyeNow;return Physics.Raycast(eyeNow,d.normalized,out var h,d.magnitude+.1f,SceneMask,QueryTriggerInteraction.Ignore)&&h.distance>d.magnitude-.06f;}).ToList();
                if(visible.Count<3){DevLog.Write("Reality select sam view skipped: object not visible");return;}
                addingView=true; // from here the camera frame and SAM run: ask the wearer to hold still
                using var view=await ViewFor(centre,false,destroyCancellationToken);
                var segment=await SamSegment(view,centre,Spread(visible,5,centre),known,destroyCancellationToken);
                if(Confirmed||cells==null)return;
                // A mask that ran into the floor or a neighbour would multiply the object: such a view is dropped.
                var added=segment.cells.Where(c=>!cells.Contains(c)).ToList();
                if(added.Count>Mathf.Max(3*cells.Count,300)){DevLog.Write($"Reality select sam view rejected added={added.Count} cells={cells.Count}");return;}
                int before=cells.Count;cells.UnionWith(added);
                if(cells.Count-before<.03f*before)smallGains++;else smallGains=0;
                if(cells.Count>before){Views++;ShowCubes();Summarise();Changed?.Invoke();}
                DevLog.Write($"Reality select sam view added={cells.Count-before} cells={cells.Count} views={Views}");
            }
            catch(OperationCanceledException){}
            catch(Exception error){DevLog.Write("Reality select sam view failed: "+error.Message);}
            finally{refreshing=false;addingView=false;}
        }

        /// <summary>Up to `count` of the points, far apart (farthest-point order from the one nearest the centre).</summary>
        static List<Vector3> Spread(List<Vector3> points,int count,Vector3 centre)
        {
            var chosen=new List<Vector3>{points.OrderBy(p=>(p-centre).sqrMagnitude).First()};
            while(chosen.Count<count&&chosen.Count<points.Count)chosen.Add(points.OrderByDescending(p=>chosen.Min(c=>(p-c).sqrMagnitude)).First());
            return chosen;
        }

        /// <summary>One image for SAM: 1024² pixels (bottom-up rows), how world points land in it (1024 px, top-left origin,
        /// depth along the view axis) and the world ray through one of its pixels.</summary>
        sealed class SamView:IDisposable
        {
            public Color32[] Pixels;public DepthSelection.Projector Project;public Func<Vector2,Ray> RayAt;
            public Vector3 Eye,Forward;public float RadiansPerPixel;public string Source;public IDisposable Owner;
            public bool Sees(Vector3 world)=>Project(world,out var p,out _)&&p.x>=0&&p.y>=0&&p.x<1024&&p.y<1024;
            public void Dispose(){Owner?.Dispose();Owner=null;}
        }

        // The calibrated world-facing camera (tools/calibrate_camera.py → files/calibration/camera.json). With it, SAM sees
        // the room as it is now, colours and all, rather than the system's scene mesh, which can lag behind an object that
        // was moved and has no texture to separate touching things (user feedback, Dec 1).
        WebCamTexture feed;CameraModel cameraModel;bool cameraLoaded;float feedStarted;
        // A camera that was just opened needs a moment for its exposure to settle.
        public const float FeedSettleSeconds=.6f;
        public const float HoldStillSeconds=.35f, HoldStillTimeout=2f;
        public bool CameraReady=>cameraModel!=null&&feed&&feed.isPlaying;

        void StartFeed()
        {
            if(!cameraLoaded)
            {
                cameraLoaded=true;cameraModel=CameraModel.Load(CameraModel.DefaultPath);
                DevLog.Write(cameraModel==null?"Reality camera: no calibration, using the scene-mesh render":FormattableString.Invariant($"Reality camera: {cameraModel.Name} {cameraModel.Width}x{cameraModel.Height} reprojection {cameraModel.ReprojectionPx:F1} px"));
            }
            if(cameraModel==null||feed||Application.isEditor||(app.Calibration&&app.Calibration.Running))return;
#if UNITY_ANDROID && !UNITY_EDITOR
            if(!UnityEngine.Android.Permission.HasUserAuthorizedPermission(UnityEngine.Android.Permission.Camera)){UnityEngine.Android.Permission.RequestUserPermission(UnityEngine.Android.Permission.Camera);return;}
#endif
            string device=null;foreach(var d in WebCamTexture.devices)if(d.name==cameraModel.Name)device=d.name;
            if(device==null){DevLog.Write("Reality camera: "+cameraModel.Name+" not found");return;}
            feed=new WebCamTexture(device,cameraModel.Width,cameraModel.Height,30);feed.Play();feedStarted=Time.unscaledTime;
        }
        void StopFeed(){if(feed){feed.Stop();Destroy(feed);}feed=null;}

        /// <summary>SAM's image for a selection aimed at `target`: a still camera frame when calibrated (the head held still
        /// for 0.35 s, so the frame and the head pose agree), else a render of the scene mesh.</summary>
        async Task<SamView> ViewFor(Vector3 target,bool announce,System.Threading.CancellationToken token)
        {
            if(CameraReady)
            {
                var view=await CameraView(announce,token);hint=null;
                if(view!=null&&view.Sees(target))return view;
                DevLog.Write(view==null?"Reality camera: no still frame, using the scene-mesh render":"Reality camera: target outside the camera image, using the scene-mesh render");
                view?.Dispose();
            }
            return await RenderView(app.Viewer.transform.position,target,token);
        }

        async Task<SamView> CameraView(bool announce,System.Threading.CancellationToken token)
        {
            if(announce)hint="hint.holdStill";
            var head=app.Viewer.transform;float start=Time.unscaledTime,stillFrom=start;var lastPosition=head.position;var lastRotation=head.rotation;
            while(true)
            {
                await Awaitable.NextFrameAsync(token);
                float dt=Mathf.Max(Time.unscaledDeltaTime,1e-4f),now=Time.unscaledTime;
                if((head.position-lastPosition).magnitude/dt>CameraCalibration.StillSpeed||Quaternion.Angle(head.rotation,lastRotation)/dt>CameraCalibration.StillDegreesPerSecond)stillFrom=now;
                lastPosition=head.position;lastRotation=head.rotation;
                if(!feed)return null;
                bool fresh=feed.didUpdateThisFrame&&feed.width>=32;
                if(fresh&&now-feedStarted>=FeedSettleSeconds&&(now-stillFrom>=HoldStillSeconds||now-start>HoldStillTimeout))break;
                if(now-start>HoldStillTimeout+2)return null;
            }
            hint=null;
            var model=cameraModel;int w=feed.width,h=feed.height;
            if(w!=model.Width||h!=model.Height){DevLog.Write($"Reality camera: frame {w}x{h} does not match the calibration {model.Width}x{model.Height}");return null;}
            var pose=model.CameraPose(new Pose(head.position,head.rotation));var raw=feed.GetPixels32();float scale=1024f/Mathf.Max(w,h);
            var pixels=await Task.Run(()=>CameraModel.Letterbox(raw,w,h,scale),token);
            return new SamView{Pixels=pixels,Source="camera",Eye=pose.position,Forward=pose.rotation*Vector3.forward,RadiansPerPixel=1/(model.Fx*scale),
                Project=(Vector3 p,out Vector2 pixel,out float depth)=>{bool ok=model.Project(pose,p,out var c,out depth);pixel=c*scale;return ok&&c.x>=0&&c.y>=0&&c.x<w&&c.y<h;},
                RayAt=pixel=>new Ray(pose.position,model.Direction(pose,pixel/scale))};
        }

        async Task<SamView> RenderView(Vector3 from,Vector3 target,System.Threading.CancellationToken token)
        {
            var capture=new TwinCapture(from,Quaternion.LookRotation(target-from,Vector3.up),app.Viewer.fieldOfView,SceneMask);
            try
            {
                var worldToClip=capture.WorldToClip;var camera=capture.Camera;
                var pixels=await capture.ReadAsync(token,()=>ShowSceneForCapture(true,from),()=>ShowSceneForCapture(false,from));
                return new SamView{Pixels=pixels,Source="scene-mesh",Eye=from,Forward=camera.transform.forward,Owner=capture,
                    RadiansPerPixel=2*Mathf.Tan(camera.fieldOfView*.5f*Mathf.Deg2Rad)/1024,
                    Project=(Vector3 p,out Vector2 pixel,out float depth)=>ObjectSelection.Project(worldToClip,p,out pixel,out depth),
                    RayAt=pixel=>camera.ViewportPointToRay(new Vector3(pixel.x/1024,1-pixel.y/1024,0))};
            }
            catch{capture.Dispose();throw;}
        }

        /// <summary>One SAM segmentation of `view`: prompt is the target point, or positive points on the object (`known`);
        /// the mask's pixels are cast onto the scene mesh for seeds and depth window, and the sampled mesh inside the mask
        /// becomes cells (DepthSelection.MaskCells).</summary>
        async Task<(HashSet<Vector3Int> cells,float floor,List<Plane> walls,int points)> SamSegment(SamView view,Vector3 target,List<Vector3> known,List<Vector3> extraSeeds,System.Threading.CancellationToken token)
        {
            var empty=(new HashSet<Vector3Int>(),floorY,walls??new List<Plane>(),0);
            var pixels=view.Pixels;var from=view.Eye;
            runner??=new SamRunner(models,TwinPaths.ModelsRoot(app.Config));
            runner.PreferSmallest=known==null; // a box prompt already outlines the whole object
            float[] mask;
            if(known==null){if(!view.Project(target,out var prompt,out _))return empty;mask=await runner.RunAsync(pixels,prompt,app.Config.ObjectPickFramesBudgetMs,token);}
            else
            {
                var projected=new List<Vector2>();foreach(var p in known)if(view.Project(p,out var px,out _)&&px.x>=0&&px.y>=0&&px.x<1024&&px.y<1024)projected.Add(px);
                if(projected.Count==0)return empty;
                var coords=new List<float>();var labels=new List<float>();
                foreach(var p in projected){coords.Add(p.x);coords.Add(p.y);labels.Add(1);}
                coords.Add(0);coords.Add(0);labels.Add(-1);
                runner.MustCover=projected.ToArray();
                try{mask=await runner.RunAsync(pixels,coords.ToArray(),labels.ToArray(),app.Config.ObjectPickFramesBudgetMs,token);}
                finally{runner.MustCover=null;}
            }
            runner.PreferSmallest=false;
            SaveDebug(pixels,mask);
            int maskArea=0;foreach(var v in mask)if(v>0)maskArea++;
            DevLog.Write(FormattableString.Invariant($"Reality sam source={view.Source} mask level={runner.LastChoice} area={maskArea/655.36f:F1}% scores={string.Join(",",(runner.LastScores??new float[0]).Select(s=>s.ToString("F2",System.Globalization.CultureInfo.InvariantCulture)))}"));
            if(maskArea>SamRunner.SmallestMaxAreaFraction*1.5f*256*256)return empty;
            var window=ObjectSelection.Grow(MaskBounds(mask),.08f,1024);
            // Seeds and depth window from the mask's own pixels cast onto the scene mesh.
            var hits=new List<Vector3>();var depths=new List<float>();var forward=view.Forward;
            var rays=new List<Ray>();
            for(int y=0;y<48;y++)for(int x=0;x<48;x++)
            {
                var p=new Vector2(Mathf.Lerp(window.xMin,window.xMax,(x+.5f)/48),Mathf.Lerp(window.yMin,window.yMax,(y+.5f)/48));
                if(PickGeometry.Bilinear(mask,256,256,p.x/4-.5f,p.y/4-.5f)<=0)continue;
                rays.Add(view.RayAt(p));
            }
            // Up to 2304 rays against some 2000 scene-mesh colliders: as jobs over a frame or two, not on the main thread.
            if(rays.Count>0)
            {
                var commands=new Unity.Collections.NativeArray<RaycastCommand>(rays.Count,Unity.Collections.Allocator.Persistent);
                var results=new Unity.Collections.NativeArray<RaycastHit>(rays.Count,Unity.Collections.Allocator.Persistent);
                Unity.Jobs.JobHandle handle=default;
                try
                {
                    for(int i=0;i<rays.Count;i++)commands[i]=new RaycastCommand(rays[i].origin,rays[i].direction,new QueryParameters(SceneMask,false,QueryTriggerInteraction.Ignore,false),10);
                    handle=RaycastCommand.ScheduleBatch(commands,results,32,1);Unity.Jobs.JobHandle.ScheduleBatchedJobs();
                    do{await Awaitable.NextFrameAsync(token);}while(!handle.IsCompleted);handle.Complete();
                    for(int i=0;i<rays.Count;i++){var hit=results[i];if(!hit.collider)continue;hits.Add(hit.point);depths.Add(Vector3.Dot(hit.point-from,forward));}
                }
                finally{handle.Complete();commands.Dispose();results.Dispose();}
            }
            if(hits.Count<6)return empty;
            depths.Sort();float near=Mathf.Max(.05f,depths[0]-.1f);
            float width=window.width*view.RadiansPerPixel*depths[depths.Count/2];
            float far=depths[(int)(depths.Count*.9f)]+Mathf.Clamp(width,.3f,1.5f);
            var centre=Vector3.zero;foreach(var h in hits)centre+=h;centre/=hits.Count;
            // Sample only as far as the mask reaches (the 2.5 m ball hit the 400k point cap and cut objects short).
            float reach=.3f;foreach(var h in hits)reach=Mathf.Max(reach,Vector3.Distance(h,centre)+.3f);reach=Mathf.Min(reach,SampleRadius);
            var meshes=MeshesNear(centre,reach);var seeds=new List<Vector3>(hits);if(extraSeeds!=null)seeds.AddRange(extraSeeds);
            bool knownFloor=walls!=null;float floorKnown=floorY;var wallsKnown=walls;var project=view.Project;
            // Floor and walls from a wide, coarse sample: from the object's own neighbourhood alone the floor came out at the
            // object's lower part (0.34 m, 0.66 m, 1.29 m on Dec 2), and everything below it was cut off the selection.
            var wide=knownFloor?null:MeshesNear(centre,SampleRadius);float originFloor=app.Origin?app.Origin.transform.position.y:0;
            return await Task.Run(()=>
            {
                var points=DepthSelection.SampleMesh(meshes,centre,reach);
                float floor=floorKnown;var w=wallsKnown;
                if(!knownFloor)
                {
                    var coarse=DepthSelection.SampleMesh(wide,centre,SampleRadius,.08f,80000);
                    floor=DepthSelection.FloorHeight(coarse,centre,SampleRadius);
                    if(float.IsNegativeInfinity(floor))floor=originFloor;
                    w=DepthSelection.Walls(coarse,floor);
                }
                var usable=points.Where(p=>p.y>=floor+.03f&&!w.Any(pl=>Mathf.Abs(pl.GetDistanceToPoint(p))<.025f)).ToList();
                return (DepthSelection.MaskCells(usable,project,mask,window,near,far,seeds),floor,w,points.Count);
            },token);
        }

        Material SceneShade()
        {
            if(!sceneShade){var shader=Resources.Load<Shader>("Shaders/SceneMeshShade");if(shader)sceneShade=new Material(shader);else DevLog.Write("SceneMeshShade shader missing");}
            return sceneShade;
        }
        /// <summary>Around the one render request only: every scene-mesh chunk drawn with SceneMeshShade.</summary>
        void ShowSceneForCapture(bool on,Vector3 from)
        {
            if(on)
            {
                swapped.Clear();var material=SceneShade();if(!material)return;material.SetVector("_Eye",from);
                foreach(var chunk in app.SceneSource.Chunks)
                {
                    // The headset's scene mesh normally has no renderer (it is invisible). A renderer added here must be
                    // switched off again afterwards: restored as enabled with no material it drew the whole room magenta
                    // over the passthrough view (device test, Dec 1).
                    if(!chunk.Filter)continue;var r=chunk.Filter.GetComponent<MeshRenderer>();
                    if(!r){r=chunk.Filter.gameObject.AddComponent<MeshRenderer>();r.enabled=false;r.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;r.receiveShadows=false;}
                    swapped.Add((r,r.sharedMaterial,r.enabled));r.sharedMaterial=material;r.enabled=true;
                }
            }
            else{foreach(var (r,m,e) in swapped)if(r){r.sharedMaterial=m;r.enabled=e&&m;}swapped.Clear();}
        }
        /// <summary>The last SAM input and mask, for checking on the workstation (files/probes/reality_sam.jpg).</summary>
        static void SaveDebug(Color32[] pixels,float[] mask)
        {
            // The 1024² tint and JPEG encoding took the main thread for a noticeable moment after every segmentation.
            var folder=System.IO.Path.Combine(Application.persistentDataPath,"probes");
            _=Task.Run(()=>
            {
                try
                {
                    var copy=(Color32[])pixels.Clone();
                    for(int y=0;y<1024;y++)for(int x=0;x<1024;x++)if(mask[(y/4)*256+x/4]>0){var i=(1023-y)*1024+x;var c=copy[i];copy[i]=new Color32((byte)(c.r/3),(byte)(c.g/3+150),(byte)(c.b/3+150),255);}
                    var jpg=ImageConversion.EncodeArrayToJPG(copy,UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_UNorm,1024,1024,0,80);
                    System.IO.Directory.CreateDirectory(folder);System.IO.File.WriteAllBytes(System.IO.Path.Combine(folder,"reality_sam.jpg"),jpg);
                }
                catch(Exception){} // a debugging aid only; DevLog is not written from worker threads
            });
        }

        /// <summary>Recomputes the selection inside the box from the current scene mesh (it grows as the headset meshes more).</summary>
        async Task Refresh()
        {
            refreshing=true;
            try
            {
                var box=LimitBox;var meshes=MeshesNear(box.Center,SampleRadius);var floor=floorY;var w=walls;var seeds=seedsForCells;
                var next=await Task.Run(()=>
                {
                    float reach=box.Size.magnitude*.5f+.1f;
                    var points=DepthSelection.SampleMesh(meshes,box.Center,reach).Where(p=>p.y>=floor+.03f&&!w.Any(pl=>Mathf.Abs(pl.GetDistanceToPoint(p))<.025f)).ToList();
                    return DepthSelection.Cells(points,box,seeds);
                },destroyCancellationToken);
                if(Confirmed||cells==null||box!=LimitBox)return;
                if(next.Count>=4&&next.Count!=cells.Count)
                {
                    if(next.Count>cells.Count)Views++;
                    cells=next;seedsForCells=cells.Select(DepthSelection.Centre).ToList();seedsForCells.Add(tapPoint);
                    ShowCubes();Summarise();Changed?.Invoke();
                }
            }
            catch(OperationCanceledException){}
            catch(Exception error){DevLog.Write("Reality select refresh failed: "+error.Message);}
            finally{refreshing=false;}
        }

        /// <summary>Larger or smaller limit box (factor 1.2 or 1/1.2); recomputed right away.</summary>
        public void ScaleBox(float factor)
        {
            if(!RealityMode||LimitBox==null||Current!=State.Review||Confirmed)return;
            LimitBox=LimitBox.Scaled(factor,floorY);seedsForCells=new List<Vector3>(seedsForCells){tapPoint};
            ShowBox();nextRefresh=0;DevLog.Write(FormattableString.Invariant($"Reality select box {LimitBox.Size.x:F2}x{LimitBox.Size.z:F2}x{LimitBox.Size.y:F2}"));Changed?.Invoke();
        }

        /// <summary>Ends the optional walking and builds the region; the type buttons follow.</summary>
        public void Confirm()
        {
            if(!RealityMode||cells==null||cells.Count==0||Current!=State.Review)return;
            var faces=DepthSelection.Faces(cells);var toTwin=app.Root.WorldToTwinMatrix;
            var points=faces.Select(p=>toTwin.MultiplyPoint3x4(p)).ToArray();var triangles=Enumerable.Range(0,points.Length).ToArray();
            var region=RegionBuilder.Build(points,triangles).ToRegion("scene-mesh");region.kind="reality";
            region.cells_twin=cells.Select(c=>TwinRoot.Array(app.Root.WorldToTwin(DepthSelection.Centre(c)))).ToArray();
            region.cell_m=DepthSelection.Voxel;region.views=Views;
            var extent=DepthSelection.Extent(cells).size;region.extent_m=new[]{extent.x,extent.z,extent.y};
            pendingRegion=region;anchorPoint=tapPoint;anchorNormal=tapNormal;Confirmed=true;
            if(boxLines)boxLines.enabled=false;Changed?.Invoke();
        }

        void Summarise(){Size=cells.Count>0?DepthSelection.Extent(cells).size:Vector3.zero;LastSummary=FormattableString.Invariant($"{Size.x:F1} × {Size.z:F1} × {Size.y:F1} m");}

        void ShowCubes()
        {
            if(!cubes)cubes=new GameObject("Reality selection cells").AddComponent<RegionPatch>();
            cubes.gameObject.SetActive(true);BuildCells(cubes,cells,SelectionVolume.PendingTint,.7f);ShowBox();
        }
        void ShowBox()
        {
            if(LimitBox==null)return;
            if(!boxLines)
            {
                EnsurePointerVisuals();
                boxLines=new GameObject("Reality selection limit").AddComponent<LineRenderer>();boxLines.useWorldSpace=true;
                boxLines.startWidth=boxLines.endWidth=.003f;boxLines.sharedMaterial=pointerMaterial;
                boxLines.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;boxLines.receiveShadows=false;
            }
            var c=LimitBox.Corners();int[] path={0,1,3,2,0,4,5,7,6,4,5,1,3,7,6,2};
            boxLines.positionCount=path.Length;for(int i=0;i<path.Length;i++)boxLines.SetPosition(i,c[path[i]]);boxLines.enabled=true;
        }
        /// <summary>Small cubes (1.35 cm) at the cell centres: the real object stays visible through them. At most
        /// MaxShownCells are drawn.</summary>
        public static void BuildCells(RegionPatch patch,HashSet<Vector3Int> set,Color tint,float alpha)
        {
            var shown=set;
            // A large selection is drawn as its closed outer surface: skipping cells to stay under the triangle budget left
            // holes, so the object looked only partly covered.
            var faces=DepthSelection.Faces(shown,set.Count>MaxShownCells?1:.45f).ToArray();var all=Enumerable.Range(0,faces.Length/3).ToArray();var indices=Enumerable.Range(0,faces.Length).ToArray();
            patch.Build(faces,indices,all,null,patch.transform.worldToLocalMatrix,AppBootstrap.Instance.Tokens.DiffPatchMaterial,AnnotationType.Note,alpha,50000,tint);
        }
        void ClearReality()
        {
            cells=null;walls=null;seedsForCells=null;LimitBox=null;Confirmed=false;Views=0;refreshing=false;addingView=false;selectedAt=-10;
            if(cubes)Destroy(cubes.gameObject);cubes=null;
            if(boxLines)Destroy(boxLines.gameObject);boxLines=null;
        }
        void DestroyPointer()
        {
            StopFeed();
            if(sceneShade)Destroy(sceneShade);
            if(pointerLine)Destroy(pointerLine.gameObject);if(pointerDot)Destroy(pointerDot.gameObject);if(pointerMaterial)Destroy(pointerMaterial);
        }
    }
}
