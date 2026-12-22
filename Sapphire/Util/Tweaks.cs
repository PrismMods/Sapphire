using TMPro;
using UnityEngine;

namespace Sapphire
{
    // Editor behaviour helpers: rebindable autoplay-pause key, Edit mode, tile angle.
    internal static class Tweaks
    {
        /* KeyCode (as int) the editor's autoplay-pause check should read. A transpiler in
           Patches.cs swaps the hardcoded KeyCode.Space (32) in scnEditor.Update for a call
           to this, so the pause key is rebindable. On/off is the game's own setting
           (Persistence.disableLevelEditorPause), checked by the game around this key. */
        internal static int AutoPauseKeyCode()
        {
            try
            {
                var s = MainClass.Settings;
                if (s == null) return (int)KeyCode.Space;
                return (int)s.AutoplayPauseKey;
            }
            catch { return (int)KeyCode.Space; }
        }

        // ── Edit mode ───────────────────────────────────────────────────────
        // Clean-screen charting: force autoplay on at play start (rising edge only) and
        // fade the editor's corner icons plus the play-test HUD icons/error meter. The
        // Sapphire mode cluster covers those toggles.
        private static bool _wasEditorPlay;
        private static bool _cornersFaded;
        private static int _cornerCooldown;

        // Topaz interop: Topaz's overlays/key viewer honor Edit mode through a
        // static hook (`Topaz.Settings.ExternalEditorSuppress`, Topaz ≥1.4.0), set via
        // reflection so the dependency stays soft — no-op when Topaz isn't installed. Builds
        // up to 1.3.x were still called Bismuth, assembly and namespace both.
        private static System.Reflection.FieldInfo _topazSuppress;
        private static bool _topazLookedUp;
        private static bool _topazSent;

        private static void SetTopazSuppress(bool on)
        {
            if (on == _topazSent) return;
            try
            {
                if (!_topazLookedUp)
                {
                    _topazLookedUp = true;
                    foreach (var asm in System.AppDomain.CurrentDomain.GetAssemblies())
                    {
                        string name = asm.GetName().Name;
                        if (name != "Topaz" && name != "Bismuth") continue;
                        _topazSuppress = asm.GetType(name + ".Settings")?.GetField(
                            "ExternalEditorSuppress",
                            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                        break;
                    }
                }
                if (_topazSuppress != null) _topazSuppress.SetValue(null, on);
                _topazSent = on;
            }
            catch { _topazSent = on; }
        }

        // StopMod: never leave Topaz's overlays suppressed by a mod that's gone.
        internal static void ReleaseTopazSuppress()
        {
            SetTopazSuppress(false);
            if (PrismBridge.Available) PrismBridge.ClaimHud(false);
        }

        // WASD pans the editor camera — only with NO tile selected (the editor uses WASD to place
        // tiles when one is), nothing being typed, and no ctrl/cmd chords (save/select-all).
        // True while A means PAN (pan-eligible + A held): a Harmony prefix swallows the
        // editor's ToggleAuto for the duration (see Patches.PanAutoGuardPatch).
        private static int _wasdPanFrame = -10; // last frame a WASD pan actually moved the camera

        internal static bool SuppressAutoToggle
        {
            get
            {
                try
                {
                    // A is the pan-left key while pan-eligible (no selection etc.) — never let
                    // it toggle autoplay. Two conditions so it's robust to Update-order skew
                    // between the game's key handling and ours: (1) A held now in a pan context,
                    // (2) a real pan moved the camera this frame or last.
                    if (Time.frameCount - _wasdPanFrame <= 1) return true;
                    return PanEligible(scnEditor.instance) && Input.GetKey(KeyCode.A);
                }
                catch { return false; }
            }
        }

        private static bool PanEligible(scnEditor ed)
        {
            if (ed == null || !MainClass.EditorSuiteOn) return false;
            try
            {
                if (ed.playMode) return false;
                if (EditorMultitrack.Editing) return false;   // W/A/S/D place fake tiles there
                if (ed.selectedFloors != null && ed.selectedFloors.Count > 0) return false;
                if (ed.userIsEditingAnInputField) return false;
                // Sapphire's own TMP fields (event selector search etc.) don't set the
                // game's flag — typing WASD there must not pan
                var es = UnityEngine.EventSystems.EventSystem.current;
                var sel = es != null ? es.currentSelectedGameObject : null;
                if (sel != null && (sel.GetComponent<TMPro.TMP_InputField>() != null
                                 || sel.GetComponent<UnityEngine.UI.InputField>() != null)) return false;
                if (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)
                    || Input.GetKey(KeyCode.LeftCommand) || Input.GetKey(KeyCode.RightCommand)) return false;
            }
            catch { return false; }
            return true;
        }

