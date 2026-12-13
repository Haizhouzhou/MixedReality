using System;
using System.Collections.Generic;
using UnityEngine;

namespace TwinInspector
{
    /// <summary>
    /// The changes auto compare found (<see cref="ChangeDetector"/>), as candidates for the list, the 3D markers and the picker:
    /// select one, confirm it as an annotation (its cells kept as the region) or dismiss it. A dismissal is kept per scan, as a
    /// sphere around the change, so the same thing is not offered again in a later session; a confirmed change is not offered
    /// again while its annotation exists. Shown while auto compare is on and the alignment is not suspect.
    /// </summary>
    public sealed class ChangeCandidates : MonoBehaviour
    {
        AppBootstrap app;
        DismissedDocument dismissed; string dismissedPath;
        readonly List<Candidate> visible = new List<Candidate>();
        readonly Dictionary<string, Candidate> known = new Dictionary<string, Candidate>();
        readonly Dictionary<string, ChangeDetector.Change> changes = new Dictionary<string, ChangeDetector.Change>();
        string signature;
        /// <summary>Clear changes first, then hints (places to look at), strong hints before the others.</summary>
        public IReadOnlyList<Candidate> Candidates => visible;
        public int HintCount { get; private set; }
        public Candidate Selected { get; private set; }
        public AnnotationType PendingType { get; set; }
        /// <summary>Candidates are offered: auto compare on and the twin not suspected to be misaligned.</summary>
        public bool Visible => app && app.Compare && app.Compare.Enabled && !AlignmentSuspect;
        public bool AlignmentSuspect => app && app.Compare && app.Compare.Detector != null && app.Compare.Detector.AlignmentSuspect;
        /// <summary>The alignment is being changed: markers would be in the wrong place.</summary>
        public bool Paused => app && app.Compare && app.Compare.PausedReason == "text.comparePausedAlign";
        public int DismissedCount => dismissed?.items.Count ?? 0;
        /// <summary>Demo day: only New changes, and New hints that still differ seen from close by (strong). A poster panel
        /// standing in front of the old wall also hides it, which would show a confusing Missing box behind it.</summary>
        public bool NewOnly { get => newOnly; set { if (newOnly == value) return; newOnly = value; Rebuild(); } }
        /// <summary>Of the smaller "to check" hints, only strong New ones are offered (demo day: a first-time wearer sees clear
        /// changes of every kind, but not the faint missing or moved hints meant for an inspector who walks).</summary>
        public bool StrongNewHintsOnly { get => strongNewHintsOnly; set { if (strongNewHintsOnly == value) return; strongNewHintsOnly = value; Rebuild(); } }
        bool strongNewHintsOnly;

        /// <summary>Whether a hint is offered under these switches (pure, for tests).</summary>
        public static bool OffersHint(bool newOnly, bool strongNewOnly, CandidateKind kind, bool strong) => !(newOnly || strongNewOnly) || kind == CandidateKind.New && strong;
        bool newOnly;
        public event Action Changed;

        public void Initialize(AppBootstrap application)
        {
            app = application;
            string scan = app.Space.Storage;
            dismissedPath = TwinPaths.SaveFile("compare", scan + "-dismissed");
            dismissed = JsonStore.Read<DismissedDocument>(dismissedPath) ?? new DismissedDocument { scan = scan };
            if (dismissed.schema != "twin-dismissed/1" || dismissed.scan != scan) { DevLog.Write("Compare dismissals ignored: schema/scan mismatch"); dismissed = new DismissedDocument { scan = scan }; }
            app.Compare.Evaluated += Rebuild; app.Compare.Changed += Rebuild; app.Annotations.Changed += AnnotationChanged;
            Rebuild();
        }

        public ChangeDetector.Change ChangeOf(Candidate c) => c != null && changes.TryGetValue(c.id, out var change) ? change : null;
        public float CellM => app.Compare.Coverage.P.CellM;

        /// <summary>Whether a candidate's marker and cells are on screen now. In Reality there is no twin to clip against.</summary>
        public bool Shown(Candidate c) => Visible && !Paused && (app.Style.Mode == ViewMode.Passthrough || app.Style.PlacementVisible(c.CentroidWorld(app.Root)));

        public void Select(Candidate candidate)
        {
            Selected = null; app.Annotations.Select(null);
            Selected = candidate; PendingType = candidate?.Type ?? AnnotationType.Note; Notify(true);
        }

        void AnnotationChanged()
        {
            if (app.Annotations.Selected != null && Selected != null) Selected = null;
            Rebuild();
        }

