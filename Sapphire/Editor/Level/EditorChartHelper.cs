using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Sapphire.UI;

namespace Sapphire
{
    /* CHART HELPER — the song's onsets (AudioAnalysis.Onsets) against the chart, tile by tile.

         · TRANSCRIPTION: the onsets after the selected tile, with their note and where they fall
           on that tile's beat grid. Clicking one makes it the target below.
         · NEXT ANGLE: the charter angle that puts a new tile on the target onset. From the
           game's own timing, a tile is hit (charter/180 + extraBeats + 2·holdLength) beats after
           the one before it, a beat being 60/(bpm·speed) of that tile; solved for charter, then
           snapped to the coarsest common subdivision that still lands within ~12 ms. Place
           builds it through PseudoBuild, so it follows the anchor's spin as the angle pad does.
         · MISCHART CHECK: every tile's song time against the nearest PRECISE onset. A sliding
           median separates a stretch that sits off (a BPM or offset error) from one tile that
           does (a mis-set angle). Read-only: a finding only selects its tile.

       Tile song time = scrFloor.entryTime + AudioAnalysis.SongShift. The charter math is
       refused across a midspin (relative angles do not hold there) and for three or more
       planets (a beat is not 180° there). */
    internal static class EditorChartHelper
    {
        private static readonly PanelKit K = new PanelKit("SapphireChartHelper", 906, PanelW, focusable: true);
        private const float PanelW = 520f, HeaderH = 28f + Gap, RowStep = 18f;
        private const float Pad = PanelKit.Pad, RowH = PanelKit.RowH, Gap = PanelKit.Gap;
        private const string Owner = "ChartHelper";

        private static bool _open;
        private static Vector2 _size = new Vector2(PanelW, 460f);
        private static RectTransform _viewport, _content;
        private static float _scroll;
        private static bool _dirty = true;
        private static string _lastError;

        // What the content was built from; any change rebuilds it.
        private static AudioAnalysis.Result _res;
        private static int _sel = -1, _floorCount = -1;
        private static float _targetT = -1f;        // a clicked onset; <0 = the next one after the hit
        private static TMP_Text _statusTxt;

        internal static bool IsOpen => _open;
        internal static PanelKit Kit => K;
        internal static void SetOpen(bool v) { if (v) Open(); else Close(); }
        internal static void Open() { _open = true; _dirty = true; }
        internal static void Close() { _open = false; GhostPreview.Release(Owner); }
        internal static void Toggle() { if (_open) Close(); else Open(); }
        internal static bool TabAvailable()
        {
            if (MainClass.Settings == null || !MainClass.EditorSuiteOn) return false;
            try { var ed = scnEditor.instance; return ed != null && !ed.playMode; } catch { return false; }
        }

        // Ticked after EditorChartAnalysis; a throw here must not take the modules after it down.
        internal static void Tick()
        {
            try { TickInner(); }
            catch (Exception e)
            {
                string m = e.GetType().Name + ": " + e.Message;
                if (m != _lastError) { _lastError = m; SapphireLog.Log("ChartHelper: " + e); }
            }
        }

        private static void TickInner()
        {
            scnEditor ed = null;
            try { ed = scnEditor.instance; } catch { }
            bool inEditor = ed != null && !ed.playMode && MainClass.EditorSuiteOn;
            if (inEditor && Keybinds.Down(Bind.ChartHelper) && !Typing(ed) && !CtrlHeld()) Toggle();
            if (!_open || !inEditor) { GhostPreview.Release(Owner); K.Show(false); return; }
            if (!K.Built) { BuildShell(); _dirty = true; }

            var res = AudioAnalysis.Get();
            int sel = SelectedSeq(ed), fc = FloorCount();
            if (res != _res || sel != _sel || fc != _floorCount)
            {
                if (sel != _sel) _targetT = -1f;
                _res = res; _sel = sel; _floorCount = fc;
                _dirty = true;
            }
            if (_dirty) { _dirty = false; Compute(ed); BuildContent(); }
            if (_statusTxt != null && _res == null)
            {
                string s = AudioAnalysis.StatusNote ?? Loc.T("The song is not analysed yet.");
                if (_statusTxt.text != s) _statusTxt.text = s;
            }
            K.Show(true);
            if (K.DockSide == 0 && Input.GetKeyDown(KeyCode.Escape)) { Close(); return; }
            TickScroll();
            TickResize();
        }

