using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using ADOFAI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Sapphire.UI;

namespace Sapphire
{
    /* "Edit as track": the multitrack becomes the level, so every game and Sapphire tool works on
       it. The whole LevelData object is swapped, the same thing the game's own Undo does, so the
       main level is never touched while swapped; it and its undo stacks come back on Leave. The
       main track stays on screen as MultitrackGhost, placed so both keep their real layout. */
    internal static class MultitrackSwap
    {
        private static LevelData _main;
        private static List<scnEditor.LevelState> _undo, _redo;
        private static bool _unsaved;
        private static int _id = -1;
        private static scnEditor _ed;   // the editor swapped into; another one means the scene changed
        // The palette's working copy of the model (the main level, where the model lives, is away);
        // Leave writes it with the captured track in one undo step.
        private static MultitrackModel _work;
        // Song sync and ghost placement, read from the main level before the swap.
        private static double _hostTime, _hostBpm, _ox0, _oy0;
        private static Vector3 _f0;
        private static float _s = 1f;
        private static string _syncSig;

        internal static bool Active => _main != null;
        internal static int ActiveId => Active ? _id : -1;
        internal static MultitrackModel Work => Active ? _work : null;

        private static readonly System.Reflection.PropertyInfo UnsavedProp =
            typeof(scnEditor).GetProperty("unsavedChanges", BindingFlags.Instance | BindingFlags.NonPublic);

        internal static bool Enter(scnEditor ed, int id)
        {
            var en = ed != null && !ed.playMode && !Active ? MultitrackWriter.Find(ed, id) : null;
            if (en == null) { Notify(ed, Loc.T("Can't edit as track now")); return false; }
            var m = en.Model;
            var main = ed.levelData;
            try
            {
                _f0 = FakeTile0(ed, m, en.Host); _ox0 = m.OriginX; _oy0 = m.OriginY;
                _hostTime = ADOBase.lm.listFloors[en.Host].entryTime + AudioAnalysis.SongShift(main);
                _hostBpm = MultitrackWriter.HostBpm(ed, en.Host);
                var sub = SubLevel(main, m, MultitrackBake.MainAnim(ed, en.Host));
                EditorMultitrack.Exit();
                try { ed.DeselectFloors(false); ed.DeselectAllDecorations(); } catch { }
                // Before the swap, while the main floors and decorations still exist. A camera-placed
                // track has no fixed spot beside the main track, so no ghost.
                _s = 1f / (float)Math.Max(0.1, m.Size);
                if (!m.Camera) MultitrackGhost.Show(ed, m.Tag, -_f0 * _s, _s);

                _main = main; _id = id; _ed = ed; _work = MultitrackModel.Parse(m.Serialize());
                _undo = ed.undoStates; _redo = ed.redoStates;
                _unsaved = Unsaved(ed);
                ed.undoStates = new List<scnEditor.LevelState>();
                ed.redoStates = new List<scnEditor.LevelState>();
                ed.customLevel.levelData = sub;

                ed.RemakePath(true, true);
                Sync(ed);
                ed.RemakePath(true, true);
                ed.UpdateDecorationObjects();
                try { ed.SelectFloor(ADOBase.lm.listFloors[0], true); } catch { }
                return true;
            }
            catch (Exception ex)
            {
                SapphireLog.Log("Multitrack: swap in failed: " + ex);
                if (Active) Leave(false); else MultitrackGhost.Hide();
                return false;
            }
        }

