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
            Assert.That(state.CleanHeld, Is.True, "a confident fist ends the pinch after ConfirmFrames");
            Assert.That(state.Move, Is.EqualTo(Vector2.zero));
            state.ObserveNoHand(0.5f);
            Assert.That(state.CleanHeld, Is.True, "a short dropout keeps the gesture");
            state.ObserveNoHand(0.7f);
            Assert.That(state.Stable, Is.EqualTo(GestureClass.None));
        }

        [Test]
        public void PinchDragSurvivesClassifierFlickerAndShortDropouts()
        {
            var state = new GestureStateMachine { ConfirmFrames = 3, MinConfidence = 0.6f };
            float[] pinch = { 0.05f, 0.05f, 0.1f, 0.8f };
            float[] open = { 0.05f, 0.85f, 0.05f, 0.05f };
            var centre = new Vector2(0.5f, 0.5f);
            var right = centre + new Vector2(state.StickRadius, 0f);
            float t = 0f;
            for (int i = 0; i < 3; i++) state.Observe(pinch, centre, t += 0.1f);
            state.Observe(pinch, right, t += 0.1f);
            Assert.That(state.Move.x, Is.EqualTo(1f).Within(1e-4f));

            // the classifier flickers to "open" while the fingers still touch: the walk goes on
            for (int i = 0; i < 6; i++) state.Observe(open, right, t += 0.1f, fingersTouch: true);
            Assert.That(state.Stable, Is.EqualTo(GestureClass.Pinch));
            Assert.That(state.Move.x, Is.EqualTo(1f).Within(1e-4f));

            // a few misread frames without touching fingers are not enough to stop
            for (int i = 0; i < state.PinchExitFrames - 1; i++) state.Observe(open, right, t += 0.1f);
            Assert.That(state.Stable, Is.EqualTo(GestureClass.Pinch));

            // a short hand dropout keeps walking
            state.ObserveNoHand(t + 0.4f);
            Assert.That(state.Stable, Is.EqualTo(GestureClass.Pinch));
            Assert.That(state.Move.x, Is.EqualTo(1f).Within(1e-4f));

            // the pinch really ends, then comes back quickly at the same place: same stick centre, same direction
            for (int i = 0; i < state.PinchExitFrames; i++) state.Observe(open, right, t += 0.1f);
            Assert.That(state.Stable, Is.Not.EqualTo(GestureClass.Pinch));
            for (int i = 0; i < 3; i++) state.Observe(pinch, right, t += 0.1f);
            Assert.That(state.Stable, Is.EqualTo(GestureClass.Pinch));
            Assert.That(state.Move.x, Is.EqualTo(1f).Within(1e-4f), "re-pinch within ReanchorSeconds keeps the old centre");

            // much later, a new pinch starts from a new centre
            for (int i = 0; i < state.PinchExitFrames; i++) state.Observe(open, right, t += 0.1f);
            t += 2f;
            for (int i = 0; i < 3; i++) state.Observe(pinch, right, t += 0.1f);
            Assert.That(state.Move, Is.EqualTo(Vector2.zero));
        }

        [Test]
        public void FistAfterPinchCleansEvenWhenTheFingertipsTouch()
        {
            var state = new GestureStateMachine { ConfirmFrames = 3, MinConfidence = 0.6f };
            float[] pinch = { 0.05f, 0.05f, 0.1f, 0.8f };
            float[] fist = { 0.05f, 0.05f, 0.85f, 0.05f };
            float t = 0f;
            for (int i = 0; i < 3; i++) state.Observe(pinch, new Vector2(0.5f, 0.5f), t += 0.1f);
            Assert.That(state.Stable, Is.EqualTo(GestureClass.Pinch));
            // seen from the back, a fist also brings the thumb and index tips together
            state.Observe(fist, new Vector2(0.5f, 0.5f), t += 0.1f, fingersTouch: true);
            state.Observe(fist, new Vector2(0.5f, 0.5f), t += 0.1f, fingersTouch: true);
            Assert.That(state.CleanHeld, Is.False, "two fist frames are not enough");
            state.Observe(fist, new Vector2(0.5f, 0.5f), t += 0.1f, fingersTouch: true);
            Assert.That(state.CleanHeld, Is.True);
            Assert.That(state.Move, Is.EqualTo(Vector2.zero));
        }

        [Test]
        public void PinchShapeTellsTouchingFingersFromAFist()
        {
            Vector2[] Hand(Vector2 thumbTip, Vector2 indexTip)
            {
                var p = new Vector2[21];
                for (int i = 0; i < 21; i++) p[i] = new Vector2(0f, -0.5f);
                p[0] = new Vector2(0f, 0f);     // wrist
                p[9] = new Vector2(0f, 1f);     // middle knuckle: hand size 1
                p[6] = new Vector2(0.2f, 1.1f); // index middle joint
                p[4] = thumbTip;
                p[8] = indexTip;
                return p;
            }
            Assert.That(GestureStateMachine.LooksPinched(Hand(new Vector2(0.3f, 1.3f), new Vector2(0.35f, 1.45f))), Is.True, "tips touch, index out");
            Assert.That(GestureStateMachine.LooksPinched(Hand(new Vector2(-0.4f, 0.8f), new Vector2(0.4f, 1.6f))), Is.False, "tips apart");
            Assert.That(GestureStateMachine.LooksPinched(Hand(new Vector2(0.15f, 0.6f), new Vector2(0.2f, 0.7f))), Is.False, "index curled into the palm (fist)");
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

        [Test]
        public void JoystickReportsAllDirectionsWithCornerPivot()
        {
            // Same layout as ArMinigameUI: 320 px stick anchored by its bottom-left corner (pivot 0,0).
            var go = new GameObject("Stick", typeof(RectTransform));
            try
            {
                var rect = (RectTransform)go.transform;
                rect.pivot = Vector2.zero;
                rect.sizeDelta = new Vector2(320, 320);
                rect.position = new Vector3(100, 50, 0);
                var stick = go.AddComponent<VirtualJoystick>();
                Vector2 Drag(float x, float y)
                {
                    stick.OnDrag(new UnityEngine.EventSystems.PointerEventData(null) { position = new Vector2(x, y) });
                    return stick.Value;
                }
                Assert.That(Vector2.Distance(Drag(100, 50), new Vector2(-0.7071f, -0.7071f)), Is.LessThan(1e-3f), "bottom-left corner -> down-left");
                Assert.That(Vector2.Distance(Drag(260, 50), Vector2.down), Is.LessThan(1e-3f), "bottom edge -> down");
                Assert.That(Vector2.Distance(Drag(100, 210), Vector2.left), Is.LessThan(1e-3f), "left edge -> left");
                Assert.That(Vector2.Distance(Drag(420, 210), Vector2.right), Is.LessThan(1e-3f), "right edge -> right");
                Assert.That(Drag(265, 215), Is.EqualTo(Vector2.zero), "inside the dead zone");
                stick.OnPointerUp(null);
                Assert.That(stick.Value, Is.EqualTo(Vector2.zero));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void TableAxesStayStableFromTopDownToLevel()
        {
            var camera = new GameObject("Camera").transform;
            try
            {
                foreach (float pitch in new[] { 90f, 60f, 45f, 10f, 0f })
                {
                    camera.rotation = Quaternion.Euler(pitch, 0f, 0f);
                    var (right, forward) = ArMinigameController.TableAxes(camera, Vector3.up);
                    Assert.That(Vector3.Distance(forward, Vector3.forward), Is.LessThan(1e-4f), $"forward at pitch {pitch}");
                    Assert.That(Vector3.Distance(right, Vector3.right), Is.LessThan(1e-4f), $"right at pitch {pitch}");
                }
                camera.rotation = Quaternion.Euler(90f, 90f, 0f);   // looking down, screen-up = +X
                Assert.That(Vector3.Distance(ArMinigameController.TableAxes(camera, Vector3.up).forward, Vector3.right), Is.LessThan(1e-4f));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(camera.gameObject);
            }
        }

        [Test]
        public void RoiFromLandmarksMatchesTheDetectorConvention()
        {
            // Upright right hand in y-up pixels: wrist at (100,100), finger bases around y=150, tips at y≈200.
            var hand = new Vector2[21];
            hand[0] = new Vector2(100, 100);
            hand[1] = new Vector2(85, 110); hand[2] = new Vector2(75, 125); hand[3] = new Vector2(70, 140); hand[4] = new Vector2(68, 155);
            for (int finger = 0; finger < 4; finger++)
            {
                float x = 88 + finger * 10;
                hand[5 + finger * 4] = new Vector2(x, 150);
                hand[6 + finger * 4] = new Vector2(x, 168);
                hand[7 + finger * 4] = new Vector2(x, 182);
                hand[8 + finger * 4] = new Vector2(x, 195);
            }
            hand[9].x = 100;   // middle MCP straight above the wrist
            var roi = HandLandmarkDetector.RoiFromLandmarks(hand);
            // The palm detector uses rotation = pi/2 - atan2(dy_down, dx); for an upright hand that is pi.
            Assert.That(roi.Rotation, Is.EqualTo(Mathf.PI).Within(1e-4f));
            Assert.That(roi.Size, Is.EqualTo(2f * 68f).Within(0.5f), "2 x the palm/finger-base extent (y 100..168)");
            Assert.That(roi.Centre.y, Is.GreaterThan(134f), "shifted toward the fingers");
            Assert.That(roi.Centre.x, Is.EqualTo(94f).Within(0.5f), "middle of the x extent 70..118");

            // Hand pointing right (fingers along +x): detector angle pi/2 - atan2(0, 1) = pi/2.
            var turned = new Vector2[21];
            for (int i = 0; i < 21; i++) turned[i] = new Vector2(hand[i].y, 200 - hand[i].x);
            Assert.That(HandLandmarkDetector.RoiFromLandmarks(turned).Rotation, Is.EqualTo(0.5f * Mathf.PI).Within(1e-4f));
        }

        [UnityEngine.TestTools.UnityTest]
        public System.Collections.IEnumerator HandDetectorRunsOnCpuWithoutAHand()
        {
            const string Models = "Assets/_Project/AR/Models/";
            using var detector = new HandLandmarkDetector(
                AssetDatabase.LoadAssetAtPath<ModelAsset>(Models + "hand_detector.onnx"),
                AssetDatabase.LoadAssetAtPath<ModelAsset>(Models + "hand_landmarks_detector.onnx"),
                AssetDatabase.LoadAssetAtPath<TextAsset>(Models + "hand_anchors.csv"),
                BackendType.CPU);
            var blank = new byte[480 * 360 * 4];
            var awaiter = detector.DetectAsync(blank, 480, 360).GetAwaiter();
            float deadline = Time.realtimeSinceStartup + 30f;
            while (!awaiter.IsCompleted && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(awaiter.IsCompleted, Is.True, "detector finished");
            var result = awaiter.GetResult();
            Assert.That(result.Found, Is.False);
            Assert.That(detector.Tracking, Is.False);
            Assert.That(detector.LastPalmScore, Is.LessThan(detector.ScoreThreshold));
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
