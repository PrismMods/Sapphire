using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Networking;
using Object = UnityEngine.Object;

namespace Sapphire
{
    /* Ported from Quartz (Features/Optimizer: DecorationPreloader, DecorationPreloadPatches,
       DecorationImageScanner). Vanilla builds every decoration sprite inside
       scnGame.UpdateDecorationObjects: one file read + Texture2D.LoadImage per image, all on the
       main thread, back to back; on a decoration-heavy level that is the whole load hitch.
       This decodes them ahead of time instead: the image names are scanned out of the file on a
       worker thread, then every image goes through UnityWebRequestTexture, which decodes on
       Unity's worker threads, many in flight at once. The textures wait until scnGame.LoadLevel
       succeeds for that path, then go into imgHolder the way TextureManager.GetOrAddSprite would
       store them, so the vanilla loop finds a cache hit for each. Anything that fails here is
       left out and loads the vanilla way.
       Entry points: play defers scnGame.LoadAndPlayLevel into a coroutine that preloads first;
       the editor wraps scnEditor.OpenLevelCo and yields the preload right before the step that
       loads the file. The loading bar stays up while it runs. Quartz's own copy wins when it
       is loaded and on. */
    internal static class DecorationPreload
    {
        private sealed class Loaded { public Texture2D Texture; public DateTime LastWrite; }
        private sealed class Batch
        {
            public string LevelPath;
            public readonly Dictionary<string, Loaded> Textures = new Dictionary<string, Loaded>(StringComparer.Ordinal);
            public int CompletedFrame = -1;
            public scnGame Owner;
        }

        // Unclaimed results are dropped after this many frames: the load they were for was cancelled.
        private const int StaleFrames = 600;
        private static Batch _pending;
        private static int _runId, _lastRunFrame = -1;
        private static bool _reentry;
        private static readonly List<KeyValuePair<UnityWebRequest, int>> InFlight = new List<KeyValuePair<UnityWebRequest, int>>();

        // True from the start of a run to its end: the loading bar holds while this is set.
        internal static bool Busy { get; private set; }

        private static bool Active
        {
            get
            {
                var s = MainClass.Settings;
                return s != null && s.ParallelDecorationLoading && !QuartzHasIt();
            }
        }

        private static PropertyInfo _quartzActive;
        private static bool _quartzLooked;
        private static bool QuartzHasIt()
        {
            if (!_quartzLooked)
            {
                _quartzLooked = true;
                foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
                {
                    var t = a.GetType("Quartz.Features.Optimizer.DecorationPreloader", false);
                    if (t == null) continue;
                    _quartzActive = t.GetProperty("Active", BindingFlags.Public | BindingFlags.Static);
                    break;
                }
            }
            try { return _quartzActive != null && (bool)_quartzActive.GetValue(null); } catch { return false; }
        }

        // Fills the game's image cache by hand, in the shape that cache has from 3.3. Before that the
        // game loads level images itself.
        private static readonly bool Supported = typeof(scnEditor).Assembly.GetType("TextureManager+CustomSprite")?.GetField("texture") != null;

        private static bool ShouldPreload(string levelPath)
        {
            if (!Active || string.IsNullOrEmpty(levelPath)) return false;
            if (GCS.internalLevelName != null || ADOBase.isBundleLevel) return false;
            // UpdateDecorationObjects loads no decorations at Low quality with forced visual settings.
            var c = ADOBase.controller;
            if (c != null && c.visualQuality == VisualQuality.Low && Persistence.forceVisualSettings) return false;
            try
            {
                return string.Equals(Path.GetExtension(levelPath), ".adofai", StringComparison.OrdinalIgnoreCase) && File.Exists(levelPath);
            }
            catch { return false; }
        }

