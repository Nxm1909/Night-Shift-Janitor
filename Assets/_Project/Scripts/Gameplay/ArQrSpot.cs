using UnityEngine;

namespace NightShiftJanitor.Gameplay
{
    /// <summary>
    /// A hand-picked place where an AR QR code may appear. The transform is the code's pose: position on the surface,
    /// +Z pointing into the surface. Every shift ArQrBoard picks one spot of its group at random.
    /// Add spots with Night Shift > AR > Add QR Spot at Scene View Centre, then move them freely.
    /// </summary>
    public sealed class ArQrSpot : MonoBehaviour
    {
        [Tooltip("AR zone this spot belongs to (ArAreaCatalog id): the phone opens this zone's mini map.")]
        public string areaId;
        [Tooltip("tang-10 or san-truong.")]
        public string group;

        private void OnDrawGizmos()
        {
            Gizmos.color = new Color(0.2f, 1f, 0.55f, 0.9f);
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.DrawWireCube(Vector3.zero, new Vector3(0.3f, 0.3f, 0.01f));
            Gizmos.DrawLine(Vector3.zero, Vector3.back * 0.25f);   // points out of the surface
        }
    }
}
