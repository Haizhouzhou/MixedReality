using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.Hands;

namespace TwinInspector
{
    /// <summary>Numbered inspection pages sharing one summoned world dock with the four-cell tool strip. The demo-day rater UI
    /// and the operator pages are in InspectorUI.Demo.cs.</summary>
    public sealed partial class InspectorUI : MonoBehaviour
    {
        AppBootstrap app;
        PanelBase panel, strip;
        TMP_Text liveText;
        string page = "setup";
        bool coarse, busy, subscribed;
        ToolStrip spatialStrip;
        float nextRefresh;
        readonly HashSet<string> freshAnnotations=new HashSet<string>();
        string lastDiffSignature;
        bool diffRefreshPending;
        float lastUiInteraction;
        readonly GuideFlow guide=new GuideFlow();
        bool guideConsidered;
        string languageReturn = "preferences";
        string pendingSpace;
        public string Page => page;
        public PanelBase Panel => panel;
        /// <summary>The space directory (or its confirmation) is shown and can take input. While it is, panels are pressed with
        /// the hand ray and a pinch whatever the saved input preference; the preference itself is not changed.</summary>
        public bool SpaceDirectoryActive => isActiveAndEnabled && (page == "space" || page == "spaceConfirm") && panel && panel.isActiveAndEnabled && panel.Fade > .5f;