        // Coroutine: yield it from the host that is about to load levelPath.
        private static IEnumerator Run(string levelPath)
        {
            DiscardPending();
            int id = ++_runId;
            Busy = true;
            UI.LoadBar.Show("open", levelPath, false);
            try
            {
                string dir;
                try { levelPath = Path.GetFullPath(levelPath); dir = Path.GetDirectoryName(levelPath); }
                catch { yield break; }
                string read = levelPath;
                var scan = Task.Run(() => Scan(File.ReadAllText(read)));
                while (!scan.IsCompleted) yield return null;
                if (id != _runId || scan.IsFaulted) yield break;

                var jobs = new List<(string key, string file, DateTime lastWrite)>();
                foreach (string key in scan.Result)
                {
                    if (SkipKey(key)) continue;
                    try
                    {
                        string file = Path.Combine(dir, key);
                        if (!File.Exists(file)) continue;
                        jobs.Add((key, file, new FileInfo(file).LastWriteTimeUtc));
                    }
                    catch { }
                }
                if (jobs.Count == 0) yield break;

                var batch = new Batch { LevelPath = levelPath };
                _pending = batch;
                int maxInFlight = Mathf.Clamp(SystemInfo.processorCount, 2, 16);
                float started = Time.realtimeSinceStartup;
                AbortInFlight();
                int next = 0, done = 0;
                string fmt = Loc.T("{0}/{1} decorations loaded");
                try
                {
                    while (done < jobs.Count)
                    {
                        if (id != _runId || _pending != batch) yield break;
                        _lastRunFrame = Time.frameCount;
                        for (int i = InFlight.Count - 1; i >= 0; i--)
                        {
                            var req = InFlight[i].Key;
                            int job = InFlight[i].Value;
                            if (!req.isDone) continue;
                            InFlight.RemoveAt(i);
                            done++;
                            var tex = Finish(req, jobs[job].file);
                            if (tex != null) batch.Textures[jobs[job].key] = new Loaded { Texture = tex, LastWrite = jobs[job].lastWrite };
                        }
                        while (next < jobs.Count && InFlight.Count < maxInFlight)
                        {
                            var req = Request(jobs[next].file);
                            if (req == null) done++;
                            else InFlight.Add(new KeyValuePair<UnityWebRequest, int>(req, next));
                            next++;
                        }
                        UI.LoadBar.Status(string.Format(fmt, done, jobs.Count));
                        if (done < jobs.Count) yield return null;
                    }
                }
                finally { if (id == _runId) AbortInFlight(); }
                batch.CompletedFrame = Time.frameCount;
                SapphireLog.Debug("DecorationPreload: " + batch.Textures.Count + "/" + jobs.Count + " images in "
                    + ((Time.realtimeSinceStartup - started) * 1000f).ToString("0") + " ms (" + maxInFlight + " in flight)");
            }
            finally { if (id == _runId) Busy = false; }
        }

        private static bool SkipKey(string key)
        {
            try { return ADOBase.IsNotAMikoSkipMandatorySprite(key); } catch { return false; }
        }

        private static UnityWebRequest Request(string file)
        {
            try
            {
                // Match TextureManager.LoadTexture: no mip chain, sRGB, not readable.
                var p = new DownloadedTextureParams { flags = DownloadedTextureFlags.None, mipmapCount = -1 };
                var req = UnityWebRequestTexture.GetTexture(ToFileUri(file), p);
                req.SendWebRequest();
                return req;
            }
            catch { return null; }
        }

        private static Texture2D Finish(UnityWebRequest req, string file)
        {
            try
            {
                if (req.result != UnityWebRequest.Result.Success) return null;
                var tex = DownloadHandlerTexture.GetContent(req);
                if (tex == null) return null;
                // Unity hands back a tiny placeholder for data it couldn't decode; a real image this
                // small just loads the vanilla way, which also reports a broken one.
                if (tex.width <= 8 && tex.height <= 8) { Object.Destroy(tex); return null; }
                tex.name = Path.GetFileName(file);
                tex.wrapMode = TextureWrapMode.Repeat;
                return tex;
            }
            catch { return null; }
            finally { req.Dispose(); }
        }

        /* scnGame.LoadLevel postfix: bind the batch to the level that just loaded, or drop it when
           that load was for another path or failed. Not handed over yet: ReloadAssets runs between
           here and the decoration pass, and in the editor it unloads the whole cache. */
        private static void Bind(scnGame level, string levelPath, bool loaded)
        {
            var batch = _pending;
            if (batch == null) return;
            if (!loaded || level == null || !SamePath(batch.LevelPath, levelPath))
            {
                if (batch.CompletedFrame >= 0) DiscardPending();
                return;
            }
            if (batch.CompletedFrame >= 0) batch.Owner = level;
        }

