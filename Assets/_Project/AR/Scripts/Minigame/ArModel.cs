using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace NightShiftJanitor.AR
{
    /// <summary>
    /// Puts a character model of the game on the AR mini map: no game scripts, colliders, sounds or lights, scaled to a
    /// height in map metres, standing on the floor at its parent's origin, animated on the real-time clock.
    /// </summary>
    public static class ArModel
    {
        public static Transform Spawn(GameObject prefab, Transform parent, float height, out Animator animator)
        {
            var go = Object.Instantiate(prefab, parent, false);
            go.name = prefab.name;
            foreach (var c in go.GetComponentsInChildren<Collider>(true)) Object.Destroy(c);
            foreach (var c in go.GetComponentsInChildren<Rigidbody>(true)) Object.Destroy(c);
            foreach (var c in go.GetComponentsInChildren<MonoBehaviour>(true)) Object.Destroy(c);
            foreach (var c in go.GetComponentsInChildren<AudioSource>(true)) Object.Destroy(c);
            foreach (var c in go.GetComponentsInChildren<Light>(true)) Object.Destroy(c);
            foreach (var r in go.GetComponentsInChildren<SkinnedMeshRenderer>(true)) r.updateWhenOffscreen = true;
            animator = go.GetComponentInChildren<Animator>(true);
            if (animator != null) Configure(animator);
            Fit(go.transform, parent, height);
            return go.transform;
        }

        /// <summary>An Animator on the model root, for playing a clip directly (models imported without a controller).</summary>
        public static Animator EnsureAnimator(Transform model)
        {
            var animator = model.GetComponent<Animator>();
            if (animator == null) animator = model.gameObject.AddComponent<Animator>();
            Configure(animator);
            return animator;
        }

        static void Configure(Animator animator)
        {
            animator.updateMode = AnimatorUpdateMode.UnscaledTime;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            animator.applyRootMotion = false;
        }

        /// <summary>Plays <paramref name="clip"/> on <paramref name="animator"/> through a playable graph on the real-time
        /// clock (the graph is destroyed with the animator's object by <see cref="ClipLoop"/>).</summary>
        public static ClipLoop Loop(Animator animator, AnimationClip clip) => new ClipLoop(animator, clip);

        /// <summary>
        /// Scales the model so its height is <paramref name="height"/> and puts its feet on the parent's origin, centred.
        /// Bounds come from the meshes in the parent's local space, so a tilted or scaled map does not distort them.
        /// </summary>
        static void Fit(Transform model, Transform parent, float height)
        {
            if (!TryLocalBounds(model, parent, out var bounds) || bounds.size.y < 1e-5f) return;
            float factor = height / bounds.size.y;
            model.localScale *= factor;
            model.localPosition = new Vector3(-bounds.center.x, -bounds.min.y, -bounds.center.z) * factor;
        }

        static bool TryLocalBounds(Transform model, Transform parent, out Bounds bounds)
        {
            var result = new Bounds();
            bool any = false;
            Matrix4x4 toLocal = parent.worldToLocalMatrix;
            void Add(Mesh mesh, Transform t)
            {
                if (mesh == null) return;
                Matrix4x4 m = toLocal * t.localToWorldMatrix;
                Bounds b = mesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var corner = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    var p = m.MultiplyPoint3x4(corner);
                    if (!any) { result = new Bounds(p, Vector3.zero); any = true; }
                    else result.Encapsulate(p);
                }
            }
            foreach (var filter in model.GetComponentsInChildren<MeshFilter>(true)) Add(filter.sharedMesh, filter.transform);
            foreach (var skinned in model.GetComponentsInChildren<SkinnedMeshRenderer>(true)) Add(skinned.sharedMesh, skinned.transform);
            bounds = result;
            return any;
        }
    }

    /// <summary>One looping clip on an animator, on the real-time clock; can be frozen (speed 0) and resumed.</summary>
    public sealed class ClipLoop
    {
        PlayableGraph _graph;
        AnimationClipPlayable _clip;
        readonly float _length;

        public ClipLoop(Animator animator, AnimationClip clip)
        {
            _length = Mathf.Max(0.05f, clip.length);
            _graph = PlayableGraph.Create("AR " + clip.name);
            _graph.SetTimeUpdateMode(DirectorUpdateMode.UnscaledGameTime);
            var output = AnimationPlayableOutput.Create(_graph, "Animation", animator);
            _clip = AnimationClipPlayable.Create(_graph, clip);
            _clip.SetApplyFootIK(false);
            output.SetSourcePlayable(_clip);
            _graph.Play();
        }

        public float Speed
        {
            set { if (_clip.IsValid()) _clip.SetSpeed(value); }
        }

        /// <summary>Wraps the clip time (clips imported without Loop Time stop at their end otherwise).</summary>
        public void Tick()
        {
            if (_clip.IsValid() && _clip.GetTime() > _length) _clip.SetTime(_clip.GetTime() % _length);
        }

        public void Destroy()
        {
            if (_graph.IsValid()) _graph.Destroy();
        }
    }
}
