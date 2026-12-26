using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Sapphire
{
    /* Edits several events through one, the lead: the settings every one has, shown with the
       lead's values and marked where they differ, and an edit to the lead spread to the rest —
       only the part that changed (one axis of a Vector2, one half of a pair, the on/off toggle, a
       $formula), so each keeps its own value in the rest. Spread runs right after the edit's
       SaveStateScope, which snapshots the level before it, so one undo takes back every change.
       Used by the decoration inspector and the event panel's settings page.
       Staged (the event panel): edits go to a Draft, a copy of the lead, and nothing reaches the
       level until ApplyDraft. A number setting that differs across them can then take an
       operation (+5, -5, *2, /2) worked on each one's own value instead of overriding it, and a
       number, position or colour a step: each event the amount more than the one before. */
    internal sealed class MultiEdit
    {
        internal ADOFAI.LevelEvent Lead;
        internal readonly List<ADOFAI.LevelEvent> Rest = new List<ADOFAI.LevelEvent>();
        // the lead's settings as last rendered, to tell what an edit changed
        private readonly Dictionary<string, object> _before = new Dictionary<string, object>();
        private readonly Dictionary<string, bool> _beforeOff = new Dictionary<string, bool>();
        private readonly HashSet<string> _mixed = new HashSet<string>();
        private readonly List<ADOFAI.LevelEvent> _order = new List<ADOFAI.LevelEvent>();   // Lead and Rest as handed in

        internal void Set(ADOFAI.LevelEvent lead, IEnumerable<ADOFAI.LevelEvent> others)
        {
            Lead = lead;
            Rest.Clear(); _order.Clear();
            if (others != null)
                foreach (var e in others)
                {
                    if (e == null) continue;
                    if (e != lead) Rest.Add(e);
                    _order.Add(e);
                }
            if (lead != null && !_order.Contains(lead)) _order.Insert(0, lead);
        }

        internal void Clear() { Lead = null; Rest.Clear(); _order.Clear(); _mixed.Clear(); Unstage(); }

        // The order a step counts in: by tile, then as handed in (the panel's order, or the level's).
        private List<ADOFAI.LevelEvent> InOrder() => _order.OrderBy(e => e.floor).ToList();

        // ── staged: a draft, applied in one go ──

        internal ADOFAI.LevelEvent Draft;
        private readonly HashSet<ADOFAI.LevelEvent> _draftFor = new HashSet<ADOFAI.LevelEvent>();
        private readonly HashSet<string> _opMode = new HashSet<string>();   // settings in Operation mode
        private readonly Dictionary<string, string> _ops = new Dictionary<string, string>();   // by formula key: "*2"
        private readonly Dictionary<string, string> _step = new Dictionary<string, string>();  // settings in Step mode: the amount typed
        private static readonly string[] Sfx = { "", ".x", ".y" };       // a setting's formula keys

        // After Set: a draft for Lead + Rest, kept while they stay the same events.
        internal void Stage()
        {
            if (Lead == null) { Unstage(); return; }
            if (Draft != null && _draftFor.Count == Rest.Count + 1 && _draftFor.Contains(Lead)
                && Rest.TrueForAll(_draftFor.Contains)) return;
            Unstage();
            try { Draft = Lead.Copy(); }
            catch (Exception ex) { SapphireLog.Log("Bulk edit: draft failed: " + ex.Message); return; }
            var d = EditorEvents.EventData(Lead);
            if (d != null) foreach (var k in d.Keys) CopyFormulas(Lead, Draft, k);
            _draftFor.Add(Lead);
            _draftFor.UnionWith(Rest);
        }

        internal void Unstage() { Draft = null; _draftFor.Clear(); _opMode.Clear(); _ops.Clear(); _step.Clear(); }

        private bool CanOp(string key, object v) => _mixed.Contains(key) && Numeric(v);
        private bool CanStep(object v) => Rest.Count > 0 && EditorPatterns.Steppable(v);

        // null: no choice (nothing to work on or step); else whether it takes an operation
        internal bool? OpMode(string key)
        {
            if (Draft == null) return null;
            var d = EditorEvents.EventData(Lead);
            object v;
            if (d == null || !d.TryGetValue(key, out v) || !(CanOp(key, v) || CanStep(v))) return null;
            return _opMode.Contains(key);
        }

        // null: not in Step mode; else the amount typed
        internal string StepOf(string key) { string t; return _step.TryGetValue(key, out t) ? t : null; }
        internal void SetStep(string key, string text) { if (_step.ContainsKey(key)) _step[key] = (text ?? "").Trim(); }

        /* Override, Operation (a number that differs), Step, and round again. The draft goes back to
           the lead's value, or in Step to the first event's, where the step starts; an operation or
           an amount starts empty. */
        internal void ToggleOp(string key)
        {
            var d = Lead != null ? EditorEvents.EventData(Lead) : null;
            object lv;
            if (Draft == null || d == null || !d.TryGetValue(key, out lv)) return;
            if (_step.Remove(key)) { }
            else if (_opMode.Remove(key)) { if (CanStep(lv)) _step[key] = ""; }
            else if (CanOp(key, lv)) _opMode.Add(key);
            else if (CanStep(lv)) _step[key] = "";
            foreach (var s in Sfx) _ops.Remove(key + s);
            Draft[key] = lv;
            CopyFormulas(Lead, Draft, key);
            if (!_step.ContainsKey(key)) return;
            Draft[key] = First(key, lv);
            foreach (var s in Sfx) LevelVars.SetFormula(Draft, key + s, null);
        }

        // The setting on the first event in step order that holds it as `like` does.
        private object First(string key, object like)
        {
            foreach (var e in InOrder())
            {
                var d = EditorEvents.EventData(e);
                object v;
                if (d != null && d.TryGetValue(key, out v) && v != null && like != null && v.GetType() == like.GetType()) return v;
            }
            return like;
        }

        /* Step: the i-th event's value, `start` moved i times by the amount (Ramp's Step reads it).
           An axis of a position with nothing to add holds the start typed for it (it differs from
           `untyped`), or else stays the event's own. Null: the amount doesn't read. */
        internal static object Stepped(object start, object untyped, string amount, int i, object theirs)
        {
            object v = EditorPatterns.Stepped(start, amount, i);
            if (!(v is Vector2 s) || !(start is Vector2 a) || !(theirs is Vector2 t)) return v;
            var one = (Vector2)EditorPatterns.Stepped(start, amount, 1);
            var u = untyped is Vector2 uv ? uv : a;
            if (one.x.Equals(a.x)) s.x = a.x.Equals(u.x) ? t.x : a.x;
            if (one.y.Equals(a.y)) s.y = a.y.Equals(u.y) ? t.y : a.y;
            return s;
        }

        // The first Step amount that can't be read, as the message to show; null when all can.
        internal string StepError()
        {
            var dd = Draft != null ? EditorEvents.EventData(Draft) : null;
            if (dd == null) return null;
            foreach (var kv in _step)
            {
                object start;
                if (kv.Value.Length == 0 || !dd.TryGetValue(kv.Key, out start)) continue;
                string err = EditorPatterns.StepError(start, kv.Value, EditorPatterns.FieldName(Draft, kv.Key));
                if (err != null) return err;
            }
            return null;
        }

        // bind: key, or key.x / key.y for one axis of a Vector2
        internal string OpOf(string bind) { string t; return _ops.TryGetValue(bind, out t) ? t : ""; }
        internal void SetOp(string bind, string text) { _ops[bind] = (text ?? "").Trim(); }

        /* "+5", "-5" (a bare number adds too), "*2" / "x2", "/2"; the number may be an expression.
           False when it isn't one, or divides by 0. */
        internal static bool ParseOp(string s, out char op, out double n)
        {
            op = '+'; n = 0;
            s = (s ?? "").Trim().Replace('×', '*').Replace('÷', '/');
            if (s.Length == 0) return false;
            if (s[0] == '*' || s[0] == '/' || s[0] == '+') { op = s[0]; s = s.Substring(1); }
            else if (s[0] == 'x' || s[0] == 'X') { op = '*'; s = s.Substring(1); }
            if (!ExprEval.TryEval(s, out n) || double.IsNaN(n) || double.IsInfinity(n)) return false;
            return op != '/' || n != 0;
        }

        // an operation that changes something: not +0, *1, /1
        private static bool Live(string text)
        {
            char op; double n;
            return ParseOp(text, out op, out n) && !(op == '+' ? n == 0 : n == 1);
        }

        private static double Work(double v, string text)
        {
            char op; double n;
            if (!ParseOp(text, out op, out n)) return v;
            return op == '*' ? v * n : op == '/' ? v / n : v + n;
        }

        // The settings the draft changes: a value, a formula, an amount to add, the on/off toggle.
        internal List<string> Changes()
        {
            var r = new List<string>();
            var dd = Draft != null ? EditorEvents.EventData(Draft) : null;
            var ld = Lead != null ? EditorEvents.EventData(Lead) : null;
            if (dd == null || ld == null) return r;
            foreach (var kv in dd)
            {
                object lv;
                if (!ld.TryGetValue(kv.Key, out lv)) continue;
                string amount = StepOf(kv.Key);   // in Step only an amount writes: blank leaves the setting alone
                bool changed = amount != null ? amount.Length > 0
                    : _opMode.Contains(kv.Key)
                    ? Live(OpOf(kv.Key)) || Live(OpOf(kv.Key + ".x")) || Live(OpOf(kv.Key + ".y"))
                    : !Same(kv.Value, lv) || FormulaChanged(kv.Key);
                if (changed || Off(Draft, kv.Key) != Off(Lead, kv.Key)) r.Add(kv.Key);
            }
            return r;
        }

        /* Writes the draft's changes into Lead and Rest as one undo step and drops the draft.
           Override sets the changed part (one axis, one half of a pair) and its formula; an
           operation works on each one's own value, which then stands as a plain number, as a
           stepped one does. Returns the settings written; count: the events. */
        internal List<string> ApplyDraft(scnEditor ed, out int count)
        {
            count = 0;
            var keys = Changes();
            if (keys.Count == 0) return keys;
            var members = InOrder();
            var ld = EditorEvents.EventData(Lead);
            var dd = EditorEvents.EventData(Draft);
            using (new SaveStateScope(ed))
                foreach (var k in keys)
                {
                    // the lead is a member too: read what it held before this setting is written
                    object old, nv;
                    if (!ld.TryGetValue(k, out old) || !dd.TryGetValue(k, out nv)) continue;
                    bool opMode = _opMode.Contains(k), off = Off(Draft, k), offChanged = off != Off(Lead, k);
                    string amount = StepOf(k);
                    object first = amount != null ? First(k, nv) : null;
                    var fx = new string[Sfx.Length];
                    var fc = new bool[Sfx.Length];
                    for (int i = 0; i < Sfx.Length; i++)
                    {
                        fx[i] = LevelVars.FormulaOf(Draft, k + Sfx[i]);
                        fc[i] = fx[i] != LevelVars.FormulaOf(Lead, k + Sfx[i]);
                    }
                    for (int i = 0; i < members.Count; i++)
                    {
                        var g = members[i];
                        var gd = EditorEvents.EventData(g);
                        object theirs;
                        if (gd == null || !gd.TryGetValue(k, out theirs)) continue;
                        try
                        {
                            if (amount != null)
                            {
                                object v = amount.Length > 0 && nv != null && (theirs == null || theirs.GetType() == nv.GetType())
                                    ? Stepped(nv, first, amount, i, theirs) : null;
                                if (v != null)
                                {
                                    g[k] = v;
                                    foreach (var s in Sfx) LevelVars.SetFormula(g, k + s, null);
                                }
                            }
                            else if (opMode)
                            {
                                if (theirs is Vector2 tv)
                                {
                                    string ox = OpOf(k + ".x"), oy = OpOf(k + ".y");
                                    bool lx = Live(ox), ly = Live(oy);
                                    if (lx || ly) g[k] = new Vector2(lx ? (float)Work(tv.x, ox) : tv.x, ly ? (float)Work(tv.y, oy) : tv.y);
                                    if (lx) LevelVars.SetFormula(g, k + ".x", null);
                                    if (ly) LevelVars.SetFormula(g, k + ".y", null);
                                }
                                else if (Live(OpOf(k)))
                                {
                                    g[k] = AsLike(Work(Convert.ToDouble(theirs), OpOf(k)), theirs);
                                    LevelVars.SetFormula(g, k, null);
                                }
                            }
                            else if (nv is Vector2 n && old is Vector2 o && theirs is Vector2 t)
                            {
                                bool cx = n.x != o.x || fc[1], cy = n.y != o.y || fc[2];
                                if (cx || cy) g[k] = new Vector2(cx ? n.x : t.x, cy ? n.y : t.y);
                                if (cx) LevelVars.SetFormula(g, k + ".x", fx[1]);
                                if (cy) LevelVars.SetFormula(g, k + ".y", fx[2]);
                            }
                            else if (!Same(nv, old) || fc[0])
                            {
                                if (theirs == null || nv == null || theirs.GetType() == nv.GetType()) g[k] = Merge(old, nv, theirs);
                                LevelVars.SetFormula(g, k, fx[0]);
                            }
                            if (offChanged && g.disabled != null) g.disabled[k] = off;
                        }
                        catch (Exception ex) { SapphireLog.Log("Bulk edit failed: " + ex.Message); }
                    }
                }
            count = members.Count;
            Unstage();
            return keys;
        }

        private bool FormulaChanged(string k)
        {
            foreach (var s in Sfx) if (LevelVars.FormulaOf(Draft, k + s) != LevelVars.FormulaOf(Lead, k + s)) return true;
            return false;
        }

        private static void CopyFormulas(ADOFAI.LevelEvent from, ADOFAI.LevelEvent to, string k)
        {
            foreach (var s in Sfx) LevelVars.SetFormula(to, k + s, LevelVars.FormulaOf(from, k + s));
        }

        private static bool Numeric(object v) => v is int || v is long || v is float || v is double || v is Vector2;

        private static object AsLike(double d, object like)
        {
            if (like is int) return (int)Math.Round(d);
            if (like is long) return (long)Math.Round(d);
            if (like is double) return d;
            return (float)d;
        }

        // boxed values: Equals for numbers/strings/enums/Vector2, ToString for the reference pairs
        private static bool Same(object a, object b)
        {
            if (a == null || b == null) return ReferenceEquals(a, b);
            return a.Equals(b) || (a.GetType() == b.GetType() && a.ToString() == b.ToString());
        }

        internal bool Has(string key)
        {
            foreach (var g in Rest)
            {
                var gd = EditorEvents.EventData(g);
                if (gd == null || !gd.ContainsKey(key)) return false;
            }
            return true;
        }

        internal bool Mixed(string key) => _mixed.Contains(key);

        internal long Hash()
        {
            long h = 0;
            foreach (var g in Rest) h = h * 31 + g.GetHashCode() + DataHash(g);
            return h;
        }

        internal static long DataHash(ADOFAI.LevelEvent e)
        {
            long h = 0;
            var d = EditorEvents.EventData(e);
            if (d != null)
                foreach (var kv in d)
                    h = h * 31 + (kv.Key?.GetHashCode() ?? 0) + (kv.Value?.GetHashCode() ?? 0);
            return h;
        }

        // Before rendering: records the lead's values and which settings differ.
        internal void Snapshot()
        {
            _before.Clear(); _beforeOff.Clear(); _mixed.Clear();
            var data = Lead != null ? EditorEvents.EventData(Lead) : null;
            if (data == null) return;
            foreach (var kv in data)
            {
                bool off = Off(Lead, kv.Key);
                _before[kv.Key] = kv.Value;
                _beforeOff[kv.Key] = off;
                foreach (var g in Rest)
                {
                    var gd = EditorEvents.EventData(g);
                    object v;
                    if (gd != null && gd.TryGetValue(kv.Key, out v) && (!Equals(v, kv.Value) || Off(g, kv.Key) != off))
                    { _mixed.Add(kv.Key); break; }
                }
            }
        }

        // From the row engine's AfterCommit, for an edit to evt.
        internal void Spread(ADOFAI.LevelEvent evt)
        {
            if (evt != Lead || Rest.Count == 0) return;
            var data = EditorEvents.EventData(evt);
            if (data == null) return;
            foreach (var kv in data)
            {
                object old;
                bool wasOff, off = Off(evt, kv.Key);
                bool changed = _before.TryGetValue(kv.Key, out old) && !Equals(old, kv.Value);
                _beforeOff.TryGetValue(kv.Key, out wasOff);
                if (!changed && off == wasOff) continue;
                foreach (var g in Rest)
                {
                    var gd = EditorEvents.EventData(g);
                    object theirs;
                    if (gd == null || !gd.TryGetValue(kv.Key, out theirs)) continue;
                    try
                    {
                        if (changed && (theirs == null || kv.Value == null || theirs.GetType() == kv.Value.GetType()))
                        {
                            g[kv.Key] = Merge(old, kv.Value, theirs);
                            if (kv.Value is Vector2 n && old is Vector2 o)
                            {
                                if (n.x != o.x) LevelVars.SetFormula(g, kv.Key + ".x", LevelVars.FormulaOf(evt, kv.Key + ".x"));
                                if (n.y != o.y) LevelVars.SetFormula(g, kv.Key + ".y", LevelVars.FormulaOf(evt, kv.Key + ".y"));
                            }
                            else LevelVars.SetFormula(g, kv.Key, LevelVars.FormulaOf(evt, kv.Key));
                        }
                        if (off != wasOff && g.disabled != null) g.disabled[kv.Key] = off;
                    }
                    catch (Exception ex) { SapphireLog.Log("Bulk edit failed: " + ex.Message); }
                }
            }
            Snapshot();
        }

        private static bool Off(ADOFAI.LevelEvent e, string key)
        {
            try { return e.disabled != null && e.disabled.TryGetValue(key, out bool d) && d; }
            catch { return false; }
        }

        // nv where it differs from old, theirs elsewhere: per axis for a Vector2, per item for a pair.
        // ponytail: reference values (a particle gradient) are shared, not copied; clone if one ever gets edited in place
        private static object Merge(object old, object nv, object theirs)
        {
            if (nv is Vector2 n && old is Vector2 o && theirs is Vector2 t)
                return new Vector2(n.x != o.x ? n.x : t.x, n.y != o.y ? n.y : t.y);
            var ty = nv?.GetType();
            if (ty != null && ty.IsGenericType && ty.GetGenericTypeDefinition() == typeof(Tuple<,>)
                && old != null && old.GetType() == ty && theirs != null && theirs.GetType() == ty)
            {
                var p1 = ty.GetProperty("Item1"); var p2 = ty.GetProperty("Item2");
                object a = Equals(p1.GetValue(nv), p1.GetValue(old)) ? p1.GetValue(theirs) : p1.GetValue(nv);
                object b = Equals(p2.GetValue(nv), p2.GetValue(old)) ? p2.GetValue(theirs) : p2.GetValue(nv);
                return Activator.CreateInstance(ty, a, b);
            }
            return nv;
        }
    }
}