        internal static void TickWasdPan()
        {
            scnEditor ed = null;
            try { ed = scnEditor.instance; } catch { }
            if (!PanEligible(ed)) return;
            try
            {
                Vector2 dir = Vector2.zero;
                if (Input.GetKey(KeyCode.W)) dir.y += 1f;
                if (Input.GetKey(KeyCode.S)) dir.y -= 1f;
                if (Input.GetKey(KeyCode.A)) dir.x -= 1f;
                if (Input.GetKey(KeyCode.D)) dir.x += 1f;
                if (dir == Vector2.zero) return;
                var cam = ed.camera;
                if (cam == null) return;
                // zoom-proportional speed so panning feels the same at any zoom
                float speed = cam.orthographicSize * 1.6f;
                cam.transform.position += (Vector3)(dir.normalized * speed * Time.unscaledDeltaTime);
                _wasdPanFrame = Time.frameCount; // latch: the autoplay-toggle guard reads this
            }
            catch { }
        }

        /* The editor's autoplay control tip (scnEditor.controlsTip — the "Space [⎵] Pause ❚❚"
           help text on the Otto canvas) advertises Space as the pause key. But Sapphire's
           transpiler REMAPS the editor's autoplay-pause key off Space (AutoplayPauseKey), so the
           hint is misleading while the suite is on. scnEditor.Update rewrites its text every frame,
           so disable the Text component per-frame (surgical — leaves the Otto mascot). Reflection
           so it degrades gracefully if the field is absent. Restore to the game's natural state
           (enabled during play) when the suite goes off. */
        private static System.Reflection.FieldInfo _controlsTipFi;
        private static bool _controlsTipMissing, _hidControlsTip;

        private static UnityEngine.UI.Graphic ControlsTip(scnEditor ed)
        {
            if (_controlsTipMissing || ed == null) return null;
            if (_controlsTipFi == null)
            {
                _controlsTipFi = typeof(scnEditor).GetField("controlsTip",
                    System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic
                    | System.Reflection.BindingFlags.Instance);
                if (_controlsTipFi == null) { _controlsTipMissing = true; return null; }
            }
            return _controlsTipFi.GetValue(ed) as UnityEngine.UI.Graphic;
        }

        /* Ctrl+Z relay.

           scnEditor.HandleKeyboardActions returns early whenever userIsEditingAnInputField is
           true, and that property only asks the shared EventSystem whether the focused object
           is a focused TMP_InputField — a Sapphire field counts. So every edit made in one of
           our panels left the caret in a field and silently swallowed undo. The game's own undo
           stack is fine (our commits go through SaveStateScope, and LevelData.Copy deep-copies
           every event), it just never got the key.

           Fires ONLY while a Sapphire field holds focus, i.e. exactly when the game refuses —
           otherwise the game handles the same press and one keystroke would undo twice. */
        internal static void TickUndoRelay()
        {
            if (!Input.GetKeyDown(KeyCode.Z)) return;
            if (!(Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)
               || Input.GetKey(KeyCode.LeftCommand) || Input.GetKey(KeyCode.RightCommand))) return;
            try
            {
                if (!MainClass.MasterSwitchOn) return;
                var ed = scnEditor.instance;
                if (ed == null || ed.playMode || !ed.userIsEditingAnInputField) return;
                var es = UnityEngine.EventSystems.EventSystem.current;
                var go = es != null ? es.currentSelectedGameObject : null;
                if (go == null || !IsSapphireOwned(go)) return;   // a game field: leave it alone
                var f = go.GetComponent<TMP_InputField>();
                // A multi-line field is a document (the script editor): Ctrl+Z there must not undo the level.
                if (f != null && f.lineType != TMP_InputField.LineType.SingleLine) return;
                if (f != null) f.DeactivateInputField();
                es.SetSelectedGameObject(null);
                bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
                if (shift) ed.Redo(); else ed.Undo();
            }
            catch { }
        }

        private static bool IsSapphireOwned(GameObject go)
        {
            var t = go.transform;
            while (t.parent != null) t = t.parent;
            return t.name.StartsWith("Sapphire");
        }

        /* Tile-key ring off during a playtest. floorButtonContainer is the ring of angle keys
           around the selected tile (and floorButtonArbitraryContainer its free-angle twin); the
           editor leaves both up while the song plays, advertising verbs that Patches now
           refuses. Re-asserted every frame rather than once, because the editor re-shows them
           on its own schedule. */
        internal static void TickPlaytestLock()
        {
            scnEditor ed = null;
            try { ed = scnEditor.instance; } catch { }
            if (ed == null) { _lockedRing = false; return; }
            // A playtest RUN, or Sapphire's play MODE — the same run-versus-mode mix-up as
            // PlaytestLocked had. Both rings advertise edits the path lock refuses.
            bool mode = false;
            try { var st = MainClass.Settings; mode = st != null && st.PlayModeActive; } catch { }
            bool want = MainClass.MasterSwitchOn && (ed.playMode || mode);
            if (!want && !_lockedRing) return;
            _lockedRing = want;
            try { if (ed.floorButtonContainer != null) SetRing(ed.floorButtonContainer, !want); } catch { }
            try { if (ed.floorButtonArbitraryContainer != null) SetRing(ed.floorButtonArbitraryContainer, !want); } catch { }
        }

