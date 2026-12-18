using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Sapphire.UI;

namespace Sapphire
{
    /* Shape Library panel. Left rail = collapsible CATEGORIES (Built-in + user categories) each
       holding shapes; right pane previews the selected shape's key-count variants (editable
       angles + repeat n) with Insert/Rotate, or the New-shape form. Custom shapes/categories live
       in ShapeStore (persisted to Settings). Dockable focusable PanelKit; scroll/shell scaffolding
       lifted from EditorLevelMenu. */
    internal static class EditorShapeLibrary
    {
        private static readonly PanelKit K = new PanelKit("SapphireShapeLib", 903, PanelW, focusable: true);
        private const float PanelW = 620f, HeaderH = 28f;
        private const float Pad = PanelKit.Pad;

        // Rail column = a fraction of the panel width (clamped), so both columns flex on resize/dock;
        // stacked, the list spans the panel above the detail.
        private static float RailWidth()
        {
            float pw = K.Built ? ((RectTransform)K.PanelGo.transform).rect.width : PanelW;
            if (_stacked) return Mathf.Max(160f, pw - Pad * 2f);
            return Mathf.Clamp(pw * 0.34f, 120f, 280f);
        }

        private const float StackBelowW = 480f;
        private static bool _stacked;    // docked or narrow: list on top, scrolling with the detail
        private static float _railH;     // the list's height, for what sits under it when stacked
        private static int _lastDock;
        private static Vector2 _lastSize;

        private static Vector2 _size = new Vector2(PanelW, 520f);
        private static RectTransform _viewport, _content, _railHost, _railList;
        private static float _railScroll;   // two columns: the list scrolls on its own, clipped to the panel
        // per (shapeId ":" keyCount) session overrides; absent = the variant's stored values.
        private static readonly Dictionary<string, double[]> _relOverride = new Dictionary<string, double[]>();
        private static readonly Dictionary<string, int> _nOverride = new Dictionary<string, int>();
        private static readonly Dictionary<string, bool> _rotate = new Dictionary<string, bool>();
        private static readonly HashSet<string> _collapsed = new HashSet<string>();
        // Built-in categories start folded so the rail opens short; one the user unfolds stays
        // open for the session.
        private static readonly HashSet<string> _openedBuiltIn = new HashSet<string>();

        private static bool IsCollapsed(string c) =>
            ShapeStore.IsBuiltInCat(c) ? !_openedBuiltIn.Contains(c) : _collapsed.Contains(c);

        private static void SetCollapsed(string c, bool fold)
        {
            if (ShapeStore.IsBuiltInCat(c)) { if (fold) _openedBuiltIn.Remove(c); else _openedBuiltIn.Add(c); }
            else if (fold) _collapsed.Add(c);
            else _collapsed.Remove(c);
        }
        private static string _selId;
        private static bool _formOpen;
        private static TMP_InputField _fName, _fCat, _fExpr;
        private static TextMeshProUGUI _formHint;
        private static TextMeshProUGUI _insertHint;   // transient "select a tile first" beside Insert
        private static float _scroll;
        private static bool _open, _selfChecked;

        internal static bool IsOpen => _open;
        internal static PanelKit Kit => K;
        internal static void SetOpen(bool v) { if (v) Open(); else Close(); }
        internal static void Toggle() { _open = !_open; EditorToolbar.SyncShapeLibHighlight(); }
        internal static void Open()   { if (!_open) { _open = true; EditorToolbar.SyncShapeLibHighlight(); } }
        internal static void Close()  { if (_open) { _open = false; HideConfirm(); EditorToolbar.SyncShapeLibHighlight(); } }

        internal static void Tick()
        {
            var s = MainClass.Settings;
            scnEditor ed = null;
            try { ed = scnEditor.instance; } catch { }
            bool inEditor = ed != null && !ed.playMode && s != null && MainClass.EditorSuiteOn;
            if (!_open || !inEditor) { K.Show(false); return; }
            if (!K.Built) { BuildShell(); BuildBody(); }
            if (!_selfChecked) { _selfChecked = true; ShapePathGraphic.SelfCheck(); PseudoBuild.SelfCheck(); }
            // Popup-only dismissal — a docked panel must survive the editor's deselect ESC.
            if (K.DockSide == 0 && Input.GetKeyDown(KeyCode.Escape) && !IsTyping(ed)) { Close(); return; }
            K.Show(true);
            TickResize();
            TickScroll();
        }

