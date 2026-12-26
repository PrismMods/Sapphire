using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using Sapphire.UI;

namespace Sapphire
{
    /* Patterns panel (experimental) — front end for PatternEngine. Tabs:
       TRAIN  the captured events every N musical beats across a tile range
       RAMP   copies of one captured event with chosen fields interpolated start → end
       CAMERA zoom punch / rotation sway pulses (set + tween pairs) every N beats
       RETIME one SetSpeed per tile so a free-angle run keeps an even rhythm

       Templates come from the selected tile ("Capture"), so events are built with the game's
       own inspector first — there is no second event editor here. Lives on the panel rail
       only while Settings.FeatExperimental is on. */
    internal static class EditorPatterns
    {
        private static readonly PanelKit K = new PanelKit("SapphirePatterns", 944, PanelW, focusable: true) { EscCloses = true };
        private static bool _open, _selfChecked;
        private static string _status = "";
        private static TextMeshProUGUI _statusTmp;
        private static long _layoutSig = NoSig;
        private const long NoSig = long.MinValue;

        private static int _tab;                 // 0 train, 1 ramp, 2 camera, 3 retime
        private static int _first, _last = -1;   // -1 = end of level
        private static readonly List<ADOFAI.LevelEvent> _captured = new List<ADOFAI.LevelEvent>();
        private static int _capturedFrom = -1;
        private static readonly List<ADOFAI.LevelEvent> _group = new List<ADOFAI.LevelEvent>();   // the whole selection's, for Step
        private static int _groupLen = 1;

        private static float _every = 1f;
        private static int _rampIdx, _rampPlace, _rampCount = 8;   // place 0 one per tile, 1 all on first
        private static DG.Tweening.Ease _rampEase = DG.Tweening.Ease.Linear;
        private static readonly Dictionary<string, string> _rampEnd = new Dictionary<string, string>();
        private static int _rampMode;                               // 0 start to end, 1 step
        private static int _groups = 8;
        private static bool _onePiece = true;
        private static float _groupGap = 1f;
        private static readonly Dictionary<string, string> _step = new Dictionary<string, string>();   // "type.field"
        private static readonly ToolPalette.Pulse Pulse = new ToolPalette.Pulse();
        private static DG.Tweening.Ease _camEase = DG.Tweening.Ease.OutCubic;
        private static int _retimeMode, _retimeN = 4;               // 0 uniform 1/N, 1 fit

        internal static bool IsOpen => _open;
        internal static PanelKit Kit => K;
        internal static void SetOpen(bool v) { if (v != _open) Toggle(); }

        internal static bool TabAvailable()
        {
            var s = MainClass.Settings;
            return s != null && s.FeatExperimental && MainClass.EditorSuiteOn;
        }

        internal static void Toggle()
        {
            _open = !_open;
            _status = "";
            if (_open && PanelKit.SelectionRange(out int min, out int max)) { _first = min; _last = max; }
            _layoutSig = NoSig;
        }

        internal static void OpenTab(int tab)
        {
            if (!_open) Toggle();
            _tab = tab;
            if (PanelKit.SelectionRange(out int min, out int max)) { _first = min; _last = max; }
            _layoutSig = NoSig;
        }

        internal static void Tick()
        {
            scnEditor ed = null;
            try { ed = scnEditor.instance; } catch { }
            if (!_open || ed == null || ed.playMode || !TabAvailable()) { K.Show(false); return; }
            if (!_selfChecked) { _selfChecked = true; PatternEngine.SelfCheck(); }
            long sig = 17;
            sig = sig * 31 + _tab;
            sig = sig * 31 + _rampIdx;
            sig = sig * 31 + _rampPlace;
            sig = sig * 31 + _rampMode;
            sig = sig * 31 + _retimeMode;
            sig = sig * 31 + _captured.Count;
            if (K.SyncWidth()) _layoutSig = NoSig;
            if (!K.Built || sig != _layoutSig) { _layoutSig = sig; Build(); }
            K.Show(true);
            if (UI.EscKey.Closes(K)) { Toggle(); return; }
            K.TickScroll();
        }

        internal static void Dispose()
        {
            K.Dispose();
            _statusTmp = null; _layoutSig = NoSig;
            _captured.Clear(); _group.Clear(); _capturedFrom = -1;
        }

