using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using DG.Tweening;
using HarmonyLib;
using UnityEngine;

namespace Sapphire
{
    internal static class Patches
    {
        /* Tile selection out of undo history. The game saves an undo state on every tile
           select/deselect (SelectFloor, MultiSelectFloors, DeselectFloors), so Ctrl+Z steps back
           through clicks and each click clears redo. In 3.4.0 exactly those three call
           SaveState(clearRedo: true, dataHasChanged: false): edits pass dataHasChanged true;
           decoration selection, ShowPanel and Undo itself pass clearRedo false. Undo still
           restores the selection an edit was made with — it lives in that edit's own state. */
        // The decoration browser selects many decorations a call each, and every SelectDecoration
        // rebuilt the game's own decoration list (hidden under the suite): it refreshes once after.
        [HarmonyPatch(typeof(ADOFAI.LevelEditor.Controls.PropertyControl_List), nameof(ADOFAI.LevelEditor.Controls.PropertyControl_List.RefreshItemsList))]
        private static class DecoListBatchPatch
        {
            private static bool Prefix() => !EditorDecoMenu.Batching;
        }

        [HarmonyPatch(typeof(scnEditor), nameof(scnEditor.SaveState))]
        private static class SelectionUndoPatch
        {
            private static bool Prefix(bool clearRedo, bool dataHasChanged)
            {
                if (dataHasChanged) return true;
                if (EditorEventPanel.ShowingPanel) return false;
                if (!clearRedo) return true;
                var s = MainClass.Settings;
                return s == null || !s.UndoSkipSelection || !MainClass.EditorSuiteOn;
            }
        }

        /* Play() switches the autoplay control tip ("Space [⎵] Pause ❚❚") back on, and when it
           runs after this frame's TickControlsTip the tip draws for one frame. Hide it again
           inside the same call. */
        // The event panel's copied events, while they are the latest copy: Ctrl+V replaces the
        // selected tiles' events, Ctrl+Shift+V (the game's own event paste) adds on top.
        [HarmonyPatch(typeof(ADOFAI.Editor.Actions.PasteFloorEditorAction), "Execute")]
        private static class EventClipPastePatch
        {
            private static bool Prefix(scnEditor editor)
            {
                if (SelectionOps.Explicit) return true;   // the tile menu's own paste: the game's action as is
                try { return !SelectionOps.PasteEventsCopy(editor) && !EditorToolbar.PasteEventClip(editor, true); } catch { return true; }
            }
        }

        [HarmonyPatch(typeof(ADOFAI.Editor.Actions.PasteEventsEditorAction), "Execute")]
        private static class EventClipAddPatch
        {
            private static bool Prefix(scnEditor editor)
            {
                if (SelectionOps.Explicit) return true;
                try { return !EditorToolbar.PasteEventClip(editor, false); } catch { return true; }
            }
        }

        /* Up/Down select rows in the event panel. The game binds them (and Shift+) to cycling the
           tabs / selected event of its own panel, which Sapphire keeps hidden — stand those down
           while the panel owns the keys. */
        [HarmonyPatch(typeof(ADOFAI.Editor.Actions.CyclePreviousEventTabEditorAction), "Execute")]
        private static class ArrowPrevTabPatch
        {
            private static bool Prefix() { try { return !EditorEventPanel.OwnsArrows(); } catch { return true; } }
        }

        [HarmonyPatch(typeof(ADOFAI.Editor.Actions.CycleNextEventTabEditorAction), "Execute")]
        private static class ArrowNextTabPatch
        {
            private static bool Prefix() { try { return !EditorEventPanel.OwnsArrows(); } catch { return true; } }
        }

        [HarmonyPatch(typeof(ADOFAI.Editor.Actions.CyclePreviousSelectedEventEditorAction), "Execute")]
        private static class ArrowPrevEventPatch
        {
            private static bool Prefix() { try { return !EditorEventPanel.OwnsArrows(); } catch { return true; } }
        }

        [HarmonyPatch(typeof(ADOFAI.Editor.Actions.CycleNextSelectedEventEditorAction), "Execute")]
        private static class ArrowNextEventPatch
        {
            private static bool Prefix() { try { return !EditorEventPanel.OwnsArrows(); } catch { return true; } }
        }

        [HarmonyPatch(typeof(scrObjectDecoration), "SetFloorIcon")]
        private static class HoldStandInIconPatch
        {
            private static void Postfix(scrObjectDecoration __instance, CustomFloorIcon icon)
            {
                try { MultitrackInsertWriter.FixHoldIcon(__instance, icon); } catch { }
            }
        }

        [HarmonyPatch(typeof(scrObjectDecoration), "SetDepth")]
        private static class HoldStandInLayerPatch
        {
            private static void Postfix(scrObjectDecoration __instance)
            {
                try { MultitrackInsertWriter.FixStandInLayer(__instance); } catch { }
            }
        }

        // Esc that closes the quick editor, the event panel's detail view or a confirm box keeps
        // the tile selected.
        [HarmonyPatch(typeof(ADOFAI.Editor.Actions.DeselectAllEditorAction), "Execute")]
        private static class QuickEditEscPatch
        {
            private static bool Prefix()
            {
                try { return !(EditorQuickEdit.SwallowsEsc || EditorEventPanel.SwallowsEsc || UI.ConfirmBox.OwnsKeys || EditorChrome.OwnsEsc || EventSelect.OwnsEsc); }
                catch { return true; }
            }
        }

        // New Level: straight to its song settings. SaveLevelAs runs inside only once a file is picked.
        [HarmonyPatch(typeof(scnEditor), nameof(scnEditor.NewLevel))]
        private static class NewLevelSongPatch
        {
            internal static bool Running, Picked;
            private static void Prefix() { Running = true; Picked = false; }
            private static void Finalizer()
            {
                Running = false;
                if (!Picked || !EditorLevelMenu.TabAvailable()) return;
                try { EditorLevelMenu.ShowSong(); } catch (Exception e) { SapphireLog.Log("New level: " + e.Message); }
            }
        }