        private static bool IsTyping(scnEditor ed) { try { return ed.userIsEditingAnInputField; } catch { return false; } }

        internal static void Dispose()
        {
            HideConfirm();
            K.Dispose();
            _viewport = null; _content = null; _railHost = null; _railList = null; _railScroll = 0f;
            _fName = _fCat = _fExpr = null; _formHint = null; _insertHint = null;
            _relOverride.Clear(); _nOverride.Clear(); _rotate.Clear();
            _open = false; _selfChecked = false; _scroll = 0f; _formOpen = false;
            _stacked = false; _railH = 0f;
        }

        // ── shell ────────────────────────────────────────────────────────────

        private static void BuildShell()
        {
            K.Rebuild(Loc.T("Shape library"), Close, new Vector2(700f, -72f));
            var panel = (RectTransform)K.PanelGo.transform;
            panel.sizeDelta = _size;
            K.OnDragEnd = () => K.SnapDockOnDragEnd();

            var railGo = new GameObject("Rail", typeof(RectTransform));
            railGo.transform.SetParent(K.PanelGo.transform, false);
            _railHost = (RectTransform)railGo.transform;
            _railHost.anchorMin = new Vector2(0f, 0f); _railHost.anchorMax = new Vector2(0f, 1f);
            _railHost.pivot = new Vector2(0f, 1f);
            railGo.AddComponent<RectMask2D>();
            var listGo = new GameObject("List", typeof(RectTransform));
            listGo.transform.SetParent(railGo.transform, false);
            _railList = (RectTransform)listGo.transform;
            _railList.anchorMin = new Vector2(0f, 1f); _railList.anchorMax = new Vector2(1f, 1f);
            _railList.pivot = new Vector2(0.5f, 1f);

            var vpGo = new GameObject("View", typeof(RectTransform));
            vpGo.transform.SetParent(K.PanelGo.transform, false);
            _viewport = (RectTransform)vpGo.transform;
            _viewport.anchorMin = new Vector2(0f, 0f); _viewport.anchorMax = new Vector2(1f, 1f);
            vpGo.AddComponent<RectMask2D>();
            var vpImg = vpGo.AddComponent<Image>();
            vpImg.color = new Color(0f, 0f, 0f, 0.01f); vpImg.raycastTarget = true;

            var cGo = new GameObject("Content", typeof(RectTransform));
            cGo.transform.SetParent(vpGo.transform, false);
            _content = (RectTransform)cGo.transform;
            _content.anchorMin = new Vector2(0f, 1f); _content.anchorMax = new Vector2(1f, 1f);
            _content.pivot = new Vector2(0.5f, 1f);
            _content.anchoredPosition = new Vector2(0f, _scroll);

            Relayout();
            _lastSize = panel.rect.size; _lastDock = K.DockSide;
            ResizeHandle.AttachAll(panel, true, 380f, 320f);   // 8 edges/corners + BR grip
        }

        // Two columns, or (docked in a side panel / narrower than StackBelowW) the list stacked on
        // top inside the scrolling content — re-run on every resize/dock.
        private static void Relayout()
        {
            if (_railHost == null || _viewport == null) return;
            _stacked = K.DockSide != 0 || ((RectTransform)K.PanelGo.transform).rect.width < StackBelowW;
            float rw = RailWidth();
            if (_stacked)
            {
                _railHost.SetParent(_content, false);
                _railHost.anchorMin = _railHost.anchorMax = _railHost.pivot = new Vector2(0f, 1f);
                _railHost.anchoredPosition = new Vector2(0f, -2f);
                _railHost.sizeDelta = new Vector2(rw, _railH);
                _viewport.offsetMin = new Vector2(Pad, Pad);
            }
            else
            {
                _railHost.SetParent(K.PanelGo.transform, false);
                _railHost.anchorMin = new Vector2(0f, 0f); _railHost.anchorMax = new Vector2(0f, 1f);
                _railHost.pivot = new Vector2(0f, 1f);
                _railHost.offsetMin = new Vector2(Pad, Pad);
                _railHost.offsetMax = new Vector2(Pad + rw, -HeaderH - 2f);
                _viewport.offsetMin = new Vector2(Pad + rw + Pad, Pad);
            }
            _viewport.offsetMax = new Vector2(-Pad, -HeaderH - 2f);
        }

