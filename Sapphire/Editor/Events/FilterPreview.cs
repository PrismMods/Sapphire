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
       filter timeline later. */
    internal static class FilterPreview
    {
        internal static bool On { get; private set; }
        private static int _sig = int.MinValue, _cd;
        private static MethodInfo _tweens;   // ffxPlusBase.eventTweens is protected

        internal static void Set(bool on)
        {
            if (on == On) return;
            On = on;
            _sig = int.MinValue; _cd = 0;
            scnEditor ed = null;
            try { ed = scnEditor.instance; } catch { }
            if (!on && ed != null && !ed.playMode) Clear();   // play resets filters itself
        }

        // Ticked by the host while it is open. Re-applies when the tile or the built effects change.
        internal static void Tick(scnEditor ed)
        {
            if (!On) return;
            if (ed == null || ed.playMode) { On = false; return; }
            if (--_cd > 0) return;
            _cd = 10;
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
            foreach (var e in fx.OrderBy(x => x.startTime))   // stable: same-moment events keep tile order
            {
                try { e.StartEffect(null); Finish(e); }
                catch (Exception ex) { SapphireLog.Log("FilterPreview: " + e.GetType().Name + " on #" + e.floorID + ": " + ex.Message); }
            }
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
