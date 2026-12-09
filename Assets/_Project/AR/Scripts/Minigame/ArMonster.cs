using System;
using UnityEngine;

namespace NightShiftJanitor.AR
{
    public enum ArMonsterKind { Smilly, Snatcher, Marce }

    /// <summary>Game model and animation of one monster kind (set on ArMinigameController).</summary>
    [Serializable]
    public sealed class ArMonsterLook
    {
        public GameObject model;
        [Tooltip("Looped while the monster moves (models without their own Animator controller). Optional.")]
        public AnimationClip loop;
        [Tooltip("Height as a multiple of the janitor's.")]
        [Range(0.5f, 2f)] public float heightScale = 1f;
    }

    /// <summary>
    /// A monster of the game on the AR mini map, with the rule it has in the PC game:
    /// - Smilly is invisible in the dark; the flashlight reveals it, and only then can it be banished. Walking into it
    ///   unseen is a scare.
    /// - Snatcher (weeping angel) only moves while it is not lit, straight at the janitor; lit, it freezes and can be
    ///   banished. If it reaches the janitor it is a scare.
    /// - Marce runs away from the janitor; corner her and hold to banish.
    /// The controller ticks it (real-time clock), decides who is lit and runs the banishing.
    /// </summary>
    public sealed class ArMonster : MonoBehaviour
    {
        public ArMonsterKind Kind { get; private set; }
        public bool Banished { get; private set; }
        public float Progress { get; private set; }
        /// <summary>Seen by the player right now (Smilly only when revealed).</summary>
        public bool Visible => Kind != ArMonsterKind.Smilly || _reveal > 0.5f;
        /// <summary>Can be banished now (when the janitor is in reach).</summary>
        public bool Banishable => !Banished && Visible && (Kind != ArMonsterKind.Snatcher || _lit);
        public float Height { get; private set; }

        static readonly Color SmillyColour = new Color(0.75f, 0.35f, 1f);
        static readonly Color SnatcherColour = new Color(1f, 0.2f, 0.15f);
        static readonly Color MarceColour = new Color(1f, 0.45f, 0.7f);

        Transform _model;
        Renderer[] _renderers;
        Renderer _ring;
        ClipLoop _clip;
        Animator _animator;
        Color _colour;
        Rect _walkable;
        Func<Vector3, bool> _canStand;
        float _speed;
        Vector3 _home;
        Vector3 _wander;
        float _nextWander;
        float _reveal;
        bool _lit;
        bool _targeted;
        float _banishedAt = -1f;
        float _scareCooldownUntil;
        float _phase;

        public static ArMonster Create(Transform areaRoot, ArMonsterKind kind, ArMonsterLook look, Vector3 position, float height,
            float speed, Rect walkable, Func<Vector3, bool> canStand, Material primitiveMaterial, Material zoneMaterial, float ringRadius)
        {
            var go = new GameObject(kind.ToString());
            go.transform.SetParent(areaRoot, false);
            go.transform.localPosition = position;
            go.transform.localRotation = Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f);
            var monster = go.AddComponent<ArMonster>();
            monster.Kind = kind;
            monster.Height = height;
            monster._speed = speed;
            monster._walkable = walkable;
            monster._canStand = canStand;
            monster._home = position;
            monster._wander = position;
            monster._phase = UnityEngine.Random.value * 6f;
            monster._colour = kind == ArMonsterKind.Smilly ? SmillyColour : kind == ArMonsterKind.Snatcher ? SnatcherColour : MarceColour;
            monster.Build(look, primitiveMaterial, zoneMaterial, ringRadius);
            return monster;
        }

        void Build(ArMonsterLook look, Material primitiveMaterial, Material zoneMaterial, float ringRadius)
        {
            if (look != null && look.model != null)
            {
                _model = ArModel.Spawn(look.model, transform, Height, out _animator);
                if (look.loop != null)
                {
                    _animator = ArModel.EnsureAnimator(_model);
                    _clip = ArModel.Loop(_animator, look.loop);
                }
            }
            else
            {
                // no model assigned: a dark figure, so the minigame still works
                var body = ArPrimitives.Create(PrimitiveType.Capsule, transform, primitiveMaterial, _colour * 0.4f).transform;
                body.localScale = new Vector3(Height * 0.35f, Height * 0.5f, Height * 0.35f);
                body.localPosition = new Vector3(0f, Height * 0.5f, 0f);
                _model = body;
            }
            _renderers = _model.GetComponentsInChildren<Renderer>(true);

            bool soft = zoneMaterial != null;
            var ring = ArPrimitives.Create(PrimitiveType.Cylinder, transform, soft ? zoneMaterial : primitiveMaterial, WithAlpha(0.2f));
            ring.name = "Banish Zone";
            ring.transform.localScale = new Vector3(ringRadius * 2f, soft ? 0.01f : 0.002f, ringRadius * 2f);
            ring.transform.localPosition = new Vector3(0f, 0.05f, 0f);
            _ring = ring.GetComponent<Renderer>();
            _ring.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _ring.receiveShadows = false;
            if (Kind == ArMonsterKind.Smilly) SetShown(false, false);
        }

        public void SetTargeted(bool targeted) => _targeted = targeted;

