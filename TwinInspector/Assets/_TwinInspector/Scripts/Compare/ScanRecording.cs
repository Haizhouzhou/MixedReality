using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

namespace TwinInspector
{
    public enum ScanRecordType : byte { Header = 0, Pose = 1, Alignment = 2, Chunk = 3, Remove = 4, Event = 5 }

    /// <summary>One entry of a scan recording: what the headset saw and where it was, in its own session (world) space.</summary>
    public sealed class ScanRecord
    {
        public ScanRecordType Type;
        public float Time;
        public string Text;               // Header JSON, chunk id, or event text
        public Vector3 Position;          // Pose
        public Quaternion Rotation;       // Pose
        public Matrix4x4 Matrix;          // Alignment: world to twin
        public Vector3[] Vertices;        // Chunk, world space
        public int[] Triangles;           // Chunk
    }

    [Serializable] public sealed class ScanRecordingHeader
    {
        public string schema = ScanRecording.Schema, space, scan, started_utc, app_version, device;
        public float datum_z;
    }

    /// <summary>
    /// File format (".tirec"): the magic "TIREC1\n", then blocks of [int32 compressed length][int32 raw length][deflate bytes].
    /// Each block holds whole records, so a recording cut short by a crash or power-off keeps everything up to its last block.
    /// Record: [byte type][float time][payload]. Chunk vertices are stored as millimetres from the chunk's minimum corner.
    /// </summary>
    public static class ScanRecording
    {
        public const string Schema = "twin-scan-recording/1", Extension = ".tirec";
        static readonly byte[] Magic = Encoding.ASCII.GetBytes("TIREC1\n");

        public static void Write(BinaryWriter w, ScanRecord r)
        {
            w.Write((byte)r.Type); w.Write(r.Time);
            switch (r.Type)
            {
                case ScanRecordType.Header: case ScanRecordType.Event: case ScanRecordType.Remove: w.Write(r.Text ?? ""); break;
                case ScanRecordType.Pose: Vec(w, r.Position); w.Write(r.Rotation.x); w.Write(r.Rotation.y); w.Write(r.Rotation.z); w.Write(r.Rotation.w); break;
                case ScanRecordType.Alignment: for (int i = 0; i < 16; i++) w.Write(r.Matrix[i]); break;
                case ScanRecordType.Chunk:
                {
                    w.Write(r.Text ?? ""); var v = r.Vertices; w.Write(v.Length);
                    var min = Vector3.positiveInfinity; var max = Vector3.negativeInfinity;
                    foreach (var p in v) { min = Vector3.Min(min, p); max = Vector3.Max(max, p); }
                    var size = max - min; bool quantize = v.Length > 0 && size.x < 65 && size.y < 65 && size.z < 65;
                    w.Write((byte)(quantize ? 1 : 0));
                    if (quantize) { Vec(w, min); foreach (var p in v) { var q = (p - min) * 1000; w.Write((ushort)Mathf.RoundToInt(q.x)); w.Write((ushort)Mathf.RoundToInt(q.y)); w.Write((ushort)Mathf.RoundToInt(q.z)); } }
                    else foreach (var p in v) Vec(w, p);
                    var t = r.Triangles; w.Write(t.Length); bool small = v.Length <= ushort.MaxValue; w.Write((byte)(small ? 1 : 0));
                    if (small) foreach (int i in t) w.Write((ushort)i); else foreach (int i in t) w.Write(i);
                    break;
                }
            }
        }

        public static ScanRecord Read(BinaryReader r)
        {
            var record = new ScanRecord { Type = (ScanRecordType)r.ReadByte(), Time = r.ReadSingle() };
            switch (record.Type)
            {
                case ScanRecordType.Header: case ScanRecordType.Event: case ScanRecordType.Remove: record.Text = r.ReadString(); break;
                case ScanRecordType.Pose: record.Position = Vec(r); record.Rotation = new Quaternion(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle()); break;
                case ScanRecordType.Alignment: { var m = new Matrix4x4(); for (int i = 0; i < 16; i++) m[i] = r.ReadSingle(); record.Matrix = m; break; }
                case ScanRecordType.Chunk:
                {
                    record.Text = r.ReadString(); int n = r.ReadInt32(); bool quantized = r.ReadByte() == 1; var v = new Vector3[n];
                    if (quantized) { var min = Vec(r); for (int i = 0; i < n; i++) v[i] = min + new Vector3(r.ReadUInt16(), r.ReadUInt16(), r.ReadUInt16()) * .001f; }
                    else for (int i = 0; i < n; i++) v[i] = Vec(r);
                    int m = r.ReadInt32(); bool small = r.ReadByte() == 1; var t = new int[m];
                    for (int i = 0; i < m; i++) t[i] = small ? r.ReadUInt16() : r.ReadInt32();
                    record.Vertices = v; record.Triangles = t; break;
                }
                default: throw new InvalidDataException("Unknown scan record type " + (int)record.Type);
            }
            return record;
        }

