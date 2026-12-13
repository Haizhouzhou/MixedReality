using TMPro;
using UnityEngine;
using UnityEngine.UI;
namespace TwinInspector
{
    /// <summary>A body-relative world dock: follows at the saved offset, and when unpinned
    /// opens on a raised palm and fades once the hand is down and the viewer looks away.</summary>
    [DefaultExecutionOrder(1200)]
    public sealed class ToolStrip : MonoBehaviour
    {
        AppBootstrap app; SwissButton[] cells; SwissButton gear, pin, minimize; PanelBase strip, dockedPanel;
        GearGlyph gearGlyph; TMP_Text versionText; HoldButton gearHold;
        /// <summary>Demo day: the rater UI (four steps, no gear page, pin or minimize; always shown).</summary>
        bool Demo => app && app.UI && app.UI.DemoActive;
        bool PalmSummon => InteractionPreferences.PalmSummon && !Demo;
        /// <summary>Select() index of the Setup cell, left of the four numbered tools.</summary>
        public const int SetupIndex=4;
        const float SideWidth=64.75f, Step=139.75f;
        float bodyYaw, palmSince=-1, idleSince, fade=1;
        bool palmArmed=true, initialized, palmBlockedLogged;
        // Follow state (see DockPlacement): bodyYaw is the direction the dock rests beside, shownYaw the world yaw of the dock
        // around the viewer, anchor the head position it is placed from. At rest (!moving) none of them changes.
        bool moving, turning, wasHeld, heldFromPanel, lastOverUI, headKnown;
        float shownYaw, shownYawSpeed, headYawSpeed, lastHeadYaw, headSpeed;
        Vector3 anchor, anchorVelocity, lastHead;
        public Pose WorldPose { get; private set; }
        public bool PalmAnchored => false;
        public bool Shown { get; private set; } = true;
        public void Initialize(AppBootstrap application,PanelBase panel)
        {
            app=application; strip=panel; panel.StripLayout(3*SideWidth-3+4*Step+1); cells=new SwissButton[4];
            // A press opens Setup (Classic UI) or asks to switch UI (rater UI); held 2 s it opens the operator page, in either UI.
            gear=SideCell(panel,"Setup",0,()=>{ if(!gearHold.FiredThisPress) app.UI.GearPressed(); }).GetComponent<SwissButton>();
            gearHold=gear.gameObject.AddComponent<HoldButton>(); gearHold.Seconds=2; gearHold.Held=()=>app.UI.Show("operator");
            gearGlyph=PanelBase.Rectangle("Gear",gear.transform,(SideWidth-28)/2,18,28,28).gameObject.AddComponent<GearGlyph>();
            gearGlyph.Ink=gear.GetComponentInChildren<TMP_Text>(); gearGlyph.raycastTarget=false;
            // Rater UI: the cell shows only the version, small; a tap asks before anything changes (InspectorUI.GearPressed).
            versionText=panel.Text("v"+Application.version,4,24,SideWidth-8,16,DesignTokens.Caption,false,gear.transform); versionText.alignment=TextAlignmentOptions.Center; versionText.gameObject.SetActive(false);
            for(int i=0;i<4;i++)
            {
                int cell=i;
                var button=panel.Button("",SideWidth-1+i*Step,0,140.75f,()=>app.UI.StripPressed(cell)); cells[i]=button.GetComponent<SwissButton>();
                ((RectTransform)button.transform).sizeDelta=new Vector2(140.75f,64);
                ((RectTransform)button.transform.Find("Fill")).sizeDelta=new Vector2(138.75f,62);
                var text=button.GetComponentInChildren<TMP_Text>(); text.rectTransform.anchoredPosition=new Vector2(12,-28); text.rectTransform.sizeDelta=new Vector2(116.75f,26);
                text.font=app.Tokens.Medium; text.fontSize=16; text.enableAutoSizing=true; text.fontSizeMin=12; text.fontSizeMax=16; text.textWrappingMode=TextWrappingModes.NoWrap; text.characterSpacing=6; text.alignment=TextAlignmentOptions.MidlineLeft;
                var index=panel.Text((i+1).ToString("D2"),12,8,80,18,12,false,button.transform); index.font=app.Tokens.Medium; cells[i].SetIndex(index);
            }
            var pinButton=SideCell(panel,"Pin",SideWidth-2+4*Step,()=>{ InteractionPreferences.DockPinnedSetting=!InteractionPreferences.DockPinnedSetting; RefreshPin(); });
            pin=pinButton.GetComponent<SwissButton>();
            var pinGlyph=PanelBase.Rectangle("Pin glyph",pin.transform,(SideWidth-28)/2,18,28,28).gameObject.AddComponent<PinGlyph>();
            pinGlyph.Ink=pin.GetComponentInChildren<TMP_Text>(); pinGlyph.raycastTarget=false;
            // Minimize hides the whole dock at once, pinned or not; raising a palm brings it back (as for an auto-hidden dock).
            var minimizeButton=SideCell(panel,"Minimize",2*SideWidth-3+4*Step,Minimize);
            minimize=minimizeButton.GetComponent<SwissButton>();
            var minimizeGlyph=PanelBase.Rectangle("Minimize glyph",minimize.transform,(SideWidth-28)/2,18,28,28).gameObject.AddComponent<MinimizeGlyph>();
            minimizeGlyph.Ink=minimize.GetComponentInChildren<TMP_Text>(); minimizeGlyph.raycastTarget=false;
            RefreshLabels(); RefreshPin(); Recenter(true);
        }
        Button SideCell(PanelBase panel,string name,float x,System.Action action)
        {
            var button=panel.Button("",x,0,SideWidth,action); button.name=name;
            ((RectTransform)button.transform).sizeDelta=new Vector2(SideWidth,64);
            ((RectTransform)button.transform.Find("Fill")).sizeDelta=new Vector2(SideWidth-2,62);
            return button;
        }
        public void RefreshLabels()
        {
            if(cells==null) return;
            // The rater steps read as the poster's columns (InspectorUI.DemoSteps): Scan, Align, What's new, Findings.
            string[] labels=Demo?new[]{L.Get("demo.strip.scan"),L.Get("demo.strip.align"),L.Get("demo.strip.changes"),L.Get("demo.strip.findings")}
                :new[]{L.Get("MODE"),L.Get("ALIGN"),L.Get("ANNOTATE"),L.Get("LIST")};
            for(int i=0;i<cells.Length;i++) cells[i].GetComponentInChildren<TMP_Text>().text=labels[i];
        }
        /// <summary>Switches the strip between the rater UI and the Classic UI.</summary>
        public void ApplyMode()
        {
            bool demo=Demo;
            if(gearGlyph) gearGlyph.gameObject.SetActive(!demo);
            if(versionText) versionText.gameObject.SetActive(demo);
            if(pin) pin.gameObject.SetActive(!demo);
            if(minimize) minimize.gameObject.SetActive(!demo);
            RefreshLabels(); RefreshPin(); Reveal();
        }
        /// <summary>Pin shows the effective state; it is unavailable while the palm gesture is off, because then nothing could reopen the dock.</summary>
        public void RefreshPin()
        {
            if(!pin) return;
            pin.SetSelected(InteractionPreferences.DockPinned); pin.GetComponent<Button>().interactable=PalmSummon;
            // Without the palm gesture nothing could bring a minimized dock back.
            if(minimize) minimize.GetComponent<Button>().interactable=PalmSummon;
            if(InteractionPreferences.DockPinned || Demo) Reveal();
        }
        public void Select(int index) { if(cells!=null) for(int i=0;i<cells.Length;i++) cells[i].SetSelected(i==index); if(gear) gear.SetSelected(index==SetupIndex); }
        public void Dock(PanelBase panel) { dockedPanel=panel; PositionPanel(); }
        void PositionPanel()
        {
            if(!dockedPanel) return;
            var stripRect=(RectTransform)transform; var panelRect=(RectTransform)dockedPanel.transform;
            var offset=new Vector3(stripRect.rect.center.x*transform.lossyScale.x-panelRect.rect.center.x*panelRect.lossyScale.x,
                stripRect.rect.yMax*transform.lossyScale.y+.024f-panelRect.rect.yMin*panelRect.lossyScale.y,0);
            panelRect.SetPositionAndRotation(WorldPose.position+WorldPose.rotation*offset,WorldPose.rotation);
        }
        static float Yaw(Vector3 direction) { var v=Vector3.ProjectOnPlane(direction,Vector3.up); return v.sqrMagnitude>.001f?Mathf.Atan2(v.x,v.z)*Mathf.Rad2Deg:0; }
        /// <summary>Half the strip's angular width at the saved distance.</summary>
        float HalfAngle() => DockPlacement.HalfAngle(((RectTransform)transform).rect.width*.5f*Mathf.Abs(transform.lossyScale.x),InteractionPreferences.DockDistance);
        float RestYaw() => DockPlacement.RestYaw(InteractionPreferences.DockYaw,HalfAngle());
        /// <summary>The dock pose for a given world yaw around a given head position.</summary>
        Pose Place(Vector3 head,float yaw)
        {
            var position=DockPlacement.Home(head,yaw,InteractionPreferences.DockDistance,0,InteractionPreferences.DockHeight);
            return new Pose(position,DockPlacement.Facing(head,position));
        }
        void Snap()
        {
            var head=app.Viewer.transform.position;
            anchor=head; anchorVelocity=Vector3.zero; shownYaw=bodyYaw+RestYaw(); shownYawSpeed=0; moving=turning=false;
            WorldPose=Place(anchor,shownYaw); transform.SetPositionAndRotation(WorldPose.position,WorldPose.rotation); PositionPanel();
        }
        /// <summary>Places the dock beside where the viewer now faces.</summary>
        public void Recenter(bool instant=false)
        {
            if(!app) return;
            bodyYaw=Yaw(app.Viewer.transform.forward); lastHeadYaw=bodyYaw; initialized=true;
            if(instant) Snap(); else moving=turning=true;
        }
        /// <summary>The Menu position page changed distance, sideways angle or height: move there now. The dock holds still
        /// while a hand ray points at it, which on this page is nearly always.</summary>
        public void PlacementChanged()
        {
            if(!app) return;
            Snap();
        }
        /// <summary>Hide the dock now, even when pinned, until a raised palm (or Summon) brings it back.</summary>
        public void Minimize()
        {
            if(!PalmSummon) return;
            Shown=false; palmArmed=false; // the hand that pressed may already be palm-up; wait until it is lowered once
            DevLog.Write("Menu minimized; raise a palm to bring it back");
        }
        /// <summary>Show the dock (palm, summon or pin); a hidden dock reappears directly at its place.</summary>
        public void Reveal()
        {
            if(!Shown && app) Recenter(true);
            Shown=true; idleSince=Time.unscaledTime;
        }
        bool PalmUp(bool left)
        {
            if(!app.Input.TryPalm(left,out var palm)) return false;
            var normal=palm.rotation*Vector3.down; float toViewer=Vector3.Dot(normal,(app.Viewer.transform.position-palm.position).normalized);
            // Palm up and somewhat towards the viewer, or held open towards the face: both are what people do to call a menu.
            return Vector3.Dot(normal,Vector3.up)>.45f && toViewer>.2f || toViewer>.7f;
        }
        void LateUpdate()
        {
            if(!app || !app.Input) return;
            var camera=app.Viewer.transform;
            if(!initialized) Recenter(true);
            // Not in the rater UI: first-time wearers turn their palms up without meaning to call anything.
            bool palmLeft=PalmSummon && PalmUp(true), palmRight=PalmSummon && PalmUp(false);
            bool palmUp=palmLeft||palmRight;
            if(!palmUp) { palmSince=-1; palmArmed=true; palmBlockedLogged=false; }
            else if(palmArmed)
            {
                if(palmSince<0) palmSince=Time.unscaledTime;
                // A hold by the other hand (a drag in progress) waits. The palm hand itself often reads 0.4-0.9 pinch strength
                // while turned up, so its own "hold" must not block it: that is why raising a palm sometimes did nothing (Nov 21).
                bool otherHolding=InputRouter.PinchOnPanels && app.Input.Held && (palmLeft&&!palmRight ? !app.Input.ActiveLeft : palmRight&&!palmLeft ? app.Input.ActiveLeft : false);
                if(Time.unscaledTime-palmSince>=.18f)
                {
                    if(!otherHolding) { palmArmed=false; Recenter(true); Reveal(); app.UI.Summon(); DevLog.Write("Menu summoned by palm ("+(palmLeft?"left":"right")+")"); }
                    else if(!palmBlockedLogged) { palmBlockedLogged=true; DevLog.Write("Palm up ignored: the other hand is holding"); }
                }
            }
            Follow(camera,out bool interacting);
            transform.SetPositionAndRotation(WorldPose.position,WorldPose.rotation); PositionPanel();
            UpdateVisibility(camera,palmUp,interacting);
        }
        /// <summary>Side-panel follow; the rules are on DockPlacement. At rest the pose is not recomputed at all.</summary>
        void Follow(Transform camera,out bool interacting)
        {
            float dt=Mathf.Max(Time.unscaledDeltaTime,1e-4f);
            // Hold still under an active pointer so buttons do not slide away. A pinch that began on the twin (dragging,
            // selecting) does not count: holding the dock then left it behind.
            bool held=app.Input.Held;
            if(held && !wasHeld) heldFromPanel=app.Input.OverUI||lastOverUI;
            wasHeld=held; lastOverUI=app.Input.OverUI;
            interacting=app.Input.OverUI || held && heldFromPanel;
            var head=camera.position; float headYaw=Yaw(camera.forward);
            float k=1-Mathf.Exp(-dt/.15f);
            headYawSpeed=Mathf.Lerp(headYawSpeed,Mathf.Abs(Mathf.DeltaAngle(lastHeadYaw,headYaw))/dt,k); lastHeadYaw=headYaw;
            headSpeed=Mathf.Lerp(headSpeed,headKnown?new Vector2(head.x-lastHead.x,head.z-lastHead.z).magnitude/dt:0,k); lastHead=head; headKnown=true;
            if(interacting) { moving=turning=false; anchorVelocity=Vector3.zero; shownYawSpeed=0; return; }

            float half=HalfAngle(), rest=RestYaw();
            float dockAngle=Mathf.DeltaAngle(headYaw,bodyYaw+rest);
            if(DockPlacement.OutOfPlace(dockAngle,rest,half)) moving=turning=true;
            if(!moving && DockPlacement.Stepped(anchor,head)) moving=true;
            if(!moving) return; // at rest: fixed in the room

            if(turning) { bodyYaw=headYaw; if(headYawSpeed<DockPlacement.SettleTurnSpeed) turning=false; }
            if(Vector3.Distance(anchor,head)>DockPlacement.JumpDistance) { anchor=head; anchorVelocity=Vector3.zero; } // roaming, teleport
            else anchor=Vector3.SmoothDamp(anchor,head,ref anchorVelocity,DockPlacement.FollowSeconds,Mathf.Infinity,dt);
            // Swing around the viewer along the circle, so a large turn never cuts through the space in front of them.
            shownYaw=Mathf.SmoothDampAngle(shownYaw,bodyYaw+rest,ref shownYawSpeed,DockPlacement.YawSeconds,Mathf.Infinity,dt);
            WorldPose=Place(anchor,shownYaw);
            if(!turning && DockPlacement.Arrived(headSpeed,headYawSpeed,Vector3.Distance(anchor,head),Mathf.Abs(Mathf.DeltaAngle(shownYaw,bodyYaw+rest))))
            { moving=false; anchorVelocity=Vector3.zero; shownYawSpeed=0; }
        }
        void UpdateVisibility(Transform camera,bool palmUp,bool interacting)
        {
            bool pinned=InteractionPreferences.DockPinned || Demo; // the rater UI never hides
            var center=dockedPanel && dockedPanel.gameObject.activeSelf?(WorldPose.position+dockedPanel.transform.position)/2:WorldPose.position;
            bool looking=DockPlacement.Looking(camera.position,camera.forward,center);
            // Space choice and loading always stay visible; so does a dock in use.
            bool busy=interacting||!app.Ready||(app.Placer && app.Placer.Active)||(app.Probes && app.Probes.SceneRunning)||(app.AutoAlign && app.AutoAlign.Active);
            if(pinned||palmUp||looking||busy) idleSince=Time.unscaledTime;
            if(Shown && DockPlacement.ShouldHide(pinned,palmUp,looking,busy,Time.unscaledTime-idleSince)) Shown=false;
            fade=Mathf.MoveTowards(fade,Shown?1:0,Time.unscaledDeltaTime/(Shown?.15f:DockPlacement.FadeSeconds));
            strip.Fade=fade; if(dockedPanel) dockedPanel.Fade=fade;
        }
    }
}