        internal static void Dispose()
        {
            GhostPreview.Release(Owner);
            K.Dispose();
            _viewport = null; _content = null; _statusTxt = null; _res = null;
            _sel = -1; _floorCount = -1; _findings.Clear(); _checked = false;
            _open = false; _dirty = true;
        }

        // Same guards as the toolbar's hotkeys: never while typing, never under a Ctrl/Cmd chord.
        private static bool Typing(scnEditor ed)
        {
            try
            {
                if (ed.userIsEditingAnInputField) return true;
                var es = EventSystem.current;
                var go = es != null ? es.currentSelectedGameObject : null;
                return go != null && (go.GetComponent<TMP_InputField>() != null || go.GetComponent<InputField>() != null);
            }
            catch { return false; }
        }

        private static scnEditor Ed()
        {
            try { return scnEditor.instance; } catch { return null; }
        }

        // Click handlers run outside Tick's guard; a throw in one would be just as silent.
        private static void Safe(Action a)
        {
            try { a(); }
            catch (Exception e) { SapphireLog.Log("ChartHelper: " + e); }
        }

        private static bool CtrlHeld()
        {
            return Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)
                || Input.GetKey(KeyCode.LeftCommand) || Input.GetKey(KeyCode.RightCommand);
        }

        // seqID of the single selected tile, -2 for a multi-selection, -1 for none.
        private static int SelectedSeq(scnEditor ed)
        {
            try
            {
                var s = ed.selectedFloors;
                if (s == null || s.Count == 0) return -1;
                if (s.Count > 1) return -2;
                return s[0] != null ? s[0].seqID : -1;
            }
            catch { return -1; }
        }

        private static int FloorCount()
        {
            try { var lm = ADOBase.lm; return lm != null && lm.listFloors != null ? lm.listFloors.Count : 0; }
            catch { return 0; }
        }

        // ── the selected tile ────────────────────────────────────────────────

        private struct Row
        {
            public float T, DtMs, Beats, Angle, Strength;
            public string Note;
            public bool Precise;
        }

        private static readonly List<Row> _rows = new List<Row>();
        private static string _tileLine, _why;         // _why: why there is no suggestion
        private static bool _ok;
        private static float _raw, _snap, _snapGrid, _dtMs, _targetUsed;
        private static string _targetNote;

        /* Common subdivisions, coarsest first, as charter degrees: 1/2, 1/3, 1/4, 1/6, 1/8 and
           1/12 of a beat. The coarsest one within tolerance wins, so a near-straight tile reads
           as 180 rather than as 172.5 just because 172.5 is closer. */
        private static readonly float[] Grids = { 90f, 60f, 45f, 30f, 22.5f, 15f };

