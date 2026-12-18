using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Sapphire.UI
{
    /* The Finder-style pieces the decoration browser and the event panel share: the icon grid
       (layout, cells, card stacks), the path bar (← → ↑ and the path) and the selection
       rectangle. Each panel keeps its own items, selection and navigation; these only draw,
       measure and hit-test. */
    internal static class FileBrowserKit
    {
        private const float RowH = PanelKit.RowH, Gap = PanelKit.Gap;
        internal const float IconGap = 4f, IconLblH = 26f, IconTarget = 64f;

        internal static Color Tint(float a) => new Color(Theme.Accent.r, Theme.Accent.g, Theme.Accent.b, a);

        // Faded, for a button with nothing to do (it stays clickable; its action checks).
        internal static void Dim(RoundedRectGraphic bg, bool live)
        {
            if (live || bg == null) return;
            bg.color = Theme.RowBg;
            var t = bg.GetComponentInChildren<TMP_Text>();
            if (t != null) t.color = new Color(t.color.r, t.color.g, t.color.b, 0.35f);
        }

        // ── icon grid ──

        internal struct Grid { public int Cols; public float Cw, Icon, CellH; }

        // As many ~64 px columns as fit in w; the icon fills its column, up to 72 px.
        internal static Grid Layout(float w)
        {
            var g = new Grid { Cols = Mathf.Max(1, Mathf.FloorToInt((w + IconGap) / (IconTarget + IconGap))) };
            g.Cw = (w - IconGap * (g.Cols - 1)) / g.Cols;
            g.Icon = Mathf.Min(g.Cw - 8f, 72f);
            g.CellH = 4f + g.Icon + 3f + IconLblH + 2f;
            return g;
        }

        // Cell k's top-left, from the grid's top-left (x0, y0).
        internal static Vector2 CellPos(Grid g, int k, float x0, float y0) =>
            new Vector2(x0 + (k % g.Cols) * (g.Cw + IconGap), y0 - (k / g.Cols) * (g.CellH + IconGap));

        // Where the content goes on below n cells.
        internal static float Below(Grid g, int n, float y0) => y0 - ((n + g.Cols - 1) / g.Cols) * (g.CellH + IconGap);

        internal static float NameTop(Grid g) => 4f + g.Icon + 3f;

        internal struct Cell { public GameObject Go; public RoundedRectGraphic Bg; public RectTransform Box; }

        /* One cell: a backing tinted by how much of it is selected (0 none, 1 some, 2 all), the
           icon box and the name in up to two lines. Only the box and the name are hit, as in
           Finder, so the padding is empty space a rectangle can start in. The caller draws into
           Box and puts the handlers on Go; a null name leaves its place empty (a rename field). */
        internal static Cell IconCell(Transform content, Grid g, Vector2 pos, string name, int sel)
        {
            var go = new GameObject("Cell", typeof(RectTransform));
            go.transform.SetParent(content, false);
            var r = (RectTransform)go.transform;
            r.anchorMin = r.anchorMax = r.pivot = new Vector2(0f, 1f);
            r.anchoredPosition = pos;
            r.sizeDelta = new Vector2(g.Cw, g.CellH);
            var bg = go.AddComponent<RoundedRectGraphic>();
            bg.Radius = UI.Theme.Corner;
            bg.color = SelColor(sel);
            bg.raycastTarget = false;
            var box = Box(go.transform, new Vector2(0.5f, 1f), new Vector2(0f, -4f - g.Icon / 2f), g.Icon);
            box.gameObject.AddComponent<RoundedRectGraphic>().color = new Color(1f, 1f, 1f, 0f);   // the hit area
            if (name != null)
            {
                float top = NameTop(g);
                var lgo = new GameObject("Name", typeof(RectTransform));
                lgo.transform.SetParent(go.transform, false);
                var lr = (RectTransform)lgo.transform;
                lr.anchorMin = new Vector2(0f, 1f); lr.anchorMax = new Vector2(1f, 1f);
                lr.pivot = new Vector2(0.5f, 1f);
                lr.offsetMin = new Vector2(2f, -top - IconLblH); lr.offsetMax = new Vector2(-2f, -top);
                var t = lgo.AddComponent<TextMeshProUGUI>();
                t.font = Theme.TmpFont;
                t.fontSize = 10f;
                t.color = Theme.Text;
                t.richText = false;
                t.alignment = TextAlignmentOptions.Top;
                t.enableWordWrapping = true;              // a long name takes two lines, then "…"
                t.overflowMode = TextOverflowModes.Ellipsis;
                t.text = name;
            }
            return new Cell { Go = go, Bg = bg, Box = box };
        }

        internal static Color SelColor(int sel) =>
            sel >= 2 ? Theme.Selected : sel == 1 ? Color.Lerp(Theme.Panel, Theme.Selected, .5f) : Color.clear;

        // A square of side s centred at pos from the parent's anchor point.
        internal static RectTransform Box(Transform parent, Vector2 anchor, Vector2 pos, float s)
        {
            var go = new GameObject("Box", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var r = (RectTransform)go.transform;
            r.anchorMin = r.anchorMax = anchor;
            r.pivot = new Vector2(0.5f, 0.5f);
            r.anchoredPosition = pos;
            r.sizeDelta = new Vector2(s, s);
            return r;
        }

        // A rounded rect over [x0,x1] × [y0,y1] of the box, as fractions from its top-left.
        internal static RectTransform Part(RectTransform box, float x0, float y0, float x1, float y1, Color c, float radius)
        {
            var go = new GameObject("Part", typeof(RectTransform));
            go.transform.SetParent(box, false);
            var r = (RectTransform)go.transform;
            r.anchorMin = new Vector2(x0, 1f - y1); r.anchorMax = new Vector2(x1, 1f - y0);
            r.offsetMin = r.offsetMax = Vector2.zero;
            var g = go.AddComponent<RoundedRectGraphic>();
            g.Radius = radius; g.color = c; g.raycastTarget = false;
            return r;
        }

        internal static readonly Color FolderBack = new Color(0.36f, 0.64f, 0.90f, 1f), FolderFront = new Color(0.49f, 0.78f, 0.98f, 1f);

        // A folder drawn into box (tab, back, front); returns the front, for a picture or glyph on it.
        internal static RectTransform FolderShape(RectTransform box)
        {
            float s = box.sizeDelta.x;
            Part(box, 0.06f, 0.14f, 0.44f, 0.32f, FolderBack, s * 0.05f);   // tab
            Part(box, 0.06f, 0.20f, 0.94f, 0.86f, FolderBack, s * 0.06f);   // back
            return Part(box, 0.06f, 0.30f, 0.94f, 0.86f, FolderFront, s * 0.06f);
        }

        private static readonly Color CardEdge = new Color(0.9f, 0.9f, 0.93f, 1f);
        // card k of a stack (0 = the front one): turn in degrees, and offset as a fraction of the icon
        private static readonly float[] CardTurn = { 0f, -7f, 6f }, CardDx = { 0f, -0.07f, 0.07f }, CardDy = { 0f, 0.04f, 0.06f };

        /* A macOS-style stack: up to three cards piled up, each a little offset and turned, the
           first on top. A card is a white outline on the panel's dark, which still hides the
           cards behind; face(card, k, side) draws card k's picture. */
        internal static void CardStack(RectTransform box, int n, Action<RectTransform, int, float> face)
        {
            float s = box.sizeDelta.x, c = s * 0.74f;
            for (int k = Mathf.Min(3, n) - 1; k >= 0; k--)
            {
                var card = Box(box, new Vector2(0.5f, 0.5f), new Vector2(CardDx[k] * s, CardDy[k] * s), c);
                card.localRotation = Quaternion.Euler(0f, 0f, CardTurn[k]);
                var bg = Part(card, 0f, 0f, 1f, 1f, Theme.Panel, c * 0.06f).GetComponent<RoundedRectGraphic>();
                bg.BorderWidth = Mathf.Max(1f, c * 0.03f); bg.BorderColor = CardEdge;
                face(card, k, c);
            }
        }

        // ── path bar ──

        internal struct PathParts { public RoundedRectGraphic Up; public TMP_InputField Field; }

        /* ← → step through the places visited, ↑ goes up one level, then the path: an editable
           field when `edited` is given (the caller wires Enter), else plain text whose front gives
           way to "…" when it is too long, the whole path on hover. */
        internal static PathParts PathBar(RectTransform content, float x, float y, float w,
            bool canBack, bool canFwd, bool canUp, Action back, Action fwd, Action up,
            string path, Action<string> edited, string upTip)
        {
            const float bw = 26f;
            var b = EventRows.Cell(content, "←", x, y, bw, RowH, back, true);
            Dim(b, canBack);
            HoverTip.Attach(b.gameObject, Loc.T("Back"));
            var f = EventRows.Cell(content, "→", x + bw + Gap, y, bw, RowH, fwd, true);
            Dim(f, canFwd);
            HoverTip.Attach(f.gameObject, Loc.T("Forward"));
            var u = EventRows.Cell(content, "↑", x + (bw + Gap) * 2f, y, bw, RowH, up, true);
            Dim(u, canUp);
            HoverTip.Attach(u.gameObject, upTip);
            float px = x + (bw + Gap) * 3f, pw = x + w - px;
            var parts = new PathParts { Up = u };
            if (edited != null) { parts.Field = EventRows.InputRow(content, px, y, pw, path, edited); return parts; }
            var cell = EventRows.Cell(content, path, px, y, pw, RowH, null, false, TextAnchor.MiddleLeft);
            var t = cell.GetComponentInChildren<TMP_Text>();
            string shown = FitFront(t, path, pw - 16f);
            if (shown != path) { t.text = shown; HoverTip.Attach(cell.gameObject, path); }
            return parts;
        }

        internal const string PathSep = " / ";

        // The path as it fits: whole, else "… / " and as many trailing steps as fit, else the last
        // step's tail.
        internal static string FitFront(TMP_Text t, string full, float room)
        {
            if (t == null || t.GetPreferredValues(full).x <= room) return full;
            var segs = full.Split(new[] { PathSep }, StringSplitOptions.None);
            for (int k = 1; k < segs.Length; k++)
            {
                string s = "…" + PathSep + string.Join(PathSep, segs, k, segs.Length - k);
                if (t.GetPreferredValues(s).x <= room) return s;
            }
            string last = segs[segs.Length - 1];
            for (int i = 1; i < last.Length; i++)
                if (t.GetPreferredValues("…" + last.Substring(i)).x <= room) return "…" + last.Substring(i);
            return "…";
        }

        // ── selection rectangle ──

        /* Begin on a drag from empty space (MarqueeStart on the viewport), then Tick every frame
           until it returns false. The start is kept in content space so it holds while the view
           scrolls; past the top or bottom edge the view scrolls, faster the further out. The box
           lives on the viewport, so a content rebuild doesn't take it. */
        internal sealed class Marquee
        {
            private Vector2 _start;
            private RectTransform _box;
            private static readonly Vector3[] _corners = new Vector3[4];

            internal bool Active => _box != null;

            internal void Begin(RectTransform content, RectTransform viewport)
            {
                End();
                if (content == null || viewport == null) return;
                if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(content, Input.mousePosition, null, out _start)) return;
                var go = new GameObject("Marquee", typeof(RectTransform));
                go.transform.SetParent(viewport, false);
                go.transform.SetAsLastSibling();
                _box = (RectTransform)go.transform;
                _box.anchorMin = _box.anchorMax = viewport.pivot;
                _box.pivot = Vector2.zero;
                var g = go.AddComponent<RoundedRectGraphic>();
                g.Radius = 2f; g.color = Tint(0.18f); g.BorderWidth = 1f; g.BorderColor = Theme.Accent;
                g.raycastTarget = false;
            }

            // The rectangle in content space this frame; false once the button is up (it ends).
            internal bool Tick(RectTransform content, RectTransform viewport, ref float scroll, Action clampScroll, out Rect r)
            {
                r = default(Rect);
                if (_box == null) return false;
                if (!Input.GetMouseButton(0) || content == null || viewport == null) { End(); return false; }
                Vector2 vp;
                RectTransformUtility.ScreenPointToLocalPointInRectangle(viewport, Input.mousePosition, null, out vp);
                var vr = viewport.rect;
                float d = vp.y > vr.yMax ? vp.y - vr.yMax : vp.y < vr.yMin ? vp.y - vr.yMin : 0f;
                if (d != 0f)
                {
                    scroll -= Mathf.Clamp(d, -60f, 60f) * 12f * Time.unscaledDeltaTime;
                    clampScroll();
                }
                Vector2 cur;
                RectTransformUtility.ScreenPointToLocalPointInRectangle(content, Input.mousePosition, null, out cur);
                r = Rect.MinMaxRect(Mathf.Min(_start.x, cur.x), Mathf.Min(_start.y, cur.y),
                                    Mathf.Max(_start.x, cur.x), Mathf.Max(_start.y, cur.y));
                Vector2 a = viewport.InverseTransformPoint(content.TransformPoint(r.min));
                Vector2 b = viewport.InverseTransformPoint(content.TransformPoint(r.max));
                _box.anchoredPosition = a;
                _box.sizeDelta = b - a;
                return true;
            }

            internal void End()
            {
                if (_box != null) UnityEngine.Object.Destroy(_box.gameObject);
                _box = null;
            }

            // Whether t (anywhere under content) overlaps rectangle r, in content space.
            internal static bool Touches(Rect r, RectTransform content, RectTransform t)
            {
                if (t == null) return false;
                t.GetWorldCorners(_corners);
                Vector2 c0 = content.InverseTransformPoint(_corners[0]), c2 = content.InverseTransformPoint(_corners[2]);
                return r.Overlaps(Rect.MinMaxRect(c0.x, c0.y, c2.x, c2.y));
            }
        }
    }

    // On a browser's viewport: a drag over empty space (or a label with no drag of its own) starts
    // the selection rectangle.
    internal class MarqueeStart : MonoBehaviour, IBeginDragHandler, IDragHandler
    {
        public Action OnBegin;

        internal static void Attach(GameObject go, Action onBegin) =>
            (go.GetComponent<MarqueeStart>() ?? go.AddComponent<MarqueeStart>()).OnBegin = onBegin;

        public void OnBeginDrag(PointerEventData e)
        {
            if (e.button != PointerEventData.InputButton.Left) return;
            e.eligibleForClick = false;   // else the release clicks the viewport and deselects all
            OnBegin?.Invoke();
        }

        public void OnDrag(PointerEventData e) { }
    }
}
