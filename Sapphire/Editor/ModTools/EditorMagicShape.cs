using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TMPro;
using UnityEngine;
using Sapphire.UI;

namespace Sapphire
{
    /* Magic Shape panel (toolbar cell 8) — Sapphire-native front end for MagicShapeEngine.
       Tabs: MULTIPLY (retime selection to a BPM/multiplier, optional auto-twirls or angle
       reshape) · CREATE (sweep a tile range into an N-vertex magic circle, fake-floor
       preview) · ROTATE (offset tile angles across a range).
       Based on MagicShapeMultiply (tjwogud, cont. JofoDuh) and AdofaiMappingHelper
       (Sprout34), integrated with permission. */
    internal static class EditorMagicShape
    {
        private static readonly PanelKit K = new PanelKit("SapphireMagicShape", 943, PanelW, focusable: true) { EscCloses = true };
        private static bool _open;
        private static string _status = "";
        private static TextMeshProUGUI _statusTmp;
        private static long _layoutSig = NoSig;
        private const long NoSig = long.MinValue;   // forces a rebuild; the fold below never produces it

        private static readonly ToolPalette.Shape Shape = new ToolPalette.Shape();
        private static int _tab;            // 0 multiply, 1 create, 2 rotate
        private static readonly ToolRun.SelWatch _sel = new ToolRun.SelWatch();

        internal static bool IsOpen => _open;
        internal static PanelKit Kit => K;
        internal static void SetOpen(bool v) { if (v != _open) Toggle(); }

        // fake-floor preview is live only while the CREATE tab is visible with Preview on
        internal static bool PreviewActive => _open && _tab == 1 && Shape.Preview && K.Visible;
        internal static bool Playing;       // set by Play/SwitchToEditMode patches
        private static bool _lastPreview;

        internal static void Toggle()
        {
            _open = !_open;
            _status = "";
            if (_open) _sel.Reset();   // Tick refills the ranges from the editor selection
            EditorToolbar.SyncMagicShapeHighlight();
        }

        internal static void Tick()
        {
            ToolRun.Tick();
            scnEditor ed = null;
            try { ed = scnEditor.instance; } catch { }
            bool want = _open && ed != null && !ed.playMode && MainClass.EditorSuiteOn
                       && MainClass.Settings != null && MainClass.Settings.FeatToolsMods;
            if (!want)
            {
                K.Show(false);
                SyncPreviewTransition(ed);
                return;
            }
            // Multiply's selection readout + Create/Rotate ranges follow the editor selection
            if (_sel.Poll(out int smin, out int smax))
            {
                if (smin != smax) { Shape.Start = Shape.RotateStart = smin; Shape.End = Shape.RotateEnd = smax; }
                _layoutSig = NoSig;
            }
            // Integer fold, not a string: `int + string` boxes each operand and the chain
            // compiles to string.Concat(object[]) — ~4 allocations every frame the panel is
            // open. (See EditorCopyPanel.LayoutSig.)
            long sig = 17;
            sig = sig * 31 + _tab;
            sig = sig * 31 + Shape.Mode;
            sig = sig * 31 + (Shape.Reshape ? 1 : 0);
            if (K.SyncWidth()) _layoutSig = NoSig;   // resized/docked → rows relayout
            if (!K.Built || sig != _layoutSig)
            {
                _layoutSig = sig;
                Build();
            }
            K.Show(true);
            if (UI.EscKey.Closes(K)) { Toggle(); return; }
            K.TickScroll();
            SyncPreviewTransition(ed);
        }

        internal static void Dispose()
        {
            K.Dispose();
            _statusTmp = null; _layoutSig = NoSig;
            ClearFakeFloors();
        }

        // fake floors are (re)built inside MakeLevel — entering/leaving preview needs one RemakePath
        private static void SyncPreviewTransition(scnEditor ed)
        {
            bool pv = PreviewActive;
            if (pv == _lastPreview) return;
            _lastPreview = pv;
            try { if (ed != null && !ed.playMode) ed.RemakePath(); } catch { }
        }

