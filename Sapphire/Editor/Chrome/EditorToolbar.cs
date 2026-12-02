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
        private static TMP_InputField _fPseudoBatchInterval;                 // multi-tile pseudo
        private static int _pseudoBatchStyle;   // 0 = Upwards, 1 = Sideways, 2 = Flat
        private static int _pseudoSidewaysVariant; // 0 = up staircase, 1 = inline, 2 = downwards
        private static int _pseudoBatchTileCount;  // remembered so the dialog can rebuild in place
        private static string _pseudoBatchIntervalStr = "4"; // survives a rebuild
        private static bool _wasPlayMode; // swallow the ESC that exited play mode
        private static long _lastMultiSig;       // dedups the auto-opened batch dialog
        private static bool _pseudoMode = true;  // Pseudo checkbox: true = star UI, false = circle
        private static bool _midspinPseudos;
        private static bool _keepBpm = true;
        private static bool _innerAngle;         // Reverse: pseudos point inward vs outward

        // pseudo tool
        private static bool _pseudoTool;
        private static int _pseudoN = 2;
        private static RoundedRectGraphic _pseudoCellBg;
        private static RoundedRectGraphic _cameraCellBg;   // camera-path overlay toggle (passive)
        private static RoundedRectGraphic _shapeLibCellBg; // shape library panel toggle (passive)
        private static GameObject _cameraMenuGo;           // camera submenu (Play all)
        /* Submenu motion. These are persistent objects toggled with SetActive, so the animation
           needs a clock — Tick already runs every frame, which is the one it gets. */
        private static float _pseudoMenuAnim = 1f, _cameraMenuAnim = 1f;
        private static bool _pseudoMenuWant, _cameraMenuWant;
        private static GameObject _pseudoMenuGo;
        private static readonly int[] PseudoNumbers = { 2, 3, 4, 5, 6, 8, 10, 12, 16 };
        private static readonly string[] PseudoAngles = { "1", "15", "22.5", "30", "90" };
        private static readonly RoundedRectGraphic[] _pseudoBtnBgs = new RoundedRectGraphic[9];
        private static TMP_InputField _fPseudoN;         // custom key-count input (Keys row)
        private static double _pseudoTapAngle = 30.0;   // tap angle for a converted pseudo
        private static bool _pseudoMidspin;          // add a trailing midspin (reverse direction)
        private static RoundedRectGraphic _pseudoMidspinBg;
        private static TMPro.TextMeshProUGUI _pseudoCounterLbl;   // level midspin count
        private static int _spinCountCd;                          // frames until the next angleData scan
        private static TMP_InputField _fPseudoTap;               // custom tap-angle input
        private static readonly RoundedRectGraphic[] _pseudoAngleBtnBgs = new RoundedRectGraphic[5];
        private static TMP_InputField _fPseudoCustom;            // optional per-tile angles (space-sep, >2 keys)
        private static bool _pseudoCustomAngles;                 // custom-angle mode (swaps the angle row for the text field)
        private static RoundedRectGraphic _pseudoCustomBg;       // the "Custom" toggle highlight
        private static GameObject _pseudoCustomFieldGo;          // custom-angle text field (shown only in custom mode)
        private static readonly System.Collections.Generic.List<GameObject> _pseudoPresetObjs
            = new System.Collections.Generic.List<GameObject>();  // preset buttons + tap box (hidden in custom mode)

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

            // ESC deselects an active tool (and closes the dialog) — but the ESC that exits
            // play mode must not leak here, or every armed tool dies on returning to edit.
            bool justLeftPlay = _wasPlayMode;
            _wasPlayMode = false;
            if (Input.GetKeyDown(KeyCode.Escape) && !justLeftPlay
                && !EditorEventPanel.SwallowsEsc && !UI.ConfirmBox.OwnsKeys)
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
                if (!_faActive) _faClicked = false;                 // rising edge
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
        private static void TickPseudoTool(scnEditor ed)
        {
            int selCount = 0;
            try { selCount = ed.selectedFloors != null ? ed.selectedFloors.Count : 0; } catch { }

            if (selCount > 1)
            {
                // Multiple tiles → batch-pseudo dialog (interval + style). Open once per distinct
                // multi-selection so it doesn't reopen every frame or fight click-to-navigate.
                long sig = MultiSelSignature(ed);
                if (sig != _lastMultiSig && _dialogGo == null)
                {
                    _lastMultiSig = sig;
                    OpenPseudoBatchDialog(selCount);
                }
                _selPrevFrame = -1;
                _pendingConvert = false;
            }
            else
            {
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
                            ConvertToPseudo(ed, tile, _pseudoN, _pseudoMidspin);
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

            /* Live midspin count for the level (999s in angleData). angleData holds one entry
               per tile, so this is a 20k-100k element scan on big community charts — running
               it every frame (and re-assigning the label unconditionally, which re-dirties the
               TMP mesh) was pure waste for a number that changes only on an edit. Scan on a
               cadence; the text compare keeps the mesh regen to actual changes and still
               repaints correctly if the label object is rebuilt. */
            if (_pseudoCounterLbl != null && --_spinCountCd <= 0)
            {
                _spinCountCd = 12;
                int spins = 0;
                try
                {
                    var ad = ed.levelData != null ? ed.levelData.angleData : null;
                    if (ad != null) for (int i = 0; i < ad.Count; i++) if (ad[i] == 999f) spins++;
                }
                catch { }
                string txt = "Total: " + spins;
                if (_pseudoCounterLbl.text != txt) _pseudoCounterLbl.text = txt;
            }
        }

        internal static void Dispose()
        {
            CloseDialog();
            if (_canvasGo != null) UnityEngine.Object.Destroy(_canvasGo);
            _canvasGo = null; _canvasRect = null; _barGo = null; _dialogGo = null; _hzCellBg = null;
            _fPerRound = _fInterval = _fPseudoAngle = null; _freeAngleCellBg = null;
            _pseudoCellBg = null; _cameraCellBg = null; _quickChartCellBg = null; _cameraMenuGo = null; _cameraGapsBg = null; _pseudoMenuGo = null; _pseudoMidspinBg = null;
            _pseudoMenuAnim = _cameraMenuAnim = 1f; _pseudoMenuWant = _cameraMenuWant = false;
            _pseudoCounterLbl = null; _fPseudoTap = null; _fPseudoCustom = null;
            _pseudoCustomBg = null; _pseudoCustomFieldGo = null; _pseudoPresetObjs.Clear(); _fPseudoN = null;
            _toolLabelGo = null; _toolLabelText = null; _tipGo = null; _tipText = null;
            _zipMenuGo = null; _zipCellBg = null; _fZipBeats = null; _magicCellBg = null; _trackCellBg = null; _decoCellBg = null;
            _shapeLibCellBg = null;
            for (int i = 0; i < _zipBtnBgs.Length; i++) _zipBtnBgs[i] = null;
            for (int i = 0; i < _pseudoAngleBtnBgs.Length; i++) _pseudoAngleBtnBgs[i] = null;
            for (int i = 0; i < _pseudoBtnBgs.Length; i++) _pseudoBtnBgs[i] = null;
        }

        // ── construction ────────────────────────────────────────────────────

        private static void Build()
        {
            _canvasGo = new GameObject("SapphireToolbar", typeof(RectTransform));
            UnityEngine.Object.DontDestroyOnLoad(_canvasGo);
            var canvas = _canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 953; // toolbar + its submenus stay above floating windows
            var scaler = _canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;
            _canvasGo.AddComponent<GraphicRaycaster>();
            _canvasRect = (RectTransform)_canvasGo.transform;

            const float cell = 32f, gap = 4f, pad = 5f, groupGap = 6f; // extra px between groups
            bool mods = _builtWithMods;      // MSM/MH cells present this build?
            bool sap = _builtWithSapphire;   // Sapphire's native tool cells present this build?
            _barGo = new GameObject("ToolBar", typeof(RectTransform));
            _barGo.transform.SetParent(_canvasGo.transform, false);
            var r = (RectTransform)_barGo.transform;
            r.anchorMin = r.anchorMax = new Vector2(0.5f, 1f);
            r.pivot = new Vector2(0.5f, 1f);
            r.anchoredPosition = new Vector2(0f, -10f);
            var bg = _barGo.AddComponent<RoundedRectGraphic>();
            bg.Radius = 7f;   // flatter, Adobe-suite look
            bg.color = new Color(0.10f, 0.10f, 0.12f, 0.96f);
            bg.BorderWidth = 1f;
            bg.BorderColor = new Color(1f, 1f, 1f, 0.09f);
            bg.raycastTarget = true; // toolbar swallows clicks under it

            // Grouped by function: build [Sapphire] + magic → generate [track/deco] → events →
            // view. Sapphire cells gate on FeatToolsSapphire, MSM/MH on FeatToolsMods; each cell
            // advances cx (gap within a group, gap+groupGap across a group boundary), and the bar
            // width is taken from the final right edge so any subset lays out tightly.
            float cx = pad;
            int prevGroup = -1;
            Func<int, string, string, Action<GameObject>, Action, RoundedRectGraphic> Place =
                (group, name, tip, draw, click) =>
                {
                    if (prevGroup != -1) cx += gap + (group != prevGroup ? groupGap : 0f);
                    var cbg = MakeToolCell(name, tip, cx, cell, draw, click);
                    cx += cell;
                    prevGroup = group;
                    return cbg;
                };

            if (sap)
            {
                Place(0, "ToolCircle", Loc.T("Circular path"), DrawCircleIcon, OpenDialog);
                _freeAngleCellBg = Place(0, "ToolFreeAngle", Loc.T("Free angle"), DrawAngleIcon, ToggleFreeAngle);
                _pseudoCellBg = Place(0, "ToolPseudo", Loc.T("Pseudo"), DrawPseudoIcon, TogglePseudo);
                _zipCellBg = Place(0, "ToolZip", Loc.T("Zip"), DrawZipIcon, ToggleZip);
                _shapeLibCellBg = Place(0, "ToolShapeLib", Loc.T("Shape library"), DrawShapeIcon, EditorShapeLibrary.Toggle);
            }
            if (mods)
            {
                _magicCellBg = Place(0, "ToolMagic", Loc.T("Magic shape (multiply / create / rotate)"), DrawMagicIcon, EditorMagicShape.Toggle);
                _trackCellBg = Place(1, "ToolTrack", Loc.T("Track tools (fades / explode / copies / generate)"), DrawTrackIcon, EditorTrackTools.Toggle);
                _decoCellBg = Place(1, "ToolDeco", Loc.T("Deco tools (flipbook / video / 3D / lyrics)"), DrawDecoIcon, EditorDecoTools.Toggle);
            }
            if (sap)
            {
                _inspCellBg = Place(2, "ToolInspector", Loc.T("Inspector (copy tile events)"), DrawDropperIcon, ToggleInspector);
                _cameraCellBg = Place(3, "ToolCamera", Loc.T("Camera path"), DrawCameraIcon, ToggleCameraPath);
                Place(3, "ToolVfx", Loc.T("VFX preview (ESC exits)"), DrawEyeOffIcon, EditorVfxPreview.Toggle);
                _hzCellBg = Place(4, "ToolHz", Loc.T("Hz tool"), DrawHzIcon, EditorHzTool.Toggle);
                _quickChartCellBg = Place(4, "ToolQuickChart",
                    Loc.T("Quickchart Mode"), DrawQIcon, ToggleQuickChart);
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
            _tipGo.SetActive(false);
        }

        private static void ShowToolTip(string tip)
        {
            if (_tipGo == null || _tipText == null) return;
            _tipText.text = tip;
            if (!_tipGo.activeSelf) _tipGo.SetActive(true);
        }

        private static void HideToolTip()
        {
            if (_tipGo != null && _tipGo.activeSelf) _tipGo.SetActive(false);
        }

        // Top-right "selected tool" chip. Hidden when no tool is active.
        private static void BuildToolLabel()
        {
            _toolLabelGo = new GameObject("ToolLabel", typeof(RectTransform));
            _toolLabelGo.transform.SetParent(_canvasGo.transform, false);
            var r = (RectTransform)_toolLabelGo.transform;
            r.anchorMin = r.anchorMax = new Vector2(1f, 1f);
            r.pivot = new Vector2(1f, 1f);
            r.anchoredPosition = new Vector2(-66f, -12f); // corner belongs to the master switch
            r.sizeDelta = new Vector2(150f, 30f);
            var bg = _toolLabelGo.AddComponent<RoundedRectGraphic>();
            bg.Radius = 8f;
            bg.color = new Color(0.07f, 0.07f, 0.09f, 0.9f);
            bg.BorderWidth = 1f;
            bg.BorderColor = new Color(UI.Theme.Accent.r, UI.Theme.Accent.g, UI.Theme.Accent.b, 0.5f);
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
            bg.color = new Color(0.10f, 0.10f, 0.12f, 0.92f);
            bg.BorderWidth = 1f;
            bg.BorderColor = new Color(1f, 1f, 1f, 0.14f);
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
            string tool = _pseudoTool ? Loc.T("Pseudo") + " · " + _pseudoN + "k"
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
        private static RoundedRectGraphic MakeToolCell(string name, string tip, float x, float cell,
            Action<GameObject> drawIcon, Action onClick)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(_barGo.transform, false);
            var r = (RectTransform)go.transform;
            r.anchorMin = r.anchorMax = new Vector2(0f, 0.5f);
            r.pivot = new Vector2(0f, 0.5f);
            r.anchoredPosition = new Vector2(x, 0f);
            r.sizeDelta = new Vector2(cell, cell);
            var bgc = go.AddComponent<RoundedRectGraphic>();
            bgc.Radius = 5f;
            bgc.color = new Color(1f, 1f, 1f, 0.05f);
            bgc.raycastTarget = true;
            var hover = go.AddComponent<CellHover>();
            hover.Bg = bgc;
            hover.Base = bgc.color;
            hover.Tip = tip;
            drawIcon(go);
            UI.ClickHandler.Attach(go, onClick);
            return bgc;
        }

        private static readonly Color IconCol = new Color(0.82f, 0.82f, 0.86f, 1f);

        /* Shared stroke weight for the whole icon set. The bars used to run 2.2-3.2 and the
           outlines 1.8, which at a 22px cell fused into blobs — the shapes were unreadable
           long before they were wrong. */
        private const float Stroke = 1.5f;

        /* Arcs from chord bars (there is no curve primitive). Angles in DEGREES, standard math
           convention (0 = +x, counter-clockwise); the chord is over-drawn by one stroke width so
           consecutive segments overlap instead of leaving gaps at the joints. */
        private static void MakeArc(GameObject parent, Vector2 c, float r, float from, float to,
            int seg, float thick)
        {
            for (int i = 0; i < seg; i++)
            {
                float a0 = Mathf.Lerp(from, to, i / (float)seg) * Mathf.Deg2Rad;
                float a1 = Mathf.Lerp(from, to, (i + 1) / (float)seg) * Mathf.Deg2Rad;
                var p0 = c + new Vector2(Mathf.Cos(a0), Mathf.Sin(a0)) * r;
                var p1 = c + new Vector2(Mathf.Cos(a1), Mathf.Sin(a1)) * r;
                var d = p1 - p0;
                MakeBar(parent, (p0 + p1) * 0.5f, new Vector2(d.magnitude + thick, thick),
                    Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg);
            }
        }

        // Straight stroke between two points, so polylines read as paths instead of loose bars.
        private static void MakeLine(GameObject parent, Vector2 a, Vector2 b, float thick)
        {
            var d = b - a;
            MakeBar(parent, (a + b) * 0.5f, new Vector2(d.magnitude + thick * 0.5f, thick),
                Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg);
        }

        private static void MakeDot(GameObject parent, Vector2 pos, float size)
        {
            var g = new GameObject("Dot", typeof(RectTransform));
            g.transform.SetParent(parent.transform, false);
            var rr = (RectTransform)g.transform;
            rr.anchorMin = rr.anchorMax = new Vector2(0.5f, 0.5f);
            rr.pivot = new Vector2(0.5f, 0.5f);
            rr.anchoredPosition = pos;
            rr.sizeDelta = new Vector2(size, size);
            var dot = g.AddComponent<RoundedRectGraphic>();
            dot.Radius = size * 0.5f;
            dot.color = IconCol;
            dot.raycastTarget = false;
        }

        // Circular path: just the circle.
        private static void DrawCircleIcon(GameObject cell)
        {
            MakeRing(cell, Vector2.zero, 16.5f, Stroke, IconCol);
        }

        private static void MakeRing(GameObject parent, Vector2 pos, float dia, float thick, Color col)
        {
            var g = new GameObject("Ring", typeof(RectTransform));
            g.transform.SetParent(parent.transform, false);
            var rr = (RectTransform)g.transform;
            rr.anchorMin = rr.anchorMax = new Vector2(0.5f, 0.5f);
            rr.pivot = new Vector2(0.5f, 0.5f);
            rr.anchoredPosition = pos;
            rr.sizeDelta = new Vector2(dia, dia);
            var ring = g.AddComponent<RoundedRectGraphic>();
            ring.Radius = dia * 0.5f;
            ring.color = new Color(0f, 0f, 0f, 0f);
            ring.BorderWidth = thick;
            ring.BorderColor = col;
            ring.raycastTarget = false;
        }

        // Free angle: "∠" with the measure arc between its legs, the way an angle is annotated.
        private static void DrawAngleIcon(GameObject cell)
        {
            var vertex = new Vector2(-8f, -6.5f);
            MakeLine(cell, vertex, new Vector2(9f, -6.5f), Stroke);   // base leg
            MakeLine(cell, vertex, new Vector2(6f, 7f), Stroke);      // rising leg
            MakeArc(cell, vertex, 8.5f, 0f, 38.5f, 5, Stroke * 0.85f);
        }

        // Camera icon: body outline + lens dot + top bump.
        private static void DrawCameraIcon(GameObject cell)
        {
            var bodyGo = new GameObject("Body", typeof(RectTransform));
            bodyGo.transform.SetParent(cell.transform, false);
            var br = (RectTransform)bodyGo.transform;
            br.anchorMin = br.anchorMax = new Vector2(0.5f, 0.5f);
            br.pivot = new Vector2(0.5f, 0.5f);
            br.anchoredPosition = new Vector2(0f, -1.5f);
            br.sizeDelta = new Vector2(18f, 13f);
            var body = bodyGo.AddComponent<RoundedRectGraphic>();
            body.Radius = 3f;
            body.color = new Color(0f, 0f, 0f, 0f);
            body.BorderWidth = Stroke;
            body.BorderColor = new Color(0.82f, 0.82f, 0.86f, 1f);
            body.raycastTarget = false;
            MakeBar(cell, new Vector2(-3f, 6.5f), new Vector2(7f, 2.2f), 0f);    // top bump
            var lensGo = new GameObject("Lens", typeof(RectTransform));
            lensGo.transform.SetParent(cell.transform, false);
            var lr = (RectTransform)lensGo.transform;
            lr.anchorMin = lr.anchorMax = new Vector2(0.5f, 0.5f);
            lr.pivot = new Vector2(0.5f, 0.5f);
            lr.anchoredPosition = new Vector2(0f, -1.5f);
            lr.sizeDelta = new Vector2(6.5f, 6.5f);
            var lens = lensGo.AddComponent<RoundedRectGraphic>();
            lens.Radius = 3.25f;
            lens.color = new Color(0f, 0f, 0f, 0f);
            lens.BorderWidth = Stroke;
            lens.BorderColor = IconCol;
            lens.raycastTarget = false;
        }

        /* Crossed-out eye. A capsule (rounded rect) is not an eye — it reads as a pill. This is
           the real almond: two circular arcs meeting at points, from the circle through
           (±hw, 0) and (0, ±hh), so the lids actually come to a corner. */
        private static void DrawEyeOffIcon(GameObject cellGo)
        {
            const float hw = 9f, hh = 4.6f;
            float R = (hw * hw + hh * hh) / (2f * hh);   // radius of the lid arc
            float off = R - hh;                          // its centre, above/below the eye line
            float span = Mathf.Atan2(off, hw) * Mathf.Rad2Deg;
            MakeArc(cellGo, new Vector2(0f, -off), R, span, 180f - span, 7, Stroke);
            MakeArc(cellGo, new Vector2(0f, off), R, 180f + span, 360f - span, 7, Stroke);
            MakeRing(cellGo, Vector2.zero, 6.4f, Stroke, IconCol);   // iris
            MakeDot(cellGo, Vector2.zero, 2.2f);
            MakeBar(cellGo, Vector2.zero, new Vector2(21f, Stroke * 1.3f), 45f); // the cross-out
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
        // gaps between events (time-accurate) instead of playing back-to-back.
        private static RoundedRectGraphic _cameraGapsBg;

        private static void ShowCameraMenu()
        {
            _cameraMenuWant = true;
            if (_cameraMenuGo != null) { _cameraMenuGo.SetActive(true); SyncCameraGaps(); return; }
            const float pad = 7f, bh = 34f, gap = 5f, playW = 96f, selW = 92f, gapsW = 100f;
            _cameraMenuGo = new GameObject("CameraMenu", typeof(RectTransform));
            _cameraMenuGo.transform.SetParent(_canvasGo.transform, false);
            var r = (RectTransform)_cameraMenuGo.transform;
            r.anchorMin = r.anchorMax = new Vector2(0.5f, 1f);
            r.pivot = new Vector2(0.5f, 1f);
            r.anchoredPosition = new Vector2(0f, -64f); // below the bar, like the other submenus
            r.sizeDelta = new Vector2(pad * 2f + playW + gap + selW + gap + gapsW, bh + pad * 2f);
            var bg = _cameraMenuGo.AddComponent<RoundedRectGraphic>();
            bg.Radius = 12f;
            bg.color = new Color(0.07f, 0.07f, 0.09f, 0.9f);
            bg.BorderWidth = 1f;
            bg.BorderColor = new Color(1f, 1f, 1f, 0.12f);
            bg.raycastTarget = true;

            MakeCameraMenuBtn("PlayAll", Loc.T("▶ Play all"), pad, playW, bh, EditorCameraPath.PlayAll);
            MakeCameraMenuBtn("PlaySel", Loc.T("▶ Selected"), pad + playW + gap, selW, bh,
                EditorCameraPath.PlayAllFromSelection);
            _cameraGapsBg = MakeCameraMenuBtn("Gaps", Loc.T("Play Gaps"), pad + playW + gap + selW + gap, gapsW, bh,
                () => { EditorCameraPath.UseGaps = !EditorCameraPath.UseGaps; SyncCameraGaps(); });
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
            bg.Radius = 8f;
            bg.color = new Color(1f, 1f, 1f, 0.06f);
            bg.BorderWidth = 1f;
            bg.BorderColor = new Color(1f, 1f, 1f, 0.1f);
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
            if (_cameraGapsBg == null) return;
            _cameraGapsBg.color = EditorCameraPath.UseGaps
                ? new Color(UI.Theme.Accent.r, UI.Theme.Accent.g, UI.Theme.Accent.b, 0.45f)
                : new Color(1f, 1f, 1f, 0.06f);
        }

        // ── quick-chart mode toggle (a mode, not a click-tool: gates EditorQuickChart + hides
        // the timeline via Settings.FeatQuickChart). Cell icon is a plain 'Q' letter.
        private static RoundedRectGraphic _quickChartCellBg;
        private static bool _qcShown;

        /* Quick chart: a solid lightning bolt. Filled, not stroked — an outlined bolt reads as
           the zip tool's open zigzag at this size. The waist is set by how far the two inner
           The ⚡ silhouette: point at the top, jag out left, point at the bottom, jag out right.
           The two inner corners are the notches, and they are OFFSET PAST each other rather
           than mirrored through the centre — the left notch sits below the midline, the right
           one above it, so the halves overlap along the whole middle instead of meeting at a
           waist. Mirroring them (any pair of ±y) is what kept producing a pinch.

           Fill only, no outline pass: stroking the silhouette grew it by half a stroke on every
           side and rounded the tips, which made the one solid glyph in a stroked icon set even
           heavier than it already is. The ear-clipped fill closes on its own. */
        private static void DrawQIcon(GameObject cell)
        {
            var p = new[]
            {
                new Vector2( 2.0f,  9.3f),   // top point
                new Vector2(-6.2f,  0.7f),   // upper-left jag
                new Vector2(-1.0f, -2.6f),   // left notch, BELOW the midline
                new Vector2(-2.0f, -9.3f),   // bottom point
                new Vector2( 6.2f, -0.7f),   // lower-right jag
                new Vector2( 1.0f,  2.6f),   // right notch, ABOVE the midline
            };
            MakePoly(cell, p);
        }

        private static void MakePoly(GameObject parent, Vector2[] verts)
        {
            var g = new GameObject("Poly", typeof(RectTransform));
            g.transform.SetParent(parent.transform, false);
            var r = (RectTransform)g.transform;
            r.anchorMin = r.anchorMax = new Vector2(0.5f, 0.5f);
            r.pivot = new Vector2(0.5f, 0.5f);
            r.sizeDelta = Vector2.zero;   // verts are absolute offsets from the cell centre
            var poly = g.AddComponent<UI.PolyGraphic>();
            poly.color = IconCol;
            poly.raycastTarget = false;
            poly.SetPolygon(verts);
        }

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
                ? new Color(UI.Theme.Accent.r, UI.Theme.Accent.g, UI.Theme.Accent.b, 0.45f)
                : new Color(1f, 1f, 1f, 0.05f);
            _quickChartCellBg.color = rest;
            var hover = _quickChartCellBg.GetComponent<CellHover>();
            if (hover != null) hover.Base = rest;
        }

        private static void SyncCameraHighlight()
        {
            if (_cameraCellBg == null) return;
            var rest = EditorCameraPath.IsOn
                ? new Color(UI.Theme.Accent.r, UI.Theme.Accent.g, UI.Theme.Accent.b, 0.45f)
                : new Color(1f, 1f, 1f, 0.05f);
            _cameraCellBg.color = rest;
            var hover = _cameraCellBg.GetComponent<CellHover>();
            if (hover != null) hover.Base = rest;
        }

        private static RoundedRectGraphic _hzCellBg;

        internal static void SyncHzHighlight()
        {
            if (_hzCellBg == null) return;
            var rest = EditorHzTool.IsOpen
                ? new Color(UI.Theme.Accent.r, UI.Theme.Accent.g, UI.Theme.Accent.b, 0.45f)
                : new Color(1f, 1f, 1f, 0.05f);
            _hzCellBg.color = rest;
            var hover = _hzCellBg.GetComponent<CellHover>();
            if (hover != null) hover.Base = rest;
        }

        /* Hz tool: a SOLID eighth note, in the engraved style of the real glyph rather than a
           stroked outline — the same filled treatment as the quick-chart bolt beside it.
           Three filled parts: a slanted oval notehead, a straight stem off its right shoulder,
           and a flag that is a TAPERED polygon, thick where it leaves the stem and drawn to a
           point at its tail. A constant-width arc reads as a hook, not a flag; the taper is the
           whole character of the glyph. */
        private static void DrawHzIcon(GameObject cell)
        {
            // +Z is counter-clockwise in uGUI, and a notehead tilts UP to the right — a negative
            // angle here leans it the wrong way, which is the one thing that reads as "not a
            // note" at this size.
            MakeOval(cell, new Vector2(-3.6f, -6.6f), new Vector2(9.2f, 6.2f), 24f);
            MakeBar(cell, new Vector2(1.35f, 1.6f), new Vector2(2.5f, 16.4f), 0f);
            /* Flag outline, clockwise from where it leaves the stem top. The outer edge bows
               out to the right and down; the inner edge returns higher and closes into the
               stem, so the shape is fat at the top and tapers to the tail — the silhouette in
               the reference. Ear-clipped fill, so the outline just has to close. */
            MakePoly(cell, new[]
            {
                new Vector2( 2.4f,  9.8f),   // leaves the stem at the top
                new Vector2( 6.0f,  7.1f),   // outer edge: out…
                new Vector2( 8.3f,  3.4f),
                new Vector2( 8.6f, -0.6f),
                new Vector2( 7.4f, -4.2f),   // …down to the tail point
                new Vector2( 7.0f, -1.6f),   // inner edge returns, higher and tighter
                new Vector2( 6.4f,  1.4f),
                new Vector2( 4.6f,  4.2f),
                new Vector2( 2.4f,  5.9f),   // closes back into the stem
            });
        }

        /* Filled "stadium": a rotated rounded rect whose corner radius is half its short side.
           MakeDot is a circle and MakeBar's radius is a fixed 1.25 (a brick at this size), so
           neither can be a notehead — this is the missing fill primitive. */
        private static void MakeOval(GameObject parent, Vector2 pos, Vector2 size, float rot)
        {
            var g = new GameObject("Oval", typeof(RectTransform));
            g.transform.SetParent(parent.transform, false);
            var r = (RectTransform)g.transform;
            r.anchorMin = r.anchorMax = new Vector2(0.5f, 0.5f);
            r.pivot = new Vector2(0.5f, 0.5f);
            r.anchoredPosition = pos;
            r.sizeDelta = size;
            r.localRotation = Quaternion.Euler(0f, 0f, rot);
            var oval = g.AddComponent<RoundedRectGraphic>();
            oval.Radius = Mathf.Min(size.x, size.y) * 0.5f;
            oval.color = IconCol;
            oval.raycastTarget = false;
        }

        internal static void SyncShapeLibHighlight()
        {
            if (_shapeLibCellBg == null) return;
            var rest = EditorShapeLibrary.IsOpen
                ? new Color(UI.Theme.Accent.r, UI.Theme.Accent.g, UI.Theme.Accent.b, 0.45f)
                : new Color(1f, 1f, 1f, 0.05f);
            _shapeLibCellBg.color = rest;
            var hover = _shapeLibCellBg.GetComponent<CellHover>();
            if (hover != null) hover.Base = rest;
        }

        // Shape library: a regular pentagon, point up (the hexagon read as the magic-shape tool).
        private static void DrawShapeIcon(GameObject cell)
        {
            const float R = 9.2f;
            var p = new Vector2[5];
            for (int i = 0; i < 5; i++)
            {
                float a = (90f + i * 72f) * Mathf.Deg2Rad;
                p[i] = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * R;
            }
            for (int i = 0; i < 5; i++) MakeLine(cell, p[i], p[(i + 1) % 5], Stroke);
        }

        private static void MakeBar(GameObject parent, Vector2 pos, Vector2 size, float rot)
        {
            var g = new GameObject("Bar", typeof(RectTransform));
            g.transform.SetParent(parent.transform, false);
            var r = (RectTransform)g.transform;
            r.anchorMin = r.anchorMax = new Vector2(0.5f, 0.5f);
            r.pivot = new Vector2(0.5f, 0.5f);
            r.anchoredPosition = pos;
            r.sizeDelta = size;
            r.localRotation = Quaternion.Euler(0f, 0f, rot);
            var bar = g.AddComponent<RoundedRectGraphic>();
            bar.Radius = 1.25f;
            bar.color = new Color(0.82f, 0.82f, 0.86f, 1f);
            bar.raycastTarget = false;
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
                ? new Color(UI.Theme.Accent.r, UI.Theme.Accent.g, UI.Theme.Accent.b, 0.45f)
                : new Color(1f, 1f, 1f, 0.05f);
            _freeAngleCellBg.color = rest;
            var hover = _freeAngleCellBg.GetComponent<CellHover>();
            if (hover != null) hover.Base = rest;
        }

        // ── pseudo tool ─────────────────────────────────────────────────────
        // Select the tool, then left-click a tile to convert it into an N-hit pseudo (N
        // chosen in the submenu or with the matching number key). N in {2,3,4,5,6,8,10,12,16}.
        // Pseudo: two overlapping diamond tiles (a 2-key pseudo pair).
        private static void DrawPseudoIcon(GameObject cell)
        {
            MakeTile(cell, new Vector2(-4.5f, -2.5f), 9.5f, false);
            MakeTile(cell, new Vector2(4.5f, 2.5f), 9.5f, true);
        }

        private static void MakeTile(GameObject parent, Vector2 pos, float size, bool filled)
        {
            var g = new GameObject("Tile", typeof(RectTransform));
            g.transform.SetParent(parent.transform, false);
            var rr = (RectTransform)g.transform;
            rr.anchorMin = rr.anchorMax = new Vector2(0.5f, 0.5f);
            rr.pivot = new Vector2(0.5f, 0.5f);
            rr.anchoredPosition = pos;
            rr.sizeDelta = new Vector2(size, size);
            rr.localRotation = Quaternion.Euler(0f, 0f, 45f);
            var t = g.AddComponent<RoundedRectGraphic>();
            t.Radius = 2f;
            if (filled) { t.color = IconCol; }
            else
            {
                t.color = new Color(0f, 0f, 0f, 0f);
                t.BorderWidth = Stroke;
                t.BorderColor = IconCol;
            }
            t.raycastTarget = false;
        }

        private static void TogglePseudo()
        {
            if (_pseudoTool) DeactivatePseudo();
            else { DeactivateFreeAngle(); ClearEventTool(); DeactivateInspector(); DeactivateZip(); DeactivateCamera(); _pseudoTool = true; SyncPseudoHighlight(); ShowPseudoMenu(); } // one tool at a time
        }

        private static void DeactivatePseudo()
        {
            if (!_pseudoTool) return;
            _pseudoTool = false;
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
            if (_zipMenuGo != null) _zipMenuGo.SetActive(false);
        }

        // Minimal submenu: just the key count (zips start at 4k).
        private static void ShowZipMenu()
        {
            if (_zipMenuGo != null) { _zipMenuGo.SetActive(true); SyncZipMenuHighlight(); return; }
            const float bw = 34f, bgap = 5f, bpad = 7f, bh = 28f, labW = 42f;
            const float beatsLabW = 44f, beatsW = 48f;
            float beatsX = bpad + labW + ZipNumbers.Length * (bw + bgap) - bgap + 12f;
            float width = beatsX + beatsLabW + 4f + beatsW + bpad;

            _zipMenuGo = new GameObject("ZipMenu", typeof(RectTransform));
            _zipMenuGo.transform.SetParent(_canvasGo.transform, false);
            var r = (RectTransform)_zipMenuGo.transform;
            r.anchorMin = r.anchorMax = new Vector2(0.5f, 1f);
            r.pivot = new Vector2(0.5f, 1f);
            r.anchoredPosition = new Vector2(0f, -64f);
            r.sizeDelta = new Vector2(width, bh + bpad * 2f);
            var bg = _zipMenuGo.AddComponent<RoundedRectGraphic>();
            bg.Radius = 10f;
            bg.color = new Color(0.07f, 0.07f, 0.09f, 0.92f);
            bg.BorderWidth = 1f;
            bg.BorderColor = new Color(1f, 1f, 1f, 0.12f);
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
                bbg.Radius = 6f;
                bbg.color = new Color(1f, 1f, 1f, 0.05f);
                bbg.BorderWidth = 1f;
                bbg.BorderColor = new Color(1f, 1f, 1f, 0.1f);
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
            fbg.Radius = 5f;
            fbg.color = new Color(1f, 1f, 1f, 0.07f);
            fbg.BorderWidth = 1f;
            fbg.BorderColor = new Color(1f, 1f, 1f, 0.12f);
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
                    ? new Color(UI.Theme.Accent.r, UI.Theme.Accent.g, UI.Theme.Accent.b, 0.45f)
                    : new Color(1f, 1f, 1f, 0.05f);
            }
        }

        private static void SyncZipHighlight()
        {
            if (_zipCellBg == null) return;
            var rest = _zipTool
                ? new Color(UI.Theme.Accent.r, UI.Theme.Accent.g, UI.Theme.Accent.b, 0.45f)
                : new Color(1f, 1f, 1f, 0.05f);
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
                ? new Color(UI.Theme.Accent.r, UI.Theme.Accent.g, UI.Theme.Accent.b, 0.45f)
                : new Color(1f, 1f, 1f, 0.05f);
            _magicCellBg.color = rest;
            var hover = _magicCellBg.GetComponent<CellHover>();
            if (hover != null) hover.Base = rest;
        }

        // Magic shape: an actual magic circle — inscribed pentagram inside a ring, node dots on
        // the points. The old five loose dots read as a dice face.
        private static void DrawMagicIcon(GameObject cell)
        {
            const float R = 8.6f;
            MakeRing(cell, Vector2.zero, R * 2f + Stroke, Stroke * 0.8f,
                new Color(IconCol.r, IconCol.g, IconCol.b, 0.75f));
            var p = new Vector2[5];
            for (int i = 0; i < 5; i++)
            {
                float a = (90f + i * 72f) * Mathf.Deg2Rad;
                p[i] = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * (R - 1.2f);
            }
            // step by 2 → the pentagram's crossing chords
            for (int i = 0; i < 5; i++) MakeLine(cell, p[i], p[(i + 2) % 5], Stroke * 0.9f);
            for (int i = 0; i < 5; i++) MakeDot(cell, p[i], 2.6f);
        }

        private static RoundedRectGraphic _trackCellBg;

        internal static void SyncTrackToolsHighlight()
        {
            if (_trackCellBg == null) return;
            var rest = EditorTrackTools.IsOpen
                ? new Color(UI.Theme.Accent.r, UI.Theme.Accent.g, UI.Theme.Accent.b, 0.45f)
                : new Color(1f, 1f, 1f, 0.05f);
            _trackCellBg.color = rest;
            var hover = _trackCellBg.GetComponent<CellHover>();
            if (hover != null) hover.Base = rest;
        }

        // Track: a length of track the way it looks in-game — a run, a bend, a run — with the
        // tile seams ticked across it, rather than three disconnected bars.
        private static void DrawTrackIcon(GameObject cell)
        {
            var a = new Vector2(-9.5f, -6f);
            var b = new Vector2(-1.5f, -6f);
            var c = new Vector2(3.5f, 4.5f);
            var d = new Vector2(9.5f, 4.5f);
            MakeLine(cell, a, b, Stroke);
            MakeLine(cell, b, c, Stroke);
            MakeLine(cell, c, d, Stroke);
            MakeBar(cell, new Vector2(-5.5f, -6f), new Vector2(5f, Stroke * 0.8f), 90f);  // seams
            MakeBar(cell, new Vector2(6.5f, 4.5f), new Vector2(5f, Stroke * 0.8f), 90f);
        }

        private static RoundedRectGraphic _decoCellBg;

        internal static void SyncDecoToolsHighlight()
        {
            if (_decoCellBg == null) return;
            var rest = EditorDecoTools.IsOpen
                ? new Color(UI.Theme.Accent.r, UI.Theme.Accent.g, UI.Theme.Accent.b, 0.45f)
                : new Color(1f, 1f, 1f, 0.05f);
            _decoCellBg.color = rest;
            var hover = _decoCellBg.GetComponent<CellHover>();
            if (hover != null) hover.Base = rest;
        }

        // picture frame with a "sun" dot and a hill bar
        private static void DrawDecoIcon(GameObject cell)
        {
            MakeBar(cell, new Vector2(0f, 8f), new Vector2(18f, Stroke), 0f);
            MakeBar(cell, new Vector2(0f, -8f), new Vector2(18f, Stroke), 0f);
            MakeBar(cell, new Vector2(-8f, 0f), new Vector2(16f, Stroke), 90f);
            MakeBar(cell, new Vector2(8f, 0f), new Vector2(16f, Stroke), 90f);
            MakeDot(cell, new Vector2(-3f, 2.5f), 3f);
            MakeBar(cell, new Vector2(2f, -3.5f), new Vector2(9f, Stroke), 35f);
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
                using (new SaveStateScope(ed))
                    BuildSwirlRedirect(ed, tile, charters, +1, invertFirstParity: true);
            }
            catch (Exception ex) { SapphireLog.Log("Zip: failed: " + ex.Message); }
        }

        // Zip icon: two free-angle "∠"s stacked — the zip's compressed zigzag.
        /* Zip (드르륵): the dense accordion of alternating tiles it actually builds — a tight
           sawtooth run on a descending diagonal. The old four-bar "Z" was indistinguishable
           from the track tool's staircase. */
        private static void DrawZipIcon(GameObject cell)
        {
            /* Shallow teeth on a steep axis: with a deep swing the segments end up steeper than
               the run itself and the glyph reads as a vertical coil instead of a zip descending
               across the track. Keep amp well under the along-axis spacing. */
            const int teeth = 3;
            const float amp = 2.4f, half = 10.5f, tilt = -34f * Mathf.Deg2Rad;
            float cs = Mathf.Cos(tilt), sn = Mathf.Sin(tilt);
            var p = new Vector2[teeth * 2 + 1];
            for (int i = 0; i < p.Length; i++)
            {
                float t = Mathf.Lerp(-half, half, i / (float)(p.Length - 1));
                float v = (i & 1) == 0 ? -amp : amp;
                p[i] = new Vector2(t * cs - v * sn, t * sn + v * cs);
            }
            for (int i = 0; i < p.Length - 1; i++) MakeLine(cell, p[i], p[i + 1], Stroke);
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
                ? new Color(UI.Theme.Accent.r, UI.Theme.Accent.g, UI.Theme.Accent.b, 0.45f)
                : new Color(1f, 1f, 1f, 0.05f);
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

        // Eyedropper: small bulb, short barrel, long thin needle.
        private static void DrawDropperIcon(GameObject cellGo)
        {
            MakeDot(cellGo, new Vector2(6.5f, 6.5f), 4.4f);                      // bulb
            MakeBar(cellGo, new Vector2(3.5f, 3.5f), new Vector2(6.5f, 2.8f), 45f);  // barrel
            MakeBar(cellGo, new Vector2(-2.5f, -2.5f), new Vector2(10f, Stroke), 45f); // needle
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
        internal static void StampOnSelectedTile()
        {
            if (_eventTool < 0) return;
            scnEditor ed = null;
            try { ed = scnEditor.instance; } catch { }
            if (ed == null) return;
            scrFloor tile = null;
            try { tile = EditorPicks.Count > 0 ? ed.floors[EditorPicks.All[0]] : ed.SelectionIsSingle() ? ed.selectedFloors[0] : null; } catch { }
            if (tile != null) StampEvent(ed, tile);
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
                ? new Color(UI.Theme.Accent.r, UI.Theme.Accent.g, UI.Theme.Accent.b, 0.45f)
                : new Color(1f, 1f, 1f, 0.05f);
            _pseudoCellBg.color = rest;
            var hover = _pseudoCellBg.GetComponent<CellHover>();
            if (hover != null) hover.Base = rest;
        }

        private static void TickSubmenus()
        {
            if (_pseudoMenuGo != null
                && !UI.UiAnim.Step(_pseudoMenuGo, _pseudoMenuWant, ref _pseudoMenuAnim)
                && _pseudoMenuGo.activeSelf) _pseudoMenuGo.SetActive(false);
            if (_cameraMenuGo != null
                && !UI.UiAnim.Step(_cameraMenuGo, _cameraMenuWant, ref _cameraMenuAnim)
                && _cameraMenuGo.activeSelf) _cameraMenuGo.SetActive(false);
        }

        private static void ShowPseudoMenu()
        {
            _pseudoMenuWant = true;
            if (_pseudoMenuGo != null) { _pseudoMenuGo.SetActive(true); SyncPseudoMenuHighlight(); SyncPseudoMidspin(); return; }
            const float bw = 30f, bgap = 5f, bpad = 7f, bh = 28f, rowGap = 6f;
            const float labW = 42f, mspinW = 62f, cntW = 64f, presetW = 46f, presetGap = 5f;
            const float custTogW = 66f, tapW = 56f, nBoxW = 44f;
            int nNum = PseudoNumbers.Length, nAng = PseudoAngles.Length;

            float numX = bpad + labW;                          // buttons start after the row label
            float numRowW = nNum * (bw + bgap) - bgap;
            float nBoxX = numX + numRowW + 8f;                 // custom key-count field after the buttons
            float mspinX = nBoxX + nBoxW + 8f;
            float cntX = mspinX + mspinW + 8f;
            float row1W = cntX + cntW + bpad;
            float presetRowW = nAng * (presetW + presetGap) - presetGap;
            float tbX = numX + presetRowW + 8f;   // tap-angle textbox after the presets
            float custTogX = tbX + tapW + 8f;     // Custom toggle sits next to the tap/custom field
            float row2W = custTogX + custTogW + bpad;

            float width = Mathf.Max(row1W, row2W);
            float height = bpad + bh + rowGap + bh + bpad;   // 2 rows (angle row swaps for custom field)
            float row1Y = -bpad, row2Y = -bpad - bh - rowGap;
            float angX = numX;                    // angle content aligns under the key buttons

            _pseudoMenuGo = new GameObject("PseudoMenu", typeof(RectTransform));
            _pseudoMenuGo.transform.SetParent(_canvasGo.transform, false);
            var r = (RectTransform)_pseudoMenuGo.transform;
            r.anchorMin = r.anchorMax = new Vector2(0.5f, 1f);
            r.pivot = new Vector2(0.5f, 1f);
            r.anchoredPosition = new Vector2(0f, -64f); // below the tool bar
            r.sizeDelta = new Vector2(width, height);
            var bg = _pseudoMenuGo.AddComponent<RoundedRectGraphic>();
            bg.Radius = 10f;
            bg.color = new Color(0.07f, 0.07f, 0.09f, 0.92f);
            bg.BorderWidth = 1f;
            bg.BorderColor = new Color(1f, 1f, 1f, 0.12f);
            bg.raycastTarget = true;

            // Row 1: "keys" label + key-count buttons + custom-N field + midspin toggle + counter.
            MakeRowLabel(Loc.T("Keys"), bpad, row1Y, labW, bh);
            for (int i = 0; i < nNum; i++)
            {
                int num = PseudoNumbers[i];
                _pseudoBtnBgs[i] = MakeMiniBtn("N" + num, numX + i * (bw + bgap), row1Y, bw, bh,
                    num.ToString(), () => { _pseudoN = num; SyncPseudoMenuHighlight(); });
            }
            _fPseudoN = MakeMiniField("PseudoN", nBoxX, row1Y, nBoxW, bh, _pseudoN.ToString(),
                t =>
                {
                    if (ExprEval.TryParseInt(t, out var v) && v >= 2) { _pseudoN = v; SyncPseudoMenuHighlight(); }
                });
            _pseudoMidspinBg = MakeMiniBtn("Midspin", mspinX, row1Y, mspinW, bh, Loc.T("Midspin"),
                () => { _pseudoMidspin = !_pseudoMidspin; SyncPseudoMidspin(); });
            SyncPseudoMidspin();
            _pseudoCounterLbl = MakeInlineLabel("Counter", cntX, row1Y, cntW, bh, "spins: 0");

            // Row 2: "Angle" label + preset buttons + tap box. The Custom toggle sits at the right,
            // next to the field, and swaps the presets/tap box for the per-tile custom field.
            MakeRowLabel(Loc.T("Angle"), bpad, row2Y, labW, bh);
            _pseudoPresetObjs.Clear();
            for (int i = 0; i < nAng; i++)
            {
                string ang = PseudoAngles[i];
                _pseudoAngleBtnBgs[i] = MakeMiniBtn("A" + ang, angX + i * (presetW + presetGap), row2Y, presetW, bh,
                    ang, () => { if (_fPseudoTap != null) _fPseudoTap.text = ang; });
                _pseudoPresetObjs.Add(_pseudoAngleBtnBgs[i].gameObject);
            }
            // tap-angle textbox (drives _pseudoTapAngle; presets fill it)
            _fPseudoTap = MakeMiniField("TapAngle", tbX, row2Y, tapW, bh,
                _pseudoTapAngle.ToString("0.##", CultureInfo.InvariantCulture),
                t =>
                {
                    if (ExprEval.TryParseDouble(t, out var v))
                        _pseudoTapAngle = v;
                    SyncPseudoAngle();
                });
            _pseudoPresetObjs.Add(_fPseudoTap.gameObject);
            SyncPseudoAngle();

            _pseudoCustomBg = MakeMiniBtn("Custom", custTogX, row2Y, custTogW, bh, Loc.T("Custom"),
                () => { _pseudoCustomAngles = !_pseudoCustomAngles; SyncPseudoCustomMode(); });

            // Custom-mode field: per-tile angles (space-separated), one per tap — e.g. "30 60 90"
            // is a 3-tap pseudo. Overlays the preset row (ends just before the Custom toggle); shown
            // only when the Custom toggle is on.
            _pseudoCustomFieldGo = new GameObject("CustomAngles", typeof(RectTransform));
            _pseudoCustomFieldGo.transform.SetParent(_pseudoMenuGo.transform, false);
            var cuR = (RectTransform)_pseudoCustomFieldGo.transform;
            cuR.anchorMin = cuR.anchorMax = new Vector2(0f, 1f);
            cuR.pivot = new Vector2(0f, 1f);
            cuR.anchoredPosition = new Vector2(angX, row2Y);
            cuR.sizeDelta = new Vector2(custTogX - 8f - angX, bh);
            var cuBg = _pseudoCustomFieldGo.AddComponent<RoundedRectGraphic>();
            cuBg.Radius = 5f;
            cuBg.color = new Color(1f, 1f, 1f, 0.07f);
            cuBg.BorderWidth = 1f;
            cuBg.BorderColor = new Color(1f, 1f, 1f, 0.12f);
            cuBg.raycastTarget = true;
            var cuTxtGo = new GameObject("Text", typeof(RectTransform));
            cuTxtGo.transform.SetParent(_pseudoCustomFieldGo.transform, false);
            var cuTr = (RectTransform)cuTxtGo.transform;
            cuTr.anchorMin = Vector2.zero; cuTr.anchorMax = Vector2.one;
            cuTr.offsetMin = new Vector2(6f, 0f); cuTr.offsetMax = new Vector2(-6f, 0f);
            var cuTxt = UIBuilder.Tmp(cuTxtGo, "", 13f, TextAnchor.MiddleLeft, Theme.Text);
            cuTxt.richText = false;
            var cuPhGo = new GameObject("Placeholder", typeof(RectTransform));
            cuPhGo.transform.SetParent(_pseudoCustomFieldGo.transform, false);
            var cuPhR = (RectTransform)cuPhGo.transform;
            cuPhR.anchorMin = Vector2.zero; cuPhR.anchorMax = Vector2.one;
            cuPhR.offsetMin = new Vector2(6f, 0f); cuPhR.offsetMax = new Vector2(-6f, 0f);
            var cuPh = UIBuilder.Tmp(cuPhGo, Loc.T("per-tile angles, e.g. 30 60 90"), 12f, TextAnchor.MiddleLeft, Theme.TextMuted);
            _fPseudoCustom = UIBuilder.BuildInputField(_pseudoCustomFieldGo, cuTxt);
            _fPseudoCustom.placeholder = cuPh;
            _fPseudoCustom.lineType = TMP_InputField.LineType.SingleLine;

            SyncPseudoCustomMode();
            SyncPseudoMenuHighlight();
        }

        // A muted section label at the left of a submenu row.
        private static void MakeRowLabel(string text, float x, float y, float w, float h)
        {
            MakeInlineLabel("Lbl" + text, x, y, w, h, text);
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

        private static void SyncPseudoAngle()
        {
            for (int i = 0; i < _pseudoAngleBtnBgs.Length; i++)
            {
                if (_pseudoAngleBtnBgs[i] == null) continue;
                bool match = double.TryParse(PseudoAngles[i], System.Globalization.NumberStyles.Float,
                    CultureInfo.InvariantCulture, out var val) && System.Math.Abs(val - _pseudoTapAngle) < 0.001;
                _pseudoAngleBtnBgs[i].color = match
                    ? new Color(UI.Theme.Accent.r, UI.Theme.Accent.g, UI.Theme.Accent.b, 0.45f)
                    : new Color(1f, 1f, 1f, 0.05f);
            }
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
            bbg.Radius = 6f;
            bbg.color = new Color(1f, 1f, 1f, 0.05f);
            bbg.BorderWidth = 1f;
            bbg.BorderColor = new Color(1f, 1f, 1f, 0.1f);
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
            bg.Radius = 5f;
            bg.color = new Color(1f, 1f, 1f, 0.07f);
            bg.BorderWidth = 1f;
            bg.BorderColor = new Color(1f, 1f, 1f, 0.12f);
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

        private static void SyncPseudoMidspin()
        {
            if (_pseudoMidspinBg == null) return;
            _pseudoMidspinBg.color = _pseudoMidspin
                ? new Color(UI.Theme.Accent.r, UI.Theme.Accent.g, UI.Theme.Accent.b, 0.45f)
                : new Color(1f, 1f, 1f, 0.05f);
        }

        // Custom-angle mode: highlight the toggle, hide the preset row, show the text field (or vice
        // versa). The two share the same space on row 2.
        private static void SyncPseudoCustomMode()
        {
            if (_pseudoCustomBg != null)
                _pseudoCustomBg.color = _pseudoCustomAngles
                    ? new Color(UI.Theme.Accent.r, UI.Theme.Accent.g, UI.Theme.Accent.b, 0.45f)
                    : new Color(1f, 1f, 1f, 0.05f);
            foreach (var go in _pseudoPresetObjs)
                if (go != null) go.SetActive(!_pseudoCustomAngles);
            if (_pseudoCustomFieldGo != null) _pseudoCustomFieldGo.SetActive(_pseudoCustomAngles);
        }

        private static void HidePseudoMenu()
        {
            _pseudoMenuWant = false;   // Tick fades it out and deactivates it when it lands
        }

        private static void SyncPseudoMenuHighlight()
        {
            for (int i = 0; i < _pseudoBtnBgs.Length; i++)
            {
                if (_pseudoBtnBgs[i] == null) continue;
                bool sel = PseudoNumbers[i] == _pseudoN;
                _pseudoBtnBgs[i].color = sel
                    ? new Color(UI.Theme.Accent.r, UI.Theme.Accent.g, UI.Theme.Accent.b, 0.45f)
                    : new Color(1f, 1f, 1f, 0.05f);
            }
            // Keep the custom-N field in sync when a preset button sets the count (no re-notify).
            if (_fPseudoN != null && _fPseudoN.text != _pseudoN.ToString())
                _fPseudoN.SetTextWithoutNotify(_pseudoN.ToString());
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
                using (new SaveStateScope(ed))
                {
                    try { ed.DeselectFloors(); } catch { }
                    ed.SelectFloor(tile, false);
                    if (!ed.SelectionIsSingle()) { SapphireLog.Log("Pseudo: selection not single"); return; }
                    int taps = Mathf.Max(1, n - 1);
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
                        if (midspin) ApplyPseudoAbs(ed, tile, ParsePseudoCustom(), true, tile.isCCW ? -1 : 1);
                        else ApplyPseudo(ed, tile, PseudoCharters(_pseudoN, _pseudoTapAngle, custom), false, false);
                    }
                    else if (midspin) ApplyMidspinPseudo(ed, tile, taps, _pseudoTapAngle, tile.isCCW ? -1 : 1);
                    else ApplyInlinePseudo(ed, tile, taps, _pseudoTapAngle, false);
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
            try { return _fPseudoCustom != null ? _fPseudoCustom.text : null; } catch { return null; }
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
                    if (_pseudoMidspin) ApplyMidspinPseudo(ed, tile, taps, _pseudoTapAngle, tile.isCCW ? -1 : 1);
                    else ApplyInlinePseudo(ed, tile, taps, _pseudoTapAngle, evenMidspin);
                }
            }
        }

        // Inline/Flat "battlements": append N−1 taps at the tap angle AFTER the tile (the tile
        // stays, so the line stays flat and the taps grow an up-tab off it), then a trailing
        // midspin for even keys so the ball comes back and keeps its direction.
        private static void ApplyInlinePseudo(scnEditor ed, scrFloor tile, int taps, double tapAngle, bool midspin)
        {
            try { ed.DeselectFloors(); } catch { }
            ed.SelectFloor(tile, false);
            if (!ed.SelectionIsSingle()) { SapphireLog.Log("Inline: selection not single"); return; }
            double dir = tile.floatDirection;
            for (int k = 0; k < taps; k++) dir = AppendRel(ed, tapAngle, dir);
            if (midspin) AppendMidspin(ed);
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

        // Custom-angle field → per-tap charter values (space/comma separated). Empty when off/blank.
        private static double[] ParsePseudoCustom()
        {
            var list = new System.Collections.Generic.List<double>();
            string s = null;
            try { s = _fPseudoCustom != null ? _fPseudoCustom.text : null; } catch { }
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
            bool midspin = _pseudoMidspin;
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

        /* Retune every pseudo in the selection to tap angle X, keeping the rhythm (all our
           constructions are beat-neutral by shape, so only the geometry moves):
           • midspin pseudos (tap+999 interleaved): tap k re-aimed to base + 180 − X·k, where
             base = the course facing the group returns to (read off the tile after it).
           • 2-tile U-turn pseudos (serpentine folds: [cur ± (180−x), cur+180]): the deviation
             tile re-aimed to cur ± (180−X); the reversed tile already encodes the course.
           Angled-zigzag turns (tile2 ≠ cur+180) are not matched — retune can't preserve their
           diagonal without a rebuild. Facing of tile s lives in angleData[s−1] (its arrival
           direction — same slot AppendAbs writes). */
        private static void RetunePseudos(scnEditor ed, double x)
        {
            if (ed == null || ed.lockPathEditing) return;
            if (x <= 0.0 || x >= 180.0) { SapphireLog.Log("Retune: tap angle must be inside (0,180)"); return; }
            var seqs = new System.Collections.Generic.List<int>();
            try { foreach (var f in ed.selectedFloors) if (f != null) seqs.Add(f.seqID); } catch { }
            if (seqs.Count == 0) return;
            seqs.Sort();
            var floors = ed.floors;
            var angleData = ed.levelData.angleData;
            bool IsMid(int s) { return s >= 0 && s < floors.Count && floors[s].midSpin; }
            double F(int s) { return s >= 1 && s - 1 < angleData.Count ? angleData[s - 1] : 0.0; }
            const double eps = 0.5;
            int changed = 0;
            using (new SaveStateScope(ed))
            {
                for (int idx = 0; idx < seqs.Count; idx++)
                {
                    int s = seqs[idx];
                    if (s < 1 || s >= floors.Count || IsMid(s)) continue;

                    if (IsMid(s + 1))
                    {
                        if (IsMid(s - 1)) continue; // continuation tap — handled at the group start
                        // walk the interleaved group: tap s, 999, [tap, 999]…
                        var taps = new System.Collections.Generic.List<int> { s };
                        int mid = s + 1;
                        while (IsMid(mid) && mid + 2 < floors.Count && IsMid(mid + 2))
                        {
                            taps.Add(mid + 1);
                            mid += 2;
                        }
                        int after = mid + 1; // course resumes here (exact return)
                        double baseF = after < floors.Count ? F(after) : F(s - 1);
                        // keep the pseudo's SIDE: taps aim base + sign·(180 − X·k), sign read
                        // off the existing first tap (down-side pseudos must stay down)
                        int sign = SignedDelta(F(s) - baseF) >= 0 ? 1 : -1;
                        for (int k = 1; k <= taps.Count; k++)
                            angleData[taps[k - 1] - 1] = (float)Norm360(baseF + sign * (180.0 - x * k));
                        SapphireLog.Log("Retune: midspin group @" + s + " taps=" + taps.Count
                            + " base=" + baseF.ToString("0.#") + " sign=" + sign);
                        changed++;
                    }
                    else if (s >= 2 && s + 1 < floors.Count && !IsMid(s + 1) && !IsMid(s - 1))
                    {
                        // (!IsMid(s-1): the course tile right after a 999 must not match here —
                        // its "incoming course" F(s-1) would be the 999 sentinel, and re-aiming
                        // it bends the whole track into a staircase.)
                        // 2-tile pseudos: incoming course = arrival of the straight tile before.
                        // U-turn fold reverses the course (tile2 = cur+180); step pseudo returns
                        // to it (tile2 = cur — user choice July 16: retune leans the step tile
                        // only, runs stay put). Either way only tile1 is re-aimed.
                        double cur = F(s - 1);
                        double a = F(s), b = F(s + 1);
                        bool bReversed = Math.Abs(SignedDelta(b - (cur + 180.0))) < eps;
                        bool bReturns = Math.Abs(SignedDelta(b - cur)) < eps;
                        bool aDeviates = Math.Abs(SignedDelta(a - cur)) > eps
                                      && Math.Abs(SignedDelta(a - (cur + 180.0))) > eps;
                        if ((!bReversed && !bReturns) || !aDeviates) continue;
                        int t = SignedDelta(a - cur) >= 0 ? 1 : -1;
                        angleData[s - 1] = (float)Norm360(cur + t * (180.0 - x));
                        changed++;
                    }
                }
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

            // Pseudo checkbox: on = star generator UI, off = plain circle-path fields.
            MakeCheckbox(card, Loc.T("Pseudo (star)"), padX, y, w,
                () => _pseudoMode, v => { _pseudoMode = v; RebuildDialog(); });
            y -= 32f;

            if (_pseudoMode)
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
                    else if (_dialogGo.name == "PseudoBatchDialog") _batchDialogPos = r.anchoredPosition;
                }
                catch { }
                UnityEngine.Object.Destroy(_dialogGo);
            }
            _dialogGo = null;
            _fPerRound = _fInterval = _fPseudoAngle = _fDegrees = _fTileCount = null;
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
            cardBg.Radius = 14f;
            cardBg.color = new Color(0.07f, 0.07f, 0.09f, 0.99f);
            cardBg.BorderWidth = 1f;
            cardBg.BorderColor = new Color(1f, 1f, 1f, 0.14f);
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
            bg.Radius = 5f;
            bg.color = new Color(1f, 1f, 1f, 0.07f);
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

            const float w = 320f, padX = 22f;
            var card = MakeFloatingCard("PseudoBatchDialog", w, _batchDialogPos);

            _pseudoBatchTileCount = tileCount;
            float y = -20f;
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
            y -= 34f;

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

        // Rebuild the batch dialog in place (style toggle swaps the Sideways sub-selector in/out),
        // preserving the interval the user typed.
        private static void RebuildPseudoBatchDialog()
        {
            try { if (_fPseudoBatchInterval != null) _pseudoBatchIntervalStr = _fPseudoBatchInterval.text; } catch { }
            CloseDialog();
            OpenPseudoBatchDialog(_pseudoBatchTileCount);
        }

        private static readonly string[] BatchStyleNames = { "Upwards", "Sideways", "Inline" };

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
                var on = new Color(Theme.Accent.r, Theme.Accent.g, Theme.Accent.b, 0.45f);
                var off = new Color(1f, 1f, 1f, 0.05f);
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
            if (_pseudoMode)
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
            bg.Radius = 5f;
            bg.color = new Color(1f, 1f, 1f, 0.07f);
            bg.BorderWidth = 1f;
            bg.BorderColor = new Color(1f, 1f, 1f, 0.12f);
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
            hit.Radius = 4f;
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
            boxBg.Radius = 4f;
            boxBg.color = new Color(1f, 1f, 1f, 0.07f);
            boxBg.BorderWidth = 1f;
            boxBg.BorderColor = new Color(1f, 1f, 1f, 0.2f);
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
                var on = new Color(Theme.Accent.r, Theme.Accent.g, Theme.Accent.b, 0.45f);
                var off = new Color(1f, 1f, 1f, 0.05f);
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
            bg.Radius = 7f;
            bg.color = new Color(1f, 1f, 1f, 0.05f);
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
            bg.Radius = 9f;
            bg.BorderWidth = 1f;
            if (kind == BtnKind.Positive)
            {
                bg.color = new Color(0.35f, 0.8f, 0.5f, 0.18f);
                bg.BorderColor = new Color(0.45f, 0.85f, 0.58f, 0.8f);
            }
            else
            {
                bg.color = new Color(1f, 1f, 1f, 0.06f);
                bg.BorderColor = new Color(1f, 1f, 1f, 0.16f);
            }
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
            public Color Base = new Color(1f, 1f, 1f, 0.05f);
            public string Tip;
            public void OnPointerEnter(PointerEventData e)
            {
                if (Bg != null) Bg.color = new Color(
                    UI.Theme.Accent.r, UI.Theme.Accent.g, UI.Theme.Accent.b, 0.22f);
                if (!string.IsNullOrEmpty(Tip)) ShowToolTip(Tip);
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
