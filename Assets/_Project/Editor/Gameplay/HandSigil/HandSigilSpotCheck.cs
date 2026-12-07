using System.Collections.Generic;
using NightShiftJanitor.Gameplay.HandSigil;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Editor
{
    /// <summary>
    /// Which ArQrSpot places can really show the hand sigil (and the AR QR code, which uses the same spots), and a fix
    /// for the spots placed facing the wrong way or too high. Works in Edit mode; the fix is undoable and marks the
    /// scene changed. The last report is also written to Temp/HandSigilSpotCheck.txt.
    /// </summary>
    static class HandSigilSpotCheck
    {
        const string Root = "Tools/Night Shift Janitor/Hand Sigil/";

        [MenuItem(Root + "Check Sigil Spots")]
        static void Check()
        {
            HandSigilWall wall = Wall();
            if (wall != null) Log(wall.CheckAllSpots(), wall);
        }

        [MenuItem(Root + "Fix Sigil Spots")]
        static void Fix()
        {
            HandSigilWall wall = Wall();
            if (wall == null) return;
            var fixes = new List<KeyValuePair<ArQrSpot, Pose>>();
            wall.CheckAllSpots(fixes);
            if (fixes.Count == 0)
            {
                Log("[Hand sigil] No spot needs turning or moving down.\n" + wall.CheckAllSpots(), wall);
                return;
            }
            foreach (var pair in fixes)
            {
                Transform spot = pair.Key.transform;
                Undo.RecordObject(spot, "Fix sigil spots");
                Vector3 from = spot.position;
                spot.SetPositionAndRotation(pair.Value.position, pair.Value.rotation);
                EditorSceneManager.MarkSceneDirty(spot.gameObject.scene);
                Debug.Log($"[Hand sigil] Fixed '{pair.Key.name}': {from} -> {spot.position}, facing {spot.forward}.", pair.Key);
            }
            Log($"[Hand sigil] Fixed {fixes.Count} spot(s). Save the scene to keep it.\n{wall.CheckAllSpots()}", wall);
        }

        [MenuItem(Root + "Fix Sigil Spots", true)]
        static bool CanFix() => !Application.isPlaying;

        static void Log(string report, Object context)
        {
            Debug.Log(report, context);
            try { System.IO.File.WriteAllText(System.IO.Path.Combine("Temp", "HandSigilSpotCheck.txt"), report); }
            catch (System.Exception) { /* the log line is enough */ }
        }

        static HandSigilWall Wall()
        {
            var wall = Object.FindFirstObjectByType<HandSigilWall>(FindObjectsInactive.Include);
            if (wall == null) Debug.LogWarning("[Hand sigil] No HandSigilWall in the open scenes.");
            return wall;
        }
    }
}
