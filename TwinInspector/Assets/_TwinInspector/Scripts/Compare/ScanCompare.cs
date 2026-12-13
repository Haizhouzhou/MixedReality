using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using GLTFast;
using UnityEngine;

namespace TwinInspector
{
    /// <summary>A scene source that replays a recording knows where the recorded head was; the live one uses the camera.</summary>
    public interface IRecordedHead { Vector3 Head { get; } float Clock { get; } }

    /// <summary>
    /// Auto compare: while it is on, the twin surfaces the wearer could see (see <see cref="ScanCoverage"/>) are checked
    /// against the scene mesh seen near them, and in Reality the scene mesh is coloured by how much of each 1 m floor block has
    /// been scanned. Every scene-mesh ray is also compared with the twin (<see cref="ChangeDetector"/>), and clear differences
    /// in scanned areas become candidates (<see cref="ChangeCandidates"/>). It can also record what the headset delivers
    /// (scene mesh, head pose, alignment) for replay in the Editor.
    /// </summary>
    public sealed class ScanCompare : MonoBehaviour
    {
        AppBootstrap app;
        ISceneSurfaceSource source;
        ScanCoverage coverage;
        ChangeDetector detector;
        readonly List<Vector3Int> confirmed = new List<Vector3Int>();
        int sequence; float nextEvaluation;
        ScanRecorder recorder;
        Material material;
        Texture2D texture; Color32[] pixels; Vector2Int textureOrigin; int paintedVersion = -1; float nextPaint;
        readonly Dictionary<string, GameObject> visuals = new Dictionary<string, GameObject>();
        readonly Dictionary<string, SurfaceChunk> waiting = new Dictionary<string, SurfaceChunk>();
        readonly List<(int generation, Task<ScanCoverage.Observation> task)> running = new List<(int, Task<ScanCoverage.Observation>)>();
        int generation;
        readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        Task<List<(Vector3Int, byte)>> viewTask; int viewGeneration; Vector3 viewedAt = new Vector3(float.NaN, 0, 0);
        /// <summary>The whole twin's cells are known (loaded once in the background, whatever tiles stream in).</summary>
        public bool TwinReady { get; private set; }
        Matrix4x4 reference; bool hasReference;
        Vector3 sweptAt = new Vector3(float.NaN, 0, 0);
        Matrix4x4 recordedAlignment; float nextPose, nextFlush, startedAt;
        bool enabledSetting, wasPaused, visualsShown;
        // The rules from Settings (walking inspection); the demo profile is derived from them.
        ScanCoverage.Parameters baseCoverage; ChangeDetector.Parameters baseDetector;
        ViewMode recordedMode = (ViewMode)(-1);
        long samples, outOfRange; int updates;
        float lastLog;
        public bool Enabled
        {
            get => enabledSetting;
            set
            {
                if (enabledSetting == value) return;
                enabledSetting = value; waiting.Clear();
                // The scene mesh already there counts from where the wearer is now, without waiting for its next update.
                if (value && source != null) foreach (var chunk in source.Chunks) waiting[chunk.Id] = chunk;
                Event("compare=" + (value ? "on" : "off")); DevLog.Write("Auto compare " + (value ? "on" : "off")); Changed?.Invoke();
            }
        }
        public bool Recording => recorder != null;
        public float RecordingSeconds => recorder == null ? 0 : Time.unscaledTime - startedAt;
        public long RecordingBytes => recorder?.Bytes ?? 0;
        public string RecordingPath => recorder?.Path;
        public ScanCoverage Coverage => coverage;
        public ChangeDetector Detector => detector;
        /// <summary>After each evaluation of the changes (about once a second while counting).</summary>
        public event Action Evaluated;
        /// <summary>Seconds: the recording's clock in a replay (so its speed does not change the rules), else real time.</summary>
        public float Clock => source is IRecordedHead recorded ? recorded.Clock : Time.unscaledTime;
        /// <summary>Why scans are not counted right now, as a string key; null while counting.</summary>
        public string PausedReason { get; private set; }
        public event Action Changed;
        /// <summary>The demo-day rules are in use (<see cref="DemoCompareProfile"/>).</summary>
        public bool DemoProfile { get; private set; }
        /// <summary>Colour the scene mesh by scan progress (green, orange) in Reality. Off on demo day, where only the changes show.</summary>
        public bool ShowCoverageColours { get; set; } = true;

