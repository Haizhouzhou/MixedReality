namespace TwinInspector
{
    /// <summary>
    /// Auto compare for demo day: a rater stands on a mat and turns their head, instead of an inspector walking the room.
    /// <list type="bullet">
    /// <item>Scene mesh seen within 4 m counts at once (<see cref="ScanCoverage.Parameters.ConfirmRangeM"/>, 2.5 m otherwise): from
    /// one place nothing is ever seen from a second place 0.5 m away, so objects 2.5-4 m off would never count.</item>
    /// <item>Five rays per cell instead of three make up for that single viewpoint; 4.5 s instead of 5 s shows a change about
    /// 8-10 s after it is first seen, with the mesh update and two stable evaluations.</item>
    /// <item>0.5 m² of new surface instead of 1 m² (about 13 cells): a 60 cm case or chair, or the top and front of a standing
    /// table, shows 13-18 cells; a door frame (0.66 m²) or a mesh fin (0.56 m²) stays out by its 0.35 m breadth.</item>
    /// <item>People standing around the rater are not changes (<see cref="ChangeDetector.Parameters.FilterPersonShapes"/>).</item>
    /// <item>The alignment is suspect below 20 % covered instead of 50 %: on Dec 13 at Foyer EO Nord a good alignment (2.4 cm)
    /// reached 22-47 % covered while the twin floor 1 m too high gave 7 %, so 50 % hid every change.</item>
    /// </list>
    /// The defaults (walking inspection, Classic UI) are unchanged. Pure: the runtime and the tests share it.
    /// </summary>
    public static class DemoCompareProfile
    {
        public const float ConfirmRangeM = 4, ViewRangeM = 4, PersistS = 4.5f, MinSurfaceM2 = .5f, MinExtentM = .4f, MinBreadthM = .35f;
        public const int MinRays = 5, MinCells = 8;
        public const float GateRatio = .2f;

        public static ScanCoverage.Parameters Coverage(ScanCoverage.Parameters p)
        {
            p.ConfirmRangeM = ConfirmRangeM; p.ViewRangeM = ViewRangeM; p.MaxRangeM = UnityEngine.Mathf.Max(p.MaxRangeM, ConfirmRangeM);
            return p;
        }

        public static ChangeDetector.Parameters Detector(ChangeDetector.Parameters d)
        {
            d.MinRays = MinRays; d.PersistS = PersistS; d.MinCells = MinCells; d.MinSurfaceM2 = MinSurfaceM2;
            d.MinExtentM = MinExtentM; d.MinBreadthM = MinBreadthM; d.FilterPersonShapes = true; d.GateRatio = GateRatio;
            return d;
        }
    }
}
