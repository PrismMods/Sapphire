using System;
using System.Collections.Generic;
using UnityEngine;

namespace Sapphire
{
    /* Edits several events through one, the lead: the settings every one has, shown with the
       lead's values and marked where they differ, and an edit to the lead spread to the rest —
       only the part that changed (one axis of a Vector2, one half of a pair, the on/off toggle, a
       $formula), so each keeps its own value in the rest. Spread runs right after the edit's
       SaveStateScope, which snapshots the level before it, so one undo takes back every change.
       Used by the decoration inspector and the event panel's settings page. */
    internal sealed class MultiEdit
    {
        internal ADOFAI.LevelEvent Lead;
        internal readonly List<ADOFAI.LevelEvent> Rest = new List<ADOFAI.LevelEvent>();
        // the lead's settings as last rendered, to tell what an edit changed
        private readonly Dictionary<string, object> _before = new Dictionary<string, object>();
        private readonly Dictionary<string, bool> _beforeOff = new Dictionary<string, bool>();
        private readonly HashSet<string> _mixed = new HashSet<string>();

        internal void Set(ADOFAI.LevelEvent lead, IEnumerable<ADOFAI.LevelEvent> others)
        {
            Lead = lead;
            Rest.Clear();
            if (others != null)
                foreach (var e in others) if (e != null && e != lead) Rest.Add(e);
        }

        internal void Clear() { Lead = null; Rest.Clear(); _mixed.Clear(); }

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
