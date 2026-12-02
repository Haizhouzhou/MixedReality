using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace TwinInspector
{
    /// <summary>One short line fixed to the view, a little below its centre: what Reality-mode Select object needs from the
    /// wearer right now (no scanned surface yet, hold still, working). It moves with the head like a screen overlay rather than
    /// standing in the room (user request, Dec 2). Text comes from ObjectSelector.HintKey; empty hides it.</summary>
    public sealed class CenterHint : MonoBehaviour
    {
        public const float Distance=.9f, DownDegrees=10, FontPixels=26;
        // Device test (Dec 2): shown straight from the selector's state the line blinked on and off, because the ray's hit and
        // hand tracking flicker frame to frame. Now a new line (or none) must hold for SettleSeconds and a shown line stays
        // at least MinimumSeconds; hold-still and working switch at once (they follow a pinch). Changes fade.
        public const float SettleSeconds=.6f, MinimumSeconds=1.5f, FadePerSecond=6;
        AppBootstrap app;RectTransform root;TextMeshProUGUI text;Image background;CanvasGroup group;string shown,candidate;
        float candidateSince,shownSince;
        public string Current=>shown;

        public void Initialize(AppBootstrap application)
        {
            app=application;
            var go=new GameObject("Centre hint",typeof(RectTransform),typeof(Canvas),typeof(CanvasGroup));
            group=go.GetComponent<CanvasGroup>();group.alpha=0;group.interactable=false;group.blocksRaycasts=false;
            go.transform.SetParent(app.Viewer.transform,false);
            var canvas=go.GetComponent<Canvas>();canvas.renderMode=RenderMode.WorldSpace;canvas.worldCamera=app.Viewer;canvas.sortingOrder=40;go.AddComponent<OnTopUI>();
            root=(RectTransform)go.transform;root.sizeDelta=new Vector2(640,48);root.localScale=Vector3.one*.001f;
            root.localPosition=new Vector3(0,-Mathf.Tan(DownDegrees*Mathf.Deg2Rad)*Distance,Distance);root.localRotation=Quaternion.identity;
            background=new GameObject("Background",typeof(RectTransform),typeof(Image)).GetComponent<Image>();
            background.transform.SetParent(root,false);background.color=new Color(0,0,0,.55f);background.raycastTarget=false;
            text=new GameObject("Text",typeof(RectTransform),typeof(TextMeshProUGUI)).GetComponent<TextMeshProUGUI>();
            text.transform.SetParent(root,false);var r=text.rectTransform;r.anchorMin=Vector2.zero;r.anchorMax=Vector2.one;r.offsetMin=new Vector2(16,0);r.offsetMax=new Vector2(-16,0);
            text.font=app.Tokens.Medium;text.fontSize=FontPixels;text.color=Color.white;text.alignment=TextAlignmentOptions.Center;
            text.textWrappingMode=TextWrappingModes.NoWrap;text.raycastTarget=false;
        }

        void LateUpdate()
        {
            if(!app||!root)return;
            float now=Time.unscaledTime;
            string key=app.Selector?app.Selector.HintKey:null;if(string.IsNullOrEmpty(key))key=null;
            if(key!=candidate){candidate=key;candidateSince=now;}
            // Hold-still and working follow a pinch and end with its result, so they come and go at once.
            bool urgent=Urgent(key)||Urgent(shown);
            if(candidate!=shown&&(urgent||now-candidateSince>=SettleSeconds&&(shown==null||now-shownSince>=MinimumSeconds)))
            {
                shown=candidate;shownSince=now;
                if(shown!=null)
                {
                    text.text=L.Get(shown);
                    float width=Mathf.Clamp(text.GetPreferredValues(text.text).x+40,160,900);
                    var bg=background.rectTransform;bg.anchorMin=bg.anchorMax=new Vector2(.5f,.5f);bg.sizeDelta=new Vector2(width,FontPixels*1.8f);
                }
            }
            // The old text stays while it fades out.
            group.alpha=Mathf.MoveTowards(group.alpha,shown!=null?1:0,FadePerSecond*Time.unscaledDeltaTime);
        }

        // These follow a pinch or a new view and end with it; "selected" shows for only 1.5 s.
        static bool Urgent(string key)=>key=="hint.holdStill"||key=="hint.working"||key=="hint.selected"||key=="hint.addingView";
        void OnDestroy(){if(root)Destroy(root.gameObject);}
    }
}
