using NUnit.Framework;
using UnityEngine;

namespace NightShiftJanitor.AR.EditorTools
{
    /// <summary>Map on the QR code: 3D location of the code from several camera poses, and the map pose next to it.</summary>
    public sealed class ArQrLocateTests
    {
        static readonly Vector2 Focal = new Vector2(500f, 500f);
        static readonly Vector2 Principal = new Vector2(320f, 240f);

        // finder centres of a 10 cm code on a monitor 50 cm in front of the camera, facing it
        static readonly Vector3 BottomLeft = new Vector3(-0.05f, -0.05f, 0.5f);
        static readonly Vector3 TopLeft = new Vector3(-0.05f, 0.05f, 0.5f);
        static readonly Vector3 TopRight = new Vector3(0.05f, 0.05f, 0.5f);

        static QrSighting See(Vector3 cameraPosition, Quaternion cameraRotation)
        {
            var directions = new Vector3[3];
            var points = new[] { BottomLeft, TopLeft, TopRight };
            var inverse = Quaternion.Inverse(cameraRotation);
            for (int i = 0; i < 3; i++)
            {
                Vector3 local = inverse * (points[i] - cameraPosition);
                var pixel = new Vector2(Principal.x + Focal.x * local.x / local.z, Principal.y - Focal.y * local.y / local.z);
                directions[i] = QrSighting.RayDirection(pixel, Focal, Principal, cameraRotation);
            }
            return new QrSighting(cameraPosition, directions);
        }

        [Test]
        public void QrTriangulatorRecoversKnownPoints()
        {
            var triangulator = new QrTriangulator();
            for (int i = 0; i < 5; i++)
            {
                // a 6 cm slide sideways with a slight turn towards the code
                var position = new Vector3(-0.03f + 0.015f * i, 0.002f * i, 0f);
                var rotation = Quaternion.LookRotation((TopLeft + TopRight) * 0.5f - position);
                triangulator.Add(See(position, rotation));
            }
            Assert.That(triangulator.SpreadDegrees, Is.GreaterThan(triangulator.MinSpreadDegrees));
            Assert.That(triangulator.TrySolve(out var qr), Is.True, $"rms {triangulator.LastRms}");
            Assert.That(Vector3.Distance(qr.BottomLeft, BottomLeft), Is.LessThan(0.002f));
            Assert.That(Vector3.Distance(qr.TopLeft, TopLeft), Is.LessThan(0.002f));
            Assert.That(Vector3.Distance(qr.TopRight, TopRight), Is.LessThan(0.002f));
            Assert.That(qr.Width, Is.EqualTo(0.1f).Within(0.002f));
        }

        [Test]
        public void QrTriangulatorRejectsTooLittleParallax()
        {
            var triangulator = new QrTriangulator();
            for (int i = 0; i < 8; i++) triangulator.Add(See(Vector3.zero, Quaternion.identity));
            Assert.That(triangulator.TrySolve(out _), Is.False, "the same view many times gives no depth");
        }

        [Test]
        public void QrPlacementPoseFacesThePlayer()
        {
            var qr = new QrLocation(BottomLeft, TopLeft, TopRight);
            var pose = QrTriangulator.MapPose(qr, Vector3.zero, mapDepth: 0.2f);
            Assert.That(Vector3.Dot(pose.forward, Vector3.forward), Is.GreaterThan(0.99f), "map +Z points into the screen");
            Assert.That(pose.position.z, Is.LessThan(0.5f), "the map sticks out of the screen towards the player");
            Assert.That(pose.position.z, Is.EqualTo(0.5f - 0.1f - 0.01f).Within(1e-3f));
            Assert.That(pose.position.y, Is.LessThan(-0.05f), "under the code's lower edge");
            Assert.That(Vector3.Dot(pose.up, Vector3.up), Is.GreaterThan(0.999f), "level, so the chibi can walk");

            // a code lying on a table: map centred on it
            var flat = new QrLocation(new Vector3(-0.05f, 0f, 0.45f), new Vector3(-0.05f, 0f, 0.55f), new Vector3(0.05f, 0f, 0.55f));
            var flatPose = QrTriangulator.MapPose(flat, new Vector3(0f, 0.4f, 0f), mapDepth: 0.2f);
            Assert.That(Vector3.Distance(flatPose.position, flat.Centre), Is.LessThan(1e-4f));
            Assert.That(Vector3.Dot(flatPose.up, Vector3.up), Is.GreaterThan(0.999f));
        }
    }
}
