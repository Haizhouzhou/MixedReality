using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

namespace TwinInspector
{
    /// <summary>One frame of the headset's environment depth for Reality-mode Select object. Galaxy XR delivers it only as a
    /// GPU texture (320×320 per eye, R32 float, no CPU image; probe of Nov 30), so the left eye is read back. How the values
    /// are encoded is not documented; the first frame is scored against the scene mesh under every convention and the best
    /// one is kept for the session (logged with its error).</summary>
    public sealed class EnvironmentDepth : MonoBehaviour
    {
        AppBootstrap app;AROcclusionManager occlusion;
        DepthSelection.Convention? convention;
        static readonly int DepthId=Shader.PropertyToID("_EnvironmentDepthTexture");
        public bool Available=>occlusion&&!Application.isEditor;
        public string LastConvention {get;private set;}="not calibrated";

        public void Initialize(AppBootstrap application){app=application;occlusion=app.Viewer.GetComponent<AROcclusionManager>();}

        /// <summary>Keep depth running while a selection is open; turned off again by End.</summary>
        public void Begin(){if(!Available)return;occlusion.requestedEnvironmentDepthMode=EnvironmentDepthMode.Best;occlusion.enabled=true;}
        public void End(){if(occlusion)occlusion.enabled=false;}

        public async Task<DepthSelection.Frame> CaptureAsync(CancellationToken token)
        {
            if(!Available)return null;
            Begin();
            AROcclusionFrameEventArgs? received=null;
            void Handler(AROcclusionFrameEventArgs e){received??=e;}
            occlusion.frameReceived+=Handler;
            try{float until=Time.realtimeSinceStartup+3;while(received==null&&Time.realtimeSinceStartup<until)await Awaitable.NextFrameAsync(token);}
            finally{occlusion.frameReceived-=Handler;}
            if(received==null){DevLog.Write("Depth: no frame within 3 s");return null;}
            var e=received.Value;Texture depth=null;
            foreach(var external in e.externalTextures)if(external.propertyId==DepthId)depth=external.texture;
            if(!depth||!e.TryGetFovs(out var fovs)||!e.TryGetPoses(out var poses)){DevLog.Write("Depth: frame without texture, fovs or poses");return null;}
            UnityEngine.XR.ARSubsystems.XRFov? fov=null;foreach(var f in fovs){fov=f;break;}
            Pose? pose=null;foreach(var p in poses){pose=p;break;}
            if(fov==null||pose==null)return null;
            var space=app.Origin.TrackablesParent;
            var frame=new DepthSelection.Frame{Width=depth.width,Height=depth.height,
                TanLeft=Mathf.Tan(fov.Value.angleLeft),TanRight=Mathf.Tan(fov.Value.angleRight),TanDown=Mathf.Tan(fov.Value.angleDown),TanUp=Mathf.Tan(fov.Value.angleUp),
                Pose=new Pose(space.TransformPoint(pose.Value.position),space.rotation*pose.Value.rotation)};
            if(e.TryGetNearFarPlanes(out var planes)){frame.Near=planes.nearZ;frame.Far=planes.farZ;}
            var request=AsyncGPUReadback.Request(depth,0,0,depth.width,0,depth.height,0,1,TextureFormat.RFloat);
            while(!request.done)await Awaitable.NextFrameAsync(token);
            if(request.hasError){DevLog.Write("Depth: readback failed");return null;}
            frame.Values=request.GetData<float>().ToArray();
            frame.Convention=Calibrate(frame);
            return frame;
        }

        /// <summary>Scores each convention by the median gap between depth and the scene mesh along 400 pixel rays.</summary>
        DepthSelection.Convention Calibrate(DepthSelection.Frame frame)
        {
            if(convention!=null)return convention.Value;
            var fallback=new DepthSelection.Convention{encoding=DepthSelection.Encoding.Metres};
            var samples=new List<(int x,int y)>();
            for(int y=8;y<frame.Height;y+=16)for(int x=8;x<frame.Width;x+=16)samples.Add((x,y));
            var measured=new Dictionary<bool,float[]>();
            foreach(bool flip in new[]{false,true})
            {
                var hits=new float[samples.Count];
                for(int i=0;i<samples.Count;i++)
                {
                    var dir=frame.Pose.rotation*DepthSelection.PixelDirection(frame,samples[i].x,samples[i].y,flip).normalized;
                    hits[i]=Physics.Raycast(frame.Pose.position,dir,out var hit,10,1<<9,QueryTriggerInteraction.Ignore)?hit.distance:float.NaN;
                }
                measured[flip]=hits;
            }
            float best=float.PositiveInfinity;var choice=fallback;var report=new System.Text.StringBuilder("Depth convention scores (median m):");
            foreach(var c in DepthSelection.AllConventions())
            {
                var predicted=new float[samples.Count];
                for(int i=0;i<samples.Count;i++)
                {
                    float d=DepthSelection.Metres(frame.Values[samples[i].y*frame.Width+samples[i].x],c.encoding,frame.Near,frame.Far);
                    predicted[i]=c.radial?d:d*DepthSelection.PixelDirection(frame,samples[i].x,samples[i].y,c.flipRows).magnitude;
                }
                float score=DepthSelection.Score(predicted,measured[c.flipRows]);
                report.Append(' ').Append(c).Append('=').Append(float.IsInfinity(score)?"n/a":score.ToString("F3",System.Globalization.CultureInfo.InvariantCulture));
                if(score<best){best=score;choice=c;}
            }
            DevLog.Write(report.ToString());
            // Keep it only when the scene mesh confirms it; otherwise try again with the next frame.
            if(best<.12f){convention=choice;LastConvention=FormattableString.Invariant($"{choice} ({best*100:F1} cm)");DevLog.Write("Depth convention: "+LastConvention);}
            else LastConvention="unconfirmed, using "+choice;
            return float.IsInfinity(best)?fallback:choice;
        }
    }
}
