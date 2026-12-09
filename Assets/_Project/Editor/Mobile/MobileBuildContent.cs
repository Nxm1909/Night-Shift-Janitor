using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Video;

namespace NightShiftJanitor.Editor.Mobile
{
    /// <summary>
    /// Android game build only, while MainScene is built (the scene file and the PC build are untouched):
    /// - the intro films use the mobile encodes in Video/Mobile (same 1080p and frame count, x264 CRF 23:
    ///   26 MB instead of 52 MB each, SSIM 0.989 against the originals);
    /// - the PC-only features (hand sigil, the AR task's Docker sync, Adafruit bridge) are switched off and their asset
    ///   references cleared, so the webcam sigil assets stay out of the APK. The AR QR codes stay: in the mobile game
    ///   they open the AR minigame (its scene, models and area maps come with the AR scene in the build).
    ///   MobileFeatureGate switches the same components off at runtime.
    /// </summary>
    public sealed class MobileBuildContent : IProcessSceneWithReport
    {
        public int callbackOrder => -10;   // before MobileStaticBatching

        private const string GameScene = "Assets/Scenes/MainScene.unity";
        private const string MobileVideoFolder = "Assets/_Project/Video/Mobile/";

        /// <summary>Gameplay types that only exist on PC; their asset references are dropped from the Android build.</summary>
        private static readonly HashSet<string> PcOnlyTypes = new HashSet<string>
        {
            "WebcamHandTracker", "HandSigilWall", "ArSyncHost", "AdafruitLightBridge",
        };

        public void OnProcessScene(Scene scene, BuildReport report)
        {
            if (report == null || report.summary.platform != BuildTarget.Android || scene.path != GameScene) return;
            int videos = 0, cleared = 0, disabled = 0;
            foreach (GameObject root in scene.GetRootGameObjects())
            foreach (MonoBehaviour behaviour in root.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (behaviour == null) continue;
                videos += SwapVideos(behaviour);
                if (!PcOnlyTypes.Contains(behaviour.GetType().Name)) continue;
                behaviour.enabled = false;
                disabled++;
                cleared += ClearAssetReferences(behaviour);
            }
            Debug.Log($"[Mobile] Android content: {videos} intro films swapped to mobile encodes, {disabled} PC-only " +
                      $"components off, {cleared} asset references dropped.");
        }

        /// <summary>Any VideoClip field pointing at Video/X.mp4 is pointed at Video/Mobile/X_Mobile.mp4 when it exists.</summary>
        private static int SwapVideos(MonoBehaviour behaviour)
        {
            int swapped = 0;
            var so = new SerializedObject(behaviour);
            SerializedProperty property = so.GetIterator();
            while (property.Next(true))
            {
                if (property.propertyType != SerializedPropertyType.ObjectReference) continue;
                if (property.objectReferenceValue is not VideoClip clip) continue;
                string path = AssetDatabase.GetAssetPath(clip);
                string mobilePath = MobileVideoFolder + System.IO.Path.GetFileNameWithoutExtension(path) + "_Mobile.mp4";
                var mobile = AssetDatabase.LoadAssetAtPath<VideoClip>(mobilePath);
                if (mobile == null || mobile == clip) continue;
                property.objectReferenceValue = mobile;
                swapped++;
            }
            if (swapped > 0) so.ApplyModifiedPropertiesWithoutUndo();
            return swapped;
        }

        /// <summary>Clears references to project assets (models, catalogs, textures); scene object links stay.</summary>
        private static int ClearAssetReferences(MonoBehaviour behaviour)
        {
            int cleared = 0;
            var so = new SerializedObject(behaviour);
            SerializedProperty property = so.GetIterator();
            while (property.Next(true))
            {
                if (property.propertyType != SerializedPropertyType.ObjectReference || property.name == "m_Script") continue;
                Object value = property.objectReferenceValue;
                if (value == null || !EditorUtility.IsPersistent(value)) continue;
                property.objectReferenceValue = null;
                cleared++;
            }
            if (cleared > 0) so.ApplyModifiedPropertiesWithoutUndo();
            return cleared;
        }
    }
}
