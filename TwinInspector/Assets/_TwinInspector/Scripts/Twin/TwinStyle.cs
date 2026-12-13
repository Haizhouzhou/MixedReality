using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR.ARFoundation;
namespace TwinInspector
{
    public enum ViewMode { Passthrough, Twin, Overlay }
    [DefaultExecutionOrder(-100)]
    public sealed class TwinStyle : MonoBehaviour
    {
        TwinLoader loader; TwinRoot root; Camera viewer; ARCameraManager passthrough; DesignTokens tokens; GameObject grid;
        Mesh gridMesh; Vector3 lensCenter; float lastHit=-10,visibility;
        float gridDatum, gridFloor=float.NaN, nextFloorProbe;
        bool hasLensCenter, scanView, selectionShown, captureVisible;
        // Step-out fade (Twin view, demo day): the head's floor position when Twin was entered, its smoothed speed, and how much
        // of the twin shows (1 solid, down to SafetyFloor with the room visible behind it).
        Vector2 twinAnchor, lastHead; bool headKnown; float headSpeed, safety=1;
        bool surfaceOpaque, surfaceKnown;
        /// <summary>Step-out fade: from this far off the place where Twin view began (metres)...</summary>
        public const float FadeStartM=.5f, FadeRangeM=.4f;
        /// <summary>...down to this much twin, and at once when the head moves faster than FadeSpeed (m/s).</summary>
        public const float SafetyFloor=.12f, FadeSpeed=.8f;
        public ViewMode Mode { get; private set; }=ViewMode.Overlay;
        public float Blend { get; private set; }=.45f;
        /// <summary>False (Colour) when a twin loads; the Technical line style is a choice in View.</summary>
        public bool Technical { get; private set; }
        public bool Lens { get; private set; }
        public float LensRadius { get; private set; }=1.5f;
        public float DatumZ { get; private set; }
        public Vector3 LensCenter => lensCenter;
        public float LensVisibility => visibility;
        public bool LensActive => Lens && Mode==ViewMode.Overlay;
        /// <summary>Demo day: in Twin view the room fades back in when the wearer steps off the spot where Twin view began, or
        /// moves fast, so nobody walks into a real column the 2022 model hides.</summary>
        public bool SafetyFade { get; set; }
        /// <summary>1 when the twin shows solid in Twin view; lower while the step-out fade shows the room.</summary>
        public float Safety => safety;
        public void Initialize(TwinLoader twin,TwinRoot twinRoot,Camera camera,ARCameraManager cameraManager,DesignTokens design)
        {
            loader=twin; root=twinRoot; viewer=camera; passthrough=cameraManager; tokens=design; DatumZ=loader.Manifest.datum_z;
            grid=new GameObject("Metre floor grid",typeof(MeshFilter),typeof(MeshRenderer)); grid.transform.SetParent(root.transform,false);
            var lo=root.ToLocal(TwinRoot.Vector(loader.Manifest.region.min)); var hi=root.ToLocal(TwinRoot.Vector(loader.Manifest.region.max));
            float y=DatumZ-root.Origin.z+.006f; gridDatum=y-.006f; gridFloor=float.NaN;
            gridMesh=new Mesh { name="Twin datum extent" }; gridMesh.vertices=new[]{new Vector3(lo.x,y,lo.z),new Vector3(hi.x,y,lo.z),new Vector3(hi.x,y,hi.z),new Vector3(lo.x,y,hi.z)};
            gridMesh.triangles=new[]{0,2,1,0,3,2}; gridMesh.RecalculateBounds(); grid.GetComponent<MeshFilter>().sharedMesh=gridMesh; grid.GetComponent<MeshRenderer>().sharedMaterial=tokens.GridMaterial;
            Apply();
        }
        public void SetMode(ViewMode mode)
        {
            var app=AppBootstrap.Instance;
            if(Mode==ViewMode.Twin && mode!=ViewMode.Twin) app?.Roam?.LeaveTwin();
            if(mode==ViewMode.Twin && Mode!=ViewMode.Twin) { var head=viewer.transform.position; twinAnchor=new Vector2(head.x,head.z); headKnown=false; headSpeed=0; safety=1; }
            Mode=mode; if(mode==ViewMode.Twin) app?.Roam?.EnterTwin(); Apply();
            app?.Anchors?.SuspendForRoaming(mode==ViewMode.Twin);
            app?.Volume?.ShowSelected(); // a twin object lights up only where the twin is drawn
        }
        public void SetBlend(float value) { Blend=Mathf.Clamp01(value); Apply(); }
        public void SetTechnical(bool value) { Technical=value; Apply(); }
        public void SetLens(bool value) { Lens=value; lastHit=-10; hasLensCenter=false; visibility=0; Apply(); }
        public void SetLensRadius(float radius) => LensRadius=Mathf.Clamp(radius,.5f,5);
        /// <summary>Auto-align scanning: hide the twin and its grid so the viewer judges the room, not the model.</summary>
        public void SetScanView(bool value) { scanView=value; Apply(); }
        /// <summary>A Select object highlight is drawn by the twin shader, so the twin stays loaded in Reality mode while one
        /// shows; with _TwinAlpha 0 there only the selected object appears.</summary>
        public void SetSelectionShown(bool value) { if(selectionShown==value) return; selectionShown=value; Apply(); }
        /// <summary>Select object renders the twin for SAM; in Reality mode the twin is hidden, which gave SAM a blank image
        /// and selected a shapeless patch (device test, Nov 30). Shown only around that one render request.</summary>
        public void SetCaptureVisible(bool value) { if(captureVisible==value) return; captureVisible=value; Apply(); }
        public bool PlacementVisible(Vector3 point)
        { return Mode!=ViewMode.Passthrough && (Mode==ViewMode.Twin || Blend>.02f) && (!LensActive || hasLensCenter && visibility>.5f && Vector3.Distance(point,lensCenter)<LensRadius*.95f); }
        void Apply()
        {
            if(!loader || !viewer) return; // the camera can go first when the app quits
            loader.SetVisible((Mode!=ViewMode.Passthrough || selectionShown || captureVisible) && (!scanView || captureVisible)); loader.SetLens(LensActive); loader.SetTechnical(Technical);
            bool solid=Mode==ViewMode.Twin && safety>=.999f; // Twin view with nothing of the room shown
            if(passthrough) passthrough.enabled=!Application.isEditor && !solid;
            viewer.clearFlags=CameraClearFlags.SolidColor;
            viewer.backgroundColor=solid?tokens.Paper2:Application.isEditor?new Color(.35f,.35f,.34f,1):Color.clear;
            Shader.SetGlobalFloat("_TwinAlpha",Mode==ViewMode.Twin?safety:Mode==ViewMode.Passthrough?0:Blend); Shader.SetGlobalFloat("_TwinTechnical",Technical?1:0);
            SetSurfaceOpaque(solid);
            Shader.SetGlobalFloat("_TwinLensEnabled",LensActive?1:0);
        }
        /// <summary>The opaque fast path of Twin.shader (_TWIN_OPAQUE) while the twin hides the room completely: Geometry queue,
        /// no blending and no clip(), so hidden fragments are rejected early. Anything see-through blends as before.</summary>
        void SetSurfaceOpaque(bool opaque)
        {
            var material=loader.SurfaceMaterial;
            if(!material || surfaceKnown && surfaceOpaque==opaque) return;
            surfaceKnown=true; surfaceOpaque=opaque;
            if(opaque) material.EnableKeyword("_TWIN_OPAQUE"); else material.DisableKeyword("_TWIN_OPAQUE");
            material.renderQueue=(int)(opaque?RenderQueue.Geometry:RenderQueue.Transparent);
            material.SetFloat("_SrcBlend",(float)(opaque?BlendMode.One:BlendMode.SrcAlpha));
            material.SetFloat("_DstBlend",(float)(opaque?BlendMode.Zero:BlendMode.OneMinusSrcAlpha));
        }
        /// <summary>The step-out fade's target: solid on the spot, fading over FadeRangeM once FadeStartM away, and at once to
        /// SafetyFloor while moving fast.</summary>
        public static float SafetyTarget(float distance,float speed)
            => speed>FadeSpeed?SafetyFloor:1-(1-SafetyFloor)*Mathf.SmoothStep(0,1,(distance-FadeStartM)/FadeRangeM);
        void UpdateSafety()
        {
            var app=AppBootstrap.Instance;
            float target=1;
            if(SafetyFade && Mode==ViewMode.Twin && !(app && app.Roam && app.Roam.Moving))
            {
                float dt=Mathf.Max(Time.unscaledDeltaTime,1e-4f);
                var p=viewer.transform.position; var head=new Vector2(p.x,p.z);
                headSpeed=Mathf.Lerp(headSpeed,headKnown?Vector2.Distance(head,lastHead)/dt:0,1-Mathf.Exp(-dt/.2f)); lastHead=head; headKnown=true;
                target=SafetyTarget(Vector2.Distance(head,twinAnchor),headSpeed);
            }
            float next=Mathf.MoveTowards(safety,target,Time.unscaledDeltaTime*3.5f);
            if(Mathf.Approximately(next,safety)) return;
            bool crossed=(safety>=.999f)!=(next>=.999f); safety=next;
            if(crossed) Apply(); else if(Mode==ViewMode.Twin) Shader.SetGlobalFloat("_TwinAlpha",safety);
        }
        void LateUpdate()
        {
            if(!root) return;
            UpdateSafety();
            Shader.SetGlobalMatrix("_WorldToTwin",root.WorldToTwinMatrix); Shader.SetGlobalFloat("_TwinDatum",DatumZ);
            var pipeline=UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline as UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset;
            Shader.SetGlobalFloat("_TwinOutlineScale",viewer.stereoEnabled && pipeline?pipeline.renderScale:1);
            var app=AppBootstrap.Instance;
            grid.SetActive(!scanView && (Mode==ViewMode.Twin || Mode==ViewMode.Overlay && app && app.Manual && app.Manual.Active));
            if(grid.activeSelf) FollowFloor();
            if(LensActive && app && app.Input)
            {
                var input=app.Input;
                if(input.Valid && input.OverUI && hasLensCenter) lastHit=Time.unscaledTime;
                else if(input.Valid && input.HasBuildingHit && !input.OverUI)
                { lensCenter=input.BuildingHit.point; lastHit=Time.unscaledTime; hasLensCenter=true; }
                float elapsed=Time.unscaledTime-lastHit;
                float target=hasLensCenter?1-Mathf.Clamp01((elapsed-.15f)/.15f):0;
                visibility=!input.Valid?Mathf.MoveTowards(visibility,0,Time.unscaledDeltaTime/.15f):target;
            }
            else visibility=0;
            Shader.SetGlobalVector("_TwinLens",new Vector4(lensCenter.x,lensCenter.y,lensCenter.z,LensRadius)); Shader.SetGlobalFloat("_TwinLensVisibility",visibility);
        }
        /// <summary>The grid lies on the twin's floor under the viewer, not on the space's datum: the datum is one height for the
        /// whole space, but floors differ (HG E3: the corridor lies 0.42 m above the hall, so one of them had a floating grid).</summary>
        void FollowFloor()
        {
            if(Time.unscaledTime>=nextFloorProbe)
            {
                nextFloorProbe=Time.unscaledTime+.25f;
                var head=viewer.transform.position; float below=TwinRoot.FloorBelow(head);
                float floor=float.IsNaN(below)?float.NaN:root.transform.InverseTransformPoint(new Vector3(head.x,below,head.z)).y;
                if(!float.IsNaN(floor) && (float.IsNaN(gridFloor) || Mathf.Abs(floor-gridFloor)>.02f)) gridFloor=floor;
            }
            float target=float.IsNaN(gridFloor)?0:gridFloor-gridDatum;
            var position=grid.transform.localPosition;
            position.y=float.IsNaN(gridFloor) || Mathf.Abs(position.y-target)>.5f ? target : Mathf.MoveTowards(position.y,target,Time.unscaledDeltaTime*.5f);
            grid.transform.localPosition=position;
        }
        void OnDestroy() { if(gridMesh) Destroy(gridMesh); if(grid) Destroy(grid); Shader.SetGlobalFloat("_TwinLensEnabled",0); }
    }
}
