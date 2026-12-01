using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace IssView.EditorTools
{
    /// <summary>
    /// Makes the project ready on first open and builds the Quest APK.
    ///  - Scene: Assets/Scenes/Main.unity is created if it is missing (an empty scene; everything is built at run time
    ///    by Viewer.cs) and set as the only scene in the build list.
    ///  - Names: product name and Android package id are kept at "ISS View" / com.DefaultCompany.IssView.
    ///  - Menu: ISS View > Build Quest APK -> Build/IssView.apk (the result is also written to Logs/BuildResult.txt).
    ///  - Menu: ISS View > Build Windows -> Build/Windows/IssView.exe, the desktop version (keyboard and mouse).
    ///  - Menu: ISS View > Capture preview images -> Logs/cap_*.png (to check the scene without a headset).
    /// </summary>
    [InitializeOnLoad]
    public static class ProjectSetup
    {
        const string ScenePath = "Assets/Scenes/Main.unity";
        const string OutputApk = "Build/IssView.apk";
        const string ResultPath = "Logs/BuildResult.txt";
        const string BuildFlag = "Logs/BuildQuestRequest.flag";
        const string OutputExe = "Build/Windows/IssView.exe";
        const string WindowsFlag = "Logs/BuildWindowsRequest.flag";
        const string ProductName = "ISS View";
        const string PackageId = "com.DefaultCompany.IssView";

        static ProjectSetup()
        {
            EditorApplication.delayCall += () =>
            {
                EnsureScene();
                EnsureNames();
                RenderPipelineSetup.Ensure();
                if (File.Exists(BuildFlag) && EditorUserBuildSettings.activeBuildTarget == BuildTarget.Android)
                {
                    File.Delete(BuildFlag);
                    BuildQuest();
                }
                else if (File.Exists(WindowsFlag) && EditorUserBuildSettings.activeBuildTarget == BuildTarget.StandaloneWindows64)
                {
                    File.Delete(WindowsFlag);
                    BuildWindows();
                }
            };
        }

        /// <summary>Creates the scene file if it is missing and keeps it as the only scene in the build list.</summary>
        public static void EnsureScene()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            if (!File.Exists(ScenePath))
            {
                Directory.CreateDirectory("Assets/Scenes");
                UnityEngine.SceneManagement.Scene scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
                EditorSceneManager.SaveScene(scene, ScenePath);
                AssetDatabase.Refresh();
            }
            EditorBuildSettingsScene[] scenes = EditorBuildSettings.scenes;
            if (scenes.Length != 1 || scenes[0].path != ScenePath || !scenes[0].enabled)
                EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
        }

        /// <summary>Keeps the product name and the Android package id in sync with the project name.</summary>
        static void EnsureNames()
        {
            if (PlayerSettings.productName != ProductName) PlayerSettings.productName = ProductName;
            if (PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.Android) != PackageId)
                PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, PackageId);
        }

        static void WriteResult(string line)
        {
            Directory.CreateDirectory("Logs");
            File.WriteAllText(ResultPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + line + "\n");
            Debug.Log("ISS View: " + line);
        }

        /// <summary>
        /// A player cannot be built while the editor is still compiling scripts or importing assets (right after a
        /// script was changed or the platform was switched): Unity answers "Error building Player because scripts
        /// are compiling" and nothing is built. If that is the case this returns true and starts the build by itself
        /// as soon as the editor is ready. The flag file makes the build start again after a script reload too (the
        /// reload forgets the waiting callback; the class constructor finds the flag).
        /// </summary>
        static bool WaitForCompile(string flag, Action build, string name)
        {
            if (!EditorApplication.isCompiling && !EditorApplication.isUpdating) return false;
            Directory.CreateDirectory("Logs");
            File.WriteAllText(flag, "waiting for the scripts to compile");
            WriteResult(name + " waiting for the scripts to finish compiling; the build starts right after");
            EditorApplication.CallbackFunction wait = null;
            wait = () =>
            {
                if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;
                EditorApplication.update -= wait;
                if (!File.Exists(flag)) return;
                File.Delete(flag);
                build();
            };
            EditorApplication.update += wait;
            return true;
        }

        /// <summary>
        /// Builds the APK for Meta Quest 2 / 3 (Android, ARM64, IL2CPP, OpenXR). Requires the Android Build Support
        /// module. If the active platform is not Android it is switched first and the build starts by itself once the
        /// scripts have reloaded (the OpenXR settings can only be made for the active platform).
        /// </summary>
        [MenuItem("ISS View/Build Quest APK (Build folder)")]
        public static void BuildQuest()
        {
            try
            {
                EnsureScene();
                EnsureNames();
                if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
                {
                    Directory.CreateDirectory("Logs");
                    File.WriteAllText(BuildFlag, "platform switched, retry");
                    WriteResult("QUEST switching the platform to Android; the build starts right after");
                    if (!EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.Android, BuildTarget.Android))
                    {
                        File.Delete(BuildFlag);
                        WriteResult("QUEST could not switch to Android (is Android Build Support installed?)");
                        return;
                    }
                    EditorApplication.delayCall += () =>
                    {
                        if (!File.Exists(BuildFlag)) return;
                        File.Delete(BuildFlag);
                        BuildQuest();
                    };
                    return;
                }
                if (WaitForCompile(BuildFlag, BuildQuest, "QUEST")) return;
                string xr = QuestXrSetup.Configure();
                EditorUserBuildSettings.selectedBuildTargetGroup = BuildTargetGroup.Android;
                PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
                PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
                PlayerSettings.Android.forceInternetPermission = true;      // orbit data and Earth tiles are downloaded
                if ((int)PlayerSettings.Android.minSdkVersion < 29) PlayerSettings.Android.minSdkVersion = (AndroidSdkVersions)29;
                BuildPlayerOptions opts = new BuildPlayerOptions();
                opts.scenes = new[] { ScenePath };
                opts.locationPathName = OutputApk;
                opts.target = BuildTarget.Android;
                opts.targetGroup = BuildTargetGroup.Android;
                opts.options = BuildOptions.None;
                Directory.CreateDirectory("Build");
                BuildReport report = BuildPipeline.BuildPlayer(opts);
                BuildSummary s = report.summary;
                WriteResult("QUEST result=" + s.result + " errors=" + s.totalErrors + " warnings=" + s.totalWarnings
                    + " bytes=" + s.totalSize + " out=" + s.outputPath + " | XR: " + xr);
            }
            catch (Exception e)
            {
                WriteResult("QUEST exception " + e);
            }
        }

        /// <summary>
        /// Builds the desktop version for Windows (64 bit, Mono): Build/Windows/IssView.exe. It runs without a headset
        /// and is flown with keyboard and mouse (see the README). If the active platform is not Windows it is switched
        /// first and the build starts by itself once the scripts have reloaded.
        /// XR is not started in this build, so it never waits for a headset; the Quest build is not affected (the
        /// setting is kept per platform).
        /// </summary>
        [MenuItem("ISS View/Build Windows (Build folder)")]
        public static void BuildWindows()
        {
            try
            {
                EnsureScene();
                EnsureNames();
                if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.StandaloneWindows64)
                {
                    Directory.CreateDirectory("Logs");
                    File.WriteAllText(WindowsFlag, "platform switched, retry");
                    WriteResult("WINDOWS switching the platform to Windows; the build starts right after");
                    if (!EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.Standalone, BuildTarget.StandaloneWindows64))
                    {
                        File.Delete(WindowsFlag);
                        WriteResult("WINDOWS could not switch to Windows (is Windows Build Support installed?)");
                        return;
                    }
                    EditorApplication.delayCall += () =>
                    {
                        if (!File.Exists(WindowsFlag)) return;
                        File.Delete(WindowsFlag);
                        BuildWindows();
                    };
                    return;
                }
                if (WaitForCompile(WindowsFlag, BuildWindows, "WINDOWS")) return;
                string xr = QuestXrSetup.DisableOnDesktop();
                EditorUserBuildSettings.selectedBuildTargetGroup = BuildTargetGroup.Standalone;
                PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);
                PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Standalone, PackageId);
                PlayerSettings.fullScreenMode = FullScreenMode.FullScreenWindow;
                PlayerSettings.runInBackground = true;
                BuildPlayerOptions opts = new BuildPlayerOptions();
                opts.scenes = new[] { ScenePath };
                opts.locationPathName = OutputExe;
                opts.target = BuildTarget.StandaloneWindows64;
                opts.targetGroup = BuildTargetGroup.Standalone;
                opts.options = BuildOptions.None;
                Directory.CreateDirectory(Path.GetDirectoryName(OutputExe));
                BuildReport report = BuildPipeline.BuildPlayer(opts);
                BuildSummary s = report.summary;
                // Unity copies the .exe unchanged from its own files (the program itself is in the _Data folder), so
                // its date would stay that of the first build: stamp it, so that the file shows when it was last built.
                if (s.result == BuildResult.Succeeded && File.Exists(OutputExe))
                {
                    try { File.SetLastWriteTime(OutputExe, DateTime.Now); } catch (Exception) { }
                }
                WriteResult("WINDOWS result=" + s.result + " errors=" + s.totalErrors + " warnings=" + s.totalWarnings
                    + " bytes=" + s.totalSize + " out=" + s.outputPath + " | XR: " + xr);
            }
            catch (Exception e)
            {
                WriteResult("WINDOWS exception " + e);
            }
        }

        /// <summary>
        /// Builds the scene without entering play mode and renders it from several view directions (Logs/cap_*.png).
        /// It replaces the open scene with an empty one, so the menu asks about unsaved changes first.
        /// </summary>
        [MenuItem("ISS View/Capture preview images (Logs folder)")]
        static void MenuCapture()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            Capture();
            EnsureScene();
            if (File.Exists(ScenePath)) EditorSceneManager.OpenScene(ScenePath);
        }

        /// <summary>
        /// Command line test: -buildTarget Android -executeMethod IssView.EditorTools.ProjectSetup.BatchConfigureXr
        /// Runs only the OpenXR setup and writes what happened to Logs/xr_result.txt.
        /// </summary>
        public static void BatchConfigureXr()
        {
            string result;
            try { result = QuestXrSetup.Configure(); }
            catch (Exception e) { result = "exception " + e; }
            Directory.CreateDirectory("Logs");
            File.WriteAllText("Logs/xr_result.txt", result + System.Environment.NewLine);
        }

        /// <summary>Command line: -executeMethod IssView.EditorTools.ProjectSetup.BatchCapture</summary>
        public static void BatchCapture()
        {
            EnsureScene();
            Capture();
        }

        static void Capture()
        {
            string log = "";
            GameObject go = null;
            try
            {
                Directory.CreateDirectory("Logs");
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                go = new GameObject("IssViewer");
                Viewer w = go.AddComponent<Viewer>();
                w.Build();
                OrbitScene scene = w.Scene;
                // Web requests do not advance outside play mode, so the orbit data and the missing tiles are
                // downloaded here, synchronously.
                using (System.Net.WebClient wc = new System.Net.WebClient())
                {
                    wc.Headers.Add("User-Agent", "IssView/0.1");
                    // Orbit data: a fresh cache first (the servers block clients that ask too often), then each source in turn.
                    bool haveTle = scene.IsRealPosition && File.Exists(OrbitScene.TlePath)
                                   && (DateTime.UtcNow - File.GetLastWriteTimeUtc(OrbitScene.TlePath)).TotalHours < OrbitScene.TleFreshHours;
                    log += "TLE: " + (haveTle ? "fresh cache" : "") ;
                    for (int i = 0; i < OrbitScene.TleUrls.Length && !haveTle; i++)
                    {
                        try
                        {
                            string tle = wc.DownloadString(OrbitScene.TleUrls[i]);
                            if (scene.SetTle(tle.Split('\n'), "downloaded"))
                            {
                                haveTle = true;
                                Directory.CreateDirectory(Path.GetDirectoryName(OrbitScene.TlePath));
                                File.WriteAllText(OrbitScene.TlePath, tle);
                                log += "source " + (i + 1) + " ok";
                            }
                        }
                        catch (Exception e) { log += "source " + (i + 1) + " failed (" + e.Message + ") "; }
                    }
                    log += haveTle ? "\n" : " -> SAMPLE ORBIT\n";

                    // Optional test: set IssView_CAPTURE_LAT / _LON to capture the first daytime pass near that place
                    // within the next 10 days, e.g. to check that the globe is oriented correctly.
                    OrbitScene.DebugTimeOffsetSeconds = 0;
                    double tLat, tLon;
                    Tle tl = scene.CurrentTle;
                    if (tl != null
                        && double.TryParse(Environment.GetEnvironmentVariable("ISSVIEW_CAPTURE_LAT"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out tLat)
                        && double.TryParse(Environment.GetEnvironmentVariable("ISSVIEW_CAPTURE_LON"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out tLon))
                    {
                        double jd0 = Astro.JulianDate(DateTime.UtcNow);
                        V3d place = Astro.DirFromLatLon(tLat, tLon);
                        for (double off = 0; off < 10 * 86400.0; off += 20.0)
                        {
                            double jd = jd0 + off / 86400.0, gm = Astro.Gmst(jd);
                            V3d r = Astro.EciToEcef(Astro.SatEci(tl, jd), gm);
                            if (Astro.GroundDistanceKm(r, place) > 400.0) continue;
                            if (V3d.Dot(Astro.EciToEcef(Astro.SunEci(jd), gm), place) < 0.25) continue;
                            OrbitScene.DebugTimeOffsetSeconds = off;
                            log += "test pass: " + (off / 3600.0).ToString("F2") + " hours from now\n";
                            break;
                        }
                    }
                    // Optional test: ISSVIEW_CAPTURE_ALT = height in km to capture from (e.g. 3 to check the low flight).
                    double tAlt;
                    if (double.TryParse(Environment.GetEnvironmentVariable("ISSVIEW_CAPTURE_ALT"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out tAlt))
                    {
                        w.Tick(0.001f);
                        scene.AltitudeOffsetKm = tAlt - scene.HeightKm;
                        // ISSVIEW_CAPTURE_ALONG = km to move ahead along the ground track first (to get over land).
                        double tAlong;
                        if (double.TryParse(Environment.GetEnvironmentVariable("ISSVIEW_CAPTURE_ALONG"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out tAlong))
                            scene.AlongTrackKm = tAlong;
                        log += "test height: " + tAlt.ToString("F1") + " km\n";
                    }
                    // Fetch what is missing, then load from disk; repeat because the station keeps moving meanwhile.
                    for (int round = 0; round < 6; round++)
                    {
                        w.Tick(1.1f);
                        List<KeyValuePair<string, string>> missing = scene.MissingTiles();
                        int got = 0;
                        for (int i = 0; i < missing.Count; i++)
                        {
                            try
                            {
                                Directory.CreateDirectory(Path.GetDirectoryName(missing[i].Value));
                                wc.DownloadFile(missing[i].Key, missing[i].Value);
                                got++;
                            }
                            catch (Exception) { }
                        }
                        log += "tiles: " + missing.Count + " missing, " + got + " downloaded\n";
                        for (int i = 0; i < 400 && scene.TilesPending > 0; i++) w.Tick(0.001f);
                        if (scene.TilesPending == 0) break;
                    }
                }
                log += "tiles shown: " + scene.TilesShown + ", pending: " + scene.TilesPending + "\n";
                log += scene.TileSummary() + "\n";
                log += "position: lat " + scene.LatitudeDeg.ToString("F2") + " lon " + scene.LongitudeDeg.ToString("F2") + " alt "
                       + scene.AltitudeKm.ToString("F1") + " km, speed " + scene.OrbitalSpeedKmS.ToString("F3") + " km/s, sunlit " + scene.InSunlight + "\n";
                Camera cam = w.Camera;
                const int width = 1600, height = 1000;
                RenderTexture rt = new RenderTexture(width, height, 24);
                Texture2D tex = new Texture2D(width, height, TextureFormat.RGB24, false);
                cam.targetTexture = rt;
                cam.fieldOfView = 90f;
                // The last two look at the sky with celestial north up: the Moon, and Orion (to check that the sky map
                // is the right way round: Betelgeuse upper left, Rigel lower right, Sirius further down on the left).
                Vector3 north = scene.SkyDirection(0.0, 90.0);
                string[] names = { "forward", "forward_down", "down", "right_down", "back_down", "sun", "moon", "orion" };
                Quaternion[] rots =
                {
                    Quaternion.Euler(0f, 0f, 0f), Quaternion.Euler(35f, 0f, 0f), Quaternion.Euler(80f, 0f, 0f), Quaternion.Euler(40f, 90f, 0f),
                    Quaternion.Euler(40f, 180f, 0f), Quaternion.LookRotation(scene.SunDirection), Quaternion.LookRotation(scene.MoonDirection, north),
                    Quaternion.LookRotation(scene.SkyDirection(84.0, -3.0), north),
                };
                for (int i = 0; i < names.Length; i++)
                {
                    cam.fieldOfView = i == 6 ? 6f : i == 7 ? 50f : i == 5 ? 40f : 90f;
                    cam.transform.localPosition = Vector3.zero;
                    cam.transform.localRotation = rots[i];
                    w.Tick(0.001f);
                    cam.Render();
                    RenderTexture.active = rt;
                    tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                    tex.Apply();
                    RenderTexture.active = null;
                    string path = "Logs/cap_" + names[i] + ".png";
                    File.WriteAllBytes(path, tex.EncodeToPNG());
                    log += path + "\n";
                }
                cam.targetTexture = null;
                UnityEngine.Object.DestroyImmediate(rt);
                UnityEngine.Object.DestroyImmediate(tex);
                File.WriteAllText("Logs/cap_result.txt", DateTime.Now.ToString("HH:mm:ss") + " done\n" + log);
            }
            catch (Exception e)
            {
                File.WriteAllText("Logs/cap_result.txt", DateTime.Now.ToString("HH:mm:ss") + " error " + e + "\n" + log);
            }
            finally
            {
                OrbitScene.DebugTimeOffsetSeconds = 0;
                if (go != null) UnityEngine.Object.DestroyImmediate(go);
            }
        }
    }
}