        // Detect a panel size change (resize handle drag or docking) and re-lay both columns.
        private static void TickResize()
        {
            if (!K.Built) return;
            var r = (RectTransform)K.PanelGo.transform;
            if ((r.rect.size - _lastSize).sqrMagnitude > 1f || K.DockSide != _lastDock)
            {
                _lastSize = r.rect.size; _lastDock = K.DockSide;
                Relayout();
                BuildRail();
                BuildPreview();
            }
        }

        private static void BuildBody() { BuildRail(); BuildPreview(); }

        // Re-read the store into an already-open panel (a shape added from elsewhere — the angle
        // pad's "Store" button — otherwise wouldn't appear until the panel was rebuilt).
        internal static void Refresh(string selectId = null)
        {
            if (!K.Built) return;
            if (selectId != null) { _selId = selectId; _formOpen = false; _scroll = 0f; }
            BuildRail(); BuildPreview();
        }

        private static void ClearChildren(RectTransform t)
        {
            for (int i = t.childCount - 1; i >= 0; i--) UnityEngine.Object.Destroy(t.GetChild(i).gameObject);
        }

        /* Build every new label's mesh now. Korean glyphs come from a fallback font, which TMP
           draws in sub-mesh objects it creates when the mesh is first generated — later in the
           frame than RectMask2D's clipping pass — so a rebuilt list flashed its clipped rows for
           one frame. Generated here, the sub-meshes exist before that pass clips them. */
        private static void SettleText(RectTransform root)
        {
            if (root == null) return;
            foreach (var t in root.GetComponentsInChildren<TMP_Text>(true)) t.ForceMeshUpdate();
        }

        // ── left rail: categories (collapsible) + shapes ──────────────────────

        private static ShapeEntry SelShape()
        {
            var e = ShapeStore.FindById(_selId);
            if (e == null)
            {
                foreach (var c in ShapeStore.Categories)
                {
                    var list = ShapeStore.InCategory(c);
                    if (list.Count > 0) { e = list[0]; _selId = e.Id; break; }
                }
            }
            return e;
        }

        private static void BuildRail()
        {
            if (_railHost == null) return;
            ClearChildren(_railList);
            float rw = RailWidth();
            var groups = new List<EditorPanels.ShapeGroup>();
            foreach (var cat in ShapeStore.Categories)
            {
                string c = cat;
                bool collapsed = IsCollapsed(c);
                var shapes = new List<EditorPanels.ShapeItem>();
                groups.Add(new EditorPanels.ShapeGroup
                {
                    Name = ShapeStore.IsBuiltInCat(c) ? Loc.T(c) : c,
                    BuiltIn = ShapeStore.IsBuiltInCat(c),
                    Collapsed = collapsed,
                    Toggle = () => { SetCollapsed(c, !collapsed); BuildRail(); },
                    Rename = txt => { ShapeStore.RenameCategory(c, txt); BuildRail(); },
                    Delete = () => ShowConfirm(Loc.T("Delete category") + " \"" + c + "\"?\n" + Loc.T("(its shapes are removed too)"),
                        () => { ShapeStore.DeleteCategory(c); _selId = null; BuildRail(); BuildPreview(); }),
                    Shapes = shapes,
                });
                if (collapsed) continue;
                foreach (var sh in ShapeStore.InCategory(c))
                {
                    ShapeEntry s = sh;
                    shapes.Add(new EditorPanels.ShapeItem
                    {
                        Name = s.BuiltIn ? Loc.T(s.Name) : s.Name,
                        Selected = s.Id == _selId,
                        Pick = () => { _selId = s.Id; _formOpen = false; _scroll = 0f; BuildRail(); BuildPreview(); },
                        Delete = s.BuiltIn ? null : (Action)(() => ShowConfirm(Loc.T("Delete shape") + " \"" + s.Name + "\"?",
                            () => { ShapeStore.DeleteShape(s); _selId = null; BuildRail(); BuildPreview(); })),
                    });
                }
            }
            float h = Theme.Panels.ShapeRail(_railList, rw, groups,
                () => { ShapeStore.AddCategory(NextCatName()); BuildRail(); },
                () => { _formOpen = true; BuildPreview(); });

            bool moved = Mathf.Abs(h - _railH) > 0.5f;
            _railH = h;
            _railList.sizeDelta = new Vector2(0f, _railH);
            if (_stacked)
            {
                _railHost.sizeDelta = new Vector2(rw, _railH);
                if (moved) BuildPreview();   // the detail sits under the list
            }
            ScrollRail(0f);
            SettleText(_railList);
        }