        // Always puts the main level back; bakes the edited track into it when `bake`.
        internal static void Leave(bool bake)
        {
            if (!Active) return;
            var ed = _ed != null && _ed == scnEditor.instance ? _ed : null;
            var main = _main; int id = _id; var work = _work;
            Edit edit = null;
            try
            {
                if (bake && ed != null)
                {
                    // Floors as the editor shows them, not mid-playtest or one edit stale.
                    if (!ed.playMode) ed.RemakePath(true, true);
                    edit = Capture(ed.levelData, ed.playMode);
                }
            }
            catch (Exception ex) { SapphireLog.Log("Multitrack: capture failed: " + ex); }
            finally
            {
                _main = null; _id = -1; _ed = null; _work = null;
                if (ed != null)
                {
                    try { ed.DeselectFloors(false); ed.DeselectAllDecorations(); } catch { }
                    ed.customLevel.levelData = main;
                    ed.undoStates = _undo ?? new List<scnEditor.LevelState>();
                    ed.redoStates = _redo ?? new List<scnEditor.LevelState>();
                    SetUnsaved(ed, _unsaved);
                    try { ed.RemakePath(true, true); ed.UpdateDecorationObjects(); }
                    catch (Exception ex) { SapphireLog.Log("Multitrack: restore failed: " + ex); }
                }
                _undo = _redo = null;
                MultitrackGhost.Hide();
            }
            if (edit == null || ed == null) return;
            try
            {
                var en = MultitrackWriter.Find(ed, id);
                if (en == null) { Notify(ed, Loc.T("Multitrack not found; its edits were dropped")); return; }
                string before = en.Model.Serialize();
                var m = work ?? en.Model;
                edit.ApplyTo(m);
                if (m.Serialize() != before)
                {
                    var report = MultitrackWriter.Write(ed, en.Host, m);
                    if (report.Worth) Notify(ed, report.Text());
                }
                // Leaving a track syncs its hits and events with the main track.
                EditorMultitrack.Resync(ed);
                en = MultitrackWriter.Find(ed, id) ?? en;
                try { ed.SelectFloor(ADOBase.lm.listFloors[en.Host], true); } catch { }
            }
            catch (Exception ex) { SapphireLog.Log("Multitrack: bake failed: " + ex); }
        }

        internal static void Tick()
        {
            scnEditor ed = null;
            try { ed = scnEditor.instance; } catch { }
            // The scene changed under us (the exits are patched; this is the fallback): the
            // level swapped from is gone, so there is nothing to restore into.
            if (Active && (ed == null || ed != _ed)) { _main = null; _id = -1; _ed = null; _work = null; _undo = _redo = null; MultitrackGhost.Hide(); }
            bool editing = ed != null && !ed.playMode;
            // The tempo or count-in changed in the level settings: the offset follows. The first
            // remake puts them in the conductor, which Sync reads; the second, the new offset.
            if (Active && editing && SyncSig(ed.levelData) != _syncSig)
                try { ed.RemakePath(true, true); Sync(ed); ed.RemakePath(true, true); }
                catch (Exception ex) { _syncSig = SyncSig(ed.levelData); SapphireLog.Log("Multitrack: resync failed: " + ex); }
            if (editing && !FieldNav.Typing && !ed.userIsEditingAnInputField && Keybinds.Down(Bind.MtSwap))
            {
                if (Active) Leave(true);
                else if (EditorMultitrack.CurrentId >= 0) Enter(ed, EditorMultitrack.CurrentId);
            }
            // Esc with nothing selected leaves; the Esc that deselects, leaves play mode or closes a panel does not.
            bool calm = !_wasPlaying && _hadNoSelection;
            _wasPlaying = ed != null && ed.playMode;
            _hadNoSelection = ed == null || ed.selectedFloors == null || ed.selectedFloors.Count == 0;
            if (Active && editing && calm && Input.GetKeyDown(KeyCode.Escape) && !FieldNav.Typing && !ed.userIsEditingAnInputField
                && !EditorQuickEdit.SwallowsEsc && !EditorEventPanel.SwallowsEsc && !UI.ConfirmBox.OwnsKeys)
                Leave(true);
            ShowChip(Active && editing);
        }

        private static bool _wasPlaying, _hadNoSelection;

        internal static void Dispose()
        {
            Leave(true);
            if (_chipCanvas != null) UnityEngine.Object.Destroy(_chipCanvas);
            _chipCanvas = null; _chipLabel = null;
        }

        // ── level ──────────────────────────────────────────────────────