        // ── actions ─────────────────────────────────────────────────────────

        private static void DoMultiply(bool tryIt)
        {
            SelectionRange(out int min, out int max);
            SetStatus(ToolRun.Apply(Loc.T("Multiply"), min, max, () =>
            {
                Tuple<int, Dictionary<string, object>> result;
                {
                    MagicShapeEngine.TwirlDir? dir =
                        Shape.Twirl == 1 ? MagicShapeEngine.TwirlDir.None
                        : Shape.Twirl == 2 ? MagicShapeEngine.TwirlDir.Internal
                        : Shape.Twirl == 3 ? MagicShapeEngine.TwirlDir.External
                        : (MagicShapeEngine.TwirlDir?)null;
                    var writeAs = Shape.WriteAs == 0 ? MagicShapeEngine.MultiplyType.Bpm : MagicShapeEngine.MultiplyType.Multiplier;
                    var icon = Shape.Icon == 0 ? MagicShapeEngine.ShowEvent.SetSpeed : MagicShapeEngine.ShowEvent.Twirl;
                    if (Shape.Mode == 0)
                        result = MagicShapeEngine.MultiplyWithBPM(Shape.Bpm, writeAs, icon, dir);
                    else if (!Shape.Reshape)
                        result = MagicShapeEngine.MultiplyWithMultiplier(Shape.Multiplier, writeAs, icon, dir);
                    else
                        result = MagicShapeEngine.MultiplyWithAngle(Shape.Multiplier, Shape.Correction == 0 ? (int?)null : Shape.Correction - 2);
                }
                return result.Item1 == 1 ? null : ResultMessage(result);
            }, tryIt, SetStatus));
        }

        private static string ResultMessage(Tuple<int, Dictionary<string, object>> r)
        {
            switch (r.Item1)
            {
                case 1: return Loc.T("Applied");
                case -2: return Loc.T("Select at least two tiles");
                case -3:
                    var types = r.Item2["eventTypes"] as List<ADOFAI.LevelEventType>;
                    string names = string.Join(", ", types.Select(t =>
                    { try { return GameCompat.Str("editor." + t); } catch { return t.ToString(); } }).ToArray());
                    return string.Format(Loc.T("Range contains unsupported events: {0}"), names);
                case -4: return string.Format(Loc.T("Angle exceeds 360° at tile {0} — set Angle fix"), r.Item2["floor"]);
                case -5: return string.Format(Loc.T("Tile {0}: old levels need 15° multiples"), r.Item2["floor"]);
                default: return Loc.T("Multiply failed — see log");
            }
        }

        private static void DoCreate(bool tryIt)
        {
            if (ADOBase.lm.isOldLevel) { SetStatus(Loc.T("Needs a modern (mesh-floor) level")); return; }
            if (Shape.Vertices < 2) { SetStatus(Loc.T("Vertices must be at least 2")); return; }
            int len = ADOBase.lm.floorAngles.Length;
            int start = Mathf.Clamp(ResolveIdx(Shape.Start, len), 0, len);
            int end = Mathf.Clamp(ResolveIdx(Shape.End, len), 0, len);
            bool ok = false;
            string msg = ToolRun.Apply(Loc.T("Create"), start, end, () =>
            { MagicShapeEngine.CreateShape(start, end, Shape.Vertices, Shape.Inverse); ok = true; return null; }, tryIt, SetStatus);
            // Try too: left on, the ghosts redraw after the undo (and shift the real tiles), so the
            // reverted level looks exactly like the shape was made.
            if (ok)
            {
                Shape.Preview = false;
                _layoutSig = NoSig; // preview toggle tint refresh
            }
            SetStatus(msg);
        }