        // Stacked, the list rides the detail's scroll; in two columns it scrolls by itself.
        private static void ScrollRail(float delta)
        {
            if (_railList == null) return;
            float max = _stacked ? 0f : Mathf.Max(0f, _railH - _railHost.rect.height);
            _railScroll = Mathf.Clamp(_railScroll + delta, 0f, max);
            _railList.anchoredPosition = new Vector2(0f, _railScroll);
        }

        private static string NextCatName()
        {
            for (int i = 1; i < 999; i++)
            {
                string n = "Category " + i;
                if (!ShapeStore.Categories.Contains(n)) return n;
            }
            return "Category";
        }

        // ── right pane: shape variants OR the new-shape form ──────────────────

        private static void BuildPreview()
        {
            if (_content == null) return;
            for (int i = _content.childCount - 1; i >= 0; i--)
            {
                var ch = _content.GetChild(i);
                if (ch != _railHost) UnityEngine.Object.Destroy(ch.gameObject);   // stacked, the list lives here
            }
            float w = Mathf.Max(160f, _viewport != null ? _viewport.rect.width : _size.x - Pad * 3f - RailWidth());
            float top = _stacked ? -(_railH + 14f) : -2f;

            if (_formOpen) { BuildForm(w, top); return; }

            var sh = SelShape();
            if (sh == null) { _content.sizeDelta = new Vector2(0f, _stacked ? _railH + 8f : 0f); ClampScroll(); return; }
            float y = top;
            foreach (var v in sh.Variants) y = AddShapeBlock(y, w, sh, v);
            _content.sizeDelta = new Vector2(0f, -y + 6f);
            ClampScroll();
            SettleText(_content);
        }


        private static string Key(ShapeEntry sh, ShapeVariant v) => sh.Id + ":" + v.K;

        private static double[] CurRel(ShapeEntry sh, ShapeVariant v)
        {
            if (_relOverride.TryGetValue(Key(sh, v), out var o) && o != null && o.Length == v.Angles.Length) return o;
            return v.Angles;
        }

        private static int ReadN(ShapeEntry sh, ShapeVariant v)
        {
            int n = _nOverride.TryGetValue(Key(sh, v), out int o) ? o : v.N;
            return Mathf.Clamp(n, 1, 999);
        }

        private static float AddShapeBlock(float y, float w, ShapeEntry sh, ShapeVariant v)
        {
            double[] rel = CurRel(sh, v);
            int n = ReadN(sh, v);
            bool[] mask = v.Twirls;
            var angles = new List<string>();
            for (int i = 0; i < rel.Length; i++) angles.Add(Trim(rel[i]) + (i < mask.Length && mask[i] ? "t" : ""));
            bool anyTwirl = false; foreach (var t in mask) anyTwirl |= t;
            bool rotate = _rotate.TryGetValue(Key(sh, v), out var rv) && rv;
            y = Theme.Panels.ShapeBlock(_content, w, y, new EditorPanels.ShapeCard
            {
                Title = (sh.BuiltIn ? Loc.T(sh.Name) : sh.Name) + " · " + v.K + "-key",
                Sum = "(sum " + Trim(sh.Base) + ")",
                Angles = angles,
                SetAngle = (i, s) => EditAngle(sh, v, i, s),
                N = n,
                SetN = s => EditN(sh, v, s),
                Twirls = anyTwirl,
                Insert = () => InsertShape(sh, v, ReadN(sh, v)),
                Rotate = () => { _rotate[Key(sh, v)] = !rotate; BuildPreview(); },
            }, out var frame, out _insertHint);
            var pgo = new GameObject("Path", typeof(RectTransform));
            pgo.transform.SetParent(frame, false);
            var pr = (RectTransform)pgo.transform;
            pr.anchorMin = Vector2.zero; pr.anchorMax = Vector2.one; pr.offsetMin = pr.offsetMax = Vector2.zero;
            pgo.AddComponent<ShapePathGraphic>().SetPath(BuildSteps(sh, v, rel, n, rotate));
            return y;
        }