        public void Initialize(AppBootstrap application)
        {
            app = application;
            panel = Instantiate(app.Tokens.PanelPrefab).GetComponent<PanelBase>();
            panel.name = "Inspection panel"; panel.Initialize(app.Tokens,app.Viewer);
            strip = Instantiate(app.Tokens.PanelPrefab).GetComponent<PanelBase>();
            strip.name = "Spatial tool strip"; strip.Initialize(app.Tokens,app.Viewer);
            spatialStrip=strip.gameObject.AddComponent<ToolStrip>(); spatialStrip.Initialize(app,strip);
            spatialStrip.Dock(panel); spatialStrip.ApplyMode();
            Subscribe(); L.Changed += LanguageChanged;
        }
        void LanguageChanged() { spatialStrip.RefreshLabels(); Render(); }
        void Subscribe()
        {
            if (subscribed || !app.Ready) return;
            app.Annotations.Changed += AnnotationChanged;
            app.Placer.Placed += AnnotationPlaced;
            app.Placer.Feedback += Notify;
            app.Markers.Changed += MarkerChanged;
            app.AutoAlign.Changed += AutoAlignChanged;
            app.Changes.Changed += DiffChanged;
            app.Picker.Changed += PickChanged;
            app.Selector.Changed += SelectorChanged;
            app.Landmarks.Changed += LandmarksChanged;
            subscribed = true;
        }
        /// <summary>Drop handlers on services that are about to be destroyed; the next Show subscribes to their replacements.</summary>
        public void ReleaseServices()
        {
            if (!subscribed) return;
            if (app.Annotations != null) app.Annotations.Changed -= AnnotationChanged;
            if (app.Placer) { app.Placer.Placed -= AnnotationPlaced; app.Placer.Feedback -= Notify; }
            if (app.Markers) app.Markers.Changed -= MarkerChanged;
            if (app.AutoAlign) app.AutoAlign.Changed -= AutoAlignChanged;
            if (app.Changes) app.Changes.Changed -= DiffChanged;
            if (app.Picker) app.Picker.Changed -= PickChanged;
            if (app.Selector) app.Selector.Changed -= SelectorChanged;
            if (app.Landmarks) app.Landmarks.Changed -= LandmarksChanged;
            subscribed = false; freshAnnotations.Clear(); lastDiffSignature = null;
        }
        void AnnotationChanged() { if (page == "list" || page == "picker" || page == "demoChanges" || page == "findings") Render(); }
        void AnnotationPlaced() { app.Placer.Active = false; if(app.Annotations.Selected!=null)freshAnnotations.Add(app.Annotations.Selected.id); Show("picker"); }
        void DiffChanged()
        {
            string signature=app.Changes.Visible+":"+app.Changes.Selected?.id+":"+app.Changes.Candidates.Count;
            foreach(var c in app.Changes.Candidates)signature+="/"+c.id;
            if(signature==lastDiffSignature)return;lastDiffSignature=signature;
            if(page=="list"||page=="picker"||page=="display"||page=="demoChanges")diffRefreshPending=true;
        }
        void MarkerChanged() { if (page == "marker") Render(); }
        void AutoAlignChanged() { if (page == "auto") Render(); }
        void PickChanged(){if(page=="picker")Render();}
        void SelectorChanged(){if(page=="select")Render();}
        public void Notify(string message) { if (panel) panel.Notify(message); }
        public void Show(string target)
        {
            Subscribe();
            if(target=="guide"&&page!="guide")guide.Reset();
            // Before the twin loads only the space choice (and its Language page) or Setup can show.
            if (!app.Ready && !(app.ChoosingSpace && (target == "space" || target == "language")) && !(app.AskingScan && target == "scanConfirm"))
                target = app.ChoosingSpace ? "space" : app.AskingScan ? "scanConfirm" : "setup";
            if (target != page) spacePage = -1; // a space list opens on the page of the space in use
            if (page == "marker" && target != "marker" && app.Markers) app.Markers.Cancel();
            if (page == "auto" && target != "auto" && app.AutoAlign)
            {
                // Leaving during review (Cancel, or any other page) puts the twin back unsaved; say so.
                bool discarded = app.AutoAlign.State == AutoAlignState.Review;
                app.AutoAlign.Cancel();
                if (discarded) Notify(L.Get("toast.autoAlignDiscarded"));
            }
            if(page=="picker"&&target!="picker"&&app.Picker)app.Picker.Cancel();
            if(page=="select"&&target!="select"&&app.Selector)app.Selector.Cancel();
            if(page=="dock"&&target!="dock")PlayerPrefs.Save();
            LeaveDemoPage(page,target);
            page = target;
            EnterDemoPage(target);
            if(app.Roam) { app.Roam.Move(Vector2.zero); app.Roam.DragEnabled = target == "roam"; }
            if(app.Ready && (target=="align" || target=="nudge" || target=="height" || target=="marker" || target=="auto" || target=="forget") && app.Style.Mode!=ViewMode.Overlay) app.Style.SetMode(ViewMode.Overlay);
            if(app.Placer) app.Placer.Active=false;
            if(spatialStrip) spatialStrip.Select(DemoStripIndex(target) is int demoCell ? demoCell : (target=="mode"||target=="display"||target=="roam")?0:target=="align"||target=="nudge"||target=="height"||target=="marker"||target=="auto"||target=="forget"||target=="scanConfirm"?1:target=="annotate"||target=="picker"||target=="select"||target=="clearConfirm"||target=="compare"?2:target=="list"?3:SetupPages.Contains(target)?ToolStrip.SetupIndex:-1);
            if (app.Manual) app.Manual.SetActive(target == "align" || target == "nudge" || target == "height");
            if (app.Performance) app.Performance.Visible = target == "diagnostics" || target == "performance" || target == "operator";
            if(spatialStrip) spatialStrip.Reveal();
            panel.gameObject.SetActive(true); Render();
        }
        public void Summon() { if(!app.Placer || !app.Placer.Active) panel.gameObject.SetActive(true); if(spatialStrip) { spatialStrip.Reveal(); spatialStrip.Recenter(); } }
        public void BeginAnnotation()
        {
            if (!app.Ready) return;
            app.Manual.SetActive(false); app.Placer.Active = true; if(spatialStrip) spatialStrip.Select(2);
            panel.gameObject.SetActive(false);
            Notify(L.Get("toast.pointAtASurfaceAndSelect"));
        }
        async void Run(Func<Task> operation, Action after = null)
        {
            if (busy) return;
            busy = true;
            try { await operation(); if (this) after?.Invoke(); }
            catch (Exception error) { DevLog.Write(error.ToString()); if (this) Notify(L.Get("toast.actionFailedSeeDiagnostics")); }
            finally { busy = false; }
        }
        void Render()
        {
            long started=System.Diagnostics.Stopwatch.GetTimestamp();
            diffRefreshPending=false;
            panel.Clear(); liveText = null;
            switch (page)
            {
                case "scanConfirm": ScanConfirmPage(); break;
                case "mode": ViewPage(); break;
                case "display": DisplayPage(); break;
                case "preferences": PreferencesPage(); break;
                case "sound": SoundPage(); break;
                case "input": InputPage(); break;
                case "roam": RoamPage(); break;
                case "align": AlignPage(); break;
                case "nudge": NudgePage(); break;
                case "height": HeightPage(); break;
                case "marker": MarkerPage(); break;
                case "auto": AutoAlignPage(); break;
                case "forget": ForgetPage(); break;
                case "performance": PerformancePage(); break;
                case "list": ListPage(); break;
                case "annotate": AnnotatePage(); break;
                case "picker": PickerPage(); break;
                case "select": SelectPage(); break;
                case "clearConfirm": ClearConfirmPage(); break;
                case "compare": ComparePage(); break;
                case "diagnostics": DiagnosticsPage(); break;
                case "guide": GuidePage(); break;
                case "language": LanguagePage(); break;
                case "space": SpacePage(); break;
                case "spaceConfirm": SpaceConfirmPage(); break;
                case "dock": DockPage(); break;
                default: if (!DemoPage(page)) SetupPage(); break;
            }
            // Each page is rebuilt from scratch on every change; log the slow ones, which show as a stutter after a press.
            double ms=(System.Diagnostics.Stopwatch.GetTimestamp()-started)*1000.0/System.Diagnostics.Stopwatch.Frequency;
            if(ms>8) DevLog.Write($"UI page {page} built in {ms:F0} ms");
        }
        /// <summary>After a space is chosen, before anything of it loads: Go scan, or Cancel (saved alignment, if any).</summary>
        void ScanConfirmPage()
        {
            // Asked before the twin loads (AppBootstrap): the answer starts loading, then Go scan begins the scan.
            panel.Header(L.Get("page.align.label"),L.Get("page.scanConfirm.heading"),app.Space?.name??"");
            panel.Text(L.Get("text.scanConfirm"),24,104,432,104,18);
            panel.Button(L.Get("button.cancel"),24,248,208,()=>{ if(app.AskingScan) app.AnswerScan(false); else Show("setup"); });
            panel.Button(L.Get("button.goScan"),248,248,208,()=>{
                if(app.AskingScan) { app.AnswerScan(true); return; }
                if(!app.AutoAlign) { Show("setup"); return; }
                app.AutoAlign.BeginAutomatic(); Show("auto"); Notify(L.Get("toast.autoAlignAtStart")); },true);
        }
        void SetupPage()
        {
            panel.Header(L.Get("page.setup.label"),L.Get("page.setup.heading"),"v"+Application.version);
            panel.Text(app.DisplayStatus+(app.Ready ? "\n"+L.Get(app.Anchors.Status) : ""),24,104,432,56);
            if (!app.Ready)
            { if (!app.Starting) panel.Button(L.Get("button.retrySetup"),24,184,432,() => Run(app.InitializeAsync)); return; }
            panel.Button(L.Format("button.space0",app.Space.name),24,168,208,() => Show("space"));
            panel.Button(L.Get("button.preferences"),248,168,208,() => Show("preferences"));
            // Four buttons sized to their longest translation (tools/check_text_fit.py).
            panel.Button(L.Get("button.guide"),24,248,100,() => Show("guide"));
            panel.Button(L.Get("button.diagnostics"),124,248,120,() => Show("diagnostics"));
            // Back to the rater UI with a press and a confirmation (the 2 s hold on the gear still opens the operator page).
            panel.Button(L.Get("uiSwitch.raterShort"),244,248,108,() => AskUiSwitch("setup"));
            panel.Button(L.Get("button.close"),352,248,104,() => { panel.gameObject.SetActive(false); if(spatialStrip) spatialStrip.Select(-1); });
        }
        void ViewPage()
        {
            panel.Header(L.Get("page.mode.label"),L.Get("page.mode.heading"),app.Style.Mode==ViewMode.Twin?L.Get("meta.virtualInspection"):"");
            var labels=new[]{L.Get("button.reality"),L.Get("button.twin"),L.Get("button.overlay")};
            for(int i=0;i<3;i++)
            { var mode=(ViewMode)i; panel.Button(labels[i],24+i*144,104,144,()=>{ app.Style.SetMode(mode); Render(); },app.Style.Mode==mode); }
            panel.Button(app.Style.Technical?L.Get("button.technical"):L.Get("button.colour"),24,168,208,()=>{ app.Style.SetTechnical(!app.Style.Technical); Render(); },app.Style.Technical);
            var lens=panel.Button(app.Style.Lens?L.Get("button.lensOn"):L.Get("button.lensOff"),248,168,208,()=>{ app.Style.SetLens(!app.Style.Lens); Render(); },app.Style.Lens);
            lens.interactable=app.Style.Mode==ViewMode.Overlay;
            panel.Button(L.Get("button.opacityLens"),24,248,264,()=>Show("display"));
            panel.Button(app.Style.Mode==ViewMode.Twin?L.Get("button.roam"):L.Get("button.setup"),304,248,152,()=>Show(app.Style.Mode==ViewMode.Twin?"roam":"setup"));
        }
        void DisplayPage()
        {
            panel.Header(L.Get("page.mode.label"),L.Get("page.display.heading"),L.Format("meta.l0D1",app.Style.LensActive?"+":"−",app.Changes.Visible?"+":"−"));
            panel.Text(L.Get("text.twinOpacity"),24,104,432,24,19); panel.Slider(app.Style.Blend,app.Style.SetBlend,128);
            panel.Text(L.Get("text.lensRadius"),24,184,432,24,19); panel.Slider(app.Style.LensRadius,app.Style.SetLensRadius,208,.5f,5," m");
            panel.Button(L.Get("button.back"),24,264,432,()=>Show("mode"));
        }
        void PreferencesPage()
        {
            panel.Header(L.Get("page.setup.label"),L.Get("button.preferences"),L.Get("meta.dominantHand"));
            panel.Button(L.Get("button.leftHand"),24,104,208,()=>{ InteractionPreferences.LeftHand=true; Render(); },InteractionPreferences.LeftHand);
            panel.Button(L.Get("button.rightHand"),248,104,208,()=>{ InteractionPreferences.LeftHand=false; Render(); },!InteractionPreferences.LeftHand);
            panel.Button(L.Get("button.language"),24,168,208,()=>{ languageReturn="preferences"; Show("language"); });
            panel.Button(L.Get("button.menuPosition"),248,168,208,()=>Show("dock"));
            panel.Text(L.Get("text.eitherHandCanSummonAndOperate"),24,224,432,20,DesignTokens.Label);
            panel.Button(L.Get("button.sound"),24,248,144,()=>Show("sound"));
            panel.Button(L.Get("button.input"),168,248,144,()=>Show("input"));
            panel.Button(L.Get("button.back"),312,248,144,()=>Show("setup"));
        }
        void InputPage()
        {
            panel.Header(L.Get("page.setup.label"),L.Get("button.input"));
            var mode=InteractionPreferences.Press;
            void Choose(InteractionPreferences.PressMode choice) { InteractionPreferences.Press=choice; app.Input.RefreshPressMode(); Render(); }
            panel.Button(L.Get("button.pinch"),24,104,144,()=>Choose(InteractionPreferences.PressMode.Pinch),mode==InteractionPreferences.PressMode.Pinch);
            panel.Button(L.Get("button.tap"),168,104,144,()=>Choose(InteractionPreferences.PressMode.Tap),mode==InteractionPreferences.PressMode.Tap);
            panel.Button(L.Get("button.both"),312,104,144,()=>Choose(InteractionPreferences.PressMode.Both),mode==InteractionPreferences.PressMode.Both);
            panel.Text(L.Get(mode==InteractionPreferences.PressMode.Tap?"text.inputTap":mode==InteractionPreferences.PressMode.Pinch?"text.inputPinch":"text.inputBoth"),24,168,432,56,16);
            panel.Button(L.Get("button.back"),24,248,432,()=>Show("preferences"));
        }
        void DockPage()
        {
            panel.Header(L.Get("page.setup.label"),L.Get("button.menuPosition"));
            void Row(string label,float y,float value,System.Action<float> changed,float min,float max,string suffix)
            // 96 px readout fits "−30 cm" at body size.
            { panel.Text(label,24,y+8,104,24,16); panel.Slider(value,changed,y,min,max,suffix,128,224,"F0"); }
            // Sliders work in cm and degrees; the dock holds still while a slider is held and glides to the new place on release.
            void Moved() { if(spatialStrip) spatialStrip.PlacementChanged(); }
            Row(L.Get("text.dockDistance"),104,InteractionPreferences.DockDistance*100,v=>{ InteractionPreferences.DockDistance=v/100; Moved(); },InteractionPreferences.MinDockDistance*100,InteractionPreferences.MaxDockDistance*100," cm");
            Row(L.Get("text.dockSideways"),144,InteractionPreferences.DockYaw,v=>{ InteractionPreferences.DockYaw=v; Moved(); },-45,45,"°");
            Row(L.Get("text.dockHeight"),184,InteractionPreferences.DockHeight*100,v=>{ InteractionPreferences.DockHeight=v/100; Moved(); },-30,20," cm");
            panel.Text(L.Get("text.dockAutoHide"),24,224,432,20,DesignTokens.Label);
            panel.Button(L.Get(InteractionPreferences.PalmSummon?"button.palmOn":"button.palmOff"),24,248,144,()=>{ InteractionPreferences.PalmSummon=!InteractionPreferences.PalmSummon; if(spatialStrip) spatialStrip.RefreshPin(); Render(); },InteractionPreferences.PalmSummon);
            panel.Button(L.Get("button.reset"),168,248,144,()=>{ InteractionPreferences.ResetDock(); if(spatialStrip) { spatialStrip.RefreshPin(); spatialStrip.PlacementChanged(); } Render(); });
            panel.Button(L.Get("button.back"),312,248,144,()=>Show("preferences"));
        }
        void SoundPage()
        {
            panel.Header(L.Get("page.setup.label"),L.Get("button.feedbackSound"),L.Get("meta.visualFeedbackAlwaysOn"));
            panel.Button(InteractionPreferences.Sound?L.Get("button.soundOn"):L.Get("button.soundMuted"),24,104,432,()=>{ InteractionPreferences.Sound=!InteractionPreferences.Sound; Render(); },InteractionPreferences.Sound);
            panel.Text(L.Get("text.volume"),24,168,432,24,19); panel.Slider(InteractionPreferences.Volume,v=>InteractionPreferences.Volume=v);
            panel.Button(L.Get("button.back"),24,248,432,()=>Show("preferences"));
        }
        void RoamPage()
        {
            if(app.Style.Mode!=ViewMode.Twin) { Show("mode"); return; }
            panel.Header(L.Get("page.mode.label"),L.Get("button.roam"),L.Get("meta.holdToMove05MS"));
            void Move(string label,float x,float y,Vector2 direction)
            { panel.Button(label,x,y,144,()=>app.Roam.Step(direction)); } // one click = one step, like the 30° turns
            Move(L.Get("button.left"),24,104,Vector2.left); Move(L.Get("button.forward"),168,104,Vector2.up); Move(L.Get("button.right"),312,104,Vector2.right);
            panel.Button(L.Get("button.turnMinus30"),24,168,144,()=>app.Roam.Turn(-30)); Move(L.Get("button.backwards"),168,168,Vector2.down);
            panel.Button(L.Get("button.turnPlus30"),312,168,144,()=>app.Roam.Turn(30));
            panel.Button(L.Get("button.returnToRoom"),24,248,264,()=>app.Roam.Return()); panel.Button(L.Get("button.back"),304,248,152,()=>Show("mode"));
        }
        void AlignPage()
        {
            panel.Header(L.Get("page.align.label"),L.Get("button.manualAlignment"),L.Format("text.datum0F2M",app.Style.DatumZ));
            var auto=panel.Button(L.Get("button.autoAlign"),24,104,208,() => { app.AutoAlign.Begin(); Show("auto"); },true);
            auto.interactable=app.SceneSource!=null;
            var marker=panel.Button(L.Get("button.useMarker"),248,104,208,() => { app.Markers.Begin(); Show("marker"); });
            marker.interactable=app.Markers.HasMarkers;
            panel.Button(L.Get("button.fineAdjustment"),24,168,208,() => Show("nudge"));
            panel.Button(L.Get("button.heightFloor"),248,168,208,() => Show("height"));
            panel.Text(L.Get("text.dragTwinHint"),24,224,432,20,DesignTokens.Label);
            panel.Button(L.Get("button.forgetAlignment"),24,248,208,() => Show("forget"));
            panel.Button(L.Get("button.saveAlignment"),248,248,208,() => Run(app.Anchors.SaveAsync,() => { Show("setup"); Notify(L.Get(app.Anchors.Status)); }));
        }
        void ForgetPage()
        {
            panel.Header(L.Get("page.align.label"),L.Get("button.forgetAlignment"),app.Space.name);
            panel.Text(L.Get("text.forgetBody"),24,104,432,104,18);
            panel.Button(L.Get("button.cancel"),24,248,208,() => Show("align"));
            panel.Button(L.Get("button.forget"),248,248,208,() => Run(app.AutoAlign.ForgetAsync,() => { Show("align"); Notify(L.Get("toast.alignmentForgotten")); }),true);
        }
        void AutoAlignPage()
        {
            var auto=app.AutoAlign;
            panel.Header(L.Get("page.align.label"),L.Get("button.autoAlign"),app.Space.name);
            liveText=panel.Text(AutoAlignReadout,24,104,432,66,16);
            string tip=auto.NoMesh?L.Get("text.autoAlign.noMesh"):auto.State==AutoAlignState.Scanning?L.Get(auto.HasTrial&&auto.Trial.Slides?"text.autoAlign.slides":"text.autoAlign.tip"):auto.State==AutoAlignState.Review?L.Format("text.autoAlign.reviewTip",auto.Moved,auto.Turned):null;
            if(tip!=null) panel.Text(tip,24,176,432,56,16);
            switch(auto.State)
            {
                case AutoAlignState.Scanning:
                    panel.Button(L.Get("button.cancel"),24,248,144,() => Show(AlignBack));
                    panel.Button(L.Get("button.resetScan"),168,248,144,() => { auto.ResetScan(); Notify(L.Get("toast.scanReset")); });
                    var match=panel.Button(L.Get("button.alignNow"),312,248,144,auto.Match,true); match.interactable=auto.CanMatch;
                    break;
                case AutoAlignState.Review:
                    panel.Button(L.Get("button.rescan"),24,248,144,() => auto.Begin(false));
                    panel.Button(L.Get("button.cancel"),168,248,144,() => Show(AlignBack));
                    panel.Button(L.Get("button.confirm"),312,248,144,() => Run(auto.ConfirmAsync,() => { Show(AlignDone); Notify(L.Get(app.Anchors.Status)); }),true);
                    break;
                case AutoAlignState.Failed:
                    panel.Button(L.Get("button.back"),24,248,208,() => Show(AlignBack));
                    panel.Button(L.Get("button.rescan"),248,248,208,() => auto.Begin(false),true);
                    break;
                default:
                    panel.Button(L.Get("button.cancel"),24,248,432,() => Show(AlignBack));
                    break;
            }
        }
        string AutoAlignReadout
        {
            get
            {
                var auto=app.AutoAlign; var r=auto.Result;
                switch(auto.State)
                {
                    case AutoAlignState.Scanning: return L.Format("text.autoAlign.coverage",auto.Walls,AutoAlignment.WallsNeeded,auto.Floor,AutoAlignment.FloorNeeded)+"\n"+(auto.HasTrial?L.Format("text.autoAlign.result",auto.Trial.Inliers*100,auto.Trial.Rms*100):L.Format("text.autoAlign.cross",auto.Cross,AutoAlignment.CrossNeeded))+"\n"+L.Format("text.autoAlign.ceiling",auto.Ceiling);
                    case AutoAlignState.Matching: return L.Get("text.autoAlign.matching");
                    case AutoAlignState.Review: return L.Format("text.autoAlign.result",r.Inliers*100,r.Rms*100)+"\n"+L.Get(r.Slides?"text.autoAlign.slides":r.Reliable?"text.autoAlign.reliable":"text.autoAlign.uncertain");
                    case AutoAlignState.Failed: return L.Get(auto.Failure);
                    default: return "";
                }
            }
        }
        void NudgePage()
        {
            panel.Header(L.Get("page.align.label"),L.Get("button.fineAdjustment"),L.Get(coarse ? "meta.step.coarse" : "meta.step.fine"));
            float d = coarse ? .05f : .01f, yaw = coarse ? 2 : .5f;
            panel.Button(L.Get("button.xMinus"),24,104,144,() => app.Manual.Nudge(-d,0,0,0));
            panel.Button(L.Get("button.zMinus"),168,104,144,() => app.Manual.Nudge(0,-d,0,0));
            panel.Button(L.Get("button.yawMinus"),312,104,144,() => app.Manual.Nudge(0,0,0,-yaw));
            panel.Button(L.Get("button.xPlus"),24,168,144,() => app.Manual.Nudge(d,0,0,0));
            panel.Button(L.Get("button.zPlus"),168,168,144,() => app.Manual.Nudge(0,d,0,0));
            panel.Button(L.Get("button.yawPlus"),312,168,144,() => app.Manual.Nudge(0,0,0,yaw));
            panel.Button(coarse ? L.Get("button.stepCoarse") : L.Get("button.stepFine"),24,248,264,() => { coarse=!coarse; Render(); });
            panel.Button(L.Get("button.back"),304,248,152,() => Show("align"));
        }
        void HeightPage()
        {
            panel.Header(L.Get("page.align.label"),L.Get("page.height.heading"));
            panel.Button(app.Manual.HeightUnlocked ? L.Get("button.unlockedHeightUnlocked") : L.Get("button.lockedHeightLocked"),24,104,432,() => { app.Manual.HeightUnlocked=!app.Manual.HeightUnlocked; Render(); });
            panel.Button(L.Get("button.down1Cm"),24,168,208,() => { app.Manual.Nudge(0,0,-.01f,0); if(!app.Manual.HeightUnlocked) Notify(L.Get("toast.unlockHeightFirst")); });
            panel.Button(L.Get("button.up1Cm"),248,168,208,() => { app.Manual.Nudge(0,0,.01f,0); if(!app.Manual.HeightUnlocked) Notify(L.Get("toast.unlockHeightFirst")); });
            panel.Button(L.Get("button.snapToFloor"),24,248,264,() => Notify(app.Manual.SnapFloor(app.Viewer) ? L.Get("text.floorAligned") : L.Get("text.noTrackedFloorAvailable")));
            panel.Button(L.Get("button.back"),304,248,152,() => Show("align"));
        }
        void MarkerPage()
        {
            panel.Header(L.Get("page.align.label"),L.Get("page.marker.heading"));
            liveText=panel.Text(app.Markers.DisplayStatus,24,104,432,56);
            panel.Text(L.Get("text.keepThe150MmMarkerVisibleCheckTheTwinBeforeConfirming"),24,168,432,56);
            panel.Button(L.Get("button.cancel"),24,248,208,() => Show("align"));
            var confirm=panel.Button(L.Get("button.confirm"),248,248,208,() => Run(app.Markers.ConfirmAsync,() => { Show("setup"); Notify(L.Get(app.Anchors.Status)); }),true);
            confirm.interactable=app.Markers.AwaitingConfirmation;
        }
        void AnnotatePage()
        {
            panel.Header(L.Get("page.annotate.label"),L.Get("page.annotate.heading"));
            // One entry: a pinch selects the object there, or marks the point when there is none (Mark a surface, Nov 30).
            // Reality mode selects in the scanned room; Twin and Overlay select on the twin, which Overlay keeps in view
            // together with the room.
            panel.Button(L.Get("button.selectObject"),24,104,432,()=>{Show("select");app.Selector.Begin();},true);
            panel.Button(L.Get(app.Compare.Enabled?"button.autoCompareOn":"button.autoCompareOff"),24,168,432,()=>Show("compare"),app.Compare.Enabled);
            panel.Text(L.Get("text.compareHint"),24,224,432,20,DesignTokens.Label);
            panel.Button(L.Get("button.list"),24,248,144,()=>Show("list"));
            var clear=panel.Button(L.Get("button.clearAnnotations"),168,248,144,()=>Show("clearConfirm"));clear.interactable=app.Annotations.Items.Count>0;
            panel.Button(L.Get("button.close"),312,248,144,()=>{panel.gameObject.SetActive(false);if(spatialStrip)spatialStrip.Select(-1);});
        }
        /// <summary>Auto compare: colour what has been scanned (Reality), and record the scan for replay in the Editor.</summary>
        void ComparePage()
        {
            var c=app.Compare;
            panel.Header(L.Get("page.annotate.label"),L.Get("page.compare.heading"));
            liveText=panel.Text(CompareReadout,24,100,432,64,15);liveText.overflowMode=TextOverflowModes.Truncate;
            panel.Button(L.Get(c.Enabled?"button.compareOn":"button.compareOff"),24,168,208,()=>{
                c.Enabled=!c.Enabled;
                // The colours show on the scene mesh in Reality only.
                if(c.Enabled&&app.Style.Mode!=ViewMode.Passthrough){app.Style.SetMode(ViewMode.Passthrough);Notify(L.Get("toast.compareReality"));}
                Render();},c.Enabled);
            panel.Button(L.Get(c.Recording?"button.recordOn":"button.recordOff"),248,168,208,()=>{
                if(c.Recording){var name=c.StopRecording();if(name!=null)Notify(L.Format("toast.recordingSaved0",name));}else c.StartRecording();
                Render();},c.Recording);
            panel.Button(L.Get("button.clearScan"),24,248,144,()=>{c.ClearScan();Notify(L.Get("toast.scanCleared"));Render();});
            int dismissedCount=app.Changes.DismissedCount;
            var restore=panel.Button(L.Format("button.restoreDismissed0",dismissedCount),168,248,144,()=>{app.Changes.RestoreDismissed();Notify(L.Format("toast.dismissedRestored0",dismissedCount));Render();});
            restore.interactable=dismissedCount>0;
            panel.Button(L.Get("button.back"),312,248,144,()=>Show("annotate"));
        }
        string CompareReadout
        {
            get
            {
                var c=app.Compare; if(!c) return "";
                string text;
                if(!c.Enabled) text=L.Get("text.compareOff");
                else if(c.PausedReason!=null) text=L.Get(c.PausedReason);
                else if(app.SceneSource==null||app.SceneSource.Chunks.Count==0) text=L.Get("text.compareNoMesh");
                else if(!c.TwinReady) text=L.Get("text.compareLoading");
                else
                {
                    var s=c.Coverage.Summarize();text=L.Format("text.compareStatus012",s.ScannedM2,s.PartialM2,s.Ratio*100);
                    if(app.Changes.AlignmentSuspect)text+="\n"+L.Get("text.compareAlignSuspect");
                    else {int added=0,missing=0,moved=0;foreach(var x in app.Changes.Candidates){if(x.hint)continue;if(x.kind==CandidateKind.New)added++;else if(x.kind==CandidateKind.Missing)missing++;else moved++;}text+="\n"+L.Format("text.compareChanges0123",added,missing,moved,app.Changes.HintCount);}
                    // Nothing is claimed where the scan did not reach: say how much next to it is still open.
                    if(s.UncheckedM2>=1)text+="\n"+L.Format("text.compareUnchecked0",s.UncheckedM2);
                    if(s.NoTwin>0)text+="\n"+L.Format("text.compareNoTwin0",s.NoTwin);
                }
                if(c.Recording){var t=System.TimeSpan.FromSeconds(c.RecordingSeconds);text+="\n"+L.Format("text.recording01",c.RecordingBytes/1048576f,$"{(int)t.TotalMinutes}:{t.Seconds:00}");}
                return text;
            }
        }
        /// <summary>Clear all annotations of this space (for testing), after a confirmation.</summary>
        void ClearConfirmPage()
        {
            panel.Header(L.Get("page.annotate.label"),L.Get("button.clearAnnotations"));
            panel.Text(L.Format("text.clearConfirm0",app.Annotations.Items.Count),24,104,432,80);
            panel.Button(L.Get("button.cancel"),24,248,208,()=>Show("annotate"));
            panel.Button(L.Get("button.deleteAll"),248,248,208,()=>{int n=app.Annotations.Items.Count;app.Annotations.Clear();DevLog.Write("Annotations cleared: "+n);Notify(L.Get("toast.annotationsCleared"));Show("annotate");},true);
        }
        /// <summary>Select object: waiting for a tap or loop, finding the object, then the action for the highlighted object.</summary>
        void SelectPage()
        {
            var selector=app.Selector;
            if(selector.Current==ObjectSelector.State.Review&&selector.RealityMode&&!selector.PointOnly&&!selector.Confirmed)
            {
                // Reality mode: walking to another side is optional (objects often stand against a wall); Confirm when enough.
                panel.Header(L.Get("page.annotate.label"),L.Get("page.select.found"),selector.LastSummary);
                // SAM outline: no box; the fallback without SAM models keeps the adjustable box.
                bool boxed=selector.LimitBox!=null;
                panel.Text(L.Format(boxed?"text.realityViews0":"text.realityViewsSam0",selector.Views),24,104,432,56,16);
                if(boxed)
                {
                    panel.Text(L.Get("text.realityBox"),24,150,432,32,DesignTokens.Label);
                    panel.Button(L.Get("button.boxSmaller"),24,184,208,()=>selector.ScaleBox(1/1.2f));
                    panel.Button(L.Get("button.boxLarger"),248,184,208,()=>selector.ScaleBox(1.2f));
                }
                panel.Button(L.Get("button.redraw"),24,248,144,selector.Begin);
                panel.Button(L.Get("button.cancel"),168,248,144,()=>Show("annotate"));
                panel.Button(L.Get("button.confirm"),312,248,144,selector.Confirm,true);
                return;
            }
            if(selector.Current==ObjectSelector.State.Review)
            {
                panel.Header(L.Get("page.annotate.label"),L.Get(selector.PointOnly?"page.select.point":"page.select.found"),selector.LastSummary);
                void TypeButton(AnnotationType type,float x,float y)
                {
                    var button=panel.Button(AnnotationTypes.Prefix(type),x,y,144,()=>selector.Commit(type),type==AnnotationType.Remove);
                    var text=button.GetComponentInChildren<TMP_Text>(); text.fontSize=16;text.fontSizeMin=12;text.fontSizeMax=16; text.rectTransform.anchoredPosition=new Vector2(36,-8); text.rectTransform.sizeDelta=new Vector2(102,32);
                    // Three type buttons per row: a 24 px glyph leaves 102 px, enough for "[X] ENTFERNEN" at 12 px.
                    var glyph=PanelBase.Rectangle("Type glyph",button.transform,8,12,24,24).gameObject.AddComponent<AnnotationGlyph>(); glyph.Kind=type; glyph.raycastTarget=false;
                }
                TypeButton(AnnotationType.Remove,24,104); TypeButton(AnnotationType.Keep,168,104); TypeButton(AnnotationType.Note,312,104);
                TypeButton(AnnotationType.Missing,24,168); TypeButton(AnnotationType.New,168,168); TypeButton(AnnotationType.Changed,312,168);
                if(selector.CanRecognizeLive)
                {
                    // Not among the twin's offline objects: mark the point, or detect live (MobileSAM, about 1.5 s).
                    panel.Text(L.Get("text.selectLiveHint"),24,224,432,20,DesignTokens.Label);
                    panel.Button(L.Get("button.redraw"),24,248,144,selector.Begin);
                    panel.Button(L.Get("button.cancel"),168,248,144,()=>Show("annotate"));
                    panel.Button(L.Get("button.recognizeLive"),312,248,144,selector.RecognizeLive,true);
                    return;
                }
                panel.Text(L.Get("text.selectChoose"),24,224,432,20,DesignTokens.Label);
                panel.Button(L.Get("button.redraw"),24,248,208,selector.Begin);
                panel.Button(L.Get("button.cancel"),248,248,208,()=>Show("annotate"));
                return;
            }
            bool busyNow=selector.Current==ObjectSelector.State.Processing;
            panel.Header(L.Get("page.annotate.label"),L.Get("button.selectObject"));
            panel.Text(L.Get(busyNow?"text.selectBusy":"text.selectHint"),24,104,432,80);
            bool depthMode=app.Style.Mode==ViewMode.Passthrough&&app.SceneSource!=null;
            if(!busyNow&&depthMode) panel.Text(L.Get("text.realityDepthOnly"),24,192,432,40,DesignTokens.Label);
            else if(!busyNow&&!selector.SamAvailable) panel.Text(L.Get("text.selectNoSam"),24,192,432,40,DesignTokens.Label);
            panel.Button(L.Get("button.cancel"),24,248,432,()=>Show("annotate"));
        }
        void PickerPage()
        {
            var item=app.Annotations.Selected;
            var candidate=app.Changes.Selected;
            panel.Header(L.Get("page.annotate.label"),candidate!=null?L.Get("page.annotate.candidate"):item==null ? L.Get("page.annotate.chooseSurface") : L.Format("text.annotation0D2",item.index),candidate==null?"":L.Format("text.0F1M1F1M",candidate.area_m2,Vector3.Distance(app.Viewer.transform.position,candidate.CentroidWorld(app.Root))));
            for(int i=0;i<4;i++)
            { var type=(AnnotationType)i; var button=panel.Button(AnnotationTypes.Prefix(type),24+(i%2)*224,104+(i/2)*64,208,() => { if(app.Changes.Selected!=null){app.Changes.PendingType=type;Render();}else app.Annotations.Retype(type); },candidate!=null?app.Changes.PendingType==type:item?.type==type.ToString().ToLowerInvariant());
                var text=button.GetComponentInChildren<TMP_Text>(); text.fontSize=16;text.fontSizeMin=16;text.fontSizeMax=16; text.rectTransform.anchoredPosition=new Vector2(48,-8); text.rectTransform.sizeDelta=new Vector2(150,32);
                var glyph=PanelBase.Rectangle("Type glyph",button.transform,10,10,28,28).gameObject.AddComponent<AnnotationGlyph>(); glyph.Kind=type; glyph.raycastTarget=false; }
            if(candidate!=null)
            {
                panel.Button(L.Get("button.dismiss"),24,248,208,()=>{app.Changes.Dismiss();Show("list");});
                panel.Button(L.Get("button.confirm"),248,248,208,()=>{app.Changes.Confirm();Show("list");},true);return;
            }
            // Pick object (a visible surface patch from one SAM point) was replaced by 03 Annotate → Select object.
            panel.Button(L.Get("button.list"),24,248,208,() => Show("list"));
            panel.Button(L.Get("button.done"),248,248,208,() => { app.Placer.Active=false; Show("setup"); },true);
        }
        void ListPage()
        {
            int candidateCount=app.Changes.Candidates.Count;
            // Only the annotations of this view mode (Reality, Twin; Overlay lists both), as on screen.
            var items=new List<Annotation>();foreach(var a in app.Annotations.Items)if(a.VisibleIn(app.Style.Mode))items.Add(a);
            panel.Header(L.Get("page.list.label"),L.Get("page.list.heading"),L.Format("meta.0D2Items1D2Cand",items.Count,candidateCount));
            var rows=panel.Scroll((items.Count+candidateCount)*56);
            if(items.Count+candidateCount==0) panel.Text(L.Get("text.selectAnnotateToMarkASurface"),0,0,432,56,parent:rows);
            int n=0;
            foreach(var item in items)
            {
                var captured=item;
                float distance=Vector3.Distance(app.Viewer.transform.position,app.Root.TwinToWorld(TwinRoot.Vector(item.position_twin)));
                panel.Row(L.Format("list.annotationRow",item.index,AnnotationTypes.Prefix(item.Kind),distance,L.Get(item.Kind.ToString())),n*56,() => { app.Annotations.Select(captured.id); LookAt(captured); },app.Annotations.Selected==item,rows);
                var row=rows.GetChild(rows.childCount-1); var text=row.GetComponentInChildren<TMP_Text>(); text.fontSize=16;text.enableAutoSizing=true;text.fontSizeMin=16;text.fontSizeMax=16; text.rectTransform.anchoredPosition=new Vector2(48,-7); text.rectTransform.sizeDelta=new Vector2(372,44);
                var glyph=PanelBase.Rectangle("Type glyph",row,10,14,28,28).gameObject.AddComponent<AnnotationGlyph>(); glyph.Kind=item.Kind; glyph.raycastTarget=false; n++;
            }
            foreach(var candidate in app.Changes.Candidates)
            {
                var captured=candidate;float distance=Vector3.Distance(app.Viewer.transform.position,candidate.CentroidWorld(app.Root));
                panel.Row(L.Format(candidate.hint?"text.01F1MHint2F1M":"text.01F1MCandidate2F1M",AnnotationTypes.Prefix(candidate.Type),distance,candidate.area_m2),n++*56,()=>{app.Changes.Select(captured);LookAt(captured.CentroidWorld(app.Root),L.Get("page.annotate.candidate"));Show("picker");},app.Changes.Selected==candidate,rows);
                var text=rows.GetChild(rows.childCount-1).GetComponentInChildren<TMP_Text>();text.fontSize=16;text.enableAutoSizing=true;text.fontSizeMin=16;text.fontSizeMax=16;text.rectTransform.anchoredPosition=new Vector2(12,-7);text.rectTransform.sizeDelta=new Vector2(408,44);
            }
            if(app.Annotations.Selected!=null)
            {
                int index=0; for(int i=0;i<items.Count;i++) if(items[i]==app.Annotations.Selected) index=i;
                rows.anchoredPosition=new Vector2(0,Mathf.Clamp((index-1)*56,0,Mathf.Max(0,items.Count*56-112)));
            }
            panel.Button(L.Get("button.retype"),24,248,144,() => { if(app.Annotations.Selected!=null) Show("picker"); else Notify(L.Get("toast.selectAnAnnotation")); });
            panel.Button(L.Get("button.delete"),168,248,144,() => { if(app.Annotations.Selected!=null) { app.Annotations.DeleteSelected(); Notify(L.Get("toast.annotationDeleted")); } });
            panel.Button(L.Get("button.export"),312,248,144,() => Run(async()=>{await AnnotationExporter.ExportAsync(app.Annotations);Notify(L.Format("toast.jsonCsvAnd0D2PatchesSavedInExports",AnnotationExporter.LastPatchCount));}),true);
        }
        void LookAt(Annotation item)
            => LookAt(app.Root.TwinToWorld(TwinRoot.Vector(item.position_twin)),L.Format("text.annotation0D2",item.index));
        void LookAt(Vector3 point,string name)
        {
            var local=app.Viewer.transform.InverseTransformPoint(point);
            string direction=local.z<0 ? L.Get("text.behindYou") : Mathf.Abs(local.x)>.5f ? (local.x<0 ? L.Get("text.left") : L.Get("text.right")) : L.Get("text.ahead");
            Notify(direction+" · "+name);
        }
        void DiagnosticsPage()
        {
            panel.Header(L.Get("page.diagnostics.label"),L.Get("page.diagnostics.heading"),Application.isEditor ? L.Get("meta.editor") : L.Get("meta.device"));
            liveText=panel.Text(DiagnosticsReadout,24,104,432,84,16);liveText.overflowMode=TextOverflowModes.Truncate;
            panel.Button(L.Get("button.sceneProbe"),24,192,144,()=>app.Probes.SceneProbe(),true);
            panel.Button(L.Get("button.depthProbe"),168,192,144,()=>app.Probes.DepthProbe());
            panel.Button(L.Get("button.cameraProbe"),312,192,144,()=>app.Probes.CameraProbe());
            panel.Button(L.Get("button.performance"),24,248,144,() => Show("performance"));
            panel.Button(L.Get(app.Calibration&&app.Calibration.Running?"button.calibrateStop":"button.calibrateCamera"),168,248,144,()=>{app.Calibration.Toggle();Render();},app.Calibration&&app.Calibration.Running);
            panel.Button(L.Get("button.back"),312,248,144,() => Show("setup"));
        }
        /// <summary>Runtime performance switches (see RuntimeTuning); every change is logged and the 10 s metrics line names the active set.</summary>
        void PerformancePage()
        {
            panel.Header(L.Get("page.diagnostics.label"),L.Get("button.performance"),Application.isEditor ? L.Get("meta.editor") : L.Get("meta.device"));
            liveText=panel.Text(DiagnosticsReadout,24,104,432,40,16);liveText.overflowMode=TextOverflowModes.Truncate;
            void Cycle(string key,int count){RuntimeTuning.Cycle(key,count);Render();}
            int budget=RuntimeTuning.MaxTriangles(app.Config);
            panel.Button(L.Format("button.budget0",(budget/1000)+"k"),24,160,144,()=>Cycle(RuntimeTuning.Budget,RuntimeTuning.Budgets.Length));
            panel.Button(L.Format("button.detail0",(RuntimeTuning.DistanceScale*100).ToString("F0",System.Globalization.CultureInfo.InvariantCulture)+"%"),168,160,144,()=>Cycle(RuntimeTuning.Distance,RuntimeTuning.DistanceScales.Length));
            panel.Button(L.Format("button.antialias0",RuntimeTuning.Samples),312,160,144,()=>Cycle(RuntimeTuning.Msaa,RuntimeTuning.MsaaSamples.Length));
            panel.Button(L.Format("button.refresh0",RuntimeTuning.RefreshRate.ToString("F0",System.Globalization.CultureInfo.InvariantCulture)),24,248,144,()=>Cycle(RuntimeTuning.Refresh,RuntimeTuning.RefreshRates.Length));
            panel.Button(L.Get("button.reset"),168,248,144,()=>{RuntimeTuning.Reset();Render();});
            panel.Button(L.Get("button.back"),312,248,144,() => Show(DemoActive?"operatorSetup":"diagnostics"));
        }
        string DiagnosticsReadout=>app.Performance.Readout+(string.IsNullOrEmpty(app.Probes.Status)?"":"\n"+app.Probes.Status)+(app.Calibration==null||string.IsNullOrEmpty(app.Calibration.Status)?"":"\n"+app.Calibration.Status);
        void LanguagePage()
        {
            panel.Header(L.Get("page.setup.label"),L.Get("button.language"));
            var codes=L.Codes;
            for(int i=0;i<codes.Length;i++){string code=codes[i];panel.Button(L.Get("language."+code),24+i%3*144,104+i/3*64,144,()=>L.Language=code,L.Language==code);}
            panel.Button(L.Get("button.back"),24,248,432,()=>Show(languageReturn));
        }
        /// <summary>Page of a space list (<see cref="SpaceGrid"/>); -1 opens the page of the marked space.</summary>
        int spacePage = -1;

