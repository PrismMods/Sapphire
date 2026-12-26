using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using Sapphire.UI;

namespace Sapphire
{
    /* Multitrack edit mode (experimental). While on, the editor's own tile keys chart the fake
       track: Harmony prefixes in Patches.cs call OnAngleKey / OnDelete / OnStep and, when those
       return true, the vanilla action does not run.

       The model is re-read from the level on every action rather than cached: undo restores the
       level wholesale, and a cached model would write the undone state straight back. */
    internal static class EditorMultitrack
    {
        private static int _id = -1;
        private static int _cursor;
        private static bool _jumpPending;
        private static GameObject _ring;
        // Cached between rescans: finding the model walks every event and every decoration, which
        // is 100k+ entries on a VFX level, so per-frame drawing reads these instead.
        private static MultitrackModel _model;
        private static int _host = -1, _scanCd;
        private static ADOFAI.LevelEvent _cursorDeco, _lastSel;
        private static scrDecoration _cursorObj;
        private static FakeTile _cursorTile;
        private static string _btnSig;

        internal static bool Editing => _id >= 0;
        internal static int Cursor => _cursor;
        internal static int CurrentId => _id;

        // Not behind Experimental tools any more: on whenever the editor suite is.
        internal static bool Available(scnEditor ed) => ed != null && !ed.playMode && MainClass.EditorSuiteOn;

        internal static MultitrackModel Current(out int host)
        {
            host = -1;
            var ed = scnEditor.instance;
            if (!Editing || ed == null) return null;
            var en = MultitrackWriter.Find(ed, _id);
            if (en == null) return null;
            host = en.Host;
            return en.Model;
        }

        // Read, change, write: one undo step. Exits edit mode if the track is gone (undone).
        internal static void Apply(Action<MultitrackModel> change, bool force = false)
        {
            var ed = scnEditor.instance;
            int host;
            var m = Current(out host);
            if (m == null) { Exit(); return; }
            try
            {
                string before = m.Serialize();
                change(m);
                _cursor = m.Clamp(_cursor);
                // A no-op (refused delete, focus-out of an untouched field) writes nothing: no
                // empty undo step, and no undone value written back from a stale palette field.
                if (!force && m.Serialize() == before) return;
                MultitrackWriter.Write(ed, host, m);
                _jumpPending = true;
                _scanCd = 0;
            }
            catch (Exception ex) { SapphireLog.Log("Multitrack: edit failed: " + ex); }
        }

        /* Edits that re-lay the track. The palette's own layout is exact only without SetSpeed,
           Pause, Hold, PositionTrack…; a track captured with those is changed by editing it as a
           track. Otherwise the captured floors are dropped and the layout takes over. */
        private static void Retime(Action<MultitrackModel> change)
        {
            bool locked = false;
            Apply(m => { if (m.TimingLocked) { locked = true; return; } change(m); m.Captured = null; });
            if (locked) Notify(scnEditor.instance, Loc.T("Edit as track to change this"));
        }

        internal static void CreateHere(scnEditor ed)
        {
            if (!Available(ed) || ed.selectedFloors == null || ed.selectedFloors.Count != 1) return;
            int host = ed.selectedFloors[0].seqID;
            var m = NewModel(ed);
            m.Bpm = Math.Round(MultitrackWriter.HostBpm(ed, host), 3);
            try { MultitrackWriter.Write(ed, host, m); }
            catch (Exception ex) { SapphireLog.Log("Multitrack: create failed: " + ex); return; }
            if (MultitrackSwap.Enter(ed, m.Id)) Notify(ed, Loc.T("Multitrack created — chart it like a level"));
        }

        // A new track takes the level's track style; its colour starts at the game's default.
        internal static MultitrackModel NewModel(scnEditor ed)
        {
            var m = new MultitrackModel { Id = MultitrackWriter.NextId(ed) };
            try { m.Style = ed.levelData.trackStyle.ToString(); }
            catch { }
            return m;
        }

        // The picked tiles leave the main track for a new multitrack (MultitrackMove); the palette opens on it.
        internal static void CreateFrom(scnEditor ed, ICollection<int> seqs)
        {
            if (!Available(ed) || seqs == null || seqs.Count == 0) return;
            int id;
            try { id = MultitrackMove.Create(ed, seqs); }
            catch (Exception ex) { SapphireLog.Log("Multitrack: create from tiles failed: " + ex); return; }
            if (id < 0) { Notify(ed, Loc.T("Nothing to move: the first tile, midspins and moved tiles are skipped")); return; }
            var en = MultitrackWriter.Find(ed, id);
            Enter(id, en != null ? en.Model.TileCount - 1 : 0);
            Notify(ed, string.Format(Loc.T("Multitrack created from {0} tiles"), en != null ? en.Model.TileCount - 1 : seqs.Count));
        }

        internal static bool HostHasOne(scnEditor ed)
        {
            if (ed == null || ed.selectedFloors == null || ed.selectedFloors.Count != 1) return false;
            int seq = ed.selectedFloors[0].seqID;
            foreach (var x in MultitrackWriter.FindAll(ed)) if (x.Host == seq) return true;
            return false;
        }

