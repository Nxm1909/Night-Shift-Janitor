using UnityEngine;

namespace NightShiftJanitor.Audio
{
    /// <summary>
    /// Plays a dropped item's sound when it first lands (its own clip, or the shared ItemDrop sound), louder for a
    /// harder hit. An item without a Rigidbody does not fall, so it sounds at once. Removes itself afterwards.
    /// </summary>
    public sealed class DropImpactSound : MonoBehaviour
    {
        private AudioClip _clip;
        private float _giveUpAt;

        public static void Attach(GameObject item, AudioClip clip)
        {
            if (item == null) return;
            Rigidbody body = item.GetComponentInChildren<Rigidbody>();
            if (body == null || body.isKinematic)
            {
                Play(clip, item.transform.position, 1f);
                return;
            }
            var sound = body.gameObject.AddComponent<DropImpactSound>();
            sound._clip = clip;
            sound._giveUpAt = Time.time + 3f;
        }

        private void OnCollisionEnter(Collision collision)
        {
            float hit = Mathf.InverseLerp(0.3f, 4f, collision.relativeVelocity.magnitude);
            Vector3 point = collision.contactCount > 0 ? collision.GetContact(0).point : transform.position;
            Play(_clip, point, Mathf.Lerp(0.55f, 1f, hit));
            Destroy(this);
        }

        // Caught on something without ever touching a collider: stay silent.
        private void Update()
        {
            if (Time.time >= _giveUpAt) Destroy(this);
        }

        private static void Play(AudioClip clip, Vector3 position, float volume)
        {
            if (clip != null) GameSfx.PlayPickup(clip, position, volume);
            else GameSfx.PlayAt(SfxId.ItemDrop, position, volume);
        }
    }
}
