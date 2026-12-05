using System;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Sapphire.UI;

namespace Sapphire
{
    /* An editor comment whose text is JSON, in a window of its own: line numbers, colours, where a
       parse error is, Format / Minify, and Apply, which writes the text back as one undo step
       (closing the window applies too, so nothing typed is lost). Opened from the comment's page in
       the event panel, which also ticks it. Laid out like the script editor (EditorScript). */
    internal static class EditorJsonEdit
    {
        private static readonly PanelKit K = new PanelKit("SapphireJson", 909, PanelW, focusable: true);
        private const float PanelW = 560f, HeaderH = 28f, BarH = 30f, Pad = 8f, GutterW = 34f, FontSz = 13f;
        private static readonly Vector2 Size = new Vector2(PanelW, 520f);
        private static ADOFAI.LevelEvent _evt;
        private static string _saved = "", _err;   // the comment as last loaded or applied; the parse error
        private static int _errLine, _checkCd;
        private static TMP_InputField _field;
        private static TextMeshProUGUI _txt, _hl, _gutter, _status;

        internal static bool IsOpen => _evt != null;

        internal static bool LooksLikeJson(string s)
        {
            s = (s ?? "").Trim();
            if (s.Length < 2 || !((s[0] == '{' && s[s.Length - 1] == '}') || (s[0] == '[' && s[s.Length - 1] == ']'))) return false;
            try { JToken.Parse(s); return true; }
            catch { return false; }
        }

        internal static void Open(ADOFAI.LevelEvent evt)
        {
            if (_evt != null && _evt != evt) Apply();
            _evt = evt;
            _saved = TextOf(evt);
            if (!K.Built) BuildShell();
            Load();
        }

        private static string TextOf(ADOFAI.LevelEvent e)
        {
            try { return e["comment"] as string ?? ""; }
            catch { return ""; }
        }

        private static void Load()
        {
            if (_field == null) return;
            _field.SetTextWithoutNotify(_saved);
            OnEdit(_saved);
        }

        internal static void Tick()
        {
            if (_evt == null) { K.Show(false); return; }
            scnEditor ed = null;
            try { ed = scnEditor.instance; } catch { }
            if (ed == null || ed.playMode) { K.Show(false); return; }
            // a delete, an undo (it rebuilds the events) or another level takes the comment away
            if (--_checkCd <= 0)
            {
                _checkCd = 12;
                bool present = false;
                try { present = ed.events.Contains(_evt); } catch { }
                if (!present) { _evt = null; K.Show(false); return; }
            }
            if (!K.Built) { BuildShell(); Load(); }
            K.Show(true);
            SyncOverlay();
        }

        internal static void Dispose()
        {
            K.Dispose();
            _field = null; _txt = _hl = _gutter = _status = null;
            _evt = null;
        }

        private static void Apply()
        {
            if (_evt == null || _field == null || _field.text == _saved) return;
            string t = _field.text;
            try { using (new SaveStateScope(scnEditor.instance)) _evt["comment"] = t; }
            catch (Exception ex) { SapphireLog.Log("JSON apply failed: " + ex.Message); return; }
            _saved = t;
            EditorEventPanel.Refresh();   // its page shows the new text
            ShowStatus();
        }

        private static void Format(bool indent)
        {
            if (_field == null) return;
            try { _field.text = JToken.Parse(_field.text).ToString(indent ? Formatting.Indented : Formatting.None); }   // → OnEdit
            catch { }   // the status already says where it breaks
        }

        private static void OnEdit(string text)
        {
            _err = null; _errLine = 0;
            try { JToken.Parse(text); }
            catch (JsonReaderException ex)
            {
                _errLine = ex.LineNumber;
                string m = ex.Message;
                int cut = m.IndexOf(" Path '", StringComparison.Ordinal);
                if (cut > 0) m = m.Substring(0, cut);
                _err = string.Format(Loc.T("Line {0}, column {1}: {2}"), ex.LineNumber, ex.LinePosition, m);
            }
            catch (Exception ex) { _err = ex.Message; }
            Paint(text);
            ShowStatus();
        }

        private static void ShowStatus()
        {
            if (_status == null) return;
            bool dirty = _field != null && _field.text != _saved;
            _status.text = _err ?? (Loc.T("Valid JSON") + (dirty ? " · " + Loc.T("not applied") : ""));
            _status.color = _err != null ? Theme.DangerText : dirty ? Theme.WarnText : Theme.TextMuted;
        }

        // ── colours: keys, strings, numbers, true / false / null; the error's line marked ──

        private static void Paint(string src)
        {
            if (_hl == null) return;
            var lines = (src ?? "").Replace("\r", "").Split('\n');
            var sb = new StringBuilder();
            var nums = new StringBuilder();
            for (int i = 0; i < lines.Length; i++)
            {
                if (i > 0) { sb.Append('\n'); nums.Append('\n'); }
                nums.Append(i + 1);
                bool err = _errLine == i + 1;
                if (err) sb.Append("<mark=#FF404038>");
                PaintLine(lines[i], sb);
                if (err) sb.Append("</mark>");
            }
            _hl.text = sb.ToString();
            if (_gutter != null) _gutter.text = nums.ToString();
        }

