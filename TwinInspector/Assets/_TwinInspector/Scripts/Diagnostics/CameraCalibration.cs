using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace TwinInspector
{
    /// <summary>Collects frames for calibrating the world-facing camera against the head pose (Reality-mode SAM on the
    /// real image needs the camera's intrinsics and where it sits on the headset; Camera2 reports neither, probe of
    /// Nov 30). While running, every time the head has been still for 0.6 s after a move of 8 cm or 8°, one camera frame
    /// is saved with the head pose at that moment: files/calibration/&lt;time&gt;/frame_NNN.jpg and poses.jsonl (Unity world
    /// space, left-handed, metres). A checkerboard stays fixed in the room; tools/calibrate_camera.py solves the rest.
    /// Holding still makes the camera's unknown latency irrelevant.</summary>
    public sealed class CameraCalibration : MonoBehaviour
    {
        public const float StillSeconds=.6f, StillSpeed=.05f, StillDegreesPerSecond=4, MoveMetres=.08f, MoveDegrees=8;
        Transform head;WebCamTexture texture;string folder,deviceName;
        Vector3 lastPosition,capturedPosition;Quaternion lastRotation,capturedRotation;float stillSince;bool hasCapture;
        public bool Running=>texture;
        public int Frames {get;private set;}
        public string Status=>Running?L.Format("probe.calibrating",Frames):Frames>0?L.Format("probe.calibrationSaved",Frames):"";

        public void Initialize(Camera viewer){head=viewer.transform;}

        /// <summary>Starts or finishes a calibration session.</summary>
        public void Toggle(){if(Running)Stop();else Begin();}

        void Begin()
        {
            var devices=WebCamTexture.devices;
            if(devices.Length==0){DevLog.Write("Calibration: no camera");return;}
            // Camera 0 is the world-facing passthrough camera (UltraWideAngle, 3000×3000 sensor, delivered as 1280×960).
            deviceName=devices[0].name;foreach(var d in devices)if(!d.isFrontFacing){deviceName=d.name;break;}
            folder=Path.Combine(Application.persistentDataPath,"calibration",DateTime.UtcNow.ToString("yyyyMMdd-HHmmss",CultureInfo.InvariantCulture));
            Directory.CreateDirectory(folder);
            texture=new WebCamTexture(deviceName,1280,960,30);texture.Play();
            Frames=0;hasCapture=false;stillSince=Time.unscaledTime;lastPosition=head.position;lastRotation=head.rotation;
            DevLog.Write("Calibration started camera="+deviceName+" folder="+folder);
        }

        void Stop()
        {
            if(texture){texture.Stop();Destroy(texture);}texture=null;
            DevLog.Write($"Calibration finished frames={Frames} folder={folder}");
            AppBootstrap.Instance?.UI?.Notify(Status);
        }

        void Update()
        {
            if(!texture||!head)return;
            float dt=Mathf.Max(Time.unscaledDeltaTime,1e-4f);
            float speed=(head.position-lastPosition).magnitude/dt,turn=Quaternion.Angle(head.rotation,lastRotation)/dt;
            lastPosition=head.position;lastRotation=head.rotation;
            if(speed>StillSpeed||turn>StillDegreesPerSecond){stillSince=Time.unscaledTime;return;}
            if(Time.unscaledTime-stillSince<StillSeconds||!texture.didUpdateThisFrame||texture.width<32)return;
            if(hasCapture&&Vector3.Distance(head.position,capturedPosition)<MoveMetres&&Quaternion.Angle(head.rotation,capturedRotation)<MoveDegrees)return;
            Capture();
        }

        void Capture()
        {
            try
            {
                var position=head.position;var rotation=head.rotation;
                var image=new Texture2D(texture.width,texture.height,TextureFormat.RGBA32,false);image.SetPixels32(texture.GetPixels32());image.Apply();
                string name=$"frame_{Frames:D3}.jpg";File.WriteAllBytes(Path.Combine(folder,name),image.EncodeToJPG(92));Destroy(image);
                var line=new StringBuilder();
                line.Append(FormattableString.Invariant($"{{\"frame\":\"{name}\",\"time\":{Time.realtimeSinceStartupAsDouble:F4},\"width\":{texture.width},\"height\":{texture.height},"));
                line.Append(FormattableString.Invariant($"\"mirrored\":{(texture.videoVerticallyMirrored?"true":"false")},\"rotation\":{texture.videoRotationAngle},\"camera\":\"{deviceName}\","));
                line.Append(FormattableString.Invariant($"\"head_position\":[{position.x:F6},{position.y:F6},{position.z:F6}],\"head_rotation\":[{rotation.x:F7},{rotation.y:F7},{rotation.z:F7},{rotation.w:F7}]}}"));
                File.AppendAllText(Path.Combine(folder,"poses.jsonl"),line+"\n");
                Frames++;hasCapture=true;capturedPosition=position;capturedRotation=rotation;
                AppBootstrap.Instance?.Feedback?.Confirm(true);
            }
            catch(Exception error){DevLog.Write("Calibration frame failed: "+error.Message);}
        }

        void OnDestroy(){if(texture){texture.Stop();Destroy(texture);}}
    }
}
