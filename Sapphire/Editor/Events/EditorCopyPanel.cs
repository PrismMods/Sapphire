using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Sapphire.UI;

namespace Sapphire
{
    /* Multi-select overlay (top-right), shown while >1 tiles are selected and no editor tool owns
       the click. Two sections:
       • MIRROR — the game's flip with the selection's position offsets turned too, even when the
         "Flip moves tile-position events too" setting is off (Patches.SelectionTurn does the turn).
         "Preserve beats" adds a twirl on the section's first tile so the mirror doesn't desync
         the ball's spin (first cut — parity rule TBD).
       • COPY — a tree of the event/decoration TYPES present in the selection, grouped by
         LevelEventCategory (Gameplay/Track/Decorations/VFX/…). Copy = MultiCopyFloors then filter
         the clipboard FloorData's levelEventData + attachedDecorations to the checked types (fresh
         lists, live chart untouched — see game-il-facts). */
    internal static class EditorCopyPanel
    {
        private static GameObject _canvasGo, _panelGo;

        // mirror options
        private static bool _preserveBeats;

        // copy: unified event+decoration type filter
        private static bool _eventsMaster = true;
        private static readonly HashSet<int> _on = new HashSet<int>();    // included types
        private static readonly HashSet<int> _seen = new HashSet<int>();  // types already defaulted
        private static readonly List<int> _types = new List<int>();       // present, sorted
        private static Dictionary<int, int> _typeCat;                     // type -> category id

        private static Action _paint;

        private static long _selSig = long.MinValue;
        private const long LayoutSigDirty = long.MinValue;
        private static long _layoutSig = LayoutSigDirty;
        private static bool _inspMode;         // inspector tool active: panel = its PASTE FILTER
        private static int _inspVerSeen = -1;
        /* One-shot mode: the tile menu's "Copy/Cut (select events)" opens this panel for a
           selection of ANY size — one tile included — so the type filter is reachable without
           having to multi-select first. It closes itself once the action runs. */
        private static bool _oneShot, _oneShotCut;

        internal static void OpenForSelection(bool cut)
        {
            _oneShot = true; _oneShotCut = cut;
            _selSig = long.MinValue;          // re-gather the types for this selection
            _layoutSig = LayoutSigDirty;
        }

        // The inspector tool pastes only checked types (master off = paste nothing).
        internal static bool TypeChecked(int t) => _eventsMaster && _on.Contains(t);

        internal static void Tick()
        {
            scnEditor ed = null;
            try { ed = scnEditor.instance; } catch { }
            var s = MainClass.Settings;
            int sel = 0;
            try { sel = ed != null && ed.selectedFloors != null ? ed.selectedFloors.Count : 0; } catch { }
            bool inspector = EditorToolbar.InspectorActive;
            bool baseOk = ed != null && !ed.playMode
                        && s != null && MainClass.EditorSuiteOn && s.EditorTileActions;
            if (_oneShot && (sel == 0 || inspector)) _oneShot = false;   // selection gone: nothing to copy
            bool want = baseOk && (_oneShot || (sel > 1 && !EditorToolbar.AnyToolActive)
                        || (inspector && EditorToolbar.InspectorVersion > 0));
            if (!want) { UI.UiAnim.Close(_panelGo, false); _inspMode = inspector; return; }

            if (inspector != _inspMode) { _inspMode = inspector; _layoutSig = LayoutSigDirty; }
            if (_inspMode)
            {
                if (_inspVerSeen != EditorToolbar.InspectorVersion)
                {
                    _inspVerSeen = EditorToolbar.InspectorVersion;
                    _types.Clear(); _types.AddRange(EditorToolbar.InspectorTypes());
                    foreach (var t in _types) if (_seen.Add(t)) _on.Add(t);
                    _layoutSig = LayoutSigDirty;
                }
            }
            else
            {
                long selSig = SelectionSig(ed);
                if (selSig != _selSig) { _selSig = selSig; GatherTypes(ed); }
            }

            long layoutSig = LayoutSig();
            if (_canvasGo == null || _panelGo == null || layoutSig != _layoutSig)
            {
                _layoutSig = layoutSig;
                bool shown = _panelGo != null && _panelGo.activeSelf;
                Build(ed);
                if (!shown) _panelGo.SetActive(false);   // a first show fades in; a rebuild while shown doesn't
            }
            UI.UiAnim.Open(_panelGo, UI.UiAnim.Kind.SlideLeft);   // sits at the right edge
            var pr = (RectTransform)_panelGo.transform;
            var spot = Spot();
            if ((pr.anchoredPosition - spot).sqrMagnitude > 1f) pr.anchoredPosition = spot;   // a dock opened or resized
            SyncTints();
        }