        /// <summary>
        /// The space lists (start-up and operator) as large buttons in a 2 × 2 grid, never a scroll view: on a hand ray a pinch
        /// that drifts a few pixels turns into a scroll drag and the row's click never fires (v1.15 on the headset). Up to four
        /// spaces fill the grid; more show three at a time and the fourth button turns the page. Spaces without data are grey.
        /// </summary>
        void SpaceGrid(List<TwinSpace> spaces, Func<TwinSpace, bool> usable, TwinSpace marked, Action<TwinSpace> pick)
        {
            int perPage = spaces.Count <= 4 ? 4 : 3, pages = (spaces.Count + perPage - 1) / perPage;
            if (spacePage < 0) spacePage = Mathf.Max(0, spaces.IndexOf(marked)) / perPage;
            spacePage = Mathf.Clamp(spacePage, 0, pages - 1);
            for (int k = 0; k < perPage; k++)
            {
                int i = spacePage * perPage + k; if (i >= spaces.Count) break;
                var space = spaces[i];
                var button = panel.Button(space.name, 24 + k % 2 * 224, 104 + k / 2 * 64, 208, () => pick(space), space == marked);
                button.interactable = usable(space);
            }
            if (pages > 1) panel.Button(L.Format("button.moreSpaces01", spacePage + 1, pages), 248, 168, 208, () => { spacePage = (spacePage + 1) % pages; Render(); });
        }