        private static bool _lockedRing;

        // Alpha + raycast, never SetActive: the editor reads activeSelf to decide what to
        // re-show, and toggling it underneath desyncs its own state.
        private static void SetRing(GameObject go, bool on)
        {
            var cg = go.GetComponent<CanvasGroup>() ?? go.AddComponent<CanvasGroup>();
            float a = on ? 1f : 0f;
            if (cg.alpha != a) cg.alpha = a;
            if (cg.blocksRaycasts != on) cg.blocksRaycasts = on;
        }

        internal static void TickControlsTip()
        {
            if (_controlsTipMissing) return;
            try
            {
                scnEditor ed = null;
                try { ed = scnEditor.instance; } catch { }
                bool active = ed != null && MainClass.Settings != null && MainClass.EditorSuiteOn;
                if (!active && !_hidControlsTip) return; // nothing to do
                var tip = ControlsTip(ed);
                if (tip == null) return;
                if (active) { if (tip.enabled) tip.enabled = false; _hidControlsTip = true; }
                else { tip.enabled = ed != null && ed.playMode; _hidControlsTip = false; } // restore
            }
            catch { }
        }

        // StopMod: re-show the control tip we hid (the ticker won't run to restore it).
        internal static void RestoreControlsTip()
        {
            if (!_hidControlsTip) return;
            try
            {
                var ed = scnEditor.instance;
                var tip = ControlsTip(ed);
                if (tip != null) tip.enabled = ed != null && ed.playMode;
            }
            catch { }
            _hidControlsTip = false;
        }

        // StopMod: un-fade the game's corner HUD (difficulty/speed/no-fail/autoplay/error meter) —
        // Edit mode fades them per-frame, so a disable mid-fade would otherwise leave them at
        // alpha 0 and break the vanilla UI (and other mods) until a scene reload.
        internal static void DisposeEditorMode()
        {
            _cornersFaded = false;
            _cornerCooldown = 0;
            scnEditor ed = null;
            try { ed = scnEditor.instance; } catch { }
            try { FadeCorners(ed, false, false); } catch { }
            _playBtnHidden = false; _playBtnCooldown = 0;
            HidePlayButtons(ed, false);
        }

        /* PLAY MODE — the playtest preset. Autoplay off and no-fail on (both optional), and the whole
           Sapphire UI hidden except pitch (that part is free: MainClass.EditorSuiteOn turns
           false while this is active, and every module already gates on it).

           Asserted on EDGES, not every frame: switching the mode on, and starting a playtest.
           Holding autoplay off every frame would fight the game's own keys, and a charter who
           deliberately flips autoplay mid-run should keep it. */
        private static bool _wasPlayActive, _wasPlayPlaying;

        internal static void TickPlayMode()
        {
            var s = MainClass.Settings;
            scnEditor ed = null;
            try { ed = scnEditor.instance; } catch { }
            bool active = false, playing = false;
            try { active = s != null && s.PlayModeActive; } catch { }
            try { playing = ed != null && ed.playMode; } catch { }

            bool assert = active && (!_wasPlayActive || (playing && !_wasPlayPlaying));
            // Same condition as the patches in Patches.cs: with Sapphire switched off, play mode
            // must not reach into the game's lock either.
            bool lockOn = active && MainClass.MasterSwitchOn;
            SyncEditLock(ed, lockOn, lockOn && !_wasLockOn, !lockOn && _wasLockOn);
            _wasLockOn = lockOn;
            _wasPlayActive = active;
            _wasPlayPlaying = playing;
            if (!assert) return;

            if (s.PlayModeAutoplayOff) { try { RDC.auto = false; } catch { } }
            if (!s.PlayModeNoFail) return;
            try
            {
                // Both: GCS is the setting the run starts from, the controller flag is the live
                // run (the editor's own N shortcut writes the controller, not GCS).
                GCS.useNoFail = true;
                var c = scrController.instance;
                if (c != null) c.noFail = true;
            }
            catch { }
        }

        /* Play mode is for PLAYING, so it borrows the game's own "Lock path" rather than guarding
           edits one method at a time. That lock is read by CreateFloorWithCharOrAngle,
           DeleteFloor, both Delete*Selection, RotateFloor, event add/remove, decoration drags and
           the undoable editor actions' Execute — far more than the handful of methods Sapphire
           patches — and every Sapphire tool already checks it. The game's own lock button shows
           the state, so nothing is locked without saying so.

           The charter's own lock setting is remembered on the way in and put back on the way
           out, so leaving play mode never unlocks a path they had locked themselves. While the
           mode is on the lock is re-asserted if something clears it, which a level load does.

           The placement rings are hidden by TickPlaytestLock, which already did it for a
           playtest run. */
        private static bool _lockBeforePlay, _wasLockOn;

