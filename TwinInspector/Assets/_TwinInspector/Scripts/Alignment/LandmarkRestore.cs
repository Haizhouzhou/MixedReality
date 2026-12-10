using System;
using UnityEngine;

namespace TwinInspector
{
    /// <summary>Two marks on the floor, saved in twin coordinates while the alignment is good (operator setup).</summary>
    [Serializable] public sealed class LandmarkDocument
    {
        public string schema = "twin-landmarks/1", space, recorded_utc;
        public float[] a_twin, b_twin;
    }

    /// <summary>
    /// Demo day: after an app or headset restart the saved JSON pose is only right when the app starts where it was saved, and
    /// persistent anchors often fail on this headset. Instead the operator records two marks on the floor (tape crosses or
    /// brick joints 1.5-2.5 m in front of the mat, at least 1.5 m apart) once the twin is aligned, and later pinches the same
    /// two marks in the same order: yaw, position and height follow from them in a few seconds, without a new scan.
    /// </summary>
    public sealed class LandmarkRestore : MonoBehaviour
    {
        public enum Step { Idle, RecordA, RecordB, RestoreA, RestoreB }
        /// <summary>Marks closer than this are too short a baseline for the yaw (1 cm off at 1 m is 0.6°).</summary>
        public const float MinSpacingM = 1;
        /// <summary>The two marks pinched to restore must be as far apart as when recorded, within this, or they are not the same marks.</summary>
        public const float SpacingToleranceM = .06f;
        AppBootstrap app; string path; LandmarkDocument saved;
        Vector3 first; GameObject markA, markB;
        public Step Current { get; private set; }
        public bool HasSaved => saved != null;
        /// <summary>The last outcome as a string key (Strings), for the operator page.</summary>
        public string Status { get; private set; } = "";
        public event Action Changed;

        public void Initialize(AppBootstrap application)
        {
            app = application;
            path = TwinPaths.SaveFile("alignment", app.Space.Storage + "-landmarks");
            saved = JsonStore.Read<LandmarkDocument>(path);
            if (saved != null && (saved.schema != "twin-landmarks/1" || saved.space != app.Space.Storage || saved.a_twin?.Length != 3 || saved.b_twin?.Length != 3)) saved = null;
            Status = saved != null ? "operator.landmarks.saved" : "operator.landmarks.none";
        }

        public void BeginRecord() { Current = Step.RecordA; Status = "operator.landmarks.pinchA"; ClearMarks(); Changed?.Invoke(); }
        public void BeginRestore()
        {
            if (saved == null) { Status = "operator.landmarks.none"; Changed?.Invoke(); return; }
            Current = Step.RestoreA; Status = "operator.landmarks.pinchA"; ClearMarks(); Changed?.Invoke();
        }
        public void Cancel() { if (Current == Step.Idle) return; Current = Step.Idle; ClearMarks(); Status = saved != null ? "operator.landmarks.saved" : "operator.landmarks.none"; Changed?.Invoke(); }

