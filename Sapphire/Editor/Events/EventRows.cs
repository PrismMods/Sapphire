using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Sapphire.UI;

namespace Sapphire
{
    /* Shared property-row engine for the native inspectors. A LevelEvent's properties are
       rendered from the game's own registry (ADOFAI.PropertyInfo): localized labels,
       per-property disable checkbox, and a control matched to the value type — bool toggle,
       enum / enum-typed-string cycle, Ease curve grid, Vector2 (NaN = "keep"), tile
       reference, color hex + swatch, or a typed text field. Commits go through a
       SaveStateScope and the Ctx.AfterCommit hook (events → ShowPanel refresh; level
       settings → UpdateSongAndLevelSettings). Used by EditorEventPanel and EditorLevelPanel
       so both stay identical and update-proof. */
    internal static class EventRows
    {
        private const float Pad = PanelKit.Pad, RowH = PanelKit.RowH, Gap = PanelKit.Gap;

        internal class Ctx
        {
            public RectTransform Content;     // rows are parented here
            public float PanelW;              // for full-width row math
            public Action MarkDirty;          // toggles/enums need a content redraw
            public Action<scnEditor, ADOFAI.LevelEvent, ADOFAI.PropertyInfo> AfterCommit;
            // The event being rendered isn't in the chart (bulk-edit template): skip the undo
            // scope, or every keystroke on a scratch object pushes a level state nobody can use.
            public bool Scratch;
            public Func<string, bool> Mixed;  // the setting differs across what's being edited together
            public Func<string, bool> Has;    // null or true: the row is shown
            public bool LabelBeside;          // label left, field right on one row, where the field still fits
            // A number setting's Override / Operation chip (null: none; true: Operation) and its
            // click; in Operation the field holds an operation ("*2") by formula key, not a value.
            public Func<string, bool?> OpMode;
            public Action<string> ToggleOpMode;
            public Func<string, string> OpOf;
            public Action<string, string> SetOp;
        }

        /* Fields the game hides (ControlType.Hidden) that no editor anywhere sets: the crop size and
           pivot pair (the runtime reads them, nothing writes them), AddDecoration's decode-only
           scaleMultiplier, MoveDecorations' maskingTarget (its effect never reads it), the three
           conditional tags the per-judgment tags replaced (fallbacks only) and requiredMods. The
           other Hidden fields the game edits in panels Sapphire hides, so those stay. */
        private static readonly HashSet<string> Unused = new HashSet<string>
        {
            "originalSize", "cropPivotOffset", "scaleMultiplier", "requiredMods",
            "MoveDecorations.maskingTarget",
            "SetConditionalEvents.hitTag", "SetConditionalEvents.barelyTag", "SetConditionalEvents.missTag",
        };

        internal static bool Unimplemented(ADOFAI.LevelEvent evt, string key)
        {
            if (Unused.Contains(key)) return true;
            try { return Unused.Contains(evt.eventType + "." + key); } catch { return false; }
        }

        // render every visible property of `evt` (from its registry info), return ending y
        internal static float Render(Ctx c, scnEditor ed, ADOFAI.LevelEventInfo info, ADOFAI.LevelEvent evt, float y)
        {
            if (info == null || info.propertiesInfo == null) return y;
            var data = EditorEvents.EventData(evt);
            if (data == null) return y;
            foreach (var kvp in info.propertiesInfo)
            {
                var pi = kvp.Value;
                string key = kvp.Key;
                if (pi == null || Unimplemented(evt, key)) continue;
                try { if (pi.invisible) continue; } catch { }
                // PropertyType, not ControlType: Note/Export are PropertyType members, so the
                // old controlType.ToString() test never matched anything.
                var pt = ADOFAI.PropertyType.NotAssigned;
                try { pt = pi.type; } catch { }
                if (pt == ADOFAI.PropertyType.Note || pt == ADOFAI.PropertyType.Export) continue;
                if (c.Has != null && !c.Has(key)) continue;
                if (pt == ADOFAI.PropertyType.ParticlePlayback)
                {
                    y = EventRowsParticle.PlaybackRow(c, evt, Pad, c.PanelW - Pad * 2f, y);
                    continue;
                }
                // No ControlType.Hidden skip: the game hides those because IT edits them in
                // dedicated panels, and Sapphire hides those panels — skipping them dropped 18
                // rows (MoveCamera's randomization block, SetFilterAdvanced.targetType, …) with
                // no fallback UI anywhere.
                bool shown = true;
                try { shown = pi.CheckIfShown(evt, null); } catch { }
                if (!shown) continue;
                object val;
                if (!data.TryGetValue(key, out val)) continue;
                y = PropertyRow(c, ed, evt, pi, key, val, y);
            }
            return y;
        }

        private const float ModeW = 64f;

        // An operation field: kept by the context as typed, tinted red while it isn't one.
        private static void OpField(Ctx c, RectTransform content, float x, float y, float w, string bind)
        {
            string text = c.OpOf != null ? c.OpOf(bind) : "";
            var f = InputRow(content, x, y, w, text, sv => { c.SetOp?.Invoke(bind, sv); c.MarkDirty?.Invoke(); });
            Placeholder(f, "+5  -5  *2  /2");
            char op; double n;
            if (text.Length > 0 && !MultiEdit.ParseOp(text, out op, out n))
            {
                var bg = f.GetComponent<RoundedRectGraphic>();
                if (bg != null) bg.color = new Color(Theme.DangerText.r, Theme.DangerText.g, Theme.DangerText.b, 0.25f);
            }
        }

        // Grey text in an empty field.
        internal static void Placeholder(TMP_InputField f, string text)
        {
            var ph = UIBuilder.Tmp(new GameObject("PH", typeof(RectTransform)), text, 12f, TextAnchor.MiddleLeft, new Color(0.5f, 0.5f, 0.55f, 1f));
            var pr = ph.rectTransform;
            pr.SetParent(f.transform, false);
            pr.anchorMin = Vector2.zero; pr.anchorMax = Vector2.one;
            pr.offsetMin = new Vector2(7f, 0f); pr.offsetMax = new Vector2(-7f, 0f);
            ph.raycastTarget = false;
            ph.enableWordWrapping = false;
            ph.overflowMode = TextOverflowModes.Ellipsis;
            ph.enabled = string.IsNullOrEmpty(f.text);
            f.placeholder = ph;
        }
        private const float ListenW = 28f;

