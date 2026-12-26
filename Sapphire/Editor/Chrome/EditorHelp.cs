using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Sapphire.UI;

namespace Sapphire
{
    /* Interactive help mode ("?" in the file header strip or beside the tool label).
       While active: a dim blocker swallows all clicks; hovering any Sapphire control highlights
       it with an accent frame (EventSystem.RaycastAll looks THROUGH the blocker), and clicking
       shows that control's documentation in the side panel — What it does / How to use / Keys.
       Topics resolve by walking the hovered hierarchy up against a name→topic table, falling
       back to a per-canvas topic. ESC or the panel's Exit closes. */
    internal static class EditorHelp
    {
        private static GameObject _canvasGo;
        private static RectTransform _canvasRect;
        private static GameObject _blockerGo;
        private static RectTransform _frameRect;
        private static RoundedRectGraphic _frame;
        private static TMPro.TextMeshProUGUI _title;
        private static TMPro.TextMeshProUGUI _body;
        private static RectTransform _bodyRect;
        private static RectTransform _panelRect;
        private static RectTransform _indexPanelRect;
        // topic key → its row background (recoloured to mark the current topic)
        private static readonly Dictionary<string, RoundedRectGraphic> _indexRows =
            new Dictionary<string, RoundedRectGraphic>();
        private static RectTransform _indexContent;   // the scrollable list (rebuilt on search)
        private static string _lastTopicKey;           // re-highlighted after a filter rebuild
        private static bool _open;
        private static readonly List<RaycastResult> _hits = new List<RaycastResult>();
        private static PointerEventData _hoverPed;   // reused by HoverTarget (per-frame while open)

        internal static bool IsOpen => _open;

        internal static void Toggle() { if (_open) Close(); else Open(); }

        // Open straight onto one topic — the "?" buttons that sit on a panel already know which
        // page they want, so they skip the intro and the hunt through Contents.
        internal static void OpenTopic(string key)
        {
            EnsureUi();
            UI.UiAnim.Open(_canvasGo, false);
            _open = true;
            ShowTopic(Topics.ContainsKey(key) ? key : "__intro");
        }

        internal static void Tick()
        {
            if (!_open) return;
            scnEditor ed = null;
            try { ed = scnEditor.instance; } catch { }
            if (ed == null || ed.playMode || !MainClass.EditorSuiteOn) { Close(); return; }
            if (UI.EscKey.Down(UI.EscKey.Layer.Popup)) { Close(); return; }

            // hover: topmost Sapphire element under the cursor (looking through our blocker)
            Transform target = HoverTarget(out string topicKey);
            if (target != null)
            {
                PositionFrame(target);
                UI.UiAnim.Open(_frameRect.gameObject, UI.UiAnim.Kind.Fade);
                if (Input.GetMouseButtonDown(0) && !OverPanel()) ShowTopic(topicKey);
            }
            else
            {
                if (_frameRect != null) UI.UiAnim.Close(_frameRect.gameObject, false, false);
            }
        }

        internal static void Dispose()
        {
            Close();
            if (_canvasGo != null) Object.Destroy(_canvasGo);
            _canvasGo = null;
        }

        private static void Open()
        {
            EnsureUi();
            UI.UiAnim.Open(_canvasGo, false);
            _open = true;
            ShowTopic("__intro");
        }

        private static void Close()
        {
            UI.UiAnim.Close(_canvasGo, false);
            _open = false;
        }

        // ── hover resolution ────────────────────────────────────────────────
        private static Transform HoverTarget(out string topicKey)
        {
            topicKey = null;
            var es = EventSystem.current;
            if (es == null) return null;
            // Reused across frames: this runs every frame while help mode is up, and a fresh
            // PointerEventData per frame was pure garbage. (Same pattern as EditorToolbar's
            // PointerOverSapphireUI.)
            if (_hoverPed == null) _hoverPed = new PointerEventData(es);
            _hoverPed.position = Input.mousePosition;
            _hits.Clear();
            es.RaycastAll(_hoverPed, _hits);
            foreach (var h in _hits)
            {
                if (h.gameObject == null) continue;
                var canvas = h.gameObject.GetComponentInParent<Canvas>();
                var root = canvas != null ? canvas.rootCanvas : null;
                if (root == null) continue;
                string rn = root.name;
                if (rn == "SapphireHelp") continue;              // our own overlay
                // Ordinal: the default overload takes Mono's culture-sensitive compare path.
                if (!rn.StartsWith("Sapphire", System.StringComparison.Ordinal)) continue; // game UI: no topic
                // specific element name first, walking up; else the canvas fallback
                for (var t = h.gameObject.transform; t != null && t != root.transform; t = t.parent)
                {
                    if (Topics.ContainsKey(t.name)) { topicKey = t.name; return t; }
                }
                if (Topics.ContainsKey(rn)) { topicKey = rn; return h.gameObject.transform; }
                return null;
            }
            return null;
        }

        private static bool OverPanel()
        {
            var mp = Input.mousePosition;
            return (_panelRect != null && RectTransformUtility.RectangleContainsScreenPoint(_panelRect, mp, null))
                || (_indexPanelRect != null && RectTransformUtility.RectangleContainsScreenPoint(_indexPanelRect, mp, null));
        }

        private static readonly Vector3[] _corners = new Vector3[4];

        private static void PositionFrame(Transform target)
        {
            var rt = target as RectTransform;
            if (rt == null) rt = target.GetComponent<RectTransform>();
            if (rt == null) return;
            rt.GetWorldCorners(_corners); // overlay canvases: world == screen
            Vector2 min, max;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(_canvasRect, _corners[0], null, out min);
            RectTransformUtility.ScreenPointToLocalPointInRectangle(_canvasRect, _corners[2], null, out max);
            _frameRect.anchoredPosition = (min + max) * 0.5f;
            _frameRect.sizeDelta = new Vector2(Mathf.Abs(max.x - min.x) + 8f, Mathf.Abs(max.y - min.y) + 8f);
        }

        private static void ShowTopic(string key)
        {
            if (key == null || !Topics.TryGetValue(key, out var t)) return;
            if (_title != null) _title.text = t.Key;
            if (_body != null)
            {
                _body.text = t.Value;
                _body.ForceMeshUpdate();
                _bodyRect.sizeDelta = new Vector2(0f, _body.preferredHeight + 20f);
                _bodyRect.anchoredPosition = Vector2.zero;
            }
            HighlightIndexRow(key);
        }

        // mark the current topic in the browsable index (does nothing for __intro / unlisted keys)
        private static void HighlightIndexRow(string key)
        {
            _lastTopicKey = key; // remembered so a search rebuild can re-highlight the open topic
            foreach (var kv in _indexRows)
                kv.Value.color = kv.Key == key ? _rowSelColor : _rowBaseColor;
        }

        private static Color _rowBaseColor => UI.Theme.RowBg;
        private static Color _rowSelColor => UI.Theme.Selected;