        void LateUpdate()
        {
            if (Current == Step.Idle || !app || !app.Ready || !app.Input || app.Input.OverUI) return;
            if (!app.Input.Pressed || !FloorPoint(app.Input.Aim, out var point)) return;
            if (!app.Input.ConsumePress()) return;
            app.Feedback?.Confirm();
            switch (Current)
            {
                case Step.RecordA: case Step.RestoreA:
                    first = point; markA = Mark(point); Current = Current == Step.RecordA ? Step.RecordB : Step.RestoreB; Status = "operator.landmarks.pinchB"; break;
                case Step.RecordB:
                    markB = Mark(point);
                    if (Flat(point - first) < MinSpacingM) { Status = "operator.landmarks.tooClose"; Current = Step.RecordA; ClearMarks(); break; }
                    saved = new LandmarkDocument { space = app.Space.Storage, recorded_utc = DateTime.UtcNow.ToString("O"), a_twin = TwinRoot.Array(app.Root.WorldToTwin(first)), b_twin = TwinRoot.Array(app.Root.WorldToTwin(point)) };
                    JsonStore.Write(path, saved);
                    DevLog.Write(FormattableString.Invariant($"Floor marks recorded: a={first:F3} b={point:F3} apart={Flat(point - first):F2}m twin a={app.Root.WorldToTwin(first):F3} b={app.Root.WorldToTwin(point):F3}"));
                    Current = Step.Idle; Status = "operator.landmarks.recorded"; break;
                case Step.RestoreB:
                    markB = Mark(point); Current = Step.Idle;
                    var a = app.Root.ToLocal(TwinRoot.Vector(saved.a_twin)); var b = app.Root.ToLocal(TwinRoot.Vector(saved.b_twin));
                    float expected = Flat(b - a), found = Flat(point - first);
                    if (Mathf.Abs(expected - found) > SpacingToleranceM)
                    {
                        DevLog.Write(FormattableString.Invariant($"Floor marks not restored: {found:F2} m apart, recorded {expected:F2} m"));
                        Status = "operator.landmarks.mismatch"; ClearMarks(); break;
                    }
                    var before = app.Root.transform.position; var beforeYaw = app.Root.transform.eulerAngles.y;
                    app.Anchors.Detach();
                    var (position, rotation) = Solve(a, b, first, point);
                    app.Root.transform.SetPositionAndRotation(position, rotation);
                    DevLog.Write(FormattableString.Invariant($"Floor marks restored: moved {Vector3.Distance(before, position):F3} m, turned {Mathf.DeltaAngle(beforeYaw, rotation.eulerAngles.y):F2}°, spacing {found:F3}/{expected:F3} m"));
                    Status = "operator.landmarks.restored"; break;
            }
            Changed?.Invoke();
        }

        /// <summary>
        /// The twin root pose (yaw only, as every alignment here) that puts two points given in the root's own frame,
        /// <paramref name="aLocal"/> and <paramref name="bLocal"/>, onto <paramref name="aWorld"/> and <paramref name="bWorld"/>:
        /// the yaw turns the line between them onto the line seen now, the midpoints meet (the mean of two sightings), and the
        /// height is the mean of both.
        /// </summary>
        public static (Vector3 position, Quaternion rotation) Solve(Vector3 aLocal, Vector3 bLocal, Vector3 aWorld, Vector3 bWorld)
        {
            float before = Mathf.Atan2(bLocal.x - aLocal.x, bLocal.z - aLocal.z), after = Mathf.Atan2(bWorld.x - aWorld.x, bWorld.z - aWorld.z);
            var rotation = Quaternion.Euler(0, (after - before) * Mathf.Rad2Deg, 0);
            var position = (aWorld + bWorld) * .5f - rotation * ((aLocal + bLocal) * .5f);
            return (position, rotation);
        }

        static float Flat(Vector3 v) => new Vector2(v.x, v.z).magnitude;

        /// <summary>The floor where the ray points: the headset's scene mesh, else the tracked floor plane.</summary>
        bool FloorPoint(Ray ray, out Vector3 point)
        {
            point = default;
            if (Physics.Raycast(ray, out var hit, 8, 1 << 9, QueryTriggerInteraction.Ignore) && hit.normal.y > .8f) { point = hit.point; return true; }
            float floor = TrackingSpace.FloorHeight(app.Origin);
            if (float.IsNaN(floor) || ray.direction.y > -.05f) return false;
            float t = (floor - ray.origin.y) / ray.direction.y; if (t <= 0 || t > 8) return false;
            point = ray.origin + ray.direction * t; return true;
        }

        GameObject Mark(Vector3 point)
        {
            var mark = GameObject.CreatePrimitive(PrimitiveType.Cylinder); mark.name = "Floor mark";
            Destroy(mark.GetComponent<Collider>());
            mark.transform.SetPositionAndRotation(point + Vector3.up * .005f, Quaternion.identity); mark.transform.localScale = new Vector3(.06f, .005f, .06f);
            var renderer = mark.GetComponent<MeshRenderer>(); renderer.sharedMaterial = app.Tokens.InkMaterial; renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return mark;
        }
        void ClearMarks() { if (markA) Destroy(markA); if (markB) Destroy(markB); markA = markB = null; }
        void OnDestroy() => ClearMarks();
    }
}
