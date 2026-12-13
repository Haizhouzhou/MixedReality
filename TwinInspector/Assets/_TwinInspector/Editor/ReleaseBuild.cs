using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace TwinInspector.Editor
{
    /// <summary>
    /// Batch-mode Android build of the enabled scenes in EditorBuildSettings to Builds/TwinInspector-{bundleVersion}.apk, with
    /// the non-development options v1.14.0 was built with (BuildOptions.None). It sets no version and no signing: both come
    /// from ProjectSettings (no custom keystore, so the build PC's debug key signs). A failed build throws, so batch mode exits
    /// with a non-zero code. Do not use ProjectBuilder.Setup for this: it resets the version.
    /// <c>Unity.exe -batchmode -quit -projectPath TwinInspector -buildTarget Android -executeMethod TwinInspector.Editor.ReleaseBuild.Android</c>
    /// </summary>
    public static class ReleaseBuild
    {
        public static void Android()
        {
            var scenes = EditorBuildSettings.scenes.Where(scene => scene.enabled).Select(scene => scene.path).ToArray();
            if (scenes.Length == 0) throw new InvalidOperationException("No enabled scenes in EditorBuildSettings");
            var builds = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Builds"));
            Directory.CreateDirectory(builds);
            var apk = Path.Combine(builds, $"TwinInspector-{PlayerSettings.bundleVersion}.apk");
            Debug.Log($"[ReleaseBuild] scenes: {string.Join(", ", scenes)} -> {apk} (version {PlayerSettings.bundleVersion}, code {PlayerSettings.Android.bundleVersionCode})");
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = apk,
                target = BuildTarget.Android,
                targetGroup = BuildTargetGroup.Android,
                options = BuildOptions.None,
            });
            var summary = report.summary;
            Debug.Log($"[ReleaseBuild] result {summary.result}, {summary.totalSize} bytes, {summary.totalErrors} errors, {summary.totalWarnings} warnings, {summary.totalTime}");
            if (summary.result != BuildResult.Succeeded) throw new Exception($"Android build {summary.result}");
        }
    }
}