        // ── UI ──────────────────────────────────────────────────────────────
        private static void EnsureUi()
        {
            if (_canvasGo != null) return;
            _canvasGo = new GameObject("SapphireHelp", typeof(RectTransform));
            Object.DontDestroyOnLoad(_canvasGo);
            var canvas = _canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 960; // ABOVE every Sapphire canvas (toolbar 953…master 958) so the
                                       // blocker actually swallows the click — else clicking a tool in
                                       // help mode both showed its topic AND activated the tool.
            global::Sapphire.UI.Theme.Overlays.Attach(_canvasGo);
            _canvasGo.AddComponent<GraphicRaycaster>();
            _canvasRect = (RectTransform)_canvasGo.transform;

            // dim blocker: swallows clicks so hovering/clicking can't activate controls
            _blockerGo = new GameObject("Blocker", typeof(RectTransform));
            _blockerGo.transform.SetParent(_canvasGo.transform, false);
            var br = (RectTransform)_blockerGo.transform;
            br.anchorMin = Vector2.zero; br.anchorMax = Vector2.one;
            br.offsetMin = Vector2.zero; br.offsetMax = Vector2.zero;
            var bi = _blockerGo.AddComponent<Image>();
            bi.color = new Color(0f, 0f, 0f, 0.25f);
            bi.raycastTarget = true;

            // accent frame that rides the hovered element
            var frameGo = new GameObject("Frame", typeof(RectTransform));
            frameGo.transform.SetParent(_canvasGo.transform, false);
            _frameRect = (RectTransform)frameGo.transform;
            _frameRect.anchorMin = _frameRect.anchorMax = new Vector2(0.5f, 0.5f);
            _frameRect.pivot = new Vector2(0.5f, 0.5f);
            _frame = frameGo.AddComponent<RoundedRectGraphic>();
            _frame.Radius = UI.Theme.Corner;
            _frame.color = new Color(Theme.Accent.r, Theme.Accent.g, Theme.Accent.b, 0.12f);
            _frame.BorderWidth = 2f;
            _frame.BorderColor = new Color(Theme.Accent.r, Theme.Accent.g, Theme.Accent.b, 0.9f);
            _frame.raycastTarget = false;
            frameGo.SetActive(false);

            // documentation panel, right side
            var panelGo = new GameObject("DocPanel", typeof(RectTransform));
            panelGo.transform.SetParent(_canvasGo.transform, false);
            _panelRect = (RectTransform)panelGo.transform;
            _panelRect.anchorMin = new Vector2(1f, 0.5f);
            _panelRect.anchorMax = new Vector2(1f, 0.5f);
            _panelRect.pivot = new Vector2(1f, 0.5f);
            _panelRect.anchoredPosition = new Vector2(-16f, 0f);
            _panelRect.sizeDelta = new Vector2(380f, 560f);
            var pbg = panelGo.AddComponent<RoundedRectGraphic>();
            pbg.Radius = UI.Theme.Corner;
            pbg.color = UI.Theme.Panel;
            pbg.BorderWidth = 1f;
            pbg.BorderColor = UI.Theme.PanelBorder;
            pbg.raycastTarget = true;

            var titleGo = new GameObject("Title", typeof(RectTransform));
            titleGo.transform.SetParent(panelGo.transform, false);
            var tr = (RectTransform)titleGo.transform;
            tr.anchorMin = new Vector2(0f, 1f); tr.anchorMax = new Vector2(1f, 1f);
            tr.pivot = new Vector2(0.5f, 1f);
            tr.anchoredPosition = new Vector2(0f, -14f);
            tr.sizeDelta = new Vector2(-80f, 24f);
            _title = UIBuilder.Tmp(titleGo, "Help", 16f, TextAnchor.MiddleLeft, Theme.Text);
            _title.fontStyle = TMPro.FontStyles.Bold;
            tr.offsetMin = new Vector2(16f, tr.offsetMin.y);

            // exit button
            var exitGo = new GameObject("Exit", typeof(RectTransform));
            exitGo.transform.SetParent(panelGo.transform, false);
            var er = (RectTransform)exitGo.transform;
            er.anchorMin = er.anchorMax = new Vector2(1f, 1f);
            er.pivot = new Vector2(1f, 1f);
            er.anchoredPosition = new Vector2(-10f, -10f);
            er.sizeDelta = new Vector2(56f, 22f);
            var ebg = exitGo.AddComponent<RoundedRectGraphic>();
            ebg.Radius = UI.Theme.Corner;
            ebg.color = UI.Theme.ButtonBg;
            ebg.raycastTarget = true;
            var elGo = new GameObject("L", typeof(RectTransform));
            elGo.transform.SetParent(exitGo.transform, false);
            var elr = (RectTransform)elGo.transform;
            elr.anchorMin = Vector2.zero; elr.anchorMax = Vector2.one;
            elr.offsetMin = Vector2.zero; elr.offsetMax = Vector2.zero;
            var el = UIBuilder.Tmp(elGo, "× Exit", 12f, TextAnchor.MiddleCenter, Theme.Text);
            el.raycastTarget = false;
            UI.ClickHandler.Attach(exitGo, Close);

            // scrollable body
            var viewGo = new GameObject("Viewport", typeof(RectTransform));
            viewGo.transform.SetParent(panelGo.transform, false);
            var vr = (RectTransform)viewGo.transform;
            vr.anchorMin = Vector2.zero; vr.anchorMax = Vector2.one;
            vr.offsetMin = new Vector2(16f, 14f); vr.offsetMax = new Vector2(-12f, -44f);
            viewGo.AddComponent<RectMask2D>();
            var vi = viewGo.AddComponent<Image>();
            vi.color = new Color(0f, 0f, 0f, 0.01f);
            vi.raycastTarget = true;

            var contentGo = new GameObject("Content", typeof(RectTransform));
            contentGo.transform.SetParent(viewGo.transform, false);
            _bodyRect = (RectTransform)contentGo.transform;
            _bodyRect.anchorMin = new Vector2(0f, 1f); _bodyRect.anchorMax = new Vector2(1f, 1f);
            _bodyRect.pivot = new Vector2(0.5f, 1f);
            _body = UIBuilder.Tmp(contentGo, "", 13f, TextAnchor.UpperLeft, Theme.Text);
            _body.richText = true;
            _body.enableWordWrapping = true;
            _body.raycastTarget = false;

            var scroll = viewGo.AddComponent<ScrollRect>();
            scroll.content = _bodyRect;
            scroll.viewport = vr;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 25f;

            BuildIndex();
        }