        // ▶ beside a hitsound picker: one shot at the event's own volume, so a choice is heard
        // before it is committed to a whole level. Plays even while the editor's hitsounds are
        // muted (Tweaks.HitsoundsMuted) — a click on ▶ is an explicit ask.
        private static void ListenButton(RectTransform content, float x, float y, HitSound hs, ADOFAI.LevelEvent evt)
        {
            var cell = Cell(content, "▶", x, y, ListenW, RowH, () => PlayHitsound(hs, evt), true);
            UI.HoverTip.Attach(cell.gameObject, Loc.T("Listen"));
        }

        internal static void PlayHitsound(HitSound hs, ADOFAI.LevelEvent evt)
        {
            if (hs == HitSound.None) return;
            float vol = 1f;
            try { vol = Mathf.Clamp01(Convert.ToSingle(evt["hitsoundVolume"]) / 100f); } catch { }
            try
            {
                var sfx = scrSfx.instance;
                if (sfx == null) return;
                sfx.PlaySfx(hs, Tweaks.HitsoundsMuted ? MixerGroup.Fallback : MixerGroup.ConductorHitsounds, vol, 1f, 0f);
            }
            catch (Exception ex) { SapphireLog.Log("EventRows: hitsound preview failed: " + ex.Message); }
        }

        // The game's own label for a property, as its inspector shows it.
        internal static string LabelOf(ADOFAI.LevelEvent evt, ADOFAI.PropertyInfo pi, string key)
        {
            try
            {
                string lockey = null;
                try { lockey = pi.customLocalizationKey; } catch { }
                bool ex = false;
                string loc = null;
                if (!string.IsNullOrEmpty(lockey)) loc = GameCompat.StrCheck(lockey, out ex, null);
                if (!ex) loc = GameCompat.StrCheck("editor." + evt.eventType + "." + key, out ex, null);
                if (!ex) loc = GameCompat.StrCheck("editor." + key, out ex, null);
                return ex && !string.IsNullOrEmpty(loc) ? loc : Loc.T(key);
            }
            catch { return key; }
        }

        /* The rows Render would draw (shown, not switched off), as "label: value" pieces for a hover
           tip, so events of one type can be told apart without opening them. */
        internal static List<string> Details(ADOFAI.LevelEvent evt, string labelColor)
        {
            var list = new List<string>();
            var info = EditorEventPanel.InfoOf(evt);
            var data = EditorEvents.EventData(evt);
            if (info == null || info.propertiesInfo == null || data == null) return list;
            foreach (var kvp in info.propertiesInfo)
            {
                var pi = kvp.Value;
                string key = kvp.Key;
                object val;
                if (pi == null || Unimplemented(evt, key) || !data.TryGetValue(key, out val)) continue;
                try
                {
                    if (pi.invisible) continue;
                    var pt = pi.type;
                    if (pt == ADOFAI.PropertyType.Note || pt == ADOFAI.PropertyType.Export || pt == ADOFAI.PropertyType.ParticlePlayback) continue;
                    if (!pi.CheckIfShown(evt, null)) continue;
                    bool off;
                    if (evt.disabled != null && evt.disabled.TryGetValue(key, out off) && off) continue;
                }
                catch { continue; }
                string v = TipVal(val);
                if (v.Length > 40) v = v.Substring(0, 39) + "…";
                list.Add("<color=#" + labelColor + ">" + LabelOf(evt, pi, key) + "</color> " + v);
            }
            return list;
        }

        private static string TipVal(object v)
        {
            if (v is Enum en) return LocEnum(en.GetType().Name, en.ToString());
            if (v is bool b) return b ? "✓" : "✕";
            if (v is Vector2 p) return TipComp(p.x) + ", " + TipComp(p.y);
            if (v is Tuple<int, TileRelativeTo> t) return t.Item1 + " " + LocEnum("TileRelativeTo", t.Item2.ToString());
            if (v is Tuple<float, float> r) return FormatVal(r.Item1) + " ~ " + FormatVal(r.Item2);
            if (v is Tuple<Vector2, Vector2> rv) return "(" + TipVal(rv.Item1) + ") ~ (" + TipVal(rv.Item2) + ")";
            return FormatVal(v).Replace("\n", " ").Replace("\r", "").Replace("<", "‹");
        }

        private static string TipComp(float f) => float.IsNaN(f) ? "–" : FormatVal(f);

