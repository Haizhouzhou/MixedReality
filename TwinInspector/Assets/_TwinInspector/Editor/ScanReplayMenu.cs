using System.IO;
using UnityEditor;
using UnityEngine;

namespace TwinInspector.Editor
{
    /// <summary>
    /// TwinInspector > Scan replay: choose a headset scan recording (.tirec, pulled with tools/pull_scans.py) to play back in
    /// Play mode in place of the scene simulator. The choice is remembered until "Use the simulator".
    /// </summary>
    static class ScanReplayMenu
    {
        const string Root = "TwinInspector/Scan replay/";

        [MenuItem(Root + "Choose recording…", false, 1)]
        static void Choose()
        {
            string folder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "work", "scans"));
            string current = EditorPrefs.GetString(EditorDesktopDriver.ReplayPathKey, "");
            string path = EditorUtility.OpenFilePanel("Scan recording", File.Exists(current) ? Path.GetDirectoryName(current) : folder, "tirec");
            if (string.IsNullOrEmpty(path)) return;
            EditorPrefs.SetString(EditorDesktopDriver.ReplayPathKey, path);
            Debug.Log("[TwinInspector] Scan replay chosen: " + path + (Application.isPlaying ? "" : " (starts in Play mode)"));
            Reload();
        }

        [MenuItem(Root + "Use the simulator", false, 2)]
        static void Stop() { EditorPrefs.DeleteKey(EditorDesktopDriver.ReplayPathKey); Reload(); }
        [MenuItem(Root + "Use the simulator", true)]
        static bool CanStop() => EditorPrefs.HasKey(EditorDesktopDriver.ReplayPathKey);

        [MenuItem(Root + "Restart", false, 20)]
        static void Restart() { var r = Live(); if (r) { r.Restart(); r.Speed = EditorPrefs.GetFloat(EditorDesktopDriver.ReplaySpeedKey, 1); AppBootstrap.Instance.Compare?.ClearScan(); } }
        [MenuItem(Root + "Restart", true)] static bool CanRestart() => Live();

        [MenuItem(Root + "Pause or resume", false, 21)]
        static void Pause() { var r = Live(); if (r) r.Speed = r.Speed > 0 ? 0 : EditorPrefs.GetFloat(EditorDesktopDriver.ReplaySpeedKey, 1); }
        [MenuItem(Root + "Pause or resume", true)] static bool CanPause() => Live();

        [MenuItem(Root + "Follow the recorded head", false, 22)]
        static void Follow() { var r = Live(); if (r) r.FollowHead = !r.FollowHead; }
        [MenuItem(Root + "Follow the recorded head", true)]
        static bool CanFollow() { var r = Live(); Menu.SetChecked(Root + "Follow the recorded head", r && r.FollowHead); return r; }

        [MenuItem(Root + "Speed 1×", false, 40)] static void Speed1() => Speed(1);
        [MenuItem(Root + "Speed 4×", false, 41)] static void Speed4() => Speed(4);
        [MenuItem(Root + "Speed 16×", false, 42)] static void Speed16() => Speed(16);
        static void Speed(float value) { EditorPrefs.SetFloat(EditorDesktopDriver.ReplaySpeedKey, value); var r = Live(); if (r && r.Speed > 0) r.Speed = value; }

        static ScanReplaySource Live()
        {
            var app = AppBootstrap.Instance;
            return Application.isPlaying && app ? app.SceneSource as ScanReplaySource : null;
        }

        /// <summary>In Play mode, drop the current scene source; the Editor driver creates the chosen one next frame.</summary>
        static void Reload()
        {
            var app = AppBootstrap.Instance;
            if (!Application.isPlaying || !app || !app.Ready) return;
            if (app.SceneSource is MonoBehaviour source && source && source.gameObject != app.gameObject) Object.Destroy(source.gameObject);
            app.SceneSource = null;
            app.Compare?.ClearScan();
        }
    }
}