        private static void PaintLine(string line, StringBuilder sb)
        {
            int i = 0;
            while (i < line.Length)
            {
                char c = line[i];
                int j = i + 1;
                if (c == '"')
                {
                    while (j < line.Length && line[j] != '"') j += line[j] == '\\' ? 2 : 1;
                    j = Math.Min(j + 1, line.Length);
                    int k = j;
                    while (k < line.Length && line[k] == ' ') k++;
                    bool key = k < line.Length && line[k] == ':';
                    sb.Append(key ? "<color=#9CDCFE>" : "<color=#CE9178>").Append(Esc(line.Substring(i, j - i))).Append("</color>");
                }
                else if (c == '-' || char.IsDigit(c))
                {
                    while (j < line.Length && (char.IsDigit(line[j]) || ".eE+-".IndexOf(line[j]) >= 0)) j++;
                    sb.Append("<color=#B5CEA8>").Append(line, i, j - i).Append("</color>");
                }
                else if (char.IsLetter(c))
                {
                    while (j < line.Length && char.IsLetter(line[j])) j++;
                    sb.Append("<color=#569CD6>").Append(Esc(line.Substring(i, j - i))).Append("</color>");
                }
                else sb.Append(Esc(c.ToString()));
                i = j;
            }
        }

        private static string Esc(string s) => s.Replace("<", "<noparse><</noparse>");

        // The overlay and line numbers ride the field's own scroll.
        private static void SyncOverlay()
        {
            if (_txt == null || _hl == null) return;
            var tr = _txt.rectTransform;
            var hr = _hl.rectTransform;
            if (hr.anchoredPosition != tr.anchoredPosition) hr.anchoredPosition = tr.anchoredPosition;
            if (hr.sizeDelta != tr.sizeDelta) hr.sizeDelta = tr.sizeDelta;
            if (_gutter != null)
            {
                var gr = _gutter.rectTransform;
                var gp = new Vector2(gr.anchoredPosition.x, tr.anchoredPosition.y);
                if (gr.anchoredPosition != gp) gr.anchoredPosition = gp;
            }
        }

        private static void BuildShell()
        {
            K.Rebuild(Loc.T("JSON editor"), () => { Apply(); _evt = null; }, new Vector2(480f, -120f));
            var panel = (RectTransform)K.PanelGo.transform;
            panel.sizeDelta = Size;
            K.OnDragEnd = () => K.SnapDockOnDragEnd();
            ResizeHandle.AttachAll(panel, true, 360f, 260f);

            var bar = EditorScript.Rect("Bar", K.PanelGo.transform, new Vector2(0f, 1f), new Vector2(1f, 1f),
                new Vector2(Pad, -(HeaderH + BarH)), new Vector2(-Pad, -HeaderH));
            float x = 0f;
            x = EditorScript.BarButton(bar, Loc.T("Apply"), x, 70f, Apply, Loc.T("Write the text back into the comment (closing the window does too)"), true);
            x = EditorScript.BarButton(bar, Loc.T("Indent"), x, 70f, () => Format(true), Loc.T("Indent the JSON"), false);
            x = EditorScript.BarButton(bar, Loc.T("Minify"), x, 70f, () => Format(false), Loc.T("Put the JSON on one line"), false);
            var stGo = EditorScript.Rect("S", bar, Vector2.zero, Vector2.one, new Vector2(x + 6f, 0f), Vector2.zero);
            _status = UIBuilder.Tmp(stGo.gameObject, "", 11f, TextAnchor.MiddleLeft, Theme.TextMuted);
            _status.enableWordWrapping = false;
            _status.overflowMode = TextOverflowModes.Ellipsis;
            _status.raycastTarget = false;

            var box = EditorScript.Rect("Editor", K.PanelGo.transform, Vector2.zero, Vector2.one,
                new Vector2(Pad, Pad), new Vector2(-Pad, -(HeaderH + BarH + Pad)));
            var bg = box.gameObject.AddComponent<RoundedRectGraphic>();
            bg.Radius = 6f; bg.color = new Color(0.04f, 0.045f, 0.06f, 1f);
            bg.BorderWidth = 1f; bg.BorderColor = new Color(1f, 1f, 1f, 0.10f);
            box.gameObject.AddComponent<RectMask2D>();

            var gut = EditorScript.Rect("Gutter", box, Vector2.zero, new Vector2(0f, 1f), new Vector2(0f, 6f), new Vector2(GutterW, -6f));
            _gutter = UIBuilder.Tmp(gut.gameObject, "1", FontSz, TextAnchor.UpperRight, new Color(1f, 1f, 1f, 0.28f));
            _gutter.enableWordWrapping = false;
            _gutter.raycastTarget = false;

            var fGo = EditorScript.Rect("Code", box, Vector2.zero, Vector2.one, new Vector2(GutterW + 8f, 0f), Vector2.zero);
            var txtGo = EditorScript.Rect("T", fGo, Vector2.zero, Vector2.one, new Vector2(0f, 6f), new Vector2(-6f, -6f));
            var hlGo = EditorScript.Rect("H", fGo, Vector2.zero, Vector2.one, new Vector2(0f, 6f), new Vector2(-6f, -6f));
            hlGo.SetSiblingIndex(0);   // under the (transparent) field text and its caret
            _hl = UIBuilder.Tmp(hlGo.gameObject, "", FontSz, TextAnchor.UpperLeft, Theme.Text);
            _hl.enableWordWrapping = false;
            _hl.richText = true;
            _hl.raycastTarget = false;
            _txt = UIBuilder.Tmp(txtGo.gameObject, "", FontSz, TextAnchor.UpperLeft, new Color(1f, 1f, 1f, 0f));
            _txt.enableWordWrapping = false;
            _txt.richText = false;
            fGo.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.001f);   // click target
            _field = UIBuilder.BuildInputField(fGo.gameObject, _txt);
            _field.lineType = TMP_InputField.LineType.MultiLineNewline;
            _field.richText = false;
            _field.onFocusSelectAll = false;
            _field.scrollSensitivity = 3f;
            _field.onValueChanged.AddListener(OnEdit);
        }
    }
}