        internal static float PropertyRow(Ctx c, scnEditor ed, ADOFAI.LevelEvent evt, ADOFAI.PropertyInfo pi,
            string key, object val, float y)
        {
            var content = c.Content;
            float panelW = c.PanelW;
            string lbl = LabelOf(evt, pi, key);
            if (c.Mixed != null && c.Mixed(key))
                lbl += " <color=#" + ColorUtility.ToHtmlStringRGB(Theme.WarnText) + ">· " + Loc.T("mixed") + "</color>";

            bool canDisable = false;
            try { canDisable = pi.canBeDisabled; } catch { }
            bool isDisabled = false;
            try { isDisabled = evt.disabled != null && evt.disabled.TryGetValue(key, out var dv) && dv; } catch { }
            float x = Pad;
            float w = panelW - Pad * 2f;
            Action toggleDisabled = null;
            if (canDisable)
            {
                toggleDisabled = () =>
                {
                    try
                    {
                        if (c.Scratch) evt.disabled[key] = !isDisabled;
                        else using (new SaveStateScope(ed)) evt.disabled[key] = !isDisabled;
                        c.AfterCommit?.Invoke(ed, evt, pi);
                    }
                    catch (Exception ex2) { SapphireLog.Log("EventRows: disable toggle failed: " + ex2.Message); }
                    c.MarkDirty?.Invoke();
                };
                Radio(content, !isDisabled, x, y, toggleDisabled);
                x += 24f;
                w -= 24f;
            }

            var lblCol = isDisabled ? new Color(0.45f, 0.45f, 0.5f, 1f) : Theme.TextMuted;
            // Collapsed to save space: a disabled (toggle-off) property shows just its radio + label,
            // no input field. Clicking the radio OR the label re-enables it (field returns on rebuild).
            if (canDisable && isDisabled)
            {
                Label(content, lbl, x, y, w, RowH, lblCol);
                LabelToggle(content, x, y, w, RowH, toggleDisabled);
                return y - (RowH + Gap);
            }
            // A LongString (an editor comment) is multi-line in vanilla; one line hid all but its start.
            bool longText = false;
            try { longText = pi.type == ADOFAI.PropertyType.LongString; } catch { }
            /* Beside: the label takes a column on the field's own row (user call: saves height).
               Multi-line text, the particle rows and a field that would get too narrow (a pair of
               fields needs more) keep the label above. */
            // one label column for the page, a row's radio inside it, so every field starts at one x
            float lw = Mathf.Clamp((panelW - Pad * 2f) * 0.4f, 100f, 170f) - (x - Pad);
            bool? opMode = c.OpMode != null && (val is int || val is long || val is float || val is double || val is Vector2)
                ? c.OpMode(key) : null;
            float chipW = opMode != null ? ModeW + Gap : 0f;
            bool beside = c.LabelBeside && !longText && !(val is bool)
                && !(val is Tuple<float, float>) && !(val is Tuple<Vector2, Vector2>)
                && !(val is ADOFAI.Editor.Models.SerializedMinMaxGradient)
                && w - lw - Gap - chipW >= (val is Vector2 || val is Tuple<int, TileRelativeTo> ? 140f : 100f);
            // Enabled + can-disable: clicking the label also toggles (a transparent hit over the
            // label only — clear of the field).
            var lblHit = canDisable ? LabelToggle(content, x, y, beside ? lw : w, beside ? RowH : 16f, toggleDisabled) : null;
            // The label, above the field or beside it; x / w / y move on to where the field goes.
            GameObject Head()
            {
                if (!beside) { var above = Label(content, lbl, x, y, w, 16f, lblCol); y -= 18f; ModeChip(); return above; }
                var go = Label(content, lbl, x, y, lw, RowH, lblCol);
                var t = go.GetComponent<TextMeshProUGUI>();
                t.enableWordWrapping = true;   // a long name (or the mixed mark) wraps and shrinks to fit
                t.enableAutoSizing = true; t.fontSizeMin = 8f; t.fontSizeMax = 11.5f;
                x += lw + Gap; w -= lw + Gap;
                ModeChip();
                return go;
            }
            // Override / Operation, at the end of the field's row
            void ModeChip()
            {
                if (opMode == null) return;
                bool on = opMode.Value;
                var chip = Cell(content, Loc.T(on ? "Operation" : "Override"), x + w - ModeW, y, ModeW, RowH, () =>
                {
                    c.ToggleOpMode?.Invoke(key);
                    c.MarkDirty?.Invoke();
                }, true);
                chip.color = PanelKit.Tint(on);
                UI.HoverTip.Attach(chip.gameObject, Loc.T("Override: every selected event gets this value. Operation: +5, -5, *2 or /2 is worked on each one's own value. Click to switch."));
                w -= ModeW + Gap;
            }
            if (opMode == true)
            {
                Head();
                if (val is Vector2)
                {
                    float hw = (w - Gap) * 0.5f;
                    OpField(c, content, x, y, hw, key + ".x");
                    OpField(c, content, x + hw + Gap, y, hw, key + ".y");
                }
                else OpField(c, content, x, y, w, key);
                return y - (RowH + Gap);
            }
            string k = key;
            var e2 = evt;
            var p2 = pi;

            string[] strOpts = null;
            string strOptsType = null;
            try { if (val is string && pi.enumType != null) { strOpts = Enum.GetNames(pi.enumType); strOptsType = pi.enumType.Name; } } catch { }
            /* Some string dropdowns the game fills by property NAME, inside
               PropertiesPanel.RenderControl — the panel Sapphire hides — and it only records the
               type as a string while rendering. pi.enumType stays null, so these fell through to
               a bare text box. "hitsound" (PlaySound's sound) is backed by the HitSound enum. */
            if (strOpts == null && val is string)
            {
                bool drop = false; string nm = null;
                try { drop = pi.stringDropdown; nm = pi.name; } catch { }
                if (drop && nm == "hitsound") { strOpts = Enum.GetNames(typeof(HitSound)); strOptsType = "HitSound"; }
            }

            if (val is bool bv)
            {
                var cellBg = Cell(content, lbl, x, y, w, RowH, () => Commit(c, ed, e2, p2, k, !bv), false, TextAnchor.MiddleLeft);
                cellBg.color = bv && !isDisabled
                    ? new Color(Theme.Accent.r, Theme.Accent.g, Theme.Accent.b, 0.35f)
                    : new Color(1f, 1f, 1f, 0.05f);
                return y - (RowH + Gap);
            }
            if (val is DG.Tweening.Ease ez)
            {
                Head();
                RoundedRectGraphic bg = null;
                bg = Cell(content, LocEnum("Ease", ez.ToString()), x, y, w, RowH, () =>
                {
                    Vector2 pos = bg != null ? (Vector2)bg.transform.position : (Vector2)Input.mousePosition;
                    EditorEasePicker.Open(Loc.T("Ease"), ez, pos, nv => Commit(c, ed, e2, p2, k, nv));
                }, true);
                return y - (RowH + Gap);
            }
            if (val is Enum en)
            {
                Head();
                var et = en.GetType();
                var arr = Enum.GetValues(et);
                var labels = new System.Collections.Generic.List<string>(arr.Length);
                int curIdx = 0;
                for (int i = 0; i < arr.Length; i++)
                {
                    var ev = (Enum)arr.GetValue(i);
                    labels.Add(LocEnum(et.Name, ev.ToString()));
                    if (Equals(ev, en)) curIdx = i;
                }
                if (arr.Length == 2)
                    return TwoButtons(content, x, y, w, labels, curIdx, i => Commit(c, ed, e2, p2, k, arr.GetValue(i)));
                float dw = w;
                if (en is HitSound ehs) { dw = w - ListenW - 4f; ListenButton(content, x + dw + 4f, y, ehs, e2); }
                RoundedRectGraphic bg = null;
                bg = Cell(content, LocEnum(et.Name, en.ToString()) + "  ▾", x, y, dw, RowH,
                    () => UI.EditorDropdown.Open((RectTransform)bg.transform, labels, curIdx,
                        i => Commit(c, ed, e2, p2, k, arr.GetValue(i))), false, TextAnchor.MiddleLeft);
                return y - (RowH + Gap);
            }
            if (strOpts != null && strOpts.Length > 0)
            {
                string sv = (string)val;
                string tn = strOptsType;
                int cur = Mathf.Max(0, Array.IndexOf(strOpts, sv));
                var opts = strOpts;
                Head();
                var labels = new System.Collections.Generic.List<string>(opts.Length);
                foreach (var o in opts) labels.Add(LocEnum(tn, o));
                if (opts.Length == 2)
                    return TwoButtons(content, x, y, w, labels, cur, i => Commit(c, ed, e2, p2, k, opts[i]));
                float dw = w;
                if (tn == "HitSound" && Enum.IsDefined(typeof(HitSound), sv ?? ""))
                {
                    dw = w - ListenW - 4f;
                    ListenButton(content, x + dw + 4f, y, (HitSound)Enum.Parse(typeof(HitSound), sv), e2);
                }
                RoundedRectGraphic bg = null;
                bg = Cell(content, LocEnum(tn, sv) + "  ▾", x, y, dw, RowH,
                    () => UI.EditorDropdown.Open((RectTransform)bg.transform, labels, cur,
                        i => Commit(c, ed, e2, p2, k, opts[i])), false, TextAnchor.MiddleLeft);
                return y - (RowH + Gap);
            }
            if (val is Vector2 v2)
            {
                Head();
                float fw = (w - Gap) * 0.5f;
                MarkFormula(InputRow(content, x, y, fw, LevelVars.FormulaOf(e2, k + ".x") ?? VecComp(v2.x),
                    sv => CommitVec(c, ed, e2, p2, k, true, sv, v2)), e2, k + ".x", VecComp(v2.x));
                MarkFormula(InputRow(content, x + fw + Gap, y, fw, LevelVars.FormulaOf(e2, k + ".y") ?? VecComp(v2.y),
                    sv => CommitVec(c, ed, e2, p2, k, false, sv, v2)), e2, k + ".y", VecComp(v2.y));
                return y - (RowH + Gap);
            }
            if (val is Tuple<int, TileRelativeTo> tile)
            {
                Head();
                float fw = (w - Gap) * 0.45f;
                InputRow(content, x, y, fw, tile.Item1.ToString(), sv =>
                {
                    int n;
                    if (ExprEval.TryParseInt(sv, out n))
                    {
                        var cur2 = ValOf(e2, k, tile) as Tuple<int, TileRelativeTo>;
                        Commit(c, ed, e2, p2, k, Tuple.Create(n, cur2 != null ? cur2.Item2 : tile.Item2));
                    }
                });
                var trArr = Enum.GetValues(typeof(TileRelativeTo));
                var trLabels = new System.Collections.Generic.List<string>(trArr.Length);
                int trCur = 0;
                for (int i = 0; i < trArr.Length; i++)
                {
                    var tv = (TileRelativeTo)trArr.GetValue(i);
                    trLabels.Add(LocEnum("TileRelativeTo", tv.ToString()));
                    if (tv == tile.Item2) trCur = i;
                }
                RoundedRectGraphic trBg = null;
                trBg = Cell(content, LocEnum("TileRelativeTo", tile.Item2.ToString()) + "  ▾", x + fw + Gap, y, w - fw - Gap, RowH,
                    () => UI.EditorDropdown.Open((RectTransform)trBg.transform, trLabels, trCur, i =>
                    {
                        var cur2 = ValOf(e2, k, tile) as Tuple<int, TileRelativeTo> ?? tile;
                        Commit(c, ed, e2, p2, k, Tuple.Create(cur2.Item1, (TileRelativeTo)trArr.GetValue(i)));
                    }), false, TextAnchor.MiddleLeft);
                return y - (RowH + Gap);
            }
            if (val is Tuple<float, float> fpv)
                return EventRowsParticle.FloatPairRow(c, ed, e2, p2, k, fpv, lbl, lblCol, x, w, y);
            if (val is Tuple<Vector2, Vector2> vrv)
                return EventRowsParticle.Vector2RangeRow(c, ed, e2, p2, k, vrv, lbl, lblCol, x, w, y);
            if (val is ADOFAI.Editor.Models.SerializedMinMaxGradient mmg)
                return EventRowsParticle.GradientRow(c, ed, e2, p2, k, mmg, lbl, lblCol, x, w, y);

            bool isColor = false;
            try { isColor = pi.controlType.ToString().IndexOf("Color", StringComparison.OrdinalIgnoreCase) >= 0; }
            catch { }
            // pi.type, not controlType: AddParticle's decorationImage is "control": "Hidden"
            // (the game edits it in its own particle panel), so the controlType test skipped the
            // browse button on exactly the field that most needs one.
            bool isFile = false;
            try { isFile = pi.type == ADOFAI.PropertyType.File; } catch { }
            int lines = longText ? 2 : 1;   // the least; a long text grows its field (FitTall)
            var lblGo = Head();
            /* data[key] holds the BOXED, TYPED value. Anything the branches above didn't claim
               would be rendered by FormatVal as a type name and written back by CommitText as
               a STRING — that is what destroys a particle's FloatPair/gradient values. Show it
               read-only instead of offering an edit that corrupts. */
            if (!(val == null || val is string || val is int || val is long
                  || val is float || val is double))
            {
                Label(content, FormatVal(val), x, y, w, RowH, new Color(0.45f, 0.45f, 0.5f, 1f));
                return y - (RowH + Gap);
            }
            // The song offset gets a Suggest button: the value is measurable from the audio, and
            // typing a number, playtesting, and typing another is the alternative.
            bool isOffset = k == "offset" && e2.eventType == ADOFAI.LevelEventType.SongSettings;
            float rightW = isFile ? 30f : (isColor ? RowH : (isOffset ? 64f : 0f));
            float inputW = w - (rightW > 0f ? rightW + Gap : 0f);
            bool numeric = val is int || val is long || val is float || val is double;
            string shown = numeric ? LevelVars.FormulaOf(e2, k) ?? FormatVal(val) : FormatVal(val);
            var field = InputRow(content, x, y, inputW, shown, sv => CommitText(c, ed, e2, p2, k, sv, val), lines);
            if (numeric) MarkFormula(field, e2, k, FormatVal(val));
            // Tag fields (a decoration's tag, eventTag, RepeatEvents' and conditional events' tags)
            // suggest the level's tags as you type; Tab takes one.
            if (!numeric && lines == 1 && (k == "tag" || k.EndsWith("Tag", StringComparison.Ordinal)))
                UI.TagComplete.Bind(field, UI.TagComplete.LevelTags, sv => CommitText(c, ed, e2, p2, k, sv, val));
            /* Drag the label to scrub; middle-click restores the game's registry default. Skipped for
               formula-driven fields, which a scrub would overwrite with a plain number. Where the
               label also toggles the property, the scrub rides that hit target (it sits on top). */
            if (numeric && LevelVars.FormulaOf(e2, k) == null)
            {
                double? def = null;
                try { if (p2.value_default != null) def = Convert.ToDouble(p2.value_default); } catch { }
                UI.ScrubLabel.Attach(lblHit ?? lblGo, field, val is int || val is long, def);
            }
            // The artist field gets the game's verified-artist autocomplete (name + approval badge).
            if (k == "artist" && e2.eventType == ADOFAI.LevelEventType.LevelSettings)
                EditorArtistPicker.Bind(field, sv => CommitText(c, ed, e2, p2, k, sv, val));
            if (isFile)
            {
                // "…" opens the game's native file picker for this field's type (audio/image/video);
                // it copies the pick into the level folder and returns the basename we store.
                Cell(content, "…", x + inputW + Gap, y, rightW, RowH, () => BrowseFileField(c, ed, e2, p2, k), true);
            }
            else if (isColor)
            {
                /* A value commit does not rebuild this panel — its signature ignores values — so
                   the row has to show the change itself. Before, a picked colour was written to
                   the event while the hex field and the chip went on showing the old one, and
                   the chip reopened the wheel with the hex captured when the row was built. */
                RoundedRectGraphic sw = null;
                sw = Swatch(content, FormatVal(val), x + inputW + Gap, y, lbl, nv =>
                {
                    CommitText(c, ed, e2, p2, k, nv, val);
                    if (field != null) field.text = nv;
                    if (sw != null) sw.color = HexColor(nv);
                }, () => field != null ? field.text : FormatVal(val));
                // ...and a hex typed into the field recolours the chip.
                if (field != null) field.onEndEdit.AddListener(v => { if (sw != null) sw.color = HexColor(v); });
            }
            else if (isOffset)
            {
                // The waveform window owns this now: suggesting blind was a number with no way
                // to check it, and the same window scrubs the audio the offset is measured from.
                Cell(content, Loc.T("Audio"), x + inputW + Gap, y, rightW, RowH,
                    () => { EditorVisualizer.Open(); EditorVisualizer.Kit.BringToFront(); }, true);
            }
            return y - (((RectTransform)field.transform).sizeDelta.y + Gap);
        }

