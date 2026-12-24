using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Serialization;

namespace PrismLib.Bootstrap
{
    /* What a loader gives a mod (id, version, folders, logging, reload), so the mod's own code names
       no loader type. Vendored by copy like PrismBootstrap.cs; a mod's UMM and MelonLoader entry
       files each fill one in and pass it on.

       UMM gives a mod one folder for everything. A MelonLoader build is a flat <game>/Mods/<Id>.dll,
       so its files are split: shipped ones in Mods/<Id>Files/, which updates replace, and the player's
       in UserData/<Id>/, which no zip contains. PrismLib.UI and Facet are in Mods/<Id>Files/<Libs>,
       with a manifest.json in Mods/<Id>Files/ (see Libs). Not in the game's UserLibs/: every mod would
       share one copy there, and a mod manager that removes one mod removes it for the others.

       Nothing here throws once the host exists: a failed import or rename is a warning, and the mod
       still starts. */
    public sealed class PrismModHost
    {
        public const string NoReload = "This loader can't reload mods. Restart the game instead.";

        private const string SettingsFile = "Settings.xml";
        private const string InfoFile = "Info.json";
        // Not "Info.json.retired": Topaz's FromBismuth deletes a Bismuth folder that holds one.
        private const string DisabledInfo = "Info.json.disabled";
        private static readonly string[] Leftovers = { ".dll", ".cache", ".log", ".tmp", ".old", ".new", ".sapnew" };

        public string Id, Version;
        public string Data;          // the player's files: settings, logs, profiles
        public string Payload;       // shipped files: Resources/, PrismLib.bundle
        public string ModsRoot;      // the folder PrismLib/ is installed under
        public string InstallRoot;   // where this build's release zip unpacks
        public string AssetPrefix;   // first part of this build's zip name
        public Action<string> Log, Warning;
        public Func<string> Reload;                   // null: this loader cannot reload
        public Func<IEnumerable<string>> OtherMods;   // ids of the other loaded mods

        /* Every part of this path counts. MelonLoader looks at each type of a mod before any of the mod's
           code runs, so types deriving from PrismLib.UI must resolve by then: below a folder with a
           manifest.json, it loads what is in a folder named UserLibs first, the newest copy of all mods.
           <mod>/Runtime/versions/<any name>/ is where PrismBootstrap.SyncUi keeps copies level.
           PrismLib's tools/check-mlzip.sh tests a zip for this. */
        private const string Libs = "Runtime/versions/UserLibs";

        private string _game;
        private bool _melon, _resolving;

        private PrismModHost() { }

        public static PrismModHost Umm(string id, string version, string modPath)
        {
            string dir = modPath.TrimEnd('/', '\\');
            string mods = Path.GetDirectoryName(dir);
            return new PrismModHost
            {
                Id = id, Version = version, Data = dir, Payload = dir,
                ModsRoot = mods, InstallRoot = mods, AssetPrefix = id,
                _game = Path.GetDirectoryName(mods),
            };
        }

        // AssetPrefix must not start with the id: released updaters take the first zip that does.
        public static PrismModHost Melon(string id, string version, string gameRoot)
        {
            string game = gameRoot.TrimEnd('/', '\\');
            string mods = Path.Combine(game, "Mods");
            var host = new PrismModHost
            {
                Id = id, Version = version,
                Data = Path.Combine(Path.Combine(game, "UserData"), id),
                Payload = Path.Combine(mods, id + "Files"),
                ModsRoot = mods, InstallRoot = game, AssetPrefix = "ML-" + id,
                _game = game, _melon = true,
            };
            Directory.CreateDirectory(host.Data);
            return host;
        }

        /* Settings.xml in the format UMM's ModSettings reads and writes, so either build takes the
           other's file. Defaults when there is none or it can't be read. */
        public T LoadSettings<T>() where T : class, new()
        {
            string path = Path.Combine(Data, SettingsFile);
            if (!File.Exists(path)) return new T();
            try
            {
                using (var file = File.OpenRead(path)) return (T)new XmlSerializer(typeof(T)).Deserialize(file);
            }
            catch (Exception e)
            {
                string kept = "";
                // The next save replaces the file, and with it whatever could still be repaired by hand.
                try { File.Copy(path, path + ".bad", true); kept = " The old file is kept as " + SettingsFile + ".bad."; }
                catch { }
                Say(Warning, "Could not read " + path + ", so the settings start from their defaults." + kept + " " + e.Message);
                return new T();
            }
        }

        // Through a temporary file: a crash while writing must not lose the old settings.
        public void SaveSettings<T>(T settings) where T : class
        {
            string path = Path.Combine(Data, SettingsFile), tmp = path + ".tmp";
            try
            {
                var xml = new MemoryStream();
                new XmlSerializer(typeof(T)).Serialize(new StreamWriter(xml), settings);
                try
                {
                    using (var file = new FileStream(tmp, FileMode.Create)) { xml.WriteTo(file); file.Flush(true); }
                    if (File.Exists(path)) File.Replace(tmp, path, null);
                    else File.Move(tmp, path);
                }
                catch (Exception)
                {
                    // Wine can refuse to replace a file that it still lets us write.
                    File.WriteAllBytes(path, xml.ToArray());
                    try { File.Delete(tmp); } catch { }
                }
            }
            catch (Exception e) { Say(Warning, "Could not save " + path + ": " + e.Message); }
        }