        [HarmonyPatch(typeof(scnEditor), nameof(scnEditor.SaveLevelAs))]
        private static class NewLevelPickedPatch
        {
            private static void Prefix() { if (NewLevelSongPatch.Running) NewLevelSongPatch.Picked = true; }
        }

        // Esc that closes Sapphire's file menu must not also toggle the game's file-actions panel.
        [HarmonyPatch(typeof(ADOFAI.Editor.Actions.ToggleFileActionsPanelEditorAction), "Execute")]
        private static class FileMenuEscPatch
        {
            private static bool Prefix()
            {
                try { return !EditorChrome.OwnsEsc; }
                catch { return true; }
            }
        }

        [HarmonyPatch(typeof(scrController), "UpdateVolumeFromPersistence")]
        private static class HitsoundMutePatch
        {
            private static void Postfix() { try { if (Tweaks.HitsoundsMuted) Tweaks.ApplyHitsoundMute(); } catch { } }
        }

        // Multitracks synced with the main track (hits, events on their tiles) before the level starts;
        // tracks hidden in the editor come back (their own events hide them in play).
        [HarmonyPatch(typeof(scnEditor), "Play")]
        private static class MultitrackPlayShowPatch
        {
            private static void Prefix(scnEditor __instance)
            {
                try { EditorMultitrack.Resync(__instance); } catch (Exception ex) { SapphireLog.Log("Multitrack: sync on play failed: " + ex); }
                try { EditorMultitrack.ShowAllForPlay(); } catch { }
            }
        }

        // A scene click (not the decorations list) on a multitrack object opens the track editor.
        [HarmonyPatch(typeof(scnEditor), "SmartObjectSelect")]
        private static class MultitrackScenePickPatch
        {
            private static void Postfix() { EditorMultitrack.ScenePicked(); }
        }

        [HarmonyPatch(typeof(scnEditor), "Play")]
        private static class ControlsTipPlayPatch
        {
            private static void Postfix() { try { Tweaks.TickControlsTip(); } catch { } }
        }

        // A camera-path preview hands the editor camera back before play sets the camera up.
        [HarmonyPatch(typeof(scnEditor), "Play")]
        private static class CameraPreviewPlayPatch
        {
            private static void Prefix() { try { EditorCameraPreview.Stop(); } catch { } }
        }

        /* The editor's info splash (scnEditor.notificationText — "Level saved", tool feedback,
           etc.) SLIDES in from off-screen (DOAnchorPosX) near the top, where Sapphire's file
           menu bar now covers it. While the suite is active, re-home it to screen centre and
           replace the slide with a simple alpha fade in/out (no position tween). notificationText
           is public; notificationSeq (the game's tween) is private → reflected + killed so the
           two don't fight. Falls through to the vanilla animation on any failure or when off. */
        [HarmonyPatch(typeof(scnEditor), "ShowNotification")]
        private static class NotificationCenterFadePatch
        {
            private static System.Reflection.FieldInfo _seqFi;
            // The game's own layout, so the vanilla slide gets the rect it was written for back.
            private static bool _saved;
            private static Vector2 _aMin, _aMax, _pivot, _pos;
            private static TMPro.TextAlignmentOptions _align;

            public static bool Prefix(scnEditor __instance, string text,
                System.Nullable<Color> textColor, float delayDuration)
            {
                try
                {
                    var go = __instance.notificationText;
                    if (go == null) return true;
                    var rt = go.GetComponent<RectTransform>();
                    var tmp = go.GetComponent<TMPro.TMP_Text>();
                    if (rt == null || tmp == null) return true;
                    // Raw master switch, not EditorSuiteOn: Sapphire's play mode turns that off, and
                    // the vanilla slide on our centred rect parks the text on screen at x = -135.
                    if (MainClass.Settings == null || !MainClass.MasterSwitchOn)
                    {
                        if (_saved)
                        {
                            rt.anchorMin = _aMin; rt.anchorMax = _aMax; rt.pivot = _pivot;
                            rt.anchoredPosition = _pos; tmp.alignment = _align;
                            var c = go.GetComponent<CanvasGroup>();
                            if (c != null) c.alpha = 1f;
                            _saved = false;
                        }
                        return true;
                    }
                    if (!_saved)
                    {
                        _aMin = rt.anchorMin; _aMax = rt.anchorMax; _pivot = rt.pivot;
                        _pos = rt.anchoredPosition; _align = tmp.alignment;
                        _saved = true;
                    }

                    tmp.text = text;
                    tmp.color = textColor ?? Color.white;
                    tmp.alignment = TMPro.TextAlignmentOptions.Center; // else left-aligned in its rect → looks off-centre
                    rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.8f);
                    rt.pivot = new Vector2(0.5f, 0.5f);
                    rt.anchoredPosition = new Vector2(0f, 0f); // a bit above centre

                    var cg = go.GetComponent<CanvasGroup>() ?? go.AddComponent<CanvasGroup>();
                    cg.alpha = 0f;

                    if (_seqFi == null)
                        _seqFi = typeof(scnEditor).GetField("notificationSeq",
                            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                    var old = _seqFi != null ? _seqFi.GetValue(__instance) as Tween : null;
                    if (old != null && old.active) old.Kill();

                    var seq = DOTween.Sequence();
                    seq.SetUpdate(true); // unscaled — survives editor pause
                    seq.Append(DOTween.To(() => cg.alpha, a => cg.alpha = a, 1f, 0.18f));
                    seq.AppendInterval(Mathf.Max(0.4f, delayDuration));
                    seq.Append(DOTween.To(() => cg.alpha, a => cg.alpha = a, 0f, 0.35f));
                    if (_seqFi != null) _seqFi.SetValue(__instance, seq);
                    return false; // skip the vanilla slide
                }
                catch { return true; }
            }
        }

