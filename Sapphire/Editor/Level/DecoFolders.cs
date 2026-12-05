using System;
using System.Collections.Generic;
using System.Text;
using ADOFAI;

namespace Sapphire
{
    /* The decoration browser's own folders. The folder list is an EditorComment on floor 0
       ("sapphire-decofolders v1", then one "id<TAB>parent<TAB>name" line per folder) so it saves
       with the level, like the tempo map. A decoration is in folder N when its tag carries the
       token "sfolderN": membership then survives duplicate, copy-paste and reordering, and an extra
       tag token never changes which decorations an event's tag targets. A token whose folder is
       gone (pasted from another level) reads as top level. Callers own the SaveStateScope. */
    internal static class DecoFolders
    {
        internal const string Prefix = "sapphire-decofolders v1";
        private const string Tok = "sfolder";

        internal class Folder { public int Id, Parent; public string Name; }

        private static readonly List<Folder> _all = new List<Folder>();
        private static string _text;
        private static scnEditor _ed;
        private static int _frame = -1;

        private static bool Ours(LevelEvent e, out string text)
        {
            text = null;
            if (e == null || e.floor != 0 || e.eventType != LevelEventType.EditorComment) return false;
            try { text = e["comment"] as string; } catch { }
            return text != null && text.StartsWith(Prefix, StringComparison.Ordinal);
        }

        // Rescanned once a frame; decoded only when the comment's text changes (an edit or an undo).
        private static void Scan(scnEditor ed)
        {
            int f = UnityEngine.Time.frameCount;
            if (f == _frame && ed == _ed) return;
            _frame = f; _ed = ed;
            string t = null;
            if (ed != null && ed.events != null)
                foreach (var e in ed.events) if (Ours(e, out var s)) { t = s; break; }
            if (t == _text) return;
            _text = t;
            _all.Clear();
            if (t == null) return;
            foreach (var line in t.Split('\n'))
            {
                var p = line.Split('\t');
                if (p.Length < 3 || !int.TryParse(p[0], out int id) || !int.TryParse(p[1], out int par) || id <= 0) continue;
                if (Find(id) == null) _all.Add(new Folder { Id = id, Parent = par, Name = p[2] });
            }
            // a missing parent, or a loop from a hand-edited file, puts the folder at the top
            foreach (var x in _all) if (x.Parent != 0 && (Find(x.Parent) == null || Within(x.Parent, x.Id))) x.Parent = 0;
        }

        private static Folder Find(int id)
        {
            foreach (var x in _all) if (x.Id == id) return x;
            return null;
        }

        // id is anc or sits somewhere below it (everything is within the top level, 0).
        private static bool Within(int id, int anc)
        {
            for (int n = 0; n <= _all.Count; n++)
            {
                if (id == anc) return true;
                if (id == 0) return false;
                var f = Find(id);
                if (f == null) return false;
                id = f.Parent;
            }
            return false;
        }

        internal static string Text(scnEditor ed) { Scan(ed); return _text ?? ""; }
        internal static Folder Get(scnEditor ed, int id) { Scan(ed); return Find(id); }
        internal static bool IsWithin(scnEditor ed, int id, int anc) { Scan(ed); return Within(id, anc); }

        internal static List<Folder> Children(scnEditor ed, int parent)
        {
            Scan(ed);
            var l = _all.FindAll(x => x.Parent == parent);
            l.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
            return l;
        }

        // "Sky / Clouds", as the icon view's path field shows it
        internal static string PathOf(scnEditor ed, int id)
        {
            Scan(ed);
            var parts = new List<string>();
            for (int n = 0; id != 0 && n <= _all.Count; n++)
            {
                var f = Find(id);
                if (f == null) break;
                parts.Insert(0, f.Name);
                id = f.Parent;
            }
            return string.Join(" / ", parts);
        }

        // Every folder, parents before children, for a "Move to" list.
        internal static List<int> Tree(scnEditor ed)
        {
            var l = new List<int>();
            Walk(ed, 0, l);
            return l;
        }

        private static void Walk(scnEditor ed, int parent, List<int> into)
        {
            foreach (var f in Children(ed, parent)) { into.Add(f.Id); Walk(ed, f.Id, into); }
        }

