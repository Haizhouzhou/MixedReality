using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace TwinInspector.Editor
{
    /// <summary>
    /// Scores change detection on the Dec 2 CAB G replay (work/scans/CAB_G_HD-20260612-074814.tirec, its LOD0 twin cache)
    /// with known edits: boxes only in the twin (should be Missing) in the open, against a wall and in corners, of several
    /// sizes; twin furniture removed (should be New); and the recording as it is (should find nothing). Each group is one
    /// call, short enough for the Editor's command timeout:
    /// <c>ChangeBenchmark.Run("clean" | "misaligned" | "open" | "wall" | "new" | "all")</c>. Results are appended to
    /// work/scans/benchmark.tsv: group, case, size, expected, result (clear / strong hint / hint / none / wrong), detail.
    /// </summary>
    public static class ChangeBenchmark
    {
        public static string Root = Path.GetFullPath(Path.Combine(Application.dataPath, "../../work/scans")) + "/";
        public static string Recording => Root + "CAB_G_HD-20260612-074814.tirec";
        public static string Twin => Root + "cache/CAB_G_HD-lod0.twincells";

        public static readonly float[] Sizes = { .2f, .3f, .4f, .6f, .8f };

        struct Site { public string Name; public Func<float, (Vector3 min, Vector3 max)> Box; public bool Add; }

        static Site Free(string name, float x, float y) => new Site { Name = name, Add = true, Box = s => (new Vector3(x - s / 2, y - s / 2, 0), new Vector3(x + s / 2, y + s / 2, .8f)) };
        /// <summary>A box with its back against a wall (and a side against another in a corner): wx/wy is the wall's plane
        /// and dx/dy which way the box goes from it (0: centred on x or y).</summary>
        static Site Against(string name, float x, float y, int dx, int dy) => new Site { Name = name, Add = true, Box = s =>
        {
            float x0 = dx > 0 ? x : dx < 0 ? x - s : x - s / 2, y0 = dy > 0 ? y : dy < 0 ? y - s : y - s / 2;
            return (new Vector3(x0, y0, 0), new Vector3(x0 + s, y0 + s, .8f));
        } };
        static Site Removed(string name, float x, float y) => new Site { Name = name, Add = false, Box = s => (new Vector3(x - s / 2, y - s / 2, .15f), new Vector3(x + s / 2, y + s / 2, 1.5f)) };

        static readonly Site[] Open = { Free("open A", 31.0f, 5.75f), Free("open B", 36.5f, 4.95f), Free("open C", 35.1f, 3.9f), Free("open D", 38.7f, 9.1f) };
        static readonly Site[] Walls = { Against("wall E", 36.5f, 8.2f, 0, -1), Against("corner F", 31.0f, 4.2f, 1, 1), Against("corner G", 39.8f, 8.0f, -1, 1), Against("corner H", 33.6f, 2.4f, 1, 1) };
        static readonly Site[] Furniture = { Removed("furniture I", 33.1f, 6.7f), Removed("counter J", 34.6f, 7.5f) };

        public static string Run(string group, ChangeDetector.Parameters? parameters = null)
        {
            var p = parameters ?? ChangeDetector.Parameters.Default;
            var lines = new List<string>();
            if (group == "clean" || group == "all") Clean("clean", Matrix4x4.identity, p, lines);
            if (group == "misaligned" || group == "all")
            {
                // About the error left after alignment: a few centimetres and a degree or two, in each direction.
                Clean("misaligned", Matrix4x4.Translate(new Vector3(.05f, 0, 0)), p, lines);
                Clean("misaligned", Matrix4x4.Translate(new Vector3(0, -.08f, 0)), p, lines);
                Clean("misaligned", Matrix4x4.Translate(new Vector3(.07f, .07f, 0)), p, lines);
                Clean("misaligned", Matrix4x4.Translate(new Vector3(0, 0, .05f)), p, lines);
                // Turned about the middle of the walk, not the twin's origin 30 m away.
                var pivot = new Vector3(34.5f, 6.5f, 0);
                Matrix4x4 Turn(float degrees, Vector3 shift) => Matrix4x4.Translate(pivot + shift) * Matrix4x4.Rotate(Quaternion.Euler(0, 0, degrees)) * Matrix4x4.Translate(-pivot);
                Clean("misaligned", Turn(1.5f, Vector3.zero), p, lines);
                Clean("misaligned", Turn(-1f, new Vector3(-.05f, .05f, 0)), p, lines);
            }
            if (group == "open" || group == "all") Sweep("open", Open, Sizes, CandidateKind.Missing, p, lines);
            if (group == "wall" || group == "all") Sweep("wall", Walls, Sizes, CandidateKind.Missing, p, lines);
            if (group == "new" || group == "all")
            {
                Sweep("new", Furniture, new[] { .6f, 1f }, CandidateKind.New, p, lines);
                Case("new", "counter arm", 0, CandidateKind.New, new[] { new ScanReplayHarness.Edit { Name = "counter arm", Add = false, Min = new Vector3(33.9f, 6.4f, .15f), Max = new Vector3(35.3f, 8.7f, 1.5f) } }, p, lines);
            }
            File.AppendAllLines(Root + "benchmark.tsv", lines);
            return string.Join("\n", lines);
        }

        static void Clean(string group, Matrix4x4 misalign, ChangeDetector.Parameters p, List<string> lines)
        {
            var json = Execute(new List<ScanReplayHarness.Edit>(), p, misalign);
            var moved = misalign.MultiplyPoint3x4(new Vector3(34.5f, 6.5f, 0)) - new Vector3(34.5f, 6.5f, 0);
            string label = group == "clean" ? "" : $" [{moved.x:F2},{moved.y:F2},{moved.z:F2} yaw {Mathf.DeltaAngle(0, misalign.rotation.eulerAngles.z):F1}]";
            foreach (var c in json.changes) lines.Add(Line(group, "false change" + label, 0, "-", "wrong", $"{c.kind} {c.cells.Length} cells {c.surface:F2} m² at ({c.centre[0]:F1}, {c.centre[1]:F1})"));
            foreach (var h in json.hints) lines.Add(Line(group, "hint" + label, 0, "-", "hint", $"{h.kind} {h.cells.Length} cells {h.surface:F2} m² at ({h.centre[0]:F1}, {h.centre[1]:F1}) close {h.close_share:P0}"));
            int flicker = 0;
            foreach (var c in json.ever)
                if (Array.FindIndex(json.changes, x => x.id == c.id) < 0) { flicker++; lines.Add(Line(group, "shown for a while" + label, 0, "-", "wrong", $"{c.kind} {c.cells.Length} cells {c.surface:F2} m² at ({c.centre[0]:F1}, {c.centre[1]:F1}) {c.from:F0}–{c.until:F0} s")); }
            lines.Add(Line(group, "total" + label, 0, "none", json.changes.Length + flicker == 0 ? "none" : "wrong", $"changes {json.changes.Length}, shown for a while {flicker}, hints {json.hints.Length}"));
        }

        static void Sweep(string group, Site[] sites, float[] sizes, CandidateKind expected, ChangeDetector.Parameters p, List<string> lines)
        {
            foreach (float s in sizes)
            {
                var edits = new List<ScanReplayHarness.Edit>();
                foreach (var site in sites) { var (min, max) = site.Box(s); edits.Add(new ScanReplayHarness.Edit { Name = site.Name, Add = site.Add, Min = min, Max = max }); }
                Score(group, edits, s, expected, Execute(edits, p), lines);
            }
        }

        static void Case(string group, string name, float size, CandidateKind expected, ScanReplayHarness.Edit[] edits, ChangeDetector.Parameters p, List<string> lines)
            => Score(group, new List<ScanReplayHarness.Edit>(edits), size, expected, Execute(new List<ScanReplayHarness.Edit>(edits), p), lines);

        static void Score(string group, List<ScanReplayHarness.Edit> edits, float size, CandidateKind expected, Result json, List<string> lines)
        {
            var used = new HashSet<int>();
            foreach (var e in edits)
            {
                var centre = (e.Min + e.Max) * .5f; float reach = Mathf.Max(e.Max.x - e.Min.x, e.Max.y - e.Min.y) * .5f + .6f;
                bool Near(float[] c) => new Vector2(c[0] - centre.x, c[1] - centre.y).magnitude <= reach;
                string result = "none", detail = "";
                for (int i = 0; i < json.changes.Length; i++)
                {
                    var c = json.changes[i]; if (!Near(c.centre)) continue; used.Add(i);
                    bool right = c.kind == expected.ToString() || c.kind == "Changed";
                    result = right ? "clear" : "wrong";
                    detail = $"{c.kind} {c.cells.Length} cells {c.surface:F2} m²"; break;
                }
                if (result == "none")
                    foreach (var h in json.hints) if (Near(h.centre)) { result = h.kind == expected.ToString() ? (h.strong ? "strong hint" : "hint") : "wrong hint"; detail = $"{h.kind} {h.cells.Length} cells {h.surface:F2} m² close {h.close_share:P0}"; break; }
                lines.Add(Line(group, e.Name, size, expected.ToString(), result, detail));
            }
            for (int i = 0; i < json.changes.Length; i++)
                if (!used.Contains(i)) { var c = json.changes[i]; lines.Add(Line(group, "false change", size, "-", "wrong", $"{c.kind} {c.cells.Length} cells at ({c.centre[0]:F1}, {c.centre[1]:F1})")); }
        }

        static string Line(string group, string name, float size, string expected, string result, string detail)
            => string.Join("\t", group, name, size.ToString("0.0", CultureInfo.InvariantCulture), expected, result, detail);

        sealed class Result { public Item[] changes = Array.Empty<Item>(); public Item[] hints = Array.Empty<Item>(); public Item[] ever = Array.Empty<Item>(); }
        sealed class Item { public string id, kind; public bool strong; public float surface, close_share, from, until; public float[] centre; public float[][] cells = Array.Empty<float[]>(); }

        static Result Execute(List<ScanReplayHarness.Edit> edits, ChangeDetector.Parameters p, Matrix4x4? misalign = null)
        {
            string json = Root + "benchmark-last.json";
            var options = new ScanReplayHarness.Options { Changes = p, JsonPath = json, Misalign = misalign ?? Matrix4x4.identity };
            options.Edits.AddRange(edits);
            ScanReplayHarness.Run(Recording, Twin, options);
            return Newtonsoft.Json.JsonConvert.DeserializeObject<Result>(File.ReadAllText(json));
        }
    }
}
