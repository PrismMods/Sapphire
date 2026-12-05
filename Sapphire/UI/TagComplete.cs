using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Sapphire.UI
{
    /* Word suggestions under a text field: type and the matches show, Tab takes the first, Tab
       again cycles. FieldNav asks TryTab before hopping, so Tab only moves to the next field when
       there is nothing to complete. One popup at a time, on the focused field's root canvas
       (outside every RectMask2D), so it dies with its panel.

       Clicking a row deselects the field first, which commits it and may rebuild the panel
       before the click lands, so the pick works from a snapshot (text, word bounds, commit) and
       the popup outlives the field while the pointer is on it. */
    internal sealed class TagComplete : MonoBehaviour
    {
        private const int MaxRows = 8;
        private const float RowH = 22f, Pad = 3f;

        private TMP_InputField _field;
        private Func<IEnumerable<string>> _source;
        private Action<string> _commit;
        private List<string> _pool;   // per focus: the source can scan every event in the level
        private bool _listEmpty;

        private static GameObject _popupGo;
        private static TMP_InputField _snapField;
        private static Action<string> _snapCommit;
        private static string _snapText;
        private static int _snapStart, _snapEnd;

        // Tab cycling: the text our last Tab produced, the prefix typed before it, and its index.
        private static TMP_InputField _cycField;
        private static string _cycText, _cycWord;
        private static int _cycIdx;

        // source yields raw tag values ("a b" = two tags); commit is the field's own end-edit write.
        // listEmpty false: no list until a word is typed, for a field whose list would cover
        // controls a click aims at (the decoration search sits over the icon view's ← → ↑).
        internal static void Bind(TMP_InputField field, Func<IEnumerable<string>> source, Action<string> commit,
            bool listEmpty = true)
        {
            if (field == null || source == null) return;
            var tc = field.gameObject.AddComponent<TagComplete>();
            tc._field = field; tc._source = source; tc._commit = commit; tc._listEmpty = listEmpty;
            field.onSelect.AddListener(_ => { tc._pool = null; tc.Refresh(); });
            field.onValueChanged.AddListener(_ => tc.Refresh());
        }

        // Every eventTag and decoration tag in the level.
        internal static IEnumerable<string> LevelTags()
        {
            scnEditor ed = null;
            try { ed = scnEditor.instance; } catch { }
            if (ed == null) yield break;
            List<ADOFAI.LevelEvent> evs = null, decos = null;
            try { evs = ed.events; decos = ed.decorations; } catch { }
            if (evs != null) foreach (var e in evs) { yield return Str(e, "eventTag"); yield return Str(e, "tag"); }
            if (decos != null) foreach (var d in decos) yield return DecoFolders.Strip(Str(d, "tag"));   // not the browser's folder tokens
        }

        internal static string Str(ADOFAI.LevelEvent e, string key)
        {
            try
            {
                var d = EditorEvents.EventData(e);
                if (d != null && d.TryGetValue(key, out var v) && v is string s) return s;
            }
            catch { }
            return "";
        }

        private List<string> Pool()
        {
            if (_pool == null)
            {
                try { _pool = TagQuery.Pool(_source()); }
                catch { _pool = new List<string>(); }
            }
            return _pool;
        }

        private void Refresh()
        {
            if (_field == null) return;
            string text = _field.text ?? "";
            int caret = Mathf.Clamp(_field.stringPosition, 0, text.Length);
            TagQuery.WordAt(text, caret, out int s, out int e);
            string word = text.Substring(s, caret - s);
            Close();
            // An empty field lists what's there; otherwise only a word being typed asks.
            if (word.Length == 0 && (text.Trim().Length > 0 || !_listEmpty)) return;
            var hits = TagQuery.Suggest(Pool(), word, MaxRows);
            if (hits.Count == 0) return;
            _snapField = _field; _snapCommit = _commit; _snapText = text; _snapStart = s; _snapEnd = e;
            Build(hits);
        }

        // From FieldNav on Tab, before it hops. True = Tab was a completion.
        internal static bool TryTab(TMP_InputField f)
        {
            var tc = f != null ? f.GetComponent<TagComplete>() : null;
            if (tc == null) return false;
            string text = f.text ?? "";
            int caret = Mathf.Clamp(f.stringPosition, 0, text.Length);
            TagQuery.WordAt(text, caret, out int s, out int e);
            bool again = f == _cycField && text == _cycText;
            string word = again ? _cycWord : text.Substring(s, caret - s);
            _cycField = null;
            if (word.Length == 0) return false;
            var hits = TagQuery.Suggest(tc.Pool(), word, 64);
            if (hits.Count == 0 || (again && hits.Count < 2)) return false;
            int idx = again ? (_cycIdx + 1) % hits.Count : 0;
            string nt = TagQuery.Replace(text, s, e, hits[idx], out int nc);
            f.text = nt;
            f.stringPosition = nc;
            _cycField = f; _cycText = f.text; _cycWord = word; _cycIdx = idx;
            tc.Refresh();
            return true;
        }

        // From FieldNav.LateTick, every frame.
        internal static void Tick()
        {
            if (_popupGo == null) return;
            if (Input.GetKeyDown(KeyCode.Escape)) { Close(); return; }
            bool over = Over(_popupGo);
            if (over && (Input.GetMouseButton(0) || Input.GetMouseButtonUp(0))) return;
            if (Input.GetMouseButtonDown(0) && !over) { Close(); return; }
            if (_snapField == null || !Selected(_snapField)) { if (!over) Close(); return; }
            Place();
        }

        private static bool Selected(TMP_InputField f)
        {
            try { var es = EventSystem.current; return es != null && es.currentSelectedGameObject == f.gameObject; }
            catch { return false; }
        }

        private static bool Over(GameObject go)
        {
            try
            {
                return go != null && RectTransformUtility.RectangleContainsScreenPoint(
                    (RectTransform)go.transform, Input.mousePosition, null);
            }
            catch { return false; }
        }

        private static void Close()
        {
            if (_popupGo != null) Destroy(_popupGo);
            _popupGo = null;
        }

        private static void Pick(string pick)
        {
            Close();
            string nt = TagQuery.Replace(_snapText, _snapStart, _snapEnd, pick, out int nc);
            var f = _snapField;
            if (f != null) { f.text = nt; f.stringPosition = nc; }
            // Programmatic text writes don't raise onEndEdit, so commit explicitly.
            _snapCommit?.Invoke(nt);
        }

        private void Build(List<string> hits)
        {
            var canvas = _field.GetComponentInParent<Canvas>();
            var root = canvas != null ? canvas.rootCanvas : null;
            if (root == null) return;
            float w = Mathf.Max(140f, ((RectTransform)_field.transform).rect.width);
            float h = hits.Count * RowH + Pad * 2f;

            _popupGo = new GameObject("SapphireTagComplete", typeof(RectTransform));
            _popupGo.transform.SetParent(root.transform, false);
            _popupGo.transform.SetAsLastSibling();
            var r = (RectTransform)_popupGo.transform;
            r.anchorMin = r.anchorMax = new Vector2(0f, 1f);
            r.pivot = new Vector2(0f, 1f);
            r.sizeDelta = new Vector2(w, h);
            var bg = _popupGo.AddComponent<RoundedRectGraphic>();
            bg.Radius = 6f;
            bg.color = new Color(0.05f, 0.05f, 0.07f, 0.98f);
            bg.BorderWidth = 1f;
            bg.BorderColor = new Color(1f, 1f, 1f, 0.16f);
            bg.raycastTarget = true;

            float y = -Pad;
            for (int i = 0; i < hits.Count; i++) { Row(hits[i], i == 0, w, y); y -= RowH; }
            Place();
        }

        private static void Row(string tag, bool first, float w, float y)
        {
            var go = new GameObject("R", typeof(RectTransform));
            go.transform.SetParent(_popupGo.transform, false);
            var r = (RectTransform)go.transform;
            r.anchorMin = r.anchorMax = new Vector2(0f, 1f);
            r.pivot = new Vector2(0f, 1f);
            r.anchoredPosition = new Vector2(Pad, y);
            r.sizeDelta = new Vector2(w - Pad * 2f, RowH);
            var bg = go.AddComponent<RoundedRectGraphic>();
            bg.Radius = 4f;
            bg.color = first ? new Color(Theme.Accent.r, Theme.Accent.g, Theme.Accent.b, 0.30f)
                             : new Color(1f, 1f, 1f, 0.03f);
            bg.raycastTarget = true;

            var tGo = new GameObject("T", typeof(RectTransform));
            tGo.transform.SetParent(go.transform, false);
            var tr = (RectTransform)tGo.transform;
            tr.anchorMin = Vector2.zero; tr.anchorMax = Vector2.one;
            tr.offsetMin = new Vector2(8f, 0f); tr.offsetMax = new Vector2(first ? -40f : -6f, 0f);
            var t = UIBuilder.Tmp(tGo, tag, 12f, TextAnchor.MiddleLeft, Theme.Text);
            t.richText = false;
            t.overflowMode = TextOverflowModes.Ellipsis;

            if (first)
            {
                var kGo = new GameObject("K", typeof(RectTransform));
                kGo.transform.SetParent(go.transform, false);
                var kr = (RectTransform)kGo.transform;
                kr.anchorMin = new Vector2(1f, 0f); kr.anchorMax = Vector2.one;
                kr.pivot = new Vector2(1f, 0.5f);
                kr.offsetMin = new Vector2(-36f, 0f); kr.offsetMax = new Vector2(-6f, 0f);
                UIBuilder.Tmp(kGo, "Tab", 10f, TextAnchor.MiddleRight, Theme.TextMuted);
            }
            string pick = tag;
            ClickHandler.Attach(go, () => Pick(pick));
        }

        /* World corners of a screen-space-overlay canvas are screen pixels, so the popup parks on
           the field's bottom-left corner by world position. Flips above when there's no room. */
        private static void Place()
        {
            if (_popupGo == null || _snapField == null) return;
            var c = new Vector3[4];
            ((RectTransform)_snapField.transform).GetWorldCorners(c);   // 0 BL, 1 TL
            var r = (RectTransform)_popupGo.transform;
            float sf = 1f;
            var canvas = _popupGo.GetComponentInParent<Canvas>();
            if (canvas != null) sf = canvas.rootCanvas.scaleFactor;
            bool up = c[0].y - r.sizeDelta.y * sf < 0f;
            r.pivot = new Vector2(0f, up ? 0f : 1f);
            _popupGo.transform.position = up ? c[1] + new Vector3(0f, 2f * sf, 0f)
                                             : c[0] - new Vector3(0f, 2f * sf, 0f);
        }
    }
}