        // ── browsable index ──────────────────────────────────────────────────
        // Left-hand directory: categorised, scrollable, clickable list of every topic.
        // Grouping is data (Index) so it stays maintainable; only keys present in Topics
        // are shown. Clicking a row is the non-hover way into a topic's docs.
        private static void BuildIndex()
        {
            _indexRows.Clear();
            var panelGo = new GameObject("IndexPanel", typeof(RectTransform));
            panelGo.transform.SetParent(_canvasGo.transform, false);
            _indexPanelRect = (RectTransform)panelGo.transform;
            _indexPanelRect.anchorMin = new Vector2(0f, 0.5f);
            _indexPanelRect.anchorMax = new Vector2(0f, 0.5f);
            _indexPanelRect.pivot = new Vector2(0f, 0.5f);
            _indexPanelRect.anchoredPosition = new Vector2(16f, 0f);
            _indexPanelRect.sizeDelta = new Vector2(300f, 560f);
            var pbg = panelGo.AddComponent<RoundedRectGraphic>();
            pbg.Radius = UI.Theme.Corner;
            pbg.color = UI.Theme.Panel;
            pbg.BorderWidth = 1f;
            pbg.BorderColor = UI.Theme.PanelBorder;
            pbg.raycastTarget = true;

            // draggable header strip — drag it to move the whole Contents window
            var headGo = new GameObject("Header", typeof(RectTransform));
            headGo.transform.SetParent(panelGo.transform, false);
            var hdr = (RectTransform)headGo.transform;
            hdr.anchorMin = new Vector2(0f, 1f); hdr.anchorMax = new Vector2(1f, 1f);
            hdr.pivot = new Vector2(0.5f, 1f);
            hdr.offsetMin = new Vector2(0f, -34f); hdr.offsetMax = new Vector2(0f, 0f);
            var hbg = headGo.AddComponent<RoundedRectGraphic>();
            hbg.Radius = UI.Theme.Corner;
            hbg.color = UI.Theme.RowBg;
            hbg.raycastTarget = true; // the drag surface
            headGo.AddComponent<UI.DragHandle>();

            var titleGo = new GameObject("Title", typeof(RectTransform));
            titleGo.transform.SetParent(headGo.transform, false);
            var tr = (RectTransform)titleGo.transform;
            tr.anchorMin = Vector2.zero; tr.anchorMax = Vector2.one;
            tr.offsetMin = new Vector2(14f, 0f); tr.offsetMax = new Vector2(-14f, 0f);
            var ttmp = UIBuilder.Tmp(titleGo, Loc.Korean ? "목차" : "Contents", 16f, TextAnchor.MiddleLeft, Theme.Text);
            ttmp.fontStyle = TMPro.FontStyles.Bold;
            ttmp.raycastTarget = false;

            // search box — filters the list live
            var fieldGo = new GameObject("Search", typeof(RectTransform));
            fieldGo.transform.SetParent(panelGo.transform, false);
            var fr = (RectTransform)fieldGo.transform;
            fr.anchorMin = new Vector2(0f, 1f); fr.anchorMax = new Vector2(1f, 1f);
            fr.pivot = new Vector2(0.5f, 1f);
            fr.offsetMin = new Vector2(12f, 0f); fr.offsetMax = new Vector2(-12f, 0f);
            fr.anchoredPosition = new Vector2(0f, -42f);
            fr.sizeDelta = new Vector2(0f, 26f);
            var fbg = fieldGo.AddComponent<RoundedRectGraphic>();
            fbg.Radius = UI.Theme.Corner;
            fbg.color = UI.Theme.Field;
            fbg.raycastTarget = true;
            var stGo = new GameObject("T", typeof(RectTransform));
            stGo.transform.SetParent(fieldGo.transform, false);
            var str = (RectTransform)stGo.transform;
            str.anchorMin = Vector2.zero; str.anchorMax = Vector2.one;
            str.offsetMin = new Vector2(8f, 0f); str.offsetMax = new Vector2(-8f, 0f);
            var stxt = UIBuilder.Tmp(stGo, "", 12.5f, TextAnchor.MiddleLeft, Theme.Text);
            stxt.richText = false;
            var phGo = new GameObject("PH", typeof(RectTransform));
            phGo.transform.SetParent(fieldGo.transform, false);
            var phr = (RectTransform)phGo.transform;
            phr.anchorMin = Vector2.zero; phr.anchorMax = Vector2.one;
            phr.offsetMin = new Vector2(8f, 0f); phr.offsetMax = new Vector2(-8f, 0f);
            var phTmp = UIBuilder.Tmp(phGo, Loc.Korean ? "검색…" : "Search…", 12.5f, TextAnchor.MiddleLeft, Theme.TextMuted);
            phTmp.raycastTarget = false;
            var input = UIBuilder.BuildInputField(fieldGo, stxt);
            input.lineType = TMPro.TMP_InputField.LineType.SingleLine;
            input.placeholder = phTmp; // TMP shows/hides it as the field empties/fills
            input.onValueChanged.AddListener(RebuildIndexList);

            // scroll viewport (below the title + search)
            var viewGo = new GameObject("Viewport", typeof(RectTransform));
            viewGo.transform.SetParent(panelGo.transform, false);
            var vr = (RectTransform)viewGo.transform;
            vr.anchorMin = Vector2.zero; vr.anchorMax = Vector2.one;
            vr.offsetMin = new Vector2(10f, 12f); vr.offsetMax = new Vector2(-8f, -80f);
            viewGo.AddComponent<RectMask2D>();
            var vi = viewGo.AddComponent<Image>();
            vi.color = new Color(0f, 0f, 0f, 0.01f);
            vi.raycastTarget = true;

            var contentGo = new GameObject("Content", typeof(RectTransform));
            contentGo.transform.SetParent(viewGo.transform, false);
            _indexContent = (RectTransform)contentGo.transform;
            _indexContent.anchorMin = new Vector2(0f, 1f); _indexContent.anchorMax = new Vector2(1f, 1f);
            _indexContent.pivot = new Vector2(0.5f, 1f);
            _indexContent.anchoredPosition = Vector2.zero;
            _indexContent.sizeDelta = Vector2.zero;

            var scroll = viewGo.AddComponent<ScrollRect>();
            scroll.content = _indexContent;
            scroll.viewport = vr;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 25f;

            RebuildIndexList("");
        }

        // (Re)build the directory rows, filtered by a case-insensitive title match. MANUAL y-layout
        // with explicit top-stretch rows — the earlier VerticalLayoutGroup left-clipped the labels.
        private static void RebuildIndexList(string filter)
        {
            if (_indexContent == null) return;
            for (int i = _indexContent.childCount - 1; i >= 0; i--)
                UnityEngine.Object.DestroyImmediate(_indexContent.GetChild(i).gameObject);
            _indexRows.Clear();

            string f = filter != null ? filter.Trim() : "";
            float y = 0f;
            const float rowH = 24f, headH = 22f, gap = 2f;
            foreach (var cat in Index)
            {
                var scored = new List<KeyValuePair<int, string>>();
                foreach (var k in cat.Keys)
                {
                    if (!Topics.ContainsKey(k)) continue;
                    int sc = PrismBridge.Score(Topics[k].Key, f);
                    if (sc >= 0) scored.Add(new KeyValuePair<int, string>(sc, k));
                }
                if (f.Length > 0) UI.SettingsSearch.StableSortByKey(scored);
                var matches = new List<string>();
                foreach (var kv in scored) matches.Add(kv.Value);
                if (matches.Count == 0) continue;
                MakeIndexHeader(Loc.Korean ? cat.Ko : cat.En, y, headH); y -= headH + gap;
                foreach (var k in matches) { MakeIndexRow(k, Topics[k].Key, y, rowH); y -= rowH + gap; }
                y -= 4f; // gap between categories
            }
            _indexContent.sizeDelta = new Vector2(0f, -y + 4f);
            _indexContent.anchoredPosition = Vector2.zero;
            HighlightIndexRow(_lastTopicKey);
        }