        // Opens the track editor; the tile-key mode is the palette's Quick edit.
        internal static void EditHere(scnEditor ed)
        {
            if (!Available(ed) || ed.selectedFloors == null || ed.selectedFloors.Count != 1) return;
            int seq = ed.selectedFloors[0].seqID;
            foreach (var x in MultitrackWriter.FindAll(ed))
                if (x.Host == seq) { MultitrackSwap.Enter(ed, x.Model.Id); return; }
        }

        // The tile-key mode, from the track editor: back to the main level first.
        private static void QuickEdit(int id)
        {
            MultitrackSwap.Leave(true);
            var en = MultitrackWriter.Find(scnEditor.instance, id);
            if (en != null) Enter(id, en.Model.TileCount - 1);
        }

        private static void Enter(int id, int cursor)
        {
            _id = id;
            _cursor = cursor;
            _jumpPending = true;
            _scanCd = 0;
            var ed = scnEditor.instance;
            // Out of the real track's selection, or the game's keys act on that tile too.
            try { ed.DeselectFloors(false); } catch { }
            // A tempo change before the host since the last write leaves every offset stale.
            var en = MultitrackWriter.Find(ed, id);
            if (en != null && Math.Abs(en.Model.HostBpm - MultitrackWriter.HostBpm(ed, en.Host)) > 1e-6)
            {
                try { MultitrackWriter.Write(ed, en.Host, en.Model); }
                catch (Exception ex) { SapphireLog.Log("Multitrack: retime failed: " + ex); }
            }
        }

        internal static void Exit()
        {
            _id = -1;
            _model = null; _host = -1; _cursorDeco = null; _cursorObj = null;
            // The fake tile that was selected stays selected; don't let WatchSelection re-enter on it.
            try { var sel = scnEditor.instance.selectedDecorations; _lastSel = sel != null && sel.Count == 1 ? sel[0] : null; } catch { }
            if (_ring != null) _ring.SetActive(false);
            _btnSig = null;
            // The ring belongs to the real selection again; with none, the editor would leave ours up.
            try
            {
                var ed = scnEditor.instance;
                if (ed != null && (ed.selectedFloors == null || ed.selectedFloors.Count == 0))
                    ed.floorButtonCanvas.gameObject.SetActive(false);
            }
            catch { }
        }

        // ── hooks called by Patches.cs ─────────────────────────────────

        internal static bool OnAngleKey(float deg)
        {
            if (!Editing) return false;
            Retime(m => _cursor = m.Press(_cursor, deg));
            return true;
        }

        internal static bool OnDelete()
        {
            if (!Editing) return false;
            Retime(m =>
            {
                int c = m.Delete(_cursor);
                if (c < 0) Notify(scnEditor.instance, Loc.T("The first fake tile can't be deleted"));
                else _cursor = c;
            });
            return true;
        }

        internal static bool OnStep(int dir)
        {
            if (!Editing) return false;
            int host;
            var m = Current(out host);
            if (m == null) { Exit(); return false; }
            _cursor = m.Clamp(_cursor + dir);
            _jumpPending = true;
            _scanCd = 0;
            return true;
        }

        // ── per frame ──────────────────────────────────────────────────

        private static bool _applyFailed;

        internal static void Tick()
        {
            if (!_applyFailed)
                try { LevelApply.Tick(); }
                catch (Exception ex) { _applyFailed = true; SapphireLog.Log("[apply] off: " + ex.Message); }
            scnEditor ed = null;
            try { ed = scnEditor.instance; } catch { }
            try { TickVisibility(ed); } catch (Exception ex) { SapphireLog.Log("Multitrack: visibility: " + ex.Message); }
            if (!Available(ed)) { if (Editing) Exit(); K.Show(false); return; }
            if (!Editing) { WatchClick(ed); TickPalette(ed); return; }

            // Clicking a real tile or Esc leaves edit mode.
            if (UI.EscKey.Down(UI.EscKey.Layer.None) || (ed.selectedFloors != null && ed.selectedFloors.Count > 0)) { Exit(); return; }
            // Guarded like quick chart: the fake floor's inspector is open while editing, and an
            // "i" typed there (or Ctrl+I) must not toggle a twirl.
            if (!FieldNav.Typing && !ed.userIsEditingAnInputField && !CtrlOrCmd() && Keybinds.Down(Bind.QcSwirl))
                Retime(m => m.ToggleTwirl(_cursor));
            // Clicking another fake tile (or another multitrack's) while editing re-targets.
            WatchSelection(ed);
            if (!Editing) return;

            if (--_scanCd <= 0 || _jumpPending) { _scanCd = 30; if (!Rescan(ed)) { Exit(); return; } }
            DrawRing(_cursorObj != null ? (Vector2)_cursorObj.transform.position : (Vector2?)null,
                     _model != null ? (float)_model.Size : 1f);
            if (_jumpPending && _cursorDeco != null && _cursorObj != null)
            {
                _jumpPending = false;
                if (!InView(ed, _cursorObj.transform.position)) { try { ed.MoveCameraToDecoration(_cursorDeco); } catch { } }
            }
            ShowFloorButtons(ed);
            TickPalette(ed);
        }