        private static void SyncEditLock(scnEditor ed, bool active, bool entered, bool left)
        {
            if (ed == null) return;
            try
            {
                if (entered) _lockBeforePlay = ed.lockPathEditing;
                if (active && !ed.lockPathEditing) ed.LockPathEditing(true);
                else if (left && ed.lockPathEditing != _lockBeforePlay) ed.LockPathEditing(_lockBeforePlay);
            }
            catch { }
        }

        internal static void TickEditorMode()
        {
            if (MuteWanted() != _muteApplied) { _muteApplied = MuteWanted(); ApplyHitsoundMute(); }

            bool playing = false;
            scnEditor ed = null;
            bool active = false;
            try
            {
                ed = scnEditor.instance;
                playing = ed != null && ed.playMode;
                var s = MainClass.Settings;
                active = ed != null && s != null && MainClass.EditorSuiteOn && s.EditorModeActive;
                if (playing && !_wasEditorPlay && active && s.EditorModeAutoplay)
                    RDC.auto = true;
            }
            catch { }
            _wasEditorPlay = playing;
            SetTopazSuppress(active);
            if (PrismBridge.Available) PrismBridge.ClaimHud(active);

            /* The mode cluster carries difficulty / no-fail / autoplay itself and sits in the
               same screen corner as the game's icons, so the icons are both redundant and
               overlapping — drop them whenever the cluster is up, not just in editor mode. */
            bool hud = active;
            try { hud = active || EditorEvents.ModeClusterVisible; } catch { }
            if (hud)
            {
                // Re-assert periodically: the editor recreates these on scene reloads.
                if (--_cornerCooldown <= 0)
                {
                    _cornerCooldown = 30;
                    FadeCorners(ed, true, active);
                }
                _cornersFaded = true;
            }
            else if (_cornersFaded)
            {
                _cornersFaded = false;
                _cornerCooldown = 0;
                FadeCorners(ed, false, false);
            }

            /* The game's round play and rewind buttons sit on Sapphire's transport row and do
               what it does (Space still plays): gone whenever Sapphire is on, edit or play mode. */
            if (ed != null && MainClass.MasterSwitchOn)
            {
                if (--_playBtnCooldown <= 0) { _playBtnCooldown = 30; HidePlayButtons(ed, true); }
                _playBtnHidden = true;
            }
            else if (_playBtnHidden)
            {
                _playBtnHidden = false;
                _playBtnCooldown = 0;
                HidePlayButtons(ed, false);
            }
        }

        private static bool _playBtnHidden;
        private static int _playBtnCooldown;

        private static void HidePlayButtons(scnEditor ed, bool hide)
        {
            if (ed == null) return;
            try { FadeCorner(ed.playPause, hide); } catch { }
            try { FadeCorner(ed.rewind, hide); } catch { }
        }

        // ── hitsound mute ─────────────────────────────────────────────────
        /* Muted at the mixer ("HitsoundsVolume", the param scrController.UpdateVolumeFromPersistence
           drives), so the game's saved volume never changes and a crash can't leave it at 0.
           scrController.Start re-applies the saved volume; a postfix re-mutes after it. */
        internal static bool HitsoundsMuted
        {
            get { try { return MainClass.Settings != null && MainClass.Settings.HitsoundsMuted; } catch { return false; } }
        }

        internal static void ToggleHitsounds()
        {
            var s = MainClass.Settings;
            if (s == null) return;
            s.HitsoundsMuted = !s.HitsoundsMuted;
            ApplyHitsoundMute();
            try
            {
                var ed = scnEditor.instance;
                if (ed != null) ed.ShowNotification(Loc.T(s.HitsoundsMuted ? "Hitsounds off" : "Hitsounds on"), null, 1.25f);
            }
            catch { }
        }

        // Edit <-> play: the two are exclusive, so one flip sets both (mode chip and its hotkey).
        internal static void TogglePlayMode()
        {
            try
            {
                var s = MainClass.Settings;
                if (s == null) return;
                bool toPlay = !s.PlayModeEnabled;
                s.PlayModeEnabled = toPlay;
                s.EditorModeEnabled = !toPlay;
                UI.UICore.OnSettingsChanged?.Invoke();
                var ed = scnEditor.instance;
                if (ed != null) ed.ShowNotification(Loc.T(toPlay ? "Play mode" : "Edit mode"), null, 1.25f);
            }
            catch { }
        }

        private static bool? _muteApplied;