        // A settings-only copy of the main level (LevelData.Copy with its big lists swapped out
        // for the call), then the multitrack's own path and events.
        private static LevelData SubLevel(LevelData main, MultitrackModel m, TileAnim anim)
        {
            var evs = main.levelEvents; var decs = main.decorations; var ang = main.angleData;
            LevelData sub;
            main.levelEvents = new EventsArray<LevelEvent>();
            main.decorations = new DecorationsArray<LevelEvent>();
            main.angleData = new List<float>();
            try { sub = main.Copy(); }
            finally { main.levelEvents = evs; main.decorations = decs; main.angleData = ang; }
            sub.isOldLevel = false;
            sub.pathData = "";
            foreach (var a in m.Angles) sub.angleData.Add((float)a);
            // Twirls live in m.Twirls (the palette edits them too); the JSON holds the rest.
            foreach (var e in MultitrackBake.Decode(m.EventsJson))
            {
                if (e.IsDecoration) sub.decorations.Add(e);
                else if (e.eventType != LevelEventType.Twirl && e.floor <= m.Angles.Count) sub.levelEvents.Add(e);
            }
            foreach (int k in m.Twirls) sub.levelEvents.Add(new LevelEvent(k, LevelEventType.Twirl));
            sub.songSettings["bpm"] = (float)m.Bpm;
            sub.trackSettings["trackColor"] = m.TrackColor;
            sub.trackSettings["trackColorType"] = TrackColorType.Single;
            if (Enum.TryParse(m.Style, out TrackStyle style)) sub.trackSettings["trackStyle"] = style;
            // Played in the track editor, its floors come and go as the fake tiles will: the main track's
            // way at the host, or (Custom) not at all.
            if (!m.Mimic) anim = new TileAnim();
            // The sub level counts the lead in its own bpm (m.Bpm); keep it as long as the main track's.
            double lead = anim.Bpm > 0 ? m.Bpm / anim.Bpm : 1;
            sub.trackSettings["trackAnimation"] = (TrackAnimationType)anim.In;
            sub.trackSettings["beatsAhead"] = (float)(anim.Ahead * lead);
            sub.trackSettings["trackDisappearAnimation"] = (TrackAnimationType2)anim.Out;
            sub.trackSettings["beatsBehind"] = (float)(anim.Behind * lead);
            return sub;
        }

        // What a swap out brings back, read while the multitrack is still the level; applied to
        // the model once the main level (where the model lives) is back.
        internal sealed class Edit
        {
            public List<double> Angles = new List<double>();
            public HashSet<int> Twirls = new HashSet<int>();
            public List<FakeTile> Captured = new List<FakeTile>();
            public string EventsJson = "", TrackColor;
            public double Bpm;
            public bool TimingLocked;

            internal void ApplyTo(MultitrackModel m)
            {
                m.Angles = Angles; m.Twirls = Twirls; m.EventsJson = EventsJson;
                m.Captured = Captured.Count > 0 ? Captured : null;
                m.TimingLocked = TimingLocked;
                if (Bpm > 0) m.Bpm = Bpm;
                if (!string.IsNullOrEmpty(TrackColor)) m.TrackColor = TrackColor;
            }
        }

