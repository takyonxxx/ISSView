#if UNITY_ANDROID
using System.IO;
using UnityEditor.Android;

namespace IssView.EditorTools
{
    /// <summary>
    /// Adds the "boundaryless app" feature to the Android manifest of the build, so the headset does not draw its
    /// room boundary (Guardian grid) while this app is running. The view is seated and you do not walk around, so the
    /// grid only gets in the way of the Earth. Use it seated, with free space around you.
    /// This class only exists while the active platform is Android; the build script switches to Android first.
    /// </summary>
    class QuestManifest : IPostGenerateGradleAndroidProject
    {
        const string Feature = "com.oculus.feature.BOUNDARYLESS_APP";

        public int callbackOrder { get { return 10000; } }

        public void OnPostGenerateGradleAndroidProject(string path)
        {
            string file = Path.Combine(path, "src/main/AndroidManifest.xml");
            if (!File.Exists(file)) return;
            string xml = File.ReadAllText(file);
            if (xml.Contains(Feature)) return;
            int at = xml.LastIndexOf("</manifest>");
            if (at < 0) return;
            xml = xml.Substring(0, at) + "  <uses-feature android:name=\"" + Feature + "\" android:required=\"true\" />\n" + xml.Substring(at);
            File.WriteAllText(file, xml);
        }
    }
}
#endif