        public void Initialize(AppBootstrap application)
        {
            app = application; var s = app.Config;
            var p = ScanCoverage.Parameters.Default;
            p.CellM = s.CompareCellM; p.BlockM = s.CompareBlockM; p.MaxRangeM = s.CompareRangeM; p.ConfirmRangeM = s.CompareConfirmM; p.BaselineM = s.CompareBaselineM;
            p.ViewRangeM = s.CompareViewM; p.ScannedRatio = s.CompareScannedRatio; p.PartialRatio = s.ComparePartialRatio; p.InViewShare = s.CompareInViewShare;
            p.BandBelowM = s.CompareBandBelowM; p.BandAboveM = s.CompareBandAboveM; p.MinTwin = s.CompareMinTwin; p.DatumZ = app.Loader.Manifest.datum_z;
            coverage = new ScanCoverage(p);
            var d = ChangeDetector.Parameters.Default;
            d.EndMarginM = s.CompareEndMarginM; d.MinRays = s.CompareMinRays; d.PersistS = s.ComparePersistS; d.MinCells = s.CompareMinCells;
            d.MinExtentM = s.CompareMinExtentM; d.MinSurfaceM2 = s.CompareMinSurfaceM2; d.GateRatio = s.CompareGateRatio; d.PairDistanceM = s.ComparePairDistanceM;
            detector = new ChangeDetector(coverage, d);
            baseCoverage = p; baseDetector = d;
            BuildTexture();
            _ = LoadTwinAsync(lifetime.Token);
        }

        /// <summary>Switches between the walking rules (Settings) and the demo-day rules for a rater standing still; the person
        /// filter can be turned off on its own (operator page). Takes effect from the next observation and evaluation; what was
        /// found so far stays.</summary>
        public void ApplyProfile(bool demo, bool personFilter = true)
        {
            if (coverage == null) return;
            var p = demo ? DemoCompareProfile.Coverage(baseCoverage) : baseCoverage;
            var d = demo ? DemoCompareProfile.Detector(baseDetector) : baseDetector;
            d.FilterPersonShapes = demo && personFilter;
            coverage.P = p; detector.P = d; DemoProfile = demo;
            DevLog.Write(FormattableString.Invariant($"Compare profile {(demo ? "demo" : "walking")}: confirm={p.ConfirmRangeM:F1}m view={p.ViewRangeM:F1}m rays={d.MinRays} persist={d.PersistS:F1}s surface={d.MinSurfaceM2:F2}m² people={(d.FilterPersonShapes ? "filtered" : "kept")} gate={d.GateRatio:P0}"));
            Changed?.Invoke();
        }

        void BuildTexture()
        {
            var min = new Vector2(float.MaxValue, float.MaxValue); var max = new Vector2(float.MinValue, float.MinValue);
            foreach (var tile in app.Loader.Manifest.tiles) { min = Vector2.Min(min, new Vector2(tile.min[0], tile.min[1])); max = Vector2.Max(max, new Vector2(tile.max[0], tile.max[1])); }
            float b = coverage.P.BlockM;
            textureOrigin = new Vector2Int(Mathf.FloorToInt(min.x / b) - 1, Mathf.FloorToInt(min.y / b) - 1);
            int w = Mathf.Clamp(Mathf.CeilToInt(max.x / b) + 1 - textureOrigin.x, 1, 2048), h = Mathf.Clamp(Mathf.CeilToInt(max.y / b) + 1 - textureOrigin.y, 1, 2048);
            texture = new Texture2D(w, h, TextureFormat.RGBA32, false, true) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, name = "Scan coverage" };
            pixels = new Color32[w * h];
            material = new Material(Resources.Load<Material>("ScanCoverage"));
            material.SetTexture("_Coverage", texture);
            material.SetVector("_CoverageRect", new Vector4(textureOrigin.x * b, textureOrigin.y * b, w * b, h * b));
            material.SetFloat("_BlockM", b);
        }

