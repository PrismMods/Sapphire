using System;
using System.Collections.Generic;
using ADOFAI;
using UnityEngine;

namespace Sapphire
{
    /* Named groups of events on any tiles. A group is a set of event folders (EventFolders) that share
       an id: one folder per run of members on each tile (GroupRuns), so the events keep their order, the
       level opens without Sapphire, and undo, the game's deletes and a copied tile carry the group along
       (a pasted tile's events are in it too). An event is in a group when any folder around it has the
       group's id, so groups nest and overlap. An event game code adds is in none. */
    internal static class EventGroups
    {
        internal sealed class Group
        {
            public string Id, Name;
            public readonly List<LevelEvent> Events = new List<LevelEvent>();
            public int First = int.MaxValue, Last = -1, Tiles;
            public bool On => Events.Count == 0 || Events.Exists(e => e.active);   // off: all of it is
            public Color Color => ColorOf(Id);
        }

        private static List<Group> _all = new List<Group>();
        private static object _list;
        private static int _count = -1, _nextScan;
        private static long _sig;

        // Goes up when a group's name, members, tiles or on/off state changed.
        internal static int Version { get; private set; }

        internal static void Dirty() => _nextScan = 0;

        internal static Color ColorOf(string id)
        {
            int h = 0;
            foreach (char c in id) h = h * 31 + c;
            return Color.HSVToRGB((h & 0x7fffffff) % 24 / 24f, 0.5f, 0.86f);
        }

        internal static Group Get(scnEditor ed, string id) => All(ed).Find(g => g.Id == id);

        // By first tile. Rescanned after Dirty, an event added or removed, an undo, or every 20 frames.
        internal static List<Group> All(scnEditor ed)
        {
            var evs = ed != null ? ed.events : null;
            if (evs == null) { _list = null; if (_all.Count > 0) { _all = new List<Group>(); Version++; } return _all; }
            if (ReferenceEquals(evs, _list) && evs.Count == _count && Time.frameCount < _nextScan) return _all;
            bool swapped = !ReferenceEquals(evs, _list);   // undo: same groups, other event objects
            _list = evs; _count = evs.Count; _nextScan = Time.frameCount + 20;
            _all = Scan(evs);
            long sig = 17;
            foreach (var g in _all)
            {
                sig = sig * 31 + g.Id.GetHashCode(); sig = sig * 31 + g.Name.GetHashCode();
                sig = sig * 31 + g.First; sig = sig * 31 + g.Last; sig = sig * 31 + g.Events.Count * 2 + (g.On ? 1 : 0);
            }
            if (sig != _sig || swapped) { _sig = sig; Version++; }
            return _all;
        }

        private static List<Group> Scan(IList<LevelEvent> evs)
        {
            var tiles = new Dictionary<int, List<LevelEvent>>();
            foreach (var e in evs)
            {
                if (e == null || e.eventType != LevelEventType.EditorComment || tiles.ContainsKey(e.floor)) continue;
                EventFolders.Kind(e, out _, out string group);
                if (group != null) tiles[e.floor] = new List<LevelEvent>();
            }
            var by = new Dictionary<string, Group>();
            var all = new List<Group>();
            if (tiles.Count == 0) return all;
            Fill(evs, tiles);
            foreach (var t in tiles)
            {
                var layout = EventFolders.Read(t.Value);
                foreach (var f in layout.Folders)
                {
                    if (f.Group == null) continue;
                    if (!by.TryGetValue(f.Group, out var g)) { by[f.Group] = g = new Group { Id = f.Group, Name = f.Name }; all.Add(g); }
                    if (g.First > t.Key) { g.First = t.Key; g.Name = f.Name; }
                    g.Last = Math.Max(g.Last, t.Key);
                }
                var seen = new HashSet<string>();
                foreach (var e in t.Value)
                {
                    if (EventFolders.IsMarker(e)) continue;
                    foreach (var id in IdsIn(layout, e)) { by[id].Events.Add(e); if (seen.Add(id)) by[id].Tiles++; }
                }
            }
            all.RemoveAll(g => g.Events.Count == 0);   // the game deleted its events; the markers do no harm
            all.Sort((a, b) => a.First != b.First ? a.First.CompareTo(b.First) : string.CompareOrdinal(a.Id, b.Id));
            return all;
        }

        private static void Fill(IEnumerable<LevelEvent> evs, Dictionary<int, List<LevelEvent>> tiles)
        {
            foreach (var e in evs) if (e != null && tiles.TryGetValue(e.floor, out var l)) l.Add(e);
        }

        private static List<string> IdsIn(EventFolders.Layout l, LevelEvent e)
        {
            var ids = new List<string>();
            for (var f = l.Get(l.Of(e)); f != null; f = l.Get(f.Parent))
                if (f.Group != null && !ids.Contains(f.Group)) ids.Add(f.Group);
            return ids;
        }

        // The groups an event is in.
        internal static List<string> IdsOf(scnEditor ed, LevelEvent e)
        {
            var ids = new List<string>();
            foreach (var g in All(ed)) if (g.Events.Contains(e)) ids.Add(g.Id);
            return ids;
        }

        // ── changes: each is one undo step ──

        internal static string NextName(scnEditor ed)
        {
            var all = All(ed);
            for (int i = all.Count + 1; ; i++)
            {
                string n = Loc.T("Group") + " " + i;
                if (!all.Exists(g => g.Name == n)) return n;
            }
        }

        internal static string Create(scnEditor ed, ICollection<LevelEvent> members)
        {
            string id = Guid.NewGuid().ToString("N").Substring(0, 8), name = NextName(ed);
            return Change(ed, () => Write(ed, id, name, members)) ? id : null;
        }

