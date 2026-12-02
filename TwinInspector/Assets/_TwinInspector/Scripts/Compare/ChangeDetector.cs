using System;
using System.Collections.Generic;
using UnityEngine;

namespace TwinInspector
{
    /// <summary>
    /// Auto compare, step two: what clearly differs between the room now (the headset's scene mesh) and the stored twin, in
    /// the twin's 0.2 m cells (see <see cref="ScanCoverage"/>). Every scene-mesh vertex near the wearer ends a ray from the
    /// head, and the ray is compared with the twin along its whole length, as a depth comparison:
    /// <list type="bullet">
    /// <item><b>Missing</b>: the ray went through a twin surface and the room was seen at least <see cref="Parameters.EndMarginM"/>
    /// behind it. The headset looked through where the twin has something (a removed cabinet, a wall that is gone).</item>
    /// <item><b>New</b>: the ray stopped at least that far in front of the twin surface it should have reached, and no twin
    /// cell is next to where it stopped. Something stands where the twin is empty. Where the twin has nothing behind (a hole
    /// in the old scan) nothing is claimed.</item>
    /// <item><b>Changed</b>: a New and a Missing of similar size near each other (an object moved).</item>
    /// </list>
    /// "Clear differences only": a cell counts once several rays agree, seen from close by or from two places; it must stay so
    /// for <see cref="Parameters.PersistS"/>; cells join 26-connected clusters, which must be big enough
    /// (<see cref="Parameters.MinCells"/>, <see cref="Parameters.MinExtentM"/>), next to a scanned block, and found in
    /// <see cref="Parameters.StableEvaluations"/> evaluations in a row. A New cell must still be in the current mesh, so a
    /// person who walked on is forgotten. If most of what was scanned does not match the twin at all, the alignment is
    /// suspect and nothing should be shown (<see cref="AlignmentSuspect"/>).
    /// Pure C#: the runtime, the Editor replay and the tests share it.
    /// </summary>
    public sealed class ChangeDetector
    {
        [Serializable] public struct Parameters
        {
            /// <summary>How far behind (Missing) or in front of (New) a twin surface the ray must end, along the surface's axis.
            /// Above alignment error plus mesh noise, so a surface off by 10–20 cm is never a change.</summary>
            public float EndMarginM;
            /// <summary>The ray must cross the twin surface at a steep enough angle: |direction · axis| ≥ this (about 20°).
            /// A grazing ray to the floor far away would otherwise pass "through" the floor in front of where it lands.</summary>
            public float MinCrossing;
            /// <summary>New: the twin surface the ray should have reached is at most this far behind where it stopped.</summary>
            public float MaxBehindM;
            /// <summary>Rays needed through (Missing) or stopping at (New) a cell before it counts.</summary>
            public int MinRays;
            /// <summary>New: no twin cell within this many cells (Chebyshev) of the cell.</summary>
            public int ClearanceCells;
            /// <summary>New cells only this far under the top of the height band, where the twin's neighbours are all known.</summary>
            public float TopMarginM;
            /// <summary>A cell must be New or Missing for this long (seconds of the caller's clock) before it joins a cluster.</summary>
            public float PersistS;
            public int MinCells;
            /// <summary>How much surface must have appeared (New: cells × cell²) or gone (Missing: the twin's triangle area in
            /// its cells). 1 m² is about the front and top of a small cabinet: a chair, a door left open differently, a pole or a mesh fin
            /// stay below it (Dec 2 replay: a glass door's frame, 0.66–0.80 m²; a fin at a counter, 0.56 m²).</summary>
            public float MinSurfaceM2;
            /// <summary>A cluster's longest principal length must reach MinExtentM and its second MinBreadthM: a pole, a door
            /// frame or a mesh fin (one cell thick) is not a clear change, a chair or a person is.</summary>
            public float MinExtentM, MinBreadthM;
            public float PairDistanceM, PairSizeRatio;
            public int StableEvaluations, GraceEvaluations;
            /// <summary>Alignment suspect: at least GateBlocks blocks known and under GateRatio of their in-view twin covered.</summary>
            public float GateRatio;
            public int GateBlocks;
            public static Parameters Default => new Parameters{EndMarginM=.3f,MinCrossing=.34f,MaxBehindM=2,MinRays=3,ClearanceCells=1,TopMarginM=.4f,
                PersistS=5,MinCells=12,MinSurfaceM2=1,MinExtentM=.4f,MinBreadthM=.35f,PairDistanceM=3,PairSizeRatio=2.5f,StableEvaluations=2,GraceEvaluations=2,GateRatio=.5f,GateBlocks=6};
        }