        public static void WriteMagic(Stream s) => s.Write(Magic, 0, Magic.Length);

        public static byte[] Compress(byte[] raw, int length)
        {
            using var output = new MemoryStream();
            using (var deflate = new DeflateStream(output, System.IO.Compression.CompressionLevel.Fastest, true)) deflate.Write(raw, 0, length);
            return output.ToArray();
        }

        /// <summary>Every complete record in the file; a truncated last block is skipped and reported.</summary>
        public static List<ScanRecord> Load(string path, out string problem)
        {
            problem = null; var records = new List<ScanRecord>();
            using var file = File.OpenRead(path);
            var magic = new byte[Magic.Length];
            if (file.Read(magic, 0, magic.Length) != magic.Length || Encoding.ASCII.GetString(magic) != Encoding.ASCII.GetString(Magic)) throw new InvalidDataException("Not a scan recording: " + path);
            using var reader = new BinaryReader(file);
            while (file.Position < file.Length)
            {
                if (file.Length - file.Position < 8) { problem = "truncated block header"; break; }
                int packed = reader.ReadInt32(), raw = reader.ReadInt32();
                if (packed < 0 || raw < 0 || file.Length - file.Position < packed) { problem = "truncated last block"; break; }
                var bytes = reader.ReadBytes(packed);
                var buffer = new byte[raw];
                using (var inflate = new DeflateStream(new MemoryStream(bytes), CompressionMode.Decompress))
                { int read = 0; while (read < raw) { int k = inflate.Read(buffer, read, raw - read); if (k <= 0) break; read += k; } if (read != raw) { problem = "corrupt block"; break; } }
                using var block = new BinaryReader(new MemoryStream(buffer));
                while (block.BaseStream.Position < raw) records.Add(Read(block));
            }
            return records;
        }

        static void Vec(BinaryWriter w, Vector3 v) { w.Write(v.x); w.Write(v.y); w.Write(v.z); }
        static Vector3 Vec(BinaryReader r) => new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
    }

    /// <summary>
    /// Appends records to a recording. Records are serialised on the calling (main) thread into a buffer; full buffers are
    /// compressed and appended to the file on a worker, one after another, so the frame never waits for the disk.
    /// </summary>
    public sealed class ScanRecorder : IDisposable
    {
        readonly FileStream file;
        MemoryStream buffer = new MemoryStream();
        BinaryWriter writer;
        Task pending = Task.CompletedTask;
        readonly object gate = new object();
        long written;
        public string Path { get; }
        public long Bytes { get { lock (gate) return written; } }
        public string Failure { get; private set; }
        public int Records { get; private set; }

        public ScanRecorder(string path, ScanRecordingHeader header)
        {
            Path = path;
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
            file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            ScanRecording.WriteMagic(file); written = file.Length;
            writer = new BinaryWriter(buffer);
            Add(new ScanRecord { Type = ScanRecordType.Header, Text = JsonUtility.ToJson(header) });
            Flush();
        }

        public int Pending => (int)buffer.Length;
        public void Add(ScanRecord record) { if (writer == null) return; ScanRecording.Write(writer, record); Records++; }

        /// <summary>Hand the buffered records to the worker as one block.</summary>
        public void Flush()
        {
            if (writer == null || buffer.Length == 0) return;
            writer.Flush();
            var raw = buffer.GetBuffer(); int length = (int)buffer.Length;
            buffer = new MemoryStream(); writer = new BinaryWriter(buffer);
            pending = pending.ContinueWith(_ =>
            {
                try
                {
                    var packed = ScanRecording.Compress(raw, length);
                    var head = new byte[8];
                    BitConverter.GetBytes(packed.Length).CopyTo(head, 0); BitConverter.GetBytes(length).CopyTo(head, 4);
                    file.Write(head, 0, 8); file.Write(packed, 0, packed.Length); file.Flush();
                    lock (gate) written += 8 + packed.Length;
                }
                catch (Exception e) { Failure = e.Message; }
            }, TaskScheduler.Default);
        }

        /// <summary>Flush, wait for the worker (bounded) and close the file.</summary>
        public void Dispose()
        {
            if (writer == null) return;
            Flush(); writer = null;
            try { pending.Wait(TimeSpan.FromSeconds(10)); } catch (AggregateException) { }
            file.Dispose();
        }
    }
}
