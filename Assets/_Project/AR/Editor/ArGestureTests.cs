using System;
using NightShiftJanitor.AR;
using NightShiftJanitor.AR.Gestures;
using NUnit.Framework;
using Unity.InferenceEngine;
using UnityEditor;
using UnityEngine;

namespace NightShiftJanitor.AR.EditorTests
{
    public sealed class ArGestureTests
    {
        const string ModelPath = "Assets/_Project/AR/Models/gesture_mlp.onnx";
        const string ParityPath = "Assets/_Project/AR/Models/gesture_parity.json";

        [Serializable] class ParityCase { public string label; public float[][] landmarks; public float[] features; public float[] probabilities; }

        // JsonUtility cannot read jagged arrays, so the parity file is parsed with a tiny dedicated reader.
        static (string label, Vector2[] landmarks, float[] features, float[] probabilities)[] LoadParity()
        {
            var text = AssetDatabase.LoadAssetAtPath<TextAsset>(ParityPath).text;
            var json = MiniJson.Parse(text) as System.Collections.Generic.Dictionary<string, object>;
            var cases = (System.Collections.Generic.List<object>)json["cases"];
            var result = new (string, Vector2[], float[], float[])[cases.Count];
            for (int c = 0; c < cases.Count; c++)
            {
                var item = (System.Collections.Generic.Dictionary<string, object>)cases[c];
                var points = (System.Collections.Generic.List<object>)item["landmarks"];
                var landmarks = new Vector2[points.Count];
                for (int i = 0; i < points.Count; i++)
                {
                    var p = (System.Collections.Generic.List<object>)points[i];
                    landmarks[i] = new Vector2(Convert.ToSingle(p[0]), Convert.ToSingle(p[1]));
                }
                result[c] = ((string)item["label"], landmarks, Floats(item["features"]), Floats(item["probabilities"]));
            }
            return result;
        }

        static float[] Floats(object list)
        {
            var items = (System.Collections.Generic.List<object>)list;
            var values = new float[items.Count];
            for (int i = 0; i < items.Count; i++) values[i] = Convert.ToSingle(items[i]);
            return values;
        }

        [Test]
        public void CanonicalFeaturesMatchPython()
        {
            var features = new float[GestureFeatures.FeatureCount];
            foreach (var (label, landmarks, expected, _) in LoadParity())
            {
                GestureFeatures.Canonicalize(landmarks, features);
                for (int i = 0; i < features.Length; i++)
                    Assert.That(features[i], Is.EqualTo(expected[i]).Within(2e-4f), $"{label} feature {i}");
            }
        }

        [Test]
        public void OnnxClassifierMatchesPythonAndPredictsTheLabel()
        {
            var asset = AssetDatabase.LoadAssetAtPath<ModelAsset>(ModelPath);
            Assert.That(asset, Is.Not.Null, ModelPath);
            using var worker = new Worker(ModelLoader.Load(asset), BackendType.CPU);
            var features = new float[GestureFeatures.FeatureCount];
            string[] names = { "none", "open", "fist", "pinch" };
            foreach (var (label, landmarks, _, expected) in LoadParity())
            {
                GestureFeatures.Canonicalize(landmarks, features);
                using var input = new Tensor<float>(new TensorShape(1, GestureFeatures.FeatureCount), features);
                worker.Schedule(input);
                using var output = (worker.PeekOutput() as Tensor<float>).ReadbackAndClone();
                int best = 0;
                for (int i = 0; i < expected.Length; i++)
                {
                    Assert.That(output[0, i], Is.EqualTo(expected[i]).Within(1e-3f), $"{label} p[{i}]");
                    if (output[0, i] > output[0, best]) best = i;
                }
                Assert.That(names[best], Is.EqualTo(label));
            }
        }

