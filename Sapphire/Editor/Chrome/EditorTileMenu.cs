using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Sapphire.UI;

namespace Sapphire
{
    /* Right-click a tile → a Sapphire context menu. Right-click is only free for this
       because the FreeAngleRebindPatch moved free-angle placement onto right-Alt (see
       Patches.cs). On right-mouse-down over a tile we select that tile and open a
       menu whose rows PROXY the editor's own selection ops (copy/cut/paste/delete/flip/
       rotate), so undo and game logic come free. Gated on Settings.EditorTileActions. */
    internal static class EditorTileMenu
    {
        private static GameObject _canvasGo;
        private static RectTransform _canvasRect;
        private static GameObject _menuGo;
        // The open menu came from Open() (another surface), so the tile menu's own rules leave it be.
        private static bool _foreign;
        private static int _escFrame = -10, _openFrame = -1;
        // Esc that closed a menu must not also close the window under it.
        internal static bool OwnsEsc => _menuGo != null || _escFrame == Time.frameCount;

        internal static void Tick()
        {
            EditorPicks.Tick();
            BeatDrops.Tick();
            SelectionOps.Tick();
            var s = MainClass.Settings;
            scnEditor ed = null;
            bool want = false;
            try
            {
                ed = scnEditor.instance;
                want = ed != null && !ed.playMode && s != null && MainClass.EditorSuiteOn && s.EditorTileActions;
            }
            catch { }
            // Close an open menu on Escape.
            if (_menuGo != null && Input.GetKeyDown(KeyCode.Escape)) { _escFrame = Time.frameCount; CloseMenu(); return; }
            if (!want)
            {
                if (_menuGo != null && !_foreign) CloseMenu();
                return;
            }

            /* Right-click is claimed by both placement tools — the event palette stamps its
               event, the inspector pastes its captured set. Only the first ever yielded, so
               quick event placement with the inspector opened a menu over every paste. */
            if (EditorToolbar.EventTool >= 0 || EditorToolbar.InspectorActive)
            {
                if (_menuGo != null && !_foreign) CloseMenu();
                return;
            }

            if (Input.GetMouseButtonDown(1))
            {
                // The timeline owns right-clicks over itself (keyframe creation / ease picker)
                // even when a tile sits behind the strip. Tested here rather than above the
                // guard: it costs a mousePosition read plus up to three
                // RectangleContainsScreenPoint matrix transforms, and only a right-click
                // can act on the answer.
                if (EditorEvents.TimelineHovered) return;
                // A Sapphire window over the tiles owns its right-clicks (the decoration browser's
                // menu); the nearest-tile pick below would find a tile behind it.
                if (UI.PanelKit.AnyPanelHovered()) return;

                CloseMenu(); // a fresh right-click reopens at the new spot
                /* Gate on a real tile under the cursor. Can't use IsPointerOverGameObject to
                   reject clicks on empty space: the editor's canvas covers the whole play
                   area, so it is true everywhere. */
                scrFloor floor = FloorUnderCursor(ed);
                if (floor == null) return;
                /* Right-clicking INSIDE a multi-selection must not collapse it to one tile —
                   that is the selection the menu is about to act on. Only a click outside the
                   selection re-selects. */
                // A picked tile opens the picks' menu; the picks stay as they are.
                if (EditorPicks.Has(floor.seqID)) { OpenMenu(Input.mousePosition, false, true); return; }
                bool multi = InSelection(ed, floor) && SelectedCount(ed) >= 2;
                if (!multi) { try { ed.SelectFloor(floor, false); } catch { } }
                OpenMenu(Input.mousePosition, multi);
            }
        }

        internal static void Dispose()
        {
            EditorPicks.Dispose();
            BeatDrops.Dispose();
            SelectionOps.Dispose();
            CloseMenu();
            if (_canvasGo != null) UnityEngine.Object.Destroy(_canvasGo);
            _canvasGo = null; _canvasRect = null;
        }

        private static List<int> Selected(scnEditor ed)
        {
            var l = new List<int>();
            try { foreach (var f in ed.selectedFloors) if (f != null) l.Add(f.seqID); } catch { }
            return l;
        }

