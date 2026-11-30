using System;
using System.Collections.Generic;

namespace TwinInspector
{
    /// <summary>Stored lower-case by name. Remove and Keep (object tasks) were appended: an older app reads an unknown
    /// name as Note (Kind below), so schema twin-annotations/2 is unchanged.</summary>
    public enum AnnotationType { Missing, New, Changed, Note, Remove, Keep }
    [Serializable] public sealed class Annotation
    {
        public string id, type, label, created_utc, screenshot = "", comment = "";
        public int index;
        public float[] position_twin, normal_twin;
        public DevicePose device_pose_twin;
        public AnnotationRegion region;
        [Serializable] public sealed class DevicePose { public float[] position, rotation_quat_xyzw; }
        public AnnotationType Kind => Enum.TryParse(type, true, out AnnotationType value) ? value : AnnotationType.Note;
    }
    [Serializable] public sealed class AnnotationDocument
    {
        public string schema = "twin-annotations/2", scan, exported_utc;
        public int next_index = 1;
        public List<Annotation> items = new List<Annotation>();
    }
}
