using System;
using System.Collections.Generic;
using ADOFAI;

namespace Sapphire
{
    /* The level's tempo map, kept as an EditorComment on floor 0 ("sapphire-tempo v1 ...") so it
       saves with the level: LevelData drops unknown keys, a comment survives. Get is rescanned once
       a frame and decoded only when the text changes; the map it returns is shared, so Clone it
       before editing. */
    internal static class TempoMapStore
    {
        private static readonly List<string> _texts = new List<string>();
        private static string _text;
        private static TempoMap _map;
        private static scnEditor _ed;
        private static int _frame = -1, _count;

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
            if (f == _frame && ed == _ed) return;
            _frame = f; _ed = ed;
            _texts.Clear();
            if (ed != null && ed.events != null)
                foreach (var e in ed.events) if (Ours(e, out var s)) _texts.Add(s);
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
