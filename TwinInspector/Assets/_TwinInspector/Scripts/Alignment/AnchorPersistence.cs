using System;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

namespace TwinInspector
{
    /// <summary>Restores spatial anchors when supported, with an explicit JSON fallback.</summary>
    public sealed class AnchorPersistence : MonoBehaviour
    {
        TwinRoot root;
        ARAnchorManager manager;
        string scan, path;
        ARAnchor active;
        bool following, saving;
        bool inspectionSuspended;
        public void SuspendForRoaming(bool value) { inspectionSuspended=value; if(!value && following) Follow(); }
        AlignmentState state;
        public string Status { get; private set; } = "Not aligned";
        /// <summary>True when a saved persistent anchor was found and tracked at start-up, so the twin is placed in the room.</summary>
        public bool PersistentRestored { get; private set; }
        /// <summary>How the twin was last placed: "auto" (with <see cref="FitRmsM"/> and <see cref="FitInliers"/>), "marks", or
        /// empty (another way, or not known). Kept with the saved alignment, so the demo's Align step can name it after a restart.</summary>
        public string FitMethod { get; private set; } = "";
        public float FitRmsM { get; private set; }
        public float FitInliers { get; private set; }
        /// <summary>The twin was moved by hand (fine steps, drag, floor snap) after <see cref="FitMethod"/> placed it.</summary>
        public bool FitAdjusted { get; private set; }

        /// <summary>Called by Auto align (on Confirm) and Floor marks (on Restore) right after they place the twin.</summary>
        public void NoteFit(string method, float rmsM = 0, float inliers = 0) { FitMethod = method ?? ""; FitRmsM = rmsM; FitInliers = inliers; FitAdjusted = false; }

        public void Initialize(TwinRoot twin, ARAnchorManager anchors, string scanId)
        { root = twin; manager = anchors; scan = scanId; path = TwinPaths.SaveFile("alignment", scan); }

        public async Task RestoreAsync()
        {
            state = JsonStore.Read<AlignmentState>(path);
            if (state == null || state.scan != scan || state.schema != "twin-alignment/1") return;
            ApplyFallback(state);
            FitMethod = state.fit_method ?? ""; FitRmsM = state.fit_rms_m; FitInliers = state.fit_inliers; FitAdjusted = state.fit_adjusted;
            Status = "JSON pose restored · check alignment";
            if (Application.isEditor || manager?.subsystem == null || !manager.descriptor.supportsLoadAnchor || !Guid.TryParse(state.anchor_id, out var id))
            { DevLog.Write(Status); return; }
            try
            {
                var result = await manager.TryLoadAnchorAsync(new SerializableGuid(id));
                if (result.status.IsSuccess() && result.value)
                {
                    active = result.value;
                    float deadline = Time.realtimeSinceStartup + 12;
                    while (active && active.trackingState != TrackingState.Tracking && Time.realtimeSinceStartup < deadline) await Task.Yield();
                    if (active && active.trackingState == TrackingState.Tracking)
                    { following = true; Follow(); Status = "Persistent anchor restored"; PersistentRestored = true; }
                }
            }
            catch (Exception error) { DevLog.Write("Anchor restore: " + error.Message); }
            DevLog.Write(Status);
        }

        void ApplyFallback(AlignmentState saved)
        {
            if (saved.position_world?.Length != 3 || saved.rotation_world_xyzw?.Length != 4) return;
            var q = saved.rotation_world_xyzw;
            root.transform.SetPositionAndRotation(TwinRoot.Vector(saved.position_world), Quaternion.Euler(0, new Quaternion(q[0], q[1], q[2], q[3]).eulerAngles.y, 0));
        }

        /// <summary>Every alignment move starts here: the twin no longer follows the anchor, and a fit noted before is now
        /// adjusted (Auto align and Floor marks note theirs again right after their move).</summary>
        public void Detach() { following = false; FitAdjusted = true; }