        /* A player who switches builds keeps their files: copies them from the other build's folder
           while this one has no settings yet. Never overwrites, never touches the originals. Call it
           before the settings load. */
        public void ImportUserFiles()
        {
            try
            {
                if (File.Exists(Path.Combine(Data, SettingsFile))) return;

                string from = null;
                DateTime newest = DateTime.MinValue;
                foreach (string dir in _melon ? UmmCopies("UMMMods", "Mods") : MelonCopy())
                {
                    string settings = Path.Combine(dir, SettingsFile);
                    if (!File.Exists(settings)) continue;
                    DateTime saved = File.GetLastWriteTimeUtc(settings);
                    if (from != null && saved <= newest) continue;
                    from = dir;
                    newest = saved;
                }
                if (from == null) return;

                foreach (string file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
                {
                    string rel = file.Substring(from.Length).TrimStart('/', '\\');
                    if (rel != SettingsFile && IsPlayers(rel)) CopyNew(file, rel);
                }
                // Last: a copy cut short leaves no settings here, so the next launch does it again.
                if (CopyNew(Path.Combine(from, SettingsFile), SettingsFile))
                    Say(Log, "Copied settings and data from " + from);
            }
            catch (Exception e) { Say(Warning, "Copying settings from the other build failed: " + e.Message); }
        }

        /* UMMBridge would run a UMM copy beside this build, and everything would appear twice. UMM
           skips a folder without an Info.json. Only UMMMods: MelonLoader never runs a copy in Mods. */
        public void RetireUmmCopy()
        {
            if (!_melon) return;
            foreach (string dir in UmmCopies("UMMMods"))
            {
                string info = Path.Combine(dir, InfoFile);
                if (!File.Exists(info)) continue;
                try
                {
                    string disabled = Path.Combine(dir, DisabledInfo);
                    if (File.Exists(disabled)) File.Delete(disabled);
                    File.Move(info, disabled);
                    Say(Log, "Turned off the Unity Mod Manager copy in " + dir + ", which this build replaces. Its files are still there.");
                }
                catch (Exception e) { Say(Warning, "Both builds of " + Id + " may run: could not turn off the copy in " + dir + ": " + e.Message); }
            }
        }

        /* For a loader that did not load Libs itself: Celestine's stand-in MelonLoader, or a real one set
           to skip subfolders. PrismBootstrap.Resolve looks beside the DLL, which here is Mods/ itself.
           Call it before PrismBootstrap.SyncUi and before any method that names a PrismLib.UI or
           Facet type is JITted. */
        public void ResolvePayload()
        {
            if (!_melon || _resolving) return;
            _resolving = true;
            AppDomain.CurrentDomain.AssemblyResolve += FromPayload;
        }

        private Assembly FromPayload(object sender, ResolveEventArgs args)
        {
            try
            {
                string want = new AssemblyName(args.Name).Name;
                if (want != "PrismLib.UI" && !want.StartsWith("Facet.", StringComparison.Ordinal)) return null;
                // A loaded copy first: two would share no windows, keys or themes. Mono's LoadFrom
                // gives the same answer by itself; this does not depend on it.
                foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
                    if (a.GetName().Name == want) return a;
                string path = Path.Combine(Path.Combine(Payload, Libs), want + ".dll");
                return File.Exists(path) ? Assembly.LoadFrom(path) : null;
            }
            catch { return null; }
        }

        // The UMM copies of this mod, by the id in Info.json: an old Topaz can sit in a Bismuth folder.
        private List<string> UmmCopies(params string[] roots)
        {
            var found = new List<string>();
            foreach (string root in roots)
            {
                try
                {
                    string mods = Path.Combine(_game, root);
                    if (!Directory.Exists(mods)) continue;
                    foreach (string dir in Directory.GetDirectories(mods))
                        if (InfoId(Path.Combine(dir, InfoFile)) == Id || InfoId(Path.Combine(dir, DisabledInfo)) == Id) found.Add(dir);
                }
                catch (Exception e) { Say(Warning, "Could not look for another copy in " + root + ": " + e.Message); }
            }
            return found;
        }

        private List<string> MelonCopy()
        {
            return new List<string> { Path.Combine(Path.Combine(_game, "UserData"), Id) };
        }

        private static string InfoId(string info)
        {
            try
            {
                if (!File.Exists(info)) return null;
                Match m = Regex.Match(File.ReadAllText(info), "\"Id\"\\s*:\\s*\"([^\"]*)\"");
                return m.Success ? m.Groups[1].Value : null;
            }
            catch { return null; }
        }

        // What UMM, an updater or the zip put there is not the player's: DLLs and UMM's caches of
        // them, swap files, logs, the shipped Resources/.
        private bool IsPlayers(string rel)
        {
            string name = Path.GetFileName(rel);
            if (rel.StartsWith("Resources/", StringComparison.OrdinalIgnoreCase) || rel.StartsWith("Resources\\", StringComparison.OrdinalIgnoreCase)) return false;
            if (name == InfoFile || name == DisabledInfo || name == "PrismLib.bundle") return false;
            if (name.StartsWith(Id + "Log", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)) return false;
            foreach (string ext in Leftovers)
                if (name.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) return false;
            return true;
        }

        // Through a temporary name, so a file is either whole or absent. False when it was not copied.
        private bool CopyNew(string file, string rel)
        {
            string to = Path.Combine(Data, rel);
            try
            {
                if (File.Exists(to)) return false;
                Directory.CreateDirectory(Path.GetDirectoryName(to));
                File.Copy(file, to + ".tmp", true);
                File.Move(to + ".tmp", to);
                return true;
            }
            catch (Exception e)
            {
                Say(Warning, "Could not copy " + file + ": " + e.Message);
                return false;
            }
        }

        private static void Say(Action<string> to, string message)
        {
            if (to != null) to(message);
        }
    }
}
