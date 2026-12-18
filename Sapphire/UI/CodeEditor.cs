using System.Linq;
using System;
using System.Text;
using PrismLib.UI.Toolkit;
using Sapphire.Script;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Sapphire.UI
{
    // Script and JSON share the same multiline input, syntax layer and line numbers.
    internal sealed class CodeEditor
    {
        readonly TextMeshProUGUI _txt, _hl, _gutter;
        internal readonly TextMeshProUGUI Status, Diagnostics;
        internal readonly TMP_InputField Field;
        readonly bool script;
        const float Pad = 8, HeaderH = 28, BarH = 32, GutterW = 34, FontSz = 13, DiagH = 120;

        internal CodeEditor(Transform panel, OverlaySuite ui, TMP_FontAsset font, bool script,
            Func<string, string> t, Action<GameObject, Action> click, Action<GameObject, string> tip,
            Action primary, Action secondary, Action tertiary, Action<string> changed)
        {
            this.script = script;
            var ink = ui.Skin[Facet.Role.Text];
            var dim = ui.Skin[Facet.Role.TextMuted];
            var bar = Rect("Bar", panel, Vector2.up, Vector2.one,
                new Vector2(Pad, -(HeaderH + BarH)), new Vector2(-Pad, -HeaderH));
            string[] labels = script ? new[] { "Compile", "Remove", "Help" } : new[] { "Apply", "Indent", "Minify" };
            string[] hints = script
                ? new[] { "Write the script into the level as ordinary events (replaces the previous output)",
                    "Delete the compiled events and switch the templates back on", "Show the language reference" }
                : new[] { "Write the text back into the comment (closing the window does too)", "Indent the JSON", "Put the JSON on one line" };
            var actions = new[] { primary, secondary, tertiary };
            float x = 0;
            for (int i = 0; i < actions.Length; ++i)
            {
                float width = script ? (i == 0 ? 84 : i == 1 ? 74 : 60) : 70;
                var button = ui.Cell(bar, new Rect(x, -4, width, 24), font, t(labels[i]), TextAnchor.MiddleCenter, true, i == 0);
                click(button.gameObject, actions[i]);
                tip(button.gameObject, t(hints[i]));
                x += width + 6;
            }
            var status = Rect("S", bar, Vector2.zero, Vector2.one, new Vector2(x + 6, 0), Vector2.zero);
            Status = OverlaySuite.Tmp(font, status.gameObject,
                script ? t("Runs in the unmodded game: compiles to SetInputEvent / SetConditionalEvents") : "",
                11, TextAnchor.MiddleLeft, dim);
            Status.overflowMode = TextOverflowModes.Truncate;
            var box = Rect("Editor", panel, Vector2.zero, Vector2.one,
                new Vector2(Pad, script ? DiagH + Pad * 2 : Pad), new Vector2(-Pad, -(HeaderH + BarH + Pad)));
            ui.Plate(box.gameObject, Facet.Role.TitleBar);
            box.gameObject.AddComponent<RectMask2D>();
            var gut = Rect("Gutter", box, Vector2.zero, new Vector2(0f, 1f), new Vector2(0f, 6f), new Vector2(GutterW, -6f));
            _gutter = OverlaySuite.Tmp(font, gut.gameObject, "1", FontSz, TextAnchor.UpperRight, dim);
            _gutter.raycastTarget = false;

            var fGo = Rect("Code", box, Vector2.zero, Vector2.one, new Vector2(GutterW + 8f, 0f), Vector2.zero);
            var txtGo = Rect("T", fGo, Vector2.zero, Vector2.one, new Vector2(0f, 6f), new Vector2(-6f, -6f));
            var hlGo = Rect("H", fGo, Vector2.zero, Vector2.one, new Vector2(0f, 6f), new Vector2(-6f, -6f));
            hlGo.SetSiblingIndex(0);   // under the (transparent) field text and its caret
            _hl = OverlaySuite.Tmp(font, hlGo.gameObject, "", FontSz, TextAnchor.UpperLeft, ink);
            _hl.richText = true;
            _hl.raycastTarget = false;
            _txt = OverlaySuite.Tmp(font, txtGo.gameObject, "", FontSz, TextAnchor.UpperLeft, new Color(1f, 1f, 1f, 0f));
            _txt.richText = false;
            fGo.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.001f);   // click target
            Field = OverlaySuite.BuildInputField(ui.Skin[Facet.Role.Accent], fGo.gameObject, _txt);
            Field.lineType = TMP_InputField.LineType.MultiLineNewline;
            Field.richText = false;
            Field.onFocusSelectAll = false;
            Field.scrollSensitivity = 3f;
            Field.onValueChanged.AddListener(v => changed(v));
            if (!script) return;

            // diagnostics / help
            var dGo = Rect("Diag", panel, Vector2.zero, new Vector2(1f, 0f), new Vector2(Pad, Pad), new Vector2(-Pad, Pad + DiagH));
            ui.Plate(dGo.gameObject, Facet.Role.Row);
            dGo.gameObject.AddComponent<RectMask2D>();
            var dtGo = Rect("T", dGo, Vector2.zero, Vector2.one, new Vector2(8f, 6f), new Vector2(-8f, -6f));
            Diagnostics = OverlaySuite.Tmp(font, dtGo.gameObject, "", 11.5f, TextAnchor.UpperLeft, ink, true);
            Diagnostics.richText = true;
            Diagnostics.raycastTarget = false;
        }

        internal void Paint(string src, Func<int, bool> isError)
        {
            var lines = (src ?? "").Replace("\r", "").Split('\n');
            var sb = new StringBuilder();
            var nums = new StringBuilder();
            for (int i = 0; i < lines.Length; i++)
            {
                if (i > 0) { sb.Append('\n'); nums.Append('\n'); }
                nums.Append(i + 1);
                bool err = isError(i + 1);
                if (err) sb.Append("<mark=#FF404038>");
                if (script) ScriptLine(lines[i], sb); else JsonLine(lines[i], sb);
                if (err) sb.Append("</mark>");
            }
            _hl.text = sb.ToString();
            if (_gutter != null) _gutter.text = nums.ToString();
        }

        private static void ScriptLine(string line, StringBuilder sb)
        {
            int hash = line.IndexOf('#');
            string code = hash >= 0 ? line.Substring(0, hash) : line;
            int i = 0;
            bool afterRun = false;
            while (i < code.Length)
            {
                char c = code[i];
                if (char.IsLetter(c) || c == '_')
                {
                    int st = i;
                    while (i < code.Length && (char.IsLetterOrDigit(code[i]) || code[i] == '_' || (afterRun && code[i] == '-'))) i++;
                    string w = code.Substring(st, i - st);
                    string col = afterRun ? "#8FD19E"
                        : Lang.Keywords.Contains(w) ? "#8AB4FF"
                        : Lang.Keys.Contains(w) || Lang.Judgments.ContainsKey(w) ? "#D79BFF"
                        : w == "on" || w == "off" || w == "true" || w == "false" ? "#E8C167"
                        : null;
                    afterRun = w == "run";
                    if (col != null) sb.Append("<color=").Append(col).Append('>').Append(w).Append("</color>");
                    else sb.Append(w);
                    continue;
                }
                if (char.IsDigit(c))
                {
                    int st = i;
                    while (i < code.Length && char.IsDigit(code[i])) i++;
                    sb.Append("<color=#F2A36B>").Append(code, st, i - st).Append("</color>");
                    continue;
                }
                sb.Append(c == '<' ? "<noparse><</noparse>" : c.ToString());
                i++;
            }
            if (hash >= 0) sb.Append("<color=#7C8595>").Append(Esc(line.Substring(hash))).Append("</color>");
        }

        private static void JsonLine(string line, StringBuilder sb)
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

        private static string Esc(string s) => (s ?? "").Replace("<", "<noparse><</noparse>");

        // The overlay and line numbers ride the field's own scroll.
        internal void SyncOverlay()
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

        private static RectTransform Rect(string name, Transform parent, Vector2 amin, Vector2 amax, Vector2 omin, Vector2 omax)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var r = (RectTransform)go.transform;
            r.anchorMin = amin; r.anchorMax = amax; r.offsetMin = omin; r.offsetMax = omax;
            return r;
        }

    }
}