        /// <summary>Every tile once, at <see cref="Settings.CompareTwinLod"/> (LOD0, the finest, by default): the cells must not
        /// depend on which tiles happen to be streamed in, or a block next to an unloaded tile would look empty.</summary>
        async Task LoadTwinAsync(CancellationToken token)
        {
            float started = Time.realtimeSinceStartup; var p = coverage.P; var origin = app.Root.Origin; int parts = 0; string lod = app.Config.CompareTwinLod.ToString();
            try
            {
                foreach (var tile in app.Loader.Manifest.tiles)
                {
                    token.ThrowIfCancellationRequested();
                    // The finest level by default: LOD2's simplification bridges gaps with large triangles (between a pillar and
                    // the floor, say) that are not in the room, and the headset sees through them: false "missing" (Dec 2 replay).
                    if (tile.files == null || !(tile.files.TryGetValue(lod, out var file) || tile.files.TryGetValue("2", out file))) continue;
                    var meshes = new List<(Vector3[] v, Vector3[] n, int[] t, Matrix4x4 m)>();
                    using (var importer = new GltfImport())
                    {
                        // Same container rotation as TwinLoader, at the origin, so node matrices land in the root's frame.
                        var container = new GameObject("Scan coverage import"); container.SetActive(false);
                        container.transform.rotation = Quaternion.Euler(0, 180, 0);
                        try
                        {
                            if (!await importer.Load(TwinPaths.Url(app.Loader.DataRoot, file), cancellationToken: token) || !await importer.InstantiateMainSceneAsync(container.transform, token))
                            { DevLog.Write("Scan coverage: tile " + tile.id + " LOD2 did not load"); continue; }
                            foreach (var filter in container.GetComponentsInChildren<MeshFilter>(true))
                            {
                                var mesh = filter.sharedMesh; if (!mesh || !mesh.isReadable) continue;
                                meshes.Add((mesh.vertices, mesh.normals, mesh.triangles, filter.transform.localToWorldMatrix));
                            }
                        }
                        finally { Destroy(container); }
                    }
                    foreach (var m in meshes)
                    {
                        string key = tile.id + "/" + parts++;
                        var cells = await Task.Run(() =>
                        {
                            // Root frame (Y up) to twin coordinates (Z up, metres): twin = swap(local) + origin.
                            var v = new Vector3[m.v.Length]; var n = m.n != null && m.n.Length == m.v.Length ? new Vector3[m.v.Length] : null;
                            for (int i = 0; i < v.Length; i++)
                            {
                                v[i] = TwinRoot.SwapYZ(m.m.MultiplyPoint3x4(m.v[i])) + origin;
                                if (n != null) n[i] = TwinRoot.SwapYZ(m.m.MultiplyVector(m.n[i]));
                            }
                            var area = new Dictionary<Vector3Int, float>();
                            return (ScanCoverage.SampleTwin(v, n, m.t, p, area), area);
                        }, token);
                        if (!this) return;
                        coverage.AddTwin(key, cells.Item1, cells.Item2);
                    }
                }
                TwinReady = true; viewedAt = new Vector3(float.NaN, 0, 0);
                DevLog.Write(FormattableString.Invariant($"Scan coverage twin: {coverage.TwinCells} cells in {coverage.Blocks.Count} blocks from {parts} meshes (LOD{lod}) in {Time.realtimeSinceStartup - started:F1} s"));
                Changed?.Invoke();
            }
            catch (OperationCanceledException) { }
            catch (Exception e) { DevLog.Write("Scan coverage: twin load failed " + e); }
        }

        void ChunkChanged(SurfaceChunk chunk)
        {
            recorder?.Add(new ScanRecord { Type = ScanRecordType.Chunk, Time = Now, Text = chunk.Id, Vertices = chunk.Vertices, Triangles = chunk.Triangles });
            if (enabledSetting && PausedReason == null) waiting[chunk.Id] = chunk;
            if (visualsShown) ShowChunk(chunk);
        }
        void ChunkRemoved(SurfaceChunk chunk)
        {
            recorder?.Add(new ScanRecord { Type = ScanRecordType.Remove, Time = Now, Text = chunk.Id });
            waiting.Remove(chunk.Id); detector?.RemoveChunk(chunk.Id);
            if (visuals.TryGetValue(chunk.Id, out var visual)) { if (visual) Destroy(visual); visuals.Remove(chunk.Id); }
        }

        Vector3 Head => source is IRecordedHead recorded ? recorded.Head : app.Viewer.transform.position;
        float Now => recorder == null ? 0 : Time.unscaledTime - startedAt;

