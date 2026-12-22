using System;
using System.Globalization;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Sapphire.UI;

namespace Sapphire
{
    /* Sapphire top tool toolbar (After-Effects style): a compact strip of editor tools
       docked top-centre. Tools so far:
         • Circular path — a magicshape/pseudo-circle generator (dialog form).
         • Free angle    — switches the game's floor buttons into arbitrary-angle input.
       Tiles are created through the game's OWN primitives (CreateFloorWithCharOrAngle /
       CreateArbitraryMidspin geometry) so undo, path rebuild and the .adofai format come
       for free. A whole generated run is wrapped in one SaveStateScope: the game's
       `changingState` counter nests, so the batch collapses to a single undo step. */
    internal static class EditorToolbar
    {
        private static GameObject _canvasGo;
        private static RectTransform _canvasRect;
        private static GameObject _barGo;
        private static RoundedRectGraphic _barBg;
        private static GameObject _dialogGo;
        private static bool _freeAngleTool;
        private static RoundedRectGraphic _freeAngleCellBg;
        private static System.Reflection.FieldInfo _freeAngleModeField;
        // free-angle session: revert the live visual preview if the user exits without committing.
        private static bool _faActive;
        private static bool _faClicked;
        // pseudo tool click arbitration (see TickPseudoTool).
        private static int _selPrevFrame = -1;   // single selection at the end of last frame
        private static bool _pendingConvert;     // a click is waiting for the game to resolve it
        private static int _preClickSel = -1;    // selection just before the pending click
        private static Vector3 _clickWorld;      // world point of the pending click

        // Predicate the freeAngleMode transpiler calls in place of Input.GetMouseButton(1):
        // free-angle placement is driven by right-Alt (or the toolbar tool) when the tile
        // tools are enabled; otherwise it falls back to the real right button (vanilla).
        internal static bool FreeAngleActive()
        {
            try
            {
                var s = MainClass.Settings;
                // Master switch off = pure vanilla (EditorTileActions is force-true now,
                // so it can't gate this on its own anymore).
                if (s == null || !s.EditorTileActions || !MainClass.EditorSuiteOn)
                    return Input.GetMouseButton(1);
                if (!(_freeAngleTool || Input.GetKey(KeyCode.LeftAlt))) return false;
                // While the cursor is over Sapphire UI, stand down — this frame-delays
                // freeAngleMode to false before a click on the UI can place a tile on exit.
                if (PointerOverSapphireUI()) return false;
                // An Alt+click on a tile picks it (EditorPicks), not commits an angle toward it.
                if (EditorPicks.ClaimsClick(scnEditor.instance) != null) return false;
                return true;
            }
            catch { return Input.GetMouseButton(1); }
        }

        // The arbitrary-angle sentinel char the editor itself passes for float floors
        // (GetAngleFromFloorCharDirectionWithCheck returns false for it, so the passed
        // angle is used verbatim). '!' (AngleMidspin) + angle 999 makes a midspin.
        private const char ArbitraryChar = (char)163;
        private const float MidspinAngle = 999f;

        // dialog state
        private static TMP_InputField _fPerRound, _fInterval, _fPseudoAngle; // star fields
        private static TMP_InputField _fDegrees, _fTileCount;                // circle fields
        private static TMP_InputField _fPairs, _fSpacing;                    // pseudo-circle fields
        private static bool _pcOtherWay;
        // A pseudo circle ending the level leaves its exit gap's radius in effect: the first tile
        // appended after its last tile (seq) gets the old radius back (AfterFloorInserted).
        private static int _radiusRestoreAt = -1;
        private static float _radiusRestoreScale;
        // Pseudo-circle values outlive a rebuild of the dialog (switching shape keeps them).
        private static string _pcPerRound = "16", _pcPairs = "16", _pcAngle = "22.5", _pcSpacing = "200";
        private static TMP_InputField _fPseudoBatchInterval;                 // multi-tile pseudo
        private static int _pseudoBatchStyle;   // 0 = Upwards, 1 = Sideways, 2 = Flat
        private static int _pseudoSidewaysVariant; // 0 = up staircase, 1 = inline, 2 = downwards
        private static int _pseudoBatchTileCount;  // remembered so the dialog can rebuild in place
        private static string _pseudoBatchIntervalStr = "4"; // survives a rebuild
        private static bool _wasPlayMode; // swallow the ESC that exited play mode
        private static long _lastMultiSig;       // dedups the auto-opened batch dialog
        private const int KindCircle = 0, KindStar = 1, KindPseudoCircle = 2;
        private static int _circleKind = KindStar;   // the Curved path dialog's Shape picker
        private static bool _midspinPseudos;
        private static bool _keepBpm = true;
        private static bool _innerAngle;         // Reverse: pseudos point inward vs outward

        // pseudo tool
        private static bool _pseudoTool;
        private static int _pseudoN = 2;
        internal static int PseudoKeys => _pseudoN;                 // also the tile menu's stack presses
        private static RoundedRectGraphic _pseudoCellBg;
        private static RoundedRectGraphic _cameraCellBg;   // camera-path overlay toggle (passive)
        private static RoundedRectGraphic _shapeLibCellBg; // shape library panel toggle (passive)
        private static GameObject _cameraMenuGo;           // camera submenu (Play all)
        /* Submenu motion. These are persistent objects toggled with SetActive, so the animation
           needs a clock — Tick already runs every frame, which is the one it gets. */
        private static float _pseudoMenuAnim = 1f, _cameraMenuAnim = 1f;
        private static bool _pseudoMenuWant, _cameraMenuWant;
        private static GameObject _pseudoMenuGo;
        private static readonly string[] PseudoAngles = { "1", "15", "22.5", "30", "90" };
        private static TMP_InputField _fPseudoN;         // key count (Keys box)
        private static double _pseudoTapAngle = 30.0;   // first number in the Angle box
        internal static double PseudoTapAngle => _pseudoTapAngle;   // also the flip / keep spacing
        /* What a click on the selected tile does. Flip (grace: the rest of the chart turns round) and
           Keep (stack: nothing after moves) split the tile's own beat; Insert and Midspin add hits
           after it; Along path splits every tile into itself and a pseudo, keeping its timing (ChordInsert.Along). */
        private const int PkFlip = 0, PkKeep = 1, PkInsert = 2, PkMidspin = 3, PkAlong = 4;
        private static readonly string[] PseudoKindNames = { "Flip direction", "Keep direction", "Insert", "Midspin", "Along path" };
        private static int _pseudoKind = PkInsert;
        private static bool PseudoMidspin => _pseudoKind == PkMidspin;
        private static readonly RoundedRectGraphic[] _pseudoKindBgs = new RoundedRectGraphic[5];
        private static ChordMath.AlongTwirls _alongTwirls = ChordMath.AlongTwirls.All;   // Along path: Twirls in each pair
        private static bool _alongFirst;                 // Along path: a Twirl on the run's first tile too
        /* Which side of the run the pseudo opens to, on screen (a vertical run's left counts as up).
           The tile's own spin decides its natural side; the other side gets Twirls (ChordInsert). */
        private static bool _pseudoUp = true;
        private static readonly string[] PseudoSideNames = { "Upwards", "Downwards" };
        private static readonly RoundedRectGraphic[] _pseudoSideBgs = new RoundedRectGraphic[2];
        private static TMP_InputField _fPseudoTap;               // Angle box: one number = tap gap, a list = per-tap angles
        private static string _pseudoAngleText = "30";
        private static bool _pseudoCustomAngles;                 // the Angle box holds a list

        // Selected-tool preview (top-right). Other modules (e.g. the event palette) set ExternalTool
        // to show their active tool here; the built-in tools take precedence when on.
        internal static string ExternalTool;
        private static GameObject _toolLabelGo;
        private static TextMeshProUGUI _toolLabelText;

        // Event palette tool: a LevelEventType (as int, −1 = none). RIGHT-click rapid-stamps the tile
        // under the cursor; LEFT-click uses the single-click pseudo guard (a click that moves the
        // selection just navigates; only a re-click on the already-selected tile stamps).
        private static int _eventTool = -1;
        private static bool _evtPending;
        private static int _evtPreSel = -1;    // selection before the pending left-click
        private static int _evtPrevSel = -1;   // selection at the end of the previous frame
        private static Vector3 _evtClickWorld;

        internal static void Tick()
        {
            TickSubmenus();
            var s = MainClass.Settings;
            scnEditor ed = null;
            bool want = false;
            try
            {
                ed = scnEditor.instance;
                // the toolbar hosts BOTH Sapphire tools and the MSM/MH cells — show it if
                // either tool category is on; the mod cells inside gate on FeatToolsMods
                want = ed != null && !ed.playMode && s != null && MainClass.EditorSuiteOn
                       && (s.FeatToolsSapphire || s.FeatToolsMods);
            }
            catch { }
            if (!want)
            {
                // Play mode (or both tool sets off) takes the toolbar and its key tick down, but the
                // mode key is the way back out and must still answer.
                try
                {
                    if (ed != null && s != null && MainClass.MasterSwitchOn && (s.PlayModeActive || !ed.playMode)
                        && !ed.userIsEditingAnInputField && Keybinds.Down(Bind.ModeToggle))
                        Tweaks.TogglePlayMode();
                }
                catch { }
                try { _wasPlayMode = ed != null && ed.playMode; } catch { }
                if (_canvasGo != null && _canvasGo.activeSelf) { _canvasGo.SetActive(false); CloseDialog(); }
                return;
            }
            // rebuild if either tool category toggled (adds/removes the Sapphire or MSM/MH cells)
            bool modsNow = s.FeatToolsMods;
            bool sapNow = s.FeatToolsSapphire;
            if (_canvasGo != null && (modsNow != _builtWithMods || sapNow != _builtWithSapphire)) { Dispose(); }
            if (_canvasGo == null) { _builtWithMods = modsNow; _builtWithSapphire = sapNow; Build(); }
            if (!_canvasGo.activeSelf) _canvasGo.SetActive(true);

            // In the top band the bar is just its cells, flush with the band (same 42 height);
            // without the band (file chip off) it keeps its own plate below the screen edge.
            bool band = EditorChrome.BandShown;
            var plate = band ? Color.clear : UI.Theme.Panel;
            if (_barBg != null && _barBg.color != plate) { _barBg.color = plate; _barBg.BorderWidth = band ? 0f : 1f; }
            if (_barGo != null)
            {
                var brt = (RectTransform)_barGo.transform;
                float by = band ? 0f : -10f;
                if (!Mathf.Approximately(brt.anchoredPosition.y, by)) brt.anchoredPosition = new Vector2(0f, by);
            }

            // ESC deselects an active tool (and closes the dialog) — but the ESC that exits
            // play mode must not leak here, or every armed tool dies on returning to edit.
            bool justLeftPlay = _wasPlayMode;
            _wasPlayMode = false;
            if (Input.GetKeyDown(KeyCode.Escape) && !justLeftPlay
                && !EditorEventPanel.SwallowsEsc && !UI.ConfirmBox.OwnsKeys && !EditorChrome.OwnsEsc)
            {
                if (_dialogGo != null) CloseDialog();
                if (_freeAngleTool) DeactivateFreeAngle();
                if (_pseudoTool) DeactivatePseudo();
                if (_eventTool >= 0) ClearEventTool();
                if (_inspectorTool) DeactivateInspector();
                if (_zipTool) DeactivateZip();
                if (EditorCameraPath.IsOn) DeactivateCamera();
            }

            TickFreeAngle(ed);
            if (_pseudoTool) TickPseudoTool(ed);
            if (_eventTool >= 0) TickEventTool(ed);
            if (_inspectorTool) TickInspectorTool(ed);
            if (_zipTool) TickZipTool(ed);
            TickToolHotkeys(ed);
            TickToolSwap(ed);
            TickToolLabel();
            // reflect quick-chart mode toggled elsewhere (settings page) — cheap, only on change
            if (s.FeatQuickChart != _qcShown) { _qcShown = s.FeatQuickChart; SyncQuickChartHighlight(); }
        }

        // ── quick tool switching + the quick-chart mode key (all rebindable — see Keybinds) ──

        private static int _lastToolSeen, _prevTool, _savedTool;

        // tool identity: 0 none · 1 free angle · 2 pseudo · 3 camera · 4 inspector · 5 zip ·
        // 100+type = event tool (the type survives the round-trip)
        private static int CurrentToolId() =>
            _freeAngleTool ? 1 : _pseudoTool ? 2 : EditorCameraPath.IsOn ? 3
            : _inspectorTool ? 4 : _zipTool ? 5 : _eventTool >= 0 ? 100 + _eventTool : 0;

        private static void TickToolSwap(scnEditor ed)
        {
            int cur = CurrentToolId();
            if (cur != _lastToolSeen)
            {
                if (_lastToolSeen != 0) _prevTool = _lastToolSeen;
                _lastToolSeen = cur;
            }

            bool typing = false;
            try
            {
                typing = ed.userIsEditingAnInputField;
                if (!typing)
                {
                    var es = EventSystem.current;
                    var sel = es != null ? es.currentSelectedGameObject : null;
                    typing = sel != null && (sel.GetComponent<TMP_InputField>() != null
                                          || sel.GetComponent<InputField>() != null);
                }
            }
            catch { }
            if (typing) return;
            if (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)
                || Input.GetKey(KeyCode.LeftCommand) || Input.GetKey(KeyCode.RightCommand)) return;

            // Quick chart is a MODE, not a tool — its key rides here (rather than in
            // EditorQuickChart.Tick, which returns early while the mode is off) so it can turn
            // the mode back on. Same typing/chord guards as the tool swaps above.
            if (Keybinds.Down(Bind.QuickChart)) { ToggleQuickChart(); return; }
            if (Keybinds.Down(Bind.HzTool)) { EditorHzTool.Toggle(); return; }
            if (Keybinds.Down(Bind.HitsoundToggle)) { Tweaks.ToggleHitsounds(); return; }
            if (Keybinds.Down(Bind.ModeToggle)) { Tweaks.TogglePlayMode(); return; }

            // Default , / . are bare keys unbound in the game (only Ctrl+,/. rotate floors, and
            // ctrl already returned above) — no keybind suppression needed. Down() matches Shift
            // as part of the bind, so save-to-slot and use-slot can share a key.
            if (Keybinds.Down(Bind.ToolPrev))
            {
                if (_prevTool != 0) ActivateTool(_prevTool);
            }
            else if (Keybinds.Down(Bind.ToolSlotSave))
            {
                _savedTool = cur;
                SapphireLog.Log(cur != 0 ? "Tool slot saved" : "Tool slot cleared");
            }
            else if (Keybinds.Down(Bind.ToolSlot))
            {
                if (_savedTool != 0) ActivateTool(_savedTool);
            }
        }

        private static void ActivateTool(int id)
        {
            if (id == CurrentToolId()) return;
            switch (id)
            {
                case 1: ToggleFreeAngle(); break;
                case 2: TogglePseudo(); break;
                case 3: ToggleCameraPath(); break;
                case 4: ToggleInspector(); break;
                case 5: ToggleZip(); break;
                default:
                    if (id >= 100)
                    {
                        int type = id - 100;
                        string name;
                        try { name = ((ADOFAI.LevelEventType)type).ToString(); } catch { name = "event " + type; }
                        SelectEventTool(type, name);
                    }
                    break;
            }
        }

        // Free-angle preview is purely visual: while freeAngleMode is on the game only calls
        // FloorRenderer.SetAngle on the selected tile (+ next) and shifts startPos — angleData is
        // never touched, and nothing redraws when you leave the mode without committing. So on
        // exit (no left-click commit) we rebuild the path from the real data to drop the preview.
        private static void TickFreeAngle(scnEditor ed)
        {
            bool active = false;
            try
            {
                var s = MainClass.Settings;
                if (s != null && s.EditorTileActions
                    && (_freeAngleTool || Input.GetKey(KeyCode.LeftAlt))
                    && !PointerOverSapphireUI() && ed.SelectionIsSingle() && EditorPicks.ClaimsClick(ed) == null)
                    active = true;
            }
            catch { }

            if (active)
            {
                if (!_faActive) { _faClicked = false; EditorKeyHints.Used("Alt"); }   // rising edge
                if (Input.GetMouseButtonDown(0)) _faClicked = true; // committed a placement
            }
            else if (_faActive && !_faClicked)                      // exited without committing
            {
                try { ed.RemakePath(true, true); } catch { }
            }
            _faActive = active;
        }

        // Left-click a tile to convert it. The key count comes from the submenu only: binding
        // it to the digits trapped the user in the tool, since digits also switch tools.
        // Lowest edge of an open submenu, in screen px from the top (0 = none): the tile-angle
        // readout moves below it instead of sitting under the menu.
        internal static float SubmenuBottomPx()
        {
            return Mathf.Max(BottomPx(_pseudoMenuGo), Mathf.Max(BottomPx(_zipMenuGo), BottomPx(_cameraMenuGo)));
        }
        private static readonly Vector3[] _corners = new Vector3[4];
        private static float BottomPx(GameObject go)
        {
            if (go == null || !go.activeInHierarchy) return 0f;
            ((RectTransform)go.transform).GetWorldCorners(_corners);   // overlay canvas: world = screen px
            return Screen.height - _corners[0].y;
        }

