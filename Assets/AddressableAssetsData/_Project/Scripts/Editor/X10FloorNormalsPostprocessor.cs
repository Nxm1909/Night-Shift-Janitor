using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace NightShiftJanitor.Editor
{
    public sealed class X10FloorNormalsPostprocessor : AssetPostprocessor
    {
        private const string ModelPath = "Assets/AddressableAssetsData/_Project/Prefabs/Buidlings/Map_X10/Map_X10.fbx";

        public override uint GetVersion() => 1;

        private void OnPostprocessModel(GameObject model)
        {
            if (!string.Equals(assetPath, ModelPath, StringComparison.Ordinal)) return;

            var corrected = new HashSet<Mesh>();
            foreach (var filter in model.GetComponentsInChildren<MeshFilter>(true))
            {
                if (!filter.name.StartsWith("Floor", StringComparison.OrdinalIgnoreCase)) continue;
                Mesh mesh = filter.sharedMesh;
                if (mesh == null || !corrected.Add(mesh)) continue;

                // The FBX smooths the thin floor slabs across their top and side faces.
                // Recalculate the walkable surface normals without changing the
                // floor geometry or the imported normals of other model meshes.
                mesh.RecalculateNormals();
                mesh.RecalculateTangents();
            }
        }
    }
}