        void Rebuild()
        {
            if (!this || !app || !app.Compare || app.Compare.Detector == null) return;
            visible.Clear(); changes.Clear(); HintCount = 0;
            if (Visible)
            {
                foreach (var change in app.Compare.Detector.Changes)
                {
                    if (newOnly && change.Kind != CandidateKind.New) continue;
                    if (Suppressed(change)) continue;
                    var c = Make(change); visible.Add(c); changes[c.id] = change;
                    if (visible.Count >= 100) break;
                }
                var hints = new List<ChangeDetector.Hint>(app.Compare.Detector.Hints);
                hints.Sort((a, b) => a.Strong != b.Strong ? (a.Strong ? -1 : 1) : b.Cells.Length.CompareTo(a.Cells.Length));
                foreach (var hint in hints)
                {
                    if (visible.Count >= 100) break;
                    if (!OffersHint(newOnly, strongNewHintsOnly, hint.Kind, hint.Strong)) continue;
                    var change = AsChange(hint); if (Suppressed(change)) continue;
                    var c = Make(change); c.hint = true; c.strong = hint.Strong; visible.Add(c); changes[c.id] = change; HintCount++;
                }
            }
            if (Selected != null) Selected = visible.Find(c => c.id == Selected.id);
            Notify(false);
        }

        void Notify(bool force)
        {
            var text = new System.Text.StringBuilder().Append(Visible).Append(Paused).Append(Selected?.id).Append('|');
            foreach (var c in visible) text.Append(c.id).Append(':').Append(c.chunk_or_tile_version).Append('/');
            string next = text.ToString();
            if (!force && next == signature) return;
            signature = next; Changed?.Invoke();
        }

        /// <summary>A hint in the shape of a change, so it is listed, drawn, confirmed and dismissed the same way.</summary>
        ChangeDetector.Change AsChange(ChangeDetector.Hint hint) => new ChangeDetector.Change
        {
            Id = hint.Id, Kind = hint.Kind, Cells = hint.Cells, Min = hint.Min, Max = hint.Max, Centroid = hint.Centroid,
            AreaM2 = hint.Cells.Length * CellM * CellM, SurfaceM2 = hint.SurfaceM2, Stable = true,
        };

        Candidate Make(ChangeDetector.Change change)
        {
            if (!known.TryGetValue(change.Id, out var c)) { c = new Candidate { id = change.Id, first_seen_utc = DateTime.UtcNow.ToString("O"), chunk_or_tile = "compare", space = CandidateSpace.TwinLocal }; known[change.Id] = c; }
            c.kind = change.Kind;
            // The label stands just above the middle of its top.
            c.centroid = TwinRoot.Array(change.Top + new Vector3(0, 0, .05f));
            c.normal = new[] { 0f, 0f, 1f };
            c.extent_m = TwinRoot.Array(change.Extent);
            c.hull = Footprint(change.Cells, change.Min.z, CellM);
            c.area_m2 = change.AreaM2;
            c.confidence = Mathf.Clamp01(change.Cells.Length / (3f * app.Compare.Detector.P.MinCells));
            // Bumped when its cells change, so the visuals rebuild it.
            c.chunk_or_tile_version = change.Cells.Length * 7919 + (change.PairedCells?.Length ?? 0);
            c.hint = false; c.strong = false;
            c.triangles = Array.Empty<int>(); c.stable = true;
            c.paired_new = change.PairedCells != null ? change.Id : null;
            return c;
        }

        /// <summary>Convex hull of the cells' squares seen from above, at height z: the outline on the floor.</summary>
        public static float[][] Footprint(IList<Vector3Int> cells, float z, float cellM)
        {
            var points = new List<Vector2>();
            var columns = new HashSet<Vector2Int>();
            foreach (var c in cells) if (columns.Add(new Vector2Int(c.x, c.y)))
                for (int i = 0; i < 4; i++) points.Add(new Vector2((c.x + (i & 1)) * cellM, (c.y + (i >> 1)) * cellM));
            var hull = Hull(points);
            var result = new float[hull.Count][];
            for (int i = 0; i < hull.Count; i++) result[i] = new[] { hull[i].x, hull[i].y, z };
            return result;
        }

