using UnityEngine;

namespace Sapphire.UI.Menu
{
    /* The rail's pictograms, drawn in code so the mod ships no image files: rounded boxes and
       round-ended strokes on a 16-unit grid, white, tinted by the shell. Topaz's rasteriser, so the
       two menus match: no mipmaps (a mip chain blurred them at rail size) and strokes ~2 px thick. */
    internal static class Icons
    {
        private struct Shape { public float X, Y, W, H, R, Line; }   // Line > 0: an outline that wide
        private static Shape Box(float x, float y, float w, float h, float r = 1f, float line = 0f)
            => new Shape { X = x, Y = y, W = w, H = h, R = r, Line = line };
        // A line with round ends between two points: W and H hold the second, a negative Line marks it.
        private static Shape Stroke(float x, float y, float x2, float y2, float r = .75f)
            => new Shape { X = x, Y = y, W = x2, H = y2, R = r, Line = -1f };

        internal static readonly Texture2D
            Features = Make(Box(1, 1, 6, 6, 1.5f), Box(9, 1, 6, 6, 1.5f), Box(1, 9, 6, 6, 1.5f), Box(9, 9, 6, 6, 1.5f, 1.5f)),
            Keys = Make(Box(1, 3, 14, 10, 2, 1.5f), Box(4, 6, 1.6f, 1.6f, .4f), Box(7.2f, 6, 1.6f, 1.6f, .4f), Box(10.4f, 6, 1.6f, 1.6f, .4f), Box(5, 9, 6, 1.5f, .7f)),
            Appearance = Make(Box(1, 3.3f, 14, 1.5f, .7f), Box(4, 2, 4, 4, 2), Box(1, 11.3f, 14, 1.5f, .7f), Box(9, 10, 4, 4, 2)),
            Updates = Make(Stroke(8, 1.8f, 8, 10.2f), Stroke(4.6f, 6.8f, 8, 10.2f), Stroke(11.4f, 6.8f, 8, 10.2f), Stroke(2.2f, 14, 13.8f, 14)),
            Misc = Make(Box(1, 6.5f, 3, 3, 1.5f), Box(6.5f, 6.5f, 3, 3, 1.5f), Box(12, 6.5f, 3, 3, 1.5f));

        private static Texture2D Make(params Shape[] shapes)
        {
            const int n = 64;
            var t = new Texture2D(n, n, TextureFormat.RGBA32, false)
            { name = "SapphireIcon", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave };
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float d = float.MaxValue;
                    // Row 0 of a texture is its bottom.
                    foreach (var s in shapes) d = Mathf.Min(d, Distance(s, (x + .5f) / 4f, 16f - (y + .5f) / 4f));
                    px[y * n + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(.5f - d * 4f) * 255f));
                }
            t.SetPixels32(px);
            t.Apply(false, true);
            return t;
        }

        private static float Distance(Shape s, float x, float y)
        {
            if (s.Line < 0f)
            {
                Vector2 a = new Vector2(s.X, s.Y), ab = new Vector2(s.W, s.H) - a, ap = new Vector2(x, y) - a;
                return (ap - ab * Mathf.Clamp01(Vector2.Dot(ap, ab) / ab.sqrMagnitude)).magnitude - s.R;
            }
            float qx = Mathf.Abs(x - s.X - s.W / 2f) - s.W / 2f + s.R, qy = Mathf.Abs(y - s.Y - s.H / 2f) - s.H / 2f + s.R;
            float d = new Vector2(Mathf.Max(qx, 0f), Mathf.Max(qy, 0f)).magnitude + Mathf.Min(Mathf.Max(qx, qy), 0f) - s.R;
            return s.Line > 0f ? Mathf.Abs(d + s.Line / 2f) - s.Line / 2f : d;
        }
    }
}
