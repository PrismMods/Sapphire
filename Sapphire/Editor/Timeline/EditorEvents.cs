using System.Collections.Generic;
using System.Reflection;
using System.Text;
using ADOFAI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Sapphire
{
    /* Editor event displays (Features tab → Event timeline), ticked from SapphireTicker like the
       tile-angle readout and hidden outside the editor / during play-testing.

       - Selected-tile chips: one chip per event on the last selected tile, tinted by the
         event's category; hovering a chip shows the event's properties.
       - Timeline: a strip docked at the bottom of the screen, one lane per event category
         present in the level. The x-axis is SONG TIME from the game's own
         scrLevelMaker.CalculateFloorEntryTimes (we call it ourselves — the game only
         runs it at play start), so speed changes, pauses, holds and freeroam all land
         where they sound. Markers are painted into a single texture, not UI objects, so
         10k-event charts stay cheap. The playhead tracks the selected tile / the run
         during play-testing; +/- buttons zoom, the wheel pans, click/drag scrubs.

       The zoom buttons and the strip background are the only raycast targets (the strip
       swallows clicks under it like a toolbar); chips, markers and the tooltip are plain
       rect-math hover, so editor input elsewhere is never blocked. */
    internal static partial class EditorEvents
    {
        private static GameObject _canvasGo;
        private static RectTransform _canvasRect;
        private static Canvas _canvas;

        // ── chips ──
        private static RectTransform _chipsRow;
        private static readonly List<RectTransform> _chipRects = new List<RectTransform>();
        private static readonly List<LevelEvent> _chipEvents = new List<LevelEvent>();
        private static int _chipFloor = -2, _chipCount = -1, _chipTotal = -1;
        private static int _chipScanCd;   // frames until the next per-floor event recount
        private const int MaxChips = 12;

        // ── timeline ──
        private static RectTransform _stripRect;
        private static float _stripAnim = 1f;   // fold/unfold motion, see UiAnim
        private static RectTransform _markerArea;
        private static RawImage _markerImage;
        private static Texture2D _markerTex;
        private static RectTransform _playhead;
        private static RectTransform _laneLabelHost;
        // Lane-name column width: fitted to the widest name (FitLaneColumn), 96 until measured.
        private static float _headerW = 96f;
        private static float HeaderW => _headerW;
        private const float LabelPad = 8f;   // each side of a lane name
        private static readonly List<TextMeshProUGUI> _laneNames = new List<TextMeshProUGUI>();
        private static bool _laneFitPending;
        private static Image _colDiv;        // the hairline between the names and the lanes
        private static TextMeshProUGUI _emptyHint;   // a mode with no lanes says so
        private const float LaneH = 20f;     // canvas units per lane (category view)
        private const float CamInspH = 46f;  // inline keyframe-inspector row (cam mode)
        // Cam mode is a WORKSPACE, not a readout — people park here for whole sessions,
        // so lanes and text get room (the strip covers gameplay, which doesn't matter here).
        // User-resizable lane height: the grip on the strip's top edge adds to every
        // lane (all modes). Session-scoped.
        private static float _laneHExtra;
        private static float LaneHEff => (KeyframeMode ? 44f : LaneH) + _laneHExtra;
        private static int TexLaneHEff => Mathf.Max(12, Mathf.RoundToInt(LaneHEff));

        /* PER-LANE height on top of the shared one, keyed by the lane's IDENTITY rather than
           its index: lanes appear and vanish as events are added and removed, so an index-keyed
           height would silently migrate to whichever lane took that slot. Categories key on
           their enum value; the tag modes have no stable id, so they key on position. */
        private static readonly Dictionary<int, float> _laneExtra = new Dictionary<int, float>();
        private static bool _laneDragging;
        /* Lane-height dividers, one per lane boundary: a 1px line across the strip with its grab
           area in the label column (the marker area is the scrub/keyframe surface). They live on
           the strip and survive structure rebuilds — they used to be children of the lane labels,
           which a rebuild destroys, and the rebuild every few drag frames killed the drag. */
        private static readonly List<LaneGrip> _laneDivs = new List<LaneGrip>();
        private static readonly List<RectTransform> _laneRows = new List<RectTransform>();
        // The strip height the user last set by hand: a mode switch refits that mode's lanes to it.
        private static float _userStripH;
        private static bool _keepStripH;
        /* Solo: clicking a lane's name shows only that lane, clicking it again shows them all.
           Per mode (TlMode -> category number or tag), this session only; CAM's three property
           lanes are index-bound and keep their own click (expand). */
        private static readonly Dictionary<int, string> _solo = new Dictionary<int, string>();
        // A soloed tag lane keeps its unsoloed index for its colour and height key.
        private static int _strHueOff;
        private static bool Soloed => !CamMode && _solo.ContainsKey(TlMode);
        // Any live height drag: the marker texture must not be reallocated per frame.
        private static bool HeightDragging => StripHeightGrip.Dragging || _laneDragging;

        private static int LaneKey(int i)
        {
            int k = TlMode >= 2 ? -1000 - i - _strHueOff : (i >= 0 && i < _lanes.Count ? (int)_lanes[i] : -1);
            return Soloed ? k + SoloKeys : k;   // the one-lane view keeps its own lane heights
        }

        internal static float LaneHOf(int i)
        {
            float h = LaneFullH(i);
            // Open (EVENTS): the row is the name and its arrow, and the tracks take the rest of the height.
            return TracksOf(i) != null ? Mathf.Min(h, OpenRowH) : h;
        }

        // The height the lane is set to: its own row when closed, row and tracks together when open.
        private static float LaneFullH(int i)
        {
            float e;
            return Mathf.Max(12f, LaneHEff + (_laneExtra.TryGetValue(LaneKey(i), out e) ? e : 0f));
        }

        // Top of lane i measured from the top of the lane column, expanded sub-row included.
        private static float LaneTop(int i)
        {
            float y = 0f;
            for (int k = 0; k < i && k < _lanes.Count; k++) y += LaneHOf(k) + SubH(k);
            return y;
        }

        private static float LanesTotalH()
        {
            float y = 0f;
            for (int k = 0; k < _lanes.Count; k++) y += LaneHOf(k);
            /* An empty lane list still needs one lane of room. Only then: as a floor under any list
               it left that much empty strip below a lone open lane, whose own row is short. */
            return _lanes.Count == 0 ? LaneHEff : y;
        }

        private static int TexRowsOf(int i) => Mathf.Max(12, Mathf.RoundToInt(LaneHOf(i)));

        private static int TexLaneTop(int i)
        {
            int y = 0;
            for (int k = 0; k < i && k < _lanes.Count; k++) y += TexRowsOf(k) + (int)SubH(k);
            return y;
        }

        private static int TexLanesTotal()
        {
            int y = 0;
            for (int k = 0; k < _lanes.Count; k++) y += TexRowsOf(k);
            return _lanes.Count == 0 ? TexLaneHEff : y;
        }

        /* Which lane is at `yFromTop` in the lane column. A scan, not a division: heights differ
           per lane now, so there is no single divisor. Lane counts are single digits. */
        private static int LaneAtY(float yFromTop, out bool inSubRow)
        {
            inSubRow = false;
            if (yFromTop < 0f) return -1;
            float y = 0f;
            for (int i = 0; i < _lanes.Count; i++)
            {
                float h = LaneHOf(i);
                if (yFromTop < y + h) return i;
                y += h;
                float sub = SubH(i);
                if (sub > 0f)
                {
                    if (yFromTop < y + sub) { inSubRow = true; return i; }
                    y += sub;
                }
            }
            return -1;
        }
        private const float SubRowH = 32f;   // expanded keyframe sub-row (label click)
        internal static int _expandedLane = -1;
        private const float StripPad = 7f;
        // The bottom edge carries more: the lowest lane (or the audio track) used to sit flush
        // against it, which reads as clipped the way the button column did.
        private const float StripPadBottom = 16f;
        // Marker texture is PADDED: it covers TEXPAD× the visible span so pure view movement
        // (pan / scrub / playback paging) just scrolls the RawImage's uvRect — no texture repaint.
        // Width scales with the pad so pixel DENSITY (px per frac) matches the old 1792-over-view,
        // keeping marker/grid sizes identical. Re-renders only when the view leaves the padded
        // window, on zoom change, or on a content edit. _texStart/_texSpan = the frac range the
        // texture currently holds; _texZoom = the zoom it was rendered at.
        private const int TexW = 3584;
        private const float TEXPAD = 2f;
        private static float _texStart, _texSpan, _texZoom;
        private const int TexLaneH = 20;     // texture rows per lane (16px marker + 4 gap)
        private static readonly List<LevelEventCategory> _lanes = new List<LevelEventCategory>();
        private static List<KeyValuePair<float, LevelEvent>>[] _laneEvents; // abs-frac-sorted per lane
        private static int _tlSig = int.MinValue;
        private static int _scanCooldown;
        // Clearance above the game's bottom event palette (until that bar is replaced).
        private const float BottomGap = 74f;

        // ── transport (Sapphire play/rewind + clock, at the header's left) ──
        private static GameObject _transportGo;
        private static UI.IconGraphic _playIcon;
        private static TextMeshProUGUI _clockText;
        private static TextMeshProUGUI _bpmText;
        private static RoundedRectGraphic _autoBg;
        private static TextMeshProUGUI _autoLabel;
        private static GameObject _diffMenuGo;
        private static bool _autoShown;
        private static bool _transportOn;
        private static long _transportSig = long.MinValue; // gates the per-frame transport string build
        private static ADOFAI.LevelEvent _tipEvent; // hovered event the tooltip text was built for
        private static string _tipCache;
        private static CanvasGroup _fadedPlayCluster;

        // ── mode cluster: EDIT/PLAY · difficulty · no-fail chips above the strip ──
        private static RectTransform _modeCluster;
        private static RoundedRectGraphic _emBg;
        private static Image _emIcon;
        private static bool? _pmShown;
        private static TextMeshProUGUI _diffLabel;
        private static RoundedRectGraphic _nfBg;
        private static TextMeshProUGUI _nfLabel;
        private static RoundedRectGraphic _hitBg;
        private static Image _hitIcon;
        private static bool? _hitShown;
        private static bool _nfShown;
        private static int _diffShown = -1;
        private static RectTransform _resRect;
        private static TextMeshProUGUI _resLabel;
        private static int _resShown = -1;

        // View window: [_viewStart, _viewStart + 1/_zoom] in beat-fraction space. Markers
        // re-render on window changes only, mapped into the window, so zoom gains real
        // precision instead of stretching pixels.
        private static float _zoom = 1f;
        private static float _viewStart;
        private static bool _viewDirty;
        private static bool _userZoomed;     // manual zoom sticks until the strip hides
        private static bool _draggingHead;   // scrubbing the playhead with the mouse
        private static bool _cursorForced;   // we re-showed the game-hidden cursor
        private static bool _tlUserHidden;    // fold-arrow-toggled timeline visibility
        /* Opening waits a frame: a quick tap presses and releases inside one, and the lanes that
           appeared under the pointer took that same press as a click on them. */
        private static int _unfoldFrame = -1;
        private static void Unfold() { if (_tlUserHidden) _unfoldFrame = Time.frameCount; }
        private static GameObject _foldCanvasGo;   // own canvas: must outlive the hidden strip
        private static RectTransform _foldRect;
        private static GameObject _foldDots;   // the grip pill, folded or open
        private static int _lastSelSeq = -1;
        private const double DefaultViewBeats = 64.0;
        private const double MinViewBeats = 4.0; // zoom-in limit

        private static double[] _timePrefix; // song-time (s) at floor i's start, from the game
        private static double _totalTime = 1.0;
        private static double _timeOffset;   // time of the first INPUT tile — the musical beat 0
        private static double _secPerBeat = 0.5; // 60 / base BPM, for the measure grid

        /* Tempo map: the game's (entryBeat → entryTime) pairs form a piecewise-linear
           beat↔time map, so the measure grid lives in BEAT domain — genuine BPM shifts
           change its spacing automatically. Detection splits it into segments where the
           grid must RE-ANCHOR: a sustained seconds-per-beat change (base-BPM shift,
           different-tempo intro) or a persistent onbeat phase shift (odd pause, intro on
           a different beat lattice). Magicshapes keep constant effective TBPM and pauses
           grow beat and time together, so neither trips the detector. A 4/4-signature
           intro over a 3/4 song with the SAME tempo and lattice leaves no geometric
           trace — undetectable from chart data. */
        private struct TempoSeg
        {
            public double StartBeat; // where the segment begins (game-beat domain)
            public double Anchor;    // grid phase origin — a downbeat, game-beat domain
            public double Spb;       // representative seconds per beat (grid density)
        }
        private static readonly List<TempoSeg> _tempo = new List<TempoSeg>();
        private static double[] _beatPrefix; // scrFloor.entryBeat per floor
        private static double[] _bpmPrefix;  // angle-adjusted effective BPM per floor (eff display)
        private static double[] _tileBpmPrefix; // tile BPM (speed × base bpm) — base-detection signal
        private static double[] _baseBpmPrefix; // detected musical BASE bpm per floor
        private static int _timeSigNum = 4;     // detected beats per measure
        private static int _timeSigPhase = 0;   // downbeat offset (beats) for measure lines
        private static double _levelBpm = 100.0;
        private static double _beatOffset;   // entryBeat of the first input tile = beat 0
        private static double _lastBeat;
        private const double PhaseTol = 0.1;     // "on the beat lattice" tolerance (beats)
        private const double PhaseMinBeats = 3.0;
        private const int PhaseMinTiles = 4;
        private const int MaxTempoSegs = 48;     // beyond this = speed-animated chart; bail

        // ── tooltip ──
        private static GameObject _tooltipGo;
        private static RectTransform _tooltipRect;
        private static TextMeshProUGUI _tooltipText;
        private const float TooltipMaxW = 440f;


        /* Camera keyframe mode (the "filtered view"): the strip shows only MoveCamera
           events, split into one LAYER per animated property. Duration renders as a bar
           (start → start + duration beats at the tile's pulse); duration-0 "set" keyframes
           render as thin ticks — the AWC set+tween pair pattern reads as tick-then-bar. */
        internal static int TlMode;                       // 0 normal · 1 cam · 2 deco · 3 filter
        internal static bool CamMode => TlMode == 1;
        internal static bool KeyframeMode => TlMode >= 1; // bar rendering + span hit + tall lanes
        // EVENTS, not NORMAL: the chip now sits beside the difficulty chip, which reads NORMAL too
        private static readonly string[] TlModeNames = { "EVENTS", "CAM", "DECO", "FILTER" };
        private static RectTransform _tabBar;
        private static Image _headBg;
        private static GameObject _headLine;
        private static bool _playSlim;   // a run is going: the header keeps only the chips (and pitch)
        private static readonly RoundedRectGraphic[] _tabBg = new RoundedRectGraphic[4];
        private static readonly TextMeshProUGUI[] _tabLbl = new TextMeshProUGUI[4];
        private static readonly GameObject[] _tabInd = new GameObject[4];

        /* Header row: one band on the strip's top edge holds the transport, the mode tabs, the
           pitch bar (own canvas, placed by EditorPitch) and the mode chips, instead of each
           floating as its own island over the level. With the strip folded it rests where the
           strip's bottom sits, so those controls stay reachable. */
        internal const float HeadH = 32f;
        private static RectTransform _headRect;
        private const float ClockW = 175f;
        /* One rhythm for every control in the header, like Celestine's bar: 24 tall, 4 apart
           inside a group, 16 between groups, 8 from the band's ends, text padded 10 a side. */
        private const float CtrlH = 24f, CtrlGap = 4f, GroupGap = 16f, HeadPad = 8f, BtnPadX = 10f;
        private static GameObject _viewGo;   // zoom - +, AUDIO, GRAPH: up while the strip is
        private static bool _viewOn;
        private static readonly List<RectTransform> _viewItems = new List<RectTransform>();
        /* Header cells sized from their labels, measured once the header is up: under an
           inactive parent a TMP has no font loaded and GetPreferredValues reads near 0, which
           collapsed every label to its padding (in game they overlapped). */
        private sealed class Fit { internal RectTransform Cell; internal TextMeshProUGUI Text; internal string[] Alts; internal bool Done; }
        private static readonly List<Fit> _fits = new List<Fit>();
        private static bool _fitsPending, _fitLogged;
        // The header's controls live here; scaled below 1 when they don't fit the band (a large
        // overlay scale on a narrow screen), so nothing overlaps at any scale.
        private static RectTransform _headContent;
        private static float _headScale = 1f;
        internal static float HeadScale => _headScale;
        // Where the header's right-hand controls begin: the pitch bar ends here.
        internal static float HeadRightUsed => HeadPad + ModeClusterW + GroupGap;
        // string-keyed lanes for deco (tags) / filter (filter names)
        private static readonly List<string> _strLanes = new List<string>();
        // Shared with EditorGraph (same view window + tempo mapping).
        internal static float GraphViewStart => _viewStart;
        internal static float GraphViewZoom => _zoom;
        internal static float GraphFracOfFloor(int floor) => FracOfFloor(floor);
        internal static int GraphFloorAtFrac(float frac) => FloorAtFrac(frac);
        internal static float GraphFracEnd(LevelEvent e, float startFrac) => CamDurationFracEnd(e, startFrac);
        internal static float GraphStripTop => BottomChromeTop;
        internal static double GraphBeatAtFrac(float frac) => BeatAtTime(frac * _totalTime) - _beatOffset;
        private static GameObject _graphBtnGo;
        private static RoundedRectGraphic _graphBtnBg;
        private static RectTransform _diffRect;      // the difficulty chip the menu drops from
        private static RectTransform _camInspHost;
        private const int CamLanePos = -2, CamLaneRot = -3, CamLaneZoom = -4;

        // Fixed lane order; "Other" (grey) catches events with no usable category.
        private static readonly LevelEventCategory[] LaneOrder =
        {
            LevelEventCategory.Gameplay, LevelEventCategory.TrackFx,
            LevelEventCategory.DecorationFx, LevelEventCategory.VisualFx,
            LevelEventCategory.FxModifiers, LevelEventCategory.Conveniences,
            LevelEventCategory.Jank,
        };

        internal static Color CategoryColor(LevelEventCategory c)
        {
            switch (c)
            {
                case LevelEventCategory.Gameplay:     return new Color(1f, 0.37f, 0.37f);
                case LevelEventCategory.TrackFx:      return new Color(1f, 0.71f, 0.28f);
                case LevelEventCategory.DecorationFx: return new Color(0.69f, 0.49f, 1f);
                case LevelEventCategory.VisualFx:     return new Color(0.35f, 0.76f, 1f);
                case LevelEventCategory.FxModifiers:  return new Color(0.39f, 0.89f, 0.65f);
                case LevelEventCategory.Conveniences: return new Color(0.97f, 0.92f, 0.35f);
                case LevelEventCategory.Jank:         return new Color(1f, 0.48f, 0.85f);
                case (LevelEventCategory)CamLanePos:  return new Color(0.35f, 0.76f, 1f);
                case (LevelEventCategory)CamLaneRot:  return new Color(1f, 0.71f, 0.28f);
                case (LevelEventCategory)CamLaneZoom: return new Color(0.39f, 0.89f, 0.65f);
                default:                              return new Color(0.62f, 0.62f, 0.66f);
            }
        }

        private static string CategoryLabel(LevelEventCategory c)
        {
            switch (c)
            {
                case (LevelEventCategory)CamLanePos:  return Loc.T("Position");
                case (LevelEventCategory)CamLaneRot:  return Loc.T("Rotation");
                case (LevelEventCategory)CamLaneZoom: return Loc.T("Zoom");
                default:                              return EditorEventSelector.CatName((int)c);
            }
        }

        // Favorites is a UI shelf, not a real placement — skip it when picking a lane.
        private static LevelEventCategory PrimaryCategory(LevelEvent e)
        {
            var cats = e.info != null ? e.info.categories : null;
            if (cats != null)
                for (int i = 0; i < cats.Count; i++)
                    if (cats[i] != LevelEventCategory.Favorites) return cats[i];
            return (LevelEventCategory)(-1); // → "Other"
        }

        private static string EventName(LevelEvent e) => EditorEventSelector.TypeName((int)e.eventType);

        // Top edge of the bottom-docked strip in canvas units (0 when hidden) — the event
        // dock stacks itself just above it.
        // Fold/expand chevron, bottom-centre: rides the strip's top edge when open, hugs the
        // screen edge when folded. Lives on its own canvas so it survives the strip hiding.
        private static void TickFoldButton(bool show)
        {
            if (!show)
            {
                if (_foldCanvasGo != null && _foldCanvasGo.activeSelf) _foldCanvasGo.SetActive(false);
                return;
            }
            if (_foldCanvasGo == null) BuildFoldButton();
            if (!_foldCanvasGo.activeSelf) _foldCanvasGo.SetActive(true);

            /* On the header's top edge, the edge it resizes: the middle of the band belongs to the
               tabs. It reaches only the 4 units above the controls; without the header it rides
               the strip's top edge. */
            float y = HeaderShown ? HeaderY + HeadH - 4f : Mathf.Max(6f, BottomStripTop + 4f);
            if (!Mathf.Approximately(_foldRect.anchoredPosition.y, y))
                _foldRect.anchoredPosition = new Vector2(0f, y);
        }

        private static void BuildFoldButton()
        {
            _foldCanvasGo = new GameObject("SapphireTimelineFold", typeof(RectTransform));
            Object.DontDestroyOnLoad(_foldCanvasGo);
            var canvas = _foldCanvasGo.AddComponent<UnityEngine.Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 910; // above the graph (909): its bottom resize edge overlaps the grip
            global::Sapphire.UI.Theme.Overlays.Attach(_foldCanvasGo);
            _foldCanvasGo.AddComponent<UnityEngine.UI.GraphicRaycaster>();

            var go = new GameObject("Fold", typeof(RectTransform));
            go.transform.SetParent(_foldCanvasGo.transform, false);
            _foldRect = (RectTransform)go.transform;
            _foldRect.anchorMin = _foldRect.anchorMax = new Vector2(0.5f, 0f);
            _foldRect.pivot = new Vector2(0.5f, 0f);
            _foldRect.anchoredPosition = new Vector2(0f, 6f);
            _foldRect.sizeDelta = new Vector2(44f, 10f);
            // No plate: the grip alone, lit on hover. The clear image keeps the 44x10 hit area.
            var hit = go.AddComponent<Image>();
            hit.color = Color.clear;
            hit.raycastTarget = true;


            /* A short pill lying on the bar's top edge, the sheet-handle mark for "drag this edge",
               folded or open. The 2x3 dots and the folded state's text chevron both floated above
               the middle tab and read as part of it. */
            _foldDots = new GameObject("Pill", typeof(RectTransform));
            _foldDots.transform.SetParent(go.transform, false);
            var dotCols = new List<Graphic>();
            {
                var pr = (RectTransform)_foldDots.transform;
                pr.anchorMin = pr.anchorMax = new Vector2(0.5f, 0.5f);
                pr.sizeDelta = new Vector2(36f, 4f);   // the side panels' divider pill (PanelKit.MakeDivider)
                pr.anchoredPosition = new Vector2(0f, -1f);   // centred on the edge (the rect starts 4 below it)
                var pill = _foldDots.AddComponent<RoundedRectGraphic>();
                pill.Radius = 2f;
                pill.color = UI.Theme.ButtonHover;
                pill.raycastTarget = false;
                dotCols.Add(pill);
            }

            // Doubles as the lane-height grip: click folds, vertical drag resizes. One component
            // owns both, so a drag can never also fire the fold toggle on release.
            go.AddComponent<StripHeightGrip>().OnTap = () => { if (_tlUserHidden) Unfold(); else _tlUserHidden = true; };
            var hov = go.AddComponent<UI.HoverHandler>();
            // Rests in the divider pills' grey; a step brighter on hover, as it also folds on a click.
            hov.OnEnter = () => PaintGrip(dotCols, UI.Theme.TextMuted);
            hov.OnExit = () => PaintGrip(dotCols, UI.Theme.ButtonHover);
        }

        private static void PaintGrip(List<Graphic> dots, Color c)
        {
            foreach (var d in dots) if (d != null) d.color = c;
        }

        internal static float BottomStripTop =>
            _stripRect != null && _stripRect.gameObject.activeInHierarchy
                ? _stripRect.anchoredPosition.y + _stripRect.sizeDelta.y : 0f;

        // The header's end inset as drawn (it scales down when crowded), for things lined up with it.
        internal static float HeadEndInset => HeadPad * _headScale;

        internal static bool HeaderShown => _headRect != null && _headRect.gameObject.activeInHierarchy;
        // Bottom edge of the header band, in the strip canvas's units (EditorPitch shares them).
        internal static float HeaderY => _headRect != null ? _headRect.anchoredPosition.y : 0f;
        internal static float HeaderTop => HeaderShown ? HeaderY + HeadH : 0f;
        internal static float ModeClusterW => _modeCluster != null ? _modeCluster.sizeDelta.x : 0f;

        // Top edge of the mode-chip row (0 when hidden): the chips live in the header now.
        internal static float ModeClusterTop => HeaderTop;

        /* Clearance any docked or clamped panel needs at the bottom: the header band when it is
           up (docks butt against it), else the bare strip. 0 when the whole bottom chrome is
           hidden. */
        internal static float BottomChromeTop
        {
            get
            {
                if (HeaderShown) return HeaderTop;
                float strip = BottomStripTop;
                return strip > 0f ? strip + 8f : 0f;
            }
        }

        // The difficulty dropdown opens over the same corner as the key hints, and it lives on
        // the strip canvas (899) so it can't out-sort them — the hints stand down instead.
        internal static bool DiffMenuOpen => _diffMenuGo != null;

        // Read by the scnEditor.ZoomCamera prefix: the editor zooms on any wheel input, so
        // it must stand down over ANY timeline surface — the strip, the mode cluster and
        // tooltip above it, or an open difficulty dropdown (wheel over those leaked into
        // camera zoom).
        internal static bool TimelineHovered
        {
            get
            {
                try
                {
                    if (_diffMenuGo != null) return true;
                    var mouse = Input.mousePosition;
                    return HoverRect(_stripRect, mouse) || HoverRect(_headRect, mouse)
                        || HoverRect(_modeCluster, mouse) || HoverRect(_tabBar, mouse) || HoverRect(_tooltipRect, mouse);
                }
                catch { return false; }
            }
        }

        /* While play-testing with the game's hide-cursor-while-playing option on, hovering a
           Sapphire timeline surface (strip, fold handle, mode chips, pitch bar) re-shows it so it
           stays usable; leaving re-hides it — but only if we were the ones who showed it. */
        private static void TickCursor(bool playing, Vector3 mouse)
        {
            // An open difficulty dropdown counts wherever the pointer is — its blocker owns the
            // screen until a pick, and picking needs a cursor.
            if (playing && (_diffMenuGo != null
                            || HoverRect(_stripRect, mouse) || HoverRect(_foldRect, mouse) || HoverRect(_headRect, mouse)
                            || HoverRect(_modeCluster, mouse) || HoverRect(_tabBar, mouse)
                            || HoverRect(EditorPitch.BarRect, mouse)))
            {
                if (!Cursor.visible) { Cursor.visible = true; _cursorForced = true; }
            }
            else if (_cursorForced)
            {
                _cursorForced = false;
                try { if (playing && Persistence.GetHideCursorWhilePlaying()) Cursor.visible = false; }
                catch { }
            }
        }

        private static bool HoverRect(RectTransform r, Vector3 mouse) =>
            r != null && r.gameObject.activeInHierarchy
            && RectTransformUtility.RectangleContainsScreenPoint(r, mouse, null);

        private static List<LevelEvent> LevelEventList()
        {
            try
            {
                var g = scnGame.instance;
                return g != null && g.levelData != null ? (List<LevelEvent>)g.levelData.levelEvents : null;
            }
            catch { return null; }
        }

        internal static void Tick()
        {
            var s = MainClass.Settings;
            scnEditor ed = null;
            try { ed = scnEditor.instance; } catch { }
            bool wantChips = false, wantTl = false, wantFold = false, wantModes = false;
            try
            {
                /* Play mode turns EditorSuiteOn off, which used to take the mode cluster down with
                   everything else — and the PLAY chip is the only way back out. So the cluster
                   follows the RAW master switch, and in play mode it is the one thing left up. */
                if (s != null && MainClass.MasterSwitchOn && ed != null && s.PlayModeActive)
                    wantModes = true;
                if (s != null && MainClass.EditorSuiteOn && (s.EditorShowEvents || s.EditorTimeline))
                {
                    bool editing = ed != null && !ed.playMode && !EditorPanelOpen(ed);
                    bool inEditor = ed != null && !ed.playMode;
                    bool playing = ed != null && ed.playMode;
                    wantChips = editing && s.EditorShowEvents
                        && ed.selectedFloors != null && ed.selectedFloors.Count > 0;
                    // Always up while editing (open game panels included) and, with Timeline while
                    // playing on, play-testing (the playhead follows the run); only the fold arrow hides it (ESC kept
                    // colliding with the game's own ESC behaviors — dropped July 11).
                    // Quick-chart mode hides the strip for a clean charting screen; the mode
                    // chips stay, and the game's play controls come back (below).
                    // Leaving quick chart, the strip waits for the angle pads to drop away first.
                    if (_unfoldFrame >= 0 && Time.frameCount > _unfoldFrame) { _unfoldFrame = -1; _tlUserHidden = false; }
                    bool qc = s.FeatQuickChart || EditorQuickChart.PadsLeaving;
                    wantTl = (inEditor || playing) && s.EditorTimeline && !_tlUserHidden && !qc;
                    wantFold = (inEditor || playing) && s.EditorTimeline && !qc;
                    wantModes = (inEditor || playing) && s.EditorTimeline;
                }
                /* A running play-test needs only the chips (mode, hitsounds, resolution, difficulty,
                   no-fail, autoplay) and pitch: the strip, tabs, transport and the band's glass step
                   aside unless Timeline while playing is on; Hide everything while playing takes the
                   chips too. Play mode keeps the same slim row between runs. */
                _playSlim = false;
                bool running = ed != null && ed.playMode;
                if (s != null && ed != null && (running && !s.ShowTimelineWhilePlaying || !running && s.PlayModeActive))
                {
                    wantChips = wantTl = wantFold = false;
                    if (running && s.HideAllWhilePlaying) wantModes = false;
                    _playSlim = wantModes;
                }
            }
            catch { }
            // The GAME's own play/rewind cluster is redundant only while Sapphire's transport is
            // actually on screen. It stays on the header with the strip folded; in quick-chart
            // mode the header has none, so the game's comes back.
            bool fadeGamePlay = ed != null && s != null && MainClass.EditorSuiteOn
                && s.EditorTransport && wantFold;
            FadePlayCluster(fadeGamePlay ? ed : null, fadeGamePlay);
            // Outside the master gate: the arrow has its OWN canvas, so it must be told to
            // hide when the suite is switched off — it used to linger.
            TickFoldButton(wantFold);
            // Runs before the early-out below so the fold handle keeps the cursor alive even
            // when the strip itself is folded away.
            TickCursor(ed != null && ed.playMode, Input.mousePosition);

            // graph view opens/closes independently of the mode — mirror its state per frame
            if (_graphBtnBg != null)
            {
                var wantCol = EditorGraph.IsOpen ? ChipLit : UI.Theme.ButtonBg;
                if (_graphBtnBg.color != wantCol) _graphBtnBg.color = wantCol;
            }
            if (_selectBtnBg != null)
            {
                var wantCol = EventSelect.On ? ChipLit : UI.Theme.ButtonBg;
                if (_selectBtnBg.color != wantCol) _selectBtnBg.color = wantCol;
            }

            // The mode chips are state toggles, not timeline furniture — they follow the fold
            // arrow's gate, so folding the strip away leaves them (and it) on screen.
            if (!wantChips && !wantTl && !wantFold && !wantModes)
            {
                if (_canvasGo != null && _canvasGo.activeSelf) _canvasGo.SetActive(false);
                _chipFloor = -2; // force chip rebuild on return
                // (game play-cluster fade handled centrally above, so it stays hidden in quick-chart)
                // Manual zoom survives transient hides (file menu, prefs panel) but resets
                // once the user actually leaves the editor.
                if (ed == null) _userZoomed = false;
                return;
            }
            if (_canvasGo == null) BuildCanvas();
            if (!_canvasGo.activeSelf) _canvasGo.SetActive(true);
            TickModeCluster(wantModes);
            SlimHeader(_playSlim);

            string tip = null;
            Vector2 tipAt = default;
            try { TickChips(ed, wantChips, ref tip, ref tipAt); } catch { }
            try { TickTimeline(ed, wantTl, wantFold, ref tip, ref tipAt); } catch { }
            ShowTooltip(tip, tipAt);
        }

        private static FieldInfo _showingFileActions; // private on scnEditor

        // The file menu, editor prefs and particle editor all drop into the top band the
        // strip occupies (and the strip draws above them) — get out of their way entirely.
        // The file menu's panel object stays active once it has been opened (the game
        // animates it and tracks visibility in a private bool), so read that bool; the
        // other two really are (de)activated, which is how the game itself checks them.
        private static bool EditorPanelOpen(scnEditor ed)
        {
            try
            {
                if (_showingFileActions == null)
                    _showingFileActions = typeof(scnEditor).GetField("showingFileActions",
                        BindingFlags.NonPublic | BindingFlags.Instance);
                if (_showingFileActions != null && (bool)_showingFileActions.GetValue(ed)) return true;
                return (ed.prefsContainer != null && ed.prefsContainer.gameObject.activeInHierarchy)
                    || (GameCompat.HasParticles && ParticleEditorOpen(ed));
            }
            catch { return false; }
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static bool ParticleEditorOpen(scnEditor ed)
            => ed.particleEditorContainer != null && ed.particleEditorContainer.gameObject.activeInHierarchy;

        internal static void Dispose()
        {
            if (_canvasGo != null) Object.Destroy(_canvasGo);
            if (_foldCanvasGo != null) Object.Destroy(_foldCanvasGo);
            _foldCanvasGo = null; _foldRect = null; _foldDots = null;
            if (_markerTex != null) Object.Destroy(_markerTex);
            _canvasGo = null; _canvasRect = null; _canvas = null; _chipsRow = null;
            _stripRect = null; _stripAnim = 1f; _markerArea = null; _markerImage = null; _markerTex = null; _graphBtnGo = null; _graphBtnBg = null; _dragGhostGo = null;
            _selectBtnBg = null; DisposeGroupBars();
            _tabBar = null; _headRect = null; _headBg = null; _headLine = null; _playSlim = false; _viewGo = null; _viewOn = false; _viewItems.Clear();
            _headContent = null; _headScale = 1f; _fits.Clear(); _fitsPending = false; System.Array.Clear(_tabBg, 0, 4); System.Array.Clear(_tabLbl, 0, 4); System.Array.Clear(_tabInd, 0, 4);
            _playhead = null; _laneLabelHost = null; _laneDivs.Clear(); _laneRows.Clear(); _laneNames.Clear(); _colDiv = null; _laneFitPending = false; _emptyHint = null;
            _tooltipGo = null; _tooltipRect = null; _tooltipText = null;
            _chipRects.Clear(); _chipEvents.Clear(); _lanes.Clear(); _laneEvents = null; _laneExtra.Clear();
            _timePrefix = null; _beatPrefix = null; _bpmPrefix = null; _tileBpmPrefix = null; _baseBpmPrefix = null; _tempo.Clear(); _chipFloor = -2; _tlSig = int.MinValue;
            _zoom = 1f; _viewStart = 0f; _lastSelSeq = -1; _userZoomed = false; _draggingHead = false;
            _cursorForced = false;
            FadePlayCluster(null, false);
            _transportGo = null; _playIcon = null; _clockText = null; _bpmText = null;
            _autoBg = null; _autoLabel = null; _autoShown = false; _diffMenuGo = null;
            _transportOn = false;
            _modeCluster = null; _emBg = null; _emIcon = null; _diffLabel = null; _diffRect = null;
            _pmShown = null;
            _nfBg = null; _nfLabel = null; _nfShown = false; _diffShown = -1;
            _hitBg = null; _hitIcon = null; _hitShown = null;
            _resRect = null; _resLabel = null; _resShown = -1;
            _diffClosing = false; _diffAnim = 0f;
        }

        // ── selected-tile chips ─────────────────────────────────────────────

        private static void TickChips(scnEditor ed, bool want, ref string tip, ref Vector2 tipAt)
        {
            if (!want)
            {
                if (_chipsRow != null && _chipsRow.gameObject.activeSelf) _chipsRow.gameObject.SetActive(false);
                _chipFloor = -2;
                return;
            }
            var events = LevelEventList();
            var fl = ed.selectedFloors[ed.selectedFloors.Count - 1];
            if (events == null || fl == null)
            {
                if (_chipsRow != null && _chipsRow.gameObject.activeSelf) _chipsRow.gameObject.SetActive(false);
                return;
            }
            if (!_chipsRow.gameObject.activeSelf) _chipsRow.gameObject.SetActive(true);
            float chipY = -52f - Tweaks.AngleDropPx / Mathf.Max(0.01f, _canvas != null ? _canvas.scaleFactor : 1f);
            if (!Mathf.Approximately(_chipsRow.anchoredPosition.y, chipY)) _chipsRow.anchoredPosition = new Vector2(0f, chipY);

            /* Counting this floor's events is O(all level events) and ran every frame purely
               to notice a change. A different tile or a different total already implies one,
               and both are O(1) — the only case they miss is an event moved between floors
               with the total unchanged, which the cadence catches. */
            int seq = fl.seqID;
            if (seq != _chipFloor || events.Count != _chipTotal || --_chipScanCd <= 0)
            {
                _chipScanCd = 15;
                int n = 0;
                for (int i = 0; i < events.Count; i++)
                    if (events[i] != null && events[i].floor == seq) n++;
                if (seq != _chipFloor || n != _chipCount || events.Count != _chipTotal)
                {
                    _chipFloor = seq; _chipCount = n; _chipTotal = events.Count;
                    RebuildChips(seq, events);
                }
            }

            if (tip != null) return;
            Vector2 mouse = Input.mousePosition;
            for (int i = 0; i < _chipRects.Count; i++)
            {
                var r = _chipRects[i];
                if (r == null || !RectTransformUtility.RectangleContainsScreenPoint(r, mouse, null)) continue;
                tip = BuildTooltip(_chipEvents[i], false);
                var corners = new Vector3[4];
                r.GetWorldCorners(corners); // 0=BL 3=BR
                tipAt = new Vector2((corners[0].x + corners[3].x) * 0.5f, corners[0].y - 4f);
                break;
            }
        }

        private static void RebuildChips(int seq, List<LevelEvent> events)
        {
            for (int i = _chipsRow.childCount - 1; i >= 0; i--)
                Object.Destroy(_chipsRow.GetChild(i).gameObject);
            _chipRects.Clear();
            _chipEvents.Clear();

            // Heavily-evented tiles repeat the same type over and over — stack a type
            // into one "×N" chip once it appears more than 3 times (tooltip = 1st event).
            var counts = new Dictionary<LevelEventType, int>();
            for (int i = 0; i < events.Count; i++)
            {
                var e = events[i];
                if (e == null || e.floor != seq || EventFolders.IsMarker(e)) continue;
                counts[e.eventType] = counts.TryGetValue(e.eventType, out int n) ? n + 1 : 1;
            }
            int made = 0, skipped = 0;
            var stacked = new HashSet<LevelEventType>();
            Transform row = null;
            float rowW = 0f;
            const float MaxRowW = 880f;
            Transform Row(float nextW)
            {
                if (row == null || rowW + nextW > MaxRowW)
                {
                    var rGo = new GameObject("ChipRow", typeof(RectTransform));
                    rGo.transform.SetParent(_chipsRow, false);
                    var h = rGo.AddComponent<HorizontalLayoutGroup>();
                    h.spacing = 6f;
                    h.childAlignment = TextAnchor.MiddleCenter;
                    h.childForceExpandWidth = false;
                    h.childForceExpandHeight = false;
                    h.childControlWidth = true;
                    h.childControlHeight = true;
                    row = rGo.transform;
                    rowW = 0f;
                }
                rowW += nextW + 6f;
                return row;
            }
            for (int i = 0; i < events.Count; i++)
            {
                var e = events[i];
                if (e == null || e.floor != seq || EventFolders.IsMarker(e)) continue;
                bool stack = counts[e.eventType] > 3;
                if (stack && stacked.Contains(e.eventType)) continue;
                if (made >= MaxChips) { skipped++; continue; }
                string label = stack ? EventName(e) + " ×" + counts[e.eventType] : EventName(e);
                if (stack) stacked.Add(e.eventType);
                float w = label.Length * 8.5f + 24f;
                MakeChip(label, CategoryColor(PrimaryCategory(e)), e, Row(w));
                made++;
            }
            if (skipped > 0) MakeChip(string.Format(Loc.T("+{0} more"), skipped), UI.Theme.TextMuted, null, Row(100f));
            if (made == 0) MakeChip(Loc.T("No events"), UI.Theme.TextMuted, null, Row(100f));
        }

        private static void MakeChip(string label, Color cat, LevelEvent evt, Transform parent = null)
        {
            var go = new GameObject("Chip", typeof(RectTransform));
            go.transform.SetParent(parent != null ? parent : _chipsRow, false);
            var bg = go.AddComponent<RoundedRectGraphic>();
            bg.Radius = UI.Theme.Corner;
            bg.color = UI.Theme.Panel;
            bg.BorderWidth = 1f;
            bg.BorderColor = evt != null && !evt.active
                ? new Color(cat.r, cat.g, cat.b, 0.35f)
                : new Color(cat.r, cat.g, cat.b, 0.9f);
            bg.raycastTarget = false;
            if (evt != null)
            {
                // A click opens the event. A raycast target, so the press never reaches the level under the chip.
                bg.raycastTarget = true;
                var hh = go.AddComponent<UI.HoverHandler>();
                hh.OnEnter = () => { if (bg != null) bg.color = UI.Theme.ButtonBg; };
                hh.OnExit = () => { if (bg != null) bg.color = UI.Theme.Panel; };
                UI.ClickHandler.Attach(go, () =>
                {
                    scnEditor ed = null;
                    try { ed = scnEditor.instance; } catch { }
                    if (ed != null) ShowEvent(ed, evt);
                });
            }

            var txtGo = new GameObject("Label", typeof(RectTransform));
            txtGo.transform.SetParent(go.transform, false);
            var tr = (RectTransform)txtGo.transform;
            tr.anchorMin = Vector2.zero; tr.anchorMax = Vector2.one;
            tr.offsetMin = new Vector2(9f, 0f); tr.offsetMax = new Vector2(-9f, 0f);
            var t = txtGo.AddComponent<TextMeshProUGUI>();
            t.font = UI.Theme.TmpFont;
            t.fontSize = 14;
            t.color = evt != null && !evt.active ? UI.Theme.TextMuted : UI.Theme.Text;
            t.alignment = TextAlignmentOptions.Center;
            t.enableWordWrapping = false;
            t.overflowMode = TextOverflowModes.Overflow;
            t.raycastTarget = false;
            t.text = label;

            var le = go.AddComponent<LayoutElement>();
            le.preferredWidth = Mathf.Ceil(t.GetPreferredValues(label).x) + 20f;
            le.preferredHeight = 24f;

            _chipRects.Add((RectTransform)go.transform);
            _chipEvents.Add(evt);
        }

        // ── timeline ────────────────────────────────────────────────────────

        /* Slides the strip down off the screen edge instead of fading it. Its top edge goes all the
           way to 0, so BottomStripTop/BottomChromeTop move with it and everything stacked on them
           (docked side panels, mode chips, key hints, fold grip) grows or shrinks in step. */
        private static void SlideStrip(bool want)
        {
            if (_stripRect == null) return;
            if (_viewOn != want) { _viewOn = want; if (_viewGo != null) _viewGo.SetActive(want); }
            bool keep = UI.UiAnim.Advance(_stripRect.gameObject, want, ref _stripAnim, out float k);
            // With the Sapphire event dock replacing the game's bottom palette, the strip
            // can sit flush against the screen edge.
            bool dockOn = false;
            try { dockOn = MainClass.Settings != null && MainClass.Settings.EditorEventDock; } catch { }
            float gap = dockOn ? 0f : BottomGap;
            float y = gap - (_stripRect.sizeDelta.y + gap) * (1f - k);
            if (!Mathf.Approximately(_stripRect.anchoredPosition.y, y))
                _stripRect.anchoredPosition = new Vector2(0f, y);
            if (!keep && _stripRect.gameObject.activeSelf) _stripRect.gameObject.SetActive(false);
        }

        /* keepTransport: the strip is folded away but the header stays, so the transport and its
           readout keep running there (structure and playhead are still tracked, nothing drawn). */
        private static void TickTimeline(scnEditor ed, bool want, bool keepTransport, ref string tip, ref Vector2 tipAt)
        {
            /* The strip folds rather than blinking out. It keeps being laid out while it moves,
               so the fold reads as the strip leaving rather than the contents rearranging on the
               way. */
            if (!want && !keepTransport)
            {
                SlideStrip(false);
                // The transport sits in the header, which outlives the strip: with the strip gone
                // the game's own play cluster is back, so ours steps down.
                if (_transportOn) ApplyTransportLayout(false);
                return; // cursor + mode chips are ticked from Tick — they outlive the strip
            }
            var events = LevelEventList();
            var floors = ADOBase.lm != null ? ADOBase.lm.listFloors : null;
            if (events == null || floors == null || floors.Count == 0)
            {
                SlideStrip(false);
                if (_transportOn) ApplyTransportLayout(false);
                return;
            }
            SlideStrip(want);
            if (want) { TickZoomKeys(); TickLaneKeys(); }

            bool wantTransport = false;
            try
            {
                var ms = MainClass.Settings;
                wantTransport = ms != null && ms.EditorTransport;
            }
            catch { }
            if (wantTransport != _transportOn) ApplyTransportLayout(wantTransport);

            // Cheap structural signature (count + strided floor/active/angle sample) polled
            // a few times a second — catches add/delete/move/toggle and tile-angle edits
            // (which shift every beat position) without hashing everything per frame.
            if (--_scanCooldown <= 0)
            {
                _scanCooldown = 15;
                int sig = events.Count * 397 ^ floors.Count;
                sig = sig * 31 + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(events);   // undo swaps in copies
                int stride = Mathf.Max(1, events.Count / 64);
                for (int i = 0; i < events.Count; i += stride)
                {
                    var e = events[i];
                    if (e != null) sig = sig * 31 + e.floor * 2 + (e.active ? 1 : 0);
                }
                int fStride = Mathf.Max(1, floors.Count / 64);
                for (int i = 0; i < floors.Count; i += fStride)
                    if (floors[i] != null)
                        sig = sig * 31 + (int)(floors[i].angleLength * 1000.0) * 17
                            + (int)(floors[i].speed * 1000f) * 7
                            + (int)(floors[i].extraBeats * 100f);
                int dataSig = sig;   // the level itself; below, only what the lanes depend on
                if (TlMode >= 2)
                    sig = sig * 31 + (int)(_viewStart * _zoom * 4f) * 13 + (int)(Mathf.Log(Mathf.Max(1f, _zoom), 1.5f));
                if (sig != _tlSig)
                {
                    _tlSig = sig;
                    /* A mode switch or a pan in DECO/FILTER changes only the lanes: the song-time
                       axis, tempo map and time signature stand, and recomputing them was most of
                       the hitch on switching modes. */
                    bool timing = dataSig != _dataSig || _beatPrefix == null || _beatPrefix.Length != floors.Count;
                    _dataSig = dataSig;
                    RebuildStructure(events, floors, timing);
                    _viewDirty = true;
                }
            }

            // Playhead: the current tile while play-testing, else the selected tile. The
            // view follows it — centered on selection jumps, paged forward during playback.
            bool playing = ed.playMode;
            float selFrac = -1f;
            int selSeq = -1;
            if (playing)
            {
                try
                {
                    var c = scrController.instance;
                    if (c != null) selSeq = c.currentSeqID;
                    // Constant-speed playhead: the axis IS song time, so the conductor
                    // clock maps straight onto it. Tile-stepping would park on long holds
                    // and then lurch.
                    var cond = scrConductor.instance;
                    if (cond != null && _totalTime > 0.001)
                        selFrac = Mathf.Clamp01((float)(cond.songposition_minusi / _totalTime));
                    else if (selSeq >= 0)
                        selFrac = FracOfFloor(selSeq);
                }
                catch { }
                _lastSelSeq = selSeq;
                float w = 1f / _zoom;
                if (selFrac >= 0f && (selFrac < _viewStart || selFrac > _viewStart + w * 0.95f))
                {
                    _viewStart = Mathf.Clamp(selFrac - w * 0.1f, 0f, 1f - w);
                    _viewDirty = true;
                }
            }
            else
            {
                var sel = ed.selectedFloors;
                if (sel != null && sel.Count > 0 && sel[sel.Count - 1] != null)
                {
                    selSeq = sel[sel.Count - 1].seqID;
                    selFrac = FracOfFloor(selSeq);
                }
                if (selSeq != _lastSelSeq)
                {
                    _lastSelSeq = selSeq;
                    float w = 1f / _zoom;
                    if (selFrac >= 0f && (selFrac < _viewStart + w * 0.05f || selFrac > _viewStart + w * 0.95f))
                    {
                        _viewStart = Mathf.Clamp(selFrac - w * 0.5f, 0f, 1f - w);
                        _viewDirty = true;
                    }
                }
            }

            if (_transportOn) UpdateTransport(ed, playing, selSeq);
            if (!want) return;   // folded: the header's transport and readout only
            TickCamInspector(ed);

            Vector2 mouse = Input.mousePosition;
            bool hoverStrip = RectTransformUtility.RectangleContainsScreenPoint(_stripRect, mouse, null);

            // Drag the playhead to scrub — selects the tile nearest the mouse, riding the
            // editor's own camera jump. Grab zone is ±8px around the line, edit mode only.
            if (playing) _draggingHead = false;
            else if (_draggingHead)
            {
                if (!Input.GetMouseButton(0)) _draggingHead = false;
                else
                {
                    Vector2 lp;
                    if (RectTransformUtility.ScreenPointToLocalPointInRectangle(_markerArea, mouse, null, out lp))
                    {
                        var rct = _markerArea.rect;
                        float f = _viewStart + Mathf.Clamp01((lp.x - rct.xMin) / Mathf.Max(1f, rct.width)) / _zoom;
                        int fi = FloorAtFrac(f);
                        if (fi >= 0 && fi < floors.Count && fi != selSeq)
                        {
                            try { ed.SelectFloor(floors[fi], true); } catch { }
                            selSeq = fi;
                            selFrac = FracOfFloor(fi);
                            _lastSelSeq = fi; // keep the auto-scroll from recentering mid-drag
                        }
                    }
                }
            }
            else if (Input.GetMouseButtonDown(0) && selFrac >= 0f
                && RectTransformUtility.RectangleContainsScreenPoint(_stripRect, mouse, null))
            {
                Vector2 lp;
                if (RectTransformUtility.ScreenPointToLocalPointInRectangle(_markerArea, mouse, null, out lp))
                {
                    var rct = _markerArea.rect;
                    float headX = rct.xMin + (selFrac - _viewStart) * _zoom * rct.width;
                    // Keyframe modes: the playhead is only grabbable by its top KNOB —
                    // claiming the whole column made keyframes under the marker unclickable.
                    // Select events: marks beside the line are there to be clicked, too.
                    bool inGrabZone = KeyframeMode || EventSelect.On ? lp.y > rct.yMax - 14f : true;
                    if (_lastTransH > 0f && lp.y > rct.yMax) inGrabZone = false;   // the groups' bars
                    if (inGrabZone && Mathf.Abs(lp.x - headX) <= 8f) _draggingHead = true;
                }
            }

            /* Wheel over the strip: Ctrl/Cmd+wheel zooms around the pointer; plain wheel pans when
               zoomed in. Before, the wheel did nothing at all until the view was zoomed with the
               - + buttons, so it read as broken. Pow keeps a trackpad's small deltas smooth. */
            if (hoverStrip)
            {
                float wheel = MainClass.WheelY;
                if (wheel != 0f)
                {
                    bool zoomKey = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)
                        || Input.GetKey(KeyCode.LeftCommand) || Input.GetKey(KeyCode.RightCommand);
                    if (zoomKey)
                    {
                        float anchor = 0.5f;
                        Vector2 zp;
                        if (_markerArea != null && RectTransformUtility.ScreenPointToLocalPointInRectangle(_markerArea, mouse, null, out zp))
                            anchor = Mathf.Clamp01((zp.x - _markerArea.rect.xMin) / Mathf.Max(1f, _markerArea.rect.width));
                        Zoom(Mathf.Pow(1.25f, wheel), anchor);
                    }
                    else if (_zoom > 1f)
                    {
                        _viewStart = Mathf.Clamp(_viewStart - wheel * 0.1f / _zoom, 0f, 1f - 1f / _zoom);
                        _tipEvent = null;   // no repaint for a pan (below), and the tooltip follows what is under the pointer now
                    }
                }
            }

            /* UV-scroll: the marker texture holds TEXPAD× the visible span, so pure view movement
               (pan / scrub / playback paging) just scrolls the RawImage's uvRect — no ~1-2 MB
               clear + SetPixels32 + GPU upload. The texture is only RE-rendered when the view
               leaves the padded window (must be THIS frame or the exposed edge shows blank), when
               the zoom changes (the padded span is zoom-relative), or on a content edit
               (_viewDirty — throttled, a ≤1-frame delay is imperceptible). */
            float viewSpanF = 1f / _zoom;
            bool outOfRange = _markerTex == null || _zoom != _texZoom
                || _viewStart < _texStart - 1e-6f
                || _viewStart + viewSpanF > _texStart + _texSpan + 1e-6f;
            if (outOfRange || (_viewDirty && (Time.frameCount & (playing ? 3 : 1)) == 0))
            {
                // re-center the padded window on the current view
                _texSpan = Mathf.Min(1f, viewSpanF * TEXPAD);
                _texStart = Mathf.Clamp(_viewStart - (_texSpan - viewSpanF) * 0.5f, 0f, Mathf.Max(0f, 1f - _texSpan));
                _texZoom = _zoom;
                RenderMarkers();
                _viewDirty = false;
            }
            if (_markerImage != null && _texSpan > 1e-6f)
            {
                float uvX = (_viewStart - _texStart) / _texSpan;
                float uvW = viewSpanF / _texSpan;
                var uv = _markerImage.uvRect;
                if (Mathf.Abs(uv.x - uvX) > 1e-5f || Mathf.Abs(uv.width - uvW) > 1e-5f)
                    _markerImage.uvRect = new Rect(uvX, 0f, uvW, 1f);
            }

            if (_laneFitPending) FitLaneColumn();
            // Playhead placement (hidden when the selection sits outside the view).
            float areaW = _markerArea.rect.width;
            float px = (selFrac - _viewStart) * _zoom * areaW;
            bool showHead = selFrac >= 0f && px >= -1f && px <= areaW + 1f;
            if (_playhead.gameObject.activeSelf != showHead) _playhead.gameObject.SetActive(showHead);
            // Only move on real change: an unconditional write re-batches the whole strip
            // canvas every frame (invisible to the Tick profiler; scales with visible UI).
            if (showHead && !Mathf.Approximately(_playhead.anchoredPosition.x, px))
                _playhead.anchoredPosition = new Vector2(px, 0f);

            TickGroupBars(ed);
            TickCamDrag(ed, floors, mouse);
            if (TickBox(ed, floors, mouse, playing)) return;
            if (UI.EditorDropdown.IsOpen || UI.ConfirmBox.IsOpen) return;   // drawn over the strip: the press is theirs

            /* Cam-mode lane-label expand — MANUAL hit test like every other strip
               interaction. EventSystem clicks on the labels kept dying: pointer-down and
               pointer-up must land on the same object, and structure rebuilds destroy the
               label objects between the two. */
            if (CamMode && !playing && Input.GetMouseButtonDown(0) && _laneLabelHost != null
                && RectTransformUtility.RectangleContainsScreenPoint(_laneLabelHost, mouse, null))
            {
                Vector2 ll;
                if (RectTransformUtility.ScreenPointToLocalPointInRectangle(_laneLabelHost, mouse, null, out ll))
                {
                    float fromTop = _laneLabelHost.rect.yMax - ll.y;
                    bool dummySub;
                    int idx = LaneAtY(fromTop, out dummySub);
                    if (idx >= 0)
                    {
                        _expandedLane = _expandedLane == idx ? -1 : idx;
                        _tlSig = 0; _scanCooldown = 0; _viewDirty = true;
                        SapphireLog.Log("Lane expand: " + idx + " → " + (_expandedLane >= 0 ? "open" : "closed"));
                        return;
                    }
                }
            }

            // Hover: nearest marker in the lane under the mouse (not while scrubbing).
            if (tip != null || _laneEvents == null || _draggingHead) return;
            if (_dragEvt != null && _dragMoved) return; // dragging a keyframe, not hovering
            if (!RectTransformUtility.RectangleContainsScreenPoint(_markerArea, mouse, null)) return;
            Vector2 local;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(_markerArea, mouse, null, out local)) return;
            var rect = _markerArea.rect;
            float frac = _viewStart + Mathf.Clamp01((local.x - rect.xMin) / Mathf.Max(1f, rect.width)) / _zoom;
            float yFromTop = rect.yMax - local.y;
            bool inSubRow;
            int lane = LaneAtY(yFromTop, out inSubRow);
            bool inTracks = inSubRow && !CamMode;   // an open lane's tracks (EVENTS)
            if (!CamMode) inSubRow = false;
            LevelEvent hit = null;
            if (inTracks)
                hit = TrackHit(lane, yFromTop - LaneTop(lane) - LaneHOf(lane), frac, 6f / (Mathf.Max(1f, rect.width) * _zoom));
            else if (inSubRow)
            {
                // diamonds live at fanned PADDED-texture positions — map mouse → visible frac →
                // padded texture x to match _subKf's stored cx (texture is wider than the view now)
                float tv = Mathf.Clamp01((local.x - rect.xMin) / Mathf.Max(1f, rect.width));
                float fx = _viewStart + tv / _zoom;
                float texX = (fx - _texStart) / Mathf.Max(1e-6f, _texSpan) * TexW;
                float best = 10f;
                foreach (var kf in _subKf)
                {
                    float d = Mathf.Abs(kf.Key - texX);
                    if (d < best) { best = d; hit = kf.Value; }
                }
            }
            else if (lane >= 0 && lane < _laneEvents.Length && TracksOf(lane) == null)
            {
                float tol = 6f / (Mathf.Max(1f, rect.width) * _zoom);
                hit = KeyframeMode
                    ? CamSpanHit(_laneEvents[lane], frac, tol)   // whole bar body is clickable
                    : NearestInLane(_laneEvents[lane], frac, tol);
            }
            if (hit != null)
            {
                // Cache by hovered event: BuildTooltip allocs a StringBuilder + reflects the data
                // dict — rebuilding it every hover frame was needless GC. Marker repaints (edits)
                // clear _tipEvent so the text refreshes.
                if (!ReferenceEquals(hit, _tipEvent)) { _tipEvent = hit; _tipCache = BuildTooltip(hit, true); }
                tip = _tipCache;
                tipAt = new Vector2(mouse.x, mouse.y + 14f); // strip is at the bottom → open upward
            }
            // Click a marker to select its tile; click empty strip to move the playhead
            // to that spot (and keep scrubbing while held). Both ride the camera jump.
            // Keyframe modes: right-click a keyframe → visual ease picker for that event.
            if (!playing && KeyframeMode && hit != null && Input.GetMouseButtonDown(1))
            {
                EditorEasePicker.Open(hit, mouse);
                return;
            }
            // Cam mode: right-click EMPTY lane space → new set keyframe for that lane's
            // property at that tile, carrying the current value (camera doesn't jump).
            if (!playing && CamMode && hit == null && !inSubRow && Input.GetMouseButtonDown(1)
                && lane >= 0 && lane < _laneEvents.Length)
            {
                CreateCamKeyframe(ed, floors, lane, frac);
                return;
            }
            if (!playing && EventSelect.On && Input.GetMouseButtonDown(0)) PressSelecting(ed, floors, hit, lane, frac, yFromTop, inTracks);
            else if (!playing && Input.GetMouseButtonDown(0))
            {
                if (CamMode && hit != null)
                {
                    if (inSubRow)
                    {
                        // retiming lives HERE: hold-and-move drags the diamond to a new
                        // tile; a plain click just selects.
                        _dragEvt = hit; _dragStartX = local.x; _dragMoved = false; _dragLane = lane;
                    }
                    else
                    {
                        // main view: select tile + inline row + open THAT event's panel
                        if (hit.floor >= 0 && hit.floor < floors.Count)
                            try { ed.SelectFloor(floors[hit.floor], true); } catch { }
                        _camSel = hit; _camSelDirty = true; _camSelLane = lane;
                        _showEvt = hit; _showDelay = 3;
                        _tlSig = 0; _scanCooldown = 0; _viewDirty = true;
                    }
                }
                else
                {
                    int target = hit != null ? hit.floor : FloorAtFrac(frac);
                    if (target >= 0 && target < floors.Count)
                        try { ed.SelectFloor(floors[target], true); } catch { }
                    if (hit == null)
                    {
                        _draggingHead = true;
                        if (CamMode && _camSel != null) { _camSel = null; _camSelDirty = true; }
                    }
                    else { _showEvt = hit; _showDelay = 3; } // then open THAT event (deferred: the
                                                              // selection change rebuilds the inspector)
                }
            }

            if (_showEvt != null && --_showDelay <= 0)
            {
                var evt = _showEvt; _showEvt = null;
                ShowEvent(ed, evt);
            }
        }

        // Opens that event in the event settings. Its tile must be the selected one.
        private static void ShowEvent(scnEditor ed, LevelEvent evt)
        {
            try
            {
                // index of this instance among same-type events on its floor
                int idx = 0;
                foreach (var e in ed.events)
                {
                    if (e == null || e.floor != evt.floor || e.eventType != evt.eventType) continue;
                    if (ReferenceEquals(e, evt)) break;
                    idx++;
                }
                EditorEventPanel.ShowPanel(ed, evt.eventType, idx);
            }
            catch { }
        }

        private static LevelEvent _showEvt;   // marker-click → open this exact event
        private static int _showDelay;

        // ── cam keyframe dragging + inline selection ────────────────────────
        private static LevelEvent _dragEvt;
        private static float _dragStartX;
        private static bool _dragMoved;
        private static int _dragLane;
        internal static int _camSelLane;
        internal static LevelEvent _camSel;   // keyframe shown in the inline inspector
        internal static bool _camSelDirty;
        private static int _camSelCheckCd;   // frames until the next _camSel liveness check

        /* Inline keyframe inspector (the "expanded track"): a row of editable fields at
           the top of the strip for the clicked keyframe — duration, position, rotation,
           zoom, ease. Typing a value ENABLES the property; clearing a field disables it
           (the panel's on/off toggle equivalent). Every commit goes through SaveStateScope. */
        private static void TickCamInspector(scnEditor ed)
        {
            bool want = CamMode && _camSel != null && ed != null && !ed.playMode;
            if (!want)
            {
                if (_camSel != null && !CamMode) { _camSel = null; _camSelDirty = true; }
                if (_camInspHost != null && _camInspHost.gameObject.activeSelf)
                { _camInspHost.gameObject.SetActive(false); _tlSig = 0; _scanCooldown = 0; }
                return;
            }
            // ESC closes the row along with the game's deselect
            if (UI.EscKey.Down(UI.EscKey.Layer.None)) { _camSel = null; _camSelDirty = true; _tlSig = 0; _scanCooldown = 0; return; }
            /* O(all level events) with a virtual Equals per element (LevelEvent overrides
               none) — and people park in CAM mode for whole sessions, so this ran every
               frame for nothing. The selection only dies on an edit; check on a cadence. */
            if (--_camSelCheckCd <= 0)
            {
                _camSelCheckCd = 15;
                if (!ed.events.Contains(_camSel)) { _camSel = null; _camSelDirty = true; _tlSig = 0; return; }
            }
            if (!_camSelDirty) return;
            _camSelDirty = false;
            BuildCamInspector(ed, _camSel);
        }

        private static void BuildCamInspector(scnEditor ed, LevelEvent evt)
        {
            if (_camInspHost == null)
            {
                var go = new GameObject("CamInspector", typeof(RectTransform));
                go.transform.SetParent(_stripRect, false);
                _camInspHost = (RectTransform)go.transform;
                _camInspHost.anchorMin = new Vector2(0f, 1f);
                _camInspHost.anchorMax = new Vector2(1f, 1f);
                _camInspHost.pivot = new Vector2(0.5f, 1f);
                _camInspHost.offsetMin = new Vector2(12f, -CamInspH); // transport lives in its own band now
                _camInspHost.offsetMax = new Vector2(-StripPad, 0f);
            }
            _camInspHost.gameObject.SetActive(true);
            for (int i = _camInspHost.childCount - 1; i >= 0; i--)
                Object.Destroy(_camInspHost.GetChild(i).gameObject);

            float x = 0f;
            x = CamInspLabel(x, evt.eventType + " · #" + evt.floor, 170f);
            x = CamInspField(x, Loc.T("Beats"), 64f, CamNum(evt, "duration"), s => CamCommitNum(evt, "duration", s, false));
            Vector2 pos = Vector2.zero;
            bool hasPos = false;
            try { var d = EventData(evt); if (d != null && d.TryGetValue("position", out var v) && v is Vector2 p) { pos = p; hasPos = true; } }
            catch { }
            if (hasPos)
            {
                x = CamInspField(x, "X", 60f, CamDisabled(evt, "position") || float.IsNaN(pos.x) ? "" : Trim(pos.x),
                    s => CamCommitPos(evt, s, true));
                x = CamInspField(x, "Y", 60f, CamDisabled(evt, "position") || float.IsNaN(pos.y) ? "" : Trim(pos.y),
                    s => CamCommitPos(evt, s, false));
            }
            x = CamInspField(x, Loc.T("Rotation"), 66f, CamTouchesNumber(evt, "rotation") ? CamNum(evt, "rotation") : "",
                s => CamCommitNum(evt, "rotation", s, true));
            x = CamInspField(x, Loc.T("Zoom"), 72f, CamTouchesNumber(evt, "zoom") ? CamNum(evt, "zoom") : "",
                s => CamCommitNum(evt, "zoom", s, true));
            x = CamInspButtonAt(x, Loc.T("Ease"), 76f, () => EditorEasePicker.Open(evt, Input.mousePosition));
            CamInspButtonAt(x, Loc.T("Graph"), 86f, () => EditorGraph.Open(_camSelLane));
        }

        private static string Trim(float v) => v.ToString("0.###");

        private static string CamNum(LevelEvent evt, string key)
        {
            try
            {
                var d = EventData(evt);
                if (d == null || !d.TryGetValue(key, out var v) || v == null) return "";
                float f = System.Convert.ToSingle(v);
                return float.IsNaN(f) ? "" : Trim(f);
            }
            catch { return ""; }
        }

        // Commit a numeric field; empty string disables the property (togglable = true).
        private static void CamCommitNum(LevelEvent evt, string key, string s, bool togglable)
        {
            var ed = scnEditor.instance;
            if (ed == null) return;
            try
            {
                using (new SaveStateScope(ed))
                {
                    if (string.IsNullOrWhiteSpace(s))
                    {
                        if (togglable && evt.disabled != null && evt.disabled.ContainsKey(key)) evt.disabled[key] = true;
                    }
                    else if (ExprEval.TryParseFloat(s, out float f))
                    {
                        evt[key] = f;
                        if (evt.disabled != null && evt.disabled.ContainsKey(key)) evt.disabled[key] = false;
                    }
                }
            }
            catch (System.Exception ex) { SapphireLog.Log("Timeline: edit failed: " + ex.Message); }
            _tlSig = 0; _scanCooldown = 0; _viewDirty = true; _camSelDirty = true;
        }

        private static void CamCommitPos(LevelEvent evt, string s, bool isX)
        {
            var ed = scnEditor.instance;
            if (ed == null) return;
            try
            {
                Vector2 p = Vector2.zero;
                var d = EventData(evt);
                if (d != null && d.TryGetValue("position", out var v) && v is Vector2 cur) p = cur;
                using (new SaveStateScope(ed))
                {
                    float f = string.IsNullOrWhiteSpace(s) ? float.NaN
                        : (ExprEval.TryParseFloat(s, out float pf) ? pf : (isX ? p.x : p.y));
                    var np = isX ? new Vector2(f, p.y) : new Vector2(p.x, f);
                    evt["position"] = np;
                    bool any = !float.IsNaN(np.x) || !float.IsNaN(np.y);
                    if (evt.disabled != null && evt.disabled.ContainsKey("position")) evt.disabled["position"] = !any;
                }
            }
            catch (System.Exception ex) { SapphireLog.Log("Timeline: edit failed: " + ex.Message); }
            _tlSig = 0; _scanCooldown = 0; _viewDirty = true; _camSelDirty = true;
        }

        private static float CamInspLabel(float x, string text, float w)
        {
            var go = new GameObject("L", typeof(RectTransform));
            go.transform.SetParent(_camInspHost, false);
            var r = (RectTransform)go.transform;
            r.anchorMin = new Vector2(0f, 0.5f); r.anchorMax = new Vector2(0f, 0.5f);
            r.pivot = new Vector2(0f, 0.5f);
            r.anchoredPosition = new Vector2(x, 0f);
            r.sizeDelta = new Vector2(w, 22f);
            var t = go.AddComponent<TextMeshProUGUI>();
            t.font = UI.Theme.TmpFont; t.fontSize = 14f;
            t.color = UI.Theme.TextMuted; t.alignment = TextAlignmentOptions.Left;
            t.enableWordWrapping = false; t.raycastTarget = false;
            t.text = text;
            return x + w + 8f;
        }

        private static float CamInspField(float x, string label, float w, string value, System.Action<string> commit)
        {
            var lgo = new GameObject("FL", typeof(RectTransform));
            lgo.transform.SetParent(_camInspHost, false);
            var lr = (RectTransform)lgo.transform;
            lr.anchorMin = new Vector2(0f, 0.5f); lr.anchorMax = new Vector2(0f, 0.5f);
            lr.pivot = new Vector2(0f, 0.5f);
            lr.anchoredPosition = new Vector2(x, 0f);
            lr.sizeDelta = new Vector2(200f, 22f);
            var lt = lgo.AddComponent<TextMeshProUGUI>();
            lt.font = UI.Theme.TmpFont; lt.fontSize = 13f;
            lt.color = UI.Theme.TextMuted; lt.alignment = TextAlignmentOptions.Left;
            lt.enableWordWrapping = false; lt.overflowMode = TextOverflowModes.Overflow;
            lt.raycastTarget = false;
            lt.text = label;
            float lw = Mathf.Min(72f, label.Length * 8f + 6f);
            lr.sizeDelta = new Vector2(lw, 26f);
            x += lw + 4f;

            var go = new GameObject("F", typeof(RectTransform));
            go.transform.SetParent(_camInspHost, false);
            var r = (RectTransform)go.transform;
            r.anchorMin = new Vector2(0f, 0.5f); r.anchorMax = new Vector2(0f, 0.5f);
            r.pivot = new Vector2(0f, 0.5f);
            r.anchoredPosition = new Vector2(x, 0f);
            r.sizeDelta = new Vector2(w, 30f);
            var bg = go.AddComponent<RoundedRectGraphic>();
            bg.Radius = UI.Theme.Corner;
            bg.color = UI.Theme.Field;
            bg.raycastTarget = true;
            var txtGo = new GameObject("T", typeof(RectTransform));
            txtGo.transform.SetParent(go.transform, false);
            var tr = (RectTransform)txtGo.transform;
            tr.anchorMin = Vector2.zero; tr.anchorMax = Vector2.one;
            tr.offsetMin = new Vector2(7f, 0f); tr.offsetMax = new Vector2(-7f, 0f);
            var txt = UI.UIBuilder.Tmp(txtGo, value, 14f, TextAnchor.MiddleLeft, UI.Theme.Text);
            txt.richText = false;
            var field = UI.UIBuilder.BuildInputField(go, txt);
            field.lineType = TMP_InputField.LineType.SingleLine;
            field.text = value;
            field.onEndEdit.AddListener(sv => commit(sv));
            return x + w + 10f;
        }

        private static float CamInspButtonAt(float x, string label, float w, System.Action onClick)
        {
            CamInspButton(x, label, w, onClick);
            return x + w + 8f;
        }

        private static void CamInspButton(float x, string label, float w, System.Action onClick)
        {
            var go = new GameObject("B", typeof(RectTransform));
            go.transform.SetParent(_camInspHost, false);
            var r = (RectTransform)go.transform;
            r.anchorMin = new Vector2(0f, 0.5f); r.anchorMax = new Vector2(0f, 0.5f);
            r.pivot = new Vector2(0f, 0.5f);
            r.anchoredPosition = new Vector2(x, 0f);
            r.sizeDelta = new Vector2(w, 30f);
            var bg = go.AddComponent<RoundedRectGraphic>();
            bg.Radius = UI.Theme.Corner;
            bg.color = UI.Theme.ButtonBg;
            bg.raycastTarget = true;
            var txtGo = new GameObject("T", typeof(RectTransform));
            txtGo.transform.SetParent(go.transform, false);
            var tr = (RectTransform)txtGo.transform;
            tr.anchorMin = Vector2.zero; tr.anchorMax = Vector2.one;
            tr.offsetMin = tr.offsetMax = Vector2.zero;
            var txt = UI.UIBuilder.Tmp(txtGo, label, 14f, TextAnchor.MiddleCenter, UI.Theme.Text);
            txt.raycastTarget = false;
            UI.ClickHandler.Attach(go, onClick);
        }

        // ── deco/filter string lanes ─────────────────────────────────────────
        private static bool IsStrModeEvent(LevelEvent e)
        {
            if (TlMode == 2)
                return e.eventType == LevelEventType.MoveDecorations
                    || e.eventType == LevelEventType.EmitParticle
                    || e.eventType == LevelEventType.SetParticle
                    || e.eventType == LevelEventType.SetText;
            if (TlMode == 3)
                return e.eventType == LevelEventType.SetFilter
                    || e.eventType == LevelEventType.SetFilterAdvanced;
            return false;
        }

        private static IEnumerable<string> KeysOf(LevelEvent e)
        {
            var d = EventData(e);
            if (d == null) yield break;
            if (TlMode == 2)
            {
                if (!d.TryGetValue("tag", out var tv) || !(tv is string tags)) yield break;
                foreach (var t in tags.Split(' '))
                    if (!string.IsNullOrEmpty(t)) yield return t;
            }
            else if (TlMode == 3)
            {
                if (d.TryGetValue("filter", out var fv) && fv != null)
                {
                    var n = fv.ToString();
                    // CameraFilterPack_Blur_BlurHole → Blur_BlurHole (lane labels stay short)
                    if (n.StartsWith("CameraFilterPack_")) n = n.Substring(17);
                    if (n.Length > 0) yield return n;
                }
            }
        }

        /* Lanes = the tags/filters VISIBLE in the current view window, capped at 8 by
           frequency — a level's hundreds of deco tags would be unusable as rows. The view
           window is part of the structure signature, so panning re-derives the lanes. */
        private static void BuildStringLanes(List<LevelEvent> events)
        {
            _strLanes.Clear();
            float vEnd = _viewStart + 1f / Mathf.Max(1f, _zoom);
            float m = (vEnd - _viewStart) * 0.05f;
            var counts = new Dictionary<string, int>();
            foreach (var e in events)
            {
                if (e == null || !IsStrModeEvent(e)) continue;
                float frac = FracOfFloor(e.floor);
                if (frac < _viewStart - m || frac > vEnd + m) continue;
                foreach (var key in KeysOf(e))
                    counts[key] = counts.TryGetValue(key, out int n) ? n + 1 : 1;
            }
            var sorted = new List<KeyValuePair<string, int>>(counts);
            sorted.Sort((a, b) =>
            {
                int c = b.Value.CompareTo(a.Value);
                return c != 0 ? c : string.CompareOrdinal(a.Key, b.Key);
            });
            for (int i = 0; i < sorted.Count && i < 8; i++) _strLanes.Add(sorted[i].Key);
        }

        private static Color StrLaneColor(int i) =>
            Color.HSVToRGB((0.11f + (i + _strHueOff) * 0.618034f) % 1f, 0.55f, 0.95f);

        /* Per-property keyframe independence: retiming ONE property of an event that
           carries several must SPLIT it — a clone carrying just that property moves to the
           new tile, the original keeps the rest. comp: "position" | "posx" | "posy" |
           "rotation" | "zoom". Returns the event that carries comp afterwards. Caller
           provides the SaveStateScope. */
        internal static LevelEvent SplitForRetime(scnEditor ed, LevelEvent evt, string comp, int newFloor)
        {
            bool posWhole = comp == "position";
            bool posX = comp == "posx", posY = comp == "posy";
            bool isPos = posWhole || posX || posY;
            bool othersTouched =
                (!isPos && (CamTouchesPosition(evt) || CamTouchesNumber(evt, comp == "rotation" ? "zoom" : "rotation")))
                || (isPos && (CamTouchesNumber(evt, "rotation") || CamTouchesNumber(evt, "zoom")))
                || (posX && PosCompTouched(evt, false)) || (posY && PosCompTouched(evt, true));
            if (!othersTouched)
            {
                evt.floor = newFloor;
                ed.ApplyEventsToFloors();
                return evt;
            }
            var clone = evt.Copy();
            clone.floor = newFloor;
            // clone keeps ONLY comp; original loses comp
            if (isPos)
            {
                SetPropOff(clone, "rotation"); SetPropOff(clone, "zoom");
                if (posX || posY)
                {
                    var p = PosOf(clone);
                    clone["position"] = posX ? new Vector2(p.x, float.NaN) : new Vector2(float.NaN, p.y);
                    var q = PosOf(evt);
                    evt["position"] = posX ? new Vector2(float.NaN, q.y) : new Vector2(q.x, float.NaN);
                    if (!PosCompTouched(evt, true) && !PosCompTouched(evt, false)) SetPropOff(evt, "position");
                }
                else SetPropOff(evt, "position");
            }
            else
            {
                SetPropOff(clone, "position");
                SetPropOff(clone, comp == "rotation" ? "zoom" : "rotation");
                SetPropOff(evt, comp);
            }
            ed.events.Add(clone);
            ed.ApplyEventsToFloors();
            return clone;
        }

        // The property's value AT a tile = the target of the last earlier keyframe
        // touching it, else the level-settings camera default. comp: 0=x 1=y 2=rot 3=zoom.
        private static float CamValueAt(scnEditor ed, int floor, int comp)
        {
            LevelEvent best = null;
            foreach (var e in ed.events)
            {
                if (e == null || !e.active || e.eventType != LevelEventType.MoveCamera) continue;
                if (e.floor > floor) continue;
                bool touches = comp <= 1 ? PosCompTouched(e, comp == 0)
                    : CamTouchesNumber(e, comp == 2 ? "rotation" : "zoom");
                if (!touches) continue;
                if (best == null || e.floor > best.floor) best = e;
            }
            if (best != null)
            {
                var d = EventData(best);
                if (d != null)
                {
                    if (comp <= 1 && d.TryGetValue("position", out var pv) && pv is Vector2 p)
                        return comp == 0 ? p.x : p.y;
                    if (comp >= 2 && d.TryGetValue(comp == 2 ? "rotation" : "zoom", out var nv) && nv != null)
                        try { return System.Convert.ToSingle(nv); } catch { }
                }
            }
            try
            {
                var ld = scnGame.instance != null ? scnGame.instance.levelData : null;
                if (ld != null)
                    return comp == 3 ? ld.camZoom : comp == 2 ? ld.camRotation
                        : comp == 0 ? ld.camPosition.x : ld.camPosition.y;
            }
            catch { }
            return comp == 3 ? 100f : 0f;
        }

        private static void CreateCamKeyframe(scnEditor ed, List<scrFloor> floors, int lane, float frac)
        {
            int floor = FloorAtFrac(frac);
            if (floor <= 0 || floor >= floors.Count) return;
            try
            {
                var evt = new LevelEvent(floor, LevelEventType.MoveCamera);
                evt["duration"] = 0f;
                evt["ease"] = DG.Tweening.Ease.Linear;
                if (lane == 0)
                {
                    evt["position"] = new Vector2(CamValueAt(ed, floor, 0), CamValueAt(ed, floor, 1));
                    SetPropOff(evt, "rotation"); SetPropOff(evt, "zoom");
                }
                else if (lane == 1)
                {
                    evt["rotation"] = CamValueAt(ed, floor, 2);
                    SetPropOff(evt, "position"); SetPropOff(evt, "zoom");
                }
                else
                {
                    evt["zoom"] = CamValueAt(ed, floor, 3);
                    SetPropOff(evt, "position"); SetPropOff(evt, "rotation");
                }
                using (new SaveStateScope(ed))
                {
                    ed.events.Add(evt);
                    ed.ApplyEventsToFloors();
                }
                try { ed.SelectFloor(floors[floor], true); } catch { }
                _camSel = evt; _camSelDirty = true; _camSelLane = lane;
                _tlSig = 0; _scanCooldown = 0; _viewDirty = true;
            }
            catch (System.Exception ex) { SapphireLog.Log("Timeline: create keyframe failed: " + ex.Message); }
        }

        private static Vector2 PosOf(LevelEvent e)
        {
            var d = EventData(e);
            return d != null && d.TryGetValue("position", out var v) && v is Vector2 p ? p : new Vector2(float.NaN, float.NaN);
        }

        internal static bool PosCompTouched(LevelEvent e, bool isX)
        {
            if (CamDisabled(e, "position")) return false;
            var p = PosOf(e);
            return !float.IsNaN(isX ? p.x : p.y);
        }

        private static void SetPropOff(LevelEvent e, string key)
        {
            try { if (e.disabled != null) e.disabled[key] = true; } catch { }
        }

        private static void TickCamDrag(scnEditor ed, List<scrFloor> floors, Vector2 mouse)
        {
            if (_dragEvt == null) return;
            if (!CamMode) { _dragEvt = null; return; }
            Vector2 local;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(_markerArea, mouse, null, out local))
            { if (Input.GetMouseButtonUp(0)) { _dragEvt = null; SyncDragGhost(false, mouse); } return; }
            var rect = _markerArea.rect;
            float frac = _viewStart + Mathf.Clamp01((local.x - rect.xMin) / Mathf.Max(1f, rect.width)) / _zoom;
            if (!_dragMoved && Mathf.Abs(local.x - _dragStartX) > 6f) _dragMoved = true;
            SyncDragGhost(_dragMoved, mouse);
            if (!Input.GetMouseButtonUp(0)) return;
            SyncDragGhost(false, mouse);
            var evt = _dragEvt; _dragEvt = null;
            if (_dragMoved)
            {
                int nf = FloorAtFrac(frac);
                if (nf > 0 && nf < floors.Count && nf != evt.floor)
                {
                    // per-property retime: splits the event when it carries other props
                    string comp = _dragLane == 1 ? "rotation" : _dragLane == 2 ? "zoom" : "position";
                    try
                    {
                        using (new SaveStateScope(ed))
                            SplitForRetime(ed, evt, comp, nf);
                    }
                    catch (System.Exception ex) { SapphireLog.Log("Timeline: keyframe move failed: " + ex.Message); }
                    _tlSig = 0; _scanCooldown = 0; _viewDirty = true;
                }
                return;
            }
            // plain click: select the tile, open the inline row AND that event's panel
            if (evt.floor >= 0 && evt.floor < floors.Count)
                try { ed.SelectFloor(floors[evt.floor], true); } catch { }
            _camSel = evt; _camSelDirty = true; _camSelLane = _dragLane;
            _showEvt = evt; _showDelay = 3;
            _tlSig = 0; _scanCooldown = 0; _viewDirty = true; // strip grows for the inspector row
        }

        private static float FracOfFloor(int floor)
        {
            if (_timePrefix == null || floor < 0 || floor >= _timePrefix.Length) return -1f;
            return Mathf.Clamp01((float)(_timePrefix[floor] / _totalTime));
        }

        // Inverse of FracOfFloor: the floor whose beat is nearest the given fraction.
        private static int FloorAtFrac(float frac)
        {
            if (_timePrefix == null || _timePrefix.Length == 0) return -1;
            double beat = frac * _totalTime;
            int lo = 0, hi = _timePrefix.Length - 1;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (_timePrefix[mid] < beat) lo = mid + 1; else hi = mid;
            }
            if (lo > 0 && beat - _timePrefix[lo - 1] < _timePrefix[lo] - beat) lo--;
            return lo;
        }

        // - / = zoom like the strip's buttons while it is up; not while typing or under a modifier.
        private static void TickZoomKeys()
        {
            if (UI.FieldNav.Typing) return;
            if (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)
                || Input.GetKey(KeyCode.LeftCommand) || Input.GetKey(KeyCode.RightCommand)
                || Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt)) return;
            if (Input.GetKeyDown(KeyCode.Minus) || Input.GetKeyDown(KeyCode.KeypadMinus)) Zoom(1f / 1.5f);
            if (Input.GetKeyDown(KeyCode.Equals) || Input.GetKeyDown(KeyCode.KeypadPlus)) Zoom(1.5f);
        }

        // anchor: where in the view (0 left .. 1 right) stays put — the pointer for wheel zoom.
        private static void Zoom(float factor, float anchor = 0.5f)
        {
            _userZoomed = true;
            float old = _zoom;
            // Zoom 1 = whole level; the far end always allows down to a 4-beat window.
            float max = Mathf.Max(1f, (float)(_totalTime / (MinViewBeats * _secPerBeat)));
            _zoom = Mathf.Clamp(_zoom * factor, 1f, max);
            if (Mathf.Approximately(old, _zoom)) return;
            float at = _viewStart + anchor / old;
            _viewStart = Mathf.Clamp(at - anchor / _zoom, 0f, 1f - 1f / _zoom);
            _viewDirty = true;
        }

        // Cam mode: a keyframe owns its whole [start, start+duration] bar, not just the
        // head — overlapping bars resolve to the latest-starting one (drawn on top).
        private static LevelEvent CamSpanHit(List<KeyValuePair<float, LevelEvent>> lane, float frac, float tol)
        {
            LevelEvent best = null;
            float bestStart = float.NegativeInfinity;
            for (int i = 0; i < lane.Count; i++)
            {
                float s = lane[i].Key;
                if (s - tol > frac) break; // sorted by start
                float e = CamDurationFracEnd(lane[i].Value, s);
                if (frac <= e + tol && s >= bestStart) { best = lane[i].Value; bestStart = s; }
            }
            return best;
        }

        private static LevelEvent NearestInLane(List<KeyValuePair<float, LevelEvent>> lane, float frac, float tol)
        {
            if (lane == null || lane.Count == 0) return null;
            int lo = 0, hi = lane.Count - 1;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (lane[mid].Key < frac) lo = mid + 1; else hi = mid;
            }
            LevelEvent best = null;
            float bestD = tol;
            for (int i = Mathf.Max(0, lo - 1); i <= Mathf.Min(lane.Count - 1, lo + 1); i++)
            {
                float d = Mathf.Abs(lane[i].Key - frac);
                if (d <= bestD) { bestD = d; best = lane[i].Value; }
            }
            return best;
        }

        // Lanes, labels, beat table and texture allocation — everything that only changes
        // when the level's structure does. Marker pixels render separately (RenderMarkers)
        // so zoom/pan don't pay for this.

        /* Pure geometry: strip height, marker area, lane-label column, audio track. Split out of
           the structure rebuild because a HEIGHT DRAG only needs this — the rebuild behind it
           recomputes floor entry times, the tempo map, time-signature detection and every lane's
           sort, none of which depends on lane height. Running the whole thing per drag frame cost
           10-30ms on a big level, so it was throttled to every sixth frame, which is what made
           dragging look like it ran at ten frames a second. Now the geometry moves every frame
           and only the rebuild waits. */
        private static float _lastTransH, _lastInspH;

        // The strip never takes more than this share of the screen, so the level above it stays in view.
        private const float MaxStripShare = 0.6f;

        // The most the lanes may add up to (canvas units), given the strip's fixed parts.
        private static float LaneRoom()
        {
            float canvasH = _canvasRect != null ? _canvasRect.rect.height : 1080f;
            float subH = SubTotalH();
            return canvasH * MaxStripShare - StripPad - StripPadBottom - subH - _lastTransH - _lastInspH;
        }

        private static void ApplyStripGeometry(int laneCount, float transH, float inspH)
        {
            _lastTransH = transH; _lastInspH = inspH;
            // Past the cap (a smaller window, a mode with more lanes, a height kept from before): shrink every lane to fit.
            float over = LanesTotalH() - LaneRoom();
            if (over > 0.5f) _laneHExtra = Mathf.Max(KeyframeMode ? -18f : -6f, _laneHExtra - over / Mathf.Max(1, laneCount));
            float subH = SubTotalH();
            _stripRect.sizeDelta = new Vector2(0f,
                Mathf.Max(66f, StripPad + StripPadBottom + LanesTotalH() + subH + transH) + inspH);
            if (_markerArea != null)
            {
                _markerArea.offsetMax = new Vector2(-StripPad, -StripPad - inspH - transH);
                _markerArea.offsetMin = new Vector2(HeaderW + 6f, StripPadBottom);
            }
            if (_laneLabelHost != null)
            {
                _laneLabelHost.offsetMax = new Vector2(HeaderW - 1f, -StripPad - inspH - transH);
                _laneLabelHost.offsetMin = new Vector2(4f, StripPadBottom);
            }
            // Names | lanes: one screen pixel over the lanes' full height.
            if (_colDiv == null && _stripRect != null)
            {
                var cdGo = new GameObject("ColDiv", typeof(RectTransform));
                cdGo.transform.SetParent(_stripRect, false);
                var cdr = (RectTransform)cdGo.transform;
                cdr.anchorMin = new Vector2(0f, 0f); cdr.anchorMax = new Vector2(0f, 1f);
                cdr.pivot = new Vector2(0.5f, 0.5f);
                _colDiv = cdGo.AddComponent<Image>();
                _colDiv.color = UI.Theme.PanelBorder;
                _colDiv.raycastTarget = false;
            }
            if (_colDiv != null)
            {
                float hp = 0.5f / Mathf.Max(0.01f, _canvas != null ? _canvas.scaleFactor : 1f);
                var cdr = _colDiv.rectTransform;
                cdr.offsetMin = new Vector2(HeaderW - hp, StripPadBottom);
                cdr.offsetMax = new Vector2(HeaderW + hp, -StripPad - inspH - transH);
            }
            LayoutLanes(-StripPad - inspH - transH);

            /* A fresh Texture2D holds UNINITIALISED memory, and it was handed to the RawImage
               before anything rendered into it — which is the white flash while dragging the
               strip taller. Clear it on creation, and force the re-render this same frame.

               Reallocating is also skipped while the height is actually being dragged: the height
               changes every frame of a drag, so this was allocating a full-width texture per
               frame. The old one is simply stretched until the drag ends, which is invisible next
               to the cost of not doing it. */
        }

        // Narrows the freshly built lanes to the solo one; a solo whose lane is gone is dropped.
        private static void ApplySolo()
        {
            _strHueOff = 0;
            string solo;
            if (CamMode || !_solo.TryGetValue(TlMode, out solo)) return;
            if (TlMode >= 2)
            {
                int si = _strLanes.IndexOf(solo);
                if (si < 0) { _solo.Remove(TlMode); return; }
                _strLanes.Clear(); _strLanes.Add(solo);
                _lanes.Clear(); _lanes.Add((LevelEventCategory)(-100));
                _strHueOff = si;
                return;
            }
            int c;
            if (!int.TryParse(solo, out c) || !_lanes.Contains((LevelEventCategory)c)) { _solo.Remove(TlMode); return; }
            _lanes.Clear(); _lanes.Add((LevelEventCategory)c);
        }

        private static void ToggleSolo(int i)
        {
            if (CamMode || i < 0 || i >= _lanes.Count) return;
            if (_solo.ContainsKey(TlMode)) _solo.Remove(TlMode);
            else if (TlMode < 2) _solo[TlMode] = ((int)_lanes[i]).ToString();
            else if (i < _strLanes.Count) _solo[TlMode] = _strLanes[i];
            else return;
            // The strip keeps its height; the lanes left refit to it.
            if (_stripRect != null)
            {
                if (_userStripH <= 0f) _userStripH = _stripRect.sizeDelta.y;
                _keepStripH = true;
            }
            _tlSig = 0; _scanCooldown = 0; _viewDirty = true;
        }

        // Label rows and dividers follow the lane heights on every geometry pass, so a drag moves
        // them live rather than on the next structure rebuild. top: the lanes' top, strip-local.
        private static void LayoutLanes(float top)
        {
            int n = _lanes.Count;
            for (int i = 0; i < _laneRows.Count && i < n; i++)
            {
                var r = _laneRows[i];
                if (r == null) continue;
                float h = LaneHOf(i), y = -LaneTop(i);
                if (!Mathf.Approximately(r.sizeDelta.y, h)) r.sizeDelta = new Vector2(0f, h);
                if (!Mathf.Approximately(r.anchoredPosition.y, y)) r.anchoredPosition = new Vector2(0f, y);
            }
            while (_laneDivs.Count < n) _laneDivs.Add(MakeLaneDivider());
            // One screen pixel, not one canvas unit (that is 1.5-2 px at a large overlay scale).
            float half = 0.5f / Mathf.Max(0.01f, _canvas != null ? _canvas.scaleFactor : 1f);
            for (int i = 0; i < _laneDivs.Count; i++)
            {
                var d = _laneDivs[i];
                bool on = i < n;
                if (d.gameObject.activeSelf != on) { d.gameObject.SetActive(on); d.Line.gameObject.SetActive(on); }
                if (!on) continue;
                d.Key = LaneKey(i);
                float y = top - LaneTop(i) - LaneHOf(i) - (CamMode ? 0f : SubH(i));   // under an open lane's tracks
                var r = (RectTransform)d.transform;
                if (!Mathf.Approximately(r.anchoredPosition.y, y)) r.anchoredPosition = new Vector2(4f, y);
                if (!Mathf.Approximately(r.sizeDelta.x, HeaderW - 5f)) r.sizeDelta = new Vector2(HeaderW - 5f, 9f);
                var lr = d.Line.rectTransform;
                if (!Mathf.Approximately(lr.offsetMax.y, y + half))
                {
                    lr.offsetMin = new Vector2(4f, y - half);
                    lr.offsetMax = new Vector2(-StripPad, y + half);
                }
            }
        }

        private static LaneGrip MakeLaneDivider()
        {
            var lineGo = new GameObject("LaneLine", typeof(RectTransform));
            lineGo.transform.SetParent(_stripRect, false);
            var lr = (RectTransform)lineGo.transform;
            lr.anchorMin = new Vector2(0f, 1f); lr.anchorMax = new Vector2(1f, 1f);
            lr.pivot = new Vector2(0.5f, 0.5f);
            var line = lineGo.AddComponent<Image>();
            line.color = UI.Theme.PanelBorder;
            line.raycastTarget = false;

            var go = new GameObject("LaneGrip", typeof(RectTransform));
            go.transform.SetParent(_stripRect, false);
            var r = (RectTransform)go.transform;
            r.anchorMin = r.anchorMax = new Vector2(0f, 1f);
            r.pivot = new Vector2(0f, 0.5f);
            r.sizeDelta = new Vector2(HeaderW - 10f, 9f);   // taller than the line: easy to catch
            var img = go.AddComponent<Image>();
            img.color = Color.clear;
            img.raycastTarget = true;
            var g = go.AddComponent<LaneGrip>();
            g.Line = line;
            return g;
        }

        // Re-runs the geometry with the counts the last rebuild established.
        private static void RefreshGeometryNow()
        {
            if (_stripRect == null) return;
            try { ApplyStripGeometry(Mathf.Max(1, _lanes.Count), _lastTransH, _lastInspH); } catch { }
        }

        private static int _dataSig;

        private static void RebuildStructure(List<LevelEvent> events, List<scrFloor> floors, bool timing = true)
        {
            if (timing) RebuildTiming(floors);
            RebuildLanes(events, floors);
        }

        private static void RebuildTiming(List<scrFloor> floors)
        {
            // The axis is real song time, straight from the game: CalculateFloorEntryTimes
            // fills scrFloor.entryTime with the full semantics — speed/magicshapes, pauses
            // (including their angle corrections), holds, freeroam. The game only runs it
            // at play start, so refresh it ourselves; it's a cheap single pass over the
            // floors and idempotent. Hand-rolling this from angleLength drifted (pause
            // angle corrections, notably).
            try { if (ADOBase.lm != null) ADOBase.lm.CalculateFloorEntryTimes(); } catch { }
            int len = floors.Count;
            _timePrefix = new double[len];
            _beatPrefix = new double[len];
            _bpmPrefix = new double[len];
            _tileBpmPrefix = new double[len];
            try
            {
                var ldb = scnGame.instance != null ? scnGame.instance.levelData : null;
                _levelBpm = ldb != null && ldb.bpm > 1f ? ldb.bpm : 100.0;
            }
            catch { _levelBpm = 100.0; }
            for (int i = 0; i < len; i++)
            {
                var fl = floors[i];
                _timePrefix[i] = fl != null ? fl.entryTime : (i > 0 ? _timePrefix[i - 1] : 0.0);
                _beatPrefix[i] = fl != null ? fl.entryBeat : (i > 0 ? _beatPrefix[i - 1] : 0.0);
                /* Tile-BPM = speed × base bpm = the game's PULSE, angle-INDEPENDENT: a
                   pseudo (30°) and its completion (150°) both read the same pulse, since
                   angle-beats already split the 180° beat between them. This is the base-
                   detection signal — pseudos, subdivisions and dotted notes never move it.
                   Effective (perceived) BPM = tileBpm ÷ (angle/180) = tileBpm × π/angleLength
                   (270°@1000 → 666.7, 90° → 2000) — a per-tile tap rate, shown as `eff`
                   only; it's wrong as a base because a pseudo's completion tile inflates it. */
                double al = fl != null ? fl.angleLength : System.Math.PI;
                double tileBpm = fl != null ? fl.speed * _levelBpm : _levelBpm;
                _tileBpmPrefix[i] = tileBpm > 1.0 ? tileBpm : (i > 0 ? _tileBpmPrefix[i - 1] : _levelBpm);
                _bpmPrefix[i] = al > 0.05
                    ? tileBpm * System.Math.PI / al
                    : (i > 0 ? _bpmPrefix[i - 1] : tileBpm);
            }
            /* The game's entryBeat loop stops one floor short: the LAST tile keeps a stale
               0 (and tile 0 is set to -1), which broke the beat↔time binary searches —
               every beat extrapolated off the chart's end and the grid vanished. Repair
               the tail with the game's own accumulation (prev tile's angle-beats +
               extraBeats) and enforce monotonicity for safety. */
            if (len >= 2 && _beatPrefix[len - 1] <= _beatPrefix[len - 2])
            {
                double db = 0.0;
                try
                {
                    var prev = floors[len - 2];
                    if (prev != null) db = prev.angleLength / System.Math.PI + prev.extraBeats;
                }
                catch { }
                if (db <= 1e-6)
                {
                    double dtl = _timePrefix[len - 1] - _timePrefix[len - 2];
                    db = _secPerBeat > 1e-9 ? dtl / _secPerBeat : 1.0;
                }
                _beatPrefix[len - 1] = _beatPrefix[len - 2] + db;
            }
            for (int i = 1; i < len; i++)
                if (_beatPrefix[i] < _beatPrefix[i - 1]) _beatPrefix[i] = _beatPrefix[i - 1];

            // Pad past the last tile's start so end-of-chart markers aren't glued to the edge.
            double lastT = _timePrefix[len - 1];
            _totalTime = lastT > 0.0 ? lastT * 1.02 + 0.05 : 1.0;
            // Tile 0 is the start pad with no input — the musical grid begins at tile 1.
            _timeOffset = len > 1 ? _timePrefix[1] : 0.0;
            try
            {
                var ld = scnGame.instance != null ? scnGame.instance.levelData : null;
                if (ld != null && ld.bpm > 1f) _secPerBeat = 60.0 / ld.bpm;
            }
            catch { }

            // Converts _beatPrefix from raw angle-beats to MUSICAL beats — offsets after.
            RebuildTempoMap(len);
            _beatOffset = len > 1 ? _beatPrefix[1] : 0.0;
            _lastBeat = _beatPrefix[len - 1];
            DetectTimeSignature(len);

            // Default view spans 64 beats (zoom 1 = whole level); a manual zoom sticks
            // until the strip is next hidden.
            if (!_userZoomed)
                _zoom = Mathf.Max(1f, (float)(_totalTime / (DefaultViewBeats * _secPerBeat)));
            _viewStart = Mathf.Clamp(_viewStart, 0f, 1f - 1f / _zoom);
        }

        private static void RebuildLanes(List<LevelEvent> events, List<scrFloor> floors)
        {
            int len = floors.Count;
            _lanes.Clear();
            if (CamMode)
            {
                // Property layers are ALWAYS present — this is an editing surface, and an
                // empty lane is where a new keyframe of that property would go.
                _lanes.Add((LevelEventCategory)CamLanePos);
                _lanes.Add((LevelEventCategory)CamLaneRot);
                _lanes.Add((LevelEventCategory)CamLaneZoom);
            }
            else if (TlMode >= 2)
            {
                BuildStringLanes(events);
                for (int i = 0; i < _strLanes.Count; i++)
                    _lanes.Add((LevelEventCategory)(-100 - i)); // sentinels; labels from _strLanes
            }
            else
            {
                bool other = false;
                var present = new HashSet<LevelEventCategory>();
                for (int i = 0; i < events.Count; i++)
                {
                    var ev = events[i];
                    if (ev == null || ev.eventType == LevelEventType.Twirl || EventFolders.IsMarker(ev)) continue;
                    var c = PrimaryCategory(ev);
                    if ((int)c < 0) other = true; else present.Add(c);
                }
                for (int i = 0; i < LaneOrder.Length; i++)
                    if (present.Contains(LaneOrder[i])) _lanes.Add(LaneOrder[i]);
                if (other) _lanes.Add((LevelEventCategory)(-1));
            }
            ApplySolo();
            SyncViewHeights();
            int laneCount = Mathf.Max(1, _lanes.Count);

            // Min height: the 2-line transport cluster clips on 1-lane charts otherwise.
            float inspH = CamMode && _camSel != null ? CamInspH : 0f;
            if (!CamMode) _expandedLane = -1;
            BuildTracks(events, len, (_canvasRect != null ? _canvasRect.rect.height : 1080f) * MaxStripShare
                - StripPad - StripPadBottom - GroupBandH() - inspH - _lanes.Count * LaneH);
            /* After a mode switch the shared lane height is refit so the strip keeps the height
               the user set. It used to carry over as-is, so DECO's many tag lanes at EVENTS'
               lane height shot the strip up to the top of the screen. */
            if (_keepStripH)
            {
                _keepStripH = false;
                /* The shared lane height at which lanes, sub-rows and open tracks add up to the kept
                   strip height. Searched, not solved: an open lane's tracks stop shrinking at their
                   own minimum, so the total is not linear in it. */
                float lanesH = _userStripH - inspH - StripPad - StripPadBottom - GroupBandH();
                float lo = KeyframeMode ? -18f : -6f, hi = 400f;
                for (int it = 0; it < 20; it++)
                {
                    _laneHExtra = (lo + hi) * 0.5f;
                    if (LanesTotalH() + SubTotalH() > lanesH) hi = _laneHExtra; else lo = _laneHExtra;
                }
                _laneHExtra = lo;
            }
            // The band over the lanes: the event groups' bars.
            ApplyStripGeometry(laneCount, GroupBandH(), inspH);

            int texH = TexLanesTotal() + (int)SubTotalH();
            if ((_markerTex == null || _markerTex.height != texH)
                && !(HeightDragging && _markerTex != null))
            {
                if (_markerTex != null) Object.Destroy(_markerTex);
                _markerTex = new Texture2D(TexW, texH, TextureFormat.RGBA32, false);
                _markerTex.filterMode = FilterMode.Point;
                // The paint buffer doubles as the clear: RenderMarkers reuses it at this size.
                int need = TexW * texH;
                if (_px == null || _px.Length != need) _px = new Color32[need];
                else System.Array.Clear(_px, 0, need);
                _markerTex.SetPixels32(_px);
                _markerTex.Apply(false);
                _markerImage.texture = _markerTex;
                _texStart = -999f;      // forces the out-of-range re-render below, this frame
            }

            var laneIndex = new Dictionary<LevelEventCategory, int>();
            for (int i = 0; i < _lanes.Count; i++) laneIndex[_lanes[i]] = i;
            _laneEvents = new List<KeyValuePair<float, LevelEvent>>[laneCount];
            for (int i = 0; i < laneCount; i++) _laneEvents[i] = new List<KeyValuePair<float, LevelEvent>>();
            for (int i = 0; i < events.Count; i++)
            {
                var e = events[i];
                if (e == null || e.floor < 0 || e.floor >= len) continue;
                if (CamMode)
                {
                    // One event can animate several properties → it appears in each layer.
                    if (e.eventType != LevelEventType.MoveCamera) continue;
                    float frac = FracOfFloor(e.floor);
                    if (CamTouchesPosition(e)) _laneEvents[0].Add(new KeyValuePair<float, LevelEvent>(frac, e));
                    if (CamTouchesNumber(e, "rotation")) _laneEvents[1].Add(new KeyValuePair<float, LevelEvent>(frac, e));
                    if (CamTouchesNumber(e, "zoom")) _laneEvents[2].Add(new KeyValuePair<float, LevelEvent>(frac, e));
                    continue;
                }
                if (TlMode >= 2)
                {
                    // multi-tag events appear in every matching lane
                    if (!IsStrModeEvent(e)) continue;
                    float sfrac = FracOfFloor(e.floor);
                    foreach (var key in KeysOf(e))
                    {
                        int idx = _strLanes.IndexOf(key);
                        if (idx >= 0 && idx < laneCount)
                            _laneEvents[idx].Add(new KeyValuePair<float, LevelEvent>(sfrac, e));
                    }
                    continue;
                }
                // Twirls are on half the tiles of any decent chart — pure noise here.
                if (e.eventType == LevelEventType.Twirl || EventFolders.IsMarker(e)) continue;
                int lane;
                if (!laneIndex.TryGetValue(PrimaryCategory(e), out lane)) continue;
                _laneEvents[lane].Add(new KeyValuePair<float, LevelEvent>(FracOfFloor(e.floor), e));
            }
            for (int i = 0; i < laneCount; i++)
                _laneEvents[i].Sort((a, b) => a.Key.CompareTo(b.Key));

            for (int i = _laneLabelHost.childCount - 1; i >= 0; i--)
                Object.Destroy(_laneLabelHost.GetChild(i).gameObject);
            _laneRows.Clear();
            _laneNames.Clear();
            for (int i = 0; i < _lanes.Count; i++)
            {
                var go = new GameObject("Lane", typeof(RectTransform));
                go.transform.SetParent(_laneLabelHost, false);
                var r = (RectTransform)go.transform;
                r.anchorMin = new Vector2(0f, 1f); r.anchorMax = new Vector2(1f, 1f);
                r.pivot = new Vector2(0.5f, 1f);
                r.sizeDelta = new Vector2(0f, LaneHOf(i));
                r.anchoredPosition = new Vector2(0f, -LaneTop(i));
                _laneRows.Add(r);
                var textGo = go;
                if (!CamMode)
                {
                    // The name is the solo toggle: a face behind it lights on hover, and the
                    // soloed name (the strip's only lane then) keeps it with an accent bar.
                    bool lit = Soloed;
                    var face = go.AddComponent<RoundedRectGraphic>();
                    face.Radius = UI.Theme.Corner;
                    face.color = lit ? UI.Theme.ButtonBg : Color.clear;
                    face.raycastTarget = true;
                    // This column has its own canvas above the strip's: leave the bands along the
                    // lane boundaries to the divider grips underneath (LaneGrip, 9 tall).
                    face.raycastPadding = new Vector4(0f, 4.5f, 0f, 4.5f);
                    var hh = go.AddComponent<UI.HoverHandler>();
                    hh.OnEnter = () => { if (face != null) face.color = lit ? UI.Theme.ButtonBg : UI.Theme.RowBg; };
                    hh.OnExit = () => { if (face != null) face.color = lit ? UI.Theme.ButtonBg : Color.clear; };
                    int soloIdx = i;
                    UI.ClickHandler.Attach(go, () => ToggleSolo(soloIdx));
                    UI.HoverTip.Attach(go, lit ? Loc.T("Show all lanes") : Loc.T("Show only this lane"));
                    if (lit)
                    {
                        var barGo = new GameObject("SoloBar", typeof(RectTransform));
                        barGo.transform.SetParent(go.transform, false);
                        var br = (RectTransform)barGo.transform;
                        br.anchorMin = new Vector2(0f, 0f); br.anchorMax = new Vector2(0f, 1f);
                        br.pivot = new Vector2(0f, 0.5f);
                        br.offsetMin = new Vector2(0f, 3f); br.offsetMax = new Vector2(2f, -3f);
                        var bar = barGo.AddComponent<Image>();
                        bar.color = UI.Theme.Accent;
                        bar.raycastTarget = false;
                    }
                    textGo = new GameObject("Name", typeof(RectTransform));
                    textGo.transform.SetParent(go.transform, false);
                    var nr = (RectTransform)textGo.transform;
                    nr.anchorMin = Vector2.zero; nr.anchorMax = Vector2.one;
                    nr.offsetMin = new Vector2(LabelPad, 0f); nr.offsetMax = new Vector2(-LabelPad, 0f);
                }
                var t = textGo.AddComponent<TextMeshProUGUI>();
                _laneNames.Add(t);
                t.font = UI.Theme.TmpFont;
                t.fontSize = CamMode ? 16 : 13;
                if (CamMode)
                {
                    // AE-style: clicking the property label expands its keyframe sub-row —
                    // the only place timeline keyframes can be retimed.
                    int laneIdx = i;
                    t.raycastTarget = true;
                    t.raycastPadding = new Vector4(0f, 4.5f, 0f, 4.5f);   // see the solo face below
                    UI.ClickHandler.Attach(go, () =>
                    {
                        _expandedLane = _expandedLane == laneIdx ? -1 : laneIdx;
                        _tlSig = 0; _scanCooldown = 0; _viewDirty = true;
                    });
                }
                t.color = CategoryColor(_lanes[i]);
                t.alignment = TextAlignmentOptions.Right;
                t.enableWordWrapping = false;
                t.overflowMode = TextOverflowModes.Overflow;
                if (!CamMode) t.raycastTarget = false;
                if (TlMode >= 2 && i < _strLanes.Count)
                {
                    var tag = _strLanes[i];
                    t.text = tag.Length > 14 ? tag.Substring(0, 13) + "…" : tag;
                    t.color = StrLaneColor(i);
                    t.fontSize = 13;
                }
                else t.text = CategoryLabel(_lanes[i]);
                if (TlMode == 0) BuildLaneTracksUi(go, i);
                if (CamMode)
                {
                    // Left-aligned label with the chevron RIGHT AFTER the text — the
                    // right-aligned layout wasted the whole column as a gap.
                    t.alignment = TextAlignmentOptions.Left;
                    t.margin = new Vector4(LabelPad, 0f, LabelPad, 0f);
                    float tw = LabelPad + t.GetPreferredValues(t.text).x;
                    var chevGo = new GameObject("Chev", typeof(RectTransform));
                    chevGo.transform.SetParent(go.transform, false);
                    var cr = (RectTransform)chevGo.transform;
                    cr.anchorMin = new Vector2(0f, 0.5f);
                    cr.anchorMax = new Vector2(0f, 0.5f);
                    cr.pivot = new Vector2(0.5f, 0.5f);
                    cr.anchoredPosition = new Vector2(tw + 12f, _expandedLane == i ? -2f : 0f);
                    cr.sizeDelta = new Vector2(16f, 16f);
                    cr.localEulerAngles = new Vector3(0f, 0f, _expandedLane == i ? -90f : 0f);
                    var ct = chevGo.AddComponent<TextMeshProUGUI>();
                    ct.font = UI.Theme.TmpFont;
                    ct.fontSize = 17;
                    ct.fontStyle = TMPro.FontStyles.Bold;
                    ct.color = t.color;
                    ct.alignment = TextAlignmentOptions.Center;
                    ct.raycastTarget = false;
                    ct.text = "›";
                }
            }
            FitLaneColumn();
            SyncEmptyHint();
        }

        // A mode with nothing to show left the strip blank, which read as broken.
        private static void SyncEmptyHint()
        {
            bool empty = !CamMode && _lanes.Count == 0;
            if (empty && _emptyHint == null && _stripRect != null)
            {
                // Across the whole strip, not the event area: with no lanes the name column is
                // empty too, and the message sat right of centre, off the fold grip above it.
                var go = new GameObject("EmptyHint", typeof(RectTransform));
                go.transform.SetParent(_stripRect, false);
                var r = (RectTransform)go.transform;
                r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one;
                r.offsetMin = new Vector2(0f, StripPadBottom); r.offsetMax = new Vector2(0f, -StripPad);
                _emptyHint = UI.UIBuilder.Tmp(go, "", 12f, TextAnchor.MiddleCenter, UI.Theme.TextMuted);
                _emptyHint.raycastTarget = false;
            }
            if (_emptyHint == null) return;
            if (_emptyHint.gameObject.activeSelf != empty) _emptyHint.gameObject.SetActive(empty);
            if (_colDiv != null && _colDiv.gameObject.activeSelf == empty) _colDiv.gameObject.SetActive(!empty);
            if (!empty) return;
            string t = TlMode == 0 ? Loc.T("No events on this level yet")
                : TlMode == 2 ? Loc.T("No tagged decorations in view")
                : Loc.T("No filters in view");
            if (_emptyHint.text != t) _emptyHint.text = t;
        }

        /* The name column fits its widest name plus padding (8 a side, 4 to the panel edge, the
           divider), so "Convenience" and the Korean names stop clipping. TMP measures ~0 under an
           inactive canvas, so an implausible reading waits for a frame with the strip up. */
        private static void FitLaneColumn()
        {
            _laneFitPending = false;
            if (_laneNames.Count == 0 || _stripRect == null) return;
            if (!_stripRect.gameObject.activeInHierarchy) { _laneFitPending = true; return; }
            float w = 0f;
            for (int i = 0; i < _laneNames.Count; i++)
            {
                var t = _laneNames[i];
                if (t == null || string.IsNullOrEmpty(t.text)) continue;
                t.ForceMeshUpdate();
                float pw = t.GetPreferredValues(t.text).x;
                if (pw < t.text.Length * t.fontSize * 0.25f) { _laneFitPending = true; return; }
                w = Mathf.Max(w, pw + (CamMode ? 20f : TlMode == 0 && !Soloed ? TwistyW : 0f));   // CAM, EVENTS: the expand chevron
            }
            float want = Mathf.Clamp(Mathf.Ceil(w) + LabelPad * 2f + 5f, 72f, 240f);
            if (Mathf.Abs(want - _headerW) < 0.5f) return;
            _headerW = want;
            RefreshGeometryNow();
            _viewDirty = true;
        }

        /* "Touches" = the event actually animates that property. ADOFAI's null-means-keep
           semantics parse omitted tween fields to NaN, so a real number = a keyframe. */
        // Public on 2.9, protected on 3.x: a NonPublic-only lookup found nothing on 2.9 and every
        // settings/inspector row bailed. GameCompat reads it either way.
        internal static Dictionary<string, object> EventData(LevelEvent e) => e.Data();

        // The editor's per-property on/off toggles live in LevelEvent.disabled (public).
        internal static bool CamDisabled(LevelEvent e, string key)
        {
            try { return e.disabled != null && e.disabled.TryGetValue(key, out bool d) && d; }
            catch { return false; }
        }

        internal static bool CamTouchesNumber(LevelEvent e, string key)
        {
            try
            {
                if (CamDisabled(e, key)) return false;
                var d = EventData(e);
                if (d == null || !d.TryGetValue(key, out var v) || v == null) return false;
                float f = System.Convert.ToSingle(v);
                return !float.IsNaN(f) && !float.IsInfinity(f);
            }
            catch { return false; }
        }

        internal static bool CamTouchesPosition(LevelEvent e)
        {
            try
            {
                if (CamDisabled(e, "position")) return false;
                var d = EventData(e);
                if (d == null || !d.TryGetValue("position", out var v) || !(v is Vector2 p)) return false;
                return !float.IsNaN(p.x) || !float.IsNaN(p.y);
            }
            catch { return false; }
        }

        // Keyframe end = start + duration beats at the tile's pulse (duration is in beats).
        private static float CamDurationFracEnd(LevelEvent e, float startFrac)
        {
            try
            {
                var d = EventData(e);
                if (d == null || !d.TryGetValue("duration", out var v) || v == null) return startFrac;
                float beats = System.Convert.ToSingle(v);
                if (float.IsNaN(beats) || beats <= 0f) return startFrac;
                int fl = Mathf.Clamp(e.floor, 0, _tileBpmPrefix.Length - 1);
                double bpm = _tileBpmPrefix[fl] > 1.0 ? _tileBpmPrefix[fl] : _levelBpm;
                double endT = _timePrefix[fl] + beats * (60.0 / bpm);
                return _totalTime > 0.001 ? (float)(endT / _totalTime) : startFrac;
            }
            catch { return startFrac; }
        }

        // Paint the events inside the current view window (3×9 blocks, category-colored,
        // dim when off). Called on structure change, zoom, pan and selection auto-scroll.
        private static void RenderMarkers()
        {
            if (_markerTex == null || _laneEvents == null) return;
            _tipEvent = null; // markers repaint on edits/pans → force the hover tooltip to refresh
            int laneCount = _laneEvents.Length;
            int subH = CamMode && _expandedLane >= 0 ? (int)SubRowH : 0;
            int texH = TexLanesTotal() + (int)SubTotalH();
            /* ~1 MB per repaint at the default lane height (4.3 MB with the height grip
               maxed), and this runs every frame while wheel-panning or drag-scrubbing —
               Boehm puts anything over 8 KB in the large-object area, so allocating fresh
               was the mod's single biggest GC-stutter source. Reuse the buffer; SetPixels32
               demands an exact length match, so only reallocate when the size truly changes.
               Clear is required: the painter writes marks only and relies on a zero (fully
               transparent) background. */
            int need = TexW * texH;
            if (_px == null || _px.Length != need) _px = new Color32[need];
            else System.Array.Clear(_px, 0, need);
            var px = _px;
            // Everything below maps through the PADDED render window; the visible view is a
            // sub-window scrolled via uvRect (see the per-frame block that calls this).
            float vs = _texStart;
            float invSpan = 1f / Mathf.Max(1e-6f, _texSpan);
            float viewEnd = _texStart + _texSpan;

            /* Measure grid: 4/4 measures in BEAT domain, mapped to time through the game's
               own (entryBeat → entryTime) pairs — BPM shifts change the spacing by
               themselves. Each tempo segment re-anchors the lattice (detected base-BPM
               changes, onbeat-shifting pauses, odd intros); the segment boundary itself is
               marked amber. Spacing doubles per segment when a zoomed-out view would smear
               into solid grey. The level format has no time-signature data — measures
               default to 4 beats. */
            var faint = new Color32(255, 255, 255, 22);
            var strong = new Color32(255, 255, 255, 44);
            var boundary = new Color32(255, 190, 80, 70);
            double viewStartT = vs * _totalTime;
            double viewEndT = viewEnd * _totalTime;
            double viewSpan = _totalTime * _texSpan;
            double viewStartBeat = BeatAtTime(viewStartT);
            // One line per measure, phased to the detected downbeat so the drop lands on a
            // strong line even if the intro doesn't fill whole measures.
            int measure = System.Math.Max(1, _timeSigNum);
            double gridOrigin = _beatOffset + _timeSigPhase;
            for (int s = 0; s < _tempo.Count; s++)
            {
                var seg = _tempo[s];
                double segEnd = s + 1 < _tempo.Count ? _tempo[s + 1].StartBeat : _lastBeat + 64.0;
                double spb = seg.Spb > 1e-6 ? seg.Spb : _secPerBeat;
                double beatsPerLine = measure;
                while (viewSpan / (beatsPerLine * spb) > TexW / 26.0) beatsPerLine *= 2.0;
                double from = System.Math.Max(seg.StartBeat, viewStartBeat - beatsPerLine);
                long n = (long)System.Math.Ceiling((from - gridOrigin) / beatsPerLine - 1e-9);
                for (int guard = 0; guard < 2048; guard++, n++)
                {
                    double b = gridOrigin + n * beatsPerLine;
                    if (b >= segEnd) break;
                    double t = TimeAtBeat(b);
                    if (t > viewEndT) break;
                    double frac = t / _totalTime;
                    if (frac < vs) continue;
                    int gx = Mathf.Clamp((int)((frac - vs) * invSpan * (TexW - 1)), 0, TexW - 1);
                    var gcol = (n & 3) == 0 ? strong : faint; // every 4th measure = phrase
                    for (int y = 0; y < texH; y++) px[y * TexW + gx] = gcol;
                }
                if (s == 0) continue;
                // Detected re-anchor point: amber tick so shifted sections are visible.
                double bt = TimeAtBeat(seg.StartBeat);
                if (bt >= viewStartT && bt <= viewEndT)
                {
                    double bfrac = bt / _totalTime;
                    int bx = Mathf.Clamp((int)((bfrac - vs) * invSpan * (TexW - 1)), 0, TexW - 1);
                    for (int y = 0; y < texH; y++) px[y * TexW + bx] = boundary;
                }
            }

            for (int lane = 0; lane < laneCount; lane++)
            {
                var cat = lane < _lanes.Count ? _lanes[lane] : (LevelEventCategory)(-1);
                var c = TlMode >= 2 ? StrLaneColor(lane) : CategoryColor(cat);
                var list = _laneEvents[lane];
                if (TracksOf(lane) != null) continue;   // open: its events are on the tracks
                // texture row 0 = bottom; lanes at/above the expanded one sit above its sub-row
                int tlh = TexRowsOf(lane);
                int y0 = texH - TexLaneTop(lane) - tlh + 1;
                for (int i = 0; i < list.Count; i++)
                {
                    float frac = list[i].Key;
                    var e = list[i].Value;
                    float fracEnd = KeyframeMode ? CamDurationFracEnd(e, frac) : frac;
                    if (fracEnd < vs || frac > viewEnd) continue;
                    var col = e.active
                        ? new Color32((byte)(c.r * 255), (byte)(c.g * 255), (byte)(c.b * 255), 255)
                        : new Color32((byte)(c.r * 255), (byte)(c.g * 255), (byte)(c.b * 255), 90);
                    int x0 = Mathf.Clamp((int)((frac - vs) * invSpan * (TexW - 4)), 0, TexW - 4);
                    bool picked = EventSelect.Has(e);
                    if (picked) col = new Color32(255, 255, 255, 255);
                    if (!KeyframeMode)
                    {
                        for (int y = y0; y < y0 + tlh - 3; y++)
                        {
                            int row = y * TexW;
                            px[row + x0] = col;
                            px[row + x0 + 1] = col;
                            px[row + x0 + 2] = col;
                            px[row + x0 + 3] = col;
                        }
                        continue;
                    }
                    // Camera keyframes: duration-0 = thin SET tick; tweens = head + body
                    // bar to the end beat. A set tick followed by a tween at the same spot
                    // is the classic pair — they join visually into tick-then-bar.
                    bool selKf = ReferenceEquals(e, _camSel);
                    if (selKf) col = new Color32(255, 255, 255, 255);
                    int x1 = Mathf.Clamp((int)((fracEnd - vs) * invSpan * (TexW - 4)), x0, TexW - 4);
                    var body = new Color32(col.r, col.g, col.b, (byte)(e.active ? 120 : 45));
                    if (x1 <= x0 + 1)
                    {
                        for (int y = y0; y < y0 + tlh - 3; y++)
                        {
                            int row = y * TexW;
                            px[row + x0] = col;
                            px[row + x0 + 1] = col;
                        }
                        continue;
                    }
                    int midLo = y0 + 4, midHi = y0 + tlh - 7;
                    for (int y = y0; y < y0 + tlh - 3; y++)
                    {
                        int row = y * TexW;
                        px[row + x0] = col;                      // head
                        px[row + x0 + 1] = col;
                        px[row + x0 + 2] = col;
                        if (y >= midLo && y <= midHi)
                            for (int x = x0 + 3; x <= x1; x++) px[row + x] = body;
                        px[row + x1] = col;                      // end cap
                    }
                }
            }
            // Expanded property sub-row: one diamond per keyframe, pairs fanned apart so
            // duration-0 partners stay individually clickable. This row is where retiming
            // happens; the cache feeds its hit-testing.
            PaintTracks(px, texH, vs, invSpan, viewEnd);
            _subKf.Clear();
            if (subH > 0 && _expandedLane < laneCount)
            {
                // The sub-row hangs directly under its lane; rows count up from the bottom.
                int rowBase = texH - TexLaneTop(_expandedLane) - TexRowsOf(_expandedLane) - subH;
                int cy = rowBase + subH / 2;
                var list = _laneEvents[_expandedLane];
                var rowBg = new Color32(255, 255, 255, 12);
                for (int y = rowBase; y < rowBase + subH - 2; y++)
                    for (int x = 0; x < TexW; x++)
                        if (px[y * TexW + x].a == 0) px[y * TexW + x] = rowBg;
                int lastX = -1000; // NOT int.MinValue — cx - lastX must not overflow
                for (int i = 0; i < list.Count; i++)
                {
                    float frac = list[i].Key;
                    if (frac < vs || frac > viewEnd) continue;
                    int cx = Mathf.Clamp((int)((frac - vs) * invSpan * (TexW - 4)), 0, TexW - 4) + 2;
                    if (cx - lastX < 12) cx = lastX + 12; // fan out stacked pairs
                    if (cx > TexW - 6) continue;
                    lastX = cx;
                    var e = list[i].Value;
                    bool selK = ReferenceEquals(e, _camSel) || EventSelect.Has(e);
                    var kc = selK ? new Color32(255, 255, 255, 255)
                        : new Color32(200, 220, 255, e.active ? (byte)230 : (byte)90);
                    int rad = selK ? 7 : 5;
                    for (int dy = -rad; dy <= rad; dy++)
                    {
                        int w2 = rad - Mathf.Abs(dy);
                        int yy = Mathf.Clamp(cy + dy, 0, texH - 1);
                        for (int dx = -w2; dx <= w2; dx++)
                            px[yy * TexW + Mathf.Clamp(cx + dx, 0, TexW - 1)] = kc;
                    }
                    _subKf.Add(new KeyValuePair<int, LevelEvent>(cx, e));
                }
            }

            _markerTex.SetPixels32(px);
            _markerTex.Apply(false);
        }

        // Reused marker-texture scratch buffer (see RenderMarkers).
        private static Color32[] _px;

        // sub-row diamond cache: texture-x → event (for hit-testing)
        private static readonly List<KeyValuePair<int, LevelEvent>> _subKf = new List<KeyValuePair<int, LevelEvent>>();

        // ghost diamond riding the cursor while a keyframe is being dragged (visual only)
        private static GameObject _dragGhostGo;

        private static void SyncDragGhost(bool show, Vector2 mouse)
        {
            if (!show)
            {
                if (_dragGhostGo != null && _dragGhostGo.activeSelf) _dragGhostGo.SetActive(false);
                return;
            }
            if (_dragGhostGo == null)
            {
                _dragGhostGo = new GameObject("DragGhost", typeof(RectTransform));
                _dragGhostGo.transform.SetParent(_canvasGo.transform, false);
                var r = (RectTransform)_dragGhostGo.transform;
                r.anchorMin = r.anchorMax = new Vector2(0.5f, 0.5f);
                r.pivot = new Vector2(0.5f, 0.5f);
                r.sizeDelta = new Vector2(13f, 13f);
                r.localEulerAngles = new Vector3(0f, 0f, 45f); // square → diamond
                var img = _dragGhostGo.AddComponent<Image>();
                img.color = new Color(1f, 1f, 1f, 0.75f);
                img.raycastTarget = false;
            }
            if (!_dragGhostGo.activeSelf) _dragGhostGo.SetActive(true);
            Vector2 local;
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(_canvasRect, mouse, null, out local))
                ((RectTransform)_dragGhostGo.transform).anchoredPosition = local;
        }

        // ── tooltip ─────────────────────────────────────────────────────────

        /* GLOBAL analysis: the base pulse at each tile = the DURATION-WEIGHTED WINDOWED
           MODE of the angle-adjusted effective BPM (_bpmPrefix). Rationale — look at how
           the whole passage is composed, not one tile at a time: the beats are the notes
           whose perceived tempo recurs most (weighted by how long they sound), so the most
           massive histogram bin over a local window is the pulse. Subdivisions (higher
           eff, shorter → less weight), dotted offbeats and pseudos (rare) can't own the
           bin, so the base is naturally robust — no fragile per-tile re-anchoring. Then
           musical beats advance by dt × base/60 (keeps the grid on downbeats), and _tempo
           segments are cut where the base curve steps (amber ticks + edge extrapolation).
           A phase pass finds off-lattice runs (odd pauses / shifted intros). */
        private static void RebuildTempoMap(int len)
        {
            _tempo.Clear();
            double baseBpm = ClampBase(_levelBpm > 1.0 ? _levelBpm : 100.0);
            var seg0 = new TempoSeg { StartBeat = 0.0, Anchor = 0.0, Spb = 60.0 / baseBpm };
            _tempo.Add(seg0);
            _baseBpmPrefix = new double[len];
            if (len < 3 || _beatPrefix == null || _timePrefix == null || _bpmPrefix == null)
            {
                for (int i = 0; i < len; i++) _baseBpmPrefix[i] = baseBpm;
                return;
            }

            // Per-tile note duration (weight for the sustain vote).
            var dur = new double[len];
            for (int i = 0; i < len - 1; i++) dur[i] = System.Math.Max(1e-4, _timePrefix[i + 1] - _timePrefix[i]);
            dur[len - 1] = len >= 2 ? dur[len - 2] : 1.0;

            /* MODEL: default the whole chart to the HEADER tempo; only introduce a new base
               where the tile BPM holds a new consistent value for a sustained run. Per tile,
               `CandidateBase` returns a VOTE (its own tile BPM) only for genuine beat tiles
               (moderate ½×–2× ratio), and 0 = ABSTAIN for decoration (subdivisions, clean
               multiples, magicshape scalings). The base is the DURATION-WEIGHTED WINDOWED
               MODE of the votes — a new tempo has to persist to win, and where a stretch is
               all decoration (no votes) it falls back to the header (baseBpm). */
            var cand = new double[len];
            for (int i = 0; i < len; i++) cand[i] = CandidateBase(_tileBpmPrefix != null ? _tileBpmPrefix[i] : baseBpm);

            const int W = 16;                 // ± window in tiles for the sustain vote
            const double BinLo = 30.0, BinW = 2.0; const int Bins = 400; // 30..830 bpm
            var hist = new double[Bins];
            var touched = new List<int>();
            for (int i = 0; i < len; i++)
            {
                int lo = System.Math.Max(1, i - W), hi = System.Math.Min(len - 1, i + W);
                touched.Clear();
                for (int j = lo; j <= hi; j++)
                {
                    double e = cand[j];
                    if (e <= 1.0) continue;
                    int bi = (int)System.Math.Round((e - BinLo) / BinW);
                    if (bi < 0 || bi >= Bins) continue;
                    if (hist[bi] == 0.0) touched.Add(bi);
                    hist[bi] += dur[j];
                }
                int peak = -1; double peakW = -1.0;
                foreach (int bi in touched)
                {
                    double w = hist[bi] + (bi > 0 ? hist[bi - 1] : 0.0) + (bi < Bins - 1 ? hist[bi + 1] : 0.0);
                    if (w > peakW) { peakW = w; peak = bi; }
                }
                double num = 0.0, den = 0.0;
                for (int j = lo; j <= hi; j++)
                {
                    double e = cand[j];
                    if (e <= 1.0) continue;
                    int bi = (int)System.Math.Round((e - BinLo) / BinW);
                    if (System.Math.Abs(bi - peak) <= 1) { num += e * dur[j]; den += dur[j]; }
                }
                _baseBpmPrefix[i] = den > 0.0 ? num / den : baseBpm;
                foreach (int bi in touched) hist[bi] = 0.0;
            }

            // Musical beats from the per-tile base.
            var musical = new double[len];
            for (int i = 0; i < len - 1; i++)
            {
                double dt = _timePrefix[i + 1] - _timePrefix[i];
                musical[i + 1] = musical[i] + (dt > 0.0 ? dt * _baseBpmPrefix[i] / 60.0 : 0.0);
            }
            System.Array.Copy(musical, _beatPrefix, len);
            seg0.StartBeat = seg0.Anchor = len > 1 ? musical[1] : 0.0;
            seg0.Spb = 60.0 / _baseBpmPrefix[System.Math.Min(1, len - 1)];
            _tempo[0] = seg0;

            // Cut a segment where the base curve steps >5% (amber ticks / edge extrapolation).
            double curBase = _baseBpmPrefix[System.Math.Min(1, len - 1)];
            for (int i = 2; i < len && _tempo.Count <= MaxTempoSegs; i++)
            {
                if (System.Math.Abs(_baseBpmPrefix[i] - curBase) > 0.05 * curBase)
                {
                    curBase = _baseBpmPrefix[i];
                    _tempo.Add(new TempoSeg { StartBeat = musical[i], Anchor = musical[i], Spb = 60.0 / curBase });
                }
            }
            if (_tempo.Count > MaxTempoSegs)
            {
                _tempo.Clear();
                _tempo.Add(seg0);
                return;
            }

            // Phase pass: walk tiles against the active segment's anchor.
            var outSegs = new List<TempoSeg>();
            int segIdx = 0;
            var active = _tempo[0];
            outSegs.Add(active);
            int runTiles = 0;
            double runStartBeat = 0.0, runOffset = 0.0;
            for (int i = 1; i < len; i++)
            {
                double b = _beatPrefix[i];
                while (segIdx + 1 < _tempo.Count && b >= _tempo[segIdx + 1].StartBeat - 1e-9)
                {
                    segIdx++;
                    active = _tempo[segIdx];
                    outSegs.Add(active);
                    runTiles = 0;
                }
                double f = b - active.Anchor;
                double off = f - System.Math.Round(f); // signed distance to the lattice
                if (System.Math.Abs(off) <= PhaseTol) { runTiles = 0; continue; }
                if (runTiles > 0 && System.Math.Abs(off - runOffset) > PhaseTol) { runTiles = 0; }
                if (runTiles == 0) { runStartBeat = b; runOffset = off; }
                runTiles++;
                if (runTiles >= PhaseMinTiles && b - runStartBeat >= PhaseMinBeats)
                {
                    var shifted = new TempoSeg { StartBeat = runStartBeat, Anchor = runStartBeat, Spb = active.Spb };
                    outSegs.Add(shifted);
                    active = shifted;
                    runTiles = 0;
                    if (outSegs.Count > MaxTempoSegs) break;
                }
            }
            if (outSegs.Count > MaxTempoSegs) return; // keep the base-step segmentation
            outSegs.Sort((a, x) => a.StartBeat.CompareTo(x.StartBeat));
            _tempo.Clear();
            _tempo.AddRange(outSegs);
        }

        /* A tile's VOTE for the local base tempo, or 0 = ABSTAIN (decoration, no vote).
           Only tiles at a genuine moderate tempo (½×–2× the header, non-integer ratio) vote
           their own tile BPM — that's a real beat tile whether at the header or a shifted
           tempo like 150→225. Everything else abstains: a clean ×k / ÷k of the header is a
           subdivision or magicshape (900 = 6×150), and an EXTREME ratio is a magicshape
           scaling — these must NOT vote, or a magicshape's 900 folding to 150 fights the
           real 225 tiles and the base flips between the two. The vote loop takes the mode of
           the actual votes and falls back to the header where a stretch is all decoration. */
        private static double CandidateBase(double tileBpm)
        {
            double h = _levelBpm > 1.0 ? _levelBpm : 120.0;
            if (tileBpm <= 1.0) return 0.0;
            double r = tileBpm / h;
            double k = System.Math.Round(r);
            if (k >= 2.0 && System.Math.Abs(r - k) <= 0.08 * k) return 0.0;          // clean ×k → abstain
            double kd = System.Math.Round(1.0 / r);
            if (kd >= 2.0 && System.Math.Abs(1.0 / r - kd) <= 0.08 * kd) return 0.0; // clean /k → abstain
            if (r >= 0.5 && r <= 2.0) return tileBpm;                                // genuine tempo → vote
            return 0.0;                                                              // extreme → abstain
        }

        /* Fold a tile-level rate into the musical pulse range by OCTAVES. Charters subdivide
           a beat by powers of 2 (a 220 section on 90° tiles runs tile-BPM 880 = 4×), so the
           fold factor is 2^k: 880 → 440 → 220. (An integer-divisor clamp landed on ÷3 →
           293/256, the wrong factor.) The pulse sits ≤ ~300; visual-speed events fold down
           by the same octaves. Which octave is right is disambiguated by accent alignment
           (`OctaveByAccent`) — this just bounds the range. */
        private static double ClampBase(double b)
        {
            if (b <= 0.0) return _levelBpm;
            while (b > 300.0) b *= 0.5;
            while (b < 90.0) b *= 2.0;
            return b;
        }

        // Detected musical BASE bpm at a tile — tracks genuine song-tempo shifts, with ×2
        // density sections and magicshapes folded back to the base.
        private static double BpmAtTile(int seq)
        {
            if (_baseBpmPrefix == null || _baseBpmPrefix.Length == 0) return _levelBpm;
            if (seq < 0) seq = 0;
            if (seq >= _baseBpmPrefix.Length) seq = _baseBpmPrefix.Length - 1;
            return _baseBpmPrefix[seq];
        }

        // The game's raw effective bpm at a tile (speed × base) — for comparing against the
        // detected base while tuning the detection.
        private static double EffBpmAtTile(int seq)
        {
            if (_bpmPrefix == null || _bpmPrefix.Length == 0) return _levelBpm;
            if (seq < 0) seq = 0;
            if (seq >= _bpmPrefix.Length) seq = _bpmPrefix.Length - 1;
            return _bpmPrefix[seq];
        }

        private static string BpmLine(int seq) =>
            string.Format(Loc.T("base {0}"), BpmNum(BpmAtTile(seq))) + "  ·  "
            + string.Format(Loc.T("eff {0} BPM"), BpmNum(EffBpmAtTile(seq))) + "  ·  " + _timeSigNum + "/4";

        private static string BpmNum(double bpm)
        {
            if (bpm <= 0.0) return "—";
            double r = System.Math.Round(bpm);
            return System.Math.Abs(bpm - r) < 0.05 ? r.ToString("0") : bpm.ToString("0.#");
        }

        /* Best-guess measure length (the level format carries no time-signature data).
           Builds an on-beat onset-strength signal in musical beats, then autocorrelates it
           at candidate measure lengths — the period the tile pattern best repeats on is the
           meter. Normalised so a longer lag can't win by overlap alone, and biased toward 4
           (by far the most common) so only a clearly stronger period overrides it. */
        private static void DetectTimeSignature(int len)
        {
            _timeSigNum = 4;
            _timeSigPhase = 0;
            if (_beatPrefix == null || len < 16) return;
            double span = _beatPrefix[len - 1] - _beatPrefix[1];
            if (span < 16.0) return;
            int nb = (int)System.Math.Ceiling(span) + 2;
            if (nb > 40000) return; // pathological; keep it cheap
            var onset = new double[nb];
            double b0 = _beatPrefix[1];
            for (int i = 1; i < len; i++)
            {
                double b = _beatPrefix[i] - b0;
                if (b < 0.0 || b >= nb) continue;
                int bi = (int)System.Math.Round(b);
                // On-beat tiles score highest; off-beat notes contribute little.
                onset[bi] += System.Math.Max(0.0, 1.0 - System.Math.Abs(b - bi) * 2.0);
            }
            double bestScore = 0.0;
            int bestL = 4;
            foreach (int L in new[] { 3, 4, 5, 6, 7 })
            {
                double sum = 0.0, norm = 0.0;
                for (int b = 0; b + L < nb; b++)
                {
                    sum += onset[b] * onset[b + L];
                    norm += onset[b] * onset[b];
                }
                double score = norm > 1e-9 ? sum / norm : 0.0;
                if (L == 4) score *= 1.15; // common-meter prior
                if (score > bestScore) { bestScore = score; bestL = L; }
            }
            _timeSigNum = bestL;

            /* Downbeat PHASE: the measure offset where onsets pile up most. Anchoring the
               measure grid here (not at the first tile) lands the strong lines on the real
               downbeats even when the intro doesn't fill whole measures before the drop. */
            double bestPhaseW = -1.0; int bestPhi = 0;
            for (int p = 0; p < bestL; p++)
            {
                double w = 0.0;
                for (int b = p; b < nb; b += bestL) w += onset[b];
                if (w > bestPhaseW) { bestPhaseW = w; bestPhi = p; }
            }
            _timeSigPhase = bestPhi;
        }

        // Piecewise-linear beat→time through the game's per-tile pairs; extrapolates with
        // the edge tempo beyond the chart.
        private static double TimeAtBeat(double b)
        {
            var bp = _beatPrefix; var tp = _timePrefix;
            if (bp == null || bp.Length < 2) return b * _secPerBeat;
            int hi = bp.Length - 1;
            if (b <= bp[0]) return tp[0] - (bp[0] - b) * _secPerBeat;
            if (b >= bp[hi])
            {
                double spb = _tempo.Count > 0 ? _tempo[_tempo.Count - 1].Spb : _secPerBeat;
                return tp[hi] + (b - bp[hi]) * spb;
            }
            int lo = 0;
            while (lo + 1 < hi)
            {
                int mid = (lo + hi) >> 1;
                if (bp[mid] <= b) lo = mid; else hi = mid;
            }
            double db = bp[hi] - bp[lo];
            return db < 1e-9 ? tp[lo] : tp[lo] + (tp[hi] - tp[lo]) * (b - bp[lo]) / db;
        }

        private static double BeatAtTime(double t)
        {
            var bp = _beatPrefix; var tp = _timePrefix;
            if (bp == null || bp.Length < 2) return _secPerBeat > 0.0 ? t / _secPerBeat : 0.0;
            int hi = bp.Length - 1;
            if (t <= tp[0]) return bp[0] - (tp[0] - t) / _secPerBeat;
            if (t >= tp[hi])
            {
                double spb = _tempo.Count > 0 ? _tempo[_tempo.Count - 1].Spb : _secPerBeat;
                return bp[hi] + (t - tp[hi]) / (spb > 1e-9 ? spb : _secPerBeat);
            }
            int lo = 0;
            while (lo + 1 < hi)
            {
                int mid = (lo + hi) >> 1;
                if (tp[mid] <= t) lo = mid; else hi = mid;
            }
            double dt = tp[hi] - tp[lo];
            return dt < 1e-9 ? bp[lo] : bp[lo] + (bp[hi] - bp[lo]) * (t - tp[lo]) / dt;
        }

        private static string BuildTooltip(LevelEvent e, bool withFloor)
        {
            if (e == null) return null;
            var sb = new StringBuilder(256);
            sb.Append("<b>").Append(EventName(e)).Append("</b>");
            if (withFloor)
            {
                sb.Append("  <color=#94949E>").Append(string.Format(Loc.T("tile {0}"), e.floor));
                if (_beatPrefix != null && e.floor >= 0 && e.floor < _beatPrefix.Length)
                    sb.Append(" · ").Append(string.Format(Loc.T("beat {0}"),
                        (_beatPrefix[e.floor] - _beatOffset).ToString("0.#")));
                sb.Append("</color>");
            }
            if (!e.active) sb.Append("  <color=#C77>(off)</color>");

            var data = e.Data();
            if (data != null)
            {
                int lines = 0;
                foreach (var kv in data)
                {
                    if (lines >= 16) { sb.Append("\n<color=#94949E>+").Append(data.Count - lines).Append(" more…</color>"); break; }
                    string v = FormatValue(kv.Value);
                    sb.Append("\n<color=#94949E>").Append(kv.Key).Append(":</color> ").Append(v);
                    lines++;
                }
            }
            return sb.ToString();
        }

        private static string FormatValue(object v)
        {
            string s;
            if (v == null) s = "—";
            else if (v is float) s = ((float)v).ToString("0.###");
            else if (v is double) s = ((double)v).ToString("0.###");
            else s = v.ToString();
            if (s.Length > 48) s = s.Substring(0, 47) + "…";
            // Keep stray tag-like values from breaking the tooltip's own rich text.
            return s.Replace("<", "‹");
        }

        private static void ShowTooltip(string text, Vector2 screenAt)
        {
            // A window under the cursor owns that spot — the tooltip would print over what the
            // user is reading, and it draws on a higher canvas so it always wins.
            if (UI.PanelKit.AnyPanelHovered()) text = null;
            if (string.IsNullOrEmpty(text))
            {
                if (_tooltipGo != null && _tooltipGo.activeSelf) _tooltipGo.SetActive(false);
                return;
            }
            if (!_tooltipGo.activeSelf) _tooltipGo.SetActive(true);
            if (_tooltipText.text != text)
            {
                _tooltipText.text = text;
                var pref = _tooltipText.GetPreferredValues(text, TooltipMaxW, 0f);
                _tooltipRect.sizeDelta = new Vector2(Mathf.Min(pref.x, TooltipMaxW) + 22f, pref.y + 16f);
            }
            Vector2 local;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(_canvasRect, screenAt, null, out local);
            var half = _canvasRect.rect.size * 0.5f;
            var size = _tooltipRect.sizeDelta;
            // Grow downward from anchors in the upper half (chips), upward near the
            // bottom (the timeline strip), clamped on-screen either way.
            bool below = screenAt.y > Screen.height * 0.5f;
            _tooltipRect.pivot = new Vector2(0.5f, below ? 1f : 0f);
            local.x = Mathf.Clamp(local.x, -half.x + size.x * 0.5f + 6f, half.x - size.x * 0.5f - 6f);
            if (below) local.y = Mathf.Max(local.y, -half.y + size.y + 6f);
            else local.y = Mathf.Min(local.y, half.y - size.y - 6f);
            _tooltipRect.anchoredPosition = local;
        }

        // ── construction ────────────────────────────────────────────────────

        private static void BuildCanvas()
        {
            _canvasGo = new GameObject("SapphireEditorEvents", typeof(RectTransform));
            Object.DontDestroyOnLoad(_canvasGo);
            var canvas = _canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 899; // just under the tile-angle text
            _canvas = canvas;
            global::Sapphire.UI.Theme.Overlays.Attach(_canvasGo);
            _canvasGo.AddComponent<GraphicRaycaster>(); // zoom buttons only
            _canvasRect = (RectTransform)_canvasGo.transform;

            // Timeline strip docked at the bottom (Premiere-classic layout), lifted above
            // the game's own bottom playback bar until that bar is replaced too.
            var stripGo = new GameObject("Timeline", typeof(RectTransform));
            stripGo.transform.SetParent(_canvasGo.transform, false);
            _stripRect = (RectTransform)stripGo.transform;
            _stripRect.anchorMin = new Vector2(0f, 0f);
            _stripRect.anchorMax = new Vector2(1f, 0f);
            _stripRect.pivot = new Vector2(0.5f, 0f);
            _stripRect.anchoredPosition = new Vector2(0f, BottomGap);
            _stripRect.sizeDelta = new Vector2(0f, Mathf.Max(66f, StripPad + StripPadBottom + LaneH));
            var stripBg = stripGo.AddComponent<Image>();
            stripBg.color = UI.Theme.PanelGlass;
            // The strip acts like a toolbar: it swallows clicks/wheel over itself so the
            // editor scene underneath doesn't react to them.
            stripBg.raycastTarget = true;

            var labelGo = new GameObject("LaneLabels", typeof(RectTransform));
            labelGo.transform.SetParent(stripGo.transform, false);
            _laneLabelHost = (RectTransform)labelGo.transform;
            _laneLabelHost.anchorMin = new Vector2(0f, 0f);
            _laneLabelHost.anchorMax = new Vector2(0f, 1f);
            _laneLabelHost.pivot = new Vector2(0f, 0.5f);
            _laneLabelHost.offsetMin = new Vector2(4f, StripPadBottom);
            _laneLabelHost.offsetMax = new Vector2(HeaderW - 1f, -StripPad);
            // Something in the strip stack outraces the labels for pointer raycasts (the cam
            // lane expand chevrons read dead) — give the label column its own sorting layer
            // so its clicks always land, above the strip (899) / fold (903), under menus (905+).
            var labelCanvas = labelGo.AddComponent<Canvas>();
            labelCanvas.overrideSorting = true;
            labelCanvas.sortingOrder = 904;
            labelGo.AddComponent<UnityEngine.UI.GraphicRaycaster>();

            var areaGo = new GameObject("Markers", typeof(RectTransform));
            areaGo.transform.SetParent(stripGo.transform, false);
            _markerArea = (RectTransform)areaGo.transform;
            _markerArea.anchorMin = new Vector2(0f, 0f);
            _markerArea.anchorMax = new Vector2(1f, 1f);
            _markerArea.offsetMin = new Vector2(HeaderW + 6f, StripPadBottom);
            _markerArea.offsetMax = new Vector2(-StripPad, -StripPad);
            _markerImage = areaGo.AddComponent<RawImage>();
            _markerImage.color = Color.white;
            _markerImage.raycastTarget = false;

            // Playhead: line + a small handle at the top, tracking the selected tile.
            var headGo = new GameObject("Playhead", typeof(RectTransform));
            headGo.transform.SetParent(areaGo.transform, false);
            _playhead = (RectTransform)headGo.transform;
            _playhead.anchorMin = new Vector2(0f, 0f);
            _playhead.anchorMax = new Vector2(0f, 1f);
            _playhead.pivot = new Vector2(0.5f, 0.5f);
            _playhead.sizeDelta = new Vector2(2f, 2f);
            var headImg = headGo.AddComponent<Image>();
            headImg.color = new Color(1f, 1f, 1f, 0.9f);
            headImg.raycastTarget = false;
            var knobGo = new GameObject("Knob", typeof(RectTransform));
            knobGo.transform.SetParent(headGo.transform, false);
            var knob = (RectTransform)knobGo.transform;
            knob.anchorMin = new Vector2(0.5f, 1f);
            knob.anchorMax = new Vector2(0.5f, 1f);
            knob.pivot = new Vector2(0.5f, 1f);
            knob.sizeDelta = new Vector2(12f, 8f);
            var knobBg = knobGo.AddComponent<RoundedRectGraphic>();
            knobBg.Radius = 2.5f;
            knobBg.color = Color.white;
            knobBg.raycastTarget = false;

            // top-edge grip: drag vertically to resize lane height (all modes)
            var gripGo = new GameObject("HeightGrip", typeof(RectTransform));
            gripGo.transform.SetParent(stripGo.transform, false);
            var gr = (RectTransform)gripGo.transform;
            gr.anchorMin = new Vector2(0f, 1f);
            gr.anchorMax = new Vector2(1f, 1f);
            gr.pivot = new Vector2(0.5f, 0.5f);
            gr.offsetMin = new Vector2(0f, -3f);
            gr.offsetMax = new Vector2(0f, 5f);
            var gripImg = gripGo.AddComponent<Image>();
            gripImg.color = new Color(1f, 1f, 1f, 0.03f);
            gripImg.raycastTarget = true;
            gripGo.AddComponent<StripHeightGrip>();

            // The strip's own buttons ride the header (one line); _viewGo shows them with the strip.
            _viewGo = new GameObject("View", typeof(RectTransform));
            _viewGo.transform.SetParent(EnsureHeader(), false);
            var vr = (RectTransform)_viewGo.transform;
            vr.anchorMin = Vector2.zero; vr.anchorMax = Vector2.one;
            vr.offsetMin = vr.offsetMax = Vector2.zero;
            _viewGo.SetActive(_viewOn);
            BuildSelectButton(vr);
            MakeZoomButton(vr, UI.IconGraphic.Kind.Minus, "Zoom out", () => Zoom(1f / 1.5f));
            MakeZoomButton(vr, UI.IconGraphic.Kind.Plus, "Zoom in", () => Zoom(1.5f));
            BuildLaneResetButton(vr);
            BuildGraphButton(vr);
            BuildTransport(stripGo.transform);
            BuildModeCluster();
            _stripRect.gameObject.SetActive(false);

            // Selected-tile chip row, sitting under the tile-angle readout.
            var rowGo = new GameObject("TileEvents", typeof(RectTransform));
            rowGo.transform.SetParent(_canvasGo.transform, false);
            _chipsRow = (RectTransform)rowGo.transform;
            _chipsRow.anchorMin = _chipsRow.anchorMax = new Vector2(0.5f, 0.93f);
            _chipsRow.pivot = new Vector2(0.5f, 1f);
            _chipsRow.anchoredPosition = new Vector2(0f, -52f); // clear of the angle readout
            var layout = rowGo.AddComponent<VerticalLayoutGroup>();
            layout.spacing = 5f;
            layout.childAlignment = TextAnchor.UpperCenter;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = false;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            var fitter = rowGo.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            _chipsRow.gameObject.SetActive(false);

            // Shared hover tooltip. Nested canvas with override sorting so it renders
            // above the OTHER Sapphire canvases too (event dock/chrome sit at 905-907
            // and used to cover it).
            var tipGo = new GameObject("Tooltip", typeof(RectTransform));
            tipGo.transform.SetParent(_canvasGo.transform, false);
            _tooltipGo = tipGo;
            _tooltipRect = (RectTransform)tipGo.transform;
            _tooltipRect.anchorMin = _tooltipRect.anchorMax = new Vector2(0.5f, 0.5f);
            _tooltipRect.pivot = new Vector2(0.5f, 1f);
            var tipCanvas = tipGo.AddComponent<Canvas>();
            tipCanvas.overrideSorting = true;
            tipCanvas.sortingOrder = 940;
            var tipBg = tipGo.AddComponent<RoundedRectGraphic>();
            tipBg.Radius = UI.Theme.Corner;
            tipBg.color = UI.Theme.Panel;
            tipBg.BorderWidth = 1f;
            tipBg.BorderColor = UI.Theme.PanelBorder;
            tipBg.raycastTarget = false;

            var tipTxtGo = new GameObject("Text", typeof(RectTransform));
            tipTxtGo.transform.SetParent(tipGo.transform, false);
            var ttr = (RectTransform)tipTxtGo.transform;
            ttr.anchorMin = Vector2.zero; ttr.anchorMax = Vector2.one;
            ttr.offsetMin = new Vector2(11f, 8f); ttr.offsetMax = new Vector2(-11f, -8f);
            _tooltipText = tipTxtGo.AddComponent<TextMeshProUGUI>();
            _tooltipText.font = UI.Theme.TmpFont;
            _tooltipText.fontSize = 14;
            _tooltipText.color = Color.white;
            _tooltipText.alignment = TextAlignmentOptions.TopLeft;
            _tooltipText.richText = true;
            _tooltipText.raycastTarget = false;
            _tooltipGo.SetActive(false);
        }

        // Play/rewind proxy the game's own buttons (scnEditor.playPause/rewind) so behavior
        // and shortcuts stay identical; only the chrome is ours. Built once, shown when the
        // "Transport in timeline" toggle is on (ApplyTransportLayout shifts the lanes over).
        private static RectTransform EnsureHeader()
        {
            if (_headRect != null) return _headContent;
            var go = new GameObject("Header", typeof(RectTransform));
            go.transform.SetParent(_canvasGo.transform, false);
            _headRect = (RectTransform)go.transform;
            _headRect.anchorMin = new Vector2(0f, 0f);
            _headRect.anchorMax = new Vector2(1f, 0f);
            _headRect.pivot = new Vector2(0.5f, 0f);
            _headRect.sizeDelta = new Vector2(0f, HeadH);
            var bg = _headBg = go.AddComponent<Image>();
            bg.color = UI.Theme.PanelGlass;
            bg.raycastTarget = true;   // swallows clicks like the strip, so the scene doesn't react
            var lineGo = new GameObject("Line", typeof(RectTransform));
            lineGo.transform.SetParent(go.transform, false);
            var lr = (RectTransform)lineGo.transform;
            lr.anchorMin = new Vector2(0f, 0f);
            lr.anchorMax = new Vector2(1f, 0f);
            lr.pivot = new Vector2(0.5f, 0f);
            lr.sizeDelta = new Vector2(0f, 1f);
            var line = lineGo.AddComponent<Image>();
            line.color = UI.Theme.PanelBorder;
            line.raycastTarget = false;
            _headLine = lineGo;
            var cGo = new GameObject("Content", typeof(RectTransform));
            cGo.transform.SetParent(go.transform, false);
            _headContent = (RectTransform)cGo.transform;
            _headContent.anchorMin = _headContent.anchorMax = Vector2.zero;
            _headContent.pivot = Vector2.zero;
            _headContent.sizeDelta = new Vector2(1920f, HeadH);   // LayoutHeader keeps it at the band's width
            go.SetActive(false);
            return _headContent;
        }

        private static void BuildTransport(Transform strip)
        {
            _transportGo = new GameObject("Transport", typeof(RectTransform));
            _transportGo.transform.SetParent(EnsureHeader(), false);
            var r = (RectTransform)_transportGo.transform;
            // Spans the band, so its children sit in header coordinates; LayoutHeader places the clock.
            r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one;
            r.offsetMin = r.offsetMax = Vector2.zero;

            /* One segmented control on a shared plate: back to the first tile | play/pause, with
               drawn icons (the font's ← and ▶ never lined up). Play gets the wider segment. */
            var grpGo = new GameObject("TransportGroup", typeof(RectTransform));
            grpGo.transform.SetParent(r, false);
            var gr = (RectTransform)grpGo.transform;
            gr.anchorMin = gr.anchorMax = new Vector2(0f, 0.5f);
            gr.pivot = new Vector2(0f, 0.5f);
            gr.anchoredPosition = new Vector2(HeadPad, 0f);
            const float RewW = 22f, GroupW = CtrlH * 2f + CtrlGap;   // LayoutHeader reserves GroupW
            gr.sizeDelta = new Vector2(GroupW, CtrlH);
            var plate = grpGo.AddComponent<RoundedRectGraphic>();
            plate.Radius = UI.Theme.Corner;
            plate.color = UI.Theme.ButtonBg;
            plate.raycastTarget = false;

            // The game's rewind button: SelectFirstFloor.
            var rew = MakeSegment(gr, "Rewind", 0f, RewW, () =>
            {
                try { var ed = scnEditor.instance; if (ed != null && ed.rewind != null) ed.rewind.onClick.Invoke(); }
                catch { }
            });
            MakeIcon(rew.transform, UI.IconGraphic.Kind.SkipStart, 9f, 9f, 0f);
            UI.HoverTip.Attach(rew, Loc.T("Back to the first tile"));

            var sepGo = new GameObject("Sep", typeof(RectTransform));
            sepGo.transform.SetParent(gr, false);
            var sr = (RectTransform)sepGo.transform;
            sr.anchorMin = new Vector2(0f, 0f); sr.anchorMax = new Vector2(0f, 1f);
            sr.pivot = new Vector2(0.5f, 0.5f);
            sr.offsetMin = new Vector2(RewW - 0.5f, 6f); sr.offsetMax = new Vector2(RewW + 0.5f, -6f);
            var sep = sepGo.AddComponent<Image>();
            sep.color = UI.Theme.PanelBorder;
            sep.raycastTarget = false;

            var play = MakeSegment(gr, "Play", RewW, GroupW - RewW, () =>
            {
                try
                {
                    var ed = scnEditor.instance;
                    if (ed == null) return;
                    if (ed.playMode && RDC.auto)
                    {
                        // Mid-autoplay the game's play button does nothing useful — mirror
                        // the editor's Space handler instead (pause/resume the run).
                        var c = ADOBase.controller;
                        if (c == null) return;
                        bool pausing = !c.paused;
                        GameCompat.SetPausedInPlayMode(ed, pausing);
                        if (ed.buttonAuto != null) ed.buttonAuto.interactable = !pausing;
                        if (ed.blinkTimer != null) DG.Tweening.TweenExtensions.TogglePause(ed.blinkTimer);
                        c.TogglePauseGame();
                    }
                    else if (ed.playPause != null) ed.playPause.onClick.Invoke();
                }
                catch { }
            });
            // Optically centred: a triangle's visual centre sits left of its box's.
            _playIcon = MakeIcon(play.transform, UI.IconGraphic.Kind.Play, 9f, 10f, 1f);
            UI.HoverTip.Attach(play, () => _playIcon != null && _playIcon.Shape == UI.IconGraphic.Kind.Pause
                ? Loc.T("Pause") : Loc.T("Play"));

            // (AUTO moved to the mode cluster, right of NO FAIL.) Clock and detected BPM share
            // the header line in fixed columns, so the tabs after them never shift as it ticks.
            var clockGo = new GameObject("Clock", typeof(RectTransform));
            clockGo.transform.SetParent(r, false);
            // Clock over the beat detail line, the pair centred in the header (15 + 12 tall), so
            // the detail never competes with the row for width.
            var cr = (RectTransform)clockGo.transform;
            cr.anchorMin = cr.anchorMax = new Vector2(0f, 0.5f);
            cr.pivot = new Vector2(0f, 0f);
            cr.anchoredPosition = new Vector2(0f, -1.5f);
            cr.sizeDelta = new Vector2(ClockW, 15f);
            _clockText = clockGo.AddComponent<TextMeshProUGUI>();
            _clockText.font = UI.Theme.TmpFont;
            _clockText.fontSize = 13;
            _clockText.color = UI.Theme.Text;
            _clockText.alignment = TextAlignmentOptions.Left;
            _clockText.enableWordWrapping = false;
            _clockText.overflowMode = TextOverflowModes.Overflow;
            _clockText.raycastTarget = false;

            var bpmGo = new GameObject("Bpm", typeof(RectTransform));
            bpmGo.transform.SetParent(r, false);
            var bpr = (RectTransform)bpmGo.transform;
            bpr.anchorMin = bpr.anchorMax = new Vector2(0f, 0.5f);
            bpr.pivot = new Vector2(0f, 1f);
            bpr.anchoredPosition = new Vector2(0f, -1.5f);
            bpr.sizeDelta = new Vector2(ClockW, 12f);
            _bpmText = bpmGo.AddComponent<TextMeshProUGUI>();
            _bpmText.font = UI.Theme.TmpFont;
            _bpmText.fontSize = 10;
            _bpmText.color = UI.Theme.TextMuted;
            _bpmText.alignment = TextAlignmentOptions.Left;
            _bpmText.enableWordWrapping = false;
            _bpmText.overflowMode = TextOverflowModes.Overflow;
            _bpmText.raycastTarget = false;
            _transportGo.SetActive(false);
        }

        // Quick-access state chips the charter flips constantly, parked above the strip's
        // right end. The mode chip swaps EDIT/PLAY; difficulty opens a small
        // dropdown (GCS.difficulty); no-fail flips GCS.useNoFail (and the live controller
        // flag mid-run); AUTO flips RDC.auto.
        private static void BuildModeCluster()
        {
            var go = new GameObject("ModeCluster", typeof(RectTransform));
            go.transform.SetParent(EnsureHeader(), false);
            _modeCluster = (RectTransform)go.transform;
            _modeCluster.anchorMin = _modeCluster.anchorMax = new Vector2(1f, 0.5f);
            _modeCluster.pivot = new Vector2(1f, 0.5f);
            _modeCluster.anchoredPosition = new Vector2(-HeadPad, 0f);

            BuildModeTabs();

            /* One chip, not two. EDIT and PLAY are the only modes and they are mutually
               exclusive, so a pair of switches could express a third state — neither — that
               means nothing. The chip reads as the mode you are IN and clicking swaps it. */
            _emBg = MakeModeChip(CtrlH, null, out _, Tweaks.TogglePlayMode);
            _emIcon = UI.PanelKit.Icon(_emBg.gameObject, "mode_edit", Color.white);
            _pmShown = null;
            UI.HoverTip.Attach(_emBg.gameObject, Loc.T("Edit / play mode") + " (" + Keybinds.Label(Bind.ModeToggle) + ")");
            // Lit = hitsounds audible, like AUTO lit = autoplay on. Beside the mode: both are what
            // a run sounds and acts like.
            _hitBg = MakeModeChip(CtrlH, null, out _, Tweaks.ToggleHitsounds);
            _hitIcon = UI.PanelKit.Icon(_hitBg.gameObject, "hits_on", Color.white);
            _hitShown = null;
            UI.HoverTip.Attach(_hitBg.gameObject, Loc.T("Hitsounds on/off") + " (" + Keybinds.Label(Bind.HitsoundToggle) + ")");
            // What a run is drawn at (RenderScalePatches); lit while below the screen's own size.
            _resRect = (RectTransform)MakeModeChip(0f, "0000p", out _resLabel, OpenResMenu).transform;
            UI.HoverTip.Attach(_resRect.gameObject, Loc.T("Render resolution"));
            // Keep the chip: the menu anchors to it, and a hardcoded offset went stale the
            // moment the cluster reflowed (EDITOR and PLAY merging left it pointing 58px right).
            // Sized for the widest difficulty, so picking one never reflows the row.
            _diffRect = (RectTransform)MakeModeChip(0f, Loc.T("NORMAL"), out _diffLabel, ToggleDiffMenu, Loc.T("LENIENT"), Loc.T("STRICT")).transform;
            _nfBg = MakeModeChip(0f, Loc.T("NO FAIL"), out _nfLabel, () =>
            {
                try
                {
                    GCS.useNoFail = !GCS.useNoFail;
                    var c = scrController.instance;
                    if (c != null) c.noFail = GCS.useNoFail;
                }
                catch { }
            });
            // The game's ToggleAuto, not a bare RDC.auto flip: it also clears Otto's miss face.
            _autoBg = MakeModeChip(0f, Loc.T("AUTO"), out _autoLabel,
                () => { try { var e = scnEditor.instance; if (e != null) e.ToggleAuto(); else RDC.auto = !RDC.auto; } catch { } });
            Row(_modeCluster);
            _autoShown = false;
            SyncCamButton();
        }

        /* The timeline's mode (EVENTS / CAM / DECO / FILTER) as tabs in the header, after the
           transport: all four always shown, the active one lifted onto a fill (the suite's k.Tab)
           and underlined like every other tab in the suite, so the mode reads at a glance. In the header rather than the strip,
           so it still switches with the strip folded away. The bar keeps the name the help
           overlay maps. FILTER pins the filter manager to the left sidebar. */

        private static void BuildModeTabs()
        {
            var go = new GameObject("CamMode", typeof(RectTransform));
            go.transform.SetParent(EnsureHeader(), false);
            _tabBar = (RectTransform)go.transform;
            _tabBar.anchorMin = _tabBar.anchorMax = new Vector2(0f, 0.5f);
            _tabBar.pivot = new Vector2(0f, 0.5f);
            for (int i = 0; i < 4; i++)
            {
                int mode = i;
                var tGo = new GameObject("Tab_" + TlModeNames[i], typeof(RectTransform));
                tGo.transform.SetParent(_tabBar, false);
                var r = (RectTransform)tGo.transform;
                r.anchorMin = r.anchorMax = new Vector2(0f, 0.5f);
                r.pivot = new Vector2(0f, 0.5f);
                var tb = tGo.AddComponent<RoundedRectGraphic>();
                tb.Radius = UI.Theme.Corner;
                tb.raycastTarget = true;
                _tabBg[i] = tb;
                var btn = tGo.AddComponent<Button>();
                btn.targetGraphic = tb;
                // Idle tabs have no fill for a tint to act on: hover is painted by hand instead.
                btn.transition = Selectable.Transition.None;
                // Folded, a tab opens the timeline: switching a mode nobody can see looked dead.
                btn.onClick.AddListener(() => { SetMode(mode); Unfold(); });
                btn.onClick.AddListener(Deselect);
                var hh = tGo.AddComponent<UI.HoverHandler>();
                hh.OnEnter = () =>
                {
                    if (mode != TlMode) _tabBg[mode].color = UI.Theme.RowBg;
                    _tabLbl[mode].color = UI.Theme.Text;
                };
                hh.OnExit = SyncCamButton;
                _tabLbl[i] = MakeGlyph(tGo.transform, Loc.T(TlModeNames[i]), 12);
                Track(r, _tabLbl[i]);
                // Same marker as the dock tabs and OverlayPalette's tabs: 2 high, inset 4.
                var indGo = new GameObject("Ind", typeof(RectTransform));
                indGo.transform.SetParent(tGo.transform, false);
                var ir = (RectTransform)indGo.transform;
                ir.anchorMin = new Vector2(0f, 0f);
                ir.anchorMax = new Vector2(1f, 0f);
                ir.pivot = new Vector2(0.5f, 0f);
                ir.sizeDelta = new Vector2(-8f, 2f);
                var indBar = UI.Theme.Overlays.Plate(indGo, Facet.Role.Accent);
                indBar.raycastTarget = false; indBar.AAFringe = 0f; indBar.Radius = 0f;
                _tabInd[i] = indGo;
            }
            Row(_tabBar);
            SyncCamButton();
        }

        // Small dropdown above the difficulty chip; picking a row sets GCS.difficulty.
        // Auto (the screen's size) and the common heights under it, each with the size it comes to.
        private static void OpenResMenu()
        {
            if (_resRect == null) return;
            var opts = new List<string> { string.Format(Loc.T("Auto ({0})"), RenderScalePatches.Label(0)) };
            var vals = new List<int> { 0 };
            foreach (int h in RenderScalePatches.Heights)
                if (h < Screen.height) { opts.Add(h + "p  ·  " + RenderScalePatches.Label(h)); vals.Add(h); }
            UI.EditorDropdown.Open(_resRect, opts, Mathf.Max(0, vals.IndexOf(RenderScalePatches.Setting)),
                i => RenderScalePatches.Setting = vals[i]);
        }

        private static void ToggleDiffMenu()
        {
            if (_diffMenuGo != null)
            {
                // A second click on the chip closes it; one already leaving is simply replaced.
                if (_diffClosing) DestroyDiffMenu(); else { CloseDiffMenu(); return; }
            }

            _diffAnim = 0f; _diffClosing = false;
            _diffMenuGo = new GameObject("DiffMenu", typeof(RectTransform));
            _diffMenuGo.transform.SetParent(_canvasGo.transform, false);
            var blocker = (RectTransform)_diffMenuGo.transform;
            blocker.anchorMin = Vector2.zero; blocker.anchorMax = Vector2.one;
            blocker.offsetMin = Vector2.zero; blocker.offsetMax = Vector2.zero;
            var blockImg = _diffMenuGo.AddComponent<Image>();
            blockImg.color = new Color(0f, 0f, 0f, 0.01f);
            blockImg.raycastTarget = true;
            UI.ClickHandler.Attach(_diffMenuGo, CloseDiffMenu);

            const float rowH = 26f, width = 86f, pad = 4f;
            var panelGo = new GameObject("Panel", typeof(RectTransform));
            panelGo.transform.SetParent(_diffMenuGo.transform, false);
            _diffPanelGo = panelGo;
            var panel = (RectTransform)panelGo.transform;
            panel.anchorMin = panel.anchorMax = new Vector2(1f, 0f);
            panel.pivot = new Vector2(0f, 0f);
            // Just above the chip, read from where it is drawn: the header may be scaled to fit.
            panel.anchorMin = panel.anchorMax = Vector2.zero;
            var crt = (RectTransform)_canvasGo.transform;
            var corners = new Vector3[4];
            (_diffRect != null ? _diffRect : _modeCluster).GetWorldCorners(corners);
            Vector2 bl = crt.InverseTransformPoint(corners[0]), tl = crt.InverseTransformPoint(corners[1]);
            panel.anchoredPosition = new Vector2(bl.x - crt.rect.xMin - 4f, tl.y - crt.rect.yMin + 6f);
            panel.sizeDelta = new Vector2(width, rowH * 3f + pad * 2f);
            var bg = panelGo.AddComponent<RoundedRectGraphic>();
            bg.Radius = UI.Theme.Corner;
            bg.color = UI.Theme.Panel;
            bg.BorderWidth = 1f;
            bg.BorderColor = UI.Theme.PanelBorder;
            bg.raycastTarget = true;

            int current = 1;
            try { current = (int)GCS.difficulty; } catch { }
            string[] names = { Loc.T("LENIENT"), Loc.T("NORMAL"), Loc.T("STRICT") };
            for (int i = 0; i < 3; i++)
            {
                int idx = i;
                var rowGo = new GameObject("Row" + i, typeof(RectTransform));
                rowGo.transform.SetParent(panelGo.transform, false);
                var rr = (RectTransform)rowGo.transform;
                rr.anchorMin = new Vector2(0f, 1f);
                rr.anchorMax = new Vector2(1f, 1f);
                rr.pivot = new Vector2(0.5f, 1f);
                rr.offsetMin = new Vector2(pad, 0f);
                rr.offsetMax = new Vector2(-pad, 0f);
                rr.anchoredPosition = new Vector2(0f, -pad - (2 - i) * rowH); // STRICT on top
                rr.sizeDelta = new Vector2(rr.sizeDelta.x, rowH);
                var rowBg = rowGo.AddComponent<RoundedRectGraphic>();
                rowBg.Radius = UI.Theme.Corner;
                rowBg.color = i == current ? UI.Theme.Selected : Color.clear;
                rowBg.raycastTarget = true;
                var rowBtn = rowGo.AddComponent<Button>();
                rowBtn.targetGraphic = rowBg;
                var rc = rowBtn.colors;
                rc.normalColor = Color.white;
                rc.highlightedColor = new Color(1.5f, 1.5f, 1.5f, 1f);
                rc.pressedColor = new Color(2f, 2f, 2f, 1f);
                rowBtn.colors = rc;
                rowBtn.onClick.AddListener(() =>
                {
                    try { GCS.difficulty = (Difficulty)idx; } catch { }
                    CloseDiffMenu();
                });
                rowBtn.onClick.AddListener(Deselect);
                var t = MakeGlyph(rowGo.transform, names[i], 11);
                t.color = i == current ? UI.Theme.Text : UI.Theme.TextMuted;
            }
        }

        private static float _diffAnim;
        private static GameObject _diffPanelGo;
        private static GameObject _tabIndLast;   // the mode marker last shown: the next one glides from it   // unfolds upward off the chip; the blocker only fades
        private static bool _diffClosing;

        // Ticked from UpdateModeCluster, which already runs every frame the cluster is up.
        private static void TickDiffMenu()
        {
            if (_diffMenuGo == null) return;
            if (!UI.UiAnim.Step(_diffMenuGo, !_diffClosing, ref _diffAnim, UI.UiAnim.Kind.Rise, _diffPanelGo)) DestroyDiffMenu();
        }

        // Begins the fade; the blocker stops catching clicks at once so the next one lands.
        private static void CloseDiffMenu()
        {
            if (_diffMenuGo == null) return;
            _diffClosing = true;
            var cg = _diffMenuGo.GetComponent<CanvasGroup>() ?? _diffMenuGo.AddComponent<CanvasGroup>();
            cg.blocksRaycasts = false; cg.interactable = false;
            if (!UI.UiAnim.Enabled) DestroyDiffMenu();
        }

        private static void DestroyDiffMenu()
        {
            if (_diffMenuGo != null) Object.Destroy(_diffMenuGo);
            _diffMenuGo = null; _diffClosing = false; _diffAnim = 0f;
        }

        /* label null = an icon chip of width w: the caller adds a PanelKit.Icon and text comes
           back null. A label chip is sized from its label (and any alts) once the header is up.
           Row(_modeCluster) places them. */
        private static RoundedRectGraphic MakeModeChip(float w, string label,
            out TextMeshProUGUI text, UnityEngine.Events.UnityAction onClick, params string[] alts)
        {
            var go = new GameObject("Chip_" + (label ?? "Icon"), typeof(RectTransform));
            go.transform.SetParent(_modeCluster, false);
            var r = (RectTransform)go.transform;
            r.anchorMin = r.anchorMax = new Vector2(0f, 0.5f);
            r.pivot = new Vector2(0f, 0.5f);
            var bg = go.AddComponent<RoundedRectGraphic>();
            bg.Radius = UI.Theme.Corner;
            bg.color = UI.Theme.ButtonBg;
            bg.raycastTarget = true;
            var btn = go.AddComponent<Button>();
            btn.targetGraphic = bg;
            UI.Theme.SuiteTint(btn);
            btn.onClick.AddListener(onClick);
            btn.onClick.AddListener(Deselect);
            text = null;
            r.sizeDelta = new Vector2(w, CtrlH);
            if (label != null)
            {
                text = MakeGlyph(go.transform, label, 12);
                text.color = UI.Theme.Text;
                Track(r, text, alts);
            }
            return bg;
        }

        // An on/off chip that is on: the navy Selected fill sat too close to the idle fill to read.
        private static Color ChipLit => UI.Theme.Selected;   // the editor's one "on" fill (Theme.ApplyAccent)

        private static float FitW(TextMeshProUGUI t, string s) => Mathf.Ceil(t.GetPreferredValues(s).x) + BtnPadX * 2f;

        // A cell to size from its label; a rough width stands in until the header is up.
        private static void Track(RectTransform cell, TextMeshProUGUI text, params string[] alts)
        {
            _fits.Add(new Fit { Cell = cell, Text = text, Alts = alts });
            _fitsPending = true;
            cell.sizeDelta = new Vector2(BtnPadX * 2f + text.text.Length * 8f, CtrlH);
        }

        // Measures the cells whose labels are live now; one still hidden (GRAPH outside CAM)
        // waits for a later frame.
        private static void FitPending()
        {
            bool any = false, left = false;
            for (int i = 0; i < _fits.Count; i++)
            {
                var f = _fits[i];
                if (f.Done || f.Cell == null || f.Text == null) continue;
                if (!f.Text.isActiveAndEnabled) { left = true; continue; }
                f.Text.ForceMeshUpdate();
                float raw = f.Text.GetPreferredValues(f.Text.text).x;
                // A font not loaded yet reads a few units for a whole word: keep the stand-in
                // width and measure again next frame rather than collapse the cell.
                if (raw < f.Text.text.Length * f.Text.fontSize * 0.25f) { left = true; continue; }
                float w = Mathf.Ceil(raw) + BtnPadX * 2f;
                if (f.Alts != null) foreach (var a in f.Alts) w = Mathf.Max(w, FitW(f.Text, a));
                f.Cell.sizeDelta = new Vector2(w, CtrlH);
                f.Done = true;
                any = true;
            }
            if (any) { Row(_tabBar); Row(_modeCluster); }
            _fitsPending = left;
            if (any && !_fitLogged)
            {
                _fitLogged = true;
                var sb = new System.Text.StringBuilder("Header fit:");
                foreach (var f in _fits) if (f.Done) sb.Append(' ').Append(f.Text.text).Append('=').Append(f.Cell.sizeDelta.x.ToString("0"));
                SapphireLog.Log(sb.ToString());
            }
        }

        // A row's active children left to right, CtrlGap apart; the row takes their width.
        private static void Row(RectTransform row)
        {
            if (row == null) return;
            float x = 0f;
            for (int i = 0; i < row.childCount; i++)
            {
                var c = row.GetChild(i) as RectTransform;
                if (c == null || !c.gameObject.activeSelf) continue;
                c.anchoredPosition = new Vector2(x, 0f);
                x += c.sizeDelta.x + CtrlGap;
            }
            row.sizeDelta = new Vector2(Mathf.Max(0f, x - CtrlGap), CtrlH);
        }

        /* Three groups: playback and its readout from the left edge; the mode tabs and the
           strip's view buttons centred; pitch and the mode chips from the right edge (laid out
           there by the cluster and EditorPitch). The middle slides off centre before it would
           crowd a side, and when the three don't fit (a large overlay scale) the whole header
           scales down until they do. */
        private static void LayoutHeader()
        {
            if (_headContent == null) return;
            if (_fitsPending) FitPending();
            float x = HeadPad;
            if (_transportOn)
            {
                // The readout rides with the transport it reports on, in a fixed column so the
                // tabs never shift as it ticks.
                x += CtrlH * 2f + CtrlGap + GroupGap;
                if (_clockText != null && _bpmText != null)
                {
                    Put(_clockText.rectTransform, x);
                    Put(_bpmText.rectTransform, x);
                }
                x += ClockW;
            }
            float leftW = x + GroupGap;
            float tabsW = _tabBar != null ? _tabBar.sizeDelta.x : 0f, viewW = 0f;
            if (_viewOn)
                for (int i = 0; i < _viewItems.Count; i++)
                {
                    var it = _viewItems[i];
                    if (it == null || !it.gameObject.activeSelf) continue;
                    viewW += (viewW > 0f ? CtrlGap : 0f) + it.sizeDelta.x;
                }
            float midW = tabsW + (tabsW > 0f && viewW > 0f ? GroupGap : 0f) + viewW;
            float rightW = HeadRightUsed + EditorPitch.HeadW + GroupGap;
            float cw = _headRect.rect.width;
            float s = Mathf.Clamp(cw / (leftW + midW + rightW), 0.5f, 1f);
            float fullW = cw / s;
            x = Mathf.Clamp((fullW - midW) * 0.5f, leftW, Mathf.Max(leftW, fullW - rightW - midW));
            if (_tabBar != null) { Put(_tabBar, x); x += tabsW + (viewW > 0f ? GroupGap : 0f); }
            if (_viewOn)
                for (int i = 0; i < _viewItems.Count; i++)
                {
                    var it = _viewItems[i];
                    if (it == null || !it.gameObject.activeSelf) continue;
                    Put(it, x);
                    x += it.sizeDelta.x + CtrlGap;
                }
            var size = new Vector2(cw / s, HeadH / s);
            if (!Mathf.Approximately(s, _headScale) || (_headContent.sizeDelta - size).sqrMagnitude > 0.25f)
            {
                _headScale = s;
                _headContent.localScale = new Vector3(s, s, 1f);
                _headContent.sizeDelta = size;
            }
        }

        private static void Put(RectTransform r, float x)
        {
            if (!Mathf.Approximately(r.anchoredPosition.x, x)) r.anchoredPosition = new Vector2(x, r.anchoredPosition.y);
        }

        // Tweaks drops the game's corner icons while this is up — it duplicates them.
        /* activeInHierarchy, not activeSelf: turning the master switch off hides the strip's
           CANVAS and leaves the cluster's own flag true, so the corner-icon hiding keyed on this
           never reverted. */
        internal static bool ModeClusterVisible => _modeCluster != null && _modeCluster.gameObject.activeInHierarchy;

        private static void SlimHeader(bool slim)
        {
            if (_headBg == null) return;
            var col = slim ? Color.clear : UI.Theme.PanelGlass;
            if (_headBg.color != col) { _headBg.color = col; _headBg.raycastTarget = !slim; }
            if (_headLine != null && _headLine.activeSelf == slim) _headLine.SetActive(!slim);
            if (_tabBar != null && _tabBar.gameObject.activeSelf == slim) _tabBar.gameObject.SetActive(!slim);
        }

        private static void TickModeCluster(bool want)
        {
            if (_modeCluster == null || _headRect == null) return;
            if (_headRect.gameObject.activeSelf != want)
            {
                _headRect.gameObject.SetActive(want);
                if (!want) CloseDiffMenu();
            }
            if (want) UpdateModeCluster();
        }

        private static void UpdateModeCluster()
        {
            if (_modeCluster == null) return;
            if (_diffMenuGo != null && !_modeCluster.gameObject.activeInHierarchy) CloseDiffMenu();
            TickDiffMenu();
            // Flush on the strip's top edge (lane count changes its height); folding, the band
            // rests where the strip's bottom sits, clear of the game's bottom palette.
            bool dockOn = false;
            try { dockOn = MainClass.Settings != null && MainClass.Settings.EditorEventDock; } catch { }
            float y = Mathf.Max(BottomStripTop, dockOn ? 0f : BottomGap);
            if (!Mathf.Approximately(_headRect.anchoredPosition.y, y))
                _headRect.anchoredPosition = new Vector2(0f, y);
            LayoutHeader();

            var s = MainClass.Settings;
            bool pm = false;
            try { pm = s != null && s.PlayModeEnabled; } catch { }
            if (pm != _pmShown && _emBg != null)
            {
                _pmShown = pm;
                // Amber for PLAY: it is the mode where the level runs and edits are refused, so
                // it should not wear the same accent as every other lit control in the suite.
                _emBg.color = pm ? new Color(0.95f, 0.6f, 0.25f, 0.5f)
                                 : ChipLit;
                if (_emIcon != null) { _emIcon.sprite = UI.PanelKit.IconSprite(pm ? "mode_play" : "mode_edit"); _emIcon.enabled = _emIcon.sprite != null; }
            }

            int diff = -1;
            try { diff = (int)GCS.difficulty; } catch { }
            if (diff != _diffShown && _diffLabel != null)
            {
                _diffShown = diff;
                _diffLabel.text = Loc.T(diff == 0 ? "LENIENT" : diff == 2 ? "STRICT" : "NORMAL");
            }

            int rh = RenderScalePatches.HeightFor(RenderScalePatches.Setting);
            if (rh != _resShown && _resLabel != null)
            {
                _resShown = rh;
                _resLabel.text = rh + "p";
                var rbg = _resRect.GetComponent<RoundedRectGraphic>();
                if (rbg != null) rbg.color = rh < Screen.height ? ChipLit : UI.Theme.ButtonBg;
            }

            bool nf = false;
            // The editor's N shortcut flips scrController.noFail directly (NOT GCS.useNoFail),
            // so read the live controller when it exists.
            try
            {
                nf = GCS.useNoFail;
                var ctl = scrController.instance;
                if (ctl != null) nf = ctl.noFail;
            }
            catch { }
            if (nf != _nfShown && _nfBg != null)
            {
                _nfShown = nf;
                _nfBg.color = nf ? ChipLit : UI.Theme.ButtonBg;

            }

            bool auto = false;
            try { auto = RDC.auto; } catch { }
            if (auto != _autoShown && _autoBg != null)
            {
                _autoShown = auto;
                _autoBg.color = auto ? ChipLit : UI.Theme.ButtonBg;

            }

            bool hits = !Tweaks.HitsoundsMuted;
            if (hits != _hitShown && _hitBg != null)
            {
                _hitShown = hits;
                _hitBg.color = hits ? ChipLit
                                    : UI.Theme.ButtonBg;
                if (_hitIcon != null)
                {
                    _hitIcon.sprite = UI.PanelKit.IconSprite(hits ? "hits_on" : "hits_off");
                    _hitIcon.enabled = _hitIcon.sprite != null;
                    _hitIcon.color = UI.Theme.Text;
                }
            }
        }

        // A transport segment: a hover face inset in the shared plate, and the whole segment clickable.
        private static GameObject MakeSegment(RectTransform parent, string name, float x, float w,
            UnityEngine.Events.UnityAction onClick)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var r = (RectTransform)go.transform;
            r.anchorMin = r.anchorMax = new Vector2(0f, 0.5f);
            r.pivot = new Vector2(0f, 0.5f);
            r.anchoredPosition = new Vector2(x, 0f);
            r.sizeDelta = new Vector2(w, CtrlH);
            var hit = go.AddComponent<Image>();
            hit.color = Color.clear;
            hit.raycastTarget = true;
            var faceGo = new GameObject("Face", typeof(RectTransform));
            faceGo.transform.SetParent(go.transform, false);
            var fr = (RectTransform)faceGo.transform;
            fr.anchorMin = Vector2.zero; fr.anchorMax = Vector2.one;
            fr.offsetMin = new Vector2(2f, 2f); fr.offsetMax = new Vector2(-2f, -2f);
            var face = faceGo.AddComponent<RoundedRectGraphic>();
            face.Radius = Mathf.Max(2f, UI.Theme.Corner - 2f);
            face.color = Color.white;   // the tint below is the whole colour
            face.raycastTarget = false;
            var btn = go.AddComponent<Button>();
            btn.targetGraphic = face;
            var cb = btn.colors;
            cb.normalColor = Color.clear; cb.selectedColor = Color.clear; cb.disabledColor = Color.clear;
            cb.highlightedColor = UI.Theme.ButtonHover;
            cb.pressedColor = UI.Theme.PanelBorder;
            cb.colorMultiplier = 1f; cb.fadeDuration = 0.06f;
            btn.colors = cb;
            btn.onClick.AddListener(onClick);
            btn.onClick.AddListener(Deselect);
            return go;
        }

        private static UI.IconGraphic MakeIcon(Transform parent, UI.IconGraphic.Kind kind, float w, float h, float dx)
        {
            var go = new GameObject("Icon", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var r = (RectTransform)go.transform;
            r.anchorMin = r.anchorMax = new Vector2(0.5f, 0.5f);
            r.pivot = new Vector2(0.5f, 0.5f);
            r.anchoredPosition = new Vector2(dx, 0f);
            r.sizeDelta = new Vector2(w, h);
            var icon = go.AddComponent<UI.IconGraphic>();
            icon.Shape = kind;
            icon.color = UI.Theme.Text;
            icon.raycastTarget = false;
            return icon;
        }

        // uGUI keeps the clicked button SELECTED, and Space/Enter re-submits the selection
        // — with Space also being the autoplay-pause key, every chip re-toggled itself.
        private static void Deselect()
        {
            try
            {
                var es = UnityEngine.EventSystems.EventSystem.current;
                if (es != null) es.SetSelectedGameObject(null);
            }
            catch { }
        }

        private static TextMeshProUGUI MakeGlyph(Transform parent, string glyph, int size)
        {
            var go = new GameObject("Glyph", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var r = (RectTransform)go.transform;
            r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one;
            r.offsetMin = r.offsetMax = Vector2.zero;
            var t = go.AddComponent<TextMeshProUGUI>();
            t.font = UI.Theme.TmpFont;
            t.fontSize = size;
            t.alignment = TextAlignmentOptions.Center;
            t.raycastTarget = false;
            t.text = glyph;
            return t;
        }

        private static void ApplyTransportLayout(bool on)
        {
            _transportOn = on;
            if (_transportGo != null) _transportGo.SetActive(on);
        }

        private static void UpdateTransport(scnEditor ed, bool playing, int selSeq)
        {
            // Show pause bars only while the run actually advances; paused autoplay shows
            // ▶ again (click = resume).
            bool showPause = playing;
            if (playing)
            {
                try { var c = scrController.instance; if (c != null && c.paused) showPause = false; }
                catch { }
            }
            var want = showPause ? UI.IconGraphic.Kind.Pause : UI.IconGraphic.Kind.Play;
            if (_playIcon != null && _playIcon.Shape != want)
            {
                _playIcon.Shape = want;
                _playIcon.color = showPause ? UI.Theme.Accent : UI.Theme.Text;   // lit while it runs
            }

            if (_clockText == null) return;
            // The readout only changes ~1×/sec (clock = whole seconds, beat = int / 0.1), but the
            // strings were rebuilt EVERY frame — steady GC that reads as playback lag. Gate the
            // (allocating) build on a quantized signature; the conductor read below stays cheap.
            string txt = null, bpm = null;
            long sig;
            if (playing)
            {
                double elapsed = 0.0;
                float pitch = 1f;
                try
                {
                    var cond = scrConductor.instance;
                    if (cond != null)
                    {
                        elapsed = cond.songposition_minusi;
                        if (cond.song != null && cond.song.pitch > 0f) pitch = cond.song.pitch;
                    }
                }
                catch { }
                // The conductor keeps advancing after the last tile — freeze the readout
                // at the level's end instead of counting into the outro.
                if (_totalTime > 0.0 && elapsed > _totalTime) elapsed = _totalTime;
                double beat = BeatAtTime(elapsed) - _beatOffset;
                int bi = beat < 0 ? 0 : (int)beat;
                sig = 1L + (long)(int)(elapsed / pitch) * 1000003L + (long)bi * 131L + (long)(selSeq + 2) * 7L;
                if (sig != _transportSig)
                {
                    txt = FormatClock(elapsed / pitch) + " / " + FormatClock(_totalTime / pitch)
                        + "  ·  beat " + bi;
                    bpm = BpmLine(selSeq);
                }
            }
            else if (selSeq >= 0 && _beatPrefix != null && selSeq < _beatPrefix.Length)
            {
                double beat = _beatPrefix[selSeq] - _beatOffset;
                sig = 2000000000L + (long)System.Math.Round(beat * 10.0) * 131L + (long)(selSeq + 2) * 1000003L;
                if (sig != _transportSig)
                {
                    txt = string.Format(Loc.T("tile {0}"), selSeq) + "  ·  " + string.Format(Loc.T("beat {0}"), beat.ToString("0.#"));
                    bpm = BpmLine(selSeq);
                }
            }
            else
            {
                // Nothing selected: the level at a glance, where the readout used to go blank.
                int tiles = _beatPrefix != null ? Mathf.Max(0, _beatPrefix.Length - 1) : 0;
                sig = -2L - tiles * 1000003L - (long)(_totalTime * 10.0);
                if (sig != _transportSig)
                {
                    float lp = 1f;
                    try
                    {
                        var ld = scnGame.instance != null ? scnGame.instance.levelData : null;
                        if (ld != null && ld.pitch > 0) lp = ld.pitch / 100f;
                    }
                    catch { }
                    txt = "— / " + FormatClock(_totalTime / lp) + "  ·  " + string.Format(Loc.T("{0} tiles"), tiles);
                    bpm = _beatPrefix != null ? BpmLine(0) : "";
                }
            }
            _transportSig = sig;
            if (txt != null && _clockText.text != txt) _clockText.text = txt;
            if (bpm != null && _bpmText != null && _bpmText.text != bpm) _bpmText.text = bpm;
        }

        // While our transport is up, fade the game's bottom-left play cluster (parent of
        // its play button); restored when the toggle goes off or we leave the editor.
        private static void FadePlayCluster(scnEditor ed, bool fade)
        {
            try
            {
                if (!fade)
                {
                    if (_fadedPlayCluster != null)
                    {
                        _fadedPlayCluster.alpha = 1f;
                        _fadedPlayCluster.blocksRaycasts = true;
                        _fadedPlayCluster.interactable = true;
                        _fadedPlayCluster = null;
                    }
                    return;
                }
                // Fast path: once cached, just keep it faded — no per-frame transform walk + GetComponent.
                if (_fadedPlayCluster != null)
                {
                    if (_fadedPlayCluster.alpha != 0f) { _fadedPlayCluster.alpha = 0f; _fadedPlayCluster.blocksRaycasts = false; }
                    return;
                }
                var host = ed != null && ed.playPause != null ? ed.playPause.transform.parent : null;
                if (host == null) return;
                var cg = host.GetComponent<CanvasGroup>();
                if (cg == null) cg = host.gameObject.AddComponent<CanvasGroup>();
                // interactable stays true so proxied clicks through the group keep working.
                if (cg.alpha != 0f) { cg.alpha = 0f; cg.blocksRaycasts = false; }
                _fadedPlayCluster = cg;
            }
            catch { }
        }

        private static string FormatClock(double seconds)
        {
            if (seconds < 0.0) seconds = 0.0;
            int s = (int)seconds;
            return (s / 60) + ":" + (s % 60).ToString("00");
        }

        // The filter manager follows FILTER mode: it opens on entering it and closes on leaving.
        internal static void SetMode(int mode)
        {
            // Keep the strip as tall as the user has it; the rebuild refits the new mode's lanes.
            if (mode != TlMode && _stripRect != null)
            {
                if (_userStripH <= 0f) _userStripH = _stripRect.sizeDelta.y;
                _keepStripH = true;
            }
            TlMode = mode;
            if (!CamMode) { _camSel = null; _camSelDirty = true; _expandedLane = -1; }
            SyncCamButton();
            _tlSig = 0; _scanCooldown = 0; _viewDirty = true;
        }

        private static void SyncCamButton()
        {
            for (int i = 0; i < 4; i++)
            {
                if (_tabBg[i] == null) continue;
                bool on = i == TlMode;
                _tabBg[i].color = on ? UI.Theme.ButtonBg : Color.clear;
                _tabLbl[i].color = on ? UI.Theme.Text : UI.Theme.TextMuted;
                UI.UiAnim.Mark(_tabInd[i], on, ref _tabIndLast);
            }
            if (_graphBtnGo != null && _graphBtnGo.activeSelf != CamMode) _graphBtnGo.SetActive(CamMode);
            // (the GRAPH chip's open-state accent is synced per frame in Tick)
        }

        // No selection needed: opens on the timeline's current view (zoom tab by default).
        private static void BuildGraphButton(Transform parent)
        {
            var go = new GameObject("GraphBtn", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            _graphBtnGo = go;
            var r = (RectTransform)go.transform;
            r.anchorMin = r.anchorMax = new Vector2(0f, 0.5f);
            r.pivot = new Vector2(0f, 0.5f);
            _viewItems.Add(r);
            var bg = go.AddComponent<RoundedRectGraphic>();
            bg.Radius = UI.Theme.Corner;
            bg.color = UI.Theme.ButtonBg;
            bg.raycastTarget = true;
            _graphBtnBg = bg;
            UI.Theme.SuiteTint(go.AddComponent<Button>());   // hover only; ClickHandler acts
            var txtGo = new GameObject("Label", typeof(RectTransform));
            txtGo.transform.SetParent(go.transform, false);
            var tr = (RectTransform)txtGo.transform;
            tr.anchorMin = Vector2.zero; tr.anchorMax = Vector2.one;
            tr.offsetMin = tr.offsetMax = Vector2.zero;
            var t = txtGo.AddComponent<TextMeshProUGUI>();
            t.font = UI.Theme.TmpFont;
            t.fontSize = 12;
            t.color = UI.Theme.Text;
            t.alignment = TextAlignmentOptions.Center;
            t.raycastTarget = false;
            t.text = "GRAPH";
            Track(r, t);
            UI.ClickHandler.Attach(go, () => EditorGraph.Open(_camSel != null ? _camSelLane : 2));
            go.SetActive(false);
        }

        // Dragging the strip's top edge scales lane height; rebuilds throttled to whole
        // pixels so the texture isn't re-allocated every frame of the drag.
        /* Drag the boundary under a lane's LABEL to resize that lane alone. It lives in the
           label column rather than over the markers: the marker area is already the scrub and
           keyframe surface, and a grip there would eat clicks meant for events. */
        private class LaneGrip : MonoBehaviour,
            UnityEngine.EventSystems.IDragHandler, UnityEngine.EventSystems.IPointerDownHandler,
            UnityEngine.EventSystems.IPointerUpHandler, UnityEngine.EventSystems.IPointerEnterHandler,
            UnityEngine.EventSystems.IPointerExitHandler
        {
            public int Key;
            public Image Line;
            private float _acc;
            private int _lastRebuildFrame;
            private bool _hover, _down;

            // The line lights while hovered or dragged, with the vertical resize cursor.
            private void Paint() { if (Line != null) Line.color = _hover || _down ? UI.Theme.Accent : UI.Theme.PanelBorder; }
            public void OnPointerEnter(UnityEngine.EventSystems.PointerEventData e)
            { _hover = true; Paint(); UI.ResizeCursor.Enter(this, UI.ResizeCursor.Vertical); }
            public void OnPointerExit(UnityEngine.EventSystems.PointerEventData e)
            { _hover = false; Paint(); UI.ResizeCursor.Exit(this); }
            private void Update() => UI.ResizeCursor.Tick(this, UI.ResizeCursor.Vertical);
            private void OnDisable()
            {
                if (_down) _laneDragging = false;
                _hover = _down = false; Paint(); UI.ResizeCursor.Drop(this);
            }

            public void OnPointerDown(UnityEngine.EventSystems.PointerEventData e)
            {
                _acc = 0f; _lastRebuildFrame = 0; _laneDragging = true;
                _down = true; Paint(); UI.ResizeCursor.Begin(this);
            }

            public void OnDrag(UnityEngine.EventSystems.PointerEventData e)
            {
                var canvas = GetComponentInParent<Canvas>();
                float scale = canvas != null ? canvas.scaleFactor : 1f;
                _acc -= e.delta.y / Mathf.Max(0.01f, scale);   // the boundary moving DOWN grows it
                if (Mathf.Abs(_acc) < 1f) return;
                float step = Mathf.Round(_acc);
                _acc -= step;
                float cur;
                _laneExtra.TryGetValue(Key, out cur);
                _laneExtra[Key] = Mathf.Clamp(cur + step, -8f, 400f);
                // Growing stops at the strip's cap instead of squeezing the other lanes.
                float over = LanesTotalH() - LaneRoom();
                if (step > 0f && over > 0f) _laneExtra[Key] = Mathf.Max(cur, _laneExtra[Key] - over);
                _viewDirty = true;
                RefreshGeometryNow();
                // Same split as the strip grip: geometry every frame, the structure rebuild
                // (entry times, tempo map, lane sorts) on a cadence.
                if (Time.frameCount - _lastRebuildFrame >= 6)
                { _lastRebuildFrame = Time.frameCount; _tlSig = 0; _scanCooldown = 0; }
            }

            public void OnPointerUp(UnityEngine.EventSystems.PointerEventData e)
            {
                _laneDragging = false; _tlSig = 0; _scanCooldown = 0; _viewDirty = true;
                _down = false; Paint(); UI.ResizeCursor.End(this);
                if (_stripRect != null) _userStripH = _stripRect.sizeDelta.y;
            }
        }

        private class StripHeightGrip : MonoBehaviour,
            UnityEngine.EventSystems.IDragHandler, UnityEngine.EventSystems.IPointerDownHandler,
            UnityEngine.EventSystems.IPointerUpHandler
        {
            // Set on the fold button, which is a grip AND a button — fires only if the press
            // never turned into a real drag.
            public System.Action OnTap;
            // Read by the marker-texture allocator: a live height drag must not reallocate.
            internal static bool Dragging { get; private set; }
            private float _acc, _travel;
            private int _lastRebuildFrame;
            /* Over-pull past the lane-height limit folds the strip away, and past the same
               distance upward brings it back. Below the threshold nothing happens, so a drag
               that changes its mind just snaps back — the gesture is only committed at the end
               of the pull, never mid-way. */
            private const float FoldPull = 42f;
            private float _pull;

            public void OnPointerDown(UnityEngine.EventSystems.PointerEventData e)
            { _acc = 0f; _travel = 0f; _pull = 0f; _lastRebuildFrame = 0; Dragging = true; }

            // Committed: reset so one drag can't fold and unfold repeatedly.
            private void Fold(bool hidden)
            {
                _tlUserHidden = hidden;
                _pull = 0f; _acc = 0f;
                _viewDirty = true; _tlSig = 0; _scanCooldown = 0;
            }

            public void OnDrag(UnityEngine.EventSystems.PointerEventData e)
            {
                _travel += Mathf.Abs(e.delta.y);
                var canvas = GetComponentInParent<Canvas>();
                float scale = canvas != null ? canvas.scaleFactor : 1f;
                float dy = e.delta.y / Mathf.Max(0.01f, scale);
                if (_tlUserHidden)
                {
                    // Folded: pull the grip UP to bring the strip back.
                    _pull = dy > 0f ? _pull + dy : 0f;
                    if (_pull >= FoldPull) Fold(false);
                    return;
                }
                float min = KeyframeMode ? -18f : -6f; // never below readable
                /* Already at the floor and still pulling down: the lanes can't shrink further,
                   so spend the rest of the gesture on folding the strip away instead of
                   discarding it. Measured in RAW pointer pixels, not in height steps — a step is
                   laneCount pixels of drag, so on anything but an empty timeline the threshold
                   was unreachable. */
                if (dy < 0f && _laneHExtra <= min)
                {
                    _pull -= dy;
                    if (_pull >= FoldPull) { Fold(true); return; }
                }
                else if (dy > 0f) _pull = 0f;            // changed direction → no fold
                int laneCount = Mathf.Max(1, _lanes.Count);
                _acc += dy / laneCount;
                if (Mathf.Abs(_acc) < 1f) return;
                float step = Mathf.Round(_acc);
                _acc -= step;
                // The old +70 ceiling was arbitrary; the real limit is the screen, and a charter
                // working one dense lane wants it far taller than that.
                _laneHExtra = Mathf.Clamp(_laneHExtra + step, min, 400f);
                _viewDirty = true;
                // The visible part of a height change is geometry, and that is cheap — do it now
                // rather than on the rebuild's cadence.
                RefreshGeometryNow();
                /* Clearing _tlSig forces the full RebuildStructure — floor entry times, tempo
                   map, time-signature detection, per-lane sorts, lane-label respawn — none of
                   which depends on lane height; only the texture size and label placement do.
                   Doing that on every drag frame cost 10-30 ms per frame on a big level, so
                   the grip visibly froze. Refresh on a cadence while dragging; OnPointerUp
                   guarantees the exact final rebuild. */
                if (Time.frameCount - _lastRebuildFrame >= 6)
                {
                    _lastRebuildFrame = Time.frameCount;
                    _tlSig = 0; _scanCooldown = 0;
                }
            }

            public void OnPointerUp(UnityEngine.EventSystems.PointerEventData e)
            {
                Dragging = false;                 // the texture can size itself properly again
                _tlSig = 0; _scanCooldown = 0; _viewDirty = true;
                if (_stripRect != null && _travel >= 6f) _userStripH = _stripRect.sizeDelta.y;
                if (OnTap != null && _travel < 6f) OnTap();
            }
        }

        private static void MakeZoomButton(Transform parent, UI.IconGraphic.Kind kind, string tip, UnityEngine.Events.UnityAction onClick)
        {
            var go = new GameObject("Zoom" + kind, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var r = (RectTransform)go.transform;
            r.anchorMin = r.anchorMax = new Vector2(0f, 0.5f);
            r.pivot = new Vector2(0f, 0.5f);
            r.sizeDelta = new Vector2(CtrlH, CtrlH);
            _viewItems.Add(r);
            var bg = go.AddComponent<RoundedRectGraphic>();
            bg.Radius = UI.Theme.Corner;
            bg.color = UI.Theme.ButtonBg;
            bg.raycastTarget = true;
            var btn = go.AddComponent<Button>();
            btn.targetGraphic = bg;
            UI.Theme.SuiteTint(btn);
            btn.onClick.AddListener(onClick);
            btn.onClick.AddListener(Deselect);

            MakeIcon(go.transform, kind, 10f, 10f, 0f);
            UI.HoverTip.Attach(go, Loc.T(tip));
        }
    }
}