        /* Editor only (the master switch follows too): a real level keeps its hitsounds. The master
           switch, not EditorSuiteOn: Play mode turns that off, yet keeps the hitsound chip. */
        internal static bool MuteWanted()
        {
            if (!HitsoundsMuted || !MainClass.MasterSwitchOn) return false;
            try { return scnEditor.instance != null; } catch { return false; }
        }

        // StopMod: hand the mixer back to the saved volume.
        internal static void ReleaseHitsoundMute()
        {
            if (_muteApplied != true) return;
            _muteApplied = null;
            try { RDUtils.SetMixerVolume("HitsoundsVolume", Persistence.hitSoundVolume / 10f); } catch { }
        }

        internal static void ApplyHitsoundMute()
        {
            try
            {
                bool mute = MuteWanted();
                RDUtils.SetMixerVolume("HitsoundsVolume", mute ? 0f : Persistence.hitSoundVolume / 10f);
            }
            catch (System.Exception ex) { SapphireLog.Log("Tweaks: hitsound mute failed: " + ex.Message); }
        }

        // fadeMeter is separate: the hit error meter is worth keeping while play-testing,
        // so only editor mode drops it.
        private static void FadeCorners(scnEditor ed, bool fade, bool fadeMeter)
        {
            if (ed != null)
            {
                try { FadeCorner(ed.editorDifficultySelector, fade); } catch { }
                try { FadeCorner(ed.speedIndicator, fade); } catch { }
                try { FadeCorner(ed.buttonNoFail, fade); } catch { }
                /* The autoplay icon's own CanvasGroup, not Image.enabled: Topaz writes .enabled
                   on its own timer, and which write lands last before render shifted with
                   Update order (an in-game reload brought the blink back). Nothing else
                   touches this group. */
                try { FadeCorner(ed.autoImage, fade); } catch { }
                try { FadeCorner(ed.buttonAuto, fade); } catch { }
            }
            // Play-test HUD: difficulty/no-fail/autoplay icon containers + hit error meter.
            try
            {
                var uic = scrUIController.instance;
                if (uic != null)
                {
                    FadeCorner(uic.difficultyContainer, fade);
                    FadeCorner(uic.modifiersContainer, fade);
                }
            }
            catch { }
            try
            {
                var c = scrController.instance;
                if (c != null && c.errorMeter != null) FadeCorner(c.errorMeter, fadeMeter);
            }
            catch { }
        }

        private static void FadeCorner(Component c, bool fade)
        {
            if (c == null) return;
            var cg = c.GetComponent<CanvasGroup>();
            if (cg == null)
            {
                if (!fade) return;
                cg = c.gameObject.AddComponent<CanvasGroup>();
            }
            float a = fade ? 0f : 1f;
            if (cg.alpha != a) { cg.alpha = a; cg.blocksRaycasts = !fade; }
        }

        // ── Editor: selected tile angle readout ────────────────────────────
        // Small own-canvas text near the top of the editor showing the angle of the last
        // selected tile (angleLength → degrees; 180° = straight).

        private static GameObject _angleGo;
        private static TextMeshProUGUI _angleText;
        private static Canvas _angleCanvas;

        /* Screen px the readout and the event chips under it sit lowered by: eased toward the edge
           of an open toolbar submenu (the readout's anchor 0.93 is 7% down), back to 0 when it closes. */
        internal static float AngleDropPx { get; private set; }

        private static void TickAngleDrop()
        {
            float target = Mathf.Max(0f, EditorToolbar.SubmenuBottomPx() + 8f - Screen.height * 0.07f);
            float d = UI.UiAnim.Enabled
                ? Mathf.Lerp(AngleDropPx, target, 1f - Mathf.Exp(-Time.unscaledDeltaTime * 3f / UI.UiAnim.Sec))
                : target;
            AngleDropPx = Mathf.Abs(d - target) < 0.5f ? target : d;
        }

