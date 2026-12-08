using System;
using System.Collections.Generic;
using UnityEngine;

namespace NightShiftJanitor.UI
{
    /// <summary>
    /// Where each touch control sits and how big it is. Defaults are authored for a 1920x1080 reference canvas;
    /// the player's own layout (Settings &gt; Controls &gt; Touch layout) is saved in PlayerPrefs as offsets from the
    /// same anchors, so it keeps its corner on any screen shape.
    /// </summary>
    public static class TouchLayout
    {
        public const string PrefKey = "NSJ.Mobile.TouchLayout";
        public const float MinScale = .6f, MaxScale = 1.6f, MinOpacity = .3f;

        /// <summary>A control's authored placement: corner anchor, offset from it and diameter.</summary>
        public readonly struct Slot
        {
            public readonly string Id;
            public readonly Vector2 Anchor;
            public readonly Vector2 Position;
            public readonly float Size;
            public readonly string LabelVi, LabelEn;

            public Slot(string id, Vector2 anchor, Vector2 position, float size, string vi, string en)
            {
                Id = id; Anchor = anchor; Position = position; Size = size; LabelVi = vi; LabelEn = en;
            }
        }

        public const string Joystick = "joystick", Run = "run", Crouch = "crouch", Pause = "pause",
            Interact = "interact", Jump = "jump", Use = "use", Drop = "drop";

        private static readonly Vector2 BottomLeft = Vector2.zero, BottomRight = new Vector2(1f, 0f), TopRight = Vector2.one;

        /// <summary>
        /// Default layout: joystick and RUN on the left above the stress brain; the right cluster above the wallet;
        /// pause under the clock (the objectives own the top-left corner). The joystick's size is its diameter.
        /// </summary>
        public static readonly Slot[] Slots =
        {
            new Slot(Joystick, BottomLeft, new Vector2(290f, 340f), 270f, "DI CHUYỂN", "MOVE"),
            new Slot(Run, BottomLeft, new Vector2(110f, 610f), 112f, "CHẠY", "RUN"),
            new Slot(Pause, TopRight, new Vector2(-90f, -185f), 92f, "II", "II"),
            new Slot(Interact, BottomRight, new Vector2(-330f, 300f), 190f, "TƯƠNG\nTÁC", "INTER-\nACT"),
            new Slot(Jump, BottomRight, new Vector2(-120f, 240f), 126f, "NHẢY", "JUMP"),
            new Slot(Crouch, BottomRight, new Vector2(-120f, 410f), 112f, "NGỒI", "CROUCH"),
            new Slot(Use, BottomRight, new Vector2(-330f, 500f), 118f, "DÙNG", "USE"),
            new Slot(Drop, BottomRight, new Vector2(-525f, 200f), 100f, "BỎ", "DROP"),
        };

        [Serializable] private sealed class Entry { public string id; public float x, y, scale = 1f; }
        [Serializable] private sealed class Data { public float opacity = 1f; public List<Entry> entries = new List<Entry>(); }

        private static Data _data;
        /// <summary>Raised after the layout is saved or reset.</summary>
        public static event Action Changed;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _data = null;
            Changed = null;
        }

        private static Data Current
        {
            get
            {
                if (_data != null) return _data;
                try { _data = JsonUtility.FromJson<Data>(PlayerPrefs.GetString(PrefKey, string.Empty)); }
                catch (ArgumentException) { _data = null; }
                return _data ??= new Data();
            }
        }

        public static Slot Default(string id)
        {
            foreach (Slot slot in Slots) if (slot.Id == id) return slot;
            throw new ArgumentException("Unknown touch control " + id);
        }

        public static Vector2 Position(string id)
        {
            Entry entry = Find(id);
            return entry != null ? new Vector2(entry.x, entry.y) : Default(id).Position;
        }

        public static float Scale(string id)
        {
            Entry entry = Find(id);
            return entry != null ? Mathf.Clamp(entry.scale, MinScale, MaxScale) : 1f;
        }

        public static float Size(string id) => Default(id).Size * Scale(id);

        /// <summary>Overall opacity of the touch controls (0.3..1).</summary>
        public static float Opacity => Mathf.Clamp(Current.opacity <= 0f ? 1f : Current.opacity, MinOpacity, 1f);

        public static void Save(IEnumerable<(string id, Vector2 position, float scale)> controls, float opacity)
        {
            var data = new Data { opacity = Mathf.Clamp(opacity, MinOpacity, 1f) };
            foreach (var (id, position, scale) in controls)
                data.entries.Add(new Entry { id = id, x = position.x, y = position.y, scale = Mathf.Clamp(scale, MinScale, MaxScale) });
            _data = data;
            PlayerPrefs.SetString(PrefKey, JsonUtility.ToJson(data));
            PlayerPrefs.Save();
            Changed?.Invoke();
        }

        public static void ResetToDefault()
        {
            _data = new Data();
            PlayerPrefs.DeleteKey(PrefKey);
            Changed?.Invoke();
        }

        private static Entry Find(string id)
        {
            foreach (Entry entry in Current.entries) if (entry.id == id) return entry;
            return null;
        }
    }
}