        private static void TickPseudoTool(scnEditor ed)
        {
            int selCount = 0;
            try { selCount = ed.selectedFloors != null ? ed.selectedFloors.Count : 0; } catch { }

            TickAlongGhost(ed);
            bool batchOpen = _dialogGo != null && _dialogGo.name == "PseudoBatchDialog";
            if (selCount > 1)
            {
                /* Multiple tiles → the batch dialog, on Enter or the tile menu's Pseudos… (it used to
                   pop up on every new multi-selection). While it is open it follows the selection. */
                long sig = MultiSelSignature(ed);
                if (batchOpen && sig != _lastMultiSig) { _lastMultiSig = sig; _pseudoBatchTileCount = selCount; RebuildPseudoBatchDialog(); }
                else if (_dialogGo == null && (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)) && !Typing(ed))
                {
                    _lastMultiSig = sig;
                    OpenPseudoBatchDialog(selCount);
                }
                _selPrevFrame = -1;
                _pendingConvert = false;
            }
            else
            {
                if (batchOpen) CloseDialog();   // the range it was for is gone
                _lastMultiSig = 0;

                // Convert only the ALREADY-selected tile — a click that moves the selection to a
                // different tile just navigates. We can't tell which happened until the game has
                // processed the click, so a click is resolved on the NEXT frame: if the selection
                // is unchanged (and the click landed on that tile), it was a re-click → convert.
                int curSel = -1;
                try { if (ed.SelectionIsSingle()) curSel = ed.selectedFloors[0].seqID; } catch { }

                if (_pendingConvert)
                {
                    _pendingConvert = false;
                    if (curSel >= 0 && curSel == _preClickSel)
                    {
                        scrFloor tile = null;
                        try { tile = ed.selectedFloors[0]; } catch { }
                        if (tile != null && NearClick(tile, _clickWorld))
                            ApplyPseudoKind(ed, tile);
                    }
                }

                if (Input.GetMouseButtonDown(0) && _dialogGo == null && !PointerOverSapphireUI())
                {
                    _pendingConvert = true;
                    _preClickSel = _selPrevFrame;      // selection from before this click
                    _clickWorld = ClickWorld(ed);
                }
                _selPrevFrame = curSel;
            }
        }

        // Tile menu's Pseudos…: the pseudo tool with its batch dialog on the current selection.
        internal static void OpenPseudoForSelection()
        {
            var ed = scnEditor.instance;
            int n = 0;
            try { n = ed.selectedFloors.Count; } catch { }
            if (n < 2) return;
            if (!_pseudoTool) TogglePseudo();
            CloseDialog();
            _lastMultiSig = MultiSelSignature(ed);
            OpenPseudoBatchDialog(n);
        }

        private static bool Typing(scnEditor ed)
        {
            try
            {
                if (ed.userIsEditingAnInputField) return true;
                var go = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
                return go != null && (go.GetComponent<TMP_InputField>() != null || go.GetComponent<InputField>() != null);
            }
            catch { return false; }
        }

        /* Along path's ghost: while its dialog is up, translucent tiles show the run it would make
           with the current angle, layout and selection, plus a few tiles after it. */
        private const string AlongGhostOwner = "along";
        private static long _alongGhostSig = long.MinValue;
        private static void TickAlongGhost(scnEditor ed)
        {
            bool want = _pseudoKind == PkAlong && _dialogGo != null && _dialogGo.name == "PseudoBatchDialog";
            if (!want) { if (_alongGhostSig != long.MinValue) { GhostPreview.Release(AlongGhostOwner); _alongGhostSig = long.MinValue; } return; }
            long sig = MultiSelSignature(ed);
            sig = sig * 31 + _pseudoTapAngle.GetHashCode();
            sig = sig * 31 + (int)_alongTwirls * 2 + (_alongFirst ? 1 : 0);
            try { sig = sig * 31 + ed.levelData.angleData.Count; } catch { }
            if (sig == _alongGhostSig && GhostPreview.OwnedBy(AlongGhostOwner)) return;
            _alongGhostSig = sig;
            var seqs = new System.Collections.Generic.List<int>();
            try { foreach (var f in ed.selectedFloors) if (f != null) seqs.Add(f.seqID); } catch { }
            System.Collections.Generic.List<GhostStep> steps = null;
            int anchor = -1;
            try { steps = ChordInsert.AlongGhost(ed, seqs, _pseudoTapAngle, _alongTwirls, _alongFirst, out anchor); } catch { }
            if (steps == null || anchor < 0) { GhostPreview.Release(AlongGhostOwner); return; }
            GhostPreview.Show(AlongGhostOwner, ed, anchor, steps);
        }

        internal static void Dispose()
        {
            CloseDialog();
            if (_canvasGo != null) UnityEngine.Object.Destroy(_canvasGo);
            _canvasGo = null; _canvasRect = null; _barGo = null; _barBg = null; _dialogGo = null; _hzCellBg = null;
            _fPerRound = _fInterval = _fPseudoAngle = null; _freeAngleCellBg = null;
            _pseudoCellBg = null; _cameraCellBg = null; _quickChartCellBg = null; _cameraMenuGo = null; _cameraGapsBg = null; _pseudoMenuGo = null;
            _pseudoMenuAnim = _cameraMenuAnim = 1f; _pseudoMenuWant = _cameraMenuWant = false;
            _fPseudoTap = null; _fPseudoN = null;
            _toolLabelGo = null; _toolLabelText = null; _tipGo = null; _tipText = null;
            _zipMenuGo = null; _zipCellBg = null; _fZipBeats = null; _magicCellBg = null; _trackCellBg = null; _decoCellBg = null;
            _shapeLibCellBg = null;
            for (int i = 0; i < _zipBtnBgs.Length; i++) _zipBtnBgs[i] = null;
            for (int i = 0; i < _pseudoKindBgs.Length; i++) _pseudoKindBgs[i] = null;
            _pseudoSideBgs[0] = _pseudoSideBgs[1] = null;
        }

        // ── construction ────────────────────────────────────────────────────

        private static void Build()
        {
            _canvasGo = new GameObject("SapphireToolbar", typeof(RectTransform));
            UnityEngine.Object.DontDestroyOnLoad(_canvasGo);
            var canvas = _canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 953; // toolbar + its submenus stay above floating windows
            global::Sapphire.UI.Theme.Overlays.Attach(_canvasGo);
            _canvasGo.AddComponent<GraphicRaycaster>();
            _canvasRect = (RectTransform)_canvasGo.transform;

            const float cell = 32f, gap = 4f, pad = 5f, groupGap = 13f; // extra px between groups, a hairline in it
            bool mods = _builtWithMods;      // MSM/MH cells present this build?
            bool sap = _builtWithSapphire;   // Sapphire's native tool cells present this build?
            _barGo = new GameObject("ToolBar", typeof(RectTransform));
            _barGo.transform.SetParent(_canvasGo.transform, false);
            var r = (RectTransform)_barGo.transform;
            r.anchorMin = r.anchorMax = new Vector2(0.5f, 1f);
            r.pivot = new Vector2(0.5f, 1f);
            r.anchoredPosition = new Vector2(0f, -10f);
            var bg = _barGo.AddComponent<RoundedRectGraphic>();
            _barBg = bg;
            bg.Radius = UI.Theme.Corner;   // flatter, Adobe-suite look
            bg.color = UI.Theme.Panel;     // Tick clears it while the top band is behind the bar
            bg.BorderWidth = 1f;
            bg.BorderColor = UI.Theme.PanelBorder;
            bg.raycastTarget = true; // toolbar swallows clicks under it

            // Grouped by function: build [Sapphire] + magic → generate [track/deco] → events →
            // view. Sapphire cells gate on FeatToolsSapphire, MSM/MH on FeatToolsMods; each cell
            // advances cx (gap within a group, gap+groupGap across a group boundary), and the bar
            // width is taken from the final right edge so any subset lays out tightly.
            float cx = pad;
            int prevGroup = -1;
            Func<int, string, string, string, Action, RoundedRectGraphic> Place =
                (group, name, tip, icon, click) =>
                {
                    if (prevGroup != -1)
                    {
                        bool cross = group != prevGroup;
                        if (cross) GroupLine(cx + (gap + groupGap) * .5f, cell);
                        cx += gap + (cross ? groupGap : 0f);
                    }
                    var cbg = MakeToolCell(name, tip, cx, cell, icon, click);
                    cx += cell;
                    prevGroup = group;
                    return cbg;
                };

            if (sap)
            {
                Keyed(Place(0, "ToolCircle", Loc.T("Circular path"), "tool_circle", OpenDialog), () => Digit("1"));
                _freeAngleCellBg = Place(0, "ToolFreeAngle", Loc.T("Free angle"), "tool_angle", ToggleFreeAngle);
                Keyed(_freeAngleCellBg, () => { var d = Digit("2"); return (d != null ? d + "  ·  " : "") + Loc.T("Hold Alt"); });
                _pseudoCellBg = Place(0, "ToolPseudo", Loc.T("Pseudo"), "tool_pseudo", TogglePseudo);
                Keyed(_pseudoCellBg, () => Digit("3"));
                _zipCellBg = Place(0, "ToolZip", Loc.T("Zip"), "tool_zip", ToggleZip);
                Keyed(_zipCellBg, () => Digit("4"));
                _shapeLibCellBg = Place(0, "ToolShapeLib", Loc.T("Shape library"), "tool_shape", EditorShapeLibrary.Toggle);
            }
            if (mods)
            {
                _magicCellBg = Place(0, "ToolMagic", Loc.T("Magic shape (multiply / create / rotate)"), "tool_magic", EditorMagicShape.Toggle);
                Keyed(_magicCellBg, () => Digit("5"));
                _trackCellBg = Place(1, "ToolTrack", Loc.T("Track tools (fades / explode / copies / generate)"), "tool_track", EditorTrackTools.Toggle);
                Keyed(_trackCellBg, () => Digit("6"));
                _decoCellBg = Place(1, "ToolDeco", Loc.T("Deco tools (flipbook / video / 3D / lyrics)"), "tool_deco", EditorDecoTools.Toggle);
                Keyed(_decoCellBg, () => Digit("7"));
            }
            if (sap)
            {
                _inspCellBg = Place(2, "ToolInspector", Loc.T("Inspector (copy tile events)"), "tool_dropper", ToggleInspector);
                Keyed(_inspCellBg, () => Digit("8"));
                _cameraCellBg = Place(3, "ToolCamera", Loc.T("Camera path"), "tool_camera", ToggleCameraPath);
                Keyed(_cameraCellBg, () => Digit("9"));
                Keyed(Place(3, "ToolVfx", Loc.T("VFX preview (ESC exits)"), "tool_vfx", EditorVfxPreview.Toggle), () => Digit("0"));
                _hzCellBg = Place(4, "ToolHz", Loc.T("Hz tool"), "tool_hz", EditorHzTool.Toggle);
                Keyed(_hzCellBg, () => Keybinds.Label(Bind.HzTool));
                // Its many keys get a hover card (they used to fill the key-hint card); the line
                // under the bar would be one name only.
                _quickChartCellBg = Place(4, "ToolQuickChart", null, "tool_quick", ToggleQuickChart);
                UI.HoverTip.Attach(_quickChartCellBg.gameObject, EditorKeyHints.QuickChartTip);
            }
            r.sizeDelta = new Vector2(cx + pad, cell + pad * 2f);
            SyncInspectorHighlight();
            SyncZipHighlight();
            SyncMagicShapeHighlight();
            SyncTrackToolsHighlight();
            SyncDecoToolsHighlight();
            SyncFreeAngleHighlight();
            SyncPseudoHighlight();
            SyncCameraHighlight();
            SyncQuickChartHighlight();
            SyncShapeLibHighlight();
            SyncHzHighlight();
            BuildToolLabel();
            BuildToolTip();
            if (sap && _pseudoTool) ShowPseudoMenu();
        }

        // With NO tile selected (and no tool owning digits), number keys pick the nth toolbar
        // tool. With a tile selected the digits belong to the event dock instead (EditorChrome).
        private static void TickToolHotkeys(scnEditor ed)
        {
            // Everything below is GetKeyDown, which can only fire on a frame where a key went
            // down — so one gate skips ten ICalls plus the input-field guard's GetComponents.
            if (!Input.anyKeyDown) return;
            var st = MainClass.Settings;
            if (st != null && st.RemoveToolbarShortcuts) return;
            try
            {
                if (ed.selectedFloors != null && ed.selectedFloors.Count > 0) return;
            }
            catch { return; }
            if (UI.FieldNav.Typing) return;
            // Ctrl/Cmd+0 resets the panel scale (UICore.TickScaleKeys), not the VFX preview.
            if (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)
                || Input.GetKey(KeyCode.LeftCommand) || Input.GetKey(KeyCode.RightCommand)) return;
            if (_builtWithSapphire && Input.GetKeyDown(KeyCode.Alpha1)) OpenDialog();
            else if (_builtWithSapphire && Input.GetKeyDown(KeyCode.Alpha2)) ToggleFreeAngle();
            else if (_builtWithSapphire && Input.GetKeyDown(KeyCode.Alpha3)) TogglePseudo();
            else if (_builtWithSapphire && Input.GetKeyDown(KeyCode.Alpha4)) ToggleZip();
            else if (_builtWithMods && Input.GetKeyDown(KeyCode.Alpha5)) EditorMagicShape.Toggle();
            else if (_builtWithMods && Input.GetKeyDown(KeyCode.Alpha6)) EditorTrackTools.Toggle();
            else if (_builtWithMods && Input.GetKeyDown(KeyCode.Alpha7)) EditorDecoTools.Toggle();
            else if (_builtWithSapphire && Input.GetKeyDown(KeyCode.Alpha8)) ToggleInspector();
            else if (_builtWithSapphire && Input.GetKeyDown(KeyCode.Alpha9)) ToggleCameraPath();
            else if (_builtWithSapphire && Input.GetKeyDown(KeyCode.Alpha0)) EditorVfxPreview.Toggle();
        }

        // Small hover-hint text just below the toolbar (Adobe-style).
        private static GameObject _tipGo;
        private static TextMeshProUGUI _tipText;

        private static void BuildToolTip()
        {
            _tipGo = new GameObject("ToolTip", typeof(RectTransform));
            _tipGo.transform.SetParent(_canvasGo.transform, false);
            var r = (RectTransform)_tipGo.transform;
            r.anchorMin = r.anchorMax = new Vector2(0.5f, 1f);
            r.pivot = new Vector2(0.5f, 1f);
            r.anchoredPosition = new Vector2(0f, -64f); // just under the bar
            r.sizeDelta = new Vector2(320f, 16f);
            _tipText = UIBuilder.Tmp(_tipGo, "", 11.5f, TextAnchor.MiddleCenter, Theme.TextMuted);
            _tipText.raycastTarget = false;
            _tipText.enableWordWrapping = false;   // name + key on one line, never cut
            _tipGo.SetActive(false);
        }

        private static void ShowToolTip(string tip)
        {
            if (_tipGo == null || _tipText == null) return;
            _tipText.text = tip;
            UI.UiAnim.Open(_tipGo, UI.UiAnim.Kind.Fade);
        }

        private static void HideToolTip()
        {
            UI.UiAnim.Close(_tipGo, false, false);
        }

        // Top-right "selected tool" chip. Hidden when no tool is active.
        private static void BuildToolLabel()
        {
            _toolLabelGo = new GameObject("ToolLabel", typeof(RectTransform));
            _toolLabelGo.transform.SetParent(_canvasGo.transform, false);
            var r = (RectTransform)_toolLabelGo.transform;
            r.anchorMin = r.anchorMax = new Vector2(1f, 1f);
            r.pivot = new Vector2(1f, 1f);
            // In the top band, left of the power button.
            r.anchoredPosition = new Vector2(-EditorMasterSwitch.RightUsed - 8f, -EditorMasterSwitch.Top);
            r.sizeDelta = new Vector2(150f, 30f);
            var bg = _toolLabelGo.AddComponent<RoundedRectGraphic>();
            bg.Radius = UI.Theme.Corner;
            bg.color = UI.Theme.Panel;
            bg.BorderWidth = 1f;
            bg.BorderColor = UI.Theme.Accent;
            bg.raycastTarget = false;
            var txtGo = new GameObject("Text", typeof(RectTransform));
            txtGo.transform.SetParent(_toolLabelGo.transform, false);
            var tr = (RectTransform)txtGo.transform;
            tr.anchorMin = Vector2.zero; tr.anchorMax = Vector2.one;
            tr.offsetMin = new Vector2(10f, 0f); tr.offsetMax = new Vector2(-10f, 0f);
            _toolLabelText = UIBuilder.Tmp(txtGo, "", 13f, TextAnchor.MiddleCenter, Theme.Text);
            // (help "?" button removed — redundant next to the tool name)
            _toolLabelGo.SetActive(false);
        }

        // "?" button, top-right corner beside the tool label → opens the instruction manual
        // (a placeholder popup for now; the real manual content comes later).
        private static void BuildHelpButton()
        {
            // Sits just LEFT of the tool label (a child, so it shows/hides + moves with it).
            var go = new GameObject("Help", typeof(RectTransform));
            go.transform.SetParent(_toolLabelGo.transform, false);
            var r = (RectTransform)go.transform;
            r.anchorMin = r.anchorMax = new Vector2(0f, 0.5f);
            r.pivot = new Vector2(1f, 0.5f);
            r.anchoredPosition = new Vector2(-6f, 0f);
            r.sizeDelta = new Vector2(24f, 24f);
            var bg = go.AddComponent<RoundedRectGraphic>();
            bg.Radius = 12f;
            bg.color = UI.Theme.Panel;
            bg.BorderWidth = 1f;
            bg.BorderColor = UI.Theme.PanelBorder;
            bg.raycastTarget = true;
            var glyphGo = new GameObject("G", typeof(RectTransform));
            glyphGo.transform.SetParent(go.transform, false);
            var gr = (RectTransform)glyphGo.transform;
            gr.anchorMin = Vector2.zero; gr.anchorMax = Vector2.one;
            gr.offsetMin = Vector2.zero; gr.offsetMax = Vector2.zero;
            var g = UIBuilder.Tmp(glyphGo, "?", 13f, TextAnchor.MiddleCenter, Theme.Text);
            g.raycastTarget = false;
            var hov = go.AddComponent<CellHover>();
            hov.Bg = bg; hov.Base = bg.color; hov.Tip = Loc.T("Instruction manual");
            UI.ClickHandler.Attach(go, EditorHelp.Toggle);
        }

        // Reflect the active tool (built-in tools win; else whatever ExternalTool a palette set).
        private static void TickToolLabel()
        {
            if (_toolLabelGo == null) return;
            string tool = _pseudoTool ? Loc.T("Pseudo") + " · " + Loc.T(PseudoKindNames[_pseudoKind])
                                         + " " + _pseudoN + "k " + (_pseudoUp ? "\u25B2" : "\u25BC")
                        : _zipTool ? Loc.T("Zip") + " · " + _zipN + "k"
                        : _freeAngleTool ? Loc.T("Free angle")
                        : _inspectorTool ? (_inspEvents.Count > 0
                            ? Loc.T("Inspector") + " · " + _inspEvents.Count + " ev" : Loc.T("Inspector · pick a tile"))
                        : ExternalTool;
            bool show = !string.IsNullOrEmpty(tool);
            if (_toolLabelGo.activeSelf != show) _toolLabelGo.SetActive(show);
            if (show && _toolLabelText != null && _toolLabelText.text != tool)
            {
                _toolLabelText.text = tool;
                float w = Mathf.Max(90f, _toolLabelText.preferredWidth + 24f);
                ((RectTransform)_toolLabelGo.transform).sizeDelta = new Vector2(w, 30f);
            }
        }

        // Stable GO names ("ToolZip" …) — EditorHelp topics key off them, so reordering
        // the bar never breaks the docs. x is laid out by the caller (group gaps).
        // The hairline between two tool groups, centred in the gap.
        private static void GroupLine(float x, float cell)
        {
            var go = new GameObject("GroupLine", typeof(RectTransform));
            go.transform.SetParent(_barGo.transform, false);
            var r = (RectTransform)go.transform;
            r.anchorMin = r.anchorMax = r.pivot = new Vector2(0f, 0.5f);
            r.anchoredPosition = new Vector2(Mathf.Round(x), 0f);
            r.sizeDelta = new Vector2(1f, cell - 12f);
            var img = go.AddComponent<Image>();
            img.color = UI.Theme.PanelBorder;
            img.raycastTarget = false;
        }

        private static RoundedRectGraphic MakeToolCell(string name, string tip, float x, float cell,
            string icon, Action onClick)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(_barGo.transform, false);
            var r = (RectTransform)go.transform;
            r.anchorMin = r.anchorMax = new Vector2(0f, 0.5f);
            r.pivot = new Vector2(0f, 0.5f);
            r.anchoredPosition = new Vector2(x, 0f);
            r.sizeDelta = new Vector2(cell, cell);
            var bgc = go.AddComponent<RoundedRectGraphic>();
            bgc.Radius = UI.Theme.Corner;
            bgc.color = UI.Theme.ButtonBg;
            bgc.raycastTarget = true;
            var hover = go.AddComponent<CellHover>();
            hover.Bg = bgc;
            hover.Base = bgc.color;
            hover.Tip = tip;
            UI.PanelKit.Icon(go, icon, IconCol);
            UI.ClickHandler.Attach(go, onClick);
            return bgc;
        }

        private static Color IconCol => UI.Theme.Text;
        private static Color ActiveFill => UI.Theme.Selected;   // the editor's one "on" fill (Theme.ApplyAccent)

        // A cell's shortcut, shown after its name in the hover line (read on hover: rebinds).
        private static void Keyed(RoundedRectGraphic cell, Func<string> key)
        {
            var h = cell != null ? cell.GetComponent<CellHover>() : null;
            if (h != null) h.Key = key;
        }

        // Digit tool keys only while the setting leaves them on (TickToolHotkeys' own gate).
        private static string Digit(string d)
        {
            var st = MainClass.Settings;
            return st != null && st.RemoveToolbarShortcuts ? null : d;
        }

        private static void ToggleCameraPath()
        {
            if (EditorCameraPath.IsOn) { DeactivateCamera(); return; }
            DeactivatePseudo(); DeactivateFreeAngle(); ClearEventTool(); DeactivateInspector(); DeactivateZip();
            EditorCameraPath.Toggle();
            SyncCameraHighlight();
            ShowCameraMenu();
        }

        private static void DeactivateCamera()
        {
            if (EditorCameraPath.IsOn) EditorCameraPath.Toggle();
            SyncCameraHighlight();
            _cameraMenuWant = false;
        }

        // VFX preview entry point: hide-everything must not leave a click-owning tool armed.
        internal static void DeactivateAllTools()
        {
            DeactivatePseudo(); DeactivateFreeAngle(); ClearEventTool();
            DeactivateInspector(); DeactivateZip(); DeactivateCamera();
        }

        // Camera submenu: sits beside the toolbar (the pseudo submenu owns the space below it).
        // ▶ Play all runs the whole keyframe sequence; "Gaps" makes it wait out the real beat
        // gaps between events (time-accurate) instead of playing back-to-back; "Audio" plays the
        // song alongside (on by default; it implies Gaps).
        private static RoundedRectGraphic _cameraGapsBg, _cameraAudioBg;

        private static void ShowCameraMenu()
        {
            _cameraMenuWant = true;
            if (_cameraMenuGo != null) { _cameraMenuGo.SetActive(true); SyncCameraGaps(); return; }
            const float pad = 7f, bh = 34f, gap = 5f, playW = 96f, selW = 92f, gapsW = 100f, audioW = 72f;
            _cameraMenuGo = new GameObject("CameraMenu", typeof(RectTransform));
            _cameraMenuGo.transform.SetParent(_canvasGo.transform, false);
            var r = (RectTransform)_cameraMenuGo.transform;
            r.anchorMin = r.anchorMax = new Vector2(0.5f, 1f);
            r.pivot = new Vector2(0.5f, 1f);
            r.anchoredPosition = new Vector2(0f, -64f); // below the bar, like the other submenus
            r.sizeDelta = new Vector2(pad * 2f + playW + gap + selW + gap + gapsW + gap + audioW, bh + pad * 2f);
            var bg = _cameraMenuGo.AddComponent<RoundedRectGraphic>();
            bg.Radius = UI.Theme.Corner;
            bg.color = UI.Theme.Panel;
            bg.BorderWidth = 1f;
            bg.BorderColor = UI.Theme.PanelBorder;
            bg.raycastTarget = true;

            MakeCameraMenuBtn("PlayAll", Loc.T("▶ Play all"), pad, playW, bh, EditorCameraPath.PlayAll);
            MakeCameraMenuBtn("PlaySel", Loc.T("▶ Selected"), pad + playW + gap, selW, bh,
                EditorCameraPath.PlayAllFromSelection);
            _cameraGapsBg = MakeCameraMenuBtn("Gaps", Loc.T("Play Gaps"), pad + playW + gap + selW + gap, gapsW, bh,
                () => { EditorCameraPath.UseGaps = !EditorCameraPath.UseGaps; SyncCameraGaps(); });
            _cameraAudioBg = MakeCameraMenuBtn("Audio", Loc.T("Audio"), pad + playW + gap + selW + gap + gapsW + gap, audioW, bh,
                () => { EditorCameraPath.UseAudio = !EditorCameraPath.UseAudio; SyncCameraGaps(); });
            SyncCameraGaps();
        }

        private static RoundedRectGraphic MakeCameraMenuBtn(string name, string text, float x,
            float w, float h, Action onClick)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(_cameraMenuGo.transform, false);
            var r = (RectTransform)go.transform;
            r.anchorMin = new Vector2(0f, 0.5f); r.anchorMax = new Vector2(0f, 0.5f);
            r.pivot = new Vector2(0f, 0.5f);
            r.anchoredPosition = new Vector2(x, 0f);
            r.sizeDelta = new Vector2(w, h);
            var bg = go.AddComponent<RoundedRectGraphic>();
            bg.Radius = UI.Theme.Corner;
            bg.color = UI.Theme.ButtonBg;
            bg.raycastTarget = true;
            var lblGo = new GameObject("L", typeof(RectTransform));
            lblGo.transform.SetParent(go.transform, false);
            var lr = (RectTransform)lblGo.transform;
            lr.anchorMin = Vector2.zero; lr.anchorMax = Vector2.one;
            lr.offsetMin = Vector2.zero; lr.offsetMax = Vector2.zero;
            var lbl = UIBuilder.Tmp(lblGo, text, 13f, TextAnchor.MiddleCenter, Theme.Text);
            lbl.raycastTarget = false;
            UI.ClickHandler.Attach(go, onClick);
            return bg;
        }

        private static void SyncCameraGaps()
        {
            var on = ActiveFill;
            var off = UI.Theme.ButtonBg;
            if (_cameraGapsBg != null) _cameraGapsBg.color = EditorCameraPath.UseGaps ? on : off;
            if (_cameraAudioBg != null) _cameraAudioBg.color = EditorCameraPath.UseAudio ? on : off;
        }

        // ── quick-chart mode toggle (a mode, not a click-tool: gates EditorQuickChart + hides
        // the timeline via Settings.FeatQuickChart). Cell icon is a plain 'Q' letter.
        private static RoundedRectGraphic _quickChartCellBg;
        private static bool _qcShown;

        private static void ToggleQuickChart()
        {
            var s = MainClass.Settings;
            if (s == null) return;
            s.FeatQuickChart = !s.FeatQuickChart;
            _qcShown = s.FeatQuickChart;
            SyncQuickChartHighlight();
        }

        private static void SyncQuickChartHighlight()
        {
            if (_quickChartCellBg == null) return;
            bool on = false;
            try { var s = MainClass.Settings; on = s != null && s.FeatQuickChart; } catch { }
            var rest = on
                ? ActiveFill
                : UI.Theme.ButtonBg;
            _quickChartCellBg.color = rest;
            var hover = _quickChartCellBg.GetComponent<CellHover>();
            if (hover != null) hover.Base = rest;
        }

        private static void SyncCameraHighlight()
        {
            if (_cameraCellBg == null) return;
            var rest = EditorCameraPath.IsOn
                ? ActiveFill
                : UI.Theme.ButtonBg;
            _cameraCellBg.color = rest;
            var hover = _cameraCellBg.GetComponent<CellHover>();
            if (hover != null) hover.Base = rest;
        }

        private static RoundedRectGraphic _hzCellBg;

        internal static void SyncHzHighlight()
        {
            if (_hzCellBg == null) return;
            var rest = EditorHzTool.IsOpen
                ? ActiveFill
                : UI.Theme.ButtonBg;
            _hzCellBg.color = rest;
            var hover = _hzCellBg.GetComponent<CellHover>();
            if (hover != null) hover.Base = rest;
        }

        internal static void SyncShapeLibHighlight()
        {
            if (_shapeLibCellBg == null) return;
            var rest = EditorShapeLibrary.IsOpen
                ? ActiveFill
                : UI.Theme.ButtonBg;
            _shapeLibCellBg.color = rest;
            var hover = _shapeLibCellBg.GetComponent<CellHover>();
            if (hover != null) hover.Base = rest;
        }

        // ── free-angle tool ─────────────────────────────────────────────────
        // Toggles persistent free-angle mode (equivalent to holding right-Alt): the
        // selected tile follows the mouse and left-click places it — the game's own
        // freeAngleMode, which the transpiler now gates on FreeAngleActive(). Needs the tile
        // tools enabled; without them the transpiler predicate falls back to right-mouse.
        private static void ToggleFreeAngle()
        {
            var s = MainClass.Settings;
            if (s == null || !s.EditorTileActions)
            { SapphireLog.Log("Toolbar: enable 'Right-click tile menu' to use the free-angle tool"); return; }
            if (_freeAngleTool) DeactivateFreeAngle();
            else { DeactivatePseudo(); ClearEventTool(); DeactivateInspector(); DeactivateZip(); DeactivateCamera(); _freeAngleTool = true; SyncFreeAngleHighlight(); } // one tool at a time
        }

        private static void DeactivateFreeAngle()
        {
            _freeAngleTool = false;
            SyncFreeAngleHighlight();
            ForceFreeAngleModeOff(); // so the exit click doesn't place a tile
        }

        // Clear the game's freeAngleMode immediately (runs in the UI click handler, before the
        // editor's HandleMouseActions), so deselecting the tool doesn't drop a tile on the click.
        private static void ForceFreeAngleModeOff()
        {
            try
            {
                var ed = scnEditor.instance;
                if (ed == null) return;
                if (_freeAngleModeField == null)
                    _freeAngleModeField = typeof(scnEditor).GetField("freeAngleMode",
                        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                _freeAngleModeField?.SetValue(ed, false);
            }
            catch { }
        }

        private static void SyncFreeAngleHighlight()
        {
            if (_freeAngleCellBg == null) return;
            var rest = _freeAngleTool
                ? ActiveFill
                : UI.Theme.ButtonBg;
            _freeAngleCellBg.color = rest;
            var hover = _freeAngleCellBg.GetComponent<CellHover>();
            if (hover != null) hover.Base = rest;
        }

        // ── pseudo tool ─────────────────────────────────────────────────────
        // Select the tool, then left-click a tile to convert it into an N-hit pseudo (N
        // chosen in the submenu or with the matching number key). N in {2,3,4,5,6,8,10,12,16}.
        private static void TogglePseudo()
        {
            if (_pseudoTool) DeactivatePseudo();
            else { DeactivateFreeAngle(); ClearEventTool(); DeactivateInspector(); DeactivateZip(); DeactivateCamera(); _pseudoTool = true; SyncPseudoHighlight(); ShowPseudoMenu(); } // one tool at a time
        }

        private static void DeactivatePseudo()
        {
            if (!_pseudoTool) return;
            _pseudoTool = false;
            GhostPreview.Release(AlongGhostOwner); _alongGhostSig = long.MinValue;
            SyncPseudoHighlight();
            HidePseudoMenu();
        }

        // ── zip tool: redirect the path through a run of tiny angles + swirls ─
        // The reserved BuildSwirlRedirect construction (born as a single-click pseudo bug, kept
        // as a feature): REPLACES the clicked tile with K redirecting facings + the swirl rules.
        // Key count / angle / custom charters come from the pseudo submenu (shown while active).
        private static bool _zipTool;
        private static RoundedRectGraphic _zipCellBg;
        private static bool _zipPending;
        private static int _zipPreSel = -1, _zipPrevSel = -1;
        private static Vector3 _zipClickWorld;
        // Zips are 360° TOTAL: charter = 360/N per tile (8k = 45° each). No angle/midspin
        // parameters — key count (min 4) is the only knob.
        private static int _zipN = 8;
        private static double _zipBeats = 2.0;   // total sweep: beats × 180° (2 beats = 360°)
        private static TMP_InputField _fZipBeats;
        private static readonly int[] ZipNumbers = { 4, 5, 6, 8, 10, 12, 16 };
        private static GameObject _zipMenuGo;
        private static readonly RoundedRectGraphic[] _zipBtnBgs = new RoundedRectGraphic[7];

        private static void ToggleZip()
        {
            if (_zipTool) { DeactivateZip(); return; }
            DeactivatePseudo(); DeactivateFreeAngle(); ClearEventTool(); DeactivateInspector(); DeactivateCamera();
            _zipTool = true;
            _zipPending = false; _zipPrevSel = -1;
            SyncZipHighlight();
            ShowZipMenu();
        }

        private static void DeactivateZip()
        {
            if (!_zipTool) return;
            _zipTool = false;
            _zipPending = false;
            SyncZipHighlight();
            UI.UiAnim.Close(_zipMenuGo, false);
        }

        // Minimal submenu: just the key count (zips start at 4k).
        private static void ShowZipMenu()
        {
            if (_zipMenuGo != null) { UI.UiAnim.Open(_zipMenuGo, UI.UiAnim.Kind.Drop); SyncZipMenuHighlight(); return; }
            const float bw = 34f, bgap = 5f, bpad = 7f, bh = 28f, labW = 42f;
            const float beatsLabW = 44f, beatsW = 48f;
            float beatsX = bpad + labW + ZipNumbers.Length * (bw + bgap) - bgap + 12f;
            float width = beatsX + beatsLabW + 4f + beatsW + bpad;

            _zipMenuGo = new GameObject("ZipMenu", typeof(RectTransform));
            _zipMenuGo.transform.SetParent(_canvasGo.transform, false);
            UI.UiAnim.Appear(_zipMenuGo, UI.UiAnim.Kind.Drop);
            var r = (RectTransform)_zipMenuGo.transform;
            r.anchorMin = r.anchorMax = new Vector2(0.5f, 1f);
            r.pivot = new Vector2(0.5f, 1f);
            r.anchoredPosition = new Vector2(0f, -64f);
            r.sizeDelta = new Vector2(width, bh + bpad * 2f);
            var bg = _zipMenuGo.AddComponent<RoundedRectGraphic>();
            bg.Radius = UI.Theme.Corner;
            bg.color = UI.Theme.Panel;
            bg.BorderWidth = 1f;
            bg.BorderColor = UI.Theme.PanelBorder;
            bg.raycastTarget = true;

            var lblGo = new GameObject("Lbl", typeof(RectTransform));
            lblGo.transform.SetParent(_zipMenuGo.transform, false);
            var lr = (RectTransform)lblGo.transform;
            lr.anchorMin = new Vector2(0f, 0.5f); lr.anchorMax = new Vector2(0f, 0.5f);
            lr.pivot = new Vector2(0f, 0.5f);
            lr.anchoredPosition = new Vector2(bpad, 0f);
            lr.sizeDelta = new Vector2(labW, 16f);
            var lbl = UIBuilder.Tmp(lblGo, Loc.T("Keys"), 12f, TextAnchor.MiddleLeft, Theme.TextMuted);
            lbl.raycastTarget = false;

            for (int i = 0; i < ZipNumbers.Length; i++)
            {
                int num = ZipNumbers[i];
                var go = new GameObject("Z" + num, typeof(RectTransform));
                go.transform.SetParent(_zipMenuGo.transform, false);
                var br = (RectTransform)go.transform;
                br.anchorMin = br.anchorMax = new Vector2(0f, 0.5f);
                br.pivot = new Vector2(0f, 0.5f);
                br.anchoredPosition = new Vector2(bpad + labW + i * (bw + bgap), 0f);
                br.sizeDelta = new Vector2(bw, bh);
                var bbg = go.AddComponent<RoundedRectGraphic>();
                bbg.Radius = UI.Theme.Corner;
                bbg.color = UI.Theme.ButtonBg;
                bbg.raycastTarget = true;
                _zipBtnBgs[i] = bbg;
                var tGo = new GameObject("L", typeof(RectTransform));
                tGo.transform.SetParent(go.transform, false);
                var tr = (RectTransform)tGo.transform;
                tr.anchorMin = Vector2.zero; tr.anchorMax = Vector2.one;
                tr.offsetMin = Vector2.zero; tr.offsetMax = Vector2.zero;
                var t = UIBuilder.Tmp(tGo, num.ToString(), 13f, TextAnchor.MiddleCenter, Theme.Text);
                t.raycastTarget = false;
                UI.ClickHandler.Attach(go, () => { _zipN = num; SyncZipMenuHighlight(); });
            }

            // total sweep in beats (2 = 360°)
            var bLblGo = new GameObject("BeatsLbl", typeof(RectTransform));
            bLblGo.transform.SetParent(_zipMenuGo.transform, false);
            var blr = (RectTransform)bLblGo.transform;
            blr.anchorMin = blr.anchorMax = new Vector2(0f, 0.5f);
            blr.pivot = new Vector2(0f, 0.5f);
            blr.anchoredPosition = new Vector2(beatsX, 0f);
            blr.sizeDelta = new Vector2(beatsLabW, 16f);
            var bLbl = UIBuilder.Tmp(bLblGo, Loc.T("Beats"), 12f, TextAnchor.MiddleLeft, Theme.TextMuted);
            bLbl.raycastTarget = false;

            var fGo = new GameObject("BeatsField", typeof(RectTransform));
            fGo.transform.SetParent(_zipMenuGo.transform, false);
            var fr = (RectTransform)fGo.transform;
            fr.anchorMin = fr.anchorMax = new Vector2(0f, 0.5f);
            fr.pivot = new Vector2(0f, 0.5f);
            fr.anchoredPosition = new Vector2(beatsX + beatsLabW + 4f, 0f);
            fr.sizeDelta = new Vector2(beatsW, bh);
            var fbg = fGo.AddComponent<RoundedRectGraphic>();
            fbg.Radius = UI.Theme.Corner;
            fbg.color = UI.Theme.Field;
            fbg.raycastTarget = true;
            var ftGo = new GameObject("Text", typeof(RectTransform));
            ftGo.transform.SetParent(fGo.transform, false);
            var ftr = (RectTransform)ftGo.transform;
            ftr.anchorMin = Vector2.zero; ftr.anchorMax = Vector2.one;
            ftr.offsetMin = new Vector2(6f, 0f); ftr.offsetMax = new Vector2(-6f, 0f);
            var ft = UIBuilder.Tmp(ftGo, "2", 13f, TextAnchor.MiddleCenter, Theme.Text);
            ft.richText = false;
            _fZipBeats = UIBuilder.BuildInputField(fGo, ft);
            UIBuilder.MakeNumericField(_fZipBeats);
            _fZipBeats.text = _zipBeats.ToString("0.##", CultureInfo.InvariantCulture);
            _fZipBeats.onValueChanged.AddListener(t =>
            {
                if (ExprEval.TryParseDouble(t, out var v) && v > 0.0)
                    _zipBeats = v;
            });

            SyncZipMenuHighlight();
        }

        private static void SyncZipMenuHighlight()
        {
            for (int i = 0; i < _zipBtnBgs.Length && i < ZipNumbers.Length; i++)
            {
                if (_zipBtnBgs[i] == null) continue;
                _zipBtnBgs[i].color = ZipNumbers[i] == _zipN
                    ? ActiveFill
                    : UI.Theme.ButtonBg;
            }
        }

        private static void SyncZipHighlight()
        {
            if (_zipCellBg == null) return;
            var rest = _zipTool
                ? ActiveFill
                : UI.Theme.ButtonBg;
            _zipCellBg.color = rest;
            var hover = _zipCellBg.GetComponent<CellHover>();
            if (hover != null) hover.Base = rest;
        }

        private static RoundedRectGraphic _magicCellBg;
        private static bool _builtWithMods = true; // whether the current bar includes MSM/MH cells
        private static bool _builtWithSapphire = true; // whether the current bar includes Sapphire's native tool cells

        internal static void SyncMagicShapeHighlight()
        {
            if (_magicCellBg == null) return;
            var rest = EditorMagicShape.IsOpen
                ? ActiveFill
                : UI.Theme.ButtonBg;
            _magicCellBg.color = rest;
            var hover = _magicCellBg.GetComponent<CellHover>();
            if (hover != null) hover.Base = rest;
        }

        private static RoundedRectGraphic _trackCellBg;

        internal static void SyncTrackToolsHighlight()
        {
            if (_trackCellBg == null) return;
            var rest = EditorTrackTools.IsOpen
                ? ActiveFill
                : UI.Theme.ButtonBg;
            _trackCellBg.color = rest;
            var hover = _trackCellBg.GetComponent<CellHover>();
            if (hover != null) hover.Base = rest;
        }

        private static RoundedRectGraphic _decoCellBg;

        internal static void SyncDecoToolsHighlight()
        {
            if (_decoCellBg == null) return;
            var rest = EditorDecoTools.IsOpen
                ? ActiveFill
                : UI.Theme.ButtonBg;
            _decoCellBg.color = rest;
            var hover = _decoCellBg.GetComponent<CellHover>();
            if (hover != null) hover.Base = rest;
        }

        private static void TickZipTool(scnEditor ed)
        {
            // two-click guard: re-click the selected tile to zip it
            int curSel = -1;
            try { if (ed.SelectionIsSingle()) curSel = ed.selectedFloors[0].seqID; } catch { }
            if (_zipPending)
            {
                _zipPending = false;
                if (curSel >= 0 && curSel == _zipPreSel)
                {
                    scrFloor tile = null;
                    try { tile = ed.selectedFloors[0]; } catch { }
                    if (tile != null && NearClick(tile, _zipClickWorld)) ApplyZip(ed, tile);
                }
            }
            if (Input.GetMouseButtonDown(0) && _dialogGo == null && !PointerOverSapphireUI())
            {
                _zipPending = true;
                _zipPreSel = _zipPrevSel;
                _zipClickWorld = ClickWorld(ed);
            }
            _zipPrevSel = curSel;
        }

        private static void ApplyZip(scnEditor ed, scrFloor tile)
        {
            try
            {
                if (ed.lockPathEditing) { SapphireLog.Log("Zip: path editing locked"); return; }
                int n = Mathf.Max(4, _zipN);
                double total = Mathf.Max(0.1f, (float)_zipBeats) * 180.0; // 2 beats = 360°
                var charters = new double[n];
                for (int k = 0; k < n; k++) charters[k] = total / n;   // default 8k = 45° each
                // BuildSwirlRedirect replaces the tile it gets and turns off the one before it, so
                // hand it the next tile: the zip then leaves the clicked tile, not the one before.
                scrFloor next = null;
                try { var fl = ed.floors; if (tile.seqID + 1 < fl.Count) next = fl[tile.seqID + 1]; } catch { }
                if (next == null) { SapphireLog.Log("Zip: needs a tile after the clicked one"); return; }
                using (new SaveStateScope(ed))
                    BuildSwirlRedirect(ed, next, charters, +1, invertFirstParity: true);
            }
            catch (Exception ex) { SapphireLog.Log("Zip: failed: " + ex.Message); }
        }

        // ── inspector tool: copy one tile's events, paste onto others ───────
        // LEFT re-click on the selected tile = CAPTURE its events (LevelEvent.Copy, public);
        // RIGHT-click any tile = PASTE the captured set, filtered by the copy panel's checked
        // types (the panel doubles as the paste filter while this tool is active).
        private static bool _inspectorTool;
        private static RoundedRectGraphic _inspCellBg;
        private static readonly System.Collections.Generic.List<ADOFAI.LevelEvent> _inspEvents
            = new System.Collections.Generic.List<ADOFAI.LevelEvent>();
        private static int _inspVersion;
        private static bool _inspPending;
        private static int _inspPreSel = -1, _inspPrevSel = -1;
        private static Vector3 _inspClickWorld;

        internal static bool InspectorActive => _inspectorTool;
        internal static int CurrentEventTool => _eventTool;             // -1 = none (selector highlight)

        // ESC is "owned" by the toolbar while any of these are up: it disarms the tool, and the
        // game's own ESC keybinds (deselect floors etc.) must not fire on the same press.
        internal static bool EscDisarmsSomething =>
            _dialogGo != null || _freeAngleTool || _pseudoTool || _eventTool >= 0
            || _inspectorTool || _zipTool || EditorCameraPath.IsOn;
        internal static int InspectorVersion => _inspVersion;

        // The presets menu reads/loads the capture buffer directly.
        internal static System.Collections.Generic.List<ADOFAI.LevelEvent> InspectorBuffer => _inspEvents;

        // Copy actions elsewhere (the event panel's row/group copy) arm the tool for the user, so
        // a captured set is pasteable with the next right-click instead of needing the toolbar.
        internal static void ArmInspector() { if (!_inspectorTool) ToggleInspector(); }

        /* A stock effect rebuilds itself per stamp, so its values follow each tile's own camera
           and track state (StockRelative); a capture or preset pastes the buffer as it is. */
        private static Func<scnEditor, int, System.Collections.Generic.List<ADOFAI.LevelEvent>> _inspBuild;

        internal static void LoadInspectorBuffer(System.Collections.Generic.List<ADOFAI.LevelEvent> evs,
            Func<scnEditor, int, System.Collections.Generic.List<ADOFAI.LevelEvent>> perTile)
        {
            LoadInspectorBuffer(evs);
            _inspBuild = perTile;
        }

        internal static void LoadInspectorBuffer(System.Collections.Generic.List<ADOFAI.LevelEvent> evs)
        {
            _inspBuild = null;
            _inspEvents.Clear();
            if (evs != null) foreach (var e in evs) if (e != null) _inspEvents.Add(e);
            _inspVersion++;
            _evClip = false;   // a capture or preset is the eyedropper's, not Ctrl+V's
        }

        /* The event panel's Copy: same buffer, but pasted with Ctrl+V / the tile menu's Paste
           onto the selected tile(s) instead of arming the eyedropper. It owns paste only while it
           is the LATEST copy — any copy into the game's clipboard afterwards (tiles, Ctrl+C on an
           event) changes the clipboard's stamp and hands paste back to the game, whose paste
           inserts floors rather than adding events. */
        private static bool _evClip;
        private static int _evClipStamp;

        internal static int CopyEventsForPaste(System.Collections.Generic.List<ADOFAI.LevelEvent> list)
        {
            var buf = new System.Collections.Generic.List<ADOFAI.LevelEvent>();
            if (list != null) foreach (var e in list) { try { if (e != null) buf.Add(e.Copy()); } catch { } }
            LoadInspectorBuffer(buf);
            _evClip = buf.Count > 0;
            _evClipStamp = GameClipStamp(scnEditor.instance);
            return buf.Count;
        }

        // Boxed FloorData entries are new objects on every game copy, so identity + count tells
        // whether the game's clipboard changed since ours was taken.
        private static int GameClipStamp(scnEditor ed)
        {
            try
            {
                var c = ed != null ? ed.clipboard : null;
                if (c == null || c.Count == 0) return 0;
                return c.Count * 31 + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(c[0]);
            }
            catch { return 0; }
        }

        // replace = Ctrl+V: the target tiles' own events go first. Otherwise (Ctrl+Shift+V) add on top.
        internal static bool PasteEventClip(scnEditor ed, bool replace)
        {
            if (!_evClip || _inspEvents.Count == 0 || ed == null || !MainClass.EditorSuiteOn) return false;
            if (GameClipStamp(ed) != _evClipStamp) { _evClip = false; return false; }
            var seqs = ed.playMode ? new System.Collections.Generic.List<int>() : EditorPicks.Targets(ed);
            if (seqs.Count == 0) return false;
            PasteEventsOnto(ed, _inspEvents, seqs, replace);
            return true;
        }

        /* Detached copies of `events` onto each floor in `seqs`, one undo step. replace clears
           those floors' own events first. Shared by Ctrl+V / Ctrl+Shift+V and the event tray. */
        internal static int PasteEventsOnto(scnEditor ed, System.Collections.Generic.IList<ADOFAI.LevelEvent> events,
            System.Collections.Generic.IList<int> seqs, bool replace)
        {
            int n = 0;
            if (ed == null || events == null || seqs == null || seqs.Count == 0) return 0;
            try
            {
                using (new SaveStateScope(ed))
                {
                    if (replace)
                    {
                        var set = new System.Collections.Generic.HashSet<int>(seqs);
                        for (int i = ed.events.Count - 1; i >= 0; i--)
                        {
                            var ev = ed.events[i];
                            if (ev != null && set.Contains(ev.floor)) ed.events.RemoveAt(i);
                        }
                    }
                    foreach (int seq in seqs)
                        foreach (var e in events)
                        {
                            if (e == null) continue;
                            var c = e.Copy();
                            c.floor = seq;
                            ed.events.Add(c);
                            n++;
                        }
                    try { ed.ApplyEventsToFloors(); } catch { }
                    try { ed.RemakePath(true, true); } catch { }
                }
            }
            catch (Exception ex) { SapphireLog.Log("EventClip: paste failed: " + ex.Message); }
            try { ed.ShowNotification(Loc.T(replace ? "Events replaced" : "Events pasted") + " · " + n, null, 0f); } catch { }
            return n;
        }

        internal static System.Collections.Generic.List<int> InspectorTypes()
        {
            var set = new System.Collections.Generic.SortedSet<int>();
            foreach (var e in _inspEvents) if (e != null) set.Add((int)e.eventType);
            return new System.Collections.Generic.List<int>(set);
        }

        private static void ToggleInspector()
        {
            if (_inspectorTool) { DeactivateInspector(); return; }
            DeactivatePseudo(); DeactivateFreeAngle(); ClearEventTool(); DeactivateZip(); DeactivateCamera();
            _inspectorTool = true;
            _inspPending = false; _inspPrevSel = -1;
            SyncInspectorHighlight();
        }

        private static void DeactivateInspector()
        {
            _inspectorTool = false;
            _inspPending = false;
            SyncInspectorHighlight();
        }

        private static void SyncInspectorHighlight()
        {
            if (_inspCellBg == null) return;
            var rest = _inspectorTool
                ? ActiveFill
                : UI.Theme.ButtonBg;
            _inspCellBg.color = rest;
            var hover = _inspCellBg.GetComponent<CellHover>();
            if (hover != null) hover.Base = rest;
        }

        private static void TickInspectorTool(scnEditor ed)
        {
            bool gate = _dialogGo == null && !PointerOverSapphireUI();

            // Right-click: paste onto the tile under the cursor.
            if (gate && Input.GetMouseButtonDown(1))
            {
                var floor = FloorUnderCursor(ed);
                if (floor != null) PasteInspector(ed, floor);
            }

            // Left-click with the two-click guard: re-click the selected tile = capture.
            int curSel = -1;
            try { if (ed.SelectionIsSingle()) curSel = ed.selectedFloors[0].seqID; } catch { }
            if (_inspPending)
            {
                _inspPending = false;
                if (curSel >= 0 && curSel == _inspPreSel)
                {
                    scrFloor tile = null;
                    try { tile = ed.selectedFloors[0]; } catch { }
                    if (tile != null && NearClick(tile, _inspClickWorld)) CaptureInspector(ed, tile);
                }
            }
            if (gate && Input.GetMouseButtonDown(0))
            {
                _inspPending = true;
                _inspPreSel = _inspPrevSel;
                _inspClickWorld = ClickWorld(ed);
            }
            _inspPrevSel = curSel;
        }

        private static void CaptureInspector(scnEditor ed, scrFloor tile)
        {
            _inspBuild = null;
            _inspEvents.Clear();
            try
            {
                foreach (var e in ed.events)
                    if (e != null && e.floor == tile.seqID) _inspEvents.Add(e.Copy());
            }
            catch (Exception ex) { SapphireLog.Log("Inspector: capture failed: " + ex.Message); }
            _inspVersion++;
            SapphireLog.Log("Inspector: captured " + _inspEvents.Count + " events from floor " + tile.seqID);
        }

        // On a picked tile: onto every pick, one undo step.
        private static void PasteInspector(scnEditor ed, scrFloor floor)
        {
            if (_inspEvents.Count == 0) return;
            try
            {
                using (new SaveStateScope(ed))
                {
                    int n = 0;
                    foreach (int seq in EditorPicks.Around(floor.seqID))
                    {
                        var src = _inspEvents;
                        if (_inspBuild != null)
                        {
                            try { src = _inspBuild(ed, seq) ?? _inspEvents; }
                            catch (Exception ex) { SapphireLog.Log("Inspector: per-tile build failed: " + ex.Message); }
                        }
                        foreach (var e in src)
                        {
                            if (e == null || !EditorCopyPanel.TypeChecked((int)e.eventType)) continue;
                            var c = e.Copy();
                            c.floor = seq;
                            ed.events.Add(c);
                            n++;
                        }
                    }
                    if (n > 0)
                    {
                        try { ed.ApplyEventsToFloors(); } catch { }
                        try { ed.RemakePath(true, true); } catch { }
                    }
                }
            }
            catch (Exception ex) { SapphireLog.Log("Inspector: paste failed: " + ex.Message); }
        }

        // ── event palette tool ──────────────────────────────────────────────
        internal static int EventTool => _eventTool;
        internal static bool FreeAngleTool => _freeAngleTool;
        // True while any editor tool owns the click (so passive overlays like the copy panel yield).
        internal static bool AnyToolActive => _pseudoTool || _freeAngleTool || _eventTool >= 0 || _inspectorTool || _zipTool || EditorCameraPath.IsOn;
        internal static bool DialogOpen => _dialogGo != null;

        // The event dock (EditorChrome) calls this when a palette event is picked: it becomes the
        // active tool and keeps inserting on each tile you click until another tool/ESC.
        internal static void SelectEventTool(int eventType, string name)
        {
            // ponytail: diagnostic for the Tab-then-digit leak; drop with FieldNav's trace.
            try
            {
                var es = UnityEngine.EventSystems.EventSystem.current;
                var sel = es != null ? es.currentSelectedGameObject : null;
                var caller = new System.Diagnostics.StackTrace(1, false).GetFrame(0)?.GetMethod();
                SapphireLog.Debug("SelectEventTool " + name + " f" + Time.frameCount + " typing=" + UI.FieldNav.Typing
                    + " sel=" + (sel != null ? sel.name : "null") + " via " + (caller != null ? caller.DeclaringType?.Name + "." + caller.Name : "?"));
            }
            catch { }
            DeactivatePseudo();
            DeactivateFreeAngle();
            DeactivateInspector();
            DeactivateZip();
            DeactivateCamera();
            _eventTool = eventType;
            ExternalTool = name;
            _evtPending = false;
        }

        internal static void ClearEventTool()
        {
            if (_eventTool < 0) return;
            _eventTool = -1;
            if (ExternalTool != null) ExternalTool = null;
        }

        private static void TickEventTool(scnEditor ed)
        {
            bool gate = _dialogGo == null && !PointerOverSapphireUI();

            // Right-click: rapid stamp on the tile under the cursor.
            if (gate && Input.GetMouseButtonDown(1))
            {
                scrFloor floor = FloorUnderCursor(ed);
                if (floor != null) StampEvent(ed, floor);
            }

            // Left-click: same guard as the single-click pseudo — a click that MOVES the selection to
            // another tile just navigates; only a re-click on the already-selected tile stamps. We
            // can't tell which until the game has processed the click, so it resolves one frame late.
            int curSel = -1;
            try { if (ed.SelectionIsSingle()) curSel = ed.selectedFloors[0].seqID; } catch { }
            if (_evtPending)
            {
                _evtPending = false;
                if (curSel >= 0 && curSel == _evtPreSel)
                {
                    scrFloor tile = null;
                    try { tile = ed.selectedFloors[0]; } catch { }
                    if (tile != null && NearClick(tile, _evtClickWorld)) StampEvent(ed, tile);
                }
            }
            if (gate && Input.GetMouseButtonDown(0))
            {
                _evtPending = true;
                _evtPreSel = _evtPrevSel;
                _evtClickWorld = ClickWorld(ed);
            }
            _evtPrevSel = curSel;
        }

        // Select the tile, add the event (game's own AddEventAtSelected applies it + draws its
        // indicator). The tile STAYS selected afterwards (user request July 16 — repeated
        // stamping/tweaking on the same tile shouldn't need re-selecting). One undo step.
        // On a picked tile: onto every pick (the picks keep the game's selection clear).
        private static void StampEvent(scnEditor ed, scrFloor floor)
        {
            try
            {
                bool all = EditorPicks.Has(floor.seqID);
                using (new SaveStateScope(ed))
                {
                    foreach (int seq in EditorPicks.Around(floor.seqID))
                    {
                        ed.DeselectFloors();
                        ed.SelectFloor(ed.floors[seq], false);
                        ed.AddEventAtSelected((ADOFAI.LevelEventType)_eventTool);
                    }
                    if (all) ed.DeselectFloors();
                }
                // Select what landed (or the tile's existing one, when the game refused a second).
                ADOFAI.LevelEvent made = null;
                foreach (var e in ed.events)
                    if (e != null && e.floor == floor.seqID && (int)e.eventType == _eventTool) made = e;
                EditorEventPanel.Focus(made);
            }
            catch (Exception ex) { SapphireLog.Log("Event tool: place failed: " + ex.Message); }
        }

        // Enter-key placement: stamp the selected event tool onto the currently selected tile.
        // False when no single tile (or pick) is there to take it.
        internal static bool StampOnSelectedTile()
        {
            if (_eventTool < 0) return false;
            scnEditor ed = null;
            try { ed = scnEditor.instance; } catch { }
            if (ed == null) return false;
            scrFloor tile = null;
            try { tile = EditorPicks.Count > 0 ? ed.floors[EditorPicks.All[0]] : ed.SelectionIsSingle() ? ed.selectedFloors[0] : null; } catch { }
            if (tile != null) StampEvent(ed, tile);
            return tile != null;
        }

        // Nearest floor to the cursor within ~a tile radius. GetFloorAtPosition (Physics2D) doesn't
        // hit editor tiles here, so match the pseudo tool's proven world-distance approach.
        internal static scrFloor FloorUnderCursor(scnEditor ed)
        {
            Vector2 w = ClickWorld(ed);
            scrFloor best = null;
            // Squared throughout: this walks every tile in the level on each right-click, and
            // rapid stamping is the advertised workflow — no reason to pay a sqrt per tile.
            float bestSqr = 0.7f * 0.7f;
            try
            {
                var floors = ed.floors;
                if (floors != null)
                    for (int i = 0; i < floors.Count; i++)
                    {
                        var f = floors[i];
                        if (f == null) continue;
                        float d = ((Vector2)f.transform.position - w).sqrMagnitude;
                        if (d < bestSqr) { bestSqr = d; best = f; }
                    }
            }
            catch { }
            return best;
        }

        private static void SyncPseudoHighlight()
        {
            if (_pseudoCellBg == null) return;
            var rest = _pseudoTool
                ? ActiveFill
                : UI.Theme.ButtonBg;
            _pseudoCellBg.color = rest;
            var hover = _pseudoCellBg.GetComponent<CellHover>();
            if (hover != null) hover.Base = rest;
        }

        private static void TickSubmenus()
        {
            if (_pseudoMenuGo != null
                && !UI.UiAnim.Step(_pseudoMenuGo, _pseudoMenuWant, ref _pseudoMenuAnim, UI.UiAnim.Kind.Drop)
                && _pseudoMenuGo.activeSelf) _pseudoMenuGo.SetActive(false);
            if (_cameraMenuGo != null
                && !UI.UiAnim.Step(_cameraMenuGo, _cameraMenuWant, ref _cameraMenuAnim, UI.UiAnim.Kind.Drop)
                && _cameraMenuGo.activeSelf) _cameraMenuGo.SetActive(false);
        }

        // One row: mode chips · Keys · Angle (one number = tap gap, a list = per-tap angles, ▾ = presets).
        private static void ShowPseudoMenu()
        {
            _pseudoMenuWant = true;
            if (_pseudoMenuGo != null) { _pseudoMenuGo.SetActive(true); SyncPseudoMenuHighlight(); return; }
            const float pad = 7f, bh = 28f, gap = 5f, sect = 14f;

            _pseudoMenuGo = new GameObject("PseudoMenu", typeof(RectTransform));
            _pseudoMenuGo.transform.SetParent(_canvasGo.transform, false);
            var r = (RectTransform)_pseudoMenuGo.transform;
            r.anchorMin = r.anchorMax = new Vector2(0.5f, 1f);
            r.pivot = new Vector2(0.5f, 1f);
            r.anchoredPosition = new Vector2(0f, -64f); // below the tool bar
            var bg = _pseudoMenuGo.AddComponent<RoundedRectGraphic>();
            bg.Radius = UI.Theme.Corner;
            bg.color = UI.Theme.Panel;
            bg.BorderWidth = 1f;
            bg.BorderColor = UI.Theme.PanelBorder;
            bg.raycastTarget = true;

            float x = pad, y = -pad;
            for (int i = 0; i < PseudoKindNames.Length; i++)
            {
                int kind = i;
                _pseudoKindBgs[i] = MakeMiniBtn("Kind" + PseudoKindNames[i], x, y, 0f, bh, Loc.T(PseudoKindNames[i]),
                    () => { _pseudoKind = kind; SyncPseudoMenuHighlight(); });
                x += FitToText(_pseudoKindBgs[i].gameObject, 18f) + gap;
            }

            x += sect - gap;
            for (int i = 0; i < PseudoSideNames.Length; i++)
            {
                bool up = i == 0;
                _pseudoSideBgs[i] = MakeMiniBtn("Side" + i, x, y, 0f, bh, (up ? "\u25B2 " : "\u25BC ") + Loc.T(PseudoSideNames[i]),
                    () => { _pseudoUp = up; SyncPseudoMenuHighlight(); RefreshAlongDialog(); });
                x += FitToText(_pseudoSideBgs[i].gameObject, 18f) + gap;
            }

            x += sect - gap;
            var keysLbl = MakeInlineLabel("LblKeys", x, y, 0f, bh, Loc.T("Keys"));
            x += FitToText(keysLbl.gameObject, 0f) + 5f;
            _fPseudoN = MakeMiniField("PseudoN", x, y, 34f, bh, _pseudoN.ToString(),
                t => { if (ExprEval.TryParseInt(t, out var v) && v >= 2) _pseudoN = v; });
            _fPseudoN.onEndEdit.AddListener(_ => _fPseudoN.SetTextWithoutNotify(_pseudoN.ToString()));
            ScrubLabel.Attach(keysLbl.gameObject, _fPseudoN, true, 2);
            x += 34f + sect;

            var angLbl = MakeInlineLabel("LblAngle", x, y, 0f, bh, Loc.T("Angle"));
            x += FitToText(angLbl.gameObject, 0f) + 5f;
            const float angW = 66f, dropW = 20f;
            _fPseudoTap = MakeMiniField("TapAngle", x, y, angW, bh, _pseudoAngleText, SetPseudoAngleText);
            ScrubLabel.Attach(angLbl.gameObject, _fPseudoTap, false, 30);   // a list has no number to scrub; ScrubLabel leaves it
            float dropX = x + angW + 2f;
            MakeMiniBtn("Presets", dropX, y, dropW, bh, "\u25BE", () =>
                UI.EditorDropdown.Open((RectTransform)_fPseudoTap.transform, PseudoAngles,
                    Array.IndexOf(PseudoAngles, _pseudoAngleText.Trim()),
                    i => _fPseudoTap.text = PseudoAngles[i]));   // onValueChanged parses it

            x = dropX + dropW + pad;
            r.sizeDelta = new Vector2(x, pad * 2f + bh);
            SyncPseudoMenuHighlight();
        }

        // Width a chip or label to its text (Korean labels run wider than English); returns it.
        private static float FitToText(GameObject go, float extra)
        {
            var t = go.GetComponentInChildren<TMPro.TextMeshProUGUI>();
            var rt = (RectTransform)go.transform;
            float w = t != null ? Mathf.Ceil(t.GetPreferredValues(t.text).x) + extra : rt.sizeDelta.x;
            rt.sizeDelta = new Vector2(w, rt.sizeDelta.y);
            return w;
        }

        // One number is the gap between taps (a formula like 45/2 works); two or more give each tap
        // its own angle and switch the pseudo to custom angles.
        private static void SetPseudoAngleText(string t)
        {
            _pseudoAngleText = t ?? "";
            var toks = _pseudoAngleText.Split(new[] { ' ', ',', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            _pseudoCustomAngles = toks.Length > 1;
            double v = 0.0;
            bool ok = toks.Length == 1 ? ExprEval.TryParseDouble(toks[0], out v)
                : toks.Length > 1 && double.TryParse(toks[0], NumberStyles.Float, CultureInfo.InvariantCulture, out v);
            if (ok && v > 0.0) _pseudoTapAngle = v;
            RefreshAlongDialog();
        }

        // The Along path dialog shows the angle, so the toolbar's Angle box redraws it.
        private static void RefreshAlongDialog()
        {
            if (_pseudoKind == PkAlong && _dialogGo != null && _dialogGo.name == "PseudoBatchDialog") RebuildPseudoBatchDialog();
        }

        // A click on the selected tile, by mode.
        private static void ApplyPseudoKind(scnEditor ed, scrFloor tile)
        {
            var one = new System.Collections.Generic.List<int> { tile.seqID };
            switch (_pseudoKind)
            {
                case PkFlip: ChordInsert.Grace(ed, one, _pseudoUp); break;
                case PkKeep: ChordInsert.Stack(ed, one, _pseudoUp); break;
                case PkAlong: ChordInsert.Along(ed, one, _pseudoTapAngle, _alongTwirls, _alongFirst); break;
                default: ConvertToPseudo(ed, tile, _pseudoN, PseudoMidspin); break;
            }
        }

        private static TMPro.TextMeshProUGUI MakeInlineLabel(string name, float x, float y, float w, float h, string text)
        {
            var go = UIBuilder.Rect(name, _pseudoMenuGo.transform);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, y - (h - 16f) * 0.5f);
            rt.sizeDelta = new Vector2(w, 16f);
            return UIBuilder.Tmp(go, text, 12f, TextAnchor.MiddleLeft, Theme.TextMuted);
        }

        // Small labelled button in the pseudo submenu; returns its background for highlighting.
        private static RoundedRectGraphic MakeMiniBtn(string name, float x, float y, float w, float h,
            string text, Action onClick)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(_pseudoMenuGo.transform, false);
            var br = (RectTransform)go.transform;
            br.anchorMin = br.anchorMax = new Vector2(0f, 1f);
            br.pivot = new Vector2(0f, 1f);
            br.anchoredPosition = new Vector2(x, y);
            br.sizeDelta = new Vector2(w, h);
            var bbg = go.AddComponent<RoundedRectGraphic>();
            bbg.Radius = UI.Theme.Corner;
            bbg.color = UI.Theme.ButtonBg;
            bbg.raycastTarget = true;
            var lblGo = new GameObject("L", typeof(RectTransform));
            lblGo.transform.SetParent(go.transform, false);
            var lr = (RectTransform)lblGo.transform;
            lr.anchorMin = Vector2.zero; lr.anchorMax = Vector2.one;
            lr.offsetMin = Vector2.zero; lr.offsetMax = Vector2.zero;
            UIBuilder.Tmp(lblGo, text, 13f, TextAnchor.MiddleCenter, Theme.Text);
            UI.ClickHandler.Attach(go, onClick);
            return bbg;
        }

        // Small numeric input box in the pseudo submenu (matches MakeMiniBtn's frame).
        private static TMP_InputField MakeMiniField(string name, float x, float y, float w, float h,
            string initial, UnityEngine.Events.UnityAction<string> onChanged)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(_pseudoMenuGo.transform, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, y);
            rt.sizeDelta = new Vector2(w, h);
            var bg = go.AddComponent<RoundedRectGraphic>();
            bg.Radius = UI.Theme.Overlays.Skin.Sizes.Radius;
            bg.color = UI.Theme.Field;
            bg.raycastTarget = true;
            var txtGo = new GameObject("Text", typeof(RectTransform));
            txtGo.transform.SetParent(go.transform, false);
            var tr = (RectTransform)txtGo.transform;
            tr.anchorMin = Vector2.zero; tr.anchorMax = Vector2.one;
            tr.offsetMin = new Vector2(6f, 0f); tr.offsetMax = new Vector2(-6f, 0f);
            var txt = UIBuilder.Tmp(txtGo, initial, 13f, TextAnchor.MiddleCenter, Theme.Text);
            txt.richText = false;
            var input = UIBuilder.BuildInputField(go, txt);
            UIBuilder.MakeNumericField(input);
            input.text = initial;
            if (onChanged != null) input.onValueChanged.AddListener(onChanged);
            return input;
        }

        private static void HidePseudoMenu()
        {
            _pseudoMenuWant = false;   // Tick fades it out and deactivates it when it lands
        }

        private static void SyncPseudoMenuHighlight()
        {
            for (int i = 0; i < _pseudoKindBgs.Length; i++)
                if (_pseudoKindBgs[i] != null)
                    _pseudoKindBgs[i].color = i == _pseudoKind
                        ? ActiveFill
                        : UI.Theme.ButtonBg;
            for (int i = 0; i < _pseudoSideBgs.Length; i++)
                if (_pseudoSideBgs[i] != null)
                    _pseudoSideBgs[i].color = (i == 0) == _pseudoUp
                        ? ActiveFill
                        : UI.Theme.ButtonBg;
        }

        private static readonly System.Collections.Generic.List<RaycastResult> _rayHits =
            new System.Collections.Generic.List<RaycastResult>();
        private static PointerEventData _povPed;
        private static int _povFrame = -1;
        private static bool _povResult;

        // True if the cursor is over ANY Sapphire canvas (name starts with "Sapphire"): the
        // toolbar, its submenu, chrome, timeline, pitch overlay, popups, panel, etc.
        // Cached per frame + reuses one PointerEventData: called up to 2×/frame during
        // free-angle use, and a scene-wide RaycastAll + alloc each time was pure waste.
        internal static bool PointerOverSapphireUI()
        {
            if (_povFrame == Time.frameCount) return _povResult;
            _povFrame = Time.frameCount;
            _povResult = false;
            try
            {
                var es = EventSystem.current;
                if (es == null) return false;
                if (_povPed == null) _povPed = new PointerEventData(es);
                _povPed.position = Input.mousePosition;
                _rayHits.Clear();
                es.RaycastAll(_povPed, _rayHits);
                for (int i = 0; i < _rayHits.Count; i++)
                {
                    var go = _rayHits[i].gameObject;
                    if (go == null) continue;
                    var c = go.GetComponentInParent<Canvas>();
                    var rc = c != null ? c.rootCanvas : null;
                    // Ordinal: the default StartsWith goes through Mono's culture-sensitive
                    // CompareInfo path, and Object.name marshals a fresh string each read.
                    if (rc != null && rc.name.StartsWith("Sapphire", System.StringComparison.Ordinal))
                    { _povResult = true; break; }
                }
            }
            catch { }
            return _povResult;
        }

        private static bool PointerOverToolbar()
        {
            try
            {
                var mp = (Vector2)Input.mousePosition;
                if (_barGo != null &&
                    RectTransformUtility.RectangleContainsScreenPoint((RectTransform)_barGo.transform, mp, null)) return true;
                if (_pseudoMenuGo != null && _pseudoMenuGo.activeSelf &&
                    RectTransformUtility.RectangleContainsScreenPoint((RectTransform)_pseudoMenuGo.transform, mp, null)) return true;
            }
            catch { }
            return false;
        }

        // The mouse's world position through the editor camera (z discarded by callers).
        private static Vector3 ClickWorld(scnEditor ed)
        {
            try
            {
                Camera cam = null;
                try { cam = ed.camera; } catch { }
                if (cam == null) cam = Camera.main;
                if (cam == null) return Vector3.zero;
                return cam.ScreenToWorldPoint(Input.mousePosition);
            }
            catch { return Vector3.zero; }
        }

        // Was the click on this tile? Guards the "selection unchanged" test against clicks on
        // empty space (which can also leave the selection untouched).
        private static bool NearClick(scrFloor tile, Vector3 world)
        {
            try
            {
                Vector2 a = tile.transform.position;
                Vector2 b = world;
                return Vector2.Distance(a, b) < 0.7f; // ~tile radius in world units
            }
            catch { return true; }
        }

        // Single-click = a LOCAL pseudo on the clicked tile (N−1 taps + even-key midspin, appended
        // in place) — it makes the pseudo and stops, leaving the rest of the chart untouched. (The
        // redirecting/"zip" construction lives in BuildSwirlRedirect, kept for a future zip tool.)
        private static void ConvertToPseudo(scnEditor ed, scrFloor tile, int n, bool midspin)
        {
            if (ed == null || tile == null) return;
            try
            {
                if (ed.lockPathEditing) { SapphireLog.Log("Pseudo: path editing locked"); return; }
                var twirls = new System.Collections.Generic.List<ADOFAI.LevelEvent>();
                using (new SaveStateScope(ed))
                {
                    try { ed.DeselectFloors(); } catch { }
                    ed.SelectFloor(tile, false);
                    if (!ed.SelectionIsSingle()) { SapphireLog.Log("Pseudo: selection not single"); return; }
                    int taps = Mathf.Max(1, n - 1);
                    int t = tile.seqID, before = ed.levelData.angleData.Count;
                    // The folded custom run (no midspin) rebuilds the tile itself: natural side only.
                    int sign = PseudoSide(ed, tile, midspin || !_pseudoCustomAngles, out bool mirror);
                    // Custom mode: the field's space-separated values are the per-tap charters;
                    // tap count = how many you typed. Otherwise the uniform tap angle drives it.
                    if (_pseudoCustomAngles)
                    {
                        string custom = PseudoCustomText();
                        if (string.IsNullOrEmpty(custom)) { SapphireLog.Log("Pseudo: no custom angles"); return; }
                        // Midspin → absolute facings (baseline+180−charter) with a midspin per tap;
                        // the midspins fold it back. No midspin → beat-neutral fold: charters padded
                        // to sum 180° (turns sum 360°) so the ball exits on the baseline again
                        // instead of climbing off as a disruptive staircase.
                        if (midspin) ApplyPseudoAbs(ed, tile, ParsePseudoCustom(), true, sign);
                        else ApplyPseudo(ed, tile, PseudoCharters(_pseudoN, _pseudoTapAngle, custom), false, false);
                    }
                    else if (midspin) ApplyMidspinPseudo(ed, tile, taps, _pseudoTapAngle, sign);
                    else ApplyInlinePseudo(ed, tile, taps, _pseudoTapAngle, false, sign);
                    if (mirror) ChordInsert.TwirlAround(ed, t, t + ed.levelData.angleData.Count - before + 1, twirls);
                    ApplyTwirls(ed, twirls);
                }
            }
            catch (Exception ex) { SapphireLog.Log("Toolbar: pseudo convert failed: " + ex.Message); }
        }

        // Replace one tile with a swirl-only turn pseudo that REDIRECTS the ball (absolute facings +
        // swirl rules). Not used by single-click anymore — reserved for the future ZIP TOOL (large
        // key counts make a "zip": a run of tiny angles that zip by; a bug as a pseudo, a feature as
        // its own tool). Caller wraps in a SaveStateScope. turnSign +1 turns one way, −1 the other.
        private static void BuildSwirlRedirect(scnEditor ed, scrFloor tile, double[] charters, int turnSign,
            bool invertFirstParity = false)
        {
            if (charters == null || charters.Length == 0) return;
            int i = tile.seqID;
            if (i <= 0) { SapphireLog.Log("Pseudo: needs a tile before it"); return; }
            double dir = tile.floatDirection;

            try { ed.DeselectFloors(); } catch { }
            ed.SelectFloor(tile, false);
            if (!ed.SelectionIsSingle()) { SapphireLog.Log("Pseudo: selection not single"); return; }
            ed.DeleteSingleSelection(false);

            scrFloor prev = null;
            try { var fl = ed.floors; if (i - 1 < fl.Count) prev = fl[i - 1]; } catch { }
            if (prev == null) { SapphireLog.Log("Pseudo: lost predecessor"); return; }
            int spin = 1; try { spin = prev.isCCW ? 1 : -1; } catch { }
            try { ed.DeselectFloors(); } catch { }
            ed.SelectFloor(prev, false);

            var twirlSeqs = new System.Collections.Generic.List<int>();
            double facing = dir; int localSign = turnSign; int seq = i - 1;
            for (int k = 0; k < charters.Length; k++)
            {
                facing = Norm360(facing + localSign * (180.0 - charters[k]));
                // The clicked tile is already gone at this point, so a silently-failed append
                // would leave a hole and then chain the rest onto the wrong tile. Stop and say
                // so — the caller's SaveStateScope means Ctrl+Z puts the tile back.
                if (!AppendAbs(ed, facing))
                {
                    SapphireLog.Log("Zip: append rejected at key " + (k + 1) + "/" + charters.Length
                                    + " (facing " + facing.ToString("0.###") + ") — undo to restore");
                    try { ed.RemakePath(true, true); } catch { }
                    return;
                }
                seq++;
                localSign = -localSign;
            }
            // Zips invert the first-tile parity: the whole swirl chain must resolve RED, and the
            // first swirl's presence flips every downstream spin (user: "all swirls red").
            PseudoSwirls(twirlSeqs, i, charters.Length, turnSign, invertFirstParity ? -spin : spin, true, 0);
            foreach (var s in twirlSeqs) if (s >= i - 1 && s <= seq) AddTwirl(ed, s);
            try { ed.RemakePath(true, true); } catch { }
        }

        // Swirl-only-pseudo swirl rule for a K-tile pseudo at seqIDs [firstSeq .. firstSeq+K-1]:
        // every tile after the first gets a swirl; the first tile → odd K yes / even K no, EXCEPT
        // the first pseudo of a run where it's parity (swirl iff the ball's spin ≠ the turn sign).
        // Events sit one tile earlier (the ball twirls leaving the prior tile).
        private static void PseudoSwirls(System.Collections.Generic.List<int> twirlSeqs,
            int firstSeq, int keys, int turnSign, int spinAtFirst, bool isFirstPseudo, int extraShift)
        {
            // extraShift lands the swirl on the right tile: 0 for the angled turns / single-click,
            // -1 for Upwards + square-wave steps (they render a tile later, so shift onto tile 1).
            bool oddKeys = (keys % 2 == 1);
            for (int k = 0; k < keys; k++)
            {
                bool swirl = (k >= 1) || (isFirstPseudo ? (spinAtFirst != turnSign) : oddKeys);
                if (swirl) twirlSeqs.Add(firstSeq + k - 1 + extraShift);
            }
        }

        private static string PseudoCustomText()
        {
            return _pseudoCustomAngles ? _pseudoAngleText : null;
        }

        // The charter angles of a pseudo, which MUST sum to 180° (= 1 beat) to be beat-neutral.
        // Custom "a b c" (space-separated) wins when given; a compensate tile is appended if the
        // custom angles fall short of 180. Otherwise the tap angle is repeated with a final
        // compensate: [X, X, …, 180−(N−1)X] (e.g. 2-key/30 = 30,150; 2-key/90 = 90,90).
        private static double[] PseudoCharters(int n, double tapAngle, string custom)
        {
            var list = new System.Collections.Generic.List<double>();
            if (!string.IsNullOrEmpty(custom))
            {
                foreach (var tok in custom.Split(new[] { ' ', ',', '\t' }, StringSplitOptions.RemoveEmptyEntries))
                    if (double.TryParse(tok, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v > 0.0)
                        list.Add(v);
                double sum = 0; foreach (var a in list) sum += a;
                if (sum < 179.99 && 180.0 - sum > 0.01) list.Add(180.0 - sum); // compensate to 1 beat
            }
            else
            {
                if (n < 2) n = 2;
                if (tapAngle <= 0 || (n - 1) * tapAngle >= 180.0)
                {
                    // tap angle too steep to leave a compensate — fall back to an even split
                    for (int i = 0; i < n; i++) list.Add(180.0 / n);
                }
                else
                {
                    for (int i = 0; i < n - 1; i++) list.Add(tapAngle);
                    list.Add(180.0 - (n - 1) * tapAngle);
                }
            }
            return list.ToArray();
        }

        // Beat-neutral conversion: replace the selected straight tile's single beat with tiles
        // whose charter angles sum to 180°. We delete the tile and re-append the pseudo tiles in
        // its place (from the tile before it), so the run keeps the same rhythm and the downstream
        // reconnects to the pseudo's exit. Caller wraps this in a SaveStateScope.
        private static void ApplyPseudo(scnEditor ed, scrFloor tile, double[] charters, bool midspin, bool twirlFirst)
        {
            if (charters == null || charters.Length == 0) return;
            int i = tile.seqID;
            if (i <= 0) { SapphireLog.Log("Pseudo: needs a tile before it"); return; }

            double dir = tile.floatDirection;            // ball heading through the tile
            try { ed.DeselectFloors(); } catch { }
            ed.SelectFloor(tile, false);
            if (!ed.SelectionIsSingle()) { SapphireLog.Log("Pseudo: selection not single"); return; }
            ed.DeleteSingleSelection(false);             // drop the straight tile's 1 beat

            scrFloor prev = null;
            try { var fl = ed.floors; if (i - 1 < fl.Count) prev = fl[i - 1]; } catch { }
            if (prev == null) { SapphireLog.Log("Pseudo: lost predecessor after delete"); return; }
            try { ed.DeselectFloors(); } catch { }
            ed.SelectFloor(prev, false);

            for (int k = 0; k < charters.Length; k++)
            {
                dir = AppendRel(ed, charters[k], dir);
                // Upwards: a twirl on the first pseudo tile flips handedness so the excursion
                // CLIMBS (staircase) instead of tabbing back to the line (first cut — the exact
                // twirl-parity across a run still needs validation).
                if (twirlFirst && k == 0)
                    try { AddTwirl(ed, ed.selectedFloors[0].seqID); } catch { }
            }
            if (midspin) AppendMidspin(ed);
        }

        // A Twirl event on a floor (reverses the ball's spin handedness). No data payload.
        private static void AddTwirl(scnEditor ed, int floorSeq)
        {
            try
            {
                var ev = new ADOFAI.LevelEvent(floorSeq, ADOFAI.LevelEventType.Twirl);
                ed.events.Add(ev);
            }
            catch (Exception ex) { SapphireLog.Log("Toolbar: add twirl failed: " + ex.Message); }
        }

        // Flat batch: replace every `interval`-th selected tile with a beat-neutral pseudo (keys
        // from the submenu). Processed high-seqID first so a replacement never shifts an as-yet-
        // unprocessed (lower) tile; the whole run is ONE undo.
        // "Inline" style (formerly "Flat"): a beat-neutral pseudo on every interval-th tile that
        // keeps the run level. Even key-counts get ≥1 midspin so their taps don't flip direction.
        private static void GeneratePseudoBatchFlat(scnEditor ed, int interval, int keys)
        {
            if (ed.lockPathEditing) { SapphireLog.Log("Batch pseudo: path editing locked"); return; }
            if (interval < 1) interval = 1;

            var seqs = new System.Collections.Generic.List<int>();
            try { foreach (var f in ed.selectedFloors) seqs.Add(f.seqID); } catch { }
            if (seqs.Count == 0) { SapphireLog.Log("Batch pseudo: no selection"); return; }
            seqs.Sort();

            int taps = Mathf.Max(1, keys - 1);
            bool evenMidspin = (keys % 2 == 0);   // even keys need a trailing midspin to keep direction
            var twirls = new System.Collections.Generic.List<ADOFAI.LevelEvent>();
            using (new SaveStateScope(ed))
            {
                for (int i = seqs.Count - 1; i >= 0; i--)   // high→low: replacements don't shift lower seqs
                {
                    if ((i % interval) != 0) continue;   // spacing between pseudos
                    scrFloor tile = null;
                    try
                    {
                        var fl = ed.floors;
                        if (fl != null && seqs[i] >= 0 && seqs[i] < fl.Count) tile = fl[seqs[i]];
                    }
                    catch { }
                    if (tile == null) continue;
                    // Midspin ON → the SAME verified single-click construction per tile
                    // (ApplyMidspinPseudo: keep tile + insert the interleaved tap+999 excursion that
                    // returns to course), so the run stays flat instead of the taps-after climb
                    // ApplyInlinePseudo produced. OFF → the plain battlement tab.
                    int t = tile.seqID, before = ed.levelData.angleData.Count;
                    int sign = PseudoSide(ed, tile, true, out bool mirror);
                    if (PseudoMidspin) ApplyMidspinPseudo(ed, tile, taps, _pseudoTapAngle, sign);
                    else ApplyInlinePseudo(ed, tile, taps, _pseudoTapAngle, evenMidspin, sign);
                    if (mirror) ChordInsert.TwirlAround(ed, t, t + ed.levelData.angleData.Count - before + 1, twirls);
                }
                ApplyTwirls(ed, twirls);
            }
        }

        // Inline/Flat "battlements": append N−1 taps at the tap angle AFTER the tile (the tile
        // stays, so the line stays flat and the taps grow an up-tab off it), then a trailing
        // midspin for even keys so the ball comes back and keeps its direction.
        private static void ApplyInlinePseudo(scnEditor ed, scrFloor tile, int taps, double tapAngle, bool midspin, int sign)
        {
            try { ed.DeselectFloors(); } catch { }
            ed.SelectFloor(tile, false);
            if (!ed.SelectionIsSingle()) { SapphireLog.Log("Inline: selection not single"); return; }
            double dir = tile.floatDirection;
            for (int k = 0; k < taps; k++)
            {
                dir = Norm360(dir + sign * (180.0 - tapAngle));
                if (!AppendAbs(ed, dir)) { SapphireLog.Log("Inline: tap " + (k + 1) + " refused"); return; }
            }
            if (midspin) AppendMidspin(ed);
        }

        /* Up/Down for Insert and Midspin: +1/−1 like the tile's own spin when the pseudo already opens
           to the chosen side, else the mirror sign (`mirror`: the caller adds a Twirl on the tile and
           one back after the pseudo, ChordInsert.TwirlAround). Only a straight tile mirrors without
           retiming, so a turning tile keeps its natural side. */
        private static int PseudoSide(scnEditor ed, scrFloor tile, bool canMirror, out bool mirror)
        {
            int sign = tile.isCCW ? -1 : 1;
            mirror = canMirror && ChordInsert.WrongSide(ed, tile.seqID, _pseudoUp)
                     && ChordMath.Straight(ed.levelData.angleData, tile.seqID);
            return mirror ? -sign : sign;
        }

        // Added Twirls only take effect on a rebuild; then warn about any that sit on a steep SetSpeed.
        private static void ApplyTwirls(scnEditor ed, System.Collections.Generic.List<ADOFAI.LevelEvent> twirls)
        {
            if (twirls.Count == 0) return;
            int sel = -1;
            try { sel = ed.selectedFloors[0].seqID; } catch { }
            ed.RemakePath(true, true);
            try { if (sel >= 0) { ed.DeselectFloors(); ed.SelectFloor(ed.floors[sel], false); } } catch { }
            string warn = ChordInsert.SpeedTwirlWarning(ed, twirls);
            if (warn != null) ChordInsert.Say(ed, warn);
        }

        // Midspin pseudo — reverse-engineered from the user's reference .adofai. Each tap is
        // followed by its OWN midspin (INTERLEAVED, not one trailing), and the tap facings step
        // DOWN by the tap angle every hit because each midspin reverses the ball: on an east
        // baseline a 30° pseudo is facings 150,120,90,… (2k=[150,999], 3k=[150,999,120,999], …).
        // Absolute facings only — relative/charter math is invalid across a midspin. The clicked
        // tile stays as the baseline before the excursion; the next existing tile resumes it.
        private static void ApplyMidspinPseudo(scnEditor ed, scrFloor tile, int taps, double tapAngle,
            int sign = 1)
        {
            // Uniform 30° → charters 30,60,90,… (facings 150,120,90,…).
            var charters = new double[Mathf.Max(0, taps)];
            for (int k = 0; k < charters.Length; k++) charters[k] = tapAngle * (k + 1);
            ApplyPseudoAbs(ed, tile, charters, true, sign);
        }

        // General absolute-facing pseudo: one tile per charter at facing = baseline + 180 − charter,
        // each optionally followed by its own midspin. Drives both the uniform midspin pseudo (above)
        // and custom-angle mode (charters = the field's per-tap values, e.g. "30 60 90").
        private static void ApplyPseudoAbs(scnEditor ed, scrFloor tile, double[] charters, bool midspin,
            int sign = 1)
        {
            if (charters == null || charters.Length == 0) return;
            try { ed.DeselectFloors(); } catch { }
            ed.SelectFloor(tile, false);
            if (!ed.SelectionIsSingle()) { SapphireLog.Log("Pseudo: selection not single"); return; }
            double d = tile.floatDirection;
            foreach (var c in charters)
            {
                AppendAbs(ed, Norm360(d + sign * (180.0 - c)));
                if (midspin) AppendMidspin(ed);
            }
        }

        // Angle box list → per-tap charter values (space/comma separated). Empty for a single number.
        private static double[] ParsePseudoCustom()
        {
            var list = new System.Collections.Generic.List<double>();
            string s = null;
            s = PseudoCustomText();
            if (!string.IsNullOrEmpty(s))
                foreach (var tok in s.Split(new[] { ' ', ',', '\t' }, StringSplitOptions.RemoveEmptyEntries))
                    if (double.TryParse(tok, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) list.Add(v);
            return list.ToArray();
        }

        // Upwards batch = a SERPENTINE (ㄹ): fold the selected straight run back and forth while
        // climbing. Every `interval` beats it does a beat-neutral U-turn pseudo (charter [X,180−X]
        // with SAME-sign turns → 180° reverse) that flips the run direction and steps up. The turn
        // sign alternates each U-turn so the climb always goes UP regardless of east/west run
        // (that's the "detect left or right"). The whole selection is rebuilt in absolute facings,
        // so the shape is deterministic (twirls for playability can come later). One undo.
        // Batch overlay (July 11 — user: "the existing selected path IS the base beat"): the
        // selection's layout stays untouched; every interval-th tile gets a LOCAL midspin pseudo
        // (interleaved tap+999, exact return to course — the on-layout construction from the
        // reference .adofai) added ON TOP. `mode`: 0 = Upwards (world-up excursions), 1 =
        // Sideways-up, 2 = Sideways-alternate (square-wave feel), 3 = Sideways-down.
        // (The delete+rebuild serpentine/zigzag builders below are kept unreferenced — verified
        // constructions that may return as an explicit "rebuild" style.)
        private static void GeneratePseudoBatchOverlay(scnEditor ed, int interval, int keys, int mode)
        {
            if (ed.lockPathEditing) { SapphireLog.Log("Batch pseudo: path editing locked"); return; }
            if (interval < 1) interval = 1;

            var seqs = new System.Collections.Generic.List<int>();
            try { foreach (var f in ed.selectedFloors) seqs.Add(f.seqID); } catch { }
            if (seqs.Count == 0) { SapphireLog.Log("Batch pseudo: no selection"); return; }
            seqs.Sort();

            // per-tap charters: custom field wins, else uniform midspin steps X·k
            double[] charters = _pseudoCustomAngles ? ParsePseudoCustom() : null;
            if (charters == null || charters.Length == 0)
            {
                int taps = Mathf.Max(1, keys - 1);
                charters = new double[taps];
                for (int k = 0; k < taps; k++) charters[k] = _pseudoTapAngle * (k + 1);
            }

            // Keep-beats: the midspin toggle picks the construction. ON = the exact-return
            // midspin pseudo (interleaved tap+999). OFF = "normal keep beat" — NOT built yet
            // (user: implement later); fall back to plain taps so it still does something.
            bool midspin = PseudoMidspin;
            if (!midspin) SapphireLog.Log("Batch overlay: normal keep-beat (non-midspin) is WIP — using plain taps");
            using (new SaveStateScope(ed))
            {
                for (int i = seqs.Count - 1; i >= 0; i--)   // high→low: inserts don't shift lower seqs
                {
                    if ((i % interval) != 0) continue;      // spacing between pseudos
                    scrFloor tile = null;
                    try
                    {
                        var fl = ed.floors;
                        if (fl != null && seqs[i] >= 0 && seqs[i] < fl.Count) tile = fl[seqs[i]];
                    }
                    catch { }
                    if (tile == null) continue;

                    // world-up for THIS tile's heading (a west run needs the flipped sign)
                    int worldUp = 1;
                    try { worldUp = Mathf.Cos((float)(tile.floatDirection * Mathf.Deg2Rad)) >= 0f ? 1 : -1; }
                    catch { }
                    int ordinal = i / interval;             // pseudo index from the run's start
                    int sign = mode == 3 ? -worldUp
                             : mode == 2 ? ((ordinal % 2 == 0) ? worldUp : -worldUp)
                             : worldUp;                     // 0/1 = up
                    ApplyPseudoAbs(ed, tile, charters, midspin, sign);
                }
            }
        }

        private static void GeneratePseudoBatchUpwards(scnEditor ed, int interval, int keys)
        {
            BuildSerpentine(ed, interval, +1);
        }

        // Non-90 Sideways = a climbing/descending ZIGZAG (not a fold): alternate a straight run and
        // a diagonal, joined by a beat-neutral [X,180−X] turn pseudo. Facings (matched to the user's
        // reference, 30° section): transition tile1 = cur + sign·(180−X), tile2 = cur + sign·(180−2X)
        // = the new diagonal; sign flips each turn. Twirls go on tile2 and are added AFTER all
        // facings are written (a twirl mid-build corrupts the arbitrary-angle writes). One undo.
        private static void BuildAngledSideways(scnEditor ed, int interval, int climbSign)
        {
            if (ed.lockPathEditing) { SapphireLog.Log("Batch pseudo: path editing locked"); return; }
            if (interval < 2) interval = 2;

            var seqs = new System.Collections.Generic.List<int>();
            try { foreach (var f in ed.selectedFloors) seqs.Add(f.seqID); } catch { }
            if (seqs.Count == 0) { SapphireLog.Log("Batch pseudo: no selection"); return; }
            seqs.Sort();
            int n = seqs.Count, first = seqs[0];
            if (first <= 0) { SapphireLog.Log("Sideways: need a tile before the selection"); return; }

            double x = _pseudoTapAngle;
            if (x <= 0.0 || x >= 90.0) x = 30.0;   // non-90 turn angle
            // Turn pseudo can be a double/triple/quadruple… (keys from the submenu) — charters sum
            // to 180 exactly like a normal pseudo. Facings accumulate sign·(180−charter) with the
            // sign flipping each tile (verified vs the ref: triple 150,0,60; quad 165,0,165,120).
            var charters = PseudoCharters(_pseudoN, x, PseudoCustomText());
            SapphireLog.Log("Angled sideways: n=" + n + " interval=" + interval + " x=" + x
                + " keys=" + charters.Length + " climb=" + climbSign);

            using (new SaveStateScope(ed))
            {
                double dir = 0.0;
                try { dir = ed.floors[first].floatDirection; } catch { }

                for (int i = n - 1; i >= 0; i--)   // delete the whole run, high→low
                {
                    scrFloor t = null;
                    try { var fl = ed.floors; if (seqs[i] >= 0 && seqs[i] < fl.Count) t = fl[seqs[i]]; } catch { }
                    if (t == null) continue;
                    try { ed.DeselectFloors(); ed.SelectFloor(t, false); if (ed.SelectionIsSingle()) ed.DeleteSingleSelection(false); } catch { }
                }

                scrFloor prev = null;
                try { prev = ed.floors[first - 1]; } catch { }
                if (prev == null) { SapphireLog.Log("Sideways: lost predecessor"); return; }
                try { ed.DeselectFloors(); ed.SelectFloor(prev, false); } catch { }

                // Swirl rule: every pseudo tile AFTER the first always needs a swirl. The FIRST
                // tile needs one on odd-key pseudos (even-key: skip it) — EXCEPT the very first
                // pseudo, where it depends on the ball's spin coming in: if the tap can be made in
                // the current spin, no swirl; if it would wrap the long way (e.g. 30°→330°), swirl.
                int initialSpin = 1;
                try { initialSpin = prev.isCCW ? 1 : -1; } catch { }
                // spin flips once per tile; the first pseudo sits after (interval-1) straights
                int spinAtFirst = initialSpin * (((interval - 1) % 2 == 0) ? 1 : -1);

                var twirlSeqs = new System.Collections.Generic.List<int>();
                double curFacing = dir;
                int sign = climbSign;
                int seq = first - 1;   // predecessor's seqID; each AppendAbs adds the next one
                int pseudoIndex = 0;
                for (int beat = 0; beat < n; beat++)
                {
                    if ((beat + 1) % interval == 0)   // turn pseudo (K tiles = 1 beat)
                    {
                        int firstSeq = seq + 1;
                        double facing = curFacing;
                        int localSign = sign;
                        for (int k = 0; k < charters.Length; k++)
                        {
                            facing = Norm360(facing + localSign * (180.0 - charters[k]));
                            AppendAbs(ed, facing);
                            seq++;
                            localSign = -localSign;   // the ball's turn flips each tile
                        }
                        PseudoSwirls(twirlSeqs, firstSeq, charters.Length, sign, spinAtFirst, pseudoIndex == 0, 0);
                        curFacing = facing;       // last tile = the new diagonal
                        sign = -sign;
                        pseudoIndex++;
                    }
                    else
                    {
                        AppendAbs(ed, Norm360(curFacing));   // straight in the current heading
                        seq++;
                    }
                }
                foreach (var s in twirlSeqs) if (s >= first && s <= seq) AddTwirl(ed, s); // keep in-range
                try { ed.RemakePath(true, true); } catch { }
            }
        }

        // Rebuild the selected straight run as a folding serpentine (ㄹ) that climbs (climbSign +1)
        // or descends (−1). Every `interval` beats: a beat-neutral U-turn pseudo (charter [X,180−X],
        // same-sign turns → 180° reverse) flips the run direction and steps up/down; the turn sign
        // alternates each U-turn so it keeps going the SAME vertical way regardless of the run's
        // east/west direction. Absolute facings → deterministic shape. One undo.
        private static void BuildSerpentine(scnEditor ed, int interval, int climbSign)
        {
            if (ed.lockPathEditing) { SapphireLog.Log("Batch pseudo: path editing locked"); return; }
            if (interval < 2) interval = 2;

            var seqs = new System.Collections.Generic.List<int>();
            try { foreach (var f in ed.selectedFloors) seqs.Add(f.seqID); } catch { }
            if (seqs.Count == 0) { SapphireLog.Log("Batch pseudo: no selection"); return; }
            seqs.Sort();
            int n = seqs.Count, first = seqs[0];
            if (first <= 0) { SapphireLog.Log("Serpentine: need a tile before the selection"); return; }

            double x = _pseudoTapAngle;
            if (x <= 0.0 || x >= 180.0) x = 90.0;   // turn-shape angle (tap angle)
            SapphireLog.Log("Serpentine: n=" + n + " interval=" + interval + " x=" + x + " climb=" + climbSign);

            using (new SaveStateScope(ed))
            {
                double dir = 0.0;
                try { dir = ed.floors[first].floatDirection; } catch { }

                for (int i = n - 1; i >= 0; i--)   // delete the whole selected run, high→low
                {
                    scrFloor t = null;
                    try { var fl = ed.floors; if (seqs[i] >= 0 && seqs[i] < fl.Count) t = fl[seqs[i]]; } catch { }
                    if (t == null) continue;
                    try { ed.DeselectFloors(); ed.SelectFloor(t, false); if (ed.SelectionIsSingle()) ed.DeleteSingleSelection(false); } catch { }
                }

                scrFloor prev = null;
                try { prev = ed.floors[first - 1]; } catch { }
                if (prev == null) { SapphireLog.Log("Serpentine: lost predecessor"); return; }
                try { ed.DeselectFloors(); ed.SelectFloor(prev, false); } catch { }

                double curFacing = dir;
                int turnSign = climbSign;   // +1 climbs, −1 descends
                int seq = first - 1;
                int initialSpin = 1; try { initialSpin = prev.isCCW ? 1 : -1; } catch { }
                int spinAtFirst = initialSpin * (((interval - 1) % 2 == 0) ? 1 : -1);
                var twirlSeqs = new System.Collections.Generic.List<int>();
                int pseudoIndex = 0;
                for (int beat = 0; beat < n; beat++)
                {
                    if ((beat + 1) % interval == 0)
                    {
                        int firstSeq = seq + 1;
                        AppendAbs(ed, Norm360(curFacing + turnSign * (180.0 - x))); seq++; // up/down tile
                        double rev = Norm360(curFacing + 180.0);
                        AppendAbs(ed, rev); seq++;                                          // reversed tile
                        // one swirl on the pseudo's first tile; the FIRST pseudo only if the spin
                        // needs it (parity), the rest always.
                        if (pseudoIndex != 0 || spinAtFirst != turnSign) twirlSeqs.Add(firstSeq - 1);
                        curFacing = rev;
                        turnSign = -turnSign;
                        pseudoIndex++;
                    }
                    else
                    {
                        AppendAbs(ed, Norm360(curFacing)); seq++;   // straight tile in the current direction
                    }
                }
                foreach (var s in twirlSeqs) if (s >= first && s <= seq) AddTwirl(ed, s);
                try { ed.RemakePath(true, true); } catch { }
            }
        }

        /* Non-90 Sideways up/down — REFERENCE-VERIFIED (user level, July 16). Every fold is a
           beat-neutral K-key pseudo, charters [X ×(K−1), 180−(K−1)X]:
           • the fold's FIRST hit is the run's last course tile (its charter shrinks to X);
           • K−1 inserted tiles alternate between run + dev·(180−X) and run (dev = up side on
             the way up, down side on the way back);
           • a twirl goes on every tile whose sweep needs the opposite spin — each middle hit
             must sweep exactly X, so spins alternate; the LAST hit's spin choice is what picks
             the landing direction (fold-up: the most-upward exit; fold-down: back on course).
           The diagonal's lean is EMERGENT from X and K (e.g. X=30 K=2 → 120°, K=3 → 60°).
           Delete+rebuild in absolute facings, twirls added after the build (mid-build twirls
           corrupt AppendAbs). One undo. */
        private static void BuildAlternatingRuns(scnEditor ed, int interval, int keys, int upSign)
        {
            if (ed.lockPathEditing) { SapphireLog.Log("Batch pseudo: path editing locked"); return; }
            if (interval < 2) interval = 2;
            if (keys < 2) keys = 2;

            var seqs = new System.Collections.Generic.List<int>();
            try { foreach (var f in ed.selectedFloors) seqs.Add(f.seqID); } catch { }
            if (seqs.Count == 0) { SapphireLog.Log("Batch pseudo: no selection"); return; }
            seqs.Sort();
            int n = seqs.Count, first = seqs[0];
            if (first <= 0) { SapphireLog.Log("Alternating runs: need a tile before the selection"); return; }

            double x = _pseudoTapAngle;
            if (x <= 0.0 || x >= 180.0) x = 30.0;
            SapphireLog.Log("Alternating runs: n=" + n + " interval=" + interval + " x=" + x
                + " keys=" + keys + " up=" + upSign);

            using (new SaveStateScope(ed))
            {
                double courseDir = 0.0;
                try { courseDir = ed.floors[first].floatDirection; } catch { }

                for (int i = n - 1; i >= 0; i--)   // delete the whole selected run, high→low
                {
                    scrFloor tile = null;
                    try { var fl = ed.floors; if (seqs[i] >= 0 && seqs[i] < fl.Count) tile = fl[seqs[i]]; } catch { }
                    if (tile == null) continue;
                    try { ed.DeselectFloors(); ed.SelectFloor(tile, false); if (ed.SelectionIsSingle()) ed.DeleteSingleSelection(false); } catch { }
                }

                scrFloor prev = null;
                try { prev = ed.floors[first - 1]; } catch { }
                if (prev == null) { SapphireLog.Log("Alternating runs: lost predecessor"); return; }
                try { ed.DeselectFloors(); ed.SelectFloor(prev, false); } catch { }

                bool cw = true; try { cw = !prev.isCCW; } catch { }
                var twirlSeqs = new System.Collections.Generic.List<int>();
                int seq = first - 1;
                double cur = courseDir;   // current run direction
                bool onDiag = false;

                for (int beat = 0; beat < n; beat++)
                {
                    if ((beat + 1) % interval != 0)
                    {
                        AppendAbs(ed, Norm360(cur)); seq++;   // plain run tile (spin-agnostic)
                        continue;
                    }

                    // ── fold (one beat, K hits) ──
                    int dev = onDiag ? -upSign : upSign;
                    // first hit: the run's last tile; sweeping X toward an "up" deviation needs
                    // CW spin, toward "down" needs CCW
                    AppendAbs(ed, Norm360(cur)); seq++;
                    bool needCw = dev > 0;
                    if (cw != needCw) { twirlSeqs.Add(seq); cw = needCw; }

                    double exit = cur;
                    for (int k = 1; k <= keys - 1; k++)
                    {
                        double ang = (k % 2 == 1) ? cur + dev * (180.0 - x) : cur;
                        AppendAbs(ed, Norm360(ang)); seq++;
                        if (k < keys - 1)
                        {
                            // middle hits alternate spin so each sweeps exactly X
                            bool kNeedCw = (k % 2 == 1) ? dev < 0 : dev > 0;
                            if (cw != kNeedCw) { twirlSeqs.Add(seq); cw = kNeedCw; }
                        }
                        else
                        {
                            // last hit sweeps 180−(K−1)X; its spin choice picks where we land
                            double entry = ang + 180.0;
                            double sweep = 180.0 - (keys - 1) * x;
                            double exitCw = Norm360(entry - sweep);
                            double exitCcw = Norm360(entry + sweep);
                            double target;
                            if (!onDiag)
                            {
                                // fold-up: take the exit leaning toward upSign
                                double vCw = Math.Sin(exitCw * Math.PI / 180.0) * upSign;
                                double vCcw = Math.Sin(exitCcw * Math.PI / 180.0) * upSign;
                                target = vCw >= vCcw ? exitCw : exitCcw;
                            }
                            else
                            {
                                // fold-down: land back on the course
                                target = Math.Abs(SignedDelta(exitCw - courseDir)) <= Math.Abs(SignedDelta(exitCcw - courseDir))
                                    ? exitCw : exitCcw;
                                if (Math.Abs(SignedDelta(target - courseDir)) > 0.01)
                                    SapphireLog.Log("Alternating runs: fold-down missed the course by "
                                        + SignedDelta(target - courseDir).ToString("0.##") + "°");
                            }
                            bool lastCw = Math.Abs(SignedDelta(target - exitCw)) < 0.01;
                            if (cw != lastCw) { twirlSeqs.Add(seq); cw = lastCw; }
                            exit = target;
                        }
                    }
                    cur = exit;
                    onDiag = !onDiag;
                }
                foreach (var s in twirlSeqs) if (s >= first && s <= seq) AddTwirl(ed, s);
                try { ed.RemakePath(true, true); } catch { }
            }
        }

        private static double Norm360(double a)
        {
            a %= 360.0;
            if (a < 0.0) a += 360.0;
            return a;
        }

        private static double SignedDelta(double a) => ((a % 360.0) + 540.0) % 360.0 - 180.0;

        // Retune every pseudo in the selection to tap angle X, keeping the rhythm (ChordMath.Retune).
        private static void RetunePseudos(scnEditor ed, double x)
        {
            if (ed == null || ed.lockPathEditing) return;
            if (x <= 0.0 || x >= 180.0) { SapphireLog.Log("Retune: tap angle must be inside (0,180)"); return; }
            var seqs = new System.Collections.Generic.List<int>();
            try { foreach (var f in ed.selectedFloors) if (f != null) seqs.Add(f.seqID); } catch { }
            if (seqs.Count == 0) return;
            seqs.Sort();
            int changed;
            using (new SaveStateScope(ed))
            {
                changed = ChordMath.Retune(ed.levelData.angleData, seqs, x);
                if (changed > 0)
                    try { ed.RemakePath(true, true); } catch { }
            }
            SapphireLog.Log("Retune: " + changed + " pseudo(s) → " + x + "°");
        }

        // ── circular-path dialog ────────────────────────────────────────────

        private static void OpenDialog()
        {
            if (_dialogGo != null) { CloseDialog(); return; }
            DeactivateFreeAngle(); DeactivatePseudo(); // one tool at a time

            // Floating window (user request July 16): no modal blocker — the editor stays
            // interactive behind it; drag by the title area, × or the toolbar cell closes.
            const float w = 320f, padX = 22f;
            var card = MakeFloatingCard("CircleDialog", w, _circleDialogPos);

            float y = -20f;
            var title = MakeLabel(card, Loc.T("Curved path"), padX, y, 16f, Theme.Text, TextAnchor.UpperLeft);
            title.fontStyle = FontStyles.Bold;
            y -= 34f;

            MakeSegmented3(card, Loc.T("Shape"), Loc.T("Circle"), Loc.T("Star"), Loc.T("Pseudo circle"), padX, y, w,
                () => _circleKind, v => { if (v != _circleKind) { _circleKind = v; RebuildDialog(); } });
            y -= 60f;

            if (_circleKind == KindPseudoCircle)
            {
                TextMeshProUGUI info = null;
                Action upd = () => { if (info != null) info.text = PseudoCircleInfo(); };
                Func<string, string, Action<string>, TMP_InputField> field = (label, val, keep) =>
                {
                    var f = MakeLabeledField(card, label, y, val, w, padX);
                    f.onValueChanged.AddListener(t => { keep(t); upd(); });
                    y -= 34f;
                    return f;
                };
                _fPerRound = field(Loc.T("Pseudo per round"), _pcPerRound, t => _pcPerRound = t);
                _fPairs = field(Loc.T("Pair count"), _pcPairs, t => _pcPairs = t);
                _fPseudoAngle = field(Loc.T("Pseudo angle"), _pcAngle, t => _pcAngle = t);
                _fSpacing = field(Loc.T("Pair spacing (radius %)"), _pcSpacing, t => _pcSpacing = t);
                y -= 4f;
                MakeCheckbox(card, Loc.T("Keep BPM"), padX, y, w, () => _keepBpm, v => { _keepBpm = v; upd(); });
                y -= 28f;
                MakeCheckbox(card, Loc.T("Curve the other way (Twirls)"), padX, y, w, () => _pcOtherWay, v => _pcOtherWay = v);
                y -= 30f;
                info = MakeLabel(card, "", padX, y, 12f, Theme.TextMuted, TextAnchor.UpperLeft);
                info.rectTransform.sizeDelta = new Vector2(w - padX * 2f, 34f);
                info.enableWordWrapping = true;
                upd();
                y -= 44f;
            }
            else if (_circleKind == KindStar)
            {
                _fPerRound = MakeLabeledField(card, Loc.T("Pseudo per round"), y, "6", w, padX);
                y -= 34f;
                _fInterval = MakeLabeledField(card, Loc.T("Pseudo interval"), y, "4", w, padX);
                y -= 34f;
                _fPseudoAngle = MakeLabeledField(card, Loc.T("Pseudo angle"), y, "30", w, padX);
                y -= 38f;
                MakeSegmented(card, Loc.T("Reverse"), Loc.T("Outer angle"), Loc.T("Inner angle"), padX, y, w,
                    () => _innerAngle, v => _innerAngle = v);
                y -= 52f;
                MakeCheckbox(card, Loc.T("Keep BPM"), padX, y, w,
                    () => _keepBpm, v => _keepBpm = v);
                y -= 28f;
                MakeCheckbox(card, Loc.T("Pseudos as mid-spin tiles"), padX, y, w,
                    () => _midspinPseudos, v => _midspinPseudos = v);
                y -= 40f;
            }
            else
            {
                _fDegrees = MakeLabeledField(card, Loc.T("Circle degrees"), y, "360", w, padX);
                y -= 34f;
                _fTileCount = MakeLabeledField(card, Loc.T("Tile count"), y, "24", w, padX);
                y -= 38f;
                MakeSegmented(card, Loc.T("Reverse"), Loc.T("Outer angle"), Loc.T("Inner angle"), padX, y, w,
                    () => _innerAngle, v => _innerAngle = v);
                y -= 52f;
                MakeCheckbox(card, Loc.T("Keep BPM"), padX, y, w,
                    () => _keepBpm, v => _keepBpm = v);
                y -= 40f;
            }

            // Buttons: Generate (positive, right), Cancel (neutral, left of it).
            float bx = -padX;
            bx -= MakeButton(card, Loc.T("Generate"), BtnKind.Positive, new Vector2(bx, y), () =>
            {
                Generate();
                CloseDialog();
            }) + 10f;
            MakeButton(card, Loc.T("Cancel"), BtnKind.Neutral, new Vector2(bx, y), CloseDialog);
            y -= 34f + 18f;

            card.sizeDelta = new Vector2(w, -y);
            AttachFloatingChrome(card);
        }

        private static void CloseDialog()
        {
            if (_dialogGo != null)
            {
                // remember where the user dragged each floating dialog (session-scoped)
                try
                {
                    var r = (RectTransform)_dialogGo.transform;
                    if (_dialogGo.name == "CircleDialog") _circleDialogPos = r.anchoredPosition;
                    else if (_dialogGo.name == "PseudoBatchDialog" || _dialogGo.name == "RepeatDialog") _batchDialogPos = r.anchoredPosition;
                }
                catch { }
                UnityEngine.Object.Destroy(_dialogGo);
            }
            _dialogGo = null;
            _fPerRound = _fInterval = _fPseudoAngle = _fDegrees = _fTileCount = _fPairs = _fSpacing = null;
            _fPseudoBatchInterval = null;
        }

        private static Vector2 _circleDialogPos = new Vector2(0f, 30f);
        private static Vector2 _batchDialogPos = new Vector2(0f, 30f);

        // Floating dialog shell: the card IS _dialogGo (no fullscreen blocker), centered
        // anchors so a saved anchoredPosition restores it where the user left it.
        private static RectTransform MakeFloatingCard(string name, float w, Vector2 pos)
        {
            _dialogGo = new GameObject(name, typeof(RectTransform));
            _dialogGo.transform.SetParent(_canvasGo.transform, false);
            var card = (RectTransform)_dialogGo.transform;
            card.anchorMin = card.anchorMax = new Vector2(0.5f, 0.5f);
            card.pivot = new Vector2(0.5f, 0.5f);
            card.anchoredPosition = pos;
            card.sizeDelta = new Vector2(w, 200f);
            var cardBg = _dialogGo.AddComponent<RoundedRectGraphic>();
            cardBg.Radius = UI.Theme.Corner;
            cardBg.color = UI.Theme.Panel;
            cardBg.BorderWidth = 1f;
            cardBg.BorderColor = UI.Theme.PanelBorder;
            cardBg.raycastTarget = true;
            return card;
        }

        // Added LAST so the strip raycasts above the title text: drag by the title row, ×
        // closes. (The toolbar cell and ESC still close too.)
        private static void AttachFloatingChrome(RectTransform card)
        {
            var dragGo = new GameObject("Drag", typeof(RectTransform));
            dragGo.transform.SetParent(card, false);
            var dr = (RectTransform)dragGo.transform;
            dr.anchorMin = new Vector2(0f, 1f); dr.anchorMax = new Vector2(1f, 1f);
            dr.pivot = new Vector2(0.5f, 1f);
            dr.anchoredPosition = Vector2.zero;
            dr.sizeDelta = new Vector2(0f, 34f);
            var img = dragGo.AddComponent<Image>();
            img.color = new Color(0f, 0f, 0f, 0.01f);
            img.raycastTarget = true;
            dragGo.AddComponent<DragHandle>();

            var xGo = new GameObject("Close", typeof(RectTransform));
            xGo.transform.SetParent(card, false);
            var xr = (RectTransform)xGo.transform;
            xr.anchorMin = xr.anchorMax = new Vector2(1f, 1f);
            xr.pivot = new Vector2(1f, 1f);
            xr.anchoredPosition = new Vector2(-8f, -8f);
            xr.sizeDelta = new Vector2(22f, 22f);
            var bg = xGo.AddComponent<RoundedRectGraphic>();
            bg.Radius = UI.Theme.Overlays.Skin.Sizes.Radius;
            bg.color = UI.Theme.ButtonBg;
            bg.raycastTarget = true;
            var lGo = new GameObject("L", typeof(RectTransform));
            lGo.transform.SetParent(xGo.transform, false);
            var lr = (RectTransform)lGo.transform;
            lr.anchorMin = Vector2.zero; lr.anchorMax = Vector2.one;
            lr.offsetMin = lr.offsetMax = Vector2.zero;
            var xTmp = UIBuilder.Tmp(lGo, "×", 13f, TextAnchor.MiddleCenter, Theme.Text);
            xTmp.raycastTarget = false;
            UI.ClickHandler.Attach(xGo, CloseDialog);
        }

        // A stable-ish fingerprint of the current multi-selection (count + span) so the batch
        // dialog auto-opens once per distinct selection.
        // A straight run = all selected floors share (nearly) one heading and none is a midspin.
        private static bool SelectionIsStraight()
        {
            scnEditor ed = null;
            try { ed = scnEditor.instance; } catch { }
            if (ed == null) return true;
            try
            {
                var sel = ed.selectedFloors;
                if (sel == null || sel.Count == 0) return true;
                float d0 = sel[0].floatDirection;
                foreach (var f in sel)
                {
                    if (f == null) continue;
                    if (f.midSpin) return false;
                    float diff = Mathf.Abs(Mathf.DeltaAngle(d0, f.floatDirection));
                    if (diff > 1f) return false;
                }
            }
            catch { }
            return true;
        }

        private static long MultiSelSignature(scnEditor ed)
        {
            try
            {
                var sf = ed.selectedFloors;
                int count = sf.Count, mn = int.MaxValue, mx = int.MinValue;
                for (int i = 0; i < count; i++)
                {
                    int id = sf[i].seqID;
                    if (id < mn) mn = id;
                    if (id > mx) mx = id;
                }
                return ((long)count << 40) ^ ((long)mn << 20) ^ (long)mx;
            }
            catch { return 0; }
        }

        // Multi-tile pseudo: ask interval + style, then (later) lay pseudos across the selection.
        // Generation is NOT wired yet — Apply just records the request. Auto-opened from
        // TickPseudoTool when >1 tiles are selected with the pseudo tool active.
        private static void OpenPseudoBatchDialog(int tileCount)
        {
            if (_dialogGo != null) return;

            float w = _pseudoKind == PkAlong ? 440f : 320f;
            const float padX = 22f;
            var card = MakeFloatingCard("PseudoBatchDialog", w, _rebuildingBatch ? _batchDialogPos : BesideLastTile(w));

            _pseudoBatchTileCount = tileCount;
            float y = -20f;
            if (_pseudoKind == PkAlong)
            {
                var sel = new System.Collections.Generic.List<int>();
                try { foreach (var f in scnEditor.instance.selectedFloors) if (f != null) sel.Add(f.seqID); } catch { }
                var head = MakeLabel(card, string.Format(Loc.T("Pseudo along path on {0} tiles"), tileCount), padX, y, 16f, Theme.Text, TextAnchor.UpperLeft);
                head.fontStyle = FontStyles.Bold;
                y -= 34f;
                MakeLabel(card, Loc.T("Pseudo angle") + " " + _pseudoTapAngle.ToString("0.###", CultureInfo.InvariantCulture) + "°",
                    padX, y, 13f, Theme.Text, TextAnchor.UpperLeft).rectTransform.sizeDelta = new Vector2(w - padX * 2f, 18f);
                y -= 24f;
                string preview = "";
                try { preview = ChordInsert.AlongPreview(scnEditor.instance, sel, _pseudoTapAngle); } catch { }
                var pl = MakeLabel(card, preview, padX, y, 11f, Theme.TextMuted, TextAnchor.UpperLeft);
                pl.enableWordWrapping = true;
                float ph = Mathf.Max(16f, pl.GetPreferredValues(preview, w - padX * 2f, 0f).y);
                pl.rectTransform.sizeDelta = new Vector2(w - padX * 2f, ph);
                y -= ph + 18f;
                /* Every layout keeps the timing; they differ in where the path goes (the ghost tiles
                   show it). Picked one is lit. Equal widths spanning the text column, so the row
                   lines up with the labels on both edges. */
                MakeLabel(card, Loc.T("Twirls"), padX, y, 13f, Theme.Text, TextAnchor.UpperLeft);
                y -= 26f;
                const float gap = 8f;
                int nl = AlongTwirlNames.Length;
                float bw = (w - padX * 2f - gap * (nl - 1)) / nl;
                for (int t = 0; t < nl; t++)
                {
                    var lay = (ChordMath.AlongTwirls)t;
                    MakeButton(card, Loc.T(AlongTwirlNames[t]), lay == _alongTwirls ? BtnKind.Positive : BtnKind.Neutral,
                        new Vector2(-(padX + (nl - 1 - t) * (bw + gap)), y), () => { _alongTwirls = lay; RebuildPseudoBatchDialog(); });
                    ((RectTransform)card.GetChild(card.childCount - 1)).sizeDelta = new Vector2(bw, 32f);
                }
                y -= 32f + 16f;
                MakeCheckbox(card, Loc.T("Twirl on the first tile"), padX, y, w, () => _alongFirst, v => _alongFirst = v);
                y -= 22f + 22f;
                float ax = -padX;
                ax -= MakeButton(card, Loc.T("Apply"), BtnKind.Positive, new Vector2(ax, y),
                    () => OnSelection((ed, seqs) => ChordInsert.Along(ed, seqs, _pseudoTapAngle, _alongTwirls, _alongFirst))) + 10f;
                MakeButton(card, Loc.T("Cancel"), BtnKind.Neutral, new Vector2(ax, y), CloseDialog);
                y -= 34f + 18f;
                card.sizeDelta = new Vector2(w, -y);
                AttachFloatingChrome(card);
                return;
            }
            if (_pseudoKind == PkFlip || _pseudoKind == PkKeep)
            {
                // Flip and keep work tile by tile: no interval or style, one button per action.
                var head = MakeLabel(card, string.Format(Loc.T(_pseudoKind == PkFlip ? "Flip direction on {0} tiles" : "Keep direction on {0} tiles"),
                    tileCount), padX, y, 16f, Theme.Text, TextAnchor.UpperLeft);
                head.fontStyle = FontStyles.Bold;
                y -= 40f;
                bool flip = _pseudoKind == PkFlip;
                // The spacing is the toolbar's Angle box: edit it here too, both stay in step.
                var angF = MakeLabeledField(card, Loc.T("Pseudo angle"), y, _pseudoAngleText, w, padX);
                y -= 42f;
                if (flip)
                    MakeButton(card, ChordInsert.GraceLabel(), BtnKind.Positive, new Vector2(-padX, y),
                        () => OnSelection((ed, seqs) => ChordInsert.Grace(ed, seqs, _pseudoUp)));
                else
                    MakeButton(card, ChordInsert.StackLabel(), BtnKind.Positive, new Vector2(-padX, y),
                        () => OnSelection((ed, seqs) => ChordInsert.Stack(ed, seqs, _pseudoUp)));
                var actGo = card.GetChild(card.childCount - 1).gameObject;
                var actLbl = actGo.GetComponentInChildren<TextMeshProUGUI>();
                angF.onValueChanged.AddListener(t =>
                {
                    SetPseudoAngleText(t);
                    if (_fPseudoTap != null) _fPseudoTap.SetTextWithoutNotify(_pseudoAngleText);
                    if (actLbl != null) actLbl.text = flip ? ChordInsert.GraceLabel() : ChordInsert.StackLabel();
                    FitToText(actGo, 34f);
                });
                y -= 42f;
                MakeButton(card, Loc.T("Cancel"), BtnKind.Neutral, new Vector2(-padX, y), CloseDialog);
                y -= 34f + 18f;
                card.sizeDelta = new Vector2(w, -y);
                AttachFloatingChrome(card);
                return;
            }
            var title = MakeLabel(card, string.Format(Loc.T("Pseudo across {0} tiles"), tileCount), padX, y, 16f, Theme.Text, TextAnchor.UpperLeft);
            title.fontStyle = FontStyles.Bold;
            y -= 34f;

            _fPseudoBatchInterval = MakeLabeledField(card, Loc.T("Pseudo interval"), y, _pseudoBatchIntervalStr, w, padX);
            y -= 40f;

            // Upwards/Sideways (directed excursions) only make sense on a STRAIGHT run — a tile
            // that already turns has no clean up/down. Off a straight selection, only Inline.
            if (SelectionIsStraight())
            {
                MakeSegmented3(card, Loc.T("Style"), Loc.T("Upwards"), Loc.T("Sideways"), Loc.T("Inline"), padX, y, w,
                    () => _pseudoBatchStyle, v => { _pseudoBatchStyle = v; RebuildPseudoBatchDialog(); });
                y -= 52f;
            }
            else
            {
                if (_pseudoBatchStyle != 2) _pseudoBatchStyle = 2; // force Inline
                MakeLabel(card, Loc.T("Style: Inline (selection isn't straight)"), padX, y, 13f, Theme.TextMuted, TextAnchor.UpperLeft);
                y -= 30f;
            }

            if (_pseudoBatchStyle == 1) // Sideways — pick the vertical drift
            {
                bool is90 = Mathf.Abs((float)_pseudoTapAngle - 90f) < 0.01f;
                if (is90)   // 90° square pseudos → up / inline / down
                {
                    MakeSegmented3(card, Loc.T("Sideways"), Loc.T("Upwards"), Loc.T("Inline"), Loc.T("Downwards"), padX, y, w,
                        () => _pseudoSidewaysVariant, v => _pseudoSidewaysVariant = v);
                    y -= 52f;
                }
                else        // non-90 → angled serpentine, inline not available
                {
                    if (_pseudoSidewaysVariant == 1) _pseudoSidewaysVariant = 0;
                    MakeSegmented(card, Loc.T("Sideways"), Loc.T("Upwards"), Loc.T("Downwards"), padX, y, w,
                        () => _pseudoSidewaysVariant == 2, v => _pseudoSidewaysVariant = v ? 2 : 0);
                    y -= 52f;
                    MakeLabel(card, string.Format(Loc.T("Angled at {0}° (inline needs 90°)."),
                        _pseudoTapAngle.ToString("0.##", CultureInfo.InvariantCulture)), padX, y, 11f, Theme.TextMuted, TextAnchor.UpperLeft)
                        .rectTransform.sizeDelta = new Vector2(w - padX * 2f, 16f);
                    y -= 30f;
                }
            }

            // Retune: rewrite the EXISTING pseudos in the selection to the submenu's tap angle
            // (midspin taps + serpentine U-turns; rhythm untouched).
            float rx = -padX;
            MakeButton(card, string.Format(Loc.T("Set pseudos to {0}°"),
                _pseudoTapAngle.ToString("0.##", CultureInfo.InvariantCulture)), BtnKind.Neutral, new Vector2(rx, y), () =>
            {
                scnEditor edd = null;
                try { edd = scnEditor.instance; } catch { }
                RetunePseudos(edd, _pseudoTapAngle);
                CloseDialog();
            });
            y -= 42f;

            float bx = -padX;
            bx -= MakeButton(card, Loc.T("Apply"), BtnKind.Positive, new Vector2(bx, y), () =>
            {
                ApplyPseudoBatch(tileCount);
                CloseDialog();
            }) + 10f;
            MakeButton(card, Loc.T("Cancel"), BtnKind.Neutral, new Vector2(bx, y), CloseDialog);
            y -= 34f + 18f;

            card.sizeDelta = new Vector2(w, -y);
            AttachFloatingChrome(card);
        }

        // Tile menu → Repeat…: how many copies, with or without events, each turned a further
        // step (Magic Shape style). Remembered for the session.
        private static int _repeatCount = 1;
        private static bool _repeatEvents = true;
        private static string _repeatRotate = "0";

        internal static void OpenRepeatDialog()
        {
            if (_canvasGo == null) return;
            CloseDialog();
            int n = 0;
            bool canRotate = true;
            try { n = scnEditor.instance.selectedFloors.Count; canRotate = !ADOBase.lm.isOldLevel; } catch { }

            const float w = 320f, padX = 22f;
            var card = MakeFloatingCard("RepeatDialog", w, _batchDialogPos);
            float y = -20f;
            MakeLabel(card, string.Format(Loc.T("Repeat {0} tiles"), n), padX, y, 16f, Theme.Text, TextAnchor.UpperLeft)
                .fontStyle = FontStyles.Bold;
            y -= 40f;
            var countF = MakeLabeledField(card, Loc.T("Times"), y, _repeatCount.ToString(CultureInfo.InvariantCulture), w, padX);
            y -= 40f;
            TMP_InputField rotF = null;
            if (canRotate)
            {
                rotF = MakeLabeledField(card, Loc.T("Rotate each copy by (°)"), y, _repeatRotate, w, padX);
                y -= 40f;
            }
            MakeCheckbox(card, Loc.T("Copy events"), padX, y, w, () => _repeatEvents, v => _repeatEvents = v);
            y -= 42f;
            float bx = -padX;
            bx -= MakeButton(card, Loc.T("Apply"), BtnKind.Positive, new Vector2(bx, y), () =>
            {
                _repeatCount = Mathf.Clamp(ParseInt(countF, _repeatCount), 1, 64);
                double rot = 0.0;
                if (rotF != null && ExprEval.TryParseDouble(rotF.text, out var d)) { rot = d; _repeatRotate = rotF.text; }
                int count = _repeatCount;
                bool events = _repeatEvents;
                OnSelection((ed, _) => SelectionOps.Repeat(ed, count, events, rot));
            }) + 10f;
            MakeButton(card, Loc.T("Cancel"), BtnKind.Neutral, new Vector2(bx, y), CloseDialog);
            y -= 34f + 18f;
            card.sizeDelta = new Vector2(w, -y);
            AttachFloatingChrome(card);
        }

        private static void OnSelection(Action<scnEditor, System.Collections.Generic.List<int>> act)
        {
            scnEditor ed = null;
            var seqs = new System.Collections.Generic.List<int>();
            try { ed = scnEditor.instance; foreach (var f in ed.selectedFloors) if (f != null) seqs.Add(f.seqID); } catch { }
            CloseDialog();
            if (ed != null && seqs.Count > 0) act(ed, seqs);
        }

        // Rebuild the batch dialog in place (style toggle swaps the Sideways sub-selector in/out),
        // preserving the interval the user typed.
        private static void RebuildPseudoBatchDialog()
        {
            try { if (_fPseudoBatchInterval != null) _pseudoBatchIntervalStr = _fPseudoBatchInterval.text; } catch { }
            CloseDialog();
            _rebuildingBatch = true;
            try { OpenPseudoBatchDialog(_pseudoBatchTileCount); } finally { _rebuildingBatch = false; }
        }

        /* A fresh open sits just right of the last selected tile (tiles live mid-screen, so a
           centred dialog covered them), centred vertically; a rebuild keeps where it already is.
           Viewport, not screen, coordinates: the render-scale option points the camera at a
           smaller texture. */
        private static bool _rebuildingBatch;
        private static Vector2 BesideLastTile(float w)
        {
            try
            {
                var ed = scnEditor.instance;
                scrFloor last = null;
                foreach (var f in ed.selectedFloors) if (f != null && (last == null || f.seqID > last.seqID)) last = f;
                Camera cam = null;
                try { cam = ed.camera; } catch { }
                if (cam == null) cam = Camera.main;
                if (last == null || cam == null || _canvasRect == null) return _batchDialogPos;
                Vector3 v = cam.WorldToViewportPoint(last.transform.position);
                var r = _canvasRect.rect;
                float tileX = (v.x - 0.5f) * r.width;
                float half = r.width / 2f;
                return new Vector2(Mathf.Clamp(tileX + 70f + w / 2f, -half + w / 2f + 12f, half - w / 2f - 12f), 0f);
            }
            catch { return _batchDialogPos; }
        }

        private static readonly string[] BatchStyleNames = { "Upwards", "Sideways", "Inline" };
        // In ChordMath.AlongTwirls order: where each pair's Twirls go.
        private static readonly string[] AlongTwirlNames = { "All", "Pseudos", "Tiles", "None" };

        private static void ApplyPseudoBatch(int tileCount)
        {
            int interval = Mathf.Max(1, ParseInt(_fPseudoBatchInterval, 4));
            int keys = _pseudoN;               // key-count from the pseudo submenu
            string style = (_pseudoBatchStyle >= 0 && _pseudoBatchStyle < BatchStyleNames.Length)
                ? BatchStyleNames[_pseudoBatchStyle] : "Upwards";

            scnEditor ed = null;
            try { ed = scnEditor.instance; } catch { }
            if (ed == null) return;

            if (_pseudoBatchStyle == 2)      // Inline (battlements — already layout-preserving)
                GeneratePseudoBatchFlat(ed, interval, keys);
            else if (_pseudoBatchStyle == 0) // Upwards = the ㄹ serpentine REBUILD (user-confirmed
                GeneratePseudoBatchUpwards(ed, interval, keys); // July 16 — not the overlay)
            else
            {
                // Sideways: non-90 up/down = the LEANING SERPENTINE rebuild (user shape July 16 —
                // the overlay's tap fallback drifted into a staircase). 90° and Inline keep the
                // course-preserving overlay steps.
                bool is90 = Mathf.Abs((float)_pseudoTapAngle - 90f) < 0.01f;
                if (!is90 && _pseudoSidewaysVariant != 1)
                    BuildAlternatingRuns(ed, interval, keys, _pseudoSidewaysVariant == 2 ? -1 : +1);
                else
                    GeneratePseudoBatchOverlay(ed, interval, keys,
                        _pseudoSidewaysVariant == 1 ? 2 : _pseudoSidewaysVariant == 2 ? 3 : 1);
            }
        }

        // Sideways batch: the run CONTINUES its direction (no fold), with 90° pseudos drifting
        // up (staircase), staying inline, or drifting down. Up/down are deterministic absolute-
        // facing steps ([D±90, D], +1/−1 row, continue D); inline reuses the flat tab (90° only).
        private static void GeneratePseudoBatchSideways(scnEditor ed, int interval, int keys)
        {
            if (ed.lockPathEditing) { SapphireLog.Log("Batch pseudo: path editing locked"); return; }
            if (interval < 1) interval = 1;
            bool is90 = Mathf.Abs((float)_pseudoTapAngle - 90f) < 0.01f;

            // Non-90 up/down can't be a clean square staircase, so it uses the angled serpentine
            // (fold). Inline isn't possible for non-90 (and the dialog hides it there).
            if (!is90)
            {
                if (_pseudoSidewaysVariant == 1) { SapphireLog.Log("Sideways inline needs a 90° tap angle"); return; }
                BuildAngledSideways(ed, interval, _pseudoSidewaysVariant == 2 ? -1 : +1);
                return;
            }

            // 90°: square steps that keep the run direction — up = [D+90,D], down = [D−90,D],
            // inline = alternate up/down each pseudo (a level square wave). Rebuilt FORWARD.
            var seqs = new System.Collections.Generic.List<int>();
            try { foreach (var f in ed.selectedFloors) seqs.Add(f.seqID); } catch { }
            if (seqs.Count == 0) { SapphireLog.Log("Batch pseudo: no selection"); return; }
            seqs.Sort();
            int n = seqs.Count, first = seqs[0];
            if (first <= 0) { SapphireLog.Log("Sideways: need a tile before the selection"); return; }

            SapphireLog.Log("Sideways square: n=" + n + " interval=" + interval + " variant=" + _pseudoSidewaysVariant);
            using (new SaveStateScope(ed))
            {
                double d = 0.0;
                try { d = ed.floors[first].floatDirection; } catch { }

                for (int i = n - 1; i >= 0; i--)   // delete the whole run, high→low
                {
                    scrFloor t = null;
                    try { var fl = ed.floors; if (seqs[i] >= 0 && seqs[i] < fl.Count) t = fl[seqs[i]]; } catch { }
                    if (t == null) continue;
                    try { ed.DeselectFloors(); ed.SelectFloor(t, false); if (ed.SelectionIsSingle()) ed.DeleteSingleSelection(false); } catch { }
                }
                scrFloor prev = null;
                try { prev = ed.floors[first - 1]; } catch { }
                if (prev == null) { SapphireLog.Log("Sideways: lost predecessor"); return; }
                try { ed.DeselectFloors(); ed.SelectFloor(prev, false); } catch { }

                int seq = first - 1;
                int initialSpin = 1; try { initialSpin = prev.isCCW ? 1 : -1; } catch { }
                int spinAtFirst = initialSpin * (((interval - 1) % 2 == 0) ? 1 : -1);
                var twirlSeqs = new System.Collections.Generic.List<int>();
                int pseudoIndex = 0;
                for (int beat = 0; beat < n; beat++)
                {
                    if ((beat + 1) % interval == 0)
                    {
                        int stepSign = (_pseudoSidewaysVariant == 0) ? +1
                            : (_pseudoSidewaysVariant == 2) ? -1
                            : ((pseudoIndex % 2 == 0) ? +1 : -1);   // inline alternates up/down
                        int firstSeq = seq + 1;
                        AppendAbs(ed, Norm360(d + stepSign * 90.0)); seq++;   // step up/down tile
                        AppendAbs(ed, Norm360(d)); seq++;                     // continue the run
                        // up/down staircases need a swirl on BOTH tiles; inline (square wave) needs
                        // just the first. First tile of the first pseudo is parity-gated.
                        if (_pseudoSidewaysVariant != 1) twirlSeqs.Add(firstSeq);   // 2nd tile (up/down)
                        if (pseudoIndex != 0 || spinAtFirst != stepSign) twirlSeqs.Add(firstSeq - 1); // 1st tile
                        pseudoIndex++;
                    }
                    else
                    {
                        AppendAbs(ed, Norm360(d)); seq++;
                    }
                }
                foreach (var s in twirlSeqs) if (s >= first && s <= seq) AddTwirl(ed, s);
                try { ed.RemakePath(true, true); } catch { }
            }
        }

        // Three-way segmented selector (int-indexed), sibling of MakeSegmented.
        private static void MakeSegmented3(Transform card, string label, string a, string b, string c,
            float x, float y, float cardW, Func<int> getI, Action<int> setI)
        {
            MakeLabel(card, label, x, y, 12f, Theme.TextMuted, TextAnchor.UpperLeft)
                .rectTransform.sizeDelta = new Vector2(cardW - x * 2f, 16f);

            float rowY = y - 18f, gap = 6f;
            float btnW = (cardW - x * 2f - gap * 2f) / 3f;
            var bgs = new RoundedRectGraphic[3];
            bgs[0] = MakeSegButton(card, new Vector2(x, rowY), btnW, a);
            bgs[1] = MakeSegButton(card, new Vector2(x + (btnW + gap), rowY), btnW, b);
            bgs[2] = MakeSegButton(card, new Vector2(x + (btnW + gap) * 2f, rowY), btnW, c);
            Action refresh = () =>
            {
                int sel = getI();
                var on = ActiveFill;
                var off = UI.Theme.ButtonBg;
                for (int i = 0; i < 3; i++) if (bgs[i] != null) bgs[i].color = (i == sel) ? on : off;
            };
            for (int i = 0; i < 3; i++)
            {
                int idx = i;
                UI.ClickHandler.Attach(bgs[i].gameObject, () => { setI(idx); refresh(); });
            }
            refresh();
        }

        // Rebuild the dialog in place (used when the Pseudo checkbox swaps the field set).
        private static void RebuildDialog()
        {
            CloseDialog();
            OpenDialog();
        }

        private static void Generate()
        {
            if (_circleKind == KindPseudoCircle)
                GeneratePseudoCircle(ParseInt(_fPerRound, 16), ParseInt(_fPairs, 16), ParseDouble(_fPseudoAngle, 22.5),
                    ParseDouble(_fSpacing, 200.0), _keepBpm, _pcOtherWay);
            else if (_circleKind == KindStar)
            {
                int perRound = ParseInt(_fPerRound, 6);
                int interval = ParseInt(_fInterval, 4);
                double pseudoAngle = ParseDouble(_fPseudoAngle, 22.5);
                GenerateMagicshape(perRound, interval, pseudoAngle, _midspinPseudos, _keepBpm, _innerAngle);
            }
            else
            {
                double degrees = ParseDouble(_fDegrees, 360.0);
                int tileCount = ParseInt(_fTileCount, 24);
                GenerateCircle(degrees, tileCount, _keepBpm, _innerAngle);
            }
        }

        // Plain circle path: tileCount tiles trace `degrees` as a monotonic facing sequence
        // (each ±step, step = degrees/tileCount). Outer (Reverse off) = -step, Inner = +step
        // (same convention as the mid-spin circle). KeepBpm makes each tile one base beat.
        private static void GenerateCircle(double degrees, int tileCount, bool keepBpm, bool innerAngle)
        {
            scnEditor ed = null;
            try { ed = scnEditor.instance; } catch { }
            if (ed == null) return;
            int buildSeq;
            try
            {
                if (ed.lockPathEditing) { SapphireLog.Log("Toolbar: path editing is locked"); return; }
                if (!ed.SelectionIsSingle())
                { SapphireLog.Log("Toolbar: select exactly one tile to build the shape from"); return; }
                buildSeq = ed.selectedFloors[0].seqID;
            }
            catch { return; }

            tileCount = Mathf.Clamp(tileCount, 1, 20000);
            if (System.Math.Abs(degrees) < 0.01) degrees = 360.0;
            double step = degrees / tileCount;
            double signedStep = innerAngle ? step : -step;
            double dir; try { dir = ed.selectedFloors[0].floatDirection; } catch { dir = 0.0; }

            try
            {
                using (new SaveStateScope(ed))
                {
                    double a = 0.0;
                    for (int i = 0; i < tileCount; i++) { a += signedStep; AppendAbs(ed, dir + a); }
                    double m = (180.0 - signedStep) / 180.0;
                    if (keepBpm && m > 0.01)
                    {
                        int lastSeq = ed.selectedFloors.Count > 0 ? ed.selectedFloors[0].seqID : buildSeq;
                        AddSetSpeed(ed, buildSeq, m);
                        if (lastSeq > buildSeq) AddSetSpeed(ed, lastSeq, 1.0 / m);
                        try { ed.RemakePath(true, true); } catch { }
                    }
                }
            }
            catch (Exception ex) { SapphireLog.Log("Toolbar: generate circle failed: " + ex); }
        }

        /* Pseudo circle: a circle made only of 2-hit pseudos. A pair is [a, S − a] with S = 360 − 360/N,
           so it turns 360/N and N pairs close the round. A small a folds each pair back over the one
           before (the pseudo sweep nearly reverses the path), so ScaleRadius stretches the jump into
           each pair's first tile to `spacing`% of the radius in effect and puts that radius back on its
           second tile: the pair's own two tiles stay a tile apart (IL 3.4.0, ApplyEventsToFloors: a
           floor's radiusScale lengthens the segment INTO it by (scale − 1) × tileSize, and the planet
           orbits at its next floor's radiusScale). The anchor is pair 0's first tile and the tile
           after the last pair is the next pair's would-be start, so both get the wide radius too, and
           the old one comes back on the tile after that. Keep BPM: a pair is S/180 beats, so SetSpeed
           ×S/180 on the anchor makes each one beat. The way it curves follows the planet's spin, so
           the other way is a Twirl on the anchor and one on the last tile (same spin after it). */
        private static bool PseudoCirclePair(int perRound, double a, out double b, out double S)
        {
            S = 360.0 - 360.0 / Mathf.Clamp(perRound, 2, 720);
            b = S - a;
            return a >= 0.5 && b >= 0.5;
        }

        private static string PseudoCircleInfo()
        {
            int n = ParseInt(_fPerRound, 16);
            double a = ParseDouble(_fPseudoAngle, 22.5);
            if (!PseudoCirclePair(n, a, out double b, out double S))
                return string.Format(Loc.T("The pseudo angle must be between 0.5° and {0}°"), Num(S - 0.5));
            string s = string.Format(Loc.T("Each pair: {0}° + {1}° = {2}° ({3} beats)"), Num(a), Num(b), Num(S), Num(S / 180.0));
            if (_keepBpm) s += "\n" + string.Format(Loc.T("Keep BPM: SetSpeed ×{0}, one pair per beat"), Num(S / 180.0));
            return s;
        }

        private static string Num(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

        private static void GeneratePseudoCircle(int perRound, int pairs, double a, double spacing, bool keepBpm, bool otherWay)
        {
            scnEditor ed = null;
            try { ed = scnEditor.instance; } catch { }
            if (ed == null) return;
            int buildSeq;
            try
            {
                if (ed.lockPathEditing) { SapphireLog.Log("Toolbar: path editing is locked"); return; }
                if (!ed.SelectionIsSingle())
                { SapphireLog.Log("Toolbar: select exactly one tile to build the shape from"); return; }
                buildSeq = ed.selectedFloors[0].seqID;
            }
            catch { return; }
            if (!PseudoCirclePair(perRound, a, out double b, out double S))
            {
                try { ed.ShowNotification(PseudoCircleInfo(), null, 2f); } catch { }
                return;
            }
            pairs = Mathf.Clamp(pairs, 1, 2000);
            double dir; try { dir = ed.selectedFloors[0].floatDirection; } catch { dir = 0.0; }
            _radiusRestoreAt = -1;   // chaining from a circle's last tile: this circle spaces and restores it

            try
            {
                using (new SaveStateScope(ed))
                {
                    // The radius in effect before the anchor: the anchor's own ScaleRadius (a previous
                    // circle's exit gap, when chaining) is replaced below.
                    float r0 = MultitrackInsertWriter.RadiusAt(ed, Math.Max(buildSeq - 1, 0));
                    if (otherWay)
                    {
                        ToggleTwirl(ed, buildSeq);
                        ed.RemakePath(true, true);   // AppendRel reads the anchor's isCCW
                        ed.DeselectFloors();
                        ed.SelectFloor(ed.floors[buildSeq], false);
                    }
                    // The anchor takes the first pseudo sweep (appending sets the selected tile's exit).
                    for (int j = 0; j < pairs; j++) { dir = AppendRel(ed, a, dir); dir = AppendRel(ed, b, dir); }
                    int lastSeq = ed.selectedFloors.Count > 0 ? ed.selectedFloors[0].seqID : buildSeq + 2 * pairs;
                    if (otherWay) ToggleTwirl(ed, lastSeq);
                    if (Math.Abs(spacing - 100.0) > 0.01)
                    {
                        float wide = r0 * (float)(spacing / 100.0);
                        for (int j = 0; j < pairs; j++)
                        {
                            SetRadius(ed, buildSeq + 2 * j, wide);     // the jump into pair j
                            SetRadius(ed, buildSeq + 2 * j + 1, r0);   // its partner a tile away
                        }
                        SetRadius(ed, lastSeq, wide);                  // the jump out of the last pair
                        if (lastSeq + 1 >= ed.floors.Count) { _radiusRestoreAt = lastSeq; _radiusRestoreScale = r0; }
                        else if (!ed.events.Exists(e => e != null && e.floor == lastSeq + 1 && e.eventType == ADOFAI.LevelEventType.ScaleRadius))
                            SetRadius(ed, lastSeq + 1, r0);
                    }
                    if (keepBpm)
                    {
                        double m = S / 180.0;
                        AddSetSpeed(ed, buildSeq, m);
                        if (lastSeq > buildSeq) AddSetSpeed(ed, lastSeq, 1.0 / m);
                    }
                    try { ed.RemakePath(true, true); } catch { }
                }
            }
            catch (Exception ex) { SapphireLog.Log("Toolbar: generate pseudo circle failed: " + ex); }
        }

        // InsertFloatFloor/InsertCharFloor postfix: angleData.Insert(seq) creates floor seq + 1, so an
        // append right after the circle's last tile is seq == that tile. Anything else drops the restore.
        internal static void AfterFloorInserted(scnEditor ed, int sequenceID)
        {
            int t = _radiusRestoreAt;
            if (t < 0) return;
            _radiusRestoreAt = -1;
            if (sequenceID != t || ed == null) return;
            try
            {
                if (ed.events.Exists(e => e != null && e.floor == t + 1 && e.eventType == ADOFAI.LevelEventType.ScaleRadius)) return;
                SetRadius(ed, t + 1, _radiusRestoreScale);
                ed.RemakePath(true, true);
            }
            catch (Exception ex) { SapphireLog.Log("Toolbar: radius restore failed: " + ex.Message); }
        }

        private static void ToggleTwirl(scnEditor ed, int floor)
        {
            if (ed.events.RemoveAll(e => e != null && e.floor == floor && e.eventType == ADOFAI.LevelEventType.Twirl) == 0)
                AddTwirl(ed, floor);
        }

        private static void SetRadius(scnEditor ed, int floor, float scale)
        {
            ed.events.RemoveAll(e => e != null && e.floor == floor && e.eventType == ADOFAI.LevelEventType.ScaleRadius);
            var ev = new ADOFAI.LevelEvent(floor, ADOFAI.LevelEventType.ScaleRadius);
            ev["scale"] = scale;
            ed.events.Add(ev);
        }

        // ── generation ──────────────────────────────────────────────────────
        // Reproduces teoookr's "Star Calculator" magicshape from its own inputs: `perRound`
        // pseudo points (P), `interval` tiles between them (I), pseudo angle A. Regular-tile
        // relative angle R = 180 + (180 - 360/P)/I; each point is [A, R-A, R × (I-1)] — a pseudo
        // of angle A, its completion R-A, and I-1 base tiles. P points per generate. Emitting a
        // relative angle `rel` advances the absolute heading by 180-rel, reproducing the tool's
        // .adofai output exactly (P=5,I=4,A=30 → 30,177,207,207,207 × 5). Reverse (inner) uses
        // A -> 360-A. Mid-spin makes [A,R-A] a single 999. KeepBpm scales the run so each
        // regular tile / pseudo pair (both = R) is one base beat: SetSpeed ×(R/180) on the
        // anchor tile, inverse on the last tile.
        private static void GenerateMagicshape(int perRound, int interval, double pseudoAngle,
            bool midspin, bool keepBpm, bool innerAngle)
        {
            scnEditor ed = null;
            try { ed = scnEditor.instance; } catch { }
            if (ed == null) return;
            int buildSeq;
            try
            {
                if (ed.lockPathEditing) { SapphireLog.Log("Toolbar: path editing is locked"); return; }
                if (!ed.SelectionIsSingle())
                { SapphireLog.Log("Toolbar: select exactly one tile to build the shape from"); return; }
                buildSeq = ed.selectedFloors[0].seqID;
            }
            catch { return; }

            perRound = Mathf.Clamp(perRound, 2, 720);
            interval = Mathf.Clamp(interval, 1, 200);

            // Regular-tile relative angle: solved so each point nets 360/perRound (verified vs
            // the tool: P=5,I=4→207; P=4→202.5; P=3→195). Old 180+180/P ignored the interval.
            double R = 180.0 + (180.0 - 360.0 / perRound) / interval;
            // Reverse flips the spike inward while keeping the point's net advance (so the base
            // circle is unchanged): pseudo angle A -> 360-A, completion stays R-A.
            double A = innerAngle ? 360.0 - pseudoAngle : pseudoAngle;

            // Track the heading ourselves for the star (AppendRel); the midspin path writes
            // absolute facings, so it only needs the selected tile's starting facing.
            double dir; try { dir = ed.selectedFloors[0].floatDirection; } catch { dir = 0.0; }

            try
            {
                using (new SaveStateScope(ed)) // whole batch = one undo (changingState nests)
                {
                    if (midspin)
                    {
                        // Reference mid-spin circle (matches a real .adofai): a smooth circle of
                        // perRound×interval tiles whose facing rises by `step` each, with a
                        // [tab, midspin] pair before every group of `interval`. The tab follows
                        // the pseudo angle — its facing = running + (180 - pseudoAngle) — so it
                        // spikes out at that angle, not perpendicular.
                        double step = 360.0 / (perRound * interval);
                        // Outer (Reverse off) = -step (facing decreases, per the outermidspin
                        // reference); Inner = +step. The tab facing (+180-pseudoAngle) is the same.
                        double signedStep = innerAngle ? step : -step;
                        double a = 0.0;
                        for (int p = 0; p < perRound; p++)
                        {
                            AppendAbs(ed, dir + a + (180.0 - pseudoAngle)); // tab
                            AppendMidspin(ed);                              // spin on its tip
                            for (int g = 0; g < interval; g++) { a += signedStep; AppendAbs(ed, dir + a); }
                        }
                        if (keepBpm)
                        {
                            double m = (180.0 - signedStep) / 180.0; // each smooth tile = one base beat
                            if (m > 0.01)
                            {
                                int lastSeq = ed.selectedFloors.Count > 0 ? ed.selectedFloors[0].seqID : buildSeq;
                                AddSetSpeed(ed, buildSeq, m);   // the SELECTED tile (not the midspin/first tab)
                                if (lastSeq > buildSeq) AddSetSpeed(ed, lastSeq, 1.0 / m);
                                try { ed.RemakePath(true, true); } catch { }
                            }
                        }
                    }
                    else
                    {
                        for (int g = 0; g < perRound; g++)
                        {
                            dir = AppendRel(ed, A, dir);       // sharp star point (in/out)
                            dir = AppendRel(ed, R - A, dir);   // its completion
                            for (int k = 0; k < interval - 1; k++)
                                dir = AppendRel(ed, R, dir);   // base-arc tiles
                        }
                        if (keepBpm && R > 1.0)
                        {
                            int lastSeq = ed.selectedFloors.Count > 0 ? ed.selectedFloors[0].seqID : buildSeq;
                            double m = R / 180.0;
                            AddSetSpeed(ed, buildSeq, m);                        // anchor → each tile one base beat
                            if (lastSeq > buildSeq) AddSetSpeed(ed, lastSeq, 1.0 / m); // last shape tile → restore
                            try { ed.RemakePath(true, true); } catch { }
                        }
                    }
                }
            }
            catch (Exception ex) { SapphireLog.Log("Toolbar: generate failed: " + ex); }
        }

        // Append a tile at ADOFAI relative (charter) angle `rel` given the tracked absolute
        // heading `dir`: new absolute = dir ± (180-rel), sign from the current floor's isCCW
        // (same math as CreateArbitraryFloor). Returns the new heading. `dir` is tracked by the
        // caller so a midspin — whose floatDirection reads back as 999 — stays transparent.
        private static double AppendRel(scnEditor ed, double rel, double dir)
        {
            var sel = ed.selectedFloors;
            bool ccw = sel != null && sel.Count > 0 && sel[0].isCCW;
            double a = dir + (ccw ? -(180.0 - rel) : (180.0 - rel));
            ed.CreateFloorWithCharOrAngle((float)a, ArbitraryChar, false, false);
            return a;
        }

        // Insert a tile at an ABSOLUTE facing (angleData value), bypassing the relative/isCCW
        // math — used by the reference-matched mid-spin circle, whose facings are a monotonic
        // sequence the game reads directly.
        /* scnEditor.CreateFloor OVERLOADS "an absolute angle that points straight back" as
           BACKSPACE: FloorPointsBackwards(angle) → DeleteFloor(selected) and return, so the call
           DESTROYS a tile instead of appending one. Every builder here walks absolute facings and
           can land on that angle by arithmetic (the zip tool did, which is why zipping ate the
           clicked tile instead of replacing it).

           The game's test is Mathf.Approximately against |450 − entryangle°| % 360, so nudging a
           hundredth of a degree clears it — several orders above that tolerance, and far below
           anything visible in a chart. Reproduced exactly, including the game's own float-widened
           Rad2Deg constant, so the comparison matches its arithmetic rather than approximating it. */
        private const double GameRad2Deg = 57.295780181884766;

        private static double AvoidBackspaceAngle(scnEditor ed, double abs)
        {
            try
            {
                if (!ed.SelectionIsSingle()) return abs;
                scrFloor sel = ed.selectedFloors[0];
                if (sel == null) return abs;
                float a = (float)abs % 360f;
                float back = Mathf.Abs(450f - (float)(sel.entryangle * GameRad2Deg)) % 360f;
                if (!Mathf.Approximately(back, a)) return abs;
                SapphireLog.Log("Toolbar: angle " + abs.ToString("0.###") +
                                " would backspace tile " + sel.seqID + " — nudged");
                return abs + 0.01;
            }
            catch { return abs; }
        }

        // Returns whether a floor was actually added, so builders can stop instead of silently
        // chaining onto a tile that never appeared.
        internal static bool AppendAbs(scnEditor ed, double abs)
        {
            int before = -1;
            try { before = ed.floors.Count; } catch { }
            ed.CreateFloorWithCharOrAngle((float)AvoidBackspaceAngle(ed, abs), ArbitraryChar, false, false);
            if (before < 0) return true;   // couldn't measure; assume the game did its job
            int after = -1;
            try { after = ed.floors.Count; } catch { return true; }
            return after > before;
        }

        // A SetSpeed (multiplier) event on the given floor, added straight to the editor's
        // event array; the caller RemakePaths once to apply. The game reads speedType via
        // get_Item + `unbox.any SpeedType`, so it MUST be the boxed SpeedType enum (a string
        // throws / falls back to Bpm mode, which just recolours the tiles by a broken speed —
        // the "changes the track colour instead of a SetSpeed" symptom).
        // Shared with the Hz tool: a SetSpeed on one floor, written as a Multiplier (a BOXED
        // SpeedType enum — never a string, the game reads the field's runtime type).
        internal static void AddSetSpeed(scnEditor ed, int floorSeq, double multiplier)
        {
            try
            {
                // One SetSpeed per tile: fold into the tile's existing one. Stacked SetSpeeds
                // apply in order, so ×multiplier after it keeps the timing identical.
                var old = ed.events.Find(e => e != null && e.floor == floorSeq && e.eventType == ADOFAI.LevelEventType.SetSpeed);
                if (old != null)
                {
                    string key = old["speedType"] is SpeedType st && st == SpeedType.Bpm ? "beatsPerMinute" : "bpmMultiplier";
                    old[key] = (float)(Convert.ToDouble(old[key]) * multiplier);
                    return;
                }
                var ev = new ADOFAI.LevelEvent(floorSeq, ADOFAI.LevelEventType.SetSpeed);
                ev["speedType"] = SpeedType.Multiplier;
                ev["bpmMultiplier"] = (float)multiplier;
                ed.events.Add(ev);
            }
            catch (Exception ex) { SapphireLog.Log("Toolbar: add SetSpeed failed: " + ex.Message); }
        }

        internal static void AppendMidspin(scnEditor ed)
        {
            ed.CreateFloorWithCharOrAngle(MidspinAngle, '!', false, true);
        }

        // ── small UI helpers ────────────────────────────────────────────────

        private static TextMeshProUGUI MakeLabel(Transform card, string text, float x, float y,
            float size, Color color, TextAnchor anchor)
        {
            var go = new GameObject("Label", typeof(RectTransform));
            go.transform.SetParent(card, false);
            var r = (RectTransform)go.transform;
            r.anchorMin = r.anchorMax = new Vector2(0f, 1f);
            r.pivot = new Vector2(0f, 1f);
            r.anchoredPosition = new Vector2(x, y);
            r.sizeDelta = new Vector2(200f, 24f);
            return UIBuilder.Tmp(go, text, size, anchor, color);
        }

        private static TMP_InputField MakeLabeledField(Transform card, string label, float y,
            string initial, float cardW, float padX)
        {
            MakeLabel(card, label, padX, y, 14f, Theme.Text, TextAnchor.MiddleLeft)
                .rectTransform.sizeDelta = new Vector2(cardW - padX * 2f - 120f, 24f);

            var boxGo = new GameObject("Field", typeof(RectTransform));
            boxGo.transform.SetParent(card, false);
            var box = (RectTransform)boxGo.transform;
            box.anchorMin = box.anchorMax = new Vector2(1f, 1f);
            box.pivot = new Vector2(1f, 1f);
            box.anchoredPosition = new Vector2(-padX, y - 1f);
            box.sizeDelta = new Vector2(110f, 26f);
            var bg = boxGo.AddComponent<RoundedRectGraphic>();
            bg.Radius = UI.Theme.Overlays.Skin.Sizes.Radius;
            bg.color = UI.Theme.Field;
            bg.raycastTarget = true;

            var txtGo = new GameObject("Text", typeof(RectTransform));
            txtGo.transform.SetParent(boxGo.transform, false);
            var tr = (RectTransform)txtGo.transform;
            tr.anchorMin = Vector2.zero; tr.anchorMax = Vector2.one;
            tr.offsetMin = new Vector2(8f, 0f); tr.offsetMax = new Vector2(-8f, 0f);
            var txt = UIBuilder.Tmp(txtGo, initial, 14f, TextAnchor.MiddleLeft, Theme.Text);
            txt.richText = false;

            var input = UIBuilder.BuildInputField(boxGo, txt);
            UIBuilder.MakeNumericField(input);
            input.text = initial;
            return input;
        }

        private static void MakeCheckbox(Transform card, string label, float x, float y, float cardW,
            Func<bool> get, Action<bool> set)
        {
            var rowGo = new GameObject("CheckRow", typeof(RectTransform));
            rowGo.transform.SetParent(card, false);
            var rr = (RectTransform)rowGo.transform;
            rr.anchorMin = rr.anchorMax = new Vector2(0f, 1f);
            rr.pivot = new Vector2(0f, 1f);
            rr.anchoredPosition = new Vector2(x, y);
            rr.sizeDelta = new Vector2(cardW - x * 2f, 22f);
            // Invisible hit area over box + label.
            var hit = rowGo.AddComponent<RoundedRectGraphic>();
            hit.Radius = UI.Theme.Corner;
            hit.color = new Color(0f, 0f, 0f, 0f);
            hit.raycastTarget = true;

            var boxGo = new GameObject("Box", typeof(RectTransform));
            boxGo.transform.SetParent(rowGo.transform, false);
            var br = (RectTransform)boxGo.transform;
            br.anchorMin = br.anchorMax = new Vector2(0f, 0.5f);
            br.pivot = new Vector2(0f, 0.5f);
            br.anchoredPosition = new Vector2(0f, 0f);
            br.sizeDelta = new Vector2(18f, 18f);
            var boxBg = boxGo.AddComponent<RoundedRectGraphic>();
            boxBg.Radius = UI.Theme.Corner;
            boxBg.color = UI.Theme.Field;
            boxBg.BorderWidth = 1f;
            boxBg.BorderColor = UI.Theme.PanelBorder;
            boxBg.raycastTarget = false;

            var fillGo = new GameObject("Fill", typeof(RectTransform));
            fillGo.transform.SetParent(boxGo.transform, false);
            var fr = (RectTransform)fillGo.transform;
            fr.anchorMin = Vector2.zero; fr.anchorMax = Vector2.one;
            fr.offsetMin = new Vector2(3f, 3f); fr.offsetMax = new Vector2(-3f, -3f);
            var fill = fillGo.AddComponent<RoundedRectGraphic>();
            fill.Radius = 2f;
            fill.color = get() ? Theme.Accent : new Color(0f, 0f, 0f, 0f);
            fill.raycastTarget = false;

            var lblGo = new GameObject("Label", typeof(RectTransform));
            lblGo.transform.SetParent(rowGo.transform, false);
            var lr = (RectTransform)lblGo.transform;
            lr.anchorMin = new Vector2(0f, 0f); lr.anchorMax = new Vector2(1f, 1f);
            lr.offsetMin = new Vector2(26f, 0f); lr.offsetMax = new Vector2(0f, 0f);
            UIBuilder.Tmp(lblGo, label, 14f, TextAnchor.MiddleLeft, Theme.Text);

            UI.ClickHandler.Attach(rowGo, () =>
            {
                bool nv = !get();
                // Update the fill BEFORE set(): a set() that rebuilds the dialog destroys this
                // graphic, and touching it afterward would throw.
                fill.color = nv ? Theme.Accent : new Color(0f, 0f, 0f, 0f);
                set(nv);
            });
        }

        // The Star Calculator's "Reverse" control: a labelled two-option segmented toggle.
        // `getB` true = the second option (Inner) is selected.
        private static void MakeSegmented(Transform card, string label, string optA, string optB,
            float x, float y, float cardW, Func<bool> getB, Action<bool> setB)
        {
            MakeLabel(card, label, x, y, 12f, Theme.TextMuted, TextAnchor.UpperLeft)
                .rectTransform.sizeDelta = new Vector2(cardW - x * 2f, 16f);

            float rowY = y - 18f, gap = 8f;
            float btnW = (cardW - x * 2f - gap) / 2f;
            RoundedRectGraphic bgA = MakeSegButton(card, new Vector2(x, rowY), btnW, optA);
            RoundedRectGraphic bgB = MakeSegButton(card, new Vector2(x + btnW + gap, rowY), btnW, optB);
            Action refresh = () =>
            {
                bool b = getB();
                var on = ActiveFill;
                var off = UI.Theme.ButtonBg;
                if (bgA != null) bgA.color = b ? off : on;
                if (bgB != null) bgB.color = b ? on : off;
            };
            UI.ClickHandler.Attach(bgA.gameObject, () => { setB(false); refresh(); });
            UI.ClickHandler.Attach(bgB.gameObject, () => { setB(true); refresh(); });
            refresh();
        }

        private static RoundedRectGraphic MakeSegButton(Transform card, Vector2 pos, float width, string text)
        {
            var go = new GameObject("Seg", typeof(RectTransform));
            go.transform.SetParent(card, false);
            var r = (RectTransform)go.transform;
            r.anchorMin = r.anchorMax = new Vector2(0f, 1f);
            r.pivot = new Vector2(0f, 1f);
            r.anchoredPosition = pos;
            r.sizeDelta = new Vector2(width, 30f);
            var bg = go.AddComponent<RoundedRectGraphic>();
            bg.Radius = UI.Theme.Corner;
            bg.color = UI.Theme.ButtonBg;
            bg.raycastTarget = true;
            var lblGo = new GameObject("L", typeof(RectTransform));
            lblGo.transform.SetParent(go.transform, false);
            var lr = (RectTransform)lblGo.transform;
            lr.anchorMin = Vector2.zero; lr.anchorMax = Vector2.one;
            lr.offsetMin = Vector2.zero; lr.offsetMax = Vector2.zero;
            UIBuilder.Tmp(lblGo, text, 13f, TextAnchor.MiddleCenter, Theme.Text);
            return bg;
        }

        private enum BtnKind { Neutral, Positive }

        private static float MakeButton(Transform card, string label, BtnKind kind, Vector2 topRight, Action onClick)
        {
            var go = new GameObject("Btn", typeof(RectTransform));
            go.transform.SetParent(card, false);
            var r = (RectTransform)go.transform;
            r.anchorMin = r.anchorMax = new Vector2(1f, 1f);
            r.pivot = new Vector2(1f, 1f);
            r.anchoredPosition = topRight;

            var bg = go.AddComponent<RoundedRectGraphic>();
            bg.Radius = UI.Theme.Corner;
            if (kind == BtnKind.Positive)
            {
                bg.color = new Color(0.35f, 0.8f, 0.5f, 0.18f);
                bg.BorderWidth = 1f;
                bg.BorderColor = new Color(0.45f, 0.85f, 0.58f, 0.8f);
            }
            else bg.color = UI.Theme.ButtonBg;
            bg.raycastTarget = true;

            var lblGo = new GameObject("Label", typeof(RectTransform));
            lblGo.transform.SetParent(go.transform, false);
            var lr = (RectTransform)lblGo.transform;
            lr.anchorMin = Vector2.zero; lr.anchorMax = Vector2.one;
            lr.offsetMin = Vector2.zero; lr.offsetMax = Vector2.zero;
            var t = UIBuilder.Tmp(lblGo, label, 14f, TextAnchor.MiddleCenter, Theme.Text);

            float wBtn = Mathf.Max(90f, Mathf.Ceil(t.GetPreferredValues(label).x) + 34f);
            r.sizeDelta = new Vector2(wBtn, 32f);
            UI.ClickHandler.Attach(go, onClick);
            return wBtn;
        }

        private static int ParseInt(TMP_InputField f, int fallback)
        {
            if (f == null) return fallback;
            return ExprEval.TryParseInt(f.text, out var v) ? v : fallback;
        }

        private static double ParseDouble(TMP_InputField f, double fallback)
        {
            if (f == null) return fallback;
            return ExprEval.TryParseDouble(f.text, out var v) ? v : fallback;
        }

        private class CellHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
        {
            public RoundedRectGraphic Bg;
            public Color Base = UI.Theme.ButtonBg;
            public string Tip;
            public Func<string> Key;
            public void OnPointerEnter(PointerEventData e)
            {
                if (Bg != null) Bg.color = UI.Theme.ButtonHover;
                if (string.IsNullOrEmpty(Tip)) return;
                string key = null;
                try { key = Key?.Invoke(); } catch { }
                // Name bright, key in the line's muted gray.
                ShowToolTip(string.IsNullOrEmpty(key) ? Tip
                    : "<color=#" + ColorUtility.ToHtmlStringRGB(UI.Theme.Text) + ">" + Tip + "</color>   " + key);
            }
            public void OnPointerExit(PointerEventData e)
            {
                if (Bg != null) Bg.color = Base;
                HideToolTip();
            }
        }
    }

    /* The ESC that disarms a Sapphire tool must not ALSO run the game's ESC keybinds
       (deselect floors, etc.). The tool-swap keys need no suppression here: bare comma/
       period are unbound in the game (only Ctrl+,/. rotate floors, which we don't touch).
       Skipping HandleKeyboardActions for one press is tick-order-safe: whichever side
       runs first, the press is spent once. Popups keep their ESC (that branch lives
       inside the skipped method). */
    [HarmonyPatch(typeof(scnEditor), "HandleKeyboardActions")]
    internal static class ToolbarOwnedKeysPatch
    {
        private static bool Prefix(bool ___showingPopup)
        {
            try
            {
                if (!MainClass.EditorSuiteOn) return true;
                if (___showingPopup) return true;                       // ESC still closes popups
                if (Input.GetKeyDown(KeyCode.Escape))
                    return !EditorToolbar.EscDisarmsSomething;
                return true;
            }
            catch { return true; }
        }
    }
}