        // ── commits ──────────────────────────────────────────────────────────

        internal static void Commit(Ctx c, scnEditor ed, ADOFAI.LevelEvent evt, ADOFAI.PropertyInfo pi, string key, object v,
            Action inScope = null)
        {
            try
            {
                if (c.Scratch) { evt[key] = v; inScope?.Invoke(); }
                else using (new SaveStateScope(ed)) { evt[key] = v; inScope?.Invoke(); }
                c.AfterCommit?.Invoke(ed, evt, pi);
            }
            catch (Exception ex) { SapphireLog.Log("EventRows: edit failed: " + ex.Message); }
            c.MarkDirty?.Invoke();
        }

        /* Browse button for File-type properties: open the game's own native picker for the field's
           FileType (audio/image/video). ShowFileSelectorFor* handles the level-saved check + last
           folder, copies the pick into the level folder, and returns the relative basename we store —
           the same value the game's inspector would write. (mp3 songs the game would convert to ogg;
           we set the picked name as-is, which modern ADOFAI loads directly.) */
        private static void BrowseFileField(Ctx c, scnEditor ed, ADOFAI.LevelEvent evt, ADOFAI.PropertyInfo pi, string key)
        {
            try
            {
                string result;
                int ft = (int)pi.fileType;
                if (ft == 1) result = RDEditorUtils.ShowFileSelectorForImage(GameCompat.Str("editor.dialog.selectImage", null), -1L);
                else if (ft == 2) result = RDEditorUtils.ShowFileSelectorForVideo(GameCompat.Str("editor.dialog.selectVideo", null), -1L);
                else result = RDEditorUtils.ShowFileSelectorForAudio(GameCompat.Str("editor.dialog.selectSound", null), -1L);
                if (!string.IsNullOrEmpty(result)) Commit(c, ed, evt, pi, key, result);
            }
            catch (Exception ex) { SapphireLog.Log("EventRows: browse failed: " + ex.Message); }
        }