        private static void DoRotate(bool tryIt)
        {
            if (ADOBase.lm.isOldLevel) { SetStatus(Loc.T("Needs a modern (mesh-floor) level")); return; }
            int len = ADOBase.lm.floorAngles.Length;
            int start = Mathf.Clamp(ResolveIdx(Shape.RotateStart, len), 0, len);
            int end = Mathf.Clamp(ResolveIdx(Shape.RotateEnd, len), 0, len);
            SetStatus(ToolRun.Apply(Loc.T("Rotate"), start, end, () =>
            { MagicShapeEngine.Rotate(start, end, Shape.Degrees); return null; }, tryIt, SetStatus));
        }

        private static int ResolveIdx(int v, int len) => v < 0 ? len : v;

        private static bool SelectionRange(out int min, out int max) => PanelKit.SelectionRange(out min, out max);

        private static void Refresh() { _layoutSig = NoSig; }

        private static void SetStatus(string s)
        {
            _status = s ?? "";
            if (_statusTmp != null) _statusTmp.text = _status;
        }

        // ── UI ──────────────────────────────────────────────────────────────

        private const float MinW = PanelKit.PaletteMinW, MinH = PanelKit.PaletteMinH;
        private const float DefaultH = PanelKit.PaletteDefaultH, PanelW = PanelKit.PaletteW;
        private const float Pad = PanelKit.Pad, RowH = PanelKit.RowH, Gap = PanelKit.Gap;

        private static void Build()
        {
            K.LblW = PanelKit.PaletteLblW;
            // Vertical resize: the body scrolls, so a dragged height sticks instead of
            // SetHeight snapping the window back to the content on the next rebuild.
            K.Scrollable = true;
            K.DefaultH = DefaultH;
            K.Rebuild(Loc.T("Magic Shape"), Toggle, new Vector2(340f, -120f));
            ResizeHandle.AttachAll((RectTransform)K.PanelGo.transform, true, MinW, MinH);

            float y = K.Tools(Refresh, SetStatus).Magic(-34f, Shape, _tab,
                i => { _tab = i; _status = ""; Refresh(); }, DoMultiply, DoCreate, DoRotate);

            _statusTmp = K.Status(_status, y);
            y -= 32f;
            K.Footer("MagicShapeMultiply · tjwogud, JofoDuh  —  MappingHelper · Sprout34", y);
            y -= 16f;
            K.SetHeight(y);
        }

        // ── fake-floor preview (MagicShapeMultiply's, driven by panel state) ─

        internal static readonly List<scrFloor> FakeFloors = new List<scrFloor>();

        internal static void ClearFakeFloors()
        {
            foreach (var f in FakeFloors) if (f != null) UnityEngine.Object.DestroyImmediate(f.gameObject);
            FakeFloors.Clear();
        }

