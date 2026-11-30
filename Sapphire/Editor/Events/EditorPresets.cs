using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;
using Sapphire.UI;

namespace Sapphire
{
    /* Event presets for the Inspector tool: save the current capture as a named preset, load one
       back into the capture buffer with a click (then stamp tiles as usual), rename (right-click
       a row → inline edit, Enter commits), delete (×). Persisted in Settings as type-tagged
       key/value pairs; decoding builds a fresh default event of the type and overwrites only the
       keys it knows, so presets survive game updates that add/remove fields. A floating window:
       follows the Inspector tool by default, or stays up on its own (EventPresetsFloating). */
    internal static class EditorPresets
    {
        private const char Sep = '\u001F';

        private static readonly PanelKit K = new PanelKit("SapphirePresets", 906, PanelW, focusable: true);
        private const float PanelW = 250f, HeaderH = 28f;
        private static Vector2 _size = new Vector2(PanelW, 300f);
        private static RectTransform _viewport, _content;
        private static float _scroll;
        // Closed with × while pinned open; re-arming the Inspector tool brings it back.
        private static bool _closed, _lastInspector;
        private static int _shownCount = -1;
        private static int _renameIdx = -1;
        private static TMPro.TMP_InputField _renameField;
        // which preset is currently LOADED as the capture (accent row); a fresh manual capture
        // (buffer version moved without us) clears it
        private static int _loadedIdx = -1;
        private static int _loadedVersion = -1;
        private static readonly List<RoundedRectGraphic> _rowBgs = new List<RoundedRectGraphic>();

        internal static void Tick()
        {
            scnEditor ed = null;
            try { ed = scnEditor.instance; } catch { }
            var s = MainClass.Settings;
            bool tool = false;
            try { tool = EditorToolbar.InspectorActive; } catch { }
            if (tool && !_lastInspector) _closed = false;
            _lastInspector = tool;
            bool want = ed != null && !ed.playMode && s != null && MainClass.EditorSuiteOn
                        && (tool || s.EventPresetsFloating) && !_closed;
            if (!want) { K.Show(false); _renameIdx = -1; return; }

            if (!K.Built) { BuildShell(); _shownCount = -1; }
            if (_shownCount != s.EventPresets.Count || _content == null || _content.childCount == 0)
                Rebuild(s);
            K.Show(true);
            TickScroll();
            TickResize();
            if (EditorToolbar.InspectorVersion != _loadedVersion && _loadedIdx >= 0)
            { _loadedIdx = -1; SyncTints(); }
        }

        internal static void Dispose()
        {
            K.Dispose();
            _viewport = null; _content = null;
            _shownCount = -1; _renameIdx = -1; _renameField = null;
        }