        private static void CommitText(Ctx c, scnEditor ed, ADOFAI.LevelEvent evt, ADOFAI.PropertyInfo pi,
            string key, string raw, object oldVal)
        {
            try
            {
                bool numeric = oldVal is float || oldVal is double || oldVal is int || oldVal is long;
                string formula = null;
                object v;
                // A number field given `$name` keeps the formula and stores its current result.
                if (numeric && LevelVars.IsFormula(raw))
                {
                    double d;
                    formula = raw.Trim();
                    if (!LevelVars.Eval(formula, out d)) { FormulaError(ed, formula); return; }
                    v = LevelVars.Coerce(d, oldVal);
                }
                else v = CoerceLike(raw, oldVal);
                if (c.Scratch) { evt[key] = v; if (numeric) LevelVars.SetFormula(evt, key, formula); }
                else using (new SaveStateScope(ed))
                {
                    evt[key] = v;
                    if (numeric) LevelVars.SetFormula(evt, key, formula);   // after the snapshot, so undo drops it
                }
                c.AfterCommit?.Invoke(ed, evt, pi);
            }
            catch (Exception ex) { SapphireLog.Log("EventRows: edit failed: " + ex.Message); }
        }

        // One Vector2 component, with the same formula rule as a plain number field.
        private static void CommitVec(Ctx c, scnEditor ed, ADOFAI.LevelEvent evt, ADOFAI.PropertyInfo pi,
            string key, bool isX, string raw, Vector2 fallback)
        {
            string formula = null;
            float f;
            if (LevelVars.IsFormula(raw))
            {
                double d;
                formula = raw.Trim();
                if (!LevelVars.Eval(formula, out d)) { FormulaError(ed, formula); return; }
                f = (float)d;
            }
            else f = ParseComp(raw);
            var cur = (Vector2)ValOf(evt, key, fallback);
            var nv = isX ? new Vector2(f, cur.y) : new Vector2(cur.x, f);
            string bk = key + (isX ? ".x" : ".y");
            Commit(c, ed, evt, pi, key, nv, () => LevelVars.SetFormula(evt, bk, formula));
        }

