namespace TwinInspector
{
    /// <summary>Drops a second panel press that follows the first within <see cref="RepeatSeconds"/>. A fingertip resting on a
    /// button wobbles across the poke threshold, and a page that opens puts a new button under the same fingertip; both
    /// produced double presses. Only while tapping is on: pinch presses are deliberate and nudges may be pressed quickly.</summary>
    public static class PressGuard
    {
        public const float RepeatSeconds=.35f;
        static float last=float.NegativeInfinity;
        public static bool Accept(float now) => Accept(now,InteractionPreferences.Tap);
        public static bool Accept(float now,bool tapping)
        {
            if(tapping && now-last<RepeatSeconds) return false;
            last=now; return true;
        }
        public static void Reset() => last=float.NegativeInfinity;
    }
}