        void SpacePage()
        {
            // At start-up this answers the space question; once loaded it switches spaces after confirmation.
            bool switching=app.Ready;
            var spaces=app.Spaces.spaces; bool usable(TwinSpace s)=>TwinPaths.Available(app.Config,s);
            var marked=switching?app.Space:app.Spaces.Default(app.Config.DefaultSpace,usable);
            var available=spaces.FindAll(usable);
            void Pick(TwinSpace space){ if(!switching) app.ChooseSpace(space.id); else if(space==app.Space) Show("setup"); else { pendingSpace=space.id; Show("spaceConfirm"); } }
            panel.Header(L.Get("page.space.label"),L.Get("page.space.heading"),L.Format("meta.0D2Of1D2Ready",available.Count,spaces.Count));
            // Greyed spaces have no packaged data and nothing transferred to this headset yet.
            string hint=available.Count<spaces.Count?L.Get("text.greyNoDataOnHeadset"):"";
            if(!switching) hint=L.Get("text.skipNoTwin")+(hint==""?"":" · "+hint);
            SpaceGrid(spaces,usable,marked,Pick);
            if(hint!="") panel.Text(hint,24,224,432,20,DesignTokens.Label);
            if(switching) { panel.Button(L.Get("button.back"),24,248,432,()=>Show("setup")); return; }
            panel.Button(L.Get("button.language"),24,248,208,()=>{ languageReturn="space"; Show("language"); });
            panel.Button(L.Get("button.skip"),248,248,208,()=>app.ChooseSpace(null));
        }
        void SpaceConfirmPage()
        {
            var target=app.Spaces.Find(pendingSpace);
            if(target==null||target==app.Space||!TwinPaths.Available(app.Config,target)) { Show("setup"); return; }
            panel.Header(L.Get("page.space.label"),L.Format("page.space.switchTo0",target.name),app.Space.name);
            panel.Text(L.Get("text.switchSpaceBody"),24,104,432,104,18);
            panel.Button(L.Get("button.cancel"),24,248,208,()=>Show("space"));
            panel.Button(L.Get("button.switch"),248,248,208,()=>Run(()=>app.SwitchSpaceAsync(target.id)),true);
        }
        void GuidePage()
        {
            string prefix="guide."+(guide.Index+1)+".";
            panel.Header(L.Get("button.guide"),L.Get(prefix+"heading"),L.Format(Application.isEditor?"guide.progressEditor":"guide.progress",guide.Index+1));
            var body=panel.Text(L.Get(prefix+"body"),24,104,432,64);body.enableAutoSizing=true;body.fontSizeMin=16;body.fontSizeMax=21;
            var attempt=panel.Text(L.Format("guide.try",L.Get(prefix+"try")),24,184,432,40,16);attempt.enableAutoSizing=true;attempt.fontSizeMin=16;attempt.fontSizeMax=16;
            if(Application.isEditor)panel.Text(L.Get("guide.editorHint"),24,224,432,20,DesignTokens.Label);
            panel.Button(L.Get("button.skip"),24,248,144,()=>{guide.Skip();Show("setup");});
            var back=panel.Button(L.Get("button.back"),168,248,144,()=>{guide.Back();Render();});back.interactable=guide.Index>0;
            panel.Button(L.Get(guide.Last?"button.done":"button.next"),312,248,144,()=>{if(guide.Last){guide.Done();Show("setup");}else{guide.Next();Render();}},true);
        }
        static readonly HashSet<string> SetupPages=new HashSet<string>{"setup","preferences","sound","input","language","diagnostics","guide","space","spaceConfirm","dock","performance"};
        void Update()
        {
            if (!panel) return;
            // Background candidate updates must not destroy a hovered button or a dragged ScrollRect.
            if(app.Input&&(app.Input.OverUI||app.Input.Held))lastUiInteraction=Time.unscaledTime;
            if(diffRefreshPending&&Time.unscaledTime-lastUiInteraction>.5f)
            {
                var scroll=panel.GetComponentInChildren<UnityEngine.UI.ScrollRect>();
                float offset=scroll?scroll.content.anchoredPosition.y:0;
                Render();
                scroll=panel.GetComponentInChildren<UnityEngine.UI.ScrollRect>();
                if(scroll)scroll.content.anchoredPosition=new Vector2(0,Mathf.Clamp(offset,0,Mathf.Max(0,scroll.content.rect.height-scroll.viewport.rect.height)));
            }
            if(app.Ready&&!guideConsidered&&page=="setup") {guideConsidered=true;if(!InteractionPreferences.GuideSeen)Show("guide");}
            if(Keyboard.current?.f1Key.wasPressedThisFrame==true) Summon();
            if(Keyboard.current?.f12Key.wasPressedThisFrame==true) Show("operator"); // Editor and keyboard: the operator page
            DemoUpdate();
            if(app.Ready && Application.isEditor)
            {
                if(Keyboard.current?.f2Key.wasPressedThisFrame==true) { app.Markers.SimulateFirst(); Show("marker"); }
                if(Keyboard.current?.f3Key.wasPressedThisFrame==true) BeginAnnotation();
                if(Keyboard.current?.f4Key.wasPressedThisFrame==true) { app.Style.SetMode((ViewMode)(((int)app.Style.Mode+1)%3)); if(page=="mode") Render(); }
            }
            if(Time.unscaledTime>=nextRefresh)
            {
                nextRefresh=Time.unscaledTime+.25f;
                if(liveText && page=="marker") liveText.text=app.Markers.DisplayStatus;
                if(liveText && page=="auto") liveText.text=AutoAlignReadout;
                if(liveText && page=="compare") liveText.text=CompareReadout;
                if(liveText && (page=="diagnostics" || page=="performance")) liveText.text=DiagnosticsReadout;
                DemoRefresh();
            }
        }
        void OnDestroy()
        {
            L.Changed -= LanguageChanged;
            if(app&&app.Changes)app.Changes.Changed-=DiffChanged;
            if(app&&app.Picker)app.Picker.Changed-=PickChanged;
            if(subscribed && app) { if(app.Annotations!=null) app.Annotations.Changed-=AnnotationChanged; if(app.Placer) { app.Placer.Placed-=AnnotationPlaced; app.Placer.Feedback-=Notify; } if(app.Markers) app.Markers.Changed-=MarkerChanged; if(app.AutoAlign) app.AutoAlign.Changed-=AutoAlignChanged; if(app.Selector) app.Selector.Changed-=SelectorChanged; if(app.Landmarks) app.Landmarks.Changed-=LandmarksChanged; }
            if(panel) Destroy(panel.gameObject); if(strip) Destroy(strip.gameObject);
        }
    }
}