        public sealed class Change
        {
            public string Id;
            public CandidateKind Kind;
            /// <summary>Its cells; for Changed, where the object was (the Missing part).</summary>
            public Vector3Int[] Cells;
            /// <summary>Changed only: where it is now (the New part).</summary>
            public Vector3Int[] PairedCells;
            /// <summary>Twin coordinates (Z up, metres): cell bounds and the mean cell centre.</summary>
            public Vector3 Min, Max, Centroid;
            /// <summary>Surface estimate: cells × cell².</summary>
            public float AreaM2;
            /// <summary>Missing: the twin surface in its cells (m²), what is no longer there. New: AreaM2.</summary>
            public float SurfaceM2;
            /// <summary>Principal lengths, longest first (metres): the size of the cells along their own axes.</summary>
            public Vector3 Shape;
            public int Evaluations, Missed;
            public bool Stable;
            public float FirstSeen;
            public Vector3 Extent => Max - Min;
            /// <summary>Above the middle of its top: where a label goes.</summary>
            public Vector3 Top => new Vector3((Min.x + Max.x) * .5f, (Min.y + Max.y) * .5f, Max.z);
        }

        sealed class Evidence { public int Rays; public Vector3 FirstHead; public bool Confirmed; }
        static readonly Vector3Int[] Axes = { new Vector3Int(1,0,0), new Vector3Int(-1,0,0), new Vector3Int(0,1,0), new Vector3Int(0,-1,0), new Vector3Int(0,0,1), new Vector3Int(0,0,-1) };

        public readonly Parameters P;
        readonly ScanCoverage coverage;
        readonly Dictionary<string,(int sequence, Vector3Int[] cells)> chunks = new Dictionary<string,(int, Vector3Int[])>();
        readonly Dictionary<Vector3Int,int> present = new Dictionary<Vector3Int,int>();
        readonly Dictionary<Vector3Int,Evidence> through = new Dictionary<Vector3Int,Evidence>(), stopped = new Dictionary<Vector3Int,Evidence>();
        readonly Dictionary<Vector3Int,float> newSince = new Dictionary<Vector3Int,float>(), missingSince = new Dictionary<Vector3Int,float>();
        readonly Dictionary<Vector3Int,bool> clear = new Dictionary<Vector3Int,bool>();
        readonly HashSet<Vector3Int> dirty = new HashSet<Vector3Int>();
        List<Change> parts = new List<Change>();
        readonly List<Change> changes = new List<Change>();
        int twinCells = -1, serial;

        public IReadOnlyList<Change> Changes => changes;
        /// <summary>Most of the scanned area does not match the twin: the twin is probably misaligned; show nothing.</summary>
        public bool AlignmentSuspect { get; private set; }
        public int Evaluations { get; private set; }
        public int PresentCells => present.Count;
        public int NewCells => newSince.Count;
        public int MissingCells => missingSince.Count;
        public int ThroughCells => through.Count;
        public int StoppedCells => stopped.Count;
        /// <summary>Diagnostics: cells New or Missing now, before persistence and clustering.</summary>
        public IEnumerable<Vector3Int> PendingNew => newSince.Keys;
        public IEnumerable<Vector3Int> PendingMissing => missingSince.Keys;

        public ChangeDetector(ScanCoverage coverage, Parameters parameters) { this.coverage = coverage; P = parameters; }

        float CellM => coverage.P.CellM;
        Vector3 Center(Vector3Int c) => coverage.Center(c);

        /// <summary>Compares every ray of one observation with the twin (fills <see cref="ScanCoverage.Observation.Free"/> and
        /// the stopped-short cells). Reads only the twin cells; thread-safe once the twin is loaded.</summary>
        public void Carve(ScanCoverage.Observation o)
        {
            o.Free = new Dictionary<Vector3Int,int>(); o.Stopped = new List<Vector3Int>();
            foreach (var pair in o.Points) Ray(o.HeadTwin, pair.Value, pair.Key, o);
        }

