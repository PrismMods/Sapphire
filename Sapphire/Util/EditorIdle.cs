using UnityEngine;

namespace Sapphire
{
    /* The editor redraws at the game's full frame rate (often uncapped, or the display's 120 Hz)
       even while nothing on screen moves. After a second with no input, while no play-test runs and
       nothing Sapphire plays moves on screen, this caps it at Settings.EditorIdleFps; the first key,
       click, scroll or mouse move puts the game's own frame rate and vsync back the same frame.

       The same idle second runs the asset unload the game does on every play-test stop: that unload
       walks every loaded object (~200 ms with a big level), so it waits for a moment nobody is
       touching anything (Patches.EditorUnloadDeferPatch). */
    internal static class EditorIdle
    {
        private const float After = 1f;
        private static float _lastActive;
        private static Vector3 _lastMouse;
        private static bool _capped, _unloadPending;
        private static int _savedFps, _savedVsync;

        // Stands in for the game's Resources.UnloadUnusedAssets() call; the game discards the result.
        internal static AsyncOperation DeferUnload()
        {
            _unloadPending = true;
            return null;
        }

        internal static void Tick()
        {
            var s = MainClass.Settings;
            int fps = s != null ? s.EditorIdleFps : 0;
            scnEditor ed = null;
            try { ed = scnEditor.instance; } catch { }
            bool editing = ed != null && !ed.playMode;
            var m = Input.mousePosition;
            bool input = Input.anyKey || m != _lastMouse || Input.mouseScrollDelta.sqrMagnitude > 0f;
            _lastMouse = m;
            float now = Time.realtimeSinceStartup;
            if (input || !editing || UI.LoadBar.Up || Moving()) _lastActive = now;
            bool idle = editing && now - _lastActive > After;
            if (idle && _unloadPending)
            {
                _unloadPending = false;
                Resources.UnloadUnusedAssets();
                SapphireLog.Debug("[idle] ran the deferred asset unload");
            }
            Cap(idle && fps > 0, fps);
        }

        // Sapphire's own playback: the audio window's preview and the camera preview.
        private static bool Moving()
        {
            try { return EditorVisualizer.PreviewPlaying || EditorCameraPreview.Playing; }
            catch { return false; }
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