        /* The game's OTHER notification channel. scnEditor.ShowNotification is the editor's own
           splash (patched above); the `Notification` singleton is a separate bar that slides a
           big pill across the top for audio-device / calibration / cloud / entitlement toasts —
           straight over Sapphire's toolbar and file bar, in the game's own styling. While the
           suite is on, park that bar and re-emit its text through the editor splash so both
           channels look the same. Untouched outside the editor. */
        [HarmonyPatch]
        private static class NotificationBarRoutePatch
        {
            // The singleton has no single entry point that sets the text — each Show* assigns it
            // AFTER calling SetupNotification — so postfix them all.
            private static readonly string[] Shows =
            {
                "ShowCalibration", "ShowAudioBufferChange", "ShowNoSpace", "ShowIncompatibleCloud",
                "ShowGameServicesTimeOut", "ShowGameServicesComplete", "ShowEntitlementMessage",
            };

            public static IEnumerable<System.Reflection.MethodBase> TargetMethods()
            {
                foreach (var n in Shows)
                {
                    var m = AccessTools.Method(typeof(Notification), n);
                    if (m != null) yield return m;
                }
            }

            public static void Postfix(Notification __instance)
            {
                try
                {
                    var ed = scnEditor.instance;
                    if (ed == null || ed.playMode || !MainClass.EditorSuiteOn) return;
                    string msg = __instance.text != null ? __instance.text.text : null;
                    if (string.IsNullOrEmpty(msg)) return;

                    /* Park, don't disable: the singleton is reused for the rest of the session,
                       so a SetActive(false) here would swallow every later toast outside the
                       editor too. x = -width is the bar's own resting position off-screen. */
                    var bar = __instance.bar;
                    if (bar != null)
                    {
                        bar.DOKill();
                        bar.anchoredPosition = new Vector2(-bar.sizeDelta.x, bar.anchoredPosition.y);
                    }
                    ed.ShowNotification(msg, null, 3f);
                }
                catch { }
            }
        }

        /* The editor hardcodes Space as the autoplay-pause key inside scnEditor.Update's
           `RDC.auto && GetKeyDown(Space) && playMode` block. Swap the pushed constant 32
           for a call into Tweaks.AutoPauseKeyCode so the key is rebindable / disableable.
           Fails safe: if the pattern isn't found after a game update, nothing is replaced
           and vanilla Space still pauses. */
        [HarmonyPatch(typeof(scnEditor), "Update")]
        private static class EditorAutoPauseKeyPatch
        {
            private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                var codes = new List<CodeInstruction>(instructions);
                try
                {
                    var getKeyDown = AccessTools.Method(typeof(Input), "GetKeyDown", new[] { typeof(KeyCode) });
                    var repl = AccessTools.Method(typeof(Tweaks), nameof(Tweaks.AutoPauseKeyCode));
                    for (int i = 0; i < codes.Count - 1; i++)
                    {
                        bool loads32 = (codes[i].opcode == OpCodes.Ldc_I4_S || codes[i].opcode == OpCodes.Ldc_I4)
                            && codes[i].operand != null && Convert.ToInt32(codes[i].operand) == 32;
                        if (loads32 && codes[i + 1].Calls(getKeyDown))
                        {
                            codes[i].opcode = OpCodes.Call;   // preserves any labels on the instruction
                            codes[i].operand = repl;
                            break;
                        }
                    }
                }
                catch { }
                return codes;
            }
        }

