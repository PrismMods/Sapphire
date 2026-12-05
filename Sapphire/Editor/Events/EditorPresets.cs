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

        private static RectTransform _content;
        internal static bool Dirty;   // the Inspector window redraws when set
        private static int _renameIdx = -1;
        private static TMPro.TMP_InputField _renameField;
        // which preset is currently LOADED as the capture (accent row); a fresh manual capture
        // (buffer version moved without us) clears it
        private static int _loadedIdx = -1;
        private static int _loadedVersion = -1;
        private static readonly List<RoundedRectGraphic> _rowBgs = new List<RoundedRectGraphic>();

        internal static void Tick()
        {
            if (_loadedIdx >= 0 && EditorToolbar.InspectorVersion != _loadedVersion)
            { _loadedIdx = -1; SyncTints(); }
        }

        internal static void Dispose()
        {
            _content = null; _renameField = null; _renameIdx = -1;
            _rowBgs.Clear();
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
        private static void SaveCurrent() => Save(EditorToolbar.InspectorBuffer, null);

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
            SyncTints();
        }

        private static void SyncTints()
        {
            for (int i = 0; i < _rowBgs.Count; i++)
            {
                if (_rowBgs[i] == null) continue;
                _rowBgs[i].color = i == _loadedIdx
                    ? new Color(Theme.Accent.r, Theme.Accent.g, Theme.Accent.b, 0.45f)
                    : new Color(1f, 1f, 1f, 0.05f);
            }
        }

        // ── UI ──────────────────────────────────────────────────────────────
        // The preset rows and the save button, into the Inspector window's content from y down.
        internal static float Render(RectTransform content, float x, float y, float w, float rowH, float gap)
        {
            _content = content;
            _renameField = null; // _renameIdx survives: the redraw is what RENDERS rename mode
            _rowBgs.Clear();
            var s = MainClass.Settings;
            if (s == null) return y;
            if (s.EventPresets.Count == 0)
            {
                MakeLabel(Loc.T("(none — capture a tile, then Save)"), x, y, w, rowH);
                y -= rowH + gap;
            }
            for (int i = 0; i < s.EventPresets.Count; i++)
            {
                MakePresetRow(s.EventPresets[i], i, x, y, w, rowH);
                y -= rowH + gap;
            }
            MakeButton(Loc.T("+ Save capture"), x, y, w, rowH, SaveCurrent);
            y -= rowH + gap;
            SyncTints();
            return y;
        }

        private static void MakePresetRow(EventPreset preset, int idx, float x, float y, float w, float h)
        {
            var rowGo = new GameObject("Row" + idx, typeof(RectTransform));
            rowGo.transform.SetParent(_content, false);
            var rr = (RectTransform)rowGo.transform;
            rr.anchorMin = rr.anchorMax = new Vector2(0f, 1f);
            rr.pivot = new Vector2(0f, 1f);
            rr.anchoredPosition = new Vector2(x, y);
            rr.sizeDelta = new Vector2(w, h);
            var bg = rowGo.AddComponent<RoundedRectGraphic>();
            bg.Radius = 6f;
            bg.color = new Color(1f, 1f, 1f, 0.05f);
            bg.raycastTarget = true;
            while (_rowBgs.Count <= idx) _rowBgs.Add(null);
            _rowBgs[idx] = bg;

            if (_renameIdx == idx)
            {
                // inline rename: field replaces the label; Enter/typing-end commits
                var txtGo = new GameObject("Text", typeof(RectTransform));
                txtGo.transform.SetParent(rowGo.transform, false);
                var tr = (RectTransform)txtGo.transform;
                tr.anchorMin = Vector2.zero; tr.anchorMax = Vector2.one;
                tr.offsetMin = new Vector2(8f, 0f); tr.offsetMax = new Vector2(-30f, 0f);
                var txt = UIBuilder.Tmp(txtGo, preset.Name, 13f, TextAnchor.MiddleLeft, Theme.Text);
                txt.richText = false;
                _renameField = UIBuilder.BuildInputField(rowGo, txt);
                _renameField.lineType = TMPro.TMP_InputField.LineType.SingleLine;
                _renameField.text = preset.Name;
                _renameField.onEndEdit.AddListener(t =>
                {
                    if (!string.IsNullOrEmpty(t)) preset.Name = t;
                    _renameIdx = -1;
                    Dirty = true; // redraw with the new name
                });
                _renameField.Select();
                _renameField.ActivateInputField();
            }
            else
            {
                var lblGo = new GameObject("L", typeof(RectTransform));
                lblGo.transform.SetParent(rowGo.transform, false);
                var lr = (RectTransform)lblGo.transform;
                lr.anchorMin = Vector2.zero; lr.anchorMax = Vector2.one;
                lr.offsetMin = new Vector2(8f, 0f); lr.offsetMax = new Vector2(-30f, 0f);
                var lbl = UIBuilder.Tmp(lblGo,
                    preset.Name + "  ·  " + preset.Events.Count, 13f, TextAnchor.MiddleLeft, Theme.Text);
                lbl.raycastTarget = false;

                /* Load on PRESS. A pointer-click needs the press and release on one live object
                   with no drag in between, and something on this window cancelled the first one —
                   it took two clicks to switch presets. A press can't be cancelled. */
                rowGo.AddComponent<UI.SearchRowDown>().OnDown = () => LoadPreset(preset, idx);
                UI.ClickHandler.Attach(rowGo, null).OnRightClick = () => { _renameIdx = idx; Dirty = true; };
            }

            // delete ×
            var delGo = new GameObject("Del", typeof(RectTransform));
            delGo.transform.SetParent(rowGo.transform, false);
            var dr = (RectTransform)delGo.transform;
            dr.anchorMin = dr.anchorMax = new Vector2(1f, 0.5f);
            dr.pivot = new Vector2(1f, 0.5f);
            dr.anchoredPosition = new Vector2(-4f, 0f);
            dr.sizeDelta = new Vector2(22f, 22f);
            var dbg = delGo.AddComponent<RoundedRectGraphic>();
            dbg.Radius = 5f;
            dbg.color = new Color(1f, 1f, 1f, 0.04f);
            dbg.raycastTarget = true;
            var dlGo = new GameObject("L", typeof(RectTransform));
            dlGo.transform.SetParent(delGo.transform, false);
            var dlr = (RectTransform)dlGo.transform;
            dlr.anchorMin = Vector2.zero; dlr.anchorMax = Vector2.one;
            dlr.offsetMin = Vector2.zero; dlr.offsetMax = Vector2.zero;
            var dl = UIBuilder.Tmp(dlGo, "×", 13f, TextAnchor.MiddleCenter, Theme.TextMuted);
            dl.raycastTarget = false;
            UI.ClickHandler.Attach(delGo, () =>
            {
                var s = MainClass.Settings;
                if (s != null && idx < s.EventPresets.Count) s.EventPresets.RemoveAt(idx);
                _loadedIdx = -1; // indices shifted; the capture buffer itself is untouched
                Dirty = true;
            });
        }

        private static void MakeLabel(string text, float x, float y, float w, float h)
        {
            var go = new GameObject("Lbl", typeof(RectTransform));
            go.transform.SetParent(_content, false);
            var r = (RectTransform)go.transform;
            r.anchorMin = r.anchorMax = new Vector2(0f, 1f);
            r.pivot = new Vector2(0f, 1f);
            r.anchoredPosition = new Vector2(x, y);
            r.sizeDelta = new Vector2(w, h);
            var lbl = UIBuilder.Tmp(go, text, 12f, TextAnchor.MiddleLeft, Theme.TextMuted);
            lbl.raycastTarget = false;
        }

        private static GameObject MakeButton(string text, float x, float y, float w, float h, Action onClick)
        {
            var go = new GameObject("Btn", typeof(RectTransform));
            go.transform.SetParent(_content, false);
            var r = (RectTransform)go.transform;
            r.anchorMin = r.anchorMax = new Vector2(0f, 1f);
            r.pivot = new Vector2(0f, 1f);
            r.anchoredPosition = new Vector2(x, y);
            r.sizeDelta = new Vector2(w, h);
            var bg = go.AddComponent<RoundedRectGraphic>();
            bg.Radius = 6f;
            bg.color = new Color(1f, 1f, 1f, 0.08f);
            bg.BorderWidth = 1f;
            bg.BorderColor = new Color(1f, 1f, 1f, 0.12f);
            bg.raycastTarget = true;
            var lblGo = new GameObject("L", typeof(RectTransform));
            lblGo.transform.SetParent(go.transform, false);
            var lr = (RectTransform)lblGo.transform;
            lr.anchorMin = Vector2.zero; lr.anchorMax = Vector2.one;
            lr.offsetMin = Vector2.zero; lr.offsetMax = Vector2.zero;
            var lbl = UIBuilder.Tmp(lblGo, text, 13f, TextAnchor.MiddleCenter, Theme.Text);
            lbl.raycastTarget = false;
            UI.ClickHandler.Attach(go, onClick);
            return go;
        }
    }
}
