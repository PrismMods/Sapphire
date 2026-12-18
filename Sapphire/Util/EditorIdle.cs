using UnityEngine;

namespace Sapphire
{
    /* The editor redraws at the game's full frame rate (often uncapped, or the display's 120 Hz)
       even while nothing on screen moves. After a second with no input, and while no play-test runs,
       this caps it at Settings.EditorIdleFps; the first key, click, scroll or mouse move puts the
       game's own frame rate and vsync back the same frame. */
    internal static class EditorIdle
    {
        private const float After = 1f;
        private static float _lastActive;
        private static Vector3 _lastMouse;
        private static bool _capped;
        private static int _savedFps, _savedVsync;

        internal static void Tick()
        {
            var s = MainClass.Settings;
            int fps = s != null ? s.EditorIdleFps : 0;
            scnEditor ed = null;
            try { ed = scnEditor.instance; } catch { }
            bool editing = fps > 0 && ed != null && !ed.playMode;
            var m = Input.mousePosition;
            bool input = Input.anyKey || m != _lastMouse || Input.mouseScrollDelta.sqrMagnitude > 0f;
            _lastMouse = m;
            float now = Time.realtimeSinceStartup;
            if (input || !editing || UI.LoadBar.Up) _lastActive = now;
            Cap(editing && now - _lastActive > After, fps);
        }

        // Puts the game's frame rate back (Sapphire stopping or reloading).
        internal static void Restore() => Cap(false, 0);

        private static void Cap(bool on, int fps)
        {
            if (on == _capped) return;
            _capped = on;
            if (on)
            {
                _savedFps = Application.targetFrameRate;
                _savedVsync = QualitySettings.vSyncCount;
                QualitySettings.vSyncCount = 0;   // with vsync on, targetFrameRate is ignored
                Application.targetFrameRate = fps;
            }
            else
            {
                QualitySettings.vSyncCount = _savedVsync;
                Application.targetFrameRate = _savedFps;
            }
        }
    }
}