        private static int SelectedCount(scnEditor ed)
        {
            try { return ed.selectedFloors != null ? ed.selectedFloors.Count : 0; }
            catch { return 0; }
        }

        private static bool InSelection(scnEditor ed, scrFloor f)
        {
            try
            {
                var sel = ed.selectedFloors;
                if (sel == null || f == null) return false;
                for (int i = 0; i < sel.Count; i++) if (sel[i] == f) return true;
                return false;
            }
            catch { return false; }
        }

        /* Nearest tile to the cursor within ~a tile radius. RDUtils.GetFloorAtPosition
           (Physics2D.OverlapPoint on the "Floor" layer) never hits editor tiles here — it
           returned null on every right-click — so match the toolbar's world-distance pick. */
        private static scrFloor FloorUnderCursor(scnEditor ed)
        {
            Camera cam = null;
            try { cam = ed.camera; } catch { }
            if (cam == null) cam = Camera.main;
            if (cam == null) return null;
            Vector2 w = cam.ScreenToWorldPoint(Input.mousePosition);
            scrFloor best = null;
            float bestSqr = 0.7f * 0.7f; // squared: this walks every tile in the level
            try
            {
                var floors = ed.floors;
                if (floors != null)
                    for (int i = 0; i < floors.Count; i++)
                    {
                        var f = floors[i];
                        if (f == null) continue;
                        float d = ((Vector2)f.transform.position - w).sqrMagnitude;
                        if (d < bestSqr) { bestSqr = d; best = f; }
                    }
            }
            catch { }
            return best;
        }

        // ── menu ────────────────────────────────────────────────────────────

        /* The same menu for any surface: rows of label + action, an optional gray key column
           (the File menu's look), opened at the cursor. */
        internal static void Open(Vector3 screenPos, List<KeyValuePair<string, Action>> entries, IList<string> keys = null)
        {
            CloseMenu();
            _foreign = true;
            Present(screenPos, entries, keys);
        }

        private static void Present(Vector3 screenPos, List<KeyValuePair<string, Action>> entries, IList<string> keys)
        {
            if (_canvasGo == null) BuildCanvas();
            else if (!_canvasGo.activeSelf) _canvasGo.SetActive(true);

            _menuGo = new GameObject("TileMenu", typeof(RectTransform));
            _openFrame = Time.frameCount;
            _menuGo.transform.SetParent(_canvasGo.transform, false);
            var blocker = (RectTransform)_menuGo.transform;
            blocker.anchorMin = Vector2.zero; blocker.anchorMax = Vector2.one;
            blocker.offsetMin = Vector2.zero; blocker.offsetMax = Vector2.zero;
            var blockImg = _menuGo.AddComponent<Image>();
            blockImg.color = new Color(0f, 0f, 0f, 0.01f);
            blockImg.raycastTarget = true;
            UI.ClickHandler.Attach(_menuGo, CloseMenu);

            var panelGo = new GameObject("Panel", typeof(RectTransform));
            panelGo.transform.SetParent(_menuGo.transform, false);
            UI.UiAnim.Appear(_menuGo, UI.UiAnim.Kind.Pop, panelGo);   // the catcher fades; the menu grows out of the click
            UI.UiAnim.From(panelGo, screenPos);
            var panel = (RectTransform)panelGo.transform;
            /* Anchored at the canvas CENTRE, not a corner: ScreenPointToLocalPointInRectangle
               returns a point relative to the rect's PIVOT, and the canvas pivot is (0.5, 0.5).
               A corner anchor put every menu half a screen down and left. */
            panel.anchorMin = panel.anchorMax = new Vector2(0.5f, 0.5f);
            panel.pivot = new Vector2(0f, 1f); // grows down-right from the cursor
            var bg = panelGo.AddComponent<RoundedRectGraphic>();
            bg.Radius = UI.Theme.Corner;
            bg.color = UI.Theme.Panel;
            bg.BorderWidth = 1f;
            bg.BorderColor = UI.Theme.PanelBorder;
            bg.raycastTarget = true;

            const float rowH = 30f, padY = 6f;
            float y = -padY, width = 190f;
            for (int i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                string key = keys != null && i < keys.Count ? keys[i] : null;
                var t = MakeRow(panelGo.transform, e.Key, key, e.Value, y, rowH, out float keyW);
                // As wide as the longest label, so its right inset matches the left (row 6 + label 12 a side).
                width = Mathf.Max(width, Mathf.Ceil(t.GetPreferredValues(e.Key).x + keyW) + 36f);
                y -= rowH;
            }
            panel.sizeDelta = new Vector2(width, -y + padY);

            /* Position the panel at the cursor, clamped so it stays on screen. In canvas units from
               the scaler's own formula, not ScreenPointToLocalPointInRectangle: a canvas built
               this frame still has its unscaled rect, which put the first menu ever opened off
               the cursor (every later one was right). */
            var scr = new Vector2(Screen.width, Screen.height);
            float sf = UI.Theme.Overlays.PixelsPerUnit(scr);
            if (sf > 0f)
            {
                var half = scr * 0.5f / sf;
                var local = ((Vector2)screenPos - scr * 0.5f) / sf;
                float h = -y + padY;
                local.x = Mathf.Clamp(local.x, -half.x, half.x - width);
                local.y = Mathf.Clamp(local.y, -half.y + h, half.y);
                panel.anchoredPosition = local;
            }
            // The clamp above trusts the canvas scale of this frame, which a just-built or
            // re-enabled canvas hasn't settled yet; a long menu then ran off the bottom.
            panelGo.AddComponent<StayOnScreen>();
        }

