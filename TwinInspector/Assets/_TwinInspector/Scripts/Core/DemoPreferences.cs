using UnityEngine;

namespace TwinInspector
{
    /// <summary>
    /// Demo-day choices, kept across restarts (PlayerPrefs) and changed on the operator page: whether the app starts in the
    /// four-control rater UI or the Classic UI, which space it opens, the person filter of Find changes, and the wall height
    /// for Auto align (per space). The Settings asset and spaces.json give the first-run values.
    /// </summary>
    public static class DemoPreferences
    {
        const string ModeKey = "TwinInspector.demoMode", SpaceKey = "TwinInspector.demoSpace", SpaceVersionKey = "TwinInspector.demoSpaceVersion",
            PeopleKey = "TwinInspector.demoPersonFilter", MissingKey = "TwinInspector.demoShowMissing2", WallKeyPrefix = "TwinInspector.wallTopMin.";

        static Settings Config => AppBootstrap.Instance ? AppBootstrap.Instance.Config : Resources.Load<Settings>("Settings");

        /// <summary>The rater UI (demo day) instead of the Classic UI.
        /// Cached: panels and the strip read it every frame, and PlayerPrefs reads cross into Java on Android.</summary>
        public static bool Active
        {
            get => active ??= PlayerPrefs.GetInt(ModeKey, Config && Config.DemoMode ? 1 : 0) != 0;
            set { active = value; PlayerPrefs.SetInt(ModeKey, value ? 1 : 0); PlayerPrefs.Save(); }
        }
        static bool? active;

        /// <summary>The space the rater UI opens without asking. A choice made on the operator page holds only for the app version
        /// it was made in: an update (adb install -r keeps PlayerPrefs) opens the Settings default again, so a new demo space
        /// is not hidden behind an old choice.</summary>
        public static string Space
        {
            get => StoredSpace(PlayerPrefs.GetString(SpaceKey, ""), PlayerPrefs.GetString(SpaceVersionKey, ""), Application.version, Config ? Config.DemoSpace : "");
            set { PlayerPrefs.SetString(SpaceKey, value ?? ""); PlayerPrefs.SetString(SpaceVersionKey, Application.version); PlayerPrefs.Save(); }
        }

        /// <summary>The stored choice when it was made in this version, else the default (pure, for tests).</summary>
        public static string StoredSpace(string stored, string storedVersion, string version, string fallback) =>
            !string.IsNullOrEmpty(stored) && storedVersion == version ? stored : fallback;

        /// <summary>Find changes ignores standing people (<see cref="ChangeDetector.Parameters.FilterPersonShapes"/>).</summary>
        public static bool PersonFilter { get => PlayerPrefs.GetInt(PeopleKey, 1) != 0; set { PlayerPrefs.SetInt(PeopleKey, value ? 1 : 0); PlayerPrefs.Save(); } }

        /// <summary>What's new also shows Missing and moved objects to raters (off: New only, <see cref="ChangeCandidates.NewOnly"/>).
        /// On by default from v1.16.1, under a new key, so the old default "off" kept by an update does not carry over.</summary>
        public static bool ShowMissing { get => PlayerPrefs.GetInt(MissingKey, 1) != 0; set { PlayerPrefs.SetInt(MissingKey, value ? 1 : 0); PlayerPrefs.Save(); } }

        /// <summary>Wall height for Auto align in the open space (<see cref="AutoAligner.WallTopChoices"/>), kept per space: the
        /// operator's choice, else <see cref="DefaultWallTop"/>.</summary>
        public static float WallTopMin
        {
            get { string key = WallKey(CurrentSpace); return PlayerPrefs.HasKey(key) ? Snap(PlayerPrefs.GetFloat(key)) : DefaultWallTop(CurrentSpace, Active); }
            set { PlayerPrefs.SetFloat(WallKey(CurrentSpace), Snap(value)); PlayerPrefs.Save(); }
        }

        /// <summary>The space's own wall height from spaces.json (2.2 m in Foyer EO Nord, 2.3 m high), else 2.4 m in the rater UI,
        /// above the poster panels standing in the taller foyers, else 2 m.</summary>
        public static float DefaultWallTop(TwinSpace space, bool rater) => space != null && space.wall_top_m > 0 ? Snap(space.wall_top_m) : rater ? 2.4f : AutoAligner.WallTopMin;

        static TwinSpace CurrentSpace => AppBootstrap.Instance ? AppBootstrap.Instance.Space : null;
        static string WallKey(TwinSpace space) => WallKeyPrefix + (space?.id ?? "");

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
