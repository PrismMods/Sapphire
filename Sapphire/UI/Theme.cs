using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Sapphire.UI
{
    internal static class Theme
    {
        public static readonly Color Panel       = new Color(0.102f, 0.102f, 0.122f, 1f);
        public static readonly Color PanelBorder = new Color(1f, 1f, 1f, 0.10f);
        public static readonly Color TitleBar    = new Color(0.078f, 0.078f, 0.094f, 1f);
        public static readonly Color TabRail     = new Color(0.067f, 0.067f, 0.082f, 1f);
        public static readonly Color TabHover    = new Color(1f, 1f, 1f, 0.05f);
        public static readonly Color TabActive   = new Color(1f, 1f, 1f, 0.08f);
        public static readonly Color Text        = new Color(0.92f, 0.92f, 0.94f, 1f);
        public static readonly Color TextMuted   = new Color(0.58f, 0.58f, 0.62f, 1f);
        public static readonly Color RowBg       = new Color(1f, 1f, 1f, 0.025f);
        public static readonly Color RowBgHover  = new Color(1f, 1f, 1f, 0.05f);
        public static readonly Color ToggleOff   = new Color(1f, 1f, 1f, 0.18f);
        public static readonly Color ButtonBg    = new Color(1f, 1f, 1f, 0.08f);
        public static readonly Color ButtonHover = new Color(1f, 1f, 1f, 0.14f);
        // Windows-close red (#E81123) — the titlebar × floods this on hover.
        public static readonly Color CloseHover  = new Color(0.910f, 0.067f, 0.137f, 1f);
        // Destructive-action button palette: subtle red tint at rest, brighter on hover,
        // brightest while armed (waiting for the confirmation click).
        public static readonly Color DangerBg    = new Color(0.886f, 0.404f, 0.427f, 0.12f);
        public static readonly Color DangerHover = new Color(0.886f, 0.404f, 0.427f, 0.22f);
        public static readonly Color DangerArmed = new Color(0.886f, 0.404f, 0.427f, 0.45f);
        /* The three above are BACKGROUND tints — low alpha by design, so they wash out to almost
           nothing when used as a text colour on the dark plate (error lines were being drawn at
           22% alpha). This is the text-weight red: full alpha, lifted enough to read. */
        public static readonly Color DangerText  = new Color(1f, 0.48f, 0.48f, 1f);
        // Text-weight yellow for warnings (a setting whose values differ across a bulk edit).
        public static readonly Color WarnText    = new Color(1f, 0.82f, 0.36f, 1f);

        // Accent — re-skinned at runtime via ApplyAccent. ToggleOn always tracks Accent.
        public static Color Accent   { get; private set; } = new Color(0.604f, 0.706f, 1f, 1f);
        public static Color ToggleOn { get; private set; } = new Color(0.604f, 0.706f, 1f, 1f);

        public static void ApplyAccent(Color color)
        {
            color.a = 1f;
            Accent = color;
            ToggleOn = color;
            PushTokens();
        }

        public static void ApplyFont(TMP_FontAsset font) { if (font != null) _font = font; }

        private static TMP_FontAsset _font;
        public static TMP_FontAsset TmpFont
        {
            get
            {
                // Hard fallback only — UICore resolves the bundled panel font into _font
                // before any widget is built, so this rarely fires.
                if (_font == null) _font = TMP_Settings.defaultFontAsset;
                return _font;
            }
        }

        private static Sprite _whiteSprite;
        public static Sprite White
        {
            get
            {
                if (_whiteSprite == null)
                {
                    Texture2D t = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                    Color[] px = new Color[4];
                    for (int i = 0; i < 4; i++) px[i] = Color.white;
                    t.SetPixels(px);
                    t.Apply();
                    t.wrapMode = TextureWrapMode.Clamp;
                    t.filterMode = FilterMode.Point;
                    _whiteSprite = Sprite.Create(t, new Rect(0, 0, 2, 2), new Vector2(0.5f, 0.5f));
                }
                return _whiteSprite;
            }
        }

        /* Feed PrismLib.UI's tokens from this mod's palette. Shared windows are drawn by the
           library in the suite skin; only the accent reaches them from here, and it is
           re-skinnable at runtime, so this runs on every change rather than once. */
        internal static void PushTokens()
        {
            PrismLib.UI.Toolkit.Tokens.Accent      = Accent;
            PrismLib.UI.Toolkit.Tokens.Text        = Text;
            PrismLib.UI.Toolkit.Tokens.TextMuted   = TextMuted;
            PrismLib.UI.Toolkit.Tokens.Panel       = Panel;
            PrismLib.UI.Toolkit.Tokens.PanelBorder = PanelBorder;
            PrismLib.UI.Toolkit.Tokens.TitleBar    = TitleBar;
            PrismLib.UI.Toolkit.Tokens.RowAlt      = ButtonBg;
            PrismLib.UI.Toolkit.Tokens.RowHover    = ButtonHover;
            PrismLib.UI.Toolkit.Tokens.Danger      = DangerText;
            try { SyncPrism(); } catch { }   // an older PrismLib.UI (no Theme) is loaded: windows use Tokens
        }

        /* The scheme of the Prism windows this mod builds (PrismBridge.Wearing): the suite skin plus this
           mod's accent, so each window keeps its accent while another mod's are open. Held as object and
           filled in a NoInlining method: Theme is newer than PrismLib.UI 0.3.10, and a typed field
           would stop this class loading when another mod's older copy is the one in the game. */
        private static object _prism;
        internal static object PrismTheme { get { return _prism; } }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void SyncPrism()
        {
            var t = _prism as PrismLib.UI.Toolkit.Theme ?? new PrismLib.UI.Toolkit.Theme();
            t.CopyFrom(PrismLib.UI.Toolkit.Theme.Default);   // Default is the suite skin plus Tokens.Accent; only the accent reaches a Prism window
            _prism = t;
        }
    }
}