        // scnGame.UpdateDecorationObjects prefix: the vanilla loop is about to call GetOrAddSprite for every decoration.
        private static void Claim(scnGame level)
        {
            var batch = _pending;
            if (batch == null || level == null || !ReferenceEquals(batch.Owner, level)) return;
            _pending = null;
            var holder = level.imgHolder;
            if (holder?.customSprites == null) { Destroy(batch); return; }
            bool fromBundle = ADOBase.isBundleLevel, isInternal = GCS.internalLevelName != null;
            foreach (var kv in batch.Textures)
            {
                try
                {
                    if (holder.customSprites.TryGetValue(kv.Key, out var existing) && existing != null && existing.texture != null
                        && DateTime.Compare(existing.fileLastModified, kv.Value.LastWrite) == 0)
                    {
                        Object.Destroy(kv.Value.Texture);
                        continue;
                    }
                    if (holder.customSprites.ContainsKey(kv.Key)) holder.UnloadSprite(kv.Key);
                    // vanilla's cache hit marks the used ones
                    holder.customSprites[kv.Key] = new TextureManager.CustomSprite(kv.Value.Texture, kv.Value.LastWrite, isInternal, fromBundle) { inUse = false };
                }
                catch { if (kv.Value.Texture != null) Object.Destroy(kv.Value.Texture); }
            }
            batch.Textures.Clear();
        }

        internal static void Tick()
        {
            var batch = _pending;
            if (batch == null) return;
            int now = Time.frameCount;
            bool orphaned = batch.CompletedFrame < 0 && _lastRunFrame >= 0 && now - _lastRunFrame > 30;
            bool stale = batch.CompletedFrame >= 0 && now - batch.CompletedFrame > StaleFrames;
            if (orphaned || stale) DiscardPending();
        }

        internal static void DiscardPending()
        {
            var batch = _pending;
            _pending = null;
            _runId++;
            Busy = false;
            AbortInFlight();
            if (batch != null) Destroy(batch);
        }

        private static void Destroy(Batch batch)
        {
            foreach (var l in batch.Textures.Values) { try { if (l.Texture != null) Object.Destroy(l.Texture); } catch { } }
            batch.Textures.Clear();
        }

        private static void AbortInFlight()
        {
            foreach (var kv in InFlight) { try { kv.Key.Abort(); kv.Key.Dispose(); } catch { } }
            InFlight.Clear();
        }