        private static void Compute(scnEditor ed)
        {
            _rows.Clear(); _ok = false; _why = null; _tileLine = null; _targetNote = null;
            GhostPreview.Release(Owner);
            var res = _res;
            if (res == null || res.Onsets == null) return;
            if (_sel == -2) { _why = Loc.T("Select a single tile."); return; }
            if (_sel < 0) { _why = Loc.T("Select a tile to chart from."); return; }

            var lm = ADOBase.lm;
            var ld = ed.levelData;
            if (lm == null || ld == null || ld.bpm <= 0f) return;
            lm.CalculateFloorEntryTimes();
            var floors = lm.listFloors;
            if (_sel >= floors.Count || floors[_sel] == null) return;
            var f = floors[_sel];

            double shift = AudioAnalysis.SongShift(ld);
            float hit = (float)(HitTime(f, ld) + shift);
            float cr = 60f / (ld.bpm * Mathf.Max(1e-4f, f.speed));
            float extra = f.extraBeats + 2f * f.holdLength;
            _tileLine = string.Format(CultureInfo.InvariantCulture, "#{0}   {1} {2}   ·   {3:0.##} BPM",
                _sel, Loc.T("hit at"), Clock(hit), ld.bpm * f.speed);

            // Transcription: what the song does from just before this tile to a few beats on.
            var on = res.Onsets;
            float span = Mathf.Clamp(8f * cr, 1.5f, 5f);
            for (int i = AudioOnsets.LowerBound(on, hit - 0.25f); i < on.Length && on[i].Time <= hit + span && _rows.Count < 32; i++)
            {
                float dt = on[i].Time - hit;
                _rows.Add(new Row
                {
                    T = on[i].Time, DtMs = dt * 1000f, Beats = dt / cr,
                    Angle = 180f * (dt / cr - extra), Strength = on[i].Strength,
                    Note = AudioOnsets.NoteName(on[i].Hz), Precise = on[i].Precise,
                });
            }

            bool midspin = f.midSpin || (f.prevfloor != null && f.prevfloor.midSpin);
            if (midspin) { _why = Loc.T("Midspin here — relative angles do not apply. Select a tile past it."); return; }
            if (f.numPlanets > 2) { _why = Loc.T("Three or more planets — a beat is not 180° here."); return; }

            int k = -1;
            if (_targetT >= 0f) k = AudioAnalysis.NearestOnset(on, _targetT, 0.002f, false);
            if (k < 0)
            {
                _targetT = -1f;
                k = AudioOnsets.LowerBound(on, hit + 0.03f);   // past the tile's own attack
                if (k >= on.Length) { _why = Loc.T("No onset after this tile."); return; }
            }
            _targetUsed = on[k].Time;
            _dtMs = (on[k].Time - hit) * 1000f;
            _targetNote = AudioOnsets.NoteName(on[k].Hz);
            _raw = 180f * ((on[k].Time - hit) / cr - extra);
            if (_raw <= 0f) { _why = Loc.T("This tile's pause or hold already runs past that onset."); return; }
            if (_raw > 360f)
            {
                _why = string.Format(Loc.T("{0:0.##} beats away — more than one tile can span; add a pause or a tile between."),
                    _raw / 180f);
                return;
            }
            float tolDeg = Mathf.Clamp(180f * 0.012f / cr, 1f, 6f);
            _snap = Snap(_raw, tolDeg, out _snapGrid);
            _ok = true;
            if (PseudoBuild.HasAnchor(ed))
                GhostPreview.Show(Owner, ed, GhostPreview.AnchorSeq(ed), new[] { new GhostStep(_snap, false) });
        }

        /* When the tile is struck, in chart time. Floor 0 is never struck: the game counts the
           first tile's travel from (countdown − 1) beats in (CalculateFloorEntryTimes). */
        private static double HitTime(scrFloor f, ADOFAI.LevelData ld)
        {
            if (f.seqID > 0) return f.entryTime;
            var c = scrConductor.instance;
            float ticks = c != null ? c.adjustedCountdownTicks : ld.countdownTicks;
            return (ticks - 1f) * 60.0 / ld.bpm;
        }

        internal static float Snap(float raw, float tolDeg, out float grid)
        {
            for (int i = 0; i < Grids.Length; i++)
            {
                float g = Grids[i];
                float s = Mathf.Round(raw / g) * g;
                if (s > 0f && s <= 360f && Mathf.Abs(s - raw) <= tolDeg) { grid = g; return s; }
            }
            grid = 0f;
            return Mathf.Round(raw * 10f) / 10f;
        }

        private static void Place(scnEditor ed)
        {
            if (!_ok || ed == null) return;
            if (!PseudoBuild.HasAnchor(ed)) return;
            GhostPreview.Release(Owner);
            PseudoBuild.Build(ed, new[] { new PseudoStep(_snap) }, new PseudoContext { Fixed = false, RepeatN = 1 });
            _dirty = true;
        }

        // ── mischart check ───────────────────────────────────────────────────

