using System;
using UnityEngine;
using UnityEngine.UI;

namespace Sapphire.UI
{
    /* Shared modal confirm for destructive or bulk actions (delete-all, bulk field apply).
       Own canvas above every Sapphire panel, a full-screen blocker so nothing behind it can be
       clicked mid-decision, ESC / Cancel to back out. Deliberately NOT EditorPopups: that one
       mirrors the GAME's popups, it can't raise one of ours. */
    internal static class ConfirmBox
    {
        private static GameObject _go;
        private static Action _onYes;
        private static int _closedFrame = -1;

        internal static bool IsOpen => _go != null;

        // Open, or closed by a key this frame: Enter/Esc readers ticked after the box must not
        // also act on the press that answered it (Enter stamps an event, Esc deselects).
        internal static bool OwnsKeys => _go != null || _closedFrame == Time.frameCount;

        internal static void Close()
        {
            if (_go != null) { UnityEngine.Object.Destroy(_go); _go = null; _closedFrame = Time.frameCount; }
            _onYes = null;
        }

        private static void Yes()
        {
            var a = _onYes;
            Close();
            a?.Invoke();
        }

        internal static void Ask(string message, string confirmLabel, Action onYes, bool danger = true)
        {
            Close();
            _onYes = onYes;
            _go = new GameObject("SapphireConfirm", typeof(RectTransform));
            UnityEngine.Object.DontDestroyOnLoad(_go);
            var canvas = _go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 957; // above panels/popups, below the master switch (958)
            global::Sapphire.UI.Theme.Overlays.Attach(_go);
            _go.AddComponent<GraphicRaycaster>();
            _go.AddComponent<EscClose>();

            Theme.Panels.Confirm(_go.transform, message, confirmLabel, Yes, Close, danger, 400f);
        }

        // The box owns no Tick — it lives and dies with its own canvas, so its keys ride along on it.
        private class EscClose : MonoBehaviour
        {
            private void Update()
            {
                if (Input.GetKeyDown(KeyCode.Escape)) Close();
                else if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)) Yes();
            }
        }
    }
}