        /// <summary>
        /// One frame of behaviour. <paramref name="lit"/>: inside the flashlight cone. Returns true when the monster
        /// scares the janitor this frame (Snatcher reaching him, or walking into Smilly unseen).
        /// </summary>
        public bool Tick(float dt, Vector3 janitor, bool lit, float catchDistance, float fleeDistance)
        {
            if (Banished) return TickBanished();
            _lit = lit;
            _phase += dt * 3f;
            _clip?.Tick();
            Vector3 toJanitor = janitor - transform.localPosition;
            toJanitor.y = 0f;
            float distance = toJanitor.magnitude;
            bool scare = false;

            switch (Kind)
            {
                case ArMonsterKind.Smilly:
                    _reveal = Mathf.MoveTowards(_reveal, lit ? 1f : 0f, dt * (lit ? 2.5f : 0.5f));
                    // half revealed it flickers in and out, like the lights in the game
                    bool flicker = _reveal > 0.05f && _reveal < 0.95f;
                    SetShown(flicker ? Mathf.Repeat(_phase * 5f, 1f) < _reveal : _reveal >= 0.95f, true);
                    Wander(dt, 0.35f);
                    if (!Visible && distance < catchDistance && ArTime.Now >= _scareCooldownUntil)
                    {
                        scare = true;
                        _scareCooldownUntil = ArTime.Now + 3f;
                        _reveal = 1f;   // the scare shows it
                    }
                    break;

                case ArMonsterKind.Snatcher:
                    if (_clip != null) _clip.Speed = lit ? 0f : 1f;
                    if (_animator != null && _clip == null) _animator.speed = lit ? 0f : 1f;
                    if (!lit && ArTime.Now >= _scareCooldownUntil)
                    {
                        if (distance > 1e-3f) Step(toJanitor / distance, _speed * dt);
                        if (distance < catchDistance)
                        {
                            scare = true;
                            _scareCooldownUntil = ArTime.Now + 2.5f;
                            transform.localPosition = _home;   // it goes back into the dark
                        }
                    }
                    break;

                case ArMonsterKind.Marce:
                    if (distance < fleeDistance && distance > 1e-3f) Step(-toJanitor / distance, _speed * dt);
                    else Wander(dt, 0.4f);
                    break;
            }
            UpdateRing();
            return scare;
        }

        /// <summary>Adds banishing (0..1 per call total); true when this call finished it.</summary>
        public bool AddBanish(float amount)
        {
            if (!Banishable) return false;
            Progress = Mathf.Clamp01(Progress + amount);
            if (Progress < 1f) return false;
            Banished = true;
            _banishedAt = ArTime.Now;
            SetShown(true, true);
            return true;
        }

        public void ResetBanish()
        {
            if (!Banished) Progress = 0f;
        }

        void Wander(float dt, float speedScale)
        {
            if (ArTime.Now >= _nextWander || (new Vector2(_wander.x - transform.localPosition.x, _wander.z - transform.localPosition.z)).sqrMagnitude < 0.25f)
            {
                _nextWander = ArTime.Now + UnityEngine.Random.Range(2f, 4f);
                var offset = UnityEngine.Random.insideUnitCircle * Height * 2.5f;
                _wander = _home + new Vector3(offset.x, 0f, offset.y);
            }
            Vector3 d = _wander - transform.localPosition;
            d.y = 0f;
            if (d.sqrMagnitude > 1e-4f) Step(d.normalized, _speed * speedScale * dt);
        }

        /// <summary>Moves on the reachable floor, sliding along its edge, facing where it goes.</summary>
        void Step(Vector3 direction, float distance)
        {
            Vector3 current = transform.localPosition;
            Vector3 next = current + direction * distance;
            next.x = Mathf.Clamp(next.x, _walkable.xMin, _walkable.xMax);
            next.z = Mathf.Clamp(next.z, _walkable.yMin, _walkable.yMax);
            if (_canStand != null && !_canStand(next) && _canStand(current))
            {
                var alongX = new Vector3(next.x, current.y, current.z);
                var alongZ = new Vector3(current.x, current.y, next.z);
                next = _canStand(alongX) ? alongX : _canStand(alongZ) ? alongZ : current;
            }
            transform.localPosition = next;
            if (direction.sqrMagnitude > 1e-6f)
                transform.localRotation = Quaternion.Slerp(transform.localRotation, Quaternion.LookRotation(direction), ArTime.Delta * 8f);
        }

        bool TickBanished()
        {
            float t = (ArTime.Now - _banishedAt) / 0.7f;
            transform.localScale = Vector3.one * Mathf.Max(0f, 1f - t);
            if (_model != null) _model.localRotation = Quaternion.Euler(0f, t * 540f, 0f);
            ArPrimitives.Tint(_ring, WithAlpha(Mathf.Lerp(0.6f, 0f, t)));
            if (t >= 1f) gameObject.SetActive(false);
            return false;
        }

        void UpdateRing()
        {
            if (_ring == null) return;
            if (!Visible)
            {
                _ring.enabled = false;
                return;
            }
            _ring.enabled = true;
            float pulse = 0.5f + 0.5f * Mathf.Sin(_phase);
            float alpha = (_targeted ? (Banishable ? 0.34f : 0.2f) : 0.1f) * (0.75f + 0.25f * pulse) + Progress * 0.3f;
            ArPrimitives.Tint(_ring, WithAlpha(alpha));
        }

        void SetShown(bool shown, bool ringToo)
        {
            if (_renderers == null) return;
            foreach (var r in _renderers) if (r != null) r.enabled = shown;
            if (ringToo && _ring != null && !shown) _ring.enabled = false;
        }

        Color WithAlpha(float alpha) => new Color(_colour.r, _colour.g, _colour.b, alpha);

        void OnDestroy() => _clip?.Destroy();
    }
}
