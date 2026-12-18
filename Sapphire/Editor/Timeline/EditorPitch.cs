using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Sapphire.UI;

namespace Sapphire
{
    /* Pitch modifier overlay, in the timeline header left of the mode cluster (bottom-left on its own plate when the header is down): Pitch  < [value] >  [Reset].
       NON-DESTRUCTIVE practice speed: overrides the live song audio pitch each frame WITHOUT
       touching the saved level (songSettings["pitch"] is left alone). Reset removes the
       override so playback returns to the level's own pitch. */
    internal static class EditorPitch
    {
        private static GameObject _canvasGo;
        private static RectTransform _rootRect;
        private static RoundedRectGraphic _bg;
        private static TMP_InputField _field;
        private static int _shown = int.MinValue;
        private static bool _override;        // practice override active?
        private static int _practicePitch = 100;

        // EditorEvents.TickCursor keeps the cursor alive over this while play-testing.
        internal static RectTransform BarRect => _rootRect;

        internal static void Tick()
        {
            var s = MainClass.Settings;
            scnEditor ed = null;
            bool want = false;
            // MasterSwitchOn, not EditorSuiteOn: pitch is the one surface Play mode keeps, so it
            // answers to the corner switch directly rather than to the effective suite state.
            try
            {
                ed = scnEditor.instance;
                want = ed != null && s != null && MainClass.MasterSwitchOn && s.EditorPitchOverlay
                    && !(ed.playMode && s.HideAllWhilePlaying && !s.ShowTimelineWhilePlaying);
            }
            catch { }
            if (!want)
            {
                UI.PanelKit.LeftBottomFloor = 0f;
                if (_canvasGo != null && _canvasGo.activeSelf) _canvasGo.SetActive(false);
                return;
            }
            if (_canvasGo == null) Build();
            if (!_canvasGo.activeSelf) _canvasGo.SetActive(true);

            // In the timeline's header band, just left of the mode chips (same scaler, same units);
            // with no header (timeline off), alone on its own plate above the bottom edge.
            try
            {
                bool head = EditorEvents.HeaderShown;
                Vector2 pos;
                // In the header the bar takes the header's fit-to-width scale, like its neighbours.
                float hs = head ? EditorEvents.HeadScale : 1f;
                if (!Mathf.Approximately(_rootRect.localScale.x, hs)) _rootRect.localScale = new Vector3(hs, hs, 1f);
                if (head)
                {
                    float cw = ((RectTransform)_canvasGo.transform).rect.width;
                    // The plate's side padding hangs past the controls; the last one ends where the
                    // header's right group begins, one group gap before the mode chips.
                    pos = new Vector2(cw - hs * (EditorEvents.HeadRightUsed + _rootRect.sizeDelta.x - Pad),
                        EditorEvents.HeaderY + (EditorEvents.HeadH - hs * _rootRect.sizeDelta.y) * 0.5f);
                }
                else
                {
                    float top = EditorEvents.BottomStripTop;
                    pos = new Vector2(8f, top > 0f ? top + 8f : 12f);
                }
                if (_rootRect.anchoredPosition != pos) _rootRect.anchoredPosition = pos;
                var plate = head ? Color.clear : UI.Theme.Panel;
                if (_bg.color != plate) _bg.color = plate;
                // The LEFT dock ends above the bar when it stands alone; in the header the dock
                // already clears the whole band (EditorEvents.BottomChromeTop).
                UI.PanelKit.LeftBottomFloor = head ? 0f : pos.y + _rootRect.sizeDelta.y + 8f;
            }
            catch { }

            // The override rides scnEditor.playbackSpeed — the game's OWN practice-speed lever.
            // The conductor multiplies it into song.pitch AND schedules hitsounds by it, so both
            // stay in sync natively (per-frame song.pitch writes missed the hitsounds entirely).
            if (_override)
            {
                try { if (ed != null && ed.playbackSpeed != _practicePitch / 100f) ed.playbackSpeed = _practicePitch / 100f; }
                catch { }
            }

            // Reflect the effective pitch unless the user is typing.
            try
            {
                int p = Effective(ed);
                if (p != _shown && _field != null && !_field.isFocused)
                {
                    _shown = p;
                    _field.text = p.ToString();
                }
            }
            catch { }
        }

