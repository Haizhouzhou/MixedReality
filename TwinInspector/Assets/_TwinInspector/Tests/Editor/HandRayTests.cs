using NUnit.Framework;
using UnityEngine;

namespace TwinInspector.Tests
{
    public sealed class HandRayTests
    {
        [Test] public void RayStartsAtThePinchAndPointsAwayFromTheBodyThroughTheHand()
        {
            var head=new Vector3(0,1.6f,0); var knuckles=new Vector3(.25f,1.25f,.45f); var pinch=knuckles+new Vector3(0,0,.05f);
            Assert.That(TrackedRayPose.BodyRay(head,Vector3.forward,false,knuckles,pinch,out var position,out var rotation),Is.True);
            Assert.That(Vector3.Distance(position,pinch),Is.LessThan(1e-4f));
            var direction=rotation*Vector3.forward;
            Assert.That(direction.z,Is.GreaterThan(.9f),"forward, not back toward the viewer: "+direction);
            var shoulder=new Vector3(.18f,1.35f,0);
            Assert.That(Vector3.Angle(direction,knuckles-shoulder),Is.LessThan(.1f));
        }

        [Test] public void RayFollowsTheHandWhenItMovesSideways()
        {
            var head=new Vector3(0,1.6f,0);
            TrackedRayPose.BodyRay(head,Vector3.forward,false,new Vector3(.6f,1.3f,.3f),new Vector3(.62f,1.3f,.33f),out _,out var right);
            TrackedRayPose.BodyRay(head,Vector3.forward,false,new Vector3(-.1f,1.3f,.4f),new Vector3(-.1f,1.3f,.45f),out _,out var left);
            Assert.That((right*Vector3.forward).x,Is.GreaterThan(.5f));
            Assert.That((left*Vector3.forward).x,Is.LessThan(0));
        }

        [Test] public void HandAtTheShoulderGivesNoRay()
            => Assert.That(TrackedRayPose.BodyRay(new Vector3(0,1.6f,0),Vector3.forward,true,new Vector3(-.18f,1.35f,.02f),Vector3.zero,out _,out _),Is.False);
    }
}