        internal static void TickTileAngle()
        {
            TickAngleDrop();
            var s = MainClass.Settings;
            scnEditor ed = null;
            bool want = false;
            try
            {
                if (s != null && MainClass.EditorSuiteOn && s.EditorTileAngle)
                {
                    ed = scnEditor.instance;
                    want = ed != null && !ed.playMode
                        && ed.selectedFloors != null && ed.selectedFloors.Count > 0;
                }
            }
            catch { want = false; }

            if (!want)
            {
                if (_angleGo != null && _angleGo.activeSelf) _angleGo.SetActive(false);
                return;
            }
            if (_angleGo == null) BuildAngleDisplay();
            if (!_angleGo.activeSelf) _angleGo.SetActive(true);

            if (_angleText != null && _angleCanvas != null)
            {
                // 6 lower than the box top: the smaller text sits nearer the event chips under it.
                float y = -AngleDropPx / Mathf.Max(0.01f, _angleCanvas.scaleFactor) - 6f;
                var rt = _angleText.rectTransform;
                if (!Mathf.Approximately(rt.anchoredPosition.y, y)) rt.anchoredPosition = new Vector2(0f, y);
            }

            var fl = ed.selectedFloors[ed.selectedFloors.Count - 1];
            if (fl == null) return;
            // The readout walks the chart from its start: at once for another selection, else a few
            // times a second, which is soon enough to follow an edit.
            int sel = ed.selectedFloors.Count * 397 ^ fl.GetInstanceID();
            if (sel == _angleSel && Time.unscaledTime < _angleNext) return;
            _angleSel = sel; _angleNext = Time.unscaledTime + 0.15f;
            float deg = (float)(fl.angleLength * Mathf.Rad2Deg);
            int count = ed.selectedFloors.Count;
            // Total swept angle over the selection — the number you actually want when checking
            // that a run adds up to a full turn. Summed here, not cached per floor: the selection
            // is small and this only runs when the readout's inputs changed.
            float sum = deg;
            if (count > 1)
            {
                sum = 0f;
                foreach (var f in ed.selectedFloors)
                    if (f != null) sum += (float)(f.angleLength * Mathf.Rad2Deg);
            }
            double levelBpm = 100.0;
            try { var ld0 = scnGame.instance != null ? scnGame.instance.levelData : null; if (ld0 != null && ld0.bpm > 1f) levelBpm = ld0.bpm; }
            catch { }
            int upTo = -1;
            foreach (var f in ed.selectedFloors) if (f != null && f.seqID > upTo) upTo = f.seqID;
            bool based = WalkBase(ed.floors, levelBpm, upTo);
            // The note each sweep plays in the detected base tempo, not the tile's own BPM.
            float noteDeg = based ? BaseDeg(fl, levelBpm) : deg, noteSum = noteDeg;
            if (based && count > 1)
            {
                noteSum = 0f;
                foreach (var f in ed.selectedFloors) if (f != null) noteSum += BaseDeg(f, levelBpm);
            }
            /* The tile's own pulse (speed × level bpm) and the rate it is actually hit at
               (pulse × 180/angle), both read off the floor itself. The timeline's per-tile table
               is missing while the timeline is off and stale right after an angle edit, and its
               fallback (the level bpm for both) read 60° at 100 BPM as "100 eff BPM".
               A midspin sweeps no angle, so it gets no rate. */
            string eff = "";
            try
            {
                if (s.EditorEffectiveBpm && deg > 0.01f)
                {
                    var ld = scnGame.instance != null ? scnGame.instance.levelData : null;
                    double bpm = (ld != null && ld.bpm > 1f ? ld.bpm : 100.0) * fl.speed;
                    double hit = bpm * System.Math.PI / fl.angleLength;
                    if (bpm > 0.0 && hit > 0.0 && hit < 1e6) eff = " " + string.Format(Loc.T("at {0} BPM ({1} eff BPM)"), bpm.ToString("0.#"), hit.ToString("0.#"));
                }
            }
            catch { }
            /* Where this tile's sweep starts on the base-tempo beat grid: its hit, plus its own pause
               and hold, which come before the sweep. The game's entryBeat can't serve: it counts
               180° units at each tile's own speed and leaves holds out. The remainder is quoted in
               degrees at this tile's speed, i.e. the angle that lands the next tile on the beat. */
            if (s.EditorBeatGap && based && fl.seqID >= 1)
            {
                int i = fl.seqID;
                double tileBpm = levelBpm * fl.speed;
                double beat, gap;
                if (_walkMap != null)
                {
                    // On the map's grid: the next beat's time, quoted at this tile's speed.
                    double tS = fl.entryTime + _walkShift + (fl.extraBeats + 2.0 * fl.holdLength) * 60.0 / tileBpm;
                    beat = _walkMap.BeatAt(tS) - _walkB1;
                    gap = 180.0 * tileBpm / 60.0 * (_walkMap.TimeAt(System.Math.Ceiling(beat) + _walkB1) - tS);
                }
                else
                {
                    beat = _beat[i] + (fl.extraBeats + 2.0 * fl.holdLength) * _base[i] / tileBpm;
                    gap = (1.0 - (beat - System.Math.Floor(beat))) * 180.0 * tileBpm / _base[i];
                }
                double frac = beat - System.Math.Floor(beat);
                eff += frac < 1e-4 || frac > 1.0 - 1e-4 ? "  ·  " + Loc.T("on beat")
                    : "  ·  " + string.Format(Loc.T("{0}° to next beat"), gap.ToString("0.##"));
            }
            if (_angleText != null && (!Mathf.Approximately(deg, _lastAngleDeg)
                                       || count != _lastAngleCount
                                       || !Mathf.Approximately(sum, _lastAngleSum)
                                       || eff != _lastEff
                                       || !Mathf.Approximately(noteDeg, _lastNoteDeg)
                                       || !Mathf.Approximately(noteSum, _lastNoteSum)))
            {
                _lastAngleDeg = deg; _lastAngleCount = count; _lastAngleSum = sum; _lastEff = eff;
                _lastNoteDeg = noteDeg; _lastNoteSum = noteSum;
                string head = string.Format(Loc.T("Angle {0}°"), deg.ToString("0.##")) + Note(noteDeg) + eff;
                _angleText.text = count > 1
                    ? head + $"  ·  Σ {sum:0.##}°{Note(noteSum)}  " + string.Format(Loc.T("({0} tiles)"), count)
                    : head;
            }
        }

