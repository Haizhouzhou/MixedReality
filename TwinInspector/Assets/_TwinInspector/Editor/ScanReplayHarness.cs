using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace TwinInspector.Editor
{
    /// <summary>
    /// Runs a scan recording (.tirec) through auto compare offline, in the Editor and without Play mode: coverage, ray
    /// evidence, clusters and candidates, in recording time, as the app does it (views every 0.25 m, sweeps every 1 m,
    /// evaluations every second). The twin's cells come from a cache the app writes in Play mode
    /// (<c>tools/unity/compare_twin_cache.cs</c>), so a run takes seconds and the rules can be tuned against real headset data.
    /// Edits change the twin before the run, to see whether a known change would be found in real data: removing twin cells
    /// inside a box makes what is really there "new"; adding a box to the twin makes it "missing".
    /// </summary>
    public static class ScanReplayHarness
    {
        const string TwinMagic = "TWCELLS2";

        public sealed class Edit
        {
            public Vector3 Min, Max; public bool Add; public string Name;
            public bool Contains(Vector3 p) => p.x >= Min.x && p.y >= Min.y && p.z >= Min.z && p.x <= Max.x && p.y <= Max.y && p.z <= Max.z;
        }

        public sealed class Options
        {
            public ScanCoverage.Parameters Coverage = ScanCoverage.Parameters.Default;
            public ChangeDetector.Parameters Changes = ChangeDetector.Parameters.Default;
            public List<Edit> Edits = new List<Edit>();
            /// <summary>A top view (PNG) of twin, scanned blocks, pending cells, changes and the head path; null for none.</summary>
            public string ImagePath;
            /// <summary>The changes with their cell centres (twin coordinates), for drawing them in Play mode; null for none.</summary>
            public string JsonPath;
            /// <summary>Stop after this many seconds of recording.</summary>
            public float Until = float.MaxValue;
            /// <summary>Called at the end with the detector and coverage, for diagnostics.</summary>
            public Action<ChangeDetector, ScanCoverage> Inspect;
            /// <summary>Applied in twin space after every recorded alignment: a deliberately wrong alignment, to test that alignment
            /// error does not turn into changes.</summary>
            public Matrix4x4 Misalign = Matrix4x4.identity;
        }

        public static void SaveTwin(ScanCoverage coverage, string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using var w = new BinaryWriter(File.Create(path));
            w.Write(Encoding.ASCII.GetBytes(TwinMagic)); w.Write(coverage.P.CellM); w.Write(coverage.P.DatumZ); w.Write(coverage.TwinCells);
            foreach (var pair in coverage.TwinItems) { w.Write(pair.Key.x); w.Write(pair.Key.y); w.Write(pair.Key.z); w.Write(pair.Value); w.Write(coverage.TwinArea(pair.Key)); }
        }

        public static Dictionary<Vector3Int, byte> LoadTwin(string path, out float cellM, out float datumZ) => LoadTwin(path, out cellM, out datumZ, out _);
        public static Dictionary<Vector3Int, byte> LoadTwin(string path, out float cellM, out float datumZ, out Dictionary<Vector3Int, float> area)
        {
            using var r = new BinaryReader(File.OpenRead(path));
            if (Encoding.ASCII.GetString(r.ReadBytes(TwinMagic.Length)) != TwinMagic) throw new InvalidDataException("Not a twin cell cache: " + path);
            cellM = r.ReadSingle(); datumZ = r.ReadSingle(); int n = r.ReadInt32();
            var cells = new Dictionary<Vector3Int, byte>(n); area = new Dictionary<Vector3Int, float>(n);
            for (int i = 0; i < n; i++) { var key = new Vector3Int(r.ReadInt32(), r.ReadInt32(), r.ReadInt32()); cells[key] = r.ReadByte(); area[key] = r.ReadSingle(); }
            return cells;
        }

        public static string Run(string recordingPath, string twinPath, Options options)
        {
            var started = DateTime.Now;
            var records = ScanRecording.Load(recordingPath, out string problem);
            var twin = LoadTwin(twinPath, out float cellM, out float datumZ, out var twinArea);
            var p = options.Coverage; p.DatumZ = datumZ;
            if (Mathf.Abs(p.CellM - cellM) > 1e-5f) throw new ArgumentException($"The cache has {cellM} m cells, the parameters {p.CellM} m");
            var report = new StringBuilder();
            report.AppendLine($"recording {Path.GetFileName(recordingPath)}: {records.Count} records{(problem != null ? " (" + problem + ")" : "")}; twin {twin.Count} cells");

            // Edits: a removed region makes what is really there "new"; an added box (its surface cells) makes it "missing".
            foreach (var e in options.Edits)
            {
                int changed = 0;
                if (!e.Add) { foreach (var key in new List<Vector3Int>(twin.Keys)) if (e.Contains(((Vector3)key + Vector3.one * .5f) * cellM)) { twin.Remove(key); twinArea.Remove(key); changed++; } }
                else
                {
                    var min = Vector3Int.FloorToInt(e.Min / cellM); var max = Vector3Int.FloorToInt(e.Max / cellM);
                    // The box's real surface (sides and top), shared by its surface cells: a small box is not a cell-sized one.
                    var size = e.Max - e.Min; float surface = 2 * (size.x + size.y) * size.z + size.x * size.y; int faceCells = 0;
                    for (int x = min.x; x <= max.x; x++) for (int y = min.y; y <= max.y; y++) for (int z = min.z; z <= max.z; z++)
                        if (x == min.x || x == max.x || y == min.y || y == max.y || z == max.z) faceCells++;
                    for (int x = min.x; x <= max.x; x++) for (int y = min.y; y <= max.y; y++) for (int z = min.z; z <= max.z; z++)
                    {
                        byte faces = 0;
                        if (x == min.x) faces |= 2; if (x == max.x) faces |= 1; if (y == min.y) faces |= 8; if (y == max.y) faces |= 4; if (z == max.z) faces |= ScanCoverage.Up;
                        if (faces == 0) continue;
                        var key = new Vector3Int(x, y, z); twin.TryGetValue(key, out byte old); twin[key] = (byte)(old | faces); changed++;
                        twinArea.TryGetValue(key, out float a); twinArea[key] = a + surface / Mathf.Max(1, faceCells);
                    }
                }
                report.AppendLine($"edit {e.Name}: {(e.Add ? "added" : "removed")} {changed} twin cells in {e.Min}..{e.Max}");
            }

            var coverage = new ScanCoverage(p); coverage.AddTwin("cache", twin, twinArea);
            var detector = new ChangeDetector(coverage, options.Changes);
            var chunks = new Dictionary<string, Vector3[]>();
            var confirmed = new List<Vector3Int>();
            var path = new List<Vector3>();
            Matrix4x4 matrix = Matrix4x4.identity, reference = Matrix4x4.identity; bool aligned = false;
            Vector3 head = Vector3.zero; bool hasHead = false;
            Vector3 viewedAt = new Vector3(float.NaN, 0, 0), sweptAt = new Vector3(float.NaN, 0, 0);
            float nextEvaluation = 0, now = 0; int sequence = 0, observations = 0, clears = 0, views = 0;
            var firstSeen = new Dictionary<string, float>();
            // Every change shown at some point, as it was when last shown: one that comes and goes is still seen by the wearer.
            var ever = new Dictionary<string, ChangeDetector.Change>(); var everFrom = new Dictionary<string, float>(); var everUntil = new Dictionary<string, float>();
            void Remember() { foreach (var c in detector.Changes) { ever[c.Id] = c; if (!everFrom.ContainsKey(c.Id)) everFrom[c.Id] = now; everUntil[c.Id] = now; } }

            void Observe(string id, Vector3[] vertices)
            {
                if (!aligned || !hasHead || vertices == null) return;
                var o = ScanCoverage.Observe(vertices, matrix, head, p); o.Id = id; o.Sequence = ++sequence;
                detector.Carve(o);
                confirmed.Clear(); coverage.Apply(o, now, confirmed); detector.Apply(o, confirmed); observations++;
            }

            foreach (var r in records)
            {
                if (r.Time > options.Until) break;
                now = Mathf.Max(now, r.Time);
                switch (r.Type)
                {
                    case ScanRecordType.Alignment:
                        matrix = options.Misalign * r.Matrix;
                        if (aligned && hasHead)
                        {
                            float moved = Vector3.Distance(matrix.MultiplyPoint3x4(head), reference.MultiplyPoint3x4(head));
                            float turned = Vector3.Angle(matrix.MultiplyVector(Vector3.forward), reference.MultiplyVector(Vector3.forward));
                            if (moved > .5f || turned > 5) { coverage.ClearObserved(); detector.Clear(); clears++; viewedAt.x = float.NaN; foreach (var c in chunks) Observe(c.Key, c.Value); }
                        }
                        reference = matrix; aligned = true;
                        break;
                    case ScanRecordType.Pose:
                        head = r.Position; hasHead = true; path.Add(head);
                        break;
                    case ScanRecordType.Chunk:
                        chunks[r.Text] = r.Vertices; Observe(r.Text, r.Vertices);
                        break;
                    case ScanRecordType.Remove:
                        chunks.Remove(r.Text); detector.RemoveChunk(r.Text);
                        break;
                }
                if (!aligned || !hasHead) continue;
                var headTwin = matrix.MultiplyPoint3x4(head);
                if (float.IsNaN(viewedAt.x) || Vector3.Distance(headTwin, viewedAt) >= .25f) { viewedAt = headTwin; coverage.SetInView(coverage.VisibleFrom(headTwin), now); views++; }
                if (float.IsNaN(sweptAt.x) || Vector3.Distance(head, sweptAt) >= 1)
                {
                    sweptAt = head; float range = p.MaxRangeM;
                    foreach (var c in chunks)
                    {
                        var b = new Bounds(c.Value.Length > 0 ? c.Value[0] : Vector3.zero, Vector3.zero); foreach (var v in c.Value) b.Encapsulate(v);
                        if (b.SqrDistance(head) <= range * range) Observe(c.Key, c.Value);
                    }
                }
                if (now >= nextEvaluation)
                {
                    nextEvaluation = now + 1; detector.Evaluate(now); Remember();
                    foreach (var c in detector.Changes) if (!firstSeen.ContainsKey(c.Id)) firstSeen[c.Id] = now;
                }
            }
            // A few more seconds standing still at the end, so the last changes settle.
            for (int i = 0; i < 6; i++) { now += 1; detector.Evaluate(now); Remember(); foreach (var c in detector.Changes) if (!firstSeen.ContainsKey(c.Id)) firstSeen[c.Id] = now; }

            options.Inspect?.Invoke(detector, coverage);
            var s = coverage.Summarize();
            report.AppendLine(F($"time {now:F1} s, observations {observations}, views {views}, clears {clears}, run {(DateTime.Now - started).TotalSeconds:F1} s"));
            report.AppendLine(F($"blocks known {s.Known}, scanned {s.Scanned}, partial {s.Partial}, no twin {s.NoTwin}, ratio {s.Ratio:P0}; alignment suspect {detector.AlignmentSuspect}"));
            report.AppendLine(F($"cells present {detector.PresentCells}, through {detector.ThroughCells}, stopped {detector.StoppedCells}, pending new {detector.NewCells}, pending missing {detector.MissingCells}"));
            var final = new HashSet<string>(); foreach (var c in detector.Changes) final.Add(c.Id);
            foreach (var c in ever.Values)
                if (!final.Contains(c.Id)) report.AppendLine(F($"  shown for a while: {c.Kind} {c.Id} cells {c.Cells.Length} surface {c.SurfaceM2:F2} m² at ({c.Centroid.x:F1}, {c.Centroid.y:F1}) from {everFrom[c.Id]:F0} s to {everUntil[c.Id]:F0} s"));
            report.AppendLine($"changes {detector.Changes.Count}, hints {detector.Hints.Count}:");
            foreach (var c in detector.Changes)
            {
                report.AppendLine(F($"  {c.Kind,-8} {c.Id,-34} cells {c.Cells.Length,4}{(c.PairedCells != null ? "+" + c.PairedCells.Length : "")}  area {c.AreaM2:F2} m²  centre ({c.Centroid.x:F1}, {c.Centroid.y:F1}, {c.Centroid.z:F1})  size {c.Extent.x:F1}×{c.Extent.y:F1}×{c.Extent.z:F1} m  shape {c.Shape.x:F2}/{c.Shape.y:F2}/{c.Shape.z:F2}  surface {c.SurfaceM2:F2} m²  first {(firstSeen.TryGetValue(c.Id, out float f) ? f : -1):F0} s"));
                if (c.PairedCells != null)
                {
                    var lo = c.PairedCells[0]; var hi = lo; var sum = Vector3.zero;
                    foreach (var x in c.PairedCells) { lo = Vector3Int.Min(lo, x); hi = Vector3Int.Max(hi, x); sum += coverage.Center(x); }
                    var m = sum / c.PairedCells.Length; var e = (Vector3)(hi - lo + Vector3Int.one) * cellM;
                    report.AppendLine(F($"           now at ({m.x:F1}, {m.y:F1}, {m.z:F1})  size {e.x:F1}×{e.y:F1}×{e.z:F1} m"));
                }
            }
            foreach (var h in detector.Hints)
                report.AppendLine(F($"  hint {h.Kind,-8} {h.Id,-12} cells {h.Cells.Length,4}  surface {h.SurfaceM2:F2} m²  centre ({h.Centroid.x:F1}, {h.Centroid.y:F1}, {h.Centroid.z:F1})  close share {h.CloseShare:P0}{(h.Strong ? " strong" : "")}  looked {h.LookedS:F0} s"));
            if (options.JsonPath != null)
            {
                var list = new List<object>();
                float[][] Centres(Vector3Int[] cells) => cells == null ? null : Array.ConvertAll(cells, c => new[] { (c.x + .5f) * cellM, (c.y + .5f) * cellM, (c.z + .5f) * cellM });
                foreach (var c in detector.Changes) list.Add(new { id = c.Id, kind = c.Kind.ToString(), surface = c.SurfaceM2, centre = new[] { c.Centroid.x, c.Centroid.y, c.Centroid.z }, cells = Centres(c.Cells), paired = Centres(c.PairedCells) });
                var everList = new List<object>();
                foreach (var c in ever.Values) everList.Add(new { id = c.Id, kind = c.Kind.ToString(), surface = c.SurfaceM2, centre = new[] { c.Centroid.x, c.Centroid.y, c.Centroid.z }, cells = Centres(c.Cells), from = everFrom[c.Id], until = everUntil[c.Id] });
                var hintList = new List<object>();
                foreach (var h in detector.Hints) hintList.Add(new { id = h.Id, kind = h.Kind.ToString(), surface = h.SurfaceM2, close_share = h.CloseShare, strong = h.Strong, centre = new[] { h.Centroid.x, h.Centroid.y, h.Centroid.z }, cells = Centres(h.Cells) });
                File.WriteAllText(options.JsonPath, Newtonsoft.Json.JsonConvert.SerializeObject(new { cell_m = cellM, changes = list, hints = hintList, ever = everList }));
            }
            if (options.ImagePath != null) { Draw(options.ImagePath, coverage, detector, twin, path, matrix, options.Edits); report.AppendLine("image " + options.ImagePath); }
            return report.ToString();
        }

        static string F(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);

        /// <summary>Top view, 4 px per cell: twin (grey, darker with more cells in the column), scanned blocks (green tint),
        /// pending New (yellow) and Missing (pink) cells, changes (New green, Missing red, Changed blue and its new place cyan),
        /// edits (outlined white), the head path (white).</summary>
        static void Draw(string file, ScanCoverage coverage, ChangeDetector detector, Dictionary<Vector3Int, byte> twin, List<Vector3> path, Matrix4x4 matrix, List<Edit> edits)
        {
            const int S = 4;
            var min = new Vector2Int(int.MaxValue, int.MaxValue); var max = new Vector2Int(int.MinValue, int.MinValue);
            foreach (var h in path) { var t = coverage.Cell(matrix.MultiplyPoint3x4(h)); min = Vector2Int.Min(min, new Vector2Int(t.x, t.y)); max = Vector2Int.Max(max, new Vector2Int(t.x, t.y)); }
            min -= Vector2Int.one * 30; max += Vector2Int.one * 30;
            int w = (max.x - min.x + 1) * S, h2 = (max.y - min.y + 1) * S;
            var pixels = new Color32[w * h2];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = new Color32(16, 16, 20, 255);
            void Cell(int x, int y, Color32 c, bool small = false)
            {
                int px = (x - min.x) * S, py = (y - min.y) * S; if (px < 0 || py < 0 || px >= w || py >= h2) return;
                for (int a = small ? 1 : 0; a < (small ? S - 1 : S); a++) for (int b = small ? 1 : 0; b < (small ? S - 1 : S); b++) pixels[(py + b) * w + px + a] = c;
            }
            float cell = coverage.P.CellM; int per = Mathf.RoundToInt(coverage.P.BlockM / cell);
            foreach (var pair in coverage.Blocks)
            {
                var state = coverage.State(pair.Value); if (state == BlockState.Unknown || state == BlockState.Unscanned) continue;
                var tint = state == BlockState.Scanned ? new Color32(20, 60, 28, 255) : state == BlockState.Partial ? new Color32(60, 48, 16, 255) : new Color32(20, 30, 70, 255);
                for (int x = 0; x < per; x++) for (int y = 0; y < per; y++) Cell(pair.Key.x * per + x, pair.Key.y * per + y, tint);
            }
            var columns = new Dictionary<Vector2Int, int>();
            foreach (var key in twin.Keys) { var c = new Vector2Int(key.x, key.y); columns.TryGetValue(c, out int n); columns[c] = n + 1; }
            foreach (var pair in columns) { byte g = (byte)Mathf.Clamp(70 + pair.Value * 12, 70, 200); Cell(pair.Key.x, pair.Key.y, new Color32(g, g, g, 255), true); }
            foreach (var c in detector.PendingMissing) Cell(c.x, c.y, new Color32(255, 120, 200, 255), true);
            foreach (var c in detector.PendingNew) Cell(c.x, c.y, new Color32(255, 230, 60, 255), true);
            foreach (var change in detector.Changes)
            {
                var colour = change.Kind == CandidateKind.New ? new Color32(40, 255, 90, 255) : change.Kind == CandidateKind.Missing ? new Color32(255, 50, 40, 255) : new Color32(70, 120, 255, 255);
                foreach (var c in change.Cells) Cell(c.x, c.y, colour);
                if (change.PairedCells != null) foreach (var c in change.PairedCells) Cell(c.x, c.y, new Color32(60, 230, 255, 255));
            }
            foreach (var e in edits)
            {
                var a = coverage.Cell(e.Min); var b = coverage.Cell(e.Max);
                for (int x = a.x; x <= b.x; x++) { Cell(x, a.y, Color.white, true); Cell(x, b.y, Color.white, true); }
                for (int y = a.y; y <= b.y; y++) { Cell(a.x, y, Color.white, true); Cell(b.x, y, Color.white, true); }
            }
            foreach (var hp in path)
            {
                var t = matrix.MultiplyPoint3x4(hp); int px = Mathf.RoundToInt((t.x / cell - min.x) * S), py = Mathf.RoundToInt((t.y / cell - min.y) * S);
                if (px >= 0 && py >= 0 && px < w && py < h2) pixels[py * w + px] = new Color32(255, 255, 255, 255);
            }
            var texture = new Texture2D(w, h2, TextureFormat.RGBA32, false);
            try { texture.SetPixels32(pixels); texture.Apply(); Directory.CreateDirectory(Path.GetDirectoryName(file)); File.WriteAllBytes(file, texture.EncodeToPNG()); }
            finally { UnityEngine.Object.DestroyImmediate(texture); }
        }
    }
}
