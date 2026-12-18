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
        private const float PanelW = 560f;
        private static readonly Vector2 Size = new Vector2(PanelW, 520f);
        private static ADOFAI.LevelEvent _evt;
        private static string _saved = "", _err;   // the comment as last loaded or applied; the parse error
        private static int _errLine, _checkCd;
        private static TMP_InputField _field;
        private static CodeEditor _code;
        private static TextMeshProUGUI _status;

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
            _code?.SyncOverlay();
        }

        internal static void Dispose()
        {
            K.Dispose();
            _field = null; _code = null; _status = null;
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

        private static void Paint(string src) => _code?.Paint(src, line => line == _errLine);

        private static void BuildShell()
        {
            K.Rebuild(Loc.T("JSON editor"), () => { Apply(); _evt = null; }, new Vector2(480f, -120f));
            var panel = (RectTransform)K.PanelGo.transform;
            panel.sizeDelta = Size;
            K.OnDragEnd = () => K.SnapDockOnDragEnd();
            ResizeHandle.AttachAll(panel, true, 360f, 260f);

            _code = new CodeEditor(panel, Theme.Overlays, Theme.TmpFont, false, Loc.T,
                (go, action) => ClickHandler.Attach(go, action), HoverTip.Attach,
                Apply, () => Format(true), () => Format(false), OnEdit);
            _field = _code.Field;
            _status = _code.Status;
        }
    }
}
