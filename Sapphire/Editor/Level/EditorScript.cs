using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Sapphire.Script;
using Sapphire.UI;

namespace Sapphire
{
    /* The script editor: a code field with line numbers and syntax colouring, errors checked as you
       type, and Compile — which turns the script (ScriptLang) into ordinary events on the level so
       it plays unmodded. Compiled events all carry an `sphx` tag, so Compile first removes the
       previous output and Remove clears it.

       Colouring is a second TMP text laid exactly over the input field's own (transparent) text:
       the field keeps plain text, so the caret, selection and clipboard behave normally, and the
       overlay follows the field's internal scroll every frame. */
    internal static class EditorScript
    {
        private static readonly PanelKit K = new PanelKit("SapphireScript", 909, PanelW, focusable: true) { EscCloses = true };
        private const float PanelW = 580f;
        private static Vector2 _size = new Vector2(PanelW, 540f);
        private static bool _open, _help;
        private static TMP_InputField _field;
        private static CodeEditor _code;
        private static TextMeshProUGUI _diag, _status;
        private static LevelVars.ScriptBox _shown;
        private static float _lintAt = -1f;
        private static List<Diag> _diags = new List<Diag>();
        private static Output _out;

        internal static PanelKit Kit => K;
        internal static bool IsOpen => _open;
        internal static void SetOpen(bool v) { _open = v; }
        internal static void Toggle() => SetOpen(!_open);
        internal static bool TabAvailable() => EditorEventTray.TabAvailable();

        internal static void Tick()
        {
            if (!_open || !TabAvailable()) { K.Show(false); return; }
            if (!K.Built) BuildShell();
            var t = LevelVars.Current;
            var box = t != null ? t.Script : null;
            if (box != _shown)
            {
                _shown = box;
                if (_field != null) _field.SetTextWithoutNotify(box != null ? box.Text ?? "" : "");
                Relint();
            }
            if (_lintAt > 0f && Time.unscaledTime >= _lintAt) Relint();
            K.Show(true);
            if (UI.EscKey.Closes(K)) { SetOpen(false); return; }
            _code?.SyncOverlay();
        }

        internal static void Dispose()
        {
            K.Dispose();
            _field = null; _code = null; _diag = _status = null;
            _shown = null;
        }

        // ── editing ─────────────────────────────────────────────────────────────

        private static void OnEdit(string text)
        {
            if (_shown != null) _shown.Text = text;
            Paint(text);
            _lintAt = Time.unscaledTime + 0.25f;   // re-check after a short pause, not per keystroke
        }

        private static Dictionary<string, int> TemplateCounts()
        {
            var counts = new Dictionary<string, int>();
            try
            {
                foreach (var e in scnEditor.instance.events)
                {
                    if (e == null || IsGenerated(e)) continue;
                    foreach (var tag in Tags(e)) { int n; counts.TryGetValue(tag, out n); counts[tag] = n + 1; }
                }
            }
            catch { }
            return counts;
        }

        private static void Relint()
        {
            _lintAt = -1f;
            _diags = new List<Diag>();
            var src = _field != null ? _field.text : (_shown != null ? _shown.Text : "");
            var counts = TemplateCounts();
            var prog = Parser.Parse(src, _diags);
            _out = Compiler.Compile(prog, tag => { int n; return counts.TryGetValue(tag, out n) ? n : 0; }, _diags);
            _hostTile = prog.Host;
            Paint(src);
            ShowDiags();
        }

        private static int _hostTile;

        private static void ShowDiags()
        {
            if (_diag == null) return;
            if (_help) { _diag.text = Loc.T(HelpText); return; }
            var sb = new StringBuilder();
            foreach (var d in _diags.OrderBy(x => x.Line))
                sb.Append(d.Warning ? "<color=#E8C167>" : "<color=#FF7A7A>")
                  .Append(Loc.T("Line")).Append(' ').Append(d.Line).Append(" · ").Append(Esc(d.Msg)).Append("</color>\n");
            int errs = _diags.Count(x => !x.Warning);
            if (errs == 0 && _out != null && _out.Slots + _out.Events.Count > 0)
                sb.Append("<color=#8FD19E>").Append(Loc.T("Ready")).Append(" · ").Append(_out.States).Append(' ').Append(Loc.T("states"))
                  .Append(" · ").Append(_out.Slots).Append(' ').Append(Loc.T("keys")).Append(" · ").Append(_out.Events.Count).Append(' ')
                  .Append(Loc.T("events")).Append(" · ").Append(Loc.T("host tile")).Append(" #").Append(_hostTile).Append("</color>");
            _diag.text = sb.ToString();
        }

