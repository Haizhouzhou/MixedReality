using System;
using System.Collections.Generic;
using UnityEngine;

namespace TwinInspector
{
    /// <summary>Unknown: too little twin and nothing seen. NoTwin: the scan saw floor where the twin has (almost) nothing.</summary>
    public enum BlockState { Unknown, Unscanned, Partial, Scanned, NoTwin }

    /// <summary>
    /// Where the room has been scanned, in twin coordinates (Z up, metres), at 0.2 m cells and 1 m floor blocks.
    /// <list type="bullet">
    /// <item>A twin cell is "in view" once a ray from the wearer's head reached it (or the cell right behind) without passing
    /// another twin cell first, within range. The back of a wall, the floor under a table and surfaces below the floor never are.</item>
    /// <item>A scene-mesh cell is "seen" once it was reached from close by, or from two places apart. A glance from afar
    /// does not count.</item>
    /// <item>A twin cell in view is covered by a seen cell in the same place or one cell off along its face's normal only,
    /// which absorbs alignment error across the surface without letting one point cover its whole neighbourhood.</item>
    /// </list>
    /// Pure C#: the runtime, the replay and the tests share it; nothing here touches a Unity object.
    /// </summary>
    public sealed class ScanCoverage
    {
        [Serializable] public struct Parameters
        {
            public float CellM, BlockM;
            /// <summary>Scene mesh farther than this from the head is ignored.</summary>
            public float MaxRangeM;
            /// <summary>Seen from within this distance counts at once; otherwise a second view from BaselineM away is needed.</summary>
            public float ConfirmRangeM, BaselineM;
            /// <summary>Twin surfaces within this distance of the head, facing it and unoccluded, are in view.</summary>
            public float ViewRangeM;
            /// <summary>Scanned: this share of the block's in-view cells covered, with at least InViewShare of its twin cells in view.</summary>
            public float ScannedRatio, PartialRatio, InViewShare;
            public float BandBelowM, BandAboveM, DatumZ;
            public int MinTwin;
            public static Parameters Default => new Parameters{CellM=.2f,BlockM=1,MaxRangeM=4,ConfirmRangeM=2.5f,BaselineM=.5f,ViewRangeM=4,
                ScannedRatio=.7f,PartialRatio=.1f,InViewShare=.1f,BandBelowM=.3f,BandAboveM=2.5f,MinTwin=8};
        }
        public sealed class Block
        {
            /// <summary>Twin cells (without undersides), those in view so far, those covered, and seen scene-mesh cells.</summary>
            public int Twin, InView, Covered, Seen;
            /// <summary>Time of the last cell newly covered in this block (seconds, the caller's clock).</summary>
            public float LastGrowth;
            public float Ratio => InView == 0 ? 0 : Covered / (float)InView;
        }
        /// <summary>Cells reached by one scene-mesh update, computed off the main thread.</summary>
        public sealed class Observation
        {
            /// <summary>Cells within range and the distance of their nearest vertex from the head.</summary>
            public readonly Dictionary<Vector3Int,float> Cells = new Dictionary<Vector3Int,float>();
            /// <summary>That nearest vertex, in twin coordinates: where a ray from the head ended (free-space carving).</summary>
            public readonly Dictionary<Vector3Int,Vector3> Points = new Dictionary<Vector3Int,Vector3>();
            /// <summary>Every cell (any range, in the height band) the chunk's current mesh touches: what is there now.</summary>
            public readonly List<Vector3Int> Present = new List<Vector3Int>();
            /// <summary>Twin cells rays from the head passed through, behind which the mesh was seen (filled by ChangeDetector.Carve).</summary>
            public Dictionary<Vector3Int,int> Free;
            /// <summary>Cells where a ray ended clearly in front of the twin surface it should have reached (ChangeDetector.Carve).</summary>
            public List<Vector3Int> Stopped;
            public string Id;
            public int Sequence;
            public Vector3 HeadTwin;
            public int Samples, OutOfRange;
        }
        sealed class Seen { public Vector3 FirstHead; public bool Confirmed; }

        // Face bits: +X, −X, +Y, −Y, +Z (up), −Z (down).
        public const byte Up = 1 << 4, Down = 1 << 5;
        static readonly Vector3Int[] Axes = { new Vector3Int(1,0,0), new Vector3Int(-1,0,0), new Vector3Int(0,1,0), new Vector3Int(0,-1,0), new Vector3Int(0,0,1), new Vector3Int(0,0,-1) };

