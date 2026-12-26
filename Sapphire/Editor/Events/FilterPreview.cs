using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DG.Tweening;
using UnityEngine;

namespace Sapphire
{
    /* Shows, in the editor, the filters play mode would have on at the selected tile: every filter
       event that starts by that tile's hit, in start order, each snapped to the end of its tween.
       The game's own DisableFilters undoes it. Hosted by the filter manager.

       The effects are built the game's way (Decode, StartEffect) on a host object of Sapphire's
       own, never a floor. The floors' own (floor.plusEffects) are no use here: 3.4.0's
       ApplyEventsToFloors returns before building them while the editor is paused, which it is
       whenever it isn't playing.

       Hovering a filter in the manager shows that filter alone, from a scratch event, so nothing
       level-side ever sees it. The effects are kept, one per filter, and die with the scene:
       destroying one runs the game's OnDestroy, which strips static state that real effects of
       the same filter share. */
    internal static class FilterPreview
    {
        internal static bool On { get; private set; }
        private static int _cd;
        private static long _sig = long.MinValue;
        private static MethodInfo _tweens;   // ffxPlusBase.eventTweens is protected
        private static GameObject _host;
        // ponytail: one component per filter shown this scene, bounded by the 207 filters.
        private static readonly Dictionary<string, ffxPlusBase> _fx = new Dictionary<string, ffxPlusBase>();
        private static string _hover;
        // A filter is on screen for the preview or a hover.
        internal static bool Showing => On || _hover != null;

        internal static void Set(bool on)
        {
            if (on == On || on && !GameCompat.EffectsReady) return;
            On = on;
            _sig = long.MinValue; _cd = 0; _hover = null;
            SapphireLog.Log("FilterPreview: " + (on ? "on" : "off"));
            scnEditor ed = null;
            try { ed = scnEditor.instance; } catch { }
            if (!on && ed != null && !ed.playMode) Clear();   // play resets filters itself
        }

        // Ticked by the host while it is open. Re-applies when the tile, the events or the built effects change.
        internal static void Tick(scnEditor ed)
        {
            if (On) Apply(ed);   // apart: Apply names members that older 2.x builds lack
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void Apply(scnEditor ed)
        {
            if (ed == null || ed.playMode) { On = false; _hover = null; return; }
            if (_hover != null || --_cd > 0) return;
            _cd = 10;
            var floors = ADOBase.lm != null ? ADOBase.lm.listFloors : null;
            if (floors == null || floors.Count == 0) return;
            int sel = 0;
            try { if (ed.selectedFloors != null && ed.selectedFloors.Count > 0) sel = ed.selectedFloors[0].seqID; } catch { }
            sel = Math.Max(0, Math.Min(sel, floors.Count - 1));
            long sig = DataSig(ed) * 31 + sel;
            if (sig == _sig) return;
            _sig = sig;
            double until = floors[sel].entryTime + 1e-6;
            float bpm = ed.levelData.bpm;
            // ponytail: a tagged event replayed by RepeatEvents counts once, at its own time.
            var due = new List<KeyValuePair<double, ADOFAI.LevelEvent>>();
            foreach (var e in ed.events)
            {
                if (!IsFilter(e) || !e.active || e.floor < 0 || e.floor >= floors.Count) continue;
                var f = floors[e.floor];
                float offset = 0f;
                try { offset = Convert.ToSingle(e["angleOffset"]); } catch { }
                // ffxPlusBase.SetStartTime, before the level's pitch, like entryTime
                double at = f.entryTime + offset / 180.0 * 60.0 / (bpm * Math.Max(0.0001f, f.speed));
                if (at <= until) due.Add(new KeyValuePair<double, ADOFAI.LevelEvent>(at, e));
            }
            Clear();
            int ok = 0;
            foreach (var d in due.OrderBy(x => x.Key))   // stable: same-moment events keep their order
                try { Show(d.Value["filter"].ToString(), d.Value, floors); ok++; }
                catch (Exception ex) { SapphireLog.Log("FilterPreview: " + d.Value.eventType + " on #" + d.Value.floor + ": " + ex.Message); }
            SapphireLog.Debug("FilterPreview: #" + sel + ", " + ok + "/" + due.Count + " filter events applied");
        }

        private static bool IsFilter(ADOFAI.LevelEvent e)
            => e != null && (e.eventType == ADOFAI.LevelEventType.SetFilterAdvanced || e.eventType == ADOFAI.LevelEventType.SetFilter);

        /* `evt` is a scratch event (never in the level) carrying the filter to show; `key` names it
           for Unhover. Works with the preview switch off too: leaving clears the screen again. */
        internal static void Hover(string key, ADOFAI.LevelEvent evt)
        {
            if (GameCompat.EffectsReady) HoverOn(key, evt);
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void HoverOn(string key, ADOFAI.LevelEvent evt)
        {
            if (evt == null || scnEditor.instance == null || scnEditor.instance.playMode) return;
            var floors = ADOBase.lm != null ? ADOBase.lm.listFloors : null;
            if (floors == null || floors.Count == 0) return;
            try
            {
                Clear();
                Show(key, evt, floors);
                _hover = key;
            }
            catch (Exception ex) { SapphireLog.Log("FilterPreview: hover " + key + ": " + ex.Message); }
        }

        private static void Show(string filter, ADOFAI.LevelEvent evt, List<scrFloor> floors)
        {
            if (_host == null) { _host = new GameObject("SapphireFilterPreview"); _fx.Clear(); }
            bool legacy = evt.eventType == ADOFAI.LevelEventType.SetFilter;
            string k = (legacy ? "L:" : "A:") + filter;
            if (!_fx.TryGetValue(k, out var fx) || fx == null)
                _fx[k] = fx = legacy ? (ffxPlusBase)_host.AddComponent<ffxSetFilterPlus>()
                                     : _host.AddComponent<ffxSetFilterAdvancedPlus>();
            fx.floorID = Math.Max(0, Math.Min(evt.floor, floors.Count - 1));
            fx.floors = floors;
            fx.crotchet = 1f;   // any length: the tween is snapped to its end
            fx.Decode(evt);
            GameCompat.StartEffect(fx);
            Finish(fx);
        }

        // Back to the selected tile's filters (the next Tick reapplies them), or with the preview
        // off to none; null = whatever is hovered.
        internal static void Unhover(string key = null)
        {
            if (_hover == null || (key != null && key != _hover)) return;
            _hover = null;
            _sig = long.MinValue; _cd = 0;
            if (!On) Clear();
        }

        // Every filter event's settings, by value (reference-typed values by their text).
        private static long DataSig(scnEditor ed)
        {
            long s = 17;
            foreach (var ev in ed.events)
            {
                if (!IsFilter(ev)) continue;
                s = s * 31 + ev.floor * 2 + (ev.active ? 1 : 0);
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