        void Update()
        {
            if (!app || !app.Ready || coverage == null) return;
            if (source != app.SceneSource) Attach(app.SceneSource);
            PausedReason = Pause();
            if (PausedReason != null) waiting.Clear();
            if (wasPaused != (PausedReason != null)) { wasPaused = PausedReason != null; Event("paused=" + (PausedReason ?? "no")); Changed?.Invoke(); }
            if (enabledSetting && PausedReason == null) { Realigned(); Sweep(); }
            View();
            Observe();
            Evaluate();
            Record();
            Show();
            if (enabledSetting && Time.unscaledTime - lastLog >= 10)
            {
                lastLog = Time.unscaledTime; var s = coverage.Summarize();
                DevLog.Write(FormattableString.Invariant($"Scan coverage blocks known={s.Known} viewed={s.Viewed} scanned={s.Scanned} partial={s.Partial} ratio={s.Ratio:P0} no_twin={s.NoTwin} cells twin={coverage.TwinCells} in_view={coverage.InViewCells} covered={coverage.CoveredCells} observed={coverage.ObservedCells} seen={coverage.SeenCells} updates={updates} samples={samples} out_of_range={outOfRange} paused={PausedReason ?? "no"}"));
                DevLog.Write(FormattableString.Invariant($"Scan changes new={Count(CandidateKind.New)} missing={Count(CandidateKind.Missing)} changed={Count(CandidateKind.Changed)} alignment_suspect={detector.AlignmentSuspect} cells present={detector.PresentCells} new={detector.NewCells} missing={detector.MissingCells} through={detector.ThroughCells} stopped={detector.StoppedCells}"));
            }
        }

        void Attach(ISceneSurfaceSource next)
        {
            if (source != null) { source.ChunkChanged -= ChunkChanged; source.ChunkRemoved -= ChunkRemoved; }
            HideVisuals(); waiting.Clear();
            // What the old source's chunks put there is not in the new one.
            detector?.Clear(); generation++;
            source = next;
            if (source == null) return;
            source.ChunkChanged += ChunkChanged; source.ChunkRemoved += ChunkRemoved;
            foreach (var chunk in source.Chunks) if (enabledSetting) waiting[chunk.Id] = chunk;
        }

        string Pause()
        {
            if (app.Style.Mode == ViewMode.Twin) return "text.comparePausedTwin";
            if (app.Manual.Active || app.Manual.Dragging || app.Markers.AwaitingConfirmation || app.AutoAlign.Active) return "text.comparePausedAlign";
            if (app.Roam.Moving) return "text.comparePausedTwin";
            return null;
        }

        /// <summary>Scans are kept in twin coordinates. A small correction (drift, a nudge) keeps them; a realignment that moves
        /// the twin by more than 0.5 m or 5° at the wearer would leave them in the wrong place, so they are cleared.</summary>
        void Realigned()
        {
            var now = app.Root.WorldToTwinMatrix;
            if (!hasReference) { reference = now; hasReference = true; return; }
            var head = Head;
            float moved = Vector3.Distance(now.MultiplyPoint3x4(head), reference.MultiplyPoint3x4(head));
            float turned = Vector3.Angle(now.MultiplyVector(Vector3.forward), reference.MultiplyVector(Vector3.forward));
            if (moved > .5f || turned > 5)
            {
                DevLog.Write(FormattableString.Invariant($"Scan coverage cleared: twin realigned by {moved:F2} m, {turned:F1}°"));
                coverage.ClearObserved(); detector.Clear(); generation++; viewedAt = new Vector3(float.NaN, 0, 0); app.UI?.Notify(L.Get("toast.scanClearedRealigned")); Changed?.Invoke();
                if (source != null) foreach (var chunk in source.Chunks) waiting[chunk.Id] = chunk;
            }
            if (moved > .01f || turned > .1f) reference = now;
        }

        /// <summary>Scene mesh made from afar and never updated since would not count when the wearer walks up to it:
        /// every metre walked, the chunks within range are looked at again from the new place.</summary>
        void Sweep()
        {
            if (source == null) return;
            var head = Head;
            if (!float.IsNaN(sweptAt.x) && Vector3.Distance(head, sweptAt) < 1) return;
            sweptAt = head; float range = coverage.P.MaxRangeM;
            foreach (var chunk in source.Chunks)
                if (chunk.Vertices != null && chunk.Bounds.SqrDistance(head) <= range * range) waiting[chunk.Id] = chunk;
        }