        /// <summary>The rules. Ranges and ratios may be retuned between observations (<see cref="ScanCompare.ApplyProfile"/>);
        /// the cell and block sizes, height band and datum must stay as constructed, because the twin's cells were sampled with them.</summary>
        public Parameters P;
        readonly Dictionary<Vector3Int,byte> twin = new Dictionary<Vector3Int,byte>();
        readonly Dictionary<Vector2Int,List<Vector3Int>> twinByBlock = new Dictionary<Vector2Int,List<Vector3Int>>();
        readonly HashSet<Vector3Int> inView = new HashSet<Vector3Int>();
        /// <summary>Axis (0 x, 1 y, 2 z) of the ray that put a cell in view: the scan may sit one cell off along it.</summary>
        readonly Dictionary<Vector3Int,byte> viewAxis = new Dictionary<Vector3Int,byte>();
        readonly HashSet<Vector3Int> covered = new HashSet<Vector3Int>();
        readonly Dictionary<Vector3Int,Seen> seen = new Dictionary<Vector3Int,Seen>();
        readonly HashSet<string> twinParts = new HashSet<string>();
        readonly Dictionary<Vector3Int,float> twinArea = new Dictionary<Vector3Int,float>();
        readonly Dictionary<Vector2Int,Block> blocks = new Dictionary<Vector2Int,Block>();
        public int Version { get; private set; }
        public int TwinCells => twin.Count;
        public int InViewCells => inView.Count;
        public int CoveredCells => covered.Count;
        public int ObservedCells => seen.Count;
        public int SeenCells { get; private set; }
        public IReadOnlyDictionary<Vector2Int,Block> Blocks => blocks;

        public ScanCoverage(Parameters parameters)
        {
            if (parameters.CellM <= 0 || parameters.BlockM < parameters.CellM) throw new ArgumentException("Cell and block sizes");
            P = parameters;
        }

        public Vector3Int Cell(Vector3 twinPoint) => Key(twinPoint, P.CellM);
        static Vector3Int Key(Vector3 v, float cell) => new Vector3Int(Mathf.FloorToInt(v.x / cell), Mathf.FloorToInt(v.y / cell), Mathf.FloorToInt(v.z / cell));
        public Vector3 Center(Vector3Int cell) => ((Vector3)cell + Vector3.one * .5f) * P.CellM;
        public Vector2Int BlockOf(Vector3Int cell) => new Vector2Int(Mathf.FloorToInt((cell.x + .5f) * P.CellM / P.BlockM), Mathf.FloorToInt((cell.y + .5f) * P.CellM / P.BlockM));
        public Vector2Int BlockOf(Vector3 twinPoint) => new Vector2Int(Mathf.FloorToInt(twinPoint.x / P.BlockM), Mathf.FloorToInt(twinPoint.y / P.BlockM));
        public byte Faces(Vector3Int cell) => twin.TryGetValue(cell, out byte f) ? f : (byte)0;
        public bool InView(Vector3Int cell) => inView.Contains(cell);
        public bool IsCovered(Vector3Int cell) => covered.Contains(cell);

        public static byte Face(Vector3 normal)
        {
            float x = Mathf.Abs(normal.x), y = Mathf.Abs(normal.y), z = Mathf.Abs(normal.z);
            if (x + y + z < 1e-6f) return 0;
            int axis = x >= y && x >= z ? 0 : y >= z ? 2 : 4;
            return (byte)(1 << (axis + (normal[axis / 2] < 0 ? 1 : 0)));
        }

        /// <summary>Twin surface cells and the directions they face, from one mesh already in twin coordinates.
        /// Normals are per vertex (as stored in the model); without them the triangle's winding decides. Thread-safe.</summary>
        /// <param name="area">Receives each cell's share of the triangles' area (m²), if given: how much twin surface it holds.</param>
        public static Dictionary<Vector3Int,byte> SampleTwin(Vector3[] twinVertices, Vector3[] twinNormals, int[] triangles, Parameters p, Dictionary<Vector3Int,float> area = null)
        {
            var cells = new Dictionary<Vector3Int,byte>();
            float step = p.CellM * .5f;
            float low = p.DatumZ - p.BandBelowM, high = p.DatumZ + p.BandAboveM;
            bool normals = twinNormals != null && twinNormals.Length == twinVertices.Length;
            for (int t = 0; t + 2 < triangles.Length; t += 3)
            {
                Vector3 a = twinVertices[triangles[t]], b = twinVertices[triangles[t + 1]], c = twinVertices[triangles[t + 2]];
                if (Mathf.Max(a.z, Mathf.Max(b.z, c.z)) < low - p.CellM || Mathf.Min(a.z, Mathf.Min(b.z, c.z)) > high + p.CellM) continue;
                var n = normals ? twinNormals[triangles[t]] + twinNormals[triangles[t + 1]] + twinNormals[triangles[t + 2]] : Vector3.Cross(b - a, c - a);
                byte face = Face(n); if (face == 0) continue;
                float edge = Mathf.Max((b - a).magnitude, Mathf.Max((c - b).magnitude, (a - c).magnitude));
                int k = Mathf.Clamp(Mathf.CeilToInt(edge / step), 1, 400);
                float share = area == null ? 0 : Vector3.Cross(b - a, c - a).magnitude * .5f / ((k + 1) * (k + 2) / 2);
                for (int i = 0; i <= k; i++) for (int j = 0; i + j <= k; j++)
                {
                    var point = a + (b - a) * (i / (float)k) + (c - a) * (j / (float)k);
                    if (point.z < low || point.z > high) continue;
                    var key = Key(point, p.CellM);
                    cells.TryGetValue(key, out byte f); cells[key] = (byte)(f | face);
                    if (area != null) { area.TryGetValue(key, out float s); area[key] = s + share; }
                }
            }
            return cells;
        }