        // ── editor visibility ──────────────────────────────────────────

        /* In the editor a camera-relative track shows only while it is open or a selected tile is
           inside its time, so it does not cover the screen on every tile. SetVisible, not the
           game's forceHide: forceHide would carry into play, while the game's own Setup (play,
           any edit of the decoration) brings the object back by itself; hidden tracks are
           re-hidden per frame. */
        private static readonly HashSet<string> _hiddenTags = new HashSet<string>();
        private static List<KeyValuePair<string, double[]>> _spans;   // track tag, [start, end] seconds, camera opacity
        private static int _spanCd, _holdFrames;
        private static bool _playHold, _sawPlay;

        // scnEditor.Play prefix: every track as its events say, and no hiding until play is over.
        internal static void ShowAllForPlay()
        {
            _playHold = true; _sawPlay = false; _holdFrames = 0;
            ShowAll();
        }

        private static void ShowAll()
        {
            foreach (var tag in _hiddenTags) Show(tag, true, -1);
            _hiddenTags.Clear();
        }

        private static void TickVisibility(scnEditor ed)
        {
            if (ed == null) return;
            if (_playHold)
            {
                // Play that never started (refused) gives the editor back after 5 s.
                if (ed.playMode) _sawPlay = true;
                else if (_sawPlay || ++_holdFrames > 300) { _playHold = false; _spanCd = 0; }
                return;
            }
            if (ed.playMode || MultitrackSwap.Active) return;
            if (!MainClass.EditorSuiteOn) { ShowAll(); return; }
            if (--_spanCd <= 0) { _spanCd = 60; _spans = Spans(ed); }
            if (_spans == null) return;

            var floors = ADOBase.lm.listFloors;
            double selA = double.NaN, selB = double.NaN;
            var sel = ed.selectedFloors;
            if (sel != null && sel.Count > 0 && floors != null)
            {
                int lo = int.MaxValue, hi = -1;
                foreach (var f in sel) if (f != null) { lo = Math.Min(lo, f.seqID); hi = Math.Max(hi, f.seqID); }
                if (hi >= 0 && hi < floors.Count)
                {
                    selA = floors[lo].entryTime;
                    selB = hi + 1 < floors.Count ? floors[hi + 1].entryTime : double.PositiveInfinity;
                }
            }
            string open = Editing ? "smt" + _id : null;
            foreach (var s in _spans)
            {
                // A tile-placed track stays where it is drawn, so it always shows.
                bool on = s.Value[2] < 0 || s.Key == open || (!double.IsNaN(selA) && selA <= s.Value[1] && selB >= s.Value[0]);
                // A camera track is saved at opacity 0 (MultitrackWriter.ApplyFloor): shown here every
                // frame, since a decoration rebuild puts the saved opacity back.
                if (on) { if (_hiddenTags.Remove(s.Key) || s.Value[2] >= 0) Show(s.Key, true, s.Value[2]); }
                else { _hiddenTags.Add(s.Key); Show(s.Key, false, -1); }
            }
        }

        // Per track: from its host floor (or an earlier start) to its last tile, in seconds.
        private static List<KeyValuePair<string, double[]>> Spans(scnEditor ed)
        {
            var list = new List<KeyValuePair<string, double[]>>();
            var floors = ADOBase.lm.listFloors;
            if (floors == null) return list;
            foreach (var en in MultitrackWriter.FindAll(ed))
            {
                if (en.Host < 0 || en.Host >= floors.Count) continue;
                var m = en.Model;
                double host = floors[en.Host].entryTime;
                double t0 = host + m.StartBeat * 60.0 / MultitrackWriter.HostBpm(ed, en.Host);
                var beats = MultitrackLayout.HitBeats(MultitrackLayout.Tiles(m));
                double end = t0 + (beats.Count > 0 ? beats[beats.Count - 1] : 0) * 60.0 / m.Bpm;
                list.Add(new KeyValuePair<string, double[]>(m.Tag, new[] { Math.Min(host, t0), Math.Max(end, host), m.Camera ? m.Opacity / 100.0 : -1 }));
            }
            // A track deleted or undone since: its objects are gone, nothing to restore.
            var live = new HashSet<string>();
            foreach (var s in list) live.Add(s.Key);
            _hiddenTags.RemoveWhere(t => !live.Contains(t));
            return list;
        }

        private static void Show(string tag, bool on, double camera)
        {
            List<scrDecoration> list;
            var mgr = scrDecorationManager.instance;
            if (mgr == null || mgr.taggedDecorations == null || !mgr.taggedDecorations.TryGetValue(tag, out list)) return;
            foreach (var d in list)
            {
                if (d == null) continue;
                if (!on) { if (d.GetVisible()) d.SetVisible(false); continue; }
                var e = d.sourceLevelEvent;
                if (camera < 0) { d.SetVisible(e == null || (e.visible && !d.forceHide)); continue; }
                // Its planets are saved hidden too (SyncPlanets).
                if (Math.Abs(d.opacity - camera) > 0.001) d.SetOpacity((float)camera);
                bool vis = !d.forceHide;
                if (vis != d.GetVisible()) d.SetVisible(vis);
            }
        }