        // ── serialization ───────────────────────────────────────────────────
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
        private static void SaveCurrent()
        {
            var s = MainClass.Settings;
            var buf = EditorToolbar.InspectorBuffer;
            if (s == null || buf == null || buf.Count == 0) return;
            var preset = new EventPreset { Name = Loc.T("Preset") + " " + (s.EventPresets.Count + 1) };
            foreach (var e in buf) if (e != null) preset.Events.Add(Encode(e));
            s.EventPresets.Add(preset);
            _shownCount = -1; // rebuild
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

        private static void LoadStock(StockPresets.Stock sp)
        {
            List<ADOFAI.LevelEvent> evs = null;
            try { evs = sp.Build(); }
            catch (Exception ex) { SapphireLog.Log("Presets: stock " + sp.Name + " failed: " + ex.Message); }
            if (evs == null || evs.Count == 0) return;
            EditorToolbar.LoadInspectorBuffer(evs);
            EditorToolbar.ArmInspector();
            _loadedIdx = -1;
            _loadedVersion = EditorToolbar.InspectorVersion;
            SyncTints();
            try { scnEditor.instance.ShowNotification(Loc.T("Loaded") + " · " + Loc.T(sp.Name) + " — " + Loc.T("right-click tiles to stamp"), null, 1.6f); }
            catch { }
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
        /* A real window (PanelKit): draggable, edge-dockable, resizable, and — with the
           EventPresetsFloating setting — able to outlive the Inspector tool it used to hang
           off. The rows live in a scroll viewport so a long preset list fits any height. */
        private static void BuildShell()
        {
            K.Rebuild(Loc.T("Presets"), () => _closed = true, new Vector2(24f, -150f));
            var panel = (RectTransform)K.PanelGo.transform;
            panel.sizeDelta = _size;
            ResizeHandle.AttachAll(panel, true, 200f, 140f);

            var vpGo = new GameObject("View", typeof(RectTransform));
            vpGo.transform.SetParent(K.PanelGo.transform, false);
            _viewport = (RectTransform)vpGo.transform;
            _viewport.anchorMin = new Vector2(0f, 0f);
            _viewport.anchorMax = new Vector2(1f, 1f);
            _viewport.offsetMin = new Vector2(0f, 3f);
            _viewport.offsetMax = new Vector2(0f, -HeaderH);
            vpGo.AddComponent<RectMask2D>();
            var vpImg = vpGo.AddComponent<Image>();
            vpImg.color = new Color(0f, 0f, 0f, 0.01f);
            vpImg.raycastTarget = true;   // wheel target

            var cGo = new GameObject("Content", typeof(RectTransform));
            cGo.transform.SetParent(vpGo.transform, false);
            _content = (RectTransform)cGo.transform;
            _content.anchorMin = new Vector2(0f, 1f);
            _content.anchorMax = new Vector2(1f, 1f);
            _content.pivot = new Vector2(0.5f, 1f);
            _content.anchoredPosition = new Vector2(0f, _scroll);
        }

        private static void Rebuild(Settings s)
        {
            if (!K.Built) BuildShell();
            for (int i = _content.childCount - 1; i >= 0; i--)
                UnityEngine.Object.Destroy(_content.GetChild(i).gameObject);
            _renameField = null; // _renameIdx survives: the rebuild is what RENDERS rename mode
            _rowBgs.Clear();
            _shownCount = s.EventPresets.Count;

            const float rowH = 28f, pad = 8f, gap = 4f;
            float w = _size.x - pad * 2f;
            float y = -pad;

            if (s.EventPresets.Count == 0)
            {
                MakeLabel(Loc.T("(none — capture a tile, then Save)"), pad, y, w, rowH);
                y -= rowH + gap;
            }
            for (int i = 0; i < s.EventPresets.Count; i++)
            {
                int idx = i;
                var preset = s.EventPresets[i];
                MakePresetRow(preset, idx, pad, y, w, rowH);
                y -= rowH + gap;
            }

            MakeButton(Loc.T("+ Save capture"), pad, y, w, rowH, SaveCurrent);
            y -= rowH + gap;

            // Built-in effects: read-only, rebuilt from code on each click, so a game update that
            // adds a field just gets its default.
            y -= gap;
            MakeLabel(Loc.T("Stock effects"), pad, y, w, 18f);
            y -= 18f + gap;
            for (int i = 0; i < StockPresets.All.Length; i++)
            {
                var sp = StockPresets.All[i];
                var go = MakeButton(Loc.T(sp.Name), pad, y, w, rowH, () => LoadStock(sp));
                UI.HoverTip.Attach(go, Loc.T(sp.Description));
                y -= rowH + gap;
            }
            _content.sizeDelta = new Vector2(0f, -y + pad);
            SyncTints();
            ClampScroll();
        }

        private static void TickScroll()
        {
            if (_viewport == null || _content == null) return;
            float wheel = MainClass.WheelY;
            if (Mathf.Abs(wheel) < 0.01f) return;
            if (!RectTransformUtility.RectangleContainsScreenPoint(_viewport, Input.mousePosition, null)) return;
            _scroll = Mathf.Clamp(_scroll + wheel * 60f, 0f,
                Mathf.Max(0f, _content.sizeDelta.y - _viewport.rect.height));
            _content.anchoredPosition = new Vector2(0f, _scroll);
        }

        private static void ClampScroll()
        {
            if (_viewport == null || _content == null) return;
            _scroll = Mathf.Clamp(_scroll, 0f, Mathf.Max(0f, _content.sizeDelta.y - _viewport.rect.height));
            _content.anchoredPosition = new Vector2(0f, _scroll);
        }

        private static void TickResize()
        {
            if (!K.Built) return;
            var r = (RectTransform)K.PanelGo.transform;
            if ((r.sizeDelta - _size).sqrMagnitude <= 1f) return;
            _size = r.sizeDelta;
            _shownCount = -1;   // width changed → rows re-lay at the new content width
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
                    _shownCount = -1; // rebuild with the new name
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
                UI.ClickHandler.Attach(rowGo, null).OnRightClick = () => { _renameIdx = idx; _shownCount = -1; };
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
                _shownCount = -1;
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