        private static int TokId(string s)
        {
            if (s.Length <= Tok.Length || !s.StartsWith(Tok, StringComparison.Ordinal)) return -1;
            int id = 0;
            for (int i = Tok.Length; i < s.Length; i++)
            {
                if (s[i] < '0' || s[i] > '9' || id > 100000000) return -1;
                id = id * 10 + (s[i] - '0');
            }
            return id;
        }

        private static string TagOf(LevelEvent d)
        {
            try { return d["tag"] as string ?? ""; } catch { return ""; }
        }

        internal static int Of(scnEditor ed, LevelEvent d)
        {
            string tag = TagOf(d);
            if (tag.IndexOf(Tok, StringComparison.Ordinal) < 0) return 0;
            Scan(ed);
            foreach (var s in tag.Split(' '))
            {
                int id = TokId(s);
                if (id > 0 && Find(id) != null) return id;
            }
            return 0;
        }

        // The tag as the user wrote it: folder tokens dropped.
        internal static string Strip(string tag)
        {
            if (string.IsNullOrEmpty(tag) || tag.IndexOf(Tok, StringComparison.Ordinal) < 0) return tag ?? "";
            var keep = new List<string>();
            foreach (var s in tag.Split(' ')) if (s.Length > 0 && TokId(s) < 0) keep.Add(s);
            return string.Join(" ", keep);
        }

        internal static void Put(scnEditor ed, LevelEvent d, int id)
        {
            string t = Strip(TagOf(d));
            if (id != 0) t = t.Length == 0 ? Tok + id : t + " " + Tok + id;
            d["tag"] = t;
            // the scene object keeps its own copy of the tags (MoveDecorations targets)
            try { ed.UpdateDecorationObject(d); } catch { }
        }

        internal static string UniqueName(scnEditor ed, int parent, string name)
        {
            var sibs = Children(ed, parent);
            Func<string, bool> taken = s => sibs.Exists(x => string.Equals(x.Name, s, StringComparison.CurrentCultureIgnoreCase));
            if (!taken(name)) return name;
            for (int i = 2; ; i++) if (!taken(name + " " + i)) return name + " " + i;
        }

        private static string Clean(string name)
        {
            name = (name ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim();
            return name.Length == 0 ? Loc.T("untitled folder") : name;
        }

        internal static int Create(scnEditor ed, int parent, string name)
        {
            Scan(ed);
            int id = 1;
            foreach (var x in _all) id = Math.Max(id, x.Id + 1);
            _all.Add(new Folder { Id = id, Parent = parent, Name = Clean(name) });
            Save(ed);
            return id;
        }

        internal static void Rename(scnEditor ed, int id, string name)
        {
            var f = Get(ed, id);
            if (f == null) return;
            f.Name = Clean(name);
            Save(ed);
        }

        // Its contents go up one level: decorations are never deleted with a folder.
        internal static void Delete(scnEditor ed, int id)
        {
            var f = Get(ed, id);
            if (f == null) return;
            if (ed.decorations != null)
                foreach (var d in ed.decorations) if (d != null && Of(ed, d) == id) Put(ed, d, f.Parent);
            foreach (var x in _all) if (x.Parent == id) x.Parent = f.Parent;
            _all.Remove(f);
            Save(ed);
        }

        // False when it's already there, or the target is the folder itself or inside it.
        internal static bool Move(scnEditor ed, int id, int parent)
        {
            var f = Get(ed, id);
            if (f == null || f.Parent == parent || Within(parent, id)) return false;
            f.Parent = parent;
            Save(ed);
            return true;
        }

        private static void Save(scnEditor ed)
        {
            if (ed == null || ed.events == null) return;
            ed.events.RemoveAll(e => Ours(e, out _));
            string text = null;
            if (_all.Count > 0)
            {
                var sb = new StringBuilder(Prefix);
                foreach (var x in _all) sb.Append('\n').Append(x.Id).Append('\t').Append(x.Parent).Append('\t').Append(x.Name);
                text = sb.ToString();
                var c = new LevelEvent(0, LevelEventType.EditorComment);
                c["comment"] = text;
                ed.events.Add(c);
            }
            _text = text;
            _frame = -1;
            try { ed.ApplyEventsToFloors(); } catch { }
        }
    }
}