        // FloorDirectionButtonType order (D W A S E Q Z C Y V T B H J N M, then the backquote eight)
        // → the angle vanilla UpdateDirectionButton gives each; Space and Tab have none.
        private static readonly int[] ButtonAngles =
            { 0, 90, 180, 270, 45, 135, 225, 315, 60, 240, 120, 300, 150, 30, 210, 330,
              75, 255, 105, 285, 165, 15, 195, 345 };

        /* The editor's direction-button ring, around the fake cursor. Vanilla UpdateDirectionButton
           reads selectedFloors[0], which is empty in edit mode, so its rule is reproduced here: the
           button pointing back along the entry is the delete button (MultitrackModel.IsBack), hidden
           on tile 0. Clicking a button lands in scnEditor.CreateFloor, which Patches routes here. */
        private static void ShowFloorButtons(scnEditor ed)
        {
            try
            {
                var canvas = ed.floorButtonCanvas;
                if (canvas == null || _cursorObj == null) return;
                canvas.transform.position = _cursorObj.transform.position;
                if (!canvas.gameObject.activeSelf) { canvas.gameObject.SetActive(true); _btnSig = null; }
                string sig = _id + ":" + _cursor + ":" + _cursorTile.Tail + ":" + _cursorTile.Midspin + ":" + _cursorTile.Sweep;
                if (sig == _btnSig || ed.floorDirectionButtons == null) return;
                _btnSig = sig;
                var layout = MultitrackLayout.Tiles(_model);
                foreach (var btn in ed.floorDirectionButtons)
                {
                    if (btn == null) continue;
                    int type = (int)btn.btnType;
                    bool del = type < ButtonAngles.Length && MultitrackModel.IsBack(layout, _cursor, ButtonAngles[type]);
                    btn.delete = del;
                    btn.gameObject.SetActive(!del || _cursor > 0);
                    btn.Init();
                }
            }
            catch (Exception ex) { SapphireLog.Log("Multitrack: floor buttons: " + ex.Message); }
        }

        // False when the multitrack is gone (deleted, or undone past its creation).
        private static bool Rescan(scnEditor ed)
        {
            _model = Current(out _host);
            if (_model == null) return false;
            _cursor = _model.Clamp(_cursor);
            _cursorDeco = MultitrackWriter.FloorDeco(ed, _model, _cursor);
            _cursorObj = _cursorDeco != null ? MultitrackWriter.ObjectOf(_cursorDeco) : null;
            _cursorTile = MultitrackLayout.Tiles(_model)[_cursor];
            try { _stale = MultitrackInsertWriter.Stale(ed, _model); } catch { _stale = false; }
            return true;
        }

        // Selecting a fake floor in the editor enters edit mode at that tile.
        private static void WatchSelection(scnEditor ed)
        {
            var sel = ed.selectedDecorations;
            var cur = sel != null && sel.Count == 1 ? sel[0] : null;
            if (cur == _lastSel) return;
            _lastSel = cur;
            if (cur == null) return;
            int id; int k = MultitrackWriter.TileOf(cur, out id);
            if (k >= 0 && MultitrackWriter.Find(ed, id) != null) Enter(id, k);
        }

        private static int _pickFrame = -10;

        // scnEditor.SmartObjectSelect postfix: an object clicked in the scene, not picked from the decorations list.
        internal static void ScenePicked() => _pickFrame = Time.frameCount;

        // Outside quick edit, clicking any of a multitrack's objects in the scene opens it in the track
        // editor; picked from the decorations list, it stays there to be edited as a decoration.
        private static void WatchClick(scnEditor ed)
        {
            var sel = ed.selectedDecorations;
            var cur = sel != null && sel.Count == 1 ? sel[0] : null;
            bool picked = Time.frameCount - _pickFrame <= 2;
            if (cur == _lastSel && !picked) return;
            _lastSel = cur;
            if (!picked) return;
            _pickFrame = -10;
            int id = cur != null ? MultitrackWriter.IdOf(cur) : -1;
            if (id >= 0 && !ed.playMode && !MultitrackSwap.Active && MultitrackWriter.Find(ed, id) != null) MultitrackSwap.Enter(ed, id);
        }

        private static bool CtrlOrCmd()
            => Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)
            || Input.GetKey(KeyCode.LeftCommand) || Input.GetKey(KeyCode.RightCommand);

        private static bool InView(scnEditor ed, Vector3 p)
        {
            Camera c = null;
            try { c = ed.camera; } catch { }
            if (c == null) c = Camera.main;
            if (c == null) return true;
            var v = c.WorldToViewportPoint(p);
            return v.x > 0.05f && v.x < 0.95f && v.y > 0.05f && v.y < 0.95f;
        }

