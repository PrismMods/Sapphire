using UnityEngine;
using UnityEngine.UI;

namespace Sapphire.UI
{
    /* Small drawn icons: convex polygons in the rect's 0..1 space with a one-pixel alpha fringe,
       so a 10-unit triangle reads clean instead of stair-stepped. For shapes the fonts draw badly:
       the symbol font's ▶ sat off-centre, nothing had a skip-to-start, and a hyphen made a thin minus. */
    internal class IconGraphic : MaskableGraphic
    {
        internal enum Kind { Play, Pause, SkipStart, Minus, Plus }

        private Kind _shape;
        internal Kind Shape
        {
            get => _shape;
            set { if (_shape != value) { _shape = value; SetVerticesDirty(); } }
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            var r = GetPixelAdjustedRect();
            float f = 1f / Mathf.Max(0.01f, canvas != null ? canvas.scaleFactor : 1f);
            Color32 c = color;
            switch (_shape)
            {
                case Kind.Play:
                    Poly(vh, r, f, c, new Vector2(0.1f, 0f), new Vector2(1f, 0.5f), new Vector2(0.1f, 1f));
                    break;
                case Kind.Pause:
                    Box(vh, r, f, c, 0.1f, 0.4f);
                    Box(vh, r, f, c, 0.6f, 0.9f);
                    break;
                case Kind.SkipStart:
                    Box(vh, r, f, c, 0f, 0.2f);
                    Poly(vh, r, f, c, new Vector2(0.28f, 0.5f), new Vector2(1f, 0f), new Vector2(1f, 1f));
                    break;
                case Kind.Minus:
                    Poly(vh, r, f, c, new Vector2(0f, 0.41f), new Vector2(1f, 0.41f), new Vector2(1f, 0.59f), new Vector2(0f, 0.59f));
                    break;
                case Kind.Plus:
                    Poly(vh, r, f, c, new Vector2(0f, 0.41f), new Vector2(1f, 0.41f), new Vector2(1f, 0.59f), new Vector2(0f, 0.59f));
                    Box(vh, r, f, c, 0.41f, 0.59f);
                    break;
            }
        }

        private static void Box(VertexHelper vh, Rect r, float f, Color32 c, float x0, float x1) =>
            Poly(vh, r, f, c, new Vector2(x0, 0f), new Vector2(x1, 0f), new Vector2(x1, 1f), new Vector2(x0, 1f));

        // Fan-filled convex polygon plus a fringe ring that fades to clear one pixel outside it.
        private static void Poly(VertexHelper vh, Rect r, float f, Color32 c, params Vector2[] n)
        {
            int count = n.Length;
            var p = new Vector2[count];
            float area = 0f;
            for (int i = 0; i < count; i++) p[i] = new Vector2(r.xMin + n[i].x * r.width, r.yMin + n[i].y * r.height);
            for (int i = 0; i < count; i++) { var a = p[i]; var b = p[(i + 1) % count]; area += a.x * b.y - b.x * a.y; }
            float s = area >= 0f ? 1f : -1f;   // counter-clockwise: the outward normal is (dy, -dx)

            int fill = vh.currentVertCount;
            for (int i = 0; i < count; i++) vh.AddVert(p[i], c, Vector2.zero);
            for (int i = 1; i < count - 1; i++) vh.AddTriangle(fill, fill + i, fill + i + 1);

            var clear = c; clear.a = 0;
            int ring = vh.currentVertCount;
            for (int i = 0; i < count; i++)
            {
                Vector2 prev = p[(i + count - 1) % count], at = p[i], next = p[(i + 1) % count];
                Vector2 n1 = Out(at - prev, s), n2 = Out(next - at, s);
                Vector2 m = (n1 + n2).normalized;
                vh.AddVert(at + m * (f / Mathf.Max(0.3f, Vector2.Dot(m, n1))), clear, Vector2.zero);
            }
            for (int i = 0; i < count; i++)
            {
                int j = (i + 1) % count;
                vh.AddTriangle(fill + i, fill + j, ring + j);
                vh.AddTriangle(fill + i, ring + j, ring + i);
            }
        }

        private static Vector2 Out(Vector2 edge, float s) => new Vector2(edge.y, -edge.x).normalized * s;
    }
}
