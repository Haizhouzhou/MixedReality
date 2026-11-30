using NUnit.Framework;
using UnityEngine;

namespace TwinInspector.Tests
{
    public class DockTests
    {
        [Test] public void GlancingKeepsBodyDirectionTurningBringsItAlong()
        {
            Assert.That(DockPlacement.FollowBodyYaw(0,30),Is.EqualTo(0),"looking at a right-front dock must not push it away");
            Assert.That(DockPlacement.FollowBodyYaw(0,90),Is.EqualTo(55).Within(1e-4f),"turning trails by the dead zone");
            Assert.That(Mathf.DeltaAngle(DockPlacement.FollowBodyYaw(10,-80),-45),Is.EqualTo(0).Within(1e-4f));
            Assert.That(Mathf.DeltaAngle(DockPlacement.FollowBodyYaw(170,-150),175),Is.EqualTo(0).Within(1e-4f),"wraps across 180°");
        }

        [Test] public void HomeIsRightFrontAtTheSavedOffsetAndFacesTheViewer()
        {
            var head=new Vector3(1,1.6f,2);
            var home=DockPlacement.Home(head,0,.55f,20,-.22f);
            Assert.That(home.x,Is.GreaterThan(head.x),"positive yaw is to the right");
            Assert.That(Vector3.Distance(new Vector3(home.x,0,home.z),new Vector3(head.x,0,head.z)),Is.EqualTo(.55f).Within(1e-4f));
            Assert.That(home.y,Is.EqualTo(1.38f).Within(1e-4f));
            var facing=DockPlacement.Facing(head,home)*Vector3.forward;
            Assert.That(Vector3.Angle(facing,Vector3.ProjectOnPlane(home-head,Vector3.up)),Is.LessThan(.01f));
            Assert.That(Vector3.Angle(DockPlacement.Facing(head,home)*Vector3.up,Vector3.up),Is.LessThan(.01f),"stays upright");
        }

        [Test] public void DockStaysWithinReachAndResetsToFirstRun()
        {
            float distance=InteractionPreferences.DockDistance,yaw=InteractionPreferences.DockYaw,height=InteractionPreferences.DockHeight;
            bool palm=InteractionPreferences.PalmSummon,pinned=InteractionPreferences.DockPinnedSetting;
            try
            {
                InteractionPreferences.DockDistance=.9f; Assert.That(InteractionPreferences.DockDistance,Is.EqualTo(.6f));
                PlayerPrefs.SetFloat("TwinInspector.dockDistance",.9f); Assert.That(InteractionPreferences.DockDistance,Is.EqualTo(.6f),"a value saved by an older version");
                InteractionPreferences.DockDistance=.45f; InteractionPreferences.DockYaw=-20; InteractionPreferences.DockHeight=.1f; InteractionPreferences.PalmSummon=false; InteractionPreferences.DockPinnedSetting=false;
                InteractionPreferences.ResetDock();
                Assert.That(InteractionPreferences.DockDistance,Is.EqualTo(InteractionPreferences.DefaultDockDistance));
                Assert.That(InteractionPreferences.DockYaw,Is.EqualTo(InteractionPreferences.DefaultDockYaw));
                Assert.That(InteractionPreferences.DockHeight,Is.EqualTo(InteractionPreferences.DefaultDockHeight));
                Assert.That(InteractionPreferences.PalmSummon,Is.True); Assert.That(InteractionPreferences.DockPinnedSetting,Is.True);
            }
            finally
            {
                InteractionPreferences.DockDistance=distance; InteractionPreferences.DockYaw=yaw; InteractionPreferences.DockHeight=height;
                InteractionPreferences.PalmSummon=palm; InteractionPreferences.DockPinnedSetting=pinned;
            }
        }

        [Test] public void DockFollowsLazily()
        {
            Assert.That(DockPlacement.ShouldGlide(false,.2f,10),Is.False,"small head movements leave it in place");
            Assert.That(DockPlacement.ShouldGlide(false,.3f,0),Is.True,"a step away starts the glide");
            Assert.That(DockPlacement.ShouldGlide(false,0,20),Is.True,"so does a turn");
            Assert.That(DockPlacement.ShouldGlide(true,.1f,0),Is.True,"a glide continues until it has arrived");
            Assert.That(DockPlacement.ShouldGlide(true,.005f,.5f),Is.False);
            Assert.That(DockPlacement.MayMove(1,5),Is.False,"walking: it waits in the room");
            Assert.That(DockPlacement.MayMove(.1f,.2f),Is.False,"just stopped: not yet");
            Assert.That(DockPlacement.MayMove(.1f,.5f),Is.True,"standing still: it comes along");
        }

        [Test] public void OnlyAnIdleUnpinnedDockHides()
        {
            Assert.That(DockPlacement.ShouldHide(false,false,false,false,2.1f),Is.True);
            Assert.That(DockPlacement.ShouldHide(false,false,false,false,1.9f),Is.False,"waits two seconds");
            Assert.That(DockPlacement.ShouldHide(true,false,false,false,10),Is.False,"pinned");
            Assert.That(DockPlacement.ShouldHide(false,true,false,false,10),Is.False,"palm still up");
            Assert.That(DockPlacement.ShouldHide(false,false,true,false,10),Is.False,"being looked at");
            Assert.That(DockPlacement.ShouldHide(false,false,false,true,10),Is.False,"in use");
            Assert.That(DockPlacement.Looking(Vector3.zero,Vector3.forward,new Vector3(.2f,0,1)),Is.True);
            Assert.That(DockPlacement.Looking(Vector3.zero,Vector3.forward,new Vector3(1,0,1)),Is.False);
        }

        [Test] public void PinCannotBeReleasedWithoutThePalmGesture()
        {
            bool palm=InteractionPreferences.PalmSummon, pinned=InteractionPreferences.DockPinnedSetting;
            try
            {
                InteractionPreferences.DockPinnedSetting=false;
                InteractionPreferences.PalmSummon=true; Assert.That(InteractionPreferences.DockPinned,Is.False);
                InteractionPreferences.PalmSummon=false; Assert.That(InteractionPreferences.DockPinned,Is.True);
            }
            finally { InteractionPreferences.PalmSummon=palm; InteractionPreferences.DockPinnedSetting=pinned; }
        }

        [Test] public void MenuPositionChangesAreSmallerThanTheLazyFollowDeadZone()
        {
            // Why the Menu position page must force a glide: the whole distance range never leaves the dead zone on its own.
            float range=InteractionPreferences.MaxDockDistance-InteractionPreferences.MinDockDistance;
            Assert.That(DockPlacement.ShouldGlide(false,range,0),Is.False);
            Assert.That(DockPlacement.ShouldGlide(true,range,0),Is.True,"a forced glide continues until the dock has arrived");
        }

        [Test] public void TapIgnoresAQuickSecondPressButPinchDoesNot()
        {
            try
            {
                PressGuard.Reset();
                Assert.That(PressGuard.Accept(10,true),Is.True);
                Assert.That(PressGuard.Accept(10.2f,true),Is.False,"fingertip bounce");
                Assert.That(PressGuard.Accept(10.2f+PressGuard.RepeatSeconds,true),Is.True);
                PressGuard.Reset();
                Assert.That(PressGuard.Accept(20,false),Is.True);
                Assert.That(PressGuard.Accept(20.1f,false),Is.True,"pinch presses stay quick");
            }
            finally { PressGuard.Reset(); }
        }

        [Test] public void FingertipTapIsTheDefaultInput()
        {
            Assert.That(InteractionPreferences.DefaultPress,Is.EqualTo(InteractionPreferences.PressMode.Tap));
        }
    }
}
