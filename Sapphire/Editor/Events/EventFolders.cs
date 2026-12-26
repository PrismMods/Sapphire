using System;
using System.Collections.Generic;
using ADOFAI;

namespace Sapphire
{
    /* The event panel's own folders. A folder is a run of one tile's events between two editor
       comments, "sapphire-folder v1" + a line with its name and "sapphire-folder-end v1", in the
       level's event order; folders nest. Membership is position, so it survives the game's own
       deletes, a copy-paste of the tile (the markers come along) and undo, and moving events in
       and out of a folder is reordering them. An event the game adds lands at the end, outside.
       An unmatched start runs to the tile's end; an unmatched end is ignored. A folder's id is
       its start's place among the tile's starts. A start with an id on a third line is one piece of a
       group (EventGroups), which spans tiles. Callers own the SaveStateScope. */
    internal static class EventFolders
    {
        private const string StartText = "sapphire-folder v1", EndText = "sapphire-folder-end v1";

        internal sealed class Folder
        {
            public int Id, Parent, Count;   // Count: the events in it, nested ones too
            public string Name, Group;      // Group: the group's id; null for a plain folder
            public LevelEvent Open, Close;  // Close null: runs to the tile's end
        }

        internal sealed class Layout
        {
            public readonly List<Folder> Folders = new List<Folder>();
            public readonly Dictionary<LevelEvent, int> In = new Dictionary<LevelEvent, int>();
            public int Of(LevelEvent e) { int f; return e != null && In.TryGetValue(e, out f) ? f : -1; }
            public Folder Get(int id) => id >= 0 && id < Folders.Count ? Folders[id] : null;
        }

        // 1: a folder's start (name out), 2: its end, 0: an ordinary event.
        internal static int Kind(LevelEvent e, out string name, out string group)
        {
            name = group = null;
            if (e == null || e.eventType != LevelEventType.EditorComment) return 0;
            string t = null;
            try { t = e["comment"] as string; } catch { }
            if (t == null) return 0;
            if (t == EndText) return 2;
            if (!t.StartsWith(StartText, StringComparison.Ordinal)) return 0;
            name = t.Length > StartText.Length + 1 ? t.Substring(StartText.Length + 1) : "";
            int nl = name.IndexOf('\n');
            if (nl >= 0) { group = name.Substring(nl + 1).Trim(); name = name.Substring(0, nl); if (group.Length == 0) group = null; }
            return 1;
        }

        internal static bool IsMarker(LevelEvent e) => Kind(e, out _, out _) != 0;

        // evs: one tile's events in level order.
        internal static Layout Read(List<LevelEvent> evs)
        {
            var l = new Layout();
            var open = new List<int>();
            foreach (var e in evs)
            {
                string name, group;
                int k = Kind(e, out name, out group);
                int cur = open.Count > 0 ? open[open.Count - 1] : -1;
                if (k == 1)
                {
                    var f = new Folder { Id = l.Folders.Count, Parent = cur, Name = name, Group = group, Open = e };
                    l.Folders.Add(f);
                    l.In[e] = cur;
                    open.Add(f.Id);
                }
                else if (k == 2)
                {
                    l.In[e] = open.Count > 1 ? open[open.Count - 2] : -1;
                    if (open.Count > 0) { l.Folders[cur].Close = e; open.RemoveAt(open.Count - 1); }
                }
                else
                {
                    l.In[e] = cur;
                    foreach (var id in open) l.Folders[id].Count++;
                }
            }
            return l;
        }

        // A folder with all it holds, its markers included, in level order: what moves when it's dragged.
        internal static List<LevelEvent> Span(List<LevelEvent> evs, Folder f)
        {
            var r = new List<LevelEvent>();
            int a = evs.IndexOf(f.Open);
            if (a < 0) return r;
            int b = f.Close != null ? evs.IndexOf(f.Close) : evs.Count - 1;
            for (int i = a; i <= b && i < evs.Count; i++) r.Add(evs[i]);
            return r;
        }

        private static LevelEvent Marker(int floor, string text)
        {
            var c = new LevelEvent(floor, LevelEventType.EditorComment);
            c["comment"] = text;
            c.active = false;   // the game tints a tile purple, and gives it the comment icon, for a comment that is on
            return c;
        }

        internal static LevelEvent StartMarker(int floor, string name, string group) => Marker(floor, Text(name, group));
        internal static LevelEvent EndMarker(int floor) => Marker(floor, EndText);
        private static string Text(string name, string group) => StartText + "\n" + Clean(name) + (group != null ? "\n" + group : "");

        internal static void Rename(Folder f, string name) { f.Open["comment"] = Text(name, f.Group); f.Name = Clean(name); }

        internal static string Clean(string name)
        {
            name = (name ?? "").Replace('\n', ' ').Replace('\r', ' ').Trim();
            return name.Length > 0 ? name : Loc.T("New folder");
        }

        internal static string UniqueName(Layout l, int parent, string name)
        {
            name = Clean(name);
            string n = name;
            for (int i = 2; l.Folders.Exists(f => f.Parent == parent && f.Name == n); i++) n = name + " " + i;
            return n;
        }

        /* A new folder holding `members` (one level's events, in level order) where the first of
           them was; with none, an empty one just before `before` or just after `after`. */
        internal static void Create(scnEditor ed, int floor, string name, List<LevelEvent> members, LevelEvent before, LevelEvent after)
        {
            var list = ed.events;
            LevelEvent open = StartMarker(floor, name, null), close = EndMarker(floor);
            if (members.Count > 0)
            {
                list.Insert(list.IndexOf(members[0]), open);
                Move(ed, members, null, open);
                list.Insert(list.IndexOf(members[members.Count - 1]) + 1, close);
            }
            else
            {
                int at = before != null ? list.IndexOf(before) : after != null ? list.IndexOf(after) + 1 : list.Count;
                if (at < 0) at = list.Count;
                list.InsertRange(at, new[] { open, close });
            }
        }

        // The folder goes, what it holds stays where it is (one level up).
        internal static void Remove(scnEditor ed, Folder f)
        {
            ed.events.Remove(f.Open);
            if (f.Close != null) ed.events.Remove(f.Close);
        }

        /* Moves `moving` (keeping their order) to just before `before`, or just after `after` when
           before is null, or to the end. Nothing happens when the place is inside what moves. */
        internal static bool Move(scnEditor ed, List<LevelEvent> moving, LevelEvent before, LevelEvent after)
        {
            var list = ed.events;
            var set = new HashSet<LevelEvent>(moving);
            if ((before != null && set.Contains(before)) || (after != null && set.Contains(after))) return false;
            var ordered = list.FindAll(set.Contains);
            if (ordered.Count == 0) return false;
            list.RemoveAll(set.Contains);
            int at = before != null ? list.IndexOf(before) : after != null ? list.IndexOf(after) + 1 : list.Count;
            if (at < 0) at = list.Count;
            list.InsertRange(at, ordered);
            return true;
        }
    }
}