        // Top-right below the master switch, left of whatever is docked on the right.
        private static Vector2 Spot() => new Vector2(-12f - UI.PanelKit.SideInset(2), -58f);

        internal static void Dispose()
        {
            if (_canvasGo != null) UnityEngine.Object.Destroy(_canvasGo);
            _canvasGo = null; _panelGo = null; _paint = null;
        }

        // ── data ────────────────────────────────────────────────────────────
        private static long SelectionSig(scnEditor ed)
        {
            long h = 17;
            try { foreach (var f in ed.selectedFloors) if (f != null) h = h * 31 + f.seqID; } catch { }
            return h;
        }

        private static void GatherTypes(scnEditor ed)
        {
            var sel = new HashSet<int>();
            try { foreach (var f in ed.selectedFloors) if (f != null) sel.Add(f.seqID); } catch { }
            var set = new SortedSet<int>();
            try { foreach (var e in ed.events) if (e != null && sel.Contains(e.floor)) set.Add((int)e.eventType); } catch { }
            try { foreach (var d in ed.selectedDecorations) if (d != null) set.Add((int)d.eventType); } catch { }
            _types.Clear(); _types.AddRange(set);
            foreach (var t in _types) if (_seen.Add(t)) _on.Add(t); // new types default included
        }

        // Integer signature (was a per-frame StringBuilder+ToString while multi-select is active).
        private static long LayoutSig()
        {
            long h = 17;
            h = h * 31 + (_inspMode ? 1 : 0);
            h = h * 31 + (_oneShot ? (_oneShotCut ? 3 : 2) : 0);
            h = h * 31 + (_eventsMaster ? 1 : 0);
            if (_eventsMaster) foreach (var t in _types) h = h * 31 + (t + 1);
            return h;
        }

        private static void EnsureTypeCat(scnEditor ed)
        {
            if (_typeCat != null && _typeCat.Count > 0) return;
            _typeCat = new Dictionary<int, int>();
            try
            {
                foreach (var kv in ed.eventButtons)
                {
                    int cat = (int)kv.Key;
                    if (cat == 7) continue; // Favorites — skip (a user-curated duplicate view)
                    foreach (var leb in kv.Value)
                        if (leb != null && !_typeCat.ContainsKey((int)leb.type)) _typeCat[(int)leb.type] = cat;
                }
            }
            catch { }
        }

        private static int CatOf(int type) => _typeCat != null && _typeCat.TryGetValue(type, out var c) ? c : 99;

        private static string CatName(int cat)
        {
            switch (cat)
            {
                case 0: return Loc.T("Gameplay");
                case 1: return Loc.T("Track");
                case 2: return Loc.T("Decorations");
                case 3: return Loc.T("VFX");
                case 4: return Loc.T("Modifiers");
                case 5: return Loc.T("Conveniences");
                case 6: return Loc.T("DLC");
                default: return Loc.T("Other");
            }
        }

        private static string Name(int type)
        {
            try { return ((ADOFAI.LevelEventType)type).ToString(); } catch { return type.ToString(); }
        }

