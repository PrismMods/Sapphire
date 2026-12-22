using System;
using System.Collections.Generic;
using ADOFAI;

namespace Sapphire
{
    /* The level's tempo map, kept as an EditorComment on floor 0 ("sapphire-tempo v1 ...") so it
       saves with the level: LevelData drops unknown keys, a comment survives. Get rescans when the
       level's event list is another one or has another length, and a few times a second; it decodes
       only when the text changes. The map it returns is shared, so Clone it before editing. */
    internal static class TempoMapStore
    {
        private static readonly List<string> _texts = new List<string>();
        private static string _text;
        private static TempoMap _map;
        private static List<LevelEvent> _events;
        private static int _frame = -1, _seen, _count;

        private static bool Ours(LevelEvent e, out string text)
        {
            text = null;
            if (e == null || e.floor != 0 || e.eventType != LevelEventType.EditorComment) return false;
            try { text = e["comment"] as string; } catch { }
            return text != null && text.StartsWith(TempoMap.Prefix, StringComparison.Ordinal);
        }

        private static void Scan(scnEditor ed)
        {
            int f = UnityEngine.Time.frameCount;
            List<LevelEvent> events = ed != null ? ed.events : null;
            int n = events != null ? events.Count : 0;
            if (_frame >= 0 && f - _frame < 15 && ReferenceEquals(events, _events) && n == _seen) return;
            _frame = f; _events = events; _seen = n;
            _texts.Clear();
            if (events != null)
                foreach (var e in events) if (Ours(e, out var s)) _texts.Add(s);
            _count = _texts.Count;
            int i = TempoMap.FirstOf(_texts);
            string t = i >= 0 ? _texts[i] : null;
            if (t != _text) { _text = t; _map = t != null ? TempoMap.Decode(t) : null; }
        }

        internal static TempoMap Get(scnEditor ed) { Scan(ed); return _map; }

        // Map comments on floor 0: more than one (a pasted tile 0) means only the first is used.
        internal static int Count(scnEditor ed) { Scan(ed); return _count; }

        // Null or empty removes the map. The caller owns the SaveStateScope.
        internal static void Set(scnEditor ed, TempoMap map)
        {
            if (ed == null || ed.events == null) return;
            ed.events.RemoveAll(e => Ours(e, out _));
            if (map != null && map.Points.Count > 0)
            {
                var c = new LevelEvent(0, LevelEventType.EditorComment);
                c["comment"] = map.Encode();
                ed.events.Add(c);
            }
            _frame = -1;
        }
    }
}