        private static void FormulaError(scnEditor ed, string formula)
        {
            try { ed.ShowNotification(Loc.T("Formula error") + " · " + formula, null, 0f); } catch { }
        }

        // A field driven by a formula shows it tinted, with the value it currently produces on hover.
        private static void MarkFormula(TMP_InputField field, ADOFAI.LevelEvent evt, string bindKey, string value)
        {
            if (field == null || LevelVars.FormulaOf(evt, bindKey) == null) return;
            var bg = field.GetComponent<RoundedRectGraphic>();
            if (bg != null) bg.color = new Color(Theme.Accent.r, Theme.Accent.g, Theme.Accent.b, 0.22f);
            UI.HoverTip.Attach(field.gameObject, "= " + value);
        }

        private static object CoerceLike(string raw, object oldVal)
        {
            raw = (raw ?? "").Trim();
            // Numeric fields accept arithmetic ("180*2", "100/3") like vanilla's inspector; the
            // type of the OLD value is what marks a field numeric, so text fields (tag, image
            // path, decText) are never evaluated — a tag of "e" stays "e", not 2.718.
            double d;
            if (oldVal is float || oldVal is double || oldVal is int || oldVal is long)
            {
                if (!ExprEval.TryParseDouble(raw, out d)) return oldVal;
                if (oldVal is float) return (float)d;
                if (oldVal is double) return d;
                // Override the editor's number constraints: the game's UI caps/steps live in its
                // own inspector, which Sapphire's native panel bypasses (no min/max here). Keep an
                // explicitly-typed FRACTION as a float rather than truncating it — e.g. decimal
                // song pitch — while whole numbers keep their original int/long type.
                if (d != System.Math.Floor(d)) return (float)d;
                return oldVal is long ? (object)(long)d : (object)(int)d;
            }
            return raw;
        }

        private static object ValOf(ADOFAI.LevelEvent evt, string key, object fallback)
        {
            try
            {
                var d = EditorEvents.EventData(evt);
                object v;
                if (d != null && d.TryGetValue(key, out v) && v != null) return v;
            }
            catch { }
            return fallback;
        }

        // ── builders (parented to the given content; reused by panels + tab rails) ──

        /* Per-property enable toggle — the ring+dot radio from the Ctrl+E settings menu
           (square-aligned, centered on the row), not the old glyph-in-a-box. `on` = enabled
           (not in the game's disabled dict). A 20×RowH transparent hit area holds it. */
        internal static void Radio(RectTransform content, bool on, float x, float y, Action onClick)
        {
            var hit = new GameObject("Radio", typeof(RectTransform));
            hit.transform.SetParent(content, false);
            var hr = (RectTransform)hit.transform;
            hr.anchorMin = hr.anchorMax = new Vector2(0f, 1f);
            hr.pivot = new Vector2(0f, 1f);
            hr.anchoredPosition = new Vector2(x, y);
            hr.sizeDelta = new Vector2(20f, RowH);
            var hbg = hit.AddComponent<Image>();
            hbg.color = new Color(0f, 0f, 0f, 0.01f);
            hbg.raycastTarget = true;

            const float ring = 16f, dotSz = 7f;
            var ringGo = new GameObject("Ring", typeof(RectTransform));
            ringGo.transform.SetParent(hit.transform, false);
            var rr = (RectTransform)ringGo.transform;
            rr.anchorMin = rr.anchorMax = new Vector2(0f, 0.5f);
            rr.pivot = new Vector2(0f, 0.5f);
            rr.anchoredPosition = new Vector2(1f, 0f);
            rr.sizeDelta = new Vector2(ring, ring);
            var rg = ringGo.AddComponent<RoundedRectGraphic>();
            rg.Radius = ring * 0.5f;
            rg.BorderWidth = 1.25f;
            rg.BorderColor = on ? Theme.ToggleOn : Theme.ToggleOff;
            rg.color = new Color(0f, 0f, 0f, 0f);
            rg.raycastTarget = false;
            if (on)
            {
                var dotGo = new GameObject("Dot", typeof(RectTransform));
                dotGo.transform.SetParent(ringGo.transform, false);
                var dr = (RectTransform)dotGo.transform;
                dr.anchorMin = dr.anchorMax = new Vector2(0.5f, 0.5f);
                dr.pivot = new Vector2(0.5f, 0.5f);
                dr.sizeDelta = new Vector2(dotSz, dotSz);
                var dg = dotGo.AddComponent<RoundedRectGraphic>();
                dg.Radius = dotSz * 0.5f;
                dg.color = Theme.ToggleOn;
                dg.raycastTarget = false;
            }
            UI.ClickHandler.Attach(hit, onClick);
        }