        internal static void Dispose()
        {
            // Drop the override so the level's own pitch is restored on the way out.
            if (_override)
            {
                try { var ed = scnEditor.instance; if (ed != null) ed.playbackSpeed = 1f; } catch { }
            }
            _override = false;
            UI.PanelKit.LeftBottomFloor = 0f;
            if (_canvasGo != null) UnityEngine.Object.Destroy(_canvasGo);
            _canvasGo = null; _rootRect = null; _bg = null; _field = null; _shown = int.MinValue;
        }

        // Called by the SetupConductorWithLevelData prefix — the one moment the game actually
        // reads playbackSpeed (it resets the field from its own control before that, which is
        // why per-frame writes never took).
        internal static void ImposePlaybackSpeed()
        {
            if (!_override) return;
            try
            {
                var ed = scnEditor.instance;
                if (ed != null) ed.playbackSpeed = _practicePitch / 100f;
            }
            catch { }
        }

        private static int LevelPitch()
        {
            try { return scnEditor.instance.levelData.pitch; } catch { return 100; }
        }

        // The practice speed currently in effect (as % — playbackSpeed multiplies the level pitch).
        private static int Effective(scnEditor ed)
        {
            if (_override) return _practicePitch;
            try { return Mathf.RoundToInt(ed.playbackSpeed * 100f); } catch { return 100; }
        }

        // Set a practice-speed override (does NOT modify the saved level pitch). Takes effect on
        // the next play start (the game schedules song + hitsounds from playbackSpeed then).
        private static void Apply(int p)
        {
            try
            {
                _practicePitch = Mathf.Clamp(p, 1, 1000);
                _override = true;
                var ed = scnEditor.instance;
                if (ed != null) ed.playbackSpeed = _practicePitch / 100f;
                _shown = _practicePitch;
                if (_field != null) _field.text = _practicePitch.ToString();
            }
            catch (Exception ex) { SapphireLog.Log("Pitch: apply failed: " + ex.Message); }
        }

        // Remove the override — playback returns to the level's own speed.
        private static void ResetPractice()
        {
            _override = false;
            try { var ed = scnEditor.instance; if (ed != null) ed.playbackSpeed = 1f; } catch { }
            _shown = int.MinValue; // force the field to refresh
        }

        private static void Nudge(int delta)
        {
            var ed = scnEditor.instance;
            Apply((ed != null ? Effective(ed) : _practicePitch) + delta);
        }

        // Arrow step: 10 normally, 1 while Shift held (fine adjust).
        private static int Step()
        {
            return (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) ? 1 : 10;
        }

        // ── construction ────────────────────────────────────────────────────

        private static void Build()
        {
            _canvasGo = new GameObject("SapphirePitch", typeof(RectTransform));
            UnityEngine.Object.DontDestroyOnLoad(_canvasGo);
            var canvas = _canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 905;
            global::Sapphire.UI.Theme.Overlays.Attach(_canvasGo);
            _canvasGo.AddComponent<GraphicRaycaster>();

            // The header's rhythm (EditorEvents.CtrlH/CtrlGap): 24 tall, 4 apart, text padded 10.
            const float h = 24f, vpad = 3f, gap = 4f, fieldW = 48f;

            var rootGo = new GameObject("PitchBar", typeof(RectTransform));
            rootGo.transform.SetParent(_canvasGo.transform, false);
            _rootRect = (RectTransform)rootGo.transform;
            _rootRect.anchorMin = _rootRect.anchorMax = new Vector2(0f, 0f);
            _rootRect.pivot = new Vector2(0f, 0f);
            _rootRect.anchoredPosition = new Vector2(12f, 12f);
            _rootRect.sizeDelta = new Vector2(0f, h + vpad * 2);
            _bg = rootGo.AddComponent<RoundedRectGraphic>();
            _bg.Radius = UI.Theme.Corner;
            _bg.color = UI.Theme.Panel;   // Tick clears it while the bar sits in the header band
            _bg.raycastTarget = true;

            float x = Pad;
            x += MakeLabel(Loc.T("Pitch"), x, h) + gap * 2f;   // a label stands a little off its control
            x += MakeButton("<", x, h, h, () => Nudge(-Step())) + gap;
            _field = MakeField(x, fieldW, h);                  x += fieldW + gap;
            x += MakeButton(">", x, h, h, () => Nudge(Step())) + gap;
            x += MakeButton(Loc.T("Reset"), x, 0f, h, ResetPractice);
            _rootRect.sizeDelta = new Vector2(x + Pad, h + vpad * 2);
        }