        private static void Refresh() { _layoutSig = NoSig; }

        private static void SetStatus(string s)
        {
            _status = s ?? "";
            if (_statusTmp != null) _statusTmp.text = _status;
        }

        // Inclusive tile range; -1 resolves to the last tile.
        private static bool Range(out int a, out int b)
        {
            int len = 0;
            try { len = ADOBase.lm.listFloors.Count; } catch { }
            a = Mathf.Clamp(_first, 0, Math.Max(0, len - 1));
            b = _last < 0 ? len - 1 : Mathf.Clamp(_last, 0, len - 1);
            return len > 0 && a <= b;
        }

        // ── capture ─────────────────────────────────────────────────────────

        // Everything on the first selected tile except twirls and speed — those are path
        // structure, and a train of them would rewrite the chart's geometry and timing.
        private static void Capture()
        {
            var ed = scnEditor.instance;
            if (ed == null || !PanelKit.SelectionRange(out int seq, out int last)) { SetStatus(Loc.T("Nothing selected")); return; }
            _captured.Clear(); _group.Clear(); _rampEnd.Clear(); _step.Clear(); _rampIdx = 0;
            foreach (var e in ed.events)
            {
                if (e == null || e.floor < seq || e.floor > last || e.eventType == ADOFAI.LevelEventType.Twirl
                    || e.eventType == ADOFAI.LevelEventType.SetSpeed || EventFolders.IsMarker(e)) continue;
                if (e.floor == seq) _captured.Add(e.Copy());
                if (e.active && e.eventType != ADOFAI.LevelEventType.EditorComment) _group.Add(e.Copy());
            }
            _capturedFrom = seq;
            _groupLen = last - seq + 1;
            SetStatus((Stepping ? _group : _captured).Count == 0 ? Loc.T("That tile has no events to capture") : "");
            Refresh();
        }

        // An event group as Step's source: its tiles, first to last, but only its own events.
        internal static void StepFrom(List<ADOFAI.LevelEvent> evs)
        {
            _captured.Clear(); _group.Clear(); _rampEnd.Clear(); _step.Clear(); _rampIdx = 0;
            int first = int.MaxValue, last = -1;
            foreach (var e in evs)
            {
                if (e.eventType == ADOFAI.LevelEventType.Twirl || e.eventType == ADOFAI.LevelEventType.SetSpeed) continue;
                first = Math.Min(first, e.floor); last = Math.Max(last, e.floor);
                if (e.active && e.eventType != ADOFAI.LevelEventType.EditorComment) _group.Add(e.Copy());
            }
            foreach (var e in evs) if (e.floor == first && !(e.eventType == ADOFAI.LevelEventType.Twirl
                || e.eventType == ADOFAI.LevelEventType.SetSpeed)) _captured.Add(e.Copy());
            _capturedFrom = last < 0 ? -1 : first;
            _groupLen = last < 0 ? 1 : last - first + 1;
            OpenTab(1);
            _rampMode = 1;
            PanelKit.Reveal(K);
            SetStatus(_group.Count == 0 ? Loc.T("That group has no events to step") : "");
            Refresh();
        }

        private static string CapturedSummary()
        {
            if (Stepping && _group.Count > 0)
                return string.Format(Loc.T("Tiles {0}–{1}: {2}"), _capturedFrom, _capturedFrom + _groupLen - 1,
                                     string.Join(", ", StepTypes().ConvertAll(EventSelect.TypeName).ToArray()));
            if (Stepping || _captured.Count == 0) return Loc.T("Nothing captured — select a tile with events, then Capture");
            var names = new List<string>();
            foreach (var e in _captured) names.Add(EventSelect.TypeName(e.eventType));
            return string.Format(Loc.T("Tile {0}: {1}"), _capturedFrom, string.Join(", ", names.ToArray()));
        }

        // ── actions ─────────────────────────────────────────────────────────

        private static void DoTrain()
        {
            var ed = scnEditor.instance;
            if (ed == null || _captured.Count == 0 || !Range(out int a, out int b)) { SetStatus(Loc.T("Capture events first")); return; }
            try
            {
                int n = PatternEngine.ApplyTrain(ed, _captured, a, b, _every, out int skipped);
                SetStatus(string.Format(Loc.T("Wrote {0} events"), n)
                    + (skipped > 0 ? " · " + string.Format(Loc.T("{0} skipped (type has no angle offset)"), skipped) : ""));
            }
            catch (Exception ex) { SapphireLog.Log("Patterns: train failed: " + ex); SetStatus(Loc.T("Failed — see log")); }
        }

