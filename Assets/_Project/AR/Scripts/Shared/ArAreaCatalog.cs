using System;
using System.Collections.Generic;
using UnityEngine;

namespace NightShiftJanitor.AR
{
    /// <summary>A trash spot of an AR area, in the area prefab's local space (metres, real scale).</summary>
    [Serializable]
    public sealed class ArTrashPoint
    {
        [Tooltip("Stable id. Points copied from the PC game keep the PC object's id so a later sync can clear it there.")]
        public string id;
        public Vector3 localPosition;
        [Tooltip("True when this spot is a real piece of trash in the PC game (Docker sync); false for AR-only trash.")]
        public bool fromPcGame;
        [Tooltip("Visual used for this spot; null uses the catalog default.")]
        public GameObject visual;
    }

    /// <summary>One tenth-floor zone that a QR board opens on the phone.</summary>
    [Serializable]
    public sealed class ArAreaDefinition
    {
        public string id;
        public string displayName;
        [Tooltip("tang-10 (tenth floor) or san-truong (schoolyard). A QR code only moves between zones of its group.")]
        public string group;
        [Tooltip("Baked mini map: the zone's meshes at real scale, origin on the floor at the zone centre.")]
        public GameObject prefab;
        [Tooltip("Walkable rectangle (local XZ, metres) the janitor stays inside.")]
        public Vector2 walkableSize = new Vector2(10f, 10f);
        public Vector3 janitorStart;
        [Tooltip("Where the area's origin is in MainScene (world space). Used to place the QR board in the PC game.")]
        public Vector3 worldOrigin;
        public List<ArTrashPoint> trash = new List<ArTrashPoint>();
    }

    /// <summary>
    /// All AR areas. Baked from MainScene by Night Shift > AR > Bake Area Catalog
    /// (Assets/_Project/AR/Editor/ArAreaBaker.cs); ids match the Adafruit light feeds.
    /// </summary>
    [CreateAssetMenu(menuName = "Night Shift/AR Area Catalog", fileName = "ArAreaCatalog")]
    public sealed class ArAreaCatalog : ScriptableObject
    {
        public List<ArAreaDefinition> areas = new List<ArAreaDefinition>();
        public GameObject defaultTrashVisual;

        public ArAreaDefinition Find(string id)
        {
            foreach (var area in areas)
                if (area != null && string.Equals(area.id, id, StringComparison.OrdinalIgnoreCase)) return area;
            return null;
        }
    }
}
