using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Sapphire.UI;

namespace Sapphire
{
    /* Artist autocomplete for the Level tab's `artist` field — the game's own dropdown
       (InspectorPanel.UpdateArtistPopup) rebuilt over Sapphire's row: type, see the matching
       verified artists with their approval badge, click one to fill the field.

       The list is EditorWebServices.artists, a STATIC the game only fetches when ITS inspector
       opens Level Settings. Sapphire never opens that panel, so the array stayed null and
       scnEditor.ApprovalLevelForArtist threw on it — which is why the approval chip looked
       unported. EnsureLoaded kicks the same fetch (the game caches it to verified_artists.json,
       so a later offline session still resolves). */
    internal static class EditorArtistPicker
    {
        private const int MaxRows = 8;

        private static GameObject _canvasGo, _popupGo;
        private static TMP_InputField _field;
        private static Action<string> _commit;
        private static string _shown;      // search string the popup was built for
        private static bool _loadKicked, _loading;
        private static float _loadStart;
        private static TextMeshProUGUI _loadTmp;   // non-null while the popup shows the spinner

        /* Kick the artist fetch once per session. onReady fires on the Unity thread when the
           array lands, so the caller can redraw a row that depends on it. */
        internal static void EnsureLoaded(Action onReady)
        {
            if (_loadKicked) return;
            try
            {
                if (EditorWebServices.artists != null) { _loadKicked = true; return; }
                var ed = scnEditor.instance;
                if (ed == null || ed.webServices == null) return;   // retry next build
                _loadKicked = true;
                _loading = true;
                _loadStart = Time.realtimeSinceStartup;
                ed.webServices.LoadAllArtists(() =>
                {
                    _loading = false;
                    try { onReady?.Invoke(); } catch { }
                });
            }
            catch (Exception ex)
            {
                _loading = false;
                SapphireLog.Log("Artists: load failed: " + ex.Message);
            }
        }

        // Called per row build; the previous field is dead by then, so rebind unconditionally.
        internal static void Bind(TMP_InputField field, Action<string> commit)
        {
            if (field == null) return;
            Close();
            _field = field;
            _commit = commit;
            field.onValueChanged.AddListener(Refresh);
        }

        internal static void Tick()
        {
            /* The fetch can end without our callback running (the game swaps in its cached
               backup array on some failure paths), and a hung request must not spin the
               spinner forever. */
            if (_loading && (EditorWebServices.artists != null
                             || Time.realtimeSinceStartup - _loadStart > 20f))
                _loading = false;

            if (_popupGo == null) return;
            if (_field == null || !_field.isActiveAndEnabled) { Close(); return; }
            // A click anywhere but the popup or the field itself dismisses it.
            if (Input.GetMouseButtonDown(0)
                && !Over(_popupGo) && !Over(_field.gameObject)) { Close(); return; }

            if (_loadTmp != null)
            {
                if (_loading)
                {
                    int dots = (int)(Time.realtimeSinceStartup * 2.5f) % 4;
                    _loadTmp.text = Loc.T("Fetching artist list") + new string('.', dots);
                }
                else
                {
                    // List arrived (or gave up) while the spinner was up — redraw as results.
                    string search = _shown; _shown = null;
                    Close();
                    if (_field != null) Refresh(_field.text ?? search);
                    return;
                }
            }
            Place();
        }

