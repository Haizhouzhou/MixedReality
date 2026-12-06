using UnityEngine;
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
            Mode=mode; if(mode==ViewMode.Twin) app?.Roam?.EnterTwin(); Apply();
            app?.Anchors?.SuspendForRoaming(mode==ViewMode.Twin);
            app?.Volume?.ShowSelected(); // each mode lights up only its own annotations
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
            if(passthrough) passthrough.enabled=!Application.isEditor && Mode!=ViewMode.Twin;
            viewer.clearFlags=CameraClearFlags.SolidColor;
            viewer.backgroundColor=Mode==ViewMode.Twin?tokens.Paper2:Application.isEditor?new Color(.35f,.35f,.34f,1):Color.clear;
            Shader.SetGlobalFloat("_TwinAlpha",Mode==ViewMode.Twin?1:Mode==ViewMode.Passthrough?0:Blend); Shader.SetGlobalFloat("_TwinTechnical",Technical?1:0);
            Shader.SetGlobalFloat("_TwinLensEnabled",LensActive?1:0);
        }
        void LateUpdate()
        {
            if(!root) return;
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
        /// whole space, but floors differ (HG E3 hall lies 0.42 m below its datum, so the grid floated above the floor).</summary>
        void FollowFloor()
        {
            if(Time.unscaledTime>=nextFloorProbe)
            {
                nextFloorProbe=Time.unscaledTime+.25f;
                float floor=TwinFloorBelow(viewer.transform.position);
                if(!float.IsNaN(floor) && (float.IsNaN(gridFloor) || Mathf.Abs(floor-gridFloor)>.02f)) gridFloor=floor;
            }
            float target=float.IsNaN(gridFloor)?0:gridFloor-gridDatum;
            var position=grid.transform.localPosition;
            position.y=float.IsNaN(gridFloor) || Mathf.Abs(position.y-target)>.5f ? target : Mathf.MoveTowards(position.y,target,Time.unscaledDeltaTime*.5f);
            grid.transform.localPosition=position;
        }
        /// <summary>Height of the lowest upward twin surface 0.4 to 2.6 m below <paramref name="head"/>, in the twin root's local
        /// frame; lowest so that a desk the viewer leans over is not taken for the floor. NaN when there is none.</summary>
        float TwinFloorBelow(Vector3 head)
        {
            // One raycast returns only the nearest hit per collider, and a tile's collider holds both desk and floor: step on
            // below each hit to find the lower surfaces.
            float lowest=float.NaN, top=head.y-.4f, bottom=head.y-2.6f; var origin=new Vector3(head.x,top,head.z);
            for(int step=0;step<8 && origin.y>bottom;step++)
            {
                if(!Physics.Raycast(origin,Vector3.down,out var hit,origin.y-bottom,InputRouter.BuildingMask,QueryTriggerInteraction.Ignore)) break;
                if(hit.normal.y>=.9f) lowest=root.transform.InverseTransformPoint(hit.point).y;
                origin=hit.point+Vector3.down*.02f;
            }
            return lowest;
        }
        void OnDestroy() { if(gridMesh) Destroy(gridMesh); if(grid) Destroy(grid); Shader.SetGlobalFloat("_TwinLensEnabled",0); }
    }
}
