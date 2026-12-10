using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace TwinInspector
{
    /// <summary>
    /// A press held for <see cref="Seconds"/> on a control (pinch held on it, or a fingertip resting on it) runs
    /// <see cref="Held"/> once. Demo day: the operator page opens from a 2 s hold on the dock's left cell, which a rater's
    /// ordinary tap never reaches. The control's own click still follows on release; it checks <see cref="FiredThisPress"/>.
    /// </summary>
    public sealed class HoldButton : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerExitHandler
    {
        public float Seconds = 2;
        public Action Held;
        bool down; float since;
        /// <summary>The current (or just released) press already ran <see cref="Held"/>.</summary>
        public bool FiredThisPress { get; private set; }
        /// <summary>0 to 1 while held, for a progress cue.</summary>
        public float Progress => down ? Mathf.Clamp01((Time.unscaledTime - since) / Seconds) : 0;
        public void OnPointerDown(PointerEventData data) { down = true; since = Time.unscaledTime; FiredThisPress = false; AppBootstrap.Instance?.Input?.CaptureUI(data); }
        public void OnPointerUp(PointerEventData data) => down = false;
        public void OnPointerExit(PointerEventData data) => down = false;
        void OnDisable() => down = false;
        void Update()
        {
            if (!down || Time.unscaledTime - since < Seconds) return;
            down = false; FiredThisPress = true;
            DevLog.Write("Hold " + name + " " + Seconds.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + " s");
            AppBootstrap.Instance?.Feedback?.Confirm();
            Held?.Invoke();
        }
    }
}
