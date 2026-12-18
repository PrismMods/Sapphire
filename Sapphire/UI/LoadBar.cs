using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Sapphire.UI
{
    /* A loading bar over the game's loads: scene loads (entering and leaving a level) and opening a
       level in the editor, so the game doesn't look frozen. It covers the game's view, so the new
       scene shows as the bar finishes rather than under it. The load holds the main thread, so
       nothing Unity draws can move. On macOS the bar is a Core Animation layer over the game's view,
       as Celestine's loading screen does it: once committed and flushed, the window server plays its
       animation at the display's rate while the game is stuck. Built through the Objective-C runtime,
       so there is no native library to ship. Elsewhere: nothing. The Sapphire crystal sits above it.

       Progress: the game can't report any while it is stuck, so, like Celestine, the bar fills over
       the time this same load took last time (load-times.txt beside the mod), or for a level never
       loaded, over its file size at the speed the last level loaded. It slows near the end rather
       than stopping, and fills the rest once the load is done: the new scene has loaded and frames
       come steadily again (a level's own loading runs in the frames after its scene's). */
    internal static class LoadBar
    {
        private const float TrackW = 260f, BarH = 4f, LogoSize = 72f, LogoGap = 14f;
        private const float SettleDt = 0.1f, MaxUp = 90f, FadeOut = 0.25f, Finish = 0.15f, Guess = 3f;
        private const int SettleFrames = 3;

        private static bool _failed, _hooked, _up, _waitScene;
        private static int _smooth;
        private static float _shownAt, _busyUntil, _fadeAt = -1f, _parkAt = -1f, _lastTick;
        private static string _key, _kind;
        private static long _bytes;
        private static IntPtr _root, _logo, _track, _fill, _text;
        private static string _status;
        private static Dictionary<string, float> _times;

        internal static bool Up => _up;

        /* Before a load. `kind` groups loads for the size-based guess (a scene's name, or "open");
           `level` is the level file being loaded, when there is one. A load inside one already
           covered (a level opening as its scene starts) keeps the bar it has. */
        internal static void Show(string kind, string level, bool scene)
        {
            if (_failed || _up || Application.platform != RuntimePlatform.OSXPlayer) return;
            try
            {
                if (SceneManager.GetActiveScene().name == "scnSplash") return;   // Celestine's own screen covers startup
                if (!_hooked) { SceneManager.sceneLoaded += (s, m) => _waitScene = false; _hooked = true; }
                _kind = kind;
                _key = kind + "|" + (level ?? "");
                _bytes = 0;
                try { if (!string.IsNullOrEmpty(level) && File.Exists(level)) _bytes = new FileInfo(level).Length; } catch { }
                if (!Draw(Expect())) return;
                _up = true;
                _waitScene = scene;
                _smooth = 0;
                _fadeAt = _parkAt = -1f;
                _shownAt = _busyUntil = Time.realtimeSinceStartup;
            }
            catch (Exception e) { Fail(e); }
        }

        internal static void Tick()
        {
            float now = Time.realtimeSinceStartup;
            // The real gap since the last frame: unscaledDeltaTime can come back small for the frame
            // right after a scene load, which ended the bar before the load had been counted.
            float gap = now - _lastTick;
            _lastTick = now;
            if (_fadeAt >= 0f && now >= _fadeAt) { _fadeAt = -1f; Fade(); }
            if (_parkAt >= 0f && now >= _parkAt) { _parkAt = -1f; Park(); }
            if (!_up || _waitScene && now - _shownAt < MaxUp) return;
            if (DecorationPreload.Busy && now - _shownAt < MaxUp) { _smooth = 0; _busyUntil = now; return; }   // decoding images ahead of the load
            if (gap < SettleDt) _smooth++;
            else { _smooth = 0; _busyUntil = now; }
            if (_smooth >= SettleFrames || now - _shownAt > MaxUp) Done(now);
        }

        // The seconds this load should take: its own last time, else its size at the kind's last speed.
        private static float Expect()
        {
            Load();
            if (_times.TryGetValue(_key, out float t)) return t;
            if (_bytes > 0 && _times.TryGetValue("rate|" + _kind, out float perMb)) return Mathf.Max(0.5f, perMb * _bytes / 1048576f);
            return _times.TryGetValue("last|" + _kind, out t) ? t : Guess;
        }

        private static void Done(float now)
        {
            _up = false;
            float took = Mathf.Max(0.05f, _busyUntil - _shownAt);
            try
            {
                _times[_key] = took;
                _times["last|" + _kind] = took;
                if (_bytes > 0) _times["rate|" + _kind] = took / (_bytes / 1048576f);
                Save();
            }
            catch { }
            try
            {
                // The rest of the bar, from wherever it shows now, then the fade.
                double cur = Num(Send(_fill, Sel("presentationLayer")), "bounds.size.width");
                Begin(true);
                Send(_fill, Sel("removeAllAnimations"));
                Set(_fill, "bounds.size.width", TrackW);
                Send(_fill, Sel("addAnimation:forKey:"), Anim("bounds.size.width", cur, TrackW, Finish), Str("fill"));
                Commit();
                _fadeAt = now + Finish;
            }
            catch (Exception e) { Fail(e); }
        }

        private static void Fade()
        {
            try
            {
                Begin(false);
                Send(_root, Sel("setOpacity:"), 0f);   // eases out over FadeOut
                Commit();
                _parkAt = Time.realtimeSinceStartup + FadeOut + 0.05f;
            }
            catch (Exception e) { Fail(e); }
        }

        // Faded out: hidden, so the window server stops drawing it.
        // A line under the bar (the decoration count): set each frame the main thread is free.
        internal static void Status(string text)
        {
            if (!_up || _text == IntPtr.Zero || text == _status) return;
            _status = text;
            try
            {
                Begin(true);
                Send(_text, Sel("setString:"), Str(text ?? ""));
                Commit();
            }
            catch (Exception e) { Fail(e); }
        }

        private static void Park()
        {
            if (_up || _root == IntPtr.Zero) return;
            try
            {
                Begin(true);
                Send(_root, Sel("setHidden:"), true);
                Send(_fill, Sel("removeAllAnimations"));
                Commit();
            }
            catch (Exception e) { Fail(e); }
        }

        private static bool Draw(float expect)
        {
            IntPtr win = GameWindow(out IntPtr host, out double w);
            if (win == IntPtr.Zero || w <= 0) return false;
            double scale = SendD(win, Sel("backingScaleFactor"));
            SapphireLog.Debug("LoadBar: " + _kind + " on " + Marshal.PtrToStringAnsi(object_getClassName(win)) + " " + (int)w + " wide, expect " + expect.ToString("0.0") + "s");

            Begin(true);
            if (_root == IntPtr.Zero)
            {
                // Retained for good: the pointers outlive any host they are attached to.
                _root = Send(Send(Cls("CALayer"), Sel("layer")), Sel("retain"));
                _logo = Send(Send(Cls("CALayer"), Sel("layer")), Sel("retain"));
                _track = Send(Send(Cls("CALayer"), Sel("layer")), Sel("retain"));
                _fill = Send(Send(Cls("CALayer"), Sel("layer")), Sel("retain"));
                _text = Send(Send(Cls("CATextLayer"), Sel("layer")), Sel("retain"));
                Send(_root, Sel("setZPosition:"), 1e6);
                Send(_root, Sel("addSublayer:"), _text);
                Send(_text, Sel("setFont:"), Send(Cls("NSFont"), Sel("systemFontOfSize:"), 12.0));
                Send(_text, Sel("setFontSize:"), 12.0);
                Send(_text, Sel("setAlignmentMode:"), Str("center"));
                Send(_text, Sel("setForegroundColor:"), CGColor(0.82, 0.84, 0.88, 1));
                Send(_track, Sel("setMasksToBounds:"), true);
                Send(_track, Sel("addSublayer:"), _fill);
                Send(_root, Sel("addSublayer:"), _logo);
                Send(_root, Sel("addSublayer:"), _track);
                Send(_logo, Sel("setContentsGravity:"), Str("resizeAspect"));
                IntPtr img = Crystal();
                if (img != IntPtr.Zero) Send(_logo, Sel("setContents:"), img);
            }
            if (Send(_root, Sel("superlayer")) != host) Send(host, Sel("addSublayer:"), _root);
            // The whole view, counted from its bottom left whichever way the view itself counts.
            Send(_root, Sel("setGeometryFlipped:"), SendBool(host, Sel("contentsAreFlipped")));
            Set(_root, "anchorPoint.x", 0);
            Set(_root, "anchorPoint.y", 0);
            Set(_root, "position.x", 0);
            Set(_root, "position.y", 0);
            Set(_root, "bounds.size.width", w);
            double hh = Num(host, "bounds.size.height");
            Set(_root, "bounds.size.height", hh);
            double barY = hh / 2 - (LogoSize + LogoGap) / 2;   // crystal and bar centred as one group
            Send(_logo, Sel("setContentsScale:"), scale);
            Set(_logo, "bounds.size.width", LogoSize);
            Set(_logo, "bounds.size.height", LogoSize);
            Set(_logo, "position.x", w / 2);
            Set(_logo, "position.y", barY + BarH / 2 + LogoGap + LogoSize / 2);

            Color acc = Theme.Accent;
            Send(_track, Sel("setBackgroundColor:"), CGColor(0.17, 0.17, 0.17, 0.9));
            Send(_fill, Sel("setBackgroundColor:"), CGColor(acc.r, acc.g, acc.b, 1));
            Send(_track, Sel("setCornerRadius:"), (double)BarH / 2);
            Send(_fill, Sel("setCornerRadius:"), (double)BarH / 2);
            Send(_track, Sel("setContentsScale:"), scale);
            Set(_track, "bounds.size.width", TrackW);
            Set(_track, "bounds.size.height", BarH);
            Set(_track, "position.x", w / 2);
            Set(_track, "position.y", barY);
            Send(_text, Sel("setContentsScale:"), scale);
            Set(_text, "bounds.size.width", 400);
            Set(_text, "bounds.size.height", 18);
            Set(_text, "position.x", w / 2);
            Set(_text, "position.y", barY - BarH / 2 - 10 - 9);
            _status = "";
            Send(_text, Sel("setString:"), Str(""));
            Set(_fill, "anchorPoint.x", 0);            // grows from the left
            Set(_fill, "position.x", 0);
            Set(_fill, "position.y", BarH / 2);
            Set(_fill, "bounds.size.height", BarH);
            Set(_fill, "bounds.size.width", TrackW * 0.95);
            Send(_root, Sel("setHidden:"), false);
            Send(_root, Sel("setOpacity:"), 1f);
            // Opaque, so the new scene shows only once the bar has filled and fades, not under it.
            Send(_root, Sel("setBackgroundColor:"), CGColor(0, 0, 0, 1));

            // 85% over the expected time, then a crawl to 95% over twice that: a late load slows
            // the bar rather than stopping it.
            IntPtr a = Send(Cls("CAKeyframeAnimation"), Sel("animationWithKeyPath:"), Str("bounds.size.width"));
            Send(a, Sel("setValues:"), NumArray(0, TrackW * 0.85, TrackW * 0.95));
            Send(a, Sel("setKeyTimes:"), NumArray(0, 1.0 / 3, 1));
            Send(a, Sel("setDuration:"), (double)Mathf.Max(0.3f, expect) * 3);
            Send(a, Sel("setTimingFunctions:"), Send(Send(Cls("NSArray"), Sel("arrayWithObject:"), Timing("easeOut")), Sel("arrayByAddingObject:"), Timing("easeOut")));
            Send(_fill, Sel("removeAllAnimations"));
            Send(_fill, Sel("addAnimation:forKey:"), a, Str("fill"));
            Commit();
            return true;
        }

        // The crystal (the settings menu's header logo) as an NSImage, which a layer shows as its contents.
        private static IntPtr Crystal()
        {
            byte[] png;
            using (var st = typeof(LoadBar).Assembly.GetManifestResourceStream("Sapphire.Crystal.png"))
            {
                if (st == null) return IntPtr.Zero;
                png = new byte[st.Length];
                int got = 0;
                while (got < png.Length) { int r = st.Read(png, got, png.Length - got); if (r <= 0) break; got += r; }
            }
            IntPtr buf = Marshal.AllocHGlobal(png.Length);
            try
            {
                Marshal.Copy(png, 0, buf, png.Length);
                IntPtr data = Send(Cls("NSData"), Sel("dataWithBytes:length:"), buf, (IntPtr)png.Length);   // copies
                return Send(Send(Cls("NSImage"), Sel("alloc")), Sel("initWithData:"), data);   // kept for good
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        /* The game's window: the visible one with the largest layer-backed content, as Celestine
           picks it. mainWindow/keyWindow can't be trusted mid-load: opening a level runs right
           after the file dialog closes, before the game's window is key again. */
        private static IntPtr GameWindow(out IntPtr host, out double width)
        {
            host = IntPtr.Zero; width = 0;
            IntPtr best = IntPtr.Zero, wins = Send(Send(Cls("NSApplication"), Sel("sharedApplication")), Sel("windows"));
            double area = 0;
            long n = (long)Send(wins, Sel("count"));
            for (long i = 0; i < n; i++)
            {
                IntPtr win = Send(wins, Sel("objectAtIndex:"), (IntPtr)i);
                if (!SendBool(win, Sel("isVisible"))) continue;
                IntPtr view = Send(win, Sel("contentView"));
                IntPtr layer = view != IntPtr.Zero ? Send(view, Sel("layer")) : IntPtr.Zero;
                if (layer == IntPtr.Zero) continue;
                double w = Num(layer, "bounds.size.width"), a = w * Num(layer, "bounds.size.height");
                if (a > area) { best = win; host = layer; width = w; area = a; }
            }
            return best;
        }

        private static IntPtr Anim(string path, double from, double to, double seconds)
        {
            IntPtr a = Send(Cls("CABasicAnimation"), Sel("animationWithKeyPath:"), Str(path));
            Send(a, Sel("setFromValue:"), NumObj(from));
            Send(a, Sel("setToValue:"), NumObj(to));
            Send(a, Sel("setDuration:"), seconds);
            Send(a, Sel("setTimingFunction:"), Timing("easeOut"));
            return a;
        }

        private static IntPtr Timing(string name) => Send(Cls("CAMediaTimingFunction"), Sel("functionWithName:"), Str(name));

        private static IntPtr NumArray(params double[] v)
        {
            IntPtr arr = Send(Cls("NSMutableArray"), Sel("array"));
            foreach (double d in v) Send(arr, Sel("addObject:"), NumObj(d));
            return arr;
        }

        private static string TimesPath => Path.Combine(MainClass.ModPath ?? "", "load-times.txt");

        private static void Load()
        {
            if (_times != null) return;
            _times = new Dictionary<string, float>();
            try
            {
                if (!File.Exists(TimesPath)) return;
                foreach (var line in File.ReadAllLines(TimesPath))
                {
                    int tab = line.LastIndexOf('\t');
                    if (tab > 0 && float.TryParse(line.Substring(tab + 1), System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture, out float v))
                        _times[line.Substring(0, tab)] = v;
                }
            }
            catch { }
        }

        private static void Save()
        {
            var lines = new List<string>(_times.Count);
            foreach (var kv in _times) lines.Add(kv.Key + "\t" + kv.Value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
            File.WriteAllLines(TimesPath, lines);
        }

        private static void Begin(bool instant)
        {
            IntPtr t = Cls("CATransaction");
            Send(t, Sel("begin"));
            Send(t, Sel("setDisableActions:"), instant);
            if (!instant) Send(t, Sel("setAnimationDuration:"), (double)FadeOut);
        }

        // Out to the window server now: the main thread is held next.
        private static void Commit()
        {
            IntPtr t = Cls("CATransaction");
            Send(t, Sel("commit"));
            Send(t, Sel("flush"));
        }

        private static void Fail(Exception e)
        {
            _failed = true;
            _up = false;
            SapphireLog.Log("LoadBar: off for this session: " + e.Message);
        }

        private static IntPtr Cls(string n) => objc_getClass(n);
        private static IntPtr Sel(string n) => sel_registerName(n);
        private static IntPtr Str(string s) => Send(Cls("NSString"), Sel("stringWithUTF8String:"), s);
        private static IntPtr NumObj(double v) => Send(Cls("NSNumber"), Sel("numberWithDouble:"), v);
        private static void Set(IntPtr l, string path, double v) => Send(l, Sel("setValue:forKeyPath:"), NumObj(v), Str(path));
        private static double Num(IntPtr l, string path) => SendD(Send(l, Sel("valueForKeyPath:"), Str(path)), Sel("doubleValue"));
        private static IntPtr CGColor(double r, double g, double b, double a)
            => Send(Send(Cls("NSColor"), Sel("colorWithSRGBRed:green:blue:alpha:"), r, g, b, a), Sel("CGColor"));

        private const string ObjC = "/usr/lib/libobjc.A.dylib";
        [DllImport(ObjC)] private static extern IntPtr objc_getClass(string name);
        [DllImport(ObjC)] private static extern IntPtr sel_registerName(string name);
        [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr Send(IntPtr o, IntPtr s);
        [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr Send(IntPtr o, IntPtr s, IntPtr a);
        [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr Send(IntPtr o, IntPtr s, IntPtr a, IntPtr b);
        [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr Send(IntPtr o, IntPtr s, string a);
        [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr Send(IntPtr o, IntPtr s, double a);
        [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr Send(IntPtr o, IntPtr s, float a);
        [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr Send(IntPtr o, IntPtr s, [MarshalAs(UnmanagedType.I1)] bool a);
        [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr Send(IntPtr o, IntPtr s, double r, double g, double b, double a);
        [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern double SendD(IntPtr o, IntPtr s);
        [DllImport(ObjC, EntryPoint = "objc_msgSend")] [return: MarshalAs(UnmanagedType.I1)] private static extern bool SendBool(IntPtr o, IntPtr s);
        [DllImport(ObjC)] private static extern IntPtr object_getClassName(IntPtr o);

        // Every synchronous scene load (the string and index overloads all land on these two).
        private static void SceneLoad(string scene, LoadSceneParameters p)
        {
            if (p.loadSceneMode != LoadSceneMode.Single) return;
            string level = null;
            // Into a level: keyed by the level, whose size drives a first guess.
            if (scene == "scnEditor" || scene == "scnGame")
                try { var paths = GCS.customLevelPaths; if (paths != null && paths.Length > 0) level = paths[0]; } catch { }
            Show(scene, level, true);
        }

        [HarmonyPatch(typeof(SceneManager), nameof(SceneManager.LoadScene), new[] { typeof(string), typeof(LoadSceneParameters) })]
        private static class ByName
        {
            private static void Prefix(string sceneName, LoadSceneParameters parameters) => SceneLoad(sceneName, parameters);
        }

        [HarmonyPatch(typeof(SceneManager), nameof(SceneManager.LoadScene), new[] { typeof(int), typeof(LoadSceneParameters) })]
        private static class ByIndex
        {
            private static void Prefix(int sceneBuildIndex, LoadSceneParameters parameters)
                => SceneLoad(Path.GetFileNameWithoutExtension(SceneUtility.GetScenePathByBuildIndex(sceneBuildIndex)), parameters);
        }

        // Opening a level in the editor (and a level loading as its scene starts, already covered).
        [HarmonyPatch(typeof(scnGame), nameof(scnGame.LoadLevel))]
        private static class OpenLevel
        {
            private static void Prefix(string levelPath) => Show("open", levelPath, false);
        }
    }
}
