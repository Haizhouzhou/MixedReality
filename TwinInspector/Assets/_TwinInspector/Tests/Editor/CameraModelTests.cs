using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEngine;

namespace TwinInspector.Tests
{
    public class CameraModelTests
    {
        // The first device calibration (Dec 1), as written by tools/calibrate_camera.py.
        const string Json=@"{
  ""camera"": ""Camera 0"", ""width"": 1280, ""height"": 960,
  ""fx"": 772.8281491423782, ""fy"": 773.6177404125267, ""cx"": 610.8860743763288, ""cy"": 472.06982530924984,
  ""distortion"": [0.028457524639185765, -0.07925051562930899, 0.0017703136125820078, 0.007122022548523981, 0.0737318311937641],
  ""camera_to_head_position"": [-0.017517522904260643, 0.002791854628015516, 0.04972948288125571],
  ""camera_to_head_rotation"": [0.00560487193037475, 0.0022399914294844955, 0.0029700275785597393, 0.9999773731366238],
  ""frames"": 23, ""world_reprojection_px"": 4.516252558003243
}";

        static CameraModel Model()
        {
            var path=Path.Combine(Path.GetTempPath(),"twin-camera-test.json");File.WriteAllText(path,Json);
            try{return CameraModel.Load(path);}finally{File.Delete(path);}
        }

        [Test]
        public void LoadsTheCalibrationFile()
        {
            var model=Model();
            Assert.That(model,Is.Not.Null);
            Assert.That(model.Width,Is.EqualTo(1280));Assert.That(model.Fx,Is.EqualTo(772.83f).Within(.01f));
            Assert.That(model.K3,Is.EqualTo(.0737f).Within(1e-4f));Assert.That(model.Offset.z,Is.EqualTo(.0497f).Within(1e-4f));
            Assert.That(CameraModel.Load(Path.Combine(Path.GetTempPath(),"no-such-calibration.json")),Is.Null);
        }

        [Test]
        public void ThePointOnTheOpticalAxisLandsOnThePrincipalPoint()
        {
            var model=Model();var camera=new Pose(new Vector3(1,1.6f,-2),Quaternion.Euler(10,40,0));
            Assert.That(model.Project(camera,camera.position+camera.rotation*Vector3.forward*2,out var pixel,out float depth));
            Assert.That(pixel.x,Is.EqualTo(model.Cx).Within(1e-3f));Assert.That(pixel.y,Is.EqualTo(model.Cy).Within(1e-3f));
            Assert.That(depth,Is.EqualTo(2).Within(1e-4f));
            // Up in the world is up in the image (smaller y), right is right.
            model.Project(camera,camera.position+camera.rotation*new Vector3(.3f,.3f,2),out var upRight,out _);
            Assert.That(upRight.x,Is.GreaterThan(model.Cx));Assert.That(upRight.y,Is.LessThan(model.Cy));
            Assert.That(model.Project(camera,camera.position-camera.rotation*Vector3.forward,out _,out _),Is.False);
        }

        [Test]
        public void DirectionInvertsProjectionWithDistortion()
        {
            var model=Model();var camera=model.CameraPose(new Pose(new Vector3(.2f,1.7f,.1f),Quaternion.Euler(-15,120,5)));
            var random=new System.Random(4);
            for(int i=0;i<200;i++)
            {
                var local=new Vector3((float)random.NextDouble()*2-1,(float)random.NextDouble()*1.4f-.7f,1)*(.5f+(float)random.NextDouble()*3);
                var world=camera.position+camera.rotation*local;
                Assert.That(model.Project(camera,world,out var pixel,out _));
                var direction=model.Direction(camera,pixel);
                Assert.That(Vector3.Angle(direction,world-camera.position),Is.LessThan(.01f),$"pixel {pixel}");
            }
        }

        [Test]
        public void CameraPoseCarriesTheOffsetWithTheHead()
        {
            var model=Model();var head=new Pose(new Vector3(1,1.6f,2),Quaternion.Euler(0,90,0));
            var camera=model.CameraPose(head);
            // Head turned to +x: the camera's 5 cm forward offset points along +x, its 1.8 cm left offset along +z.
            Assert.That(camera.position.x,Is.EqualTo(1+.0497f).Within(.002f));
            Assert.That(camera.position.z,Is.EqualTo(2+.0175f).Within(.002f));
            Assert.That(Vector3.Angle(camera.rotation*Vector3.forward,Vector3.right),Is.LessThan(1));
        }

        [Test]
        public void LetterboxKeepsTheTopLeftCornerAndPadsBelow()
        {
            int w=1280,h=960;var raw=new Color32[w*h];
            for(int i=0;i<raw.Length;i++)raw[i]=new Color32(0,0,255,255);
            // Top-left 10×10 block red; rows are bottom-up, so the top row is h-1.
            for(int y=0;y<10;y++)for(int x=0;x<10;x++)raw[(h-1-y)*w+x]=new Color32(255,0,0,255);
            var sam=CameraModel.Letterbox(raw,w,h,1024f/1280);
            Color32 At(int x,int yFromTop)=>sam[(1023-yFromTop)*1024+x];
            Assert.That(At(2,2).r,Is.EqualTo(255));Assert.That(At(2,2).b,Is.EqualTo(0));
            Assert.That(At(500,300).b,Is.EqualTo(255));
            Assert.That(At(1023,767).b,Is.EqualTo(255));
            Assert.That(At(500,800).a,Is.EqualTo(0),"below the scaled image is padding");
        }

        [Test]
        public void MaskCellsWorksThroughTheCameraProjection()
        {
            var model=Model();var camera=new Pose(new Vector3(0,1.5f,0),Quaternion.Euler(30,0,0));
            // A 20 cm cube on the floor 1 m ahead, the floor around it; the mask is the cube's projection.
            var points=new List<Vector3>();var seeds=new List<Vector3>();
            for(float x=-1;x<=1;x+=.02f)for(float z=0;z<=2;z+=.02f)points.Add(new Vector3(x,0,z));
            for(float a=0;a<=.2f;a+=.01f)for(float b=0;b<=.2f;b+=.01f)
            {
                points.Add(new Vector3(-.1f+a,.2f,.9f+b));points.Add(new Vector3(-.1f+a,b,.9f));
                points.Add(new Vector3(-.1f,b,.9f+a));points.Add(new Vector3(.1f,b,.9f+a));
            }
            seeds.Add(new Vector3(0,.2f,1));
            float scale=1024f/1280;
            DepthSelection.Projector project=(Vector3 p,out Vector2 pixel,out float depth)=>{bool ok=model.Project(camera,p,out var c,out depth);pixel=c*scale;return ok;};
            var mask=new float[256*256];for(int i=0;i<mask.Length;i++)mask[i]=-10;
            foreach(var p in points)
                if(p.y>.005f&&project(p,out var px,out _)){int mx=Mathf.Clamp((int)(px.x/4),0,255),my=Mathf.Clamp((int)(px.y/4),0,255);for(int dy=-1;dy<=1;dy++)for(int dx=-1;dx<=1;dx++)mask[Mathf.Clamp(my+dy,0,255)*256+Mathf.Clamp(mx+dx,0,255)]=10;}
            var usable=points.FindAll(p=>p.y>=.03f);
            var cells=DepthSelection.MaskCells(usable,project,mask,new Rect(0,0,1024,1024),.1f,5,seeds);
            Assert.That(cells.Count,Is.GreaterThan(20));
            var extent=DepthSelection.Extent(cells);
            Assert.That(extent.size.x,Is.LessThan(.3f));Assert.That(extent.size.z,Is.LessThan(.3f));
        }
    }
}