        /// <summary>Cells reached by scene-mesh vertices (world space) seen from the head; only near ones count. Thread-safe.</summary>
        public static Observation Observe(Vector3[] worldVertices, Matrix4x4 worldToTwin, Vector3 headWorld, Parameters p)
        {
            var o = new Observation { HeadTwin = worldToTwin.MultiplyPoint3x4(headWorld) };
            float range2 = p.MaxRangeM * p.MaxRangeM;
            float low = p.DatumZ - p.BandBelowM - p.CellM, high = p.DatumZ + p.BandAboveM + p.CellM;
            var present = new HashSet<Vector3Int>();
            for (int i = 0; i < worldVertices.Length; i++)
            {
                var w = worldVertices[i]; o.Samples++;
                var t = worldToTwin.MultiplyPoint3x4(w);
                var key = Key(t, p.CellM);
                if (t.z >= low && t.z <= high && present.Add(key)) o.Present.Add(key);
                float d2 = (w - headWorld).sqrMagnitude;
                if (d2 > range2) { o.OutOfRange++; continue; }
                float d = Mathf.Sqrt(d2);
                if (!o.Cells.TryGetValue(key, out float best) || d < best) { o.Cells[key] = d; o.Points[key] = t; }
            }
            return o;
        }

        /// <summary>Adds the cells of one part of the twin once; the same part added again changes nothing.</summary>
        public void AddTwin(string part, Dictionary<Vector3Int,byte> cells, Dictionary<Vector3Int,float> area = null)
        {
            if (!twinParts.Add(part)) return;
            if (area != null) foreach (var pair in area) { twinArea.TryGetValue(pair.Key, out float s); twinArea[pair.Key] = s + pair.Value; }
            foreach (var pair in cells)
            {
                byte faces = pair.Value; if (faces == 0) continue;
                if (twin.TryGetValue(pair.Key, out byte old)) { twin[pair.Key] = (byte)(old | faces); continue; }
                twin.Add(pair.Key, faces);
                var b = BlockOf(pair.Key); Get(b).Twin++;
                if (!twinByBlock.TryGetValue(b, out var list)) twinByBlock.Add(b, list = new List<Vector3Int>());
                list.Add(pair.Key);
            }
            Version++;
        }

        /// <summary>Rays from the head in every direction (a Fibonacci sphere of <see cref="RayCount"/>, 0.04 rad apart, so
        /// under a cell apart at 4 m). Each ray puts the first twin cell it meets in view, and the cell right behind it, since a
        /// scanned wall is often two cells thick. Nothing behind that is in view: the back of a wall, the floor under a table, a
        /// surface below the floor. Face directions are not used: in a scanned twin they are too noisy to decide visibility.
        /// Reads only the twin cells, which no longer change once the twin is loaded; thread-safe then.</summary>
        public List<(Vector3Int cell, byte axis)> VisibleFrom(Vector3 headTwin)
        {
            var result = new List<(Vector3Int, byte)>(); var found = new HashSet<Vector3Int>();
            float low = P.DatumZ - P.BandBelowM - P.CellM, high = P.DatumZ + P.BandAboveM + P.CellM;
            float golden = Mathf.PI * (3 - Mathf.Sqrt(5));
            for (int i = 0; i < RayCount; i++)
            {
                float z = 1 - 2 * (i + .5f) / RayCount, r = Mathf.Sqrt(1 - z * z), phi = golden * i;
                var direction = new Vector3(r * Mathf.Cos(phi), r * Mathf.Sin(phi), z);
                // A ray that leaves the height band upwards cannot come back into it.
                if (headTwin.z > high && direction.z >= 0) continue;
                Cast(headTwin, direction, low, high, found, result);
            }
            return result;
        }
        public const int RayCount = 8000;