        // ── compile into the level ──────────────────────────────────────────────

        /* Path and timing are fixed when the level loads, so these can't be fired by a key or a
           judgment — a copy would just sit on the host tile and change the chart there. */
        private static readonly HashSet<string> NotTriggerable = new HashSet<string>
        {
            "SetSpeed", "Twirl", "Pause", "Hold", "MultiPlanet", "FreeRoam", "FreeRoamTwirl", "FreeRoamRemove",
            "PositionTrack", "AutoPlayTiles", "ScaleMargin", "ScaleRadius", "Checkpoint", "SetInputEvent",
            "SetConditionalEvents", "RepeatEvents", "EditorComment", "Bookmark",
        };

        private static void Compile()
        {
            Relint();
            var ed = scnEditor.instance;
            if (ed == null) return;
            if (_diags.Any(d => !d.Warning)) { Notify(ed, Loc.T("Fix the errors first")); return; }
            string why;
            if (!VanillaLogic.Registry(out why)) { Notify(ed, why); return; }
            int maxFloor = _out.Events.Count > 0 ? _out.Events.Max(e => e.Floor) : 0;
            if (maxFloor >= ed.floors.Count) { Notify(ed, Loc.T("A tile in the script is past the end of the level") + " (#" + maxFloor + ")"); return; }

            int made = 0, skipped = 0;
            var used = new HashSet<ADOFAI.LevelEvent>();
            using (new SaveStateScope(ed))
            {
                RemoveGenerated(ed);
                var byTag = new Dictionary<string, List<ADOFAI.LevelEvent>>();
                foreach (var e in ed.events.ToList())
                {
                    if (e == null) continue;
                    foreach (var tag in Tags(e))
                    {
                        List<ADOFAI.LevelEvent> l;
                        if (!byTag.TryGetValue(tag, out l)) byTag[tag] = l = new List<ADOFAI.LevelEvent>();
                        l.Add(e);
                    }
                }
                foreach (var spec in _out.Events)
                {
                    if (spec.Type == "copy")
                    {
                        List<ADOFAI.LevelEvent> l;
                        if (!byTag.TryGetValue(spec.Template, out l)) continue;
                        foreach (var tmpl in l)
                        {
                            if (NotTriggerable.Contains(tmpl.eventType.ToString()) || !tmpl.HasKey("eventTag")) { skipped++; continue; }
                            var c = tmpl.Copy();
                            c.floor = spec.Floor;
                            c["eventTag"] = spec.Props["eventTag"];
                            c.active = true;
                            ed.events.Add(c);
                            used.Add(tmpl);
                            made++;
                        }
                        continue;
                    }
                    var ev = new ADOFAI.LevelEvent(spec.Floor, (ADOFAI.LevelEventType)Enum.Parse(typeof(ADOFAI.LevelEventType), spec.Type));
                    foreach (var kv in spec.Props) VanillaLogic.Set(ev, kv.Key, kv.Value);
                    ed.events.Add(ev);
                    made++;
                }
                // Templates are definitions: they only run as the compiled copies.
                foreach (var tmpl in used) tmpl.active = false;
                try { ed.ApplyEventsToFloors(); } catch { }
                try { ed.RemakePath(true, true); } catch { }
            }
            EditorEventPanel.Refresh();
            Notify(ed, Loc.T("Compiled") + " · " + made + " " + Loc.T("events") + " · " + Loc.T("host tile") + " #" + _hostTile
                + (skipped > 0 ? " · " + skipped + " " + Loc.T("templates skipped (path/timing events can't be triggered)") : ""));
            Relint();
        }

