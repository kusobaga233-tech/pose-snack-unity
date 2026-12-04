#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace PoseSnack.EditorTools
{
    /// <summary>
    /// Headless Android build entry point, usable while the desktop is locked.
    ///
    /// Why: the in-editor MCP path (manage_build) needs a live editor window / websocket
    /// session; with the desktop locked that build fails (see art-bake/logs/build-status.json).
    /// This class uses only the batch-mode build APIs and never touches EditorWindow / GUI /
    /// focus, so it runs under -batchmode, which has no window at all.
    ///
    /// Build parameters are NOT hard-coded guesses: they are read from the project and only
    /// asserted (arm64 / IL2CPP / minSdk 30 / targetSdk 33 = ProjectSettings.asset, already
    /// verified against Builds/android/pose-snake.apk with aapt). A drift fails loudly here
    /// instead of silently producing a different APK.
    ///
    /// Usage (wrapped by tools/build-apk.ps1):
    ///   Tuanjie.exe -batchmode -quit -projectPath &lt;project&gt;
    ///               -executeMethod PoseSnack.EditorTools.BuildCli.BuildAndroid
    ///               -logFile art-bake/logs/build-cli.log
    ///
    /// Output: Builds/android/pose-snake.apk (Development build, same as the MCP build).
    /// Exit code: 0 = fresh APK written, 1 = any failure.
    /// </summary>
    public static class BuildCli
    {
        private const string LogPrefix = "[BuildCli] ";
        private const string OutputRelativePath = "Builds/android-integrated-20261203/pose-snake-integrated-20261203.apk";
        private const int ExpectedMinSdk = 30;
        private const int ExpectedTargetSdk = 33;

        /// <summary>Entry point for -executeMethod. Always exits the editor process.</summary>
        public static void BuildAndroid()
        {
            int exitCode = 1;
            try
            {
                exitCode = RunAndroidBuild();
            }
            catch (Exception exception)
            {
                Debug.LogError(LogPrefix + "BUILD EXCEPTION: " + exception);
                exitCode = 1;
            }

            if (exitCode == 0)
            {
                Debug.Log(LogPrefix + "RESULT: SUCCESS (exit=0)");
            }
            else
            {
                Debug.LogError(LogPrefix + "RESULT: FAILED (exit=" + exitCode + ")");
            }

            // Batch mode has no UI to report to; the process exit code is the only signal.
            EditorApplication.Exit(exitCode);
        }

        private static int RunAndroidBuild()
        {
            Stopwatch stopwatch = new Stopwatch();
            stopwatch.Start();

            string projectRoot = Directory.GetParent(Application.dataPath).FullName;
            string requestedOutput = Environment.GetEnvironmentVariable("POSE_SNAKE_ANDROID_OUTPUT_RELATIVE");
            const string shopOutput = "Builds/android-demon-shop-20261203/pose-snake-demon-shop-20261203.apk";
            if (!string.IsNullOrEmpty(requestedOutput) && requestedOutput != shopOutput)
                throw new InvalidOperationException("Unsupported Android CLI output path.");
            string relativeOutput = string.IsNullOrEmpty(requestedOutput) ? OutputRelativePath : requestedOutput;
            string outputPath = Path.Combine(projectRoot, relativeOutput.Replace('/', Path.DirectorySeparatorChar));
            string outputDirectory = Path.GetDirectoryName(outputPath);

            Debug.Log(LogPrefix + "=== Android CLI build start ===");
            Debug.Log(LogPrefix + "unityVersion=" + Application.unityVersion
                      + " batchmode=" + Application.isBatchMode
                      + " platform=" + Application.platform
                      + " projectRoot=" + projectRoot);
            Debug.Log(LogPrefix + "no editor window / GUI / focus is used by this path (headless)");

            // ---- 1. assert the build parameters that must match the MCP build ----------
            ScriptingImplementation backend = PlayerSettings.GetScriptingBackend(BuildTargetGroup.Android);
            AndroidArchitecture architectures = PlayerSettings.Android.targetArchitectures;
            int minSdk = (int)PlayerSettings.Android.minSdkVersion;
            int targetSdk = (int)PlayerSettings.Android.targetSdkVersion;

            Debug.Log(LogPrefix + "target=Android"
                      + " scriptingBackend=" + backend
                      + " architectures=" + architectures
                      + " minSdk=" + minSdk
                      + " targetSdk=" + targetSdk
                      + " development=true"
                      + " output=" + relativeOutput);
            Debug.Log(LogPrefix + "bundleId=" + PlayerSettings.applicationIdentifier
                      + " versionCode=" + PlayerSettings.Android.bundleVersionCode
                      + " versionName=" + PlayerSettings.bundleVersion
                      + " productName=" + PlayerSettings.productName
                      + " activeBuildTarget=" + EditorUserBuildSettings.activeBuildTarget);

            bool parametersOk = true;
            if (backend != ScriptingImplementation.IL2CPP)
            {
                Debug.LogError(LogPrefix + "parameter drift: scriptingBackend=" + backend + ", expected IL2CPP");
                parametersOk = false;
            }
            if (architectures != AndroidArchitecture.ARM64)
            {
                Debug.LogError(LogPrefix + "parameter drift: architectures=" + architectures + ", expected ARM64");
                parametersOk = false;
            }
            if (minSdk != ExpectedMinSdk)
            {
                Debug.LogError(LogPrefix + "parameter drift: minSdk=" + minSdk + ", expected " + ExpectedMinSdk);
                parametersOk = false;
            }
            if (targetSdk != ExpectedTargetSdk)
            {
                Debug.LogError(LogPrefix + "parameter drift: targetSdk=" + targetSdk + ", expected " + ExpectedTargetSdk);
                parametersOk = false;
            }
            if (!parametersOk)
            {
                Debug.LogError(LogPrefix + "refusing to build: project Android settings differ from the agreed MCP build");
                return 1;
            }

            // APK (not AAB, not an exported gradle project). These live in UserSettings,
            // not ProjectSettings; the project default is already false for both.
            if (EditorUserBuildSettings.exportAsGoogleAndroidProject)
            {
                Debug.LogWarning(LogPrefix + "exportAsGoogleAndroidProject was true -> forcing false so an APK is produced");
                EditorUserBuildSettings.exportAsGoogleAndroidProject = false;
            }
            if (EditorUserBuildSettings.buildAppBundle)
            {
                Debug.LogWarning(LogPrefix + "buildAppBundle was true -> forcing false so an APK is produced");
                EditorUserBuildSettings.buildAppBundle = false;
            }

            // ---- 2. scenes come from EditorBuildSettings (never hard-coded) -----------
            List<string> scenes = new List<string>();
            EditorBuildSettingsScene[] configuredScenes = EditorBuildSettings.scenes;
            for (int i = 0; i < configuredScenes.Length; i++)
            {
                EditorBuildSettingsScene scene = configuredScenes[i];
                if (scene == null || !scene.enabled)
                {
                    continue;
                }
                if (string.IsNullOrEmpty(scene.path))
                {
                    continue;
                }
                if (!File.Exists(Path.Combine(projectRoot, scene.path)))
                {
                    Debug.LogError(LogPrefix + "enabled scene is missing on disk: " + scene.path);
                    parametersOk = false;
                    continue;
                }
                scenes.Add(scene.path);
            }

            Debug.Log(LogPrefix + "scenes=" + scenes.Count + " (from EditorBuildSettings.scenes, enabled only)");
            for (int i = 0; i < scenes.Count; i++)
            {
                Debug.Log(LogPrefix + "  scene[" + i + "]=" + scenes[i]);
            }
            if (!parametersOk || scenes.Count == 0)
            {
                Debug.LogError(LogPrefix + "refusing to build: no usable scene in EditorBuildSettings");
                return 1;
            }

            // ---- 3. output location + previous artifact (for a freshness proof) -------
            if (!Directory.Exists(outputDirectory))
            {
                Directory.CreateDirectory(outputDirectory);
            }
            if (File.Exists(outputPath))
            {
                Debug.LogError(LogPrefix + "refusing to overwrite an existing APK: " + outputPath);
                return 1;
            }

            Debug.Log(LogPrefix + "previous apk: none");
            AuditAndroidAudio(outputDirectory);

            // ---- 4. build ------------------------------------------------------------
            BuildPlayerOptions options = new BuildPlayerOptions();
            options.scenes = scenes.ToArray();
            options.locationPathName = outputPath;
            options.target = BuildTarget.Android;
            options.targetGroup = BuildTargetGroup.Android;
            options.options = BuildOptions.Development | BuildOptions.DetailedBuildReport;

            Debug.Log(LogPrefix + "BuildPipeline.BuildPlayer -> " + outputPath);
            BuildReport report = BuildPipeline.BuildPlayer(options);
            if (report == null)
            {
                Debug.LogError(LogPrefix + "BuildPipeline.BuildPlayer returned no BuildReport");
                return 1;
            }

            BuildSummary summary = report.summary;
            var packed = new SortedSet<string>(StringComparer.Ordinal);
            var audioBytes = new List<string>();
            foreach (var group in report.packedAssets)
                foreach (var item in group.contents)
                    if (!string.IsNullOrEmpty(item.sourceAssetPath))
                    {
                        packed.Add(item.sourceAssetPath);
                        if (item.sourceAssetPath.StartsWith("Assets/Resources/SnakeAudio/", StringComparison.Ordinal))
                            audioBytes.Add(item.sourceAssetPath + " serializedBytes=" + item.packedSize);
                    }
            File.WriteAllLines(Path.Combine(outputDirectory, "packed-assets.txt"), packed);
            File.WriteAllLines(Path.Combine(outputDirectory, "packed-snake-audio-bytes.txt"), audioBytes);
            Debug.Log(LogPrefix + "packed source paths=" + packed.Count);
            Debug.Log(LogPrefix + "BuildReport: result=" + summary.result
                      + " errors=" + summary.totalErrors
                      + " warnings=" + summary.totalWarnings
                      + " totalSize=" + summary.totalSize + " bytes (" + MegabyteText((long)summary.totalSize) + ")"
                      + " totalTime=" + summary.totalTime.TotalSeconds.ToString("F1") + "s"
                      + " steps=" + report.steps.Length
                      + " platform=" + summary.platform
                      + " outputPath=" + summary.outputPath);

            // ---- 5. artifact proof ---------------------------------------------------
            bool apkExists = File.Exists(outputPath);
            long apkBytes = 0;
            string apkTime = "n/a";
            if (apkExists)
            {
                FileInfo apk = new FileInfo(outputPath);
                apkBytes = apk.Length;
                apkTime = apk.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss");
            }
            Debug.Log(LogPrefix + "apk: path=" + outputPath
                      + " exists=" + apkExists
                      + " size=" + apkBytes + " bytes (" + MegabyteText(apkBytes) + ")"
                      + " mtime=" + apkTime);
            Debug.Log(LogPrefix + "elapsed=" + stopwatch.Elapsed.TotalSeconds.ToString("F1") + "s");

            bool success = summary.result == BuildResult.Succeeded && apkExists && apkBytes > 0;
            if (!success)
            {
                Debug.LogError(LogPrefix + "build did not produce a usable APK"
                               + " (result=" + summary.result + ", exists=" + apkExists + ", bytes=" + apkBytes + ")");
                return 1;
            }
            return 0;
        }

        private static void AuditAndroidAudio(string outputDirectory)
        {
            string[] names = { "MenuLoop", "ClassicLoop", "DemonLoop", "Pellet" };
            string[] expectations = File.ReadAllLines(Path.Combine(Directory.GetParent(Application.dataPath).FullName, "ProjectSettings/AndroidAudioAssets.tsv"));
            if (expectations.Length != names.Length) throw new InvalidOperationException("Missing mastered audio expectations");
            var report = new List<string>();
            for (int i = 0; i < names.Length; i++)
            {
                string file = "Assets/Resources/SnakeAudio/" + names[i] + ".wav";
                var importer = AssetImporter.GetAtPath(file) as AudioImporter;
                if (importer == null) throw new InvalidOperationException("Missing audio importer: " + file);
                AudioClipLoadType load = i < 3 ? AudioClipLoadType.Streaming : AudioClipLoadType.DecompressOnLoad;
                if (!importer.ContainsSampleSettingsOverride("Android"))
                {
                    // Let this exact editor serialize its platform key; older meta schemas are not portable.
                    var desired = importer.defaultSampleSettings;
                    desired.compressionFormat = AudioCompressionFormat.PCM;
                    desired.sampleRateSetting = AudioSampleRateSetting.PreserveSampleRate;
                    desired.loadType = load;
                    if (!importer.SetOverrideSampleSettings("Android", desired))
                        throw new InvalidOperationException("Cannot configure Android audio override: " + file);
                    importer.SaveAndReimport();
                }
                var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(file);
                if (clip == null || !importer.ContainsSampleSettingsOverride("Android"))
                    throw new InvalidOperationException("Missing configured Android audio clip: " + file + " clip=" + (clip != null));
                var s = importer.GetOverrideSampleSettings("Android");
                string[] expected = expectations[i].Split('\t');
                if (expected.Length != 5 || expected[0] != names[i]) throw new InvalidOperationException("Unexpected audio manifest order");
                int frames = int.Parse(expected[1], System.Globalization.CultureInfo.InvariantCulture);
                int channels = int.Parse(expected[2], System.Globalization.CultureInfo.InvariantCulture);
                int rate = int.Parse(expected[3], System.Globalization.CultureInfo.InvariantCulture);
                string sourceSha;
                using (var stream = File.OpenRead(file))
                using (var hasher = System.Security.Cryptography.SHA256.Create())
                    sourceSha = BitConverter.ToString(hasher.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
                if (s.compressionFormat != AudioCompressionFormat.PCM || s.loadType != load
                    || s.sampleRateSetting != AudioSampleRateSetting.PreserveSampleRate || importer.forceToMono
                    || clip.samples != frames || clip.frequency != rate || clip.channels != channels || clip.loadType != load
                    || sourceSha != expected[4])
                    throw new InvalidOperationException("Android audio format, sample-count or source hash drift: " + file);
                string line = names[i] + " rate=" + clip.frequency + " frames=" + clip.samples + " channels=" + clip.channels
                    + " format=" + s.compressionFormat + " load=" + clip.loadType + " duration=" + clip.length + " sourceSha256=" + sourceSha;
                report.Add(line);
                Debug.Log(LogPrefix + line);
            }
            File.WriteAllLines(Path.Combine(outputDirectory, "android-audio-import.txt"), report);
        }

        private static string MegabyteText(long bytes)
        {
            return (bytes / (1024.0 * 1024.0)).ToString("F2") + " MB";
        }
    }
}
#endif
