using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace IssView.EditorTools
{
    /// <summary>
    /// Keeps the project on the Universal Render Pipeline (the Built-In Render Pipeline is deprecated from Unity 6.5).
    /// On first open the pipeline asset and its renderer are created in Assets/Settings and set as the default
    /// pipeline in the graphics settings; nothing has to be set by hand.
    /// The shaders in Resources/IssView are plain unlit single-pass shaders, which URP draws as they are.
    /// </summary>
    [InitializeOnLoad]
    public static class RenderPipelineSetup
    {
        const string Folder = "Assets/Settings";
        const string RendererPath = Folder + "/IssViewRenderer.asset";
        const string PipelinePath = Folder + "/IssViewPipeline.asset";
        const string UrpPackage = "Packages/com.unity.render-pipelines.universal";

        static RenderPipelineSetup()
        {
            EditorApplication.delayCall += Ensure;
        }

        /// <summary>Creates the URP assets if they are missing and makes them the default render pipeline.</summary>
        public static void Ensure()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            UniversalRenderPipelineAsset pipeline = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(PipelinePath);
            if (pipeline == null)
            {
                if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets", "Settings");
                UniversalRendererData renderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(RendererPath);
                if (renderer == null)
                {
                    renderer = ScriptableObject.CreateInstance<UniversalRendererData>();
                    AssetDatabase.CreateAsset(renderer, RendererPath);
                    ReloadResources(renderer);
                    EditorUtility.SetDirty(renderer);
                }
                pipeline = UniversalRenderPipelineAsset.Create(renderer);
                // The scene is unlit and has no post-processing: keep the pipeline as light as possible (Quest).
                pipeline.supportsHDR = false;
                pipeline.msaaSampleCount = 2;
                pipeline.supportsCameraDepthTexture = false;
                pipeline.supportsCameraOpaqueTexture = false;
                pipeline.shadowDistance = 0f;
                AssetDatabase.CreateAsset(pipeline, PipelinePath);
                AssetDatabase.SaveAssets();
                Debug.Log("ISS View: Universal Render Pipeline assets created in " + Folder);
            }
            if (GraphicsSettings.defaultRenderPipeline != pipeline)
            {
                GraphicsSettings.defaultRenderPipeline = pipeline;
                AssetDatabase.SaveAssets();
                Debug.Log("ISS View: default render pipeline set to " + PipelinePath);
            }
        }

        /// <summary>Fills the renderer's references to the resources shipped in the URP package (called by name, as
        /// the helper has moved between Unity versions; a renderer made in the editor fills them by itself too).</summary>
        static void ReloadResources(Object target)
        {
            try
            {
                System.Type t = typeof(VolumeProfile).Assembly.GetType("UnityEngine.Rendering.ResourceReloader");
                System.Reflection.MethodInfo m = t == null ? null : t.GetMethod("ReloadAllNullIn",
                    System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                if (m != null) m.Invoke(null, new object[] { target, UrpPackage });
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("ISS View: could not reload the URP renderer resources: " + e.Message);
            }
        }
    }
}
