using System;
using System.Collections.Generic;
using PrismLib.UI.Toolkit;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Sapphire.UI
{
    // All coordinates are panel-relative, including the 28px title bar.
    internal sealed class ToolPalette
    {
        const float Pad = OverlayPalette.Pad, Row = OverlayPalette.Row, Gap = OverlayPalette.Gap;
        internal delegate bool Selection(out int start, out int end);
        readonly OverlayPalette rows;
        readonly Func<string, string> T;
        readonly float width;
        readonly int length;
        readonly Selection selection;
        readonly Action refresh;
        readonly Action<string> status;
        readonly Action<GameObject, TMP_InputField, bool> scrub;

        internal ToolPalette(OverlayPalette rows, float width, Func<string, string> translate, int length,
            Selection selection, Action refresh, Action<string> status, Action<GameObject, TMP_InputField, bool> scrub)
        {
            this.rows = rows;
            this.width = width;
            T = translate;
            this.length = length;
            this.selection = selection;
            this.refresh = refresh;
            this.status = status;
            this.scrub = scrub;
        }

        internal float Range(float y, Func<int> start, Func<int> end, Action<int, int> set)
        {
            float x = Pad + 44;
            float button = Mathf.Min(44, (width - Pad - x) * .21f);
            float field = (width - Pad - x - 2 * button - 3 * Gap) / 2;
            rows.Label(new Rect(Pad, y, 42, Row), T("Tiles"));
            rows.Field(new Rect(x, y, field, Row), Tile(start()), s =>
            { if (ExprEval.TryParseInt(s, out int n)) set(Math.Max(0, n), end()); });
            x += field + Gap;
            rows.Field(new Rect(x, y, field, Row), Tile(end()), s =>
            { if (ExprEval.TryParseInt(s, out int n)) set(start(), Math.Max(0, n)); });
            x += field + Gap;
            rows.Button(new Rect(x, y, button, Row), T("Sel"), () =>
            {
                if (selection(out int a, out int b)) { set(a, b); refresh(); }
                else status(T("Nothing selected"));
            });
            rows.Button(new Rect(x + button + Gap, y, button, Row), T("All"), () => { set(0, -1); refresh(); });
            return y - Row - Gap;
        }

        string Tile(int n) => Mathf.Clamp(n < 0 ? length : n, 0, length).ToString();
        float Split => Mathf.Min(108, (width - Pad * 2) * .44f);

        float Field(float y, string name, string value, Action<string> commit, bool? integer = null)
        {
            var label = rows.Label(new Rect(Pad, y, Split - 4, Row), T(name));
            var input = rows.Field(new Rect(Pad + Split, y, width - 2 * Pad - Split, Row), value, commit);
            if (integer.HasValue) scrub?.Invoke(label.gameObject, input, integer.Value);
            return y - Row - Gap;
        }

        float Number(float y, string label, float value, Action<float> set, bool drag = false)
            => Field(y, label, value.ToString("0.###"), s =>
            { if (ExprEval.TryParseFloat(s, out float n)) set(n); }, drag ? (bool?)false : null);

        float Choose(float y, string label, string[] items, Func<int> read, Action<int> set)
        {
            rows.Label(new Rect(Pad, y, Split - 4, Row), T(label));
            return rows.Choices(y, Array.ConvertAll(items, item => T(item)), read, set, left: Pad + Split);
        }

        float Apply(float y, string label, Action<bool> run)
            => rows.Actions(y - 4, T(label), () => run(false), T("Try ▶"), () => run(true));

        internal sealed class Shape
        {
            internal int Mode, WriteAs, Twirl, Icon, Correction;
            internal float Bpm = 100, Multiplier = 1, Degrees;
            internal bool Reshape, Inverse, Preview = true;
            internal int Start, End = -1, Vertices = 4, RotateStart, RotateEnd = -1;
        }

        internal float Magic(float y, Shape m, int tab, Action<int> select,
            Action<bool> multiply, Action<bool> create, Action<bool> rotate)
        {
            y = rows.Choices(y, new[] { T("Multiply"), T("Create"), T("Rotate") }, () => tab, select, tabs: true);
            if (tab == 1)
            {
                y = rows.Hint(y, T("Repeats the range's angles around N vertices, each copy rotated, closing it into a magic shape; ghost tiles preview it."));
                y = Range(y, () => m.Start, () => m.End, (a, b) => { m.Start = a; m.End = b; });
                y = Field(y, "Vertices", m.Vertices.ToString(), s =>
                { if (ExprEval.TryParseInt(s, out int n)) m.Vertices = Math.Max(2, n); });
                y = rows.Toggle(y, T("Inverse direction"), m.Inverse, v => m.Inverse = v);
                y = rows.Toggle(y, T("Preview (ghost tiles)"), m.Preview, v => m.Preview = v);
                return Apply(y, "Create shape", create);
            }
            if (tab == 2)
            {
                y = rows.Hint(y, T("Turns every tile angle in the range by Degrees (midspins skipped)."));
                y = Range(y, () => m.RotateStart, () => m.RotateEnd, (a, b) => { m.RotateStart = a; m.RotateEnd = b; });
                y = Number(y, "Degrees", m.Degrees, v => m.Degrees = v);
                return Apply(y, "Rotate range", rotate);
            }
            y = rows.Choices(y, new[] { T("Target BPM"), T("Multiplier") }, () => m.Mode, v => { m.Mode = v; refresh(); });
            y = rows.Hint(y, T(m.Mode == 0 ? "Each selected tile gets a SetSpeed so it lasts one beat at this BPM, whatever its angle."
                : m.Reshape ? "Keeps the rhythm and scales the selected tile angles by 1/×." : "Multiplies the speed of every selected tile by ×."));
            bool sel = selection(out int first, out int last) && first != last;
            y = rows.Hint(y, sel ? string.Format(T("Selected: tiles {0}–{1}"), first, last) : T("Select 2+ tiles in the editor"));
            if (m.Mode == 0) y = Number(y, "BPM", m.Bpm, v => m.Bpm = Mathf.Clamp(v, .001f, 10000));
            else y = Field(y, "×", m.Multiplier.ToString("0.#####"), s =>
            { if (ExprEval.TryParseFloat(s, out float n)) m.Multiplier = Mathf.Clamp(n, 1e-7f, 128); });
            if (m.Mode == 0 || !m.Reshape)
            {
                y = Choose(y, "Write speed as", new[] { "BPM", "×" }, () => m.WriteAs, v => m.WriteAs = v);
                y = Choose(y, "Twirls", new[] { "Keep", "Strip", "Inner", "Outer" }, () => m.Twirl, v => m.Twirl = v);
                y = Choose(y, "Icon on top", new[] { "Speed", "Twirl" }, () => m.Icon, v => m.Icon = v);
                y = rows.Hint(y, T("Twirls: Inner/Outer add one at each corner (toward the sharp / wide side). Icon on top: which bubble shows when a tile has both."));
            }
            if (m.Mode == 1)
            {
                y = rows.Toggle(y, T("Reshape angles instead"), m.Reshape, v => { m.Reshape = v; refresh(); });
                if (m.Reshape) y = Choose(y, "Angle fix", new[] { "Off", "-1", "0", "+1" }, () => m.Correction, v => m.Correction = v);
            }
            return Apply(y, "Apply to selection", multiply);
        }

        internal sealed class Stairs
        {
            internal int From, To = -1, Every = 6;
            internal float X = 1.5f, Y = .75f;
        }

        internal float Staircase(float y, Stairs m, Action<bool> run)
        {
            y = Range(y, () => m.From, () => m.To, (a, b) => { m.From = a; m.To = b; });
            y = Number(y, "Every N tiles", m.Every, v => m.Every = Mathf.Max(1, Mathf.RoundToInt(v)));
            y = Number(y, "X offset", m.X, v => m.X = v);
            y = Number(y, "Y offset", m.Y, v => m.Y = v);
            return Apply(y, "Apply", run);
        }

        internal sealed class Frames
        {
            internal int From, To = -1, Start = 1, End = 1, Format;
            internal string Folder = "", Tag = "", EventTag = "", Video = "";
            internal bool Window;
            internal float Angle, Step;
        }

        internal float Flipbook(float y, Frames m, Action<bool> run)
        {
            y = Range(y, () => m.From, () => m.To, (a, b) => { m.From = a; m.To = b; });
            y = Field(y, "Frame folder", m.Folder, v => m.Folder = v.Trim());
            y = Field(y, "Tag", m.Tag, v => m.Tag = v.Trim());
            y = Field(y, "Event tag", m.EventTag, v => m.EventTag = v.Trim());
            y = rows.Toggle(y, T("Frame window (off: all frames)"), m.Window, v => { m.Window = v; refresh(); });
            if (m.Window)
            {
                rows.Label(new Rect(Pad, y, Split - 4, Row), T("Frames"));
                float w = (width - Pad * 2 - Split - Gap) / 2;
                rows.Field(new Rect(Pad + Split, y, w, Row), m.Start.ToString(), s =>
                { if (ExprEval.TryParseInt(s, out int n)) m.Start = Math.Max(1, n); });
                rows.Field(new Rect(width - Pad - w, y, w, Row), m.End.ToString(), s =>
                { if (ExprEval.TryParseInt(s, out int n)) m.End = Math.Max(1, n); });
                y -= Row + Gap;
            }
            y = Number(y, "Start angle", m.Angle, v => m.Angle = v, true);
            y = Number(y, "Angle per frame", m.Step, v => m.Step = v, true);
            return Apply(y, "Create flipbook", run);
        }

        internal float Extract(float y, Frames m, Action run)
        {
            y = rows.Hint(y, T("Video file (in the level folder)"));
            rows.Field(new Rect(Pad, y, width - Pad * 2, Row), m.Video, v => m.Video = v.Trim());
            y = Choose(y - Row - Gap, "Format", new[] { "PNG", "JPG" }, () => m.Format, v => m.Format = v);
            y = rows.Actions(y - 4, T("Extract frames"), run);
            return rows.Hint(y, T("Frames land in a folder named after the video — use it in Flipbook."));
        }

        private static readonly string[] TrackHints =
        {
            "Tiles start hidden and fly in from the offsets below, a few tiles ahead of the planet.",
            "Tiles fly off to the offsets below once the planet has passed them.",
            "Each hit pushes the nearby tiles (Tiles from planet) out and back, rippling outward.",
            "Eases track scale, tile radius and planet size from → to across the range.",
            null,
            "Adds tiles after the chosen tile from an angle list (T = twirl); ghost tiles preview them.",
            "Shifts every Nth tile by the offset, carried onward, so a straight run climbs like stairs.",
        };

        internal float TrackTabs(int tab, Action<int> select)
        {
            float y = rows.Choices(-34, new[] { T("Fade in"), T("Fade out"), T("Explode"),
                                    T("Size"), T("Multi"), T("Generate"), T("Stairs") },
                () => tab, select, 4, tabs: true);
            string hint = TrackHints[tab];
            return hint == null ? y : rows.Hint(y, T(hint));
        }

        private static readonly string[] DecoHints =
        {
            "On each tile, flips one decoration through a folder of numbered images, one frame every Angle per frame.",
            "Splits a video in the level folder into numbered frames for Flipbook.",
            "Stacks copies of one image on each tile, values eased from → to, for a 3D-looking pile.",
            "Places lyric words or letters as text (or PNG) decorations that animate in, and optionally out.",
        };

        internal float DecoTabs(int tab, Action<int> select)
        {
            float y = rows.Choices(-34, new[] { T("Flipbook"), T("Extract"), T("3D stack"), T("Lyrics") },
                () => tab, select, 4, tabs: true);
            string hint = DecoHints[tab];
            return hint == null ? y : rows.Hint(y, T(hint));
        }

        internal float PatternTabs(int tab, Action<int> select)
            => rows.Choices(-34, new[] { T("Train"), T("Ramp"), T("Camera"), T("Retime") },
                () => tab, select, tabs: true);

        internal float Train(float y, float every, Action<float> update, string count, Action write)
        {
            y = Number(y, "Every (beats)", every, v => { update(Mathf.Max(1f / 64f, v)); refresh(); }, true);
            y = rows.Hint(y, count);
            return rows.Actions(y, T("Write train"), write);
        }

        internal float Retime(float y, Facet.Bind<int> mode, int n, Action<int> setN, string info, Action write)
        {
            y = Choose(y, "Rhythm", new[] { "Uniform 1/N", "Fit run" }, () => mode.Get(), v => { mode.Set(v); refresh(); });
            if (mode.Get() == 0)
                y = Field(y, "N", n.ToString(), v =>
                {
                    if (!ExprEval.TryParseInt(v, out int number)) return;
                    setN(Mathf.Clamp(number, 1, 64));
                    refresh();
                }, true);
            y = rows.Hint(y, info);
            y = rows.Hint(y, T("One BPM SetSpeed per tile; the next tile gets its old speed back."));
            return rows.Actions(y, T("Retime range"), write);
        }
        internal class Fade
        {
            public int From, To = -1;
            public int WinFrom, WinTo;
            public float Duration = 1f;
            public bool MatchBpm;
            public bool XOn = true; public float XMin, XMax;
            public bool YOn = true; public float YMin, YMax;
            public bool RotOn = true; public float RotMin, RotMax;
            public bool ScaleOn = true; public float ScaleMin = 100f, ScaleMax = 100f;
            public bool OpacityOn = true; public float Opacity;
            public float AngleOffset;
            public bool RevertOn = true; public float RevertTo = 100f;
        }

        internal float Values(float y, string name, Func<bool> read, Action<bool> set,
            float first, Action<float> setFirst, float second = 0, Action<float> setSecond = null)
        {
            Action paint = null;
            var toggle = rows.Button(new Rect(Pad, y, Split - 4, Row), name, () => { set(!read()); paint(); });
            var text = toggle.GetComponentInChildren<TextMeshProUGUI>(true);
            float fw = width - 2 * Pad - Split;
            if (setSecond != null) fw = (fw - Gap) / 2;
            var a = rows.Field(new Rect(Pad + Split, y, fw, Row), first.ToString("0.###"), v =>
            { if (ExprEval.TryParseFloat(v, out float n)) setFirst(n); });
            TMP_InputField b = null;
            if (setSecond != null)
                b = rows.Field(new Rect(width - Pad - fw, y, fw, Row), second.ToString("0.###"), v =>
                { if (ExprEval.TryParseFloat(v, out float n)) setSecond(n); });
            paint = () =>
            {
                bool on = read();
                toggle.color = rows.ColorFor(on ? Facet.Role.PanelBorder : Facet.Role.RowHover);
                text.color = rows.ColorFor(on ? Facet.Role.Text : Facet.Role.TextMuted);
                a.textComponent.color = text.color;
                if (b != null) b.textComponent.color = text.color;
            };
            paint();
            return y - Row - Gap;
        }

        internal float FadeControls(float y, Fade s, bool appear, bool explode, Func<float, float> ease, Action<bool> run)
        {
            y = Range(y, () => s.From, () => s.To, (a, b) => { s.From = a; s.To = b; });
            rows.Label(new Rect(Pad, y, Split - 2, Row), T("Tiles from planet"), 11);
            float w = (width - 2 * Pad - Split - Gap) / 2;
            rows.Field(new Rect(Pad + Split, y, w, Row), s.WinFrom.ToString(), v =>
            { if (ExprEval.TryParseInt(v, out int n)) s.WinFrom = n; });
            rows.Field(new Rect(width - Pad - w, y, w, Row), s.WinTo.ToString(), v =>
            { if (ExprEval.TryParseInt(v, out int n)) s.WinTo = n; });
            y = Number(y - Row - Gap, "Duration", s.Duration, v => s.Duration = Mathf.Max(0, v));
            if (!explode) y = rows.Toggle(y, T("Duration follows BPM"), s.MatchBpm, v => s.MatchBpm = v);
            rows.Label(new Rect(Pad + Split + 6, y, w - 6, 16), T("min"), 11);
            rows.Label(new Rect(width - Pad - w + 6, y, w - 6, 16), T("max"), 11);
            y -= 18;
            y = Values(y, T("X offset"), () => s.XOn, v => s.XOn = v, s.XMin, v => s.XMin = v, s.XMax, v => s.XMax = v);
            y = Values(y, T("Y offset"), () => s.YOn, v => s.YOn = v, s.YMin, v => s.YMin = v, s.YMax, v => s.YMax = v);
            y = Values(y, T("Rotation"), () => s.RotOn, v => s.RotOn = v, s.RotMin, v => s.RotMin = v, s.RotMax, v => s.RotMax = v);
            y = Values(y, T("Scale"), () => s.ScaleOn, v => s.ScaleOn = v, s.ScaleMin, v => s.ScaleMin = v, s.ScaleMax, v => s.ScaleMax = v);
            y = Values(y, T("Opacity"), () => s.OpacityOn, v => s.OpacityOn = v, s.Opacity, v => s.Opacity = v);
            if (appear) y = Values(y, T("Land scale"), () => s.RevertOn, v => s.RevertOn = v, s.RevertTo, v => s.RevertTo = v);
            y = Number(y, explode ? "Step angle" : "Angle offset", s.AngleOffset, v => s.AngleOffset = v);
            return Apply(ease(y), "Apply", run);
        }

        internal sealed class Pulse
        {
            internal float Zoom = 100, Punch = 10, Sway, Return = .5f;
        }

        internal float Camera(float y, Pulse pulse, float every, Action<float> setEvery,
            Func<float, float> ease, string count, Action run)
        {
            y = Number(y, "Every (beats)", every, v => { setEvery(Mathf.Max(1f / 64f, v)); refresh(); }, true);
            y = Number(y, "Base zoom %", pulse.Zoom, v => pulse.Zoom = Mathf.Max(1, v), true);
            y = Number(y, "Zoom punch %", pulse.Punch, v => pulse.Punch = v, true);
            y = Number(y, "Rotation sway °", pulse.Sway, v => pulse.Sway = v, true);
            y = Number(y, "Return (beats)", pulse.Return, v => pulse.Return = Mathf.Max(0, v), true);
            y = rows.Hint(ease(y), count);
            return rows.Actions(y, T("Write pulses"), run);
        }

        internal sealed class TempoPoint
        {
            internal string Clock, Time, Bpm;
            internal int Shape;
            internal bool Selected;
            internal Action Select, Remove;
            internal Action<string> SetTime, SetBpm;
            internal Action<int> SetShape;
        }

        internal sealed class Tempo
        {
            internal string Blocked, Warning, Status;
            internal bool Audio;
            internal System.Collections.Generic.List<TempoPoint> Points;   // null: no map yet
            internal int Total;
            internal float From, To;
            internal int Shape;
            internal bool Back;
            internal Action<float, float> SetRamp;
            internal Action<int> SetShape;
            internal Action<bool> SetBack;
            internal Action FromAudio, FromChart, Clear, Add, Ramp, ApplySelection, ApplyWhole;
        }

        static readonly string[] PointShapes = { "Jump", "Linear", "Ease in", "Ease out" };

        // drop opens a list under the cell: the game's EditorDropdown, or a stand-in in the preview.
        internal float TempoMap(float y, Tempo m, Action<RectTransform, string[], int, Action<int>> drop,
            Action<GameObject, string> tip)
        {
            float w = width - 2 * Pad;
            if (m.Blocked != null) return rows.Hint(y, m.Blocked);
            if (m.Warning != null)
            {
                rows.Label(new Rect(Pad, y, w, Row), m.Warning).color = new Color(1f, .82f, .36f);   // Theme.WarnText
                y -= Row + Gap;
            }
            float third = (w - 2 * Gap) / 3;
            var audio = rows.Button(new Rect(Pad, y, third, Row), T("From audio"), m.FromAudio);
            if (!m.Audio)
            {
                audio.color = rows.ColorFor(Facet.Role.Row);
                audio.GetComponentInChildren<TextMeshProUGUI>().color = rows.ColorFor(Facet.Role.TextMuted);
                tip(audio.gameObject, T("Run the audio analysis first"));
            }
            rows.Button(new Rect(Pad + third + Gap, y, third, Row), T("From chart"), m.FromChart);
            rows.Button(new Rect(Pad + 2 * (third + Gap), y, third, Row), T("Clear"), m.Clear);
            y -= Row + 2 * Gap;

            rows.Label(new Rect(Pad, y, w, 18), T("Points"));
            y -= 18 + Gap;
            if (m.Points == null)
                y = rows.Hint(y, T("No map yet: build one from the audio or the chart, or add a point."));
            else
            {
                const float radio = 18, clock = 50, unit = 32;
                float shape = Mathf.Clamp(w * .22f, 56, 90);
                float field = (w - radio - clock - unit - shape - Row - 6 * Gap) / 2;
                string[] shapes = Array.ConvertAll(PointShapes, s => T(s));
                foreach (var p in m.Points)
                {
                    var point = p;
                    float x = Pad;
                    var hit = rows.Button(new Rect(x, y, radio, Row), "", point.Select);
                    hit.color = Color.clear;
                    var ring = rows.Button(new Rect(1, -4, 16, 16), "", point.Select);
                    ring.transform.SetParent(hit.transform, false);
                    ring.Radius = 8;
                    ring.color = Color.clear;
                    ring.BorderWidth = 1.25f;
                    ring.BorderColor = rows.ColorFor(point.Selected ? Facet.Role.Accent : Facet.Role.Off);
                    ring.raycastTarget = false;
                    if (point.Selected)
                    {
                        var dot = rows.Button(new Rect(4.5f, -4.5f, 7, 7), "", null);
                        dot.transform.SetParent(ring.transform, false);
                        dot.Radius = 3.5f;
                        dot.color = rows.ColorFor(Facet.Role.Accent);
                        dot.raycastTarget = false;
                    }
                    x += radio + Gap;
                    var clockLabel = rows.Label(new Rect(x, y, clock, Row), point.Clock);
                    x += clock + Gap;
                    var time = rows.Field(new Rect(x, y, field, Row), point.Time, point.SetTime);
                    scrub?.Invoke(clockLabel.gameObject, time, false);
                    x += field + Gap;
                    var bpmLabel = rows.Label(new Rect(x, y, unit, Row), "BPM");
                    x += unit + Gap;
                    var bpm = rows.Field(new Rect(x, y, field, Row), point.Bpm, point.SetBpm);
                    scrub?.Invoke(bpmLabel.gameObject, bpm, false);
                    x += field + Gap;
                    int current = Mathf.Clamp(point.Shape, 0, shapes.Length - 1);
                    Drop(new Rect(x, y, shape, Row), shapes, current, point.SetShape, drop);
                    x += shape + Gap;
                    var del = rows.Button(new Rect(x, y, Row, Row), "×", point.Remove);
                    del.GetComponentInChildren<TextMeshProUGUI>().color = rows.ColorFor(Facet.Role.Danger);
                    tip(del.gameObject, T("Remove"));
                    y -= Row + Gap;
                }
                if (m.Total > m.Points.Count)
                    y = rows.Hint(y, string.Format(T("(first {0} of {1} points shown)"), m.Points.Count, m.Total));
            }
            rows.Button(new Rect(Pad, y, w, Row), "+ " + T("Add point"), m.Add);
            y -= Row + 3 * Gap;

            rows.Label(new Rect(Pad, y, w, 18), T("Rit / accel over the selected tiles"));
            y -= 18 + Gap;
            rows.Label(new Rect(Pad, y, Split - 4, Row), T("From → To BPM"));
            float half = (width - Pad - Split - Pad - Gap) / 2;
            rows.Field(new Rect(Pad + Split, y, half, Row), m.From.ToString("0.###"), v =>
            { if (ExprEval.TryParseFloat(v, out float f)) m.SetRamp(f, m.To); });
            rows.Field(new Rect(Pad + Split + half + Gap, y, half, Row), m.To.ToString("0.###"), v =>
            { if (ExprEval.TryParseFloat(v, out float t)) m.SetRamp(m.From, t); });
            y -= Row + Gap;
            y = Choose(y, "Shape", new[] { "Linear", "Ease in", "Ease out" }, () => m.Shape, m.SetShape);
            y = rows.Toggle(y, T("then back to old tempo"), m.Back, m.SetBack);
            rows.Button(new Rect(Pad, y, w, Row), T("Add ramp"), m.Ramp, true);
            y -= Row + 3 * Gap;

            float split = (w - Gap) / 2;
            rows.Button(new Rect(Pad, y, split, Row), T("Apply to selection"), m.ApplySelection, true);
            rows.Button(new Rect(Pad + split + Gap, y, split, Row), T("Apply to whole chart"), m.ApplyWhole);
            y -= Row + Gap;
            return string.IsNullOrEmpty(m.Status) ? y : rows.Hint(y, m.Status);
        }

        // A list item: left-aligned caption that ellipsizes, accent plate when `on`.
        PrismLib.UI.RoundedRectGraphic Item(Rect bounds, string text, Action press, bool on = false)
        {
            var cell = rows.Button(bounds, text, press);
            if (on) cell.color = rows.ColorFor(Facet.Role.PanelBorder);
            var caption = cell.GetComponentInChildren<TextMeshProUGUI>();
            caption.alignment = TextAlignmentOptions.MidlineLeft;
            caption.overflowMode = TextOverflowModes.Ellipsis;
            caption.rectTransform.offsetMin = new Vector2(6, 0);
            return cell;
        }

        void Drop(Rect bounds, string[] items, int current, Action<int> set,
            Action<RectTransform, string[], int, Action<int>> drop)
        {
            current = Mathf.Clamp(current, 0, items.Length - 1);
            PrismLib.UI.RoundedRectGraphic pick = null;
            pick = Item(bounds, items[current] + "  ▾", () => drop((RectTransform)pick.transform, items, current, set));
            pick.color = rows.ColorFor(Facet.Role.Row);
        }

        internal sealed class FilterEvent
        {
            internal string Name, Length;   // Length: how long it takes, on the right
            internal bool Editing, On;      // On: the event turns its filter on, not off
            internal Action Edit, Switch, Remove;
        }

        internal sealed class Filter
        {
            internal string Name;
            internal bool Current, Starred;
            internal Action Apply, Star;        // no Star: no star
            internal Action<GameObject> Hook;   // hover tip and play-mode hover preview
            internal RawImage Image;            // laid with Pictures on: the host fills in its texture
        }

        internal sealed class Filters
        {
            internal bool Preview, Tile;
            internal Func<bool> TogglePreview;
            internal bool Pictures;
            internal Action TogglePictures;     // null: this version can't draw them
            internal List<FilterEvent> Events;
            internal Action Add;
            internal string Search;
            internal Action<string> Find;
            internal string[] Categories;       // the chips; null in legacy mode
            internal int Category;
            internal Action<int> PickCategory;
            internal string Note;               // over the filters: what a pick changes, when not only one event
        }

        // Everything above the filter grid; returns the grid's top. Typing calls Find, which re-lays
        // only the grid (FilterGrid), so the search field keeps focus.
        internal float FilterManager(float y, Filters m, Action<GameObject, string> tip)
        {
            float w = width - 2 * Pad, half = (w - Gap) / 2;
            PrismLib.UI.RoundedRectGraphic preview = null;
            preview = Item(new Rect(Pad, y, m.TogglePictures != null ? half : w, Row), "◉ " + T("Preview"), () =>
                preview.color = rows.ColorFor(m.TogglePreview() ? Facet.Role.PanelBorder : Facet.Role.RowHover), m.Preview);
            tip(preview.gameObject, T("Show the filters as play mode would have them at the selected tile"));
            if (m.TogglePictures != null)
                tip(Item(new Rect(Pad + half + Gap, y, half, Row), T("Pictures"), m.TogglePictures, m.Pictures).gameObject,
                    T("Show each filter on a small picture of the current view"));
            y -= Row + Gap * 2;
            if (!m.Tile) return rows.Hint(y, T("Select a tile first"));

            if (m.Events.Count == 0)
            {
                rows.Label(new Rect(Pad, y, w, 18), T("(no filter events on this tile)"));
                y -= 18 + Gap;
            }
            const float onW = 38, lenW = 58;
            foreach (var e in m.Events)
            {
                var on = rows.Button(new Rect(Pad, y, onW, Row), T(e.On ? "On" : "Off"), e.Switch);
                if (e.On) on.color = rows.ColorFor(Facet.Role.PanelBorder);
                tip(on.gameObject, T("On: this event turns the filter on. Off: it turns the filter off."));
                float x = Pad + onW + Gap;
                var name = Item(new Rect(x, y, width - Pad - Row - Gap - x, Row), e.Name, e.Edit, e.Editing);
                if (!string.IsNullOrEmpty(e.Length))
                {
                    name.GetComponentInChildren<TextMeshProUGUI>().rectTransform.offsetMax = new Vector2(-lenW, 0);
                    var len = rows.Label(default, e.Length, 11);
                    Fill(len.rectTransform, name.transform);
                    len.rectTransform.offsetMax = new Vector2(-6, 0);
                    len.alignment = TextAlignmentOptions.MidlineRight;
                    len.raycastTarget = false;
                }
                var del = rows.Button(new Rect(Pad + w - Row, y, Row, Row), "×", e.Remove);
                del.GetComponentInChildren<TextMeshProUGUI>().color = rows.ColorFor(Facet.Role.Danger);
                tip(del.gameObject, T("Delete event"));
                y -= Row + Gap;
            }
            Item(new Rect(Pad, y, w, Row), "+ " + T("New filter event"), m.Add);
            y -= Row + Gap * 3;

            var field = rows.Field(new Rect(Pad, y, w, Row), m.Search, _ => { });
            Ghost(field, T("Search filters by name, look or setting"));
            field.onValueChanged.AddListener(v => m.Find(v ?? ""));
            y -= Row + Gap;

            if (m.Categories != null) y = Chips(y, m.Categories, m.Category, m.PickCategory);
            if (!string.IsNullOrEmpty(m.Note)) y = rows.Hint(y, m.Note);
            return y - Gap;
        }

        static void Fill(RectTransform r, Transform parent)
        {
            r.SetParent(parent, false);
            r.anchorMin = Vector2.zero;
            r.anchorMax = Vector2.one;
            r.offsetMin = r.offsetMax = Vector2.zero;
        }

        // Text shown in a field while it is empty.
        void Ghost(TMP_InputField field, string text)
        {
            var ghost = rows.Label(default, text);
            Fill(ghost.rectTransform, field.transform);
            ghost.rectTransform.offsetMin = new Vector2(7, 0);
            ghost.rectTransform.offsetMax = new Vector2(-7, 0);
            ghost.overflowMode = TextOverflowModes.Ellipsis;
            ghost.enableWordWrapping = false;
            ghost.raycastTarget = false;
            ghost.enabled = string.IsNullOrEmpty(field.text);
            field.placeholder = ghost;
        }

        // Buttons as wide as their names, on as many rows as that takes.
        float Chips(float y, string[] names, int current, Action<int> pick)
        {
            float x = Pad;
            for (int i = 0; i < names.Length; i++)
            {
                int n = i;
                var chip = rows.Button(new Rect(x, y, 40, Row), names[i], () => pick(n));
                var text = chip.GetComponentInChildren<TextMeshProUGUI>();
                float w = Mathf.Min(width - 2 * Pad, Mathf.Ceil(text.GetPreferredValues(names[i]).x) + 16);
                if (x > Pad && x + w > width - Pad) { x = Pad; y -= Row + Gap; }
                chip.rectTransform.anchoredPosition = new Vector2(x, y);
                chip.rectTransform.sizeDelta = new Vector2(w, Row);
                if (i == current) chip.color = rows.ColorFor(Facet.Role.PanelBorder);
                x += w + Gap;
            }
            return y - Row - Gap;
        }

        // FilterGrid's columns, and the height of each of its rows, for a host laying it in parts.
        internal bool Pictures;
        internal int FilterCols => Pictures ? Mathf.Max(1, (int)((width - 2 * Pad + Gap) / 120)) : width - 2 * Pad >= 260 ? 2 : 1;
        internal float FilterRowStep => (Pictures ? PictureH : 0) + Row + Gap;
        float CellW => (width - 2 * Pad - Gap * (FilterCols - 1)) / FilterCols;
        float PictureH => Mathf.Round((CellW - 4) * 9 / 16) + 2;

        // `made` collects every object laid, for the host to destroy before the next lay.
        internal float FilterGrid(float y, IList<Filter> shown, List<GameObject> made, Action<GameObject, string> tip)
        {
            float w = width - 2 * Pad, cw = CellW, pic = Pictures ? PictureH : 0;
            int cols = FilterCols;
            for (int i = 0; i < shown.Count; i++)
            {
                var f = shown[i];
                var cell = Item(new Rect(Pad + i % cols * (cw + Gap), y, cw, pic + Row), f.Name, f.Apply, f.Current);
                var caption = cell.GetComponentInChildren<TextMeshProUGUI>().rectTransform;
                caption.offsetMax = new Vector2(f.Star != null ? -Row : 0, -pic);
                f.Image = null;
                if (Pictures)
                {
                    var go = new GameObject("Picture", typeof(RectTransform));
                    var r = (RectTransform)go.transform;
                    Fill(r, cell.transform);
                    r.offsetMin = new Vector2(2, Row);
                    r.offsetMax = new Vector2(-2, -2);
                    f.Image = go.AddComponent<RawImage>();
                    f.Image.color = rows.ColorFor(Facet.Role.Row);   // until there is a texture
                    f.Image.raycastTarget = false;
                }
                f.Hook?.Invoke(cell.gameObject);
                if (f.Star != null) StarButton(f, cell.transform, cw - Row, -pic, tip);
                made.Add(cell.gameObject);
                if (i % cols == cols - 1 || i == shown.Count - 1) y -= FilterRowStep;
            }
            if (shown.Count == 0)
            {
                made.Add(rows.Label(new Rect(Pad, y, w, 18), T("No filters here")).gameObject);
                y -= 18 + Gap;
            }
            return y;
        }

        void StarButton(Filter f, Transform cell, float x, float y, Action<GameObject, string> tip)
        {
            Action paint = null;
            var star = rows.Button(new Rect(x, y, Row, Row), "★", () => { f.Star(); paint(); });
            star.transform.SetParent(cell, false);
            star.color = Color.clear;
            var text = star.GetComponentInChildren<TextMeshProUGUI>();
            paint = () =>
            {
                var c = rows.ColorFor(f.Starred ? Facet.Role.Accent : Facet.Role.TextMuted);
                if (!f.Starred) c.a *= .35f;
                text.color = c;
            };
            paint();
            tip(star.gameObject, T("Keep in Favorites"));
        }

        internal sealed class FilterParam
        {
            internal string Label, Value, Default, Tip;   // Value "": the event leaves this setting alone
            internal bool Ranged, Whole, Changed;
            internal float Min, Max, At;                  // the slider's ends and where it stands
            internal Action<string> Commit;
            internal Action<float> Drag;                  // while the slider moves; Commit follows
            internal Action<Rect> Swatch;                 // a colour: the host draws its picker here
        }

        // The filter's settings under its event's own: a field each, and a slider over the game's range.
        internal float FilterParams(float y, IList<FilterParam> all, Action resetAll, Action<GameObject, string> tip)
        {
            float w = width - 2 * Pad;
            y -= Gap;
            rows.Label(new Rect(Pad, y, w - 90, Row), T("Filter parameters"));
            if (resetAll != null) rows.Button(new Rect(width - Pad - 86, y, 86, Row), T("Reset all"), resetAll);
            y -= Row + Gap;
            float x = Pad + Split, fw = w - Split - Row - Gap;
            foreach (var param in all)
            {
                var p = param;
                var label = rows.Label(new Rect(Pad, y, Split - 4, Row), p.Label);
                label.overflowMode = TextOverflowModes.Ellipsis;
                label.enableWordWrapping = false;
                label.raycastTarget = true;
                tip(label.gameObject, p.Tip);
                float side = p.Swatch != null ? Row + Gap : 0;
                var field = rows.Field(new Rect(x, y, fw - side, Row), p.Value, p.Commit);
                Ghost(field, T("keep"));
                p.Swatch?.Invoke(new Rect(x + fw - Row, y, Row, Row));
                if (p.Changed)
                    tip(rows.Button(new Rect(width - Pad - Row, y, Row, Row), "↺", () => p.Commit(p.Default)).gameObject,
                        T("Back to the default") + ": " + p.Default);
                y -= Row + 1;
                if (p.Ranged)
                {
                    Slider(label.transform.parent, new Rect(Pad + 2, y, w - 4, 14), p, field);
                    y -= 14;
                }
                y -= Gap;
            }
            return y;
        }

        void Slider(Transform parent, Rect at, FilterParam p, TMP_InputField field)
        {
            RectTransform Part(string name, Transform to, Facet.Role role, float radius, bool hit)
            {
                var go = new GameObject(name, typeof(RectTransform));
                var g = go.AddComponent<PrismLib.UI.RoundedRectGraphic>();
                Fill((RectTransform)go.transform, to);
                g.color = rows.ColorFor(role);
                g.Radius = radius;
                g.raycastTarget = hit;
                return (RectTransform)go.transform;
            }
            const float knob = 10;
            var root = new GameObject("Slider", typeof(RectTransform));
            var r = (RectTransform)root.transform;
            r.SetParent(parent, false);
            r.anchorMin = r.anchorMax = r.pivot = new Vector2(0, 1);
            r.anchoredPosition = at.position;
            r.sizeDelta = at.size;
            var pad = Part("Hit", r, Facet.Role.Row, 0, true);
            pad.GetComponent<Graphic>().color = Color.clear;   // the whole strip takes the press
            var rail = Part("Rail", r, Facet.Role.Off, 2, false);
            rail.offsetMin = new Vector2(0, at.height / 2 - 2);
            rail.offsetMax = new Vector2(0, 2 - at.height / 2);
            var span = new GameObject("Span", typeof(RectTransform));
            Fill((RectTransform)span.transform, r);
            ((RectTransform)span.transform).offsetMin = new Vector2(knob / 2, 0);
            ((RectTransform)span.transform).offsetMax = new Vector2(-knob / 2, 0);
            var handle = Part("Knob", span.transform, p.Value.Length > 0 ? Facet.Role.Text : Facet.Role.TextMuted, knob / 2, false);
            handle.sizeDelta = new Vector2(knob, knob - at.height);

            var s = root.AddComponent<UnityEngine.UI.Slider>();
            s.transition = Selectable.Transition.None;
            s.navigation = new Navigation { mode = Navigation.Mode.None };
            s.handleRect = handle;
            s.minValue = p.Min;
            s.maxValue = p.Max;
            s.wholeNumbers = p.Whole;
            s.SetValueWithoutNotify(p.At);
            // as many decimals as the range has use for
            int decimals = p.Whole || p.Max - p.Min >= 100 ? 0 : p.Max - p.Min >= 10 ? 1 : p.Max - p.Min >= 1 ? 2 : 3;
            bool moved = false;
            s.onValueChanged.AddListener(v =>
            {
                moved = true;
                float to = (float)Math.Round(v, decimals);
                field.text = to.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
                p.Drag?.Invoke(to);
            });
            root.AddComponent<LetGo>().Run = () => { if (moved) p.Commit(field.text); };
        }

        sealed class LetGo : MonoBehaviour, UnityEngine.EventSystems.IPointerUpHandler
        {
            internal Action Run;
            public void OnPointerUp(UnityEngine.EventSystems.PointerEventData e) => Run?.Invoke();
        }
    }
}
