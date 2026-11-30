using UnityEditor;
using UnityEngine;

namespace IssView.EditorTools
{
    /// <summary>
    /// Import settings for the sky and Moon maps in Resources/IssView: full size (the sky map is 8192 x 4096; Unity's
    /// default limit is 2048), mip maps, wrapping in longitude only, ASTC on the headset.
    /// </summary>
    public class SkyTextureImport : AssetPostprocessor
    {
        void OnPreprocessTexture()
        {
            if (!assetPath.Replace('\\', '/').Contains("Resources/IssView/")) return;
            TextureImporter ti = (TextureImporter)assetImporter;
            ti.maxTextureSize = 8192;
            ti.npotScale = TextureImporterNPOTScale.None;
            ti.mipmapEnabled = true;
            ti.sRGBTexture = true;
            ti.wrapModeU = TextureWrapMode.Repeat;
            ti.wrapModeV = TextureWrapMode.Clamp;
            ti.filterMode = FilterMode.Trilinear;
            ti.anisoLevel = 4;
            ti.textureCompression = TextureImporterCompression.CompressedHQ;
            TextureImporterPlatformSettings a = ti.GetPlatformTextureSettings("Android");
            a.overridden = true;
            a.maxTextureSize = 8192;
            a.format = TextureImporterFormat.ASTC_6x6;
            ti.SetPlatformTextureSettings(a);
        }
    }
}