        private struct Finding
        {
            public int Floor, ToFloor;     // ToFloor > Floor for a sustained stretch
            public float Time, Ms, LocalMs;
            public int Count;
        }

        private static readonly List<Finding> _findings = new List<Finding>();
        private static bool _checked;
        private static string _checkLine, _checkHint;
        private const int MedianHalf = 8, MinRun = 4;

        private static float Tolerance()
        {
            var s = MainClass.Settings;
            return s != null ? Mathf.Clamp(s.ChartCheckToleranceMs, 0.5f, 100f) : 5f;
        }

        private static void RunCheck(scnEditor ed)
        {
            _findings.Clear(); _checkLine = null; _checkHint = null; _checked = true;
            var res = _res;
            var lm = ADOBase.lm;
            var ld = ed != null ? ed.levelData : null;
            if (res == null || res.Onsets == null || lm == null || ld == null) { _checkLine = Loc.T("The song is not analysed yet."); return; }
            lm.CalculateFloorEntryTimes();
            var floors = lm.listFloors;
            double shift = AudioAnalysis.SongShift(ld);

            // One entry per distinct strike: a midspin shares its time with the tile before it.
            var seqs = new List<int>();
            var times = new List<float>();
            double last = double.NegativeInfinity;
            for (int k = 1; k < floors.Count; k++)
            {
                if (floors[k] == null) continue;
                double t = floors[k].entryTime + shift;
                if (t - last < 0.001) continue;
                last = t;
                if (t < 0.0 || t > res.Length) continue;
                seqs.Add(k); times.Add((float)t);
            }

            var on = res.Onsets;
            var mSeq = new List<int>();
            var mT = new List<float>();
            var mR = new List<float>();
            for (int j = 0; j < times.Count; j++)
            {
                float gap = Mathf.Min(j > 0 ? times[j] - times[j - 1] : 1f, j + 1 < times.Count ? times[j + 1] - times[j] : 1f);
                float win = Mathf.Min(0.12f, 0.45f * gap);
                int k = AudioAnalysis.NearestOnset(on, times[j], win, true);
                if (k < 0) continue;
                mSeq.Add(seqs[j]); mT.Add(times[j]); mR.Add((times[j] - on[k].Time) * 1000f);
            }
            int n = mR.Count;
            if (n == 0) { _checkLine = Loc.T("No tile lines up with a precise onset."); return; }

            float tol = Tolerance();
            var local = new float[n];
            var win2 = new List<float>(MedianHalf * 2 + 1);
            for (int j = 0; j < n; j++)
            {
                win2.Clear();
                for (int q = Mathf.Max(0, j - MedianHalf); q <= Mathf.Min(n - 1, j + MedianHalf); q++) win2.Add(mR[q]);
                win2.Sort();
                local[j] = win2[win2.Count / 2];
            }
            var all = new List<float>(mR);
            all.Sort();
            float med = all[n / 2];

            // Sustained: a run of tiles whose local median sits past the tolerance on one side.
            int runStart = -1;
            for (int j = 0; j <= n; j++)
            {
                bool off = j < n && Mathf.Abs(local[j]) > tol;
                bool same = off && runStart >= 0 && Mathf.Sign(local[j]) == Mathf.Sign(local[runStart]);
                if (runStart >= 0 && !same)
                {
                    int len = j - runStart;
                    if (len >= MinRun)
                    {
                        var seg = new List<float>(len);
                        for (int q = runStart; q < j; q++) seg.Add(mR[q]);
                        seg.Sort();
                        _findings.Add(new Finding
                        {
                            Floor = mSeq[runStart], ToFloor = mSeq[j - 1], Time = mT[runStart],
                            Ms = seg[len / 2], Count = len,
                        });
                    }
                    runStart = -1;
                }
                if (off && runStart < 0) runStart = j;
            }
            // Isolated: one tile far from its own neighbourhood's median.
            float big = Mathf.Max(15f, 3f * tol);
            for (int j = 0; j < n; j++)
                if (Mathf.Abs(mR[j] - local[j]) >= big)
                    _findings.Add(new Finding { Floor = mSeq[j], ToFloor = mSeq[j], Time = mT[j], Ms = mR[j], LocalMs = local[j], Count = 1 });
            _findings.Sort((a, b) => a.Floor != b.Floor ? a.Floor.CompareTo(b.Floor) : b.ToFloor.CompareTo(a.ToFloor));

            _checkLine = string.Format(Loc.T("{0} of {1} tiles matched an onset · median {2:+0.0;-0.0;0.0} ms (+ = tile late)"),
                n, times.Count, med);
            if (Mathf.Abs(med) > tol)
                _checkHint = string.Format(Loc.T("The whole chart sits {0:+0;-0} ms off — check the offset."), med);
            else if (_findings.Count == 0)
                _checkHint = Loc.T("Nothing past the tolerance.");
        }

