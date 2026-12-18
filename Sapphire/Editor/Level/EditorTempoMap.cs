using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using Sapphire.UI;

namespace Sapphire
{
    /* The level's tempo map window (Audio window's Tempo button): build the map from the audio or
       the chart, edit its points, place a rit/accel over the selected tiles, re-time tiles to it.
       The map lives on floor 0 (TempoMapStore); every commit here is one undo step. */
    internal static class EditorTempoMap
    {
        private static readonly PanelKit K = new PanelKit("SapphireTempoMap", 906, 440f, focusable: true);
        private const int MaxRows = 200;
        private static readonly TempoShape[] RampShapes = { TempoShape.Linear, TempoShape.EaseIn, TempoShape.EaseOut };

        private static bool _open;
        private static long _sig = long.MinValue, _selSig = long.MinValue;
        private static string _status = "", _lastError;
        private static int _sel = -1;          // the point + adds after
        private static float _from, _to;
        private static int _shape;             // index in RampShapes
        private static bool _back;             // then back to old tempo

        internal static bool IsOpen => _open;
        internal static PanelKit Kit => K;
        internal static void SetOpen(bool v) { if (v != _open) { _open = v; _sig = long.MinValue; } }
        internal static void Open() => SetOpen(true);
        internal static void Close() => SetOpen(false);
        internal static void Toggle() => SetOpen(!_open);
        internal static bool TabAvailable()
        {
            var s = MainClass.Settings;
            if (s == null || !MainClass.EditorSuiteOn || !s.FeatTempoMap) return false;
            try { var ed = scnEditor.instance; return ed != null && !ed.playMode; } catch { return false; }
        }

        internal static void Tick()
        {
            try { TickInner(); }
            catch (Exception e)
            {
                string m = e.GetType().Name + ": " + e.Message;
                if (m != _lastError) { _lastError = m; SapphireLog.Log("TempoMap: " + e); }
            }
        }

        private static void TickInner()
        {
            if (!_open || !TabAvailable()) { K.Show(false); return; }
            var ed = scnEditor.instance;
            var map = TempoMapStore.Get(ed);
            long ss = PanelKit.SelectionRange(out int a, out int b) ? a * 100003L + b : -1;
            if (ss != _selSig) { _selSig = ss; if (ss >= 0) DefaultRamp(ed, map, a); }
            long sig = 17;
            sig = sig * 31 + Mathf.RoundToInt(K.W);
            sig = sig * 31 + (map != null ? System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(map) : 0);
            sig = sig * 31 + TempoMapStore.Count(ed);
            sig = sig * 31 + ss;
            sig = sig * 31 + (MultitrackSwap.Active ? 1 : 0);
            sig = sig * 31 + (AudioMapReady() ? 1 : 0);
            if (K.SyncWidth()) _sig = long.MinValue;
            if (!K.Built || sig != _sig) { _sig = sig; Build(ed, map); }
            K.Show(true);
            if (K.DockSide == 0 && Input.GetKeyDown(KeyCode.Escape) && !ConfirmBox.OwnsKeys) { Close(); return; }
            K.TickScroll();
        }

        internal static void Dispose()
        {
            K.Dispose();
            _sig = _selSig = long.MinValue; _open = false; _status = ""; _sel = -1;
        }

        // ── build ────────────────────────────────────────────────────────────