        // grouped present types, ordered by category id, types sorted within
        private static List<KeyValuePair<int, List<int>>> Grouped()
        {
            var byCat = new SortedDictionary<int, List<int>>();
            foreach (var t in _types)
            {
                int c = CatOf(t);
                if (!byCat.TryGetValue(c, out var list)) { list = new List<int>(); byCat[c] = list; }
                list.Add(t);
            }
            var outp = new List<KeyValuePair<int, List<int>>>();
            foreach (var kv in byCat) outp.Add(kv);
            return outp;
        }

        // ── actions ─────────────────────────────────────────────────────────
        private static void DoCopy()
        {
            scnEditor ed = null;
            try { ed = scnEditor.instance; } catch { }
            if (ed == null) return;
            try
            {
                ed.MultiCopyFloors(false);
                var clip = ed.clipboard;
                if (clip == null) return;
                foreach (var o in clip)
                {
                    if (o == null) continue;
                    var t = o.GetType();
                    if (t.Name != "FloorData") continue;
                    var evList = t.GetField("levelEventData")?.GetValue(o) as List<ADOFAI.LevelEvent>;
                    var decList = t.GetField("attachedDecorations")?.GetValue(o) as List<ADOFAI.LevelEvent>;
                    if (!_eventsMaster)
                    {
                        evList?.Clear(); decList?.Clear();
                    }
                    else
                    {
                        evList?.RemoveAll(e => e == null || !_on.Contains((int)e.eventType));
                        decList?.RemoveAll(d => d == null || !_on.Contains((int)d.eventType));
                    }
                }
            }
            catch (Exception ex) { SapphireLog.Log("CopyPanel: copy failed: " + ex.Message); }
        }

        /* Cut = the filtered copy, then remove exactly what was copied. The game's MultiCutFloors
           deletes the TILES, which is not what "cut these events" means — the tiles stay, their
           checked-type events go. One SaveStateScope, so it is one undo. */
        private static void DoCut()
        {
            DoCopy();
            DoDelete();
        }

        // The checked-type events on the selected tiles (decorations are not tile events).
        private static List<ADOFAI.LevelEvent> Checked(scnEditor ed)
        {
            var doomed = new List<ADOFAI.LevelEvent>();
            if (ed == null || !_eventsMaster) return doomed;
            var sel = new HashSet<int>();
            try { foreach (var f in ed.selectedFloors) if (f != null) sel.Add(f.seqID); } catch { }
            if (sel.Count == 0) return doomed;
            try
            {
                foreach (var e in ed.events)
                    if (e != null && sel.Contains(e.floor) && _on.Contains((int)e.eventType)) doomed.Add(e);
            }
            catch { }
            return doomed;
        }

        private static void DoDelete()
        {
            scnEditor ed = null;
            try { ed = scnEditor.instance; } catch { }
            var doomed = Checked(ed);
            if (doomed.Count == 0) return;
            try
            {
                using (new SaveStateScope(ed))
                {
                    var set = new HashSet<ADOFAI.LevelEvent>(doomed);
                    ed.events.RemoveAll(e => set.Contains(e));
                    ed.RemakePath(true, true);
                }
            }
            catch (Exception ex) { SapphireLog.Log("CopyPanel: delete failed: " + ex.Message); }
        }

        private static void AskDelete()
        {
            scnEditor ed = null;
            try { ed = scnEditor.instance; } catch { }
            int n = Checked(ed).Count;
            if (n == 0) return;
            ConfirmBox.Ask(Loc.T("Delete the checked events on the selected tiles?") + "\n" + n,
                Loc.T("Delete"), DoDelete);
        }

        private static void MirrorSelection(bool horizontal)
        {
            scnEditor ed = null;
            try { ed = scnEditor.instance; } catch { }
            if (ed == null) return;
            var sel = new HashSet<int>();
            try { foreach (var f in ed.selectedFloors) if (f != null) sel.Add(f.seqID); } catch { }
            try
            {
                using (new SaveStateScope(ed))
                {
                    Patches.SelectionTurn.Force = true;
                    try { ed.FlipSelection(horizontal); }
                    finally { Patches.SelectionTurn.Force = false; }
                    if (_preserveBeats) PreserveBeats(ed, sel);
                    try { ed.RemakePath(true, true); } catch { }
                }
            }
            catch (Exception ex) { SapphireLog.Log("CopyPanel: mirror failed: " + ex.Message); }
        }