        private static void EditAngle(ShapeEntry sh, ShapeVariant v, int idx, string raw)
        {
            string s = (raw ?? "").Trim();
            if (s.EndsWith("t") || s.EndsWith("T")) s = s.Substring(0, s.Length - 1);
            if (!ExprEval.TryEval(s, out double val)) { BuildPreview(); return; }
            var rel = (double[])CurRel(sh, v).Clone();
            if (idx < 0 || idx >= rel.Length) return;
            rel[idx] = val;
            int a = idx == rel.Length - 1 ? 0 : rel.Length - 1;   // absorber keeps the sum = base
            double sum = 0.0; for (int t = 0; t < rel.Length; t++) if (t != a) sum += rel[t];
            rel[a] = sh.Base - sum;
            _relOverride[Key(sh, v)] = rel;
            BuildPreview();
        }

        private static void EditN(ShapeEntry sh, ShapeVariant v, string raw)
        {
            if (ExprEval.TryParseInt(raw, out int val)) _nOverride[Key(sh, v)] = Mathf.Clamp(val, 1, 999);
            BuildPreview();
        }

        // ── new-shape form ────────────────────────────────────────────────────

        private static void BuildForm(float w, float y)
        {
            var d = new EditorPanels.ShapeDraft();
            float h = Theme.Panels.ShapeForm(_content, w, y, d, FillFromSelection, CreateFromForm,
                () => { _formOpen = false; BuildPreview(); });
            _fName = d.Name; _fCat = d.Category; _fExpr = d.Angles; _formHint = d.Hint;
            _content.sizeDelta = new Vector2(0f, h);
            ClampScroll();
        }

        private static void FillFromSelection()
        {
            var v = ShapeStore.CaptureSelection();
            if (v == null) { if (_formHint != null) { _formHint.text = Loc.T("select a run of tiles first"); _formHint.color = Theme.DangerText; } return; }
            if (_fExpr != null) _fExpr.text = FormatUnit(v);
            if (_formHint != null) { _formHint.color = Theme.TextMuted; _formHint.text = v.Angles.Length + Loc.T(" tiles captured"); }
        }

        private static void CreateFromForm()
        {
            var v = ShapeStore.ParseUnit(_fExpr != null ? _fExpr.text : null);
            if (v == null) { if (_formHint != null) { _formHint.text = Loc.T("check the angles"); _formHint.color = Theme.DangerText; } return; }
            double baseAngle = ShapeStore.SumOf(v);
            var e = ShapeStore.AddShape(_fName != null ? _fName.text : null, _fCat != null ? _fCat.text : null, baseAngle, v);
            if (e != null) { _selId = e.Id; _formOpen = false; SetCollapsed(e.Category, false); BuildRail(); BuildPreview(); }
        }