        /* The note a sweep plays in the base tempo (180° there = one beat = ♩): dotted values get a
           dot, triplets a ³. Glyphs come from SapphireSymbols (Misc Symbols block). */
        private static readonly float[] NoteDeg = { 270f, 180f, 135f, 120f, 90f, 60f, 45f, 30f };
        // Triplets: a raised "3" at 70%; the font's ³ (U+00B3) drew too small to read.
        private const string Three = "<size=70%><voffset=0.45em>3</voffset></size>";
        private static readonly string[] NoteGlyph = { "\u2669.", "\u2669", "\u266A.", "\u2669" + Three, "\u266A", "\u266A" + Three, "\u266C", "\u266C" + Three };

        private static string Note(float deg)
        {
            for (int i = 0; i < NoteDeg.Length; i++)
                if (Mathf.Abs(deg - NoteDeg[i]) < 0.05f) return " " + NoteGlyph[i];
            return "";
        }

        /* The base tempo, read off the chart the way Chart Analysis reads it: a speed change that
           is a power of two or a magic-shape ratio keeps the base (a subdivision, not new music),
           anything else moves it by that ratio folded into the octave. It starts at the level BPM
           folded into the band charters write a base in (AudioAnalysis.ToBand, 80-300); then each
           such stretch takes the octave it spends the most time in (BaseTempo.Octaves), so a slow
           intro charted at half time doesn't halve the whole chart. _beat[i] counts base beats from
           tile 1's hit to tile i's, through every sweep, pause and hold at its own speed, so speed
           sections, pauses and holds all move the grid as they move the song. Walked again only when
           the game has rebuilt the floors (LevelStamp). */
        private static double[] _base = new double[0], _beat = new double[0], _raw = new double[0], _bpm = new double[0], _secs = new double[0];
        private static int[] _seg = new int[0];

        // Bumped by every MakeLevel and ApplyEventsToFloors, the only editor-time writers of a floor's speed, angle, pause and hold.
        internal static int LevelStamp;
        private static int _walkStamp = -1;     // the LevelStamp _base and _beat hold every floor for; -1 none
        private static double _walkBpm;
        private static scrFloor _walkFirst;

        // Pass 1 + octave vote over every floor into _bpm/_secs/_raw/_seg; the octave per segment.
        private static int[] BasePass(System.Collections.Generic.List<scrFloor> floors, double levelBpm)
        {
            int n = floors.Count;
            _walkStamp = -1;
            if (_raw.Length != n)
            {
                _base = new double[n]; _beat = new double[n]; _raw = new double[n];
                _bpm = new double[n]; _secs = new double[n]; _seg = new int[n];
            }
            float prev = 0f;
            for (int i = 0; i < n; i++)
            {
                var f = floors[i];
                float sp = f != null && f.speed > 0f ? f.speed : (prev > 0f ? prev : 1f);
                prev = sp;
                _bpm[i] = levelBpm * sp;
                _secs[i] = i >= 1 && f != null ? (f.angleLength / System.Math.PI + f.extraBeats + 2.0 * f.holdLength) * 60.0 / _bpm[i] : 0.0;
            }
            int segs = BaseTempo.Raw(_bpm, _secs, r => EditorChartAnalysis.KeepsBase((float)r),
                r => EditorChartAnalysis.FoldRatio((float)r), b => AudioAnalysis.ToBand((float)b), _raw, _seg);
            return BaseTempo.Octaves(_bpm, _secs, _seg, _raw, segs);
        }

        // The level's tempo map, when the readout follows one (feature on, the main level).
        private static TempoMap _walkMap;
        private static double _walkShift, _walkB1;

        private static TempoMap ReadoutMap()
        {
            var s = MainClass.Settings;
            if (s == null || !s.FeatTempoMap || MultitrackSwap.Active) return null;
            try { return TempoMapStore.Get(scnEditor.instance); } catch { return null; }
        }

