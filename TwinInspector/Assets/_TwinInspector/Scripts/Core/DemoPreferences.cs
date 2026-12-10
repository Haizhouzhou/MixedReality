using UnityEngine;

namespace TwinInspector
{
    /// <summary>
    /// Demo-day choices, kept across restarts (PlayerPrefs) and changed on the operator page: whether the app starts in the
    /// four-control rater UI or the Classic UI, which space it opens, the person filter of Find changes, and the wall height
    /// for Auto align. The Settings asset gives the first-run values.
    /// </summary>
    public static class DemoPreferences
    {
        const string ModeKey = "TwinInspector.demoMode", SpaceKey = "TwinInspector.demoSpace", PeopleKey = "TwinInspector.demoPersonFilter",
            MissingKey = "TwinInspector.demoShowMissing", WallKey = "TwinInspector.wallTopMin";

        static Settings Config => AppBootstrap.Instance ? AppBootstrap.Instance.Config : Resources.Load<Settings>("Settings");

        /// <summary>The rater UI (demo day) instead of the Classic UI.
        /// Cached: panels and the strip read it every frame, and PlayerPrefs reads cross into Java on Android.</summary>
        public static bool Active
        {
            get => active ??= PlayerPrefs.GetInt(ModeKey, Config && Config.DemoMode ? 1 : 0) != 0;
            set { active = value; PlayerPrefs.SetInt(ModeKey, value ? 1 : 0); PlayerPrefs.Save(); }
        }
        static bool? active;

        /// <summary>The space the rater UI opens without asking.</summary>
        public static string Space { get => PlayerPrefs.GetString(SpaceKey, Config ? Config.DemoSpace : ""); set { PlayerPrefs.SetString(SpaceKey, value ?? ""); PlayerPrefs.Save(); } }

        /// <summary>Find changes ignores standing people (<see cref="ChangeDetector.Parameters.FilterPersonShapes"/>).</summary>
        public static bool PersonFilter { get => PlayerPrefs.GetInt(PeopleKey, 1) != 0; set { PlayerPrefs.SetInt(PeopleKey, value ? 1 : 0); PlayerPrefs.Save(); } }

        /// <summary>Find changes also shows Missing and moved objects to raters (off: New only, <see cref="ChangeCandidates.NewOnly"/>).</summary>
        public static bool ShowMissing { get => PlayerPrefs.GetInt(MissingKey, 0) != 0; set { PlayerPrefs.SetInt(MissingKey, value ? 1 : 0); PlayerPrefs.Save(); } }

        /// <summary>Wall height for Auto align (<see cref="AutoAligner.WallTopChoices"/>): 2.4 m in the rater UI, above the poster
        /// panels standing in the foyer, else 2 m, until the operator chooses.</summary>
        public static float WallTopMin
        {
            get => PlayerPrefs.HasKey(WallKey) ? Snap(PlayerPrefs.GetFloat(WallKey)) : Active ? 2.4f : AutoAligner.WallTopMin;
            set { PlayerPrefs.SetFloat(WallKey, Snap(value)); PlayerPrefs.Save(); }
        }

        /// <summary>The next wall height choice, after the largest the smallest.</summary>
        public static float NextWallTop(float current)
        {
            var choices = AutoAligner.WallTopChoices;
            for (int i = 0; i < choices.Length; i++) if (choices[i] > current + .01f) return choices[i];
            return choices[0];
        }

        /// <summary>The nearest of <see cref="AutoAligner.WallTopChoices"/>.</summary>
        public static float Snap(float value)
        {
            float best = AutoAligner.WallTopChoices[0];
            foreach (var choice in AutoAligner.WallTopChoices) if (Mathf.Abs(choice - value) < Mathf.Abs(best - value)) best = choice;
            return best;
        }
    }
}
