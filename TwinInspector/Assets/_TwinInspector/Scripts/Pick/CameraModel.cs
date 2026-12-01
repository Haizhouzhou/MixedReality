using System;
using System.IO;
using UnityEngine;
using UnityEngine.Scripting;

namespace TwinInspector
{
    /// <summary>The world-facing camera as calibrated by tools/calibrate_camera.py (files/calibration/camera.json): OpenCV
    /// pinhole intrinsics with k1 k2 p1 p2 k3 distortion for the saved image size, and where the camera sits on the head
    /// (Unity axes). First calibration (Dec 1, Camera 0, 1280×960): 79° × 64°, 1.8 cm left of and 5 cm in front of the head
    /// centre, 4.5 px reprojection through the head pose.</summary>
    public sealed class CameraModel
    {
        [Serializable,Preserve] sealed class Data
        {
            public string camera;public int width,height;public float fx,fy,cx,cy;public float[] distortion;
            public float[] camera_to_head_position,camera_to_head_rotation;public float world_reprojection_px;
        }

        public string Name {get;private set;}
        public int Width {get;private set;}
        public int Height {get;private set;}
        public float Fx,Fy,Cx,Cy,K1,K2,P1,P2,K3;
        public Vector3 Offset;public Quaternion Rotation=Quaternion.identity;
        public float ReprojectionPx {get;private set;}

        public static string DefaultPath=>Path.Combine(Application.persistentDataPath,"calibration","camera.json");

        public static CameraModel Load(string path)
        {
            try
            {
                if(!File.Exists(path))return null;
                var d=JsonUtility.FromJson<Data>(File.ReadAllText(path));
                if(d==null||d.width<=0||d.fx<=0||d.camera_to_head_position==null||d.camera_to_head_position.Length!=3||d.camera_to_head_rotation==null||d.camera_to_head_rotation.Length!=4)return null;
                var k=d.distortion??new float[0];float K(int i)=>i<k.Length?k[i]:0;
                return new CameraModel{Name=d.camera,Width=d.width,Height=d.height,Fx=d.fx,Fy=d.fy,Cx=d.cx,Cy=d.cy,K1=K(0),K2=K(1),P1=K(2),P2=K(3),K3=K(4),
                    Offset=new Vector3(d.camera_to_head_position[0],d.camera_to_head_position[1],d.camera_to_head_position[2]),
                    Rotation=new Quaternion(d.camera_to_head_rotation[0],d.camera_to_head_rotation[1],d.camera_to_head_rotation[2],d.camera_to_head_rotation[3]).normalized,
                    ReprojectionPx=d.world_reprojection_px};
            }
            catch(Exception error){DevLog.Write("Camera calibration unreadable: "+error.Message);return null;}
        }

        /// <summary>The camera's world pose for a head (centre eye) pose.</summary>
        public Pose CameraPose(Pose head)=>new Pose(head.position+head.rotation*Offset,head.rotation*Rotation);

        /// <summary>Image pixel (top-left origin, this model's size) and depth along the optical axis of a world point.</summary>
        public bool Project(Pose camera,Vector3 world,out Vector2 pixel,out float depth)
        {
            var local=Quaternion.Inverse(camera.rotation)*(world-camera.position);depth=local.z;
            if(depth<=.02f){pixel=default;return false;}
            float x=local.x/depth,y=-local.y/depth;
            Distort(x,y,out float xd,out float yd);
            pixel=new Vector2(Fx*xd+Cx,Fy*yd+Cy);
            return true;
        }

        /// <summary>World direction of the ray through an image pixel (top-left origin).</summary>
        public Vector3 Direction(Pose camera,Vector2 pixel)
        {
            float xd=(pixel.x-Cx)/Fx,yd=(pixel.y-Cy)/Fy,x=xd,y=yd;
            for(int i=0;i<8;i++){Distort(x,y,out float ex,out float ey);x-=ex-xd;y-=ey-yd;}
            return camera.rotation*new Vector3(x,-y,1).normalized;
        }

        /// <summary>A camera frame (bottom-up rows, as WebCamTexture and SAM's input both use) scaled by `scale` into SAM's
        /// 1024² input at its top-left corner; the rest stays black (SAM pads the bottom and right). Bilinear.</summary>
        public static Color32[] Letterbox(Color32[] raw,int width,int height,float scale)
        {
            var output=new Color32[1024*1024];
            int outWidth=Mathf.Min(1024,Mathf.RoundToInt(width*scale)),outHeight=Mathf.Min(1024,Mathf.RoundToInt(height*scale));
            for(int sy=0;sy<outHeight;sy++)
            {
                float fy=Mathf.Clamp((sy+.5f)/scale-.5f,0,height-1);int y0=(int)fy,y1=Mathf.Min(y0+1,height-1);float ty=fy-y0;
                int r0=(height-1-y0)*width,r1=(height-1-y1)*width,o=(1023-sy)*1024;
                for(int sx=0;sx<outWidth;sx++)
                {
                    float fx=Mathf.Clamp((sx+.5f)/scale-.5f,0,width-1);int x0=(int)fx,x1=Mathf.Min(x0+1,width-1);float tx=fx-x0;
                    Color32 a=raw[r0+x0],b=raw[r0+x1],c=raw[r1+x0],d=raw[r1+x1];
                    byte Mix(byte p,byte q,byte s,byte t)=>(byte)Mathf.RoundToInt((p*(1-tx)+q*tx)*(1-ty)+(s*(1-tx)+t*tx)*ty);
                    output[o+sx]=new Color32(Mix(a.r,b.r,c.r,d.r),Mix(a.g,b.g,c.g,d.g),Mix(a.b,b.b,c.b,d.b),255);
                }
            }
            return output;
        }

        void Distort(float x,float y,out float xd,out float yd)
        {
            float r2=x*x+y*y,radial=1+r2*(K1+r2*(K2+r2*K3));
            xd=x*radial+2*P1*x*y+P2*(r2+2*x*x);
            yd=y*radial+P1*(r2+2*y*y)+2*P2*x*y;
        }
    }
}