        public async Task SaveAsync()
        {
            if (saving) return;
            saving = true;
            following = false;
            try
            {
                var pose = new Pose(root.transform.position, Quaternion.Euler(0, root.transform.eulerAngles.y, 0));
                var previousId = state?.anchor_id;
                var previousAnchor = active;
                state = new AlignmentState { scan = scan, position_world = TwinRoot.Array(pose.position), rotation_world_xyzw = new[] { pose.rotation.x, pose.rotation.y, pose.rotation.z, pose.rotation.w }, updated_utc = DateTime.UtcNow.ToString("O"), anchor_id = "",
                    fit_method = FitMethod, fit_rms_m = FitRmsM, fit_inliers = FitInliers, fit_adjusted = FitAdjusted };
                // Save first: permission/runtime failures still retain a usable fallback.
                JsonStore.Write(path, state);
                Status = "Alignment saved · JSON fallback";
                if (!Application.isEditor)
                    DevLog.Write("Anchor save: manager=" + (manager ? (manager.enabled ? "enabled" : "disabled") : "none")
                        + " subsystem=" + (manager?.subsystem != null ? manager.subsystem.running ? "running" : "stopped" : "none")
                        + (manager?.subsystem != null ? " supportsSave=" + manager.descriptor.supportsSaveAnchor + " supportsLoad=" + manager.descriptor.supportsLoadAnchor + " supportsErase=" + manager.descriptor.supportsEraseAnchor : ""));
                if (!Application.isEditor && manager?.subsystem != null && manager.descriptor.supportsSaveAnchor)
                {
                    var created = await manager.TryAddAnchorAsync(pose);
                    DevLog.Write("Anchor save: add status=" + created.status + " anchor=" + (created.value ? created.value.trackingState.ToString() : "none"));
                    if (created.status.IsSuccess() && created.value)
                    {
                        active = created.value;
                        var saved = await manager.TrySaveAnchorAsync(active);
                        DevLog.Write("Anchor save: save status=" + saved.status);
                        if (!saved.status.IsSuccess()) { manager.TryRemoveAnchor(active); active = previousAnchor; }
                        if (saved.status.IsSuccess())
                        {
                            state.anchor_id = saved.value.guid.ToString();
                            JsonStore.Write(path, state);
                            following = true; Status = "Persistent anchor saved";
                            if (Guid.TryParse(previousId, out var oldId) && previousId != state.anchor_id && manager.descriptor.supportsEraseAnchor)
                                await manager.TryEraseAnchorAsync(new SerializableGuid(oldId));
                        }
                        if (previousAnchor && previousAnchor != active) manager.TryRemoveAnchor(previousAnchor);
                    }
                }
                DevLog.Write(Status);
            }
            catch (Exception error) { Status = "Saved locally · anchor unavailable"; DevLog.Write(Status + ": " + error.Message); }
            finally { saving = false; }
        }

        /// <summary>Removes the saved pose and persistent anchor, so the space starts unaligned; the twin stays where it is.</summary>
        public async Task ForgetAsync()
        {
            if (saving) return;
            saving = true;
            following = false;
            var previousId = state?.anchor_id; var previousAnchor = active;
            state = null; active = null; FitMethod = ""; FitRmsM = 0; FitInliers = 0; FitAdjusted = false;
            try
            {
                foreach (var suffix in new[] { "", ".bak", ".pending" }) if (File.Exists(path + suffix)) File.Delete(path + suffix);
                Status = "Not aligned";
                if (!Application.isEditor && manager?.subsystem != null)
                {
                    if (previousAnchor) manager.TryRemoveAnchor(previousAnchor);
                    if (Guid.TryParse(previousId, out var id) && manager.descriptor.supportsEraseAnchor) await manager.TryEraseAnchorAsync(new SerializableGuid(id));
                }
                DevLog.Write("Alignment forgotten");
            }
            catch (Exception error) { DevLog.Write("Forget alignment: " + error.Message); }
            finally { saving = false; }
        }

        void Follow()
        {
            if (active && active.trackingState == TrackingState.Tracking)
                root.transform.SetPositionAndRotation(active.transform.position, Quaternion.Euler(0, active.transform.eulerAngles.y, 0));
        }
        void LateUpdate() { if (following && !inspectionSuspended) Follow(); }
    }
}