        internal static void OnMakeLevel()
        {
            ClearFakeFloors();
            if (scnEditor.instance == null || Playing || !PreviewActive) return;
            if (ADOBase.lm.isOldLevel) return;
            int len = ADOBase.lm.floorAngles.Length;
            int startIndex = Mathf.Clamp(ResolveIdx(Shape.Start, len), 0, len);
            int endIndex = Mathf.Clamp(ResolveIdx(Shape.End, len), 0, len);
            if (startIndex > endIndex) { int t = startIndex; startIndex = endIndex; endIndex = t; }
            int vertex = Math.Max(2, Shape.Vertices);
            int inverse = Shape.Inverse ? -1 : 1;

            GameObject fakeFloorHost = GameObject.Find("FakeFloors") ?? new GameObject("FakeFloors");
            scrFloor end = ADOBase.lm.listFloors[endIndex];

            // real tiles get re-stacked above so the ghost copies draw underneath
            int order = 100 + ADOBase.lm.listFloors.Count + (endIndex - startIndex + 1) * (vertex - 1);
            for (int i = 0; i <= endIndex; i++)
            {
                ADOBase.lm.listFloors[i].SetSortingOrder(order * 5);
                order--;
            }

            Vector3 vector = end.transform.position;
            scrFloor prev = end;
            double angle;

            for (int i = 1; i < vertex; i++)
                for (int j = startIndex; j <= endIndex; j++)
                {
                    float n = j == 0 ? 0 : ADOBase.lm.listFloors[j].floatDirection;
                    angle = n == 999 ? prev.entryangle : ((-n + 90 + (360f / vertex * i * inverse)) * Mathf.PI / 180);

                    prev.exitangle = angle;
                    vector += scrMisc.getVectorFromAngle(angle, scrController.instance.tileSize);

                    GameObject obj = UnityEngine.Object.Instantiate(ADOBase.lm.meshFloor, vector, Quaternion.identity);
                    obj.name = "FakeFloor (copy of #" + j + ")";
                    obj.transform.parent = fakeFloorHost.transform;
                    scrFloor floor = obj.GetComponent<scrFloor>();
                    floor.entryangle = (angle + Mathf.PI) % (Mathf.PI * 2);
                    prev.nextfloor = floor;
                    prev.midSpin = n == 999;
                    prev.UpdateAngle();
                    prev = floor;

                    floor.floorRenderer.color = new Color(1, 1, 1, 0.5f);
                    floor.editorNumText.letterText.gameObject.SetActive(false);
                    floor.SetSortingOrder(order * 5);
                    order--;
                    FakeFloors.Add(floor);
                }

            if (ADOBase.lm.listFloors.Count > endIndex + 1)
            {
                float n = ADOBase.lm.listFloors[endIndex + 1].floatDirection;
                angle = n == 999 ? prev.entryangle : ((-n + 90) * Mathf.PI / 180);
                prev.exitangle = angle;
                prev.nextfloor = end;
                prev.UpdateAngle();
                vector -= end.transform.position;
                prev.offsetPos = vector; // stashed for the post-ApplyEvents shift below
            }
        }

        internal static void OnApplyEventsToFloors()
        {
            if (scnEditor.instance == null || Playing || !PreviewActive || FakeFloors.Count == 0) return;
            if (ADOBase.lm.isOldLevel) return;
            int len = ADOBase.lm.floorAngles.Length;
            int startIndex = Mathf.Clamp(ResolveIdx(Shape.Start, len), 0, len);
            int endIndex = Mathf.Clamp(ResolveIdx(Shape.End, len), 0, len);
            int after = Mathf.Max(startIndex, endIndex) + 1;
            if (ADOBase.lm.listFloors.Count <= after) return;
            Vector3 vector = FakeFloors.Last().offsetPos;
            for (int i = after; i < ADOBase.lm.listFloors.Count; i++)
                ADOBase.lm.listFloors[i].transform.position += vector;
        }
    }

    // ── preview patches (attribute-applied via PatchAll) ────────────────────

    [HarmonyPatch(typeof(scrLevelMaker), "MakeLevel")]
    internal static class MagicShapeMakeLevelPatch
    {
        private static void Postfix()
        {
            try { EditorMagicShape.OnMakeLevel(); }
            catch (Exception ex) { SapphireLog.Log("MagicShape preview: " + ex.Message); }
        }
    }

    [HarmonyPatch(typeof(scnGame), "ApplyEventsToFloors",
        typeof(List<scrFloor>), typeof(ADOFAI.LevelData), typeof(scrLevelMaker), typeof(List<ADOFAI.LevelEvent>))]
    internal static class MagicShapeApplyEventsPatch
    {
        private static void Postfix()
        {
            try { EditorMagicShape.OnApplyEventsToFloors(); }
            catch (Exception ex) { SapphireLog.Log("MagicShape preview shift: " + ex.Message); }
        }
    }

    [HarmonyPatch(typeof(scnEditor), "Play")]
    internal static class MagicShapePlayPatch
    {
        private static void Prefix() { EditorMagicShape.Playing = true; }
    }

    [HarmonyPatch(typeof(scnEditor), "SwitchToEditMode")]
    internal static class MagicShapeEditModePatch
    {
        private static void Prefix() { EditorMagicShape.Playing = false; }
    }

    [HarmonyPatch(typeof(scnEditor), "Awake")]
    internal static class MagicShapeEditorAwakePatch
    {
        private static void Prefix() { EditorMagicShape.Playing = false; }
    }
}