        void Ray(Vector3 head, Vector3 point, Vector3Int end, ScanCoverage.Observation o)
        {
            float c = CellM; Vector3 a = head / c, d = (point - head) / c;
            float length = d.magnitude; if (length < 1e-4f) return;
            var direction = d / length;
            float beyond = length + P.MaxBehindM / c;
            var cell = new Vector3Int(Mathf.FloorToInt(a.x), Mathf.FloorToInt(a.y), Mathf.FloorToInt(a.z));
            var step = new Vector3Int(direction.x > 0 ? 1 : -1, direction.y > 0 ? 1 : -1, direction.z > 0 ? 1 : -1);
            Vector3 next = default, delta = default;
            for (int i = 0; i < 3; i++)
            {
                if (Mathf.Abs(direction[i]) < 1e-9f) { next[i] = float.PositiveInfinity; delta[i] = float.PositiveInfinity; continue; }
                float boundary = direction[i] > 0 ? cell[i] + 1 - a[i] : a[i] - cell[i];
                next[i] = boundary / Mathf.Abs(direction[i]); delta[i] = 1 / Mathf.Abs(direction[i]);
            }
            bool wentThrough = false; // went through a twin surface before the end
            bool past = false; // beyond the cell where the ray ended
            for (int guard = 0; guard < 256; guard++)
            {
                int k = next.x < next.y ? (next.x < next.z ? 0 : 2) : (next.y < next.z ? 1 : 2);
                float t = next[k]; if (t > beyond) return;
                next[k] += delta[k]; cell[k] += step[k];
                if (cell == end) { past = true; continue; }
                if (!past && t > length) past = true;
                byte faces = coverage.Faces(cell); if (faces == 0) continue;
                if (!past)
                {
                    // In front of the end: a twin surface the ray went clearly through (a thick wall: each of its cells).
                    // Any twin cell it did not clearly pass ends the ray; nothing is claimed about the end then.
                    if (!Crossed(faces, Center(cell), head, point, direction, false)) return;
                    o.Free.TryGetValue(cell, out int n); o.Free[cell] = n + 1; wentThrough = true; continue;
                }
                // Behind the end, the first twin cell: did the ray stop clearly in front of it, with nothing twin before?
                if (!wentThrough && Crossed(faces, Center(cell), head, point, direction, true)) o.Stopped.Add(end);
                return;
            }
        }

        /// <summary>The surface in this twin cell faces the head on an axis the ray crosses steeply, and the ray ends at least
        /// EndMarginM behind it (or, with <paramref name="behind"/>, in front of it) along that axis.</summary>
        bool Crossed(byte faces, Vector3 center, Vector3 head, Vector3 point, Vector3 direction, bool behind)
        {
            for (int i = 0; i < 3; i++)
            {
                if ((faces & (3 << (2 * i))) == 0 || Mathf.Abs(direction[i]) < P.MinCrossing) continue;
                float towardHead = Mathf.Sign(head[i] - center[i]);
                float gap = towardHead * (behind ? point[i] - center[i] : center[i] - point[i]);
                if (gap >= P.EndMarginM) return true;
            }
            return false;
        }

        /// <summary>Takes one observation (after <see cref="ScanCoverage.Apply"/>): the chunk's present cells, the ray evidence,
        /// and the scene-mesh cells the coverage just confirmed.</summary>
        public void Apply(ScanCoverage.Observation o, List<Vector3Int> confirmed)
        {
            if (o.Id != null && (!chunks.TryGetValue(o.Id, out var old) || old.sequence <= o.Sequence))
            {
                if (old.cells != null) foreach (var cell in old.cells) Release(cell);
                var cells = o.Present.ToArray();
                foreach (var cell in cells) { present.TryGetValue(cell, out int n); present[cell] = n + 1; if (n == 0) dirty.Add(cell); }
                chunks[o.Id] = (o.Sequence, cells);
            }
            if (o.Free != null) foreach (var pair in o.Free) Count(through, pair.Key, pair.Value, o.HeadTwin);
            if (o.Stopped != null) foreach (var cell in o.Stopped) Count(stopped, cell, 1, o.HeadTwin);
            if (confirmed != null) foreach (var cell in confirmed) { dirty.Add(cell); for (int f = 0; f < 6; f++) dirty.Add(cell + Axes[f]); }
        }

        void Count(Dictionary<Vector3Int,Evidence> map, Vector3Int cell, int rays, Vector3 head)
        {
            if (!map.TryGetValue(cell, out var e)) map.Add(cell, e = new Evidence { FirstHead = head });
            e.Rays += rays;
            if (e.Confirmed || e.Rays < P.MinRays) return;
            if (Vector3.Distance(head, Center(cell)) <= coverage.P.ConfirmRangeM || Vector3.Distance(head, e.FirstHead) >= coverage.P.BaselineM)
            { e.Confirmed = true; dirty.Add(cell); }
        }