        private static bool SamePath(string a, string b)
        {
            if (a == null || b == null) return false;
            try
            {
                return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b),
                    Application.platform == RuntimePlatform.LinuxPlayer ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        /* Every "decorationImage" string in raw .adofai text, without a full parse. Over-inclusion
           is harmless: an image nobody uses is a cache entry the game marks unused. */
        internal static List<string> Scan(string text)
        {
            const string Key = "\"decorationImage\"";
            var found = new List<string>();
            if (string.IsNullOrEmpty(text)) return found;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            int at = 0;
            while ((at = text.IndexOf(Key, at, StringComparison.Ordinal)) >= 0)
            {
                int i = at + Key.Length;
                at = i;
                i = SkipSpace(text, i);
                if (i >= text.Length || text[i] != ':') continue;
                i = SkipSpace(text, i + 1);
                if (i >= text.Length || text[i] != '"') continue;
                if (!ReadString(text, i + 1, out string value, out int end)) continue;
                at = end;
                // Raw, as vanilla's GetOrAddSprite key: a trimmed name would be cached under a key it never looks up.
                if (string.IsNullOrWhiteSpace(value) || value.StartsWith("prefab:", StringComparison.OrdinalIgnoreCase)) continue;
                if (seen.Add(value)) found.Add(value);
            }
            return found;
        }

        private static int SkipSpace(string s, int i)
        {
            while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
            return i;
        }

        // A JSON string body starting just past the opening quote.
        private static bool ReadString(string s, int i, out string value, out int end)
        {
            var sb = new StringBuilder();
            while (i < s.Length)
            {
                char c = s[i];
                if (c == '"') { value = sb.ToString(); end = i + 1; return true; }
                if (c == '\n' || c == '\r') break;
                if (c != '\\') { sb.Append(c); i++; continue; }
                if (i + 1 >= s.Length) break;
                char e = s[i + 1];
                switch (e)
                {
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'u':
                        if (i + 5 < s.Length && int.TryParse(s.Substring(i + 2, 4), System.Globalization.NumberStyles.HexNumber,
                            System.Globalization.CultureInfo.InvariantCulture, out int code))
                        {
                            sb.Append((char)code);
                            i += 6;
                            continue;
                        }
                        value = null; end = i;
                        return false;
                    default: sb.Append(e); break;   // \" \\ \/
                }
                i += 2;
            }
            value = null; end = i;
            return false;
        }

        // file:// URI built by hand so '#', '?' and '%' in file names stay part of the path.
        private static string ToFileUri(string fullPath)
        {
            string[] parts = fullPath.Replace('\\', '/').Split('/');
            var sb = new StringBuilder("file://");
            for (int p = 0; p < parts.Length; p++)
            {
                if (p > 0) sb.Append('/');
                string part = parts[p];
                if (p == 0 && part.Length == 2 && part[1] == ':') sb.Append('/').Append(part);
                else sb.Append(Uri.EscapeDataString(part));
            }
            return sb.ToString();
        }

        [HarmonyPatch(typeof(scnGame), nameof(scnGame.LoadAndPlayLevel))]
        private static class PlayLoadPatch
        {
            private static bool Prepare() => Supported;
            private static bool Prefix(scnGame __instance, string levelPath, ref bool __result)
            {
                if (_reentry || __instance == null || ADOBase.isLevelEditor || !ShouldPreload(levelPath)) return true;
                __instance.StartCoroutine(PreloadThenPlay(__instance, levelPath));
                __result = true;   // the only caller (scnGame.Update) ignores it
                return false;
            }
        }

        private static IEnumerator PreloadThenPlay(scnGame level, string levelPath)
        {
            yield return Run(levelPath);
            if (level == null) { DiscardPending(); yield break; }
            _reentry = true;
            try { level.LoadAndPlayLevel(levelPath); }
            finally { _reentry = false; }
        }

        [HarmonyPatch(typeof(scnEditor), "OpenLevelCo", new[] { typeof(string) })]
        private static class EditorOpenPatch
        {
            private static bool Prepare() => Supported && AccessTools.Method(typeof(scnEditor), "OpenLevelCo", new[] { typeof(string) }) != null;
            private static void Postfix(scnEditor __instance, string definedLevelPath, ref IEnumerator __result)
            {
                if (!Active || __instance == null || __result == null) return;
                // Only the real state machine; a prefix that swapped in its own enumerator means no load this time.
                if (!__result.GetType().Name.Contains("OpenLevelCo")) return;
                __result = WrapOpen(__result, definedLevelPath);
            }
        }

        private static IEnumerator WrapOpen(IEnumerator inner, string definedLevelPath)
        {
            bool preloaded = false;
            var picked = PickedPathField(inner);
            while (true)
            {
                if (!preloaded)
                {
                    string path = !string.IsNullOrEmpty(definedLevelPath) ? definedLevelPath : Sanitize(picked?.GetValue(inner) as string);
                    if (path != null)
                    {
                        preloaded = true;
                        if (ShouldPreload(path)) yield return Run(path);
                    }
                }
                if (!inner.MoveNext()) yield break;
                yield return inner.Current;
            }
        }

        // OpenLevelCo's file-dialog branch keeps the picked path in a hoisted local, set one step before the load.
        private static FieldInfo PickedPathField(IEnumerator inner)
        {
            try
            {
                foreach (var f in inner.GetType().GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public))
                    if (f.FieldType == typeof(string) && f.Name.StartsWith("<levelPath>", StringComparison.Ordinal)) return f;
            }
            catch { }
            return null;
        }

        // Same as scnEditor.SanitizeLevelPath.
        private static string Sanitize(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            try { return Uri.UnescapeDataString(path.Replace("file:", "")); } catch { return path; }
        }

        [HarmonyPatch(typeof(scnGame), nameof(scnGame.LoadLevel))]
        private static class LoadLevelPatch
        {
            private static bool Prepare() => Supported;
            private static void Postfix(scnGame __instance, string levelPath, bool __result)
            { try { Bind(__instance, levelPath, __result); } catch (Exception e) { SapphireLog.Debug("DecorationPreload bind: " + e.Message); } }
        }

        [HarmonyPatch(typeof(scnGame), nameof(scnGame.UpdateDecorationObjects))]
        private static class UpdateDecorationsPatch
        {
            private static bool Prepare() => Supported;
            private static void Prefix(scnGame __instance)
            { try { Claim(__instance); } catch (Exception e) { SapphireLog.Debug("DecorationPreload claim: " + e.Message); } }
        }
    }
}
