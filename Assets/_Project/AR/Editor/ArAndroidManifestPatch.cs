using System.IO;
using System.Xml;
using UnityEditor.Android;

namespace NightShiftJanitor.AR.EditorTools
{
    /// <summary>
    /// Adds the VIBRATE permission to the generated Android manifest: the AR app buzzes when a QR code is read and when
    /// a trash spot is cleaned (ArMinigameController.Vibrate calls the Android Vibrator service directly).
    /// </summary>
    sealed class ArAndroidManifestPatch : IPostGenerateGradleAndroidProject
    {
        const string AndroidNs = "http://schemas.android.com/apk/res/android";
        static readonly string[] Permissions = { "android.permission.VIBRATE" };

        public int callbackOrder => 0;

        public void OnPostGenerateGradleAndroidProject(string path)
        {
            string manifestPath = Path.Combine(path, "src", "main", "AndroidManifest.xml");
            if (!File.Exists(manifestPath)) return;
            var document = new XmlDocument();
            document.Load(manifestPath);
            var manifest = document.DocumentElement;
            if (manifest == null) return;
            bool changed = false;
            foreach (string permission in Permissions)
            {
                bool present = false;
                foreach (XmlElement element in manifest.GetElementsByTagName("uses-permission"))
                    if (element.GetAttribute("name", AndroidNs) == permission) present = true;
                if (present) continue;
                var node = document.CreateElement("uses-permission");
                node.SetAttribute("name", AndroidNs, permission);
                manifest.PrependChild(node);
                changed = true;
            }
            if (changed) document.Save(manifestPath);
        }
    }
}