        void Release(Vector3Int cell)
        {
            if (!present.TryGetValue(cell, out int n)) return;
            if (n <= 1) { present.Remove(cell); dirty.Add(cell); } else present[cell] = n - 1;
        }

        public void RemoveChunk(string id)
        {
            if (!chunks.TryGetValue(id, out var old)) return;
            foreach (var cell in old.cells) Release(cell);
            chunks.Remove(id);
        }

        /// <summary>Forget everything observed (with <see cref="ScanCoverage.ClearObserved"/>).</summary>
        public void Clear()
        {
            chunks.Clear(); present.Clear(); through.Clear(); stopped.Clear(); newSince.Clear(); missingSince.Clear(); dirty.Clear();
            parts.Clear(); changes.Clear(); AlignmentSuspect = false;
        }

        bool IsNew(Vector3Int cell)
            => present.ContainsKey(cell) && coverage.Confirmed(cell) && stopped.TryGetValue(cell, out var e) && e.Confirmed && Clear(cell);
        bool IsMissing(Vector3Int cell)
            => through.TryGetValue(cell, out var e) && e.Confirmed && coverage.IsTwin(cell) && !present.ContainsKey(cell) && !coverage.SeenAlong(cell);

        /// <summary>In the part of the height band whose twin neighbours are all known, and no twin cell close by.</summary>
        bool Clear(Vector3Int cell)
        {
            if (clear.TryGetValue(cell, out bool value)) return value;
            var p = coverage.P; float z = Center(cell).z;
            value = z >= p.DatumZ - p.BandBelowM + p.CellM && z <= p.DatumZ + p.BandAboveM - P.TopMarginM;
            int r = P.ClearanceCells;
            for (int x = -r; value && x <= r; x++) for (int y = -r; value && y <= r; y++) for (int w = -r; value && w <= r; w++)
                if (coverage.IsTwin(cell + new Vector3Int(x, y, w))) value = false;
            clear[cell] = value; return value;
        }

        /// <summary>Brings the cell states up to date, clusters them and tracks the clusters. Call about once a second.</summary>
        /// <returns>Whether the list of changes (ids, kinds or cells) is different.</returns>
        public bool Evaluate(float now)
        {
            Evaluations++;
            if (coverage.TwinCells != twinCells)
            {
                // The twin grew (it loads in the background): every cell must be looked at again.
                twinCells = coverage.TwinCells; clear.Clear();
                foreach (var cell in present.Keys) dirty.Add(cell);
                foreach (var cell in through.Keys) dirty.Add(cell);
                foreach (var cell in stopped.Keys) dirty.Add(cell);
            }
            foreach (var cell in dirty)
            {
                Track(newSince, cell, IsNew(cell), now);
                Track(missingSince, cell, IsMissing(cell), now);
            }
            dirty.Clear();
            var summary = coverage.Summarize();
            AlignmentSuspect = summary.Known >= P.GateBlocks && summary.Ratio < P.GateRatio;

            var found = new List<Change>();
            Cluster(newSince, CandidateKind.New, now, found);
            Cluster(missingSince, CandidateKind.Missing, now, found);
            parts = Follow(parts, found, now);
            string before = Signature(changes);
            changes.Clear();
            Pair(parts, changes);
            changes.Sort((a, b) => b.AreaM2 != a.AreaM2 ? b.AreaM2.CompareTo(a.AreaM2) : string.CompareOrdinal(a.Id, b.Id));
            return Signature(changes) != before;
        }

        static void Track(Dictionary<Vector3Int,float> since, Vector3Int cell, bool on, float now)
        {
            if (!on) since.Remove(cell);
            else if (!since.ContainsKey(cell)) since.Add(cell, now);
        }

