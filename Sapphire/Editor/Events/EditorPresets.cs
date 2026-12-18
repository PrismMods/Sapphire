using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;
using Sapphire.UI;

namespace Sapphire
{
    /* Saved event presets, the permanent half of the Inspector window (EditorEventTray hosts it;
       its folders are the session-only half): save the current capture as a named preset, load
       one back into the capture buffer with a click (then stamp tiles as usual), rename
       (right-click a row → inline edit, Enter commits), delete (×). Persisted in Settings as
       type-tagged key/value pairs; decoding builds a fresh default event of the type and
       overwrites only the keys it knows, so presets survive game updates that add/remove fields. */
    internal static class EditorPresets
    {
        private const char Sep = '\u001F';

        internal static bool Dirty;   // the Inspector window redraws when set
        private static int _renameIdx = -1;
        // which preset is currently LOADED as the capture (accent row); a fresh manual capture
        // (buffer version moved without us) clears it
        private static int _loadedIdx = -1;
        private static int _loadedVersion = -1;

        internal static void Tick()
        {
            if (_loadedIdx >= 0 && EditorToolbar.InspectorVersion != _loadedVersion)
            { _loadedIdx = -1; Dirty = true; }
        }

        internal static void Dispose()
        {
            _renameIdx = -1;
        }

        private static Dictionary<string, object> DataOf(ADOFAI.LevelEvent e) => e.Data();

        private static PresetEvent Encode(ADOFAI.LevelEvent e)
        {
            var p = new PresetEvent { Type = (int)e.eventType };
            var data = DataOf(e);
            if (data == null) return p;
            foreach (var kv in data)
            {
                string tag = null, val = null;
                var v = kv.Value;
                if (v is bool b) { tag = "b"; val = b ? "1" : "0"; }
                else if (v is int i) { tag = "i"; val = i.ToString(CultureInfo.InvariantCulture); }
                else if (v is long l) { tag = "i"; val = l.ToString(CultureInfo.InvariantCulture); }
                else if (v is float f) { tag = "f"; val = f.ToString("R", CultureInfo.InvariantCulture); }
                else if (v is double d) { tag = "f"; val = d.ToString("R", CultureInfo.InvariantCulture); }
                else if (v is string str) { tag = "s"; val = str; }
                else if (v is Vector2 v2)
                { tag = "v"; val = v2.x.ToString("R", CultureInfo.InvariantCulture) + "|" + v2.y.ToString("R", CultureInfo.InvariantCulture); }
                else if (v != null && v.GetType().IsEnum) { tag = "e"; val = v.ToString(); }
                if (tag != null) p.Pairs.Add(kv.Key + Sep + tag + Sep + val);
            }
            return p;
        }

        private static ADOFAI.LevelEvent Decode(PresetEvent p)
        {
            var ev = new ADOFAI.LevelEvent(0, (ADOFAI.LevelEventType)p.Type); // default-populated
            var data = DataOf(ev);
            if (data == null) return ev;
            foreach (var pair in p.Pairs)
            {
                var parts = pair.Split(Sep);
                if (parts.Length != 3) continue;
                string key = parts[0], tag = parts[1], val = parts[2];
                if (!data.TryGetValue(key, out var cur)) continue; // key gone in this game version
                try
                {
                    switch (tag)
                    {
                        case "b": ev[key] = val == "1"; break;
                        case "i": ev[key] = int.Parse(val, CultureInfo.InvariantCulture); break;
                        case "f": ev[key] = float.Parse(val, CultureInfo.InvariantCulture); break;
                        case "s": ev[key] = val; break;
                        case "v":
                            var xy = val.Split('|');
                            ev[key] = new Vector2(
                                float.Parse(xy[0], CultureInfo.InvariantCulture),
                                float.Parse(xy[1], CultureInfo.InvariantCulture));
                            break;
                        case "e":
                            if (cur != null && cur.GetType().IsEnum)
                                ev[key] = Enum.Parse(cur.GetType(), val);
                            break;
                    }
                }
                catch { } // one bad field shouldn't kill the preset
            }
            return ev;
        }

        // ── actions ─────────────────────────────────────────────────────────
        internal static void SaveCapture() => Save(EditorToolbar.InspectorBuffer, null);

        // A preset of copies of `evs`: the current capture, or a session folder kept for good.
        internal static void Save(IList<ADOFAI.LevelEvent> evs, string name)
        {
            var s = MainClass.Settings;
            if (s == null || evs == null || evs.Count == 0) return;
            var preset = new EventPreset
            {
                Name = string.IsNullOrEmpty(name) ? Loc.T("Preset") + " " + (s.EventPresets.Count + 1) : name
            };
            foreach (var e in evs) if (e != null) preset.Events.Add(Encode(e));
            s.EventPresets.Add(preset);
            Dirty = true;
        }

        private static void LoadPreset(EventPreset p, int idx)
        {
            var evs = new List<ADOFAI.LevelEvent>();
            foreach (var pe in p.Events)
            {
                try { evs.Add(Decode(pe)); }
                catch (Exception ex) { SapphireLog.Log("Presets: decode failed: " + ex.Message); }
            }
            EditorToolbar.LoadInspectorBuffer(evs);
            /* Arm the tool, the way copying from the event panel already does. The panel can be
               floated open without the inspector tool, and a preset loaded there went into a
               buffer that only the inspector tool's right-click reads — so it looked loaded and
               could not be pasted until the charter went and opened the tool by hand. */
            EditorToolbar.ArmInspector();
            _loadedIdx = idx;
            _loadedVersion = EditorToolbar.InspectorVersion;
            Dirty = true;
        }

        // The Inspector window's preset rows (EditorPanels.Tray draws them).
        internal static List<UI.EditorPanels.Preset> Rows()
        {
            var rows = new List<UI.EditorPanels.Preset>();
            var s = MainClass.Settings;
            if (s == null) return rows;
            for (int i = 0; i < s.EventPresets.Count; i++)
            {
                var preset = s.EventPresets[i];
                int idx = i;
                rows.Add(new UI.EditorPanels.Preset
                {
                    Name = preset.Name, Count = preset.Events.Count,
                    Loaded = idx == _loadedIdx, Renaming = idx == _renameIdx,
                    Rename = t =>
                    {
                        if (!string.IsNullOrEmpty(t)) preset.Name = t;
                        _renameIdx = -1;
                        Dirty = true;
                    },
                    Remove = () =>
                    {
                        var now = MainClass.Settings;
                        if (now != null && idx < now.EventPresets.Count) now.EventPresets.RemoveAt(idx);
                        _loadedIdx = -1; // indices shifted; the capture buffer itself is untouched
                        Dirty = true;
                    },
                    /* Load on PRESS. A pointer-click needs the press and release on one live object
                       with no drag in between, and something on this window cancelled the first one —
                       it took two clicks to switch presets. A press can't be cancelled. */
                    Hook = go =>
                    {
                        go.AddComponent<UI.SearchRowDown>().OnDown = () => LoadPreset(preset, idx);
                        UI.ClickHandler.Attach(go, null).OnRightClick = () => { _renameIdx = idx; Dirty = true; };
                    }
                });
            }
            return rows;
        }
    }
}
