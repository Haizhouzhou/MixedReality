using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace TwinInspector.Tests
{
    public class ObjectSelectionTests
    {
        static Matrix4x4 Camera(Vector3 eye,Vector3 target)
        {
            var view=Matrix4x4.Scale(new Vector3(1,1,-1))*Matrix4x4.TRS(eye,Quaternion.LookRotation(target-eye,Vector3.up),Vector3.one).inverse;
            return Matrix4x4.Perspective(60,1,.05f,80)*view;
        }
        static void Cube(List<Vector3> v,List<int> t,Vector3 min,Vector3 size)
        {
            int o=v.Count;
            for(int i=0;i<8;i++)v.Add(min+Vector3.Scale(size,new Vector3(i&1,(i>>1)&1,(i>>2)&1)));
            int[] quads={0,1,3,2, 4,6,7,5, 0,4,5,1, 2,3,7,6, 0,2,6,4, 1,5,7,3};
            for(int q=0;q<24;q+=4){t.AddRange(new[]{o+quads[q],o+quads[q+1],o+quads[q+2],o+quads[q],o+quads[q+2],o+quads[q+3]});}
        }
        static void Quad(List<Vector3> v,List<int> t,Vector3 a,Vector3 b,Vector3 c,Vector3 d){int o=v.Count;v.AddRange(new[]{a,b,c,d});t.AddRange(new[]{o,o+1,o+2,o,o+2,o+3});}

        [Test] public void GrowthTakesTheWholeObjectButNotFloorWallOrNeighbour()
        {
            var v=new List<Vector3>();var t=new List<int>();
            Quad(v,t,new Vector3(-3,0,-3),new Vector3(-3,0,3),new Vector3(3,0,3),new Vector3(3,0,-3));   // floor, triangles 0-1
            Cube(v,t,new Vector3(-.25f,0,-.25f),new Vector3(.5f,.5f,.5f));                                  // target, triangles 2-13
            Cube(v,t,new Vector3(.6f,0,-.25f),new Vector3(.5f,.5f,.5f));                                    // neighbour, 14-25 (not touching)
            Quad(v,t,new Vector3(-3,0,1.5f),new Vector3(-3,3,1.5f),new Vector3(3,3,1.5f),new Vector3(3,0,1.5f)); // wall behind, 26-27
            var tile=new ObjectSelection.Tile{Id="x0_y0",Vertices=v.ToArray(),Triangles=t.ToArray()};
            // Cube faces in order: front (z min), back, bottom, top, left, right; two triangles each, from index 2.
            tile.Seeds.Add(2+0);tile.Seeds.Add(2+1); // the target's front face, as SAM's rays would hit it
            var worldToClip=Camera(new Vector3(0,1,-3),new Vector3(0,.25f,0));
            ObjectSelection.Project(worldToClip,new Vector3(-.3f,.6f,-.3f),out var a,out _);ObjectSelection.Project(worldToClip,new Vector3(.3f,-.05f,-.3f),out var b,out _);
            var box=Rect.MinMaxRect(Mathf.Min(a.x,b.x)-20,Mathf.Min(a.y,b.y)-20,Mathf.Max(a.x,b.x)+20,Mathf.Max(a.y,b.y)+20);
            var request=new ObjectSelection.Request{WorldToClip=worldToClip,Window=box,Near=.5f,Far=5,FloorY=0};
            request.Tiles.Add(tile);
            var result=ObjectSelection.Grow(request);
            var chosen=new HashSet<int>(result.Triangles["x0_y0"]);
            Assert.That(chosen.Count(i=>i>=2&&i<14),Is.EqualTo(10),"all faces of the target except the bottom it stands on");
            Assert.That(chosen.Contains(2+2)||chosen.Contains(2+3),Is.True,"the hidden back face is included");
            Assert.That(chosen.Any(i=>i<2),Is.False,"floor");
            Assert.That(chosen.Any(i=>i>=14&&i<26),Is.False,"neighbour is not connected");
            Assert.That(chosen.Any(i=>i>=26),Is.False,"wall");
            Assert.That(result.WorldBounds.size.y,Is.EqualTo(.5f).Within(1e-3f));
        }

        [Test] public void VolumeCoversTheSurfaceWithAOneCellMarginAndStaysSmall()
        {
            var v=new List<Vector3>();var t=new List<int>();Cube(v,t,Vector3.zero,new Vector3(.5f,.9f,.5f));
            var triangles=t.Select(i=>v[i]).ToList();
            var grid=SelectionVolume.Voxelize(triangles);
            Assert.That(grid.X,Is.LessThanOrEqualTo(SelectionVolume.MaxCells));Assert.That(grid.Voxel,Is.EqualTo(SelectionVolume.MinVoxel));
            byte At(Vector3 p){var c=(p-grid.Min)/grid.Voxel;return grid.Cells[(int)c.x+grid.X*((int)c.y+grid.Y*(int)c.z)];}
            Assert.That(At(new Vector3(.25f,.45f,0)),Is.EqualTo(255),"on a face");
            Assert.That(At(new Vector3(.25f,.45f,-.02f)),Is.GreaterThan(0),"a finer surface 2 cm off still counts");
            Assert.That(At(new Vector3(.25f,.45f,.25f)),Is.EqualTo(0),"the empty inside is not tinted");
            var big=SelectionVolume.Voxelize(new List<Vector3>{Vector3.zero,new Vector3(20,0,0),new Vector3(0,0,20)});
            Assert.That(Mathf.Max(big.X,Mathf.Max(big.Y,big.Z)),Is.LessThanOrEqualTo(SelectionVolume.MaxCells),"a whole wall stays within the grid budget");
        }

        [Test] public void FourMaskDecoderPrefersTheWholeObject()
        {
            // The export check on the CAB Cray photo (tools/sam/export_multimask.py): level 1 is one seat segment.
            Assert.That(SamRunner.ChooseMask(new[]{1755,626,1998,6901},new[]{.654f,.982f,.92f,.874f}),Is.EqualTo(3));
            Assert.That(SamRunner.ChooseMask(new[]{100,600,2000,40000},new[]{.6f,.95f,.9f,.9f}),Is.EqualTo(2),"a level covering most of the image is background");
            Assert.That(SamRunner.ChooseMask(new[]{100,600,2000,9000},new[]{.6f,.95f,.6f,.5f}),Is.EqualTo(1),"low-scored larger levels are not trusted");
            Assert.That(SamRunner.ChooseMask(new[]{5000},new[]{.9f}),Is.EqualTo(0),"single-mask decoder");
        }

        [Test] public void NewAnnotationTypesRoundTripAndUnknownStaysNote()
        {
            Assert.That(new Annotation{type="remove"}.Kind,Is.EqualTo(AnnotationType.Remove));
            Assert.That(new Annotation{type="keep"}.Kind,Is.EqualTo(AnnotationType.Keep));
            Assert.That(new Annotation{type="replace"}.Kind,Is.EqualTo(AnnotationType.Note),"an unknown future type reads as Note");
            Assert.That((int)AnnotationType.Note,Is.EqualTo(3),"stored order of the first four types is unchanged");
        }
    }
}