        void Cast(Vector3 from, Vector3 direction, float low, float high, HashSet<Vector3Int> found, List<(Vector3Int, byte)> result)
        {
            Vector3 a = from / P.CellM; float range = P.ViewRangeM / P.CellM;
            var cell = new Vector3Int(Mathf.FloorToInt(a.x), Mathf.FloorToInt(a.y), Mathf.FloorToInt(a.z));
            var step = new Vector3Int(direction.x > 0 ? 1 : -1, direction.y > 0 ? 1 : -1, direction.z > 0 ? 1 : -1);
            Vector3 next = default, delta = default;
            for (int i = 0; i < 3; i++)
            {
                if (Mathf.Abs(direction[i]) < 1e-9f) { next[i] = float.PositiveInfinity; delta[i] = float.PositiveInfinity; continue; }
                float boundary = direction[i] > 0 ? cell[i] + 1 - a[i] : a[i] - cell[i];
                next[i] = boundary / Mathf.Abs(direction[i]); delta[i] = 1 / Mathf.Abs(direction[i]);
            }
            byte axis = (byte)(Mathf.Abs(direction.x) >= Mathf.Abs(direction.y) && Mathf.Abs(direction.x) >= Mathf.Abs(direction.z) ? 0 : Mathf.Abs(direction.y) >= Mathf.Abs(direction.z) ? 1 : 2);
            float t = 0; int hits = 0;
            for (int guard = 0; guard < 4096 && t <= range; guard++)
            {
                float z = (cell.z + .5f) * P.CellM;
                if ((direction.z < 0 && z < low) || (direction.z > 0 && z > high)) return;
                if (twin.ContainsKey(cell))
                {
                    if (found.Add(cell)) result.Add((cell, axis));
                    if (++hits == 2) return;
                }
                else if (hits > 0) return; // only a cell directly behind the first counts
                int k = next.x < next.y ? (next.x < next.z ? 0 : 2) : (next.y < next.z ? 1 : 2);
                t = next[k]; next[k] += delta[k]; cell[k] += step[k];
            }
        }

        public void SetInView(List<(Vector3Int cell, byte axis)> cells, float now)
        {
            bool changed = false;
            foreach (var (cell, axis) in cells)
            {
                if (!twin.ContainsKey(cell) || !inView.Add(cell)) continue;
                viewAxis[cell] = axis;
                Get(BlockOf(cell)).InView++; changed = true;
                if (SeenAlong(cell)) Cover(cell, now);
            }
            if (changed) Version++;
        }

        /// <returns>Twin cells newly covered.</returns>
        /// <param name="confirmed">Receives the scene-mesh cells this observation confirmed, if given.</param>
        public int Apply(Observation o, float now, List<Vector3Int> confirmed = null)
        {
            int before = covered.Count; bool changed = false;
            foreach (var pair in o.Cells)
            {
                var cell = pair.Key;
                if (!seen.TryGetValue(cell, out var s)) seen.Add(cell, s = new Seen { FirstHead = o.HeadTwin });
                if (s.Confirmed) continue;
                if (pair.Value <= P.ConfirmRangeM || Vector3.Distance(s.FirstHead, o.HeadTwin) >= P.BaselineM)
                {
                    s.Confirmed = true; SeenCells++; Get(BlockOf(cell)).Seen++; changed = true; confirmed?.Add(cell);
                    // Twin cells this one covers: itself, and those one cell off along an axis they face on.
                    TryCover(cell, now);
                    for (int f = 0; f < 6; f++)
                    {
                        var other = cell - Axes[f];
                        if (twin.ContainsKey(other)) TryCover(other, now);
                    }
                }
            }
            if (changed) Version++;
            return covered.Count - before;
        }

