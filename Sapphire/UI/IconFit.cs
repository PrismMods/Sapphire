using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Sapphire.UI
{
    /* The game's icon sprites carry different transparent margins, so icons drawn in equal boxes
       came out at different sizes (a full-bleed note beside a padded camera). Fit sizes an Image so
       the sprite's opaque part spans `side` on its longer edge, centred where the Image is placed.
       The textures aren't readable, so each sprite's opaque bounds are read back once from the GPU. */
    internal static class IconFit
    {
        private static readonly Dictionary<Sprite, Rect> _opaque = new Dictionary<Sprite, Rect>();

        // Centres `img` in its parent and fits it.
        internal static void Centre(Image img, float side)
        {
            var r = img.rectTransform;
            r.anchorMin = r.anchorMax = r.pivot = new Vector2(.5f, .5f);
            r.anchoredPosition = Vector2.zero;
            Fit(img, side);
        }

        // `img` keeps its anchors; its pivot must be its centre.
        internal static void Fit(Image img, float side)
        {
            var sp = img.sprite;
            if (sp == null) return;
            Rect v = Opaque(sp);
            Vector2 full = sp.rect.size;
            float vw = v.width * full.x, vh = v.height * full.y;
            if (vw < 1f || vh < 1f) return;
            float k = side / Mathf.Max(vw, vh);
            var r = img.rectTransform;
            img.preserveAspect = false;
            r.sizeDelta = full * k;
            r.anchoredPosition += new Vector2((.5f - v.center.x) * full.x * k, (.5f - v.center.y) * full.y * k);
        }

        // The opaque part of the sprite, as fractions of sprite.rect (y up); the whole rect if unknown.
        private static Rect Opaque(Sprite sp)
        {
            if (_opaque.TryGetValue(sp, out var v)) return v;
            v = new Rect(0f, 0f, 1f, 1f);
            var prev = RenderTexture.active;
            RenderTexture rt = null;
            Texture2D copy = null;
            try
            {
                var tex = sp.texture;
                Rect tr = sp.textureRect;   // throws for a tightly packed atlas sprite: keep the whole rect
                int w = Mathf.Max(1, Mathf.RoundToInt(tr.width)), h = Mathf.Max(1, Mathf.RoundToInt(tr.height));
                rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32);
                Graphics.Blit(tex, rt, new Vector2(tr.width / tex.width, tr.height / tex.height),
                    new Vector2(tr.x / tex.width, tr.y / tex.height));
                RenderTexture.active = rt;
                copy = new Texture2D(w, h, TextureFormat.RGBA32, false);
                copy.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
                var px = copy.GetPixels32();
                int x0 = w, y0 = h, x1 = -1, y1 = -1;
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                        if (px[y * w + x].a > 24)
                        {
                            if (x < x0) x0 = x;
                            if (x > x1) x1 = x;
                            if (y < y0) y0 = y;
                            if (y > y1) y1 = y;
                        }
                if (x1 >= x0 && y1 >= y0)
                {
                    // an atlas may trim the sprite's margin: textureRectOffset places the texture rect in sprite.rect
                    Vector2 off = sp.textureRectOffset, full = sp.rect.size;
                    v = new Rect((off.x + x0) / full.x, (off.y + y0) / full.y, (x1 - x0 + 1) / full.x, (y1 - y0 + 1) / full.y);
                }
            }
            catch { }
            finally
            {
                RenderTexture.active = prev;
                if (rt != null) RenderTexture.ReleaseTemporary(rt);
                if (copy != null) Object.Destroy(copy);
            }
            _opaque[sp] = v;
            return v;
        }
    }
}
