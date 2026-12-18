using System;
using System.Collections.Generic;
using Facet;
using PrismLib.UI.Toolkit;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Sapphire.UI
{
    // The host owns data, undo, localization and input routing. All layout lives here,
    // including the controls used by PrismPreview with an in-memory chart.
    internal sealed class EditorPanels
    {
        readonly OverlaySuite ui;
        readonly TMP_FontAsset font;
        readonly Func<string, string> translate;
        readonly Action<GameObject, Action> click;
        readonly Action<GameObject, string> tip;
        const float Gap = 4, Row = 26;

        internal EditorPanels(OverlaySuite ui, TMP_FontAsset font, Func<string, string> translate,
            Action<GameObject, Action> click, Action<GameObject, string> tip)
        {
            this.ui = ui;
            this.font = font;
            this.translate = translate;
            this.click = click;
            this.tip = tip;
        }

        string T(string s) => translate(s);
        Color Ink => ui.Skin[Role.Text];
        Color Dim => ui.Skin[Role.TextMuted];

        GameObject Button(Transform parent, Rect bounds, string label, Action press, bool selected = false)
        {
            var cell = ui.Cell(parent, bounds, font, label, TextAnchor.MiddleCenter, true, selected);
            click(cell.gameObject, press);
            return cell.gameObject;
        }

        TextMeshProUGUI Text(Transform parent, Rect bounds, string value, Color ink, bool wrap = false)
            => ui.Label(parent, bounds, font, value, ink, ui.Skin.Sizes.Small, TextAnchor.MiddleLeft, wrap);

        internal sealed class Variable
        {
            internal string Name, Formula, Value;
            internal int Uses;
            internal Action<string> Rename, Edit;
            internal Action Remove;
        }

        internal float Variables(Transform body, float width, IEnumerable<Variable> rows, Action add)
        {
            const float pad = 8, remove = 24;
            float w = width - 2 * pad;
            var hint = Text(body, new Rect(pad, -pad, w, 60),
                T("Write $name in any number field. The level saves the numbers, so it plays without Sapphire; the formulas are kept for editing."), Dim, true);
            float height = Mathf.Ceil(hint.GetPreferredValues(hint.text, w, 0).y);
            hint.rectTransform.sizeDelta = new Vector2(w, height);
            float y = -pad - height - 10;
            float name = Mathf.Clamp(w * .26f, 57, 132);
            float result = Mathf.Clamp(w * .2f, 46, 94);
            float start = pad + name + 18;
            float end = pad + w - remove - result - 2 * Gap;
            foreach (var item in rows)
            {
                var key = ui.Field(body, new Rect(pad, y, name, Row), font, item.Name, TextAnchor.MiddleLeft);
                key.onEndEdit.AddListener(v => item.Rename(v));
                tip(key.gameObject, "$" + item.Name + " · " + item.Uses + " " + T(item.Uses == 1 ? "field" : "fields"));
                Text(body, new Rect(start - 18, y, 18, Row), "=", Dim).alignment = TextAlignmentOptions.Center;
                var expr = ui.Field(body, new Rect(start, y, end - start, Row), font, item.Formula, TextAnchor.MiddleLeft);
                expr.onEndEdit.AddListener(v => item.Edit(v));
                var val = Text(body, new Rect(end + Gap, y, result, Row), item.Value ?? T("error"),
                    item.Value == null ? ui.Skin[Role.Danger] : Ink);
                val.alignment = TextAlignmentOptions.Right;
                tip(val.gameObject, val.text);
                var del = Button(body, new Rect(pad + w - remove, y, remove, Row), "×", item.Remove);
                del.GetComponentInChildren<TextMeshProUGUI>().color = ui.Skin[Role.Danger];
                tip(del, T("Remove"));
                y -= Row + Gap;
            }
            Button(body, new Rect(pad, y, w, Row), "+ " + T("Variable"), add);
            return -y + Row + pad;
        }

        internal sealed class Event
        {
            internal string Title, Description;
            internal Sprite Icon;
            internal Action Pick;
        }

        internal float EventPicker(Transform body, float width, int tile, IEnumerable<Event> events)
        {
            const float pad = 8;
            float w = width - pad * 2;
            Text(body, new Rect(pad, -pad, w, 20), T("Tile") + " #" + tile + " · " + T("pick an event (1–9)"), Dim);
            float y = -pad - 24;
            int index = 0;
            foreach (var item in events)
            {
                var go = ui.Place(body, "Pick", new Rect(pad, y, w, 32));
                ui.Plate(go, Role.Row);
                if (++index <= 9)
                {
                    var badge = ui.Place(go.transform, "Key", new Rect(7, -6, 20, 20));
                    ui.Plate(badge, Role.PanelBorder).raycastTarget = false;
                    Text(badge.transform, new Rect(0, 0, 20, 20), index.ToString(), Ink).alignment = TextAlignmentOptions.Center;
                }
                float x = 35;
                if (item.Icon != null)
                {
                    var icon = ui.Place(go.transform, "Icon", new Rect(x, -8, 16, 16)).AddComponent<Image>();
                    icon.sprite = item.Icon;
                    icon.preserveAspect = true;
                    icon.raycastTarget = false;
                    x += 22;
                }
                Text(go.transform, new Rect(x, -6, w - x - 8, 20), item.Title, Ink).fontStyle = FontStyles.Bold;
                float height = 32;
                if (!string.IsNullOrEmpty(item.Description))
                {
                    var detail = Text(go.transform, new Rect(35, -26, w - 43, 70), item.Description, Dim, true);
                    float h = Mathf.Min(70, Mathf.Ceil(detail.GetPreferredValues(item.Description, w - 43, 0).y));
                    detail.rectTransform.sizeDelta = new Vector2(w - 43, h);
                    height += h + 2;
                }
                ((RectTransform)go.transform).sizeDelta = new Vector2(w, height);
                click(go, item.Pick);
                y -= height + Gap;
            }
            return y;
        }

        internal struct Finding
        {
            internal string Text;
            internal Color Color;
        }

        internal float Analysis(Transform body, float w, string summary, bool filtered, bool empty,
            IEnumerable<Finding> findings, Action filter, Action rescan)
        {
            var title = Text(body, new Rect(0, -2, w, 20), summary, Dim, true);
            float h = Mathf.Max(20, Mathf.Ceil(title.GetPreferredValues(summary, w, 0).y));
            title.rectTransform.sizeDelta = new Vector2(w, h);
            float y = -h - 8;
            float split = (w - Gap) * .6f;
            Button(body, new Rect(0, y, split, Row), T(filtered ? "Showing: to check" : "Showing: all changes"), filter, filtered);
            Button(body, new Rect(split + Gap, y, w - split - Gap, Row), T("Rescan"), rescan);
            y -= Row + 8;
            bool any = false;
            foreach (var finding in findings)
            {
                any = true;
                var line = Text(body, new Rect(0, y, w, 22), finding.Text, finding.Color, true);
                float lineHeight = Mathf.Max(22, Mathf.Ceil(line.GetPreferredValues(line.text, w, 0).y));
                line.rectTransform.sizeDelta = new Vector2(w, lineHeight);
                y -= lineHeight + 2;
            }
            if (!any)
            {
                Text(body, new Rect(0, y, w, Row), empty ? T("(no speed changes)") : "0 · " + T("to check"), Dim);
                y -= Row;
            }
            return -y + 6;
        }

        internal sealed class CopyGroup
        {
            internal string Name;
            internal List<int> Types;
        }

        // The copy popover, or the Inspector's paste filter when Filter is set.
        internal sealed class CopyTree
        {
            internal bool Filter, OneShot, Cut, Events;
            internal List<CopyGroup> Groups = new List<CopyGroup>();
            internal Func<int, string> Name;
            internal Func<int, bool> On;
            internal Func<bool> Beats;
            internal Action<int> Toggle, Bulk;
            internal Action<List<int>> ToggleGroup;
            internal Action ToggleBeats, ToggleEvents, All, None, MirrorH, MirrorV, Copy, Delete, Cancel;
        }

        // Returns the panel's height; paint re-tints every switch after a change made elsewhere.
        internal float Copy(Transform panel, float width, CopyTree m, out Action paint)
        {
            const float pad = 8, row = 22, indent = 14;
            var frame = ui.Plate(panel.gameObject, Role.Panel);
            frame.BorderWidth = ui.Skin.Sizes.Line;
            frame.BorderColor = ui.Skin[Role.Line];
            var tints = new List<KeyValuePair<PrismLib.UI.RoundedRectGraphic, Func<bool>>>();
            paint = () =>
            {
                foreach (var t in tints)
                    if (t.Key) t.Key.color = ui.Skin[t.Value() ? Role.PanelBorder : Role.Row];
            };
            var repaint = paint;
            PrismLib.UI.RoundedRectGraphic Check(string label, float x, float y, float w, Func<bool> on, Action press)
            {
                var cell = ui.Cell(panel, new Rect(x, y, w, row), font, label, TextAnchor.MiddleLeft, false, false);
                click(cell.gameObject, () => { press(); repaint(); });
                tints.Add(new KeyValuePair<PrismLib.UI.RoundedRectGraphic, Func<bool>>(cell, on));
                return cell;
            }
            float Caption(string text, float y)
            {
                Text(panel, new Rect(pad, y, width - 2 * pad, 16), text, Dim);
                return y - 18;
            }

            float inner = width - 2 * pad, y0 = -pad;
            if (!m.Filter)
            {
                y0 = Caption(T("Mirror"), y0);
                float half = (inner - Gap) / 2;
                Button(panel, new Rect(pad, y0, half, row), T("Horizontal"), m.MirrorH);
                Button(panel, new Rect(pad + half + Gap, y0, half, row), T("Vertical"), m.MirrorV);
                y0 -= row + Gap;
                Check(T("Preserve beats"), pad, y0, inner, m.Beats, m.ToggleBeats);
                y0 -= row + 8;
            }

            y0 = Caption(T(m.Filter ? "Paste filter" : "Copy"), y0);
            const float all = 40, none = 46;
            float master = inner - all - none - 2 * Gap;
            bool events = m.Events;
            Check(T("Events"), pad, y0, master, () => events, m.ToggleEvents);
            Button(panel, new Rect(pad + master + Gap, y0, all, row), T("All"), () => { m.All(); repaint(); });
            Button(panel, new Rect(pad + master + all + 2 * Gap, y0, none, row), T("None"), () => { m.None(); repaint(); });
            y0 -= row + Gap;

            if (events)
            {
                if (m.Groups.Count == 0)
                {
                    Text(panel, new Rect(pad + indent, y0, inner - indent, row), T("(no events)"), Dim);
                    y0 -= row + Gap;
                }
                foreach (var g in m.Groups)
                {
                    var types = g.Types;
                    Check(g.Name, pad + indent, y0, inner - indent, () => types.TrueForAll(t => m.On(t)), () => m.ToggleGroup(types));
                    y0 -= row + Gap;
                    foreach (int type in types)
                    {
                        int t = type;
                        float w = inner - 2 * indent;
                        var cell = Check(m.Name(t), pad + 2 * indent, y0, w, () => m.On(t), () => m.Toggle(t));
                        // Bulk edit acts on the chart; the paste filter describes the clipboard.
                        if (!m.Filter && m.Bulk != null)
                        {
                            var bulk = ui.Cell(cell.transform, new Rect(w - 67, -3, 64, row - 6), font, T("Bulk edit"),
                                TextAnchor.MiddleCenter, true, false);
                            bulk.color = PrimaryFill;
                            bulk.GetComponentInChildren<TextMeshProUGUI>().color = ui.Skin[Role.Text];
                            click(bulk.gameObject, () => m.Bulk(t));
                            bulk.gameObject.SetActive(false);
                            cell.gameObject.AddComponent<Reveal>().Target = bulk.gameObject;
                        }
                        y0 -= row + Gap;
                    }
                }
            }

            y0 -= 4;
            if (!m.Filter)
            {
                float half = (inner - Gap) / 2;
                if (m.OneShot)
                {
                    Button(panel, new Rect(pad, y0, half, row + 2), T(m.Cut ? "Cut" : "Copy"), m.Copy, true);
                    Button(panel, new Rect(pad + half + Gap, y0, half, row + 2), T("Cancel"), m.Cancel);
                }
                else
                {
                    Button(panel, new Rect(pad, y0, half, row + 2), T("Copy"), m.Copy);
                    var del = Button(panel, new Rect(pad + half + Gap, y0, half, row + 2), T("Delete"), m.Delete);
                    del.GetComponent<PrismLib.UI.RoundedRectGraphic>().color = Color.Lerp(ui.Skin[Role.Panel], ui.Skin[Role.Danger], .4f);
                }
                y0 -= row + 2 + pad;
            }
            else
            {
                // Credit: the event save/copy/paste concept came from EditorCustomModules.
                var credit = Text(panel, new Rect(pad, y0, inner, 24), T("Event save inspired by EditorCustomModules"), Dim, true);
                credit.fontSize = 9;
                y0 -= 26 + pad - 4;
            }
            paint();
            return -y0;
        }

        // Shows Target while the pointer is over the row; Target sits inside it, so reaching it never leaves.
        internal sealed class Reveal : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
        {
            internal GameObject Target;
            public void OnPointerEnter(PointerEventData e) { if (Target) Target.SetActive(true); }
            public void OnPointerExit(PointerEventData e) { if (Target) Target.SetActive(false); }
        }

        internal sealed class TrayEvent
        {
            internal string Title;
            internal Sprite Icon;
            internal bool Editing;
            internal Action Toggle, Remove;
            internal Action<GameObject> Hook;     // drag source, hover tip
            internal Func<float, float> Inline;   // the event's own rows while Editing; returns the next y
        }

        internal sealed class TrayFolder
        {
            internal string Label;
            internal bool Open;
            internal List<Sprite> Icons = new List<Sprite>();
            internal List<TrayEvent> Events = new List<TrayEvent>();
            internal Action Toggle, Remove, Save;
            internal Action<GameObject> Hook;
            internal Action<PrismLib.UI.RoundedRectGraphic, float, float> Placed;   // head, top and bottom: the drop span
        }

        internal sealed class Preset
        {
            internal string Name;
            internal int Count;
            internal bool Loaded, Renaming;
            internal Action Remove;
            internal Action<string> Rename;
            internal Action<GameObject> Hook;     // load on press, rename on right click
        }

        // The Inspector window: this session's folders over the saved presets.
        internal float Tray(Transform body, float width, IList<TrayFolder> folders, IList<Preset> presets, Action save)
        {
            const float pad = 8, del = 22, keep = 40, indent = 16;
            float w = width - 2 * pad, y = -pad;
            float Header(string text, float at)
            {
                Text(body, new Rect(pad + 2, at, w, 18), text, Dim).fontStyle = FontStyles.Bold;
                return at - 20;
            }
            GameObject Strip(float x, float at, float rw, Role role)
            {
                var go = ui.Place(body, "Row", new Rect(x, at, rw, Row));
                ui.Plate(go, role);
                return go;
            }
            void Small(GameObject row, float right, float bw, string label, Action press, string hint)
            {
                float rw = ((RectTransform)row.transform).sizeDelta.x;
                var cell = ui.Cell(row.transform, new Rect(rw - right - bw, -2, bw, del), font, label, TextAnchor.MiddleCenter, true, false);
                cell.GetComponentInChildren<TextMeshProUGUI>().color = Dim;
                click(cell.gameObject, press);
                tip(cell.gameObject, hint);
            }
            void Icon(GameObject row, Sprite sprite, float x)
            {
                if (sprite == null) return;
                var icon = ui.Place(row.transform, "I", new Rect(x, -5, 16, 16)).AddComponent<Image>();
                icon.sprite = sprite;
                icon.preserveAspect = true;
                icon.raycastTarget = false;
            }

            y = Header(T("This session"), y);
            if (folders.Count == 0)
            {
                var hint = Text(body, new Rect(pad, y, w, Row * 2), T("Drag events here from the event panel — select several to take them all as one folder"), Dim, true);
                hint.overflowMode = TextOverflowModes.Overflow;
                y -= Row * 2;
            }
            foreach (var f in folders)
            {
                float top = y + Gap / 2;
                var head = Strip(pad, y, w, f.Open ? Role.RowHover : Role.Row);
                Text(head.transform, new Rect(4, 0, 14, Row), f.Open ? "▾" : "▸", Ink).alignment = TextAlignmentOptions.Center;
                float x = 20;
                foreach (var icon in f.Icons) { Icon(head, icon, x); x += 17; }
                Text(head.transform, new Rect(x + 4, 0, w - x - del - keep - 12, Row), f.Label, Ink).overflowMode = TextOverflowModes.Ellipsis;
                click(head, f.Toggle);
                f.Hook?.Invoke(head);
                Small(head, 2, del, "×", f.Remove, T("Remove"));
                Small(head, del + 6, keep, T("Save"), f.Save, T("Keep this folder as a saved preset"));
                y -= Row + Gap;
                if (f.Open)
                    foreach (var e in f.Events)
                    {
                        var row = Strip(pad + indent, y, w - indent, e.Editing ? Role.RowHover : Role.Row);
                        Icon(row, e.Icon, 6);
                        Text(row.transform, new Rect(28, 0, w - indent - 28 - del - 8, Row), e.Title, Ink)
                            .overflowMode = TextOverflowModes.Ellipsis;
                        click(row, e.Toggle);
                        e.Hook?.Invoke(row);
                        Small(row, 2, del, "×", e.Remove, T("Remove"));
                        y -= Row + Gap;
                        if (e.Editing && e.Inline != null) y = e.Inline(y) - 4;
                    }
                f.Placed?.Invoke(head.GetComponent<PrismLib.UI.RoundedRectGraphic>(), top, y + Gap / 2);
            }

            y = Header(T("Saved presets"), y - Gap * 2);
            if (presets.Count == 0)
            {
                Text(body, new Rect(pad, y, w, Row), T("(none — capture a tile, then Save)"), Dim);
                y -= Row + Gap;
            }
            foreach (var p in presets)
            {
                var row = Strip(pad, y, w, p.Loaded ? Role.PanelBorder : Role.Row);
                if (p.Renaming)
                {
                    var field = ui.Field(row.transform, new Rect(0, 0, w - 30, Row), font, p.Name, TextAnchor.MiddleLeft);
                    field.onEndEdit.AddListener(v => p.Rename(v));
                    field.Select();
                    field.ActivateInputField();
                }
                else
                {
                    Text(row.transform, new Rect(8, 0, w - 38, Row), p.Name + "  ·  " + p.Count, Ink);
                    p.Hook?.Invoke(row);
                }
                Small(row, 2, del, "×", p.Remove, T("Remove"));
                y -= Row + Gap;
            }
            Button(body, new Rect(pad, y, w, Row), T("+ Save capture"), save);
            return -(y - Row - pad);
        }

        // A placed rect re-anchored to stretch across its parent, `left`/`right` in from the edges.
        static void Span(GameObject go, float left, float right)
        {
            var r = (RectTransform)go.transform;
            float y = r.anchoredPosition.y, h = r.sizeDelta.y;
            r.anchorMax = new Vector2(1, 1);
            r.offsetMin = new Vector2(left, y - h);
            r.offsetMax = new Vector2(-right, y);
        }

        static void Fill(RectTransform r, Vector2 min, Vector2 max)
        {
            r.anchorMin = Vector2.zero;
            r.anchorMax = Vector2.one;
            r.offsetMin = min;
            r.offsetMax = max;
        }

        // A masked viewport inset by min/max and its top-anchored content; the host scrolls the content.
        internal RectTransform Scroller(Transform panel, Vector2 min, Vector2 max, float scroll, out RectTransform content)
        {
            var view = (RectTransform)ui.Place(panel, "View", default).transform;
            Fill(view, min, max);
            view.gameObject.AddComponent<RectMask2D>();
            var wheel = view.gameObject.AddComponent<Image>();
            wheel.color = new Color(0, 0, 0, .01f);
            content = (RectTransform)ui.Place(view, "Content", default).transform;
            content.anchorMax = new Vector2(1, 1);
            content.pivot = new Vector2(.5f, 1);
            content.anchoredPosition = new Vector2(0, scroll);
            return view;
        }

        // `live` reports every keystroke; otherwise only the committed text (Enter or leaving).
        TMP_InputField Search(Transform parent, Rect bounds, string value, string hint, Action<string> changed, bool live = true)
        {
            var box = ui.Field(parent, bounds, font, value, TextAnchor.MiddleLeft);
            float pad = ui.Skin.Sizes.ControlPad;
            // A magnifier, so the field reads as a search box and not as a heading over the list.
            const float ico = 14f, icoGap = 5f;
            var glass = PanelKit.Icon(box.gameObject, "search", Dim, ico);
            var gr = glass.rectTransform;
            gr.anchorMin = gr.anchorMax = gr.pivot = new Vector2(0f, .5f);
            gr.anchoredPosition = new Vector2(pad - 1f, 0f);
            box.textComponent.rectTransform.offsetMin += new Vector2(ico + icoGap - 1f, 0f);
            var ghost = Text(box.transform, default, hint, Dim);
            Fill(ghost.rectTransform, new Vector2(pad + ico + icoGap - 1f, 0), new Vector2(-pad, 0));
            ghost.raycastTarget = false;
            box.placeholder = ghost;
            if (live) box.onValueChanged.AddListener(v => changed(v ?? ""));
            else box.onEndEdit.AddListener(v => changed(v ?? ""));
            return box;
        }

        internal sealed class Category
        {
            internal string Name;
            internal Sprite Icon;
            internal Action Pick;
        }

        internal sealed class Stamp
        {
            internal string Name;
            internal Sprite Icon;
            internal bool Armed;
            internal Action Arm;
        }

        internal const float SelectorRail = 34, SelectorRow = 26;

        // The event selector's persistent shell: search, category rail and list viewport. Only
        // SelectorList rebuilds, so typing never destroys the field.
        internal TMP_InputField Selector(Transform panel, float pad, string search, Action<string> changed,
            IList<Category> cats, List<PrismLib.UI.RoundedRectGraphic> rail, float scroll,
            out RectTransform view, out RectTransform content)
        {
            var box = Search(panel, new Rect(pad, -34, 0, 26), search, T("Search events"), changed);
            Span(box.gameObject, pad, pad);
            rail.Clear();
            float y = -66, side = SelectorRail - 4;
            foreach (var c in cats)
            {
                var cell = ui.Place(panel, "Cat", new Rect(pad, y, side, side));
                rail.Add(ui.Plate(cell, Role.Row));
                if (c.Icon != null)
                {
                    var img = ui.Place(cell.transform, "I", default).AddComponent<Image>();
                    img.sprite = c.Icon;
                    img.raycastTarget = false;
                    IconFit.Centre(img, RailIcon);
                }
                else
                    Text(cell.transform, new Rect(0, 0, side, side), c.Name.Substring(0, 1), Ink).alignment = TextAlignmentOptions.Center;
                tip(cell, c.Name);
                click(cell, c.Pick);
                y -= SelectorRail;
            }
            // A hairline 6 off the rail, the rows 6 past it (3 in from the viewport); their right edge on the search field's.
            var sep = (RectTransform)ui.Place(panel, "RailSep", default).transform;
            sep.anchorMin = Vector2.zero; sep.anchorMax = new Vector2(0, 1);
            sep.offsetMin = new Vector2(pad + side + 6, 8); sep.offsetMax = new Vector2(pad + side + 7, -66);
            var line = sep.gameObject.AddComponent<Image>();
            line.color = ui.Skin[Role.Line];
            line.raycastTarget = false;
            view = Scroller(panel, new Vector2(pad + side + 10, 8), new Vector2(-(pad - 3), -64), scroll, out content);
            return box;
        }

        internal void PaintRail(IList<PrismLib.UI.RoundedRectGraphic> rail, int cat, bool searching)
        {
            var off = ui.Skin[Role.Row];
            if (searching) off.a *= .5f;
            for (int i = 0; i < rail.Count; i++)
                if (rail[i] != null) rail[i].color = !searching && i == cat ? ui.Skin[Role.PanelBorder] : off;
        }

        // Returns the content height. `filters` pins the filter manager above the list.
        /* `heading` names what the list shows (the category, or a search's hits), so the icon
           rail needs no hover to read. Digits 1–9 pick the first nine rows: they sit at the row's
           right edge as a muted key hint, not as a "1." in front of every name. `recent` (events
           placed lately, from any category) fills the space under a short list. */
        internal float SelectorList(Transform content, IList<Stamp> rows, Action filters,
            string heading = null, IList<Stamp> recent = null)
        {
            const float gap = 3, headH = 20;
            float y = -2;
            GameObject Line(string name, Role role)
            {
                var go = ui.Place(content, name, new Rect(0, y, 0, SelectorRow));
                Span(go, 0, 6);
                ui.Plate(go, role);
                return go;
            }
            void Head(string text)
            {
                var h = Text(content, new Rect(0, y, 0, headH), text, Dim);
                Span(h.gameObject, 4, 6);
                h.overflowMode = TextOverflowModes.Ellipsis;
                y -= headH;
            }
            void Put(Stamp s, int key)
            {
                var row = Line("Evt", s.Armed ? Role.PanelBorder : Role.Row);
                if (s.Icon != null)
                {
                    float side = SelectorRow - 8;
                    var img = ui.Place(row.transform, "I", new Rect(5, -4, side, side)).AddComponent<Image>();
                    img.sprite = s.Icon;
                    img.preserveAspect = true;
                    img.raycastTarget = false;
                }
                var t = Text(row.transform, default, s.Name, Ink);
                Fill(t.rectTransform, new Vector2(SelectorRow + 2, 0), new Vector2(key > 0 ? -22 : -4, 0));
                t.overflowMode = TextOverflowModes.Ellipsis;
                if (key > 0)
                {
                    var k = Text(row.transform, default, key.ToString(), Dim);
                    Fill(k.rectTransform, new Vector2(4, 0), new Vector2(-8, 0));
                    k.alignment = TextAlignmentOptions.Right;
                }
                click(row, s.Arm);
                y -= SelectorRow + gap;
            }
            if (!string.IsNullOrEmpty(heading)) Head(heading);
            if (filters != null)
            {
                var row = Line("FilterManager", Role.RowHover);
                var t = Text(row.transform, default, T("Filter manager") + "  ›", Ink);
                Fill(t.rectTransform, new Vector2(8, 0), new Vector2(-4, 0));
                click(row, filters);
                y -= SelectorRow + gap;
            }
            for (int i = 0; i < rows.Count; i++) Put(rows[i], i < 9 ? i + 1 : 0);
            if (recent != null && recent.Count > 0)
            {
                y -= 10;
                Head(T("Recently used"));
                foreach (var s in recent) Put(s, 0);
            }
            return -y + 4;
        }

        internal sealed class Bulk
        {
            internal int Targets, Changed;
            internal string Tags;
            internal Action<string> SetTags, Op;
            internal Action<TMP_InputField> Bind;   // tag completion and refocus, which need the game
            internal Func<float, float> Fields;     // the template's settings rows; returns the next y
            internal Action Apply, Reset;
        }

        // Returns the content height.
        internal float BulkEdit(Transform content, float width, Bulk m)
        {
            const float pad = 10, row = 24, gap = 5, op = 40;
            float w = width - pad * 2, y = -2;
            Text(content, new Rect(pad, y, w, row), m.Targets + " " + T("matching events") + " · "
                + m.Changed + " " + T("field(s) set"), Dim);
            y -= row + gap;
            Text(content, new Rect(pad, y, w, 16), T("Tag filter (blank = all)"), Dim);
            y -= 18;
            float field = w - (op + gap) * 3;
            var tags = ui.Field(content, new Rect(pad, y, field, row), font, m.Tags, TextAnchor.MiddleLeft);
            tags.onEndEdit.AddListener(v => m.SetTags(v ?? ""));
            m.Bind?.Invoke(tags);
            string[] ops = { "AND", "OR", "NOT" };
            for (int i = 0; i < ops.Length; i++)
            {
                string o = ops[i];
                Button(content, new Rect(pad + field + gap + i * (op + gap), y, op, row), o, () => m.Op(o));
            }
            y -= row + gap + 4;
            y = m.Fields(y) - 6;
            var apply = ui.Cell(content, new Rect(pad, y, w, row + 4), font, T("Apply to") + " " + m.Targets,
                TextAnchor.MiddleCenter, true, false);
            if (m.Changed > 0 && m.Targets > 0)
            {
                apply.color = PrimaryFill;
                apply.GetComponentInChildren<TextMeshProUGUI>(true).color = ui.Skin[Role.Text];
            }
            click(apply.gameObject, m.Apply);
            y -= row + 4 + gap;
            Button(content, new Rect(pad, y, w, row), T("Reset fields"), m.Reset);
            y -= row + gap;
            return -y + 6;
        }

        // Event list tiers: selection beats an open group, which beats a closed group, then a leaf.
        internal Color EventTint(bool selected, bool open, bool group)
            => ui.Skin[selected ? Role.PanelBorder : open ? Role.RowAlt : group ? Role.RowHover : Role.Row];

        Color DangerFill => Color.Lerp(ui.Skin[Role.Panel], ui.Skin[Role.Danger], .22f);

        static void Pin(GameObject go, float x, float side)
        {
            var r = (RectTransform)go.transform;
            r.anchorMin = r.anchorMax = r.pivot = new Vector2(0, .5f);
            r.anchoredPosition = new Vector2(x, 0);
            r.sizeDelta = new Vector2(side, side);
        }

        Image Icon(Transform parent, Sprite sprite, float x, float side)
        {
            var go = ui.Place(parent, "I", default);
            Pin(go, x, side);
            var img = go.AddComponent<Image>();
            img.sprite = sprite;
            img.preserveAspect = true;
            img.raycastTarget = false;
            return img;
        }

        // An event row: a disclosure button (with the type icon) when `toggle` is set, else the icon
        // alone; the title; and the tag/value preview right-aligned after it. Shared with the VFX window.
        internal PrismLib.UI.RoundedRectGraphic EventHeader(Transform parent, Rect bounds, string title, string preview,
            bool expanded, Sprite icon, Action select, Action toggle)
        {
            const float disc = 28, discIcon = 48, chevron = 20, side = 16;
            var bg = ui.Cell(parent, bounds, font, title, TextAnchor.MiddleLeft, false, false);
            click(bg.gameObject, select);
            bool disclose = toggle != null;
            float dw = disclose ? (icon != null ? discIcon : disc) : (icon != null ? side + 6 : 0);
            var title0 = bg.GetComponentInChildren<TextMeshProUGUI>();
            title0.rectTransform.offsetMin = new Vector2(dw + 8, title0.rectTransform.offsetMin.y);
            if (disclose)
            {
                // a visible button, not a glyph-sized hit zone; it takes the click before the row
                var d = ui.Place(bg.transform, "D", default);
                var dr = (RectTransform)d.transform;
                dr.anchorMin = Vector2.zero;
                dr.anchorMax = new Vector2(0, 1);
                dr.offsetMin = new Vector2(2, 2);
                dr.offsetMax = new Vector2(2 + dw, -2);
                var wash = Ink;
                wash.a = expanded ? .16f : .09f;
                ui.Plate(d, Role.Row).color = wash;
                click(d, toggle);
                tip(d, T(expanded ? "Collapse" : "Expand"));
                var v = Text(d.transform, default, expanded ? "▾" : "▸", Ink);
                var vr = v.rectTransform;
                vr.anchorMin = Vector2.zero;
                vr.anchorMax = new Vector2(0, 1);
                vr.offsetMin = Vector2.zero;
                vr.offsetMax = new Vector2(chevron, 0);
                v.alignment = TextAlignmentOptions.Center;
                v.fontSize = 13;
                v.raycastTarget = false;
                if (icon != null) Icon(d.transform, icon, chevron, side);
            }
            else if (icon != null) Icon(bg.transform, icon, 6, side);
            if (!string.IsNullOrEmpty(preview))
            {
                var p = Text(bg.transform, default, preview, Dim);
                Fill(p.rectTransform, Vector2.zero, new Vector2(-8, 0));
                p.fontSize = 11;
                p.alignment = TextAlignmentOptions.MidlineRight;
                p.overflowMode = TextOverflowModes.Ellipsis;
                p.raycastTarget = false;
                var follow = bg.gameObject.AddComponent<AfterTitle>();
                follow.Title = title0;
                follow.Preview = p.rectTransform;
                follow.Start = dw + 20;
                follow.Width = bounds.width;
                follow.Place(title0.GetPreferredValues(title).x);
            }
            return bg;
        }

        /* Keeps a row's preview clear of its title. The width measured while building can come out
           short (seen with Korean titles), so this re-places it from what the title renders. */
        internal sealed class AfterTitle : MonoBehaviour
        {
            internal TMP_Text Title;
            internal RectTransform Preview;
            internal float Start, Width;
            float seen = -1;

            internal void Place(float titleW)
            {
                if (Mathf.Abs(titleW - seen) < .5f) return;
                seen = titleW;
                float left = Start + Mathf.Min(titleW, Width);
                Preview.offsetMin = new Vector2(left, 0);
                bool room = Width - 8 - left >= 28;
                if (Preview.gameObject.activeSelf != room) Preview.gameObject.SetActive(room);
            }

            void LateUpdate()
            {
                if (Title == null || Preview == null) return;
                float w = Title.renderedWidth;
                if (w > 0) Place(Mathf.Max(w, Title.preferredWidth));
            }
        }

        internal sealed class Selection
        {
            internal int Count, Total;
            internal Action Clear, Edit, Copy, Delete, Folder, DeleteAll;
        }

        // The event list's top bar: what is selected and what to do with it, then the tile-wide row.
        internal float SelectionBar(Transform content, float width, float y, Selection m)
        {
            const float pad = 10, row = 24, gap = 5;
            float w = width - pad * 2, quarter = (w - gap * 3) / 4;
            bool live = m.Count > 0;
            var count = ui.Cell(content, new Rect(pad, y, quarter, row), font, m.Count + " " + T("selected"),
                TextAnchor.MiddleCenter, false, live);
            click(count.gameObject, m.Clear);
            var edit = Button(content, new Rect(pad + quarter + gap, y, quarter, row), T("Edit"), m.Edit);
            tip(edit, T("Edit the selected events' settings together"));
            var copy = Button(content, new Rect(pad + (quarter + gap) * 2, y, quarter, row), T("Copy"), m.Copy);
            var del = Button(content, new Rect(pad + (quarter + gap) * 3, y, quarter, row), T("Delete"), m.Delete);
            var delText = del.GetComponentInChildren<TextMeshProUGUI>();
            delText.color = ui.Skin[Role.Danger];
            if (live) del.GetComponent<PrismLib.UI.RoundedRectGraphic>().color = DangerFill;
            else
                foreach (var go in new[] { edit, copy, del })
                {
                    var t = go.GetComponentInChildren<TextMeshProUGUI>();
                    var c = t.color;
                    c.a = .35f;
                    t.color = c;
                }
            y -= row + gap;
            float half = (w - gap) / 2;
            tip(Button(content, new Rect(pad, y, half, row), T("+ Folder"), m.Folder),
                T("A new folder here, holding the selected events"));
            var all = Button(content, new Rect(pad + half + gap, y, half, row), T("Delete all events") + " (" + m.Total + ")", m.DeleteAll);
            all.GetComponent<PrismLib.UI.RoundedRectGraphic>().color = DangerFill;
            all.GetComponentInChildren<TextMeshProUGUI>().color = ui.Skin[Role.Danger];
            return y - row - gap;
        }

        // Full width and accent, faded until something changed.
        internal float ApplyEdits(Transform content, float width, float y, int changes, Action apply)
        {
            const float pad = 10, row = 24, gap = 5;
            var b = ui.Cell(content, new Rect(pad, y, width - pad * 2, row + 4), font,
                T("Apply edits") + (changes > 0 ? " (" + changes + ")" : ""), TextAnchor.MiddleCenter, true, false);
            var fill = PrimaryFill;
            var ink = ui.Skin[Role.Text];
            if (changes == 0) { fill.a = .3f; ink.a = .5f; }
            b.color = fill;
            var t = b.GetComponentInChildren<TextMeshProUGUI>();
            t.color = ink;
            t.fontStyle = FontStyles.Bold;
            click(b.gameObject, apply);
            tip(b.gameObject, T("Write these settings into every selected event (one undo step) and close this page"));
            return y - (row + 4 + gap);
        }

        // A control that can't act yet: plain plate, faded caption.
        void Fade(GameObject go)
        {
            go.GetComponent<PrismLib.UI.RoundedRectGraphic>().color = ui.Skin[Role.Row];
            var t = go.GetComponentInChildren<TextMeshProUGUI>();
            var c = t.color;
            c.a = .35f;
            t.color = c;
        }

        void Danger(GameObject go, bool live)
        {
            var t = go.GetComponentInChildren<TextMeshProUGUI>();
            t.color = ui.Skin[Role.Danger];
            if (live) go.GetComponent<PrismLib.UI.RoundedRectGraphic>().color = DangerFill;
            else Fade(go);
        }

        TextMeshProUGUI Caption(Transform parent, string text, Color ink, float size, TextAlignmentOptions align,
            Vector2 min, Vector2 max)
        {
            var t = Text(parent, default, text, ink);
            Fill(t.rectTransform, min, max);
            t.fontSize = size;
            t.alignment = align;
            t.overflowMode = TextOverflowModes.Ellipsis;
            t.raycastTarget = false;
            return t;
        }

        // ── inspector tab rail ──

        internal sealed class RailTab
        {
            internal Sprite Icon;
            internal Color Category;
            internal Action Pick;
            internal Action<GameObject> Hook;   // right-click delete, in the game
        }

        internal const float TabCell = 34, TabGap = 6, TabPad = 7;
        // The opaque size of every icon on a category rail (IconFit), whatever margin its sprite has.
        internal const float RailIcon = 18;

        // The game's inspector tabs as a column of icon cells, each edged in its category colour.
        internal RectTransform TabRail(Transform parent, IList<RailTab> tabs, List<PrismLib.UI.RoundedRectGraphic> cells)
        {
            var rail = (RectTransform)ui.Place(parent, "EventTabRail", default).transform;
            rail.anchorMin = rail.anchorMax = new Vector2(.5f, .5f);
            rail.pivot = new Vector2(1, 1);   // top-right pinned where the game column sits
            rail.sizeDelta = new Vector2(TabCell + TabPad * 2, tabs.Count * (TabCell + TabGap) - TabGap + TabPad * 2);
            var frame = ui.Plate(rail.gameObject, Role.Panel);
            frame.BorderWidth = 1;
            frame.BorderColor = ui.Skin[Role.Line];
            cells.Clear();
            for (int i = 0; i < tabs.Count; i++)
            {
                var tab = tabs[i];
                var cell = ui.Place(rail, "Tab" + i, new Rect(TabPad, -TabPad - i * (TabCell + TabGap), TabCell, TabCell));
                var plate = ui.Plate(cell, Role.RowHover);
                var edge = tab.Category;
                edge.a = .85f;
                plate.BorderWidth = 1;
                plate.BorderColor = edge;
                cells.Add(plate);
                if (tab.Icon != null)
                {
                    var img = ui.Place(cell.transform, "Icon", default).AddComponent<Image>();
                    img.sprite = tab.Icon;
                    img.raycastTarget = false;
                    IconFit.Centre(img, RailIcon);
                }
                click(cell, tab.Pick);
                tab.Hook?.Invoke(cell);
            }
            return rail;
        }

        // The open tab fills with its category colour; a collapsed inspector (-1) fills none.
        internal void PaintTabs(IList<PrismLib.UI.RoundedRectGraphic> cells, IList<Color> categories, int open)
        {
            for (int i = 0; i < cells.Count; i++)
            {
                if (cells[i] == null) continue;
                var c = categories[i];
                c.a = .4f;
                cells[i].color = i == open ? c : ui.Skin[Role.RowHover];
            }
        }

        // Several events of one type on the tile: numbered (or named) chips hanging off the rail's
        // left edge pick one directly. The host moves the box beside the open tab.
        internal RectTransform Chips(Transform rail, IList<string> labels, Action<int> pick, List<PrismLib.UI.RoundedRectGraphic> chips)
        {
            const float gap = 4, pad = 6, row = 26, most = 360;
            int count = labels.Count, rows = 1;
            var widths = new float[count];
            var rowOf = new int[count];
            var xOf = new float[count];
            float x = pad, width = 0;
            for (int i = 0; i < count; i++)
            {
                widths[i] = Mathf.Clamp(labels[i].Length * 7 + 12, 22, 130);
                if (x + widths[i] > most && x > pad) { rows++; x = pad; }
                rowOf[i] = rows - 1;
                xOf[i] = x;
                x += widths[i] + gap;
                width = Mathf.Max(width, x - gap + pad);
            }
            var box = (RectTransform)ui.Place(rail, "InstanceChips", default).transform;
            box.anchorMin = box.anchorMax = new Vector2(0, 1);
            box.pivot = new Vector2(1, .5f);
            box.sizeDelta = new Vector2(width, rows * row + 6);
            var frame = ui.Plate(box.gameObject, Role.Panel);
            frame.BorderWidth = 1;
            frame.BorderColor = ui.Skin[Role.Line];
            chips.Clear();
            for (int i = 0; i < count; i++)
            {
                int n = i;
                var chip = ui.Place(box, "C" + i, new Rect(xOf[i], -4 - rowOf[i] * row, widths[i], 22));
                chips.Add(ui.Plate(chip, Role.Row));
                Caption(chip.transform, labels[i], Ink, 11.5f, TextAlignmentOptions.Center, Vector2.zero, Vector2.zero);
                click(chip, () => pick(n));
            }
            return box;
        }

        internal void PaintChips(IList<PrismLib.UI.RoundedRectGraphic> chips, int current)
        {
            for (int i = 0; i < chips.Count; i++)
                if (chips[i] != null) chips[i].color = ui.Skin[i == current ? Role.PanelBorder : Role.Row];
        }

        // ‹ n/m › for counts too large for chips; the host fills the label from the game.
        internal TextMeshProUGUI CyclePill(Transform rail, Action prev, Action next, out RectTransform pill)
        {
            pill = (RectTransform)ui.Place(rail, "CyclePill", default).transform;
            pill.anchorMin = pill.anchorMax = new Vector2(0, 1);
            pill.pivot = new Vector2(1, .5f);
            pill.sizeDelta = new Vector2(92, 26);
            var frame = ui.Plate(pill.gameObject, Role.Panel);
            frame.BorderWidth = 1;
            frame.BorderColor = ui.Skin[Role.Line];
            for (int side = 0; side < 2; side++)
            {
                bool forward = side == 1;
                var end = (RectTransform)ui.Place(pill, forward ? "Next" : "Prev", default).transform;
                end.anchorMin = end.anchorMax = new Vector2(side, .5f);
                end.pivot = new Vector2(.5f, .5f);
                end.anchoredPosition = new Vector2(forward ? -12 : 12, 0);
                end.sizeDelta = new Vector2(22, 26);
                end.gameObject.AddComponent<Image>().color = Color.clear;   // the whole end is the hit area
                var glyph = Caption(end, "›", Dim, 15, TextAlignmentOptions.Center, Vector2.zero, Vector2.zero);
                glyph.overflowMode = TextOverflowModes.Overflow;
                glyph.rectTransform.pivot = new Vector2(.5f, .5f);   // turn in place, not about a corner
                glyph.rectTransform.localRotation = Quaternion.Euler(0, 0, forward ? 0 : 180);   // "‹" isn't in the user fonts
                click(end.gameObject, forward ? next : prev);
            }
            return Caption(pill, "", Ink, 13, TextAlignmentOptions.Center, new Vector2(22, 0), new Vector2(-22, 0));
        }

        // ── artist picker ──

        internal sealed class Artist
        {
            internal string Name, Badge;
            internal Color Tint;   // the game's own badge colours
            internal Action Pick;
        }

        internal const float ArtistRow = 26, ArtistPad = 4;

        // The suggestion popup under the artist field; `rows` null shows the fetch in flight,
        // with its label returned for the host to animate.
        internal GameObject ArtistPopup(Transform canvas, float width, IList<Artist> rows, out TextMeshProUGUI loading)
        {
            loading = null;
            int count = rows == null ? 1 : rows.Count;
            var popup = ui.Place(canvas, "Popup", new Rect(0, 0, width, count * ArtistRow + ArtistPad * 2));
            var frame = ui.Plate(popup, Role.Panel);
            frame.BorderWidth = 1;
            frame.BorderColor = ui.Skin[Role.Line];
            if (rows == null)
            {
                loading = Caption(popup.transform, T("Fetching artist list"), Dim, 12, TextAlignmentOptions.MidlineLeft,
                    new Vector2(8, 0), new Vector2(-8, 0));
                return popup;
            }
            float y = -ArtistPad;
            foreach (var a in rows)
            {
                var row = ui.Place(popup.transform, "A", new Rect(0, y, width, ArtistRow));
                ui.Plate(row, Role.Row).color = Color.clear;
                // plate and label on separate objects: one CanvasRenderer can't serve both
                var badge = ui.Place(row.transform, "B", default);
                var plate = ui.Plate(badge, Role.Row);
                plate.color = a.Tint;
                plate.raycastTarget = false;
                float lum = a.Tint.r * .299f + a.Tint.g * .587f + a.Tint.b * .114f;
                var ink = lum > .6f ? new Color(.08f, .08f, .1f, 1) : Ink;
                var label = Caption(badge.transform, a.Badge, ink, 10.5f, TextAlignmentOptions.Center, Vector2.zero, Vector2.zero);
                float bw = Mathf.Clamp(label.GetPreferredValues(a.Badge).x + 10, 30, width * .45f);
                var br = (RectTransform)badge.transform;
                br.anchorMin = br.anchorMax = br.pivot = new Vector2(1, .5f);
                br.anchoredPosition = new Vector2(-4, 0);
                br.sizeDelta = new Vector2(bw, ArtistRow - 8);
                Caption(row.transform, a.Name, Ink, 12, TextAlignmentOptions.MidlineLeft, new Vector2(8, 0), new Vector2(-(bw + 10), 0))
                    .richText = false;
                click(row, a.Pick);
                y -= ArtistRow;
            }
            return popup;
        }

        // ── level settings ──

        internal sealed class Tab
        {
            internal string Name, Glyph;   // Glyph stands in for a missing icon on the collapsed rail
            internal Sprite Icon;
            internal Action Pick;
        }

        // The tab rail down the left and the settings viewport beside it; FitTabs re-sizes both.
        internal RectTransform TabbedShell(Transform panel, float top, float railW, float scroll,
            out RectTransform view, out RectTransform content)
        {
            var rail = (RectTransform)ui.Place(panel, "Rail", default).transform;
            rail.anchorMin = Vector2.zero;
            rail.anchorMax = new Vector2(0, 1);
            view = Scroller(panel, Vector2.zero, Vector2.zero, scroll, out content);
            FitTabs(rail, view, top, railW);
            return rail;
        }

        internal void FitTabs(RectTransform rail, RectTransform view, float top, float railW)
        {
            const float pad = 10;
            rail.offsetMin = new Vector2(pad, 3);
            rail.offsetMax = new Vector2(pad + railW, -top);
            view.offsetMin = new Vector2(pad + railW + pad, 3);
            view.offsetMax = new Vector2(-pad, -top);
        }

        internal void Tabs(RectTransform rail, IList<Tab> tabs, int current, bool collapsed)
        {
            const float row = 26, gap = 3;
            float y = 0;
            for (int i = 0; i < tabs.Count; i++)
            {
                var tab = tabs[i];
                var go = ui.Place(rail, "Tab", new Rect(0, y, 0, row));
                Span(go, 0, 0);
                ui.Plate(go, i == current ? Role.PanelBorder : Role.RowHover);
                if (tab.Icon != null)
                {
                    var img = Icon(go.transform, tab.Icon, 0, 18);
                    var r = img.rectTransform;
                    r.anchorMin = r.anchorMax = new Vector2(collapsed ? .5f : 0, .5f);
                    r.pivot = new Vector2(.5f, .5f);
                    r.anchoredPosition = new Vector2(collapsed ? 0 : 16, 0);
                    IconFit.Fit(img, collapsed ? RailIcon : 16);
                }
                else if (collapsed && tab.Glyph != null)   // drawn as tall as the icons around it
                    Caption(go.transform, tab.Glyph, Ink, RailIcon, TextAlignmentOptions.Center, Vector2.zero, Vector2.zero)
                        .fontStyle = FontStyles.Bold;
                if (!collapsed)
                    Caption(go.transform, tab.Name, Ink, 12, TextAlignmentOptions.MidlineLeft,
                        new Vector2(tab.Icon != null ? 29 : 8, 0), new Vector2(-6, 0));
                click(go, tab.Pick);
                y -= row + gap;
            }
        }

        internal enum Verdict { Unknown, Allowed, Partial, Declined }

        // The artist's permission at the top of the Level tab; a click shows the game's condition text.
        internal float Permission(Transform content, float width, float y, string verdictText, Verdict verdict,
            bool open, string detail, Action toggle)
        {
            const float pad = 10, row = 24, gap = 5;
            float w = width - pad * 2;
            var chip = ui.Cell(content, new Rect(pad, y, w, row), font,
                T("Artist permission") + ": " + verdictText + "   " + (open ? "▾" : "▸"), TextAnchor.MiddleLeft, false, false);
            var hue = verdict == Verdict.Allowed ? new Color(.42f, .78f, .48f)
                : verdict == Verdict.Partial ? new Color(.95f, .72f, .32f)
                : verdict == Verdict.Declined ? ui.Skin[Role.Danger] : ui.Skin[Role.Row];
            chip.color = verdict == Verdict.Unknown ? hue : Color.Lerp(ui.Skin[Role.Panel], hue, .28f);
            click(chip.gameObject, toggle);
            y -= row + gap;
            if (!open || string.IsNullOrEmpty(detail)) return y - gap;
            var box = ui.Place(content, "D", new Rect(pad, y, w, row));
            ui.Plate(box, Role.Row);
            var text = Caption(box.transform, detail, Dim, 11, TextAlignmentOptions.TopLeft, new Vector2(8, 4), new Vector2(-8, -4));
#if UNITY_6000_0_OR_NEWER
            text.textWrappingMode = TextWrappingModes.Normal;
#else
            text.enableWordWrapping = true;
#endif
            text.overflowMode = TextOverflowModes.Overflow;
            // measured, not estimated: the text is game-localized and the panel font swappable
            float h = Mathf.Max(row, text.GetPreferredValues(detail, w - 16, 0).y + 8);
            ((RectTransform)box.transform).sizeDelta = new Vector2(w, h);
            return y - h - gap * 2;
        }

        // ── decorations ──

        internal sealed class DecoBar
        {
            internal string Search;
            internal Action<string> Find;
            internal Action<TMP_InputField> Bind;   // tag completion, in the game
            internal bool Live, FolderPicked, Icons, ByTag, NameTag;
            internal Action<RectTransform> Add, MoveTo;   // open a dropdown under the button
            internal Action Duplicate, Delete, ToggleIcons, ToggleTags, ToggleNames, NewFolder, Rename;
        }

        // Search, then three rows of three: make/duplicate/delete, view options, folders.
        internal float DecoToolbar(Transform content, float width, float y, DecoBar m)
        {
            const float pad = 10, row = 24, gap = 5;
            float w = width - pad * 2, third = (w - gap * 2) / 3;
            var search = Search(content, new Rect(pad, y, w, row), m.Search, T("Search decorations"), m.Find, false);
            m.Bind?.Invoke(search);
            y -= row + gap;
            GameObject Cell(int col, string label, Action press)
                => Button(content, new Rect(pad + col * (third + gap), y, third, row), label, press);
            GameObject add = null;
            add = Cell(0, T("+ Decoration") + "  ▾", () => m.Add((RectTransform)add.transform));
            Cell(1, T("Duplicate"), m.Duplicate);
            Danger(Cell(2, T(m.FolderPicked ? "Delete folder" : "Delete"), m.Delete), m.Live);
            y -= row + gap;
            Cell(0, T(m.Icons ? "View: Icons" : "View: List"), m.ToggleIcons);
            Cell(1, T(m.ByTag ? "Group by tags: on" : "Group by tags: off"), m.ToggleTags);
            Cell(2, T(m.NameTag ? "Names: tag" : "Names: file"), m.ToggleNames);
            y -= row + gap;
            Cell(0, T("New folder"), m.NewFolder);
            GameObject move = null;
            move = Cell(1, T("Move to") + "  ▾", () => m.MoveTo((RectTransform)move.transform));
            if (!m.Live) Fade(move);
            var rename = Cell(2, T("Rename"), m.Rename);
            if (!m.FolderPicked) Fade(rename);
            return y - row - gap * 2;
        }

        // How much of a row's decorations are selected: all, some, or none.
        internal Color Picked(int selected, int of)
            => selected == 0 ? ui.Skin[Role.Row]
            : selected == of ? ui.Skin[Role.PanelBorder]
            : Color.Lerp(ui.Skin[Role.Row], ui.Skin[Role.PanelBorder], .5f);

        GameObject Primary(Transform parent, Rect bounds, string label, Action press)
        {
            var go = Button(parent, bounds, label, press);
            go.GetComponent<PrismLib.UI.RoundedRectGraphic>().color = PrimaryFill;
            go.GetComponentInChildren<TextMeshProUGUI>().color = ui.Skin[Role.Text];
            return go;
        }

        // The suite menu's lit tile (SapphireMenu.MuteTiles), as OverlayPalette's primary button: full accent glares.
        Color PrimaryFill => Color.Lerp(ui.Skin[Role.RowHover], ui.Skin[Role.Accent], .4f);

        // ── chart helper ──

        const float Step = 18;

        internal sealed class Onset
        {
            internal string Mark, Ms, Beats, Angle, Note;
            internal int Strength;   // 1-6 bars
            internal bool Precise, Target;
            internal Action Pick;
        }

        internal sealed class ChartHelp
        {
            internal string Status;   // set while the song isn't analysed: nothing else shows
            internal Action Analyse;
            internal string Tile, Target, Angle, PlaceLabel, Why;
            internal Action Place, NextOnset, Refresh;   // Place null: no angle (Why says why); NextOnset only once one is picked
            internal IList<Onset> Onsets;
            internal string Tolerance;
            internal Action<string> SetTolerance;
            internal Action Check;
            internal bool Checked;
            internal string CheckLine, CheckHint;
            internal IList<KeyValuePair<string, Action>> Findings;
        }

        float Section(Transform content, float w, float y, string title)
        {
            Text(content, new Rect(0, y, w, Step), title, ui.Skin[Role.Accent]);
            return y - Step - 2;
        }

        // The next tile's angle from the song's onsets, the onsets after it, and the mischart check.
        internal float ChartHelper(Transform content, float w, ChartHelp m, out TextMeshProUGUI status)
        {
            float y = -2;
            status = null;
            if (m.Status != null)
            {
                status = Text(content, new Rect(0, y, w, Row), m.Status, Dim);
                y -= Row + Gap;
                Button(content, new Rect(0, y, 120, Row), T("Analyse"), m.Analyse);
                return -(y - Row - Gap) + 6;
            }

            y = Section(content, w, y, T("Next tile"));
            if (m.Tile != null) { Text(content, new Rect(0, y, w, Step), m.Tile, Ink); y -= Step; }
            if (m.Place != null)
            {
                Text(content, new Rect(0, y, w, Step), m.Target, Dim);
                y -= Step;
                Text(content, new Rect(0, y, w, Step), m.Angle, Ink);
                y -= Step + Gap;
                float x = 0;
                Primary(content, new Rect(x, y, 120, Row), m.PlaceLabel, m.Place);
                x += 120 + Gap;
                if (m.NextOnset != null)
                {
                    Button(content, new Rect(x, y, 110, Row), T("Next onset"), m.NextOnset);
                    x += 110 + Gap;
                }
                Button(content, new Rect(x, y, 90, Row), T("Refresh"), m.Refresh);
                y -= Row + Gap;
            }
            else if (m.Why != null)
            {
                Text(content, new Rect(0, y, w, Step), m.Why, ui.Skin[Role.Danger]);
                y -= Step + Gap;
                Button(content, new Rect(0, y, 90, Row), T("Refresh"), m.Refresh);
                y -= Row + Gap;
            }

            if (m.Onsets.Count > 0)
            {
                y = Section(content, w, y, T("Onsets after this tile"));
                Text(content, new Rect(0, y, w, Step), T("♩ on the beat · ♪ half beat · ~ timed from the FFT frame only"), Dim);
                y -= Step;
                foreach (var o in m.Onsets)
                {
                    var row = ui.Cell(content, new Rect(0, y, w, Step), font, "", TextAnchor.MiddleLeft, true, o.Target);
                    click(row.gameObject, o.Pick);
                    var ink = o.Precise ? Ink : Dim;
                    Text(row.transform, new Rect(4, 0, 16, Step), o.Mark, ui.Skin[Role.Accent]);
                    Text(row.transform, new Rect(22, 0, 72, Step), o.Ms, ink);
                    Text(row.transform, new Rect(96, 0, 60, Step), o.Beats, ink);
                    Text(row.transform, new Rect(158, 0, 64, Step), o.Angle, ink);
                    Text(row.transform, new Rect(226, 0, 44, Step), o.Note, ink);
                    Text(row.transform, new Rect(274, 0, 70, Step), new string('■', Mathf.Clamp(o.Strength, 1, 6)), Dim);
                    y -= Step;
                }
                y -= Gap;
            }

            y = Section(content, w, y, T("Mischart check"));
            Text(content, new Rect(0, y, 110, Row), T("Tolerance (ms)"), Dim);
            var tolerance = ui.Field(content, new Rect(112, y, 64, Row), font, m.Tolerance, TextAnchor.MiddleLeft);
            tolerance.onEndEdit.AddListener(v => m.SetTolerance(v));
            Button(content, new Rect(184, y, 120, Row), T("Check chart"), m.Check);
            y -= Row + Gap;
            if (m.Checked)
            {
                if (m.CheckLine != null) { Text(content, new Rect(0, y, w, Step), m.CheckLine, Ink); y -= Step; }
                if (m.CheckHint != null) { Text(content, new Rect(0, y, w, Step), m.CheckHint, Dim); y -= Step; }
                foreach (var f in m.Findings)
                {
                    Button(content, new Rect(0, y, w, Step + 2), f.Key, f.Value).GetComponentInChildren<TextMeshProUGUI>()
                        .alignment = TextAlignmentOptions.MidlineLeft;
                    y -= Step + 4;
                }
            }
            return -y + 6;
        }

        // ── shape library ──

        internal sealed class ShapeItem
        {
            internal string Name;
            internal bool Selected;
            internal Action Pick, Delete;   // Delete null: built in
        }

        internal sealed class ShapeGroup
        {
            internal string Name;
            internal bool BuiltIn, Collapsed;
            internal Action Toggle, Delete;
            internal Action<string> Rename;
            internal IList<ShapeItem> Shapes;
        }

        const float ShapeRow = 24, Mini = 18;

        GameObject MiniButton(Transform row, float x, string label, Action press)
        {
            var b = Button(row, new Rect(x, -(ShapeRow - Mini) / 2, Mini, Mini), label, press);
            b.GetComponentInChildren<TextMeshProUGUI>().color = Dim;
            return b;
        }

        // Categories (folding, renamable unless built in) and their shapes; returns the list's height.
        internal float ShapeRail(Transform list, float w, IList<ShapeGroup> groups, Action addCategory, Action addShape)
        {
            float y = 0;
            foreach (var g in groups)
            {
                var head = ui.Cell(list, new Rect(0, y, w, ShapeRow), font, "", TextAnchor.MiddleLeft, false, false);
                head.color = ui.Skin[Role.RowAlt];
                MiniButton(head.transform, 3, g.Collapsed ? "+" : "−", g.Toggle);
                if (g.BuiltIn) Text(head.transform, new Rect(24, 0, w - 30, ShapeRow), g.Name, Ink);
                else
                {
                    var name = ui.Field(head.transform, new Rect(24, -2, w - 50, ShapeRow - 4), font, g.Name, TextAnchor.MiddleLeft);
                    name.onEndEdit.AddListener(v => g.Rename(v));
                    MiniButton(head.transform, w - 22, "×", g.Delete);
                }
                y -= ShapeRow + 2;
                if (g.Collapsed) continue;
                foreach (var s in g.Shapes)
                {
                    var row = ui.Cell(list, new Rect(0, y, w, ShapeRow), font, "", TextAnchor.MiddleLeft, true, s.Selected);
                    click(row.gameObject, s.Pick);
                    float lw = w - (s.Delete == null ? 24 : 44);
                    var label = Text(row.transform, new Rect(18, 0, lw, ShapeRow), s.Name, Ink);
                    label.overflowMode = TextOverflowModes.Ellipsis;
                    label.raycastTarget = false;
                    if (label.GetPreferredValues(s.Name).x > lw) tip(row.gameObject, s.Name);
                    if (s.Delete != null) MiniButton(row.transform, w - 22, "×", s.Delete);
                    y -= ShapeRow + 2;
                }
            }
            y -= 4;
            float half = (w - 6) / 2;
            Button(list, new Rect(0, y, half, ShapeRow), T("+ Category"), addCategory);
            Button(list, new Rect(half + 6, y, half, ShapeRow), T("+ Shape"), addShape);
            return -y + ShapeRow;
        }

        internal sealed class ShapeCard
        {
            internal string Title, Sum;
            internal IList<string> Angles;
            internal Action<int, string> SetAngle;
            internal int N;
            internal Action<string> SetN;
            internal bool Twirls;   // shows Rotate
            internal Action Insert, Rotate;
        }

        const float AngleW = 60, AngleH = 22, ShapePreviewH = 130;

        // One variant: angle fields (wrapping, × N on the first line), a preview frame the host draws
        // the path into, Insert and Rotate, and a hint line for Insert's refusal. Returns the y under it.
        internal float ShapeBlock(Transform content, float w, float y, ShapeCard m, out RectTransform preview, out TextMeshProUGUI hint)
        {
            Text(content, new Rect(0, y, w, 16), m.Title, Ink);
            y -= 18;
            const float sumW = 70;
            float lineEnd = w - 100, fx = 0, fy = y;
            for (int i = 0; i < m.Angles.Count; i++)
            {
                int index = i;
                if (fx > 0 && fx + AngleW > (fy == y ? lineEnd : w)) { fx = 0; fy -= AngleH + 4; }
                var angle = ui.Field(content, new Rect(fx, fy, AngleW, AngleH), font, m.Angles[i], TextAnchor.MiddleLeft);
                angle.onEndEdit.AddListener(v => m.SetAngle(index, v));
                fx += AngleW + 6;
            }
            if (fx > 0 && fx + sumW > (fy == y ? lineEnd : w)) { fx = 0; fy -= AngleH + 4; }
            Text(content, new Rect(fx + 2, fy, sumW, AngleH), m.Sum, Dim);
            Text(content, new Rect(w - 96, y, 14, AngleH), "×", Dim);
            var n = ui.Field(content, new Rect(w - 80, y, 52, AngleH), font, m.N.ToString(), TextAnchor.MiddleLeft);
            n.contentType = TMP_InputField.ContentType.IntegerNumber;
            n.onEndEdit.AddListener(v => m.SetN(v));
            y = fy - AngleH - 6;

            var frame = ui.Place(content, "Preview", new Rect(0, y, w, ShapePreviewH));
            ui.Plate(frame, Role.TitleBar);
            preview = (RectTransform)frame.transform;
            y -= ShapePreviewH + 6;

            float bw = m.Twirls ? Mathf.Min(130, (w - 8) * .58f) : Mathf.Min(130, w);
            float rotateW = Mathf.Min(96, w - bw - 8);
            Primary(content, new Rect(0, y, bw, Row), T("Insert"), m.Insert);
            if (m.Twirls) Button(content, new Rect(bw + 8, y, rotateW, Row), T("Rotate"), m.Rotate);
            float hx = bw + (m.Twirls ? rotateW + 16 : 8);
            bool below = w - hx < 90;   // too narrow beside the buttons: under them
            hint = below ? Text(content, new Rect(0, y - Row - 2, w, 14), "", Dim) : Text(content, new Rect(hx, y, w - hx, Row), "", Dim);
            return y - Row - 10 - (below ? 16 : 0);
        }

        internal sealed class ShapeDraft
        {
            internal TMP_InputField Name, Category, Angles;
            internal TextMeshProUGUI Hint;
        }

        // The new-shape form; the host reads the fields back on Create. Returns its height.
        internal float ShapeForm(Transform content, float w, float y, ShapeDraft d, Action fromSelection, Action create, Action cancel)
        {
            Text(content, new Rect(0, y, w, 16), T("New shape"), Ink);
            y -= 22;
            TMP_InputField Line(string label, string value)
            {
                Text(content, new Rect(0, y, 70, AngleH), T(label), Dim);
                var f = ui.Field(content, new Rect(70, y, w - 70, AngleH), font, value, TextAnchor.MiddleLeft);
                y -= AngleH + 6;
                return f;
            }
            d.Name = Line("Name", "");
            d.Category = Line("Category", "My shapes");
            d.Angles = Line("Angles", "");
            y += 2;
            Text(content, new Rect(70, y, w - 70, 14), T("e.g. 30t 30t 180  (t = twirl · sum = base)"), Dim);
            y -= 20;
            Button(content, new Rect(0, y, 130, Row), T("From selection"), fromSelection);
            y -= Row + 8;
            d.Hint = Text(content, new Rect(0, y, w, 14), "", Dim);
            y -= 20;
            Primary(content, new Rect(0, y, 110, Row), T("Create"), create);
            Button(content, new Rect(118, y, 90, Row), T("Cancel"), cancel);
            return -(y - Row - 10) + 6;
        }

        // A modal over `panel`: dims it and asks; the OK button (red when `danger`) runs `confirm`.
        internal GameObject Confirm(Transform panel, string message, string yes, Action confirm, Action cancel,
            bool danger = true, float width = 340)
        {
            var veil = ui.Place(panel, "Confirm", default);
            Fill((RectTransform)veil.transform, Vector2.zero, Vector2.zero);
            veil.transform.SetAsLastSibling();
            var dim = veil.AddComponent<Image>();
            dim.color = new Color(0, 0, 0, .55f);   // blocks clicks behind
            const float pad = 14, bw = 110;
            var card = ui.Place(veil.transform, "Card", default);
            var cr = (RectTransform)card.transform;
            cr.anchorMin = cr.anchorMax = cr.pivot = new Vector2(.5f, .5f);
            var plate = ui.Plate(card, Role.Panel);
            plate.BorderWidth = 1;
            plate.BorderColor = ui.Skin[Role.Line];
            float tw = width - pad * 2;
            var text = Text(card.transform, new Rect(pad, -pad, tw, 40), message, Ink, true);
            text.fontSize = ui.Skin.Sizes.Body;
            text.alignment = TextAlignmentOptions.Top;
            float th = Mathf.Max(40, Mathf.Ceil(text.GetPreferredValues(message, tw, 0).y));
            text.rectTransform.sizeDelta = new Vector2(tw, th);
            cr.sizeDelta = new Vector2(width, pad * 3 + th + Row);
            float by = -(pad * 2 + th);
            Button(card.transform, new Rect(pad, by, bw, Row), T("Cancel"), cancel);
            var ok = new Rect(width - pad - bw, by, bw, Row);
            if (danger) Danger(Button(card.transform, ok, yes, confirm), true);
            else Primary(card.transform, ok, yes, confirm);
            return veil;
        }

        // ── quick chart prompts ──

        internal sealed class Ask
        {
            internal string Title, Ok;
            internal IList<string> Labels, Values;   // Labels null: one field across the row
            internal IList<string> Modes;            // optional segmented choice above the fields
            internal int Mode;
            internal Action<int> PickMode;
            internal Action Confirm, Cancel;
        }

        // A small centred dialog: title, optional mode row, fields, a red status line, Cancel and the accent OK.
        internal GameObject Prompt(Transform root, Ask m, out TMP_InputField[] fields, out TextMeshProUGUI status)
        {
            const float w = 260, pad = 12, head = 30, mode = 30, line = 34, button = 32;
            int n = m.Values.Count;
            float h = head + (m.Modes != null ? mode + 8 : 0) + n * (line + 6) + 20 + button + pad;
            var go = ui.Place(root, "Prompt", default);
            var r = (RectTransform)go.transform;
            r.anchorMin = r.anchorMax = r.pivot = new Vector2(.5f, .5f);
            r.sizeDelta = new Vector2(w, h);
            var plate = ui.Plate(go, Role.Panel);
            plate.BorderWidth = 1;
            plate.BorderColor = ui.Skin[Role.PanelBorder];
            Text(go.transform, new Rect(pad, -6, w - pad * 2, head - 6), m.Title, Ink).fontSize = 14;
            float y = -head - 6;
            if (m.Modes != null)
            {
                int k = m.Modes.Count;
                float cw = (w - pad * 2 - (k - 1) * 6) / k;
                var cells = new List<PrismLib.UI.RoundedRectGraphic>();
                Action paint = () =>
                {
                    for (int i = 0; i < cells.Count; ++i) cells[i].color = ui.Skin[i == m.Mode ? Role.PanelBorder : Role.RowHover];
                };
                for (int i = 0; i < k; ++i)
                {
                    int index = i;
                    var cell = ui.Cell(go.transform, new Rect(pad + i * (cw + 6), y, cw, mode), font, m.Modes[i], TextAnchor.MiddleCenter, true, false);
                    click(cell.gameObject, () => { m.Mode = index; m.PickMode(index); paint(); });
                    cells.Add(cell);
                }
                paint();
                y -= mode + 8;
            }
            fields = new TMP_InputField[n];
            for (int i = 0; i < n; ++i)
            {
                if (m.Labels != null)
                {
                    float fw = w - pad * 2 - 66;
                    Text(go.transform, new Rect(pad, y, 60, line), m.Labels[i], Dim);
                    fields[i] = ui.Field(go.transform, new Rect(w - pad - fw, y - 3, fw, line - 6), font, m.Values[i], TextAnchor.MiddleLeft);
                    y -= line + 6;
                }
                else
                {
                    fields[i] = ui.Field(go.transform, new Rect(pad, y, w - pad * 2, line - 6), font, m.Values[i], TextAnchor.MiddleLeft);
                    y -= line - 2;
                }
            }
            status = Text(go.transform, new Rect(pad, y, w - pad * 2, 16), "", ui.Skin[Role.Danger]);
            Button(go.transform, new Rect(pad, -(h - pad - button), 78, button), T("Cancel"), m.Cancel);
            Primary(go.transform, new Rect(w - pad - 84, -(h - pad - button), 84, button), m.Ok, m.Confirm);
            return go;
        }
    }
}