        void Cluster(Dictionary<Vector3Int,float> since, CandidateKind kind, float now, List<Change> found)
        {
            var cells = new HashSet<Vector3Int>();
            foreach (var pair in since) if (now - pair.Value >= P.PersistS) cells.Add(pair.Key);
            var queue = new Queue<Vector3Int>(); var member = new List<Vector3Int>();
            while (cells.Count > 0)
            {
                var e = cells.GetEnumerator(); e.MoveNext(); var seed = e.Current;
                cells.Remove(seed); queue.Enqueue(seed); member.Clear();
                while (queue.Count > 0)
                {
                    var c = queue.Dequeue(); member.Add(c);
                    for (int x = -1; x <= 1; x++) for (int y = -1; y <= 1; y++) for (int z = -1; z <= 1; z++)
                    {
                        var n = new Vector3Int(c.x + x, c.y + y, c.z + z);
                        if (cells.Remove(n)) queue.Enqueue(n);
                    }
                }
                if (member.Count < P.MinCells) continue;
                var change = Describe(member.ToArray(), kind);
                if (change.Shape.x < P.MinExtentM - 1e-3f || change.Shape.y < P.MinBreadthM - 1e-3f) continue;
                if (change.SurfaceM2 < P.MinSurfaceM2 - 1e-4f) continue;
                if (!NearScanned(change)) continue;
                found.Add(change);
            }
        }

