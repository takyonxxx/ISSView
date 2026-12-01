using UnityEditor;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEditor.XR.OpenXR.Features;
using UnityEngine;
using UnityEngine.XR.Management;
using UnityEngine.XR.OpenXR.Features;

namespace IssView.EditorTools
{
    /// <summary>
    /// Sets up XR (OpenXR) for Android from code, so nothing has to be ticked by hand in
    /// Project Settings > XR Plug-in Management.
    /// It assigns the OpenXR loader to Android, starts XR at launch and enables "Meta Quest Support" (this marks the
    /// app as immersive VR; without it the APK opens as a flat window in the headset) and the Oculus Touch controller
    /// profile (thumbsticks).
    /// </summary>
    public static class QuestXrSetup
    {
        const string LoaderType = "UnityEngine.XR.OpenXR.OpenXRLoader";
        const string SettingsPath = "Assets/XR/XRGeneralSettingsPerBuildTarget.asset";
        const string OpenXrSettingsPath = "Assets/XR/Settings/OpenXR Package Settings.asset";

        static readonly string[] QuestFeatures =
        {
            "com.unity.openxr.feature.metaquest",                       // Meta Quest Support
            "com.unity.openxr.feature.input.oculustouch",               // Oculus Touch Controller Profile
        };

        /// <summary>
        /// Desktop (Standalone) builds must not start XR: the app would look for a headset on a PC that has an OpenXR
        /// runtime. Switches "Initialize XR on Startup" off for Standalone if such settings exist; the Android (Quest)
        /// settings are separate and stay as they are. Returns a line for the build log.
        /// </summary>
        public static string DisableOnDesktop()
        {
            XRGeneralSettingsPerBuildTarget per = AssetDatabase.LoadAssetAtPath<XRGeneralSettingsPerBuildTarget>(SettingsPath);
            if (per == null) return "no XR settings";
            XRGeneralSettings settings = per.SettingsForBuildTarget(BuildTargetGroup.Standalone);
            if (settings == null) return "no XR settings for Standalone";
            if (!settings.InitManagerOnStart) return "XR start-up already off for Standalone";
            settings.InitManagerOnStart = false;
            EditorUtility.SetDirty(settings);
            EditorUtility.SetDirty(per);
            AssetDatabase.SaveAssets();
            return "XR start-up switched off for Standalone";
        }

        /// <summary>Configures OpenXR for Quest and returns a short description of what was done.</summary>
        public static string Configure()
        {
            const BuildTargetGroup group = BuildTargetGroup.Android;
            XRGeneralSettingsPerBuildTarget per;
            if (!EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.settingsKey, out per) || per == null)
            {
                per = AssetDatabase.LoadAssetAtPath<XRGeneralSettingsPerBuildTarget>(SettingsPath);
                if (per == null)
                {
                    if (!AssetDatabase.IsValidFolder("Assets/XR")) AssetDatabase.CreateFolder("Assets", "XR");
                    per = ScriptableObject.CreateInstance<XRGeneralSettingsPerBuildTarget>();
                    AssetDatabase.CreateAsset(per, SettingsPath);
                }
                EditorBuildSettings.AddConfigObject(XRGeneralSettings.settingsKey, per, true);
            }
            if (!per.HasSettingsForBuildTarget(group)) per.CreateDefaultSettingsForBuildTarget(group);
            if (!per.HasManagerSettingsForBuildTarget(group)) per.CreateDefaultManagerSettingsForBuildTarget(group);
            XRGeneralSettings settings = per.SettingsForBuildTarget(group);
            XRManagerSettings manager = per.ManagerSettingsForBuildTarget(group);
            if (settings == null || manager == null) return "XR settings could not be created";

            bool assigned = XRPackageMetadataStore.AssignLoader(manager, LoaderType, group);
            settings.InitManagerOnStart = true;
            string note = "";
            try
            {
                FeatureHelpers.RefreshFeatures(group);
            }
            catch (System.NullReferenceException)
            {
                // The OpenXR settings asset can hold features of a package that has since been removed (this project
                // used XR Hands at first). Their scripts are missing, the entries are null and the OpenXR package
                // throws on them. The asset is generated, so it is deleted and rebuilt from the installed packages.
                AssetDatabase.DeleteAsset(OpenXrSettingsPath);
                AssetDatabase.Refresh();
                FeatureHelpers.RefreshFeatures(group);
                note = " (stale OpenXR settings were rebuilt)";
            }
            OpenXRFeature[] features = FeatureHelpers.GetFeaturesWithIdsForBuildTarget(group, QuestFeatures);
            int on = 0;
            for (int i = 0; i < features.Length; i++)
            {
                if (features[i] == null) continue;
                features[i].enabled = true;
                EditorUtility.SetDirty(features[i]);
                on++;
            }
            // Meta's recommendation for the Quest (the build warns otherwise): wait for the frame before reading the
            // controllers, so that the input is as fresh as possible.
            UnityEngine.XR.OpenXR.OpenXRSettings xrSettings = UnityEngine.XR.OpenXR.OpenXRSettings.GetSettingsForBuildTargetGroup(group);
            if (xrSettings != null && xrSettings.latencyOptimization != UnityEngine.XR.OpenXR.OpenXRSettings.LatencyOptimization.PrioritizeInputPolling)
            {
                xrSettings.latencyOptimization = UnityEngine.XR.OpenXR.OpenXRSettings.LatencyOptimization.PrioritizeInputPolling;
                EditorUtility.SetDirty(xrSettings);
            }
            EditorUtility.SetDirty(settings);
            EditorUtility.SetDirty(manager);
            EditorUtility.SetDirty(per);
            AssetDatabase.SaveAssets();
            return "OpenXR loader " + (assigned ? "assigned" : "NOT assigned") + ", " + on + " / " + QuestFeatures.Length
                   + " features enabled, active loaders " + manager.activeLoaders.Count + note;
        }
    }
}
