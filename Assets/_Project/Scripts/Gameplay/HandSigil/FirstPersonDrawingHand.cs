using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace NightShiftJanitor.Gameplay.HandSigil
{
    /// <summary>
    /// The player's drawing hand on the hand-sigil drawing area. A copy of the character's own right arm (arm, sleeve and
    /// hand, nothing else) is posed far below the level, seen by a camera of its own and rendered into
    /// <see cref="Texture"/> (transparent around the arm), which the panel shows over the drawing area, under the ink.
    /// The camera's view is the drawing area: the arm comes in from the bottom right and its index finger tip sits on
    /// the pen point (<see cref="Drive"/>, 0..1 on the area), so the hand follows the webcam hand (or the mouse) along
    /// the stroke. Pen down: thumb and index pinch and the wrist presses forward. The copy has no Animator or scripts
    /// and nothing else in the game sees it (not the player camera, not the sigil close-up). The real body is hidden
    /// meanwhile, so the game view behind the panel never shows a second right arm. Runs on unscaled time.
    /// </summary>
    public sealed class FirstPersonDrawingHand : MonoBehaviour
    {
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int ColorId = Shader.PropertyToID("_Color");
        static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
        static readonly int MainTexId = Shader.PropertyToID("_MainTex");
        static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        static readonly int EmissionMapId = Shader.PropertyToID("_EmissionMap");

        /// <summary>Far below every level, so no game camera or light ever meets the arm copy.</summary>
        static readonly Vector3 RigPosition = new Vector3(0f, -4000f, 0f);
        /// <summary>An unnamed layer: the arm camera draws only this.</summary>
        const int ArmLayer = 30;

        // Thumb, index, middle, ring, little: proximal, intermediate, distal.
        static readonly HumanBodyBones[][] FingerBones =
        {
            new[] { HumanBodyBones.RightThumbProximal, HumanBodyBones.RightThumbIntermediate, HumanBodyBones.RightThumbDistal },
            new[] { HumanBodyBones.RightIndexProximal, HumanBodyBones.RightIndexIntermediate, HumanBodyBones.RightIndexDistal },
            new[] { HumanBodyBones.RightMiddleProximal, HumanBodyBones.RightMiddleIntermediate, HumanBodyBones.RightMiddleDistal },
            new[] { HumanBodyBones.RightRingProximal, HumanBodyBones.RightRingIntermediate, HumanBodyBones.RightRingDistal },
            new[] { HumanBodyBones.RightLittleProximal, HumanBodyBones.RightLittleIntermediate, HumanBodyBones.RightLittleDistal },
        };
        // Curl per joint, in degrees: pointing (pen up) and pinching (pen down). The index stays almost straight.
        static readonly float[] CurlUp = { 10f, 6f, 46f, 58f, 64f };
        static readonly float[] CurlDown = { 26f, 22f, 54f, 64f, 70f };
        static readonly float[] JointWeight = { 1f, 0.9f, 0.6f };

        [Tooltip("Vertical field of view of the arm camera (the drawing area).")]
        [SerializeField, Range(25f, 60f)] private float fieldOfView = 40f;
        [Tooltip("Distance of the drawing plane in front of the eye, in arm lengths.")]
        [SerializeField, Range(0.4f, 1f)] private float planeDepth = 0.62f;
        [Tooltip("The drawing shoulder relative to the eye, in arm lengths: right, up, forward.")]
        [SerializeField] private Vector3 shoulderOffset = new Vector3(0.26f, -0.38f, -0.12f);
        [SerializeField, Min(0.01f)] private float raiseSeconds = 0.25f;
        [Tooltip("Self-light of the arm copy (fraction of its own colour), so it reads in the dark.")]
        [SerializeField, Range(0f, 1f)] private float selfLight = 0.3f;
        [SerializeField, Min(0f)] private float lightIntensity = 2.5f;

        private Animator _source;
        private GameObject _holder, _rig;
        private Camera _camera;
        private Light _light;
        private RenderTexture _texture;
        private Transform _root, _upper, _lower, _hand;
        private Quaternion _upperRest, _lowerRest, _handRest;
        private Transform[][] _fingers;
        private Quaternion[][] _fingerRest;
        private float _upperLength, _lowerLength;
        private readonly List<SkinnedMeshRenderer> _skins = new List<SkinnedMeshRenderer>();
        private readonly List<Material> _materials = new List<Material>();
        private readonly List<Renderer> _hiddenBody = new List<Renderer>();

        private bool _active, _pinching;
        private Vector2 _point = new Vector2(0.62f, 0.38f);
        private float _raise, _press;
        private Vector2 _tipMiss;

        public bool Ready => _holder != null && _upper != null && _lower != null && _hand != null && _skins.Count > 0;
        /// <summary>The arm is drawn into <see cref="Texture"/> (between <see cref="Begin"/> and <see cref="End"/>).</summary>
        public bool Showing => _active && Ready && _texture != null;
        /// <summary>The arm over a transparent background, the size set with <see cref="SetOutputSize"/>.</summary>
        public Texture Texture => _texture;
        /// <summary>
        /// Pen point minus where the index finger tip really is on the texture (0..1 units; zero while the arm is still
        /// rising). The panel shifts the picture by it, so the finger tip lands exactly on the pen.
        /// </summary>
        public Vector2 TipMiss => _tipMiss;

        /// <summary>Starts drawing a copy of the right arm of <paramref name="body"/>.</summary>
        public bool Begin(Animator body)
        {
            if (body == null || !body.isHuman) return false;
            if (_source != body || _holder == null) Build(body);
            if (!Ready) return false;
            EnsureRig();
            if (_texture == null) SetOutputSize(960, 720);
            _active = true;
            _raise = _press = 0f;
            HideBody(body, true);
            _holder.SetActive(true);
            _rig.SetActive(true);
            _camera.enabled = true;
            Pose();
            return true;
        }

        /// <summary>Stops drawing the arm and shows the real body again.</summary>
        public void End()
        {
            _active = false;
            if (_camera != null) _camera.enabled = false;
            if (_rig != null) _rig.SetActive(false);
            if (_holder != null) _holder.SetActive(false);
            HideBody(_source, false);
        }

        /// <summary>Size of the texture in pixels; the drawing area's on-screen size keeps the arm sharp.</summary>
        public void SetOutputSize(int width, int height)
        {
            width = Mathf.Clamp(width, 64, 2048);
            height = Mathf.Clamp(height, 64, 2048);
            if (_texture != null && Mathf.Abs(_texture.width - width) < 8 && Mathf.Abs(_texture.height - height) < 8) return;
            EnsureRig();
            _camera.targetTexture = null;
            if (_texture != null)
            {
                _texture.Release();
                Destroy(_texture);
            }
            _texture = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32)
            {
                name = "HandSigilDrawingArm",
                hideFlags = HideFlags.DontSave,
                antiAliasing = 4,
            };
            _texture.Create();
            _camera.targetTexture = _texture;
            _camera.aspect = width / (float)height;
        }

        /// <param name="point">The pen on the drawing area, 0..1 from the bottom left.</param>
        /// <param name="pinching">The pen is down (thumb and index pinched).</param>
        public void Drive(Vector2 point, bool pinching)
        {
            _point = new Vector2(Mathf.Clamp01(point.x), Mathf.Clamp01(point.y));
            _pinching = pinching;
            if (_active && Ready) Pose();
        }

        private void OnDisable()
        {
            if (_active) End();
        }

        private void OnDestroy()
        {
            End();
            DestroyCopy();
            if (_texture != null)
            {
                _texture.Release();
                Destroy(_texture);
            }
            if (_rig != null) Destroy(_rig);
            _texture = null;
            _rig = null;
        }

        // ── the camera ────────────────────────────────────────────────────────

        private void EnsureRig()
        {
            if (_rig != null) return;
            _rig = new GameObject("HandSigilArmCamera") { hideFlags = HideFlags.DontSave };
            _rig.SetActive(false);
            _rig.transform.SetPositionAndRotation(RigPosition, Quaternion.identity);
            _camera = _rig.AddComponent<Camera>();
            _camera.enabled = false;
            _camera.fieldOfView = fieldOfView;
            _camera.nearClipPlane = 0.01f;
            _camera.farClipPlane = 10f;
            _camera.cullingMask = 1 << ArmLayer;
            _camera.clearFlags = CameraClearFlags.SolidColor;
            _camera.backgroundColor = new Color(0f, 0f, 0f, 0f);   // transparent around the arm
            _camera.allowHDR = false;
            _camera.allowMSAA = true;
            _camera.depth = -60f;
            _camera.useOcclusionCulling = false;
            var data = _camera.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = false;                      // keeps the alpha
            data.antialiasing = AntialiasingMode.None;
            data.renderShadows = false;
            data.volumeLayerMask = 0;                               // no game volume (VHS, fog) on the arm
            data.volumeTrigger = _rig.transform;

            var lightObject = new GameObject("HandSigilArmLight") { hideFlags = HideFlags.DontSave };
            lightObject.transform.SetParent(_rig.transform, false);
            _light = lightObject.AddComponent<Light>();
            _light.type = LightType.Point;
            _light.color = new Color(1f, 0.93f, 0.84f);
            _light.intensity = lightIntensity;
            _light.shadows = LightShadows.None;
            _light.cullingMask = 1 << ArmLayer;
        }

        // ── the copy ──────────────────────────────────────────────────────────

        /// <summary>
        /// Clones the body under an inactive holder (so none of its scripts wake up), then keeps only the skeleton and
        /// the skinned meshes that follow the right arm (arm, sleeve, watch): every other object (held items, sockets'
        /// children, other meshes) and every other component (Animator, scripts, colliders, lights) is removed. A mesh
        /// such as the shirt may also reach the head, the left arm or the legs, so those bones are folded to nothing.
        /// </summary>
        private void Build(Animator body)
        {
            DestroyCopy();
            _source = body;
            _holder = new GameObject("HandSigilDrawingArm") { hideFlags = HideFlags.DontSave };
            _holder.SetActive(false);
            _holder.transform.position = RigPosition;
            GameObject copy = Instantiate(body.gameObject, _holder.transform, false);
            copy.name = body.gameObject.name + " (drawing arm)";
            _root = copy.transform;
            _root.localScale = body.transform.lossyScale;

            _upper = Twin(body, HumanBodyBones.RightUpperArm);
            _lower = Twin(body, HumanBodyBones.RightLowerArm);
            _hand = Twin(body, HumanBodyBones.RightHand);
            var folded = new List<Transform>();
            foreach (HumanBodyBones bone in new[] { HumanBodyBones.Head, HumanBodyBones.LeftUpperArm,
                         HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg })
            {
                Transform twin = Twin(body, bone);
                if (twin != null) folded.Add(twin);
            }
            if (_upper == null || _lower == null || _hand == null)
            {
                Debug.LogWarning("[Hand sigil] The body has no right arm bones; the drawing arm is not shown.", this);
                return;
            }

            _skins.Clear();
            foreach (SkinnedMeshRenderer skin in copy.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                Transform[] bones = skin.bones;
                if (skin.sharedMesh != null && bones != null &&
                    (System.Array.IndexOf(bones, _hand) >= 0 || System.Array.IndexOf(bones, _lower) >= 0))
                    _skins.Add(skin);
            }
            if (_skins.Count == 0)
            {
                Debug.LogWarning("[Hand sigil] No skinned mesh follows the right hand; the drawing arm is not shown.", this);
                return;
            }

            Strip(copy);
            foreach (Transform bone in folded)
                if (bone != null) bone.localScale = Vector3.zero;

            foreach (SkinnedMeshRenderer skin in _skins)
            {
                skin.enabled = true;
                skin.forceRenderingOff = false;
                skin.updateWhenOffscreen = true;
                skin.shadowCastingMode = ShadowCastingMode.Off;
                skin.receiveShadows = false;
                skin.allowOcclusionWhenDynamic = false;
                skin.lightProbeUsage = LightProbeUsage.Off;
                skin.reflectionProbeUsage = ReflectionProbeUsage.Off;
                Material[] materials = skin.materials;   // copies, owned by this arm only
                foreach (Material material in materials) SelfLight(material);
                _materials.AddRange(materials);
            }
            foreach (Transform t in _root.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = ArmLayer;

            _upperRest = _upper.localRotation;
            _lowerRest = _lower.localRotation;
            _handRest = _hand.localRotation;
            _upperLength = Vector3.Distance(_upper.position, _lower.position);
            _lowerLength = Vector3.Distance(_lower.position, _hand.position);
            CollectFingers(body);
        }

        /// <summary>The finger chains, when the rig has them (index, middle and little are needed to find the palm).</summary>
        private void CollectFingers(Animator body)
        {
            _fingers = new Transform[FingerBones.Length][];
            _fingerRest = new Quaternion[FingerBones.Length][];
            for (int i = 0; i < FingerBones.Length; i++)
            {
                var chain = new Transform[3];
                bool whole = true;
                for (int j = 0; j < 3; j++)
                {
                    chain[j] = Twin(body, FingerBones[i][j]);
                    whole &= chain[j] != null && chain[j].IsChildOf(_hand);
                }
                if (!whole) continue;
                _fingers[i] = chain;
                _fingerRest[i] = new[] { chain[0].localRotation, chain[1].localRotation, chain[2].localRotation };
            }
            if (_fingers[1] == null || _fingers[2] == null || _fingers[4] == null) _fingers = null;
        }

        /// <summary>The copy's transform at the same place in the hierarchy as the body's humanoid bone.</summary>
        private Transform Twin(Animator body, HumanBodyBones bone)
        {
            Transform original = body.GetBoneTransform(bone);
            if (original == null || !original.IsChildOf(body.transform)) return null;
            var path = new List<int>();
            for (Transform t = original; t != body.transform; t = t.parent) path.Add(t.GetSiblingIndex());
            Transform twin = _root;
            for (int i = path.Count - 1; i >= 0 && twin != null; i--)
                twin = path[i] < twin.childCount ? twin.GetChild(path[i]) : null;
            return twin;
        }

        private void Strip(GameObject copy)
        {
            var keep = new HashSet<Transform>();
            void KeepUp(Transform t)
            {
                for (; t != null && t != _holder.transform; t = t.parent) keep.Add(t);
            }
            foreach (SkinnedMeshRenderer skin in _skins)
            {
                KeepUp(skin.transform);
                KeepUp(skin.rootBone);
                foreach (Transform bone in skin.bones) KeepUp(bone);
            }
            KeepUp(_upper);
            KeepUp(_lower);
            KeepUp(_hand);

            // Topmost objects outside the skeleton go, with everything under them (held items, other meshes).
            foreach (Transform t in copy.GetComponentsInChildren<Transform>(true))
                if (t != null && !keep.Contains(t) && keep.Contains(t.parent)) DestroyImmediate(t.gameObject);

            // Then every component but the transforms and the arm meshes, scripts first (they may need the others).
            var skins = new HashSet<Component>(_skins);
            for (int pass = 0; pass < 3; pass++)
                foreach (Component component in copy.GetComponentsInChildren<Component>(true))
                {
                    if (component == null || component is Transform || skins.Contains(component)) continue;
                    bool first = component is MonoBehaviour;
                    bool second = component is Joint || component is Collider;
                    if (pass == 0 && !first || pass == 1 && !second) continue;
                    DestroyImmediate(component);
                }
        }

        /// <summary>Adds a little of the material's own colour as emission, so the arm never reads as a black shape.</summary>
        private void SelfLight(Material material)
        {
            if (material == null || selfLight <= 0f || !material.HasProperty(EmissionColorId)) return;
            Color tint = material.HasProperty(BaseColorId) ? material.GetColor(BaseColorId)
                : material.HasProperty(ColorId) ? material.GetColor(ColorId) : Color.white;
            Texture map = material.HasProperty(BaseMapId) ? material.GetTexture(BaseMapId)
                : material.HasProperty(MainTexId) ? material.GetTexture(MainTexId) : null;
            material.EnableKeyword("_EMISSION");
            material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            material.SetColor(EmissionColorId, new Color(tint.r, tint.g, tint.b, 1f) * selfLight);
            if (material.HasProperty(EmissionMapId)) material.SetTexture(EmissionMapId, map);
        }

        private void DestroyCopy()
        {
            foreach (Material material in _materials)
                if (material != null) Destroy(material);
            _materials.Clear();
            _skins.Clear();
            if (_holder != null) Destroy(_holder);
            _holder = null;
            _root = _upper = _lower = _hand = null;
            _fingers = null;
            _fingerRest = null;
            _source = null;
        }

        /// <summary>Hides (or shows again) the real body and what it holds; lights such as the flashlight stay on.</summary>
        private void HideBody(Animator body, bool hide)
        {
            if (hide)
            {
                if (_hiddenBody.Count > 0 || body == null) return;
                foreach (Renderer renderer in body.GetComponentsInChildren<Renderer>(false))
                {
                    if (!renderer.enabled || renderer.forceRenderingOff) continue;
                    renderer.forceRenderingOff = true;
                    _hiddenBody.Add(renderer);
                }
                return;
            }
            foreach (Renderer renderer in _hiddenBody)
                if (renderer != null) renderer.forceRenderingOff = false;
            _hiddenBody.Clear();
        }

        // ── pose ──────────────────────────────────────────────────────────────

        private void Pose()
        {
            Transform eye = _camera.transform;
            float dt = Time.unscaledDeltaTime;
            _raise = Mathf.MoveTowards(_raise, 1f, dt / raiseSeconds);
            _press = Mathf.MoveTowards(_press, _pinching ? 1f : 0f, dt / 0.08f);

            float reach = _upperLength + _lowerLength;
            _camera.fieldOfView = fieldOfView;
            _camera.farClipPlane = Mathf.Max(1f, reach * 4f);
            _light.range = reach * 3f;
            _light.transform.localPosition = new Vector3(-0.25f, 0.45f, 0.1f) * reach;

            // The copy faces where the arm camera looks, its right shoulder below and right of the eye.
            _upper.localRotation = _upperRest;
            _lower.localRotation = _lowerRest;
            _hand.localRotation = _handRest;
            _root.rotation = eye.rotation;
            Vector3 shoulder = eye.position + eye.rotation * (shoulderOffset * reach);
            _root.position += shoulder - _upper.position;

            // The finger tip on the pen, on the drawing plane; it rises from below when the panel opens.
            Vector3 goal = _camera.ViewportToWorldPoint(new Vector3(_point.x, _point.y, planeDepth * reach))
                           + eye.forward * (0.03f * reach * _press);   // presses into the air
            Vector3 lowered = shoulder + eye.forward * (reach * 0.35f) - eye.up * (reach * 0.5f);
            goal = Vector3.Lerp(lowered, goal, Mathf.SmoothStep(0f, 1f, _raise));

            // The wrist goes where the finger tip lands on the goal: solve, measure the tip, move the wrist by the miss.
            Vector3 wrist = goal - (goal - shoulder).normalized * (_lowerLength * 0.8f);
            for (int pass = 0; pass < 4; pass++)
            {
                _upper.localRotation = _upperRest;
                _lower.localRotation = _lowerRest;
                SolveTwoBoneArm(wrist, eye);
                PoseHand(eye);
                wrist += goal - FingerTip();
            }
            Vector3 tip = _camera.WorldToViewportPoint(FingerTip());
            _tipMiss = (_point - new Vector2(tip.x, tip.y)) * (_raise >= 1f ? 1f : 0f);
        }

        /// <summary>The hand in line with the forearm, the wrist bent forward a little while the pen is down, the fingers curled.</summary>
        private void PoseHand(Transform eye)
        {
            _hand.localRotation = _handRest;
            if (_press > 0f) _hand.rotation = Quaternion.AngleAxis(14f * _press, eye.right) * _hand.rotation;
            if (_fingers == null) return;

            // Palm normal of a right hand: fingers x (little -> index), so each finger curls about its own side axis.
            for (int i = 0; i < _fingers.Length; i++)
                if (_fingers[i] != null)
                    for (int j = 0; j < 3; j++) _fingers[i][j].localRotation = _fingerRest[i][j];
            Vector3 along = _fingers[2][0].position - _hand.position;
            Vector3 across = _fingers[1][0].position - _fingers[4][0].position;
            Vector3 palm = Vector3.Cross(along, across);
            if (palm.sqrMagnitude < 1e-10f) return;
            palm.Normalize();
            for (int i = 0; i < _fingers.Length; i++)
            {
                Transform[] chain = _fingers[i];
                if (chain == null) continue;
                Vector3 axis = Vector3.Cross(chain[1].position - chain[0].position, palm);
                if (axis.sqrMagnitude < 1e-10f) continue;
                axis.Normalize();
                float curl = Mathf.Lerp(CurlUp[i], CurlDown[i], _press);
                for (int j = 0; j < 3; j++)   // one world axis, so each joint adds to the bend of the one before
                    chain[j].rotation = Quaternion.AngleAxis(curl * JointWeight[j], axis) * chain[j].rotation;
            }
        }

        /// <summary>The index finger tip (one more distal length past the last joint), or the end of the hand.</summary>
        private Vector3 FingerTip()
        {
            Transform[] index = _fingers != null ? _fingers[1] : null;
            if (index != null) return index[2].position + (index[2].position - index[1].position) * 0.85f;
            Vector3 forearm = _hand.position - _lower.position;
            return _hand.position + forearm.normalized * (_lowerLength * 0.7f);
        }

        /// <summary>Shoulder and elbow so the wrist reaches <paramref name="target"/>; the elbow bends down and outward.</summary>
        private void SolveTwoBoneArm(Vector3 target, Transform view)
        {
            Vector3 shoulder = _upper.position;
            Vector3 toTarget = target - shoulder;
            float reach = toTarget.magnitude;
            if (_upperLength < 1e-4f || _lowerLength < 1e-4f || reach < 1e-4f) return;

            Vector3 axis = toTarget / reach;
            reach = Mathf.Clamp(reach, Mathf.Abs(_upperLength - _lowerLength) + 0.001f, _upperLength + _lowerLength - 0.001f);
            Vector3 bend = Vector3.ProjectOnPlane(-view.up + view.right * 0.8f, axis);
            if (bend.sqrMagnitude < 1e-6f) bend = Vector3.ProjectOnPlane(view.right, axis);
            bend.Normalize();

            float cosShoulder = Mathf.Clamp((_upperLength * _upperLength + reach * reach - _lowerLength * _lowerLength)
                                            / (2f * _upperLength * reach), -1f, 1f);
            float sinShoulder = Mathf.Sqrt(1f - cosShoulder * cosShoulder);
            Vector3 elbow = shoulder + (axis * cosShoulder + bend * sinShoulder) * _upperLength;

            _upper.rotation = Quaternion.FromToRotation(_lower.position - shoulder, elbow - shoulder) * _upper.rotation;
            Vector3 elbowNow = _lower.position;
            Vector3 wrist = shoulder + axis * reach;
            _lower.rotation = Quaternion.FromToRotation(_hand.position - elbowNow, wrist - elbowNow) * _lower.rotation;
        }
    }
}
