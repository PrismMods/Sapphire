using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Sapphire.UI
{
    internal static class Theme
    {
        internal static readonly PrismLib.UI.Toolkit.OverlaySuite Overlays = new PrismLib.UI.Toolkit.OverlaySuite();
        internal static EditorPanels Panels => new EditorPanels(Overlays, TmpFont, Loc.T,
            (go, action) => ClickHandler.Attach(go, action), HoverTip.Attach);

        public static Color Panel => Overlays.Skin[Facet.Role.Panel];
        // Windows and the timeline strip: the level still shows through.
        public static Color PanelGlass { get { var c = Panel; c.a = .85f; return c; } }
        public static Color PanelBorder => Overlays.Skin[Facet.Role.Line];
        public static Color TitleBar => Overlays.Skin[Facet.Role.Panel];
        public static Color TabRail => Overlays.Skin[Facet.Role.Rail];
        public static Color TabHover => Overlays.Skin[Facet.Role.Row];
        public static Color TabActive => Overlays.Skin[Facet.Role.RowHover];
        public static Color Text => Overlays.Skin[Facet.Role.Text];
        public static Color TextMuted => Overlays.Skin[Facet.Role.TextMuted];
        public static float Corner => Overlays.Skin.Sizes.Radius;
        public static Color RowBg => Overlays.Skin[Facet.Role.Row];
        public static Color RowBgHover => Overlays.Skin[Facet.Role.RowHover];
        public static Color ToggleOff => Overlays.Skin[Facet.Role.Off];
        public static Color ButtonBg => Overlays.Skin[Facet.Role.RowHover];
        public static Color ButtonHover => Overlays.Skin[Facet.Role.RowAlt];
        public static Color CloseHover => Overlays.Skin[Facet.Role.Danger];
        public static Color DangerText => Overlays.Skin[Facet.Role.Danger];
        public static Color Field => Overlays.Skin[Facet.Role.TitleBar];
        public static Color Selected => Overlays.Skin[Facet.Role.PanelBorder];

        /* The suite's button feel (Celestine's k.Button): the fill lightens a step on hover and
           two when pressed — ButtonBg ×1.2 lands on ButtonHover. Stronger tints read as flashes. */
        internal static void SuiteTint(UnityEngine.UI.Button b)
        {
            var c = b.colors;
            c.normalColor = Color.white;
            c.highlightedColor = new Color(1.2f, 1.2f, 1.2f, 1f);
            c.pressedColor = new Color(1.45f, 1.45f, 1.45f, 1f);
            c.selectedColor = Color.white;
            b.colors = c;
        }
        public static Color DangerBg => Color.Lerp(Panel, DangerText, .12f);
        public static Color DangerHover => Color.Lerp(Panel, DangerText, .22f);
        public static Color DangerArmed => Color.Lerp(Panel, DangerText, .45f);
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
            PrismLib.UI.Toolkit.Suite.SetAccent(Overlays.Skin, color);
            /* The editor's one "on" fill, for tabs, armed tools, picked rows and lit chips alike. The
               suite's chosen-option tint (PanelBorder, 23% accent in the window grey) sat darker
               than a resting button, so an armed tool read as pressed in rather than lit, and the
               toolbar had drifted to its own brighter blue. Same role, so every Plate follows. */
            Overlays.Skin[Facet.Role.PanelBorder] = Color.Lerp(Overlays.Skin[Facet.Role.RowHover], color, .4f);
            /* Text fields (Role.TitleBar, Theme.Field). The suite fills them with its inset step,
               six levels under the window grey: on Sapphire's translucent panels an empty field all
               but vanished. A step above the row grey reads as a field, still under a button's fill. */
            Overlays.Skin[Facet.Role.TitleBar] = Color.Lerp(Overlays.Skin[Facet.Role.Row], Overlays.Skin[Facet.Role.RowHover], .35f);
            Overlays.Skin.Notify();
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