        // The game's own floors: positions (PositionTrack included), facings, sweeps (Holds and
        // Pauses included), times (SetSpeed included). One timing engine, the game's.
        internal static Edit Capture(LevelData sub, bool playing)
        {
            var x = new Edit { Bpm = Math.Round(sub.bpm, 4) };
            // The track's colour as Level settings left it; a floor-0 ColorTrack below wins over it.
            try { x.TrackColor = MultitrackModel.CleanColor(sub.trackSettings["trackColor"] as string, null); } catch { }
            foreach (var a in sub.angleData) x.Angles.Add(Math.Round(a, 4));
            var rest = new List<LevelEvent>();
            foreach (var e in sub.levelEvents)
            {
                if (e == null) continue;
                if (e.eventType == LevelEventType.Twirl) { x.Twirls.Add(e.floor); continue; }
                if (MultitrackBake.LocksTiming(e.eventType)) x.TimingLocked = true;
                if (e.eventType == LevelEventType.ColorTrack && e.floor == 0)
                    try { x.TrackColor = MultitrackModel.CleanColor(e["trackColor"] as string, x.TrackColor); } catch { }
                rest.Add(e);
            }
            foreach (var d in sub.decorations) if (d != null) rest.Add(d);
            x.EventsJson = MultitrackBake.Encode(rest);

            var floors = ADOBase.lm.listFloors;
            double ts = scrController.instance.tileSize, rad = 180.0 / Math.PI;
            Vector3 p0 = floors[0].transform.position;
            double t0 = floors[0].entryTime;
            for (int i = 0; i < floors.Count; i++)
            {
                var f = floors[i];
                var p = f.transform.position - p0;
                var tile = MultitrackLayout.FromFloor(p.x, p.y, f.entryangle * rad, f.exitangle * rad, f.angleLength * rad,
                    f.entryTime - t0, x.Bpm, f.midSpin, x.Twirls.Contains(i), f.isCCW, ts);
                tile.Speed = f.speed;
                // The game's own hold arrow / release icon (FloorIcon 11–14 = CustomFloorIcon 7–10), at
                // its world angle: a Floor decoration re-angles it from its own unset entry and exit.
                // A hold start keeps its arrow where the game shows a speed or twirl icon instead.
                bool start = f.holdLength > -1;
                if (start || (f.floorIcon >= FloorIcon.HoldArrowShort && f.floorIcon <= FloorIcon.HoldReleaseLong))
                {
                    tile.Hold = start ? (int)(f.holdLength == 0 ? CustomFloorIcon.HoldArrowShort : CustomFloorIcon.HoldArrowLong)
                        : (int)CustomFloorIcon.HoldArrowShort + (f.floorIcon - FloorIcon.HoldArrowShort);
                    try
                    {
                        float a = start ? MultitrackInsertWriter.HoldIconAngle(f) : f.floorRenderer.material.GetFloat("_IconAngle");
                        tile.IconAngle = (a - f.floorRenderer.transform.eulerAngles.z * Mathf.Deg2Rad) * rad;
                    }
                    catch { }
                }
                x.Captured.Add(tile);
            }
            MultitrackLayout.StripCountIn(x.Captured, scrConductor.instance.adjustedCountdownTicks, playing);
            int last = x.Captured.Count - 1;
            if (last >= 0 && !x.Captured[last].Midspin) { var lt = x.Captured[last]; lt.TrackAngle = 180; lt.Sweep = 0; x.Captured[last] = lt; }
            return x;
        }

        // Where the palette's fake tile 0 is drawn in the main level, from the object itself.
        private static Vector3 FakeTile0(scnEditor ed, MultitrackModel m, int host)
        {
            var obj = MultitrackWriter.ObjectOf(MultitrackWriter.FloorDeco(ed, m, 0));
            if (obj != null) return obj.transform.position;
            var hp = ADOBase.lm.listFloors[host].transform.position;
            float ts = scrController.instance.tileSize;
            return hp + new Vector3((float)m.OriginX * ts, (float)m.OriginY * ts, 0f);
        }

        /* Song sync: the multitrack's beat 0 lands `start` host beats after the host hit. Beat 0 is
           the end of the count-in the game folds into floor 0 (floor 0 itself is chart time 0), so
           the offset leaves room for it. Also re-places the ghost for a moved or resized track. */
        private static void Sync(scnEditor ed)
        {
            var sub = ed.levelData;
            sub.songSettings["offset"] = 0;
            double shift0 = AudioAnalysis.SongShift(sub);
            double lead = 60.0 / sub.bpm * (scrConductor.instance.adjustedCountdownTicks - 1);
            double target = _hostTime + _work.StartBeat * 60.0 / _hostBpm;
            sub.songSettings["offset"] = (int)Math.Round(1000.0 * (target - lead - shift0));
            _syncSig = SyncSig(sub);
            float ts = scrController.instance.tileSize;
            var f0 = _f0 + new Vector3((float)(_work.OriginX - _ox0) * ts, (float)(_work.OriginY - _oy0) * ts, 0f);
            _s = 1f / (float)Math.Max(0.1, _work.Size);
            MultitrackGhost.Place(ADOBase.lm.listFloors[0].transform.position - f0 * _s, _s);
        }