        private static void MakeIndexHeader(string label, float y, float h)
        {
            var go = new GameObject("Header", typeof(RectTransform));
            go.transform.SetParent(_indexContent, false);
            var r = (RectTransform)go.transform;
            r.anchorMin = new Vector2(0f, 1f); r.anchorMax = new Vector2(1f, 1f);
            r.pivot = new Vector2(0.5f, 1f);
            r.anchoredPosition = new Vector2(0f, y);
            r.sizeDelta = new Vector2(0f, h);
            var lGo = new GameObject("L", typeof(RectTransform));
            lGo.transform.SetParent(go.transform, false);
            var lr = (RectTransform)lGo.transform;
            lr.anchorMin = Vector2.zero; lr.anchorMax = Vector2.one;
            lr.offsetMin = new Vector2(6f, 0f); lr.offsetMax = new Vector2(-4f, 0f);
            var t = UIBuilder.Tmp(lGo, label, 12f, TextAnchor.LowerLeft, Theme.Accent);
            t.fontStyle = TMPro.FontStyles.Bold | TMPro.FontStyles.UpperCase;
            t.raycastTarget = false;
        }

        private static void MakeIndexRow(string key, string title, float y, float h)
        {
            var go = new GameObject("Row", typeof(RectTransform));
            go.transform.SetParent(_indexContent, false);
            var r = (RectTransform)go.transform;
            r.anchorMin = new Vector2(0f, 1f); r.anchorMax = new Vector2(1f, 1f);
            r.pivot = new Vector2(0.5f, 1f);
            r.anchoredPosition = new Vector2(0f, y);
            r.sizeDelta = new Vector2(0f, h);
            var bg = go.AddComponent<RoundedRectGraphic>();
            bg.Radius = UI.Theme.Corner;
            bg.color = _rowBaseColor;
            bg.raycastTarget = true;
            _indexRows[key] = bg;

            var lGo = new GameObject("L", typeof(RectTransform));
            lGo.transform.SetParent(go.transform, false);
            var lr = (RectTransform)lGo.transform;
            lr.anchorMin = Vector2.zero; lr.anchorMax = Vector2.one;
            lr.offsetMin = new Vector2(8f, 0f); lr.offsetMax = new Vector2(-6f, 0f);
            var lbl = UIBuilder.Tmp(lGo, title, 12.5f, TextAnchor.MiddleLeft, Theme.Text);
            lbl.enableWordWrapping = false;
            lbl.overflowMode = TMPro.TextOverflowModes.Ellipsis;
            lbl.raycastTarget = false;

            UI.ClickHandler.Attach(go, () => ShowTopic(key));
        }

        // category → topic keys, ordered. Localised header + only-existing-keys enforced at build.
        private sealed class Cat
        {
            public readonly string En, Ko;
            public readonly string[] Keys;
            public Cat(string en, string ko, string[] keys) { En = en; Ko = ko; Keys = keys; }
        }

        private static readonly Cat[] Index =
        {
            new Cat("Tools", "도구", new[]
            {
                "ToolCircle", "ToolFreeAngle", "ToolPseudo", "ToolZip", "ToolMagic",
                "ToolTrack", "ToolDeco", "ToolInspector", "ToolCamera", "ToolVfx", "ToolBar",
                "PseudoMenu", "ZipMenu",
            }),
            new Cat("Panels", "패널", new[]
            {
                "AnglePad",
                "EventDock", "SapphireLevelMenu", "SapphireCopyPanel", "SapphirePresets",
                "SapphireCameraCard", "SapphireEasePicker", "SapphireTileMenu", "SapphireFilterPicker",
                "SapphirePopup",
            }),
            new Cat("Timeline & camera", "타임라인 · 카메라", new[]
            {
                "SapphireEditorEvents", "SapphireTimelineFold", "SapphireEventTabs", "CamMode",
                "Lane", "CamInspector", "CameraMenu", "GraphBtn", "SapphireGraph", "SapphireBezier",
                "SapphirePitch",
            }),
            new Cat("Chrome", "크롬", new[]
            {
                "FileChip", "SettingsChip", "GameSettingsChip", "LeaveChip",
                "HelpChip", "SapphireMasterSwitch", "SapphireEditorChrome", "SapphireToolbar",
            }),
        };

        /* ── documentation ───────────────────────────────────────────────────
           key → (title, body). Keys are GameObject names (specific) or root canvas names
           (per-feature fallback). KEEP CURRENT when features change.

           Bodies are verbatim (@"…") literals, so what you see in the file is what the panel
           shows: real line breaks, a blank line for a paragraph break, <b>…</b> for bold. The
           one escape is a double quote, written "". Entries are grouped in the same order as
           Index above, so the file reads like the Contents list. Korean lives in
           EditorHelpKo.cs under the same keys and the same grouping. */
        private static readonly Dictionary<string, KeyValuePair<string, string>> Topics = Build();

        // en/ko variants picked once at table build (language changes need a rebuild = relaunch).
        // English text lives here; the Korean title/body come from EditorHelpKo (the one file to
        // edit for translations). A key missing there falls back to English.
        private static void Add(Dictionary<string, KeyValuePair<string, string>> d,
            string key, string title, string body)
        {
            if (Loc.Korean && EditorHelpKo.TryGet(key, out var kt, out var kb))
                d[key] = new KeyValuePair<string, string>(kt ?? title, kb ?? body);
            else
                d[key] = new KeyValuePair<string, string>(title, body);
        }