        private static void Remove()
        {
            var ed = scnEditor.instance;
            if (ed == null) return;
            int n;
            using (new SaveStateScope(ed))
            {
                n = RemoveGenerated(ed);
                // Re-enable the templates this script runs — compile switched them off.
                var tags = new HashSet<string>(_out != null ? _out.Events.Where(e => e.Type == "copy").Select(e => e.Template) : Enumerable.Empty<string>());
                foreach (var e in ed.events) if (e != null && Tags(e).Any(tags.Contains)) e.active = true;
                try { ed.ApplyEventsToFloors(); } catch { }
                try { ed.RemakePath(true, true); } catch { }
            }
            EditorEventPanel.Refresh();
            Notify(ed, Loc.T("Removed compiled events") + " · " + n);
            Relint();
        }

        private static int RemoveGenerated(scnEditor ed)
        {
            int n = 0;
            for (int i = ed.events.Count - 1; i >= 0; i--)
                if (ed.events[i] != null && IsGenerated(ed.events[i])) { ed.events.RemoveAt(i); n++; }
            return n;
        }

        private static IEnumerable<string> Tags(ADOFAI.LevelEvent e)
        {
            string t = null;
            try { if (e.HasKey("eventTag")) t = e["eventTag"] as string; } catch { }
            return string.IsNullOrEmpty(t) ? Enumerable.Empty<string>() : t.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        }

        // Anything the compiler wrote: its own tag, or a trigger pointing at a compiled group.
        private static bool IsGenerated(ADOFAI.LevelEvent e)
        {
            if (Tags(e).Any(t => t.StartsWith(Compiler.Prefix))) return true;
            string type = e.eventType.ToString();
            if (type != "SetInputEvent" && type != "SetConditionalEvents") return false;
            try
            {
                var d = e.Data();
                foreach (var kv in d) if (kv.Key.EndsWith("Tag") && kv.Value is string && ((string)kv.Value).StartsWith(Compiler.Prefix)) return true;
            }
            catch { }
            return false;
        }

        private static void Notify(scnEditor ed, string msg)
        {
            try { ed.ShowNotification(msg, null, 0f); } catch { }
            SapphireLog.Log("Script: " + msg);
        }

        // ── colouring ───────────────────────────────────────────────────────────

        private static void Paint(string src)
        {
            var errors = new HashSet<int>(_diags.Where(d => !d.Warning).Select(d => d.Line));
            _code?.Paint(src, errors.Contains);
        }

        private static string Esc(string s) => (s ?? "").Replace("<", "<noparse><</noparse>");

        private static void BuildShell()
        {
            K.Rebuild(Loc.T("Script"), () => _open = false, new Vector2(460f, -110f));
            var panel = (RectTransform)K.PanelGo.transform;
            panel.sizeDelta = _size;
            K.OnDragEnd = () => K.SnapDockOnDragEnd();
            ResizeHandle.AttachAll(panel, true, 380f, 300f);

            _code = new CodeEditor(panel, Theme.Overlays, Theme.TmpFont, true, Loc.T,
                (go, action) => ClickHandler.Attach(go, action), HoverTip.Attach,
                Compile, Remove, () => { _help = !_help; ShowDiags(); }, OnEdit);
            _diag = _code.Diagnostics;
            _shown = null;
            _field = _code.Field;
            _status = _code.Status;
        }

        private const string HelpText =
            "<b>Variables</b>   flag lights   ·   state mode = calm, wild   ·   counter hits 0..3 wrap   (optional  = start)\n" +
            "<b>Keys</b>   on key Up:   (Up Down Left Right Action1 Action2 Confirm Any · add release / nohit)\n" +
            "<b>Statements</b>   toggle lights   ·   mode = wild   ·   hits += 1   ·   run flash   ·   if hits == 3 and not lights:  …  else:\n" +
            "<b>When</b>   when mode == wild:   run the tagged events each time the condition becomes true\n" +
            "<b>Judgments</b>   on miss at 40:   run shake   (perfect earlyPerfect latePerfect veryEarly veryLate tooEarly tooLate barely hit miss loss checkpoint)\n" +
            "<b>run tag</b> copies every event tagged `tag` onto the host tile (host 0 by default); those templates are switched off. Keys are also hits unless `nohit`. Test from the level's start.";
    }
}