        [Test]
        public void StateMachineNeedsAgreeingFramesAndPinchActsAsJoystick()
        {
            var state = new GestureStateMachine { ConfirmFrames = 3, MinConfidence = 0.6f };
            float[] pinch = { 0.05f, 0.05f, 0.1f, 0.8f };
            float[] fist = { 0.05f, 0.05f, 0.85f, 0.05f };
            state.Observe(pinch, new Vector2(0.5f, 0.5f), 0f);
            state.Observe(pinch, new Vector2(0.5f, 0.5f), 0.03f);
            Assert.That(state.Stable, Is.EqualTo(GestureClass.None), "two frames are not enough");
            state.Observe(pinch, new Vector2(0.5f, 0.5f), 0.06f);
            Assert.That(state.Stable, Is.EqualTo(GestureClass.Pinch));
            state.Observe(pinch, new Vector2(0.5f + state.StickRadius, 0.5f), 0.09f);
            Assert.That(state.Move.x, Is.EqualTo(1f).Within(1e-4f), "full deflection to the right");
            state.Observe(pinch, new Vector2(0.5f, 0.5f - state.StickRadius), 0.12f);
            Assert.That(state.Move.y, Is.EqualTo(1f).Within(1e-4f), "moving the hand up in the image moves up");
            state.Observe(fist, Vector2.zero, 0.15f);
            Assert.That(state.Stable, Is.EqualTo(GestureClass.Pinch), "one fist frame does not switch");
            state.Observe(fist, Vector2.zero, 0.18f);
            state.Observe(fist, Vector2.zero, 0.21f);
            Assert.That(state.CleanHeld, Is.True);
            Assert.That(state.Move, Is.EqualTo(Vector2.zero));
            state.ObserveNoHand(0.3f);
            Assert.That(state.CleanHeld, Is.True, "a short dropout keeps the gesture");
            state.ObserveNoHand(0.7f);
            Assert.That(state.Stable, Is.EqualTo(GestureClass.None));
        }

        [Test]
        public void PcBoardQrCodeIsReadByThePhoneDecoder()
        {
            string payload = new ArQrPayload("phong-hoc-north-b").ToString();
            var texture = NightShiftJanitor.Gameplay.ArQrBoard.MakeQrTexture(payload, 400, keepReadable: true);
            try
            {
                // Same path as QrScanner: an 8-bit luminance image, top row first (camera Y plane).
                var pixels = texture.GetPixels32();
                int w = texture.width, h = texture.height;
                var luma = new byte[w * h];
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                        luma[(h - 1 - y) * w + x] = pixels[y * w + x].g;
                var reader = new ZXing.BarcodeReaderGeneric
                {
                    Options = new ZXing.Common.DecodingOptions { PossibleFormats = new[] { ZXing.BarcodeFormat.QR_CODE } }
                };
                var result = reader.Decode(new ZXing.PlanarYUVLuminanceSource(luma, w, h, 0, 0, w, h, false));
                Assert.That(result, Is.Not.Null, "QR not decoded");
                Assert.That(result.Text, Is.EqualTo(payload));
                Assert.That(ArQrPayload.TryParse(result.Text, out var parsed) && parsed.AreaId == "phong-hoc-north-b", Is.True);
            }
            finally { UnityEngine.Object.DestroyImmediate(texture); }
        }

        [Test]
        public void EveryCatalogAreaHasAMapAndTrash()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<ArAreaCatalog>("Assets/_Project/AR/Areas/ArAreaCatalog.asset");
            Assert.That(catalog, Is.Not.Null);
            Assert.That(catalog.areas.FindAll(a => a.group == "tang-10"), Has.Count.EqualTo(7), "tenth-floor zones");
            Assert.That(catalog.areas.FindAll(a => a.group == "san-truong"), Is.Not.Empty, "schoolyard zones");
            foreach (var area in catalog.areas)
            {
                Assert.That(area.prefab, Is.Not.Null, area.id);
                Assert.That(area.prefab.GetComponentInChildren<MeshFilter>().sharedMesh.vertexCount, Is.GreaterThan(500), area.id);   // the AHB lobby is a few boxes
                Assert.That(area.trash, Is.Not.Empty, area.id);
                Assert.That(Mathf.Abs(area.janitorStart.x) <= area.walkableSize.x / 2 + 0.01f && Mathf.Abs(area.janitorStart.z) <= area.walkableSize.y / 2 + 0.01f,
                    Is.True, area.id + " janitor starts inside the walkable rectangle");
            }
            Assert.That(catalog.Find("phong-hoc-north-b").trash.FindAll(t => t.fromPcGame), Has.Count.EqualTo(21),
                "the classroom mirrors the PC game's 21 trash items");
        }

