using System;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace NightShiftJanitor.Editor
{
    public sealed class X10FloorNormalsTests
    {
        [Test]
        public void ImportedFloorTopNormalsFaceUp()
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/AddressableAssetsData/_Project/Prefabs/Buidlings/Map_X10/Map_X10.fbx");
            Assert.That(model, Is.Not.Null);
            int checkedFloors = 0;

            foreach (var filter in model.GetComponentsInChildren<MeshFilter>(true))
            {
                if (!filter.name.StartsWith("Floor", StringComparison.OrdinalIgnoreCase)) continue;
                checkedFloors++;
                var mesh = filter.sharedMesh;
                Vector3[] vertices = mesh.vertices;
                Vector3[] normals = mesh.normals;
                int[] triangles = mesh.triangles;
                int checkedFaces = 0;
                for (int i = 0; i < triangles.Length; i += 3)
                {
                    int a = triangles[i], b = triangles[i + 1], c = triangles[i + 2];
                    Vector3 p = filter.transform.TransformPoint(vertices[a]);
                    Vector3 face = Vector3.Cross(filter.transform.TransformPoint(vertices[b]) - p,
                        filter.transform.TransformPoint(vertices[c]) - p).normalized;
                    if (face.y < 0.9f) continue;
                    checkedFaces++;
                    foreach (int vertex in new[] { a, b, c })
                    {
                        Vector3 normal = filter.transform.worldToLocalMatrix.transpose.MultiplyVector(normals[vertex]).normalized;
                        Assert.That(Vector3.Dot(normal, face), Is.GreaterThan(0.999f),
                            $"{filter.name}, triangle {i / 3}: walkable floor normals must face up.");
                    }
                }
                Assert.That(checkedFaces, Is.GreaterThan(0), $"{filter.name} must have a walkable top face.");
            }

            Assert.That(checkedFloors, Is.GreaterThan(0));
        }
    }
}