        private static string FormatUnit(ShapeVariant v)
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < v.Angles.Length; i++)
            {
                if (i > 0) sb.Append(' ');
                sb.Append(Trim(v.Angles[i]));
                if (i < v.Twirls.Length && v.Twirls[i]) sb.Append('t');
            }
            return sb.ToString();
        }

        // ── build / preview geometry (fixed turn sign; mask flips after twirled tiles) ────

        private const int TurnSign = 1;

        private static void InsertShape(ShapeEntry sh, ShapeVariant v, int n)
        {
            var ed = scnEditor.instance; if (ed == null || sh == null || v == null) return;
            if (!PseudoBuild.HasAnchor(ed))
            {
                if (_insertHint != null)
                { _insertHint.text = Loc.T("select a tile first"); _insertHint.color = Theme.DangerText; }
                return;
            }
            if (_insertHint != null) _insertHint.text = "";
            double[] rel = CurRel(sh, v);
            bool[] mask = v.Twirls;
            bool rotate = _rotate.TryGetValue(Key(sh, v), out var rv) && rv;
            var unit = new PseudoStep[rel.Length];
            for (int i = 0; i < rel.Length; i++)
                unit[i] = new PseudoStep(rel[i], StepKind.Tap, i < mask.Length && mask[i]);
            PseudoBuild.Build(ed, unit, new PseudoContext { Fixed = true, TurnSign = rotate ? -1 : 1, RepeatN = Mathf.Max(1, n) });
        }

        private static double Norm360(double a) { a %= 360.0; if (a < 0) a += 360.0; return a; }

        // Charter + swirl steps for the PREVIEW: same fixed-geometry walk; swirl rides the tile ONE
        // BEFORE the twirled tile; colour BLUE when that tile's resulting angle ≥ 180 (ADOFAI rule).
        private static PseudoStep[] BuildSteps(ShapeEntry sh, ShapeVariant v, double[] rel, int n, bool rotate)
        {
            bool[] mask = v.Twirls;
            if (n < 1) n = 1;
            int total = rel.Length * n;
            var steps = new PseudoStep[total];
            int localSign = rotate ? -TurnSign : TurnSign;
            for (int idx = 0; idx < total; idx++)
            {
                int i = idx % rel.Length;
                steps[idx] = new PseudoStep(Norm360(180.0 - localSign * (180.0 - rel[i])));
                if (i < mask.Length && mask[i])
                {
                    localSign = -localSign;
                    if (idx - 1 >= 0)
                    {
                        // ADOFAI: twirl is BLUE when its tile's resulting angle ≥ 180, else RED —
                        // the tile's own charter, independent of rotate (rotate mirrors, not recolours).
                        steps[idx - 1].Swirl = true;
                        steps[idx - 1].SwirlBlue = Norm360(rel[i]) >= 180.0;
                    }
                }
            }
            return steps;
        }

        // ── delete confirmation popup (modal over the panel) ──────────────────

        private static GameObject _confirmGo;

        private static void HideConfirm()
        {
            if (_confirmGo != null) { UnityEngine.Object.Destroy(_confirmGo); _confirmGo = null; }
        }

        private static void ShowConfirm(string message, Action onYes)
        {
            HideConfirm();
            _confirmGo = Theme.Panels.Confirm(K.PanelGo.transform, message, Loc.T("Delete"),
                () => { HideConfirm(); onYes(); }, HideConfirm);
        }

        private static string Trim(double v) =>
            v.ToString(Math.Abs(v - Math.Round(v)) < 1e-9 ? "0" : "0.##", System.Globalization.CultureInfo.InvariantCulture);

        // ── scroll ─────────────────────────────────────────────────────────────

        private static void TickScroll()
        {
            if (_viewport == null || _content == null) return;
            float wheel = MainClass.WheelY;
            if (Mathf.Abs(wheel) < 0.01f) return;
            if (!_stacked && _railHost != null && RectTransformUtility.RectangleContainsScreenPoint(_railHost, Input.mousePosition, null))
            { ScrollRail(-wheel * 60f); return; }
            if (!RectTransformUtility.RectangleContainsScreenPoint(_viewport, Input.mousePosition, null)) return;
            _scroll = Mathf.Clamp(_scroll - wheel * 60f, 0f, Mathf.Max(0f, _content.sizeDelta.y - _viewport.rect.height));
            _content.anchoredPosition = new Vector2(0f, _scroll);
        }

        private static void ClampScroll()
        {
            if (_viewport == null || _content == null) return;
            _scroll = Mathf.Clamp(_scroll, 0f, Mathf.Max(0f, _content.sizeDelta.y - _viewport.rect.height));
            _content.anchoredPosition = new Vector2(0f, _scroll);
        }
    }
}