        private static void OpenMenu(Vector3 screenPos, bool multi = false, bool picks = false)
        {
            // Two menus: the single-tile one proxies the editor's own verbs; the multi-selection
            // one's span verbs live in SelectionOps.
            var entries = picks
                ? new List<KeyValuePair<string, Action>>
                {
                    Row(Loc.T("Create multitrack from picked tiles"), ed => { EditorMultitrack.CreateFrom(ed, EditorPicks.All); EditorPicks.Clear(); }),
                    Row(Loc.T("Clear picks"), _ => EditorPicks.Clear()),
                    Row(Loc.T("Beat drops…"), BeatDrops.Open),
                }
                : multi
                ? new List<KeyValuePair<string, Action>>
                {
                    Parts(Loc.T("Copy"),   SelectionOps.Copy),
                    Parts(Loc.T("Cut"),    SelectionOps.Cut),
                    Parts(Loc.T("Paste"),  SelectionOps.Paste),
                    Parts(Loc.T("Delete"), SelectionOps.Delete),
                    Row(Loc.T("Add twirls"),    SelectionOps.AddTwirls),
                    Row(Loc.T("Pseudos…"),      _ => EditorToolbar.OpenPseudoForSelection()),
                    Row(Loc.T("Repeat…"),       _ => EditorToolbar.OpenRepeatDialog()),
                    Row(Loc.T("Duplicate"),     SelectionOps.Duplicate),
                    Row(Loc.T("Move"),          SelectionOps.ArmMove),
                }
                : new List<KeyValuePair<string, Action>>
                {
                    Row(Loc.T("Copy"),      ed => ed.MultiCopyFloors(false)),
                    Row(Loc.T("Cut"),       ed => ed.MultiCutFloors()),
                    // The type filter the multi-selection overlay already owns, reachable for
                    // one tile: pick which events ride along, then Copy/Cut there.
                    Row(Loc.T("Copy (select events)"), _ => EditorCopyPanel.OpenForSelection(false)),
                    Row(Loc.T("Cut (select events)"),  _ => EditorCopyPanel.OpenForSelection(true)),
                    Row(Loc.T("Paste"),     ed => { if (!EditorToolbar.PasteEventClip(ed, true)) ed.PasteFloors(false); }),
                    Row(Loc.T("Delete"),    ed => ed.DeleteSingleSelection(false)),
                };
            // Safe-deleted spans come back after the right-clicked tile.
            if (!picks && !multi && SelectionOps.HasStash)
                entries.Add(new KeyValuePair<string, Action>(Loc.T("Restore deleted tiles…"),
                    () => Open(Input.mousePosition, SelectionOps.RestoreRows())));
            // Multitrack is out of Experimental; the track kit and Patterns rows are still behind it.
            bool exp = EditorPatterns.TabAvailable(), mt = EditorMultitrack.Available(scnEditor.instance);
            if (!picks)
            {
                if (exp) entries.Add(Row(Loc.T("Hide / show tile"), EditorTrackKit.ToggleHideSelection));
                if (!multi)
                {
                    if (exp) entries.Add(Row(Loc.T("Place track segment"), EditorTrackKit.ArmPlace));
                    if (mt)
                    {
                        entries.Add(Row(Loc.T("Create multitrack here"), EditorMultitrack.CreateHere));
                        if (EditorMultitrack.HostHasOne(scnEditor.instance))
                            entries.Add(Row(Loc.T("Edit multitrack"), EditorMultitrack.EditHere));
                    }
                }
                else
                {
                    if (mt) entries.Add(Row(Loc.T("Create multitrack from selection"), ed => EditorMultitrack.CreateFrom(ed, EditorPicks.Targets(ed))));
                    if (exp)
                    {
                        entries.Add(Row(Loc.T("Retime…"), _ => EditorPatterns.OpenTab(3)));
                        entries.Add(Row(Loc.T("Patterns…"), _ => EditorPatterns.OpenTab(0)));
                    }
                }
            }
            if (multi)
            {
                entries.Add(Row(Loc.T("Select midspins"), EditorPicks.PickMidspins));
                entries.Add(Row(Loc.T("Beat drops…"), BeatDrops.Open));
            }
            // A right-clicked midspin, or the midspins among the selection / picks.
            var ed0 = scnEditor.instance;
            var mids = EditorTrackKit.Midspins(picks ? EditorPicks.All : Selected(ed0));
            if (mids.Count > 0)
            {
                bool hidden = EditorTrackKit.IsMidspinHidden(ed0, mids[0]);
                string label = mids.Count == 1 ? (hidden ? "Show midspin" : "Hide midspin") : (hidden ? "Show midspins" : "Hide midspins");
                entries.Add(Row(Loc.T(label), ed => EditorTrackKit.ToggleHideMidspins(ed, mids)));
            }

            _foreign = false;
            Present(screenPos, entries, null);
        }