        private static void Jump(scnEditor ed, int seq)
        {
            try
            {
                var lm = ADOBase.lm;
                if (ed == null || lm == null || seq < 0 || seq >= lm.listFloors.Count) return;
                ed.SelectFloor(lm.listFloors[seq], true);
            }
            catch { }
        }

        // ── UI ───────────────────────────────────────────────────────────────

        private static void BuildShell()
        {
            K.Rebuild(Loc.T("Chart helper"), Close, new Vector2(330f, -140f));
            var panel = (RectTransform)K.PanelGo.transform;
            panel.sizeDelta = _size;
            ResizeHandle.AttachAll(panel, true, 400f, 260f);
            K.OnDragEnd = () => K.SnapDockOnDragEnd();

            var vpGo = new GameObject("View", typeof(RectTransform));
            vpGo.transform.SetParent(K.PanelGo.transform, false);
            _viewport = (RectTransform)vpGo.transform;
            _viewport.anchorMin = Vector2.zero; _viewport.anchorMax = Vector2.one;
            _viewport.offsetMin = new Vector2(Pad, 3f);
            _viewport.offsetMax = new Vector2(-Pad, -HeaderH);
            vpGo.AddComponent<RectMask2D>();
            var img = vpGo.AddComponent<Image>();
            img.color = new Color(0f, 0f, 0f, 0.01f);
            img.raycastTarget = true;

            var cGo = new GameObject("Content", typeof(RectTransform));
            cGo.transform.SetParent(vpGo.transform, false);
            _content = (RectTransform)cGo.transform;
            _content.anchorMin = new Vector2(0f, 1f); _content.anchorMax = new Vector2(1f, 1f);
            _content.pivot = new Vector2(0.5f, 1f);
            _content.anchoredPosition = new Vector2(0f, _scroll);
        }

        private static readonly Color Warn = new Color(1f, 0.55f, 0.5f, 1f);
        private static readonly Color Good = new Color(0.6f, 0.9f, 0.65f, 1f);