        // Transparent, raycastable hit target over a property's label so clicking the label toggles
        // its enable radio. Sits under the non-raycast label text; covers only the label height so
        // it never steals clicks from the field below.
        private static GameObject LabelToggle(RectTransform content, float x, float y, float w, float h, Action onClick)
        {
            if (onClick == null) return null;
            var go = new GameObject("LblHit", typeof(RectTransform));
            go.transform.SetParent(content, false);
            var r = (RectTransform)go.transform;
            r.anchorMin = r.anchorMax = new Vector2(0f, 1f);
            r.pivot = new Vector2(0f, 1f);
            r.anchoredPosition = new Vector2(x, y);
            r.sizeDelta = new Vector2(w, h);
            var bg = go.AddComponent<RoundedRectGraphic>();
            bg.color = new Color(0f, 0f, 0f, 0.01f); // invisible but catches the click
            bg.raycastTarget = true;
            UI.ClickHandler.Attach(go, onClick);
            return go;
        }

        // RowH-square colour chip for a hex string; magenta marks an unparseable value.
        // With `pick`, the chip is the button that opens the HSV/RGB wheel for that value.
        internal static RoundedRectGraphic Swatch(RectTransform content, string hex, float x, float y,
            string title = null, Action<string> pick = null, Func<string> current = null)
        {
            var go = new GameObject("Sw", typeof(RectTransform));
            go.transform.SetParent(content, false);
            var r = (RectTransform)go.transform;
            r.anchorMin = r.anchorMax = new Vector2(0f, 1f);
            r.pivot = new Vector2(0f, 1f);
            r.anchoredPosition = new Vector2(x, y);
            r.sizeDelta = new Vector2(RowH, RowH);
            var bg = go.AddComponent<RoundedRectGraphic>();
            bg.Radius = 5f;
            Color col;
            bg.color = HexColor(hex);
            bg.BorderWidth = 1f;
            bg.BorderColor = new Color(1f, 1f, 1f, 0.2f);
            bg.raycastTarget = pick != null;
            if (pick != null)
                UI.ClickHandler.Attach(go, () =>
                    UI.ColorWheel.OpenHex(title, current != null ? current() : hex, pick, r));
            return bg;
        }

        // Magenta marks a value that does not parse, so a bad hex is visible rather than black.
        internal static Color HexColor(string hex)
        {
            Color col;
            return ColorUtility.TryParseHtmlString("#" + (hex ?? "").Trim().TrimStart('#'), out col)
                ? col : Color.magenta;
        }

        internal static GameObject Label(RectTransform content, string text, float x, float y, float w, float h, Color color)
        {
            var go = new GameObject("L", typeof(RectTransform));
            go.transform.SetParent(content, false);
            var r = (RectTransform)go.transform;
            r.anchorMin = r.anchorMax = new Vector2(0f, 1f);
            r.pivot = new Vector2(0f, 1f);
            r.anchoredPosition = new Vector2(x, y);
            r.sizeDelta = new Vector2(w, h);
            var t = UIBuilder.Tmp(go, text, 11.5f, TextAnchor.MiddleLeft, color);
            t.enableWordWrapping = false;
            t.overflowMode = TextOverflowModes.Ellipsis;
            t.raycastTarget = false;
            return go;
        }

        // A 2-option enum as a side-by-side segmented toggle (label row already emitted): the
        // current option is accent-tinted. Reads far better than a dropdown for on/off-style enums.
        private static float TwoButtons(RectTransform content, float x, float y, float w,
            System.Collections.Generic.IList<string> labels, int curIdx, Action<int> onPick)
        {
            float half = (w - Gap) * 0.5f;
            for (int i = 0; i < 2; i++)
            {
                int ii = i;
                var b = Cell(content, labels[i], x + i * (half + Gap), y, half, RowH, () => onPick(ii), true);
                b.color = PanelKit.Tint(curIdx == i);
            }
            return y - (RowH + Gap);
        }

        internal static RoundedRectGraphic Cell(RectTransform content, string text, float x, float y, float w, float h,
            Action onClick, bool button, TextAnchor anchor = TextAnchor.MiddleCenter)
        {
            var go = new GameObject("C", typeof(RectTransform));
            go.transform.SetParent(content, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, y);
            rt.sizeDelta = new Vector2(w, h);
            var bg = go.AddComponent<RoundedRectGraphic>();
            bg.Radius = 5f;
            bg.color = button ? new Color(1f, 1f, 1f, 0.08f) : new Color(1f, 1f, 1f, 0.05f);
            bg.raycastTarget = true;
            var lGo = new GameObject("L", typeof(RectTransform));
            lGo.transform.SetParent(go.transform, false);
            var lr = (RectTransform)lGo.transform;
            lr.anchorMin = Vector2.zero; lr.anchorMax = Vector2.one;
            lr.offsetMin = new Vector2(anchor == TextAnchor.MiddleLeft ? 8f : 0f, 0f);
            lr.offsetMax = Vector2.zero;
            var t = UIBuilder.Tmp(lGo, text, 12f, anchor, Theme.Text);
            t.enableWordWrapping = false;
            t.overflowMode = TextOverflowModes.Ellipsis;
            t.raycastTarget = false;
            UI.ClickHandler.Attach(go, onClick);
            return bg;
        }

        // A delete button: red trash can in place of a "×" label.
        internal static RoundedRectGraphic TrashCell(RectTransform content, float x, float y, float w, float h, Action onClick)
        {
            var bg = Cell(content, "", x, y, w, h, onClick, true);
            PanelKit.Icon(bg.gameObject, "trash", Theme.DangerText);
            return bg;
        }