        static byte Axis(int f) { int axis = f / 2; return (byte)(3 << (axis * 2)); } // both faces on that axis
        void TryCover(Vector3Int cell, float now) { if (inView.Contains(cell) && !covered.Contains(cell) && SeenAlong(cell)) Cover(cell, now); }
        /// <summary>A confirmed scene-mesh cell at this twin cell, or one cell off along an axis it faces on (or was viewed along).</summary>
        public bool SeenAlong(Vector3Int cell)
        {
            if (Confirmed(cell)) return true;
            byte faces = Faces(cell); int view = viewAxis.TryGetValue(cell, out byte a) ? a : -1;
            for (int f = 0; f < 6; f++) if (((faces & Axis(f)) != 0 || f / 2 == view) && Confirmed(cell + Axes[f])) return true;
            return false;
        }
        public bool Confirmed(Vector3Int cell) => seen.TryGetValue(cell, out var s) && s.Confirmed;
        public bool IsTwin(Vector3Int cell) => twin.ContainsKey(cell);
        /// <summary>Twin surface in the cell (m²), when the twin was added with areas; 0 otherwise.</summary>
        public float TwinArea(Vector3Int cell) => twinArea.TryGetValue(cell, out float a) ? a : 0;
        public bool HasTwinArea => twinArea.Count > 0;
        /// <summary>All twin cells and their faces (for the Editor's offline replay cache).</summary>
        public IEnumerable<KeyValuePair<Vector3Int,byte>> TwinItems => twin;

        /// <summary>Forget what was scanned and seen from where (after a realignment); the twin stays.</summary>
        public void ClearObserved()
        {
            seen.Clear(); covered.Clear(); inView.Clear(); viewAxis.Clear(); SeenCells = 0;
            foreach (var b in blocks.Values) { b.Covered = b.InView = b.Seen = 0; b.LastGrowth = 0; }
            Version++;
        }

        void Cover(Vector3Int cell, float now) { covered.Add(cell); var b = Get(BlockOf(cell)); b.Covered++; b.LastGrowth = now; }
        Block Get(Vector2Int key) { if (!blocks.TryGetValue(key, out var b)) blocks.Add(key, b = new Block()); return b; }

        public BlockState State(Vector2Int key) => blocks.TryGetValue(key, out var b) ? State(b) : BlockState.Unknown;
        public BlockState State(Block b)
        {
            if (b.Twin < P.MinTwin) return b.Seen >= P.MinTwin ? BlockState.NoTwin : BlockState.Unknown;
            if (b.InView < P.MinTwin) return BlockState.Unscanned;
            if (b.Ratio >= P.ScannedRatio && b.InView >= P.InViewShare * b.Twin) return BlockState.Scanned;
            return b.Ratio >= P.PartialRatio ? BlockState.Partial : BlockState.Unscanned;
        }

        /// <summary>UncheckedM2: unscanned blocks right next to a scanned or partly scanned one, where the wearer stopped
        /// short: no change can be claimed there.</summary>
        /// <summary>Known: blocks with enough twin, looked at or not. Viewed: those with at least MinTwin twin cells in view so
        /// far, the only ones that say anything about the alignment.</summary>
        public struct Summary { public int Known, Viewed, Scanned, Partial, NoTwin, Unchecked; public float ScannedM2, PartialM2, UncheckedM2, Ratio; }
        public Summary Summarize()
        {
            var s = new Summary(); int view = 0, cov = 0; float area = P.BlockM * P.BlockM;
            foreach (var b in blocks.Values)
            {
                var state = State(b);
                if (state == BlockState.NoTwin) { s.NoTwin++; continue; }
                if (state == BlockState.Unknown) continue;
                s.Known++; view += b.InView; cov += b.Covered;
                if (b.InView >= P.MinTwin) s.Viewed++;
                if (state == BlockState.Scanned) { s.Scanned++; s.ScannedM2 += area; }
                else if (state == BlockState.Partial) { s.Partial++; s.PartialM2 += area; }
            }
            s.Ratio = view == 0 ? 0 : cov / (float)view;
            foreach (var pair in blocks)
            {
                if (State(pair.Value) != BlockState.Unscanned) continue;
                bool edge = false;
                for (int x = -1; x <= 1 && !edge; x++) for (int y = -1; y <= 1 && !edge; y++)
                    edge = (x != 0 || y != 0) && State(pair.Key + new Vector2Int(x, y)) is BlockState.Scanned or BlockState.Partial;
                if (edge) { s.Unchecked++; s.UncheckedM2 += area; }
            }
            return s;
        }

        /// <summary>Block texture for the coverage shader: R = covered share of in-view cells, G = state / 4, A = 1 where there is a state.</summary>
        public void Paint(Color32[] pixels, Vector2Int origin, int width, int height)
        {
            for (int i = 0; i < pixels.Length; i++) pixels[i] = default;
            foreach (var pair in blocks)
            {
                int x = pair.Key.x - origin.x, y = pair.Key.y - origin.y;
                if (x < 0 || y < 0 || x >= width || y >= height) continue;
                var state = State(pair.Value); if (state == BlockState.Unknown) continue;
                pixels[y * width + x] = new Color32((byte)Mathf.RoundToInt(Mathf.Clamp01(pair.Value.Ratio) * 255), (byte)((int)state * 51), 0, 255);
            }
        }
    }
}
