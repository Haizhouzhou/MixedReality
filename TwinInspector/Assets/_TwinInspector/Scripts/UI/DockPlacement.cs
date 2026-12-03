using UnityEngine;
namespace TwinInspector
{
    /// <summary>Body-relative dock pose and auto-hide rules, kept free of scene state for tests.</summary>
    public static class DockPlacement
    {
        public const float HideDelay=2, FadeSeconds=.5f, LookCone=25;

        /// <summary>Side-panel follow (Dec 3, second version). The dock is still most of the time: at rest it is fixed in the
        /// room, so breathing, head bob, leaning and glances do not move it at all (the first version followed the head
        /// continuously inside a small hold zone and still looked restless). It rests beside the line of sight, never across
        /// it: its inner edge stays at least EdgeMargin degrees from the centre of view, so a wide strip sits further out than
        /// the saved sideways angle. It sets off only when
        /// - the viewer has stepped more than StepDistance (or StepHeight up or down) from where it last settled,
        /// - the head has turned away from it by more than TurnAwayLimit degrees (it was heading out of view, or behind),
        /// - the head has turned past its far edge, so it would sit on the wrong side, or
        /// - it has covered the centre of view for CenterGrace seconds while nobody used it (looking past it, not at it).
        /// Using it (a hand ray on a panel, a press, a palm summon) lets it stay in the middle for EngagedSeconds.
        /// Once moving it follows the head smoothly (walking included) and settles again once the viewer stands still and
        /// it has arrived beside them.</summary>
        public const float EdgeMargin=5, LookPad=5, TurnAwayLimit=30, CenterGrace=1.5f, EngagedSeconds=6, SettleTurnSpeed=25;
        public const float StepDistance=.35f, StepHeight=.2f, StillSpeed=.15f, ArriveDistance=.02f, ArriveAngle=1;
        public const float FollowSeconds=.3f, YawSeconds=.3f, JumpDistance=1.5f;

        /// <summary>True when the viewer has stepped far enough from where the dock settled that it should come along.</summary>
        public static bool Stepped(Vector3 settledHead,Vector3 head)
            => new Vector2(head.x-settledHead.x,head.z-settledHead.z).magnitude>StepDistance || Mathf.Abs(head.y-settledHead.y)>StepHeight;

        /// <summary>True once the moving dock may settle: the viewer stands still and the dock has reached its place.</summary>
        public static bool Arrived(float headSpeed,float headYawSpeed,float distanceToPlace,float angleToPlace)
            => headSpeed<StillSpeed && headYawSpeed<SettleTurnSpeed && distanceToPlace<ArriveDistance && angleToPlace<ArriveAngle;

        /// <summary>Half the dock's angular width, in degrees, seen from <paramref name="distance"/>.</summary>
        public static float HalfAngle(float halfWidth,float distance) => Mathf.Atan2(halfWidth,Mathf.Max(distance,.05f))*Mathf.Rad2Deg;

        /// <summary>Signed rest angle of the dock centre from the body direction (positive right): the saved angle, or further
        /// out when the dock is too wide to keep EdgeMargin from the centre of view there. The saved angle's sign picks the side.</summary>
        public static float RestYaw(float savedYaw,float halfAngle)
        {
            float side=savedYaw<0?-1:1;
            return side*Mathf.Max(Mathf.Abs(savedYaw),halfAngle+EdgeMargin);
        }

        /// <summary>True when the dock covers the centre of view; <paramref name="dockAngle"/> is the dock centre's signed angle from the head direction.</summary>
        public static bool CoversCentre(float dockAngle,float halfAngle) => Mathf.Abs(dockAngle)<halfAngle;

        /// <summary>True when the head has turned so far that the dock must come back beside it: past its far edge, or away from it.</summary>
        public static bool OutOfPlace(float dockAngle,float restYaw,float halfAngle)
        {
            float toward=(restYaw<0?-1:1)*dockAngle; // positive: on the dock's own side of the line of sight
            float restInner=Mathf.Abs(restYaw)-halfAngle;
            return toward+halfAngle<-LookPad || toward-halfAngle>restInner+TurnAwayLimit;
        }

        public static Vector3 Home(Vector3 head,float bodyYaw,float distance,float yaw,float height)
            => head+Quaternion.Euler(0,bodyYaw+yaw,0)*Vector3.forward*distance+Vector3.up*height;

        /// <summary>Upright, facing the viewer horizontally.</summary>
        public static Quaternion Facing(Vector3 head,Vector3 dock)
        {
            var away=Vector3.ProjectOnPlane(dock-head,Vector3.up);
            return Quaternion.LookRotation(away.sqrMagnitude>.0001f?away.normalized:Vector3.forward,Vector3.up);
        }

        /// <summary>An unpinned dock starts fading once nobody has raised a palm, looked at or used it for HideDelay seconds.</summary>
        public static bool ShouldHide(bool pinned,bool palmUp,bool looking,bool busy,float idleSeconds)
            => !pinned&&!palmUp&&!looking&&!busy&&idleSeconds>=HideDelay;

        public static bool Looking(Vector3 head,Vector3 forward,Vector3 dock,float cone=LookCone)
            => Vector3.Angle(forward,dock-head)<=cone;
    }
}