        private static void DoRamp()
        {
            var ed = scnEditor.instance;
            var start = RampEvent();
            if (ed == null || start == null) { SetStatus(Loc.T("Capture events first")); return; }
            var end = RampEndValues(start);
            if (end.Count == 0) { SetStatus(Loc.T("Set an end value that differs from the start")); return; }
            try
            {
                List<int> floors = null;
                int host = 0, count = Math.Max(1, _rampCount);
                if (_rampPlace == 0)
                {
                    if (!Range(out int a, out int b)) return;
                    floors = new List<int>();
                    for (int i = a; i <= b; i++) floors.Add(i);
                }
                else host = _capturedFrom;
                int n = PatternEngine.ApplyRamp(ed, start, end, count, floors, host, _rampEase);
                SetStatus(string.Format(Loc.T("Wrote {0} events"), n));
            }
            catch (Exception ex) { SapphireLog.Log("Patterns: ramp failed: " + ex); SetStatus(Loc.T("Failed — see log")); }
        }

        private static void DoSteps()
        {
            var ed = scnEditor.instance;
            if (ed == null || _group.Count == 0) { SetStatus(Loc.T("Capture events first")); return; }
            var events = new List<PatternEngine.StepEvent>();
            bool any = false;
            foreach (var e in _group)
            {
                var next = NextValues(e, out string error);
                if (error != null) { SetStatus(error); return; }
                any |= next.Count > 0;
                events.Add(new PatternEngine.StepEvent { Event = e, Tile = e.floor - _capturedFrom, Next = next });
            }
            bool onePiece = _onePiece && StepTypes().Contains(ADOFAI.LevelEventType.PositionTrack);
            if (!any && !onePiece) { SetStatus(Loc.T("Set an amount to add")); return; }
            try
            {
                int n = PatternEngine.ApplySteps(ed, events, _capturedFrom, _groupLen, _groups, onePiece, _groupGap);
                int last = ADOBase.lm.listFloors.Count - 1;
                SetStatus(string.Format(Loc.T("Wrote {0} events"), n)
                    + (_capturedFrom + (long)_groupLen * _groups - 1 > last ? " · " + Loc.T("the level ends before the last group") : ""));
            }
            catch (Exception ex) { SapphireLog.Log("Patterns: steps failed: " + ex); SetStatus(Loc.T("Failed — see log")); }
        }

        private static void DoCamera()
        {
            var ed = scnEditor.instance;
            if (ed == null || !Range(out int a, out int b)) return;
            try
            {
                int n = PatternEngine.ApplyCameraPulse(ed, a, b, _every, Pulse.Zoom, Pulse.Punch, Pulse.Sway, Pulse.Return, _camEase);
                SetStatus(string.Format(Loc.T("Wrote {0} events"), n));
            }
            catch (Exception ex) { SapphireLog.Log("Patterns: camera failed: " + ex); SetStatus(Loc.T("Failed — see log")); }
        }

        private static void DoRetime()
        {
            var ed = scnEditor.instance;
            if (ed == null || !Range(out int a, out int b)) return;
            double gap = RetimeGap(a, b, out _);
            if (!(gap > 0)) { SetStatus(Loc.T("Select at least two tiles")); return; }
            try
            {
                string err = PatternEngine.ApplyRetime(ed, a, b, gap, out int n);
                SetStatus(err ?? string.Format(Loc.T("Retimed {0} tiles"), n));
            }
            catch (Exception ex) { SapphireLog.Log("Patterns: retime failed: " + ex); SetStatus(Loc.T("Failed — see log")); }
        }