        /// <summary>Every 0.25 m the head moves, the twin cells it can see are put in view (rays cast on a worker thread).</summary>
        void View()
        {
            if (viewTask != null)
            {
                if (!viewTask.IsCompleted) return;
                var task = viewTask; viewTask = null;
                if (task.Status != TaskStatus.RanToCompletion) { DevLog.Write("Scan coverage: view failed " + task.Exception?.GetBaseException().Message); return; }
                if (viewGeneration == generation && enabledSetting && PausedReason == null) coverage.SetInView(task.Result, Time.unscaledTime);
            }
            if (!TwinReady || !enabledSetting || PausedReason != null) return;
            var head = app.Root.WorldToTwinMatrix.MultiplyPoint3x4(Head);
            if (!float.IsNaN(viewedAt.x) && Vector3.Distance(head, viewedAt) < .25f) return;
            viewedAt = head;
            viewGeneration = generation; var c = coverage;
            viewTask = Task.Run(() => c.VisibleFrom(head));
        }

        void Observe()
        {
            for (int i = running.Count - 1; i >= 0; i--)
            {
                var (made, task) = running[i]; if (!task.IsCompleted) continue; running.RemoveAt(i);
                if (task.Status != TaskStatus.RanToCompletion) { DevLog.Write("Scan coverage: observation failed " + task.Exception?.GetBaseException().Message); continue; }
                // A clear (realignment, Clear scan) between scheduling and now: this result belongs to the old frame.
                if (made != generation || !enabledSetting || PausedReason != null) continue;
                var o = task.Result; samples += o.Samples; outOfRange += o.OutOfRange; updates++;
                confirmed.Clear(); coverage.Apply(o, Time.unscaledTime, confirmed); detector.Apply(o, confirmed);
            }
            if (!enabledSetting || PausedReason != null || waiting.Count == 0) return;
            var matrix = app.Root.WorldToTwinMatrix; var head = Head; var p = coverage.P; var d = detector; bool carve = TwinReady;
            var ids = new List<string>(waiting.Keys);
            foreach (var id in ids)
            {
                // Four workers: the headset sends about 200 chunk updates a second, two kept up with about half (Dec 2 log).
                if (running.Count >= 4) break;
                var chunk = waiting[id]; waiting.Remove(id);
                var vertices = chunk.Vertices; if (vertices == null) continue;
                int made = ++sequence; string chunkId = chunk.Id;
                running.Add((generation, Task.Run(() =>
                {
                    var o = ScanCoverage.Observe(vertices, matrix, head, p); o.Id = chunkId; o.Sequence = made;
                    // The twin's cells are read on this thread only once they no longer change.
                    if (carve) d.Carve(o);
                    return o;
                })));
            }
        }

        /// <summary>About once a second: cell states, clusters, candidates.</summary>
        void Evaluate()
        {
            if (!TwinReady || !enabledSetting || PausedReason != null) return;
            float clock = Clock;
            if (clock < nextEvaluation && nextEvaluation - clock < 2) return;
            nextEvaluation = clock + 1;
            detector.Evaluate(clock);
            Evaluated?.Invoke();
        }
        int Count(CandidateKind kind) { int n = 0; foreach (var c in detector.Changes) if (c.Kind == kind) n++; return n; }

        void Show()
        {
            bool show = enabledSetting && ShowCoverageColours && app.Style.Mode == ViewMode.Passthrough && source != null;
            if (show != visualsShown)
            {
                visualsShown = show;
                if (show) foreach (var chunk in source.Chunks) ShowChunk(chunk); else HideVisuals();
            }
            if (!show || Time.unscaledTime < nextPaint || paintedVersion == coverage.Version) return;
            nextPaint = Time.unscaledTime + .5f; paintedVersion = coverage.Version;
            coverage.Paint(pixels, textureOrigin, texture.width, texture.height);
            texture.SetPixels32(pixels); texture.Apply(false);
        }

        void ShowChunk(SurfaceChunk chunk)
        {
            if (!chunk.Filter) return;
            if (!visuals.TryGetValue(chunk.Id, out var visual) || !visual)
            {
                visual = new GameObject("Scan coverage", typeof(MeshFilter), typeof(MeshRenderer));
                visual.transform.SetParent(chunk.Filter.transform, false);
                var renderer = visual.GetComponent<MeshRenderer>(); renderer.sharedMaterial = material;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; renderer.receiveShadows = false;
                visuals[chunk.Id] = visual;
            }
            visual.GetComponent<MeshFilter>().sharedMesh = chunk.Filter.sharedMesh;
        }

        void HideVisuals() { foreach (var v in visuals.Values) if (v) Destroy(v); visuals.Clear(); visualsShown = false; }