        // One sprite ring. Sprites are the world primitive proven to render here (EditorTrackKit).
        private static void DrawRing(Vector2? at, float size)
        {
            if (at == null) { if (_ring != null) _ring.SetActive(false); return; }
            if (_ring == null)
            {
                _ring = new GameObject("SapphireMultitrackCursor");
                UnityEngine.Object.DontDestroyOnLoad(_ring);
                var sr = _ring.AddComponent<SpriteRenderer>();
                sr.sprite = RingSprite();
                sr.sortingOrder = 32001;
                sr.color = new Color(Theme.Accent.r, Theme.Accent.g, Theme.Accent.b, 0.9f);
            }
            if (!_ring.activeSelf) _ring.SetActive(true);
            _ring.transform.position = new Vector3(at.Value.x, at.Value.y, 0f);
            _ring.transform.localScale = Vector3.one * 1.5f * size;
        }

        internal static Sprite RingSprite()
        {
            const int S = 64;
            var tex = new Texture2D(S, S, TextureFormat.ARGB32, false);
            float c = S * 0.5f - 0.5f, r = S * 0.5f - 3f;
            for (int y = 0; y < S; y++)
                for (int x = 0; x < S; x++)
                {
                    float d = Mathf.Sqrt((x - c) * (x - c) + (y - c) * (y - c));
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Clamp01(2.5f - Mathf.Abs(d - r))));
                }
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, S, S), new Vector2(0.5f, 0.5f), S);
        }

        private static void Notify(scnEditor ed, string msg)
        {
            try { ed.ShowNotification(msg); } catch { }
        }

        private static readonly PanelKit K = new PanelKit("SapphireMultitrack", 945, PanelKit.PaletteW, focusable: true);
        private static long _sig = long.MinValue;
        private static int _closedSwap = -1;   // the swap whose palette was closed with ✕
        private static bool _advanced;
        private static bool _stale;   // inserted hits out of date; checked on rescan, not per frame

        // Palette while editing. Its number rows scrub; every change is one Write (one undo).
        // Reads the cached model; a full lookup per frame would walk every event in the level.
        private static void TickPalette(scnEditor ed)
        {
            if (!MultitrackSwap.Active) _closedSwap = -1;
            var m = Editing ? _model : MultitrackSwap.ActiveId != _closedSwap ? MultitrackSwap.Work : null;
            if (m == null) { K.Show(false); return; }
            // Everything the palette shows, so an undo or redo rebuilds it with the restored values.
            long sig = 17;
            void Add(int h) => sig = sig * 31 + h;
            void Text(string t) => Add(t == null ? 0 : t.GetHashCode());
            void Num(double d) => Add(d.GetHashCode());
            void Flag(bool b) => Add(b ? 1 : 0);
            Add(m.Id); Num(m.Bpm); Num(m.StartBeat); Num(m.Size); Num(m.OriginX); Num(m.OriginY);
            Flag(m.Camera); Add(MultitrackSwap.ActiveId); Text(m.TrackColor); Text(m.PlanetColor);
            Flag(m.HideOutside); Flag(m.FadePassed); Flag(m.Mimic); Flag(m.EndTile); Text(m.HitTag); Text(m.Hitsound);
            Num(m.HitVolume); Num(m.Lead); Num(m.RevealBeats); Num(m.FadeBeats); Num(m.Opacity); Text(m.Style); Flag(_advanced);
            Flag(m.TileReveal); Num(m.OutDelay); Num(m.OutBeats); Text(m.InEase); Text(m.OutEase); Text(m.PassEase);
            Num(m.InScale); Num(m.InX); Num(m.InY); Num(m.InSpin); Num(m.PassScale); Num(m.PassX); Num(m.PassY); Num(m.PassSpin);
            Flag(_stale); Num(m.Fingers);
            if (K.SyncWidth()) _sig = long.MinValue;
            if (!K.Built || sig != _sig) { _sig = sig; BuildPalette(m); }
            K.Show(true);
            K.TickScroll();
        }

        // Palette edits: to the model in the level, or while swapped to the track editor's working copy.
        private static void Change(Action<MultitrackModel> change)
        {
            var w = MultitrackSwap.Work;
            if (w == null) { Apply(change); return; }
            change(w);
            MultitrackSwap.WorkChanged();
        }

        // A pose preset (MultitrackLayout.StartPoses / EndPoses) filling the rows under it; Custom is any other pose.
        private static float PresetRow(float y, string label, string[] names, double[][] poses, int cur, Action<MultitrackModel, double[]> set)
        {
            var opts = new System.Collections.Generic.List<string>();
            foreach (var n in names) opts.Add(Loc.T(n));
            opts.Add(Loc.T("Custom"));
            return K.DropRow(y, label, opts, cur < 0 ? names.Length : cur,
                             i => { if (i < poses.Length) Change(x => set(x, poses[i])); });
        }

        // Applies on the next Insert hits.
        private static float QuietRow(float y)
        {
            var s = MainClass.Settings;
            return K.ToggleRow(y, Loc.T("Mute hold sounds in tapped holds"), s == null || s.InsertQuietHolds,
                               v => { if (s == null) return; s.InsertQuietHolds = v; MainClass.SaveSettings(); });
        }

        // Applies on the next sync, like the hits.
        private static float FingersRow(float y, MultitrackModel m)
            => K.IntRow(y, Loc.T("Fingers per tapped hold"), m.Fingers,
                        v => Change(x => x.Fingers = Math.Max(1, Math.Min(v, MultitrackModel.MaxFingers))));

        private static void BuildPalette(MultitrackModel m)
        {
            bool swap = !Editing;
            int id = m.Id;
            K.LblW = PanelKit.PaletteLblW;
            K.Scrollable = true;
            K.DefaultH = 360f;
            Action close = swap ? (Action)(() => { _closedSwap = MultitrackSwap.ActiveId; K.Show(false); }) : Exit;
            K.Rebuild(Loc.T("Multitrack") + " · " + Loc.T("experimental"), close, new Vector2(360f, -140f));
            ResizeHandle.AttachAll((RectTransform)K.PanelGo.transform, true, PanelKit.PaletteMinW, PanelKit.PaletteMinH);
            float y = -34f;
            // In the track editor the BPM is the level's own (its song settings).
            if (!swap) y = K.FloatRow(y, Loc.T("BPM"), (float)m.Bpm, v => Retime(x => x.Bpm = Math.Max(1, v)));
            y = K.FloatRow(y, Loc.T("Start (host beats)"), (float)m.StartBeat, v => Change(x => x.StartBeat = Math.Max(0, v)));
            y = K.FloatRow(y, Loc.T("Position X"), (float)m.OriginX, v => Change(x => x.OriginX = v));
            y = K.FloatRow(y, Loc.T("Position Y"), (float)m.OriginY, v => Change(x => x.OriginY = v));
            y = K.DropRow(y, Loc.T("Relative to"), new[] { Loc.T("Tile"), Loc.T("Camera") }, m.Camera ? 1 : 0,
                          i => Change(x => x.Camera = i == 1));
            y = K.FloatRow(y, Loc.T("Size"), (float)m.Size, v => Change(x => x.Size = Math.Max(0.1, v)));
            y = K.FieldRow(y, Loc.T("Track color"), m.TrackColor, v => Change(x => x.TrackColor = Hex(v, x.TrackColor)));
            y = K.FieldRow(y, Loc.T("Planet color"), m.PlanetColor, v => Change(x => x.PlanetColor = Hex(v, x.PlanetColor)));
            y = K.ToggleRow(y, Loc.T("Over the main track"), m.OverMain, v => Change(x => x.OverMain = v));
            y = K.IntRow(y, Loc.T("Layer (higher on top)"), m.Layer, v => Change(x => x.Layer = v));
            y = K.ToggleRow(y, Loc.T("Hidden outside its run"), m.HideOutside, v => Change(x => x.HideOutside = v));
            // Like the main track: the game's own AnimateTrack, so the rows below for the reveal and passed tiles go.
            y = K.DropRow(y, Loc.T("Tile animation"), new[] { Loc.T("Like the main track"), Loc.T("Custom") }, m.Mimic ? 0 : 1,
                          i => Change(x => x.Mimic = i == 0));
            if (!m.Mimic) y = K.ToggleRow(y, Loc.T("Fade passed tiles"), m.FadePassed, v => Change(x => x.FadePassed = v));
            y = K.ToggleRow(y, Loc.T("Fake end tile"), m.EndTile, v => Change(x => x.EndTile = v));
            y = K.FieldRow(y, Loc.T("Hit event tag"), m.HitTag, v => Change(x => x.HitTag = MultitrackModel.CleanTag(v)));
            var sounds = (HitSound[])Enum.GetValues(typeof(HitSound));
            var names = new System.Collections.Generic.List<string>();
            foreach (var h in sounds) names.Add(h == HitSound.None ? Loc.T("None") : h.ToString());
            HitSound curHs;
            if (!Enum.TryParse(m.Hitsound, out curHs)) curHs = HitSound.None;
            y = K.DropRow(y, Loc.T("Hitsound"), names, Array.IndexOf(sounds, curHs),
                i => Change(x => x.Hitsound = sounds[i] == HitSound.None ? "" : sounds[i].ToString()), "▶",
                () => { var p = new ADOFAI.LevelEvent(0, ADOFAI.LevelEventType.PlaySound); p["hitsoundVolume"] = m.HitVolume; EventRows.PlayHitsound(curHs, p); });
            if (curHs != HitSound.None)
                y = K.IntRow(y, Loc.T("Hitsound volume"), m.HitVolume, v => Change(x => x.HitVolume = Math.Max(0, Math.Min(v, 100))));
            y = K.ToggleRow(y, Loc.T("Advanced"), _advanced, v => { _advanced = v; _sig = long.MinValue; });
            if (_advanced)
            {
                var styles = Enum.GetNames(typeof(TrackStyle));
                y = K.DropRow(y, Loc.T("Track style"), styles, Array.IndexOf(styles, m.Style), i => Change(x => x.Style = styles[i]));
                y = K.IntRow(y, Loc.T("Track opacity"), m.Opacity, v => Change(x => x.Opacity = Math.Max(0, Math.Min(v, 100))));
                if (m.HideOutside)
                {
                    if (!m.Mimic)
                        y = K.DropRow(y, Loc.T("Reveal"), new[] { Loc.T("Whole track"), Loc.T("Tile by tile") }, m.TileReveal ? 1 : 0,
                                      i => Change(x => x.TileReveal = i == 1));
                    y = K.FloatRow(y, Loc.T("Fade-in lead (beats)"), (float)m.Lead, v => Change(x => x.Lead = Math.Max(0, v)));
                    y = K.FloatRow(y, Loc.T("Fade-in length (beats)"), (float)m.RevealBeats, v => Change(x => x.RevealBeats = Math.Max(0, v)));
                    y = K.EaseRow(y, () => MultitrackWriter.EaseOf(m.InEase), e => Change(x => x.InEase = e.ToString()), Loc.T("Fade-in ease"));
                    if (!m.Mimic)
                    {
                        y = PresetRow(y, Loc.T("Start animation"), MultitrackLayout.StartPresets, MultitrackLayout.StartPoses,
                                      MultitrackLayout.PresetOf(MultitrackLayout.StartPoses, m.InScale, m.InX, m.InY, m.InSpin),
                                      (x, p) => { x.InScale = p[0]; x.InX = p[1]; x.InY = p[2]; x.InSpin = p[3]; });
                        y = K.FloatRow(y, Loc.T("Appear scale (%)"), (float)m.InScale, v => Change(x => x.InScale = Math.Max(0, v)));
                        y = K.FloatRow(y, Loc.T("Appear offset X (tiles)"), (float)m.InX, v => Change(x => x.InX = v));
                        y = K.FloatRow(y, Loc.T("Appear offset Y (tiles)"), (float)m.InY, v => Change(x => x.InY = v));
                        y = K.FloatRow(y, Loc.T("Appear spin (°)"), (float)m.InSpin, v => Change(x => x.InSpin = v));
                    }
                    y = K.FloatRow(y, Loc.T("Fade-out delay (beats)"), (float)m.OutDelay, v => Change(x => x.OutDelay = Math.Max(0, v)));
                    y = K.FloatRow(y, Loc.T("Fade-out length (beats)"), (float)m.OutBeats, v => Change(x => x.OutBeats = Math.Max(0, v)));
                    y = K.EaseRow(y, () => MultitrackWriter.EaseOf(m.OutEase), e => Change(x => x.OutEase = e.ToString()), Loc.T("Fade-out ease"));
                }
                if (m.FadePassed && !m.Mimic)
                {
                    y = K.FloatRow(y, Loc.T("Passed-tile fade (beats)"), (float)m.FadeBeats, v => Change(x => x.FadeBeats = Math.Max(0, v)));
                    y = K.EaseRow(y, () => MultitrackWriter.EaseOf(m.PassEase), e => Change(x => x.PassEase = e.ToString()), Loc.T("Passed-tile ease"));
                    y = PresetRow(y, Loc.T("End animation"), MultitrackLayout.EndPresets, MultitrackLayout.EndPoses,
                                  MultitrackLayout.PresetOf(MultitrackLayout.EndPoses, m.PassScale, m.PassX, m.PassY, m.PassSpin),
                                  (x, p) => { x.PassScale = p[0]; x.PassX = p[1]; x.PassY = p[2]; x.PassSpin = p[3]; });
                    y = K.FloatRow(y, Loc.T("Passed scale (%)"), (float)m.PassScale, v => Change(x => x.PassScale = Math.Max(0, v)));
                    y = K.FloatRow(y, Loc.T("Passed offset X (tiles)"), (float)m.PassX, v => Change(x => x.PassX = v));
                    y = K.FloatRow(y, Loc.T("Passed offset Y (tiles)"), (float)m.PassY, v => Change(x => x.PassY = v));
                    y = K.FloatRow(y, Loc.T("Passed spin (°)"), (float)m.PassSpin, v => Change(x => x.PassSpin = v));
                }
            }
            if (swap)
            {
                y = K.PrimaryRow(y, Loc.T("Back to main"), () => MultitrackSwap.Leave(true, true),
                                 Loc.T("Quick edit (tile keys)"), () => QuickEdit(id));
                y = HitsRow(y, m);
                y = FingersRow(y, m);
                y = QuietRow(y);
                y = K.PrimaryRow(y, Loc.T("Delete multitrack"), () => DeleteId(id));
                K.Status(Loc.T("Chart it like a level · its song settings hold the BPM"), y);
            }
            else
            {
                y = K.PrimaryRow(y, Loc.T("Edit as track"), () => MultitrackSwap.Enter(scnEditor.instance, id));
                y = HitsRow(y, m);
                y = FingersRow(y, m);
                y = QuietRow(y);
                y = K.PrimaryRow(y, Loc.T("Twirl on cursor tile"), () => Retime(x => x.ToggleTwirl(_cursor)));
                y = K.PrimaryRow(y, Loc.T("Rebuild"), Rebuild);
                y = K.PrimaryRow(y, Loc.T("Delete multitrack"), () => DeleteId(id));
                K.Status(Loc.T("Tile keys add after the cursor · Backspace deletes · ←/→ move · I twirls · Esc exits"), y);
            }
            y -= 32f;
            K.SetHeight(y);
        }

        // 6-digit hex only; anything else keeps the old colour.
        private static string Hex(string v, string old) => MultitrackModel.CleanColor(v, old);

        /* Recovery only: rewrite, then ONE full decoration reload. The edit path never does this,
           but if a game update leaves an object behind, this puts the scene back in step. */
        private static void Rebuild()
        {
            var ed = scnEditor.instance;
            Apply(_ => { }, true);
            try { ed.UpdateDecorationObjects(); } catch { }
        }

        // On: the track's hits are presses on the main track. A click syncs now; in a swap, on leaving.
        private static float HitsRow(float y, MultitrackModel m)
            => K.ToggleRow(y, Loc.T(_stale && m.Hits ? "Press its hits on the main track (updates on Play)" : "Press its hits on the main track"),
                           m.Hits, v =>
                           {
                               Change(x => x.Hits = v);
                               if (MultitrackSwap.Active) return;
                               var ed = scnEditor.instance;
                               var r = Resync(ed);
                               if (ed != null) Notify(ed, r == null ? Loc.T("Can't insert hits now") : r.Text());
                           });

        /* Hits and track events follow the main track (the user's call: no sync while editing): on
           Play, on leaving a track and on the switch, when the floors or a track changed since the
           last sync. Not an undo step of its own: undo goes back to before the edit, and the next
           sync brings that up to date. Play starts from the selected tile, found again by its time. */
        private static string _synced;
        internal static InsertReport Resync(scnEditor ed)
        {
            if (ed == null || ed.playMode || MultitrackSwap.Active || ADOBase.lm == null) return null;
            if (MultitrackWriter.FindAll(ed).Count == 0) return null;
            string sig = LevelSig(ed);
            if (sig == _synced) return new InsertReport();
            int undo = ed.undoStates.Count;
            double at = double.NaN;
            try { if (ed.SelectionIsSingle()) at = ed.selectedFloors[0].entryTime; } catch { }
            var r = RefreshHits(ed);
            while (ed.undoStates.Count > undo) ed.undoStates.RemoveAt(ed.undoStates.Count - 1);
            if (!double.IsNaN(at))
            {
                var fl = ADOBase.lm.listFloors;
                for (int k = 0; k < fl.Count; k++)
                    if (fl[k].entryTime >= at - 1e-4) { try { ed.SelectFloor(fl[k], false); } catch { } break; }
            }
            _synced = LevelSig(ed);
            _scanCd = 0; _sig = long.MinValue;
            return r;
        }

        // Every floor's time and every track as saved.
        private static string LevelSig(scnEditor ed)
        {
            var sb = new System.Text.StringBuilder();
            foreach (var f in ADOBase.lm.listFloors) sb.Append((long)Math.Round(f.entryTime * 1000)).Append(',');
            foreach (var en in MultitrackWriter.FindAll(ed)) sb.Append('|').Append(en.Host).Append(en.Model.Serialize());
            return sb.ToString();
        }

        // Every track rewritten first, so a level made with an older Sapphire comes fully up to date.
        internal static InsertReport RefreshHits(scnEditor ed)
        {
            if (ed.playMode || MultitrackSwap.Active) return null;
            foreach (var en in MultitrackWriter.FindAll(ed))
                try { if (MultitrackLayout.Tiles(en.Model).Length > 0) MultitrackWriter.Write(ed, en.Host, en.Model); }
                catch (Exception ex) { SapphireLog.Log("Multitrack: rewrite " + en.Model.Id + " failed: " + ex); }
            try { return MultitrackInsertWriter.InsertAll(ed); }
            catch (Exception ex) { SapphireLog.Log("Multitrack: insert failed: " + ex); return null; }
        }

        // From the track editor too: its edits are dropped with the track.
        private static void DeleteId(int id)
        {
            if (MultitrackSwap.Active) MultitrackSwap.Leave(false);
            var ed = scnEditor.instance;
            var en = ed != null ? MultitrackWriter.Find(ed, id) : null;
            if (en == null) return;
            try { MultitrackWriter.Delete(ed, en.Host, en.Model); } catch (Exception ex) { SapphireLog.Log("Multitrack: delete failed: " + ex); }
            Exit();
        }

        internal static void Dispose()
        {
            Exit();
            if (_ring != null) UnityEngine.Object.Destroy(_ring);
            _ring = null;
            K.Dispose(); _sig = long.MinValue;
        }
    }
}
