using UnityEngine;

namespace TwinInspector
{
    /// <summary>Runtime streaming and display budgets, editable as one asset.</summary>
    [CreateAssetMenu(menuName = "TwinInspector/Settings")]
    public sealed class Settings : ScriptableObject
    {
        // Editor only: folder holding one pipeline output per space id (relative paths start at the repository root).
        // A space whose manifest there matches its scan loads in full detail; empty uses packaged/device data only.
        [SerializeField] string editorDataPath = "work/twin";
        // Space opened when the start-up choice is skipped.
        [SerializeField] string defaultSpace = "HG_MainHall";
        // Demo day (v1.14.0): start in the four-control rater UI, in this space, without the space and scan questions. The
        // operator page switches to the Classic UI or another space; those choices are kept (DemoPreferences).
        // HG_EO_Nord_2026 is the EO level of our 2 Dec 2026 NavVis stair scan: the demo venue, Foyer EO Nord (v1.16.0).
        [SerializeField] bool demoMode = true;
        [SerializeField] string demoSpace = "HG_EO_Nord_2026";
        [SerializeField] float[] lodDistances = { 12, 30, 80 };
        [SerializeField] int maxTriangles = 1200000;
        [SerializeField] int loadConcurrency = 2;
        [SerializeField] float targetRefreshRate = 90;
        [SerializeField] float loadingRefreshRate = 72;
        [SerializeField] bool diffEnabled = false;
        // Start Auto align by itself when no persistent anchor could be restored (the saved JSON pose is only valid
        // when the app starts at the spot and heading where it was aligned).
        [SerializeField] bool autoAlignAtStart = true;
        [SerializeField] float diffDistanceMax = .35f, diffMinAreaM2 = .15f, diffMinExtentM = .25f;
        // diffFloorZ is relative to the manifest datum_z of the loaded space.
        [SerializeField] float diffObservedRadiusM = 1, diffChangedPairDistanceM = 1, diffFloorZ;
        [SerializeField] int diffPersistUpdates = 3, diffRaycastsPerFrame = 2048, diffOverlapsPerFrame = 2048;
        [SerializeField] bool diffIgnoreFloorCeiling = true;
        [SerializeField] float diffMainThreadBudgetMs = 2;
        // Auto compare (scan coverage), see ScanCoverage: cell and floor-block sizes; scene mesh within compareRangeM of the head
        // counts, seen within compareConfirmM or from two places compareBaselineM apart; twin surfaces within compareViewM, facing
        // the head and unoccluded, are in view. A block is scanned when compareScannedRatio of its in-view cells are covered and
        // compareInViewShare of its twin cells are in view; partly from comparePartialRatio. Only the height band above the datum counts.
        [SerializeField] float compareCellM = .2f, compareBlockM = 1, compareRangeM = 4, compareConfirmM = 2.5f, compareBaselineM = .5f, compareViewM = 4;
        [SerializeField] float comparePartialRatio = .1f, compareScannedRatio = .7f, compareInViewShare = .1f;
        [SerializeField] float compareBandBelowM = .3f, compareBandAboveM = 2.5f;
        [SerializeField] int compareMinTwin = 8;
        // Auto compare (changes), see ChangeDetector: a ray must end compareEndMarginM behind a twin surface (Missing) or in front
        // of it (New), confirmed by compareMinRays rays and lasting comparePersistS seconds; clusters need compareMinCells cells,
        // compareMinSurfaceM2 of surface gone or added and compareMinExtentM. Below compareGateRatio covered overall the
        // alignment is suspect and nothing is shown.
        [SerializeField] float compareEndMarginM = .3f, comparePersistS = 5, compareMinExtentM = .4f, compareMinSurfaceM2 = 1, compareGateRatio = .5f, comparePairDistanceM = 3;
        [SerializeField] int compareMinRays = 3, compareMinCells = 12;
        // The twin level compared with the room: 0 is the finest. LOD2's simplification adds surfaces that are not there.
        [SerializeField] int compareTwinLod = 0;
        // Experimental until cold-start dispatch satisfies the frame budget on the target device.
        [SerializeField] bool objectPickEnabled = false;
        [SerializeField] float objectPickFramesBudgetMs = 4;
        public bool DiffEnabled => diffEnabled;
        public bool AutoAlignAtStart => autoAlignAtStart;
        public float DiffDistanceMax => Mathf.Max(.001f, diffDistanceMax);
        public float DiffMinAreaM2 => diffMinAreaM2;
        public float DiffMinExtentM => diffMinExtentM;
        public float DiffObservedRadiusM => diffObservedRadiusM;
        public float DiffChangedPairDistanceM => diffChangedPairDistanceM;
        public float DiffFloorZ => diffFloorZ;
        public int DiffPersistUpdates => Mathf.Max(1, diffPersistUpdates);
        public int DiffRaycastsPerFrame => Mathf.Clamp(diffRaycastsPerFrame, 1, 2048);
        public int DiffOverlapsPerFrame => Mathf.Clamp(diffOverlapsPerFrame, 1, 2048);
        public bool DiffIgnoreFloorCeiling => diffIgnoreFloorCeiling;
        public float DiffMainThreadBudgetMs => diffMainThreadBudgetMs;
        public float CompareCellM => Mathf.Clamp(compareCellM, .05f, 1);
        public float CompareBlockM => Mathf.Max(CompareCellM, compareBlockM);
        public float CompareRangeM => Mathf.Max(.5f, compareRangeM);
        public float ComparePartialRatio => Mathf.Clamp01(comparePartialRatio);
        public float CompareScannedRatio => Mathf.Clamp01(compareScannedRatio);
        public float CompareBandBelowM => compareBandBelowM;
        public float CompareBandAboveM => compareBandAboveM;
        public float CompareConfirmM => Mathf.Max(0, compareConfirmM);
        public float CompareBaselineM => Mathf.Max(0, compareBaselineM);
        public float CompareViewM => Mathf.Max(.5f, compareViewM);
        public float CompareInViewShare => Mathf.Clamp01(compareInViewShare);
        public int CompareMinTwin => Mathf.Max(1, compareMinTwin);
        public float CompareEndMarginM => Mathf.Max(.05f, compareEndMarginM);
        public float ComparePersistS => Mathf.Max(0, comparePersistS);
        public float CompareMinExtentM => Mathf.Max(0, compareMinExtentM);
        public float CompareMinSurfaceM2 => Mathf.Max(0, compareMinSurfaceM2);
        public float CompareGateRatio => Mathf.Clamp01(compareGateRatio);
        public float ComparePairDistanceM => Mathf.Max(0, comparePairDistanceM);
        public int CompareMinRays => Mathf.Max(1, compareMinRays);
        public int CompareMinCells => Mathf.Max(1, compareMinCells);
        public int CompareTwinLod => Mathf.Clamp(compareTwinLod, 0, 2);
        public bool ObjectPickEnabled => objectPickEnabled;
        public float ObjectPickFramesBudgetMs => objectPickFramesBudgetMs;
        public string EditorDataPath => editorDataPath;
        public string DefaultSpace => defaultSpace;
        public bool DemoMode => demoMode;
        public string DemoSpace => demoSpace;
        public float[] LodDistances => lodDistances;
        public int MaxTriangles => maxTriangles;
        public int LoadConcurrency => loadConcurrency;
        public float TargetRefreshRate => targetRefreshRate;
        public float LoadingRefreshRate => loadingRefreshRate;
    }
}