        internal static TMP_InputField InputRow(RectTransform content, float x, float y, float w, string value, Action<string> commit,
                                                int lines = 1)
        {
            var go = new GameObject("F", typeof(RectTransform));
            go.transform.SetParent(content, false);
            var r = (RectTransform)go.transform;
            r.anchorMin = r.anchorMax = new Vector2(0f, 1f);
            r.pivot = new Vector2(0f, 1f);
            r.anchoredPosition = new Vector2(x, y);
            r.sizeDelta = new Vector2(w, RowH * lines);
            var bg = go.AddComponent<RoundedRectGraphic>();
            bg.Radius = 5f;
            bg.color = new Color(1f, 1f, 1f, 0.08f);
            bg.raycastTarget = true;
            go.AddComponent<RectMask2D>(); // clip long values (e.g. a filename) to the field, not onto the browse "…"
            var txtGo = new GameObject("T", typeof(RectTransform));
            txtGo.transform.SetParent(go.transform, false);
            var tr = (RectTransform)txtGo.transform;
            tr.anchorMin = Vector2.zero; tr.anchorMax = Vector2.one;
            bool multi = lines > 1;
            tr.offsetMin = new Vector2(7f, multi ? 4f : 0f); tr.offsetMax = new Vector2(-7f, multi ? -4f : 0f);
            var txt = UIBuilder.Tmp(txtGo, value, 12f, multi ? TextAnchor.UpperLeft : TextAnchor.MiddleLeft, Theme.Text);
            txt.richText = false;
            if (multi) txt.enableWordWrapping = true;
            var field = UIBuilder.BuildInputField(go, txt);
            // Enter makes a new line in a multi-line field; it commits when focus leaves.
            field.lineType = multi ? TMP_InputField.LineType.MultiLineNewline : TMP_InputField.LineType.SingleLine;
            field.text = value;
            field.onEndEdit.AddListener(v => commit(v));
            if (multi) FitTall(content, field, txt, RowH * lines);
            return field;
        }

        /* A multi-line field is as tall as its text, from minH up to TallMax; past that it scrolls,
           with a scrollbar and the wheel (UIBuilder.FieldTakesWheel). Typing resizes it in place and
           moves the rows under it, since a value edit doesn't rebuild the panel. */
        private const float TallMax = RowH * 10f;
        private static void FitTall(RectTransform content, TMP_InputField field, TextMeshProUGUI txt, float minH)
        {
            var r = (RectTransform)field.transform;
            var tr = txt.rectTransform;
            Scrollbar bar = null;
            bool live = false;
            field.scrollSensitivity = 0f;   // its own wheel handling: FieldTakesWheel does it
            UIBuilder.WheelField(field);
            Action fit = () =>
            {
                float need = txt.GetPreferredValues(field.text, r.sizeDelta.x - 14f, 0f).y + 8f;
                bool over = need > TallMax;
                float h = Mathf.Clamp(need, minH, TallMax), d = h - r.sizeDelta.y;
                if (Mathf.Abs(d) > 0.5f)
                {
                    if (live)
                    {
                        float top = r.anchoredPosition.y;
                        foreach (RectTransform s in content)
                            if (s != r && s.anchoredPosition.y < top - 0.5f) s.anchoredPosition -= new Vector2(0f, d);
                        content.sizeDelta += new Vector2(0f, d);
                    }
                    r.sizeDelta = new Vector2(r.sizeDelta.x, h);
                }
                if (over && bar == null) bar = TallBar(r);
                if (bar != null && bar.gameObject.activeSelf != over) bar.gameObject.SetActive(over);
                float right = over ? -14f : -7f;
                if (Mathf.Abs(tr.offsetMax.x - right) > 0.1f) tr.offsetMax = new Vector2(right, tr.offsetMax.y);
                var want = over ? bar : null;
                if (field.verticalScrollbar != want)
                {
                    field.verticalScrollbar = want;
                    field.enabled = false; field.enabled = true;   // OnEnable sizes the bar to the text
                }
            };
            fit();
            live = true;
            field.onValueChanged.AddListener(_ => fit());
        }

        internal static Scrollbar TallBar(RectTransform field)
        {
            var go = new GameObject("SB", typeof(RectTransform));
            go.transform.SetParent(field, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = new Vector2(1f, 0f); rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(-8f, 4f); rt.offsetMax = new Vector2(-3f, -4f);
            var track = go.AddComponent<RoundedRectGraphic>();
            track.Radius = 2.5f;
            track.color = new Color(1f, 1f, 1f, 0.06f);
            var hGo = new GameObject("H", typeof(RectTransform));
            hGo.transform.SetParent(go.transform, false);
            var hr = (RectTransform)hGo.transform;
            hr.offsetMin = hr.offsetMax = Vector2.zero;
            var handle = hGo.AddComponent<RoundedRectGraphic>();
            handle.Radius = 2.5f;
            handle.color = new Color(1f, 1f, 1f, 0.35f);
            var sb = go.AddComponent<Scrollbar>();
            sb.handleRect = hr;
            sb.targetGraphic = handle;
            sb.direction = Scrollbar.Direction.TopToBottom;   // value 0 = top, as TMP_InputField scrolls
            sb.navigation = new Navigation { mode = Navigation.Mode.None };
            return sb;
        }

        // ── small shared helpers ──────────────────────────────────────────────

        internal static string LocEnum(string enumType, string value)
        {
            if (!string.IsNullOrEmpty(enumType))
                try
                {
                    bool ex;
                    var loc = GameCompat.StrCheck("enum." + enumType + "." + value, out ex, null);
                    if (ex && !string.IsNullOrEmpty(loc)) return loc;
                }
                catch { }
            return Loc.T(value);
        }

        private static object StepEnum(Enum cur, int dir)
        {
            var vals = Enum.GetValues(cur.GetType());
            int idx = Array.IndexOf(vals, cur);
            return vals.GetValue(((idx + dir) % vals.Length + vals.Length) % vals.Length);
        }

        private static string VecComp(float v) => float.IsNaN(v) ? "" : v.ToString("0.###");

        // NaN is the "component disabled" sentinel (VecComp renders it blank), so an unparseable
        // component — including a blank one — must stay NaN rather than collapse to 0.
        private static float ParseComp(string sv)
        {
            float f;
            return ExprEval.TryParseFloat(sv, out f) ? f : float.NaN;
        }

        private static string FormatVal(object v)
        {
            if (v == null) return "";
            if (v is string s) return s;
            if (v is bool b) return b ? "true" : "false";
            if (v is float f) return f.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);
            if (v is double d) return d.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);
            if (v is Vector2 p) return p.x + ", " + p.y;
            return v.ToString();
        }
    }
}
