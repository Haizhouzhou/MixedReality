using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace TwinInspector
{
    /// <summary>
    /// Plays a scan recording back as the scene source: the recorded scene-mesh chunks appear and change at their recorded
    /// times, the twin takes the recorded alignment and the camera follows the recorded head. Everything stays in the
    /// recording's own world space, so mesh, head and twin agree as they did on the headset.
    /// </summary>
    [DefaultExecutionOrder(1200)]
    public sealed class ScanReplaySource : MonoBehaviour, ISceneSurfaceSource, IRecordedHead
    {
        AppBootstrap app;
        List<ScanRecord> records;
        int cursor;
        float clock;
        readonly List<SurfaceChunk> chunks = new List<SurfaceChunk>();
        readonly Dictionary<string, SurfaceChunk> lookup = new Dictionary<string, SurfaceChunk>();
        Vector3 head; Quaternion headRotation = Quaternion.identity; bool hasHead;
        public IReadOnlyList<SurfaceChunk> Chunks => chunks;
        public bool Ready => chunks.Count > 0;
        public Vector3 Head => hasHead ? head : app.Viewer.transform.position;
        public event Action<SurfaceChunk> ChunkChanged, ChunkRemoved;
        public ScanRecordingHeader Header { get; private set; }
        public string Path { get; private set; }
        public float Duration { get; private set; }
        public float Clock => clock;
        public bool Finished => records != null && cursor >= records.Count;
        /// <summary>Playback speed; 0 pauses.</summary>
        public float Speed { get; set; } = 1;
        /// <summary>The camera follows the recorded head; off leaves the Editor's free flight.</summary>
        public bool FollowHead { get; set; } = true;
        public event Action Done;

        /// <summary>Reads the whole recording; throws when it is not one.</summary>
        public void Initialize(AppBootstrap application, string path)
        {
            app = application; Path = path;
            records = ScanRecording.Load(path, out string problem);
            if (problem != null) DevLog.Write("Scan replay: " + problem + " in " + path + " (kept the complete records)");
            if (records.Count == 0 || records[0].Type != ScanRecordType.Header) throw new InvalidDataException("Scan recording has no header: " + path);
            Header = JsonUtility.FromJson<ScanRecordingHeader>(records[0].Text);
            if (Header.schema != ScanRecording.Schema) throw new InvalidDataException("Unsupported scan recording " + Header.schema);
            Duration = records[records.Count - 1].Time;
            int chunkRecords = 0; foreach (var r in records) if (r.Type == ScanRecordType.Chunk) chunkRecords++;
            DevLog.Write(FormattableString.Invariant($"Scan replay loaded: {System.IO.Path.GetFileName(path)} space={Header.space} device={Header.device} started={Header.started_utc} records={records.Count} chunk_updates={chunkRecords} duration={Duration:F1}s"));
        }

        void Update()
        {
            if (records == null || !app || !app.Ready) return;
            clock += Time.deltaTime * Speed;
            while (cursor < records.Count && records[cursor].Time <= clock) Apply(records[cursor++]);
            if (Finished && Speed > 0) { Speed = 0; DevLog.Write(FormattableString.Invariant($"Scan replay finished at {clock:F1}s: chunks={chunks.Count}")); Done?.Invoke(); }
        }

        void LateUpdate()
        {
            if (!FollowHead || !hasHead || !app || !app.Viewer) return;
            app.Viewer.transform.SetPositionAndRotation(head, headRotation);
        }

        /// <summary>Jump forward to a time (seconds); going back restarts from the beginning.</summary>
        public void Seek(float time)
        {
            if (time < clock) Restart();
            clock = time;
            while (cursor < records.Count && records[cursor].Time <= clock) Apply(records[cursor++]);
        }

        public void Restart()
        {
            foreach (var c in chunks) { ChunkRemoved?.Invoke(c); if (c.Filter) { Destroy(c.Filter.sharedMesh); Destroy(c.Filter.gameObject); } }
            chunks.Clear(); lookup.Clear(); cursor = 0; clock = 0; hasHead = false;
        }

        void Apply(ScanRecord r)
        {
            switch (r.Type)
            {
                case ScanRecordType.Pose: head = r.Position; headRotation = r.Rotation; hasHead = true; break;
                case ScanRecordType.Alignment: SetAlignment(r.Matrix); break;
                case ScanRecordType.Event: DevLog.Write(FormattableString.Invariant($"Scan replay {r.Time:F1}s: {r.Text}")); break;
                case ScanRecordType.Remove:
                    if (lookup.TryGetValue(r.Text, out var gone))
                    { lookup.Remove(r.Text); chunks.Remove(gone); ChunkRemoved?.Invoke(gone); if (gone.Filter) { Destroy(gone.Filter.sharedMesh); Destroy(gone.Filter.gameObject); } }
                    break;
                case ScanRecordType.Chunk: Upsert(r); break;
            }
        }

        void Upsert(ScanRecord r)
        {
            lookup.TryGetValue(r.Text, out var chunk);
            MeshFilter filter = chunk?.Filter;
            if (!filter)
            {
                var go = new GameObject("Replayed scene mesh " + r.Text, typeof(MeshFilter));
                go.transform.SetParent(transform, false); go.layer = 9;
                filter = go.GetComponent<MeshFilter>();
                filter.sharedMesh = new Mesh { name = "Replayed scene mesh", indexFormat = IndexFormat.UInt32 };
            }
            var mesh = filter.sharedMesh; mesh.Clear();
            mesh.SetVertices(r.Vertices); mesh.SetTriangles(r.Triangles, 0); mesh.RecalculateNormals(); mesh.RecalculateBounds();
            if (chunk == null) { chunk = new SurfaceChunk(r.Text, filter); lookup.Add(r.Text, chunk); chunks.Add(chunk); }
            else chunk.Capture(filter);
            ChunkChanged?.Invoke(chunk);
        }

        /// <summary>Places the twin so that its world-to-twin matrix is the recorded one.</summary>
        void SetAlignment(Matrix4x4 worldToTwin)
        {
            var root = app.Root; if (!root) return;
            // WorldToTwin = T(origin) · swap · rootWorldToLocal  ⇒  rootLocalToWorld = (swap⁻¹ · T(−origin) · WorldToTwin)⁻¹
            var swap = Matrix4x4.zero; swap.m00 = swap.m12 = swap.m21 = swap.m33 = 1;
            var localToWorld = (swap.inverse * Matrix4x4.Translate(-root.Origin) * worldToTwin).inverse;
            root.transform.SetPositionAndRotation(localToWorld.GetPosition(), localToWorld.rotation);
        }

        void OnDestroy()
        {
            foreach (var c in chunks) { ChunkRemoved?.Invoke(c); if (c.Filter) { Destroy(c.Filter.sharedMesh); Destroy(c.Filter.gameObject); } }
            chunks.Clear();
        }
    }
}