        public void ClearScan()
        {
            coverage.ClearObserved(); detector.Clear(); generation++; viewedAt = new Vector3(float.NaN, 0, 0); waiting.Clear(); hasReference = false; samples = outOfRange = 0; updates = 0;
            if (enabledSetting && source != null) foreach (var chunk in source.Chunks) waiting[chunk.Id] = chunk;
            Event("clear"); DevLog.Write("Scan coverage cleared by the user"); Changed?.Invoke(); Evaluated?.Invoke();
        }

        // ---- Recording ----

        public void StartRecording()
        {
            if (recorder != null) return;
            var name = app.Space.id + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ScanRecording.Extension;
            var path = Path.Combine(Application.persistentDataPath, "scans", name);
            var header = new ScanRecordingHeader { space = app.Space.id, scan = app.Space.scan, started_utc = DateTime.UtcNow.ToString("O"), app_version = Application.version, device = SystemInfo.deviceModel, datum_z = app.Loader.Manifest.datum_z };
            try { recorder = new ScanRecorder(path, header); }
            catch (Exception e) { DevLog.Write("Scan recording failed to start: " + e.Message); app.UI?.Notify(L.Get("toast.actionFailedSeeDiagnostics")); return; }
            startedAt = Time.unscaledTime; nextPose = 0; nextFlush = Time.unscaledTime + 1; recordedMode = (ViewMode)(-1);
            recordedAlignment = app.Root.WorldToTwinMatrix;
            recorder.Add(new ScanRecord { Type = ScanRecordType.Alignment, Time = 0, Matrix = recordedAlignment });
            // The head before the chunks already there, so a replay measures their range from the same place.
            var viewer = app.Viewer.transform; nextPose = Time.unscaledTime + .1f;
            recorder.Add(new ScanRecord { Type = ScanRecordType.Pose, Time = 0, Position = viewer.position, Rotation = viewer.rotation });
            Event("compare=" + (enabledSetting ? "on" : "off"));
            if (source != null) foreach (var chunk in source.Chunks) if (chunk.Vertices != null) recorder.Add(new ScanRecord { Type = ScanRecordType.Chunk, Time = 0, Text = chunk.Id, Vertices = chunk.Vertices, Triangles = chunk.Triangles });
            DevLog.Write("Scan recording started: " + path);
            Changed?.Invoke();
        }

        public string StopRecording()
        {
            if (recorder == null) return null;
            Event("stop"); var r = recorder; recorder = null; r.Dispose();
            DevLog.Write(FormattableString.Invariant($"Scan recording saved: {r.Path} records={r.Records} bytes={r.Bytes} failure={r.Failure ?? "none"}"));
            Changed?.Invoke();
            return Path.GetFileName(r.Path);
        }

        void Event(string text) => recorder?.Add(new ScanRecord { Type = ScanRecordType.Event, Time = Now, Text = text });

        void Record()
        {
            if (recorder == null) return;
            if (Time.unscaledTime >= nextPose)
            {
                nextPose = Time.unscaledTime + .1f; var head = app.Viewer.transform;
                recorder.Add(new ScanRecord { Type = ScanRecordType.Pose, Time = Now, Position = head.position, Rotation = head.rotation });
            }
            var alignment = app.Root.WorldToTwinMatrix;
            if (!Same(alignment, recordedAlignment)) { recordedAlignment = alignment; recorder.Add(new ScanRecord { Type = ScanRecordType.Alignment, Time = Now, Matrix = alignment }); }
            if (app.Style.Mode != recordedMode) { recordedMode = app.Style.Mode; Event("mode=" + recordedMode); }
            if (Time.unscaledTime >= nextFlush || recorder.Pending > 4 << 20) { nextFlush = Time.unscaledTime + 1; recorder.Flush(); }
            if (recorder.Failure != null) { DevLog.Write("Scan recording failed: " + recorder.Failure); StopRecording(); app.UI?.Notify(L.Get("toast.actionFailedSeeDiagnostics")); }
        }

        static bool Same(Matrix4x4 a, Matrix4x4 b) { for (int i = 0; i < 16; i++) if (Mathf.Abs(a[i] - b[i]) > 1e-4f) return false; return true; }

        void OnApplicationPause(bool paused) { if (paused) recorder?.Flush(); }
        void OnDestroy()
        {
            StopRecording();
            if (source != null) { source.ChunkChanged -= ChunkChanged; source.ChunkRemoved -= ChunkRemoved; }
            lifetime.Cancel(); lifetime.Dispose();
            HideVisuals();
            if (material) Destroy(material); if (texture) Destroy(texture);
        }
    }
}