        [Test]
        public void EveryQrSpotSitsInAZoneOfItsGroupAndBothGroupsHaveSpots()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<ArAreaCatalog>("Assets/_Project/AR/Areas/ArAreaCatalog.asset");
            var scene = UnityEditor.SceneManagement.EditorSceneManager.OpenPreviewScene("Assets/Scenes/MainScene.unity");
            try
            {
                var spots = new System.Collections.Generic.List<NightShiftJanitor.Gameplay.ArQrSpot>();
                foreach (var root in scene.GetRootGameObjects()) spots.AddRange(root.GetComponentsInChildren<NightShiftJanitor.Gameplay.ArQrSpot>(true));
                Assert.That(spots.FindAll(s => s.group == "tang-10"), Has.Count.GreaterThanOrEqualTo(2));
                Assert.That(spots.FindAll(s => s.group == "san-truong"), Has.Count.GreaterThanOrEqualTo(2));
                foreach (var spot in spots)
                {
                    var zone = catalog.Find(spot.areaId);
                    Assert.That(zone, Is.Not.Null, spot.name);
                    Assert.That(zone.group, Is.EqualTo(spot.group), spot.name);
                }
                var boards = new System.Collections.Generic.List<NightShiftJanitor.Gameplay.ArQrBoard>();
                foreach (var root in scene.GetRootGameObjects()) boards.AddRange(root.GetComponentsInChildren<NightShiftJanitor.Gameplay.ArQrBoard>(true));
                Assert.That(boards.ConvertAll(b => b.Group), Is.EquivalentTo(new[] { "tang-10", "san-truong" }), "one code per group");
            }
            finally { UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(scene); }
        }

        [Test]
        public void QrPayloadRoundTrips()
        {
            var payload = new ArQrPayload("phong-hoc-north-b", "AB12", "192.168.1.5:1883");
            Assert.That(ArQrPayload.TryParse(payload.ToString(), out var parsed), Is.True);
            Assert.That(parsed.AreaId, Is.EqualTo("phong-hoc-north-b"));
            Assert.That(parsed.SessionId, Is.EqualTo("AB12"));
            Assert.That(parsed.Server, Is.EqualTo("192.168.1.5:1883"));
            Assert.That(ArQrPayload.TryParse("nsj-ar://area?id=sanh-giua&v=1", out var offline), Is.True);
            Assert.That(offline.IsOnline, Is.False);
            Assert.That(ArQrPayload.TryParse("https://example.com", out _), Is.False);
        }
    }

    /// <summary>Minimal JSON reader (objects, arrays, numbers, strings) for test data.</summary>
    static class MiniJson
    {
        public static object Parse(string text)
        {
            int i = 0;
            return Value(text, ref i);
        }

        static object Value(string s, ref int i)
        {
            Skip(s, ref i);
            char c = s[i];
            if (c == '{')
            {
                var obj = new System.Collections.Generic.Dictionary<string, object>();
                i++;
                Skip(s, ref i);
                if (s[i] == '}') { i++; return obj; }
                while (true)
                {
                    var key = (string)Value(s, ref i);
                    Skip(s, ref i);
                    i++; // ':'
                    obj[key] = Value(s, ref i);
                    Skip(s, ref i);
                    if (s[i++] == '}') return obj;
                }
            }
            if (c == '[')
            {
                var list = new System.Collections.Generic.List<object>();
                i++;
                Skip(s, ref i);
                if (s[i] == ']') { i++; return list; }
                while (true)
                {
                    list.Add(Value(s, ref i));
                    Skip(s, ref i);
                    if (s[i++] == ']') return list;
                }
            }
            if (c == '"')
            {
                int end = s.IndexOf('"', i + 1);
                var str = s.Substring(i + 1, end - i - 1);
                i = end + 1;
                return str;
            }
            int start = i;
            while (i < s.Length && "+-0123456789.eE".IndexOf(s[i]) >= 0) i++;
            return double.Parse(s.Substring(start, i - start), System.Globalization.CultureInfo.InvariantCulture);
        }

        static void Skip(string s, ref int i)
        {
            while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        }
    }
}