        /* Uniform: 1/N of the musical beat at the range start. Fit: the run's current length
           spread evenly over its swept tiles, so it ends where it ended before. */
        private static double RetimeGap(int a, int b, out string info)
        {
            info = "";
            var f = PatternEngine.ReadFloors();
            if (f == null || b <= a) return 0;
            if (_retimeMode == 0)
            {
                double r = f.Musical[a];
                info = string.Format(Loc.T("{0} BPM · 1/{1} beat per tile"), r.ToString("0.##"), _retimeN);
                return 60.0 / (r * Math.Max(1, _retimeN));
            }
            int swept = 0;
            for (int i = a; i <= b; i++) if (f.Angle[i] > 0.01) swept++;
            if (swept == 0 || b + 1 >= f.Entry.Length) return 0;
            double gap = (f.Entry[b + 1] - f.Entry[a]) / swept;
            info = string.Format(Loc.T("{0} ms per tile, run length kept"), (gap * 1000.0).ToString("0.#"));
            return gap;
        }

        // ── ramp fields ─────────────────────────────────────────────────────

        private static ADOFAI.LevelEvent RampEvent()
            => _captured.Count == 0 ? null : _captured[Mathf.Clamp(_rampIdx, 0, _captured.Count - 1)];

        // Only fields a ramp can move are listed; the rest ride along from the start event.
        private static List<KeyValuePair<string, object>> RampFields(ADOFAI.LevelEvent e)
        {
            var outp = new List<KeyValuePair<string, object>>();
            var d = EditorEvents.EventData(e);
            if (d == null) return outp;
            foreach (var kv in d)
            {
                if (kv.Key == "floor" || kv.Key == "eventType" || kv.Value == null) continue;
                if (EventRows.Unimplemented(e, kv.Key) || InfoOf(e, kv.Key)?.invisible == true) continue;   // the event panel leaves these out too
                if (Steppable(kv.Value)) outp.Add(kv);
            }
            return outp;
        }

        // ── step fields ─────────────────────────────────────────────────────

        private static bool Stepping => _tab == 1 && _rampMode == 1;

        private static List<ADOFAI.LevelEventType> StepTypes()
        {
            var types = new List<ADOFAI.LevelEventType>();
            foreach (var e in _group) if (!types.Contains(e.eventType)) types.Add(e.eventType);
            return types;
        }

        // The group's event a field's start value is shown from: the first with the field switched on.
        private static ADOFAI.LevelEvent StepSource(ADOFAI.LevelEventType type, string key)
        {
            ADOFAI.LevelEvent first = null;
            foreach (var e in _group)
            {
                if (e.eventType != type) continue;
                if (!PatternEngine.IsOff(e, key)) return e;
                if (first == null) first = e;
            }
            return first;
        }

        // Each stepped field's value one repeat on. A field no event has switched on is switched on
        // for the first of its type only: PositionTrack's carry on, so the group's later ones inherit it.
        private static Dictionary<string, object> NextValues(ADOFAI.LevelEvent e, out string error)
        {
            error = null;
            var outp = new Dictionary<string, object>();
            foreach (var kv in RampFields(e))
            {
                if (!_step.TryGetValue(e.eventType + "." + kv.Key, out string txt) || string.IsNullOrEmpty(txt)) continue;
                if (PlacedForYou(e.eventType, kv.Key)) continue;
                if (PatternEngine.IsOff(e, kv.Key) && StepSource(e.eventType, kv.Key) != e) continue;
                error = StepError(kv.Value, txt, FieldName(e, kv.Key));
                if (error != null) return outp;
                outp[kv.Key] = Plus(kv.Value, txt.Trim());
            }
            return outp;
        }

        private static bool PlacedForYou(ADOFAI.LevelEventType type, string key)
            => _onePiece && type == ADOFAI.LevelEventType.PositionTrack && (key == "positionOffset" || key == "relativeTo");

        // A value a ramp or a step can move: a number, a position, a tile reference, a hex colour.
        internal static bool Steppable(object v)
            => v is float || v is double || v is int || v is long || v is Vector2 || (v != null && IsTileTuple(v))
               || (v is string s && (s.Length == 6 || s.Length == 8) && IsHexStr(s));

        // Why the typed amount can't step `start`, as the message to show; null when it can. Bulk edit's Step asks too.
        internal static string StepError(object start, string amount, string field)
        {
            object v = Steppable(start) ? Plus(start, amount.Trim()) : null;
            return v != null && v != NoStart ? null
                : string.Format(Loc.T(v == null ? "Can't read the amount for {0}" : "{0} has no start value: set it in the event first"), field);
        }