        // Nudges the menu back inside the screen once the canvas has its real scale.
        private class StayOnScreen : MonoBehaviour
        {
            private readonly Vector3[] _c = new Vector3[4];   // overlay canvas: world == screen pixels
            private void LateUpdate()
            {
                var rt = (RectTransform)transform;
                // not until the canvas spans the screen: an unsettled one would read as off-screen
                var root = _canvasRect;
                if (root == null || Mathf.Abs(root.rect.width * root.localScale.x - Screen.width) > 2f) return;
                rt.GetWorldCorners(_c);                         // 0 BL, 1 TL, 2 TR, 3 BR
                float dx = 0f, dy = 0f;
                if (_c[0].y < 0f) dy = -_c[0].y;
                if (_c[1].y + dy > Screen.height) dy = Screen.height - _c[1].y;   // taller than the screen: top wins
                if (_c[2].x > Screen.width) dx = Screen.width - _c[2].x;
                if (_c[0].x + dx < 0f) dx = -_c[0].x;
                if (dx == 0f && dy == 0f) return;
                float sx = rt.lossyScale.x, sy = rt.lossyScale.y;
                if (sx <= 0f || sy <= 0f) return;
                rt.anchoredPosition += new Vector2(dx / sx, dy / sy);
            }
        }

        // A verb that asks what it takes: a second menu of tiles and events / tiles only / events only.
        private static KeyValuePair<string, Action> Parts(string label, Action<scnEditor, SelectionOps.Part> act)
        {
            return new KeyValuePair<string, Action>(label + " ▸", () => Open(Input.mousePosition, new List<KeyValuePair<string, Action>>
            {
                Row(Loc.T("Tiles and events"), ed => act(ed, SelectionOps.Part.Both)),
                Row(Loc.T("Tiles only"),       ed => act(ed, SelectionOps.Part.Tiles)),
                Row(Loc.T("Events only"),      ed => act(ed, SelectionOps.Part.Events)),
            }));
        }

