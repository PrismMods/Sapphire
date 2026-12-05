using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DG.Tweening;

namespace Sapphire
{
    /* Shows, in the editor, the filters play mode would have on at the selected tile. The game
       already builds each filter event's effect on its floor (floor.plusEffects); this runs every
       one that starts by that tile's hit, in start order, and snaps its tween to the end. The
       game's own DisableFilters undoes it. Hosted by the filter manager for now; meant for the
       filter timeline later.

       The floors' effects are decoded only when something calls ApplyEventsToFloors, and the
       game's inspector skips it for filter settings (they don't affect floors): an edit left the
       decoded effect on its old filter, so the preview kept showing the old look. A change in any
       filter event's data therefore re-decodes first. */
    internal static class FilterPreview
    {
        internal static bool On { get; private set; }
        private static int _sig = int.MinValue, _cd;
        private static long _dataSig = long.MinValue;
        private static MethodInfo _tweens;   // ffxPlusBase.eventTweens is protected

        internal static void Set(bool on)
        {
            if (on == On) return;
            On = on;
            _sig = int.MinValue; _dataSig = long.MinValue; _cd = 0;
            SapphireLog.Log("FilterPreview: " + (on ? "on" : "off"));
            scnEditor ed = null;
            try { ed = scnEditor.instance; } catch { }
            if (!on && ed != null && !ed.playMode) Clear();   // play resets filters itself
        }

        // Ticked by the host while it is open. Re-applies when the tile, the events or the built effects change.
        internal static void Tick(scnEditor ed)
        {
            if (!On) return;
            if (ed == null || ed.playMode) { On = false; return; }
            if (--_cd > 0) return;
            _cd = 10;
            long data = DataSig(ed);
            if (data != _dataSig)
            {
                SapphireLog.Debug("FilterPreview: filter events changed, re-decoding the floors");
                try { ed.ApplyEventsToFloors(); }
                catch (Exception ex) { SapphireLog.Log("FilterPreview: re-decode failed: " + ex.Message); }
                _dataSig = DataSig(ed);   // after: the decode may normalise values
            }
            var floors = ADOBase.lm != null ? ADOBase.lm.listFloors : null;
            if (floors == null || floors.Count == 0) return;
            int sel = 0;
            try { if (ed.selectedFloors != null && ed.selectedFloors.Count > 0) sel = ed.selectedFloors[0].seqID; } catch { }
            sel = Math.Max(0, Math.Min(sel, floors.Count - 1));
            double until = floors[sel].entryTime + 1e-6;
            var fx = new List<ffxPlusBase>();
            int sig = sel;
            foreach (var f in floors)
            {
                if (f == null || f.plusEffects == null) continue;
                foreach (var e in f.plusEffects)
                {
                    if (!(e is ffxSetFilterPlus) && !(e is ffxSetFilterAdvancedPlus)) continue;
                    if (e.startTime > until) continue;
                    fx.Add(e);
                    sig = sig * 31 + e.GetInstanceID();
                }
            }
            if (sig == _sig) return;
            _sig = sig;
            Clear();
            int ok = 0;
            foreach (var e in fx.OrderBy(x => x.startTime))   // stable: same-moment events keep tile order
            {
                try { e.StartEffect(null); Finish(e); ok++; }
                catch (Exception ex) { SapphireLog.Log("FilterPreview: " + e.GetType().Name + " on #" + e.floorID + ": " + ex.Message); }
            }
            SapphireLog.Debug("FilterPreview: #" + sel + ", " + ok + "/" + fx.Count + " filter effects applied");
        }

        // Every filter event's settings, by value (reference-typed values by their text).
        private static long DataSig(scnEditor ed)
        {
            long s = 17;
            foreach (var ev in ed.events)
            {
                if (ev == null || (ev.eventType != ADOFAI.LevelEventType.SetFilterAdvanced
                                   && ev.eventType != ADOFAI.LevelEventType.SetFilter)) continue;
                s = s * 31 + ev.floor;
                var d = EditorEvents.EventData(ev);
                if (d == null) continue;
                foreach (var kv in d)
                {
                    var v = kv.Value;
                    int h = v == null ? 0 : v is string || v is ValueType ? v.GetHashCode() : (v.ToString() ?? "").GetHashCode();
                    s = s * 31 + kv.Key.GetHashCode() * 7 + h;
                }
            }
            return s;
        }

        private static void Clear()
        {
            try { if (scnGame.instance != null) scnGame.instance.DisableFilters(); } catch { }
        }

        private static void Finish(ffxPlusBase e)
        {
            if (_tweens == null)
                _tweens = typeof(ffxPlusBase).GetProperty("eventTweens", BindingFlags.NonPublic | BindingFlags.Instance)?.GetGetMethod(true);
            if (_tweens == null || !(_tweens.Invoke(e, null) is IEnumerable list)) return;
            foreach (var o in list)
                if (o is Tween t && t.active) t.Complete();
        }
    }
}