        // `start` moved i times by the amount; null where StepError has something to say.
        internal static object Stepped(object start, string amount, int i)
        {
            object next = Steppable(start) ? Plus(start, amount.Trim()) : null;
            return next == null || next == NoStart ? null : PatternEngine.Lerp(start, next, i);
        }

        private static readonly object NoStart = new object();   // Plus: an amount on a "-" (left as it is), which has nothing to add to

        // value + the typed amount, or null when it doesn't read. Colours take a signed hex, per channel.
        private static object Plus(object value, string txt)
        {
            if (value is string hex)
            {
                int sign = txt.StartsWith("-") ? -1 : 1;
                string by = txt.TrimStart('+', '-');
                if (!IsHexStr(by) || (by.Length != 6 && by.Length != 8)) return null;
                var sb = new System.Text.StringBuilder();
                for (int i = 0; i < hex.Length; i += 2)
                    sb.Append(Mathf.Clamp(Convert.ToInt32(hex.Substring(i, 2), 16)
                        + (i < by.Length ? sign * Convert.ToInt32(by.Substring(i, 2), 16) : 0), 0, 255).ToString("x2"));
                return sb.ToString();
            }
            object add = ParseLike(value is int || value is long ? 0.0 : value, txt);
            if (add == null) return null;
            if (add is Vector2 d)
            {
                var p = (Vector2)value;
                if (float.IsNaN(d.x)) d.x = 0f;
                if (float.IsNaN(d.y)) d.y = 0f;
                if ((float.IsNaN(p.x) && d.x != 0f) || (float.IsNaN(p.y) && d.y != 0f)) return NoStart;
                return p + d;
            }
            if (IsTileTuple(value))
            {
                var t = value.GetType();
                var item = t.GetProperty("Item1");
                object sum = Convert.ToDouble(item.GetValue(value, null)) + Convert.ToDouble(item.GetValue(add, null));
                return Activator.CreateInstance(t, Convert.ChangeType(sum, t.GetGenericArguments()[0]), t.GetProperty("Item2").GetValue(value, null));
            }
            return Convert.ToDouble(value) + Convert.ToDouble(add);
        }

        private static bool IsTileTuple(object v)
        {
            var t = v.GetType();
            return t.IsGenericType && t.GetGenericTypeDefinition() == typeof(Tuple<,>);
        }

        private static bool IsHexStr(string s)
        {
            foreach (char c in s) if (!Uri.IsHexDigit(c)) return false;
            return true;
        }

        private static string Show(object v)
        {
            if (v is Vector2 p) return Fmt(p.x) + ", " + Fmt(p.y);
            if (v != null && IsTileTuple(v))
            {
                var t = v.GetType();
                return Convert.ToString(t.GetProperty("Item1").GetValue(v, null));
            }
            if (v is float f) return Fmt(f);
            if (v is double d) return d.ToString("0.###");
            return Convert.ToString(v);
        }

        private static string Fmt(float f) => float.IsNaN(f) ? "-" : f.ToString("0.###");

        // Parse the typed end value into the START value's own type; a field whose end text is
        // blank or unchanged is not ramped.
        private static Dictionary<string, object> RampEndValues(ADOFAI.LevelEvent start)
        {
            var outp = new Dictionary<string, object>();
            foreach (var kv in RampFields(start))
            {
                string txt;
                if (!_rampEnd.TryGetValue(kv.Key, out txt) || string.IsNullOrEmpty(txt) || txt == Show(kv.Value)) continue;
                object v = ParseLike(kv.Value, txt);
                if (v != null) outp[kv.Key] = v;
            }
            return outp;
        }

        private static object ParseLike(object like, string txt)
        {
            try
            {
                if (like is Vector2 p)
                {
                    var parts = txt.Split(',');
                    float x = parts.Length > 0 && parts[0].Trim() != "-" ? ParseF(parts[0]) : float.NaN;
                    float y = parts.Length > 1 && parts[1].Trim() != "-" ? ParseF(parts[1]) : float.NaN;
                    return new Vector2(x, y);
                }
                if (IsTileTuple(like))
                {
                    var t = like.GetType();
                    var ga = t.GetGenericArguments();
                    return Activator.CreateInstance(t, Convert.ChangeType(ParseF(txt), ga[0]), t.GetProperty("Item2").GetValue(like, null));
                }
                if (like is string) return IsHexStr(txt.Trim()) ? txt.Trim().ToLowerInvariant() : null;
                return Convert.ChangeType(ParseF(txt), like.GetType());
            }
            catch { return null; }
        }