        // (label, action) — the action runs against the current scnEditor.
        private static KeyValuePair<string, Action> Row(string label, Action<scnEditor> act)
        {
            return new KeyValuePair<string, Action>(label, () =>
            {
                try { var ed = scnEditor.instance; if (ed != null) act(ed); }
                catch (Exception ex) { SapphireLog.Log("TileMenu: " + label + " failed: " + ex.Message); }
            });
        }

        private static TextMeshProUGUI MakeRow(Transform panel, string label, string key, Action onClick, float y, float rowH, out float keyW)
        {
            var rowGo = new GameObject("Row", typeof(RectTransform));
            rowGo.transform.SetParent(panel, false);
            var row = (RectTransform)rowGo.transform;
            row.anchorMin = new Vector2(0f, 1f);
            row.anchorMax = new Vector2(1f, 1f);
            row.pivot = new Vector2(0.5f, 1f);
            row.offsetMin = new Vector2(6f, 0f);
            row.offsetMax = new Vector2(-6f, 0f);
            row.anchoredPosition = new Vector2(0f, y);
            row.sizeDelta = new Vector2(row.sizeDelta.x, rowH);
            var rowBg = rowGo.AddComponent<RoundedRectGraphic>();
            rowBg.Radius = UI.Theme.Corner;
            rowBg.color = new Color(1f, 1f, 1f, 0f);
            rowBg.raycastTarget = true;
            rowGo.AddComponent<RowHover>().Bg = rowBg;

            var txtGo = new GameObject("Label", typeof(RectTransform));
            txtGo.transform.SetParent(rowGo.transform, false);
            var tr = (RectTransform)txtGo.transform;
            tr.anchorMin = Vector2.zero; tr.anchorMax = Vector2.one;
            tr.offsetMin = new Vector2(12f, 0f); tr.offsetMax = new Vector2(-12f, 0f);
            var tmp = UIBuilder.Tmp(txtGo, label, 14f, TextAnchor.MiddleLeft, Theme.Text);

            keyW = 0f;
            if (!string.IsNullOrEmpty(key))
            {
                var kGo = new GameObject("Key", typeof(RectTransform));
                kGo.transform.SetParent(rowGo.transform, false);
                var kr = (RectTransform)kGo.transform;
                kr.anchorMin = Vector2.zero; kr.anchorMax = Vector2.one;
                kr.offsetMin = new Vector2(12f, 0f); kr.offsetMax = new Vector2(-12f, 0f);
                var k = UIBuilder.Tmp(kGo, key, 14f, TextAnchor.MiddleRight, Theme.TextMuted);
                keyW = 24f + k.GetPreferredValues(key).x;
            }

            UI.ClickHandler.Attach(rowGo, () => { CloseMenu(); onClick(); });
            return tmp;
        }

        /* A right-click on another row of a window while its menu is open: the old menu goes (its
           blocker would take the click) so the window can select the row and open the next one.
           Not a menu opened this frame, which another window's right-click may have just made. */
        internal static void CloseStale()
        {
            if (_menuGo != null && _openFrame != Time.frameCount) CloseMenu();
        }

        private static void CloseMenu()
        {
            // The canvas stays up: hiding it cut the fade short. Empty, it draws nothing.
            UI.UiAnim.Close(_menuGo, true, false);
            _menuGo = null;
        }

        private static void BuildCanvas()
        {
            _canvasGo = new GameObject("SapphireTileMenu", typeof(RectTransform));
            UnityEngine.Object.DontDestroyOnLoad(_canvasGo);
            var canvas = _canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 954; // right-click context menu above windows/toolbar
            global::Sapphire.UI.Theme.Overlays.Attach(_canvasGo);
            _canvasGo.AddComponent<GraphicRaycaster>();
            _canvasRect = (RectTransform)_canvasGo.transform;
        }

        private class RowHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
        {
            public RoundedRectGraphic Bg;
            public void OnPointerEnter(PointerEventData e) { if (Bg != null) Bg.color = UI.Theme.ButtonBg; }
            public void OnPointerExit(PointerEventData e) { if (Bg != null) Bg.color = new Color(1f, 1f, 1f, 0f); }
        }
    }
}
