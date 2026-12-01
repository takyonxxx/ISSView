using CesiumForUnity;
using UnityEditor;

namespace IssView.EditorTools
{
    /// <summary>
    /// The Google 3D tiles are created from code at run time (see GoogleTiles.cs); Cesium then looks for its server
    /// settings in Resources (CesiumSettings/Resources/CesiumIonServers/ion.cesium.com). Asking for the default server
    /// in the editor creates that asset if it is missing, so that it is there in every build.
    /// </summary>
    [InitializeOnLoad]
    public static class CesiumSetup
    {
        static CesiumSetup()
        {
            EditorApplication.delayCall += () =>
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode) return;
                CesiumIonServer server = CesiumIonServer.defaultServer;
                if (server == null) UnityEngine.Debug.LogWarning("ISS View: the Cesium ion server settings could not be created.");
            };
        }
    }
}