        private static float ParseF(string s)
        {
            float f;
            if (!ExprEval.TryParseFloat(s.Trim(), out f)) throw new FormatException(s);
            return f;
        }

        // ── UI ──────────────────────────────────────────────────────────────

        private const float PanelW = PanelKit.PaletteW;
        private const float Pad = PanelKit.Pad, RowH = PanelKit.RowH, Gap = PanelKit.Gap;

        private static void Build()
        {
            K.LblW = PanelKit.PaletteLblW;
            K.Scrollable = true;
            K.DefaultH = 460f;
            K.Rebuild(Loc.T("Patterns") + " · " + Loc.T("experimental"), Toggle, new Vector2(360f, -140f));
            ResizeHandle.AttachAll((RectTransform)K.PanelGo.transform, true, PanelKit.PaletteMinW, PanelKit.PaletteMinH);

            float y = K.Tools(Refresh, SetStatus).PatternTabs(_tab, i => { _tab = i; _status = ""; Refresh(); });

            if (_tab == 0 || _tab == 1)
            {
                if (_tab == 1)
                    y = K.SegRow(y, Loc.T("Change"), new[] { Loc.T("Start to end"), Loc.T("Step") },
                                 () => _rampMode, v => { _rampMode = v; _rampIdx = 0; _status = ""; Refresh(); });
                y = K.PrimaryRow(y, Loc.T(Stepping ? "Capture selected tiles" : "Capture selected tile"), Capture);
                K.Status(CapturedSummary(), y);
                y -= RowH + Gap;
            }
            if (_tab != 1 || (_rampPlace == 0 && !Stepping))
                y = K.RangeRow(y, () => _first, () => _last, (a, b) => { _first = a; _last = b; }, Refresh, SetStatus);

            if (_tab == 0) y = BuildTrain(y);
            else if (_tab == 1) y = Stepping ? BuildSteps(y) : BuildRamp(y);
            else if (_tab == 2) y = BuildCamera(y);
            else y = BuildRetime(y);

            _statusTmp = K.Status(_status, y);
            y -= 32f;
            K.SetHeight(y);
        }

        private static float BuildTrain(float y)
            => K.Tools(Refresh, SetStatus).Train(y, _every, v => _every = v, TrainCount(_captured.Count), DoTrain);

        private static float BuildRamp(float y)
        {
            var e = RampEvent();
            if (e == null) return y;
            if (_captured.Count > 1)
            {
                var names = new string[_captured.Count];
                for (int i = 0; i < names.Length; i++) names[i] = EventSelect.TypeName(_captured[i].eventType);
                y = K.SegRow(y, Loc.T("Event"), names, () => _rampIdx, v => { _rampIdx = v; _rampEnd.Clear(); });
            }
            y = K.SegRow(y, Loc.T("Place"), new[] { Loc.T("One per tile"), Loc.T("All on its tile") },
                         () => _rampPlace, v => _rampPlace = v);
            if (_rampPlace == 1) y = K.IntRow(y, Loc.T("Copies"), _rampCount, v => { _rampCount = Mathf.Clamp(v, 2, 4096); Refresh(); });
            y = K.EaseRow(y, () => _rampEase, v => _rampEase = v);
            K.Status(Loc.T("End value per field (blank = unchanged)"), y);
            y -= RowH;
            foreach (var kv in RampFields(e))
            {
                string key = kv.Key, cur;
                _rampEnd.TryGetValue(key, out cur);
                y = K.FieldRow(y, FieldName(e, key) + "  " + Show(kv.Value) + " →", cur ?? "", v => { _rampEnd[key] = v; });
            }
            return K.PrimaryRow(y - 4f, Loc.T("Write ramp"), DoRamp);
        }

