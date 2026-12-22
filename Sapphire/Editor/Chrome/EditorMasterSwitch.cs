using UnityEngine;
using UnityEngine.UI;
using Sapphire.UI;

namespace Sapphire
{
    /* Master on/off for the whole editor suite — a square power button at the right end of the
       top band, ALWAYS visible there (it's the way back on, so it must not gate on the
       flag it toggles). Flips Settings.EditorSuiteOn; every editor module's Tick gates on
       MainClass.MasterSwitchOn and restores the game UI when it goes false — no Alt+E needed. */
    internal static class EditorMasterSwitch
    {
        // The top band's height (EditorChrome draws it); every top-row control is centred in it.
        internal const float BandH = 42f;
        internal const float Size = 30f, Top = (BandH - Size) * 0.5f;
        /* The band's two ends sit as far in from the docked panels' edge (PanelKit's inset, flush
           today) as they sit from the band's top and bottom, so the chip and the button have the
           same gap on every side; with or without anything docked, so they stay put. */
        internal static float Left => UI.PanelKit.DockEdge + Top;
        // Where the file chip starts (the band's left end; the button holds the right end).
        internal static float RowStart => Left;
        // What the button takes from the band's right end, for anything parked beside it.
        internal static float RightUsed => Left + Size;

        /* How far down the top chrome reaches: the band's bottom edge. Anything spawning at the
           top should start below ChromeBottom, not beside it — the switch canvas draws over
           everything. */
        internal const float ChromeBottom = BandH;

        private static GameObject _canvasGo;
        private static RoundedRectGraphic _bg;
        private static Image _icon;
        private static bool _shownOn = true;

        internal static void Tick()
        {
            scnEditor ed = null;
            try { ed = scnEditor.instance; } catch { }
            // Hidden by Play mode like every other Sapphire surface; the mode chip is the way back. That
            // chip goes with the suite, so with the suite off the button stays whatever the mode.
            bool playMode = false;
            try { var st = MainClass.Settings; playMode = st != null && st.PlayModeActive && st.EditorSuiteOn; } catch { }
            bool want = ed != null && !ed.playMode && !playMode;
            if (!want)
            {
                if (_canvasGo != null && _canvasGo.activeSelf) _canvasGo.SetActive(false);
                return;
            }
            if (_canvasGo == null) Build();
            if (!_canvasGo.activeSelf) _canvasGo.SetActive(true);
            if (_shownOn != MainClass.MasterSwitchOn) Sync();   // the button shows the SETTING
        }

        internal static void Dispose()
        {
            if (_canvasGo != null) Object.Destroy(_canvasGo);
            _canvasGo = null; _bg = null; _icon = null;
        }

        private static void Build()
        {
            _canvasGo = new GameObject("SapphireMasterSwitch", typeof(RectTransform));
            Object.DontDestroyOnLoad(_canvasGo);
            var canvas = _canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 958; // above everything of Sapphire's (incl. top chrome)
            global::Sapphire.UI.Theme.Overlays.Attach(_canvasGo);
            _canvasGo.AddComponent<GraphicRaycaster>();

            var go = new GameObject("Power", typeof(RectTransform));
            go.transform.SetParent(_canvasGo.transform, false);
            var r = (RectTransform)go.transform;
            r.anchorMin = r.anchorMax = r.pivot = new Vector2(1f, 1f);
            r.anchoredPosition = new Vector2(-Left, -Top);
            r.sizeDelta = new Vector2(Size, Size);
            _bg = go.AddComponent<RoundedRectGraphic>();
            _bg.Radius = UI.Theme.Corner;
            _bg.BorderWidth = 1f;
            _bg.BorderColor = UI.Theme.PanelBorder;
            _bg.raycastTarget = true;
            _icon = PanelKit.Icon(go, "power", UI.Theme.Text, 20f);

            UI.ClickHandler.Attach(go, () =>
            {
                var s = MainClass.Settings;
                if (s == null) return;
                s.EditorSuiteOn = !s.EditorSuiteOn;
                Sync();
            });
            HoverTip.Attach(go, () => MainClass.MasterSwitchOn ? "Sapphire: ON" : "Sapphire: OFF");
            Sync();
        }

        private static void Sync()
        {
            _shownOn = MainClass.MasterSwitchOn;
            if (_bg != null)
            {
                _bg.color = _shownOn ? UI.Theme.Selected : UI.Theme.Panel;
                // On, it sits in the top band; off, the band is gone and it stands on the level.
                _bg.BorderWidth = _shownOn ? 0f : 1f;
            }
            if (_icon != null) _icon.color = _shownOn ? UI.Theme.Accent : UI.Theme.TextMuted;
        }
    }
}
