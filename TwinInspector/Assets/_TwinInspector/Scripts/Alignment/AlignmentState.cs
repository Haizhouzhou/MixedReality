using System;

namespace TwinInspector
{
    /// <summary>JSON fallback pose plus Android persistent-anchor identifier.</summary>
    [Serializable] public sealed class AlignmentState
    {
        public string schema = "twin-alignment/1";
        public string scan, anchor_id, updated_utc;
        public float[] position_world, rotation_world_xyzw;
        /// <summary>How the pose was found (v1.16.1, shown on the demo's Align step): "auto" with the wall fit's RMS (m) and
        /// inlier share, "marks" for the two floor marks, empty otherwise; adjusted after a later move by hand.</summary>
        public string fit_method;
        public float fit_rms_m, fit_inliers;
        public bool fit_adjusted;
    }
}