        static List<Vector2> Hull(List<Vector2> points)
        {
            points.Sort((a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.y.CompareTo(b.y));
            var hull = new List<Vector2>();
            if (points.Count < 3) { hull.AddRange(points); return hull; }
            float Cross(Vector2 o, Vector2 a, Vector2 b) => (a.x - o.x) * (b.y - o.y) - (a.y - o.y) * (b.x - o.x);
            for (int pass = 0; pass < 2; pass++)
            {
                int start = hull.Count;
                for (int k = 0; k < points.Count; k++)
                {
                    var p = points[pass == 0 ? k : points.Count - 1 - k];
                    while (hull.Count >= start + 2 && Cross(hull[hull.Count - 2], hull[hull.Count - 1], p) <= 0) hull.RemoveAt(hull.Count - 1);
                    hull.Add(p);
                }
                hull.RemoveAt(hull.Count - 1);
            }
            return hull;
        }

        static Vector3 Mean(Vector3Int[] cells, float cellM) { var sum = Vector3.zero; foreach (var c in cells) sum += ((Vector3)c + Vector3.one * .5f) * cellM; return sum / Mathf.Max(1, cells.Length); }
        static float Radius(ChangeDetector.Change change) => Mathf.Max(.5f, change.Extent.magnitude * .5f);

        bool Suppressed(ChangeDetector.Change change)
        {
            var at = change.Centroid;
            foreach (var d in dismissed.items) if (d.Suppresses(change.Kind, at)) return true;
            // Already an annotation (confirmed from here, in this or an earlier session).
            foreach (var a in app.Annotations.Items)
                if (a.region?.source == "compare" && a.region.centroid_twin != null && Vector3.Distance(TwinRoot.Vector(a.region.centroid_twin), at) <= Radius(change)) return true;
            return false;
        }

        /// <summary>Not a change (or not one that matters): not offered again here, in this or a later session.</summary>
        public void Dismiss()
        {
            var change = ChangeOf(Selected); if (change == null) return;
            string now = DateTime.UtcNow.ToString("O"); float r = Radius(change);
            void Add(CandidateKind kind, Vector3 at) => dismissed.items.Add(new Dismissal { kind = kind.ToString().ToLowerInvariant(), centroid_twin = TwinRoot.Array(at), radius_m = r, dismissed_utc = now });
            Add(change.Kind, change.Centroid);
            // A moved object is a missing and a new part: neither should come back alone.
            if (change.Kind == CandidateKind.Changed) { Add(CandidateKind.Missing, change.Centroid); Add(CandidateKind.New, Mean(change.PairedCells, CellM)); }
            JsonStore.Write(dismissedPath, dismissed);
            DevLog.Write(FormattableString.Invariant($"Compare candidate dismissed {change.Id} kind={change.Kind} hint={Selected.hint} cells={change.Cells.Length} at={change.Centroid}"));
            Selected = null; Rebuild(); app.Feedback?.Confirm(); app.UI.Notify(L.Get("toast.candidateDismissed"));
        }

        public void RestoreDismissed()
        {
            int n = dismissed.items.Count; dismissed.items.Clear(); JsonStore.Write(dismissedPath, dismissed);
            DevLog.Write("Compare dismissals cleared: " + n); Rebuild();
        }

        /// <summary>Keeps the change as an annotation of the chosen type; its cells (and, if moved, where it is now) are the region.</summary>
        public Annotation Confirm()
        {
            var c = Selected; var change = ChangeOf(c); if (change == null) return null;
            float cell = CellM;
            float[][] Centres(Vector3Int[] cells) => cells == null ? null : Array.ConvertAll(cells, x => TwinRoot.Array(((Vector3)x + Vector3.one * .5f) * cell));
            var region = new AnnotationRegion
            {
                kind = "compare", source = "compare", centroid_twin = TwinRoot.Array(change.Centroid), normal_twin = new[] { 0f, 0f, 1f },
                hull_twin = c.hull, extent_m = c.extent_m, area_m2 = change.AreaM2, cells_twin = Centres(change.Cells), cell_m = cell,
                paired_new_cells_twin = Centres(change.PairedCells),
                paired_new_hull_twin = change.PairedCells != null ? Footprint(change.PairedCells, change.Min.z, cell) : null,
            };
            var item = app.Annotations.Add(TwinRoot.Vector(c.centroid), Vector3.forward, app.Root.WorldToTwin(app.Viewer.transform.position), app.Root.RotationToTwin(app.Viewer.transform.rotation), PendingType, region);
            DevLog.Write(FormattableString.Invariant($"Compare candidate confirmed {change.Id} as {item.id} type={PendingType} hint={c.hint} cells={change.Cells.Length} paired={change.PairedCells?.Length ?? 0}"));
            Selected = null; Rebuild(); app.Feedback?.Confirm(); app.UI.Notify(L.Format("toast.candidateConfirmedAnnotation0D2", item.index));
            return item;
        }

        void OnDestroy()
        {
            if (app && app.Compare) { app.Compare.Evaluated -= Rebuild; app.Compare.Changed -= Rebuild; }
            if (app && app.Annotations != null) app.Annotations.Changed -= AnnotationChanged;
        }
    }
}