        private static string SyncSig(LevelData sub) =>
            sub.bpm.ToString("R") + "|" + sub.countdownTicks + "|" + sub.separateCountdownTime;

        // A palette edit to the working copy: what the swapped-in level shows of it follows now.
        internal static void WorkChanged()
        {
            var ed = _ed;
            if (!Active || ed == null || ed.playMode) return;
            try
            {
                var sub = ed.levelData;
                sub.trackSettings["trackColor"] = _work.TrackColor;
                if (Enum.TryParse(_work.Style, out TrackStyle style)) sub.trackSettings["trackStyle"] = style;
                if (_work.Camera) MultitrackGhost.Hide();
                Sync(ed);
                ed.RemakePath(true, true);
            }
            catch (Exception ex) { SapphireLog.Log("Multitrack: swap palette edit failed: " + ex); }
        }

        private static bool Unsaved(scnEditor ed)
        {
            try { return (bool)UnsavedProp.GetValue(ed); } catch { return true; }
        }

        private static void SetUnsaved(scnEditor ed, bool v)
        {
            try { UnsavedProp.SetValue(ed, v); } catch { }
        }

        private static void Notify(scnEditor ed, string msg)
        {
            try { ed?.ShowNotification(msg); } catch { }
        }

        // ── chip ───────────────────────────────────────────────────────

        private static GameObject _chipCanvas, _chip;
        private static TextMeshProUGUI _chipLabel;

        private static void ShowChip(bool show)
        {
            if (!show) { if (_chip != null && _chip.activeSelf) _chip.SetActive(false); return; }
            if (_chipCanvas == null)
            {
                _chipCanvas = new GameObject("SapphireMtSwap", typeof(RectTransform));
                UnityEngine.Object.DontDestroyOnLoad(_chipCanvas);
                var canvas = _chipCanvas.AddComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 946;
                var scaler = _chipCanvas.AddComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1920, 1080);
                scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
                scaler.matchWidthOrHeight = 0.5f;
                _chipCanvas.AddComponent<GraphicRaycaster>();

                _chip = new GameObject("Chip", typeof(RectTransform));
                _chip.transform.SetParent(_chipCanvas.transform, false);
                var r = (RectTransform)_chip.transform;
                r.anchorMin = r.anchorMax = new Vector2(0.5f, 1f);
                r.pivot = new Vector2(0.5f, 1f);
                r.anchoredPosition = new Vector2(0f, -64f);
                r.sizeDelta = new Vector2(300f, 26f);
                var bg = _chip.AddComponent<RoundedRectGraphic>();
                bg.Radius = 7f;
                bg.color = new Color(0.10f, 0.10f, 0.12f, 0.94f);
                bg.BorderWidth = 1f;
                bg.BorderColor = new Color(0.55f, 0.75f, 1f, 0.5f);
                bg.raycastTarget = true;
                var lGo = new GameObject("L", typeof(RectTransform));
                lGo.transform.SetParent(_chip.transform, false);
                var lr = (RectTransform)lGo.transform;
                lr.anchorMin = Vector2.zero; lr.anchorMax = Vector2.one;
                lr.offsetMin = lr.offsetMax = Vector2.zero;
                _chipLabel = UIBuilder.Tmp(lGo, "", 12f, TextAnchor.MiddleCenter, Theme.Text);
                _chipLabel.raycastTarget = false;
                UI.ClickHandler.Attach(_chip, () => Leave(true));
            }
            string t = Loc.T("Editing multitrack") + " #" + _id.ToString(CultureInfo.InvariantCulture)
                       + "  ·  " + Loc.T("Back to main");
            if (_chipLabel != null && _chipLabel.text != t) _chipLabel.text = t;
            if (!_chip.activeSelf) _chip.SetActive(true);
        }
    }
}
