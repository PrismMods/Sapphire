using System;
using System.IO;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Sapphire
{
    /* One shot, file driven: <mod folder>/apply-level.txt holds a level path, and "quit" on a second
       line to close the game after (or
       "open" to only open it in the editor, changing nothing). Sapphire opens the editor, loads that level, rebuilds every
       multitrack, re-inserts hits, saves, logs "[apply] DONE …" and deletes the file. Checked every
       2 s, so it works while the game runs too. Lets a session
       bring a level up to date with the current Sapphire unattended. No file, no cost. */
    internal static class LevelApply
    {
        private enum Step { Unchecked, Idle, ToEditor, Opening, Loaded, Quitting }
        private static Step _step = Step.Unchecked;
        private static string _path;
        private static bool _quit, _openOnly, _asked;
        private static float _at, _deadline, _poll;

        internal static void Tick()
        {
            float now = Time.realtimeSinceStartup;
            // Polled, so a session can ask again while the game runs: one File.Exists every 2 s.
            if (_step == Step.Idle || _step == Step.Unchecked)
            {
                if (now < _poll) return;
                _poll = now + 2f;
                Start(now);
                return;
            }
            if (now < _at) return;
            if (now > _deadline) { Log("FAIL timed out at " + _step); Finish(); return; }
            scnEditor ed = null;
            try { ed = scnEditor.instance; } catch { }
            switch (_step)
            {
                case Step.ToEditor:
                    if (ed == null)
                    {
                        // Only from the menus: a splash or loading scene would fight the scene change.
                        string scene = SceneManager.GetActiveScene().name;
                        if (!_asked && scene == "scnLevelSelect")
                        {
                            _asked = true;
                            DG.Tweening.DOTween.KillAll(false);
                            ADOBase.loader.LoadScene("scnEditor");
                        }
                        _at = now + 1f;
                        return;
                    }
                    ed.OpenLevel(_path);
                    _step = Step.Opening; _at = now + 2f;
                    return;
                case Step.Opening:
                    if (ed == null || ed.levelData == null || ADOBase.lm == null || !SamePath(ADOBase.levelPath, _path)
                        || ADOBase.lm.listFloors.Count != ed.levelData.angleData.Count + 1) { _at = now + 1f; return; }
                    _step = Step.Loaded; _at = now + 3f;   // let the editor finish laying out decorations
                    return;
                case Step.Loaded:
                    if (_openOnly) { Log("OPENED"); _step = Step.Idle; return; }
                    int tracks = MultitrackWriter.FindAll(ed).Count;
                    var r = EditorMultitrack.RefreshHits(ed);
                    if (r == null) { Log("FAIL insert refused"); Finish(); return; }
                    ed.SaveLevel();
                    Log("DONE tracks=" + tracks + " " + r.Text().Replace('\n', ' '));
                    Finish();
                    return;
                case Step.Quitting:
                    Application.Quit();
                    _step = Step.Idle;
                    return;
            }
        }

        private static void Start(float now)
        {
            _step = Step.Idle;
            if (string.IsNullOrEmpty(MainClass.ModPath)) return;
            string req = Path.Combine(MainClass.ModPath, "apply-level.txt");
            if (!File.Exists(req)) return;
            string[] lines;
            try { lines = File.ReadAllLines(req); File.Delete(req); }   // one shot, even if it fails
            catch (Exception ex) { Log("FAIL request unreadable: " + ex.Message); return; }
            _path = lines.Length > 0 ? lines[0].Trim() : "";
            _quit = lines.Length > 1 && lines[1].Trim() == "quit";
            _openOnly = lines.Length > 1 && lines[1].Trim() == "open";
            if (!File.Exists(_path)) { Log("FAIL no level at " + _path); return; }
            Log("start " + _path);
            _step = Step.ToEditor; _at = now + 3f; _deadline = now + 240f;
        }

        private static void Finish()
        {
            if (_quit) { _step = Step.Quitting; _at = Time.realtimeSinceStartup + 3f; _deadline = float.MaxValue; }
            else _step = Step.Idle;
        }

        private static bool SamePath(string a, string b)
        {
            // macOS may hand the path back decomposed (Korean folder names): compare composed.
            try { return !string.IsNullOrEmpty(a) && Path.GetFullPath(a).Normalize() == Path.GetFullPath(b).Normalize(); }
            catch { return false; }
        }

        private static void Log(string s) => SapphireLog.Log("[apply] " + s);
    }
}
