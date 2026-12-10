using System.Collections.Generic;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.XR.Hands;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace TwinInspector
{
    /// <summary>One velocity-adaptive filter on the derived ray, before XRI UI and physics queries.</summary>
    [DefaultExecutionOrder(-29984)]
    public sealed class TrackedRayPose : MonoBehaviour
    {
        [SerializeField] Transform source;
        [SerializeField] bool hand;
        [SerializeField, Range(.1f,.9f)] float preparationThreshold=.4f;
        [SerializeField, Range(.05f,.8f)] float rearmThreshold=.3f;
        [SerializeField, Range(.05f,.25f)] float preparationWindow=.15f;
        XRRayInteractor ray;
        XROrigin origin;
        static readonly List<XRHandSubsystem> handSystems=new List<XRHandSubsystem>();
        /// <summary>Hand rays come from the hand joints (see <see cref="BodyRay"/>) rather than the system aim pose.</summary>
        public static bool UseBodyRay=true;
        /// <summary>The last frame's hand ray came from the joints (false: the system aim pose).</summary>
        public bool FromJoints { get; private set; }
        readonly PinchStabilization pinch = new PinchStabilization();
        bool initialized, ready;
        Vector3 previousPosition, filteredPosition;
        Quaternion previousRotation, filteredRotation;
        public bool Hand { get => hand; set => hand=value; }
        public Transform Source { get => source; set => source=value; }
        public float Strength { get; private set; }
        public bool Ready => ready && initialized;
        void Awake() { ray=GetComponent<XRRayInteractor>(); origin=GetComponentInParent<XROrigin>(); }
        void OnEnable() { ResetPose(); }
        void OnDisable() { ResetPose(); }
        void OnApplicationFocus(bool value) { ResetPose(); }
        public void ResetPose() { initialized=ready=false; Strength=0; pinch.Reset(); }
        void Update()
        {
            // Application.isFocused, not a flag kept by OnApplicationFocus: the hand objects are inactive while the headset is off
            // the head, so they miss the "focus regained" message and the ray would stay off until the app restarts.
            if(!source || !source.gameObject.activeInHierarchy || !ray || !ray.enabled || !Application.isFocused) { ResetPose(); return; }
            // The sample's value reader forwards continuous pinch strength; for hands it is rescaled to the headset's range.
            Strength=hand ? InputRouter.HandPinch(ray.selectInput.ReadValue()) : Mathf.Clamp01(ray.selectInput.ReadValue());
            bool held=ray.selectInput.ReadIsPerformed() || ray.uiPressInput.ReadIsPerformed();
            if(!held && Strength<.3f) ready=true; // Never synthesize a press when tracking returns mid-pinch.
            var position=source.position; var rotation=source.rotation;
            FromJoints=hand && UseBodyRay && TryJointRay(out position,out rotation);
            if(!FromJoints) { position=source.position; rotation=source.rotation; }
            float dt=Mathf.Clamp(Time.unscaledDeltaTime,.001f,.05f);
            if(!initialized)
            { filteredPosition=previousPosition=position; filteredRotation=previousRotation=rotation; initialized=true; }
            float angularSpeed=Quaternion.Angle(previousRotation,rotation)/dt;
            float speed=Vector3.Distance(previousPosition,position)/dt;
            pinch.Threshold=preparationThreshold; pinch.Rearm=Mathf.Min(rearmThreshold,preparationThreshold-.01f); pinch.Window=preparationWindow;
            float damping=pinch.Step(Strength,held,ready,Time.unscaledTime);
            float positionRate=18+Mathf.Min(speed*80,120);
            float rotationRate=(18+Mathf.Min(angularSpeed*.65f,140))*damping;
            filteredPosition=Vector3.Lerp(filteredPosition,position,1-Mathf.Exp(-positionRate*dt));
            filteredRotation=Quaternion.Slerp(filteredRotation,rotation,1-Mathf.Exp(-rotationRate*dt));
            transform.SetPositionAndRotation(filteredPosition,filteredRotation);
            previousPosition=position; previousRotation=rotation;
        }
        /// <summary>The hand ray from the tracked joints: it starts at the pinch point (between thumb and index tips) and runs from
        /// an estimated shoulder through the knuckles. The system aim pose did not follow the hand on the headset (Dec 3 log:
        /// 50-110° to the side; field test: fixed in one direction from the fingertip), so it is only the fallback.</summary>
        bool TryJointRay(out Vector3 position,out Quaternion rotation)
        {
            position=default; rotation=Quaternion.identity;
            if(!ray || ray.handedness==UnityEngine.XR.Interaction.Toolkit.Interactors.InteractorHandedness.None) return false;
            bool left=ray.handedness==UnityEngine.XR.Interaction.Toolkit.Interactors.InteractorHandedness.Left;
            if(!origin) origin=GetComponentInParent<XROrigin>();
            var camera=origin && origin.Camera ? origin.Camera.transform : Camera.main ? Camera.main.transform : null;
            var space=origin && origin.CameraFloorOffsetObject ? origin.CameraFloorOffsetObject.transform : camera ? camera.parent : null;
            if(!camera || !space) return false;
            SubsystemManager.GetSubsystems(handSystems);
            foreach(var system in handSystems)
            {
                var hand=left?system.leftHand:system.rightHand;
                if(!system.running || !hand.isTracked) continue;
                if(!hand.GetJoint(XRHandJointID.ThumbTip).TryGetPose(out var thumbTip) || !hand.GetJoint(XRHandJointID.IndexTip).TryGetPose(out var indexTip)
                   || !hand.GetJoint(XRHandJointID.IndexProximal).TryGetPose(out var indexKnuckle) || !hand.GetJoint(XRHandJointID.ThumbProximal).TryGetPose(out var thumbKnuckle)) continue;
                var pinch=space.TransformPoint((thumbTip.position+indexTip.position)*.5f);
                var knuckles=space.TransformPoint((indexKnuckle.position+thumbKnuckle.position)*.5f);
                return BodyRay(camera.position,camera.forward,left,knuckles,pinch,out position,out rotation);
            }
            return false;
        }
        /// <summary>A ray from an estimated shoulder (25 cm below and 18 cm beside the head, turned with the head's heading)
        /// through <paramref name="knuckles"/>, starting at <paramref name="pinch"/>. False when the hand is not in front of the
        /// shoulder (too close to give a direction).</summary>
        public static bool BodyRay(Vector3 head,Vector3 headForward,bool left,Vector3 knuckles,Vector3 pinch,out Vector3 position,out Quaternion rotation)
        {
            var flat=Vector3.ProjectOnPlane(headForward,Vector3.up); if(flat.sqrMagnitude<1e-4f) flat=Vector3.forward; flat.Normalize();
            var shoulder=head-Vector3.up*.25f+Vector3.Cross(Vector3.up,flat)*(left?-.18f:.18f);
            var direction=knuckles-shoulder;
            position=pinch; rotation=Quaternion.identity;
            if(direction.sqrMagnitude<.01f) return false;
            rotation=Quaternion.LookRotation(direction.normalized,Vector3.up);
            return true;
        }
    }
}