        internal static void Dispose()
        {
            Close();
            if (_canvasGo != null) UnityEngine.Object.Destroy(_canvasGo);
            _canvasGo = null; _field = null; _commit = null; _loadKicked = false;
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

        internal static void Close()
        {
            UI.UiAnim.Close(_popupGo, true);
            _popupGo = null; _shown = null; _loadTmp = null;
        }

        // ── list ────────────────────────────────────────────────────────────

        private static readonly List<ArtistData> _hits = new List<ArtistData>();

        private static void Refresh(string raw)
        {
            string search = (raw ?? "").Trim().ToLower();
            if (search == _shown) return;
            Close();
            if (search.Length == 0) return;
            var all = EditorWebServices.artists;
            if (all == null)
            {
                EnsureLoaded(null);
                if (_loading) { _shown = search; BuildLoading(); Place(); }
                return;
            }

            _hits.Clear();
            for (int i = 0; i < all.Length && _hits.Count < MaxRows; i++)
            {
                var a = all[i];
                // Same filter as the game's: unreviewed (Pending) artists are never offered.
                if (a == null || a.approvalLevel == ApprovalLevel.Pending || a.name == null) continue;
                if (a.name.ToLower().Contains(search)) _hits.Add(a);
            }
            if (_hits.Count == 0) return;
            _shown = search;
            Build();
            Place();
        }

        private static void EnsureCanvas()
        {
            if (_canvasGo != null) return;
            _canvasGo = new GameObject("SapphireArtistPicker", typeof(RectTransform));
            UnityEngine.Object.DontDestroyOnLoad(_canvasGo);
            var canvas = _canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 948;   // above every panel, below the help overlay (949)
            global::Sapphire.UI.Theme.Overlays.Attach(_canvasGo);
            _canvasGo.AddComponent<GraphicRaycaster>();
        }

        private static void Build()
        {
            EnsureCanvas();
            var rows = new List<EditorPanels.Artist>();
            foreach (var a in _hits)
            {
                string pick = a.name;
                rows.Add(new EditorPanels.Artist
                {
                    Name = a.name,
                    Badge = BadgeText(a.approvalLevel),
                    Tint = BadgeTint(a.approvalLevel),
                    Pick = () =>
                    {
                        var f = _field;
                        var commit = _commit;
                        Close();
                        // Programmatic text writes don't raise onEndEdit, so commit explicitly.
                        if (f != null) { f.text = pick; f.DeactivateInputField(); }
                        commit?.Invoke(pick);
                    },
                });
            }
            _popupGo = Theme.Panels.ArtistPopup(_canvasGo.transform, FieldWidth(), rows, out _);
            UI.UiAnim.Appear(_popupGo, UI.UiAnim.Kind.Drop);
        }

        // One-row popup while the fetch is in flight; Tick animates the dots and swaps it for
        // the results (or drops it) once the array lands.
        private static void BuildLoading()
        {
            EnsureCanvas();
            _popupGo = Theme.Panels.ArtistPopup(_canvasGo.transform, FieldWidth(), null, out _loadTmp);
            UI.UiAnim.Appear(_popupGo, UI.UiAnim.Kind.Drop);
        }

        // ── placement + badge styling ───────────────────────────────────────

        /* World corners of a screen-space-overlay canvas ARE screen pixels, so the popup can be
           parked on the field's bottom-left corner by world position without knowing which
           canvas the row lives on. Flips above the field when there's no room below. */
        private static void Place()
        {
            if (_popupGo == null || _field == null) return;
            var fr = (RectTransform)_field.transform;
            var c = new Vector3[4];
            fr.GetWorldCorners(c);   // 0 BL, 1 TL, 2 TR, 3 BR
            var r = (RectTransform)_popupGo.transform;
            float sf = 1f;
            var canvas = _canvasGo != null ? _canvasGo.GetComponent<Canvas>() : null;
            if (canvas != null) sf = canvas.scaleFactor;
            bool up = c[0].y - r.sizeDelta.y * sf < 0f;
            r.pivot = new Vector2(0f, up ? 0f : 1f);
            _popupGo.transform.position = up ? c[1] + new Vector3(0f, 2f * sf, 0f)
                                             : c[0] - new Vector3(0f, 2f * sf, 0f);
        }

        private static float FieldWidth()
        {
            try
            {
                var fr = (RectTransform)_field.transform;
                return Mathf.Max(160f, fr.rect.width);
            }
            catch { return 220f; }
        }

        private static string BadgeText(ApprovalLevel lvl)
        {
            try
            {
                bool ex;
                var s = GameCompat.StrCheck("enum.ApprovalLevel." + lvl, out ex, null);
                if (ex && !string.IsNullOrEmpty(s)) return s;
            }
            catch { }
            return lvl.ToString();
        }

        // The game's own badge colors (RDConstants), so Sapphire's list reads identically to the
        // vanilla dropdown. MostlyAllowed has no color of its own there — it inherits the
        // prefab's, which we don't have, so it borrows the partially-declined amber.
        private static Color BadgeTint(ApprovalLevel lvl)
        {
            try
            {
                var gc = ADOBase.gc;
                if (gc != null)
                    switch (lvl)
                    {
                        case ApprovalLevel.Allowed:           return gc.allowedColor;
                        case ApprovalLevel.PartiallyDeclined:
                        case ApprovalLevel.MostlyAllowed:     return gc.particallyDeclinedColor;
                        case ApprovalLevel.Declined:          return gc.declinedColor;
                        case ApprovalLevel.ListingRejected:   return gc.listingRejectedColor;
                    }
            }
            catch { }
            return new Color(1f, 1f, 1f, 0.18f);
        }

    }
}