        Change Describe(Vector3Int[] cells, CandidateKind kind)
        {
            Array.Sort(cells, (a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.y != b.y ? a.y.CompareTo(b.y) : a.z.CompareTo(b.z));
            var min = cells[0]; var max = cells[0]; var sum = Vector3.zero;
            foreach (var c in cells) { min = Vector3Int.Min(min, c); max = Vector3Int.Max(max, c); sum += Center(c); }
            var centroid = sum / cells.Length;
            float surface = 0;
            if (kind == CandidateKind.Missing && coverage.HasTwinArea) foreach (var c in cells) surface += coverage.TwinArea(c); else surface = cells.Length * CellM * CellM;
            return new Change { SurfaceM2 = surface, Kind = kind, Cells = cells, Min = (Vector3)min * CellM, Max = (Vector3)(max + Vector3Int.one) * CellM, Centroid = centroid, AreaM2 = cells.Length * CellM * CellM, Shape = Lengths(cells, centroid) };
        }

        /// <summary>Lengths along the principal axes of the cell centres, longest first. Cell centres spread over L metres
        /// have a variance of (L² − cell²) / 12, so L = √(12 λ + cell²): one cell thick is one cell, a line of cells along
        /// a diagonal is still thin.</summary>
        public Vector3 Lengths(Vector3Int[] cells, Vector3 centroid)
        {
            float xx = 0, xy = 0, xz = 0, yy = 0, yz = 0, zz = 0;
            foreach (var c in cells)
            {
                var d = Center(c) - centroid;
                xx += d.x * d.x; xy += d.x * d.y; xz += d.x * d.z; yy += d.y * d.y; yz += d.y * d.z; zz += d.z * d.z;
            }
            float n = cells.Length;
            var e = Eigenvalues(xx / n, xy / n, xz / n, yy / n, yz / n, zz / n);
            float c2 = CellM * CellM;
            return new Vector3(Mathf.Sqrt(12 * Mathf.Max(0, e.x) + c2), Mathf.Sqrt(12 * Mathf.Max(0, e.y) + c2), Mathf.Sqrt(12 * Mathf.Max(0, e.z) + c2));
        }

        /// <summary>Eigenvalues of a symmetric 3×3 matrix, largest first (closed form, Smith 1961).</summary>
        static Vector3 Eigenvalues(float a, float b, float c, float d, float e, float f)
        {
            // [a b c; b d e; c e f]
            double p1 = b * b + c * c + e * e;
            if (p1 < 1e-12)
            {
                var diagonal = new[] { a, d, f }; Array.Sort(diagonal); return new Vector3(diagonal[2], diagonal[1], diagonal[0]);
            }
            double q = (a + d + f) / 3.0;
            double p2 = (a - q) * (a - q) + (d - q) * (d - q) + (f - q) * (f - q) + 2 * p1;
            double p = Math.Sqrt(p2 / 6);
            double b11 = (a - q) / p, b12 = b / p, b13 = c / p, b22 = (d - q) / p, b23 = e / p, b33 = (f - q) / p;
            double r = (b11 * (b22 * b33 - b23 * b23) - b12 * (b12 * b33 - b23 * b13) + b13 * (b12 * b23 - b22 * b13)) / 2;
            double phi = r <= -1 ? Math.PI / 3 : r >= 1 ? 0 : Math.Acos(r) / 3;
            double e1 = q + 2 * p * Math.Cos(phi), e3 = q + 2 * p * Math.Cos(phi + 2 * Math.PI / 3), e2 = 3 * q - e1 - e3;
            return new Vector3((float)e1, (float)e2, (float)e3);
        }

        /// <summary>Only where the wearer has scanned: a Scanned block under the cluster or next to it.</summary>
        bool NearScanned(Change change)
        {
            var low = coverage.BlockOf(change.Min); var high = coverage.BlockOf(change.Max - Vector3.one * (CellM * .5f));
            for (int x = low.x - 1; x <= high.x + 1; x++) for (int y = low.y - 1; y <= high.y + 1; y++)
                if (coverage.State(new Vector2Int(x, y)) == BlockState.Scanned) return true;
            return false;
        }

        /// <summary>Matches this evaluation's clusters with the last ones (same kind, sharing a cell or centres within 0.5 m),
        /// so a change keeps its id while it grows. A stable change missing from a few evaluations is kept meanwhile.</summary>
        List<Change> Follow(List<Change> previous, List<Change> found, float now)
        {
            var result = new List<Change>(); var taken = new HashSet<Change>();
            foreach (var change in found)
            {
                var cells = new HashSet<Vector3Int>(change.Cells);
                Change best = null; int bestShared = 0; float bestDistance = .5f;
                foreach (var old in previous)
                {
                    if (old.Kind != change.Kind || taken.Contains(old)) continue;
                    int shared = 0; foreach (var c in old.Cells) if (cells.Contains(c)) shared++;
                    float distance = Vector3.Distance(old.Centroid, change.Centroid);
                    if (shared > bestShared || bestShared == 0 && shared == 0 && distance < bestDistance) { best = old; bestShared = shared; bestDistance = distance; }
                }
                if (best != null)
                {
                    taken.Add(best);
                    change.Id = best.Id; change.FirstSeen = best.FirstSeen; change.Evaluations = best.Evaluations + 1;
                    change.Stable = best.Stable || change.Evaluations >= P.StableEvaluations;
                }
                else { change.Id = (change.Kind == CandidateKind.New ? "new-" : "missing-") + (++serial).ToString("D5"); change.FirstSeen = now; change.Evaluations = 1; change.Stable = P.StableEvaluations <= 1; }
                result.Add(change);
            }
            foreach (var old in previous)
                if (!taken.Contains(old) && old.Stable && ++old.Missed <= P.GraceEvaluations) result.Add(old);
            return result;
        }

        /// <summary>Stable parts, with a Missing and a New of similar size close together joined into one Changed.</summary>
        void Pair(List<Change> members, List<Change> output)
        {
            var options = new List<(float distance, Change missing, Change added)>();
            foreach (var m in members) if (m.Stable && m.Kind == CandidateKind.Missing)
                foreach (var n in members) if (n.Stable && n.Kind == CandidateKind.New)
                {
                    float distance = Vector3.Distance(m.Centroid, n.Centroid);
                    float ratio = Mathf.Max(m.Cells.Length, n.Cells.Length) / (float)Mathf.Max(1, Mathf.Min(m.Cells.Length, n.Cells.Length));
                    if (distance <= P.PairDistanceM && ratio <= P.PairSizeRatio) options.Add((distance, m, n));
                }
            options.Sort((a, b) => a.distance != b.distance ? a.distance.CompareTo(b.distance) : string.CompareOrdinal(a.missing.Id + a.added.Id, b.missing.Id + b.added.Id));
            var used = new HashSet<Change>();
            foreach (var (_, m, n) in options)
            {
                if (used.Contains(m) || used.Contains(n)) continue;
                used.Add(m); used.Add(n);
                output.Add(new Change { Id = "changed-" + m.Id + "-" + n.Id, Kind = CandidateKind.Changed, Cells = m.Cells, PairedCells = n.Cells, Min = m.Min, Max = m.Max, Centroid = m.Centroid,
                    AreaM2 = Mathf.Max(m.AreaM2, n.AreaM2), SurfaceM2 = m.SurfaceM2, Shape = m.Shape, Evaluations = Mathf.Min(m.Evaluations, n.Evaluations), Stable = true, FirstSeen = Mathf.Min(m.FirstSeen, n.FirstSeen) });
            }
            foreach (var m in members) if (m.Stable && !used.Contains(m)) output.Add(m);
        }

        static string Signature(List<Change> list)
        {
            var text = new System.Text.StringBuilder();
            foreach (var c in list) text.Append(c.Id).Append(':').Append(c.Cells.Length).Append(':').Append(c.PairedCells?.Length ?? 0).Append('/');
            return text.ToString();
        }

        /// <summary>The cell in which a twin point lies, for callers holding twin coordinates.</summary>
        public Vector3Int Cell(Vector3 twinPoint) => coverage.Cell(twinPoint);
    }
}