        // FIRST CUT: mirroring flips the ball's spin handedness through the section; a twirl on the
        // section's first tile reconciles it so the rhythm carries through. (The exact "first tile of
        // the first pseudo" parity condition still needs the user's reference — for now unconditional.)
        private static void PreserveBeats(scnEditor ed, HashSet<int> sel)
        {
            int first = int.MaxValue;
            foreach (var seq in sel) if (seq < first) first = seq;
            if (first <= 0 || first == int.MaxValue) return;
            try { ed.events.Add(new ADOFAI.LevelEvent(first, ADOFAI.LevelEventType.Twirl)); } catch { }
        }

        // ── UI ──────────────────────────────────────────────────────────────
        private const float PanelW = 236f;

        private static void Build(scnEditor ed)
        {
            EnsureCanvas();
            EnsureTypeCat(ed);
            if (_panelGo != null) UnityEngine.Object.Destroy(_panelGo);
            _panelGo = new GameObject("Panel", typeof(RectTransform));
            _panelGo.transform.SetParent(_canvasGo.transform, false);
            var r = (RectTransform)_panelGo.transform;
            r.anchorMin = r.anchorMax = r.pivot = new Vector2(1f, 1f);
            r.anchoredPosition = Spot();

            var tree = new EditorPanels.CopyTree
            {
                Filter = _inspMode, OneShot = _oneShot, Cut = _oneShotCut, Events = _eventsMaster,
                Name = Name, On = _on.Contains, Beats = () => _preserveBeats,
                Toggle = Toggle, ToggleGroup = ToggleCategory, Bulk = EditorBulkEdit.Open,
                ToggleBeats = () => _preserveBeats = !_preserveBeats,
                ToggleEvents = () => { _eventsMaster = !_eventsMaster; _layoutSig = LayoutSigDirty; },
                All = () => SetAll(true), None = () => SetAll(false),
                MirrorH = () => MirrorSelection(true), MirrorV = () => MirrorSelection(false),
                Copy = () => { if (_oneShot && _oneShotCut) DoCut(); else DoCopy(); _oneShot = false; },
                Delete = AskDelete, Cancel = () => _oneShot = false,
            };
            foreach (var g in Grouped()) tree.Groups.Add(new EditorPanels.CopyGroup { Name = CatName(g.Key), Types = g.Value });
            r.sizeDelta = new Vector2(PanelW, Theme.Panels.Copy(r, PanelW, tree, out _paint));
        }

        private static void SetAll(bool on)
        {
            foreach (var t in _types) { if (on) _on.Add(t); else _on.Remove(t); }
            SyncTints();
        }

        private static void ToggleCategory(List<int> types)
        {
            bool allOn = true;
            foreach (var t in types) if (!_on.Contains(t)) { allOn = false; break; }
            foreach (var t in types) { if (allOn) _on.Remove(t); else _on.Add(t); }
            SyncTints();
        }

        private static void Toggle(int t)
        {
            if (!_on.Remove(t)) _on.Add(t);
            SyncTints();
        }

        private static void SyncTints() => _paint?.Invoke();

        private static void EnsureCanvas()
        {
            if (_canvasGo != null) return;
            _canvasGo = new GameObject("SapphireCopyPanel", typeof(RectTransform));
            UnityEngine.Object.DontDestroyOnLoad(_canvasGo);
            var canvas = _canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 906;
            global::Sapphire.UI.Theme.Overlays.Attach(_canvasGo);
            _canvasGo.AddComponent<GraphicRaycaster>();
        }
    }
}