        private static void Build(scnEditor ed, TempoMap map)
        {
            K.LblW = PanelKit.PaletteLblW;
            K.Scrollable = true;
            K.DefaultH = PanelKit.PaletteDefaultH;
            K.Rebuild(Loc.T("Tempo map"), Close, new Vector2(320f, -140f));
            ResizeHandle.AttachAll((RectTransform)K.PanelGo.transform, true, PanelKit.PaletteMinW, PanelKit.PaletteMinH);
            K.OnDragEnd = () => K.SnapDockOnDragEnd();

            var m = new ToolPalette.Tempo
            {
                Blocked = MultitrackSwap.Active ? Loc.T("The tempo map belongs to the main level. Leave the multitrack edit to use it.") : null,
                Audio = AudioMapReady(), Status = _status,
                From = _from, To = _to, Shape = _shape, Back = _back,
                SetRamp = (f, t) => { _from = f; _to = t; },
                SetShape = v => _shape = v,
                SetBack = v => _back = v,
                FromAudio = () => { if (AudioMapReady()) Replace(AudioMap, "audio"); else Say(Loc.T("Run the audio analysis first")); },
                FromChart = () => Replace(ChartMap, "chart"),
                Clear = () =>
                {
                    if (TempoMapStore.Get(ed) == null) return;
                    ConfirmBox.Ask(Loc.T("Remove the tempo map?"), Loc.T("Remove"), () => Commit(null, Loc.T("Map removed")));
                },
                Add = () => AddPoint(ed), Ramp = AddRamp, ApplySelection = ApplySelection, ApplyWhole = ApplyWhole,
            };
            int count = TempoMapStore.Count(ed);
            if (count > 1) m.Warning = string.Format(Loc.T("{0} tempo maps in this level; using the first"), count);
            if (map != null)
            {
                m.Points = new List<ToolPalette.TempoPoint>();
                m.Total = map.Points.Count;
                for (int i = 0; i < Math.Min(map.Points.Count, MaxRows); i++)
                {
                    int idx = i;
                    var p = map.Points[i];
                    m.Points.Add(new ToolPalette.TempoPoint
                    {
                        Clock = Clock(p.Time), Time = p.Time.ToString("0.###"), Bpm = p.Bpm.ToString("0.###"),
                        Shape = (int)p.Shape, Selected = idx == _sel,
                        Select = () => { _sel = idx; _sig = long.MinValue; },
                        Remove = () => DeletePoint(idx),
                        SetTime = v => { if (ParseTime(v, out double t)) EditPoint(idx, q => new TempoPoint(t, q.Bpm, q.Shape)); },
                        SetBpm = v =>
                        {
                            if (ExprEval.TryParseDouble(v, out double bpm) && bpm > 0) EditPoint(idx, q => new TempoPoint(q.Time, bpm, q.Shape));
                        },
                        SetShape = v => EditPoint(idx, q => new TempoPoint(q.Time, q.Bpm, (TempoShape)v)),
                    });
                }
            }
            float y = K.Tools(() => _sig = long.MinValue, Say).TempoMap(-34f, m,
                (cell, options, current, pick) => EditorDropdown.Open(cell, options, current, pick), HoverTip.Attach);
            K.SetHeight(y);
        }

        // ── edits (each one undo step) ───────────────────────────────────────

        private static void Say(string s) { _status = s; _sig = long.MinValue; }

        // Button and confirm actions run outside Tick's guard: log a throw and say so.
        private static void Safe(Action act)
        {
            try { act(); }
            catch (Exception e) { SapphireLog.Log("TempoMap: " + e); Say(Loc.T("Failed (see SapphireLog)")); }
        }

        private static void Commit(TempoMap m, string status) => Safe(() =>
        {
            var ed = scnEditor.instance;
            if (ed == null) return;
            using (new SaveStateScope(ed))
            {
                TempoMapStore.Set(ed, m);
                try { ed.ApplyEventsToFloors(); } catch { }
            }
            Say(status ?? "");
        });

        private static void Replace(Func<scnEditor, TempoMap> build, string what)
        {
            var ed = scnEditor.instance;
            if (ed == null) return;
            Action go = () => Safe(() =>
            {
                var m = build(ed);
                if (m == null || m.Points.Count == 0) { Say(Loc.T("Nothing to build from")); return; }
                Commit(m, string.Format(Loc.T("Map built: {0} points"), m.Points.Count));
            });
            if (TempoMapStore.Get(ed) == null) go();
            else ConfirmBox.Ask(Loc.T("Replace the tempo map?"), Loc.T("Replace"), go);
        }

        private static void EditPoint(int i, Func<TempoPoint, TempoPoint> change)
        {
            var cur = TempoMapStore.Get(scnEditor.instance);
            if (cur == null || i < 0 || i >= cur.Points.Count) return;
            var m = cur.Clone();
            m.Points[i] = change(m.Points[i]);
            m.Sort();
            Commit(m, null);
        }

