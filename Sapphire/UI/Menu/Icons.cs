using System;
using UnityEngine;

namespace Sapphire.UI.Menu
{
    /* The rail's pictograms, drawn in code so the mod ships no image files. White on clear: the
       shell tints them. Each is a distance to the shape on a 24-unit square, inside below zero. */
    internal static class Icons
    {
        private const int Size = 96;
        private static Texture2D _features, _keys, _updates, _misc;

        internal static Texture2D Features => _features ? _features : _features = Draw(p =>
            Min(Box(p, 7.5f, 16.5f, 3.5f, 3.5f), Box(p, 16.5f, 16.5f, 3.5f, 3.5f), Box(p, 7.5f, 7.5f, 3.5f, 3.5f),
                Mathf.Abs(Box(p, 16.5f, 7.5f, 2.8f, 2.8f)) - 0.7f));

        internal static Texture2D Keys => _keys ? _keys : _keys = Draw(p =>
        {
            float d = Min(Mathf.Abs(Box(p, 12f, 12f, 9f, 6f)) - 0.7f, Box(p, 12f, 9f, 4f, 0.2f));
            for (int i = 0; i < 4; i++) d = Min(d, Box(p, 6.75f + 3.5f * i, 13.5f, 0.4f, 0.4f));
            return d;
        });

        internal static Texture2D Updates => _updates ? _updates : _updates = Draw(p =>
            Min(Line(p, 12f, 20f, 12f, 9f), Line(p, 12f, 9f, 7.5f, 13.5f), Line(p, 12f, 9f, 16.5f, 13.5f),
                Line(p, 5f, 4.5f, 19f, 4.5f)));

        internal static Texture2D Misc => _misc ? _misc : _misc = Draw(p => Min(Dot(p, 5f), Dot(p, 12f), Dot(p, 19f)));

        private static float Min(params float[] d) => Mathf.Min(d);
        private static float Dot(Vector2 p, float x) => (p - new Vector2(x, 12f)).magnitude - 1.6f;

        // Corners rounded by 0.8.
        private static float Box(Vector2 p, float x, float y, float w, float h)
        {
            var q = new Vector2(Mathf.Abs(p.x - x) - w, Mathf.Abs(p.y - y) - h);
            return new Vector2(Mathf.Max(q.x, 0f), Mathf.Max(q.y, 0f)).magnitude + Mathf.Min(Mathf.Max(q.x, q.y), 0f) - 0.8f;
        }

        private static float Line(Vector2 p, float ax, float ay, float bx, float by)
        {
            Vector2 a = new Vector2(ax, ay), ab = new Vector2(bx, by) - a;
            return (p - a - ab * Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude)).magnitude - 0.85f;
        }

        private static Texture2D Draw(Func<Vector2, float> distance)
        {
            var t = new Texture2D(Size, Size, TextureFormat.RGBA32, true) { name = "SapphireIcon", hideFlags = HideFlags.HideAndDontSave };
            var px = new Color32[Size * Size];
            float unit = 24f / Size;
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                {
                    float a = Mathf.Clamp01(0.5f - distance(new Vector2((x + 0.5f) * unit, (y + 0.5f) * unit)) / unit);
                    px[y * Size + x] = new Color32(255, 255, 255, (byte)(a * 255f));
                }
            t.SetPixels32(px);
            t.Apply(true, true);
            return t;
        }
    }
}
