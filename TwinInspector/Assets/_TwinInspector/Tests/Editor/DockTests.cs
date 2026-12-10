using NUnit.Framework;
using UnityEngine;

namespace TwinInspector.Tests
{
    public class DockTests
    {
        [Test] public void AWideDockRestsBesideTheLineOfSight()
        {
            float half=DockPlacement.HalfAngle(.375f,.6f); // the 0.75 m strip at 0.6 m
            Assert.That(half,Is.EqualTo(32).Within(.5f));
            float rest=DockPlacement.RestYaw(30,half);
            Assert.That(rest-half,Is.EqualTo(DockPlacement.EdgeMargin).Within(1e-3f),"inner edge keeps the margin from the centre of view");
            Assert.That(DockPlacement.RestYaw(-30,half),Is.EqualTo(-rest).Within(1e-3f),"a negative saved angle puts it on the left");
            Assert.That(DockPlacement.RestYaw(40,5),Is.EqualTo(40),"a narrow dock keeps the saved angle");
            Assert.That(Mathf.Abs(rest),Is.GreaterThanOrEqualTo(half),"the dock never covers the centre of view at rest");
        }

        [Test] public void DockComesBackOnlyWhenTheHeadHasClearlyTurned()
        {
            float half=32, rest=DockPlacement.RestYaw(30,half); // 37°
            Assert.That(DockPlacement.OutOfPlace(rest,rest,half),Is.False,"at rest");
            Assert.That(DockPlacement.OutOfPlace(rest-37,rest,half),Is.False,"looking straight at it");
            Assert.That(DockPlacement.OutOfPlace(rest-60,rest,half),Is.False,"looking at its far end");
            Assert.That(DockPlacement.OutOfPlace(rest-75,rest,half),Is.True,"turned past it: it would be on the wrong side");
            Assert.That(DockPlacement.OutOfPlace(rest+25,rest,half),Is.False,"a glance the other way");
            Assert.That(DockPlacement.OutOfPlace(rest+35,rest,half),Is.True,"turned away: it would leave the view");
            Assert.That(DockPlacement.OutOfPlace(-rest-35,-rest,half),Is.True,"the same on the left side");
        }

        [Test] public void DockStaysStillUntilTheViewerStepsAwayAndSettlesWhenTheyStop()
        {
            var settled=new Vector3(0,1.6f,0);
            Assert.That(DockPlacement.Stepped(settled,settled+new Vector3(.1f,.05f,-.15f)),Is.False,"leaning, head bob");
            Assert.That(DockPlacement.Stepped(settled,settled+new Vector3(.4f,0,0)),Is.True,"a step");
            Assert.That(DockPlacement.Stepped(settled,settled+Vector3.down*.3f),Is.True,"sitting down");
            Assert.That(DockPlacement.Arrived(.05f,5,.01f,.5f),Is.True);
            Assert.That(DockPlacement.Arrived(.5f,5,.01f,.5f),Is.False,"still walking");
            Assert.That(DockPlacement.Arrived(.05f,5,.1f,.5f),Is.False,"not there yet");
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

        [Test] public void BothIsTheDefaultInput()
        {
            Assert.That(InteractionPreferences.DefaultPress,Is.EqualTo(InteractionPreferences.PressMode.Both));
        }
    }
}