        private static bool WalkBase(System.Collections.Generic.List<scrFloor> floors, double levelBpm, int upTo)
        {
            _walkMap = null;
            try
            {
                if (floors == null || levelBpm <= 0.0 || upTo < 0 || upTo >= floors.Count) return false;
                var map = ReadoutMap();
                if (map != null) return WalkMap(floors, map, upTo);
                if (_walkStamp == LevelStamp && _walkBpm == levelBpm && _base.Length == floors.Count
                    && ReferenceEquals(_walkFirst, floors[0])) return _base[upTo] > 0.0;
                var oct = BasePass(floors, levelBpm);
                double beat = 0.0;
                for (int i = 0; i < floors.Count; i++)
                {
                    _base[i] = AudioAnalysis.ToBand((float)(_raw[i] * System.Math.Pow(2, oct[_seg[i]])));
                    _beat[i] = beat;
                    beat += _secs[i] * _base[i] / 60.0;
                }
                _walkStamp = LevelStamp; _walkBpm = levelBpm; _walkFirst = floors[0];
                return _base[upTo] > 0.0;
            }
            catch { return false; }
        }

        /* With a map the base is the map's BPM at each tile's song time and the beat counts the map's
           beats from tile 1's hit, so the grid is the song's, not one read off the speeds. */
        private static bool WalkMap(System.Collections.Generic.List<scrFloor> floors, TempoMap map, int upTo)
        {
            int n = floors.Count;
            if (_base.Length != n) { _base = new double[n]; _beat = new double[n]; }
            var ld = scnGame.instance != null ? scnGame.instance.levelData : null;
            if (ld == null) return false;
            _walkShift = AudioAnalysis.SongShift(ld);
            _walkB1 = map.BeatAt(floors[System.Math.Min(1, n - 1)].entryTime + _walkShift);
            _walkStamp = -1;
            // Only the selection is read back, and each lookup walks the map.
            foreach (var f in scnEditor.instance.selectedFloors)
                if (f != null && f.seqID < n) _base[f.seqID] = map.BpmAt(f.entryTime + _walkShift);
            _walkMap = map;
            return _base[upTo] > 0.0;
        }

        /* The chart's base per floor WITHOUT the readout's band fold: a 222 -> 440 accel stays 440
           instead of folding back to 220 past 315. For the tempo map (build, apply, analysis).
           bpm = each floor's own tempo, secs = time on it, seg = its tempo segment. */
        internal static bool LiteralBase(System.Collections.Generic.List<scrFloor> floors, double levelBpm,
            out double[] bpm, out double[] secs, out double[] lit, out int[] seg)
        {
            bpm = secs = lit = null; seg = null;
            try
            {
                if (floors == null || floors.Count == 0 || levelBpm <= 0.0) return false;
                var oct = BasePass(floors, levelBpm);
                int n = floors.Count;
                bpm = (double[])_bpm.Clone(); secs = (double[])_secs.Clone(); seg = (int[])_seg.Clone();
                lit = new double[n];
                for (int i = 0; i < n; i++) lit[i] = _raw[i] * System.Math.Pow(2, oct[_seg[i]]);
                return true;
            }
            catch { return false; }
        }

        // A tile's sweep as the angle it would be at the base tempo (same duration).
        private static float BaseDeg(scrFloor f, double levelBpm)
        {
            double tileBpm = levelBpm * f.speed;
            return tileBpm > 0.0 ? (float)(f.angleLength * Mathf.Rad2Deg * _base[f.seqID] / tileBpm) : 0f;
        }

        private static float _lastAngleDeg = float.NaN;
        private static float _lastAngleSum = float.NaN;
        private static float _lastNoteDeg = float.NaN, _lastNoteSum = float.NaN;
        private static string _lastEff = null;
        private static int _lastAngleCount = -1, _angleSel;
        private static float _angleNext;

        private static void BuildAngleDisplay()
        {
            _angleGo = new GameObject("SapphireTileAngle", typeof(RectTransform));
            Object.DontDestroyOnLoad(_angleGo);
            var canvas = _angleCanvas = _angleGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 900;
            global::Sapphire.UI.Theme.Overlays.Attach(_angleGo);

            var txtGo = new GameObject("Text", typeof(RectTransform));
            txtGo.transform.SetParent(_angleGo.transform, false);
            var rect = (RectTransform)txtGo.transform;
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.93f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.sizeDelta = new Vector2(700f, 40f);
            _angleText = txtGo.AddComponent<TextMeshProUGUI>();
            _angleText.font = UI.Theme.TmpFont;
            _angleText.fontSize = 18;   // a readout, not a title: the level is what the screen is for
            _angleText.color = Color.white;
            _angleText.alignment = TextAlignmentOptions.Center;
            _angleText.enableWordWrapping = false;
            _angleText.overflowMode = TextOverflowModes.Overflow;
            _angleText.raycastTarget = false;
            var sh = txtGo.AddComponent<TmpShadow>();
            sh.OffsetPx = new Vector2(2f, -2f);
            sh.Apply();
        }

        internal static void DisposeTileAngle()
        {
            if (_angleGo != null) Object.Destroy(_angleGo);
            _angleGo = null;
            _angleText = null;
            _angleCanvas = null;
        }
    }
}