        private static void BuildContent()
        {
            if (_content == null) return;
            for (int i = _content.childCount - 1; i >= 0; i--)
                UnityEngine.Object.Destroy(_content.GetChild(i).gameObject);
            _statusTxt = null;

            float w = _size.x - Pad * 2f;
            float y = -2f;

            if (_res == null)
            {
                var go = EventRows.Label(_content, AudioAnalysis.StatusNote ?? Loc.T("The song is not analysed yet."),
                    0f, y, w, RowH, Theme.TextMuted);
                _statusTxt = go.GetComponentInChildren<TMP_Text>();
                y -= RowH + Gap;
                EventRows.Cell(_content, Loc.T("Analyse"), 0f, y, 120f, RowH, () => AudioAnalysis.Request(), true);
                y -= RowH + Gap;
                _content.sizeDelta = new Vector2(0f, -y + 6f);
                return;
            }

            // Next angle.
            Section(ref y, w, Loc.T("Next tile"));
            if (_tileLine != null) { EventRows.Label(_content, _tileLine, 0f, y, w, RowStep, Theme.Text); y -= RowStep; }
            if (_ok)
            {
                string tgt = string.Format(CultureInfo.InvariantCulture, "{0} +{1:0} ms {2}{3}", Loc.T("onset"), _dtMs,
                    _targetNote ?? "", _targetT >= 0f ? "  (" + Loc.T("picked") + ")" : "");
                EventRows.Label(_content, tgt, 0f, y, w, RowStep, Theme.TextMuted); y -= RowStep;
                string grid = _snapGrid > 0f ? string.Format(CultureInfo.InvariantCulture, "{0:0.###} {1}", _snap / 180f, Loc.T("beats"))
                                             : Loc.T("no clean subdivision");
                string ang = string.Format(CultureInfo.InvariantCulture, "{0} {1:0.0}°   →   {2} {3:0.#}°   ({4})",
                    Loc.T("raw"), _raw, Loc.T("snapped"), _snap, grid);
                EventRows.Label(_content, ang, 0f, y, w, RowStep, Good); y -= RowStep + Gap;
                float bx = 0f;
                EventRows.Cell(_content, string.Format(CultureInfo.InvariantCulture, "{0} {1:0.#}°", Loc.T("Place"), _snap),
                    bx, y, 120f, RowH, () => Safe(() => Place(Ed())), true);
                bx += 120f + Gap;
                if (_targetT >= 0f)
                {
                    EventRows.Cell(_content, Loc.T("Next onset"), bx, y, 110f, RowH, () => { _targetT = -1f; _dirty = true; }, true);
                    bx += 110f + Gap;
                }
                EventRows.Cell(_content, Loc.T("Refresh"), bx, y, 90f, RowH, () => { _dirty = true; }, true);
                y -= RowH + Gap;
            }
            else if (_why != null)
            {
                EventRows.Label(_content, _why, 0f, y, w, RowStep, Warn); y -= RowStep + Gap;
                EventRows.Cell(_content, Loc.T("Refresh"), 0f, y, 90f, RowH, () => { _dirty = true; }, true);
                y -= RowH + Gap;
            }

            // Transcription.
            if (_rows.Count > 0)
            {
                Section(ref y, w, Loc.T("Onsets after this tile"));
                EventRows.Label(_content, Loc.T("♩ on the beat · ♪ half beat · ~ timed from the FFT frame only"),
                    0f, y, w, RowStep, Theme.TextMuted);
                y -= RowStep;
                for (int i = 0; i < _rows.Count; i++)
                {
                    var r = _rows[i];
                    float t = r.T;
                    var bg = EventRows.Cell(_content, "", 0f, y, w, RowStep, () => { _targetT = t; _dirty = true; }, false);
                    if (_ok && Mathf.Abs(t - _targetUsed) < 1e-4f) bg.color = PanelKit.Tint(true);
                    float frac = r.Beats - Mathf.Round(r.Beats);
                    float half = r.Beats * 2f - Mathf.Round(r.Beats * 2f);
                    string mark = Mathf.Abs(frac) <= 0.06f ? "♩" : Mathf.Abs(half) <= 0.12f ? "♪" : "";
                    var col = r.Precise ? Theme.Text : Theme.TextMuted;
                    EventRows.Label(_content, mark, 4f, y, 16f, RowStep, Theme.Accent);
                    EventRows.Label(_content, (r.Precise ? "" : "~") + r.DtMs.ToString("+0;-0", CultureInfo.InvariantCulture) + " ms",
                        22f, y, 72f, RowStep, col);
                    EventRows.Label(_content, r.Beats.ToString("0.00", CultureInfo.InvariantCulture) + " b", 96f, y, 60f, RowStep, col);
                    EventRows.Label(_content, r.Angle > 0f ? r.Angle.ToString("0.0", CultureInfo.InvariantCulture) + "°" : "—",
                        158f, y, 64f, RowStep, col);
                    EventRows.Label(_content, r.Note, 226f, y, 44f, RowStep, col);
                    EventRows.Label(_content, new string('■', Mathf.Clamp(Mathf.RoundToInt(r.Strength * 3f), 1, 6)),
                        274f, y, 70f, RowStep, Theme.TextMuted);
                    y -= RowStep;
                }
                y -= Gap;
            }

            // Mischart check.
            Section(ref y, w, Loc.T("Mischart check"));
            EventRows.Label(_content, Loc.T("Tolerance (ms)"), 0f, y, 110f, RowH, Theme.TextMuted);
            EventRows.InputRow(_content, 112f, y, 64f, Tolerance().ToString("0.#", CultureInfo.InvariantCulture), v =>
            {
                float f;
                if (!float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out f)) return;
                var s = MainClass.Settings;
                if (s == null) return;
                s.ChartCheckToleranceMs = Mathf.Clamp(f, 0.5f, 100f);
                MainClass.SaveSettings();
                if (_checked) Safe(() => RunCheck(Ed()));
                _dirty = true;
            });
            EventRows.Cell(_content, Loc.T("Check chart"), 184f, y, 120f, RowH, () => { Safe(() => RunCheck(Ed())); _dirty = true; }, true);
            y -= RowH + Gap;
            if (_checked)
            {
                if (_checkLine != null) { EventRows.Label(_content, _checkLine, 0f, y, w, RowStep, Theme.Text); y -= RowStep; }
                if (_checkHint != null) { EventRows.Label(_content, _checkHint, 0f, y, w, RowStep, Theme.TextMuted); y -= RowStep; }
                int shown = 0;
                for (int i = 0; i < _findings.Count && shown < 300; i++, shown++)
                {
                    var fd = _findings[i];
                    string line = fd.ToFloor > fd.Floor
                        ? string.Format(CultureInfo.InvariantCulture, "#{0}–#{1}   {2}   {3} {4:+0.0;-0.0} ms   ({5} {6})",
                            fd.Floor, fd.ToFloor, Clock(fd.Time), Loc.T("stretch off by"), fd.Ms, fd.Count, Loc.T("tiles"))
                        : string.Format(CultureInfo.InvariantCulture, "#{0}   {1}   {2} {3:+0.0;-0.0} ms   ({4} {5:+0.0;-0.0})",
                            fd.Floor, Clock(fd.Time), Loc.T("tile off by"), fd.Ms, Loc.T("around it"), fd.LocalMs);
                    int seq = fd.Floor;
                    EventRows.Cell(_content, line, 0f, y, w, RowStep + 2f, () => Safe(() => Jump(Ed(), seq)), true, TextAnchor.MiddleLeft);
                    y -= RowStep + 4f;
                }
            }
            _content.sizeDelta = new Vector2(0f, -y + 6f);
            ClampScroll();
        }

        private static void Section(ref float y, float w, string title)
        {
            EventRows.Label(_content, title, 0f, y, w, RowStep, Theme.Accent);
            y -= RowStep + 2f;
        }

        private static string Clock(float t)
        {
            if (t < 0f) t = 0f;
            int m = (int)(t / 60f);
            return string.Format(CultureInfo.InvariantCulture, "{0}:{1:00.000}", m, t - m * 60);
        }

        // ── scroll / resize ──────────────────────────────────────────────────

        private static void TickScroll()
        {
            if (_viewport == null || _content == null) return;
            float wheel = MainClass.WheelY;
            if (Mathf.Abs(wheel) < 0.01f) return;
            if (!RectTransformUtility.RectangleContainsScreenPoint(_viewport, Input.mousePosition, null)) return;
            _scroll = Mathf.Clamp(_scroll + wheel * 60f, 0f,
                Mathf.Max(0f, _content.sizeDelta.y - _viewport.rect.height));
            _content.anchoredPosition = new Vector2(0f, _scroll);
        }

        private static void ClampScroll()
        {
            if (_viewport == null || _content == null) return;
            _scroll = Mathf.Clamp(_scroll, 0f, Mathf.Max(0f, _content.sizeDelta.y - _viewport.rect.height));
            _content.anchoredPosition = new Vector2(0f, _scroll);
        }

        private static void TickResize()
        {
            if (!K.Built) return;
            var r = (RectTransform)K.PanelGo.transform;
            if ((r.sizeDelta - _size).sqrMagnitude > 1f) { _size = r.sizeDelta; _dirty = true; }
        }
    }
}