        private static void DeletePoint(int i)
        {
            var cur = TempoMapStore.Get(scnEditor.instance);
            if (cur == null || i < 0 || i >= cur.Points.Count) return;
            var m = cur.Clone();
            m.Points.RemoveAt(i);
            if (_sel >= m.Points.Count) _sel = m.Points.Count - 1;
            Commit(m.Points.Count > 0 ? m : null, null);
        }

        // After the picked point: halfway to the next one (on the line, keeping the shape), or four
        // beats past the last. With no map: at the first selected tile, at the chart's tempo there.
        private static void AddPoint(scnEditor ed)
        {
            var cur = TempoMapStore.Get(ed);
            TempoMap m;
            if (cur == null)
            {
                if (!ChartAt(ed, PanelKit.SelectionRange(out int a, out _) ? Math.Max(1, a) : 1, out double t, out double bpm)) return;
                m = new TempoMap();
                m.Points.Add(new TempoPoint(t, Math.Round(bpm, 3), TempoShape.Jump));
                _sel = 0;
            }
            else
            {
                m = cur.Clone();
                int k = _sel >= 0 && _sel < m.Points.Count ? _sel : m.Points.Count - 1;
                var p = m.Points[k];
                double t = k + 1 < m.Points.Count ? (p.Time + m.Points[k + 1].Time) * 0.5 : p.Time + 4 * 60.0 / p.Bpm;
                m.AddOnLine(t);
                _sel = k + 1;
            }
            Commit(m, null);
        }

        private static void DefaultRamp(scnEditor ed, TempoMap map, int a)
        {
            if (!ChartAt(ed, Math.Max(1, a), out double t, out double lit)) return;
            double b = map != null ? map.BpmAt(t) : lit;
            _from = _to = (float)Math.Round(b, 2);
        }

        /* A rit/accel from the first selected tile's hit (From) to the last one's (To), its length
           solved from the beats between them; then the tiles re-timed to it: to the next later map
           point (or the chart end) when it stays at To, over the selection only when it goes back. */
        private static void AddRamp() => Safe(() =>
        {
            var ed = scnEditor.instance;
            if (ed == null) return;
            if (!PanelKit.SelectionRange(out int a, out int b) || Math.Max(1, a) >= b) { Say(Loc.T("Select at least two tiles")); return; }
            a = Math.Max(1, a);
            if (!(_from > 0f) || !(_to > 0f)) { Say(Loc.T("check the value")); return; }
            var cur = TempoMapStore.Get(ed);
            var m = cur != null ? cur.Clone() : ChartMap(ed);
            if (m == null || !TempoMapApply.Measure(ed, m, a, b, out double tA, out double beats)) { Say(Loc.T("Nothing to apply")); return; }
            var shape = RampShapes[Mathf.Clamp(_shape, 0, RampShapes.Length - 1)];
            double end = tA + TempoMap.RampSeconds(beats, _from, _to, shape);
            int last = _back ? b : TileBefore(m, end);
            m.PlaceRamp(tA, beats, _from, _to, shape, _back);
            string applied;
            using (new SaveStateScope(ed))
            {
                TempoMapStore.Set(ed, m);
                applied = TempoMapApply.Apply(ed, m, a, Math.Max(a, last));
            }
            Say(Loc.T("Ramp placed") + " · " + applied);
        });

        // The tile before the first map point after `end` (old timing), or the chart's last tile.
        private static int TileBefore(TempoMap m, double end)
        {
            var fl = ADOBase.lm.listFloors;
            double next = double.NaN;
            foreach (var p in m.Points) if (p.Time > end + 1e-6) { next = p.Time; break; }
            if (double.IsNaN(next)) return fl.Count - 1;
            double shift = AudioAnalysis.SongShift(scnEditor.instance.levelData);
            for (int i = 1; i < fl.Count; i++) if (fl[i].entryTime + shift >= next - 1e-6) return i - 1;
            return fl.Count - 1;
        }

        private static void ApplySelection()
        {
            var ed = scnEditor.instance;
            var map = TempoMapStore.Get(ed);
            if (map == null) { Say(Loc.T("No tempo map")); return; }
            if (!PanelKit.SelectionRange(out int a, out int b)) { Say(Loc.T("Nothing selected")); return; }
            Say(TempoMapApply.Apply(ed, map, a, b));
        }

