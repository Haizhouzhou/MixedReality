using System.Collections.Generic;
using UnityEngine;

namespace TwinInspector
{
    /// <summary>Annotation visuals follow TwinRoot so re-alignment never changes saved coordinates.</summary>
    [DefaultExecutionOrder(-50)]
    public sealed class AnnotationVisuals : MonoBehaviour
    {
        readonly Dictionary<string, AnnotationMarker> markers = new Dictionary<string, AnnotationMarker>();
        readonly List<string> removed = new List<string>();
        AnnotationStore store; TwinRoot root; DesignTokens tokens;
        AnnotationMarker hovered;
        public Candidate HoveredCandidate {get;private set;}
        public AnnotationMarker Hovered => HoveredCandidate==null?hovered:null;
        public void Initialize(AnnotationStore annotations, TwinRoot twin, DesignTokens design)
        { store = annotations; root = twin; tokens = design; store.Changed += Refresh; L.Changed+=Refresh; Refresh(); }
        void Refresh()
        {
            removed.Clear(); removed.AddRange(markers.Keys);
            foreach (var item in store.Items)
            {
                if (!markers.TryGetValue(item.id, out var marker))
                {
                    marker = Instantiate(tokens.AnnotationPrefab, root.transform).GetComponent<AnnotationMarker>();
                    markers.Add(item.id, marker);
                }
                marker.UpdateData(item, store.Selected == item, root, tokens); removed.Remove(item.id);
            }
            foreach (var id in removed) { Destroy(markers[id].gameObject); markers.Remove(id); }
        }
        void OnDestroy() { if (store != null) store.Changed -= Refresh; L.Changed-=Refresh; }
        void LateUpdate()
        {
            var app=AppBootstrap.Instance; if(!app || !app.Ready) return;
            AnnotationMarker best=null; Candidate bestCandidate=null; float bestScore=float.MaxValue;
            foreach(var marker in markers.Values)
            {
                var item=marker.Item;
                bool show=MarkerShown(item,app.Style.Mode,app.Style.PlacementVisible(marker.AnchorPosition));
                marker.gameObject.SetActive(show);if(!show)continue;
                marker.Present(app.Viewer);
                Rank(marker,null);
            }
            var candidates=app.GetComponent<CandidateVisuals>();
            if(candidates)foreach(var item in candidates.Items)if(app.Changes.Shown(item.Candidate))
            {
                item.Marker.Present(app.Viewer);
                // Pointing anywhere at the object's cells picks it, not only its small label (demo day: raters aim at the object).
                if(!RankBox(item.Marker,item.Candidate)) Rank(item.Marker,item.Candidate);
            }
            bool RankBox(AnnotationMarker marker,Candidate candidate)
            {
                var change=app.Changes.ChangeOf(candidate);
                if(change==null || !app.Input.Valid || app.Input.OverUI || app.Manual.Active || app.Roam.Moving) return false;
                var toTwin=app.Root.WorldToTwinMatrix;
                if(!BoxHit(toTwin.MultiplyPoint3x4(app.Input.Aim.origin),toTwin.MultiplyVector(app.Input.Aim.direction),change.Min-Vector3.one*BoxMargin,change.Max+Vector3.one*BoxMargin,out float distance)) return false;
                if(app.Style.Mode!=ViewMode.Passthrough&&Physics.Raycast(app.Input.Aim.origin,app.Input.Aim.direction,out var obstruction,distance-.025f,InputRouter.BuildingMask,QueryTriggerInteraction.Ignore)) return false;
                // Below every angle score (degrees, at least -0.12): a box under the ray wins over a label near it; the nearer box first.
                float score=-10+distance*.01f-(marker==hovered?.005f:0);
                if(score<bestScore) { best=marker; bestScore=score; bestCandidate=candidate; }
                return true;
            }
            void Rank(AnnotationMarker marker,Candidate candidate)
            {
                if(!app.Input.Valid || app.Input.OverUI || app.Manual.Active || app.Roam.Moving) return;
                var delta=marker.AnchorPosition-app.Input.Aim.origin; float distance=delta.magnitude;
                if(Vector3.Dot(delta,app.Input.Aim.direction)<=0) return;
                float angle=Vector3.Angle(delta,app.Input.Aim.direction);
                float radius=Mathf.Atan2(marker.SelectionDiameter*.5f,distance)*Mathf.Rad2Deg;
                if(angle>radius) return;
                // The twin hides markers behind its walls; in Reality mode the twin is not shown, so it does not.
                if(app.Style.Mode!=ViewMode.Passthrough&&Physics.Raycast(app.Input.Aim.origin,delta.normalized,out var obstruction,distance-.025f,InputRouter.BuildingMask,QueryTriggerInteraction.Ignore)) return;
                float score=angle-(marker==hovered?.12f:0);
                if(score<bestScore-.0001f || Mathf.Abs(score-bestScore)<.0001f && (best==null || string.CompareOrdinal(marker.Id,best.Id)<0)) { best=marker; bestScore=score;bestCandidate=candidate; }
            }
            HoveredCandidate=bestCandidate;
            if(hovered!=best)
            { if(hovered) hovered.Hover(false); hovered=best; if(hovered) { hovered.Hover(true); app.Feedback.Hover(); } }
            if(hovered && !app.Placer.Active && app.Input.ConsumePress())
            {
                // Demo day: the first pinch selects, a second one on the same object saves it (InspectorUI.DemoPick).
                if(app.UI.DemoActive) { app.Feedback.Confirm(); app.UI.DemoPick(bestCandidate,bestCandidate==null?hovered.Id:null); return; }
                if(bestCandidate!=null)app.Changes.Select(bestCandidate);else store.Select(hovered.Id); app.Feedback.Confirm(); app.UI.Show("picker");
            }
        }
        /// <summary>Every view shows every annotation, so a finding stays in sight when the view changes. A twin annotation
        /// in Overlay still follows the twin (hidden outside the lens, or with the twin faded out); a reality one, and any
        /// one in Reality mode, does not depend on the twin being drawn.</summary>
        public static bool MarkerShown(Annotation item,ViewMode mode,bool twinDrawnThere)
            => item!=null && (item.Reality || mode==ViewMode.Passthrough || twinDrawnThere);
        /// <summary>Metres added around a candidate's cells for pointing at it.</summary>
        const float BoxMargin=.05f;
        /// <summary>Where a ray first enters an axis-aligned box (slab test); a ray starting inside hits at 0.</summary>
        public static bool BoxHit(Vector3 origin,Vector3 direction,Vector3 min,Vector3 max,out float distance)
        {
            float near=0,far=float.MaxValue; distance=0;
            for(int i=0;i<3;i++)
            {
                if(Mathf.Abs(direction[i])<1e-8f) { if(origin[i]<min[i]||origin[i]>max[i]) return false; continue; }
                float a=(min[i]-origin[i])/direction[i],b=(max[i]-origin[i])/direction[i];
                if(a>b) (a,b)=(b,a);
                near=Mathf.Max(near,a); far=Mathf.Min(far,b);
                if(near>far) return false;
            }
            distance=near; return true;
        }
    }
}