        private const float Pad = 7f;

        // The controls' width without the plate's padding, while the bar is up (the header's
        // right group counts it); 0 when hidden.
        internal static float HeadW => _canvasGo != null && _canvasGo.activeInHierarchy && _rootRect != null
            ? _rootRect.sizeDelta.x - 2f * Pad : 0f;

        // Returns the label's width: its text, so 피치 and Pitch both sit snug against "<".
        private static float MakeLabel(string text, float x, float h)
        {
            var go = UIBuilder.Rect("Lbl", _rootRect);
            var r = (RectTransform)go.transform;
            r.anchorMin = r.anchorMax = new Vector2(0f, 0.5f);
            r.pivot = new Vector2(0f, 0.5f);
            r.anchoredPosition = new Vector2(x, 0f);
            var t = UIBuilder.Tmp(go, text, 12f, TextAnchor.MiddleLeft, Theme.TextMuted);
            float w = Mathf.Ceil(t.GetPreferredValues(text).x);
            r.sizeDelta = new Vector2(w, h);
            return w;
        }

        // w 0 = fit the text plus 10 a side. Returns the width used.
        private static float MakeButton(string text, float x, float w, float h, Action onClick)
        {
            var go = new GameObject("Btn", typeof(RectTransform));
            go.transform.SetParent(_rootRect, false);
            var r = (RectTransform)go.transform;
            r.anchorMin = r.anchorMax = new Vector2(0f, 0.5f);
            r.pivot = new Vector2(0f, 0.5f);
            r.anchoredPosition = new Vector2(x, 0f);
            var b = go.AddComponent<RoundedRectGraphic>();
            b.Radius = UI.Theme.Corner;
            b.color = UI.Theme.ButtonBg;
            b.raycastTarget = true;
            UI.Theme.SuiteTint(go.AddComponent<Button>());   // hover only; ClickHandler acts
            var lblGo = new GameObject("L", typeof(RectTransform));
            lblGo.transform.SetParent(go.transform, false);
            var lr = (RectTransform)lblGo.transform;
            lr.anchorMin = Vector2.zero; lr.anchorMax = Vector2.one;
            lr.offsetMin = Vector2.zero; lr.offsetMax = Vector2.zero;
            var t = UIBuilder.Tmp(lblGo, text, w > 0f ? 14f : 12f, TextAnchor.MiddleCenter, Theme.Text);
            if (w <= 0f) w = Mathf.Ceil(t.GetPreferredValues(text).x) + 20f;
            r.sizeDelta = new Vector2(w, h);
            UI.ClickHandler.Attach(go, onClick);
            return w;
        }

        private static TMP_InputField MakeField(float x, float w, float h)
        {
            var go = new GameObject("Field", typeof(RectTransform));
            go.transform.SetParent(_rootRect, false);
            var r = (RectTransform)go.transform;
            r.anchorMin = r.anchorMax = new Vector2(0f, 0.5f);
            r.pivot = new Vector2(0f, 0.5f);
            r.anchoredPosition = new Vector2(x, 0f);
            r.sizeDelta = new Vector2(w, h);
            var bg = go.AddComponent<RoundedRectGraphic>();
            bg.Radius = UI.Theme.Corner;
            bg.color = UI.Theme.Field;
            bg.raycastTarget = true;
            var txtGo = new GameObject("Text", typeof(RectTransform));
            txtGo.transform.SetParent(go.transform, false);
            var tr = (RectTransform)txtGo.transform;
            tr.anchorMin = Vector2.zero; tr.anchorMax = Vector2.one;
            tr.offsetMin = new Vector2(6f, 0f); tr.offsetMax = new Vector2(-6f, 0f);
            var txt = UIBuilder.Tmp(txtGo, "100", 12f, TextAnchor.MiddleCenter, Theme.Text);
            txt.richText = false;
            var input = UIBuilder.BuildInputField(go, txt);
            UIBuilder.MakeNumericField(input);
            input.text = "100";
            input.onEndEdit.AddListener(t =>
            {
                if (ExprEval.TryParseInt(t, out var v)) Apply(v);
            });
            return input;
        }
    }
}
