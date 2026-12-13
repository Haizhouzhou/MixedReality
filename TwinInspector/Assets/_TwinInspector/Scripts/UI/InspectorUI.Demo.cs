using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace TwinInspector
{
    /// <summary>
    /// Demo day: a first-time wearer stands on a mat and goes through the poster's four steps on the dock (v1.16.1): 01 Scan
    /// (the twin alone), 02 Align (the twin as lines on the room, with how it was fitted), 03 What's new (new, missing and moved
    /// objects are boxed; pinch one to select it, then Confirm or Dismiss it, Undo for 5 s) and 04 Findings (what they
    /// confirmed, shown in the twin with a count by kind). Everything fragile happens before raters come,
    /// on operator pages that open from a 2 s hold on the dock's left cell: alignment (Auto align with a wall height, fine
    /// steps around the operator, two floor marks to restore it after a restart), Next rater (export and clear), Idle, and the
    /// switch back to the Classic UI. A plain press on the left cell asks first (uiSwitch): switch UI, operator page or cancel.
    /// </summary>
    public sealed partial class InspectorUI
    {
        string lastSavedId; float undoUntil, noMeshSince = -1;
        string pendingDemoSpace;
        /// <summary>Changes the current rater dismissed ("not a real change"); Next rater clears them.</summary>
        int dismissedThisRater;
        /// <summary>The page the UI switch confirmation returns to on Cancel.</summary>
        string uiSwitchReturn = "setup";
        bool coarseOperator;
        /// <summary>Seconds a saved finding can be undone from the Find changes page.</summary>
        public const float UndoSeconds = 5;
        /// <summary>The room scan is missing this long before the operator page warns.</summary>
        const float NoMeshWarningS = 8;

        /// <summary>The rater UI is on (see <see cref="DemoPreferences.Active"/>); otherwise the Classic UI.</summary>
        public bool DemoActive => DemoPreferences.Active;
        string Home => DemoActive ? "demoStart" : "setup";
        string AlignBack => DemoActive ? "operatorAlign" : "align";
        string AlignDone => DemoActive ? "operatorAlign" : "setup";
        bool UndoActive => lastSavedId != null && Time.unscaledTime < undoUntil;

        /// <summary>The year of the space's scan, for "2022 TWIN" (a 2026 scan reads 2026).</summary>
        public string TwinYear
        {
            get
            {
                var scan = app && app.Space != null ? app.Space.scan : null;
                var match = scan == null ? null : System.Text.RegularExpressions.Regex.Match(scan, @"20\d\d");
                return match != null && match.Success ? match.Value : "2022";
            }
        }

        /// <summary>The day of the space's scan, from its name (navvis_2026-12-02_…), in the UI language: "2 Dec 2026" (zh
        /// "2026-12-02", the bundled Chinese subset has no 年月日). A scan made 12 days before the demo reads oddly as a year.</summary>
        public string ScanDate => FormatScanDate(app && app.Space != null ? app.Space.scan : null, L.Get("date.dayMonthYear0123"), L.Get("date.months").Split(','), TwinYear);

        /// <summary>{0} day, {1} month name from <paramref name="months"/>, {2} year, {3} month number (pure, for tests).</summary>
        public static string FormatScanDate(string scan, string format, string[] months, string fallback)
        {
            var match = scan == null ? null : System.Text.RegularExpressions.Regex.Match(scan, @"(20\d\d)-(\d\d)-(\d\d)");
            if (match == null || !match.Success || months == null || months.Length != 12) return fallback;
            int year = int.Parse(match.Groups[1].Value), month = int.Parse(match.Groups[2].Value), day = int.Parse(match.Groups[3].Value);
            if (month < 1 || month > 12) return fallback;
            return string.Format(System.Globalization.CultureInfo.InvariantCulture, format, day, months[month - 1], year, month);
        }

        /// <summary>The rater steps in the poster's order: 01 Scan (Twin view), 02 Align (Overlay), 03 What's new, 04 Findings.</summary>
        public static readonly string[] DemoSteps = { "demoTwin", "demoOverlay", "demoChanges", "findings" };

        /// <summary>A tool strip cell: the four rater steps, or the four Classic sections.</summary>
        public void StripPressed(int cell)
        {
            string[] targets = DemoActive ? DemoSteps : new[] { "mode", "align", "annotate", "list" };
            Show(targets[Mathf.Clamp(cell, 0, 3)]);
        }

        /// <summary>A plain press on the left cell: Setup in the Classic UI; for raters a confirmation that offers the Classic UI or
        /// the operator page, so a tap behind the operator's back changes nothing. Held 2 s it still opens the operator page.</summary>
        public void GearPressed()
        {
            if (!DemoActive) { Show("setup"); return; }
            AskUiSwitch(page);
        }

        /// <summary>Opens the UI switch confirmation; Cancel returns to <paramref name="from"/>.</summary>
        void AskUiSwitch(string from)
        {
            if (from != "uiSwitch") uiSwitchReturn = string.IsNullOrEmpty(from) ? Home : from;
            Show("uiSwitch");
        }

        /// <summary>Switch to the other UI, open the operator page, or go back. Reached with a plain press in both UIs (rater UI:
        /// the left cell; Classic UI: Setup, Rater UI), because a steady 2 s hold is hard to hit with a hand on the headset.</summary>
        void UiSwitchPage()
        {
            bool toClassic = DemoActive;
            panel.Header(L.Get("uiSwitch.label"), L.Get(toClassic ? "uiSwitch.toClassic.heading" : "uiSwitch.toRater.heading"), "v" + Application.version);
            panel.Text(L.Get(toClassic ? "uiSwitch.toClassic.body" : "uiSwitch.toRater.body"), 24, 100, 432, 132, 18);
            panel.Button(L.Get("button.switch"), 24, 248, 144, () => SetDemo(!DemoActive), true);
            panel.Button(L.Get("uiSwitch.operator"), 168, 248, 144, () => Show("operator"));
            panel.Button(L.Get("button.cancel"), 312, 248, 144, () => Show(uiSwitchReturn == "uiSwitch" ? Home : uiSwitchReturn));
        }

        void SetDemo(bool demo)
        {
            DemoPreferences.Active = demo;
            DevLog.Write("UI: " + (demo ? "rater (demo day)" : "classic"));
            app.ApplyDemoServices(); spatialStrip.ApplyMode();
            Show(demo ? "demoStart" : "setup");
        }

        static int? DemoStripIndex(string target)
        {
            int step = System.Array.IndexOf(DemoSteps, target);
            if (step >= 0) return step;
            switch (target)
            {
                case "demoStart": return -1;
                case "uiSwitch": case "idle": case "operator": case "operatorSetup": case "operatorAlign": case "operatorNudge": case "landmarks": case "operatorSpace": return ToolStrip.SetupIndex;
                default: return null;
            }
        }

        void LeaveDemoPage(string from, string to)
        {
            if (!app.Ready || from == to) return;
            if (from == "landmarks" && app.Landmarks) app.Landmarks.Cancel();
            if (from == "demoChanges" && app.Changes && app.Changes.Selected != null) app.Changes.Select(null);
        }

        /// <summary>Each rater step sets its view; the operator's alignment pages show the twin over the room.</summary>
        void EnterDemoPage(string target)
        {
            if (!app.Ready) return;
            switch (target)
            {
                case "demoStart": case "idle":
                    app.Compare.Enabled = false; app.Style.SetMode(ViewMode.Passthrough); spatialStrip.RefreshLabels(); break;
                case "demoOverlay":
                    app.Compare.Enabled = false; app.Style.SetMode(ViewMode.Overlay); app.Style.SetTechnical(true); app.Style.SetBlend(.45f); break;
                case "demoTwin":
                    app.Compare.Enabled = false; app.Style.SetMode(ViewMode.Twin); app.Style.SetTechnical(false); break;
                case "demoChanges":
                    app.Style.SetMode(ViewMode.Passthrough); app.Compare.Enabled = true; break;
                case "findings":
                    // The record in the scan it updates: the twin alone, with the confirmed findings drawn in it.
                    app.Compare.Enabled = false; app.Style.SetMode(ViewMode.Twin); app.Style.SetTechnical(false); break;
                case "operatorAlign": case "operatorNudge": case "landmarks":
                    app.Compare.Enabled = false; if (app.Style.Mode != ViewMode.Overlay) app.Style.SetMode(ViewMode.Overlay); break;
            }
        }

        bool DemoPage(string name)
        {
            if (!app.Ready) return false;
            switch (name)
            {
                case "demoStart": DemoStartPage(); return true;
                case "demoOverlay": DemoOverlayPage(); return true;
                case "demoTwin": DemoTwinPage(); return true;
                case "demoChanges": DemoChangesPage(); return true;
                case "findings": FindingsPage(); return true;
                case "idle": IdlePage(); return true;
                case "uiSwitch": UiSwitchPage(); return true;
                case "operator": OperatorPage(); return true;
                case "operatorSetup": OperatorSetupPage(); return true;
                case "operatorAlign": OperatorAlignPage(); return true;
                case "operatorNudge": OperatorNudgePage(); return true;
                case "landmarks": LandmarksPage(); return true;
                case "operatorSpace": OperatorSpacePage(); return true;
                default: return false;
            }
        }

        /// <summary>A pinch on a change or a saved finding in the room (from AnnotationVisuals). The first pinch on a change
        /// selects it; a second pinch on the same one saves it.</summary>
        public void DemoPick(Candidate candidate, string annotationId)
        {
            if (candidate != null)
            {
                if (app.Changes.Selected != null && app.Changes.Selected.id == candidate.id) { SaveSelectedChange(); return; }
                app.Changes.Select(candidate);
                if (page != "demoChanges") Show("demoChanges"); else Render();
                return;
            }
            if (annotationId == null) return;
            app.Annotations.Select(annotationId);
            if (page != "demoChanges" && page != "findings") Show("findings"); else Render();
        }

        /// <summary>"Not a real change": hidden for the rest of this rater's turn (Next rater brings it back).</summary>
        void DismissSelectedChange()
        {
            if (app.Changes.Selected == null) return;
            app.Changes.Dismiss(); dismissedThisRater++; Render();
        }

        void SaveSelectedChange()
        {
            var saved = app.Changes.Confirm();
            if (saved == null) { Render(); return; }
            lastSavedId = saved.id; undoUntil = Time.unscaledTime + UndoSeconds;
            app.Annotations.Select(null);
            Notify(L.Format("demo.toast.saved0", saved.index));
            if (page != "demoChanges") Show("demoChanges"); else Render();
        }

        void UndoSave()
        {
            if (lastSavedId != null && app.Annotations.Remove(lastSavedId)) { DevLog.Write("Finding undone: " + lastSavedId); Notify(L.Get("demo.toast.undone")); }
            lastSavedId = null; undoUntil = 0; Render();
        }

        void DeleteFinding()
        {
            var item = app.Annotations.Selected; if (item == null) return;
            if (item.id == lastSavedId) lastSavedId = null;
            DevLog.Write("Finding deleted: " + item.id);
            app.Annotations.DeleteSelected(); Notify(L.Get("toast.annotationDeleted"));
        }

        /// <summary>"New object", "Gone since the scan" or "Moved object".</summary>
        static string KindName(CandidateKind kind) => L.Get(kind == CandidateKind.Missing ? "demo.kind.missing" : kind == CandidateKind.Changed ? "demo.kind.changed" : "demo.kind.new");

        /// <summary>How the twin was placed, for the Align step (pure, for tests): Auto align with its wall fit, the two floor
        /// marks, or a saved alignment; "then fine steps" after a later move by hand. Empty while not aligned.</summary>
        public static string FitText(bool aligned, string method, float rmsM, float inliers, bool adjusted)
        {
            if (!aligned) return "";
            if (method == "auto") return L.Format(adjusted ? "demo.fit.autoAdjusted01" : "demo.fit.auto01", rmsM * 100, inliers * 100);
            if (method == "marks") return L.Get(adjusted ? "demo.fit.marksAdjusted" : "demo.fit.marks");
            return L.Get("demo.fit.saved");
        }

        string Fit => FitText(app.Anchors.Status != "Not aligned", app.Anchors.FitMethod, app.Anchors.FitRmsM, app.Anchors.FitInliers, app.Anchors.FitAdjusted);

        /// <summary>Confirmed findings by kind (new, missing, moved) and the dismissed count, one line (pure, for tests).</summary>
        public static string FindingsSummary(IEnumerable<AnnotationType> kinds, int dismissed)
        {
            int added = 0, missing = 0, moved = 0;
            foreach (var kind in kinds) { if (kind == AnnotationType.New) added++; else if (kind == AnnotationType.Missing) missing++; else if (kind == AnnotationType.Changed) moved++; }
            return L.Format("demo.findings.summary0123", added, missing, moved, dismissed);
        }

        /// <summary>Called every frame: the room scan watch for the operator page, and the end of the Undo window.</summary>
        void DemoUpdate()
        {
            if (!app.Ready) return;
            bool mesh = app.SceneSource != null && app.SceneSource.Chunks.Count > 0;
            if (mesh) noMeshSince = -1; else if (noMeshSince < 0) noMeshSince = Time.unscaledTime;
            if (lastSavedId != null && Time.unscaledTime >= undoUntil) { lastSavedId = null; if (page == "demoChanges") Render(); }
        }

        /// <summary>Four times a second: the live lines of the demo and operator pages.</summary>
        void DemoRefresh()
        {
            if (!liveText || !app.Ready) return;
            if (page == "demoChanges") liveText.text = ChangesReadout;
            else if (page == "operator") liveText.text = OperatorReadout;
            else if (page == "operatorAlign") liveText.text = AlignReadout;
            else if (page == "landmarks") liveText.text = L.Get(app.Landmarks.Status);
            else if (page == "idle") liveText.text = BatteryText;
        }

        // ---- Rater pages ----

        void DemoStartPage()
        {
            panel.Header(L.Get("demo.label"), L.Get("demo.start.heading"), app.Space.name);
            panel.Text(L.Format("demo.start.body0", ScanDate), 24, 100, 432, 88, 18);
            // Not aligned yet: a line for the operator, who sets up before raters come.
            if (app.Anchors.Status == "Not aligned") panel.Text(L.Get("demo.start.notAligned"), 24, 184, 432, 20, DesignTokens.Label);
            // Raters start only on an aligned twin: an unaligned one sits at an arbitrary place and turn (AppBootstrap).
            var start = panel.Button(L.Get("demo.start.button"), 24, 208, 432, () => Show(DemoSteps[0]), true);
            start.interactable = app.Anchors.Status != "Not aligned";
            // A large first target (72 mm): the first thing a new wearer presses.
            ((RectTransform)start.transform).sizeDelta = new Vector2(432, 72);
            ((RectTransform)start.transform.Find("Fill")).sizeDelta = new Vector2(430, 70);
            var label = start.GetComponentInChildren<TMP_Text>(); label.rectTransform.sizeDelta = new Vector2(408, 56); label.fontSizeMax = DesignTokens.Display; label.fontSize = DesignTokens.Display;
        }

        void ViewStyleButtons()
        {
            panel.Button(L.Get("demo.style.lines"), 24, 248, 208, () => { app.Style.SetTechnical(true); Render(); }, app.Style.Technical);
            panel.Button(L.Get("demo.style.colour"), 248, 248, 208, () => { app.Style.SetTechnical(false); Render(); }, !app.Style.Technical);
        }

        /// <summary>02 Align: the scan as lines on the room, and how it was fitted (the poster's Q2).</summary>
        void DemoOverlayPage()
        {
            panel.Header(L.Get("demo.step.overlay"), L.Format("demo.overlay.heading0", ScanDate));
            panel.Text(L.Format("demo.overlay.body0", ScanDate), 24, 100, 432, 96, 18);
            panel.Text(Fit, 24, 200, 432, 40, 16);
            ViewStyleButtons();
        }

        void DemoTwinPage()
        {
            panel.Header(L.Get("demo.step.twin"), L.Format("demo.twin.heading0", ScanDate));
            panel.Text(L.Format("demo.twin.body0", ScanDate), 24, 100, 432, 132, 18);
            ViewStyleButtons();
        }

        void DemoChangesPage()
        {
            var candidate = app.Changes.Selected;
            panel.Header(L.Get("demo.step.changes"), L.Format("demo.changes.heading0", ScanDate), L.Format("demo.changes.meta0", app.Changes.Candidates.Count));
            liveText = panel.Text(ChangesReadout, 24, 100, 432, 44, 16); liveText.overflowMode = TextOverflowModes.Truncate;
            if (candidate != null)
            {
                float distance = Vector3.Distance(app.Viewer.transform.position, candidate.CentroidWorld(app.Root));
                panel.Text(L.Format("demo.changes.selected012", KindName(candidate.kind), Size(candidate.extent_m), distance), 24, 152, 432, 88, 18);
                panel.Button(L.Get("demo.changes.dismiss"), 24, 248, 208, DismissSelectedChange);
                panel.Button(L.Get("demo.changes.confirm"), 248, 248, 208, SaveSelectedChange, true);
                return;
            }
            if (UndoActive)
            {
                var saved = Find(lastSavedId);
                panel.Text(L.Format("demo.changes.saved0", saved != null ? saved.index : 0), 24, 152, 432, 88, 18);
                panel.Button(L.Get("demo.undo"), 24, 248, 208, UndoSave, true);
                panel.Button(L.Get("demo.button.findings"), 248, 248, 208, () => Show("findings"));
                return;
            }
            var finding = app.Annotations.Selected;
            if (finding != null)
            {
                panel.Text(L.Format("demo.changes.finding0", finding.index), 24, 152, 432, 88, 18);
                panel.Button(L.Get("button.close"), 24, 248, 208, () => app.Annotations.Select(null));
                panel.Button(L.Get("button.delete"), 248, 248, 208, DeleteFinding);
                return;
            }
            panel.Text(L.Get("demo.changes.hint"), 24, 152, 432, 88, 18);
        }

        string ChangesReadout
        {
            get
            {
                var c = app.Compare;
                if (!c.TwinReady) return L.Get("demo.changes.preparing");
                if (app.SceneSource == null || app.SceneSource.Chunks.Count == 0) return L.Get("text.compareNoMesh");
                if (app.Changes.AlignmentSuspect) return L.Get("demo.changes.suspect");
                return L.Format("demo.changes.progress0", c.Coverage.Summarize().Ratio * 100);
            }
        }

        void FindingsPage()
        {
            var items = new List<Annotation>(app.Annotations.Items);
            panel.Header(L.Get("demo.step.findings"), L.Get("demo.findings.heading"), L.Format("demo.findings.meta0", items.Count));
            var kinds = new List<AnnotationType>(); foreach (var item in items) kinds.Add(item.Kind);
            panel.Text(FindingsSummary(kinds, dismissedThisRater), 24, 220, 432, 24, 16);
            var rows = panel.Scroll(items.Count * 56);
            if (items.Count == 0) panel.Text(L.Get("demo.findings.empty"), 0, 0, 432, 112, 18, parent: rows);
            for (int n = 0; n < items.Count; n++)
            {
                var item = items[n];
                var at = app.Root.TwinToWorld(TwinRoot.Vector(item.position_twin));
                panel.Row(L.Format("demo.findings.row0123", item.index, AnnotationTypes.Prefix(item.Kind), Size(item.region?.extent_m), Vector3.Distance(app.Viewer.transform.position, at)) + " · " + Direction(at),
                    n * 56, () => { app.Annotations.Select(item.id); Notify(Direction(at) + " · #" + item.index.ToString("D2")); }, app.Annotations.Selected == item, rows);
                var row = rows.GetChild(rows.childCount - 1); var text = row.GetComponentInChildren<TMP_Text>();
                text.fontSize = 16; text.fontSizeMin = 16; text.fontSizeMax = 16; text.rectTransform.anchoredPosition = new Vector2(48, -7); text.rectTransform.sizeDelta = new Vector2(372, 44);
                var glyph = PanelBase.Rectangle("Type glyph", row, 10, 14, 28, 28).gameObject.AddComponent<AnnotationGlyph>(); glyph.Kind = item.Kind; glyph.raycastTarget = false;
            }
            var delete = panel.Button(L.Get("button.delete"), 24, 248, 208, DeleteFinding); delete.interactable = app.Annotations.Selected != null;
            panel.Button(L.Get("demo.findings.more"), 248, 248, 208, () => Show("demoChanges"), true);
        }

        Annotation Find(string id) { foreach (var a in app.Annotations.Items) if (a.id == id) return a; return null; }

        /// <summary>"0.6 × 0.4 × 0.8 m" (width, depth, height), or empty when not known.</summary>
        static string Size(float[] extent) => extent == null || extent.Length != 3 ? "" : L.Format("demo.size012", extent[0], extent[1], extent[2]);

        string Direction(Vector3 point)
        {
            var local = app.Viewer.transform.InverseTransformPoint(point);
            return local.z < 0 ? L.Get("text.behindYou") : Mathf.Abs(local.x) > .5f ? (local.x < 0 ? L.Get("text.left") : L.Get("text.right")) : L.Get("text.ahead");
        }

        // ---- Operator pages ----

        string BatteryText
        {
            get
            {
                float level = SystemInfo.batteryLevel;
                string charge = SystemInfo.batteryStatus == BatteryStatus.Charging ? L.Get("operator.charging") : SystemInfo.batteryStatus == BatteryStatus.Full ? L.Get("operator.full") : "";
                return level < 0 ? L.Get("text.nA") : Mathf.RoundToInt(level * 100) + " %" + (charge == "" ? "" : " · " + charge);
            }
        }

        string OperatorReadout
        {
            get
            {
                int chunks = app.SceneSource?.Chunks.Count ?? 0;
                string text = app.Performance.Readout + "\n" + L.Format("operator.meshBattery01", chunks, BatteryText) + "\n" + L.Get(app.Anchors.Status)
                    + " · " + L.Format("operator.tuning012", RuntimeTuning.MaxTriangles(app.Config) / 1000, RuntimeTuning.Samples, RuntimeTuning.RefreshRate);
                if (noMeshSince >= 0 && Time.unscaledTime - noMeshSince > NoMeshWarningS) text += "\n" + L.Get("operator.noMesh");
                return text;
            }
        }

        void OperatorPage()
        {
            panel.Header(L.Get("operator.label"), L.Get("operator.heading"), "v" + Application.version);
            liveText = panel.Text(OperatorReadout, 24, 96, 432, 144, 15); liveText.overflowMode = TextOverflowModes.Truncate;
            panel.Button(L.Get("operator.nextRater"), 24, 248, 108, NextRater, true);
            panel.Button(L.Get("operator.idle"), 132, 248, 108, () => Show("idle"));
            panel.Button(L.Get("operator.setup"), 240, 248, 108, () => Show("operatorSetup"));
            panel.Button(L.Get("button.close"), 348, 248, 108, () => Show(Home));
        }

        /// <summary>Saves this rater's findings to files/exports (JSON, CSV, patches), clears them and the scan, keeps the
        /// alignment and the loaded twin, and shows the start card for the next rater.</summary>
        void NextRater()
        {
            int count = app.Annotations.Items.Count, dismissed = dismissedThisRater;
            Run(async () =>
            {
                if (count > 0) await AnnotationExporter.ExportAsync(app.Annotations);
                app.Annotations.Clear(); app.Changes.Select(null); app.Compare.Enabled = false; app.Compare.ClearScan();
                // What this rater dismissed comes back for the next one.
                app.Changes.RestoreDismissed(); dismissedThisRater = 0;
                lastSavedId = null; undoUntil = 0;
                DevLog.Write("Next rater: " + count + " findings exported, " + dismissed + " changes dismissed, all cleared");
            }, () => { Show(Home); Notify(L.Format("operator.nextRater.done0", count)); });
        }

        void IdlePage()
        {
            panel.Header(L.Get("operator.label"), L.Get("operator.idle.heading"));
            panel.Text(L.Get("operator.idle.body"), 24, 100, 432, 88, 18);
            liveText = panel.Text(BatteryText, 24, 192, 432, 24, 16);
            panel.Button(L.Get("operator.resume"), 24, 248, 432, () => Show(Home), true);
        }

        void OperatorSetupPage()
        {
            panel.Header(L.Get("operator.label"), L.Get("operator.setup.heading"), app.Space.name);
            panel.Button(L.Get("operator.alignment"), 24, 104, 144, () => Show("operatorAlign"), true);
            panel.Button(L.Get("operator.floorMarks"), 168, 104, 144, () => Show("landmarks"));
            panel.Button(L.Get("operator.space"), 312, 104, 144, () => { pendingDemoSpace = null; Show("operatorSpace"); });
            panel.Button(L.Get(DemoPreferences.PersonFilter ? "operator.peopleIgnored" : "operator.peopleCounted"), 24, 168, 144,
                () => { DemoPreferences.PersonFilter = !DemoPreferences.PersonFilter; app.ApplyDemoServices(); Render(); }, DemoPreferences.PersonFilter);
            panel.Button(L.Get(DemoPreferences.ShowMissing ? "operator.missingShown" : "operator.missingHidden"), 168, 168, 144,
                () => { DemoPreferences.ShowMissing = !DemoPreferences.ShowMissing; app.ApplyDemoServices(); Render(); }, DemoPreferences.ShowMissing);
            panel.Button(L.Get("button.language"), 312, 168, 144, () => { languageReturn = "operatorSetup"; Show("language"); });
            panel.Button(L.Get("button.performance"), 24, 248, 144, () => Show("performance"));
            panel.Button(L.Get(DemoActive ? "operator.classicUi" : "operator.raterUi"), 168, 248, 144, () => SetDemo(!DemoActive));
            panel.Button(L.Get("button.back"), 312, 248, 144, () => Show("operator"));
        }

        string AlignReadout => L.Get(app.Anchors.Status) + " · " + L.Format("operator.wallsAbove0", AutoAlignment.WallTopMin) + " · " + L.Format("text.datum0F2M", app.Style.DatumZ);

        /// <summary>Auto align on the empty hall with the wall height above the poster panels, fine steps, then Save.</summary>
        void OperatorAlignPage()
        {
            panel.Header(L.Get("operator.label"), L.Get("operator.alignment"), app.Space.name);
            var auto = panel.Button(L.Get("button.autoAlign"), 24, 104, 208, () => { app.AutoAlign.Begin(); Show("auto"); }, true);
            auto.interactable = app.SceneSource != null;
            panel.Button(L.Format("operator.walls0", AutoAlignment.WallTopMin), 248, 104, 208, () => { DemoPreferences.WallTopMin = DemoPreferences.NextWallTop(AutoAlignment.WallTopMin); Render(); });
            panel.Button(L.Get("button.fineAdjustment"), 24, 168, 208, () => Show("operatorNudge"));
            panel.Button(L.Get("button.snapToFloor"), 248, 168, 208, () => Notify(app.Manual.SnapFloor(app.Viewer) ? L.Get("text.floorAligned") : L.Get("text.noTrackedFloorAvailable")));
            liveText = panel.Text(AlignReadout, 24, 224, 432, 20, DesignTokens.Label); liveText.overflowMode = TextOverflowModes.Truncate;
            panel.Button(L.Get("button.saveAlignment"), 24, 248, 208, () => Run(app.Anchors.SaveAsync, () => Notify(L.Get(app.Anchors.Status))), true);
            panel.Button(L.Get("button.back"), 248, 248, 208, () => Show("operatorSetup"));
        }

        /// <summary>Steps along and around the operator's own view: what lies under them stays put when turning.</summary>
        void OperatorNudgePage()
        {
            float d = coarseOperator ? .05f : .01f, yaw = coarseOperator ? 1 : .25f;
            panel.Header(L.Get("operator.label"), L.Get("button.fineAdjustment"), L.Format("operator.step01", d * 100, yaw));
            void Nudge(float right, float forward, float turn) => app.Manual.NudgeAroundViewer(app.Viewer.transform, right, forward, 0, turn);
            panel.Button(L.Get("button.left"), 24, 104, 144, () => Nudge(-d, 0, 0));
            panel.Button(L.Get("button.forward"), 168, 104, 144, () => Nudge(0, d, 0));
            panel.Button(L.Get("button.right"), 312, 104, 144, () => Nudge(d, 0, 0));
            panel.Button(L.Get("button.yawMinus"), 24, 168, 144, () => Nudge(0, 0, -yaw));
            panel.Button(L.Get("button.backwards"), 168, 168, 144, () => Nudge(0, -d, 0));
            panel.Button(L.Get("button.yawPlus"), 312, 168, 144, () => Nudge(0, 0, yaw));
            panel.Button(L.Get(coarseOperator ? "button.stepCoarse" : "button.stepFine"), 24, 248, 208, () => { coarseOperator = !coarseOperator; Render(); });
            panel.Button(L.Get("button.back"), 248, 248, 208, () => Show("operatorAlign"));
        }

        void LandmarksPage()
        {
            panel.Header(L.Get("operator.label"), L.Get("operator.floorMarks"), app.Space.name);
            liveText = panel.Text(L.Get(app.Landmarks.Status), 24, 100, 432, 24, 16, true);
            string labels = app.Landmarks.Labels;
            panel.Text(labels == "" ? L.Get("operator.landmarks.body") : labels, 24, 128, 432, 112, 15);
            panel.Button(L.Get("operator.landmarks.record"), 24, 248, 144, () => app.Landmarks.BeginRecord());
            var restore = panel.Button(L.Get("operator.landmarks.restore"), 168, 248, 144, () => app.Landmarks.BeginRestore(), true);
            restore.interactable = app.Landmarks.HasSaved;
            panel.Button(L.Get("button.back"), 312, 248, 144, () => Show("operatorSetup"));
        }
        void LandmarksChanged() { if (page == "landmarks") Render(); }

        void OperatorSpacePage()
        {
            var spaces = app.Spaces.spaces; bool usable(TwinSpace s) => TwinPaths.Available(app.Config, s);
            var marked = app.Spaces.Find(pendingDemoSpace) ?? app.Space;
            panel.Header(L.Get("operator.label"), L.Get("page.space.heading"), app.Space.name);
            SpaceGrid(spaces, usable, marked, space => { pendingDemoSpace = space.id; Render(); });
            panel.Button(L.Get("button.back"), 24, 248, 208, () => Show("operatorSetup"));
            var target = app.Spaces.Find(pendingDemoSpace);
            var change = panel.Button(L.Get("button.switch"), 248, 248, 208, () =>
            {
                DemoPreferences.Space = target.id;
                Run(() => app.SwitchSpaceAsync(target.id));
            }, true);
            change.interactable = target != null && target != app.Space && usable(target);
        }
    }
}