        private static float BuildSteps(float y)
        {
            var types = StepTypes();
            if (types.Count == 0) return y;
            y = K.IntRow(y, Loc.T("Groups"), _groups, v => { _groups = Mathf.Clamp(v, 2, 4096); Refresh(); });
            y = K.Hint(y, string.Format(Loc.T("{0} tiles each, the captured one included: tiles {1}–{2}"),
                                        _groupLen, _capturedFrom, _capturedFrom + (long)_groupLen * _groups - 1));
            if (types.Contains(ADOFAI.LevelEventType.PositionTrack))
            {
                y = K.ToggleRow(y, Loc.T("Keep each group in one piece"), _onePiece, v => { _onePiece = v; Refresh(); });
                if (_onePiece)
                    y = K.FloatRow(y, Loc.T("Gap between groups"), _groupGap, v => { _groupGap = Mathf.Clamp(v, 0f, 100f); Refresh(); });
            }
            var type = types[Mathf.Clamp(_rampIdx, 0, types.Count - 1)];
            if (types.Count > 1)
                y = K.DropRow(y, Loc.T("Event"), types.ConvertAll(EventSelect.TypeName), _rampIdx, v => { _rampIdx = v; Refresh(); });
            y = K.Hint(y, Loc.T("Amount added per group (blank = unchanged, - to go down)"));
            var keys = new List<string>();
            foreach (var e in _group)
                if (e.eventType == type) foreach (var kv in RampFields(e)) if (!keys.Contains(kv.Key)) keys.Add(kv.Key);
            keys.RemoveAll(k => PlacedForYou(type, k));
            var off = keys.FindAll(k => PatternEngine.IsOff(StepSource(type, k), k));
            foreach (var key in keys) if (!off.Contains(key)) y = StepRow(y, type, key, true);
            if (off.Count > 0)
            {
                y = K.Hint(y, Loc.T("Off in the event; an amount switches it on"));
                foreach (var key in off) y = StepRow(y, type, key, false);
            }
            return K.PrimaryRow(y - 4f, Loc.T("Write steps"), DoSteps);
        }

        private static float StepRow(float y, ADOFAI.LevelEventType type, string key, bool on)
        {
            var e = StepSource(type, key);
            string id = type + "." + key;
            _step.TryGetValue(id, out string cur);
            EditorEvents.EventData(e).TryGetValue(key, out object now);
            return K.FieldRow(y, FieldName(e, key) + (on ? "  " + Show(now) : "") + " +", cur ?? "", v => { _step[id] = v; });
        }

        // The setting's name as the event panel shows it.
        internal static string FieldName(ADOFAI.LevelEvent e, string key) => EventRows.LabelOf(e, InfoOf(e, key), key);

        private static ADOFAI.PropertyInfo InfoOf(ADOFAI.LevelEvent e, string key)
        {
            ADOFAI.PropertyInfo pi = null;
            EditorEventPanel.InfoOf(e)?.propertiesInfo?.TryGetValue(key, out pi);
            return pi;
        }

        private static float BuildCamera(float y)
            => K.Tools(Refresh, SetStatus).Camera(y, Pulse, _every, v => _every = v,
                top => K.EaseRow(top, () => _camEase, v => _camEase = v), TrainCount(2), DoCamera);

        private static float BuildRetime(float y)
        {
            string info = "";
            if (Range(out int a, out int b)) RetimeGap(a, b, out info);
            return K.Tools(Refresh, SetStatus).Retime(y, Facet.Bind.To(() => _retimeMode, v => _retimeMode = v),
                _retimeN, v => _retimeN = v, info, DoRetime);
        }

        private static float PreviewLine(float y, string text)
        {
            K.Status(text, y);
            return y - RowH;
        }

        // "writes 54 events on 27 tiles" — computed on rebuild only, never per frame.
        private static string TrainCount(int perSlot)
        {
            if (perSlot <= 0 || !Range(out int a, out int b)) return "";
            var f = PatternEngine.ReadFloors();
            if (f == null) return "";
            var slots = PatternEngine.TrainSlots(f.Entry, f.Speed, f.Musical, f.LevelBpm, a, Math.Min(b, f.Entry.Length - 1), _every);
            var hosts = new HashSet<int>();
            foreach (var s in slots) hosts.Add(s.Host);
            return string.Format(Loc.T("Writes {0} events on {1} tiles"), slots.Count * perSlot, hosts.Count);
        }

        internal static bool Hovered
        {
            get
            {
                try
                {
                    return K.Visible && RectTransformUtility.RectangleContainsScreenPoint(
                        (RectTransform)K.PanelGo.transform, Input.mousePosition, null);
                }
                catch { return false; }
            }
        }
    }
}