        private static void ApplyWhole()
        {
            var ed = scnEditor.instance;
            var map = TempoMapStore.Get(ed);
            if (map == null) { Say(Loc.T("No tempo map")); return; }
            ConfirmBox.Ask(Loc.T("Re-time the whole chart to the tempo map?"), Loc.T("Apply"),
                () => Say(TempoMapApply.Apply(ed, map, 1, ADOBase.lm.listFloors.Count - 1)), false);
        }

        // ── sources ──────────────────────────────────────────────────────────

        private static bool AudioMapReady()
        {
            var r = AudioAnalysis.Get();
            return r != null && r.Curve != null && r.Curve.Length > 0;
        }

        private static bool Chart(scnEditor ed, out double[] t, out double[] secs, out double[] lit, out int[] seg)
        {
            t = null;
            var lm = ADOBase.lm;
            lm.CalculateFloorEntryTimes();
            if (!Tweaks.LiteralBase(lm.listFloors, ed.levelData.bpm, out _, out secs, out lit, out seg)) return false;
            double shift = AudioAnalysis.SongShift(ed.levelData);
            t = new double[lm.listFloors.Count];
            for (int i = 0; i < t.Length; i++) t[i] = lm.listFloors[i].entryTime + shift;
            return true;
        }

        private static bool ChartAt(scnEditor ed, int i, out double t, out double lit)
        {
            t = lit = 0;
            if (!Chart(ed, out var ts, out _, out var l, out _) || ts.Length == 0) return false;
            i = Mathf.Clamp(i, 0, ts.Length - 1);
            t = ts[i]; lit = l[i];
            return true;
        }

        // Ramps read on the literal base, so their From/To are in the same units as the bases.
        private static TempoMap ChartMap(scnEditor ed)
        {
            if (!Chart(ed, out var t, out var secs, out var lit, out var seg)) return null;
            var m = TempoMapBuild.FromChart(t, lit, BaseTempo.Ramps(secs, lit, seg));
            return m.Points.Count > 0 ? m : null;
        }

        // Curve point k sits at the centre of its window: CurveWindowSec/2 + k·CurveStepSec.
        private static bool Curve(scnEditor ed, out double[] ct, out double[] cb, out double oct)
        {
            ct = cb = null; oct = 1;
            var r = AudioAnalysis.Get();
            if (r == null || r.Curve == null || !Chart(ed, out var t, out _, out var lit, out _)) return false;
            int n = r.Curve.Length;
            ct = new double[n]; cb = new double[n];
            for (int k = 0; k < n; k++)
            {
                ct[k] = AudioAnalysis.CurveWindowSec * 0.5 + k * AudioAnalysis.CurveStepSec;
                cb[k] = r.Curve[k];
            }
            oct = TempoMapBuild.OctaveFor(ct, cb, t, lit);
            return true;
        }

        private static TempoMap AudioMap(scnEditor ed) => Curve(ed, out var ct, out var cb, out var oct) ? TempoMapBuild.FromCurve(ct, cb, oct) : null;

        // The factor From audio puts the curve in the chart's octave with (1 without a curve).
        internal static double AudioOctave(scnEditor ed) => Curve(ed, out _, out _, out var oct) ? oct : 1;

        // ── text ─────────────────────────────────────────────────────────────

        private static string Clock(double t)
        {
            bool neg = t < 0;
            t = Math.Abs(t);
            int m = (int)(t / 60);
            return (neg ? "-" : "") + string.Format("{0}:{1:00.000}", m, t - m * 60);
        }

        // Seconds, or m:ss.mmm.
        private static bool ParseTime(string s, out double t)
        {
            t = 0;
            if (string.IsNullOrEmpty(s)) return false;
            int c = s.IndexOf(':');
            if (c < 0) return ExprEval.TryParseDouble(s, out t);
            if (!int.TryParse(s.Substring(0, c).Trim(), out int m)) return false;
            if (!double.TryParse(s.Substring(c + 1).Trim(), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out double sec)) return false;
            t = m * 60 + sec;
            return true;
        }
    }
}