        /* scnEditor.SwitchToEditMode (the editor's start, and every play-test stop) calls
           Resources.UnloadUnusedAssets(), which walks every loaded object: ~200 ms with a big level,
           a freeze on each stop. Its call becomes EditorIdle.DeferUnload, and EditorIdle runs the
           unload at the next idle second instead. Fails safe: no match, vanilla unload. */
        [HarmonyPatch(typeof(scnEditor), "SwitchToEditMode")]
        private static class EditorUnloadDeferPatch
        {
            private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                var codes = new List<CodeInstruction>(instructions);
                try
                {
                    var unload = AccessTools.Method(typeof(Resources), nameof(Resources.UnloadUnusedAssets));
                    var defer = AccessTools.Method(typeof(EditorIdle), nameof(EditorIdle.DeferUnload));
                    foreach (var c in codes)
                        if (c.Calls(unload)) c.operand = defer;
                }
                catch { }
                return codes;
            }
        }

        /* scnEditor.HandleMouseActions sets `freeAngleMode = Input.GetMouseButton(1) &&
           singleSelection && !oldLevel`, then (while true) drags the selected tile to a
           free angle and places it on release. We re-gate that one GetMouseButton(1) to
           EditorToolbar.FreeAngleActive() so free-angle is driven by right-Alt (or the
           toolbar tool) instead of the right mouse button — which frees plain right-click
           for the Sapphire tile menu. The predicate falls back to the real right button
           when the feature is off, so toggling it restores vanilla behavior. Fails safe:
           if the `ldc.i4.1 → GetMouseButton` feeding `freeAngleMode` isn't found, nothing
           changes and right-drag free-angle stays vanilla.
           Runs FIRST: PrismGate's transpiler (installed by whichever Prism mod claims the input gate)
           turns every Input.GetMouseButton into InputGate.MouseButton, and once it ran ahead of this
           one (any time Sapphire patched after it, e.g. after a Ctrl+F10 reload) the match failed and
           free angle silently died. */
        [HarmonyPatch(typeof(scnEditor), "HandleMouseActions")]
        private static class FreeAngleRebindPatch
        {
            [HarmonyPriority(Priority.First)]
            private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                var codes = new List<CodeInstruction>(instructions);
                try
                {
                    var getMouseButton = AccessTools.Method(typeof(Input), "GetMouseButton", new[] { typeof(int) });
                    var repl = AccessTools.Method(typeof(EditorToolbar), nameof(EditorToolbar.FreeAngleActive));
                    for (int i = 0; i < codes.Count - 1; i++)
                    {
                        if (codes[i].opcode != OpCodes.Ldc_I4_1 || !codes[i + 1].Calls(getMouseButton)) continue;
                        // Only the GetMouseButton(1) that feeds `freeAngleMode`.
                        bool feedsFreeAngle = false;
                        for (int j = i + 2; j < codes.Count && j < i + 6; j++)
                            if (codes[j].opcode == OpCodes.Stfld && codes[j].operand is System.Reflection.FieldInfo fi
                                && fi.Name == "freeAngleMode") { feedsFreeAngle = true; break; }
                        if (!feedsFreeAngle) continue;
                        codes[i].opcode = OpCodes.Nop; codes[i].operand = null; // drop the button-index arg
                        codes[i + 1].opcode = OpCodes.Call; codes[i + 1].operand = repl;
                        return codes;
                    }
                    SapphireLog.Log("[patch] FreeAngleRebind: GetMouseButton(1) feeding freeAngleMode not found; free angle stays on right-drag");
                }
                catch (Exception e) { SapphireLog.Log("[patch] FreeAngleRebind failed: " + e.Message); }
                return codes;
            }
        }

        /* The editor zooms the camera on ANY wheel input (scnEditor.Update → ZoomCamera)
           without an over-UI check, so panning the Sapphire event timeline would zoom the
           scene underneath. Swallow the zoom while the strip is hovered. */
        // Vanilla binds number keys to "add the nth event of the current category"
        // (AddNumberedEventEditorAction → AddEventAtSelected). With the Sapphire dock on,
        // digits SELECT the event as a tool instead — swallow the vanilla add.
        [HarmonyPatch(typeof(ADOFAI.Editor.Actions.AddNumberedEventEditorAction), "Execute")]
        private static class NumberedEventAddGuardPatch
        {
            private static bool Prefix()
            {
                try
                {
                    var s = MainClass.Settings;
                    return !(s != null && MainClass.EditorSuiteOn && s.EditorEventDock);
                }
                catch { return true; }
            }
        }

        // Quick-chart owns [ and ] to halve/double the selected tile's SetSpeed — but only when
        // that tile HAS a SetSpeed — and the event selector owns them to walk its groups. Suppress
        // the game's event-page nav (ShowPrevious/NextEventPage, the bare [ / ] binds) for those
        // frames so the two don't both fire.
        [HarmonyPatch(typeof(ADOFAI.Editor.Actions.ShowPreviousEventPageEditorAction), "Execute")]
        private static class BracketPrevGuardPatch
        {
            private static bool Prefix()
            {
                try { return !(EditorQuickChart.BracketSpeedActive() || EditorEventSelector.OwnsBrackets); }
                catch { return true; }
            }
        }

        [HarmonyPatch(typeof(ADOFAI.Editor.Actions.ShowNextEventPageEditorAction), "Execute")]
        private static class BracketNextGuardPatch
        {
            private static bool Prefix()
            {
                try { return !(EditorQuickChart.BracketSpeedActive() || EditorEventSelector.OwnsBrackets); }
                catch { return true; }
            }
        }

        /* The game's flip and rotate of a multi-tile selection (Ctrl+L, Ctrl+Shift+L, Ctrl+,
           Ctrl+. and Ctrl+/ or the selection menu's buttons, all EditorActions) turn angleData only,
           so a PositionTrack / MoveTrack / MoveCamera offset on the selection keeps pointing the
           old way. Turn every "position"/"positionOffset" vector on the selected tiles with them.
           One undo step: SaveState snapshots when a scope is CONSTRUCTED and saves nothing while
           changingState > 0, so the prefix opens its scope before the game opens its own and the
           finalizer closes it. A single selected tile goes through FlipFloor/RotateFloor and is
           left alone, as before. Multitracks hosted on the selection turn about their host tile
           (MultitrackModel.Reorient) and are rewritten in the postfix; their own events, which
           Write regenerates, are skipped here wherever they were rehomed. */
        internal static class SelectionTurn
        {
            // EditorCopyPanel's Mirror buttons: turn the events even with the setting off.
            internal static bool Force;

            // The game's own list (FloorHelper.TransformOperation) only exists from 3.3.
            internal enum Turned { Cw90, Cw180, Cw270, VerticalFlip, HorizontalFlip }

            private static readonly string[] PosKeys = { "position", "positionOffset" };

            internal sealed class State
            {
                internal SaveStateScope Scope;
                internal List<MultitrackWriter.Entry> Tracks;
            }

            internal static State Begin(scnEditor ed, Turned op)
            {
                try
                {
                    var s = MainClass.Settings;
                    if (ed == null || !(Force || (MainClass.MasterSwitchOn && s != null && s.FlipMovesPositionEvents))) return null;
                    var floors = ed.selectedFloors;
                    // The game's own early-outs: nothing turns at seqID 0, nor while the path is locked (rotate).
                    if (floors == null || floors.Count == 0 || floors[0] == null || floors[0].seqID == 0) return null;
                    bool rotate = op <= Turned.Cw270;
                    if (rotate && ed.lockPathEditing) return null;
                    // Quartz's custom rotation angle turns the tiles by its own angle, not 90°: leave those turns alone.
                    bool quarter = op == Turned.Cw90
                                || op == Turned.Cw270;
                    if (quarter && QuartzFlag("ShouldCustomAngleRotation")) return null;

                    var sel = new HashSet<int>();
                    foreach (var f in floors) if (f != null) sel.Add(f.seqID);
                    bool quartzTrack = QuartzFlag(rotate ? "ShouldAdjustOnRotate" : "ShouldAdjustOnFlip");
                    var tags = new HashSet<string>();
                    var tracks = new List<MultitrackWriter.Entry>();
                    foreach (var en in MultitrackWriter.FindAll(ed))
                    {
                        tags.Add(en.Model.Tag);
                        if (sel.Contains(en.Host)) tracks.Add(en);
                    }
                    var hits = new List<KeyValuePair<ADOFAI.LevelEvent, string>>();
                    foreach (var e in ed.events)
                        if (e != null && sel.Contains(e.floor) && !tags.Contains(EventTag(e))
                            && !(quartzTrack && e.eventType == ADOFAI.LevelEventType.PositionTrack))
                            Collect(e, hits);
                    if (ed.selectedDecorations != null)
                        foreach (var d in ed.selectedDecorations) if (d != null) Collect(d, hits);
                    if (hits.Count == 0 && tracks.Count == 0) return null;

                    var st = new State { Scope = new SaveStateScope(ed), Tracks = tracks };
                    foreach (var h in hits)
                    {
                        try { h.Key[h.Value] = Turn((Vector2)h.Key[h.Value], op); }
                        catch (Exception ex) { SapphireLog.Log("SelectionTurn: " + h.Key.eventType + "." + h.Value + ": " + ex.Message); }
                    }
                    // A horizontal flip = a vertical one (across x) plus a half turn.
                    bool mirror = op >= Turned.VerticalFlip;
                    double by = op == Turned.Cw90 ? -90
                              : op == Turned.Cw270 ? 90
                              : op == Turned.VerticalFlip ? 0 : 180;
                    foreach (var t in tracks) t.Model.Reorient(mirror, by);
                    return st;
                }
                catch (Exception ex) { SapphireLog.Log("SelectionTurn: " + ex.Message); return null; }
            }

            // After the game's turn: the fake tracks' events are timed from the floors it remade.
            internal static void Finish(scnEditor ed, State st)
            {
                if (st == null || st.Tracks == null) return;
                foreach (var t in st.Tracks)
                {
                    try { MultitrackWriter.Write(ed, t.Host, t.Model); }
                    catch (Exception ex) { SapphireLog.Log("SelectionTurn: multitrack " + t.Model.Id + ": " + ex.Message); }
                }
            }

            internal static void End(State st) => st?.Scope?.Dispose();

            private static string EventTag(ADOFAI.LevelEvent e)
            {
                try { return e.HasKey("eventTag") ? e["eventTag"] as string : null; } catch { return null; }
            }

            private static void Collect(ADOFAI.LevelEvent e, List<KeyValuePair<ADOFAI.LevelEvent, string>> hits)
            {
                foreach (var k in PosKeys)
                    try { if (e.HasKey(k) && e[k] is Vector2) hits.Add(new KeyValuePair<ADOFAI.LevelEvent, string>(e, k)); }
                    catch { }
            }

            // Angles count counter-clockwise from +x; a clockwise turn is angle - 90 (FloorHelper.RotateBy90).
            internal static Vector2 Turn(Vector2 v, Turned op)
            {
                switch (op)
                {
                    case Turned.Cw90: return new Vector2(v.y, -v.x);
                    case Turned.Cw180: return new Vector2(-v.x, -v.y);
                    case Turned.Cw270: return new Vector2(-v.y, v.x);
                    case Turned.VerticalFlip: return new Vector2(v.x, -v.y);
                    default: return new Vector2(-v.x, v.y);
                }
            }

            /* Quartz's own "Adjust Position Track when flipping / rotating" (off by default) turns
               PositionTrack offsets in a postfix; with both on the two turns cancel, so PositionTrack
               is left to Quartz then. Its flags are internal static bools on EditorFeature. */
            private static bool _quartzLooked;
            private static Type _quartz;

            private static bool QuartzFlag(string name)
            {
                try
                {
                    if (!_quartzLooked)
                    {
                        _quartzLooked = true;
                        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                            if ((_quartz = asm.GetType("Quartz.Features.Editor.EditorFeature", false)) != null) break;
                    }
                    var p = _quartz?.GetProperty(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                    return p != null && (bool)p.GetValue(null, null);
                }
                catch { return false; }
            }
        }

        [HarmonyPatch(typeof(scnEditor), nameof(scnEditor.FlipSelection))]
        private static class FlipSelectionTurnPatch
        {
            private static void Prefix(scnEditor __instance, bool horizontal, out SelectionTurn.State __state)
                => __state = SelectionTurn.Begin(__instance, horizontal
                    ? SelectionTurn.Turned.HorizontalFlip
                    : SelectionTurn.Turned.VerticalFlip);

            private static void Postfix(scnEditor __instance, SelectionTurn.State __state) => SelectionTurn.Finish(__instance, __state);
            private static void Finalizer(SelectionTurn.State __state) => SelectionTurn.End(__state);
        }

        [HarmonyPatch(typeof(scnEditor), nameof(scnEditor.RotateSelection))]
        private static class RotateSelectionTurnPatch
        {
            private static void Prefix(scnEditor __instance, bool CW, out SelectionTurn.State __state)
                => __state = SelectionTurn.Begin(__instance, CW
                    ? SelectionTurn.Turned.Cw90
                    : SelectionTurn.Turned.Cw270);

            private static void Postfix(scnEditor __instance, SelectionTurn.State __state) => SelectionTurn.Finish(__instance, __state);
            private static void Finalizer(SelectionTurn.State __state) => SelectionTurn.End(__state);
        }

        [HarmonyPatch(typeof(scnEditor), nameof(scnEditor.RotateSelection180))]
        private static class RotateSelection180TurnPatch
        {
            private static void Prefix(scnEditor __instance, out SelectionTurn.State __state)
                => __state = SelectionTurn.Begin(__instance, SelectionTurn.Turned.Cw180);

            private static void Postfix(scnEditor __instance, SelectionTurn.State __state) => SelectionTurn.Finish(__instance, __state);
            private static void Finalizer(SelectionTurn.State __state) => SelectionTurn.End(__state);
        }

        /* SetSpeed is not in EditorConstants.soloTypes, so the game stacks them and two on one
           tile silently compound. Keep one per tile: adding another selects the existing one,
           and a paste keeps the pasted one. */
        [HarmonyPatch(typeof(scnEditor), nameof(scnEditor.AddEventAtSelected))]
        private static class OneSetSpeedAddPatch
        {
            private static bool Prefix(scnEditor __instance, ADOFAI.LevelEventType eventType)
            {
                try
                {
                    if (eventType != ADOFAI.LevelEventType.SetSpeed || !__instance.SelectionIsSingle()) return true;
                    if (__instance.GetSelectedFloorEvents(eventType).Count == 0) return true;
                    EditorEventPanel.ShowPanel(__instance, eventType, 0);
                    return false;
                }
                catch { return true; }
            }
        }

        [HarmonyPatch(typeof(scnEditor), nameof(scnEditor.PasteEvents))]
        private static class OneSetSpeedPastePatch
        {
            private static void Prefix(scnEditor __instance, out HashSet<ADOFAI.LevelEvent> __state)
            {
                __state = new HashSet<ADOFAI.LevelEvent>();
                try
                {
                    foreach (var e in __instance.events)
                        if (e != null && e.eventType == ADOFAI.LevelEventType.SetSpeed) __state.Add(e);
                }
                catch { }
            }

            // Only tiles the paste wrote to: an old level's existing stacks are left as they are.
            private static void Postfix(scnEditor __instance, HashSet<ADOFAI.LevelEvent> __state)
            {
                try
                {
                    var pasted = new HashSet<int>();
                    foreach (var e in __instance.events)
                        if (e != null && e.eventType == ADOFAI.LevelEventType.SetSpeed && !__state.Contains(e)) pasted.Add(e.floor);
                    if (pasted.Count == 0) return;
                    var drop = new List<ADOFAI.LevelEvent>();
                    foreach (var e in __state) if (pasted.Contains(e.floor)) drop.Add(e);
                    if (drop.Count == 0) return;
                    foreach (var e in drop) __instance.events.Remove(e);
                    __instance.ApplyEventsToFloors();
                }
                catch (Exception ex) { SapphireLog.Log("OneSetSpeedPaste: " + ex.Message); }
            }
        }

        // The editor's A shortcut toggles autoplay — while A is a PAN key (no selection),
        // swallow the toggle entirely (its lambda fires on key-repeat, so post-hoc restores lose).
        /* A playtest is for LISTENING, not charting: the editor keeps its tile verbs live while
           the song runs, so a stray key press edits the level you are auditioning. Block the
           create and delete paths outright while playMode is set — the tile-key ring that offers
           them is hidden at the same time (Tweaks.TickPlaytestLock). Gated on the master switch
           so turning Sapphire off restores stock behaviour exactly. */
        /* Also true in Sapphire's play MODE, not only during a playtest RUN. The two were
           conflated by name and only the run was ever checked, so in play mode placement and
           deletion stayed live. Tweaks.SyncEditLock engages the game's own path lock too; this
           is the belt to that lock's braces, since the game re-enables the lock on nothing and
           a level load can clear it for a frame. */
        private static bool PlaytestLocked()
        {
            try
            {
                if (!MainClass.MasterSwitchOn) return false;
                var s = MainClass.Settings;
                if (s != null && s.PlayModeActive) return true;
                var ed = scnEditor.instance;
                return ed != null && ed.playMode;
            }
            catch { return false; }
        }

        [HarmonyPatch(typeof(scnEditor), "CreateFloorWithCharOrAngle")]
        private static class NoPlaceDuringPlaytestPatch
        {
            public static bool Prefix() => !PlaytestLocked();
        }

        [HarmonyPatch(typeof(scnEditor), "DeleteSingleSelection")]
        private static class NoDeleteSinglePatch
        {
            public static bool Prefix() => !PlaytestLocked();
        }

        [HarmonyPatch(typeof(scnEditor), "DeleteMultiSelection")]
        private static class NoDeleteMultiPatch
        {
            public static bool Prefix() => !PlaytestLocked();
        }

        [HarmonyPatch(typeof(scnEditor), "DeleteSubsequentFloors")]
        private static class NoDeleteSubsequentPatch
        {
            public static bool Prefix() => !PlaytestLocked();
        }

        [HarmonyPatch(typeof(scnEditor), "DeletePrecedingFloors")]
        private static class NoDeletePrecedingPatch
        {
            public static bool Prefix() => !PlaytestLocked();
        }

        [HarmonyPatch(typeof(scnEditor), "ToggleAuto")]
        private static class PanAutoGuardPatch
        {
            private static bool Prefix() => !Tweaks.SuppressAutoToggle;
        }

        // SetupConductorWithLevelData folds scnEditor.playbackSpeed into song.pitch and the
        // hitsound schedule at play start — but the editor rewrites playbackSpeed from its own
        // control first, stomping per-frame writes. Impose the practice speed HERE, the moment
        // it's consumed, so song + hitsounds both follow it.
        [HarmonyPatch(typeof(scrConductor), "SetupConductorWithLevelData")]
        private static class PracticeSpeedPatch
        {
            private static void Prefix() => EditorPitch.ImposePlaybackSpeed();
        }

        /* ErrorMeterTick gets its colour scheme only in Start, which Unity runs only after the
           tick has been active through a frame. Topaz deactivates the hit error meter in the same
           frame the game activates it (while Sapphire's Edit mode suppresses the HUD), so on the
           first playtest of a session the ticks never start and Show NREs — inside scrPlayer.Hit,
           after the planet switch and before UpdateFollowCam, so the follow camera froze until one
           Play-mode run let the ticks start. Assign what Start would have, where it is needed.

           Everything is looked up by NAME: older game builds have no ErrorMeterTick, and a
           typeof() in the attribute threw TypeLoadException while PatchAll decoded it, which kept
           the whole mod from loading. Prepare() skips the patch where the members are missing. */
        [HarmonyPatch]
        private static class ErrorMeterTickColoursPatch
        {
            private static readonly System.Type _tick = typeof(scrController).Assembly.GetType("ADOFAI.ErrorMeterTick");   // silent: AccessTools logs a miss
            private static readonly System.Reflection.FieldInfo _colours =
                _tick != null ? AccessTools.Field(_tick, "_hitMarginColors") : null;
            private static readonly System.Reflection.FieldInfo _source = AccessTools.Field(typeof(RDConstants), "hitMarginColoursUI");

            private static bool Prepare() => _colours != null && _source != null && AccessTools.Method(_tick, "Show") != null;

            private static System.Reflection.MethodBase TargetMethod() => AccessTools.Method(_tick, "Show");

            private static void Prefix(object __instance)
            {
                try { if (_colours.GetValue(__instance) == null) _colours.SetValue(__instance, _source.GetValue(RDConstants.data)); }
                catch { }
            }
        }

        [HarmonyPatch(typeof(scnEditor), "ZoomCamera")]
        private static class EditorZoomBlockPatch
        {
            /* PanelKit.AnyPanelHovered covers every floating Sapphire window generically, so a
               new panel (the Hz tool was the one that slipped through) blocks the zoom without
               anyone remembering to extend this list. The named checks stay for the surfaces
               that are NOT PanelKit windows — the timeline strip, help, the docks, the graph
               and the pickers.

               Prism windows and OTHER mods' panels block it too — scrolling a list must not zoom
               the world behind it. Both tests are about where the POINTER is, not about what is
               open: blocking the wheel whenever a panel exists somewhere on screen stopped the
               editor zooming at all while one was up. */
            public static bool Prefix() =>
                   !PrismLib.UI.Toolkit.Ui.PointerOverWindow(Input.mousePosition)
                && !(PrismBridge.Available && PrismBridge.PointerOverAnyUi())
                && !UI.PanelKit.AnyPanelHovered()
                && !EditorEvents.TimelineHovered && !EditorHelp.IsOpen
                && !EditorGraph.PanelHovered && !EditorEasePicker.IsOpen && !EditorBezier.IsOpen
                && !EditorEventSelector.Hovered && !EditorEventPanel.Hovered && !EditorLevelMenu.Hovered
                && !EditorDecoInspector.Hovered && !EditorBulkEdit.Hovered;
        }

        /* The beta-build label (scrEnableIfBeta) decides its own visibility in Awake and, on a
           non-stable Steam branch, force-enables itself there — which runs after (or independently
           of) any one-shot sweep, so a hidden label comes back and stays. The component has no
           Update, so Awake is the only re-show path: re-hide right after it whenever the suite is
           on. Makes "hide beta build text" stick; it never re-enables the label on its own. */
        [HarmonyPatch(typeof(scrEnableIfBeta), "Awake")]
        private static class BetaBuildTextHidePatch
        {
            private static void Postfix(scrEnableIfBeta __instance)
            {
                try
                {
                    if (MainClass.Settings != null && MainClass.EditorSuiteOn
                        && __instance != null && __instance.gameObject.activeSelf)
                        __instance.gameObject.SetActive(false);
                }
                catch { }
            }
        }

        /* Multitrack edit mode: the editor's own tile keys chart the fake track. The action keeps
           its angle in private fields (or Funcs); a letter key resolves through the same
           FloorHelper.TryGetPathInDegrees the editor uses, a raw angle (999 = midspin) passes as is. */
        [HarmonyPatch(typeof(ADOFAI.Editor.Actions.CreateFloorWithCharOrAngleEditorAction), "Execute")]
        private static class MultitrackAnglePatch
        {
            private static readonly FieldInfo FAngle = AccessTools.Field(typeof(ADOFAI.Editor.Actions.CreateFloorWithCharOrAngleEditorAction), "angle");
            private static readonly FieldInfo FAngleFunc = AccessTools.Field(typeof(ADOFAI.Editor.Actions.CreateFloorWithCharOrAngleEditorAction), "angleFunc");
            private static readonly FieldInfo FChar = AccessTools.Field(typeof(ADOFAI.Editor.Actions.CreateFloorWithCharOrAngleEditorAction), "chara");
            private static readonly FieldInfo FCharFunc = AccessTools.Field(typeof(ADOFAI.Editor.Actions.CreateFloorWithCharOrAngleEditorAction), "charaFunc");

            private static bool Prefix(object __instance)
            {
                try
                {
                    if (!EditorMultitrack.Editing) return true;
                    var af = FAngleFunc.GetValue(__instance) as Func<float>;
                    var cf = FCharFunc.GetValue(__instance) as Func<char>;
                    float angle = af != null ? af() : (float)FAngle.GetValue(__instance);
                    char ch = cf != null ? cf() : (char)FChar.GetValue(__instance);
                    float deg;
                    if (!GameCompat.TryPathDegrees(ch, out deg)) deg = angle;
                    return !EditorMultitrack.OnAngleKey(deg);
                }
                catch (Exception ex) { SapphireLog.Log("Multitrack angle key: " + ex.Message); return true; }
            }
        }

        /* Every other placement path ends here: a click on the direction-button ring (shown around
           the fake cursor in edit mode), the mouse free-angle placement, a key whose action was
           already resolved. Keys never reach it in edit mode — the action prefix above consumes
           them first — so nothing is placed twice. */
        [HarmonyPatch(typeof(scnEditor), "CreateFloor", new[] { typeof(float), typeof(bool), typeof(bool) })]
        private static class MultitrackCreateFloorPatch
        {
            private static bool Prefix(float floorAngle)
            {
                try { return !EditorMultitrack.OnAngleKey(floorAngle); }
                catch (Exception ex) { SapphireLog.Log("Multitrack CreateFloor: " + ex.Message); return true; }
            }
        }

        [HarmonyPatch(typeof(scnEditor), "InsertFloatFloor")]
        private static class CircleRadiusRestoreFloatPatch
        {
            private static void Postfix(scnEditor __instance, int sequenceID) => EditorToolbar.AfterFloorInserted(__instance, sequenceID);
        }

        [HarmonyPatch(typeof(scnEditor), "InsertCharFloor")]
        private static class CircleRadiusRestoreCharPatch
        {
            private static void Postfix(scnEditor __instance, int sequenceID) => EditorToolbar.AfterFloorInserted(__instance, sequenceID);
        }

        // The ring's ⊗ button deletes through here, not through the delete key action.
        [HarmonyPatch(typeof(scnEditor), "DeleteSingleSelection")]
        private static class MultitrackDeleteSinglePatch
        {
            private static bool Prefix() { try { return !EditorMultitrack.OnDelete(); } catch { return true; } }
        }

        [HarmonyPatch(typeof(ADOFAI.Editor.Actions.DeleteFloorsEditorAction), "Execute")]
        private static class MultitrackDeleteFloorsPatch
        {
            private static bool Prefix() { try { return !EventSelect.TakesDelete() && !EditorMultitrack.OnDelete(); } catch { return true; } }
        }

        /* Backspace and Delete are each bound to BOTH DeleteFloorsEditorAction and
           DeleteDecorationsEditorAction in one keybind list, and the editor runs every action in
           it. The floors prefix does the fake delete; this one only stops the vanilla decoration
           delete (a selected fake floor is a decoration, and that path reloads every decoration). */
        [HarmonyPatch(typeof(ADOFAI.Editor.Actions.DeleteDecorationsEditorAction), "Execute")]
        private static class MultitrackDeleteDecosPatch
        {
            private static bool Prefix() { try { return !EditorMultitrack.Editing && !EventSelect.On; } catch { return true; } }
        }

        // Select events: a press on a tile picks its events, so the game must not select or drag the tile.
        [HarmonyPatch(typeof(scnEditor), "HandleMouseActions")]
        private static class SelectEventsMousePatch
        {
            private static bool Prefix(scnEditor __instance) { try { return !EventSelect.HoldsMouse(__instance); } catch { return true; } }
        }

        // Copy with Select events on takes the picked events, not the tile.
        [HarmonyPatch(typeof(ADOFAI.Editor.Actions.CopyFloorEditorAction), "Execute")]
        private static class SelectEventsCopyPatch
        {
            private static bool Prefix() { try { return !EventSelect.TakesCopy(); } catch { return true; } }
        }

        [HarmonyPatch(typeof(ADOFAI.Editor.Actions.CopyEventsEditorAction), "Execute")]
        private static class SelectEventsCopyEventsPatch
        {
            private static bool Prefix() { try { return !EventSelect.TakesCopy(); } catch { return true; } }
        }

        // The last tile clicked is selected in the game: Cut and the tile deletes would take it.
        [HarmonyPatch(typeof(ADOFAI.Editor.Actions.CutFloorEditorAction), "Execute")]
        private static class SelectEventsCutPatch
        {
            private static bool Prefix() { try { return !EventSelect.TakesCut(); } catch { return true; } }
        }

        [HarmonyPatch(typeof(ADOFAI.Editor.Actions.CutEventsEditorAction), "Execute")]
        private static class SelectEventsCutEventsPatch
        {
            private static bool Prefix() { try { return !EventSelect.TakesCut(); } catch { return true; } }
        }

        [HarmonyPatch(typeof(ADOFAI.Editor.Actions.DeletePrecedingFloorsEditorAction), "Execute")]
        private static class SelectEventsDeleteBeforePatch { private static bool Prefix() => !EventSelect.On; }

        [HarmonyPatch(typeof(ADOFAI.Editor.Actions.DeleteSubsequentFloorsEditorAction), "Execute")]
        private static class SelectEventsDeleteAfterPatch { private static bool Prefix() => !EventSelect.On; }

        // The keys that place a tile also delete one (the key back the way the track came).
        [HarmonyPatch]
        private static class SelectEventsTileKeysPatch
        {
            private static IEnumerable<MethodBase> TargetMethods()
            {
                foreach (string name in new[] { "CreateFloorWithCharOrAngle", "CreateMidspinFloor", "Create360Floor",
                    "CreatePentagon", "CreateHeptagon", "CreateUpsideDownPentagon", "CreateUpsideDownHeptagon" })
                {
                    var m = AccessTools.Method(AccessTools.TypeByName("ADOFAI.Editor.Actions." + name + "EditorAction"), "Execute");
                    if (m != null) yield return m;
                }
            }
            private static bool Prefix() => !EventSelect.On;
        }

        // Its ring of direction buttons lies over the tiles beside the selected one.
        [HarmonyPatch(typeof(scnEditor), "UpdateFloorDirectionButtons")]
        private static class SelectEventsRingPatch { private static void Prefix(ref bool active) { if (EventSelect.On) active = false; } }

        // With no real floor selected (always, in multitrack edit mode) N toggles No-Fail and A
        // toggles autoplay alongside placing a tile. Stand both down while the tile keys chart.
        [HarmonyPatch(typeof(ADOFAI.Editor.Actions.ToggleNoFailEditorAction), "Execute")]
        private static class MultitrackNoFailGuardPatch
        {
            private static bool Prefix() { try { return !EditorMultitrack.Editing; } catch { return true; } }
        }

        [HarmonyPatch(typeof(ADOFAI.Editor.Actions.ToggleAutoEditorAction), "Execute")]
        private static class MultitrackAutoGuardPatch
        {
            private static bool Prefix() { try { return !EditorMultitrack.Editing; } catch { return true; } }
        }

        [HarmonyPatch(typeof(ADOFAI.Editor.Actions.SelectPreviousFloorEditorAction), "Execute")]
        private static class MultitrackPrevPatch
        {
            private static bool Prefix() { try { return !EditorMultitrack.OnStep(-1); } catch { return true; } }
        }

        [HarmonyPatch(typeof(ADOFAI.Editor.Actions.SelectNextFloorEditorAction), "Execute")]
        private static class MultitrackNextPatch
        {
            private static bool Prefix() { try { return !EditorMultitrack.OnStep(+1); } catch { return true; } }
        }

        // PlaySound events play through their own mixer group (ConductorPlaySound, no exposed volume),
        // so the editor's hitsound mute (HitsoundsVolume) never reached them: skip the effect instead.
        [HarmonyPatch(typeof(ffxPlaySound), nameof(ffxPlaySound.StartEffect))]
        internal static class PlaySoundMutePatch
        {
            private static bool Prefix() { try { return !Tweaks.MuteWanted(); } catch { return true; } }
        }
    }
}