        private static Dictionary<string, KeyValuePair<string, string>> Build()
        {
            var d = new Dictionary<string, KeyValuePair<string, string>>();

            Add(d, "__intro", "Help mode",
@"<b>What this is</b>
Browse every tool and panel from the <b>Contents</b> list on the left — click an entry to read its docs here.

Or point at any Sapphire control: it highlights, and clicking it jumps straight to its documentation.

<b>Keys</b>
ESC — exit help mode.");

            // ── Tools ─────────────────────────────────────────────────────

            Add(d, "ToolCircle", "Circular path",
@"<b>What it does</b>
Builds a curved path after the selected tile. Shape: Circle (evenly bent tiles), Star (Star Calculator: pseudo points around a circle, optionally as mid-spins) or Pseudo circle (a circle made only of 2-hit pseudos).

<b>How to use</b>
Select a tile, open the tool, pick a Shape and set its values. Generate builds it in one undo.
Pseudo circle: Pseudo per round is how many pairs close a full circle, Pseudo angle the gap inside each pair; the dialog shows each pair's angles and beats. Pair spacing puts ScaleRadius on every pair so they don't fold onto each other (100% = none); the tile after the circle is spaced too, and the next tile you add after it gets the old radius back. Keep BPM adds the SetSpeed that makes one pair per beat. Curve the other way adds a Twirl on the selected tile and on the circle's last tile, so the planet spins the same way after it.

<b>Keys</b>
1 — open (no tile selected).");

            Add(d, "ToolFreeAngle", "Free angle",
@"<b>What it does</b>
Aim the next tile freely with the mouse.

<b>How to use</b>
Toggle the tool (or hold left-Alt) with a single tile selected; the preview follows the cursor. Left-click places. Leaving without placing reverts the preview.

<b>Keys</b>
2 — toggle (no tile selected). Left-Alt — hold for quick use.");

            Add(d, "ToolPseudo", "Pseudo",
@"<b>What it does</b>
Converts tiles into pseudos (multi-hit tiles). Beat-neutral: a pseudo replaces one beat with K hits.

<b>How to use</b>
Single tile: with the tool on, click the selected tile again to convert. Multi-select: a dialog offers interval + style (Upwards / Sideways / Inline) — pseudos are added ON TOP of the selected path.

<b>Submenu</b>
One row: mode (Flip direction / Keep direction / Insert / Midspin), Keys, Angle. Flip and Keep split the clicked tile's own beat, so later tiles keep their time; Insert and Midspin add hits after it. ▲ Upwards / ▼ Downwards picks the side the pseudo opens to; the other side adds a Twirl on the tile (and one back after the pseudo unless it flips direction). A turning tile keeps its own side. A Twirl landing on a SetSpeed of ×1.5 or more gets a warning.

<b>Keys</b>
3 — toggle (no tile selected). The key count comes from the submenu.");

            Add(d, "ToolZip", "Zip",
@"<b>What it does</b>
Replaces a tile with a zip — a run of redirecting tiles + swirls totalling 360° (8k = 45° per tile).

<b>How to use</b>
With the tool on, click the selected tile again to zip it. The submenu picks the key count (from 4k) and the total duration in beats (default 2 = 360°).

<b>Keys</b>
4 — toggle (no tile selected). The key count comes from the submenu.");

            Add(d, "ToolMagic", "Magic shape",
@"<b>What it does</b>
Magic-circle toolkit: MULTIPLY retimes the selection so every hit lands at a target BPM (or ×multiplier, or reshapes the angles instead), CREATE sweeps a tile range into an N-vertex shape with a ghost preview, ROTATE offsets tile angles across a range.

<b>How to use</b>
Open the panel and pick a tab; the line under the tabs says what it does. Select tiles in the editor (Multiply works on the selection; Create/Rotate ranges follow it) and Apply — the status line says what changed. Try ▶ applies, plays from the first tile and undoes when you stop.

<b>Keys</b>
5 — toggle (no tile selected).

<b>Credits</b>
MagicShapeMultiply (tjwogud, JofoDuh) + MappingHelper (Sprout34).");

            Add(d, "ToolTrack", "Track tools",
@"<b>What it does</b>
Track VFX generators: FADE IN/OUT (randomized MoveTrack animations), EXPLODE (rippling shockwave), SIZE (eased scale ramps), MULTI (decoration copies of the track ± fake planets, and animating tagged copies), GENERATE (append tiles from an angle string, T = twirl, with ghost preview).

<b>How to use</b>
Pick a tab (the line under it says what it does), select the tiles in the editor — every range follows the selection — tune the min/max rows (click a row label to enable/disable it) and Apply: one undo step, and the status line counts what changed. Try ▶ applies, plays from the range start and undoes when you stop.

<b>Keys</b>
6 — toggle (no tile selected).

<b>Credits</b>
MappingHelper (Sprout34).");

            Add(d, "ToolDeco", "Deco tools",
@"<b>What it does</b>
Decoration generators: FLIPBOOK (image-sequence folder → animated decoration), EXTRACT (video → frame folder), 3D STACK (N lerped decoration copies with a color gradient), LYRICS (text parts as game text or font-rendered PNGs, with appear/disappear moves).

<b>How to use</b>
Save the level first — file paths are relative to the level folder. Pick a tab, select the tiles (ranges follow the selection), fill the fields and Apply. Try ▶ applies, plays from the range start and undoes when you stop.

<b>Keys</b>
7 — toggle (no tile selected).

<b>Credits</b>
MappingHelper (Sprout34).");

            Add(d, "ToolInspector", "Inspector",
@"<b>What it does</b>
Event format-painter: copy one tile's events, paste onto others.

<b>How to use</b>
With the tool on, click the selected tile again to CAPTURE its events. Right-click any tile to PASTE. The panel that appears is the paste filter — untick types you don't want pasted.

<b>Keys</b>
8 — toggle (no tile selected).");

            Add(d, "ToolCamera", "Camera path",
@"<b>What it does</b>
Overlays every MoveCamera keyframe: cyan dots (orange = player-relative) joined by dotted lines.

<b>How to use</b>
Click a dot for its details card and the framed-area box. ▶ on the card plays that move on the editor's real camera, as play shows it: from the view play has just before it, with its real duration and ease. ■, Esc or a click on the level stops it; the camera then goes back to where it was.

<b>Submenu</b>
▶ Play all — the whole sequence on the real camera. ▶ Selected — from the selected keyframe. Play Gaps — wait out the real beat gaps between events. Audio — play the song alongside (on by default).

<b>Keys</b>
9 — toggle (no tile selected).");

            Add(d, "ToolVfx", "VFX preview",
@"<b>What it does</b>
Hides ALL UI — Sapphire and the game's — for a clean view of the level. Stays hidden through play-testing.

<b>Keys</b>
0 — toggle (no tile selected). ESC — exit (the only way out; the toolbar is hidden too).");

            Add(d, "ToolBar", "Toolbox",
@"<b>What it does</b>
The Sapphire tool strip, grouped by function: build (curved path, free angle, pseudo, zip, magic shape) · generate (track tools, deco tools) · events (inspector) · view (camera path, VFX preview). Hover a tool for a hint below the bar; click a tool's icon here in help mode for its full docs.

<b>Keys</b>
Digits 1–0 select tools when no tile is selected — off by default; turn on Keybinds › Toolbar shortcuts to use them.");

            Add(d, "PseudoMenu", "Pseudo submenu",
@"<b>What it does</b>
Settings for the pseudo tool.

<b>Row</b>
Flip direction — Keys hits the tap angle apart, the last new tile sweeping the rest (2 keys: 30 150); the rest of the chart turns round with it. Needs an even Keys count and Keys × angle under 180°. Keep direction — Keys presses where the tile's hit was, the tap angle apart; the chart carries on in the same direction and nothing after it moves. Insert — taps added after the tile. Midspin — interleaved tap+midspin pairs (exact return to course).
Keys — hit count (drag the label, or type). Angle — one number is the gap between taps; a list like 30 60 90 gives each tap its own angle. ▾ opens the presets.");

            Add(d, "ZipMenu", "Zip submenu",
@"<b>What it does</b>
Parameters for the zip tool.

<b>Keys</b> — hit count, minimum 4.
<b>Beats</b> — total sweep duration; 2 beats = 360° (the default). Each tile's charter = beats×180/N (2-beat 8k = 45°).");

            // ── Panels ────────────────────────────────────────────────────

            Add(d, "AnglePad", "Angle pad",
@"<b>What it does</b>
Appends a whole run of tiles from a line of RELATIVE angles (the charter convention: 180 = straight, 90 = quarter turn, 0 = U-turn). Quick chart keeps one pad open at all times.

<b>Syntax</b>
Space-separated angles. Maths works per value — 180-30, 360/8, 2*45. A trailing <b>t</b> twirls that tile: 30t 30t 180; a trailing <b>m</b> follows it with a midspin: 90m 180. Parenthesised groups repeat with *: (30t 150 180)*4, and groups can nest.

<b>Buttons</b>
Swirl — invert the very first tile's twirl, for the FIRST repetition only. It does not touch what you typed: a twirl in the expression is part of the SHAPE, so rewriting it would change every repetition and the run would stop being that shape. What this says is narrower — the path already enters turning the right way, so the leading twirl is redundant this once. It lights up while it is on.
+ — duplicate this pad, carrying its text and repeat count (each pad is a scratch preset).
× n — lay the expression down n times. Separate from (…)*n on purpose: as a count the expression stays one UNIT, so flipping its leading twirl costs only the FIRST pass, and the spin carries into the rest.
Add to Shape Library — save the run (repeats included) under From Angle Pad.
Place — build it onto the selected tile, in one undo.

<b>Keys</b>
Shift+G — new pad. Enter — Place (with several pads open, Enter arms a pick and the digit keys choose one).");

            Add(d, "EventDock", "Event palette",
@"<b>What it does</b>
The event palette as persistent TOOLS: pick an event, then stamp it on tiles repeatedly.

<b>How to use</b>
Left column switches category. Click an event to select it as the tool. RIGHT-click tiles to stamp rapidly; LEFT-click selects a tile first, a second click stamps.

<b>Keys</b>
With a tile selected: digits 1–9 pick the nth event of the current category, Enter stamps it. ESC deselects the tool.");

            Add(d, "SapphireLevelMenu", "Level settings popup",
@"<b>What it does</b>
The game's level-settings panel, hosted wide with a labeled tab rail. The game owns every field — Sapphire only hosts it.

<b>Keys</b>
ESC closes.");

            Add(d, "SapphireCopyPanel", "Mirror & selective copy",
@"<b>What it does</b>
Appears with 2+ tiles selected.

<b>Mirror</b>
Flips the selection AND mirrors decoration/event positions (the vanilla flip doesn't). Preserve beats adds a twirl on the first tile.

<b>Copy</b>
Per-category / per-type checkboxes choose what a copy carries. Copy, then paste normally.

<b>Inspector mode</b>
While the Inspector tool holds a capture, this panel becomes its paste filter.");

            Add(d, "SapphirePresets", "Event presets",
@"<b>What it does</b>
Named bundles of events, applied per tile via the Inspector tool.

<b>How to use</b>
Capture a tile (Inspector), then + Save capture. Click a preset to load it as the capture — stamp tiles as usual. Right-click a row to rename, × deletes.

<b>Note</b>
Presets persist across sessions.");

            Add(d, "SapphirePatterns", "Patterns (experimental)",
@"<b>What it does</b>
Writes repeated events as one pattern instead of one at a time. Everything it writes is ordinary game events.

<b>Tabs</b>
Train — the captured events every N beats across a tile range. Beats are musical: subdivisions and magic shapes don't change the spacing, a real tempo change does.
Ramp — copies of one captured event with fields moving from start to end through an ease, one per tile or all on its own tile (a cascade).
Ramp ▸ Step — the events of a group of tiles repeated on the next groups, adding the same amount to a field each time (- to go down).
Camera — zoom punch / rotation sway pulses: a set plus a tween back, every N beats.
Retime — one BPM SetSpeed per tile so a free-angle run keeps an even rhythm (1/N beat, or the run's own length). The tile after the range gets its old speed back.

<b>How to use</b>
Build the events on a tile with the game's inspector, select that tile, Capture. Set the range (Sel = selection), then write. One write = one undo.

<b>Turning groups along a curve</b>
1. Put a PositionTrack with a rotation on the first tile of the first group. To shrink the group too, set its scale and add a ScaleRadius.
2. Select every tile of that group. In Ramp ▸ Step, press Capture selected tiles.
3. Set Groups, then type the amount for rotation (and for each scale).
4. Leave Keep each group in one piece on: the position offsets are worked out for you, and the planets follow the turned tiles. Gap between groups 1 = touching.
5. Write steps. Writing again changes the same events instead of adding more.
Tiles after the last group keep its rotation and scale until the next PositionTrack or ScaleRadius.

<b>Note</b>
Needs Experimental tools on (Features tab). The tile menu adds Hide / show tile and Place track segment.");

            Add(d, "SapphireMultitrack", "Multitrack",
@"<b>What it does</b>
A second, decorative track that two fake planets play at their own BPM. Everything it writes is ordinary decorations and events, so the level plays without the mod.

<b>How to use</b>
Right-click a tile → Create multitrack here; it opens in the track editor (below), and Edit multitrack on the host opens it again. Clicking any of its objects in the scene opens it in the track editor too; picked from the decorations menu, it stays there to edit as a decoration. Quick edit (tile keys) in the palette charts it with the tile keys instead: they add fake tiles after the cursor ring; Backspace deletes, ←/→ move the cursor, I toggles a twirl, Esc leaves. Position X/Y moves the whole track in one edit (dragging the first fake tile works too); Relative to Camera keeps it in one spot on screen; such a track is saved at opacity 0 with its planets hidden, so the editor without Sapphire doesn't show it, and play turns it on. The editor's direction-button ring follows the cursor; the key pointing back deletes, as on a real tile. In the editor a tile-placed track always shows; a camera-placed one shows only while it is open or a selected tile falls inside its run, so it doesn't cover every tile. Play shows a track by its own hiding setting.

<b>Options</b>
Fake end tile — the last fake tile shows the Portal icon of a real level's end.
Tile animation — Like the main track (default): fake tiles appear and go as the game's AnimateTrack makes the main track's tiles do at the host, then as the track's own AnimateTrack says, in the track editor's playtest too. Custom: Fade passed tiles and the reveal rows in Advanced.
A new track starts in the game's default track colour (#debb7b) and the level's track style. Hiding outside the run hides the planets too. A SetSpeed inside the track shows the game's rabbit/snail icon on its fake tile, and a hold's tiles show the hold arrow and release icon. In the decoration menu a multitrack's objects sit in one Multitracks folder, one group per track.
Advanced — track style and opacity; with hiding on, the fade-in lead, length and ease and the fade-out delay, length and ease, and with a Custom tile animation also reveal the whole track or tile by tile and the appear scale/offset/spin (Start animation presets fill them); with passed-tile fade on, its length, ease and the scale/offset/spin passed tiles move to (End animation presets; the end tile takes that pose as the track fades out). Earlier tiles draw on top of later ones; planets above all. On the end tile the planets keep orbiting until the track hides (or the level ends).
Over the main track / Layer — a track draws under the main track unless Over the main track is on (then over its planets too); among tracks the higher Layer is on top, the later track on a tie.
Hit event tag — events with this event tag (anywhere in the level, any timed event) are copied onto every fake hit. Keep the originals switched off; the copies are on. Rebuild refreshes the copies after you edit the originals.

<b>Track editor</b>
Swaps the multitrack in as the level itself: every game and Sapphire tool works on it (SetSpeed, Pause, pseudo, shapes, tile events), the main track stays as a dimmed still copy, and Back to main (palette, the chip at the top, or Esc with nothing selected) writes it back as one undo step. The palette stays open there; the BPM is the level's own song setting, and changing it or the start re-syncs the song. Moves, camera, screen and sound events and decorations made inside come back to the main level; the planets ride tiles a MoveTrack moves. Holds, free roam, a player-relative camera and RecolorTrack can't be drawn there and are counted in the message.

<b>Press its hits on the main track</b>
On (the default for a new track), the track's beats become real presses on the main track. Sapphire keeps the multitracks in step with the main track when you press Play, when you leave the track editor and when you flip this switch, if a tile's time or a track changed since; until then the switch reads ""updates on Play"". Every event the track writes (its decoration moves, sounds and baked events) sits on the main tile playing at its time, a hit's on that hit's tile, instead of all on the host; a camera move relative to its tile stays on the host. Each hit splits its main tile with an invisible midspin, so no main tile moves. A hit within 5 ms of a main hit becomes a chord, except a track's end tile, which is that main hit. Every sync puts the tiles back first; switching a track off takes its hits out. Remove hits puts the main track back. Hits inside a hold keep the hold on its first key (an auto midspin carries the planet on); there, a tap pressed before the previous tap's exact moment is lost, and taps closer than the Perfect window are counted as too close. A split hold keeps the level's orbit radius; its tile is drawn over the hold bars and under the planets with its hold arrow (even over a SetSpeed's rabbit/snail), appears and goes with the level's tile animation, and slides over the hold to one radius short of the next tile, the planets sliding with it; Mute hold sounds in tapped holds (on by default) silences the pieces' hold sounds. Taps off the beat would break the rainbow of the hold's line, so there one drawn line shows instead: a picture saved beside the level (sapphire-hold-….png), to share with it. Fingers per tapped hold (1 by default) starts those holds as a chord of that many keys, so the player holds with that many fingers and plays the hits with the rest. Letting one of them go before the hold ends is a death; only Sapphire checks that, so players without it can still let go at a hit. Hits on a midspin, Pause or free-roam tile are skipped and counted.

<b>Note</b>
Each edit touches only this track's own decorations — never the level's others. Rebuild forces one full reload if the scene ever falls out of step.");

            Add(d, "SapphireCameraCard", "Camera keyframe card",
@"<b>What it does</b>
Details for the selected camera keyframe: floor, relativeTo, offset, zoom, rotation, duration, ease. ▶ plays the move on the real camera; ■ stops it.");

            Add(d, "SapphireEasePicker", "Ease picker",
@"<b>What it does</b>
Picks an ease with VISUAL curve previews — every curve is plotted from the game's own runtime easing, overshoots included.

<b>How to use</b>
Right-click a keyframe in the timeline's CAM mode. The current ease is highlighted; click a cell to apply (undo works). The Custom cell opens the bezier editor. ESC or clicking outside closes.");

            Add(d, "SapphireTileMenu", "Tile menu",
@"<b>What it does</b>
Right-click a tile: Copy / Cut / Paste / Delete / Rotate.

<b>Note</b>
While an event or Inspector tool is active, right-click belongs to that tool instead.");

            Add(d, "SapphireFilterPicker", "Filter manager",
@"<b>What it does</b>
Manages the selected tile's filter events: the left sidebar has the tile's filter events and the game's 207 advanced filters, each drawn on a small picture of the current view (legacy SetFilter events get the game's localized filter list instead); the right sidebar holds the event's settings and the filter's parameters. Nothing else needs to be open.

<b>How to use</b>
It belongs to the timeline's FILTER mode: entering FILTER pins it to the left sidebar and Filter settings to the right, each its side's only tab, and hides the event palette, the decoration panel and the event settings panel; leaving FILTER closes it and brings them all back as they were. Other modes never touch the layout. The Events palette's Filter manager row, a filter event's page in the event panel and the Filters… chip by the game's panel open it too, switching the timeline to FILTER. It follows the tile selection. Opening adds nothing: clicking a filter applies it to the highlighted event (undo works), and on a tile with no filter event it adds one first. + New filter event adds another; × on a row deletes it. On / Off at the start of a row says whether the event turns its filter on or off.

<b>Finding a filter</b>
The buttons under the search box show one kind of look: Blur, Glitch & TV, Color, Distort, Edges & comics, Light, Weather, Film, Pixel. ★ on a filter keeps it in Favorites; Recent has the last 12 you picked. Search looks in the names, the looks and the settings: typing size finds every filter with a size setting. Pictures turns the small pictures off and on.

<b>Settings</b>
Filter settings on the right has the event's fields and the filter's own settings. Drag a slider to see the filter change; let go to keep the value. The slider covers the game's range, and the field takes any number. ↺ puts a setting back to its default. An empty field keeps the value the filter already has.

<b>Several at once</b>
With Select events on, a pick or a setting changes every filter event you have selected.

<b>Preview</b>
◉ Preview shows the filters play mode would have on at the selected tile. Hovering a filter in the list, with Preview on or off, shows that filter alone until the pointer leaves it.

<b>Keys</b>
None: switch the timeline out of FILTER mode to close it.");

            Add(d, "SapphireEventSelect", "Select events",
@"<b>What it does</b>
Picks events on any number of tiles, to group, edit, copy or delete them together.

<b>How to use</b>
1. Press Select in the timeline's header, or G.
2. Click what you want. A second click takes it out again.
   • A tile: all of its events. Shift+click a second tile for everything between the two.
   • A mark in the timeline, or a row in the event panel: that event.
   • Drag over empty timeline: every mark in the box.
3. Use the bar: Group, Edit, Copy or Delete. All types limits clicks to the types you choose.
4. Press Done or Esc to leave.

<b>Pasting</b>
Select the tile to start from and paste. The events keep their distances, and copies from a group join that group.

<b>Keys</b>
G on / off · Ctrl/Cmd+G group · Ctrl/Cmd+C copy · Ctrl/Cmd+X cut · Delete delete · Esc leave");

            Add(d, "SapphireGroups", "Event groups",
@"<b>What it does</b>
Lists the level's event groups: named sets of events on any tiles. Each also has a bar above the timeline's lanes.

<b>How to use</b>
Turn on Select events, pick events and press Group. Click a group, here or its bar, to pick all of its events; Shift+click adds them to the ones picked. On / Off turns all of its events on or off. ▾ has the rest: edit the settings its events share, rename, add or take out the picked events, use it in Ramp's Step, ungroup, or delete it with its events.

<b>Good to know</b>
Groups save with the level and open without Sapphire, as editor comments around the events. The order of a tile's events never changes. An event can be in more than one group. On its tile, the event panel shows a group as a folder.");

            Add(d, "SapphirePopup", "Message box",
@"<b>What it does</b>
Sapphire-styled version of the editor's popups; buttons proxy the game's own.");

            // ── Timeline & camera ─────────────────────────────────────────

            Add(d, "SapphireEditorEvents", "Timeline",
@"<b>What it does</b>
Event timeline on real song time: markers by category, playhead, zoom, transport (play/rewind · clock · BPM), mode chip (EDIT/PLAY toggle · difficulty · NO FAIL · AUTO).

<b>How to use</b>
Click a marker — jumps to its tile and opens that exact event. Click empty strip — moves the playhead (drag to scrub). Wheel pans when zoomed; Ctrl/Cmd + wheel zooms. Click a lane's name to show only that lane; click it again to show them all. Drag the thin line under a lane's name to change that lane's height.

<b>Modes</b>
The mode button under the zoom controls switches between NORMAL / CAM / DECO / FILTER — the CDF workspaces. In help mode, click that button for details; the CAM workspace guide covers keyframe editing.

<b>Keys</b>
The centre-bottom arrow folds/expands the strip; drag the strip's TOP EDGE to resize lane height.");

            Add(d, "SapphireTimelineFold", "Timeline fold",
@"<b>What it does</b>
Folds the timeline away / brings it back. Points down when open, up when folded.");

            Add(d, "SapphireEventTabs", "Event tab rail",
@"<b>What it does</b>
The selected tile's events as icon tabs.

<b>How to use</b>
Click a tab to open that event; right-click deletes it. With several events of one type, numbered chips appear — click a number to jump straight to that instance.");

            Add(d, "CamMode", "Timeline mode menu",
@"<b>What it does</b>
Switches the strip between the CDF workspaces: NORMAL (all events by category), CAM (camera keyframes), DECO (decoration events, lanes = the tags visible in the current view, top 8 by use), FILTER (SetFilter events, lanes per filter).

<b>Deco / Filter</b>
Same bar view as CAM: tweens as duration bars, whole bar clickable, right-click = ease picker. Lanes follow the view — pan to see other tags.");

            Add(d, "Lane", "CAM mode — camera keyframe workspace",
@"<b>Layout</b>
One layer per property: Position / Rotation / Zoom. Tweens draw as duration bars (head, body to the end beat, cap); duration-0 SET keyframes are thin ticks. A set tick and a tween starting together are a pair.

<b>Selecting</b>
Click anywhere on a bar (whole body counts) — the keyframe turns white, its tile is selected, and an inline row of editable fields opens at the top of the strip.

<b>Retiming</b>
Click a LANE LABEL (e.g. Zoom) to expand its diamond sub-row — dragging happens only there. Pairs fan apart so each diamond stays clickable; a ghost diamond follows the cursor. Retiming one property of an event that carries several SPLITS it into its own event (one undo).

<b>Creating</b>
RIGHT-click EMPTY lane space = new set keyframe for that property at that tile, carrying the current value.

<b>More</b>
RIGHT-click a keyframe = visual ease picker. GRAPH button (or the row's Graph button) = AE-style graph editor. ESC deselects.");

            Add(d, "CamInspector", "Inline keyframe fields",
@"<b>What it does</b>
Editable fields for the selected keyframe: duration (beats), position X/Y, rotation, zoom — plus Ease and Graph buttons.

<b>How to use</b>
Type a value to set AND enable that property; CLEAR a field to disable it (the panel's on/off toggle equivalent). Every commit is one undo step.");

            Add(d, "CameraMenu", "Camera playback",
@"<b>What it does</b>
Plays the camera keyframe sequence on the editor's real camera with the game's own camera code: position, rotation, zoom, ease and relativeTo as in play. The path overlay hides while it plays. When it ends, or on ■, Esc, a click on the level or Play, the camera goes back to where it was.

<b>Buttons</b>
▶ Play all — from the first keyframe. ▶ Selected — from the selected one. Play Gaps — start each keyframe at its real song time (a later one cuts a long tween short, like the game would); off, they play back to back. Audio — play the song alongside, from where the preview starts (on by default); it puts the keyframes on song time, as Play Gaps does.

<b>Note</b>
The editor has no moving ball, so a player-relative camera follows the tile the song has reached (with Play Gaps or Audio) or the keyframe's own tile.");

            Add(d, "GraphBtn", "GRAPH button",
@"<b>What it does</b>
Opens the AE-style graph editor on the current view — no selection needed. With a keyframe selected it focuses on that tween instead.");

            Add(d, "SapphireGraph", "Graph editor",
@"<b>What it does</b>
An After-Effects-style value graph for camera properties: the property's value over song time, drawn through each tween's REAL runtime easing, keyframes as diamonds.

<b>How to use</b>
Open from the GRAPH button under the timeline's zoom controls (whole level view) or from a keyframe's inline row (focused on that keyframe). Tabs: Position (X and Y overlaid), X, Y, Rotation, Zoom; axes show values with units and beats. WHEEL over the plot zooms time; over the LEFT margin it zooms the value axis. Dragging empty plot pans in BOTH directions (vertical pan switches the value axis to manual scale). In the Position tab the X·Y button links the coordinate pair: linked (default) retimes both together on one event; unlinked, components split into their own events when retimed. Click a diamond to select (the view focuses on it), DRAG vertically to change the value, horizontally to retime — one undo per drag. Right-click a diamond for the ease picker.

<b>Window</b>
Drag the Graph View header to move the window; drag any edge or corner to resize.

<b>Keys</b>
ESC or × closes.");

            Add(d, "SapphireBezier", "Custom bezier",
@"<b>What it does</b>
A fully custom easing curve for a camera tween. The game can't play one natively, so Apply DECOMPOSES the tween into short Linear segments (default 10) sampling your curve — one undo reverts it.

<b>How to use</b>
Drag the two control points; baselines mark 0 and 1 (overshoot allowed). Needs an EARLIER keyframe of the same property to read the start value from — the duration-0 set partner of a pair works.");

            Add(d, "SapphirePitch", "Practice pitch",
@"<b>What it does</b>
Practice-only playback speed — song and hitsounds together. Never touches the saved level.

<b>How to use</b>
Set a % (or ±10 with ‹ ›). Takes effect when playback starts. Reset returns to normal.");

            // ── Chrome ────────────────────────────────────────────────────

            Add(d, "FileChip", "File menu",
@"<b>What it does</b>
Replaces the game's file bar: level name + unsaved dot; click for New / Open / Open Recent / Save / …

<b>Note</b>
All entries proxy the game's own buttons — shortcuts still work.");

            Add(d, "SettingsChip", "Editor preferences",
@"<b>What it does</b>
Opens ADOFAI's editor preferences panel.");

            Add(d, "GameSettingsChip", "Game settings",
@"<b>What it does</b>
Opens the game's own settings screen (the pause-menu settings) from the editor.");

            Add(d, "LeaveChip", "Leave editor",
@"<b>What it does</b>
Exits the editor (proxies the game's exit button).");

            Add(d, "HelpChip", "Help",
@"<b>What it does</b>
Opens this interactive help mode.");

            Add(d, "SapphireMasterSwitch", "Master switch",
@"<b>What it does</b>
Turns the whole Sapphire editor suite on/off. Off restores all vanilla UI; the switch itself stays so you can come back.");

            Add(d, "SapphireEditorChrome", "Editor chrome",
@"<b>What it does</b>
The file header strip and event palette — Sapphire replacements for the game's editor chrome. Click a specific control for details.");

            Add(d, "SapphireToolbar", "Toolbox",
@"<b>What it does</b>
The Sapphire tool strip and its submenus. Click a specific tool icon for details.

<b>Keys</b>
Digits 1–0 select tools when no tile is selected — off by default; turn on Keybinds › Toolbar shortcuts to use them.");

            // ── Unlisted (reachable by pointing, not from Contents) ─────

            Add(d, "ToolLabel", "Current tool",
@"<b>What it does</b>
Shows the active tool (pseudo key count, event tool name, …). The ? beside it opens help mode.");

            Add(d, "Help", "Help button",
@"<b>What it does</b>
Opens this interactive help mode.");

            return d;
        }
    }
}