        internal static void Rename(scnEditor ed, string id, string name)
        {
            var g = Get(ed, id);
            if (g == null || EventFolders.Clean(name) == g.Name) return;
            Change(ed, () => EachPiece(ed, id, (f, evs) => EventFolders.Rename(f, name)));
        }

        internal static void SetOn(scnEditor ed, string id, bool on)
        {
            var g = Get(ed, id);
            if (g != null) Change(ed, () => { foreach (var e in g.Events) e.active = on; });
        }

        // Its events stay.
        internal static void Ungroup(scnEditor ed, string id) => Change(ed, () => Strip(ed, id));

        // With its events, and any folder inside it.
        internal static void Delete(scnEditor ed, string id)
        {
            var gone = new HashSet<LevelEvent>();
            EachPiece(ed, id, (f, evs) => gone.UnionWith(EventFolders.Span(evs, f)));
            if (gone.Count > 0) DeleteEvents(ed, gone);
        }

        // `name`: makes the group again when it is gone (its events were cut).
        internal static void Add(scnEditor ed, string id, IEnumerable<LevelEvent> evs, string name = null)
        {
            var g = Get(ed, id);
            if (g == null)
            {
                if (name != null) Change(ed, () => Write(ed, id, name, new List<LevelEvent>(evs)));
                return;
            }
            var members = new HashSet<LevelEvent>(g.Events);
            members.UnionWith(evs);
            if (members.Count != g.Events.Count) Change(ed, () => Write(ed, id, g.Name, members));
        }

        internal static void Drop(scnEditor ed, string id, IEnumerable<LevelEvent> evs)
        {
            var g = Get(ed, id);
            if (g == null) return;
            var members = new HashSet<LevelEvent>(g.Events);
            members.ExceptWith(evs);
            if (members.Count != g.Events.Count) Change(ed, () => Write(ed, id, g.Name, members));
        }

        // Deletes events, and the group pieces that leaves empty.
        internal static void DeleteEvents(scnEditor ed, ICollection<LevelEvent> evs)
        {
            var gone = new HashSet<LevelEvent>(evs);
            Change(ed, () =>
            {
                ed.events.RemoveAll(gone.Contains);
                DropEmpty(ed);
            }, true);
        }

        // The group pieces left without events. The caller owns the undo step.
        internal static void DropEmpty(scnEditor ed)
        {
            var empty = new HashSet<LevelEvent>();
            foreach (var t in Tiles(ed, null))
                foreach (var f in EventFolders.Read(t.Value).Folders)
                    if (f.Group != null && f.Count == 0) { empty.Add(f.Open); if (f.Close != null) empty.Add(f.Close); }
            if (empty.Count > 0) ed.events.RemoveAll(empty.Contains);
        }

        private static bool Change(scnEditor ed, Action act, bool path = false)
        {
            try
            {
                using (new SaveStateScope(ed)) act();
                if (path) ed.RemakePath(true, true); else ed.ApplyEventsToFloors();
                return true;
            }
            catch (Exception ex) { SapphireLog.Log("Event groups: change failed: " + ex); return false; }
            finally { Dirty(); EditorEventPanel.Refresh(); EditorEvents.RefreshLanes(); }
        }

        // The tiles that hold a piece of the group (null: of any), with their events in level order.
        private static Dictionary<int, List<LevelEvent>> Tiles(scnEditor ed, string id)
        {
            var tiles = new Dictionary<int, List<LevelEvent>>();
            foreach (var e in ed.events)
            {
                EventFolders.Kind(e, out _, out string group);
                if (group != null && (id == null || group == id)) tiles[e.floor] = new List<LevelEvent>();
            }
            Fill(ed.events, tiles);
            return tiles;
        }

        private static void EachPiece(scnEditor ed, string id, Action<EventFolders.Folder, List<LevelEvent>> act)
        {
            foreach (var t in Tiles(ed, id))
                foreach (var f in EventFolders.Read(t.Value).Folders) if (f.Group == id) act(f, t.Value);
        }

        private static void Strip(scnEditor ed, string id)
        {
            var gone = new HashSet<LevelEvent>();
            EachPiece(ed, id, (f, evs) => { gone.Add(f.Open); if (f.Close != null) gone.Add(f.Close); });
            if (gone.Count > 0) ed.events.RemoveAll(gone.Contains);
        }

        // Makes the group hold exactly `members`; its markers are laid afresh. The caller owns the undo step.
        internal static void Write(scnEditor ed, string id, string name, ICollection<LevelEvent> members)
        {
            Strip(ed, id);
            var chosen = new HashSet<LevelEvent>(members);
            var tiles = new Dictionary<int, List<LevelEvent>>();
            foreach (var e in chosen) tiles[e.floor] = new List<LevelEvent>();
            Fill(ed.events, tiles);
            var before = new Dictionary<LevelEvent, LevelEvent>();
            var after = new Dictionary<LevelEvent, LevelEvent>();
            foreach (var t in tiles)
            {
                var evs = t.Value;
                foreach (var run in GroupRuns.Find(evs.ConvertAll(e => EventFolders.Kind(e, out _, out _)), i => chosen.Contains(evs[i])))
                {
                    before[evs[run.Key]] = EventFolders.StartMarker(t.Key, name, id);
                    after[evs[run.Value]] = EventFolders.EndMarker(t.Key);
                }
            }
            var all = new List<LevelEvent>(ed.events.Count + before.Count * 2);
            foreach (var e in ed.events)
            {
                if (e != null && before.TryGetValue(e, out var open)) all.Add(open);
                all.Add(e);
                if (e != null && after.TryGetValue(e, out var close)) all.Add(close);
            }
            ed.events.Clear();
            ed.events.AddRange(all);
        }
    }
}
