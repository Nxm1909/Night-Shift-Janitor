using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace NightShiftJanitor.Gameplay.HandSigil
{
    /// <summary>
    /// While the hand-sigil panel is open, a copy of the player's own right arm (the character model, sleeve and hand,
    /// nothing else) is held up in front of the camera and draws in the air: its finger tips follow a screen point (the
    /// pen), so the ink and sparkles the panel draws sit at the hand. While the pen is down the wrist presses forward a
    /// little. The copy has no Animator and lives outside the player, so nothing else poses or hides it; it glows a
    /// little by itself so it reads in a dark room. The real body is hidden meanwhile (it would show a second right arm
    /// or the held item). Runs on unscaled time (the game is paused) and after every camera script.
    /// </summary>
    [DefaultExecutionOrder(10000)]
    public sealed class FirstPersonDrawingHand : MonoBehaviour
    {
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int ColorId = Shader.PropertyToID("_Color");
        static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
        static readonly int MainTexId = Shader.PropertyToID("_MainTex");
        static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        static readonly int EmissionMapId = Shader.PropertyToID("_EmissionMap");

        [Tooltip("Where the drawing shoulder sits in the view: right, up, forward of the camera, in metres.")]
        [SerializeField] private Vector3 shoulderOffset = new Vector3(0.21f, -0.26f, -0.06f);
        [Tooltip("Distance of the drawing plane in front of the camera, as a fraction of the arm's length.")]
        [SerializeField, Range(0.5f, 1f)] private float reachFraction = 0.8f;
        [Tooltip("Hand length (wrist to finger tips) as a fraction of the forearm.")]
        [SerializeField, Range(0.4f, 1.2f)] private float handFraction = 0.72f;
        [SerializeField, Min(0.01f)] private float raiseSeconds = 0.22f;
        [SerializeField, Min(0.005f)] private float followTime = 0.035f;
        [Tooltip("Self-light of the arm copy (fraction of its own colour), so it reads in the dark.")]
        [SerializeField, Range(0f, 1f)] private float selfLight = 0.4f;

        private Animator _source;
        private Camera _view;
        private GameObject _holder;
        private Transform _root, _upper, _lower, _hand;
        private Quaternion _upperRest, _lowerRest, _handRest;
        private float _upperLength, _lowerLength;
        private readonly List<SkinnedMeshRenderer> _skins = new List<SkinnedMeshRenderer>();
        private readonly List<Material> _materials = new List<Material>();
        private readonly List<Renderer> _hiddenBody = new List<Renderer>();

        private bool _active, _hasTarget, _pinching, _hasTip;
        private Vector2 _screen;
        private float _raise, _press;
        private Vector3 _tip;

        public bool Ready => _holder != null && _upper != null && _lower != null && _hand != null && _skins.Count > 0;
        /// <summary>The arm copy is shown (between <see cref="Begin"/> and <see cref="End"/>).</summary>
        public bool Showing => _active && Ready && _holder.activeSelf;

        /// <summary>Shows a copy of the right arm of <paramref name="body"/> in front of <paramref name="view"/>.</summary>
        public bool Begin(Animator body, Camera view)
        {
            if (body == null || !body.isHuman || view == null) return false;
            if (_source != body || _holder == null) Build(body);
            if (!Ready) return false;
            _view = view;
            _active = true;
            _hasTarget = _hasTip = false;
            _raise = _press = 0f;
            SetLayer(VisibleLayer(view));
            HideBody(body, true);
            _holder.SetActive(true);
            Pose();
            return true;
        }

        /// <summary>Removes the arm copy and shows the real body again.</summary>
        public void End()
        {
            _active = false;
            _hasTarget = false;
            if (_holder != null) _holder.SetActive(false);
            HideBody(_source, false);
        }

        /// <param name="screenPoint">Pen in screen pixels, or null to hold the hand in the middle of the view.</param>
        /// <param name="pinching">The pen is down (thumb and index pinched).</param>
        public void Drive(Vector2? screenPoint, bool pinching)
        {
            _hasTarget = screenPoint.HasValue;
            if (screenPoint.HasValue) _screen = screenPoint.Value;
            _pinching = pinching;
        }

        private void LateUpdate()
        {
            if (_active && Ready && _view != null) Pose();
        }

        private void OnDisable()
        {
            if (_active) End();
        }

        private void OnDestroy()
        {
            End();
            DestroyCopy();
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
            _holder = new GameObject("HandSigilDrawingArm");
            _holder.SetActive(false);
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
                Material[] materials = skin.materials;   // copies, owned by this arm only
                foreach (Material material in materials) SelfLight(material);
                _materials.AddRange(materials);
            }

            _upperRest = _upper.localRotation;
            _lowerRest = _lower.localRotation;
            _handRest = _hand.localRotation;
            _upperLength = Vector3.Distance(_upper.position, _lower.position);
            _lowerLength = Vector3.Distance(_lower.position, _hand.position);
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

        /// <summary>Adds a little of the material's own colour as emission, so the arm is visible without light.</summary>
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
            _source = null;
        }

        /// <summary>A layer the player camera draws (Default when it can).</summary>
        private static int VisibleLayer(Camera view)
        {
            int mask = view.cullingMask;
            if ((mask & 1) != 0) return 0;
            for (int layer = 1; layer < 32; layer++)
                if ((mask & (1 << layer)) != 0 && LayerMask.LayerToName(layer) != "UI") return layer;
            return 0;
        }

        private void SetLayer(int layer)
        {
            if (_root == null) return;
            foreach (Transform t in _root.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;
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
            Transform view = _view.transform;
            float dt = Time.unscaledDeltaTime;
            _raise = Mathf.MoveTowards(_raise, 1f, dt / raiseSeconds);
            _press = Mathf.MoveTowards(_press, _pinching ? 1f : 0f, dt / 0.08f);

            // The copy faces where the camera looks, its right shoulder at a fixed place below and right of the eyes.
            _upper.localRotation = _upperRest;
            _lower.localRotation = _lowerRest;
            _hand.localRotation = _handRest;
            _root.rotation = view.rotation;
            Vector3 shoulder = view.position + view.right * shoulderOffset.x + view.up * shoulderOffset.y + view.forward * shoulderOffset.z;
            _root.position += shoulder - _upper.position;

            float reach = _upperLength + _lowerLength;
            Vector2 screen = _hasTarget ? _screen : new Vector2(_view.pixelWidth * 0.62f, _view.pixelHeight * 0.4f);
            Vector3 goal = PlanePoint(screen, reach * reachFraction) + view.forward * (0.025f * _press);   // press into the air
            Vector3 lowered = shoulder + view.forward * (reach * 0.35f) - view.up * (reach * 0.45f);
            goal = Vector3.Lerp(lowered, goal, Mathf.SmoothStep(0f, 1f, _raise));
            _tip = _hasTip ? Vector3.Lerp(_tip, goal, 1f - Mathf.Exp(-dt / followTime)) : goal;
            _hasTip = true;

            // Finger tips on the pen: the wrist sits one hand length back along the forearm (two passes, as the
            // forearm direction depends on where the wrist goes).
            float handLength = _lowerLength * handFraction;
            Vector3 along = (_tip - _upper.position).normalized;
            for (int pass = 0; pass < 2; pass++)
            {
                SolveTwoBoneArm(_tip - along * handLength, view);
                Vector3 forearm = _hand.position - _lower.position;
                if (forearm.sqrMagnitude > 1e-8f) along = forearm.normalized;
            }
            // Pen down: the wrist bends a little, as if pressing the pinched fingers forward.
            if (_press > 0f) _hand.rotation = Quaternion.AngleAxis(14f * _press, view.right) * _hand.rotation;
        }

        /// <summary>A point on the plane <paramref name="distance"/> in front of the camera, under the screen point.</summary>
        private Vector3 PlanePoint(Vector2 screen, float distance)
        {
            Ray ray = _view.ScreenPointToRay(screen);
            float along = Mathf.Max(0.2f, Vector3.Dot(ray.direction, _view.transform.forward));
            return ray.GetPoint(distance / along);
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
